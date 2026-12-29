using System;
using System.Diagnostics;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Map = System.Collections.Generic.Dictionary<string, object>;

// Only the official CLI handles sign-in data. Never echo command output, even on error.
public static class Bridge
{
    // The production build never supplies BRIDGE_TESTS. Short waits exercise the timeout paths in the mock harness.
#if BRIDGE_TESTS
    private const int QueryMs=1800, ProbeMs=1800;
    internal const int LoginMs=1800;
#else
    private const int QueryMs=35000, ProbeMs=90000;
    internal const int LoginMs=180000;
#endif
    private const string Common =
        " -c cli_auth_credentials_store=file -c model_provider=openai" +
        " -c analytics.enabled=false -c features.plugins=false -c features.apps=false" +
        " -c features.hooks=false -c features.remote_plugin=false -c features.shell_snapshot=false";
    private const string PromptArgs =
        "exec --json --ephemeral --skip-git-repo-check --ignore-user-config" +
        " --sandbox read-only --no-subagents --model gpt-6-luna" +
        " --no-read-memories --effort low --web-search disabled" + Common +
        " -c project_doc_max_bytes=0 -c features.memories=false" +
        " -c features.multi_agent_v2=false -c features.shell_tool=false -";
    private static readonly Encoding Utf8 = new UTF8Encoding(false);

    // Only explicitly authored messages are safe to propagate to the UI.
    private sealed class Failure : InvalidOperationException
    {
        public Failure(string message) : base(message) { }
    }

    private const string AppServer = "app-server --stdio --forced-login-method chatgpt" + Common;
    private static void Initialize(Session s)
    {
        s.Call(1, "initialize", new {
            clientInfo = new { name = "codex_switcher", title = "Codex切换器", version = "0.2.2" },
            capabilities = (object)null
        });
        s.Send("{\"method\":\"initialized\"}");
    }
    public static Usage Query(string cli, string home, bool limits, CancellationToken cancel=default(CancellationToken))
    {
        return Run(cli, home, AppServer, QueryMs, "查询账号", delegate(Session s)
        {
            Initialize(s);
            Map account = Child(s.Call(2, "account/read", new { refreshToken = false }), "account");
            if (account == null)
                throw new Failure("未找到有效登录，请重新登录该账号。");
            if (Value(account, "type") as string != "chatgpt")
                throw new Failure("仅支持 ChatGPT 账号登录，无法查询当前登录类型的订阅额度。");

            Usage usage = new Usage {
                email = Value(account, "email") as string ?? "",
                plan = Value(account, "planType") as string ?? ""
            };
            if (!limits) return usage;

            Map result = s.Call(3, "account/rateLimits/read", new { excludeResetCreditDetails = true });
            Map bucket = Child(Child(result, "rateLimitsByLimitId"), "codex");
            if (bucket == null)
            {
                bucket = Child(result, "rateLimits");
                string id = Value(bucket, "limitId") as string;
                if (!String.IsNullOrEmpty(id) && id != "codex") bucket = null;
            }
            // A missing 5h window is common. Do not reuse a different model's quota.
            ReadWindow(usage, Child(bucket, "primary"));
            ReadWindow(usage, Child(bucket, "secondary"));
            if (String.IsNullOrEmpty(usage.plan))
                usage.plan = Value(bucket, "planType") as string ?? "";
            return usage;
        }, cancel);
    }

    // Only a URL returned by the local Codex app-server can be presented.
    // We neither navigate to it nor inspect the browser's OAuth callback.
    internal static bool LoginUrl(string value)
    {
        Uri url;
        return !String.IsNullOrWhiteSpace(value) && value.Length <= 16384 &&
            value.IndexOfAny(new[]{'\n','\r','\t',' ','\\'})<0 &&
            Uri.TryCreate(value, UriKind.Absolute, out url) && url.Scheme==Uri.UriSchemeHttps &&
            url.IsDefaultPort && url.UserInfo.Length==0 && url.Fragment.Length==0 &&
            (url.IdnHost=="auth.openai.com" || url.IdnHost=="chatgpt.com" || url.IdnHost=="auth0.openai.com") &&
            url.AbsolutePath.Length>1 && url.Query.Length>1;
    }
    public static void Login(string cli, string home, Action<string> ready, CancellationToken cancel)
    {
        Run(cli, home, AppServer, QueryMs, "生成登录链接", delegate(Session s)
        {
            Initialize(s);
            // A failure notification can race the start response. Retain
            // only its correlation ID and outcome, never any error payload.
            var early=new Dictionary<string,bool>();
            Map start=s.Call(2,"account/login/start",new{type="chatgpt"},delegate(Map note){
                if(Value(note,"method") as string!="account/login/completed")return;
                Map info=Child(note,"params");
                string key=Value(info,"loginId") as string;
                if(!String.IsNullOrEmpty(key)&&early.Count<8)early[key]=Object.Equals(Value(info,"success"),true);
            });
            string id=Value(start,"loginId") as string;
            if(String.IsNullOrWhiteSpace(id))throw new Failure("未能创建登录请求，请重试。");
            bool outcome;
            if(early.TryGetValue(id,out outcome)){
                cancel.ThrowIfCancellationRequested();
                if(!outcome)throw new Failure("登录请求已失败，请重新获取链接。");
                return true;
            }
            bool finished=false;
            try{
                string link=Value(start,"authUrl") as string;
                if(Value(start,"type") as string!="chatgpt" || !LoginUrl(link))
                    throw new Failure("未收到有效的官方登录链接，请检查 Codex 版本后重试。");
                cancel.ThrowIfCancellationRequested();
                s.BeginLoginWait();
                ready(link);
                Map packet;
                while((packet=s.Next())!=null){
                    if(Value(packet,"method") as string!="account/login/completed")continue;
                    Map result=Child(packet,"params");
                    if(Value(result,"loginId") as string!=id)continue;
                    finished=true;
                    cancel.ThrowIfCancellationRequested();
                    if(!Object.Equals(Value(result,"success"),true))
                        throw new Failure("登录失败或授权被拒绝。请关闭原登录页，再获取新链接。");
                    return true;
                }
                throw new Failure("登录连接已中断，请重新获取链接。");
            }finally{
                if(!finished){
                    // Best effort even after timeout. Closing our private server
                    // below also retires this attempt's local callback listener.
                    try{s.SendCancel(id);}catch{}
                }
            }
        },cancel);
    }

    public static bool Probe(string cli, string home)
    {
        return Run(cli, home, PromptArgs, ProbeMs, "发送短请求", delegate(Session s)
        {
            // One invocation only. Never retry an ambiguous result that may already be billed.
            s.Send("Reply only 1. No tools.");
            s.CloseInput();
            bool completed = false;
            Map packet;
            while ((packet = s.Next()) != null)
            {
                string type = Value(packet, "type") as string;
                if (type == "turn.failed" || type == "error")
                    throw Describe(Child(packet, "error") ?? packet, "短请求失败，请检查登录、可用额度和模型权限。");
                if (type == "turn.completed") completed = true;
            }
            if (s.ExitCode() != 0 || !completed)
                throw new Failure("未确认短请求完成，已停止。请刷新额度后再判断。");
            return true;
        });
    }

    private static object Value(Map map, string key)
    {
        object val;
        return map != null && map.TryGetValue(key, out val) ? val : null;
    }

    private static Map Child(Map map, string key) { return Value(map, key) as Map; }

    private static double? Number(object obj)
    {
        if (!(obj is int || obj is long || obj is double || obj is decimal)) return null;
        double value = Convert.ToDouble(obj);
        return Double.IsNaN(value) || Double.IsInfinity(value) ? (double?)null : value;
    }

    private static void ReadWindow(Usage usage, Map window)
    {
        double? mins = Number(Value(window, "windowDurationMins"));
        double? used = Number(Value(window, "usedPercent"));
        if ((mins != 300 && mins != 10080) || !used.HasValue || used < 0 || used > 100) return;
        double? time = Number(Value(window, "resetsAt"));
        // Invalid metadata must not turn a running window into an apparently unused one.
        if (Value(window, "resetsAt") != null && (!time.HasValue || time <= 0 ||
            time > 253402214399d || Math.Floor(time.Value) != time.Value)) return;
        var period = new Period {
            p = used.Value == 0 ? 100 : Math.Min(99, (int)Math.Floor(100 - used.Value))
        };
        if (time > 0 && time <= 253402214399d) period.t = (long)time.Value;
        if (mins == 300) usage.h = period;
        else usage.w = period;
    }

    private static Failure Describe(Map error, string fallback)
    {
        string msg = (Value(error, "message") as string ?? "").ToLowerInvariant();
        if (msg.Contains("401") || msg.Contains("unauthorized") || msg.Contains("token_expired") ||
            msg.Contains("refresh_token") || msg.Contains("not logged in"))
            return new Failure("登录已过期或被撤销，请重新登录该账号。");
        if (msg.Contains("429") || msg.Contains("rate limit") || msg.Contains("usage limit"))
            return new Failure("服务暂时限流或额度不足，请稍后刷新查看。");
        if (msg.Contains("403") || msg.Contains("forbidden"))
            return new Failure("服务拒绝了请求，请检查账号权限和网络。");
        if (msg.Contains("model") && (msg.Contains("support") || msg.Contains("not found")))
            return new Failure("当前账号或 Codex 版本不支持所选模型。");
        return new Failure(fallback);
    }

    private static T Run<T>(string cli, string home, string args, int timeoutMs,
                            string action, Func<Session, T> handler, CancellationToken cancel=default(CancellationToken))
    {
        string cwd = null;
        try
        {
            cancel.ThrowIfCancellationRequested();
            if (String.IsNullOrWhiteSpace(cli) || !Path.IsPathRooted(cli) || !File.Exists(cli) ||
                !String.Equals(Path.GetExtension(cli), ".exe", StringComparison.OrdinalIgnoreCase))
                throw new Failure("未找到 Codex 程序，请检查本机 Codex 安装及程序路径。");
            if (String.IsNullOrWhiteSpace(home) || !Path.IsPathRooted(home) || !Directory.Exists(home))
                throw new Failure("账号目录不可用，请重新添加该账号。");
            // Do not pass a project, credential directory, or the caller's cwd to the agent.
            var path = Path.Combine(Path.GetTempPath(), "codex_switcher-" + Guid.NewGuid().ToString("N"));
            cwd = Directory.CreateDirectory(path).FullName;
            var start = new ProcessStartInfo(Path.GetFullPath(cli), args) {
                UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = cwd,
                RedirectStandardInput = true, RedirectStandardError = true, RedirectStandardOutput = true,
                StandardOutputEncoding = Utf8, StandardErrorEncoding = Utf8
            };
            // An inherited CODEX_API_KEY can take priority over the selected sign-in.
            // Keep Windows paths and network proxy settings, never inherit provider overrides.
            start.EnvironmentVariables.Clear();
            foreach (string key in ("SystemRoot WINDIR COMSPEC PATH PATHEXT SYSTEMDRIVE " +
                "PROGRAMFILES PROGRAMFILES(X86) PROGRAMW6432 PROGRAMDATA APPDATA LOCALAPPDATA " +
                "HOMEDRIVE HOMEPATH USERPROFILE USERNAME USERDOMAIN TEMP TMP " +
                "PROCESSOR_ARCHITECTURE NUMBER_OF_PROCESSORS HTTP_PROXY HTTPS_PROXY ALL_PROXY NO_PROXY").Split(' '))
            {
                string val = Environment.GetEnvironmentVariable(key);
                if (!String.IsNullOrEmpty(val)) start.EnvironmentVariables[key] = val;
            }
            start.EnvironmentVariables["CODEX_HOME"] = Path.GetFullPath(home);
            using (var session = new Session(timeoutMs, action, cancel))
            {
                session.Start(start);
                return handler(session);
            }
        }
        catch (OperationCanceledException) { throw; }
        catch (Failure) { throw; }
        catch (Exception) { throw new Failure(action + "失败，请检查 Codex 程序、版本和账号目录权限。"); }
        finally
        {
            // Never recurse into arbitrary files left behind by another process.
            if (cwd != null) try { Directory.Delete(cwd, false); } catch { }
        }
    }

    private sealed class Session : IDisposable
    {
        private readonly Process process = new Process();
        private readonly JavaScriptSerializer json = new JavaScriptSerializer();
        private readonly Stopwatch elapsed = Stopwatch.StartNew();
        private int timeout;
        private readonly string action;
        private readonly CancellationToken cancel;
        private bool started, closed, loginWait, timedOut;
        public Session(int timeoutMs, string name, CancellationToken token) { timeout = timeoutMs; action = name; cancel=token; }

        public void Start(ProcessStartInfo info)
        {
            cancel.ThrowIfCancellationRequested();
            process.StartInfo = info;
            started = process.Start();
            if (!started) throw new Failure("无法启动本机 Codex 程序。");
            // Drain concurrently to avoid a full stderr pipe. Logs may contain OAuth URLs.
            process.BeginErrorReadLine();
        }

        public void BeginLoginWait() {
            loginWait=true;
            timeout=LoginMs;
            elapsed.Restart();
        }
        public void SendCancel(string id) {
            Send(json.Serialize(new{id=3,method="account/login/cancel",@params=new{loginId=id}}));
        }

        private Failure Timeout()
        {
            timedOut=true;
            if(loginWait)return new Failure("登录等待超时，原链接已失效。请重新获取链接。");
            return new Failure(action + "超时，已停止等待。请检查网络或刷新账号状态。");
        }

        private int Left()
        {
            cancel.ThrowIfCancellationRequested();
            long remaining = timeout - elapsed.ElapsedMilliseconds;
            if (remaining <= 0) throw Timeout();
            return (int)remaining;
        }

        public void Send(string message)
        {
            byte[] bytes = Utf8.GetBytes(message + "\n");
            Stream input = process.StandardInput.BaseStream;
            input.Write(bytes, 0, bytes.Length);
            input.Flush();
        }

        public void CloseInput()
        {
            if (closed) return;
            closed = true;
            process.StandardInput.Close();
        }

        public int ExitCode()
        {
            if (!process.WaitForExit(Left())) throw Timeout();
            return process.ExitCode;
        }

        public Map Next()
        {
            while (true)
            {
                int remaining = Left();
                Task<string> read = process.StandardOutput.ReadLineAsync();
                if (!read.Wait(remaining,cancel)) throw Timeout();
                cancel.ThrowIfCancellationRequested();
                string line = read.Result;
                if (line == null) return null;
                if (!line.TrimStart().StartsWith("{", StringComparison.Ordinal)) continue;
                Map packet = json.DeserializeObject(line) as Map;
                if (packet != null) return packet;
            }
        }

        public Map Call(int id, string method, object args, Action<Map> notification=null)
        {
            Send(json.Serialize(new { id = id, method = method, @params = args }));
            Map response;
            while ((response = Next()) != null)
            {
                // Notifications and server-initiated messages can arrive between replies.
                if (response.ContainsKey("method")){
                    if(notification!=null)notification(response);
                    continue;
                }
                if (Number(Value(response, "id")) != id) continue;
                Map error = Child(response, "error");
                if(error!=null && method=="account/login/start")
                    throw new Failure("无法生成登录链接，请关闭其他待登录的 Codex 窗口后重试。");
                if (error != null)
                    throw Describe(error, id == 3 ? "暂时无法获取额度，请检查网络或稍后刷新。" :
                                                   "无法读取登录状态，请检查 Codex 版本或重新登录。");
                Map result = Child(response, "result");
                if (result == null) break;
                return result;
            }
            throw new Failure("未收到完整的 Codex 响应，请检查版本或稍后重试。");
        }

        public void Dispose()
        {
            if (started)
            {
                try { CloseInput(); } catch { }
                // An ordinary app-server exits at EOF. Only terminate our own direct child.
                try
                {
                    int grace=cancel.IsCancellationRequested||timedOut ? 350 : 1500;
                    if (!process.WaitForExit(grace)) { process.Kill(); process.WaitForExit(1500); }
                }
                catch { }
                try { process.StandardOutput.Dispose(); } catch { }
            }
            process.Dispose();
        }
    }
}

// Compile with /define:BRIDGE_TESTS /codepage:65001 /r:System.Web.Extensions.dll
// Use only tests\BridgeTests.cs and src\Bridge.cs. The test exe doubles as its own fake child.
#if BRIDGE_TESTS
using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using Map = System.Collections.Generic.Dictionary<string,object>;

public class Period { public int p; public long? t; }
public class Usage { public string email,plan; public Period h,w; }
internal static class BridgeTests
{
    static readonly JavaScriptSerializer Json = new JavaScriptSerializer();
    static string dir, exe;
    static int passed;
    static void Check(bool ok,string text) { if(!ok) throw new Exception(text); }
    static void Emit(object packet) { Console.WriteLine(Json.Serialize(packet));Console.Out.Flush(); }
    static Map Next(string method,int id) {
        var r=Json.Deserialize<Map>(Console.ReadLine());
        Check((string)r["method"]==method,"method");
        if(id==0){ Check(!r.ContainsKey("id"),"notification");return null; }
        Check((int)r["id"]==id,"id"); return (Map)r["params"];
    }
    static int Child(string[] args) {
        dir=Environment.GetEnvironmentVariable("CODEX_HOME");
        Check(File.Exists(Path.Combine(dir,"case.txt")),"private fixture missing");
        string scenario=File.ReadAllText(Path.Combine(dir,"case.txt"));
        string sub=args[0];
        File.AppendAllText(Path.Combine(dir,"calls.txt"),sub+"\n");
        Console.InputEncoding=new UTF8Encoding(false);
        Console.OutputEncoding=new UTF8Encoding(false);
        Check(Path.GetFileName(Environment.CurrentDirectory).StartsWith("codex_switcher-"),"cwd");
        Check(Directory.GetFileSystemEntries(Environment.CurrentDirectory).Length==0,"nonempty cwd");
        foreach(string k in new[]{"CODEX_API_KEY","OPENAI_API_KEY","OPENAI_BASE_URL","CODEX_ACCESS_TOKEN"})
            Check(Environment.GetEnvironmentVariable(k)==null,"provider override");
        string command=" "+String.Join(" ",args)+" ";
        foreach(string k in new[]{"cli_auth_credentials_store=file","model_provider=openai","features.plugins=false",
             "features.remote_plugin=false","features.apps=false","features.hooks=false"})
            Check(command.Contains(" -c "+k+" "),"common flag");
        Check(!command.Contains("chatgpt_base_url")&&!command.Contains("--with-api-key"),"unexpected override");
        if(scenario=="timeout"){Thread.Sleep(20000);return 4;}
        Check(sub!="login","automatic browser login must never be launched");
        if(sub=="exec"){
            foreach(string opt in new[]{"--json","--ephemeral","--ignore-user-config","--skip-git-repo-check",
                "--sandbox read-only","--no-subagents","--no-read-memories","--web-search disabled",
                "--model gpt-6-luna","--effort low","-c features.shell_tool=false","-c project_doc_max_bytes=0"})
                Check(command.Contains(" "+opt+" "),"missing flag "+opt);
            Check(args.Last()=="-"&&Console.In.ReadToEnd()=="Reply only 1. No tools.\n","prompt");
            Emit(new{type="turn.started"});
            if(scenario=="failed")Emit(new{type="turn.failed",error=new{message="429 FAKE_PRIVATE_DO_NOT_PRINT"}});
            else if(scenario!="incomplete")Emit(new{type="turn.completed"});
            return scenario=="exit"?1:0;
        }
        Check(sub=="app-server"&&command.Contains(" --stdio --forced-login-method chatgpt "),"server args");
        Map init=Next("initialize",1);
        var client=(Map)init["clientInfo"];
        Check((string)client["name"]=="codex_switcher"&&(string)client["title"]=="Codex切换器","client metadata");
        Emit(new{id=1,result=new{userAgent="mock"}});
        Next("initialized",0);
        if(scenario.StartsWith("login-")){
            Check((string)Next("account/login/start",2)["type"]=="chatgpt","managed ChatGPT login");
            if(scenario=="login-start-error"){
                Emit(new{id=2,error=new{message="FAKE_PRIVATE_DO_NOT_PRINT"}});return 0;
            }
            const string id="mock-flow-1";
            if(scenario=="login-early"){
                Emit(new{method="account/login/completed",@params=new{loginId=id,success=false,error="FAKE_PRIVATE_DO_NOT_PRINT"}});
                Emit(new{id=2,result=new{type="chatgpt",loginId=id}});
                return 0;
            }
            string url=scenario=="login-untrusted"?"https://example.invalid/wrong?test=1":
                "https://auth.openai.com/oauth/authorize?mock=FAKE_PRIVATE_DO_NOT_PRINT";
            Emit(new{id=2,result=new{type="chatgpt",loginId=id,authUrl=url}});
            if(scenario=="login-idle"||scenario=="login-cancel"||scenario=="login-untrusted"){
                var request=Next("account/login/cancel",3);
                Check((string)request["loginId"]==id,"canceled request id");
                File.AppendAllText(Path.Combine(dir,"calls.txt"),"cancel\n");
                return 0;
            }
            if(scenario=="login-eof")return 0;
            Emit(new{method="account/updated",@params=new{authMode="chatgpt"}});
            Emit(new{method="account/login/completed",@params=new{loginId="another",success=true}});
            Emit(new{method="account/login/completed",@params=new{loginId=id,
                success=scenario=="login-ok",error="FAKE_PRIVATE_DO_NOT_PRINT"}});
            return 0;
        }
        Check((bool)Next("account/read",2)["refreshToken"]==false,"unexpected refresh");
        Emit(new{method="account/updated",@params=new{}});
        Emit(new{id=2,method="unrelated/server/request",@params=new{}});
        if(scenario=="loggedout"){ Emit(new{id=2,result=new{account=(object)null}});return 0; }
        if(scenario=="expired"){Emit(new{id=2,error=new{message="401 FAKE_PRIVATE_DO_NOT_PRINT"}});return 0;}
        Emit(new{id=2,result=new{account=new{type="chatgpt",email="mock@example.com",planType="plus"}}});
        if(scenario=="identity"){Check(Console.ReadLine()==null,"unused rate read");return 0;}
        Check((bool)Next("account/rateLimits/read",3)["excludeResetCreditDetails"],"limits args");
        object h=new{windowDurationMins=300,usedPercent=21,resetsAt=2200000000L};
        object w=new{windowDurationMins=10080,usedPercent=40,resetsAt=2200005000L};
        if(scenario=="weekly")h=null;
        if(scenario=="partial")h=new{windowDurationMins=300,usedPercent=0.3,resetsAt=(long?)null};
        if(scenario=="badreset")h=new{windowDurationMins=300,usedPercent=0,resetsAt="invalid"};
        if(scenario=="empty")h=new{windowDurationMins=300,usedPercent=0,resetsAt=(long?)null};
        if(scenario=="unknown")h=new{windowDurationMins=300,usedPercent=(int?)null};
        if(scenario=="malformed")h=new{windowDurationMins=300,usedPercent=120};
        var body=new{limitId="codex",primary=w,secondary=h};
        var other=new{limitId="other",primary=h,secondary=w};
        if(scenario=="legacy")Emit(new{id=3,result=new{rateLimits=body}});
        else if(scenario=="other")Emit(new{id=3,result=new{rateLimits=other}});
        else Emit(new{id=3,result=new{rateLimitsByLimitId=new{codex=body},rateLimits=other}});
        return 0;
    }
    static void StartCase(string name){
        File.WriteAllText(Path.Combine(dir,"case.txt"),name);
        File.WriteAllText(Path.Combine(dir,"calls.txt"),"");
    }
    static void Done(string cmd){
        Check(File.ReadAllText(Path.Combine(dir,"calls.txt"))==cmd+"\n","unexpected repeat or missing invocation");
        passed++;
    }
    static Usage ReadCase(string name){
        StartCase(name);
        Usage u=Bridge.Query(exe,dir,name!="identity");Done("app-server");
        Check(u.email=="mock@example.com"&&u.plan=="plus","account data");return u;
    }
    static void ErrorCase(string cmd,string name,string hint){
        StartCase(name);
        var sw=Stopwatch.StartNew();
        try{
            if(cmd=="app-server")Bridge.Query(exe,dir,true);
            else if(cmd=="login")Bridge.Login(exe,dir,url=>{},CancellationToken.None);
            else Bridge.Probe(exe,dir);
            throw new Exception("Expected failure: "+cmd+"/"+name);
        }catch(InvalidOperationException e){
            Check(e.Message.Contains(hint)&&!e.Message.Contains("FAKE_PRIVATE_DO_NOT_PRINT"),"unexpected error: "+cmd+"/"+name);
        }
        if(name=="timeout")Check(sw.ElapsedMilliseconds<7500,"deadline");
        Done(cmd=="login"?"app-server":cmd);
    }
    static void LoginCase(string scenario,string hint,bool expectLink,bool expectCancel){
        StartCase("login-"+scenario);
        int received=0;
        var sw=Stopwatch.StartNew();
        using(var source=new CancellationTokenSource()){
            try{
                Bridge.Login(exe,dir,url=>{
                    Check(Bridge.LoginUrl(url),"untrusted URL presented");
                    received++;
                    if(scenario=="cancel")source.CancelAfter(80);
                },source.Token);
                Check(hint==null,"failure or cancellation expected");
            }catch(OperationCanceledException){
                Check(scenario=="cancel"&&sw.ElapsedMilliseconds<1600,"bounded cancellation");
            }catch(InvalidOperationException ex){
                Check(hint!=null&&ex.Message.Contains(hint)&&!ex.Message.Contains("FAKE_PRIVATE_DO_NOT_PRINT"),
                    "incorrect error classification for "+scenario);
            }
        }
        Check(received==(expectLink?1:0),"wrong number of URLs");
        Done(expectCancel?"app-server\ncancel":"app-server");
    }
    public static int Main(string[] args){
        if(args.Length>0)return Child(args);
        exe=Assembly.GetExecutingAssembly().Location;
        string parent=Path.GetFullPath(Path.GetTempPath()).TrimEnd('\\');
        dir=Directory.CreateDirectory(Path.Combine(parent,"CodexSwitcherMock-"+Guid.NewGuid().ToString("N"))).FullName;
        try{
            foreach(string k in new[]{"CODEX_API_KEY","OPENAI_API_KEY","OPENAI_BASE_URL","CODEX_ACCESS_TOKEN"})
                Environment.SetEnvironmentVariable(k,"placeholder");
            foreach(string mode in new[]{"normal","legacy"}){
                Usage u=ReadCase(mode);
                Check(u.h.p==79&&u.w.p==60&&u.h.t==2200000000L&&u.w.t==2200005000L,"windows");
            }
            Check(ReadCase("identity").w==null,"identity only");
            Check(ReadCase("weekly").h==null,"weekly only");
            Check(ReadCase("other").w==null,"wrong bucket");
            Check(ReadCase("partial").h.p==99,"rounding");
            Check(ReadCase("empty").h.p==100,"full");
            foreach(string mode in new[]{"badreset","unknown","malformed"})Check(ReadCase(mode).h==null,mode);
            ErrorCase("app-server","loggedout","有效登录");ErrorCase("app-server","expired","过期");
            LoginCase("ok",null,true,false);
            LoginCase("denied","失败",true,false);
            LoginCase("early","失败",false,false);
            LoginCase("start-error","无法生成",false,false);
            LoginCase("untrusted","官方",false,true);
            LoginCase("eof","已中断",true,false);
            LoginCase("idle","超时",true,true);
            LoginCase("cancel","cancel",true,true);
            foreach(string invalid in new[]{null,"","http://auth.openai.com/x?a=1","https://auth.openai.com.example.invalid/x?a=1",
                "https://example.invalid@auth.openai.com/x?a=1","https://auth.openai.com:8080/x?a=1",
                "https://auth.openai.com/x?a=1\n","javascript:alert(1)","file:///C:/x","https://auth.openai.com/x?a=1#oops"}){
                Check(!Bridge.LoginUrl(invalid),"invalid URL accepted");passed++;
            }
            Check(Bridge.LoginUrl("https://chatgpt.com/test?example=1"),"alternate official URL");passed++;
            StartCase("never");
            try{Bridge.Login(exe,dir,url=>{},new CancellationToken(true));throw new Exception("pre-cancel ignored");}
            catch(OperationCanceledException){Check(File.ReadAllText(Path.Combine(dir,"calls.txt"))=="","process launched after pre-cancel");passed++;}
            StartCase("ok");Check(Bridge.Probe(exe,dir),"turn");Done("exec");
            ErrorCase("exec","failed","限流");ErrorCase("exec","incomplete","未确认");ErrorCase("exec","exit","未确认");
            foreach(string cmd in new[]{"app-server","login","exec"})ErrorCase(cmd,"timeout","超时");
            Console.WriteLine("Bridge mock OK: {0} cases; actual credentials and models not used.",passed);
            return 0;
        }finally{
            if(String.Equals(Path.GetDirectoryName(dir),parent,StringComparison.OrdinalIgnoreCase)){
                File.Delete(Path.Combine(dir,"case.txt"));File.Delete(Path.Combine(dir,"calls.txt"));Directory.Delete(dir);
            }
        }
    }
}
#endif

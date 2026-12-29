using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Web.Script.Serialization;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Map = System.Collections.Generic.Dictionary<string,object>;

public class Period { public int p; public long? t; }
public class Usage { public string email,plan; public Period h,w; }
public class Card {
    public string id,name,mail,plan,err,result;
    public Period h,w;
    public bool active,temporary;
    public long until;
}
public class Saved {
    public string id,fp,name,mail,plan;
    public long until;
}
public class Input {
    public string op,id,name,active,ticket;
    public string[] ids;
    public bool confirmed,auto,tight,count,tray,saveCurrent;
    public bool? enabled;
}
public class Report {
    public string msg;
    public Card[] rows;
    public long stamp;
}
internal class Guard {
    public static bool Ready(Card r,long now) {
        return r!=null && String.IsNullOrEmpty(r.err) && r.h!=null && r.w!=null &&
            r.h.p==100 && r.w.p>0 && r.until<=now &&
            (!r.h.t.HasValue || (r.h.t>=now+17820 && r.h.t<=now+18180)) &&
            (!r.w.t.HasValue || r.w.t>now);
    }
    public static bool Group(Card[] rows,long now) {
        return rows.Length>0 && rows.Length<=6 && rows.All(x=>Ready(x,now))
            && rows.Select(x=>x.id).Distinct().Count()==rows.Length;
    }
    public static void Apply(Action write,Func<bool> verify,Func<bool> unchanged,Action restore) {
        write();
        try { if(!verify()) throw new InvalidOperationException(); }
        catch {
            bool ours=false;try {ours=unchanged();} catch {}
            if(!ours) throw new InvalidOperationException("登录在核验期间又发生了变化。未覆盖后来的更改，请核对账号。");
            restore();
            throw new InvalidOperationException("新身份核验失败，已恢复原登录。");
        }
    }
}
internal class Vault {
    public static readonly Encoding Utf=new UTF8Encoding(false);
    public static string Join(string d,string n){return Path.Combine(d,n);}
    public static string RandomId(){return Guid.NewGuid().ToString("N");}
    public static string Hash(byte[] b){
        using(var h=SHA256.Create())return BitConverter.ToString(h.ComputeHash(b)).Replace("-","");
    }
    public static void Need(bool pass,string msg="操作条件已变化，请刷新。"){if(!pass)throw new InvalidOperationException(msg);}
    public static string Check(string path){
        string p=Path.GetFullPath(path);
        for(string q=p;q!=null;q=Path.GetDirectoryName(q)){
            try {Need((File.GetAttributes(q)&FileAttributes.ReparsePoint)==0,"路径含符号链接或联接点，操作已停止。");}
            catch(FileNotFoundException){}catch(DirectoryNotFoundException){}
        }
        return p;
    }
    static SecurityIdentifier User(){using(var w=WindowsIdentity.GetCurrent())return w.User;}
    public static void Private(string dir){
        Check(dir);
        var acl=new DirectorySecurity();
        acl.SetAccessRuleProtection(true,false);
        acl.AddAccessRule(new FileSystemAccessRule(User(),FileSystemRights.FullControl,
           InheritanceFlags.ContainerInherit|InheritanceFlags.ObjectInherit,PropagationFlags.None,AccessControlType.Allow));
        if(!Directory.Exists(dir))Directory.CreateDirectory(dir,acl);
        else Directory.SetAccessControl(dir,acl);
    }
    public static void Atomic(string dest,byte[] bytes){
        Check(dest);
        string tmp=Join(Path.GetDirectoryName(dest),".tk-"+RandomId()+".tmp");
        var acl=new FileSecurity();acl.SetAccessRuleProtection(true,false);
        acl.AddAccessRule(new FileSystemAccessRule(User(),FileSystemRights.FullControl,AccessControlType.Allow));
        try {
            using(var f=new FileStream(tmp,FileMode.CreateNew,FileSystemRights.FullControl,
                FileShare.None,8192,FileOptions.WriteThrough,acl)){f.Write(bytes,0,bytes.Length);f.Flush(true);}
            if(File.Exists(dest))File.Replace(tmp,dest,null);else File.Move(tmp,dest);
        } finally {if(File.Exists(tmp))File.Delete(tmp);}
    }
    public readonly string root;
    public Vault(string path){root=Check(path);Private(root);}
    public string FileOf(string id){
        Need(Regex.IsMatch(id,@"\A(index|previous|[0-9a-f]{32})\z"));
        return Check(Join(root,id+".bin"));
    }
    public void Keep(string id,byte[] bytes){
        Atomic(FileOf(id),ProtectedData.Protect(bytes,Utf.GetBytes("Tongke.02/"+id),DataProtectionScope.CurrentUser));
    }
    public byte[] Get(string id){
        return ProtectedData.Unprotect(File.ReadAllBytes(FileOf(id)),Utf.GetBytes("Tongke.02/"+id),DataProtectionScope.CurrentUser);
    }
    public volatile bool residue;
    public string CreateRun(){string dir=Join(root,"run-"+RandomId());Private(dir);return dir;}
    public void Drop(string dir){
        if(Path.GetDirectoryName(dir)!=root || !Regex.IsMatch(Path.GetFileName(dir),"^run-[a-f0-9]{32}$"))return;
        try {
            Check(dir);
            string af=Check(Join(dir,"auth.json"));
            if(File.Exists(af))File.Delete(af);
            Directory.Delete(dir,true);
        } catch {residue=true;}
    }
}
internal sealed class Engine {
    static long Now(){return DateTimeOffset.UtcNow.ToUnixTimeSeconds();}
    static void Need(bool valid,string msg="操作条件已变化，请刷新。"){Vault.Need(valid,msg);}
    static string Join(string d,string n){return Path.Combine(d,n);}
    static JavaScriptSerializer J(){return new JavaScriptSerializer{MaxJsonLength=4000000};}
    static object Val(Map d,string key){object v;return d!=null&&d.TryGetValue(key,out v)?v:null;}
    static string Str(Map d,string key){return Val(d,key) as string??"";}
    public static string Workspace(byte[] raw){
        Need(raw.Length>0&&raw.Length<2000000,"登录文件格式异常。");
        var a=J().Deserialize<Map>(Vault.Utf.GetString(raw).TrimStart('\ufeff'));
        string mode=Str(a,"auth_mode");
        object extra=Val(a,"other_sessions");
        string id=Str(Val(a,"tokens") as Map,"account_id");
        Need((mode==""||mode=="chatgpt")&&Str(a,"OPENAI_API_KEY")==""&&id!=""&&(extra==null||J().Serialize(extra)=="[]"),
            "仅支持单个 ChatGPT 文件登录。多会话和 API Key 不会被改动。");
        return id;
    }
    static string Auth(string home){return Vault.Check(Join(home,"auth.json"));}
    static byte[] Read(string home){
        string file=Auth(home);Need(File.Exists(file),"请先在 Codex 桌面版登录。");
        byte[] raw=File.ReadAllBytes(file);Workspace(raw);return raw;
    }
    static string Finger(Usage u,byte[] b){
        Need(!String.IsNullOrEmpty(u.email)&&u.email.IndexOf('@')>0,"没有可识别的登录邮箱。");
        return Vault.Hash(Vault.Utf.GetBytes(u.email.ToLowerInvariant()+"\n"+Workspace(b)));
    }
    string cli,live;
    Vault vault;
    Saved ephemeral;
    List<Saved> records=new List<Saved>();
    public Engine(string baseDir) {
        cli=Desktop.ResolveCli();
#if ENGINE_TESTS
        live=Vault.Check(Join(baseDir,"fake"));
#else
        live=Environment.GetEnvironmentVariable("CODEX_HOME");
        string standard=Join(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),".codex");
        Need(String.IsNullOrWhiteSpace(live)||String.Equals(Path.GetFullPath(live),standard,StringComparison.OrdinalIgnoreCase),
           "不支持自定义 CODEX_HOME，以免切换到错误的登录位置。");
        live=Vault.Check(standard);
#endif
        CheckConfig();
        vault=new Vault(Join(baseDir,"accounts"));
        if(File.Exists(vault.FileOf("index")))records=J().Deserialize<List<Saved>>(Vault.Utf.GetString(vault.Get("index")));
        Need(records!=null&&records.All(x=>Regex.IsMatch(x.id,"^[a-f0-9]{32}$"))&&
            records.Select(x=>x.fp).Distinct().Count()==records.Count,"本地账号索引异常。");
    }
    void CheckConfig(){
        Need(Directory.Exists(live),"请先启动 Codex 并登录。");
        string cfg=Vault.Check(Join(live,"config.toml"));
        if(File.Exists(cfg)){
            string s=File.ReadAllText(cfg);
            Need(!Regex.IsMatch(s,@"(?im)^[ \t]*(chatgpt_base_url|openai_base_url|forced_chatgpt_workspace_id)[ \t]*=")
                && !Regex.IsMatch(s,"(?im)^[ \\t]*cli_auth_credentials_store[ \\t]*=[ \\t]*[\"'](?!file[\"'])")
                && !Regex.IsMatch(s,"(?im)^[ \\t]*model_provider[ \\t]*=[ \\t]*[\"'](?!openai[\"'])"),
                "仅支持默认 OpenAI 与文件登录。未改动你的配置。");
        }
    }
    void Save(){vault.Keep("index",Vault.Utf.GetBytes(J().Serialize(records)));}
    Saved Find(string id){var r=records.FirstOrDefault(x=>x.id==id);Need(r!=null);return r;}
    string Identity(string home,CancellationToken cancel=default(CancellationToken)){
        var before=Read(home);
        var u=Bridge.Query(cli,home,false,cancel);
        byte[] after=Read(home);
        Need(Workspace(before)==Workspace(after),"工作区已变化，请重新检查。");
        return Finger(u,after);
    }
    static string Mask(string email){return email.Substring(0,1)+"•••"+email.Substring(email.LastIndexOf('@'));}
    Saved Live(CancellationToken cancel=default(CancellationToken)){
        byte[] before=Read(live);
        Usage u=Bridge.Query(cli,live,false,cancel);
        byte[] after=Read(live);
        Need(Workspace(before)==Workspace(after),"当前工作区已变化，请刷新。");
        string fp=Finger(u,after);
        var match=records.FirstOrDefault(x=>x.fp==fp);
        if(match!=null)return match;
        // A different app can change the active identity. Show it in memory only
        // until the user explicitly registers it or requests a backed-up switch.
        if(ephemeral==null||ephemeral.fp!=fp){
            string name="当前账号";int n=1;
            while(records.Any(x=>x.name==name))name="当前账号 "+(++n);
            ephemeral=new Saved{id=Vault.RandomId(),name=name,fp=fp,mail=Mask(u.email),plan=u.plan};
        }
        return ephemeral;
    }
    void Record(string home,string name,bool add,LoginAttempt login=null){
        var before=Read(home);
        Usage u=Bridge.Query(cli,home,false,login==null?CancellationToken.None:login.Token);
        byte[] b=Read(home);
        Need(Workspace(before)==Workspace(b));
        string fp=Finger(u,b);
        var rec=records.FirstOrDefault(x=>x.fp==fp);
        Need(rec==null||!add,"此账号和工作区已登记，不会覆盖已有登录。");
        Need(!records.Any(x=>x!=rec&&x.name==name),"已有相同备注，请换一个。");
        if(login!=null)login.BeginSave();
        bool fresh=rec==null;
        if(fresh)rec=new Saved{id=Vault.RandomId(),fp=fp};
        rec.name=name;rec.mail=Mask(u.email);rec.plan=u.plan;
        vault.Keep(rec.id,b);
        if(fresh)records.Add(rec);
        Save();
    }
    // Inactive profiles are materialized only for the duration of an official CLI call.
    T Use<T>(Saved rec,Saved current,Func<string,T> fn){
        if(rec==current)return fn(live);
        byte[] bytes=vault.Get(rec.id); Workspace(bytes);
        string dir=vault.CreateRun();
        try {
            Vault.Atomic(Auth(dir),bytes);
            try {return fn(dir);}
            finally {
                byte[] after=Read(dir);
                if(!bytes.SequenceEqual(after)){
                    Need(Workspace(bytes)==Workspace(after)&&Identity(dir)==rec.fp,"续期后身份已变化。请重新登录。");
                    vault.Keep(rec.id,Read(dir));
                }
            }
        } finally { vault.Drop(dir); }
    }
    Card One(Saved r,Saved current){
        var row=new Card{id=r.id,active=r==current,temporary=r==ephemeral,plan=r.plan,mail=r.mail,name=r.name,until=r.until};
        try{
            Usage info=Use(r,current,delegate(string dir){
                var u=Bridge.Query(cli,dir,true);
                Need(Finger(u,Read(dir))==r.fp,"登录身份已改变，请重新登记。");
                return u;
            });
            row.plan=info.plan;row.h=info.h;row.w=info.w;
        }catch(InvalidOperationException ex){row.err=ex.Message;}
        catch{row.err="查询失败，请检查本机登录与网络。";}
        return row;
    }
    static Card[] ReadAll(Saved[] list,Func<Saved,Card> fn){
        var rows=new Card[list.Length];
        Parallel.For(0,list.Length,new ParallelOptions{MaxDegreeOfParallelism=4},i=>rows[i]=fn(list[i]));
        return rows;
    }
    Report Snapshot(string msg){
        var ret=new Report {msg=msg,rows=new Card[0],stamp=Now()};
        Saved current=null;
        try { current=Live(); }
        catch(Exception e){
            ret.msg+=" "+(e is InvalidOperationException?e.Message:"无法检查当前登录。请先核对 Codex 桌面账号。");
        }
        var targets=records.OrderByDescending(r=>r==current).ToList();
        if(current!=null&&current==ephemeral)targets.Insert(0,current);
        ret.rows=ReadAll(targets.ToArray(),k=>One(k,current));
        if(vault.residue)ret.msg+=@" 临时目录清理未完成，请勿分享 %LOCALAPPDATA%\Tongke\accounts 目录。";
        ret.stamp=Now();return ret;
    }
    string Switch(Saved target,Input request){
        Saved current=Live();
        Need(current.id==request.active&&current!=target,"当前账号已改变，请刷新后重试。");
        Need(current!=ephemeral||request.saveCurrent,"请先登记当前登录。");
        var check=One(target,current);
        Need(check.err==null,"无法核验目标账号，请刷新或重新登录。未关闭 Codex。");
        bool running=Desktop.CloseAndWait(cli);
        try{
            Desktop.RequireIdle(cli);
            Need(Live()==current,"当前账号改变，已取消。");
            byte[] old=Read(live), next=vault.Get(target.id);
            Workspace(next);
            vault.Keep(current.id,old);
            if(current==ephemeral){
                records.Add(current);
                try{Save();ephemeral=null;}catch{records.Remove(current);throw;}
            }
            vault.Keep("previous",old);
            Desktop.RequireIdle(cli);
            Need(old.SequenceEqual(Read(live)),"登录文件已变化，切换已取消。");
            Guard.Apply(()=>Vault.Atomic(Auth(live),next),()=>Live()==target,
                ()=>Read(live).SequenceEqual(next),()=>Vault.Atomic(Auth(live),old));
        }catch{
            if(running){try{Desktop.Restart(cli);}catch{}}
            throw;
        }
        bool ok=false;try{ok=Desktop.Restart(cli);}catch{}
        return ok?"登录身份核验通过，已检测到桌面进程。请在 Codex 中核对账号。":
            "已核验新登录，未确认桌面进程启动。请手动打开 Codex。";
    }
    Report Sync(Input req){
        Need(req.confirmed&&req.ids!=null&&req.ids.Length>=1&&req.ids.Length<=6&&
            req.ids.Distinct().Count()==req.ids.Length,"请明确勾选 1 至 6 个不同账号。");
        var selected=req.ids.Select(Find).ToArray();
        var current=Live();
        Need(req.active==current.id,"活动账号已变化，未发送。");
        var rows=ReadAll(selected,r=>One(r,current));
        Need(Guard.Group(rows,Now()),"复查失败，整组未发送。请检查登录、剩余额度和窗口时间。");
        Need(Live()==current,"登录在复查期间发生变化。");
        var bytes=Read(live);
        long start=Now();
        Need(Guard.Group(rows,start));
        Need(bytes.SequenceEqual(Read(live)),"等待期间登录已变化，未发送。");
        var oldLocks=selected.Select(r=>r.until).ToArray();
        foreach(var r in selected)r.until=start+18000;
        try{Save();}catch{for(int i=0;i<selected.Length;i++)selected[i].until=oldLocks[i];throw;}
        var tasks=selected.Select(r=>Task.Factory.StartNew(delegate{
            try{return Use(r,current,d=>Bridge.Probe(cli,d));}catch{return false;}
        },CancellationToken.None,TaskCreationOptions.LongRunning,TaskScheduler.Default)).ToArray();
        Task.WaitAll(tasks);
#if !ENGINE_TESTS
        Thread.Sleep(3000);
#endif
        var after=Snapshot("");
        var times=new List<long>();
        foreach(var r in after.rows){
            int i=Array.IndexOf(req.ids,r.id);if(i<0)continue;
            r.result=tasks[i].Result?"短任务完成":"任务未确认";
            if(r.h!=null&&r.h.t.HasValue){
                long t=r.h.t.Value;times.Add(t);
                r.result+=" · 回读 "+DateTimeOffset.FromUnixTimeSeconds(t).LocalDateTime.ToString("MM/dd HH:mm:ss");
            }else r.result+=" · 未返回时间";
        }
        after.msg="已尝试 "+tasks.Length+" 个账号，任务完成 "+tasks.Count(t=>t.Result)+" 个。"+
            (times.Count==selected.Length&&times.Count>1?"重置时间相差 "+(times.Max()-times.Min())+" 秒。":"")+
            "回读可能为预估值，5 小时内不补发。";
        return after;
    }
    public Report Run(Input req,LoginAttempt login=null){
        if((req.op=="add"||req.op=="renew")&&login==null){
            using(var local=new LoginAttempt(req.ticket,Bridge.LoginMs))return Run(req,local);
        }
        CheckConfig();
        if(req.op=="sync")return Sync(req);
        string msg="";
        string name=(req.name??"").Trim();
        if(req.op=="register"||req.op=="add"||req.op=="rename")
            Need(name.Length>=1&&name.Length<=24&&!name.Any(char.IsControl),"请输入 1 至 24 个字符的备注。");
        switch(req.op){
            case "list":case "refresh":break;
            case "switch":Need(req.confirmed);msg=Switch(Find(req.id),req);break;
            case "register":
                if(!String.IsNullOrEmpty(req.active))Need(Live().id==req.active,"当前登录已变化，请刷新后重试。");
                Record(live,name,false);ephemeral=null;msg="已在本机登记当前账号。";break;
            case "add":
                Need(!records.Any(x=>x.name==name),"已有相同备注，请换一个。");
                Live(login.Token);
                string d=vault.CreateRun();
                try{
                    Bridge.Login(cli,d,login.ShowLink,login.Token);
                    login.Verify();
                    Record(d,name,true,login);
                }finally{vault.Drop(d);}
                msg="新账号已保存，当前登录保持不变。";break;
            case "renew":
                Need(req.confirmed);
                Saved renew=Find(req.id);
                Need(renew!=Live(login.Token),"当前账号请从 Codex 桌面端重新登录。");
                string temp=vault.CreateRun();
                try{
                    Bridge.Login(cli,temp,login.ShowLink,login.Token);
                    login.Verify();
                    Need(Identity(temp,login.Token)==renew.fp,"登录的账号或工作区不符。已保留原记录。");
                    login.BeginSave();
                    vault.Keep(renew.id,Read(temp));
                }finally{vault.Drop(temp);}
                msg="已更新该账号的登录。";break;
            case "rename":
                Need(!records.Any(r=>r.id!=req.id&&r.name==name),"此备注已使用。");
                Find(req.id).name=name;Save();break;
            case "remove":
                Need(req.confirmed);Saved old=Find(req.id);
                Need(Live()!=old,"不能移除当前登录。");
                records.Remove(old);Save();File.Delete(vault.FileOf(old.id));msg="本机账号已移除。上一次切换的恢复备份单独保留。";break;
            default:throw new InvalidOperationException("无法识别此操作。");
        }
        if(login!=null)login.Refresh();
        return Snapshot(msg);
    }
}

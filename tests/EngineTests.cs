#if ENGINE_TESTS
using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Text;
internal static class Desktop {
    public static int close,open;
    public static bool block;
    public static string ResolveCli(){return "fixture";}
    public static bool CloseAndWait(string cli){if(block)throw new InvalidOperationException();close++;return true;}
    public static void RequireIdle(string cli){}
    public static bool Restart(string cli){open++;return true;}
}
internal static class Bridge {
    public const int LoginMs=180000;
    public static string next,live;
    public static Action duringLogin,duringVerification;
    public static int calls;
    public static bool reject,spent;
    public static void Seed(string home,string id){
        File.WriteAllText(Path.Combine(home,"auth.json"),"{\"auth_mode\":\"chatgpt\",\"tokens\":{\"account_id\":\""+id+"\"}}");
    }
    public static string Id(string home){return Engine.Workspace(File.ReadAllBytes(Path.Combine(home,"auth.json")));}
    public static Usage Query(string cli,string home,bool limits,CancellationToken cancel=default(CancellationToken)){
        if(cli!="fixture")throw new Exception("real CLI not permitted");
        cancel.ThrowIfCancellationRequested();
        if(!limits&&home!=live&&duringVerification!=null)duringVerification();
        var id=Id(home);
        if(reject&&id=="A"&&home==live)throw new InvalidOperationException("failure");
        return new Usage{email=id+"@example.invalid",plan="plus",h=new Period{p=spent?60:100},w=new Period{p=45}};
    }
    public static void Login(string cli,string home,Action<string> show,CancellationToken cancel){
        cancel.ThrowIfCancellationRequested();
        show("https://example.invalid/demo?link=never");
        Seed(home,next);
        if(duringLogin!=null)duringLogin();
    }
    public static bool Probe(string cli,string home){Interlocked.Increment(ref calls);return true;}
}
static class EngineTests {
    static int n;
    static void Ok(bool x,string label){if(!x)throw new Exception(label);Console.WriteLine("OK "+label);n++;}
    static bool Stops(Action callback){try{callback();return false;}catch(InvalidOperationException){return true;}}
    static bool Canceled(Action callback){try{callback();return false;}catch(OperationCanceledException){return true;}}
    public static int Main(){
        string path=Path.Combine(Path.GetTempPath(),"SwitchTest-"+Guid.NewGuid().ToString("N"));
        Vault.Private(path);
        try{
            string live=Bridge.live=Path.Combine(path,"fake");
            Directory.CreateDirectory(live);Bridge.Seed(live,"A");
            string accountDir=Path.Combine(path,"accounts");
            Engine e=new Engine(path);Input read=new Input{op="refresh"};
            var a=e.Run(read).rows.Single();
            Ok(a.active&&a.temporary&&!File.Exists(Path.Combine(accountDir,"index.bin")),"no automatic import");
            e.Run(new Input{op="register",active=a.id,name="A"});
            Bridge.next="B";var rows=e.Run(new Input{op="add",name="B"}).rows;
            string aId=rows[0].id,bId=rows[1].id;
            Ok(rows[0].active&&rows.Length==2&&Bridge.Id(live)=="A","separate login");
            Ok(!Encoding.UTF8.GetString(File.ReadAllBytes(Path.Combine(accountDir,aId+".bin"))).Contains("account_id"),"DPAPI at rest");
            Ok(Stops(()=>e.Run(new Input{op="remove",id=aId,confirmed=true})),"active removal blocked");
            Ok(Stops(()=>e.Run(new Input{op="add",name="duplicate"})),"duplicates refused");
            Bridge.Seed(live,"C");
            rows=new Engine(path).Run(read).rows;
            Ok(rows.Length==3&&rows[0].temporary&&rows.All(x=>x.h!=null&&x.w!=null),"external sign-in preserves every row");
            rows=e.Run(read).rows;
            Input sw=new Input{op="switch",active=rows[0].id,id=bId,confirmed=true};
            Ok(Stops(()=>e.Run(sw))&&Desktop.close==0,"explicit registration consent required");
            sw.saveCurrent=true;
            Desktop.block=true;
            Ok(Stops(()=>e.Run(sw))&&Bridge.Id(live)=="C","busy desktop leaves login unchanged");
            Desktop.block=false;
            rows=e.Run(sw).rows;
            Ok(rows[0].id==bId&&rows.Length==3&&Desktop.open==1&&Bridge.Id(live)=="B","register, switch, verify, restart");
            var vault=new Vault(accountDir);
            Ok(Engine.Workspace(vault.Get("previous"))=="C","backup preserved");
            Ok(Stops(()=>e.Run(sw))&&Desktop.close==1,"stale switch refused");
            Bridge.reject=true;
            Ok(Stops(()=>e.Run(new Input{op="switch",id=aId,active=bId,confirmed=true}))&&Bridge.Id(live)=="B"&&Desktop.open==2,"verify failure rolls back and reopens");
            Bridge.reject=false;
            bool restored=false;
            Ok(Stops(()=>Guard.Apply(()=>{},()=>false,()=>false,()=>restored=true))&&!restored,"external write not rolled back");
            Input sync=new Input{op="sync",active=bId,ids=new[]{aId,bId}};
            Ok(Stops(()=>e.Run(sync))&&Bridge.calls==0,"unconfirmed probe blocked");
            sync.confirmed=true;Bridge.spent=true;
            Ok(Stops(()=>e.Run(sync))&&Bridge.calls==0,"group not ready");
            Bridge.spent=false;
            e.Run(sync);Ok(Bridge.calls==2,"one mock invocation per selected account");
            Ok(Stops(()=>new Engine(path).Run(sync))&&Bridge.calls==2,"cooldown after restart");
            Bridge.next="C";
            Ok(Stops(()=>e.Run(new Input{op="renew",id=aId,confirmed=true}))&&Engine.Workspace(vault.Get(aId))=="A","wrong re-login preserved old record");
            var keepIndex=File.ReadAllBytes(vault.FileOf("index"));
            var keepA=File.ReadAllBytes(vault.FileOf(aId));
            using(var login=new LoginAttempt("cancel-add",Bridge.LoginMs)){
                Bridge.next="D";
                Bridge.duringLogin=delegate{
                    Ok(login.Read().phase=="waiting"&&login.Read().url!=null,"link available only while waiting");
                    login.Cancel();
                };
                Ok(Canceled(()=>e.Run(new Input{op="add",name="D"},login))&&login.Read().url==null,"late success after cancel rejected");
                Bridge.duringLogin=null;
            }
            using(var login=new LoginAttempt("cancel-renew",Bridge.LoginMs)){
                Bridge.next="A";
                Bridge.duringVerification=delegate{login.Cancel();};
                Ok(Canceled(()=>e.Run(new Input{op="renew",id=aId,confirmed=true},login)),"cancel before save still stops renewal");
                Bridge.duringVerification=null;
            }
            Ok(keepIndex.SequenceEqual(File.ReadAllBytes(vault.FileOf("index")))&&keepA.SequenceEqual(File.ReadAllBytes(vault.FileOf(aId)))&&Bridge.Id(live)=="B","cancel preserved vault, index and selected account");
            using(var login=new LoginAttempt("retry",Bridge.LoginMs)){
                var report=e.Run(new Input{op="renew",id=aId,confirmed=true},login);
                Ok(report.rows.Length==3&&!login.Cancel()&&login.Read().url==null,"successful retry cannot be canceled after commit");
            }
            using(var login=new LoginAttempt("duplicate",Bridge.LoginMs)){
                Ok(Stops(()=>e.Run(new Input{op="add",name="A"},login))&&login.Read().url==null,"duplicate label rejected before requesting link");
            }
            Ok(Directory.GetDirectories(accountDir).Length==0,"private temporary homes cleaned");
            Ok(Stops(()=>Engine.Workspace(Encoding.UTF8.GetBytes("{\"tokens\":{\"account_id\":\"A\"},\"other_sessions\":[{}]}"))),"multiple logins protected");
            Ok(!Guard.Ready(new Card{w=new Period{p=99}},1),"missing five-hour window blocked");
            Console.WriteLine(n+" engine checks passed");return 0;
        }finally{
            if(Path.GetDirectoryName(path)==Path.GetTempPath().TrimEnd('\\')&&Path.GetFileName(path).StartsWith("SwitchTest-"))Directory.Delete(path,true);
        }
    }
}
#endif

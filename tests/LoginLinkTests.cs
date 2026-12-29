// Opt-in integration check. No URL leaves this process. Never opens a browser,
// copies a URL, completes authorization, or reads the user's Codex home.
using System;
using System.IO;
using System.Diagnostics;
using System.Threading;
public class Period { public int p; public long? t; }
public class Usage { public string email,plan; public Period h,w; }
internal static class LoginLinkTests {
    static int Main(string[] args) {
        if(args.Length!=1||args[0]!="--cancel-only")return 8;
        string root=Path.GetFullPath(Path.GetTempPath()).TrimEnd('\\');
        string tmp=Path.Combine(root,"SwitcherLoginTest-"+Guid.NewGuid().ToString("N"));
        string previous=null;
        try {
            string cli=Desktop.ResolveCli();
            for(int n=1;n<=2;n++){
                string dir=Directory.CreateDirectory(Path.Combine(tmp,"attempt-"+n)).FullName;
                bool received=false;
                var clock=new Stopwatch();
                using(var cancel=new CancellationTokenSource()){
                    try{
                        Bridge.Login(cli,dir,delegate(string url){
                            received=Bridge.LoginUrl(url)&&url!=previous;
                            previous=url;
                            clock.Start();
                            cancel.CancelAfter(180);
                        },cancel.Token);
                        return 2;
                    }catch(OperationCanceledException){
                        if(!received||!clock.IsRunning||clock.ElapsedMilliseconds>4000||
                           File.Exists(Path.Combine(dir,"auth.json")))return 3;
                    }
                }
                Console.WriteLine("PASS: separate official link #{0}, canceled after {1} ms, no login saved",n,clock.ElapsedMilliseconds);
            }
            return 0;
        }catch(InvalidOperationException ex){
            Console.Error.WriteLine(ex.Message.Contains("链接") && ex.Message.Length<80 && !ex.Message.Contains("http") ? ex.Message : "Link check failed");return 4;
        }catch(Exception e){Console.Error.WriteLine(e.GetType().Name);return 5;}
        finally{
            if(Path.GetDirectoryName(tmp)==root && Path.GetFileName(tmp).StartsWith("SwitcherLoginTest-") && Directory.Exists(tmp))
                Directory.Delete(tmp,true);
        }
    }
}

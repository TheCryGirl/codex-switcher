using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;

// All links and fake apps live under build. The user's Startup folder is never
// passed to this test. The fake app records only its own working directory.
internal static class StartupTests {
    static int checks;
    static void Check(bool pass,string name) {
        if(!pass)throw new Exception(name);
        Console.WriteLine("OK "+name);
        checks++;
    }
    static bool Refused(Action action) {
        try{action();return false;}catch(InvalidOperationException){return true;}catch(IOException){return true;}
    }
    static void ForeignLink(string path,string target,string args) {
        dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell",true));
        dynamic item=shell.CreateShortcut(path);
        try{
            item.TargetPath=target;
            item.Arguments=args;
            item.Description="独立快捷方式";
            item.Save();
        }finally{
            Marshal.FinalReleaseComObject((object)item);
            Marshal.FinalReleaseComObject((object)shell);
        }
    }
    [STAThread]
    static int Main(string[] args) {
        string self=Assembly.GetExecutingAssembly().Location;
        if(args.Length!=0){
            string bin=Path.GetDirectoryName(self);
            if(args.Length!=1||args[0]!="--startup"||
                !File.Exists(Path.Combine(bin,"fixture.flag")))return 12;
            File.WriteAllText(Path.Combine(bin,"launched.txt"),Environment.CurrentDirectory);
            return 0;
        }
        string root=Path.Combine(Path.GetFullPath("build"),"startup-test-"+Guid.NewGuid().ToString("N"));
        string start=Path.Combine(root,"模拟 启动");
        string a=Path.Combine(root,"桌面 路径");
        string b=Path.Combine(root,"安装 路径");
        string portable=Path.Combine(a,"Codex切换器.exe");
        string installed=Path.Combine(b,"Codex切换器.exe");
        string run=Path.Combine(a,"launched.txt"),flag=Path.Combine(a,"fixture.flag");
        var item=new LoginStartup(start,portable);
        var second=new LoginStartup(start,installed);
        Directory.CreateDirectory(a);Directory.CreateDirectory(b);
        try{
            File.Copy(self,portable);
            File.Copy(self,installed);
            File.WriteAllText(flag,"fixture");
            Check(item.Read()==LoginStartup.State.Off&&!Directory.Exists(start),"reading status makes no changes");
            item.SetEnabled(false);
            Check(!Directory.Exists(start),"disabled by default");
            item.SetEnabled(true);
            Check(item.Read()==LoginStartup.State.On&&File.Exists(item.Link),"enable and verify a real Windows shortcut");
            var same=new LoginStartup(start,portable);
            Check(same.Read()==LoginStartup.State.On,"state survives restart");
            same.SetEnabled(true);
            Check(Directory.GetFiles(start).Length==1&&Directory.GetFiles(root,"*.lnk").Length==0,"repeat enabling creates no duplicate");
            using(var helper=Process.Start(new ProcessStartInfo(item.Link){
                WindowStyle=ProcessWindowStyle.Hidden, UseShellExecute=true
            })){
                Check(helper!=null&&helper.WaitForExit(7000)&&helper.ExitCode==0&&File.Exists(run),
                    "shortcut launches the isolated app with --startup");
            }
            Check(String.Equals(File.ReadAllText(run),a,StringComparison.OrdinalIgnoreCase),"working directory supports spaces and Chinese");
            bool removed=false;
            second.RemoveForUninstall(p=>removed=true);
            Check(!removed&&second.Read()==LoginStartup.State.OtherCopy,"uninstall leaves portable startup alone");
            Check(Refused(()=>second.SetEnabled(false))&&item.Read()==LoginStartup.State.On,
                "another copy cannot silently disable startup");
            second.SetEnabled(true);
            Check(second.Read()==LoginStartup.State.On&&item.Read()==LoginStartup.State.OtherCopy,
                "explicitly transfer startup to the installed copy");
            second.RemoveForUninstall(delegate(string p){
                Check(p==item.Link,"uninstaller receives only its own shortcut");
                File.Delete(p);
            });
            Check(second.Read()==LoginStartup.State.Off,"uninstall cleanup");
            item.SetEnabled(true);File.Delete(item.Link);
            Check(item.Read()==LoginStartup.State.Off&&!File.Exists(item.Link),"external removal stays off");
            item.SetEnabled(true);item.SetEnabled(false);item.SetEnabled(false);
            Check(!File.Exists(item.Link),"disable is idempotent");
            ForeignLink(item.Link,portable,"--startup");
            byte[] original=File.ReadAllBytes(item.Link);
            Check(item.Read()==LoginStartup.State.Conflict,"unowned link to same target detected");
            Check(Refused(()=>item.SetEnabled(true))&&Refused(()=>item.SetEnabled(false)),
                "same-name shortcut cannot be replaced or removed");
            item.RemoveForUninstall(p=>removed=true);
            Check(!removed&&Convert.ToBase64String(original)==Convert.ToBase64String(File.ReadAllBytes(item.Link)),
                "unneeded uninstall is non-destructive");
            File.Delete(item.Link);
            Directory.CreateDirectory(item.Link);
            Check(Refused(()=>item.SetEnabled(true))&&Directory.Exists(item.Link),"conflicting directory is retained");
            Directory.Delete(item.Link,false);
            File.Delete(portable);
            Check(Refused(()=>item.SetEnabled(true))&&!File.Exists(item.Link),"missing executable creates no startup item");
            Console.WriteLine(checks+" startup checks passed");
            return 0;
        }catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
        finally{
            foreach(string f in new[]{item.Link,run,flag,portable,installed})if(File.Exists(f))File.Delete(f);
            foreach(string dir in new[]{item.Link,a,b,start,root})if(Directory.Exists(dir))Directory.Delete(dir,false);
        }
    }
}

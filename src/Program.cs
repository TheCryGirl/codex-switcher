using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Runtime.CompilerServices;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
[assembly: AssemblyTitle("Codex切换器")]
[assembly: AssemblyDescription("Codex切换器")]
[assembly: AssemblyCompany("Codex切换器")]
[assembly: AssemblyProduct("Codex切换器")]
[assembly: AssemblyVersion("0.2.2.0")]
[assembly: AssemblyFileVersion("0.2.2.0")]

internal static class Program {
    internal const string Title="Codex切换器";
    internal static string BaseDir, Profile;
    internal static byte[] Resource(string name){
        using(var s=Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
        using(var mem=new MemoryStream()){s.CopyTo(mem);return mem.ToArray();}
    }
    internal static string TextOf(string name){return Vault.Utf.GetString(Resource(name)).TrimStart('\ufeff');}
    static Assembly Find(object sender, ResolveEventArgs e){
        string name=new AssemblyName(e.Name).Name;
        if(name=="Microsoft.Web.WebView2.Core"||name=="Microsoft.Web.WebView2.WinForms")
            return Assembly.Load(Resource(name+".dll"));
        return null;
    }
    [STAThread]
    static int Main(string[] args){
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        bool test=args.Contains("--self-test"), demo=test||args.Contains("--demo");
        bool inTray=args.Contains(LoginStartup.Argument);
        string key=@"Local\CodexSwitcher."+(test?"Test":demo?"Demo":"Local");
        bool first;
        using(var mutex=new Mutex(true,key,out first)){
            if(!first){
                if(inTray)return 0;
                try{using(var signal=EventWaitHandle.OpenExisting(key+".Open"))signal.Set();}
                catch(WaitHandleCannotBeOpenedException){}
                return 0;
            }
            try{
                AppDomain.CurrentDomain.AssemblyResolve+=Find;
                BaseDir=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Tongke");
                Profile=Path.Combine(BaseDir,test?"TestBrowser":demo?"DemoBrowser":"Browser");
                Directory.CreateDirectory(Vault.Check(BaseDir));
                byte[] binary=Resource("WebView2Loader.dll");
                string folder=Vault.Check(Path.Combine(BaseDir,"runtime",Vault.Hash(binary).Substring(0,18)));
                Vault.Private(folder);
                string path=Vault.Check(Path.Combine(folder,"WebView2Loader.dll"));
                if(!File.Exists(path)||!File.ReadAllBytes(path).SequenceEqual(binary))Vault.Atomic(path,binary);
                return Run(key,folder,demo,test,inTray);
            }catch(Exception ex){
                if(test||inTray){Console.Error.WriteLine(ex.GetType().Name);return 10;}
                MessageBox.Show("无法启动。请检查 Microsoft Edge WebView2 运行时和当前用户的本地目录权限。\n"+ex.GetType().Name,Title);
                return 10;
            }finally{mutex.ReleaseMutex();}
        }
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    static int Run(string key,string folder,bool demo,bool test,bool inTray){
        CoreWebView2Environment.SetLoaderDllFolderPath(folder);
        using(var signal=new EventWaitHandle(false,EventResetMode.AutoReset,key+".Open"))
        using(var form=new MainForm(demo,test,signal,inTray)){
            Application.Run(form);
            return form.ExitCode;
        }
    }
}

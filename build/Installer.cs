// Codex切换器 — .NET Framework 4.8, C# 5. Built twice, first as a small uninstaller.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

#if INSTALLER
[assembly: AssemblyTitle("Codex切换器-安装包")]
#else
[assembly: AssemblyTitle("卸载 Codex切换器")]
#endif
[assembly: AssemblyProduct("Codex切换器")]
[assembly: AssemblyVersion("0.2.2.0")]
[assembly: AssemblyFileVersion("0.2.2.0")]

internal static class Setup {
    const string Label = "Codex切换器", Version = "0.2.2";
    const string Marker = "CodexSwitcher.Desktop.9f71ff7b-430d-4cdb-b435-11de624ccf7f";
    const string Key = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\CodexSwitcher.Desktop";
    const string App = Label + ".exe", Remove = "Uninstall.exe", Receipt = ".codex-switcher-install";
    static string Home { get { return Path.Combine(Special(Environment.SpecialFolder.LocalApplicationData), "Programs", Label); } }
    static string FileAt(string name) { return Path.Combine(Home, name); }
    static string Special(Environment.SpecialFolder folder) {
        string dir = Environment.GetFolderPath(folder, Environment.SpecialFolderOption.DoNotVerify);
        Check(!String.IsNullOrWhiteSpace(dir) && Path.IsPathRooted(dir), "找不到 Windows 用户目录。");
        return dir;
    }
    static string Shortcut(bool desktop) {
        return Path.Combine(Special(desktop ? Environment.SpecialFolder.DesktopDirectory : Environment.SpecialFolder.Programs), Label + ".lnk");
    }
    static void Check(bool ok, string issue) { if (!ok) throw new InvalidOperationException(issue); }
    static void Plain(string path) {
        for (string p = Path.GetFullPath(path); p != null; p = Path.GetDirectoryName(p)) {
            try { Check((File.GetAttributes(p) & FileAttributes.ReparsePoint) == 0, "遇到链接或重定向目录，已停止。\n" + p); }
            catch (FileNotFoundException) {}
            catch (DirectoryNotFoundException) {}
        }
    }
    static void Idle() {
        const string busy = "请从系统托盘退出 Codex切换器及演示版，然后重试。";
        foreach (string name in new[]{@"Local\CodexSwitcher.Local", @"Local\CodexSwitcher.Demo"}) {
            Mutex mutex;
            if (Mutex.TryOpenExisting(name, out mutex)) { mutex.Dispose(); throw new InvalidOperationException(busy); }
        }
        Process[] all = Process.GetProcessesByName(Label);
        try { Check(all.Length == 0, busy); }
        finally { foreach (Process p in all) p.Dispose(); }
    }
    static string Digest(string path) {
        using (FileStream input = File.OpenRead(path))
        using (SHA256 sha = SHA256.Create())
            return BitConverter.ToString(sha.ComputeHash(input)).Replace("-", "");
    }
    static bool Same(string a, string b) { return String.Equals(a, b, StringComparison.OrdinalIgnoreCase); }
    static bool Prior(out bool desk) {
        desk = false;
        foreach (string file in new[]{Receipt, App, Remove}) Plain(FileAt(file));
        bool installed = File.Exists(FileAt(Receipt));
        using (RegistryKey k = Registry.CurrentUser.OpenSubKey(Key)) {
            if (k != null) Check(installed && (string)k.GetValue("Owner") == Marker &&
                Same(k.GetValue("InstallLocation") as string, Home), "检测到其他程序的卸载记录，未修改。");
        }
        if (!installed) {
            Check(!File.Exists(FileAt(App)) && !File.Exists(FileAt(Remove)), "安装目录已有同名文件，无法确认来源，未覆盖。");
            return false;
        }
        string[] r = File.ReadAllLines(FileAt(Receipt));
        Check(r.Length == 5 && r[0] == Marker && (r[4] == "0" || r[4] == "1"), "本地安装记录不完整。");
        for (int i = 0; i < 2; i++) {
            string path = FileAt(i == 0 ? App : Remove);
            Check(!File.Exists(path) || Same(r[i+2], Digest(path)), "已安装文件与记录不符，未覆盖或删除。\n" + path);
        }
        desk = r[4] == "1";
        return true;
    }
    static void Link(string path, bool create) {
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell", true));
        dynamic item = shell.CreateShortcut(path);
        try {
            if (create) {
                item.TargetPath = FileAt(App);
                item.WorkingDirectory = Home;
                item.IconLocation = FileAt(App) + ",0";
                item.Description = Label;
                item.Save();
            } else {
                Check(Same((string)item.TargetPath, FileAt(App)) && String.IsNullOrEmpty((string)item.Arguments),
                    "同名快捷方式指向其他目标，未改动。\n" + path);
            }
        } finally { Marshal.FinalReleaseComObject(item); Marshal.FinalReleaseComObject(shell); }
    }

    // Only exact, checked file names enter this transaction. Backups stay on the same volume.
    sealed class Change : IDisposable {
        readonly List<Action> undo = new List<Action>();
        readonly List<string> leftover = new List<string>();
        public bool committed;
        public string Temp(string near, string ext) {
            string p = Path.Combine(Path.GetDirectoryName(near), ".tk-" + Guid.NewGuid().ToString("N") + ext);
            leftover.Add(p);
            return p;
        }
        public void Swap(string path, string source) {
            Plain(path);
            if (File.Exists(path)) {
                string bak = Temp(path, ".bak");
                if (source == null) File.Move(path, bak);
                else File.Replace(source, path, bak);
                undo.Add(delegate {
                    if (source == null) File.Move(bak, path);
                    else File.Replace(bak, path, null);
                });
            } else if (source != null) {
                File.Move(source, path);
                undo.Add(delegate { File.Delete(path); });
            }
        }
        public void EnsureLink(bool desktop, bool owned, bool want) {
            if (!owned && !want) return;
            string path = Shortcut(desktop);
            Plain(path);
            if (File.Exists(path)) {
                Check(owned, "已有同名快捷方式，请先核对。\n" + path);
                Link(path, false);
                if (!want) Swap(path, null);
            } else if (want) {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                string temp = Temp(path, ".lnk");
                Link(temp, true);
                Swap(path, temp);
            }
        }
        public void Dispose() {
            // One locked shortcut must not prevent restoring the rest of the application.
            if (!committed) {
                Exception failure = null;
                for (int i = undo.Count - 1; i >= 0; i--) {
                    try { undo[i](); }
                    catch (Exception e) { if (failure == null) failure = e; }
                }
                if (failure != null)
                    throw new IOException("部分文件未能还原，已保留备份。\n" + failure.Message, failure);
            }
            foreach (string p in leftover) { try { File.Delete(p); } catch (IOException) {} catch (UnauthorizedAccessException) {} }
        }
    }

#if INSTALLER
    static void CopyResource(string name, string hash, string path) {
        using (Stream input = Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
        using (SHA256 sha = SHA256.Create()) {
            Check(input != null, "缺少安装资源。");
            if (path != null) {
                using (FileStream dst = new FileStream(path, FileMode.CreateNew, FileAccess.Write)) {
                    input.CopyTo(dst);
                    dst.Flush(true);
                }
                Check(Same(hash, Digest(path)), "程序文件校验不通过。");
            } else Check(Same(hash, BitConverter.ToString(sha.ComputeHash(input)).Replace("-", "")), "安装包校验不通过。");
        }
    }
    static void Package(string dir) {
        if (dir != null) {
            dir = Path.GetFullPath(dir);
            Plain(dir);
            Check(!Directory.Exists(dir) && !File.Exists(dir), "提取目录已存在。");
            Directory.CreateDirectory(dir);
        }
        CopyResource("CodexSwitcher.App", Digests.MainFile, dir == null ? null : Path.Combine(dir,App));
        CopyResource("CodexSwitcher.Remove", Digests.Remover, dir == null ? null : Path.Combine(dir,Remove));
    }
    static void Register() {
        var values = new Dictionary<string, object> {
            {"Owner", Marker}, {"DisplayName", Label}, {"DisplayVersion", Version},
            {"DisplayIcon", FileAt(App)}, {"InstallLocation", Home},
            {"UninstallString", "\"" + FileAt(Remove) + "\""}, {"NoModify", 1}, {"NoRepair", 1},
            {"EstimatedSize", (int)((new FileInfo(FileAt(App)).Length + new FileInfo(FileAt(Remove)).Length + 1023)/1024)}
        };
        using (RegistryKey old = Registry.CurrentUser.OpenSubKey(Key))
        using (RegistryKey k = Registry.CurrentUser.CreateSubKey(Key)) {
            var previous = new Dictionary<string,object>();
            try {
                foreach (var pair in values) {
                    previous[pair.Key] = k.GetValue(pair.Key);
                    k.SetValue(pair.Key, pair.Value);
                }
            } catch {
                if (old == null) Registry.CurrentUser.DeleteSubKey(Key, false);
                else foreach (var pair in previous) {
                    if (pair.Value == null) k.DeleteValue(pair.Key, false); else k.SetValue(pair.Key,pair.Value);
                }
                throw;
            }
        }
    }
    static void Install(bool desktop) {
        Idle();
        bool desk, prior = Prior(out desk);
        Directory.CreateDirectory(Home);
        using (var c = new Change()) {
            string app = c.Temp(FileAt(App),".tmp"), remove = c.Temp(FileAt(Remove),".tmp"), info = c.Temp(FileAt(Receipt),".tmp");
            CopyResource("CodexSwitcher.App", Digests.MainFile, app);
            CopyResource("CodexSwitcher.Remove", Digests.Remover, remove);
            File.WriteAllLines(info, new[]{Marker,Version,Digests.MainFile,Digests.Remover,desktop ? "1" : "0"});
            Idle();
            c.Swap(FileAt(App),app);
            c.Swap(FileAt(Remove),remove);
            c.Swap(FileAt(Receipt),info);
            c.EnsureLink(false,prior,true);
            c.EnsureLink(true,desk,desktop);
            Register();
            c.committed = true;
        }
    }
#else
    static void Uninstall() {
        Idle();
        bool desk;
        Check(Prior(out desk), "未找到本用户的安装记录。");
        using (var c = new Change()) {
            c.EnsureLink(false,true,false);
            c.EnsureLink(true,desk,false);
            LoginStartup.ForUser(FileAt(App)).RemoveForUninstall(path => c.Swap(path,null));
            foreach (string name in new[]{App,Remove,Receipt}) c.Swap(FileAt(name),null);
            Registry.CurrentUser.DeleteSubKey(Key,false);
            c.committed = true;
        }
        try { Directory.Delete(Home,false); } catch (IOException) {} catch (UnauthorizedAccessException) {}
    }
#endif

    [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
    [STAThread] static int Main(string[] args) {
        bool cli = args.Length > 0;
        try {
#if INSTALLER
            if (args.Length == 1 && args[0] == "--verify") { Package(null); return 0; }
            if (args.Length == 2 && args[0] == "--extract") { Package(args[1]); return 0; }
            if (cli) return 2;
#else
            // A tiny copy under the user's Temp can uninstall the original while running.
            if (!cli) {
                Check(Same(Application.ExecutablePath, FileAt(Remove)), "请从已安装的应用中运行卸载。");
                string tmp = Path.Combine(Path.GetTempPath(), "CodexSwitcher-Uninstall-"+Guid.NewGuid().ToString("N")+".exe");
                Plain(tmp);
                File.Copy(Application.ExecutablePath,tmp,false);
                Process.Start(new ProcessStartInfo(tmp, "--remove " + Process.GetCurrentProcess().Id) { UseShellExecute=false });
                return 0;
            }
            int parent;
            if (args.Length != 2 || args[0] != "--remove" || !Int32.TryParse(args[1],out parent)) return 2;
            cli = false;
            try { using (Process p = Process.GetProcessById(parent)) Check(p.WaitForExit(6000), "原进程未退出。"); }
            catch (ArgumentException) {}
#endif
            SetProcessDPIAware();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            bool first;
            using (var mutex = new Mutex(true,@"Local\CodexSwitcher.Setup",out first)) {
                Check(first,"另一个安装或卸载窗口已打开。");
                bool desktop, installed = Prior(out desktop);
#if INSTALLER
                using (Form f = Window(installed, desktop)) Application.Run(f);
#else
                Check(installed,"未找到本用户的安装记录。");
                if (MessageBox.Show("要卸载 Codex切换器 吗？\n\n移除程序、安装记录、快捷方式和本安装版的开机自启项。\n保留全部账号、其他设置和 Codex 登录。",
                    Label,MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2) == DialogResult.Yes) {
                    Uninstall();
                    MessageBox.Show(@"已卸载 Codex切换器。原账号数据保留在 %LOCALAPPDATA%\Tongke\accounts。",Label);
                }
#endif
            }
            return 0;
        } catch (Exception e) {
            if (!cli) MessageBox.Show(e.Message,Label,MessageBoxButtons.OK,MessageBoxIcon.Warning);
            return 1;
        }
    }
#if INSTALLER
    static Form Window(bool prior, bool desktop) {
        var f = new Form {
            Text = "安装 Codex切换器", Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath),
            AutoScaleMode = AutoScaleMode.None,
            ClientSize = new Size(540,338), BackColor = Color.White, ForeColor = Color.FromArgb(30,47,59),
            Font = new Font("Microsoft YaHei UI",10F), StartPosition = FormStartPosition.CenterScreen,
            FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false
        };
        var teal = Color.FromArgb(0,111,93);
        var title = new Label {Text = Label, Font = new Font(f.Font.FontFamily,19F,FontStyle.Bold), ForeColor=teal};
        var hint = new Label {Text = "账号管理与额度查询     ·     v" + Version + "     ·     Windows x64"};
        var main = new Label {Text = prior ? "更新或修复当前用户的安装，保留账号和设置。" : "只为当前用户安装，并添加到开始菜单。"};
        var path = new TextBox { Text=Home, ReadOnly=true, BorderStyle=BorderStyle.FixedSingle, BackColor=Color.WhiteSmoke };
        var opt = new CheckBox {Text="在桌面创建快捷方式", Checked=desktop};
        var status = new Label {Text = "如已运行 Codex切换器，请先从托盘退出。安装不会切换账号。", ForeColor=Color.DimGray};
        var cancel = new Button {Text="取消",DialogResult=DialogResult.Cancel,FlatStyle=FlatStyle.Flat};
        var go = new Button {Text=prior ? "更新安装" : "立即安装", BackColor=teal,ForeColor=Color.White, FlatStyle=FlatStyle.Flat};
        go.FlatAppearance.BorderSize = 0;
        cancel.FlatAppearance.BorderColor = Color.Gainsboro;
        var image = new PictureBox {Image=f.Icon.ToBitmap(),SizeMode=PictureBoxSizeMode.Zoom};
        f.SuspendLayout();
        image.SetBounds(25,24,48,48); title.SetBounds(86,13,310,40); hint.SetBounds(88,55,440,25);
        main.SetBounds(26,100,488,26); path.SetBounds(28,131,484,30); opt.SetBounds(28,170,484,32);
        status.SetBounds(26,210,490,54); cancel.SetBounds(273,274,100,39); go.SetBounds(385,274,127,39);
        f.Controls.AddRange(new Control[]{image,title,hint,main,path,opt,status,cancel,go});
        f.AcceptButton=go; f.CancelButton=cancel;
        bool done=false;
        go.Click += delegate {
            if (done) { f.Close(); return; }
            try {
                f.UseWaitCursor=true;
                status.Text="正在校验并安装…"; status.Refresh();
                Install(opt.Checked);
                done=true; opt.Enabled=false; cancel.Visible=false;
                status.Text="安装完成。请从开始菜单打开「Codex切换器」。";
                status.ForeColor=teal; go.Text="完成";
            } catch(Exception ex) {
                status.Text="安装未完成。请检查提示后重试。";
                MessageBox.Show(f,ex.Message,Label,MessageBoxButtons.OK,MessageBoxIcon.Warning);
            } finally { f.UseWaitCursor=false; }
        };
        float dpi;
        using (Graphics canvas=f.CreateGraphics()) dpi=canvas.DpiX / 96f;
        if (Math.Abs(dpi-1f)>0.01f) {
            f.ClientSize=new Size((int)(540*dpi),(int)(338*dpi));
            foreach(Control ctrl in f.Controls) {
                Rectangle r=ctrl.Bounds;
                ctrl.SetBounds((int)(r.Left*dpi),(int)(r.Top*dpi),(int)(r.Width*dpi),(int)(r.Height*dpi));
            }
        }
        f.Shown += delegate { go.Focus(); path.Select(0,0); };
        f.ResumeLayout(true);
        return f;
    }
#endif
}

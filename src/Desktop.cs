using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

// Windows Store Codex. Never operate on a process just because its name matches.
internal static class Desktop
{
    const string Family = "OpenAI.Codex_2p2nqsd0c76g0";
    internal const string AppId = Family + "!App";
    const string NotFound = "找不到当前用户注册的微软商店版 Codex。请确认已安装并完成更新。";
    const string Busy = "检测到独立 Codex CLI 或其他切换器的后台任务。请先保存工作，退出独立 CLI 和旧切换器，再重试。";
    const string Unknown = "无法确认 Codex 进程归属。请完全退出桌面端和 CLI 再重试。";
    const string Changed = "检测到不同版本的 Codex 或安装位置已改变。请关闭旧版本并重新打开 Codex切换器。";

    static bool Same(string a, string b)
    {
        return String.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    }

    public static string ResolveCli()
    {
        // Use the user's registered package, not PATH, version sorting or a search of WindowsApps.
        int count = 0, chars = 0;
        int rc = GetPackagesByPackageFamily(Family, ref count, null, ref chars, IntPtr.Zero);
        if (rc != 122 || count < 1 || chars < 1) throw new InvalidOperationException(NotFound);
        IntPtr[] names = new IntPtr[count];
        IntPtr buffer = Marshal.AllocHGlobal(checked(chars * 2));
        try
        {
            if (GetPackagesByPackageFamily(Family, ref count, names, ref chars, buffer) != 0)
                throw new InvalidOperationException(Changed);
            string result = null;
            for (int i = 0; i < count; ++i)
            {
                string full = Marshal.PtrToStringUni(names[i]);
                int length = 0;
                if (GetPackagePathByFullName(full, ref length, null) != 122) continue;
                StringBuilder path = new StringBuilder(length);
                if (GetPackagePathByFullName(full, ref length, path) != 0) continue;
                string app = Path.Combine(path.ToString(), "app");
                string cli = Path.Combine(app, "resources", "codex.exe");
                if (!File.Exists(cli) || !File.Exists(Path.Combine(app, "ChatGPT.exe"))) continue;
                if (result != null && !Same(result, cli)) throw new InvalidOperationException(Changed);
                result = cli;
            }
            if (result == null) throw new InvalidOperationException(NotFound);
            return result;
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    public static bool CloseAndWait(string cli) { return Close(cli, new Windows()); }
    public static void RequireIdle(string cli) { Idle(cli, new Windows()); }

    // A running app confirms activation only. The caller must verify the selected login separately.
    public static bool Restart(string cli)
    {
        try { return Reopen(cli, new Windows()); }
        catch (InvalidOperationException) { return false; }
        catch (System.ComponentModel.Win32Exception) { return false; }
    }

    // Process control has a narrow seam for tests. There is deliberately no kill operation.
    internal sealed class Item
    {
        internal int Id, Parent;
        internal long Created;
        internal string Image, Identity;
        internal bool HasWindow;
    }

    internal interface Platform
    {
        string RegisteredCli();
        List<Item> Snapshot();
        bool RequestTrayExit(string cli, List<Item> targets);
        void RequestClose(Item target);
        bool Activate();
        void Wait();
    }

    static void Validate(string cli, Platform os)
    {
        if (String.IsNullOrEmpty(cli) || !Same(cli, os.RegisteredCli()))
            throw new InvalidOperationException(Changed);
    }

    // Exit may briefly leave an orphaned app-server. It is safe to wait for it,
    // never safe to write credentials while any such process remains.
    static List<Item> Inspect(string cli, Platform os, bool beforeClose, out bool occupied)
    {
        string gui = Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(cli)), "ChatGPT.exe");
        Dictionary<int, Item> windows = new Dictionary<int, Item>();
        Dictionary<int, Item> commands = new Dictionary<int, Item>();
        foreach (Item p in os.Snapshot())
        {
            if (Same(p.Image, gui))
            {
                if (!Same(p.Identity, AppId)) throw new InvalidOperationException(Unknown);
                windows[p.Id] = p;
            }
            else if (Same(p.Image, cli))
            {
                if (!Same(p.Identity, AppId)) throw new InvalidOperationException(Busy);
                commands[p.Id] = p;
            }
            else if (Same(Path.GetFileName(p.Image), "codex.exe") ||
                     Same(p.Identity, AppId) ||
                     p.Image.IndexOf(@"\OpenAI.Codex_", StringComparison.OrdinalIgnoreCase) >= 0)
                throw new InvalidOperationException(Changed);
            // An unrelated ChatGPT.exe is not the registered Codex desktop.
        }
        occupied = windows.Count + commands.Count > 0;
        if (beforeClose)
        {
            foreach (Item child in commands.Values)
            {
                Item cursor = child, parent;
                int remaining = commands.Count;
                while (commands.TryGetValue(cursor.Parent, out parent))
                {
                    if (--remaining < 0 || parent.Created > cursor.Created)
                        throw new InvalidOperationException(Busy);
                    cursor = parent;
                }
                if (!windows.TryGetValue(cursor.Parent, out parent) || parent.Created > cursor.Created)
                    throw new InvalidOperationException(Busy);
            }
        }
        return new List<Item>(windows.Values);
    }

    internal static void Idle(string cli, Platform os)
    {
        Validate(cli, os);
        bool occupied;
        Inspect(cli, os, false, out occupied);
        if (occupied) throw new InvalidOperationException("Codex 仍在运行，请完全退出后再试。");
    }

    internal static bool Close(string cli, Platform os)
    {
        Validate(cli, os);
        bool occupied;
        List<Item> desktop = Inspect(cli, os, true, out occupied);
        if (!occupied) return false;
        bool requested = false;
        // Only close visible windows in the original snapshot. A normal window close
        // can either exit the app or minimize it to the tray.
        foreach (Item target in desktop)
        {
            if (!target.HasWindow) continue;
            Validate(cli, os);
            Inspect(cli, os, true, out occupied);
            os.RequestClose(target);
            requested = true;
        }

        bool attemptedTray = !requested;
        if (attemptedTray && !os.RequestTrayExit(cli, desktop))
        {
            os.Wait();
            Idle(cli, os);
            return true;
        }
        for (int i = 0; i < 80; ++i)
        {
            os.Wait();
            List<Item> remaining = Inspect(cli, os, false, out occupied);
            if (!occupied)
            {
                // Never consider a successful UI operation evidence of an actual exit.
                os.Wait();
                Idle(cli, os);
                return true;
            }
            if (!attemptedTray && i >= 5 && remaining.Count > 0 &&
                !remaining.Exists(x => x.HasWindow))
            {
                Validate(cli, os);
                // A restart or new independent CLI must not receive a close intended
                // for an earlier process. Re-validate before opening the tray menu.
                remaining = Inspect(cli, os, true, out occupied);
                if (remaining.Count == 0) continue;
                if (remaining.Exists(x => !desktop.Exists(y => x.Id == y.Id && x.Created == y.Created)))
                    throw new InvalidOperationException(Unknown);
                attemptedTray = true;
                os.RequestTrayExit(cli, remaining);
            }
        }
        throw new InvalidOperationException("Codex 尚未完全退出，未切换账号。请确认是否有待保存的任务，或从系统托盘退出 Codex 后再试。");
    }

    internal static bool Reopen(string cli, Platform os)
    {
        Validate(cli, os);
        if (!os.Activate()) return false;
        for (int i = 0; i < 60; ++i)
        {
            os.Wait();
            bool occupied;
            foreach (Item p in Inspect(cli, os, false, out occupied))
                if (p.HasWindow) return true;
        }
        return false;
    }

    internal sealed class Windows : Platform
    {
        public string RegisteredCli() { return ResolveCli(); }
        public void Wait() { Thread.Sleep(250); }
        public bool Activate()
        {
            string explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
            using (Process launcher = Process.Start(new ProcessStartInfo(explorer, @"shell:AppsFolder\" + AppId)
                { UseShellExecute = false })) return launcher != null;
        }

        public bool RequestTrayExit(string cli, List<Item> targets)
        {
            return TrayExit.TryExit(targets, delegate(Item target, Action invoke)
            {
                Validate(cli, this);
                using (Process p = Process.GetProcessById(target.Id))
                {
                    if (p.HasExited) return false;
                    Item actual = Read(p, target.Parent);
                    if (actual.Created != target.Created || !Same(actual.Image, target.Image) || !Same(actual.Identity, AppId)) return false;
                    Validate(cli, this);
                    if (p.HasExited) return false;
                    bool occupied;
                    Inspect(cli, this, true, out occupied);
                    invoke();
                    return true;
                }
            });
        }

        public void RequestClose(Item target)
        {
            // Recheck PID reuse, path and AUMID before sending WM_CLOSE.
            try
            {
                using (Process p = Process.GetProcessById(target.Id))
                {
                    if (p.HasExited) return;
                    Item actual = Read(p, target.Parent);
                    if (actual.Created != target.Created || !Same(actual.Image, target.Image) ||
                        !Same(actual.Identity, AppId)) throw new InvalidOperationException(Unknown);
                    if (!p.CloseMainWindow() && !p.HasExited) throw new InvalidOperationException(Unknown);
                }
            }
            catch (ArgumentException) { /* Already exited. Close() checks again. */ }
            catch (System.ComponentModel.Win32Exception) { throw new InvalidOperationException(Unknown); }
        }

        static Item Read(Process p, int parent)
        {
            int size = 32768, length = 256;
            StringBuilder path = new StringBuilder(size);
            StringBuilder identity = new StringBuilder(length);
            if (!QueryFullProcessImageName(p.Handle, 0, path, ref size))
                throw new InvalidOperationException(Unknown);
            int status = GetApplicationUserModelId(p.Handle, ref length, identity);
            return new Item { Id = p.Id, Parent = parent, Image = path.ToString(),
                Created = p.StartTime.ToFileTimeUtc(), Identity = status == 0 ? identity.ToString() : "",
                HasWindow = p.MainWindowHandle != IntPtr.Zero };
        }

        public List<Item> Snapshot()
        {
            int session;
            using (Process self = Process.GetCurrentProcess()) session = self.SessionId;
            List<Item> found = new List<Item>();
            IntPtr snap = CreateToolhelp32Snapshot(2, 0);
            if (snap == new IntPtr(-1)) throw new InvalidOperationException(Unknown);
            try
            {
                Entry e = new Entry();
                e.Size = Marshal.SizeOf(typeof(Entry));
                if (!Process32FirstW(snap, ref e)) throw new InvalidOperationException(Unknown);
                do
                {
                    if (!Same(e.Name, "ChatGPT.exe") && !Same(e.Name, "codex.exe")) continue;
                    try
                    {
                        using (Process p = Process.GetProcessById(e.Id))
                        {
                            if (p.SessionId != session || p.HasExited) continue;
                            found.Add(Read(p, e.Parent));
                        }
                    }
                    catch (ArgumentException) { /* Process exited since snapshot. */ }
                    catch (System.ComponentModel.Win32Exception) { throw new InvalidOperationException(Unknown); }
                } while (Process32NextW(snap, ref e));
                if (Marshal.GetLastWin32Error() != 18) throw new InvalidOperationException(Unknown);
            }
            finally { CloseHandle(snap); }
            return found;
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct Entry
    {
        internal int Size, Usage, Id;
        internal UIntPtr Heap;
        internal int Module, ThreadCount, Parent, Priority, Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] internal string Name;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    static extern int GetPackagesByPackageFamily(string family, ref int count, [Out] IntPtr[] names, ref int chars, IntPtr buffer);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    static extern int GetPackagePathByFullName(string full, ref int length, StringBuilder path);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    static extern int GetApplicationUserModelId(IntPtr process, ref int length, StringBuilder identity);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    static extern bool QueryFullProcessImageName(IntPtr process, int flags, StringBuilder path, ref int size);
    [DllImport("kernel32.dll")] static extern IntPtr CreateToolhelp32Snapshot(int flags, int id);
    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)] static extern bool Process32FirstW(IntPtr snap, ref Entry entry);
    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)] static extern bool Process32NextW(IntPtr snap, ref Entry entry);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
}

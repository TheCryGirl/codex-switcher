using System;
using System.IO;
using System.Runtime.InteropServices;

// The per-user shortcut is the only record of this preference. Never recreate
// it on launch, application updates or unrelated settings changes.
internal sealed class LoginStartup {
    internal enum State { Off, On, OtherCopy, Conflict }
    internal const string Argument = "--startup";
    const string Name = "Codex切换器";
    const string Description = "Codex切换器 · 登录 Windows 后在系统托盘运行";
    readonly string target;
    internal readonly string Link;

    internal static LoginStartup ForUser(string exe) {
        var folder = Environment.GetFolderPath(Environment.SpecialFolder.Startup,
            Environment.SpecialFolderOption.DoNotVerify);
        return new LoginStartup(folder, exe);
    }
    internal LoginStartup(string folder, string exe) {
        if (String.IsNullOrWhiteSpace(folder) || !Path.IsPathRooted(folder) ||
            String.IsNullOrWhiteSpace(exe) || !Path.IsPathRooted(exe))
            throw new InvalidOperationException("无法定位 Windows 启动文件夹或程序路径。");
        Link = Path.Combine(Path.GetFullPath(folder), Name + ".lnk");
        target = Path.GetFullPath(exe);
    }
    static bool Same(string left, string right) {
        return String.Equals(left, right, StringComparison.OrdinalIgnoreCase);
    }
    static bool PlainFile(string path) {
        try {
            var attrs = File.GetAttributes(path);
            if ((attrs & (FileAttributes.ReparsePoint | FileAttributes.Directory)) != 0)
                throw new IOException("启动项路径已被占用。");
            return true;
        } catch (FileNotFoundException) { return false; }
          catch (DirectoryNotFoundException) { return false; }
    }
    // Use the same Windows shortcut API as our Start menu entry. Never execute
    // a link to inspect it, and never accept a destination from the web UI.
    State Shortcut(string file, bool create) {
        dynamic shell = null, item = null;
        try {
            shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell", true));
            item = shell.CreateShortcut(file);
            if (create) {
                item.TargetPath = target;
                item.Arguments = Argument;
                item.WorkingDirectory = Path.GetDirectoryName(target);
                item.Description = Description;
                item.Save();
                return State.On;
            }
            string path = (string)item.TargetPath;
            if ((string)item.Description != Description || (string)item.Arguments != Argument ||
                String.IsNullOrEmpty(path) || !Path.IsPathRooted(path))
                return State.Conflict;
            if (Same(path, target)) return State.On;
            return Same(Path.GetFileName(path), Name + ".exe") ? State.OtherCopy : State.Conflict;
        } finally {
            if ((object)item != null) Marshal.FinalReleaseComObject((object)item);
            if ((object)shell != null) Marshal.FinalReleaseComObject((object)shell);
        }
    }
    internal State Read() {
        return PlainFile(Link) ? Shortcut(Link, false) : State.Off;
    }
    internal void SetEnabled(bool enable) {
        State before = Read();
        if (before == State.Conflict || (!enable && before == State.OtherCopy))
            throw new InvalidOperationException("启动项已变更，请重新打开设置核对。");
        if (!enable) {
            if (before == State.On) File.Delete(Link);
            return;
        }
        if (before == State.On) return;
        if (!File.Exists(target)) throw new IOException("找不到当前程序。");
        string folder = Path.GetDirectoryName(Link);
        Directory.CreateDirectory(folder);
        // Create and check the .lnk outside Startup, on the same volume. An
        // interrupted write must not leave an extra program scheduled to run.
        string temp = Path.Combine(Path.GetDirectoryName(folder),
            "CodexSwitcher-" + Guid.NewGuid().ToString("N") + ".lnk");
        try {
            Shortcut(temp, true);
            if (!PlainFile(temp) || Shortcut(temp, false) != State.On || Read() != before)
                throw new IOException("无法确认启动项。");
            if (before == State.OtherCopy) File.Replace(temp, Link, null);
            else File.Move(temp, Link);
        } finally { if (File.Exists(temp)) File.Delete(temp); }
    }
    // Uninstall may only remove the exact link that belongs to this install.
    internal void RemoveForUninstall(Action<string> remove) {
        if (Read() == State.On) remove(Link);
    }
}

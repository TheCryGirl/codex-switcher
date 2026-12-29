using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;

// Real child processes for lifecycle tests, with simulated tray callbacks.
// Never enumerate or interact with desktop windows, automation elements or any
// process other than the children spawned by this fixture.
internal static class DesktopLiveTests
{
    static int passed;
    static void Check(bool ok, string label)
    {
        if (!ok) throw new Exception("Failed: " + label);
        ++passed;
        Console.WriteLine("OK " + label);
    }
    static bool Reject(Action fn)
    {
        try { fn(); }
        catch (InvalidOperationException) { return true; }
        return false;
    }

    sealed class Child : IDisposable
    {
        public readonly Process Process;
        public readonly EventWaitHandle Stop;
        public readonly string Role;
        public Child(string role)
        {
            Role = role;
            string name = @"Local\CodexSwitcherFixture-" + Guid.NewGuid().ToString("N");
            Stop = new EventWaitHandle(false, EventResetMode.ManualReset, name);
            using (Process self = Process.GetCurrentProcess())
            {
                Process = Process.Start(new ProcessStartInfo(self.MainModule.FileName, "--fixture " + name)
                    { UseShellExecute = false, CreateNoWindow = true });
            }
        }
        public void Dispose()
        {
            Stop.Set();
            Process.WaitForExit(3000);
            Process.Dispose();
            Stop.Dispose();
        }
    }

    sealed class Live : Desktop.Platform, IDisposable
    {
        internal const string Cli = @"C:\Fixture\app\resources\codex.exe";
        const string Gui = @"C:\Fixture\app\ChatGPT.exe";
        readonly List<Child> children = new List<Child>();
        public Child gui;
        public int TrayCount, CloseCount;
        public bool Visible, CanExit;
        public void Start()
        {
            gui = new Child("gui"); children.Add(gui); children.Add(new Child("worker"));
        }
        public Child Independent()
        {
            Child cli = new Child("cli");
            children.Add(cli);
            return cli;
        }
        public string RegisteredCli() { return Cli; }
        public List<Desktop.Item> Snapshot()
        {
            var result = new List<Desktop.Item>();
            foreach (Child c in children)
            {
                if (c.Process.HasExited) continue;
                result.Add(new Desktop.Item {
                    Id = c.Process.Id,
                    Parent = c.Role == "worker" ? gui.Process.Id : 0,
                    Created = c.Process.StartTime.ToFileTimeUtc(),
                    Image = c.Role == "gui" ? Gui : Cli,
                    Identity = Desktop.AppId,
                    HasWindow = c.Role == "gui" && Visible });
            }
            return result;
        }
        public bool RequestTrayExit(string cli, List<Desktop.Item> targets)
        {
            ++TrayCount;
            if (!CanExit || targets.Count != 1 || targets[0].Id != gui.Process.Id) return false;
            foreach (Child c in children) if (c.Role != "cli") c.Stop.Set();
            return true;
        }
        public void RequestClose(Desktop.Item target)
        {
            if (target.Id != gui.Process.Id) throw new Exception("Unexpected window");
            ++CloseCount; Visible = false;
        }
        public bool Activate() { Start(); Visible = true; return true; }
        public void Wait() { Thread.Sleep(25); }
        public void Dispose() { foreach (Child c in children) c.Dispose(); }
    }

    static int Run()
    {
        using (Live fake = new Live())
        {
            fake.Start(); fake.Visible = true;
            Child cli = fake.Independent();
            Check(Reject(() => Desktop.Close(Live.Cli, fake)) && fake.CloseCount == 0 && fake.TrayCount == 0,
                "independent CLI blocks window close and tray fallback");
            Check(!fake.gui.Process.HasExited && !cli.Process.HasExited, "blocked processes left untouched");
            cli.Stop.Set(); cli.Process.WaitForExit(3000);
            fake.CanExit = true;
            Check(Desktop.Close(Live.Cli, fake) && fake.CloseCount == 1 && fake.TrayCount == 1,
                "normal window close, then tray exit");
            Check(fake.Snapshot().Count == 0, "fixture window and worker actually exited");
            Check(Desktop.Reopen(Live.Cli, fake) && !fake.gui.Process.HasExited, "fresh fixture process detected");
        }
        using (Live fake = new Live())
        {
            fake.Start();
            Check(Reject(() => Desktop.Close(Live.Cli, fake)) && !fake.gui.Process.HasExited,
                "missing tray action aborts without ending fixture");
            fake.CanExit = true;
            Check(Desktop.Close(Live.Cli, fake) && fake.CloseCount == 0 && fake.Snapshot().Count == 0,
                "tray only fixture exits via request");
        }
        Console.WriteLine(passed + " passed");
        return 0;
    }

    static int Main(string[] args)
    {
        if (args.Length == 2 && args[0] == "--fixture" &&
            args[1].StartsWith(@"Local\CodexSwitcherFixture-", StringComparison.Ordinal))
        {
            using (EventWaitHandle stop = EventWaitHandle.OpenExisting(args[1]))
                stop.WaitOne(15000);
            return 0;
        }
        try { return Run(); }
        catch (Exception ex) { Console.Error.WriteLine(ex.Message); return 1; }
    }
}

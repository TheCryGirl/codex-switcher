using System;
using System.Collections.Generic;
using System.IO;

// No real close / activation in this harness. --inspect only queries registered
// package and process metadata. All control-flow tests use the in-memory fixture.
internal static class DesktopTests
{
    const string Cli = @"C:\Fixture\app\resources\codex.exe";
    const string Gui = @"C:\Fixture\app\ChatGPT.exe";
    static int passed;
    static Desktop.Item Item(int id, int parent, string path)
    {
        return new Desktop.Item { Id = id, Parent = parent, Created = id + 1000,
            Image = path, Identity = Desktop.AppId, HasWindow = path == Gui && parent == 0 };
    }

    sealed class Fixture : Desktop.Platform
    {
        public List<Desktop.Item> Items = new List<Desktop.Item>();
        public int CloseCount, Waits, Starts, TrayCount; public bool AllowTray;
        public Action<int> Step;
        public bool AllowStart = true;
        public string RegisteredCli() { return Cli; }
        public List<Desktop.Item> Snapshot() { return Items; }
        public void Wait() { ++Waits; if (Step != null) Step(Waits); }
        public bool Activate() { ++Starts; return AllowStart; }
        public bool RequestTrayExit(string cli, List<Desktop.Item> targets) { ++TrayCount; return AllowTray; }
        public void RequestClose(Desktop.Item item)
        {
            if (item.Image != Gui || !item.HasWindow) throw new Exception("Wrong process");
            ++CloseCount;
        }
    }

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

    static void Main(string[] args)
    {
        Check(TrayExit.IsExit("退出 ChatGPT") && TrayExit.IsExit("退出") && TrayExit.IsExit("Exit") &&
            TrayExit.IsExit("&Quit Codex\tCtrl+Q"), "Chinese and English tray exit labels");
        Check(!TrayExit.IsExit("Exit Full Screen") && !TrayExit.IsExit("退出登录") &&
            !TrayExit.IsExit("Exit another app") && !TrayExit.IsExit("退出账号"), "unrelated menu actions refused");
        Fixture f = new Fixture();
        Check(!Desktop.Close(Cli, f), "already closed");
        Check(Reject(() => Desktop.Close(@"C:\Wrong\codex.exe", f)), "reject stale installation");
        Desktop.Item foreign = Item(5, 0, @"C:\Other\ChatGPT.exe");
        foreign.Identity = "Different.App";
        f.Items.Add(foreign);
        Check(!Desktop.Close(Cli, f) && f.CloseCount == 0, "leave unrelated ChatGPT alone");
        f.Items.Add(Item(10, 0, Gui));
        f.Items.Add(Item(11, 10, Gui));
        f.Items.Add(Item(12, 11, Cli));
        f.Items.Add(Item(13, 12, Cli));
        f.Items.Add(Item(14, 0, Cli));
        Check(Reject(() => Desktop.Close(Cli, f)) && f.CloseCount == 0, "independent CLI blocks before closing");
        f.Items.RemoveAt(5);
        f.Items[1].Identity = "OpenAI.Codex_2p2nqsd0c76g0!Skydive";
        Check(Reject(() => Desktop.Close(Cli, f)) && f.CloseCount == 0, "same path but wrong app id");
        f.Items[1].Identity = Desktop.AppId;
        f.Items[3].Created = 1;
        Check(Reject(() => Desktop.Close(Cli, f)) && f.CloseCount == 0, "reused parent PID");
        f.Items[3].Created = 1012;
        f.Step = n => { if (n == 1) f.Items.RemoveRange(1, 2); if (n == 3) f.Items.RemoveRange(1, 2); };
        Check(Desktop.Close(Cli, f) && f.CloseCount == 1 && f.Waits == 4, "request close once and wait for orphan workers");
        f = new Fixture();
        f.Items.Add(Item(1, 0, Gui));
        f.Items[0].HasWindow = false;
        Check(Reject(() => Desktop.Close(Cli, f)) && f.CloseCount == 0, "background app blocks without kill");
        f.Waits = 0; f.Items[0].HasWindow = true;
        Check(Reject(() => Desktop.Close(Cli, f)) && f.CloseCount == 1 && f.Waits == 80, "unresponsive desktop times out");
        f = new Fixture();
        f.Items.Add(Item(1, 0, Gui));
        f.Step = n => { if (n == 1) f.Items.Clear(); if (n == 2) f.Items.Add(Item(50, 0, Cli)); };
        Check(Reject(() => Desktop.Close(Cli, f)), "guard new CLI after close");
        f.Items[0].Image = @"C:\Other\app\resources\codex.exe";
        Check(Reject(() => Desktop.Idle(Cli, f)), "other Codex blocks idle");
        f = new Fixture();
        f.AllowStart = false;
        Check(!Desktop.Reopen(Cli, f) && f.Starts == 1 && f.Waits == 0, "activation failed");
        f.AllowStart = true;
        Check(!Desktop.Reopen(Cli, f) && f.Waits == 60, "no false positive on launcher start");
        f.Step = n => { if (n == 62) f.Items.Add(Item(40, 0, Gui)); };
        Check(Desktop.Reopen(Cli, f) && f.Waits == 62, "verified app window");
        f = new Fixture();
        f.Items.Add(Item(1, 0, Gui));
        f.Items[0].HasWindow = false;
        f.AllowTray = true;
        f.Step = n => { if (n == 1) f.Items.Clear(); };
        Check(Desktop.Close(Cli, f) && f.TrayCount == 1 && f.CloseCount == 0 && f.Waits >= 1, "tray exit waits for background");
        f = new Fixture();
        f.Items.Add(Item(1, 0, Gui));
        f.Items[0].HasWindow = false;
        f.AllowTray = true;
        Check(Reject(() => Desktop.Close(Cli, f)) && f.TrayCount == 1 && f.CloseCount == 0 && f.Waits == 80, "tray exit timeout aborts");
        f = new Fixture();
        f.Items.Add(Item(1, 0, Gui));
        f.AllowTray = true; f.Items[0].HasWindow = false;
        f.Step = n => { if (n == 1) f.Items.Clear(); if (n == 2) f.Items.Add(Item(50, 0, Cli)); };
        Check(Reject(() => Desktop.Close(Cli, f)) && f.TrayCount == 1 && f.CloseCount == 0, "new CLI blocks after tray exit");

        f = new Fixture();
        f.Items.Add(Item(1, 0, Gui));
        f.AllowTray = true;
        f.Step = n => { if (n == 1) f.Items[0].HasWindow = false; if (n == 7) f.Items.Clear(); };
        Check(Desktop.Close(Cli, f) && f.TrayCount == 1 && f.CloseCount == 1 && f.Waits == 8, "window minimizes, tray exit, then recheck idle");
        f = new Fixture();
        f.Items.Add(Item(1, 0, Gui));
        f.Items.Add(Item(2, 1, Cli));
        f.Items[1].Identity = "";
        Check(Reject(() => Desktop.Close(Cli, f)) && f.CloseCount == 0 && f.TrayCount == 0, "unverified CLI blocks before close");
        f = new Fixture();
        f.Items.Add(Item(1, 0, Gui));
        f.Step = n => { if (n == 1) {f.Items[0] = Item(1,0,Gui); f.Items[0].HasWindow = false; ++f.Items[0].Created;} };
        Check(Reject(() => Desktop.Close(Cli, f)) && f.TrayCount == 0, "PID reuse blocks tray fallback");
        f = new Fixture();
        f.Items.Add(Item(1, 0, Gui));
        f.Step = n => { if (n == 1) {f.Items[0].HasWindow = false; f.Items.Add(Item(7,0,Cli));} };
        Check(Reject(() => Desktop.Close(Cli, f)) && f.TrayCount == 0, "independent CLI before tray fallback");
        if (args.Length == 1 && args[0] == "--inspect")
        {
            string cli = Desktop.ResolveCli();
            Check(File.Exists(cli), "registered CLI " + cli);
            List<Desktop.Item> items = new Desktop.Windows().Snapshot();
            Console.WriteLine("metadata snapshot: " + items.Count + " candidate processes");
            foreach (Desktop.Item item in items)
                Console.WriteLine("  " + Path.GetFileName(item.Image) + " / " + item.Identity + " / window=" + item.HasWindow);
        }
        Console.WriteLine(passed + " passed");
    }
}

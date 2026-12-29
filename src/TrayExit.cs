using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Windows.Automation;
using System.Windows.Forms;

internal static class TrayExit
{
    // Prefer no action if the desktop is locked, a different application owns
    // the menu, or the system tray is using an unfamiliar Windows layout.
    static List<AutomationElement> Find(AutomationElement parent, TreeScope scope,
                                        Predicate<AutomationElement> matches)
    {
        var found = new List<AutomationElement>();
        foreach (AutomationElement element in parent.FindAll(scope, Condition.TrueCondition))
            if (matches(element)) found.Add(element);
        return found;
    }

    static bool Named(AutomationElement e, string id, params string[] names)
    {
        AutomationElement.AutomationElementInformation item = e.Current;
        if (item.ControlType != ControlType.Button || item.IsOffscreen || !item.IsEnabled ||
            item.AutomationId != id) return false;
        foreach (string name in names)
            if (String.Equals(item.Name.Trim(), name, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    internal static bool IsExit(string label)
    {
        if (String.IsNullOrEmpty(label)) return false;
        string text = label.Split('\t')[0].Replace("&", "").Replace(" ", "").Trim().ToLowerInvariant();
        switch (text)
        {
            case "exit": case "quit": case "退出":
            case "exitchatgpt": case "exitcodex": case "quitchatgpt": case "quitcodex":
            case "退出chatgpt": case "退出codex": return true;
            default: return false;
        }
    }

    static bool IsExplorer(AutomationElement item)
    {
        using (Process owner = Process.GetProcessById(item.Current.ProcessId))
            return String.Equals(owner.MainModule.FileName, Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"),
                StringComparison.OrdinalIgnoreCase);
    }

    static AutomationElement Icon(AutomationElement root)
    {
        var bars = Find(root, TreeScope.Children, e => e.Current.ClassName == "Shell_TrayWnd");
        if (bars.Count != 1 || !IsExplorer(bars[0])) return null;
        var icons = Find(bars[0], TreeScope.Descendants, e =>
            Named(e, "SystemTrayIcon", "ChatGPT", "Codex") && e.Current.ClassName == "SystemTray.NormalButton");
        if (icons.Count == 0)
        {
            Predicate<AutomationElement> popup = e =>
                e.Current.ClassName == "TopLevelWindowForOverflowXamlIsland" && !e.Current.IsOffscreen;
            var overflow = Find(root, TreeScope.Children, popup);
            if (overflow.Count == 0)
            {
                var expand = Find(bars[0], TreeScope.Descendants, e =>
                    Named(e, "SystemTrayIcon", "显示隐藏的图标", "显示隐藏图标", "Show hidden icons"));
                object pattern;
                if (expand.Count != 1 || !expand[0].TryGetCurrentPattern(InvokePattern.Pattern, out pattern))
                    return null;
                ((InvokePattern)pattern).Invoke();
                Thread.Sleep(300);
                overflow = Find(root, TreeScope.Children, popup);
            }
            if (overflow.Count != 1 || !IsExplorer(overflow[0])) return null;
            icons = Find(overflow[0], TreeScope.Descendants,
                e => Named(e, "NotifyItemIcon", "ChatGPT", "Codex"));
        }
        return icons.Count == 1 && IsExplorer(icons[0]) ? icons[0] : null;
    }

    internal static bool TryExit(List<Desktop.Item> targets, Func<Desktop.Item, Action, bool> verifiedInvoke)
    {
        try
        {
            if (targets.Count == 0 || targets.Exists(t => t.HasWindow || t.Identity != Desktop.AppId)) return false;
            AutomationElement root = AutomationElement.RootElement;
            AutomationElement icon = Icon(root);
            if (icon == null) return false;
            icon.SetFocus();
            Thread.Sleep(100);
            if (!Automation.Compare(icon, AutomationElement.FocusedElement)) return false;
            SendKeys.SendWait("+{F10}");
            for (int attempt = 0; attempt < 10; ++attempt)
            {
                Thread.Sleep(100);
                var menus = Find(root, TreeScope.Children, e =>
                    e.Current.ClassName == "Chrome_WidgetWin_1" && !e.Current.IsOffscreen);
                Desktop.Item owner = null;
                AutomationElement choice = null;
                foreach (AutomationElement menu in menus)
                {
                    Desktop.Item target = targets.Find(t => t.Id == menu.Current.ProcessId);
                    if (target == null) continue;
                    foreach (AutomationElement option in Find(menu, TreeScope.Descendants, e =>
                        e.Current.ProcessId == target.Id && e.Current.ControlType == ControlType.MenuItem &&
                        !e.Current.IsOffscreen && e.Current.IsEnabled && IsExit(e.Current.Name)))
                    {
                        if (choice != null) return false;
                        choice = option;
                        owner = target;
                    }
                }
                if (choice == null) continue;
                object pattern;
                if (!choice.TryGetCurrentPattern(InvokePattern.Pattern, out pattern)) return false;
                return verifiedInvoke(owner, delegate
                {
                    if (choice.Current.ProcessId == owner.Id && IsExit(choice.Current.Name) &&
                        !choice.Current.IsOffscreen && choice.Current.IsEnabled)
                        ((InvokePattern)pattern).Invoke();
                });
            }
        }
        catch (Exception) { }
        return false;
    }
}

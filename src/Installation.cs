using Microsoft.Win32;
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Windows;

namespace ElevatedShortcut;

internal sealed class Installation
{
    private readonly Paths paths;
    private readonly Links links;
    public Installation(Paths paths)
    {
        this.paths = paths;
        links = new Links(paths);
    }

    internal const string Key = @"Software\ElevatedShortcut";
    internal const string Value = "ExecutablePath";
    private static string Location()
    {
        using var key = Registry.CurrentUser.OpenSubKey(Key);
        return key?.GetValue(Value, null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
    }

    public Report Check() => Inspect(Location);

    private static bool Present(string path)
    {
        try { File.GetAttributes(path); return true; }
        catch (FileNotFoundException) { return false; }
        catch (DirectoryNotFoundException) { return false; }
    }

    internal Report Inspect(Func<string> location)
    {
        InstallItem CheckItem(string id, string path, Func<(string state, string detail)> check)
        {
            var item = new InstallItem { Id = id, Path = path };
            try { (item.State, item.Detail) = check(); }
            catch (Exception e) when (e is BadImageFormatException or COMException or FileLoadException)
            { item.State = "Issue"; item.Detail = "文件损坏或格式不符。"; }
            catch (Exception e) { item.State = "Unknown"; item.Detail = e.Message; }
            return item;
        }

        var core = CheckItem("Core", paths.Exe, () =>
        {
            if (!Present(paths.Exe)) return ("Issue", "未找到当前程序文件。");
            if (Paths.Redirected(paths.Exe)) return ("Issue", "请从程序的实际目录运行。");
            return ("Healthy", "当前版本 " + FileVersionInfo.GetVersionInfo(paths.Exe).FileVersion + "  ·  直接使用此目录");
        });
        var registry = CheckItem("Registry", @"HKCU\" + Key + @"\" + Value, () =>
        {
            string value = location();
            if (value == null) return ("Missing", "当前账户尚未注册。");
            if (!Paths.Same(value, paths.Exe)) return ("Issue", "原位置 " + value + "。重新注册可更新路径。");
            return ("Healthy", "注册位置与当前程序路径一致。");
        });
        InstallItem CheckEntry(bool manager) => CheckItem(manager ? "StartMenu" : "SendTo",
            manager ? paths.Manager : paths.SendTo, () =>
            {
                var file = manager ? paths.Manager : paths.SendTo;
                if (!Present(file)) return ("Missing", "当前账户尚无此入口。");
                if (Directory.Exists(file) || Paths.Redirected(file)) return ("Issue", "同名目录或重解析点占用此位置。");
                var link = ShellLink.Read(file);
                var expected = links.Entry(manager);
                if (link.Description != expected.Description) return ("Issue", "同名文件属于其他程序，将保留原文件。");
                if (!link.Matches(expected) || core.State != "Healthy") return ("Issue", "请检查目标、参数和程序文件。");
                if (manager)
                {
                    int stale = links.StaleCount();
                    if (stale > 0)
                        return ("Issue", $"发现 {stale} 个开始菜单或开机自启快捷方式仍指向旧路径，点击「重新注册」即可修复。");
                }
                return ("Healthy", manager ? "管理器和手动加入的快捷方式都在这个目录。" : "可在资源管理器中选择 EXE 或原始 LNK。");
            });
        var items = new[] { core, registry, CheckEntry(true), CheckEntry(false) };
        string state = items.Any(i => i.State == "Unknown") ? "Unknown" :
            items.All(i => i.State == "Healthy") ? "Ready" :
            core.State == "Healthy" && items.Skip(1).All(i => i.State == "Missing") ? "Missing" : "Partial";
        return new Report { Items = items, State = state };
    }

    public static void RequireRegistered()
    {
        if (!Paths.Same(Location(), Paths.System.Exe))
            throw new InvalidOperationException("请先在当前目录打开管理器并注册入口。");
    }

    public void Register()
    {
        var scheduler = new Scheduler();
        if (scheduler.HasShared && !scheduler.SharedHere) Privileges.Elevate("shared");
        links.InstallEntry(true);
        links.InstallEntry(false);
        links.Repair();
        using var key = Registry.CurrentUser.CreateSubKey(Key);
        key.SetValue(Value, paths.Exe, RegistryValueKind.String);
    }

    public void Uninstall()
    {
        var scheduler = new Scheduler();
        if (scheduler.Fixed().Any() || scheduler.HasShared) Privileges.Elevate("uninstall");
        var profiles = new Profiles(paths);
        foreach (var spec in profiles.All().ToArray()) profiles.Remove(spec.Id);
        links.Uninstall(Location());
        using var key = Registry.CurrentUser.OpenSubKey(Key, true);
        if (key == null) return;
        key.DeleteValue(Value, false);
        if (key.ValueCount == 0 && key.SubKeyCount == 0) Registry.CurrentUser.DeleteSubKey(Key);
    }
}

internal static class Privileges
{
    public static bool IsAdmin
    {
        get
        {
            using var current = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(current).IsInRole(WindowsBuiltInRole.Administrator);
        }
    }

    public static void Elevate(string action, params string[] values)
    {
        var start = new ProcessStartInfo(Paths.System.Exe)
        {
            UseShellExecute = true,
            Verb = "runas",
            WorkingDirectory = Environment.SystemDirectory
        };
        foreach (string token in new[] { "--admin", Paths.Sid, action }.Concat(values))
            start.ArgumentList.Add(token);
        try
        {
            using var process = Process.Start(start);
            process.WaitForExit();
            if (process.ExitCode == 2) throw new OperationCanceledException();
            if (process.ExitCode != 0) throw new InvalidOperationException("管理员操作未完成。");
        }
        catch (Win32Exception e) when (e.NativeErrorCode == 1223) { throw new OperationCanceledException(); }
    }

    internal static int AdminCommand(string[] args)
    {
        if (!IsAdmin || args.Length < 3 || args[1] != Paths.Sid)
            throw new UnauthorizedAccessException("请使用与当前登录会话相同的管理员账户。");
        var scheduler = new Scheduler();
        if (args.Length == 3 && args[2] == "uninstall")
        {
            var names = scheduler.Fixed().Select(Scheduler.Name).ToList();
            if (scheduler.HasShared) names.Add(Scheduler.SharedName);
            if (!Confirm(new DialogSpec
            {
                WindowTitle = "ElevatedShortcut · 管理员确认",
                Title = $"删除 {names.Count} 个受管计划任务？",
                Subtitle = "即将从 Windows 任务计划程序移除当前账户下全部 ElevatedShortcut 计划任务。",
                Glyph = "\uE74D",
                Tone = DialogTone.Danger,
                ConfirmText = "确认删除",
                DefaultCancel = true
            })) return 2;
            foreach (var name in names) scheduler.Remove(name);
            return 0;
        }
        // 保留 CLI 专用的「动态授权」通用计划任务注册逻辑（不在 GUI 暴露，切勿误删）。
        if (args.Length == 3 && args[2] == "shared")
        {
            if (!Confirm(new DialogSpec
            {
                WindowTitle = "ElevatedShortcut · 管理员确认",
                Title = "注册「动态授权」高权限通用任务？",
                Subtitle = "将注册一个指向当前程序的通用高权限计划任务。",
                Glyph = "\uE72E",
                Tone = DialogTone.Warn,
                Fields = new[] { new DialogField { Label = "执行程序", Value = Paths.System.Exe } },
                Callout = "后续通过 CLI 动态授权入口启动目标应用将直接免 UAC 运行，请自行评估风险。",
                CalloutTone = DialogTone.Warn,
                ConfirmText = "批准注册",
                DefaultCancel = true
            })) return 2;
            scheduler.Register();
            return 0;
        }
        Installation.RequireRegistered();
        if (args[2] == "approve" && args.Length == 5)
        {
            var spec = Launch.Resolve(args[4]);
            if (spec.Id != args[3]) throw new IOException("程序或快捷方式在确认后已变化。");
            if (!Confirm(new DialogSpec
            {
                WindowTitle = "ElevatedShortcut · 管理员确认",
                Title = "批准独立授权任务以管理员运行？",
                Subtitle = "请核对以下实际启动目标、参数与工作目录，确认无误后再批准。",
                Glyph = "\uE72E",
                Tone = DialogTone.Accent,
                App = new DialogAppPreview { Name = spec.Name, Target = spec.Target, ModeLabel = spec.Mode },
                Fields = new[]
                {
                    new DialogField { Label = "目标程序", Value = spec.Target },
                    new DialogField { Label = "启动参数", Value = string.IsNullOrEmpty(spec.Args) ? "无" : spec.Args },
                    new DialogField { Label = "工作目录", Value = spec.Folder }
                },
                Callout = "仅授权你信任的应用和目录。其他程序若能替换 EXE 或加载的组件，仍可能获得管理员权限。",
                CalloutTone = DialogTone.Warn,
                ConfirmText = "批准授权",
                DefaultCancel = true
            })) return 2;
            scheduler.Register(spec);
            return 0;
        }
        if (args[2] == "revoke" && args.Length == 4)
        {
            var name = args[3];
            if (!Confirm(new DialogSpec
            {
                WindowTitle = "ElevatedShortcut · 管理员确认",
                Title = "删除受管计划任务？",
                Subtitle = "删除后对应的管理员快捷方式将无法再免 UAC 启动。",
                Glyph = "\uE74D",
                Tone = DialogTone.Danger,
                Fields = new[] { new DialogField { Label = "任务名称", Value = name } },
                ConfirmText = "确认删除",
                DefaultCancel = true
            })) return 2;
            scheduler.Remove(name);
            return 0;
        }
        throw new ArgumentException("无效的管理员操作。");
    }

    private static bool Confirm(DialogSpec spec) => FluentDialog.Confirm(null, spec);
}

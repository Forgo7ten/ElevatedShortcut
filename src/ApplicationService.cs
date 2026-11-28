using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;

namespace ElevatedShortcut;

internal sealed class ApplicationService
{
    public readonly Installation Installation = new(Paths.System);
    public readonly Links Links = new(Paths.System);

    private readonly Profiles profiles = new(Paths.System);

    public Entry[] List()
    {
        var rows = new Dictionary<string, Entry>();
        var scheduler = new Scheduler();
        foreach (var spec in scheduler.Fixed().Concat(profiles.All()))
        {
            var row = new Entry
            {
                Id = spec.Id,
                App = Path.GetFileName(spec.Target),
                Target = spec.Target,
                Directory = spec.Folder,
                Args = spec.Args,
                Shared = spec.Shared,
                LastRun = "尚未运行",
                Result = "—"
            };
            scheduler.Describe(spec, row);
            rows[spec.Id] = row;
        }
        foreach (var link in Links.Managed(includeStale: true).Where(link => link.Kind != Destination.Original))
        {
            if (!rows.TryGetValue(link.Id, out var row))
            {
                row = new Entry { Id = link.Id, App = Path.GetFileNameWithoutExtension(link.Path) };
                rows[link.Id] = row;
            }
            if (link.Kind == Destination.Startup)
            {
                if (string.IsNullOrEmpty(row.StartupPath) || !link.Stale) row.StartupPath = link.Path;
                if (link.Stale) row.StartupStale = true;
            }
            else
            {
                if (string.IsNullOrEmpty(row.MenuPath) || !link.Stale) row.MenuPath = link.Path;
                if (link.Stale) row.MenuStale = true;
            }
        }
        return rows.Values.OrderBy(x => x.App).ThenBy(x => x.Id).ToArray();
    }

    public void Ensure(Launch spec)
    {
        Installation.RequireRegistered();
        var scheduler = new Scheduler();
        if (spec.Shared)
        {
            if (!scheduler.SharedHere) Privileges.Elevate("shared");
            profiles.Save(spec);
            return;
        }
        var existing = scheduler.Find(spec.Id);
        if (existing == null) Privileges.Elevate("approve", spec.Id, spec.Source);
    }

    public string Create(Launch spec, Destination kind)
    {
        if (kind == Destination.Startup) spec.ValidateStartup();
        Ensure(spec);
        return Add(spec.Id, kind, spec);
    }

    private Launch Find(Scheduler scheduler, string id) => scheduler.Find(id) ?? profiles.Find(id)
        ?? throw new InvalidOperationException("未找到此启动配置。");

    public string Add(string id, Destination kind, Launch source = null)
    {
        Installation.RequireRegistered();
        var scheduler = new Scheduler();
        var spec = Find(scheduler, id);
        var entry = new Entry();
        scheduler.Describe(spec, entry);
        if (!entry.Enabled) throw new InvalidOperationException("任务不可用，请重新添加。");
        if (kind == Destination.Startup) spec.ValidateStartup();
        else spec.Validate();
        return Links.Add(source ?? spec, kind);
    }

    public void Revoke(string id)
    {
        if (Links.Managed(includeStale: true).Any(x => x.Id == id && x.Kind != Destination.Original))
            throw new InvalidOperationException("请先移出开始菜单并关闭该应用的自启。");
        var scheduler = new Scheduler();
        var app = Find(scheduler, id);
        if (!app.Shared || (scheduler.HasShared && !profiles.All().Any(p => p.Id != id)))
            Privileges.Elevate("revoke", Scheduler.Name(app));
        if (app.Shared) profiles.Remove(id);
    }

    public void Run(string id)
    {
        Installation.RequireRegistered();
        var scheduler = new Scheduler();
        scheduler.Run(Find(scheduler, id));
    }

    // 保留 CLI 专用的「动态授权」分发入口（不在 GUI 暴露，切勿误删）。
    // 由单一高权限动态计划任务通过 `--dispatch <配置ID>` 直接以管理员权限拉起目标应用，不二次弹 UAC。
    public void Dispatch(string id)
    {
        Installation.RequireRegistered();
        var app = profiles.Find(id) ?? throw new ArgumentException("找不到该动态授权配置。");
        app.Validate();
        Process.Start(new ProcessStartInfo(app.Target, app.Args)
        {
            WorkingDirectory = app.Folder,
            UseShellExecute = true
        })?.Dispose();
    }
}

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Length != 0 && args[0] is not ("--admin" or "--sendto" or "--run" or "--dispatch"))
            return CommandLine.Execute(args);
        try
        {
            if (args.Length > 0 && args[0] == "--admin") return Privileges.AdminCommand(args);
            // 动态授权任务以最高权限调用 --dispatch，需在普通权限检查之前放行（CLI 专用逻辑，切勿误删）。
            if (args.Length == 2 && args[0] == "--dispatch")
            {
                new ApplicationService().Dispatch(args[1]);
                return 0;
            }
            if (Privileges.IsAdmin) throw new InvalidOperationException("请从普通桌面启动。需要管理员权限时系统会单独请求确认。");
            var service = new ApplicationService();
            if (args.Length == 2 && args[0] == "--run") service.Run(args[1]);
            else if (args.Length > 1 && args[0] == "--sendto")
            {
                foreach (var source in args.Skip(1)) service.Create(Launch.Resolve(source), Destination.Original);
            }
            else if (args.Length == 0)
            {
                var app = new Application();
                var window = CreateWindow();
                new Manager(window, service);
                app.Run(window);
            }
            else throw new ArgumentException("请选择本地 EXE 或原始 LNK。");
            return 0;
        }
        catch (OperationCanceledException) { return 2; }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223) { return 2; }
        catch (Exception ex)
        {
            FluentDialog.Alert(null, "操作未能完成", ex.GetBaseException().Message, DialogTone.Danger);
            return 1;
        }
    }

    internal static Window CreateWindow()
    {
        using var stream = typeof(Program).Assembly.GetManifestResourceStream("MainWindow.xaml");
        return (Window)System.Windows.Markup.XamlReader.Load(stream);
    }
}

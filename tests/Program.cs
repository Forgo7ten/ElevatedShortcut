using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using ElevatedShortcut;

internal static class Checks
{
    static int count;
    static void Check(bool ok, string name)
    {
        if (!ok) throw new Exception(name);
        Console.WriteLine("PASS " + name);
        count++;
    }

    static void Reject(Action action, string name)
    {
        try { action(); }
        catch (Exception) { Check(true, name); return; }
        throw new Exception("Expected rejection: " + name);
    }

    [STAThread]
    public static int Main()
    {
        string temp = Path.Combine(Path.GetTempPath(), "ElevatedShortcut-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try
        {
            FolderTests(temp);
            LayoutTests();
            CommandLineTests();
            Console.WriteLine($"{count} checks passed.");
            return 0;
        }
        catch (Exception e) { Console.Error.WriteLine(e); return 1; }
        finally { Directory.Delete(temp, true); }
    }

    private static void FolderTests(string root)
    {
        string At(string name) => Path.Combine(root, name);
        var p = new Paths(At(@"Install\ElevatedShortcut-v1.0.0-win-x64.exe"), At("Programs"), At("Startup"), At("SendTo"), At("Desktop"));
        var links = new Links(p);
        var install = new Installation(p);
        Directory.CreateDirectory(p.Root);
        File.Copy(Paths.System.Exe, p.Exe);
        Check(install.Inspect(() => null).State == "Missing", "unregistered portable app");
        Check(!Directory.Exists(Path.Combine(p.Root, "data")) && !Directory.Exists(p.Menu), "read-only detection");
        links.InstallEntry(true);
        links.InstallEntry(false);
        links.InstallEntry(true);
        Check(install.Inspect(() => p.Exe).State == "Ready", "actual Shell links and registered location");
        Check(install.Inspect(() => At("Other")).State == "Partial", "stale registry path rejected");
        Check(install.Inspect(() => Path.Combine(p.Root, "other.exe")).State == "Partial", "different executable in the same directory rejected");
        Check(install.Inspect(() => throw new UnauthorizedAccessException()).State == "Unknown", "unreadable receipt");
        Check(Path.GetDirectoryName(p.Manager) == At(@"Programs\ElevatedShortcut"), "dedicated Programs group");

        var foreign = ShellLink.Read(p.SendTo);
        foreign.Description = "Another product";
        foreign.Save(p.SendTo, true);
        Reject(() => links.InstallEntry(false), "foreign shortcut name cannot be overwritten");
        Check(install.Inspect(() => p.Exe).State == "Partial", "modified entry reported");
        var source = At("测试 App.lnk");
        var invalid = At("invalid.txt");
        File.WriteAllText(invalid, "sample");
        Reject(() => Launch.Resolve(invalid), "reject unsupported source");
        Reject(() => Launch.Resolve(At("missing.exe")), "reject missing source");
        Reject(() => new Launch(@"\\test\files\app.exe", "", root, false).Validate(), "reject network target");
        string target = Path.Combine(Environment.SystemDirectory, "notepad.exe");
        new ShellLink { Target = target, Arguments = "--tray", Directory = Environment.SystemDirectory, Icon = target, IconIndex = 2 }.Save(source);
        var app = Launch.Resolve(source);
        Check(Paths.Same(app.Target, target) && app.Args == "--tray" && app.IconIndex == 2, "native LNK metadata round trip");
        app.ValidateStartup();
        Reject(() => new Launch(target, "script.cmd", Environment.SystemDirectory, false).ValidateStartup(), "unattended arguments blocked");
        var external = At("Portable.exe");
        File.Copy(target, external);
        new Launch(external, "", root, false).ValidateStartup();
        Check(app.Id == new Launch(target.ToLowerInvariant(), app.Args, app.Folder.ToUpperInvariant(), false).Id, "path casing is normalized");
        Reject(() => new Launch(target, "$(Arg0)", app.Folder, false).Validate(), "reject task parameter placeholders");
        var other = new Launch(target, "--silent", app.Folder, false);
        var shared = Launch.Resolve(source, true);
        var sharedOther = new Launch(target, "--silent", app.Folder, true);
        Check(Scheduler.Name(shared) == Scheduler.Name(sharedOther) && shared.Id != sharedOther.Id, "one shared task, separate profiles");
        Check(Scheduler.Name(app) != Scheduler.Name(other) && app.Id != shared.Id, "distinct dedicated jobs");
        Reject(shared.ValidateStartup, "shared mode is excluded from login");
        var profiles = new Profiles(p);
        profiles.Save(shared);
        profiles.Save(sharedOther);
        Check(profiles.Find(shared.Id)?.Args == "--tray", "portable shared profile");
        profiles.Remove(shared.Id);
        Check(profiles.All().Single().Id == sharedOther.Id, "removing a profile preserves others");
        profiles.Remove(sharedOther.Id);
        Check(profiles.Find("../bad") == null, "invalid ID rejected");
        // Exercise the actual Scheduler COM interface without registering or running a task.
        var scheduler = new Scheduler();
        foreach (var spec in new[] { app, shared })
        {
            dynamic definition = scheduler.CreateDefinition(spec.Shared ? null : spec);
            string desc = (string)definition.RegistrationInfo.Description;
            string[] lines = desc.ReplaceLineEndings("\n").Split('\n');
            Check(lines.Length == 3 && lines[1].StartsWith("| ") && lines[2].StartsWith("| "), "pipe-prefixed multiline description " + spec.Mode);
            Scheduler.ValidateDefinition(definition, Scheduler.Name(spec));
            // Verify XML CRLF->LF normalization stays valid.
            definition.RegistrationInfo.Description = desc.Replace("\r\n", "\n");
            Scheduler.ValidateDefinition(definition, Scheduler.Name(spec));
            definition.RegistrationInfo.Description = desc;
            Check((int)definition.Triggers.Count == 0 && (int)definition.Actions.Count == 1, "demand-only " + spec.Mode);
            Check((int)definition.Principal.RunLevel == 1, "correct task privilege");
            if (!spec.Shared) Check(Paths.Same((string)definition.Actions[1].Path, target), "dedicated EXE action");
            string directory = definition.Actions[1].WorkingDirectory;
            definition.Actions[1].WorkingDirectory = "";
            Reject(() => Scheduler.ValidateDefinition(definition, Scheduler.Name(spec)), "reject missing task directory");
            definition.Actions[1].WorkingDirectory = directory;
            definition.Actions[1].Arguments = "untrusted";
            Reject(() => Scheduler.ValidateDefinition(definition, Scheduler.Name(spec)), "reject modified task action");
        }
        string normal = links.Add(app, Destination.Original);
        Check(normal == At("测试 App (Admin).lnk") && !Directory.Exists(p.Startup), "original directory only");
        Check(Directory.GetFiles(p.Menu).Length == 1, "no automatic menu copy");
        Check(ShellLink.Read(normal).Target.Equals(p.Exe, StringComparison.OrdinalIgnoreCase), "launcher points at current portable directory");
        Check(links.Add(app, Destination.Original) == normal, "idempotent source shortcut");
        Reject(() => Launch.Resolve(normal), "reject recursive manager link");
        string menu = links.Add(app, Destination.Menu);
        Check(!Directory.Exists(p.Startup) && Path.GetDirectoryName(menu) == p.Menu, "explicit menu link only");
        string startup = links.Add(app, Destination.Startup);
        Check(Path.GetDirectoryName(startup) == p.Startup && ShellLink.Read(startup).Arguments == "--run " + app.Id,
            "Startup uses the approved application ID");
        var alias = new Launch(target, app.Args, app.Folder, false, At("Alias.lnk"));
        Check(links.Add(alias, Destination.Startup) == startup && Directory.GetFiles(p.Startup).Length == 1, "same approval added once");
        links.Remove(app.Id, Destination.Startup);
        Check(!File.Exists(startup) && File.Exists(menu) && File.Exists(normal), "disable startup independently");
        links.Remove(app.Id, Destination.Menu);
        Check(!File.Exists(menu) && File.Exists(normal), "remove menu copy independently");
        File.WriteAllText(menu, "foreign");
        var otherMenu = links.Add(app, Destination.Menu);
        Check(File.ReadAllText(menu) == "foreign" && otherMenu != menu, "never clobber a foreign file");
        var changed = ShellLink.Read(otherMenu);
        changed.Arguments = "modified";
        changed.Save(otherMenu, true);
        Reject(() => links.Remove(app.Id, Destination.Menu), "tampered shortcut preserved");
        string blocked = At("blocked");
        File.WriteAllText(blocked, "occupied");
        var relocated = new Launch(target, app.Args, app.Folder, false, Path.Combine(blocked, "Source.exe"));
        var fallback = links.Add(relocated, Destination.Original);
        Check(Path.GetDirectoryName(fallback) == p.Desktop, "fallback directly to desktop");
        Directory.Delete(p.Startup);
        File.WriteAllText(p.Startup, "occupied");
        Reject(() => links.Add(app, Destination.Startup), "no desktop fallback for Startup");
        var moved = new Paths(At(@"Moved\ElevatedShortcut-v1.0.1-win-x64-standalone.exe"), At("Programs"), p.Startup, At("SendTo"), p.Desktop);
        Directory.Move(p.Root, moved.Root);
        File.Move(Path.Combine(moved.Root, Path.GetFileName(p.Exe)), moved.Exe);
        links = new Links(moved);
        links.InstallEntry(true);
        links.Repair();
        Check(!Directory.Exists(Path.Combine(moved.Root, "data")), "moving and re-registering creates no data directory");
        var renamed = new Paths(Path.Combine(moved.Root, "工具 新版.exe"), At("Programs"), p.Startup, At("SendTo"), p.Desktop);
        File.Move(moved.Exe, renamed.Exe);
        links = new Links(renamed);
        links.InstallEntry(true);
        links.Repair();
        Check(Paths.Same(ShellLink.Read(renamed.Manager).Target, renamed.Exe), "manager follows the current filename");
        links.Uninstall();
        Check(File.Exists(renamed.Exe), "uninstall leaves portable executable intact");
        Check(!File.Exists(p.Manager), "uninstall removes manager entry");
        Check(File.Exists(normal) && File.Exists(fallback), "external original shortcuts are not tracked or deleted");
        Check(File.Exists(source) && File.Exists(p.SendTo) && File.Exists(otherMenu) && File.Exists(menu), "preserve originals and foreign links");

        // Move to a new directory without data: Startup/Menu links are discovered directly from system folders, repaired, and cleaned up.
        string freshRoot = At("FreshMove");
        var oldAppPaths = new Paths(Path.Combine(freshRoot, @"OldDir\ElevatedShortcut.exe"),
            Path.Combine(freshRoot, "Programs"), Path.Combine(freshRoot, "Startup"),
            Path.Combine(freshRoot, "SendTo"), Path.Combine(freshRoot, "Desktop"));
        Directory.CreateDirectory(oldAppPaths.Root);
        File.Copy(Paths.System.Exe, oldAppPaths.Exe);
        var oldLinks = new Links(oldAppPaths);
        oldLinks.InstallEntry(true);
        oldLinks.InstallEntry(false);
        string oldStartup = oldLinks.Add(app, Destination.Startup);
        string oldMenu = oldLinks.Add(app, Destination.Menu);
        Check(!Directory.Exists(Path.Combine(oldAppPaths.Root, "data")), "Startup and Menu links do not create data directory");

        var newAppPaths = new Paths(Path.Combine(freshRoot, @"NewDir\ElevatedShortcut.exe"),
            oldAppPaths.Menu[..^(@"\ElevatedShortcut".Length)], oldAppPaths.Startup,
            Path.GetDirectoryName(oldAppPaths.SendTo), oldAppPaths.Desktop);
        Directory.CreateDirectory(newAppPaths.Root);
        File.Copy(Paths.System.Exe, newAppPaths.Exe);
        var newLinks = new Links(newAppPaths);
        var newInstall = new Installation(newAppPaths);
        newLinks.InstallEntry(true);
        newLinks.InstallEntry(false);
        Check(newLinks.StaleCount() == 2, "stale Menu and Startup links detected directly from system folders");
        Check(newInstall.Inspect(() => newAppPaths.Exe).State == "Partial", "stale Startup/Menu links require re-registration even if entries match");
        Check(newLinks.Managed(includeStale: true).Count(x => x.Id == app.Id && x.Stale) == 2, "stale links visible in managed listing");
        Check(newLinks.Add(app, Destination.Startup) == oldStartup && Directory.GetFiles(newAppPaths.Startup).Length == 1,
            "adding existing stale startup repairs in-place without duplicate");
        Check(Paths.Same(ShellLink.Read(oldStartup).Target, newAppPaths.Exe) && newLinks.StaleCount() == 1,
            "repaired startup points to new executable");
        newLinks.Repair();
        Check(newLinks.StaleCount() == 0 && Paths.Same(ShellLink.Read(oldMenu).Target, newAppPaths.Exe),
            "re-register repairs remaining Menu/Startup links directly");
        Check(!Directory.Exists(Path.Combine(newAppPaths.Root, "data")), "repairing Startup and Menu links creates no data directory");
        Check(newInstall.Inspect(() => newAppPaths.Exe).State == "Ready", "inspection ready after repairing fixed links");

        Check(newLinks.Verified().Count(x => x.Id == app.Id) == 2, "Menu and Startup links discovered directly from system folders");
        newLinks.Remove(app.Id, Destination.Startup);
        Check(!File.Exists(oldStartup), "removing Startup link succeeds directly from Startup folder");
        newLinks.Uninstall();
        Check(!File.Exists(oldMenu), "uninstall removes discovered Menu link directly from Menu folder");
    }

    private static void CommandLineTests()
    {
        var assembly = typeof(Program).Assembly.GetName();
        var exe = Path.Combine(AppContext.BaseDirectory, assembly.Name + ".exe");
        (int Code, string Text) Run(string command)
        {
            using var process = Process.Start(new ProcessStartInfo(exe, command)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                CreateNoWindow = true
            });
            var output = process.StandardOutput.ReadToEndAsync();
            if (!process.WaitForExit(15000))
            {
                process.Kill();
                throw new TimeoutException(command);
            }
            return (process.ExitCode, output.GetAwaiter().GetResult().Trim());
        }
        Check(Run("--version") == (0, assembly.Version.ToString(3)), "single EXE reports the project version");
        var help = Run("help");
        Check(help.Code == 0 && help.Text.Contains("uninstall"), "single EXE provides CLI help");
        var status = Run("status");
        Check(status.Code == 0 && status.Text.Contains(exe) && status.Text.Contains(Installation.Value),
            "status identifies the running executable");
        Check(Run("unknown").Code == 1, "invalid command returns a failure code");
    }

    static void LayoutTests()
    {
        var view = Program.CreateWindow();
        new Manager(view, new ApplicationService());
        foreach (var name in new[] { "NavInstall", "NavLogin", "NavFixed", "NavAbout", "BadgeButton", "SearchBox", "TaskWorkspace", "TaskListPanel", "TaskDetailsPanel", "DropOverlay", "InstallBanner", "AboutPanel", "Install", "Uninstall", "MenuLink", "Revoke", "Add" })
            Check(view.FindName(name) != null, "embedded WPF " + name);
        Check(view.FindName("Mode") == null, "GUI exposes dedicated mode only");
        Check(((Border)view.FindName("TaskListPanel")).AllowDrop, "application list supports file drag-and-drop");
        var content = (FrameworkElement)view.Content;
        content.Measure(new Size(860, 600));
        content.Arrange(new Rect(0, 0, 860, 600));
        content.UpdateLayout();
        Check((string)((Button)view.FindName("Uninstall")).Content == "卸载", "uninstall wording");
        var dialog = FluentDialog.Build(null, new DialogSpec
        {
            Title = "新建管理员快捷方式",
            Subtitle = "确认后将为该应用注册独立授权。",
            App = new DialogAppPreview { Name = "notepad", Target = Path.Combine(Environment.SystemDirectory, "notepad.exe"), ModeLabel = "独立授权" },
            Fields = new[] { new DialogField { Label = "目标程序", Value = Path.Combine(Environment.SystemDirectory, "notepad.exe") } },
            Callout = "测试安全提示",
            ConfirmText = "确认创建"
        });
        var dialogContent = (FrameworkElement)dialog.Content;
        dialogContent.Measure(new Size(490, 600));
        dialogContent.Arrange(new Rect(0, 0, 490, dialogContent.DesiredSize.Height));
        Check(dialogContent.DesiredSize.Height > 180, "FluentDialog renders structured confirmation");
        dialog.Close();
        view.Close();
    }
}

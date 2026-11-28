using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using static System.Environment;

namespace ElevatedShortcut;

internal sealed class Paths
{
    public static readonly string Sid = WindowsIdentity.GetCurrent().User.Value;
    public static readonly Paths System = new Paths(
        Environment.ProcessPath ?? throw new IOException("无法确定当前程序路径。"), Known(SpecialFolder.Programs),
        Known(SpecialFolder.Startup), Known(SpecialFolder.SendTo), Known(SpecialFolder.DesktopDirectory));

    public readonly string Root, Exe, Menu, Startup, SendTo, Desktop, Manager, Profiles;
    public Paths(string executable, string programs, string startup, string sendTo, string desktop)
    {
        Exe = Path.GetFullPath(executable);
        Root = Path.GetDirectoryName(Exe);
        Menu = Path.Combine(programs, "ElevatedShortcut");
        Manager = Path.Combine(Menu, "ElevatedShortcut 管理器.lnk");
        Startup = startup;
        SendTo = Path.Combine(sendTo, "Create Admin LNK.lnk");
        Desktop = desktop;
        Profiles = Path.Combine(Root, "data", Sid, "shared");
    }

    public static string Known(SpecialFolder folder)
    {
        var path = GetFolderPath(folder, SpecialFolderOption.DoNotVerify);
        if (string.IsNullOrEmpty(path)) throw new IOException("无法定位 Windows 目录 " + folder);
        return path;
    }
    public static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    public static bool Redirected(string path) => (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;
    public static void RemoveEmpty(string dir)
    {
        if (Directory.Exists(dir) && !Redirected(dir) && !Directory.EnumerateFileSystemEntries(dir).Any())
            Directory.Delete(dir);
    }
}

internal sealed class Launch
{
    public readonly string Target, Args, Folder, Id, Source, Name, Icon;
    public readonly int IconIndex;
    // 保留 CLI 专用的「动态授权」模式（Shared == true，不在 GUI 创建入口暴露，切勿误删）。
    public readonly bool Shared;
    public string Mode => Shared ? "动态授权" : "独立授权";

    public Launch(string target, string args, string folder, bool shared, string source = null, string icon = null, int index = 0)
    {
        Target = target;
        Args = args ?? "";
        Folder = folder;
        Shared = shared;
        Source = source ?? target;
        Name = Path.GetFileNameWithoutExtension(Source);
        Icon = string.IsNullOrWhiteSpace(icon) ? target : icon;
        IconIndex = string.IsNullOrWhiteSpace(icon) ? 0 : index;
        Id = Hash(string.Join("\0", Paths.Sid, shared ? "shared" : "app", Target.ToUpperInvariant(), Args, Folder.ToUpperInvariant()));
    }

    public static string Hash(string value)
    {
        using var sha = SHA256.Create();
        return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(value)), 0, 16).Replace("-", "").ToLowerInvariant();
    }

    public static bool IsId(string id) => id != null && Regex.IsMatch(id, @"\A[0-9a-f]{32}\z");
    public string Info => "目标　" + Target + "\n参数　" + (Args.Length == 0 ? "无" : Args) + "\n目录　" + Folder;

    public static Launch Resolve(string source, bool shared = false)
    {
        string path = Path.GetFullPath(source);
        if (!File.Exists(path)) throw new FileNotFoundException("找不到文件 " + path);
        var link = new ShellLink { Target = path };
        if (Paths.Same(Path.GetExtension(path), ".lnk"))
        {
            link = ShellLink.Read(path);
            if (link.Description.StartsWith(Links.Marker, StringComparison.Ordinal))
                throw new ArgumentException("请选择原始程序或原始快捷方式。");
        }
        else if (!Paths.Same(Path.GetExtension(path), ".exe"))
            throw new ArgumentException("仅支持 EXE 或指向本地 EXE 的 LNK。");

        string target = LocalPath(link.Target);
        string folder = string.IsNullOrWhiteSpace(link.Directory) ? Path.GetDirectoryName(target) : LocalPath(link.Directory);
        if (Paths.Same(target, Paths.System.Exe))
            throw new ArgumentException("请选择需要授权的应用，不能授权管理器自身。");
        var result = new Launch(target, link.Arguments, folder, shared, path, link.Icon, link.IconIndex);
        result.Validate();
        return result;
    }

    private static string LocalPath(string input)
    {
        string path = ExpandEnvironmentVariables(input);
        if (!Regex.IsMatch(path, @"\A[A-Za-z]:[\\/]") || path.IndexOf(':', 2) >= 0)
            throw new ArgumentException("目标与工作目录必须使用本地绝对路径。");
        path = Path.GetFullPath(path);
        if (new DriveInfo(Path.GetPathRoot(path)).DriveType == DriveType.Network)
            throw new ArgumentException("不支持映射网络驱动器。");
        return path;
    }

    public void Validate()
    {
        if (!Paths.Same(LocalPath(Target), Target) || !Paths.Same(Path.GetExtension(Target), ".exe") || !File.Exists(Target))
            throw new FileNotFoundException("目标必须是本地已存在的 EXE。", Target);
        if (!Paths.Same(LocalPath(Folder), Folder) || !Directory.Exists(Folder))
            throw new DirectoryNotFoundException("工作目录不存在 " + Folder);
        if (Args.Contains("$(") || Target.Contains("$(") || Folder.Contains("$("))
            throw new ArgumentException("启动配置不能包含任务参数占位符。");
        if (Args.Length > 32766 || Args.IndexOfAny(new[] { '\0', '\n', '\r' }) >= 0)
            throw new ArgumentException("启动参数过长或包含换行符。");
    }

    public void ValidateStartup()
    {
        Validate();
        if (Shared) throw new InvalidOperationException("登录自启仅支持独立授权模式。");
        foreach (var part in Regex.Split(Args.Trim(), @"\s+"))
            if (part.Length > 0 && !Regex.IsMatch(part, @"\A(--?|/)(minimized|minimise|minimize|tray|silent|background|autostart|startup)\z", RegexOptions.IgnoreCase))
                throw new ArgumentException("登录自启仅支持无参数或常见托盘、最小化启动开关。");
        foreach (string path in new[] { Target, Folder })
            for (string part = path; !string.IsNullOrEmpty(part); part = Path.GetDirectoryName(part))
                if (Paths.Redirected(part)) throw new IOException("自启路径包含重解析点 " + part);
    }
}

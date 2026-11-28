using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text.Json;

namespace ElevatedShortcut;

// 保留 CLI 专用的「动态授权」模式配置存储（不在 GUI 暴露，切勿误删）。
// 该模式通过单一高权限计划任务按配置 ID 动态启动目标程序，使用 CLI 入口即代表用户接受相应风险。
internal sealed class Profiles
{
    private readonly string directory;
    public Profiles(Paths paths) => directory = paths.Profiles;
    private sealed record Profile(string Target, string Arguments, string Folder);

    public void Save(Launch app)
    {
        if (!app.Shared) throw new ArgumentException("只有动态授权模式使用路径配置。");
        Directory.CreateDirectory(directory);
        if (Paths.Redirected(directory)) throw new IOException("动态授权配置目录已重定向。");
        var path = Path.Combine(directory, app.Id + ".json");
        var temp = path + "." + Guid.NewGuid().ToString("N");
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(new Profile(app.Target, app.Args, app.Folder)));
            File.Move(temp, path, true);
        }
        finally { File.Delete(temp); }
    }

    public Launch Find(string id)
    {
        if (!Launch.IsId(id)) return null;
        var path = Path.Combine(directory, id + ".json");
        if (!File.Exists(path) || Paths.Redirected(directory) || Paths.Redirected(path) || new FileInfo(path).Length > 256000) return null;
        try
        {
            var p = JsonSerializer.Deserialize<Profile>(File.ReadAllText(path));
            if (p?.Target == null || p.Folder == null) return null;
            var app = new Launch(p.Target, p.Arguments, p.Folder, true);
            return app.Id == id ? app : null;
        }
        catch (JsonException) { return null; }
    }

    public IEnumerable<Launch> All()
    {
        if (!Directory.Exists(directory) || Paths.Redirected(directory)) yield break;
        foreach (var file in Directory.EnumerateFiles(directory, "*.json"))
        {
            var spec = Find(Path.GetFileNameWithoutExtension(file));
            if (spec != null) yield return spec;
        }
    }

    public void Remove(string id)
    {
        if (Find(id) != null) File.Delete(Path.Combine(directory, id + ".json"));
        Paths.RemoveEmpty(directory);
        string sidDir = Path.GetDirectoryName(directory);
        Paths.RemoveEmpty(sidDir);
        Paths.RemoveEmpty(Path.GetDirectoryName(sidDir));
    }
}

// 独立授权（默认）为每个应用注册固定的高权限计划任务；
// 动态授权（仅 CLI 保留，不在 GUI 暴露，切勿误删）注册单一高权限通用任务并通过 --dispatch $(Arg0) 动态分发启动。
internal sealed class Scheduler
{
    private const string Folder = @"\ElevatedShortcut";
    private const string Author = "ElevatedShortcut";
    private const string FolderAcl = "O:BAG:BAD:P(A;;FA;;;SY)(A;;FA;;;BA)(A;;FRFX;;;BU)";
    private static readonly string TaskAcl = "O:BAG:BAD:P(A;;FA;;;SY)(A;;FA;;;BA)(A;;FRFX;;;" + Paths.Sid + ")";
    // 保留 CLI 动态授权任务名称与分发参数，切勿误删。
    internal static readonly string SharedName = "Shared-" + Launch.Hash(Paths.Sid);
    private const string SharedAction = "--dispatch $(Arg0)";
    private readonly dynamic service;
    private dynamic folder;

    public Scheduler()
    {
        service = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service", true));
        service.Connect();
        try { folder = service.GetFolder(Folder); }
        catch (Exception e) when (Missing(e)) { }
    }

    private static bool Missing(Exception e) => e.HResult is unchecked((int)0x80070002) or unchecked((int)0x80070003);
    internal static string Name(Launch app) => app.Shared ? SharedName : "App-" + app.Id;
    private static string Mark(string name) => Author + "|" + Paths.Sid + "|" + name;

    private static string PrincipalSid(string user)
    {
        if (string.IsNullOrWhiteSpace(user)) throw new InvalidDataException("计划任务缺少用户身份。");
        if (user.StartsWith("S-1-", StringComparison.OrdinalIgnoreCase)) return user;
        return new NTAccount(user).Translate(typeof(SecurityIdentifier)).Value;
    }

    private dynamic Lookup(string name) => Lookup(name, out _);

    private dynamic Lookup(string name, out Launch app)
    {
        app = null;
        if (folder == null) return null;
        if (name != SharedName && (!name.StartsWith("App-", StringComparison.Ordinal) || !Launch.IsId(name[4..])))
            throw new ArgumentException("无效的任务编号。");
        dynamic task;
        try { task = folder.GetTask(name); }
        catch (Exception e) when (Missing(e)) { return null; }
        if ((string)task.Name != name) throw new InvalidDataException("计划任务名称不符。");
        app = ValidateDefinition(task.Definition, name);
        return task;
    }

    // 描述保留换行并在续行前加 "| "，在 XML/控制台按多行显示，在忽略裸 LF 的 taskschd.msc 中也会自然拼成 " | " 分隔。
    internal static Launch ValidateDefinition(dynamic d, string name)
    {
        bool shared = name == SharedName;
        string description = (string)d.RegistrationInfo.Description ?? "";
        string[] lines = description.ReplaceLineEndings("\n").Split('\n');
        string expectedMode = shared ? "动态授权" : "独立授权";
        if ((string)d.RegistrationInfo.Author != Author || lines.Length != 3 ||
            lines[0].TrimEnd() != expectedMode || !lines[1].StartsWith("| ", StringComparison.Ordinal) ||
            lines[2].TrimEnd() != "| " + Mark(name) ||
            PrincipalSid((string)d.Principal.UserId) != Paths.Sid || (int)d.Principal.LogonType != 3 ||
            (int)d.Principal.RunLevel != 1 || (int)d.Triggers.Count != 0 || (int)d.Actions.Count != 1)
            throw new InvalidDataException("计划任务身份不符，已停止操作 " + name);
        string recordedPath = lines[1][2..].TrimEnd();
        dynamic a = d.Actions[1];
        if ((int)a.Type != 0) throw new InvalidDataException("计划任务动作异常。");
        string path = (string)a.Path, args = (string)a.Arguments ?? "", wd = (string)a.WorkingDirectory;
        if (!Path.IsPathFullyQualified(path ?? "") || !Path.IsPathFullyQualified(wd ?? ""))
            throw new InvalidDataException("计划任务缺少有效的目标或工作目录。");
        if (shared)
        {
            if (!Paths.Same(Path.GetExtension(path), ".exe") || !Paths.Same(path, recordedPath) ||
                !Paths.Same(Path.GetDirectoryName(path), wd) || args != SharedAction)
                throw new InvalidDataException("动态授权任务已被修改。");
            return null;
        }
        var spec = new Launch(path, args, wd, false);
        if (Name(spec) != name) throw new InvalidDataException("独立授权任务已被修改 " + name);
        return spec;
    }

    internal dynamic CreateDefinition(Launch app)
    {
        dynamic d = service.NewTask(0);
        bool shared = app == null;
        string name = shared ? SharedName : Name(app);
        d.RegistrationInfo.Author = Author;
        d.RegistrationInfo.Description = (shared ? "动态授权" : "独立授权")
            + " \r\n| " + (shared ? Paths.System.Exe : app.Target)
            + " \r\n| " + Mark(name);
        d.Principal.UserId = Paths.Sid;
        d.Principal.LogonType = 3;
        d.Principal.RunLevel = 1;
        d.Settings.AllowDemandStart = true;
        d.Settings.DisallowStartIfOnBatteries = false;
        d.Settings.StopIfGoingOnBatteries = false;
        d.Settings.ExecutionTimeLimit = "PT0S";
        d.Settings.MultipleInstances = 0;
        d.Settings.Priority = 4;
        dynamic action = d.Actions.Create(0);
        action.Path = shared ? Paths.System.Exe : app.Target;
        action.Arguments = shared ? SharedAction : app.Args;
        action.WorkingDirectory = shared ? Paths.System.Root : app.Folder;
        return d;
    }

    public void Register(Launch app = null)
    {
        string name = app == null ? SharedName : Name(app);
        var existing = Lookup(name);
        if (folder == null) folder = service.GetFolder(@"\").CreateFolder(Author, FolderAcl);
        dynamic d = CreateDefinition(app);
        // Only replace a positively identified entry. Keep the caller read/execute-only.
        int flags = (existing == null ? 2 : 4) | 16;
        folder.RegisterTaskDefinition(name, d, flags, null, null, 3, TaskAcl);
        if (Lookup(name) == null) throw new IOException("未能验证新建的计划任务。");
    }

    public IEnumerable<Launch> Fixed()
    {
        if (folder == null) yield break;
        dynamic tasks = folder.GetTasks(1);
        for (int i = 1; i <= (int)tasks.Count; i++)
        {
            dynamic task = tasks[i];
            string name = (string)task.Name;
            if (!name.StartsWith("App-", StringComparison.Ordinal) || !Launch.IsId(name[4..])) continue;
            Launch app;
            try { app = ValidateDefinition(task.Definition, name); }
            catch (Exception e) when (e is InvalidDataException or UnauthorizedAccessException or COMException or IdentityNotMappedException) { continue; }
            yield return app;
        }
    }

    public Launch Find(string id)
    {
        Lookup("App-" + id, out var app);
        return app;
    }
    public bool HasShared => Lookup(SharedName) != null;
    public bool SharedHere
    {
        get
        {
            dynamic task = Lookup(SharedName);
            return IsLocalDispatcher(task);
        }
    }

    private static bool IsLocalDispatcher(dynamic task) =>
        task != null && Paths.Same((string)task.Definition.Actions[1].Path, Paths.System.Exe);

    public void Run(Launch app)
    {
        app.Validate();
        dynamic task = Lookup(Name(app)) ?? throw new InvalidOperationException("授权任务已不存在，请重新添加。");
        if (!(bool)task.Enabled || !(bool)task.Definition.Settings.AllowDemandStart) throw new InvalidOperationException("计划任务已停用。");
        if (app.Shared)
        {
            if (!IsLocalDispatcher(task)) throw new InvalidOperationException("请重新注册便携目录。");
            task.Run(app.Id);
            return;
        }
        task.Run(null);
    }

    public void Describe(Launch app, Entry row)
    {
        dynamic task = Lookup(Name(app));
        row.Authorized = app.Shared ? IsLocalDispatcher(task) : task != null;
        row.Enabled = row.Authorized && (bool)task.Enabled && (bool)task.Definition.Settings.AllowDemandStart;
        if (!row.Authorized || app.Shared) return;
        var date = (DateTime)task.LastRunTime;
        if (date.Year > 1900 && (int)task.LastTaskResult != 0x41303)
        {
            row.LastRun = date.ToString("yyyy-MM-dd HH:mm");
            row.Result = task.LastTaskResult.ToString();
        }
    }

    public void Remove(string name)
    {
        if (Lookup(name) != null) folder.DeleteTask(name, 0);
        if (folder != null && folder.GetTasks(1).Count == 0 && folder.GetFolders(0).Count == 0)
        {
            service.GetFolder(@"\").DeleteFolder(Author, 0);
            folder = null;
        }
    }
}

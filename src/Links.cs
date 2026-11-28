using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace ElevatedShortcut;

internal enum Destination { Original, Menu, Startup }

internal readonly record struct ManagedLink(string Path, string Id, Destination Kind, bool Stale);

internal sealed class Links
{
    public const string Marker = "ElevatedShortcut|";
    private readonly Paths paths;
    public Links(Paths paths) { this.paths = paths; }

    public ShellLink Entry(bool manager) => new()
    {
        Target = paths.Exe,
        Directory = paths.Root,
        Arguments = manager ? "" : "--sendto",
        Description = Marker + (manager ? "Manager" : "SendTo")
    };

    public void InstallEntry(bool manager)
    {
        string path = manager ? paths.Manager : paths.SendTo;
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        var expected = Entry(manager);
        if (Directory.Exists(path)) throw new IOException("入口被同名目录占用 " + path);
        bool exists = File.Exists(path);
        if (exists)
        {
            if (Paths.Redirected(path) || ShellLink.Read(path).Description != expected.Description)
                throw new IOException("同名文件不属于本工具，已保留 " + path);
        }
        expected.Save(path, exists);
    }

    public void RemoveEntry(bool manager, string previous = null)
    {
        string path = manager ? paths.Manager : paths.SendTo;
        var expected = Entry(manager);
        if (Matches(path, expected)) File.Delete(path);
        else if (!string.IsNullOrEmpty(previous) && Path.IsPathFullyQualified(previous))
        {
            expected.Directory = Path.GetDirectoryName(previous);
            expected.Target = previous;
            if (Matches(path, expected)) File.Delete(path);
        }
    }

    private ShellLink Expected(string id, Destination kind) => new()
    {
        Target = paths.Exe,
        Directory = paths.Root,
        Arguments = "--run " + id,
        Description = Marker + kind + "|" + id
    };

    private static bool Matches(string path, ShellLink expected)
    {
        try { return File.Exists(path) && !Paths.Redirected(path) && expected.Matches(ShellLink.Read(path)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or COMException) { return false; }
    }

    private bool IsCurrent(ShellLink link) =>
        Paths.Same(link.Target, paths.Exe) && Paths.Same(link.Directory, paths.Root);

    private bool TryParseManagedLink(string path, Destination kind, out string id, out ShellLink link)
    {
        id = null;
        link = null;
        if (kind == Destination.Original) return false;
        string prefix = Marker + kind + "|";
        try
        {
            if (!File.Exists(path) || Paths.Redirected(path)) return false;
            link = ShellLink.Read(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or COMException) { return false; }
        if (!link.Description.StartsWith(prefix, StringComparison.Ordinal)) return false;
        string parsedId = link.Description[prefix.Length..];
        if (!Launch.IsId(parsedId) || link.Arguments != "--run " + parsedId) return false;
        if (string.IsNullOrEmpty(link.Target) || !Path.IsPathFullyQualified(link.Target) ||
            !Paths.Same(Path.GetExtension(link.Target), ".exe") ||
            !Paths.Same(Path.GetDirectoryName(link.Target), link.Directory))
            return false;
        id = parsedId;
        return true;
    }

    private void RetargetLink(string path)
    {
        var link = ShellLink.Read(path);
        link.Directory = paths.Root;
        link.Target = paths.Exe;
        link.Save(path, true);
    }

    private IEnumerable<(string Path, string Id, Destination Kind, ShellLink Link, bool Stale)> ScanFixed()
    {
        foreach (var (dir, kind) in new[] { (paths.Menu, Destination.Menu), (paths.Startup, Destination.Startup) })
        {
            if (!Directory.Exists(dir) || Paths.Redirected(dir)) continue;
            IEnumerable<string> files;
            try { files = Directory.EnumerateFiles(dir, "*.lnk"); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { continue; }
            foreach (string file in files)
            {
                if (TryParseManagedLink(file, kind, out string id, out var link))
                    yield return (file, id, kind, link, !IsCurrent(link));
            }
        }
    }

    public IEnumerable<ManagedLink> Managed(bool includeStale = false)
    {
        foreach (var item in ScanFixed())
        {
            if (!includeStale && item.Stale) continue;
            yield return new ManagedLink(item.Path, item.Id, item.Kind, item.Stale);
        }
    }

    public IEnumerable<ManagedLink> Verified() => Managed(includeStale: false);

    public int StaleCount() => ScanFixed().Count(item => item.Stale);

    public void Repair()
    {
        foreach (var item in ScanFixed())
        {
            if (item.Stale) RetargetLink(item.Path);
        }
    }

    public string Add(Launch spec, Destination kind)
    {
        if (kind != Destination.Original)
        {
            var existing = ScanFixed().Where(link => link.Kind == kind && link.Id == spec.Id).ToArray();
            if (existing.Length > 0)
            {
                foreach (var item in existing)
                    if (item.Stale) RetargetLink(item.Path);
                return existing[0].Path;
            }
            return SaveIn(kind == Destination.Menu ? paths.Menu : paths.Startup, spec, kind);
        }
        string dir = Path.GetDirectoryName(spec.Source);
        try { return SaveIn(dir, spec, kind); }
        catch (Exception ex) when (!Paths.Same(dir, paths.Desktop) && ex is IOException or UnauthorizedAccessException or COMException)
        {
            return SaveIn(paths.Desktop, spec, kind);
        }
    }

    private string SaveIn(string dir, Launch spec, Destination kind)
    {
        Directory.CreateDirectory(dir);
        var link = Expected(spec.Id, kind);
        link.Icon = spec.Icon;
        link.IconIndex = spec.IconIndex;
        string name = spec.Name + (spec.Shared ? " (Admin Dynamic)" : " (Admin)");
        for (int i = 1; i <= 99; i++)
        {
            string path = Path.Combine(dir, name + (i == 1 ? "" : " (" + i + ")") + ".lnk");
            bool exists = Matches(path, link);
            if (!exists && (File.Exists(path) || Directory.Exists(path))) continue;
            if (!exists) link.Save(path);
            return path;
        }
        throw new IOException("无法找到可用的快捷方式名称。");
    }

    public void Remove(string id, Destination kind)
    {
        var links = Managed(includeStale: true).Where(item => item.Kind == kind && item.Id == id).ToArray();
        if (links.Length == 0) throw new IOException("链接已移动、修改或被删除。请刷新列表。");
        foreach (var link in links)
            if (File.Exists(link.Path)) File.Delete(link.Path);
    }

    public void Uninstall(string previous = null)
    {
        foreach (var link in Managed(includeStale: true).ToArray())
            if (File.Exists(link.Path)) File.Delete(link.Path);
        RemoveEntry(false, previous);
        RemoveEntry(true, previous);
        Paths.RemoveEmpty(paths.Profiles);
        Paths.RemoveEmpty(Path.GetDirectoryName(paths.Profiles));
        Paths.RemoveEmpty(Path.Combine(paths.Root, "data"));
        Paths.RemoveEmpty(paths.Menu);
    }
}

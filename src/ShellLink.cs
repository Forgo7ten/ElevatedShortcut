using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;

namespace ElevatedShortcut;

// IShellLinkW is the native Explorer format. No script host and no "resolve"
// call that might prompt, search the network or silently retarget a file.
internal sealed class ShellLink
{
    public string Target = "", Arguments = "", Directory = "", Description = "", Icon = "";
    public int IconIndex;

    public static ShellLink Read(string path)
    {
        var shell = (IShellLinkW)new NativeShellLink();
        try
        {
            ((IPersistFile)shell).Load(path, 0);
            var text = new StringBuilder(32768);
            var link = new ShellLink();
            shell.GetPath(text, text.Capacity, IntPtr.Zero, 4);
            link.Target = text.ToString();
            shell.GetArguments(text.Clear(), text.Capacity);
            link.Arguments = text.ToString();
            shell.GetWorkingDirectory(text.Clear(), text.Capacity);
            link.Directory = text.ToString();
            shell.GetDescription(text.Clear(), text.Capacity);
            link.Description = text.ToString();
            shell.GetIconLocation(text.Clear(), text.Capacity, out link.IconIndex);
            link.Icon = text.ToString();
            return link;
        }
        finally { Marshal.FinalReleaseComObject(shell); }
    }

    public void Save(string path, bool replace = false)
    {
        var shell = (IShellLinkW)new NativeShellLink();
        string temp = Path.Combine(Path.GetDirectoryName(path), Guid.NewGuid().ToString("N") + ".lnk");
        try
        {
            shell.SetPath(Target);
            shell.SetArguments(Arguments);
            shell.SetWorkingDirectory(Directory);
            shell.SetDescription(Description);
            shell.SetIconLocation(string.IsNullOrEmpty(Icon) ? Target : Icon, IconIndex);
            ((IPersistFile)shell).Save(temp, true);
            File.Move(temp, path, replace);
        }
        finally
        {
            Marshal.FinalReleaseComObject(shell);
            if (File.Exists(temp)) File.Delete(temp);
        }
    }

    public bool Matches(ShellLink other) =>
        Paths.Same(Target, other.Target) && Paths.Same(Directory, other.Directory) &&
        Arguments == other.Arguments && Description == other.Description;

    [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
    private class NativeShellLink { }

    // The vtable order must match shobjidl_core.h, including unused slots.
    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F9-0000-0000-C000-000000000046")]
    private interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder path, int size, IntPtr data, uint flags);
        void GetIDList(out IntPtr pidl);
        void SetIDList(IntPtr pidl);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder value, int size);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string value);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder value, int size);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string value);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder value, int size);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string value);
        void GetHotkey(out short hotkey);
        void SetHotkey(short hotkey);
        void GetShowCmd(out int show);
        void SetShowCmd(int show);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder value, int size, out int index);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string value, int index);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string value, uint reserved);
        void Resolve(IntPtr owner, uint flags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string path);
    }
}

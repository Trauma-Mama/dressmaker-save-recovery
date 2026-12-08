using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

internal static class WindowsPath
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    internal static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security,
                                                      uint disposition, uint flags, IntPtr template);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    private static extern uint GetFinalPathNameByHandleW(SafeFileHandle file, StringBuilder name, uint length, uint flags);

    internal static string FullPath(string path)
    {
        if (String.IsNullOrWhiteSpace(path) || path.Length < 3 || path[1] != ':' ||
            (path[2] != '\\' && path[2] != '/') || path.IndexOf(':', 2) >= 0)
            throw new IOException("Choose an absolute local Windows path.");
        string full = Path.GetFullPath(path);
        return full.Length > 3 ? full.TrimEnd('\\') : full;
    }

    internal static string FinalPath(SafeFileHandle file)
    {
        var name = new StringBuilder(32768);
        uint size = GetFinalPathNameByHandleW(file, name, (uint)name.Capacity, 0);
        if (size == 0) throw new IOException("Could not resolve the open path.", new Win32Exception(Marshal.GetLastWin32Error()));
        if (size >= name.Capacity) throw new PathTooLongException();
        string path = name.ToString();
        return FullPath(path.StartsWith(@"\\?\", StringComparison.Ordinal) ? path.Substring(4) : path);
    }

    internal static string ResolveGameDirectory(string path)
    {
        // Follow junctions in the read-only Steam path before checking the game files.
        const uint readAttributes = 0x80, backupSemantics = 0x02000000, openExisting = 3;
        using (var folder = CreateFileW(FullPath(path), readAttributes, (uint)FileShare.ReadWrite, IntPtr.Zero,
                                        openExisting, backupSemantics, IntPtr.Zero))
        {
            if (folder.IsInvalid)
                throw new IOException("Could not open the Dressmaker folder.", new Win32Exception(Marshal.GetLastWin32Error()));
            return FinalPath(folder);
        }
    }
}

using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

internal static class WindowsPath
{
    private static readonly char[] InvalidNameChars = Path.GetInvalidFileNameChars();
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    internal static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security,
                                                      uint disposition, uint flags, IntPtr template);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    private static extern uint GetFinalPathNameByHandleW(SafeFileHandle file, StringBuilder name, uint length, uint flags);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    private static extern uint GetFullPathNameW(string input, uint length, StringBuilder output, IntPtr filePart);

    internal static string FullPath(string path)
    {
        if (String.IsNullOrWhiteSpace(path) || path.Length < 3 || path[1] != ':' ||
            !(path[0] >= 'A' && path[0] <= 'Z' || path[0] >= 'a' && path[0] <= 'z') ||
            (path[2] != '\\' && path[2] != '/') || path.IndexOf(':', 2) >= 0)
            throw new IOException("Choose an absolute local Windows path.");
        string full;
        if (path.Length < 248)
            full = Path.GetFullPath(path);
        else
        {
            if (path.Length > 32762) throw TooLong();
            foreach (string part in path.Substring(3).Split('\\', '/'))
            {
                if (part == "." || part == "..") continue;
                if (part.Length > 255) throw TooLong();
                if (part.IndexOfAny(InvalidNameChars) >= 0 || part.EndsWith(".", StringComparison.Ordinal) ||
                    part.EndsWith(" ", StringComparison.Ordinal) || System.Text.RegularExpressions.Regex.IsMatch(part,
                        @"\A(?:CON|PRN|AUX|NUL|COM[1-9¹²³]|LPT[1-9¹²³])(?:\.|$)",
                        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant))
                    throw new IOException("Choose a folder with ordinary Windows file and folder names.");
            }
            var buffer = new StringBuilder(Math.Min(32768, path.Length + 2));
            uint length = GetFullPathNameW(path, (uint)buffer.Capacity, buffer, IntPtr.Zero);
            if (length == 0) throw new IOException("Windows could not resolve this path. Choose a different local folder.");
            if (length >= buffer.Capacity) throw TooLong();
            full = buffer.ToString();
        }
        return full.Length > 3 ? full.TrimEnd('\\') : full;
    }

    internal static PathTooLongException TooLong()
    {
        return new PathTooLongException("Windows cannot open a path of this length. Choose a folder closer to the root of the drive, or shorten the file or folder name.");
    }

    // Keep ordinary drive paths for display and comparison. Verbatim paths go only to Win32.
    internal static string Native(string path)
    {
        return path.Length < 248 ? path : @"\\?\" + FullPath(path);
    }

    internal static string Parent(string path)
    {
        if (path.Length < 248) return Path.GetDirectoryName(path);
        string full = FullPath(path);
        int slash = full.LastIndexOf('\\');
        return full.Length == 3 ? null : slash == 2 ? full.Substring(0, 3) : full.Substring(0, slash);
    }

    internal static string FinalPath(SafeFileHandle file)
    {
        var name = new StringBuilder(32768);
        uint size = GetFinalPathNameByHandleW(file, name, (uint)name.Capacity, 0);
        if (size == 0) throw new IOException("Could not resolve the open path.", new Win32Exception(Marshal.GetLastWin32Error()));
        if (size >= name.Capacity) throw TooLong();
        string path = name.ToString();
        return FullPath(path.StartsWith(@"\\?\", StringComparison.Ordinal) ? path.Substring(4) : path);
    }

    internal static string ResolveGameDirectory(string path)
    {
        // Follow junctions in the read-only Steam path before checking the game files.
        const uint readAttributes = 0x80, backupSemantics = 0x02000000, openExisting = 3;
        using (var folder = CreateFileW(Native(FullPath(path)), readAttributes, (uint)FileShare.ReadWrite, IntPtr.Zero,
                                        openExisting, backupSemantics, IntPtr.Zero))
        {
            if (folder.IsInvalid)
                throw new IOException("Could not open the Dressmaker folder.", new Win32Exception(Marshal.GetLastWin32Error()));
            return FinalPath(folder);
        }
    }
}

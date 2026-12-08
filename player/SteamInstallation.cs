using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security;
using System.Text.RegularExpressions;
using Microsoft.Win32;

internal static class SteamInstallation
{
    [DllImport("shell32.dll", ExactSpelling = true)]
    private static extern int SHGetKnownFolderPath(ref Guid id, uint flags, IntPtr token, out IntPtr path);

    public static string SaveRoot
    {
        get
        {
            var id = new Guid("A520A1A4-1780-4FF6-BD18-167343C5AF16"); // FOLDERID_LocalAppDataLow
            IntPtr address;
            int hr = SHGetKnownFolderPath(ref id, 0, IntPtr.Zero, out address);
            try
            {
                Marshal.ThrowExceptionForHR(hr);
                return Path.Combine(Marshal.PtrToStringUni(address), @"Cozy Lives\Dressmaker");
            }
            finally { Marshal.FreeCoTaskMem(address); }
        }
    }

    internal sealed class DiscoveryResult
    {
        public WindowsCatalog Catalog { get; internal set; }
        public bool UnsupportedBuildFound { get; internal set; }
    }

    public static DiscoveryResult FindVerifiedGame()
    {
        string userRoot = SteamRegistryPath(RegistryHive.CurrentUser, "SteamPath");
        var result = FindVerifiedGame(userRoot);
        if (result.Catalog != null) return result;
        string machineRoot = SteamRegistryPath(RegistryHive.LocalMachine, "InstallPath");
        if (String.Equals(userRoot, machineRoot, StringComparison.OrdinalIgnoreCase)) return result;
        var machineResult = FindVerifiedGame(machineRoot);
        machineResult.UnsupportedBuildFound |= result.UnsupportedBuildFound;
        return machineResult;
    }

    private static string SteamRegistryPath(RegistryHive hive, string value)
    {
        try
        {
            using (var root = RegistryKey.OpenBaseKey(hive, RegistryView.Registry32))
            using (var steam = root.OpenSubKey(@"Software\Valve\Steam"))
                return steam == null ? null : steam.GetValue(value) as string;
        }
        catch (SecurityException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
        catch (IOException) { return null; }
    }

    private static bool IsAbsoluteDirectory(string path)
    {
        // C:Library and \Library both depend on the caller's working drive or directory.
        return Directory.Exists(path) && (Path.GetPathRoot(path) ?? "").Length > 2;
    }

    internal static DiscoveryResult FindVerifiedGame(string steamRoot)
    {
        var result = new DiscoveryResult();
        if (!IsAbsoluteDirectory(steamRoot)) return result;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string library in Libraries(steamRoot))
        {
            try
            {
                if (!IsAbsoluteDirectory(library)) continue;
                string apps = Path.GetFullPath(Path.Combine(library, "steamapps"));
                if (!seen.Add(apps)) continue;
                var manifest = ReadSection(Path.Combine(apps, "appmanifest_4019220.acf"), "AppState");
                if (Text(manifest, "appid") != "4019220") continue;
                string install = Text(manifest, "installdir");
                if (String.IsNullOrWhiteSpace(install) || Path.IsPathRooted(install) ||
                    install.Split('\\', '/').Any(p => String.IsNullOrWhiteSpace(p) || p.EndsWith(".") ||
                        p.EndsWith(" ") || p.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0))
                    continue;
                result.Catalog = VerifyGameFolder(Path.Combine(apps, "common", install));
                return result;
            }
            // Steam can still list a disconnected drive or an old copy after a move.
            catch (InvalidDataException) { result.UnsupportedBuildFound = true; }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (SecurityException) { }
            catch (ArgumentException) { }
            catch (NotSupportedException) { }
        }
        return result;
    }

    public static WindowsCatalog VerifyGameFolder(string folder)
    {
        string game = WindowsPath.ResolveGameDirectory(folder);
        if (!File.Exists(Path.Combine(game, "Dressmaker.exe")))
            throw new FileNotFoundException("Select the folder containing Dressmaker.exe.");
        return WindowsCatalog.Load(game);
    }

    private static IEnumerable<string> Libraries(string steam)
    {
        yield return steam;
        var libraries = ReadSection(Path.Combine(steam, "steamapps", "libraryfolders.vdf"), "libraryfolders");
        if (libraries == null) yield break;
        foreach (var entry in libraries)
        {
            int index;
            if (!Int32.TryParse(entry.Key, NumberStyles.None, CultureInfo.InvariantCulture, out index)) continue;
            // Older Steam files store each library path directly under its number.
            yield return entry.Value as string ?? Text(entry.Value as Dictionary<string, object>, "path");
        }
    }

    private static string Text(Dictionary<string, object> section, string key)
    {
        object value;
        return section != null && section.TryGetValue(key, out value) ? value as string : null;
    }

    // Only a library entry's own "path" or AppState's "installdir" identifies a game location.
    private static readonly Regex VdfToken = new Regex(
        @"\s+|//[^\r\n]*|""(?<text>(?:\\.|[^""\\\r\n])*)""|[{}]|(?<invalid>\S)");

    private static Dictionary<string, object> ReadSection(string path, string name)
    {
        string content;
        try { content = File.ReadAllText(path); }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
        catch (SecurityException) { return null; }

        var root = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        var objects = new Stack<Dictionary<string, object>>();
        objects.Push(root);
        string key = null;
        foreach (Match token in VdfToken.Matches(content))
        {
            if (token.Groups["invalid"].Success) return null;
            if (token.Groups["text"].Success)
            {
                string value = Regex.Replace(token.Groups["text"].Value, @"\\([""\\])", "$1");
                if (key == null) key = value;
                else
                {
                    if (objects.Peek().ContainsKey(key)) return null;
                    objects.Peek().Add(key, value);
                    key = null;
                }
            }
            else if (token.Value == "{")
            {
                if (key == null || objects.Peek().ContainsKey(key)) return null;
                var child = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
                objects.Peek()[key] = child;
                objects.Push(child);
                key = null;
            }
            else if (token.Value == "}")
            {
                if (objects.Count == 1 || key != null) return null;
                objects.Pop();
            }
        }
        object section;
        return objects.Count == 1 && key == null && root.TryGetValue(name, out section)
            ? section as Dictionary<string, object> : null;
    }

    public static string ConfirmedAccount(string saveRoot)
    {
        try
        {
            object active = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam\ActiveProcess",
                                              "ActiveUser", null);
            return active is int ? ConfirmedAccount(saveRoot, unchecked((uint)(int)active)) : null;
        }
        catch (SecurityException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
        catch (IOException) { return null; }
    }

    internal static string ConfirmedAccount(string saveRoot, uint activeUser)
    {
        // Offer an in-game slot only when Steam and the save folder identify the same player.
        if (activeUser == 0 || !IsAbsoluteDirectory(saveRoot)) return null;
        var metadata = ReadSection(Path.Combine(saveRoot, "steam_autocloud.vdf"), "steam_autocloud.vdf");
        uint fileId;
        if (!UInt32.TryParse(Text(metadata, "accountid"), NumberStyles.None, CultureInfo.InvariantCulture,
                             out fileId) || fileId != activeUser) return null;
        return (76561197960265728UL + activeUser).ToString(CultureInfo.InvariantCulture);
    }
}

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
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

    public static string FindGame()
    {
        string steam = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string;
        if (String.IsNullOrEmpty(steam) || !Directory.Exists(steam)) return null;
        var libraries = new List<string> { steam };
        string list = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
        if (File.Exists(list))
        {
            foreach (Match m in Regex.Matches(File.ReadAllText(list), @"""path""\s*""([^""]+)""",
                                              RegexOptions.IgnoreCase))
                libraries.Add(m.Groups[1].Value.Replace(@"\\", @"\"));
        }
        foreach (string library in libraries.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            string game = Path.Combine(library, "steamapps", "common", "Dressmaker");
            if (File.Exists(Path.Combine(game, "Dressmaker.exe"))) return Path.GetFullPath(game);
        }
        return null;
    }

    // Use two independent indications before offering a slot on this account.
    // A player can always export when identity cannot be established.
    public static string ConfirmedAccount(string saveRoot)
    {
        object active = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam\ActiveProcess",
                                          "ActiveUser", null);
        if (!(active is int)) return null;
        uint id = unchecked((uint)(int)active);
        if (id == 0) return null;
        string metadata = Path.Combine(saveRoot, "steam_autocloud.vdf");
        if (!File.Exists(metadata)) return null;
        var match = Regex.Match(File.ReadAllText(metadata), @"""accountid""\s*""(\d+)""");
        uint fileId;
        if (!match.Success || !UInt32.TryParse(match.Groups[1].Value, out fileId) || fileId != id) return null;
        return (76561197960265728UL + id).ToString(CultureInfo.InvariantCulture);
    }
}

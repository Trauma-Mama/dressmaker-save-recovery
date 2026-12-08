using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security;

/// <summary>Checks the three Windows save slots, including their backups and staging directories.</summary>
public static class WindowsSaveSlots
{
    public enum SlotState { Empty, Occupied, Reserved, Unknown }

    public sealed class Slot
    {
        public int Index { get; internal set; }
        public string LegacyFileName { get; internal set; }
        public SlotState State { get; internal set; }
        public string[] Evidence { get; internal set; }
        public bool Eligible { get { return State == SlotState.Empty; } }
    }

    /// <summary>
    /// Inspect an existing Dressmaker data root, using a confirmed SteamID64 or
    /// "player" for a known offline game session. A missing identity never yields
    /// an eligible slot. Results describe this snapshot only.
    /// </summary>
    public static Slot[] Inspect(string saveRoot, string accountKey)
    {
        return Inspect(saveRoot, accountKey, null, null);
    }

    // RecoveryFiles holds these newly published files against deletion and writing
    // while the final checks run. All other slot markers follow the public API.
    internal static Slot[] Inspect(string saveRoot, string accountKey, string ownedSidecar, string ownedPrimary)
    {
        var slots = new Slot[3];
        for (int i = 0; i < slots.Length; i++)
            slots[i] = new Slot { Index = i, LegacyFileName = i == 0 ? "player.json" : "player" + i + ".json" };
        if (!ValidAccount(accountKey))
        {
            foreach (Slot slot in slots) Unknown(slot, "Confirm the active SteamID64 or the offline player profile.");
            return slots;
        }
        try
        {
            if (String.IsNullOrEmpty(saveRoot) || saveRoot.Length < 3 || saveRoot[1] != ':' ||
                (saveRoot[2] != '\\' && saveRoot[2] != '/'))
                throw new IOException("Expected an absolute Windows drive path to the save folder.");
            var root = new DirectoryInfo(Path.GetFullPath(saveRoot));
            var chain = new Stack<DirectoryInfo>();
            for (DirectoryInfo parent = root; parent != null; parent = parent.Parent) chain.Push(parent);
            foreach (DirectoryInfo ancestor in chain) RequireDirectory(ancestor.FullName);
            string[] entries = Directory.GetFileSystemEntries(root.FullName);
            foreach (Slot slot in slots)
            {
                try { InspectSlot(slot, entries, accountKey, ownedSidecar, ownedPrimary); }
                catch (Exception e)
                {
                    if (!ReadError(e)) throw;
                    Unknown(slot, e.Message);
                }
            }
        }
        catch (Exception e)
        {
            if (!ReadError(e)) throw;
            foreach (Slot slot in slots) Unknown(slot, e.Message);
        }
        return slots;
    }

    private static bool ValidAccount(string account)
    {
        if (account == "player") return true;
        ulong id;
        const ulong publicIndividual = 76561197960265728UL;
        return account != null && UInt64.TryParse(account, NumberStyles.None, CultureInfo.InvariantCulture, out id)
            && id > publicIndividual && id <= publicIndividual + UInt32.MaxValue
            && id.ToString(CultureInfo.InvariantCulture) == account;
    }

    private static bool ReadError(Exception error)
    {
        return error is IOException || error is UnauthorizedAccessException || error is SecurityException
            || error is ArgumentException || error is NotSupportedException;
    }

    private static void Unknown(Slot slot, string reason)
    {
        slot.State = SlotState.Unknown;
        slot.Evidence = new[] { reason };
    }

    private static FileAttributes CheckPath(string path)
    {
        // Exists() suppresses access errors. An access error must never look like an empty slot.
        FileAttributes attrs = File.GetAttributes(path);
        if ((attrs & FileAttributes.ReparsePoint) != 0)
            throw new IOException("Refusing a symlink or junction: " + path);
        return attrs;
    }

    private static void RequireDirectory(string path)
    {
        if ((CheckPath(path) & FileAttributes.Directory) == 0)
            throw new IOException("Expected a directory at " + path);
    }

    private static string Find(string[] entries, string name)
    {
        string found = null;
        foreach (string entry in entries)
        {
            if (!String.Equals(Path.GetFileName(entry), name, StringComparison.OrdinalIgnoreCase)) continue;
            if (found != null) throw new IOException("Ambiguous case variants of " + name);
            found = entry;
        }
        return found;
    }

    private static string[] DirectoryEntries(string[] parent, string name)
    {
        string path = Find(parent, name);
        if (path == null) return new string[0];
        RequireDirectory(path);
        return Directory.GetFileSystemEntries(path);
    }

    private static void InspectSlotDirectory(string[] parent, string slotName, List<string> evidence)
    {
        string path = Find(parent, slotName);
        if (path == null) return;
        RequireDirectory(path);
        string[] entries = Directory.GetFileSystemEntries(path);
        foreach (string entry in entries) CheckPath(entry);
        if (entries.Length > 0) evidence.Add("Nonempty slot directory: " + path);
    }

    private static void InspectSlot(Slot slot, string[] root, string account, string ownedSidecar, string ownedPrimary)
    {
        string folder = "slot" + slot.Index;
        var occupied = new List<string>();
        var remnants = new List<string>();
        string[] saves = DirectoryEntries(root, "saves");
        InspectSlotDirectory(DirectoryEntries(saves, account), folder, occupied);
        // On first profile resolution the game adopts saves/slotN if the account
        // destination is empty. Either nonempty folder rules out a free slot.
        InspectSlotDirectory(saves, folder, occupied);

        string primary = Find(root, slot.LegacyFileName);
        if (primary != null)
        {
            if ((CheckPath(primary) & FileAttributes.Directory) != 0)
                throw new IOException("Expected a legacy save file at " + primary);
            if (!String.Equals(primary, ownedPrimary, StringComparison.OrdinalIgnoreCase))
                occupied.Add("Legacy save: " + primary);
        }
        // .lastgood, .cache, .corrupt, .v1, .v1.lastgood, timestamped .v1
        // histories and other same-slot sidecars can survive without a primary.
        foreach (string entry in root)
        {
            if (!Path.GetFileName(entry).StartsWith(slot.LegacyFileName + ".", StringComparison.OrdinalIgnoreCase))
                continue;
            CheckPath(entry);
            if (String.Equals(entry, ownedSidecar, StringComparison.OrdinalIgnoreCase) &&
                String.Equals(Path.GetFileName(entry), slot.LegacyFileName + ".moddata.json",
                              StringComparison.OrdinalIgnoreCase)) continue;
            remnants.Add("Legacy sidecar: " + entry);
        }
        string[] stages = DirectoryEntries(DirectoryEntries(root, "saves-staging"), account);
        InspectSlotDirectory(stages, folder, remnants);
        string[] backups = DirectoryEntries(DirectoryEntries(root, "saves-backup"), account);
        foreach (string entry in backups)
        {
            if (!Path.GetFileName(entry).StartsWith(folder + "-", StringComparison.OrdinalIgnoreCase)) continue;
            RequireDirectory(entry);
            remnants.Add("Archived slot directory: " + entry);
        }

        slot.State = occupied.Count > 0 ? SlotState.Occupied :
                     remnants.Count > 0 ? SlotState.Reserved : SlotState.Empty;
        occupied.AddRange(remnants);
        slot.Evidence = occupied.ToArray();
    }
}

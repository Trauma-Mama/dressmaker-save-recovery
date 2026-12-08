using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32.SafeHandles;

/// <summary>Writes recovery folders and places reviewed copies in empty Windows save slots.</summary>
public static class RecoveryFiles
{
    private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);
    private const string ModSuffix = ".moddata.json";
    private static readonly string[] ModSuffixes = { ModSuffix, ModSuffix + ".bak" };
    private const string StoryLoaderHash = "4b520a64c65055bd0587c4c324e053c2f30514cb7c9efe00f56c37d69d467f14";

    internal static string PackPathForSave(string source)
    {
        // Yuuma's loader rotates the save and its plugin data separately.
        return source.EndsWith(".json.bak", StringComparison.Ordinal) ?
            source.Substring(0, source.Length - 4) + ModSuffix + ".bak" : source + ModSuffix;
    }

    public sealed class ExportResult
    {
        public string DirectoryPath { get; internal set; }
        public string SourceSha256 { get; internal set; }
        public string RecoveredSha256 { get; internal set; }
        public bool HasSidecar { get; internal set; }
        public string SidecarNote { get; internal set; }
        public bool HasStoryReferences { get { return storyFolders.Count != 0; } }
        internal readonly List<string> storyFolders = new List<string>();
        public string[] MissingThumbnails { get { return missing.ToArray(); } }
        internal string game, liveRoot;
        internal readonly List<string> missing = new List<string>();
        internal readonly List<string> photos = new List<string>();
        internal readonly Dictionary<string, string> hashes = new Dictionary<string, string>(StringComparer.Ordinal);
        internal readonly Dictionary<string, DateTime> timestamps = new Dictionary<string, DateTime>(StringComparer.Ordinal);
        internal ExportResult() { }
    }

    /// <summary>Create a new export directory. The destination's parent must already exist.</summary>
    public static ExportResult Export(string sourcePath, string expectedSourceSha256, string repairedText,
                                      IEnumerable<string> thumbnailGuids, string changeReport, string destination,
                                      string gameDirectory, string liveSaveRoot)
    {
        return Export(sourcePath, expectedSourceSha256, repairedText, thumbnailGuids, changeReport, destination,
                      gameDirectory, liveSaveRoot, null);
    }

    internal static ExportResult Export(string sourcePath, string expectedSourceSha256, string repairedText,
                                        IEnumerable<string> thumbnailGuids, string changeReport, string destination,
                                        string gameDirectory, string liveSaveRoot, Action<string> beforePublish,
                                        Action<Stream, Stream> verifyPackFiles = null,
                                        IDictionary<string, string> storyManifests = null)
    {
        if (repairedText == null || thumbnailGuids == null || changeReport == null)
            throw new ArgumentNullException("A candidate, thumbnail selection and change report are required.");
        string source = WindowsPath.FullPath(sourcePath), target = WindowsPath.FullPath(destination);
        var result = new ExportResult();
        using (var locks = new Handles())
        {
            result.game = PinDirectory(WindowsPath.FullPath(gameDirectory), locks);
            WindowsCatalog.Load(result.game);
            // An offline export also works before Dressmaker has created its data root.
            result.liveRoot = ResolveDirectoryPath(WindowsPath.FullPath(liveSaveRoot), locks);
            string parent = PinDirectory(WindowsPath.Parent(target), locks);
            target = Path.Combine(parent, Path.GetFileName(target));
            RejectExportLocation(target, result.game, result.liveRoot);
            RequireMissing(target);
            string sourceParent = PinDirectory(WindowsPath.Parent(source), locks);
            source = Path.Combine(sourceParent, Path.GetFileName(source));
            FileStream original = ReadLocked(source, locks, false);
            result.SourceSha256 = Digest(original);
            if (!String.Equals(result.SourceSha256, expectedSourceSha256, StringComparison.OrdinalIgnoreCase))
                throw new IOException("The source differs from the save that was reviewed. Scan it again.");
            bool bom;
            string text = ReadUtf8(original, out bom);
            if (String.IsNullOrWhiteSpace(changeReport))
            {
                if (!String.Equals(text, repairedText.TrimStart('\uFEFF'), StringComparison.Ordinal))
                    throw new ArgumentException("Include the approved changes in the export report.", "changeReport");
                changeReport = "No changes were selected.";
            }
            var ids = new HashSet<string>(LegacyFabricRecovery.ThumbnailGuids(text), StringComparer.Ordinal);
            if (!ids.SetEquals(thumbnailGuids) || !ids.SetEquals(LegacyFabricRecovery.ThumbnailGuids(repairedText)))
                throw new IOException("Thumbnail references differ from the reviewed save.");

            string sidecar = PackPathForSave(source);
            FileStream mod = OpenPackFile(sidecar);
            if (mod != null) locks.items.Push(mod);
            string fallbackPath = sidecar + ".bak";
            FileStream fallback = OpenPackFile(fallbackPath);
            if (fallback != null) locks.items.Push(fallback);
            if (verifyPackFiles != null) verifyPackFiles(mod, fallback);

            using (var stage = new Stage(parent))
            {
                stage.MakeDirectory("original");
                stage.MakeDirectory("recovered");
                DateTime timestamp = LastWriteUtc(original);
                result.hashes["original/player.json"] = stage.Copy("original/player.json", original, timestamp);
                result.timestamps["original/player.json"] = timestamp;
                result.RecoveredSha256 = stage.Write("recovered/player.json", Encode(repairedText, bom), timestamp);
                result.hashes["recovered/player.json"] = result.RecoveredSha256;
                result.timestamps["recovered/player.json"] = timestamp;
                var absent = new List<string>();
                result.HasSidecar = mod != null;
                if (mod == null) absent.Add(sidecar);
                else CopyPair(stage, result, "player.json.moddata.json", mod, LastWriteUtc(mod));
                result.SidecarNote = SidecarDescription(source, sidecar, result.HasSidecar);
                if (fallback == null) absent.Add(fallbackPath);
                else
                {
                    CopyPair(stage, result, "player.json.moddata.json.bak", fallback, LastWriteUtc(fallback));
                    result.SidecarNote += Environment.NewLine + "Mod loader fallback: copied " +
                        Path.GetFileName(fallbackPath) + " as player.json.moddata.json.bak.";
                    if (mod == null)
                        result.SidecarNote += " The loader uses this fallback only when a primary plugin file exists.";
                }

                string thumbRoot = Path.Combine(sourceParent, "thumbnails");
                bool photosPresent = ids.Count > 0 && Exists(thumbRoot);
                if (photosPresent) PinDirectory(thumbRoot, locks);
                else if (ids.Count > 0) absent.Add(thumbRoot);
                var ordered = new List<string>(ids);
                ordered.Sort(StringComparer.Ordinal);
                foreach (string id in ordered)
                {
                    string path = Path.Combine(thumbRoot, id + ".png");
                    FileStream file = photosPresent ? ReadLocked(path, locks, true) : null;
                    if (file == null)
                    {
                        result.missing.Add(id);
                        absent.Add(path);
                        continue;
                    }
                    if (result.photos.Count == 0)
                    {
                        stage.MakeDirectory("original/thumbnails");
                        stage.MakeDirectory("recovered/thumbnails");
                    }
                    result.photos.Add(id);
                    CopyPair(stage, result, "thumbnails/" + id + ".png", file, LastWriteUtc(file));
                }
                string storyNote = ExportStoryReferences(stage, result, storyManifests);
                string report = "Dressmaker save recovery" + Environment.NewLine +
                    "Original file: " + Path.GetFileName(source) + Environment.NewLine +
                    "Original SHA-256: " + result.SourceSha256 + Environment.NewLine +
                    "Recovered SHA-256: " + result.RecoveredSha256 + Environment.NewLine +
                    result.SidecarNote + Environment.NewLine +
                    "Thumbnails copied: " + result.photos.Count + Environment.NewLine +
                    "Missing thumbnail IDs: " + (result.missing.Count == 0 ? "none" : String.Join(", ", result.missing)) +
                    Environment.NewLine + storyNote + Environment.NewLine + changeReport + Environment.NewLine;
                result.hashes["report.txt"] = stage.Write("report.txt", Utf8.GetBytes(report), null);
                stage.Publish(target, result.hashes, absent, beforePublish);
                result.DirectoryPath = target;
                return result;
            }
        }
    }

    private static string ExportStoryReferences(Stage stage, ExportResult result, IDictionary<string, string> manifests)
    {
        if (manifests == null || manifests.Count == 0) return "";
        if (manifests.Count > 256) throw new InvalidDataException("Too many story reference files in one export.");
        stage.MakeDirectory("story-cache");
        var note = new StringBuilder().AppendLine().AppendLine("Optional story references")
            .AppendLine("The files below are included in this export. Installing them is a separate step.")
            .AppendLine("Installation makes them available to every slot using this game folder.")
            .AppendLine("To remove a reference later, close Dressmaker. Inside BepInEx/config/DressmakerMods/story-cache, remove mod.json from its listed folder, then delete that folder if empty.")
            .AppendLine("Keep the reference installed while a save still needs it, or restore the original story pack.");
        var ordered = new List<string>(manifests.Keys);
        ordered.Sort(StringComparer.Ordinal);
        foreach (string name in ordered)
        {
            if (name == null || !System.Text.RegularExpressions.Regex.IsMatch(name, @"\A~dressmaker-recovery-[0-9a-f]{64}\z"))
                throw new InvalidDataException("Invalid story reference directory name.");
            string content = manifests[name];
            if (String.IsNullOrWhiteSpace(content) || Utf8.GetByteCount(content) > 65536)
                throw new InvalidDataException("Empty or oversized story reference file.");
            string directory = "story-cache/" + name;
            string relative = directory + "/mod.json";
            stage.MakeDirectory(directory);
            result.hashes[relative] = stage.Write(relative, Utf8.GetBytes(content), null);
            result.storyFolders.Add(name);
            note.AppendLine("  " + name);
        }
        return note.ToString();
    }

    private static string SidecarDescription(string source, string companion, bool present)
    {
        string name = Path.GetFileName(companion);
        if (present) return "Mod sidecar: copied " + name + " as player.json.moddata.json.";
        string note = "Mod sidecar: no matching " + name + " was present.";
        var match = System.Text.RegularExpressions.Regex.Match(Path.GetFileName(source),
            @"^(player(?:[1-9][0-9]*)?\.json)\.(?:bak|lastgood|v1(?:\.[0-9]{8}-[0-9]{6})?(?:\.lastgood)?)$",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        if (match.Success)
        {
            string other = match.Groups[1].Value + ".moddata.json";
            if (Exists(Path.Combine(WindowsPath.Parent(source), other)))
                note += " The neighboring " + other + " may belong to a newer save. To preserve this save's pack state, " +
                        "select its original mod-loader backup with the matching sidecar.";
        }
        return note;
    }

    private static void CopyPair(Stage stage, ExportResult result, string name, FileStream file, DateTime stamp)
    {
        foreach (string prefix in new[] { "original/", "recovered/" })
        {
            result.hashes[prefix + name] = stage.Copy(prefix + name, file, stamp);
            result.timestamps[prefix + name] = stamp;
        }
    }

    // Both install actions use the files that were hashed during this export.
    private static Dictionary<string, FileStream> ReadExport(ExportResult export, Handles locks)
    {
        string root = PinDirectory(export.DirectoryPath, locks);
        var files = new Dictionary<string, FileStream>(StringComparer.Ordinal);
        foreach (var record in export.hashes)
        {
            string path = Path.Combine(root, record.Key.Replace('/', Path.DirectorySeparatorChar));
            PinDirectory(WindowsPath.Parent(path), locks);
            FileStream file = ReadLocked(path, locks, false);
            if (Digest(file) != record.Value) throw new IOException("Export file changed: " + record.Key);
            DateTime stamp;
            if (export.timestamps.TryGetValue(record.Key, out stamp) && LastWriteUtc(file) != stamp)
                throw new IOException("Export file timestamp changed: " + record.Key);
            files.Add(record.Key, file);
        }
        return files;
    }

    /// <summary>Install the selected story references in the game's loader cache.</summary>
    public static void InstallStoryReferences(ExportResult export)
    {
        InstallStoryReferences(export, null);
    }

    internal static void InstallStoryReferences(ExportResult export, Action<string> afterPlacement)
    {
        if (export == null) throw new ArgumentNullException("export");
        if (!export.HasStoryReferences) throw new InvalidOperationException("This export contains no story references.");
        RequireGameClosed();
        using (var locks = new Handles())
        {
            string game = PinDirectory(export.game, locks);
            string data = PinDirectory(Path.Combine(game, "Dressmaker_Data"), locks);
            PinDirectory(Path.Combine(data, "Managed"), locks);
            foreach (string name in new[] { "globalgamemanagers.assets", "resources.assets", "Managed/Assembly-CSharp.dll",
                                            "Managed/Framework.dll", "Managed/netstandard.dll", "Managed/UnityEngine.CoreModule.dll" })
                ReadLocked(Path.Combine(data, name), locks, false);
            WindowsCatalog.Load(game);
            string bepin = Path.Combine(game, "BepInEx");
            string plugins = Path.Combine(bepin, "plugins");
            const string requiredLoader = "Installing story references requires Yuuma's Windows mod loader 0.8.0 in this game folder.";
            if (!Exists(plugins)) throw new IOException(requiredLoader);
            PinDirectory(plugins, locks);
            FileStream loader = ReadLocked(Path.Combine(plugins, "DressmakerMods.dll"), locks, true);
            if (loader == null || Digest(loader) != StoryLoaderHash)
                throw new IOException(requiredLoader);
            var files = ReadExport(export, locks);
            using (var stage = new Stage(bepin))
            {
                var directories = new List<KeyValuePair<string, SafeFileHandle>>();
                var installed = new List<SafeFileHandle>();
                bool complete = false;
                try
                {
                    string cache = bepin;
                    foreach (string segment in new[] { "config", "DressmakerMods", "story-cache" })
                    {
                        cache = Path.Combine(cache, segment);
                        OpenCacheDirectory(cache, stage, locks, directories);
                    }
                    foreach (string name in export.storyFolders)
                    {
                        RequireGameClosed();
                        string folder = Path.Combine(cache, name);
                        string destination = Path.Combine(folder, "mod.json");
                        string relative = "story-cache/" + name + "/mod.json";
                        bool created = OpenCacheDirectory(folder, stage, locks, directories);
                        if (!created)
                        {
                            // An existing empty or edited folder may belong to someone else.
                            var prior = ReadLocked(destination, locks, true);
                            if (prior == null || Digest(prior) != export.hashes[relative])
                                throw new IOException("A different story reference folder already exists: " + folder);
                            continue;
                        }
                        string pending = Guid.NewGuid().ToString("N");
                        if (stage.Copy(pending, files[relative], null) != export.hashes[relative])
                            throw new IOException("Could not verify the staged story reference: " + name);
                        var handle = stage.OpenPending(pending);
                        stage.Move(handle, destination);
                        installed.Add(handle);
                        if (afterPlacement != null) afterPlacement(destination);
                    }
                    RequireGameClosed();
                    complete = true;
                }
                finally
                {
                    var failures = new List<Exception>();
                    if (!complete)
                    {
                        foreach (var handle in installed)
                        {
                            try { MarkDelete(handle); }
                            catch (IOException e) { failures.Add(e); }
                        }
                    }
                    stage.ClosePending();
                    // Remove empty directories inside-out. Leave anything another writer added.
                    for (int i = directories.Count - 1; i >= 0; i--)
                    {
                        var dir = directories[i];
                        try
                        {
                            if (!complete) RemoveEmptyDirectory(dir.Value);
                        }
                        catch (IOException e) { failures.Add(e); }
                        finally { dir.Value.Dispose(); }
                    }
                    if (failures.Count != 0) throw new AggregateException("A story reference could not be rolled back.", failures);
                }
            }
        }
    }

    private static bool OpenCacheDirectory(string path, Stage stage, Handles locks,
                                           List<KeyValuePair<string, SafeFileHandle>> owned)
    {
        SafeFileHandle directory = Exists(path) ? null : stage.PlaceEmptyDirectory(path);
        if (directory != null) owned.Add(new KeyValuePair<string, SafeFileHandle>(path, directory));
        PinDirectory(path, locks, directory);
        return directory != null;
    }

    /// <summary>Place the verified export into a confirmed empty slot. Returns the new legacy file path.</summary>
    public static string InstallTrial(ExportResult export, string liveSaveRoot, string verifiedAccountKey, int slotIndex)
    {
        return InstallTrial(export, liveSaveRoot, verifiedAccountKey, slotIndex, null);
    }

    internal static string InstallTrial(ExportResult export, string liveSaveRoot, string account, int slotIndex,
                                        Action beforeCommit)
    {
        if (export == null) throw new ArgumentNullException("export");
        if (slotIndex < 0 || slotIndex > 2) throw new ArgumentOutOfRangeException("slotIndex");
        RequireGameClosed();
        using (var locks = new Handles())
        {
            string root = PinDirectory(WindowsPath.FullPath(liveSaveRoot), locks);
            if (!String.Equals(root, export.liveRoot, StringComparison.OrdinalIgnoreCase))
                throw new IOException("The requested save root differs from the reviewed export.");
            PinDirectory(export.game, locks);
            WindowsCatalog.Load(export.game);
            var files = ReadExport(export, locks);
            string primary = Path.Combine(root, CheckSlot(root, account, slotIndex, null));
            using (var stage = new Stage(root))
            {
                // Write the save last so the game sees its thumbnails and pack data on first load.
                var pending = new List<KeyValuePair<string, SafeFileHandle>>();
                var published = new List<SafeFileHandle>();
                SafeFileHandle newThumbDir = null;
                bool committed = false;
                var ownedSidecars = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                try
                {
                    string thumbs = Path.Combine(root, "thumbnails");
                    if (export.photos.Count > 0)
                    {
                        if (!Exists(thumbs)) newThumbDir = stage.PlaceEmptyDirectory(thumbs);
                        PinDirectory(thumbs, locks, newThumbDir);
                    }
                    foreach (string id in export.photos)
                    {
                        string rel = "recovered/thumbnails/" + id + ".png";
                        string path = Path.Combine(thumbs, id + ".png");
                        FileStream existing = ReadLocked(path, locks, true);
                        if (existing != null)
                        {
                            if (Digest(existing) != export.hashes[rel])
                                throw new IOException("A different thumbnail already uses this ID: " + id);
                        }
                        else pending.Add(StageForMove(stage, files[rel], path, export.timestamps[rel]));
                    }
                    foreach (string suffix in ModSuffixes)
                    {
                        string rel = "recovered/player.json" + suffix;
                        FileStream file;
                        if (files.TryGetValue(rel, out file))
                        {
                            string path = primary + suffix;
                            pending.Add(StageForMove(stage, file, path, export.timestamps[rel]));
                            ownedSidecars.Add(path);
                        }
                    }
                    var main = StageForMove(stage, files["recovered/player.json"], primary,
                                            export.timestamps["recovered/player.json"]);
                    RequireGameClosed();
                    CheckSlot(root, account, slotIndex, null);
                    foreach (var file in pending)
                    {
                        stage.Move(file.Value, file.Key);
                        published.Add(file.Value);
                    }
                    if (beforeCommit != null) beforeCommit();
                    RequireGameClosed();
                    CheckSlot(root, account, slotIndex, ownedSidecars);
                    stage.Move(main.Value, primary);
                    published.Add(main.Value);
                    RequireGameClosed();
                    CheckSlot(root, account, slotIndex, ownedSidecars, primary);
                    committed = true;
                    return primary;
                }
                finally
                {
                    try
                    {
                        if (!committed)
                        {
                            var failures = new List<Exception>();
                            for (int i = published.Count - 1; i >= 0; i--)
                            {
                                try { MarkDelete(published[i]); }
                                catch (IOException e) { failures.Add(e); }
                            }
                            if (failures.Count > 0) throw new AggregateException("A trial auxiliary could not be rolled back.", failures);
                        }
                    }
                    finally
                    {
                        stage.ClosePending();
                        if (newThumbDir != null)
                        {
                            // A concurrent writer may have added another file. Never remove its directory.
                            try
                            {
                                if (!committed) RemoveEmptyDirectory(newThumbDir);
                            }
                            finally { newThumbDir.Dispose(); }
                        }
                    }
                }
            }
        }
    }

    private static KeyValuePair<string, SafeFileHandle> StageForMove(Stage stage, FileStream file, string target,
                                                                     DateTime stamp)
    {
        string name = Guid.NewGuid().ToString("N");
        stage.Copy(name, file, stamp);
        return new KeyValuePair<string, SafeFileHandle>(target, stage.OpenPending(name));
    }

    private static string CheckSlot(string root, string account, int index, HashSet<string> ownedSidecars, string ownedPrimary = null)
    {
        var slot = WindowsSaveSlots.Inspect(root, account, ownedSidecars, ownedPrimary)[index];
        if (!slot.Eligible)
            throw new IOException("Slot " + (index + 1) + " is " + slot.State + ". " + String.Join("; ", slot.Evidence));
        return slot.LegacyFileName;
    }

    private static void RequireGameClosed()
    {
        Process[] games = Process.GetProcessesByName("Dressmaker");
        try
        {
            if (games.Length != 0) throw new IOException("Close Dressmaker before placing a trial save.");
        }
        finally { foreach (Process game in games) game.Dispose(); }
    }

    private static byte[] Encode(string value, bool bom)
    {
        if (value.Length > 0 && value[0] == '\uFEFF') value = value.Substring(1);
        byte[] bytes = Utf8.GetBytes(value);
        if (!bom) return bytes;
        byte[] withBom = new byte[3 + bytes.Length];
        withBom[0] = 0xef; withBom[1] = 0xbb; withBom[2] = 0xbf;
        Buffer.BlockCopy(bytes, 0, withBom, 3, bytes.Length);
        return withBom;
    }

    private static string ReadUtf8(FileStream file, out bool bom)
    {
        file.Position = 0;
        bom = file.ReadByte() == 0xef && file.ReadByte() == 0xbb && file.ReadByte() == 0xbf;
        file.Position = bom ? 3 : 0;
        using (var reader = new StreamReader(file, Utf8, false, 4096, true)) return reader.ReadToEnd();
    }

    internal static string Digest(Stream stream)
    {
        stream.Position = 0;
        using (var sha = SHA256.Create())
            return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
    }

    private static void RejectExportLocation(string target, string game, string saveRoot)
    {
        foreach (string blocked in new[] { game, saveRoot })
            if (String.Equals(target, blocked, StringComparison.OrdinalIgnoreCase) ||
                target.StartsWith(blocked.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase))
                throw new IOException("Export outside the live save and game directories.");
        if (System.Text.RegularExpressions.Regex.IsMatch(target,
            @"\\(?:AppData\\LocalLow\\Cozy Lives\\Dressmaker|userdata\\[0-9]+\\4019220)(?:\\|$)",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase))
            throw new IOException("Export outside the live save and Steam Cloud directories.");
    }

    private static bool Exists(string path)
    {
        if (GetFileAttributesW(WindowsPath.Native(path)) != UInt32.MaxValue) return true;
        int error = Marshal.GetLastWin32Error();
        if (error == 2 || error == 3) return false;
        throw WindowsError(path, error);
    }

    private static void RequireMissing(string path)
    {
        if (Exists(path)) throw new IOException("The path already exists or changed during recovery: " + path);
    }

    private sealed class Handles : IDisposable
    {
        internal readonly Stack<IDisposable> items = new Stack<IDisposable>();
        internal readonly Dictionary<string, string> directories =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public void Dispose() { while (items.Count > 0) items.Pop().Dispose(); }
    }

    private static string PinDirectory(string path, Handles locks, SafeFileHandle existing = null)
    {
        string resolved;
        if (locks.directories.TryGetValue(path, out resolved)) return resolved;
        string parent = WindowsPath.Parent(path);
        if (parent != null) PinDirectory(parent, locks);
        SafeFileHandle handle = existing ?? OpenDirectory(path, false);
        if (existing == null) locks.items.Push(handle);
        resolved = WindowsPath.FinalPath(handle);
        locks.directories[path] = resolved;
        return resolved;
    }

    private static string ResolveDirectoryPath(string path, Handles locks)
    {
        if (Exists(path)) return PinDirectory(path, locks);
        string parent = WindowsPath.Parent(path);
        if (parent == null) throw new DirectoryNotFoundException(path);
        return Path.Combine(ResolveDirectoryPath(parent, locks), Path.GetFileName(path));
    }

    private static FileStream ReadLocked(string path, Handles locks, bool optional)
    {
        FileStream stream = OpenReadStream(path, optional);
        if (stream != null) locks.items.Push(stream);
        return stream;
    }

    internal static FileStream OpenPackFile(string path)
    {
        try { return OpenReadStream(path, true); }
        catch (IOException e)
        {
            throw new IOException("Could not read the mod loader’s pack information. Check file access and choose the save again. " + e.Message);
        }
    }

    internal static byte[] ReadSaveBytes(string path)
    {
        using (var stream = OpenReadStream(path, false))
        using (var reader = new BinaryReader(stream))
        {
            if (stream.Length > Int32.MaxValue) throw new InvalidDataException("The save is too large to review.");
            return reader.ReadBytes((int)stream.Length);
        }
    }

    private static FileStream OpenReadStream(string path, bool optional)
    {
        SafeFileHandle handle = OpenHandle(path, ReadAccess, 1, false, optional);
        if (handle == null) return null;
        try { return new FileStream(handle, FileAccess.Read); }
        catch { handle.Dispose(); throw; }
    }

    // New private same-volume workspace. Track object identities so cleanup never
    // recursively deletes an unfamiliar entry or removes a replacement by name.
    private sealed class Stage : IDisposable
    {
        private readonly string root;
        private readonly SafeFileHandle folder;
        private readonly Dictionary<string, ulong> files = new Dictionary<string, ulong>();
        private readonly List<KeyValuePair<string, ulong>> directories = new List<KeyValuePair<string, ulong>>();
        private readonly Dictionary<SafeFileHandle, string> pending = new Dictionary<SafeFileHandle, string>();
        private readonly Stack<SafeFileHandle> pinnedChildren = new Stack<SafeFileHandle>();
        private bool published;

        public Stage(string parent)
        {
            root = Path.Combine(parent, ".dressmaker-recovery-" + Guid.NewGuid().ToString("N"));
            if (!CreateDirectoryW(WindowsPath.Native(root), IntPtr.Zero)) throw LastError(root);
            folder = OpenDirectory(root, true);
        }

        public void MakeDirectory(string name)
        {
            string path = Path.Combine(root, name);
            if (!CreateDirectoryW(WindowsPath.Native(path), IntPtr.Zero)) throw LastError(path);
            SafeFileHandle handle = OpenDirectory(path, false);
            pinnedChildren.Push(handle);
            directories.Add(new KeyValuePair<string, ulong>(path, Identity(handle)));
        }

        public string Write(string name, byte[] bytes, DateTime? stamp)
        {
            using (var input = new MemoryStream(bytes, false)) return Copy(name, input, stamp);
        }

        public string Copy(string name, Stream input, DateTime? stamp)
        {
            string path = Path.Combine(root, name);
            input.Position = 0;
            using (var stream = CreateNewFile(path))
            {
                files.Add(path, Identity(stream.SafeFileHandle));
                input.CopyTo(stream);
                stream.Flush(true);
                if (stamp.HasValue)
                {
                    long ft = stamp.Value.ToFileTimeUtc();
                    if (!SetFileTime(stream.SafeFileHandle, IntPtr.Zero, IntPtr.Zero, ref ft)) throw LastError(path);
                }
                return Digest(stream);
            }
        }

        public SafeFileHandle OpenPending(string name)
        {
            string path = Path.Combine(root, name);
            SafeFileHandle handle = OpenHandle(path, ReadAccess | DeleteAccess, 1, false, false);
            if (Identity(handle) != files[path])
            {
                handle.Dispose();
                throw new IOException("A staging file changed before placement: " + path);
            }
            pending.Add(handle, path);
            return handle;
        }

        public SafeFileHandle PlaceEmptyDirectory(string destination)
        {
            // Obtain deletion rights in private staging before anything is published.
            string path = Path.Combine(root, Guid.NewGuid().ToString("N"));
            if (!CreateDirectoryW(WindowsPath.Native(path), IntPtr.Zero)) throw LastError(path);
            SafeFileHandle handle = OpenDirectory(path, true);
            try
            {
                RenameNoReplace(handle, destination);
                return handle;
            }
            catch (IOException)
            {
                try { MarkDelete(handle); }
                finally { handle.Dispose(); }
                if (Exists(destination)) return null;
                throw;
            }
        }

        public void Move(SafeFileHandle handle, string destination)
        {
            string source = pending[handle];
            RenameNoReplace(handle, destination);
            files.Remove(source);
        }

        public void ClosePending()
        {
            foreach (SafeFileHandle handle in pending.Keys) handle.Dispose();
            pending.Clear();
        }

        public void Publish(string destination, IDictionary<string, string> expected, List<string> absentInputs,
                            Action<string> beforePublish)
        {
            if (beforePublish != null) beforePublish(root);
            var elapsed = Stopwatch.StartNew();
            int delay = 25;
            while (true)
            {
                try
                {
                    VerifyFiles(expected);
                    CloseChildren();
                    foreach (string path in absentInputs)
                        if (Exists(path)) throw new IOException("A file appeared in the save folder during export. Choose the save again. " + path);
                    RenameNoReplace(folder, destination);
                    published = true;
                    return;
                }
                catch (IOException error)
                {
                    // Windows can deny a directory rename while an indexer or other reader
                    // holds a descendant open. Retry the same no-replace operation.
                    int code = error.HResult;
                    if ((code != unchecked((int)0x80070005) && code != unchecked((int)0x80070020) &&
                         code != unchecked((int)0x80070021)) || elapsed.ElapsedMilliseconds >= 3000 ||
                         Exists(destination)) throw;
                }
                System.Threading.Thread.Sleep(delay);
                delay = Math.Min(250, delay * 2);
            }
        }

        private void VerifyFiles(IDictionary<string, string> expected)
        {
            using (var readers = new Handles())
            {
                foreach (var directory in directories)
                {
                    var handle = OpenDirectory(directory.Key, false);
                    readers.items.Push(handle);
                    if (Identity(handle) != directory.Value)
                        throw new IOException("A staged export directory changed: " + directory.Key);
                }
                foreach (var entry in expected)
                {
                    string path = Path.Combine(root, entry.Key);
                    var stream = ReadLocked(path, readers, false);
                    if (Identity(stream.SafeFileHandle) != files[path] || Digest(stream) != entry.Value)
                        throw new IOException("A staged export file changed: " + entry.Key);
                }
            }
        }

        private void CloseChildren()
        {
            while (pinnedChildren.Count > 0) pinnedChildren.Pop().Dispose();
        }

        private static void RemoveOwned(string path, ulong id, bool directory)
        {
            if (!Exists(path)) return;
            using (SafeFileHandle handle = OpenHandle(path, ReadAttributes | DeleteAccess, 3, directory, false))
            {
                if (Identity(handle) != id) throw new IOException("An unfamiliar staging entry was preserved: " + path);
                MarkDelete(handle);
            }
        }

        public void Dispose()
        {
            try
            {
                ClosePending();
                if (published) return;
                foreach (var file in files) RemoveOwned(file.Key, file.Value, false);
                CloseChildren();
                for (int i = directories.Count - 1; i >= 0; i--)
                    RemoveOwned(directories[i].Key, directories[i].Value, true);
                MarkDelete(folder);
            }
            finally { CloseChildren(); folder.Dispose(); }
        }
    }

    private const uint ReadAccess = 0x80000000, ReadAttributes = 0x80, DeleteAccess = 0x10000;
    private const uint OpenReparse = 0x00200000, BackupSemantics = 0x02000000;

    [StructLayout(LayoutKind.Sequential)]
    private struct HandleInfo
    {
        internal uint Attributes;
        internal System.Runtime.InteropServices.ComTypes.FILETIME Creation, Access, Write;
        internal uint Volume, SizeHigh, SizeLow, Links, IndexHigh, IndexLow;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle file, out HandleInfo info);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    private static extern bool CreateDirectoryW(string name, IntPtr security);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    private static extern uint GetFileAttributesW(string name);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetFileInformationByHandle(SafeFileHandle file, int kind, IntPtr info, uint length);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetFileTime(SafeFileHandle file, IntPtr creation, IntPtr access, ref long write);

    private static IOException LastError(string path)
    {
        int code = Marshal.GetLastWin32Error();
        return WindowsError(path, code);
    }

    private static IOException WindowsError(string path, int code)
    {
        if (code == 206) return WindowsPath.TooLong();
        return new IOException(path + ": " + new Win32Exception(code).Message,
                               unchecked((int)0x80070000) | (code & 0xffff));
    }

    private static FileStream CreateNewFile(string path)
    {
        const uint writeAccess = 0x40000000, createNew = 1;
        var handle = WindowsPath.CreateFileW(WindowsPath.Native(path), ReadAccess | writeAccess, 0, IntPtr.Zero,
                                             createNew, OpenReparse, IntPtr.Zero);
        if (handle.IsInvalid)
        {
            int error = Marshal.GetLastWin32Error();
            handle.Dispose();
            throw WindowsError(path, error);
        }
        try { return new FileStream(handle, FileAccess.ReadWrite); }
        catch { handle.Dispose(); throw; }
    }

    private static DateTime LastWriteUtc(FileStream stream)
    {
        HandleInfo info;
        if (!GetFileInformationByHandle(stream.SafeFileHandle, out info)) throw LastError("Reading file timestamp");
        long ticks = ((long)info.Write.dwHighDateTime << 32) | (uint)info.Write.dwLowDateTime;
        return DateTime.FromFileTimeUtc(ticks);
    }

    private static void RemoveEmptyDirectory(SafeFileHandle directory)
    {
        try { MarkDelete(directory); }
        catch (IOException error)
        {
            // Windows rejects deletion atomically if another writer added a file.
            if (error.HResult != unchecked((int)0x80070091)) throw;
        }
    }

    private static SafeFileHandle OpenHandle(string path, uint access, uint share, bool directory, bool optional)
    {
        SafeFileHandle h = WindowsPath.CreateFileW(WindowsPath.Native(path), access, share, IntPtr.Zero, 3,
                                       OpenReparse | (directory ? BackupSemantics : 0), IntPtr.Zero);
        if (h.IsInvalid)
        {
            int error = Marshal.GetLastWin32Error();
            h.Dispose();
            if (optional && (error == 2 || error == 3)) return null;
            throw WindowsError(path, error);
        }
        try
        {
            HandleInfo info;
            if (!GetFileInformationByHandle(h, out info)) throw LastError(path);
            if ((info.Attributes & (uint)FileAttributes.ReparsePoint) != 0 ||
                ((info.Attributes & (uint)FileAttributes.Directory) != 0) != directory)
                throw new IOException("Unexpected entry or reparse point: " + path);
            return h;
        }
        catch { h.Dispose(); throw; }
    }

    private static SafeFileHandle OpenDirectory(string path, bool allowRename)
    {
        return OpenHandle(path, ReadAttributes | (allowRename ? DeleteAccess : 0), 3, true, false);
    }

    private static ulong Identity(SafeFileHandle file)
    {
        HandleInfo info;
        if (!GetFileInformationByHandle(file, out info)) throw LastError("File identity");
        return ((ulong)info.IndexHigh << 32) | info.IndexLow;
    }

    private static void RenameNoReplace(SafeFileHandle handle, string target)
    {
        byte[] name = Encoding.Unicode.GetBytes(WindowsPath.Native(target));
        int lengthOffset = 2 * IntPtr.Size, nameOffset = lengthOffset + 4;
        // Win32 also normalizes a fully qualified path as a terminated string.
        int size = Math.Max(nameOffset + name.Length + 2, 3 * IntPtr.Size);
        IntPtr data = Marshal.AllocHGlobal(size);
        try
        {
            // FILE_RENAME_INFO: ReplaceIfExists = false, RootDirectory = NULL, absolute target.
            for (int i = 0; i < nameOffset; i++) Marshal.WriteByte(data, i, 0);
            Marshal.WriteInt32(data, lengthOffset, name.Length);
            Marshal.Copy(name, 0, IntPtr.Add(data, nameOffset), name.Length);
            Marshal.WriteInt16(data, nameOffset + name.Length, 0);
            if (!SetFileInformationByHandle(handle, 3, data, (uint)size)) throw LastError(target);
        }
        finally { Marshal.FreeHGlobal(data); }
    }

    private static void MarkDelete(SafeFileHandle handle)
    {
        IntPtr data = Marshal.AllocHGlobal(4);
        try
        {
            Marshal.WriteInt32(data, 1);
            if (!SetFileInformationByHandle(handle, 4, data, 4)) throw LastError("Removing the owned staging entry");
        }
        finally { Marshal.FreeHGlobal(data); }
    }
}

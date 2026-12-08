using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Microsoft.Win32.SafeHandles;

public static partial class RecoveryFiles
{
    internal sealed class TrialResumeInfo
    {
        public int SlotIndex { get; internal set; }
        public string TransactionId { get; internal set; }
        public string GameDirectory { get; internal set; }
        public bool CanResume { get; internal set; }
        public string Message { get; internal set; }
    }

    private sealed class TrialPart
    {
        internal string Target, StagedName, ObjectId, Hash;
        internal long Stamp;
        internal SafeFileHandle Handle;
        internal bool AtTarget;
        internal bool Reused { get { return StagedName.Length == 0; } }
    }

    // The journal is the per-slot ownership marker. Publish it after all contents are flushed
    // and before the first live data file is placed. A no-replace rename wins or loses the slot.
    private sealed class TrialRecord
    {
        internal string Root, RootId, Game, Account, Id, StageId;
        internal int Build, Slot;
        internal List<TrialPart> Parts = new List<TrialPart>();
        internal string Primary { get { return Slot == 0 ? "player.json" : "player" + Slot + ".json"; } }
        internal string StagePath { get { return Path.Combine(Root, ".dressmaker-recovery-" + Id); } }
        internal string Token { get { return Slot + "-" + Id; } }
    }

    private const int JournalLimit = 8 * 1024 * 1024;
    private static readonly byte[] TrialPurpose = System.Text.Encoding.UTF8.GetBytes("Dressmaker Save Recovery / Windows trial / 1");
    private static readonly Regex TrialGuid = new Regex(@"\A[0-9a-f]{32}\z");
    private static readonly Regex TrialThumbnail = new Regex(@"\Athumbnails\\[0-9a-f]{32}\.png\z");
    private static readonly Regex TrialHash = new Regex(@"\A[0-9a-f]{64}\z");

    private static string JournalPath(string root, int slot)
    {
        return Path.Combine(root, ".dressmaker-trial-slot" + slot + ".pending");
    }

    private static string ObjectFingerprint(SafeFileHandle handle)
    {
        HandleInfo info;
        if (!GetFileInformationByHandle(handle, out info)) throw LastError("Reading trial file identity");
        return info.Volume.ToString("x8") + info.IndexHigh.ToString("x8") + info.IndexLow.ToString("x8") +
               ((uint)info.Creation.dwHighDateTime).ToString("x8") + ((uint)info.Creation.dwLowDateTime).ToString("x8");
    }

    private static string DirectoryFingerprint(string path)
    {
        using (var handle = OpenDirectory(path, false)) return ObjectFingerprint(handle);
    }

    private static byte[] SealTrial(TrialRecord record)
    {
        using (var bytes = new MemoryStream())
        {
            using (var writer = new BinaryWriter(bytes, Utf8, true))
            {
                writer.Write(1);
                writer.Write(record.Root);
                writer.Write(record.RootId);
                writer.Write(record.Game);
                writer.Write(record.Build);
                writer.Write(record.Account);
                writer.Write(record.Slot);
                writer.Write(record.Id);
                writer.Write(record.StageId);
                writer.Write(record.Parts.Count);
                foreach (var part in record.Parts)
                {
                    writer.Write(part.Target);
                    writer.Write(part.StagedName);
                    writer.Write(part.ObjectId);
                    writer.Write(part.Hash);
                    writer.Write(part.Stamp);
                }
            }
            if (bytes.Length > JournalLimit - 4096) throw new IOException("This trial has too much file metadata.");
            return ProtectedData.Protect(bytes.ToArray(), TrialPurpose, DataProtectionScope.CurrentUser);
        }
    }

    private static TrialRecord ReadTrial(FileStream file, int slot)
    {
        if (file.Length <= 0 || file.Length > JournalLimit) throw new InvalidDataException("Invalid trial journal size.");
        byte[] sealedBytes;
        using (var source = new BinaryReader(file, Utf8, true)) sealedBytes = source.ReadBytes((int)file.Length);
        byte[] data = ProtectedData.Unprotect(sealedBytes, TrialPurpose, DataProtectionScope.CurrentUser);
        using (var reader = new BinaryReader(new MemoryStream(data, false), Utf8))
        {
            if (reader.ReadInt32() != 1) throw new InvalidDataException("Unknown trial journal version.");
            var r = new TrialRecord {
                Root = reader.ReadString(), RootId = reader.ReadString(), Game = reader.ReadString(),
                Build = reader.ReadInt32(), Account = reader.ReadString(), Slot = reader.ReadInt32(),
                Id = reader.ReadString(), StageId = reader.ReadString()
            };
            int count = reader.ReadInt32();
            if (r.Slot != slot || !TrialGuid.IsMatch(r.Id) || count <= 0 || count > data.Length / 80)
                throw new InvalidDataException("Invalid trial journal identity or file count.");
            var targets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var staged = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < count; i++)
            {
                var part = new TrialPart { Target = reader.ReadString(), StagedName = reader.ReadString(),
                    ObjectId = reader.ReadString(), Hash = reader.ReadString(), Stamp = reader.ReadInt64() };
                bool photo = TrialThumbnail.IsMatch(part.Target);
                bool sidecar = ModSuffixes.Any(suffix => part.Target == r.Primary + suffix);
                if ((i == count - 1 ? part.Target != r.Primary : !photo && !sidecar) ||
                    !targets.Add(part.Target) || !TrialHash.IsMatch(part.Hash) ||
                    (part.Reused ? !photo : !TrialGuid.IsMatch(part.StagedName) || !staged.Add(part.StagedName)))
                    throw new InvalidDataException("Invalid file in trial journal.");
                r.Parts.Add(part);
            }
            if (reader.BaseStream.Position != reader.BaseStream.Length) throw new InvalidDataException("Invalid trial journal end.");
            return r;
        }
    }

    private static FileStream OpenJournal(string root, int slot, bool forResume)
    {
        uint access = forResume ? ReadAccess | DeleteAccess : ReadAccess;
        var handle = OpenHandle(JournalPath(root, slot), access, forResume ? 1u : 7u, false, true);
        if (handle == null) return null;
        try { return new FileStream(handle, FileAccess.Read); }
        catch { handle.Dispose(); throw; }
    }

    internal static TrialResumeInfo[] FindInterruptedTrials(string liveSaveRoot, string account, string gameDirectory)
    {
        var found = new List<TrialResumeInfo>();
        string requestedRoot = WindowsPath.FullPath(liveSaveRoot);
        if (!Directory.Exists(requestedRoot)) return found.ToArray();
        using (var locks = new Handles())
        {
            string root = PinDirectory(requestedRoot, locks);
            string id = null;
            for (int slot = 0; slot < 3; slot++)
            {
                var item = new TrialResumeInfo { SlotIndex = slot };
                try
                {
                    using (var journal = OpenJournal(root, slot, false))
                    {
                        if (journal == null) continue;
                        var r = ReadTrial(journal, slot);
                        if (id == null) id = DirectoryFingerprint(root);
                        if (!SamePath(root, r.Root) || id != r.RootId || account == null || account != r.Account)
                            throw new IOException("This trial belongs to another or unconfirmed Steam account or save folder.");
                        if (gameDirectory != null && !SamePath(WindowsPath.FullPath(gameDirectory), r.Game))
                            throw new IOException("This trial was prepared for another Dressmaker installation.");
                        item.TransactionId = r.Token;
                        item.GameDirectory = r.Game;
                        item.CanResume = true;
                        item.Message = "Finish this trial after closing Dressmaker. Its files will be verified again.";
                    }
                }
                catch (Exception error)
                {
                    if (!(error is IOException || error is InvalidDataException || error is CryptographicException ||
                          error is UnauthorizedAccessException || error is FormatException || error is ArgumentException))
                        throw;
                    item.Message = "Trial unavailable. " + error.Message;
                }
                found.Add(item);
            }
        }
        return found.ToArray();
    }

    private static bool SamePath(string left, string right)
    {
        return String.Equals(left, right, StringComparison.OrdinalIgnoreCase);
    }

    private static void Checkpoint(Action<string> callback, string name)
    {
        if (callback != null) callback(name);
    }

    internal static string InstallTrial(ExportResult export, string liveSaveRoot, string account, int slotIndex,
                                        Action beforeCommit, Action<string> checkpoint)
    {
        if (export == null) throw new ArgumentNullException("export");
        if (slotIndex < 0 || slotIndex > 2) throw new ArgumentOutOfRangeException("slotIndex");
        RequireGameClosed();
        using (var locks = new Handles())
        {
            string root = PinDirectory(WindowsPath.FullPath(liveSaveRoot), locks);
            if (!SamePath(root, export.liveRoot)) throw new IOException("The requested save root differs from the reviewed export.");
            string game = PinDirectory(export.game, locks);
            var catalog = WindowsCatalog.Load(game);
            var files = ReadExport(export, locks);
            CheckSlot(root, account, slotIndex, null);
            string journalPath = JournalPath(root, slotIndex);
            if (Exists(journalPath)) throw new IOException("This slot already has a pending trial. Recheck slots.");
            using (var stage = new Stage(root))
            {
                var record = new TrialRecord { Root = root, RootId = DirectoryFingerprint(root), Game = game,
                    Build = catalog.BuildId, Account = account, Slot = slotIndex,
                    Id = Path.GetFileName(stage.DirectoryPath).Substring(".dressmaker-recovery-".Length),
                    StageId = ObjectFingerprint(stage.DirectoryHandle) };
                SafeFileHandle thumbDir = null, journal = null;
                bool complete = false;
                bool keepStage = false;
                try
                {
                    string thumbs = Path.Combine(root, "thumbnails");
                    if (export.photos.Count > 0)
                    {
                        if (!Exists(thumbs)) thumbDir = stage.PlaceEmptyDirectory(thumbs);
                        PinDirectory(thumbs, locks, thumbDir);
                    }
                    foreach (string photo in export.photos)
                    {
                        string relative = "thumbnails\\" + photo + ".png", source = "recovered/thumbnails/" + photo + ".png";
                        var existing = ReadLocked(Path.Combine(root, relative), locks, true);
                        if (existing == null) StageTrialPart(record, stage, relative, source, files, export);
                        else
                        {
                            if (Digest(existing) != export.hashes[source]) throw new IOException("A different thumbnail already uses this ID: " + photo);
                            record.Parts.Add(new TrialPart { Target = relative, StagedName = "", Hash = export.hashes[source],
                                ObjectId = ObjectFingerprint(existing.SafeFileHandle), Stamp = LastWriteUtc(existing).Ticks, AtTarget = true });
                        }
                    }
                    foreach (string suffix in ModSuffixes)
                    {
                        string source = "recovered/player.json" + suffix;
                        if (files.ContainsKey(source)) StageTrialPart(record, stage, record.Primary + suffix, source, files, export);
                    }
                    StageTrialPart(record, stage, record.Primary, "recovered/player.json", files, export);
                    stage.Write("trial.pending", SealTrial(record), null);
                    SafeFileHandle stagedJournal = stage.OpenPending("trial.pending");
                    RequireGameClosed();
                    CheckSlot(root, account, slotIndex, null);
                    stage.Move(stagedJournal, journalPath);
                    journal = stagedJournal;
                    Checkpoint(checkpoint, "journal-ready");
                    PlaceTrialParts(record, beforeCommit, checkpoint);
                    complete = true;
                    Checkpoint(checkpoint, "before-cleanup");
                    return Path.Combine(root, record.Primary);
                }
                finally
                {
                    try
                    {
                        if (!complete && journal != null)
                        {
                            // Restore the original stage layout. If a rename fails, the sealed journal
                            // still describes both possible locations for every part on the next run.
                            foreach (var part in record.Parts.Where(p => !p.Reused && p.AtTarget).Reverse())
                                RenameNoReplace(part.Handle, Path.Combine(record.StagePath, part.StagedName));
                        }
                        if (journal != null) MarkDelete(journal);
                    }
                    catch
                    {
                        keepStage = true;
                        stage.PreserveForResume();
                        throw;
                    }
                    finally
                    {
                        stage.ClosePending();
                        if (thumbDir != null)
                        {
                            try { if (!complete && !keepStage) RemoveEmptyDirectory(thumbDir); }
                            finally { thumbDir.Dispose(); }
                        }
                    }
                }
            }
        }
    }

    private static void StageTrialPart(TrialRecord record, Stage stage, string target, string source,
                                      IDictionary<string, FileStream> files, ExportResult export)
    {
        string name = Guid.NewGuid().ToString("N");
        string hash = stage.Copy(name, files[source], export.timestamps[source]);
        if (hash != export.hashes[source]) throw new IOException("The staged copy differs from the reviewed file.");
        var handle = stage.OpenPending(name);
        record.Parts.Add(new TrialPart { Target = target, StagedName = name, Hash = hash, Handle = handle,
            ObjectId = ObjectFingerprint(handle), Stamp = export.timestamps[source].Ticks });
    }

    private static void CheckTrialSlot(TrialRecord record)
    {
        var owned = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string primary = null;
        foreach (var p in record.Parts.Where(p => p.AtTarget))
        {
            if (p.Target == record.Primary) primary = Path.Combine(record.Root, p.Target);
            else if (!p.Reused && !TrialThumbnail.IsMatch(p.Target)) owned.Add(Path.Combine(record.Root, p.Target));
        }
        CheckSlot(record.Root, record.Account, record.Slot, owned, primary);
    }

    private static void PlaceTrialParts(TrialRecord record, Action beforeCommit, Action<string> checkpoint)
    {
        RequireGameClosed();
        CheckTrialSlot(record);
        foreach (var part in record.Parts)
        {
            bool primary = part.Target == record.Primary;
            if (primary)
            {
                if (beforeCommit != null) beforeCommit();
                RequireGameClosed();
                CheckTrialSlot(record);
            }
            if (part.AtTarget) continue;
            RenameNoReplace(part.Handle, Path.Combine(record.Root, part.Target));
            part.AtTarget = true;
            Checkpoint(checkpoint, primary ? "primary-placed" : "auxiliary-placed");
        }
        RequireGameClosed();
        CheckTrialSlot(record);
    }

    internal static string ResumeTrial(string liveSaveRoot, string account, string gameDirectory, string transactionId,
                                       Action<string> checkpoint = null)
    {
        if (transactionId == null || !Regex.IsMatch(transactionId, @"\A[0-2]-[0-9a-f]{32}\z"))
            throw new ArgumentException("Choose a recorded trial.", "transactionId");
        int slot = transactionId[0] - '0';
        RequireGameClosed();
        using (var locks = new Handles())
        {
            string root = PinDirectory(WindowsPath.FullPath(liveSaveRoot), locks);
            using (var journal = OpenJournal(root, slot, true))
            {
                if (journal == null) throw new IOException("This trial is no longer pending. Recheck slots.");
                var r = ReadTrial(journal, slot);
                if (r.Token != transactionId || !SamePath(r.Root, root) || r.RootId != DirectoryFingerprint(root) ||
                    account == null || r.Account != account || !SamePath(r.Game, WindowsPath.FullPath(gameDirectory)))
                    throw new IOException("The trial account, slot, save folder or game installation changed.");
                string game = PinDirectory(r.Game, locks);
                if (WindowsCatalog.Load(game).BuildId != r.Build) throw new IOException("The game build changed since this trial was prepared.");
                string privateStage = r.StagePath;
                using (var folder = OpenHandle(privateStage, ReadAttributes | DeleteAccess, 3, true, true))
                {
                    if (folder != null && ObjectFingerprint(folder) != r.StageId)
                        throw new IOException("The trial staging directory changed.");
                    if (r.Parts.Any(p => TrialThumbnail.IsMatch(p.Target))) PinDirectory(Path.Combine(root, "thumbnails"), locks);
                    using (var contents = new Handles())
                    {
                        foreach (var part in r.Parts) VerifyTrialPart(r, part, folder != null, contents);
                        if (folder != null)
                        {
                            var expected = new HashSet<string>(r.Parts.Where(p => !p.AtTarget).Select(p => p.StagedName), StringComparer.Ordinal);
                            if (!expected.SetEquals(Directory.GetFileSystemEntries(privateStage).Select(Path.GetFileName)))
                                throw new IOException("Unexpected files in the trial staging directory. Recheck before continuing.");
                        }
                        PlaceTrialParts(r, null, checkpoint);
                        Checkpoint(checkpoint, "before-cleanup");
                    }
                    // Only the verified private directory and journal are removed. Reused and
                    // newly placed thumbnails remain in the shared thumbnails directory.
                    if (folder != null) MarkDelete(folder);
                }
                MarkDelete(journal.SafeFileHandle);
                return Path.Combine(root, r.Primary);
            }
        }
    }

    private static void VerifyTrialPart(TrialRecord r, TrialPart part, bool hasStage, Handles contents)
    {
        string target = Path.Combine(r.Root, part.Target);
        string staged = part.Reused || !hasStage ? null : Path.Combine(r.StagePath, part.StagedName);
        bool inStage = staged != null && Exists(staged);
        bool inSlot = Exists(target);
        if (inStage == inSlot) throw new IOException("The trial file is missing or has a conflicting copy: " + part.Target);
        var handle = OpenHandle(inStage ? staged : target, inStage ? ReadAccess | DeleteAccess : ReadAccess, 1, false, false);
        FileStream stream;
        try { stream = new FileStream(handle, FileAccess.Read); }
        catch { handle.Dispose(); throw; }
        contents.items.Push(stream);
        if (ObjectFingerprint(handle) != part.ObjectId || LastWriteUtc(stream).Ticks != part.Stamp || Digest(stream) != part.Hash)
            throw new IOException("A trial file changed: " + part.Target);
        part.Handle = handle;
        part.AtTarget = inSlot;
    }
}

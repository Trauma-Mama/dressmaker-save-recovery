using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

internal sealed class FabricChoice
{
    public string Guid;
    public string SavedName;
    public string Name { get { return RecoveryReview.FriendlyName(SavedName); } }
    public string PackId;
    public string PackName;
    public List<LegacyFabricRecovery.FabricUse> Uses;
    public string ReplacementGuid;
    public bool Missing;

    public string Inventory
    {
        get
        {
            var rolls = Uses.Where(u => u.Kind == "roll").ToList();
            if (rolls.Count == 0) return "No rolls";
            if (rolls.Any(u => !u.Meters.HasValue))
                return rolls.Count + (rolls.Count == 1 ? " roll" : " rolls") + ", length unknown";
            return rolls.Sum(u => u.Meters.Value).ToString("0.#######", CultureInfo.CurrentCulture) +
                   " m in " + rolls.Count + (rolls.Count == 1 ? " roll" : " rolls");
        }
    }

    public string DesignSummary
    {
        get
        {
            var counts = Uses.Where(u => u.Kind == "panel" || u.Kind == "swatch")
                .GroupBy(u => u.Kind).Select(g => g.Count() + " " +
                    (g.Count() == 1 ? g.Key : (g.Key == "panel" ? "panels" : "swatches")));
            return String.Join(", ", counts);
        }
    }

    public static string FormatUse(LegacyFabricRecovery.FabricUse use)
    {
        string quest = use.QuestReference;
        if (!String.IsNullOrEmpty(quest)) quest = RecoveryReview.FriendlyName(quest);
        string item = (use.ItemIndex + 1).ToString();
        switch (use.Kind)
        {
            case "roll": return "Inventory roll " + item +
                (use.Meters.HasValue ? " · " + use.Meters.Value.ToString("0.#######") + " m" : " · unknown length");
            case "unlock": return "Unlocked fabric";
            case "new": return "Marked new";
            default:
                string location = use.CutoutIndex.HasValue ? "Saved cutout " + (use.CutoutIndex.Value + 1) :
                    (use.QuestCollection == "completedQuests" ? "Completed dress " : "Active commission ") +
                    (use.QuestIndex.GetValueOrDefault() + 1);
                return location + (String.IsNullOrEmpty(quest) ? "" : " · " + quest) + " · " + use.Kind + " " + item;
        }
    }
}

internal sealed class ContentChoice
{
    public string Category, Guid, Reference, PackName, StoryPack;
    public ArchivedQuestReference ArchiveReference;
    public bool IncludeArchiveReference { get; set; }
    public List<LegacyContentScan.Use> Uses;
    public bool Remove { get; set; }
    public string Name { get { return RecoveryReview.FriendlyName(Reference); } }
    public bool CanRemove { get { return Uses.All(u => u.Removable); } }
    public string Decision
    {
        get
        {
            if (IncludeArchiveReference) return "Keep with archive reference";
            return Remove ? "Remove" : CanRemove ? "Keep" : "Keep · protected";
        }
    }

    public static string DescribeUse(LegacyContentScan.Use use)
    {
        if (use.Category == "Quest") return use.Explanation;
        var match = Regex.Match(use.Path, @"^\$\.(completedQuests|activeCommissions|orphanedCutouts)\[(\d+)\]");
        if (!match.Success) return use.Explanation;
        string name = match.Groups[1].Value == "completedQuests" ? "Completed commission" :
                      match.Groups[1].Value == "activeCommissions" ? "Active commission" : "Saved cutout";
        return name + " " + (Int32.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture) + 1) + " · " + use.Explanation;
    }
}

internal sealed class RecoveryReview
{
    public const string WhiteCotton = "fe4923c2e8582e8478682e1b7e8719a1";
    public readonly WindowsCatalog Catalog;
    public readonly string SourcePath;
    public readonly string SourceSha256;
    public readonly List<FabricChoice> Choices;
    public readonly List<ContentChoice> OtherContent;
    public readonly LegacyContentScan ContentScan;
    private readonly string original;
    private readonly string packFileHash;
    private readonly string packFallbackHash;

    public RecoveryReview(string source, WindowsCatalog catalog)
    {
        Catalog = catalog;
        SourcePath = WindowsPath.FullPath(source);
        byte[] bytes = RecoveryFiles.ReadSaveBytes(SourcePath);
        using (var sha = SHA256.Create())
            SourceSha256 = BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
        int start = bytes.Length >= 3 && bytes[0] == 0xef && bytes[1] == 0xbb && bytes[2] == 0xbf ? 3 : 0;
        original = new UTF8Encoding(false, true).GetString(bytes, start, bytes.Length - start);
        var uses = LegacyFabricRecovery.Analyze(original, catalog.Fabrics.ContainsKey);
        Choices = uses.Where(u => !u.Available).GroupBy(u => u.Guid)
            .Select(g => new FabricChoice {
                Guid = g.Key, SavedName = g.Select(u => u.Reference).FirstOrDefault(r => r.Contains(",")) ?? g.Key,
                Uses = g.ToList(), ReplacementGuid = WhiteCotton
            }).ToList();
        ContentScan = new LegacyContentScan(original, catalog.ContainsContent, true);
        OtherContent = ContentScan.Uses.GroupBy(u => new { u.Category, u.Guid })
            .Select(g => new ContentChoice { Category = g.Key.Category, Guid = g.Key.Guid,
                Reference = g.Select(u => u.Reference).FirstOrDefault(r => r.Contains(",")) ?? g.Key.Guid,
                Uses = g.ToList() })
            .OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        var storyCache = new QuestStoryCache(catalog.GameRoot);
        var quests = OtherContent.Where(c => c.Category == "Quest").ToList();
        foreach (var quest in quests)
        {
            foreach (string reference in quest.Uses.Select(u => u.Reference).Distinct())
            {
                int comma = reference.IndexOf(',');
                if (comma < 0) continue;
                var match = storyCache.Find(quest.Guid, reference.Substring(comma + 1));
                if (match == null) continue;
                quest.StoryPack = match.PackId;
                break;
            }
        }
        if (quests.Any(q => q.StoryPack == null))
        {
            var references = ArchivedQuestReference.ForSave(ContentScan);
            foreach (var quest in quests.Where(q => q.StoryPack == null))
                references.TryGetValue(quest.Guid, out quest.ArchiveReference);
        }
        string sidecar = RecoveryFiles.PackPathForSave(SourcePath);
        using (var file = RecoveryFiles.OpenPackFile(sidecar))
        using (var fallback = RecoveryFiles.OpenPackFile(sidecar + ".bak"))
        {
            if (fallback != null) packFallbackHash = RecoveryFiles.Digest(fallback);
            if (file != null)
            {
                packFileHash = RecoveryFiles.Digest(file);
                file.Position = 0;
                ReadPackNames(file);
            }
        }
        Choices.Sort((a, b) => StringComparer.CurrentCultureIgnoreCase.Compare(a.Name, b.Name));
    }

    // A loader sidecar can identify the pack that supplied an item when this save was written.
    private void ReadPackNames(FileStream file)
    {
        const int maxBytes = 8 * 1024 * 1024;
        if (file.Length > maxBytes) return;
        Sidecar data;
        using (var reader = new StreamReader(file))
        {
            string text = reader.ReadToEnd();
            // Older loader files can still be copied even when they have no usable pack names.
            try { data = new JavaScriptSerializer { MaxJsonLength = maxBytes }.Deserialize<Sidecar>(text); }
            catch (ArgumentException) { return; }
            catch (InvalidOperationException) { return; }
        }
        if (data == null || data.content == null) return;
        foreach (var fabric in Choices)
        {
            PackItem item;
            if (data.content.TryGetValue(fabric.Guid, out item) && item != null && item.kind == "fabrics" &&
                !String.IsNullOrWhiteSpace(item.owner) && fabric.Uses.Any(u => u.Reference == fabric.Guid + "," + item.name))
            {
                fabric.SavedName = fabric.Guid + "," + item.name;
                fabric.PackId = item.owner;
                fabric.PackName = String.IsNullOrWhiteSpace(item.modName) ? item.owner : item.modName;
            }
        }
        foreach (var choice in OtherContent.Where(c => c.Category == "Pattern" || c.Category == "Accessory"))
        {
            PackItem item;
            string kind = choice.Category == "Pattern" ? "garmentComponents" : "accessories";
            if (data.content.TryGetValue(choice.Guid, out item) && item != null && item.kind == kind &&
                !String.IsNullOrWhiteSpace(item.owner) && choice.Uses.Any(u => u.Reference == choice.Guid + "," + item.name))
                choice.PackName = String.IsNullOrWhiteSpace(item.modName) ? item.owner : item.modName;
        }
    }

    private void VerifyPackFiles(Stream file, Stream fallback)
    {
        string currentHash = file == null ? null : RecoveryFiles.Digest(file);
        string fallbackHash = fallback == null ? null : RecoveryFiles.Digest(fallback);
        if (currentHash != packFileHash || fallbackHash != packFallbackHash)
            throw new IOException("The mod loader’s pack information changed. Choose the save again to review your choices.");
    }

    public class Sidecar { public Dictionary<string, PackItem> content { get; set; } }
    public class PackItem
    {
        public string owner { get; set; }
        public string modName { get; set; }
        public string name { get; set; }
        public string kind { get; set; }
    }

    public static string FriendlyName(string reference)
    {
        string name = reference.Substring(reference.IndexOf(',') + 1);
        if (name == "CottonWhite") return "White cotton";
        if (name.Contains(".")) name = name.Substring(name.LastIndexOf('.') + 1);
        name = Regex.Replace(name.Replace('-', ' ').Replace('_', ' '), "(?<=[a-z])(?=[A-Z])", " ");
        return String.IsNullOrEmpty(name) ? reference : Char.ToUpperInvariant(name[0]) + name.Substring(1);
    }

    public RecoveryFiles.ExportResult Export(string destination, string saveRoot)
    {
        var selected = Choices.Where(c => c.Missing).ToDictionary(
            c => c.Guid, c => c.ReplacementGuid + "," + Catalog.Fabrics[c.ReplacementGuid]);
        List<string> changes;
        string candidate = LegacyFabricRecovery.RepairSelected(original, Catalog.Fabrics.ContainsKey, selected, out changes);
        var removals = OtherContent.Where(c => c.Remove).Select(c => c.Category + ":" + c.Guid).ToArray();
        if (removals.Length > 0)
        {
            var scan = changes.Count == 0 ? ContentScan : new LegacyContentScan(candidate, Catalog.ContainsContent, true);
            List<string> removed;
            candidate = scan.RemoveSelected(removals, out removed);
            changes.AddRange(removed);
        }
        var report = new StringBuilder();
        var storyManifests = new Dictionary<string, string>(StringComparer.Ordinal);
        report.AppendLine("Fabric choices for Windows build " + Catalog.BuildId);
        report.AppendLine();
        foreach (var choice in Choices)
        {
            report.AppendLine(choice.Name + " [" + choice.Guid + "]");
            if (choice.Missing)
            {
                report.AppendLine("  Marked missing.");
                if (choice.Uses.Any(u => u.Kind == "panel" || u.Kind == "swatch"))
                    report.AppendLine("  Replaced on the design with " + FriendlyName(Catalog.Fabrics[choice.ReplacementGuid]) + ".");
                if (choice.Uses.Any(u => u.Kind == "roll")) report.AppendLine("  Removed " + choice.Inventory + ".");
                foreach (var use in choice.Uses) report.AppendLine("  " + FabricChoice.FormatUse(use));
            }
            else
            {
                report.AppendLine(choice.Uses.Any(u => u.Kind == "roll") ?
                    "  Kept, including " + choice.Inventory + "." : "  Kept.");
            }
        }
        report.AppendLine();
        foreach (var choice in OtherContent)
        {
            report.AppendLine(choice.Category + " · " + choice.Reference + " · " + choice.Decision);
            if (choice.PackName != null) report.AppendLine("  Recorded pack: " + choice.PackName);
            if (choice.StoryPack != null) report.AppendLine("  Cached story pack: " + choice.StoryPack + " (at review)");
            if (choice.IncludeArchiveReference)
            {
                var reference = choice.ArchiveReference;
                if (reference == null) throw new InvalidOperationException("This commission needs its original story pack or cache.");
                storyManifests.Add(reference.FolderName, reference.Manifest);
                report.AppendLine("  Archive reference for " + reference.FullName + ". The recovered save keeps the original commission ID and outcome.");
            }
            foreach (var use in choice.Uses) report.AppendLine("  " + use.Path + " · " + use.Explanation);
        }
        foreach (string category in new[] { "Pattern", "Accessory", "Quest" })
            if (ContentScan.ReviewProblem(category) != null)
                report.AppendLine(category + " review unavailable. " + ContentScan.ReviewProblem(category));
        report.AppendLine("Changed save references: " + changes.Count);
        foreach (string change in changes) report.AppendLine(change);
        if (changes.Count == 0) report.AppendLine("The recovered save is an exact copy of the original.");
        return RecoveryFiles.Export(SourcePath, SourceSha256, candidate, LegacyFabricRecovery.ThumbnailGuids(original),
                                    report.ToString(), destination, Catalog.GameRoot, saveRoot, null, VerifyPackFiles,
                                    storyManifests);
    }
}

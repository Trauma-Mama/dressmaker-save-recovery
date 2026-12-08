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
    public string Name;
    public string SavedName;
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

internal sealed class RecoveryReview
{
    public const string WhiteCotton = "fe4923c2e8582e8478682e1b7e8719a1";
    public readonly WindowsCatalog Catalog;
    public readonly string SourcePath;
    public readonly string SourceSha256;
    public readonly List<FabricChoice> Choices;
    private readonly string original;
    private readonly string packFileHash;

    public RecoveryReview(string source, WindowsCatalog catalog)
    {
        Catalog = catalog;
        SourcePath = Path.GetFullPath(source);
        byte[] bytes = File.ReadAllBytes(SourcePath);
        using (var sha = SHA256.Create())
            SourceSha256 = BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
        int start = bytes.Length >= 3 && bytes[0] == 0xef && bytes[1] == 0xbb && bytes[2] == 0xbf ? 3 : 0;
        original = new UTF8Encoding(false, true).GetString(bytes, start, bytes.Length - start);
        var uses = LegacyFabricRecovery.Analyze(original, catalog.Fabrics.ContainsKey);
        Choices = uses.Where(u => !u.Available).GroupBy(u => u.Guid)
            .Select(g => new FabricChoice {
                Guid = g.Key, SavedName = g.First().Reference, Name = FriendlyName(g.First().Reference),
                Uses = g.ToList(), ReplacementGuid = WhiteCotton
            }).OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        packFileHash = ReadPackNames();
    }

    // The loader records which pack owned a fabric when the player saved.
    private string ReadPackNames()
    {
        string path = SourcePath + ".moddata.json";
        try
        {
            var file = new FileInfo(path);
            if (!file.Exists || (file.Attributes & FileAttributes.ReparsePoint) != 0) return null;
            const int maxBytes = 8 * 1024 * 1024;
            Sidecar data;
            string hash;
            using (var stream = file.OpenRead())
            {
                if (stream.Length > maxBytes) return null;
                hash = RecoveryFiles.Digest(stream);
                stream.Position = 0;
                using (var reader = new StreamReader(stream))
                    data = new JavaScriptSerializer { MaxJsonLength = maxBytes }.Deserialize<Sidecar>(reader.ReadToEnd());
            }
            if (data == null || data.content == null) return null;
            foreach (var fabric in Choices)
            {
                PackItem item;
                if (data.content.TryGetValue(fabric.Guid, out item) && item != null && item.kind == "fabrics" &&
                    !String.IsNullOrWhiteSpace(item.owner) && fabric.SavedName == fabric.Guid + "," + item.name)
                {
                    fabric.PackId = item.owner;
                    fabric.PackName = String.IsNullOrWhiteSpace(item.modName) ? item.owner : item.modName;
                }
            }
            return hash;
        }
        // Pack names are optional. Individual fabrics can still be reviewed without them.
        catch (ArgumentException) { return null; }
        catch (InvalidOperationException) { return null; }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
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
        var report = new StringBuilder();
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
        report.AppendLine("Changed save references: " + changes.Count);
        foreach (string change in changes) report.AppendLine(change);
        if (changes.Count == 0) report.AppendLine("The recovered save is an exact copy of the original.");
        return RecoveryFiles.Export(SourcePath, SourceSha256, candidate, LegacyFabricRecovery.ThumbnailGuids(original),
                                    report.ToString(), destination, Catalog.GameRoot, saveRoot, null, packFileHash);
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using JSONStringValue = Framework.JSONStringValue;

/// <summary>Review typed legacy references and remove only entries approved for this copy.</summary>
public sealed class LegacyContentScan
{
    public sealed class Use
    {
        public string Category { get; internal set; }
        public string Guid { get; internal set; }
        public string Reference { get; internal set; }
        public string Path { get; internal set; }
        public string Explanation { get; internal set; }
        public bool Removable { get { return Array != null; } }
        internal LegacyFabricRecovery.Node Array, PairedArray;
        internal int Index;
    }

    private readonly string source;
    private readonly Func<string, string, bool> known;
    private readonly List<Use> uses = new List<Use>();
    private readonly Dictionary<string, string> issues = new Dictionary<string, string>();
    internal readonly LegacyFabricRecovery.Node Root;
    public IEnumerable<Use> Uses { get { return uses.AsReadOnly(); } }
    internal bool IsKnown(string category, string id) { return known(category, id); }
    public string ReviewProblem(string category)
    {
        string message;
        return issues.TryGetValue(category, out message) ? message : null;
    }

    public LegacyContentScan(string source, Func<string, string, bool> isKnownContent, bool partialReview = false)
    {
        if (isKnownContent == null) throw new ArgumentNullException("isKnownContent");
        this.source = source;
        known = isKnownContent;
        Root = LegacyFabricRecovery.ParseLegacy(source);
        Visit("Pattern", LegacyPatternRecovery.Visit, partialReview);
        Visit("Accessory", LegacyAccessoryRecovery.Visit, partialReview);
        Visit("Quest", LegacyQuestRecovery.Visit, partialReview);
    }

    private void Visit(string category, Action<LegacyContentScan> visit, bool partial)
    {
        try { visit(this); }
        catch (FormatException e)
        {
            if (!partial) throw;
            uses.RemoveAll(u => u.Category == category);
            issues.Add(category, e.Message);
        }
    }

    internal string Raw(LegacyFabricRecovery.Node item)
    {
        return source.Substring(item.Start, item.End - item.Start);
    }

    internal void EachEntry(LegacyFabricRecovery.Node owner, string key, string path,
        Action<LegacyFabricRecovery.Node, LegacyFabricRecovery.Node, string, int> visit)
    {
        var array = owner.Field(key, path);
        if (array == null || array.Value == null) return;
        string listPath = path + "." + key;
        array.Array(listPath);
        for (int i = 0; i < array.Children.Count; i++)
            visit(array, array.Children[i], listPath + "[" + i + "]", i);
    }

    internal void Add(string category, LegacyFabricRecovery.Node item, string path, string explanation)
    {
        AddPairedEntry(category, null, null, 0, item, path, explanation);
    }

    internal void AddEntry(string category, LegacyFabricRecovery.Node array, int index,
        LegacyFabricRecovery.Node item, string path, string explanation)
    {
        AddPairedEntry(category, array, null, index, item, path, explanation);
    }

    internal void AddPairedEntry(string category, LegacyFabricRecovery.Node array, LegacyFabricRecovery.Node paired,
        int index, LegacyFabricRecovery.Node item, string path, string explanation)
    {
        if (item == null || item.Value == null) return;
        var value = item.Value as JSONStringValue;
        if (value == null) throw new FormatException(path + ": expected a " + category + " reference.");
        string reference = value.StringValue;
        if (reference == "None" || reference == "") return;
        int comma = reference.IndexOf(',');
        string id = comma < 0 ? reference : reference.Substring(0, comma);
        Guid guid;
        if (!Guid.TryParseExact(id, "N", out guid) || id != guid.ToString("N") ||
            (comma >= 0 && String.IsNullOrWhiteSpace(reference.Substring(comma + 1))))
            throw new FormatException(path + ": unrecognized " + category + " reference.");
        if (known(category, id)) return;
        uses.Add(new Use { Category = category, Guid = id, Reference = reference, Path = path,
            Explanation = explanation, Array = array, PairedArray = paired, Index = index });
    }

    /// <summary>Selections use a category and lowercase GUID, for example Pattern: followed by its GUID.</summary>
    public string RemoveSelected(IEnumerable<string> selections, out List<string> changes)
    {
        if (selections == null) throw new ArgumentNullException("selections");
        changes = new List<string>();
        var selected = new HashSet<string>(selections, StringComparer.Ordinal);
        if (selected.Count == 0) return source;
        var groups = uses.ToLookup(u => u.Category + ":" + u.Guid, StringComparer.Ordinal);
        foreach (string key in selected)
        {
            if (!groups.Contains(key)) throw new ArgumentException("This item is not available for removal: " + key);
            var protectedUse = groups[key].FirstOrDefault(u => !u.Removable);
            if (protectedUse != null)
                throw new InvalidOperationException("This item is used at " + protectedUse.Path + ". " + protectedUse.Explanation);
        }
        var removals = new Dictionary<LegacyFabricRecovery.Node, HashSet<int>>();
        foreach (var use in uses.Where(u => selected.Contains(u.Category + ":" + u.Guid)))
        {
            Mark(removals, use.Array, use.Index);
            if (use.PairedArray != null) Mark(removals, use.PairedArray, use.Index);
            changes.Add(use.Path + ": removed " + use.Reference + " (" + use.Explanation + ")");
        }
        // Delete runs of adjacent entries with one separator, keeping the exact text of their neighbors.
        var ranges = new List<Tuple<int, int>>();
        foreach (var pair in removals)
        {
            var items = pair.Key.Children;
            for (int i = 0; i < items.Count; i++)
            {
                if (!pair.Value.Contains(i)) continue;
                int first = i;
                while (i + 1 < items.Count && pair.Value.Contains(i + 1)) i++;
                int start = items[first].Start, end = items[i].End;
                if (i + 1 < items.Count) end = items[i + 1].Start;
                else if (first > 0) start = items[first - 1].End;
                ranges.Add(Tuple.Create(start, end));
            }
        }
        var copy = new StringBuilder(source.Length);
        int offset = 0;
        foreach (var range in ranges.OrderBy(r => r.Item1))
        {
            if (range.Item1 < offset) throw new InvalidOperationException("Selected save entries overlap.");
            copy.Append(source, offset, range.Item1 - offset);
            offset = range.Item2;
        }
        copy.Append(source, offset, source.Length - offset);
        string result = copy.ToString();
        LegacyFabricRecovery.ParseLegacy(result);
        return result;
    }

    private static void Mark(Dictionary<LegacyFabricRecovery.Node, HashSet<int>> removals,
                             LegacyFabricRecovery.Node array, int index)
    {
        HashSet<int> indices;
        if (!removals.TryGetValue(array, out indices)) removals.Add(array, indices = new HashSet<int>());
        indices.Add(index);
    }
}

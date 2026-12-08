using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using JSONStringValue = Framework.JSONStringValue;

// Yuuma 0.8.0 can resolve an archived dress from a cache-only commission.
// The save keeps its original quest GUID and can use the real definition again.
internal sealed class ArchivedQuestReference
{
    internal readonly string FullName, FolderName, Manifest;
    internal static Dictionary<string, ArchivedQuestReference> ForSave(LegacyContentScan scan)
    {
        var eligible = new Dictionary<string, ArchivedQuestReference>(StringComparer.Ordinal);
        if (scan.ReviewProblem("Quest") != null) return eligible;
        var definitions = new HashSet<LegacyFabricRecovery.Node>();
        var completed = new HashSet<string>(StringComparer.Ordinal);
        try
        {
            foreach (string collection in new[] { "completedQuests", "activeCommissions" })
            {
                LegacyFabricRecovery.Each(scan.Root, collection, "$", (quest, path, index) =>
                {
                    var definition = quest.Field("questDefinition", path);
                    if (definition != null) definitions.Add(definition);
                    if (collection != "completedQuests") return;
                    var field = quest.Field("outcome", path);
                    var outcome = field == null ? null : field.Value as JSONStringValue;
                    if (outcome != null && (outcome.StringValue == "Succeeded,2" || outcome.StringValue == "Excelled,3" ||
                                            outcome.StringValue == "Failed,1"))
                        completed.Add(path + ".questDefinition");
                });
            }
        }
        catch (FormatException) { return eligible; }

        // A quest-only cache cannot rebuild a custom recipient, a conversation, or
        // another story object referenced by this save. Leave those saves to the author.
        if (HasOtherStoryReference(scan.Root, definitions, scan)) return eligible;
        var uses = scan.Uses.Where(u => u.Category == "Quest").ToArray();
        var names = uses.Where(u => u.Reference.IndexOf(',') >= 0)
            .ToLookup(u => u.Reference.Substring(u.Reference.IndexOf(',') + 1), u => u.Guid, StringComparer.OrdinalIgnoreCase);
        foreach (var group in uses.GroupBy(u => u.Guid))
        {
            string reference = group.First().Reference;
            int comma = reference.IndexOf(',');
            if (comma != 32 || reference.Length > 162 || group.Any(u => u.Reference != reference || !completed.Contains(u.Path)))
                continue;
            string name = reference.Substring(comma + 1);
            if (names[name].Any(id => id != group.Key) || QuestStoryCache.QuestGuid(name) != group.Key) continue;
            // Only the joined name is stored. Any valid split recreates the same GUID.
            for (int i = name.IndexOf('.'); i >= 0; i = name.IndexOf('.', i + 1))
            {
                string prefix = name.Substring(0, i), local = name.Substring(i + 1);
                if (!QuestStoryCache.ValidId(prefix) || !QuestStoryCache.ValidId(local)) continue;
                eligible.Add(group.Key, new ArchivedQuestReference(reference, name, prefix, local));
                break;
            }
        }
        return eligible;
    }

    private static bool HasOtherStoryReference(LegacyFabricRecovery.Node node, HashSet<LegacyFabricRecovery.Node> definitions,
                                              LegacyContentScan scan)
    {
        if (definitions.Contains(node)) return false;
        var text = node.Value as JSONStringValue;
        if (text != null)
        {
            string value = text.StringValue;
            Guid id;
            if (value.Length < 32 || !value.StartsWith("c0f0", StringComparison.OrdinalIgnoreCase) ||
                (value.Length > 32 && value[32] != ',') || !Guid.TryParseExact(value.Substring(0, 32), "N", out id))
                return false;
            // Stock GUIDs can start with c0f0 too, including Silk Flower C Pink.
            string guid = id.ToString("N");
            return !scan.IsKnown("Accessory", guid) && !scan.IsKnown("Fabric", guid) &&
                !scan.IsKnown("Pattern", guid) && !scan.IsKnown("Quest", guid);
        }
        return node.Children != null && node.Children.Any(child => HasOtherStoryReference(child, definitions, scan));
    }

    private ArchivedQuestReference(string reference, string name, string prefix, string local)
    {
        FullName = name;
        using (var sha = SHA256.Create())
            FolderName = "~dressmaker-recovery-" +
                BitConverter.ToString(sha.ComputeHash(Encoding.ASCII.GetBytes(reference))).Replace("-", "").ToLowerInvariant();
        // The loader requires a client and a delivery type even for archived-only
        // entries. Rose exists in both verified builds. A cache cannot offer quests.
        Manifest = "{\"id\":\"" + prefix + "\",\"name\":\"Dressmaker Save Recovery archives\",\"commissions\":[{\"id\":\"" +
            local + "\",\"name\":\"Recovered commission (" + name + ")\",\"client\":\"Rose\",\"delivery\":\"pigeon\",\"budget\":0," +
            "\"summary\":\"This is a historical entry. Rose stands in for the original client. Restore the story pack to see its original description.\"}]}\n";
    }
}

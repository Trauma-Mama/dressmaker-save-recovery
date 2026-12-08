using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Framework;

/// <summary>Repairs unavailable fabric references in a copy of a v1 Dressmaker save.</summary>
public static class LegacyFabricRecovery
{
    /// <summary>One typed fabric reference. Indices are zero-based save-array positions.</summary>
    public sealed class FabricUse
    {
        public string Guid { get; internal set; }
        public string Reference { get; internal set; }
        public bool Available { get; internal set; }
        // unlock, new, roll, panel, or swatch.
        public string Kind { get; internal set; }
        public string Path { get; internal set; }
        public int ItemIndex { get; internal set; }
        public string QuestCollection { get; internal set; }
        public int? QuestIndex { get; internal set; }
        public string QuestReference { get; internal set; }
        public int? CutoutIndex { get; internal set; }
        // Only owned rolls record a length. A missing length is unknown.
        public double? Meters { get; internal set; }
    }

    /// <summary>List every typed fabric occurrence without modifying the save.</summary>
    public static List<FabricUse> Analyze(string legacyText, Func<string, bool> isAvailableFabricGuid)
    {
        var recovery = new Recovery(legacyText, isAvailableFabricGuid, null);
        Visit(recovery, legacyText);
        return recovery.Uses;
    }

    /// <summary>Return distinct safe thumbnail filenames (without .png) from legacy quest records.</summary>
    public static List<string> ThumbnailGuids(string legacyText)
    {
        if (legacyText == null) throw new ArgumentNullException("legacyText");
        Node root = ParseLegacy(legacyText);
        var ids = new List<string>();
        var seen = new Dictionary<string, bool>(StringComparer.Ordinal);
        foreach (string key in new[] { "completedQuests", "activeCommissions" })
        {
            Each(root, key, "$", (quest, path, index) =>
            {
                Node field = quest.Field("thumbnailGuid", path);
                if (field == null || field.Value == null) return;
                var value = field.Value as JSONStringValue;
                if (value == null) throw new FormatException(path + ".thumbnailGuid: expected a string.");
                string text = value.StringValue;
                if (text == "" || text == "None") return;
                Guid guid;
                if (text.Length != 32 || !Guid.TryParseExact(text, "N", out guid))
                    throw new FormatException(path + ".thumbnailGuid: expected a 32-hex-digit thumbnail ID.");
                string id = guid.ToString("N");
                if (!seen.ContainsKey(id)) { seen.Add(id, true); ids.Add(id); }
            });
        }
        return ids;
    }

    /// <summary>Repair only explicitly selected GUIDs. Unselected unknowns stay intact.</summary>
    /// <param name="replacements">Unavailable source GUID to available replacement GUID,name.</param>
    public static string RepairSelected(string legacyText, Func<string, bool> isAvailableFabricGuid,
                                        IDictionary<string, string> replacements, out List<string> changes)
    {
        changes = new List<string>();
        if (replacements == null) throw new ArgumentNullException("replacements");
        if (isAvailableFabricGuid == null) throw new ArgumentNullException("isAvailableFabricGuid");
        var selected = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var pair in replacements)
        {
            string guid = FabricGuid(pair.Key, "selected fabric", false);
            if (pair.Key != guid || isAvailableFabricGuid(guid))
                throw new ArgumentException("Select an unavailable fabric by its exact lowercase GUID: " + pair.Key);
            ValidateFallback(pair.Value, isAvailableFabricGuid);
            selected.Add(guid, pair.Value);
        }
        var unused = new Dictionary<string, string>(selected, StringComparer.Ordinal);
        var recovery = new Recovery(legacyText, isAvailableFabricGuid, delegate(string guid)
        {
            string replacement;
            if (!selected.TryGetValue(guid, out replacement)) return null;
            unused.Remove(guid);
            return replacement;
        });
        Visit(recovery, legacyText);
        foreach (string guid in unused.Keys)
            throw new ArgumentException("Selected fabric is absent from this save: " + guid);
        string result = recovery.Apply();
        changes = recovery.Changes;
        return result;
    }

    /// <param name="isAvailableFabricGuid">A Fabric-only resolver accepting lowercase GUIDs.</param>
    public static string Repair(string legacyText, Func<string, bool> isAvailableFabricGuid,
                                string fallbackFabricRef, out List<string> changes)
    {
        changes = new List<string>();
        if (isAvailableFabricGuid == null) throw new ArgumentNullException("isAvailableFabricGuid");
        ValidateFallback(fallbackFabricRef, isAvailableFabricGuid);
        // The original hook only needs fabric IDs. Roll lengths and commission names
        // are used by the player's review screen.
        var recovery = new Recovery(legacyText, isAvailableFabricGuid, guid => fallbackFabricRef, false);
        Visit(recovery, legacyText);
        string result = recovery.Apply();
        changes = recovery.Changes;
        return result;
    }

    private static void ValidateFallback(string fallbackFabricRef, Func<string, bool> available)
    {
        if (!available(FabricGuid(fallbackFabricRef, "fallback fabric", true)))
            throw new ArgumentException("The fallback Fabric cannot be resolved.", "fallbackFabricRef");
    }

    internal static Node ParseLegacy(string legacyText)
    {
        Node root = Source.Parse(legacyText);
        Node format = root.Required("FILE_FORMAT", "$");
        var version = format.Value as JSONIntValue;
        if (version == null || version.IntValue != 1)
            throw new FormatException("Expected legacy FILE_FORMAT 1.");
        if (!(root.Required("gold", "$").Value is JSONIntValue))
            throw new FormatException("Expected integer gold in a legacy save.");
        if (root.Field("runId", "$") != null ||
            (root.Field("playerName", "$") == null && root.Field("unlockedFabrics", "$") == null &&
             root.Field("ownedFabricPieces", "$") == null))
            throw new FormatException("Expected the combined profile and run of a legacy save.");
        root.Required("completedQuests", "$").Array("$.completedQuests");
        root.Required("activeCommissions", "$").Array("$.activeCommissions");
        return root;
    }

    private static void Visit(Recovery recovery, string legacyText)
    {
        Node root = ParseLegacy(legacyText);
        recovery.Inventory(root, "unlockedFabrics", "unlock");
        recovery.Inventory(root, "newFabrics", "new");
        recovery.Inventory(root, "ownedFabricPieces", "roll");
        recovery.Quests(root.Required("completedQuests", "$"), "completedQuests");
        recovery.Quests(root.Required("activeCommissions", "$"), "activeCommissions");
        Each(root, "orphanedCutouts", "$", (dress, path, i) =>
             recovery.Dress(dress, path, null, i));
    }

    private static string FabricGuid(string reference, string path, bool requireName)
    {
        Guid id;
        if (reference == null || reference.Length < 32 ||
            !Guid.TryParseExact(reference.Substring(0, 32), "N", out id))
            throw new FormatException(path + ": expected a 32-hex-digit Fabric GUID.");
        string guid = id.ToString("N");
        if (!reference.StartsWith(guid, StringComparison.Ordinal))
            throw new FormatException(path + ": the game uses case-sensitive Fabric GUIDs; expected lowercase hex.");
        if (requireName || reference.Length != 32)
        {
            if (reference.Length <= 33 || reference[32] != ',' ||
                String.IsNullOrWhiteSpace(reference.Substring(33)) || reference.IndexOf('"') >= 0)
                throw new FormatException(path + ": expected a Fabric GUID followed by a comma and name.");
        }
        return guid;
    }

    internal static void Each(Node owner, string key, string path, Action<Node, string, int> visit)
    {
        Node array = owner.Field(key, path);
        if (array == null || array.Value == null) return;
        string arrayPath = path + "." + key;
        array.Array(arrayPath);
        for (int i = 0; i < array.Children.Count; i++)
            visit(array.Children[i], arrayPath + "[" + i + "]", i);
    }

    private sealed class Edit
    {
        public int Start, End;
        public string Replacement;
        public Edit(int start, int end, string replacement)
        {
            Start = start; End = end; Replacement = replacement;
        }
    }

    private sealed class Recovery
    {
        private readonly Func<string, bool> available;
        private readonly Func<string, string> chooseReplacement;
        private readonly string source;
        private readonly bool readUseDetails;
        private readonly List<Edit> edits = new List<Edit>();
        public readonly List<string> Changes = new List<string>();
        public readonly List<FabricUse> Uses = new List<FabricUse>();

        public Recovery(string source, Func<string, bool> available, Func<string, string> chooseReplacement,
                        bool readUseDetails = true)
        {
            if (source == null) throw new ArgumentNullException("legacyText");
            if (available == null) throw new ArgumentNullException("isAvailableFabricGuid");
            this.source = source;
            this.available = available;
            this.chooseReplacement = chooseReplacement;
            this.readUseDetails = readUseDetails;
        }

        private string RecordUse(Node fabric, FabricUse use)
        {
            if (fabric == null || fabric.Value == null) return null;
            var value = fabric.Value as JSONStringValue;
            if (value == null) throw new FormatException(use.Path + ": expected a Fabric reference.");
            use.Reference = value.StringValue;
            use.Guid = FabricGuid(use.Reference, use.Path, false);
            use.Available = available(use.Guid);
            if (chooseReplacement == null) Uses.Add(use);
            return use.Available || chooseReplacement == null ? null : chooseReplacement(use.Guid);
        }

        private double? RollLength(Node item, string path)
        {
            Node length = item.Field("length", path);
            if (length == null || length.Value == null) return null;
            double meters;
            if (!Double.TryParse(source.Substring(length.Start, length.End - length.Start),
                                 NumberStyles.Float, CultureInfo.InvariantCulture, out meters) ||
                Double.IsNaN(meters) || Double.IsInfinity(meters) || meters < 0)
                throw new FormatException(path + ".length: expected a nonnegative meter value.");
            return meters;
        }

        public void Inventory(Node root, string key, string kind)
        {
            Node array = root.Field(key, "$");
            if (array == null || array.Value == null) return;
            string path = "$." + key;
            array.Array(path);
            int firstRemoved = -1;
            for (int i = 0; i <= array.Children.Count; i++)
            {
                if (i < array.Children.Count)
                {
                    string itemPath = path + "[" + i + "]";
                    Node item = array.Children[i];
                    bool roll = kind == "roll";
                    Node fabric = roll ? item.Required("fabric", itemPath) : item;
                    var use = new FabricUse {
                        Path = roll ? itemPath + ".fabric" : itemPath, ItemIndex = i, Kind = kind,
                        Meters = roll && readUseDetails ? RollLength(item, itemPath) : null
                    };
                    if (RecordUse(fabric, use) != null)
                    {
                        Changes.Add(itemPath + ": removed " + use.Reference);
                        if (firstRemoved < 0) firstRemoved = i;
                        continue;
                    }
                }
                if (firstRemoved < 0) continue;
                // Remove the following comma when another item survives. At the end
                // of the array, remove the comma after the last surviving item.
                int start = array.Children[firstRemoved].Start;
                int end = array.Children[i - 1].End;
                if (i < array.Children.Count) end = array.Children[i].Start;
                else if (firstRemoved > 0) start = array.Children[firstRemoved - 1].End;
                edits.Add(new Edit(start, end, ""));
                firstRemoved = -1;
            }
        }

        public void Quests(Node array, string collection)
        {
            for (int i = 0; i < array.Children.Count; i++)
            {
                string itemPath = "$." + collection + "[" + i + "]";
                Node quest = array.Children[i];
                Node definition = readUseDetails ? quest.Field("questDefinition", itemPath) : null;
                var reference = definition == null ? null : definition.Value as JSONStringValue;
                if (definition != null && definition.Value != null && reference == null)
                    throw new FormatException(itemPath + ".questDefinition: expected a quest reference.");
                var context = new QuestContext {
                    Collection = collection, Index = i, Reference = reference == null ? null : reference.StringValue
                };
                Node dress = quest.Field("dress", itemPath);
                if (dress != null && dress.Value != null) Dress(dress, itemPath + ".dress", context, null);
                Each(quest, "sketchbookPlacements", itemPath, (item, path, index) =>
                     RepairFabricField(item, path, index, "swatch", context, null));
            }
        }

        public void Dress(Node dress, string path, QuestContext quest, int? cutoutIndex)
        {
            Each(dress, "panelStates", path, (item, itemPath, index) =>
                 RepairFabricField(item, itemPath, index, "panel", quest, cutoutIndex));
        }

        private void RepairFabricField(Node item, string path, int index, string kind, QuestContext quest,
                                      int? cutoutIndex)
        {
            Node fabric = item.Field("fabric", path);
            var use = new FabricUse {
                Path = path + ".fabric", ItemIndex = index, Kind = kind, CutoutIndex = cutoutIndex,
                QuestCollection = quest == null ? null : quest.Collection,
                QuestIndex = quest == null ? (int?)null : quest.Index,
                QuestReference = quest == null ? null : quest.Reference
            };
            string replacement = RecordUse(fabric, use);
            if (replacement == null) return;
            edits.Add(new Edit(fabric.Start, fabric.End, "\"" + replacement + "\""));
            Changes.Add(use.Path + ": replaced " + use.Reference + " with " + replacement);
        }

        public string Apply()
        {
            if (edits.Count == 0) return source;
            edits.Sort((a, b) => a.Start.CompareTo(b.Start));
            var result = new StringBuilder(source.Length);
            int offset = 0;
            foreach (Edit edit in edits)
            {
                if (edit.Start < offset) throw new InvalidOperationException("Overlapping save edits.");
                result.Append(source, offset, edit.Start - offset);
                result.Append(edit.Replacement);
                offset = edit.End;
            }
            result.Append(source, offset, source.Length - offset);
            string repaired = result.ToString();
            Source.Parse(repaired);
            return repaired;
        }
    }

    private sealed class QuestContext
    {
        public string Collection, Reference;
        public int Index;
    }

    // The Framework reader resolves string and number types. Keep each token's source
    // range alongside it so untouched floats, unknown fields and formatting remain exact.
    internal sealed class Node
    {
        public JSONValue Value;
        public int Start, End;
        public List<Node> Children;

        public Node Array(string path)
        {
            if (!(Value is JSONArrayValue)) throw new FormatException(path + ": expected an array.");
            return this;
        }

        public Node Field(string key, string path)
        {
            var obj = Value as JSONObject;
            if (obj == null) throw new FormatException(path + ": expected an object.");
            Node found = null;
            for (int i = 0; i < obj.Fields.Length; i++)
            {
                if (obj.Fields[i].Name != key) continue;
                if (found != null) throw new FormatException(path + "." + key + ": duplicate field.");
                found = Children[i];
            }
            return found;
        }

        public Node Required(string key, string path)
        {
            Node found = Field(key, path);
            if (found == null) throw new FormatException(path + "." + key + ": required field is missing.");
            return found;
        }
    }

    private sealed class Source
    {
        private readonly string text;
        private int pos;

        private Source(string text) { this.text = text; }

        public static Node Parse(string text)
        {
            var reader = new Source(text);
            if (text.Length > 0 && text[0] == '\uFEFF') reader.pos++;
            reader.Space();
            int start = reader.pos;
            if (start == text.Length || text[start] != '{') throw reader.Invalid();
            int end = reader.FindObjectEnd();
            Node root = reader.Read(new JSONObject(text.Substring(start, end - start)));
            reader.Space();
            if (reader.pos != text.Length) throw reader.Invalid();
            return root;
        }

        private int FindObjectEnd()
        {
            // Check the nesting limit before calling the game's recursive parser.
            // Give it only the first object so we can report trailing data ourselves.
            var closing = new char[128];
            int depth = 0;
            for (int i = pos; i < text.Length; i++)
            {
                switch (text[i])
                {
                    case '"':
                        // The next quote ends the string even if a backslash precedes it.
                        i = text.IndexOf('"', i + 1);
                        if (i < 0) throw Invalid(text.Length);
                        break;
                    case '{':
                    case '[':
                        if (depth == closing.Length) throw Invalid(i);
                        closing[depth++] = text[i] == '{' ? '}' : ']';
                        break;
                    case '}':
                    case ']':
                        if (text[i] != closing[depth - 1]) throw Invalid(i);
                        if (--depth == 0) return i + 1;
                        break;
                }
            }
            throw Invalid(text.Length);
        }

        private FormatException Invalid(int? offset = null)
        {
            return new FormatException("Malformed or ambiguous legacy save near offset " + (offset ?? pos) + ".");
        }

        private void Space()
        {
            while (pos < text.Length && Char.IsWhiteSpace(text[pos])) pos++;
        }

        private void Expect(char wanted)
        {
            Space();
            if (pos >= text.Length || text[pos] != wanted) throw Invalid();
            pos++;
        }

        private string StringToken()
        {
            Expect('"');
            int start = pos;
            // Dressmaker reads backslashes literally, including at the end of strings.
            pos = text.IndexOf('"', start);
            if (pos < 0) throw Invalid();
            return text.Substring(start, pos++ - start);
        }

        private Node Read(JSONValue value)
        {
            Space();
            var node = new Node { Start = pos, Value = value };
            var obj = value as JSONObject;
            var array = value as JSONArrayValue;
            var str = value as JSONStringValue;
            if (obj != null)
            {
                Expect('{');
                node.Children = new List<Node>(obj.Fields.Length);
                foreach (JSONField field in obj.Fields)
                {
                    if (node.Children.Count > 0) Expect(',');
                    if (StringToken() != field.Name) throw Invalid();
                    Expect(':');
                    node.Children.Add(Read(field.JSONValue));
                }
                Expect('}');
            }
            else if (array != null)
            {
                Expect('[');
                node.Children = new List<Node>(array.Length);
                foreach (JSONValue element in array.Elements)
                {
                    if (node.Children.Count > 0) Expect(',');
                    node.Children.Add(Read(element));
                }
                Expect(']');
            }
            else if (str != null)
            {
                if (StringToken() != str.StringValue) throw Invalid();
            }
            else
            {
                while (pos < text.Length && !Char.IsWhiteSpace(text[pos]) &&
                       text[pos] != ',' && text[pos] != ']' && text[pos] != '}') pos++;
                if (pos == node.Start) throw Invalid();
                if (value == null && text.Substring(node.Start, pos - node.Start) != "null")
                    throw Invalid();
            }
            node.End = pos;
            return node;
        }
    }
}

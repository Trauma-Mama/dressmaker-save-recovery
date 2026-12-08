using System;
using System.Collections.Generic;
using System.Text;
using Framework;

/// <summary>Repairs unavailable fabric references in a copy of a v1 Dressmaker save.</summary>
public static class LegacyFabricRecovery
{
    /// <param name="isAvailableFabricGuid">A Fabric-only resolver accepting lowercase GUIDs.</param>
    public static string Repair(string legacyText, Func<string, bool> isAvailableFabricGuid,
                                string fallbackFabricRef, out List<string> changes)
    {
        changes = new List<string>();
        if (legacyText == null) throw new ArgumentNullException("legacyText");
        if (isAvailableFabricGuid == null) throw new ArgumentNullException("isAvailableFabricGuid");
        string fallbackGuid = FabricGuid(fallbackFabricRef, "fallback fabric", true);
        if (!isAvailableFabricGuid(fallbackGuid))
            throw new ArgumentException("The fallback Fabric cannot be resolved.", "fallbackFabricRef");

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
        Node completed = root.Required("completedQuests", "$").Array("$.completedQuests");
        Node active = root.Required("activeCommissions", "$").Array("$.activeCommissions");

        var recovery = new Recovery(isAvailableFabricGuid, fallbackFabricRef);
        recovery.Inventory(root, "unlockedFabrics", false);
        recovery.Inventory(root, "newFabrics", false);
        recovery.Inventory(root, "ownedFabricPieces", true);
        recovery.Quests(completed, "$.completedQuests");
        recovery.Quests(active, "$.activeCommissions");
        Each(root, "orphanedCutouts", "$", recovery.Dress);
        string result = recovery.Apply(legacyText);
        changes = recovery.Changes;
        return result;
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

    private static void Each(Node owner, string key, string path, Action<Node, string> visit)
    {
        Node array = owner.Field(key, path);
        if (array == null || array.Value == null) return;
        string arrayPath = path + "." + key;
        array.Array(arrayPath);
        for (int i = 0; i < array.Children.Count; i++)
            visit(array.Children[i], arrayPath + "[" + i + "]");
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
        private readonly string fallback;
        private readonly List<Edit> edits = new List<Edit>();
        public readonly List<string> Changes = new List<string>();

        public Recovery(Func<string, bool> available, string fallback)
        {
            this.available = available;
            this.fallback = fallback;
        }

        private string Missing(Node fabric, string path)
        {
            if (fabric == null || fabric.Value == null) return null;
            var value = fabric.Value as JSONStringValue;
            if (value == null) throw new FormatException(path + ": expected a Fabric reference.");
            string reference = value.StringValue;
            return available(FabricGuid(reference, path, false)) ? null : reference;
        }

        public void Inventory(Node root, string key, bool pieces)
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
                    Node fabric = pieces ? item.Required("fabric", itemPath) : item;
                    string missing = Missing(fabric, pieces ? itemPath + ".fabric" : itemPath);
                    if (missing != null)
                    {
                        Changes.Add(itemPath + ": removed " + missing);
                        if (firstRemoved < 0) firstRemoved = i;
                        continue;
                    }
                }
                if (firstRemoved < 0) continue;
                // Include exactly one adjacent comma for each removed element.
                int start = array.Children[firstRemoved].Start;
                int end = array.Children[i - 1].End;
                if (i < array.Children.Count) end = array.Children[i].Start;
                else if (firstRemoved > 0) start = array.Children[firstRemoved - 1].End;
                edits.Add(new Edit(start, end, ""));
                firstRemoved = -1;
            }
        }

        public void Quests(Node array, string path)
        {
            for (int i = 0; i < array.Children.Count; i++)
            {
                string itemPath = path + "[" + i + "]";
                Node quest = array.Children[i];
                Node dress = quest.Field("dress", itemPath);
                if (dress != null && dress.Value != null) Dress(dress, itemPath + ".dress");
                Each(quest, "sketchbookPlacements", itemPath, RepairFabricField);
            }
        }

        public void Dress(Node dress, string path)
        {
            Each(dress, "panelStates", path, RepairFabricField);
        }

        private void RepairFabricField(Node item, string path)
        {
            Node fabric = item.Field("fabric", path);
            string missing = Missing(fabric, path + ".fabric");
            if (missing == null) return;
            edits.Add(new Edit(fabric.Start, fabric.End, "\"" + fallback + "\""));
            Changes.Add(path + ".fabric: replaced " + missing + " with " + fallback);
        }

        public string Apply(string source)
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

    // The Framework reader resolves string and number types. Keep each token's source
    // range alongside it so untouched floats, unknown fields and formatting remain exact.
    private sealed class Node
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
            // Bound recursion before entering the Framework's own recursive parser.
            int depth = 0;
            bool quoted = false;
            for (int i = start; i < text.Length; i++)
            {
                char c = text[i];
                if (c == '"') quoted = !quoted;
                else if (!quoted && (c == '{' || c == '[')) depth++;
                else if (!quoted && (c == '}' || c == ']')) depth--;
                if (depth < 0 || depth > 128) throw reader.Invalid();
            }
            if (depth != 0 || quoted) throw reader.Invalid();
            Node root = reader.Read(new JSONObject(text.Substring(start).TrimEnd((char[])null)));
            reader.Space();
            if (reader.pos != text.Length) throw reader.Invalid();
            return root;
        }

        private FormatException Invalid()
        {
            return new FormatException("Malformed or ambiguous legacy save near offset " + pos + ".");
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

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization.Json;
using System.Security;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

internal sealed class QuestStoryCache
{
    internal sealed class Match
    {
        internal string PackId, ManifestPath;
    }

    private readonly string root;
    private const int MaxManifestBytes = 4 * 1024 * 1024; // StoryPackCache.Store's limit
    private const int MaxReviewBytes = 16 * 1024 * 1024;
    private int bytesRead;
    private readonly Dictionary<string, Dictionary<string, bool>> packs =
        new Dictionary<string, Dictionary<string, bool>>(StringComparer.Ordinal);
    private static readonly Dictionary<string, bool> Missing = new Dictionary<string, bool>();

    internal QuestStoryCache(string gameRoot)
    {
        root = Path.Combine(gameRoot, "BepInEx", "config", "DressmakerMods", "story-cache");
    }

    internal Match Find(string savedGuid, string savedName)
    {
        if (String.IsNullOrEmpty(savedName) || savedName.Length > 129 ||
            savedGuid != QuestGuid(savedName)) return null;

        Match found = null;
        // Both the pack ID and the commission ID may contain periods.
        for (int i = savedName.IndexOf('.'); i >= 0; i = savedName.IndexOf('.', i + 1))
        {
            string packId = savedName.Substring(0, i);
            string localId = savedName.Substring(i + 1);
            if (!ValidId(packId) || !ValidId(localId)) continue;
            string manifest = Path.Combine(root, packId, "mod.json");
            Dictionary<string, bool> commissions;
            if (!packs.TryGetValue(packId, out commissions))
            {
                if (packs.Count >= 256) return null;
                commissions = ReadPack(packId, manifest);
                packs.Add(packId, commissions);
            }
            if (commissions == null) return null;
            bool uniqueAndComplete;
            if (!commissions.TryGetValue(localId, out uniqueAndComplete)) continue;
            if (!uniqueAndComplete) return null;
            if (found != null) return null;
            found = new Match { PackId = packId, ManifestPath = manifest };
        }
        return found;
    }

    // Yuuma's StoryAssetRegistry.Register uses this identity in both tested loaders.
    internal static string QuestGuid(string fullName)
    {
        using (var hash = SHA256.Create())
        {
            byte[] digest = hash.ComputeHash(Encoding.UTF8.GetBytes("dressmaker-story:QuestDefinition:" + fullName));
            return "c0f0" + BitConverter.ToString(digest, 0, 14).Replace("-", "").ToLowerInvariant();
        }
    }

    internal static bool ValidId(string id)
    {
        return id.Length > 0 && id.Length <= 64 && !id.EndsWith(".", StringComparison.Ordinal) &&
            Regex.IsMatch(id, @"\A[A-Za-z0-9._-]+\z") && Regex.IsMatch(id, "[A-Za-z0-9]") &&
            !Regex.IsMatch(id, @"\A(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(\.|$)",
                           RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
    }

    private static string StringField(XElement obj, string key)
    {
        var fields = obj.Elements(key).Take(2).ToArray();
        return fields.Length == 1 && (string)fields[0].Attribute("type") == "string" ? fields[0].Value : null;
    }

    private Dictionary<string, bool> ReadPack(string packId, string manifest)
    {
        try
        {
            using (var file = RecoveryFiles.OpenPackFile(manifest))
            {
                if (file == null) return Missing;
                if (!String.Equals(WindowsPath.FinalPath(file.SafeFileHandle), WindowsPath.FullPath(manifest),
                                   StringComparison.OrdinalIgnoreCase) ||
                    file.Length > MaxManifestBytes || bytesRead + file.Length > MaxReviewBytes)
                    return null;
                bytesRead += (int)file.Length;
                byte[] contents = new BinaryReader(file).ReadBytes((int)file.Length);
                int start = contents.Length >= 3 && contents[0] == 0xef && contents[1] == 0xbb &&
                            contents[2] == 0xbf ? 3 : 0;
                if (!IsSingleObject(contents, start)) return null;
                XElement data;
                using (var json = JsonReaderWriterFactory.CreateJsonReader(contents, start, contents.Length - start,
                                                                            new XmlDictionaryReaderQuotas()))
                    data = XElement.Load(json);
                if (StringField(data, "id") != packId) return null;
                var lists = data.Elements("commissions").Take(2).ToArray();
                if (lists.Length == 0) return Missing;
                if (lists.Length != 1 || (string)lists[0].Attribute("type") != "array") return null;

                var ids = new Dictionary<string, bool>(StringComparer.Ordinal);
                foreach (var commission in lists[0].Elements("item"))
                {
                    var keys = commission.Elements("id").ToArray();
                    bool complete = keys.Length == 1 && !String.IsNullOrWhiteSpace(StringField(commission, "name")) &&
                                    !String.IsNullOrWhiteSpace(StringField(commission, "client"));
                    foreach (var key in keys)
                    {
                        if ((string)key.Attribute("type") != "string" || !ValidId(key.Value)) continue;
                        // One unfinished or repeated commission shouldn't hide its neighbors.
                        ids[key.Value] = complete && !ids.ContainsKey(key.Value);
                    }
                }
                return ids;
            }
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
        catch (SecurityException) { return null; }
        catch (XmlException) { return null; }
    }

    // The framework reader stops at the first JSON object, even with trailing data.
    private static bool IsSingleObject(byte[] bytes, int start)
    {
        int depth = 0;
        bool quoted = false, done = false;
        for (int i = start; i < bytes.Length; i++)
        {
            byte c = bytes[i];
            if (quoted)
            {
                if (c == '\\') i++;
                else if (c == '"') quoted = false;
            }
            else if (c == ' ' || c == '\r' || c == '\n' || c == '\t') continue;
            else if (done || (depth == 0 && c != '{')) return false;
            else if (c == '"') quoted = true;
            else if (c == '{') depth++;
            else if (c == '}') done = --depth == 0;
        }
        return done;
    }
}

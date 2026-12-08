using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;

/// <summary>Verified stock Fabric identities from a supported Windows game installation.</summary>
public sealed class WindowsCatalog
{
    public int BuildId { get; private set; }
    public string GameRoot { get; private set; }
    public string ManagedDirectory { get; private set; }
    public Dictionary<string, string> Fabrics { get; private set; }

    internal sealed class Build
    {
        internal readonly int Id, CodeSize, ResourcesSize;
        internal readonly string ScriptsHash, CodeHash, ResourcesHash;
        internal readonly int[] NameOffsets;

        internal Build(int id, string scriptsHash, int codeSize, string codeHash,
            int resourcesSize, string resourcesHash, int[] nameOffsets)
        {
            Id = id;
            ScriptsHash = scriptsHash;
            CodeSize = codeSize;
            CodeHash = codeHash;
            ResourcesSize = resourcesSize;
            ResourcesHash = resourcesHash;
            NameOffsets = nameOffsets;
        }
    }

    private WindowsCatalog() { }

    /// <summary>Identify the exact game, parser and assets without executing any game code.</summary>
    public static WindowsCatalog Load(string gameRoot)
    {
        if (String.IsNullOrWhiteSpace(gameRoot)) throw new ArgumentException("Choose the Dressmaker game folder.", "gameRoot");
        string root = Path.GetFullPath(gameRoot);
        string data = Path.Combine(root, "Dressmaker_Data");
        string managed = Path.Combine(data, "Managed");
        Build build = null;
        using (var scripts = File.OpenRead(Path.Combine(data, "globalgamemanagers.assets")))
        {
            string digest = Hash(scripts, WindowsCatalogIndex.ScriptsSize);
            foreach (Build known in WindowsCatalogIndex.Builds)
                if (digest == known.ScriptsHash) build = known;
            if (build == null) throw UnknownFile(scripts);
        }
        using (var code = File.OpenRead(Path.Combine(managed, "Assembly-CSharp.dll")))
            Verify(code, build.CodeSize, build.CodeHash);
        using (var framework = File.OpenRead(Path.Combine(managed, "Framework.dll")))
            Verify(framework, WindowsCatalogIndex.FrameworkSize, WindowsCatalogIndex.FrameworkHash);

        var fabrics = new Dictionary<string, string>(StringComparer.Ordinal);
        using (var file = File.OpenRead(Path.Combine(data, "resources.assets")))
        using (var reader = new BinaryReader(file, new UTF8Encoding(false, true)))
        {
            Verify(file, build.ResourcesSize, build.ResourcesHash);
            // These offsets were derived by following m_Script to Fabric in Assembly-CSharp.
            // The file hash covers both those type records and the referenced byte ranges.
            foreach (int nameOffset in build.NameOffsets)
            {
                file.Position = nameOffset;
                string name = ReadUnityString(reader);
                string guid = ReadUnityString(reader);
                if (name.Length == 0 || !IsGuid(guid) || fabrics.ContainsKey(guid))
                    throw new InvalidDataException("Invalid stock fabric identity in the verified catalog.");
                fabrics.Add(guid, name);
            }
        }
        if (fabrics.Count != 670) throw new InvalidDataException("Expected 670 verified stock fabrics.");
        return new WindowsCatalog { BuildId = build.Id, GameRoot = root, ManagedDirectory = managed, Fabrics = fabrics };
    }

    private static string ReadUnityString(BinaryReader reader)
    {
        int length = reader.ReadInt32();
        var stream = reader.BaseStream;
        if (length < 0 || length > 65536 || length > stream.Length - stream.Position)
            throw new InvalidDataException("Invalid stock fabric string length.");
        byte[] bytes = reader.ReadBytes(length);
        if (bytes.Length != length) throw new EndOfStreamException();
        stream.Position = (stream.Position + 3) & ~3L;
        return Utf8.GetString(bytes);
    }

    private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);

    private static bool IsGuid(string text)
    {
        if (text.Length != 32) return false;
        foreach (char c in text)
            if (!(c >= '0' && c <= '9') && !(c >= 'a' && c <= 'f')) return false;
        return true;
    }

    private static InvalidDataException UnknownFile(FileStream stream)
    {
        return new InvalidDataException(Path.GetFileName(stream.Name) + " does not match a supported Windows Dressmaker build.");
    }

    private static string Hash(FileStream stream, int expectedSize)
    {
        if (stream.Length != expectedSize) throw UnknownFile(stream);
        using (var sha = SHA256.Create())
            return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
    }

    private static void Verify(FileStream stream, int size, string hash)
    {
        if (Hash(stream, size) != hash) throw UnknownFile(stream);
    }
}

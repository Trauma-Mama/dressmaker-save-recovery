using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;

/// <summary>Stock save references from a verified Windows game installation.</summary>
public sealed class WindowsCatalog
{
    public int BuildId { get; private set; }
    public string GameRoot { get; private set; }
    public string ManagedDirectory { get; private set; }
    public Dictionary<string, string> Fabrics { get; private set; }
    private readonly Dictionary<string, Dictionary<string, string>> stock =
        new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);

    public bool ContainsContent(string category, string guid)
    {
        Dictionary<string, string> items;
        return stock.TryGetValue(category, out items) && items.ContainsKey(guid);
    }
    private readonly Dictionary<string, byte[]> readerImages =
        new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);

    internal sealed class Build
    {
        internal readonly int Id, CodeSize, ResourcesSize;
        internal readonly string ScriptsHash, CodeHash, ResourcesHash;
        internal readonly int[] FabricOffsets, PatternOffsets, AccessoryOffsets, QuestOffsets;

        internal Build(int id, string scriptsHash, int codeSize, string codeHash,
            int resourcesSize, string resourcesHash, int[] fabrics, int[] patterns,
            int[] accessories, int[] quests)
        {
            Id = id;
            ScriptsHash = scriptsHash;
            CodeSize = codeSize;
            CodeHash = codeHash;
            ResourcesSize = resourcesSize;
            ResourcesHash = resourcesHash;
            FabricOffsets = fabrics;
            PatternOffsets = patterns;
            AccessoryOffsets = accessories;
            QuestOffsets = quests;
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
        var catalog = new WindowsCatalog { BuildId = build.Id, GameRoot = root, ManagedDirectory = managed };
        catalog.ReadReaderImage("Framework", WindowsCatalogIndex.FrameworkSize, WindowsCatalogIndex.FrameworkHash);
        catalog.ReadReaderImage("netstandard", 90112, "6ae62e082dc494a2433984177f60ca4db5fae69b1f360a8b33754172b310b8c5");
        catalog.ReadReaderImage("UnityEngine.CoreModule", 1985960, "87c477b3cc51be64d1491234c5d508ed740d6b38a4e3652c5d093cf048b779b5");

        using (var file = File.OpenRead(Path.Combine(data, "resources.assets")))
        using (var reader = new BinaryReader(file, new UTF8Encoding(false, true)))
        {
            Verify(file, build.ResourcesSize, build.ResourcesHash);
            catalog.ReadCategory(reader, "Fabric", build.FabricOffsets);
            catalog.ReadCategory(reader, "Pattern", build.PatternOffsets);
            catalog.ReadCategory(reader, "Accessory", build.AccessoryOffsets);
            catalog.ReadCategory(reader, "Quest", build.QuestOffsets);
        }
        catalog.Fabrics = catalog.stock["Fabric"];
        return catalog;
    }

    private void ReadCategory(BinaryReader reader, string category, int[] offsets)
    {
        var items = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (int offset in offsets)
        {
            reader.BaseStream.Position = offset;
            string name = ReadUnityString(reader);
            string guid = ReadUnityString(reader);
            if (name.Length == 0 || !IsGuid(guid) || items.ContainsKey(guid))
                throw new InvalidDataException("Invalid stock " + category + " identity in the verified catalog.");
            items.Add(guid, name);
        }
        stock.Add(category, items);
    }

    private void ReadReaderImage(string name, int size, string expectedHash)
    {
        using (var file = File.OpenRead(Path.Combine(ManagedDirectory, name + ".dll")))
        using (var reader = new BinaryReader(file))
        {
            if (file.Length != size) throw UnknownFile(file);
            byte[] image = reader.ReadBytes(size);
            using (var buffer = new MemoryStream(image, false))
                if (image.Length != size || Sha256(buffer) != expectedHash) throw UnknownFile(file);
            readerImages.Add(name, image);
        }
    }

    internal byte[] GetReaderImage(string name)
    {
        byte[] image;
        return readerImages.TryGetValue(name, out image) ? image : null;
    }

    private static string ReadUnityString(BinaryReader reader)
    {
        int length = reader.ReadInt32();
        var stream = reader.BaseStream;
        if (length < 0 || length > 65536 || length > stream.Length - stream.Position)
            throw new InvalidDataException("Invalid stock asset string length.");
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
        return Sha256(stream);
    }

    private static string Sha256(Stream stream)
    {
        using (var sha = SHA256.Create())
            return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
    }

    private static void Verify(FileStream stream, int size, string hash)
    {
        if (Hash(stream, size) != hash) throw UnknownFile(stream);
    }
}

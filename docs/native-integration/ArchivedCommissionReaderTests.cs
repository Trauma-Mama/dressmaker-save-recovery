using System;
using System.Collections.Generic;
using DressmakerSaveRecovery.Integration;

internal static class ArchivedCommissionReaderTests
{
    private const string Key = "c0f0a1d98b3c112a701dc21b9548a4b1";
    private const string Reference = Key + ",example.story-starter.rose_daywear";

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static int Main()
    {
        var registry = new Dictionary<Guid, string>();
        Func<Guid, string> find = delegate(Guid id)
        {
            string definition;
            return registry.TryGetValue(id, out definition) ? definition : null;
        };

        foreach (string outcome in new[] { "Failed,1", "Succeeded,2", "Excelled,3" })
        {
            var archived = ArchivedCommissionReader.Read(Reference, true, outcome, "Daywear", "Rose", find);
            Check(archived.State == CommissionReferenceState.Historical && archived.Definition == null,
                "An archived commission with a missing pack must stay in history.");
            Check(archived.SavedReference == Reference && archived.SavedOutcome == outcome,
                "The saved reference or outcome changed.");
            Check(archived.ArchiveTitle == "Daywear" && archived.ArchiveClient == "Rose", "Saved labels were lost.");
        }

        var bare = ArchivedCommissionReader.Read(Key, true, "Succeeded,2", null, null, find);
        Check(bare.State == CommissionReferenceState.Historical && bare.SavedReference == Key,
            "An unnamed, valid native GUID should retain its identity.");
        Check(bare.ArchiveTitle == "Archived commission" && bare.ArchiveClient == "Unknown client",
            "A missing title or client needs a neutral display label.");

        var active = ArchivedCommissionReader.Read(Reference, false, "Succeeded,2", null, null, find);
        var unknown = ArchivedCommissionReader.Read(Reference, true, "Unrecognized,5", null, null, find);
        Check(active.State == CommissionReferenceState.NeedsPack && unknown.State == CommissionReferenceState.NeedsPack,
            "An active commission or unknown outcome must wait for the real definition.");
        Check(active.Definition == null && active.ArchiveClient == null, "Active content acquired a replacement client.");

        foreach (string invalid in new[] { null, "", "bad,rose", Guid.Empty.ToString("N"), Key + ", " })
        {
            var result = ArchivedCommissionReader.Read<string>(invalid, true, "Succeeded,2", null, null,
                delegate { throw new InvalidOperationException("Tried to resolve an invalid GUID."); });
            Check(result.State == CommissionReferenceState.InvalidReference && result.SavedReference == invalid,
                "Malformed input should be preserved for the host's recovery path.");
        }

        registry.Add(Guid.ParseExact(Key, "N"), "Definition supplied by the restored pack");
        var restored = ArchivedCommissionReader.Read(Reference, true, "Succeeded,2", "Old title", "Old client", find);
        Check(restored.State == CommissionReferenceState.Resolved && restored.Definition == registry[Guid.ParseExact(Key, "N")],
            "Restoring the original pack must restore the real definition.");
        Check(restored.ArchiveTitle == null && restored.ArchiveClient == null && restored.SavedReference == Reference,
            "Restored content should use the live definition and retain the saved identity.");
        Console.WriteLine("Archived commission reader checks passed.");
        return 0;
    }
}

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using BepInEx;
using DressmakerMods;

// Install only in an isolated test copy. Each file records what the loader exposed
// at that moment. A described item can still represent a missing pack's fallback.
[BepInPlugin("dressmaker.recovery.registryevidence", "Fabric Registry Evidence", "1.0.0")]
[BepInDependency("yuu.dressmaker.mods", "0.7.10")]
public sealed class FabricRegistryEvidence : BaseUnityPlugin
{
    private ModContext owner;
    private readonly string session = Guid.NewGuid().ToString("N");
    private int sequence;

    private void Awake()
    {
        owner = ModLoaderApi.Register(this);
        // Record even an early load that starts before FabricModApi can enumerate.
        // The comparator requires a clean startup with ContentReady preceding these events.
        ModLifecycleApi.Subscribe(owner, ModLifecycleEvent.SaveLoading,
            delegate(ModLifecycleContext e) { Logger.LogInfo("SaveLoading observed in registry session " + session); });
        ModLifecycleApi.Subscribe(owner, ModLifecycleEvent.SaveLoaded,
            delegate(ModLifecycleContext e) { Capture("SaveLoaded"); });
        ModLifecycleApi.Subscribe(owner, ModLifecycleEvent.AfterSave,
            delegate(ModLifecycleContext e) { Capture("AfterSave"); });
        ModLifecycleApi.WhenContentReady(owner, delegate { Capture("ContentReady"); });
    }

    private void OnDestroy()
    {
        if (owner != null) owner.Dispose();
    }

    private static string Field(string value)
    {
        return (value ?? "").Replace("\\", "\\\\").Replace("\t", "\\t")
            .Replace("\r", "\\r").Replace("\n", "\\n");
    }

    private void Capture(string phase)
    {
        try
        {
            if (!FabricModApi.IsReady) return;
            var rows = new List<string>();
            foreach (Fabric fabric in FabricModApi.GetFabrics())
            {
                if (fabric == null) continue;
                ModContentInfo record = ModContentApi.Describe(fabric);
                rows.Add(string.Join("\t", new string[] {
                    Field(fabric.GUID), Field(fabric.name),
                    record == null ? "false" : "true",
                    Field(record == null ? "" : record.ModId),
                    Field(record == null ? "" : record.Guid),
                    Field(record == null ? "" : record.Name),
                    Field(record == null ? "" : record.Kind),
                    record == null ? "" : (record.RequiresPlugin ? "true" : "false")
                }));
            }
            rows.Sort(StringComparer.Ordinal);
            string directory = Path.Combine(Paths.BepInExRootPath, "FabricRegistryEvidence");
            Directory.CreateDirectory(directory);
            string filename = string.Format(CultureInfo.InvariantCulture,
                "{0}-{1:D4}-{2}.tsv", session, ++sequence, phase);
            string path = Path.Combine(directory, filename);
            using (var f = new FileStream(path + ".partial", FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var output = new StreamWriter(f, new UTF8Encoding(false)))
            {
                output.WriteLine("objectGuid\tobjectName\tdescribed\townerId\trecordGuid\trecordName\tkind\trequiresPlugin");
                foreach (string row in rows) output.WriteLine(row);
            }
            File.Move(path + ".partial", path);
            Logger.LogInfo("Captured " + rows.Count + " fabric registry entries in " + filename);
        }
        catch (Exception error)
        {
            Logger.LogError("Could not record fabric registry at " + phase + ": " + error);
        }
    }
}

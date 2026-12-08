// Test fixture for the semistable Windows build. Compile only for the disposable
// DressmakerTest profile. The legacy game's own writer creates the two-pack save.
using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using BepInEx;
using DressmakerMods;
using Framework;
using UnityEngine;

[BepInPlugin("community.dressmaker.legacyfixture", "Legacy two-pack test fixture", "1.0.0")]
[BepInDependency("yuu.dressmaker.mods", "0.7.10")]
public sealed class LegacyFixture : BaseUnityPlugin
{
    private ModContext mod;

    private void Awake()
    {
        if (!String.Equals(Environment.UserName, "DressmakerTest", StringComparison.OrdinalIgnoreCase))
            return;
        mod = ModLoaderApi.Register(this);
        ModLifecycleApi.WhenContentReady(mod, MakeFixture);
    }

    private void OnDestroy()
    {
        if (mod != null) mod.Dispose();
    }

    private static Fabric Registered(string owner, string localId)
    {
        string name = owner + "." + localId;
        Fabric fabric = ScriptableEnum.GetValues<Fabric>().Single(item => item.name == name);
        var info = ModContentApi.Describe(fabric);
        if (info == null || info.ModId != owner || info.Guid != fabric.GUID || info.Name != name)
            throw new InvalidDataException("Fabric did not register under its expected owner: " + name);
        return fabric;
    }

    private void MakeFixture()
    {
        string root = Application.persistentDataPath;
        string expected = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                                       @"AppData\LocalLow\Cozy Lives\Dressmaker");
        if (!String.Equals(Path.GetFullPath(root), Path.GetFullPath(expected), StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Unexpected Windows save root: " + root);
        string marker = Path.Combine(root, "create-two-pack-fixture.once");
        if (!File.Exists(marker)) return;
        string primary = Path.Combine(root, "player.json");
        using (var hash = SHA256.Create())
        using (var file = File.OpenRead(primary))
        {
            string actual = BitConverter.ToString(hash.ComputeHash(file)).Replace("-", "");
            if (!String.Equals(actual, File.ReadAllText(marker).Trim(), StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Seed differs from the checksum authorized for this run");
        }
        if (PlayerProgress.CurrentSlot != 0) throw new InvalidOperationException("Expected first test slot");
        var pink = Registered("pink-christmas-1.0.0", "checkered-christmas-trees-cotton");
        var nyan = Registered("nyanpixelspace", "nyan-pixel-space-large-cotton");
        // Load the seed through the native legacy loader and its mod lifecycle.
        var progress = PlayerProgress.Load();
        var quest = progress.completedQuests.Single();
        var panels = quest.dress.panelStates;
        var swatch = quest.sketchbookPlacements.Single(p => p.fabric != null);
        if (panels.Count < 8 || !quest.dress.finished)
            throw new InvalidDataException("Expected a finished multi-panel dress in the seed");
        // Save one intentional fixture once. Any failure after this point needs
        // a fresh copy of the original seed before the test is run again.
        File.Move(marker, marker + ".used");
        AddRoll(progress, pink, 4.25f);
        AddRoll(progress, nyan, 7.5f);
        panels[0].fabric = pink;
        panels[1].fabric = pink;
        foreach (var panel in panels.Skip(panels.Count - 4)) panel.fabric = nyan;
        swatch.fabric = pink;
        quest.sketchbookPlacements.Add(new SketchbookFabricPlacement {
            fabric = nyan, pos = swatch.pos + new Vector3(90f, 0f, 0f), rot = swatch.rot
        });
        PlayerProgress.Save(progress);
        Logger.LogInfo("Native legacy fixture saved. Pink " + pink.GUID + " (4.25 m); Nyan " + nyan.GUID
            + " (7.5 m); gold " + progress.gold + "; outcome " + quest.outcome);
    }

    private static void AddRoll(PlayerProgress progress, Fabric fabric, float meters)
    {
        if (!progress.unlockedFabrics.Contains(fabric)) progress.unlockedFabrics.Add(fabric);
        if (!progress.newFabrics.Contains(fabric)) progress.newFabrics.Add(fabric);
        progress.ownedFabricPieces.Add(new FabricPiece { fabric = fabric, length = meters });
    }
}

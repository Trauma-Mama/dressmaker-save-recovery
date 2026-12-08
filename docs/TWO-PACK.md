# Windows two-pack validation

The original [beta experiment](BETA-TEST.md) exercised a fictional missing fabric. This experiment asks whether a dress with two independently registered custom fabrics keeps the surviving pack's material and roll after recovery.

## Original garment and controls

The Windows legacy fixture uses Yuuma's loader 0.7.10 on semistable build 26043449. The two archives supplied for the experiment contain ranchdepressing's Pink Christmas and spacelasercat's Nyanpixelspace Complete. Record the archive digests, internal pack versions and IDs separately from Nexus file labels. The complete Nyanpixelspace archive includes the cotton used here.

The [fixture creator](../tools/test-only/LegacyFixture.cs) runs in the dedicated Windows test profile with a checksum-authorized copy of a legacy commission. It takes two registered Fabric objects, gives the completed dress two pink bodice panels and four Nyan panels, and places one swatch of each in the sketchbook. It adds 4.25 m of the pink cotton and 7.5 m of the Nyan cotton. The legacy game writes the result through its normal save method. This is a controlled in-engine setup. The inputs, mod archives, loader sidecars, screenshots and account-specific files stay in the private evidence folder.

Before starting another build, archive the old save with matching thumbnail and sidecars. Reopen the original dress and photograph it in Photo Mode. Keep this original read-only and start each case from a fresh copy of it. A thumbnail from the initial commission can still depict the old materials.

| Case | Required observations |
| --- | --- |
| Both packs loaded | Both owners and fabric GUIDs appear in the post-registration registry. Selective recovery returns the original bytes. Capture both materials on the garment. |
| Pink Christmas removed | After a fresh process starts, Nyan still registers. Record what the loader alone does first. Select only missing Pink IDs referenced by the legacy save. Photograph the actual repaired dress in Photo Mode from two angles, save, quit the process, restart and reopen. |
| Pink Christmas restored | In another fresh process, open a copy of the untouched original with both packs. Verify that both appearances return with their correct panels, swatches and roll lengths. |

Capture evidence separately for beta and ordinary release. Record the Steam manifest, build, loader version, packs and any fallback notices for each case. The [registry recorder](../tools/test-only/FabricRegistryEvidence.cs) captures the loader's records before save loading and after save events. A retained ID or a fallback material after loading can coexist with an absent pack. [Loader compatibility API](https://threadbox.cc/modloader/index.php/Mod_Loader/Reference/Plugin_compatibility_APIs)

## Field comparison

The [independent verifier](../tools/verify_two_pack_repair.py) reads copies only. Run it with both legacy paths and the two GUIDs observed at runtime. Repeat `--other-missing GUID` for any additional confirmed missing fabrics selected from the same pack.

```text
python tools/verify_two_pack_repair.py original/player.json recovered/player.json --missing PINK_GUID --working NYAN_GUID --saved-slot first-save/slot0 --reopened-slot after-restart/slot0
```

The verifier requires positive-length rolls and both fabrics on panels and swatches of the same completed commission. It compares every field of the candidate against the expected selective edits and lists the exact original field paths. The optional two slot snapshots verify the linked active run and archived dress, inventory, panel and swatch materials, gold and commission outcome. Their profile, run, dress and available image files must match byte-for-byte across the two captures. If a build changes an additional field, inspect the difference before accepting it. A successful file audit still needs the corresponding live render and restart observations.

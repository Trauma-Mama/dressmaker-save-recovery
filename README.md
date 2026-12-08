# Dressmaker Save Recovery

Recover a legacy Dressmaker save that refers to a fabric the installed game can no longer find. The repair keeps the dress pattern, seams, fit, accessories and commission record. A player chooses a replacement for the missing material on a dress or in its sketchbook.

**Status — developer preview for Steam public beta build 27200779.** This community project covers missing **fabric** references in the old `player.json` format. Cozy Lives provides the [official backup and recovery guidance](https://store.steampowered.com/news/app/4019220/view/710042136972624450).

| Where the missing fabric appears | What recovery does |
| --- | --- |
| Owned fabric roll | Removes that roll and its length |
| Unlocked fabrics or fabrics marked new | Removes the unavailable entry |
| Panel on a completed dress, an active commission or a saved cutout | Keeps the panel and uses the selected fabric |
| Fabric swatch in a sketchbook | Keeps its position and rotation and uses the selected fabric |

The original appearance can be recovered by restoring the supplying content pack if it is still available. Using a substitute changes the fabric visible on that panel. An archived thumbnail can still show the original material.

## For the game developers

The [C# component](integration/LegacyFabricRecovery.cs) accepts legacy save text, a predicate that checks the game's loaded fabric registry, and a replacement fabric. It returns a candidate save in memory and a list of edits. It can be called just before the existing legacy migration reads typed game objects.

The [integration guide](docs/INTEGRATION.md) describes a first-load recovery prompt, the existing conversion checks, and how to keep the original accessible. The [beta validation notes](docs/BETA-TEST.md) distinguish an absent fabric ID from other causes of a failed load.

## For testers

The [Windows test runner](tools/Repair-LegacySave.ps1) previews the changes and can write a separate legacy save for testing. It requires Python 3.10 or newer, Windows PowerShell or PowerShell 7, the 64-bit .NET Framework compiler, and the supported Windows game install. Use an exported copy and keep its thumbnails folder. The runner uses the stock fabric catalog from that build. For a partially modded installation, pass `-MissingGuid` with the specific missing fabric IDs so fabrics provided by other packs stay available.

```powershell
.\tools\Repair-LegacySave.ps1 -Source .\input\player.json -Output .\output\player2.json -GameDirectory "F:\Steam\steamapps\common\Dressmaker"
```

Add `-Apply` to write the reviewed copy. The game performs its own format migration when it opens the recovered legacy save in an empty slot. Player saves, thumbnails and game assemblies are kept out of this repository.

To run the integration tests against your own installation:

```powershell
python tests/test_repair.py "F:\Steam\steamapps\common\Dressmaker" -v
```

The initial release is source for maintainers and testers. A Finder app for Mac players is a separate deliverable. For a bug report, include the platform, Steam build, supplying pack if known, the first error, and whether the failure occurred before or after migration.

## License

The original code in this repository is available under the [MIT license](LICENSE).

# Dressmaker Save Recovery

Make a playable copy of a legacy Dressmaker save when you want to replace a missing fabric. Choose which materials to keep, see the affected dresses and inventory, and try the copy in an empty slot.

**Windows preview · ordinary Steam build 27172267 and public beta 27200779.** We tested the original Pink Christmas and Nyan fabric packs together on one completed dress. Removing Pink and selecting white cotton preserved the rainbow sleeves, their swatch, and all 7.5 m of Nyan fabric through a full game restart. Yuuma’s loader also opened the unedited save with a placeholder. Restoring Pink brought back its original print. [Two-pack test results](docs/TWO-PACK-RESULTS.md)

## Use the Windows app

1. Extract the preview ZIP and double-click **Dressmaker Save Recovery.exe**. It uses your installed copy of Dressmaker. Players can complete recovery without installing Python or opening a terminal.
2. **Choose save** and select the old `player.json`, a numbered slot file, or its legacy backup. **Review fabrics** lists custom references, roll lengths and the dresses and swatches that use them. Every fabric starts on **Keep**.
3. Mark the missing fabrics and select a stock replacement. If a matching loader sidecar records the pack owner, you can select its fabrics together. **Create recovered copy** writes a new folder containing your original, the recovered save, available referenced thumbnails and a change report.
4. To **try the copy in an empty slot**, close the game and choose an available slot in the app. If all three slots are occupied, use the exported folder for safekeeping. The game migrates the legacy copy on load.

| Where the missing fabric appears | What recovery does |
| --- | --- |
| Owned fabric roll | Removes that roll and its length |
| Unlocked fabrics or fabrics marked new | Removes the unavailable entry |
| Panel on a completed dress, an active commission or a saved cutout | Keeps the panel and uses the selected fabric |
| Fabric swatch in a sketchbook | Keeps its position and rotation and uses the selected fabric |

The original appearance can be recovered by restoring the supplying content pack if it is still available. Using a substitute changes the fabric visible on that panel. An archived thumbnail can still show the original material.

## For the game developers

The [C# component](integration/LegacyFabricRecovery.cs) lists each fabric use and its location in the legacy save. A host can supply its loaded fabric registry and a map of player-approved replacements. The component returns a candidate save in memory and a list of edits. It can run just before the existing legacy migration reads typed game objects.

The [integration guide](docs/INTEGRATION.md) describes a first-load recovery prompt, the existing conversion checks, and how to keep the original accessible. The [initial beta experiment](docs/BETA-TEST.md) documents what happened when a synthetic fabric was unavailable without Yuuma’s loader.

## For testers

The [Windows test runner](tools/Repair-LegacySave.ps1) lists custom or unrecognized fabric names and IDs, roll lengths, and the panels and swatches that use them. It requires Python 3.10 or newer, Windows PowerShell or PowerShell 7, the 64-bit .NET Framework compiler, and the supported Windows game install. Use an exported copy and keep its thumbnails folder. The runner can identify stock fabrics from this build. Establish custom pack availability in the game's mod loader.

```powershell
.\tools\Repair-LegacySave.ps1 -Source .\input\player.json -Output .\output\player2.json -GameDirectory "F:\Steam\steamapps\common\Dressmaker"
```

The default action for every fabric is **Keep**. Preview confirmed missing IDs with `-MissingGuid`, then add `-Apply` and a fresh output path to write a changed copy. With zero edits the runner leaves the source intact and creates no file. For a deliberately stock-only test, `-StockOnly` selects every non-stock fabric, including any from working packs. The game performs its own format migration when it opens the recovered legacy save in an empty slot. Player saves, thumbnails and game assemblies are kept out of this repository.

To run the integration tests against your own installation:

```powershell
python tests/test_repair.py "F:\Steam\steamapps\common\Dressmaker" -v
```

To build a local player ZIP on Windows, give the [packaging script](tools/Build-WindowsPlayer.ps1) a supported game installation and a fresh output path. It compiles the app with the Windows .NET Framework compiler and verifies the three archive entries.

```powershell
.\tools\Build-WindowsPlayer.ps1 -GameDirectory "F:\Steam\steamapps\common\Dressmaker" -Output .\Dressmaker-Windows.zip
```

For a bug report, include the Steam build, supplying pack if known, the first error, and whether it occurred before or after migration. Personal saves and mod archives belong in private test folders. Cozy Lives maintains the official backup and recovery guidance. [Developer announcement](https://store.steampowered.com/news/app/4019220/view/710042136972624450)

## License

The original code in this repository is available under the [MIT license](LICENSE).

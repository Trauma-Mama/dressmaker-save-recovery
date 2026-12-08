# Dressmaker Save Recovery

[**Download the Windows ZIP**](https://github.com/Trauma-Mama/dressmaker-save-recovery/releases/download/v0.2.0-preview.5/Dressmaker-Save-Recovery-Windows-v0.2.0-preview.5.zip) · [Release notes for v0.2.0-preview.5](https://github.com/Trauma-Mama/dressmaker-save-recovery/releases/tag/v0.2.0-preview.5)

Use Dressmaker Save Recovery when you’ve removed a fabric mod and want to choose what replaces it on your dress. The Windows app shows which panels, swatches and rolls use each fabric, then writes a separate copy of your old save. If your mod loader already opens the dress and you’re happy with its placeholder, you can keep playing. Reinstalling the pack can bring back the original print.

**Windows preview · ordinary Steam build 27172267 and public beta 27200779.** We tested the original Pink Christmas and Nyan fabric packs together on one completed dress. Removing Pink and selecting white cotton preserved the rainbow sleeves, their swatch, and all 7.5 m of Nyan fabric through a full game restart. Yuuma’s loader also opened the unedited save with a placeholder. Restoring Pink brought back its original print. [Two-pack test results](docs/TWO-PACK-RESULTS.md)

## Use the Windows app

1. Extract the Windows ZIP and double-click **Dressmaker Save Recovery.exe**. All you need is the app and a supported copy of Dressmaker.
2. Click **Choose save…** and select your old slot file or its backup. The slot filenames are listed below. The app searches your Steam libraries, including other drives, and opens **Review fabrics** when it finds a supported copy of Dressmaker.
3. Review the fabric names, roll lengths, and dress panels or swatches that use each fabric. Every fabric starts on **Keep**. Mark the missing fabrics and select a stock replacement. If the loader recorded which pack supplied them, you can select its fabrics together. **Create recovered copy** writes a new folder containing your original, the recovered save, available referenced thumbnails and a change report.
4. To **try the copy in an empty slot**, close the game and choose an available slot in the app. If all three slots are occupied, use the exported folder for safekeeping. The game migrates the legacy copy on load.

**If the app asks where Dressmaker is installed**, click **Browse for Dressmaker folder…** and select the folder containing `Dressmaker.exe`. An unsupported-build message means the app found game files it cannot use. If you have a supported installation elsewhere, choose that folder. The app keeps your selected save and continues directly to **Review fabrics** when the folder passes verification.

### Find your old save

The save picker opens in Dressmaker’s save folder when it exists. To find the default folder yourself, paste `%USERPROFILE%\AppData\LocalLow\Cozy Lives\Dressmaker` into the File Explorer address bar and press Enter.

| Slot in Dressmaker | Legacy save | Example backup after conversion |
| --- | --- | --- |
| Slot 1 | `player.json` | `player.json.v1` |
| Slot 2 | `player1.json` | `player1.json.v1` |
| Slot 3 | `player2.json` | `player2.json.v1` |

If you already opened the slot after the update, look for its `.v1` backup in this folder. A `.lastgood` backup, such as `player.json.lastgood` or `player.json.v1.lastgood`, also works. A `profile.json` inside the `saves` subfolder uses the newer format. To recover that slot’s pre-update progress, select its legacy file or backup.

<img src="docs/images/choose-save.png" width="660" alt="Dressmaker Save Recovery opening screen with the Choose save button">

In the [fabric review screen](docs/images/review-fabrics.png), the Pink Christmas fabric is marked for replacement with white cotton. The Nyan fabric on the sleeves is set to **Keep**.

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

The [Windows preview audit](docs/WINDOWS-PREVIEW-AUDIT.md) records what changed during review, the files in the ZIP, and the checksums for the original and recovered two-pack saves.

The [Windows test runner](tools/Repair-LegacySave.ps1) lists custom or unrecognized fabric names and IDs, roll lengths, and the panels and swatches that use them. It requires Python 3.10 or newer, Windows PowerShell or PowerShell 7, the 64-bit .NET Framework compiler, and the supported Windows game install. Use an exported copy and keep its thumbnails folder. The runner can identify stock fabrics from this build. Establish custom pack availability in the game's mod loader.

```powershell
.\tools\Repair-LegacySave.ps1 -Source .\input\player.json -Output .\output\player2.json -GameDirectory "F:\Steam\steamapps\common\Dressmaker"
```

The default action for every fabric is **Keep**. Preview confirmed missing IDs with `-MissingGuid`, then add `-Apply` and a fresh output path to write a changed copy. With zero edits the runner leaves the source intact and creates no file. For a deliberately stock-only test, `-StockOnly` selects every non-stock fabric, including any from working packs. The game performs its own format migration when it opens the recovered legacy save in an empty slot. Player saves, thumbnails and game assemblies are kept out of this repository.

You can run the integration tests against your own installation.

```powershell
python tests/test_repair.py "F:\Steam\steamapps\common\Dressmaker" -v
```

To build a local player ZIP on Windows, give the [packaging script](tools/Build-WindowsPlayer.ps1) a supported game installation and a fresh output path. It compiles the app with the Windows .NET Framework compiler and verifies the three archive entries.

```powershell
.\tools\Build-WindowsPlayer.ps1 -GameDirectory "F:\Steam\steamapps\common\Dressmaker" -Output .\Dressmaker-Windows.zip
```

When reporting a problem, include your Steam build, the fabric pack, and what happened when you opened the dress. Remove your Windows username and Steam account number from any error message you share. Cozy Lives maintains the official backup and recovery guidance. [Developer announcement](https://store.steampowered.com/news/app/4019220/view/710042136972624450)

## License

The original code in this repository is available under the [MIT license](LICENSE).

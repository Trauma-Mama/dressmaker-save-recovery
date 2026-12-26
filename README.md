# Dressmaker Save Recovery

[**Download the Windows EXE**](https://github.com/Trauma-Mama/dressmaker-save-recovery/releases/latest/download/Dressmaker-Save-Recovery.exe) · [**Version history**](https://github.com/Trauma-Mama/dressmaker-save-recovery/releases) · [Download ZIP with instructions](https://github.com/Trauma-Mama/dressmaker-save-recovery/releases/download/v0.3.0-preview.4/Dressmaker-Save-Recovery-Windows-v0.3.0-preview.4.zip)

[Release notes for v0.3.0-preview.4](https://github.com/Trauma-Mama/dressmaker-save-recovery/releases/tag/v0.3.0-preview.4) · [**Developer handoff**](docs/native-integration/README.md) · [Original test save and logs](https://github.com/Trauma-Mama/dressmaker-save-recovery/releases/download/rose-legacy-import-report-1/Dressmaker-Rose-Legacy-Save-Bug-Report.zip)

Use Dressmaker Save Recovery to open or repair a copy of an old Windows save after removing a mod. Choose what replaces a missing print, remove an unwanted accessory or unused pattern, or reopen a completed dress whose story pack and cache are gone. If your loader already opens the dress and you’re happy with how it looks, you can keep playing. Reinstalling the original pack can bring back its appearance and story.

**Supports Windows Steam release `27172267` and public beta `27200779`.** We tested both in the sketchbook and Photo Mode, then saved, quit and reopened the dresses. The optional recovery for missing story packs uses Yuuma’s Windows loader `0.8.0`. [Fabric tests](docs/TWO-PACK-RESULTS.md) · [Pattern, accessory and story tests](docs/CATEGORY-RECOVERY.md)

## What you can recover

One recovered copy includes your choices across all four tabs. Each item starts on **Keep**. A working mod can supply items shown in the review, so check which packs you removed before changing them.

| Tab | What you can do |
| --- | --- |
| Fabrics | Choose a stock fabric for a missing print on panels and swatches. Review the rolls that will be removed. |
| Patterns | Remove an unused custom pattern from your unlocks. A pattern used by a dress, saved cutout or sketchbook preview is protected. Restore its pack to recover the original shape. |
| Accessories | Remove a selected accessory from inventory, dress placements and accessory-only sketchbook swatches. The app protects an accessory if one of its swatches also holds a fabric. |
| Quests | Review saved commissions and their dresses. When a completed commission’s pack and cache are gone, you can create a small archive reference for Yuuma’s Windows loader 0.8.0. Active commissions and other missing story objects can still need their original pack. |

<img src="docs/images/category-review.png" width="660" alt="Accessories tab showing the beaded cuff selected for removal and a ribbon bow set to Keep">

## Use the Windows app

1. Double-click **Dressmaker-Save-Recovery.exe**. If you downloaded the ZIP, extract it first and open **Dressmaker Save Recovery.exe** inside.
2. Click **Choose save…** and select your old slot file or its backup. The app searches your Steam libraries, including other drives, and opens **Review save** when it finds a supported copy of Dressmaker.
3. Review **Fabrics**, **Patterns**, **Accessories** and **Quests**. Select the changes you want. For a completed dress missing its story pack and cache, look for **Create an archive reference for this commission** on the Quests tab.
4. Click **Create recovered copy…**. Choose a folder for the original, recovered save, available thumbnails, matching loader files and change report.
5. Close Dressmaker. If you selected an archive reference, click **Install archive references**. That step adds the selected references to the loader’s cache for every slot using that game installation. Restore the real pack before opening another slot where the same commission is active.
6. In the app, choose an empty slot to try the copy. Open that slot in Dressmaker and check the dress in your sketchbook. If all three slots are occupied, keep the exported folder for later.

**If trial installation was interrupted**, close Dressmaker and reopen the recovery app with the same Steam account. Choose **Finish interrupted trial in slot N**. On the export result screen, **Recheck slots** also looks for interrupted trials. The app verifies files already in the slot before finishing. If it reports a conflict, keep your export and the files in that slot. Recovery is available for trial installations started with preview 4.

**If the app asks where Dressmaker is installed**, click **Browse for Dressmaker folder…** and select the folder containing `Dressmaker.exe`. An unsupported-build message means the app found game files it cannot use. If you have a supported installation elsewhere, choose that folder. The app keeps your selected save and opens **Review save** when the folder passes verification.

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

With Rose’s story pack and its cache both missing, one completed commission prevented an entire Windows legacy slot from importing. A loader-supplied definition reopened the dress on two builds. The revised native handoff includes the C# reader, its standalone check and a playtest for the game team’s own build. The original evidence ZIP includes the test save, logs and `START-HERE.md`. [Native handoff](docs/native-integration/README.md) · [Original test save and logs](https://github.com/Trauma-Mama/dressmaker-save-recovery/releases/download/rose-legacy-import-report-1/Dressmaker-Rose-Legacy-Save-Bug-Report.zip) · [Bug report and discussion](https://github.com/Trauma-Mama/dressmaker-save-recovery/issues/1)

The [C# component](integration/LegacyFabricRecovery.cs) lists each fabric use and its location in the legacy save. A host can supply its loaded fabric registry and a map of player-approved replacements. The component returns a candidate save in memory and a list of edits. It can run just before the existing legacy migration reads typed game objects.

The [integration guide](docs/INTEGRATION.md) describes a first-load recovery prompt, the existing conversion checks, and how to keep the original accessible. The [initial beta experiment](docs/BETA-TEST.md) documents what happened when a synthetic fabric was unavailable without Yuuma’s loader.

## For testers

Windows preview 4 passed all 133 automated tests. The packaged app resumed interrupted trials from the opening screen and the export result screen on both supported builds. The tests used disposable profiles and checked the recovered save and matching mod-loader backup. [Preview 4 release and verification](https://github.com/Trauma-Mama/dressmaker-save-recovery/releases/tag/v0.3.0-preview.4)

In the earlier in-game checks, both Windows builds reopened a completed dress using an archive reference after its story pack and cache were removed. Restoring the real pack made the next commission playable through a restart. [Category recovery results](docs/CATEGORY-RECOVERY.md) · [Earlier Windows preview audit](docs/WINDOWS-PREVIEW-AUDIT.md)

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

When reporting a problem, include your Steam build, which packs you removed, and what happened when you opened the slot or dress. Remove your Windows username and Steam account number from any error message you share. Cozy Lives maintains the official backup and recovery guidance. [Developer announcement](https://store.steampowered.com/news/app/4019220/view/710042136972624450)

## License

The original code in this repository is available under the [MIT license](LICENSE).

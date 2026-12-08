# Patterns, accessories and quests on Windows

The Windows preview `0.3.0-preview.3` reads legacy slot files using Steam release `27172267` or public beta `27200779`. Choose a save, switch between the four review tabs, then export once. Leaving every item on **Keep** gives you a byte-identical copy of the save. [Download and release notes](https://github.com/Trauma-Mama/dressmaker-save-recovery/releases/tag/v0.3.0-preview.3)

| Category | What the app checks | What can change in a recovered copy |
| --- | --- | --- |
| Pattern | Unlocked patterns, the four garment definitions on dresses and cutouts, and the four pattern fields in commission previews | Only an unlocked pattern without any of those design uses can be removed. A different pattern may have different panels, seams and variants. |
| Accessory | Unlocks, items marked new, paired inventory IDs and quantities, dress placements, cutouts and sketchbook swatches | Removing an accessory removes its quantity and its listed uses. A shared fabric/accessory swatch protects the whole accessory. Other placements keep their transforms and trim paths. |
| Quest | Active and completed commissions, their outcomes and dresses, and the identity of a cached commission | All quest records stay in the copy. If the pack and its cache are missing, an eligible completed commission can have a separate archive reference. |

The app reads the stock catalogs from verified game assets. Both installed builds contain 670 fabrics, 178 garment patterns, 458 accessories and 97 quests. A custom reference can belong to a working pack, so every decision starts on **Keep**. When a matching loader sidecar names a fabric, garment or accessory pack, the review can display the recorded pack name.

## Recovering the shape of a dress

If a bodice, collar, sleeve or skirt is already in use, keep the save and the loader’s `BepInEx/config/DressmakerMods/garment-cache` folder together. Try a copy with that cache intact or reinstall the same version of the garment pack. Yuuma’s loader can record a stock fallback. The legacy files do not record whether that fallback has the same panels in the same order or the same seams and variants. The app protects the saved garment ID so restoring the original pack can still recover its shape.

## Recovering a custom commission

Select the commission on the **Quests** tab. If the review shows **Cached story pack**, it found a manifest in `BepInEx/config/DressmakerMods/story-cache` that contains the commission and reproduces its saved GUID. Try the copy with Yuuma’s loader and that original cache. A cache match identifies the definition on disk. The game still needs to load it and any dependencies.

Keep the original story cache when moving a save between installations. The export copies the matching save sidecar when available. The loader keeps its story cache separately in the game folder. A custom quest’s outcome can unlock content in a different pack, and its record can contain a completed dress. [Yuuma’s notes on removing a story pack](https://threadbox.cc/modloader/index.php/Mod_Loader/Reference/Story_fields#Removing_a_story_pack)

**If both the story pack and its cache are gone**, select the completed commission in **Quests** and check **Create an archive reference for this commission**. Select any other eligible missing commissions, then click **Create recovered copy…**. Close Dressmaker and click **Install archive references** on the result screen before trying the copy. Installing requires Yuuma’s Windows loader `0.8.0`. It adds a small JSON file in a separate folder for each selected commission. Every slot using that game installation can see it.

The sketchbook uses a historical title and Rose as a stand-in client. The original commission ID, outcome and dress stay in the save. The archive entry adds no playable visit, dialogue or reward. Restore the original pack to resume its story, including before opening another slot that still has this commission active. If the checkbox is unavailable, restore the pack or its original cache. An active commission, a missing or inconsistent saved name, or an unresolved custom character or conversation can put a save outside this recovery option.

The export’s `story-cache` folder contains the same files, and `report.txt` lists exactly which folders were added to the export. To undo an installation, close the game and remove only the listed `~dressmaker-recovery-` folders from `BepInEx/config/DressmakerMods/story-cache`. A slot that still depends on those files will need them again to reopen.

## What was tested

- On copies of a previously tested dress, we added an unused custom pattern and a synthetic accessory to the unlocks, inventory, dress and sketchbook. Removing the two selected items restored the original 35,404 bytes, including the untouched dress and remaining inventory. SHA-256 was `e8f377c7d6d179264fd525a2a7ca3c54b707350f5d11a3992d0e748757817d2b`. That exact save had already reopened in Photo Mode on both Windows builds. [Earlier in-game control](TWO-PACK-RESULTS.md)
- The packaged four-tab test selects items across fabrics, patterns and accessories, tries the protected options, exports, then checks every saved field and the original bytes. It verifies the worn bodice, a second accessory and the completed commission outcome survive. A separate test protects a swatch containing both an accessory and a fabric. [Four-tab test](../tests/test_content_tabs.py) · [Accessory tests](../tests/test_accessory_recovery.py)
- Pattern tests cover bodices, collars, sleeves and skirts in completed commissions, active commissions, sketchbook previews and saved cutouts. Quest tests cover current and completed commissions, quest outcomes and an attempted removal. Both test sets run against the fixture reader and can also use the installed game reader. [Pattern tests](../tests/test_pattern_recovery.py) · [Quest tests](../tests/test_quest_recovery.py)
- Cache checks cover the saved GUID, manifest pack ID and commission ID, including ambiguous dotted names and incomplete manifests. Original loader versions 0.7.10 and 0.8.0 each wrote a cache entry for a controlled commission that the Windows reader identified. [Cache checks](../tests/test_quest_story_cache.py)

### Regression checks in 0.3.0-preview.2

| Case | What the test checks |
| --- | --- |
| A player chooses `player2.json.bak` | Review, export and empty-slot placement use the matching `player2.json.moddata.json.bak`. The test checks the plugin data after the files are renamed for the destination slot. |
| The primary loader file is damaged | The export and trial retain both the primary file and its healthy fallback. A fallback that was the only loader file at the source remains a fallback in the copy. |
| One fabric appears as a bare ID in unlocks and with a name on its roll | Selecting its pack includes that fabric and leaves the other pack’s fabrics on **Keep**. |
| A different commission in the same cache is incomplete or duplicated | The review still identifies a valid, unique commission. An incomplete or ambiguous match for the selected commission stays unconfirmed. |

[Save and loader file tests](../tests/test_recovery_files.py) · [Pack selection tests](../tests/test_content_tabs.py) · [Story cache tests](../tests/test_quest_story_cache.py)

### Real mod fixtures

Dressmaker on Windows build `26043449` and Yuuma’s loader `0.7.10` wrote two controlled legacy saves. The test started with the Pink Christmas and Nyan Pixel Space dress. It placed the registered Oiia Cat accessory on the dress and in the sketchbook, added four units to inventory, and assigned the dress to Rose’s completed commission from A Small Story. In one save the Side Placket Top was an unused unlock. In the other, the sketchbook preview used it as its bodice. [Oiia Cat accessory](https://threadbox.cc/modloader/index.php/Mod_Loader/Reference/Accessory_fields) · [Side Placket Top](https://threadbox.cc/modloader/index.php/Mod_Loader/Garments) · [A Small Story](https://threadbox.cc/modloader/index.php/Mod_Loader/Stories)

On each supported installation the packaged app produced the same recovered save. It made 26 edits in the unused-pattern case and 25 in the protected-preview case. A field-by-field comparison found the expected Pink Christmas replacements and removals, the selected cat removals, and the unused pattern removal. The used pattern, Rose’s successful outcome, 200 gold, prestige 1 and 7.5 m of Nyan fabric survived. A sketchbook-preview bodice exercises the protection for that saved field. This fixture used the original cut of the completed dress.

On both builds, Yuuma’s loader also removed a second, unused unlock, `example.oiia-cat.cat-trim`, when the Oiia Cat pack was absent. The recovery app had kept that unlock in its export. The loader logged its own backup and removal on first load. The game’s migration also added six stock pattern unlocks, one stock fabric unlock and seven stock accessory unlocks on this fixture. Players who want the old custom unlocks back should keep the original save and pack.

### After a game restart

The ordinary release (`27172267`) and public beta (`27200779`) each opened the recovered commission in the sketchbook and in Photo Mode. In each build we rotated the mannequin, used **Save and Quit**, closed the process, then reopened the slot and the dress. The migrated files kept the same completed dress ID, Rose’s successful outcome, two white cotton panels, four Nyan panels, both corresponding swatches and both original buttons. The dress file matched byte for byte before and after the restart within each build.

The five-pack beta control showed the cat on the printed bodice. The recovered copy showed white cotton in the same place, with the cat gone and the rainbow sleeves and brown skirt intact. In a separate beta run with the garment pack restored, the protected Side Placket Top remained unlocked and assigned to the sketchbook preview through a restart. The finished dress kept its Princess V Bodice.

The ordinary run included a damaged primary loader file and a healthy fallback. The beta run began from a recovered `.json.bak` and its matching loader backup. A test plugin used Yuuma’s save API to read a distinct value on each build. The expected value came back after loading and saving in both processes on each build.

If the primary loader file is unreadable, the app can still copy both files. Pack names in the review come from the matching primary file, so you may need to select the missing fabrics individually.

On the beta, Rose’s archived dress and successful commission reopened with A Small Story removed and the loader’s original story cache in place. Aster’s next visit was unavailable. With the pack restored, ringing the front desk bell brought Aster to the measuring table. We took the measurements, accepted “Aster in blue” and reopened the same active assignment in a fresh process. The test ended there. It covers the transition from a completed commission to its successor.

With both the genuine pack and its cache removed, the game could not resolve Rose’s commission ID during conversion. This is the control for the archive-reference test in `0.3.0-preview.3`.

### Opening the dress with both the pack and cache gone

We started each Windows build with the same legacy save and an empty story cache. Conversion failed on Rose’s original quest ID in both builds. The only story data added for recovery was the generated `mod.json`. It used the commission reference from the save and a stock client. The source save, thumbnail and loader data remained byte-identical in the export.

Both builds then opened the archived dress in Photo Mode, rotated it and reopened it in a fresh game process. The completed record still resolved to the original quest ID and carried its successful outcome and sealed dress. The game displayed a historical title and identified Rose as the stand-in. Neither the front desk nor the pigeon offered the historical entry, and the generated file registered no successor.

With the generated reference still installed, restoring the genuine cache brought back the title “Something for a quiet day” and its original summary on both builds. The existing dress stayed attached to the completed commission. With only the cache restored, the game kept future visits from that pack unavailable.

After the original story pack was reinstalled, ringing the bell offered “Aster in blue” on both builds. We took all three measurements, saved and quit. A fresh process reopened the same active Aster assignment on each build and still showed Rose’s successful commission and dress. Testing stopped before sewing Aster’s dress.

The Windows ZIP for `0.3.0-preview.3` has SHA-256 `eabc830277a57b7603f7e8e9a4d8754f3db76da2ed62081318fa346b79643638`. Its three files are the app, the player guide and the license. The packaged app also exported, installed and reopened the recovery from nested Windows paths. All 120 automated tests passed. [Windows release](https://github.com/Trauma-Mama/dressmaker-save-recovery/releases/tag/v0.3.0-preview.3)

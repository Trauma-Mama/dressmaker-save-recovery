# Let the sketchbook open a dress from a missing story pack

Read the saved commission ID and outcome before looking up a live quest. When a completed commission’s definition is missing, keep its identity and let the sketchbook open the finished dress by its saved dress ID. Restoring the pack can then reconnect the original story. This change addresses the Windows legacy slot that failed to import when both Rose’s story pack and its cache were missing.

On two builds, supplying the missing definition through Yuuma’s loader reopened Rose’s dress and restoring the pack made Aster’s next visit playable. The C# reader has standalone tests. The playtest below checks the native integration in the game team’s own build.

Start with the original evidence ZIP. Its `START-HERE.md` identifies the matching save folder, loader companions, and prerequisites for each build. The handoff ZIP contains the reader, its tests, this guide and the license. [Download the original test save and logs](https://github.com/Trauma-Mama/dressmaker-save-recovery/releases/download/rose-legacy-import-report-1/Dressmaker-Rose-Legacy-Save-Bug-Report.zip) · [Bug report and discussion](https://github.com/Trauma-Mama/dressmaker-save-recovery/issues/1)

## Acceptance test for a native build

1. **Prepare the original fixture.** Use an isolated installation and an empty test profile. Keep Yuuma’s Windows loader `0.8.0` and Nyan Pixel Space Cottons `1.0.0` so the dress’s remaining custom fabric resolves. Start with the matching legacy save, thumbnail and companion files. Leave *A Small Story*, its genuine story cache entry and the generated archive reference absent for this first import.
2. **Import and reopen Rose’s finished dress.** In the candidate game build, open the slot, rotate the dress in Photo Mode, use **Save and Quit**, close the process and reopen it. Check that the run and sealed dress retain the original quest ID, the dress ID and the `Succeeded,2` outcome. Check the desk and pigeon for duplicate offers and verify that reopening the dress grants no reward.
3. **Restore the genuine cache.** Keep the story pack absent. Rose’s original title, “Something for a quiet day,” and summary should return. The same dress should open and the next visit should remain unavailable.
4. **Restore the full pack.** Ring the front desk bell, accept “Aster in blue,” take the three measurements and save. Relaunch the game and check the same active assignment and Rose’s completed dress.
5. **Exercise the other reader outcomes.** Import a fresh fixture with its working pack and check its usual behavior. With an active commission’s definition missing, its saved progress should remain available when the pack returns. A malformed reference should reach the existing damaged-save recovery path.

For the optional comparison on the original release or beta, use a separate fresh copy. The supplied `optional-control` definition demonstrates the loader-assisted recovery in those builds. Keep that file out of the native playtest. [Original comparison results](#what-changed-the-result) · [Integration points](#where-to-integrate) · [Standalone source check](#source-in-this-handoff)

## How we traced the failure

**1. We recorded a successful migration first.** The original report about saves disappearing on Mac raised a different question on Windows. What does the beta do to a readable legacy slot? We took snapshots of one slot before the update, immediately after opening the sketchbook and quitting, and after adding 12 metres of Burlap. On first load, beta build `27200779` logged one dress and one thumbnail converted. It wrote separate profile, run and dress files, kept a byte-identical copy of the legacy save, and carried over the completed commission. The beta also added stock unlocks. After the Burlap purchase, only the inventory field changed in that slot's active profile. The run, archived dress and thumbnail still matched their pre-purchase hashes. That gave us a working example of where to look for a finished dress after import.

**2. Fabric tests showed why we needed to identify the exact missing item.** In a copy of a save, we put a deliberately unavailable fabric on a sewn panel and a sketchbook swatch. In our test harness, the beta reader failed during asset lookup. Substituting white cotton let the beta render the dress and reopen it after a restart. Then we tried two real fabric packs on one dress. With Pink Christmas removed and Nyan Pixel Space installed, Yuuma's loader could already open that dress using a placeholder for Pink. The four Nyan panels and the 7.5-metre Nyan roll survived. A custom ID alone told us too little to diagnose a broken slot.

**3. Removing the story cache exposed the failing field.** For the story test, the legacy game wrote a controlled slot with a sewn dress assigned to Rose's completed commission in *A Small Story*. We used a copy with the selected missing fabric and accessory uses already repaired and kept Nyan installed. On the beta, removing the story pack while keeping its genuine cache still allowed Rose's dress to open. We then tried the same legacy `player.json` on the release and beta with both pack and story cache absent. Both loader logs recorded zero registered custom commissions. Both Unity logs named `questDefinition` inside `completedQuests`, printed Rose's GUID, and reported the slot conversion failure. There was also an earlier missing-accessory warning. The test in the next step isolated which lookup blocked this import.

**4. We changed one input and checked the dress in-game.** We supplied a single historical commission definition with Rose's saved quest ID through the loader. We kept the bytes of `player.json` identical to the failed run on each build. Both builds now imported the slot. We opened the dress in the sketchbook, rotated it on the Photo Mode mannequin, used Save and Quit, closed the process and reopened the dress. Within each build, the sealed dress file had the same hash before and after the restart. We also checked the counter and the pigeon for offers. Restoring the genuine cache brought back Rose's title and summary. Restoring the full pack let us accept Aster's follow-up and reopen that active assignment after a fresh launch. That last check showed that recovering the dress also preserved the progress needed for the next visit.

**5. The successful comparison suggested a game-side fix.** Supplying the missing definition was enough to recover this dress without rewriting its design. Dressmaker could instead read the saved commission ID and outcome before consulting its quest catalog. A finished commission can keep its identity and dress even when no definition is registered. An active commission still needs the pack's rules to advance. We implemented that distinction in the enclosed C# reader and tested it with an empty registry and again with the real ID registered. The in-game results above used the loader-supplied definition. The remaining test is to integrate the reader into Dressmaker and repeat those runs with the generated definition removed.

In the full bug-report ZIP, each build's `01-missing-story/Unity.log` records the failing lookup. Logs `02` through `07` follow the dress from its first successful import through Aster's reopened assignment. `logs/migrated-record-checks.json` records the dress hashes, quest IDs and outcomes from the saved files.

## Reproduce the failure

We tested Windows Steam release `27172267` and public beta `27200779` with Yuuma's Windows loader `0.8.0`. Dressmaker's legacy build `26043449` wrote the controlled fixture. It contained a finished dress assigned to Rose's successful commission in *A Small Story*. We had already dealt with the separate missing fabric and accessory references before starting this comparison.

1. Follow `START-HERE.md` in the original evidence ZIP to copy the matching build’s slot into an empty test profile. The fixture contains the completed `example.story-starter.rose_daywear` commission, its dress and thumbnail. Keep Nyan Pixel Space Cottons `1.0.0` installed.
2. In a disposable installation, remove the story pack and its entry in the loader's story cache. Open the copy in an empty slot.
3. Observe the failure during legacy import. On both builds the registered-asset lookup threw `KeyNotFoundException` for quest GUID `c0f0a1d98b3c112a701dc21b9548a4b1`. The game then logged `Save conversion failed for slot 0: Legacy save could not be read`.

The missing asset was the commission definition. The legacy file still held the player's dress and outcome. These runs establish a slot import failure on Windows. The macOS save-directory issue needs a separate reproduction.

## What changed the result

We used the same legacy save bytes for the failed import and the successful import. SHA-256 of that input was `54afca2ff55975e9da2220edd8b512a34b1685f9a19c3fe51d544454a252eb0e`.

| Story data available | Result on both tested builds |
| --- | --- |
| Pack and cache absent | The quest lookup failed and conversion stopped. |
| Only a generated historical definition with the same quest ID | The dress opened in the sketchbook and Photo Mode, rotated on the mannequin and reopened after Save and Quit and a fresh launch. The quest ID, successful outcome and dress ID survived. The historical entry offered no new commission at the counter or through the pigeon. |
| Genuine cache restored, pack still absent | The real title, “Something for a quiet day”, and its summary returned. The dress remained attached. No new story visit became available. |
| Original pack restored | The front desk offered “Aster in blue”. After taking the three measurements, we saved and quit. A fresh launch reopened the same active Aster assignment and Rose's completed dress. Testing ended before sewing Aster's dress. |

The community tool supplied its historical definition through the loader. That test establishes that the saved dress is usable and the original identity matters. The included C# source is a proposed native implementation of the reference-handling step. It has standalone tests. Integration into Dressmaker still needs the game team's build and playtest.

## Where to integrate

1. **Read the saved commission before resolving its definition.** In the legacy import path (`SaveConversion.LoadLegacy` in the tested beta), read the raw `questDefinition`, recorded outcome and the containing collection before any typed conversion attempts to construct a quest asset. Do this after the base game and mods finish registering content. Bind the adapter's lookup to a non-throwing lookup in the game's registered quest catalog. Restrict this behavior to the quest-reference field. Keep the ordinary error and backup paths for a damaged save.
2. **Save the original reference in both linked records.** A completed commission with a valid missing reference can be archived. Carry its original reference, outcome, dress/thumbnail identity, run link, panel state and swatch placements into the existing migration. The run's completed-commission record and the sealed dress both contain a quest reference. Their readers and writers must round-trip it, including on the next normal save. Use the same lookup when reopening the split save.
3. **Let history render without making it playable.** When the quest asset is unavailable, let the sketchbook open the sealed dress by its saved ID. Display a saved title and client when available, otherwise a neutral archive label. Keep historical entries out of offer generation, dialogue, reward and completion events. For an active quest with missing rules, preserve its progress and identify the pack the player needs to resume. Evaluate future prerequisites against the saved identity and outcome when the real content returns.
4. **Use the existing migration safeguards.** Keep the untouched legacy file and its matching backup. Stage and verify the converted records before promoting them. Then close the process and reopen the slot, including the dress itself. A slot-local recovery needs no generated file in a shared game directory.

## Source in this handoff

- [ArchivedCommissionReader.cs](ArchivedCommissionReader.cs) is the reference reader. It accepts the saved reference, collection context, outcome, optional display text and the host's lookup callback. It distinguishes a resolved definition, a historical entry, a commission needing its pack and a malformed reference. The host owns serialization, dress rendering and gameplay state. Import this file into the runtime assembly.
- [ArchivedCommissionReaderTests.cs](ArchivedCommissionReaderTests.cs) is a console check with a small stand-in registry. Keep it in a test project. The tests can run without Unity, Dressmaker or a third-party loader.
- The handoff's source is available under the MIT license.

Call `ArchivedCommissionReader.Read<T>(savedReference, inCompletedHistory, savedOutcome, savedTitle, savedClient, findRegistered)` for an assigned commission. Supply the collection context from the file. Keep the game's existing handling of empty, unassigned slots. A missing lookup must return null. Save the returned `SavedReference` and `SavedOutcome` without reconstructing them from a live asset. The adapter uses the saved GUID as the lookup key. It never tries to infer an asset ID from a display name.

| Returned state | What the game should do |
| --- | --- |
| `Resolved` | Use the registered definition and existing gameplay or archive flow. |
| `Historical` | Read the dress and saved outcome from the record. Use the returned archive labels for display. No live quest object is required. |
| `NeedsPack` | Preserve the record. Offer to restore its definition before resuming any gameplay that depends on it. |
| `InvalidReference` | Preserve the input for diagnostics and run the existing damaged-save recovery path. |

Open Windows PowerShell in the extracted handoff folder and run this check. A passing run prints `Archived commission reader checks passed.`

```powershell
$check = Join-Path ([IO.Path]::GetTempPath()) ('DressmakerArchiveCheck-' + [guid]::NewGuid() + '.exe')
try {
    & "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /warnaserror+ "/out:$check" ArchivedCommissionReader.cs ArchivedCommissionReaderTests.cs
    if ($LASTEXITCODE -ne 0) { throw "Native reader compilation failed (exit $LASTEXITCODE)." }
    & $check
    if ($LASTEXITCODE -ne 0) { throw "Native reader checks failed (exit $LASTEXITCODE)." }
} finally {
    [IO.File]::Delete($check)
}
```

## Credit if this ships

If this investigation or reference reader helps you ship a fix, I’d appreciate a mention in the patch notes where players will see it. You’re welcome to use this line.

> Thanks to [Trauma-Mama](https://steamcommunity.com/id/Shoyoroll) for reproducing the legacy save issue, testing recovery across two Windows builds, and proposing the fix for missing story commissions.

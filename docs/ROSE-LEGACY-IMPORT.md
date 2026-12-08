# Missing story pack and cache prevent a completed commission’s legacy slot from importing

On two Windows builds, Dressmaker could not open a legacy slot after the player removed *A Small Story* and its story cache. Rose’s commission, “Something for a quiet day,” had already succeeded. The save still held the sewn dress, its thumbnail, and the outcome. Importing the entire slot stopped when the game looked up the missing commission definition.

**Expected behavior.** The slot imports and the player can open the finished dress in the sketchbook. The completed record keeps its original quest ID and outcome so reinstalling the story can make the next visit available.

## How to reproduce

1. Start with a copy of a legacy slot containing the completed Rose commission, `example.story-starter.rose_daywear`. The original test slot came from Windows build `26043449` with Yuuma’s loader `0.7.10`.
2. Use Windows Steam release `27172267` or public beta `27200779`, with loader `0.8.0`. Keep Nyan Pixel Space Cottons `1.0.0` installed because the dress uses its fabric.
3. With the game closed, remove *A Small Story* and its entry in the loader’s story cache from a disposable installation. Leave the generated historical definition out of this run. Place a fresh copy of the legacy slot in an empty test profile and open the first slot in Dressmaker.
4. Check the loader log for zero registered custom commissions. In the Unity log, the deserializer identifies `questDefinition` under `completedQuests`. Both builds then report the missing key and the failed conversion.

```text
System.Collections.Generic.KeyNotFoundException: The given key 'c0f0a1d98b3c112a701dc21b9548a4b1' was not present in the dictionary.
Save conversion failed for slot 0: Legacy save could not be read
```

The logs also contain an earlier missing-accessory warning. The beta had a healthy loader companion file. The release used its backup after detecting a damaged companion. Both reached the same quest lookup.

## What changed the outcome

The failed and successful imports used the same legacy `player.json` bytes. We kept the dress and its remaining fabric pack in place while varying which story definitions the game could load.

| Story data available | Result on both Windows builds |
| --- | --- |
| Neither pack nor cached definition | The import stopped on Rose’s quest ID before the player could reach the sketchbook. |
| One historical definition carrying Rose’s saved ID | The slot opened. We rotated the dress in Photo Mode, used Save and Quit, and reopened the dress in a fresh process. The sealed dress file kept the same hash across that restart within each build. Neither the counter nor the pigeon offered the archived commission. |
| Genuine cache restored with the pack still absent | Rose’s original title and summary returned. The dress stayed attached. The next story visit remained unavailable. |
| Full story pack restored | The front desk offered “Aster in blue.” We took all three measurements, saved and quit. A fresh launch reopened the same active assignment and Rose’s completed dress. Testing ended before sewing Aster’s dress. |

## Proposed game-side fix

Read the saved quest ID and outcome before resolving the quest against the live catalog. For a completed commission with a valid ID and a missing definition, keep the reference in the run and sealed dress. Open the dress by its saved ID and use an archive label if the title is unavailable. An active commission should retain its progress until its pack supplies the rules to resume.

The successful in-game recovery used a definition supplied through the loader. The proposed native reader has standalone tests. To verify a game-side fix, repeat the missing-pack case without supplying that definition, reopen the dress after a normal save and restart, then restore the real pack and check Aster’s next visit. [Developer handoff and acceptance tests](native-integration/README.md)

## Acknowledgment

If this work helps the team ship a fix, I’d appreciate a linked credit in the patch notes. This wording would work for me.

> Thanks to [Trauma-Mama](https://steamcommunity.com/id/Shoyoroll) for reproducing the legacy save issue, testing recovery across two Windows builds, and proposing the fix for missing story commissions.

[Download the bug report, evidence, and developer handoff](https://github.com/Trauma-Mama/dressmaker-save-recovery/releases/tag/rose-legacy-import-report-1)

# Windows preview audit

The initial review of `0.2.0-preview.2` covered Steam discovery, the legacy fabric editor, the game's save reader, export and empty-slot placement, the Windows ZIP, and the tests used to check them.

## Changes made during review

| Finding | Fix and check |
| --- | --- |
| Steam could list an old installation ahead of a working one. | Each candidate has to match its app manifest and pass the build checks. The packaged app skipped an unsupported copy on the first drive, found the supported game on the second, and kept the selected save through a failed manual folder choice. |
| Pack information could change between choosing fabrics and exporting. | Export checks the loader file against the one read during review. Changing or removing it stopped the export and preserved the source. |
| The save reader could look elsewhere in the game's managed folder for dependencies. | The app reads and verifies the three libraries its parser uses, then loads those bytes. Each missing or modified library was rejected. A genuine pre-update save with 212 fabric references was identical after choosing **Keep** for every fabric. |
| A truncated save could report an error at its first character. | The parser reports the position of a missing or mismatched closing delimiter or trailing content. Separate cases check that brackets in captions and the exact spelling of untouched numbers survive repair. |
| The registry test command in CI could exit successfully after running zero tests. | The same command now runs five tests. A separate regression checks that the two-pack comparison uses independent restart snapshots. |

## Results from the packaged app

With the beta installed in a secondary Steam library, one click on **Choose save…** and one save selection opened **Review fabrics**. All 27 custom fabrics in the two-pack test started on **Keep**. Marking the 15 Pink Christmas fabrics missing and choosing white cotton produced exactly the save used in the earlier in-game test. The original backup also matched byte for byte.

| File checked | SHA-256 |
| --- | --- |
| Original two-pack save | `bf984748964cd87c299103ed766dc3d9fb9037283c0b6c5becfae668850327b3` |
| Recovered two-pack save | `e8f377c7d6d179264fd525a2a7ca3c54b707350f5d11a3992d0e748757817d2b` |
| Reviewed Windows ZIP | `08dc50f01af6e157580f2feda5e4d0e6aeaadeadc3f89ba7b7e0f5b4365d5e7e` |

The ZIP contains the unsigned `Dressmaker Save Recovery.exe`, `READ ME.txt`, and `LICENSE.txt`. Both text files match their repository copies.

The final local run passed 61 tests. Two individual checks and one test class needed both game installations and were skipped. The six packaged navigation tests used the executable extracted from the ZIP above. They supplied file and folder choices to the actual form buttons on a private Windows desktop.

The packaged app ran on Windows against beta build `27200779`. The earlier in-game tests covered ordinary build `27172267` as well. They included opening the dress in Photo Mode, saving, and reopening it after a restart. Only the beta was installed for this audit. The [two-pack results](TWO-PACK-RESULTS.md) record what each game build rendered and saved.

## Interface update in 0.2.0-preview.3

The opening screen now uses a paper backdrop, a ribbon bookmark and an original sewing illustration embedded in the executable. We checked the opening, fabric review, folder fallback and export screens. At both the default window size and the 790 × 600 minimum, the instructions wrapped and the replacement controls fit. All six navigation tests passed against the packaged app. The two-pack export matched the original and recovered save hashes above.

The SHA-256 for `Dressmaker-Save-Recovery-Windows-v0.2.0-preview.3.zip` is `a0838e23a3bc080c087fd84ad56ee13db823c68fc181f1bd8aa3a20446aa366e`.

Preview `0.2.0-preview.4` uses Segoe Print for headings and buttons. The packaged app passed the same six navigation checks and produced the same two-pack recovery at both window sizes. Its ZIP has SHA-256 `77b7e6c501e16a58d8b0a12377338af25f4f76b57dd5f213c20ef3748157c004`.

## Audit fixes in 0.2.0-preview.5

| Case | Result |
| --- | --- |
| Steam reaches Dressmaker through a directory junction | The previous ZIP reached fabric review and stopped at export. With this ZIP, automatic discovery followed both a link at the game folder and a link higher in the Steam library. Both exported an identical copy when all fabrics were kept. Browsing to a linked game folder also worked. |
| Mod-loader information appears after review | Export stopped before publishing a recovery folder. After selecting the same save again, the new pack name appeared in review and both output copies included the matching loader file. Changes, removals and a file appearing during staging also stopped export. |
| A player needs the old save after conversion | The [README](../README.md#find-your-old-save) and the player guide in the ZIP name the default folder and each slot file. They include `.v1` and `.lastgood` examples and explain what to do if the player finds a newer `profile.json`. |

All eight packaged navigation checks passed with the installed beta. At both window sizes, selecting the 15 Pink Christmas fabrics produced the same recovered-save hash as the earlier in-game test. The SHA-256 for `Dressmaker-Save-Recovery-Windows-v0.2.0-preview.5.zip` is `4eaaccde43584bd944915cb82f6a5b45c5d7e825b7a25459c4b4d0912d57c5e9`.

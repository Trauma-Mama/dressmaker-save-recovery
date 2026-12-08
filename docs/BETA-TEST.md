# Missing-fabric test on the public beta

**Target:** Dressmaker for Windows, Steam public beta build `27200779`. The input was a copy of a legacy save with one completed commission. This was a controlled missing-dependency test. It used a fictional fabric ID so that the expected edits could be checked individually.

## Controls and procedure

1. Use a saved design with a real panel and a placed fabric swatch. Keep a pristine copy of the legacy file, its rollback copy and its thumbnail.
2. In a private working copy, add an unavailable fabric to unlocked fabrics, fabrics marked new and owned rolls. Set the first sewn panel and one placed sketchbook swatch to that same ID. Leave the garment pattern, seams, accessories, quest outcome, and run data intact.
3. Read the pristine and altered files through the beta's managed deserializer. The isolated harness used typed stand-ins for the installed asset IDs. The pristine file loaded. The altered file threw `KeyNotFoundException` in the game's asset lookup. This identifies a **failed save load**; the test did not establish a whole-game crash.
4. Run the recovery with the stock catalog and **CottonWhite** as the replacement. It removes three entries and replaces two fabric references. A deep comparison with the pristine save found exactly two differences: the sewn panel's fabric and the swatch's fabric, both now white cotton. A clean legacy input produces zero edits.

The Windows runner and an independent invocation of the C# component produced byte-identical repaired files. The original thumbnail stayed available. A saved PNG alone does not establish that the game can reconstruct or render the repaired design.

## In-game result

The beta migrated the repaired copy in an unused third slot. Its sketchbook opened the completed commission and displayed the substituted swatch. The archived garment rendered on the mannequin in Photo Mode, with the white bodice panel visible. Rotating the mannequin and switching the room showed that this was a live 3-D render.

After **Save and Quit**, the test exited the game and launched it again from Steam. The second session loaded the third slot without rerunning conversion. The commission reopened in the sketchbook and rendered in Photo Mode again. After quitting, the profile, run, archived dress and thumbnail still matched the first saved session byte for byte.

Compared with the native beta migration of the unaltered control, the new profile and run matched after allowing for generated run IDs and timestamps. The archived design differed in exactly the two intended fabric fields. All 17 panels, the completed commission, 200 gold and prestige 1 were present. All ten files in the two occupied slots kept their original SHA-256 digests.

## Extending this test

Repeat with a real fabric pack installed, save a garment, and remove the pack from a separate test installation. Test both restoring the pack (for exact appearance) and opting into substitution (for a playable stock-game copy). Record the pack version, game build, whether the repaired dress can be opened in the sketchbook, and whether progress survives a save and reload. Windows and macOS results should be reported separately.

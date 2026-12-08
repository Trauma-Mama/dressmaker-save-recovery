# Native integration

Dressmaker's legacy loader resolves saved item IDs while deserializing the old file. An unavailable fabric can abort the load before the regular inventory-repair pass can run. A read-only check on the legacy text can offer a recovery choice at that point.

## One call in the legacy import path

1. Wait for the game's fabric registry and any supported content-pack registration to finish. Build a set of the GUIDs of the currently available fabrics. The registry supplied by the running game can include installed custom fabrics. The Windows test runner uses the stock Windows beta catalog to model an unmodded installation.
2. In build 27200779 the relevant hook is inside `SaveConversion.LoadLegacy`, after the primary typed read fails and before it tries `.lastgood`. Inspect that primary file for unavailable fabric references. Keep the existing backup recovery available. A primary with an absent pack may contain more progress than the older backup.
3. Preview the affected rolls, panels and swatches and name the proposed replacement. Offer **Restore content pack**, **Recover a copy**, and **Cancel**. Commit only the candidate the player chose. An automatic scan on first load still gives players control over a visible change to their dress.
4. Pass the approved candidate through the existing typed load, conversion, staging and verification. Retire the original only after the new slot passes the game's usual checks. Keep the original input, its matching backup and photos available for restoring the exact design later.

```csharp
// Read the live registry after content registration. The host derives
// loadedFabrics from actual registrations, excluding placeholder items.
var available = new HashSet<string>(
    loadedFabrics.Select(fabric => fabric.GUID), StringComparer.Ordinal);
var uses = LegacyFabricRecovery.Analyze(legacyText, available.Contains);

// Display uses before populating this map. Missing inventory rolls lose
// their length. Panels and swatches retain placement and use the substitute.
var replacements = new Dictionary<string, string>(StringComparer.Ordinal);
// For each approved choice, take the GUID and name from the verified stock catalog.
foreach (var choice in approvedChoices)
    replacements.Add(choice.MissingGuid, choice.StockGuid + "," + choice.StockName);

List<string> changes;
string candidate = LegacyFabricRecovery.RepairSelected(
    legacyText, available.Contains, replacements, out changes);
```

Use `System`, `System.Collections.Generic`, and `System.Linq` with this excerpt. The component itself handles only the edit. The host owns the preview, backup selection, native conversion and final write. The current public `ConvertLegacy` method takes file paths. In the game's source, factor its existing typed reader so it can also accept approved candidate text, or use a private staging file and keep the original modification time. Conversion uses that time as the playthrough's creation date.

With Yuuma's loader, wait for `ModLifecycleApi.WhenContentReady` and confirm each custom fabric's owner and GUID via `ModContentApi.Describe` on the registered item. Check that its supplying pack loaded for this session. The loader can preserve a custom ID in a save while displaying a fallback. When an owner or its availability is uncertain, leave that GUID out of the replacement map. [Loader compatibility API](https://threadbox.cc/modloader/index.php/Mod_Loader/Reference/Plugin_compatibility_APIs)

## When to stop

An unknown fabric ID means that the current registry cannot resolve it. It could belong to an uninstalled pack or a different game build. If registration failed for a whole pack, fixing the installation can preserve many designs at once.

The component handles typed fabric references only. If the candidate still fails to load because of a missing garment pattern, accessory, quest, or malformed data, report the remaining error to the player and preserve their original. Garment patterns determine panel indexing and require their own recovery design.

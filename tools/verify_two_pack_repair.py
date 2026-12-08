"""Read-only field audit for the Windows two-pack experiment. See docs/TWO-PACK.md."""

import argparse
import copy
import hashlib
import json
from pathlib import Path
import re


def require(condition, message):
    if not condition:
        raise ValueError(message)


def document(path):
    def unique(pairs):
        result = {}
        for key, value in pairs:
            require(key not in result, f"{path.name} repeats the field {key}")
            result[key] = value
        return result

    return json.loads(path.read_bytes(), object_pairs_hook=unique)


def digest(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def item_guid(reference):
    return reference.split(",", 1)[0] if isinstance(reference, str) else None


def fabric_ids(entries):
    return [item_guid(item.get("fabric")) for item in entries]


def checked_id(text):
    require(isinstance(text, str) and re.fullmatch(r"[a-f0-9]{32}", text),
            f"Expected a lowercase, 32-digit GUID, received {text!r}")
    return text


def same(actual, expected, label):
    # Serialize with keys sorted to ignore object member order. Keep list order,
    # booleans, numbers, and string values distinct.
    def canonical(value):
        return json.dumps(value, sort_keys=True, ensure_ascii=False, allow_nan=False)
    require(canonical(actual) == canonical(expected), f"Unexpected difference in {label}")


def audit(original_path, candidate_path, missing, working, replacement, other_missing=()):
    checked_id(missing)
    checked_id(working)
    replacement_guid, separator, name = replacement.partition(",")
    checked_id(replacement_guid)
    require(separator and name.strip() and len({missing, working, replacement_guid}) == 3,
            "Use two different pack GUIDs and a distinct stock GUID,name replacement")
    selected = {missing} | {checked_id(guid) for guid in other_missing}
    require(working not in selected and replacement_guid not in selected,
            "The survivor and the stock replacement must both remain available")
    original = document(original_path)
    require(original["FILE_FORMAT"] == 1 and "runId" not in original, "Expected a legacy save")
    rolls = original["ownedFabricPieces"]
    for guid in (missing, working):
        require(any(item_guid(r["fabric"]) == guid and r["length"] > 0 for r in rolls),
                f"Legacy save has no positive-length roll of {guid}")
    matches = []
    for i, quest in enumerate(original["completedQuests"]):
        panels = fabric_ids((quest.get("dress") or {}).get("panelStates") or [])
        swatches = fabric_ids(quest.get("sketchbookPlacements") or [])
        if all(g in panels and g in swatches for g in (missing, working)):
            require(quest.get("outcome") and quest.get("questDefinition"),
                    "The two-pack dress needs a recorded commission and outcome")
            checked_id(quest["thumbnailGuid"])
            matches.append(i)
    require(matches, "Use both packs on panels and swatches of the same completed commission")

    expected = copy.deepcopy(original)
    edits = []
    for key in ("unlockedFabrics", "newFabrics", "ownedFabricPieces"):
        if expected.get(key) is None:
            continue
        kept = []
        for index, value in enumerate(expected[key]):
            ref = value["fabric"] if key == "ownedFabricPieces" else value
            if item_guid(ref) in selected:
                edits.append({"path": f"{key}[{index}]", "removed": value})
            else:
                kept.append(value)
        expected[key] = kept

    def replace(entries, path):
        for i, entry in enumerate(entries or []):
            if item_guid(entry.get("fabric")) in selected:
                edits.append({"path": f"{path}[{i}].fabric", "before": entry["fabric"], "after": replacement})
                entry["fabric"] = replacement

    for key in ("completedQuests", "activeCommissions"):
        for index, quest in enumerate(expected[key]):
            path = f"{key}[{index}]"
            replace((quest.get("dress") or {}).get("panelStates"), path + ".dress.panelStates")
            replace(quest.get("sketchbookPlacements"), path + ".sketchbookPlacements")
    for index, dress in enumerate(expected.get("orphanedCutouts") or []):
        replace(dress.get("panelStates"), f"orphanedCutouts[{index}].panelStates")
    same(document(candidate_path), expected, "the recovered legacy file; inspect beyond the listed edits")
    report = {
        "originalSha256": digest(original_path), "candidateSha256": digest(candidate_path),
        "workingFabric": working, "missingFabric": missing,
        "selectedMissingGuids": sorted(selected), "replacement": replacement,
        "workingRolls": [r for r in rolls if item_guid(r["fabric"]) == working],
        "gold": original["gold"], "prestige": original["prestige"],
        "commissions": [{"id": original["completedQuests"][i]["thumbnailGuid"],
                         "quest": original["completedQuests"][i]["questDefinition"],
                         "outcome": original["completedQuests"][i]["outcome"]} for i in matches],
        "edits": edits,
    }
    return expected, matches, report


def migration_unlocks(control_slot, original):
    before = original["unlockedFabrics"]
    after = document(control_slot / "profile.json")["unlockedFabrics"]
    require(after[:len(before)] == before,
            "The unchanged control did not preserve its original unlock list in order")
    return after[len(before):]


def check_native(slot, legacy, matches, added_unlocks=()):
    profile = document(slot / "profile.json")
    run_id = checked_id(profile["activeRunId"])
    require(any(r.get("runId") == run_id for r in profile["runs"]), "Run missing from profile")
    run = document(slot / "runs" / (run_id + ".json"))
    require(run["runId"] == run_id, "Wrong run in linked file")
    for key in ("gold", "prestige"):
        require(run[key] == legacy[key], f"{key} changed after migration")
    for key in ("ownedFabricPieces", "newFabrics"):
        require(profile[key] == legacy[key], f"{key} changed after migration")
    require(profile["unlockedFabrics"] == legacy["unlockedFabrics"] + list(added_unlocks),
            "Unlock differences did not match changes measured on the unedited native control")
    for i in matches:
        quest = legacy["completedQuests"][i]
        dress_id = checked_id(quest["thumbnailGuid"])
        linked = [q for q in run["completedQuests"] if q["id"] == dress_id]
        require(len(linked) == 1, "Archived dress is missing its completed quest link")
        archive = document(slot / "dresses" / (dress_id + ".json"))
        require(archive["id"] == dress_id and archive["runId"] == run_id, "Wrong archived dress or run")
        for key in ("questDefinition", "outcome"):
            require(archive[key] == linked[0][key] == quest[key], f"Commission {key} changed")
        for actual, before, key in ((archive["dress"], quest["dress"], "panelStates"),
                                    (archive, quest, "sketchbookPlacements")):
            require([x.get("fabric") for x in actual[key]] == [x.get("fabric") for x in before[key]],
                    f"Fabric on archived {key} changed")
    paths = [slot / "profile.json"]
    for folder in ("runs", "dresses"):
        paths.extend(sorted(p for p in (slot / folder).iterdir() if p.suffix.lower() in {".json", ".png"}))
    return {p.relative_to(slot).as_posix(): digest(p) for p in paths}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("original", type=Path)
    parser.add_argument("candidate", type=Path)
    parser.add_argument("--missing", required=True)
    parser.add_argument("--working", required=True)
    parser.add_argument("--other-missing", action="append", default=[],
                        help="Additional confirmed missing pack GUID; repeat for each item")
    parser.add_argument("--replacement", default="fe4923c2e8582e8478682e1b7e8719a1,CottonWhite")
    parser.add_argument("--saved-slot", type=Path)
    parser.add_argument("--reopened-slot", type=Path)
    parser.add_argument("--control-slot", type=Path,
                        help="Native slot from the unchanged original on the same build with both packs")
    args = parser.parse_args()
    if bool(args.saved_slot) != bool(args.reopened_slot):
        parser.error("Supply both --saved-slot and --reopened-slot")
    if args.control_slot and not args.saved_slot:
        parser.error("--control-slot requires --saved-slot and --reopened-slot")
    try:
        legacy, matches, report = audit(args.original, args.candidate, args.missing, args.working,
                                        args.replacement, args.other_missing)
        if args.saved_slot:
            require(not args.saved_slot.samefile(args.reopened_slot), "Supply two separate slot snapshots")
            if args.control_slot:
                require(not any(args.control_slot.samefile(p) for p in (args.saved_slot, args.reopened_slot)),
                        "The control must be a separate snapshot of the unedited save")
            added = migration_unlocks(args.control_slot, document(args.original)) if args.control_slot else []
            saved = check_native(args.saved_slot, legacy, matches, added)
            reopened = check_native(args.reopened_slot, legacy, matches, added)
            same(reopened, saved, "slot file contents or membership across the restart")
            report["addedUnlocksAlsoPresentInUneditedNativeControl"] = added
            report["matchingNativeSlotFiles"] = reopened
        print(json.dumps(report, indent=2, ensure_ascii=True))
    except (ValueError, OSError, KeyError, TypeError) as exc:
        parser.exit(1, f"Audit incomplete: {exc}\n")


if __name__ == "__main__":
    main()

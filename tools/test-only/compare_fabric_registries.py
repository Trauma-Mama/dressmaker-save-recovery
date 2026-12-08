"""Select referenced GUIDs from one unavailable pack using two clean game startups."""

import argparse
import csv
import hashlib
import json
from pathlib import Path
import re
import sys


HEADER = "objectGuid objectName described ownerId recordGuid recordName kind requiresPlugin".split()
GUID = re.compile(r"[0-9a-f]{32}")
STOCK_WHITE = "fe4923c2e8582e8478682e1b7e8719a1"


def require(condition, message):
    if not condition:
        raise ValueError(message)


def read_registry(path, log):
    cap = re.fullmatch(r"([0-9a-f]{32})-0001-ContentReady\.tsv", path.name)
    require(cap, f"{path.name} must be the first capture in a clean collector session")
    lines = log.read_text(encoding="utf-8-sig", errors="replace").splitlines()
    recorded = []
    for index, line in enumerate(lines):
        event = re.search(r"\[Info\s*:\s*Fabric Registry Evidence\]\s+Captured (\d+) "
                          r"fabric registry entries in " + re.escape(path.name) + r"\s*$", line)
        if event:
            recorded.append((index, int(event[1])))
    require(len(recorded) == 1, f"{log.name} needs exactly one completed capture of {path.name}")
    index, count = recorded[0]
    require(not any(cap[1] in line and ("SaveLoading observed" in line or "-SaveLoaded.tsv" in line
                                        or "-AfterSave.tsv" in line) for line in lines[:index]),
            f"A save event preceded {path.name}. Use a fresh, empty test profile")
    with path.open(encoding="utf-8", newline="") as source:
        reader = csv.DictReader(source, delimiter="\t", quoting=csv.QUOTE_NONE)
        require(reader.fieldnames == HEADER, "Unexpected fabric registry header")
        rows = {}
        for row in reader:
            require(set(row) == set(HEADER) and None not in row.values(), "Incomplete registry row")
            guid = row["objectGuid"]
            require(GUID.fullmatch(guid) and guid not in rows and row["objectName"], "Invalid registry identity")
            if row["described"] == "true":
                require(row["recordGuid"] == guid and row["recordName"] == row["objectName"] and
                        row["ownerId"] and row["kind"] == "fabrics" and row["requiresPlugin"] in ("true", "false"),
                        "Unexpected owner description on a fabric")
            else:
                require(row["described"] == "false" and not any(row[k] for k in HEADER[3:]),
                        "Unrecognized registry record")
            rows[guid] = row
    require(len(rows) == count and rows.get(STOCK_WHITE, {}).get("objectName") == "CottonWhite",
            f"{path.name} is incomplete or lacks the verified stock control")
    return rows


def read_pack(path):
    pack = json.loads(path.read_bytes())
    owner = pack["id"]
    ids = [f["id"] for f in pack["fabrics"]]
    require(isinstance(owner, str) and owner and ids and all(isinstance(i, str) and i for i in ids)
            and len(set(ids)) == len(ids), f"{path.name} needs a pack ID and distinct fabric IDs")
    return owner, {owner + "." + i for i in ids}


def registered_pack(rows, pack):
    owner, names = pack
    records = {k: v["objectName"] for k, v in rows.items() if v["ownerId"] == owner}
    require(len(records) == len(names) and set(records.values()) == names,
            f"The active registry does not match all manifest definitions owned by {owner}")
    return records


def compare(args):
    require(not args.both.samefile(args.kept_only), "Supply two independently captured registries")
    require(args.both.name.split("-")[0] != args.kept_only.name.split("-")[0], "Use two different game sessions")
    before = read_registry(args.both, args.both_log)
    after = read_registry(args.kept_only, args.kept_log)
    removed = read_pack(args.removed_manifest)
    retained = read_pack(args.retained_manifest)
    require(removed[0] != retained[0], "Select two independently owned packs")
    lost = registered_pack(before, removed)
    kept = registered_pack(before, retained)
    require(registered_pack(after, retained) == kept, "Retained pack identities changed between boots")
    require(not set(lost).intersection(after) and
            not any(r["ownerId"] == removed[0] or r["objectName"] in removed[1] for r in after.values()),
            f"The reduced registry still contains a {removed[0]} reference or placeholder")
    analysis = json.loads(args.analysis.read_bytes())
    sha = hashlib.sha256(args.legacy.read_bytes()).hexdigest()
    require(analysis["sourceSha256"] == sha, "Analyze this exact legacy file with -AnalysisJson")
    selected = {}
    retained_uses = {}
    seen = set()
    for use in analysis["uses"]:
        guid, path, kind = use["guid"], use["path"], use["kind"]
        require(isinstance(guid, str) and GUID.fullmatch(guid) and isinstance(path, str)
                and path.startswith("$.") and path not in seen and kind in ("unlock", "new", "roll", "panel", "swatch"),
                "Malformed or duplicate typed fabric location")
        seen.add(path)
        if guid in lost:
            selected.setdefault(guid, []).append({"path": path, "kind": kind})
        if guid in kept:
            retained_uses.setdefault(guid, []).append({"path": path, "kind": kind})
    require(selected and retained_uses, "This experiment requires save references from both proven pack owners")
    return {
        "sourceSha256": sha,
        "bothRegistry": args.both.name, "retainedRegistry": args.kept_only.name,
        "removedOwner": removed[0], "retainedOwner": retained[0],
        "allRemovedOwnerFabrics": lost, "allRetainedOwnerFabrics": kept,
        "selectedMissingGuids": sorted(selected), "missingFabricUses": selected, "retainedFabricUses": retained_uses,
    }


def main():
    p = argparse.ArgumentParser(description=__doc__)
    for flag, help_text in {
        "--both": "First ContentReady TSV from an empty profile with both packs",
        "--both-log": "Matching complete BepInEx or Unity log",
        "--kept-only": "First ContentReady TSV from another empty profile with only the retained pack",
        "--kept-log": "Matching complete BepInEx or Unity log",
        "--removed-manifest": "Original mod.json from the pack disabled in the second boot",
        "--retained-manifest": "Original mod.json from the pack enabled in both boots",
        "--legacy": "Original offline legacy save copy",
        "--analysis": "JSON stdout from Repair-LegacySave.ps1 -AnalysisJson for the exact original",
    }.items():
        p.add_argument(flag, required=True, type=Path, help=help_text)
    try:
        print(json.dumps(compare(p.parse_args()), indent=2, sort_keys=True))
    except (OSError, TypeError, ValueError, KeyError, csv.Error) as exc:
        p.exit(1, f"Registry comparison stopped: {exc}\n")


if __name__ == "__main__":
    main()

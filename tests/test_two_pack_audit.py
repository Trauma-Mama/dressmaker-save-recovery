import copy
import json
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "tools"))
from verify_two_pack_repair import audit, check_native
from test_selective_core import A, B, COTTON, fixture


class TwoPackAuditTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name)
        self.original = fixture()
        self.original["prestige"] = 1
        self.quest = self.original["completedQuests"][0]
        self.quest["thumbnailGuid"] = "1" * 32
        self.quest["dress"]["panelStates"].append({"fabric": B})
        self.quest["sketchbookPlacements"].append({"fabric": B})
        self.candidate = copy.deepcopy(self.original)
        for key in ("unlockedFabrics", "newFabrics"):
            self.candidate[key].remove(A)
        self.candidate["ownedFabricPieces"] = [self.original["ownedFabricPieces"][1]]
        quest = self.candidate["completedQuests"][0]
        quest["dress"]["panelStates"][1]["fabric"] = COTTON
        quest["sketchbookPlacements"][1]["fabric"] = COTTON
        self.candidate["orphanedCutouts"][0]["panelStates"][0]["fabric"] = COTTON

    def write(self, name, data):
        path = self.root / name
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text(json.dumps(data), encoding="utf-8")
        return path

    def inspect(self):
        return audit(self.write("old.json", self.original), self.write("candidate.json", self.candidate),
                     A[:32], B[:32], COTTON)

    def test_reports_only_actual_edits_and_rejects_progress_loss(self):
        _, _, report = self.inspect()
        self.assertEqual(len(report["edits"]), 7)
        self.assertEqual(report["workingRolls"][0]["length"], 2.2289171)
        self.candidate["gold"] -= 1
        with self.assertRaisesRegex(ValueError, "Unexpected difference"):
            self.inspect()

    def test_requires_both_materials_on_same_dress_and_swatches(self):
        self.quest["sketchbookPlacements"].pop()
        with self.assertRaisesRegex(ValueError, "same completed commission"):
            self.inspect()

    def test_control_must_have_two_independent_restart_snapshots(self):
        script = Path(__file__).resolve().parents[1] / "tools/verify_two_pack_repair.py"
        command = [sys.executable, str(script), str(self.write("old.json", self.original)),
                   str(self.write("candidate.json", self.candidate)), "--missing", A[:32], "--working", B[:32],
                   "--control-slot", str(self.root)]
        result = subprocess.run(command, capture_output=True, text=True)
        self.assertNotEqual(result.returncode, 0)
        self.assertIn("--control-slot requires", result.stderr)
        restarted = self.root / "reopened"
        restarted.mkdir()
        result = subprocess.run(command + ["--saved-slot", str(self.root), "--reopened-slot", str(restarted)],
                                capture_output=True, text=True)
        self.assertNotEqual(result.returncode, 0)
        self.assertIn("separate snapshot", result.stderr)

    def test_checks_native_dress_links_and_surviving_panels(self):
        expected, matches, _ = self.inspect()
        run_id, dress_id = "2" * 32, self.quest["thumbnailGuid"]
        profile = {key: expected[key] for key in ("ownedFabricPieces", "newFabrics", "unlockedFabrics")}
        self.write("slot/profile.json", dict(profile, activeRunId=run_id, runs=[{"runId": run_id}]))
        record = {key: self.quest[key] for key in ("outcome", "questDefinition")}
        self.write(f"slot/runs/{run_id}.json", {"runId": run_id, "gold": 200, "prestige": 1,
                                                "completedQuests": [dict(record, id=dress_id)]})
        archive = dict(expected["completedQuests"][0], id=dress_id, runId=run_id)
        self.write(f"slot/dresses/{dress_id}.json", archive)
        self.assertEqual(len(check_native(self.root / "slot", expected, matches)), 3)
        archive["dress"]["panelStates"][-1]["fabric"] = COTTON
        self.write(f"slot/dresses/{dress_id}.json", archive)
        # Reload independent expectations after changing the test archive in memory.
        with self.assertRaisesRegex(ValueError, "panelStates"):
            check_native(self.root / "slot", self.candidate, matches)


if __name__ == "__main__":
    unittest.main()

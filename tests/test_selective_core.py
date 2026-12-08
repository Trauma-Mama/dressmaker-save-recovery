"""Test per-fabric decisions and their inventory, panel and sketchbook evidence.

Uses generated saves in a temporary directory. Set DRESSMAKER_GAME_DIRECTORY
to run the same assertions against the supported Windows beta's real parser.
"""

import hashlib
import json
import os
from pathlib import Path
import subprocess
import tempfile
import unittest


A = "aaaaaaaa000011112222333344445555,Missing Test Silk"
B = "bbbbbbbb000011112222333344445555,Unknown Test Lace"
COTTON = "fe4923c2e8582e8478682e1b7e8719a1,CottonWhite"
BURLAP = "3906de95a21587e498bb922ba7058101,Burlap"
ROSE = "e8367d99b82cdda30a34589a064254d6,RoseWork"


def quest(ref, fabric):
    return {
        "questDefinition": ref,
        "outcome": "Succeeded,2",
        "dress": {"panelStates": [{"fabric": None}, {"fabric": fabric, "grainQuality": 0.123}]},
        "sketchbookPlacements": [
            {"fabric": None, "accessory": "2678ea70f8dc27142bb370a03bc92461,Trim Beads Glass"},
            {"fabric": fabric, "accessory": None, "pos": "1.0,2.0,3.0"},
        ],
    }


def fixture():
    return {
        "FILE_FORMAT": 1, "playerName": "Two pack test", "gold": 200,
        "unlockedFabrics": [B, A, COTTON], "newFabrics": [A, B],
        "ownedFabricPieces": [
            {"fabric": A, "length": 12.0}, {"fabric": B, "length": 2.2289171},
            {"fabric": A, "length": 0.75},
        ],
        "completedQuests": [quest(ROSE, A)], "activeCommissions": [quest(None, B)],
        "orphanedCutouts": [{"panelStates": [{"fabric": A}, {"fabric": B}]}],
        "future": {"fabric": A},
    }


class SelectiveCoreTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.temp = tempfile.TemporaryDirectory(prefix="selective fabric tests ")
        cls.addClassCleanup(cls.temp.cleanup)
        cls.folder = Path(cls.temp.name)
        tests = Path(__file__).resolve().parent
        csc = Path(os.environ["WINDIR"]) / "Microsoft.NET/Framework64/v4.0.30319/csc.exe"
        base = [str(csc), "/nologo", "/r:System.Web.Extensions.dll", "/main:SelectiveCoreCheck"]
        sources = [str(tests.parent / "integration/LegacyFabricRecovery.cs"),
                   str(tests / "hosted/SelectiveCoreCheck.cs")]
        adapter = cls.folder / "adapter.exe"
        subprocess.run(base + [f"/out:{adapter}", *sources, str(tests / "hosted/StockJsonAdapter.cs")], check=True)
        cls.drivers = [(adapter, [])]
        game = os.environ.get("DRESSMAKER_GAME_DIRECTORY")
        if game:
            managed = Path(game) / "Dressmaker_Data/Managed"
            framework = managed / "Framework.dll"
            actual = hashlib.sha256(framework.read_bytes()).hexdigest()
            if actual != "c9739ac0f6d7db58596b80e20f968118f0e83d4e992da8c1ecbf95e2ec031460":
                raise RuntimeError("Unverified Dressmaker framework for native tests")
            native = cls.folder / "native.exe"
            subprocess.run(base + [f"/out:{native}", f"/r:{framework}",
                                   f"/r:{managed / 'netstandard.dll'}", *sources], check=True)
            cls.drivers.append((native, [str(managed)]))

    def run_plans(self, choices, *, raw=None, installed=(), error=None):
        text = json.dumps(fixture(), indent=2) if raw is None else raw
        source, options = self.folder / "input.json", self.folder / "choices.json"
        source.write_bytes(text.encode("utf-8"))
        options.write_text(json.dumps({"Available": [COTTON[:32], BURLAP[:32], *installed],
                                       "Replacements": choices}), encoding="utf-8")
        reports = []
        for exe, extra in self.drivers:
            with self.subTest(parser=exe.stem):
                result = subprocess.run([str(exe), str(source), str(options), *extra],
                                        capture_output=True, text=True, timeout=30)
                if error is not None:
                    self.assertNotEqual(result.returncode, 0)
                    self.assertIn(error, result.stderr)
                    continue
                self.assertEqual(result.returncode, 0, result.stderr)
                reports.append(json.loads(result.stdout))
        return reports

    def test_analysis_and_keep_by_default(self):
        text = json.dumps(fixture(), indent=2)
        for result in self.run_plans({}, raw=text):
            self.assertEqual(result["repaired"], text)
            self.assertEqual(result["changes"], [])
            uses = result["uses"]
            self.assertEqual(len(uses), 14)
            self.assertFalse(any("future" in use["Path"] for use in uses))
            self.assertTrue(next(u["Available"] for u in uses if u["Guid"] == COTTON[:32]))
            a = [u for u in uses if u["Guid"] == A[:32]]
            self.assertFalse(any(u["Available"] for u in a))
            self.assertEqual([u["Meters"] for u in a if u["Kind"] == "roll"], [12.0, 0.75])
            panel = next(u for u in a if u["QuestCollection"] == "completedQuests" and u["Kind"] == "panel")
            self.assertEqual((panel["Reference"], panel["QuestIndex"], panel["QuestReference"],
                              panel["ItemIndex"]), (A, 0, ROSE, 1))
            swatch = next(u for u in uses if u["QuestCollection"] == "activeCommissions" and u["Kind"] == "swatch")
            self.assertEqual((swatch["Guid"], swatch["QuestReference"], swatch["ItemIndex"]),
                             (B[:32], None, 1))
            orphan = next(u for u in a if u["CutoutIndex"] is not None)
            self.assertEqual((orphan["CutoutIndex"], orphan["ItemIndex"], orphan["QuestIndex"]), (0, 0, None))

    def test_only_one_pack_selected(self):
        for report in self.run_plans({A[:32]: COTTON}):
            repaired = json.loads(report["repaired"])
            self.assertEqual(len(report["changes"]), 7)
            self.assertEqual(repaired["ownedFabricPieces"], [{"fabric": B, "length": 2.2289171}])
            self.assertEqual(repaired["unlockedFabrics"], [B, COTTON])
            self.assertEqual(repaired["activeCommissions"], fixture()["activeCommissions"])
            self.assertEqual(repaired["future"], {"fabric": A})
            self.assertEqual(repaired["orphanedCutouts"][0]["panelStates"], [{"fabric": COTTON}, {"fabric": B}])

    def test_two_distinct_replacements(self):
        for report in self.run_plans({A[:32]: COTTON, B[:32]: BURLAP}):
            repaired = json.loads(report["repaired"])
            self.assertEqual(len(report["changes"]), 13)
            self.assertEqual(repaired["ownedFabricPieces"], [])
            self.assertEqual(repaired["newFabrics"], [])
            for field, replacement in (("completedQuests", COTTON), ("activeCommissions", BURLAP)):
                quest_data = repaired[field][0]
                self.assertEqual(quest_data["dress"]["panelStates"][1]["fabric"], replacement)
                self.assertEqual(quest_data["sketchbookPlacements"][1]["fabric"], replacement)
                self.assertEqual(quest_data["sketchbookPlacements"][0], fixture()[field][0]["sketchbookPlacements"][0])

    def test_invalid_plans_and_roll_lengths(self):
        cases = [({A[:32]: B}, "fallback"), ({BURLAP[:32]: COTTON}, "unavailable"),
                 ({"c" * 32: COTTON}, "absent"), ({A: COTTON}, "GUID")]
        for choices, message in cases:
            self.run_plans(choices, error=message)
        self.run_plans({A[:32]: COTTON}, installed=[A[:32]], error="unavailable")
        data = fixture()
        data["ownedFabricPieces"][0]["length"] = "12m"
        self.run_plans({}, raw=json.dumps(data), error="length")

    def test_damaged_saves_report_the_offending_position(self):
        original = json.dumps(fixture())
        for text, offset in [(original[:-1], len(original) - 1),
                             (original[:-1] + "]", len(original) - 1),
                             (original + "  {}", len(original) + 2)]:
            with self.subTest(offset=offset, ending=text[-4:]):
                self.run_plans({}, raw=text, error=f"offset {offset}.")

    def test_preserves_brackets_inside_game_text_and_exact_float_spelling(self):
        data = fixture()
        data["future"] = {"caption": "Sketch [2}: two {blue] panels"}
        text = json.dumps(data, indent=2).replace("0.123", "1.2300e-1")
        for report in self.run_plans({A[:32]: COTTON}, raw=text):
            self.assertGreater(len(report["changes"]), 0)
            self.assertIn('"caption": "Sketch [2}: two {blue] panels"', report["repaired"])
            self.assertIn('"grainQuality": 1.2300e-1', report["repaired"])


if __name__ == "__main__":
    unittest.main()

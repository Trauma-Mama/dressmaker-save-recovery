"""Exercise the real Windows C# recovery hook with generated saves and the installed game.

Run: python tests/test_repair.py "F:/Steam/steamapps/common/Dressmaker"
Or set DRESSMAKER_GAME_DIRECTORY and run python -m unittest discover -s tests.
The tests create their own temporary save folder. They never launch Dressmaker.
"""

import copy
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
import unittest


TOOL = Path(__file__).resolve().parents[1] / "tools" / "Repair-LegacySave.ps1"
STOCK = "3906de95a21587e498bb922ba7058101,Burlap"
FALLBACK = "fe4923c2e8582e8478682e1b7e8719a1,CottonWhite"
MISSING = "aaaaaaaa000011112222333344445555,Missing Test Silk"
OTHER_MOD = "bbbbbbbb000011112222333344445555,Installed Test Lace"
ACCESSORY = "5497d9234b612ce418df1b92804c31ed,Bow Big Black"


def legacy_fixture():
    quest = {
        "dress": {"panelStates": [{"fabric": MISSING}, {"fabric": OTHER_MOD}]},
        "sketchbookPlacements": [{"fabric": MISSING, "accessory": None},
                                {"fabric": None, "accessory": ACCESSORY}],
    }
    return {
        "FILE_FORMAT": 1,
        "playerName": "Test atelier",
        "gold": 402,
        "unlockedFabrics": [MISSING, STOCK, OTHER_MOD, MISSING],
        "newFabrics": [MISSING, MISSING],
        "ownedFabricPieces": [{"fabric": STOCK, "length": 2.0}, {"fabric": MISSING, "length": 7.0}],
        "completedQuests": [copy.deepcopy(quest)],
        "activeCommissions": [quest],
        "orphanedCutouts": [{"panelStates": [{"fabric": MISSING}]}],
        "unknownField": {"fabric": MISSING, "accessory": MISSING},
    }


class RecoveryTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        value = os.environ.get("DRESSMAKER_GAME_DIRECTORY")
        if not value or os.name != "nt":
            raise RuntimeError("Set DRESSMAKER_GAME_DIRECTORY to the verified Windows Dressmaker installation.")
        cls.game = Path(value).resolve()
        cls.powershell = shutil.which("powershell.exe")
        if not cls.powershell or not (cls.game / "Dressmaker_Data/Managed/Framework.dll").is_file():
            raise RuntimeError("Windows PowerShell and the installed game's Managed/Framework.dll are required.")

    def setUp(self):
        temp = tempfile.TemporaryDirectory(prefix="Dressmaker repair test ")
        self.addCleanup(temp.cleanup)
        self.folder = Path(temp.name)
        self.source = self.folder / "player.json"
        self.output = self.folder / "repaired copy.json"
        self.fixture = legacy_fixture()
        self.write_fixture()

    def write_fixture(self):
        self.source.write_text(json.dumps(self.fixture, indent=2), encoding="utf-8")

    def command(self, *args, ok=True, output=None, game=None):
        result = subprocess.run(
            [self.powershell, "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "RemoteSigned",
             "-File", str(TOOL), "-Source", str(self.source), "-GameDirectory", str(game or self.game),
             "-Output", str(output or self.output), *args],
            capture_output=True, text=True, errors="replace", timeout=90,
        )
        text = result.stdout + result.stderr
        if ok:
            self.assertEqual(result.returncode, 0, text)
        else:
            self.assertNotEqual(result.returncode, 0, text)
        return text

    def test_preview_and_selective_copy(self):
        before = self.source.read_bytes()
        selection = ("-MissingGuid", MISSING[:32].upper())
        report = self.command(*selection)
        self.assertIn("$.activeCommissions[0].dress.panelStates[0].fabric", report)
        self.assertIn("Proposed changes: 10", report)
        self.assertFalse(self.output.exists())
        self.command(*selection, "-Apply")
        expected = copy.deepcopy(self.fixture)
        expected["unlockedFabrics"] = [STOCK, OTHER_MOD]
        expected["newFabrics"] = []
        expected["ownedFabricPieces"] = [self.fixture["ownedFabricPieces"][0]]
        for key in ("completedQuests", "activeCommissions"):
            expected[key][0]["dress"]["panelStates"][0]["fabric"] = FALLBACK
            expected[key][0]["sketchbookPlacements"][0]["fabric"] = FALLBACK
        expected["orphanedCutouts"][0]["panelStates"][0]["fabric"] = FALLBACK
        self.assertEqual(json.loads(self.output.read_bytes()), expected)
        self.assertEqual(self.source.read_bytes(), before)
        self.assertEqual(self.source.stat().st_mtime_ns, self.output.stat().st_mtime_ns)

    def test_stock_mode_uses_game_catalog(self):
        self.command("-StockOnly", "-Apply")
        actual = json.loads(self.output.read_bytes())
        self.assertEqual(actual["unlockedFabrics"], [STOCK])
        self.assertEqual(actual["completedQuests"][0]["dress"]["panelStates"],
                         [{"fabric": FALLBACK}, {"fabric": FALLBACK}])
        self.assertEqual(actual["unknownField"], self.fixture["unknownField"])
        # Retrying the repaired input should propose zero edits and produce no output.
        self.source = self.output
        self.output = self.folder / "second copy.json"
        self.assertIn("Proposed changes: 0", self.command("-StockOnly", "-Apply"))
        self.assertFalse(self.output.exists())

    def test_uncertain_fabrics_are_kept_and_listed(self):
        original = self.source.read_bytes()
        report = self.command("-Apply")
        self.assertIn("Keep | " + MISSING + " | roll (7 m)", report)
        self.assertIn("Keep | " + OTHER_MOD + " | panel", report)
        self.assertIn("Proposed changes: 0", report)
        self.assertFalse(self.output.exists())
        self.assertEqual(self.source.read_bytes(), original)
        self.command("-StockOnly", "-MissingGuid", OTHER_MOD[:32], "-Apply", ok=False)
        self.command("-MissingGuid", "f" * 32, "-Apply", ok=False)
        self.assertFalse(self.output.exists())

    def test_preserves_unknown_game_wire_text(self):
        data = self.source.read_bytes().replace(b'"gold": 402', b'"future": "C:\\nonstandard\\q", "gold": 402')
        self.source.write_bytes(b"\xef\xbb\xbf" + data)
        self.command("-MissingGuid", MISSING[:32], "-Apply")
        repaired = self.output.read_bytes()
        self.assertTrue(repaired.startswith(b"\xef\xbb\xbf"))
        self.assertIn(b'"future": "C:\\nonstandard\\q", "gold": 402', repaired)

    def test_refuses_invalid_fallback_and_stock_selection(self):
        self.command("-FallbackFabric", FALLBACK[:33] + "Fake name", "-Apply", ok=False)
        self.command("-MissingGuid", STOCK[:32], "-Apply", ok=False)
        self.command("-MissingGuid", "abc", "-Apply", ok=False)
        self.assertFalse(self.output.exists())

    def test_rejects_malformed_or_modern_input(self):
        self.fixture["activeCommissions"][0]["dress"]["panelStates"][0]["fabric"] = "not a reference"
        self.write_fixture()
        self.assertIn("panelStates[0].fabric", self.command("-Apply", ok=False))
        self.fixture["activeCommissions"][0]["dress"]["panelStates"][0]["fabric"] = MISSING.upper()
        self.write_fixture()
        self.assertIn("case-sensitive", self.command("-Apply", ok=False))
        self.source.write_text('{"FILE_FORMAT":1, "runId":"future", "gold":3, '
                               '"activeCommissions":[], "completedQuests":[]}', encoding="utf-8")
        self.command("-Apply", ok=False)
        self.assertFalse(self.output.exists())

    def test_protects_existing_and_active_paths(self):
        self.output.write_text("keep this save", encoding="utf-8")
        self.command("-Apply", ok=False)
        self.assertEqual(self.output.read_text(), "keep this save")
        self.command("-Apply", ok=False, output=self.source)
        for rel in ("AppData/LocalLow/Cozy Lives/Dressmaker/player2.json",
                    "Steam/userdata/76/4019220/remote/save.json"):
            active = self.folder / rel
            active.parent.mkdir(parents=True)
            self.command("-Apply", ok=False, output=active)
            self.assertFalse(active.exists())

    def test_unsupported_game_data_is_rejected(self):
        data = self.folder / "unknown build/Dressmaker_Data"
        (data / "Managed").mkdir(parents=True)
        shutil.copyfile(self.game / "Dressmaker_Data/Managed/Framework.dll", data / "Managed/Framework.dll")
        (data / "globalgamemanagers.assets").write_bytes(b"unknown build")
        report = self.command("-Apply", game=data.parent, ok=False)
        self.assertIn("does not match the verified", report)
        self.assertFalse(self.output.exists())


if __name__ == "__main__":
    if len(sys.argv) > 1 and not sys.argv[1].startswith("-"):
        os.environ["DRESSMAKER_GAME_DIRECTORY"] = sys.argv.pop(1)
    unittest.main()

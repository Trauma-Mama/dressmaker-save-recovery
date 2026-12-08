"""Run synthetic core behavior checks without redistributing any game assemblies.

On Windows: python tests/test_hosted_core.py -v
For the actual game parser, stock catalog, and player-facing output, run test_repair.py.
"""

import json
import os
from pathlib import Path
import subprocess
import tempfile
import unittest

from test_repair import ACCESSORY, FALLBACK, MISSING, OTHER_MOD, STOCK, legacy_fixture


class HostedCoreChecks(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.temp = tempfile.TemporaryDirectory()
        cls.addClassCleanup(cls.temp.cleanup)
        cls.folder = Path(cls.temp.name)
        cls.driver = cls.folder / "hosted-core.exe"
        here = Path(__file__).resolve().parent
        csc = Path(os.environ["WINDIR"]) / "Microsoft.NET/Framework64/v4.0.30319/csc.exe"
        subprocess.run([str(csc), "/nologo", "/r:System.Web.Extensions.dll", f"/out:{cls.driver}",
                        str(here.parent / "integration/LegacyFabricRecovery.cs"),
                        str(here / "hosted/StockJsonAdapter.cs")], check=True)

    def check_core(self, fixture, available, *, ok=True):
        source = self.folder / "input.json"
        dest = self.folder / "output.json"
        dest.unlink(missing_ok=True)
        source.write_text(json.dumps(fixture, indent=2), encoding="utf-8")
        cmd = [str(self.driver), str(source), str(dest), FALLBACK, *(ref[:32] for ref in available)]
        result = subprocess.run(cmd, capture_output=True, text=True, timeout=30)
        if not ok:
            self.assertNotEqual(result.returncode, 0)
            self.assertFalse(dest.exists())
            return result.stderr
        self.assertEqual(result.returncode, 0, result.stderr)
        return int(result.stdout.strip()), json.loads(dest.read_bytes())

    def test_content_and_report_for_one_missing_fabric(self):
        before = legacy_fixture()
        count, result = self.check_core(before, [STOCK, FALLBACK, OTHER_MOD])
        self.assertEqual(count, 10)
        self.assertEqual(result["unlockedFabrics"], [STOCK, OTHER_MOD])
        self.assertEqual(result["newFabrics"], [])
        self.assertEqual(result["ownedFabricPieces"], [{"fabric": STOCK, "length": 2.0}])
        for key in ("completedQuests", "activeCommissions"):
            quest = result[key][0]
            self.assertEqual(quest["dress"]["panelStates"], [{"fabric": FALLBACK}, {"fabric": OTHER_MOD}])
            self.assertEqual(quest["sketchbookPlacements"], [{"fabric": FALLBACK, "accessory": None},
                                                            {"fabric": None, "accessory": ACCESSORY}])
        self.assertEqual(result["orphanedCutouts"], [{"panelStates": [{"fabric": FALLBACK}]}])
        self.assertEqual(result["unknownField"], before["unknownField"])
        self.assertEqual(result["gold"], before["gold"])

    def test_available_mods_keep_their_original_references(self):
        before = legacy_fixture()
        count, after = self.check_core(before, [MISSING, STOCK, OTHER_MOD, FALLBACK])
        self.assertEqual((count, after), (0, before))

    def test_unavailable_fallback_and_unrecognized_reference_are_rejected(self):
        before = legacy_fixture()
        self.assertIn("fallback", self.check_core(before, [STOCK], ok=False).lower())
        before["unlockedFabrics"][0] = "bad reference"
        self.assertIn("unlockedFabrics[0]", self.check_core(before, [STOCK, FALLBACK], ok=False))


if __name__ == "__main__":
    unittest.main()

"""Verify both staged Windows distributions and reject combinations of their files.

Set DRESSMAKER_ORDINARY_GAME_DIRECTORY and DRESSMAKER_BETA_GAME_DIRECTORY to
the respective installation roots to exercise these tests.
"""

import hashlib
import json
import os
from pathlib import Path
import shutil
import sys
import tempfile
import unittest

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "tools"))
from vanilla_fabrics import load_verified_catalog


class BuildCatalogTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        ordinary = os.environ.get("DRESSMAKER_ORDINARY_GAME_DIRECTORY")
        beta = os.environ.get("DRESSMAKER_BETA_GAME_DIRECTORY")
        if not ordinary or not beta:
            raise unittest.SkipTest("Both Windows build directories are required")
        cls.ordinary = Path(ordinary) / "Dressmaker_Data"
        cls.beta = Path(beta) / "Dressmaker_Data"

    def test_exact_builds_and_stock_identities(self):
        ordinary = load_verified_catalog(self.ordinary)
        beta = load_verified_catalog(self.beta)
        self.assertEqual((ordinary.build_id, beta.build_id), (27172267, 27200779))
        self.assertEqual(ordinary.fabrics, beta.fabrics)
        canonical = json.dumps(ordinary.fabrics, sort_keys=True, separators=(",", ":"), ensure_ascii=False)
        self.assertEqual(hashlib.sha256(canonical.encode("utf-8")).hexdigest(),
                         "09e97de4d9795a58a7081acd2432f7c977c3a2516c68778d3d59490a32347bec")
        self.assertEqual(len(ordinary.fabrics), 670)

    def test_mixed_code_and_assets_fail_before_extraction(self):
        with tempfile.TemporaryDirectory() as tmp:
            target = Path(tmp)
            (target / "Managed").mkdir()
            shutil.copyfile(self.ordinary / "globalgamemanagers.assets", target / "globalgamemanagers.assets")
            shutil.copyfile(self.beta / "Managed/Assembly-CSharp.dll", target / "Managed/Assembly-CSharp.dll")
            with self.assertRaisesRegex(ValueError, "Assembly-CSharp"):
                load_verified_catalog(target)
            shutil.copyfile(self.ordinary / "Managed/Assembly-CSharp.dll", target / "Managed/Assembly-CSharp.dll")
            shutil.copyfile(self.ordinary / "Managed/Framework.dll", target / "Managed/Framework.dll")
            # The other real build's resources file is read-only throughout.
            shutil.copyfile(self.beta / "resources.assets", target / "resources.assets")
            with self.assertRaisesRegex(ValueError, "resources.assets"):
                load_verified_catalog(target)
            with (target / "Managed/Framework.dll").open("r+b") as stream:
                old = stream.read(1)[0]
                stream.seek(0)
                stream.write(bytes([old ^ 1]))
            with self.assertRaisesRegex(ValueError, "Framework.dll"):
                load_verified_catalog(target)


if __name__ == "__main__":
    unittest.main()

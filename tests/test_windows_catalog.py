"""Compare the .NET app catalog with the typed Python parser on both authentic Windows builds."""

import base64
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
import unittest


ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / "tools"))
from vanilla_fabrics import load_verified_catalog


DRIVER = """
using System;
using System.IO;
using System.Text;
class Program {
    static int Main(string[] args) {
        try {
            WindowsCatalog catalog = WindowsCatalog.Load(args[0]);
            Console.WriteLine(catalog.BuildId);
            foreach (var p in catalog.Fabrics)
                Console.WriteLine(p.Key + "\\t" + Convert.ToBase64String(Encoding.UTF8.GetBytes(p.Value)));
            if (catalog.GameRoot != Path.GetFullPath(args[0]) ||
                catalog.ManagedDirectory != Path.Combine(catalog.GameRoot, "Dressmaker_Data", "Managed"))
                return 2;
            return 0;
        } catch (InvalidDataException e) { Console.Error.WriteLine(e.Message); return 1; }
    }
}
"""


class WindowsCatalogTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        ordinary = os.getenv("DRESSMAKER_ORDINARY_GAME_DIRECTORY")
        beta = os.getenv("DRESSMAKER_BETA_GAME_DIRECTORY")
        if not ordinary or not beta or os.name != "nt":
            raise unittest.SkipTest("The two supported Windows game directories are required")
        cls.roots = [Path(ordinary), Path(beta)]
        cls.temp = tempfile.TemporaryDirectory()
        cls.addClassCleanup(cls.temp.cleanup)
        output = Path(cls.temp.name)
        src = output / "CatalogCheck.cs"
        src.write_text(DRIVER, encoding="ascii")
        cls.exe = output / "CatalogCheck.exe"
        csc = Path(os.environ["WINDIR"]) / "Microsoft.NET/Framework64/v4.0.30319/csc.exe"
        subprocess.run([str(csc), "/nologo", "/warnaserror+", "/out:" + str(cls.exe), str(src),
                        str(ROOT / "player/WindowsCatalog.cs"), str(ROOT / "player/WindowsCatalogIndex.g.cs")],
                       capture_output=True, text=True, check=True)

    def test_both_full_mappings_match_typed_game_assets(self):
        for root in self.roots:
            with self.subTest(root=root):
                result = subprocess.run([self.exe, root], capture_output=True, text=True, check=True)
                lines = result.stdout.splitlines()
                expected = load_verified_catalog(root / "Dressmaker_Data")
                self.assertEqual(int(lines[0]), expected.build_id)
                identities = [line.split("\t") for line in lines[1:]]
                self.assertEqual({k: base64.b64decode(v).decode("utf-8") for k, v in identities}, expected.fabrics)
                self.assertEqual(len(identities), 670)

    def test_generated_offsets_match_the_verified_type_index(self):
        target = Path(self.temp.name) / "generated.cs"
        subprocess.run([sys.executable, "-B", ROOT / "tools/test-only/generate_windows_catalog_index.py",
                        *self.roots, "--output", target], check=True)
        self.assertEqual(target.read_text(encoding="ascii"),
                         (ROOT / "player/WindowsCatalogIndex.g.cs").read_text(encoding="ascii"))

    def test_rejects_mixed_assets_and_tampered_code(self):
        old, beta = [r / "Dressmaker_Data" for r in self.roots]
        with tempfile.TemporaryDirectory() as temp:
            stage = Path(temp) / "Dressmaker_Data"
            (stage / "Managed").mkdir(parents=True)

            def expect(name):
                result = subprocess.run([self.exe, temp], capture_output=True, text=True)
                self.assertEqual(result.returncode, 1)
                self.assertIn(name + " does not match", result.stderr)

            scripts = stage / "globalgamemanagers.assets"
            scripts.write_bytes(b"unknown")
            expect(scripts.name)
            shutil.copyfile(old / scripts.name, scripts)
            code, framework = "Managed/Assembly-CSharp.dll", "Managed/Framework.dll"
            shutil.copyfile(beta / code, stage / code)
            expect("Assembly-CSharp.dll")
            shutil.copyfile(old / code, stage / code)
            shutil.copyfile(old / framework, stage / framework)
            shutil.copyfile(beta / "resources.assets", stage / "resources.assets")
            expect("resources.assets")
            with (stage / framework).open("r+b") as stream:
                initial = stream.read(1)[0]
                stream.seek(0)
                stream.write(bytes([initial ^ 1]))
            expect("Framework.dll")

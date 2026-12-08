"""Compare the .NET app catalog with the typed Python parser on both authentic Windows builds."""

import base64
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
import unittest


ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / "tools"))
from vanilla_fabrics import load_content_catalog
from test_repair import legacy_fixture


DRIVER = """
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
class CatalogCheck {
    static int Main(string[] args) {
        try {
            WindowsCatalog catalog = WindowsCatalog.Load(args[0]);
            if (args.Length == 2) {
                Program.InitializeGameReader();
                Program.UseGame(catalog);
                CheckReader(catalog, File.ReadAllText(args[1]));
                return 0;
            }
            string line;
            while ((line = Console.ReadLine()) != null) {
                if (line.Length == 0) continue;
                var record = line.Split(' ');
                foreach (string category in new[] { "Fabric", "Pattern", "Accessory", "Quest" }) {
                    if (catalog.ContainsContent(category, record[1]) != (category == record[0]))
                        throw new Exception("Unexpected " + category + " lookup for " + line);
                }
            }
            Console.WriteLine(catalog.BuildId);
            foreach (var p in catalog.Fabrics)
                Console.WriteLine(p.Key + "\\t" + Convert.ToBase64String(Encoding.UTF8.GetBytes(p.Value)));
            if (catalog.GameRoot != Path.GetFullPath(args[0]) ||
                catalog.ManagedDirectory != Path.Combine(catalog.GameRoot, "Dressmaker_Data", "Managed"))
                return 2;
            return 0;
        } catch (Exception e) { Console.Error.WriteLine(e.Message); return 1; }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void CheckReader(WindowsCatalog catalog, string save) {
        var uses = LegacyFabricRecovery.Analyze(save, catalog.Fabrics.ContainsKey);
        List<string> changes;
        string copy = LegacyFabricRecovery.RepairSelected(save, catalog.Fabrics.ContainsKey,
            new Dictionary<string,string>(), out changes);
        if (copy != save || changes.Count != 0 || uses.Count == 0)
            throw new Exception("Expected a byte-identical keep-all repair with at least one fabric.");
        foreach (string name in new[] { "Framework", "netstandard", "UnityEngine.CoreModule" }) {
            var assembly = AppDomain.CurrentDomain.GetAssemblies().Single(a =>
                a.GetName().Name == name && a.Location.Length == 0);
            if (Assembly.Load(assembly.FullName) != assembly)
                throw new Exception("Expected one cached assembly for " + name);
        }
        Console.WriteLine(uses.Count);
    }
}
"""


class WindowsCatalogTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        ordinary = os.getenv("DRESSMAKER_ORDINARY_GAME_DIRECTORY")
        beta = os.getenv("DRESSMAKER_BETA_GAME_DIRECTORY")
        cls.both_builds = bool(ordinary and beta)
        cls.roots = [Path(p) for p in [ordinary, beta] if p]
        if not cls.roots and os.getenv("DRESSMAKER_GAME_DIRECTORY"):
            cls.roots = [Path(os.environ["DRESSMAKER_GAME_DIRECTORY"])]
        if not cls.roots or os.name != "nt":
            raise unittest.SkipTest("Set DRESSMAKER_GAME_DIRECTORY or supply the two Windows builds")
        cls.temp = tempfile.TemporaryDirectory()
        cls.addClassCleanup(cls.temp.cleanup)
        output = Path(cls.temp.name)
        src = output / "CatalogCheck.cs"
        src.write_text(DRIVER, encoding="ascii")
        cls.exe = output / "CatalogCheck.exe"
        csc = Path(os.environ["WINDIR"]) / "Microsoft.NET/Framework64/v4.0.30319/csc.exe"
        managed = cls.roots[0] / "Dressmaker_Data/Managed"
        subprocess.run([str(csc), "/nologo", "/warnaserror+", "/main:CatalogCheck", "/out:" + str(cls.exe),
                        "/r:System.Drawing.dll", "/r:System.Windows.Forms.dll", "/r:System.Web.Extensions.dll",
                        f"/r:{managed / 'Framework.dll'}", f"/r:{managed / 'netstandard.dll'}", str(src),
                        *sorted((ROOT / "integration").glob("*.cs")), *sorted((ROOT / "player").glob("*.cs"))],
                       capture_output=True, text=True, check=True)

    def test_full_mappings_match_typed_game_assets(self):
        for root in self.roots:
            with self.subTest(root=root):
                expected = load_content_catalog(root / "Dressmaker_Data")
                probes = [f"{category} {guid}" for category, names in expected.names.items() for guid in names]
                probes.append("Unknown a2079b447642422faba473e6e90be37c")
                result = subprocess.run([self.exe, root], input="\n".join(probes),
                                        capture_output=True, text=True, check=True)
                lines = result.stdout.splitlines()
                self.assertEqual(int(lines[0]), expected.build.id)
                identities = [line.split("\t") for line in lines[1:]]
                self.assertEqual({k: base64.b64decode(v).decode("utf-8") for k, v in identities},
                                 expected.names["Fabric"])
                self.assertEqual(len(identities), 670)

    def test_generated_offsets_match_the_verified_type_index(self):
        if not self.both_builds:
            self.skipTest("Generating the catalog requires both supported builds")
        target = Path(self.temp.name) / "generated.cs"
        subprocess.run([sys.executable, "-B", ROOT / "tools/test-only/generate_windows_catalog_index.py",
                        *self.roots, "--output", target], check=True)
        self.assertEqual(target.read_text(encoding="ascii"),
                         (ROOT / "player/WindowsCatalogIndex.g.cs").read_text(encoding="ascii"))

    def test_rejects_mixed_assets_and_tampered_code(self):
        if not self.both_builds:
            self.skipTest("Mixing assets requires both supported builds")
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
            for dependency in ["Managed/netstandard.dll", "Managed/UnityEngine.CoreModule.dll"]:
                shutil.copyfile(old / dependency, stage / dependency)
            shutil.copyfile(beta / "resources.assets", stage / "resources.assets")
            expect("resources.assets")
            with (stage / framework).open("r+b") as stream:
                initial = stream.read(1)[0]
                stream.seek(0)
                stream.write(bytes([initial ^ 1]))
            expect("Framework.dll")

    def test_reader_loads_verified_assemblies(self):
        save = Path(self.temp.name) / "legacy.json"
        save.write_text(json.dumps(legacy_fixture()), encoding="utf-8")
        for root in self.roots:
            with self.subTest(root=root):
                result = subprocess.run([self.exe, root, save], capture_output=True, text=True)
                self.assertEqual(result.returncode, 0, result.stderr)
                self.assertGreater(int(result.stdout), 0)

    def test_incomplete_or_changed_reader_is_rejected(self):
        source = self.roots[0] / "Dressmaker_Data"
        with tempfile.TemporaryDirectory() as temp:
            stage = Path(temp) / "Dressmaker_Data"
            (stage / "Managed").mkdir(parents=True)
            for name in ("globalgamemanagers.assets", "Managed/Assembly-CSharp.dll"):
                shutil.copyfile(source / name, stage / name)
            for name in ("Framework.dll", "netstandard.dll", "UnityEngine.CoreModule.dll"):
                with self.subTest(file=name):
                    target = stage / "Managed" / name
                    missing = subprocess.run([self.exe, temp], capture_output=True, text=True)
                    self.assertEqual(missing.returncode, 1)
                    self.assertIn(name, missing.stderr)
                    shutil.copyfile(source / "Managed" / name, target)
                    with target.open("r+b") as handle:
                        original = handle.read(1)
                        handle.seek(0)
                        handle.write(bytes([original[0] ^ 1]))
                    changed = subprocess.run([self.exe, temp], capture_output=True, text=True)
                    self.assertEqual(changed.returncode, 1)
                    self.assertIn(name + " does not match", changed.stderr)
                    with target.open("r+b") as handle:
                        handle.write(original)


if __name__ == "__main__":
    unittest.main()

"""Run category tests against the fixture reader and optionally the installed game reader."""
import hashlib
import json
import os
from pathlib import Path
import subprocess
import tempfile
import unittest


ROOT = Path(__file__).resolve().parents[1]


class ContentTestCase(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.temp = tempfile.TemporaryDirectory(prefix="Dressmaker category tests ")
        cls.addClassCleanup(cls.temp.cleanup)
        cls.directory = Path(cls.temp.name)
        csc = Path(os.environ["WINDIR"]) / "Microsoft.NET/Framework64/v4.0.30319/csc.exe"
        args = [csc, "/nologo", "/main:ContentCheck", "/r:System.Web.Extensions.dll"]
        sources = [*sorted((ROOT / "integration").glob("*.cs")), ROOT / "tests/hosted/ContentCheck.cs"]
        adapter = cls.directory / "fixture.exe"
        subprocess.run([*args, f"/out:{adapter}", *sources, ROOT / "tests/hosted/StockJsonAdapter.cs"], check=True)
        cls.drivers = [[adapter]]
        game = os.getenv("DRESSMAKER_GAME_DIRECTORY")
        if game:
            managed = Path(game) / "Dressmaker_Data/Managed"
            framework = managed / "Framework.dll"
            if hashlib.sha256(framework.read_bytes()).hexdigest() != "c9739ac0f6d7db58596b80e20f968118f0e83d4e992da8c1ecbf95e2ec031460":
                raise RuntimeError("Unverified game reader")
            native = cls.directory / "native.exe"
            subprocess.run([*args, f"/out:{native}", f"/r:{framework}", f"/r:{managed / 'netstandard.dll'}",
                            *sources], check=True)
            cls.drivers.append([native, managed])

    def check_content(self, save, selected=(), stock=()):
        source = self.directory / "input.json"
        options = self.directory / "options.json"
        source.write_bytes((save if isinstance(save, str) else json.dumps(save, indent=2)).encode("utf-8"))
        options.write_text(json.dumps({"Selected": list(selected), "Stock": list(stock)}), encoding="utf-8")
        results = []
        for exe, *paths in self.drivers:
            p = subprocess.run([exe, source, options, *paths], capture_output=True, text=True,
                               encoding="utf-8", timeout=20)
            results.append((p.returncode, p.stderr.strip() if p.returncode else json.loads(p.stdout)))
        for result in results[1:]:
            self.assertEqual(results[0], result)
        code, value = results[0]
        if code:
            raise ValueError(value)
        return value

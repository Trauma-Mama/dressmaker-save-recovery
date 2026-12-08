"""Look up the exact identity of a saved commission in a disposable loader cache."""
import hashlib
import json
import os
from pathlib import Path
import subprocess
import tempfile
import unittest


ROOT = Path(__file__).resolve().parents[1]
# StoryAssetRegistry.Register uses the same input and 14-byte digest in loaders 0.7.10 and 0.8.0.
GUID = "c0f0a31cc13b0b7628888a4028bf7eab"
NAME = "example-story.daywear"


def commission(local_id):
    return {"id": local_id, "name": "A day dress", "client": "Rose"}


def manifest(pack, *ids):
    return json.dumps({"id": pack, "commissions": [commission(local_id) for local_id in ids]})


DRIVER = """
using System;
class CacheCheck {
    static int Main(string[] args) {
        var cache = new QuestStoryCache(args[0]);
        var match = cache.Find(args[1], args[2]);
        if (match != null) Console.WriteLine(match.PackId + "\\t" + match.ManifestPath);
        return 0;
    }
}
"""


@unittest.skipUnless(os.name == "nt", "Windows cache folders")
class StoryCacheTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        temp = tempfile.TemporaryDirectory()
        cls.addClassCleanup(temp.cleanup)
        build = Path(temp.name)
        cls.exe = build / "check.exe"
        driver = build / "check.cs"
        driver.write_text(DRIVER, encoding="ascii")
        compiler = Path(os.environ["WINDIR"]) / "Microsoft.NET/Framework64/v4.0.30319/csc.exe"
        sources = [ROOT / "player" / name for name in (
            "QuestStoryCache.cs", "RecoveryFiles.cs", "RecoveryFiles.Trials.cs", "WindowsPath.cs", "WindowsCatalog.cs",
            "WindowsCatalogIndex.g.cs", "WindowsSaveSlots.cs",
        )]
        subprocess.run([compiler, "/nologo", "/warnaserror+", "/main:CacheCheck",
                        "/r:System.Web.Extensions.dll", f"/out:{cls.exe}", driver, *sources,
                        ROOT / "integration/LegacyFabricRecovery.cs", ROOT / "tests/hosted/StockJsonAdapter.cs"],
                       check=True)

    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name)
        self.cache = self.root / "BepInEx/config/DressmakerMods/story-cache"

    def write_manifest(self, pack, raw):
        path = self.cache / pack / "mod.json"
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text(raw, encoding="utf-8")
        return path

    def find(self, guid=GUID, name=NAME):
        result = subprocess.run([self.exe, self.root, guid, name], check=True,
                                capture_output=True, text=True, timeout=10)
        return result.stdout.strip()

    def test_cache_match_requires_both_exact_name_and_loader_guid(self):
        path = self.write_manifest("example-story", manifest("example-story", "daywear"))
        self.assertEqual(self.find(), f"example-story\t{path}")
        path.write_bytes(b"\xef\xbb\xbf" + path.read_bytes())
        self.assertEqual(self.find(), f"example-story\t{path}")
        self.assertEqual(self.find(guid="0" * 32), "")
        self.assertEqual(self.find(name=NAME.upper()), "")
        self.assertEqual(self.find(name="../daywear"), "")
        self.assertEqual(self.find(guid=GUID, name=GUID + "," + NAME), "")

    def test_unreadable_and_ambiguous_manifests_give_no_match(self):
        self.assertEqual(self.find(), "")
        valid = manifest("example-story", "daywear")
        for raw in ["{", "null", manifest("other", "daywear"), manifest("example-story", "daywear", "daywear"),
                    valid.replace('"id": "example-story"', '"id":"example-story","id":"example-story"'),
                    '{"id":"example-story","commissions":[{"id":"daywear"}]}',
                    manifest("example-story", "Daywear"), valid + "{}",
                    " " * (4 * 1024 * 1024 + 1)]:
            with self.subTest(raw=raw[:80]):
                self.write_manifest("example-story", raw)
                self.assertEqual(self.find(), "")

    def test_dotted_ids_require_one_unique_pack(self):
        full = "example.story.daywear"
        guid = "c0f0" + hashlib.sha256(("dressmaker-story:QuestDefinition:" + full).encode()).hexdigest()[:28]
        path = self.write_manifest("example.story", manifest("example.story", "daywear"))
        self.assertEqual(self.find(guid, full), f"example.story\t{path}")
        self.write_manifest("example", manifest("example", "story.daywear"))
        self.assertEqual(self.find(guid, full), "")

    def test_valid_commission_survives_unrelated_incomplete_or_duplicate_entries(self):
        other_entries = [None, 4, {}, {"id": "unfinished", "client": "Rose"},
                         {"id": "missing-client", "name": "A dress", "client": None},
                         {"id": "wrong-type", "client": {"name": "Rose"}},
                         commission("other"), commission("other")]
        path = self.write_manifest("example-story", json.dumps({
            "id": "example-story", "commissions": [*other_entries, commission("daywear")],
        }))
        self.assertEqual(self.find(), f"example-story\t{path}")

    def test_requested_id_must_be_unique_even_if_one_duplicate_is_incomplete(self):
        complete, unfinished = commission("daywear"), {"id": "daywear", "client": "Rose"}
        for entries in ([complete, unfinished], [unfinished, complete], [complete] * 3):
            with self.subTest(entries=entries):
                self.write_manifest("example-story", json.dumps({"id": "example-story", "commissions": entries}))
                self.assertEqual(self.find(), "")

    def test_ignores_linked_cache_pack(self):
        outside = self.root / "outside"
        outside.mkdir()
        (outside / "mod.json").write_text(manifest("example-story", "daywear"))
        self.cache.mkdir(parents=True)
        subprocess.run(["cmd", "/d", "/c", "mklink", "/j", self.cache / "example-story", outside],
                       check=True, capture_output=True)
        self.assertEqual(self.find(), "")

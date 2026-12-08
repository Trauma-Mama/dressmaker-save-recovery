"""Check which saved commissions can use a cache-only historical definition."""
import hashlib
import json
import os
from pathlib import Path
import subprocess
import tempfile
import unittest


ROOT = Path(__file__).resolve().parents[1]
NAME = "example.story-starter.rose_daywear"


def reference(name):
    digest = hashlib.sha256(("dressmaker-story:QuestDefinition:" + name).encode()).hexdigest()
    return "c0f0" + digest[:28] + "," + name


ROSE = reference(NAME)
DRIVER = """
using System;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
class CheckArchive {
    static void Main(string[] args) {
        if (args.Length == 3)
            AppDomain.CurrentDomain.AssemblyResolve += (sender, e) => {
                string path = Path.Combine(args[2], new AssemblyName(e.Name).Name + ".dll");
                return File.Exists(path) ? Assembly.LoadFrom(path) : null;
            };
        Read(args);
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Read(string[] args) {
        var scan = new LegacyContentScan(File.ReadAllText(args[0]),
            (category, id) => category == "Accessory" && id == "c0f044facdb8d234abc49db217dff033", true);
        ArchivedQuestReference entry;
        if (!ArchivedQuestReference.ForSave(scan).TryGetValue(args[1], out entry)) return;
        Console.WriteLine(entry.FolderName);
        Console.Write(entry.Manifest);
    }
}
"""


@unittest.skipUnless(os.name == "nt", "Windows save reader")
class ArchiveIdentityTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        temp = tempfile.TemporaryDirectory(prefix="Dressmaker archive tests ")
        cls.addClassCleanup(temp.cleanup)
        cls.work = Path(temp.name)
        driver = cls.work / "CheckArchive.cs"
        driver.write_text(DRIVER, encoding="ascii")
        adapter = cls.work / "check.exe"
        compiler = Path(os.environ["WINDIR"]) / "Microsoft.NET/Framework64/v4.0.30319/csc.exe"
        sources = [ROOT / "player" / f for f in (
            "ArchivedQuestReference.cs", "QuestStoryCache.cs", "RecoveryFiles.cs", "RecoveryFiles.Trials.cs", "WindowsPath.cs",
            "WindowsCatalog.cs", "WindowsCatalogIndex.g.cs", "WindowsSaveSlots.cs")]
        compile_args = [compiler, "/nologo", "/main:CheckArchive", "/r:System.Web.Extensions.dll"]
        sources = [driver, *sources, *sorted((ROOT / "integration").glob("*.cs"))]
        subprocess.run([*compile_args, f"/out:{adapter}", *sources, ROOT / "tests/hosted/StockJsonAdapter.cs"], check=True)
        cls.drivers = [[adapter]]
        game = os.getenv("DRESSMAKER_GAME_DIRECTORY")
        if game:
            managed = Path(game) / "Dressmaker_Data/Managed"
            framework = managed / "Framework.dll"
            if hashlib.sha256(framework.read_bytes()).hexdigest() != "c9739ac0f6d7db58596b80e20f968118f0e83d4e992da8c1ecbf95e2ec031460":
                raise RuntimeError("Unverified game save reader")
            native = cls.work / "native.exe"
            subprocess.run([*compile_args, f"/out:{native}", f"/r:{framework}", f"/r:{managed / 'netstandard.dll'}",
                            *sources], check=True)
            cls.drivers.append([native, managed])

    def lookup(self, completed, active=(), extra=None, guid=ROSE[:32]):
        source = self.work / "player.json"
        data = {"FILE_FORMAT": 1, "gold": 200, "playerName": "Ada", "activeCommissions": list(active),
                "completedQuests": completed}
        data.update(extra or {})
        raw = json.dumps(data).encode()
        source.write_bytes(raw)
        results = [subprocess.run([exe, source, guid, *paths], capture_output=True, text=True, check=True).stdout
                   for exe, *paths in self.drivers]
        for native in results[1:]:
            self.assertEqual(native, results[0])
        self.assertEqual(source.read_bytes(), raw)
        return results[0]

    def test_produces_the_exact_archive_manifest_from_the_native_trial(self):
        records = [{"questDefinition": ROSE, "outcome": outcome}
                   for outcome in ["Succeeded,2", "Failed,1", "Excelled,3"]]
        folder, manifest = self.lookup(records).split("\n", 1)
        self.assertEqual(folder, "~dressmaker-recovery-" + hashlib.sha256(ROSE.encode()).hexdigest())
        self.assertEqual(hashlib.sha256(manifest.encode()).hexdigest(),
                         "a6ac185d6fd7f6de8ea0983de8b2a9280b18a236679735c4be2e2750cb1f27f4")
        data = json.loads(manifest)
        quest, = data["commissions"]
        self.assertEqual(data["id"] + "." + quest["id"], NAME)
        self.assertEqual(quest["name"], "Recovered commission (" + NAME + ")")

    def test_an_active_matching_quest_or_an_unknown_outcome_requires_real_story_data(self):
        record = {"questDefinition": ROSE, "outcome": "Succeeded,2"}
        self.assertEqual(self.lookup([record], active=[record]), "")
        for outcome in [None, "NotCompleted,0", "Failed,2", 2]:
            with self.subTest(outcome=outcome):
                self.assertEqual(self.lookup([dict(record, outcome=outcome)]), "")

    def test_requires_a_consistent_name_verified_against_its_guid(self):
        record = {"questDefinition": ROSE, "outcome": "Succeeded,2"}
        for other in [ROSE[:32], ROSE[:33] + "unrelated.daywear", reference(NAME.upper()), 123]:
            with self.subTest(other=other):
                self.assertEqual(self.lookup([record, dict(record, questDefinition=other)]), "")
        for name in ["daywear", "CON.pattern", "bad/pack.dress", "a" * 65 + ".dress", "mod.bad<name"]:
            bad = reference(name)
            self.assertEqual(self.lookup([dict(record, questDefinition=bad)], guid=bad[:32]), "")

    def test_unresolved_story_objects_outside_the_quest_definition_block_generation(self):
        record = {"questDefinition": ROSE, "outcome": "Succeeded,2"}
        client = "c0f0" + "1" * 28 + ",custom.client"
        self.assertEqual(self.lookup([dict(record, dressRecipient=client)]), "")
        self.assertEqual(self.lookup([record], extra={"characterRelationships": {"@Keys": [client], "@Values": [2]}}), "")
        self.assertTrue(self.lookup([record], extra={"characterRelationships": {
            "@Keys": ["cebf9d5aca88a47b890cd7fc2d47d98b,Rose"], "@Values": [1]}}))

    def test_stock_accessory_with_the_same_guid_prefix_as_a_modded_quest_is_safe(self):
        record = {"questDefinition": ROSE, "outcome": "Succeeded,2"}
        silk_flower = "c0f044facdb8d234abc49db217dff033,Silk Flower C Pink"
        self.assertTrue(self.lookup([record], extra={"unlockedAccessories": [silk_flower]}))

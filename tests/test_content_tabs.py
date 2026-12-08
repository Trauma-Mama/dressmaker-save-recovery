"""Exercise all four review tabs on a private desktop and check the exported save."""

import copy
import json
import subprocess

from test_player_game_discovery import PackagedPlayerCase
from test_repair import FALLBACK, OTHER_MOD, STOCK, legacy_fixture
from test_steam_discovery import create_junction


LOOSE = "dc503720fbe34a4b8281bd19673c3ed8,Unused Bodice"
FITTED = "b729906ae6494ebd9c7bffc9633f8dc1,Fitted Bodice"
CUFF = "ac104430dc65427cbb488b8704b29488,Beaded Cuff"
BOW = "b8af571200cb46e6bff5ceb24ecbd9e7,Ribbon Bow"
QUEST = "e381d2600fa64d13bd71e94077cf0753,Spring Request"


class ContentTabsTests(PackagedPlayerCase):
    def test_player_can_export_an_archive_reference_without_editing_the_save(self):
        root = self.root / "archived-commission"
        root.mkdir()
        (root / "Dressmaker.exe").touch()
        data_dir = root / "Dressmaker_Data"
        create_junction(data_dir, self.game / "Dressmaker_Data")
        self.addCleanup(data_dir.rmdir)
        source = root / "player.json"
        quest = "c0f0a1d98b3c112a701dc21b9548a4b1,example.story-starter.rose_daywear"
        save = {"FILE_FORMAT": 1, "playerName": "Archive test", "gold": 200, "activeCommissions": [],
                "completedQuests": [{"questDefinition": quest, "outcome": "Succeeded,2",
                                     "dress": {"panelStates": []}, "sketchbookPlacements": [],
                                     "thumbnailGuid": "fb928e8fd1b14a1b8edb9761c6da5c68"}]}
        source.write_text(json.dumps(save, indent=2), encoding="utf-8")
        output = self.root / "archive-export"
        run = subprocess.run([self.check, self.player, root, source, root, output, "archive-export"],
                             capture_output=True, text=True, timeout=40)
        self.assertEqual(run.returncode, 0, run.stdout + run.stderr)
        manifest, = output.glob("*/story-cache/~dressmaker-recovery-*/mod.json")
        definition = json.loads(manifest.read_bytes())
        commission, = definition["commissions"]
        self.assertEqual(definition["id"] + "." + commission["id"], quest.split(",")[1])
        self.assertEqual(commission["client"], "Rose")
        export = manifest.parents[2]
        self.assertEqual((export / "recovered/player.json").read_bytes(), source.read_bytes())
        self.assertEqual((export / "original/player.json").read_bytes(), source.read_bytes())
        self.assertIn(manifest.parent.name, (export / "report.txt").read_text(encoding="utf-8-sig"))
        self.assertFalse((root / "BepInEx").exists())

    def test_pack_selection_uses_named_occurrences_after_a_bare_fabric_id(self):
        folder = self.root / "mixed-fabric-references"
        folder.mkdir()
        source = folder / "player.json"
        pearl, rose, lace, unconfirmed = (letter * 32 for letter in "abcd")
        data = {
            "FILE_FORMAT": 1, "gold": 200, "playerName": "Mixed references",
            "unlockedFabrics": [pearl, rose + ",Rose Print", lace + ",Working Lace", unconfirmed + ",Another Print"],
            "newFabrics": [pearl + ",Older Pearl Label"],
            "ownedFabricPieces": [{"fabric": pearl + ",Pearl Print", "length": 4.25},
                                  {"fabric": lace + ",Working Lace", "length": 6.5}],
            "activeCommissions": [], "completedQuests": [{"dress": {
                "panelStates": [{"fabric": pearl}, {"fabric": rose + ",Rose Print"}, {"fabric": lace + ",Working Lace"}]}}],
        }
        source.write_bytes(json.dumps(data).encode("utf-8"))
        records = [(pearl, "Pearl Print", "print-pack"), (rose, "Rose Print", "print-pack"),
                   (lace, "Working Lace", "lace-pack"), (unconfirmed, "Different Print", "print-pack")]
        sidecar = source.with_name("player.json.moddata.json")
        sidecar.write_text(json.dumps({"schema": 1, "mods": {}, "content": {
            guid: {"kind": "fabrics", "owner": owner, "name": name} for guid, name, owner in records
        }}), encoding="utf-8")
        output = folder / "export"
        result = subprocess.run([self.check, self.player, self.game, source, self.root, output, "fabric-attribution"],
                                capture_output=True, text=True, timeout=40)
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
        recovered, = output.glob("*/recovered/player.json")
        expected = copy.deepcopy(data)
        del expected["unlockedFabrics"][:2]
        expected["newFabrics"].clear()
        del expected["ownedFabricPieces"][0]
        for panel in expected["completedQuests"][0]["dress"]["panelStates"][:2]:
            panel["fabric"] = FALLBACK
        self.assertEqual(json.loads(recovered.read_bytes()), expected)
        self.assertEqual((recovered.parent.parent / "original/player.json").read_bytes(), source.read_bytes())

    def test_cache_details_and_report_require_a_matching_commission(self):
        # Link only the read-only game data. All simulated loader files stay in this fixture.
        root = self.root / "quest-cache-fixture"
        root.mkdir()
        (root / "Dressmaker.exe").touch()
        data_dir = root / "Dressmaker_Data"
        create_junction(data_dir, self.game / "Dressmaker_Data")
        self.addCleanup(data_dir.rmdir)
        source = root / "player.json"
        save = {"FILE_FORMAT": 1, "playerName": "Quest cache test", "gold": 100, "activeCommissions": [],
                "completedQuests": [{"questDefinition": "c0f0a31cc13b0b7628888a4028bf7eab,example-story.daywear",
                                     "outcome": "Succeeded,2"}]}
        source.write_bytes(json.dumps(save, indent=2).encode("utf-8"))
        manifest = root / "BepInEx/config/DressmakerMods/story-cache/example-story/mod.json"
        manifest.parent.mkdir(parents=True)
        for status, local_id in [("hit", "daywear"), ("miss", "evening")]:
            with self.subTest(cache=status):
                manifest.write_text(json.dumps({"id": "example-story", "commissions": [
                    {"id": local_id, "name": "A day dress", "client": "Rose"},
                    {"id": "unfinished", "client": "Rose"}]}), encoding="utf-8")
                output = self.root / ("quest-cache-" + status)
                result = subprocess.run([self.check, self.player, root, source, root, output, "quest-cache-" + status],
                                        capture_output=True, text=True, timeout=40)
                self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
                recovered, = output.glob("*/recovered/player.json")
                self.assertEqual(recovered.read_bytes(), source.read_bytes())
                report = (recovered.parent.parent / "report.txt").read_text(encoding="utf-8-sig")
                self.assertEqual("Cached story pack: example-story" in report, status == "hit")

    def test_export_combines_choices_and_preserves_the_commission(self):
        source = self.root / "tab-fixture" / "player.json"
        source.parent.mkdir()
        data = legacy_fixture()
        data.update(unlockedPatterns=[LOOSE, FITTED], unlockedAccessories=[CUFF, BOW],
                    ownedAccessories={"@Keys": [CUFF, BOW], "@Values": [4.25, 2]})
        completed = data["completedQuests"][0]
        completed["questDefinition"] = QUEST
        completed["outcome"] = "Succeeded,2"
        completed["dress"].update(bodiceDefinition=FITTED, accessoryStates=[
            {"definition": CUFF, "scale": 0.85}, {"definition": BOW, "scale": 1.25}])
        source.write_bytes(json.dumps(data, indent=2).encode("utf-8"))
        original = source.read_bytes()
        output = self.root / "tab-export"
        cmd = [self.check, self.player, self.game, source, self.root, output, "content-tabs"]
        result = subprocess.run(cmd, capture_output=True, text=True, timeout=40)
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
        recovered, = output.glob("*/recovered/player.json")
        folder = recovered.parent.parent
        expected = copy.deepcopy(data)
        expected.update(unlockedPatterns=[FITTED], unlockedAccessories=[BOW],
                        ownedAccessories={"@Keys": [BOW], "@Values": [2]},
                        unlockedFabrics=[STOCK, OTHER_MOD], newFabrics=[])
        del expected["ownedFabricPieces"][1]
        del expected["completedQuests"][0]["dress"]["accessoryStates"][0]
        for collection in ("completedQuests", "activeCommissions"):
            record = expected[collection][0]
            record["dress"]["panelStates"][0]["fabric"] = FALLBACK
            record["sketchbookPlacements"][0]["fabric"] = FALLBACK
        expected["orphanedCutouts"][0]["panelStates"][0]["fabric"] = FALLBACK
        self.assertEqual(json.loads(recovered.read_bytes()), expected)
        self.assertEqual((folder / "original/player.json").read_bytes(), original)
        self.assertEqual(source.read_bytes(), original)
        report = (folder / "report.txt").read_text(encoding="utf-8-sig")
        for field in ("$.unlockedPatterns[0]", "$.ownedAccessories.@Keys[0]",
                      "$.completedQuests[0].dress.accessoryStates[0].definition",
                      "$.completedQuests[0].dress.panelStates[0].fabric"):
            self.assertIn(field, report)

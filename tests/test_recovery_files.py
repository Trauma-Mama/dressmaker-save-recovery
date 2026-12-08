"""Exercise the real Windows export and trial filesystem code in disposable profiles."""

import json
import os
from pathlib import Path
import shutil
import subprocess
import tempfile
import unittest


PHOTO = "ab" * 16
MISSING = "cd" * 16
ACCOUNT = "76561198000000001"


@unittest.skipUnless(os.name == "nt", "Windows filesystem semantics")
class RecoveryFileTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        value = os.environ.get("DRESSMAKER_GAME_DIRECTORY")
        if not value:
            raise unittest.SkipTest("Set DRESSMAKER_GAME_DIRECTORY to a verified Windows game root")
        cls.game = Path(value).resolve()
        managed = cls.game / "Dressmaker_Data/Managed"
        tmp = tempfile.TemporaryDirectory(prefix="recovery file tests build ")
        cls.addClassCleanup(tmp.cleanup)
        build = Path(tmp.name)
        root = Path(__file__).resolve().parents[1]
        cls.driver = build / "file-check.exe"
        cls.surrogate = build / "Dressmaker.exe"
        csc = str(Path(os.environ["WINDIR"]) / "Microsoft.NET/Framework64/v4.0.30319/csc.exe")
        sources = [*sorted((root / "integration").glob("*.cs")), "player/WindowsCatalog.cs",
                   "player/WindowsCatalogIndex.g.cs", "player/WindowsSaveSlots.cs", "player/WindowsPath.cs",
                   "player/RecoveryFiles.cs", "player/RecoveryFiles.Trials.cs", "player/RecoveryReview.cs",
                   "player/QuestStoryCache.cs", "player/ArchivedQuestReference.cs",
                   "tests/hosted/RecoveryFilesCheck.cs"]
        subprocess.run([csc, "/nologo", f"/out:{cls.driver}", "/r:System.Web.Extensions.dll",
                        f"/r:{managed / 'Framework.dll'}", f"/r:{managed / 'netstandard.dll'}",
                        *map(str, (root / path for path in sources))], check=True)
        surrogate = build / "Surrogate.cs"
        surrogate.write_text("class Dummy { static void Main() { System.Threading.Thread.Sleep(10000); } }")
        subprocess.run([csc, "/nologo", f"/out:{cls.surrogate}", str(surrogate)], check=True)

    def setUp(self):
        tmp = tempfile.TemporaryDirectory(prefix="disposable recovery profile ")
        self.addCleanup(tmp.cleanup)
        self.root = Path(tmp.name)
        self.live = self.root / "disposable-game-saves"
        self.live.mkdir()
        self.dest = self.root / "export"
        self.src = self.root / "backup/player2.json"
        self.src.parent.mkdir()
        self.sidecar = self.src.with_name(self.src.name + ".moddata.json")
        self.sidecar.write_bytes(b'{"pack":["original bytes"]}\n')
        self.pic = self.src.parent / "thumbnails" / (PHOTO + ".png")
        self.pic.parent.mkdir()
        self.pic.write_bytes(b"original thumbnail bytes")
        (self.pic.parent / ("ef" * 16 + ".png")).write_bytes(b"unrelated player photo")
        payload = {"FILE_FORMAT": 1, "gold": 200, "unlockedFabrics": [],
                   "completedQuests": [{"thumbnailGuid": PHOTO}, {"thumbnailGuid": "None"}],
                   "activeCommissions": [{"thumbnailGuid": PHOTO}, {"thumbnailGuid": MISSING}]}
        self.src.write_bytes(b"\xef\xbb\xbf" + json.dumps(payload, indent=2).encode("utf-8"))
        self.candidate = self.root / "reviewed.json"
        self.candidate.write_bytes(self.src.read_bytes().replace(b'"gold": 200', b'"gold": 199'))
        # A historical timestamp makes a reset to the current time easy to detect.
        os.utime(self.src, ns=(1790000000123456700, 1790000000123456700))

    def command(self, mode, *, dest=None):
        return [str(self.driver), str(self.game), str(self.src), str(self.candidate), str(dest or self.dest),
                str(self.live), mode, str(self.surrogate)]

    def execute(self, mode, *, ok=True, dest=None):
        result = subprocess.run(self.command(mode, dest=dest), capture_output=True, text=True, timeout=30)
        self.assertEqual(result.returncode == 0, ok, result.stderr + result.stdout)
        self.assertFalse(list(self.root.rglob(".dressmaker-recovery-*")))
        return result

    def trial(self, mode, *args, account=ACCOUNT, dest=None, expected=0):
        result = subprocess.run([*self.command(mode, dest=dest), account, *args],
                                capture_output=True, text=True, timeout=35)
        self.assertEqual(result.returncode, expected, result.stdout + result.stderr)
        return result.stdout

    def interrupt(self, checkpoint):
        self.trial("trial-interrupt", "1", checkpoint, expected=86)
        record, = json.loads(self.trial("trial-inspect"))
        self.assertEqual(record["SlotIndex"], 1)
        self.assertTrue(record["CanResume"], record["Message"])
        return record["TransactionId"]

    def test_export_and_trial_preserve_evidence_and_use_only_referenced_pngs(self):
        original = self.src.read_bytes()
        result = self.execute("install")
        receipt = json.loads(result.stdout.splitlines()[0])
        self.assertEqual(receipt["MissingThumbnails"], [MISSING])
        self.assertTrue(receipt["HasSidecar"])
        self.assertEqual((self.dest / "original/player.json").read_bytes(), original)
        self.assertEqual((self.dest / "recovered/player.json").read_bytes(), self.candidate.read_bytes())
        self.assertEqual((self.live / "player1.json").read_bytes(), self.candidate.read_bytes())
        for path in [self.dest / "original/player.json", self.dest / "recovered/player.json", self.live / "player1.json"]:
            self.assertEqual(path.stat().st_mtime_ns, self.src.stat().st_mtime_ns)
        for path in [self.dest / "original/player.json.moddata.json", self.dest / "recovered/player.json.moddata.json",
                     self.live / "player1.json.moddata.json"]:
            self.assertEqual(path.read_bytes(), self.sidecar.read_bytes())
        for folder in [self.dest / "original", self.dest / "recovered", self.live]:
            self.assertEqual([p.name for p in (folder / "thumbnails").iterdir()], [self.pic.name])
            self.assertEqual((folder / "thumbnails" / self.pic.name).read_bytes(), self.pic.read_bytes())
        self.assertIn("Changed one panel.", (self.dest / "report.txt").read_text())
        self.assertEqual(self.src.read_bytes(), original)

    def test_missing_sidecar_stays_absent_and_identical_thumbnail_is_reused(self):
        self.sidecar.unlink()
        existing = self.live / "thumbnails" / self.pic.name
        existing.parent.mkdir()
        existing.write_bytes(self.pic.read_bytes())
        before = existing.stat().st_mtime_ns
        self.execute("install")
        self.assertEqual(existing.stat().st_mtime_ns, before)
        self.assertFalse((self.live / "player1.json.moddata.json").exists())

    def test_named_save_backup_uses_its_own_plugin_generation(self):
        self.check_named_backup(".json.bak")

    def test_mixed_case_backup_uses_rotated_companion_even_with_conflicting_active_files(self):
        self.check_named_backup(".JSON.BaK")

    def test_backup_without_its_rotated_companion_keeps_unrelated_generations_out(self):
        self.src = self.src.with_suffix(".JSON.BAK")
        self.src.write_bytes(self.candidate.read_bytes())
        self.src.with_name(self.src.name + ".moddata.json").write_bytes(b"unrelated renamed file")
        self.execute("pack-install")
        self.assertTrue(self.sidecar.is_file())
        for folder in (self.dest / "original", self.dest / "recovered", self.live):
            self.assertFalse(list(folder.glob("*.moddata.json*")))

    def check_named_backup(self, suffix):
        self.src = self.src.with_suffix(suffix)
        guid = "de" * 16
        original = json.dumps({"FILE_FORMAT": 1, "gold": 250, "completedQuests": [],
                               "activeCommissions": [], "unlockedFabrics": [guid + ",CottonPrint"]}).encode()
        self.src.write_bytes(original)
        metadata = {"schema": 1, "mods": {"example/state": {"version": 2, "data": {"progress": 17}}},
                    "content": {guid: {"name": "CottonPrint", "kind": "fabrics",
                                       "owner": "example", "modName": "Test Pack"}}}
        data = json.dumps(metadata).encode()
        companion = self.src.with_name("player2.json.moddata.json.bak")
        companion.write_bytes(data)
        self.sidecar.write_bytes(b'{"schema":1,"mods":{"active/generation":{}}}')
        self.src.with_name("player2.json.bak.moddata.json").write_bytes(b"unrelated renamed file")
        self.execute("pack-attributed-install")
        for path in [self.dest / "original/player.json.moddata.json",
                     self.dest / "recovered/player.json.moddata.json", self.live / "player1.json.moddata.json"]:
            self.assertEqual(path.read_bytes(), data)
            self.assertEqual(path.stat().st_mtime_ns, companion.stat().st_mtime_ns)
        self.assertEqual((self.dest / "original/player.json").read_bytes(), original)
        self.assertEqual(self.src.read_bytes(), original)
        self.assertEqual(companion.read_bytes(), data)
        self.assertEqual(json.loads((self.live / "player1.json").read_bytes())["unlockedFabrics"], [])
        self.assertIn("player2.json.moddata.json.bak as player.json.moddata.json",
                      (self.dest / "report.txt").read_text(encoding="utf-8").lower())

    def make_story_game(self, *, real_loader=True, parent=None):
        installed = self.game
        self.game = (parent or self.root) / "disposable game"
        data = self.game / "Dressmaker_Data"
        (data / "Managed").mkdir(parents=True)
        for name in ("globalgamemanagers.assets", "resources.assets", "Managed/Assembly-CSharp.dll",
                     "Managed/Framework.dll", "Managed/UnityEngine.CoreModule.dll", "Managed/netstandard.dll"):
            src = installed / "Dressmaker_Data" / name
            dst = data / name
            try:
                os.link(src, dst)
            except OSError:  # Different volumes
                shutil.copy2(src, dst)
        dll = self.game / "BepInEx/plugins/DressmakerMods.dll"
        dll.parent.mkdir(parents=True)
        if real_loader:
            source = Path(os.environ.get("DRESSMAKER_MOD_LOADER_DLL", installed / "BepInEx/plugins/DressmakerMods.dll"))
            if not source.is_file():
                self.skipTest("Set DRESSMAKER_MOD_LOADER_DLL to Yuuma's Windows 0.8.0 DLL")
            shutil.copy2(source, dll)
        else:
            dll.write_bytes(b"unrecognized loader version")
        return self.game / "BepInEx/config/DressmakerMods/story-cache"

    def test_story_companion_export_and_slot_trial_leave_game_cache_untouched(self):
        cache = self.make_story_game(real_loader=False)
        self.assertEqual(self.execute("story-trial").stdout.strip(), "True")
        self.assertFalse(cache.exists())
        self.assertTrue((self.live / "player1.json").exists())
        self.assertFalse((self.live / "story-cache").exists())
        story = self.dest / "story-cache"
        names = ["~dressmaker-recovery-" + c * 64 for c in "ab"]
        self.assertEqual(sorted(x.name for x in story.iterdir()), names)
        self.assertEqual((story / names[0] / "mod.json").read_bytes(), '{"id":"sample","name":"Café one"}'.encode())
        report = (self.dest / "report.txt").read_text(encoding="utf-8")
        self.assertTrue(all(name in report for name in names))

    def test_long_story_paths_export_verify_and_install(self):
        parent = self.root
        while len(str(parent)) < 140:
            parent /= "Community recovery workshop"
        cache = self.make_story_game(parent=parent)
        while len(str(parent)) < 265:
            parent /= "Dressmaker commissions"
        parent.mkdir(parents=True, exist_ok=True)
        self.dest = parent / "Recovered copy"
        self.execute("story-long")
        for exported in (self.dest / "story-cache").glob("*/mod.json"):
            installed = cache / exported.parent.name / "mod.json"
            self.assertGreater(len(str(installed)), 260)
            self.assertEqual(installed.read_bytes(), exported.read_bytes())
        self.assertEqual(len(list(cache.glob("*/mod.json"))), 2)
        self.assertEqual((self.live / "player1.json").read_bytes(), self.candidate.read_bytes())

    def test_story_export_in_a_normal_project_folder_with_long_staged_names(self):
        parent = self.root / ("w" * (130 - len(str(self.root))))
        parent.mkdir()
        dest = parent / "Dressmaker recovery 2026-12-07 180501 12345"
        self.execute("story-export", dest=dest)
        manifests = list((dest / "story-cache").glob("*/mod.json"))
        self.assertEqual(len(manifests), 2)
        self.assertTrue(all(len(str(f)) > 260 for f in manifests))

    def test_overlong_file_name_explains_how_to_select_a_usable_folder(self):
        dest = self.root / ("x" * 256) / "recovery"
        result = self.execute("story-export", dest=dest, ok=False)
        self.assertIn("shorten the file or folder name", result.stderr)

    def test_long_path_normalization_still_blocks_export_into_live_saves(self):
        dest = self.live / ("a" * 160) / ".." / ("b" * 90) / ".." / "forbidden"
        self.assertGreater(len(str(dest)), 260)
        self.assertIn("Export outside the live save", self.execute("story-export", dest=dest, ok=False).stderr)
        self.assertFalse(any(self.live.iterdir()))

    def test_story_export_rejects_unbounded_content_and_unsafe_names(self):
        for mode in ("story-invalid-name", "story-oversize"):
            with self.subTest(mode=mode):
                self.execute(mode, ok=False)
                self.assertFalse(self.dest.exists())

    def test_story_explicit_install_is_idempotent_and_preserves_existing_folders(self):
        cache = self.make_story_game()
        original = cache / "original.story/mod.json"
        original.parent.mkdir(parents=True)
        original.write_text("real pack")
        self.execute("story-install")
        for manifest in (self.dest / "story-cache").glob("*/mod.json"):
            live = cache / manifest.parent.name / "mod.json"
            self.assertEqual(live.read_bytes(), manifest.read_bytes())
        self.assertEqual(original.read_text(), "real pack")
        self.assertFalse(any(self.live.iterdir()))

    def test_story_refuses_an_unrecognized_loader_build(self):
        cache = self.make_story_game(real_loader=False)
        self.assertIn("0.8.0", self.execute("story-install", ok=False).stderr)
        self.assertFalse(cache.exists())

    def test_story_refuses_changed_manifest_and_empty_selection(self):
        cache = self.make_story_game()
        self.assertIn("Export file changed", self.execute("story-tamper", ok=False).stderr)
        self.assertFalse(cache.exists())
        self.assertIn("no story references", self.execute("story-none", dest=self.root / "second", ok=False).stderr)

    def test_story_interrupted_install_removes_its_files_and_empty_parent_directories(self):
        self.make_story_game()
        self.assertIn("Interrupted", self.execute("story-failure", ok=False).stderr)
        self.assertFalse((self.game / "BepInEx/config").exists())

    def test_story_install_rolls_back_if_dressmaker_starts(self):
        self.make_story_game()
        self.assertIn("Close Dressmaker", self.execute("story-launch", ok=False).stderr)
        self.assertFalse((self.game / "BepInEx/config").exists())

    def test_story_racing_cache_writer_keeps_its_own_manifest(self):
        cache = self.make_story_game()
        self.assertIn("already exists", self.execute("story-race", ok=False).stderr)
        self.assertEqual([p.parent.name for p in cache.glob("*/mod.json")], ["~dressmaker-recovery-" + "b" * 64])
        self.assertEqual(next(cache.glob("*/mod.json")).read_text(), "someone else's file")

    def test_story_refuses_a_junction_in_the_cache_path(self):
        cache = self.make_story_game()
        cache.parent.mkdir(parents=True)
        outside = self.root / "other data"
        outside.mkdir()
        subprocess.run(["cmd.exe", "/d", "/c", "mklink", "/j", str(cache), str(outside)],
                       capture_output=True, check=True)
        try:
            self.assertIn("reparse point", self.execute("story-install", ok=False).stderr)
            self.assertFalse(any(outside.iterdir()))
        finally:
            cache.rmdir()

    def test_unreadable_primary_and_valid_plugin_fallback_reach_the_trial_slot_together(self):
        primary = b'{"schema":1,"mods":'
        good = b'{"schema":1,"mods":{"example/state":{"version":2,"data":{"progress":17}}},"content":{}}'
        self.sidecar.write_bytes(primary)
        fallback = self.sidecar.with_suffix(".json.bak")
        fallback.write_bytes(good)
        self.execute("pack-install")
        for folder, slot in [(self.dest / "original", "player"), (self.dest / "recovered", "player"),
                             (self.live, "player1")]:
            self.assertEqual((folder / (slot + ".json.moddata.json")).read_bytes(), primary)
            copy = folder / (slot + ".json.moddata.json.bak")
            self.assertEqual(copy.read_bytes(), good)
            self.assertEqual(copy.stat().st_mtime_ns, fallback.stat().st_mtime_ns)
        self.assertEqual(self.sidecar.read_bytes(), primary)
        self.assertEqual(fallback.read_bytes(), good)
        self.assertIn("Mod loader fallback: copied player2.json.moddata.json.bak",
                      (self.dest / "report.txt").read_text(encoding="utf-8"))

    def test_fallback_alone_stays_a_backup(self):
        self.sidecar.unlink()
        fallback = self.sidecar.with_suffix(".json.bak")
        fallback.write_bytes(b'{"schema":1,"mods":{}}')
        self.execute("pack-install")
        self.assertFalse((self.live / "player1.json.moddata.json").exists())
        self.assertEqual((self.live / "player1.json.moddata.json.bak").read_bytes(), fallback.read_bytes())
        self.assertIn("only when a primary plugin file exists", (self.dest / "report.txt").read_text(encoding="utf-8"))

    def test_fallback_changes_before_export_require_review(self):
        fallback = self.sidecar.with_suffix(".json.bak")
        for mode in ("pack-fallback-appeared", "pack-fallback-changed", "pack-fallback-removed"):
            with self.subTest(mode=mode):
                if mode != "pack-fallback-appeared":
                    fallback.write_bytes(b'{"schema":1,"mods":{}}')
                self.assertIn("pack information changed", self.execute(mode, ok=False).stderr)
                self.assertFalse(self.dest.exists())
        self.assertIn("Choose the save again", self.execute("late-loader-fallback", ok=False).stderr)
        self.assertFalse(self.dest.exists())

    def test_trial_checks_fallback_integrity_and_rolls_back_owned_files(self):
        self.sidecar.with_suffix(".json.bak").write_bytes(b'{"schema":1,"mods":{}}')
        self.assertIn("Export file changed", self.execute("tamper-fallback", ok=False).stderr)
        self.assertFalse(any(self.live.iterdir()))
        self.execute("race", dest=self.root / "interrupted trial", ok=False)
        self.assertEqual([p.name for p in self.live.iterdir()], ["player1.json"])
        self.assertEqual((self.live / "player1.json").read_text(), "other application's save")

    def test_late_fallback_from_another_writer_reserves_trial_slot(self):
        self.execute("fallback-race", ok=False)
        self.assertEqual([p.name for p in self.live.iterdir()], ["player1.json.moddata.json.bak"])
        self.assertEqual((self.live / "player1.json.moddata.json.bak").read_text(), "other slot's plugin data")

    def test_pack_information_changes_between_review_and_export(self):
        guid = "aa" * 16
        payload = json.loads(self.src.read_bytes().decode("utf-8-sig"))
        payload["unlockedFabrics"] = [guid + ",CustomSilk"]
        original = json.dumps(payload).encode()
        self.src.write_bytes(original)
        pack = {"content": {guid: {"kind": "fabrics", "name": "CustomSilk",
                                   "owner": "test.fabric", "modName": "Test Pack"}}}
        self.candidate.write_text(json.dumps(pack), encoding="utf-8")
        for mode in ("pack-appeared", "pack-changed", "pack-removed"):
            with self.subTest(mode=mode):
                if mode == "pack-appeared":
                    self.sidecar.unlink()
                else:
                    self.sidecar.write_bytes(self.candidate.read_bytes())
                result = self.execute(mode, ok=False)
                self.assertIn("pack information changed", result.stderr)
                self.assertFalse(self.dest.exists())
                self.assertEqual(self.src.read_bytes(), original)
                retry = self.root / ("review again " + mode)
                self.execute("pack-unchanged", dest=retry)
                for copy in ("original", "recovered"):
                    copied = retry / copy / "player.json.moddata.json"
                    if self.sidecar.exists():
                        self.assertEqual(copied.read_bytes(), self.sidecar.read_bytes())
                    else:
                        self.assertFalse(copied.exists())

    def test_loader_file_without_pack_names_is_preserved_and_checked(self):
        for i, contents in enumerate((b'{"legacy":true}', b'old loader data', b' ' * (8 * 1024 * 1024 + 1))):
            with self.subTest(size=len(contents)):
                self.sidecar.write_bytes(contents)
                unchanged = self.root / ("unchanged " + str(i))
                self.execute("pack-unchanged", dest=unchanged)
                for copy in ("original", "recovered"):
                    self.assertEqual((unchanged / copy / "player.json.moddata.json").read_bytes(), contents)
                result = self.execute("pack-opaque-changed", ok=False)
                self.assertIn("pack information changed", result.stderr)
                self.assertFalse(self.dest.exists())

    def test_unreadable_loader_file_cannot_be_reviewed_as_absent(self):
        result = self.execute("pack-locked", ok=False)
        self.assertIn("choose the save again", result.stderr)
        self.assertFalse(self.dest.exists())
        self.execute("pack-unchanged")
        self.assertEqual((self.dest / "recovered/player.json.moddata.json").read_bytes(), self.sidecar.read_bytes())

    def test_loader_file_appearing_while_staging_stops_publication(self):
        self.sidecar.unlink()
        original = self.src.read_bytes()
        result = self.execute("late-loader-file", ok=False)
        self.assertIn("Choose the save again", result.stderr)
        self.assertFalse(self.dest.exists())
        self.assertEqual(self.src.read_bytes(), original)
        self.assertEqual(self.sidecar.read_text(), "{}")

    def test_retired_save_sidecar_is_never_guessed_from_active_filename(self):
        original = self.src
        for suffix in [".v1", ".lastgood", ".v1.20261207-143002.lastgood"]:
            with self.subTest(suffix=suffix):
                self.src = original.with_name(original.name + suffix)
                self.src.write_bytes(original.read_bytes())
                dest = self.root / ("export" + suffix)
                self.execute("export", dest=dest)
                self.assertFalse((dest / "recovered/player.json.moddata.json").exists())
                report = (dest / "report.txt").read_text()
                self.assertIn("may belong to a newer save", report)
                self.assertIn("original mod-loader backup", report)
        self.src.with_name(self.src.name + ".moddata.json").write_bytes(b"matching retired backup")
        dest = self.root / "matching"
        self.execute("export", dest=dest)
        self.assertEqual((dest / "recovered/player.json.moddata.json").read_bytes(), b"matching retired backup")

    def test_concurrent_exports_cannot_replace_each_other(self):
        with subprocess.Popen(self.command("export"), stdout=subprocess.PIPE, stderr=subprocess.PIPE) as a:
            with subprocess.Popen(self.command("export"), stdout=subprocess.PIPE, stderr=subprocess.PIPE) as b:
                a.communicate(timeout=30)
                b.communicate(timeout=30)
        self.assertEqual(sorted([a.returncode, b.returncode]), [0, 1])
        self.assertEqual((self.dest / "original/player.json").read_bytes(), self.src.read_bytes())
        self.assertFalse(list(self.root.rglob(".dressmaker-recovery-*")))

    def test_transient_external_reader_does_not_prevent_export(self):
        self.execute("folderlock")
        self.assertEqual((self.dest / "original/player.json").read_bytes(), self.src.read_bytes())
        self.assertEqual((self.dest / "recovered/player.json").read_bytes(), self.candidate.read_bytes())

    def test_rejects_unreviewed_source_or_thumbnail_set_before_publishing(self):
        self.execute("stale", ok=False)
        self.execute("path-injection", ok=False)
        self.assertFalse(self.dest.exists())
        self.execute("export", ok=False, dest=self.live / "bad destination")
        self.assertFalse(any(self.live.iterdir()))
        self.candidate.write_bytes(self.candidate.read_bytes().replace(MISSING.encode(), ("ff" * 16).encode()))
        self.execute("export", ok=False)
        self.assertFalse(self.dest.exists())

    def test_occupied_slot_and_changed_export_are_rejected(self):
        self.execute("occupied", ok=False)
        self.assertEqual((self.live / "player1.json").read_text(), "current player")
        (self.live / "player1.json").unlink()
        self.execute("tamper", dest=self.root / "second", ok=False)
        self.execute("retime", dest=self.root / "third", ok=False)
        self.assertFalse(any(self.live.iterdir()))

    def test_concurrent_trials_only_one_commits_the_primary(self):
        self.sidecar.unlink()
        self.pic.unlink()
        with subprocess.Popen(self.command("install"), stdout=subprocess.PIPE, stderr=subprocess.PIPE) as a:
            with subprocess.Popen(self.command("install", dest=self.root / "second export"),
                                  stdout=subprocess.PIPE, stderr=subprocess.PIPE) as b:
                a.communicate(timeout=30)
                b.communicate(timeout=30)
        self.assertEqual(sorted([a.returncode, b.returncode]), [0, 1])
        self.assertEqual([p.name for p in self.live.iterdir()], ["player1.json"])
        self.assertEqual((self.live / "player1.json").read_bytes(), self.candidate.read_bytes())
        self.assertFalse(list(self.root.rglob(".dressmaker-recovery-*")))

    def test_conflicting_thumbnail_leaves_existing_data_intact(self):
        conflict = self.live / "thumbnails" / self.pic.name
        conflict.parent.mkdir()
        conflict.write_bytes(b"another slot's image")
        self.execute("install", ok=False)
        self.assertEqual(conflict.read_bytes(), b"another slot's image")
        self.assertEqual([p.name for p in self.live.iterdir()], ["thumbnails"])

    def test_late_competing_primary_or_sidecar_rolls_back_only_our_files(self):
        for mode, name, contents in [("race", "player1.json", "other application's save"),
                                     ("siderace", "player1.json.lastgood", "unrelated backup")]:
            with self.subTest(mode=mode):
                self.execute(mode, dest=self.root / mode, ok=False)
                self.assertEqual([p.name for p in self.live.iterdir()], [name])
                self.assertEqual((self.live / name).read_text(), contents)
                (self.live / name).unlink()

    def test_actual_process_appearing_before_commit_rolls_back(self):
        result = self.execute("launch", ok=False)
        self.assertIn("Close Dressmaker", result.stderr)
        self.assertFalse(any(self.live.iterdir()))

    def test_fresh_process_finishes_each_interrupted_phase(self):
        original_root = self.live
        self.sidecar.with_suffix(".json.bak").write_bytes(b"older loader companion")
        for checkpoint in ("journal-ready", "auxiliary-placed", "primary-placed", "before-cleanup"):
            with self.subTest(checkpoint=checkpoint):
                self.live = original_root / checkpoint
                self.live.mkdir()
                self.dest = self.root / ("export-" + checkpoint)
                primary = self.live / "player1.json"
                tx = self.interrupt(checkpoint)
                self.assertEqual(primary.exists(), checkpoint in ("primary-placed", "before-cleanup"))
                first_identity = primary.stat().st_ino if primary.exists() else None
                self.dest.rename(self.root / ("moved-export-" + checkpoint))
                self.trial("trial-resume", tx)
                if first_identity is not None:
                    self.assertEqual(primary.stat().st_ino, first_identity)
                self.assertEqual(primary.read_bytes(), self.candidate.read_bytes())
                self.assertEqual(primary.stat().st_mtime_ns, self.src.stat().st_mtime_ns)
                self.assertEqual((self.live / "player1.json.moddata.json").read_bytes(), self.sidecar.read_bytes())
                self.assertEqual((self.live / "player1.json.moddata.json.bak").read_bytes(), b"older loader companion")
                self.assertEqual((self.live / "thumbnails" / self.pic.name).read_bytes(), self.pic.read_bytes())
                self.assertEqual(json.loads(self.trial("trial-inspect")), [])
                self.assertFalse(list(self.live.glob(".dressmaker-*")))
                self.trial("trial-resume", tx, expected=1)
                self.assertEqual(primary.read_bytes(), self.candidate.read_bytes())

    def test_resume_can_itself_be_interrupted_and_reuses_the_shared_thumbnail(self):
        shared = self.live / "thumbnails" / self.pic.name
        shared.parent.mkdir()
        shared.write_bytes(self.pic.read_bytes())
        os.utime(shared, ns=(1750000000000000000, 1750000000000000000))
        before = shared.stat()
        tx = self.interrupt("journal-ready")
        self.trial("trial-resume", tx, "auxiliary-placed", expected=86)
        record, = json.loads(self.trial("trial-inspect"))
        self.assertEqual(record["TransactionId"], tx)
        self.trial("trial-resume", tx)
        self.assertEqual((shared.stat().st_ino, shared.stat().st_mtime_ns), (before.st_ino, before.st_mtime_ns))
        self.assertEqual(shared.read_bytes(), self.pic.read_bytes())
        self.assertEqual((self.live / "player1.json").read_bytes(), self.candidate.read_bytes())

    def test_competing_install_and_resumes_preserve_a_single_trial(self):
        tx = self.interrupt("journal-ready")
        self.trial("trial-interrupt", "1", "journal-ready", dest=self.root / "other export", expected=1)
        cmd = [*self.command("trial-resume"), ACCOUNT, tx]
        with subprocess.Popen(cmd, stdout=subprocess.PIPE, stderr=subprocess.PIPE) as first:
            with subprocess.Popen(cmd, stdout=subprocess.PIPE, stderr=subprocess.PIPE) as second:
                logs = [first.communicate(timeout=35), second.communicate(timeout=35)]
        self.assertEqual(sorted((first.returncode, second.returncode)), [0, 1], logs)
        self.assertEqual((self.live / "player1.json").read_bytes(), self.candidate.read_bytes())
        self.assertEqual(json.loads(self.trial("trial-inspect")), [])

    def test_changed_published_file_cannot_be_replaced_or_removed(self):
        tx = self.interrupt("primary-placed")
        sidecar = self.live / "player1.json.moddata.json"
        original = sidecar.read_bytes()
        old_stat = sidecar.stat()
        sidecar.write_bytes(b"changed after the interruption")
        self.trial("trial-resume", tx, expected=1)
        self.assertEqual(sidecar.read_bytes(), b"changed after the interruption")
        replacement = self.root / "different file"
        replacement.write_bytes(original)
        os.utime(replacement, ns=(old_stat.st_mtime_ns, old_stat.st_mtime_ns))
        replacement.replace(sidecar)
        self.assertNotEqual(sidecar.stat().st_ino, old_stat.st_ino)
        self.trial("trial-resume", tx, expected=1)
        self.assertEqual(sidecar.read_bytes(), original)
        self.assertEqual((self.live / "player1.json").read_bytes(), self.candidate.read_bytes())

    def test_migrated_slot_and_other_writers_take_priority_over_resume(self):
        tx = self.interrupt("journal-ready")
        migrated = self.live / "saves" / ACCOUNT / "slot1" / "profile.json"
        migrated.parent.mkdir(parents=True)
        for conflict in (migrated, self.live / "player1.json.lastgood", self.live / "player1.json"):
            with self.subTest(conflict=conflict.name):
                conflict.write_bytes(b"current player progress")
                self.trial("trial-resume", tx, expected=1)
                self.assertEqual(conflict.read_bytes(), b"current player progress")
                conflict.unlink()
        self.trial("trial-resume", tx)
        self.assertEqual((self.live / "player1.json").read_bytes(), self.candidate.read_bytes())

    def test_other_account_and_game_cannot_resume_an_interrupted_trial(self):
        tx = self.interrupt("journal-ready")
        other = "76561198000000002"
        pending, = json.loads(self.trial("trial-inspect", account=other))
        self.assertFalse(pending["CanResume"])
        self.trial("trial-resume", tx, account=other, expected=1)
        original_game = self.game
        self.game = self.root / "other game"
        self.game.mkdir()
        pending, = json.loads(self.trial("trial-inspect"))
        self.assertFalse(pending["CanResume"])
        self.trial("trial-resume", tx, expected=1)
        self.assertFalse((self.live / "player1.json").exists())
        self.game = original_game
        self.trial("trial-resume", tx)

    def test_copied_trial_journal_does_not_authorize_installation_in_another_profile(self):
        tx = self.interrupt("journal-ready")
        original_root = self.live
        self.live = self.root / "second test profile"
        shutil.copytree(original_root, self.live)
        pending, = json.loads(self.trial("trial-inspect"))
        self.assertFalse(pending["CanResume"])
        self.trial("trial-resume", tx, expected=1)
        self.assertFalse((self.live / "player1.json").exists())
        self.live = original_root
        self.trial("trial-resume", tx)

    def test_running_game_blocks_resume_until_closed(self):
        tx = self.interrupt("journal-ready")
        with subprocess.Popen([self.surrogate], creationflags=subprocess.CREATE_NO_WINDOW) as stand_in:
            try:
                self.trial("trial-resume", tx, expected=1)
                self.assertFalse((self.live / "player1.json").exists())
            finally:
                stand_in.terminate()
        self.trial("trial-resume", tx)
        self.assertEqual((self.live / "player1.json").read_bytes(), self.candidate.read_bytes())

    def test_unreadable_journal_and_changed_staged_content_remain_for_review(self):
        tx = self.interrupt("journal-ready")
        journal, = self.live.glob(".dressmaker-trial-*.pending")
        original = journal.read_bytes()
        journal.write_bytes(b"incomplete file")
        record, = json.loads(self.trial("trial-inspect"))
        self.assertFalse(record["CanResume"])
        self.trial("trial-resume", tx, expected=1)
        self.assertEqual(journal.read_bytes(), b"incomplete file")
        journal.write_bytes(original)
        staged, = (p for p in self.live.rglob("*") if p.is_file() and p.read_bytes() == self.sidecar.read_bytes())
        staged.write_bytes(b"altered staged contents")
        self.trial("trial-resume", tx, expected=1)
        self.assertFalse((self.live / "player1.json").exists())
        self.assertEqual(staged.read_bytes(), b"altered staged contents")

    def test_reparse_destination_and_denied_source_companion_fail_closed(self):
        link = self.root / "junction"
        subprocess.run(["cmd.exe", "/d", "/c", "mklink", "/j", str(link), str(self.live)],
                       capture_output=True, check=True)
        try:
            self.execute("export", dest=link / "blocked", ok=False)
            self.assertFalse(any(self.live.iterdir()))
        finally:
            link.rmdir()
        sid = subprocess.check_output(["powershell.exe", "-NoProfile", "-Command",
                                       "[Security.Principal.WindowsIdentity]::GetCurrent().User.Value"],
                                      text=True).strip()
        subprocess.run(["icacls.exe", str(self.sidecar), "/deny", "*" + sid + ":(RD)"],
                       check=True, capture_output=True)
        try:
            self.execute("export", ok=False)
            self.assertFalse(self.dest.exists())
            self.assertFalse(any(self.live.iterdir()))
        finally:
            subprocess.run(["icacls.exe", str(self.sidecar), "/remove:d", "*" + sid], check=True, capture_output=True)


if __name__ == "__main__":
    unittest.main()

"""Exercise the real Windows export and trial filesystem code in disposable profiles."""

import json
import os
from pathlib import Path
import subprocess
import tempfile
import unittest


PHOTO = "ab" * 16
MISSING = "cd" * 16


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
        sources = ["integration/LegacyFabricRecovery.cs", "player/WindowsCatalog.cs",
                   "player/WindowsCatalogIndex.g.cs", "player/WindowsSaveSlots.cs", "player/WindowsPath.cs",
                   "player/RecoveryFiles.cs", "player/RecoveryReview.cs", "tests/hosted/RecoveryFilesCheck.cs"]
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

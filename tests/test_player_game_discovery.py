"""Exercise the packaged Windows app's Choose save workflow on a private desktop."""
import json
import os
from pathlib import Path
import subprocess
import tempfile
import unittest
import zipfile

from test_repair import legacy_fixture
from test_steam_discovery import create_junction


ROOT = Path(__file__).resolve().parents[1]
APP_NAME = "Dressmaker Save Recovery.exe"


class PackagedPlayerCase(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        game = os.getenv("DRESSMAKER_GAME_DIRECTORY")
        if os.name != "nt" or not game:
            raise unittest.SkipTest("A supported Windows game installation is required")
        cls.game = Path(game).resolve()
        cls.temp = tempfile.TemporaryDirectory(prefix="Dressmaker player test ")
        cls.addClassCleanup(cls.temp.cleanup)
        cls.root = Path(cls.temp.name)
        cls.source = cls.root / "legacy" / "player.json"
        cls.source.parent.mkdir()
        cls.source.write_text(json.dumps(legacy_fixture()), encoding="utf-8")
        archive = os.getenv("DRESSMAKER_PLAYER_ZIP")
        if not archive:
            archive = cls.root / "test.zip"
            # Windows PowerShell needs its own module search path when launched from PowerShell 7.
            environment = {k: v for k, v in os.environ.items() if k.upper() != "PSMODULEPATH"}
            build = subprocess.run([
                "powershell.exe", "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "RemoteSigned",
                "-File", ROOT / "tools/Build-WindowsPlayer.ps1", "-GameDirectory", cls.game, "-Output", archive,
            ], capture_output=True, text=True, timeout=45, env=environment)
            if build.returncode:
                raise RuntimeError(build.stdout + build.stderr)
        with zipfile.ZipFile(archive) as z:
            cls.player = Path(z.extract(APP_NAME, cls.root))
        cls.check = cls.root / "WindowsPlayerCheck.exe"
        compiler = Path(os.environ["WINDIR"]) / "Microsoft.NET/Framework64/v4.0.30319/csc.exe"
        subprocess.run([compiler, "/nologo", f"/out:{cls.check}", "/r:System.Drawing.dll",
                        "/r:System.Windows.Forms.dll", ROOT / "tests/hosted/WindowsPlayerCheck.cs"],
                       check=True, capture_output=True, text=True)


class PlayerGameDiscoveryTests(PackagedPlayerCase):
    def setUp(self):
        self.folder = self.root / self._testMethodName
        self.steam = self.folder / "Steam"
        (self.steam / "steamapps").mkdir(parents=True)

    def run_flow(self, mode, picked_game=None):
        result = subprocess.run([self.check, self.player, picked_game or self.game, self.source, self.steam,
                                 self.folder / "screens", "flow-" + mode],
                                capture_output=True, text=True, timeout=35)
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
        self.assertEqual(json.loads(self.source.read_text(encoding="utf-8")), legacy_fixture())

    def add_unsupported(self):
        folder = self.steam / "steamapps/common/OldDressmaker"
        data = folder / "Dressmaker_Data"
        data.mkdir(parents=True)
        (folder / "Dressmaker.exe").touch()
        (data / "globalgamemanagers.assets").write_bytes(b"unrecognized build")
        (self.steam / "steamapps/appmanifest_4019220.acf").write_text(
            '"AppState" { "appid" "4019220" "installdir" "OldDressmaker" }', encoding="utf-8")

    def test_invalid_copy_in_primary_library_then_supported_secondary(self):
        steamapps = self.game.parent.parent
        if self.game.parent.name.lower() != "common" or not (steamapps / "appmanifest_4019220.acf").is_file():
            self.skipTest("This check needs the configured game under a real Steam library")
        self.add_unsupported()
        secondary = str(steamapps.parent).replace("\\", "\\\\")
        (self.steam / "steamapps/libraryfolders.vdf").write_text(
            f'"libraryfolders" {{ "1" {{ "path" "{secondary}" }} }}', encoding="utf-8")
        self.run_flow("auto")

    def test_unavailable_libraries_browse_wrong_then_valid_and_reuse(self):
        self.run_flow("retry")

    def check_interrupted_trial(self, resume_from, game):
        source = self.folder / "player2.JSON.BAK"
        source.write_bytes(self.source.read_bytes())
        rotated = self.folder / "player2.json.moddata.json.bak"
        rotated.write_bytes(b'{"schema":1,"mods":{"retired":{}}}')
        (self.folder / "player2.json.moddata.json").write_bytes(b'{"schema":1,"mods":{"current":{}}}')
        live = self.folder / "temporary saves"
        output = self.folder / "exports"
        invocation = [self.check, self.player, game, source, live, output]
        for mode, expected in [("interrupted-create", 86), (resume_from, 0)]:
            result = subprocess.run([*invocation, mode], capture_output=True, text=True, timeout=45)
            self.assertEqual(result.returncode, expected, result.stdout + result.stderr)
        self.assertEqual((live / "player1.json").read_bytes(), source.read_bytes())
        self.assertEqual((live / "player1.json.moddata.json").read_bytes(), rotated.read_bytes())
        self.assertFalse(list(live.glob(".dressmaker-*")))

    def test_packaged_app_finishes_a_crashed_trial_from_startup(self):
        self.check_interrupted_trial("interrupted-startup", os.getenv("DRESSMAKER_ORDINARY_GAME_DIRECTORY", self.game))

    def test_packaged_app_finishes_a_crashed_trial_from_result_screen(self):
        self.check_interrupted_trial("interrupted-result", os.getenv("DRESSMAKER_BETA_GAME_DIRECTORY", self.game))

    def test_exports_after_discovery_through_linked_steam_library(self):
        steamapps = self.game.parent.parent
        if self.game.parent.name.lower() != "common" or not (steamapps / "appmanifest_4019220.acf").is_file():
            self.skipTest("This check needs the configured game under a real Steam library")
        library = self.folder / "Linked Steam Library"
        create_junction(library, steamapps.parent)
        self.addCleanup(library.rmdir)
        (self.steam / "steamapps/libraryfolders.vdf").write_text(
            '"libraryfolders" { "1" { "path" ' + json.dumps(str(library)) + ' } }', encoding="utf-8")
        self.run_flow("auto")

    def test_exports_after_browsing_to_linked_game_folder(self):
        game = self.folder / "Linked Dressmaker"
        create_junction(game, self.game)
        self.addCleanup(game.rmdir)
        self.run_flow("retry", picked_game=game)

    def test_unsupported_automatic_install_explained_before_manual_recovery(self):
        self.add_unsupported()
        self.run_flow("unsupported")

    def test_cancel_folder_picker_returns_to_opening_screen(self):
        self.run_flow("picker-cancel")

    def test_cancel_location_page_returns_to_opening_screen(self):
        self.run_flow("cancel")

    def test_cancel_save_picker_returns_to_opening_screen(self):
        self.run_flow("save-cancel")


if __name__ == "__main__":
    unittest.main()

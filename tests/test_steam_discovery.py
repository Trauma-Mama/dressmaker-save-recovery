"""Exercise the Windows player's real Steam discovery and build verifier, without launching Steam."""

import json
import os
from pathlib import Path
import subprocess
import tempfile
import unittest


ROOT = Path(__file__).resolve().parents[1]
APP_ID = "4019220"
DRIVER = """
using System;
using System.IO;
class DiscoveryCheck {
    static void Main(string[] args) {
        if (args.Length == 2 && args[0] == "resolve") {
            Console.WriteLine(WindowsPath.ResolveGameDirectory(args[1]));
            return;
        }
        if (args.Length > 1 && args[0] == "account") {
            using (var locked = args.Length == 4 ? File.Open(args[3], FileMode.Open, FileAccess.Read, FileShare.None) : null) {
                Console.WriteLine(SteamInstallation.ConfirmedAccount(args[1], UInt32.Parse(args[2])) ?? "unconfirmed");
            }
            return;
        }
        var result = args.Length == 0 ? SteamInstallation.FindVerifiedGame() :
                                       SteamInstallation.FindVerifiedGame(args[0]);
        Console.WriteLine(result.Catalog == null ? "" : result.Catalog.GameRoot);
        Console.WriteLine(result.Catalog == null ? 0 : result.Catalog.BuildId);
        Console.WriteLine(result.UnsupportedBuildFound);
    }
}
"""


def quote(value):
    return json.dumps(str(value), ensure_ascii=False)


def create_junction(link, target):
    env = dict(os.environ, DRESSMAKER_TEST_JUNCTION=str(link), DRESSMAKER_TEST_TARGET=str(target))
    subprocess.run(["powershell.exe", "-NoProfile", "-NonInteractive", "-Command",
                    "New-Item -ItemType Junction -Path $env:DRESSMAKER_TEST_JUNCTION "
                    "-Target $env:DRESSMAKER_TEST_TARGET -ErrorAction Stop | Out-Null"],
                   env=env, check=True, capture_output=True)


@unittest.skipUnless(os.name == "nt", "Windows Steam install discovery")
class SteamDiscoveryTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.temp = tempfile.TemporaryDirectory()
        cls.addClassCleanup(cls.temp.cleanup)
        driver = Path(cls.temp.name) / "DiscoveryCheck.cs"
        driver.write_text(DRIVER, encoding="ascii")
        cls.exe = driver.with_suffix(".exe")
        player = ROOT / "player"
        csc = Path(os.environ["WINDIR"]) / "Microsoft.NET/Framework64/v4.0.30319/csc.exe"
        subprocess.run([str(csc), "/nologo", "/warnaserror+", "/out:" + str(cls.exe), str(driver),
                        str(player / "SteamInstallation.cs"), str(player / "WindowsCatalog.cs"),
                        str(player / "WindowsCatalogIndex.g.cs"), str(player / "WindowsPath.cs")], check=True)

    def setUp(self):
        self.tempdir = tempfile.TemporaryDirectory()
        self.addCleanup(self.tempdir.cleanup)
        self.base = Path(self.tempdir.name)
        self.steam = self.base / "Steam"
        (self.steam / "steamapps").mkdir(parents=True)

    def discover(self, root):
        result = subprocess.run([self.exe, root], check=True, capture_output=True, text=True)
        path, build, unsupported = result.stdout.splitlines()
        return (Path(path) if path else None, int(build), unsupported == "True")

    def libraries(self, *paths):
        entries = [f'"{i}" {{ "path" {quote(path)} "apps" {{ "{APP_ID}" "12345" }} }}'
                   for i, path in enumerate(paths)]
        (self.steam / "steamapps/libraryfolders.vdf").write_text(
            '"libraryfolders" {\n' + "\n".join(entries) + "\n}", encoding="utf-8")

    def manifest(self, library, folder, appid=APP_ID):
        apps = library / "steamapps"
        apps.mkdir(parents=True, exist_ok=True)
        (apps / ("appmanifest_" + APP_ID + ".acf")).write_text(
            f'// Steam manifest\n"AppState" {{ "appid" {quote(appid)} "installdir" {quote(folder)} }}',
            encoding="utf-8")

    def unsupported(self, game):
        (game / "Dressmaker_Data").mkdir(parents=True)
        (game / "Dressmaker.exe").touch()
        (game / "Dressmaker_Data/globalgamemanagers.assets").write_bytes(b"unknown build")

    def installed_game(self):
        game = os.getenv("DRESSMAKER_GAME_DIRECTORY")
        if not game:
            self.skipTest("Set DRESSMAKER_GAME_DIRECTORY to a supported Steam installation")
        return Path(game).resolve()

    def test_resolves_game_directory_beneath_library_junction(self):
        relative = Path("steamapps/common/Dressmaker")
        physical = self.steam / relative
        physical.mkdir(parents=True)
        alias = self.base / "Linked Steam Library"
        create_junction(alias, self.steam)
        self.addCleanup(alias.rmdir)
        resolved = subprocess.check_output([self.exe, "resolve", alias / relative], text=True).strip()
        self.assertEqual(Path(resolved), physical.resolve())

    def test_classifies_only_manifest_backed_installations(self):
        self.unsupported(self.steam / "steamapps/common/Dressmaker")
        self.assertEqual(self.discover(self.steam), (None, 0, False))
        self.manifest(self.steam, "Dressmaker", "000")
        self.assertEqual(self.discover(self.steam), (None, 0, False))
        self.manifest(self.steam, "Dressmaker")
        self.assertEqual(self.discover(self.steam), (None, 0, True))
        self.manifest(self.steam, "Old missing directory")
        self.assertEqual(self.discover(self.steam), (None, 0, False))

    def test_manifest_cannot_escape_its_library(self):
        other = self.steam / "Outside"
        self.unsupported(other)
        self.manifest(self.steam, r"..\..\Outside")
        self.assertEqual(self.discover(self.steam), (None, 0, False))
        self.manifest(self.steam, str(other))
        self.assertEqual(self.discover(self.steam), (None, 0, False))

    def test_relative_library_is_ignored(self):
        library = self.base / "Relative Steam Library"
        self.manifest(library, "Dressmaker")
        self.unsupported(library / "steamapps/common/Dressmaker")
        self.libraries(str(library)[len(library.drive):])
        self.assertEqual(self.discover(self.steam), (None, 0, False))

    def test_trial_requires_readable_matching_account_metadata(self):
        metadata = self.base / "steam_autocloud.vdf"

        def account(*extra):
            result = subprocess.run([self.exe, "account", self.base, "12", *extra], check=True,
                                    capture_output=True, text=True)
            return result.stdout.strip()

        self.assertEqual(account(), "unconfirmed")
        metadata.write_text('"steam_autocloud.vdf" { "accountid" "12" }', encoding="utf-8")
        self.assertEqual(account(), str(76561197960265728 + 12))
        self.assertEqual(account(metadata), "unconfirmed")
        metadata.write_text('"steam_autocloud.vdf" { "accountid" "13" }', encoding="utf-8")
        self.assertEqual(account(), "unconfirmed")
        metadata.write_text('"steam_autocloud.vdf" { "accountid" "13" "accountid" "12" }', encoding="utf-8")
        self.assertEqual(account(), "unconfirmed")

    def test_malformed_and_inapplicable_metadata(self):
        library = self.base / "Unrelated library"
        self.manifest(library, "Dressmaker")
        self.unsupported(library / "steamapps/common/Dressmaker")
        self.libraries(library)
        manifest = library / f"steamapps/appmanifest_{APP_ID}.acf"
        manifest.write_text('"AppState" { "appid" "4019220" "installdir" "Dressmaker" ', encoding="utf-8")
        self.assertEqual(self.discover(self.steam), (None, 0, False))
        self.manifest(library, "Dressmaker")
        listing = self.steam / "steamapps/libraryfolders.vdf"
        listing.write_text(f'"other" {{ "path" {quote(library)} }}', encoding="utf-8")
        self.assertEqual(self.discover(self.steam), (None, 0, False))
        listing.write_text(f'"libraryfolders" {{ "1" {quote(library)} }}', encoding="utf-8")
        self.assertEqual(self.discover(self.steam), (None, 0, True))

    def test_verified_default_uses_manifest_install_name(self):
        game = self.installed_game()
        alias = self.steam / "steamapps/common/Custom Dressmaker Folder"
        alias.parent.mkdir(parents=True)
        # A disposable junction exposes the genuine game at a non-default name
        # without copying or changing the player's installation.
        create_junction(alias, game)
        self.addCleanup(alias.rmdir)
        self.manifest(self.steam, alias.name)
        found, build, unsupported = self.discover(self.steam)
        self.assertEqual(found, game)
        self.assertIn(build, (27172267, 27200779))
        self.assertFalse(unsupported)

    def test_stale_libraries_do_not_mask_supported_secondary_library(self):
        game = self.installed_game()
        self.assertEqual(game.parent.name.lower(), "common")
        self.manifest(self.steam, "Dressmaker")
        self.unsupported(self.steam / "steamapps/common/Dressmaker")
        incomplete = self.base / "Incomplete Steam Library"
        self.manifest(incomplete, "Dressmaker")
        incomplete_game = incomplete / "steamapps/common/Dressmaker"
        incomplete_game.mkdir(parents=True)
        (incomplete_game / "Dressmaker.exe").touch()
        self.libraries(self.steam, self.base / "Drive disconnected", incomplete, game.parents[2])
        found, build, _ = self.discover(self.steam)
        self.assertEqual(found, game)
        self.assertIn(build, (27172267, 27200779))


if __name__ == "__main__":
    unittest.main()

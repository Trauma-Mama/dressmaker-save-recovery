"""Read-only slot inspector tests on disposable Windows save roots."""

import json
import os
from pathlib import Path
import subprocess
import tempfile
import unittest


ACCOUNT = "76561198000000001"
OTHER = "76561198000000002"
DRIVER = """
using System;
using System.Linq;
using System.Web.Script.Serialization;
class InspectSlots {
    static void Main(string[] args) {
        var result = WindowsSaveSlots.Inspect(args[0], args.Length > 1 ? args[1] : null);
        Console.WriteLine(new JavaScriptSerializer().Serialize(result.Select(s => new {
            s.Index, s.LegacyFileName, State = s.State.ToString(), s.Eligible, s.Evidence
        }).ToArray()));
    }
}
"""


@unittest.skipUnless(os.name == "nt", "Windows save paths")
class WindowsSlotTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.build = tempfile.TemporaryDirectory(prefix="slot inspector build ")
        cls.addClassCleanup(cls.build.cleanup)
        build = Path(cls.build.name)
        cls.exe = build / "inspect.exe"
        driver = build / "InspectSlots.cs"
        driver.write_text(DRIVER, encoding="utf-8")
        core = Path(__file__).resolve().parents[1] / "player/WindowsSaveSlots.cs"
        csc = Path(os.environ["WINDIR"]) / "Microsoft.NET/Framework64/v4.0.30319/csc.exe"
        subprocess.run([str(csc), "/nologo", "/r:System.Web.Extensions.dll",
                        f"/out:{cls.exe}", str(driver), str(core)], check=True)

    def setUp(self):
        self.temp = tempfile.TemporaryDirectory(prefix="slot test profile ")
        self.addCleanup(self.temp.cleanup)
        self.root = Path(self.temp.name) / "Dressmaker"
        self.root.mkdir()

    def inspect(self, account=ACCOUNT, root=None):
        args = [str(self.exe), str(root or self.root)]
        if account is not None:
            args.append(account)
        result = subprocess.run(args, capture_output=True, text=True, timeout=15, check=True)
        return json.loads(result.stdout)

    def states(self, *expected, account=ACCOUNT):
        result = self.inspect(account)
        self.assertEqual([s["State"] for s in result], list(expected))
        self.assertEqual([s["Eligible"] for s in result], [state == "Empty" for state in expected])
        return result

    def test_empty_filenames_and_independent_profiles(self):
        (self.root / "saves" / OTHER / "slot0" / "runs").mkdir(parents=True)
        (self.root / "saves/player/slot1/runs").mkdir(parents=True)
        result = self.states("Empty", "Empty", "Empty")
        self.assertEqual([slot["LegacyFileName"] for slot in result], ["player.json", "player1.json", "player2.json"])
        self.states("Occupied", "Empty", "Empty", account=OTHER)
        self.states("Empty", "Occupied", "Empty", account="player")

    def test_directory_only_and_shared_adoption(self):
        (self.root / "saves" / ACCOUNT / "slot0").mkdir(parents=True)
        (self.root / "saves" / ACCOUNT / "slot1" / "empty child").mkdir(parents=True)
        (self.root / "saves/slot0/runs").mkdir(parents=True)
        (self.root / "saves/slot2").mkdir()
        self.states("Occupied", "Occupied", "Empty")
        self.assertTrue((self.root / "saves/slot0/runs").is_dir())
        self.assertEqual(list((self.root / "saves" / ACCOUNT / "slot0").iterdir()), [])

    def test_legacy_primaries_and_recovery_sidecars(self):
        primary = self.root / "player.json"
        primary.write_bytes(b"even a corrupt primary occupies a slot")
        for name in ["player1.json.cache", "player1.json.lastgood", "player1.json.v1",
                     "player1.json.v1.lastgood", "player1.json.v1.20261207-160201.lastgood"]:
            (self.root / name).write_bytes(b"original")
        result = self.states("Occupied", "Reserved", "Empty")
        self.assertEqual(len(result[1]["Evidence"]), 5)
        (self.root / "player2.json").touch()
        self.states("Occupied", "Reserved", "Occupied")
        self.assertEqual(primary.read_bytes(), b"even a corrupt primary occupies a slot")

    def test_staging_and_backup_reservations(self):
        (self.root / "saves-staging" / ACCOUNT / "slot1" / "dresses").mkdir(parents=True)
        (self.root / "saves-backup" / ACCOUNT / "slot2-20261207-160201").mkdir(parents=True)
        self.states("Empty", "Reserved", "Reserved")

    def test_unknown_identity_missing_root_and_ambiguous_file_type(self):
        for account in (None, "", "..", "765", "0"):
            self.states("Unknown", "Unknown", "Unknown", account=account)
        missing = self.root / "not created"
        self.assertTrue(all(s["State"] == "Unknown" for s in self.inspect(root=missing)))
        self.assertFalse(missing.exists())
        (self.root / "saves" / ACCOUNT).mkdir(parents=True)
        (self.root / "saves" / ACCOUNT / "slot1").write_bytes(b"file where directory expected")
        self.states("Empty", "Unknown", "Empty")

    def test_junctions_are_not_followed(self):
        account = self.root / "saves" / ACCOUNT
        account.mkdir(parents=True)
        target = Path(self.temp.name) / "untouched"
        target.mkdir()
        (target / "sentinel").write_bytes(b"intact")
        link = account / "slot2"
        subprocess.run(["cmd.exe", "/d", "/c", "mklink", "/j", str(link), str(target)],
                       capture_output=True, check=True)
        try:
            self.states("Empty", "Empty", "Unknown")
            self.assertTrue(all(s["State"] == "Unknown" for s in self.inspect(root=link)))
            self.assertEqual((target / "sentinel").read_bytes(), b"intact")
        finally:
            # Only unlink the junction itself; the target is a separate temporary sibling.
            link.rmdir()


if __name__ == "__main__":
    unittest.main()

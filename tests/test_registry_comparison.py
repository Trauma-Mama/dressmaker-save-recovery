import hashlib
import importlib.util
import json
from pathlib import Path
import tempfile
from types import SimpleNamespace
import unittest


spec = importlib.util.spec_from_file_location(
    "compare_fabric_registries", Path(__file__).resolve().parents[1] / "tools/test-only/compare_fabric_registries.py")
registry = importlib.util.module_from_spec(spec)
spec.loader.exec_module(registry)


class RegistryComparison(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.folder = Path(temp.name)
        self.g1, self.g2, self.g3 = ["d0d0" + x * 28 for x in "123"]
        self.stock = [registry.STOCK_WHITE, "CottonWhite", "false", "", "", "", "", ""]

        def row(guid, owner, name):
            return [guid, owner + "." + name, "true", owner, guid, owner + "." + name, "fabrics", "false"]

        self.lost = [row(self.g1, "a", "red"), row(self.g2, "a", "green")]
        self.kept = row(self.g3, "b", "white")
        both, both_log = self.snapshot("1", [self.stock, *self.lost, self.kept])
        reduced, reduced_log = self.snapshot("2", [self.stock, self.kept])
        legacy = self.folder / "legacy.json"
        legacy.write_bytes(b"test source")

        def data(file, value):
            path = self.folder / file
            path.write_text(json.dumps(value), encoding="utf-8")
            return path

        self.args = SimpleNamespace(
            both=both, both_log=both_log, kept_only=reduced, kept_log=reduced_log,
            legacy=legacy, removed_manifest=data("a.json", {"id": "a", "fabrics": [{"id": "red"}, {"id": "green"}]}),
            retained_manifest=data("b.json", {"id": "b", "fabrics": [{"id": "white"}]}),
            analysis=data("analysis.json", {"sourceSha256": hashlib.sha256(legacy.read_bytes()).hexdigest(), "uses": [
                {"guid": self.g1, "kind": "roll", "path": "$.ownedFabricPieces[0].fabric"},
                {"guid": self.g2, "kind": "unlock", "path": "$.unlockedFabrics[0]"},
                {"guid": self.g3, "kind": "swatch", "path": "$.activeCommissions[0].sketchbookPlacements[1].fabric"},
            ]}))

    def snapshot(self, prefix, rows):
        path = self.folder / (prefix * 32 + "-0001-ContentReady.tsv")
        path.write_text("\n".join("\t".join(r) for r in [registry.HEADER, *rows]) + "\n", encoding="utf-8")
        log = self.folder / (prefix + ".log")
        log.write_text(f"[Info   :Fabric Registry Evidence] Captured {len(rows)} fabric registry entries in {path.name}\n",
                       encoding="utf-8")
        return path, log

    def test_selects_all_and_only_referenced_fabrics_from_missing_pack(self):
        result = registry.compare(self.args)
        self.assertEqual(result["selectedMissingGuids"], [self.g1, self.g2])
        self.assertEqual(set(result["retainedFabricUses"]), {self.g3})

    def test_rejects_truncated_capture_and_logless_capture(self):
        self.args.kept_only.write_text("\t".join(registry.HEADER) + "\n", encoding="utf-8")
        with self.assertRaisesRegex(ValueError, "incomplete"):
            registry.compare(self.args)
        self.args.both_log.write_text("", encoding="utf-8")
        with self.assertRaisesRegex(ValueError, "exactly one"):
            registry.compare(self.args)

    def test_save_loading_before_ready_or_after_save_snapshot_is_rejected(self):
        path = self.args.kept_log
        session = self.args.kept_only.name.split("-")[0]
        path.write_text("[Info   :Fabric Registry Evidence] SaveLoading observed in registry session " + session + "\n" +
                        path.read_text(encoding="utf-8"), encoding="utf-8")
        with self.assertRaisesRegex(ValueError, "preceded"):
            registry.compare(self.args)
        renamed = self.args.kept_only.with_name(session + "-0002-SaveLoaded.tsv")
        self.args.kept_only.rename(renamed)
        self.args.kept_only = renamed
        with self.assertRaisesRegex(ValueError, "first capture"):
            registry.compare(self.args)

    def test_placeholder_and_wrong_legacy_file_are_rejected(self):
        placeholder = [self.g1, "Missing Fabric " + self.g1, "false", "", "", "", "", ""]
        self.args.kept_only, self.args.kept_log = self.snapshot("3", [self.stock, self.kept, placeholder])
        with self.assertRaisesRegex(ValueError, "placeholder"):
            registry.compare(self.args)
        self.args.kept_only, self.args.kept_log = self.snapshot("3", [self.stock, self.kept])
        self.args.legacy.write_bytes(b"different source")
        with self.assertRaisesRegex(ValueError, "exact legacy"):
            registry.compare(self.args)

    def test_partial_retained_or_removed_pack_cannot_prove_selection(self):
        self.args.both, self.args.both_log = self.snapshot("4", [self.stock, self.kept, self.lost[0]])
        with self.assertRaisesRegex(ValueError, "manifest definitions"):
            registry.compare(self.args)
        self.args.both, self.args.both_log = self.snapshot("4", [self.stock, self.kept, *self.lost])
        self.args.kept_only, self.args.kept_log = self.snapshot("5", [self.stock])
        with self.assertRaisesRegex(ValueError, "manifest definitions"):
            registry.compare(self.args)


if __name__ == "__main__":
    unittest.main()

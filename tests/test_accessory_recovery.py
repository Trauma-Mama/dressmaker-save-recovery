"""Keep inventory pairs together when removing a missing accessory."""

import hashlib
import json
import os
from pathlib import Path
import re
import unittest

from content_harness import ContentTestCase


MISSING = "aa002233445566778899aabbccddeeff,Missing beaded trim"
WORKING = "bb002233445566778899aabbccddeeff,Working bow"
BUTTON = "3838759f017df174caf574d6ed9b6156,Button Round A White"
COTTON = "fe4923c2e8582e8478682e1b7e8719a1,CottonWhite"


def legacy_save():
    return {
        "FILE_FORMAT": 1, "gold": 200, "playerName": "Accessory test",
        "unlockedAccessories": [MISSING, BUTTON, WORKING],
        "newAccessories": [WORKING, MISSING],
        "ownedAccessories": {"@Keys": [WORKING, MISSING, BUTTON], "@Values": [2, 4.25, 5]},
        "completedQuests": [{
            "outcome": "Succeeded,2",
            "dress": {"accessoryStates": [
                {"definition": BUTTON, "scale": 0.8},
                {"definition": MISSING, "beadCount": 6, "nodes": ["a", "b"]},
                {"definition": WORKING, "placed": True},
            ]},
            "sketchbookPlacements": [
                {"accessory": MISSING, "fabric": None, "pos": "18,44,0"},
                {"accessory": None, "fabric": COTTON, "pos": "42,19,0"},
                {"accessory": WORKING, "fabric": None, "pos": "12,75,0"},
            ],
        }],
        "activeCommissions": [{"dress": {"accessoryStates": [{"definition": MISSING}]}}],
        "orphanedCutouts": [{"accessoryStates": [{"definition": MISSING}]}],
        "futureData": {"definition": MISSING, "accessory": MISSING},
    }


def key(ref):
    return "Accessory:" + ref[:32]


class AccessoryRecoveryTests(ContentTestCase):
    def test_remove_one_missing_accessory_and_keep_other_items(self):
        original = legacy_save()
        text = json.dumps(original, indent=2).replace('"scale": 0.8', '"scale": 8.000e-1')
        stock = [key(BUTTON)]
        no_change = self.check_content(text, stock=stock)
        self.assertEqual(no_change["repaired"], text)
        missing_uses = [use for use in no_change["uses"] if use["Guid"] == MISSING[:32]]
        self.assertEqual(len(missing_uses), 7)
        self.assertTrue(all(use["Removable"] for use in missing_uses))
        self.assertTrue(any("4.25" in use["Explanation"] for use in missing_uses))
        result = self.check_content(text, selected=[key(MISSING)], stock=stock)
        self.assertEqual(len(result["changes"]), 7)
        expected = legacy_save()
        del expected["unlockedAccessories"][0], expected["newAccessories"][1]
        del expected["ownedAccessories"]["@Keys"][1], expected["ownedAccessories"]["@Values"][1]
        del expected["completedQuests"][0]["dress"]["accessoryStates"][1]
        del expected["completedQuests"][0]["sketchbookPlacements"][0]
        del expected["activeCommissions"][0]["dress"]["accessoryStates"][0]
        del expected["orphanedCutouts"][0]["accessoryStates"][0]
        self.assertEqual(json.loads(result["repaired"]), expected)
        self.assertIn('"scale": 8.000e-1', result["repaired"])

    def test_adjacent_removed_inventory_keys_stay_paired_with_counts(self):
        for selected, remaining in [([key(WORKING), key(MISSING)], ([BUTTON], [5])),
                                    ([key(MISSING), key(BUTTON)], ([WORKING], [2])),
                                    ([key(WORKING), key(MISSING), key(BUTTON)], ([], []))]:
            with self.subTest(selected=selected):
                output = json.loads(self.check_content(legacy_save(), selected=selected)["repaired"])
                self.assertEqual(output["ownedAccessories"], dict(zip(("@Keys", "@Values"), remaining)))

    def test_mixed_swatch_prevents_partial_accessory_removal(self):
        data = legacy_save()
        data["completedQuests"][0]["sketchbookPlacements"][0]["fabric"] = COTTON
        uses = self.check_content(data)["uses"]
        self.assertTrue(any(use["Guid"] == MISSING[:32] and not use["Removable"] for use in uses))
        with self.assertRaisesRegex(ValueError, "used"):
            self.check_content(data, selected=[key(MISSING)])

    def test_same_guid_in_different_content_types_has_independent_choices(self):
        data = legacy_save()
        data["unlockedPatterns"] = [MISSING]
        accessory_only = self.check_content(data, selected=[key(MISSING)])
        self.assertEqual(json.loads(accessory_only["repaired"])["unlockedPatterns"], [MISSING])
        both = self.check_content(data, selected=[key(MISSING), "Pattern:" + MISSING[:32]])
        expected = json.loads(accessory_only["repaired"])
        expected["unlockedPatterns"] = []
        self.assertEqual(json.loads(both["repaired"]), expected)

    def test_rejects_misaligned_inventory_and_invalid_quantities(self):
        for values, error in [([1, 2], "different lengths"), ([1, None, 3], "quantity"),
                              ([1, "2", 3], "quantity"), ([1, -4, 3], "quantity")]:
            with self.subTest(values=values):
                data = legacy_save()
                data["ownedAccessories"]["@Values"] = values
                with self.assertRaisesRegex(ValueError, error):
                    self.check_content(data, selected=[key(MISSING)])

    def test_verified_stock_and_absent_accessories_cannot_be_removed(self):
        for selected in ([key(BUTTON)], [key("c" * 32)]):
            with self.subTest(selected=selected):
                with self.assertRaisesRegex(ValueError, "not available for removal"):
                    self.check_content(legacy_save(), selected=selected, stock=[key(BUTTON)])

    @unittest.skipUnless(os.environ.get("DRESSMAKER_TWO_PACK_CONTROL"),
                         "Supply the private Photo Mode control for the byte comparison")
    def test_returns_exact_native_tested_dress_after_accessory_removal(self):
        # Add a missing trim to a copy of the save that reopened on both Windows builds.
        original = Path(os.environ["DRESSMAKER_TWO_PACK_CONTROL"]).read_bytes()
        self.assertEqual(hashlib.sha256(original).hexdigest(),
                         "e8f377c7d6d179264fd525a2a7ca3c54b707350f5d11a3992d0e748757817d2b")
        case = original.decode("utf-8")

        def prepend(source, field, entry, start=0):
            match = re.search(r'"' + re.escape(field) + r'"\s*:\s*\[\s*', source[start:])
            self.assertIsNotNone(match, field)
            pos = start + match.end()
            return source[:pos] + json.dumps(entry) + ", " + source[pos:]

        for field in ("unlockedAccessories", "newAccessories"):
            case = prepend(case, field, MISSING)
        inventory = case.index('"ownedAccessories"')
        case = prepend(case, "@Keys", MISSING, inventory)
        case = prepend(case, "@Values", 4.25, inventory)
        dress = json.loads(case)["completedQuests"][0]["dress"]
        state = dict(dress["accessoryStates"][0], definition=MISSING, beadCount=6)
        case = prepend(case, "accessoryStates", state)
        case = prepend(case, "sketchbookPlacements", {"fabric": None, "accessory": MISSING,
                                                       "pos": "18,44,0", "rot": "0,0,0,1"})
        result = self.check_content(case, selected=[key(MISSING)])
        self.assertEqual(len(result["changes"]), 5)
        self.assertEqual(result["repaired"].encode("utf-8"), original)

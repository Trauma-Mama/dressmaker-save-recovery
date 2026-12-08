import json

from content_harness import ContentTestCase


UNUSED = "11111111000000000000000000000001,Old pack bodice"
USED = "22222222000000000000000000000002,Kept pack skirt"
STOCK = "6fe2d9f5208817040a4394a9e31f78c2,Princess Bodice"
PARTS = ("Bodice", "Collar", "Sleeve", "Skirt")


def key(reference):
    return "Pattern:" + reference[:32]


def saved_dress():
    dress = {"panelStates": [{"grainQuality": 0.125}], "joinStates": [], "finished": True}
    for part in PARTS:
        dress[part.lower() + "Definition"] = USED
        dress[part.lower() + "Variant"] = 1
    return dress


def legacy_save():
    quest = {"dress": saved_dress()}
    for part in PARTS:
        quest["preview" + part] = USED
        quest["preview" + part + "Variant"] = 1
    return {
        "FILE_FORMAT": 1, "playerName": "Pattern test", "gold": 210,
        "unlockedPatterns": [UNUSED, STOCK, USED, UNUSED],
        "completedQuests": [quest], "activeCommissions": [quest],
        "orphanedCutouts": [saved_dress()], "unknownExtension": {"pattern": UNUSED},
    }


class PatternRecoveryTests(ContentTestCase):
    def test_selected_unused_unlock_only(self):
        original = json.dumps(legacy_save(), indent=2).replace("0.125", "1.2500e-1")
        unchanged = self.check_content(original, stock=[key(STOCK)])
        self.assertEqual(unchanged["repaired"], original)
        self.assertFalse(unchanged["changes"])

        result = self.check_content(original, selected=[key(UNUSED)], stock=[key(STOCK)])
        expected = legacy_save()
        expected["unlockedPatterns"] = [STOCK, USED]
        self.assertEqual(json.loads(result["repaired"]), expected)
        self.assertEqual(len(result["changes"]), 2)
        self.assertEqual(result["repaired"].count("1.2500e-1"), 3)

    def test_all_design_and_preview_uses_require_keeping_the_pattern(self):
        uses = self.check_content(legacy_save())["uses"]
        locations = {use["Path"] for use in uses
                     if use["Category"] == "Pattern" and use["Guid"] == USED[:32] and not use["Removable"]}
        expected = set()
        for part in PARTS:
            definition = part.lower() + "Definition"
            expected.add("$.orphanedCutouts[0]." + definition)
            for collection in ("completedQuests", "activeCommissions"):
                expected.add(f"$.{collection}[0].dress.{definition}")
                expected.add(f"$.{collection}[0].preview{part}")
        self.assertTrue(expected.issubset(locations), expected - locations)
        with self.assertRaisesRegex(ValueError, "used"):
            self.check_content(legacy_save(), selected=[key(USED)])

    def test_stock_and_absent_selections_refused(self):
        for unavailable in (key(STOCK), "Pattern:" + "f" * 32):
            with self.subTest(selection=unavailable), self.assertRaisesRegex(ValueError, "not available for removal"):
                self.check_content(legacy_save(), selected=[unavailable], stock=[key(STOCK)])

    def test_null_parts_and_missing_previews_are_optional(self):
        save = legacy_save()
        save["completedQuests"] = [{"dress": None, "previewBodice": None}]
        save["activeCommissions"] = [{"dress": {"sleeveDefinition": None, "collarDefinition": "None"}}]
        save["orphanedCutouts"] = []
        result = self.check_content(save, selected=[key(USED)])
        self.assertEqual(json.loads(result["repaired"])["unlockedPatterns"], [UNUSED, STOCK, UNUSED])

    def test_used_guid_is_protected_even_if_the_saved_name_changed(self):
        save = legacy_save()
        save["completedQuests"] = [{"previewCollar": UNUSED[:32]}]
        save["unlockedPatterns"] = [UNUSED[:32] + ",Missing garment (restore mod)"]
        with self.assertRaisesRegex(ValueError, "used"):
            self.check_content(save, selected=[key(UNUSED)])

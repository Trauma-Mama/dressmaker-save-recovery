"""Preserve modded commission history and the dress saved with it."""

import json

from content_harness import ContentTestCase


MOD_QUEST = "c0f0a31cc13b0b7628888a4028bf7eab,example-story.daywear"
STOCK_QUEST = "e8367d99b82cdda30a34589a064254d6,RoseWork"


def legacy_save():
    return {
        "FILE_FORMAT": 1, "playerName": "Quest test", "gold": 200,
        "activeCommissionIndex": 1,
        "activeCommissions": [
            {"questDefinition": STOCK_QUEST},
            {"questDefinition": MOD_QUEST, "outcome": "None,0", "dress": {}},
        ],
        "completedQuests": [{
            "questDefinition": MOD_QUEST, "outcome": "Succeeded,2",
            "dress": {"panelStates": []}, "sketchbookPlacements": [],
            "thumbnailGuid": "0ef74e743e524902b7e248ebd4d81c70",
        }],
        "storyFlags": {"keys": [], "values": []},
        "future": {"questDefinition": MOD_QUEST},
    }


class QuestRecoveryTests(ContentTestCase):
    def test_shows_each_commission_and_preserves_progress(self):
        source = json.dumps(legacy_save(), indent=2)
        result = self.check_content(source, stock=["Quest:" + STOCK_QUEST[:32]])
        uses = [use for use in result["uses"] if use["Guid"] == MOD_QUEST[:32]]
        self.assertEqual({use["Path"] for use in uses}, {
            "$.completedQuests[0].questDefinition", "$.activeCommissions[1].questDefinition",
        })
        self.assertTrue(all(u["Category"] == "Quest" and not u["Removable"] for u in uses))
        active = next(u["Explanation"] for u in uses if "activeCommissions" in u["Path"])
        completed = next(u["Explanation"] for u in uses if "completedQuests" in u["Path"])
        self.assertIn("Active commission 2 (current)", active)
        self.assertIn("Succeeded", completed)
        self.assertIn("dress data", completed)
        self.assertIn("story cache", completed)
        self.assertEqual(result["repaired"], source)
        self.assertEqual(result["changes"], [])

    def test_blocks_removing_a_quest_even_if_it_has_no_dress_yet(self):
        data = legacy_save()
        data["activeCommissions"] = [{"questDefinition": MOD_QUEST, "dress": None}]
        data["completedQuests"] = []
        data["activeCommissionIndex"] = 0
        with self.assertRaisesRegex(ValueError, "used"):
            self.check_content(data, selected=["Quest:" + MOD_QUEST[:32]])

    def test_ignores_unassigned_commissions_and_unrelated_fields(self):
        data = legacy_save()
        data["activeCommissions"] = [{"questDefinition": None}, {}]
        data["completedQuests"] = [{"questDefinition": STOCK_QUEST}]
        source = json.dumps(data, indent=2)
        result = self.check_content(source, stock=["Quest:" + STOCK_QUEST[:32]])
        self.assertFalse(any(u["Guid"] == MOD_QUEST[:32] for u in result["uses"]))
        self.assertEqual(result["repaired"], source)

using Framework;

internal static class LegacyQuestRecovery
{
    internal static void Visit(LegacyContentScan scan)
    {
        var indexField = scan.Root.Field("activeCommissionIndex", "$");
        var selected = indexField == null ? null : indexField.Value as JSONIntValue;
        foreach (string collection in new[] { "activeCommissions", "completedQuests" })
        {
            bool active = collection == "activeCommissions";
            LegacyFabricRecovery.Each(scan.Root, collection, "$", (quest, path, index) =>
            {
                var definition = quest.Field("questDefinition", path);
                if (definition == null || definition.Value == null) return;

                string label = (active ? "Active commission " : "Completed commission ") + (index + 1);
                if (active && selected != null && selected.IntValue == index) label += " (current)";
                var outcomeField = quest.Field("outcome", path);
                var outcome = outcomeField == null ? null : outcomeField.Value as JSONStringValue;
                if (outcome != null && !string.IsNullOrWhiteSpace(outcome.StringValue))
                    label += " · " + outcome.StringValue.Split(',')[0];
                var dress = quest.Field("dress", path);
                if (dress != null && dress.Value != null) label += " · includes dress data";

                // Other story packs can use this exact quest and its outcome as a prerequisite.
                scan.Add("Quest", definition, path + ".questDefinition", label +
                    ". The original story pack or its story cache supplies the full commission definition.");
            });
        }
    }
}

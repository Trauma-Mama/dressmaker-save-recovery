using System;
using System.Globalization;
using Node = LegacyFabricRecovery.Node;

internal static class LegacyAccessoryRecovery
{
    internal static void Visit(LegacyContentScan scan)
    {
        scan.EachEntry(scan.Root, "unlockedAccessories", "$", (array, item, path, index) =>
            scan.AddEntry("Accessory", array, index, item, path, "Unlocked accessory"));
        scan.EachEntry(scan.Root, "newAccessories", "$", (array, item, path, index) =>
            scan.AddEntry("Accessory", array, index, item, path, "Marked new in the accessory list"));
        Inventory(scan);
        foreach (string collection in new[] { "completedQuests", "activeCommissions" })
        {
            scan.EachEntry(scan.Root, collection, "$", (quests, quest, path, questIndex) =>
            {
                Dress(scan, quest.Field("dress", path), path + ".dress");
                scan.EachEntry(quest, "sketchbookPlacements", path, (placements, item, itemPath, index) =>
                {
                    Node accessory = item.Field("accessory", itemPath);
                    Node fabric = item.Field("fabric", itemPath);
                    if (fabric != null && fabric.Value != null)
                    {
                        scan.Add("Accessory", accessory, itemPath + ".accessory",
                            "Sketchbook swatch shared with a fabric");
                        return;
                    }
                    scan.AddEntry("Accessory", placements, index, accessory, itemPath + ".accessory",
                        "Accessory swatch " + (index + 1));
                });
            });
        }
        scan.EachEntry(scan.Root, "orphanedCutouts", "$", (cutouts, dress, path, index) =>
            Dress(scan, dress, path));
    }

    private static void Inventory(LegacyContentScan scan)
    {
        const string path = "$.ownedAccessories";
        Node inventory = scan.Root.Field("ownedAccessories", "$");
        if (inventory == null || inventory.Value == null) return;
        Node keys = inventory.Required("@Keys", path).Array(path + ".@Keys");
        Node values = inventory.Required("@Values", path).Array(path + ".@Values");
        if (keys.Children.Count != values.Children.Count)
            throw new FormatException(path + ": the accessory and quantity lists have different lengths.");

        for (int i = 0; i < keys.Children.Count; i++)
        {
            Node value = values.Children[i];
            string amount = scan.Raw(value);
            double quantity;
            if (!Double.TryParse(amount, NumberStyles.Float, CultureInfo.InvariantCulture, out quantity) ||
                Double.IsNaN(quantity) || Double.IsInfinity(quantity) || quantity < 0)
                throw new FormatException(path + ".@Values[" + i + "]: expected a nonnegative accessory quantity.");
            scan.AddPairedEntry("Accessory", keys, values, i, keys.Children[i], path + ".@Keys[" + i + "]",
                "Inventory quantity: " + amount);
        }
    }

    private static void Dress(LegacyContentScan scan, Node dress, string path)
    {
        if (dress == null || dress.Value == null) return;
        scan.EachEntry(dress, "accessoryStates", path, (states, item, itemPath, index) =>
        {
            // The placement owns its transform, trim path and bead count.
            scan.AddEntry("Accessory", states, index, item.Field("definition", itemPath),
                itemPath + ".definition", "Accessory placement " + (index + 1));
        });
    }
}

internal static class LegacyPatternRecovery
{
    // The four dress definitions and their preview fields use the same part names.
    private static readonly string[] Parts = { "Bodice", "Collar", "Sleeve", "Skirt" };

    internal static void Visit(LegacyContentScan scan)
    {
        scan.EachEntry(scan.Root, "unlockedPatterns", "$", (array, item, path, index) =>
            scan.AddEntry("Pattern", array, index, item, path, "Unlocked pattern"));

        foreach (string collection in new[] { "completedQuests", "activeCommissions" })
        {
            LegacyFabricRecovery.Each(scan.Root, collection, "$", (quest, path, index) =>
            {
                foreach (string part in Parts)
                {
                    string key = "preview" + part;
                    scan.Add("Pattern", quest.Field(key, path), path + "." + key,
                        "The sketchbook preview uses this " + part.ToLowerInvariant() + " pattern.");
                }
                var dress = quest.Field("dress", path);
                if (dress != null && dress.Value != null) VisitDress(scan, dress, path + ".dress");
            });
        }
        LegacyFabricRecovery.Each(scan.Root, "orphanedCutouts", "$", (dress, path, index) =>
            VisitDress(scan, dress, path));
    }

    private static void VisitDress(LegacyContentScan scan, LegacyFabricRecovery.Node dress, string path)
    {
        foreach (string part in Parts)
        {
            string key = part.ToLowerInvariant() + "Definition";
            scan.Add("Pattern", dress.Field(key, path), path + "." + key,
                "The dress uses this " + part.ToLowerInvariant() + " pattern for its panel and seam layout.");
        }
    }
}

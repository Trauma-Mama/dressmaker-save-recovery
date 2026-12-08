using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Threading;
using System.Web.Script.Serialization;

internal static class RecoveryFilesCheck
{
    private static int Main(string[] args)
    {
        AppDomain.CurrentDomain.AssemblyResolve += (sender, e) =>
        {
            string assembly = new AssemblyName(e.Name).Name + ".dll";
            string path = Path.Combine(args[0], "Dressmaker_Data", "Managed", assembly);
            return File.Exists(path) ? Assembly.LoadFrom(path) : null;
        };
        try { Run(args); return 0; }
        catch (Exception e) { Console.Error.WriteLine(e.ToString()); return 1; }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Run(string[] args)
    {
        string game = args[0], source = args[1], candidate = args[2], dest = args[3], live = args[4], mode = args[5];
        if (mode.StartsWith("pack-", StringComparison.Ordinal))
        {
            var catalog = WindowsCatalog.Load(game);
            string packFile = source + ".moddata.json";
            if (mode == "pack-locked")
            {
                using (File.Open(packFile, FileMode.Open, FileAccess.Read, FileShare.None))
                    new RecoveryReview(source, catalog);
                throw new InvalidOperationException("Review accepted a locked companion file.");
            }
            var review = new RecoveryReview(source, catalog);
            if (mode == "pack-changed" || mode == "pack-removed")
            {
                if (review.Choices.Count != 1 || review.Choices[0].PackName != "Test Pack")
                    throw new InvalidOperationException("The fixture must show the recorded pack during review.");
                review.Choices[0].Missing = true;
            }
            switch (mode)
            {
                case "pack-appeared": File.Copy(candidate, packFile); break;
                case "pack-changed":
                case "pack-opaque-changed": File.WriteAllText(packFile, "{}"); break;
                case "pack-removed": File.Delete(packFile); break;
                case "pack-unchanged": break;
                default: throw new ArgumentException("Unknown pack test: " + mode);
            }
            review.Export(dest, live);
            return;
        }
        string sha;
        using (var hash = SHA256.Create())
        using (var file = File.OpenRead(source)) sha = BitConverter.ToString(hash.ComputeHash(file)).Replace("-", "");
        if (mode == "stale") sha = new string('a', 64);
        List<string> ids = LegacyFabricRecovery.ThumbnailGuids(File.ReadAllText(source));
        if (mode == "path-injection") ids.Add(@"..\foreign");
        Action<string> beforePublish = null;
        if (mode == "late-loader-file") beforePublish = folder => File.WriteAllText(source + ".moddata.json", "{}");
        if (mode == "folderlock") beforePublish = folder =>
        {
            var reader = File.OpenRead(Path.Combine(folder, "recovered", "player.json"));
            var release = new Thread(() => { Thread.Sleep(350); reader.Dispose(); });
            release.Start();
        };
        var export = RecoveryFiles.Export(source, sha, File.ReadAllText(candidate), ids,
                                          "Changed one panel.", dest, game, live, beforePublish);
        Console.WriteLine(new JavaScriptSerializer().Serialize(new {
            export.DirectoryPath, export.HasSidecar, export.MissingThumbnails, export.RecoveredSha256
        }));
        if (mode == "export" || mode == "stale" || mode == "folderlock") return;
        string primary = Path.Combine(live, "player1.json");
        if (mode == "tamper") File.AppendAllText(Path.Combine(dest, "recovered", "player.json"), " ");
        if (mode == "retime") File.SetLastWriteTimeUtc(Path.Combine(dest, "recovered", "player.json"), DateTime.UtcNow);
        if (mode == "occupied") File.WriteAllText(primary, "current player");
        Action checkpoint = null;
        Process surrogate = null;
        if (mode == "race") checkpoint = () => File.WriteAllText(primary, "other application's save");
        if (mode == "siderace") checkpoint = () => File.WriteAllText(primary + ".lastgood", "unrelated backup");
        if (mode == "launch") checkpoint = () =>
        {
            surrogate = Process.Start(new ProcessStartInfo(args[6]) { UseShellExecute = false, CreateNoWindow = true });
            Thread.Sleep(150);
        };
        try
        {
            Console.WriteLine(RecoveryFiles.InstallTrial(export, live, "76561198000000001", 1, checkpoint));
        }
        finally
        {
            if (surrogate != null)
            {
                try { surrogate.Kill(); surrogate.WaitForExit(); }
                finally { surrogate.Dispose(); }
            }
        }
    }
}

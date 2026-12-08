// Test driver. Reads two fixtures and prints JSON. No game or save file writes.
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Web.Script.Serialization;

internal static class SelectiveCoreCheck
{
    public sealed class Choices
    {
        public string[] Available { get; set; }
        public Dictionary<string, string> Replacements { get; set; }
    }

    public static int Main(string[] args)
    {
        try
        {
            if (args.Length == 3)
                AppDomain.CurrentDomain.AssemblyResolve += (sender, e) =>
                {
                    string path = Path.Combine(args[2], new AssemblyName(e.Name).Name + ".dll");
                    return File.Exists(path) ? Assembly.LoadFrom(path) : null;
                };
            return Run(args);
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error.Message);
            return 1;
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int Run(string[] args)
    {
        var json = new JavaScriptSerializer();
        string input = File.ReadAllText(args[0]);
        var choices = json.Deserialize<Choices>(File.ReadAllText(args[1]));
        var installed = new HashSet<string>(choices.Available, StringComparer.Ordinal);
        var uses = LegacyFabricRecovery.Analyze(input, installed.Contains);
        List<string> changes;
        string repaired = LegacyFabricRecovery.RepairSelected(input, installed.Contains,
                                                               choices.Replacements, out changes);
        Console.WriteLine(json.Serialize(new { uses, changes, repaired }));
        return 0;
    }
}

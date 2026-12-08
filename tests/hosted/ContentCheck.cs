using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Web.Script.Serialization;

internal static class ContentCheck
{
    public static int Main(string[] args)
    {
        try
        {
            Console.OutputEncoding = new System.Text.UTF8Encoding(false);
            if (args.Length == 3)
                AppDomain.CurrentDomain.AssemblyResolve += (sender, e) => {
                    string path = Path.Combine(args[2], new AssemblyName(e.Name).Name + ".dll");
                    return File.Exists(path) ? Assembly.LoadFrom(path) : null;
                };
            return Run(args);
        }
        catch (Exception error) { Console.Error.WriteLine(error.Message); return 1; }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int Run(string[] args)
    {
        var json = new JavaScriptSerializer();
        var options = json.Deserialize<Dictionary<string, string[]>>(File.ReadAllText(args[1]));
        var stock = new HashSet<string>(options["Stock"], StringComparer.Ordinal);
        var scan = new LegacyContentScan(File.ReadAllText(args[0]), (kind, id) => stock.Contains(kind + ":" + id));
        List<string> changes;
        string repaired = scan.RemoveSelected(options["Selected"], out changes);
        Console.WriteLine(json.Serialize(new { uses = scan.Uses, changes, repaired }));
        return 0;
    }
}

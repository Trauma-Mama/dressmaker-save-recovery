using System;
using System.IO;
using System.Reflection;
using System.Windows.Forms;

internal static class Program
{
    private static string managed;

    [STAThread]
    private static void Main()
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        InitializeGameReader();
        Application.Run(new RecoveryWindow());
    }

    internal static void InitializeGameReader()
    {
        AppDomain.CurrentDomain.AssemblyResolve += ResolveGameAssembly;
    }

    internal static void UseGame(WindowsCatalog verified)
    {
        managed = verified.ManagedDirectory;
    }

    private static Assembly ResolveGameAssembly(object sender, ResolveEventArgs args)
    {
        if (managed == null) return null;
        var name = new AssemblyName(args.Name).Name;
        if (String.IsNullOrEmpty(name) || name != Path.GetFileName(name) ||
            name.EndsWith(".resources", StringComparison.OrdinalIgnoreCase)) return null;
        string path = Path.Combine(managed, name + ".dll");
        return File.Exists(path) ? Assembly.LoadFrom(path) : null;
    }
}

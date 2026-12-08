using System;
using System.Collections.Generic;
using System.Reflection;
using System.Windows.Forms;

internal static class Program
{
    private static WindowsCatalog catalog;
    private static readonly Dictionary<string, Assembly> readerAssemblies =
        new Dictionary<string, Assembly>(StringComparer.OrdinalIgnoreCase);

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
        lock (readerAssemblies) catalog = verified;
    }

    private static Assembly ResolveGameAssembly(object sender, ResolveEventArgs args)
    {
        string name = new AssemblyName(args.Name).Name;
        if (String.IsNullOrEmpty(name)) return null;
        lock (readerAssemblies)
        {
            if (catalog == null) return null;
            Assembly assembly;
            if (readerAssemblies.TryGetValue(name, out assembly)) return assembly;
            byte[] image = catalog.GetReaderImage(name);
            if (image == null) return null;
            // Loading the verified bytes also keeps CLR dependency probing out of the game folder.
            assembly = Assembly.Load(image);
            readerAssemblies.Add(name, assembly);
            return assembly;
        }
    }
}

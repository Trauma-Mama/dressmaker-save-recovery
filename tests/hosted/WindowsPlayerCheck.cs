// Exercise the packaged executable without showing windows on the user's desktop.
using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Windows.Forms;

internal static class WindowsPlayerCheck
{
    private static readonly BindingFlags Members = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    private static object Field(object item, string name) { return item.GetType().GetField(name, Members).GetValue(item); }
    private static object Call(object item, string name, params object[] args)
    {
        return item.GetType().GetMethod(name, Members).Invoke(item, args);
    }
    private static void Check(bool value, string error) { if (!value) throw new Exception(error); }
    private static string Hash(string file)
    {
        using (var handle = File.OpenRead(file))
        using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(handle)).Replace("-", "").ToLowerInvariant();
    }
    private static void Handles(Control control)
    {
        var handle = control.Handle;
        foreach (Control child in control.Controls) Handles(child);
    }
    private static void Frame(Form window, string path)
    {
        Handles(window);
        window.PerformLayout();
        using (var frame = new Bitmap(window.Width, window.Height))
        {
            window.DrawToBitmap(frame, new Rectangle(Point.Empty, window.Size));
            frame.Save(path, System.Drawing.Imaging.ImageFormat.Png);
        }
    }

    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            // exe, installed game directory, two-pack input, verified candidate, new output parent, optional trial.
            string output = args[4];
            Directory.CreateDirectory(output);
            var app = Assembly.LoadFrom(args[0]);
            app.GetType("Program").GetMethod("InitializeGameReader", BindingFlags.NonPublic | BindingFlags.Static)
                .Invoke(null, null);
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            using (var window = (Form)Activator.CreateInstance(app.GetType("RecoveryWindow", true), true))
            {
                Frame(window, Path.Combine(output, "01-start.png"));
                bool unknown = args.Length == 6 && args[5] == "unknown";
                try { Call(window, "LoadSelected", args[2], args[1]); }
                catch (TargetInvocationException e) {
                    if (!unknown) throw;
                    Console.WriteLine("Unsupported installation rejected: " + e.GetBaseException().Message);
                    Check(Directory.GetDirectories(output).Length == 0, "Unsupported input created a recovery folder");
                    return 0;
                }
                Check(!unknown, "Unknown installation was accepted");
                Handles(window);
                var list = (ListView)Field(window, "list");
                if (args.Length == 6 && args[5] == "clean")
                {
                    Check(list.Items.Count == 0, "Clean stock save listed a custom fabric");
                    Call(window, "WriteCopy", output);
                    string recovered = Directory.GetFiles(output, "player.json", SearchOption.AllDirectories)
                        .Single(p => Path.GetFileName(Path.GetDirectoryName(p)) == "recovered");
                    Check(Hash(recovered) == Hash(args[2]), "A clean file changed during export");
                    Console.WriteLine("Zero edits on clean save. SHA-256 " + Hash(recovered));
                    return 0;
                }
                Check(list.Items.Count == 27 && list.Items.Cast<ListViewItem>().All(r => r.SubItems[4].Text == "Keep"),
                      "Expected all 27 registered custom fabrics to start on Keep");
                foreach (ListViewItem row in list.Items) row.Selected = false;
                var selected = list.Items.Cast<ListViewItem>().First(r =>
                    r.SubItems[1].Text.Contains("Pink Christmas") && r.SubItems[2].Text.Contains("4.25"));
                selected.Selected = true;
                Call(window, "Selection");
                Call(window, "TogglePack");
                var dropdown = (ComboBox)Field(window, "replacements");
                Check(dropdown.Enabled && dropdown.SelectedItem.ToString() == "White cotton",
                      "Default replacement is not visible");
                int white = dropdown.SelectedIndex;
                dropdown.SelectedIndex = dropdown.FindStringExact("Burlap");
                Check(selected.SubItems[4].Text == "Use Burlap", "Chosen stock replacement did not update");
                dropdown.SelectedIndex = white;
                Check(list.Items.Cast<ListViewItem>().Count(r => r.SubItems[4].Text != "Keep") == 15,
                      "Wrong number of selected fabrics");
                Check(((Label)Field(window, "details")).Text.Contains("Rose Work"), "Commission missing from review");
                Frame(window, Path.Combine(output, "02-review.png"));
                Call(window, "WriteCopy", output);
                var export = Field(window, "export");
                string folder = (string)export.GetType().GetProperty("DirectoryPath").GetValue(export, null);
                Check(Hash(Path.Combine(folder, "recovered", "player.json")) == Hash(args[3]), "Different candidate");
                Check(Hash(Path.Combine(folder, "original", "player.json")) == Hash(args[2]), "Different backup");
                Frame(window, Path.Combine(output, "03-export.png"));
                if (args.Length == 6 && args[5] == "trial")
                {
                    Check(Environment.UserName.Equals("DressmakerTest", StringComparison.OrdinalIgnoreCase),
                          "A real trial requires the dedicated Windows test account");
                    string root = (string)app.GetType("SteamInstallation").GetProperty("SaveRoot").GetValue(null, null);
                    var install = app.GetType("RecoveryFiles").GetMethod("InstallTrial", BindingFlags.Static | BindingFlags.Public);
                    string placed = (string)install.Invoke(null, new object[] { export, root, "player", 0 });
                    Check(Hash(placed) == Hash(args[3]), "Wrong file in real isolated trial slot");
                    Console.WriteLine("Installed in isolated native LocalLow: " + placed);
                }
                Console.WriteLine("Reviewed 27, selected 15, matched original and candidate. Export: " + folder);
            }
            return 0;
        }
        catch (Exception error) { Console.Error.WriteLine(error.GetBaseException()); return 1; }
    }
}

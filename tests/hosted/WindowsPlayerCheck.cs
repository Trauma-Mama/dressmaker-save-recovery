// Exercise the packaged executable without showing windows on the user's desktop.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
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

    // Keep the test and any unexpected dialogs off the player's screen.
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateDesktop(string name, IntPtr device, IntPtr mode, uint flags,
                                               uint access, IntPtr security);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetThreadDesktop(IntPtr desktop);

    private static void PrivateDesktop()
    {
        IntPtr desktop = CreateDesktop("DressmakerPlayerTest-" + Guid.NewGuid().ToString("N"),
                                       IntPtr.Zero, IntPtr.Zero, 0, 0x000F01FF, IntPtr.Zero);
        if (desktop == IntPtr.Zero || !SetThreadDesktop(desktop)) throw new Win32Exception(Marshal.GetLastWin32Error());
    }

    private const string TestAccount = "76561198000000001";

    private static Form NewWindow(Assembly app, Func<string> pickSave, Func<string> pickFolder, string steamRoot,
                                  string saveRoot = null)
    {
        var ctor = app.GetType("RecoveryWindow", true).GetConstructors(Members)
            .Single(c => c.GetParameters().Length == (saveRoot == null ? 3 : 5));
        Delegate discovery = null;
        if (steamRoot != null)
        {
            var find = app.GetType("SteamInstallation").GetMethod("FindVerifiedGame",
                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic, null, new[] { typeof(string) }, null);
            discovery = Delegate.CreateDelegate(ctor.GetParameters()[2].ParameterType, steamRoot, find);
        }
        if (saveRoot == null) return (Form)ctor.Invoke(new object[] { pickSave, pickFolder, discovery });
        Directory.CreateDirectory(saveRoot);
        Func<string, string> account = root => {
            Check(root == saveRoot, "The form requested account data outside its test profile.");
            return TestAccount;
        };
        return (Form)ctor.Invoke(new object[] { pickSave, pickFolder, discovery, saveRoot, account });
    }

    private static IEnumerable<Control> Contents(Control owner)
    {
        foreach (Control c in owner.Controls)
        {
            yield return c;
            foreach (var child in Contents(c)) yield return child;
        }
    }

    private static void Click(Form window, string caption)
    {
        var button = Contents(window).OfType<Button>().Single(b => b.Text == caption);
        Check(button.Enabled, "Action disabled: " + caption);
        // A hidden form's button cannot receive physical input. Raise the same
        // Click event that invokes its normal production handler.
        typeof(Button).GetMethod("OnClick", BindingFlags.Instance | BindingFlags.NonPublic)
            .Invoke(button, new object[] { EventArgs.Empty });
    }

    private static void Page(Form window, string title)
    {
        Check(((Label)Field(window, "heading")).Text == title, "Expected page: " + title);
    }

    private static string VisibleCopy(Form window)
    {
        return String.Join("\n", Contents(window).OfType<Label>().Select(c => c.Text));
    }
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

    // Supply answers for the file dialogs and let the app check the game files.
    private static int CheckFlow(Assembly app, string[] args, string output)
    {
        string game = args[1], source = args[2], steam = args[3], mode = args[5];
        var folders = new Queue<string>();
        string secondSave = Path.Combine(output, "second-legacy.json");
        if (mode == "flow-retry")
        {
            File.Copy(source, secondSave);
            folders.Enqueue(Directory.CreateDirectory(Path.Combine(output, "unrelated-folder")).FullName);
            folders.Enqueue(game);
        }
        if (mode == "flow-unsupported") folders.Enqueue(game);
        if (mode == "flow-picker-cancel") folders.Enqueue(null);
        int savePrompts = 0, folderPrompts = 0;
        Func<string> pickSave = delegate {
            savePrompts++;
            if (mode == "flow-save-cancel") return null;
            return savePrompts == 1 ? source : secondSave;
        };
        Func<string> pickFolder = delegate {
            folderPrompts++;
            return folders.Count > 0 ? folders.Dequeue() : null;
        };
        using (var window = NewWindow(app, pickSave, pickFolder, mode == "flow-real-steam" ? null : steam,
                                      output + "-test-saves"))
        {
            Frame(window, Path.Combine(output, "01-start.png"));
            var opening = Contents(window).OfType<Button>().ToList();
            Check(opening.Count == 1 && opening[0].Text == "Choose save…", "Opening page must have one primary action");
            Click(window, "Choose save…");
            Check(savePrompts == 1 && folderPrompts == 0, "Unexpected dialog during automatic lookup");
            if (mode == "flow-save-cancel")
            {
                Page(window, "Dressmaker Save Recovery");
                return 0;
            }
            if (mode != "flow-auto" && mode != "flow-real-steam")
            {
                Page(window, "Locate Dressmaker");
                Frame(window, Path.Combine(output, "02-locate.png"));
                string reason = VisibleCopy(window);
                Check(reason.Contains("Select the folder containing Dressmaker.exe."), "Folder instructions missing: " + reason);
                bool unsupported = reason.IndexOf("unsupported", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                   reason.IndexOf("not supported", StringComparison.OrdinalIgnoreCase) >= 0;
                Check(unsupported == (mode == "flow-unsupported"), "Wrong discovery explanation: " + reason);
                if (mode == "flow-cancel") Click(window, "Cancel");
                else Click(window, "Browse for Dressmaker folder…");
                if (mode == "flow-picker-cancel" || mode == "flow-cancel")
                {
                    Page(window, "Dressmaker Save Recovery");
                    Check(folderPrompts == (mode == "flow-picker-cancel" ? 1 : 0), "Cancel opened another dialog");
                    return 0;
                }
                if (mode == "flow-retry")
                {
                    Page(window, "Locate Dressmaker");
                    Check(VisibleCopy(window) != reason, "Wrong folder did not update the explanation");
                    Frame(window, Path.Combine(output, "03-wrong-folder.png"));
                    Click(window, "Browse for Dressmaker folder…");
                }
            }
            Page(window, "Review save");
            Check(savePrompts == 1, "First selection was discarded");
            Check(Path.GetFullPath(source) == (string)Field(Field(window, "review"), "SourcePath"),
                  "Wrong save reviewed after finding the game");
            Check(folderPrompts == (mode == "flow-retry" ? 2 : mode == "flow-unsupported" ? 1 : 0),
                  "Unexpected number of folder prompts");
            if (mode == "flow-retry")
            {
                // The simulated Steam library is still empty, and the picker has
                // no more answers. Only a cached, verified installation can pass.
                Click(window, "Choose another save…");
                Page(window, "Review save");
                Check(savePrompts == 2 && folderPrompts == 2, "Verified manual installation was not reused");
                Check(Path.GetFullPath(secondSave) == (string)Field(Field(window, "review"), "SourcePath"),
                      "The second selection still shows the first save");
            }
            if (mode == "flow-auto" || mode == "flow-retry")
            {
                Call(window, "WriteCopy", output);
                Page(window, "Recovered copy created");
                string recovered = Directory.GetFiles(output, "player.json", SearchOption.AllDirectories)
                    .Single(p => Path.GetFileName(Path.GetDirectoryName(p)) == "recovered");
                Check(Hash(recovered) == Hash(source), "An export with every fabric kept must match the original");
            }
            Console.WriteLine(mode + ": " + savePrompts + " save selection(s), " + folderPrompts + " folder selection(s)");
            return 0;
        }
    }

    private static TabPage SwitchTab(TabControl tabs, string title)
    {
        var page = tabs.TabPages.Cast<TabPage>().Single(p => p.Text == title);
        tabs.SelectedTab = page;
        Application.DoEvents();
        return page;
    }

    private static void SelectItem(TabPage page, string name)
    {
        var list = Contents(page).OfType<ListView>().Single();
        foreach (ListViewItem item in list.Items) item.Selected = false;
        var selected = list.Items.Cast<ListViewItem>().Single(item => item.Text == name);
        selected.Focused = true;
        selected.Selected = true;
        Application.DoEvents();
    }

    private static CheckBox RemoveChoice(TabPage page)
    {
        return Contents(page).OfType<CheckBox>().Single(box => box.Text == "Remove from recovered copy");
    }

    private static int CheckQuestCache(Form window, string output, bool expectMatch)
    {
        window.Show();
        Application.DoEvents();
        var tabs = Contents(window).OfType<TabControl>().Single();
        Check(tabs.SelectedTab.Text == "Quests", "Quest-only saves should open on the Quests tab");
        var quests = SwitchTab(tabs, "Quests");
        var list = Contents(quests).OfType<ListView>().Single();
        SelectItem(quests, list.Items.Cast<ListViewItem>().Single().Text);
        string details = Contents(quests).OfType<TextBox>().Single().Text;
        Check(details.Contains("Cached story pack: example-story") == expectMatch,
              "The cache details did not match the installed fixture: " + details);
        if (!expectMatch) Check(details.Contains("could not be confirmed"), "Unconfirmed quest needs an explanation");
        var archive = Contents(quests).OfType<CheckBox>().Single();
        Check(!archive.Checked && (!expectMatch || !archive.Enabled), "Cached commissions should use the real cache");
        Call(window, "WriteCopy", output);
        Page(window, "Recovered copy created");
        return 0;
    }

    private static int CheckArchiveExport(Form window, string output, bool install)
    {
        window.Show();
        Application.DoEvents();
        var tabs = Contents(window).OfType<TabControl>().Single();
        var quests = SwitchTab(tabs, "Quests");
        var list = Contents(quests).OfType<ListView>().Single();
        SelectItem(quests, list.Items.Cast<ListViewItem>().Single().Text);
        var archive = Contents(quests).OfType<CheckBox>().Single();
        Check(archive.Enabled && !archive.Checked, "Expected an optional archive reference on a completed commission");
        archive.Checked = true;
        SwitchTab(tabs, "Fabrics");
        SwitchTab(tabs, "Quests");
        Check(archive.Checked, "Changing tabs lost the archive choice");
        Frame(window, Path.Combine(output, "05-archive-review.png"));
        Call(window, "WriteCopy", output);
        Page(window, "Recovered copy created");
        Check(Contents(window).OfType<Button>().Any(b => b.Text == "Install archive references"),
              "The export should offer installation as a separate action");
        if (install)
        {
            Click(window, "Install archive references");
            Check(VisibleCopy(window).Contains("Your archive references are installed"), "Installation did not finish");
        }
        return 0;
    }

    private static int CheckContentTabs(Form window, string output)
    {
        // Show the form on the private desktop so ListView raises its normal selection events.
        window.Show();
        Application.DoEvents();
        var tabs = Contents(window).OfType<TabControl>().Single();
        Check(tabs.TabPages.Cast<TabPage>().Select(t => t.Text)
              .SequenceEqual(new[] { "Fabrics", "Patterns", "Accessories", "Quests" }), "Missing review tab");
        var fabric = SwitchTab(tabs, "Fabrics");
        SelectItem(fabric, "Missing Test Silk");
        var mark = Contents(fabric).OfType<CheckBox>().Single();
        Check(mark.Enabled && !mark.Checked, "Expected fabric to start on Keep");
        mark.Checked = true;
        var patterns = SwitchTab(tabs, "Patterns");
        SelectItem(patterns, "Fitted Bodice");
        Check(!RemoveChoice(patterns).Enabled, "This pattern belongs to a saved dress");
        SelectItem(patterns, "Unused Bodice");
        var removePattern = RemoveChoice(patterns);
        Check(removePattern.Enabled && !removePattern.Checked, "Unworn pattern should start on Keep");
        removePattern.Checked = true;
        var accessories = SwitchTab(tabs, "Accessories");
        SelectItem(accessories, "Beaded Cuff");
        var removeAccessory = RemoveChoice(accessories);
        Check(removeAccessory.Enabled && !removeAccessory.Checked, "Accessory should start on Keep");
        removeAccessory.Checked = true;
        Frame(window, Path.Combine(output, "04-accessory-review.png"));
        var quests = SwitchTab(tabs, "Quests");
        SelectItem(quests, "Spring Request");
        Check(!Contents(quests).OfType<CheckBox>().Any(box => box.Enabled), "Story selection allowed removal");
        SwitchTab(tabs, "Patterns");
        SelectItem(patterns, "Unused Bodice");
        Check(RemoveChoice(patterns).Checked, "Switching tabs lost the pattern choice");
        SwitchTab(tabs, "Accessories");
        SelectItem(accessories, "Beaded Cuff");
        Check(RemoveChoice(accessories).Checked, "Switching tabs lost the accessory choice");
        Call(window, "WriteCopy", output);
        Page(window, "Recovered copy created");
        return 0;
    }

    private static int CheckFabricAttribution(Form window, string output)
    {
        window.Show();
        Application.DoEvents();
        var fabric = SwitchTab(Contents(window).OfType<TabControl>().Single(), "Fabrics");
        var rows = Contents(fabric).OfType<ListView>().Single().Items.Cast<ListViewItem>().ToArray();
        Check(rows.Length == 4 && rows.All(r => r.SubItems[4].Text == "Keep"), "Unexpected initial fabric choices");
        var pearl = rows.Single(r => r.Text == "Pearl Print");
        Check(pearl.SubItems[1].Text == "print-pack", "The roll's recorded name should identify its pack");
        Check(rows.Single(r => r.Text == "Another Print").SubItems[1].Text == "Unknown pack", "Unverified pack assigned");
        SelectItem(fabric, "Rose Print");
        Click(window, "Mark pack missing");
        Check(pearl.SubItems[4].Text == "Use White cotton" &&
              rows.Count(r => r.SubItems[4].Text != "Keep") == 2, "Pack selection missed or added a fabric");
        Call(window, "WriteCopy", output);
        Page(window, "Recovered copy created");
        return 0;
    }

    private static int CheckInterruptedTrial(Assembly app, string[] args, string output)
    {
        string game = args[1], source = args[2], saveRoot = args[3], mode = args[5];
        using (var window = NewWindow(app, () => source, () => game, Path.Combine(output, "empty-steam"), saveRoot))
        {
            if (mode != "interrupted-create")
                Page(window, "Interrupted trial installation");
            if (mode == "interrupted-create" || mode == "interrupted-result")
            {
                Click(window, "Choose save…");
                Page(window, "Locate Dressmaker");
                Click(window, "Browse for Dressmaker folder…");
                Page(window, "Review save");
                Call(window, "WriteCopy", output);
                Page(window, "Recovered copy created");
                if (mode == "interrupted-create")
                {
                    var install = app.GetType("RecoveryFiles").GetMethods(BindingFlags.Static | BindingFlags.NonPublic)
                        .Single(m => m.Name == "InstallTrial" && m.GetParameters().Length == 6);
                    Action<string> stop = point => { if (point == "auxiliary-placed") Environment.Exit(86); };
                    install.Invoke(null, new object[] { Field(window, "export"), saveRoot, TestAccount, 1, null, stop });
                    throw new Exception("Installation finished without exercising the abrupt-exit checkpoint.");
                }
            }
            Click(window, "Recheck slots");
            Click(window, "Finish interrupted trial in slot 2");
            Page(window, mode == "interrupted-result" ? "Recovered copy created" : "Dressmaker Save Recovery");
            Check(VisibleCopy(window).Contains("Trial ready in slot 2."), "Missing completion message in the app.");
            Check(!Contents(window).OfType<Button>().Any(b => b.Text.Contains("Finish interrupted trial")),
                  "The completed trial still appears as unfinished.");
            Check(Hash(Path.Combine(saveRoot, "player1.json")) == Hash(source), "Recovered the wrong save.");
            return 0;
        }
    }

    // The test supplies dialog answers. Starting without an OLE window lets the
    // thread move to the private desktop before creating the app's controls.
    [MTAThread]
    private static int Main(string[] args)
    {
        try
        {
            PrivateDesktop();
            // exe, installed game directory, two-pack input, verified candidate, new output parent, optional trial.
            string output = args[4];
            Directory.CreateDirectory(output);
            var app = Assembly.LoadFrom(args[0]);
            app.GetType("Program").GetMethod("InitializeGameReader", BindingFlags.NonPublic | BindingFlags.Static)
                .Invoke(null, null);
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            if (args.Length == 6 && args[5].StartsWith("flow-", StringComparison.Ordinal))
                return CheckFlow(app, args, output);
            if (args.Length == 6 && args[5].StartsWith("interrupted-", StringComparison.Ordinal))
                return CheckInterruptedTrial(app, args, output);

            string testRoot = args.Length == 6 && args[5] == "trial" ? null : output + "-test-saves";
            using (var window = NewWindow(app, () => args[2], () => args[1], Path.Combine(output, "empty-steam"), testRoot))
            {
                Frame(window, Path.Combine(output, "01-start.png"));
                bool unknown = args.Length == 6 && args[5] == "unknown";
                Click(window, "Choose save…");
                Page(window, "Locate Dressmaker");
                Click(window, "Browse for Dressmaker folder…");
                if (unknown)
                {
                    Page(window, "Locate Dressmaker");
                    Console.WriteLine("Unusable installation rejected. " + VisibleCopy(window));
                    Check(Directory.GetDirectories(output).Length == 0, "Unsupported input created a recovery folder");
                    return 0;
                }
                Page(window, "Review save");
                Handles(window);
                if (args.Length == 6 && args[5] == "content-tabs")
                    return CheckContentTabs(window, output);
                if (args.Length == 6 && args[5] == "fabric-attribution")
                    return CheckFabricAttribution(window, output);
                if (args.Length == 6 && (args[5] == "quest-cache-hit" || args[5] == "quest-cache-miss"))
                    return CheckQuestCache(window, output, args[5] == "quest-cache-hit");
                if (args.Length == 6 && (args[5] == "archive-export" || args[5] == "archive-install"))
                    return CheckArchiveExport(window, output, args[5] == "archive-install");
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

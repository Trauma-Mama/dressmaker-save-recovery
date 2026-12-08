using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

internal sealed class RecoveryWindow : Form
{
    private static readonly Color Ink = Color.FromArgb(35, 50, 50);
    private static readonly Color Teal = Color.FromArgb(29, 91, 88);
    private static readonly Color Paper = Color.FromArgb(249, 247, 242);
    private readonly Panel page = new Panel { Dock = DockStyle.Fill, Padding = new Padding(22, 14, 22, 10) };
    private readonly FlowLayoutPanel actions = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false };
    private readonly Label status = new Label { AutoEllipsis = true, Dock = DockStyle.Fill };
    private readonly Label heading = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft };
    private RecoveryReview review;
    private RecoveryFiles.ExportResult export;
    private ListView list;
    private Label details;
    private CheckBox mark;
    private ComboBox replacements;
    private Button markPack;
    private bool updating;
    private readonly Func<string> pickSaveFile;
    private readonly Func<string> pickGameFolder;
    private readonly Func<SteamInstallation.DiscoveryResult> discoverGame;
    private WindowsCatalog catalog;
    private bool trialPlaced;

    private sealed class StockOption
    {
        public string Guid;
        public string Name;
        public override string ToString() { return Name; }
    }

    public RecoveryWindow() : this(null, null, null) { }

    internal RecoveryWindow(Func<string> pickSaveFile, Func<string> pickGameFolder,
                            Func<SteamInstallation.DiscoveryResult> discoverGame)
    {
        this.pickSaveFile = pickSaveFile ?? ShowSavePicker;
        this.pickGameFolder = pickGameFolder ?? ShowGameFolderPicker;
        this.discoverGame = discoverGame ?? SteamInstallation.FindVerifiedGame;
        Text = "Dressmaker Save Recovery";
        Font = new Font("Segoe UI", 10f);
        BackColor = Paper;
        ForeColor = Ink;
        AutoScaleMode = AutoScaleMode.Dpi;
        MinimumSize = new Size(790, 600);
        Size = new Size(988, 705);
        StartPosition = FormStartPosition.CenterScreen;
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4 };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 75));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 49));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
        heading.Font = new Font(Font.FontFamily, 21, FontStyle.Bold);
        heading.Padding = new Padding(22, 0, 5, 0);
        heading.BackColor = Teal;
        heading.ForeColor = Color.White;
        actions.Padding = new Padding(20, 2, 0, 0);
        status.Padding = new Padding(22, 5, 10, 0);
        layout.Controls.Add(heading, 0, 0);
        layout.Controls.Add(page, 0, 1);
        layout.Controls.Add(actions, 0, 2);
        layout.Controls.Add(status, 0, 3);
        Controls.Add(layout);
        StartPage();
    }

    private static Label Copy(string value, float size = 10f)
    {
        return new Label { Text = value, Font = new Font("Segoe UI", size),
                           Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft };
    }

    private Button ActionButton(string caption, Action handler, bool primary = false)
    {
        var button = new Button { Text = caption, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
                                  Padding = new Padding(8, 3, 8, 3), FlatStyle = FlatStyle.Flat };
        button.ForeColor = primary ? Color.White : Ink;
        button.BackColor = primary ? Teal : Color.White;
        button.FlatAppearance.BorderColor = primary ? Teal : Color.Silver;
        button.Click += delegate { Try(handler); };
        return button;
    }

    private void Try(Action action)
    {
        try { action(); }
        catch (Exception ex)
        {
            var message = ex.GetBaseException().Message;
            status.Text = "Action stopped";
            MessageBox.Show(this, message, "Dressmaker Save Recovery", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        finally { UseWaitCursor = false; }
    }

    private void ResetPage(string title)
    {
        heading.Text = title;
        updating = true;
        while (page.Controls.Count > 0) page.Controls[0].Dispose();
        while (actions.Controls.Count > 0) actions.Controls[0].Dispose();
        updating = false;
        status.Text = "";
    }

    private void StartPage()
    {
        ResetPage("Dressmaker Save Recovery");
        var content = new TableLayoutPanel { Dock = DockStyle.Top, ColumnCount = 1, RowCount = 3,
                                              AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
        content.RowStyles.Add(new RowStyle(SizeType.Absolute, 52));
        content.RowStyles.Add(new RowStyle(SizeType.Absolute, 54));
        content.RowStyles.Add(new RowStyle(SizeType.Absolute, 54));
        content.Controls.Add(Copy("Choose the legacy save you want to recover.", 16));
        content.Controls.Add(Copy("Select a player.json file or its legacy backup. The app will look for Dressmaker in your Steam libraries."));
        content.Controls.Add(Copy("If you still have the missing pack, restoring it lets you keep the original fabric on your dress."));
        page.Controls.Add(content);
        actions.Controls.Add(ActionButton("Choose save…", ChooseSave, true));
        status.Text = "Windows · Legacy fabric recovery";
    }

    private string ShowGameFolderPicker()
    {
        using (var dialog = new FolderBrowserDialog {
            Description = "Select the folder containing Dressmaker.exe.", ShowNewFolderButton = false })
            return dialog.ShowDialog(this) == DialogResult.OK ? dialog.SelectedPath : null;
    }

    private string ShowSavePicker()
    {
        using (var dialog = new OpenFileDialog { Title = "Choose a legacy Dressmaker save",
                Filter = "Legacy saves and backups|player*.json;player*.lastgood;player*.v1*;*.bak|All files|*.*",
                CheckFileExists = true })
        {
            string root = SteamInstallation.SaveRoot;
            if (Directory.Exists(root)) dialog.InitialDirectory = root;
            return dialog.ShowDialog(this) == DialogResult.OK ? dialog.FileName : null;
        }
    }

    private void ChooseSave()
    {
        string file = pickSaveFile();
        if (file == null) return;
        UseWaitCursor = true;
        if (catalog == null)
        {
            status.Text = "Looking for Dressmaker in your Steam libraries…";
            status.Refresh();
            var result = discoverGame();
            if (result.Catalog == null)
            {
                LocateGamePage(file, result.UnsupportedBuildFound ?
                    "Steam found Dressmaker, but the installed build is unsupported by this preview." :
                    "The app couldn’t find a complete Dressmaker installation in your Steam libraries.");
                return;
            }
            catalog = result.Catalog;
        }
        OpenSave(file);
    }

    private void LocateGamePage(string file, string reason)
    {
        ResetPage("Locate Dressmaker");
        var body = new TableLayoutPanel { Dock = DockStyle.Top, ColumnCount = 1, RowCount = 3, Height = 154 };
        body.Controls.Add(Copy(reason));
        body.Controls.Add(Copy("Select the folder containing Dressmaker.exe.", 14));
        body.Controls.Add(Copy("This preview supports Windows builds 27172267 (ordinary release) and 27200779 (public beta)."));
        page.Controls.Add(body);
        actions.Controls.Add(ActionButton("Browse for Dressmaker folder…", delegate { BrowseForGame(file); }, true));
        actions.Controls.Add(ActionButton("Cancel", StartPage));
        status.Text = "Selected save · " + Path.GetFileName(file);
    }

    private void BrowseForGame(string file)
    {
        string folder = pickGameFolder();
        if (folder == null) { StartPage(); return; }
        UseWaitCursor = true;
        try { catalog = SteamInstallation.VerifyGameFolder(folder); }
        catch (InvalidDataException)
        {
            LocateGamePage(file, "This Dressmaker installation is unsupported by this preview. You can choose another copy.");
            return;
        }
        catch (IOException)
        {
            LocateGamePage(file, "The selected folder is missing required game files or could not be read. Choose the Dressmaker installation folder.");
            return;
        }
        catch (UnauthorizedAccessException)
        {
            LocateGamePage(file, "Windows could not open the selected folder. Choose a readable Dressmaker installation.");
            return;
        }
        OpenSave(file);
    }

    private void OpenSave(string file)
    {
        Program.UseGame(catalog);
        review = new RecoveryReview(file, catalog);
        export = null;
        trialPlaced = false;
        ReviewPage();
    }

    private void ReviewPage()
    {
        ResetPage("Review fabrics");
        var body = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4 };
        body.RowStyles.Add(new RowStyle(SizeType.Absolute, 54));
        body.RowStyles.Add(new RowStyle(SizeType.Percent, 62));
        body.RowStyles.Add(new RowStyle(SizeType.Absolute, 49));
        body.RowStyles.Add(new RowStyle(SizeType.Percent, 38));
        page.Controls.Add(body);
        body.Controls.Add(Copy(review.Choices.Count == 0 ?
            "All fabric references match this build’s stock catalog. You can export an unchanged copy." :
            "Every custom fabric starts on Keep. Mark a fabric missing only when you want to remove its rolls and replace it on dresses and swatches."), 0, 0);
        list = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, MultiSelect = false,
                              HideSelection = false, AccessibleName = "Custom fabrics" };
        list.Columns.Add("Fabric", 220);
        list.Columns.Add("Recorded pack", 155);
        list.Columns.Add("Inventory", 122);
        list.Columns.Add("Dress uses", 122);
        list.Columns.Add("Action", 155);
        list.ClientSizeChanged += delegate {
            int area = Math.Max(700, list.ClientSize.Width - SystemInformation.VerticalScrollBarWidth - 4);
            int[] weights = { 25, 23, 14, 16, 22 };
            for (int i = 0; i < weights.Length; i++) list.Columns[i].Width = area * weights[i] / 100;
        };
        foreach (var choice in review.Choices)
        {
            var row = new ListViewItem(new[] { choice.Name, choice.PackName ?? "Unknown pack", choice.Inventory,
                                               choice.DesignSummary, Decision(choice) }) { Tag = choice };
            list.Items.Add(row);
        }
        body.Controls.Add(list, 0, 1);
        var editor = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, Padding = new Padding(0, 6, 0, 0) };
        mark = new CheckBox { Text = "Mark missing", AutoSize = true, Margin = new Padding(4, 6, 10, 0) };
        replacements = new ComboBox { Width = 240, DropDownStyle = ComboBoxStyle.DropDownList,
                                      AccessibleName = "Verified stock replacement" };
        foreach (var stock in review.Catalog.Fabrics.OrderBy(x => x.Value, StringComparer.CurrentCultureIgnoreCase))
            replacements.Items.Add(new StockOption { Guid = stock.Key, Name = RecoveryReview.FriendlyName(stock.Value) });
        editor.Controls.Add(mark);
        editor.Controls.Add(new Label { Text = "Replace with", AutoSize = true, Margin = new Padding(0, 7, 3, 0) });
        editor.Controls.Add(replacements);
        markPack = ActionButton("Mark pack missing", TogglePack);
        editor.Controls.Add(markPack);
        body.Controls.Add(editor, 0, 2);
        var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true, Padding = new Padding(6, 8, 6, 4) };
        details = new Label { AutoSize = true, MaximumSize = new Size(870, 0), AccessibleName = "Fabric uses" };
        scroll.Controls.Add(details);
        body.Controls.Add(scroll, 0, 3);
        list.SelectedIndexChanged += delegate { Selection(); };
        mark.CheckedChanged += delegate {
            if (updating || Selected == null) return;
            Selected.Missing = mark.Checked;
            RefreshRows();
        };
        replacements.SelectedIndexChanged += delegate {
            var option = replacements.SelectedItem as StockOption;
            if (updating || Selected == null || option == null) return;
            Selected.ReplacementGuid = option.Guid;
            RefreshRows();
        };
        if (list.Items.Count > 0) list.Items[0].Selected = true;
        actions.Controls.Add(ActionButton("Create recovered copy…", CreateCopy, true));
        actions.Controls.Add(ActionButton("Choose another save…", ChooseSave));
        Selection();
    }

    private FabricChoice Selected { get { return list.SelectedItems.Count == 0 ? null : (FabricChoice)list.SelectedItems[0].Tag; } }

    private string Decision(FabricChoice f)
    {
        return f.Missing ? "Use " + RecoveryReview.FriendlyName(review.Catalog.Fabrics[f.ReplacementGuid]) : "Keep";
    }

    private void Selection()
    {
        if (updating) return;
        updating = true;
        try
        {
            var f = Selected;
            mark.Enabled = f != null;
            mark.Checked = f != null && f.Missing;
            replacements.Enabled = mark.Checked;
            string guid = f == null ? RecoveryReview.WhiteCotton : f.ReplacementGuid;
            replacements.SelectedItem = replacements.Items.Cast<StockOption>().First(x => x.Guid == guid);
            markPack.Enabled = f != null && f.PackId != null;
            markPack.Text = f != null && f.PackId != null && review.Choices.Where(c => c.PackId == f.PackId).All(c => c.Missing) ?
                "Keep entire pack" : "Mark pack missing";
            details.Text = f == null ? "" : f.SavedName + Environment.NewLine +
                String.Join(Environment.NewLine, f.Uses.Select(FabricChoice.FormatUse));
            status.Text = String.Format("{0}  ·  Build {1}  ·  {2} of {3} custom fabrics marked missing",
                Path.GetFileName(review.SourcePath), review.Catalog.BuildId, review.Choices.Count(c => c.Missing), review.Choices.Count);
        }
        finally { updating = false; }
    }

    private void RefreshRows()
    {
        foreach (ListViewItem row in list.Items) row.SubItems[4].Text = Decision((FabricChoice)row.Tag);
        Selection();
    }

    private void TogglePack()
    {
        var selected = Selected;
        if (selected == null || selected.PackId == null) return;
        var members = review.Choices.Where(c => c.PackId == selected.PackId).ToList();
        bool missing = members.Any(c => !c.Missing);
        foreach (var member in members) member.Missing = missing;
        RefreshRows();
    }

    private void CreateCopy()
    {
        using (var dialog = new FolderBrowserDialog { Description = "Choose where to create a new Dressmaker recovery folder" })
        {
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            WriteCopy(dialog.SelectedPath);
        }
    }

    internal void WriteCopy(string parent)
    {
        string name = "Dressmaker recovery " + DateTime.Now.ToString("yyyy-MM-dd HHmmss") + " " +
                      Guid.NewGuid().ToString("N").Substring(0, 5);
        UseWaitCursor = true;
        export = review.Export(Path.Combine(parent, name), SteamInstallation.SaveRoot);
        trialPlaced = false;
        ResultPage();
    }

    private void ResultPage()
    {
        ResetPage("Recovered copy created");
        string saveRoot = SteamInstallation.SaveRoot;
        string account = SteamInstallation.ConfirmedAccount(saveRoot);
        var slots = WindowsSaveSlots.Inspect(saveRoot, account);
        var free = slots.Where(s => s.Eligible).ToArray();
        var body = new TableLayoutPanel { Dock = DockStyle.Top, Height = 246, ColumnCount = 1, RowCount = 4 };
        body.Controls.Add(Copy("Your original, recovered save and change report are in this folder.", 14));
        body.Controls.Add(new TextBox { Text = export.DirectoryPath, ReadOnly = true, Dock = DockStyle.Fill });
        string message = trialPlaced ? "The copy is in its own slot. Open Dressmaker to try the recovered dress." :
            (free.Length > 0 ? "To try the copy, close Dressmaker and choose an empty slot." :
             (slots.All(s => s.State == WindowsSaveSlots.SlotState.Occupied) ?
                "All three slots are occupied. Your exported copy is available in the folder above." :
                "An empty slot could not be verified for this Steam account. Your exported copy is available in the folder above."));
        body.Controls.Add(Copy(message));
        var choices = new FlowLayoutPanel { Dock = DockStyle.Fill };
        if (!trialPlaced)
            foreach (var slot in free)
            {
                int index = slot.Index;
                choices.Controls.Add(ActionButton("Try in slot " + (index + 1), delegate {
                    string current = SteamInstallation.ConfirmedAccount(saveRoot);
                    if (current == null || current != account) throw new IOException("Steam account changed. Recheck slots.");
                    RecoveryFiles.InstallTrial(export, saveRoot, current, index);
                    trialPlaced = true;
                    ResultPage();
                }));
            }
        body.Controls.Add(choices);
        page.Controls.Add(body);
        actions.Controls.Add(ActionButton("Open recovery folder", delegate {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(export.DirectoryPath) { UseShellExecute = true });
        }, true));
        if (!trialPlaced) actions.Controls.Add(ActionButton("Recheck slots", ResultPage));
        actions.Controls.Add(ActionButton("Choose another save…", ChooseSave));
        status.Text = export.MissingThumbnails.Length == 0 ? "Available thumbnails included" :
            export.MissingThumbnails.Length + " thumbnail(s) could not be found. See the report.";
    }
}

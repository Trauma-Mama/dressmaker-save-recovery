using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

internal sealed class RecoveryWindow : Form
{
    private static readonly bool HighContrast = SystemInformation.HighContrast;
    private static readonly Color Ink = HighContrast ? SystemColors.WindowText : Color.FromArgb(59, 43, 36);
    private static readonly Color Walnut = HighContrast ? SystemColors.Highlight : Color.FromArgb(69, 47, 39);
    private static readonly Color Cream = HighContrast ? SystemColors.HighlightText : Color.FromArgb(255, 246, 224);
    private static readonly Color Paper = HighContrast ? SystemColors.Window : Color.FromArgb(245, 237, 222);
    private static readonly Color PageColor = HighContrast ? SystemColors.Window : Color.FromArgb(254, 249, 238);
    private static readonly Color Brass = HighContrast ? SystemColors.WindowText : Color.FromArgb(172, 140, 101);
    private static readonly Color Rose = HighContrast ? SystemColors.WindowText : Color.FromArgb(145, 65, 70);
    private const string DisplayFace = "Segoe Print";
    private readonly Font titleFont = new Font(DisplayFace, 20f, FontStyle.Bold);
    private readonly Font leadFont = new Font(DisplayFace, 14.5f);
    private readonly Font buttonFont = new Font(DisplayFace, 10f, FontStyle.Bold);
    private readonly Font bodyFont = new Font("Segoe UI", 10f);
    private readonly Bitmap sewingNotions;
    private readonly Panel page = new Panel { Dock = DockStyle.Fill, Padding = new Padding(22, 14, 22, 10) };
    private readonly FlowLayoutPanel actions = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false };
    private readonly Label status = new Label { AutoEllipsis = true, Dock = DockStyle.Fill };
    private readonly Label heading = new Label { Dock = DockStyle.Fill, Margin = Padding.Empty, TextAlign = ContentAlignment.MiddleLeft };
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
    private readonly string saveRoot;
    private readonly Func<string, string> confirmAccount;
    private WindowsCatalog catalog;
    private bool trialPlaced;
    private bool archiveReferencesInstalled;

    private sealed class StockOption
    {
        public string Guid;
        public string Name;
        public override string ToString() { return Name; }
    }

    public RecoveryWindow() : this(null, null, null) { }

    internal RecoveryWindow(Func<string> pickSaveFile, Func<string> pickGameFolder,
                            Func<SteamInstallation.DiscoveryResult> discoverGame)
        : this(pickSaveFile, pickGameFolder, discoverGame, SteamInstallation.SaveRoot, SteamInstallation.ConfirmedAccount) { }

    internal RecoveryWindow(Func<string> pickSaveFile, Func<string> pickGameFolder,
                            Func<SteamInstallation.DiscoveryResult> discoverGame, string saveRoot,
                            Func<string, string> confirmAccount)
    {
        this.pickSaveFile = pickSaveFile ?? ShowSavePicker;
        this.pickGameFolder = pickGameFolder ?? ShowGameFolderPicker;
        this.discoverGame = discoverGame ?? SteamInstallation.FindVerifiedGame;
        this.saveRoot = saveRoot;
        this.confirmAccount = confirmAccount;
        Text = "Dressmaker Save Recovery";
        Font = bodyFont;
        using (var art = typeof(RecoveryWindow).Assembly.GetManifestResourceStream("Dressmaker.SewingNotions.png"))
        using (var image = Image.FromStream(art)) sewingNotions = new Bitmap(image);
        BackColor = Paper;
        ForeColor = Ink;
        AutoScaleMode = AutoScaleMode.Dpi;
        MinimumSize = new Size(790, 600);
        Size = new Size(988, 705);
        StartPosition = FormStartPosition.CenterScreen;
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4 };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 75));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
        heading.Font = titleFont;
        heading.Padding = new Padding(63, 0, 12, 0);
        heading.BackColor = Walnut;
        heading.ForeColor = Cream;
        heading.Paint += PaintCover;
        actions.AutoSize = true;
        actions.Padding = new Padding(20, 2, 0, 4);
        status.Padding = new Padding(22, 5, 10, 0);
        layout.Controls.Add(heading, 0, 0);
        layout.Controls.Add(page, 0, 1);
        layout.Controls.Add(actions, 0, 2);
        layout.Controls.Add(status, 0, 3);
        Controls.Add(layout);
        StartPage();
    }

    private Label Copy(string value, bool lead = false)
    {
        return new Label { Text = value, Font = lead ? leadFont : bodyFont, AutoSize = lead,
                           Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft };
    }

    private void PaintCover(object sender, PaintEventArgs e)
    {
        if (HighContrast) return;
        var g = e.Graphics;
        var state = g.Save();
        float scale = g.DpiX / 96f;
        g.ScaleTransform(scale, scale);
        float h = heading.Height / scale, w = heading.Width / scale;
        using (var brass = new Pen(Brass))
        using (var ribbon = new SolidBrush(Rose))
        {
            g.DrawLine(brass, 0, h - 5, w, h - 5);
            g.FillPolygon(ribbon, new[] { new PointF(26, 0), new PointF(44, 0), new PointF(44, h - 12),
                new PointF(35, h - 20), new PointF(26, h - 12) });
        }
        g.Restore(state);
    }

    private static void PaintPaper(object sender, PaintEventArgs e)
    {
        if (HighContrast) return;
        var panel = (Control)sender;
        var g = e.Graphics;
        float inset = 5 * g.DpiX / 96f;
        using (var rule = new Pen(Brass))
        {
            g.DrawRectangle(rule, 0, 0, panel.ClientSize.Width - 1, panel.ClientSize.Height - 1);
            g.DrawRectangle(rule, inset, inset, panel.ClientSize.Width - 2 * inset - 1, panel.ClientSize.Height - 2 * inset - 1);
        }
    }

    private Button ActionButton(string caption, Action handler, bool primary = false)
    {
        var button = new Button { Text = caption, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
                                  Font = buttonFont, Padding = new Padding(10, 4, 10, 4), FlatStyle = FlatStyle.Flat };
        button.ForeColor = primary ? Cream : Ink;
        button.BackColor = primary ? Walnut : PageColor;
        button.FlatAppearance.BorderColor = Brass;
        if (!HighContrast)
        {
            button.FlatAppearance.MouseOverBackColor = primary ? Color.FromArgb(91, 62, 48) : Paper;
            button.FlatAppearance.MouseDownBackColor = primary ? Ink : Color.FromArgb(232, 216, 193);
        }
        button.Click += delegate { Try(handler); };
        return button;
    }

    private void Try(Action action)
    {
        try { action(); }
        catch (Exception ex)
        {
            var cause = ex.GetBaseException();
            var message = cause is PathTooLongException ? WindowsPath.TooLong().Message : cause.Message;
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
        actions.Visible = true;
        updating = false;
        status.Text = "";
    }

    private void StartPage()
    {
        string account = confirmAccount(saveRoot);
        RecoveryFiles.TrialResumeInfo[] pending;
        string checkError = null;
        try { pending = InterruptedTrials(account); }
        catch (IOException ex) { pending = new RecoveryFiles.TrialResumeInfo[0]; checkError = ex.Message; }
        catch (UnauthorizedAccessException ex) { pending = new RecoveryFiles.TrialResumeInfo[0]; checkError = ex.Message; }
        if (pending.Length > 0)
        {
            ResetPage("Interrupted trial installation");
            var trials = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoScroll = true,
                FlowDirection = FlowDirection.TopDown, WrapContents = false };
            trials.Controls.Add(Copy("Close Dressmaker before finishing a trial.", true));
            AddInterruptedChoices(trials, pending, account);
            page.Controls.Add(trials);
            actions.Controls.Add(ActionButton("Recheck slots", StartPage));
            actions.Controls.Add(ActionButton("Choose save…", ChooseSave));
            return;
        }
        ResetPage("Dressmaker Save Recovery");
        actions.Visible = false;
        var sheet = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 3,
            BackColor = PageColor, Padding = new Padding(32, 17, 24, 17) };
        sheet.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 59));
        sheet.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 41));
        sheet.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        sheet.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        sheet.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        sheet.Paint += PaintPaper;
        page.Controls.Add(sheet);
        var content = new TableLayoutPanel { Dock = DockStyle.Top, ColumnCount = 1, AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = new Padding(0, 0, 14, 0) };
        content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        sheet.Controls.Add(content, 0, 1);
        var title = Copy("Choose a save to recover", true);
        title.AutoSize = true;
        title.ForeColor = Rose;
        title.Margin = new Padding(0, 0, 0, 12);
        content.Controls.Add(title);
        var instruction = Copy("Select your old player.json file or a legacy backup. The app will look for Dressmaker in your Steam libraries.");
        instruction.AutoSize = true;
        instruction.Margin = Padding.Empty;
        content.Controls.Add(instruction);
        var choose = ActionButton("Choose save…", ChooseSave, true);
        choose.Margin = new Padding(0, 17, 0, 20);
        content.Controls.Add(choose);
        var tip = Copy("If you still have the missing pack, reinstalling it can bring back the original design.");
        tip.AutoSize = true;
        tip.Margin = Padding.Empty;
        content.Controls.Add(tip);
        content.ClientSizeChanged += delegate {
            int width = content.ClientSize.Width;
            if (width > 0)
                title.MaximumSize = instruction.MaximumSize = tip.MaximumSize = new Size(width, 0);
        };
        var illustration = new PictureBox { Image = sewingNotions, SizeMode = PictureBoxSizeMode.Zoom,
            Dock = DockStyle.Fill, TabStop = false, AccessibleRole = AccessibleRole.Graphic,
            AccessibleName = "Sewing notions", Margin = new Padding(4, 8, 4, 8) };
        sheet.Controls.Add(illustration, 1, 0);
        sheet.SetRowSpan(illustration, 3);
        status.Text = checkError == null ? "Windows · Legacy saves" : "Could not check interrupted trials. " + checkError;
    }

    private RecoveryFiles.TrialResumeInfo[] InterruptedTrials(string account)
    {
        return account == null ? new RecoveryFiles.TrialResumeInfo[0] :
            RecoveryFiles.FindInterruptedTrials(saveRoot, account, null);
    }

    private void AddInterruptedChoices(Control container, RecoveryFiles.TrialResumeInfo[] pending, string account)
    {
        foreach (var trial in pending)
        {
            var attempt = trial;
            int number = attempt.SlotIndex + 1;
            if (!attempt.CanResume)
            {
                var explanation = Copy("Slot " + number + " · " + attempt.Message);
                explanation.AutoSize = true;
                explanation.MaximumSize = new Size(Math.Max(320, ClientSize.Width - 110), 0);
                container.Controls.Add(explanation);
                continue;
            }
            container.Controls.Add(ActionButton("Finish interrupted trial in slot " + number, delegate {
                string current = confirmAccount(saveRoot);
                if (current == null || current != account)
                    throw new IOException("Steam account changed. Recheck slots.");
                var game = catalog ?? discoverGame().Catalog;
                if (game == null || !String.Equals(game.GameRoot, attempt.GameDirectory, StringComparison.OrdinalIgnoreCase))
                {
                    string folder = pickGameFolder();
                    if (folder == null) return;
                    game = SteamInstallation.VerifyGameFolder(folder);
                }
                if (confirmAccount(saveRoot) != current)
                    throw new IOException("Steam account changed. Recheck slots.");
                RecoveryFiles.ResumeTrial(saveRoot, current, game.GameRoot, attempt.TransactionId);
                if (export == null) StartPage(); else ResultPage();
                status.Text = "Trial ready in slot " + number + ". Open Dressmaker to try it.";
            }));
        }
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
            if (Directory.Exists(saveRoot)) dialog.InitialDirectory = saveRoot;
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
        body.Controls.Add(Copy("Select the folder containing Dressmaker.exe.", true));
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
        catch (PathTooLongException)
        {
            LocateGamePage(file, WindowsPath.TooLong().Message);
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
        ResetPage("Review save");
        var tabs = new TabControl { Dock = DockStyle.Fill, AccessibleName = "Save categories" };
        page.Controls.Add(tabs);
        var fabricTab = new TabPage("Fabrics") { BackColor = Paper, Padding = new Padding(7) };
        tabs.TabPages.Add(fabricTab);
        BuildFabricTab(fabricTab);
        int firstPopulated = 0;
        foreach (string category in new[] { "Pattern", "Accessory", "Quest" })
        {
            BuildContentTab(tabs, category);
            if (review.Choices.Count == 0 && firstPopulated == 0 &&
                (review.OtherContent.Any(c => c.Category == category) || review.ContentScan.ReviewProblem(category) != null))
                firstPopulated = tabs.TabPages.Count - 1;
        }
        tabs.SelectedIndex = firstPopulated;
        tabs.SelectedIndexChanged += delegate { UpdateReviewStatus(); };
        actions.Controls.Add(ActionButton("Create recovered copy…", CreateCopy, true));
        actions.Controls.Add(ActionButton("Choose another save…", ChooseSave));
        UpdateReviewStatus();
    }

    private void BuildFabricTab(TabPage tab)
    {
        var body = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4 };
        body.RowStyles.Add(new RowStyle(SizeType.Absolute, 54));
        body.RowStyles.Add(new RowStyle(SizeType.Percent, 62));
        body.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        body.RowStyles.Add(new RowStyle(SizeType.Percent, 38));
        tab.Controls.Add(body);
        body.Controls.Add(Copy(review.Choices.Count == 0 ?
            "All fabric references match this build’s stock catalog." :
            "Every custom fabric starts on Keep. Mark a fabric missing only when you want to remove its rolls and replace it on dresses and swatches."), 0, 0);
        list = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, MultiSelect = false,
                              ForeColor = Ink, BackColor = PageColor, BorderStyle = BorderStyle.FixedSingle,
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
        var editor = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = false, Padding = new Padding(0, 6, 0, 3) };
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
        Selection();
    }

    private void BuildContentTab(TabControl tabs, string category)
    {
        string plural = category == "Accessory" ? "Accessories" : category + "s";
        var tab = new TabPage(plural) { BackColor = Paper, Padding = new Padding(7) };
        tabs.TabPages.Add(tab);
        var body = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4 };
        body.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        body.RowStyles.Add(new RowStyle(SizeType.Percent, 52));
        body.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        body.RowStyles.Add(new RowStyle(SizeType.Percent, 48));
        tab.Controls.Add(body);
        var choices = review.OtherContent.Where(c => c.Category == category).ToList();
        string problem = review.ContentScan.ReviewProblem(category);
        string guide;
        if (problem != null) guide = "This section could not be reviewed. Its entries are protected. " + problem;
        else if (choices.Count == 0) guide = "No custom " + plural.ToLowerInvariant() + " found in the reviewed fields of this save.";
        else if (category == "Pattern") guide = "You can remove an unused pattern unlock. A dress, cutout or sketchbook preview keeps the pattern that gives it its shape.";
        else if (category == "Accessory") guide = "Choose an accessory only if you want to remove its inventory, placements and accessory swatches from the recovered copy.";
        else guide = "Story packs can use earlier commission outcomes to unlock later ones. Select a quest to see its saved progress and recovery options.";
        var intro = Copy(guide);
        intro.AutoSize = true;
        intro.Margin = new Padding(3, 6, 3, 9);
        body.Controls.Add(intro, 0, 0);
        var items = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true,
            MultiSelect = false, HideSelection = false, AccessibleName = plural, ForeColor = Ink, BackColor = PageColor };
        items.Columns.Add(category, 280);
        items.Columns.Add("Saved uses", 120);
        items.Columns.Add("Action", 220);
        items.ClientSizeChanged += delegate {
            int width = Math.Max(360, items.ClientSize.Width - SystemInformation.VerticalScrollBarWidth - 4);
            items.Columns[0].Width = width / 2;
            items.Columns[1].Width = width / 5;
            items.Columns[2].Width = width - width / 2 - width / 5;
        };
        foreach (var choice in choices)
            items.Items.Add(new ListViewItem(new[] { choice.Name, choice.Uses.Count.ToString(), choice.Decision }) { Tag = choice });
        body.Controls.Add(items, 0, 1);
        bool questTab = category == "Quest";
        var action = new CheckBox { Text = questTab ? "Create an archive reference for this commission" :
            "Remove from recovered copy", AutoSize = true, Enabled = false, Margin = new Padding(4, 8, 0, 7) };
        body.Controls.Add(action, 0, 2);
        var info = new TextBox { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical,
            AccessibleName = category + " details", BackColor = PageColor, ForeColor = Ink };
        body.Controls.Add(info, 0, 3);
        bool syncing = false;
        Action show = delegate {
            var row = items.SelectedItems.Cast<ListViewItem>().FirstOrDefault();
            var item = row == null ? null : (ContentChoice)row.Tag;
            syncing = true;
            action.Enabled = item != null && (questTab ? item.ArchiveReference != null : item.CanRemove);
            action.Checked = item != null && (questTab ? item.IncludeArchiveReference : item.Remove);
            syncing = false;
            if (item == null) { info.Clear(); return; }
            var lines = new List<string>();
            if (item.PackName != null) lines.Add("Recorded pack  " + item.PackName);
            if (questTab)
            {
                lines.Add(item.StoryPack != null ? "Cached story pack: " + item.StoryPack :
                    "A matching commission could not be confirmed in this installation’s story cache.");
                if (item.ArchiveReference != null)
                    lines.Add("If the pack and its cache are gone, Yuuma’s loader 0.8.0 can use an archive reference to reopen this dress. The entry uses Rose as its stand-in client. Reinstall the original pack for its client, dialogue and future visits.");
                else if (item.StoryPack == null)
                    lines.Add("This commission needs its original story pack or cache.");
            }
            if (category == "Pattern" && !item.CanRemove)
                lines.Add("Reinstall the pattern pack to recover the original cut. A different shape can have different panels and seams.");
            if (category == "Accessory" && !item.CanRemove)
                lines.Add("A sketchbook swatch uses both this accessory and a fabric. Keep the swatch by leaving this accessory in place.");
            foreach (var use in item.Uses) lines.Add(ContentChoice.DescribeUse(use));
            lines.Add("");
            lines.Add("Saved ID  " + item.Guid);
            info.Lines = lines.ToArray();
        };
        items.SelectedIndexChanged += delegate { show(); };
        action.CheckedChanged += delegate {
            if (syncing || items.SelectedItems.Count == 0) return;
            var row = items.SelectedItems[0];
            var choice = (ContentChoice)row.Tag;
            if (questTab)
            {
                if (choice.ArchiveReference == null) return;
                choice.IncludeArchiveReference = action.Checked;
            }
            else
            {
                if (!choice.CanRemove) return;
                choice.Remove = action.Checked;
            }
            row.SubItems[2].Text = choice.Decision;
            UpdateReviewStatus();
        };
        if (items.Items.Count > 0) items.Items[0].Selected = true;
    }

    private void UpdateReviewStatus()
    {
        int count = review.Choices.Count(c => c.Missing) + review.OtherContent.Count(c => c.Remove || c.IncludeArchiveReference);
        status.Text = String.Format("{0}  ·  Build {1}  ·  {2} {3} marked for recovery",
            Path.GetFileName(review.SourcePath), review.Catalog.BuildId, count, count == 1 ? "item" : "items");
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
            UpdateReviewStatus();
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
        export = review.Export(Path.Combine(parent, name), saveRoot);
        trialPlaced = false;
        archiveReferencesInstalled = false;
        ResultPage();
    }

    private void ResultPage()
    {
        ResetPage("Recovered copy created");
        string account = confirmAccount(saveRoot);
        var slots = WindowsSaveSlots.Inspect(saveRoot, account);
        var pending = InterruptedTrials(account);
        var free = slots.Where(s => s.Eligible && !pending.Any(t => t.SlotIndex == s.Index)).ToArray();
        var body = new TableLayoutPanel { Dock = DockStyle.Fill, AutoScroll = true, ColumnCount = 1, RowCount = 4 };
        body.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        body.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        body.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        body.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        body.Controls.Add(Copy("Your original, recovered save and change report are in this folder.", true));
        body.Controls.Add(new TextBox { Text = export.DirectoryPath, ReadOnly = true, Dock = DockStyle.Fill });
        string message = trialPlaced ? "The copy is in its own slot. Open Dressmaker to try the recovered dress." :
            (free.Length > 0 ? "To try the copy, close Dressmaker and choose an empty slot." :
             (slots.All(s => s.State == WindowsSaveSlots.SlotState.Occupied) ?
                "All three slots are occupied. Your exported copy is available in the folder above." :
                "An empty slot could not be verified for this Steam account. Your exported copy is available in the folder above."));
        if (export.HasStoryReferences)
            message += archiveReferencesInstalled ? " Your archive references are installed." :
                " Close Dressmaker and install the archive references before opening the slot. They apply to all slots in this installation. Restore the real pack before playing another slot with the same commission still active.";
        if (review.OtherContent.Any(c => c.Category == "Quest" && !c.IncludeArchiveReference))
            message += " Each custom commission without an archive reference needs its own story pack or cache. One missing definition can prevent the slot from opening.";
        var instructions = Copy(message);
        instructions.AutoSize = true;
        instructions.Margin = new Padding(3, 12, 3, 12);
        body.Controls.Add(instructions);
        var choices = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoScroll = true };
        AddInterruptedChoices(choices, pending, account);
        if (export.HasStoryReferences && !archiveReferencesInstalled)
            choices.Controls.Add(ActionButton("Install archive references", delegate {
                RecoveryFiles.InstallStoryReferences(export);
                archiveReferencesInstalled = true;
                ResultPage();
            }, true));
        if (!trialPlaced && (!export.HasStoryReferences || archiveReferencesInstalled))
            foreach (var slot in free)
            {
                int index = slot.Index;
                choices.Controls.Add(ActionButton("Try in slot " + (index + 1), delegate {
                    string current = confirmAccount(saveRoot);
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

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (!disposing) return;
        if (sewingNotions != null) sewingNotions.Dispose();
        titleFont.Dispose();
        leadFont.Dispose();
        buttonFont.Dispose();
        bodyFont.Dispose();
    }
}

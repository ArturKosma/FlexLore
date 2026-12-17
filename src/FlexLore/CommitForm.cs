namespace FlexLore;

/// <summary>The commit window: a message and the changed files to tick, then stage, commit and push them.</summary>
sealed class CommitForm : BaseForm
{
    const string NotSent = "Saved on this PC, not sent.";

    readonly string root, scopeRel;
    readonly Label banner, emptyText;
    readonly TextBox message;
    readonly FlexList list;
    readonly ImageList icons = ListIcons.Create();
    readonly CheckBox selectAll;
    readonly Button commit;
    RepoState state = new();
    bool busy = true, settingChecks;

    public bool Committed { get; private set; }

    public CommitForm(string root, string path)
    {
        this.root = root;
        scopeRel = Lore.Rel(root, path);
        Text = WindowTitle("Commit", path);
        Icon = AppIcon.ForWindow("commit");
        Size = new Size(760, 600);
        MinimumSize = new Size(520, 420);

        banner = MakeBanner();
        message = new TextBox { Multiline = true, AcceptsReturn = true };
        message.TextChanged += (_, _) => UpdateState();

        list = MakeList(icons, checkBoxes: true);
        list.Columns.Add("File", 300);
        list.Columns.Add("Change", 120);
        list.Columns.Add("Size", 90, HorizontalAlignment.Right);
        FitColumns(list, stretch: 0);
        list.ItemChecked += (_, _) => { if (!settingChecks) UpdateState(); };
        list.DoubleClick += (_, _) => OpenSelected();
        list.Visible = false;

        // Shown in place of the list while it loads, and when there is nothing to commit.
        emptyText = new Label
        {
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleCenter,
            ForeColor = Theme.Muted,
            BackColor = Theme.Card,
            Text = "Loading…",
        };
        var listArea = new Panel { Dock = DockStyle.Fill, Margin = new Padding(0) };
        listArea.Controls.Add(list);
        listArea.Controls.Add(emptyText);

        selectAll = new CheckBox { Text = "All", AutoSize = true, Checked = true, Visible = false, Anchor = AnchorStyles.Left, Margin = new Padding(0, 0, 16, 0) };
        selectAll.CheckedChanged += (_, _) => SetAllChecked(selectAll.Checked);
        var cancel = MakeButton("Cancel", (_, _) => Close());
        CancelButton = cancel;
        commit = MakeButton("Commit", (_, _) => DoCommit(), primary: true);
        commit.Enabled = false;

        var bottom = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 4, Margin = new Padding(0, 14, 0, 0) };
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        bottom.Controls.Add(selectAll, 0, 0);
        bottom.Controls.Add(cancel, 2, 0);
        bottom.Controls.Add(commit, 3, 0);

        var messageCard = MakeInputCard(message);
        messageCard.Margin = new Padding(0, 0, 0, 16);

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Padding = new Padding(20, 16, 20, 16) };
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));      // banner
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));      // "Message"
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 104)); // message, with the gap under it
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));  // files
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));      // buttons
        // Explicit rows: a hidden control (the banner) would otherwise give up its row and shift the rest up.
        layout.Controls.Add(banner, 0, 0);
        layout.Controls.Add(MakeHeading("Message"), 0, 1);
        layout.Controls.Add(messageCard, 0, 2);
        layout.Controls.Add(listArea, 0, 3);
        layout.Controls.Add(bottom, 0, 4);
        Controls.Add(layout);
        EndSetup();
    }

    protected override async void OnShown(EventArgs e)
    {
        base.OnShown(e);
        message.Focus(); // you can start typing while the files are being found
        string error = null;
        if (LoreServer.WillStart(root)) ShowBanner(banner, "Starting the Lore server…");
        state = await Task.Run(() => Lore.Status(root, scopeRel, scan: true, out error));
        if (IsDisposed) return;
        busy = false;

        if (error != null)
            ShowBanner(banner, error, error: true);
        else if (!state.RemoteAvailable)
            ShowBanner(banner, LoreServer.Failure ?? "Can't reach the Lore server.", error: true);
        else if (state.RemoteAhead)
            ShowBanner(banner, "Newer changes on the server. Update first.");
        else
            banner.Visible = false;

        Fill();
    }

    static bool IsUnder(string path, string dir) => path.StartsWith(dir + "/", StringComparison.OrdinalIgnoreCase);

    void Fill()
    {
        var files = state.Changes.Where(c => !c.IsDirectory).ToList();
        // A folder gets its own row only when no file change is listed under it (an empty new or deleted folder).
        var folders = state.Changes.Where(c => c.IsDirectory && !files.Any(f => IsUnder(f.Path, c.Path)));

        settingChecks = true;
        list.BeginUpdate();
        list.Items.Clear();
        foreach (var c in files.Concat(folders).OrderBy(c => c.Path, StringComparer.OrdinalIgnoreCase))
        {
            string shown = c.IsDirectory ? c.Path + "/" : c.Path;
            if (c.FromPath.Length > 0) shown += $"   (was {c.FromPath})";
            var item = new ListViewItem(shown, ListIcons.ForFile(icons, c.Path, c.IsDirectory)) { Tag = c, Checked = !c.Conflict };
            item.SubItems.Add(c.Status);
            item.SubItems.Add(c.IsDirectory || c.Action == "delete" ? "" : Fmt.Size(c.Size));
            if (c.Conflict) item.ForeColor = Theme.Danger;
            list.Items.Add(item);
            list.SetCellImage(item, 1, ListIcons.ForChange(c.Kind));
        }
        list.EndUpdate();
        settingChecks = false;
        UpdateState();
    }

    void SetAllChecked(bool value)
    {
        settingChecks = true;
        foreach (ListViewItem item in list.Items) item.Checked = value;
        settingChecks = false;
        UpdateState();
    }

    /// <summary>Shows the list or the "nothing here" text; Commit works once there is a message and a ticked file.</summary>
    void UpdateState()
    {
        if (busy) return;
        int total = list.Items.Count;
        list.Visible = selectAll.Visible = total > 0;
        emptyText.Visible = total == 0;

        if (total == 0 && state.LocalAhead)
        {
            // An earlier push failed: the commit is on this PC but not on the server yet.
            emptyText.Text = "Last commit not sent.";
            commit.Text = "Send";
            commit.Enabled = true;
            return;
        }
        emptyText.Text = "No changes.";
        commit.Enabled = list.CheckedItems.Count > 0 && message.Text.Trim().Length > 0;
    }

    void PushOnly()
    {
        var steps = new[] { new ProgressForm.Step(new[] { "push" }, NotSent) };
        using var progress = new ProgressForm(WindowTitle("Commit", root), root, steps,
            busyTitle: "Sending…", doneTitle: "Sent", failTitle: "Not sent");
        progress.ShowDialog(this);
        if (progress.Succeeded)
        {
            Committed = true;
            Close();
        }
    }

    void OpenSelected()
    {
        if (list.SelectedItems.Count == 0) return;
        var change = (Change)list.SelectedItems[0].Tag;
        string full = Lore.Full(root, change.Path);
        if (File.Exists(full) || Directory.Exists(full)) OpenWithShell(this, full);
    }

    void DoCommit()
    {
        if (list.Items.Count == 0 && state.LocalAhead)
        {
            PushOnly();
            return;
        }
        var chosen = list.CheckedItems.Cast<ListViewItem>().Select(i => (Change)i.Tag).ToList();
        string text = message.Text.Trim().Replace("\r\n", "\n");
        if (chosen.Count == 0 || text.Length == 0) return;

        var targets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var c in chosen)
        {
            targets.Add(c.Path);
            if (c.FromPath.Length > 0) targets.Add(c.FromPath);
        }
        // Staging a folder stages every dirty file under it, so a new or deleted folder is
        // staged only when every change listed under it was ticked.
        foreach (var folder in state.Changes.Where(c => c.IsDirectory))
        {
            var under = state.Changes.Where(c => !c.IsDirectory && IsUnder(c.Path, folder.Path)).ToList();
            if (under.Count > 0 && under.All(chosen.Contains)) targets.Add(folder.Path);
        }

        // Absolute paths, UTF-8 without a byte-order mark: lore misreads a BOM as part of the first path.
        string targetsFile = Path.Combine(Path.GetTempPath(), $"flexlore-targets-{Guid.NewGuid():N}.txt");
        File.WriteAllLines(targetsFile, targets.Select(t => Lore.Full(root, t)));
        try
        {
            var steps = new[]
            {
                new ProgressForm.Step(new[] { "unstage", "." }),
                new ProgressForm.Step(new[] { "stage", "--targets", targetsFile }),
                new ProgressForm.Step(new[] { "commit", text }),
                new ProgressForm.Step(new[] { "push" }, NotSent),
            };
            using var progress = new ProgressForm(WindowTitle("Commit", root), root, steps,
                busyTitle: "Committing…", doneTitle: "Committed", failTitle: "Commit failed");
            progress.ShowDialog(this);
            if (progress.Succeeded)
            {
                Committed = true;
                Close();
            }
        }
        finally
        {
            try { File.Delete(targetsFile); } catch (IOException) { }
        }
    }
}

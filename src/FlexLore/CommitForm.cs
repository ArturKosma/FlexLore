namespace FlexLore;

/// <summary>The commit dialog: tick changed files, write a message, then stage, commit and push them.</summary>
sealed class CommitForm : BaseForm
{
    readonly string root, scopeRel;
    readonly Label header, banner, count;
    readonly TextBox message;
    readonly ListView list;
    readonly CheckBox selectAll;
    readonly Button commit;
    RepoState state = new();
    bool busy = true, settingChecks;

    public bool Committed { get; private set; }

    public CommitForm(string root, string path)
    {
        this.root = root;
        scopeRel = Lore.Rel(root, path);
        Text = "Commit - " + path;
        Icon = AppIcon.ForWindow("commit");
        Size = new Size(860, 660);
        MinimumSize = new Size(560, 440);

        header = new Label { AutoSize = true, Text = "Commit to: " + root, Margin = new Padding(3, 4, 3, 4) };
        banner = new Label { AutoSize = true, Visible = false, ForeColor = Color.DarkOrange, Margin = new Padding(3, 0, 3, 6) };
        message = new TextBox { Multiline = true, AcceptsReturn = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill };
        message.TextChanged += (_, _) => UpdateCount();

        list = new ListView
        {
            View = View.Details,
            CheckBoxes = true,
            FullRowSelect = true,
            HideSelection = false,
            Dock = DockStyle.Fill,
        };
        list.Columns.Add("Path", 300);
        list.Columns.Add("Status", 90);
        list.Columns.Add("Extension", 80);
        list.Columns.Add("Size", 90, HorizontalAlignment.Right);
        FitColumns(list, stretch: 0);
        list.ItemChecked += (_, _) => { if (!settingChecks) UpdateCount(); };
        list.DoubleClick += (_, _) => OpenSelected();

        selectAll = new CheckBox { Text = "Select / deselect all", AutoSize = true, Checked = true, Anchor = AnchorStyles.Left };
        selectAll.CheckedChanged += (_, _) => SetAllChecked(selectAll.Checked);
        count = new Label { AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(12, 0, 3, 0) };
        commit = MakeButton("Commit", (_, _) => DoCommit());
        commit.Enabled = false;
        var cancel = MakeButton("Cancel", (_, _) => Close());
        CancelButton = cancel;

        var bottom = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 4, Margin = new Padding(0, 6, 0, 0) };
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        bottom.Controls.Add(selectAll, 0, 0);
        bottom.Controls.Add(count, 1, 0);
        bottom.Controls.Add(commit, 2, 0);
        bottom.Controls.Add(cancel, 3, 0);

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Padding = new Padding(10) };
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));       // header
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));       // banner
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));       // "Message:"
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 110));  // message
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));       // "Changes made"
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));   // list
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));       // buttons
        // Explicit rows: a hidden control (the banner) would otherwise give up its row and shift the rest up.
        layout.Controls.Add(header, 0, 0);
        layout.Controls.Add(banner, 0, 1);
        layout.Controls.Add(new Label { Text = "Message:", AutoSize = true, Margin = new Padding(3, 4, 3, 2) }, 0, 2);
        layout.Controls.Add(message, 0, 3);
        layout.Controls.Add(new Label { Text = "Changes made (double-click a file to open it):", AutoSize = true, Margin = new Padding(3, 10, 3, 2) }, 0, 4);
        layout.Controls.Add(list, 0, 5);
        layout.Controls.Add(bottom, 0, 6);
        Controls.Add(layout);
    }

    protected override async void OnShown(EventArgs e)
    {
        base.OnShown(e);
        count.Text = "Looking for changes...";
        string error = null;
        state = await Task.Run(() => Lore.Status(root, scopeRel, scan: true, out error));
        busy = false;

        header.Text = $"Commit to: {Path.GetFileName(root)}, branch {state.BranchName}, revision {state.Revision}";
        if (error != null)
            ShowBanner("Could not read the repository status: " + error);
        else if (!state.RemoteAvailable)
            ShowBanner("The Lore server is not reachable. Start it before committing.");
        else if (state.RemoteAhead)
            ShowBanner($"The server has newer revisions (up to {state.RemoteRevision}). Run Update first, or the push will be rejected.");

        Fill();
        message.Focus();
    }

    void ShowBanner(string text)
    {
        banner.Text = text;
        banner.Visible = true;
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
            if (c.FromPath.Length > 0) shown += $"   (from {c.FromPath})";
            var item = new ListViewItem(shown) { Tag = c, Checked = !c.Conflict, UseItemStyleForSubItems = true };
            item.SubItems.Add(c.Status);
            item.SubItems.Add(c.IsDirectory ? "" : Path.GetExtension(c.Path));
            item.SubItems.Add(c.IsDirectory || c.Action == "delete" ? "" : Fmt.Size(c.Size));
            item.ForeColor = c.Conflict ? Color.IndianRed
                : c.Action == "add" ? Color.MediumPurple
                : c.Action == "delete" ? Color.Peru
                : c.Action == "move" ? Color.SteelBlue
                : list.ForeColor;
            list.Items.Add(item);
        }
        list.EndUpdate();
        settingChecks = false;
        UpdateCount();
    }

    void SetAllChecked(bool value)
    {
        settingChecks = true;
        foreach (ListViewItem item in list.Items) item.Checked = value;
        settingChecks = false;
        UpdateCount();
    }

    void UpdateCount()
    {
        if (busy) return;
        int total = list.Items.Count, chosen = list.CheckedItems.Count;
        if (total == 0 && state.LocalAhead)
        {
            // An earlier push failed: the commit exists locally but not on the server yet.
            count.Text = "No new changes, but local commits are waiting to be pushed.";
            commit.Text = "Push";
            commit.Enabled = true;
            return;
        }
        count.Text = total == 0 ? "No changes to commit." : $"{chosen} of {total} selected";
        commit.Enabled = chosen > 0 && message.Text.Trim().Length > 0;
    }

    void PushOnly()
    {
        var steps = new[] { new ProgressForm.Step("Send local commits to the server (lore push)", new[] { "push" }) };
        using var progress = new ProgressForm("Push - " + root, root, steps, () => ProgressForm.Summary(root, "Push finished"));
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
                new ProgressForm.Step("Clear anything staged earlier (lore unstage)", new[] { "unstage", "." }),
                new ProgressForm.Step($"Stage {chosen.Count} change(s) (lore stage)", new[] { "stage", "--targets", targetsFile }),
                new ProgressForm.Step("Commit (lore commit)", new[] { "commit", text }),
                new ProgressForm.Step("Send it to the server (lore push)", new[] { "push" }),
            };
            using var progress = new ProgressForm("Commit - " + root, root, steps, () => ProgressForm.Summary(root, "Commit finished"));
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

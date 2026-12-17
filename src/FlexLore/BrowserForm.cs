namespace FlexLore;

/// <summary>
/// Repo-browser: folders on the left, the selected folder's files on the right, and below them the
/// history of the selected file, from which any version can be put back on disk.
/// </summary>
sealed class BrowserForm : BaseForm
{
    readonly string root, startPath;
    readonly Label projectName, projectVersion, banner, historyTitle;
    readonly TreeView tree;
    readonly FlexList files, revisions;
    readonly SplitContainer mainSplit, rightSplit;
    readonly FlowLayoutPanel historyButtons;
    readonly Button viewRevision, saveRevision, useRevision, restoreLatest;
    readonly ImageList icons = ListIcons.Create();
    readonly System.Windows.Forms.Timer selectionDelay = new() { Interval = 150 };

    Dictionary<string, Change> changes = new(StringComparer.OrdinalIgnoreCase);
    string currentDir;              // full path of the folder whose files are listed
    string historyRel = ".";        // relative path whose history is listed
    bool historyIsFile;
    string historyLocalHash = "";   // hash of the file on disk, "" when it is missing
    List<FileRevision> history = new();
    int historyRequest;

    public BrowserForm(string root, string startPath)
    {
        this.root = root;
        this.startPath = startPath;
        Text = WindowTitle("Repo-browser", root);
        Icon = AppIcon.ForWindow("browse");
        Size = new Size(1180, 780);
        MinimumSize = new Size(760, 480);
        KeyPreview = true;

        // Top: the project's name and the things you do to the whole project.
        projectName = new Label { AutoSize = true, Font = Theme.Title, Anchor = AnchorStyles.Left, Margin = new Padding(0, 0, 10, 0), Text = NameOf(root) };
        projectVersion = MakeHint();
        banner = MakeBanner();
        banner.Margin = new Padding(0, 12, 0, 0);
        var top = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 5, Padding = new Padding(16, 14, 16, 14) };
        top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        top.Controls.Add(projectName, 0, 0);
        top.Controls.Add(projectVersion, 1, 0);
        top.Controls.Add(MakeButton("Refresh", async (_, _) => await RefreshState()), 2, 0);
        top.Controls.Add(MakeButton("Update", (_, _) => DoUpdate()), 3, 0);
        top.Controls.Add(MakeButton("Commit", (_, _) => DoCommit(), primary: true), 4, 0);
        top.Controls.Add(banner, 0, 1);
        top.SetColumnSpan(banner, 5);

        // Left: folders, on a card.
        tree = new TreeView
        {
            Dock = DockStyle.Fill,
            HideSelection = false,
            ImageList = icons,
            ShowLines = false,
            FullRowSelect = true,
            BorderStyle = BorderStyle.None,
        };
        tree.BeforeExpand += (_, e) => FillChildren(e.Node);
        tree.AfterSelect += (_, e) => ShowFolder((string)e.Node.Tag, showHistory: true);
        var treeCard = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Card, Padding = new Padding(4, 6, 4, 6) };
        treeCard.Controls.Add(tree);

        // Right, top: the files of the selected folder.
        files = MakeList(icons);
        files.Columns.Add("Name", 260);
        files.Columns.Add("Status", 130);
        files.Columns.Add("Size", 90, HorizontalAlignment.Right);
        files.Columns.Add("Date modified", 150);
        FitColumns(files, stretch: 0);
        files.SelectedIndexChanged += (_, _) => { selectionDelay.Stop(); selectionDelay.Start(); };
        files.DoubleClick += (_, _) => OpenWorkingFile();
        files.ContextMenuStrip = MakeMenu(("Open", OpenWorkingFile), ("Restore latest", RestoreLatest));
        selectionDelay.Tick += (_, _) =>
        {
            // Selection changes arrive as deselect + select; wait for them to settle before asking lore.
            selectionDelay.Stop();
            if (files.SelectedItems.Count > 0) ShowHistory((string)files.SelectedItems[0].Tag, isFile: true);
            else if (currentDir != null) ShowHistory(Lore.Rel(root, currentDir), isFile: false);
        };

        // Right, bottom: the history of the selected file (or folder).
        historyTitle = MakeHeading("");
        historyTitle.Margin = new Padding(0, 0, 0, 8);
        revisions = MakeList(icons);
        revisions.Columns.Add("Version", 70, HorizontalAlignment.Right);
        revisions.Columns.Add("On PC", 60, HorizontalAlignment.Center);
        revisions.Columns.Add("Date", 140);
        revisions.Columns.Add("Change", 110);
        revisions.Columns.Add("Size", 90, HorizontalAlignment.Right);
        revisions.Columns.Add("Message", 200);
        FitColumns(revisions, stretch: 5);
        revisions.SelectedIndexChanged += (_, _) => UpdateButtons();
        revisions.DoubleClick += (_, _) => ViewRevision();
        revisions.ContextMenuStrip = MakeMenu(("View", ViewRevision), ("Save as…", SaveRevision), ("Use this version", UseRevision));

        viewRevision = MakeButton("View", (_, _) => ViewRevision());
        viewRevision.Margin = new Padding(0);
        saveRevision = MakeButton("Save as…", (_, _) => SaveRevision());
        useRevision = MakeButton("Use this version", (_, _) => UseRevision());
        restoreLatest = MakeButton("Restore latest", (_, _) => RestoreLatest());
        historyButtons = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = true, Margin = new Padding(0, 12, 0, 0) };
        historyButtons.Controls.AddRange(new Control[] { viewRevision, saveRevision, useRevision, restoreLatest });

        var historyPanel = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Padding = new Padding(0, 10, 0, 0) };
        historyPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        historyPanel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        historyPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        historyPanel.Controls.Add(historyTitle, 0, 0);
        historyPanel.Controls.Add(revisions, 0, 1);
        historyPanel.Controls.Add(historyButtons, 0, 2);

        // The gaps between the cards are the splitters: drag them to resize.
        rightSplit = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Horizontal };
        rightSplit.Panel1.Controls.Add(files);
        rightSplit.Panel2.Controls.Add(historyPanel);
        mainSplit = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Vertical };
        mainSplit.Panel1.Controls.Add(treeCard);
        mainSplit.Panel2.Controls.Add(rightSplit);
        var body = new Panel { Dock = DockStyle.Fill, Padding = new Padding(16, 0, 16, 16) };
        body.Controls.Add(mainSplit);

        Controls.Add(body);
        Controls.Add(top);
        UpdateButtons();
        EndSetup();
    }

    static ContextMenuStrip MakeMenu(params (string Text, Action Run)[] items)
    {
        var menu = new ContextMenuStrip();
        foreach (var (text, run) in items) menu.Items.Add(text, null, (_, _) => run());
        return menu;
    }

    protected override async void OnShown(EventArgs e)
    {
        base.OnShown(e);
        mainSplit.SplitterWidth = LogicalToDeviceUnits(12);
        rightSplit.SplitterWidth = LogicalToDeviceUnits(8);
        mainSplit.SplitterDistance = LogicalToDeviceUnits(280);
        rightSplit.SplitterDistance = rightSplit.Height * 45 / 100;

        var rootNode = MakeFolderNode(root, NameOf(root));
        tree.Nodes.Add(rootNode);
        rootNode.Expand();

        // Open at the folder (or file) that was right-clicked.
        bool startIsFolder = Directory.Exists(startPath);
        tree.SelectedNode = NodeFor(startIsFolder ? startPath : Path.GetDirectoryName(startPath));
        if (!startIsFolder) SelectFile(Lore.Rel(root, startPath));

        await RefreshState();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode == Keys.F5)
        {
            e.Handled = true;
            _ = RefreshState();
        }
    }

    // ---- Folders ----

    TreeNode MakeFolderNode(string dir, string text)
    {
        string folderIcon = ListIcons.ForFile(icons, "", folder: true);
        var node = new TreeNode(text) { Tag = dir, ImageKey = folderIcon, SelectedImageKey = folderIcon };
        if (SubFolders(dir).Any()) node.Nodes.Add(new TreeNode("...")); // placeholder until expanded
        return node;
    }

    static IEnumerable<string> SubFolders(string dir)
    {
        try
        {
            return Directory.EnumerateDirectories(dir)
                .Where(d => !string.Equals(Path.GetFileName(d), ".lore", StringComparison.OrdinalIgnoreCase))
                .OrderBy(d => d, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Array.Empty<string>();
        }
    }

    void FillChildren(TreeNode node)
    {
        if (node.Nodes.Count != 1 || node.Nodes[0].Tag != null) return; // already filled
        node.Nodes.Clear();
        foreach (string sub in SubFolders((string)node.Tag)) node.Nodes.Add(MakeFolderNode(sub, Path.GetFileName(sub)));
    }

    TreeNode NodeFor(string dir)
    {
        var node = tree.Nodes[0];
        string rel = Lore.Rel(root, dir);
        if (rel == "." || rel.StartsWith("..")) return node;
        foreach (string part in rel.Split('/'))
        {
            node.Expand();
            var next = node.Nodes.Cast<TreeNode>().FirstOrDefault(n =>
                n.Tag is string path && string.Equals(Path.GetFileName(path), part, StringComparison.OrdinalIgnoreCase));
            if (next == null) break;
            node = next;
        }
        return node;
    }

    // ---- Files ----

    void ShowFolder(string dir, bool showHistory)
    {
        currentDir = dir;
        string relDir = Lore.Rel(root, dir);
        var onDisk = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        files.BeginUpdate();
        files.Items.Clear();
        try
        {
            foreach (string path in Directory.EnumerateFiles(dir).OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
            {
                var file = new FileInfo(path);
                string rel = Lore.Rel(root, path);
                onDisk.Add(rel);
                changes.TryGetValue(rel, out var change);
                var item = new ListViewItem(file.Name, ListIcons.ForFile(icons, file.Name, folder: false)) { Tag = rel };
                item.SubItems.Add(change?.Status ?? "");
                item.SubItems.Add(Fmt.Size(file.Length));
                item.SubItems.Add(Fmt.Date(file.LastWriteTime));
                AddFile(item, change);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ShowBanner(banner, ex.Message, error: true);
        }

        // Files Lore tracks but that are missing on disk stay listed, so their history can bring them back.
        foreach (var change in changes.Values.Where(c => c.Action == "delete" && Lore.ParentRel(c.Path) == relDir && !onDisk.Contains(c.Path)))
        {
            var item = new ListViewItem(Path.GetFileName(change.Path), ListIcons.ForFile(icons, change.Path, folder: false)) { Tag = change.Path };
            item.SubItems.Add(change.Status);
            item.SubItems.Add("");
            item.SubItems.Add("");
            AddFile(item, change);
        }
        files.EndUpdate();

        if (showHistory) ShowHistory(relDir, isFile: false);
    }

    /// <summary>Adds a file row; a changed file gets its change symbol in the Status column, a conflict also red text.</summary>
    void AddFile(ListViewItem item, Change change)
    {
        if (change?.Conflict == true) item.ForeColor = Theme.Danger;
        files.Items.Add(item);
        if (change != null) files.SetCellImage(item, 1, ListIcons.ForChange(change.Kind));
    }

    void SelectFile(string rel)
    {
        foreach (ListViewItem item in files.Items)
        {
            if (!string.Equals((string)item.Tag, rel, StringComparison.OrdinalIgnoreCase)) continue;
            item.Selected = true;
            item.Focused = true;
            item.EnsureVisible();
            files.Focus();
            return;
        }
    }

    /// <summary>Re-reads lore's status, then redraws the folder and history, keeping the selection.</summary>
    async Task RefreshState()
    {
        string error = null;
        RepoInfo repo = null;
        if (LoreServer.WillStart(root)) ShowBanner(banner, "Starting the Lore server…");
        var state = await Task.Run(() =>
        {
            repo = Lore.Info(root);
            return Lore.Status(root, ".", scan: true, out error);
        });
        if (IsDisposed) return;

        changes = state.Changes.Where(c => !c.IsDirectory)
            .GroupBy(c => c.Path, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        projectName.Text = repo.Name;
        tree.Nodes[0].Text = repo.Name;
        // "version 3 · 2 changed" next to the name; the changed files themselves are blue in the list.
        projectVersion.Text = (state.Revision > 0 ? $"version {state.Revision}" : "")
            + (changes.Count > 0 ? $"  ·  {changes.Count} changed" : "");
        if (error != null)
            ShowBanner(banner, error, error: true);
        else if (!state.RemoteAvailable)
            ShowBanner(banner, LoreServer.Failure ?? "Can't reach the Lore server.", error: true);
        else if (state.RemoteAhead)
            ShowBanner(banner, "Newer changes on the server.");
        else
            banner.Visible = false;

        string selected = files.SelectedItems.Count > 0 ? (string)files.SelectedItems[0].Tag : null;
        if (currentDir != null)
        {
            ShowFolder(currentDir, showHistory: selected == null);
            if (selected != null) SelectFile(selected);
        }
    }

    // ---- History ----

    async void ShowHistory(string rel, bool isFile)
    {
        int request = ++historyRequest;
        historyRel = rel;
        historyIsFile = isFile;
        history = new List<FileRevision>();
        historyLocalHash = "";
        historyTitle.Text = isFile ? Path.GetFileName(rel) : rel == "." ? projectName.Text : Path.GetFileName(rel);
        revisions.Items.Clear();
        UpdateButtons();

        string error = null, localHash = "";
        var list = await Task.Run(() =>
        {
            if (!isFile && rel == ".") return Lore.RepositoryHistory(root, out error);
            var h = Lore.FileHistory(root, rel, out error);
            if (isFile && File.Exists(Lore.Full(root, rel))) localHash = Lore.LocalHash(root, rel);
            return h;
        });
        if (request != historyRequest || IsDisposed) return; // the selection moved on meanwhile

        history = list;
        historyLocalHash = localHash;
        revisions.BeginUpdate();
        foreach (var rev in list)
        {
            bool onDisk = IsOnDisk(rev);
            var item = new ListViewItem(rev.Number.ToString()) { Tag = rev };
            item.SubItems.Add(onDisk ? "✓" : "");
            item.SubItems.Add(Fmt.Date(rev.Date));
            item.SubItems.Add(ActionText(rev.Action));
            item.SubItems.Add(!isFile || rev.Action == "delete" ? "" : Fmt.Size(rev.Size));
            item.SubItems.Add(rev.Message.Replace('\n', ' '));
            if (onDisk) item.Font = new Font(revisions.Font, FontStyle.Bold);
            revisions.Items.Add(item);
            if (rev.Kind.Length > 0) revisions.SetCellImage(item, 3, ListIcons.ForChange(rev.Kind));
        }
        revisions.EndUpdate();
        if (error != null) ShowBanner(banner, error, error: true);
        UpdateButtons();
    }

    bool IsOnDisk(FileRevision rev) =>
        historyIsFile && historyLocalHash.Length > 0 && rev.Action != "delete" && rev.ContentHash == historyLocalHash;

    static string ActionText(string action) => action switch
    {
        "add" => "Added",
        "delete" => "Deleted",
        "move" => "Moved",
        "copy" => "Copied",
        "" => "",
        _ => "Changed",
    };

    FileRevision SelectedRevision => revisions.SelectedItems.Count > 0 ? (FileRevision)revisions.SelectedItems[0].Tag : null;

    void UpdateButtons()
    {
        // The buttons are about one file's versions, so a folder's history has none.
        historyButtons.Visible = historyIsFile;
        var rev = SelectedRevision;
        bool canFetch = historyIsFile && rev != null && rev.Action != "delete";
        viewRevision.Enabled = canFetch;
        saveRevision.Enabled = canFetch;
        useRevision.Enabled = canFetch;

        var latest = history.Count > 0 ? history[0] : null;
        restoreLatest.Enabled = historyIsFile && latest != null && latest.Action != "delete" && !IsOnDisk(latest);
    }

    async void UseRevision()
    {
        var rev = SelectedRevision;
        if (rev == null || !historyIsFile || rev.Action == "delete") return;
        string rel = historyRel, full = Lore.Full(root, rel), name = Path.GetFileName(rel);

        bool ownChanges = historyLocalHash.Length > 0 && !history.Any(IsOnDisk);
        if (ownChanges && !Program.Confirm(this, $"Replace your changes to {name} with version {rev.Number}?"))
            return;

        UseWaitCursor = true;
        string scratch = Path.Combine(Path.GetTempPath(), "FlexLore", Guid.NewGuid().ToString("N"));
        string temp = Path.Combine(scratch, Path.GetFileName(full));
        try
        {
            Directory.CreateDirectory(scratch);
            var result = await Task.Run(() => Lore.WriteRevision(root, rel, rev.Signature, temp));
            if (!result.Ok)
            {
                Program.Error(this, $"Couldn't get version {rev.Number}.\n\n{result.Error}");
                return;
            }
            // Written aside first, so a failed fetch never leaves a half-written file in the repository.
            await Task.Run(() =>
            {
                Directory.CreateDirectory(Path.GetDirectoryName(full));
                File.Copy(temp, full, overwrite: true);
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Program.Error(this, $"Couldn't replace {name}.\n\n{ex.Message}");
            return;
        }
        finally
        {
            UseWaitCursor = false;
            try { Directory.Delete(scratch, recursive: true); } catch (IOException) { }
        }
        await RefreshState();
    }

    async void ViewRevision()
    {
        var rev = SelectedRevision;
        if (rev == null || !historyIsFile || rev.Action == "delete") return;
        string rel = historyRel;
        // A read-only copy per repository, path and version; a version's content never changes, so it is reused.
        string dir = Path.Combine(Path.GetTempPath(), "FlexLore", "revisions", Lore.RepoKey(root + "|" + rel), "r" + rev.Number);
        string name = Path.GetFileNameWithoutExtension(rel) + $" (version {rev.Number})" + Path.GetExtension(rel);
        string dest = Path.Combine(dir, name);
        if (!File.Exists(dest))
        {
            Directory.CreateDirectory(dir);
            UseWaitCursor = true;
            var result = await Task.Run(() => Lore.WriteRevision(root, rel, rev.Signature, dest));
            UseWaitCursor = false;
            if (!result.Ok)
            {
                Program.Error(this, $"Couldn't get version {rev.Number}.\n\n{result.Error}");
                return;
            }
            File.SetAttributes(dest, FileAttributes.ReadOnly);
        }
        OpenWithShell(this, dest);
    }

    async void SaveRevision()
    {
        var rev = SelectedRevision;
        if (rev == null || !historyIsFile || rev.Action == "delete") return;
        string rel = historyRel, full = Lore.Full(root, rel);
        using var dialog = new SaveFileDialog
        {
            Title = $"Save version {rev.Number}",
            FileName = Path.GetFileNameWithoutExtension(full) + $" (version {rev.Number})" + Path.GetExtension(full),
            InitialDirectory = Path.GetDirectoryName(full),
            Filter = "All files (*.*)|*.*",
            OverwritePrompt = true,
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        UseWaitCursor = true;
        var result = await Task.Run(() => Lore.WriteRevision(root, rel, rev.Signature, dialog.FileName));
        UseWaitCursor = false;
        if (!result.Ok) Program.Error(this, $"Couldn't save version {rev.Number}.\n\n{result.Error}");
    }

    async void RestoreLatest()
    {
        if (!historyIsFile || history.Count == 0 || history[0].Action == "delete") return;
        string rel = historyRel, name = Path.GetFileName(rel);
        // A missing file has nothing to lose, so it comes back without asking.
        if (File.Exists(Lore.Full(root, rel)) &&
            !Program.Confirm(this, $"Undo your changes to {name}?"))
            return;
        var result = await Task.Run(() => Lore.Reset(root, rel));
        if (!result.Ok) Program.Error(this, $"Couldn't restore {name}.\n\n{result.Error}");
        await RefreshState();
    }

    void OpenWorkingFile()
    {
        if (files.SelectedItems.Count == 0) return;
        string full = Lore.Full(root, (string)files.SelectedItems[0].Tag);
        if (File.Exists(full)) OpenWithShell(this, full);
    }

    // ---- Project actions ----

    async void DoUpdate()
    {
        using (var progress = ProgressForm.ForUpdate(root)) progress.ShowDialog(this);
        await RefreshState();
    }

    async void DoCommit()
    {
        using (var form = new CommitForm(root, currentDir ?? root)) form.ShowDialog(this);
        await RefreshState();
    }
}

using System.Runtime.InteropServices;

namespace FlexLore;

/// <summary>
/// Repo-browser: folders on the left, the selected folder's files on the right, and below them the
/// revisions of the selected file, from which any revision can be fetched onto disk.
/// </summary>
sealed class BrowserForm : BaseForm
{
    readonly string root, startPath;
    readonly Label info, revTitle, revState;
    readonly TreeView tree;
    readonly ListView files, revisions;
    readonly SplitContainer mainSplit, rightSplit;
    readonly Button getRevision, openRevision, saveRevision, revertLatest, openFile;
    readonly Label statusText;
    readonly ImageList icons = new() { ColorDepth = ColorDepth.Depth32Bit, ImageSize = SystemInformation.SmallIconSize };
    readonly System.Windows.Forms.Timer selectionDelay = new() { Interval = 150 };

    Dictionary<string, Change> changes = new(StringComparer.OrdinalIgnoreCase);
    string currentDir;              // full path of the folder whose files are listed
    string historyRel = ".";        // relative path whose revisions are listed
    bool historyIsFile;
    string historyLocalHash = "";   // hash of the file on disk, "" when it is missing
    List<FileRevision> history = new();
    int historyRequest;

    public BrowserForm(string root, string startPath)
    {
        this.root = root;
        this.startPath = startPath;
        Text = "Repo-browser - " + root;
        Icon = AppIcon.ForWindow("browse");
        Size = new Size(1180, 780);
        MinimumSize = new Size(760, 480);
        KeyPreview = true;

        // Top: repository summary and actions.
        info = new Label { AutoSize = true, Anchor = AnchorStyles.Left, Text = root };
        var top = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 4, Padding = new Padding(8, 6, 8, 4) };
        top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        top.Controls.Add(info, 0, 0);
        top.Controls.Add(MakeButton("Refresh", async (_, _) => await RefreshState()), 1, 0);
        top.Controls.Add(MakeButton("Update", (_, _) => DoUpdate()), 2, 0);
        top.Controls.Add(MakeButton("Commit...", (_, _) => DoCommit()), 3, 0);

        // Left: folders.
        tree = new TreeView { Dock = DockStyle.Fill, HideSelection = false, ImageList = icons, ShowLines = false };
        tree.BeforeExpand += (_, e) => FillChildren(e.Node);
        tree.AfterSelect += (_, e) => ShowFolder((string)e.Node.Tag, showHistory: true);

        // Right top: files of the selected folder.
        files = new ListView { View = View.Details, FullRowSelect = true, HideSelection = false, MultiSelect = false, Dock = DockStyle.Fill, SmallImageList = icons };
        files.Columns.Add("Name", 260);
        files.Columns.Add("Status", 170);
        files.Columns.Add("Size", 90, HorizontalAlignment.Right);
        files.Columns.Add("Modified", 130);
        FitColumns(files, stretch: 0);
        files.SelectedIndexChanged += (_, _) => { selectionDelay.Stop(); selectionDelay.Start(); };
        files.DoubleClick += (_, _) => OpenWorkingFile();
        files.ContextMenuStrip = MakeMenu(("Open", OpenWorkingFile), ("Revert to Latest...", RevertToLatest));
        selectionDelay.Tick += (_, _) =>
        {
            // Selection changes arrive as deselect + select; wait for them to settle before asking lore.
            selectionDelay.Stop();
            if (files.SelectedItems.Count > 0) ShowHistory((string)files.SelectedItems[0].Tag, isFile: true);
            else if (currentDir != null) ShowHistory(Lore.Rel(root, currentDir), isFile: false);
        };

        // Right bottom: revisions of the selected file (or folder).
        revTitle = new Label { AutoSize = true, Font = new Font(Font, FontStyle.Bold), Margin = new Padding(3, 6, 3, 2) };
        revState = new Label { AutoSize = true, Margin = new Padding(3, 0, 3, 4) };
        revisions = new ListView { View = View.Details, FullRowSelect = true, HideSelection = false, MultiSelect = false, Dock = DockStyle.Fill };
        revisions.Columns.Add("Revision", 70, HorizontalAlignment.Right);
        revisions.Columns.Add("On disk", 70);
        revisions.Columns.Add("Date", 130);
        revisions.Columns.Add("Action", 80);
        revisions.Columns.Add("Size", 90, HorizontalAlignment.Right);
        revisions.Columns.Add("Message", 200);
        FitColumns(revisions, stretch: 5);
        revisions.SelectedIndexChanged += (_, _) => UpdateButtons();
        revisions.DoubleClick += (_, _) => OpenRevision();
        revisions.ContextMenuStrip = MakeMenu(("Get Revision", GetRevision), ("Open Revision", OpenRevision), ("Save Revision As...", SaveRevision));

        getRevision = MakeButton("Get Revision", (_, _) => GetRevision());
        openRevision = MakeButton("Open Revision", (_, _) => OpenRevision());
        saveRevision = MakeButton("Save Revision As...", (_, _) => SaveRevision());
        revertLatest = MakeButton("Revert to Latest...", (_, _) => RevertToLatest());
        openFile = MakeButton("Open File", (_, _) => OpenWorkingFile());
        var buttons = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = true, Margin = new Padding(0, 4, 0, 0) };
        buttons.Controls.AddRange(new Control[] { getRevision, openRevision, saveRevision, revertLatest, openFile });

        var revPanel = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1 };
        revPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        revPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        revPanel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        revPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        revPanel.Controls.Add(revTitle);
        revPanel.Controls.Add(revState);
        revPanel.Controls.Add(revisions);
        revPanel.Controls.Add(buttons);

        rightSplit = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Horizontal };
        rightSplit.Panel1.Controls.Add(files);
        rightSplit.Panel2.Controls.Add(revPanel);
        mainSplit = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Vertical };
        mainSplit.Panel1.Controls.Add(tree);
        mainSplit.Panel2.Controls.Add(rightSplit);

        statusText = new Label { Dock = DockStyle.Bottom, Height = 26, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true, Padding = new Padding(8, 0, 8, 0) };

        Controls.Add(mainSplit);
        Controls.Add(top);
        Controls.Add(statusText);
        UpdateButtons();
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
        mainSplit.SplitterDistance = LogicalToDeviceUnits(280);
        rightSplit.SplitterDistance = rightSplit.Height * 45 / 100;

        var rootNode = MakeFolderNode(root, Path.GetFileName(root.TrimEnd('\\')));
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
        var node = new TreeNode(text) { Tag = dir, ImageKey = IconKey("", folder: true), SelectedImageKey = IconKey("", folder: true) };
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
                var item = new ListViewItem(file.Name, IconKey(file.Name, folder: false)) { Tag = rel };
                item.SubItems.Add(StatusText(change));
                item.SubItems.Add(Fmt.Size(file.Length));
                item.SubItems.Add(file.LastWriteTime.ToString("yyyy-MM-dd HH:mm"));
                Colour(item, change);
                files.Items.Add(item);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            statusText.Text = ex.Message;
        }

        // Files Lore tracks but that are missing on disk stay listed, so their revisions can be fetched back.
        foreach (var change in changes.Values.Where(c => c.Action == "delete" && Lore.ParentRel(c.Path) == relDir && !onDisk.Contains(c.Path)))
        {
            var item = new ListViewItem(Path.GetFileName(change.Path), IconKey(change.Path, folder: false)) { Tag = change.Path };
            item.SubItems.Add(StatusText(change));
            item.SubItems.Add("");
            item.SubItems.Add("");
            Colour(item, change);
            files.Items.Add(item);
        }
        files.EndUpdate();

        if (showHistory) ShowHistory(relDir, isFile: false);
    }

    static string StatusText(Change change) => change == null ? "" : change.Conflict ? "Conflict" : change.Action switch
    {
        "add" => "Not committed yet",
        "delete" => "Missing (deleted on disk)",
        "move" => "Moved",
        _ => "Modified",
    };

    void Colour(ListViewItem item, Change change)
    {
        if (change == null) return;
        item.ForeColor = change.Conflict ? Color.IndianRed
            : change.Action == "add" ? Color.MediumPurple
            : change.Action == "delete" ? Color.Peru
            : Color.SteelBlue;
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
        statusText.Text = "Scanning for changes...";
        string error = null;
        RepoInfo repo = null;
        var state = await Task.Run(() =>
        {
            repo = Lore.Info(root);
            return Lore.Status(root, ".", scan: true, out error);
        });
        if (IsDisposed) return;

        changes = state.Changes.Where(c => !c.IsDirectory)
            .GroupBy(c => c.Path, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        string server = !state.RemoteAvailable ? "    The server is not reachable."
            : state.RemoteAhead ? $"    The server has revision {state.RemoteRevision}: Update to get it."
            : "";
        info.Text = $"{repo.Name}    {repo.RemoteUrl}    branch {state.BranchName}, revision {state.Revision}{server}";
        tree.Nodes[0].Text = repo.Name;
        statusText.Text = error != null ? "Could not read the status: " + error
            : changes.Count == 0 ? "No local changes."
            : $"{changes.Count} local change(s). Commit... sends them to Lore.";

        string selected = files.SelectedItems.Count > 0 ? (string)files.SelectedItems[0].Tag : null;
        if (currentDir != null)
        {
            ShowFolder(currentDir, showHistory: selected == null);
            if (selected != null) SelectFile(selected);
        }
    }

    // ---- Revisions ----

    async void ShowHistory(string rel, bool isFile)
    {
        int request = ++historyRequest;
        historyRel = rel;
        historyIsFile = isFile;
        history = new List<FileRevision>();
        historyLocalHash = "";
        revTitle.Text = isFile ? "Revisions of " + rel : rel == "." ? "Revisions of the repository" : "Revisions of folder " + rel;
        revState.Text = "Loading...";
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
            item.SubItems.Add(onDisk ? "yes" : "");
            item.SubItems.Add(Fmt.Date(rev.Date));
            item.SubItems.Add(ActionText(rev.Action));
            item.SubItems.Add(!isFile || rev.Action == "delete" ? "" : Fmt.Size(rev.Size));
            item.SubItems.Add(rev.Message.Replace('\n', ' '));
            if (onDisk) item.Font = new Font(revisions.Font, FontStyle.Bold);
            revisions.Items.Add(item);
        }
        revisions.EndUpdate();
        revState.Text = Describe(error);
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
        _ => "Modified",
    };

    string Describe(string error)
    {
        if (error != null) return "Could not read the history: " + error;
        if (history.Count == 0) return historyIsFile ? "Not in Lore yet. Commit it to start its history." : "No revisions yet.";
        if (!historyIsFile) return $"{history.Count} revision(s). Select a file to see its own revisions.";

        var latest = history[0];
        bool exists = historyLocalHash.Length > 0;
        if (latest.Action == "delete" && !exists)
            return $"Deleted in revision {latest.Number}. Get Revision on an older revision brings it back.";
        if (!exists)
            return "Missing on disk. Revert to Latest restores it, or Get Revision restores an older revision.";
        var match = history.FirstOrDefault(IsOnDisk);
        if (match == null)
            return "On disk: your own changes, not in any revision yet. Commit them, or replace them with Get Revision / Revert to Latest.";
        if (match == latest)
            return $"On disk: revision {match.Number}, the latest.";
        return $"On disk: revision {match.Number}, older than the latest ({latest.Number}). Commit it to make it the latest again, or Revert to Latest.";
    }

    FileRevision SelectedRevision => revisions.SelectedItems.Count > 0 ? (FileRevision)revisions.SelectedItems[0].Tag : null;

    void UpdateButtons()
    {
        var rev = SelectedRevision;
        bool canFetch = historyIsFile && rev != null && rev.Action != "delete";
        getRevision.Enabled = canFetch;
        openRevision.Enabled = canFetch;
        saveRevision.Enabled = canFetch;

        bool exists = historyIsFile && File.Exists(Lore.Full(root, historyRel));
        var latest = history.Count > 0 ? history[0] : null;
        revertLatest.Enabled = historyIsFile && latest != null && latest.Action != "delete" && !IsOnDisk(latest);
        openFile.Enabled = exists;
    }

    async void GetRevision()
    {
        var rev = SelectedRevision;
        if (rev == null || !historyIsFile || rev.Action == "delete") return;
        string rel = historyRel, full = Lore.Full(root, rel);

        bool ownChanges = historyLocalHash.Length > 0 && !history.Any(IsOnDisk);
        if (ownChanges && !Program.Confirm(this, $"{rel} has changes that are not in Lore.\n\nReplace them with revision {rev.Number}? Your changes will be lost."))
            return;

        statusText.Text = $"Getting revision {rev.Number} of {rel}...";
        UseWaitCursor = true;
        string scratch = Path.Combine(Path.GetTempPath(), "FlexLore", Guid.NewGuid().ToString("N"));
        string temp = Path.Combine(scratch, Path.GetFileName(full));
        try
        {
            Directory.CreateDirectory(scratch);
            var result = await Task.Run(() => Lore.WriteRevision(root, rel, rev.Signature, temp));
            if (!result.Ok)
            {
                Program.Error(this, $"lore could not write revision {rev.Number}:\n{result.Error}");
                return;
            }
            // Written aside first, so a failed fetch never leaves a half-written file in the repository.
            await Task.Run(() =>
            {
                Directory.CreateDirectory(Path.GetDirectoryName(full));
                File.Copy(temp, full, overwrite: true);
            });
            statusText.Text = $"{rel} is now revision {rev.Number}.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Program.Error(this, $"Could not replace {full}. Is it open in another program?\n\n{ex.Message}");
            return;
        }
        finally
        {
            UseWaitCursor = false;
            try { Directory.Delete(scratch, recursive: true); } catch (IOException) { }
        }
        await RefreshState();
    }

    async void OpenRevision()
    {
        var rev = SelectedRevision;
        if (rev == null || !historyIsFile || rev.Action == "delete") return;
        string rel = historyRel;
        // A read-only copy per repository, path and revision; a revision's content never changes, so it is reused.
        string dir = Path.Combine(Path.GetTempPath(), "FlexLore", "revisions", Lore.RepoKey(root + "|" + rel), "r" + rev.Number);
        string name = Path.GetFileNameWithoutExtension(rel) + $" (r{rev.Number})" + Path.GetExtension(rel);
        string dest = Path.Combine(dir, name);
        if (!File.Exists(dest))
        {
            Directory.CreateDirectory(dir);
            UseWaitCursor = true;
            var result = await Task.Run(() => Lore.WriteRevision(root, rel, rev.Signature, dest));
            UseWaitCursor = false;
            if (!result.Ok)
            {
                Program.Error(this, $"lore could not write revision {rev.Number}:\n{result.Error}");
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
            FileName = Path.GetFileNameWithoutExtension(full) + $".r{rev.Number}" + Path.GetExtension(full),
            InitialDirectory = Path.GetDirectoryName(full),
            Filter = "All files (*.*)|*.*",
            OverwritePrompt = true,
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        UseWaitCursor = true;
        var result = await Task.Run(() => Lore.WriteRevision(root, rel, rev.Signature, dialog.FileName));
        UseWaitCursor = false;
        if (!result.Ok) Program.Error(this, $"lore could not write revision {rev.Number}:\n{result.Error}");
        else statusText.Text = $"Saved revision {rev.Number} as {dialog.FileName}.";
    }

    async void RevertToLatest()
    {
        if (!historyIsFile || history.Count == 0) return;
        string rel = historyRel;
        if (!Program.Confirm(this, $"Discard the version of {rel} on disk and restore revision {history[0].Number} from Lore?"))
            return;
        var result = await Task.Run(() => Lore.Reset(root, rel));
        if (!result.Ok) Program.Error(this, "lore could not restore the file:\n" + result.Error);
        await RefreshState();
    }

    void OpenWorkingFile()
    {
        if (files.SelectedItems.Count == 0) return;
        string full = Lore.Full(root, (string)files.SelectedItems[0].Tag);
        if (File.Exists(full)) OpenWithShell(this, full);
    }

    // ---- Repository actions ----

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

    // ---- Shell icons ----

    string IconKey(string name, bool folder)
    {
        string key = folder ? "<folder>" : Path.GetExtension(name).ToLowerInvariant();
        if (icons.Images.ContainsKey(key)) return key;

        // By file type only (no disk access), so it also works for files missing on disk.
        var sfi = new SHFILEINFO();
        SHGetFileInfo(folder ? "folder" : "file" + key, folder ? FILE_ATTRIBUTE_DIRECTORY : FILE_ATTRIBUTE_NORMAL,
            ref sfi, (uint)Marshal.SizeOf<SHFILEINFO>(), SHGFI_ICON | SHGFI_SMALLICON | SHGFI_USEFILEATTRIBUTES);
        if (sfi.hIcon != IntPtr.Zero)
        {
            using (var icon = Icon.FromHandle(sfi.hIcon)) icons.Images.Add(key, icon.ToBitmap());
            DestroyIcon(sfi.hIcon);
        }
        else
        {
            icons.Images.Add(key, new Bitmap(icons.ImageSize.Width, icons.ImageSize.Height));
        }
        return key;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct SHFILEINFO
    {
        public IntPtr hIcon;
        public int iIcon;
        public uint dwAttributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szDisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string szTypeName;
    }

    const uint SHGFI_ICON = 0x100, SHGFI_SMALLICON = 0x1, SHGFI_USEFILEATTRIBUTES = 0x10;
    const uint FILE_ATTRIBUTE_DIRECTORY = 0x10, FILE_ATTRIBUTE_NORMAL = 0x80;

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr SHGetFileInfo(string path, uint attributes, ref SHFILEINFO info, uint size, uint flags);

    [DllImport("user32.dll")]
    static extern bool DestroyIcon(IntPtr handle);
}

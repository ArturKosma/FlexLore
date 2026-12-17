namespace FlexLore;

static class Program
{
    const string Usage =
        "FlexLore --register\tAdd the Lore menu to Explorer\n" +
        "FlexLore --unregister\tRemove it\n\n" +
        "FlexLore --start-server\tStart the Lore server in the background\n" +
        "FlexLore --stop-server\tStop it\n\n" +
        "FlexLore commit <path>\n" +
        "FlexLore update <path>\n" +
        "FlexLore browse <path>";

    [STAThread]
    static int Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
#pragma warning disable WFO5001 // Follow the Windows light/dark setting; the API is marked experimental.
        Application.SetColorMode(SystemColorMode.System);
#pragma warning restore WFO5001
        try
        {
            return Run(args);
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "FlexLore", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }
    }

    static int Run(string[] args)
    {
        string cmd = args.Length > 0 ? args[0].ToLowerInvariant() : "";
        if (cmd == "--register")
        {
            ShellMenu.Register();
            Info("Lore menu added.");
            return 0;
        }
        if (cmd == "--unregister")
        {
            ShellMenu.Unregister();
            Info("Lore menu removed.");
            return 0;
        }
        if (cmd == "--start-server")
        {
            // Run from the Startup folder at sign-in, so it says nothing unless the server can't be started.
            string problem = LoreServer.StartInBackground();
            if (problem == null) return 0;
            Warn(problem);
            return 5;
        }
        if (cmd == "--stop-server")
        {
            bool stopped = LoreServer.Stop(out string message);
            if (stopped) Info(message);
            else Warn(message);
            return stopped ? 0 : 5;
        }
        if (args.Length < 2 || (cmd != "commit" && cmd != "update" && cmd != "browse"))
        {
            Info(Usage);
            return 2;
        }

        // Explorer passes "%V" quoted, so a drive root arrives as E:" (its backslash escapes the quote).
        string raw = args[1].Trim().Trim('"');
        if (raw.EndsWith(':')) raw += "\\";
        string path = Path.GetFullPath(raw);
        string root = Lore.FindRepositoryRoot(path);
        if (root == null)
        {
            Warn($"Not a Lore project:\n{path}");
            return 3;
        }

        if (cmd == "browse")
        {
            Application.Run(new BrowserForm(root, path));
            return 0;
        }

        // One commit or update at a time per repository.
        using var mutex = new Mutex(false, "FlexLore-" + Lore.RepoKey(root));
        if (!mutex.WaitOne(0))
        {
            Warn("Already running for this project.");
            return 4;
        }
        try
        {
            if (cmd == "commit") Application.Run(new CommitForm(root, path));
            else Application.Run(ProgressForm.ForUpdate(root));
        }
        finally
        {
            mutex.ReleaseMutex();
        }
        return 0;
    }

    public static void Info(string text) =>
        MessageBox.Show(text, "FlexLore", MessageBoxButtons.OK, MessageBoxIcon.Information);

    public static void Warn(string text) =>
        MessageBox.Show(text, "FlexLore", MessageBoxButtons.OK, MessageBoxIcon.Warning);

    public static bool Confirm(IWin32Window owner, string text) =>
        MessageBox.Show(owner, text, "FlexLore", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes;

    public static void Error(IWin32Window owner, string text) =>
        MessageBox.Show(owner, text, "FlexLore", MessageBoxButtons.OK, MessageBoxIcon.Error);
}

namespace FlexLore;

static class Program
{
    const string Usage =
        "FlexLore: a TortoiseSVN-style front end for Lore.\n\n" +
        "FlexLore commit <path>\tCommit dialog for the repository holding <path>\n" +
        "FlexLore update <path>\tSync that repository to the latest revision\n" +
        "FlexLore browse <path>\tRepo-browser, opened at <path>\n" +
        "FlexLore --register\tAdd the Lore menu to Explorer (current user)\n" +
        "FlexLore --unregister\tRemove the Lore menu from Explorer";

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
            MessageBox.Show(ex.ToString(), "FlexLore", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }
    }

    static int Run(string[] args)
    {
        string cmd = args.Length > 0 ? args[0].ToLowerInvariant() : "";
        if (cmd == "--register")
        {
            ShellMenu.Register();
            Info("The Lore menu was added to Explorer's right-click menu.");
            return 0;
        }
        if (cmd == "--unregister")
        {
            ShellMenu.Unregister();
            Info("The Lore menu was removed from Explorer's right-click menu.");
            return 0;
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
            Warn($"{path}\n\nis not inside a Lore repository: there is no .lore folder here or in any folder above it.");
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
            Warn("A FlexLore commit or update is already running for this repository.");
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

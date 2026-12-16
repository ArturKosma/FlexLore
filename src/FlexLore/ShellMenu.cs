using Microsoft.Win32;

namespace FlexLore;

/// <summary>
/// Adds a "Lore" submenu to Explorer's right-click menu for the current user (no admin rights needed).
/// It appears in the classic menu ("Show more options" on Windows 11).
/// </summary>
static class ShellMenu
{
    const string Classes = @"Software\Classes";
    const string ItemMenu = "FlexLore.Item";             // for a clicked file, folder or drive: %1 is its path
    const string BackgroundMenu = "FlexLore.Background"; // for the empty space in a folder: %V is the folder

    // SingleSelection hides the menu when several items are selected. The folder background has no
    // selection at all, and Explorer hides a MultiSelectModel=Single verb there, so it must not get it.
    static readonly (string Key, string SubMenu, bool SingleSelection)[] Hosts =
    {
        (@"*\shell\Lore", ItemMenu, true),
        (@"Directory\shell\Lore", ItemMenu, true),
        (@"Drive\shell\Lore", ItemMenu, true),
        (@"Directory\Background\shell\Lore", BackgroundMenu, false),
    };

    // Subkeys sort by name, which sets the order in the menu.
    static readonly (string Key, string Verb, string Text, string Icon, bool SeparatorBefore)[] Items =
    {
        ("1commit", "commit", "Commit...", "commit", false),
        ("2update", "update", "Update", "update", false),
        ("3browse", "browse", "Repo-browser", "browse", true),
    };

    const int EcfSeparatorBefore = 0x20;

    public static void Register()
    {
        string exe = Environment.ProcessPath;
        string iconDir = Path.Combine(Path.GetDirectoryName(exe), "icons");
        Directory.CreateDirectory(iconDir);
        foreach (string old in Directory.GetFiles(iconDir, "*.ico"))
        {
            try { File.Delete(old); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        foreach (string kind in AppIcon.Kinds) AppIcon.SaveIco(kind, IconFile(iconDir, kind));

        using var classes = Registry.CurrentUser.CreateSubKey(Classes);
        foreach (var (key, subMenu, singleSelection) in Hosts)
        {
            // Start clean, so values from an earlier registration (such as MultiSelectModel) don't linger.
            classes.DeleteSubKeyTree(key, throwOnMissingSubKey: false);
            using var parent = classes.CreateSubKey(key);
            parent.SetValue("MUIVerb", "Lore");
            parent.SetValue("Icon", IconFile(iconDir, "lore"));
            parent.SetValue("ExtendedSubCommandsKey", subMenu);
            if (singleSelection) parent.SetValue("MultiSelectModel", "Single");
        }

        WriteItems(classes, ItemMenu, exe, iconDir, "%1");
        WriteItems(classes, BackgroundMenu, exe, iconDir, "%V");
    }

    // Versioned names, so Explorer's icon cache picks up a new design (see AppIcon.Version).
    static string IconFile(string iconDir, string kind) => Path.Combine(iconDir, $"{kind}-v{AppIcon.Version}.ico");

    static void WriteItems(RegistryKey classes, string subMenu, string exe, string iconDir, string pathArg)
    {
        classes.DeleteSubKeyTree(subMenu, throwOnMissingSubKey: false);
        foreach (var item in Items)
        {
            using var key = classes.CreateSubKey($@"{subMenu}\shell\{item.Key}");
            key.SetValue("MUIVerb", item.Text);
            key.SetValue("Icon", IconFile(iconDir, item.Icon));
            if (item.SeparatorBefore) key.SetValue("CommandFlags", EcfSeparatorBefore, RegistryValueKind.DWord);
            using var command = key.CreateSubKey("command");
            command.SetValue("", $"\"{exe}\" {item.Verb} \"{pathArg}\"");
        }
    }

    public static void Unregister()
    {
        using var classes = Registry.CurrentUser.OpenSubKey(Classes, writable: true);
        if (classes == null) return;
        foreach (var (key, _, _) in Hosts) classes.DeleteSubKeyTree(key, throwOnMissingSubKey: false);
        classes.DeleteSubKeyTree(ItemMenu, throwOnMissingSubKey: false);
        classes.DeleteSubKeyTree(BackgroundMenu, throwOnMissingSubKey: false);
    }
}

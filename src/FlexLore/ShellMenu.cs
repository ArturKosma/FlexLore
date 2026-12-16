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

    static readonly (string Key, string SubMenu)[] Hosts =
    {
        (@"*\shell\Lore", ItemMenu),
        (@"Directory\shell\Lore", ItemMenu),
        (@"Drive\shell\Lore", ItemMenu),
        (@"Directory\Background\shell\Lore", BackgroundMenu),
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
        foreach (string kind in AppIcon.Kinds) AppIcon.SaveIco(kind, Path.Combine(iconDir, kind + ".ico"));

        using var classes = Registry.CurrentUser.CreateSubKey(Classes);
        foreach (var (key, subMenu) in Hosts)
        {
            using var parent = classes.CreateSubKey(key);
            parent.SetValue("MUIVerb", "Lore");
            parent.SetValue("Icon", Path.Combine(iconDir, "lore.ico"));
            parent.SetValue("ExtendedSubCommandsKey", subMenu);
            parent.SetValue("MultiSelectModel", "Single");
        }

        WriteItems(classes, ItemMenu, exe, iconDir, "%1");
        WriteItems(classes, BackgroundMenu, exe, iconDir, "%V");
    }

    static void WriteItems(RegistryKey classes, string subMenu, string exe, string iconDir, string pathArg)
    {
        classes.DeleteSubKeyTree(subMenu, throwOnMissingSubKey: false);
        foreach (var item in Items)
        {
            using var key = classes.CreateSubKey($@"{subMenu}\shell\{item.Key}");
            key.SetValue("MUIVerb", item.Text);
            key.SetValue("Icon", Path.Combine(iconDir, item.Icon + ".ico"));
            if (item.SeparatorBefore) key.SetValue("CommandFlags", EcfSeparatorBefore, RegistryValueKind.DWord);
            using var command = key.CreateSubKey("command");
            command.SetValue("", $"\"{exe}\" {item.Verb} \"{pathArg}\"");
        }
    }

    public static void Unregister()
    {
        using var classes = Registry.CurrentUser.OpenSubKey(Classes, writable: true);
        if (classes == null) return;
        foreach (var (key, _) in Hosts) classes.DeleteSubKeyTree(key, throwOnMissingSubKey: false);
        classes.DeleteSubKeyTree(ItemMenu, throwOnMissingSubKey: false);
        classes.DeleteSubKeyTree(BackgroundMenu, throwOnMissingSubKey: false);
    }
}

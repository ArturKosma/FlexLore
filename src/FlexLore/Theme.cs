namespace FlexLore;

/// <summary>
/// The few fonts and colours every window uses. Windows' own colours (SystemColors) follow the light/dark
/// setting by themselves; the extra ones here are picked for the current mode.
/// </summary>
static class Theme
{
    static bool Dark => Application.IsDarkModeEnabled;

    public static readonly Font Body = new("Segoe UI", 10f);
    public static readonly Font Strong = new("Segoe UI Semibold", 10f);
    public static readonly Font Title = new("Segoe UI Semibold", 14f);
    public static readonly Font Mono = new("Consolas", 9.5f);

    /// <summary>Lists, text boxes and buttons sit on this "card" colour; the window around them is SystemColors.Control.</summary>
    public static Color Card => SystemColors.Window;
    public static Color Text => SystemColors.WindowText;
    public static Color Muted => Dark ? Color.FromArgb(0xA0, 0xA0, 0xA0) : Color.FromArgb(0x5F, 0x5F, 0x5F);
    public static Color Border => Dark ? Color.FromArgb(0x4A, 0x4A, 0x4A) : Color.FromArgb(0xC8, 0xC8, 0xC8);
    public static Color Hover => Dark ? Color.FromArgb(0x36, 0x36, 0x36) : Color.FromArgb(0xF3, 0xF3, 0xF3);
    public static Color Pressed => Dark ? Color.FromArgb(0x40, 0x40, 0x40) : Color.FromArgb(0xE6, 0xE6, 0xE6);

    // Windows 11's own accent and status colours.
    public static Color Accent => Dark ? Color.FromArgb(0x60, 0xCD, 0xFF) : Color.FromArgb(0x00, 0x5F, 0xB8);
    public static Color AccentHover => Dark ? Color.FromArgb(0x5A, 0xBA, 0xE8) : Color.FromArgb(0x19, 0x6E, 0xBF);
    public static Color OnAccent => Dark ? Color.Black : Color.White;
    public static Color Danger => Dark ? Color.FromArgb(0xFF, 0x99, 0xA4) : Color.FromArgb(0xC4, 0x2B, 0x1C);
    public static Color WarningBack => Dark ? Color.FromArgb(0x43, 0x35, 0x19) : Color.FromArgb(0xFF, 0xF4, 0xCE);
    public static Color ErrorBack => Dark ? Color.FromArgb(0x44, 0x27, 0x26) : Color.FromArgb(0xFD, 0xE7, 0xE9);
}

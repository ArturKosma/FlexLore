namespace FlexLore;

/// <summary>
/// The look every FlexLore window shares: one font, borderless "cards" on the window colour, flat buttons.
/// Sizes are written for 96 DPI; this scales them to the monitor's DPI.
/// </summary>
class BaseForm : Form
{
    protected BaseForm()
    {
        // Layout stays on hold until EndSetup: WinForms scales the 96-DPI sizes to the monitor only when
        // a suspended layout resumes, as it does at the end of a designer-made form's InitializeComponent.
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        StartPosition = FormStartPosition.CenterScreen;
        ShowInTaskbar = true;
        Font = Theme.Body;
    }

    /// <summary>Call at the end of every window's constructor, once all its controls are added.</summary>
    protected void EndSetup()
    {
        ResumeLayout(false);
        PerformLayout();
    }

    /// <summary>"Commit – Marketplace": the window's job, then the folder it works on.</summary>
    protected static string WindowTitle(string job, string path) => $"{job} – {NameOf(path)}";

    /// <summary>The last part of a path; a drive root keeps its full name ("E:\").</summary>
    public static string NameOf(string path)
    {
        string name = Path.GetFileName(path.TrimEnd('\\'));
        return name.Length > 0 ? name : path;
    }

    /// <summary>
    /// Sizes a list's columns from their 96-DPI widths for the list's current DPI, and gives column
    /// <paramref name="stretch"/> whatever width is left, whenever the list is resized or changes monitor.
    /// </summary>
    protected static void FitColumns(ListView list, int stretch)
    {
        int[] logical = list.Columns.Cast<ColumnHeader>().Select(c => c.Width).ToArray();
        void Fit()
        {
            int used = 0;
            for (int i = 0; i < logical.Length; i++)
            {
                if (i == stretch) continue;
                list.Columns[i].Width = list.LogicalToDeviceUnits(logical[i]);
                used += list.Columns[i].Width;
            }
            // Leave room for a vertical scrollbar, which appears later once the list fills up.
            int rest = list.ClientSize.Width - used - SystemInformation.GetVerticalScrollBarWidthForDpi(list.DeviceDpi) - list.LogicalToDeviceUnits(4);
            list.Columns[stretch].Width = Math.Max(list.LogicalToDeviceUnits(logical[stretch]), rest);
        }
        list.Resize += (_, _) => Fit();
        list.DpiChangedAfterParent += (_, _) => Fit();
        list.HandleCreated += (_, _) => Fit();
    }

    /// <summary>A plain list: no border, no sortable headers, one row selected at a time.</summary>
    protected static FlexList MakeList(ImageList images, bool checkBoxes = false) => new()
    {
        SmallImageList = images,
        View = View.Details,
        CheckBoxes = checkBoxes,
        FullRowSelect = true,
        HideSelection = false,
        MultiSelect = false,
        BorderStyle = BorderStyle.None,
        HeaderStyle = ColumnHeaderStyle.Nonclickable,
        Dock = DockStyle.Fill,
    };

    /// <summary>A section heading, such as "What did you change?".</summary>
    protected static Label MakeHeading(string text) => new()
    {
        Text = text,
        AutoSize = true,
        Font = Theme.Strong,
        Margin = new Padding(0, 0, 0, 6),
    };

    /// <summary>Grey helper text.</summary>
    protected static Label MakeHint(string text = "") => new()
    {
        Text = text,
        AutoSize = true,
        ForeColor = Theme.Muted,
        Anchor = AnchorStyles.Left,
        Margin = new Padding(0),
    };

    /// <summary>A coloured strip for a warning or an error; hidden until <see cref="ShowBanner"/>.</summary>
    protected static Label MakeBanner() => new()
    {
        AutoSize = true,
        Dock = DockStyle.Fill,
        Visible = false,
        Padding = new Padding(10, 8, 10, 8),
        Margin = new Padding(0, 0, 0, 12),
    };

    protected static void ShowBanner(Label banner, string text, bool error = false)
    {
        banner.Text = text;
        banner.BackColor = error ? Theme.ErrorBack : Theme.WarningBack;
        banner.ForeColor = Theme.Text;
        banner.Visible = true;
    }

    /// <summary>A flat button. The window's one main action is <paramref name="primary"/>: filled with the accent colour.</summary>
    protected static Button MakeButton(string text, EventHandler onClick, bool primary = false)
    {
        var button = new Button
        {
            Text = text,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            MinimumSize = new Size(88, 32),
            Padding = new Padding(12, 0, 12, 0),
            Margin = new Padding(8, 0, 0, 0),
            FlatStyle = FlatStyle.Flat,
            UseVisualStyleBackColor = false,
            Font = primary ? Theme.Strong : Theme.Body,
        };
        void Paint()
        {
            // A disabled main button goes plain, so it does not look clickable.
            bool accent = primary && button.Enabled;
            button.BackColor = accent ? Theme.Accent : Theme.Card;
            button.ForeColor = accent ? Theme.OnAccent : Theme.Text;
            button.FlatAppearance.BorderColor = accent ? Theme.Accent : Theme.Border;
            button.FlatAppearance.MouseOverBackColor = accent ? Theme.AccentHover : Theme.Hover;
            button.FlatAppearance.MouseDownBackColor = accent ? Theme.AccentHover : Theme.Pressed;
        }
        Paint();
        button.EnabledChanged += (_, _) => Paint();
        button.Click += onClick;
        return button;
    }

    /// <summary>
    /// Puts a borderless text box on a card with a line under it, which turns into the accent colour while
    /// the box has focus (the Windows 11 text box look).
    /// </summary>
    protected static Panel MakeInputCard(TextBox box)
    {
        box.BorderStyle = BorderStyle.None;
        box.BackColor = Theme.Card;
        box.Dock = DockStyle.Fill;
        var card = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Card, Padding = new Padding(10, 8, 6, 10), Margin = new Padding(0) };
        card.Controls.Add(box);
        card.Paint += (_, e) =>
        {
            int thick = box.Focused ? card.LogicalToDeviceUnits(2) : 1;
            using var brush = new SolidBrush(box.Focused ? Theme.Accent : Theme.Border);
            e.Graphics.FillRectangle(brush, 0, card.Height - thick, card.Width, thick);
        };
        box.GotFocus += (_, _) => card.Invalidate();
        box.LostFocus += (_, _) => card.Invalidate();
        card.Click += (_, _) => box.Focus();
        return card;
    }

    protected static void OpenWithShell(IWin32Window owner, string path)
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Program.Error(owner, $"Couldn't open {Path.GetFileName(path)}.\n\n{ex.Message}");
        }
    }
}

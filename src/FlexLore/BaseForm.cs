namespace FlexLore;

/// <summary>Sizes are written for 96 DPI; this scales them to the monitor's DPI.</summary>
class BaseForm : Form
{
    protected BaseForm()
    {
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        StartPosition = FormStartPosition.CenterScreen;
        ShowInTaskbar = true;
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

    protected static Button MakeButton(string text, EventHandler onClick)
    {
        var button = new Button
        {
            Text = text,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            MinimumSize = new Size(96, 28),
            Padding = new Padding(8, 0, 8, 0),
            Margin = new Padding(4, 2, 0, 2),
        };
        button.Click += onClick;
        return button;
    }

    protected static void OpenWithShell(IWin32Window owner, string path)
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Program.Error(owner, $"Could not open {path}:\n{ex.Message}");
        }
    }
}

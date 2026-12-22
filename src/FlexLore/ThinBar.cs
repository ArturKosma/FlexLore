using System.Diagnostics;

namespace FlexLore;

/// <summary>
/// A thin progress bar in the accent colour. It fills up to <see cref="Value"/>, or slides a short piece
/// back and forth while the end isn't known. (The standard ProgressBar ignores the theme's colours and
/// lags behind the value it is given.)
/// </summary>
sealed class ThinBar : Control
{
    readonly System.Windows.Forms.Timer timer = new() { Interval = 15 };
    readonly Stopwatch clock = Stopwatch.StartNew();
    double? value;

    public ThinBar()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.Selectable, false);
        AccessibleRole = AccessibleRole.ProgressBar;
        timer.Tick += (_, _) => Invalidate();
        timer.Start();
    }

    /// <summary>How much is done, from 0 to 1; null while that isn't known.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public double? Value
    {
        get => value;
        set
        {
            this.value = value is double v ? Math.Clamp(v, 0, 1) : null;
            AccessibleDescription = this.value is double shown ? $"{Math.Floor(shown * 100)}%" : "";
            timer.Enabled = this.value == null; // only the sliding piece needs redrawing by itself
            Invalidate();
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        using var track = new SolidBrush(Theme.Border);
        using var fill = new SolidBrush(Theme.Accent);
        e.Graphics.FillRectangle(track, ClientRectangle);
        if (value is double v)
        {
            e.Graphics.FillRectangle(fill, 0, 0, (int)Math.Round(Width * v), Height);
            return;
        }
        // One sweep there and back takes three seconds, slowing down at both ends.
        double phase = clock.Elapsed.TotalSeconds / 3 * 2 * Math.PI;
        int piece = Width / 5;
        e.Graphics.FillRectangle(fill, (int)((Width - piece) * (1 - Math.Cos(phase)) / 2), 0, piece, Height);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) timer.Dispose();
        base.Dispose(disposing);
    }
}

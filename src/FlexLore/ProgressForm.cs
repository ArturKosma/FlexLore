using System.Diagnostics;
using System.Text.RegularExpressions;

namespace FlexLore;

/// <summary>
/// Runs lore commands one after another. One big word says what is happening and then how it ended, with
/// a bar and the bytes done under it; what lore says is folded away under "Details", and opens by itself
/// when something fails.
/// </summary>
sealed class ProgressForm : BaseForm
{
    /// <summary>One lore command; <paramref name="FailText"/>, if given, says what a failure here means for the user.</summary>
    public sealed record Step(string[] Args, string FailText = null);

    readonly string root, busyTitle, doneTitle, failTitle;
    readonly IReadOnlyList<Step> steps;
    readonly Label heading, detail;
    readonly ThinBar bar;
    readonly LinkLabel toggle;
    readonly Panel logCard;
    readonly TextBox log;
    readonly TableLayoutPanel top, bottom;
    readonly Button close;
    readonly List<string> lines = new();
    // Runs from the moment lore has been through every byte until it ends, which it says nothing about.
    readonly Stopwatch finishing = new();
    readonly System.Windows.Forms.Timer finishingTick = new() { Interval = 500 };
    long finishedBytes;
    bool running, detailsShown;

    public bool Succeeded { get; private set; }

    public ProgressForm(string windowTitle, string root, IReadOnlyList<Step> steps, string busyTitle, string doneTitle, string failTitle)
    {
        this.root = root;
        this.steps = steps;
        this.busyTitle = busyTitle;
        this.doneTitle = doneTitle;
        this.failTitle = failTitle;
        Text = windowTitle;
        Icon = AppIcon.ForWindow("lore");
        Size = new Size(600, 240);
        MinimumSize = new Size(440, 200);

        heading = new Label { AutoSize = true, Dock = DockStyle.Fill, Font = Theme.Title, Margin = new Padding(0, 0, 0, 4), Text = busyTitle };
        detail = new Label { AutoSize = true, Dock = DockStyle.Fill, ForeColor = Theme.Muted, Margin = new Padding(0), Text = " " }; // a space keeps the line's height
        bar = new ThinBar { Dock = DockStyle.Fill, Height = 6, Margin = new Padding(0, 14, 0, 0) };
        finishingTick.Tick += (_, _) => ShowFinishing();
        toggle = new LinkLabel
        {
            AutoSize = true,
            Text = "Details",
            LinkBehavior = LinkBehavior.HoverUnderline,
            LinkColor = Theme.Muted,
            VisitedLinkColor = Theme.Muted,
            ActiveLinkColor = Theme.Text,
            Margin = new Padding(0, 16, 0, 0),
        };
        toggle.LinkClicked += (_, _) => SetDetails(!detailsShown);

        top = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 1, Padding = new Padding(24, 20, 24, 4) };
        top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        top.Controls.Add(heading, 0, 0);
        top.Controls.Add(detail, 0, 1);
        top.Controls.Add(bar, 0, 2);
        top.Controls.Add(toggle, 0, 3);

        log = new TextBox
        {
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            WordWrap = true,
            BorderStyle = BorderStyle.None,
            Dock = DockStyle.Fill,
            Font = Theme.Mono,
            BackColor = Theme.Card,
            ForeColor = Theme.Muted,
        };
        logCard = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Card, Padding = new Padding(10, 8, 0, 0), Visible = false };
        logCard.Controls.Add(log);
        var logArea = new Panel { Dock = DockStyle.Fill, Padding = new Padding(24, 8, 24, 0) };
        logArea.Controls.Add(logCard);

        close = MakeButton("Close", (_, _) => Close(), primary: true);
        close.Enabled = false;
        AcceptButton = close;
        bottom = new TableLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, ColumnCount = 2, Padding = new Padding(24, 12, 24, 20) };
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        bottom.Controls.Add(close, 1, 0);

        // Docking goes from the last control added to the first: bottom, then top, then the log fills the rest.
        Controls.Add(logArea);
        Controls.Add(top);
        Controls.Add(bottom);
        DpiChanged += (_, _) => BeginInvoke(() => SetDetails(detailsShown));
        EndSetup();
    }

    public static ProgressForm ForUpdate(string root) =>
        new(WindowTitle("Update", root), root, new[] { new Step(new[] { "sync" }) },
            busyTitle: "Updating…", doneTitle: "Up to date", failTitle: "Update failed");

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        SetDetails(false);
    }

    /// <summary>
    /// Folds lore's output away or brings it back. Folded, the window is just tall enough for its text and
    /// button and only stretches sideways; unfolded, it grows to show the output and can be resized freely.
    /// </summary>
    void SetDetails(bool show)
    {
        detailsShown = show;
        logCard.Visible = show;
        int compact = Height - ClientSize.Height + top.Height + bottom.Height;
        if (show)
        {
            MaximumSize = Size.Empty;
            MinimumSize = new Size(MinimumSize.Width, compact + LogicalToDeviceUnits(120));
            Height = Math.Max(Height, compact + LogicalToDeviceUnits(260));
        }
        else
        {
            MinimumSize = new Size(MinimumSize.Width, compact);
            // A zero width would squash the window, so "no limit" sideways is the largest window Windows allows.
            MaximumSize = new Size(SystemInformation.MaxWindowTrackSize.Width, compact);
            Height = compact;
        }
    }

    protected override async void OnShown(EventArgs e)
    {
        base.OnShown(e);
        running = true;
        if (LoreServer.WillStart(root))
        {
            // The first step would start it anyway; this way the heading says what the wait is for.
            heading.Text = "Starting the Lore server…";
            await Task.Run(() => LoreServer.EnsureRunning(root, Append));
            heading.Text = busyTitle;
        }
        Step failed = await Task.Run(() =>
        {
            foreach (var step in steps)
            {
                Append("> lore " + string.Join(" ", step.Args).Replace('\n', ' '));
                int code = Lore.RunStreaming(root, step.Args, Append, ShowProgress);
                if (code != 0)
                {
                    Append($"lore stopped with error code {code}.");
                    return step;
                }
                Append("");
            }
            return null;
        });

        long revision = failed == null ? await Task.Run(() => Lore.Status(root, ".", scan: false, out _).Revision) : 0;
        running = false;
        finishingTick.Stop();
        Succeeded = failed == null;
        bar.Visible = false;
        if (Succeeded)
        {
            heading.Text = doneTitle;
            detail.Text = revision > 0 ? $"Version {revision}" : "";
        }
        else
        {
            heading.Text = failTitle;
            heading.ForeColor = Theme.Danger;
            detail.Text = FailureText(failed);
            detail.ForeColor = Theme.Text;
        }
        detail.Visible = detail.Text.Length > 0;
        close.Enabled = true;
        close.Focus();
        SetDetails(detailsShown || !Succeeded); // the text changed height; a failure also opens the details
    }

    // Less than this is over before a bar can be read; after a commit, the push sends a few hundred bytes.
    const long SmallestShown = 1024 * 1024;

    void ShowProgress(LoreProgress progress)
    {
        if (IsDisposed) return;
        if (InvokeRequired)
        {
            BeginInvoke(new Action(() => ShowProgress(progress)));
            return;
        }
        if (!running) return;
        if (progress.Done >= progress.Total)
        {
            finishedBytes = Math.Max(finishedBytes, progress.Total);
            if (finishing.IsRunning) return;
            finishing.Restart();
            finishingTick.Start();
            bar.Value = null;
            ShowFinishing();
        }
        else if (progress.Total >= SmallestShown)
        {
            finishing.Reset();
            finishingTick.Stop();
            double part = (double)progress.Done / progress.Total;
            bar.Value = part;
            detail.Text = $"{Math.Floor(part * 100)}%  ·  {Fmt.Size(progress.Done)} of {Fmt.Size(progress.Total)}";
        }
    }

    /// <summary>Lore still has to send and save what it read, without saying how far it is: the running time shows it isn't stuck.</summary>
    void ShowFinishing() => detail.Text = $"{Fmt.Size(finishedBytes)} done. Finishing…  {finishing.Elapsed:m\\:ss}";

    string FailureText(Step failed)
    {
        string all = string.Join("\n", lines).ToLowerInvariant();
        bool serverDown = all.Contains("connect") || all.Contains("unavailable") || all.Contains("timed out") || all.Contains("unreachable");
        // Otherwise nothing: the details open by themselves and show lore's own error.
        var parts = new List<string>();
        if (serverDown) parts.Add("Can't reach the Lore server.");
        if (failed.FailText != null) parts.Add(failed.FailText);
        return string.Join(" ", parts);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        // Stopping lore half way could leave the repository mid-operation, so the window stays until it ends.
        if (running) e.Cancel = true;
        base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) finishingTick.Dispose();
        base.Dispose(disposing);
    }

    static readonly Regex Counter = new(@"\d+\s*/\s*\d+|\d+(\.\d+)?\s*%", RegexOptions.Compiled);

    static string Prefix(string s)
    {
        int digit = s.IndexOfAny("0123456789".ToCharArray());
        return digit < 0 ? s : s[..digit];
    }

    void Append(string line)
    {
        if (IsDisposed) return;
        if (InvokeRequired)
        {
            BeginInvoke(new Action(() => Append(line)));
            return;
        }
        line = line.TrimEnd();
        // Progress counters ("Committed 3/9 files ...") come many times a second: keep only the latest one.
        if (lines.Count > 0 && Counter.IsMatch(line) && Counter.IsMatch(lines[^1]) && Prefix(line) == Prefix(lines[^1]))
            lines[^1] = line;
        else
            lines.Add(line);
        log.Lines = lines.ToArray();
        log.SelectionStart = log.TextLength;
        log.ScrollToCaret();
    }
}

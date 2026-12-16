using System.Text.RegularExpressions;

namespace FlexLore;

/// <summary>Runs lore commands one after another and shows their output, like TortoiseSVN's progress dialog.</summary>
sealed class ProgressForm : BaseForm
{
    public sealed record Step(string Title, string[] Args);

    readonly string root;
    readonly IReadOnlyList<Step> steps;
    readonly Func<string> describeSuccess;
    readonly TextBox log;
    readonly Label status;
    readonly Button ok;
    readonly List<string> lines = new();
    bool running;

    public bool Succeeded { get; private set; }

    public ProgressForm(string title, string root, IReadOnlyList<Step> steps, Func<string> describeSuccess)
    {
        this.root = root;
        this.steps = steps;
        this.describeSuccess = describeSuccess;
        Text = title;
        Icon = AppIcon.ForWindow("lore");
        Size = new Size(780, 460);
        MinimumSize = new Size(480, 280);

        log = new TextBox
        {
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Both,
            WordWrap = false,
            Dock = DockStyle.Fill,
            Font = new Font("Consolas", 9.5f),
        };
        status = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true, Text = "Working..." };
        ok = MakeButton("OK", (_, _) => Close());
        ok.Enabled = false;
        AcceptButton = ok;

        var bottom = new TableLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, ColumnCount = 2, Padding = new Padding(8, 6, 8, 8) };
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        bottom.Controls.Add(status, 0, 0);
        bottom.Controls.Add(ok, 1, 0);

        Controls.Add(log);
        Controls.Add(bottom);
    }

    public static ProgressForm ForUpdate(string root) =>
        new($"Update - {root}", root,
            new[] { new Step("Update to the latest revision (lore sync)", new[] { "sync" }) },
            () => Summary(root, "Update finished"));

    /// <summary>"<paramref name="what"/>. At revision N on branch main."</summary>
    public static string Summary(string root, string what)
    {
        var state = Lore.Status(root, ".", scan: false, out _);
        return $"{what}. At revision {state.Revision} on branch {state.BranchName}.";
    }

    protected override async void OnShown(EventArgs e)
    {
        base.OnShown(e);
        running = true;
        bool success = await Task.Run(() =>
        {
            foreach (var step in steps)
            {
                Append("> " + step.Title);
                int code = Lore.RunStreaming(root, step.Args, Append);
                if (code != 0)
                {
                    Append($"Failed: lore exited with code {code}.");
                    return false;
                }
                Append("");
            }
            return true;
        });
        string summary = success ? await Task.Run(describeSuccess) : FailureText();
        running = false;
        Succeeded = success;
        status.Text = summary;
        if (!success) status.ForeColor = Color.IndianRed;
        ok.Enabled = true;
        ok.Focus();
    }

    string FailureText()
    {
        string all = string.Join("\n", lines).ToLowerInvariant();
        bool serverDown = all.Contains("connect") || all.Contains("unavailable") || all.Contains("timed out") || all.Contains("unreachable");
        return serverDown ? "Failed: the Lore server did not answer. Is it running?" : "Failed. See the output above.";
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        // Stopping lore half way could leave the repository mid-operation, so the window stays until it ends.
        if (running) e.Cancel = true;
        base.OnFormClosing(e);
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
        // Lore redraws progress counters ("Committed 3/9 files ...") on new lines: keep only the latest one.
        if (lines.Count > 0 && Counter.IsMatch(line) && Counter.IsMatch(lines[^1]) && Prefix(line) == Prefix(lines[^1]))
            lines[^1] = line;
        else
            lines.Add(line);
        log.Lines = lines.ToArray();
        log.SelectionStart = log.TextLength;
        log.ScrollToCaret();
    }
}

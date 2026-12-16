using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace FlexLore;

/// <summary>Draws FlexLore's icons in code, so the repository holds no binary art.</summary>
static class AppIcon
{
    public static readonly string[] Kinds = { "lore", "commit", "update", "browse" };

    /// <summary>
    /// Part of the icon files' names. Explorer caches menu icons by file name, so bump this whenever the
    /// drawing changes, or the menu keeps showing the old icons.
    /// </summary>
    public const string Version = "2";

    // One colour for every icon: the glyph alone tells them apart.
    static readonly Color Tile = Color.FromArgb(0x0F, 0x6C, 0xBD);

    public static Bitmap Render(string kind, int size)
    {
        var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        float s = size;

        using (var tile = Rounded(new RectangleF(s * 0.04f, s * 0.04f, s * 0.92f, s * 0.92f), s * 0.2f))
        using (var fill = new SolidBrush(Tile))
            g.FillPath(fill, tile);

        using var pen = new Pen(Color.White, Math.Max(1.6f, s * 0.11f))
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round,
            LineJoin = LineJoin.Round,
        };
        switch (kind)
        {
            case "commit":
                Arrow(g, pen, s, up: true);
                break;
            case "update":
                Arrow(g, pen, s, up: false);
                break;
            case "browse": // magnifying glass
                g.DrawEllipse(pen, s * 0.22f, s * 0.2f, s * 0.4f, s * 0.4f);
                g.DrawLine(pen, s * 0.56f, s * 0.56f, s * 0.77f, s * 0.77f);
                break;
            default: // an "L"
                g.DrawLines(pen, new[] { new PointF(s * 0.36f, s * 0.22f), new PointF(s * 0.36f, s * 0.76f), new PointF(s * 0.7f, s * 0.76f) });
                break;
        }
        return bmp;
    }

    static void Arrow(Graphics g, Pen pen, float s, bool up)
    {
        float cx = s * 0.5f, head = s * 0.2f;
        float tip = up ? s * 0.22f : s * 0.78f;
        float tail = up ? s * 0.78f : s * 0.22f;
        float back = up ? head : -head;
        g.DrawLine(pen, cx, tail, cx, tip);
        g.DrawLines(pen, new[] { new PointF(cx - head, tip + back), new PointF(cx, tip), new PointF(cx + head, tip + back) });
    }

    /// <summary>The kinds of change a list can show a symbol for (see <see cref="ChangeSymbol"/>).</summary>
    public static readonly string[] ChangeKinds = { "new", "changed", "deleted", "moved", "copied", "conflict" };

    // Saturated mid-tones: readable with a white mark, and on both the light and the dark list background.
    static Color ChangeColor(string kind) => kind switch
    {
        "new" => Color.FromArgb(0x16, 0xA3, 0x4A),
        "changed" => Color.FromArgb(0x25, 0x63, 0xEB),
        "deleted" => Color.FromArgb(0xDC, 0x26, 0x26),
        "moved" => Color.FromArgb(0x7C, 0x3A, 0xED),
        "copied" => Color.FromArgb(0x0D, 0x94, 0x88),
        _ => Color.FromArgb(0xF5, 0x9E, 0x0B), // conflict
    };

    /// <summary>
    /// A small symbol for one kind of change: + new, a pencil for changed, − deleted, → moved, two sheets for
    /// copied, and a warning triangle for a conflict, each on its own colour.
    /// </summary>
    public static Bitmap ChangeSymbol(string kind, int size)
    {
        var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        float s = size, d = s * 0.84f, o = (s - d) / 2, c = s / 2, r = d * 0.26f;
        using var fill = new SolidBrush(ChangeColor(kind));
        using var pen = new Pen(Color.White, Math.Max(1.5f, s * 0.12f)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };

        if (kind == "conflict")
        {
            // A warning sign: a rounded triangle with a dark "!".
            using var triangle = new GraphicsPath();
            triangle.AddPolygon(new[] { new PointF(c, o), new PointF(o + d, o + d * 0.92f), new PointF(o, o + d * 0.92f) });
            using var round = new Pen(fill.Color, s * 0.1f) { LineJoin = LineJoin.Round };
            g.FillPath(fill, triangle);
            g.DrawPath(round, triangle);
            pen.Color = Color.FromArgb(0x1F, 0x1F, 0x1F);
            g.DrawLine(pen, c, s * 0.38f, c, s * 0.6f);
            g.DrawLine(pen, c, s * 0.76f, c, s * 0.76f + 0.01f);
            return bmp;
        }

        g.FillEllipse(fill, o, o, d, d);
        switch (kind)
        {
            case "new":
                g.DrawLine(pen, c - r, c, c + r, c);
                g.DrawLine(pen, c, c - r, c, c + r);
                break;
            case "deleted":
                g.DrawLine(pen, c - r, c, c + r, c);
                break;
            case "moved":
                g.DrawLine(pen, c - r, c, c + r, c);
                g.DrawLines(pen, new[] { new PointF(c + r * 0.1f, c - r * 0.85f), new PointF(c + r, c), new PointF(c + r * 0.1f, c + r * 0.85f) });
                break;
            case "copied":
            {
                // Two sheets: an outlined one behind, a filled one in front.
                float w = r * 1.25f;
                using var thin = new Pen(Color.White, Math.Max(1f, s * 0.08f));
                g.DrawRectangle(thin, c - r, c - r, w, w);
                using var white = new SolidBrush(Color.White);
                g.FillRectangle(white, c - r + r * 0.75f, c - r + r * 0.75f, w, w);
                break;
            }
            default: // changed: a pencil, writing towards the bottom left
            {
                float w = s * 0.19f, len = r * 2.1f;
                var tip = new PointF(c - len / 2, c + len / 2);
                var end = new PointF(c + len / 2, c - len / 2);
                float ux = 0.7071f, uy = -0.7071f;               // from the tip towards the end
                float nx = 0.7071f * w / 2, ny = 0.7071f * w / 2; // half the pencil's width, sideways
                var neck = new PointF(tip.X + ux * len * 0.32f, tip.Y + uy * len * 0.32f);
                using var white = new SolidBrush(Color.White);
                g.FillPolygon(white, new[]
                {
                    tip,
                    new PointF(neck.X - nx, neck.Y - ny),
                    new PointF(end.X - nx, end.Y - ny),
                    new PointF(end.X + nx, end.Y + ny),
                    new PointF(neck.X + nx, neck.Y + ny),
                });
                break;
            }
        }
        return bmp;
    }

    static GraphicsPath Rounded(RectangleF r, float radius)
    {
        float d = radius * 2;
        var path = new GraphicsPath();
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    /// <summary>A window icon; Windows scales it for the title bar and taskbar.</summary>
    public static Icon ForWindow(string kind)
    {
        using var bmp = Render(kind, 64);
        return Icon.FromHandle(bmp.GetHicon());
    }

    /// <summary>Writes a multi-size .ico (PNG frames) for Explorer's menu.</summary>
    public static void SaveIco(string kind, string file)
    {
        int[] sizes = { 16, 20, 24, 32, 48, 64, 256 };
        var frames = sizes.Select(size =>
        {
            using var bmp = Render(kind, size);
            using var ms = new MemoryStream();
            bmp.Save(ms, ImageFormat.Png);
            return ms.ToArray();
        }).ToArray();

        using var w = new BinaryWriter(File.Create(file));
        w.Write((short)0);            // reserved
        w.Write((short)1);            // type: icon
        w.Write((short)sizes.Length); // frame count
        int offset = 6 + 16 * sizes.Length;
        for (int i = 0; i < sizes.Length; i++)
        {
            byte dim = (byte)(sizes[i] >= 256 ? 0 : sizes[i]); // 0 means 256
            w.Write(dim);
            w.Write(dim);
            w.Write((byte)0);  // no palette
            w.Write((byte)0);  // reserved
            w.Write((short)1); // colour planes
            w.Write((short)32); // bits per pixel
            w.Write(frames[i].Length);
            w.Write(offset);
            offset += frames[i].Length;
        }
        foreach (var frame in frames) w.Write(frame);
    }
}

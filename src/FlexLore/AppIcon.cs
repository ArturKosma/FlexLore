using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace FlexLore;

/// <summary>Draws FlexLore's icons in code, so the repository holds no binary art.</summary>
static class AppIcon
{
    public static readonly string[] Kinds = { "lore", "commit", "update", "browse" };

    static Color KindColor(string kind) => kind switch
    {
        "commit" => Color.FromArgb(0x2E, 0x9D, 0x5B),
        "update" => Color.FromArgb(0x2D, 0x7D, 0xD2),
        "browse" => Color.FromArgb(0xD9, 0x8E, 0x1F),
        _ => Color.FromArgb(0x5B, 0x4B, 0xC4),
    };

    public static Bitmap Render(string kind, int size)
    {
        var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        float s = size;

        using (var tile = Rounded(new RectangleF(s * 0.04f, s * 0.04f, s * 0.92f, s * 0.92f), s * 0.2f))
        using (var fill = new SolidBrush(KindColor(kind)))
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

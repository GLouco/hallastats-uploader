using System.Collections.Concurrent;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;

namespace HallaStatsUploader.Scout;

/// <summary>Typefaces of the design system. <see cref="Display"/> is the condensed face for numbers, tiers and results.</summary>
enum Face { Text, Semi, Bold, Display, DisplayBold }

/// <summary>
/// The one place for the look of HallaStats Desktop: colours, type sizes, spacing, scaling and the drawing helpers that every
/// native window shares (100% Win32/DWM + GDI+, no WebView2).
/// Dark obsidian surfaces, 1px light rims, one brand accent (cyan). Green, red and gold only ever mean win, loss and "watch out".
/// </summary>
static class OverlayTheme
{
    const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    const int DWMWA_BORDER_COLOR = 34;
    const int DWMWA_CAPTION_COLOR = 35;
    const int DWMWA_TEXT_COLOR = 36;
    const int DWMWCP_ROUND = 2;

    // ---- surfaces ----
    public static readonly Color BgWindowTop = Color.FromArgb(17, 23, 36);
    public static readonly Color BgWindow = Color.FromArgb(11, 15, 24);
    public static readonly Color BgWindowBot = Color.FromArgb(9, 12, 20);
    public static readonly Color BgHeader = Color.FromArgb(14, 19, 30);
    public static readonly Color BgCardTop = Color.FromArgb(24, 32, 48);
    public static readonly Color BgCardBot = Color.FromArgb(17, 23, 36);
    public static readonly Color BgInset = Color.FromArgb(8, 11, 18);
    public static readonly Color BgRaised = Color.FromArgb(32, 42, 62);
    public static readonly Color BgRaisedHover = Color.FromArgb(43, 56, 81);

    // ---- lines ----
    public static readonly Color HairlineRim = Color.FromArgb(34, 255, 255, 255);
    public static readonly Color HairlineDivider = Color.FromArgb(24, 255, 255, 255);
    public static readonly Color BorderSubtle = Color.FromArgb(44, 56, 80);
    public static readonly Color BorderBright = Color.FromArgb(70, 88, 122);
    public static readonly Color Track = Color.FromArgb(30, 255, 255, 255);

    // ---- text (contrast on BgCardTop: 15:1, 8:1, 5.3:1) ----
    public static readonly Color TextPrimary = Color.FromArgb(245, 248, 253);
    public static readonly Color TextMuted = Color.FromArgb(177, 190, 212);
    public static readonly Color TextDim = Color.FromArgb(140, 155, 182);
    public static readonly Color OnAccent = Color.FromArgb(5, 14, 24);

    // ---- accents ----
    public static readonly Color AccentCyan = Color.FromArgb(45, 212, 240);
    public static readonly Color AccentGreen = Color.FromArgb(61, 220, 151);
    public static readonly Color AccentGold = Color.FromArgb(247, 200, 90);
    public static readonly Color AccentRed = Color.FromArgb(255, 102, 120);
    public static readonly Color AccentPurple = Color.FromArgb(192, 148, 255);

    // ---- shape and spacing (logical px) ----
    public const float RadiusCard = 10f;
    public const float RadiusControl = 6f;
    public const float Pad = 16f;
    public const float Gap = 10f;

    // ---- type scale (logical px) ----
    public const float SizeLabel = 11f;
    public const float SizeSmall = 12f;
    public const float SizeBody = 13f;
    public const float SizeTitle = 18f;

    // ---- scaling ----
    /// <summary>Set by the test harness to lay every window out as if the monitor had this scale.</summary>
    public static float? TestScale;

    public static float Scale(Control c) => TestScale ?? (c.DeviceDpi > 0 ? c.DeviceDpi / 96f : 1f);

    /// <summary>In-game overlays follow the size of the game, so they cover the same part of the picture at 720p and at 4K.</summary>
    public static float GameScale(Rectangle viewport, float dpiScale)
    {
        var fit = viewport.Width / 1920f;
        return Math.Clamp(Math.Max(fit, Math.Min(dpiScale, fit * 1.25f)), 0.85f, 3f);
    }

    // ---- fonts: in pixels, so text scales with the layout and not with the DPI of the first monitor ----
    static readonly ConcurrentDictionary<(Face, int), Font> Fonts = new();
    static readonly string FamSemi = Family("Segoe UI Semibold", "Segoe UI");
    static readonly string FamDisplay = Family("Bahnschrift SemiCondensed", "Bahnschrift", "Segoe UI");
    static readonly string FamDisplayBold = Family("Bahnschrift SemiBold SemiConden", "Bahnschrift SemiBold", "Bahnschrift", "Segoe UI");

    static string Family(params string[] names)
    {
        foreach (var n in names)
            try { using var f = new FontFamily(n); return n; } catch (ArgumentException) { }
        return "Segoe UI";
    }

    /// <summary>A cached font: never dispose it.</summary>
    public static Font F(Face face, float logicalPx, float s) => Fonts.GetOrAdd((face, (int)Math.Round(logicalPx * s * 4)), static k =>
    {
        var px = Math.Max(1f, k.Item2 / 4f);
        return k.Item1 switch
        {
            Face.Text => new Font("Segoe UI", px, FontStyle.Regular, GraphicsUnit.Pixel),
            Face.Semi => new Font(FamSemi, px, FontStyle.Regular, GraphicsUnit.Pixel),
            Face.Bold => new Font("Segoe UI", px, FontStyle.Bold, GraphicsUnit.Pixel),
            Face.Display => new Font(FamDisplay, px, FontStyle.Regular, GraphicsUnit.Pixel),
            _ => new Font(FamDisplayBold, px, FamDisplayBold.Contains("SemiBold") ? FontStyle.Regular : FontStyle.Bold, GraphicsUnit.Pixel),
        };
    });

    // ---- text ----
    // GDI text (TextRenderer): GDI+ takes the rounding of hinted letters out of the spaces, so "48W 44L" would read "48W44L" at these sizes
    const TextFormatFlags Line1 = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.PreserveGraphicsClipping;
    const TextFormatFlags Wrapped = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.EndEllipsis | TextFormatFlags.PreserveGraphicsClipping;
    static readonly Size Unbounded = new(int.MaxValue, int.MaxValue);

    static TextFormatFlags Align(StringAlignment h, StringAlignment v) =>
        h switch { StringAlignment.Center => TextFormatFlags.HorizontalCenter, StringAlignment.Far => TextFormatFlags.Right, _ => TextFormatFlags.Left }
        | v switch { StringAlignment.Center => TextFormatFlags.VerticalCenter, StringAlignment.Far => TextFormatFlags.Bottom, _ => TextFormatFlags.Top };

    static Rectangle Pixels(RectangleF r)
    {
        var (x, y) = ((int)MathF.Round(r.X), (int)MathF.Round(r.Y));
        return new Rectangle(x, y, (int)MathF.Ceiling(r.Right - 0.01f) - x, (int)MathF.Round(r.Bottom) - y);
    }

    public static void Prepare(Graphics g)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
    }

    /// <summary>One line of text inside a box, cut with an ellipsis when it does not fit.</summary>
    public static void Text(Graphics g, string? text, Font font, Color color, RectangleF box,
        StringAlignment h = StringAlignment.Near, StringAlignment v = StringAlignment.Center)
    {
        if (string.IsNullOrEmpty(text) || box.Width <= 1 || box.Height <= 1) return;
        var r = Pixels(box);
        // Bahnschrift sits low in its line: lift it so figures look centred next to the body font
        if (v == StringAlignment.Center && font.Name.StartsWith("Bahnschrift", StringComparison.Ordinal)) r.Y -= (int)MathF.Round(font.Size * 0.06f);
        TextRenderer.DrawText(g, text, font, r, color, Line1 | Align(h, v));
    }

    public static void Paragraph(Graphics g, string text, Font font, Color color, RectangleF box, StringAlignment h = StringAlignment.Near, StringAlignment v = StringAlignment.Near)
    {
        if (box.Width <= 1 || box.Height <= 1) return;
        TextRenderer.DrawText(g, text, font, Pixels(box), color, Wrapped | Align(h, v));
    }

    public static float Width(Graphics g, string? text, Font font) =>
        string.IsNullOrEmpty(text) ? 0 : TextRenderer.MeasureText(g, text, font, Unbounded, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine).Width + 1f;

    public static float ParagraphHeight(Graphics g, string text, Font font, float width) =>
        TextRenderer.MeasureText(g, text, font, new Size((int)width, int.MaxValue), TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl).Height;

    [ThreadStatic] static Graphics? _measure;
    /// <summary>For measuring outside of a paint.</summary>
    public static Graphics MeasureGraphics
    {
        get
        {
            if (_measure == null)
            {
                _measure = Graphics.FromImage(new Bitmap(1, 1));
                Prepare(_measure);
            }
            return _measure;
        }
    }

    /// <summary>A setting: its name with a line of explanation below, centred in the height of the row.</summary>
    public static void RowText(Graphics g, string title, string detail, float width, float height, float s)
    {
        Text(g, title, F(Face.Semi, SizeBody, s), TextPrimary, new RectangleF(0, height / 2f - 18f * s, width, 18f * s));
        Text(g, detail, F(Face.Text, SizeSmall, s), TextDim, new RectangleF(0, height / 2f, width, 17f * s));
    }

    public static void DrawCenteredText(Graphics g, string text, Font font, Color color, RectangleF rect) =>
        Text(g, text, font, color, rect, StringAlignment.Center);

    // ---- windows ----
    public static void ApplyRoundedWindow(IntPtr hwnd, Color? borderColor = null)
    {
        if (hwnd == IntPtr.Zero) return;
        Set(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, 1);
        Set(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, DWMWCP_ROUND);
        Set(hwnd, DWMWA_BORDER_COLOR, ColorRef(borderColor ?? BorderSubtle));
    }

    /// <summary>Dark title bar in the colour of the window. Windows 10 ignores the exact colours and keeps its own dark bar.</summary>
    public static void ApplyDarkTitleBar(IntPtr hwnd)
    {
        ApplyRoundedWindow(hwnd);
        Set(hwnd, DWMWA_CAPTION_COLOR, ColorRef(BgHeader));
        Set(hwnd, DWMWA_TEXT_COLOR, ColorRef(TextMuted));
    }

    static int ColorRef(Color c) => (c.B << 16) | (c.G << 8) | c.R;

    static void Set(IntPtr hwnd, int attr, int value)
    {
        try { DwmSetWindowAttribute(hwnd, attr, ref value, sizeof(int)); } catch { }
    }

    // ---- shapes ----
    public static GraphicsPath RoundedRect(RectangleF r, float radius)
    {
        var d = Math.Max(0.5f, Math.Min(radius, Math.Min(r.Width, r.Height) / 2f)) * 2f;
        var p = new GraphicsPath();
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    /// <summary>
    /// The whole surface of an in-game overlay: frosted dark glass with a soft light at the top left in the accent colour, a 2px accent
    /// edge and an inner rim, so it stays apart from both bright and dark scenes.
    /// </summary>
    public static void DrawGlassSurface(Graphics g, RectangleF r, Color accent, float s, float radius = 8f)
    {
        using (var bg = new LinearGradientBrush(new RectangleF(r.X, r.Y - 1, r.Width, r.Height + 2), BgWindowTop, BgWindowBot, LinearGradientMode.Vertical))
            g.FillRectangle(bg, r);
        Glow(g, r, new RectangleF(r.X - r.Width * 0.15f, r.Y - 90f * s, r.Width * 0.7f, 190f * s), accent, 34);
        using (var edge = new LinearGradientBrush(new RectangleF(r.X - 1, r.Y, r.Width + 2, 2f * s), accent, Color.FromArgb(0, accent), LinearGradientMode.Horizontal))
            g.FillRectangle(edge, r.X, r.Y, r.Width, 2f * s);
        using var path = RoundedRect(new RectangleF(r.X + 0.5f, r.Y + 0.5f, r.Width - 1f, r.Height - 1f), radius * s);
        using var rim = new Pen(HairlineRim, 1f);
        g.DrawPath(rim, path);
    }

    static void Glow(Graphics g, RectangleF clip, RectangleF ellipse, Color color, int alpha)
    {
        var state = g.Save();
        g.SetClip(clip, CombineMode.Intersect);
        using (var gp = new GraphicsPath())
        {
            gp.AddEllipse(ellipse);
            using var b = new PathGradientBrush(gp) { CenterColor = Color.FromArgb(alpha, color), SurroundColors = [Color.FromArgb(0, color)] };
            g.FillPath(b, gp);
        }
        g.Restore(state);
    }

    /// <summary>A card on a window. With an accent it gets a coloured left edge that says win, loss or tier.</summary>
    public static void DrawCard(Graphics g, RectangleF r, float s, Color? accent = null, bool hover = false)
    {
        r = new RectangleF(r.X + 0.5f, r.Y + 0.5f, r.Width - 1f, r.Height - 1f);
        using var path = RoundedRect(r, RadiusCard * s);
        using (var bg = new LinearGradientBrush(new RectangleF(r.X, r.Y - 1, r.Width, r.Height + 2), hover ? BgRaised : BgCardTop, hover ? BgCardTop : BgCardBot, LinearGradientMode.Vertical))
            g.FillPath(bg, path);
        if (accent is Color a)
        {
            var state = g.Save();
            g.SetClip(path, CombineMode.Intersect);
            using (var b = new SolidBrush(a)) g.FillRectangle(b, r.X, r.Y, 3f * s, r.Height);
            g.Restore(state);
        }
        using var rim = new Pen(hover ? Color.FromArgb(120, AccentCyan) : HairlineDivider, 1f);
        g.DrawPath(rim, path);
    }

    public static void FillRoundedSolid(Graphics g, RectangleF r, float radius, Color fill, Color border, float borderW = 1f)
    {
        using var path = RoundedRect(r, radius);
        using (var b = new SolidBrush(fill)) g.FillPath(b, path);
        if (borderW <= 0f || border.A == 0) return;
        using var pen = new Pen(border, borderW);
        g.DrawPath(pen, path);
    }

    /// <summary>Straight divider, exactly one pixel wide.</summary>
    public static void Line(Graphics g, float x1, float y1, float x2, float y2)
    {
        using var b = new SolidBrush(HairlineDivider);
        if (x1 == x2) g.FillRectangle(b, MathF.Round(x1), y1, 1f, y2 - y1);
        else g.FillRectangle(b, x1, MathF.Round(y1), x2 - x1, 1f);
    }

    /// <summary>Thin progress bar, share 0..1.</summary>
    public static void Bar(Graphics g, RectangleF r, double share, Color color)
    {
        FillRoundedSolid(g, r, r.Height / 2f, Track, Color.Transparent, 0f);
        if (share <= 0) return;
        FillRoundedSolid(g, new RectangleF(r.X, r.Y, Math.Max(r.Height, r.Width * (float)Math.Min(1, share)), r.Height), r.Height / 2f, color, Color.Transparent, 0f);
    }

    /// <summary>Bar for work without a known end. Paint it again every few frames.</summary>
    public static void Sweep(Graphics g, RectangleF r)
    {
        FillRoundedSolid(g, r, r.Height / 2f, Track, Color.Transparent, 0f);
        var seg = r.Width * 0.3f;
        var t = Environment.TickCount64 % 1300 / 1300f;
        var x = r.X - seg + (r.Width + seg) * (t * t * (3 - 2 * t));
        var state = g.Save();
        g.SetClip(r, CombineMode.Intersect);
        FillRoundedSolid(g, new RectangleF(x, r.Y, seg, r.Height), r.Height / 2f, AccentCyan, Color.Transparent, 0f);
        g.Restore(state);
    }

    // ---- small parts ----
    /// <summary>Filled tag, e.g. OFF-MAIN. Returns its right edge.</summary>
    public static float Tag(Graphics g, string text, float x, float y, float h, Color color, float s, bool alignRight = false)
    {
        var f = F(Face.Semi, SizeLabel, s);
        var w = TagWidth(g, text, s);
        var r = new RectangleF(alignRight ? x - w : x, y, w, h);
        FillRoundedSolid(g, r, 4f * s, Color.FromArgb(38, color), Color.Transparent, 0f);
        Text(g, text, f, color, r, StringAlignment.Center);
        return r.Right;
    }

    public static float TagWidth(Graphics g, string text, float s) => Width(g, text, F(Face.Semi, SizeLabel, s)) + 14f * s;

    /// <summary>Label above, value below: the building block of every stat strip.</summary>
    public static void Stat(Graphics g, string label, string value, Color color, RectangleF r, float s, float valuePx = 18f, StringAlignment align = StringAlignment.Near)
    {
        Text(g, label, F(Face.Semi, SizeLabel, s), TextDim, new RectangleF(r.X, r.Y, r.Width, 15f * s), align);
        Text(g, value, F(Face.DisplayBold, valuePx, s), color, new RectangleF(r.X, r.Y + 15f * s, r.Width, (valuePx + 6f) * s), align);
    }

    /// <summary>Habit row: what they do on the left, how often on the right.</summary>
    public static void HabitRow(Graphics g, string raw, RectangleF r, float s)
    {
        var (text, pct) = SplitHabit(raw);
        var dot = 5f * s;
        using (var b = new SolidBrush(AccentGold)) g.FillEllipse(b, r.X, r.Y + (r.Height - dot) / 2f, dot, dot);
        var f = F(Face.DisplayBold, 15f, s);
        var pw = pct == null ? 0 : Width(g, pct, f);
        if (pct != null) Text(g, pct, f, AccentGold, new RectangleF(r.Right - pw, r.Y, pw + 1, r.Height));
        Text(g, text, F(Face.Text, SizeBody, s), TextPrimary, new RectangleF(r.X + 14f * s, r.Y, r.Width - 14f * s - pw - 8f * s, r.Height));
    }

    /// <summary>"Jumps on landing 64%" gives ("Jumps on landing", "64%").</summary>
    public static (string Text, string? Pct) SplitHabit(string raw)
    {
        var t = FriendlyHabit(raw);
        var i = t.LastIndexOf(' ');
        return i > 0 && t.EndsWith('%') && i < t.Length - 2 && char.IsDigit(t[i + 1]) ? (t[..i], t[(i + 1)..]) : (t, null);
    }

    public static void DrawLegendAvatar(Graphics g, string? iconUrl, string? fallbackName, RectangleF rect, float radius, Color ring, float ringW, float s)
    {
        using var clip = RoundedRect(rect, radius);
        using (var fb = new SolidBrush(BgRaised)) g.FillPath(fb, clip);
        var img = PortraitCache.TryGetCached(iconUrl);
        if (img != null)
        {
            var state = g.Save();
            g.SetClip(clip, CombineMode.Intersect);
            g.DrawImage(img, rect);
            g.Restore(state);
        }
        else
        {
            var clean = string.Concat((fallbackName ?? "").Where(char.IsLetter));
            Text(g, clean.Length == 0 ? "?" : clean[..Math.Min(2, clean.Length)].ToUpperInvariant(), F(Face.DisplayBold, rect.Height * 0.4f / s, s), TextMuted, rect, StringAlignment.Center);
        }
        using var pen = new Pen(ring, ringW);
        g.DrawPath(pen, clip);
    }

    /// <summary>Picture inside a box, keeping its shape.</summary>
    public static void DrawIconFit(Graphics g, Image? img, RectangleF box)
    {
        if (img == null || box.Width <= 1 || box.Height <= 1) return;
        var ratio = Math.Min(box.Width / img.Width, box.Height / img.Height);
        var (w, h) = (img.Width * ratio, img.Height * ratio);
        g.DrawImage(img, new RectangleF(box.X + (box.Width - w) / 2f, box.Y + (box.Height - h) / 2f, w, h));
    }

    /// <summary>Draws the two weapons of a legend and returns the width used (0 when the legend is not known).</summary>
    public static float DrawWeapons(Graphics g, string? legend, float right, float centerY, float size, float s, bool alignRight = true)
    {
        var (a, b) = LegendWeapons.For(legend);
        if (a == null) return 0;
        var w = size * 2 + 3f * s;
        var x = alignRight ? right - w : right;
        DrawIconFit(g, AssetIcons.GetWeaponIcon(a), new RectangleF(x, centerY - size / 2f, size, size));
        DrawIconFit(g, AssetIcons.GetWeaponIcon(b), new RectangleF(x + size + 3f * s, centerY - size / 2f, size, size));
        return w;
    }

    /// <summary>A key as it looks on a keyboard, then what it does. "Alt+T" gives two keys. Returns the next x.</summary>
    public static float DrawKeycapHint(Graphics g, string keyText, string labelText, float x, float centerY, float s)
    {
        x = DrawKeys(g, keyText, x, centerY, 17f, s) + 6f * s;
        if (labelText.Length == 0) return x;
        var f = F(Face.Text, SizeSmall, s);
        var w = Width(g, labelText, f);
        Text(g, labelText, f, TextDim, new RectangleF(x, centerY - 10f * s, w + 2, 20f * s));
        return x + w + 14f * s;
    }

    public static float DrawKeys(Graphics g, string combo, float x, float centerY, float h, float s)
    {
        var f = F(Face.Semi, h * 0.62f, s);
        foreach (var key in combo.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var w = Math.Max(h * s, Width(g, key, f) + h * 0.62f * s);
            var r = new RectangleF(x, centerY - h * s / 2f, w, h * s);
            FillRoundedSolid(g, r, 4f * s, BgRaisedHover, Color.FromArgb(46, 255, 255, 255));
            Text(g, key, f, TextPrimary, r, StringAlignment.Center);
            x = r.Right + 4f * s;
        }
        return x;
    }

    // ---- meaning of colours ----
    public static Color WinrateColor(double wr) => wr >= 55 ? AccentGreen : wr >= 48 ? TextPrimary : AccentRed;

    public static Color ResultColor(bool? won) => won switch { true => AccentGreen, false => AccentRed, null => AccentCyan };

    /// <summary>Converts raw habit strings into crisp, 1-second-readable tactical phrasings.</summary>
    public static string FriendlyHabit(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        var t = raw.Trim();
        t = t.Replace("Dodges neutral", "Spot-dodges", StringComparison.OrdinalIgnoreCase);
        t = t.Replace("Dodged neutral", "Spot-dodged", StringComparison.OrdinalIgnoreCase);
        t = t.Replace("Spot-dodges out of hitstun", "Spot-dodges in hitstun", StringComparison.OrdinalIgnoreCase);
        t = t.Replace("Spot-dodged out of hitstun", "Spot-dodged in hitstun", StringComparison.OrdinalIgnoreCase);
        t = t.Replace("Dodges in out of hitstun", "Dodges inward in hitstun", StringComparison.OrdinalIgnoreCase);
        t = t.Replace("Dodges away out of hitstun", "Dodges away in hitstun", StringComparison.OrdinalIgnoreCase);
        t = t.Replace("Dodged away out of hitstun", "Dodged away in hitstun", StringComparison.OrdinalIgnoreCase);
        t = t.Replace("Dodged in out of hitstun", "Dodged inward in hitstun", StringComparison.OrdinalIgnoreCase);
        return t;
    }

    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);
}

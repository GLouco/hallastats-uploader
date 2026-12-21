using System.ComponentModel;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;

namespace HallaStatsUploader.Scout;

/// <summary>
/// Shared HallaStats Valhalla Midnight Navy overlay design system (100% native Win32/DWM + GDI+, 0 WebView2).
/// Mirrors hallastats.app's royal-navy surfaces (#0B1B3A -> #071229, cards #102854 / #0E234A, borders #1E448A),
/// subtle inner top highlight sheen, cyan/aqua/mint primary bevel buttons, and Windows 11 DWMWCP_ROUND corners.
/// </summary>
static class OverlayTheme
{
    const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    const int DWMWA_BORDER_COLOR = 34;
    const int DWMWCP_ROUND = 2;

    // HallaStats Royal-Navy surfaces (matching hallastats.app Valhalla Midnight Navy)
    public static readonly Color BgWindowTop = Color.FromArgb(11, 27, 58);      // #0B1B3A
    public static readonly Color BgWindow = Color.FromArgb(8, 20, 44);          // #08142C
    public static readonly Color BgWindowBot = Color.FromArgb(7, 18, 41);       // #071229
    public static readonly Color BgHeader = Color.FromArgb(8, 20, 48);          // #081430
    public static readonly Color BgCardTop = Color.FromArgb(18, 42, 86);        // #122A56
    public static readonly Color BgCardMid = Color.FromArgb(14, 35, 74);        // #0E234A
    public static readonly Color BgCardBot = Color.FromArgb(11, 28, 60);        // #0B1C3C
    public static readonly Color BgInset = Color.FromArgb(8, 21, 48);           // #081530
    public static readonly Color BorderSubtle = Color.FromArgb(30, 68, 138);    // #1E448A
    public static readonly Color BorderBright = Color.FromArgb(46, 98, 184);    // #2E62B8
    public static readonly Color InnerSheen = Color.FromArgb(42, 165, 215, 255);
    public static readonly Color InkShadow = Color.FromArgb(5, 13, 28);         // #050D1C

    // Typography colors
    public static readonly Color TextPrimary = Color.FromArgb(238, 245, 255);   // #EEF5FF
    public static readonly Color TextMuted = Color.FromArgb(159, 180, 212);     // #9FB4D4
    public static readonly Color TextDim = Color.FromArgb(115, 144, 186);       // #7390BA

    // Signature HallaStats Accents
    public static readonly Color AccentCyan = Color.FromArgb(34, 211, 238);     // #22D3EE
    public static readonly Color AccentAqua = Color.FromArgb(45, 212, 191);     // #2DD4BF
    public static readonly Color AccentGreen = Color.FromArgb(52, 211, 153);    // #34D399 (mint)
    public static readonly Color AccentGold = Color.FromArgb(255, 209, 102);    // #FFD166
    public static readonly Color AccentAmber = Color.FromArgb(251, 191, 36);    // #FBBF24
    public static readonly Color AccentRed = Color.FromArgb(251, 113, 133);     // #FB7185 (coral/bad)
    public static readonly Color AccentPurple = Color.FromArgb(192, 132, 252);  // #C084FC

    public static void ApplyRoundedWindow(IntPtr hwnd, Color? borderColor = null)
    {
        if (hwnd == IntPtr.Zero) return;
        try
        {
            var pref = DWMWCP_ROUND;
            DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref pref, sizeof(int));
            var c = borderColor ?? BorderBright;
            var colorRef = (c.B << 16) | (c.G << 8) | c.R;
            DwmSetWindowAttribute(hwnd, DWMWA_BORDER_COLOR, ref colorRef, sizeof(int));
        }
        catch { }
    }

    public static void FillWindowBackdrop(Graphics g, Rectangle bounds)
    {
        if (bounds.Width <= 0 || bounds.Height <= 0) return;
        using var bg = new LinearGradientBrush(bounds, BgWindowTop, BgWindowBot, LinearGradientMode.Vertical);
        g.FillRectangle(bg, bounds);
    }

    public static GraphicsPath RoundedRect(RectangleF r, float radius)
    {
        var clamped = Math.Max(0.5f, Math.Min(radius, Math.Min(r.Width, r.Height) / 2f));
        var d = clamped * 2f;
        var p = new GraphicsPath();
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    /// <summary>Draws a royal-navy gradient card with crisp #1E448A border and subtle inner top highlight sheen.</summary>
    public static void FillRoundedCard(Graphics g, RectangleF r, float radius, Color top, Color bot, Color border, float borderW = 1f)
    {
        using var path = RoundedRect(r, radius);
        using var bg = new LinearGradientBrush(r, top, bot, LinearGradientMode.Vertical);
        using var pen = new Pen(border, borderW);
        g.FillPath(bg, path);

        // Subtle inner top highlight matching hallastats.app cards
        var sheenInset = Math.Min(radius, r.Width / 4f);
        using var sheenPen = new Pen(InnerSheen, 1f);
        g.DrawLine(sheenPen, r.Left + sheenInset, r.Top + 1.2f, r.Right - sheenInset, r.Top + 1.2f);

        g.DrawPath(pen, path);
    }

    public static void FillRoundedSolid(Graphics g, RectangleF r, float radius, Color fill, Color border, float borderW = 1f)
    {
        using var path = RoundedRect(r, radius);
        using var b = new SolidBrush(fill);
        using var pen = new Pen(border, borderW);
        g.FillPath(b, path);
        g.DrawPath(pen, path);
    }

    public static void DrawCenteredText(Graphics g, string text, Font font, Color color, RectangleF rect)
    {
        using var b = new SolidBrush(color);
        using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap };
        g.DrawString(text, font, b, rect, sf);
    }

    public static void DrawLegendAvatar(Graphics g, string? iconUrl, string? fallbackName, RectangleF rect, float radius, Color ringTop, Color ringBot, float ringW, Font initialsFont)
    {
        using var clip = RoundedRect(rect, radius);
        var img = PortraitCache.TryGetCached(iconUrl);
        if (img != null)
        {
            g.SetClip(clip);
            g.DrawImage(img, rect);
            g.ResetClip();
        }
        else
        {
            using var fb = new LinearGradientBrush(rect, Color.FromArgb(24, 52, 102), Color.FromArgb(12, 28, 60), LinearGradientMode.Vertical);
            g.FillPath(fb, clip);
            var clean = string.Concat((fallbackName ?? "?").Where(char.IsLetter));
            var initials = (clean.Length >= 2 ? clean[..2] : clean.PadRight(2, '?')).ToUpperInvariant();
            DrawCenteredText(g, initials, initialsFont, AccentCyan, rect);
        }

        using var ringBrush = new LinearGradientBrush(rect, ringTop, ringBot, LinearGradientMode.ForwardDiagonal);
        using var pen = new Pen(ringBrush, ringW);
        g.DrawPath(pen, clip);
    }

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

/// <summary>
/// Custom anti-aliased rounded button matching HallaStats' signature cyan/mint bevel action buttons and royal-navy pills.
/// </summary>
sealed class RoundedButton : Control
{
    bool _hover;
    bool _pressed;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Color FillColor { get; set; } = OverlayTheme.BgCardMid;
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Color HoverFillColor { get; set; } = Color.FromArgb(22, 54, 112);
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Color BorderColor { get; set; } = OverlayTheme.BorderSubtle;
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Color HoverBorderColor { get; set; } = OverlayTheme.AccentCyan;
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public float CornerRadius { get; set; } = 9f;
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool PrimaryBevel { get; set; }

    public RoundedButton()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
        DoubleBuffered = true;
        BackColor = Color.Transparent;
        ForeColor = OverlayTheme.TextPrimary;
        Cursor = Cursors.Hand;
        Font = new Font("Segoe UI", 8.8f, FontStyle.Bold);
    }

    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _hover = true; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hover = false; _pressed = false; Invalidate(); }
    protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); if (e.Button == MouseButtons.Left) { _pressed = true; if (CanSelect) Select(); Invalidate(); } }
    protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); _pressed = false; Invalidate(); }
    protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Invalidate(); }
    protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

        var s = DeviceDpi > 0 ? DeviceDpi / 96f : 1f;
        var bevel = PrimaryBevel && Enabled ? 2.5f * s : 0f;
        var yOff = _pressed && PrimaryBevel ? 1.2f * s : 0f;
        var rect = new RectangleF(0.75f, 0.75f + yOff, Width - 1.5f, Height - 1.5f - bevel);

        if (bevel > 0f && !_pressed)
        {
            var shadowR = new RectangleF(rect.X, rect.Y + bevel, rect.Width, rect.Height);
            using var sp = OverlayTheme.RoundedRect(shadowR, CornerRadius * s);
            using var sb = new SolidBrush(OverlayTheme.InkShadow);
            g.FillPath(sb, sp);
        }

        var fill = !Enabled
            ? Color.FromArgb(120, FillColor)
            : _pressed
                ? ControlPaint.Dark(HoverFillColor, 0.08f)
                : _hover
                    ? HoverFillColor
                    : FillColor;
        var border = !Enabled ? OverlayTheme.BorderSubtle : _hover ? HoverBorderColor : BorderColor;

        if (PrimaryBevel && Enabled)
        {
            using var path = OverlayTheme.RoundedRect(rect, CornerRadius * s);
            var topCol = _hover ? Color.FromArgb(105, 238, 248) : fill;
            var botCol = _hover ? OverlayTheme.AccentAqua : ControlPaint.Dark(fill, 0.09f);
            using var grad = new LinearGradientBrush(rect, topCol, botCol, LinearGradientMode.Vertical);
            using var pen = new Pen(OverlayTheme.InkShadow, 1.2f);
            g.FillPath(grad, path);
            // Crisp top highlight gleam
            using var gleam = new Pen(Color.FromArgb(95, 255, 255, 255), 1f);
            g.DrawLine(gleam, rect.Left + 8f * s, rect.Top + 1.2f, rect.Right - 8f * s, rect.Top + 1.2f);
            g.DrawPath(pen, path);
        }
        else
        {
            OverlayTheme.FillRoundedSolid(g, rect, CornerRadius * s, fill, border, 1f);
        }

        OverlayTheme.DrawCenteredText(g, Text, Font, Enabled ? ForeColor : OverlayTheme.TextDim, rect);
    }
}

/// <summary>Rounded royal-navy search input box with cyan focus ring.</summary>
sealed class RoundedSearchBox : Panel
{
    readonly TextBox _tb;
    bool _focused;

    public TextBox InnerTextBox => _tb;

    public RoundedSearchBox(string placeholder)
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        DoubleBuffered = true;
        BackColor = OverlayTheme.BgWindow;
        Cursor = Cursors.IBeam;

        _tb = new TextBox
        {
            BorderStyle = BorderStyle.None,
            BackColor = OverlayTheme.BgInset,
            ForeColor = OverlayTheme.TextPrimary,
            PlaceholderText = placeholder,
            Font = new Font("Segoe UI", 9.6f),
        };
        _tb.GotFocus += (_, _) => { _focused = true; Invalidate(); };
        _tb.LostFocus += (_, _) => { _focused = false; Invalidate(); };
        Controls.Add(_tb);

        Click += (_, _) => _tb.Focus();
        Resize += (_, _) => PositionInner();
    }

    void PositionInner()
    {
        var s = DeviceDpi > 0 ? DeviceDpi / 96f : 1f;
        var padX = (int)Math.Round(11 * s);
        var tbH = _tb.PreferredHeight;
        _tb.Location = new Point(padX, Math.Max(4, (Height - tbH) / 2));
        _tb.Width = Math.Max(40, Width - padX * 2);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var s = DeviceDpi > 0 ? DeviceDpi / 96f : 1f;
        var r = new RectangleF(0.75f, 0.75f, Width - 1.5f, Height - 1.5f);
        OverlayTheme.FillRoundedSolid(
            g, r, 10f * s,
            OverlayTheme.BgInset,
            _focused ? OverlayTheme.AccentCyan : OverlayTheme.BorderSubtle,
            _focused ? 1.5f : 1f);
    }
}

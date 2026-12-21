using System.ComponentModel;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;

namespace HallaStatsUploader.Scout;

/// <summary>
/// Shared dark-glass rounded overlay primitives for HallaStats Desktop (100% native Win32/DWM + GDI+, 0 WebView2).
/// Applies Windows 11 rounded window corners (DWMWA_WINDOW_CORNER_PREFERENCE = DWMWCP_ROUND) safely on Win11 and no-ops on Win10.
/// </summary>
static class OverlayTheme
{
    const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    const int DWMWA_BORDER_COLOR = 34;
    const int DWMWCP_ROUND = 2;

    public static readonly Color BgWindow = Color.FromArgb(10, 16, 32);
    public static readonly Color BgHeader = Color.FromArgb(14, 23, 45);
    public static readonly Color BgCardTop = Color.FromArgb(19, 30, 56);
    public static readonly Color BgCardBot = Color.FromArgb(12, 20, 40);
    public static readonly Color BgInset = Color.FromArgb(10, 16, 33);
    public static readonly Color BorderSubtle = Color.FromArgb(40, 66, 112);
    public static readonly Color BorderBright = Color.FromArgb(58, 96, 156);
    public static readonly Color TextPrimary = Color.FromArgb(244, 248, 255);
    public static readonly Color TextMuted = Color.FromArgb(154, 174, 210);
    public static readonly Color TextDim = Color.FromArgb(118, 138, 176);

    public static readonly Color AccentCyan = Color.FromArgb(34, 211, 238);
    public static readonly Color AccentGreen = Color.FromArgb(52, 211, 153);
    public static readonly Color AccentAmber = Color.FromArgb(251, 191, 36);
    public static readonly Color AccentRed = Color.FromArgb(248, 113, 113);
    public static readonly Color AccentPurple = Color.FromArgb(192, 132, 252);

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

    public static void FillRoundedCard(Graphics g, RectangleF r, float radius, Color top, Color bot, Color border, float borderW = 1f)
    {
        using var path = RoundedRect(r, radius);
        using var bg = new LinearGradientBrush(r, top, bot, LinearGradientMode.Vertical);
        using var pen = new Pen(border, borderW);
        g.FillPath(bg, path);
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
            using var fb = new LinearGradientBrush(rect, Color.FromArgb(26, 44, 78), Color.FromArgb(14, 24, 48), LinearGradientMode.Vertical);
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

/// <summary>Custom anti-aliased rounded button with smooth hover/active styling (zero sharp WinForms FlatStyle edges).</summary>
sealed class RoundedButton : Control
{
    bool _hover;
    bool _pressed;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Color FillColor { get; set; } = Color.FromArgb(20, 34, 62);
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Color HoverFillColor { get; set; } = Color.FromArgb(30, 52, 92);
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Color BorderColor { get; set; } = OverlayTheme.BorderSubtle;
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Color HoverBorderColor { get; set; } = OverlayTheme.AccentCyan;
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public float CornerRadius { get; set; } = 8f;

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
        var rect = new RectangleF(0.75f, 0.75f, Width - 1.5f, Height - 1.5f);
        var fill = !Enabled
            ? Color.FromArgb(140, FillColor)
            : _pressed
                ? ControlPaint.Dark(HoverFillColor, 0.08f)
                : _hover
                    ? HoverFillColor
                    : FillColor;
        var border = !Enabled ? OverlayTheme.BorderSubtle : _hover ? HoverBorderColor : BorderColor;

        OverlayTheme.FillRoundedSolid(g, rect, CornerRadius * s, fill, border, 1f);
        OverlayTheme.DrawCenteredText(g, Text, Font, Enabled ? ForeColor : OverlayTheme.TextDim, rect);
    }
}

/// <summary>Rounded dark-glass search input box with cyan focus ring.</summary>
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
            BackColor = Color.FromArgb(15, 25, 48),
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
            g, r, 9f * s,
            Color.FromArgb(15, 25, 48),
            _focused ? OverlayTheme.AccentCyan : OverlayTheme.BorderSubtle,
            _focused ? 1.4f : 1f);
    }
}

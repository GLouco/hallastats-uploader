using System.ComponentModel;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;

namespace HallaStatsUploader.Scout;

/// <summary>
/// Razor-sharp tactical esports frosted-obsidian design system for HallaStats Desktop (100% native Win32/DWM + GDI+, 0 WebView2).
/// Layered obsidian-navy surfaces (#080C16 / #0D1322), 1px hairline rims (rgba 255,255,255,0.08),
/// clipped 2px top accent hairline gradients + faint ambient corner glows, flat tactical controls, and Win11 DWMWCP_ROUND.
/// </summary>
static class OverlayTheme
{
    const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    const int DWMWA_BORDER_COLOR = 34;
    const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    const int DWMWCP_ROUND = 2;

    // Frosted Obsidian Palette
    public static readonly Color BgWindowTop = Color.FromArgb(9, 13, 24);         // #090D18
    public static readonly Color BgWindow = Color.FromArgb(8, 12, 22);            // #080C16
    public static readonly Color BgWindowBot = Color.FromArgb(6, 9, 18);          // #060912
    public static readonly Color BgHeader = Color.FromArgb(10, 15, 27);           // #0A0F1B
    public static readonly Color BgCardTop = Color.FromArgb(15, 22, 38);          // #0F1626
    public static readonly Color BgCardMid = Color.FromArgb(12, 18, 32);          // #0C1220
    public static readonly Color BgCardBot = Color.FromArgb(10, 14, 26);          // #0A0E1A
    public static readonly Color BgInset = Color.FromArgb(9, 13, 24);             // #090D18

    // Subtle Hairline Rims & Dividers (no harsh nested box soup)
    public static readonly Color HairlineRim = Color.FromArgb(24, 255, 255, 255);     // rgba(255,255,255,0.09)
    public static readonly Color HairlineDivider = Color.FromArgb(18, 255, 255, 255); // rgba(255,255,255,0.07)
    public static readonly Color BorderSubtle = Color.FromArgb(28, 38, 60);           // #1C263C
    public static readonly Color BorderBright = Color.FromArgb(42, 58, 88);           // #2A3A58
    public static readonly Color InnerSheen = Color.FromArgb(26, 255, 255, 255);
    public static readonly Color InkShadow = Color.FromArgb(4, 7, 14);

    // Typography Colors
    public static readonly Color TextPrimary = Color.FromArgb(241, 245, 252);     // #F1F5FC
    public static readonly Color TextMuted = Color.FromArgb(148, 163, 190);       // #94A3BE
    public static readonly Color TextDim = Color.FromArgb(96, 112, 142);          // #60708E

    // Restrained Tactical Esports Accents
    public static readonly Color AccentCyan = Color.FromArgb(34, 211, 238);       // #22D3EE
    public static readonly Color AccentAqua = Color.FromArgb(45, 212, 191);       // #2DD4BF
    public static readonly Color AccentGreen = Color.FromArgb(52, 211, 153);      // #34D399 (Victory / Mint)
    public static readonly Color AccentGold = Color.FromArgb(245, 197, 84);       // #F5C554
    public static readonly Color AccentAmber = Color.FromArgb(245, 185, 66);      // #F5B942
    public static readonly Color AccentRed = Color.FromArgb(244, 96, 116);        // #F46074 (Defeat / Risk)
    public static readonly Color AccentPurple = Color.FromArgb(186, 134, 252);    // #BA86FC

    public static void ApplyRoundedWindow(IntPtr hwnd, Color? borderColor = null)
    {
        if (hwnd == IntPtr.Zero) return;
        try
        {
            var dark = 1;
            DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));
            var pref = DWMWCP_ROUND;
            DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref pref, sizeof(int));
            var c = borderColor ?? BorderSubtle;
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

    /// <summary>
    /// Draws a frosted obsidian glass card with a clipped 2px top hairline gradient (0% -> 65% transparent),
    /// faint ambient top-left corner glow, and crisp 1px subtle inner rim. Never clips thick borders on corners.
    /// </summary>
    public static void DrawObsidianCard(Graphics g, RectangleF r, float radius, Color accent, float glowAlpha = 26f)
    {
        using var path = RoundedRect(r, radius);
        using (var bg = new LinearGradientBrush(r, BgCardTop, BgCardBot, LinearGradientMode.Vertical))
            g.FillPath(bg, path);

        g.SetClip(path);

        // Faint ambient top-left corner glow
        var glowW = Math.Min(r.Width * 0.72f, 260f);
        var glowH = Math.Min(r.Height * 0.65f, 150f);
        var glowR = new RectangleF(r.X - glowW * 0.25f, r.Y - glowH * 0.35f, glowW, glowH);
        using (var gp = new GraphicsPath())
        {
            gp.AddEllipse(glowR);
            using var pgb = new PathGradientBrush(gp)
            {
                CenterColor = Color.FromArgb((int)Math.Clamp(glowAlpha, 0, 60), accent),
                SurroundColors = [Color.FromArgb(0, accent)],
            };
            g.FillPath(pgb, gp);
        }

        // Sleek 2px clipped top hairline gradient (accent -> transparent at 65% width)
        var lineW = Math.Max(40f, r.Width * 0.65f);
        var topLine = new RectangleF(r.X, r.Y, lineW, 2.2f);
        using (var topGrad = new LinearGradientBrush(topLine, Color.FromArgb(220, accent), Color.FromArgb(0, accent), LinearGradientMode.Horizontal))
            g.FillRectangle(topGrad, topLine);

        g.ResetClip();

        // Crisp 1px hairline rim
        using var rim = new Pen(HairlineRim, 1f);
        g.DrawPath(rim, path);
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
        if (borderW > 0f && border.A > 0) g.DrawPath(pen, path);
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
            using var fb = new LinearGradientBrush(rect, Color.FromArgb(22, 32, 54), Color.FromArgb(12, 18, 32), LinearGradientMode.Vertical);
            g.FillPath(fb, clip);
            var clean = string.Concat((fallbackName ?? "?").Where(char.IsLetter));
            var initials = (clean.Length >= 2 ? clean[..2] : clean.PadRight(2, '?')).ToUpperInvariant();
            DrawCenteredText(g, initials, initialsFont, AccentCyan, rect);
        }

        using var ringBrush = new LinearGradientBrush(rect, Color.FromArgb(200, ringTop), Color.FromArgb(120, ringBot), LinearGradientMode.ForwardDiagonal);
        using var pen = new Pen(ringBrush, ringW);
        g.DrawPath(pen, clip);
    }

    /// <summary>Draws an aspect-preserved embedded PNG icon (rank emblem or weapon) inside target box.</summary>
    public static void DrawIconFit(Graphics g, Image? img, RectangleF box)
    {
        if (img == null || box.Width <= 1 || box.Height <= 1) return;
        var ratio = Math.Min(box.Width / img.Width, box.Height / img.Height);
        var w = img.Width * ratio;
        var h = img.Height * ratio;
        var dst = new RectangleF(box.X + (box.Width - w) / 2f, box.Y + (box.Height - h) / 2f, w, h);
        g.DrawImage(img, dst);
    }

    /// <summary>Draws a compact keycap chip (e.g. [ESC] Hide) and returns next X position.</summary>
    public static float DrawKeycapHint(Graphics g, string keyText, string labelText, float x, float centerY, float s, Font keyFont, Font lblFont)
    {
        var kw = g.MeasureString(keyText, keyFont).Width + 9f * s;
        var kh = 15.5f * s;
        var kr = new RectangleF(x, centerY - kh / 2f, kw, kh);
        FillRoundedSolid(g, kr, 4f * s, Color.FromArgb(20, 255, 255, 255), Color.FromArgb(36, 255, 255, 255), 1f);
        DrawCenteredText(g, keyText, keyFont, TextPrimary, kr);

        var lx = kr.Right + 4.5f * s;
        var lw = g.MeasureString(labelText, lblFont).Width;
        using var lb = new SolidBrush(TextDim);
        using var sf = new StringFormat { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap };
        g.DrawString(labelText, lblFont, lb, new RectangleF(lx, centerY - kh / 2f, lw + 4f * s, kh), sf);
        return lx + lw + 10f * s;
    }

    /// <summary>Draws a tiny muted green-dot EAC-SAFE pill aligned to the right edge.</summary>
    public static void DrawEacSafePill(Graphics g, float right, float centerY, float s, Font font)
    {
        var txt = "EAC-SAFE";
        var tw = g.MeasureString(txt, font).Width;
        var dot = 5f * s;
        var pillW = dot + 5f * s + tw + 12f * s;
        var pillH = 16f * s;
        var pr = new RectangleF(right - pillW, centerY - pillH / 2f, pillW, pillH);
        FillRoundedSolid(g, pr, pillH / 2f, Color.FromArgb(18, AccentGreen), Color.FromArgb(52, AccentGreen), 1f);
        using (var db = new SolidBrush(AccentGreen))
            g.FillEllipse(db, pr.X + 6f * s, centerY - dot / 2f, dot, dot);
        using (var tb = new SolidBrush(Color.FromArgb(190, AccentGreen)))
        using (var sf = new StringFormat { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap })
            g.DrawString(txt, font, tb, new RectangleF(pr.X + 6f * s + dot + 4f * s, pr.Y, tw + 4f * s, pr.Height), sf);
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
/// Flat tactical esports button & underline tab indicator (zero puffy Web-2.0 plastic bevels).
/// </summary>
sealed class RoundedButton : Control
{
    bool _hover;
    bool _pressed;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Color FillColor { get; set; } = Color.FromArgb(14, 255, 255, 255);
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Color HoverFillColor { get; set; } = Color.FromArgb(26, 255, 255, 255);
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Color BorderColor { get; set; } = OverlayTheme.HairlineRim;
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Color HoverBorderColor { get; set; } = Color.FromArgb(120, OverlayTheme.AccentCyan);
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public float CornerRadius { get; set; } = 7f;
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool IsTab { get; set; }
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool IsActiveTab { get; set; }
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool IsPrimary { get; set; }

    public RoundedButton()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
        DoubleBuffered = true;
        BackColor = Color.Transparent;
        ForeColor = OverlayTheme.TextPrimary;
        Cursor = Cursors.Hand;
        Font = new Font("Segoe UI", 8.5f, FontStyle.Bold);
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
        var rect = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);

        if (IsTab)
        {
            if (_hover && !IsActiveTab)
                OverlayTheme.FillRoundedSolid(g, new RectangleF(rect.X, rect.Y + 2f * s, rect.Width, rect.Height - 6f * s), 6f * s, Color.FromArgb(14, 255, 255, 255), Color.Transparent, 0f);

            var fg = IsActiveTab ? OverlayTheme.TextPrimary : _hover ? Color.FromArgb(215, 226, 244) : OverlayTheme.TextMuted;
            OverlayTheme.DrawCenteredText(g, Text, Font, fg, new RectangleF(rect.X, rect.Y, rect.Width, rect.Height - 2f * s));

            if (IsActiveTab)
            {
                var indW = Math.Max(24f * s, rect.Width - 14f * s);
                var indR = new RectangleF(rect.X + (rect.Width - indW) / 2f, rect.Bottom - 2.4f * s, indW, 2.4f * s);
                using var ip = OverlayTheme.RoundedRect(indR, 1.2f * s);
                using var ib = new SolidBrush(OverlayTheme.AccentCyan);
                g.FillPath(ib, ip);
            }
            return;
        }

        if (IsPrimary)
        {
            var pFill = !Enabled
                ? Color.FromArgb(45, OverlayTheme.AccentCyan)
                : _pressed
                    ? Color.FromArgb(22, 180, 206)
                    : _hover
                        ? Color.FromArgb(80, 228, 246)
                        : OverlayTheme.AccentCyan;
            OverlayTheme.FillRoundedSolid(g, rect, CornerRadius * s, pFill, Color.Transparent, 0f);
            OverlayTheme.DrawCenteredText(g, Text, Font, Enabled ? Color.FromArgb(6, 14, 24) : OverlayTheme.TextDim, rect);
            return;
        }

        var fill = !Enabled ? Color.FromArgb(8, 255, 255, 255) : _pressed ? Color.FromArgb(32, 255, 255, 255) : _hover ? HoverFillColor : FillColor;
        var border = !Enabled ? OverlayTheme.HairlineDivider : _hover ? HoverBorderColor : BorderColor;
        OverlayTheme.FillRoundedSolid(g, rect, CornerRadius * s, fill, border, 1f);
        OverlayTheme.DrawCenteredText(g, Text, Font, Enabled ? ForeColor : OverlayTheme.TextDim, rect);
    }
}

/// <summary>Flat frosted-obsidian search input with subtle hairline rim and crisp cyan focus ring.</summary>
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
            BackColor = OverlayTheme.BgCardMid,
            ForeColor = OverlayTheme.TextPrimary,
            PlaceholderText = placeholder,
            Font = new Font("Segoe UI", 9.3f),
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
        var padX = (int)Math.Round(10 * s);
        var tbH = _tb.PreferredHeight;
        _tb.Location = new Point(padX, Math.Max(4, (Height - tbH) / 2));
        _tb.Width = Math.Max(40, Width - padX * 2);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var s = DeviceDpi > 0 ? DeviceDpi / 96f : 1f;
        var r = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
        OverlayTheme.FillRoundedSolid(
            g, r, 7.5f * s,
            OverlayTheme.BgCardMid,
            _focused ? Color.FromArgb(190, OverlayTheme.AccentCyan) : OverlayTheme.HairlineRim,
            _focused ? 1.2f : 1f);
    }
}

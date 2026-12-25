using System.ComponentModel;
using System.Runtime.InteropServices;
using HallaStatsUploader.Scout;

namespace HallaStatsUploader;

/// <summary>A control whose height follows from its width (cards in a <see cref="DarkScrollPanel"/>).</summary>
interface IReflow { void ReflowWidth(int newWidth); }

/// <summary>Flat button, primary button or underlined tab. A real <see cref="Button"/>: keyboard, screen readers and DialogResult work as usual.</summary>
sealed class RoundedButton : Button
{
    bool _hover, _down;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)] public bool IsTab { get; set; }
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)] public bool IsPrimary { get; set; }
    /// <summary>No fill until the mouse is over it.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)] public bool IsQuiet { get; set; }
    /// <summary>Glyph buttons (close, reload) use a larger size.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)] public float TextPx { get; set; } = OverlayTheme.SizeSmall;
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool IsActiveTab { get => _active; set { _active = value; AccessibleDescription = value ? "Selected tab" : null; Invalidate(); } }
    bool _active;

    public RoundedButton()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
        SetStyle(ControlStyles.Opaque, false);
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        BackColor = Color.Transparent;
        UseMnemonic = false;
        Cursor = Cursors.Hand;
    }

    /// <summary>Width that fits the text plus even padding, at the given height (logical px).</summary>
    public void SizeToText(float s, float height, float minWidth = 0)
    {
        var w = OverlayTheme.Width(OverlayTheme.MeasureGraphics, Text, OverlayTheme.F(Face.Semi, TextPx, s)) + (IsTab ? 20 : 26) * s;
        Size = new Size((int)Math.Ceiling(Math.Max(w, minWidth * s)), (int)Math.Round(height * s));
    }

    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _hover = true; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hover = _down = false; Invalidate(); }
    protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); _down = e.Button == MouseButtons.Left; Invalidate(); }
    protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); _down = false; Invalidate(); }
    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        OverlayTheme.Prepare(g);
        var s = OverlayTheme.Scale(this);
        var r = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
        var font = OverlayTheme.F(Face.Semi, TextPx, s);
        var radius = OverlayTheme.RadiusControl * s;
        var hover = _hover && Enabled;

        if (IsTab)
        {
            OverlayTheme.Text(g, Text, font, _active || hover ? OverlayTheme.TextPrimary : OverlayTheme.TextDim, r, StringAlignment.Center);
            if (_active) OverlayTheme.FillRoundedSolid(g, new RectangleF(10 * s, Height - 3 * s, Width - 20 * s, 3 * s), 1.5f * s, OverlayTheme.AccentCyan, Color.Transparent, 0);
        }
        else if (IsPrimary)
        {
            var c = !Enabled ? Color.FromArgb(38, 72, 88) : _down ? Color.FromArgb(28, 178, 204) : hover ? Color.FromArgb(104, 228, 250) : OverlayTheme.AccentCyan;
            OverlayTheme.FillRoundedSolid(g, r, radius, c, Color.Transparent, 0);
            OverlayTheme.Text(g, Text, font, Enabled ? OverlayTheme.OnAccent : OverlayTheme.TextDim, r, StringAlignment.Center);
        }
        else
        {
            if (!IsQuiet || hover || _down)
                OverlayTheme.FillRoundedSolid(g, r, radius, _down ? OverlayTheme.BgCardTop : hover ? OverlayTheme.BgRaisedHover : OverlayTheme.BgRaised,
                    IsQuiet ? Color.Transparent : OverlayTheme.HairlineDivider);
            OverlayTheme.Text(g, Text, font, !Enabled ? Color.FromArgb(96, 108, 130) : hover ? OverlayTheme.TextPrimary : OverlayTheme.TextMuted, r, StringAlignment.Center);
        }
        if (Focused && ShowFocusCues) Focus(g, r, radius, s, IsPrimary);
    }

    /// <summary>The ring that shows where the keyboard is.</summary>
    public static void Focus(Graphics g, RectangleF r, float radius, float s, bool onAccent = false)
    {
        using var p = OverlayTheme.RoundedRect(new RectangleF(r.X + s, r.Y + s, r.Width - 2 * s, r.Height - 2 * s), radius - s);
        using var pen = new Pen(onAccent ? OverlayTheme.OnAccent : OverlayTheme.AccentCyan, 1.6f * s);
        g.DrawPath(pen, p);
    }
}

/// <summary>A setting that is on or off: title, a line of explanation and a switch. Space toggles it, screen readers see a check box.</summary>
sealed class ToggleRow : CheckBox
{
    readonly string _detail;
    bool _hover;

    public ToggleRow(string title, string detail, bool on)
    {
        (Text, _detail, Checked, AccessibleDescription) = (title, detail, on, detail);
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
        SetStyle(ControlStyles.Opaque, false);
        AutoSize = false;
        UseMnemonic = false;
        BackColor = Color.Transparent;
        Cursor = Cursors.Hand;
    }

    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _hover = true; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hover = false; Invalidate(); }
    protected override void OnCheckedChanged(EventArgs e) { base.OnCheckedChanged(e); Invalidate(); }
    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        OverlayTheme.Prepare(g);
        var s = OverlayTheme.Scale(this);
        var (tw, th) = (36f * s, 20f * s);
        var track = new RectangleF(Width - tw - 1, (Height - th) / 2f, tw, th);
        OverlayTheme.FillRoundedSolid(g, track, th / 2f,
            Checked ? (_hover ? Color.FromArgb(104, 228, 250) : OverlayTheme.AccentCyan) : (_hover ? OverlayTheme.BgRaisedHover : OverlayTheme.BgRaised),
            Checked ? Color.Transparent : OverlayTheme.BorderBright);
        var k = 14f * s;
        using (var b = new SolidBrush(Checked ? OverlayTheme.OnAccent : OverlayTheme.TextMuted))
            g.FillEllipse(b, Checked ? track.Right - k - 3f * s : track.X + 3f * s, track.Y + (th - k) / 2f, k, k);
        if (Focused && ShowFocusCues)
        {
            using var p = OverlayTheme.RoundedRect(new RectangleF(track.X - 3f * s, track.Y - 3f * s, tw + 3.5f * s, th + 6f * s), th / 2f + 3f * s);
            using var pen = new Pen(OverlayTheme.TextPrimary, 1.5f * s);
            g.DrawPath(pen, p);
        }

        OverlayTheme.RowText(g, Text, _detail, track.X - 16f * s, Height, s);
    }
}

/// <summary>Dark text input with a focus ring. The text box inside is the native one, so editing, IME and paste are untouched.</summary>
sealed class TextField : Panel
{
    public TextBox Box { get; }

    public TextField(string placeholder)
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Color.Transparent;
        Cursor = Cursors.IBeam;
        TabStop = false;
        Box = new TextBox { BorderStyle = BorderStyle.None, AutoSize = false, BackColor = OverlayTheme.BgInset, ForeColor = OverlayTheme.TextPrimary, PlaceholderText = placeholder };
        Box.GotFocus += (_, _) => Invalidate();
        Box.LostFocus += (_, _) => Invalidate();
        Controls.Add(Box);
        Click += (_, _) => Box.Focus();
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        if (Box == null) return;
        var s = OverlayTheme.Scale(this);
        var font = OverlayTheme.F(Face.Text, OverlayTheme.SizeBody, s);
        if (Box.Font != font) Box.Font = font;
        var pad = (int)(11 * s);
        var h = font.Height + 2; // the automatic height is too low for letters like g and y at larger scales
        Box.SetBounds(pad, (Height - h) / 2, Math.Max(20, Width - pad * 2), h);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        OverlayTheme.Prepare(e.Graphics);
        var s = OverlayTheme.Scale(this);
        OverlayTheme.FillRoundedSolid(e.Graphics, new RectangleF(0.75f, 0.75f, Width - 1.5f, Height - 1.5f), OverlayTheme.RadiusControl * s,
            OverlayTheme.BgInset, Box.Focused ? OverlayTheme.AccentCyan : OverlayTheme.BorderSubtle, Box.Focused ? 1.5f : 1f);
    }
}

/// <summary>Shows a hotkey as keys; while it has the focus, the next combination becomes the hotkey. Backspace or Delete turns it off.</summary>
sealed class HotkeyField : Control
{
    bool _hover;

    public HotkeyField(string name, string value)
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable | ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Color.Transparent;
        TabStop = true;
        Cursor = Cursors.Hand;
        AccessibleRole = AccessibleRole.HotkeyField;
        _name = name;
        Text = value;
        Describe();
    }

    readonly string _name;

    /// <summary>The hotkey, for example "Alt+T". Empty means it is off.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string Value { get => Text; set => Text = value; }

    void Describe() => AccessibleName = $"{_name}: {(Text.Length == 0 ? "off" : Text)}";

    protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); Describe(); Invalidate(); }
    protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); Select(); }
    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _hover = true; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hover = false; Invalidate(); }
    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        e.SuppressKeyPress = e.Handled = true;
        if (e.KeyCode is Keys.Back or Keys.Delete) { Value = ""; return; }
        var formatted = HotkeyManager.FormatKeys(e.KeyData);
        if (formatted.Length > 0) Value = formatted;
    }

    // Alt+letter must reach OnKeyDown and not ring the menu bell
    protected override bool ProcessMnemonic(char charCode) => Focused;

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        OverlayTheme.Prepare(g);
        var s = OverlayTheme.Scale(this);
        OverlayTheme.FillRoundedSolid(g, new RectangleF(0.75f, 0.75f, Width - 1.5f, Height - 1.5f), OverlayTheme.RadiusControl * s,
            OverlayTheme.BgInset, Focused ? OverlayTheme.AccentCyan : _hover ? OverlayTheme.BorderBright : OverlayTheme.BorderSubtle, Focused ? 1.5f : 1f);
        var x = 10f * s;
        var small = OverlayTheme.F(Face.Text, OverlayTheme.SizeSmall, s);
        if (Text.Length > 0) x = OverlayTheme.DrawKeys(g, Text, x, Height / 2f, 19f, s) + 6f * s;
        if (Focused) OverlayTheme.Text(g, "Press keys", small, OverlayTheme.AccentCyan, new RectangleF(x, 0, Width - x - 8f * s, Height));
        else if (Text.Length == 0) OverlayTheme.Text(g, "Off", small, OverlayTheme.TextDim, new RectangleF(x, 0, Width - x - 8f * s, Height));
    }
}

/// <summary>A small whole number with minus and plus. Arrow keys and typing digits work too.</summary>
sealed class NumberStepper : Control
{
    readonly int _min, _max;
    readonly string _unit;
    int _value, _hover;
    bool _typing;

    public NumberStepper(string name, int min, int max, int value, string unit)
    {
        (_min, _max, _unit, _value) = (min, max, unit, Math.Clamp(value, min, max));
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable | ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Color.Transparent;
        TabStop = true;
        AccessibleRole = AccessibleRole.SpinButton;
        AccessibleName = name;
        AccessibleDescription = $"{_value} {_unit}";
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int Value
    {
        get => _value;
        set { _value = Math.Clamp(value, _min, _max); AccessibleDescription = $"{_value} {_unit}"; Invalidate(); }
    }

    int Side(Point p) => p.X < Height ? -1 : p.X > Width - Height ? 1 : 0;

    protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); if (_hover != Side(e.Location)) { _hover = Side(e.Location); Cursor = _hover == 0 ? Cursors.Default : Cursors.Hand; Invalidate(); } }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hover = 0; Invalidate(); }
    protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); Select(); _typing = false; if (e.Button == MouseButtons.Left) Value += Side(e.Location); }
    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); _typing = false; Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
    protected override bool IsInputKey(Keys k) => k is Keys.Up or Keys.Down or Keys.Left or Keys.Right || base.IsInputKey(k);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode is Keys.Up or Keys.Right) { Value++; _typing = false; }
        else if (e.KeyCode is Keys.Down or Keys.Left) { Value--; _typing = false; }
        else if (e.KeyCode == Keys.Home) Value = _min;
        else if (e.KeyCode == Keys.End) Value = _max;
    }

    protected override void OnKeyPress(KeyPressEventArgs e)
    {
        base.OnKeyPress(e);
        if (!char.IsAsciiDigit(e.KeyChar)) return;
        var d = e.KeyChar - '0';
        var next = _typing ? _value * 10 + d : d;
        if (next > _max) next = d;
        if (next < _min) return;
        Value = next;
        _typing = true;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        OverlayTheme.Prepare(g);
        var s = OverlayTheme.Scale(this);
        OverlayTheme.FillRoundedSolid(g, new RectangleF(0.75f, 0.75f, Width - 1.5f, Height - 1.5f), OverlayTheme.RadiusControl * s,
            OverlayTheme.BgInset, Focused ? OverlayTheme.AccentCyan : OverlayTheme.BorderSubtle, Focused ? 1.5f : 1f);
        var f = OverlayTheme.F(Face.Semi, 16f, s);
        OverlayTheme.Text(g, "−", f, _value == _min ? OverlayTheme.BorderBright : _hover < 0 ? OverlayTheme.AccentCyan : OverlayTheme.TextMuted, new RectangleF(0, 0, Height, Height), StringAlignment.Center);
        OverlayTheme.Text(g, "+", f, _value == _max ? OverlayTheme.BorderBright : _hover > 0 ? OverlayTheme.AccentCyan : OverlayTheme.TextMuted, new RectangleF(Width - Height, 0, Height, Height), StringAlignment.Center);
        OverlayTheme.Text(g, $"{_value} {_unit}", OverlayTheme.F(Face.Semi, OverlayTheme.SizeBody, s), OverlayTheme.TextPrimary, new RectangleF(Height, 0, Width - Height * 2, Height), StringAlignment.Center);
    }
}

/// <summary>
/// Vertical list with a dark scrollbar: drag the thumb, click the track to jump a page, or use the wheel.
/// The bar only takes room when there is something to scroll.
/// </summary>
class DarkScrollPanel : Panel
{
    readonly Panel _inner;
    int _scrollY, _totalH, _dragFrom, _dragScroll;
    bool _dragging, _hover;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)] public int ItemGap { get; set; } = 10;
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)] public int TopPadding { get; set; }
    public int TotalContentHeight => _totalH;
    public int ScrollOffset => _scrollY;
    public int MaxScroll => Math.Max(0, _totalH - ClientSize.Height);

    public DarkScrollPanel()
    {
        AutoScroll = false;
        DoubleBuffered = true;
        BackColor = OverlayTheme.BgWindow;
        _inner = new BufferedPanel { BackColor = OverlayTheme.BgWindow };
        Controls.Add(_inner);
    }

    float S => OverlayTheme.Scale(this);
    int BarWidth => (int)Math.Round(14 * S);

    protected override void OnResize(EventArgs e) { base.OnResize(e); ReflowChildren(); }

    public void SetItems(IReadOnlyList<Control> items)
    {
        _scrollY = 0;
        _inner.SuspendLayout();
        while (_inner.Controls.Count > 0) _inner.Controls[0].Dispose();
        foreach (var c in items) _inner.Controls.Add(c);
        _inner.ResumeLayout();
        ReflowChildren();
    }

    public void ReflowChildren()
    {
        if (_inner == null || ClientSize.Width <= 0) return;
        Lay(ClientSize.Width);
        if (MaxScroll > 0) Lay(ClientSize.Width - BarWidth);
        ScrollTo(_scrollY);
    }

    void Lay(int width)
    {
        var y = TopPadding;
        foreach (Control c in _inner.Controls)
        {
            if (c is IReflow r) r.ReflowWidth(width);
            else c.Width = width;
            c.Location = new Point(0, y);
            y += c.Height + ItemGap;
        }
        _totalH = _inner.Controls.Count > 0 ? y - ItemGap : 0;
        _inner.Size = new Size(width, Math.Max(_totalH, ClientSize.Height));
    }

    public void ScrollTo(int y)
    {
        _scrollY = Math.Clamp(y, 0, MaxScroll);
        _inner.Top = -_scrollY;
        Invalidate();
    }

    /// <summary>Brings a control that got the keyboard focus into view.</summary>
    public void Reveal(Control c)
    {
        var top = _inner.PointToClient(c.PointToScreen(Point.Empty)).Y;
        var margin = (int)(16 * S);
        if (top - margin < _scrollY) ScrollTo(top - margin);
        else if (top + c.Height + margin > _scrollY + ClientSize.Height) ScrollTo(top + c.Height + margin - ClientSize.Height);
    }

    // The wheel message of a child climbs to its parents by itself, so one notch arrives here once
    protected override void OnMouseWheel(MouseEventArgs e)
    {
        if (e is HandledMouseEventArgs h) h.Handled = true;
        if (MaxScroll > 0) ScrollTo(_scrollY - (int)(e.Delta / 2f * S));
    }

    Rectangle Thumb()
    {
        var track = ClientSize.Height - 4;
        var h = Math.Max((int)(32 * S), (int)(track * (ClientSize.Height / (double)Math.Max(1, _totalH))));
        return new Rectangle(ClientSize.Width - BarWidth, 2 + (int)((track - h) * (_scrollY / (double)Math.Max(1, MaxScroll))), BarWidth, h);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left || MaxScroll <= 0 || e.X < ClientSize.Width - BarWidth) return;
        var t = Thumb();
        if (t.Contains(e.Location)) (_dragging, _dragFrom, _dragScroll) = (true, e.Y, _scrollY);
        else ScrollTo(_scrollY + (e.Y < t.Top ? -1 : 1) * (int)(ClientSize.Height * 0.9));
        Invalidate();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_dragging)
        {
            var room = ClientSize.Height - 4 - Thumb().Height;
            if (room > 0) ScrollTo(_dragScroll + (int)Math.Round((e.Y - _dragFrom) * (MaxScroll / (double)room)));
            return;
        }
        var over = MaxScroll > 0 && e.X >= ClientSize.Width - BarWidth;
        if (over != _hover) { _hover = over; Invalidate(); }
    }

    protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); _dragging = false; Invalidate(); }
    protected override void OnMouseCaptureChanged(EventArgs e) { base.OnMouseCaptureChanged(e); if (!Capture) _dragging = false; }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); if (!_dragging) { _hover = false; Invalidate(); } }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (MaxScroll <= 0) return;
        OverlayTheme.Prepare(e.Graphics);
        var active = _hover || _dragging;
        var w = (active ? 7f : 4f) * S;
        var t = Thumb();
        OverlayTheme.FillRoundedSolid(e.Graphics, new RectangleF(ClientSize.Width - w - 1, t.Y, w, t.Height), w / 2f,
            _dragging ? OverlayTheme.AccentCyan : active ? OverlayTheme.TextDim : OverlayTheme.BorderBright, Color.Transparent, 0);
    }
}

class BufferedPanel : Panel
{
    public BufferedPanel()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
    }
}

/// <summary>
/// Branded screen behind the web view: shown while WebView2 starts and the first page loads, and when either fails. Then it says what is wrong
/// and offers to try again.
/// </summary>
sealed class SplashPanel : BufferedPanel
{
    static readonly Image? Logo = LoadLogo();
    readonly System.Windows.Forms.Timer _tick = new() { Interval = 30 };
    readonly RoundedButton _retry;
    string _title = "", _text = "";
    bool _failed;

    public SplashPanel(Action onRetry)
    {
        BackColor = OverlayTheme.BgWindow;
        Dock = DockStyle.Fill;
        AccessibleRole = AccessibleRole.StaticText;
        _retry = new RoundedButton { Text = "Try again", IsPrimary = true, Visible = false };
        _retry.Click += (_, _) => onRetry();
        Controls.Add(_retry);
        _tick.Tick += (_, _) => { if (Visible && !_failed) Invalidate(BarArea()); else _tick.Stop(); };
    }

    public bool Failed => _failed;

    static Image? LoadLogo()
    {
        try
        {
            using var s = typeof(SplashPanel).Assembly.GetManifestResourceStream("app.ico");
            if (s == null) return null;
            using var ico = new Icon(s, 256, 256);
            return ico.ToBitmap();
        }
        catch { return null; }
    }

    public void ShowLoading(string text) => Set("HALLASTATS", text, false);
    public void ShowProblem(string title, string text) => Set(title, text, true);

    void Set(string title, string text, bool failed)
    {
        (_title, _text, _failed) = (title, text, failed);
        AccessibleName = $"{title}. {text}";
        _retry.Visible = failed;
        Visible = true;
        PerformLayout();
        Invalidate();
        if (!failed) _tick.Start();
    }

    protected override void OnVisibleChanged(EventArgs e) { base.OnVisibleChanged(e); if (Visible && !_failed && _title.Length > 0) _tick.Start(); }

    float S => OverlayTheme.Scale(this);
    float Top0 => Height / 2f - 104f * S;
    Rectangle BarArea() => Rectangle.Ceiling(new RectangleF(Width / 2f - 90f * S, Top0 + 168f * S, 180f * S, 6f * S));

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        if (_retry == null) return;
        _retry.SizeToText(S, 34, 110);
        _retry.Location = new Point((Width - _retry.Width) / 2, (int)(Top0 + 196f * S));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        OverlayTheme.Prepare(g);
        var logo = new RectangleF(Width / 2f - 44f * S, Top0, 88f * S, 88f * S);
        OverlayTheme.DrawIconFit(g, Logo, logo);
        OverlayTheme.Text(g, _title, OverlayTheme.F(Face.DisplayBold, 24f, S), OverlayTheme.TextPrimary, new RectangleF(20, Top0 + 100f * S, Width - 40, 32f * S), StringAlignment.Center);
        var w = Math.Min(Width - 40f, 460f * S);
        OverlayTheme.Paragraph(g, _text, OverlayTheme.F(Face.Text, OverlayTheme.SizeBody, S), OverlayTheme.TextMuted, new RectangleF((Width - w) / 2f, Top0 + 136f * S, w, 58f * S), StringAlignment.Center);
        if (_failed) return;

        var bar = BarArea();
        OverlayTheme.Sweep(g, new RectangleF(bar.X, bar.Y + 1, bar.Width, 3f * S));
    }

    protected override void Dispose(bool disposing) { if (disposing) _tick.Dispose(); base.Dispose(disposing); }
}

/// <summary>
/// Fades a click-through overlay in and out with the window's own opacity. The window is never activated. Hiding at once is always possible,
/// and showing during a fade-out carries on from the opacity it had.
/// </summary>
sealed class OverlayFader : IDisposable
{
    const int InMs = 150, OutMs = 180;
    const int SW_SHOWNOACTIVATE = 4;
    const uint SWP_NOSIZE = 1, SWP_NOMOVE = 2, SWP_NOACTIVATE = 0x10;
    static readonly IntPtr HWND_TOPMOST = -1;

    readonly Form _form;
    readonly double _target;
    readonly System.Windows.Forms.Timer _timer = new() { Interval = 15 };
    double _from, _to;
    long _start;

    /// <summary>Shown and not on its way out.</summary>
    public bool IsShown => _form is { IsDisposed: false, Visible: true } && !FadingOut;
    public bool FadingOut { get; private set; }

    /// <param name="target">Below 1, so the window stays layered: that is what makes it click-through.</param>
    public OverlayFader(Form form, double target)
    {
        (_form, _target) = (form, target);
        _form.Opacity = 0;
        _timer.Tick += (_, _) => Step();
    }

    public void Show()
    {
        if (_form.IsDisposed) return;
        FadingOut = false;
        if (!_form.Visible)
        {
            _form.Opacity = 0;
            ShowWindow(_form.Handle, SW_SHOWNOACTIVATE);
            _form.Update(); // paint first: a slow first paint would otherwise eat the fade
        }
        SetWindowPos(_form.Handle, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOSIZE | SWP_NOMOVE | SWP_NOACTIVATE);
        Animate(_target);
    }

    public void FadeOut()
    {
        if (!IsShown) return;
        FadingOut = true;
        Animate(0);
    }

    public void HideNow()
    {
        _timer.Stop();
        FadingOut = false;
        if (_form is { IsDisposed: false, Visible: true }) _form.Hide();
    }

    void Animate(double to)
    {
        (_from, _to, _start) = (_form.Opacity, to, Environment.TickCount64);
        if (!SystemInformation.UIEffectsEnabled || Math.Abs(_from - to) < 0.005) _start -= 10_000;
        Step();
        if (_form.Opacity != to || FadingOut) _timer.Start();
    }

    void Step()
    {
        if (_form.IsDisposed) { _timer.Stop(); return; }
        var t = Math.Clamp((Environment.TickCount64 - _start) / (double)(FadingOut ? OutMs : InMs), 0, 1);
        var eased = 1 - (1 - t) * (1 - t);
        _form.Opacity = t >= 1 ? _to : _from + (_to - _from) * eased;
        if (t < 1) return;
        _timer.Stop();
        if (FadingOut) HideNow();
    }

    public void Dispose() { _timer.Stop(); _timer.Dispose(); }

    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
}

/// <summary>Base of the passive in-game windows: borderless, on top, click-through, and never focused.</summary>
abstract class PassiveOverlayWindow : Form
{
    const int WS_EX_TOPMOST = 0x8, WS_EX_TRANSPARENT = 0x20, WS_EX_TOOLWINDOW = 0x80, WS_EX_LAYERED = 0x80000, WS_EX_NOACTIVATE = 0x08000000;
    const int WM_MOUSEACTIVATE = 0x21, MA_NOACTIVATE = 3;
    bool _allowClose;

    public OverlayFader Fader { get; }

    protected PassiveOverlayWindow(string title)
    {
        Text = title;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        // On top through the window style: Form.TopMost would activate the window
        ShowInTaskbar = false;
        DoubleBuffered = true;
        ResizeRedraw = true;
        BackColor = OverlayTheme.BgWindow;
        Fader = new OverlayFader(this, 0.97);
        FormClosing += (_, e) =>
        {
            if (_allowClose || e.CloseReason != CloseReason.UserClosing) return;
            e.Cancel = true;
            Fader.HideNow();
        };
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= WS_EX_TOPMOST | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TRANSPARENT | WS_EX_LAYERED;
            return cp;
        }
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_MOUSEACTIVATE) { m.Result = MA_NOACTIVATE; return; }
        base.WndProc(ref m);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        OverlayTheme.ApplyRoundedWindow(Handle);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        OverlayTheme.Prepare(e.Graphics);
        Draw(e.Graphics);
    }

    // Size and scale come from the game's viewport, so a monitor with another DPI must not resize the window again
    protected override void OnDpiChanged(DpiChangedEventArgs e) { e.Cancel = true; base.OnDpiChanged(e); }

    protected static float DpiAt(Rectangle area)
    {
        if (OverlayTheme.TestScale is float t) return t;
        try { return GetDpiForMonitor(MonitorFromPoint(new Point(area.X + area.Width / 2, area.Y + area.Height / 2), 2), 0, out var x, out _) == 0 ? x / 96f : 1f; }
        catch { return 1f; }
    }

    [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(Point pt, uint flags);
    [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint x, out uint y);

    protected abstract void Draw(Graphics g);

    /// <summary>The bitmap of what is on screen, for the test harness.</summary>
    public new Bitmap? Capture()
    {
        if (!Visible || Width <= 0 || Height <= 0) return null;
        var bmp = new Bitmap(Width, Height);
        using var g = Graphics.FromImage(bmp);
        using var buffer = BufferedGraphicsManager.Current.Allocate(g, ClientRectangle); // the same kind of buffer that OnPaint draws into
        buffer.Graphics.Clear(BackColor);
        OverlayTheme.Prepare(buffer.Graphics);
        Draw(buffer.Graphics);
        buffer.Render(g);
        return bmp;
    }

    public void ForceClose()
    {
        _allowClose = true;
        Fader.Dispose();
        if (!IsDisposed) Close();
    }
}

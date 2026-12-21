using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;

namespace HallaStatsUploader.Scout;

/// <summary>
/// Passive, 100% click-through frosted-obsidian loading-screen scout overlay.
/// Uses Win11 DWMWCP_ROUND + WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TRANSPARENT.
/// </summary>
sealed class ScoutCardForm : Form
{
    const int WS_EX_TOOLWINDOW = 0x00000080;
    const int WS_EX_NOACTIVATE = 0x08000000;
    const int WS_EX_TRANSPARENT = 0x00000020;
    const int SW_SHOWNOACTIVATE = 4;

    static readonly Font FKey = new("Segoe UI", 6.8f, FontStyle.Bold);
    static readonly Font FLbl = new("Segoe UI", 7.3f, FontStyle.Regular);

    readonly System.Windows.Forms.Timer _hideTimer = new();
    readonly Panel _cardsHost;
    readonly Panel _footer;
    string _hudHotkey = "Alt+T";
    bool _allowClose;

    public ScoutCardForm()
    {
        Text = "HallaStats Live Scout";
        FormBorderStyle = FormBorderStyle.None;
        TopMost = true;
        ShowInTaskbar = false;
        DoubleBuffered = true;
        BackColor = OverlayTheme.BgWindow;
        ForeColor = OverlayTheme.TextPrimary;
        Opacity = 0.94;
        Font = new Font("Segoe UI", 9f);
        Padding = new Padding(8, 8, 8, 4);

        _cardsHost = new Panel { Dock = DockStyle.Fill, BackColor = OverlayTheme.BgWindow };
        _footer = new Panel { Dock = DockStyle.Bottom, Height = 22, BackColor = OverlayTheme.BgWindow };
        _footer.Paint += (_, e) =>
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            var s = DeviceDpi > 0 ? DeviceDpi / 96f : 1f;
            var cy = _footer.Height / 2f;
            OverlayTheme.DrawKeycapHint(g, _hudHotkey.ToUpperInvariant(), "Tactical HUD · Click-through", 4f * s, cy, s, FKey, FLbl);
            OverlayTheme.DrawEacSafePill(g, _footer.Width - 4f * s, cy, s, FKey);
        };

        Controls.Add(_cardsHost);
        Controls.Add(_footer);

        Paint += (_, e) =>
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            var s = DeviceDpi > 0 ? DeviceDpi / 96f : 1f;
            using var path = OverlayTheme.RoundedRect(new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f), 10f * s);
            using var pen = new Pen(OverlayTheme.HairlineRim, 1f);
            e.Graphics.DrawPath(pen, path);
        };

        _hideTimer.Tick += (_, _) =>
        {
            _hideTimer.Stop();
            Hide();
        };

        FormClosing += (_, e) =>
        {
            if (_allowClose || e.CloseReason != CloseReason.UserClosing) return;
            e.Cancel = true;
            Hide();
        };
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        OverlayTheme.ApplyRoundedWindow(Handle, OverlayTheme.BorderSubtle);
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TRANSPARENT;
            return cp;
        }
    }

    public void ShowOpponents(List<ScoutPlayer> players, Rectangle viewport16x9, int autoHideSeconds, string hudHotkey)
    {
        if (players.Count == 0) return;

        _hideTimer.Stop();
        var s = DeviceDpi > 0 ? DeviceDpi / 96f : 1f;
        int Px(float logical) => (int)Math.Round(logical * s);

        _cardsHost.SuspendLayout();
        foreach (Control old in _cardsHost.Controls) old.Dispose();
        _cardsHost.Controls.Clear();

        var count = Math.Min(2, players.Count);
        var target = viewport16x9.Width >= 640 ? viewport16x9 : Screen.PrimaryScreen!.WorkingArea;
        var gap = Px(8);
        var pad = Px(16);
        var idealCardW = count == 1 ? Px(610) : Px(520);
        var maxCardW = (target.Width - pad - gap * (count - 1) - Px(32)) / count;
        var cardW = Math.Clamp(idealCardW, Px(400), Math.Max(Px(400), maxCardW));

        var maxH = 0;
        for (var i = 0; i < count; i++)
        {
            var card = new EsportsCardPanel(players[i], cardW, showInlineStakes: true, onOpenProfile: null)
            {
                Location = new Point(i * (cardW + gap), 0),
            };
            if (card.Height > maxH) maxH = card.Height;
            _cardsHost.Controls.Add(card);
        }

        foreach (Control c in _cardsHost.Controls) c.Height = maxH;
        _cardsHost.ResumeLayout();

        var totalW = count * cardW + (count - 1) * gap + Padding.Horizontal;
        var totalH = maxH + _footer.Height + Padding.Vertical + 2;
        Size = new Size(totalW, totalH);

        var x = target.Left + (target.Width - totalW) / 2;
        var y = target.Bottom - totalH - Px(24);
        Location = new Point(Math.Max(target.Left + 8, x), Math.Max(target.Top + 8, y));

        _hudHotkey = string.IsNullOrWhiteSpace(hudHotkey) ? "Alt+T" : hudHotkey;
        _footer.Invalidate();

        ShowWindow(Handle, SW_SHOWNOACTIVATE);
        TopMost = true;

        var capSeconds = Math.Clamp(autoHideSeconds + 25, 20, 45);
        _hideTimer.Interval = capSeconds * 1000;
        _hideTimer.Start();
    }

    public void ScheduleHideAfterLoading(int autoHideSeconds)
    {
        if (!Visible) return;
        _hideTimer.Stop();
        var secs = Math.Clamp(autoHideSeconds, 1, 30);
        _hideTimer.Interval = secs * 1000;
        _hideTimer.Start();
    }

    public void ForceClose()
    {
        _allowClose = true;
        _hideTimer.Stop();
        _hideTimer.Dispose();
        if (!IsDisposed) Close();
    }

    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
}

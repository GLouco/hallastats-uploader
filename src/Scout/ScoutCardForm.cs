using System.Runtime.InteropServices;

namespace HallaStatsUploader.Scout;

/// <summary>
/// Passive, 100% click-through, non-focus-stealing Valorant-Tracker-style esports cards shown over Brawlhalla's loading screen.
/// Uses WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TRANSPARENT so it NEVER steals focus or intercepts clicks,
/// scales cleanly with PerMonitorV2 DPI (1080p/1440p/4K), and tightly auto-fits height to card content.
/// </summary>
sealed class ScoutCardForm : Form
{
    const int WS_EX_TOOLWINDOW = 0x00000080;
    const int WS_EX_NOACTIVATE = 0x08000000;
    const int WS_EX_TRANSPARENT = 0x00000020;
    const int SW_SHOWNOACTIVATE = 4;

    static readonly Color BgGlass = Color.FromArgb(9, 15, 30);

    readonly System.Windows.Forms.Timer _hideTimer = new();
    readonly Panel _cardsHost;
    readonly Label _footer;
    bool _allowClose;

    public ScoutCardForm()
    {
        Text = "HallaStats Live Scout";
        FormBorderStyle = FormBorderStyle.None;
        TopMost = true;
        ShowInTaskbar = false;
        BackColor = BgGlass;
        ForeColor = Color.FromArgb(242, 247, 255);
        Opacity = 0.95;
        Font = new Font("Segoe UI", 9f);
        Padding = new Padding(8, 8, 8, 4);

        _cardsHost = new Panel { Dock = DockStyle.Fill, BackColor = BgGlass };
        _footer = new Label
        {
            Dock = DockStyle.Bottom,
            Height = 20,
            ForeColor = Color.FromArgb(124, 146, 184),
            Font = new Font("Segoe UI", 7.8f, FontStyle.Bold),
            TextAlign = ContentAlignment.MiddleCenter,
            Text = "HALLASTATS LIVE SCOUT · Alt+T Tactical HUD · Click-through",
        };

        Controls.Add(_cardsHost);
        Controls.Add(_footer);

        Paint += (_, e) =>
        {
            using var pen = new Pen(Color.FromArgb(52, 92, 156), 1);
            e.Graphics.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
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
        var gap = Px(10);
        var pad = Px(16);
        var idealCardW = count == 1 ? Px(580) : Px(500);
        var maxCardW = (target.Width - pad - gap * (count - 1) - Px(32)) / count;
        var cardW = Math.Clamp(idealCardW, Px(380), Math.Max(Px(380), maxCardW));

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
        var totalH = maxH + _footer.Height + Padding.Vertical + 4;
        Size = new Size(totalW, totalH);

        var x = target.Left + (target.Width - totalW) / 2;
        var y = target.Bottom - totalH - Px(24);
        Location = new Point(Math.Max(target.Left + 8, x), Math.Max(target.Top + 8, y));

        var hk = string.IsNullOrWhiteSpace(hudHotkey) ? "Alt+T" : hudHotkey;
        _footer.Text = $"HALLASTATS LIVE SCOUT · {hk} Tactical HUD · Click-through";

        ShowWindow(Handle, SW_SHOWNOACTIVATE);
        TopMost = true;

        var capSeconds = Math.Clamp(autoHideSeconds + 20, 12, 60);
        _hideTimer.Interval = capSeconds * 1000;
        _hideTimer.Start();
    }

    public void ScheduleHideAfterLoading(int autoHideSeconds)
    {
        if (!Visible) return;
        _hideTimer.Stop();
        var secs = Math.Clamp(autoHideSeconds, 4, 45);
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

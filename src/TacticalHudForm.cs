using System.ComponentModel;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using HallaStatsUploader.Scout;

namespace HallaStatsUploader;

public sealed class LastMatchSnapshot
{
    public RecapResult? Recap { get; set; }
    public bool IsAnalysing { get; set; }
    public long? PendingMatchId { get; set; }
    public List<ScoutPlayer> Opponents { get; set; } = new();
    public DateTime? UpdatedAtUtc { get; set; }
}

/// <summary>
/// Valorant-Tracker-style Alt+T Tactical HUD (100% native GDI+ WinForms — 0 WebView2 processes, instant toggle).
/// Windows 11 rounded corners (DWMWA_WINDOW_CORNER_PREFERENCE = DWMWCP_ROUND), fully rounded controls/cards/pills,
/// DPI-aware, edge/corner drag-resizable via WM_NCHITTEST, auto-fits tightly with ZERO white scrollbars,
/// and displays clear non-duplicated "RANKED ELO: Win +X / Loss -Y" stakes.
/// </summary>
sealed class TacticalHudForm : Form
{
    const int WS_EX_TOOLWINDOW = 0x00000080;
    const int WM_NCLBUTTONDOWN = 0x00A1;
    const int WM_NCHITTEST = 0x0084;
    const int HTCAPTION = 0x0002;
    const int HTLEFT = 10;
    const int HTRIGHT = 11;
    const int HTTOP = 12;
    const int HTTOPLEFT = 13;
    const int HTTOPRIGHT = 14;
    const int HTBOTTOM = 15;
    const int HTBOTTOMLEFT = 16;
    const int HTBOTTOMRIGHT = 17;

    readonly Func<Config> _getConfig;
    readonly Api _api;
    readonly ScoutController _scout;
    readonly Func<LastMatchSnapshot> _getLastMatch;
    readonly Action<string> _onOpenMainPath;
    readonly Action _onOpenCodexOverlay;
    readonly Action _onOpenQueueOverlay;

    readonly Panel _header;
    readonly Panel _footer;
    readonly RoundedButton _tabLive;
    readonly RoundedButton _tabLastMatch;
    readonly RoundedButton _tabSession;
    readonly RoundedButton _tabCombos;
    readonly Panel _livePane;
    readonly Panel _lastMatchPane;
    readonly Panel _sessionPane;
    readonly Panel _combosPane;

    // Live Match tab controls
    readonly Panel _searchBar;
    readonly RoundedSearchBox _searchBoxWrap;
    readonly TextBox _searchBox;
    readonly RoundedButton _searchBtn;
    readonly RoundedButton _scanBtn;
    readonly Label _liveStatus;
    readonly StakesHeaderPanel _stakesBar;
    readonly DarkScrollPanel _liveScroll;

    // Last Match tab controls
    readonly Panel _lastHeader;
    readonly Label _lastSub;
    readonly RoundedButton _openReplayBtn;
    readonly RoundedButton _refreshLastBtn;
    readonly DarkScrollPanel _lastScroll;
    bool _loadingLastMatch;

    // Session tab controls
    readonly Panel _sessHeader;
    readonly Panel _kpiRow;
    readonly List<Panel> _kpiTiles = new();
    readonly Label _sessRecord;
    readonly Label _sessElo;
    readonly Label _sessGrade;
    readonly Label _sessStreak;
    readonly Label _sessSub;
    readonly DarkScrollPanel _sessScroll;

    // Combos tab card
    readonly Panel _comboCard;

    IntPtr _prevForeground = IntPtr.Zero;
    bool _allowClose;
    int _activeTab;
    bool _programmaticResize;
    bool _userResizedWidth;
    bool _userResizedHeight;

    public TacticalHudForm(
        Func<Config> getConfig,
        Api api,
        ScoutController scout,
        Func<LastMatchSnapshot> getLastMatch,
        Action<string> onOpenMainPath,
        Action onOpenCodexOverlay,
        Action onOpenQueueOverlay)
    {
        _getConfig = getConfig;
        _api = api;
        _scout = scout;
        _getLastMatch = getLastMatch;
        _onOpenMainPath = onOpenMainPath;
        _onOpenCodexOverlay = onOpenCodexOverlay;
        _onOpenQueueOverlay = onOpenQueueOverlay;

        Text = "HallaStats Tactical HUD";
        FormBorderStyle = FormBorderStyle.None;
        TopMost = true;
        ShowInTaskbar = false;
        KeyPreview = true;
        DoubleBuffered = true;
        BackColor = OverlayTheme.BgWindow;
        ForeColor = OverlayTheme.TextPrimary;
        Font = new Font("Segoe UI", 9.5f);
        Opacity = 0.97;
        Padding = new Padding(2);

        var s = DpiScale;
        int Px(float v) => (int)Math.Round(v * s);

        MinimumSize = new Size(Px(620), Px(290));
        Size = new Size(Px(710), Px(430));

        // ---- TOP HEADER (FROSTED OBSIDIAN + FLAT UNDERLINE TABS) ----
        _header = new Panel
        {
            Dock = DockStyle.Top,
            Height = Px(46),
            BackColor = OverlayTheme.BgHeader,
            Padding = new Padding(Px(14), 0, Px(10), 0),
            Cursor = Cursors.SizeAll,
        };
        _header.MouseDown += DragStart;
        _header.Paint += (_, e) =>
        {
            using var bg = new SolidBrush(OverlayTheme.BgHeader);
            e.Graphics.FillRectangle(bg, _header.ClientRectangle);
            using var pen = new Pen(OverlayTheme.HairlineDivider, 1f);
            e.Graphics.DrawLine(pen, 0, _header.Height - 1, _header.Width, _header.Height - 1);
        };

        var brand = new Label
        {
            Text = "HALLASTATS",
            ForeColor = OverlayTheme.AccentCyan,
            BackColor = Color.Transparent,
            Font = new Font("Segoe UI", 9.8f, FontStyle.Bold),
            AutoSize = true,
            Location = new Point(Px(14), Px(14)),
            Cursor = Cursors.SizeAll,
        };
        brand.MouseDown += DragStart;

        var tabsFlow = new FlowLayoutPanel
        {
            Location = new Point(Px(116), Px(7)),
            AutoSize = true,
            WrapContents = false,
            BackColor = Color.Transparent,
        };
        _tabLive = MakeTabBtn("LIVE MATCH", Px(88), Px(34), () => SelectTab(0));
        _tabLastMatch = MakeTabBtn("LAST MATCH", Px(90), Px(34), () => SelectTab(1));
        _tabSession = MakeTabBtn("SESSION", Px(72), Px(34), () => SelectTab(2));
        _tabCombos = MakeTabBtn("COMBOS", Px(72), Px(34), () => SelectTab(3));
        tabsFlow.Controls.AddRange([_tabLive, _tabLastMatch, _tabSession, _tabCombos]);

        var rightBtns = new FlowLayoutPanel
        {
            Dock = DockStyle.Right,
            AutoSize = true,
            WrapContents = false,
            Padding = new Padding(0, Px(9), 0, 0),
            BackColor = Color.Transparent,
        };
        var fullBtn = MakeMiniBtn("FULL APP", Px(76), Px(27), () => { HideAndRestoreFocus(restoreFocus: false); _onOpenMainPath("/"); });
        var closeBtn = MakeMiniBtn("×", Px(28), Px(27), () => HideAndRestoreFocus());
        rightBtns.Controls.AddRange([fullBtn, closeBtn]);

        _header.Controls.Add(rightBtns);
        _header.Controls.Add(tabsFlow);
        _header.Controls.Add(brand);

        // ---- TAB 1: LIVE MATCH ----
        _livePane = new Panel { Dock = DockStyle.Fill, Padding = new Padding(Px(14), Px(10), Px(14), Px(8)), BackColor = OverlayTheme.BgWindow };
        _searchBar = new Panel { Dock = DockStyle.Top, Height = Px(38), BackColor = Color.Transparent };
        _searchBoxWrap = new RoundedSearchBox("Scout player (e.g. zjon906:Caspian or Froidement) + Enter…")
        {
            Location = new Point(0, Px(2)),
            Size = new Size(Px(420), Px(32)),
        };
        _searchBox = _searchBoxWrap.InnerTextBox;
        _searchBox.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                _ = RunManualSearchAsync();
            }
        };
        _searchBtn = MakeAccentBtn("SCOUT", Px(80), Px(33), () => _ = RunManualSearchAsync());
        _scanBtn = MakeMiniBtn("SCOUT SCREEN (Alt+S)", Px(162), Px(33), () => _ = RunScreenScanAsync());
        _searchBar.Controls.AddRange([_searchBoxWrap, _searchBtn, _scanBtn]);

        _liveStatus = new Label
        {
            Dock = DockStyle.Top,
            Height = Px(22),
            ForeColor = OverlayTheme.TextMuted,
            Font = new Font("Segoe UI", 8.4f),
            Text = "Auto-scouts Brawlhalla loading screens · Type Name or Name:Legend above.",
        };

        _stakesBar = new StakesHeaderPanel
        {
            Dock = DockStyle.Top,
            Height = Px(38),
            Visible = false,
        };

        _liveScroll = new DarkScrollPanel
        {
            Dock = DockStyle.Fill,
            BackColor = OverlayTheme.BgWindow,
            ItemGap = Px(10),
            TopPadding = Px(6),
        };

        _livePane.Controls.Add(_liveScroll);
        _livePane.Controls.Add(_stakesBar);
        _livePane.Controls.Add(_liveStatus);
        _livePane.Controls.Add(_searchBar);

        // ---- TAB 2: LAST MATCH (PERSISTENT POST-MATCH BREAKDOWN) ----
        _lastMatchPane = new Panel { Dock = DockStyle.Fill, Padding = new Padding(Px(14), Px(10), Px(14), Px(8)), BackColor = OverlayTheme.BgWindow, Visible = false };
        _lastHeader = new Panel { Dock = DockStyle.Top, Height = Px(34), BackColor = Color.Transparent };
        _lastSub = new Label
        {
            Text = "Post-match breakdown",
            ForeColor = OverlayTheme.TextMuted,
            Font = new Font("Segoe UI", 9.0f, FontStyle.Bold),
            AutoSize = true,
            Location = new Point(0, Px(7)),
        };
        _openReplayBtn = MakeAccentBtn("FULL 2D REPLAY ↗", Px(152), Px(31), OpenLastMatchReplay);
        _openReplayBtn.Enabled = false;
        _refreshLastBtn = MakeMiniBtn("↻ REFRESH", Px(90), Px(31), () => _ = FetchLatestRecapIfNeededAsync(force: true));
        var lastBtns = new FlowLayoutPanel
        {
            Dock = DockStyle.Right,
            AutoSize = true,
            WrapContents = false,
            Padding = new Padding(0, Px(2), 0, 0),
            BackColor = Color.Transparent,
        };
        lastBtns.Controls.AddRange([_openReplayBtn, _refreshLastBtn]);
        _lastHeader.Controls.Add(lastBtns);
        _lastHeader.Controls.Add(_lastSub);

        _lastScroll = new DarkScrollPanel
        {
            Dock = DockStyle.Fill,
            BackColor = OverlayTheme.BgWindow,
            ItemGap = Px(10),
            TopPadding = Px(6),
        };
        _lastMatchPane.Controls.Add(_lastScroll);
        _lastMatchPane.Controls.Add(_lastHeader);

        // ---- TAB 3: SESSION ----
        _sessionPane = new Panel { Dock = DockStyle.Fill, Padding = new Padding(Px(14), Px(10), Px(14), Px(8)), BackColor = OverlayTheme.BgWindow, Visible = false };
        _sessHeader = new Panel { Dock = DockStyle.Top, Height = Px(32), BackColor = Color.Transparent };
        _sessSub = new Label
        {
            Text = "Today's active session",
            ForeColor = OverlayTheme.TextMuted,
            Font = new Font("Segoe UI", 9.2f, FontStyle.Bold),
            AutoSize = true,
            Location = new Point(0, Px(6)),
        };
        var refreshSess = MakeMiniBtn("↻ Refresh", Px(90), Px(28), () => _ = LoadSessionAsync());
        refreshSess.Dock = DockStyle.Right;
        _sessHeader.Controls.Add(refreshSess);
        _sessHeader.Controls.Add(_sessSub);

        _kpiRow = new Panel { Dock = DockStyle.Top, Height = Px(74), BackColor = Color.Transparent, Padding = new Padding(0, Px(6), 0, Px(6)) };
        (_sessRecord, var kpi1) = MakeKpiTile("RECORD", "0W - 0L", Px(62));
        (_sessElo, var kpi2) = MakeKpiTile("CURRENT ELO", "—", Px(62));
        (_sessGrade, var kpi3) = MakeKpiTile("AVG GRADE", "—", Px(62));
        (_sessStreak, var kpi4) = MakeKpiTile("MOMENTUM", "—", Px(62));
        _kpiTiles.AddRange([kpi1, kpi2, kpi3, kpi4]);
        _kpiRow.Controls.AddRange([kpi1, kpi2, kpi3, kpi4]);

        _sessScroll = new DarkScrollPanel
        {
            Dock = DockStyle.Fill,
            BackColor = OverlayTheme.BgWindow,
            ItemGap = Px(7),
            TopPadding = Px(4),
        };

        _sessionPane.Controls.Add(_sessScroll);
        _sessionPane.Controls.Add(_kpiRow);
        _sessionPane.Controls.Add(_sessHeader);

        // ---- TAB 3: COMBOS ----
        _combosPane = new Panel { Dock = DockStyle.Fill, Padding = new Padding(Px(14), Px(12), Px(14), Px(10)), BackColor = OverlayTheme.BgWindow, Visible = false };
        _comboCard = new Panel
        {
            Dock = DockStyle.Top,
            Height = Px(162),
            BackColor = OverlayTheme.BgWindow,
            Padding = new Padding(Px(16)),
        };
        _comboCard.Paint += (_, e) =>
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            OverlayTheme.FillRoundedCard(
                e.Graphics,
                new RectangleF(0.5f, 0.5f, _comboCard.Width - 1.5f, _comboCard.Height - 1.5f),
                14f * DpiScale,
                OverlayTheme.BgCardTop, OverlayTheme.BgCardBot, OverlayTheme.BorderSubtle);
        };
        _comboCard.Controls.Add(new Label
        {
            Text = "2v2 Team Combo Codex & Live Queue",
            ForeColor = OverlayTheme.TextPrimary,
            BackColor = Color.Transparent,
            Font = new Font("Segoe UI", 12f, FontStyle.Bold),
            AutoSize = true,
            Location = new Point(Px(18), Px(16)),
        });
        _comboCard.Controls.Add(new Label
        {
            Text = "Jump straight into the compact borderless Combo Codex or Live Ranked Queue without leaving Brawlhalla.",
            ForeColor = OverlayTheme.TextMuted,
            BackColor = Color.Transparent,
            MaximumSize = new Size(Px(620), 0),
            AutoSize = true,
            Location = new Point(Px(18), Px(46)),
        });

        var btnFlow = new FlowLayoutPanel
        {
            Location = new Point(Px(16), Px(92)),
            Size = new Size(Px(630), Px(42)),
            WrapContents = false,
            BackColor = Color.Transparent,
        };
        var openCodexBtn = MakeAccentBtn("Combo Codex Overlay (Alt+C)", Px(224), Px(34), () =>
        {
            HideAndRestoreFocus(restoreFocus: false);
            _onOpenCodexOverlay();
        });
        openCodexBtn.Margin = new Padding(0, 0, Px(8), 0);
        var openQueueBtn = MakeMiniBtn("Live Ranked Queue", Px(154), Px(34), () =>
        {
            HideAndRestoreFocus(restoreFocus: false);
            _onOpenQueueOverlay();
        });
        openQueueBtn.Margin = new Padding(0, 0, Px(8), 0);
        var openFullCodex = MakeMiniBtn("Open Full Codex ↗", Px(158), Px(34), () =>
        {
            HideAndRestoreFocus(restoreFocus: false);
            _onOpenMainPath("/combos");
        });
        btnFlow.Controls.AddRange([openCodexBtn, openQueueBtn, openFullCodex]);
        _comboCard.Controls.Add(btnFlow);
        _combosPane.Controls.Add(_comboCard);

        // ---- FOOTER: COMPACT KEYCAP CHIPS + EAC-SAFE PILL + RESIZE GRIP ----
        _footer = new Panel
        {
            Dock = DockStyle.Bottom,
            Height = Px(26),
            BackColor = OverlayTheme.BgHeader,
        };
        var fKeyFont = new Font("Segoe UI", 6.6f, FontStyle.Bold);
        var fLblFont = new Font("Segoe UI", 7.3f, FontStyle.Regular);
        _footer.Paint += (_, e) =>
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            var sc = DpiScale;
            using (var topLine = new Pen(OverlayTheme.HairlineDivider, 1f))
                g.DrawLine(topLine, 0, 0, _footer.Width, 0);

            var cy = _footer.Height / 2f;
            var fx = 12f * sc;
            fx = OverlayTheme.DrawKeycapHint(g, "ESC", "Hide", fx, cy, sc, fKeyFont, fLblFont);
            var hk = string.IsNullOrWhiteSpace(_getConfig().HudHotkey) ? "ALT+T" : _getConfig().HudHotkey.ToUpperInvariant();
            OverlayTheme.DrawKeycapHint(g, hk, "Toggle", fx, cy, sc, fKeyFont, fLblFont);

            OverlayTheme.DrawEacSafePill(g, _footer.Width - 22f * sc, cy, sc, fKeyFont);

            using var b = new SolidBrush(Color.FromArgb(95, 148, 163, 190));
            var rx = _footer.Width - 7;
            var ry = _footer.Height - 6;
            for (var row = 0; row < 3; row++)
                for (var col = 0; col <= row; col++)
                    g.FillEllipse(b, rx - col * 4, ry - (2 - row) * 4, 2.2f, 2.2f);
        };

        Controls.Add(_livePane);
        Controls.Add(_lastMatchPane);
        Controls.Add(_sessionPane);
        Controls.Add(_combosPane);
        Controls.Add(_footer);
        Controls.Add(_header);

        Resize += (_, _) =>
        {
            if (!_programmaticResize && Visible)
            {
                _userResizedWidth = true;
                _userResizedHeight = true;
            }
            LayoutInnerControls();
        };
        ResizeEnd += (_, _) => SaveBounds();

        FormClosing += (_, e) =>
        {
            SaveBounds();
            if (_allowClose || e.CloseReason != CloseReason.UserClosing) return;
            e.Cancel = true;
            HideAndRestoreFocus();
        };

        RestoreSavedSizeIfUserSized();
        LayoutInnerControls();
        SelectTab(0);
    }

    float DpiScale => DeviceDpi > 0 ? DeviceDpi / 96f : 1f;
    int S(float logical) => (int)Math.Round(logical * DpiScale);

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        OverlayTheme.ApplyRoundedWindow(Handle, OverlayTheme.BorderSubtle);
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= WS_EX_TOOLWINDOW;
            return cp;
        }
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_NCHITTEST)
        {
            var pt = PointToClient(new Point(unchecked((short)(long)m.LParam), unchecked((short)((long)m.LParam >> 16))));
            var edge = S(8);
            var corner = S(16);
            var left = pt.X <= edge;
            var right = pt.X >= Width - edge;
            var top = pt.Y <= edge;
            var bottom = pt.Y >= Height - edge;

            if (pt.X >= Width - corner && pt.Y >= Height - corner) { m.Result = (IntPtr)HTBOTTOMRIGHT; return; }
            if (pt.X <= corner && pt.Y >= Height - corner) { m.Result = (IntPtr)HTBOTTOMLEFT; return; }
            if (pt.X >= Width - corner && pt.Y <= corner) { m.Result = (IntPtr)HTTOPRIGHT; return; }
            if (pt.X <= corner && pt.Y <= corner) { m.Result = (IntPtr)HTTOPLEFT; return; }
            if (left) { m.Result = (IntPtr)HTLEFT; return; }
            if (right) { m.Result = (IntPtr)HTRIGHT; return; }
            if (top) { m.Result = (IntPtr)HTTOP; return; }
            if (bottom) { m.Result = (IntPtr)HTBOTTOM; return; }
        }
        base.WndProc(ref m);
    }

    static RoundedButton MakeTabBtn(string text, int w, int h, Action onClick)
    {
        var b = new RoundedButton
        {
            Text = text,
            Size = new Size(w, h),
            IsTab = true,
            ForeColor = OverlayTheme.TextMuted,
            Font = new Font("Segoe UI", 8.1f, FontStyle.Bold),
            Margin = new Padding(0, 0, 4, 0),
        };
        b.Click += (_, _) => onClick();
        return b;
    }

    static RoundedButton MakeMiniBtn(string text, int w, int h, Action onClick)
    {
        var b = new RoundedButton
        {
            Text = text,
            Size = new Size(w, h),
            CornerRadius = 6.5f,
            FillColor = Color.FromArgb(14, 255, 255, 255),
            HoverFillColor = Color.FromArgb(26, 255, 255, 255),
            BorderColor = OverlayTheme.HairlineRim,
            HoverBorderColor = Color.FromArgb(120, OverlayTheme.AccentCyan),
            ForeColor = OverlayTheme.TextMuted,
            Font = new Font("Segoe UI", 7.8f, FontStyle.Bold),
            Margin = new Padding(5, 0, 0, 0),
        };
        b.Click += (_, _) => onClick();
        return b;
    }

    static RoundedButton MakeAccentBtn(string text, int w, int h, Action onClick)
    {
        var b = new RoundedButton
        {
            Text = text,
            Size = new Size(w, h),
            CornerRadius = 6.5f,
            IsPrimary = true,
            Font = new Font("Segoe UI", 8.1f, FontStyle.Bold),
        };
        b.Click += (_, _) => onClick();
        return b;
    }

    static (Label ValueLabel, Panel Tile) MakeKpiTile(string title, string initial, int height)
    {
        var p = new Panel { Height = height, BackColor = OverlayTheme.BgWindow };
        p.Paint += (_, e) =>
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            var s = p.DeviceDpi > 0 ? p.DeviceDpi / 96f : 1f;
            OverlayTheme.FillRoundedCard(
                e.Graphics,
                new RectangleF(0.5f, 0.5f, p.Width - 1.5f, p.Height - 1.5f),
                11f * s,
                OverlayTheme.BgCardTop, OverlayTheme.BgCardBot, OverlayTheme.BorderSubtle);
        };
        p.Controls.Add(new Label
        {
            Text = title,
            ForeColor = OverlayTheme.TextMuted,
            BackColor = Color.Transparent,
            Font = new Font("Segoe UI", 7.2f, FontStyle.Bold),
            AutoSize = true,
            Location = new Point(12, 8),
        });
        var val = new Label
        {
            Text = initial,
            ForeColor = OverlayTheme.TextPrimary,
            BackColor = Color.Transparent,
            Font = new Font("Segoe UI", 11.2f, FontStyle.Bold),
            AutoSize = false,
            Dock = DockStyle.Bottom,
            Height = height - 24,
            Padding = new Padding(12, 0, 6, 4),
            AutoEllipsis = true,
        };
        p.Controls.Add(val);
        return (val, p);
    }

    void DragStart(object? sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        ReleaseCapture();
        SendMessage(Handle, WM_NCLBUTTONDOWN, HTCAPTION, 0);
        SaveBounds();
    }

    void LayoutInnerControls()
    {
        var barW = Math.Max(300, _searchBar.ClientSize.Width);
        var gap = S(7);
        _scanBtn.Location = new Point(barW - _scanBtn.Width, S(2));
        _searchBtn.Location = new Point(_scanBtn.Left - _searchBtn.Width - gap, S(2));
        _searchBoxWrap.Width = Math.Max(140, _searchBtn.Left - gap);

        if (_kpiTiles.Count == 4 && _kpiRow.ClientSize.Width > 200)
        {
            var kGap = S(8);
            var tileW = (_kpiRow.ClientSize.Width - kGap * 3) / 4;
            var tileH = _kpiRow.ClientSize.Height - _kpiRow.Padding.Vertical;
            for (var i = 0; i < 4; i++)
            {
                _kpiTiles[i].Location = new Point(i * (tileW + kGap), _kpiRow.Padding.Top);
                _kpiTiles[i].Size = new Size(tileW, Math.Max(46, tileH));
                _kpiTiles[i].Invalidate();
            }
        }

        _liveScroll.ReflowChildren();
        _lastScroll.ReflowChildren();
        _sessScroll.ReflowChildren();
    }

    public void ToggleHud()
    {
        if (Visible)
        {
            HideAndRestoreFocus();
            return;
        }

        var fg = GetForegroundWindow();
        if (fg != IntPtr.Zero && fg != Handle) _prevForeground = fg;

        RefreshLiveMatchCards();
        if (_activeTab == 1) RefreshLastMatch();
        PositionNearActiveScreen(_prevForeground);
        Show();
        TopMost = true;
        Activate();
        try { SetForegroundWindow(Handle); } catch { }
        if (_activeTab == 1) _ = FetchLatestRecapIfNeededAsync(force: false);
        else if (_activeTab == 2) _ = LoadSessionAsync();
    }

    public void ShowWithPlayers(List<ScoutPlayer> players, string? statusMsg = null)
    {
        if (!Visible)
        {
            var fg = GetForegroundWindow();
            if (fg != IntPtr.Zero && fg != Handle) _prevForeground = fg;
        }
        SelectTab(0);
        RenderPlayers(players, statusMsg);
        if (!Visible)
        {
            PositionNearActiveScreen(_prevForeground);
            Show();
        }
        TopMost = true;
        Activate();
    }

    public void HideAndRestoreFocus(bool restoreFocus = true)
    {
        if (!Visible) return;
        SaveBounds();
        Hide();
        if (restoreFocus && _prevForeground != IntPtr.Zero && IsWindow(_prevForeground))
        {
            try { SetForegroundWindow(_prevForeground); } catch { }
        }
        _prevForeground = IntPtr.Zero;
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape)
        {
            HideAndRestoreFocus();
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    void SelectTab(int idx)
    {
        _activeTab = idx;
        _livePane.Visible = idx == 0;
        _lastMatchPane.Visible = idx == 1;
        _sessionPane.Visible = idx == 2;
        _combosPane.Visible = idx == 3;

        StyleTab(_tabLive, idx == 0);
        StyleTab(_tabLastMatch, idx == 1);
        StyleTab(_tabSession, idx == 2);
        StyleTab(_tabCombos, idx == 3);

        if (idx == 0) RefreshLiveMatchCards();
        else if (idx == 1) { RefreshLastMatch(); _ = FetchLatestRecapIfNeededAsync(force: false); }
        else if (idx == 2) _ = LoadSessionAsync();
        else FitHeightToActiveTab(forceAutoFit: !_userResizedHeight);
    }

    static void StyleTab(RoundedButton b, bool active)
    {
        b.IsActiveTab = active;
        b.Invalidate();
    }

    void FitHeightToActiveTab(bool forceAutoFit = true)
    {
        LayoutInnerControls();
        var wa = Screen.FromControl(this).WorkingArea;
        var maxH = Math.Max(MinimumSize.Height, (int)(wa.Height * 0.82));
        var chromeH = _header.Height + _footer.Height + Padding.Vertical;

        int desired = _activeTab switch
        {
            0 => chromeH + _livePane.Padding.Vertical + _searchBar.Height + _liveStatus.Height +
                 (_stakesBar.Visible ? _stakesBar.Height : 0) + _liveScroll.TotalContentHeight + S(10),
            1 => chromeH + _lastMatchPane.Padding.Vertical + _lastHeader.Height + _lastScroll.TotalContentHeight + S(10),
            2 => chromeH + _sessionPane.Padding.Vertical + _sessHeader.Height + _kpiRow.Height +
                 _sessScroll.TotalContentHeight + S(10),
            _ => chromeH + _combosPane.Padding.Vertical + _comboCard.Height + S(10),
        };

        var targetH = Math.Clamp(desired, MinimumSize.Height, maxH);
        if (!forceAutoFit && Height >= targetH) return;

        _programmaticResize = true;
        try
        {
            Height = targetH;
            if (Visible && Bottom > wa.Bottom - 8)
                Top = Math.Max(wa.Top + 8, wa.Bottom - Height - 16);
        }
        finally
        {
            _programmaticResize = false;
        }
        LayoutInnerControls();
    }

    public void RefreshLiveMatchCards()
    {
        var last = _scout.LastPlayers;
        var stamp = _scout.LastScoutAtUtc is DateTime dt
            ? $"Last scouted {Math.Max(0, (int)(DateTime.UtcNow - dt).TotalMinutes)}m ago ({(_scout.LastIs2v2 ? "2v2" : "1v1")})"
            : "Auto-scouts Brawlhalla loading screens · Type Name or Name:Legend above.";
        RenderPlayers(last, stamp);
    }

    internal void ShowPlayersForTest(List<ScoutPlayer> players, string? statusMsg = null)
        => RenderPlayers(players, statusMsg ?? "Live match scouted");

    internal void SelectTabForTest(int idx)
        => SelectTab(idx);

    void RenderPlayers(List<ScoutPlayer> players, string? statusMsg)
    {
        if (!string.IsNullOrWhiteSpace(statusMsg)) _liveStatus.Text = statusMsg;

        var firstFound = players.FirstOrDefault(p => p.Found);
        if (firstFound != null)
        {
            var self = _scout.SelfInfo;
            var oppSummary = players.Count > 1
                ? $"{players.Count}v{players.Count} Opponents"
                : $"{firstFound.Name ?? firstFound.QueryName}{(firstFound.Elo is int oe ? $" ({oe:N0})" : "")}";
            _stakesBar.SetMatchup(self.Name ?? "You", self.Elo, oppSummary, firstFound.PredictedElo);
            _stakesBar.Visible = true;
        }
        else
        {
            _stakesBar.Visible = false;
        }

        var items = new List<Control>();
        var cardW = Math.Max(S(580), ClientSize.Width - _livePane.Padding.Horizontal - Padding.Horizontal);

        if (players.Count == 0)
        {
            items.Add(new Label
            {
                Text = "No opponents scouted yet — queue a match in Borderless Windowed for live loading-screen cards, press Alt+S, or search any player above (supports Name:Legend).",
                ForeColor = OverlayTheme.TextMuted,
                MaximumSize = new Size(cardW - 8, 0),
                AutoSize = true,
                Padding = new Padding(2, S(10), 2, S(8)),
            });
        }
        else
        {
            foreach (var p in players)
            {
                items.Add(new EsportsCardPanel(p, cardW, showInlineStakes: false, onOpenProfile: path =>
                {
                    HideAndRestoreFocus(restoreFocus: false);
                    _onOpenMainPath(path);
                }));
            }
        }

        _liveScroll.SetItems(items);
        FitHeightToActiveTab(forceAutoFit: true);
    }

    public void RefreshLastMatch()
    {
        var snap = _getLastMatch();
        var cardW = Math.Max(S(580), ClientSize.Width - _lastMatchPane.Padding.Horizontal - Padding.Horizontal);
        var items = new List<Control>();

        if (snap.Recap is { } recap)
        {
            _openReplayBtn.Enabled = recap.MatchId > 0;
            var ago = snap.UpdatedAtUtc is DateTime dt
                ? $" · {Math.Max(0, (int)(DateTime.UtcNow - dt).TotalMinutes)}m ago"
                : "";
            _lastSub.Text = snap.IsAnalysing
                ? "New match analysing… (showing previous breakdown)"
                : $"Last analysed match #{recap.MatchId}{ago}";
            items.Add(new LastMatchBreakdownPanel(recap, cardW, () =>
            {
                _lastScroll.ReflowChildren();
                if (_activeTab == 1) FitHeightToActiveTab(forceAutoFit: true);
            }));
        }
        else if (snap.IsAnalysing)
        {
            _openReplayBtn.Enabled = false;
            _lastSub.Text = "⏳ Analysing your last match…";
            items.Add(new LastMatchAnalysingPanel(snap.Opponents, cardW));
        }
        else
        {
            _openReplayBtn.Enabled = false;
            _lastSub.Text = "No finished match cached yet";
            items.Add(new Label
            {
                Text = "Finish a match (or click Refresh to pull your most recent analysed match) — your full Grade, Score, Badges, Match Stats, and Habits stay here anytime.",
                ForeColor = OverlayTheme.TextMuted,
                MaximumSize = new Size(cardW - 8, 0),
                AutoSize = true,
                Padding = new Padding(2, S(12), 2, S(10)),
            });
        }

        _lastScroll.SetItems(items);
        if (_activeTab == 1) FitHeightToActiveTab(forceAutoFit: true);
    }

    async Task FetchLatestRecapIfNeededAsync(bool force)
    {
        if (_loadingLastMatch) return;
        var snap = _getLastMatch();
        if (!force && (snap.Recap != null || snap.IsAnalysing)) return;
        if (string.IsNullOrWhiteSpace(_getConfig().Token)) return;

        _loadingLastMatch = true;
        _refreshLastBtn.Enabled = false;
        try
        {
            if (snap.PendingMatchId is long pendingId && pendingId > 0)
            {
                var r = await _api.GetRecapAsync(pendingId);
                if (IsDisposed) return;
                if (string.Equals(r.Status, "done", StringComparison.OrdinalIgnoreCase))
                {
                    snap.Recap = r;
                    snap.IsAnalysing = false;
                    snap.UpdatedAtUtc = DateTime.UtcNow;
                }
                RefreshLastMatch();
                return;
            }

            _lastSub.Text = "Loading latest match breakdown…";
            var sess = await _api.GetSessionAsync();
            if (IsDisposed) return;
            var candidate = sess.RecentMatches.FirstOrDefault(m => !string.IsNullOrWhiteSpace(m.Grade))
                            ?? sess.RecentMatches.FirstOrDefault();
            if (candidate != null)
            {
                var r = await _api.GetRecapAsync(candidate.Id);
                if (IsDisposed) return;
                if (string.Equals(r.Status, "done", StringComparison.OrdinalIgnoreCase))
                {
                    snap.Recap = r;
                    snap.IsAnalysing = false;
                    snap.PendingMatchId = candidate.Id;
                    snap.UpdatedAtUtc = DateTime.UtcNow;
                }
                else
                {
                    snap.IsAnalysing = true;
                    snap.PendingMatchId = candidate.Id;
                }
            }
            RefreshLastMatch();
        }
        catch (Exception ex)
        {
            if (!IsDisposed) _lastSub.Text = $"Could not load last match: {ex.Message}";
        }
        finally
        {
            _loadingLastMatch = false;
            if (!IsDisposed) _refreshLastBtn.Enabled = true;
        }
    }

    void OpenLastMatchReplay()
    {
        var recap = _getLastMatch().Recap;
        if (recap == null || recap.MatchId <= 0) return;
        var path = string.IsNullOrWhiteSpace(recap.Link) ? $"/match/{recap.MatchId}" : recap.Link!;
        HideAndRestoreFocus(restoreFocus: false);
        _onOpenMainPath(path);
    }

    async Task RunManualSearchAsync()
    {
        var q = _searchBox.Text.Trim();
        if (q.Length < 2)
        {
            _liveStatus.Text = "Type at least 2 characters to scout.";
            return;
        }
        if (string.IsNullOrWhiteSpace(_getConfig().Token))
        {
            _liveStatus.Text = "Connect your HallaStats account first (Full App -> /uploader).";
            return;
        }
        _searchBtn.Enabled = false;
        _liveStatus.Text = $"Scouting \"{q}\"…";
        try
        {
            var players = await _scout.ManualLookupAsync(q);
            RenderPlayers(players, $"Manual scout for \"{q}\"");
        }
        catch (Exception ex)
        {
            _liveStatus.Text = $"Scout failed: {ex.Message}";
        }
        finally
        {
            _searchBtn.Enabled = true;
        }
    }

    async Task RunScreenScanAsync()
    {
        _scanBtn.Enabled = false;
        _liveStatus.Text = "Scanning Brawlhalla loading screen…";
        try
        {
            var (ok, msg) = await _scout.ScoutScreenNowAsync();
            _liveStatus.Text = msg;
            if (ok) RefreshLiveMatchCards();
        }
        finally
        {
            _scanBtn.Enabled = true;
        }
    }

    async Task LoadSessionAsync()
    {
        if (string.IsNullOrWhiteSpace(_getConfig().Token))
        {
            _sessSub.Text = "Connect your HallaStats account to track live sessions.";
            _sessScroll.SetItems([]);
            FitHeightToActiveTab(forceAutoFit: true);
            return;
        }
        _sessSub.Text = "Refreshing session…";
        try
        {
            var s = await _api.GetSessionAsync();
            if (IsDisposed) return;

            var who = s.Name ?? "Your session";
            var reg = string.IsNullOrWhiteSpace(s.Region) ? "" : $" · {s.Region}";
            var pk = s.PeakElo is int pke && pke > 0 ? $" · Peak {pke:N0}" : "";
            _sessSub.Text = $"{who}{reg}{pk}";
            _sessRecord.Text = $"{s.SessionWins}W - {s.SessionLosses}L";
            _sessRecord.ForeColor = s.SessionWins >= s.SessionLosses ? OverlayTheme.AccentGreen : OverlayTheme.AccentRed;

            _sessElo.Text = s.Elo is int elo ? $"{elo:N0}" : "Unranked";
            _sessElo.ForeColor = OverlayTheme.AccentCyan;

            _sessGrade.Text = !string.IsNullOrWhiteSpace(s.AvgGrade)
                ? (s.AvgScore is int sc ? $"{s.AvgGrade} ({sc})" : $"Grade {s.AvgGrade}")
                : "—";
            _sessGrade.ForeColor = !string.IsNullOrWhiteSpace(s.AvgGrade) ? EsportsCardPanel.GradeColor(s.AvgGrade!) : OverlayTheme.TextMuted;

            if (s.Streak >= 2) { _sessStreak.Text = $"🔥 {s.Streak}W Streak"; _sessStreak.ForeColor = OverlayTheme.AccentGreen; }
            else if (s.Streak <= -3) { _sessStreak.Text = $"⚠ {Math.Abs(s.Streak)}L Tilt"; _sessStreak.ForeColor = OverlayTheme.AccentRed; }
            else if (s.Streak <= -2) { _sessStreak.Text = $"{Math.Abs(s.Streak)}L Slide"; _sessStreak.ForeColor = OverlayTheme.AccentAmber; }
            else if (s.Streak == 1) { _sessStreak.Text = "1W"; _sessStreak.ForeColor = OverlayTheme.AccentGreen; }
            else if (s.Streak == -1) { _sessStreak.Text = "1L"; _sessStreak.ForeColor = OverlayTheme.AccentAmber; }
            else { _sessStreak.Text = "Fresh"; _sessStreak.ForeColor = OverlayTheme.TextMuted; }

            var rowW = Math.Max(S(580), ClientSize.Width - _sessionPane.Padding.Horizontal - Padding.Horizontal);
            var items = new List<Control>();
            if (s.RecentMatches.Count == 0)
            {
                items.Add(new Label
                {
                    Text = "No matches in the last 4 hours — finish a match and auto-upload populates your live session here.",
                    ForeColor = OverlayTheme.TextMuted,
                    MaximumSize = new Size(rowW - 8, 0),
                    AutoSize = true,
                    Padding = new Padding(2, S(10), 2, S(8)),
                });
            }
            else
            {
                foreach (var m in s.RecentMatches) items.Add(BuildMatchRow(m, rowW));
            }
            _sessScroll.SetItems(items);
            FitHeightToActiveTab(forceAutoFit: true);
        }
        catch (Exception ex)
        {
            _sessSub.Text = $"Could not load session: {ex.Message}";
        }
    }

    Control BuildMatchRow(SessionMatchItem m, int width)
    {
        var rowH = S(44);
        var row = new RoundedMatchRow(m, width, rowH, () =>
        {
            HideAndRestoreFocus(restoreFocus: false);
            _onOpenMainPath($"/match/{m.Id}");
        });
        return row;
    }

    static string FormatAgo(string? iso)
    {
        if (string.IsNullOrWhiteSpace(iso) || !DateTime.TryParse(iso, out var dt)) return "";
        var mins = Math.Max(0, (int)(DateTime.UtcNow - dt.ToUniversalTime()).TotalMinutes);
        if (mins < 1) return "just now";
        if (mins < 60) return $"{mins}m ago";
        return $"{mins / 60}h {mins % 60}m ago";
    }

    void RestoreSavedSizeIfUserSized()
    {
        var saved = _getConfig().HudBounds;
        if (saved == null || !saved.UserSized) return;
        var wa = Screen.PrimaryScreen!.WorkingArea;
        var w = Math.Clamp(saved.Width, MinimumSize.Width, wa.Width - 40);
        var h = Math.Clamp(saved.Height, MinimumSize.Height, (int)(wa.Height * 0.88));
        _programmaticResize = true;
        try { Size = new Size(w, h); }
        finally { _programmaticResize = false; }
        _userResizedWidth = true;
        _userResizedHeight = true;
    }

    void PositionNearActiveScreen(IntPtr refHwnd)
    {
        var saved = _getConfig().HudBounds;
        var screen = refHwnd != IntPtr.Zero ? Screen.FromHandle(refHwnd) : Screen.PrimaryScreen;
        var wa = (screen ?? Screen.PrimaryScreen)!.WorkingArea;
        if (saved != null)
        {
            var pt = new Point(saved.X, saved.Y);
            if (Screen.AllScreens.Any(s => s.WorkingArea.Contains(pt)))
            {
                Location = new Point(
                    Math.Clamp(pt.X, wa.Left + 8, Math.Max(wa.Left + 8, wa.Right - Width - 8)),
                    Math.Clamp(pt.Y, wa.Top + 8, Math.Max(wa.Top + 8, wa.Bottom - Height - 8)));
                return;
            }
        }
        Location = new Point(wa.Left + (wa.Width - Width) / 2, wa.Top + Math.Max(24, (wa.Height - Height) / 3));
    }

    void SaveBounds()
    {
        try
        {
            var cfg = _getConfig();
            cfg.HudBounds = new WindowRect
            {
                X = Left,
                Y = Top,
                Width = Width,
                Height = Height,
                UserSized = _userResizedWidth || _userResizedHeight,
            };
            cfg.Save();
        }
        catch { }
    }

    public void ForceClose()
    {
        _allowClose = true;
        if (!IsDisposed) Close();
    }

    sealed class RoundedMatchRow : Control
    {
        static readonly Font FontTitle = new("Segoe UI", 9.5f, FontStyle.Bold);
        static readonly Font FontBadge = new("Segoe UI", 8.6f, FontStyle.Bold);
        static readonly Font FontSub = new("Segoe UI", 8.2f);
        readonly SessionMatchItem _m;
        bool _hover;

        public RoundedMatchRow(SessionMatchItem m, int width, int height, Action onClick)
        {
            _m = m;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            DoubleBuffered = true;
            Size = new Size(width, height);
            BackColor = OverlayTheme.BgWindow;
            Cursor = Cursors.Hand;
            Click += (_, _) => onClick();
        }

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _hover = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hover = false; Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            var s = DeviceDpi > 0 ? DeviceDpi / 96f : 1f;

            var resCol = _m.Won switch { true => OverlayTheme.AccentGreen, false => OverlayTheme.AccentRed, null => OverlayTheme.TextMuted };
            var bounds = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            OverlayTheme.FillRoundedSolid(
                g, bounds, 10f * s,
                _hover ? Color.FromArgb(22, 36, 68) : OverlayTheme.BgCardBot,
                _hover ? OverlayTheme.AccentCyan : OverlayTheme.BorderSubtle, 1f);

            var badgeR = new RectangleF(10f * s, (Height - 24f * s) / 2f, 26f * s, 24f * s);
            OverlayTheme.FillRoundedSolid(g, badgeR, 7f * s, resCol, resCol, 1f);
            OverlayTheme.DrawCenteredText(g, _m.Won switch { true => "W", false => "L", null => "·" }, FontBadge, Color.FromArgb(8, 14, 28), badgeR);

            var agoW = 76f * s;
            var gradeW = 92f * s;
            var agoR = new RectangleF(Width - agoW - 10f * s, 0, agoW, Height);
            var gradeR = new RectangleF(agoR.Left - gradeW - 4f * s, 0, gradeW, Height);
            var titleR = new RectangleF(badgeR.Right + 10f * s, 0, Math.Max(40f, gradeR.Left - badgeR.Right - 14f * s), Height);

            using (var tb = new SolidBrush(OverlayTheme.TextPrimary))
            using (var sf = new StringFormat { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
                g.DrawString($"{_m.Legend ?? "Match"} vs {_m.OpponentName ?? "Opponent"}", FontTitle, tb, titleR, sf);

            var gradeTxt = !string.IsNullOrWhiteSpace(_m.Grade) ? (_m.Score is int sc ? $"{_m.Grade} ({sc})" : _m.Grade!) : "Queued";
            var gradeCol = !string.IsNullOrWhiteSpace(_m.Grade) ? EsportsCardPanel.GradeColor(_m.Grade!) : OverlayTheme.TextMuted;
            using (var gb = new SolidBrush(gradeCol))
            using (var gsf = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap })
                g.DrawString(gradeTxt, FontBadge, gb, gradeR, gsf);

            using (var ab = new SolidBrush(OverlayTheme.TextMuted))
            using (var asf = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap })
                g.DrawString(FormatAgo(_m.PlayedAt), FontSub, ab, agoR, asf);
        }
    }

    sealed class DarkScrollPanel : Panel
    {
        readonly Panel _inner;
        int _scrollY;
        int _totalH;

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public int ItemGap { get; set; } = 10;
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public int TopPadding { get; set; } = 6;
        public int TotalContentHeight => _totalH;

        public DarkScrollPanel()
        {
            AutoScroll = false;
            DoubleBuffered = true;
            _inner = new Panel { Location = Point.Empty, BackColor = Color.Transparent };
            Controls.Add(_inner);
            Resize += (_, _) => ReflowChildren();
        }

        public void SetItems(List<Control> items)
        {
            _scrollY = 0;
            _inner.SuspendLayout();
            foreach (Control old in _inner.Controls) old.Dispose();
            _inner.Controls.Clear();
            foreach (var c in items)
            {
                c.MouseWheel += HandleChildWheel;
                _inner.Controls.Add(c);
            }
            _inner.ResumeLayout();
            ReflowChildren();
        }

        public void ReflowChildren()
        {
            var availW = Math.Max(200, ClientSize.Width - 6);
            int y = TopPadding;
            foreach (Control c in _inner.Controls)
            {
                if (c is EsportsCardPanel card)
                {
                    card.ReflowWidth(availW);
                }
                else if (c is LastMatchBreakdownPanel lm)
                {
                    lm.ReflowWidth(availW);
                }
                else if (c is LastMatchAnalysingPanel la)
                {
                    la.ReflowWidth(availW);
                }
                else if (c is Label lbl)
                {
                    lbl.MaximumSize = new Size(availW - 4, 0);
                }
                else
                {
                    c.Width = availW;
                }
                c.Location = new Point(0, y);
                y += c.Height + ItemGap;
            }
            _totalH = _inner.Controls.Count > 0 ? y - ItemGap + 4 : 0;
            _inner.Size = new Size(availW, Math.Max(_totalH, ClientSize.Height));
            ClampScroll();
            Invalidate();
        }

        void HandleChildWheel(object? sender, MouseEventArgs e) => OnMouseWheel(e);

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            var maxScroll = Math.Max(0, _totalH - ClientSize.Height);
            if (maxScroll <= 0) return;
            _scrollY = Math.Clamp(_scrollY - e.Delta / 2, 0, maxScroll);
            _inner.Top = -_scrollY;
            Invalidate();
        }

        void ClampScroll()
        {
            var maxScroll = Math.Max(0, _totalH - ClientSize.Height);
            _scrollY = Math.Clamp(_scrollY, 0, maxScroll);
            _inner.Top = -_scrollY;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var maxScroll = _totalH - ClientSize.Height;
            if (maxScroll <= 2 || ClientSize.Height <= 20) return;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            var trackH = ClientSize.Height - 8;
            var thumbH = Math.Max(28, (int)(trackH * (ClientSize.Height / (double)_totalH)));
            var thumbY = 4 + (int)((trackH - thumbH) * (_scrollY / (double)maxScroll));
            using var path = OverlayTheme.RoundedRect(new RectangleF(Width - 5, thumbY, 4, thumbH), 2f);
            using var b = new SolidBrush(Color.FromArgb(110, 56, 189, 248));
            e.Graphics.FillPath(b, path);
        }
    }

    /// <summary>
    /// Full persistent post-match breakdown card rendered in Alt+T -> LAST MATCH tab.
    /// Features All-Player Switcher Pills (team-colored, 1-click player switching), Hero PFP/Grade/Badges,
    /// 6-tile Match Stats grid, Weapon Performance bars + BEST WEAPON badge, 8-Way + Spot Native Dodge Compass,
    /// and Top Match Habits — styled in HallaStats' Valhalla Midnight Navy palette.
    /// </summary>
    internal sealed class LastMatchBreakdownPanel : Control
    {
        static readonly Font FOutcome = new("Segoe UI", 12.8f, FontStyle.Bold);
        static readonly Font FGrade = new("Segoe UI", 20f, FontStyle.Bold);
        static readonly Font FNum = new("Cascadia Mono", 11.4f, FontStyle.Bold);
        static readonly Font FStatLbl = new("Segoe UI", 6.8f, FontStyle.Bold);
        static readonly Font FSecHead = new("Segoe UI", 7.1f, FontStyle.Bold);
        static readonly Font FPill = new("Segoe UI", 7.3f, FontStyle.Bold);
        static readonly Font FSub = new("Segoe UI", 8.4f, FontStyle.Regular);
        static readonly Font FHabit = new("Segoe UI", 8.1f, FontStyle.Bold);
        static readonly Font FAvatar = new("Segoe UI", 12f, FontStyle.Bold);
        static readonly Font FWepName = new("Segoe UI", 8.8f, FontStyle.Bold);
        static readonly Font FCompassDir = new("Segoe UI", 6.4f, FontStyle.Bold);
        static readonly Font FCompassPct = new("Cascadia Mono", 6.5f, FontStyle.Bold);
        static readonly Font FCompassSpot = new("Cascadia Mono", 7.8f, FontStyle.Bold);

        readonly RecapResult _r;
        readonly List<RecapPlayer> _players;
        readonly Action? _onHeightChanged;
        readonly List<(int Index, RectangleF Rect)> _pillHits = new();
        int _selectedIdx;
        int _hoverIdx = -1;

        public int SelectedPlayerIndex => _selectedIdx;

        public LastMatchBreakdownPanel(RecapResult recap, int width, Action? onHeightChanged = null)
        {
            _r = recap;
            _onHeightChanged = onHeightChanged;
            _players = BuildPlayerList(recap);
            _selectedIdx = Math.Max(0, _players.FindIndex(p => p.SelfFlag));

            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            DoubleBuffered = true;
            BackColor = OverlayTheme.BgWindow;
            Width = width;
            Height = ComputeHeight(width, DpiScale);

            var allUrls = _players.Select(p => p.LegendIconUrl).Append(recap.LegendIconUrl).Append(recap.OpponentLegendIconUrl);
            _ = PortraitCache.PrefetchUrlsAsync(allUrls, () =>
            {
                if (!IsDisposed && IsHandleCreated)
                    try { BeginInvoke(Invalidate); } catch { }
            });
        }

        static List<RecapPlayer> BuildPlayerList(RecapResult r)
        {
            if (r.Players.Count > 0)
            {
                // Keep self first, then teammates, then opponents
                var self = r.Players.FirstOrDefault(p => p.SelfFlag);
                var selfTeam = self?.Team;
                return r.Players
                    .OrderBy(p => p.SelfFlag ? 0 : (p.IsTeammate || (selfTeam != null && p.Team == selfTeam)) ? 1 : 2)
                    .ThenBy(p => p.Slot ?? 99)
                    .ToList();
            }

            return
            [
                new RecapPlayer
                {
                    Name = "You",
                    IsSelf = true,
                    Won = r.Won,
                    Legend = r.Legend,
                    LegendIconUrl = r.LegendIconUrl,
                    Score = r.Score,
                    Grade = r.Grade,
                    Badges = r.Badges,
                    Stats = r.Stats,
                    WeaponBreakdown = r.WeaponBreakdown,
                    BestWeapon = r.BestWeapon,
                    DodgeDirections = r.DodgeDirections,
                    TopHabits = r.TopHabits,
                },
            ];
        }

        RecapPlayer ActivePlayer => _players[Math.Clamp(_selectedIdx, 0, _players.Count - 1)];

        bool IsAllied(RecapPlayer p)
        {
            if (p.SelfFlag || p.IsTeammate) return true;
            var self = _players.FirstOrDefault(x => x.SelfFlag);
            return self?.Team != null && p.Team != null && p.Team == self.Team;
        }

        string FormatPlayerPill(RecapPlayer p)
        {
            var prefix = p.SelfFlag ? "YOU" : IsAllied(p) ? "Teammate" : null;
            var nameOrLeg = p.SelfFlag
                ? (string.IsNullOrWhiteSpace(p.Legend) ? (string.IsNullOrWhiteSpace(p.Name) ? "You" : p.Name) : p.Legend!)
                : IsAllied(p)
                    ? (!string.IsNullOrWhiteSpace(p.Legend) ? p.Legend! : p.Name)
                    : (string.IsNullOrWhiteSpace(p.Name) ? (p.Legend ?? "Opponent") : p.Name);
            var core = prefix != null ? $"{prefix} · {nameOrLeg}" : nameOrLeg;
            return !string.IsNullOrWhiteSpace(p.Grade) ? $"{core} ({p.Grade})" : core;
        }

        public void SelectPlayer(int idx)
        {
            if (idx < 0 || idx >= _players.Count || idx == _selectedIdx) return;
            _selectedIdx = idx;
            Height = ComputeHeight(Width, DpiScale);
            Invalidate();
            _onHeightChanged?.Invoke();
        }

        float DpiScale => DeviceDpi > 0 ? DeviceDpi / 96f : 1f;

        public void ReflowWidth(int newWidth)
        {
            if (newWidth < 300) return;
            Width = newWidth;
            Height = ComputeHeight(newWidth, DpiScale);
            Invalidate();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            var hit = -1;
            foreach (var (idx, rect) in _pillHits)
            {
                if (rect.Contains(e.Location)) { hit = idx; break; }
            }
            if (hit != _hoverIdx)
            {
                _hoverIdx = hit;
                Cursor = hit >= 0 ? Cursors.Hand : Cursors.Default;
                Invalidate();
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (_hoverIdx != -1) { _hoverIdx = -1; Cursor = Cursors.Default; Invalidate(); }
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            if (e.Button != MouseButtons.Left) return;
            foreach (var (idx, rect) in _pillHits)
            {
                if (rect.Contains(e.Location))
                {
                    SelectPlayer(idx);
                    return;
                }
            }
        }

        int ComputeHeight(int width, float s)
        {
            int Px(float v) => (int)Math.Ceiling(v * s);
            var p = ActivePlayer;
            int h = Px(13); // top pad

            if (_players.Count > 1)
            {
                var pillRows = MeasurePlayerPillRows(width - Px(30), s);
                h += pillRows * Px(26) + Px(8);
            }

            h += Px(58); // compact hero strip
            if (p.Badges.Count > 0) h += Px(24);
            if (p.Stats != null)
            {
                var statCount = CountStats(p.Stats);
                var rows = statCount > 3 ? 2 : 1;
                h += Px(8 + rows * 44); // tight 3x2 borderless hairline bento grid
            }

            var hasWeapons = p.WeaponBreakdown.Count > 0 || !string.IsNullOrWhiteSpace(p.BestWeapon);
            var hasDodge = p.DodgeDirections != null && p.DodgeDirections.HasAnyData();
            if (hasWeapons || hasDodge)
                h += Px(156); // 2-column Weapon Performance + Radial Octagon Dodge Compass

            if (p.TopHabits.Count > 0)
                h += Px(18) + Math.Min(3, p.TopHabits.Count) * Px(24);

            return h + Px(12);
        }

        int MeasurePlayerPillRows(int innerW, float s)
        {
            using var bmp = new Bitmap(1, 1);
            using var g = Graphics.FromImage(bmp);
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            float x = 0;
            int rows = 1;
            foreach (var p in _players)
            {
                var w = g.MeasureString(FormatPlayerPill(p), FPill).Width + 18f * s;
                if (x > 0 && x + w > innerW) { rows++; x = 0; }
                x += w + 6f * s;
            }
            return Math.Min(3, rows);
        }

        static int CountStats(RecapStats st)
        {
            int n = 0;
            if (st.DamageDealt != null) n++;
            if (st.DamageTaken != null) n++;
            if (st.Accuracy != null) n++;
            if (st.NeutralWinPct != null) n++;
            if (st.DmgPerOpening != null) n++;
            if (st.Kos != null || st.Falls != null) n++;
            return n;
        }

        static int MeasureHabitRows(List<string> habits, int innerW, float s)
        {
            using var bmp = new Bitmap(1, 1);
            using var g = Graphics.FromImage(bmp);
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            float x = 0;
            int rows = 1;
            foreach (var raw in habits.Take(3))
            {
                var w = g.MeasureString(OverlayTheme.FriendlyHabit(raw), FHabit).Width + 18f * s;
                if (x > 0 && x + w > innerW) { rows++; x = 0; }
                x += w + 6f * s;
            }
            return Math.Min(3, rows);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;

            var s = DpiScale;
            var p = ActivePlayer;
            var won = p.Won ?? (IsAllied(p) ? _r.Won : (_r.Won.HasValue ? !_r.Won.Value : (bool?)null));
            var grade = string.IsNullOrWhiteSpace(p.Grade) ? "—" : p.Grade!;
            var gradeCol = string.IsNullOrWhiteSpace(p.Grade) ? OverlayTheme.TextMuted : EsportsCardPanel.GradeColor(grade);
            var outcomeCol = won switch { true => OverlayTheme.AccentGreen, false => OverlayTheme.AccentRed, null => OverlayTheme.AccentCyan };

            var bounds = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
            OverlayTheme.DrawObsidianCard(g, bounds, 10f * s, outcomeCol, glowAlpha: 28f);

            float left = 16f * s;
            float right = Width - 16f * s;
            float innerW = right - left;
            float y = 12f * s;

            // ---- ALL-PLAYER SWITCHER PILLS ----
            _pillHits.Clear();
            if (_players.Count > 1)
            {
                float px = left;
                float py = y;
                float ph = 22f * s;
                for (var i = 0; i < _players.Count; i++)
                {
                    var pl = _players[i];
                    var label = FormatPlayerPill(pl);
                    var pw = Math.Min(innerW, g.MeasureString(label, FPill).Width + 16f * s);
                    if (px > left && px + pw > right) { px = left; py += 26f * s; }
                    var pr = new RectangleF(px, py, pw, ph);
                    _pillHits.Add((i, pr));

                    var allied = IsAllied(pl);
                    var teamCol = allied ? OverlayTheme.AccentCyan : OverlayTheme.AccentRed;
                    var selected = i == _selectedIdx;
                    var hovered = i == _hoverIdx;

                    var fill = selected
                        ? teamCol
                        : hovered
                            ? Color.FromArgb(38, teamCol)
                            : Color.FromArgb(16, teamCol);
                    var border = selected ? Color.Transparent : Color.FromArgb(hovered ? 160 : 65, teamCol);
                    var fg = selected ? Color.FromArgb(6, 14, 24) : (allied ? OverlayTheme.AccentCyan : OverlayTheme.AccentRed);

                    OverlayTheme.FillRoundedSolid(g, pr, 6f * s, fill, border, border.A > 0 ? 1f : 0f);
                    OverlayTheme.DrawCenteredText(g, label, FPill, fg, pr);
                    px += pw + 5f * s;
                }
                y = py + ph + 10f * s;
            }

            // ---- COMPACT HERO STRIP: 48x48 PFP + VICTORY/DEFEAT + SUBTITLE + RADIAL GRADE EMBLEM ----
            var pfpSize = 48f * s;
            var pfpRect = new RectangleF(left, y, pfpSize, pfpSize);
            OverlayTheme.DrawLegendAvatar(g, p.LegendIconUrl, p.Legend ?? p.Name, pfpRect, 9f * s, gradeCol, outcomeCol, 1.8f * s, FAvatar);

            // Sharp esports Grade Emblem with subtle radial glow (NO boxy gold rectangle)
            var gbW = 74f * s;
            var gbH = 48f * s;
            var gbRect = new RectangleF(right - gbW, y, gbW, gbH);
            using (var gp = new GraphicsPath())
            {
                gp.AddEllipse(new RectangleF(gbRect.X + 4f * s, gbRect.Y - 2f * s, gbRect.Width - 8f * s, gbRect.Height + 4f * s));
                using var pgb = new PathGradientBrush(gp)
                {
                    CenterColor = Color.FromArgb(54, gradeCol),
                    SurroundColors = [Color.FromArgb(0, gradeCol)],
                };
                g.FillPath(pgb, gp);
            }
            OverlayTheme.DrawCenteredText(g, grade, FGrade, gradeCol, new RectangleF(gbRect.X, gbRect.Y - 2f * s, gbRect.Width, gbRect.Height * 0.68f));
            var scoreLbl = p.Score is int sc ? $"{sc}" : "GRADE";
            OverlayTheme.DrawCenteredText(g, scoreLbl, FCompassPct, OverlayTheme.TextMuted, new RectangleF(gbRect.X, gbRect.Y + gbRect.Height * 0.64f, gbRect.Width, gbRect.Height * 0.34f));

            var tx = pfpRect.Right + 12f * s;
            var tw = Math.Max(60f, gbRect.Left - tx - 8f * s);
            var outcomeTxt = p.SelfFlag
                ? (won switch { true => "VICTORY", false => "DEFEAT", null => "MATCH COMPLETE" })
                : $"{(string.IsNullOrWhiteSpace(p.Name) ? "PLAYER" : p.Name.ToUpperInvariant())} · {(won == true ? "WIN" : won == false ? "LOSS" : "MATCH")}";
            using (var ob = new SolidBrush(outcomeCol))
                g.DrawString(outcomeTxt, FOutcome, ob, new RectangleF(tx, y - 2f * s, tw, 23f * s), NoWrap());

            string line2;
            if (p.SelfFlag)
            {
                var oppPart = !string.IsNullOrWhiteSpace(_r.OpponentName)
                    ? (!string.IsNullOrWhiteSpace(_r.OpponentLegend) ? $"vs {_r.OpponentName} ({_r.OpponentLegend})" : $"vs {_r.OpponentName}")
                    : "";
                line2 = string.Join(" ", new[] { p.Legend, oppPart }.Where(x => !string.IsNullOrWhiteSpace(x)));
            }
            else
            {
                var role = IsAllied(p) ? "Teammate" : "Opponent";
                line2 = string.Join(" · ", new[] { role, p.Legend }.Where(x => !string.IsNullOrWhiteSpace(x)));
            }
            using (var l2b = new SolidBrush(OverlayTheme.TextPrimary))
                g.DrawString(line2, FSub, l2b, new RectangleF(tx, y + 21f * s, tw, 16f * s), NoWrap());

            var line3 = string.Join(" · ", new[] { _r.Map, _r.Mode }.Where(x => !string.IsNullOrWhiteSpace(x)));
            using (var l3b = new SolidBrush(OverlayTheme.TextDim))
                g.DrawString(line3, FStatLbl, l3b, new RectangleF(tx, y + 37f * s, tw, 13f * s), NoWrap());

            y += 56f * s;

            // ---- CONCISE SINGLE-LINE TAG CHIPS ----
            if (p.Badges.Count > 0)
            {
                float bx = left;
                float bh = 19f * s;
                foreach (var badge in p.Badges.Take(5))
                {
                    var bw = g.MeasureString(badge, FPill).Width + 12f * s;
                    if (bx + bw > right) break;
                    var br = new RectangleF(bx, y, bw, bh);
                    OverlayTheme.FillRoundedSolid(g, br, 5f * s, Color.FromArgb(18, OverlayTheme.AccentCyan), Color.FromArgb(65, OverlayTheme.AccentCyan), 1f);
                    OverlayTheme.DrawCenteredText(g, badge, FPill, OverlayTheme.AccentCyan, br);
                    bx += bw + 5f * s;
                }
                y += 25f * s;
            }

            // ---- FLAT HAIRLINE-DIVIDED 3x2 BENTO KPI GRID (ZERO NESTED BOX SOUP) ----
            if (p.Stats is { } st)
            {
                var tiles = new List<(string Lbl, string Val, Color Col)>();
                if (st.DamageDealt is int dd) tiles.Add(("DAMAGE DEALT", $"{dd:N0}", OverlayTheme.TextPrimary));
                if (st.DamageTaken is int dt) tiles.Add(("DAMAGE TAKEN", $"{dt:N0}", OverlayTheme.TextMuted));
                if (st.Accuracy is double acc) tiles.Add(("ACCURACY", $"{acc:0.0}%", acc >= 42 ? OverlayTheme.AccentGreen : OverlayTheme.AccentCyan));
                if (st.NeutralWinPct is double nw) tiles.Add(("NEUTRAL WIN", $"{nw:0.0}%", nw >= 52 ? OverlayTheme.AccentGreen : nw >= 45 ? OverlayTheme.AccentCyan : OverlayTheme.AccentGold));
                if (st.DmgPerOpening is double dpo) tiles.Add(("DMG / OPENING", $"{dpo:0.0}", OverlayTheme.AccentPurple));
                if (st.Kos is int || st.Falls is int) tiles.Add(("KOS · FALLS", $"{st.Kos ?? 0} · {st.Falls ?? 0}", OverlayTheme.TextPrimary));

                var cols = Math.Min(3, Math.Max(1, tiles.Count));
                var rowsUsed = Math.Max(1, (tiles.Count + cols - 1) / cols);
                var cellH = 42f * s;
                var gridR = new RectangleF(left, y, innerW, rowsUsed * cellH);
                OverlayTheme.FillRoundedSolid(g, gridR, 8f * s, Color.FromArgb(9, 255, 255, 255), OverlayTheme.HairlineDivider, 1f);

                using var divPen = new Pen(OverlayTheme.HairlineDivider, 1f);
                var colW = gridR.Width / cols;
                for (var c = 1; c < cols; c++)
                    g.DrawLine(divPen, gridR.X + c * colW, gridR.Top + 5f * s, gridR.X + c * colW, gridR.Bottom - 5f * s);
                for (var r = 1; r < rowsUsed; r++)
                    g.DrawLine(divPen, gridR.Left + 8f * s, gridR.Top + r * cellH, gridR.Right - 8f * s, gridR.Top + r * cellH);

                for (var i = 0; i < tiles.Count; i++)
                {
                    var cx = gridR.X + (i % cols) * colW + 12f * s;
                    var cy = gridR.Y + (i / cols) * cellH;
                    using (var lb = new SolidBrush(OverlayTheme.TextDim))
                        g.DrawString(tiles[i].Lbl, FStatLbl, lb, cx, cy + 5f * s);
                    using (var vb = new SolidBrush(tiles[i].Col))
                        g.DrawString(tiles[i].Val, FNum, vb, cx, cy + 17f * s);
                }
                y += gridR.Height + 10f * s;
            }

            // ---- 2-COLUMN VISUAL ROW: WEAPON PERFORMANCE + TACTICAL RADIAL OCTAGON DODGE COMPASS ----
            var hasWeapons = p.WeaponBreakdown.Count > 0 || !string.IsNullOrWhiteSpace(p.BestWeapon);
            var hasDodge = p.DodgeDirections != null && p.DodgeDirections.HasAnyData();
            if (hasWeapons || hasDodge)
            {
                var colGap = 10f * s;
                var panelH = 148f * s;
                var halfW = (innerW - colGap) / 2f;
                var wepRect = new RectangleF(left, y, halfW, panelH);
                var dodgeRect = new RectangleF(left + halfW + colGap, y, halfW, panelH);

                DrawWeaponPerformancePanel(g, p, wepRect, s);
                DrawDodgeCompassPanel(g, p.DodgeDirections, dodgeRect, s);
                y += panelH + 10f * s;
            }

            // ---- COMPACT TOP MATCH HABITS SCOUTING ROWS ----
            if (p.TopHabits.Count > 0)
            {
                using (var lb = new SolidBrush(OverlayTheme.TextDim))
                    g.DrawString("TOP MATCH HABITS", FSecHead, lb, left, y);
                y += 16f * s;

                foreach (var rawH in p.TopHabits.Take(3))
                {
                    var txt = OverlayTheme.FriendlyHabit(rawH);
                    var hr = new RectangleF(left, y, innerW, 21f * s);
                    OverlayTheme.FillRoundedSolid(g, hr, 5f * s, Color.FromArgb(12, OverlayTheme.AccentGold), Color.Transparent, 0f);
                    using (var lbar = new SolidBrush(Color.FromArgb(170, OverlayTheme.AccentGold)))
                        g.FillRectangle(lbar, hr.X, hr.Y + 3f * s, 2.2f * s, hr.Height - 6f * s);
                    var dot = 4.5f * s;
                    using (var db = new SolidBrush(OverlayTheme.AccentGold))
                        g.FillEllipse(db, hr.X + 9f * s, hr.Y + (hr.Height - dot) / 2f, dot, dot);
                    using var tb = new SolidBrush(OverlayTheme.TextPrimary);
                    using var sf = new StringFormat { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
                    g.DrawString(txt, FHabit, tb, new RectangleF(hr.X + 18f * s, hr.Y, hr.Width - 24f * s, hr.Height), sf);
                    y += 24f * s;
                }
            }
        }

        static void DrawWeaponPerformancePanel(Graphics g, RecapPlayer p, RectangleF r, float s)
        {
            OverlayTheme.FillRoundedSolid(g, r, 8f * s, Color.FromArgb(9, 255, 255, 255), OverlayTheme.HairlineDivider, 1f);
            float x0 = r.X + 11f * s;
            float xr = r.Right - 11f * s;
            float w = xr - x0;
            float y = r.Y + 9f * s;

            using (var hb = new SolidBrush(OverlayTheme.TextMuted))
                g.DrawString("WEAPON PERFORMANCE", FSecHead, hb, x0, y);

            var ordered = p.WeaponBreakdown
                .OrderByDescending(wp => wp.IsBest ? 1 : 0)
                .ThenByDescending(wp => wp.EffectiveDamage)
                .ToList();
            var mainTwo = ordered.Where(wp => !wp.DisplayName.Equals("Unarmed", StringComparison.OrdinalIgnoreCase)).Take(2).ToList();
            if (mainTwo.Count < 2)
                mainTwo = ordered.Take(2).ToList();

            var bestName = !string.IsNullOrWhiteSpace(p.BestWeapon)
                ? p.BestWeapon!
                : mainTwo.FirstOrDefault(wp => wp.EffectiveDamage > 0)?.DisplayName;

            if (!string.IsNullOrWhiteSpace(bestName))
            {
                var bwW = g.MeasureString("BEST WEAPON", FCompassDir).Width + 10f * s;
                var bwR = new RectangleF(xr - bwW, y - 1.5f * s, bwW, 15.5f * s);
                OverlayTheme.FillRoundedSolid(g, bwR, 4.5f * s, Color.FromArgb(22, OverlayTheme.AccentGreen), Color.FromArgb(85, OverlayTheme.AccentGreen), 1f);
                OverlayTheme.DrawCenteredText(g, "BEST WEAPON", FCompassDir, OverlayTheme.AccentGreen, bwR);
            }

            y += 22f * s;

            if (mainTwo.Count == 0)
            {
                using var mb = new SolidBrush(OverlayTheme.TextMuted);
                g.DrawString(!string.IsNullOrWhiteSpace(bestName) ? $"Best weapon: {bestName}" : "No weapon stats stored.", FSub, mb, new RectangleF(x0, y + 18f * s, w, 36f * s));
                return;
            }

            var maxDmg = Math.Max(1, mainTwo.Max(wp => wp.EffectiveDamage));
            for (var i = 0; i < mainTwo.Count; i++)
            {
                var wp = mainTwo[i];
                var dmg = wp.EffectiveDamage;
                var isZero = dmg <= 0;
                var isBest = !isZero && (wp.IsBest || (!string.IsNullOrWhiteSpace(bestName) && string.Equals(wp.DisplayName, bestName, StringComparison.OrdinalIgnoreCase)));

                // Real embedded weapon PNG icon (no literal ★ text star!)
                float nx = x0;
                var wepImg = AssetIcons.GetWeaponIcon(wp.DisplayName);
                if (wepImg != null)
                {
                    OverlayTheme.DrawIconFit(g, wepImg, new RectangleF(nx, y, 16f * s, 16f * s));
                    nx += 20f * s;
                }

                var metrics = new List<string> { $"{dmg:N0} dmg" };
                if (wp.EffectiveAccuracyPct is double acc) metrics.Add($"{acc:0}%");
                if (wp.Kos > 0) metrics.Add($"{wp.Kos} KO");
                var metricStr = string.Join(" · ", metrics);
                var mw = g.MeasureString(metricStr, FCompassPct).Width + 6f * s;

                using (var nb = new SolidBrush(isZero ? OverlayTheme.TextDim : isBest ? OverlayTheme.TextPrimary : OverlayTheme.TextMuted))
                    g.DrawString(wp.DisplayName, FWepName, nb, new RectangleF(nx, y - 0.5f * s, Math.Max(36f, xr - nx - mw), 17f * s), NoWrap());

                using (var mbs = new SolidBrush(isZero ? OverlayTheme.TextDim : isBest ? OverlayTheme.AccentGreen : OverlayTheme.TextMuted))
                using (var msf = new StringFormat { Alignment = StringAlignment.Far, FormatFlags = StringFormatFlags.NoWrap })
                    g.DrawString(metricStr, FCompassPct, mbs, new RectangleF(x0, y + 2f * s, w, 15f * s), msf);

                y += 20f * s;

                // Damage track — if damage == 0, render clean empty track (NO fake stub bar!)
                var barH = 6.5f * s;
                var trackR = new RectangleF(x0, y, w, barH);
                using (var tp = OverlayTheme.RoundedRect(trackR, barH / 2f))
                using (var tb = new SolidBrush(Color.FromArgb(18, 255, 255, 255)))
                    g.FillPath(tb, tp);

                if (dmg > 0)
                {
                    var ratio = Math.Clamp(dmg / (float)maxDmg, 0.04f, 1f);
                    var fillR = new RectangleF(x0, y, Math.Max(6f * s, w * ratio), barH);
                    using var fp = OverlayTheme.RoundedRect(fillR, barH / 2f);
                    using var fb = new LinearGradientBrush(
                        fillR,
                        isBest ? OverlayTheme.AccentCyan : Color.FromArgb(84, 130, 198),
                        isBest ? OverlayTheme.AccentGreen : Color.FromArgb(60, 96, 158),
                        LinearGradientMode.Horizontal);
                    g.FillPath(fb, fp);
                }

                y += 11f * s;

                // Secondary accuracy micro-bar
                if (wp.EffectiveAccuracyPct is double accPct)
                {
                    var accLbl = $"Acc {accPct:0.0}%";
                    using var ab = new SolidBrush(isZero ? OverlayTheme.TextDim : OverlayTheme.TextDim);
                    g.DrawString(accLbl, FCompassDir, ab, x0, y);

                    var miniX = x0 + 62f * s;
                    var miniW = Math.Max(30f * s, xr - miniX);
                    var miniR = new RectangleF(miniX, y + 4f * s, miniW, 3.5f * s);
                    using (var mp = OverlayTheme.RoundedRect(miniR, 1.8f * s))
                    using (var mb2 = new SolidBrush(Color.FromArgb(16, 255, 255, 255)))
                        g.FillPath(mb2, mp);
                    if (accPct > 0)
                    {
                        var afW = Math.Max(4f * s, miniW * (float)Math.Clamp(accPct / 100.0, 0.0, 1.0));
                        using var afp = OverlayTheme.RoundedRect(new RectangleF(miniR.X, miniR.Y, afW, miniR.Height), 1.8f * s);
                        using var afb = new SolidBrush(isZero ? Color.FromArgb(60, 255, 255, 255) : accPct >= 45 ? OverlayTheme.AccentGold : OverlayTheme.AccentCyan);
                        g.FillPath(afb, afp);
                    }
                }

                y += 22f * s;
            }
        }

        static void DrawDodgeCompassPanel(Graphics g, DodgeDirections? dd, RectangleF r, float s)
        {
            OverlayTheme.FillRoundedSolid(g, r, 8f * s, Color.FromArgb(9, 255, 255, 255), OverlayTheme.HairlineDivider, 1f);
            float x0 = r.X + 11f * s;
            float xr = r.Right - 11f * s;
            float w = xr - x0;
            float y = r.Y + 9f * s;

            using (var hb = new SolidBrush(OverlayTheme.TextMuted))
                g.DrawString("DODGE DIRECTIONS", FSecHead, hb, x0, y);

            if (dd == null || !dd.HasAnyData())
            {
                using var mb = new SolidBrush(OverlayTheme.TextMuted);
                g.DrawString("No dodge direction data stored.", FSub, mb, new RectangleF(x0, y + 36f * s, w, 36f * s));
                return;
            }

            if (dd.Total is int tot and > 0)
            {
                using var tb = new SolidBrush(OverlayTheme.TextDim);
                using var tsf = new StringFormat { Alignment = StringAlignment.Far, FormatFlags = StringFormatFlags.NoWrap };
                g.DrawString($"{tot}×", FCompassPct, tb, new RectangleF(x0, y, w, 14f * s), tsf);
            }

            var (spot, u, ur, rt, dr, d, dl, lt, ul, rel) = dd.ToPercentages();
            var entries = new (string Short, string Full, double Pct, double AngleDeg)[]
            {
                ("U",  "Up",                        u,  -90),
                ("UR", rel ? "Up-Away" : "UR",      ur, -45),
                ("R",  rel ? "Away" : "R",          rt,   0),
                ("DR", rel ? "Down-Away" : "DR",    dr,  45),
                ("D",  "Down",                      d,   90),
                ("DL", rel ? "Down-In" : "DL",      dl, 135),
                ("L",  rel ? "In" : "L",            lt, 180),
                ("UL", rel ? "Up-In" : "UL",        ul, 225),
            };

            var maxPct = Math.Max(1.0, Math.Max(spot, entries.Max(e => e.Pct)));

            // Tactical radial octagon compass (no flat floating sticker circles!)
            var cx = r.X + r.Width / 2f;
            var cy = r.Y + 75f * s;
            var outerR = 45f * s;
            var innerR = 17.5f * s;

            // Concentric hairline octagon & subtle radial spokes
            var octPts = new PointF[8];
            for (var i = 0; i < 8; i++)
            {
                var rad = (i * 45.0 - 90.0 - 22.5) * Math.PI / 180.0;
                octPts[i] = new PointF(cx + (float)(Math.Cos(rad) * outerR), cy + (float)(Math.Sin(rad) * outerR));
            }
            using (var octPen = new Pen(Color.FromArgb(26, 255, 255, 255), 1f))
                g.DrawPolygon(octPen, octPts);
            using (var midPen = new Pen(Color.FromArgb(14, 255, 255, 255), 1f))
                g.DrawEllipse(midPen, cx - outerR * 0.68f, cy - outerR * 0.68f, outerR * 1.36f, outerR * 1.36f);

            // 8 directional heat wedges (soft translucent heat-opacity fills proportional to usage %)
            for (var i = 0; i < 8; i++)
            {
                var ent = entries[i];
                var startDeg = (float)(ent.AngleDeg - 22.5);
                var sweepDeg = 45f;
                var heat = (float)Math.Clamp(ent.Pct / maxPct, 0.0, 1.0);
                var isTop = ent.Pct >= maxPct - 0.5 && ent.Pct > 0;

                if (ent.Pct > 0.5)
                {
                    var wedgeR = innerR + (outerR - innerR) * (0.38f + 0.62f * heat);
                    using var wp = new GraphicsPath();
                    wp.AddArc(cx - wedgeR, cy - wedgeR, wedgeR * 2f, wedgeR * 2f, startDeg, sweepDeg);
                    wp.AddArc(cx - innerR, cy - innerR, innerR * 2f, innerR * 2f, startDeg + sweepDeg, -sweepDeg);
                    wp.CloseFigure();

                    var wedgeCol = isTop ? OverlayTheme.AccentGold : OverlayTheme.AccentCyan;
                    var alpha = isTop ? 120 : (int)(26 + 74 * heat);
                    using var wb = new SolidBrush(Color.FromArgb(alpha, wedgeCol));
                    g.FillPath(wb, wp);
                    if (isTop)
                    {
                        using var wpen = new Pen(Color.FromArgb(200, wedgeCol), 1.2f);
                        g.DrawPath(wpen, wp);
                    }
                }

                // Subtle hairline spoke separating sectors
                var spRad = (ent.AngleDeg - 22.5) * Math.PI / 180.0;
                using var spPen = new Pen(Color.FromArgb(22, 255, 255, 255), 1f);
                g.DrawLine(spPen,
                    cx + (float)(Math.Cos(spRad) * innerR), cy + (float)(Math.Sin(spRad) * innerR),
                    cx + (float)(Math.Cos(spRad) * outerR), cy + (float)(Math.Sin(spRad) * outerR));

                // Clean tabular % + dir label positioned along sector midpoint
                var lblR = (innerR + outerR) * 0.55f;
                var rad = ent.AngleDeg * Math.PI / 180.0;
                var lx = cx + (float)(Math.Cos(rad) * lblR);
                var ly = cy + (float)(Math.Sin(rad) * lblR);
                var lr = new RectangleF(lx - 15f * s, ly - 9f * s, 30f * s, 18f * s);
                if (ent.Pct >= 1.0)
                {
                    var fg = isTop ? OverlayTheme.AccentGold : heat >= 0.45f ? OverlayTheme.TextPrimary : OverlayTheme.TextMuted;
                    OverlayTheme.DrawCenteredText(g, $"{Math.Round(ent.Pct)}%", FCompassPct, fg, lr);
                }
                else
                {
                    OverlayTheme.DrawCenteredText(g, ent.Short, FCompassDir, Color.FromArgb(70, 148, 163, 190), lr);
                }
            }

            // Center SPOT core
            var spotRect = new RectangleF(cx - innerR, cy - innerR, innerR * 2f, innerR * 2f);
            var spotHeat = (float)Math.Clamp(spot / maxPct, 0.0, 1.0);
            var spotTop = spot >= maxPct - 0.5 && spot > 0;
            var spotAccent = spotTop ? OverlayTheme.AccentGold : OverlayTheme.AccentCyan;
            var spotFill = spot > 0.5
                ? Color.FromArgb(spotTop ? 145 : (int)(32 + 78 * spotHeat), spotAccent)
                : OverlayTheme.BgCardMid;
            using (var sbg = new SolidBrush(OverlayTheme.BgWindow)) g.FillEllipse(sbg, spotRect);
            using (var sfb = new SolidBrush(spotFill)) g.FillEllipse(sfb, spotRect);
            using (var sbp = new Pen(spotTop ? OverlayTheme.AccentGold : Color.FromArgb(70, 255, 255, 255), spotTop ? 1.4f : 1f))
                g.DrawEllipse(sbp, spotRect);
            var spotFg = spotTop ? OverlayTheme.TextPrimary : OverlayTheme.TextPrimary;
            OverlayTheme.DrawCenteredText(g, "SPOT", FCompassDir, OverlayTheme.TextMuted, new RectangleF(spotRect.X, spotRect.Y + 3f * s, spotRect.Width, spotRect.Height * 0.40f));
            OverlayTheme.DrawCenteredText(g, $"{Math.Round(spot)}%", FCompassSpot, spotFg, new RectangleF(spotRect.X, spotRect.Y + spotRect.Height * 0.42f, spotRect.Width, spotRect.Height * 0.48f));

            // Top-2 summary underneath compass
            var ranked = entries.Select(e => (Name: e.Full, Pct: e.Pct))
                .Append((Name: "Spot", Pct: spot))
                .Where(x => x.Pct >= 1.0)
                .OrderByDescending(x => x.Pct)
                .Take(2)
                .Select(x => $"{x.Name} {Math.Round(x.Pct)}%")
                .ToList();
            if (ranked.Count > 0)
            {
                var summary = $"Top: {string.Join(" · ", ranked)}";
                var sumRect = new RectangleF(x0, r.Bottom - 18f * s, w, 14f * s);
                OverlayTheme.DrawCenteredText(g, summary, FPill, OverlayTheme.AccentGold, sumRect);
            }
        }

        static StringFormat NoWrap() => new() { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
    }

    sealed class LastMatchAnalysingPanel : Control
    {
        static readonly Font FHead = new("Segoe UI", 11.2f, FontStyle.Bold);
        static readonly Font FSub = new("Segoe UI", 8.8f);
        readonly List<ScoutPlayer> _opps;

        public LastMatchAnalysingPanel(List<ScoutPlayer> opps, int width)
        {
            _opps = opps;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            DoubleBuffered = true;
            BackColor = OverlayTheme.BgWindow;
            Width = width;
            Height = (int)Math.Ceiling(106 * DpiScale);
        }

        float DpiScale => DeviceDpi > 0 ? DeviceDpi / 96f : 1f;

        public void ReflowWidth(int newWidth)
        {
            if (newWidth < 300) return;
            Width = newWidth;
            Height = (int)Math.Ceiling(106 * DpiScale);
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            var s = DpiScale;

            var bounds = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            OverlayTheme.FillRoundedCard(g, bounds, 14f * s, OverlayTheme.BgCardTop, OverlayTheme.BgCardBot, OverlayTheme.BorderBright);

            var banner = new RectangleF(16f * s, 16f * s, Width - 32f * s, 34f * s);
            OverlayTheme.FillRoundedSolid(g, banner, 10f * s, Color.FromArgb(20, 40, 74), OverlayTheme.AccentCyan, 1f);
            OverlayTheme.DrawCenteredText(g, "● Analysing match…", FHead, OverlayTheme.AccentCyan, banner);

            var oppText = _opps.Count > 0
                ? $"vs {string.Join(" & ", _opps.Select(o => o.Name ?? o.QueryName))} · "
                : "";
            using var mb = new SolidBrush(OverlayTheme.TextMuted);
            g.DrawString(
                $"{oppText}Your Grade, Score, Badges, Stats & Match Habits will appear here live once analysis finishes.",
                FSub, mb, new RectangleF(18f * s, 60f * s, Width - 36f * s, 36f * s));
        }
    }

    sealed class StakesHeaderPanel : Control
    {
        static readonly Font FontTiny = new("Segoe UI", 6.8f, FontStyle.Bold);
        static readonly Font FontMain = new("Segoe UI", 8.9f, FontStyle.Bold);
        static readonly Font FontNum = new("Cascadia Mono", 9.0f, FontStyle.Bold);

        string _selfName = "You";
        int? _selfElo;
        string _oppSummary = "Opponent";
        ScoutPredictedElo? _stakes;

        public StakesHeaderPanel()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            DoubleBuffered = true;
            BackColor = OverlayTheme.BgWindow;
        }

        public void SetMatchup(string selfName, int? selfElo, string oppSummary, ScoutPredictedElo? stakes)
        {
            _selfName = selfName;
            _selfElo = selfElo;
            _oppSummary = oppSummary;
            _stakes = stakes;
            Invalidate();
        }

        static string? InferTierFromElo(int? elo) => elo switch
        {
            >= 2000 => "Diamond",
            >= 1680 => "Platinum",
            >= 1390 => "Gold",
            >= 1130 => "Silver",
            >= 910 => "Bronze",
            > 0 => "Tin",
            _ => null,
        };

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            var s = DeviceDpi > 0 ? DeviceDpi / 96f : 1f;

            var r = new RectangleF(0.5f, 2f * s, Width - 1f, Height - 6f * s);
            OverlayTheme.FillRoundedSolid(g, r, 7f * s, Color.FromArgb(12, 255, 255, 255), OverlayTheme.HairlineDivider, 1f);

            var cy = r.Y + r.Height / 2f;
            var pad = 10f * s;

            // Left: YOU + subtle tier icon + Elo
            float lx = r.Left + pad;
            using (var lb = new SolidBrush(OverlayTheme.TextDim))
            using (var lsf = new StringFormat { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap })
                g.DrawString("YOU", FontTiny, lb, new RectangleF(lx, r.Y, 28f * s, r.Height), lsf);
            lx += 27f * s;

            var selfTier = InferTierFromElo(_selfElo);
            if (selfTier != null)
            {
                var tImg = AssetIcons.GetTierIcon(selfTier);
                if (tImg != null)
                {
                    OverlayTheme.DrawIconFit(g, tImg, new RectangleF(lx, cy - 8f * s, 15f * s, 16f * s));
                    lx += 17f * s;
                }
            }

            var leftText = _selfElo is int se ? $"{_selfName} {se:N0}" : _selfName;
            using (var tb = new SolidBrush(OverlayTheme.AccentCyan))
            using (var lsf = new StringFormat { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
                g.DrawString(leftText, FontMain, tb, new RectangleF(lx, r.Y, r.Width * 0.36f, r.Height), lsf);

            // Right: OPPONENT
            using (var rsf = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
            using (var tb = new SolidBrush(OverlayTheme.TextPrimary))
                g.DrawString(_oppSummary, FontMain, tb, new RectangleF(r.Left + r.Width * 0.62f, r.Y, r.Width * 0.38f - pad, r.Height), rsf);

            // Center: sleek compact "+2 / -30" delta pill
            var midW = Math.Min(132f * s, r.Width * 0.28f);
            var midR = new RectangleF(r.Left + (r.Width - midW) / 2f, r.Top + 4f * s, midW, r.Height - 8f * s);
            OverlayTheme.FillRoundedSolid(g, midR, 5.5f * s, OverlayTheme.BgWindow, OverlayTheme.HairlineRim, 1f);

            if (_stakes is { } st)
            {
                var gain = $"+{st.WinGain}";
                var sep = " / ";
                var drop = $"-{st.LossDrop}";
                var w1 = g.MeasureString(gain, FontNum).Width;
                var w2 = g.MeasureString(sep, FontTiny).Width;
                var w3 = g.MeasureString(drop, FontNum).Width;
                var startX = midR.X + (midR.Width - (w1 + w2 + w3 - 8f * s)) / 2f;
                var ty = midR.Y + (midR.Height - 15f * s) / 2f;

                using (var gb = new SolidBrush(OverlayTheme.AccentGreen)) g.DrawString(gain, FontNum, gb, startX, ty);
                using (var sb = new SolidBrush(OverlayTheme.TextDim)) g.DrawString(sep, FontTiny, sb, startX + w1 - 4f * s, ty + 2f * s);
                using (var db = new SolidBrush(OverlayTheme.AccentRed)) g.DrawString(drop, FontNum, db, startX + w1 + w2 - 7f * s, ty);
            }
            else
            {
                OverlayTheme.DrawCenteredText(g, "VS", FontTiny, OverlayTheme.TextMuted, midR);
            }
        }
    }

    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] static extern bool IsWindow(IntPtr hWnd);
    [DllImport("user32.dll")] static extern bool ReleaseCapture();
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr hWnd, int msg, int wParam, int lParam);
}

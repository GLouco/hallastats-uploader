using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using HallaStatsUploader.Scout;

namespace HallaStatsUploader;

/// <summary>
/// Valorant-Tracker-style Alt+T Tactical HUD (100% native GDI+ WinForms — 0 WebView2 processes, instant toggle).
/// Fully DPI-aware (1080p/1440p/4K), edge/corner drag-resizable via WM_NCHITTEST, auto-fits tightly to active tab
/// content up to 82% of monitor height (ZERO bright white Windows scrollbars — uses clean dark mouse-wheel scrolling
/// only if content exceeds viewport), and displays clear non-duplicated "RANKED ELO: Win +X / Loss -Y" stakes.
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

    static readonly Color BgDark = Color.FromArgb(9, 15, 30);
    static readonly Color HeaderBg = Color.FromArgb(14, 23, 45);
    static readonly Color PanelBg = Color.FromArgb(15, 25, 48);
    static readonly Color BorderCol = Color.FromArgb(46, 78, 130);
    static readonly Color TextMain = Color.FromArgb(242, 247, 255);
    static readonly Color TextMuted = Color.FromArgb(148, 168, 204);
    static readonly Color AccentCyan = Color.FromArgb(34, 211, 238);
    static readonly Color AccentGreen = Color.FromArgb(52, 211, 153);
    static readonly Color AccentRed = Color.FromArgb(248, 113, 113);
    static readonly Color AccentAmber = Color.FromArgb(251, 191, 36);

    readonly Func<Config> _getConfig;
    readonly Api _api;
    readonly ScoutController _scout;
    readonly Action<string> _onOpenMainPath;
    readonly Action _onOpenCodexOverlay;
    readonly Action _onOpenQueueOverlay;

    readonly Panel _header;
    readonly Label _footer;
    readonly Button _tabLive;
    readonly Button _tabSession;
    readonly Button _tabCombos;
    readonly Panel _livePane;
    readonly Panel _sessionPane;
    readonly Panel _combosPane;

    // Live Match tab controls
    readonly Panel _searchBar;
    readonly TextBox _searchBox;
    readonly Button _searchBtn;
    readonly Button _scanBtn;
    readonly Label _liveStatus;
    readonly StakesHeaderPanel _stakesBar;
    readonly DarkScrollPanel _liveScroll;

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
        Action<string> onOpenMainPath,
        Action onOpenCodexOverlay,
        Action onOpenQueueOverlay)
    {
        _getConfig = getConfig;
        _api = api;
        _scout = scout;
        _onOpenMainPath = onOpenMainPath;
        _onOpenCodexOverlay = onOpenCodexOverlay;
        _onOpenQueueOverlay = onOpenQueueOverlay;

        Text = "HallaStats Tactical HUD";
        FormBorderStyle = FormBorderStyle.None;
        TopMost = true;
        ShowInTaskbar = false;
        KeyPreview = true;
        DoubleBuffered = true;
        BackColor = BgDark;
        ForeColor = TextMain;
        Font = new Font("Segoe UI", 9.5f);
        Opacity = 0.96;
        Padding = new Padding(2);

        var s = DpiScale;
        int Px(float v) => (int)Math.Round(v * s);

        MinimumSize = new Size(Px(620), Px(340));
        Size = new Size(Px(680), Px(400));

        // ---- TOP HEADER ----
        _header = new Panel
        {
            Dock = DockStyle.Top,
            Height = Px(44),
            BackColor = HeaderBg,
            Padding = new Padding(Px(12), 0, Px(8), 0),
            Cursor = Cursors.SizeAll,
        };
        _header.MouseDown += DragStart;
        _header.Paint += (_, e) =>
        {
            using var pen = new Pen(BorderCol);
            e.Graphics.DrawLine(pen, 0, _header.Height - 1, _header.Width, _header.Height - 1);
        };

        var brand = new Label
        {
            Text = "HALLASTATS",
            ForeColor = AccentCyan,
            Font = new Font("Segoe UI", 10f, FontStyle.Bold),
            AutoSize = true,
            Location = new Point(Px(12), Px(12)),
            Cursor = Cursors.SizeAll,
        };
        brand.MouseDown += DragStart;

        var tabsFlow = new FlowLayoutPanel
        {
            Location = new Point(Px(122), Px(8)),
            AutoSize = true,
            WrapContents = false,
            BackColor = Color.Transparent,
        };
        _tabLive = MakeTabBtn("Live Match", Px(28), () => SelectTab(0));
        _tabSession = MakeTabBtn("Session", Px(28), () => SelectTab(1));
        _tabCombos = MakeTabBtn("Combos", Px(28), () => SelectTab(2));
        tabsFlow.Controls.AddRange([_tabLive, _tabSession, _tabCombos]);

        var rightBtns = new FlowLayoutPanel
        {
            Dock = DockStyle.Right,
            AutoSize = true,
            WrapContents = false,
            Padding = new Padding(0, Px(8), 0, 0),
            BackColor = Color.Transparent,
        };
        var fullBtn = MakeMiniBtn("Full App", Px(78), Px(27), () => { HideAndRestoreFocus(restoreFocus: false); _onOpenMainPath("/"); });
        var closeBtn = MakeMiniBtn("×", Px(28), Px(27), () => HideAndRestoreFocus());
        rightBtns.Controls.AddRange([fullBtn, closeBtn]);

        _header.Controls.Add(rightBtns);
        _header.Controls.Add(tabsFlow);
        _header.Controls.Add(brand);

        // ---- TAB 1: LIVE MATCH ----
        _livePane = new Panel { Dock = DockStyle.Fill, Padding = new Padding(Px(14), Px(10), Px(14), Px(8)), BackColor = BgDark };
        _searchBar = new Panel { Dock = DockStyle.Top, Height = Px(34), BackColor = Color.Transparent };
        _searchBox = new TextBox
        {
            Location = new Point(0, Px(3)),
            Width = Px(410),
            BackColor = PanelBg,
            ForeColor = TextMain,
            BorderStyle = BorderStyle.FixedSingle,
            PlaceholderText = "Scout player (e.g. zjon906:Caspian or Froidement) + Enter…",
            Font = new Font("Segoe UI", 9.5f),
        };
        _searchBox.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                _ = RunManualSearchAsync();
            }
        };
        _searchBtn = MakeAccentBtn("Scout", Px(72), Px(28), () => _ = RunManualSearchAsync());
        _scanBtn = MakeMiniBtn("Scout Screen (Alt+S)", Px(152), Px(28), () => _ = RunScreenScanAsync());
        _searchBar.Controls.AddRange([_searchBox, _searchBtn, _scanBtn]);

        _liveStatus = new Label
        {
            Dock = DockStyle.Top,
            Height = Px(22),
            ForeColor = TextMuted,
            Font = new Font("Segoe UI", 8.4f),
            Text = "Auto-scouts Brawlhalla loading screens · Type Name or Name:Legend above.",
        };

        _stakesBar = new StakesHeaderPanel
        {
            Dock = DockStyle.Top,
            Height = Px(52),
            Visible = false,
        };

        _liveScroll = new DarkScrollPanel
        {
            Dock = DockStyle.Fill,
            BackColor = BgDark,
            ItemGap = Px(10),
            TopPadding = Px(6),
        };

        _livePane.Controls.Add(_liveScroll);
        _livePane.Controls.Add(_stakesBar);
        _livePane.Controls.Add(_liveStatus);
        _livePane.Controls.Add(_searchBar);

        // ---- TAB 2: SESSION ----
        _sessionPane = new Panel { Dock = DockStyle.Fill, Padding = new Padding(Px(14), Px(10), Px(14), Px(8)), BackColor = BgDark, Visible = false };
        _sessHeader = new Panel { Dock = DockStyle.Top, Height = Px(30), BackColor = Color.Transparent };
        _sessSub = new Label
        {
            Text = "Today's active session",
            ForeColor = TextMuted,
            Font = new Font("Segoe UI", 9f, FontStyle.Bold),
            AutoSize = true,
            Location = new Point(0, Px(5)),
        };
        var refreshSess = MakeMiniBtn("↻ Refresh", Px(86), Px(26), () => _ = LoadSessionAsync());
        refreshSess.Dock = DockStyle.Right;
        _sessHeader.Controls.Add(refreshSess);
        _sessHeader.Controls.Add(_sessSub);

        _kpiRow = new Panel { Dock = DockStyle.Top, Height = Px(70), BackColor = Color.Transparent, Padding = new Padding(0, Px(4), 0, Px(6)) };
        (_sessRecord, var kpi1) = MakeKpiTile("RECORD", "0W - 0L", Px(60));
        (_sessElo, var kpi2) = MakeKpiTile("CURRENT ELO", "—", Px(60));
        (_sessGrade, var kpi3) = MakeKpiTile("AVG GRADE", "—", Px(60));
        (_sessStreak, var kpi4) = MakeKpiTile("MOMENTUM", "—", Px(60));
        _kpiTiles.AddRange([kpi1, kpi2, kpi3, kpi4]);
        _kpiRow.Controls.AddRange([kpi1, kpi2, kpi3, kpi4]);

        _sessScroll = new DarkScrollPanel
        {
            Dock = DockStyle.Fill,
            BackColor = BgDark,
            ItemGap = Px(6),
            TopPadding = Px(4),
        };

        _sessionPane.Controls.Add(_sessScroll);
        _sessionPane.Controls.Add(_kpiRow);
        _sessionPane.Controls.Add(_sessHeader);

        // ---- TAB 3: COMBOS ----
        _combosPane = new Panel { Dock = DockStyle.Fill, Padding = new Padding(Px(14), Px(12), Px(14), Px(10)), BackColor = BgDark, Visible = false };
        _comboCard = new Panel
        {
            Dock = DockStyle.Top,
            Height = Px(160),
            BackColor = PanelBg,
            Padding = new Padding(Px(16)),
        };
        _comboCard.Paint += (_, e) => { using var p = new Pen(BorderCol); e.Graphics.DrawRectangle(p, 0, 0, _comboCard.Width - 1, _comboCard.Height - 1); };
        _comboCard.Controls.Add(new Label
        {
            Text = "2v2 Team Combo Codex & Live Queue",
            ForeColor = TextMain,
            Font = new Font("Segoe UI", 12f, FontStyle.Bold),
            AutoSize = true,
            Location = new Point(Px(16), Px(14)),
        });
        _comboCard.Controls.Add(new Label
        {
            Text = "Jump straight into the compact borderless Combo Codex or Live Ranked Queue without leaving Brawlhalla.",
            ForeColor = TextMuted,
            MaximumSize = new Size(Px(600), 0),
            AutoSize = true,
            Location = new Point(Px(16), Px(44)),
        });

        var btnFlow = new FlowLayoutPanel
        {
            Location = new Point(Px(14), Px(88)),
            Size = new Size(Px(620), Px(42)),
            WrapContents = false,
            BackColor = Color.Transparent,
        };
        var openCodexBtn = MakeAccentBtn("Combo Codex Overlay (Alt+C)", Px(224), Px(34), () =>
        {
            HideAndRestoreFocus(restoreFocus: false);
            _onOpenCodexOverlay();
        });
        openCodexBtn.Margin = new Padding(0, 0, Px(8), 0);
        var openQueueBtn = MakeMiniBtn("Live Ranked Queue", Px(152), Px(34), () =>
        {
            HideAndRestoreFocus(restoreFocus: false);
            _onOpenQueueOverlay();
        });
        openQueueBtn.Margin = new Padding(0, 0, Px(8), 0);
        var openFullCodex = MakeMiniBtn("Open Full Codex ↗", Px(156), Px(34), () =>
        {
            HideAndRestoreFocus(restoreFocus: false);
            _onOpenMainPath("/combos");
        });
        btnFlow.Controls.AddRange([openCodexBtn, openQueueBtn, openFullCodex]);
        _comboCard.Controls.Add(btnFlow);
        _combosPane.Controls.Add(_comboCard);

        // ---- FOOTER + SUBTLE RESIZE GRIP ----
        _footer = new Label
        {
            Dock = DockStyle.Bottom,
            Height = Px(24),
            BackColor = HeaderBg,
            ForeColor = Color.FromArgb(126, 148, 186),
            Font = new Font("Segoe UI", 8f),
            TextAlign = ContentAlignment.MiddleCenter,
            Text = "Esc or Alt+T to hide · Drag edges/corners to resize · 100% EAC-Safe",
        };
        _footer.Paint += (_, e) =>
        {
            // Subtle 3-dot diagonal resize grip in bottom-right corner
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var b = new SolidBrush(Color.FromArgb(120, 148, 168, 204));
            var rx = _footer.Width - 6;
            var ry = _footer.Height - 6;
            for (var row = 0; row < 3; row++)
                for (var col = 0; col <= row; col++)
                    g.FillEllipse(b, rx - col * 4, ry - (2 - row) * 4, 2.4f, 2.4f);
        };

        Controls.Add(_livePane);
        Controls.Add(_sessionPane);
        Controls.Add(_combosPane);
        Controls.Add(_footer);
        Controls.Add(_header);

        Paint += (_, e) =>
        {
            using var pen = new Pen(BorderCol, 1.5f);
            e.Graphics.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
        };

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

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= WS_EX_TOOLWINDOW;
            return cp;
        }
    }

    /// <summary>Frameless edge & corner hit-testing (8px edges, 16px corners) so the user can freely drag-resize.</summary>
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

    static Button MakeTabBtn(string text, int h, Action onClick)
    {
        var b = new Button
        {
            Text = text,
            AutoSize = true,
            Height = h,
            FlatStyle = FlatStyle.Flat,
            BackColor = PanelBg,
            ForeColor = TextMuted,
            Font = new Font("Segoe UI", 8.8f, FontStyle.Bold),
            Cursor = Cursors.Hand,
            Margin = new Padding(0, 0, 6, 0),
            Padding = new Padding(10, 0, 10, 0),
        };
        b.FlatAppearance.BorderColor = BorderCol;
        b.Click += (_, _) => onClick();
        return b;
    }

    static Button MakeMiniBtn(string text, int w, int h, Action onClick)
    {
        var b = new Button
        {
            Text = text,
            AutoSize = false,
            Size = new Size(w, h),
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(22, 36, 66),
            ForeColor = TextMain,
            Font = new Font("Segoe UI", 8.4f, FontStyle.Bold),
            Cursor = Cursors.Hand,
            Margin = new Padding(4, 0, 0, 0),
        };
        b.FlatAppearance.BorderColor = BorderCol;
        b.Click += (_, _) => onClick();
        return b;
    }

    static Button MakeAccentBtn(string text, int w, int h, Action onClick)
    {
        var b = new Button
        {
            Text = text,
            Size = new Size(w, h),
            FlatStyle = FlatStyle.Flat,
            BackColor = AccentCyan,
            ForeColor = Color.FromArgb(6, 16, 30),
            Font = new Font("Segoe UI", 8.8f, FontStyle.Bold),
            Cursor = Cursors.Hand,
        };
        b.FlatAppearance.BorderSize = 0;
        b.Click += (_, _) => onClick();
        return b;
    }

    static (Label ValueLabel, Panel Tile) MakeKpiTile(string title, string initial, int height)
    {
        var p = new Panel { Height = height, BackColor = PanelBg };
        p.Paint += (_, e) => { using var pen = new Pen(BorderCol); e.Graphics.DrawRectangle(pen, 0, 0, p.Width - 1, p.Height - 1); };
        p.Controls.Add(new Label
        {
            Text = title,
            ForeColor = TextMuted,
            Font = new Font("Segoe UI", 7.2f, FontStyle.Bold),
            AutoSize = true,
            Location = new Point(10, 7),
        });
        var val = new Label
        {
            Text = initial,
            ForeColor = TextMain,
            Font = new Font("Segoe UI", 11f, FontStyle.Bold),
            AutoSize = false,
            Dock = DockStyle.Bottom,
            Height = height - 24,
            Padding = new Padding(10, 0, 6, 4),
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
        // Search bar responsive width
        var barW = Math.Max(300, _searchBar.ClientSize.Width);
        var gap = S(6);
        _scanBtn.Location = new Point(barW - _scanBtn.Width, S(2));
        _searchBtn.Location = new Point(_scanBtn.Left - _searchBtn.Width - gap, S(2));
        _searchBox.Width = Math.Max(140, _searchBtn.Left - gap);

        // Session KPI 4-column equal width
        if (_kpiTiles.Count == 4 && _kpiRow.ClientSize.Width > 200)
        {
            var kGap = S(8);
            var tileW = (_kpiRow.ClientSize.Width - kGap * 3) / 4;
            var tileH = _kpiRow.ClientSize.Height - _kpiRow.Padding.Vertical;
            for (var i = 0; i < 4; i++)
            {
                _kpiTiles[i].Location = new Point(i * (tileW + kGap), _kpiRow.Padding.Top);
                _kpiTiles[i].Size = new Size(tileW, Math.Max(44, tileH));
            }
        }

        // Reflow cards & match rows cleanly to current scroll container width
        _liveScroll.ReflowChildren();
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
        PositionNearActiveScreen(_prevForeground);
        Show();
        TopMost = true;
        Activate();
        if (_activeTab == 1) _ = LoadSessionAsync();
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
        _sessionPane.Visible = idx == 1;
        _combosPane.Visible = idx == 2;

        StyleTab(_tabLive, idx == 0);
        StyleTab(_tabSession, idx == 1);
        StyleTab(_tabCombos, idx == 2);

        if (idx == 0) RefreshLiveMatchCards();
        else if (idx == 1) _ = LoadSessionAsync();
        else FitHeightToActiveTab(forceAutoFit: !_userResizedHeight);
    }

    static void StyleTab(Button b, bool active)
    {
        b.BackColor = active ? AccentCyan : PanelBg;
        b.ForeColor = active ? Color.FromArgb(6, 16, 30) : TextMuted;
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
                 (_stakesBar.Visible ? _stakesBar.Height : 0) + _liveScroll.TotalContentHeight + S(8),
            1 => chromeH + _sessionPane.Padding.Vertical + _sessHeader.Height + _kpiRow.Height +
                 _sessScroll.TotalContentHeight + S(8),
            _ => chromeH + _combosPane.Padding.Vertical + _comboCard.Height + S(8),
        };

        var targetH = Math.Clamp(desired, MinimumSize.Height, maxH);
        // Never shrink below content if auto-fitting; if user manually enlarged, keep at least content height unless they shrank it explicitly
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
        var cardW = Math.Max(S(560), ClientSize.Width - _livePane.Padding.Horizontal - Padding.Horizontal);

        if (players.Count == 0)
        {
            items.Add(new Label
            {
                Text = "No opponents scouted yet — queue a match in Borderless Windowed for live loading-screen cards, press Alt+S, or search any player above (supports Name:Legend).",
                ForeColor = TextMuted,
                MaximumSize = new Size(cardW - 8, 0),
                AutoSize = true,
                Padding = new Padding(2, S(10), 2, S(8)),
            });
        }
        else
        {
            foreach (var p in players)
            {
                // showInlineStakes: false -> stakes are shown ONCE cleanly in the top StakesHeaderPanel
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
            _sessRecord.ForeColor = s.SessionWins >= s.SessionLosses ? AccentGreen : AccentRed;

            _sessElo.Text = s.Elo is int elo ? $"{elo:N0}" : "Unranked";
            _sessElo.ForeColor = AccentCyan;

            _sessGrade.Text = !string.IsNullOrWhiteSpace(s.AvgGrade)
                ? (s.AvgScore is int sc ? $"{s.AvgGrade} ({sc})" : $"Grade {s.AvgGrade}")
                : "—";
            _sessGrade.ForeColor = !string.IsNullOrWhiteSpace(s.AvgGrade) ? EsportsCardPanel.GradeColor(s.AvgGrade!) : TextMuted;

            if (s.Streak >= 2) { _sessStreak.Text = $"🔥 {s.Streak}W Streak"; _sessStreak.ForeColor = AccentGreen; }
            else if (s.Streak <= -3) { _sessStreak.Text = $"⚠ {Math.Abs(s.Streak)}L Tilt"; _sessStreak.ForeColor = AccentRed; }
            else if (s.Streak <= -2) { _sessStreak.Text = $"{Math.Abs(s.Streak)}L Slide"; _sessStreak.ForeColor = AccentAmber; }
            else if (s.Streak == 1) { _sessStreak.Text = "1W"; _sessStreak.ForeColor = AccentGreen; }
            else if (s.Streak == -1) { _sessStreak.Text = "1L"; _sessStreak.ForeColor = AccentAmber; }
            else { _sessStreak.Text = "Fresh"; _sessStreak.ForeColor = TextMuted; }

            var rowW = Math.Max(S(560), ClientSize.Width - _sessionPane.Padding.Horizontal - Padding.Horizontal);
            var items = new List<Control>();
            if (s.RecentMatches.Count == 0)
            {
                items.Add(new Label
                {
                    Text = "No matches in the last 4 hours — finish a match and auto-upload populates your live session here.",
                    ForeColor = TextMuted,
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

    Panel BuildMatchRow(SessionMatchItem m, int width)
    {
        var rowH = S(42);
        var row = new Panel
        {
            Size = new Size(width, rowH),
            BackColor = PanelBg,
            Cursor = Cursors.Hand,
        };
        var resCol = m.Won switch { true => AccentGreen, false => AccentRed, null => TextMuted };
        row.Paint += (_, e) =>
        {
            using var pen = new Pen(BorderCol);
            e.Graphics.DrawRectangle(pen, 0, 0, row.Width - 1, row.Height - 1);
            using var stripe = new SolidBrush(resCol);
            e.Graphics.FillRectangle(stripe, 0, 0, 3, row.Height);
        };

        var badge = new Label
        {
            Text = m.Won switch { true => "W", false => "L", null => "·" },
            ForeColor = Color.FromArgb(8, 14, 28),
            BackColor = resCol,
            Font = new Font("Segoe UI", 8.8f, FontStyle.Bold),
            TextAlign = ContentAlignment.MiddleCenter,
            Size = new Size(S(26), S(24)),
            Location = new Point(S(10), (rowH - S(24)) / 2),
            Cursor = Cursors.Hand,
        };

        var lblAgo = new Label
        {
            Text = FormatAgo(m.PlayedAt),
            ForeColor = TextMuted,
            Font = new Font("Segoe UI", 8.2f),
            TextAlign = ContentAlignment.MiddleRight,
            Dock = DockStyle.Right,
            Width = S(84),
            Padding = new Padding(0, 0, S(10), 0),
            Cursor = Cursors.Hand,
        };

        var gradeTxt = !string.IsNullOrWhiteSpace(m.Grade)
            ? (m.Score is int sc ? $"{m.Grade} ({sc})" : m.Grade!)
            : "Queued";
        var lblGrade = new Label
        {
            Text = gradeTxt,
            ForeColor = !string.IsNullOrWhiteSpace(m.Grade) ? EsportsCardPanel.GradeColor(m.Grade!) : TextMuted,
            Font = new Font("Segoe UI", 9f, FontStyle.Bold),
            TextAlign = ContentAlignment.MiddleRight,
            Dock = DockStyle.Right,
            Width = S(88),
            Cursor = Cursors.Hand,
        };

        var lblMain = new Label
        {
            Text = $"{m.Legend ?? "Match"} vs {m.OpponentName ?? "Opponent"}",
            ForeColor = TextMain,
            Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
            TextAlign = ContentAlignment.MiddleLeft,
            Dock = DockStyle.Fill,
            Padding = new Padding(S(44), 0, S(6), 0),
            AutoEllipsis = true,
            Cursor = Cursors.Hand,
        };

        void OpenMatch(object? _, EventArgs __)
        {
            HideAndRestoreFocus(restoreFocus: false);
            _onOpenMainPath($"/match/{m.Id}");
        }

        row.Click += OpenMatch;
        badge.Click += OpenMatch;
        lblMain.Click += OpenMatch;
        lblGrade.Click += OpenMatch;
        lblAgo.Click += OpenMatch;
        row.Controls.Add(lblMain);
        row.Controls.Add(lblGrade);
        row.Controls.Add(lblAgo);
        row.Controls.Add(badge);
        badge.BringToFront();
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

    /// <summary>
    /// Clean dark mouse-wheel scroll panel with ZERO standard bright-white Windows scrollbars.
    /// Paints a subtle 4px cyan/slate scroll thumb ONLY when content genuinely exceeds viewport height.
    /// </summary>
    sealed class DarkScrollPanel : Panel
    {
        readonly Panel _inner;
        int _scrollY;
        int _totalH;

        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public int ItemGap { get; set; } = 10;
        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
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
                else if (c is Label lbl)
                {
                    lbl.MaximumSize = new Size(availW - 4, 0);
                    lbl.Width = availW;
                }
                else
                {
                    c.Width = availW;
                }
                c.Location = new Point(0, y);
                y += c.Height + ItemGap;
            }
            _totalH = _inner.Controls.Count > 0 ? y - ItemGap + 4 : 0;
            _inner.Size = new Size(availW, Math.Max(ClientSize.Height, _totalH));
            ClampScroll();
            Invalidate();
        }

        void HandleChildWheel(object? sender, MouseEventArgs e) => OnMouseWheel(e);

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            var maxScroll = Math.Max(0, _totalH - ClientSize.Height);
            if (maxScroll <= 0) return;
            _scrollY = Math.Clamp(_scrollY - Math.Sign(e.Delta) * 44, 0, maxScroll);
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
            if (maxScroll <= 0 || _totalH <= 0) return;

            // Subtle dark-glass 4px scroll thumb on right edge
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var trackH = ClientSize.Height - 8;
            var thumbH = Math.Max(28, (int)((double)ClientSize.Height / _totalH * trackH));
            var thumbY = 4 + (int)((double)_scrollY / maxScroll * (trackH - thumbH));
            using var path = EsportsCardPanel.RoundedRect(new RectangleF(ClientSize.Width - 5, thumbY, 4, thumbH), 2);
            using var brush = new SolidBrush(Color.FromArgb(140, 56, 189, 248));
            g.FillPath(brush, path);
        }
    }

    /// <summary>Compact custom-drawn YOU vs. OPPONENT matchup header with clear "RANKED ELO: Win +X / Loss -Y" label.</summary>
    sealed class StakesHeaderPanel : Control
    {
        static readonly Font FontSide = new("Segoe UI", 9.6f, FontStyle.Bold);
        static readonly Font FontStakes = new("Segoe UI", 9.5f, FontStyle.Bold);
        static readonly Font FontMini = new("Segoe UI", 7f, FontStyle.Bold);

        string _selfLabel = "You";
        string _oppLabel = "Opponent";
        ScoutPredictedElo? _stakes;

        public StakesHeaderPanel()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            DoubleBuffered = true;
            BackColor = BgDark;
        }

        public void SetMatchup(string selfName, int? selfElo, string oppSummary, ScoutPredictedElo? stakes)
        {
            _selfLabel = selfElo is int e ? $"{selfName} ({e:N0})" : selfName;
            _oppLabel = oppSummary;
            _stakes = stakes;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            var s = DeviceDpi > 0 ? DeviceDpi / 96f : 1f;

            var r = new RectangleF(0.5f, 2f * s, Width - 1.5f, Height - 6f * s);
            using var path = EsportsCardPanel.RoundedRect(r, 8f * s);
            using var bg = new LinearGradientBrush(r, Color.FromArgb(18, 30, 58), Color.FromArgb(12, 20, 40), LinearGradientMode.Horizontal);
            using var pen = new Pen(BorderCol, 1f);
            g.FillPath(bg, path);
            g.DrawPath(pen, path);

            var centerW = _stakes != null ? 210f * s : 46f * s;
            var sideW = Math.Max(80f * s, (r.Width - centerW - 28f * s) / 2f);

            using var leftBrush = new SolidBrush(AccentCyan);
            using var rightBrush = new SolidBrush(TextMain);
            using var miniBrush = new SolidBrush(TextMuted);

            g.DrawString("YOU", FontMini, miniBrush, r.Left + 12f * s, r.Top + 5f * s);
            g.DrawString(_selfLabel, FontSide, leftBrush, new RectangleF(r.Left + 12f * s, r.Top + 18f * s, sideW, 20f * s),
                new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap });

            var rightX = r.Right - sideW - 12f * s;
            using var rAlign = new StringFormat { Alignment = StringAlignment.Far, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
            g.DrawString("OPPONENT", FontMini, miniBrush, new RectangleF(rightX, r.Top + 5f * s, sideW, 14f * s), rAlign);
            g.DrawString(_oppLabel, FontSide, rightBrush, new RectangleF(rightX, r.Top + 18f * s, sideW, 20f * s), rAlign);

            var cRect = new RectangleF(r.Left + (r.Width - centerW) / 2f, r.Top + 5f * s, centerW, r.Height - 10f * s);
            using var cp = EsportsCardPanel.RoundedRect(cRect, 6f * s);
            using var cb = new SolidBrush(Color.FromArgb(10, 16, 30));
            using var cpen = new Pen(Color.FromArgb(36, 58, 98), 1f);
            g.FillPath(cb, cp);
            g.DrawPath(cpen, cp);

            using var sfCenter = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap };
            if (_stakes != null)
            {
                g.DrawString("RANKED ELO", FontMini, miniBrush, new RectangleF(cRect.Left, cRect.Top + 2f * s, cRect.Width, 12f * s), sfCenter);
                var winTxt = $"Win +{_stakes.WinGain}";
                var lossTxt = $"Loss -{_stakes.LossDrop}";
                var wW = g.MeasureString(winTxt, FontStakes).Width;
                var sW = g.MeasureString(" / ", FontStakes).Width;
                var lW = g.MeasureString(lossTxt, FontStakes).Width;
                var totW = wW + sW + lW;
                var tx = cRect.Left + (cRect.Width - totW) / 2f;
                var ty = cRect.Top + 15f * s;
                using var gb = new SolidBrush(AccentGreen);
                using var db = new SolidBrush(AccentRed);
                g.DrawString(winTxt, FontStakes, gb, tx, ty);
                g.DrawString(" / ", FontStakes, miniBrush, tx + wW, ty);
                g.DrawString(lossTxt, FontStakes, db, tx + wW + sW, ty);
            }
            else
            {
                g.DrawString("VS", FontSide, miniBrush, cRect, sfCenter);
            }
        }
    }

    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] static extern bool IsWindow(IntPtr hWnd);
    [DllImport("user32.dll")] static extern bool ReleaseCapture();
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr hWnd, int msg, int wParam, int lParam);
}

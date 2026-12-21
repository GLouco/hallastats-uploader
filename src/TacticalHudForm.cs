using System.Runtime.InteropServices;
using HallaStatsUploader.Scout;

namespace HallaStatsUploader;

/// <summary>
/// Valorant-Tracker-style Alt+T Tactical HUD (pure native dark-glass WinForms — 0 WebView2 overhead, instant toggle).
/// 3 tabs: Live Match (scouted opponents + 1-sec manual scout search + Alt+S screen scan), Session (W-L, Elo, Avg Grade,
/// Streak/Tilt badge, clickable recent matches), and Combos (quick launch into Alt+C Combo Codex overlay).
/// Restores GetForegroundWindow() on Esc or Alt+T toggle-off so Borderless Windowed Brawlhalla regains input immediately.
/// </summary>
sealed class TacticalHudForm : Form
{
    const int WS_EX_TOOLWINDOW = 0x00000080;
    const int WM_NCLBUTTONDOWN = 0x00A1;
    const int HTCAPTION = 0x0002;

    static readonly Color BgDark = Color.FromArgb(9, 15, 30);
    static readonly Color HeaderBg = Color.FromArgb(14, 23, 45);
    static readonly Color PanelBg = Color.FromArgb(16, 26, 50);
    static readonly Color BorderCol = Color.FromArgb(46, 78, 130);
    static readonly Color TextMain = Color.FromArgb(240, 246, 255);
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

    readonly Button _tabLive;
    readonly Button _tabSession;
    readonly Button _tabCombos;
    readonly Panel _livePane;
    readonly Panel _sessionPane;
    readonly Panel _combosPane;

    // Live Match tab controls
    readonly TextBox _searchBox;
    readonly Button _searchBtn;
    readonly Button _scanBtn;
    readonly Label _liveStatus;
    readonly FlowLayoutPanel _liveCards;

    // Session tab controls
    readonly Label _sessRecord;
    readonly Label _sessElo;
    readonly Label _sessGrade;
    readonly Label _sessStreak;
    readonly Label _sessSub;
    readonly FlowLayoutPanel _sessMatches;

    IntPtr _prevForeground = IntPtr.Zero;
    bool _allowClose;
    int _activeTab;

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
        BackColor = BgDark;
        ForeColor = TextMain;
        Font = new Font("Segoe UI", 9.2f);
        Size = new Size(620, 660);
        Opacity = 0.96;
        Padding = new Padding(1);

        // Top draggable header + tab strip
        var header = new Panel
        {
            Dock = DockStyle.Top,
            Height = 42,
            BackColor = HeaderBg,
            Padding = new Padding(12, 0, 8, 0),
            Cursor = Cursors.SizeAll,
        };
        header.MouseDown += DragStart;

        var brand = new Label
        {
            Text = "HALLASTATS",
            ForeColor = AccentCyan,
            Font = new Font("Segoe UI", 10f, FontStyle.Bold),
            AutoSize = true,
            Location = new Point(12, 11),
            Cursor = Cursors.SizeAll,
        };
        brand.MouseDown += DragStart;

        var tabsFlow = new FlowLayoutPanel
        {
            Location = new Point(116, 7),
            AutoSize = true,
            WrapContents = false,
            BackColor = Color.Transparent,
        };
        _tabLive = MakeTabBtn("Live Match", () => SelectTab(0));
        _tabSession = MakeTabBtn("Session", () => SelectTab(1));
        _tabCombos = MakeTabBtn("Combos", () => SelectTab(2));
        tabsFlow.Controls.AddRange([_tabLive, _tabSession, _tabCombos]);

        var rightBtns = new FlowLayoutPanel
        {
            Dock = DockStyle.Right,
            AutoSize = true,
            WrapContents = false,
            Padding = new Padding(0, 8, 0, 0),
            BackColor = Color.Transparent,
        };
        var fullBtn = MakeMiniBtn("Full App", () => { HideAndRestoreFocus(restoreFocus: false); _onOpenMainPath("/"); });
        var closeBtn = MakeMiniBtn("×", () => HideAndRestoreFocus());
        closeBtn.Width = 26;
        rightBtns.Controls.AddRange([fullBtn, closeBtn]);

        header.Controls.Add(rightBtns);
        header.Controls.Add(tabsFlow);
        header.Controls.Add(brand);

        // ---- TAB 1: LIVE MATCH ----
        _livePane = new Panel { Dock = DockStyle.Fill, Padding = new Padding(14, 12, 14, 12), BackColor = BgDark };
        var searchBar = new Panel { Dock = DockStyle.Top, Height = 36, BackColor = Color.Transparent };
        _searchBox = new TextBox
        {
            Location = new Point(0, 4),
            Width = 350,
            BackColor = PanelBg,
            ForeColor = TextMain,
            BorderStyle = BorderStyle.FixedSingle,
            PlaceholderText = "Scout any opponent (e.g. Burger, Quitus) + Enter…",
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
        _searchBtn = MakeAccentBtn("Scout", 68, () => _ = RunManualSearchAsync());
        _searchBtn.Location = new Point(358, 3);
        _scanBtn = MakeMiniBtn("Scout Screen (Alt+S)", () => _ = RunScreenScanAsync());
        _scanBtn.Location = new Point(432, 3);
        _scanBtn.Size = new Size(156, 28);

        searchBar.Controls.AddRange([_searchBox, _searchBtn, _scanBtn]);

        _liveStatus = new Label
        {
            Dock = DockStyle.Top,
            Height = 22,
            ForeColor = TextMuted,
            Font = new Font("Segoe UI", 8.5f),
            Text = "Auto-scouts Brawlhalla 1v1 & 2v2 loading screens automatically.",
        };

        _liveCards = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoScroll = true,
            BackColor = Color.Transparent,
            Padding = new Padding(0, 6, 0, 0),
        };

        _livePane.Controls.Add(_liveCards);
        _livePane.Controls.Add(_liveStatus);
        _livePane.Controls.Add(searchBar);

        // ---- TAB 2: SESSION ----
        _sessionPane = new Panel { Dock = DockStyle.Fill, Padding = new Padding(14, 12, 14, 12), BackColor = BgDark, Visible = false };
        var sessHeader = new Panel { Dock = DockStyle.Top, Height = 30, BackColor = Color.Transparent };
        _sessSub = new Label
        {
            Text = "Today's active session",
            ForeColor = TextMuted,
            Font = new Font("Segoe UI", 9f, FontStyle.Bold),
            AutoSize = true,
            Location = new Point(0, 5),
        };
        var refreshSess = MakeMiniBtn("↻ Refresh", () => _ = LoadSessionAsync());
        refreshSess.Dock = DockStyle.Right;
        refreshSess.Width = 84;
        sessHeader.Controls.Add(refreshSess);
        sessHeader.Controls.Add(_sessSub);

        var kpiRow = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 76,
            WrapContents = false,
            BackColor = Color.Transparent,
            Padding = new Padding(0, 4, 0, 8),
        };
        (_sessRecord, var kpi1) = MakeKpiTile("RECORD", "0W - 0L", 136);
        (_sessElo, var kpi2) = MakeKpiTile("ELO", "—", 150);
        (_sessGrade, var kpi3) = MakeKpiTile("AVG GRADE", "—", 136);
        (_sessStreak, var kpi4) = MakeKpiTile("STREAK", "—", 148);
        kpiRow.Controls.AddRange([kpi1, kpi2, kpi3, kpi4]);

        _sessMatches = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoScroll = true,
            BackColor = Color.Transparent,
            Padding = new Padding(0, 6, 0, 0),
        };

        _sessionPane.Controls.Add(_sessMatches);
        _sessionPane.Controls.Add(kpiRow);
        _sessionPane.Controls.Add(sessHeader);

        // ---- TAB 3: COMBOS ----
        _combosPane = new Panel { Dock = DockStyle.Fill, Padding = new Padding(18, 20, 18, 18), BackColor = BgDark, Visible = false };
        var comboCard = new Panel
        {
            Dock = DockStyle.Top,
            Height = 230,
            BackColor = PanelBg,
            Padding = new Padding(18),
        };
        comboCard.Paint += (_, e) => { using var p = new Pen(BorderCol); e.Graphics.DrawRectangle(p, 0, 0, comboCard.Width - 1, comboCard.Height - 1); };
        comboCard.Controls.Add(new Label
        {
            Text = "2v2 Team Combo Codex & Live Queue",
            ForeColor = TextMain,
            Font = new Font("Segoe UI", 12.5f, FontStyle.Bold),
            AutoSize = true,
            Location = new Point(18, 16),
        });
        comboCard.Controls.Add(new Label
        {
            Text = "Open the full interactive Combo Codex or Live Ranked Queue in the compact borderless overlay without leaving Brawlhalla.",
            ForeColor = TextMuted,
            MaximumSize = new Size(540, 0),
            AutoSize = true,
            Location = new Point(18, 48),
        });

        var openCodexBtn = MakeAccentBtn("Open Combo Codex Overlay (Alt+C)", 250, () =>
        {
            HideAndRestoreFocus(restoreFocus: false);
            _onOpenCodexOverlay();
        });
        openCodexBtn.Location = new Point(18, 102);
        openCodexBtn.Height = 36;

        var openQueueBtn = MakeMiniBtn("Open Live Ranked Queue Overlay", () =>
        {
            HideAndRestoreFocus(restoreFocus: false);
            _onOpenQueueOverlay();
        });
        openQueueBtn.Location = new Point(280, 102);
        openQueueBtn.Size = new Size(220, 36);

        var openFullCodex = MakeMiniBtn("Open Full Combo Codex in Desktop App ↗", () =>
        {
            HideAndRestoreFocus(restoreFocus: false);
            _onOpenMainPath("/combos");
        });
        openFullCodex.Location = new Point(18, 152);
        openFullCodex.Size = new Size(280, 32);

        comboCard.Controls.AddRange([openCodexBtn, openQueueBtn, openFullCodex]);
        _combosPane.Controls.Add(comboCard);

        // Footer hint bar
        var footer = new Label
        {
            Dock = DockStyle.Bottom,
            Height = 24,
            BackColor = HeaderBg,
            ForeColor = Color.FromArgb(130, 150, 188),
            Font = new Font("Segoe UI", 8f),
            TextAlign = ContentAlignment.MiddleCenter,
            Text = "Esc or Alt+T to hide & return focus to Brawlhalla · 100% EAC-Safe",
        };

        Controls.Add(_livePane);
        Controls.Add(_sessionPane);
        Controls.Add(_combosPane);
        Controls.Add(footer);
        Controls.Add(header);

        Paint += (_, e) =>
        {
            using var pen = new Pen(BorderCol, 1);
            e.Graphics.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
        };

        FormClosing += (_, e) =>
        {
            SaveBounds();
            if (_allowClose || e.CloseReason != CloseReason.UserClosing) return;
            e.Cancel = true;
            HideAndRestoreFocus();
        };

        SelectTab(0);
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

    static Button MakeTabBtn(string text, Action onClick)
    {
        var b = new Button
        {
            Text = text,
            AutoSize = true,
            Height = 27,
            FlatStyle = FlatStyle.Flat,
            BackColor = PanelBg,
            ForeColor = TextMuted,
            Font = new Font("Segoe UI", 8.8f, FontStyle.Bold),
            Cursor = Cursors.Hand,
            Margin = new Padding(0, 0, 6, 0),
            Padding = new Padding(8, 0, 8, 0),
        };
        b.FlatAppearance.BorderColor = BorderCol;
        b.Click += (_, _) => onClick();
        return b;
    }

    static Button MakeMiniBtn(string text, Action onClick)
    {
        var b = new Button
        {
            Text = text,
            AutoSize = false,
            Size = new Size(76, 26),
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(24, 38, 68),
            ForeColor = TextMain,
            Font = new Font("Segoe UI", 8.3f, FontStyle.Bold),
            Cursor = Cursors.Hand,
            Margin = new Padding(4, 0, 0, 0),
        };
        b.FlatAppearance.BorderColor = BorderCol;
        b.Click += (_, _) => onClick();
        return b;
    }

    static Button MakeAccentBtn(string text, int width, Action onClick)
    {
        var b = new Button
        {
            Text = text,
            Size = new Size(width, 28),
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

    static (Label ValueLabel, Panel Tile) MakeKpiTile(string title, string initial, int width)
    {
        var p = new Panel
        {
            Size = new Size(width, 62),
            BackColor = PanelBg,
            Margin = new Padding(0, 0, 7, 0),
            Padding = new Padding(10, 7, 8, 6),
        };
        p.Paint += (_, e) => { using var pen = new Pen(BorderCol); e.Graphics.DrawRectangle(pen, 0, 0, p.Width - 1, p.Height - 1); };
        p.Controls.Add(new Label
        {
            Text = title,
            ForeColor = TextMuted,
            Font = new Font("Segoe UI", 7.3f, FontStyle.Bold),
            AutoSize = true,
            Location = new Point(10, 7),
        });
        var val = new Label
        {
            Text = initial,
            ForeColor = TextMain,
            Font = new Font("Segoe UI", 11f, FontStyle.Bold),
            AutoSize = false,
            Size = new Size(width - 16, 28),
            AutoEllipsis = true,
            Location = new Point(10, 26),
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

    public void ToggleHud()
    {
        if (Visible)
        {
            HideAndRestoreFocus();
            return;
        }

        var fg = GetForegroundWindow();
        if (fg != IntPtr.Zero && fg != Handle) _prevForeground = fg;
        PositionNearActiveScreen(_prevForeground);

        RefreshLiveMatchCards();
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
            PositionNearActiveScreen(_prevForeground);
        }
        SelectTab(0);
        RenderPlayers(players, statusMsg);
        if (!Visible) Show();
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
    }

    static void StyleTab(Button b, bool active)
    {
        b.BackColor = active ? AccentCyan : PanelBg;
        b.ForeColor = active ? Color.FromArgb(6, 16, 30) : TextMuted;
    }

    public void RefreshLiveMatchCards()
    {
        var last = _scout.LastPlayers;
        var stamp = _scout.LastScoutAtUtc is DateTime dt
            ? $"Last scouted {Math.Max(0, (int)(DateTime.UtcNow - dt).TotalMinutes)}m ago ({(_scout.LastIs2v2 ? "2v2" : "1v1")})"
            : "Auto-scouts Brawlhalla loading screens — or type any opponent name above.";
        RenderPlayers(last, stamp);
    }

    void RenderPlayers(List<ScoutPlayer> players, string? statusMsg)
    {
        if (!string.IsNullOrWhiteSpace(statusMsg)) _liveStatus.Text = statusMsg;
        _liveCards.SuspendLayout();
        _liveCards.Controls.Clear();

        if (players.Count == 0)
        {
            _liveCards.Controls.Add(new Label
            {
                Text = "No opponents scouted yet.\n\nQueue a Brawlhalla match in Borderless Windowed for automatic loading-screen cards, press Alt+S to scan now, or type any player name above.",
                ForeColor = TextMuted,
                MaximumSize = new Size(560, 0),
                AutoSize = true,
                Padding = new Padding(4, 14, 4, 4),
            });
        }
        else
        {
            foreach (var p in players)
            {
                var card = ScoutCardForm.BuildOpponentCard(p, 574, 152, path =>
                {
                    HideAndRestoreFocus(restoreFocus: false);
                    _onOpenMainPath(path);
                });
                card.Margin = new Padding(0, 0, 0, 10);
                _liveCards.Controls.Add(card);
            }
        }
        _liveCards.ResumeLayout();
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
            _liveStatus.Text = "Connect your HallaStats account first (Open Full App -> /uploader).";
            return;
        }
        _searchBtn.Enabled = false;
        _liveStatus.Text = $"Scouting \"{q}\"…";
        try
        {
            var players = await _scout.ManualLookupAsync(q);
            RenderPlayers(players, $"Manual scout result for \"{q}\"");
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
            return;
        }
        _sessSub.Text = "Refreshing session…";
        try
        {
            var s = await _api.GetSessionAsync();
            if (IsDisposed) return;

            var who = s.Name ?? "Your session";
            var reg = string.IsNullOrWhiteSpace(s.Region) ? "" : $" · {s.Region}";
            _sessSub.Text = $"{who}{reg} · Active 4h / unbroken session";
            _sessRecord.Text = $"{s.SessionWins}W - {s.SessionLosses}L";
            _sessRecord.ForeColor = s.SessionWins >= s.SessionLosses ? AccentGreen : AccentRed;

            _sessElo.Text = s.Elo is int elo ? $"{elo:N0} Elo" : "Unranked";
            _sessElo.ForeColor = AccentCyan;

            _sessGrade.Text = !string.IsNullOrWhiteSpace(s.AvgGrade)
                ? (s.AvgScore is int sc ? $"{s.AvgGrade} ({sc})" : $"Grade {s.AvgGrade}")
                : "—";
            _sessGrade.ForeColor = !string.IsNullOrWhiteSpace(s.AvgGrade) ? ScoutCardForm.GradeColor(s.AvgGrade!) : TextMuted;

            if (s.Streak >= 2) { _sessStreak.Text = $"🔥 {s.Streak}W Streak"; _sessStreak.ForeColor = AccentGreen; }
            else if (s.Streak <= -3) { _sessStreak.Text = $"⚠ {Math.Abs(s.Streak)}L Tilt"; _sessStreak.ForeColor = AccentRed; }
            else if (s.Streak <= -2) { _sessStreak.Text = $"{Math.Abs(s.Streak)}L Slide"; _sessStreak.ForeColor = AccentAmber; }
            else if (s.Streak == 1) { _sessStreak.Text = "1W"; _sessStreak.ForeColor = AccentGreen; }
            else if (s.Streak == -1) { _sessStreak.Text = "1L"; _sessStreak.ForeColor = AccentAmber; }
            else { _sessStreak.Text = "Fresh"; _sessStreak.ForeColor = TextMuted; }

            _sessMatches.SuspendLayout();
            _sessMatches.Controls.Clear();
            if (s.RecentMatches.Count == 0)
            {
                _sessMatches.Controls.Add(new Label
                {
                    Text = "No matches recorded in the last 4 hours yet.\nFinish a Brawlhalla match and it will upload and appear here automatically.",
                    ForeColor = TextMuted,
                    MaximumSize = new Size(560, 0),
                    AutoSize = true,
                    Padding = new Padding(4, 12, 4, 4),
                });
            }
            else
            {
                foreach (var m in s.RecentMatches)
                    _sessMatches.Controls.Add(BuildMatchRow(m));
            }
            _sessMatches.ResumeLayout();
        }
        catch (Exception ex)
        {
            _sessSub.Text = $"Could not load session: {ex.Message}";
        }
    }

    Panel BuildMatchRow(SessionMatchItem m)
    {
        var row = new Panel
        {
            Size = new Size(574, 42),
            BackColor = PanelBg,
            Margin = new Padding(0, 0, 0, 6),
            Cursor = Cursors.Hand,
        };
        row.Paint += (_, e) => { using var pen = new Pen(BorderCol); e.Graphics.DrawRectangle(pen, 0, 0, row.Width - 1, row.Height - 1); };

        var resCol = m.Won switch { true => AccentGreen, false => AccentRed, null => TextMuted };
        var resTxt = m.Won switch { true => "W", false => "L", null => "·" };
        var badge = new Label
        {
            Text = resTxt,
            ForeColor = Color.FromArgb(8, 14, 28),
            BackColor = resCol,
            Font = new Font("Segoe UI", 9f, FontStyle.Bold),
            TextAlign = ContentAlignment.MiddleCenter,
            Size = new Size(26, 24),
            Location = new Point(10, 9),
            Cursor = Cursors.Hand,
        };

        var mainTxt = $"{m.Legend ?? "Match"} vs {m.OpponentName ?? "Opponent"}";
        var lblMain = new Label
        {
            Text = mainTxt,
            ForeColor = TextMain,
            Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
            AutoSize = false,
            Size = new Size(340, 22),
            AutoEllipsis = true,
            Location = new Point(46, 11),
            Cursor = Cursors.Hand,
        };

        var gradeTxt = !string.IsNullOrWhiteSpace(m.Grade)
            ? (m.Score is int sc ? $"{m.Grade} ({sc})" : m.Grade!)
            : "Queued";
        var lblGrade = new Label
        {
            Text = gradeTxt,
            ForeColor = !string.IsNullOrWhiteSpace(m.Grade) ? ScoutCardForm.GradeColor(m.Grade!) : TextMuted,
            Font = new Font("Segoe UI", 9f, FontStyle.Bold),
            TextAlign = ContentAlignment.MiddleRight,
            Size = new Size(80, 22),
            Location = new Point(395, 11),
            Cursor = Cursors.Hand,
        };

        var ago = FormatAgo(m.PlayedAt);
        var lblAgo = new Label
        {
            Text = ago,
            ForeColor = TextMuted,
            Font = new Font("Segoe UI", 8.2f),
            TextAlign = ContentAlignment.MiddleRight,
            Size = new Size(80, 22),
            Location = new Point(482, 11),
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

        row.Controls.AddRange([badge, lblMain, lblGrade, lblAgo]);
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

    void PositionNearActiveScreen(IntPtr refHwnd)
    {
        var saved = _getConfig().HudBounds;
        if (saved != null && saved.Width >= 520 && saved.Height >= 500)
        {
            var r = new Rectangle(saved.X, saved.Y, saved.Width, saved.Height);
            if (Screen.AllScreens.Any(s => s.WorkingArea.IntersectsWith(r)))
            {
                Bounds = r;
                return;
            }
        }
        var screen = refHwnd != IntPtr.Zero ? Screen.FromHandle(refHwnd) : Screen.PrimaryScreen;
        var wa = (screen ?? Screen.PrimaryScreen)!.WorkingArea;
        Location = new Point(wa.Left + (wa.Width - Width) / 2, wa.Top + (wa.Height - Height) / 2);
    }

    void SaveBounds()
    {
        try
        {
            var cfg = _getConfig();
            if (Width >= 520 && Height >= 500)
            {
                cfg.HudBounds = new WindowRect { X = Left, Y = Top, Width = Width, Height = Height };
                cfg.Save();
            }
        }
        catch { }
    }

    public void ForceClose()
    {
        _allowClose = true;
        if (!IsDisposed) Close();
    }

    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] static extern bool IsWindow(IntPtr hWnd);
    [DllImport("user32.dll")] static extern bool ReleaseCapture();
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr hWnd, int msg, int wParam, int lParam);
}

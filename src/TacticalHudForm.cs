using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using HallaStatsUploader.Scout;

namespace HallaStatsUploader;

/// <summary>
/// Valorant-Tracker-style Alt+T Tactical HUD (100% native GDI+ WinForms — 0 WebView2 processes, instant toggle).
/// Dynamically auto-fits its height to active tab content (zero dead vertical void), features a YOU vs. OPPONENT
/// Elo stakes header, custom-drawn EsportsCardPanel cards, Session KPIs + match rows, and Combos quick jump.
/// Restores GetForegroundWindow() on Esc or Alt+T toggle-off so Borderless Windowed Brawlhalla regains focus cleanly.
/// </summary>
sealed class TacticalHudForm : Form
{
    const int WS_EX_TOOLWINDOW = 0x00000080;
    const int WM_NCLBUTTONDOWN = 0x00A1;
    const int HTCAPTION = 0x0002;
    const int HudWidth = 584;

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
    readonly StakesHeaderPanel _stakesBar;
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
    int _liveContentHeight = 140;
    int _sessionContentHeight = 200;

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
        Size = new Size(HudWidth, 340);
        Opacity = 0.96;
        Padding = new Padding(1);

        // Top draggable header + pill tab strip
        var header = new Panel
        {
            Dock = DockStyle.Top,
            Height = 40,
            BackColor = HeaderBg,
            Padding = new Padding(12, 0, 8, 0),
            Cursor = Cursors.SizeAll,
        };
        header.MouseDown += DragStart;
        header.Paint += (_, e) =>
        {
            using var pen = new Pen(BorderCol);
            e.Graphics.DrawLine(pen, 0, header.Height - 1, header.Width, header.Height - 1);
        };

        var brand = new Label
        {
            Text = "HALLASTATS",
            ForeColor = AccentCyan,
            Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
            AutoSize = true,
            Location = new Point(12, 11),
            Cursor = Cursors.SizeAll,
        };
        brand.MouseDown += DragStart;

        var tabsFlow = new FlowLayoutPanel
        {
            Location = new Point(112, 7),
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
            Padding = new Padding(0, 7, 0, 0),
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
        _livePane = new Panel { Dock = DockStyle.Fill, Padding = new Padding(12, 10, 12, 8), BackColor = BgDark };
        var searchBar = new Panel { Dock = DockStyle.Top, Height = 32, BackColor = Color.Transparent };
        _searchBox = new TextBox
        {
            Location = new Point(0, 3),
            Width = 342,
            BackColor = PanelBg,
            ForeColor = TextMain,
            BorderStyle = BorderStyle.FixedSingle,
            PlaceholderText = "Scout player (e.g. zjon906:Caspian) + Enter…",
            Font = new Font("Segoe UI", 9.2f),
        };
        _searchBox.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                _ = RunManualSearchAsync();
            }
        };
        _searchBtn = MakeAccentBtn("Scout", 64, () => _ = RunManualSearchAsync());
        _searchBtn.Location = new Point(348, 2);
        _scanBtn = MakeMiniBtn("Scout Screen (Alt+S)", () => _ = RunScreenScanAsync());
        _scanBtn.Location = new Point(418, 2);
        _scanBtn.Size = new Size(140, 26);
        searchBar.Controls.AddRange([_searchBox, _searchBtn, _scanBtn]);

        _liveStatus = new Label
        {
            Dock = DockStyle.Top,
            Height = 20,
            ForeColor = TextMuted,
            Font = new Font("Segoe UI", 8.2f),
            Text = "Auto-scouts Brawlhalla loading screens · Type Name or Name:Legend above.",
        };

        _stakesBar = new StakesHeaderPanel
        {
            Dock = DockStyle.Top,
            Height = 42,
            Visible = false,
            Margin = new Padding(0, 0, 0, 6),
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
        _livePane.Controls.Add(_stakesBar);
        _livePane.Controls.Add(_liveStatus);
        _livePane.Controls.Add(searchBar);

        // ---- TAB 2: SESSION ----
        _sessionPane = new Panel { Dock = DockStyle.Fill, Padding = new Padding(12, 10, 12, 8), BackColor = BgDark, Visible = false };
        var sessHeader = new Panel { Dock = DockStyle.Top, Height = 28, BackColor = Color.Transparent };
        _sessSub = new Label
        {
            Text = "Today's active session",
            ForeColor = TextMuted,
            Font = new Font("Segoe UI", 8.8f, FontStyle.Bold),
            AutoSize = true,
            Location = new Point(0, 5),
        };
        var refreshSess = MakeMiniBtn("↻ Refresh", () => _ = LoadSessionAsync());
        refreshSess.Dock = DockStyle.Right;
        refreshSess.Width = 78;
        sessHeader.Controls.Add(refreshSess);
        sessHeader.Controls.Add(_sessSub);

        var kpiRow = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 66,
            WrapContents = false,
            BackColor = Color.Transparent,
            Padding = new Padding(0, 4, 0, 4),
        };
        (_sessRecord, var kpi1) = MakeKpiTile("RECORD", "0W - 0L", 132);
        (_sessElo, var kpi2) = MakeKpiTile("CURRENT ELO", "—", 142);
        (_sessGrade, var kpi3) = MakeKpiTile("AVG GRADE", "—", 132);
        (_sessStreak, var kpi4) = MakeKpiTile("MOMENTUM", "—", 134);
        kpiRow.Controls.AddRange([kpi1, kpi2, kpi3, kpi4]);

        _sessMatches = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoScroll = true,
            BackColor = Color.Transparent,
            Padding = new Padding(0, 4, 0, 0),
        };

        _sessionPane.Controls.Add(_sessMatches);
        _sessionPane.Controls.Add(kpiRow);
        _sessionPane.Controls.Add(sessHeader);

        // ---- TAB 3: COMBOS ----
        _combosPane = new Panel { Dock = DockStyle.Fill, Padding = new Padding(12, 12, 12, 10), BackColor = BgDark, Visible = false };
        var comboCard = new Panel
        {
            Dock = DockStyle.Top,
            Height = 148,
            BackColor = PanelBg,
            Padding = new Padding(14),
        };
        comboCard.Paint += (_, e) => { using var p = new Pen(BorderCol); e.Graphics.DrawRectangle(p, 0, 0, comboCard.Width - 1, comboCard.Height - 1); };
        comboCard.Controls.Add(new Label
        {
            Text = "2v2 Team Combo Codex & Live Queue",
            ForeColor = TextMain,
            Font = new Font("Segoe UI", 11.5f, FontStyle.Bold),
            AutoSize = true,
            Location = new Point(14, 12),
        });
        comboCard.Controls.Add(new Label
        {
            Text = "Jump straight into the compact borderless Combo Codex or Live Ranked Queue without leaving Brawlhalla.",
            ForeColor = TextMuted,
            MaximumSize = new Size(520, 0),
            AutoSize = true,
            Location = new Point(14, 38),
        });

        var openCodexBtn = MakeAccentBtn("Combo Codex Overlay (Alt+C)", 218, () =>
        {
            HideAndRestoreFocus(restoreFocus: false);
            _onOpenCodexOverlay();
        });
        openCodexBtn.Location = new Point(14, 78);
        openCodexBtn.Height = 32;

        var openQueueBtn = MakeMiniBtn("Live Ranked Queue", () =>
        {
            HideAndRestoreFocus(restoreFocus: false);
            _onOpenQueueOverlay();
        });
        openQueueBtn.Location = new Point(242, 78);
        openQueueBtn.Size = new Size(140, 32);

        var openFullCodex = MakeMiniBtn("Open Full Codex ↗", () =>
        {
            HideAndRestoreFocus(restoreFocus: false);
            _onOpenMainPath("/combos");
        });
        openFullCodex.Location = new Point(392, 78);
        openFullCodex.Size = new Size(146, 32);

        comboCard.Controls.AddRange([openCodexBtn, openQueueBtn, openFullCodex]);
        _combosPane.Controls.Add(comboCard);

        // Footer hint bar
        var footer = new Label
        {
            Dock = DockStyle.Bottom,
            Height = 22,
            BackColor = HeaderBg,
            ForeColor = Color.FromArgb(124, 146, 184),
            Font = new Font("Segoe UI", 7.8f),
            TextAlign = ContentAlignment.MiddleCenter,
            Text = "Esc or Alt+T to hide & return focus to Brawlhalla · 100% EAC-Safe · 0 FPS Impact",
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
            SavePosition();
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
            Height = 25,
            FlatStyle = FlatStyle.Flat,
            BackColor = PanelBg,
            ForeColor = TextMuted,
            Font = new Font("Segoe UI", 8.5f, FontStyle.Bold),
            Cursor = Cursors.Hand,
            Margin = new Padding(0, 0, 5, 0),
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
            Size = new Size(72, 25),
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(22, 36, 66),
            ForeColor = TextMain,
            Font = new Font("Segoe UI", 8.1f, FontStyle.Bold),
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
            Size = new Size(width, 26),
            FlatStyle = FlatStyle.Flat,
            BackColor = AccentCyan,
            ForeColor = Color.FromArgb(6, 16, 30),
            Font = new Font("Segoe UI", 8.6f, FontStyle.Bold),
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
            Size = new Size(width, 56),
            BackColor = PanelBg,
            Margin = new Padding(0, 0, 6, 0),
        };
        p.Paint += (_, e) => { using var pen = new Pen(BorderCol); e.Graphics.DrawRectangle(pen, 0, 0, p.Width - 1, p.Height - 1); };
        p.Controls.Add(new Label
        {
            Text = title,
            ForeColor = TextMuted,
            Font = new Font("Segoe UI", 7f, FontStyle.Bold),
            AutoSize = true,
            Location = new Point(9, 6),
        });
        var val = new Label
        {
            Text = initial,
            ForeColor = TextMain,
            Font = new Font("Segoe UI", 10.5f, FontStyle.Bold),
            AutoSize = false,
            Size = new Size(width - 14, 26),
            AutoEllipsis = true,
            Location = new Point(9, 23),
        };
        p.Controls.Add(val);
        return (val, p);
    }

    void DragStart(object? sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        ReleaseCapture();
        SendMessage(Handle, WM_NCLBUTTONDOWN, HTCAPTION, 0);
        SavePosition();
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
        SavePosition();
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
        FitHeightToActiveTab();
    }

    static void StyleTab(Button b, bool active)
    {
        b.BackColor = active ? AccentCyan : PanelBg;
        b.ForeColor = active ? Color.FromArgb(6, 16, 30) : TextMuted;
    }

    void FitHeightToActiveTab()
    {
        const int chromeH = 40 + 22 + 2; // header + footer + border
        int desired = _activeTab switch
        {
            0 => chromeH + 18 + 32 + 20 + (_stakesBar.Visible ? 48 : 0) + _liveContentHeight,
            1 => chromeH + 18 + 28 + 66 + _sessionContentHeight,
            _ => chromeH + 24 + 150,
        };
        var wa = Screen.FromControl(this).WorkingArea;
        var maxH = Math.Max(300, wa.Height - 80);
        Height = Math.Clamp(desired, 220, maxH);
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

        // YOU vs. OPPONENT Stakes Header (visible when we have at least one found opponent)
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

        _liveCards.SuspendLayout();
        foreach (Control old in _liveCards.Controls) old.Dispose();
        _liveCards.Controls.Clear();

        var totalCardsH = 0;
        if (players.Count == 0)
        {
            var empty = new Label
            {
                Text = "No opponents scouted yet — queue a match in Borderless Windowed for live loading-screen cards, press Alt+S, or search any player above (supports Name:Legend).",
                ForeColor = TextMuted,
                MaximumSize = new Size(HudWidth - 36, 0),
                AutoSize = true,
                Padding = new Padding(2, 8, 2, 6),
            };
            _liveCards.Controls.Add(empty);
            totalCardsH = 56;
        }
        else
        {
            const int cardW = HudWidth - 30;
            foreach (var p in players)
            {
                var card = new EsportsCardPanel(p, cardW, path =>
                {
                    HideAndRestoreFocus(restoreFocus: false);
                    _onOpenMainPath(path);
                });
                card.Margin = new Padding(0, 0, 0, 8);
                _liveCards.Controls.Add(card);
                totalCardsH += card.Height + 8;
            }
        }
        _liveCards.ResumeLayout();
        _liveContentHeight = totalCardsH + 12;
        FitHeightToActiveTab();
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
            _sessionContentHeight = 54;
            FitHeightToActiveTab();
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

            _sessMatches.SuspendLayout();
            foreach (Control old in _sessMatches.Controls) old.Dispose();
            _sessMatches.Controls.Clear();

            var rowsH = 0;
            if (s.RecentMatches.Count == 0)
            {
                _sessMatches.Controls.Add(new Label
                {
                    Text = "No matches in the last 4 hours — finish a match and auto-upload populates your live session here.",
                    ForeColor = TextMuted,
                    MaximumSize = new Size(HudWidth - 36, 0),
                    AutoSize = true,
                    Padding = new Padding(2, 8, 2, 6),
                });
                rowsH = 48;
            }
            else
            {
                foreach (var m in s.RecentMatches)
                {
                    var row = BuildMatchRow(m);
                    _sessMatches.Controls.Add(row);
                    rowsH += row.Height + 5;
                }
            }
            _sessMatches.ResumeLayout();
            _sessionContentHeight = Math.Min(360, rowsH + 10);
            FitHeightToActiveTab();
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
            Size = new Size(HudWidth - 30, 38),
            BackColor = PanelBg,
            Margin = new Padding(0, 0, 0, 5),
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
            Font = new Font("Segoe UI", 8.5f, FontStyle.Bold),
            TextAlign = ContentAlignment.MiddleCenter,
            Size = new Size(24, 22),
            Location = new Point(10, 8),
            Cursor = Cursors.Hand,
        };

        var lblMain = new Label
        {
            Text = $"{m.Legend ?? "Match"} vs {m.OpponentName ?? "Opponent"}",
            ForeColor = TextMain,
            Font = new Font("Segoe UI", 9.2f, FontStyle.Bold),
            AutoSize = false,
            Size = new Size(330, 20),
            AutoEllipsis = true,
            Location = new Point(42, 9),
            Cursor = Cursors.Hand,
        };

        var gradeTxt = !string.IsNullOrWhiteSpace(m.Grade)
            ? (m.Score is int sc ? $"{m.Grade} ({sc})" : m.Grade!)
            : "Queued";
        var lblGrade = new Label
        {
            Text = gradeTxt,
            ForeColor = !string.IsNullOrWhiteSpace(m.Grade) ? EsportsCardPanel.GradeColor(m.Grade!) : TextMuted,
            Font = new Font("Segoe UI", 8.8f, FontStyle.Bold),
            TextAlign = ContentAlignment.MiddleRight,
            Size = new Size(76, 20),
            Location = new Point(378, 9),
            Cursor = Cursors.Hand,
        };

        var lblAgo = new Label
        {
            Text = FormatAgo(m.PlayedAt),
            ForeColor = TextMuted,
            Font = new Font("Segoe UI", 8f),
            TextAlign = ContentAlignment.MiddleRight,
            Size = new Size(78, 20),
            Location = new Point(462, 9),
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
        var screen = refHwnd != IntPtr.Zero ? Screen.FromHandle(refHwnd) : Screen.PrimaryScreen;
        var wa = (screen ?? Screen.PrimaryScreen)!.WorkingArea;
        if (saved != null)
        {
            var pt = new Point(saved.X, saved.Y);
            if (Screen.AllScreens.Any(s => s.WorkingArea.Contains(pt)))
            {
                Location = new Point(Math.Min(pt.X, wa.Right - Width), Math.Min(pt.Y, wa.Bottom - Height));
                return;
            }
        }
        Location = new Point(wa.Left + (wa.Width - Width) / 2, wa.Top + Math.Max(24, (wa.Height - Height) / 3));
    }

    void SavePosition()
    {
        try
        {
            var cfg = _getConfig();
            cfg.HudBounds = new WindowRect { X = Left, Y = Top, Width = Width, Height = Height };
            cfg.Save();
        }
        catch { }
    }

    public void ForceClose()
    {
        _allowClose = true;
        if (!IsDisposed) Close();
    }

    /// <summary>Compact custom-drawn YOU vs. OPPONENT stakes banner at top of Live Match tab.</summary>
    sealed class StakesHeaderPanel : Control
    {
        static readonly Font FontSide = new("Segoe UI", 9f, FontStyle.Bold);
        static readonly Font FontStakes = new("Segoe UI", 9.5f, FontStyle.Bold);
        static readonly Font FontMini = new("Segoe UI", 6.8f, FontStyle.Bold);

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

            var r = new RectangleF(0.5f, 2f, Width - 1.5f, Height - 6f);
            using var path = EsportsCardPanel.RoundedRect(r, 7);
            using var bg = new LinearGradientBrush(r, Color.FromArgb(18, 30, 58), Color.FromArgb(12, 20, 40), LinearGradientMode.Horizontal);
            using var pen = new Pen(BorderCol, 1f);
            g.FillPath(bg, path);
            g.DrawPath(pen, path);

            var centerW = _stakes != null ? 132f : 42f;
            var sideW = (r.Width - centerW - 24f) / 2f;

            using var leftBrush = new SolidBrush(AccentCyan);
            using var rightBrush = new SolidBrush(TextMain);
            using var miniBrush = new SolidBrush(TextMuted);

            g.DrawString("YOU", FontMini, miniBrush, r.Left + 10f, r.Top + 4f);
            g.DrawString(_selfLabel, FontSide, leftBrush, new RectangleF(r.Left + 10f, r.Top + 14f, sideW, 18f),
                new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap });

            var rightX = r.Right - sideW - 10f;
            using var rAlign = new StringFormat { Alignment = StringAlignment.Far, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
            g.DrawString("OPPONENT", FontMini, miniBrush, new RectangleF(rightX, r.Top + 4f, sideW, 12f), rAlign);
            g.DrawString(_oppLabel, FontSide, rightBrush, new RectangleF(rightX, r.Top + 14f, sideW, 18f), rAlign);

            var cRect = new RectangleF(r.Left + (r.Width - centerW) / 2f, r.Top + 6f, centerW, r.Height - 12f);
            using var cp = EsportsCardPanel.RoundedRect(cRect, 5);
            using var cb = new SolidBrush(Color.FromArgb(10, 16, 30));
            g.FillPath(cb, cp);

            if (_stakes != null)
            {
                var gainTxt = $"+{_stakes.WinGain}";
                var dropTxt = $"-{_stakes.LossDrop}";
                var halfW = cRect.Width / 2f;
                using var sfCenter = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                using var gb = new SolidBrush(AccentGreen);
                using var db = new SolidBrush(AccentRed);
                g.DrawString(gainTxt, FontStakes, gb, new RectangleF(cRect.Left, cRect.Top, halfW - 2f, cRect.Height), sfCenter);
                g.DrawString("/", FontSide, miniBrush, cRect, sfCenter);
                g.DrawString(dropTxt, FontStakes, db, new RectangleF(cRect.Left + halfW + 2f, cRect.Top, halfW - 2f, cRect.Height), sfCenter);
            }
            else
            {
                using var sfCenter = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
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

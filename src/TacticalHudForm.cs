using System.ComponentModel;
using System.Drawing.Drawing2D;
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
/// The Alt+T Tactical HUD: a native window (GDI+ WinForms, no WebView2) with the live opponent, the last match, the session and the
/// combo tools. Drag it by the header, resize it at any edge or the corner grip. Its height follows the content until the user sizes it.
/// </summary>
sealed partial class TacticalHudForm : Form
{
    const int WS_EX_TOOLWINDOW = 0x00000080;
    const int WM_NCLBUTTONDOWN = 0x00A1;
    const int WM_NCHITTEST = 0x0084;
    const int HTTRANSPARENT = -1;
    const int HTCAPTION = 2;
    const int HTLEFT = 10, HTRIGHT = 11, HTTOP = 12, HTTOPLEFT = 13, HTTOPRIGHT = 14, HTBOTTOM = 15, HTBOTTOMLEFT = 16, HTBOTTOMRIGHT = 17;

    const string LiveHint = "Opponents show up here by themselves while Brawlhalla loads a match.";

    readonly Func<Config> _getConfig;
    readonly Api _api;
    readonly ScoutController _scout;
    readonly Func<LastMatchSnapshot> _getLastMatch;
    readonly Action<string> _onOpenMainPath;

    readonly EdgePanel _header = new() { Dock = DockStyle.Top, BackColor = OverlayTheme.BgHeader, Cursor = Cursors.SizeAll };
    readonly EdgePanel _footer = new() { Dock = DockStyle.Bottom, BackColor = OverlayTheme.BgHeader };
    readonly RoundedButton[] _tabs;
    readonly EdgePanel[] _panes;
    readonly RoundedButton _fullApp = new() { Text = "Full app" };
    readonly RoundedButton _close = new() { Text = "×", TextPx = 18f, IsQuiet = true, AccessibleName = "Hide" };

    // live match
    readonly BufferedPanel _searchBar = new() { Dock = DockStyle.Top, BackColor = OverlayTheme.BgWindow };
    readonly TextField _searchField = new("Player name, or name:legend");
    readonly RoundedButton _searchBtn = new() { Text = "Scout", IsPrimary = true };
    readonly RoundedButton _scanBtn = new() { Text = "Scan game screen" };
    readonly Label _liveStatus = MakeStatus(LiveHint);
    readonly MatchupBar _matchup = new() { Dock = DockStyle.Top, Visible = false };
    readonly DarkScrollPanel _liveScroll = new() { Dock = DockStyle.Fill };

    // last match
    readonly BufferedPanel _lastHeader = new() { Dock = DockStyle.Top, BackColor = OverlayTheme.BgWindow };
    readonly Label _lastSub = MakeStatus("Your last match");
    readonly RoundedButton _openReplayBtn = new() { Text = "2D replay ↗", IsPrimary = true, Enabled = false };
    readonly RoundedButton _refreshLastBtn = new() { Text = "Refresh" };
    readonly DarkScrollPanel _lastScroll = new() { Dock = DockStyle.Fill };
    bool _loadingLastMatch;

    // session
    readonly BufferedPanel _sessHeader = new() { Dock = DockStyle.Top, BackColor = OverlayTheme.BgWindow };
    readonly Label _sessSub = MakeStatus("Your session");
    readonly RoundedButton _refreshSessBtn = new() { Text = "Refresh" };
    readonly SessionSummary _summary = new() { Dock = DockStyle.Top };
    readonly DarkScrollPanel _sessScroll = new() { Dock = DockStyle.Fill };

    // combos
    readonly DarkScrollPanel _comboScroll = new() { Dock = DockStyle.Fill };
    readonly ComboPanel _combos;

    readonly ToolTip _tips = new();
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

        Text = "HallaStats Tactical HUD";
        FormBorderStyle = FormBorderStyle.None;
        AutoScaleMode = AutoScaleMode.None;
        TopMost = true;
        ShowInTaskbar = false;
        KeyPreview = true;
        DoubleBuffered = true;
        BackColor = OverlayTheme.BgWindow;
        ForeColor = OverlayTheme.TextPrimary;
        Opacity = 0.98;

        // ---- header ----
        _header.MouseDown += DragStart;
        _header.Paint += (_, e) =>
        {
            OverlayTheme.Prepare(e.Graphics);
            OverlayTheme.Text(e.Graphics, "HALLASTATS", OverlayTheme.F(Face.DisplayBold, 17f, S1), OverlayTheme.AccentCyan, new RectangleF(S(18), 0, S(110), _header.Height));
            OverlayTheme.Line(e.Graphics, 0, _header.Height - 1, _header.Width, _header.Height - 1);
        };
        _tabs = [MakeTab("Live match", 0), MakeTab("Last match", 1), MakeTab("Session", 2), MakeTab("Combos", 3)];
        _header.Controls.AddRange(_tabs);
        _fullApp.Click += (_, _) => OpenMain("/");
        _close.Click += (_, _) => HideAndRestoreFocus();
        _tips.SetToolTip(_fullApp, "Open HallaStats in the main window");
        _tips.SetToolTip(_close, "Hide (Esc)");
        _header.Controls.AddRange([_fullApp, _close]);

        // ---- live match ----
        _searchField.Box.AccessibleName = "Player to scout";
        _searchField.Box.KeyDown += (_, e) =>
        {
            if (e.KeyCode != Keys.Enter) return;
            e.SuppressKeyPress = true;
            _ = RunManualSearchAsync();
        };
        _searchBtn.Click += (_, _) => _ = RunManualSearchAsync();
        _scanBtn.Click += (_, _) => _ = RunScreenScanAsync();
        _tips.SetToolTip(_scanBtn, "Reads the names from Brawlhalla's loading screen");
        _searchBar.Controls.AddRange([_searchField, _searchBtn, _scanBtn]);
        _liveStatus.Dock = DockStyle.Top;
        var live = MakePane(_liveScroll, _matchup, _liveStatus, _searchBar);

        // ---- last match ----
        _openReplayBtn.Click += (_, _) => OpenLastMatchReplay();
        _refreshLastBtn.Click += (_, _) => _ = FetchLatestRecapIfNeededAsync(force: true);
        _tips.SetToolTip(_openReplayBtn, "Watch the full 2D replay in the main window");
        _lastHeader.Controls.AddRange([_lastSub, _refreshLastBtn, _openReplayBtn]);
        var last = MakePane(_lastScroll, _lastHeader);

        // ---- session ----
        _refreshSessBtn.Click += (_, _) => _ = LoadSessionAsync();
        _sessHeader.Controls.AddRange([_sessSub, _refreshSessBtn]);
        var session = MakePane(_sessScroll, _summary, _sessHeader);

        // ---- combos ----
        _combos = new ComboPanel(
            () => _getConfig().CodexHotkey,
            () => { HideAndRestoreFocus(restoreFocus: false); onOpenCodexOverlay(); },
            () => { HideAndRestoreFocus(restoreFocus: false); onOpenQueueOverlay(); },
            () => OpenMain("/combos"));
        _comboScroll.SetItems([_combos]);
        var combos = MakePane(_comboScroll);

        _panes = [live, last, session, combos];

        // ---- footer ----
        _footer.Paint += (_, e) =>
        {
            var g = e.Graphics;
            OverlayTheme.Prepare(g);
            var s = S1;
            OverlayTheme.Line(g, 0, 0, _footer.Width, 0);
            var cy = _footer.Height / 2f;
            var x = OverlayTheme.DrawKeycapHint(g, "Esc", "hide", 18f * s, cy, s);
            var hk = _getConfig().HudHotkey;
            if (!string.IsNullOrWhiteSpace(hk)) OverlayTheme.DrawKeycapHint(g, hk, "show or hide", x, cy, s);

            var f = OverlayTheme.F(Face.Text, OverlayTheme.SizeSmall, s);
            var right = _footer.Width - 34f * s;
            var w = OverlayTheme.Width(g, "EAC-safe", f);
            OverlayTheme.Text(g, "EAC-safe", f, OverlayTheme.TextDim, new RectangleF(right - w, 0, w + 1, _footer.Height));
            using (var dot = new SolidBrush(OverlayTheme.AccentGreen)) g.FillEllipse(dot, right - w - 12f * s, cy - 3f * s, 6f * s, 6f * s);

            using var grip = new SolidBrush(OverlayTheme.BorderBright);
            for (var row = 0; row < 3; row++)
                for (var col = 0; col <= row; col++)
                    g.FillEllipse(grip, _footer.Width - (7 + col * 4) * s, _footer.Height - (7 + (2 - row) * 4) * s, 2.4f * s, 2.4f * s);
        };

        Controls.AddRange(_panes);
        Controls.Add(_footer);
        Controls.Add(_header);

        ApplyScale();
        _programmaticResize = true;
        Size = new Size(S(740), S(450));
        _programmaticResize = false;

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

    float S1 => OverlayTheme.Scale(this);
    int S(float logical) => (int)Math.Round(logical * S1);

    static Label MakeStatus(string text) => new()
    {
        Text = text, UseMnemonic = false, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft,
        ForeColor = OverlayTheme.TextMuted, BackColor = OverlayTheme.BgWindow,
    };

    RoundedButton MakeTab(string text, int index)
    {
        var b = new RoundedButton { Text = text, IsTab = true, TextPx = OverlayTheme.SizeBody };
        b.Click += (_, _) => SelectTab(index);
        return b;
    }

    static EdgePanel MakePane(params Control[] children)
    {
        var p = new EdgePanel { Dock = DockStyle.Fill, BackColor = OverlayTheme.BgWindow, Visible = false };
        p.Controls.AddRange(children);
        return p;
    }

    /// <summary>Every size of the window for the current monitor scale. Runs again when the window moves to a monitor with another scale.</summary>
    void ApplyScale()
    {
        MinimumSize = new Size(S(640), S(300));
        _header.Height = S(50);
        _footer.Height = S(30);
        foreach (var p in _panes) p.Padding = new Padding(S(16), S(14), S(16), S(12));

        var x = S(120);
        foreach (var t in _tabs)
        {
            t.SizeToText(S1, 50);
            t.Location = new Point(x, 0);
            x += t.Width + S(2);
        }
        _fullApp.SizeToText(S1, 28);
        _close.Size = new Size(S(30), S(28));

        var status = OverlayTheme.F(Face.Text, OverlayTheme.SizeSmall, S1);
        var title = OverlayTheme.F(Face.Semi, OverlayTheme.SizeBody, S1);
        _liveStatus.Font = status;
        _lastSub.Font = _sessSub.Font = title;

        _searchBar.Height = S(36);
        _liveStatus.Height = S(30);
        _matchup.Height = S(42);
        _searchBtn.SizeToText(S1, 34, 80);
        _scanBtn.SizeToText(S1, 34);
        _lastHeader.Height = _sessHeader.Height = S(42);
        _openReplayBtn.SizeToText(S1, 30);
        _refreshLastBtn.SizeToText(S1, 30);
        _refreshSessBtn.SizeToText(S1, 30);
        _summary.Height = S(96);
        foreach (var sc in new[] { _liveScroll, _lastScroll, _sessScroll, _comboScroll }) sc.ItemGap = S(sc == _sessScroll ? 6 : 10);
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        _programmaticResize = true;
        try
        {
            base.OnDpiChanged(e);
            Bounds = e.SuggestedRectangle;
            ApplyScale();
        }
        finally { _programmaticResize = false; }
        LayoutInnerControls();
        Invalidate(true);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        OverlayTheme.ApplyRoundedWindow(Handle);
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
            var hit = HitEdge(PointToClient(new Point(unchecked((short)(long)m.LParam), unchecked((short)((long)m.LParam >> 16)))));
            if (hit != 0) { m.Result = hit; return; }
        }
        base.WndProc(ref m);
    }

    /// <summary>Which edge or corner a point of the window belongs to, or 0. The corner grip is larger than the edges.</summary>
    int HitEdge(Point pt)
    {
        var edge = S(5);
        var corner = S(18);
        if (pt.X >= Width - corner && pt.Y >= Height - corner) return HTBOTTOMRIGHT;
        corner = S(10);
        if (pt.X <= corner && pt.Y >= Height - corner) return HTBOTTOMLEFT;
        if (pt.X >= Width - corner && pt.Y <= corner) return HTTOPRIGHT;
        if (pt.X <= corner && pt.Y <= corner) return HTTOPLEFT;
        if (pt.X <= edge) return HTLEFT;
        if (pt.X >= Width - edge) return HTRIGHT;
        if (pt.Y <= edge) return HTTOP;
        if (pt.Y >= Height - edge) return HTBOTTOM;
        return 0;
    }

    /// <summary>The panels cover the whole window, so they pass the mouse on to the form at its edges: that makes the edges resizable.</summary>
    sealed class EdgePanel : BufferedPanel
    {
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_NCHITTEST && FindForm() is TacticalHudForm f)
            {
                var pt = f.PointToClient(new Point(unchecked((short)(long)m.LParam), unchecked((short)((long)m.LParam >> 16))));
                if (f.HitEdge(pt) != 0) { m.Result = HTTRANSPARENT; return; }
            }
            base.WndProc(ref m);
        }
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
        if (_panes == null) return;
        _close.Location = new Point(_header.Width - _close.Width - S(12), (_header.Height - _close.Height) / 2);
        _fullApp.Location = new Point(_close.Left - _fullApp.Width - S(6), _close.Top);

        var gap = S(8);
        _scanBtn.Location = new Point(_searchBar.Width - _scanBtn.Width, 0);
        _searchBtn.Location = new Point(_scanBtn.Left - _searchBtn.Width - gap, 0);
        _searchField.SetBounds(0, 0, Math.Max(S(120), _searchBtn.Left - gap), _searchBtn.Height);

        _openReplayBtn.Location = new Point(_lastHeader.Width - _openReplayBtn.Width, 0);
        _refreshLastBtn.Location = new Point(_openReplayBtn.Left - _refreshLastBtn.Width - gap, 0);
        _lastSub.SetBounds(0, 0, Math.Max(S(80), _refreshLastBtn.Left - gap), _refreshLastBtn.Height);
        _refreshSessBtn.Location = new Point(_sessHeader.Width - _refreshSessBtn.Width, 0);
        _sessSub.SetBounds(0, 0, Math.Max(S(80), _refreshSessBtn.Left - gap), _refreshSessBtn.Height);
    }

    void OpenMain(string path)
    {
        HideAndRestoreFocus(restoreFocus: false);
        _onOpenMainPath(path);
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
        for (var i = 0; i < _panes.Length; i++)
        {
            _panes[i].Visible = idx == i;
            _tabs[i].IsActiveTab = idx == i;
        }
        LayoutInnerControls();

        if (idx == 0) RefreshLiveMatchCards();
        else if (idx == 1) { RefreshLastMatch(); _ = FetchLatestRecapIfNeededAsync(force: false); }
        else if (idx == 2) _ = LoadSessionAsync();
        else FitHeightToActiveTab(forceAutoFit: !_userResizedHeight);
    }

    void FitHeightToActiveTab(bool forceAutoFit = true)
    {
        LayoutInnerControls();
        var wa = Screen.FromControl(this).WorkingArea;
        var maxH = Math.Max(MinimumSize.Height, (int)(wa.Height * 0.82));
        var chromeH = _header.Height + _footer.Height + Padding.Vertical + _panes[_activeTab].Padding.Vertical;

        int desired = chromeH + _activeTab switch
        {
            0 => _searchBar.Height + _liveStatus.Height + (_liveScroll.Tag is true ? _matchup.Height : 0) + _liveScroll.TotalContentHeight,
            1 => _lastHeader.Height + _lastScroll.TotalContentHeight,
            2 => _sessHeader.Height + _summary.Height + _sessScroll.TotalContentHeight,
            _ => _comboScroll.TotalContentHeight,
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
            ? $"{(_scout.LastIs2v2 ? "2v2" : "1v1")}, scouted {Ago(dt)}"
            : LiveHint;
        RenderPlayers(last, stamp);
    }

    internal void ShowPlayersForTest(List<ScoutPlayer> players, string? statusMsg = null)
        => RenderPlayers(players, statusMsg ?? "Live match scouted");

    internal void SelectTabForTest(int idx)
        => SelectTab(idx);

    internal DarkScrollPanel ActiveScrollForTest => _activeTab switch { 0 => _liveScroll, 1 => _lastScroll, 2 => _sessScroll, _ => _comboScroll };

    int CardWidth => Math.Max(S(300), ClientSize.Width - _panes[0].Padding.Horizontal);

    void RenderPlayers(List<ScoutPlayer> players, string? statusMsg)
    {
        if (!string.IsNullOrWhiteSpace(statusMsg)) _liveStatus.Text = statusMsg;

        var found = players.Where(p => p.Found).ToList();
        var self = _scout.SelfInfo;
        var showBar = found.Count > 0 && self.Elo != null;
        if (showBar) _matchup.Set(self.Name ?? "You", self.Elo!.Value, found);
        _matchup.Visible = showBar;
        _liveScroll.Tag = showBar; // Visible reads false while the pane itself is hidden

        _liveScroll.SetItems(players.Count == 0
            ? [new EmptyState("No opponent yet",
                "Play in borderless windowed mode: the names are read from the loading screen and the cards appear here. You can also search a player above, or scan the game screen yourself.",
                _getConfig().ScoutHotkey, "scans the game screen")]
            : players.Select(Control (p) => new EsportsCardPanel(p, CardWidth, OpenMain)).ToList());
        FitHeightToActiveTab(forceAutoFit: true);
    }

    public void RefreshLastMatch()
    {
        var snap = _getLastMatch();
        Control item;

        if (snap.Recap is { } recap)
        {
            _openReplayBtn.Enabled = recap.MatchId > 0;
            var ago = snap.UpdatedAtUtc is DateTime dt ? $", {Ago(dt)}" : "";
            _lastSub.Text = snap.IsAnalysing ? "Analysing your new match. This is the one before." : $"Match #{recap.MatchId}{ago}";
            item = new LastMatchBreakdownPanel(recap, CardWidth, () =>
            {
                _lastScroll.ReflowChildren();
                if (_activeTab == 1) FitHeightToActiveTab(forceAutoFit: true);
            });
        }
        else if (snap.IsAnalysing)
        {
            _openReplayBtn.Enabled = false;
            _lastSub.Text = "Your last match";
            var vs = snap.Opponents.Count > 0 ? $"Against {string.Join(" and ", snap.Opponents.Select(OpponentCard.DisplayName))}. " : "";
            item = new EmptyState("Analysing your match…", $"{vs}Your grade, stats, weapons and habits appear here as soon as it is done.", busy: true);
        }
        else
        {
            _openReplayBtn.Enabled = false;
            _lastSub.Text = "Your last match";
            item = new EmptyState("No match yet", "Finish a match and its breakdown stays here: grade, stats, weapons, dodges and habits. Refresh gets your most recent analysed match.");
        }

        _lastScroll.SetItems([item]);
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

            _lastSub.Text = "Loading your last match…";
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
            if (!IsDisposed) _lastSub.Text = $"Could not load your last match: {ex.Message}";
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
        OpenMain(string.IsNullOrWhiteSpace(recap.Link) ? $"/match/{recap.MatchId}" : recap.Link!);
    }

    async Task RunManualSearchAsync()
    {
        var q = _searchField.Box.Text.Trim();
        if (q.Length < 2)
        {
            _liveStatus.Text = "Type at least 2 characters to scout.";
            return;
        }
        if (string.IsNullOrWhiteSpace(_getConfig().Token))
        {
            _liveStatus.Text = "Connect your HallaStats account first: Full app, then Uploader.";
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
            _sessSub.Text = "Your session";
            _summary.Set(null);
            _sessScroll.SetItems([new EmptyState("Not connected", "Connect your HallaStats account to follow your session here: Full app, then Uploader.")]);
            FitHeightToActiveTab(forceAutoFit: true);
            return;
        }
        _sessSub.Text = "Loading your session…";
        try
        {
            var s = await _api.GetSessionAsync();
            if (IsDisposed) return;

            _sessSub.Text = $"{s.Name ?? "Your session"}{(string.IsNullOrWhiteSpace(s.Region) ? "" : $", {s.Region}")}";
            _summary.Set(s);
            _sessScroll.SetItems(s.RecentMatches.Count == 0
                ? [new EmptyState("No matches in the last 4 hours", "Your matches show up here by themselves after they are uploaded.")]
                : s.RecentMatches.Select(Control (m) => new MatchRow(m, () => OpenMain($"/match/{m.Id}"))).ToList());
            FitHeightToActiveTab(forceAutoFit: true);
        }
        catch (Exception ex)
        {
            if (!IsDisposed) _sessSub.Text = $"Could not load your session: {ex.Message}";
        }
    }

    static string FormatAgo(string? iso)
    {
        if (string.IsNullOrWhiteSpace(iso) || !DateTime.TryParse(iso, out var dt)) return "";
        return Ago(dt);
    }

    static string Ago(DateTime dt)
    {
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

    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] static extern bool IsWindow(IntPtr hWnd);
    [DllImport("user32.dll")] static extern bool ReleaseCapture();
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr hWnd, int msg, int wParam, int lParam);
}

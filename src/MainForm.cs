using HallaStatsUploader.Scout;
using Microsoft.Web.WebView2.WinForms;

namespace HallaStatsUploader;

/// <summary>
/// Main HallaStats Desktop window embedding https://hallastats.app via shared WebView2.
/// Close button hides to system tray + suspends WebView2 immediately (0% CPU) and disposes WebView2 after
/// 10 minutes hidden so in-game background RAM stays ~25-35 MB while replay auto-uploading stays live.
/// </summary>
sealed class MainForm : Form
{
    readonly Func<Config> _getConfig;
    readonly Action<string> _onTokenReceived;
    readonly Action _onOpenOverlay;
    readonly Action _onOpenCodex;
    readonly Action _onOpenSettings;
    readonly Action _onUploadExisting;
    readonly Action _onInstallUpdate;

    readonly BufferedPanel _bar = new() { Dock = DockStyle.Top, BackColor = OverlayTheme.BgHeader };
    readonly StatusBadge _status = new();
    readonly RoundedButton _btnHud = new() { Text = "Tactical HUD" };
    readonly RoundedButton _btnCodex = new() { Text = "Combos" };
    readonly RoundedButton _btnReload = new() { Text = "Reload" };
    readonly RoundedButton _btnSettings = new() { Text = "Settings" };

    readonly Banner _banner = new();
    readonly RoundedButton _btnDismiss = new() { Text = "Dismiss" };
    readonly System.Windows.Forms.Timer _bannerTimer = new() { Interval = 20_000 };
    readonly Banner _update = new() { Accent = OverlayTheme.AccentCyan };
    readonly RoundedButton _btnInstall = new() { Text = "Install & Restart", IsPrimary = true };
    readonly RoundedButton _btnLater = new() { Text = "Later" };

    readonly BufferedPanel _strip = new() { Dock = DockStyle.Bottom, BackColor = OverlayTheme.BgHeader };
    readonly Label _stripLabel = MakeLabel(OverlayTheme.TextDim);
    readonly RoundedButton _btnExisting = new() { Text = "Upload existing replays…" };
    readonly ToolTip _tips = new();

    readonly Panel _hostPanel = new() { Dock = DockStyle.Fill, BackColor = OverlayTheme.BgWindow };
    readonly SplashPanel _splash;
    readonly System.Windows.Forms.Timer _idleDisposeTimer;

    WebView2? _web;
    bool _webReady;
    bool _initializing;
    string _pendingUrl;
    bool _allowClose;

    public MainForm(
        Func<Config> getConfig,
        Action<string> onTokenReceived,
        Action onOpenOverlay,
        Action onOpenCodex,
        Action onOpenSettings,
        Action onUploadExisting,
        Action onInstallUpdate)
    {
        _getConfig = getConfig;
        _onTokenReceived = onTokenReceived;
        _onOpenOverlay = onOpenOverlay;
        _onOpenCodex = onOpenCodex;
        _onOpenSettings = onOpenSettings;
        _onUploadExisting = onUploadExisting;
        _onInstallUpdate = onInstallUpdate;
        _pendingUrl = getConfig().Site + "/";

        Text = "HallaStats Desktop";
        AutoScaleMode = AutoScaleMode.None;
        BackColor = OverlayTheme.BgWindow;
        ForeColor = OverlayTheme.TextPrimary;
        StartPosition = FormStartPosition.CenterScreen;
        try { using var s = typeof(MainForm).Assembly.GetManifestResourceStream("app.ico"); if (s != null) Icon = new Icon(s); } catch { }

        ApplyScale();
        var wa = (Screen.PrimaryScreen ?? Screen.AllScreens[0]).WorkingArea;
        Size = new Size(Math.Min(S(1280), wa.Width - 32), Math.Min(S(820), wa.Height - 32));
        ApplySavedBounds(getConfig().WindowBounds);

        // Top bar: what the uploader is doing on the left, the tools on the right
        _bar.Paint += (_, e) => OverlayTheme.Line(e.Graphics, 0, _bar.Height - 1, _bar.Width, _bar.Height - 1);
        _btnHud.Click += (_, _) => _onOpenOverlay();
        _btnCodex.Click += (_, _) => _onOpenCodex();
        _btnReload.Click += (_, _) => Reload();
        _btnSettings.Click += (_, _) => _onOpenSettings();
        _tips.SetToolTip(_btnReload, "Load this page again");
        _tips.SetToolTip(_btnSettings, "Token, replay folder and hotkeys");
        _btnHud.MouseEnter += (_, _) => _tips.SetToolTip(_btnHud, WithKey("Show or hide the Tactical HUD", _getConfig().HudHotkey));
        _btnCodex.MouseEnter += (_, _) => _tips.SetToolTip(_btnCodex, WithKey("Show or hide the combo codex", _getConfig().CodexHotkey));
        _bar.Controls.AddRange([_status, _btnHud, _btnCodex, _btnReload, _btnSettings]);
        _bar.Layout += (_, _) => LayoutBar();

        _splash = new SplashPanel(Reload);
        _splash.ShowLoading("Loading…");
        _hostPanel.Controls.Add(_splash);

        // Shown after Save / pairing: did the setup work?
        _btnDismiss.Click += (_, _) => HideBanner();
        _banner.SetButtons(_btnDismiss);
        _bannerTimer.Tick += (_, _) => HideBanner();

        // A newer version is out (Updater.cs). Stays until it is installed or put off.
        _btnInstall.Click += (_, _) => _onInstallUpdate();
        _btnLater.Click += (_, _) => _update.Visible = false;
        _tips.SetToolTip(_btnInstall, "Download the new version, check it and restart");
        _tips.SetToolTip(_btnLater, "Hide this. The tray menu can still install it.");
        _update.SetButtons(_btnLater, _btnInstall);

        // Always there: the last upload, and older-replay progress
        _strip.Paint += (_, e) => OverlayTheme.Line(e.Graphics, 0, 0, _strip.Width, 0);
        _btnExisting.Click += (_, _) => _onUploadExisting();
        _tips.SetToolTip(_btnExisting, "Upload replays from before you set up the app");
        _strip.Controls.AddRange([_stripLabel, _btnExisting]);
        _strip.Layout += (_, _) =>
        {
            var s = OverlayTheme.Scale(this);
            _btnExisting.SizeToText(s, 26);
            _btnExisting.Location = new Point(_strip.Width - _btnExisting.Width - S(12), (_strip.Height - _btnExisting.Height) / 2);
            _stripLabel.SetBounds(S(16), 0, Math.Max(50, _btnExisting.Left - S(28)), _strip.Height);
        };

        Controls.Add(_hostPanel);
        Controls.Add(_strip);
        Controls.Add(_banner);
        Controls.Add(_update);
        Controls.Add(_bar);

        // Dispose WebView2 after 10 min hidden in tray to return idle RAM to ~25-35 MB
        _idleDisposeTimer = new System.Windows.Forms.Timer { Interval = 10 * 60_000 };
        _idleDisposeTimer.Tick += (_, _) =>
        {
            _idleDisposeTimer.Stop();
            if (!Visible) DisposeWebView();
        };

        FormClosing += OnClosing;
    }

    int S(float logical) => (int)Math.Round(logical * OverlayTheme.Scale(this));

    static Label MakeLabel(Color color) => new() { UseMnemonic = false, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft, ForeColor = color, BackColor = Color.Transparent };

    static string WithKey(string text, string? key) => string.IsNullOrWhiteSpace(key) ? text : $"{text} ({key})";

    void ApplyScale()
    {
        var s = OverlayTheme.Scale(this);
        var wa = (IsHandleCreated ? Screen.FromControl(this) : Screen.PrimaryScreen ?? Screen.AllScreens[0]).WorkingArea;
        MinimumSize = new Size(Math.Min(S(860), wa.Width), Math.Min(S(560), wa.Height));
        _bar.Height = S(54);
        _strip.Height = S(40);
        _stripLabel.Font = OverlayTheme.F(Face.Text, OverlayTheme.SizeSmall, s);
        _banner.ApplyScale(s);
        _update.ApplyScale(s);
    }

    void LayoutBar()
    {
        var s = OverlayTheme.Scale(this);
        var x = _bar.Width - S(12);
        foreach (var b in new[] { _btnSettings, _btnReload, _btnCodex, _btnHud })
        {
            b.SizeToText(s, 30);
            x -= b.Width;
            b.Location = new Point(x, (_bar.Height - b.Height) / 2);
            x -= S(6);
        }
        _status.SetBounds(S(12), 0, Math.Max(50, x - S(20)), _bar.Height - 1);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        OverlayTheme.ApplyDarkTitleBar(Handle);
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        ApplyScale();
        PerformLayout();
        LayoutBar();
        Invalidate(true);
    }

    /// <summary>The live state of the auto-uploader: a coloured pill, then the account and the watched folder (or the way out of a problem).</summary>
    sealed class StatusBadge : BufferedPanel
    {
        UploaderStatus _now = new(UploaderStatus.Tone.Off, "Starting…", "", "");

        public StatusBadge()
        {
            BackColor = OverlayTheme.BgHeader;
            AccessibleRole = AccessibleRole.StatusBar;
        }

        public void Set(UploaderStatus status)
        {
            if (_now == status) return;
            _now = status;
            AccessibleName = $"{status.Badge}. {status.Title}. {status.Detail}";
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            OverlayTheme.Prepare(g);
            var s = OverlayTheme.Scale(this);
            var color = _now.Color switch
            {
                UploaderStatus.Tone.Good => OverlayTheme.AccentGreen,
                UploaderStatus.Tone.Busy => OverlayTheme.AccentCyan,
                UploaderStatus.Tone.Bad => OverlayTheme.AccentRed,
                _ => OverlayTheme.TextMuted,
            };
            var font = OverlayTheme.F(Face.Semi, OverlayTheme.SizeBody, s);
            var (h, dot) = (30f * s, 9f * s);
            var pill = new RectangleF(1, (Height - h) / 2f, OverlayTheme.Width(g, _now.Badge, font) + 42f * s, h);
            using (var path = OverlayTheme.RoundedRect(pill, h / 2f))
            using (var fill = new SolidBrush(Color.FromArgb(38, color)))
            using (var edge = new Pen(Color.FromArgb(150, color), Math.Max(1f, s)))
            {
                g.FillPath(fill, path);
                g.DrawPath(edge, path);
            }
            using (var brush = new SolidBrush(color)) g.FillEllipse(brush, pill.X + 13f * s, pill.Y + (h - dot) / 2f, dot, dot);
            OverlayTheme.Text(g, _now.Badge, font, OverlayTheme.TextPrimary, new RectangleF(pill.X + 29f * s, pill.Y, pill.Width - 29f * s, h));

            var left = (int)(pill.Right + 12f * s);
            var w = Width - left;
            if (w < 40 * s) return;
            const TextFormatFlags line = TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding;
            var isPath = _now.Detail.Contains('\\');
            TextRenderer.DrawText(g, _now.Title, OverlayTheme.F(Face.Semi, OverlayTheme.SizeSmall, s), new Rectangle(left, (int)(9 * s), w, (int)(18 * s)), OverlayTheme.TextPrimary, line | TextFormatFlags.EndEllipsis);
            TextRenderer.DrawText(g, _now.Detail, OverlayTheme.F(Face.Text, OverlayTheme.SizeSmall, s), new Rectangle(left, (int)(27 * s), w, (int)(18 * s)), OverlayTheme.TextMuted, line | (isPath ? TextFormatFlags.PathEllipsis : TextFormatFlags.EndEllipsis));
        }
    }

    /// <summary>A message across the window: a coloured edge, a title, a line of text and its buttons.</summary>
    sealed class Banner : BufferedPanel
    {
        readonly Label _title = MakeLabel(OverlayTheme.TextPrimary);
        readonly Label _text = MakeLabel(OverlayTheme.TextMuted);
        RoundedButton[] _buttons = [];
        Color _accent = OverlayTheme.AccentGreen;
        float _s = 1f;

        public Banner()
        {
            Dock = DockStyle.Top;
            Visible = false;
            Controls.AddRange([_title, _text]);
        }

        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public Color Accent
        {
            get => _accent;
            set
            {
                _accent = value;
                var b = OverlayTheme.BgCardTop;
                int Mix(int back, int over) => back + (over - back) * 14 / 100;
                BackColor = Color.FromArgb(Mix(b.R, value.R), Mix(b.G, value.G), Mix(b.B, value.B));
            }
        }

        public Label Body => _text;

        /// <summary>From the right edge to the left.</summary>
        public void SetButtons(params RoundedButton[] buttons)
        {
            _buttons = buttons;
            Controls.AddRange(buttons);
        }

        public void SetText(string title, string text) => (_title.Text, _text.Text) = (title, text);

        public void ApplyScale(float s)
        {
            _s = s;
            Height = (int)(58 * s);
            _title.Font = OverlayTheme.F(Face.Semi, 14f, s);
            _text.Font = OverlayTheme.F(Face.Text, OverlayTheme.SizeSmall, s);
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            var x = Width - (int)(12 * _s);
            foreach (var b in _buttons)
            {
                b.SizeToText(_s, 30);
                x -= b.Width;
                b.Location = new Point(x, (Height - b.Height) / 2);
                x -= (int)(8 * _s);
            }
            var left = (int)(18 * _s);
            _title.SetBounds(left, (int)(9 * _s), Math.Max(50, x - left), (int)(20 * _s));
            _text.SetBounds(left, (int)(30 * _s), Math.Max(50, x - left), (int)(18 * _s));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            using var edge = new SolidBrush(_accent);
            e.Graphics.FillRectangle(edge, 0, 0, 4 * _s, Height);
            OverlayTheme.Line(e.Graphics, 0, Height - 1, Width, Height - 1);
        }
    }

    public void UpdateStatus(UploaderStatus status)
    {
        if (IsDisposed) return;
        _status.Set(status);
        _tips.SetToolTip(_status, $"{status.Title}\n{status.Detail}");
    }

    /// <summary>The bottom strip: what was uploaded last, or how far a bulk upload is.</summary>
    public void UpdateUploads(string? lastUpload, BackfillProgress? bulk)
    {
        if (IsDisposed) return;
        var running = bulk is { Running: true };
        _stripLabel.Text = running
            ? $"Uploading existing replays: {bulk!.Done:N0} of {bulk.Total:N0}  ·  {bulk.Uploaded:N0} uploaded, {bulk.Already:N0} already on HallaStats, {bulk.Skipped:N0} skipped"
            : lastUpload == null ? "No uploads from this PC yet" : $"Last upload: {lastUpload}";
        _tips.SetToolTip(_stripLabel, _stripLabel.Text);
        _btnExisting.Text = running ? "Stop" : "Upload existing replays…";
        _strip.PerformLayout();
    }

    /// <summary>Green when the setup works, red when it doesn't. A problem stays until dismissed or fixed.</summary>
    public void ShowBanner(bool ok, string title, string text)
    {
        if (IsDisposed) return;
        _banner.Accent = ok ? OverlayTheme.AccentGreen : OverlayTheme.AccentRed;
        _banner.SetText(title, text);
        _tips.SetToolTip(_banner.Body, text);
        _banner.Visible = true;
        _bannerTimer.Stop();
        if (ok) _bannerTimer.Start();
    }

    /// <summary>"Update available" with its button. While it installs the buttons are off; a problem turns the text into it.</summary>
    public void ShowUpdate(string version, string? problem = null, bool busy = false)
    {
        if (IsDisposed) return;
        _update.SetText(busy ? $"Installing {version}…" : $"Update available ({version})", problem ?? (busy ? "Downloading and checking it. HallaStats Desktop restarts by itself." : "Takes a few seconds. Your token, settings and upload history stay."));
        _tips.SetToolTip(_update.Body, _update.Body.Text);
        _btnInstall.Enabled = _btnLater.Enabled = !busy;
        _update.Visible = true;
    }

    void HideBanner()
    {
        _bannerTimer.Stop();
        _banner.Visible = false;
    }

    public void ShowAndNavigate(string? pathOrUrl = null)
    {
        _idleDisposeTimer.Stop();
        if (!string.IsNullOrWhiteSpace(pathOrUrl))
            _pendingUrl = WebHost.BuildUrl(_getConfig().Site, pathOrUrl);

        if (!Visible) Show();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Activate();
        BringToFront();

        _ = EnsureAndNavigateAsync(_pendingUrl);
    }

    public void NavigateTo(string pathOrUrl) => ShowAndNavigate(pathOrUrl);

    public void Reload()
    {
        if (_web is { IsDisposed: false, CoreWebView2: not null }) _web.CoreWebView2.Reload();
        else _ = EnsureAndNavigateAsync(_pendingUrl);
    }

    async Task EnsureAndNavigateAsync(string url)
    {
        if (IsDisposed) return;
        if (_web != null && !_web.IsDisposed && _webReady && _web.CoreWebView2 != null)
        {
            if (_splash.Failed || !string.Equals(_web.CoreWebView2.Source, url, StringComparison.OrdinalIgnoreCase))
                _web.CoreWebView2.Navigate(url);
            return;
        }
        if (_initializing) return;
        _initializing = true;
        try
        {
            _splash.ShowLoading("Loading…");
            var w = new WebView2 { Dock = DockStyle.Fill, DefaultBackgroundColor = OverlayTheme.BgWindow };
            _web = w;
            _hostPanel.Controls.Add(w);
            _splash.BringToFront();

            await WebHost.InitializeAsync(
                w,
                _getConfig,
                isOverlay: false,
                onTokenReceived: _onTokenReceived,
                onOpenMainPath: path => BeginInvoke(() => NavigateTo(path)));

            if (IsDisposed || _web != w) return;
            _webReady = true;
            WebHost.BindSplash(w.CoreWebView2, _splash);
            w.CoreWebView2.Navigate(_pendingUrl);
        }
        catch (Exception ex)
        {
            Log.Write($"MainForm WebView2 init failed: {ex.Message}");
            WebHost.ShowStartFailure(_splash, ex);
            DisposeWebView();
        }
        finally
        {
            _initializing = false;
        }
    }

    void DisposeWebView()
    {
        if (_web == null) return;
        try
        {
            if (_web.CoreWebView2 != null && !string.IsNullOrWhiteSpace(_web.CoreWebView2.Source))
                _pendingUrl = _web.CoreWebView2.Source;
            _hostPanel.Controls.Remove(_web);
            _web.Dispose();
            Log.Write("MainForm WebView2 disposed after idle in tray (low-RAM mode)");
        }
        catch { }
        _web = null;
        _webReady = false;
    }

    void OnClosing(object? sender, FormClosingEventArgs e)
    {
        SaveBounds();
        if (_allowClose || e.CloseReason != CloseReason.UserClosing) return;

        // Close-to-tray: hide + immediately suspend WebView2 (0% CPU) + schedule 10-min dispose
        e.Cancel = true;
        Hide();
        _ = WebHost.TrySuspendAsync(_web);
        _idleDisposeTimer.Stop();
        _idleDisposeTimer.Start();
    }

    public void ForceClose()
    {
        _allowClose = true;
        _idleDisposeTimer.Stop();
        _bannerTimer.Dispose();
        _tips.Dispose();
        SaveBounds();
        DisposeWebView();
        if (!IsDisposed) Close();
    }

    void ApplySavedBounds(WindowRect? r)
    {
        if (r == null || r.Width < 500 || r.Height < 400) return;
        var rect = new Rectangle(r.X, r.Y, r.Width, r.Height);
        // Only restore if intersecting an active monitor
        if (!Screen.AllScreens.Any(s => s.WorkingArea.IntersectsWith(rect))) return;
        StartPosition = FormStartPosition.Manual;
        Bounds = rect;
        if (r.Maximized) WindowState = FormWindowState.Maximized;
    }

    void SaveBounds()
    {
        try
        {
            var cfg = _getConfig();
            var b = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
            if (b.Width >= 500 && b.Height >= 400)
            {
                cfg.WindowBounds = new WindowRect
                {
                    X = b.X, Y = b.Y, Width = b.Width, Height = b.Height,
                    Maximized = WindowState == FormWindowState.Maximized,
                };
                cfg.Save();
            }
        }
        catch { }
    }
}

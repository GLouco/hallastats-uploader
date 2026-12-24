using Microsoft.Web.WebView2.WinForms;

namespace HallaStatsUploader;

/// <summary>
/// Main HallaStats Desktop window embedding https://hallastats.app via shared WebView2.
/// Close button hides to system tray + suspends WebView2 immediately (0% CPU) and disposes WebView2 after
/// 10 minutes hidden so in-game background RAM stays ~25-35 MB while replay auto-uploading stays live.
/// </summary>
sealed class MainForm : Form
{
    static readonly Color BgDark = Color.FromArgb(11, 18, 36);
    static readonly Color BarBg = Color.FromArgb(15, 24, 46);
    static readonly Color BarBorder = Color.FromArgb(36, 52, 84);
    static readonly Color TextMain = Color.FromArgb(236, 242, 255);
    static readonly Color TextMuted = Color.FromArgb(154, 172, 206);

    readonly Func<Config> _getConfig;
    readonly Action<string> _onTokenReceived;
    readonly Action _onOpenOverlay;
    readonly Action _onOpenCodex;
    readonly Action _onOpenSettings;
    readonly Action _onUploadExisting;
    readonly Action _onInstallUpdate;

    readonly Panel _bar;
    readonly Panel _statusDot;
    readonly Label _statusLabel;
    readonly Panel _banner;
    readonly Label _bannerTitle;
    readonly Label _bannerText;
    readonly System.Windows.Forms.Timer _bannerTimer;
    readonly Panel _update;
    readonly Label _updateTitle;
    readonly Label _updateText;
    readonly Button _btnInstall;
    readonly Button _btnLater;
    readonly Panel _strip;
    readonly Label _stripLabel;
    readonly Button _btnExisting;
    readonly ToolTip _stripTip = new();
    readonly Panel _hostPanel;
    readonly Label _loadingLabel;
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
        BackColor = BgDark;
        ForeColor = TextMain;
        Font = new Font("Segoe UI", 9.5f);
        MinimumSize = new Size(860, 560);
        Size = new Size(1280, 820);
        StartPosition = FormStartPosition.CenterScreen;
        try { using var s = typeof(MainForm).Assembly.GetManifestResourceStream("app.ico"); if (s != null) Icon = new Icon(s); } catch { }

        ApplySavedBounds(getConfig().WindowBounds);

        // Compact top status strip
        _bar = new Panel
        {
            Dock = DockStyle.Top,
            Height = 36,
            BackColor = BarBg,
            Padding = new Padding(12, 0, 10, 0),
        };
        _bar.Paint += (_, e) =>
        {
            using var pen = new Pen(BarBorder);
            e.Graphics.DrawLine(pen, 0, _bar.Height - 1, _bar.Width, _bar.Height - 1);
        };

        var leftFlow = new FlowLayoutPanel
        {
            Dock = DockStyle.Left,
            AutoSize = true,
            WrapContents = false,
            Padding = new Padding(0, 8, 0, 0),
            BackColor = Color.Transparent,
        };
        _statusDot = new Panel
        {
            Size = new Size(10, 10),
            Margin = new Padding(0, 5, 7, 0),
            BackColor = Color.FromArgb(34, 197, 94),
        };
        _statusDot.Paint += (_, e) =>
        {
            e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using var clear = new SolidBrush(BarBg);
            e.Graphics.FillRectangle(clear, _statusDot.ClientRectangle);
            using var b = new SolidBrush(_statusDot.BackColor);
            e.Graphics.FillEllipse(b, 0, 0, 9, 9);
        };
        _statusLabel = new Label
        {
            AutoSize = true,
            UseMnemonic = false,
            ForeColor = TextMuted,
            Text = "Watching for new replays",
            Margin = new Padding(0, 1, 0, 0),
        };
        leftFlow.Controls.Add(_statusDot);
        leftFlow.Controls.Add(_statusLabel);

        var rightFlow = new FlowLayoutPanel
        {
            Dock = DockStyle.Right,
            AutoSize = true,
            WrapContents = false,
            Padding = new Padding(0, 5, 0, 0),
            BackColor = Color.Transparent,
        };
        var btnOverlay = MakeBarButton("Tactical HUD", "Toggle Tactical HUD (Alt+T)");
        btnOverlay.Click += (_, _) => _onOpenOverlay();
        var btnCodex = MakeBarButton("Combos", "Toggle Combo Codex overlay (Alt+C)");
        btnCodex.Click += (_, _) => _onOpenCodex();
        var btnReload = MakeBarButton("↻", "Reload page");
        btnReload.Click += (_, _) => Reload();
        var btnSettings = MakeBarButton("Settings", "Uploader & hotkey settings");
        btnSettings.Click += (_, _) => _onOpenSettings();

        rightFlow.Controls.AddRange([btnOverlay, btnCodex, btnReload, btnSettings]);
        _bar.Controls.Add(rightFlow);
        _bar.Controls.Add(leftFlow);

        _hostPanel = new Panel { Dock = DockStyle.Fill, BackColor = BgDark };
        _loadingLabel = new Label
        {
            Text = "Loading HallaStats…",
            ForeColor = TextMuted,
            AutoSize = false,
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleCenter,
            Font = new Font("Segoe UI", 11f),
        };
        _hostPanel.Controls.Add(_loadingLabel);

        // Shown after Save / pairing: did the setup work?
        _banner = new Panel { Dock = DockStyle.Top, Height = 52, Visible = false };
        _bannerTitle = new Label { AutoSize = true, UseMnemonic = false, ForeColor = Color.White, Font = new Font("Segoe UI", 10f, FontStyle.Bold), Location = new Point(12, 6), BackColor = Color.Transparent };
        _bannerText = new Label { AutoSize = false, UseMnemonic = false, AutoEllipsis = true, ForeColor = Color.White, Location = new Point(12, 28), Height = 20, BackColor = Color.Transparent };
        var btnDismiss = MakeBarButton("Dismiss", "Hide this message");
        btnDismiss.Click += (_, _) => HideBanner();
        _banner.Controls.AddRange([btnDismiss, _bannerTitle, _bannerText]);
        _banner.Layout += (_, _) =>
        {
            btnDismiss.Location = new Point(_banner.Width - btnDismiss.Width - 12, (_banner.Height - btnDismiss.Height) / 2);
            _bannerText.Width = Math.Max(50, btnDismiss.Left - 24);
        };
        _bannerTimer = new System.Windows.Forms.Timer { Interval = 20_000 };
        _bannerTimer.Tick += (_, _) => HideBanner();

        // A newer version is out (Updater.cs). Stays until it is installed or put off.
        _update = new Panel { Dock = DockStyle.Top, Height = 52, Visible = false, BackColor = Color.FromArgb(29, 78, 216) };
        _updateTitle = new Label { AutoSize = true, UseMnemonic = false, ForeColor = Color.White, Font = new Font("Segoe UI", 10f, FontStyle.Bold), Location = new Point(12, 6), BackColor = Color.Transparent };
        _updateText = new Label { AutoSize = false, UseMnemonic = false, AutoEllipsis = true, ForeColor = Color.White, Location = new Point(12, 28), Height = 20, BackColor = Color.Transparent };
        _btnInstall = MakeBarButton("Install && Restart", "Download the new version, check it and restart");
        _btnInstall.Click += (_, _) => _onInstallUpdate();
        _btnLater = MakeBarButton("Later", "Hide this. The tray menu can still install it.");
        _btnLater.Click += (_, _) => _update.Visible = false;
        _update.Controls.AddRange([_btnInstall, _btnLater, _updateTitle, _updateText]);
        _update.Layout += (_, _) =>
        {
            _btnLater.Location = new Point(_update.Width - _btnLater.Width - 12, (_update.Height - _btnLater.Height) / 2);
            _btnInstall.Location = new Point(_btnLater.Left - _btnInstall.Width - 8, _btnLater.Top);
            _updateText.Width = Math.Max(50, _btnInstall.Left - 24);
        };

        // Always there: the watched folder, the last upload, and older-replay progress
        _strip = new Panel { Dock = DockStyle.Bottom, Height = 34, BackColor = BarBg };
        _strip.Paint += (_, e) =>
        {
            using var pen = new Pen(BarBorder);
            e.Graphics.DrawLine(pen, 0, 0, _strip.Width, 0);
        };
        _stripLabel = new Label { AutoSize = false, UseMnemonic = false, AutoEllipsis = true, ForeColor = TextMuted, Font = new Font("Segoe UI", 8.5f), Location = new Point(12, 9), Height = 18, BackColor = Color.Transparent };
        _btnExisting = MakeBarButton("Upload existing replays…", "Upload replays from before you set up the app");
        _btnExisting.Click += (_, _) => _onUploadExisting();
        _strip.Controls.AddRange([_btnExisting, _stripLabel]);
        _strip.Layout += (_, _) =>
        {
            _btnExisting.Location = new Point(_strip.Width - _btnExisting.Width - 10, (_strip.Height - _btnExisting.Height) / 2 + 1);
            _stripLabel.Width = Math.Max(50, _btnExisting.Left - 24);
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

    static Button MakeBarButton(string text, string tip)
    {
        var b = new Button
        {
            Text = text,
            AutoSize = true,
            Height = 25,
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(24, 38, 68),
            ForeColor = TextMain,
            Cursor = Cursors.Hand,
            Margin = new Padding(4, 0, 0, 0),
            Padding = new Padding(6, 0, 6, 0),
            Font = new Font("Segoe UI", 8.5f, FontStyle.Bold),
        };
        b.FlatAppearance.BorderColor = Color.FromArgb(52, 74, 114);
        b.FlatAppearance.BorderSize = 1;
        b.FlatAppearance.MouseOverBackColor = Color.FromArgb(35, 56, 98);
        var tt = new ToolTip();
        tt.SetToolTip(b, tip);
        return b;
    }

    public void UpdateStatus(Engine.Phase phase, string text, string? accountSummary)
    {
        if (IsDisposed) return;
        _statusDot.BackColor = phase switch
        {
            Engine.Phase.Uploading => Color.FromArgb(34, 211, 238),
            Engine.Phase.Paused => Color.FromArgb(148, 163, 184),
            Engine.Phase.Error or Engine.Phase.NeedsToken or Engine.Phase.NoFolder => Color.FromArgb(239, 68, 68),
            _ => Color.FromArgb(34, 197, 94),
        };
        _statusDot.Invalidate();
        _statusLabel.Text = string.IsNullOrWhiteSpace(accountSummary) ? text : $"{text}  ·  {accountSummary}";
    }

    /// <summary>The bottom strip: which folder is watched and what was uploaded last (or how far a bulk upload is).</summary>
    public void UpdateWatching(string folder, string? lastUpload, BackfillProgress? bulk)
    {
        if (IsDisposed) return;
        var running = bulk is { Running: true };
        _stripLabel.Text = running
            ? $"Uploading existing replays: {bulk!.Done:N0} of {bulk.Total:N0}  ·  {bulk.Uploaded:N0} uploaded, {bulk.Already:N0} already on HallaStats, {bulk.Skipped:N0} skipped"
            : $"{(Directory.Exists(folder) ? "Watching" : "Folder not found:")} {folder}  ·  {(lastUpload == null ? "No uploads from this PC yet" : $"Last upload: {lastUpload}")}";
        _stripTip.SetToolTip(_stripLabel, _stripLabel.Text);
        _btnExisting.Text = running ? "Stop" : "Upload existing replays…";
        _strip.PerformLayout();
    }

    /// <summary>Green when the setup works, red when it doesn't. A problem stays until dismissed or fixed.</summary>
    public void ShowBanner(bool ok, string title, string text)
    {
        if (IsDisposed) return;
        _banner.BackColor = ok ? Color.FromArgb(21, 128, 61) : Color.FromArgb(185, 28, 28);
        _bannerTitle.Text = title;
        _bannerText.Text = text;
        _stripTip.SetToolTip(_bannerText, text);
        _banner.Visible = true;
        _bannerTimer.Stop();
        if (ok) _bannerTimer.Start();
    }

    /// <summary>"Update available" with its button. While it installs the buttons are off; a problem turns the text into it.</summary>
    public void ShowUpdate(string version, string? problem = null, bool busy = false)
    {
        if (IsDisposed) return;
        _updateTitle.Text = busy ? $"Installing {version}…" : $"Update available ({version})";
        _updateText.Text = problem ?? (busy ? "Downloading and checking it. HallaStats Desktop restarts by itself." : "Takes a few seconds. Your token, settings and upload history stay.");
        _stripTip.SetToolTip(_updateText, _updateText.Text);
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
            if (!string.Equals(_web.CoreWebView2.Source, url, StringComparison.OrdinalIgnoreCase))
                _web.CoreWebView2.Navigate(url);
            return;
        }
        if (_initializing) return;
        _initializing = true;
        try
        {
            _loadingLabel.Visible = true;
            var w = new WebView2 { Dock = DockStyle.Fill, DefaultBackgroundColor = BgDark };
            _web = w;
            _hostPanel.Controls.Add(w);
            w.BringToFront();

            await WebHost.InitializeAsync(
                w,
                _getConfig,
                isOverlay: false,
                onTokenReceived: _onTokenReceived,
                onOpenMainPath: path => BeginInvoke(() => NavigateTo(path)));

            if (IsDisposed || _web != w) return;
            _webReady = true;
            _loadingLabel.Visible = false;
            w.CoreWebView2.Navigate(_pendingUrl);
        }
        catch (Exception ex)
        {
            Log.Write($"MainForm WebView2 init failed: {ex.Message}");
            _loadingLabel.Text = $"Could not start WebView2 runtime.\n{ex.Message}\n\nInstall Microsoft Edge WebView2 Runtime to view HallaStats inside the app.";
            _loadingLabel.Visible = true;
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
        _stripTip.Dispose();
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

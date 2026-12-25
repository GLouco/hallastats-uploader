using System.Runtime.InteropServices;
using HallaStatsUploader.Scout;
using Microsoft.Web.WebView2.WinForms;

namespace HallaStatsUploader;

/// <summary>
/// Frameless TopMost WS_EX_TOOLWINDOW overlay (~500x760) for Borderless Windowed Brawlhalla.
/// Shares the exact same CoreWebView2Environment as MainForm. Captures GetForegroundWindow() before showing
/// and calls SetForegroundWindow(prevHwnd) when dismissed via Esc or hotkey so gameplay regains focus cleanly.
/// </summary>
sealed class OverlayForm : Form
{
    const int WS_EX_TOOLWINDOW = 0x00000080;
    const int WM_NCLBUTTONDOWN = 0x00A1;
    const int HTCAPTION = 0x0002;

    readonly Func<Config> _getConfig;
    readonly Action<string> _onTokenReceived;
    readonly Action<string> _onPopOutToMain;
    readonly BufferedPanel _header = new() { Dock = DockStyle.Top, BackColor = OverlayTheme.BgHeader, Cursor = Cursors.SizeAll };
    readonly RoundedButton _popOut = new() { Text = "Full app" };
    readonly RoundedButton _close = new() { Text = "×", TextPx = 18f, IsQuiet = true, AccessibleName = "Hide" };
    readonly Panel _hostPanel = new() { Dock = DockStyle.Fill, BackColor = OverlayTheme.BgWindow };
    readonly SplashPanel _splash;
    readonly ToolTip _tips = new();
    readonly System.Windows.Forms.Timer _idleDisposeTimer;

    WebView2? _web;
    bool _webReady;
    bool _initializing;
    string _currentPath = "/queue?overlay=1";
    IntPtr _prevForeground = IntPtr.Zero;
    bool _allowClose;

    public OverlayForm(Func<Config> getConfig, Action<string> onTokenReceived, Action<string> onPopOutToMain)
    {
        _getConfig = getConfig;
        _onTokenReceived = onTokenReceived;
        _onPopOutToMain = onPopOutToMain;

        FormBorderStyle = FormBorderStyle.None;
        TopMost = true;
        ShowInTaskbar = false;
        KeyPreview = true;
        AutoScaleMode = AutoScaleMode.None;
        BackColor = OverlayTheme.BgWindow;
        ForeColor = OverlayTheme.TextPrimary;
        Size = new Size(S(500), S(760));
        Opacity = 0.97;

        _header.MouseDown += DragStart;
        _header.Paint += (_, e) =>
        {
            var g = e.Graphics;
            OverlayTheme.Prepare(g);
            var s = OverlayTheme.Scale(this);
            var brand = OverlayTheme.F(Face.DisplayBold, 17f, s);
            var page = SameBasePath(_currentPath, "/combos") ? "Combo codex" : SameBasePath(_currentPath, "/queue") ? "Live queue" : "";
            var x = 16f * s;
            OverlayTheme.Text(g, "HALLASTATS", brand, OverlayTheme.AccentCyan, new RectangleF(x, 0, 120f * s, _header.Height));
            x += OverlayTheme.Width(g, "HALLASTATS", brand) + 14f * s;
            var f = OverlayTheme.F(Face.Semi, OverlayTheme.SizeBody, s);
            if (page.Length > 0)
            {
                OverlayTheme.Text(g, page, f, OverlayTheme.TextPrimary, new RectangleF(x, 0, 160f * s, _header.Height));
                x += OverlayTheme.Width(g, page, f) + 16f * s;
            }
            OverlayTheme.DrawKeycapHint(g, "Esc", "hide", x, _header.Height / 2f, s);
            OverlayTheme.Line(g, 0, _header.Height - 1, _header.Width, _header.Height - 1);
        };
        _popOut.Click += (_, _) =>
        {
            var path = StripOverlayParam(_currentPath);
            HideAndRestoreFocus(restoreFocus: false);
            _onPopOutToMain(path);
        };
        _close.Click += (_, _) => HideAndRestoreFocus();
        _tips.SetToolTip(_popOut, "Open this page in the main window");
        _tips.SetToolTip(_close, "Hide (Esc)");
        _header.Controls.AddRange([_popOut, _close]);
        _header.Layout += (_, _) =>
        {
            _close.Size = new Size(S(30), S(28));
            _popOut.SizeToText(OverlayTheme.Scale(this), 28);
            _close.Location = new Point(_header.Width - _close.Width - S(8), (_header.Height - _close.Height) / 2);
            _popOut.Location = new Point(_close.Left - _popOut.Width - S(6), _close.Top);
        };
        _header.Height = S(44);

        _splash = new SplashPanel(() => _ = EnsureAndNavigateAsync(WebHost.BuildUrl(_getConfig().Site, _currentPath)));
        _splash.ShowLoading("Loading…");
        _hostPanel.Controls.Add(_splash);

        Controls.Add(_hostPanel);
        Controls.Add(_header);

        _idleDisposeTimer = new System.Windows.Forms.Timer { Interval = 10 * 60_000 };
        _idleDisposeTimer.Tick += (_, _) =>
        {
            _idleDisposeTimer.Stop();
            if (!Visible) DisposeWebView();
        };

        FormClosing += (_, e) =>
        {
            SaveBounds();
            if (_allowClose || e.CloseReason != CloseReason.UserClosing) return;
            e.Cancel = true;
            HideAndRestoreFocus();
        };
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

    int S(float logical) => (int)Math.Round(logical * OverlayTheme.Scale(this));

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        OverlayTheme.ApplyRoundedWindow(Handle);
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        _header.Height = S(44);
        _header.PerformLayout();
        Invalidate(true);
    }

    void DragStart(object? sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        ReleaseCapture();
        SendMessage(Handle, WM_NCLBUTTONDOWN, HTCAPTION, 0);
        SaveBounds();
    }

    /// <summary>Toggles the overlay for the requested path (e.g. /queue?overlay=1 or /combos?overlay=1).</summary>
    public void ToggleForPath(string overlayPath)
    {
        // If already visible on the same route, toggle off and return focus to game
        if (Visible && SameBasePath(_currentPath, overlayPath))
        {
            HideAndRestoreFocus();
            return;
        }

        if (!Visible)
        {
            var fg = GetForegroundWindow();
            if (fg != IntPtr.Zero && fg != Handle) _prevForeground = fg;
            PositionNearActiveScreen(_prevForeground);
        }

        _idleDisposeTimer.Stop();
        _currentPath = overlayPath;
        _header.Invalidate();
        if (!Visible) Show();
        TopMost = true;
        Activate();
        _ = EnsureAndNavigateAsync(WebHost.BuildUrl(_getConfig().Site, overlayPath));
    }

    public void HideAndRestoreFocus(bool restoreFocus = true)
    {
        if (!Visible) return;
        SaveBounds();
        Hide();
        _ = WebHost.TrySuspendAsync(_web);
        _idleDisposeTimer.Stop();
        _idleDisposeTimer.Start();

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
                isOverlay: true,
                onTokenReceived: _onTokenReceived,
                onOpenMainPath: path => BeginInvoke(() =>
                {
                    HideAndRestoreFocus(restoreFocus: false);
                    _onPopOutToMain(path);
                }),
                onCloseOverlay: () => BeginInvoke(() => HideAndRestoreFocus()));

            if (IsDisposed || _web != w) return;

            // Capture Escape even when keyboard focus is inside WebView2 DOM
            await w.CoreWebView2.AddScriptToExecuteOnDocumentCreatedAsync(
                "window.addEventListener('keydown',function(e){if(e.key==='Escape'&&!e.defaultPrevented&&window.chrome&&window.chrome.webview){window.chrome.webview.postMessage({type:'closeOverlay'});}},true);");
            w.KeyDown += (_, e) =>
            {
                if (e.KeyCode == Keys.Escape)
                {
                    e.Handled = true;
                    HideAndRestoreFocus();
                }
            };
            w.CoreWebView2.SourceChanged += (_, _) =>
            {
                try
                {
                    if (Uri.TryCreate(w.CoreWebView2.Source, UriKind.Absolute, out var u) && (u.Scheme == "http" || u.Scheme == "https"))
                    {
                        _currentPath = u.PathAndQuery;
                        _header.Invalidate();
                    }
                }
                catch { }
            };

            _webReady = true;
            WebHost.BindSplash(w.CoreWebView2, _splash);
            w.CoreWebView2.Navigate(url);
        }
        catch (Exception ex)
        {
            Log.Write($"OverlayForm WebView2 init failed: {ex.Message}");
            WebHost.ShowStartFailure(_splash, ex);
            DisposeWebView();
        }
        finally
        {
            _initializing = false;
        }
    }

    void PositionNearActiveScreen(IntPtr refHwnd)
    {
        var saved = _getConfig().OverlayBounds;
        if (saved != null && saved.Width >= 380 && saved.Height >= 450)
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
        var w = Math.Min(S(500), wa.Width - 32);
        var h = Math.Min(S(760), wa.Height - 48);
        Bounds = new Rectangle(wa.Right - w - 16, wa.Top + (wa.Height - h) / 2, w, h);
    }

    void SaveBounds()
    {
        try
        {
            var cfg = _getConfig();
            if (Width >= 380 && Height >= 450)
            {
                cfg.OverlayBounds = new WindowRect { X = Left, Y = Top, Width = Width, Height = Height };
                cfg.Save();
            }
        }
        catch { }
    }

    void DisposeWebView()
    {
        if (_web == null) return;
        try { _hostPanel.Controls.Remove(_web); _web.Dispose(); } catch { }
        _web = null;
        _webReady = false;
    }

    public void ForceClose()
    {
        _allowClose = true;
        _idleDisposeTimer.Stop();
        DisposeWebView();
        if (!IsDisposed) Close();
    }

    static bool SameBasePath(string a, string b)
    {
        var pa = a.Split('?')[0].TrimEnd('/');
        var pb = b.Split('?')[0].TrimEnd('/');
        return string.Equals(pa, pb, StringComparison.OrdinalIgnoreCase);
    }

    static string StripOverlayParam(string pathAndQuery)
    {
        var parts = pathAndQuery.Split('?', 2);
        if (parts.Length < 2) return pathAndQuery;
        var kept = parts[1].Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Where(p => !p.Equals("overlay=1", StringComparison.OrdinalIgnoreCase))
            .ToArray();
        return kept.Length > 0 ? $"{parts[0]}?{string.Join("&", kept)}" : parts[0];
    }

    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] static extern bool IsWindow(IntPtr hWnd);
    [DllImport("user32.dll")] static extern bool ReleaseCapture();
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr hWnd, int msg, int wParam, int lParam);
}

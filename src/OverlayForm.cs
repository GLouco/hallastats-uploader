using System.Runtime.InteropServices;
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

    static readonly Color BgDark = Color.FromArgb(8, 14, 28);
    static readonly Color HeaderBg = Color.FromArgb(13, 22, 44);
    static readonly Color BorderCol = Color.FromArgb(42, 72, 118);
    static readonly Color TextMain = Color.FromArgb(236, 242, 255);
    static readonly Color TextMuted = Color.FromArgb(150, 170, 206);

    readonly Func<Config> _getConfig;
    readonly Action<string> _onTokenReceived;
    readonly Action<string> _onPopOutToMain;
    readonly Panel _hostPanel;
    readonly Label _loading;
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
        BackColor = BgDark;
        ForeColor = TextMain;
        Font = new Font("Segoe UI", 9f);
        Size = new Size(500, 760);
        Opacity = 0.97;
        Padding = new Padding(1); // crisp 1px outer frame

        var header = new Panel
        {
            Dock = DockStyle.Top,
            Height = 30,
            BackColor = HeaderBg,
            Padding = new Padding(10, 0, 6, 0),
            Cursor = Cursors.SizeAll,
        };
        header.MouseDown += DragStart;

        var title = new Label
        {
            Text = "HallaStats Overlay · Esc to close",
            AutoSize = true,
            ForeColor = TextMuted,
            Font = new Font("Segoe UI", 8.5f, FontStyle.Bold),
            Location = new Point(10, 7),
            Cursor = Cursors.SizeAll,
        };
        title.MouseDown += DragStart;

        var actions = new FlowLayoutPanel
        {
            Dock = DockStyle.Right,
            AutoSize = true,
            WrapContents = false,
            Padding = new Padding(0, 3, 0, 0),
            BackColor = Color.Transparent,
        };
        var popOut = MakeHeaderBtn("↗", "Open in main window");
        popOut.Click += (_, _) =>
        {
            var path = StripOverlayParam(_currentPath);
            HideAndRestoreFocus(restoreFocus: false);
            _onPopOutToMain(path);
        };
        var closeBtn = MakeHeaderBtn("×", "Hide overlay (Esc)");
        closeBtn.Click += (_, _) => HideAndRestoreFocus();
        actions.Controls.Add(popOut);
        actions.Controls.Add(closeBtn);

        header.Controls.Add(actions);
        header.Controls.Add(title);

        _hostPanel = new Panel { Dock = DockStyle.Fill, BackColor = BgDark };
        _loading = new Label
        {
            Text = "Loading overlay…",
            ForeColor = TextMuted,
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleCenter,
        };
        _hostPanel.Controls.Add(_loading);

        Controls.Add(_hostPanel);
        Controls.Add(header);

        Paint += (_, e) =>
        {
            using var pen = new Pen(BorderCol, 1);
            e.Graphics.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
        };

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

    static Button MakeHeaderBtn(string text, string tip)
    {
        var b = new Button
        {
            Text = text,
            Size = new Size(24, 22),
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(24, 38, 68),
            ForeColor = TextMain,
            Cursor = Cursors.Hand,
            Margin = new Padding(4, 0, 0, 0),
            Font = new Font("Segoe UI", 9f, FontStyle.Bold),
            Padding = Padding.Empty,
        };
        b.FlatAppearance.BorderSize = 0;
        b.FlatAppearance.MouseOverBackColor = Color.FromArgb(40, 62, 108);
        new ToolTip().SetToolTip(b, tip);
        return b;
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
            if (!string.Equals(_web.CoreWebView2.Source, url, StringComparison.OrdinalIgnoreCase))
                _web.CoreWebView2.Navigate(url);
            return;
        }
        if (_initializing) return;
        _initializing = true;
        try
        {
            _loading.Visible = true;
            var w = new WebView2 { Dock = DockStyle.Fill, DefaultBackgroundColor = BgDark };
            _web = w;
            _hostPanel.Controls.Add(w);
            w.BringToFront();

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
                    if (Uri.TryCreate(w.CoreWebView2.Source, UriKind.Absolute, out var u))
                        _currentPath = u.PathAndQuery;
                }
                catch { }
            };

            _webReady = true;
            _loading.Visible = false;
            w.CoreWebView2.Navigate(url);
        }
        catch (Exception ex)
        {
            Log.Write($"OverlayForm WebView2 init failed: {ex.Message}");
            _loading.Text = $"WebView2 error: {ex.Message}";
            _loading.Visible = true;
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
        var w = Math.Min(500, wa.Width - 32);
        var h = Math.Min(760, wa.Height - 48);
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

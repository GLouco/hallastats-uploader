using HallaStatsUploader.Scout;

namespace HallaStatsUploader;

/// <summary>
/// Settings: upload token, replay folder, hotkeys, what shows in game, and how the app behaves. Two columns of grouped cards, or one where the
/// screen is narrow; it scrolls when the screen is too low. Works by keyboard: Tab, Space on switches, Enter saves, Esc cancels.
/// </summary>
sealed class SettingsForm : Form
{
    readonly Config _cfg;
    readonly Api _api;
    readonly TextField _token = new("hsu_…");
    readonly TextField _folder = new("Your BrawlhallaReplays folder");
    readonly HotkeyField _hudKey, _scoutKey, _codexKey;
    readonly ToggleRow _autoScout, _podiumOverlay, _recapToasts, _autoUpdate, _startMin;
    readonly NumberStepper _autoHideSec;
    readonly Label _result = MakeText("");
    readonly Label _folderState = MakeText("");
    readonly LinkLabel _getToken = new() { UseMnemonic = false, BackColor = Color.Transparent, LinkColor = OverlayTheme.AccentCyan, ActiveLinkColor = OverlayTheme.TextPrimary, LinkBehavior = LinkBehavior.HoverUnderline, TextAlign = ContentAlignment.MiddleLeft };
    readonly RoundedButton _show = new() { Text = "Show" };
    readonly RoundedButton _test = new() { Text = "Test connection" };
    readonly RoundedButton _browse = new() { Text = "Browse…" };
    readonly RoundedButton _detect = new() { Text = "Find automatically" };
    readonly RoundedButton _save = new() { Text = "Save", IsPrimary = true, TextPx = OverlayTheme.SizeBody };
    readonly RoundedButton _cancel = new() { Text = "Cancel", TextPx = OverlayTheme.SizeBody };
    readonly BufferedPanel _footer = new() { Dock = DockStyle.Bottom, BackColor = OverlayTheme.BgHeader };
    readonly DarkScrollPanel _scroll = new() { Dock = DockStyle.Fill };
    readonly Columns _body;

    public SettingsForm(Config cfg, Api api)
    {
        _cfg = cfg;
        _api = api;
        Text = "HallaStats Desktop Settings";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.None;
        BackColor = OverlayTheme.BgWindow;
        ForeColor = OverlayTheme.TextPrimary;
        try { using var s = typeof(SettingsForm).Assembly.GetManifestResourceStream("app.ico"); if (s != null) Icon = new Icon(s); } catch { }

        // ---- account ----
        _token.Box.UseSystemPasswordChar = true;
        _token.Box.Text = cfg.Token;
        _token.Box.AccessibleName = "Upload token";
        _show.Click += (_, _) =>
        {
            _token.Box.UseSystemPasswordChar = !_token.Box.UseSystemPasswordChar;
            _show.Text = _token.Box.UseSystemPasswordChar ? "Show" : "Hide";
        };
        _getToken.Text = $"Get your token at {new Uri(cfg.Site).Host}/uploader";
        _getToken.LinkClicked += (_, _) => WebHost.OpenExternal($"{_cfg.Site}/uploader");
        _test.Click += async (_, _) => await Test();
        var account = new Section("Upload token", (w, s) =>
        {
            int P(float v) => (int)Math.Round(v * s);
            _show.SizeToText(s, 34, 60);
            _show.Location = new Point(w - _show.Width, 0);
            _token.SetBounds(0, 0, _show.Left - P(8), P(34));
            _test.SizeToText(s, 30);
            _test.Location = new Point(w - _test.Width, P(44));
            _getToken.Font = OverlayTheme.F(Face.Text, OverlayTheme.SizeSmall, s);
            _getToken.SetBounds(-3, P(44), _test.Left - P(8), P(30));
            return P(74) + Fit(_result, w, P(82), s, 8);
        }, _token, _show, _getToken, _test, _result);

        // ---- replays ----
        _folder.Box.Text = cfg.ReplayFolder;
        _folder.Box.AccessibleName = "Replay folder";
        _folder.Box.TextChanged += (_, _) => ShowFolderState();
        _browse.Click += (_, _) =>
        {
            using var d = new FolderBrowserDialog { SelectedPath = _folder.Box.Text, Description = "Your Brawlhalla replay folder" };
            if (d.ShowDialog(this) == DialogResult.OK) _folder.Box.Text = d.SelectedPath;
        };
        _detect.Click += (_, _) =>
        {
            var found = Config.ReplayFolderCandidates().FirstOrDefault(Directory.Exists);
            if (found != null) _folder.Box.Text = found;
            else SetText(_folderState, "Couldn't find BrawlhallaReplays. Play one match first (the game makes the folder), or press Browse….", OverlayTheme.AccentRed);
        };
        var replays = new Section("Replay folder", (w, s) =>
        {
            int P(float v) => (int)Math.Round(v * s);
            _folder.SetBounds(0, 0, w, P(34));
            _browse.SizeToText(s, 30);
            _browse.Location = new Point(0, P(44));
            _detect.SizeToText(s, 30);
            _detect.Location = new Point(_browse.Right + P(8), P(44));
            return P(74) + Fit(_folderState, w, P(82), s, 8);
        }, _folder, _browse, _detect, _folderState);

        // ---- app ----
        _recapToasts = new ToggleRow("Match grade notifications", "When the analysis of your match is done", cfg.RecapNotifications);
        _autoUpdate = new ToggleRow("Check for updates", "Verified by SHA-256, asks before it installs", cfg.AutoUpdate);
        _startMin = new ToggleRow("Start in the system tray", "Opens no window when the app starts", cfg.StartMinimized);
        var app = new Section("App", Rows, _recapToasts, _autoUpdate, _startMin);

        // ---- hotkeys ----
        _hudKey = new HotkeyField("Tactical HUD hotkey", cfg.HudHotkey ?? "");
        _scoutKey = new HotkeyField("Scan game screen hotkey", cfg.ScoutHotkey ?? "");
        _codexKey = new HotkeyField("Combo codex hotkey", cfg.CodexHotkey ?? "");
        var hotkeys = new Section("Hotkeys", Rows,
            new RowText("Tactical HUD", "Opponent, last match and session", _hudKey),
            new RowText("Scan game screen", "Reads the names on it right now", _scoutKey),
            new RowText("Combo codex", "2v2 combos over the game", _codexKey))
        { Hint = "Click one, press the keys. Backspace: off" };

        // ---- in game ----
        _autoScout = new ToggleRow("Scout opponents automatically", "Reads their names on the loading screen", cfg.AutoScoutEnabled);
        _autoHideSec = new NumberStepper("Hide scout cards after, in seconds", 1, 30, cfg.ScoutAutoHideSeconds, "s");
        _podiumOverlay = new ToggleRow("Podium panels", "Your match and your opponent after the game", cfg.PodiumOverlayEnabled);
        var game = new Section("In game", Rows,
            _autoScout, new RowText("Hide scout cards after", "Counted from the start of the match", _autoHideSec), _podiumOverlay);

        var safe = new Section("EAC-safe", (w, s) => Fit((Label)_safeNote, w, 0, s, 0), _safeNote);
        SetText(_safeNote, "Only reads new replay files and takes ordinary Windows screenshots of the game. Never opens the game's process, reads its memory, injects anything or hooks DirectX.", OverlayTheme.TextMuted);

        _body = new Columns([account, replays, app], [hotkeys, game, safe]);
        _scroll.SetItems([_body]);

        // ---- footer ----
        _save.DialogResult = DialogResult.OK;
        _cancel.DialogResult = DialogResult.Cancel;
        AcceptButton = _save;
        CancelButton = _cancel;
        _save.Click += (_, _) =>
        {
            _cfg.Token = _token.Box.Text.Trim();
            _cfg.ReplayFolder = _folder.Box.Text.Trim();
            _cfg.HudHotkey = _hudKey.Value.Trim();
            _cfg.ScoutHotkey = _scoutKey.Value.Trim();
            _cfg.CodexHotkey = _codexKey.Value.Trim();
            _cfg.AutoScoutEnabled = _autoScout.Checked;
            _cfg.PodiumOverlayEnabled = _podiumOverlay.Checked;
            _cfg.ScoutAutoHideSeconds = _autoHideSec.Value;
            _cfg.RecapNotifications = _recapToasts.Checked;
            _cfg.Notifications = _recapToasts.Checked;
            _cfg.AutoUpdate = _autoUpdate.Checked;
            _cfg.StartMinimized = _startMin.Checked;
            CloseIfModeless();
        };
        _cancel.Click += (_, _) => CloseIfModeless();
        _footer.Paint += (_, e) => OverlayTheme.Line(e.Graphics, 0, 0, _footer.Width, 0);
        _footer.Layout += (_, _) =>
        {
            var s = OverlayTheme.Scale(this);
            _save.SizeToText(s, 34, 96);
            _cancel.SizeToText(s, 34, 96);
            _save.Location = new Point(_footer.Width - _save.Width - (int)(16 * s), (_footer.Height - _save.Height) / 2);
            _cancel.Location = new Point(_save.Left - _cancel.Width - (int)(8 * s), _save.Top);
        };
        _footer.Controls.AddRange([_save, _cancel]);

        Controls.Add(_scroll);
        Controls.Add(_footer);
        ShowFolderState();
        FitToScreen();
        RevealFocus(_body);
        ActiveControl = _save;
    }

    readonly Label _safeNote = MakeText("");

    /// <summary>The settings window has no owner loop, and a DialogResult alone only closes a modal one.</summary>
    void CloseIfModeless() { if (!Modal) Close(); }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        OverlayTheme.ApplyDarkTitleBar(Handle);
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        FitToScreen();
    }

    /// <summary>As large as the content, but never larger than the screen: what does not fit scrolls.</summary>
    void FitToScreen()
    {
        var s = OverlayTheme.Scale(this);
        var wa = (IsHandleCreated ? Screen.FromControl(this) : Screen.FromPoint(Cursor.Position)).WorkingArea;
        var pad = (int)(16 * s);
        _footer.Height = (int)(58 * s);
        _scroll.Padding = Padding.Empty;
        _body.Edge = pad;
        var frame = Size - ClientSize;
        var w = Math.Min((int)(912 * s), wa.Width - frame.Width - pad * 2);
        if (w < Columns.TwoColumnWidth * s) w = Math.Min((int)(480 * s), w);
        ClientSize = new Size(w, Height);
        _body.ReflowWidth(w);
        ClientSize = new Size(w, Math.Min(_body.Height + _footer.Height, wa.Height - frame.Height - pad * 2));
        _scroll.ReflowChildren();
    }

    void RevealFocus(Control parent)
    {
        foreach (Control c in parent.Controls)
        {
            if (c is not (Section or RowText or TextField)) c.GotFocus += (_, _) => _scroll.Reveal(c);
            RevealFocus(c);
        }
    }

    static Label MakeText(string text) => new() { Text = text, UseMnemonic = false, BackColor = Color.Transparent, ForeColor = OverlayTheme.TextMuted };

    void SetText(Label l, string text, Color color)
    {
        l.ForeColor = color;
        l.Text = text;
        _scroll.ReflowChildren();
    }

    /// <summary>Places a wrapping text and returns the height it adds, 0 when it is empty.</summary>
    static int Fit(Label l, int width, int y, float s, float gapBefore)
    {
        l.Visible = l.Text.Length > 0;
        if (l.Text.Length == 0) return 0;
        l.Font = OverlayTheme.F(Face.Text, OverlayTheme.SizeSmall, s);
        var h = (int)OverlayTheme.ParagraphHeight(OverlayTheme.MeasureGraphics, l.Text, l.Font, width) + 2;
        l.SetBounds(-3, y, width + 6, h); // a label keeps 3 px free on both sides
        return h + (int)(gapBefore * s);
    }

    /// <summary>Settings one below the other.</summary>
    static int Rows(int w, float s, IReadOnlyList<Control> rows)
    {
        var h = (int)Math.Round(44 * s);
        for (var i = 0; i < rows.Count; i++) rows[i].SetBounds(0, i * h - (int)(6 * s), w, h);
        return rows.Count * h - (int)(10 * s);
    }

    void ShowFolderState()
    {
        var ok = Directory.Exists(_folder.Box.Text.Trim());
        SetText(_folderState, ok
            ? "Folder found."
            : "Folder not found. Brawlhalla saves replays to %USERPROFILE%\\BrawlhallaReplays: press Find automatically or Browse….",
            ok ? OverlayTheme.AccentGreen : OverlayTheme.AccentRed);
    }

    async Task Test()
    {
        _test.Enabled = false;
        SetText(_result, "Checking…", OverlayTheme.TextMuted);
        var old = _cfg.Token;
        _cfg.Token = _token.Box.Text.Trim();
        try
        {
            var me = await _api.Me();
            var who = me.Profile?.Name ?? me.User?.DisplayName ?? "your account";
            if (IsDisposed) return;
            var folder = _folder.Box.Text.Trim();
            var connected = $"Connected as {who}{(me.Profile?.Rating is int r ? $" ({r:N0} Elo)" : "")}.";
            if (!Directory.Exists(folder)) SetText(_result, $"{connected} But the replay folder below was not found.", OverlayTheme.AccentRed);
            // the test alone changes nothing: say what is left to do
            else SetText(_result, _cfg.Token == old && folder == _cfg.ReplayFolder ? $"{connected} Folder found." : $"{connected} Folder found. Press Save to start uploading.", OverlayTheme.AccentGreen);
        }
        catch (Exception e)
        {
            if (!IsDisposed) SetText(_result, e.Message, OverlayTheme.AccentRed);
        }
        finally
        {
            _cfg.Token = old;
            if (!IsDisposed) _test.Enabled = true;
        }
    }

    // ---- layout ----
    /// <summary>A card with a title. Its content is laid out inside the padding.</summary>
    sealed class Section : BufferedPanel
    {
        readonly string _title;
        readonly Func<int, float, int> _layout;
        readonly BufferedPanel _content = new TransparentPanel();
        public string? Hint;

        public Section(string title, Func<int, float, int> layout, params Control[] children)
        {
            (_title, _layout) = (title, layout);
            BackColor = OverlayTheme.BgWindow;
            AccessibleRole = AccessibleRole.Grouping;
            AccessibleName = title;
            _content.Controls.AddRange(children);
            Controls.Add(_content);
        }

        public Section(string title, Func<int, float, IReadOnlyList<Control>, int> layout, params Control[] children)
            : this(title, (w, s) => layout(w, s, children), children) { }

        public int Reflow(int width, float s)
        {
            int P(float v) => (int)Math.Round(v * s);
            var w = width - P(32);
            var h = _layout(w, s);
            _content.SetBounds(P(16), P(42), w + P(8), h + P(4));
            return P(42) + h + P(16);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            OverlayTheme.Prepare(g);
            var s = OverlayTheme.Scale(this);
            OverlayTheme.DrawCard(g, new RectangleF(0, 0, Width, Height), s);
            OverlayTheme.Text(g, _title, OverlayTheme.F(Face.Semi, 15f, s), OverlayTheme.TextPrimary, new RectangleF(16f * s, 11f * s, Width - 32f * s, 22f * s));
            if (Hint != null) OverlayTheme.Text(g, Hint, OverlayTheme.F(Face.Text, OverlayTheme.SizeSmall, s), OverlayTheme.TextDim, new RectangleF(16f * s, 12f * s, Width - 32f * s, 22f * s), StringAlignment.Far);
        }
    }

    sealed class TransparentPanel : BufferedPanel
    {
        public TransparentPanel()
        {
            SetStyle(ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
        }
    }

    /// <summary>Title and explanation on the left, the input on the right.</summary>
    sealed class RowText : BufferedPanel
    {
        readonly string _title, _detail;
        readonly Control _input;

        public RowText(string title, string detail, Control input)
        {
            (_title, _detail, _input) = (title, detail, input);
            SetStyle(ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            Controls.Add(input);
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            var s = OverlayTheme.Scale(this);
            var (w, h) = ((int)((_input is NumberStepper ? 116 : 150) * s), (int)(32 * s));
            _input.SetBounds(Width - w, (Height - h) / 2, w, h);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            OverlayTheme.Prepare(e.Graphics);
            OverlayTheme.RowText(e.Graphics, _title, _detail, _input.Left - 12f * OverlayTheme.Scale(this), Height, OverlayTheme.Scale(this));
        }
    }

    /// <summary>Two columns of sections, or one when there is no room for two.</summary>
    sealed class Columns : BufferedPanel, IReflow
    {
        public const float TwoColumnWidth = 780;
        readonly Section[] _left, _right;
        public int Edge;

        public Columns(Section[] left, Section[] right)
        {
            (_left, _right) = (left, right);
            BackColor = OverlayTheme.BgWindow;
            Controls.AddRange([.. left, .. right]);
        }

        public void ReflowWidth(int newWidth)
        {
            var s = OverlayTheme.Scale(this);
            var gap = (int)(12 * s);
            var two = newWidth >= TwoColumnWidth * s;
            var inner = newWidth - Edge * 2;
            var w = two ? (inner - gap) / 2 : inner;
            int Stack(Section[] list, int x, int y)
            {
                foreach (var c in list)
                {
                    c.SetBounds(x, y, w, c.Reflow(w, s));
                    y += c.Height + gap;
                }
                return y;
            }
            var left = Stack(_left, Edge, Edge);
            var right = Stack(_right, two ? Edge + w + gap : Edge, two ? Edge : left);
            Size = new Size(newWidth, Math.Max(left, right) - gap + Edge);
            if (!two) return;
            // both columns end on the same line
            var last = left < right ? _left[^1] : _right[^1];
            last.Height += Math.Abs(left - right);
        }
    }
}

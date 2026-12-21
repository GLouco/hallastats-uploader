namespace HallaStatsUploader;

/// <summary>Settings: upload token, replay folder, global HUD/Scout/Codex hotkeys, auto-scout, toasts, auto-update.</summary>
sealed class SettingsForm : Form
{
    readonly Config _cfg;
    readonly Api _api;
    readonly TextBox _token = new() { UseSystemPasswordChar = true, Width = 360, PlaceholderText = "hsu_…" };
    readonly TextBox _folder = new() { Width = 300 };
    readonly TextBox _hudKey;
    readonly TextBox _scoutKey;
    readonly TextBox _codexKey;
    readonly CheckBox _autoScout;
    readonly CheckBox _podiumOverlay;
    readonly NumericUpDown _autoHideSec;
    readonly CheckBox _recapToasts;
    readonly CheckBox _autoUpdate;
    readonly CheckBox _startMin;
    readonly Label _result = new() { AutoSize = true, MaximumSize = new Size(460, 0), ForeColor = SystemColors.GrayText };
    readonly Label _folderState = new() { AutoSize = true, MaximumSize = new Size(460, 0) };

    public SettingsForm(Config cfg, Api api)
    {
        _cfg = cfg;
        _api = api;
        Text = "HallaStats Desktop · Settings";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(14);
        Font = new Font("Segoe UI", 9.5f);
        try { using var s = typeof(SettingsForm).Assembly.GetManifestResourceStream("app.ico"); if (s != null) Icon = new Icon(s); } catch { }

        _token.Text = cfg.Token;
        _folder.Text = cfg.ReplayFolder;

        var show = new CheckBox { Text = "Show", AutoSize = true };
        show.CheckedChanged += (_, _) => _token.UseSystemPasswordChar = !show.Checked;
        var browse = new Button { Text = "Browse…", AutoSize = true };
        browse.Click += (_, _) =>
        {
            using var d = new FolderBrowserDialog { SelectedPath = _folder.Text, Description = "Your Brawlhalla replay folder" };
            if (d.ShowDialog(this) == DialogResult.OK) _folder.Text = d.SelectedPath;
        };
        var getToken = new LinkLabel { Text = $"Get your token: {cfg.Site}/uploader (or sign in inside HallaStats Desktop)", AutoSize = true };
        getToken.LinkClicked += (_, _) => WebHost.OpenExternal($"{_cfg.Site}/uploader");

        var detect = new Button { Text = "Find automatically", AutoSize = true };
        detect.Click += (_, _) =>
        {
            var found = Config.ReplayFolderCandidates().FirstOrDefault(Directory.Exists);
            if (found != null) _folder.Text = found;
            else _folderState.Text = "Couldn't find BrawlhallaReplays. Play one match first (the game makes the folder), or press Browse….";
        };
        _folder.TextChanged += (_, _) => ShowFolderState();

        _hudKey = MakeHotkeyBox(cfg.HudHotkey);
        _scoutKey = MakeHotkeyBox(cfg.ScoutHotkey);
        _codexKey = MakeHotkeyBox(cfg.CodexHotkey);
        var clearHud = new Button { Text = "Clear", AutoSize = true };
        clearHud.Click += (_, _) => _hudKey.Text = "";
        var clearScout = new Button { Text = "Clear", AutoSize = true };
        clearScout.Click += (_, _) => _scoutKey.Text = "";
        var clearCodex = new Button { Text = "Clear", AutoSize = true };
        clearCodex.Click += (_, _) => _codexKey.Text = "";

        _autoScout = new CheckBox { Text = "Auto-scout Brawlhalla loading screens (EAC-safe local OCR)", AutoSize = true, Checked = cfg.AutoScoutEnabled, Margin = new Padding(3, 8, 3, 2) };
        _podiumOverlay = new CheckBox { Text = "Post-match podium side-panels (live match breakdown & opponent recap)", AutoSize = true, Checked = cfg.PodiumOverlayEnabled, Margin = new Padding(3, 2, 3, 2) };
        _autoHideSec = new NumericUpDown { Minimum = 1, Maximum = 30, Value = Math.Clamp(cfg.ScoutAutoHideSeconds, 1, 30), Width = 62 };
        _recapToasts = new CheckBox { Text = "Post-match grade recap notifications", AutoSize = true, Checked = cfg.RecapNotifications, Margin = new Padding(3, 4, 3, 2) };
        _autoUpdate = new CheckBox { Text = "Check for updates automatically (SHA-256 verified)", AutoSize = true, Checked = cfg.AutoUpdate, Margin = new Padding(3, 2, 3, 2) };
        _startMin = new CheckBox { Text = "Start minimized in system tray (zero boot WebView2 overhead)", AutoSize = true, Checked = cfg.StartMinimized, Margin = new Padding(3, 2, 3, 4) };

        var test = new Button { Text = "Test connection", AutoSize = true };
        test.Click += async (_, _) => await Test(test);
        var save = new Button { Text = "Save", AutoSize = true, DialogResult = DialogResult.OK };
        var cancel = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
        AcceptButton = save;
        CancelButton = cancel;
        save.Click += (_, _) =>
        {
            _cfg.Token = _token.Text.Trim();
            _cfg.ReplayFolder = _folder.Text.Trim();
            _cfg.HudHotkey = _hudKey.Text.Trim();
            _cfg.ScoutHotkey = _scoutKey.Text.Trim();
            _cfg.CodexHotkey = _codexKey.Text.Trim();
            _cfg.AutoScoutEnabled = _autoScout.Checked;
            _cfg.PodiumOverlayEnabled = _podiumOverlay.Checked;
            _cfg.ScoutAutoHideSeconds = (int)_autoHideSec.Value;
            _cfg.RecapNotifications = _recapToasts.Checked;
            _cfg.Notifications = _recapToasts.Checked;
            _cfg.AutoUpdate = _autoUpdate.Checked;
            _cfg.StartMinimized = _startMin.Checked;
        };

        var grid = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Location = new Point(Padding.Left, Padding.Top) };
        grid.Controls.Add(new Label { Text = "Upload token", AutoSize = true, Font = new Font(Font, FontStyle.Bold) });
        grid.Controls.Add(Row(_token, show));
        grid.Controls.Add(getToken);

        grid.Controls.Add(new Label { Text = "Replay folder", AutoSize = true, Font = new Font(Font, FontStyle.Bold), Margin = new Padding(3, 12, 3, 3) });
        grid.Controls.Add(Row(_folder, browse, detect));
        grid.Controls.Add(_folderState);

        grid.Controls.Add(new Label { Text = "Tactical HUD & overlay hotkeys (click box & press combo)", AutoSize = true, Font = new Font(Font, FontStyle.Bold), Margin = new Padding(3, 12, 3, 3) });
        grid.Controls.Add(Row(new Label { Text = "Tactical HUD:", AutoSize = true, Padding = new Padding(0, 5, 4, 0) }, _hudKey, clearHud,
            new Label { Text = "Scout Screen:", AutoSize = true, Padding = new Padding(10, 5, 4, 0) }, _scoutKey, clearScout));
        grid.Controls.Add(Row(new Label { Text = "Combo Codex:", AutoSize = true, Padding = new Padding(0, 5, 4, 0) }, _codexKey, clearCodex));

        grid.Controls.Add(_autoScout);
        grid.Controls.Add(_podiumOverlay);
        grid.Controls.Add(Row(new Label { Text = "Auto-hide passive scout cards after match starts (seconds):", AutoSize = true, Padding = new Padding(18, 4, 6, 0) }, _autoHideSec));
        grid.Controls.Add(_recapToasts);
        grid.Controls.Add(_autoUpdate);
        grid.Controls.Add(_startMin);

        grid.Controls.Add(new Label
        {
            Text = "100% EAC-safe: only reads new .replay files in your replay folder and uses standard Windows screen capture + Windows.Media.Ocr. Never calls OpenProcess, injects DLLs, hooks DirectX, or reads Brawlhalla memory.",
            AutoSize = true, MaximumSize = new Size(500, 0), ForeColor = SystemColors.GrayText, Margin = new Padding(3, 8, 3, 3),
        });
        grid.Controls.Add(Row(test, _result));
        grid.Controls.Add(Row(save, cancel));
        Controls.Add(grid);
        ShowFolderState();
    }

    static TextBox MakeHotkeyBox(string initial)
    {
        var tb = new TextBox { Width = 96, ReadOnly = true, Text = initial ?? "", PlaceholderText = "Disabled", BackColor = SystemColors.Window };
        tb.KeyDown += (_, e) =>
        {
            e.SuppressKeyPress = true;
            e.Handled = true;
            if (e.KeyCode is Keys.Back or Keys.Delete) { tb.Text = ""; return; }
            var formatted = HotkeyManager.FormatKeys(e.KeyData);
            if (!string.IsNullOrEmpty(formatted)) tb.Text = formatted;
        };
        return tb;
    }

    void ShowFolderState()
    {
        var ok = Directory.Exists(_folder.Text.Trim());
        _folderState.ForeColor = ok ? Color.SeaGreen : Color.Firebrick;
        _folderState.Text = ok
            ? "Folder found."
            : "Folder not found. Brawlhalla saves replays to %USERPROFILE%\\BrawlhallaReplays: press Find automatically or Browse….";
    }

    static FlowLayoutPanel Row(params Control[] cs)
    {
        var p = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 4, 0, 0) };
        p.Controls.AddRange(cs);
        return p;
    }

    async Task Test(Button b)
    {
        b.Enabled = false;
        _result.Text = "Checking…";
        var old = (_cfg.Token, _cfg.ReplayFolder);
        _cfg.Token = _token.Text.Trim();
        try
        {
            var me = await _api.Me();
            var who = me.Profile?.Name ?? me.User?.DisplayName ?? "your account";
            _result.ForeColor = Color.SeaGreen;
            _result.Text = $"Connected as {who}{(me.Profile?.Rating is int r ? $" ({r:N0} Elo)" : "")}. {(Directory.Exists(_folder.Text) ? "Folder found." : "Folder NOT found.")}";
        }
        catch (Exception e)
        {
            _result.ForeColor = Color.Firebrick;
            _result.Text = e.Message;
        }
        finally
        {
            _cfg.Token = old.Token;
            b.Enabled = true;
        }
    }
}

namespace HallaStatsUploader;

/// <summary>Settings: upload token (from the site's /account page), replay folder, connection test.</summary>
sealed class SettingsForm : Form
{
    readonly Config _cfg;
    readonly Api _api;
    readonly TextBox _token = new() { UseSystemPasswordChar = true, Width = 360, PlaceholderText = "hsu_…" };
    readonly TextBox _folder = new() { Width = 300 };
    readonly Label _result = new() { AutoSize = true, MaximumSize = new Size(440, 0), ForeColor = SystemColors.GrayText };
    readonly Label _folderState = new() { AutoSize = true, MaximumSize = new Size(440, 0) };

    public SettingsForm(Config cfg, Api api)
    {
        _cfg = cfg;
        _api = api;
        Text = "HallaStats Replay Uploader · Settings";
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
        var getToken = new LinkLabel { Text = $"Get your token: {cfg.Site}/uploader (sign in with Discord)", AutoSize = true };
        getToken.LinkClicked += (_, _) => { try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo($"{_cfg.Site}/uploader") { UseShellExecute = true }); } catch { } };
        var detect = new Button { Text = "Find automatically", AutoSize = true };
        detect.Click += (_, _) =>
        {
            var found = Config.ReplayFolderCandidates().FirstOrDefault(Directory.Exists);
            if (found != null) _folder.Text = found;
            else _folderState.Text = "Couldn't find BrawlhallaReplays. Play one match first (the game makes the folder), or press Browse….";
        };
        _folder.TextChanged += (_, _) => ShowFolderState();
        var test = new Button { Text = "Test connection", AutoSize = true };
        test.Click += async (_, _) => await Test(test);
        var save = new Button { Text = "Save", AutoSize = true, DialogResult = DialogResult.OK };
        var cancel = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
        AcceptButton = save;
        CancelButton = cancel;
        save.Click += (_, _) => { _cfg.Token = _token.Text.Trim(); _cfg.ReplayFolder = _folder.Text.Trim(); };

        // No Dock.Fill here: an auto-sizing form with a fill-docked auto-sizing child loops in layout and freezes the UI.
        var grid = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Location = new Point(Padding.Left, Padding.Top) };
        grid.Controls.Add(new Label { Text = "Upload token", AutoSize = true, Font = new Font(Font, FontStyle.Bold) });
        grid.Controls.Add(Row(_token, show));
        grid.Controls.Add(getToken);
        grid.Controls.Add(new Label { Text = "Replay folder", AutoSize = true, Font = new Font(Font, FontStyle.Bold), Margin = new Padding(3, 12, 3, 3) });
        grid.Controls.Add(Row(_folder, browse, detect));
        grid.Controls.Add(_folderState);
        grid.Controls.Add(new Label
        {
            Text = "Only new .replay files in this folder are read and uploaded. The app never opens, scans or touches the game itself.",
            AutoSize = true, MaximumSize = new Size(440, 0), ForeColor = SystemColors.GrayText, Margin = new Padding(3, 8, 3, 3),
        });
        grid.Controls.Add(new Label
        {
            Text = "Runs quietly in your tray and starts with Windows (right-click tray icon to change).",
            AutoSize = true, MaximumSize = new Size(440, 0), ForeColor = SystemColors.GrayText, Margin = new Padding(3, 4, 3, 3),
        });
        grid.Controls.Add(Row(test, _result));
        grid.Controls.Add(Row(save, cancel));
        Controls.Add(grid);
        ShowFolderState();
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

using System.Diagnostics;
using Microsoft.Win32;

namespace HallaStatsUploader;

/// <summary>The system-tray icon and its right-click menu.</summary>
sealed class TrayApp : ApplicationContext
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string RunName = "HallaStatsUploader";

    readonly Config _cfg = Config.Load();
    readonly Engine _engine;
    readonly NotifyIcon _icon;
    readonly ToolStripMenuItem _status = new("Starting…") { Enabled = false };
    readonly ToolStripMenuItem _account = new("Not connected yet") { Enabled = false };
    readonly ToolStripMenuItem _pause = new("Pause uploads") { CheckOnClick = true };
    readonly ToolStripMenuItem _startup = new("Start with Windows") { CheckOnClick = true };
    readonly ToolStripMenuItem _notify = new("Upload notifications") { CheckOnClick = true };
    readonly System.Windows.Forms.Timer _meTimer = new() { Interval = 5 * 60_000 };
    // Hidden control owned by the UI thread: background events reach the UI through its BeginInvoke. (A hand-made
    // WindowsFormsSynchronizationContext created before Application.Run froze the settings window.)
    readonly Control _invoker = new();
    MeResult? _me;

    public TrayApp(bool minimized)
    {
        _invoker.CreateControl();
        _ = _invoker.Handle;
        _engine = new Engine(() => _cfg, State.Load());
        _pause.Checked = _cfg.Paused;
        _startup.Checked = IsStartup();
        _notify.Checked = _cfg.Notifications;

        var menu = new ContextMenuStrip();
        menu.Items.Add(_status);
        menu.Items.Add(_account);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Upload latest replay", null, (_, _) => UploadLatest());
        menu.Items.Add("Scan folder now", null, (_, _) => Scan(false));
        menu.Items.Add("Backfill older replays…", null, (_, _) => Backfill());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Open HallaStats", null, (_, _) => Open(_me?.Profile?.Url ?? _cfg.Site));
        menu.Items.Add("Open replay folder", null, (_, _) => Open(_cfg.ReplayFolder));
        menu.Items.Add("Settings…", null, (_, _) => ShowSettings());
        menu.Items.Add($"Source code on GitHub (v{Api.Version})", null, (_, _) => Open("https://github.com/GLouco/hallastats-uploader"));
        menu.Items.Add(_pause);
        menu.Items.Add(_startup);
        menu.Items.Add(_notify);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Quit", null, (_, _) => Quit());
        menu.Opening += (_, _) => UpdateMenu();

        _pause.CheckedChanged += (_, _) => { _cfg.Paused = _pause.Checked; _cfg.Save(); _engine.Refresh(); UpdateMenu(); };
        _startup.CheckedChanged += (_, _) => SetStartup(_startup.Checked);
        _notify.CheckedChanged += (_, _) => { _cfg.Notifications = _notify.Checked; _cfg.Save(); };

        _icon = new NotifyIcon { Icon = LoadIcon(), Text = "HallaStats Replay Uploader", ContextMenuStrip = menu, Visible = true };
        _icon.DoubleClick += (_, _) => ShowSettings();

        _engine.Changed += () => OnUi(UpdateMenu);
        _engine.Uploaded += (name, link) => OnUi(() =>
        {
            if (_cfg.Notifications) _icon.ShowBalloonTip(4000, "Match uploaded to HallaStats", $"{name}\nIt's queued for analysis.", ToolTipIcon.Info);
            _ = RefreshMe();
        });
        _engine.Start();

        _meTimer.Tick += (_, _) => _ = RefreshMe();
        _meTimer.Start();
        _ = RefreshMe();

        if (string.IsNullOrWhiteSpace(_cfg.Token) && !minimized) OnUi(ShowSettings);
    }

    void OnUi(Action a)
    {
        try { if (!_invoker.IsDisposed) _invoker.BeginInvoke(a); } catch (InvalidOperationException) { }
    }

    static Icon LoadIcon()
    {
        using var s = typeof(TrayApp).Assembly.GetManifestResourceStream("app.ico");
        return s != null ? new Icon(s, SystemInformation.SmallIconSize) : SystemIcons.Application;
    }

    async Task RefreshMe()
    {
        if (string.IsNullOrWhiteSpace(_cfg.Token)) return;
        try { _me = await _engine.Api.Me(); }
        catch (Exception e) { Log.Write($"/me failed: {e.Message}"); }
        UpdateMenu();
    }

    void UpdateMenu()
    {
        var label = _engine.Status switch
        {
            Engine.Phase.Uploading => "● Uploading",
            Engine.Phase.Paused => "❚❚ Paused",
            Engine.Phase.NeedsToken => "○ Not connected",
            Engine.Phase.NoFolder => "○ Replay folder missing",
            Engine.Phase.Error => "▲ Problem",
            _ => _me != null ? "● Connected · idle" : "● Idle",
        };
        _status.Text = $"{label}: {_engine.StatusText}";
        if (_me != null)
        {
            var who = _me.Profile?.Name ?? _me.User?.DisplayName ?? "Connected";
            var elo = _me.Profile?.Rating is int r ? $" · {r:N0} Elo" : "";
            var s = _me.Session;
            var sess = s == null ? "" : s.Active
                ? $" · session {s.Wins}W-{s.Losses}L{(s.Delta is int d ? $" ({(d >= 0 ? "+" : "")}{d})" : "")}"
                : "";
            _account.Text = $"{who}{elo}{sess} · {_me.Uploaded:N0} auto-uploaded";
        }
        else _account.Text = string.IsNullOrWhiteSpace(_cfg.Token) ? "Paste your token in Settings" : $"{_engine.State.UploadedCount:N0} uploaded from this PC";
        var tip = $"HallaStats Replay Uploader · {_engine.StatusText}";
        _icon.Text = tip.Length > 63 ? tip[..63] : tip;
    }

    void UploadLatest()
    {
        var name = _engine.QueueLatest();
        _engine.Refresh();
        _icon.ShowBalloonTip(2500, "HallaStats Replay Uploader", name == null ? "No replays in the folder." : $"Uploading {name}…", ToolTipIcon.None);
    }

    void Scan(bool backfill)
    {
        var n = _engine.ScanFolder(backfill);
        _engine.Refresh();
        _icon.ShowBalloonTip(2500, "HallaStats Replay Uploader", n == 0 ? "No new replays found." : $"{n} replays queued.", ToolTipIcon.None);
    }

    void Backfill()
    {
        var count = Directory.Exists(_cfg.ReplayFolder) ? Directory.EnumerateFiles(_cfg.ReplayFolder, "*.replay").Count() : 0;
        var ok = MessageBox.Show($"Upload all {count:N0} replays in your folder, including ones from before you set this up?\n\nDuplicates are skipped automatically. Only replays from the current game patch get the full analysis.",
            "Backfill older replays", MessageBoxButtons.OKCancel, MessageBoxIcon.Question);
        if (ok == DialogResult.OK) Scan(true);
    }

    SettingsForm? _settings;
    void ShowSettings()
    {
        if (_settings is { IsDisposed: false }) { _settings.Activate(); return; }
        _settings = new SettingsForm(_cfg, _engine.Api);
        _settings.FormClosed += (_, _) =>
        {
            if (_settings.DialogResult == DialogResult.OK)
            {
                _cfg.Save();
                _engine.Rewatch();
                _engine.Refresh();
                _ = RefreshMe();
            }
        };
        _settings.Show();
        _settings.Activate();
    }

    static bool IsStartup()
    {
        using var k = Registry.CurrentUser.OpenSubKey(RunKey);
        return k?.GetValue(RunName) is string;
    }

    void SetStartup(bool on)
    {
        try
        {
            using var k = Registry.CurrentUser.CreateSubKey(RunKey);
            if (on) k.SetValue(RunName, $"\"{Environment.ProcessPath}\" --minimized");
            else k.DeleteValue(RunName, throwOnMissingValue: false);
            _cfg.StartWithWindows = on;
            _cfg.Save();
        }
        catch (Exception e) { MessageBox.Show($"Couldn't change the startup setting: {e.Message}", "HallaStats Replay Uploader"); }
    }

    static void Open(string target)
    {
        try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); } catch { }
    }

    void Quit()
    {
        _icon.Visible = false;
        _engine.Dispose();
        _invoker.Dispose();
        ExitThread();
    }
}

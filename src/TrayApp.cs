using System.Diagnostics;
using HallaStatsUploader.Scout;

namespace HallaStatsUploader;

/// <summary>
/// System-tray host for HallaStats Desktop: owns the silent replay Engine, EAC-safe ScoutController,
/// passive click-through ScoutCardForm, native Alt+T TacticalHudForm, lazy WebView2 MainForm & Combo Codex OverlayForm,
/// global HotkeyManager, post-match RecapWatcher, native ToastNotifier, dynamic TrayBadge, and SHA-256 Updater.
/// </summary>
sealed class TrayApp : ApplicationContext
{
    readonly Config _cfg = Config.Load();
    readonly Engine _engine;
    readonly TrayBadge _badge = new();
    readonly HotkeyManager _hotkeys = new();
    readonly RecapWatcher _recaps;
    readonly ToastNotifier _toasts;
    readonly Updater _updater;
    readonly ScoutController _scout;
    readonly NotifyIcon _icon;

    readonly ToolStripMenuItem _status = new("Starting…") { Enabled = false };
    readonly ToolStripMenuItem _account = new("Not connected yet") { Enabled = false };
    readonly ToolStripMenuItem _openMainItem;
    readonly ToolStripMenuItem _hudItem;
    readonly ToolStripMenuItem _scoutItem;
    readonly ToolStripMenuItem _codexItem;
    readonly ToolStripMenuItem _autoScout = new("Auto-scout loading screens") { CheckOnClick = true };
    readonly ToolStripMenuItem _podiumToggle = new("Post-match podium panels") { CheckOnClick = true };
    readonly ToolStripMenuItem _pause = new("Pause uploads") { CheckOnClick = true };
    readonly ToolStripMenuItem _startup = new("Start with Windows") { CheckOnClick = true };
    readonly ToolStripMenuItem _recapNotify = new("Post-match grade toasts") { CheckOnClick = true };
    readonly ToolStripMenuItem _updateItem;
    readonly ToolStripMenuItem _backfillItem = new("Backfill older replays…");

    readonly System.Windows.Forms.Timer _meTimer = new() { Interval = 5 * 60_000 };
    readonly Control _invoker = new();
    readonly EventWaitHandle _quitSignal = new(false, EventResetMode.AutoReset, Installer.QuitEventName);
    readonly EventWaitHandle _showSignal = new(false, EventResetMode.AutoReset, Installer.ShowEventName);

    MeResult? _me;
    /// <summary>Why the site wouldn't confirm the token, or null once it has.</summary>
    string? _meError;
    SessionResult? _lastSession;
    readonly LastMatchSnapshot _lastMatch = new();
    MainForm? _main;
    OverlayForm? _overlay;
    TacticalHudForm? _hud;
    ScoutCardForm? _scoutCard;
    PodiumOverlayForm? _podium;
    SettingsForm? _settings;
    bool _quitting;
    bool _checkingUpdate;
    bool _installing;
    readonly bool _portable;

    public TrayApp(bool minimized, bool portable = false, bool toastActivated = false)
    {
        _portable = portable;
        _invoker.CreateControl();
        _ = _invoker.Handle;

        _engine = new Engine(() => _cfg, State.Load());
        _recaps = new RecapWatcher(_engine.Api);
        _updater = new Updater(() => _cfg);
        _scout = new ScoutController(
            () => _cfg,
            _engine.Api,
            () => (_me?.Profile?.Name ?? _me?.User?.DisplayName, _me?.Profile?.Region, _me?.Profile?.Rating));
        _toasts = new ToastNotifier(
            onOpenPath: path => OnUi(() => ShowMain(path)),
            onApplyUpdate: () => OnUi(() => _ = InstallUpdateAsync()));

        _pause.Checked = _cfg.Paused;
        var firstRun = !portable && Installer.InitAutostart(_cfg);
        _startup.Checked = portable ? Installer.StartupEntryExists() : _cfg.StartWithWindows;
        _recapNotify.Checked = _cfg.RecapNotifications;
        _autoScout.Checked = _cfg.AutoScoutEnabled;
        _podiumToggle.Checked = _cfg.PodiumOverlayEnabled;

        _openMainItem = new ToolStripMenuItem("Open HallaStats Desktop", null, (_, _) => ShowMain())
        {
            Font = new Font(SystemFonts.MenuFont ?? SystemFonts.DefaultFont, FontStyle.Bold),
        };
        _hudItem = new ToolStripMenuItem("Tactical HUD", null, (_, _) => ToggleHud());
        _scoutItem = new ToolStripMenuItem("Scout Screen Now", null, (_, _) => _ = TriggerManualScoutAsync());
        _codexItem = new ToolStripMenuItem("Combo Codex Overlay", null, (_, _) => ToggleOverlay("/combos?overlay=1"));
        _updateItem = new ToolStripMenuItem("Check for updates…", null, (_, _) => _ = CheckUpdatesManualAsync());

        var menu = new ContextMenuStrip();
        menu.Items.Add(_status);
        menu.Items.Add(_account);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(_openMainItem);
        menu.Items.Add(_hudItem);
        menu.Items.Add(_scoutItem);
        menu.Items.Add(_codexItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Upload latest replay", null, (_, _) => UploadLatest());
        menu.Items.Add("Scan folder now", null, (_, _) => Scan());
        menu.Items.Add(_backfillItem);
        _backfillItem.Click += (_, _) => UploadExisting();
        menu.Items.Add("Open replay folder", null, (_, _) => OpenExternal(_cfg.ReplayFolder));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Settings…", null, (_, _) => ShowSettings());
        menu.Items.Add(_autoScout);
        menu.Items.Add(_podiumToggle);
        menu.Items.Add(_pause);
        menu.Items.Add(_startup);
        menu.Items.Add(_recapNotify);
        menu.Items.Add(_updateItem);
        menu.Items.Add($"Source code on GitHub (v{Api.Version})", null, (_, _) => OpenExternal("https://github.com/GLouco/hallastats-uploader"));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Quit", null, (_, _) => Quit());
        menu.Opening += (_, _) => UpdateMenu();

        _autoScout.CheckedChanged += (_, _) => { _cfg.AutoScoutEnabled = _autoScout.Checked; _cfg.Save(); };
        _podiumToggle.CheckedChanged += (_, _) => { _cfg.PodiumOverlayEnabled = _podiumToggle.Checked; _cfg.Save(); if (!_cfg.PodiumOverlayEnabled) _podium?.Hide(); };
        _pause.CheckedChanged += (_, _) => { _cfg.Paused = _pause.Checked; _cfg.Save(); _engine.Refresh(); UpdateMenu(); };
        _startup.CheckedChanged += (_, _) => SetStartup(_startup.Checked);
        _recapNotify.CheckedChanged += (_, _) => { _cfg.RecapNotifications = _recapNotify.Checked; _cfg.Notifications = _recapNotify.Checked; _cfg.Save(); };

        _icon = new NotifyIcon
        {
            Icon = _badge.Get(Engine.Phase.Idle),
            Text = "HallaStats Desktop",
            ContextMenuStrip = menu,
            Visible = true,
        };
        _icon.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) ShowMain(); };
        _icon.DoubleClick += (_, _) => ShowMain();

        // Bind global hotkeys: Alt+T (Tactical HUD), Alt+C (Combo Codex), Alt+S (Manual Scout)
        _hotkeys.Pressed += id => OnUi(() =>
        {
            if (id == HotkeyManager.IdHud) ToggleHud();
            else if (id == HotkeyManager.IdCodex) ToggleOverlay("/combos?overlay=1");
            else if (id == HotkeyManager.IdScout) _ = TriggerManualScoutAsync();
        });
        RebindHotkeys();

        // Wire EAC-safe live opponent scout & post-match podium events
        _scout.OpponentsScouted += (players, _, vp) => OnUi(() =>
        {
            _podium?.ResetForNewMatch();
            _podium?.Hide();
            EnsureScoutCardForm().ShowOpponents(players, vp, _cfg.ScoutAutoHideSeconds, _cfg.HudHotkey);
            if (_hud is { IsDisposed: false, Visible: true }) _hud.RefreshLiveMatchCards();
        });
        _scout.LoadingScreenEnded += () => OnUi(() =>
        {
            if (_scoutCard is { IsDisposed: false, Visible: true })
                _scoutCard.ScheduleHideAfterLoading(_cfg.ScoutAutoHideSeconds);
        });
        _scout.PodiumDetected += (vp, headline) => OnUi(() =>
        {
            if (!_cfg.PodiumOverlayEnabled) return;
            EnsurePodiumOverlay().ShowForPodium(vp, headline, _scout.LastPlayers, _lastSession, _cfg.HudHotkey);
            _recaps.SetFastMode(true);
            _ = RefreshSessionForPodiumAsync();
        });
        _scout.PodiumEnded += () =>
        {
            var atOnce = _scout.PodiumEndedByLoading;
            OnUi(() =>
            {
                _recaps.SetFastMode(false);
                if (atOnce) _podium?.Hide();
                else _podium?.FadeOut();
            });
        };

        // Wire engine, recap watcher, and auto-updater
        _engine.Changed += () => OnUi(UpdateMenu);
        _engine.ReplayDetected += replayPath => OnUi(() =>
        {
            _lastMatch.IsAnalysing = true;
            _lastMatch.Recap = null;
            _lastMatch.PendingMatchId = null;
            _lastMatch.Opponents = _scout.LastPlayers.Take(2).ToList();
            _lastMatch.UpdatedAtUtc = DateTime.UtcNow;
            if (_hud is { IsDisposed: false }) _hud.RefreshLastMatch();

            if (!_cfg.PodiumOverlayEnabled) return;
            if (WindowMonitor.TryGetForegroundBrawlhalla(out _, out var vp))
            {
                _podium?.ResetForNewMatch();
                _scout.NotifyReplaySaved(vp);
            }
        });
        _engine.BackfillFinished += b => OnUi(() =>
        {
            _icon.ShowBalloonTip(5000, "Existing replays done",
                $"{b.Uploaded:N0} uploaded, {b.Already:N0} already on HallaStats, {b.Skipped:N0} skipped.", ToolTipIcon.Info);
            _ = RefreshMe();
        });
        _engine.Uploaded += m => OnUi(() =>
        {
            if (m.Backfill) return; // an older replay: no "last match" card, recap or notification for each one
            if (m.MatchId is long id && !m.Duplicate)
            {
                _lastMatch.IsAnalysing = true;
                _lastMatch.PendingMatchId = id;
                if (_lastMatch.Opponents.Count == 0 && _scout.LastPlayers.Count > 0)
                    _lastMatch.Opponents = _scout.LastPlayers.Take(2).ToList();
                _lastMatch.UpdatedAtUtc = DateTime.UtcNow;
                if (_hud is { IsDisposed: false }) _hud.RefreshLastMatch();

                if (_cfg.RecapNotifications || _cfg.PodiumOverlayEnabled)
                    _recaps.Track(id);
            }
            else if (_cfg.Notifications)
            {
                _icon.ShowBalloonTip(3500, "Match uploaded to HallaStats", $"{m.Filename}\nQueued for analysis.", ToolTipIcon.Info);
            }
            _ = RefreshMe();
        });
        _recaps.RecapReady += recap => OnUi(() =>
        {
            _lastMatch.Recap = recap;
            _lastMatch.IsAnalysing = false;
            _lastMatch.PendingMatchId = recap.MatchId;
            _lastMatch.UpdatedAtUtc = DateTime.UtcNow;
            if (_hud is { IsDisposed: false }) _hud.RefreshLastMatch();

            if (_podium is { IsVisible: true })
            {
                _podium.UpdateRecap(recap);
                _scout.ExtendPodiumReadableWindow(ScoutController.PodiumRecapExtension);
            }
            if (_cfg.RecapNotifications)
                _toasts.ShowMatchRecap(recap, (t, b) => _icon.ShowBalloonTip(5000, t, b, ToolTipIcon.Info));
            _ = RefreshMe();
            _ = RefreshSessionForPodiumAsync();
        });
        _updater.UpdateFound += r => OnUi(() =>
        {
            UpdateMenu();
            if (_main is { IsDisposed: false }) _main.ShowUpdate(r.Version);
            if (_main is not { IsDisposed: false, Visible: true, WindowState: not FormWindowState.Minimized })
                _toasts.ShowUpdateAvailable(r.Version, (t, b) => _icon.ShowBalloonTip(6000, t, b, ToolTipIcon.Info));
        });

        _engine.Start();

        _meTimer.Tick += (_, _) => _ = RefreshMe();
        _meTimer.Start();
        _ = RefreshMe();

        // Inter-process signals: newer version replacing us, or user double-clicking exe again to bring MainForm up
        ThreadPool.RegisterWaitForSingleObject(_quitSignal, (_, _) => OnUi(Quit), null, Timeout.Infinite, executeOnlyOnce: true);
        ThreadPool.RegisterWaitForSingleObject(_showSignal, (_, _) => OnUi(() => ShowMain()), null, Timeout.Infinite, executeOnlyOnce: false);

        if (firstRun)
        {
            _icon.ShowBalloonTip(7000, "HallaStats Desktop is running",
                $"Runs quietly in your tray and starts with Windows. Press {_cfg.HudHotkey} for Tactical HUD.", ToolTipIcon.Info);
        }

        UpdateMenu();

        // Zero-FPS-impact boot: on --minimized startup (when StartMinimized is on), NEVER create WebView2 until opened.
        if (!(minimized && _cfg.StartMinimized) && !toastActivated)
        {
            var initialPath = string.IsNullOrWhiteSpace(_cfg.Token) ? "/uploader" : "/";
            OnUi(() => ShowMain(initialPath));
        }
    }

    void OnUi(Action a)
    {
        if (_quitting) return;
        try { if (!_invoker.IsDisposed) _invoker.BeginInvoke(a); } catch (InvalidOperationException) { }
    }

    void RebindHotkeys()
    {
        _hotkeys.Rebind(_cfg.HudHotkey, _cfg.CodexHotkey, _cfg.ScoutHotkey);
        _hudItem.Text = string.IsNullOrWhiteSpace(_cfg.HudHotkey) ? "Tactical HUD" : $"Tactical HUD ({_cfg.HudHotkey})";
        _scoutItem.Text = string.IsNullOrWhiteSpace(_cfg.ScoutHotkey) ? "Scout Screen Now" : $"Scout Screen Now ({_cfg.ScoutHotkey})";
        _codexItem.Text = string.IsNullOrWhiteSpace(_cfg.CodexHotkey) ? "Combo Codex Overlay" : $"Combo Codex ({_cfg.CodexHotkey})";
    }

    MainForm EnsureMainForm()
    {
        if (_main == null || _main.IsDisposed)
        {
            _main = new MainForm(
                getConfig: () => _cfg,
                onTokenReceived: token => OnUi(() => ApplyPairedToken(token)),
                onOpenOverlay: ToggleHud,
                onOpenCodex: () => ToggleOverlay("/combos?overlay=1"),
                onOpenSettings: ShowSettings,
                onUploadExisting: UploadExisting,
                onInstallUpdate: () => _ = InstallUpdateAsync());
            UpdateMainStatus();
            if (_updater.Available is { } r) _main.ShowUpdate(r.Version, busy: _installing);
        }
        return _main;
    }

    OverlayForm EnsureOverlayForm()
    {
        if (_overlay == null || _overlay.IsDisposed)
        {
            _overlay = new OverlayForm(
                getConfig: () => _cfg,
                onTokenReceived: token => OnUi(() => ApplyPairedToken(token)),
                onPopOutToMain: path => ShowMain(path));
        }
        return _overlay;
    }

    TacticalHudForm EnsureHudForm()
    {
        if (_hud == null || _hud.IsDisposed)
        {
            _hud = new TacticalHudForm(
                getConfig: () => _cfg,
                api: _engine.Api,
                scout: _scout,
                getLastMatch: () => _lastMatch,
                onOpenMainPath: path => ShowMain(path),
                onOpenCodexOverlay: () => ToggleOverlay("/combos?overlay=1"),
                onOpenQueueOverlay: () => ToggleOverlay("/queue?overlay=1"));
        }
        return _hud;
    }

    ScoutCardForm EnsureScoutCardForm()
    {
        if (_scoutCard == null || _scoutCard.IsDisposed) _scoutCard = new ScoutCardForm();
        return _scoutCard;
    }

    PodiumOverlayForm EnsurePodiumOverlay()
    {
        _podium ??= new PodiumOverlayForm();
        return _podium;
    }

    async Task RefreshSessionForPodiumAsync()
    {
        if (string.IsNullOrWhiteSpace(_cfg.Token)) return;
        try
        {
            var sess = await _engine.Api.GetSessionAsync();
            _lastSession = sess;
            OnUi(() => { if (_podium is { IsVisible: true }) _podium.UpdateSession(sess); });
        }
        catch { }
    }

    void ShowMain(string? path = null)
    {
        EnsureMainForm().ShowAndNavigate(path);
        UpdateMainStatus();
    }

    void ToggleHud()
    {
        EnsureHudForm().ToggleHud();
    }

    void ToggleOverlay(string overlayPath)
    {
        EnsureOverlayForm().ToggleForPath(overlayPath);
    }

    async Task TriggerManualScoutAsync()
    {
        var (ok, msg) = await _scout.ScoutScreenNowAsync();
        if (!ok)
        {
            OnUi(() =>
            {
                if (_hud is { IsDisposed: false, Visible: true })
                    _hud.ShowWithPlayers(_scout.LastPlayers, msg);
                else
                    _icon.ShowBalloonTip(3000, "HallaStats Live Scout", msg, ToolTipIcon.Info);
            });
        }
    }

    void ApplyPairedToken(string token)
    {
        _cfg.Token = token.Trim();
        _cfg.Save();
        _engine.Rewatch();
        _engine.Refresh();
        UpdateMenu();
        _ = ConfirmSetup();
    }

    async Task RefreshMe()
    {
        if (string.IsNullOrWhiteSpace(_cfg.Token)) return;
        try { _me = await _engine.Api.Me(); _meError = null; }
        catch (Exception e)
        {
            Log.Write($"/me failed: {e.Message}");
            if (e is ApiException { Unauthorized: true }) _me = null;
            if (_me == null) _meError = e.Message; // a blip after a good answer keeps the last known account
        }
        OnUi(UpdateMenu);
    }

    /// <summary>After Save or pairing: checks the token with the site, then says clearly whether everything works.</summary>
    async Task ConfirmSetup()
    {
        _me = null;
        _meError = null;
        await RefreshMe();
        OnUi(() =>
        {
            string title, text;
            var ok = false;
            if (string.IsNullOrWhiteSpace(_cfg.Token))
                (title, text) = ("Not connected yet", "Add your upload token in Settings, then press Save.");
            else if (_me == null)
                (title, text) = ("Not connected", $"{_meError ?? "HallaStats didn't answer."} Check your token in Settings.");
            else if (!Directory.Exists(_cfg.ReplayFolder))
                (title, text) = ("Replay folder not found", $"{_cfg.ReplayFolder} doesn't exist. Pick your BrawlhallaReplays folder in Settings.");
            else if (_cfg.Paused)
                (title, text) = ("Connected, but paused", "Untick Pause uploads in the tray menu to upload new matches.");
            else if (!_engine.IsWatching)
                (title, text) = ("Not watching yet", _engine.StatusText);
            else
            {
                ok = true;
                (title, text) = ("Connected! Auto-uploader is active", $"New replays will upload automatically, so just play. Signed in as {AccountSummary()}");
            }
            if (_main is { IsDisposed: false, Visible: true, WindowState: not FormWindowState.Minimized }) _main.ShowBanner(ok, title, text);
            else _toasts.ShowSetupResult(title, text, (t, b) => _icon.ShowBalloonTip(6000, t, b, ok ? ToolTipIcon.Info : ToolTipIcon.Warning));
        });
    }

    string? AccountSummary()
    {
        if (_me == null) return null;
        var who = _me.Profile?.Name ?? _me.User?.DisplayName ?? "Connected";
        var elo = _me.Profile?.Rating is int r ? $" · {r:N0} Elo" : "";
        var s = _me.Session;
        var sess = s is { Active: true }
            ? $" · {s.Wins}W-{s.Losses}L{(s.Delta is int d ? $" ({(d >= 0 ? "+" : "")}{d})" : "")}"
            : "";
        return $"{who}{elo}{sess}";
    }

    void UpdateMainStatus()
    {
        if (_main == null || _main.IsDisposed) return;
        _main.UpdateStatus(UploaderStatus.From(_engine.Status, _engine.StatusText, _cfg.ReplayFolder, AccountSummary(), _meError));
        _main.UpdateUploads(LastUpload(), _engine.Backfill);
    }

    string? LastUpload()
    {
        if (_engine.State.LastUploadUtc is not { } utc) return null;
        var at = utc.ToLocalTime().ToString("d MMM HH:mm");
        var name = _engine.State.LastUploadName;
        return name == null ? at : $"{Path.GetFileNameWithoutExtension(name)} ({at})";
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
            _ => _me != null ? "● Connected · idle" : _meError != null ? "▲ Not connected" : "● Idle",
        };
        _status.Text = $"{label}: {_engine.StatusText}";
        _status.ToolTipText = $"Watching {_cfg.ReplayFolder}{(LastUpload() is { } last ? $"\nLast upload: {last}" : "")}";
        _backfillItem.Text = _engine.Backfill is { Running: true } b
            ? $"Stop uploading older replays ({b.Done:N0} of {b.Total:N0})"
            : "Backfill older replays…";

        if (_me != null)
        {
            var summary = AccountSummary();
            _account.Text = $"{summary} · {_me.Uploaded:N0} auto-uploaded";
        }
        else
        {
            _account.Text = string.IsNullOrWhiteSpace(_cfg.Token)
                ? "Open HallaStats to connect in 1 click"
                : $"{_engine.State.UploadedCount:N0} uploaded from this PC";
        }

        _updateItem.Enabled = !_checkingUpdate && !_installing;
        _updateItem.Text = _installing ? "Installing the update…" : _checkingUpdate ? "Checking for updates…"
            : _updater.Available is { } up ? $"Update available ({up.Version}): Install && Restart" : "Check for updates";

        _icon.Icon = _badge.Get(_engine.Status == Engine.Phase.Idle && _meError != null ? Engine.Phase.Error : _engine.Status);
        var tip = $"HallaStats Desktop · {_engine.StatusText}";
        _icon.Text = tip.Length > 63 ? tip[..63] : tip;
        UpdateMainStatus();
    }

    /// <summary>The tray item: checks and says what it found, or installs an update that is already known.</summary>
    async Task CheckUpdatesManualAsync()
    {
        if (_updater.Available != null) { await InstallUpdateAsync(); return; }
        _checkingUpdate = true;
        UpdateMenu();
        var res = await _updater.CheckAsync();
        _checkingUpdate = false;
        if (_quitting) return;
        UpdateMenu();
        if (res.Update is not { } r)
        {
            MessageBox.Show(res.Message, "HallaStats Desktop · Updates", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        var ok = MessageBox.Show($"HallaStats Desktop {r.Version} is available (you have v{Api.Version}).\n\nInstall it and restart now? Your token and settings stay.",
            "Update available", MessageBoxButtons.YesNo, MessageBoxIcon.Information);
        if (ok == DialogResult.Yes) await InstallUpdateAsync();
        else if (_main is { IsDisposed: false }) _main.ShowUpdate(r.Version);
    }

    /// <summary>Install &amp; Restart, from the banner, the tray or the notification.</summary>
    async Task InstallUpdateAsync()
    {
        if (_installing) return;
        if (_updater.Available is not { } r) { await CheckUpdatesManualAsync(); return; } // an old notification
        if (_portable) { OpenExternal(Updater.ReleasePage); return; } // it runs where the user put it, so they replace it
        if (_engine.Backfill is { Running: true } && MessageBox.Show(
            "Existing replays are still uploading. Installing the update stops that; you can start it again afterwards and it skips what is already uploaded.\n\nInstall now?",
            "HallaStats Desktop · Updates", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        if (_installing || _quitting) return;
        _installing = true;
        UpdateMenu();
        var visible = _main is { IsDisposed: false, Visible: true };
        if (visible) _main!.ShowUpdate(r.Version, busy: true);
        var problem = await _updater.InstallAsync(minimized: !visible);
        if (_quitting) return;
        _installing = false;
        UpdateMenu();
        if (problem == null) return;
        if (_main is { IsDisposed: false, Visible: true }) _main.ShowUpdate(r.Version, problem);
        else _icon.ShowBalloonTip(6000, "Update not installed", problem, ToolTipIcon.Warning);
    }

    void UploadLatest()
    {
        var name = _engine.QueueLatest();
        _engine.Refresh();
        _icon.ShowBalloonTip(2500, "HallaStats Desktop", name == null ? "No replays in the folder." : $"Uploading {name}…", ToolTipIcon.None);
    }

    void Scan()
    {
        var n = _engine.ScanFolder(backfill: false);
        _engine.Refresh();
        _icon.ShowBalloonTip(2500, "HallaStats Desktop", n == 0 ? "No new replays found." : $"{n} replays queued.", ToolTipIcon.None);
    }

    /// <summary>The "Upload existing replays" button and tray item. While a run is going they stop it.</summary>
    void UploadExisting()
    {
        if (_engine.Backfill is { Running: true }) { _engine.StopBackfill(); return; }
        if (string.IsNullOrWhiteSpace(_cfg.Token)) { ShowSettings(); return; }

        var folder = _cfg.ReplayFolder;
        var count = CountReplays(folder);
        var scan = new TaskDialogCommandLinkButton("Upload from my replay folder", $"{count:N0} replays in {folder}") { Enabled = count > 0 };
        var pick = new TaskDialogCommandLinkButton("Choose another folder…", "For replays you moved or backed up");
        var page = new TaskDialogPage
        {
            Caption = "HallaStats Desktop",
            Heading = "Upload existing replays",
            Text = "Replays already on HallaStats and empty files are skipped. New matches still go first, and you can stop any time. "
                + "Only replays from the current game patch get the full analysis."
                + (_cfg.Paused ? "\n\nUploads are paused: nothing is sent until you untick Pause uploads in the tray menu." : ""),
            Buttons = { scan, pick, TaskDialogButton.Cancel },
        };
        var choice = _main is { IsDisposed: false, Visible: true } ? TaskDialog.ShowDialog(_main, page) : TaskDialog.ShowDialog(page);
        if (choice == pick)
        {
            using var d = new FolderBrowserDialog { SelectedPath = folder, Description = "Folder with .replay files" };
            if (d.ShowDialog() != DialogResult.OK) return;
            folder = d.SelectedPath;
        }
        else if (choice != scan) return;

        var n = _engine.ScanFolder(backfill: true, folder);
        _engine.Refresh();
        UpdateMenu();
        if (n == 0) MessageBox.Show($"No replays to upload in {folder}.", "HallaStats Desktop", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    static int CountReplays(string folder) => Directory.Exists(folder) ? Directory.EnumerateFiles(folder, "*.replay").Count() : 0;

    void ShowSettings()
    {
        if (_settings is { IsDisposed: false }) { _settings.Activate(); return; }
        _settings = new SettingsForm(_cfg, _engine.Api);
        _settings.FormClosed += (_, _) =>
        {
            if (_settings.DialogResult == DialogResult.OK)
            {
                _cfg.Save();
                _recapNotify.Checked = _cfg.RecapNotifications;
                _autoScout.Checked = _cfg.AutoScoutEnabled;
                _podiumToggle.Checked = _cfg.PodiumOverlayEnabled;
                if (!_cfg.PodiumOverlayEnabled) _podium?.Hide();
                RebindHotkeys();
                _engine.Rewatch();
                _engine.Refresh();
                UpdateMenu();
                _ = ConfirmSetup();
            }
        };
        _settings.Show();
        _settings.Activate();
    }

    void SetStartup(bool on)
    {
        try
        {
            Installer.ApplyStartup(on);
            _cfg.StartWithWindows = on;
            _cfg.AutoStartInitialized = true;
            _cfg.Save();
        }
        catch (Exception e) { MessageBox.Show($"Couldn't change the startup setting: {e.Message}", "HallaStats Desktop"); }
    }

    static void OpenExternal(string target)
    {
        try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); } catch { }
    }

    void Quit()
    {
        if (_quitting) return;
        _quitting = true;
        _icon.Visible = false;
        _meTimer.Stop();
        _meTimer.Dispose();
        _scout.Dispose();
        _podium?.Dispose();
        _scoutCard?.ForceClose();
        _hud?.ForceClose();
        _overlay?.ForceClose();
        _main?.ForceClose();
        _hotkeys.Dispose();
        _recaps.Dispose();
        _toasts.Dispose();
        _updater.Dispose();
        _badge.Dispose();
        _quitSignal.Dispose();
        _showSignal.Dispose();
        _engine.Dispose();
        _invoker.Dispose();
        ExitThread();
    }
}

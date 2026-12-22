using System.Diagnostics;
using static HallaStatsUploader.Gtk;

namespace HallaStatsUploader;

/// <summary>The window and tray menu. Not every Linux desktop shows tray icons (stock GNOME doesn't), so the window can
/// do everything important by itself: starting the app again brings it back.</summary>
sealed class App(bool minimized)
{
    const string Name = "HallaStats Replay Uploader";
    readonly Config _cfg = Config.Load();
    Engine _engine = null!;
    MeResult? _me;
    nint _app, _win, _token, _folder, _folderState, _result, _winStatus, _winAccount;
    nint _miStatus, _miAccount, _miPause, _miStartup, _miNotify;
    bool _syncing, _folderSeen, _started, _closeNoteShown;
    Timer? _meTimer, _folderTimer;

    public int Run()
    {
        _app = gtk_application_new(Autostart.AppId, 0);
        On(_app, "startup", Startup);   // first instance only
        On(_app, "activate", () =>      // also sent here when the app is started a second time
        {
            if (_started || !minimized) ShowWindow();
            _started = true;
        });
        return g_application_run(_app, 0, 0);
    }

    void Startup()
    {
        g_application_hold(_app); // keep running with the window closed
        var icon = Path.Combine(Config.Home, "icon.png");
        using (var s = typeof(App).Assembly.GetManifestResourceStream("app.png")!)
        using (var f = File.Create(icon)) s.CopyTo(f);
        gtk_window_set_default_icon_from_file(icon, 0);

        // Same default as on Windows: starts at login from the first run on, and "off" stays off. Only for the installed copy.
        if (Autostart.IsInstalled)
        {
            if (!_cfg.AutoStartInitialized) { _cfg.StartWithWindows = _cfg.AutoStartInitialized = true; _cfg.Save(); }
            try { Autostart.Apply(_cfg.StartWithWindows); } catch (Exception e) { Log.Write($"autostart not updated: {e.Message}"); }
        }

        _engine = new Engine(() => _cfg, State.Load());
        BuildWindow();
        if (!AddTray(icon, BuildMenu())) Log.Write("no AppIndicator library: running without a tray icon");

        _engine.Changed += () => OnUi(Update);
        _engine.Uploaded += (name, link) =>
        {
            OnUi(() => { if (_cfg.Notifications) Notify("Match uploaded to HallaStats", $"{name}\nIt's queued for analysis."); });
            _ = RefreshMe();
        };
        _folderSeen = Directory.Exists(_cfg.ReplayFolder);
        _engine.Start();
        _meTimer = new Timer(_ => _ = RefreshMe(), null, TimeSpan.Zero, TimeSpan.FromMinutes(5));
        // The game creates its replay folder with the first match, or it's on a drive mounted later: start watching then.
        _folderTimer = new Timer(_ => OnUi(CheckFolder), null, TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(5));
        Update();
    }

    void CheckFolder()
    {
        var exists = Directory.Exists(_cfg.ReplayFolder);
        if (exists && !_folderSeen) { _engine.Rewatch(); _engine.ScanFolder(false); }
        if (exists != _folderSeen) ShowFolderState();
        _folderSeen = exists;
    }

    // ---- window

    static nint Label(string text, string? markup = null)
    {
        var l = gtk_label_new(text);
        if (markup != null) gtk_label_set_markup(l, markup);
        gtk_label_set_xalign(l, 0);
        gtk_label_set_line_wrap(l, 1);
        gtk_label_set_max_width_chars(l, 64);
        return l;
    }

    static nint Button(string text, Action a) { var b = gtk_button_new_with_label(text); On(b, "clicked", a); return b; }

    static nint Row(nint grow, params nint[] rest)
    {
        var b = gtk_box_new(0, 6);
        if (grow != 0) gtk_box_pack_start(b, grow, 1, 1, 0);
        foreach (var w in rest) gtk_box_pack_start(b, w, 0, 0, 0);
        return b;
    }

    void BuildWindow()
    {
        _win = gtk_application_window_new(_app);
        gtk_window_set_title(_win, Name);
        gtk_window_set_resizable(_win, 0);
        gtk_container_set_border_width(_win, 16);
        OnClose(_win, () =>
        {
            gtk_widget_hide(_win);
            if (_closeNoteShown) return;
            _closeNoteShown = true;
            Notify($"{Name} is still running", "It keeps uploading in the background. Start it again to get the window back.");
        });

        _token = gtk_entry_new();
        gtk_entry_set_width_chars(_token, 44);
        gtk_entry_set_visibility(_token, 0);
        gtk_entry_set_placeholder_text(_token, "hsu_…");
        var show = gtk_check_button_new_with_label("Show");
        On(show, "toggled", () => gtk_entry_set_visibility(_token, gtk_toggle_button_get_active(show)));
        var getToken = gtk_link_button_new_with_label($"{_cfg.Site}/uploader", "Get your token (sign in with Discord)");
        gtk_widget_set_halign(getToken, 1);

        _folder = gtk_entry_new();
        _folderState = Label("");
        On(_folder, "changed", ShowFolderState);
        var browse = Button("Browse…", () => { if (PickFolder(_win, "Your Brawlhalla replay folder", EntryText(_folder)) is { } p) gtk_entry_set_text(_folder, p); });
        var detect = Button("Find automatically", () =>
        {
            if (Config.ReplayFolderCandidates().FirstOrDefault(Directory.Exists) is { } found) gtk_entry_set_text(_folder, found);
            else gtk_label_set_text(_folderState, "Couldn't find BrawlhallaReplays. Play one match first (the game makes the folder), or press Browse….");
        });

        _result = Label("");
        nint test = 0;
        test = Button("Test connection", () => _ = Test(test));
        _winStatus = Label("");
        _winAccount = Label("");

        var box = gtk_box_new(1, 8);
        foreach (var w in new[]
        {
            _winStatus, _winAccount,
            Row(0, Button("Upload latest replay", UploadLatest), Button("Backfill older replays…", Backfill), Button("Quit", Quit)),
            gtk_separator_new(0),
            Label("", "<b>Upload token</b>"), Row(_token, show), getToken,
            Label("", "<b>Replay folder</b>"), Row(_folder, browse, detect), _folderState,
            Label("", "<small>Only new .replay files in this folder are read and uploaded. The app never opens, scans or touches the game itself.</small>"),
            Row(_result, test, Button("Save", Save)),
        }) gtk_box_pack_start(box, w, 0, 0, 0);
        gtk_container_add(_win, box);
    }

    void ShowWindow()
    {
        gtk_entry_set_text(_token, _cfg.Token);
        gtk_entry_set_text(_folder, _cfg.ReplayFolder);
        gtk_label_set_text(_result, "");
        ShowFolderState();
        gtk_widget_show_all(_win);
        gtk_window_present(_win);
    }

    void ShowFolderState() => gtk_label_set_text(_folderState, Directory.Exists(EntryText(_folder).Trim())
        ? "✔ Folder found."
        : "✘ Folder not found yet. The game makes it with your first match; press Find automatically or Browse….");

    void Save()
    {
        _cfg.Token = EntryText(_token).Trim();
        _cfg.ReplayFolder = EntryText(_folder).Trim();
        _cfg.Save();
        _folderSeen = Directory.Exists(_cfg.ReplayFolder);
        _engine.Rewatch();
        if (_folderSeen) { _engine.ScanFolder(false); _engine.Refresh(); }
        _me = null;
        _ = RefreshMe();
        gtk_label_set_text(_result, "Saved.");
        Update();
    }

    async Task Test(nint button)
    {
        gtk_widget_set_sensitive(button, 0);
        gtk_label_set_text(_result, "Checking…");
        var probe = new Config { Token = EntryText(_token).Trim(), SiteUrl = _cfg.SiteUrl };
        string text;
        try
        {
            var me = await new Api(() => probe).Me().ConfigureAwait(false);
            text = $"✔ Connected as {me.Profile?.Name ?? me.User?.DisplayName ?? "your account"}{(me.Profile?.Rating is int r ? $" ({r:N0} Elo)" : "")}.";
        }
        catch (Exception e) { text = $"✘ {e.Message}"; }
        OnUi(() => { gtk_label_set_text(_result, text); gtk_widget_set_sensitive(button, 1); });
    }

    // ---- tray menu

    nint BuildMenu()
    {
        var menu = gtk_menu_new();
        nint Add(nint i) { gtk_menu_shell_append(menu, i); return i; }
        nint Item(string t, Action? a)
        {
            var i = Add(gtk_menu_item_new_with_label(t));
            if (a == null) gtk_widget_set_sensitive(i, 0); else On(i, "activate", a);
            return i;
        }
        nint Check(string t, Action<bool> set)
        {
            var i = Add(gtk_check_menu_item_new_with_label(t));
            On(i, "toggled", () => { if (!_syncing) { set(gtk_check_menu_item_get_active(i) != 0); Update(); } });
            return i;
        }

        _miStatus = Item("Starting…", null);
        _miAccount = Item("Not connected yet", null);
        Add(gtk_separator_menu_item_new());
        Item("Upload latest replay", UploadLatest);
        Item("Scan folder now", () => Scan(false));
        Item("Backfill older replays…", Backfill);
        Add(gtk_separator_menu_item_new());
        Item("Open HallaStats", () => Open(_me?.Profile?.Url ?? _cfg.Site));
        Item("Open replay folder", () => Open(_cfg.ReplayFolder));
        Item("Settings…", ShowWindow);
        Item($"Source code on GitHub (v{Api.Version})", () => Open("https://github.com/GLouco/hallastats-uploader"));
        _miPause = Check("Pause uploads", on => { _cfg.Paused = on; _cfg.Save(); _engine.Refresh(); });
        _miStartup = Check("Start at login", on =>
        {
            try { Autostart.Apply(on); _cfg.StartWithWindows = on; _cfg.AutoStartInitialized = true; _cfg.Save(); }
            catch (Exception e) { Notify(Name, $"Couldn't change the startup setting: {e.Message}"); }
        });
        _miNotify = Check("Upload notifications", on => { _cfg.Notifications = on; _cfg.Save(); });
        Add(gtk_separator_menu_item_new());
        Item("Quit", Quit);
        gtk_widget_show_all(menu);
        return menu;
    }

    async Task RefreshMe()
    {
        if (string.IsNullOrWhiteSpace(_cfg.Token)) return;
        try { _me = await _engine.Api.Me().ConfigureAwait(false); }
        catch (Exception e) { Log.Write($"/me failed: {e.Message}"); }
        OnUi(Update);
    }

    void Update()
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
        var status = $"{label}: {_engine.StatusText}";
        string account;
        if (_me is { } me)
        {
            var elo = me.Profile?.Rating is int r ? $" · {r:N0} Elo" : "";
            var sess = me.Session is { Active: true } s ? $" · session {s.Wins}W-{s.Losses}L{(s.Delta is int d ? $" ({(d >= 0 ? "+" : "")}{d})" : "")}" : "";
            account = $"{me.Profile?.Name ?? me.User?.DisplayName ?? "Connected"}{elo}{sess} · {me.Uploaded:N0} auto-uploaded";
        }
        else account = string.IsNullOrWhiteSpace(_cfg.Token) ? "Paste your token below, then press Save" : $"{_engine.State.UploadedCount:N0} uploaded from this PC";
        gtk_label_set_text(_winStatus, status);
        gtk_label_set_text(_winAccount, account);
        if (_miStatus == 0) return;
        gtk_menu_item_set_label(_miStatus, status);
        gtk_menu_item_set_label(_miAccount, string.IsNullOrWhiteSpace(_cfg.Token) ? "Paste your token in Settings" : account);
        _syncing = true;
        gtk_check_menu_item_set_active(_miPause, _cfg.Paused ? 1 : 0);
        gtk_check_menu_item_set_active(_miStartup, Autostart.Exists ? 1 : 0);
        gtk_check_menu_item_set_active(_miNotify, _cfg.Notifications ? 1 : 0);
        _syncing = false;
    }

    // ---- actions

    void UploadLatest()
    {
        var name = _engine.QueueLatest();
        _engine.Refresh();
        Notify(Name, name == null ? "No replays in the folder." : $"Uploading {name}…");
    }

    void Scan(bool backfill)
    {
        var n = _engine.ScanFolder(backfill);
        _engine.Refresh();
        Notify(Name, n == 0 ? "No new replays found." : $"{n} replays queued.");
    }

    void Backfill()
    {
        var count = Directory.Exists(_cfg.ReplayFolder) ? Directory.EnumerateFiles(_cfg.ReplayFolder, "*.replay").Count() : 0;
        var d = gtk_dialog_new();
        gtk_window_set_title(d, "Backfill older replays");
        gtk_window_set_transient_for(d, _win);
        gtk_window_set_modal(d, 1);
        gtk_container_set_border_width(d, 12);
        gtk_box_pack_start(gtk_dialog_get_content_area(d), Label($"Upload all {count:N0} replays in your folder, including ones from before you set this up?\n\nDuplicates are skipped automatically. Only replays from the current game patch get the full analysis."), 0, 0, 12);
        gtk_dialog_add_button(d, "Cancel", 0);
        gtk_dialog_add_button(d, "Upload all", 1);
        gtk_widget_show_all(d);
        var ok = gtk_dialog_run(d) == 1;
        gtk_widget_destroy(d);
        if (ok) Scan(true);
    }

    void Notify(string title, string body)
    {
        var n = g_notification_new(title);
        g_notification_set_body(n, body);
        g_application_send_notification(_app, "status", n);
        g_object_unref(n);
    }

    static void Open(string target)
    {
        try { using var p = Process.Start(new ProcessStartInfo("xdg-open") { ArgumentList = { target } }); }
        catch (Exception e) { Log.Write($"couldn't open {target}: {e.Message}"); }
    }

    void Quit()
    {
        _meTimer?.Dispose();
        _folderTimer?.Dispose();
        _engine.Dispose();
        g_application_quit(_app);
    }
}

/// <summary>Start at login: a standard ~/.config/autostart entry for the installed copy.</summary>
static class Autostart
{
    public const string AppId = "app.hallastats.ReplayUploader";
    static string Entry => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "autostart", AppId + ".desktop");
    public static bool Exists => File.Exists(Entry);

    /// <summary>True for the copy install.sh made (a run straight from the download never changes startup on its own).</summary>
    public static bool IsInstalled => Environment.ProcessPath == Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local/bin/hallastats-uploader");

    public static void Apply(bool on)
    {
        if (!on) { File.Delete(Entry); return; }
        Directory.CreateDirectory(Path.GetDirectoryName(Entry)!);
        File.WriteAllText(Entry, $"[Desktop Entry]\nType=Application\nName=HallaStats Replay Uploader\nExec=\"{Environment.ProcessPath}\" --minimized\nIcon={AppId}\nTerminal=false\n");
    }
}

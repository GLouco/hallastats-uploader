using System.Drawing.Imaging;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using HallaStatsUploader.Scout;

namespace HallaStatsUploader;

/// <summary>
/// --test-ui &lt;outDir&gt; [group]: renders every window of the app with sample data so a UI change can be compared before / after.
/// Groups run on their own (podium, scout, hud, windows, web, checks, ocr, or all), so they can be started side by side. The session tab reads
/// from a small server inside this process: no token, no upload and no write to the live site. Only the "web" group opens the site itself.
/// </summary>
static class VisualTests
{
    static string _out = "";
    static readonly Rectangle Vp1080 = new(0, 0, 1920, 1080);

    /// <summary>Options after the group: --scale 1.5 lays everything out as on a monitor with that scale.</summary>
    public static int Run(string outDir, string group, string[] options)
    {
        var scale = Array.IndexOf(options, "--scale");
        if (scale >= 0 && scale + 1 < options.Length) OverlayTheme.TestScale = float.Parse(options[scale + 1], System.Globalization.CultureInfo.InvariantCulture);
        ApplicationConfiguration.Initialize();
        Directory.CreateDirectory(outDir);
        _out = outDir;
        PrefetchPortraits();
        // DoEvents outside Application.Run takes the UI thread's context away: keep our own, so awaits in the forms come back to this thread
        WindowsFormsSynchronizationContext.AutoInstall = false;
        SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
        bool Want(string g) => group is "all" || group == g;
        if (Want("podium")) Podium();
        if (Want("scout")) ScoutCards();
        if (Want("hud")) Hud();
        if (Want("windows")) Windows();
        if (group == "checks") return Checks();
        if (group == "ocr") return ScoutTests.Run(outDir);
        if (group == "web") Web();
        if (group == "offline") Broken("offline");
        if (group == "nowebview")
        {
            Environment.SetEnvironmentVariable("WEBVIEW2_BROWSER_EXECUTABLE_FOLDER", Path.Combine(Config.Home, "no-webview2-here"));
            Broken("nowebview");
        }
        return 0;
    }

    static void PrefetchPortraits()
    {
        var urls = new[] { "teros", "yumiko", "mordex", "diana", "tezca", "kaya", "bodvar", "wushang", "koji", "ada", "brynn" }.Select(Icon);
        Task.Run(() => PortraitCache.PrefetchUrlsAsync(urls)).Wait(15_000);
    }

    static string Icon(string legend) => $"https://hallastats.app/legends/{legend}.png";

    // ---- captures ----
    static void Pump(int ms)
    {
        var end = Environment.TickCount64 + ms;
        do { Application.DoEvents(); Thread.Sleep(10); } while (Environment.TickCount64 < end);
    }

    /// <summary>PrintWindow with the full content flag: the window as it is on screen, with input hints and WebView2 pages.</summary>
    static void Shot(Form f, string file)
    {
        Pump(150);
        using var bmp = new Bitmap(f.Width, f.Height);
        using (var g = Graphics.FromImage(bmp))
        {
            var dc = g.GetHdc();
            PrintWindow(f.Handle, dc, 2);
            g.ReleaseHdc(dc);
        }
        bmp.Save(Path.Combine(_out, file + ".png"), ImageFormat.Png);
    }

    // ---- groups ----
    static void Podium()
    {
        void Case(string name, List<ScoutPlayer> opps, SessionResult? sess, RecapResult? recap, Rectangle vp)
        {
            using var p = new PodiumOverlayForm();
            p.ShowForPodium(vp, "GLOUCO WINS!", opps, sess, "Alt+T", recap);
            Pump(60);
            var (l, r) = p.RenderWingsToBitmaps();
            l?.Save(Path.Combine(_out, $"podium_{name}_left.png"), ImageFormat.Png);
            r?.Save(Path.Combine(_out, $"podium_{name}_right.png"), ImageFormat.Png);
            File.WriteAllText(Path.Combine(_out, $"podium_{name}.txt"),
                $"{Rect(p.LeftWingScreenBounds)} {Rect(p.RightWingScreenBounds)}");
            l?.Dispose(); r?.Dispose();
            p.Hide();
        }
        Case("1v1", [Gold()], Session(), Recap1v1(), Vp1080);
        Case("1v1_defeat", [Gold()], Session(), Defeat(), Vp1080);
        Case("2v2", [Valhallan(), NonLatin()], Session(), Recap2v2(), Vp1080);
        Case("live", [Gold()], Session(), null, Vp1080);
        Case("sparse", [NotFound()], null, new RecapResult { Status = "done", MatchId = 1 }, Vp1080);
        Case("720p", [Gold()], Session(), Recap1v1(), new Rectangle(0, 0, 1280, 720));
        Case("1440p", [Gold()], Session(), Recap1v1(), new Rectangle(0, 0, 2560, 1440));
        Case("ultrawide", [Valhallan(), NonLatin()], Session(), Recap2v2(), WindowMonitor.Compute16x9Viewport(new Rectangle(0, 0, 3440, 1440)));
    }

    static void ScoutCards()
    {
        void Case(string name, List<ScoutPlayer> opps, Rectangle vp)
        {
            using var f = new ScoutCardForm();
            f.ShowOpponents(opps, vp, 3, "Alt+T");
            Pump(250);
            Shot(f, "scout_" + name);
            File.WriteAllText(Path.Combine(_out, $"scout_{name}.txt"), Rect(f.Bounds));
            f.ForceClose();
        }
        Case("1v1", [Gold()], Vp1080);
        Case("2v2", [Valhallan(), NonLatin()], Vp1080);
        Case("notfound", [NotFound()], Vp1080);
        Case("sparse", [Sparse()], Vp1080);
        Case("mixed", [NotFound(), Gold()], Vp1080);
        Case("unreadable", [Unreadable(), NotFound("Dizz-yDolphin*4")], Vp1080);
        Case("notfound_short", [NotFound("Sia")], Vp1080);
        Case("720p", [Valhallan(), NonLatin()], new Rectangle(0, 0, 1280, 720));
        Case("real", [Brynn(), TezcaPlayer()], Vp1080);
        Case("1440p", [Gold()], new Rectangle(0, 0, 2560, 1440));
    }

    static void Hud()
    {
        using var server = new SampleServer();
        var cfg = new Config { Token = "hsu_test", SiteUrl = server.Url };
        var api = new Api(() => cfg);
        using var scout = new ScoutController(() => cfg, api, () => ("GLouco", "EU", 2062), startTimer: false);
        var snap = new LastMatchSnapshot { Recap = Recap2v2(), Opponents = [Gold()], PendingMatchId = 13535, UpdatedAtUtc = DateTime.UtcNow };
        using var hud = new TacticalHudForm(() => cfg, api, scout, () => snap, _ => { }, () => { }, () => { });
        hud.Show();
        hud.ShowPlayersForTest([Gold()], "Last scouted 0m ago (1v1)");
        Shot(hud, "hud_live");
        hud.ShowPlayersForTest([Valhallan(), NonLatin()], "Last scouted 0m ago (2v2)");
        Shot(hud, "hud_live_2v2");
        hud.ShowPlayersForTest([NotFound()], "Manual scout");
        Shot(hud, "hud_live_notfound");
        hud.ShowPlayersForTest([]);
        Shot(hud, "hud_live_empty");
        hud.SelectTabForTest(1);
        Shot(hud, "hud_last");
        snap.Recap = null; snap.IsAnalysing = true;
        hud.RefreshLastMatch();
        Shot(hud, "hud_last_analysing");
        hud.SelectTabForTest(2);
        Pump(900);
        Shot(hud, "hud_session");
        server.Empty = true;
        hud.SelectTabForTest(2);
        Pump(600);
        Shot(hud, "hud_session_empty");
        hud.SelectTabForTest(3);
        Shot(hud, "hud_combos");
        hud.ForceClose();
    }

    static void Windows()
    {
        var folder = Directory.CreateDirectory(Path.Combine(Config.Home, "BrawlhallaReplays")).FullName;
        var cfg = new Config { Token = "hsu_test_sample_token", ReplayFolder = folder };
        using (var main = new MainForm(() => cfg, _ => { }, () => { }, () => { }, () => { }, () => { }, () => { }))
        {
            main.ClientSize = new Size(1200, 720);
            main.UpdateStatus(UploaderStatus.From(Engine.Phase.Idle, "", folder, "GLouco · 2,062 Elo · 6W-1L (+48)", null));
            main.UpdateUploads("[10.02] Brawlhaven (3) (24 Dec 14:32)", null);
            main.Show();
            Shot(main, "main_loading");
            main.ShowUpdate("v1.0.1");
            main.ShowBanner(false, "Replay folder not found", "HallaStats can't find BrawlhallaReplays. Open Settings and choose the folder.");
            main.UpdateStatus(UploaderStatus.From(Engine.Phase.NoFolder, "", folder, null, null));
            main.UpdateUploads(null, new BackfillProgress(1240, 280, 30, 2));
            Shot(main, "main_banners");
            main.ForceClose();
        }
        using (var ov = new OverlayForm(() => cfg, _ => { }, _ => { }))
        {
            ov.Show();
            Shot(ov, "overlay_loading");
            ov.ForceClose();
        }
        using (var st = new SettingsForm(cfg, new Api(() => cfg)))
        {
            st.Show();
            Shot(st, "settings");
            st.Close();
        }
    }

    // ---- behaviour ----
    /// <summary>What a picture cannot show: fades, click-through, focus, the scrollbar thumb, and Settings by mouse and keyboard.</summary>
    static int Checks()
    {
        var failed = 0;
        var log = new StringBuilder();
        void Check(string what, bool ok)
        {
            if (!ok) failed++;
            log.AppendLine($"{(ok ? "ok  " : "FAIL")} {what}");
        }

        // another window has the focus, as the game would
        using var game = new Form { Text = "stand-in for the game", StartPosition = FormStartPosition.Manual, Bounds = new Rectangle(40, 40, 500, 300) };
        game.Show();
        game.Activate();
        Pump(200);
        var focus = GetForegroundWindow();
        log.AppendLine($"     The stand-in window has the focus: {focus == game.Handle}");

        const int clickThrough = 0x8 | 0x20 | 0x80 | 0x80000 | 0x08000000;
        using (var card = new ScoutCardForm())
        {
            card.ShowOpponents([Gold()], Vp1080, 30, "Alt+T");
            var early = card.Opacity;
            Pump(300);
            Check($"scout card fades in (opacity {early:0.00} at first, then {card.Opacity:0.00})", early < 0.5 && card.Opacity > 0.95);
            Check("scout card is click-through, a tool window and never activated", (GetWindowLong(card.Handle, -20) & clickThrough) == clickThrough);
            Check("scout card does not take the focus", GetForegroundWindow() != card.Handle && !card.ContainsFocus);
            card.Fader.FadeOut();
            Pump(60);
            var mid = card.Opacity;
            Check($"scout card fades out (opacity {mid:0.00} after 60 ms, still on screen)", card.Visible && mid is > 0.05 and < 0.95);
            card.ShowOpponents([Valhallan(), NonLatin()], Vp1080, 30, "Alt+T");
            Pump(300);
            Check("showing during the fade-out brings the card back", card.Visible && card.Opacity > 0.95 && !card.Fader.FadingOut);
            card.Fader.FadeOut();
            Pump(400);
            Check("scout card is hidden after the fade", !card.Visible);
            card.ForceClose();
        }

        using (var pod = new PodiumOverlayForm())
        {
            void Show() => pod.ShowForPodium(Vp1080, null, [Gold()], Session(), "Alt+T", Recap1v1());
            Show();
            Pump(300);
            Check("podium wings are shown", pod.IsVisible && pod.WindowsForTest.All(w => w.Visible && w.Opacity > 0.95));
            Check("podium wings are click-through", pod.WindowsForTest.All(w => (GetWindowLong(w.Handle, -20) & clickThrough) == clickThrough));
            Check("podium wings do not take the focus", pod.WindowsForTest.All(w => GetForegroundWindow() != w.Handle && !w.ContainsFocus));
            pod.Hide();
            Check("Hide() removes the wings at once", !pod.IsOnScreen);
            Show();
            Pump(300);
            pod.FadeOut();
            Check("a fading podium no longer counts as visible", !pod.IsVisible && pod.IsOnScreen);
            Pump(50);
            pod.Hide();
            Check("Hide() during a fade-out removes the wings at once", !pod.IsOnScreen);
            Show();
            Pump(50);
            pod.Hide();
            Pump(300);
            Check("Hide() during a fade-in stays hidden", !pod.IsOnScreen);
            Show();
            Pump(300);
            pod.FadeOut();
            Pump(50);
            Show();
            Pump(400);
            Check("showing during the fade-out brings the wings back", pod.IsVisible && pod.WindowsForTest.All(w => w.Opacity > 0.95));
            pod.FadeOut();
            Pump(50);
            pod.UpdateRecap(Recap1v1());
            Pump(400);
            Check("a recap that arrives during the fade-out does not bring them back", !pod.IsOnScreen);
        }

        // the wings go at once for a new LOADING screen and fade when the podium just ends
        {
            var cfg = new Config();
            using var scout = new ScoutController(() => cfg, new Api(() => cfg), () => (null, null, null), startTimer: false);
            var kinds = new List<bool>();
            scout.PodiumEnded += () => kinds.Add(scout.PodiumEndedByLoading);
            var t = DateTime.UtcNow;
            scout.CheckPodiumState(true, Vp1080, null, t, false);
            scout.CheckPodiumState(false, Vp1080, null, t.AddSeconds(1), true);
            scout.CheckPodiumState(true, Vp1080, null, t.AddSeconds(2), false);
            for (var i = 0; i < 20; i++) scout.CheckPodiumState(false, Vp1080, null, t.AddSeconds(40 + i), false);
            Check("the podium tells a new LOADING screen from an ordinary end", kinds is [true, false]);
        }

        // Tactical HUD: drag the scrollbar thumb
        {
            var cfg = new Config();
            var api = new Api(() => cfg);
            using var scout = new ScoutController(() => cfg, api, () => ("GLouco", "EU", 2062), startTimer: false);
            var snap = new LastMatchSnapshot { Recap = Recap2v2() };
            using var hud = new TacticalHudForm(() => cfg, api, scout, () => snap, _ => { }, () => { }, () => { });
            hud.Show();
            hud.SelectTabForTest(1);
            hud.Height = 420;
            Pump(150);
            var sc = hud.ActiveScrollForTest;
            var x = sc.ClientSize.Width - 4;
            Check($"HUD scrolls when it is too low (range {sc.MaxScroll})", sc.MaxScroll > 50);
            Shot(hud, "hud_scrolled_top");
            Mouse(sc, 0x201, x, 10);
            for (var y = 10; y <= sc.ClientSize.Height + 200; y += 12) Mouse(sc, 0x200, x, y);
            Check("dragging the thumb to the bottom reaches the end", sc.ScrollOffset == sc.MaxScroll);
            Shot(hud, "hud_scrolled_bottom");
            for (var y = sc.ClientSize.Height; y >= -50; y -= 12) Mouse(sc, 0x200, x, y);
            Check("dragging it back reaches the top", sc.ScrollOffset == 0);
            Mouse(sc, 0x202, x, 10);
            Mouse(sc, 0x200, x, 200);
            Check("letting go ends the drag", sc.ScrollOffset == 0);
            SendMessage(sc.Handle, 0x20A, unchecked((IntPtr)(-120 << 16)), IntPtr.Zero);
            Check($"one wheel notch scrolls once ({sc.ScrollOffset} px)", sc.ScrollOffset is > 30 and < 90);
            Check("HUD edges and corner resize, the middle does not", HitTest(hud, hud.Width - 3, hud.Height - 3) == 17 && HitTest(hud, 1, hud.Height / 2) == 10 && HitTest(hud, hud.Width / 2, hud.Height / 2) == 1);
            hud.ForceClose();
        }

        // Settings: load, change with the keyboard, save, cancel
        {
            var cfg = new Config
            {
                Token = "hsu_before", ReplayFolder = Config.Home, HudHotkey = "Alt+T", ScoutHotkey = "Alt+S", CodexHotkey = "Alt+C",
                AutoScoutEnabled = true, PodiumOverlayEnabled = false, ScoutAutoHideSeconds = 7, RecapNotifications = true, AutoUpdate = false, StartMinimized = true,
            };
            string State() => JsonSerializer.Serialize(new { cfg.Token, cfg.ReplayFolder, cfg.HudHotkey, cfg.ScoutHotkey, cfg.CodexHotkey, cfg.AutoScoutEnabled, cfg.PodiumOverlayEnabled, cfg.ScoutAutoHideSeconds, cfg.RecapNotifications, cfg.Notifications, cfg.AutoUpdate, cfg.StartMinimized });
            cfg.Notifications = true;
            var before = State();

            SettingsForm Open(out Func<DialogResult?> closed)
            {
                var f = new SettingsForm(cfg, new Api(() => cfg));
                DialogResult? how = null;
                f.FormClosed += (_, _) => how = f.DialogResult;
                closed = () => how;
                f.Show();
                f.Activate();
                Pump(150);
                return f;
            }

            var st = Open(out var closed);
            var order = new List<string>();
            var start = st.ActiveControl;
            for (var i = 0; i < 40; i++)
            {
                Press(st, Keys.Tab);
                Pump(15);
                var c = Focused(st);
                if (c == null || (order.Count > 0 && Name(c) == order[0])) break;
                order.Add(Name(c));
            }
            log.AppendLine("     Tab order: " + string.Join(" > ", order));
            Check($"Tab reaches every setting ({order.Count} stops)", order.Count == 18);
            Press(st, Keys.Escape);
            Pump(150);
            Check("Esc closes without saving", closed() == DialogResult.Cancel && State() == before);

            st = Open(out closed);
            All<Button>(st).First(b => b.Text == "Save").PerformClick();
            Pump(100);
            Check("Save closes the window and keeps unchanged settings as they were", closed() == DialogResult.OK && State() == before);

            st = Open(out closed);
            foreach (var t in All<ToggleRow>(st)) { t.Focus(); Press(st, Keys.Space); Pump(20); }
            var keys = All<HotkeyField>(st).ToList();
            keys[0].Focus(); Press(st, Keys.Alt | Keys.H); Pump(20);
            keys[1].Focus(); Press(st, Keys.Control | Keys.Shift | Keys.F5); Pump(20);
            keys[2].Focus(); Press(st, Keys.Back); Pump(20);
            var num = All<NumberStepper>(st).First();
            num.Focus(); Press(st, Keys.D1); Press(st, Keys.D2); Press(st, Keys.Up); Pump(20);
            var boxes = All<TextBox>(st).ToList();
            boxes[0].Focus(); boxes[0].Text = " hsu_after "; Pump(20);
            Shot(st, "settings_edited");
            Press(st, Keys.Enter);
            Pump(150);
            Check("Enter saves", closed() == DialogResult.OK);
            Check($"changed settings are saved: {State()}", cfg is
            {
                Token: "hsu_after", HudHotkey: "Alt+H", CodexHotkey: "", AutoScoutEnabled: false, PodiumOverlayEnabled: true, ScoutAutoHideSeconds: 13,
                RecapNotifications: false, Notifications: false, AutoUpdate: true, StartMinimized: false,
            } && cfg.ScoutHotkey == HotkeyManager.FormatKeys(Keys.Control | Keys.Shift | Keys.F5));
        }

        // The badge says "Watching" only while the folder really is watched
        {
            var dir = Path.Combine(Config.Home, "status-test", "BrawlhallaReplays");
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
            var cfg = new Config { Token = "", ReplayFolder = dir, SiteUrl = "http://127.0.0.1:9" };
            var state = new State();
            using var engine = new Engine(() => cfg, state);
            string Now(string? account = "Me", string? error = null) => UploaderStatus.From(engine.Status, engine.StatusText, dir, account, error).Badge;
            engine.Start();
            Check("no token: not connected", Now() == "Not connected");
            cfg.Token = "hsu_test";
            engine.Refresh();
            Check("no folder: says so at once, also after a refresh", Now() == "Replay folder not found" && !engine.IsWatching);
            Pump(1500);
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "old.replay"), "old");
            File.SetLastWriteTimeUtc(Path.Combine(dir, "old.replay"), DateTime.UtcNow.AddDays(-3));
            File.WriteAllText(Path.Combine(dir, "first.replay"), "new");
            Pump(2500);
            Check("folder made by the first match: now really watching", Now() == "Watching replays folder" && engine.IsWatching);
            Check($"that first match is queued, an old replay is not ({engine.PendingCount})", engine.PendingCount == 1 && state.Baseline.Count == 1);
            Check("token not confirmed yet: connecting", Now(null) == "Connecting…");
            Check("token refused: not connected", Now(null, "Token rejected") == "Not connected");
            cfg.Paused = true;
            engine.Refresh();
            Check("paused: says so", Now() == "Uploads paused");
            Directory.Delete(dir, true);
            cfg.Paused = false;
            Pump(2500);
            Check("folder deleted: stops saying it watches", Now() == "Replay folder not found" && !engine.IsWatching);
            Directory.CreateDirectory(dir);
            Pump(2500);
            Check("folder back: watching again", engine.IsWatching);
        }

        File.WriteAllText(Path.Combine(_out, "checks.txt"), log.ToString());
        return failed == 0 ? 0 : 1;
    }

    /// <summary>A key press for our own window only: posted to the control with the focus, never typed into whatever is in front on this PC.</summary>
    static void Press(Form f, Keys k)
    {
        if (Focused(f) is not { } c) return;
        var state = new byte[256];
        if (k.HasFlag(Keys.Shift)) state[0x10] = state[0xA0] = 0x80;
        if (k.HasFlag(Keys.Control)) state[0x11] = state[0xA2] = 0x80;
        if (k.HasFlag(Keys.Alt)) state[0x12] = state[0xA4] = 0x80;
        SetKeyboardState(state);
        var alt = k.HasFlag(Keys.Alt);
        PostMessage(c.Handle, alt ? 0x104 : 0x100, (IntPtr)(int)(k & Keys.KeyCode), alt ? 0x20000001 : 1);
        Application.DoEvents();
        if (c.IsHandleCreated) PostMessage(c.Handle, alt ? 0x105 : 0x101, (IntPtr)(int)(k & Keys.KeyCode), unchecked((IntPtr)(int)(alt ? 0xE0000001 : 0xC0000001)));
        Application.DoEvents();
        SetKeyboardState(new byte[256]);
    }

    static Control? Focused(Control root) => All<Control>(root).FirstOrDefault(c => c.Focused);
    static string Name(Control c) => string.IsNullOrEmpty(c.AccessibleName) ? c.Text : c.AccessibleName!;
    static IEnumerable<T> All<T>(Control root) where T : Control =>
        root.Controls.Cast<Control>().SelectMany(c => (c is T t ? [t] : Array.Empty<T>()).Concat(All<T>(c)));
    static IntPtr Pack(int x, int y) => (y << 16) | (x & 0xFFFF);
    static void Mouse(Control c, int msg, int x, int y) => SendMessage(c.Handle, msg, 1, Pack(x, y));
    /// <summary>The hit test as Windows does it: the panel under the point first, then the form.</summary>
    static int HitTest(Form f, int x, int y)
    {
        var p = f.PointToScreen(new Point(x, y));
        for (Control? c = f.GetChildAtPoint(new Point(x, y), GetChildAtPointSkip.Invisible) ?? f; c != null; c = c.Parent)
        {
            var hit = (int)SendMessage(c.Handle, 0x84, 0, Pack(p.X, p.Y));
            if (hit != -1) return hit;
        }
        return 0;
    }

    /// <summary>MainForm and OverlayForm when nothing answers at the site's address, or when WebView2 cannot start.</summary>
    static void Broken(string name)
    {
        var cfg = new Config { Token = "", ReplayFolder = Config.Home, SiteUrl = "http://127.0.0.1:9119" };
        using (var main = new MainForm(() => cfg, _ => { }, () => { }, () => { }, () => { }, () => { }, () => { }))
        {
            main.ClientSize = new Size(1200, 720);
            main.ShowAndNavigate("/");
            Pump(6_000);
            Shot(main, "main_" + name);
            if (name == "offline")
            {
                // the site answers again: Try again has to bring the page up
                var splash = All<SplashPanel>(main).Single();
                var failed = splash is { Visible: true, Failed: true };
                using var back = new SampleServer(9119);
                All<RoundedButton>(splash).Single().PerformClick();
                for (var i = 0; i < 40 && splash.Visible; i++) Pump(100);
                File.WriteAllText(Path.Combine(_out, "offline.txt"), $"{(failed && !splash.Visible ? "ok  " : "FAIL")} Try again shows the page once the site answers");
            }
            main.ForceClose();
        }
        using (var ov = new OverlayForm(() => cfg, _ => { }, _ => { }))
        {
            ov.ToggleForPath("/combos?overlay=1");
            Pump(5_000);
            Shot(ov, "overlay_" + name);
            ov.ForceClose();
        }
    }

    /// <summary>MainForm and OverlayForm with the public site loaded, signed out, in the isolated test profile.</summary>
    static void Web()
    {
        var cfg = new Config { Token = "", ReplayFolder = Config.Home };
        using (var main = new MainForm(() => cfg, _ => { }, () => { }, () => { }, () => { }, () => { }, () => { }))
        {
            main.ClientSize = new Size(1280, 780);
            main.UpdateStatus(UploaderStatus.From(Engine.Phase.Idle, "", @"C:\Users\You\BrawlhallaReplays", "GLouco · 2,062 Elo · 6W-1L (+48)", null));
            main.UpdateUploads("[10.02] Brawlhaven (3) (24 Dec 14:32)", null);
            main.ShowAndNavigate("/");
            Pump(14_000);
            Shot(main, "main_loaded");
            main.ForceClose();
        }
        using (var ov = new OverlayForm(() => cfg, _ => { }, _ => { }))
        {
            ov.ToggleForPath("/combos?overlay=1");
            Pump(9_000);
            Shot(ov, "overlay_loaded");
            ov.ForceClose();
        }
    }

    static string Rect(Rectangle r) => $"{r.X},{r.Y},{r.Width},{r.Height}";

    // ---- sample data ----
    static ScoutPlayer Gold() => new()
    {
        QueryName = "cosmin0211", Name = "cosmin0211", Found = true, BrawlhallaId = 9990211, Tier = "Gold 4", Region = "EU",
        Elo = 1611, PeakElo = 1694, Wins = 48, Losses = 44, Winrate = 52.2, GamesPlayed = 92,
        CurrentLegend = "Teros", CurrentLegendIconUrl = Icon("teros"), OnMain = false,
        PredictedElo = new ScoutPredictedElo { WinGain = 2, LossDrop = 30 },
        Tags = ["OFF-MAIN", "HIGH RISK"], AvgGrade = "B", AvgScore = 584, AnalyzedMatches = 6,
        H2H = new ScoutH2H { Wins = 2, Losses = 0 },
        TopHabits = ["Spot-dodges in hitstun 58%", "Jumps on landing 64%"],
        TopLegends =
        [
            new ScoutLegend { Name = "Yumiko", Level = 42, Elo = 1640, Winrate = 56.1, IconUrl = Icon("yumiko") },
            new ScoutLegend { Name = "Teros", Level = 14, Elo = 1588, Winrate = 48.5, IconUrl = Icon("teros") },
            new ScoutLegend { Name = "Mordex", Level = 29, Elo = 1552, Winrate = 51.0, IconUrl = Icon("mordex") },
        ],
    };

    static ScoutPlayer Valhallan() => new()
    {
        QueryName = "wave dash shine dair down b", Name = "wave dash shine dair down b", Found = true, BrawlhallaId = 1,
        Tier = "Valhallan", Region = "EU", Elo = 2380, PeakElo = 2460, Wins = 112, Losses = 64, Winrate = 63.6, Best2v2Elo = 2412,
        CurrentLegend = "Teros", CurrentLegendIconUrl = Icon("teros"), OnMain = true,
        PredictedElo = new ScoutPredictedElo { WinGain = 21, LossDrop = 11 },
        Tags = ["ON MAIN", "CLIMBING", "PEAKED +80"], AvgGrade = "A", AvgScore = 712, AnalyzedMatches = 14,
        H2H = new ScoutH2H { Wins = 2, Losses = 1 },
        TopHabits = ["Spot-dodges out of hitstun 68%", "Attacks on landing 54%", "Dodges away out of hitstun 41%"],
        TopLegends =
        [
            new ScoutLegend { Name = "Teros", Level = 88, Elo = 2371, Winrate = 64.1, IconUrl = Icon("teros") },
            new ScoutLegend { Name = "Wu Shang", Level = 51, Elo = 2210, Winrate = 58.0, IconUrl = Icon("wushang") },
            new ScoutLegend { Name = "Bödvar", Level = 37, Winrate = 45.2, IconUrl = Icon("bodvar") },
        ],
    };

    static ScoutPlayer NonLatin() => new()
    {
        QueryName = "鬼滅の刃 | 炎柱さん", Name = "鬼滅の刃 | 炎柱さん Владимир", Found = true, Ambiguous = true, BrawlhallaId = 2,
        Tier = "Diamond", Region = "SEA", Elo = 2195, PeakElo = 2280, Wins = 1089, Losses = 1071, Winrate = 50.4,
        CurrentLegend = "Wu Shang", CurrentLegendIconUrl = Icon("wushang"),
        Tags = ["OFF-MAIN", "HIGH RISK"], AvgGrade = "C", AvgScore = 490, AnalyzedMatches = 3,
        H2H = new ScoutH2H { Wins = 1, Losses = 4 }, TopHabits = ["Jumps after hitstun 61%"],
        TopLegends = [new ScoutLegend { Name = "Kaya", Level = 62, Elo = 2188, Winrate = 53.3, IconUrl = Icon("kaya") }],
    };

    static ScoutPlayer Brynn() => new()
    {
        QueryName = "aegon", Name = "aegon", Found = true, BrawlhallaId = 3, CurrentLegend = "Brynn", CurrentLegendIconUrl = Icon("brynn"), OnMain = false,
        Tags = ["OFF-MAIN"], AvgGrade = "C", AvgScore = 496, AnalyzedMatches = 1, TopHabits = ["Spot-dodges 50%", "Wait on landing 45%"],
    };

    static ScoutPlayer TezcaPlayer() => new()
    {
        QueryName = "beyaz", Name = "beyaz", Found = true, Ambiguous = true, BrawlhallaId = 4, Region = "EU", Tier = "Diamond", Elo = 2402, PeakElo = 2436,
        Wins = 66, Losses = 42, Winrate = 61.1, CurrentLegend = "Tezca", CurrentLegendIconUrl = Icon("tezca"), OnMain = false, Tags = ["OFF-MAIN", "CLIMBING"],
        AvgGrade = "C", AvgScore = 392, AnalyzedMatches = 2, H2H = new ScoutH2H { Wins = 3, Losses = 2 }, TopHabits = ["Aerial-heavy (80% airborne)"],
    };

    static ScoutPlayer Sparse() => new() { QueryName = "newbie", Name = "newbie", Found = true, GamesPlayed = 3 };

    static ScoutPlayer Unreadable() => new() { CurrentLegend = "Morgwyn" };
    static ScoutPlayer NotFound(string read = "ʟᴏɴɢ ᴜɴᴋɴᴏᴡɴ ᴘʟᴀʏᴇʀ ɴᴀᴍᴇ 1234567") => new()
    {
        QueryName = read, Found = false, CurrentLegend = "Koji", CurrentLegendIconUrl = Icon("koji"),
    };

    static SessionResult Session() => new()
    {
        Name = "GLouco", Region = "EU", Elo = 2062, PeakElo = 2140, Tier = "Diamond", SessionWins = 6, SessionLosses = 1, Streak = 4, AvgGrade = "A", AvgScore = 718,
        RecentMatches =
        [
            M(9, true, "Diana", "cosmin0211", "S", 996, 4), M(8, true, "Tezca", "ADIO | Itachi & Quitus", "B", 613, 16),
            M(7, true, "Diana", "鬼滅の刃 | 炎柱さん", "A", 742, 29), M(6, true, "Koji", "wave dash shine dair down b", "A", 701, 43),
            M(5, false, "Diana", "Burger", "C", 431, 58), M(4, true, "Tezca", "senju HSZBSQ", "B", 588, 74), M(3, true, "Diana", "Napal", null, null, 95),
        ],
    };

    static SessionMatchItem M(long id, bool won, string leg, string opp, string? grade, int? score, int minsAgo) => new()
    {
        Id = id, Won = won, Legend = leg, OpponentName = opp, Grade = grade, Score = score, PlayedAt = DateTime.UtcNow.AddMinutes(-minsAgo).ToString("o"),
    };

    static RecapPlayer Self1v1() => new()
    {
        Slot = 0, Name = "GLouco", Team = 1, IsSelf = true, Won = true, Legend = "Diana", LegendIconUrl = Icon("diana"),
        Score = 996, Grade = "S", Badges = ["Flawless", "Neutral King", "KO Machine"], BestWeapon = "Bow",
        Stats = new RecapStats { DamageDealt = 540, DamageTaken = 162, Accuracy = 54.8, NeutralWinPct = 71.4, DmgPerOpening = 26.2, Kos = 3, Falls = 0 },
        WeaponBreakdown = [new WeaponStat { Weapon = "Bow", Damage = 412, Accuracy = 54.8, Kos = 3, IsBest = true }, new WeaponStat { Weapon = "Blasters", Damage = 128, Accuracy = 41.0 }],
        DodgeDirections = new DodgeDirections { Spot = 28, UpAway = 24, Away = 18, In = 12, Up = 9, Down = 5, UpIn = 4, Total = 22 },
        TopHabits = ["Won neutral with bow dlight 68%", "Spot-dodged out of hitstun 45%", "Clean edgeguard punish 80%"],
    };

    static RecapResult FromSelf(RecapPlayer p, string mode, string map, string opp, string oppLegend) => new()
    {
        Status = "done", MatchId = 13541, Link = "/match/13541", Map = map, Mode = mode, Legend = p.Legend, LegendIconUrl = p.LegendIconUrl,
        Won = p.Won, Score = p.Score, Grade = p.Grade, Badges = p.Badges, BestWeapon = p.BestWeapon, Stats = p.Stats, WeaponBreakdown = p.WeaponBreakdown,
        DodgeDirections = p.DodgeDirections, TopHabits = p.TopHabits, OpponentName = opp, OpponentLegend = oppLegend, OpponentLegendIconUrl = Icon("teros"),
    };

    static RecapResult Recap1v1() => FromSelf(Self1v1(), "Ranked 1v1", "Small Brawlhaven", "cosmin0211", "Teros");

    static RecapResult Defeat()
    {
        var p = Self1v1();
        (p.Won, p.Grade, p.Score) = (false, "D", 312);
        p.Badges = ["Comeback Attempt"];
        p.Stats = new RecapStats { DamageDealt = 318, DamageTaken = 1625, Accuracy = 31.4, NeutralWinPct = 38.2, DmgPerOpening = 12.1, Kos = 0, Falls = 3 };
        return FromSelf(p, "Ranked 1v1", "Small Fortress of Lions", "cosmin0211", "Teros");
    }

    static RecapResult Recap2v2()
    {
        var self = Self1v1();
        (self.Legend, self.LegendIconUrl, self.Score, self.Grade) = ("Tezca", Icon("tezca"), 613, "B");
        self.BestWeapon = "Battle Boots";
        self.WeaponBreakdown = [new WeaponStat { Weapon = "Battle Boots", Damage = 342, Accuracy = 49.2, Kos = 1, IsBest = true }, new WeaponStat { Weapon = "Gauntlets", Damage = 195, Accuracy = 40.4 }];
        self.Stats = new RecapStats { DamageDealt = 537, DamageTaken = 488, Accuracy = 45.5, NeutralWinPct = 55.1, DmgPerOpening = 19.9, Kos = 1, Falls = 2 };
        var r = FromSelf(self, "Ranked 2v2", "Eternity's End", "ADIO | Itachi & Quitus", "Bödvar");
        RecapPlayer P(int slot, string name, int team, string legend, string icon, string grade, int score, bool won, string wep) => new()
        {
            Slot = slot, Name = name, Team = team, IsTeammate = team == 1, Won = won, Legend = legend, LegendIconUrl = Icon(icon), Grade = grade, Score = score,
            Badges = ["Neutral King"], BestWeapon = wep, Stats = self.Stats, WeaponBreakdown = [new WeaponStat { Weapon = wep, Damage = 289, Accuracy = 41.0, Kos = 2, IsBest = true }],
            DodgeDirections = self.DodgeDirections, TopHabits = ["Dodged inward in hitstun 62%"],
        };
        r.Players = [self, P(1, "senju HSZBSQ", 1, "Kaya", "kaya", "A", 768, true, "Bow"), P(2, "ADIO | Itachi", 2, "Bödvar", "bodvar", "C", 442, false, "Hammer"), P(3, "Quitus", 2, "Wu Shang", "wushang", "B", 556, false, "Spear")];
        return r;
    }

    /// <summary>Answers /api/uploader/session with the sample session on a free loopback port.</summary>
    sealed class SampleServer : IDisposable
    {
        readonly HttpListener _l = new();
        public string Url { get; }
        public volatile bool Empty;

        public SampleServer(int port = 0)
        {
            var probe = new System.Net.Sockets.TcpListener(IPAddress.Loopback, port);
            probe.Start();
            Url = $"http://127.0.0.1:{((IPEndPoint)probe.LocalEndpoint).Port}";
            probe.Stop();
            _l.Prefixes.Add(Url + "/");
            _l.Start();
            _ = Task.Run(async () =>
            {
                while (_l.IsListening)
                {
                    try
                    {
                        var ctx = await _l.GetContextAsync();
                        var body = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(Empty ? new SessionResult { Name = "GLouco", Region = "EU" } : Session()));
                        ctx.Response.ContentType = "application/json";
                        ctx.Response.OutputStream.Write(body);
                        ctx.Response.Close();
                    }
                    catch { return; }
                }
            });
        }

        public void Dispose() => _l.Close();
    }

    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool SetKeyboardState(byte[] state);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr hWnd, int index);
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr hWnd, IntPtr hdc, uint flags);
}

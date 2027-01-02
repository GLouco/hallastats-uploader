using System.Text.Json;
using HallaStatsUploader.Scout;
using Microsoft.Toolkit.Uwp.Notifications;

namespace HallaStatsUploader;

static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        // --test-v3-visuals [outDir]: captures all 4 v3 overlay states (podium left/right Gold 4, HUD live normal+short, HUD last w/ 0-dmg weapon)
        var tv3 = Array.IndexOf(args, "--test-v3-visuals");
        if (tv3 >= 0)
        {
            var outDir = args.Length > tv3 + 1 ? args[tv3 + 1] : Config.Home;
            return TestV3Visuals(outDir);
        }

        // --test-lastmatch-rich [outDir]: renders rich 4-player 2v2 Last Match panel (Tezca, Kaya, Quitus) + Best Weapon podium wing
        var tlm = Array.IndexOf(args, "--test-lastmatch-rich");
        if (tlm >= 0)
        {
            var outDir = args.Length > tlm + 1 ? args[tlm + 1] : Config.Home;
            return TestLastMatchRich(outDir);
        }

        // --test-ui <outDir> [podium|scout|hud|windows|web|all]: every window with sample data, for before / after comparisons (VisualTests.cs)
        var tui = Array.IndexOf(args, "--test-ui");
        if (tui >= 0) return VisualTests.Run(args.Length > tui + 1 ? args[tui + 1] : Config.Home, args.Length > tui + 2 ? args[tui + 2] : "all", args);

        // --test-setup [outDir]: the main window's setup banner + status strip in each state (no web page, no network)
        var tsu = Array.IndexOf(args, "--test-setup");
        if (tsu >= 0) return TestSetup(args.Length > tsu + 1 ? args[tsu + 1] : Config.Home);

        // --test-lifecycle [outJsonPath]: verifies podium grace/hysteresis, recap extension, LOADING override, and 3s passive scout hide
        var tl = Array.IndexOf(args, "--test-lifecycle");
        if (tl >= 0)
        {
            var outPath = args.Length > tl + 1 ? args[tl + 1] : Path.Combine(Config.Home, "test-lifecycle.json");
            return TestLifecycle(outPath);
        }

        // --test-podium <imagePath> [outJsonPath]: offline post-match podium OCR + wing margin verification
        var tp = Array.IndexOf(args, "--test-podium");
        if (tp >= 0 && args.Length > tp + 1)
        {
            var imgPath = args[tp + 1];
            var outPath = args.Length > tp + 2 ? args[tp + 2] : Path.Combine(Config.Home, "test-podium.json");
            return TestPodium(imgPath, outPath);
        }

        // --test-scout <imagePath> [selfName] [outJsonPath]: offline OCR + live /api/uploader/scout verification
        var ts = Array.IndexOf(args, "--test-scout");
        if (ts >= 0 && args.Length > ts + 1)
        {
            var imgPath = args[ts + 1];
            var selfName = args.Length > ts + 2 ? args[ts + 2] : null;
            var outPath = args.Length > ts + 3 ? args[ts + 3] : Path.Combine(Config.Home, "test-scout.json");
            return TestScout(imgPath, selfName, outPath);
        }

        // --selftest <seconds> [--backfill]: no UI. Runs the watcher + uploader with the saved config for that long, then writes
        // selftest.json next to the config and exits (exit code 0 = at least one upload or duplicate handled, 2 = none).
        var st = Array.IndexOf(args, "--selftest");
        if (st >= 0) return SelfTest(args.Length > st + 1 && int.TryParse(args[st + 1], out var s) ? s : 20, args.Contains("--backfill"));

        if (args.Contains("--settings-only")) // debug: just the settings window, no tray / watcher
        {
            ApplicationConfiguration.Initialize();
            var c = Config.Load();
            Application.Run(new SettingsForm(c, new Api(() => c)));
            return 0;
        }

        // First run from Downloads / Desktop: copy to %LocalAppData%\HallaStats, start that copy, exit (see Installer.cs)
        if (Installer.TryRelocate(args)) return 0;

        using var single = new Mutex(true, Installer.MutexName, out var first);
        if (!first && args.Contains(Installer.InstalledFlag))
        {
            // just handed over from a download: the copy we replaced may still be closing
            try { first = single.WaitOne(10_000); } catch (AbandonedMutexException) { first = true; }
        }
        if (!first)
        {
            // Already running in the tray: signal it to bring MainForm to front (unless launched --minimized)
            if (!args.Contains("--minimized")) Installer.SignalRunningInstanceToShow();
            return 0;
        }

        var toastActivated = false;
        try { toastActivated = ToastNotificationManagerCompat.WasCurrentProcessToastActivated(); } catch { }

        ApplicationConfiguration.Initialize();
        Application.Run(new TrayApp(
            minimized: args.Contains("--minimized") && !toastActivated,
            portable: Installer.IsPortable(args),
            toastActivated: toastActivated));
        return 0;
    }

    static int TestSetup(string outDir)
    {
        ApplicationConfiguration.Initialize();
        Directory.CreateDirectory(outDir);
        var folder = Path.GetTempPath();
        using var form = new MainForm(() => new Config(), _ => { }, () => { }, () => { }, () => { }, () => { }, () => { });
        form.ClientSize = new Size(1100, 560);
        form.Show();
        void Shot(string file)
        {
            Application.DoEvents();
            using var bmp = new Bitmap(form.Width, form.Height);
            form.DrawToBitmap(bmp, new Rectangle(0, 0, form.Width, form.Height));
            bmp.Save(Path.Combine(outDir, file), System.Drawing.Imaging.ImageFormat.Png);
        }
        const string who = "TestPlayer · 1,850 Elo";
        void Status(Engine.Phase phase, string text, string? account = null, string? error = null, string? at = null) =>
            form.UpdateStatus(UploaderStatus.From(phase, text, at ?? folder, account, error));
        Status(Engine.Phase.Idle, "", who);
        form.UpdateUploads(null, null);
        form.ShowBanner(true, "Connected! Auto-uploader is active", $"New replays will upload automatically, so just play. Signed in as {who}");
        Shot("setup_ok.png");
        Status(Engine.Phase.Uploading, "Uploading [10.02] Brawlhaven (3).replay", who);
        Shot("setup_uploading.png");
        Status(Engine.Phase.Idle, "");
        Shot("setup_checking.png");
        Status(Engine.Phase.Paused, "Paused", who);
        form.ShowBanner(false, "Connected, but paused", "Untick Pause uploads in the tray menu to upload new matches.");
        Shot("setup_paused.png");
        Status(Engine.Phase.NoFolder, "", who);
        form.ShowBanner(false, "Replay folder not found", $"{folder} doesn't exist. Pick your BrawlhallaReplays folder in Settings.");
        Shot("setup_nofolder.png");
        Status(Engine.Phase.NeedsToken, "");
        form.ShowBanner(false, "Not connected yet", "Add your upload token in Settings, then press Save.");
        Shot("setup_notoken.png");
        Status(Engine.Phase.Idle, "", who);
        form.UpdateUploads("[10.02] Brawlhaven (3) (24 Dec 14:32)", new BackfillProgress(212, 20, 12, 2));
        Shot("setup_bulk.png");
        form.ShowUpdate("v9.9.9");
        Shot("setup_update.png");
        form.UpdateUploads("[10.02] Brawlhaven (3) (24 Dec 14:32)", null);
        form.Size = form.MinimumSize;
        Status(Engine.Phase.Idle, "", who, at: @"C:\Users\Someone\With A Very Long Folder Name\That Goes On\And On\And On\And On Again\BrawlhallaReplays");
        Shot("setup_long_small.png");
        Status(Engine.Phase.Idle, "", null, "Token rejected.");
        form.ShowBanner(false, "Not connected", "Token rejected. Check your token in Settings.");
        Shot("setup_error_small.png");
        form.ForceClose();
        return 0;
    }

    static int SelfTest(int seconds, bool backfill)
    {
        var cfg = Config.Load();
        var state = State.Load();
        using var engine = new Engine(() => cfg, state);
        var uploads = new List<string>();
        engine.Uploaded += m => uploads.Add($"{m.Filename} -> {m.Link}");
        engine.Start();
        if (backfill) engine.ScanFolder(backfill: true);
        Thread.Sleep(TimeSpan.FromSeconds(seconds));
        var result = new
        {
            seconds, status = engine.Status.ToString(), statusText = engine.StatusText, lastError = engine.LastError,
            uploadsThisRun = uploads, knownHashes = state.Uploaded.Count, baseline = state.Baseline.Count, pending = engine.PendingCount, backfill = engine.Backfill,
        };
        File.WriteAllText(Path.Combine(Config.Home, "selftest.json"), JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true }));
        Log.Write($"selftest done: {uploads.Count} uploads, status {engine.Status}");
        return uploads.Count > 0 || state.Uploaded.Count > 0 ? 0 : 2;
    }

    static int TestScout(string imagePath, string? selfName, string outPath)
    {
        using var bmp = new Bitmap(imagePath);
        var det = VsDetector.AnalyzeImageAsync(bmp, selfName).GetAwaiter().GetResult();

        List<ScoutPlayer>? live = null;
        string? apiError = null;
        var cfg = Config.Load();
        if (det.Opponents.Count > 0 && !string.IsNullOrWhiteSpace(cfg.Token))
        {
            try
            {
                var api = new Api(() => cfg);
                live = ScoutController.ScoutWithOcrFallbackAsync(api, det.Opponents, region: "EU", selfElo: 2410).GetAwaiter().GetResult();
                PortraitCache.PrefetchForPlayersAsync(live).GetAwaiter().GetResult();
            }
            catch (Exception ex)
            {
                apiError = ex.Message;
            }
        }

        var report = new
        {
            imagePath,
            dimensions = $"{bmp.Width}x{bmp.Height}",
            ocrAvailable = NameOcr.IsAvailable,
            det.IsLoadingScreen,
            det.Is2v2,
            det.HeaderText,
            det.Cards,
            det.Opponents,
            liveScout = live,
            portraitCacheCount = Directory.Exists(PortraitCache.CacheDir) ? Directory.GetFiles(PortraitCache.CacheDir, "*.png").Length : 0,
            apiError,
        };
        var json = JsonSerializer.Serialize(report, Config.Json);
        File.WriteAllText(outPath, json);
        return det.IsLoadingScreen && det.OpponentNames.Count > 0 ? 0 : 2;
    }

    static int TestPodium(string imagePath, string outPath)
    {
        using var bmp = new Bitmap(imagePath);
        var vp = WindowMonitor.Compute16x9Viewport(new Rectangle(0, 0, bmp.Width, bmp.Height));
        var pod = PodiumDetector.AnalyzeImageAsync(bmp).GetAwaiter().GetResult();

        var leftPctStart = Math.Round((pod.LeftWingBounds.Left - vp.Left) / (double)vp.Width * 100.0, 2);
        var leftPctEnd = Math.Round((pod.LeftWingBounds.Right - vp.Left) / (double)vp.Width * 100.0, 2);
        var rightPctStart = Math.Round((pod.RightWingBounds.Left - vp.Left) / (double)vp.Width * 100.0, 2);
        var rightPctEnd = Math.Round((pod.RightWingBounds.Right - vp.Left) / (double)vp.Width * 100.0, 2);
        var marginsSafe = leftPctStart >= 1.5 && leftPctEnd <= 26.0 && rightPctStart >= 74.0 && rightPctEnd <= 98.5;

        var report = new
        {
            imagePath,
            dimensions = $"{bmp.Width}x{bmp.Height}",
            ocrAvailable = NameOcr.IsAvailable,
            pod.IsPodiumScreen,
            pod.BannerText,
            pod.ActionBarText,
            pod.StatsCardText,
            statsCardMatched = PodiumDetector.MatchesStatsCard(pod.StatsCardText),
            pod.WinnerHeadline,
            leftWing = new { pod.LeftWingBounds.X, pod.LeftWingBounds.Y, pod.LeftWingBounds.Width, pod.LeftWingBounds.Height, pctX = $"{leftPctStart}%-{leftPctEnd}%" },
            rightWing = new { pod.RightWingBounds.X, pod.RightWingBounds.Y, pod.RightWingBounds.Width, pod.RightWingBounds.Height, pctX = $"{rightPctStart}%-{rightPctEnd}%" },
            centerClearZone = $"{leftPctEnd}%-{rightPctStart}%",
            marginsSafe,
        };
        File.WriteAllText(outPath, JsonSerializer.Serialize(report, Config.Json));
        return pod.IsPodiumScreen && marginsSafe ? 0 : 2;
    }

    static int TestLifecycle(string outPath)
    {
        ApplicationConfiguration.Initialize();
        var vp = new Rectangle(0, 0, 1920, 1080);
        var cfg = new Config { Token = "hsu_test", AutoScoutEnabled = true, PodiumOverlayEnabled = true };
        var api = new Api(() => cfg);

        using var scout = new ScoutController(() => cfg, api, () => ("GLouco", "EU", 2410), startTimer: false);
        using var podium = new PodiumOverlayForm();
        var podiumDetectedCount = 0;
        var podiumEndedCount = 0;
        var loadingEndedCount = 0;
        var sample2v2 = new List<ScoutPlayer>
        {
            new()
            {
                QueryName = "wave dash shine dair down b", Name = "wave dash shine dair down b", Found = true,
                Tier = "Valhallan", Region = "EU", Elo = 2380, PeakElo = 2460, Wins = 112, Losses = 64, Winrate = 63.6,
                CurrentLegend = "Teros", CurrentLegendIconUrl = "https://hallastats.app/legends/teros.png",
                Tags = ["ON MAIN", "CLIMBING"], AvgGrade = "A", AvgScore = 712,
                H2H = new ScoutH2H { Wins = 2, Losses = 1 },
                TopHabits = ["Spot-dodges out of hitstun 68%", "Attacks on landing 54%"],
            },
            new()
            {
                QueryName = "Quitus", Name = "Quitus", Found = true,
                Tier = "Diamond", Region = "EU", Elo = 2195, PeakElo = 2280, Wins = 89, Losses = 71, Winrate = 55.6,
                CurrentLegend = "Sidra", CurrentLegendIconUrl = "https://hallastats.app/legends/sidra.png",
                Tags = ["OFF-MAIN", "HIGH RISK"], AvgGrade = "B", AvgScore = 590,
                H2H = new ScoutH2H { Wins = 4, Losses = 2 },
                TopHabits = ["Jumps after hitstun 61%", "Dodges away out of hitstun 49%"],
            },
        };
        Task.Run(() => PortraitCache.PrefetchForPlayersAsync(sample2v2)).GetAwaiter().GetResult(); // off the UI thread: a portrait that isn't cached yet would deadlock

        scout.PodiumDetected += (r, h) =>
        {
            podiumDetectedCount++;
            podium.ShowForPodium(r, h, sample2v2, new SessionResult { SessionWins = 4, SessionLosses = 1, Streak = 3, AvgGrade = "A", AvgScore = 720, Elo = 2410 }, "Alt+T");
        };
        scout.PodiumEnded += () => { podiumEndedCount++; podium.Hide(); };
        scout.LoadingScreenEnded += () => loadingEndedCount++;

        var t0 = new DateTime(2026, 12, 21, 4, 0, 0, DateTimeKind.Utc);

        // 1) ReplayDetected triggers podium -> 10 missed polls during 8s grace MUST NOT hide it
        scout.NotifyReplaySaved(vp, t0);
        for (var i = 1; i <= 10; i++)
            scout.CheckPodiumState(false, vp, null, t0.AddMilliseconds(i * 700), forceHideForLoading: false);
        var stayedDuring8sGrace = scout.IsOnPodiumScreen && podium.IsVisible && podiumEndedCount == 0;

        // 2) Recap completes at t0+7.5s -> upgrades podium & grants fresh 25s readable window (until t0+32.5s)
        var tRecap = t0.AddSeconds(7.5);
        var sampleRecap = new RecapResult
        {
            Status = "done", MatchId = 13396, Won = true, Legend = "Diana", LegendIconUrl = "https://hallastats.app/legends/diana.png",
            Map = "Small Fortress of Wolves", Mode = "Ranked 2v2", Grade = "S", Score = 860,
            OpponentName = "wave dash shine dair down b & Quitus", OpponentLegend = "Teros",
            Badges = ["Neutral King", "Damage Leader", "KO Machine", "Unreadable"],
            Stats = new RecapStats { DamageDealt = 625, DamageTaken = 318, Accuracy = 44.9, NeutralWinPct = 63.6, DmgPerOpening = 20.0, Kos = 3, Falls = 1 },
            TopHabits = ["Aerial-heavy (73% airborne)", "Dodged after hitstun 56%", "Dodged away out of hitstun 44%"],
        };
        Task.Run(() => PortraitCache.PrefetchUrlsAsync([sampleRecap.LegendIconUrl])).GetAwaiter().GetResult();
        podium.UpdateRecap(sampleRecap);
        scout.ExtendPodiumReadableWindow(ScoutController.PodiumRecapExtension, tRecap);

        // Capture rendered 2v2 left & right podium wings for visual verification before hiding
        var outDir = Path.GetDirectoryName(outPath) ?? Config.Home;
        var (leftBmp, rightBmp) = podium.RenderWingsToBitmaps();
        if (leftBmp != null) { leftBmp.Save(Path.Combine(outDir, "podium_2v2_left.png"), System.Drawing.Imaging.ImageFormat.Png); leftBmp.Dispose(); }
        if (rightBmp != null) { rightBmp.Save(Path.Combine(outDir, "podium_2v2_right.png"), System.Drawing.Imaging.ImageFormat.Png); rightBmp.Dispose(); }

        var rightWingSafe = podium.RenderedOpponentCount == 2
            && podium.RightWingScreenBounds.Left >= (int)(vp.Width * 0.74)
            && podium.RightWingScreenBounds.Right <= (int)(vp.Width * 0.99);

        // Verify 25s readable extension holds through tRecap + 24s (never hides early)
        for (var i = 1; i <= 24; i++)
            scout.CheckPodiumState(false, vp, null, tRecap.AddSeconds(i), forceHideForLoading: false);
        var stayedDuring25sRecapExt = scout.IsOnPodiumScreen && podium.IsVisible && podiumEndedCount == 0;

        // 3) After 25s grace expires (tRecap + 25.5s), 3 consecutive misses MUST stay visible; 4th miss MUST hide
        var tAfter = tRecap.AddSeconds(25.5);
        scout.CheckPodiumState(false, vp, null, tAfter, false);
        scout.CheckPodiumState(false, vp, null, tAfter.AddMilliseconds(450), false);
        scout.CheckPodiumState(false, vp, null, tAfter.AddMilliseconds(900), false);
        var stayedAfter3Misses = scout.IsOnPodiumScreen && podium.IsVisible && podiumEndedCount == 0;
        scout.CheckPodiumState(false, vp, null, tAfter.AddMilliseconds(1350), false);
        var hidAfter4thMiss = !scout.IsOnPodiumScreen && !podium.IsVisible && podiumEndedCount == 1;

        // 4) New LOADING screen MUST hide podium immediately even during 25s extension / 8s grace window
        var tNew = tAfter.AddSeconds(5);
        scout.NotifyReplaySaved(vp, tNew);
        var reopenedOk = scout.IsOnPodiumScreen && podium.IsVisible;
        scout.CheckPodiumState(false, vp, null, tNew.AddSeconds(1), forceHideForLoading: true);
        var hidImmediatelyOnLoading = !scout.IsOnPodiumScreen && !podium.IsVisible && podiumEndedCount == 2;

        // 5) Loading-screen end hysteresis (2 consecutive misses) + ScoutCardForm 3s auto-hide
        scout.CheckLoadingState(true, tNew.AddSeconds(2));
        scout.CheckLoadingState(false, tNew.AddSeconds(2.45));
        var didNotEndOn1Miss = loadingEndedCount == 0;
        scout.CheckLoadingState(false, tNew.AddSeconds(2.90));
        var endedOn2ndMiss = loadingEndedCount == 1;

        var defaultAutoHideIs3 = cfg.ScoutAutoHideSeconds == 3;
        using var card = new ScoutCardForm();
        card.ShowOpponents([sample2v2[0]], vp, cfg.ScoutAutoHideSeconds, "Alt+T");
        var cardShown = card.Visible;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        card.ScheduleHideAfterLoading(cfg.ScoutAutoHideSeconds);
        while (card.Visible && sw.ElapsedMilliseconds < 4500)
        {
            Application.DoEvents();
            Thread.Sleep(30);
        }
        sw.Stop();
        var cardHidInAround3s = !card.Visible && sw.ElapsedMilliseconds >= 2600 && sw.ElapsedMilliseconds <= 3900;
        card.ForceClose();

        var allOk = stayedDuring8sGrace && stayedDuring25sRecapExt && rightWingSafe && stayedAfter3Misses && hidAfter4thMiss
            && reopenedOk && hidImmediatelyOnLoading && didNotEndOn1Miss && endedOn2ndMiss
            && defaultAutoHideIs3 && cardShown && cardHidInAround3s;

        var report = new
        {
            allOk,
            rendered2v2Opponents = podium.RenderedOpponentCount,
            rightWingBounds = $"{podium.RightWingScreenBounds.Left},{podium.RightWingScreenBounds.Top},{podium.RightWingScreenBounds.Width}x{podium.RightWingScreenBounds.Height}",
            rightWingSafe,
            stayedDuring8sGrace,
            stayedDuring25sRecapExt,
            stayedAfter3Misses,
            hidAfter4thMiss,
            reopenedOk,
            hidImmediatelyOnLoading,
            didNotEndOn1Miss,
            endedOn2ndMiss,
            defaultAutoHideIs3,
            cardShown,
            cardHideElapsedMs = sw.ElapsedMilliseconds,
            cardHidInAround3s,
        };
        File.WriteAllText(outPath, JsonSerializer.Serialize(report, Config.Json));
        return allOk ? 0 : 2;
    }

    static int TestLastMatchRich(string outDir)
    {
        ApplicationConfiguration.Initialize();
        Directory.CreateDirectory(outDir);

        var recap = new RecapResult
        {
            Status = "done", MatchId = 13535, Link = "/match/13535",
            Map = "Eternity's End", Mode = "Ranked 2v2",
            Legend = "Tezca", LegendIconUrl = "https://hallastats.app/legends/tezca.png",
            Won = true, Score = 613, Grade = "B",
            OpponentName = "ADIO | Itachi & Quitus", OpponentLegend = "Bödvar",
            OpponentLegendIconUrl = "https://hallastats.app/legends/bodvar.png",
            Badges = ["Clutch", "Neutral King", "Unreadable"],
            BestWeapon = "Battle Boots",
            Stats = new RecapStats { DamageDealt = 537, DamageTaken = 488, Accuracy = 45.5, NeutralWinPct = 55.1, DmgPerOpening = 19.9, Kos = 1, Falls = 2 },
            WeaponBreakdown =
            [
                new WeaponStat { Weapon = "Battle Boots", Damage = 342, Accuracy = 49.2, Kos = 1, IsBest = true },
                new WeaponStat { Weapon = "Gauntlets", Damage = 195, Accuracy = 40.4, Kos = 0 },
            ],
            DodgeDirections = new DodgeDirections { Spot = 34, In = 22, Away = 14, Up = 11, UpIn = 8, UpAway = 6, Down = 3, DownIn = 2, Total = 29 },
            TopHabits = ["Dodged after hitstun 52%", "Attacked on landing 42%", "Opened with boots dlight 40%"],
            Players =
            [
                new RecapPlayer
                {
                    Slot = 0, Name = "GLouco", Team = 1, IsSelf = true, Won = true,
                    Legend = "Tezca", LegendIconUrl = "https://hallastats.app/legends/tezca.png",
                    Score = 613, Grade = "B", Badges = ["Clutch", "Neutral King", "Unreadable"], BestWeapon = "Battle Boots",
                    Stats = new RecapStats { DamageDealt = 537, DamageTaken = 488, Accuracy = 45.5, NeutralWinPct = 55.1, DmgPerOpening = 19.9, Kos = 1, Falls = 2 },
                    WeaponBreakdown =
                    [
                        new WeaponStat { Weapon = "Battle Boots", Damage = 342, Accuracy = 49.2, Kos = 1, IsBest = true },
                        new WeaponStat { Weapon = "Gauntlets", Damage = 195, Accuracy = 40.4, Kos = 0 },
                    ],
                    DodgeDirections = new DodgeDirections { Spot = 34, In = 22, Away = 14, Up = 11, UpIn = 8, UpAway = 6, Down = 3, DownIn = 2, Total = 29 },
                    TopHabits = ["Dodged after hitstun 52%", "Attacked on landing 42%", "Opened with boots dlight 40%"],
                },
                new RecapPlayer
                {
                    Slot = 1, Name = "senju HSZBSQ", Team = 1, IsTeammate = true, Won = true,
                    Legend = "Kaya", LegendIconUrl = "https://hallastats.app/legends/kaya.png",
                    Score = 768, Grade = "A", Badges = ["Damage Leader", "KO Machine", "Clean Play"], BestWeapon = "Bow",
                    Stats = new RecapStats { DamageDealt = 648, DamageTaken = 412, Accuracy = 51.2, NeutralWinPct = 58.4, DmgPerOpening = 23.1, Kos = 4, Falls = 1 },
                    WeaponBreakdown =
                    [
                        new WeaponStat { Weapon = "Bow", Damage = 410, Accuracy = 54.5, Kos = 3, IsBest = true },
                        new WeaponStat { Weapon = "Spear", Damage = 238, Accuracy = 46.1, Kos = 1 },
                    ],
                    DodgeDirections = new DodgeDirections { Spot = 20, UpAway = 28, Away = 19, Up = 14, In = 9, DownAway = 6, Down = 4, Total = 25 },
                    TopHabits = ["Dodged up-away in hitstun 48%", "Jumped on landing 56%"],
                },
                new RecapPlayer
                {
                    Slot = 2, Name = "ADIO | Itachi", Team = 2, Won = false,
                    Legend = "Bödvar", LegendIconUrl = "https://hallastats.app/legends/bodvar.png",
                    Score = 442, Grade = "C", Badges = ["Neutral King"], BestWeapon = "Hammer",
                    Stats = new RecapStats { DamageDealt = 461, DamageTaken = 590, Accuracy = 38.4, NeutralWinPct = 44.2, DmgPerOpening = 17.8, Kos = 2, Falls = 3 },
                    WeaponBreakdown =
                    [
                        new WeaponStat { Weapon = "Hammer", Damage = 289, Accuracy = 41.0, Kos = 2, IsBest = true },
                        new WeaponStat { Weapon = "Sword", Damage = 172, Accuracy = 35.2, Kos = 0 },
                    ],
                    DodgeDirections = new DodgeDirections { Spot = 18, In = 31, UpIn = 18, Up = 13, Away = 10, Down = 10, Total = 32 },
                    TopHabits = ["Dodged inward in hitstun 62%", "Attacked after dodge 48%"],
                },
                new RecapPlayer
                {
                    Slot = 3, Name = "Quitus", Team = 2, Won = false,
                    Legend = "Wu Shang", LegendIconUrl = "https://hallastats.app/legends/wushang.png",
                    Score = 556, Grade = "B", Badges = ["Unreadable"], BestWeapon = "Spear",
                    Stats = new RecapStats { DamageDealt = 439, DamageTaken = 595, Accuracy = 43.1, NeutralWinPct = 46.9, DmgPerOpening = 18.4, Kos = 1, Falls = 2 },
                    WeaponBreakdown =
                    [
                        new WeaponStat { Weapon = "Spear", Damage = 264, Accuracy = 47.0, Kos = 1, IsBest = true },
                        new WeaponStat { Weapon = "Gauntlets", Damage = 175, Accuracy = 37.9, Kos = 0 },
                    ],
                    DodgeDirections = new DodgeDirections { Spot = 26, Down = 24, Away = 18, Up = 14, In = 10, UpAway = 8, Total = 27 },
                    TopHabits = ["Spot-dodged in hitstun 54%", "Jumped after hitstun 49%"],
                },
            ],
        };

        var urls = recap.Players.Select(p => p.LegendIconUrl).Append(recap.LegendIconUrl);
        PortraitCache.PrefetchUrlsAsync(urls).GetAwaiter().GetResult();

        var snap = new LastMatchSnapshot { Recap = recap, IsAnalysing = false, PendingMatchId = recap.MatchId, UpdatedAtUtc = DateTime.UtcNow };
        var cfg = new Config { Token = "hsu_test" };
        var api = new Api(() => cfg);
        using var scout = new ScoutController(() => cfg, api, () => ("GLouco", "EU", 2410), startTimer: false);

        using var panel = new TacticalHudForm.LastMatchBreakdownPanel(recap, 686);
        void SavePanel(string file)
        {
            using var bmp = new Bitmap(panel.Width, panel.Height);
            panel.DrawToBitmap(bmp, new Rectangle(0, 0, panel.Width, panel.Height));
            bmp.Save(Path.Combine(outDir, file), System.Drawing.Imaging.ImageFormat.Png);
        }

        // Player 0 (YOU - Tezca)
        SavePanel("rich_lastmatch_self.png");
        var hSelf = panel.Height;

        // Switch to Player 1 (Teammate - Kaya)
        panel.SelectPlayer(1);
        SavePanel("rich_lastmatch_teammate.png");
        var switchedTo1 = panel.SelectedPlayerIndex == 1;

        // Switch to Player 2 (Opponent - ADIO | Itachi)
        panel.SelectPlayer(2);
        SavePanel("rich_lastmatch_opp.png");
        var switchedTo2 = panel.SelectedPlayerIndex == 2;

        // Also render Left Podium Wing with Best Weapon pill
        using var podium = new PodiumOverlayForm();
        podium.ShowForPodium(new Rectangle(0, 0, 1920, 1080), "GLOUCO WINS!", [], new SessionResult { SessionWins = 4, SessionLosses = 1, Streak = 3, AvgGrade = "A", Elo = 2410 }, "Alt+T", recap);
        var (leftBmp, _) = podium.RenderWingsToBitmaps();
        if (leftBmp != null) { leftBmp.Save(Path.Combine(outDir, "rich_podium_left_bestwep.png"), System.Drawing.Imaging.ImageFormat.Png); leftBmp.Dispose(); }
        podium.Hide();

        var ok = switchedTo1 && switchedTo2 && hSelf > 300;
        File.WriteAllText(Path.Combine(outDir, "test-lastmatch-rich.json"), JsonSerializer.Serialize(new { ok, hSelf, switchedTo1, switchedTo2 }, Config.Json));
        return ok ? 0 : 2;
    }

    static int TestV3Visuals(string outDir)
    {
        ApplicationConfiguration.Initialize();
        Directory.CreateDirectory(outDir);

        var oppGold4 = new ScoutPlayer
        {
            QueryName = "cosmin0211", Name = "cosmin0211", Found = true,
            BrawlhallaId = 9990211, Tier = "Gold 4", Region = "EU",
            Elo = 1611, PeakElo = 1694, Wins = 48, Losses = 44, Winrate = 52.2, GamesPlayed = 92,
            CurrentLegend = "Teros", CurrentLegendIconUrl = "https://hallastats.app/legends/teros.png",
            OnMain = false,
            PredictedElo = new ScoutPredictedElo { WinGain = 2, LossDrop = 30 },
            Tags = ["OFF-MAIN", "HIGH RISK"],
            AvgGrade = "B", AvgScore = 584, AnalyzedMatches = 6,
            H2H = new ScoutH2H { Wins = 2, Losses = 0 },
            TopHabits = ["Spot-dodges in hitstun 58%", "Jumps on landing 64%"],
            TopLegends =
            [
                new ScoutLegend { Name = "Yumiko", Level = 42, Elo = 1640, Winrate = 56.1, IconUrl = "https://hallastats.app/legends/yumiko.png" },
                new ScoutLegend { Name = "Teros", Level = 14, Elo = 1588, Winrate = 48.5, IconUrl = "https://hallastats.app/legends/teros.png" },
                new ScoutLegend { Name = "Mordex", Level = 29, Elo = 1552, Winrate = 51.0, IconUrl = "https://hallastats.app/legends/mordex.png" },
            ],
        };

        var recap1v1 = new RecapResult
        {
            Status = "done", MatchId = 13541, Link = "/match/13541",
            Map = "Small Brawlhaven", Mode = "Ranked 1v1",
            Legend = "Diana", LegendIconUrl = "https://hallastats.app/legends/diana.png",
            Won = true, Score = 996, Grade = "S",
            OpponentName = "cosmin0211", OpponentLegend = "Teros",
            OpponentLegendIconUrl = "https://hallastats.app/legends/teros.png",
            Badges = ["Flawless", "Neutral King", "KO Machine"],
            BestWeapon = "Bow",
            Stats = new RecapStats { DamageDealt = 540, DamageTaken = 162, Accuracy = 54.8, NeutralWinPct = 71.4, DmgPerOpening = 26.2, Kos = 3, Falls = 0 },
            WeaponBreakdown =
            [
                new WeaponStat { Weapon = "Bow", Damage = 540, Accuracy = 54.8, Kos = 3, IsBest = true },
                new WeaponStat { Weapon = "Blasters", Damage = 0, Accuracy = 0.0, Kos = 0, IsBest = false },
            ],
            DodgeDirections = new DodgeDirections { Spot = 28, UpAway = 24, Away = 18, In = 12, Up = 9, Down = 5, UpIn = 4, Total = 22 },
            TopHabits = ["Won neutral with bow dlight 68%", "Spot-dodged out of hitstun 45%", "Clean edgeguard punish 80%"],
            Players =
            [
                new RecapPlayer
                {
                    Slot = 0, Name = "GLouco", Team = 1, IsSelf = true, Won = true,
                    Legend = "Diana", LegendIconUrl = "https://hallastats.app/legends/diana.png",
                    Score = 996, Grade = "S", Badges = ["Flawless", "Neutral King", "KO Machine"], BestWeapon = "Bow",
                    Stats = new RecapStats { DamageDealt = 540, DamageTaken = 162, Accuracy = 54.8, NeutralWinPct = 71.4, DmgPerOpening = 26.2, Kos = 3, Falls = 0 },
                    WeaponBreakdown =
                    [
                        new WeaponStat { Weapon = "Bow", Damage = 540, Accuracy = 54.8, Kos = 3, IsBest = true },
                        new WeaponStat { Weapon = "Blasters", Damage = 0, Accuracy = 0.0, Kos = 0, IsBest = false },
                    ],
                    DodgeDirections = new DodgeDirections { Spot = 28, UpAway = 24, Away = 18, In = 12, Up = 9, Down = 5, UpIn = 4, Total = 22 },
                    TopHabits = ["Won neutral with bow dlight 68%", "Spot-dodged out of hitstun 45%", "Clean edgeguard punish 80%"],
                },
                new RecapPlayer
                {
                    Slot = 1, Name = "cosmin0211", Team = 2, Won = false,
                    Legend = "Teros", LegendIconUrl = "https://hallastats.app/legends/teros.png",
                    Score = 248, Grade = "D", Badges = [], BestWeapon = "Axe",
                    Stats = new RecapStats { DamageDealt = 162, DamageTaken = 540, Accuracy = 29.1, NeutralWinPct = 28.6, DmgPerOpening = 14.5, Kos = 0, Falls = 3 },
                    WeaponBreakdown =
                    [
                        new WeaponStat { Weapon = "Axe", Damage = 114, Accuracy = 31.2, Kos = 0, IsBest = true },
                        new WeaponStat { Weapon = "Hammer", Damage = 48, Accuracy = 24.0, Kos = 0 },
                    ],
                    DodgeDirections = new DodgeDirections { Spot = 58, In = 20, Up = 12, Away = 10, Total = 19 },
                    TopHabits = ["Spot-dodged in hitstun 58%", "Jumped on landing 64%"],
                },
            ],
        };

        PortraitCache.PrefetchForPlayersAsync([oppGold4]).GetAwaiter().GetResult();
        PortraitCache.PrefetchUrlsAsync([recap1v1.LegendIconUrl, recap1v1.OpponentLegendIconUrl]).GetAwaiter().GetResult();

        // 1 & 2) Floating MATCH BREAKDOWN + OPPONENT RECAP (Gold 4) toasts
        using var podium = new PodiumOverlayForm();
        podium.ShowForPodium(
            new Rectangle(0, 0, 1920, 1080),
            "GLOUCO WINS!",
            [oppGold4],
            new SessionResult { SessionWins = 6, SessionLosses = 1, Streak = 4, AvgGrade = "A", Elo = 2062 },
            "Alt+T",
            recap1v1);
        var (leftBmp, rightBmp) = podium.RenderWingsToBitmaps();
        if (leftBmp != null) { leftBmp.Save(Path.Combine(outDir, "v3_podium_left_s996.png"), System.Drawing.Imaging.ImageFormat.Png); leftBmp.Dispose(); }
        if (rightBmp != null) { rightBmp.Save(Path.Combine(outDir, "v3_podium_right_gold4.png"), System.Drawing.Imaging.ImageFormat.Png); rightBmp.Dispose(); }
        podium.Hide();

        // 3, 4 & 5) Full TacticalHudForm: LIVE MATCH (normal + shorter 700x320) & LAST MATCH (with 0-dmg Blasters)
        var cfg = new Config { Token = "hsu_test" };
        var api = new Api(() => cfg);
        using var scout = new ScoutController(() => cfg, api, () => ("GLouco", "EU", 2062), startTimer: false);
        var snap = new LastMatchSnapshot { Recap = recap1v1, Opponents = [oppGold4], IsAnalysing = false, PendingMatchId = recap1v1.MatchId, UpdatedAtUtc = DateTime.UtcNow };
        using var hud = new TacticalHudForm(() => cfg, api, scout, () => snap, _ => { }, () => { }, () => { });

        hud.Show();
        hud.ShowPlayersForTest([oppGold4], "Last scouted 0m ago (1v1)");
        hud.RefreshLastMatch();

        void SaveForm(string file)
        {
            Application.DoEvents();
            Thread.Sleep(60);
            Application.DoEvents();
            using var bmp = new Bitmap(hud.Width, hud.Height);
            hud.DrawToBitmap(bmp, new Rectangle(0, 0, hud.Width, hud.Height));
            bmp.Save(Path.Combine(outDir, file), System.Drawing.Imaging.ImageFormat.Png);
        }

        SaveForm("v3_hud_live_normal.png");
        var liveNormalSize = $"{hud.Width}x{hud.Height}";

        // Resize shorter to test responsive scrolling without slicing legend cards
        hud.Size = new Size(700, 320);
        SaveForm("v3_hud_live_short.png");
        var liveShortSize = $"{hud.Width}x{hud.Height}";

        // Restore normal height and switch to LAST MATCH tab
        hud.Size = new Size(720, 620);
        hud.SelectTabForTest(1);
        hud.RefreshLastMatch();
        SaveForm("v3_hud_last_full.png");
        var lastFullSize = $"{hud.Width}x{hud.Height}";

        // Verify tier & weapon icon loaders return real bitmaps
        var gold4IconOk = AssetIcons.GetTierIcon("Gold 4") != null;
        var bowIconOk = AssetIcons.GetWeaponIcon("Bow") != null;
        var blastersIconOk = AssetIcons.GetWeaponIcon("Blasters") != null;
        var bootsIconOk = AssetIcons.GetWeaponIcon("Battle Boots") != null;
        var wv2Count = System.Diagnostics.Process.GetProcessesByName("msedgewebview2").Length;

        hud.ForceClose();

        var report = new
        {
            ok = gold4IconOk && bowIconOk && blastersIconOk && bootsIconOk,
            gold4IconOk,
            bowIconOk,
            blastersIconOk,
            bootsIconOk,
            liveNormalSize,
            liveShortSize,
            lastFullSize,
            wv2Count,
        };
        File.WriteAllText(Path.Combine(outDir, "test-v3-visuals.json"), JsonSerializer.Serialize(report, Config.Json));
        return report.ok ? 0 : 2;
    }
}

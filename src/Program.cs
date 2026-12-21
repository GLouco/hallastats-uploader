using System.Text.Json;
using HallaStatsUploader.Scout;
using Microsoft.Toolkit.Uwp.Notifications;

namespace HallaStatsUploader;

static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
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

        // --selftest <seconds>: no UI. Runs the watcher + uploader with the saved config for that long, then writes
        // selftest.json next to the config and exits (exit code 0 = at least one upload or duplicate handled, 2 = none).
        var st = Array.IndexOf(args, "--selftest");
        if (st >= 0) return SelfTest(args.Length > st + 1 && int.TryParse(args[st + 1], out var s) ? s : 20);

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

    static int SelfTest(int seconds)
    {
        var cfg = Config.Load();
        var state = State.Load();
        using var engine = new Engine(() => cfg, state);
        var uploads = new List<string>();
        engine.Uploaded += m => uploads.Add($"{m.Filename} -> {m.Link}");
        engine.Start();
        Thread.Sleep(TimeSpan.FromSeconds(seconds));
        var result = new
        {
            seconds, status = engine.Status.ToString(), statusText = engine.StatusText, lastError = engine.LastError,
            uploadsThisRun = uploads, knownHashes = state.Uploaded.Count, baseline = state.Baseline.Count, pending = engine.PendingCount,
        };
        File.WriteAllText(Path.Combine(Config.Home, "selftest.json"), JsonSerializer.Serialize(result, Config.Json));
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
        scout.PodiumDetected += (r, h) =>
        {
            podiumDetectedCount++;
            podium.ShowForPodium(r, h, [new ScoutPlayer { QueryName = "Napal", Name = "Napal", Found = true, Elo = 2320, Tier = "Valhallan" }], null, "Alt+T");
        };
        scout.PodiumEnded += () => { podiumEndedCount++; podium.Hide(); };
        scout.LoadingScreenEnded += () => loadingEndedCount++;

        var t0 = new DateTime(2026, 12, 21, 4, 0, 0, DateTimeKind.Utc);

        // 1) ReplayDetected triggers podium -> 10 missed polls during 8s grace MUST NOT hide it
        scout.NotifyReplaySaved(vp, t0);
        for (var i = 1; i <= 10; i++)
            scout.CheckPodiumState(false, vp, null, t0.AddMilliseconds(i * 700), forceHideForLoading: false);
        var stayedDuring8sGrace = scout.IsOnPodiumScreen && podium.IsVisible && podiumEndedCount == 0;

        // 2) Recap completes at t0+7.5s -> upgrades podium & grants fresh 10s readable window (until t0+17.5s)
        var tRecap = t0.AddSeconds(7.5);
        podium.UpdateRecap(new RecapResult
        {
            Status = "done", MatchId = 13396, Won = true, Legend = "Diana", Grade = "S", Score = 860,
            OpponentName = "Napal", OpponentLegend = "Bödvar",
            Badges = ["Neutral King", "KO Machine"],
            Stats = new RecapStats { DamageDealt = 625, DamageTaken = 318, Accuracy = 44.9, NeutralWinPct = 63.6, DmgPerOpening = 20.0, Kos = 3, Falls = 1 },
            TopHabits = ["Aerial-heavy (73% airborne)", "Dodged after hitstun 56%"],
        });
        scout.ExtendPodiumReadableWindow(ScoutController.PodiumRecapExtension, tRecap);
        for (var i = 1; i <= 12; i++)
            scout.CheckPodiumState(false, vp, null, tRecap.AddMilliseconds(i * 750), forceHideForLoading: false);
        var stayedDuring10sRecapExt = scout.IsOnPodiumScreen && podium.IsVisible && podiumEndedCount == 0;

        // 3) After grace expires (tRecap + 10.5s), 3 consecutive misses MUST stay visible; 4th miss MUST hide
        var tAfter = tRecap.AddSeconds(10.5);
        scout.CheckPodiumState(false, vp, null, tAfter, false);
        scout.CheckPodiumState(false, vp, null, tAfter.AddMilliseconds(450), false);
        scout.CheckPodiumState(false, vp, null, tAfter.AddMilliseconds(900), false);
        var stayedAfter3Misses = scout.IsOnPodiumScreen && podium.IsVisible && podiumEndedCount == 0;
        scout.CheckPodiumState(false, vp, null, tAfter.AddMilliseconds(1350), false);
        var hidAfter4thMiss = !scout.IsOnPodiumScreen && !podium.IsVisible && podiumEndedCount == 1;

        // 4) New LOADING screen MUST hide podium immediately even during 8s grace window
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
        card.ShowOpponents([new ScoutPlayer { QueryName = "Napal", Name = "Napal", Found = true, Elo = 2320, Tier = "Valhallan" }], vp, cfg.ScoutAutoHideSeconds, "Alt+T");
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

        var allOk = stayedDuring8sGrace && stayedDuring10sRecapExt && stayedAfter3Misses && hidAfter4thMiss
            && reopenedOk && hidImmediatelyOnLoading && didNotEndOn1Miss && endedOn2ndMiss
            && defaultAutoHideIs3 && cardShown && cardHidInAround3s;

        var report = new
        {
            allOk,
            stayedDuring8sGrace,
            stayedDuring10sRecapExt,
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
            podiumDetectedCount,
            podiumEndedCount,
            loadingEndedCount,
        };
        File.WriteAllText(outPath, JsonSerializer.Serialize(report, Config.Json));
        return allOk ? 0 : 2;
    }
}

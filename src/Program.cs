using System.Text.Json;
using HallaStatsUploader.Scout;
using Microsoft.Toolkit.Uwp.Notifications;

namespace HallaStatsUploader;

static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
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
            pod.WinnerHeadline,
            leftWing = new { pod.LeftWingBounds.X, pod.LeftWingBounds.Y, pod.LeftWingBounds.Width, pod.LeftWingBounds.Height, pctX = $"{leftPctStart}%-{leftPctEnd}%" },
            rightWing = new { pod.RightWingBounds.X, pod.RightWingBounds.Y, pod.RightWingBounds.Width, pod.RightWingBounds.Height, pctX = $"{rightPctStart}%-{rightPctEnd}%" },
            centerClearZone = $"{leftPctEnd}%-{rightPctStart}%",
            marginsSafe,
        };
        File.WriteAllText(outPath, JsonSerializer.Serialize(report, Config.Json));
        return pod.IsPodiumScreen && marginsSafe ? 0 : 2;
    }
}

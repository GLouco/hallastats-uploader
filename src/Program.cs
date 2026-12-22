using System.Text.Json;

namespace HallaStatsUploader;

static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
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
        if (!first) return 0; // already running in the tray
        ApplicationConfiguration.Initialize();
        Application.Run(new TrayApp(minimized: args.Contains("--minimized"), portable: Installer.IsPortable(args)));
        return 0;
    }

    static int SelfTest(int seconds)
    {
        var cfg = Config.Load();
        var state = State.Load();
        using var engine = new Engine(() => cfg, state);
        var uploads = new List<string>();
        engine.Uploaded += (name, link) => uploads.Add($"{name} -> {link}");
        engine.Start();
        Thread.Sleep(TimeSpan.FromSeconds(seconds));
        var result = new
        {
            seconds, status = engine.Status.ToString(), statusText = engine.StatusText, lastError = engine.LastError,
            uploadsThisRun = uploads, knownHashes = state.Uploaded.Count, baseline = state.Baseline.Count, pending = engine.PendingCount,
        };
        File.WriteAllText(Path.Combine(Config.Home, "selftest.json"), JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true }));
        Log.Write($"selftest done: {uploads.Count} uploads, status {engine.Status}");
        return uploads.Count > 0 || state.Uploaded.Count > 0 ? 0 : 2;
    }
}

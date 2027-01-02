using HallaStatsUploader;

if (args.Contains("--help") || args.Contains("-h"))
{
    Console.WriteLine($"""
        HallaStats Replay Uploader {Api.Version}
          (no options)          open the window and keep running in the background
          --minimized           start in the background without the window
          --headless            no window at all; uses the saved settings, prints what it does (Ctrl+C to stop)
          --selftest [seconds]  like --headless, for a limited time (default 20)
        Settings: {Config.Home}
        """);
    return 0;
}
var test = Array.IndexOf(args, "--selftest");
if (test >= 0) return Headless(TimeSpan.FromSeconds(args.Length > test + 1 && int.TryParse(args[test + 1], out var s) ? s : 20));
if (args.Contains("--headless")) return Headless(Timeout.InfiniteTimeSpan);

try { return new App(args.Contains("--minimized")).Run(); }
catch (DllNotFoundException e)
{
    Console.Error.WriteLine($"GTK 3 is needed for the window (package libgtk-3-0 or gtk3), or use --headless.\n{e.Message}");
    return 1;
}

static int Headless(TimeSpan time)
{
    var cfg = Config.Load();
    var state = State.Load();
    using var engine = new Engine(() => cfg, state);
    engine.Changed += () => Console.WriteLine($"{engine.Status}: {engine.StatusText}");
    engine.Uploaded += (name, link) => Console.WriteLine($"uploaded {name} -> {link}");
    Console.WriteLine($"replay folder: {cfg.ReplayFolder}");
    engine.Start();
    Thread.Sleep(time);
    return engine.SessionUploads > 0 || state.Uploaded.Count > 0 ? 0 : 2;
}

using System.Collections.Concurrent;
using System.Security.Cryptography;

namespace HallaStatsUploader;

public sealed record UploadedMatch(string Filename, long? MatchId, string? Link, bool Queued, bool Duplicate);

/// <summary>
/// Watches the replay folder and uploads new .replay files.
/// EAC-safe by design: it only lists and reads files in the replay folder with ordinary file APIs. It never looks at,
/// opens, hooks or reads the memory of Brawlhalla.exe (or any other process).
///
/// A file is uploaded once it's "settled": same size and modified time for SettleTime, and it can be opened with
/// no other writer (the game has closed it). Then: SHA-256 → skip if already in uploaded-hashes.json → preflight
/// (the site says duplicate, or gives a presigned PUT) → PUT the bytes → complete.
/// </summary>
public sealed class Engine : IDisposable
{
    public static readonly TimeSpan SettleTime = TimeSpan.FromSeconds(3);
    const long MaxBytes = 1024 * 1024;
    const int Batch = 20;

    public enum Phase { Idle, Uploading, Paused, NeedsToken, NoFolder, Error }

    readonly Func<Config> _config;
    readonly State _state;
    readonly Api _api;
    readonly ConcurrentDictionary<string, DateTime> _pending = new(StringComparer.OrdinalIgnoreCase);
    readonly SemaphoreSlim _run = new(1, 1);
    FileSystemWatcher? _watcher;
    System.Threading.Timer? _tick;
    int _consecutiveErrors;
    DateTime _backoffUntil = DateTime.MinValue;

    public Phase Status { get; private set; } = Phase.Idle;
    public string StatusText { get; private set; } = "Starting…";
    public string? LastError { get; private set; }
    public int SessionUploads { get; private set; }

    /// <summary>Fired after each successful upload (includes matchId and queued flag for post-match recap polling).</summary>
    public event Action<UploadedMatch>? Uploaded;
    /// <summary>Fired immediately when a brand-new .replay file is first detected in the replay folder (e.g. match end).</summary>
    public event Action<string>? ReplayDetected;
    public event Action? Changed;

    public Engine(Func<Config> config, State state)
    {
        _config = config;
        _state = state;
        _api = new Api(config);
    }

    public Api Api => _api;
    public State State => _state;

    public void Start()
    {
        Rewatch();
        _tick = new System.Threading.Timer(_ => _ = Pump(), null, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));
        _ = Task.Run(() => ScanFolder(backfill: false));
    }

    /// <summary>(Re)creates the folder watcher after a settings change.</summary>
    public void Rewatch()
    {
        _watcher?.Dispose();
        _watcher = null;
        var dir = _config().ReplayFolder;
        if (!Directory.Exists(dir)) { Set(Phase.NoFolder, $"Replay folder not found: {dir}"); return; }
        EnsureBaseline(dir);
        var w = new FileSystemWatcher(dir, "*.replay") { NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size, IncludeSubdirectories = false, InternalBufferSize = 64 * 1024 };
        w.Created += (_, e) => Touch(e.FullPath);
        w.Changed += (_, e) => Touch(e.FullPath);
        w.Renamed += (_, e) => Touch(e.FullPath);
        w.Error += (_, e) => { Log.Write($"watcher error: {e.GetException().Message}; rescanning"); _ = Task.Run(() => ScanFolder(false)); };
        w.EnableRaisingEvents = true;
        _watcher = w;
        Refresh();
    }

    /// <summary>First run: every replay already in the folder is recorded and never auto-uploaded (Backfill uploads them).</summary>
    void EnsureBaseline(string dir)
    {
        var c = _config();
        if (c.BaselineDone) return;
        int n = 0;
        foreach (var f in new DirectoryInfo(dir).EnumerateFiles("*.replay")) { _state.Baseline.Add(State.FileKey(f)); n++; }
        _state.Save();
        c.BaselineDone = true;
        c.Save();
        Log.Write($"baseline: {n} existing replays recorded (not uploaded)");
    }

    void Touch(string path)
    {
        if (!path.EndsWith(".replay", StringComparison.OrdinalIgnoreCase)) return;
        var isNew = !_pending.ContainsKey(path);
        _pending[path] = DateTime.UtcNow;
        if (isNew && _config().BaselineDone)
        {
            try { ReplayDetected?.Invoke(path); } catch { }
        }
    }

    /// <summary>Queues files the watcher may have missed. backfill: also files from before setup.</summary>
    public int ScanFolder(bool backfill)
    {
        var dir = _config().ReplayFolder;
        if (!Directory.Exists(dir)) return 0;
        int n = 0;
        foreach (var f in new DirectoryInfo(dir).EnumerateFiles("*.replay"))
        {
            if (!backfill && _state.Baseline.Contains(State.FileKey(f))) continue;
            if (_pending.TryAdd(f.FullName, DateTime.UtcNow)) n++;
        }
        Log.Write($"scan ({(backfill ? "backfill" : "new only")}): {n} files queued");
        return n;
    }

    /// <summary>The newest replay in the folder, even one from before setup.</summary>
    public string? QueueLatest()
    {
        var dir = _config().ReplayFolder;
        if (!Directory.Exists(dir)) return null;
        var f = new DirectoryInfo(dir).EnumerateFiles("*.replay").OrderByDescending(x => x.LastWriteTimeUtc).FirstOrDefault();
        if (f == null) return null;
        _pending[f.FullName] = DateTime.MinValue;
        return f.Name;
    }

    /// <summary>Once a second: takes settled files from the queue and uploads them in batches.</summary>
    async Task Pump()
    {
        if (!await _run.WaitAsync(0)) return;
        try
        {
            var c = _config();
            if (c.Paused) { Set(Phase.Paused, "Paused"); return; }
            if (string.IsNullOrWhiteSpace(c.Token)) { Set(Phase.NeedsToken, "Paste your upload token in Settings"); return; }
            if (!Directory.Exists(c.ReplayFolder)) { Set(Phase.NoFolder, $"Replay folder not found: {c.ReplayFolder}"); return; }
            if (DateTime.UtcNow < _backoffUntil) return;
            if (_pending.IsEmpty) { if (Status != Phase.Error) Set(Phase.Idle, "Watching for new replays"); return; }

            var ready = new List<(FileInfo f, byte[] bytes, string sha)>();
            foreach (var (path, seen) in _pending.ToArray())
            {
                if (ready.Count >= Batch) break;
                var f = new FileInfo(path);
                if (!f.Exists) { _pending.TryRemove(path, out _); continue; }
                // still being written? (changed in the last few seconds)
                if (DateTime.UtcNow - f.LastWriteTimeUtc < SettleTime || DateTime.UtcNow - seen < SettleTime && seen != DateTime.MinValue) continue;
                if (f.Length == 0 || f.Length > MaxBytes) { _pending.TryRemove(path, out _); Log.Write($"skip {f.Name}: size {f.Length}"); continue; }
                byte[] bytes;
                try
                {
                    // FileShare.Read: fails while any other process still has it open for writing
                    using var s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
                    bytes = new byte[s.Length];
                    s.ReadExactly(bytes);
                }
                catch (IOException) { continue; } // still locked by the game: try again next second
                catch (UnauthorizedAccessException) { _pending.TryRemove(path, out _); continue; }
                f.Refresh();
                if (f.Length != bytes.Length) continue;
                var sha = Convert.ToHexStringLower(SHA256.HashData(bytes));
                if (_state.Uploaded.Contains(sha)) { _pending.TryRemove(path, out _); continue; }
                ready.Add((f, bytes, sha));
            }
            if (ready.Count == 0) return;
            await Upload(ready);
            _consecutiveErrors = 0;
        }
        catch (ApiException e) when (e.Unauthorized)
        {
            Fail("Token rejected: make a new one on your account page and paste it in Settings", TimeSpan.FromMinutes(5));
        }
        catch (Exception e)
        {
            _consecutiveErrors++;
            var wait = TimeSpan.FromSeconds(Math.Min(300, 5 * Math.Pow(2, Math.Min(6, _consecutiveErrors))));
            Fail($"Upload problem: {e.Message} (retrying in {wait.TotalSeconds:0}s)", wait);
        }
        finally { _run.Release(); }
    }

    async Task Upload(List<(FileInfo f, byte[] bytes, string sha)> ready)
    {
        Set(Phase.Uploading, ready.Count == 1 ? $"Uploading {ready[0].f.Name}" : $"Uploading {ready.Count} replays");
        var metas = ready.Select(r => new FileMeta(r.sha, r.f.Name, r.bytes.Length, new DateTimeOffset(r.f.LastWriteTimeUtc).ToUnixTimeMilliseconds())).ToList();
        var pre = await _api.Preflight(metas);
        foreach (var sha in pre.Duplicates) MarkDone(ready.First(r => r.sha == sha).f.FullName, sha, counted: false);
        foreach (var rj in pre.Rejected)
        {
            var r = ready.FirstOrDefault(x => x.sha == rj.Sha256);
            if (r.f != null) { _pending.TryRemove(r.f.FullName, out _); Log.Write($"rejected {r.f.Name}: {rj.Reason}"); }
        }
        foreach (var u in pre.Uploads)
        {
            var r = ready.First(x => x.sha == u.Sha256);
            await _api.Put(u, r.bytes);
            var done = await _api.Complete(u.Sha256, u.R2Key, r.f.Name);
            if (!done.Ok) { _pending.TryRemove(r.f.FullName, out _); Log.Write($"site refused {r.f.Name}: {done.Error}"); continue; }
            MarkDone(r.f.FullName, u.Sha256, counted: true);
            Log.Write($"uploaded {r.f.Name} → {(done.Link ?? "(no link)")} queued={done.Queued} duplicate={done.Duplicate}");
            Uploaded?.Invoke(new UploadedMatch(r.f.Name, done.MatchId, done.Link, done.Queued, done.Duplicate));
        }
        _state.Save();
        Set(Phase.Idle, "Watching for new replays");
    }

    void MarkDone(string path, string sha, bool counted)
    {
        _pending.TryRemove(path, out _);
        _state.Uploaded.Add(sha);
        if (!counted) return;
        _state.UploadedCount++;
        _state.LastUploadUtc = DateTime.UtcNow;
        SessionUploads++;
    }

    void Fail(string msg, TimeSpan wait)
    {
        LastError = msg;
        _backoffUntil = DateTime.UtcNow + wait;
        Log.Write(msg);
        Set(Phase.Error, msg);
    }

    void Set(Phase p, string text)
    {
        if (p == Status && text == StatusText) return;
        if (p != Phase.Error) LastError = null;
        Status = p;
        StatusText = text;
        Changed?.Invoke();
    }

    public void Refresh() { _backoffUntil = DateTime.MinValue; Set(Phase.Idle, "Watching for new replays"); }

    public int PendingCount => _pending.Count;

    public void Dispose()
    {
        _tick?.Dispose();
        _watcher?.Dispose();
    }
}

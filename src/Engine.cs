using System.Collections.Concurrent;
using System.Security.Cryptography;

namespace HallaStatsUploader;

/// <summary>Backfill: an older replay from "Upload existing replays", not a match that was just played.</summary>
public sealed record UploadedMatch(string Filename, long? MatchId, string? Link, bool Queued, bool Duplicate, bool Backfill = false);

/// <summary>Counter for "Upload existing replays". Already = on HallaStats before; Skipped = unreadable or refused.</summary>
public sealed record BackfillProgress(int Total, int Uploaded, int Already, int Skipped)
{
    public int Done => Uploaded + Already + Skipped;
    public bool Running => Done < Total;
}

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
    const int BackfillBatch = 5;

    public enum Phase { Idle, Uploading, Paused, NeedsToken, NoFolder, Error }

    readonly Func<Config> _config;
    readonly State _state;
    readonly Api _api;
    readonly ConcurrentDictionary<string, DateTime> _pending = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Older replays still to do → their place in line (newest first). New matches always go before them.</summary>
    readonly ConcurrentDictionary<string, int> _backfill = new(StringComparer.OrdinalIgnoreCase);
    readonly object _backfillGate = new();
    readonly SemaphoreSlim _run = new(1, 1);
    readonly object _watchGate = new();
    FileSystemWatcher? _watcher;
    /// <summary>Since when the replay folder has been missing. Replays written after that are new matches, not old ones.</summary>
    DateTime? _missingSince;
    System.Threading.Timer? _tick;
    int _consecutiveErrors;
    DateTime _backoffUntil = DateTime.MinValue;

    public const string TokenRejected = "Token rejected";
    /// <summary>True while Windows is reporting new files in the replay folder to us.</summary>
    public bool IsWatching => _watcher is { EnableRaisingEvents: true };

    public Phase Status { get; private set; } = Phase.Idle;
    public string StatusText { get; private set; } = "Starting…";
    public string? LastError { get; private set; }
    public int SessionUploads { get; private set; }
    /// <summary>The running (or last finished) "Upload existing replays" run; null if there was none since start-up.</summary>
    public BackfillProgress? Backfill { get; private set; }

    /// <summary>Fired after each successful upload (includes matchId and queued flag for post-match recap polling).</summary>
    public event Action<UploadedMatch>? Uploaded;
    /// <summary>Fired immediately when a brand-new .replay file is first detected in the replay folder (e.g. match end).</summary>
    public event Action<string>? ReplayDetected;
    public event Action? Changed;
    /// <summary>Fired once when an "Upload existing replays" run has handled every file.</summary>
    public event Action<BackfillProgress>? BackfillFinished;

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
        try { lock (_watchGate) Watch(_config().ReplayFolder); }
        catch (Exception e) { DropWatcher(); Fail($"Can't watch the replay folder: {e.Message}", TimeSpan.FromSeconds(10)); return; }
        Refresh();
    }

    void DropWatcher()
    {
        lock (_watchGate) { _watcher?.Dispose(); _watcher = null; }
    }

    void Watch(string dir)
    {
        DropWatcher();
        if (!Directory.Exists(dir)) return;
        EnsureBaseline(dir);
        _missingSince = null;
        var w = new FileSystemWatcher(dir, "*.replay") { NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size, IncludeSubdirectories = false, InternalBufferSize = 64 * 1024 };
        w.Created += (_, e) => Touch(e.FullPath);
        w.Changed += (_, e) => Touch(e.FullPath);
        w.Renamed += (_, e) => Touch(e.FullPath);
        w.Error += (_, e) => { Log.Write($"watcher error: {e.GetException().Message}; rescanning"); if (e.GetException() is not InternalBufferOverflowException) DropWatcher(); _ = Task.Run(() => ScanFolder(false)); };
        w.EnableRaisingEvents = true;
        _watcher = w;
    }

    /// <summary>First run: every replay already in the folder is recorded and never auto-uploaded (Backfill uploads them).</summary>
    void EnsureBaseline(string dir)
    {
        var c = _config();
        if (c.BaselineDone) return;
        int n = 0;
        foreach (var f in new DirectoryInfo(dir).EnumerateFiles("*.replay").Where(f => _missingSince == null || f.LastWriteTimeUtc < _missingSince)) { _state.Baseline.Add(State.FileKey(f)); n++; }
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
    public int ScanFolder(bool backfill, string? folder = null)
    {
        var dir = folder ?? _config().ReplayFolder;
        if (!Directory.Exists(dir)) return 0;
        int n = 0;
        var files = new DirectoryInfo(dir).EnumerateFiles("*.replay");
        if (backfill) n = QueueBackfill(files);
        else foreach (var f in files)
        {
            if (_state.Baseline.Contains(State.FileKey(f))) continue;
            if (_pending.TryAdd(f.FullName, DateTime.UtcNow)) n++;
        }
        Log.Write($"scan ({(backfill ? "backfill" : "new only")}): {n} files queued");
        return n;
    }

    int QueueBackfill(IEnumerable<FileInfo> files)
    {
        int n = 0;
        lock (_backfillGate)
        {
            var before = Backfill is { Running: true } b ? b : new BackfillProgress(0, 0, 0, 0);
            foreach (var f in files.OrderByDescending(x => x.LastWriteTimeUtc))
            {
                if (_pending.ContainsKey(f.FullName)) continue;
                _backfill[f.FullName] = before.Total + n;
                if (_pending.TryAdd(f.FullName, DateTime.MinValue)) n++;
                else _backfill.TryRemove(f.FullName, out _); // the watcher queued it first: it's a new match
            }
            if (n > 0) Backfill = before with { Total = before.Total + n };
        }
        if (n > 0) Changed?.Invoke();
        return n;
    }

    /// <summary>Drops the older replays still waiting. The few already being sent finish.</summary>
    public void StopBackfill()
    {
        lock (_backfillGate)
        {
            foreach (var path in _backfill.Keys) { _backfill.TryRemove(path, out _); _pending.TryRemove(path, out _); }
            if (Backfill is { Running: true } b) Backfill = b with { Total = b.Done };
        }
        Log.Write("existing replays: stopped");
        Changed?.Invoke();
    }

    enum Outcome { Uploaded, Already, Skipped }

    /// <summary>Takes a file off the queue for good and counts it if it belongs to an "Upload existing replays" run.</summary>
    void Settle(string path, Outcome outcome)
    {
        _pending.TryRemove(path, out _);
        BackfillProgress? finished = null;
        lock (_backfillGate)
        {
            if (!_backfill.TryRemove(path, out _) || Backfill is not { } b) return;
            Backfill = outcome switch
            {
                Outcome.Uploaded => b with { Uploaded = b.Uploaded + 1 },
                Outcome.Already => b with { Already = b.Already + 1 },
                _ => b with { Skipped = b.Skipped + 1 },
            };
            if (!Backfill.Running) finished = Backfill;
        }
        if (finished == null) return;
        Log.Write($"existing replays done: {finished.Uploaded} uploaded, {finished.Already} already there, {finished.Skipped} skipped");
        BackfillFinished?.Invoke(finished);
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

    /// <summary>What keeps every upload from happening, or null.</summary>
    static (Phase phase, string text)? Blocked(Config c) =>
        c.Paused ? (Phase.Paused, "Paused")
        : string.IsNullOrWhiteSpace(c.Token) ? (Phase.NeedsToken, "Paste your upload token in Settings")
        : !Directory.Exists(c.ReplayFolder) ? (Phase.NoFolder, $"Replay folder not found: {c.ReplayFolder}")
        : null;

    /// <summary>Once a second: takes settled files from the queue and uploads them in batches.</summary>
    async Task Pump()
    {
        if (!await _run.WaitAsync(0)) return;
        try
        {
            var c = _config();
            if (!Directory.Exists(c.ReplayFolder))
            {
                _missingSince ??= DateTime.UtcNow;
                if (_watcher != null) DropWatcher(); // it would stay silent even if the folder came back
            }
            if (Blocked(c) is { } b) { Set(b.phase, b.text); return; }
            if (DateTime.UtcNow < _backoffUntil) return;
            if (!IsWatching)
            {
                // the folder appeared after start-up (Brawlhalla makes it with the first match), or the watcher broke
                Rewatch();
                if (!IsWatching) return;
                ScanFolder(backfill: false);
            }
            if (_pending.IsEmpty) { if (Status != Phase.Error) Set(Phase.Idle, "Watching for new replays"); return; }

            var ready = new List<(FileInfo f, byte[] bytes, string sha)>();
            foreach (var (path, seen) in _pending.ToArray().OrderBy(p => _backfill.TryGetValue(p.Key, out var place) ? place : -1))
            {
                // older replays go in small batches, so a match you just finished never waits long
                if (ready.Count >= (_backfill.ContainsKey(path) ? BackfillBatch : Batch)) break;
                var f = new FileInfo(path);
                if (!f.Exists) { Settle(path, Outcome.Skipped); continue; }
                // still being written? (changed in the last few seconds)
                if (DateTime.UtcNow - f.LastWriteTimeUtc < SettleTime || DateTime.UtcNow - seen < SettleTime && seen != DateTime.MinValue) continue;
                if (f.Length == 0 || f.Length > MaxBytes) { Settle(path, Outcome.Skipped); Log.Write($"skip {f.Name}: size {f.Length}"); continue; }
                byte[] bytes;
                try
                {
                    // FileShare.Read: fails while any other process still has it open for writing
                    using var s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
                    bytes = new byte[s.Length];
                    s.ReadExactly(bytes);
                }
                catch (IOException) { continue; } // still locked by the game: try again next second
                catch (UnauthorizedAccessException) { Settle(path, Outcome.Skipped); continue; }
                f.Refresh();
                if (f.Length != bytes.Length) continue;
                var sha = Convert.ToHexStringLower(SHA256.HashData(bytes));
                if (_state.Uploaded.Contains(sha)) { Settle(path, Outcome.Already); continue; }
                // two copies of one replay: the second waits for the next round, where it counts as already uploaded
                if (ready.Any(r => r.sha == sha)) continue;
                ready.Add((f, bytes, sha));
            }
            if (ready.Count == 0) return;
            await Upload(ready);
            _consecutiveErrors = 0;
        }
        catch (ApiException e) when (e.Unauthorized)
        {
            Fail($"{TokenRejected}: make a new one on your account page and paste it in Settings", TimeSpan.FromMinutes(5));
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
        var older = ready.Select(r => r.f.FullName).Where(_backfill.ContainsKey).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var pre = await _api.Preflight(metas);
        foreach (var sha in pre.Duplicates) MarkDone(ready.First(r => r.sha == sha).f.FullName, sha, counted: false);
        foreach (var rj in pre.Rejected)
        {
            var r = ready.FirstOrDefault(x => x.sha == rj.Sha256);
            if (r.f != null) { Settle(r.f.FullName, Outcome.Skipped); Log.Write($"rejected {r.f.Name}: {rj.Reason}"); }
        }
        foreach (var u in pre.Uploads)
        {
            var r = ready.First(x => x.sha == u.Sha256);
            await _api.Put(u, r.bytes);
            var done = await _api.Complete(u.Sha256, u.R2Key, r.f.Name);
            if (!done.Ok) { Settle(r.f.FullName, Outcome.Skipped); Log.Write($"site refused {r.f.Name}: {done.Error}"); continue; }
            _state.LastUploadName = r.f.Name;
            MarkDone(r.f.FullName, u.Sha256, counted: true);
            Changed?.Invoke();
            Log.Write($"uploaded {r.f.Name} → {(done.Link ?? "(no link)")} queued={done.Queued} duplicate={done.Duplicate}");
            Uploaded?.Invoke(new UploadedMatch(r.f.Name, done.MatchId, done.Link, done.Queued, done.Duplicate, older.Contains(r.f.FullName)));
        }
        _state.Save();
        Set(Phase.Idle, "Watching for new replays");
    }

    void MarkDone(string path, string sha, bool counted)
    {
        _state.Uploaded.Add(sha);
        Settle(path, counted ? Outcome.Uploaded : Outcome.Already);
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

    public void Refresh()
    {
        _backoffUntil = DateTime.MinValue;
        var (phase, text) = Blocked(_config()) ?? (Phase.Idle, "Watching for new replays");
        Set(phase, text);
    }

    public int PendingCount => _pending.Count;

    public void Dispose()
    {
        _tick?.Dispose();
        _watcher?.Dispose();
    }
}

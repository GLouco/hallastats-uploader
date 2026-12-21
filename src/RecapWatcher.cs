using System.Collections.Concurrent;

namespace HallaStatsUploader;

/// <summary>
/// Polls GET /api/uploader/match/{id}/recap every 10s (up to 5 minutes) for newly uploaded matches
/// until analysis + HallaStats Grade finish, then notifies listeners to show a post-match recap toast.
/// </summary>
sealed class RecapWatcher : IDisposable
{
    static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(10);
    static readonly TimeSpan MaxWait = TimeSpan.FromMinutes(5);

    readonly Api _api;
    readonly ConcurrentDictionary<long, DateTime> _watching = new();
    readonly SemaphoreSlim _gate = new(1, 1);
    readonly System.Threading.Timer _timer;
    bool _disposed;

    public event Action<RecapResult>? RecapReady;

    public RecapWatcher(Api api)
    {
        _api = api;
        _timer = new System.Threading.Timer(_ => _ = PollAsync(), null, PollInterval, PollInterval);
    }

    public void Track(long matchId)
    {
        if (matchId <= 0 || _disposed) return;
        _watching[matchId] = DateTime.UtcNow;
        Log.Write($"recap: watching match #{matchId}");
    }

    async Task PollAsync()
    {
        if (_disposed || _watching.IsEmpty) return;
        if (!await _gate.WaitAsync(0)) return;
        try
        {
            var now = DateTime.UtcNow;
            foreach (var (matchId, startedUtc) in _watching.ToArray())
            {
                if (_disposed) break;
                if (now - startedUtc > MaxWait)
                {
                    _watching.TryRemove(matchId, out _);
                    Log.Write($"recap: stopped waiting for match #{matchId} after {MaxWait.TotalMinutes:0}m");
                    continue;
                }

                try
                {
                    var recap = await _api.GetRecapAsync(matchId);
                    var st = (recap.Status ?? "").ToLowerInvariant();
                    if (st == "done")
                    {
                        _watching.TryRemove(matchId, out _);
                        Log.Write($"recap: match #{matchId} ready (grade={recap.Grade ?? "-"}, score={recap.Score?.ToString() ?? "-"})");
                        RecapReady?.Invoke(recap);
                    }
                    else if (st == "failed")
                    {
                        _watching.TryRemove(matchId, out _);
                        Log.Write($"recap: match #{matchId} analysis failed");
                    }
                }
                catch (ApiException ex) when (ex.Status is System.Net.HttpStatusCode.Unauthorized
                    or System.Net.HttpStatusCode.Forbidden or System.Net.HttpStatusCode.NotFound)
                {
                    _watching.TryRemove(matchId, out _);
                    Log.Write($"recap: stopping match #{matchId} ({ex.Status}: {ex.Message})");
                }
                catch (Exception ex)
                {
                    Log.Write($"recap: transient error on match #{matchId}: {ex.Message}");
                }
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    public void Dispose()
    {
        _disposed = true;
        _timer.Dispose();
        _gate.Dispose();
    }
}

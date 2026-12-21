namespace HallaStatsUploader.Scout;

/// <summary>
/// Orchestrates EAC-safe automatic loading-screen scouting (1.25s polling while Brawlhalla is foreground,
/// 45s per-match cooldown reset after loading screen is gone for >10s) and manual Alt+S scouting.
/// </summary>
sealed class ScoutController : IDisposable
{
    static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(1250);
    static readonly TimeSpan MatchCooldown = TimeSpan.FromSeconds(45);
    static readonly TimeSpan GoneResetWindow = TimeSpan.FromSeconds(10);

    readonly Func<Config> _getConfig;
    readonly Api _api;
    readonly Func<(string? Name, string? Region, int? Elo)> _getSelf;
    readonly SemaphoreSlim _gate = new(1, 1);
    readonly System.Threading.Timer _timer;

    DateTime _lastScoutUtc = DateTime.MinValue;
    DateTime _lastLoadingSeenUtc = DateTime.MinValue;
    bool _wasOnLoadingScreen;
    bool _disposed;

    public List<ScoutPlayer> LastPlayers { get; private set; } = new();
    public bool LastIs2v2 { get; private set; }
    public DateTime? LastScoutAtUtc { get; private set; }

    /// <summary>(players, is2v2, viewportRect) when opponents are scouted.</summary>
    public event Action<List<ScoutPlayer>, bool, Rectangle>? OpponentsScouted;
    /// <summary>Fired once the loading screen transitions away into gameplay so passive cards can start auto-hide countdown.</summary>
    public event Action? LoadingScreenEnded;

    public ScoutController(Func<Config> getConfig, Api api, Func<(string? Name, string? Region, int? Elo)> getSelf)
    {
        _getConfig = getConfig;
        _api = api;
        _getSelf = getSelf;
        _timer = new System.Threading.Timer(_ => _ = TickAsync(), null, TimeSpan.FromSeconds(3), PollInterval);
    }

    async Task TickAsync()
    {
        if (_disposed) return;
        var cfg = _getConfig();
        if (!cfg.AutoScoutEnabled || string.IsNullOrWhiteSpace(cfg.Token) || !NameOcr.IsAvailable) return;
        if (!await _gate.WaitAsync(0)) return;
        try
        {
            if (!WindowMonitor.TryGetForegroundBrawlhalla(out _, out var vp))
            {
                CheckLoadingEnded();
                return;
            }

            var now = DateTime.UtcNow;
            var self = _getSelf();

            // Check cooldown: if we already scouted this match recently, still check whether the loading screen ended
            var det = await VsDetector.AnalyzeLiveViewportAsync(vp, self.Name);
            if (!det.IsLoadingScreen)
            {
                CheckLoadingEnded();
                return;
            }

            _lastLoadingSeenUtc = now;
            _wasOnLoadingScreen = true;

            if (now - _lastScoutUtc < MatchCooldown) return;
            if (det.OpponentNames.Count == 0) return;

            await ExecuteScoutAsync(det.OpponentNames, det.Is2v2, vp, self);
        }
        catch (Exception ex)
        {
            Log.Write($"scout tick error: {ex.Message}");
        }
        finally
        {
            _gate.Release();
        }
    }

    void CheckLoadingEnded()
    {
        if (!_wasOnLoadingScreen) return;
        var now = DateTime.UtcNow;
        if (now - _lastLoadingSeenUtc >= TimeSpan.FromSeconds(2.5))
        {
            _wasOnLoadingScreen = false;
            LoadingScreenEnded?.Invoke();
        }
        // Reset per-match cooldown once loading screen has been gone for >10s
        if (now - _lastLoadingSeenUtc >= GoneResetWindow && _lastScoutUtc != DateTime.MinValue && now - _lastScoutUtc >= GoneResetWindow)
        {
            _lastScoutUtc = DateTime.MinValue;
        }
    }

    /// <summary>Manual Alt+S or HUD button trigger: scans Brawlhalla viewport immediately regardless of cooldown.</summary>
    public async Task<(bool Ok, string Message)> ScoutScreenNowAsync()
    {
        var cfg = _getConfig();
        if (string.IsNullOrWhiteSpace(cfg.Token)) return (false, "Connect your HallaStats account first.");
        if (!NameOcr.IsAvailable) return (false, "Windows OCR is unavailable on this PC.");
        if (!WindowMonitor.TryFindVisibleBrawlhalla(out _, out var vp))
            return (false, "Brawlhalla window not found.");

        await _gate.WaitAsync();
        try
        {
            var self = _getSelf();
            var det = await VsDetector.AnalyzeLiveViewportAsync(vp, self.Name);
            if (!det.IsLoadingScreen)
                return (false, "No Brawlhalla loading screen detected right now. Use Manual Scout search for any player.");
            if (det.OpponentNames.Count == 0)
                return (false, "Loading screen detected, but no opponent names could be read.");

            await ExecuteScoutAsync(det.OpponentNames, det.Is2v2, vp, self);
            return (true, $"Scouted {string.Join(", ", det.OpponentNames)}");
        }
        catch (Exception ex)
        {
            Log.Write($"manual scout failed: {ex.Message}");
            return (false, $"Scout failed: {ex.Message}");
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Direct manual name lookup from Alt+T Tactical HUD search box.</summary>
    public async Task<List<ScoutPlayer>> ManualLookupAsync(string query)
    {
        var self = _getSelf();
        var names = query.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var res = await _api.ScoutAsync(names, self.Region, self.Elo);
        if (res.Players.Count > 0)
        {
            LastPlayers = res.Players;
            LastIs2v2 = res.Players.Count > 1;
            LastScoutAtUtc = DateTime.UtcNow;
        }
        return res.Players;
    }

    async Task ExecuteScoutAsync(List<string> opponentNames, bool is2v2, Rectangle viewport, (string? Name, string? Region, int? Elo) self)
    {
        _lastScoutUtc = DateTime.UtcNow;
        Log.Write($"scout: detected {(is2v2 ? "2v2" : "1v1")} opponents [{string.Join(", ", opponentNames)}]");
        var players = await ScoutWithOcrFallbackAsync(_api, opponentNames, self.Region, self.Elo);
        LastPlayers = players;
        LastIs2v2 = is2v2;
        LastScoutAtUtc = DateTime.UtcNow;
        if (players.Count > 0)
            OpponentsScouted?.Invoke(players, is2v2, viewport);
    }

    public static async Task<List<ScoutPlayer>> ScoutWithOcrFallbackAsync(Api api, List<string> opponentNames, string? region, int? selfElo)
    {
        var res = await api.ScoutAsync(opponentNames, region, selfElo);
        var players = res.Players;
        for (var i = 0; i < players.Count; i++)
        {
            if (players[i].Found) continue;
            var fallbacks = NameOcr.GenerateOcrFallbacks(players[i].QueryName);
            if (fallbacks.Count == 0) continue;
            try
            {
                var retry = await api.ScoutAsync(fallbacks, region, selfElo);
                var hit = retry.Players.FirstOrDefault(p => p.Found);
                if (hit != null) players[i] = hit;
            }
            catch { }
        }
        return players;
    }

    public void Dispose()
    {
        _disposed = true;
        _timer.Dispose();
        _gate.Dispose();
    }
}

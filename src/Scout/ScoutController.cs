namespace HallaStatsUploader.Scout;

/// <summary>
/// Orchestrates EAC-safe foreground Brawlhalla monitoring (450ms fast polling with near-0% CPU dark-strip pre-check):
///   - Loading screen auto-scout with 4x 400ms fade-in retries and fast 4s gone cooldown reset for back-to-back queues.
///   - Post-match podium detection for click-through left/right wing side-panels (auto-hides immediately when leaving podium).
///   - Manual Alt+S screen scan and Alt+T manual lookup.
/// </summary>
sealed class ScoutController : IDisposable
{
    static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(450);
    static readonly TimeSpan SameScreenCooldown = TimeSpan.FromSeconds(45);
    static readonly TimeSpan GoneResetWindow = TimeSpan.FromSeconds(4);
    static readonly TimeSpan LoadingEndedGrace = TimeSpan.FromSeconds(2.0);
    static readonly TimeSpan PodiumEndedGrace = TimeSpan.FromSeconds(1.4);

    readonly Func<Config> _getConfig;
    readonly Api _api;
    readonly Func<(string? Name, string? Region, int? Elo)> _getSelf;
    readonly SemaphoreSlim _gate = new(1, 1);
    readonly System.Threading.Timer _timer;

    DateTime _lastScoutUtc = DateTime.MinValue;
    DateTime _lastLoadingSeenUtc = DateTime.MinValue;
    bool _wasOnLoadingScreen;

    DateTime _lastPodiumSeenUtc = DateTime.MinValue;
    bool _onPodiumScreen;
    bool _disposed;

    public (string? Name, string? Region, int? Elo) SelfInfo => _getSelf();

    public List<ScoutPlayer> LastPlayers { get; private set; } = new();
    public bool LastIs2v2 { get; private set; }
    public DateTime? LastScoutAtUtc { get; private set; }
    public bool IsOnPodiumScreen => _onPodiumScreen;

    /// <summary>(players, is2v2, viewportRect) when opponents are scouted.</summary>
    public event Action<List<ScoutPlayer>, bool, Rectangle>? OpponentsScouted;
    /// <summary>Fired once the loading screen transitions away into gameplay so passive cards start auto-hide countdown.</summary>
    public event Action? LoadingScreenEnded;
    /// <summary>Fired when Brawlhalla enters the post-match podium screen (viewport, headline).</summary>
    public event Action<Rectangle, string?>? PodiumDetected;
    /// <summary>Fired when Brawlhalla leaves the podium screen or loses foreground so podium panels hide immediately.</summary>
    public event Action? PodiumEnded;

    public ScoutController(Func<Config> getConfig, Api api, Func<(string? Name, string? Region, int? Elo)> getSelf)
    {
        _getConfig = getConfig;
        _api = api;
        _getSelf = getSelf;
        _timer = new System.Threading.Timer(_ => _ = TickAsync(), null, TimeSpan.FromSeconds(2), PollInterval);
    }

    async Task TickAsync()
    {
        if (_disposed) return;
        var cfg = _getConfig();
        if ((!cfg.AutoScoutEnabled && !cfg.PodiumOverlayEnabled) || string.IsNullOrWhiteSpace(cfg.Token) || !NameOcr.IsAvailable) return;
        if (!await _gate.WaitAsync(0)) return;
        try
        {
            if (!WindowMonitor.TryGetForegroundBrawlhalla(out _, out var vp))
            {
                CheckLoadingState(isLoadingNow: false);
                CheckPodiumState(isPodiumNow: false, vp, null);
                return;
            }

            // Single ultra-fast (~0.2ms) top-banner capture + dark-navy pixel pre-check shared by both Loading & Podium detection!
            using var headerBmp = ScreenCapture.CaptureRegion(WindowMonitor.NormToPixels(vp, VsDetector.HeaderRoi.X, VsDetector.HeaderRoi.Y, VsDetector.HeaderRoi.W, VsDetector.HeaderRoi.H));
            var topDark = VsDetector.HasDarkNavyStrip(headerBmp, 0.24);
            var botDark = false;
            if (!topDark && cfg.AutoScoutEnabled)
            {
                using var botBmp = ScreenCapture.CaptureRegion(WindowMonitor.NormToPixels(vp, VsDetector.BottomStripRoi.X, VsDetector.BottomStripRoi.Y, VsDetector.BottomStripRoi.W, VsDetector.BottomStripRoi.H));
                botDark = VsDetector.HasDarkNavyStrip(botBmp, 0.42);
            }

            if (!topDark && !botDark)
            {
                CheckLoadingState(isLoadingNow: false);
                CheckPodiumState(isPodiumNow: false, vp, null);
                return;
            }

            // Single OCR pass on the top banner serves BOTH Loading ("LOADING") and Podium ("... WINS!") detection
            var headerText = await NameOcr.ReadRawTextAsync(headerBmp, scale: 2.5f);

            if (cfg.AutoScoutEnabled && VsDetector.IsLoadingHeader(headerText, out var is2v2))
            {
                CheckPodiumState(isPodiumNow: false, vp, null);
                await HandleLoadingScreenAsync(vp, is2v2, headerText);
                return;
            }

            CheckLoadingState(isLoadingNow: false);

            if (cfg.PodiumOverlayEnabled && topDark)
            {
                var pod = await PodiumDetector.AnalyzeLiveViewportAsync(vp, preReadHeaderText: headerText, headerAlreadyCheckedDark: true);
                CheckPodiumState(pod.IsPodiumScreen, vp, pod.WinnerHeadline);
            }
            else
            {
                CheckPodiumState(isPodiumNow: false, vp, null);
            }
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

    async Task HandleLoadingScreenAsync(Rectangle vp, bool is2v2, string headerText)
    {
        var now = DateTime.UtcNow;
        _lastLoadingSeenUtc = now;
        _wasOnLoadingScreen = true;

        if (_lastScoutUtc != DateTime.MinValue && now - _lastScoutUtc < SameScreenCooldown)
            return;

        var self = _getSelf();
        VsDetector.DetectionResult? det = null;

        // If "LOADING" is detected during fade-in and frame 1 returns 0 opponents, retry every 400ms up to 4 attempts
        for (var attempt = 1; attempt <= 4; attempt++)
        {
            if (_disposed) return;
            det = await VsDetector.ScanCardsLiveAsync(vp, is2v2, headerText, self.Name);
            _lastLoadingSeenUtc = DateTime.UtcNow;
            if (det.Opponents.Count > 0) break;
            if (attempt < 4)
            {
                await Task.Delay(400);
                // Make sure Brawlhalla is still foreground and still on the loading screen before retrying
                if (!WindowMonitor.TryGetForegroundBrawlhalla(out _, out vp)) return;
                using var checkBmp = ScreenCapture.CaptureRegion(WindowMonitor.NormToPixels(vp, VsDetector.HeaderRoi.X, VsDetector.HeaderRoi.Y, VsDetector.HeaderRoi.W, VsDetector.HeaderRoi.H));
                if (!VsDetector.HasDarkNavyStrip(checkBmp, 0.22)) return;
            }
        }

        if (det == null || det.Opponents.Count == 0) return;
        await ExecuteScoutAsync(det.Opponents, det.Is2v2, vp, self);
    }

    void CheckLoadingState(bool isLoadingNow)
    {
        if (isLoadingNow) return;
        var now = DateTime.UtcNow;

        if (_wasOnLoadingScreen && now - _lastLoadingSeenUtc >= LoadingEndedGrace)
        {
            _wasOnLoadingScreen = false;
            LoadingScreenEnded?.Invoke();
        }

        // Reset per-match cooldown as soon as the loading screen has been gone for 4 seconds (independent of _wasOnLoadingScreen!)
        if (_lastScoutUtc != DateTime.MinValue && _lastLoadingSeenUtc != DateTime.MinValue && now - _lastLoadingSeenUtc >= GoneResetWindow)
        {
            _lastScoutUtc = DateTime.MinValue;
        }
    }

    void CheckPodiumState(bool isPodiumNow, Rectangle vp, string? headline)
    {
        var now = DateTime.UtcNow;
        if (isPodiumNow)
        {
            _lastPodiumSeenUtc = now;
            if (!_onPodiumScreen)
            {
                _onPodiumScreen = true;
                Log.Write($"podium: detected ({headline ?? "action bar"})");
                PodiumDetected?.Invoke(vp, headline);
            }
            return;
        }

        if (_onPodiumScreen && now - _lastPodiumSeenUtc >= PodiumEndedGrace)
        {
            _onPodiumScreen = false;
            Log.Write("podium: ended");
            PodiumEnded?.Invoke();
        }
    }

    /// <summary>Called when Engine detects a brand-new .replay written while Brawlhalla is foreground.</summary>
    public void NotifyReplaySaved(Rectangle viewport16x9)
    {
        if (_disposed || !_getConfig().PodiumOverlayEnabled) return;
        _lastPodiumSeenUtc = DateTime.UtcNow;
        if (!_onPodiumScreen)
        {
            _onPodiumScreen = true;
            Log.Write("podium: triggered by newly saved .replay");
        }
        PodiumDetected?.Invoke(viewport16x9, null);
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
            var det = await VsDetector.AnalyzeLiveViewportAsync(vp, self.Name, skipDarkPrecheck: true);
            if (!det.IsLoadingScreen)
                return (false, "No Brawlhalla loading screen detected right now. Use Manual Scout search for any player.");
            if (det.Opponents.Count == 0)
                return (false, "Loading screen detected, but no opponent names could be read.");

            await ExecuteScoutAsync(det.Opponents, det.Is2v2, vp, self);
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

    /// <summary>Direct manual name lookup from Alt+T Tactical HUD search box (optional "Name:Legend" syntax supported).</summary>
    public async Task<List<ScoutPlayer>> ManualLookupAsync(string query)
    {
        var self = _getSelf();
        var items = query.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var names = new List<string>();
        var legends = new List<string?>();
        foreach (var raw in items)
        {
            var idx = raw.IndexOf(':');
            if (idx > 1 && idx < raw.Length - 2)
            {
                names.Add(raw[..idx].Trim());
                legends.Add(raw[(idx + 1)..].Trim());
            }
            else
            {
                names.Add(raw);
                legends.Add(null);
            }
        }
        var res = await _api.ScoutAsync(names, legends, self.Region, self.Elo);
        if (res.Players.Count > 0)
        {
            LastPlayers = res.Players;
            LastIs2v2 = res.Players.Count > 1;
            LastScoutAtUtc = DateTime.UtcNow;
            await PortraitCache.PrefetchForPlayersAsync(res.Players);
        }
        return res.Players;
    }

    async Task ExecuteScoutAsync(List<VsDetector.OpponentScan> opponents, bool is2v2, Rectangle viewport, (string? Name, string? Region, int? Elo) self)
    {
        _lastScoutUtc = DateTime.UtcNow;
        var summary = string.Join(", ", opponents.Select(o => string.IsNullOrWhiteSpace(o.Legend) ? o.Name : $"{o.Name} ({o.Legend})"));
        Log.Write($"scout: detected {(is2v2 ? "2v2" : "1v1")} opponents [{summary}]");
        var players = await ScoutWithOcrFallbackAsync(_api, opponents, self.Region, self.Elo);
        LastPlayers = players;
        LastIs2v2 = is2v2;
        LastScoutAtUtc = DateTime.UtcNow;
        if (players.Count > 0)
        {
            await PortraitCache.PrefetchForPlayersAsync(players);
            OpponentsScouted?.Invoke(players, is2v2, viewport);
        }
    }

    public static async Task<List<ScoutPlayer>> ScoutWithOcrFallbackAsync(
        Api api,
        List<VsDetector.OpponentScan> opponents,
        string? region,
        int? selfElo)
    {
        var res = await api.ScoutAsync(opponents.Select(o => o.Name), opponents.Select(o => o.Legend), region, selfElo);
        var players = res.Players;
        for (var i = 0; i < players.Count; i++)
        {
            if (players[i].Found) continue;
            var fallbacks = NameOcr.GenerateOcrFallbacks(players[i].QueryName);
            if (fallbacks.Count == 0) continue;
            var leg = i < opponents.Count ? opponents[i].Legend : null;
            try
            {
                var retry = await api.ScoutAsync(fallbacks, fallbacks.Select(_ => leg), region, selfElo);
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

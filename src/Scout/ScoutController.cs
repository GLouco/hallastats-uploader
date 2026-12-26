namespace HallaStatsUploader.Scout;

/// <summary>
/// Orchestrates EAC-safe foreground Brawlhalla monitoring (450ms fast polling with near-0% CPU dark-strip pre-check):
///   - Loading screen auto-scout that votes over several frames (CardVotes), 2-miss (~0.9s) end trigger for crisp 3s auto-hide,
///     and fast 4s gone cooldown reset for back-to-back queues.
///   - Post-match podium detection with 8s minimum grace window, 4-consecutive-miss (~2s) hide hysteresis,
///     25s readable extension when recap completes, and immediate hide on any new LOADING screen.
///   - Manual Alt+S screen scan and Alt+T manual lookup.
/// </summary>
sealed class ScoutController : IDisposable
{
    static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(450);
    static readonly TimeSpan SameScreenCooldown = TimeSpan.FromSeconds(45);
    static readonly TimeSpan GoneResetWindow = TimeSpan.FromSeconds(4);
    public static readonly TimeSpan PodiumMinGraceWindow = TimeSpan.FromSeconds(8);
    public static readonly TimeSpan PodiumRecapExtension = TimeSpan.FromSeconds(25);
    public const int PodiumMissThreshold = 4;
    public const int LoadingMissThreshold = 2;

    readonly Func<Config> _getConfig;
    readonly Api _api;
    readonly Func<(string? Name, string? Region, int? Elo)> _getSelf;
    readonly SemaphoreSlim _gate = new(1, 1);
    readonly System.Threading.Timer _timer;

    DateTime _lastScoutUtc = DateTime.MinValue;
    DateTime _lastLoadingSeenUtc = DateTime.MinValue;
    bool _wasOnLoadingScreen;
    int _loadingConsecutiveMisses;

    DateTime _podiumGraceUntilUtc = DateTime.MinValue;
    bool _onPodiumScreen;
    int _podiumConsecutiveMisses;
    bool _disposed;

    public (string? Name, string? Region, int? Elo) SelfInfo => _getSelf();

    public List<ScoutPlayer> LastPlayers { get; private set; } = new();
    public bool LastIs2v2 { get; private set; }
    public DateTime? LastScoutAtUtc { get; private set; }
    public bool IsOnPodiumScreen => _onPodiumScreen;

    /// <summary>(players, is2v2, viewportRect) when opponents are scouted.</summary>
    public event Action<List<ScoutPlayer>, bool, Rectangle>? OpponentsScouted;
    /// <summary>Fired once the loading screen disappears (2 consecutive non-loading polls, ~0.9s) so passive cards start their 3s hide countdown.</summary>
    public event Action? LoadingScreenEnded;
    /// <summary>Fired when Brawlhalla enters the post-match podium screen (viewport, headline).</summary>
    public event Action<Rectangle, string?>? PodiumDetected;
    /// <summary>Fired when Brawlhalla leaves the podium screen (after grace + 4 misses) or immediately on a new LOADING screen.</summary>
    public event Action? PodiumEnded;
    /// <summary>The podium ended because a new LOADING screen started: its overlay must go at once instead of fading out.</summary>
    public bool PodiumEndedByLoading { get; private set; }

    public ScoutController(Func<Config> getConfig, Api api, Func<(string? Name, string? Region, int? Elo)> getSelf, bool startTimer = true)
    {
        _getConfig = getConfig;
        _api = api;
        _getSelf = getSelf;
        _timer = startTimer
            ? new System.Threading.Timer(_ => _ = TickAsync(), null, TimeSpan.FromSeconds(2), PollInterval)
            : new System.Threading.Timer(_ => { }, null, Timeout.Infinite, Timeout.Infinite);
    }

    async Task TickAsync()
    {
        if (_disposed) return;
        var cfg = _getConfig();
        if ((!cfg.AutoScoutEnabled && !cfg.PodiumOverlayEnabled) || string.IsNullOrWhiteSpace(cfg.Token) || !NameOcr.IsAvailable) return;
        if (!await _gate.WaitAsync(0)) return;
        try
        {
            var now = DateTime.UtcNow;
            if (!WindowMonitor.TryGetForegroundBrawlhalla(out _, out var vp))
            {
                CheckLoadingState(isLoadingNow: false, now);
                CheckPodiumState(isPodiumNow: false, vp, null, now, forceHideForLoading: false);
                return;
            }

            // Fast (~0.2ms) top-banner capture + dark-navy pixel pre-check shared by both Loading & Podium detection
            using var headerBmp = ScreenCapture.CaptureRegion(WindowMonitor.NormToPixels(vp, VsDetector.HeaderRoi.X, VsDetector.HeaderRoi.Y, VsDetector.HeaderRoi.W, VsDetector.HeaderRoi.H));
            var topDark = VsDetector.HasDarkNavyStrip(headerBmp, 0.22);
            var botDark = false;
            if (!topDark && cfg.AutoScoutEnabled)
            {
                using var botBmp = ScreenCapture.CaptureRegion(WindowMonitor.NormToPixels(vp, VsDetector.BottomStripRoi.X, VsDetector.BottomStripRoi.Y, VsDetector.BottomStripRoi.W, VsDetector.BottomStripRoi.H));
                botDark = VsDetector.HasDarkNavyStrip(botBmp, 0.42);
            }

            if (!topDark && !botDark)
            {
                CheckLoadingState(isLoadingNow: false, now);

                // While already on the podium, NEVER short-circuit podium detection on !topDark:
                // emojis/chat/GG animations can alter the top banner, so fall back to action bar + DMG DONE/TAKEN cards!
                if (cfg.PodiumOverlayEnabled && _onPodiumScreen)
                {
                    var pod = await PodiumDetector.AnalyzeLiveViewportAsync(vp, preReadHeaderText: null, headerAlreadyCheckedDark: false, checkStatsFallback: true);
                    CheckPodiumState(pod.IsPodiumScreen, vp, pod.WinnerHeadline, DateTime.UtcNow, forceHideForLoading: false);
                }
                else
                {
                    CheckPodiumState(isPodiumNow: false, vp, null, now, forceHideForLoading: false);
                }
                return;
            }

            // Single OCR pass on the top banner serves BOTH Loading ("LOADING") and Podium ("... WINS!") detection
            var headerText = await NameOcr.ReadRawTextAsync(headerBmp, scale: 2.5f);

            if (VsDetector.IsLoadingHeader(headerText, out var is2v2))
            {
                // Brand-new LOADING screen ALWAYS hides podium wings immediately (bypasses grace window)
                CheckPodiumState(isPodiumNow: false, vp, null, DateTime.UtcNow, forceHideForLoading: true);
                if (cfg.AutoScoutEnabled)
                    await HandleLoadingScreenAsync(vp, is2v2, headerText);
                return;
            }

            CheckLoadingState(isLoadingNow: false, DateTime.UtcNow);

            if (cfg.PodiumOverlayEnabled)
            {
                var pod = await PodiumDetector.AnalyzeLiveViewportAsync(
                    vp,
                    preReadHeaderText: headerText,
                    headerAlreadyCheckedDark: topDark,
                    checkStatsFallback: _onPodiumScreen);
                CheckPodiumState(pod.IsPodiumScreen, vp, pod.WinnerHeadline, DateTime.UtcNow, forceHideForLoading: false);
            }
            else
            {
                CheckPodiumState(isPodiumNow: false, vp, null, DateTime.UtcNow, forceHideForLoading: false);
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
        _loadingConsecutiveMisses = 0;

        if (_lastScoutUtc != DateTime.MinValue && now - _lastScoutUtc < SameScreenCooldown)
            return;

        var self = _getSelf();
        var det = await VsDetector.ScanCardsLiveAsync(vp, is2v2, headerText, self.Name);
        _lastLoadingSeenUtc = DateTime.UtcNow;
        if (_disposed || det.Opponents.Count == 0) return; // nothing on the cards yet: the next tick looks again
        await ExecuteScoutAsync(det.Opponents, det.Is2v2, vp, self);
    }

    internal void CheckLoadingState(bool isLoadingNow, DateTime now)
    {
        if (isLoadingNow)
        {
            _lastLoadingSeenUtc = now;
            _wasOnLoadingScreen = true;
            _loadingConsecutiveMisses = 0;
            return;
        }

        if (_wasOnLoadingScreen)
        {
            _loadingConsecutiveMisses++;
            if (_loadingConsecutiveMisses >= LoadingMissThreshold)
            {
                _wasOnLoadingScreen = false;
                _loadingConsecutiveMisses = 0;
                LoadingScreenEnded?.Invoke();
            }
        }

        // Reset per-match cooldown as soon as the loading screen has been gone for 4 seconds
        if (_lastScoutUtc != DateTime.MinValue && _lastLoadingSeenUtc != DateTime.MinValue && now - _lastLoadingSeenUtc >= GoneResetWindow)
        {
            _lastScoutUtc = DateTime.MinValue;
        }
    }

    internal void CheckPodiumState(bool isPodiumNow, Rectangle vp, string? headline, DateTime now, bool forceHideForLoading)
    {
        if (forceHideForLoading)
        {
            if (_onPodiumScreen)
            {
                _onPodiumScreen = false;
                _podiumConsecutiveMisses = 0;
                _podiumGraceUntilUtc = DateTime.MinValue;
                Log.Write("podium: hidden immediately for new LOADING screen");
                PodiumEndedByLoading = true;
                PodiumEnded?.Invoke();
            }
            return;
        }

        if (isPodiumNow)
        {
            _podiumConsecutiveMisses = 0;
            if (!_onPodiumScreen)
            {
                _onPodiumScreen = true;
                var graceEnd = now + PodiumMinGraceWindow;
                if (graceEnd > _podiumGraceUntilUtc) _podiumGraceUntilUtc = graceEnd;
                Log.Write($"podium: detected ({headline ?? "action/stats"}) — 8s grace active");
                PodiumDetected?.Invoke(vp, headline);
            }
            return;
        }

        if (!_onPodiumScreen) return;

        // Enforce minimum grace window (8s on open, 10s when recap arrives) so transitions/missed frames never kill it early
        if (now < _podiumGraceUntilUtc)
        {
            _podiumConsecutiveMisses = 0;
            return;
        }

        _podiumConsecutiveMisses++;
        if (_podiumConsecutiveMisses >= PodiumMissThreshold)
        {
            _onPodiumScreen = false;
            _podiumConsecutiveMisses = 0;
            _podiumGraceUntilUtc = DateTime.MinValue;
            Log.Write($"podium: ended after {PodiumMissThreshold} consecutive non-podium polls");
            PodiumEndedByLoading = false;
            PodiumEnded?.Invoke();
        }
    }

    /// <summary>Called when Engine detects a brand-new .replay written while Brawlhalla is foreground.</summary>
    public void NotifyReplaySaved(Rectangle viewport16x9, DateTime? nowOverride = null)
    {
        if (_disposed || !_getConfig().PodiumOverlayEnabled) return;
        var now = nowOverride ?? DateTime.UtcNow;
        _podiumConsecutiveMisses = 0;
        var graceEnd = now + PodiumMinGraceWindow;
        if (graceEnd > _podiumGraceUntilUtc) _podiumGraceUntilUtc = graceEnd;
        if (!_onPodiumScreen)
        {
            _onPodiumScreen = true;
            Log.Write("podium: triggered by newly saved .replay (8s grace active)");
        }
        PodiumDetected?.Invoke(viewport16x9, null);
    }

    /// <summary>Called when /api/uploader/match/{id}/recap finishes while podium wings are shown: grants a fresh 10s readable window.</summary>
    public void ExtendPodiumReadableWindow(TimeSpan? duration = null, DateTime? nowOverride = null)
    {
        if (_disposed || !_onPodiumScreen) return;
        var now = nowOverride ?? DateTime.UtcNow;
        var ext = now + (duration ?? PodiumRecapExtension);
        if (ext > _podiumGraceUntilUtc) _podiumGraceUntilUtc = ext;
        _podiumConsecutiveMisses = 0;
        Log.Write($"podium: extended readable window by {(duration ?? PodiumRecapExtension).TotalSeconds:0}s after recap ready");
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
            return (true, det.OpponentNames.Count == 0 ? "The opponent's name could not be read." : $"Scouted {string.Join(", ", det.OpponentNames)}");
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
        var summary = string.Join(", ", opponents.Select(o => $"{(o.Name.Length == 0 ? "(name not readable)" : o.Name + (o.Sure ? "" : " ?"))}{(string.IsNullOrWhiteSpace(o.Legend) ? "" : $" ({o.Legend})")}"));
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
        var named = opponents.Where(o => o.Name.Length > 0).ToList();
        var known = named.Count == 0 ? [] : (await api.ScoutAsync(named.Select(o => o.Name), named.Select(o => o.Legend), region, selfElo)).Players;
        var players = new List<ScoutPlayer>();
        foreach (var o in opponents)
        {
            var p = o.Name.Length == 0 ? null : known.FirstOrDefault(k => string.Equals(k.QueryName.Trim(), o.Name.Trim(), StringComparison.OrdinalIgnoreCase));
            p ??= new ScoutPlayer { QueryName = o.Name, CurrentLegend = LegendTitle(o.Legend) };
            if (!p.Found && o.Name.Length > 0 && NameOcr.GenerateOcrFallbacks(o.Name) is { Count: > 0 } fallbacks)
            {
                try
                {
                    var retry = await api.ScoutAsync(fallbacks, fallbacks.Select(_ => o.Legend), region, selfElo);
                    // found under a spelling nobody read: never a sure match
                    if (retry.Players.FirstOrDefault(x => x.Found) is { } hit) { hit.Ambiguous = true; p = hit; }
                }
                catch { }
            }
            // looks that disagreed are a doubt, unless a player with exactly this longer name exists: a misreading would not hit one
            if (p.Found && !o.Sure && !(o.Name.Length >= 8 && string.Equals(p.Name?.Trim(), o.Name.Trim(), StringComparison.OrdinalIgnoreCase))) p.Ambiguous = true;
            players.Add(p);
        }
        return players;
    }

    /// <summary>"WU SHANG" as the site writes it, for a card the site was not asked about.</summary>
    static string? LegendTitle(string? legend) =>
        string.IsNullOrWhiteSpace(legend) ? null : System.Globalization.CultureInfo.InvariantCulture.TextInfo.ToTitleCase(legend.ToLowerInvariant());

    public void Dispose()
    {
        _disposed = true;
        _timer.Dispose();
        _gate.Dispose();
    }
}

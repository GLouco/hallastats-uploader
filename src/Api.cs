using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace HallaStatsUploader;

public sealed record FileMeta(
    [property: JsonPropertyName("sha256")] string Sha256,
    [property: JsonPropertyName("filename")] string Filename,
    [property: JsonPropertyName("sizeBytes")] long SizeBytes,
    [property: JsonPropertyName("modifiedAt")] long ModifiedAt);

public sealed class PreflightUpload
{
    [JsonPropertyName("sha256")] public string Sha256 { get; set; } = "";
    [JsonPropertyName("r2Key")] public string R2Key { get; set; } = "";
    [JsonPropertyName("url")] public string Url { get; set; } = "";
    [JsonPropertyName("headers")] public Dictionary<string, string>? Headers { get; set; }
}
public sealed class Rejected
{
    [JsonPropertyName("sha256")] public string Sha256 { get; set; } = "";
    [JsonPropertyName("reason")] public string Reason { get; set; } = "";
}
public sealed class PreflightResult
{
    [JsonPropertyName("duplicates")] public List<string> Duplicates { get; set; } = new();
    [JsonPropertyName("uploads")] public List<PreflightUpload> Uploads { get; set; } = new();
    [JsonPropertyName("rejected")] public List<Rejected> Rejected { get; set; } = new();
}
public sealed class CompleteResult
{
    [JsonPropertyName("ok")] public bool Ok { get; set; }
    [JsonPropertyName("duplicate")] public bool Duplicate { get; set; }
    [JsonPropertyName("matchId")] public long? MatchId { get; set; }
    [JsonPropertyName("link")] public string? Link { get; set; }
    [JsonPropertyName("queued")] public bool Queued { get; set; }
    [JsonPropertyName("error")] public string? Error { get; set; }
}
public sealed class MeResult
{
    [JsonPropertyName("user")] public MeUser? User { get; set; }
    [JsonPropertyName("profile")] public MeProfile? Profile { get; set; }
    [JsonPropertyName("session")] public MeSession? Session { get; set; }
    [JsonPropertyName("uploaded")] public int Uploaded { get; set; }
}
public sealed class MeUser { [JsonPropertyName("displayName")] public string? DisplayName { get; set; } }
public sealed class MeProfile
{
    [JsonPropertyName("id")] public long Id { get; set; }
    [JsonPropertyName("name")] public string? Name { get; set; }
    [JsonPropertyName("rating")] public int? Rating { get; set; }
    [JsonPropertyName("tier")] public string? Tier { get; set; }
    [JsonPropertyName("region")] public string? Region { get; set; }
    [JsonPropertyName("url")] public string? Url { get; set; }
}
public sealed class MeSession
{
    [JsonPropertyName("active")] public bool Active { get; set; }
    [JsonPropertyName("games")] public int Games { get; set; }
    [JsonPropertyName("wins")] public int Wins { get; set; }
    [JsonPropertyName("losses")] public int Losses { get; set; }
    [JsonPropertyName("delta")] public int? Delta { get; set; }
    [JsonPropertyName("endElo")] public int? EndElo { get; set; }
}
public sealed class RecapStats
{
    [JsonPropertyName("damageDealt")] public int? DamageDealt { get; set; }
    [JsonPropertyName("damageTaken")] public int? DamageTaken { get; set; }
    [JsonPropertyName("accuracy")] public double? Accuracy { get; set; }
    [JsonPropertyName("neutralWinPct")] public double? NeutralWinPct { get; set; }
    [JsonPropertyName("dmgPerOpening")] public double? DmgPerOpening { get; set; }
    [JsonPropertyName("kos")] public int? Kos { get; set; }
    [JsonPropertyName("falls")] public int? Falls { get; set; }
}
public sealed class WeaponStat
{
    [JsonPropertyName("weapon")] public string Weapon { get; set; } = "";
    [JsonPropertyName("name")] public string? Name { get; set; }
    [JsonPropertyName("damage")] public int Damage { get; set; }
    [JsonPropertyName("damageDealt")] public int? DamageDealt { get; set; }
    [JsonPropertyName("accuracy")] public double? Accuracy { get; set; }
    [JsonPropertyName("kos")] public int Kos { get; set; }
    [JsonPropertyName("hits")] public int? Hits { get; set; }
    [JsonPropertyName("uses")] public int? Uses { get; set; }
    [JsonPropertyName("timeHeldMs")] public int? TimeHeldMs { get; set; }
    [JsonPropertyName("timeHeld")] public int? TimeHeld { get; set; }
    [JsonPropertyName("isBest")] public bool IsBest { get; set; }

    [JsonIgnore] public string DisplayName => !string.IsNullOrWhiteSpace(Weapon) ? Weapon : (Name ?? "Weapon");
    [JsonIgnore] public int EffectiveDamage => DamageDealt ?? Damage;
    [JsonIgnore] public double? EffectiveAccuracyPct => Accuracy is double a
        ? (a > 0 && a <= 1.0 ? Math.Round(a * 100.0, 1) : Math.Round(a, 1))
        : (Uses is int u and > 0 && Hits is int h ? Math.Round((double)h / u * 100.0, 1) : null);
}
public sealed class DodgeDirections
{
    [JsonPropertyName("spot")] public double? Spot { get; set; }
    [JsonPropertyName("neutral")] public double? Neutral { get; set; }
    [JsonPropertyName("up")] public double? Up { get; set; }
    [JsonPropertyName("upRight")] public double? UpRight { get; set; }
    [JsonPropertyName("right")] public double? Right { get; set; }
    [JsonPropertyName("downRight")] public double? DownRight { get; set; }
    [JsonPropertyName("down")] public double? Down { get; set; }
    [JsonPropertyName("downLeft")] public double? DownLeft { get; set; }
    [JsonPropertyName("left")] public double? Left { get; set; }
    [JsonPropertyName("upLeft")] public double? UpLeft { get; set; }
    // Relative directional aliases (HallaStats analysis.json uses In / Away / Up and in / Up and away / etc.)
    [JsonPropertyName("in")] public double? In { get; set; }
    [JsonPropertyName("away")] public double? Away { get; set; }
    [JsonPropertyName("upIn")] public double? UpIn { get; set; }
    [JsonPropertyName("upAway")] public double? UpAway { get; set; }
    [JsonPropertyName("downIn")] public double? DownIn { get; set; }
    [JsonPropertyName("downAway")] public double? DownAway { get; set; }
    [JsonPropertyName("total")] public int? Total { get; set; }
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; set; }

    double ReadExtra(params string[] keys)
    {
        if (Extra == null) return 0;
        foreach (var k in keys)
        {
            foreach (var kv in Extra)
            {
                if (string.Equals(kv.Key, k, StringComparison.OrdinalIgnoreCase) && kv.Value.ValueKind == JsonValueKind.Number && kv.Value.TryGetDouble(out var v))
                    return v;
            }
        }
        return 0;
    }

    public (double Spot, double U, double UR, double R, double DR, double D, double DL, double L, double UL, bool RelativeLabels) ToPercentages()
    {
        var hasRel = In != null || Away != null || UpIn != null || UpAway != null || DownIn != null || DownAway != null
            || ReadExtra("Up and in", "Up and away", "Down and in", "Down and away") > 0;

        double spot = Spot ?? Neutral ?? ReadExtra("spot", "neutral");
        double u = Up ?? ReadExtra("u", "up");
        double ur = UpRight ?? UpAway ?? ReadExtra("ur", "up_right", "up-right", "up and away", "up_away", "up-away");
        double r = Right ?? Away ?? ReadExtra("r", "right", "away");
        double dr = DownRight ?? DownAway ?? ReadExtra("dr", "down_right", "down-right", "down and away", "down_away", "down-away");
        double d = Down ?? ReadExtra("d", "down");
        double dl = DownLeft ?? DownIn ?? ReadExtra("dl", "down_left", "down-left", "down and in", "down_in", "down-in");
        double l = Left ?? In ?? ReadExtra("l", "left", "in");
        double ul = UpLeft ?? UpIn ?? ReadExtra("ul", "up_left", "up-left", "up and in", "up_in", "up-in");

        var vals = new[] { spot, u, ur, r, dr, d, dl, l, ul };
        var sum = vals.Sum();
        if (sum <= 0) return (0, 0, 0, 0, 0, 0, 0, 0, 0, hasRel);

        // Normalize ratios (0..1) or raw counts to 0..100 percentages
        if (sum <= 1.05)
            return (spot * 100, u * 100, ur * 100, r * 100, dr * 100, d * 100, dl * 100, l * 100, ul * 100, hasRel);
        if (sum > 105 || (Total is int tot && tot > 0 && Math.Abs(sum - tot) <= 2 && sum < 95))
        {
            var denom = Total is int t && t > sum ? t : sum;
            return (spot / denom * 100, u / denom * 100, ur / denom * 100, r / denom * 100, dr / denom * 100, d / denom * 100, dl / denom * 100, l / denom * 100, ul / denom * 100, hasRel);
        }
        return (spot, u, ur, r, dr, d, dl, l, ul, hasRel);
    }

    public bool HasAnyData()
    {
        var (s, u, ur, r, dr, d, dl, l, ul, _) = ToPercentages();
        return s + u + ur + r + dr + d + dl + l + ul > 0.1;
    }
}
public sealed class RecapPlayer
{
    [JsonPropertyName("slot")] public int? Slot { get; set; }
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("team")] public int? Team { get; set; }
    [JsonPropertyName("isSelf")] public bool IsSelf { get; set; }
    [JsonPropertyName("isMe")] public bool IsMe { get; set; }
    [JsonPropertyName("isTeammate")] public bool IsTeammate { get; set; }
    [JsonPropertyName("won")] public bool? Won { get; set; }
    [JsonPropertyName("legend")] public string? Legend { get; set; }
    [JsonPropertyName("legendIconUrl")] public string? LegendIconUrl { get; set; }
    [JsonPropertyName("score")] public int? Score { get; set; }
    [JsonPropertyName("grade")] public string? Grade { get; set; }
    [JsonPropertyName("badges")] public List<string> Badges { get; set; } = new();
    [JsonPropertyName("stats")] public RecapStats? Stats { get; set; }
    [JsonPropertyName("weaponBreakdown")] public List<WeaponStat> WeaponBreakdown { get; set; } = new();
    [JsonPropertyName("bestWeapon")] public string? BestWeapon { get; set; }
    [JsonPropertyName("dodgeDirections")] public DodgeDirections? DodgeDirections { get; set; }
    [JsonPropertyName("topHabits")] public List<string> TopHabits { get; set; } = new();

    [JsonIgnore] public bool SelfFlag => IsSelf || IsMe;
}
public sealed class RecapResult
{
    [JsonPropertyName("status")] public string Status { get; set; } = "queued";
    [JsonPropertyName("matchId")] public long MatchId { get; set; }
    [JsonPropertyName("link")] public string? Link { get; set; }
    [JsonPropertyName("map")] public string? Map { get; set; }
    [JsonPropertyName("mode")] public string? Mode { get; set; }
    [JsonPropertyName("legend")] public string? Legend { get; set; }
    [JsonPropertyName("legendIconUrl")] public string? LegendIconUrl { get; set; }
    [JsonPropertyName("won")] public bool? Won { get; set; }
    [JsonPropertyName("score")] public int? Score { get; set; }
    [JsonPropertyName("grade")] public string? Grade { get; set; }
    [JsonPropertyName("badges")] public List<string> Badges { get; set; } = new();
    [JsonPropertyName("opponentName")] public string? OpponentName { get; set; }
    [JsonPropertyName("opponentLegend")] public string? OpponentLegend { get; set; }
    [JsonPropertyName("opponentLegendIconUrl")] public string? OpponentLegendIconUrl { get; set; }
    [JsonPropertyName("stats")] public RecapStats? Stats { get; set; }
    [JsonPropertyName("weaponBreakdown")] public List<WeaponStat> WeaponBreakdown { get; set; } = new();
    [JsonPropertyName("bestWeapon")] public string? BestWeapon { get; set; }
    [JsonPropertyName("dodgeDirections")] public DodgeDirections? DodgeDirections { get; set; }
    [JsonPropertyName("topHabits")] public List<string> TopHabits { get; set; } = new();
    [JsonPropertyName("players")] public List<RecapPlayer> Players { get; set; } = new();
}
public sealed class ScoutLegend
{
    [JsonPropertyName("id")] public int Id { get; set; }
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("iconUrl")] public string? IconUrl { get; set; }
    [JsonPropertyName("level")] public int? Level { get; set; }
    [JsonPropertyName("elo")] public int? Elo { get; set; }
    [JsonPropertyName("peakElo")] public int? PeakElo { get; set; }
    [JsonPropertyName("games")] public int? Games { get; set; }
    [JsonPropertyName("winrate")] public double? Winrate { get; set; }
}
public sealed class ScoutH2H
{
    [JsonPropertyName("wins")] public int Wins { get; set; }
    [JsonPropertyName("losses")] public int Losses { get; set; }
}
public sealed class ScoutPredictedElo
{
    [JsonPropertyName("winGain")] public int WinGain { get; set; }
    [JsonPropertyName("lossDrop")] public int LossDrop { get; set; }
}
public sealed class ScoutPlayer
{
    [JsonPropertyName("queryName")] public string QueryName { get; set; } = "";
    [JsonPropertyName("found")] public bool Found { get; set; }
    [JsonPropertyName("ambiguous")] public bool Ambiguous { get; set; }
    [JsonPropertyName("brawlhallaId")] public long? BrawlhallaId { get; set; }
    [JsonPropertyName("name")] public string? Name { get; set; }
    [JsonPropertyName("region")] public string? Region { get; set; }
    [JsonPropertyName("tier")] public string? Tier { get; set; }
    [JsonPropertyName("elo")] public int? Elo { get; set; }
    [JsonPropertyName("peakElo")] public int? PeakElo { get; set; }
    [JsonPropertyName("wins")] public int? Wins { get; set; }
    [JsonPropertyName("losses")] public int? Losses { get; set; }
    [JsonPropertyName("winrate")] public double? Winrate { get; set; }
    [JsonPropertyName("gamesPlayed")] public int? GamesPlayed { get; set; }
    [JsonPropertyName("best2v2Elo")] public int? Best2v2Elo { get; set; }
    [JsonPropertyName("best2v2Peak")] public int? Best2v2Peak { get; set; }
    [JsonPropertyName("topLegends")] public List<ScoutLegend> TopLegends { get; set; } = new();
    [JsonPropertyName("currentLegend")] public string? CurrentLegend { get; set; }
    [JsonPropertyName("currentLegendIconUrl")] public string? CurrentLegendIconUrl { get; set; }
    [JsonPropertyName("onMain")] public bool? OnMain { get; set; }
    [JsonPropertyName("predictedElo")] public ScoutPredictedElo? PredictedElo { get; set; }
    [JsonPropertyName("tags")] public List<string> Tags { get; set; } = new();
    [JsonPropertyName("avgGrade")] public string? AvgGrade { get; set; }
    [JsonPropertyName("avgScore")] public int? AvgScore { get; set; }
    [JsonPropertyName("analyzedMatches")] public int AnalyzedMatches { get; set; }
    [JsonPropertyName("topHabits")] public List<string> TopHabits { get; set; } = new();
    [JsonPropertyName("h2h")] public ScoutH2H? H2H { get; set; }
    [JsonPropertyName("profileUrl")] public string? ProfileUrl { get; set; }
}
public sealed class ScoutResult
{
    [JsonPropertyName("players")] public List<ScoutPlayer> Players { get; set; } = new();
}
public sealed class SessionMatchItem
{
    [JsonPropertyName("id")] public long Id { get; set; }
    [JsonPropertyName("won")] public bool? Won { get; set; }
    [JsonPropertyName("legend")] public string? Legend { get; set; }
    [JsonPropertyName("opponentName")] public string? OpponentName { get; set; }
    [JsonPropertyName("grade")] public string? Grade { get; set; }
    [JsonPropertyName("score")] public int? Score { get; set; }
    [JsonPropertyName("playedAt")] public string? PlayedAt { get; set; }
}
public sealed class SessionResult
{
    [JsonPropertyName("name")] public string? Name { get; set; }
    [JsonPropertyName("brawlhallaId")] public long? BrawlhallaId { get; set; }
    [JsonPropertyName("region")] public string? Region { get; set; }
    [JsonPropertyName("elo")] public int? Elo { get; set; }
    [JsonPropertyName("peakElo")] public int? PeakElo { get; set; }
    [JsonPropertyName("tier")] public string? Tier { get; set; }
    [JsonPropertyName("sessionWins")] public int SessionWins { get; set; }
    [JsonPropertyName("sessionLosses")] public int SessionLosses { get; set; }
    [JsonPropertyName("avgGrade")] public string? AvgGrade { get; set; }
    [JsonPropertyName("avgScore")] public int? AvgScore { get; set; }
    [JsonPropertyName("streak")] public int Streak { get; set; }
    [JsonPropertyName("recentMatches")] public List<SessionMatchItem> RecentMatches { get; set; } = new();
}

public sealed record PreflightRequest(IReadOnlyList<FileMeta> Files);
public sealed record CompleteRequest(string Sha256, string R2Key, string Filename);

/// <summary>Source-generated JSON for the site's API (works in the ahead-of-time compiled Linux build too).</summary>
[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(PreflightRequest))]
[JsonSerializable(typeof(CompleteRequest))]
[JsonSerializable(typeof(PreflightResult))]
[JsonSerializable(typeof(CompleteResult))]
[JsonSerializable(typeof(MeResult))]
sealed partial class ApiJson : JsonSerializerContext;

public sealed class ApiException(string message, HttpStatusCode? status = null) : Exception(message)
{
    public HttpStatusCode? Status { get; } = status;
    public bool Unauthorized => Status == HttpStatusCode.Unauthorized;
}

/// <summary>The site's /api/uploader/* endpoints, plus direct PUT to presigned storage and update downloads.</summary>
public sealed class Api(Func<Config> config)
{
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(60) };
    static readonly HttpClient DownloadHttp = new() { Timeout = TimeSpan.FromMinutes(10) };
    public static readonly string Version = typeof(Api).Assembly.GetName().Version?.ToString(3) ?? "1.0.0";
    static Api()
    {
        var ua = $"HallaStatsDesktop/{Version} (+https://github.com/GLouco/hallastats-uploader)";
        Http.DefaultRequestHeaders.UserAgent.ParseAdd(ua);
        DownloadHttp.DefaultRequestHeaders.UserAgent.ParseAdd(ua);
    }

    HttpRequestMessage Req(HttpMethod m, string path)
    {
        var c = config();
        var r = new HttpRequestMessage(m, c.Site + path);
        r.Headers.Authorization = new AuthenticationHeaderValue("Bearer", c.Token.Trim());
        return r;
    }

    static async Task<T> Read<T>(HttpResponseMessage res, JsonTypeInfo<T> type)
    {
        if (!res.IsSuccessStatusCode)
        {
            string msg = $"HTTP {(int)res.StatusCode}";
            try
            {
                using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
                if (doc.RootElement.TryGetProperty("error", out var e)) msg = e.GetString() ?? msg;
            }
            catch { }
            throw new ApiException(msg, res.StatusCode);
        }
        return (await res.Content.ReadFromJsonAsync(type)) ?? throw new ApiException("Empty answer from the site.");
    }

    public async Task<MeResult> Me(CancellationToken ct = default)
    {
        using var res = await Http.SendAsync(Req(HttpMethod.Get, "/api/uploader/me"), ct);
        return await Read(res, ApiJson.Default.MeResult);
    }

    public async Task<PreflightResult> Preflight(IReadOnlyList<FileMeta> files, CancellationToken ct = default)
    {
        var r = Req(HttpMethod.Post, "/api/uploader/preflight");
        r.Content = JsonContent.Create(new PreflightRequest(files), ApiJson.Default.PreflightRequest);
        using var res = await Http.SendAsync(r, ct);
        return await Read(res, ApiJson.Default.PreflightResult);
    }

    public async Task Put(PreflightUpload u, byte[] bytes, CancellationToken ct = default)
    {
        using var r = new HttpRequestMessage(HttpMethod.Put, u.Url) { Content = new ByteArrayContent(bytes) };
        r.Content.Headers.ContentType = new MediaTypeHeaderValue(u.Headers?.GetValueOrDefault("Content-Type") ?? "application/octet-stream");
        using var res = await Http.SendAsync(r, ct);
        if (!res.IsSuccessStatusCode) throw new ApiException($"Storage upload failed (HTTP {(int)res.StatusCode}).", res.StatusCode);
    }

    public async Task<CompleteResult> Complete(string sha256, string r2Key, string filename, CancellationToken ct = default)
    {
        var r = Req(HttpMethod.Post, "/api/uploader/complete");
        r.Content = JsonContent.Create(new CompleteRequest(sha256, r2Key, filename), ApiJson.Default.CompleteRequest);
        using var res = await Http.SendAsync(r, ct);
        return await Read(res, ApiJson.Default.CompleteResult);
    }

    public async Task<RecapResult> GetRecapAsync(long matchId, CancellationToken ct = default)
    {
        using var res = await Http.SendAsync(Req(HttpMethod.Get, $"/api/uploader/match/{matchId}/recap"), ct);
        return await Read<RecapResult>(res);
    }

    public async Task<ScoutResult> ScoutAsync(
        IEnumerable<string> names,
        IEnumerable<string?>? legends = null,
        string? region = null,
        int? selfElo = null,
        CancellationToken ct = default)
    {
        var nameArr = names.ToList();
        var legArr = legends?.ToList() ?? new List<string?>();
        var pairs = new List<(string Name, string? Legend)>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (var i = 0; i < nameArr.Count && pairs.Count < 4; i++)
        {
            var n = (nameArr[i] ?? "").Trim();
            if (n.Length < 2 || !seen.Add(n)) continue;
            var leg = i < legArr.Count ? (legArr[i] ?? "").Trim() : "";
            pairs.Add((n, leg));
        }
        if (pairs.Count == 0) return new ScoutResult();

        var qs = new List<string>();
        var hasAnyLegend = pairs.Any(p => !string.IsNullOrEmpty(p.Legend));
        foreach (var (n, leg) in pairs)
        {
            qs.Add($"name={Uri.EscapeDataString(n)}");
            if (hasAnyLegend) qs.Add($"legend={Uri.EscapeDataString(leg ?? "")}");
        }
        if (!string.IsNullOrWhiteSpace(region)) qs.Add($"region={Uri.EscapeDataString(region.Trim())}");
        if (selfElo is int elo and > 0) qs.Add($"selfElo={elo}");
        using var res = await Http.SendAsync(Req(HttpMethod.Get, $"/api/uploader/scout?{string.Join("&", qs)}"), ct);
        return await Read<ScoutResult>(res);
    }

    public async Task<SessionResult> GetSessionAsync(CancellationToken ct = default)
    {
        using var res = await Http.SendAsync(Req(HttpMethod.Get, "/api/uploader/session"), ct);
        return await Read<SessionResult>(res);
    }

    /// <summary>A small public text file (GitHub's release JSON, SHA256SUMS.txt). No token is sent.</summary>
    public static async Task<string> GetTextAsync(string url)
    {
        using var res = await Http.GetAsync(url);
        if (!res.IsSuccessStatusCode) throw new ApiException($"HTTP {(int)res.StatusCode}", res.StatusCode);
        return await res.Content.ReadAsStringAsync();
    }

    /// <summary>Stops as soon as more than <paramref name="size"/> bytes arrive. No token is sent.</summary>
    public static async Task DownloadToFileAsync(string url, string destinationPath, long size, CancellationToken ct = default)
    {
        using var res = await DownloadHttp.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!res.IsSuccessStatusCode) throw new ApiException($"Download failed (HTTP {(int)res.StatusCode}).", res.StatusCode);
        await using var src = await res.Content.ReadAsStreamAsync(ct);
        await using var dst = new FileStream(destinationPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true);
        var buf = new byte[81920];
        long got = 0;
        for (int n; (n = await src.ReadAsync(buf, ct)) > 0;)
        {
            if ((got += n) > size) throw new InvalidDataException("the download is bigger than the release says");
            await dst.WriteAsync(buf.AsMemory(0, n), ct);
        }
    }
}

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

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
public sealed class RecapResult
{
    [JsonPropertyName("status")] public string Status { get; set; } = "queued";
    [JsonPropertyName("matchId")] public long MatchId { get; set; }
    [JsonPropertyName("link")] public string? Link { get; set; }
    [JsonPropertyName("map")] public string? Map { get; set; }
    [JsonPropertyName("mode")] public string? Mode { get; set; }
    [JsonPropertyName("legend")] public string? Legend { get; set; }
    [JsonPropertyName("won")] public bool? Won { get; set; }
    [JsonPropertyName("score")] public int? Score { get; set; }
    [JsonPropertyName("grade")] public string? Grade { get; set; }
    [JsonPropertyName("badges")] public List<string> Badges { get; set; } = new();
    [JsonPropertyName("opponentName")] public string? OpponentName { get; set; }
}
public sealed class LatestReleaseResult
{
    [JsonPropertyName("version")] public string Version { get; set; } = "";
    [JsonPropertyName("assetUrl")] public string? AssetUrl { get; set; }
    [JsonPropertyName("sha256")] public string? Sha256 { get; set; }
    [JsonPropertyName("releaseUrl")] public string? ReleaseUrl { get; set; }
}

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

    static async Task<T> Read<T>(HttpResponseMessage res)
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
        return (await res.Content.ReadFromJsonAsync<T>()) ?? throw new ApiException("Empty answer from the site.");
    }

    public async Task<MeResult> Me(CancellationToken ct = default)
    {
        using var res = await Http.SendAsync(Req(HttpMethod.Get, "/api/uploader/me"), ct);
        return await Read<MeResult>(res);
    }

    public async Task<PreflightResult> Preflight(IReadOnlyList<FileMeta> files, CancellationToken ct = default)
    {
        var r = Req(HttpMethod.Post, "/api/uploader/preflight");
        r.Content = JsonContent.Create(new { files });
        using var res = await Http.SendAsync(r, ct);
        return await Read<PreflightResult>(res);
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
        r.Content = JsonContent.Create(new { sha256, r2Key, filename });
        using var res = await Http.SendAsync(r, ct);
        return await Read<CompleteResult>(res);
    }

    public async Task<RecapResult> GetRecapAsync(long matchId, CancellationToken ct = default)
    {
        using var res = await Http.SendAsync(Req(HttpMethod.Get, $"/api/uploader/match/{matchId}/recap"), ct);
        return await Read<RecapResult>(res);
    }

    public async Task<LatestReleaseResult> GetLatestReleaseAsync(CancellationToken ct = default)
    {
        var c = config();
        using var req = new HttpRequestMessage(HttpMethod.Get, $"{c.Site}/api/uploader/latest");
        using var res = await Http.SendAsync(req, ct);
        return await Read<LatestReleaseResult>(res);
    }

    public static async Task DownloadToFileAsync(string url, string destinationPath, CancellationToken ct = default)
    {
        using var res = await DownloadHttp.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!res.IsSuccessStatusCode) throw new ApiException($"Download failed (HTTP {(int)res.StatusCode}).", res.StatusCode);
        await using var src = await res.Content.ReadAsStreamAsync(ct);
        await using var dst = new FileStream(destinationPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true);
        await src.CopyToAsync(dst, ct);
    }
}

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

/// <summary>The site's /api/uploader/* endpoints, plus the direct PUT to the presigned storage URL.</summary>
public sealed class Api(Func<Config> config)
{
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(60) };
    public static readonly string Version = typeof(Api).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";
    static Api() => Http.DefaultRequestHeaders.UserAgent.ParseAdd($"HallaStatsUploader/{Version} (+https://github.com/GLouco/hallastats-uploader)");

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
}

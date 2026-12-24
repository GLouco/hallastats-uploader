using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace HallaStatsUploader;

/// <summary>
/// Looks for a newer release on GitHub (30 s after start, then every 6 h, and on demand). Nothing is downloaded until the
/// user clicks Install &amp; Restart: then the exe goes to %TEMP%, its SHA-256 must match every checksum the release
/// publishes (SHA256SUMS.txt and GitHub's own digest), and only then is it started. The new exe asks this one to quit and
/// takes its place (Installer.TryRelocate). Settings, token and upload history live elsewhere and are not touched.
/// </summary>
sealed class Updater : IDisposable
{
    const string Repo = "GLouco/hallastats-uploader";
    const string AssetName = "HallaStats-Uploader.exe";
    const string SumsName = "SHA256SUMS.txt";
    const long MaxBytes = 400L << 20;
    static readonly TimeSpan InitialDelay = TimeSpan.FromSeconds(30);
    static readonly TimeSpan CheckInterval = TimeSpan.FromHours(6);

    /// <summary>Tests point the app at a server on this PC (http://127.0.0.1:port). Any other address is ignored.</summary>
    static readonly string? TestServer = Loopback(Environment.GetEnvironmentVariable("HALLASTATS_UPDATE_TEST_SERVER"));
    static string LatestUrl => $"{TestServer ?? "https://api.github.com"}/repos/{Repo}/releases/latest";
    static string DownloadPrefix => $"{TestServer ?? "https://github.com"}/{Repo}/releases/download/";
    public static string ReleasePage => $"https://github.com/{Repo}/releases/latest";
    static string WorkDir => Path.Combine(Path.GetTempPath(), "HallaStats-Update");

    readonly Func<Config> _getConfig;
    readonly SemaphoreSlim _gate = new(1, 1);
    readonly System.Threading.Timer _timer;
    volatile bool _disposed;
    string? _announced;
    bool _cleaned;

    public sealed record Release(string Version, string ExeUrl, long Size, string? SumsUrl, string? Digest);
    public sealed record CheckOutcome(Release? Update, string Message);

    /// <summary>The newer release that was found, if any.</summary>
    public Release? Available { get; private set; }

    /// <summary>A scheduled check found a newer version (once per version).</summary>
    public event Action<Release>? UpdateFound;

    public Updater(Func<Config> getConfig)
    {
        _getConfig = getConfig;
        _timer = new System.Threading.Timer(_ => _ = AutoCheckAsync(), null, InitialDelay, CheckInterval);
    }

    async Task AutoCheckAsync()
    {
        if (_disposed) return;
        if (!_cleaned) { _cleaned = true; CleanUp(); }
        if (!_getConfig().AutoUpdate) return;
        var r = (await CheckAsync()).Update;
        if (r == null || _disposed || r.Version == _announced) return;
        _announced = r.Version;
        UpdateFound?.Invoke(r);
    }

    /// <summary>Never throws: offline, a rate limit and a server error only end up in log.txt and the message.</summary>
    public async Task<CheckOutcome> CheckAsync()
    {
        if (_disposed || !await _gate.WaitAsync(0)) return new(Available, "An update check is already running.");
        try
        {
            var r = Parse(await Api.GetTextAsync(LatestUrl));
            if (r == null || !TryParseSemVer(r.Version, out var remote))
            {
                Log.Write("updater: the latest release has no usable download");
                return new(null, "The latest release isn't ready to install yet. Try again later.");
            }
            TryParseSemVer(Api.Version, out var local);
            if (remote <= local)
            {
                Available = null;
                Log.Write($"updater: up to date (running v{Api.Version}, latest {r.Version})");
                return new(null, $"Up to date (v{Api.Version}).");
            }
            Available = r;
            Log.Write($"updater: {r.Version} is available (running v{Api.Version})");
            return new(r, $"Update available ({r.Version}).");
        }
        catch (Exception e)
        {
            Log.Write($"updater: check failed: {e.Message}");
            return new(null, "Couldn't check for updates right now. Try again later.");
        }
        finally { _gate.Release(); }
    }

    /// <summary>Downloads, verifies and starts the update. Returns null when the new version is starting (this app is
    /// about to be asked to quit), or what to tell the user. A file that fails the check is deleted, never run.</summary>
    public async Task<string?> InstallAsync(bool minimized)
    {
        if (Available is not { } r) return "There is no update to install.";
        if (_disposed || !await _gate.WaitAsync(0)) return "An update is already in progress.";
        try
        {
            CleanUp();
            var dir = Directory.CreateDirectory(Path.Combine(WorkDir, Guid.NewGuid().ToString("N"))).FullName;
            var exe = Path.Combine(dir, AssetName);
            Log.Write($"updater: downloading {r.Version}");

            var expected = new List<string>();
            if (r.SumsUrl != null)
                expected.Add(HashFromSums(await Api.GetTextAsync(r.SumsUrl)) ?? throw new InvalidDataException($"{SumsName} has no checksum for {AssetName}"));
            if (r.Digest != null) expected.Add(r.Digest);
            if (expected.Count == 0) throw new InvalidDataException("the release has no checksum");

            await Api.DownloadToFileAsync(r.ExeUrl, exe, r.Size);

            // Open until the new process has started, so nothing can swap the file between the check and the start
            using var held = new FileStream(exe, FileMode.Open, FileAccess.Read, FileShare.Read);
            var actual = Convert.ToHexStringLower(await SHA256.HashDataAsync(held));
            if (held.Length != r.Size || expected.Any(h => h != actual))
            {
                held.Dispose();
                CleanUp();
                Log.Write($"updater: SHA-256 mismatch for {r.Version}, download deleted (got {actual})");
                return "The download didn't match its checksum, so it was deleted and nothing was installed. Try again later.";
            }
            if (_disposed) return "HallaStats Desktop is closing.";

            Log.Write($"updater: {r.Version} verified, starting it");
            var psi = new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = dir };
            psi.ArgumentList.Add(Installer.UpdateFlag);
            if (minimized) psi.ArgumentList.Add("--minimized");
            using var p = Process.Start(psi);
            // It asks us to quit within moments. Still here after a while: it couldn't start or gave up.
            var started = p != null && !await ExitedEarly(p);
            return started ? null : "The new version couldn't start, so nothing was changed. Details are in log.txt.";
        }
        catch (Exception e)
        {
            Log.Write($"updater: install failed: {e.Message}");
            return "The update couldn't be downloaded, so nothing was changed. Try again later.";
        }
        finally { if (!_disposed) _gate.Release(); }
    }

    static async Task<bool> ExitedEarly(Process p)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        try { await p.WaitForExitAsync(cts.Token); return true; }
        catch (OperationCanceledException) { return false; }
    }

    /// <summary>Removes downloads of earlier updates. The one that is still running is skipped.</summary>
    public static void CleanUp()
    {
        try
        {
            if (!Directory.Exists(WorkDir)) return;
            foreach (var d in Directory.GetDirectories(WorkDir))
                try { Directory.Delete(d, recursive: true); } catch { }
        }
        catch { }
    }

    /// <summary>GitHub's release JSON. Null when the exe or every checksum is missing, or a link leads anywhere but this
    /// repository's own release downloads.</summary>
    static Release? Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var tag = root.GetProperty("tag_name").GetString() ?? "";
        if (!TryParseSemVer(tag, out var v)) return null;
        string? exe = null, sums = null, digest = null;
        long size = 0;
        foreach (var a in root.GetProperty("assets").EnumerateArray())
        {
            var url = a.GetProperty("browser_download_url").GetString() ?? "";
            if (!url.StartsWith(DownloadPrefix, StringComparison.Ordinal)) continue;
            var name = a.GetProperty("name").GetString();
            if (name == SumsName) sums = url;
            if (name != AssetName) continue;
            exe = url;
            size = a.GetProperty("size").GetInt64();
            if (a.TryGetProperty("digest", out var d) && d.GetString() is { } s && s.StartsWith("sha256:")) digest = Hash(s[7..]);
        }
        return exe == null || size is <= 0 or > MaxBytes || (sums ?? digest) == null ? null : new($"v{v.ToString(3)}", exe, size, sums, digest);
    }

    static string? HashFromSums(string text) =>
        text.Split('\n').Select(l => l.Trim().Split((char[]?)null, 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .Where(p => p.Length == 2 && p[1].TrimStart('*') == AssetName).Select(p => Hash(p[0])).FirstOrDefault();

    static string? Hash(string s) => Regex.IsMatch(s, "^[0-9a-fA-F]{64}$") ? s.ToLowerInvariant() : null;

    /// <summary>Plain releases only (v1.2.3): a beta tag is never offered.</summary>
    static bool TryParseSemVer(string? raw, out Version version)
    {
        var m = Regex.Match(raw ?? "", @"^v?(\d{1,6})\.(\d{1,6})\.(\d{1,6})$");
        version = m.Success ? new Version(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), int.Parse(m.Groups[3].Value)) : new Version(0, 0, 0);
        return m.Success;
    }

    static string? Loopback(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == "http" && u.Host == "127.0.0.1" ? $"http://127.0.0.1:{u.Port}" : null;

    public void Dispose()
    {
        _disposed = true;
        _timer.Dispose();
    }
}

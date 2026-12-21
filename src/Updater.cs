using System.Diagnostics;
using System.Security.Cryptography;

namespace HallaStatsUploader;

/// <summary>
/// Checks GET https://hallastats.app/api/uploader/latest on a schedule (+30s startup, every 6h) and on demand.
/// Downloads newer releases to %LocalAppData%\HallaStats\update\HallaStats-Uploader.exe, strictly verifies
/// SHA-256 against the endpoint's sha256 hash, and launches the verified exe so Installer.TryRelocate() swaps it in.
/// </summary>
sealed class Updater : IDisposable
{
    static readonly TimeSpan InitialDelay = TimeSpan.FromSeconds(30);
    static readonly TimeSpan CheckInterval = TimeSpan.FromHours(6);

    readonly Func<Config> _getConfig;
    readonly Api _api;
    readonly SemaphoreSlim _gate = new(1, 1);
    readonly System.Threading.Timer _timer;
    bool _disposed;

    public string? ReadyVersion { get; private set; }
    public string? ReadyExePath { get; private set; }
    public bool HasReadyUpdate => !string.IsNullOrWhiteSpace(ReadyExePath) && File.Exists(ReadyExePath);

    public event Action<string>? UpdateReady;

    public Updater(Func<Config> getConfig, Api api)
    {
        _getConfig = getConfig;
        _api = api;
        _timer = new System.Threading.Timer(_ =>
        {
            if (_getConfig().AutoUpdate) _ = CheckAsync(userInitiated: false);
        }, null, InitialDelay, CheckInterval);
    }

    public sealed record CheckOutcome(bool UpdateAvailable, string Message, string? Version = null);

    public async Task<CheckOutcome> CheckAsync(bool userInitiated)
    {
        if (_disposed) return new(false, "Shutting down.");
        if (!await _gate.WaitAsync(0)) return new(false, "Update check already in progress.");
        try
        {
            var latest = await _api.GetLatestReleaseAsync();
            if (!TryParseSemVer(latest.Version, out var remoteVer))
                return new(false, $"Could not parse remote version '{latest.Version}'.");

            var localVer = TryParseSemVer(Api.Version, out var v) ? v : new Version(1, 0, 0);
            Log.Write($"updater: local=v{localVer} remote=v{remoteVer}");

            if (remoteVer <= localVer)
                return new(false, $"You're up to date (v{Api.Version}).");

            var verLabel = latest.Version.StartsWith('v') ? latest.Version : "v" + latest.Version;
            if (string.IsNullOrWhiteSpace(latest.AssetUrl) || string.IsNullOrWhiteSpace(latest.Sha256) || latest.Sha256.Length != 64)
                return new(false, $"Update {verLabel} found, but release hash/asset is not ready yet.");

            var updateDir = Path.Combine(Installer.Dir, "update");
            Directory.CreateDirectory(updateDir);
            var finalPath = Path.Combine(updateDir, "HallaStats-Uploader.exe");
            var partPath = finalPath + ".part";

            // Reuse already-downloaded & verified copy if present
            if (File.Exists(finalPath) && VerifySha256(finalPath, latest.Sha256))
            {
                ReadyVersion = verLabel;
                ReadyExePath = finalPath;
                if (!userInitiated) UpdateReady?.Invoke(verLabel);
                return new(true, $"HallaStats Desktop {verLabel} is downloaded and SHA-256 verified.", verLabel);
            }

            Log.Write($"updater: downloading {verLabel} from {latest.AssetUrl}");
            await Api.DownloadToFileAsync(latest.AssetUrl, partPath);

            if (!VerifySha256(partPath, latest.Sha256))
            {
                try { File.Delete(partPath); } catch { }
                Log.Write($"updater: SHA-256 mismatch for {verLabel}! Download discarded.");
                return new(false, $"Update {verLabel} failed SHA-256 verification and was discarded.");
            }

            File.Move(partPath, finalPath, overwrite: true);
            ReadyVersion = verLabel;
            ReadyExePath = finalPath;
            Log.Write($"updater: verified {verLabel} ready at {finalPath}");
            if (!userInitiated) UpdateReady?.Invoke(verLabel);
            return new(true, $"HallaStats Desktop {verLabel} is downloaded and SHA-256 verified.", verLabel);
        }
        catch (Exception ex)
        {
            Log.Write($"updater: check failed: {ex.Message}");
            return new(false, $"Update check failed: {ex.Message}");
        }
        finally
        {
            _gate.Release();
        }
    }

    public bool ApplyPendingUpdate()
    {
        if (!HasReadyUpdate) return false;
        try
        {
            Log.Write($"updater: launching verified update {ReadyVersion} ({ReadyExePath})");
            Process.Start(new ProcessStartInfo(ReadyExePath!)
            {
                UseShellExecute = false,
                WorkingDirectory = Path.GetDirectoryName(ReadyExePath!) ?? Installer.Dir,
            });
            return true;
        }
        catch (Exception ex)
        {
            Log.Write($"updater: failed to launch update: {ex.Message}");
            return false;
        }
    }

    static bool VerifySha256(string filePath, string expectedHex)
    {
        try
        {
            using var fs = File.OpenRead(filePath);
            var actual = Convert.ToHexStringLower(SHA256.HashData(fs));
            return string.Equals(actual, expectedHex.Trim(), StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    public static bool TryParseSemVer(string? raw, out Version version)
    {
        version = new Version(0, 0, 0);
        if (string.IsNullOrWhiteSpace(raw)) return false;
        var clean = raw.Trim().TrimStart('v', 'V').Split('-', '+')[0];
        return Version.TryParse(clean, out var parsed) && (version = new Version(parsed.Major, Math.Max(0, parsed.Minor), Math.Max(0, parsed.Build))) != null;
    }

    public void Dispose()
    {
        _disposed = true;
        _timer.Dispose();
        _gate.Dispose();
    }
}

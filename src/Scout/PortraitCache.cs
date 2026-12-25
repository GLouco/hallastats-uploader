using System.Collections.Concurrent;

namespace HallaStatsUploader.Scout;

/// <summary>
/// Lightweight disk + in-memory cache for HallaStats legend face portraits (%LocalAppData%\HallaStats\cache\legends\).
/// Loads PNG bytes into MemoryStream-backed Images so files are never locked and cards repaint crisply with zero flicker.
/// </summary>
static class PortraitCache
{
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10) };
    static readonly ConcurrentDictionary<string, Image> Mem = new(StringComparer.OrdinalIgnoreCase);
    static readonly ConcurrentDictionary<string, Task<Image?>> Inflight = new(StringComparer.OrdinalIgnoreCase);

    static PortraitCache() => Http.DefaultRequestHeaders.UserAgent.ParseAdd($"HallaStatsDesktop/{Api.Version}");

    public static string CacheDir => Path.Combine(Installer.Dir, "cache", "legends");

    /// <summary>Fast non-blocking lookup: checks memory first, then local disk cache.</summary>
    public static Image? TryGetCached(string? iconUrl)
    {
        if (string.IsNullOrWhiteSpace(iconUrl)) return null;
        if (Mem.TryGetValue(iconUrl, out var hit)) return hit;

        var local = LocalPathFor(iconUrl);
        if (local != null && File.Exists(local))
        {
            var img = LoadImageFromBytes(File.ReadAllBytes(local));
            if (img != null)
            {
                Mem[iconUrl] = img;
                return img;
            }
        }
        return null;
    }

    /// <summary>A portrait that an earlier match already brought to this PC, found by legend name. Never downloads.</summary>
    public static string? KnownUrlFor(string? legend)
    {
        if (string.IsNullOrWhiteSpace(legend)) return null;
        var name = string.Concat(legend.ToLowerInvariant().Replace('ö', 'o').Where(char.IsAsciiLetter));
        return name.Length == 0 ? null : $"https://hallastats.app/legends/{name}.png";
    }

    public static Task<Image?> GetOrDownloadAsync(string? iconUrl)
    {
        if (string.IsNullOrWhiteSpace(iconUrl)) return Task.FromResult<Image?>(null);
        var cached = TryGetCached(iconUrl);
        if (cached != null) return Task.FromResult<Image?>(cached);
        return Inflight.GetOrAdd(iconUrl, FetchCoreAsync);
    }

    public static Task PrefetchForPlayersAsync(IEnumerable<ScoutPlayer> players, Action? onAnyDownloaded = null)
    {
        var urls = players.SelectMany(p =>
            p.TopLegends.Take(3).Select(l => l.IconUrl).Prepend(p.CurrentLegendIconUrl));
        return PrefetchUrlsAsync(urls, onAnyDownloaded);
    }

    public static async Task PrefetchUrlsAsync(IEnumerable<string?> iconUrls, Action? onAnyDownloaded = null)
    {
        var urls = iconUrls
            .Where(u => !string.IsNullOrWhiteSpace(u) && TryGetCached(u) == null)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (urls.Count == 0) return;

        var downloaded = false;
        await Task.WhenAll(urls.Select(async u =>
        {
            var img = await GetOrDownloadAsync(u);
            if (img != null) downloaded = true;
        }));
        if (downloaded) onAnyDownloaded?.Invoke();
    }

    static async Task<Image?> FetchCoreAsync(string iconUrl)
    {
        try
        {
            var bytes = await Http.GetByteArrayAsync(iconUrl);
            var img = LoadImageFromBytes(bytes);
            if (img == null) return null;

            Mem[iconUrl] = img;
            var local = LocalPathFor(iconUrl);
            if (local != null)
            {
                try
                {
                    Directory.CreateDirectory(CacheDir);
                    var tmp = local + ".tmp";
                    await File.WriteAllBytesAsync(tmp, bytes);
                    File.Move(tmp, local, overwrite: true);
                }
                catch { }
            }
            return img;
        }
        catch (Exception ex)
        {
            Log.Write($"portrait fetch failed ({iconUrl}): {ex.Message}");
            return null;
        }
        finally
        {
            Inflight.TryRemove(iconUrl, out _);
        }
    }

    static Image? LoadImageFromBytes(byte[] bytes)
    {
        try
        {
            if (bytes.Length < 16) return null;
            using var ms = new MemoryStream(bytes);
            using var raw = Image.FromStream(ms);
            return new Bitmap(raw); // decoupled copy so stream can be disposed safely
        }
        catch
        {
            return null;
        }
    }

    static string? LocalPathFor(string iconUrl)
    {
        if (!Uri.TryCreate(iconUrl, UriKind.Absolute, out var uri)) return null;
        var name = Path.GetFileName(uri.AbsolutePath);
        if (string.IsNullOrWhiteSpace(name)) return null;
        var safe = new string(name.Where(c => char.IsLetterOrDigit(c) || c is '.' or '_' or '-').ToArray());
        return safe.Length > 0 ? Path.Combine(CacheDir, safe) : null;
    }
}

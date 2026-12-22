using System.Text.Json;
using System.Text.Json.Serialization;

namespace HallaStatsUploader;

/// <summary>Settings + local state in %APPDATA%\HallaStatsUploader (override with HALLASTATS_UPLOADER_HOME for tests).</summary>
public sealed class Config
{
    public const string DefaultSite = "https://hallastats.app";

    public string Token { get; set; } = "";
    public string ReplayFolder { get; set; } = DefaultReplayFolder();
    public string SiteUrl { get; set; } = DefaultSite;
    public bool Paused { get; set; }
    /// <summary>Start with Windows (HKCU Run entry). Turned on by the first run; the tray menu turns it off for good.</summary>
    public bool StartWithWindows { get; set; }
    /// <summary>False until the first run has applied the Start-with-Windows default (so a later "off" is never undone).</summary>
    public bool AutoStartInitialized { get; set; }
    public bool Notifications { get; set; } = true;
    /// <summary>True once the files that were already in the folder have been recorded (they're never auto-uploaded).</summary>
    public bool BaselineDone { get; set; }

    /// <summary>Where Brawlhalla writes replays: %USERPROFILE%\BrawlhallaReplays on a normal install. A few other spots
    /// (Documents / OneDrive-redirected folders) are checked too; the first that exists wins. Settings has a folder picker
    /// for anything else.</summary>
    public static string DefaultReplayFolder() => ReplayFolderCandidates().FirstOrDefault(Directory.Exists) ?? ReplayFolderCandidates().First();

    public static IEnumerable<string> ReplayFolderCandidates()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (OperatingSystem.IsLinux())
        {
            foreach (var p in LinuxReplayFolders.Candidates(home)) yield return p;
            yield break;
        }
        yield return Path.Combine(home, "BrawlhallaReplays");
        var docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        if (!string.IsNullOrEmpty(docs)) yield return Path.Combine(docs, "BrawlhallaReplays");
        var oneDrive = Environment.GetEnvironmentVariable("OneDrive");
        if (!string.IsNullOrEmpty(oneDrive)) yield return Path.Combine(oneDrive, "BrawlhallaReplays");
    }

    public static string Home
    {
        get
        {
            var o = Environment.GetEnvironmentVariable("HALLASTATS_UPLOADER_HOME");
            var dir = string.IsNullOrWhiteSpace(o)
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "HallaStatsUploader")
                : o;
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    static string FilePath => Path.Combine(Home, "config.json");
    public static Config Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var c = JsonSerializer.Deserialize(File.ReadAllText(FilePath), StoreJson.Default.Config) ?? new Config();
                if (string.IsNullOrWhiteSpace(c.ReplayFolder)) c.ReplayFolder = DefaultReplayFolder();
                return c;
            }
        }
        catch (Exception e) { Log.Write($"config unreadable, using defaults: {e.Message}"); }
        return new Config();
    }

    public void Save() => AtomicFile.Write(FilePath, JsonSerializer.Serialize(this, StoreJson.Default.Config));

    public string Site => (string.IsNullOrWhiteSpace(SiteUrl) ? DefaultSite : SiteUrl).TrimEnd('/');
}

/// <summary>uploaded-hashes.json: SHA-256 of every file uploaded (or found already on the site), plus the baseline
/// (path|size|mtime of files that were there before setup), so a restart never uploads anything twice.</summary>
public sealed class State
{
    public HashSet<string> Uploaded { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public HashSet<string> Baseline { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public int UploadedCount { get; set; }
    public DateTime? LastUploadUtc { get; set; }

    static string FilePath => Path.Combine(Config.Home, "uploaded-hashes.json");
    static readonly object Gate = new();

    public static State Load()
    {
        try
        {
            if (File.Exists(FilePath)) return JsonSerializer.Deserialize(File.ReadAllText(FilePath), StoreJson.Default.State) ?? new State();
        }
        catch (Exception e) { Log.Write($"state unreadable, starting empty: {e.Message}"); }
        return new State();
    }

    public void Save()
    {
        lock (Gate) AtomicFile.Write(FilePath, JsonSerializer.Serialize(this, StoreJson.Default.State));
    }

    public static string FileKey(FileInfo f) => $"{f.FullName}|{f.Length}|{f.LastWriteTimeUtc.Ticks}";
}

/// <summary>Source-generated JSON for the local files (works in the ahead-of-time compiled Linux build too).</summary>
[JsonSourceGenerationOptions(WriteIndented = true, DefaultIgnoreCondition = JsonIgnoreCondition.Never)]
[JsonSerializable(typeof(Config))]
[JsonSerializable(typeof(State))]
sealed partial class StoreJson : JsonSerializerContext;

/// <summary>Brawlhalla (Steam app 291550) runs through Proton on Linux, so its "user folder" is inside the Proton prefix
/// of whichever Steam library the game is installed in.</summary>
static class LinuxReplayFolders
{
    const string InPrefix = "steamapps/compatdata/291550/pfx";

    public static IEnumerable<string> Candidates(string home)
    {
        string[] roots =
        [
            Path.Combine(home, ".local/share/Steam"),
            Path.Combine(home, ".steam/steam"),
            Path.Combine(home, ".var/app/com.valvesoftware.Steam/.local/share/Steam"), // Flatpak
            Path.Combine(home, "snap/steam/common/.local/share/Steam"),
        ];
        var libraries = roots.SelectMany(r => Libraries(r).Prepend(r)).Distinct().ToList();
        // libraries where the game has already run come first, so the default is right even before the first replay
        foreach (var lib in libraries.OrderByDescending(l => Directory.Exists(Path.Combine(l, InPrefix))))
            yield return Path.Combine(lib, InPrefix, "drive_c/users/steamuser/BrawlhallaReplays");
        yield return Path.Combine(home, ".wine/drive_c/users", Environment.UserName, "BrawlhallaReplays");
        yield return Path.Combine(home, "BrawlhallaReplays");
    }

    /// <summary>Extra Steam libraries (other drives, SD cards) listed in libraryfolders.vdf.</summary>
    static IEnumerable<string> Libraries(string root)
    {
        string text;
        try { text = File.ReadAllText(Path.Combine(root, "steamapps/libraryfolders.vdf")); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
        return System.Text.RegularExpressions.Regex.Matches(text, "\"path\"\\s+\"([^\"]+)\"")
            .Select(m => m.Groups[1].Value.Replace("\\\\", "\\")).ToList();
    }
}

static class AtomicFile
{
    public static void Write(string path, string text)
    {
        var tmp = path + ".tmp";
        if (OperatingSystem.IsWindows()) File.WriteAllText(tmp, text);
        else
        {
            // config.json holds the upload token: readable by this user only
            File.Delete(tmp);
            using var s = new FileStream(tmp, new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite });
            s.Write(System.Text.Encoding.UTF8.GetBytes(text));
        }
        File.Move(tmp, path, overwrite: true);
    }
}

static class Log
{
    static readonly object Gate = new();
    public static void Write(string msg)
    {
        try
        {
            lock (Gate)
            {
                var path = Path.Combine(Config.Home, "log.txt");
                if (File.Exists(path) && new FileInfo(path).Length > 512 * 1024) File.Move(path, path + ".old", overwrite: true);
                File.AppendAllText(path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {msg}{Environment.NewLine}");
            }
        }
        catch { }
    }
}

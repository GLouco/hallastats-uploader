using System.Diagnostics;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace HallaStatsUploader;

/// <summary>
/// Shared lazy CoreWebView2Environment (%LocalAppData%\HallaStats\WebView2) so MainForm and OverlayForm share the
/// exact same hs_discord auth session, localStorage, and cache. Also configures User-Agent, NewWindowRequested,
/// and the hallastats.app -> C# one-click auto-pairing bridge.
/// </summary>
static class WebHost
{
    static readonly SemaphoreSlim EnvGate = new(1, 1);
    static CoreWebView2Environment? _env;

    public static string UserDataFolder => Path.Combine(Installer.Dir, "WebView2");

    public static async Task<CoreWebView2Environment> GetEnvironmentAsync()
    {
        if (_env != null) return _env;
        await EnvGate.WaitAsync();
        try
        {
            if (_env != null) return _env;
            Directory.CreateDirectory(UserDataFolder);
            _env = await CoreWebView2Environment.CreateAsync(browserExecutableFolder: null, userDataFolder: UserDataFolder);
            Log.Write($"webview2 environment ready ({_env.BrowserVersionString})");
            return _env;
        }
        finally
        {
            EnvGate.Release();
        }
    }

    public static async Task InitializeAsync(
        WebView2 view,
        Func<Config> getConfig,
        bool isOverlay,
        Action<string>? onTokenReceived = null,
        Action<string>? onOpenMainPath = null,
        Action? onCloseOverlay = null)
    {
        var env = await GetEnvironmentAsync();
        await view.EnsureCoreWebView2Async(env);
        var core = view.CoreWebView2;
        var settings = core.Settings;

        var suffix = isOverlay
            ? $" HallaStatsDesktop/{Api.Version} HallaStatsDesktopOverlay"
            : $" HallaStatsDesktop/{Api.Version}";
        if (!settings.UserAgent.Contains("HallaStatsDesktop/", StringComparison.Ordinal))
            settings.UserAgent = settings.UserAgent + suffix;

        settings.IsStatusBarEnabled = false;
        settings.AreDefaultContextMenusEnabled = true;
        settings.AreDevToolsEnabled = Debugger.IsAttached;

        core.NewWindowRequested += (_, e) =>
        {
            e.Handled = true;
            if (string.IsNullOrWhiteSpace(e.Uri)) return;
            var cfg = getConfig();
            if (ShouldStayInApp(e.Uri, cfg.Site))
            {
                core.Navigate(e.Uri);
                return;
            }
            OpenExternal(e.Uri);
        };

        core.WebMessageReceived += (_, e) =>
        {
            try
            {
                var cfg = getConfig();
                if (!IsSameOrigin(e.Source, cfg.Site)) return;
                using var doc = JsonDocument.Parse(e.WebMessageAsJson);
                if (!doc.RootElement.TryGetProperty("type", out var typeEl)) return;
                var type = typeEl.GetString();

                if (type == "setToken" && doc.RootElement.TryGetProperty("token", out var tokEl))
                {
                    var token = (tokEl.GetString() ?? "").Trim();
                    if (!token.StartsWith("hsu_", StringComparison.Ordinal) || token.Length < 10 || token.Length > 120)
                    {
                        core.PostWebMessageAsJson("""{"type":"paired","ok":false,"error":"Invalid token format"}""");
                        return;
                    }
                    onTokenReceived?.Invoke(token);
                    core.PostWebMessageAsJson("""{"type":"paired","ok":true}""");
                    core.PostWebMessageAsJson("""{"type":"uploaderStatus","hasToken":true}""");
                    Log.Write("desktop auto-pairing: upload token received from webview2");
                }
                else if (type == "openMain" && doc.RootElement.TryGetProperty("path", out var pathEl))
                {
                    var path = pathEl.GetString();
                    if (!string.IsNullOrWhiteSpace(path) && path.StartsWith('/'))
                        onOpenMainPath?.Invoke(path);
                }
                else if (type == "closeOverlay")
                {
                    onCloseOverlay?.Invoke();
                }
                else if (type == "getUploaderStatus")
                {
                    var hasToken = !string.IsNullOrWhiteSpace(cfg.Token);
                    core.PostWebMessageAsJson(JsonSerializer.Serialize(new { type = "uploaderStatus", hasToken }));
                }
            }
            catch (Exception ex)
            {
                Log.Write($"webview message error: {ex.Message}");
            }
        };

        void PushUploaderStatus()
        {
            try
            {
                var cfg = getConfig();
                if (!IsSameOrigin(core.Source, cfg.Site)) return;
                var hasToken = !string.IsNullOrWhiteSpace(cfg.Token);
                core.PostWebMessageAsJson(JsonSerializer.Serialize(new { type = "uploaderStatus", hasToken }));
            }
            catch { }
        }

        core.DOMContentLoaded += (_, _) => PushUploaderStatus();
        core.NavigationCompleted += (_, _) => PushUploaderStatus();
    }

    /// <summary>
    /// Keeps the splash over the web view until the first page has its content, and brings it back with "Try again" when the site cannot be
    /// reached. Pages the site itself answers with, a 404 for example, are shown as they are.
    /// </summary>
    public static void BindSplash(CoreWebView2 core, SplashPanel splash)
    {
        var browserError = false;
        core.NavigationStarting += (_, _) => { if (splash.Visible) splash.ShowLoading("Loading…"); };
        core.ContentLoading += (_, e) => browserError = e.IsErrorPage;
        core.DOMContentLoaded += (_, _) => { if (!browserError) splash.Visible = false; };
        core.NavigationCompleted += (_, e) =>
        {
            if (e.WebErrorStatus == CoreWebView2WebErrorStatus.OperationCanceled) return; // another navigation took over
            if (e.IsSuccess || !browserError) { splash.Visible = false; return; }
            Log.Write($"webview navigation failed: {e.WebErrorStatus}");
            splash.ShowProblem("Can't reach HallaStats", "Check your internet connection. New replays are kept and upload by themselves when it is back.");
        };
    }

    public static void ShowStartFailure(SplashPanel splash, Exception ex) => splash.ShowProblem(
        ex is WebView2RuntimeNotFoundException ? "WebView2 is missing" : "Couldn't open HallaStats here",
        ex is WebView2RuntimeNotFoundException
            ? "Install the Microsoft Edge WebView2 Runtime to see HallaStats in this window. Uploads and the in-game panels work without it."
            : $"The Microsoft Edge WebView2 Runtime did not start: {ex.Message}");

    public static async Task TrySuspendAsync(WebView2? view)
    {
        if (view == null || view.IsDisposed || view.CoreWebView2 == null) return;
        try { await view.CoreWebView2.TrySuspendAsync(); }
        catch { }
    }

    public static string BuildUrl(string site, string pathOrUrl)
    {
        if (Uri.TryCreate(pathOrUrl, UriKind.Absolute, out var abs) && (abs.Scheme == "https" || abs.Scheme == "http"))
            return abs.ToString();
        var clean = string.IsNullOrWhiteSpace(pathOrUrl) ? "/" : (pathOrUrl.StartsWith('/') ? pathOrUrl : "/" + pathOrUrl);
        return site.TrimEnd('/') + clean;
    }

    static bool ShouldStayInApp(string url, string site)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var target)) return false;
        if (IsSameOrigin(url, site)) return true;
        var host = target.Host.ToLowerInvariant();
        // Keep Discord OAuth flow inside WebView2 so the hs_discord cookie lands in the shared WebView2 jar
        if ((host == "discord.com" || host.EndsWith(".discord.com") || host == "discordapp.com") &&
            (target.AbsolutePath.StartsWith("/oauth2", StringComparison.OrdinalIgnoreCase) ||
             target.AbsolutePath.StartsWith("/login", StringComparison.OrdinalIgnoreCase)))
            return true;
        return false;
    }

    static bool IsSameOrigin(string? url, string site)
    {
        if (string.IsNullOrWhiteSpace(url)) return false;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var a) || !Uri.TryCreate(site, UriKind.Absolute, out var b))
            return false;
        return string.Equals(a.Scheme, b.Scheme, StringComparison.OrdinalIgnoreCase)
            && string.Equals(a.Host, b.Host, StringComparison.OrdinalIgnoreCase)
            && a.Port == b.Port;
    }

    public static void OpenExternal(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
    }
}

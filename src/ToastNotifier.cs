using Microsoft.Toolkit.Uwp.Notifications;

namespace HallaStatsUploader;

/// <summary>
/// Native Windows 10/11 interactive Toast Notifications (with automatic fallback to tray balloon tips).
/// Clicking a post-match recap toast opens /match/{id} inside MainForm; clicking an update toast installs it and restarts.
/// </summary>
sealed class ToastNotifier : IDisposable
{
    readonly Action<string> _onOpenPath;
    readonly Action _onApplyUpdate;
    bool _registered;

    public ToastNotifier(Action<string> onOpenPath, Action onApplyUpdate)
    {
        _onOpenPath = onOpenPath;
        _onApplyUpdate = onApplyUpdate;
        try
        {
            ToastNotificationManagerCompat.OnActivated += HandleActivation;
            _registered = true;
        }
        catch (Exception ex)
        {
            Log.Write($"toast activation hook unavailable: {ex.Message}");
        }
    }

    void HandleActivation(ToastNotificationActivatedEventArgsCompat e)
    {
        try
        {
            var args = ToastArguments.Parse(e.Argument);
            if (!args.TryGetValue("action", out var action)) return;
            if (action == "openMatch" && args.TryGetValue("path", out var path) && !string.IsNullOrWhiteSpace(path))
                _onOpenPath(path);
            else if (action == "applyUpdate")
                _onApplyUpdate();
        }
        catch (Exception ex)
        {
            Log.Write($"toast click handler error: {ex.Message}");
        }
    }

    public void ShowMatchRecap(RecapResult r, Action<string, string>? fallbackBalloon = null)
    {
        var resultWord = r.Won switch { true => "Victory", false => "Defeat", null => "Match Ready" };
        var headParts = new List<string> { resultWord };
        if (!string.IsNullOrWhiteSpace(r.Legend)) headParts.Add(r.Legend!);
        if (!string.IsNullOrWhiteSpace(r.Grade))
            headParts.Add(r.Score is int sc ? $"Grade {r.Grade} ({sc})" : $"Grade {r.Grade}");
        var title = string.Join(" · ", headParts);

        var bodyParts = new List<string>();
        if (!string.IsNullOrWhiteSpace(r.OpponentName)) bodyParts.Add($"vs {r.OpponentName}");
        if (!string.IsNullOrWhiteSpace(r.Map)) bodyParts.Add(r.Map!);
        var topBadge = r.Badges?.FirstOrDefault(b => !string.IsNullOrWhiteSpace(b));
        if (!string.IsNullOrWhiteSpace(topBadge)) bodyParts.Add(topBadge!);
        var body = bodyParts.Count > 0 ? string.Join(" · ", bodyParts) : "Full replay analysis is ready on HallaStats.";

        var path = !string.IsNullOrWhiteSpace(r.Link) ? r.Link! : $"/match/{r.MatchId}";
        try
        {
            new ToastContentBuilder()
                .AddArgument("action", "openMatch")
                .AddArgument("path", path)
                .AddText(title)
                .AddText(body)
                .AddButton(new ToastButton()
                    .SetContent("View Match")
                    .AddArgument("action", "openMatch")
                    .AddArgument("path", path))
                .Show();
        }
        catch (Exception ex)
        {
            Log.Write($"native toast failed, using tray balloon: {ex.Message}");
            fallbackBalloon?.Invoke(title, body);
        }
    }

    /// <summary>The setup result, for when the main window isn't open. Clicking it opens the player's own replays.</summary>
    public void ShowSetupResult(string title, string body, Action<string, string>? fallbackBalloon = null)
    {
        try
        {
            new ToastContentBuilder()
                .AddArgument("action", "openMatch")
                .AddArgument("path", "/matches?view=mine")
                .AddText(title)
                .AddText(body)
                .Show();
        }
        catch (Exception ex)
        {
            Log.Write($"setup toast failed, using tray balloon: {ex.Message}");
            fallbackBalloon?.Invoke(title, body);
        }
    }

    public void ShowUpdateAvailable(string version, Action<string, string>? fallbackBalloon = null)
    {
        var title = $"Update available ({version})";
        var body = "Install the new HallaStats Desktop and restart it. Your token and settings stay.";
        try
        {
            new ToastContentBuilder()
                .AddArgument("action", "applyUpdate")
                .AddText(title)
                .AddText(body)
                .AddButton(new ToastButton()
                    .SetContent("Install & Restart")
                    .AddArgument("action", "applyUpdate"))
                .Show();
        }
        catch (Exception ex)
        {
            Log.Write($"update toast failed, using tray balloon: {ex.Message}");
            fallbackBalloon?.Invoke(title, body);
        }
    }

    public void Dispose()
    {
        if (!_registered) return;
        try { ToastNotificationManagerCompat.OnActivated -= HandleActivation; } catch { }
        _registered = false;
    }
}

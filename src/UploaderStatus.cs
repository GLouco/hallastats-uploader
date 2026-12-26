namespace HallaStatsUploader;

/// <summary>What the main window says about the auto-uploader: a coloured badge, who is connected, and the folder or what to do about a problem.</summary>
public sealed record UploaderStatus(UploaderStatus.Tone Color, string Badge, string Title, string Detail)
{
    public enum Tone { Good, Busy, Off, Bad }

    /// <summary>Green only when the folder is being watched and the site has accepted the token.</summary>
    /// <param name="account">Name, Elo and session once the site has confirmed the token, else null.</param>
    /// <param name="accountError">Why the site wouldn't confirm the token, or null.</param>
    public static UploaderStatus From(Engine.Phase phase, string text, string folder, string? account, string? accountError) => phase switch
    {
        Engine.Phase.Paused => new(Tone.Off, "Uploads paused", "New replays are not uploading", "To resume, untick Pause uploads in the tray menu"),
        Engine.Phase.NeedsToken => new(Tone.Bad, "Not connected", "New replays are not uploading", "Paste your upload token in Settings"),
        Engine.Phase.NoFolder => new(Tone.Bad, "Replay folder not found", "Pick your BrawlhallaReplays folder in Settings", folder),
        Engine.Phase.Error when text.StartsWith(Engine.TokenRejected) => new(Tone.Bad, "Not connected", "New replays are not uploading", text),
        Engine.Phase.Error => new(Tone.Bad, "Problem", account ?? "Auto-uploader", text),
        _ when accountError != null => new(Tone.Bad, "Not connected", "HallaStats didn't accept the connection", accountError),
        Engine.Phase.Uploading => new(Tone.Busy, "Uploading", account ?? "Auto-uploader active", text),
        _ when account == null => new(Tone.Off, "Connecting…", "Checking your token with HallaStats", folder),
        _ => new(Tone.Good, "Watching replays folder", account, folder),
    };
}

using System.Text.RegularExpressions;

namespace HallaStatsUploader.Scout;

/// <summary>Turns a habit from the scout API ("Spot-dodges out of hitstun 68%") into one thing to do about it, short enough to read while loading.</summary>
static partial class CounterPlay
{
    public readonly record struct Tip(string Do, string Because);

    [GeneratedRegex(@"\((\d+)% airborne\)")] private static partial Regex Airborne();

    /// <summary>The advice for the strongest habit that has one. The habits arrive strongest first.</summary>
    public static Tip? Best(IEnumerable<string> habits)
    {
        Tip? plain = null;
        foreach (var raw in habits.Where(h => !string.IsNullOrWhiteSpace(h)))
        {
            var air = Airborne().Match(raw);
            if (air.Success) return new("Catch their landings", $"In the air {air.Groups[1].Value}% of the time");
            var (habit, pct) = OverlayTheme.SplitHabit(raw);
            var because = pct == null ? habit : $"{habit} {pct}";
            if (Advice(habit.ToLowerInvariant()) is { } what) return new(what, because);
            plain ??= new(because, "");
        }
        return plain;
    }

    static string? Advice(string h)
    {
        if (h.Contains("after dodge")) return h.StartsWith("attack") ? "Stay out after they dodge" : h.StartsWith("jump") ? "Aim up after they dodge" : null;
        if (h.Contains("on landing"))
            return h.StartsWith("attack") ? "Stay out when they land, then punish"
                : h.StartsWith("jump") ? "Aim above where they land"
                : h.StartsWith("dodge") ? "Wait for the dodge when they land"
                : h.StartsWith("wait") || h.StartsWith("nothing") ? "Hit them as they land"
                : null;
        if (h.StartsWith("spot-dodge")) return "Hit late, after the spot-dodge";
        if (h.StartsWith("jumps after hit")) return "Aim your follow-up higher";
        if (h.StartsWith("attacks after hit")) return "Don't chase, bait the swing";
        if (h.StartsWith("dodges after hit")) return "Wait for the dodge, then hit";
        if (h.StartsWith("wait after hit")) return "Keep swinging, they freeze after a hit";
        if (h.StartsWith("dodges up")) return "Cover above them";
        if (h.StartsWith("dodges down")) return "Cover below them";
        if (h.StartsWith("dodges away")) return "Chase the dodge away";
        if (h.StartsWith("dodges in")) return "Hold still, they dodge into you";
        return null;
    }
}

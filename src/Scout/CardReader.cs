using System.Text.RegularExpressions;

namespace HallaStatsUploader.Scout;

/// <summary>One line of text on a card header. Y is its middle and X its left edge, as parts (0..1) of the header crop.</summary>
public sealed record CardLine(string Text, double Y, double X = 0);

/// <summary>
/// One look at one card. Unreadable = the card is there, but its player name could not be read (a non-Latin name, for example),
/// so nothing else on it may pass for the name.
/// </summary>
public sealed record CardRead(string? Name, string? Legend, bool Unreadable, List<string> Raw);

/// <summary>
/// Tells the lines of a loading-screen card apart by where they are. The game always uses the same rows, whatever the text says:
///   with a title:    legend .31   title .45   name .59   clan .73
///   without a title: legend .31               name .49   clan .69
/// A title is never taken for a name this way, without a list of titles that every patch would make out of date.
/// </summary>
static class CardReader
{
    const double LegendTop = 0.17, BodyTop = 0.40, NameRowTop = 0.54, ClanTop = 0.645;

    /// <summary>The row of the player name under a title. Text here means the line above it is a title.</summary>
    public const double NameBandTop = 0.55, NameBandBottom = 0.635;

    /// <param name="nameRowHasText">There is something written in the name row, whether or not it could be read.</param>
    public static CardRead Read(IReadOnlyList<CardLine> lines, bool nameRowHasText)
    {
        var raw = lines.Select(l => $"{l.Text} @{l.Y.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)}").ToList();
        var clean = lines.Select(l => l with { Text = Clean(l.Text) }).Where(l => l.Text.Length > 0).ToList();

        // two spellings of one legend can come back as two lines: the longest one is it
        var legend = clean.Where(l => l.Y >= LegendTop && l.Y < BodyTop && IsCapitals(l.Text))
            .Select(l => Regex.Replace(l.Text, @"[^\p{L}\p{N} '&\-]", "").Trim()).OrderByDescending(t => t.Length).FirstOrDefault(t => t.Length >= 3);

        var name = Row(clean.Where(l => l.Y >= NameRowTop && l.Y < ClanTop && !IsClan(l)));
        if (name == null && !nameRowHasText) name = Row(clean.Where(l => l.Y >= BodyTop && l.Y < NameRowTop)); // no title on this card
        return new CardRead(name, legend, name == null && (legend != null || nameRowHasText), raw);
    }

    /// <summary>Words of one row can come back as separate lines: from left to right they are one name.</summary>
    static string? Row(IEnumerable<CardLine> lines)
    {
        var text = string.Join(" ", lines.OrderBy(l => l.X).Select(l => l.Text));
        return text.Length == 0 ? null : text;
    }

    /// <summary>A name can hold &lt; and &gt; too, so the brackets only count close to the clan row.</summary>
    static bool IsClan(CardLine l) => l.Y > 0.62 && Regex.IsMatch(l.Text, @"^[<‹«(\[].+[>›»)\]](\s+\d{1,4})?$");

    static bool IsCapitals(string t)
    {
        var letters = t.Count(char.IsLetter);
        return letters >= 3 && t.Count(char.IsUpper) >= letters * 0.65;
    }

    static string Clean(string raw) => Regex.Replace(raw.Trim().Trim('|', '¦', '•', '·', '—', '–', '_'), @"\s+", " ").Trim();
}

/// <summary>
/// The readings of one card over several frames. The text can still be fading in, or something can pass over it, so one look is not
/// enough: the spelling most looks agree on wins.
/// </summary>
sealed class CardVotes
{
    readonly List<string> _names = [], _legends = [];
    int _unreadable;

    public List<CardRead> Looks { get; } = [];

    public void Add(CardRead read)
    {
        Looks.Add(read);
        if (read.Name != null) _names.Add(read.Name);
        else if (read.Unreadable) _unreadable++;
        if (read.Legend != null) _legends.Add(read.Legend);
    }

    public string? Legend => Winner(_legends).Text;

    /// <summary>The name, or null when there is none to trust: a few readings against twice as many looks that saw writing nobody can read.</summary>
    public string? Name => _names.Count > 0 && _unreadable >= _names.Count * 2 ? null : Winner(_names).Text;

    /// <summary>The card is there. Its name may still be unreadable.</summary>
    public bool Seen => _names.Count > 0 || _unreadable > 0;

    public int Votes => Winner(_names).Votes;

    /// <summary>More than one look, and most of them, say the same.</summary>
    public bool Sure => Votes >= 2 && Votes * 2 > _names.Count;

    /// <summary>More looks would not change the answer.</summary>
    public bool Settled => (Votes >= 3 && Votes >= Winner(_names).Second + 2) || (_names.Count == 0 && _unreadable >= 5);

    static (string? Text, int Votes, int Second) Winner(List<string> reads)
    {
        if (reads.Count == 0) return (null, 0, 0);
        var groups = reads.GroupBy(r => r, StringComparer.OrdinalIgnoreCase)
            .Select(g => (Text: g.GroupBy(x => x).OrderByDescending(x => x.Count()).First().Key, Votes: g.Count()))
            // on a tie: the spelling closest to all the others, then the longest
            .OrderByDescending(g => g.Votes).ThenBy(g => reads.Sum(r => VsDetector.Levenshtein(g.Text.ToLowerInvariant(), r.ToLowerInvariant()))).ThenByDescending(g => g.Text.Length)
            .ToList();
        return (groups[0].Text, groups[0].Votes, groups.Count > 1 ? groups[1].Votes : 0);
    }
}

using System.Text.RegularExpressions;

namespace HallaStatsUploader.Scout;

/// <summary>One line of text on a card header. Y is its middle, X its left and Right its right edge, as parts (0..1) of the header crop.</summary>
public sealed record CardLine(string Text, double Y, double X = 0.3, double Right = 0.7)
{
    /// <summary>The line runs out of the crop, so only a piece of it was read. The game never lets a name reach the edge of its card.</summary>
    public bool CutOff => X < 0.015 || Right > 0.985;
}

/// <summary>
/// One look at one card. Unreadable = the card is there, but its player name could not be read (a non-Latin name, for example),
/// so nothing else on it may pass for the name. Centred = the legend is in the middle of the crop, so the crop is on a card.
/// Partial = the name is not in the middle: letters are missing on one side ("GLouco" read as "Louco").
/// </summary>
public sealed record CardRead(string? Name, string? Legend, bool Unreadable, List<string> Raw, bool Centred = false, bool Partial = false);

/// <summary>
/// Tells the lines of a loading-screen card apart by where they are. The game always uses the same rows, whatever the text says:
///   with a title:    legend .31   title .45   name .59   clan .73
///   without a title: legend .31               name .49   clan .69
/// A title is never taken for a name this way, without a list of titles that every patch would make out of date.
/// </summary>
static class CardReader
{
    const double LegendTop = 0.17, BodyTop = 0.40, NameRowTop = 0.54, ClanTop = 0.645;

    /// <summary>The game writes every line in the middle of its card, to within 0.004 on real screens. One lost letter moves it by about 0.035.</summary>
    const double OffCentre = 0.010;

    /// <summary>The row of the player name under a title. Text here means the line above it is a title.</summary>
    public const double NameBandTop = 0.55, NameBandBottom = 0.635;

    /// <param name="nameRowHasText">There is something written in the name row, whether or not it could be read.</param>
    public static CardRead Read(IReadOnlyList<CardLine> lines, bool nameRowHasText)
    {
        var raw = lines.Select(l => $"{l.Text} @{l.Y.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)}{(l.CutOff ? " (cut off)" : "")}").ToList();
        var clean = lines.Where(l => !l.CutOff).Select(l => l with { Text = Clean(l.Text) }).Where(l => l.Text.Length > 0).ToList();

        // two spellings of one legend can come back as two lines: the longest one is it
        var legendLine = clean.Where(l => l.Y >= LegendTop && l.Y < BodyTop && IsCapitals(l.Text))
            .Select(l => l with { Text = Regex.Replace(l.Text, @"[^\p{L}\p{N} '&\-]", "").Trim() }).OrderByDescending(l => l.Text.Length).FirstOrDefault(l => l.Text.Length >= 3);
        var legend = legendLine?.Text;

        var name = Row(clean.Where(l => l.Y >= NameRowTop && l.Y < ClanTop && !IsClan(l)));
        if (name == null && !nameRowHasText) name = Row(clean.Where(l => l.Y >= BodyTop && l.Y < NameRowTop)); // no title on this card
        return new CardRead(name?.Text, legend, name == null && (legend != null || nameRowHasText), raw,
            legendLine != null && Math.Abs((legendLine.X + legendLine.Right) / 2 - 0.5) < 0.12,
            name != null && Math.Abs((name.X + name.Right) / 2 - 0.5) > OffCentre);
    }

    /// <summary>Words of one row can come back as separate lines: from left to right they are one name.</summary>
    static CardLine? Row(IEnumerable<CardLine> lines)
    {
        var parts = lines.OrderBy(l => l.X).ToList();
        return parts.Count == 0 ? null : new CardLine(string.Join(" ", parts.Select(l => l.Text)), parts[0].Y, parts[0].X, parts.Max(l => l.Right));
    }

    /// <summary>A name can hold &lt; and &gt; too, so the brackets only count close to the clan row.</summary>
    static bool IsClan(CardLine l) => l.Y > 0.62 && Regex.IsMatch(l.Text, @"^[<‹«(\[].+[>›»)\]](\s+\d{1,4})?$");

    static bool IsCapitals(string t)
    {
        var letters = t.Count(char.IsLetter);
        return letters >= 3 && t.Count(char.IsUpper) >= letters * 0.65;
    }

    static string Clean(string raw) => Regex.Replace(raw.Trim().Trim('|', '¦', '•', '·', '—', '–'), @"\s+", " ").Trim();
}

/// <summary>
/// The readings of one card over several frames. The text can still be fading in, or something can pass over it, so one look is not
/// enough: the spelling most looks agree on wins.
/// </summary>
sealed class CardVotes
{
    readonly List<string> _whole = [], _partial = [], _legends = [];

    /// <summary>A name with letters missing only counts while no look has read the whole of it.</summary>
    List<string> _names => _whole.Count > 0 ? _whole : _partial;
    int _unreadable;

    public List<CardRead> Looks { get; } = [];

    public void Add(CardRead read)
    {
        Looks.Add(read);
        if (read.Name != null) (read.Partial ? _partial : _whole).Add(read.Name);
        else if (read.Unreadable) _unreadable++;
        if (read.Legend != null) _legends.Add(read.Legend);
    }

    public string? Legend => Winner(_legends).Text;

    /// <summary>The name, or null when there is none to trust: a few readings against twice as many looks that saw writing nobody can read.</summary>
    public string? Name => _names.Count > 0 && _unreadable >= (_whole.Count + _partial.Count) * 2 ? null : Winner(_names).Text;

    /// <summary>The card is there. Its name may still be unreadable.</summary>
    public bool Seen => _names.Count > 0 || _unreadable > 0;

    /// <summary>Every name read on this card, also the ones that lost the vote.</summary>
    public IEnumerable<string> Readings => _whole.Concat(_partial);

    public int Votes => Winner(_names).Votes;

    /// <summary>More than one look, and most of them, say the same. Or a good third does, and every other spelling has half as many at most.</summary>
    public bool Sure => _whole.Count > 0 && ((Votes >= 2 && Votes * 2 > _names.Count) || (Votes >= 3 && Votes * 3 > _names.Count && Votes >= Winner(_names).Second * 2));

    /// <summary>More looks would not change the answer. Looks that saw no text at all never settle a card: it may still have to appear.</summary>
    public bool Settled => (_whole.Count > 0 && Votes >= 3 && Votes >= Winner(_names).Second + 2) || (_names.Count == 0 && Looks.Count(l => l.Unreadable && l.Raw.Count > 0) >= 5);

    static (string? Text, int Votes, int Second) Winner(List<string> reads)
    {
        if (reads.Count == 0) return (null, 0, 0);
        // a last "_" is easily missed and never made up: "Sam" and "Sam_" are one spelling, and the "_" is real
        var groups = reads.GroupBy(r => r.TrimEnd('_'), StringComparer.OrdinalIgnoreCase)
            .Select(g => (Text: g.GroupBy(x => x).OrderByDescending(x => x.Key.Length).ThenByDescending(x => x.Count()).First().Key, Votes: g.Count()))
            // on a tie: the spelling closest to all the others, then the longest
            .OrderByDescending(g => g.Votes).ThenBy(g => reads.Sum(r => VsDetector.Levenshtein(g.Text.ToLowerInvariant(), r.ToLowerInvariant()))).ThenByDescending(g => g.Text.Length)
            .ToList();
        return (groups[0].Text, groups[0].Votes, groups.Count > 1 ? groups[1].Votes : 0);
    }
}

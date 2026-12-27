using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace HallaStatsUploader.Scout;

/// <summary>
/// Detects Brawlhalla 1v1 and 2v2 loading screens using a near-0% CPU dark-strip pre-check + calibrated normalized 16:9 ROIs:
///   0) Fast pixel pre-check on top banner / bottom rankings strip (~0.2ms) — skips Windows.Media.Ocr on non-loading frames.
///   1) Header OCR (~top 8-9% of viewport) for "LOADING" (plus "2V2" vs 1v1).
///   2) Card header OCR for 2 cards (1v1) or 4 cards (2v2), extracting both PlayerName & LegendName.
///   3) Filters out the user's own IGN to return opponent name(s) cleanly.
/// </summary>
static class VsDetector
{
    public readonly record struct NormRect(float X, float Y, float W, float H);

    // Calibrated against real 16:9 Brawlhalla 1v1 ("LOADING - SHREK'S SWAMP") & 2v2 ("LOADING 2V2 STOCK - SMALL WASTELAND") screens
    public static readonly NormRect HeaderRoi = new(0.22f, 0.036f, 0.56f, 0.070f);
    public static readonly NormRect BottomStripRoi = new(0.14f, 0.935f, 0.72f, 0.045f);

    // Each crop has the middle of its card in its own middle: CardReader tells by it whether a name was read whole.
    public static readonly NormRect[] Cards1v1 =
    [
        new(0.3244f, 0.228f, 0.146f, 0.112f), // Slot 0: Left player (local player)
        new(0.5226f, 0.228f, 0.146f, 0.112f), // Slot 1: Right player (opponent)
    ];

    /// <summary>
    /// Ranked 1v1 is a screen of its own: the same cards, twice as far apart, with the match history in between. Its middles are at
    /// .298 and .701 of the picture, against .397 and .596 above.
    /// </summary>
    public static readonly NormRect[] CardsRanked1v1 =
    [
        new(0.225f, 0.228f, 0.146f, 0.112f),
        new(0.628f, 0.228f, 0.146f, 0.112f),
    ];

    public static readonly NormRect[] Cards2v2 =
    [
        new(0.0987f, 0.268f, 0.152f, 0.112f), // Slot 0: Left-Outer (Team A)
        new(0.2693f, 0.268f, 0.152f, 0.112f), // Slot 1: Left-Inner (Team A)
        new(0.576f, 0.268f, 0.158f, 0.112f), // Slot 2: Right-Inner (Team B)
        new(0.746f, 0.268f, 0.160f, 0.112f), // Slot 3: Right-Outer (Team B)
    ];

    /// <summary>
    /// 2v2 outside ranked (matchmaking and custom games) uses the casual screen: four cards side by side, as high as in 1v1. With teams
    /// on, the game sorts them by team. Its two inner cards are exactly where casual 1v1 has its cards, so only the outer ones tell them apart.
    /// </summary>
    public static readonly NormRect[] CardsCasual2v2 =
    [
        new(0.1259f, 0.228f, 0.146f, 0.112f),
        Cards1v1[0],
        Cards1v1[1],
        new(0.7211f, 0.228f, 0.146f, 0.112f),
    ];

    /// <summary>The cards whose legend name proves that this screen is the one shown.</summary>
    static NormRect[] ProofOf(NormRect[] screen) => screen == CardsCasual2v2 ? [screen[0], screen[3]] : screen;

    public sealed record CardScan(int Slot, string? PlayerName, string? LegendName, List<string> RawLines, bool Seen = true, bool Sure = true);
    /// <summary>Name is empty when the card is there but its name could not be read. Sure = most looks at the card agreed on the name.</summary>
    public sealed record OpponentScan(string Name, string? Legend, bool Sure = true);
    public sealed record DetectionResult(
        bool IsLoadingScreen,
        bool Is2v2,
        string HeaderText,
        List<CardScan> Cards,
        List<OpponentScan> Opponents,
        List<string> OpponentNames);

    /// <summary>
    /// Ultra-fast (~0.2ms, near-0% CPU) dark-navy banner pre-check using LockBits sampling.
    /// Returns true if a significant share of sampled pixels are dark navy (matching Brawlhalla's LOADING or WINS! banner).
    /// </summary>
    public static bool HasDarkNavyStrip(Bitmap bmp, double minRatio = 0.28)
    {
        if (bmp.Width < 16 || bmp.Height < 6) return false;
        var data = bmp.LockBits(new Rectangle(0, 0, bmp.Width, bmp.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            var stride = Math.Abs(data.Stride);
            var rowBuf = new byte[stride];
            int total = 0, darkNavy = 0;
            int cols = 18;
            int rows = 4;
            for (var r = 0; r < rows; r++)
            {
                var y = Math.Clamp((int)((r + 0.5) / rows * bmp.Height), 0, bmp.Height - 1);
                Marshal.Copy(IntPtr.Add(data.Scan0, y * data.Stride), rowBuf, 0, stride);
                for (var c = 0; c < cols; c++)
                {
                    var x = Math.Clamp((int)((c + 0.5) / cols * bmp.Width), 0, bmp.Width - 1);
                    var b = rowBuf[x * 4 + 0];
                    var g = rowBuf[x * 4 + 1];
                    var red = rowBuf[x * 4 + 2];
                    total++;
                    var lum = (red * 299 + g * 587 + b * 114) / 1000;
                    if (lum <= 78 && b + 12 >= red) darkNavy++;
                }
            }
            return total > 0 && (double)darkNavy / total >= minRatio;
        }
        finally
        {
            bmp.UnlockBits(data);
        }
    }

    /// <summary>
    /// Fast live check: captures top header strip (and optionally bottom rankings strip) with a near-0% CPU dark-strip pre-check.
    /// Captures & OCRs card headers ONLY when "LOADING" matches.
    /// </summary>
    public static async Task<DetectionResult> AnalyzeLiveViewportAsync(
        Rectangle viewport16x9,
        string? selfName,
        bool skipDarkPrecheck = false,
        Bitmap? preCapturedHeader = null,
        string? preReadHeaderText = null)
    {
        Bitmap? ownedHeader = null;
        try
        {
            var headerBmp = preCapturedHeader;
            if (headerBmp == null)
            {
                ownedHeader = ScreenCapture.CaptureRegion(WindowMonitor.NormToPixels(viewport16x9, HeaderRoi.X, HeaderRoi.Y, HeaderRoi.W, HeaderRoi.H));
                headerBmp = ownedHeader;
            }

            if (!skipDarkPrecheck && preReadHeaderText == null)
            {
                var topDark = HasDarkNavyStrip(headerBmp, 0.28);
                if (!topDark)
                {
                    using var botBmp = ScreenCapture.CaptureRegion(WindowMonitor.NormToPixels(viewport16x9, BottomStripRoi.X, BottomStripRoi.Y, BottomStripRoi.W, BottomStripRoi.H));
                    if (!HasDarkNavyStrip(botBmp, 0.42))
                        return new DetectionResult(false, false, "", new(), new(), new());
                }
            }

            var headerText = preReadHeaderText ?? await NameOcr.ReadRawTextAsync(headerBmp, scale: 2.5f);
            if (!IsLoadingHeader(headerText, out var is2v2))
                return new DetectionResult(false, false, headerText, new(), new(), new());

            return await ScanCardsLiveAsync(viewport16x9, is2v2, headerText, selfName);
        }
        finally
        {
            ownedHeader?.Dispose();
        }
    }

    // about 0.3 s per look: the looks cover the whole loading screen instead of its first second
    const int MaxLooks = 9;
    static readonly TimeSpan LooksDeadline = TimeSpan.FromSeconds(3), BetweenLooks = TimeSpan.FromMilliseconds(250);

    /// <summary>Reads the cards over several frames of the loading screen, for as long as it is there (see CardVotes).</summary>
    public static Task<DetectionResult> ScanCardsLiveAsync(Rectangle viewport16x9, bool is2v2, string headerText, string? selfName)
    {
        var vp = viewport16x9;
        return ScanCardsAsync(is2v2, headerText, selfName,
            (r, _) => ScreenCapture.CaptureRegion(WindowMonitor.NormToPixels(vp, r.X, r.Y, r.W, r.H)),
            async look =>
            {
                if (look == 0) return true;
                await Task.Delay(BetweenLooks);
                if (!WindowMonitor.TryGetForegroundBrawlhalla(out _, out vp)) return false;
                using var header = ScreenCapture.CaptureRegion(WindowMonitor.NormToPixels(vp, HeaderRoi.X, HeaderRoi.Y, HeaderRoi.W, HeaderRoi.H));
                return HasDarkNavyStrip(header, 0.22);
            });
    }

    /// <param name="grab">The picture of a card header in this look.</param>
    /// <param name="hasFrame">Waits for the next look. False = the loading screen is gone: what was read so far has to do.</param>
    public static async Task<DetectionResult> ScanCardsAsync(bool is2v2, string headerText, string? selfName, Func<NormRect, int, Bitmap> grab, Func<int, Task<bool>> hasFrame)
    {
        // the header says which screen it is, but it can be misread: the legend names decide, they are in the middle of their card
        NormRect[][] screens = is2v2 ? [Cards2v2, CardsCasual2v2]
            : IsRanked1v1Header(headerText) ? [CardsRanked1v1, CardsCasual2v2, Cards1v1, Cards2v2]
            : [CardsCasual2v2, Cards1v1, CardsRanked1v1, Cards2v2];
        var rois = is2v2 ? Cards2v2 : screens[0] == CardsRanked1v1 ? CardsRanked1v1 : Cards1v1;
        var located = false;
        var half = rois.Length / 2;
        var votes = rois.Select(_ => new CardVotes()).ToArray();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var looks = 0;
        // any reading will do for yourself: a bad spelling must not put you among the opponents
        int SelfCard() => Array.FindIndex(votes, v => NamesMatch(v.Name, selfName)) is var i and >= 0 ? i : Array.FindIndex(votes, v => v.Readings.Any(n => NamesMatch(n, selfName)));
        for (; looks < MaxLooks && (looks == 0 || clock.Elapsed < LooksDeadline); looks++)
        {
            var look = looks;
            if (!await hasFrame(look)) break;
            // casual 1v1 stays in doubt for a few looks: it can be the middle of a 2v2 whose outer cards were not readable yet
            if (!located || (rois == Cards1v1 && look < 3))
            {
                foreach (var screen in located ? [CardsCasual2v2] : screens)
                {
                    if (!await HasLegendAsync(ProofOf(screen), r => grab(r, look), look)) continue;
                    located = true;
                    if (screen == rois) break;
                    rois = screen;
                    is2v2 = screen.Length == 4;
                    half = rois.Length / 2;
                    votes = rois.Select(_ => new CardVotes()).ToArray();
                    break;
                }
            }
            // once your own card is found, your side no longer needs reading
            var self = SelfCard();
            for (var i = 0; i < rois.Length; i++)
            {
                if (votes[i].Settled || (self >= 0 && i / half == self / half)) continue;
                using var card = grab(rois[i], looks);
                votes[i].Add(await NameOcr.ReadCardAsync(card, looks));
            }
            self = SelfCard();
            // your own card not found yet: either side can be the opponent, so all cards have to be done
            if (located && votes.Where((_, i) => self < 0 || i / half != self / half).All(v => v.Settled)) { looks++; break; }
        }

        var cards = votes.Select((v, i) => new CardScan(i, v.Name, v.Legend, v.Looks.SelectMany(l => l.Raw).ToList(), v.Seen, v.Sure)).ToList();
        LogLooks($"{headerText} [{(rois == CardsCasual2v2 ? "casual 2v2" : is2v2 ? "ranked 2v2" : rois == CardsRanked1v1 ? "ranked 1v1" : "casual 1v1")} cards{(located ? "" : ", not found")}]", votes, looks, clock.ElapsedMilliseconds);
        var opponents = PickOpponents(cards, is2v2, selfName, SelfCard());
        return new DetectionResult(true, is2v2, headerText, cards, opponents, opponents.Where(o => o.Name.Length > 0).Select(o => o.Name).ToList());
    }

    static async Task<bool> HasLegendAsync(NormRect[] rois, Func<NormRect, Bitmap> grab, int look)
    {
        foreach (var r in rois)
        {
            using var card = grab(r);
            if ((await NameOcr.ReadCardAsync(card, look)).Centred) return true;
        }
        return false;
    }

    /// <summary>What was read, line by line with its height on the card, so a wrong name can be explained afterwards. Only on this PC.</summary>
    static void LogLooks(string header, CardVotes[] votes, int looks, long ms)
    {
        var sb = new System.Text.StringBuilder($"{header} ({looks} looks, {ms} ms)");
        for (var i = 0; i < votes.Length; i++)
        {
            var v = votes[i];
            if (v.Looks.Count == 0) continue;
            sb.Append($"{Environment.NewLine}  card {i + 1}: {(v.Name is { } n ? $"\"{n}\" {v.Votes}/{v.Looks.Count}" : v.Seen ? "name not readable" : "nothing read")}, legend {v.Legend ?? "?"}");
            foreach (var same in v.Looks.Select((l, k) => (k, Text: string.Join(" | ", l.Raw))).GroupBy(x => x.Text))
                sb.Append($"{Environment.NewLine}    look {string.Join(",", same.Select(x => x.k + 1))}: {(same.Key.Length == 0 ? "(no text)" : same.Key)}");
        }
        Log.Scout(sb.ToString());
    }

    /// <summary>Offline verification entry point: runs exact same ROI cropping + dark pre-check + OCR pipeline on a saved screenshot.</summary>
    public static async Task<DetectionResult> AnalyzeImageAsync(Bitmap fullImage, string? selfName)
    {
        var vp = WindowMonitor.Compute16x9Viewport(new Rectangle(0, 0, fullImage.Width, fullImage.Height));
        using var headerBmp = ScreenCapture.CropFromBitmap(fullImage, WindowMonitor.NormToPixels(vp, HeaderRoi.X, HeaderRoi.Y, HeaderRoi.W, HeaderRoi.H));
        var topDark = HasDarkNavyStrip(headerBmp, 0.28);
        if (!topDark)
        {
            using var botBmp = ScreenCapture.CropFromBitmap(fullImage, WindowMonitor.NormToPixels(vp, BottomStripRoi.X, BottomStripRoi.Y, BottomStripRoi.W, BottomStripRoi.H));
            if (!HasDarkNavyStrip(botBmp, 0.42))
                return new DetectionResult(false, false, "", new(), new(), new());
        }

        var headerText = await NameOcr.ReadRawTextAsync(headerBmp, scale: 2.5f);
        if (!IsLoadingHeader(headerText, out var is2v2))
            return new DetectionResult(false, false, headerText, new(), new(), new());

        return await ScanCardsAsync(is2v2, headerText, selfName,
            (r, _) => ScreenCapture.CropFromBitmap(fullImage, WindowMonitor.NormToPixels(vp, r.X, r.Y, r.W, r.H)), _ => Task.FromResult(true));
    }

    public static bool IsLoadingHeader(string? headerText, out bool is2v2)
    {
        is2v2 = false;
        if (string.IsNullOrWhiteSpace(headerText)) return false;
        var up = headerText.ToUpperInvariant();
        if (!up.Contains("LOADING") && !up.Contains("L0ADING") && !up.Contains("LOADIN")) return false;
        is2v2 = up.Contains("2V2") || up.Contains("2 V 2") || up.Contains("2VS2");
        return true;
    }

    /// <summary>"LOADING 1V1 STOCK - ..." is ranked; the other 1v1 screens leave the 1V1 out. The 1s often come back as I or L.</summary>
    static bool IsRanked1v1Header(string headerText) => System.Text.RegularExpressions.Regex.IsMatch(headerText, @"\b[1IL|]\s?V\s?[1IL|]\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    static List<OpponentScan> PickOpponents(List<CardScan> cards, bool is2v2, string? selfName, int selfCard)
    {
        var half = is2v2 ? 2 : 1;
        var selfSide = selfCard < 0 ? -1 : selfCard / half; // 0 = left team, 1 = right team

        // ranked puts you on the left; casual matches can put you on the right
        var oppSide = selfSide == 1 ? 0 : 1;
        var start = oppSide == 0 ? 0 : half;
        var end = oppSide == 0 ? half : cards.Count;

        var results = new List<OpponentScan>();
        for (var i = start; i < end; i++)
        {
            var name = cards[i].PlayerName;
            if (!cards[i].Seen) continue;
            results.Add(new OpponentScan(name ?? "", cards[i].LegendName, cards[i].Sure || name == null));
        }
        return results;
    }

    static bool NamesMatch(string? a, string? b)
    {
        if (string.IsNullOrWhiteSpace(a) || string.IsNullOrWhiteSpace(b)) return false;
        var x = a.Trim().ToLowerInvariant();
        var y = b.Trim().ToLowerInvariant();
        if (x == y) return true;
        if (x.Length >= 4 && y.Length >= 4 && (x.Contains(y) || y.Contains(x))) return true;
        return Levenshtein(x, y) <= (Math.Min(x.Length, y.Length) >= 6 ? 2 : 1);
    }

    public static int Levenshtein(string s, string t)
    {
        var d = new int[s.Length + 1, t.Length + 1];
        for (var i = 0; i <= s.Length; i++) d[i, 0] = i;
        for (var j = 0; j <= t.Length; j++) d[0, j] = j;
        for (var i = 1; i <= s.Length; i++)
            for (var j = 1; j <= t.Length; j++)
            {
                var cost = s[i - 1] == t[j - 1] ? 0 : 1;
                d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + cost);
            }
        return d[s.Length, t.Length];
    }
}

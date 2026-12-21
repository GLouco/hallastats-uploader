namespace HallaStatsUploader.Scout;

/// <summary>
/// Detects Brawlhalla 1v1 and 2v2 loading screens using calibrated normalized 16:9 ROIs:
///   1) Fast header check (~top 8-9% of viewport) for "LOADING" (plus "2V2" vs 1v1).
///   2) Card header OCR for 2 cards (1v1) or 4 cards (2v2), stripping Legend + Title + &lt;Clan&gt;.
///   3) Filters out the user's own IGN to return opponent name(s) cleanly.
/// </summary>
static class VsDetector
{
    public readonly record struct NormRect(float X, float Y, float W, float H);

    // Calibrated against real 16:9 Brawlhalla 1v1 ("LOADING - SHREK'S SWAMP") & 2v2 ("LOADING 2V2 STOCK - SMALL WASTELAND") screens
    public static readonly NormRect HeaderRoi = new(0.22f, 0.038f, 0.56f, 0.068f);

    public static readonly NormRect[] Cards1v1 =
    [
        new(0.326f, 0.228f, 0.146f, 0.112f), // Slot 0: Left player (local player)
        new(0.528f, 0.228f, 0.146f, 0.112f), // Slot 1: Right player (opponent)
    ];

    public static readonly NormRect[] Cards2v2 =
    [
        new(0.102f, 0.268f, 0.152f, 0.112f), // Slot 0: Left-Outer (Team A)
        new(0.272f, 0.268f, 0.152f, 0.112f), // Slot 1: Left-Inner (Team A)
        new(0.576f, 0.268f, 0.158f, 0.112f), // Slot 2: Right-Inner (Team B)
        new(0.746f, 0.268f, 0.160f, 0.112f), // Slot 3: Right-Outer (Team B)
    ];

    public sealed record CardScan(int Slot, string? PlayerName, string? LegendName, List<string> RawLines);
    public sealed record OpponentScan(string Name, string? Legend);
    public sealed record DetectionResult(
        bool IsLoadingScreen,
        bool Is2v2,
        string HeaderText,
        List<CardScan> Cards,
        List<OpponentScan> Opponents,
        List<string> OpponentNames);

    /// <summary>Fast live check: captures ONLY the small top header bar first (~1-2ms); captures card headers only when LOADING matches.</summary>
    public static async Task<DetectionResult> AnalyzeLiveViewportAsync(Rectangle viewport16x9, string? selfName)
    {
        using var headerBmp = ScreenCapture.CaptureRegion(WindowMonitor.NormToPixels(viewport16x9, HeaderRoi.X, HeaderRoi.Y, HeaderRoi.W, HeaderRoi.H));
        var headerText = await NameOcr.ReadRawTextAsync(headerBmp, scale: 2.5f);
        if (!IsLoadingHeader(headerText, out var is2v2))
            return new DetectionResult(false, false, headerText, new(), new(), new());

        var rois = is2v2 ? Cards2v2 : Cards1v1;
        var cards = new List<CardScan>(rois.Length);
        for (var i = 0; i < rois.Length; i++)
        {
            using var cardBmp = ScreenCapture.CaptureRegion(WindowMonitor.NormToPixels(viewport16x9, rois[i].X, rois[i].Y, rois[i].W, rois[i].H));
            var (ign, legend, raw) = await NameOcr.ExtractCardAsync(cardBmp);
            cards.Add(new CardScan(i, ign, legend, raw));
        }

        var opponents = PickOpponents(cards, is2v2, selfName);
        return new DetectionResult(true, is2v2, headerText, cards, opponents, opponents.Select(o => o.Name).ToList());
    }

    /// <summary>Offline verification entry point: runs exact same ROI cropping + OCR pipeline on a saved screenshot.</summary>
    public static async Task<DetectionResult> AnalyzeImageAsync(Bitmap fullImage, string? selfName)
    {
        var vp = WindowMonitor.Compute16x9Viewport(new Rectangle(0, 0, fullImage.Width, fullImage.Height));
        using var headerBmp = ScreenCapture.CropFromBitmap(fullImage, WindowMonitor.NormToPixels(vp, HeaderRoi.X, HeaderRoi.Y, HeaderRoi.W, HeaderRoi.H));
        var headerText = await NameOcr.ReadRawTextAsync(headerBmp, scale: 2.5f);
        if (!IsLoadingHeader(headerText, out var is2v2))
            return new DetectionResult(false, false, headerText, new(), new(), new());

        var rois = is2v2 ? Cards2v2 : Cards1v1;
        var cards = new List<CardScan>(rois.Length);
        for (var i = 0; i < rois.Length; i++)
        {
            using var cardBmp = ScreenCapture.CropFromBitmap(fullImage, WindowMonitor.NormToPixels(vp, rois[i].X, rois[i].Y, rois[i].W, rois[i].H));
            var (ign, legend, raw) = await NameOcr.ExtractCardAsync(cardBmp);
            cards.Add(new CardScan(i, ign, legend, raw));
        }

        var opponents = PickOpponents(cards, is2v2, selfName);
        return new DetectionResult(true, is2v2, headerText, cards, opponents, opponents.Select(o => o.Name).ToList());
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

    static List<OpponentScan> PickOpponents(List<CardScan> cards, bool is2v2, string? selfName)
    {
        var half = is2v2 ? 2 : 1;
        var selfSide = -1; // 0 = left team, 1 = right team

        if (!string.IsNullOrWhiteSpace(selfName))
        {
            for (var i = 0; i < cards.Count; i++)
            {
                if (NamesMatch(cards[i].PlayerName, selfName))
                {
                    selfSide = i < half ? 0 : 1;
                    break;
                }
            }
        }

        // Brawlhalla always places the local player on the left side in live matchmaking
        var oppSide = selfSide == 1 ? 0 : 1;
        var start = oppSide == 0 ? 0 : half;
        var end = oppSide == 0 ? half : cards.Count;

        var results = new List<OpponentScan>();
        for (var i = start; i < end; i++)
        {
            var name = cards[i].PlayerName;
            if (string.IsNullOrWhiteSpace(name)) continue;
            if (!string.IsNullOrWhiteSpace(selfName) && NamesMatch(name, selfName)) continue;
            results.Add(new OpponentScan(name, cards[i].LegendName));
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

    static int Levenshtein(string s, string t)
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

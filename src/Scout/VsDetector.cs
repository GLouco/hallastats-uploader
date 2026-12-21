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

    /// <summary>Re-captures and OCRs only the player card ROIs (used for 400ms fade-in retries).</summary>
    public static async Task<DetectionResult> ScanCardsLiveAsync(Rectangle viewport16x9, bool is2v2, string headerText, string? selfName)
    {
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

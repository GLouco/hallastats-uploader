using System.Text.RegularExpressions;

namespace HallaStatsUploader.Scout;

/// <summary>
/// EAC-safe Brawlhalla post-match victory podium screen detector + safe side-panel margin calculator.
/// Calibrated against real 16:9 podium screenshots:
///   - Top victory banner ("<PLAYER> WINS!", "VICTORY", "DEFEAT") at y=3.2%-9.8%
///   - Action bar ("[J] EMOJIS  [X] SAY: GG!  [V] INSPECT  [C] NEXT") at y=9.4%-15.8%
///   - Podium stat cards ("DMG DONE", "DMG TAKEN", "ACCIDENTS", "FALLS") at y=56%-84% (resilient to emojis/GG popups)
///   - Safe empty side wings strictly inside left (2%-25.6%) and right (74.4%-98%) margins, below y=17.5%,
///     so podiums, legends, scores, top-right HUD toolbar, and GG/NEXT controls are NEVER covered.
/// </summary>
static class PodiumDetector
{
    public static readonly VsDetector.NormRect BannerRoi = new(0.24f, 0.032f, 0.52f, 0.066f);
    public static readonly VsDetector.NormRect ActionBarRoi = new(0.26f, 0.094f, 0.48f, 0.064f);
    public static readonly VsDetector.NormRect StatsCardRoi = new(0.30f, 0.560f, 0.40f, 0.280f);

    // Normalized safe empty margins (strictly inside 2%-26% left and 74%-98% right; starts below top-right account bar)
    public static readonly VsDetector.NormRect LeftWingNorm = new(0.020f, 0.175f, 0.236f, 0.680f);
    public static readonly VsDetector.NormRect RightWingNorm = new(0.744f, 0.175f, 0.236f, 0.680f);

    public sealed record PodiumDetection(
        bool IsPodiumScreen,
        string BannerText,
        string ActionBarText,
        string StatsCardText,
        string? WinnerHeadline,
        Rectangle LeftWingBounds,
        Rectangle RightWingBounds);

    public static (Rectangle LeftWing, Rectangle RightWing) ComputeWingBounds(Rectangle viewport16x9)
    {
        var left = WindowMonitor.NormToPixels(viewport16x9, LeftWingNorm.X, LeftWingNorm.Y, LeftWingNorm.W, LeftWingNorm.H);
        var right = WindowMonitor.NormToPixels(viewport16x9, RightWingNorm.X, RightWingNorm.Y, RightWingNorm.W, RightWingNorm.H);
        return (left, right);
    }

    public static async Task<PodiumDetection> AnalyzeLiveViewportAsync(
        Rectangle viewport16x9,
        string? preReadHeaderText = null,
        bool headerAlreadyCheckedDark = false,
        bool checkStatsFallback = false)
    {
        var (leftWing, rightWing) = ComputeWingBounds(viewport16x9);

        string bannerText = preReadHeaderText ?? "";
        if (string.IsNullOrEmpty(bannerText))
        {
            using var bannerBmp = ScreenCapture.CaptureRegion(WindowMonitor.NormToPixels(viewport16x9, BannerRoi.X, BannerRoi.Y, BannerRoi.W, BannerRoi.H));
            var isDark = headerAlreadyCheckedDark || VsDetector.HasDarkNavyStrip(bannerBmp, 0.22);
            if (!isDark && !checkStatsFallback)
                return new PodiumDetection(false, "", "", "", null, leftWing, rightWing);
            if (isDark)
                bannerText = await NameOcr.ReadRawTextAsync(bannerBmp, scale: 2.5f);
        }

        if (VsDetector.IsLoadingHeader(bannerText, out _))
            return new PodiumDetection(false, bannerText, "", "", null, leftWing, rightWing);

        if (MatchesVictoryBanner(bannerText, out var headline))
            return new PodiumDetection(true, bannerText, "", "", headline, leftWing, rightWing);

        using var actionBmp = ScreenCapture.CaptureRegion(WindowMonitor.NormToPixels(viewport16x9, ActionBarRoi.X, ActionBarRoi.Y, ActionBarRoi.W, ActionBarRoi.H));
        var actionText = await NameOcr.ReadRawTextAsync(actionBmp, scale: 2.5f);
        if (MatchesActionBar(actionText))
            return new PodiumDetection(true, bannerText, actionText, "", CleanHeadline(bannerText), leftWing, rightWing);

        // Fallback: check podium stat cards ("DMG DONE" / "DMG TAKEN") so emojis/chat/GG presses never drop podium detection
        if (checkStatsFallback)
        {
            using var statsBmp = ScreenCapture.CaptureRegion(WindowMonitor.NormToPixels(viewport16x9, StatsCardRoi.X, StatsCardRoi.Y, StatsCardRoi.W, StatsCardRoi.H));
            var statsText = await NameOcr.ReadRawTextAsync(statsBmp, scale: 2.0f);
            if (MatchesStatsCard(statsText))
                return new PodiumDetection(true, bannerText, actionText, statsText, CleanHeadline(bannerText), leftWing, rightWing);
            return new PodiumDetection(false, bannerText, actionText, statsText, null, leftWing, rightWing);
        }

        return new PodiumDetection(false, bannerText, actionText, "", null, leftWing, rightWing);
    }

    /// <summary>Offline verification entry point for testing against saved Brawlhalla podium screenshots.</summary>
    public static async Task<PodiumDetection> AnalyzeImageAsync(Bitmap fullImage)
    {
        var vp = WindowMonitor.Compute16x9Viewport(new Rectangle(0, 0, fullImage.Width, fullImage.Height));
        var (leftWing, rightWing) = ComputeWingBounds(vp);

        using var bannerBmp = ScreenCapture.CropFromBitmap(fullImage, WindowMonitor.NormToPixels(vp, BannerRoi.X, BannerRoi.Y, BannerRoi.W, BannerRoi.H));
        var bannerText = await NameOcr.ReadRawTextAsync(bannerBmp, scale: 2.5f);

        using var actionBmp = ScreenCapture.CropFromBitmap(fullImage, WindowMonitor.NormToPixels(vp, ActionBarRoi.X, ActionBarRoi.Y, ActionBarRoi.W, ActionBarRoi.H));
        var actionText = await NameOcr.ReadRawTextAsync(actionBmp, scale: 2.5f);

        using var statsBmp = ScreenCapture.CropFromBitmap(fullImage, WindowMonitor.NormToPixels(vp, StatsCardRoi.X, StatsCardRoi.Y, StatsCardRoi.W, StatsCardRoi.H));
        var statsText = await NameOcr.ReadRawTextAsync(statsBmp, scale: 2.0f);

        if (VsDetector.IsLoadingHeader(bannerText, out _))
            return new PodiumDetection(false, bannerText, actionText, statsText, null, leftWing, rightWing);

        var bannerOk = MatchesVictoryBanner(bannerText, out var headline);
        var actionOk = MatchesActionBar(actionText);
        var statsOk = MatchesStatsCard(statsText);
        var ok = bannerOk || actionOk || statsOk;
        return new PodiumDetection(ok, bannerText, actionText, statsText, ok ? (headline ?? CleanHeadline(bannerText)) : null, leftWing, rightWing);
    }

    public static bool MatchesVictoryBanner(string? text, out string? headline)
    {
        headline = null;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var up = text.ToUpperInvariant();
        if (up.Contains("LOADING")) return false;
        if (Regex.IsMatch(up, @"\bWINS\b|WINS!|\bVICTORY\b|\bDEFEAT\b|\bTIE\s+GAME\b|\bDRAW\b"))
        {
            headline = CleanHeadline(text);
            return true;
        }
        return false;
    }

    public static bool MatchesActionBar(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        var up = text.ToUpperInvariant();
        if (up.Contains("SAY: GG") || up.Contains("SAY:GG") || up.Contains("SAY GG") || up.Contains("GG!")) return true;
        if (up.Contains("INSPECT") && (up.Contains("NEXT") || up.Contains("EMOJI") || up.Contains("GG"))) return true;
        if (up.Contains("EMOJIS") && (up.Contains("NEXT") || up.Contains("INSPECT"))) return true;
        return false;
    }

    public static bool MatchesStatsCard(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        var up = text.ToUpperInvariant();
        if (up.Contains("DMG DONE") || up.Contains("DMG TAKEN") || up.Contains("DAMAGE DONE") || up.Contains("DAMAGE TAKEN"))
            return true;
        if (up.Contains("ACCIDENTS") && (up.Contains("FALLS") || up.Contains("KOS") || up.Contains("SCORE")))
            return true;
        return false;
    }

    static string? CleanHeadline(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var line = text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault();
        return string.IsNullOrWhiteSpace(line) ? null : line;
    }
}

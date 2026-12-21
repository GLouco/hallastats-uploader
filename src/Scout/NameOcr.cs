using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;

namespace HallaStatsUploader.Scout;

/// <summary>
/// Built-in Windows.Media.Ocr wrapper (zero external binaries) with high-contrast preprocessing tuned for
/// Brawlhalla loading-screen card headers: Legend Name -> [optional Title] -> Player IGN -> [optional <Clan>].
/// </summary>
static class NameOcr
{
    static readonly Lazy<OcrEngine?> Engine = new(CreateEngine);

    static OcrEngine? CreateEngine()
    {
        try
        {
            var en = new Language("en-US");
            if (OcrEngine.IsLanguageSupported(en)) return OcrEngine.TryCreateFromLanguage(en);
            return OcrEngine.TryCreateFromUserProfileLanguages();
        }
        catch (Exception ex)
        {
            Log.Write($"ocr: init failed: {ex.Message}");
            return null;
        }
    }

    public static bool IsAvailable => Engine.Value != null;

    public sealed record OcrTextLine(string Text, double Top, double Height);

    public static async Task<string> ReadRawTextAsync(Bitmap roi, float scale = 2.5f)
    {
        var lines = await ReadLinesAsync(roi, scale, invertRgb: true, softLuma: true);
        return string.Join(" ", lines.Select(l => l.Text)).Trim();
    }

    public static async Task<List<OcrTextLine>> ReadLinesAsync(Bitmap roi, float scale = 3.0f, bool invertRgb = true, bool softLuma = false)
    {
        var eng = Engine.Value;
        if (eng == null) return new();

        using var pre = Preprocess(roi, scale, invertRgb, softLuma);
        using var soft = await ToSoftwareBitmapAsync(pre);
        if (soft == null) return new();

        var res = await eng.RecognizeAsync(soft);
        var outLines = new List<OcrTextLine>();
        foreach (var line in res.Lines)
        {
            var txt = NormalizeSpaces(line.Text);
            if (string.IsNullOrWhiteSpace(txt)) continue;
            double top = line.Words.Count > 0 ? line.Words.Min(w => w.BoundingRect.Top) : 0;
            double height = line.Words.Count > 0 ? line.Words.Max(w => w.BoundingRect.Height) : 0;
            outLines.Add(new OcrTextLine(txt, top, height));
        }
        outLines.Sort((a, b) => a.Top.CompareTo(b.Top));
        return outLines;
    }

    /// <summary>
    /// Extracts both the Player IGN and top Legend Name from a single Brawlhalla loading-card header crop.
    /// Brawlhalla's fixed order:
    ///   1) Legend Name (top line, largest bold uppercase — e.g. BÖDVAR, CASPIAN, TEROS, THE ARBITER)
    ///   2) Optional Title (e.g. "S32 Combat Master", "Touching Grass", "I Was There", "Magical")
    ///   3) Player Name (IGN)
    ///   4) Optional &lt;Clan&gt; line (wrapped in &lt;...&gt;, sometimes followed by account level badge)
    /// </summary>
    public static async Task<(string? PlayerName, string? LegendName, List<string> RawLines)> ExtractCardAsync(Bitmap cardHeaderRoi)
    {
        // Adaptive upscale targeting ~230px tall card header (sweet spot for Windows.Media.Ocr without over-magnifying JPEG blur)
        var targetScale = Math.Clamp(230f / Math.Max(40, cardHeaderRoi.Height), 2.0f, 3.2f);
        var lines = await ReadLinesAsync(cardHeaderRoi, scale: targetScale, invertRgb: true, softLuma: false);
        var rawStrings = lines.Select(l => l.Text).ToList();
        var (parsed, legend) = ParseCardLines(lines);

        // Fallback pass: soft inverted luminance if RGB inversion missed a line
        if (string.IsNullOrWhiteSpace(parsed) || lines.Count < 2)
        {
            var altLines = await ReadLinesAsync(cardHeaderRoi, scale: targetScale, invertRgb: true, softLuma: true);
            var (altParsed, altLegend) = ParseCardLines(altLines);
            if (!string.IsNullOrWhiteSpace(altParsed) && (string.IsNullOrWhiteSpace(parsed) || altParsed.Length > parsed.Length))
            {
                parsed = altParsed;
                legend = !string.IsNullOrWhiteSpace(altLegend) ? altLegend : legend;
                rawStrings = altLines.Select(l => l.Text).ToList();
            }
            else if (string.IsNullOrWhiteSpace(legend) && !string.IsNullOrWhiteSpace(altLegend))
            {
                legend = altLegend;
            }
        }
        return (parsed, legend, rawStrings);
    }

    /// <summary>
    /// Generates up to 3 general small-font Latin OCR confusable repair candidates when a primary scout lookup misses
    /// (e.g. "tt" -> "it", "rn" -> "m", "cl" -> "d", "ser/scr" -> "ger", "0" -> "o", "1" -> "i").
    /// </summary>
    public static List<string> GenerateOcrFallbacks(string raw)
    {
        var outList = new List<string>();
        var s = raw.Trim();
        if (s.Length < 4 || s.Length > 24 || s.Contains(' ')) return outList;

        void Add(string cand)
        {
            if (!string.Equals(cand, s, StringComparison.OrdinalIgnoreCase) &&
                !outList.Contains(cand, StringComparer.OrdinalIgnoreCase) &&
                outList.Count < 3)
                outList.Add(cand);
        }

        if (s.Contains("tt", StringComparison.OrdinalIgnoreCase)) Add(Regex.Replace(s, "tt", "it", RegexOptions.IgnoreCase));
        if (s.Contains("rn", StringComparison.OrdinalIgnoreCase)) Add(Regex.Replace(s, "rn", "m", RegexOptions.IgnoreCase));
        if (s.Contains("cl", StringComparison.OrdinalIgnoreCase)) Add(Regex.Replace(s, "cl", "d", RegexOptions.IgnoreCase));
        if (Regex.IsMatch(s, "s[ce]r", RegexOptions.IgnoreCase)) Add(Regex.Replace(s, "s[ce]r", "ger", RegexOptions.IgnoreCase));
        else if (s.Contains('s') && s.Length <= 8) Add(s.Replace('s', 'g'));
        if (s.Contains('0')) Add(s.Replace('0', 'o'));
        if (s.Contains('1')) Add(s.Replace('1', 'i'));
        return outList;
    }

    public static (string? PlayerName, string? LegendName) ParseCardLines(IReadOnlyList<OcrTextLine> lines)
    {
        if (lines.Count == 0) return (null, null);

        // Clean stray decorative tokens and drop pure-number lines (e.g., level badge "290", "65")
        var cleaned = new List<OcrTextLine>();
        foreach (var l in lines)
        {
            var txt = CleanLine(l.Text);
            if (string.IsNullOrWhiteSpace(txt)) continue;
            if (Regex.IsMatch(txt, @"^\d{1,4}$")) continue;
            cleaned.Add(l with { Text = txt });
        }
        if (cleaned.Count == 0) return (null, null);

        // 1. Capture & drop the top Legend Name line (always first & largest bold uppercase in Brawlhalla card header)
        string? legend = null;
        var startIdx = 0;
        if (cleaned.Count >= 2)
        {
            var top = cleaned[0].Text;
            if (!LooksLikeClanLine(top))
            {
                // Legend names in Brawlhalla are rendered ALL-CAPS; require mostly uppercase/letters so a missed Legend line isn't confused with a Title
                var letters = top.Count(char.IsLetter);
                var uppers = top.Count(char.IsUpper);
                if (letters >= 3 && (double)uppers / letters >= 0.65)
                    legend = Regex.Replace(top, @"[^A-Za-zÀ-ÿ0-9 '\-]", "").Trim();
            }
            startIdx = 1;
        }
        var remaining = cleaned.Skip(startIdx).ToList();

        // 2. Drop any <Clan> lines (wrapped in <...> or starting with < / ending with > plus optional level number)
        var nonClan = remaining.Where(l => !LooksLikeClanLine(l.Text)).ToList();
        if (nonClan.Count == 0) return (null, legend);

        // 3. Because optional Title ALWAYS appears ABOVE the Player IGN, the LAST remaining line is the Player IGN!
        var ign = nonClan[^1].Text;
        ign = StripTrailingLevelBadge(ign);
        ign = NormalizeSpaces(ign);
        return (ign.Length >= 2 ? ign : null, string.IsNullOrWhiteSpace(legend) ? null : legend);
    }

    static bool LooksLikeClanLine(string text)
    {
        var t = text.Trim();
        if (t.Contains('<') || t.Contains('>') || t.Contains('‹') || t.Contains('›') || t.Contains('«') || t.Contains('»'))
            return true;
        // Occasionally OCR reads "<Clan Name> 290" as "(Clan Name) 290" or "Clan Name> 290"
        if (Regex.IsMatch(t, @"^[\(\[<].+[\)\]>](\s+\d{1,4})?$")) return true;
        return false;
    }

    static string CleanLine(string raw)
    {
        var s = raw.Trim();
        // Strip leading/trailing decorative glyphs that bleed from card frame wings/roses
        s = s.Trim('|', '¦', '•', '·', '—', '–', '_');
        return NormalizeSpaces(s);
    }

    static string StripTrailingLevelBadge(string text)
    {
        // Strip accidental trailing standalone clan/level artifact like "290" separated by space only if preceded by clan bracket
        return Regex.Replace(text, @"\s*<[^>]*>.*$", "").Trim();
    }

    static string NormalizeSpaces(string s) => Regex.Replace(s.Trim(), @"\s+", " ");

    /// <summary>
    /// Clean bicubic upscale + unclipped RGB/luminance inversion with white padding border.
    /// Preserves delicate anti-aliased lowercase strokes without thresholding or ringing artifacts.
    /// </summary>
    static Bitmap Preprocess(Bitmap src, float scale, bool invertRgb, bool softLuma)
    {
        const int pad = 20;
        var sw = Math.Max(1, (int)Math.Round(src.Width * scale));
        var sh = Math.Max(1, (int)Math.Round(src.Height * scale));

        using var scaled = new Bitmap(sw, sh, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(scaled))
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.SmoothingMode = SmoothingMode.HighQuality;
            g.DrawImage(src, new Rectangle(0, 0, sw, sh));
        }

        if (invertRgb || softLuma)
        {
            var rect = new Rectangle(0, 0, sw, sh);
            var data = scaled.LockBits(rect, ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
            try
            {
                var byteCount = Math.Abs(data.Stride) * sh;
                var pixels = new byte[byteCount];
                Marshal.Copy(data.Scan0, pixels, 0, byteCount);

                for (var i = 0; i < byteCount; i += 4)
                {
                    var b = pixels[i];
                    var gVal = pixels[i + 1];
                    var r = pixels[i + 2];
                    if (softLuma)
                    {
                        var luma = 0.299 * r + 0.587 * gVal + 0.114 * b;
                        var v = (byte)(255 - Math.Clamp((int)Math.Round((luma - 25.0) * 1.25), 0, 255));
                        pixels[i] = v;
                        pixels[i + 1] = v;
                        pixels[i + 2] = v;
                    }
                    else
                    {
                        pixels[i] = (byte)(255 - b);
                        pixels[i + 1] = (byte)(255 - gVal);
                        pixels[i + 2] = (byte)(255 - r);
                    }
                    pixels[i + 3] = 255;
                }

                Marshal.Copy(pixels, 0, data.Scan0, byteCount);
            }
            finally
            {
                scaled.UnlockBits(data);
            }
        }

        var padded = new Bitmap(sw + pad * 2, sh + pad * 2, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(padded))
        {
            g.Clear(invertRgb || softLuma ? Color.White : Color.FromArgb(12, 20, 62));
            g.DrawImageUnscaled(scaled, pad, pad);
        }
        return padded;
    }

    static async Task<SoftwareBitmap?> ToSoftwareBitmapAsync(Bitmap bmp)
    {
        using var ms = new MemoryStream();
        bmp.Save(ms, ImageFormat.Bmp);
        ms.Position = 0;
        using var ras = new InMemoryRandomAccessStream();
        await ms.CopyToAsync(ras.AsStreamForWrite());
        ras.Seek(0);
        var decoder = await BitmapDecoder.CreateAsync(ras);
        var sb = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied);
        return sb;
    }
}

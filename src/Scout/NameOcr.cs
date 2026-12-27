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

    public sealed record OcrTextLine(string Text, double Top, double Height, double Left, double Right);

    /// <summary>
    /// How a picture is prepared: its colours inverted, a soft grey, or only what is as bright as the name colour. The last one takes
    /// away the artwork behind the text: a legend's weapon can stick up behind the first letters of a name and swallow them.
    /// </summary>
    public enum Ink { Invert, Soft, Bright }

    public static async Task<string> ReadRawTextAsync(Bitmap roi, float scale = 2.5f)
    {
        var lines = await ReadLinesAsync(roi, scale, Ink.Soft);
        return string.Join(" ", lines.Select(l => l.Text)).Trim();
    }

    public static async Task<List<OcrTextLine>> ReadLinesAsync(Bitmap roi, float scale = 3.0f, Ink ink = Ink.Invert)
    {
        var eng = Engine.Value;
        if (eng == null) return new();

        using var pre = Preprocess(roi, scale, ink);
        using var soft = await ToSoftwareBitmapAsync(pre);
        if (soft == null) return new();

        var res = await eng.RecognizeAsync(soft);
        var outLines = new List<OcrTextLine>();
        foreach (var line in res.Lines)
        {
            var txt = NormalizeSpaces(line.Text);
            if (string.IsNullOrWhiteSpace(txt)) continue;
            double top = line.Words.Count > 0 ? line.Words.Min(w => w.BoundingRect.Top) : 0;
            double left = line.Words.Count > 0 ? line.Words.Min(w => w.BoundingRect.Left) : 0;
            double right = line.Words.Count > 0 ? line.Words.Max(w => w.BoundingRect.Right) : 0;
            double bottom = line.Words.Count > 0 ? line.Words.Max(w => w.BoundingRect.Bottom) : 0;
            // back to pixels of the picture that came in: Preprocess enlarges it and adds a border
            outLines.Add(new OcrTextLine(txt, (top - Pad) / scale, (bottom - top) / scale, (left - Pad) / scale, (right - Pad) / scale));
        }
        outLines.Sort((a, b) => a.Top.CompareTo(b.Top));
        return outLines;
    }

    /// <summary>
    /// Reads one card header (see CardReader for its rows). Every look prepares the picture a little differently: a letter that is
    /// misread at one size is often right at another, so the looks do not all repeat the same mistake.
    /// </summary>
    public static async Task<CardRead> ReadCardAsync(Bitmap header, int look)
    {
        // about 230 px tall suits Windows.Media.Ocr best
        var fit = Math.Clamp(230f / Math.Max(40, header.Height), 2.0f, 3.2f);
        var nameRowHasText = NameRowHasText(header);
        var (size, ink) = (look % 4) switch { 0 => (1f, Ink.Invert), 1 => (1.4f, Ink.Invert), 2 => (1.2f, Ink.Soft), _ => (1.2f, Ink.Invert) };
        var read = CardReader.Read(ToCardLines(await ReadLinesAsync(header, fit * size, ink), header), nameRowHasText);
        if (read.Name != null && !read.Partial) return read;
        // no name, or a piece of one: a second opinion, without the artwork behind the text
        var other = CardReader.Read(ToCardLines(await ReadLinesAsync(header, fit * (look % 2 == 0 ? 1.7f : 1.2f), Ink.Bright), header), nameRowHasText);
        return (other.Name != null && (read.Name == null || !other.Partial)) || (read.Name == null && read.Legend == null && other.Legend != null) ? other with { Legend = other.Legend ?? read.Legend, Centred = other.Centred || read.Centred } : read;
    }

    static List<CardLine> ToCardLines(List<OcrTextLine> lines, Bitmap header) =>
        lines.Select(l => new CardLine(l.Text, (l.Top + l.Height / 2) / header.Height, l.Left / header.Width, l.Right / header.Width)).ToList();

    /// <summary>Player names are always written in the same grey-blue. Finds that colour in the name row, also when nobody can read the letters.</summary>
    public static bool NameRowHasText(Bitmap header)
    {
        int x0 = (int)(header.Width * 0.3), x1 = (int)(header.Width * 0.7);
        int y0 = (int)(header.Height * CardReader.NameBandTop), y1 = (int)Math.Ceiling(header.Height * CardReader.NameBandBottom);
        int total = 0, ink = 0;
        for (var y = y0; y < y1; y++)
            for (var x = x0; x < x1; x++)
            {
                var c = header.GetPixel(x, y);
                total++;
                if (c.B > 125 && c.B > c.R + 14 && c.G >= c.R) ink++;
            }
        return total > 0 && ink >= total * 0.015;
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

    static string NormalizeSpaces(string s) => Regex.Replace(s.Trim(), @"\s+", " ");

    const int Pad = 20, BrightFrom = 80, BrightFull = 200;

    /// <summary>
    /// Clean bicubic upscale + unclipped RGB/luminance inversion with white padding border.
    /// Preserves delicate anti-aliased lowercase strokes without thresholding or ringing artifacts.
    /// </summary>
    static Bitmap Preprocess(Bitmap src, float scale, Ink ink)
    {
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
                    if (ink == Ink.Bright)
                    {
                        // names are (125,150,190) and clans (120,50,190) on (2,3,44): the brightest channel tells text from what is behind it
                        var v = (byte)(255 - Math.Clamp((Math.Max(r, Math.Max(gVal, b)) - BrightFrom) * 255 / (BrightFull - BrightFrom), 0, 255));
                        pixels[i] = v;
                        pixels[i + 1] = v;
                        pixels[i + 2] = v;
                    }
                    else if (ink == Ink.Soft)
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

        var padded = new Bitmap(sw + Pad * 2, sh + Pad * 2, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(padded))
        {
            g.Clear(Color.White);
            g.DrawImageUnscaled(scaled, Pad, Pad);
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

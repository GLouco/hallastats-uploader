using System.Drawing.Imaging;

namespace HallaStatsUploader.Scout;

/// <summary>
/// Captures small normalized ROIs from the Brawlhalla 16:9 viewport purely in memory.
/// Never saves screenshots to disk, never uploads images, and never touches Brawlhalla/DirectX processes.
/// </summary>
static class ScreenCapture
{
    public static Bitmap CaptureRegion(Rectangle screenRect)
    {
        var w = Math.Max(1, screenRect.Width);
        var h = Math.Max(1, screenRect.Height);
        var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.CopyFromScreen(screenRect.Left, screenRect.Top, 0, 0, new Size(w, h), CopyPixelOperation.SourceCopy);
        return bmp;
    }

    public static Bitmap CropFromBitmap(Bitmap source, Rectangle localRect)
    {
        var clamped = Rectangle.Intersect(new Rectangle(0, 0, source.Width, source.Height), localRect);
        if (clamped.Width <= 0 || clamped.Height <= 0)
            return new Bitmap(1, 1, PixelFormat.Format32bppArgb);
        return source.Clone(clamped, PixelFormat.Format32bppArgb);
    }
}

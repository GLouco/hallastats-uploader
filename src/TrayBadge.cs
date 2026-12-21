using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace HallaStatsUploader;

/// <summary>
/// Generates crisp system-tray icons by overlaying a live status dot onto embedded app.ico,
/// properly releasing Win32 HICON handles via DestroyIcon to prevent GDI handle leaks.
/// </summary>
sealed class TrayBadge : IDisposable
{
    public enum State { Connected, Uploading, Error, Paused }

    readonly Dictionary<State, Icon> _cache = new();
    readonly Icon _fallback;

    public TrayBadge()
    {
        _fallback = LoadBaseIcon();
        _cache[State.Connected] = BuildBadgedIcon(Color.FromArgb(34, 197, 94));   // green
        _cache[State.Uploading] = BuildBadgedIcon(Color.FromArgb(34, 211, 238));  // cyan
        _cache[State.Error] = BuildBadgedIcon(Color.FromArgb(239, 68, 68));       // red
        _cache[State.Paused] = BuildBadgedIcon(Color.FromArgb(148, 163, 184));    // gray
    }

    public Icon Get(Engine.Phase phase) => phase switch
    {
        Engine.Phase.Uploading => _cache[State.Uploading],
        Engine.Phase.Paused => _cache[State.Paused],
        Engine.Phase.Error or Engine.Phase.NeedsToken or Engine.Phase.NoFolder => _cache[State.Error],
        _ => _cache[State.Connected],
    };

    static Icon LoadBaseIcon()
    {
        using var s = typeof(TrayBadge).Assembly.GetManifestResourceStream("app.ico");
        return s != null ? new Icon(s, SystemInformation.SmallIconSize) : (Icon)SystemIcons.Application.Clone();
    }

    Icon BuildBadgedIcon(Color dotColor)
    {
        var size = SystemInformation.SmallIconSize;
        var w = Math.Max(16, size.Width);
        var h = Math.Max(16, size.Height);
        using var bmp = new Bitmap(w, h);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.Clear(Color.Transparent);
            g.DrawIcon(_fallback, new Rectangle(0, 0, w, h));

            var d = Math.Max(6, (int)Math.Round(w * 0.42));
            var x = w - d;
            var y = h - d;
            using var ring = new SolidBrush(Color.FromArgb(245, 9, 14, 26));
            g.FillEllipse(ring, x - 1, y - 1, d + 1, d + 1);
            using var fill = new SolidBrush(dotColor);
            g.FillEllipse(fill, x, y, d - 1, d - 1);
        }

        var hIcon = bmp.GetHicon();
        try
        {
            using var tmp = Icon.FromHandle(hIcon);
            return (Icon)tmp.Clone();
        }
        finally
        {
            DestroyIcon(hIcon);
        }
    }

    public void Dispose()
    {
        foreach (var ico in _cache.Values) ico.Dispose();
        _cache.Clear();
        _fallback.Dispose();
    }

    [DllImport("user32.dll", SetLastError = true)]
    static extern bool DestroyIcon(IntPtr hIcon);
}

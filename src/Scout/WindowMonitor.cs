using System.Runtime.InteropServices;
using System.Text;

namespace HallaStatsUploader.Scout;

/// <summary>
/// EAC-safe window monitor: uses ONLY standard user32 window-title and client-rect APIs.
/// Strictly ZERO OpenProcess, ZERO memory reading, ZERO DLL injection, ZERO DirectX hooking.
/// </summary>
static class WindowMonitor
{
    public static bool TryGetForegroundBrawlhalla(out IntPtr hwnd, out Rectangle viewport16x9)
    {
        hwnd = GetForegroundWindow();
        viewport16x9 = Rectangle.Empty;
        if (hwnd == IntPtr.Zero) return false;
        if (!IsBrawlhallaTitle(hwnd)) return false;
        return TryGetViewport16x9(hwnd, out viewport16x9);
    }

    public static bool TryFindVisibleBrawlhalla(out IntPtr hwnd, out Rectangle viewport16x9)
    {
        IntPtr found = IntPtr.Zero;
        EnumWindows((h, _) =>
        {
            if (!IsWindowVisible(h)) return true;
            if (IsBrawlhallaTitle(h))
            {
                found = h;
                return false;
            }
            return true;
        }, IntPtr.Zero);

        hwnd = found;
        viewport16x9 = Rectangle.Empty;
        return found != IntPtr.Zero && TryGetViewport16x9(found, out viewport16x9);
    }

    static bool IsBrawlhallaTitle(IntPtr hwnd)
    {
        var sb = new StringBuilder(64);
        var len = GetWindowText(hwnd, sb, sb.Capacity);
        if (len <= 0) return false;
        return string.Equals(sb.ToString().Trim(), "Brawlhalla", StringComparison.OrdinalIgnoreCase);
    }

    public static bool TryGetViewport16x9(IntPtr hwnd, out Rectangle viewport16x9)
    {
        viewport16x9 = Rectangle.Empty;
        if (!GetClientRect(hwnd, out var rc)) return false;
        var w = rc.Right - rc.Left;
        var h = rc.Bottom - rc.Top;
        if (w < 640 || h < 360) return false;

        var topLeft = new POINT { X = rc.Left, Y = rc.Top };
        if (!ClientToScreen(hwnd, ref topLeft)) return false;

        viewport16x9 = Compute16x9Viewport(new Rectangle(topLeft.X, topLeft.Y, w, h));
        return viewport16x9.Width >= 640 && viewport16x9.Height >= 360;
    }

    /// <summary>Computes the centered 16:9 game viewport inside any client rect (1080p, 1440p, 4K, 21:9, 32:9, 16:10).</summary>
    public static Rectangle Compute16x9Viewport(Rectangle client)
    {
        const double target = 16.0 / 9.0;
        var aspect = (double)client.Width / Math.Max(1, client.Height);
        if (Math.Abs(aspect - target) < 0.03) return client;

        if (aspect > target)
        {
            var vw = (int)Math.Round(client.Height * target);
            var vx = client.X + (client.Width - vw) / 2;
            return new Rectangle(vx, client.Y, vw, client.Height);
        }
        else
        {
            var vh = (int)Math.Round(client.Width / target);
            var vy = client.Y + (client.Height - vh) / 2;
            return new Rectangle(client.X, vy, client.Width, vh);
        }
    }

    public static Rectangle NormToPixels(Rectangle viewport, float nx, float ny, float nw, float nh)
    {
        var x = viewport.X + (int)Math.Round(viewport.Width * nx);
        var y = viewport.Y + (int)Math.Round(viewport.Height * ny);
        var w = Math.Max(8, (int)Math.Round(viewport.Width * nw));
        var h = Math.Max(8, (int)Math.Round(viewport.Height * nh));
        return new Rectangle(x, y, w, h);
    }

    [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }

    delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hWnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr hWnd, StringBuilder sb, int maxCount);
    [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr hWnd, out RECT lpRect);
    [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr hWnd, ref POINT lpPoint);
}

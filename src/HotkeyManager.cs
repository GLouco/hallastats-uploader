using System.Runtime.InteropServices;

namespace HallaStatsUploader;

/// <summary>
/// Global Windows hotkeys via Win32 RegisterHotKey / UnregisterHotKey on a hidden NativeWindow.
/// 100% EAC-safe: uses standard Windows shell hotkey registration (never hooks keyboard input or game processes).
/// </summary>
sealed class HotkeyManager : NativeWindow, IDisposable
{
    const int WM_HOTKEY = 0x0312;
    const uint MOD_ALT = 0x0001;
    const uint MOD_CONTROL = 0x0002;
    const uint MOD_SHIFT = 0x0004;
    const uint MOD_WIN = 0x0008;
    const uint MOD_NOREPEAT = 0x4000;

    public const int IdHud = 1;
    public const int IdCodex = 2;
    public const int IdScout = 3;

    readonly HashSet<int> _registered = new();

    public event Action<int>? Pressed;

    public HotkeyManager()
    {
        CreateHandle(new CreateParams { Caption = "HallaStatsHotkeyHost" });
    }

    public (bool HudOk, bool CodexOk, bool ScoutOk) Rebind(string? hudSpec, string? codexSpec, string? scoutSpec)
    {
        UnregisterAll();
        var ok1 = RegisterSpec(IdHud, hudSpec);
        var ok2 = RegisterSpec(IdCodex, codexSpec);
        var ok3 = RegisterSpec(IdScout, scoutSpec);
        return (ok1, ok2, ok3);
    }

    bool RegisterSpec(int id, string? spec)
    {
        if (string.IsNullOrWhiteSpace(spec)) return true; // disabled by user
        if (!TryParse(spec, out var mod, out var vk))
        {
            Log.Write($"hotkey ignored (invalid spec '{spec}')");
            return false;
        }
        var ok = RegisterHotKey(Handle, id, mod | MOD_NOREPEAT, vk);
        if (ok) _registered.Add(id);
        else Log.Write($"hotkey '{spec}' could not be registered (already in use by another app?)");
        return ok;
    }

    public static bool TryParse(string? spec, out uint modifiers, out uint vk)
    {
        modifiers = 0;
        vk = 0;
        if (string.IsNullOrWhiteSpace(spec)) return false;

        Keys key = Keys.None;
        foreach (var raw in spec.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            switch (raw.ToLowerInvariant())
            {
                case "alt": modifiers |= MOD_ALT; break;
                case "ctrl": case "control": modifiers |= MOD_CONTROL; break;
                case "shift": modifiers |= MOD_SHIFT; break;
                case "win": case "windows": modifiers |= MOD_WIN; break;
                default:
                    if (raw.Length == 1 && char.IsLetterOrDigit(raw[0]))
                    {
                        var ch = char.ToUpperInvariant(raw[0]);
                        key = char.IsDigit(ch) ? (Keys)((int)Keys.D0 + (ch - '0')) : (Keys)ch;
                    }
                    else if (Enum.TryParse<Keys>(raw, ignoreCase: true, out var parsed))
                    {
                        key = parsed;
                    }
                    else return false;
                    break;
            }
        }
        if (key == Keys.None) return false;
        // Require at least one modifier unless using a function key (F1-F24)
        var isFn = key >= Keys.F1 && key <= Keys.F24;
        if (modifiers == 0 && !isFn) return false;
        vk = (uint)key;
        return true;
    }

    public static string FormatKeys(Keys keyData)
    {
        var key = keyData & Keys.KeyCode;
        if (key is Keys.None or Keys.ControlKey or Keys.ShiftKey or Keys.Menu or Keys.LWin or Keys.RWin)
            return "";
        var parts = new List<string>();
        if (keyData.HasFlag(Keys.Control)) parts.Add("Ctrl");
        if (keyData.HasFlag(Keys.Alt)) parts.Add("Alt");
        if (keyData.HasFlag(Keys.Shift)) parts.Add("Shift");
        var isFn = key >= Keys.F1 && key <= Keys.F24;
        if (parts.Count == 0 && !isFn) return "";
        var name = key is >= Keys.D0 and <= Keys.D9 ? ((char)('0' + (key - Keys.D0))).ToString() : key.ToString();
        parts.Add(name);
        return string.Join("+", parts);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_HOTKEY)
        {
            var id = m.WParam.ToInt32();
            Pressed?.Invoke(id);
            return;
        }
        base.WndProc(ref m);
    }

    void UnregisterAll()
    {
        foreach (var id in _registered)
            try { UnregisterHotKey(Handle, id); } catch { }
        _registered.Clear();
    }

    public void Dispose()
    {
        UnregisterAll();
        if (Handle != IntPtr.Zero) DestroyHandle();
    }

    [DllImport("user32.dll", SetLastError = true)]
    static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    static extern bool UnregisterHotKey(IntPtr hWnd, int id);
}

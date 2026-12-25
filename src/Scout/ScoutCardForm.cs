namespace HallaStatsUploader.Scout;

/// <summary>
/// Loading-screen scout card: one glass strip at the bottom of the game with one opponent, or two side by side.
/// Passive: click-through and never focused. Fades in, and fades out a few seconds after the match has loaded.
/// </summary>
sealed class ScoutCardForm : PassiveOverlayWindow
{
    static readonly OpponentCard.Options Opts = new(IntelRows: 1);

    readonly System.Windows.Forms.Timer _hideTimer = new();
    List<ScoutPlayer> _players = [];
    string _hudHotkey = "Alt+T";
    float _s = 1f;

    public ScoutCardForm() : base("HallaStats Live Scout")
    {
        _hideTimer.Tick += (_, _) =>
        {
            _hideTimer.Stop();
            Fader.FadeOut();
        };
    }

    public void ShowOpponents(List<ScoutPlayer> players, Rectangle viewport16x9, int autoHideSeconds, string hudHotkey)
    {
        if (players.Count == 0) return;
        _hideTimer.Stop();

        _players = players.Take(2).ToList();
        _hudHotkey = string.IsNullOrWhiteSpace(hudHotkey) ? "Alt+T" : hudHotkey;
        var target = viewport16x9.Width >= 640 ? viewport16x9 : Screen.PrimaryScreen!.WorkingArea;
        _s = OverlayTheme.GameScale(target, DpiAt(target));

        var ideal = (_players.Count == 1 ? 700f : 1180f) * _s;
        var w = (int)Math.Min(ideal, target.Width - 32f * _s);
        var g = OverlayTheme.MeasureGraphics;
        var tallest = _players.Select((p, i) => OpponentCard.Layout(g, p, Column(i, w), _s, Opts, false, out _)).Max();
        var h = (int)Math.Ceiling(tallest + 14f * _s + FooterH);

        Bounds = new Rectangle(target.Left + (target.Width - w) / 2, Math.Max(target.Top + 8, target.Bottom - h - (int)(24 * _s)), w, h);
        Invalidate();
        Fader.Show();

        _ = PortraitCache.PrefetchForPlayersAsync(_players, () =>
        {
            if (!IsDisposed && IsHandleCreated)
                try { BeginInvoke(Invalidate); } catch { }
        });

        // safety net when the end of the loading screen is never seen
        _hideTimer.Interval = Math.Clamp(autoHideSeconds + 25, 20, 45) * 1000;
        _hideTimer.Start();
    }

    public void ScheduleHideAfterLoading(int autoHideSeconds)
    {
        if (!Fader.IsShown) return;
        _hideTimer.Stop();
        _hideTimer.Interval = Math.Clamp(autoHideSeconds, 1, 30) * 1000;
        _hideTimer.Start();
    }

    float FooterH => 32f * _s;

    RectangleF Column(int i, float w)
    {
        var pad = 18f * _s;
        if (_players.Count == 1) return new RectangleF(pad, 14f * _s, w - pad * 2, 0);
        var half = w / 2f;
        return new RectangleF(i * half + pad, 14f * _s, half - pad * 2, 0);
    }

    protected override void Draw(Graphics g)
    {
        var s = _s;
        var accent = EsportsCardPanel.TierAccentColors(_players.FirstOrDefault(p => p.Found)?.Tier).Top;
        OverlayTheme.DrawGlassSurface(g, new RectangleF(0, 0, Width, Height), accent, s);
        for (var i = 0; i < _players.Count; i++) OpponentCard.Layout(g, _players[i], Column(i, Width), s, Opts, true, out _);
        if (_players.Count > 1) OverlayTheme.Line(g, Width / 2f, 16f * s, Width / 2f, Height - FooterH - 4f * s);
        OverlayTheme.DrawKeycapHint(g, _hudHotkey, "for more", 18f * s, Height - 17f * s, s);
        OverlayTheme.Text(g, "HALLASTATS", OverlayTheme.F(Face.DisplayBold, 12f, s), OverlayTheme.TextDim, new RectangleF(Width - 160f * s, Height - 27f * s, 142f * s, 20f * s), StringAlignment.Far);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _hideTimer.Dispose();
        base.Dispose(disposing);
    }
}

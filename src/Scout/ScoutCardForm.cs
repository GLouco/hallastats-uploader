namespace HallaStatsUploader.Scout;

/// <summary>
/// Loading-screen scout card: one glass strip at the bottom of the game with one opponent, or two side by side.
/// There are only a few seconds to read it, so each opponent gets three things: how good they are, one note, and one thing to do.
/// Legends, records, grades and the other habits are in the Tactical HUD.
/// Passive: click-through and never focused. Fades in, and fades out a few seconds after the match has loaded.
/// </summary>
sealed class ScoutCardForm : PassiveOverlayWindow
{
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

        var ideal = (_players.Count == 1 ? 540f : 1040f) * _s;
        var w = (int)Math.Min(ideal, target.Width - 32f * _s);
        var tips = _players.Any(p => p.Found && CounterPlay.Best(p.TopHabits) != null);
        var h = (int)Math.Ceiling((14f + HeadH + (tips ? 12f + TipH : 0f)) * _s + FooterH);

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

    const float HeadH = 54f, TipH = 52f;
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
        for (var i = 0; i < _players.Count; i++) DrawPlayer(g, _players[i], Column(i, Width), s);
        if (_players.Count > 1) OverlayTheme.Line(g, Width / 2f, 16f * s, Width / 2f, Height - FooterH - 4f * s);
        OverlayTheme.DrawKeycapHint(g, _hudHotkey, "for more", 18f * s, Height - 17f * s, s);
    }

    void DrawPlayer(Graphics g, ScoutPlayer p, RectangleF c, float s)
    {
        // their legend's picture ties the column to the player on the loading screen
        var (icon, legend, _) = EsportsCardPanel.ResolvePrimaryLegend(p);
        var head = HeadH * s;
        OverlayTheme.DrawLegendAvatar(g, icon, legend ?? p.QueryName, new RectangleF(c.X, c.Y, head, head), 8f * s, OverlayTheme.HairlineRim, 1f, s);
        var x = c.X + head + 14f * s;
        var right = c.Right;

        if (p.Found)
        {
            var (value, label, color) = Strength(p, _players.Count > 1);
            var vf = OverlayTheme.F(Face.DisplayBold, 34f, s);
            var lf = OverlayTheme.F(Face.Semi, OverlayTheme.SizeBody, s);
            var w = Math.Max(OverlayTheme.Width(g, value, vf), OverlayTheme.Width(g, label, lf)) + 2;
            OverlayTheme.Text(g, value, vf, OverlayTheme.TextPrimary, new RectangleF(right - w, c.Y - 2f * s, w, 36f * s), StringAlignment.Far);
            OverlayTheme.Text(g, label, lf, color, new RectangleF(right - w, c.Y + 34f * s, w, 20f * s), StringAlignment.Far);
            right -= w + 14f * s;
        }

        var (note, noteColor) = Note(p, _players.Count > 1);
        OverlayTheme.Text(g, OpponentCard.DisplayName(p), OverlayTheme.F(Face.Semi, 20f, s), OverlayTheme.TextPrimary, new RectangleF(x, c.Y + 1f * s, right - x, 28f * s));
        OverlayTheme.Text(g, note, OverlayTheme.F(Face.Semi, 15f, s), noteColor, new RectangleF(x, c.Y + 30f * s, right - x, 22f * s));

        if (!p.Found || CounterPlay.Best(p.TopHabits) is not { } tip) return;
        var box = new RectangleF(c.X, c.Y + (HeadH + 12f) * s, c.Width, TipH * s);
        OverlayTheme.FillRoundedSolid(g, box, OverlayTheme.RadiusControl * s, Color.FromArgb(30, OverlayTheme.AccentGold), Color.FromArgb(80, OverlayTheme.AccentGold));
        var tx = box.X + 14f * s;
        var tw = box.Width - 28f * s;
        var alone = tip.Because.Length == 0;
        OverlayTheme.Text(g, tip.Do, OverlayTheme.F(Face.Semi, 19f, s), OverlayTheme.AccentGold, new RectangleF(tx, box.Y + (alone ? 13f : 4f) * s, tw, 26f * s));
        var because = p.AnalyzedMatches is 1 or 2 ? $"{tip.Because} (only {p.AnalyzedMatches} {(p.AnalyzedMatches == 1 ? "game" : "games")} seen)" : tip.Because;
        if (!alone) OverlayTheme.Text(g, because, OverlayTheme.F(Face.Text, OverlayTheme.SizeBody, s), OverlayTheme.TextMuted, new RectangleF(tx, box.Y + 29f * s, tw, 19f * s));
    }

    /// <summary>One number for how good they are. In a 2v2 that is their 2v2 Elo when it is known.</summary>
    static (string Value, string Label, Color Color) Strength(ScoutPlayer p, bool teams)
    {
        if (p.Best2v2Elo is int two && (teams || p.Elo == null)) return ($"{two:N0}", "2v2 Elo", OverlayTheme.TextMuted);
        if (p.Elo is not int elo) return ("", "Unranked", OverlayTheme.TextMuted);
        var tier = string.IsNullOrWhiteSpace(p.Tier) ? "Elo" : p.Tier!.Trim();
        return ($"{elo:N0}", teams ? $"{tier}, 1v1" : tier, EsportsCardPanel.TierAccentColors(p.Tier).Top);
    }

    /// <summary>The one remark that matters most. Doubt about who it is comes first: it puts everything else in question.</summary>
    static (string Text, Color Color) Note(ScoutPlayer p, bool teams)
    {
        if (!p.Found) return (OpponentCard.UnmatchedNote(p), OverlayTheme.TextMuted);
        if (p.Ambiguous) return ("Shared name, may be someone else", OverlayTheme.TextMuted);
        bool Has(string tag) => p.Tags.Any(t => t.Contains(tag, StringComparison.OrdinalIgnoreCase));
        if (Has("SMURF")) return ("Could be a smurf", OverlayTheme.AccentRed);
        if (Has("STREAK")) return ("On a hot streak", OverlayTheme.AccentRed);
        if (Has("OFF-MAIN")) return ("Not on their main", OverlayTheme.AccentGreen);
        if (Has("PEAKED") && p.PeakElo is int peak) return (teams ? $"Peaked at {peak:N0} in 1v1" : $"Peaked at {peak:N0}", OverlayTheme.AccentRed);
        if (Has("ON MAIN")) return ("On their main", OverlayTheme.AccentRed);
        return p.Winrate is double wr ? ($"Wins {wr:0}% of games", OverlayTheme.WinrateColor(wr)) : ("", OverlayTheme.TextMuted);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _hideTimer.Dispose();
        base.Dispose(disposing);
    }
}

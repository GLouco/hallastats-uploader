namespace HallaStatsUploader.Scout;

/// <summary>
/// The two click-through wings on Brawlhalla's podium screen, in the empty left (2%-25.6%) and right (74.4%-98%) margins of the 16:9 picture.
///   - Left: your match. Result and grade first, then the four numbers that explain it, damage, best weapon and habits.
///   - Right: the opponent (1v1) or both opponents (2v2). Rank and Elo first, then what they played, head to head and habits.
/// They fade in and out, except for a new LOADING screen: <see cref="Hide"/> takes them away at once. 100% native GDI+ (0 WebView2).
/// </summary>
sealed class PodiumOverlayForm : IDisposable
{
    readonly Wing _leftWing;
    readonly Wing _rightWing;
    readonly System.Windows.Forms.Timer _maxHideTimer = new() { Interval = 90_000 };

    Rectangle _viewport;
    string? _headline;
    string _hudHotkey = "Alt+T";
    SessionResult? _session;
    RecapResult? _recap;
    List<ScoutPlayer> _opponents = new();
    bool _disposed;

    /// <summary>Shown and not fading out.</summary>
    public bool IsVisible => !_disposed && (_leftWing.Fader.IsShown || _rightWing.Fader.IsShown);
    /// <summary>Anything still on screen, a fade-out included.</summary>
    internal bool IsOnScreen => !_disposed && (_leftWing.Visible || _rightWing.Visible);
    internal IReadOnlyList<PassiveOverlayWindow> WindowsForTest => [_leftWing, _rightWing];
    public Rectangle LeftWingScreenBounds => _leftWing.Bounds;
    public Rectangle RightWingScreenBounds => _rightWing.Bounds;
    public int RenderedOpponentCount => Math.Min(2, _opponents.Count);

    public PodiumOverlayForm()
    {
        _leftWing = new Wing("HallaStats Podium Breakdown", LayoutLeft, () => _recap is { Status: "done" } r ? OverlayTheme.ResultColor(r.Won) : OverlayTheme.AccentCyan);
        _rightWing = new Wing("HallaStats Podium Opponent", LayoutRight, () => EsportsCardPanel.TierAccentColors(_opponents.FirstOrDefault()?.Tier).Top);
        _maxHideTimer.Tick += (_, _) => FadeOut();
    }

    public void ShowForPodium(
        Rectangle viewport16x9,
        string? headline,
        List<ScoutPlayer> lastOpponents,
        SessionResult? session,
        string hudHotkey,
        RecapResult? existingRecap = null)
    {
        if (_disposed) return;
        _viewport = viewport16x9.Width >= 640 ? viewport16x9 : Screen.PrimaryScreen!.WorkingArea;
        if (!string.IsNullOrWhiteSpace(headline)) _headline = headline;
        if (session != null) _session = session;
        if (!string.IsNullOrWhiteSpace(hudHotkey)) _hudHotkey = hudHotkey;
        if (existingRecap != null) _recap = existingRecap;
        if (lastOpponents.Count > 0) _opponents = lastOpponents.Take(2).ToList();

        PrefetchPortraits();
        PositionAndShowWings();
        RestartMaxHide(90_000);
    }

    public void ResetForNewMatch()
    {
        _recap = null;
        _headline = null;
    }

    public void UpdateSession(SessionResult session)
    {
        if (_disposed) return;
        _session = session;
        if (IsVisible) PositionAndShowWings();
    }

    public void UpdateRecap(RecapResult recap)
    {
        if (_disposed) return;
        _recap = recap;
        PrefetchPortraits();
        if (!IsVisible) return;
        PositionAndShowWings();
        RestartMaxHide(45_000);
    }

    void RestartMaxHide(int ms)
    {
        _maxHideTimer.Stop();
        _maxHideTimer.Interval = ms;
        _maxHideTimer.Start();
    }

    /// <summary>Gone at once, also in the middle of a fade: nothing may cover a new loading screen.</summary>
    public void Hide()
    {
        _maxHideTimer.Stop();
        if (_disposed) return;
        _leftWing.Fader.HideNow();
        _rightWing.Fader.HideNow();
    }

    /// <summary>For when the podium simply ends. Showing the wings again during the fade brings them back.</summary>
    public void FadeOut()
    {
        _maxHideTimer.Stop();
        if (_disposed) return;
        _leftWing.Fader.FadeOut();
        _rightWing.Fader.FadeOut();
    }

    public (Bitmap? Left, Bitmap? Right) RenderWingsToBitmaps() => (_leftWing.Capture(), _rightWing.Capture());

    void PrefetchPortraits()
    {
        var urls = new List<string?>();
        if (_recap != null)
        {
            urls.Add(_recap.LegendIconUrl);
            urls.Add(_recap.OpponentLegendIconUrl);
        }
        foreach (var opp in _opponents.Take(2))
        {
            urls.Add(opp.CurrentLegendIconUrl);
            foreach (var l in opp.TopLegends.Take(3)) urls.Add(l.IconUrl);
        }
        _ = PortraitCache.PrefetchUrlsAsync(urls, () =>
        {
            if (_disposed) return;
            try
            {
                if (_leftWing.IsHandleCreated && _leftWing.Visible) _leftWing.BeginInvoke(_leftWing.Invalidate);
                if (_rightWing.IsHandleCreated && _rightWing.Visible) _rightWing.BeginInvoke(_rightWing.Invalidate);
            }
            catch { }
        });
    }

    void PositionAndShowWings()
    {
        var (leftMax, rightMax) = PodiumDetector.ComputeWingBounds(_viewport);
        _leftWing.ShowIn(leftMax, _viewport, _hudHotkey);
        if (_opponents.Count > 0 || !string.IsNullOrWhiteSpace(_recap?.OpponentName)) _rightWing.ShowIn(rightMax, _viewport, _hudHotkey);
        else _rightWing.Fader.HideNow();
    }

    // ---- left wing: your match ----
    float LayoutLeft(Graphics g, RectangleF r, float s, int habits, bool draw)
    {
        var y = r.Y;
        if (_recap is not { Status: "done" } m)
        {
            if (draw)
            {
                OverlayTheme.Text(g, "MATCH OVER", OverlayTheme.F(Face.DisplayBold, 28f, s), OverlayTheme.TextPrimary, new RectangleF(r.X, y, r.Width, 32f * s));
                OverlayTheme.Text(g, "Analysing your replay…", OverlayTheme.F(Face.Semi, OverlayTheme.SizeBody, s), OverlayTheme.AccentCyan, new RectangleF(r.X, y + 32f * s, r.Width, 20f * s));
            }
            y += 64f * s;
            if (_session != null) y += SessionStats(g, _session, new RectangleF(r.X, y, r.Width, 0), s, draw) + 12f * s;
            else if (!string.IsNullOrWhiteSpace(_headline))
            {
                if (draw) OverlayTheme.Text(g, _headline, OverlayTheme.F(Face.Semi, OverlayTheme.SizeBody, s), OverlayTheme.TextPrimary, new RectangleF(r.X, y, r.Width, 20f * s));
                y += 28f * s;
            }
            if (draw) OverlayTheme.Text(g, "Your grade, stats and habits appear here.", OverlayTheme.F(Face.Text, OverlayTheme.SizeSmall, s), OverlayTheme.TextDim, new RectangleF(r.X, y, r.Width, 18f * s));
            return y + 18f * s - r.Y;
        }

        // result and grade: readable from the corner of the eye
        var hasGrade = !string.IsNullOrWhiteSpace(m.Grade);
        if (draw)
        {
            var x = r.X;
            var right = r.Right;
            if (!string.IsNullOrWhiteSpace(m.Legend) || !string.IsNullOrWhiteSpace(m.LegendIconUrl))
            {
                OverlayTheme.DrawLegendAvatar(g, m.LegendIconUrl, m.Legend, new RectangleF(x, y + 2f * s, 54f * s, 54f * s), 8f * s, OverlayTheme.HairlineRim, 1f, s);
                x += 66f * s;
            }
            if (hasGrade)
            {
                MatchParts.GradeTile(g, m.Grade!, m.Score, new RectangleF(right - 58f * s, y, 58f * s, 60f * s), s);
                right -= 68f * s;
            }
            OverlayTheme.Text(g, m.Won switch { true => "VICTORY", false => "DEFEAT", null => "MATCH OVER" }, OverlayTheme.F(Face.DisplayBold, 30f, s),
                m.Won == null ? OverlayTheme.TextPrimary : OverlayTheme.ResultColor(m.Won), new RectangleF(x, y + 1f * s, right - x, 34f * s));
            var sub = string.Join("  ", new[] { m.Legend, m.Map }.Where(t => !string.IsNullOrWhiteSpace(t)));
            OverlayTheme.Text(g, sub.Length > 0 ? sub : m.Mode ?? "Brawlhalla", OverlayTheme.F(Face.Text, OverlayTheme.SizeBody, s), OverlayTheme.TextMuted, new RectangleF(x, y + 35f * s, right - x, 20f * s));
        }
        y += 60f * s;

        if (m.Badges.Count > 0)
        {
            y += 12f * s;
            if (draw)
            {
                var x = r.X;
                foreach (var b in m.Badges.Where(b => !string.IsNullOrWhiteSpace(b)))
                {
                    if (x + OverlayTheme.TagWidth(g, b, s) > r.Right) break;
                    x = OverlayTheme.Tag(g, b, x, y, 20f * s, OverlayTheme.AccentCyan, s) + 6f * s;
                }
            }
            y += 20f * s;
        }

        if (m.Stats is { } st)
        {
            var cells = new List<(string, string, Color)>();
            if (st.Kos != null || st.Falls != null) cells.Add(("KOs – Falls", $"{st.Kos ?? 0} – {st.Falls ?? 0}", OverlayTheme.TextPrimary));
            if (st.Accuracy is double acc) cells.Add(("Accuracy", $"{acc:0.0}%", acc >= 42 ? OverlayTheme.AccentGreen : OverlayTheme.TextPrimary));
            if (st.NeutralWinPct is double nw) cells.Add(("Neutral won", $"{nw:0.0}%", nw >= 52 ? OverlayTheme.AccentGreen : nw >= 45 ? OverlayTheme.TextPrimary : OverlayTheme.AccentRed));
            if (st.DmgPerOpening is double dpo) cells.Add(("Dmg/opening", $"{dpo:0.0}", OverlayTheme.TextPrimary));
            if (cells.Count > 0)
            {
                y += 14f * s;
                y += MatchParts.Columns(g, cells, new RectangleF(r.X, y, r.Width, 0), s, draw);
            }
            if (st.DamageDealt is int dealt && st.DamageTaken is int taken)
            {
                y += 12f * s;
                if (draw) MatchParts.DamageBar(g, dealt, taken, new RectangleF(r.X, y, r.Width, 28f * s), s);
                y += 28f * s;
            }
        }

        var wep = m.WeaponBreakdown.OrderByDescending(w => w.IsBest).ThenByDescending(w => w.EffectiveDamage).FirstOrDefault();
        var best = !string.IsNullOrWhiteSpace(m.BestWeapon) ? m.BestWeapon!.Trim() : wep?.DisplayName;
        if (!string.IsNullOrWhiteSpace(best))
        {
            y += 14f * s;
            if (draw)
            {
                var hit = m.WeaponBreakdown.FirstOrDefault(w => w.DisplayName.Equals(best, StringComparison.OrdinalIgnoreCase));
                MatchParts.WeaponRow(g, best!, hit, new RectangleF(r.X, y, r.Width, 40f * s), s);
            }
            y += 40f * s;
        }

        y += MatchParts.Habits(g, "Your habits", m.TopHabits, habits, new RectangleF(r.X, y, r.Width, 0), s, draw);

        if (_session != null)
        {
            y += 12f * s;
            if (draw)
            {
                OverlayTheme.Line(g, r.X, y, r.Right, y);
                var streak = StreakText(_session.Streak);
                var f = OverlayTheme.F(Face.Semi, OverlayTheme.SizeSmall, s);
                OverlayTheme.Text(g, $"Session {_session.SessionWins}W {_session.SessionLosses}L" + (string.IsNullOrWhiteSpace(_session.AvgGrade) ? "" : $", {_session.AvgGrade} average"), f, OverlayTheme.TextMuted, new RectangleF(r.X, y + 9f * s, r.Width * 0.65f, 18f * s));
                OverlayTheme.Text(g, streak, f, _session.Streak > 0 ? OverlayTheme.AccentGreen : OverlayTheme.AccentRed, new RectangleF(r.X, y + 9f * s, r.Width, 18f * s), StringAlignment.Far);
            }
            y += 27f * s;
        }
        return y - r.Y;
    }

    static string StreakText(int streak) => streak switch
    {
        >= 2 => $"{streak} wins in a row",
        <= -2 => $"{-streak} losses in a row",
        _ => "",
    };

    static float SessionStats(Graphics g, SessionResult x, RectangleF r, float s, bool draw)
    {
        var cells = new List<(string, string, Color)>
        {
            ("Session", $"{x.SessionWins} – {x.SessionLosses}", x.SessionWins >= x.SessionLosses ? OverlayTheme.AccentGreen : OverlayTheme.AccentRed),
            ("Streak", x.Streak == 0 ? "–" : $"{Math.Abs(x.Streak)}{(x.Streak > 0 ? "W" : "L")}", x.Streak > 0 ? OverlayTheme.AccentGreen : x.Streak < 0 ? OverlayTheme.AccentRed : OverlayTheme.TextMuted),
            ("Average", string.IsNullOrWhiteSpace(x.AvgGrade) ? "–" : x.AvgGrade!, string.IsNullOrWhiteSpace(x.AvgGrade) ? OverlayTheme.TextMuted : EsportsCardPanel.GradeColor(x.AvgGrade!)),
            ("Elo", x.Elo is int e ? $"{e:N0}" : "–", OverlayTheme.TextPrimary),
        };
        return MatchParts.Columns(g, cells, r, s, draw);
    }

    // ---- right wing: who you played ----
    float LayoutRight(Graphics g, RectangleF r, float s, int habits, bool draw)
    {
        if (_opponents.Count < 2) return Opponent(g, _opponents.FirstOrDefault(), r, s, habits, single: true, draw);
        var y = r.Y;
        for (var i = 0; i < 2; i++)
        {
            if (i > 0)
            {
                if (draw) OverlayTheme.Line(g, r.X, y + 14f * s, r.Right, y + 14f * s);
                y += 28f * s;
            }
            y += Opponent(g, _opponents[i], new RectangleF(r.X, y, r.Width, 0), s, Math.Min(2, habits), single: false, draw);
        }
        return y - r.Y;
    }

    float Opponent(Graphics g, ScoutPlayer? p, RectangleF r, float s, int habits, bool single, bool draw)
    {
        var y = r.Y;
        var known = p is { Found: true };
        // after the match the replay has the real name: better than text that matched nobody
        var fromReplay = single && !string.IsNullOrWhiteSpace(_recap?.OpponentName) ? _recap!.OpponentName : null;
        var name = p is { Found: false } && fromReplay != null ? fromReplay : p != null ? OpponentCard.DisplayName(p) : _recap?.OpponentName ?? "Opponent";
        var played = single && !string.IsNullOrWhiteSpace(_recap?.OpponentLegend) ? _recap!.OpponentLegend : p?.CurrentLegend;
        var playedIcon = single && !string.IsNullOrWhiteSpace(_recap?.OpponentLegendIconUrl) ? _recap!.OpponentLegendIconUrl : p?.CurrentLegendIconUrl;
        var headH = 60f * s;

        if (draw)
        {
            var x = r.X;
            if (known && !string.IsNullOrWhiteSpace(p!.Tier))
            {
                OverlayTheme.DrawIconFit(g, AssetIcons.GetTierIcon(p.Tier), new RectangleF(x, y, 46f * s, headH));
                x += 58f * s;
            }
            else if (!string.IsNullOrWhiteSpace(played) || !string.IsNullOrWhiteSpace(playedIcon))
            {
                OverlayTheme.DrawLegendAvatar(g, playedIcon, played, new RectangleF(x, y + 2f * s, 54f * s, 54f * s), 8f * s, OverlayTheme.HairlineRim, 1f, s);
                x += 66f * s;
            }

            var right = r.Right;
            var nameFont = OverlayTheme.F(Face.Semi, 19f, s);
            if (known && OpponentCard.Tags(p!).FirstOrDefault() is string tag)
            {
                var tw = OverlayTheme.TagWidth(g, tag, s);
                if (right - tw - 8f * s - x >= Math.Min(OverlayTheme.Width(g, name, nameFont), 150f * s))
                {
                    OverlayTheme.Tag(g, tag, right, y + 2f * s, 19f * s, OpponentCard.TagColor(tag), s, alignRight: true);
                    right -= tw + 8f * s;
                }
            }
            OverlayTheme.Text(g, name, nameFont, OverlayTheme.TextPrimary, new RectangleF(x, y - 1f * s, right - x, 25f * s));

            if (!known)
            {
                var sub = string.IsNullOrWhiteSpace(played) ? "No stats for this player" : $"{played}, no stats for this player";
                OverlayTheme.Text(g, sub, OverlayTheme.F(Face.Text, OverlayTheme.SizeBody, s), OverlayTheme.TextMuted, new RectangleF(x, y + 28f * s, r.Right - x, 20f * s));
            }
            else
            {
                if (p!.Elo is int elo)
                {
                    var f = OverlayTheme.F(Face.DisplayBold, 28f, s);
                    var w = OverlayTheme.Width(g, $"{elo:N0}", f);
                    OverlayTheme.Text(g, $"{elo:N0}", f, OverlayTheme.TextPrimary, new RectangleF(x, y + 26f * s, w + 2, 34f * s));
                    x += w + 12f * s;
                }
                var tier = string.IsNullOrWhiteSpace(p.Tier) ? "Unranked" : p.Tier!.Trim();
                var region = string.IsNullOrWhiteSpace(p.Region) ? "" : $", {p.Region!.Trim().ToUpperInvariant()}";
                OverlayTheme.Text(g, tier + region, OverlayTheme.F(Face.Semi, OverlayTheme.SizeBody, s), string.IsNullOrWhiteSpace(p.Tier) ? OverlayTheme.TextMuted : EsportsCardPanel.TierAccentColors(p.Tier).Top, new RectangleF(x, y + 26f * s, r.Right - x, 18f * s));
                OverlayTheme.Text(g, p.PeakElo is int pk and > 0 ? $"Peak {pk:N0}" : p.GamesPlayed is int gp and > 0 ? $"{gp:N0} games" : "", OverlayTheme.F(Face.Text, OverlayTheme.SizeSmall, s), OverlayTheme.TextDim, new RectangleF(x, y + 43f * s, r.Right - x, 17f * s));
            }
        }
        y += headH;

        if (!known)
        {
            if (!single) return y - r.Y;
            y += 10f * s;
            const string text = "Your replay is uploading. Their stats appear on HallaStats once it is analysed.";
            var f = OverlayTheme.F(Face.Text, OverlayTheme.SizeBody, s);
            var h = OverlayTheme.ParagraphHeight(g, text, f, r.Width);
            if (draw) OverlayTheme.Paragraph(g, text, f, OverlayTheme.TextMuted, new RectangleF(r.X, y, r.Width, h + 2));
            return y + h - r.Y;
        }

        // three facts about the matchup
        var cells = new List<(string, string, Color)>();
        if (p!.H2H is { } h2h)
        {
            var wins = h2h.Wins + (_recap?.Won == true ? 1 : 0);
            var losses = h2h.Losses + (_recap?.Won == false ? 1 : 0);
            cells.Add(("You vs them", $"{wins} – {losses}", wins >= losses ? OverlayTheme.AccentGreen : OverlayTheme.AccentRed));
        }
        if (p.Winrate is double wr) cells.Add((p.Wins is int w1 && p.Losses is int l1 && (w1 + l1) < 1000 ? $"{w1}W {l1}L" : "Win rate", $"{wr:0.0}%", OverlayTheme.WinrateColor(wr)));
        if (!string.IsNullOrWhiteSpace(p.AvgGrade)) cells.Add(("Average", p.AvgScore is int sc ? $"{p.AvgGrade} {sc}" : p.AvgGrade!, EsportsCardPanel.GradeColor(p.AvgGrade!)));
        if (cells.Count > 0)
        {
            y += 12f * s;
            y += MatchParts.Columns(g, cells, new RectangleF(r.X, y, r.Width, 0), s, draw);
        }

        // what they played, then their other mains
        var legends = p.TopLegends.Where(l => !string.IsNullOrWhiteSpace(l.Name)).ToList();
        if (!string.IsNullOrWhiteSpace(played))
        {
            var cur = legends.FirstOrDefault(l => l.Name.Equals(played, StringComparison.OrdinalIgnoreCase)) ?? new ScoutLegend { Name = played!, IconUrl = playedIcon };
            legends.Remove(cur);
            y += 12f * s;
            if (draw) MatchParts.PlayedRow(g, cur, new RectangleF(r.X, y, r.Width, 40f * s), s);
            y += 40f * s;
        }
        legends = legends.Take(string.IsNullOrWhiteSpace(played) ? 3 : 2).ToList();
        if (single && legends.Count > 0)
        {
            y += 8f * s;
            if (draw)
            {
                var gap = 8f * s;
                var cw = (r.Width - gap * (legends.Count - 1)) / legends.Count;
                for (var i = 0; i < legends.Count; i++) OpponentCard.DrawLegend(g, legends[i], new RectangleF(r.X + i * (cw + gap), y, cw, 46f * s), false, s);
            }
            y += 46f * s;
        }
        y += MatchParts.Habits(g, single ? "Their habits" : null, p.TopHabits, habits, new RectangleF(r.X, y, r.Width, 0), s, draw);
        return y - r.Y;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _maxHideTimer.Stop();
        _maxHideTimer.Dispose();
        _leftWing.ForceClose();
        _rightWing.ForceClose();
    }

    delegate float WingLayout(Graphics g, RectangleF r, float s, int habits, bool draw);

    /// <summary>One wing. It is as tall as its content; when the margin is too low, the habits go first.</summary>
    sealed class Wing(string title, WingLayout layout, Func<Color> accent) : PassiveOverlayWindow(title)
    {
        const float PadX = 18f, PadTop = 16f, Footer = 36f;
        string _hotkey = "Alt+T";
        float _s = 1f;
        int _habits = 3;

        public void ShowIn(Rectangle max, Rectangle viewport, string hotkey)
        {
            _hotkey = hotkey;
            _s = OverlayTheme.GameScale(viewport, DpiAt(viewport));
            var g = OverlayTheme.MeasureGraphics;
            int h;
            _habits = 3;
            do h = (int)Math.Ceiling(layout(g, Content(max.Width), _s, _habits, false) + (PadTop + Footer) * _s);
            while (h > max.Height && --_habits >= 0);
            _habits = Math.Max(0, _habits);
            h = Math.Clamp(h, (int)(128 * _s), max.Height);
            Bounds = new Rectangle(max.Left, max.Top + Math.Max(0, (max.Height - h) / 3), max.Width, h);
            Invalidate();
            Fader.Show();
        }

        RectangleF Content(float w) => new(PadX * _s, PadTop * _s, w - PadX * 2 * _s, 0);

        protected override void Draw(Graphics g)
        {
            OverlayTheme.DrawGlassSurface(g, new RectangleF(0, 0, Width, Height), accent(), _s);
            layout(g, Content(Width), _s, _habits, true);
            OverlayTheme.DrawKeycapHint(g, _hotkey, "Full breakdown", PadX * _s, Height - 18f * _s, _s);
        }
    }
}

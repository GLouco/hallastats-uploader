using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;

namespace HallaStatsUploader.Scout;

/// <summary>
/// Manages two razor-sharp frosted-obsidian click-through post-match podium wings docked strictly in the empty
/// left (2%-25.6%) and right (74.4%-98%) margins of Brawlhalla's 16:9 victory podium screen.
///   - Left Wing (MATCH BREAKDOWN): Clipped 2px top result hairline + ambient glow, Grade emblem with radial glow,
///     real weapon PNG icon on Best Weapon, flat hairline-divided 2x3 bento KPI grid, compact habit rows, and keycap footer.
///   - Right Wing (OPPONENT RECAP / 2V2): Real Brawlhalla rank tier emblem ([Gold 4] Gold 4 · EU · Played Teros),
///     flat Elo/Peak/WR strip, Top Mains / 2v2 dual stack, and compact keycap footer.
/// 100% native GDI+ (0 WebView2).
/// </summary>
sealed class PodiumOverlayForm : IDisposable
{
    readonly PodiumWingWindow _leftWing;
    readonly PodiumWingWindow _rightWing;
    readonly System.Windows.Forms.Timer _maxHideTimer = new() { Interval = 90_000 };

    Rectangle _viewport;
    string? _headline;
    string _hudHotkey = "Alt+T";
    SessionResult? _session;
    RecapResult? _recap;
    List<ScoutPlayer> _opponents = new();
    bool _disposed;

    public bool IsVisible => !_disposed && (_leftWing.Visible || _rightWing.Visible);
    public Rectangle LeftWingScreenBounds => _leftWing.Bounds;
    public Rectangle RightWingScreenBounds => _rightWing.Bounds;
    public int RenderedOpponentCount => Math.Min(2, _opponents.Count);

    public PodiumOverlayForm()
    {
        _leftWing = new PodiumWingWindow("HallaStats Podium Breakdown", DrawLeftWing, MeasureLeftWing);
        _rightWing = new PodiumWingWindow("HallaStats Podium Opponent", DrawRightWing, MeasureRightWing);
        _maxHideTimer.Tick += (_, _) => Hide();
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

        _maxHideTimer.Stop();
        _maxHideTimer.Interval = 90_000;
        _maxHideTimer.Start();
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
        if (IsVisible)
        {
            PositionAndShowWings();
            _maxHideTimer.Stop();
            _maxHideTimer.Interval = 45_000;
            _maxHideTimer.Start();
        }
    }

    public void Hide()
    {
        _maxHideTimer.Stop();
        if (_disposed) return;
        if (_leftWing.Visible) _leftWing.Hide();
        if (_rightWing.Visible) _rightWing.Hide();
    }

    public (Bitmap? Left, Bitmap? Right) RenderWingsToBitmaps()
    {
        return (_leftWing.CaptureSelf(), _rightWing.CaptureSelf());
    }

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

        var leftH = Math.Clamp(_leftWing.MeasureDesiredHeight(leftMax.Width), 165, leftMax.Height);
        var leftY = leftMax.Top + Math.Max(0, (leftMax.Height - leftH) / 3);
        _leftWing.ShowNoActivateAt(new Rectangle(leftMax.Left, leftY, leftMax.Width, leftH));

        var hasRightData = _opponents.Count > 0 || !string.IsNullOrWhiteSpace(_recap?.OpponentName);
        if (hasRightData)
        {
            var rightH = Math.Clamp(_rightWing.MeasureDesiredHeight(rightMax.Width), 165, rightMax.Height);
            var rightY = rightMax.Top + Math.Max(0, (rightMax.Height - rightH) / 3);
            _rightWing.ShowNoActivateAt(new Rectangle(rightMax.Left, rightY, rightMax.Width, rightH));
        }
        else if (_rightWing.Visible)
        {
            _rightWing.Hide();
        }
    }

    // ---- TYPOGRAPHY ----
    static readonly Font FTitle = new("Segoe UI", 7.6f, FontStyle.Bold);
    static readonly Font FHead = new("Segoe UI", 11.8f, FontStyle.Bold);
    static readonly Font FHeadSm = new("Segoe UI", 10.2f, FontStyle.Bold);
    static readonly Font FGrade = new("Segoe UI", 18f, FontStyle.Bold);
    static readonly Font FNum = new("Cascadia Mono", 10.4f, FontStyle.Bold);
    static readonly Font FNumSm = new("Cascadia Mono", 9.2f, FontStyle.Bold);
    static readonly Font FStatLbl = new("Segoe UI", 6.7f, FontStyle.Bold);
    static readonly Font FPill = new("Segoe UI", 7.3f, FontStyle.Bold);
    static readonly Font FSub = new("Segoe UI", 8.0f, FontStyle.Regular);
    static readonly Font FHabit = new("Segoe UI", 7.9f, FontStyle.Bold);
    static readonly Font FAvatar = new("Segoe UI", 11f, FontStyle.Bold);
    static readonly Font FAvatarSm = new("Segoe UI", 9.2f, FontStyle.Bold);
    static readonly Font FKey = new("Segoe UI", 6.6f, FontStyle.Bold);

    static string? ResolveBestWeaponLabel(RecapResult r)
    {
        if (!string.IsNullOrWhiteSpace(r.BestWeapon)) return r.BestWeapon!.Trim();
        var top = r.WeaponBreakdown
            .OrderByDescending(w => w.IsBest ? 1 : 0)
            .ThenByDescending(w => w.EffectiveDamage)
            .FirstOrDefault();
        return top != null && !string.IsNullOrWhiteSpace(top.DisplayName) ? top.DisplayName : null;
    }

    // ---- LEFT WING: YOUR MATCH BREAKDOWN ----
    int MeasureLeftWing(int w, float s)
    {
        int Px(float v) => (int)Math.Ceiling(v * s);
        if (_recap is { Status: "done" } r)
        {
            int h = Px(12 + 20 + 52); // top pad + header + hero
            if (r.Badges.Count > 0) h += Px(24);
            if (!string.IsNullOrWhiteSpace(ResolveBestWeaponLabel(r))) h += Px(24);
            if (r.Stats != null) h += Px(122); // compact 2x3 hairline bento grid
            if (r.TopHabits.Count > 0) h += Px(17 + Math.Min(3, r.TopHabits.Count) * 23);
            if (_session != null) h += Px(22);
            return h + Px(26); // keycap footer
        }
        else
        {
            int h = Px(12 + 22 + 34);
            if (_session != null) h += Px(90);
            else h += Px(36);
            return h + Px(42);
        }
    }

    void DrawLeftWing(Graphics g, int w, int h, float s)
    {
        float pad = 13f * s;
        float right = w - pad;
        float innerW = right - pad;
        float y = 11f * s;

        var accent = _recap is { Status: "done" } rc
            ? (rc.Won switch { true => OverlayTheme.AccentGreen, false => OverlayTheme.AccentRed, null => OverlayTheme.AccentCyan })
            : OverlayTheme.AccentCyan;
        OverlayTheme.DrawObsidianCard(g, new RectangleF(0.5f, 0.5f, w - 1f, h - 1f), 10f * s, accent, glowAlpha: 28f);

        using (var tb = new SolidBrush(OverlayTheme.TextMuted))
            g.DrawString("MATCH BREAKDOWN", FTitle, tb, pad, y);

        if (_recap is { Status: "done" } recap)
        {
            DrawSmallPillRight(g, "ANALYSED", right, y - 1f * s, 17f * s, s, OverlayTheme.AccentGreen, Color.FromArgb(20, OverlayTheme.AccentGreen), Color.FromArgb(75, OverlayTheme.AccentGreen));
            y += 20f * s;

            var grade = string.IsNullOrWhiteSpace(recap.Grade) ? "—" : recap.Grade!;
            var gradeCol = string.IsNullOrWhiteSpace(recap.Grade) ? OverlayTheme.TextMuted : EsportsCardPanel.GradeColor(grade);

            var pfpSize = 44f * s;
            var pfpRect = new RectangleF(pad, y, pfpSize, pfpSize);
            OverlayTheme.DrawLegendAvatar(g, recap.LegendIconUrl, recap.Legend ?? "BH", pfpRect, 9f * s, gradeCol, accent, 1.8f * s, FAvatar);

            // Sharp esports Grade Emblem with subtle radial glow (NO boxy gold border rectangle)
            var gbW = 54f * s;
            var gbH = 44f * s;
            var gbRect = new RectangleF(right - gbW, y, gbW, gbH);
            DrawRadialGradeEmblem(g, grade, recap.Score, gradeCol, gbRect, s);

            var tx = pfpRect.Right + 9f * s;
            var tw = Math.Max(40f, gbRect.Left - tx - 6f * s);
            var outcomeTxt = recap.Won switch { true => "VICTORY", false => "DEFEAT", null => "MATCH DONE" };
            var outcomeCol = recap.Won switch { true => OverlayTheme.AccentGreen, false => OverlayTheme.AccentRed, null => OverlayTheme.TextPrimary };
            using (var ob = new SolidBrush(outcomeCol))
                g.DrawString(outcomeTxt, FHead, ob, new RectangleF(tx, y + 1f * s, tw, 22f * s), NoWrapEllipsis());

            var sub = string.Join(" · ", new[] { recap.Legend, recap.Map }.Where(x => !string.IsNullOrWhiteSpace(x)));
            using (var sb = new SolidBrush(OverlayTheme.TextMuted))
                g.DrawString(string.IsNullOrWhiteSpace(sub) ? (recap.Mode ?? "Brawlhalla") : sub, FSub, sb, new RectangleF(tx, y + 23f * s, tw, 17f * s), NoWrapEllipsis());

            y += 52f * s;

            // Single-line compact tag chips
            if (recap.Badges.Count > 0)
            {
                float bx = pad;
                float bh = 18f * s;
                foreach (var badge in recap.Badges.Take(3))
                {
                    var bw = g.MeasureString(badge, FPill).Width + 11f * s;
                    if (bx > pad && bx + bw > right) break;
                    var br = new RectangleF(bx, y, bw, bh);
                    OverlayTheme.FillRoundedSolid(g, br, 5f * s, Color.FromArgb(18, OverlayTheme.AccentCyan), Color.FromArgb(65, OverlayTheme.AccentCyan), 1f);
                    OverlayTheme.DrawCenteredText(g, badge, FPill, OverlayTheme.AccentCyan, br);
                    bx += bw + 5f * s;
                }
                y += 23f * s;
            }

            // Compact Best Weapon row with real weapon PNG icon
            var bestWep = ResolveBestWeaponLabel(recap);
            if (!string.IsNullOrWhiteSpace(bestWep))
            {
                var wepImg = AssetIcons.GetWeaponIcon(bestWep);
                float wx = pad;
                if (wepImg != null)
                {
                    OverlayTheme.DrawIconFit(g, wepImg, new RectangleF(wx, y + 1f * s, 16f * s, 16f * s));
                    wx += 20f * s;
                }
                using (var wb = new SolidBrush(OverlayTheme.AccentGreen))
                    g.DrawString($"Best Weapon · {bestWep}", FPill, wb, new RectangleF(wx, y + 2f * s, right - wx, 16f * s), NoWrapEllipsis());
                y += 22f * s;
            }

            // Flat hairline-divided 2x3 bento KPI grid (zero 6 nested boxes!)
            if (recap.Stats is { } st)
            {
                var tiles = new List<(string Lbl, string Val, Color Col)>();
                if (st.DamageDealt is int dd) tiles.Add(("DMG DEALT", $"{dd:N0}", OverlayTheme.TextPrimary));
                if (st.DamageTaken is int dt) tiles.Add(("DMG TAKEN", $"{dt:N0}", OverlayTheme.TextMuted));
                if (st.Accuracy is double acc) tiles.Add(("ACCURACY", $"{acc:0.0}%", acc >= 42 ? OverlayTheme.AccentGreen : OverlayTheme.AccentCyan));
                if (st.NeutralWinPct is double nw) tiles.Add(("NEUTRAL", $"{nw:0.0}%", nw >= 52 ? OverlayTheme.AccentGreen : nw >= 45 ? OverlayTheme.AccentCyan : OverlayTheme.AccentGold));
                if (st.DmgPerOpening is double dpo) tiles.Add(("DMG / OPEN", $"{dpo:0.0}", OverlayTheme.AccentPurple));
                if (st.Kos is int || st.Falls is int) tiles.Add(("KO · FALLS", $"{st.Kos ?? 0} · {st.Falls ?? 0}", OverlayTheme.TextPrimary));

                var rowsUsed = Math.Max(1, (tiles.Count + 1) / 2);
                var cellH = 38f * s;
                var gridR = new RectangleF(pad, y, innerW, rowsUsed * cellH);
                OverlayTheme.FillRoundedSolid(g, gridR, 8f * s, Color.FromArgb(10, 255, 255, 255), OverlayTheme.HairlineDivider, 1f);

                using var divPen = new Pen(OverlayTheme.HairlineDivider, 1f);
                var midX = gridR.X + gridR.Width / 2f;
                g.DrawLine(divPen, midX, gridR.Top + 4f * s, midX, gridR.Bottom - 4f * s);
                for (var r = 1; r < rowsUsed; r++)
                    g.DrawLine(divPen, gridR.Left + 6f * s, gridR.Top + r * cellH, gridR.Right - 6f * s, gridR.Top + r * cellH);

                var colW = gridR.Width / 2f;
                for (var i = 0; i < tiles.Count; i++)
                {
                    var cx = gridR.X + (i % 2) * colW + 9f * s;
                    var cy = gridR.Y + (i / 2) * cellH;
                    using (var lb = new SolidBrush(OverlayTheme.TextDim))
                        g.DrawString(tiles[i].Lbl, FStatLbl, lb, cx, cy + 5f * s);
                    using (var vb = new SolidBrush(tiles[i].Col))
                        g.DrawString(tiles[i].Val, FNum, vb, cx, cy + 16f * s);
                }
                y += gridR.Height + 8f * s;
            }

            // Compact scouting rows for Top Match Habits (no stretched gold-bordered pills)
            if (recap.TopHabits.Count > 0)
            {
                using (var lb = new SolidBrush(OverlayTheme.TextDim))
                    g.DrawString("MATCH HABITS", FStatLbl, lb, pad, y);
                y += 14f * s;
                foreach (var rawH in recap.TopHabits.Take(3))
                {
                    DrawCompactHabitRow(g, OverlayTheme.FriendlyHabit(rawH), pad, y, innerW, 20f * s, s, OverlayTheme.AccentGold);
                    y += 22.5f * s;
                }
            }

            if (_session != null)
            {
                y += 2f * s;
                var sTxt = $"Session {_session.SessionWins}W-{_session.SessionLosses}L" +
                           (!string.IsNullOrWhiteSpace(_session.AvgGrade) ? $" · Avg {_session.AvgGrade}" : "") +
                           (_session.Streak >= 2 ? $" · {_session.Streak}W Streak" : _session.Streak <= -2 ? $" · {Math.Abs(_session.Streak)}L" : "");
                using var sb = new SolidBrush(OverlayTheme.TextDim);
                g.DrawString(sTxt, FSub, sb, new RectangleF(pad, y, innerW, 16f * s), NoWrapEllipsis());
            }
        }
        else
        {
            DrawSmallPillRight(g, "LIVE", right, y - 1f * s, 17f * s, s, OverlayTheme.AccentGold, Color.FromArgb(24, OverlayTheme.AccentGold), Color.FromArgb(80, OverlayTheme.AccentGold));
            y += 22f * s;

            var statusR = new RectangleF(pad, y, innerW, 30f * s);
            OverlayTheme.FillRoundedSolid(g, statusR, 7f * s, Color.FromArgb(20, OverlayTheme.AccentCyan), Color.FromArgb(75, OverlayTheme.AccentCyan), 1f);
            OverlayTheme.DrawCenteredText(g, "● Analysing match…", FNumSm, OverlayTheme.AccentCyan, statusR);
            y += 38f * s;

            if (_session != null)
            {
                var streakTxt = _session.Streak >= 2 ? $"{_session.Streak}W Streak" : _session.Streak <= -2 ? $"{Math.Abs(_session.Streak)}L Slide" : _session.Streak == 1 ? "1W" : _session.Streak == -1 ? "1L" : "Fresh";
                var streakCol = _session.Streak >= 1 ? OverlayTheme.AccentGreen : _session.Streak <= -2 ? OverlayTheme.AccentRed : OverlayTheme.TextMuted;
                var gradeTxt = !string.IsNullOrWhiteSpace(_session.AvgGrade) ? (_session.AvgScore is int sc ? $"{_session.AvgGrade} ({sc})" : _session.AvgGrade!) : "—";
                var gradeCol = !string.IsNullOrWhiteSpace(_session.AvgGrade) ? EsportsCardPanel.GradeColor(_session.AvgGrade!) : OverlayTheme.TextMuted;

                var kpis = new (string Lbl, string Val, Color Col)[]
                {
                    ("SESSION W-L", $"{_session.SessionWins}W-{_session.SessionLosses}L", _session.SessionWins >= _session.SessionLosses ? OverlayTheme.AccentGreen : OverlayTheme.AccentRed),
                    ("STREAK", streakTxt, streakCol),
                    ("AVG GRADE", gradeTxt, gradeCol),
                    ("CURRENT ELO", _session.Elo is int elo ? $"{elo:N0}" : "—", OverlayTheme.AccentCyan),
                };

                var cellH = 40f * s;
                var gridR = new RectangleF(pad, y, innerW, 2 * cellH);
                OverlayTheme.FillRoundedSolid(g, gridR, 8f * s, Color.FromArgb(10, 255, 255, 255), OverlayTheme.HairlineDivider, 1f);
                using var divPen = new Pen(OverlayTheme.HairlineDivider, 1f);
                g.DrawLine(divPen, gridR.X + gridR.Width / 2f, gridR.Top + 4f * s, gridR.X + gridR.Width / 2f, gridR.Bottom - 4f * s);
                g.DrawLine(divPen, gridR.Left + 6f * s, gridR.Top + cellH, gridR.Right - 6f * s, gridR.Top + cellH);

                for (var i = 0; i < 4; i++)
                {
                    var cx = gridR.X + (i % 2) * (gridR.Width / 2f) + 9f * s;
                    var cy = gridR.Y + (i / 2) * cellH;
                    using (var lb = new SolidBrush(OverlayTheme.TextDim)) g.DrawString(kpis[i].Lbl, FStatLbl, lb, cx, cy + 5f * s);
                    using (var vb = new SolidBrush(kpis[i].Col)) g.DrawString(kpis[i].Val, FNumSm, vb, cx, cy + 18f * s);
                }
                y += gridR.Height + 6f * s;
            }
            else if (!string.IsNullOrWhiteSpace(_headline))
            {
                using var hb = new SolidBrush(OverlayTheme.TextPrimary);
                g.DrawString(_headline, FNumSm, hb, new RectangleF(pad, y, innerW, 22f * s), NoWrapEllipsis());
                y += 26f * s;
            }

            using var fb = new SolidBrush(OverlayTheme.TextDim);
            g.DrawString("Grade, stats & habits load automatically.", FSub, fb, new RectangleF(pad, y, innerW, 16f * s), NoWrapEllipsis());
        }

        // Crisp keycap footer chip
        DrawWingKeycapFooter(g, pad, h, s, "Full Breakdown");
    }

    // ---- RIGHT WING: OPPONENT & MATCHUP RECAP (1V1 RICH OR 2V2 STACKED) ----
    int MeasureRightWing(int w, float s)
    {
        int Px(float v) => (int)Math.Ceiling(v * s);
        if (_opponents.Count >= 2)
        {
            int h = Px(12 + 20);
            for (var i = 0; i < 2; i++)
            {
                h += MeasureCompactOpponentCard(_opponents[i], s);
                if (i == 0) h += Px(7);
            }
            return h + Px(26);
        }

        var opp = _opponents.FirstOrDefault();
        int h1 = Px(12 + 20 + 54);
        if (opp is { Found: true })
        {
            h1 += Px(44);
            if (opp.TopLegends.Count > 0) h1 += Px(48);
            if (!string.IsNullOrWhiteSpace(opp.AvgGrade) || opp.H2H != null) h1 += Px(26);
            if (opp.TopHabits.Count > 0) h1 += Px(17 + Math.Min(3, opp.TopHabits.Count) * 23);
        }
        else
        {
            h1 += Px(32);
        }
        return h1 + Px(26);
    }

    static int MeasureCompactOpponentCard(ScoutPlayer opp, float s)
    {
        int Px(float v) => (int)Math.Ceiling(v * s);
        if (!opp.Found) return Px(60);
        int h = Px(8 + 38 + 34);
        if (opp.H2H != null || !string.IsNullOrWhiteSpace(opp.AvgGrade)) h += Px(24);
        var habitCount = Math.Min(2, opp.TopHabits.Count);
        if (habitCount > 0) h += Px(habitCount * 22 + 3);
        return h + Px(8);
    }

    void DrawRightWing(Graphics g, int w, int h, float s)
    {
        float pad = 13f * s;
        float right = w - pad;
        float innerW = right - pad;
        float y = 11f * s;

        var primaryOpp = _opponents.FirstOrDefault();
        var (tierTop, tierBot) = EsportsCardPanel.TierAccentColors(primaryOpp?.Tier);
        OverlayTheme.DrawObsidianCard(g, new RectangleF(0.5f, 0.5f, w - 1f, h - 1f), 10f * s, tierTop, glowAlpha: 26f);

        if (_opponents.Count >= 2)
        {
            using (var tb = new SolidBrush(OverlayTheme.TextMuted))
                g.DrawString("OPPONENTS · 2V2", FTitle, tb, pad, y);
            DrawSmallPillRight(g, "2V2", right, y - 1f * s, 17f * s, s, OverlayTheme.AccentPurple, Color.FromArgb(24, OverlayTheme.AccentPurple), Color.FromArgb(80, OverlayTheme.AccentPurple));
            y += 21f * s;

            var maxAvail = (h - y - 24f * s);
            var h0 = (float)MeasureCompactOpponentCard(_opponents[0], s);
            var h1 = (float)MeasureCompactOpponentCard(_opponents[1], s);
            var gap = 7f * s;
            if (h0 + h1 + gap > maxAvail && maxAvail > 120f * s)
            {
                var scale = (maxAvail - gap) / (h0 + h1);
                h0 *= scale;
                h1 *= scale;
            }

            DrawCompactOpponentCard(g, _opponents[0], new RectangleF(pad, y, innerW, h0), s);
            y += h0 + gap;
            DrawCompactOpponentCard(g, _opponents[1], new RectangleF(pad, y, innerW, h1), s);

            DrawWingKeycapFooter(g, pad, h, s, "Full Breakdown");
            return;
        }

        // ---- 1V1 MODE: RICH SINGLE-OPPONENT RECAP WITH RANK TIER ICON ----
        using (var tb = new SolidBrush(OverlayTheme.TextMuted))
            g.DrawString("OPPONENT RECAP", FTitle, tb, pad, y);
        if (primaryOpp?.Tags.FirstOrDefault() is string rawFirstTag)
        {
            var firstTag = EsportsCardPanel.FormatTagLabel(rawFirstTag, primaryOpp.PredictedElo);
            var tagCol = firstTag.Contains("OFF-MAIN", StringComparison.OrdinalIgnoreCase) ? OverlayTheme.AccentGreen
                : firstTag.Contains("RISK", StringComparison.OrdinalIgnoreCase) ? OverlayTheme.AccentRed
                : OverlayTheme.AccentGold;
            DrawSmallPillRight(g, firstTag, right, y - 1f * s, 17f * s, s, tagCol, Color.FromArgb(22, tagCol), Color.FromArgb(80, tagCol));
        }
        y += 20f * s;

        var oppName = primaryOpp?.Name ?? primaryOpp?.QueryName ?? _recap?.OpponentName ?? "Opponent";
        var oppIcon = _recap?.OpponentLegendIconUrl
            ?? primaryOpp?.CurrentLegendIconUrl
            ?? primaryOpp?.TopLegends.FirstOrDefault()?.IconUrl;
        var playedLegend = !string.IsNullOrWhiteSpace(_recap?.OpponentLegend) ? _recap!.OpponentLegend
            : !string.IsNullOrWhiteSpace(primaryOpp?.CurrentLegend) ? primaryOpp!.CurrentLegend
            : null;
        var oppLegendLabel = playedLegend ?? primaryOpp?.TopLegends.FirstOrDefault()?.Name;

        var pfpSize = 46f * s;
        var pfpRect = new RectangleF(pad, y, pfpSize, pfpSize);
        OverlayTheme.DrawLegendAvatar(g, oppIcon, oppLegendLabel ?? oppName, pfpRect, 9f * s, tierTop, tierBot, 1.8f * s, FAvatar);

        var tx = pfpRect.Right + 9f * s;
        var tw = Math.Max(40f, right - tx);
        using (var nb = new SolidBrush(OverlayTheme.TextPrimary))
            g.DrawString(oppName, FHead, nb, new RectangleF(tx, y, tw, 22f * s), NoWrapEllipsis());

        // Rank Tier Emblem inline beside "Gold 4 · EU · Teros"
        float mx = tx;
        float my = y + 23f * s;
        if (!string.IsNullOrWhiteSpace(primaryOpp?.Tier))
        {
            var tierImg = AssetIcons.GetTierIcon(primaryOpp!.Tier);
            if (tierImg != null)
            {
                OverlayTheme.DrawIconFit(g, tierImg, new RectangleF(mx, my - 1f * s, 16f * s, 17f * s));
                mx += 18f * s;
            }
        }
        var metaParts = new List<string>();
        if (!string.IsNullOrWhiteSpace(primaryOpp?.Tier)) metaParts.Add(primaryOpp!.Tier!);
        if (!string.IsNullOrWhiteSpace(primaryOpp?.Region)) metaParts.Add(primaryOpp!.Region!);
        if (!string.IsNullOrWhiteSpace(oppLegendLabel)) metaParts.Add(oppLegendLabel!);
        using (var mb = new SolidBrush(tierTop))
            g.DrawString(string.Join(" · ", metaParts), FSub, mb, new RectangleF(mx, my, Math.Max(20f, right - mx), 17f * s), NoWrapEllipsis());

        y += 54f * s;

        if (primaryOpp is { Found: true } opp)
        {
            // Flat hairline-divided Elo / Peak / Winrate strip
            using (var rule = new Pen(OverlayTheme.HairlineDivider, 1f))
                g.DrawLine(rule, pad, y, right, y);

            float sx = pad;
            using (var lb = new SolidBrush(OverlayTheme.TextDim)) g.DrawString("ELO", FStatLbl, lb, sx, y + 6f * s);
            var eloStr = opp.Elo is int e ? $"{e:N0}" : "Unranked";
            using (var vb = new SolidBrush(OverlayTheme.TextPrimary)) g.DrawString(eloStr, FNum, vb, sx, y + 18f * s);
            sx += g.MeasureString(eloStr, FNum).Width + 12f * s;

            if (opp.PeakElo is int pk && pk > 0)
            {
                using (var dp = new Pen(OverlayTheme.HairlineDivider, 1f)) g.DrawLine(dp, sx - 6f * s, y + 7f * s, sx - 6f * s, y + 36f * s);
                using (var lb = new SolidBrush(OverlayTheme.TextDim)) g.DrawString("PEAK", FStatLbl, lb, sx, y + 6f * s);
                var pkStr = $"{pk:N0}";
                using (var vb = new SolidBrush(OverlayTheme.AccentPurple)) g.DrawString(pkStr, FNum, vb, sx, y + 18f * s);
                sx += g.MeasureString(pkStr, FNum).Width + 12f * s;
            }

            if (opp.Winrate is double wr)
            {
                using (var dp = new Pen(OverlayTheme.HairlineDivider, 1f)) g.DrawLine(dp, sx - 6f * s, y + 7f * s, sx - 6f * s, y + 36f * s);
                var wrCol = wr >= 58 ? OverlayTheme.AccentGreen : wr >= 48 ? OverlayTheme.AccentCyan : OverlayTheme.AccentRed;
                var wrLbl = opp.Wins is int wi && opp.Losses is int lo ? $"WR ({wi}-{lo})" : "WINRATE";
                using (var lb = new SolidBrush(OverlayTheme.TextDim)) g.DrawString(wrLbl, FStatLbl, lb, sx, y + 6f * s);
                using (var vb = new SolidBrush(wrCol)) g.DrawString($"{wr:0.0}%", FNum, vb, sx, y + 18f * s);
            }
            y += 44f * s;

            if (opp.TopLegends.Count > 0)
            {
                var legs = opp.TopLegends.Take(3).ToList();
                var gap = 5f * s;
                var chipW = (innerW - gap * (legs.Count - 1)) / legs.Count;
                var chipH = 40f * s;
                for (var i = 0; i < legs.Count; i++)
                {
                    var leg = legs[i];
                    var cr = new RectangleF(pad + i * (chipW + gap), y, chipW, chipH);
                    OverlayTheme.FillRoundedSolid(g, cr, 7f * s, Color.FromArgb(10, 255, 255, 255), OverlayTheme.HairlineDivider, 1f);
                    var pr = new RectangleF(cr.X + 5f * s, cr.Y + (chipH - 24f * s) / 2f, 24f * s, 24f * s);
                    OverlayTheme.DrawLegendAvatar(g, leg.IconUrl, leg.Name, pr, 6f * s, Color.FromArgb(65, 255, 255, 255), Color.FromArgb(25, 255, 255, 255), 1f, FPill);
                    var lx = pr.Right + 5f * s;
                    var lw = Math.Max(16f, cr.Right - lx - 4f * s);
                    using (var nb = new SolidBrush(OverlayTheme.TextPrimary))
                        g.DrawString(leg.Name, FPill, nb, new RectangleF(lx, cr.Y + 6f * s, lw, 14f * s), NoWrapEllipsis());
                    var subTxt = leg.Level is int lv and > 0 ? $"Lv {lv}" : leg.Winrate is double lwr ? $"{lwr:0}%" : "";
                    if (!string.IsNullOrEmpty(subTxt))
                        using (var sb = new SolidBrush(OverlayTheme.TextMuted))
                            g.DrawString(subTxt, FStatLbl, sb, new RectangleF(lx, cr.Y + 21f * s, lw, 13f * s), NoWrapEllipsis());
                }
                y += 48f * s;
            }

            if (opp.H2H != null || !string.IsNullOrWhiteSpace(opp.AvgGrade))
            {
                float px = pad;
                float ph = 19f * s;
                if (opp.H2H != null)
                {
                    var wins = opp.H2H.Wins + (_recap?.Won == true ? 1 : 0);
                    var losses = opp.H2H.Losses + (_recap?.Won == false ? 1 : 0);
                    var hCol = wins >= losses ? OverlayTheme.AccentGreen : OverlayTheme.AccentRed;
                    var hTxt = $"H2H {wins}W-{losses}L";
                    var hw = g.MeasureString(hTxt, FPill).Width + 12f * s;
                    var hr = new RectangleF(px, y, hw, ph);
                    OverlayTheme.FillRoundedSolid(g, hr, 5.5f * s, Color.FromArgb(22, hCol), Color.FromArgb(80, hCol), 1f);
                    OverlayTheme.DrawCenteredText(g, hTxt, FPill, hCol, hr);
                    px += hw + 6f * s;
                }
                if (!string.IsNullOrWhiteSpace(opp.AvgGrade))
                {
                    var gCol = EsportsCardPanel.GradeColor(opp.AvgGrade!);
                    var gTxt = opp.AvgScore is int sc ? $"AVG {opp.AvgGrade} ({sc})" : $"AVG {opp.AvgGrade}";
                    var gw = g.MeasureString(gTxt, FPill).Width + 12f * s;
                    if (px + gw <= right)
                    {
                        var gr = new RectangleF(px, y, gw, ph);
                        OverlayTheme.FillRoundedSolid(g, gr, 5.5f * s, Color.FromArgb(24, gCol), Color.FromArgb(85, gCol), 1f);
                        OverlayTheme.DrawCenteredText(g, gTxt, FPill, gCol, gr);
                    }
                }
                y += 26f * s;
            }

            if (opp.TopHabits.Count > 0)
            {
                using (var lb = new SolidBrush(OverlayTheme.TextDim))
                    g.DrawString("PUBLIC HABITS", FStatLbl, lb, pad, y);
                y += 14f * s;
                foreach (var rawH in opp.TopHabits.Take(3))
                {
                    DrawCompactHabitRow(g, OverlayTheme.FriendlyHabit(rawH), pad, y, innerW, 20f * s, s, OverlayTheme.AccentGold);
                    y += 22.5f * s;
                }
            }
        }
        else
        {
            using var mb = new SolidBrush(OverlayTheme.TextMuted);
            g.DrawString("Auto-uploading replay to index this matchup.", FSub, mb, new RectangleF(pad, y, innerW, 24f * s), NoWrapEllipsis());
        }

        DrawWingKeycapFooter(g, pad, h, s, "Full Breakdown");
    }

    void DrawCompactOpponentCard(Graphics g, ScoutPlayer opp, RectangleF cardR, float s)
    {
        var (tierTop, tierBot) = EsportsCardPanel.TierAccentColors(opp.Tier);
        OverlayTheme.DrawObsidianCard(g, cardR, 9f * s, tierTop, glowAlpha: 18f);

        var x0 = cardR.X + 9f * s;
        var xr = cardR.Right - 9f * s;
        var innerW = xr - x0;
        var y = cardR.Y + 8f * s;

        var (iconUrl, legName, _) = EsportsCardPanel.ResolvePrimaryLegend(opp);
        var oppName = string.IsNullOrWhiteSpace(opp.Name) ? opp.QueryName : opp.Name!;
        var pfpSize = 34f * s;
        var pfpRect = new RectangleF(x0, y, pfpSize, pfpSize);
        OverlayTheme.DrawLegendAvatar(g, iconUrl, legName ?? oppName, pfpRect, 7.5f * s, tierTop, tierBot, 1.5f * s, FAvatarSm);

        var tx = pfpRect.Right + 8f * s;
        var tw = Math.Max(40f, xr - tx);

        if (opp.Tags.FirstOrDefault() is string rawFirstTag)
        {
            var firstTag = EsportsCardPanel.FormatTagLabel(rawFirstTag, opp.PredictedElo);
            var tagCol = firstTag.Contains("OFF-MAIN", StringComparison.OrdinalIgnoreCase) ? OverlayTheme.AccentGreen
                : firstTag.Contains("RISK", StringComparison.OrdinalIgnoreCase) ? OverlayTheme.AccentRed
                : OverlayTheme.AccentGold;
            var tagW = g.MeasureString(firstTag, FPill).Width + 10f * s;
            if (tw - tagW > 60f * s)
            {
                DrawSmallPillRight(g, firstTag, xr, y, 16f * s, s, tagCol, Color.FromArgb(22, tagCol), Color.FromArgb(75, tagCol));
                tw -= tagW + 4f * s;
            }
        }

        using (var nb = new SolidBrush(OverlayTheme.TextPrimary))
            g.DrawString(oppName, FHeadSm, nb, new RectangleF(tx, y - 1f * s, tw, 18f * s), NoWrapEllipsis());

        float mx = tx;
        float my = y + 18f * s;
        if (!string.IsNullOrWhiteSpace(opp.Tier))
        {
            var tImg = AssetIcons.GetTierIcon(opp.Tier);
            if (tImg != null)
            {
                OverlayTheme.DrawIconFit(g, tImg, new RectangleF(mx, my - 1f * s, 13f * s, 14f * s));
                mx += 15f * s;
            }
        }
        var meta = string.Join(" · ", new[] { opp.Tier, opp.Region, legName }.Where(v => !string.IsNullOrWhiteSpace(v)));
        using (var mb = new SolidBrush(opp.Found ? tierTop : OverlayTheme.TextMuted))
            g.DrawString(string.IsNullOrEmpty(meta) ? (opp.Found ? "Indexed" : "Unindexed") : meta, FStatLbl, mb, new RectangleF(mx, my, Math.Max(20f, xr - mx), 14f * s), NoWrapEllipsis());

        if (!opp.Found) return;

        y += 38f * s;

        using (var rule = new Pen(OverlayTheme.HairlineDivider, 1f))
            g.DrawLine(rule, x0, y, xr, y);

        float sx = x0;
        using (var lb = new SolidBrush(OverlayTheme.TextDim)) g.DrawString("ELO", FStatLbl, lb, sx, y + 4f * s);
        var eloStr = opp.Elo is int e ? $"{e:N0}" : "—";
        using (var vb = new SolidBrush(OverlayTheme.TextPrimary)) g.DrawString(eloStr, FNumSm, vb, sx, y + 14f * s);
        sx += g.MeasureString(eloStr, FNumSm).Width + 10f * s;

        if (opp.PeakElo is int pk && pk > 0)
        {
            using (var lb = new SolidBrush(OverlayTheme.TextDim)) g.DrawString("PEAK", FStatLbl, lb, sx, y + 4f * s);
            var pkStr = $"{pk:N0}";
            using (var vb = new SolidBrush(OverlayTheme.AccentPurple)) g.DrawString(pkStr, FNumSm, vb, sx, y + 14f * s);
            sx += g.MeasureString(pkStr, FNumSm).Width + 10f * s;
        }

        if (opp.Winrate is double wr && sx < xr - 40f * s)
        {
            var wrCol = wr >= 58 ? OverlayTheme.AccentGreen : wr >= 48 ? OverlayTheme.AccentCyan : OverlayTheme.AccentRed;
            using (var lb = new SolidBrush(OverlayTheme.TextDim)) g.DrawString("WR", FStatLbl, lb, sx, y + 4f * s);
            using (var vb = new SolidBrush(wrCol)) g.DrawString($"{wr:0.0}%", FNumSm, vb, sx, y + 14f * s);
        }

        y += 34f * s;

        if ((opp.H2H != null || !string.IsNullOrWhiteSpace(opp.AvgGrade)) && y + 18f * s <= cardR.Bottom - 5f * s)
        {
            float px = x0;
            float ph = 18f * s;
            if (opp.H2H != null)
            {
                var wins = opp.H2H.Wins + (_recap?.Won == true ? 1 : 0);
                var losses = opp.H2H.Losses + (_recap?.Won == false ? 1 : 0);
                var hCol = wins >= losses ? OverlayTheme.AccentGreen : OverlayTheme.AccentRed;
                var hTxt = $"H2H {wins}W-{losses}L";
                var hw = g.MeasureString(hTxt, FPill).Width + 10f * s;
                var hr = new RectangleF(px, y, hw, ph);
                OverlayTheme.FillRoundedSolid(g, hr, 5f * s, Color.FromArgb(22, hCol), Color.FromArgb(80, hCol), 1f);
                OverlayTheme.DrawCenteredText(g, hTxt, FPill, hCol, hr);
                px += hw + 5f * s;
            }
            if (!string.IsNullOrWhiteSpace(opp.AvgGrade))
            {
                var gCol = EsportsCardPanel.GradeColor(opp.AvgGrade!);
                var gTxt = opp.AvgScore is int sc ? $"AVG {opp.AvgGrade} ({sc})" : $"AVG {opp.AvgGrade}";
                var gw = g.MeasureString(gTxt, FPill).Width + 10f * s;
                if (px + gw <= xr)
                {
                    var gr = new RectangleF(px, y, gw, ph);
                    OverlayTheme.FillRoundedSolid(g, gr, 5f * s, Color.FromArgb(22, gCol), Color.FromArgb(80, gCol), 1f);
                    OverlayTheme.DrawCenteredText(g, gTxt, FPill, gCol, gr);
                }
            }
            y += 22f * s;
        }

        foreach (var rawH in opp.TopHabits.Take(2))
        {
            if (y + 18f * s > cardR.Bottom - 4f * s) break;
            DrawCompactHabitRow(g, OverlayTheme.FriendlyHabit(rawH), x0, y, innerW, 18.5f * s, s, OverlayTheme.AccentGold);
            y += 21f * s;
        }
    }

    static void DrawRadialGradeEmblem(Graphics g, string grade, int? score, Color col, RectangleF r, float s)
    {
        // Subtle radial glow behind grade letter (no boxy rectangle)
        using (var gp = new GraphicsPath())
        {
            gp.AddEllipse(r);
            using var pgb = new PathGradientBrush(gp)
            {
                CenterColor = Color.FromArgb(52, col),
                SurroundColors = [Color.FromArgb(0, col)],
            };
            g.FillPath(pgb, gp);
        }
        OverlayTheme.DrawCenteredText(g, grade, FGrade, col, new RectangleF(r.X, r.Y - 2f * s, r.Width, r.Height * 0.68f));
        if (score is int sc)
            OverlayTheme.DrawCenteredText(g, $"{sc}", FStatLbl, OverlayTheme.TextMuted, new RectangleF(r.X, r.Y + r.Height * 0.60f, r.Width, r.Height * 0.36f));
    }

    static void DrawCompactHabitRow(Graphics g, string text, float x, float y, float w, float h, float s, Color dotCol)
    {
        var r = new RectangleF(x, y, w, h);
        OverlayTheme.FillRoundedSolid(g, r, 5f * s, Color.FromArgb(12, dotCol), Color.Transparent, 0f);
        // Subtle 2px left tint bar
        using (var lb = new SolidBrush(Color.FromArgb(165, dotCol)))
            g.FillRectangle(lb, x, y + 3f * s, 2.2f * s, h - 6f * s);
        // Tiny crisp dot
        var dot = 4.5f * s;
        using (var db = new SolidBrush(dotCol))
            g.FillEllipse(db, x + 8f * s, y + (h - dot) / 2f, dot, dot);
        using var tb = new SolidBrush(OverlayTheme.TextPrimary);
        using var sf = new StringFormat { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
        g.DrawString(text, FHabit, tb, new RectangleF(x + 17f * s, y, w - 21f * s, h), sf);
    }

    void DrawWingKeycapFooter(Graphics g, float pad, int h, float s, string label)
    {
        var cy = h - 13f * s;
        OverlayTheme.DrawKeycapHint(g, _hudHotkey.ToUpperInvariant(), label, pad, cy, s, FKey, FStatLbl);
    }

    static void DrawSmallPillRight(Graphics g, string text, float right, float y, float h, float s, Color fg, Color bg, Color border)
    {
        var w = g.MeasureString(text, FPill).Width + 11f * s;
        var r = new RectangleF(right - w, y, w, h);
        OverlayTheme.FillRoundedSolid(g, r, 5f * s, bg, border, 1f);
        OverlayTheme.DrawCenteredText(g, text, FPill, fg, r);
    }

    static StringFormat NoWrapEllipsis() => new() { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _maxHideTimer.Stop();
        _maxHideTimer.Dispose();
        _leftWing.ForceClose();
        _rightWing.ForceClose();
    }

    /// <summary>Single click-through, non-activating, Windows 11 rounded glass wing window.</summary>
    sealed class PodiumWingWindow : Form
    {
        const int WS_EX_TOOLWINDOW = 0x00000080;
        const int WS_EX_NOACTIVATE = 0x08000000;
        const int WS_EX_TRANSPARENT = 0x00000020;
        const int SW_SHOWNOACTIVATE = 4;

        readonly Action<Graphics, int, int, float> _paint;
        readonly Func<int, float, int> _measure;
        bool _allowClose;

        public PodiumWingWindow(string title, Action<Graphics, int, int, float> paint, Func<int, float, int> measure)
        {
            _paint = paint;
            _measure = measure;

            Text = title;
            FormBorderStyle = FormBorderStyle.None;
            TopMost = true;
            ShowInTaskbar = false;
            DoubleBuffered = true;
            BackColor = OverlayTheme.BgWindow;
            Opacity = 0.93;

            FormClosing += (_, e) =>
            {
                if (_allowClose || e.CloseReason != CloseReason.UserClosing) return;
                e.Cancel = true;
                Hide();
            };
        }

        float DpiScale => DeviceDpi > 0 ? DeviceDpi / 96f : 1f;

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            OverlayTheme.ApplyRoundedWindow(Handle, OverlayTheme.BorderSubtle);
        }

        protected override bool ShowWithoutActivation => true;

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TRANSPARENT;
                return cp;
            }
        }

        public int MeasureDesiredHeight(int width) => _measure(width, DpiScale);

        public void ShowNoActivateAt(Rectangle bounds)
        {
            Bounds = bounds;
            if (!Visible) ShowWindow(Handle, SW_SHOWNOACTIVATE);
            TopMost = true;
            Invalidate();
        }

        public Bitmap? CaptureSelf()
        {
            if (!Visible || Width <= 0 || Height <= 0) return null;
            var bmp = new Bitmap(Width, Height);
            using var g = Graphics.FromImage(bmp);
            g.Clear(OverlayTheme.BgWindow);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            _paint(g, Width, Height, DpiScale);
            return bmp;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            _paint(g, Width, Height, DpiScale);
        }

        public void ForceClose()
        {
            _allowClose = true;
            if (!IsDisposed) Close();
        }

        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
    }
}

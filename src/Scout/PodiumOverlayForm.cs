using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;

namespace HallaStatsUploader.Scout;

/// <summary>
/// Manages two sleek, rounded, 100% click-through dark-glass side panels docked strictly in the empty
/// left (2%-25.6%) and right (74.4%-98%) margins of Brawlhalla's 16:9 post-match victory podium screen.
///   - Left Wing: Live "Analysing match…" + Session W-L/Streak/Avg Grade -> upgrades smoothly to full Grade,
///     Score, Badges, Match Stats (Dmg, Accuracy, Neutral %, Dmg/Opening, KOs/Falls), Top Match Habits,
///     and a subtle "Alt+T → Last Match to view anytime" footer hint.
///   - Right Wing: Full rich single-opponent recap in 1v1, OR stacked compact 2-opponent layout in 2v2
///     (both opponents cleanly visible with Legend PFPs, Elo/Peak/WR, H2H, Avg Grade, and top 1-2 habits).
/// Auto-hides immediately on new LOADING screen, after 4 consecutive non-podium polls post-grace, or after 90s max.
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
            // Grant ample safety window after recap completes (ScoutController also enforces 25s readable grace)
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

    /// <summary>Captures current wing bitmaps for offline visual verification (returns null if wing hidden).</summary>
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

        var leftH = Math.Clamp(_leftWing.MeasureDesiredHeight(leftMax.Width), 180, leftMax.Height);
        var leftY = leftMax.Top + Math.Max(0, (leftMax.Height - leftH) / 3);
        _leftWing.ShowNoActivateAt(new Rectangle(leftMax.Left, leftY, leftMax.Width, leftH));

        var hasRightData = _opponents.Count > 0 || !string.IsNullOrWhiteSpace(_recap?.OpponentName);
        if (hasRightData)
        {
            var rightH = Math.Clamp(_rightWing.MeasureDesiredHeight(rightMax.Width), 180, rightMax.Height);
            var rightY = rightMax.Top + Math.Max(0, (rightMax.Height - rightH) / 3);
            _rightWing.ShowNoActivateAt(new Rectangle(rightMax.Left, rightY, rightMax.Width, rightH));
        }
        else if (_rightWing.Visible)
        {
            _rightWing.Hide();
        }
    }

    // ---- TYPOGRAPHY ----
    static readonly Font FTitle = new("Segoe UI", 8.2f, FontStyle.Bold);
    static readonly Font FHead = new("Segoe UI", 12.2f, FontStyle.Bold);
    static readonly Font FHeadSm = new("Segoe UI", 10.6f, FontStyle.Bold);
    static readonly Font FGrade = new("Segoe UI", 17f, FontStyle.Bold);
    static readonly Font FStatVal = new("Segoe UI", 10.6f, FontStyle.Bold);
    static readonly Font FStatValSm = new("Segoe UI", 9.6f, FontStyle.Bold);
    static readonly Font FStatLbl = new("Segoe UI", 7.0f, FontStyle.Bold);
    static readonly Font FPill = new("Segoe UI", 7.6f, FontStyle.Bold);
    static readonly Font FSub = new("Segoe UI", 8.2f, FontStyle.Regular);
    static readonly Font FHabit = new("Segoe UI", 8.0f, FontStyle.Bold);
    static readonly Font FAvatar = new("Segoe UI", 11.5f, FontStyle.Bold);
    static readonly Font FAvatarSm = new("Segoe UI", 9.5f, FontStyle.Bold);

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
            int h = Px(14 + 22 + 60); // top pad + header + hero (PFP + result + grade)
            if (r.Badges.Count > 0) h += Px(54);
            if (!string.IsNullOrWhiteSpace(ResolveBestWeaponLabel(r))) h += Px(26);
            if (r.Stats != null) h += Px(152);
            if (r.TopHabits.Count > 0) h += Px(20 + Math.Min(3, r.TopHabits.Count) * 28);
            if (_session != null) h += Px(26);
            return h + Px(28); // subtle "Alt+T → Last Match" footer hint
        }
        else
        {
            int h = Px(14 + 26 + 38); // header + analysing banner
            if (_session != null) h += Px(116);
            else h += Px(44);
            return h + Px(48); // description + footer hint
        }
    }

    void DrawLeftWing(Graphics g, int w, int h, float s)
    {
        float pad = 14f * s;
        float right = w - pad;
        float innerW = right - pad;
        float y = 13f * s;

        DrawWingBackground(g, w, h, s, OverlayTheme.AccentCyan, Color.FromArgb(56, 189, 248));

        using (var tb = new SolidBrush(OverlayTheme.AccentCyan))
            g.DrawString("MATCH BREAKDOWN", FTitle, tb, pad, y);

        if (_recap is { Status: "done" } recap)
        {
            DrawSmallPillRight(g, "ANALYSED", right, y - 2f * s, 19f * s, s, OverlayTheme.AccentGreen, Color.FromArgb(30, OverlayTheme.AccentGreen), Color.FromArgb(120, OverlayTheme.AccentGreen));
            y += 22f * s;

            var grade = string.IsNullOrWhiteSpace(recap.Grade) ? "—" : recap.Grade!;
            var gradeCol = string.IsNullOrWhiteSpace(recap.Grade) ? OverlayTheme.TextMuted : EsportsCardPanel.GradeColor(grade);

            var pfpSize = 46f * s;
            var pfpRect = new RectangleF(pad, y, pfpSize, pfpSize);
            OverlayTheme.DrawLegendAvatar(g, recap.LegendIconUrl, recap.Legend ?? "BH", pfpRect, 12f * s, gradeCol, OverlayTheme.AccentCyan, 2.2f * s, FAvatar);

            var gbW = 54f * s;
            var gbH = 46f * s;
            var gbRect = new RectangleF(right - gbW, y, gbW, gbH);
            OverlayTheme.FillRoundedSolid(g, gbRect, 11f * s, Color.FromArgb(34, gradeCol), Color.FromArgb(170, gradeCol), 1.4f);
            OverlayTheme.DrawCenteredText(g, grade, FGrade, gradeCol, new RectangleF(gbRect.X, gbRect.Y - 3f * s, gbRect.Width, gbRect.Height * 0.68f));
            if (recap.Score is int sc)
                OverlayTheme.DrawCenteredText(g, $"{sc}", FStatLbl, OverlayTheme.TextPrimary, new RectangleF(gbRect.X, gbRect.Y + gbRect.Height * 0.58f, gbRect.Width, gbRect.Height * 0.36f));

            var tx = pfpRect.Right + 10f * s;
            var tw = Math.Max(40f, gbRect.Left - tx - 8f * s);
            var outcomeTxt = recap.Won switch { true => "VICTORY", false => "DEFEAT", null => "MATCH DONE" };
            var outcomeCol = recap.Won switch { true => OverlayTheme.AccentGreen, false => OverlayTheme.AccentRed, null => OverlayTheme.TextPrimary };
            using (var ob = new SolidBrush(outcomeCol))
                g.DrawString(outcomeTxt, FHead, ob, new RectangleF(tx, y + 1f * s, tw, 23f * s), NoWrapEllipsis());

            var sub = string.Join(" · ", new[] { recap.Legend, recap.Map }.Where(x => !string.IsNullOrWhiteSpace(x)));
            using (var sb = new SolidBrush(OverlayTheme.TextMuted))
                g.DrawString(string.IsNullOrWhiteSpace(sub) ? (recap.Mode ?? "Brawlhalla") : sub, FSub, sb, new RectangleF(tx, y + 25f * s, tw, 18f * s), NoWrapEllipsis());

            y += 58f * s;

            if (recap.Badges.Count > 0)
            {
                float bx = pad;
                float by = y;
                float bh = 21f * s;
                int rows = 1;
                foreach (var badge in recap.Badges.Take(4))
                {
                    var bw = g.MeasureString(badge, FPill).Width + 14f * s;
                    if (bx > pad && bx + bw > right)
                    {
                        rows++;
                        if (rows > 2) break;
                        bx = pad;
                        by += 25f * s;
                    }
                    var br = new RectangleF(bx, by, Math.Min(bw, innerW), bh);
                    OverlayTheme.FillRoundedSolid(g, br, bh / 2.2f, Color.FromArgb(32, OverlayTheme.AccentCyan), Color.FromArgb(120, OverlayTheme.AccentCyan), 1f);
                    OverlayTheme.DrawCenteredText(g, badge, FPill, OverlayTheme.AccentCyan, br);
                    bx += br.Width + 6f * s;
                }
                y = by + bh + 10f * s;
            }

            // Compact 1-line Best Weapon pill (when present)
            var bestWep = ResolveBestWeaponLabel(recap);
            if (!string.IsNullOrWhiteSpace(bestWep))
            {
                var bwText = $"BEST WEAPON: {bestWep}";
                var bwW = Math.Min(innerW, g.MeasureString(bwText, FPill).Width + 16f * s);
                var bwR = new RectangleF(pad, y, bwW, 21f * s);
                OverlayTheme.FillRoundedSolid(g, bwR, 10f * s, Color.FromArgb(30, OverlayTheme.AccentGreen), Color.FromArgb(140, OverlayTheme.AccentGreen), 1f);
                OverlayTheme.DrawCenteredText(g, bwText, FPill, OverlayTheme.AccentGreen, bwR);
                y += 27f * s;
            }

            if (recap.Stats is { } st)
            {
                var tiles = new List<(string Lbl, string Val, Color Col)>();
                if (st.DamageDealt is int dd) tiles.Add(("DMG DEALT", $"{dd:N0}", OverlayTheme.TextPrimary));
                if (st.DamageTaken is int dt) tiles.Add(("DMG TAKEN", $"{dt:N0}", OverlayTheme.TextMuted));
                if (st.Accuracy is double acc) tiles.Add(("ACCURACY", $"{acc:0.0}%", acc >= 42 ? OverlayTheme.AccentGreen : OverlayTheme.AccentCyan));
                if (st.NeutralWinPct is double nw) tiles.Add(("NEUTRAL WIN", $"{nw:0.0}%", nw >= 52 ? OverlayTheme.AccentGreen : nw >= 45 ? OverlayTheme.AccentCyan : OverlayTheme.AccentAmber));
                if (st.DmgPerOpening is double dpo) tiles.Add(("DMG / OPENING", $"{dpo:0.0}", OverlayTheme.AccentPurple));
                if (st.Kos is int || st.Falls is int)
                    tiles.Add(("KOS · FALLS", $"{st.Kos ?? 0} · {st.Falls ?? 0}", OverlayTheme.TextPrimary));

                var gap = 7f * s;
                var tileW = (innerW - gap) / 2f;
                var tileH = 42f * s;
                for (var i = 0; i < tiles.Count; i++)
                {
                    var col = i % 2;
                    var row = i / 2;
                    var tr = new RectangleF(pad + col * (tileW + gap), y + row * (tileH + gap), tileW, tileH);
                    OverlayTheme.FillRoundedSolid(g, tr, 9f * s, OverlayTheme.BgInset, Color.FromArgb(34, 58, 100), 1f);
                    using (var lb = new SolidBrush(OverlayTheme.TextDim))
                        g.DrawString(tiles[i].Lbl, FStatLbl, lb, tr.X + 9f * s, tr.Y + 5f * s);
                    using (var vb = new SolidBrush(tiles[i].Col))
                        g.DrawString(tiles[i].Val, FStatVal, vb, tr.X + 9f * s, tr.Y + 18f * s);
                }
                var rowsUsed = (tiles.Count + 1) / 2;
                y += rowsUsed * (tileH + gap) + 4f * s;
            }

            if (recap.TopHabits.Count > 0)
            {
                using (var lb = new SolidBrush(OverlayTheme.TextDim))
                    g.DrawString("TOP MATCH HABITS", FStatLbl, lb, pad, y);
                y += 16f * s;
                foreach (var rawH in recap.TopHabits.Take(3))
                {
                    var txt = OverlayTheme.FriendlyHabit(rawH);
                    var hr = new RectangleF(pad, y, innerW, 23f * s);
                    OverlayTheme.FillRoundedSolid(g, hr, 9f * s, Color.FromArgb(44, 36, 18), Color.FromArgb(148, 116, 42), 1f);
                    using var hb = new SolidBrush(OverlayTheme.AccentAmber);
                    using var sf = new StringFormat { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
                    g.DrawString(txt, FHabit, hb, new RectangleF(hr.X + 9f * s, hr.Y, hr.Width - 16f * s, hr.Height), sf);
                    y += 27f * s;
                }
            }

            if (_session != null)
            {
                y += 2f * s;
                var sTxt = $"Session: {_session.SessionWins}W-{_session.SessionLosses}L" +
                           (!string.IsNullOrWhiteSpace(_session.AvgGrade) ? $" · Avg {_session.AvgGrade}" : "") +
                           (_session.Streak >= 2 ? $" · {_session.Streak}W Streak" : _session.Streak <= -2 ? $" · {Math.Abs(_session.Streak)}L Slide" : "");
                using var sb = new SolidBrush(OverlayTheme.TextMuted);
                g.DrawString(sTxt, FSub, sb, new RectangleF(pad, y, innerW, 18f * s), NoWrapEllipsis());
            }
        }
        else
        {
            DrawSmallPillRight(g, "LIVE", right, y - 2f * s, 19f * s, s, OverlayTheme.AccentAmber, Color.FromArgb(36, OverlayTheme.AccentAmber), Color.FromArgb(135, OverlayTheme.AccentAmber));
            y += 24f * s;

            var statusR = new RectangleF(pad, y, innerW, 34f * s);
            OverlayTheme.FillRoundedSolid(g, statusR, 10f * s, Color.FromArgb(20, 38, 68), Color.FromArgb(48, 92, 152), 1f);
            OverlayTheme.DrawCenteredText(g, "● Analysing match…", FStatVal, OverlayTheme.AccentCyan, statusR);
            y += 42f * s;

            if (_session != null)
            {
                var gap = 7f * s;
                var tileW = (innerW - gap) / 2f;
                var tileH = 46f * s;
                var streakTxt = _session.Streak >= 2 ? $"{_session.Streak}W Streak" : _session.Streak <= -2 ? $"{Math.Abs(_session.Streak)}L Slide" : _session.Streak == 1 ? "1W" : _session.Streak == -1 ? "1L" : "Fresh";
                var streakCol = _session.Streak >= 1 ? OverlayTheme.AccentGreen : _session.Streak <= -2 ? OverlayTheme.AccentRed : OverlayTheme.TextMuted;
                var gradeTxt = !string.IsNullOrWhiteSpace(_session.AvgGrade) ? (_session.AvgScore is int sc ? $"{_session.AvgGrade} ({sc})" : _session.AvgGrade!) : "—";
                var gradeCol = !string.IsNullOrWhiteSpace(_session.AvgGrade) ? EsportsCardPanel.GradeColor(_session.AvgGrade!) : OverlayTheme.TextMuted;

                var kpis = new (string Lbl, string Val, Color Col)[]
                {
                    ("SESSION W-L", $"{_session.SessionWins}W - {_session.SessionLosses}L", _session.SessionWins >= _session.SessionLosses ? OverlayTheme.AccentGreen : OverlayTheme.AccentRed),
                    ("STREAK", streakTxt, streakCol),
                    ("AVG GRADE", gradeTxt, gradeCol),
                    ("CURRENT ELO", _session.Elo is int elo ? $"{elo:N0}" : "—", OverlayTheme.AccentCyan),
                };

                for (var i = 0; i < 4; i++)
                {
                    var tr = new RectangleF(pad + (i % 2) * (tileW + gap), y + (i / 2) * (tileH + gap), tileW, tileH);
                    OverlayTheme.FillRoundedSolid(g, tr, 10f * s, OverlayTheme.BgInset, Color.FromArgb(34, 58, 100), 1f);
                    using (var lb = new SolidBrush(OverlayTheme.TextDim))
                        g.DrawString(kpis[i].Lbl, FStatLbl, lb, tr.X + 9f * s, tr.Y + 6f * s);
                    using (var vb = new SolidBrush(kpis[i].Col))
                        g.DrawString(kpis[i].Val, FStatVal, vb, tr.X + 9f * s, tr.Y + 20f * s);
                }
                y += 2 * (tileH + gap) + 4f * s;
            }
            else if (!string.IsNullOrWhiteSpace(_headline))
            {
                using var hb = new SolidBrush(OverlayTheme.TextPrimary);
                g.DrawString(_headline, FStatVal, hb, new RectangleF(pad, y, innerW, 24f * s), NoWrapEllipsis());
                y += 28f * s;
            }

            using var fb = new SolidBrush(OverlayTheme.TextDim);
            g.DrawString("Grade, stats & match habits appear here automatically.", FSub, fb, new RectangleF(pad, y, innerW, 18f * s), NoWrapEllipsis());
        }

        // Subtle persistent recall hint at bottom of Left Wing
        var leftFoot = new RectangleF(pad, h - 22f * s, innerW, 16f * s);
        using var lfb = new SolidBrush(OverlayTheme.TextDim);
        using var lsf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap };
        g.DrawString($"{_hudHotkey} → Last Match to view anytime", FStatLbl, lfb, leftFoot, lsf);
    }

    // ---- RIGHT WING: OPPONENT & MATCHUP RECAP (1V1 RICH OR 2V2 STACKED) ----
    int MeasureRightWing(int w, float s)
    {
        int Px(float v) => (int)Math.Ceiling(v * s);
        if (_opponents.Count >= 2)
        {
            int h = Px(13 + 22); // top pad + "OPPONENTS (2V2)" header
            for (var i = 0; i < 2; i++)
            {
                h += MeasureCompactOpponentCard(_opponents[i], s);
                if (i == 0) h += Px(8);
            }
            return h + Px(28); // footer hint
        }

        var opp = _opponents.FirstOrDefault();
        int h1 = Px(14 + 22 + 58);
        if (opp is { Found: true })
        {
            h1 += Px(54);
            if (opp.TopLegends.Count > 0) h1 += Px(54);
            if (!string.IsNullOrWhiteSpace(opp.AvgGrade) || opp.H2H != null) h1 += Px(30);
            if (opp.TopHabits.Count > 0) h1 += Px(20 + Math.Min(3, opp.TopHabits.Count) * 28);
        }
        else
        {
            h1 += Px(36);
        }
        return h1 + Px(28);
    }

    static int MeasureCompactOpponentCard(ScoutPlayer opp, float s)
    {
        int Px(float v) => (int)Math.Ceiling(v * s);
        if (!opp.Found) return Px(66);
        int h = Px(10 + 40 + 40); // pad + hero(PFP/name) + inline stat strip
        if (opp.H2H != null || !string.IsNullOrWhiteSpace(opp.AvgGrade)) h += Px(26);
        var habitCount = Math.Min(2, opp.TopHabits.Count);
        if (habitCount > 0) h += Px(habitCount * 24 + 4);
        return h + Px(10);
    }

    void DrawRightWing(Graphics g, int w, int h, float s)
    {
        float pad = 14f * s;
        float right = w - pad;
        float innerW = right - pad;
        float y = 13f * s;

        var primaryOpp = _opponents.FirstOrDefault();
        var (tierTop, tierBot) = EsportsCardPanel.TierAccentColors(primaryOpp?.Tier);
        DrawWingBackground(g, w, h, s, tierTop, tierBot);

        if (_opponents.Count >= 2)
        {
            // ---- 2V2 MODE: STACK BOTH OPPONENTS CLEANLY ----
            using (var tb = new SolidBrush(OverlayTheme.AccentCyan))
                g.DrawString("OPPONENTS · 2V2", FTitle, tb, pad, y);
            DrawSmallPillRight(g, "2V2", right, y - 2f * s, 19f * s, s, OverlayTheme.AccentPurple, Color.FromArgb(36, OverlayTheme.AccentPurple), Color.FromArgb(135, OverlayTheme.AccentPurple));
            y += 23f * s;

            var maxAvail = (h - y - 26f * s);
            var h0 = (float)MeasureCompactOpponentCard(_opponents[0], s);
            var h1 = (float)MeasureCompactOpponentCard(_opponents[1], s);
            var gap = 8f * s;
            // If tight vertical space, fit each card proportionally so neither clips the footer
            if (h0 + h1 + gap > maxAvail && maxAvail > 120f * s)
            {
                var scale = (maxAvail - gap) / (h0 + h1);
                h0 *= scale;
                h1 *= scale;
            }

            DrawCompactOpponentCard(g, _opponents[0], new RectangleF(pad, y, innerW, h0), s);
            y += h0 + gap;
            DrawCompactOpponentCard(g, _opponents[1], new RectangleF(pad, y, innerW, h1), s);

            DrawRightFooter(g, pad, h, innerW, s);
            return;
        }

        // ---- 1V1 MODE: FULL RICH SINGLE-OPPONENT LAYOUT ----
        using (var tb = new SolidBrush(OverlayTheme.TextMuted))
            g.DrawString("OPPONENT RECAP", FTitle, tb, pad, y);
        if (primaryOpp?.Tags.FirstOrDefault() is string firstTag)
        {
            var tagCol = firstTag.Contains("OFF-MAIN", StringComparison.OrdinalIgnoreCase) ? OverlayTheme.AccentGreen
                : firstTag.Contains("HIGH RISK", StringComparison.OrdinalIgnoreCase) ? OverlayTheme.AccentRed
                : OverlayTheme.AccentAmber;
            DrawSmallPillRight(g, firstTag, right, y - 2f * s, 19f * s, s, tagCol, Color.FromArgb(32, tagCol), Color.FromArgb(130, tagCol));
        }
        y += 22f * s;

        var oppName = primaryOpp?.Name ?? primaryOpp?.QueryName ?? _recap?.OpponentName ?? "Opponent";
        var oppIcon = _recap?.OpponentLegendIconUrl
            ?? primaryOpp?.CurrentLegendIconUrl
            ?? primaryOpp?.TopLegends.FirstOrDefault()?.IconUrl;
        var oppLegend = _recap?.OpponentLegend ?? primaryOpp?.CurrentLegend ?? primaryOpp?.TopLegends.FirstOrDefault()?.Name;

        var pfpSize = 48f * s;
        var pfpRect = new RectangleF(pad, y, pfpSize, pfpSize);
        OverlayTheme.DrawLegendAvatar(g, oppIcon, oppLegend ?? oppName, pfpRect, 12f * s, tierTop, tierBot, 2.2f * s, FAvatar);

        var tx = pfpRect.Right + 10f * s;
        var tw = Math.Max(40f, right - tx);
        using (var nb = new SolidBrush(OverlayTheme.TextPrimary))
            g.DrawString(oppName, FHead, nb, new RectangleF(tx, y + 1f * s, tw, 23f * s), NoWrapEllipsis());

        var metaParts = new List<string>();
        if (!string.IsNullOrWhiteSpace(primaryOpp?.Tier)) metaParts.Add(primaryOpp!.Tier!);
        if (!string.IsNullOrWhiteSpace(primaryOpp?.Region)) metaParts.Add(primaryOpp!.Region!);
        if (!string.IsNullOrWhiteSpace(oppLegend)) metaParts.Add(oppLegend!);
        using (var mb = new SolidBrush(tierTop))
            g.DrawString(string.Join(" · ", metaParts), FSub, mb, new RectangleF(tx, y + 25f * s, tw, 18f * s), NoWrapEllipsis());

        y += 58f * s;

        if (primaryOpp is { Found: true } opp)
        {
            var statR = new RectangleF(pad, y, innerW, 46f * s);
            OverlayTheme.FillRoundedSolid(g, statR, 10f * s, OverlayTheme.BgInset, Color.FromArgb(34, 58, 100), 1f);
            float sx = statR.X + 10f * s;
            using (var lb = new SolidBrush(OverlayTheme.TextDim)) g.DrawString("ELO", FStatLbl, lb, sx, statR.Y + 5f * s);
            var eloStr = opp.Elo is int e ? $"{e:N0}" : "Unranked";
            using (var vb = new SolidBrush(OverlayTheme.TextPrimary)) g.DrawString(eloStr, FStatVal, vb, sx, statR.Y + 19f * s);
            sx += g.MeasureString(eloStr, FStatVal).Width + 12f * s;

            if (opp.PeakElo is int pk && pk > 0)
            {
                using (var lb = new SolidBrush(OverlayTheme.TextDim)) g.DrawString("PEAK", FStatLbl, lb, sx, statR.Y + 5f * s);
                var pkStr = $"{pk:N0}";
                using (var vb = new SolidBrush(OverlayTheme.AccentPurple)) g.DrawString(pkStr, FStatVal, vb, sx, statR.Y + 19f * s);
                sx += g.MeasureString(pkStr, FStatVal).Width + 12f * s;
            }

            if (opp.Winrate is double wr)
            {
                var wrCol = wr >= 58 ? OverlayTheme.AccentGreen : wr >= 48 ? OverlayTheme.AccentCyan : OverlayTheme.AccentRed;
                var wrLbl = opp.Wins is int wi && opp.Losses is int lo ? $"WR ({wi}W-{lo}L)" : "WINRATE";
                using (var lb = new SolidBrush(OverlayTheme.TextDim)) g.DrawString(wrLbl, FStatLbl, lb, sx, statR.Y + 5f * s);
                using (var vb = new SolidBrush(wrCol)) g.DrawString($"{wr:0.0}%", FStatVal, vb, sx, statR.Y + 19f * s);
            }
            y += 54f * s;

            if (opp.TopLegends.Count > 0)
            {
                var legs = opp.TopLegends.Take(3).ToList();
                var gap = 6f * s;
                var chipW = (innerW - gap * (legs.Count - 1)) / legs.Count;
                var chipH = 44f * s;
                for (var i = 0; i < legs.Count; i++)
                {
                    var leg = legs[i];
                    var cr = new RectangleF(pad + i * (chipW + gap), y, chipW, chipH);
                    OverlayTheme.FillRoundedSolid(g, cr, 9f * s, Color.FromArgb(14, 22, 42), Color.FromArgb(34, 58, 98), 1f);
                    var pr = new RectangleF(cr.X + 6f * s, cr.Y + (chipH - 26f * s) / 2f, 26f * s, 26f * s);
                    OverlayTheme.DrawLegendAvatar(g, leg.IconUrl, leg.Name, pr, 7f * s, Color.FromArgb(62, 92, 140), Color.FromArgb(40, 62, 100), 1f, FPill);
                    var lx = pr.Right + 5f * s;
                    var lw = Math.Max(16f, cr.Right - lx - 4f * s);
                    using (var nb = new SolidBrush(OverlayTheme.TextPrimary))
                        g.DrawString(leg.Name, FPill, nb, new RectangleF(lx, cr.Y + 7f * s, lw, 15f * s), NoWrapEllipsis());
                    var subTxt = leg.Level is int lv and > 0 ? $"Lv {lv}" : leg.Winrate is double lwr ? $"{lwr:0}%" : "";
                    if (!string.IsNullOrEmpty(subTxt))
                        using (var sb = new SolidBrush(OverlayTheme.TextMuted))
                            g.DrawString(subTxt, FStatLbl, sb, new RectangleF(lx, cr.Y + 23f * s, lw, 14f * s), NoWrapEllipsis());
                }
                y += 52f * s;
            }

            if (opp.H2H != null || !string.IsNullOrWhiteSpace(opp.AvgGrade))
            {
                float px = pad;
                float ph = 22f * s;
                if (opp.H2H != null)
                {
                    var wins = opp.H2H.Wins + (_recap?.Won == true ? 1 : 0);
                    var losses = opp.H2H.Losses + (_recap?.Won == false ? 1 : 0);
                    var hCol = wins >= losses ? OverlayTheme.AccentGreen : OverlayTheme.AccentRed;
                    var hTxt = $"H2H {wins}W-{losses}L";
                    var hw = g.MeasureString(hTxt, FPill).Width + 14f * s;
                    var hr = new RectangleF(px, y, hw, ph);
                    OverlayTheme.FillRoundedSolid(g, hr, ph / 2.2f, Color.FromArgb(30, hCol), Color.FromArgb(130, hCol), 1f);
                    OverlayTheme.DrawCenteredText(g, hTxt, FPill, hCol, hr);
                    px += hw + 6f * s;
                }
                if (!string.IsNullOrWhiteSpace(opp.AvgGrade))
                {
                    var gCol = EsportsCardPanel.GradeColor(opp.AvgGrade!);
                    var gTxt = opp.AvgScore is int sc ? $"AVG {opp.AvgGrade} ({sc})" : $"AVG {opp.AvgGrade}";
                    var gw = g.MeasureString(gTxt, FPill).Width + 14f * s;
                    if (px + gw <= right)
                    {
                        var gr = new RectangleF(px, y, gw, ph);
                        OverlayTheme.FillRoundedSolid(g, gr, ph / 2.2f, Color.FromArgb(10, 16, 30), gCol, 1f);
                        OverlayTheme.DrawCenteredText(g, gTxt, FPill, gCol, gr);
                    }
                }
                y += 30f * s;
            }

            if (opp.TopHabits.Count > 0)
            {
                using (var lb = new SolidBrush(OverlayTheme.TextDim))
                    g.DrawString("PUBLIC HABITS", FStatLbl, lb, pad, y);
                y += 16f * s;
                foreach (var rawH in opp.TopHabits.Take(3))
                {
                    var txt = OverlayTheme.FriendlyHabit(rawH);
                    var hr = new RectangleF(pad, y, innerW, 23f * s);
                    OverlayTheme.FillRoundedSolid(g, hr, 9f * s, Color.FromArgb(44, 36, 18), Color.FromArgb(148, 116, 42), 1f);
                    using var hb = new SolidBrush(OverlayTheme.AccentAmber);
                    using var sf = new StringFormat { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
                    g.DrawString(txt, FHabit, hb, new RectangleF(hr.X + 9f * s, hr.Y, hr.Width - 16f * s, hr.Height), sf);
                    y += 27f * s;
                }
            }
        }
        else
        {
            using var mb = new SolidBrush(OverlayTheme.TextMuted);
            g.DrawString("Auto-uploading replay to index this matchup.", FSub, mb, new RectangleF(pad, y, innerW, 26f * s), NoWrapEllipsis());
        }

        DrawRightFooter(g, pad, h, innerW, s);
    }

    void DrawCompactOpponentCard(Graphics g, ScoutPlayer opp, RectangleF cardR, float s)
    {
        var (tierTop, tierBot) = EsportsCardPanel.TierAccentColors(opp.Tier);
        using (var path = OverlayTheme.RoundedRect(cardR, 11f * s))
        using (var bg = new SolidBrush(OverlayTheme.BgInset))
        using (var pen = new Pen(Color.FromArgb(38, 64, 108), 1f))
        {
            g.FillPath(bg, path);
            g.DrawPath(pen, path);

            g.SetClip(path);
            var stripe = new RectangleF(cardR.X, cardR.Y, 3.5f * s, cardR.Height);
            using var sb = new LinearGradientBrush(stripe, tierTop, tierBot, LinearGradientMode.Vertical);
            g.FillRectangle(sb, stripe);
            g.ResetClip();
        }

        var x0 = cardR.X + 10f * s;
        var xr = cardR.Right - 9f * s;
        var innerW = xr - x0;
        var y = cardR.Y + 8f * s;

        var (iconUrl, legName) = EsportsCardPanel.ResolvePrimaryLegend(opp);
        var oppName = string.IsNullOrWhiteSpace(opp.Name) ? opp.QueryName : opp.Name!;
        var pfpSize = 36f * s;
        var pfpRect = new RectangleF(x0, y, pfpSize, pfpSize);
        OverlayTheme.DrawLegendAvatar(g, iconUrl, legName ?? oppName, pfpRect, 9f * s, tierTop, tierBot, 1.8f * s, FAvatarSm);

        var tx = pfpRect.Right + 8f * s;
        var tw = Math.Max(40f, xr - tx);

        // Optional compact tag on far right
        if (opp.Tags.FirstOrDefault() is string firstTag)
        {
            var tagCol = firstTag.Contains("OFF-MAIN", StringComparison.OrdinalIgnoreCase) ? OverlayTheme.AccentGreen
                : firstTag.Contains("HIGH RISK", StringComparison.OrdinalIgnoreCase) ? OverlayTheme.AccentRed
                : OverlayTheme.AccentAmber;
            var tagW = g.MeasureString(firstTag, FPill).Width + 12f * s;
            if (tw - tagW > 64f * s)
            {
                DrawSmallPillRight(g, firstTag, xr, y, 17f * s, s, tagCol, Color.FromArgb(30, tagCol), Color.FromArgb(125, tagCol));
                tw -= tagW + 4f * s;
            }
        }

        using (var nb = new SolidBrush(OverlayTheme.TextPrimary))
            g.DrawString(oppName, FHeadSm, nb, new RectangleF(tx, y - 1f * s, tw, 19f * s), NoWrapEllipsis());

        var meta = string.Join(" · ", new[] { opp.Tier, opp.Region, legName }.Where(v => !string.IsNullOrWhiteSpace(v)));
        using (var mb = new SolidBrush(opp.Found ? tierTop : OverlayTheme.TextMuted))
            g.DrawString(string.IsNullOrEmpty(meta) ? (opp.Found ? "Indexed" : "Unindexed") : meta, FStatLbl, mb, new RectangleF(tx, y + 19f * s, xr - tx, 15f * s), NoWrapEllipsis());

        if (!opp.Found) return;

        y += 40f * s;

        // Compact Elo / Peak / Winrate strip
        var statR = new RectangleF(x0, y, innerW, 34f * s);
        OverlayTheme.FillRoundedSolid(g, statR, 8f * s, Color.FromArgb(14, 22, 42), Color.FromArgb(30, 50, 86), 1f);
        float sx = statR.X + 8f * s;

        using (var lb = new SolidBrush(OverlayTheme.TextDim)) g.DrawString("ELO", FStatLbl, lb, sx, statR.Y + 3f * s);
        var eloStr = opp.Elo is int e ? $"{e:N0}" : "—";
        using (var vb = new SolidBrush(OverlayTheme.TextPrimary)) g.DrawString(eloStr, FStatValSm, vb, sx, statR.Y + 14f * s);
        sx += g.MeasureString(eloStr, FStatValSm).Width + 10f * s;

        if (opp.PeakElo is int pk && pk > 0)
        {
            using (var lb = new SolidBrush(OverlayTheme.TextDim)) g.DrawString("PEAK", FStatLbl, lb, sx, statR.Y + 3f * s);
            var pkStr = $"{pk:N0}";
            using (var vb = new SolidBrush(OverlayTheme.AccentPurple)) g.DrawString(pkStr, FStatValSm, vb, sx, statR.Y + 14f * s);
            sx += g.MeasureString(pkStr, FStatValSm).Width + 10f * s;
        }

        if (opp.Winrate is double wr && sx < statR.Right - 42f * s)
        {
            var wrCol = wr >= 58 ? OverlayTheme.AccentGreen : wr >= 48 ? OverlayTheme.AccentCyan : OverlayTheme.AccentRed;
            using (var lb = new SolidBrush(OverlayTheme.TextDim)) g.DrawString("WR", FStatLbl, lb, sx, statR.Y + 3f * s);
            using (var vb = new SolidBrush(wrCol)) g.DrawString($"{wr:0.0}%", FStatValSm, vb, sx, statR.Y + 14f * s);
        }

        y += 39f * s;

        // Compact H2H + Avg Grade pills
        if ((opp.H2H != null || !string.IsNullOrWhiteSpace(opp.AvgGrade)) && y + 20f * s <= cardR.Bottom - 6f * s)
        {
            float px = x0;
            float ph = 19f * s;
            if (opp.H2H != null)
            {
                var wins = opp.H2H.Wins + (_recap?.Won == true ? 1 : 0);
                var losses = opp.H2H.Losses + (_recap?.Won == false ? 1 : 0);
                var hCol = wins >= losses ? OverlayTheme.AccentGreen : OverlayTheme.AccentRed;
                var hTxt = $"H2H {wins}W-{losses}L";
                var hw = g.MeasureString(hTxt, FPill).Width + 12f * s;
                var hr = new RectangleF(px, y, hw, ph);
                OverlayTheme.FillRoundedSolid(g, hr, ph / 2.2f, Color.FromArgb(30, hCol), Color.FromArgb(125, hCol), 1f);
                OverlayTheme.DrawCenteredText(g, hTxt, FPill, hCol, hr);
                px += hw + 5f * s;
            }
            if (!string.IsNullOrWhiteSpace(opp.AvgGrade))
            {
                var gCol = EsportsCardPanel.GradeColor(opp.AvgGrade!);
                var gTxt = opp.AvgScore is int sc ? $"AVG {opp.AvgGrade} ({sc})" : $"AVG {opp.AvgGrade}";
                var gw = g.MeasureString(gTxt, FPill).Width + 12f * s;
                if (px + gw <= xr)
                {
                    var gr = new RectangleF(px, y, gw, ph);
                    OverlayTheme.FillRoundedSolid(g, gr, ph / 2.2f, Color.FromArgb(10, 16, 30), gCol, 1f);
                    OverlayTheme.DrawCenteredText(g, gTxt, FPill, gCol, gr);
                }
            }
            y += 24f * s;
        }

        // Top 1-2 Public Habits
        foreach (var rawH in opp.TopHabits.Take(2))
        {
            if (y + 20f * s > cardR.Bottom - 5f * s) break;
            var txt = OverlayTheme.FriendlyHabit(rawH);
            var hr = new RectangleF(x0, y, innerW, 20f * s);
            OverlayTheme.FillRoundedSolid(g, hr, 7f * s, Color.FromArgb(44, 36, 18), Color.FromArgb(145, 112, 40), 1f);
            using var hb = new SolidBrush(OverlayTheme.AccentAmber);
            using var sf = new StringFormat { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
            g.DrawString(txt, FHabit, hb, new RectangleF(hr.X + 8f * s, hr.Y, hr.Width - 14f * s, hr.Height), sf);
            y += 23f * s;
        }
    }

    void DrawRightFooter(Graphics g, float pad, int h, float innerW, float s)
    {
        var footRect = new RectangleF(pad, h - 22f * s, innerW, 16f * s);
        using var footB = new SolidBrush(OverlayTheme.TextDim);
        using var footSf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap };
        g.DrawString($"{_hudHotkey} for full breakdown", FStatLbl, footB, footRect, footSf);
    }

    static void DrawWingBackground(Graphics g, int w, int h, float s, Color accentTop, Color accentBot)
    {
        var bounds = new RectangleF(0.5f, 0.5f, w - 1.5f, h - 1.5f);
        using var path = OverlayTheme.RoundedRect(bounds, 14f * s);
        using var bg = new LinearGradientBrush(bounds, OverlayTheme.BgCardTop, OverlayTheme.BgWindowBot, LinearGradientMode.Vertical);
        using var border = new Pen(OverlayTheme.BorderBright, 1.2f);
        g.FillPath(bg, path);
        using var sheen = new Pen(OverlayTheme.InnerSheen, 1f);
        g.DrawLine(sheen, bounds.Left + 14f * s, bounds.Top + 4f * s, bounds.Right - 14f * s, bounds.Top + 4f * s);
        g.DrawPath(border, path);

        g.SetClip(path);
        var topBar = new RectangleF(0, 0, w, 3.5f * s);
        using var accent = new LinearGradientBrush(topBar, accentTop, accentBot, LinearGradientMode.Horizontal);
        g.FillRectangle(accent, topBar);
        g.ResetClip();
    }

    static void DrawSmallPillRight(Graphics g, string text, float right, float y, float h, float s, Color fg, Color bg, Color border)
    {
        var w = g.MeasureString(text, FPill).Width + 14f * s;
        var r = new RectangleF(right - w, y, w, h);
        OverlayTheme.FillRoundedSolid(g, r, h / 2.2f, bg, border, 1f);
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
            Opacity = 0.94;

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
            OverlayTheme.ApplyRoundedWindow(Handle, OverlayTheme.BorderBright);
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

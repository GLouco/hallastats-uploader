using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace HallaStatsUploader.Scout;

/// <summary>
/// Custom-drawn, double-buffered, DPI-aware Valorant-Tracker-style esports opponent card (100% native GDI+, 0 WebView2).
/// Features a prominent 48x48 rounded Legend PFP with tier-colored ring, clean 1-second visual hierarchy,
/// Top 3 Mains mini-portraits, and a dedicated HallaStats Replay Intel section (Avg Grade, H2H, Friendly Habits).
/// </summary>
sealed class EsportsCardPanel : Control
{
    static readonly Font FontName = new("Segoe UI", 12.4f, FontStyle.Bold);
    static readonly Font FontElo = new("Segoe UI", 13.4f, FontStyle.Bold);
    static readonly Font FontStat = new("Segoe UI", 9.8f, FontStyle.Bold);
    static readonly Font FontPill = new("Segoe UI", 7.8f, FontStyle.Bold);
    static readonly Font FontLabel = new("Segoe UI", 7.1f, FontStyle.Bold);
    static readonly Font FontSub = new("Segoe UI", 8.4f, FontStyle.Regular);
    static readonly Font FontHabit = new("Segoe UI", 8.3f, FontStyle.Bold);
    static readonly Font FontAvatar = new("Segoe UI", 12f, FontStyle.Bold);

    readonly ScoutPlayer _p;
    readonly bool _showInlineStakes;
    readonly Action<string>? _onOpenProfile;
    RectangleF _profileBtnRect = RectangleF.Empty;
    bool _profileHover;

    public EsportsCardPanel(ScoutPlayer player, int width, bool showInlineStakes, Action<string>? onOpenProfile = null)
    {
        _p = player;
        _showInlineStakes = showInlineStakes;
        _onOpenProfile = onOpenProfile;

        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        DoubleBuffered = true;
        BackColor = OverlayTheme.BgWindow;
        Width = width;
        Height = ComputeHeight(player, width, DpiScale);

        _ = PortraitCache.PrefetchForPlayersAsync([player], () =>
        {
            if (!IsDisposed && IsHandleCreated)
                try { BeginInvoke(Invalidate); } catch { }
        });
    }

    float DpiScale => DeviceDpi > 0 ? DeviceDpi / 96f : 1f;

    public void ReflowWidth(int newWidth)
    {
        if (newWidth < 300) return;
        Width = newWidth;
        Height = ComputeHeight(_p, newWidth, DpiScale);
        Invalidate();
    }

    public static (string? IconUrl, string? LegendName) ResolvePrimaryLegend(ScoutPlayer p)
    {
        if (!string.IsNullOrWhiteSpace(p.CurrentLegendIconUrl))
            return (p.CurrentLegendIconUrl, p.CurrentLegend);
        if (!string.IsNullOrWhiteSpace(p.CurrentLegend))
        {
            var hit = p.TopLegends.FirstOrDefault(l => string.Equals(l.Name, p.CurrentLegend, StringComparison.OrdinalIgnoreCase));
            if (hit != null) return (hit.IconUrl, hit.Name);
        }
        var first = p.TopLegends.FirstOrDefault();
        if (first != null) return (first.IconUrl, first.Name);
        return (null, p.CurrentLegend);
    }

    public static int ComputeHeight(ScoutPlayer p, int width, float s)
    {
        int Px(float logical) => (int)Math.Ceiling(logical * s);

        if (!p.Found) return Px(80);

        int y = Px(12);
        // Header + compact stat strip alongside the prominent 48x48 Legend PFP
        y += Px(82);

        if (p.TopLegends.Count > 0)
            y += Px(60); // Top 3 Mains mini-portraits row

        var hasIntel = !string.IsNullOrWhiteSpace(p.AvgGrade) || p.H2H != null || p.TopHabits.Count > 0;
        if (hasIntel)
        {
            var intelRows = MeasureIntelRows(p, width - Px(30), s);
            y += Px(22) + intelRows * Px(28);
        }

        return y + Px(12);
    }

    static int MeasureIntelRows(ScoutPlayer p, int innerW, float s)
    {
        using var bmp = new Bitmap(1, 1);
        using var g = Graphics.FromImage(bmp);
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

        float x = 0;
        int rows = 1;
        float pad = 16f * s;
        float gap = 6f * s;

        void AddChip(string text, Font f)
        {
            var w = g.MeasureString(text, f).Width + pad;
            if (x > 0 && x + w > innerW) { rows++; x = 0; }
            x += w + gap;
        }

        if (!string.IsNullOrWhiteSpace(p.AvgGrade))
        {
            var gTxt = p.AvgScore is int sc
                ? (p.AnalyzedMatches > 0 ? $"AVG GRADE {p.AvgGrade} ({sc}) · {p.AnalyzedMatches}g" : $"AVG GRADE {p.AvgGrade} ({sc})")
                : $"AVG GRADE {p.AvgGrade}";
            AddChip(gTxt, FontPill);
        }
        if (p.H2H != null)
            AddChip($"H2H {p.H2H.Wins}W-{p.H2H.Losses}L", FontPill);
        foreach (var h in p.TopHabits.Take(3))
            AddChip(OverlayTheme.FriendlyHabit(h), FontHabit);

        return Math.Min(4, rows);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_onOpenProfile == null || _profileBtnRect.IsEmpty) return;
        var hit = _profileBtnRect.Contains(e.Location);
        if (hit != _profileHover)
        {
            _profileHover = hit;
            Cursor = hit ? Cursors.Hand : Cursors.Default;
            Invalidate();
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_profileHover) { _profileHover = false; Cursor = Cursors.Default; Invalidate(); }
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        if (e.Button == MouseButtons.Left && _onOpenProfile != null && _p.BrawlhallaId is long pid && _profileBtnRect.Contains(e.Location))
            _onOpenProfile($"/player/{pid}");
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;

        var s = DpiScale;
        var (tierTop, tierBot) = TierAccentColors(_p.Tier);
        var bounds = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        using (var cardPath = OverlayTheme.RoundedRect(bounds, 14f * s))
        using (var bg = new LinearGradientBrush(bounds, OverlayTheme.BgCardTop, OverlayTheme.BgCardBot, LinearGradientMode.Vertical))
        using (var border = new Pen(OverlayTheme.BorderSubtle, 1.1f))
        {
            g.FillPath(bg, cardPath);
            using var sheen = new Pen(OverlayTheme.InnerSheen, 1f);
            g.DrawLine(sheen, bounds.Left + 14f * s, bounds.Top + 1.2f, bounds.Right - 14f * s, bounds.Top + 1.2f);
            g.DrawPath(border, cardPath);

            g.SetClip(cardPath);
            var stripe = new RectangleF(0, 0, 5f * s, Height);
            using var stripeBrush = new LinearGradientBrush(stripe, tierTop, tierBot, LinearGradientMode.Vertical);
            g.FillRectangle(stripeBrush, stripe);
            g.ResetClip();
        }

        if (!_p.Found)
        {
            DrawNotFound(g, s);
            return;
        }

        float left = 16f * s;
        float right = Width - 14f * s;
        float topY = 12f * s;

        // ---- PROMINENT 48x48 ROUNDED LEGEND PFP WITH TIER RING ----
        var pfpSize = 48f * s;
        var pfpRect = new RectangleF(left, topY + 2f * s, pfpSize, pfpSize);
        var (primaryIcon, primaryLegend) = ResolvePrimaryLegend(_p);
        OverlayTheme.DrawLegendAvatar(g, primaryIcon, primaryLegend ?? _p.Name, pfpRect, 12f * s, tierTop, tierBot, 2.2f * s, FontAvatar);

        // Optional crisp current-legend micro-label centered below PFP
        if (!string.IsNullOrWhiteSpace(primaryLegend))
        {
            var legRect = new RectangleF(left - 2f * s, pfpRect.Bottom + 3f * s, pfpSize + 4f * s, 14f * s);
            using var lb = new SolidBrush(OverlayTheme.TextMuted);
            using var lsf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
            g.DrawString(primaryLegend, FontLabel, lb, legRect, lsf);
        }

        float contentLeft = pfpRect.Right + 12f * s;
        float y = topY;

        // ---- ROW 1 (RIGHT OF PFP): NAME + TIER/REGION + TACTICAL TAGS + PROFILE BTN ----
        _profileBtnRect = RectangleF.Empty;
        float rightLimit = right;
        if (_onOpenProfile != null && _p.BrawlhallaId != null)
        {
            var btnW = 78f * s;
            var btnH = 24f * s;
            _profileBtnRect = new RectangleF(right - btnW, y, btnW, btnH);
            OverlayTheme.FillRoundedSolid(
                g, _profileBtnRect, 8f * s,
                _profileHover ? Color.FromArgb(34, 62, 110) : Color.FromArgb(22, 38, 70),
                _profileHover ? OverlayTheme.AccentCyan : Color.FromArgb(52, 86, 142), 1f);
            OverlayTheme.DrawCenteredText(g, "Profile ↗", FontPill, OverlayTheme.AccentCyan, _profileBtnRect);
            rightLimit = _profileBtnRect.Left - 8f * s;
        }

        var displayName = string.IsNullOrWhiteSpace(_p.Name) ? _p.QueryName : _p.Name!;
        if (_p.Ambiguous) displayName += " ~";
        var nameSize = g.MeasureString(displayName, FontName);
        var maxNameW = Math.Max(92f * s, rightLimit - contentLeft - 120f * s);
        var nameRect = new RectangleF(contentLeft, y - 2f * s, Math.Min(nameSize.Width + 4f * s, maxNameW), 26f * s);
        using (var nb = new SolidBrush(OverlayTheme.TextPrimary))
            g.DrawString(displayName, FontName, nb, nameRect, new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap });

        float px = nameRect.Right + 6f * s;
        var pillH = 21f * s;

        var tierBadge = BuildTierRegionText(_p.Tier, _p.Region);
        if (!string.IsNullOrEmpty(tierBadge))
            px = DrawPill(g, tierBadge, px, y + 1f * s, pillH, rightLimit, s, tierTop, Color.FromArgb(36, tierTop), Color.FromArgb(130, tierTop));

        foreach (var tag in _p.Tags.Take(3))
        {
            var (fg, bg, bd) = TagColors(tag);
            px = DrawPill(g, tag, px, y + 1f * s, pillH, rightLimit, s, fg, bg, bd);
        }

        // ---- ROW 2 (RIGHT OF PFP): COMPACT ROUNDED STAT STRIP ----
        var stripY = topY + 28f * s;
        var stripH = 44f * s;
        var stripRect = new RectangleF(contentLeft, stripY, right - contentLeft, stripH);
        OverlayTheme.FillRoundedSolid(g, stripRect, 10f * s, OverlayTheme.BgInset, OverlayTheme.BorderSubtle, 1f);

        float sx = stripRect.Left + 11f * s;
        if (_p.Elo is int elo)
        {
            DrawStatLabel(g, "1V1 ELO", sx, stripRect.Top + 5f * s);
            var eloStr = $"{elo:N0}";
            using (var eb = new SolidBrush(OverlayTheme.TextPrimary))
                g.DrawString(eloStr, FontElo, eb, sx, stripRect.Top + 16f * s);
            sx += g.MeasureString(eloStr, FontElo).Width + 10f * s;

            if (_p.PeakElo is int pk && pk > 0)
            {
                DrawStatLabel(g, "PEAK", sx, stripRect.Top + 5f * s);
                var pkStr = $"{pk:N0}";
                using var pb = new SolidBrush(pk > elo ? OverlayTheme.AccentPurple : OverlayTheme.TextMuted);
                g.DrawString(pkStr, FontStat, pb, sx, stripRect.Top + 20f * s);
                sx += g.MeasureString(pkStr, FontStat).Width + 12f * s;
            }
        }
        else
        {
            DrawStatLabel(g, "1V1 ELO", sx, stripRect.Top + 5f * s);
            using var ub = new SolidBrush(OverlayTheme.TextMuted);
            g.DrawString("Unranked", FontStat, ub, sx, stripRect.Top + 20f * s);
            sx += 82f * s;
        }

        // Inline Ranked Elo Stakes (passive ScoutCardForm only; Alt+T shows it once in the top matchup bar)
        if (_showInlineStakes && _p.PredictedElo is { } stakes)
        {
            DrawVerticalDivider(g, sx - 5f * s, stripRect.Top + 8f * s, stripRect.Bottom - 8f * s);
            sx += 6f * s;
            DrawStatLabel(g, "IF RANKED", sx, stripRect.Top + 5f * s);
            var gainStr = $"+{stakes.WinGain}";
            var dropStr = $"-{stakes.LossDrop}";
            using (var gb = new SolidBrush(OverlayTheme.AccentGreen))
                g.DrawString(gainStr, FontStat, gb, sx, stripRect.Top + 20f * s);
            var gw = g.MeasureString(gainStr, FontStat).Width;
            using (var sb = new SolidBrush(OverlayTheme.TextDim))
                g.DrawString("/", FontSub, sb, sx + gw - 1f * s, stripRect.Top + 21f * s);
            using (var db = new SolidBrush(OverlayTheme.AccentRed))
                g.DrawString(dropStr, FontStat, db, sx + gw + 7f * s, stripRect.Top + 20f * s);
            sx += gw + g.MeasureString(dropStr, FontStat).Width + 14f * s;
        }

        // Winrate + Visual Bar + (W-L)
        if (_p.Winrate is double wr)
        {
            DrawVerticalDivider(g, sx - 5f * s, stripRect.Top + 8f * s, stripRect.Bottom - 8f * s);
            sx += 6f * s;
            var wrColor = wr >= 58 ? OverlayTheme.AccentGreen : wr >= 48 ? OverlayTheme.AccentCyan : OverlayTheme.AccentRed;
            var wlText = _p.Wins is int w && _p.Losses is int l ? $" ({w}W-{l}L)" : "";
            DrawStatLabel(g, "WINRATE" + wlText, sx, stripRect.Top + 5f * s);
            var wrStr = $"{wr:0.0}%";
            using (var wb = new SolidBrush(wrColor))
                g.DrawString(wrStr, FontStat, wb, sx, stripRect.Top + 19f * s);

            var barX = sx + g.MeasureString(wrStr, FontStat).Width + 8f * s;
            var reserve2v2 = _p.Best2v2Elo != null ? 96f * s : 12f * s;
            var barW = Math.Clamp(stripRect.Right - barX - reserve2v2, 32f * s, 104f * s);
            if (barW >= 28f * s)
            {
                var track = new RectangleF(barX, stripRect.Top + 25f * s, barW, 6f * s);
                using var tp = OverlayTheme.RoundedRect(track, 3f * s);
                using var tb = new SolidBrush(Color.FromArgb(30, 44, 76));
                g.FillPath(tb, tp);
                var fillW = Math.Max(6f * s, barW * (float)Math.Clamp(wr / 100.0, 0.0, 1.0));
                using var fp = OverlayTheme.RoundedRect(new RectangleF(track.X, track.Y, fillW, track.Height), 3f * s);
                using var fb = new SolidBrush(wrColor);
                g.FillPath(fb, fp);
                sx = barX + barW + 8f * s;
            }
            else
            {
                sx += g.MeasureString(wrStr, FontStat).Width + 8f * s;
            }
        }

        // 2v2 Elo Pill on far right of stat strip when available
        if (_p.Best2v2Elo is int elo2 && stripRect.Right - sx >= 74f * s)
        {
            var pillW = 84f * s;
            var pillR = new RectangleF(stripRect.Right - pillW - 8f * s, stripRect.Top + 9f * s, pillW, 25f * s);
            OverlayTheme.FillRoundedSolid(g, pillR, 8f * s, Color.FromArgb(38, OverlayTheme.AccentPurple), Color.FromArgb(135, OverlayTheme.AccentPurple), 1f);
            OverlayTheme.DrawCenteredText(g, $"2v2 {elo2:N0}", FontPill, OverlayTheme.AccentPurple, pillR);
        }

        y = topY + 82f * s;

        // ---- ROW 3: TOP 3 MAINS (32x32 rounded mini-portraits + name + Lv/WR) ----
        if (_p.TopLegends.Count > 0)
        {
            var legs = _p.TopLegends.Take(3).ToList();
            var gap = 8f * s;
            var availW = right - left;
            var chipW = (availW - gap * (legs.Count - 1)) / legs.Count;
            var chipH = 50f * s;
            var portSize = 32f * s;

            for (var i = 0; i < legs.Count; i++)
            {
                var leg = legs[i];
                var cx = left + i * (chipW + gap);
                var chipR = new RectangleF(cx, y, chipW, chipH);
                var isCurrent = !string.IsNullOrWhiteSpace(_p.CurrentLegend) &&
                                string.Equals(_p.CurrentLegend, leg.Name, StringComparison.OrdinalIgnoreCase);

                OverlayTheme.FillRoundedSolid(
                    g, chipR, 10f * s,
                    isCurrent ? Color.FromArgb(20, 46, 76) : Color.FromArgb(14, 22, 42),
                    isCurrent ? OverlayTheme.AccentCyan : Color.FromArgb(34, 58, 98), 1f);

                var pRect = new RectangleF(cx + 9f * s, y + (chipH - portSize) / 2f, portSize, portSize);
                OverlayTheme.DrawLegendAvatar(
                    g, leg.IconUrl, leg.Name, pRect, 8f * s,
                    isCurrent ? OverlayTheme.AccentCyan : Color.FromArgb(62, 92, 140),
                    isCurrent ? OverlayTheme.AccentGreen : Color.FromArgb(44, 68, 110),
                    isCurrent ? 1.6f * s : 1f, FontPill);

                var tx = pRect.Right + 8f * s;
                var tw = chipR.Right - tx - 6f * s;
                if (tw > 24f * s)
                {
                    using (var nb = new SolidBrush(isCurrent ? OverlayTheme.AccentCyan : OverlayTheme.TextPrimary))
                        g.DrawString(leg.Name, FontStat, nb, new RectangleF(tx, y + 7f * s, tw, 18f * s),
                            new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap });

                    var subParts = new List<string>();
                    if (leg.Level is int lv and > 0) subParts.Add($"Lv {lv}");
                    if (leg.Elo is int le and > 0) subParts.Add($"{le:N0}");
                    if (leg.Winrate is double lwr) subParts.Add($"{lwr:0.0}%");
                    var subTxt = subParts.Count > 0 ? string.Join(" · ", subParts) : (leg.Games is int lg ? $"{lg:N0}g" : "Main");
                    using var sb = new SolidBrush(OverlayTheme.TextMuted);
                    g.DrawString(subTxt, FontSub, sb, new RectangleF(tx, y + 26f * s, tw, 17f * s),
                        new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap });
                }
            }
            y += 60f * s;
        }

        // ---- ROW 4: HALLASTATS REPLAY INTEL (Avg Grade + H2H + Friendly Habits) ----
        var hasIntel = !string.IsNullOrWhiteSpace(_p.AvgGrade) || _p.H2H != null || _p.TopHabits.Count > 0;
        if (hasIntel)
        {
            DrawStatLabel(g, "HALLASTATS REPLAY INTEL", left, y + 1f * s);
            y += 17f * s;

            float ix = left;
            float iy = y;
            float chipH = 23f * s;
            float rowStep = 28f * s;

            void WrapIfNeeded(float neededW)
            {
                if (ix > left && ix + neededW > right)
                {
                    ix = left;
                    iy += rowStep;
                }
            }

            if (!string.IsNullOrWhiteSpace(_p.AvgGrade))
            {
                var gCol = GradeColor(_p.AvgGrade!);
                var gTxt = _p.AvgScore is int sc
                    ? (_p.AnalyzedMatches > 0 ? $"AVG GRADE {_p.AvgGrade} ({sc}) · {_p.AnalyzedMatches}g" : $"AVG GRADE {_p.AvgGrade} ({sc})")
                    : $"AVG GRADE {_p.AvgGrade}";
                var w = g.MeasureString(gTxt, FontPill).Width + 16f * s;
                WrapIfNeeded(w);
                ix = DrawPill(g, gTxt, ix, iy, chipH, right, s, Color.FromArgb(8, 14, 28), gCol, gCol);
            }

            if (_p.H2H != null)
            {
                var hCol = _p.H2H.Wins >= _p.H2H.Losses ? OverlayTheme.AccentGreen : OverlayTheme.AccentRed;
                var hTxt = $"H2H {_p.H2H.Wins}W-{_p.H2H.Losses}L";
                var w = g.MeasureString(hTxt, FontPill).Width + 16f * s;
                WrapIfNeeded(w);
                ix = DrawPill(g, hTxt, ix, iy, chipH, right, s, hCol, Color.FromArgb(30, hCol), Color.FromArgb(125, hCol));
            }

            foreach (var rawHabit in _p.TopHabits.Take(3))
            {
                var habit = OverlayTheme.FriendlyHabit(rawHabit);
                var w = g.MeasureString(habit, FontHabit).Width + 16f * s;
                WrapIfNeeded(w);
                ix = DrawPill(g, habit, ix, iy, chipH, right, s, OverlayTheme.AccentAmber, Color.FromArgb(44, 36, 18), Color.FromArgb(148, 116, 42), FontHabit);
            }
        }
    }

    void DrawNotFound(Graphics g, float s)
    {
        float left = 16f * s;
        float topY = 14f * s;
        float textLeft = left;

        var (iconUrl, legName) = ResolvePrimaryLegend(_p);
        if (!string.IsNullOrWhiteSpace(iconUrl) || !string.IsNullOrWhiteSpace(legName))
        {
            var pfpRect = new RectangleF(left, topY, 48f * s, 48f * s);
            OverlayTheme.DrawLegendAvatar(g, iconUrl, legName ?? _p.QueryName, pfpRect, 12f * s, OverlayTheme.AccentCyan, Color.FromArgb(60, 96, 152), 2f * s, FontAvatar);
            textLeft = pfpRect.Right + 12f * s;
        }

        using var nb = new SolidBrush(OverlayTheme.TextPrimary);
        using var mb = new SolidBrush(OverlayTheme.TextMuted);
        g.DrawString(_p.QueryName, FontName, nb, textLeft, topY + 1f * s);
        if (!string.IsNullOrWhiteSpace(legName))
        {
            var nw = g.MeasureString(_p.QueryName, FontName).Width;
            DrawPill(g, legName.ToUpperInvariant(), textLeft + nw + 8f * s, topY + 3f * s, 20f * s, Width - 16f * s, s,
                OverlayTheme.AccentCyan, Color.FromArgb(30, OverlayTheme.AccentCyan), Color.FromArgb(115, OverlayTheme.AccentCyan));
        }
        g.DrawString("Not yet indexed on HallaStats — auto-upload will index them after this match.", FontSub, mb, textLeft, topY + 28f * s);
    }

    static float DrawPill(Graphics g, string text, float x, float y, float h, float maxRight, float s, Color fg, Color bg, Color border, Font? font = null)
    {
        var f = font ?? FontPill;
        var sz = g.MeasureString(text, f);
        var w = sz.Width + 14f * s;
        if (x + w > maxRight) return x;
        var r = new RectangleF(x, y, w, h);
        OverlayTheme.FillRoundedSolid(g, r, h / 2.2f, bg, border, 1f);
        OverlayTheme.DrawCenteredText(g, text, f, fg, r);
        return x + w + 6f * s;
    }

    static void DrawStatLabel(Graphics g, string text, float x, float y)
    {
        using var b = new SolidBrush(OverlayTheme.TextDim);
        g.DrawString(text, FontLabel, b, x, y);
    }

    static void DrawVerticalDivider(Graphics g, float x, float y1, float y2)
    {
        using var p = new Pen(Color.FromArgb(34, 58, 100), 1f);
        g.DrawLine(p, x, y1, x, y2);
    }

    static string BuildTierRegionText(string? tier, string? region)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(tier)) parts.Add(tier.ToUpperInvariant());
        if (!string.IsNullOrWhiteSpace(region)) parts.Add(region.ToUpperInvariant());
        return string.Join(" · ", parts);
    }

    public static (Color Top, Color Bot) TierAccentColors(string? tier)
    {
        var t = (tier ?? "").ToLowerInvariant();
        if (t.Contains("valhallan")) return (Color.FromArgb(251, 191, 36), Color.FromArgb(239, 68, 68));
        if (t.Contains("diamond")) return (Color.FromArgb(56, 189, 248), Color.FromArgb(34, 211, 238));
        if (t.Contains("platinum")) return (Color.FromArgb(45, 212, 191), Color.FromArgb(20, 184, 166));
        if (t.Contains("gold")) return (Color.FromArgb(251, 191, 36), Color.FromArgb(217, 119, 6));
        if (t.Contains("silver")) return (Color.FromArgb(203, 213, 225), Color.FromArgb(148, 163, 184));
        return (Color.FromArgb(100, 116, 139), Color.FromArgb(71, 85, 105));
    }

    static (Color Fg, Color Bg, Color Border) TagColors(string tag)
    {
        var up = tag.ToUpperInvariant();
        if (up.Contains("OFF-MAIN")) return (OverlayTheme.AccentGreen, Color.FromArgb(30, OverlayTheme.AccentGreen), Color.FromArgb(125, OverlayTheme.AccentGreen));
        if (up.Contains("ON MAIN")) return (OverlayTheme.AccentAmber, Color.FromArgb(34, OverlayTheme.AccentAmber), Color.FromArgb(130, OverlayTheme.AccentAmber));
        if (up.Contains("HIGH RISK") || up.Contains("SMURF")) return (OverlayTheme.AccentRed, Color.FromArgb(36, OverlayTheme.AccentRed), Color.FromArgb(145, OverlayTheme.AccentRed));
        if (up.Contains("PEAKED") || up.Contains("2V2")) return (OverlayTheme.AccentPurple, Color.FromArgb(34, OverlayTheme.AccentPurple), Color.FromArgb(135, OverlayTheme.AccentPurple));
        if (up.Contains("CLIMB") || up.Contains("STREAK")) return (OverlayTheme.AccentCyan, Color.FromArgb(32, OverlayTheme.AccentCyan), Color.FromArgb(130, OverlayTheme.AccentCyan));
        return (OverlayTheme.TextMuted, Color.FromArgb(30, 44, 74), OverlayTheme.BorderSubtle);
    }

    public static Color GradeColor(string grade) => grade.ToUpperInvariant() switch
    {
        "S" => Color.FromArgb(250, 204, 21),
        "A" => Color.FromArgb(52, 211, 153),
        "B" => Color.FromArgb(56, 189, 248),
        "C" => Color.FromArgb(251, 146, 60),
        _ => Color.FromArgb(248, 113, 113),
    };

    public static GraphicsPath RoundedRect(RectangleF r, float radius) => OverlayTheme.RoundedRect(r, radius);
}

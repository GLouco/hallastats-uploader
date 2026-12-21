using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace HallaStatsUploader.Scout;

/// <summary>
/// Razor-sharp tactical frosted-obsidian esports opponent card (100% native GDI+, 0 WebView2).
/// Features real Brawlhalla rank tier emblems (Gold 4, Diamond, Valhallan, etc.), clipped 2px top accent hairline
/// with ambient corner glow, accurate live-vs-main Legend PFP caption, flat hairline-divided Elo/WR strip,
/// compact Top 3 Legends roster strips with micro WR bars, and crisp Replay Intel.
/// </summary>
sealed class EsportsCardPanel : Control
{
    static readonly Font FontName = new("Segoe UI", 12.2f, FontStyle.Bold);
    static readonly Font FontNum = new("Cascadia Mono", 12.2f, FontStyle.Bold);
    static readonly Font FontNumSm = new("Cascadia Mono", 9.6f, FontStyle.Bold);
    static readonly Font FontStat = new("Segoe UI", 9.2f, FontStyle.Bold);
    static readonly Font FontTier = new("Segoe UI", 8.6f, FontStyle.Bold);
    static readonly Font FontPill = new("Segoe UI", 7.4f, FontStyle.Bold);
    static readonly Font FontLabel = new("Segoe UI", 6.8f, FontStyle.Bold);
    static readonly Font FontSub = new("Segoe UI", 8.0f, FontStyle.Regular);
    static readonly Font FontHabit = new("Segoe UI", 8.1f, FontStyle.Bold);
    static readonly Font FontAvatar = new("Segoe UI", 11.5f, FontStyle.Bold);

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

    public static (string? IconUrl, string? LegendName, bool IsCurrentMatch) ResolvePrimaryLegend(ScoutPlayer p)
    {
        if (!string.IsNullOrWhiteSpace(p.CurrentLegendIconUrl))
            return (p.CurrentLegendIconUrl, p.CurrentLegend, true);
        if (!string.IsNullOrWhiteSpace(p.CurrentLegend))
        {
            var hit = p.TopLegends.FirstOrDefault(l => string.Equals(l.Name, p.CurrentLegend, StringComparison.OrdinalIgnoreCase));
            if (hit != null) return (hit.IconUrl, hit.Name, true);
            return (null, p.CurrentLegend, true);
        }
        var first = p.TopLegends.FirstOrDefault();
        if (first != null) return (first.IconUrl, first.Name, false);
        return (null, null, false);
    }

    public static int ComputeHeight(ScoutPlayer p, int width, float s)
    {
        int Px(float logical) => (int)Math.Ceiling(logical * s);

        if (!p.Found) return Px(76);

        int y = Px(13);
        y += Px(76); // Header + flat hairline-divided Elo/WR strip alongside 48x48 Legend PFP

        if (p.TopLegends.Count > 0)
            y += Px(56); // Compact Top 3 Legends roster strips with micro WR bars

        var hasIntel = !string.IsNullOrWhiteSpace(p.AvgGrade) || p.H2H != null || p.TopHabits.Count > 0;
        if (hasIntel)
        {
            var intelRows = MeasureIntelRows(p, width - Px(30), s);
            y += Px(20) + intelRows * Px(25);
        }

        return y + Px(11);
    }

    static int MeasureIntelRows(ScoutPlayer p, int innerW, float s)
    {
        using var bmp = new Bitmap(1, 1);
        using var g = Graphics.FromImage(bmp);
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

        float x = 0;
        int rows = 1;
        float pad = 14f * s;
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
                ? (p.AnalyzedMatches > 0 ? $"AVG {p.AvgGrade} ({sc}) · {p.AnalyzedMatches}g" : $"AVG {p.AvgGrade} ({sc})")
                : $"AVG {p.AvgGrade}";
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
        var bounds = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
        OverlayTheme.DrawObsidianCard(g, bounds, 10f * s, tierTop, glowAlpha: 24f);

        if (!_p.Found)
        {
            DrawNotFound(g, s);
            return;
        }

        float left = 14f * s;
        float right = Width - 14f * s;
        float topY = 12f * s;

        // ---- 48x48 ROUNDED LEGEND PFP WITH SUBTLE TIER RING ----
        var pfpSize = 48f * s;
        var pfpRect = new RectangleF(left, topY + 2f * s, pfpSize, pfpSize);
        var (primaryIcon, primaryLegend, isCurrentMatch) = ResolvePrimaryLegend(_p);
        OverlayTheme.DrawLegendAvatar(g, primaryIcon, primaryLegend ?? _p.Name, pfpRect, 9f * s, tierTop, tierBot, 1.8f * s, FontAvatar);

        if (!string.IsNullOrWhiteSpace(primaryLegend))
        {
            var legLabel = isCurrentMatch ? primaryLegend! : $"Main · {primaryLegend}";
            var legRect = new RectangleF(left - 3f * s, pfpRect.Bottom + 3f * s, pfpSize + 6f * s, 13f * s);
            using var lb = new SolidBrush(isCurrentMatch ? OverlayTheme.AccentCyan : OverlayTheme.TextDim);
            using var lsf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
            g.DrawString(legLabel, FontLabel, lb, legRect, lsf);
        }

        float contentLeft = pfpRect.Right + 12f * s;
        float y = topY;

        // ---- ROW 1: NAME + [RANK TIER ICON] TIER + MUTED REGION + TACTICAL PILLS + PROFILE BTN ----
        _profileBtnRect = RectangleF.Empty;
        float rightLimit = right;
        if (_onOpenProfile != null && _p.BrawlhallaId != null)
        {
            var btnW = 70f * s;
            var btnH = 22f * s;
            _profileBtnRect = new RectangleF(right - btnW, y + 1f * s, btnW, btnH);
            OverlayTheme.FillRoundedSolid(
                g, _profileBtnRect, 6f * s,
                _profileHover ? Color.FromArgb(30, OverlayTheme.AccentCyan) : Color.FromArgb(14, 255, 255, 255),
                _profileHover ? OverlayTheme.AccentCyan : OverlayTheme.HairlineRim, 1f);
            OverlayTheme.DrawCenteredText(g, "Profile ↗", FontPill, _profileHover ? OverlayTheme.AccentCyan : OverlayTheme.TextMuted, _profileBtnRect);
            rightLimit = _profileBtnRect.Left - 8f * s;
        }

        var displayName = string.IsNullOrWhiteSpace(_p.Name) ? _p.QueryName : _p.Name!;
        if (_p.Ambiguous) displayName += " ~";
        var nameSize = g.MeasureString(displayName, FontName);
        var maxNameW = Math.Max(88f * s, rightLimit - contentLeft - 165f * s);
        var nameRect = new RectangleF(contentLeft, y - 2f * s, Math.Min(nameSize.Width + 4f * s, maxNameW), 24f * s);
        using (var nb = new SolidBrush(OverlayTheme.TextPrimary))
            g.DrawString(displayName, FontName, nb, nameRect, new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap });

        float px = nameRect.Right + 7f * s;

        // Real Rank Tier Icon + Tier text (e.g. [Gold 4 emblem] Gold 4)
        if (!string.IsNullOrWhiteSpace(_p.Tier))
        {
            var tierImg = AssetIcons.GetTierIcon(_p.Tier);
            if (tierImg != null && px + 20f * s < rightLimit)
            {
                OverlayTheme.DrawIconFit(g, tierImg, new RectangleF(px, y + 1f * s, 18f * s, 20f * s));
                px += 20f * s;
            }
            var tierTxt = _p.Tier!.Trim();
            var tw = g.MeasureString(tierTxt, FontTier).Width;
            if (px + tw < rightLimit)
            {
                using var tb = new SolidBrush(tierTop);
                g.DrawString(tierTxt, FontTier, tb, px, y + 3.5f * s);
                px += tw + 5f * s;
            }
        }

        // Subtle muted region chip (e.g. EU)
        if (!string.IsNullOrWhiteSpace(_p.Region))
        {
            var regTxt = _p.Region!.Trim().ToUpperInvariant();
            px = DrawPill(g, regTxt, px, y + 2.5f * s, 18f * s, rightLimit, s, OverlayTheme.TextMuted, Color.FromArgb(16, 255, 255, 255), Color.Transparent);
        }

        // Tactical tags (clear Elo risk label: "-30 RISK" / "HIGH ELO RISK")
        foreach (var rawTag in _p.Tags.Take(3))
        {
            var tag = FormatTagLabel(rawTag, _p.PredictedElo);
            var (fg, bg, bd) = TagColors(tag);
            px = DrawPill(g, tag, px, y + 2.5f * s, 18f * s, rightLimit, s, fg, bg, bd);
        }

        // ---- ROW 2: FLAT HAIRLINE-DIVIDED ELO / PEAK / WINRATE STRIP (NO NESTED BOX SOUP) ----
        var stripY = topY + 28f * s;
        var stripH = 40f * s;
        using (var topRule = new Pen(OverlayTheme.HairlineDivider, 1f))
            g.DrawLine(topRule, contentLeft, stripY, right, stripY);

        float sx = contentLeft;
        if (_p.Elo is int elo)
        {
            DrawStatLabel(g, "1V1 ELO", sx, stripY + 5f * s);
            var eloStr = $"{elo:N0}";
            using (var eb = new SolidBrush(OverlayTheme.TextPrimary))
                g.DrawString(eloStr, FontNum, eb, sx, stripY + 17f * s);
            sx += g.MeasureString(eloStr, FontNum).Width + 12f * s;

            if (_p.PeakElo is int pk && pk > 0)
            {
                DrawVerticalDivider(g, sx - 6f * s, stripY + 8f * s, stripY + stripH - 4f * s);
                DrawStatLabel(g, "PEAK", sx, stripY + 5f * s);
                var pkStr = $"{pk:N0}";
                using var pb = new SolidBrush(pk > elo ? OverlayTheme.AccentPurple : OverlayTheme.TextMuted);
                g.DrawString(pkStr, FontNumSm, pb, sx, stripY + 19f * s);
                sx += g.MeasureString(pkStr, FontNumSm).Width + 14f * s;
            }
        }
        else
        {
            DrawStatLabel(g, "1V1 ELO", sx, stripY + 5f * s);
            using var ub = new SolidBrush(OverlayTheme.TextMuted);
            g.DrawString("Unranked", FontStat, ub, sx, stripY + 19f * s);
            sx += 78f * s;
        }

        // Inline Ranked Elo Stakes (passive ScoutCardForm only)
        if (_showInlineStakes && _p.PredictedElo is { } stakes)
        {
            DrawVerticalDivider(g, sx - 6f * s, stripY + 8f * s, stripY + stripH - 4f * s);
            DrawStatLabel(g, "RANKED DELTA", sx, stripY + 5f * s);
            var gainStr = $"+{stakes.WinGain}";
            var dropStr = $"-{stakes.LossDrop}";
            using (var gb = new SolidBrush(OverlayTheme.AccentGreen))
                g.DrawString(gainStr, FontNumSm, gb, sx, stripY + 19f * s);
            var gw = g.MeasureString(gainStr, FontNumSm).Width;
            using (var sb = new SolidBrush(OverlayTheme.TextDim))
                g.DrawString("/", FontSub, sb, sx + gw - 1f * s, stripY + 20f * s);
            using (var db = new SolidBrush(OverlayTheme.AccentRed))
                g.DrawString(dropStr, FontNumSm, db, sx + gw + 7f * s, stripY + 19f * s);
            sx += gw + g.MeasureString(dropStr, FontNumSm).Width + 14f * s;
        }

        // Winrate + razor-thin 4px winrate bar + (W-L)
        if (_p.Winrate is double wr)
        {
            DrawVerticalDivider(g, sx - 6f * s, stripY + 8f * s, stripY + stripH - 4f * s);
            var wrColor = wr >= 58 ? OverlayTheme.AccentGreen : wr >= 48 ? OverlayTheme.AccentCyan : OverlayTheme.AccentRed;
            var wlText = _p.Wins is int w && _p.Losses is int l ? $" ({w}W-{l}L)" : "";
            DrawStatLabel(g, "WINRATE" + wlText, sx, stripY + 5f * s);
            var wrStr = $"{wr:0.0}%";
            using (var wb = new SolidBrush(wrColor))
                g.DrawString(wrStr, FontNumSm, wb, sx, stripY + 19f * s);

            var barX = sx + g.MeasureString(wrStr, FontNumSm).Width + 8f * s;
            var reserve2v2 = _p.Best2v2Elo != null ? 86f * s : 6f * s;
            var barW = Math.Clamp(right - barX - reserve2v2, 32f * s, 96f * s);
            if (barW >= 26f * s)
            {
                var track = new RectangleF(barX, stripY + 25f * s, barW, 4f * s);
                using var tp = OverlayTheme.RoundedRect(track, 2f * s);
                using var tb = new SolidBrush(Color.FromArgb(24, 255, 255, 255));
                g.FillPath(tb, tp);
                var fillW = Math.Max(4f * s, barW * (float)Math.Clamp(wr / 100.0, 0.0, 1.0));
                using var fp = OverlayTheme.RoundedRect(new RectangleF(track.X, track.Y, fillW, track.Height), 2f * s);
                using var fb = new SolidBrush(wrColor);
                g.FillPath(fb, fp);
                sx = barX + barW + 8f * s;
            }
            else
            {
                sx += g.MeasureString(wrStr, FontNumSm).Width + 8f * s;
            }
        }

        // Subtle 2v2 Elo chip on far right when available
        if (_p.Best2v2Elo is int elo2 && right - sx >= 68f * s)
        {
            var pillW = 78f * s;
            var pillR = new RectangleF(right - pillW, stripY + 14f * s, pillW, 20f * s);
            OverlayTheme.FillRoundedSolid(g, pillR, 6f * s, Color.FromArgb(24, OverlayTheme.AccentPurple), Color.FromArgb(80, OverlayTheme.AccentPurple), 1f);
            OverlayTheme.DrawCenteredText(g, $"2v2 {elo2:N0}", FontPill, OverlayTheme.AccentPurple, pillR);
        }

        y = topY + 76f * s;

        // ---- ROW 3: COMPACT TOP 3 LEGENDS ROSTER STRIPS WITH MICRO WR BARS ----
        if (_p.TopLegends.Count > 0)
        {
            var legs = _p.TopLegends.Take(3).ToList();
            var gap = 7f * s;
            var availW = right - left;
            var chipW = (availW - gap * (legs.Count - 1)) / legs.Count;
            var chipH = 48f * s;
            var portSize = 28f * s;

            for (var i = 0; i < legs.Count; i++)
            {
                var leg = legs[i];
                var cx = left + i * (chipW + gap);
                var chipR = new RectangleF(cx, y, chipW, chipH);
                var isCurrent = !string.IsNullOrWhiteSpace(_p.CurrentLegend) &&
                                string.Equals(_p.CurrentLegend, leg.Name, StringComparison.OrdinalIgnoreCase);

                OverlayTheme.FillRoundedSolid(
                    g, chipR, 8f * s,
                    isCurrent ? Color.FromArgb(22, OverlayTheme.AccentCyan) : Color.FromArgb(10, 255, 255, 255),
                    isCurrent ? Color.FromArgb(140, OverlayTheme.AccentCyan) : OverlayTheme.HairlineDivider, 1f);

                var pRect = new RectangleF(cx + 8f * s, y + 7f * s, portSize, portSize);
                OverlayTheme.DrawLegendAvatar(
                    g, leg.IconUrl, leg.Name, pRect, 6f * s,
                    isCurrent ? OverlayTheme.AccentCyan : Color.FromArgb(70, 255, 255, 255),
                    isCurrent ? OverlayTheme.AccentGreen : Color.FromArgb(28, 255, 255, 255),
                    isCurrent ? 1.5f * s : 1f, FontPill);

                var tx = pRect.Right + 8f * s;
                var tw = chipR.Right - tx - 8f * s;
                if (tw > 24f * s)
                {
                    // Legend name + compact Lv badge on top line
                    var lvTxt = leg.Level is int lv and > 0 ? $"Lv {lv}" : null;
                    var lvW = lvTxt != null ? g.MeasureString(lvTxt, FontLabel).Width + 4f * s : 0f;
                    using (var nb = new SolidBrush(isCurrent ? OverlayTheme.AccentCyan : OverlayTheme.TextPrimary))
                        g.DrawString(leg.Name, FontStat, nb, new RectangleF(tx, y + 5f * s, Math.Max(28f, tw - lvW), 16f * s),
                            new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap });

                    if (lvTxt != null)
                    {
                        using var lvb = new SolidBrush(OverlayTheme.TextDim);
                        using var rsf = new StringFormat { Alignment = StringAlignment.Far, FormatFlags = StringFormatFlags.NoWrap };
                        g.DrawString(lvTxt, FontLabel, lvb, new RectangleF(tx, y + 7f * s, tw, 13f * s), rsf);
                    }

                    // Second line: Elo (if present) + WR%
                    var subParts = new List<string>();
                    if (leg.Elo is int le and > 0) subParts.Add($"{le:N0}");
                    if (leg.Winrate is double lwr) subParts.Add($"{lwr:0.0}%");
                    else if (leg.Games is int lg) subParts.Add($"{lg:N0}g");
                    var subTxt = subParts.Count > 0 ? string.Join(" · ", subParts) : "Main";
                    var wrCol = leg.Winrate is double wv ? (wv >= 55 ? OverlayTheme.AccentGreen : wv >= 48 ? OverlayTheme.TextMuted : OverlayTheme.AccentRed) : OverlayTheme.TextMuted;
                    using (var sb = new SolidBrush(wrCol))
                        g.DrawString(subTxt, FontSub, sb, new RectangleF(tx, y + 21f * s, tw, 15f * s),
                            new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap });

                    // Sleek micro WR bar along bottom of strip
                    var barRect = new RectangleF(cx + 8f * s, chipR.Bottom - 6f * s, chipW - 16f * s, 2.5f * s);
                    using (var tp = OverlayTheme.RoundedRect(barRect, 1.2f * s))
                    using (var tb = new SolidBrush(Color.FromArgb(18, 255, 255, 255)))
                        g.FillPath(tb, tp);
                    if (leg.Winrate is double wbar and > 0)
                    {
                        var fw = Math.Max(4f * s, barRect.Width * (float)Math.Clamp(wbar / 100.0, 0.0, 1.0));
                        using var fp = OverlayTheme.RoundedRect(new RectangleF(barRect.X, barRect.Y, fw, barRect.Height), 1.2f * s);
                        using var fb = new SolidBrush(wbar >= 55 ? OverlayTheme.AccentGreen : wbar >= 48 ? OverlayTheme.AccentCyan : OverlayTheme.AccentRed);
                        g.FillPath(fb, fp);
                    }
                }
            }
            y += 56f * s;
        }

        // ---- ROW 4: HALLASTATS REPLAY INTEL (AVG GRADE + H2H + FRIENDLY HABITS) ----
        var hasIntel = !string.IsNullOrWhiteSpace(_p.AvgGrade) || _p.H2H != null || _p.TopHabits.Count > 0;
        if (hasIntel)
        {
            DrawStatLabel(g, "REPLAY INTEL", left, y + 1f * s);
            y += 15f * s;

            float ix = left;
            float iy = y;
            float chipH = 21f * s;
            float rowStep = 25f * s;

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
                    ? (_p.AnalyzedMatches > 0 ? $"AVG {_p.AvgGrade} ({sc}) · {_p.AnalyzedMatches}g" : $"AVG {_p.AvgGrade} ({sc})")
                    : $"AVG {_p.AvgGrade}";
                var w = g.MeasureString(gTxt, FontPill).Width + 14f * s;
                WrapIfNeeded(w);
                ix = DrawPill(g, gTxt, ix, iy, chipH, right, s, gCol, Color.FromArgb(26, gCol), Color.FromArgb(90, gCol));
            }

            if (_p.H2H != null)
            {
                var hCol = _p.H2H.Wins >= _p.H2H.Losses ? OverlayTheme.AccentGreen : OverlayTheme.AccentRed;
                var hTxt = $"H2H {_p.H2H.Wins}W-{_p.H2H.Losses}L";
                var w = g.MeasureString(hTxt, FontPill).Width + 14f * s;
                WrapIfNeeded(w);
                ix = DrawPill(g, hTxt, ix, iy, chipH, right, s, hCol, Color.FromArgb(22, hCol), Color.FromArgb(80, hCol));
            }

            foreach (var rawHabit in _p.TopHabits.Take(3))
            {
                var habit = OverlayTheme.FriendlyHabit(rawHabit);
                var w = g.MeasureString(habit, FontHabit).Width + 14f * s;
                WrapIfNeeded(w);
                ix = DrawPill(g, habit, ix, iy, chipH, right, s, OverlayTheme.AccentGold, Color.FromArgb(20, OverlayTheme.AccentGold), Color.FromArgb(65, OverlayTheme.AccentGold), FontHabit);
            }
        }
    }

    void DrawNotFound(Graphics g, float s)
    {
        float left = 14f * s;
        float topY = 13f * s;
        float textLeft = left;

        var (iconUrl, legName, _) = ResolvePrimaryLegend(_p);
        if (!string.IsNullOrWhiteSpace(iconUrl) || !string.IsNullOrWhiteSpace(legName))
        {
            var pfpRect = new RectangleF(left, topY, 46f * s, 46f * s);
            OverlayTheme.DrawLegendAvatar(g, iconUrl, legName ?? _p.QueryName, pfpRect, 9f * s, OverlayTheme.AccentCyan, Color.FromArgb(60, 80, 120), 1.8f * s, FontAvatar);
            textLeft = pfpRect.Right + 12f * s;
        }

        using var nb = new SolidBrush(OverlayTheme.TextPrimary);
        using var mb = new SolidBrush(OverlayTheme.TextMuted);
        g.DrawString(_p.QueryName, FontName, nb, textLeft, topY + 1f * s);
        if (!string.IsNullOrWhiteSpace(legName))
        {
            var nw = g.MeasureString(_p.QueryName, FontName).Width;
            DrawPill(g, legName.ToUpperInvariant(), textLeft + nw + 8f * s, topY + 3f * s, 18f * s, Width - 14f * s, s,
                OverlayTheme.AccentCyan, Color.FromArgb(22, OverlayTheme.AccentCyan), Color.FromArgb(80, OverlayTheme.AccentCyan));
        }
        g.DrawString("Not yet indexed on HallaStats — auto-upload indexes them after this match.", FontSub, mb, textLeft, topY + 26f * s);
    }

    public static string FormatTagLabel(string rawTag, ScoutPredictedElo? stakes)
    {
        if (string.Equals(rawTag.Trim(), "HIGH RISK", StringComparison.OrdinalIgnoreCase))
            return stakes is { LossDrop: > 0 } s ? $"-{s.LossDrop} RISK" : "HIGH ELO RISK";
        return rawTag;
    }

    static float DrawPill(Graphics g, string text, float x, float y, float h, float maxRight, float s, Color fg, Color bg, Color border, Font? font = null)
    {
        var f = font ?? FontPill;
        var sz = g.MeasureString(text, f);
        var w = sz.Width + 12f * s;
        if (x + w > maxRight) return x;
        var r = new RectangleF(x, y, w, h);
        OverlayTheme.FillRoundedSolid(g, r, 5.5f * s, bg, border, border.A > 0 ? 1f : 0f);
        OverlayTheme.DrawCenteredText(g, text, f, fg, r);
        return x + w + 5f * s;
    }

    static void DrawStatLabel(Graphics g, string text, float x, float y)
    {
        using var b = new SolidBrush(OverlayTheme.TextDim);
        g.DrawString(text, FontLabel, b, x, y);
    }

    static void DrawVerticalDivider(Graphics g, float x, float y1, float y2)
    {
        using var p = new Pen(OverlayTheme.HairlineDivider, 1f);
        g.DrawLine(p, x, y1, x, y2);
    }

    public static (Color Top, Color Bot) TierAccentColors(string? tier)
    {
        var t = (tier ?? "").ToLowerInvariant();
        if (t.Contains("valhallan")) return (Color.FromArgb(233, 178, 255), Color.FromArgb(168, 85, 247));
        if (t.Contains("diamond")) return (Color.FromArgb(56, 189, 248), Color.FromArgb(34, 211, 238));
        if (t.Contains("platinum")) return (Color.FromArgb(45, 212, 191), Color.FromArgb(20, 184, 166));
        if (t.Contains("gold")) return (Color.FromArgb(245, 197, 84), Color.FromArgb(217, 145, 26));
        if (t.Contains("silver")) return (Color.FromArgb(203, 213, 225), Color.FromArgb(148, 163, 184));
        if (t.Contains("bronze")) return (Color.FromArgb(224, 153, 90), Color.FromArgb(166, 98, 46));
        return (Color.FromArgb(116, 132, 160), Color.FromArgb(74, 88, 114));
    }

    static (Color Fg, Color Bg, Color Border) TagColors(string tag)
    {
        var up = tag.ToUpperInvariant();
        if (up.Contains("OFF-MAIN")) return (OverlayTheme.AccentGreen, Color.FromArgb(22, OverlayTheme.AccentGreen), Color.FromArgb(80, OverlayTheme.AccentGreen));
        if (up.Contains("ON MAIN")) return (OverlayTheme.AccentGold, Color.FromArgb(22, OverlayTheme.AccentGold), Color.FromArgb(80, OverlayTheme.AccentGold));
        if (up.Contains("RISK") || up.Contains("SMURF")) return (OverlayTheme.AccentRed, Color.FromArgb(24, OverlayTheme.AccentRed), Color.FromArgb(88, OverlayTheme.AccentRed));
        if (up.Contains("PEAKED") || up.Contains("2V2")) return (OverlayTheme.AccentPurple, Color.FromArgb(22, OverlayTheme.AccentPurple), Color.FromArgb(80, OverlayTheme.AccentPurple));
        if (up.Contains("CLIMB") || up.Contains("STREAK")) return (OverlayTheme.AccentCyan, Color.FromArgb(22, OverlayTheme.AccentCyan), Color.FromArgb(80, OverlayTheme.AccentCyan));
        return (OverlayTheme.TextMuted, Color.FromArgb(16, 255, 255, 255), OverlayTheme.HairlineRim);
    }

    public static Color GradeColor(string grade) => grade.ToUpperInvariant() switch
    {
        "S" => Color.FromArgb(245, 197, 84),
        "A" => Color.FromArgb(52, 211, 153),
        "B" => Color.FromArgb(56, 189, 248),
        "C" => Color.FromArgb(251, 146, 60),
        _ => Color.FromArgb(244, 96, 116),
    };

    public static GraphicsPath RoundedRect(RectangleF r, float radius) => OverlayTheme.RoundedRect(r, radius);
}

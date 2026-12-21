using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace HallaStatsUploader.Scout;

/// <summary>
/// Custom-drawn, double-buffered, Valorant-Tracker-style esports opponent card (100% native GDI+, 0 WebView2).
/// Used identically by passive click-through ScoutCardForm and the interactive Alt+T TacticalHudForm.
/// </summary>
sealed class EsportsCardPanel : Control
{
    static readonly Color CardBgTop = Color.FromArgb(18, 28, 52);
    static readonly Color CardBgBot = Color.FromArgb(12, 19, 38);
    static readonly Color CardBorder = Color.FromArgb(42, 68, 114);
    static readonly Color InsetBg = Color.FromArgb(10, 16, 32);
    static readonly Color InsetBorder = Color.FromArgb(32, 52, 90);
    static readonly Color TextPrimary = Color.FromArgb(242, 247, 255);
    static readonly Color TextMuted = Color.FromArgb(148, 168, 204);
    static readonly Color TextDim = Color.FromArgb(110, 130, 166);
    static readonly Color AccentCyan = Color.FromArgb(34, 211, 238);
    static readonly Color AccentGreen = Color.FromArgb(52, 211, 153);
    static readonly Color AccentAmber = Color.FromArgb(251, 191, 36);
    static readonly Color AccentRed = Color.FromArgb(248, 113, 113);
    static readonly Color AccentPurple = Color.FromArgb(192, 132, 252);

    static readonly Font FontName = new("Segoe UI", 11.5f, FontStyle.Bold);
    static readonly Font FontElo = new("Segoe UI", 12.5f, FontStyle.Bold);
    static readonly Font FontStat = new("Segoe UI", 9.5f, FontStyle.Bold);
    static readonly Font FontPill = new("Segoe UI", 7.4f, FontStyle.Bold);
    static readonly Font FontLabel = new("Segoe UI", 7f, FontStyle.Bold);
    static readonly Font FontSub = new("Segoe UI", 8f, FontStyle.Regular);
    static readonly Font FontHabit = new("Segoe UI", 7.8f, FontStyle.Bold);

    readonly ScoutPlayer _p;
    readonly Action<string>? _onOpenProfile;
    RectangleF _profileBtnRect = RectangleF.Empty;
    bool _profileHover;

    public EsportsCardPanel(ScoutPlayer player, int width, Action<string>? onOpenProfile = null)
    {
        _p = player;
        _onOpenProfile = onOpenProfile;

        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        DoubleBuffered = true;
        BackColor = Color.FromArgb(9, 15, 30);
        Size = new Size(width, ComputeHeight(player, width));

        // Async prefetch legend portraits and repaint cleanly once cached
        _ = PortraitCache.PrefetchForPlayersAsync([player], () =>
        {
            if (!IsDisposed && IsHandleCreated)
                try { BeginInvoke(Invalidate); } catch { }
        });
    }

    public static int ComputeHeight(ScoutPlayer p, int width)
    {
        if (!p.Found) return 68;

        int y = 10;
        y += 28; // Header row (Name + Tier + Tags)
        y += 46; // Stat strip (Elo / Peak / Stakes / Winrate bar / 2v2)

        if (p.TopLegends.Count > 0)
            y += 48; // Top 3 Mains portraits row

        var hasIntel = !string.IsNullOrWhiteSpace(p.AvgGrade) || p.H2H != null || p.TopHabits.Count > 0;
        if (hasIntel)
        {
            var intelRows = EstimateIntelRows(p, width - 28);
            y += 8 + intelRows * 24;
        }

        return y + 10;
    }

    static int EstimateIntelRows(ScoutPlayer p, int innerW)
    {
        int x = 0;
        int rows = 1;
        void AddChip(int chipW)
        {
            if (x > 0 && x + chipW > innerW) { rows++; x = 0; }
            x += chipW + 6;
        }
        if (!string.IsNullOrWhiteSpace(p.AvgGrade)) AddChip(p.AnalyzedMatches > 0 ? 105 : 74);
        if (p.H2H != null) AddChip(78);
        foreach (var h in p.TopHabits.Take(3))
            AddChip(Math.Min(innerW, h.Length * 6 + 22));
        return Math.Min(3, rows);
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

        var bounds = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        using (var cardPath = RoundedRect(bounds, 10))
        using (var bg = new LinearGradientBrush(bounds, CardBgTop, CardBgBot, LinearGradientMode.Vertical))
        using (var border = new Pen(CardBorder, 1f))
        {
            g.FillPath(bg, cardPath);
            g.DrawPath(border, cardPath);

            // Tier-colored left accent stripe
            var (tierTop, tierBot) = TierAccentColors(_p.Tier);
            g.SetClip(cardPath);
            var stripe = new RectangleF(0, 0, 4.5f, Height);
            using var stripeBrush = new LinearGradientBrush(stripe, tierTop, tierBot, LinearGradientMode.Vertical);
            g.FillRectangle(stripeBrush, stripe);
            g.ResetClip();
        }

        if (!_p.Found)
        {
            DrawNotFound(g);
            return;
        }

        float left = 14f;
        float right = Width - 12f;
        float y = 10f;

        // ---- ROW 1: HEADER (Name + Tier/Region + Tactical Tag Pills + Optional Profile Button) ----
        _profileBtnRect = RectangleF.Empty;
        float rightLimit = right;
        if (_onOpenProfile != null && _p.BrawlhallaId != null)
        {
            var btnW = 68f;
            var btnH = 21f;
            _profileBtnRect = new RectangleF(right - btnW, y + 1f, btnW, btnH);
            using var bp = RoundedRect(_profileBtnRect, 5);
            using var bf = new SolidBrush(_profileHover ? Color.FromArgb(36, 62, 108) : Color.FromArgb(22, 38, 70));
            using var bpen = new Pen(_profileHover ? AccentCyan : Color.FromArgb(48, 84, 138), 1f);
            g.FillPath(bf, bp);
            g.DrawPath(bpen, bp);
            DrawCenteredText(g, "Profile ↗", FontPill, AccentCyan, _profileBtnRect);
            rightLimit = _profileBtnRect.Left - 6f;
        }

        var displayName = string.IsNullOrWhiteSpace(_p.Name) ? _p.QueryName : _p.Name!;
        if (_p.Ambiguous) displayName += " ~";
        var nameSize = g.MeasureString(displayName, FontName);
        var maxNameW = Math.Max(90f, rightLimit - left - 120f);
        var nameRect = new RectangleF(left, y - 1f, Math.Min(nameSize.Width + 2f, maxNameW), 23f);
        using (var nb = new SolidBrush(TextPrimary))
            g.DrawString(displayName, FontName, nb, nameRect, new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap });

        float px = nameRect.Right + 6f;

        // Tier + Region pill
        var tierBadge = BuildTierRegionText(_p.Tier, _p.Region);
        if (!string.IsNullOrEmpty(tierBadge))
        {
            var (tCol, _) = TierAccentColors(_p.Tier);
            px = DrawPill(g, tierBadge, px, y + 2f, rightLimit, tCol, Color.FromArgb(36, tCol), Color.FromArgb(120, tCol));
        }

        // Tactical Tag pills (OFF-MAIN, ON MAIN, HIGH RISK, SMURF?, PEAKED +..., 2V2 DEMON, STREAKING)
        foreach (var tag in _p.Tags.Take(3))
        {
            var (fg, bg, bd) = TagColors(tag);
            px = DrawPill(g, tag, px, y + 2f, rightLimit, fg, bg, bd);
        }

        y += 28f;

        // ---- ROW 2: STAT STRIP (Elo, Peak, Elo Stakes, Winrate + bar, 2v2 pill) ----
        var stripRect = new RectangleF(left, y, right - left, 40f);
        using (var sp = RoundedRect(stripRect, 7))
        using (var sb = new SolidBrush(InsetBg))
        using (var spen = new Pen(InsetBorder, 1f))
        {
            g.FillPath(sb, sp);
            g.DrawPath(spen, sp);
        }

        float sx = stripRect.Left + 10f;
        // Current Elo + Peak
        if (_p.Elo is int elo)
        {
            DrawStatLabel(g, "1V1 ELO", sx, stripRect.Top + 4f);
            var eloStr = $"{elo:N0}";
            using (var eb = new SolidBrush(TextPrimary))
                g.DrawString(eloStr, FontElo, eb, sx, stripRect.Top + 15f);
            sx += g.MeasureString(eloStr, FontElo).Width + 8f;

            if (_p.PeakElo is int pk && pk > 0)
            {
                DrawStatLabel(g, "PEAK", sx, stripRect.Top + 4f);
                var pkStr = $"{pk:N0}";
                using var pb = new SolidBrush(pk > elo ? AccentPurple : TextMuted);
                g.DrawString(pkStr, FontStat, pb, sx, stripRect.Top + 18f);
                sx += g.MeasureString(pkStr, FontStat).Width + 12f;
            }
        }
        else
        {
            DrawStatLabel(g, "1V1 ELO", sx, stripRect.Top + 4f);
            using var ub = new SolidBrush(TextMuted);
            g.DrawString("Unranked", FontStat, ub, sx, stripRect.Top + 18f);
            sx += 78f;
        }

        // Elo Stakes (+Gain / -Drop)
        if (_p.PredictedElo is { } stakes)
        {
            DrawVerticalDivider(g, sx - 4f, stripRect.Top + 7f, stripRect.Bottom - 7f);
            sx += 4f;
            DrawStatLabel(g, "STAKES", sx, stripRect.Top + 4f);
            var gainStr = $"+{stakes.WinGain}";
            var dropStr = $"-{stakes.LossDrop}";
            using (var gb = new SolidBrush(AccentGreen))
                g.DrawString(gainStr, FontStat, gb, sx, stripRect.Top + 18f);
            var gw = g.MeasureString(gainStr, FontStat).Width;
            using (var sb = new SolidBrush(TextDim))
                g.DrawString("/", FontSub, sb, sx + gw - 2f, stripRect.Top + 19f);
            using (var db = new SolidBrush(AccentRed))
                g.DrawString(dropStr, FontStat, db, sx + gw + 5f, stripRect.Top + 18f);
            sx += gw + g.MeasureString(dropStr, FontStat).Width + 14f;
        }

        // Winrate + Visual Bar + (W-L)
        if (_p.Winrate is double wr)
        {
            DrawVerticalDivider(g, sx - 4f, stripRect.Top + 7f, stripRect.Bottom - 7f);
            sx += 4f;
            var wrColor = wr >= 58 ? AccentGreen : wr >= 48 ? AccentCyan : AccentRed;
            var wlText = _p.Wins is int w && _p.Losses is int l ? $" ({w}W-{l}L)" : "";
            DrawStatLabel(g, "WINRATE" + wlText, sx, stripRect.Top + 4f);
            var wrStr = $"{wr:0.0}%";
            using (var wb = new SolidBrush(wrColor))
                g.DrawString(wrStr, FontStat, wb, sx, stripRect.Top + 16f);

            var barX = sx + g.MeasureString(wrStr, FontStat).Width + 6f;
            var barW = Math.Clamp(stripRect.Right - barX - (_p.Best2v2Elo != null ? 92f : 12f), 32f, 84f);
            if (barW >= 28f)
            {
                var track = new RectangleF(barX, stripRect.Top + 22f, barW, 5f);
                using var tp = RoundedRect(track, 2.5f);
                using var tb = new SolidBrush(Color.FromArgb(30, 44, 76));
                g.FillPath(tb, tp);
                var fillW = Math.Max(4f, barW * (float)Math.Clamp(wr / 100.0, 0.0, 1.0));
                using var fp = RoundedRect(new RectangleF(track.X, track.Y, fillW, track.Height), 2.5f);
                using var fb = new SolidBrush(wrColor);
                g.FillPath(fb, fp);
                sx = barX + barW + 10f;
            }
            else
            {
                sx += g.MeasureString(wrStr, FontStat).Width + 10f;
            }
        }

        // 2v2 Elo Pill on far right of stat strip when available
        if (_p.Best2v2Elo is int elo2 && stripRect.Right - sx >= 74f)
        {
            var pillW = 78f;
            var pillR = new RectangleF(stripRect.Right - pillW - 8f, stripRect.Top + 8f, pillW, 24f);
            using var p2 = RoundedRect(pillR, 5);
            using var b2 = new SolidBrush(Color.FromArgb(38, AccentPurple));
            using var pen2 = new Pen(Color.FromArgb(130, AccentPurple), 1f);
            g.FillPath(b2, p2);
            g.DrawPath(pen2, p2);
            DrawCenteredText(g, $"2v2 {elo2:N0}", FontPill, AccentPurple, pillR);
        }

        y += 46f;

        // ---- ROW 3: TOP 3 MAINS (28x28 rounded legend portraits + name + Lv/WR) ----
        if (_p.TopLegends.Count > 0)
        {
            var legs = _p.TopLegends.Take(3).ToList();
            var gap = 8f;
            var availW = right - left;
            var chipW = (availW - gap * (legs.Count - 1)) / legs.Count;
            var chipH = 40f;

            for (var i = 0; i < legs.Count; i++)
            {
                var leg = legs[i];
                var cx = left + i * (chipW + gap);
                var chipR = new RectangleF(cx, y, chipW, chipH);
                var isCurrent = !string.IsNullOrWhiteSpace(_p.CurrentLegend) &&
                                string.Equals(_p.CurrentLegend, leg.Name, StringComparison.OrdinalIgnoreCase);

                using (var cp = RoundedRect(chipR, 7))
                using (var cb = new SolidBrush(isCurrent ? Color.FromArgb(20, 44, 72) : Color.FromArgb(14, 22, 42)))
                using (var cpen = new Pen(isCurrent ? AccentCyan : InsetBorder, 1f))
                {
                    g.FillPath(cb, cp);
                    g.DrawPath(cpen, cp);
                }

                // 28x28 rounded portrait
                var pRect = new RectangleF(cx + 6f, y + 6f, 28f, 28f);
                DrawLegendPortrait(g, leg, pRect, isCurrent);

                var tx = pRect.Right + 7f;
                var tw = chipR.Right - tx - 5f;
                if (tw > 20f)
                {
                    using (var nb = new SolidBrush(isCurrent ? AccentCyan : TextPrimary))
                        g.DrawString(leg.Name, FontStat, nb, new RectangleF(tx, y + 5f, tw, 16f),
                            new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap });

                    var subParts = new List<string>();
                    if (leg.Level is int lv and > 0) subParts.Add($"Lv {lv}");
                    if (leg.Elo is int le and > 0) subParts.Add($"{le:N0}");
                    if (leg.Winrate is double lwr) subParts.Add($"{lwr:0.0}%");
                    var subTxt = subParts.Count > 0 ? string.Join(" · ", subParts) : (leg.Games is int lg ? $"{lg:N0}g" : "Main");
                    using var sb = new SolidBrush(TextMuted);
                    g.DrawString(subTxt, FontSub, sb, new RectangleF(tx, y + 21f, tw, 15f),
                        new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap });
                }
            }
            y += 48f;
        }

        // ---- ROW 4: INTEL FOOTER (Avg Grade + H2H + Top 2-3 Public Habits) ----
        var hasIntel = !string.IsNullOrWhiteSpace(_p.AvgGrade) || _p.H2H != null || _p.TopHabits.Count > 0;
        if (hasIntel)
        {
            y += 2f;
            float ix = left;
            float iy = y;
            float rowH = 22f;

            void WrapIfNeeded(float neededW)
            {
                if (ix > left && ix + neededW > right)
                {
                    ix = left;
                    iy += rowH + 4f;
                }
            }

            if (!string.IsNullOrWhiteSpace(_p.AvgGrade))
            {
                var gCol = GradeColor(_p.AvgGrade!);
                var gTxt = _p.AvgScore is int sc
                    ? (_p.AnalyzedMatches > 0 ? $"GRADE {_p.AvgGrade} ({sc}) · {_p.AnalyzedMatches}g" : $"GRADE {_p.AvgGrade} ({sc})")
                    : $"GRADE {_p.AvgGrade}";
                var w = g.MeasureString(gTxt, FontPill).Width + 14f;
                WrapIfNeeded(w);
                ix = DrawPill(g, gTxt, ix, iy, right, Color.FromArgb(8, 14, 28), gCol, gCol);
            }

            if (_p.H2H != null)
            {
                var hCol = _p.H2H.Wins >= _p.H2H.Losses ? AccentGreen : AccentRed;
                var hTxt = $"H2H {_p.H2H.Wins}W-{_p.H2H.Losses}L";
                var w = g.MeasureString(hTxt, FontPill).Width + 14f;
                WrapIfNeeded(w);
                ix = DrawPill(g, hTxt, ix, iy, right, hCol, Color.FromArgb(30, hCol), Color.FromArgb(120, hCol));
            }

            foreach (var habit in _p.TopHabits.Take(3))
            {
                var w = g.MeasureString(habit, FontHabit).Width + 14f;
                WrapIfNeeded(w);
                ix = DrawPill(g, habit, ix, iy, right, AccentAmber, Color.FromArgb(44, 36, 18), Color.FromArgb(140, 110, 38), FontHabit);
            }
        }
    }

    void DrawNotFound(Graphics g)
    {
        using var nb = new SolidBrush(TextPrimary);
        using var mb = new SolidBrush(TextMuted);
        g.DrawString(_p.QueryName, FontName, nb, 14f, 12f);
        g.DrawString("Not yet indexed on HallaStats — play one match and auto-upload will index them.", FontSub, mb, 14f, 38f);
    }

    static void DrawLegendPortrait(Graphics g, ScoutLegend leg, RectangleF rect, bool highlight)
    {
        using var clip = RoundedRect(rect, 6);
        var img = PortraitCache.TryGetCached(leg.IconUrl);
        if (img != null)
        {
            g.SetClip(clip);
            g.DrawImage(img, rect);
            g.ResetClip();
        }
        else
        {
            using var fb = new SolidBrush(Color.FromArgb(28, 44, 78));
            g.FillPath(fb, clip);
            var initials = string.Concat(leg.Name.Where(char.IsLetter)).PadRight(2)[..2].ToUpperInvariant();
            DrawCenteredText(g, initials, FontPill, AccentCyan, rect);
        }
        using var pen = new Pen(highlight ? AccentCyan : Color.FromArgb(62, 90, 138), highlight ? 1.5f : 1f);
        g.DrawPath(pen, clip);
    }

    static float DrawPill(Graphics g, string text, float x, float y, float maxRight, Color fg, Color bg, Color border, Font? font = null)
    {
        var f = font ?? FontPill;
        var sz = g.MeasureString(text, f);
        var w = sz.Width + 12f;
        if (x + w > maxRight) return x;
        var r = new RectangleF(x, y, w, 19f);
        using var path = RoundedRect(r, 5);
        using var fill = new SolidBrush(bg);
        using var pen = new Pen(border, 1f);
        g.FillPath(fill, path);
        g.DrawPath(pen, path);
        DrawCenteredText(g, text, f, fg, r);
        return x + w + 5f;
    }

    static void DrawStatLabel(Graphics g, string text, float x, float y)
    {
        using var b = new SolidBrush(TextDim);
        g.DrawString(text, FontLabel, b, x, y);
    }

    static void DrawVerticalDivider(Graphics g, float x, float y1, float y2)
    {
        using var p = new Pen(InsetBorder, 1f);
        g.DrawLine(p, x, y1, x, y2);
    }

    static void DrawCenteredText(Graphics g, string text, Font font, Color color, RectangleF rect)
    {
        using var b = new SolidBrush(color);
        using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap };
        g.DrawString(text, font, b, rect, sf);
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
        if (up.Contains("OFF-MAIN")) return (AccentGreen, Color.FromArgb(30, AccentGreen), Color.FromArgb(125, AccentGreen));
        if (up.Contains("ON MAIN")) return (AccentAmber, Color.FromArgb(34, AccentAmber), Color.FromArgb(130, AccentAmber));
        if (up.Contains("HIGH RISK") || up.Contains("SMURF")) return (AccentRed, Color.FromArgb(36, AccentRed), Color.FromArgb(145, AccentRed));
        if (up.Contains("PEAKED") || up.Contains("2V2")) return (AccentPurple, Color.FromArgb(34, AccentPurple), Color.FromArgb(135, AccentPurple));
        if (up.Contains("CLIMB") || up.Contains("STREAK")) return (AccentCyan, Color.FromArgb(32, AccentCyan), Color.FromArgb(130, AccentCyan));
        return (TextMuted, Color.FromArgb(30, 44, 74), CardBorder);
    }

    public static Color GradeColor(string grade) => grade.ToUpperInvariant() switch
    {
        "S" => Color.FromArgb(250, 204, 21),
        "A" => Color.FromArgb(52, 211, 153),
        "B" => Color.FromArgb(56, 189, 248),
        "C" => Color.FromArgb(251, 146, 60),
        _ => Color.FromArgb(248, 113, 113),
    };

    public static GraphicsPath RoundedRect(RectangleF r, float radius)
    {
        var d = radius * 2f;
        var p = new GraphicsPath();
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }
}

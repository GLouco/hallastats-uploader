using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace HallaStatsUploader.Scout;

/// <summary>
/// Custom-drawn, double-buffered, DPI-aware Valorant-Tracker-style esports opponent card (100% native GDI+, 0 WebView2).
/// Scales cleanly across 100%-200% DPI (1080p/1440p/4K), reflows cleanly on width resize, and computes exact
/// non-clipping content height for both passive ScoutCardForm and interactive Alt+T TacticalHudForm.
/// </summary>
sealed class EsportsCardPanel : Control
{
    static readonly Color CardBgTop = Color.FromArgb(18, 28, 52);
    static readonly Color CardBgBot = Color.FromArgb(12, 19, 38);
    static readonly Color CardBorder = Color.FromArgb(44, 72, 120);
    static readonly Color InsetBg = Color.FromArgb(10, 16, 32);
    static readonly Color InsetBorder = Color.FromArgb(32, 54, 94);
    static readonly Color TextPrimary = Color.FromArgb(244, 248, 255);
    static readonly Color TextMuted = Color.FromArgb(154, 174, 210);
    static readonly Color TextDim = Color.FromArgb(116, 136, 172);
    static readonly Color AccentCyan = Color.FromArgb(34, 211, 238);
    static readonly Color AccentGreen = Color.FromArgb(52, 211, 153);
    static readonly Color AccentAmber = Color.FromArgb(251, 191, 36);
    static readonly Color AccentRed = Color.FromArgb(248, 113, 113);
    static readonly Color AccentPurple = Color.FromArgb(192, 132, 252);

    static readonly Font FontName = new("Segoe UI", 12.2f, FontStyle.Bold);
    static readonly Font FontElo = new("Segoe UI", 13.5f, FontStyle.Bold);
    static readonly Font FontStat = new("Segoe UI", 9.8f, FontStyle.Bold);
    static readonly Font FontPill = new("Segoe UI", 7.8f, FontStyle.Bold);
    static readonly Font FontLabel = new("Segoe UI", 7.2f, FontStyle.Bold);
    static readonly Font FontSub = new("Segoe UI", 8.4f, FontStyle.Regular);
    static readonly Font FontHabit = new("Segoe UI", 8.2f, FontStyle.Bold);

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
        BackColor = Color.FromArgb(9, 15, 30);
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

    public static int ComputeHeight(ScoutPlayer p, int width, float s)
    {
        int Px(float logical) => (int)Math.Ceiling(logical * s);

        if (!p.Found) return Px(78);

        int y = Px(12);
        y += Px(32); // Header row (Name + Tier + Tags + Profile btn)
        y += Px(54); // Stat strip (Elo / Peak / optional Ranked Elo / Winrate bar / 2v2)

        if (p.TopLegends.Count > 0)
            y += Px(58); // Top 3 Mains portraits row

        var hasIntel = !string.IsNullOrWhiteSpace(p.AvgGrade) || p.H2H != null || p.TopHabits.Count > 0;
        if (hasIntel)
        {
            var intelRows = MeasureIntelRows(p, width - Px(28), s);
            y += Px(6) + intelRows * Px(28);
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
                ? (p.AnalyzedMatches > 0 ? $"GRADE {p.AvgGrade} ({sc}) · {p.AnalyzedMatches}g" : $"GRADE {p.AvgGrade} ({sc})")
                : $"GRADE {p.AvgGrade}";
            AddChip(gTxt, FontPill);
        }
        if (p.H2H != null)
            AddChip($"H2H {p.H2H.Wins}W-{p.H2H.Losses}L", FontPill);
        foreach (var h in p.TopHabits.Take(3))
            AddChip(h, FontHabit);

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
        var bounds = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        using (var cardPath = RoundedRect(bounds, 10f * s))
        using (var bg = new LinearGradientBrush(bounds, CardBgTop, CardBgBot, LinearGradientMode.Vertical))
        using (var border = new Pen(CardBorder, 1f))
        {
            g.FillPath(bg, cardPath);
            g.DrawPath(border, cardPath);

            var (tierTop, tierBot) = TierAccentColors(_p.Tier);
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
        float y = 11f * s;

        // ---- ROW 1: HEADER (Name + Tier/Region + Tactical Tag Pills + Optional Profile Button) ----
        _profileBtnRect = RectangleF.Empty;
        float rightLimit = right;
        if (_onOpenProfile != null && _p.BrawlhallaId != null)
        {
            var btnW = 78f * s;
            var btnH = 24f * s;
            _profileBtnRect = new RectangleF(right - btnW, y + 1f * s, btnW, btnH);
            using var bp = RoundedRect(_profileBtnRect, 6f * s);
            using var bf = new SolidBrush(_profileHover ? Color.FromArgb(36, 62, 108) : Color.FromArgb(22, 38, 70));
            using var bpen = new Pen(_profileHover ? AccentCyan : Color.FromArgb(48, 84, 138), 1f);
            g.FillPath(bf, bp);
            g.DrawPath(bpen, bp);
            DrawCenteredText(g, "Profile ↗", FontPill, AccentCyan, _profileBtnRect);
            rightLimit = _profileBtnRect.Left - 8f * s;
        }

        var displayName = string.IsNullOrWhiteSpace(_p.Name) ? _p.QueryName : _p.Name!;
        if (_p.Ambiguous) displayName += " ~";
        var nameSize = g.MeasureString(displayName, FontName);
        var maxNameW = Math.Max(100f * s, rightLimit - left - 140f * s);
        var nameRect = new RectangleF(left, y - 1f * s, Math.Min(nameSize.Width + 4f * s, maxNameW), 26f * s);
        using (var nb = new SolidBrush(TextPrimary))
            g.DrawString(displayName, FontName, nb, nameRect, new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap });

        float px = nameRect.Right + 6f * s;
        var pillH = 22f * s;

        var tierBadge = BuildTierRegionText(_p.Tier, _p.Region);
        if (!string.IsNullOrEmpty(tierBadge))
        {
            var (tCol, _) = TierAccentColors(_p.Tier);
            px = DrawPill(g, tierBadge, px, y + 2f * s, pillH, rightLimit, s, tCol, Color.FromArgb(38, tCol), Color.FromArgb(130, tCol));
        }

        foreach (var tag in _p.Tags.Take(3))
        {
            var (fg, bg, bd) = TagColors(tag);
            px = DrawPill(g, tag, px, y + 2f * s, pillH, rightLimit, s, fg, bg, bd);
        }

        y += 32f * s;

        // ---- ROW 2: STAT STRIP (Elo, Peak, optional Ranked Elo Stakes, Winrate + bar, 2v2 pill) ----
        var stripH = 46f * s;
        var stripRect = new RectangleF(left, y, right - left, stripH);
        using (var sp = RoundedRect(stripRect, 8f * s))
        using (var sb = new SolidBrush(InsetBg))
        using (var spen = new Pen(InsetBorder, 1f))
        {
            g.FillPath(sb, sp);
            g.DrawPath(spen, sp);
        }

        float sx = stripRect.Left + 12f * s;
        if (_p.Elo is int elo)
        {
            DrawStatLabel(g, "1V1 ELO", sx, stripRect.Top + 5f * s);
            var eloStr = $"{elo:N0}";
            using (var eb = new SolidBrush(TextPrimary))
                g.DrawString(eloStr, FontElo, eb, sx, stripRect.Top + 17f * s);
            sx += g.MeasureString(eloStr, FontElo).Width + 10f * s;

            if (_p.PeakElo is int pk && pk > 0)
            {
                DrawStatLabel(g, "PEAK", sx, stripRect.Top + 5f * s);
                var pkStr = $"{pk:N0}";
                using var pb = new SolidBrush(pk > elo ? AccentPurple : TextMuted);
                g.DrawString(pkStr, FontStat, pb, sx, stripRect.Top + 21f * s);
                sx += g.MeasureString(pkStr, FontStat).Width + 14f * s;
            }
        }
        else
        {
            DrawStatLabel(g, "1V1 ELO", sx, stripRect.Top + 5f * s);
            using var ub = new SolidBrush(TextMuted);
            g.DrawString("Unranked", FontStat, ub, sx, stripRect.Top + 21f * s);
            sx += 88f * s;
        }

        // Inline Ranked Elo Stakes (shown ONLY on passive ScoutCardForm; Alt+T shows it once in the top matchup bar)
        if (_showInlineStakes && _p.PredictedElo is { } stakes)
        {
            DrawVerticalDivider(g, sx - 5f * s, stripRect.Top + 8f * s, stripRect.Bottom - 8f * s);
            sx += 6f * s;
            DrawStatLabel(g, "IF RANKED", sx, stripRect.Top + 5f * s);
            var gainStr = $"+{stakes.WinGain}";
            var dropStr = $"-{stakes.LossDrop}";
            using (var gb = new SolidBrush(AccentGreen))
                g.DrawString(gainStr, FontStat, gb, sx, stripRect.Top + 21f * s);
            var gw = g.MeasureString(gainStr, FontStat).Width;
            using (var sb = new SolidBrush(TextDim))
                g.DrawString("/", FontSub, sb, sx + gw - 1f * s, stripRect.Top + 22f * s);
            using (var db = new SolidBrush(AccentRed))
                g.DrawString(dropStr, FontStat, db, sx + gw + 7f * s, stripRect.Top + 21f * s);
            sx += gw + g.MeasureString(dropStr, FontStat).Width + 16f * s;
        }

        // Winrate + Visual Bar + (W-L)
        if (_p.Winrate is double wr)
        {
            DrawVerticalDivider(g, sx - 5f * s, stripRect.Top + 8f * s, stripRect.Bottom - 8f * s);
            sx += 6f * s;
            var wrColor = wr >= 58 ? AccentGreen : wr >= 48 ? AccentCyan : AccentRed;
            var wlText = _p.Wins is int w && _p.Losses is int l ? $" ({w}W-{l}L)" : "";
            DrawStatLabel(g, "WINRATE" + wlText, sx, stripRect.Top + 5f * s);
            var wrStr = $"{wr:0.0}%";
            using (var wb = new SolidBrush(wrColor))
                g.DrawString(wrStr, FontStat, wb, sx, stripRect.Top + 20f * s);

            var barX = sx + g.MeasureString(wrStr, FontStat).Width + 8f * s;
            var reserve2v2 = _p.Best2v2Elo != null ? 102f * s : 14f * s;
            var barW = Math.Clamp(stripRect.Right - barX - reserve2v2, 36f * s, 110f * s);
            if (barW >= 32f * s)
            {
                var track = new RectangleF(barX, stripRect.Top + 26f * s, barW, 6f * s);
                using var tp = RoundedRect(track, 3f * s);
                using var tb = new SolidBrush(Color.FromArgb(30, 44, 76));
                g.FillPath(tb, tp);
                var fillW = Math.Max(5f * s, barW * (float)Math.Clamp(wr / 100.0, 0.0, 1.0));
                using var fp = RoundedRect(new RectangleF(track.X, track.Y, fillW, track.Height), 3f * s);
                using var fb = new SolidBrush(wrColor);
                g.FillPath(fb, fp);
                sx = barX + barW + 10f * s;
            }
            else
            {
                sx += g.MeasureString(wrStr, FontStat).Width + 10f * s;
            }
        }

        // 2v2 Elo Pill on far right of stat strip when available
        if (_p.Best2v2Elo is int elo2 && stripRect.Right - sx >= 78f * s)
        {
            var pillW = 88f * s;
            var pillR = new RectangleF(stripRect.Right - pillW - 10f * s, stripRect.Top + 10f * s, pillW, 26f * s);
            using var p2 = RoundedRect(pillR, 6f * s);
            using var b2 = new SolidBrush(Color.FromArgb(38, AccentPurple));
            using var pen2 = new Pen(Color.FromArgb(135, AccentPurple), 1f);
            g.FillPath(b2, p2);
            g.DrawPath(pen2, p2);
            DrawCenteredText(g, $"2v2 {elo2:N0}", FontPill, AccentPurple, pillR);
        }

        y += 54f * s;

        // ---- ROW 3: TOP 3 MAINS (32x32*s rounded legend portraits + name + Lv/WR) ----
        if (_p.TopLegends.Count > 0)
        {
            var legs = _p.TopLegends.Take(3).ToList();
            var gap = 8f * s;
            var availW = right - left;
            var chipW = (availW - gap * (legs.Count - 1)) / legs.Count;
            var chipH = 48f * s;
            var portSize = 32f * s;

            for (var i = 0; i < legs.Count; i++)
            {
                var leg = legs[i];
                var cx = left + i * (chipW + gap);
                var chipR = new RectangleF(cx, y, chipW, chipH);
                var isCurrent = !string.IsNullOrWhiteSpace(_p.CurrentLegend) &&
                                string.Equals(_p.CurrentLegend, leg.Name, StringComparison.OrdinalIgnoreCase);

                using (var cp = RoundedRect(chipR, 7f * s))
                using (var cb = new SolidBrush(isCurrent ? Color.FromArgb(20, 44, 72) : Color.FromArgb(14, 22, 42)))
                using (var cpen = new Pen(isCurrent ? AccentCyan : InsetBorder, 1f))
                {
                    g.FillPath(cb, cp);
                    g.DrawPath(cpen, cp);
                }

                var pRect = new RectangleF(cx + 8f * s, y + (chipH - portSize) / 2f, portSize, portSize);
                DrawLegendPortrait(g, leg, pRect, isCurrent, s);

                var tx = pRect.Right + 8f * s;
                var tw = chipR.Right - tx - 6f * s;
                if (tw > 24f * s)
                {
                    using (var nb = new SolidBrush(isCurrent ? AccentCyan : TextPrimary))
                        g.DrawString(leg.Name, FontStat, nb, new RectangleF(tx, y + 6f * s, tw, 18f * s),
                            new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap });

                    var subParts = new List<string>();
                    if (leg.Level is int lv and > 0) subParts.Add($"Lv {lv}");
                    if (leg.Elo is int le and > 0) subParts.Add($"{le:N0}");
                    if (leg.Winrate is double lwr) subParts.Add($"{lwr:0.0}%");
                    var subTxt = subParts.Count > 0 ? string.Join(" · ", subParts) : (leg.Games is int lg ? $"{lg:N0}g" : "Main");
                    using var sb = new SolidBrush(TextMuted);
                    g.DrawString(subTxt, FontSub, sb, new RectangleF(tx, y + 25f * s, tw, 17f * s),
                        new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap });
                }
            }
            y += 58f * s;
        }

        // ---- ROW 4: INTEL FOOTER (Avg Grade + H2H + Top 2-3 Public Habits) ----
        var hasIntel = !string.IsNullOrWhiteSpace(_p.AvgGrade) || _p.H2H != null || _p.TopHabits.Count > 0;
        if (hasIntel)
        {
            y += 2f * s;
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
                    ? (_p.AnalyzedMatches > 0 ? $"GRADE {_p.AvgGrade} ({sc}) · {_p.AnalyzedMatches}g" : $"GRADE {_p.AvgGrade} ({sc})")
                    : $"GRADE {_p.AvgGrade}";
                var w = g.MeasureString(gTxt, FontPill).Width + 16f * s;
                WrapIfNeeded(w);
                ix = DrawPill(g, gTxt, ix, iy, chipH, right, s, Color.FromArgb(8, 14, 28), gCol, gCol);
            }

            if (_p.H2H != null)
            {
                var hCol = _p.H2H.Wins >= _p.H2H.Losses ? AccentGreen : AccentRed;
                var hTxt = $"H2H {_p.H2H.Wins}W-{_p.H2H.Losses}L";
                var w = g.MeasureString(hTxt, FontPill).Width + 16f * s;
                WrapIfNeeded(w);
                ix = DrawPill(g, hTxt, ix, iy, chipH, right, s, hCol, Color.FromArgb(30, hCol), Color.FromArgb(125, hCol));
            }

            foreach (var habit in _p.TopHabits.Take(3))
            {
                var w = g.MeasureString(habit, FontHabit).Width + 16f * s;
                WrapIfNeeded(w);
                ix = DrawPill(g, habit, ix, iy, chipH, right, s, AccentAmber, Color.FromArgb(44, 36, 18), Color.FromArgb(145, 114, 40), FontHabit);
            }
        }
    }

    void DrawNotFound(Graphics g, float s)
    {
        using var nb = new SolidBrush(TextPrimary);
        using var mb = new SolidBrush(TextMuted);
        g.DrawString(_p.QueryName, FontName, nb, 16f * s, 12f * s);
        g.DrawString("Not yet indexed on HallaStats — play one match and auto-upload will index them.", FontSub, mb, 16f * s, 42f * s);
    }

    static void DrawLegendPortrait(Graphics g, ScoutLegend leg, RectangleF rect, bool highlight, float s)
    {
        using var clip = RoundedRect(rect, 6f * s);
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
        using var pen = new Pen(highlight ? AccentCyan : Color.FromArgb(62, 90, 138), highlight ? 1.6f : 1f);
        g.DrawPath(pen, clip);
    }

    static float DrawPill(Graphics g, string text, float x, float y, float h, float maxRight, float s, Color fg, Color bg, Color border, Font? font = null)
    {
        var f = font ?? FontPill;
        var sz = g.MeasureString(text, f);
        var w = sz.Width + 14f * s;
        if (x + w > maxRight) return x;
        var r = new RectangleF(x, y, w, h);
        using var path = RoundedRect(r, 5.5f * s);
        using var fill = new SolidBrush(bg);
        using var pen = new Pen(border, 1f);
        g.FillPath(fill, path);
        g.DrawPath(pen, path);
        DrawCenteredText(g, text, f, fg, r);
        return x + w + 6f * s;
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

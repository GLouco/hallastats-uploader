namespace HallaStatsUploader.Scout;

/// <summary>
/// One opponent, in reading order: rank emblem and name, Elo with tier and peak, what a win or loss is worth, the legend they are on
/// (with its weapons), then their habits. Shared by the loading-screen card and the Tactical HUD (100% GDI+).
/// </summary>
static class OpponentCard
{
    public readonly record struct Options(int IntelRows = 2, bool Profile = false, bool ProfileHover = false);

    /// <summary>Draws the card content into <paramref name="r"/> (its height is ignored) and returns the height used. Without draw it only measures.</summary>
    public static float Layout(Graphics g, ScoutPlayer p, RectangleF r, float s, Options o, bool draw, out RectangleF profileButton)
    {
        profileButton = RectangleF.Empty;
        var y = r.Y;
        var right = r.Right;

        if (o.Profile && p.BrawlhallaId != null)
        {
            var w = OverlayTheme.Width(g, "Profile ↗", OverlayTheme.F(Face.Semi, OverlayTheme.SizeSmall, s)) + 20f * s;
            profileButton = new RectangleF(r.Right - w, y, w, 24f * s);
            if (draw)
            {
                OverlayTheme.FillRoundedSolid(g, profileButton, OverlayTheme.RadiusControl * s, o.ProfileHover ? OverlayTheme.BgRaisedHover : OverlayTheme.BgRaised, OverlayTheme.HairlineDivider);
                OverlayTheme.Text(g, "Profile ↗", OverlayTheme.F(Face.Semi, OverlayTheme.SizeSmall, s), o.ProfileHover ? OverlayTheme.TextPrimary : OverlayTheme.TextMuted, profileButton, StringAlignment.Center);
            }
            right = profileButton.X - 10f * s;
        }

        if (!p.Found)
        {
            if (draw) DrawUnknown(g, p, new RectangleF(r.X, y, r.Width, 64f * s), right, s);
            return 64f * s;
        }

        if (draw) DrawIdentity(g, p, new RectangleF(r.X, y, r.Width, 64f * s), right, s);
        y += 64f * s;

        var legends = Legends(p);
        if (legends.Count > 0)
        {
            y += 12f * s;
            if (draw) DrawLegends(g, p, legends, new RectangleF(r.X, y, r.Width, 46f * s), s);
            y += 46f * s;
        }

        var intel = Intel(p);
        if (intel.Count > 0)
        {
            y += 10f * s;
            y += LayoutIntel(g, intel, new RectangleF(r.X, y, r.Width, 0), s, o.IntelRows, draw);
        }
        return y - r.Y;
    }

    /// <summary>The player's name, or what was read from the loading screen when that matches nobody.</summary>
    public static string DisplayName(ScoutPlayer p) =>
        !p.Found ? string.IsNullOrWhiteSpace(p.QueryName) ? "Name not readable" : $"Unmatched: {p.QueryName}"
        : string.IsNullOrWhiteSpace(p.Name) ? p.QueryName : p.Name!;

    /// <summary>Why there are no stats for this opponent.</summary>
    public static string UnmatchedNote(ScoutPlayer p) =>
        string.IsNullOrWhiteSpace(p.QueryName) ? "The loading screen text could not be read" : "No player found with this name";

    static void DrawIdentity(Graphics g, ScoutPlayer p, RectangleF r, float right, float s)
    {
        var x = r.X;
        if (!string.IsNullOrWhiteSpace(p.Tier))
        {
            OverlayTheme.DrawIconFit(g, AssetIcons.GetTierIcon(p.Tier), new RectangleF(x, r.Y, 48f * s, r.Height));
            x += 60f * s;
        }

        // name line: name, region, then tags from the right edge for as long as the name keeps its room
        var nameFont = OverlayTheme.F(Face.Semi, OverlayTheme.SizeTitle, s);
        var name = DisplayName(p) + (p.Ambiguous ? " ~" : "");
        var nameW = OverlayTheme.Width(g, name, nameFont);
        var region = (p.Region ?? "").Trim().ToUpperInvariant();
        var regionFont = OverlayTheme.F(Face.Semi, OverlayTheme.SizeSmall, s);
        var regionW = region.Length == 0 ? 0 : OverlayTheme.Width(g, region, regionFont) + 9f * s;
        var keep = Math.Min(nameW, 170f * s) + regionW + 10f * s;
        var tagRight = right;
        foreach (var tag in Tags(p).Take(3))
        {
            var w = OverlayTheme.TagWidth(g, tag, s);
            if (tagRight - w < x + keep) break;
            OverlayTheme.Tag(g, tag, tagRight, r.Y + 2f * s, 19f * s, TagColor(tag), s, alignRight: true);
            tagRight -= w + 6f * s;
        }
        nameW = Math.Min(nameW, tagRight - regionW - 6f * s - x);
        OverlayTheme.Text(g, name, nameFont, OverlayTheme.TextPrimary, new RectangleF(x, r.Y - 1f * s, nameW + 1, 25f * s));
        OverlayTheme.Text(g, region, regionFont, OverlayTheme.TextDim, new RectangleF(x + nameW + 9f * s, r.Y + 1f * s, regionW, 24f * s));

        // stakes sit at the right edge: green for a win, red for a loss, solid red when there is far more to lose than to win
        var stop = r.Right;
        var line = new RectangleF(x, r.Y + 28f * s, r.Right - x, 36f * s);
        if (p.PredictedElo is { } st)
        {
            var w = 54f * s;
            stop -= w * 2 + 6f * s;
            Stake(g, "WIN", $"+{st.WinGain}", OverlayTheme.AccentGreen, new RectangleF(stop, line.Y, w, line.Height), false, s);
            Stake(g, "LOSS", $"−{st.LossDrop}", OverlayTheme.AccentRed, new RectangleF(stop + w + 6f * s, line.Y, w, line.Height), IsHighRisk(p), s);
            stop -= 14f * s;
        }

        var (tier, _) = EsportsCardPanel.TierAccentColors(p.Tier);
        if (p.Elo is int elo)
        {
            var f = OverlayTheme.F(Face.DisplayBold, 30f, s);
            var w = OverlayTheme.Width(g, $"{elo:N0}", f);
            OverlayTheme.Text(g, $"{elo:N0}", f, OverlayTheme.TextPrimary, new RectangleF(x, line.Y + 1f * s, w + 2, line.Height));
            x += w + 12f * s;
            Pair(g, string.IsNullOrWhiteSpace(p.Tier) ? "Elo" : p.Tier!.Trim(), tier, p.PeakElo is int pk and > 0 ? $"Peak {pk:N0}" : "", ref x, line, stop, s);
        }
        else
            Pair(g, "Unranked", OverlayTheme.TextMuted, p.GamesPlayed is int gp and > 0 ? $"{gp:N0} games played" : "No ranked games this season", ref x, line, stop, s);

        if (p.Winrate is double wr)
            Pair(g, $"{wr:0.0}% wins", OverlayTheme.WinrateColor(wr), p.Wins is int wi && p.Losses is int lo ? $"{wi:N0}W {lo:N0}L" : "", ref x, line, stop, s);
        if (p.Best2v2Elo is int two)
            Pair(g, $"{two:N0}", OverlayTheme.AccentPurple, "2v2 Elo", ref x, line, stop, s);
    }

    /// <summary>Two short lines, one above the other. Left out when they do not fit.</summary>
    static void Pair(Graphics g, string top, Color color, string bottom, ref float x, RectangleF line, float stop, float s)
    {
        var f1 = OverlayTheme.F(Face.Semi, OverlayTheme.SizeBody, s);
        var f2 = OverlayTheme.F(Face.Text, OverlayTheme.SizeSmall, s);
        var w = Math.Max(OverlayTheme.Width(g, top, f1), OverlayTheme.Width(g, bottom, f2)) + 2;
        if (x + w > stop) return;
        var one = bottom.Length == 0;
        OverlayTheme.Text(g, top, f1, color, new RectangleF(x, line.Y + (one ? 8f : 1f) * s, w, 18f * s));
        OverlayTheme.Text(g, bottom, f2, OverlayTheme.TextDim, new RectangleF(x, line.Y + 18f * s, w, 17f * s));
        x += w + 20f * s;
    }

    static void Stake(Graphics g, string label, string value, Color color, RectangleF r, bool solid, float s)
    {
        OverlayTheme.FillRoundedSolid(g, r, OverlayTheme.RadiusControl * s, solid ? Color.FromArgb(190, 42, 62) : Color.FromArgb(34, color), solid ? Color.Transparent : Color.FromArgb(70, color));
        OverlayTheme.Text(g, label, OverlayTheme.F(Face.Semi, 10f, s), solid ? Color.FromArgb(255, 226, 230) : OverlayTheme.TextMuted, new RectangleF(r.X, r.Y + 2.5f * s, r.Width, 12f * s), StringAlignment.Center);
        OverlayTheme.Text(g, value, OverlayTheme.F(Face.DisplayBold, 19f, s), solid ? Color.White : color, new RectangleF(r.X, r.Y + 13f * s, r.Width, 22f * s), StringAlignment.Center);
    }

    static void DrawUnknown(Graphics g, ScoutPlayer p, RectangleF r, float right, float s)
    {
        var (icon, legend, _) = EsportsCardPanel.ResolvePrimaryLegend(p);
        OverlayTheme.DrawLegendAvatar(g, icon, legend ?? p.QueryName, new RectangleF(r.X, r.Y + 6f * s, 52f * s, 52f * s), 8f * s, OverlayTheme.BorderBright, 1f, s);
        var x = r.X + 66f * s;
        if (!string.IsNullOrWhiteSpace(legend))
        {
            var f = OverlayTheme.F(Face.Semi, OverlayTheme.SizeSmall, s);
            var w = OverlayTheme.Width(g, legend, f);
            var wep = OverlayTheme.DrawWeapons(g, legend, right, r.Y + 18f * s, 18f * s, s);
            var lx = right - wep - (wep > 0 ? 8f * s : 0) - w;
            OverlayTheme.Text(g, legend, f, OverlayTheme.AccentCyan, new RectangleF(lx, r.Y + 6f * s, w + 1, 24f * s));
            right = lx - 12f * s;
        }
        OverlayTheme.Text(g, DisplayName(p), OverlayTheme.F(Face.Semi, OverlayTheme.SizeTitle, s), OverlayTheme.TextPrimary, new RectangleF(x, r.Y + 6f * s, right - x, 25f * s));
        OverlayTheme.Text(g, UnmatchedNote(p), OverlayTheme.F(Face.Text, OverlayTheme.SizeSmall, s), OverlayTheme.TextMuted, new RectangleF(x, r.Y + 33f * s, r.Right - x, 20f * s));
    }

    // ---- legends ----
    /// <summary>The legend they play now first, then their mains: three at most.</summary>
    static List<ScoutLegend> Legends(ScoutPlayer p)
    {
        var list = p.TopLegends.Where(l => !string.IsNullOrWhiteSpace(l.Name)).ToList();
        if (!string.IsNullOrWhiteSpace(p.CurrentLegend))
        {
            var cur = list.FirstOrDefault(l => IsCurrent(p, l)) ?? new ScoutLegend { Name = p.CurrentLegend!, IconUrl = p.CurrentLegendIconUrl };
            list.Remove(cur);
            list.Insert(0, cur);
        }
        return list.Take(3).ToList();
    }

    static bool IsCurrent(ScoutPlayer p, ScoutLegend l) => string.Equals(p.CurrentLegend, l.Name, StringComparison.OrdinalIgnoreCase);

    static void DrawLegends(Graphics g, ScoutPlayer p, List<ScoutLegend> legends, RectangleF r, float s)
    {
        var gap = 8f * s;
        var hasCurrent = IsCurrent(p, legends[0]);
        // the legend in play gets more room than the others
        var units = legends.Count + (hasCurrent && legends.Count > 1 ? 0.25f : 0f);
        var unit = (r.Width - gap * (legends.Count - 1)) / units;
        if (legends.Count == 1) unit = Math.Min(unit, 320f * s);
        var x = r.X;
        for (var i = 0; i < legends.Count; i++)
        {
            var w = i == 0 && hasCurrent && legends.Count > 1 ? unit * 1.25f : unit;
            DrawLegend(g, legends[i], new RectangleF(x, r.Y, w, r.Height), i == 0 && hasCurrent, s);
            x += w + gap;
        }
    }

    public static void DrawLegend(Graphics g, ScoutLegend l, RectangleF r, bool current, float s)
    {
        OverlayTheme.FillRoundedSolid(g, new RectangleF(r.X + .5f, r.Y + .5f, r.Width - 1, r.Height - 1), OverlayTheme.RadiusControl * s,
            current ? Color.FromArgb(30, OverlayTheme.AccentCyan) : Color.FromArgb(14, 255, 255, 255), current ? Color.FromArgb(130, OverlayTheme.AccentCyan) : OverlayTheme.HairlineDivider);
        var size = r.Height - 12f * s;
        var pic = new RectangleF(r.X + 6f * s, r.Y + 6f * s, size, size);
        OverlayTheme.DrawLegendAvatar(g, l.IconUrl, l.Name, pic, 4f * s, OverlayTheme.HairlineRim, 1f, s);

        var x = pic.Right + 9f * s;
        var right = r.Right - 8f * s;
        var line1 = new RectangleF(x, r.Y + 5f * s, right - x, 18f * s);
        var line2 = new RectangleF(x, r.Y + 23f * s, right - x, 17f * s);
        var nameFont = OverlayTheme.F(Face.Semi, OverlayTheme.SizeBody, s);
        var sub = OverlayTheme.F(Face.Text, OverlayTheme.SizeSmall, s);

        // weapons on the right when the name keeps its room
        var wep = 15f * s;
        var room = OverlayTheme.Width(g, l.Name, nameFont) + 6f * s;
        if (line1.Width - wep * 2 - 3f * s >= Math.Min(room, 74f * s))
            line1.Width -= OverlayTheme.DrawWeapons(g, l.Name, right, line1.Y + line1.Height / 2f, wep, s) + 4f * s;
        OverlayTheme.Text(g, l.Name, nameFont, OverlayTheme.TextPrimary, line1);

        if (current)
        {
            var w = OverlayTheme.Width(g, "Playing", OverlayTheme.F(Face.Semi, OverlayTheme.SizeSmall, s));
            OverlayTheme.Text(g, "Playing", OverlayTheme.F(Face.Semi, OverlayTheme.SizeSmall, s), OverlayTheme.AccentCyan, line2);
            line2 = new RectangleF(x + w + 8f * s, line2.Y, right - x - w - 8f * s, line2.Height);
        }
        var level = l.Level is int lv and > 0 ? $"Lv {lv}" : "";
        var wr = l.Winrate is double v ? $"{v:0.0}%" : "";
        var elo = l.Elo is int e and > 0 ? $"{e:N0}" : l.Winrate == null && l.Games is int n ? $"{n:N0} games" : "";
        var (eloW, wrW, lvW) = (OverlayTheme.Width(g, elo, sub), OverlayTheme.Width(g, wr, sub), OverlayTheme.Width(g, level, sub));
        var lx = line2.X;
        if (elo.Length > 0 && lx + eloW + (wrW > 0 ? wrW + 8f * s : 0) <= right)
        {
            OverlayTheme.Text(g, elo, sub, OverlayTheme.TextMuted, new RectangleF(lx, line2.Y, eloW + 1, line2.Height));
            lx += eloW + 8f * s;
        }
        if (wr.Length > 0 && lx + wrW <= right)
        {
            OverlayTheme.Text(g, wr, sub, OverlayTheme.WinrateColor(l.Winrate!.Value), new RectangleF(lx, line2.Y, wrW + 1, line2.Height));
            lx += wrW + 8f * s;
        }
        if (level.Length > 0 && lx + lvW <= right)
            OverlayTheme.Text(g, level, sub, OverlayTheme.TextDim, new RectangleF(right - lvW, line2.Y, lvW + 1, line2.Height));
    }

    // ---- replay intel ----
    readonly record struct IntelItem(string Kind, string Text, string? Value, Color Color);

    static List<IntelItem> Intel(ScoutPlayer p)
    {
        var list = new List<IntelItem>();
        if (!string.IsNullOrWhiteSpace(p.AvgGrade))
            list.Add(new("grade", p.AvgGrade!.Trim().ToUpperInvariant(),
                (p.AvgScore is int sc ? $"{sc} avg" : "average") + (p.AnalyzedMatches > 0 ? $", {p.AnalyzedMatches} {(p.AnalyzedMatches == 1 ? "game" : "games")}" : ""), EsportsCardPanel.GradeColor(p.AvgGrade!)));
        if (p.H2H is { } h)
            list.Add(new("h2h", "You vs them", $"{h.Wins}–{h.Losses}", h.Wins >= h.Losses ? OverlayTheme.AccentGreen : OverlayTheme.AccentRed));
        foreach (var raw in p.TopHabits.Where(t => !string.IsNullOrWhiteSpace(t)).Take(3))
        {
            var (text, pct) = OverlayTheme.SplitHabit(raw);
            list.Add(new("habit", text, pct, OverlayTheme.AccentGold));
        }
        return list;
    }

    static float LayoutIntel(Graphics g, List<IntelItem> items, RectangleF r, float s, int maxRows, bool draw)
    {
        var text = OverlayTheme.F(Face.Text, OverlayTheme.SizeBody, s);
        var num = OverlayTheme.F(Face.DisplayBold, 15f, s);
        var rowH = 22f * s;
        float x = r.X, y = r.Y;
        var row = 1;
        foreach (var it in items)
        {
            var valueFont = it.Kind == "grade" ? text : num;
            var lead = it.Kind switch { "grade" => 26f * s, "habit" => 13f * s, _ => 0f };
            var tw = it.Kind == "grade" ? 0 : OverlayTheme.Width(g, it.Text, text) + 1;
            var vw = OverlayTheme.Width(g, it.Value, valueFont) + 1;
            var w = Math.Min(r.Width, lead + tw + (tw > 0 && vw > 1 ? 6f * s : 0) + vw);
            if (x > r.X && x + w > r.Right)
            {
                if (row >= maxRows) continue; // a shorter one further on may still fit this line
                (x, row) = (r.X, row + 1);
                y += rowH + 2f * s;
            }
            if (draw)
            {
                if (it.Kind == "grade")
                {
                    var b = new RectangleF(x, y + 1f * s, 20f * s, 20f * s);
                    OverlayTheme.FillRoundedSolid(g, b, 4f * s, it.Color, Color.Transparent, 0);
                    OverlayTheme.Text(g, it.Text, OverlayTheme.F(Face.DisplayBold, 15f, s), OverlayTheme.OnAccent, new RectangleF(b.X, b.Y + 0.5f * s, b.Width, b.Height), StringAlignment.Center);
                }
                else if (it.Kind == "habit")
                    using (var b = new SolidBrush(it.Color)) g.FillEllipse(b, x, y + rowH / 2f - 2.5f * s, 5f * s, 5f * s);
                if (tw > 0) OverlayTheme.Text(g, it.Text, text, OverlayTheme.TextPrimary, new RectangleF(x + lead, y, w - lead - vw, rowH));
                OverlayTheme.Text(g, it.Value, valueFont, it.Kind == "grade" ? OverlayTheme.TextMuted : it.Color, new RectangleF(x + w - vw, y, vw + 1, rowH));
            }
            x += w + 20f * s;
        }
        return y + rowH - r.Y;
    }

    // ---- tags ----
    static bool IsHighRisk(ScoutPlayer p) => p.Tags.Any(t => t.Trim().Equals("HIGH RISK", StringComparison.OrdinalIgnoreCase));

    /// <summary>The tags worth showing. HIGH RISK is already said by the solid red loss tile when the Elo change is known.</summary>
    public static IEnumerable<string> Tags(ScoutPlayer p) =>
        p.Tags.Where(t => !string.IsNullOrWhiteSpace(t) && !(p.PredictedElo != null && t.Trim().Equals("HIGH RISK", StringComparison.OrdinalIgnoreCase))).Select(t => t.Trim().ToUpperInvariant());

    public static Color TagColor(string tag)
    {
        if (tag.Contains("OFF-MAIN")) return OverlayTheme.AccentGreen;
        if (tag.Contains("ON MAIN")) return OverlayTheme.AccentGold;
        if (tag.Contains("RISK") || tag.Contains("SMURF")) return OverlayTheme.AccentRed;
        if (tag.Contains("CLIMB") || tag.Contains("STREAK")) return OverlayTheme.AccentCyan;
        if (tag.Contains("PEAKED") || tag.Contains("2V2")) return OverlayTheme.AccentPurple;
        return OverlayTheme.TextMuted;
    }
}

/// <summary>The opponent card as a control, with a button to the player's page (Tactical HUD).</summary>
sealed class EsportsCardPanel : Control, IReflow
{
    readonly ScoutPlayer _p;
    readonly Action<string>? _onOpenProfile;
    RectangleF _profile;
    bool _profileHover;

    public EsportsCardPanel(ScoutPlayer player, int width, Action<string>? onOpenProfile = null)
    {
        (_p, _onOpenProfile) = (player, onOpenProfile);
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        BackColor = OverlayTheme.BgWindow;
        AccessibleName = OpponentCard.DisplayName(player);
        ReflowWidth(width);
        _ = PortraitCache.PrefetchForPlayersAsync([player], () =>
        {
            if (!IsDisposed && IsHandleCreated)
                try { BeginInvoke(Invalidate); } catch { }
        });
    }

    RectangleF Content(float s) => new(18f * s, 14f * s, Width - 34f * s, 0);

    public void ReflowWidth(int newWidth)
    {
        Width = newWidth;
        var s = OverlayTheme.Scale(this);
        Height = (int)Math.Ceiling(OpponentCard.Layout(OverlayTheme.MeasureGraphics, _p, Content(s), s, Opts, false, out _profile) + 28f * s);
        Invalidate();
    }

    OpponentCard.Options Opts => new(IntelRows: 4, Profile: _onOpenProfile != null, ProfileHover: _profileHover);

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var hit = _profile.Contains(e.Location);
        if (hit == _profileHover) return;
        _profileHover = hit;
        Cursor = hit ? Cursors.Hand : Cursors.Default;
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_profileHover) { _profileHover = false; Cursor = Cursors.Default; Invalidate(); }
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        if (e.Button == MouseButtons.Left && _p.BrawlhallaId is long pid && _profile.Contains(e.Location)) _onOpenProfile?.Invoke($"/player/{pid}");
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        OverlayTheme.Prepare(e.Graphics);
        var s = OverlayTheme.Scale(this);
        OverlayTheme.DrawCard(e.Graphics, new RectangleF(0, 0, Width, Height), s, TierAccentColors(_p.Tier).Top);
        OpponentCard.Layout(e.Graphics, _p, Content(s), s, Opts, true, out _profile);
    }

    // ---- shared meaning ----
    public static (string? IconUrl, string? LegendName, bool IsCurrentMatch) ResolvePrimaryLegend(ScoutPlayer p)
    {
        if (!string.IsNullOrWhiteSpace(p.CurrentLegendIconUrl))
            return (p.CurrentLegendIconUrl, p.CurrentLegend, true);
        if (!string.IsNullOrWhiteSpace(p.CurrentLegend))
        {
            var hit = p.TopLegends.FirstOrDefault(l => string.Equals(l.Name, p.CurrentLegend, StringComparison.OrdinalIgnoreCase));
            return hit != null ? (hit.IconUrl, hit.Name, true) : (null, p.CurrentLegend, true);
        }
        return p.TopLegends.FirstOrDefault() is { } first ? (first.IconUrl, first.Name, false) : (null, null, false);
    }

    public static (Color Top, Color Bot) TierAccentColors(string? tier)
    {
        var t = (tier ?? "").ToLowerInvariant();
        if (t.Contains("valhallan")) return (Color.FromArgb(222, 170, 255), Color.FromArgb(168, 85, 247));
        if (t.Contains("diamond")) return (Color.FromArgb(158, 148, 255), Color.FromArgb(110, 96, 230));
        if (t.Contains("platinum")) return (Color.FromArgb(92, 186, 255), Color.FromArgb(40, 130, 230));
        if (t.Contains("gold")) return (Color.FromArgb(247, 200, 90), Color.FromArgb(217, 145, 26));
        if (t.Contains("silver")) return (Color.FromArgb(206, 216, 230), Color.FromArgb(148, 163, 184));
        if (t.Contains("bronze")) return (Color.FromArgb(230, 164, 104), Color.FromArgb(166, 98, 46));
        if (t.Contains("tin")) return (Color.FromArgb(140, 196, 140), Color.FromArgb(80, 130, 84));
        return (Color.FromArgb(140, 155, 182), Color.FromArgb(74, 88, 114));
    }

    public static Color GradeColor(string grade) => grade.Trim().ToUpperInvariant() switch
    {
        "S" => Color.FromArgb(255, 204, 82),
        "A" => Color.FromArgb(61, 220, 151),
        "B" => Color.FromArgb(82, 190, 255),
        "C" => Color.FromArgb(255, 160, 84),
        _ => Color.FromArgb(255, 102, 120),
    };
}

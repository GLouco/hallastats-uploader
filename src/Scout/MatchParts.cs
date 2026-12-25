namespace HallaStatsUploader.Scout;

/// <summary>Pieces that the podium wings and the Tactical HUD draw the same way: stat columns, grade, damage, weapon, legend and habits.</summary>
static class MatchParts
{
    /// <summary>Evenly spread stats with hairlines between them. Returns the height.</summary>
    public static float Columns(Graphics g, List<(string Label, string Value, Color Color)> cells, RectangleF r, float s, bool draw)
    {
        var h = 42f * s;
        if (!draw) return h;
        // even columns, unless a label needs more room: then the spare room is shared out instead
        var label = OverlayTheme.F(Face.Semi, OverlayTheme.SizeLabel, s);
        var need = cells.Select((c, i) => OverlayTheme.Width(g, c.Label, label) + (i > 0 ? 15f : 6f) * s).ToList();
        var even = need.Max() <= r.Width / cells.Count;
        var x = r.X;
        var w = 0f;
        for (var i = 0; i < cells.Count; i++, x += w)
        {
            w = even ? r.Width / cells.Count : need[i] + (r.Width - need.Sum()) / cells.Count;
            if (i > 0) OverlayTheme.Line(g, x, r.Y + 4f * s, x, r.Y + h - 4f * s);
            OverlayTheme.Stat(g, cells[i].Label, cells[i].Value, cells[i].Color, new RectangleF(x + (i > 0 ? 11f * s : 0), r.Y, w - (i > 0 ? 13f * s : 4f * s), h), s, 20f);
        }
        return h;
    }

    public static void GradeTile(Graphics g, string grade, int? score, RectangleF r, float s)
    {
        OverlayTheme.FillRoundedSolid(g, r, 8f * s, EsportsCardPanel.GradeColor(grade), Color.Transparent, 0);
        var letter = score == null ? r : new RectangleF(r.X, r.Y + 2f * s, r.Width, 40f * s);
        OverlayTheme.Text(g, grade.Trim().ToUpperInvariant(), OverlayTheme.F(Face.DisplayBold, 40f, s), OverlayTheme.OnAccent, letter, StringAlignment.Center);
        if (score is int sc) OverlayTheme.Text(g, $"{sc}", OverlayTheme.F(Face.DisplayBold, 15f, s), OverlayTheme.OnAccent, new RectangleF(r.X, r.Y + 39f * s, r.Width, 18f * s), StringAlignment.Center);
    }

    public static void DamageBar(Graphics g, int dealt, int taken, RectangleF r, float s)
    {
        var num = OverlayTheme.F(Face.DisplayBold, 16f, s);
        var lbl = OverlayTheme.F(Face.Text, OverlayTheme.SizeSmall, s);
        var w1 = OverlayTheme.Width(g, $"{dealt:N0}", num);
        var w2 = OverlayTheme.Width(g, $"{taken:N0}", num);
        var line = new RectangleF(r.X, r.Y, r.Width, 19f * s);
        OverlayTheme.Text(g, $"{dealt:N0}", num, OverlayTheme.TextPrimary, line);
        OverlayTheme.Text(g, "damage dealt", lbl, OverlayTheme.TextDim, new RectangleF(r.X + w1 + 6f * s, r.Y, r.Width, line.Height));
        OverlayTheme.Text(g, $"{taken:N0}", num, OverlayTheme.TextPrimary, line, StringAlignment.Far);
        OverlayTheme.Text(g, "taken", lbl, OverlayTheme.TextDim, new RectangleF(r.X, r.Y, r.Width - w2 - 6f * s, line.Height), StringAlignment.Far);

        var total = Math.Max(1, dealt + taken);
        var bar = new RectangleF(r.X, r.Y + 22f * s, r.Width, 6f * s);
        var split = Math.Clamp(bar.Width * dealt / total, bar.Height, bar.Width - bar.Height);
        OverlayTheme.FillRoundedSolid(g, new RectangleF(bar.X, bar.Y, split - 1.5f * s, bar.Height), 3f * s, OverlayTheme.AccentGreen, Color.Transparent, 0);
        OverlayTheme.FillRoundedSolid(g, new RectangleF(bar.X + split + 1.5f * s, bar.Y, bar.Width - split - 1.5f * s, bar.Height), 3f * s, OverlayTheme.AccentRed, Color.Transparent, 0);
    }

    public static void WeaponRow(Graphics g, string name, WeaponStat? w, RectangleF r, float s)
    {
        OverlayTheme.DrawIconFit(g, AssetIcons.GetWeaponIcon(name), new RectangleF(r.X, r.Y + 4f * s, 32f * s, 32f * s));
        var x = r.X + 44f * s;
        OverlayTheme.Text(g, "Best weapon", OverlayTheme.F(Face.Semi, OverlayTheme.SizeLabel, s), OverlayTheme.TextDim, new RectangleF(x, r.Y + 2f * s, r.Right - x, 16f * s));
        OverlayTheme.Text(g, name, OverlayTheme.F(Face.Semi, 15f, s), OverlayTheme.TextPrimary, new RectangleF(x, r.Y + 17f * s, r.Right - x, 21f * s));
        if (w == null) return;
        var parts = new List<string> { $"{w.EffectiveDamage:N0} dmg" };
        if (w.EffectiveAccuracyPct is double a) parts.Add($"{a:0}% acc");
        if (w.Kos > 0) parts.Add($"{w.Kos} KO{(w.Kos == 1 ? "" : "s")}");
        var nameW = OverlayTheme.Width(g, name, OverlayTheme.F(Face.Semi, 15f, s));
        OverlayTheme.Text(g, string.Join("   ", parts), OverlayTheme.F(Face.Text, OverlayTheme.SizeSmall, s), OverlayTheme.TextMuted, new RectangleF(x + nameW + 12f * s, r.Y + 17f * s, r.Right - x - nameW - 12f * s, 21f * s), StringAlignment.Far);
    }

    public static void PlayedRow(Graphics g, ScoutLegend l, RectangleF r, float s)
    {
        OverlayTheme.DrawLegendAvatar(g, l.IconUrl, l.Name, new RectangleF(r.X, r.Y, 40f * s, 40f * s), 6f * s, OverlayTheme.HairlineRim, 1f, s);
        var x = r.X + 52f * s;
        var wep = OverlayTheme.DrawWeapons(g, l.Name, r.Right, r.Y + r.Height / 2f, 26f * s, s);
        var right = r.Right - wep - 8f * s;
        var stats = new List<string>();
        if (l.Elo is int e and > 0) stats.Add($"{e:N0}");
        if (l.Winrate is double wr) stats.Add($"{wr:0.0}%");
        if (l.Level is int lv and > 0) stats.Add($"Lv {lv}");
        OverlayTheme.Text(g, l.Name, OverlayTheme.F(Face.Semi, 15f, s), OverlayTheme.TextPrimary, new RectangleF(x, r.Y + 1f * s, right - x, 20f * s));
        OverlayTheme.Text(g, stats.Count > 0 ? string.Join("   ", stats) : "Played this match", OverlayTheme.F(Face.Text, OverlayTheme.SizeSmall, s), OverlayTheme.TextMuted, new RectangleF(x, r.Y + 21f * s, right - x, 17f * s));
    }

    public static float Habits(Graphics g, string? title, IEnumerable<string> habits, int max, RectangleF r, float s, bool draw)
    {
        var rows = habits.Where(h => !string.IsNullOrWhiteSpace(h)).Take(max).ToList();
        if (rows.Count == 0) return 0;
        var y = r.Y + 12f * s;
        if (title != null)
        {
            if (draw) OverlayTheme.Text(g, title, OverlayTheme.F(Face.Semi, OverlayTheme.SizeLabel, s), OverlayTheme.TextDim, new RectangleF(r.X, y, r.Width, 16f * s));
            y += 18f * s;
        }
        foreach (var h in rows)
        {
            if (draw) OverlayTheme.HabitRow(g, h, new RectangleF(r.X, y, r.Width, 22f * s), s);
            y += 22f * s;
        }
        return y - r.Y;
    }
}

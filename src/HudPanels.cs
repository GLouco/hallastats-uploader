using System.Drawing.Drawing2D;
using HallaStatsUploader.Scout;

namespace HallaStatsUploader;

/// <summary>What the tabs of the Tactical HUD are made of. All of it is painted, scales with the monitor and reflows with the window.</summary>
sealed partial class TacticalHudForm
{
    /// <summary>You against them in one line: your rank and Elo, and how far apart the two of you are.</summary>
    sealed class MatchupBar : BufferedPanel
    {
        string _name = "";
        int _elo;
        List<ScoutPlayer> _opponents = [];

        public MatchupBar() => BackColor = OverlayTheme.BgWindow;

        public void Set(string name, int elo, List<ScoutPlayer> opponents)
        {
            (_name, _elo, _opponents) = (name, elo, opponents);
            Invalidate();
        }

        static string TierFromElo(int elo) => elo switch
        {
            >= 2000 => "Diamond", >= 1680 => "Platinum", >= 1390 => "Gold", >= 1130 => "Silver", >= 910 => "Bronze", _ => "Tin",
        };

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            OverlayTheme.Prepare(g);
            var s = OverlayTheme.Scale(this);
            var r = new RectangleF(0.5f, 0.5f, Width - 1, Height - 10 * s);
            OverlayTheme.FillRoundedSolid(g, r, OverlayTheme.RadiusControl * s, OverlayTheme.BgInset, OverlayTheme.HairlineDivider);

            var x = 12f * s;
            OverlayTheme.DrawIconFit(g, AssetIcons.GetTierIcon(TierFromElo(_elo)), new RectangleF(x, r.Y + 5f * s, 17f * s, r.Height - 10f * s));
            x += 25f * s;
            var f = OverlayTheme.F(Face.Semi, OverlayTheme.SizeBody, s);
            var num = OverlayTheme.F(Face.DisplayBold, 16f, s);
            var nameW = Math.Min(OverlayTheme.Width(g, _name, f), 180f * s);
            OverlayTheme.Text(g, _name, f, OverlayTheme.AccentCyan, new RectangleF(x, r.Y, nameW + 1, r.Height));
            OverlayTheme.Text(g, $"{_elo:N0}", num, OverlayTheme.TextPrimary, new RectangleF(x + nameW + 9f * s, r.Y, 70f * s, r.Height));

            var withElo = _opponents.Where(p => p.Elo is int).ToList();
            if (withElo.Count == 0) return;
            var avg = (int)Math.Round(withElo.Average(p => p.Elo!.Value));
            var diff = _elo - avg;
            var them = _opponents.Count > 1 ? "their average" : OpponentCard.DisplayName(withElo[0]);
            var text = diff == 0 ? $"Same Elo as {them}" : $"{Math.Abs(diff):N0} Elo {(diff > 0 ? "above" : "below")} {them}";
            var left = x + nameW + 80f * s;
            OverlayTheme.Text(g, text, OverlayTheme.F(Face.Text, OverlayTheme.SizeBody, s), OverlayTheme.TextMuted, new RectangleF(left, r.Y, r.Right - 12f * s - left, r.Height), StringAlignment.Far);
        }
    }

    /// <summary>A card that says why there is nothing to see yet and what to do about it.</summary>
    sealed class EmptyState : Control, IReflow
    {
        readonly string _title, _text, _keyText;
        readonly string? _keys;
        readonly System.Windows.Forms.Timer? _tick;

        public EmptyState(string title, string text, string? keys = null, string keyText = "", bool busy = false)
        {
            (_title, _text, _keys, _keyText) = (title, text, string.IsNullOrWhiteSpace(keys) ? null : keys, keyText);
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = OverlayTheme.BgWindow;
            AccessibleName = $"{title}. {text}";
            if (!busy) return;
            _tick = new System.Windows.Forms.Timer { Interval = 40, Enabled = true };
            _tick.Tick += (_, _) => { if (Visible) Invalidate(Rectangle.Ceiling(BusyBar)); };
        }

        float S => OverlayTheme.Scale(this);
        float TextH(Graphics g) => OverlayTheme.ParagraphHeight(g, _text, OverlayTheme.F(Face.Text, OverlayTheme.SizeBody, S), Width - 40f * S);
        RectangleF BusyBar => new(20f * S, Height - 22f * S, Width - 40f * S, 3f * S);

        public void ReflowWidth(int newWidth)
        {
            Width = newWidth;
            Height = (int)Math.Ceiling(TextH(OverlayTheme.MeasureGraphics) + (66f + (_keys != null ? 34f : 0) + (_tick != null ? 24f : 0)) * S);
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            OverlayTheme.Prepare(g);
            var s = S;
            OverlayTheme.DrawCard(g, new RectangleF(0, 0, Width, Height), s);
            OverlayTheme.Text(g, _title, OverlayTheme.F(Face.Semi, 16f, s), OverlayTheme.TextPrimary, new RectangleF(20f * s, 16f * s, Width - 40f * s, 22f * s));
            var h = TextH(g);
            OverlayTheme.Paragraph(g, _text, OverlayTheme.F(Face.Text, OverlayTheme.SizeBody, s), OverlayTheme.TextMuted, new RectangleF(20f * s, 44f * s, Width - 40f * s, h + 2));
            if (_keys != null) OverlayTheme.DrawKeycapHint(g, _keys, _keyText, 20f * s, 44f * s + h + 24f * s, s);
            if (_tick != null) OverlayTheme.Sweep(g, BusyBar);
        }

        protected override void Dispose(bool disposing) { if (disposing) _tick?.Dispose(); base.Dispose(disposing); }
    }

    /// <summary>Session at a glance: record, Elo, average grade and form.</summary>
    sealed class SessionSummary : BufferedPanel
    {
        SessionResult? _x;

        public SessionSummary() => BackColor = OverlayTheme.BgWindow;

        public void Set(SessionResult? x)
        {
            _x = x;
            AccessibleName = x == null ? "Session" : $"Session: {x.SessionWins} wins, {x.SessionLosses} losses";
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            OverlayTheme.Prepare(g);
            var s = OverlayTheme.Scale(this);
            var card = new RectangleF(0, 0, Width, Height - 10f * s);
            OverlayTheme.DrawCard(g, card, s);
            var x = _x ?? new SessionResult();
            var games = x.SessionWins + x.SessionLosses;
            var w = (Width - 20f * s) / 4f;
            RectangleF Cell(int i) => new(18f * s + i * w, 12f * s, w - 16f * s, card.Height - 24f * s);
            for (var i = 1; i < 4; i++) OverlayTheme.Line(g, 8f * s + i * w, 14f * s, 8f * s + i * w, card.Height - 14f * s);

            var big = OverlayTheme.F(Face.DisplayBold, 25f, s);
            var small = OverlayTheme.F(Face.Text, OverlayTheme.SizeSmall, s);
            void Label(RectangleF c, string t) => OverlayTheme.Text(g, t, OverlayTheme.F(Face.Semi, OverlayTheme.SizeLabel, s), OverlayTheme.TextDim, new RectangleF(c.X, c.Y - 1f * s, c.Width, 15f * s));
            void Sub(RectangleF c, string t) => OverlayTheme.Text(g, t, small, OverlayTheme.TextMuted, new RectangleF(c.X, c.Bottom - 16f * s, c.Width, 17f * s));
            RectangleF Mid(RectangleF c) => new(c.X, c.Y + 14f * s, c.Width, 31f * s);

            var c0 = Cell(0);
            Label(c0, "Record");
            var win = $"{x.SessionWins}";
            var ww = OverlayTheme.Width(g, win, big);
            var dash = OverlayTheme.Width(g, "–", big);
            OverlayTheme.Text(g, win, big, games == 0 ? OverlayTheme.TextMuted : OverlayTheme.AccentGreen, Mid(c0));
            OverlayTheme.Text(g, "–", big, OverlayTheme.TextDim, new RectangleF(c0.X + ww + 6f * s, Mid(c0).Y, dash + 4f * s, Mid(c0).Height));
            OverlayTheme.Text(g, $"{x.SessionLosses}", big, games == 0 ? OverlayTheme.TextMuted : OverlayTheme.AccentRed, new RectangleF(c0.X + ww + dash + 12f * s, Mid(c0).Y, 60f * s, Mid(c0).Height));
            Sub(c0, games == 0 ? "No matches yet" : $"{100.0 * x.SessionWins / games:0}% wins");

            var c1 = Cell(1);
            Label(c1, "Elo");
            if (x.Elo is int elo)
            {
                OverlayTheme.DrawIconFit(g, AssetIcons.GetTierIcon(x.Tier), new RectangleF(c1.X, Mid(c1).Y + 1f * s, 22f * s, 29f * s));
                OverlayTheme.Text(g, $"{elo:N0}", big, OverlayTheme.TextPrimary, new RectangleF(c1.X + 30f * s, Mid(c1).Y, c1.Width - 30f * s, Mid(c1).Height));
                Sub(c1, x.PeakElo is int pk and > 0 ? $"Peak {pk:N0}" : x.Tier ?? "");
            }
            else
            {
                OverlayTheme.Text(g, "–", big, OverlayTheme.TextMuted, Mid(c1));
                Sub(c1, "Unranked");
            }

            var c2 = Cell(2);
            Label(c2, "Average grade");
            var graded = x.RecentMatches.Count(m => !string.IsNullOrWhiteSpace(m.Grade));
            if (!string.IsNullOrWhiteSpace(x.AvgGrade))
            {
                Grade(g, x.AvgGrade!, new RectangleF(c2.X, Mid(c2).Y + 2f * s, 27f * s, 27f * s), 20f, s);
                if (x.AvgScore is int sc) OverlayTheme.Text(g, $"{sc}", big, OverlayTheme.TextPrimary, new RectangleF(c2.X + 36f * s, Mid(c2).Y, c2.Width - 36f * s, Mid(c2).Height));
                Sub(c2, graded == 1 ? "1 match graded" : $"{graded} matches graded");
            }
            else
            {
                OverlayTheme.Text(g, "–", big, OverlayTheme.TextMuted, Mid(c2));
                Sub(c2, "Nothing graded yet");
            }

            var c3 = Cell(3);
            Label(c3, "Form");
            var last = x.RecentMatches.Take(6).Reverse().ToList();
            var sq = Math.Min(17f * s, (c3.Width - 4f * s * 5) / 6f);
            for (var i = 0; i < last.Count; i++)
            {
                var r = new RectangleF(c3.X + i * (sq + 4f * s), Mid(c3).Y + 7f * s, sq, sq);
                var col = last[i].Won == null ? OverlayTheme.TextDim : OverlayTheme.ResultColor(last[i].Won);
                OverlayTheme.FillRoundedSolid(g, r, 3f * s, Color.FromArgb(i == last.Count - 1 ? 255 : 60, col), Color.Transparent, 0);
                OverlayTheme.Text(g, last[i].Won switch { true => "W", false => "L", null => "·" }, OverlayTheme.F(Face.DisplayBold, 12f, s), i == last.Count - 1 ? OverlayTheme.OnAccent : col, r, StringAlignment.Center);
            }
            if (last.Count == 0) OverlayTheme.Text(g, "–", big, OverlayTheme.TextMuted, Mid(c3));
            Sub(c3, x.Streak switch { >= 2 => $"{x.Streak} wins in a row", <= -3 => $"{-x.Streak} losses in a row, take a break", -2 => "2 losses in a row", 1 => "Won the last one", -1 => "Lost the last one", _ => "Fresh start" });
        }
    }

    static void Grade(Graphics g, string grade, RectangleF r, float px, float s)
    {
        OverlayTheme.FillRoundedSolid(g, r, 5f * s, EsportsCardPanel.GradeColor(grade), Color.Transparent, 0);
        OverlayTheme.Text(g, grade.Trim().ToUpperInvariant(), OverlayTheme.F(Face.DisplayBold, px, s), OverlayTheme.OnAccent, new RectangleF(r.X, r.Y + 0.5f * s, r.Width, r.Height), StringAlignment.Center);
    }

    /// <summary>One match of the session. Opens its page.</summary>
    sealed class MatchRow : Control, IReflow
    {
        readonly SessionMatchItem _m;
        readonly Action _open;
        bool _hover;

        public MatchRow(SessionMatchItem m, Action onClick)
        {
            (_m, _open) = (m, onClick);
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            BackColor = OverlayTheme.BgWindow;
            Cursor = Cursors.Hand;
            TabStop = true;
            AccessibleRole = AccessibleRole.PushButton;
            AccessibleName = $"{Result}: {m.Legend} against {m.OpponentName}";
            Click += (_, _) => onClick();
        }

        string Result => _m.Won switch { true => "Win", false => "Loss", null => "Match" };

        public void ReflowWidth(int newWidth) => Size = new Size(newWidth, (int)Math.Round(50 * OverlayTheme.Scale(this)));

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _hover = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hover = false; Invalidate(); }
        protected override void OnKeyDown(KeyEventArgs e) { base.OnKeyDown(e); if (e.KeyCode is Keys.Enter or Keys.Space) { e.Handled = true; _open(); } }
        protected override void OnGotFocus(EventArgs e)
        {
            base.OnGotFocus(e);
            for (var p = Parent; p != null; p = p.Parent) if (p is DarkScrollPanel d) { d.Reveal(this); break; }
            Invalidate();
        }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            OverlayTheme.Prepare(g);
            var s = OverlayTheme.Scale(this);
            var col = _m.Won == null ? OverlayTheme.TextDim : OverlayTheme.ResultColor(_m.Won);
            OverlayTheme.DrawCard(g, new RectangleF(0, 0, Width, Height), s, col, _hover || (Focused && ShowFocusCues));

            var pic = new RectangleF(14f * s, (Height - 34f * s) / 2f, 34f * s, 34f * s);
            OverlayTheme.DrawLegendAvatar(g, PortraitCache.KnownUrlFor(_m.Legend), _m.Legend, pic, 5f * s, OverlayTheme.HairlineRim, 1f, s);

            // right side: when, then the grade
            var agoR = new RectangleF(Width - 102f * s, 0, 88f * s, Height);
            OverlayTheme.Text(g, FormatAgo(_m.PlayedAt), OverlayTheme.F(Face.Text, OverlayTheme.SizeSmall, s), OverlayTheme.TextDim, agoR, StringAlignment.Far);
            var gx = Width - 196f * s;
            if (!string.IsNullOrWhiteSpace(_m.Grade))
            {
                Grade(g, _m.Grade!, new RectangleF(gx, (Height - 26f * s) / 2f, 26f * s, 26f * s), 19f, s);
                if (_m.Score is int sc) OverlayTheme.Text(g, $"{sc}", OverlayTheme.F(Face.DisplayBold, 17f, s), OverlayTheme.TextPrimary, new RectangleF(gx + 34f * s, 0, 48f * s, Height));
            }
            else OverlayTheme.Text(g, "Analysing", OverlayTheme.F(Face.Text, OverlayTheme.SizeSmall, s), OverlayTheme.TextDim, new RectangleF(gx, 0, 84f * s, Height));

            var x = pic.Right + 12f * s;
            var res = OverlayTheme.F(Face.DisplayBold, 16f, s);
            OverlayTheme.Text(g, Result, res, col, new RectangleF(x, 0, 44f * s, Height));
            x += 50f * s;
            var w = gx - 14f * s - x;
            OverlayTheme.Text(g, _m.OpponentName ?? "Opponent", OverlayTheme.F(Face.Semi, OverlayTheme.SizeBody, s), OverlayTheme.TextPrimary, new RectangleF(x, Height / 2f - 18f * s, w, 19f * s));
            OverlayTheme.Text(g, string.IsNullOrWhiteSpace(_m.Legend) ? "Unknown legend" : $"You played {_m.Legend}", OverlayTheme.F(Face.Text, OverlayTheme.SizeSmall, s), OverlayTheme.TextDim, new RectangleF(x, Height / 2f, w, 17f * s));
        }
    }

    // ---- combos ----
    /// <summary>The combo tools as three large buttons: the codex over the game first, then the queue and the full page.</summary>
    sealed class ComboPanel : Control, IReflow
    {
        readonly ActionCard _codex, _queue, _full;

        public ComboPanel(Func<string> codexKey, Action openCodex, Action openQueue, Action openFull)
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = OverlayTheme.BgWindow;
            _codex = new ActionCard("Combo codex", "2v2 team combos for both your legends, in a small window over the game.", ["fists", "spear", "hammer", "scythe"], codexKey, true);
            _queue = new ActionCard("Live ranked queue", "Who is playing ranked right now.", [], null, false);
            _full = new ActionCard("Full codex ↗", "Every combo with video, in the main window.", [], null, false);
            _codex.Click += (_, _) => openCodex();
            _queue.Click += (_, _) => openQueue();
            _full.Click += (_, _) => openFull();
            Controls.AddRange([_codex, _queue, _full]);
        }

        public void ReflowWidth(int newWidth)
        {
            var s = OverlayTheme.Scale(this);
            int P(float v) => (int)Math.Round(v * s);
            var half = (newWidth - P(10)) / 2;
            _codex.SetBounds(0, 0, newWidth, P(96));
            _queue.SetBounds(0, P(106), half, P(78));
            _full.SetBounds(newWidth - half, P(106), half, P(78));
            Size = new Size(newWidth, P(184));
        }
    }

    sealed class ActionCard : Button
    {
        readonly string _text;
        readonly string[] _weapons;
        readonly Func<string>? _key;
        readonly bool _lead;
        bool _hover;

        public ActionCard(string title, string text, string[] weapons, Func<string>? key, bool lead)
        {
            (Text, _text, _weapons, _key, _lead) = (title, text, weapons, key, lead);
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Opaque, false);
            FlatStyle = FlatStyle.Flat;
            BackColor = OverlayTheme.BgWindow;
            Cursor = Cursors.Hand;
            UseMnemonic = false;
            AccessibleDescription = text;
        }

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _hover = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hover = false; Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            OverlayTheme.Prepare(g);
            var s = OverlayTheme.Scale(this);
            OverlayTheme.DrawCard(g, new RectangleF(0, 0, Width, Height), s, _lead ? OverlayTheme.AccentCyan : null, _hover);
            var left = 20f * s;
            var right = Width - 20f * s;
            if (_weapons.Length > 0)
            {
                var size = 34f * s;
                var x = right - _weapons.Length * (size + 6f * s) + 6f * s;
                right = x - 20f * s;
                foreach (var w in _weapons)
                {
                    OverlayTheme.DrawIconFit(g, AssetIcons.GetWeaponIcon(w), new RectangleF(x, (Height - size) / 2f, size, size));
                    x += size + 6f * s;
                }
            }
            var title = OverlayTheme.F(Face.Semi, _lead ? 17f : 15f, s);
            var body = OverlayTheme.F(Face.Text, OverlayTheme.SizeBody, s);
            var h = Math.Min(OverlayTheme.ParagraphHeight(g, _text, body, right - left), 36f * s);
            var y = (Height - 27f * s - h) / 2f;
            OverlayTheme.Text(g, Text, title, _hover ? OverlayTheme.AccentCyan : OverlayTheme.TextPrimary, new RectangleF(left, y, right - left, 24f * s));
            if (_key?.Invoke() is { Length: > 0 } key) OverlayTheme.DrawKeys(g, key, left + OverlayTheme.Width(g, Text, title) + 12f * s, y + 12.5f * s, 18f, s);
            OverlayTheme.Paragraph(g, _text, body, OverlayTheme.TextMuted, new RectangleF(left, y + 27f * s, right - left, h + 2));
            if (Focused && ShowFocusCues) RoundedButton.Focus(g, new RectangleF(0, 0, Width, Height), OverlayTheme.RadiusCard * s, s);
        }
    }

    // ---- last match ----
    /// <summary>
    /// Everything about the last match: switch between the players, then result and grade, numbers, weapons, dodges and habits of the chosen one.
    /// </summary>
    internal sealed class LastMatchBreakdownPanel : Control, IReflow
    {
        readonly RecapResult _r;
        readonly List<RecapPlayer> _players;
        readonly Action? _onHeightChanged;
        readonly List<RectangleF> _tiles = new();
        int _selectedIdx;
        int _hoverIdx = -1;

        public int SelectedPlayerIndex => _selectedIdx;

        public LastMatchBreakdownPanel(RecapResult recap, int width, Action? onHeightChanged = null)
        {
            _r = recap;
            _onHeightChanged = onHeightChanged;
            _players = BuildPlayerList(recap);
            _selectedIdx = Math.Max(0, _players.FindIndex(p => p.SelfFlag));

            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            TabStop = _players.Count > 1;
            BackColor = OverlayTheme.BgWindow;
            ReflowWidth(width);

            var allUrls = _players.Select(p => p.LegendIconUrl).Append(recap.LegendIconUrl).Append(recap.OpponentLegendIconUrl);
            _ = PortraitCache.PrefetchUrlsAsync(allUrls, () =>
            {
                if (!IsDisposed && IsHandleCreated)
                    try { BeginInvoke(Invalidate); } catch { }
            });
        }

        static List<RecapPlayer> BuildPlayerList(RecapResult r)
        {
            if (r.Players.Count > 0)
            {
                // Keep self first, then teammates, then opponents
                var self = r.Players.FirstOrDefault(p => p.SelfFlag);
                var selfTeam = self?.Team;
                return r.Players
                    .OrderBy(p => p.SelfFlag ? 0 : (p.IsTeammate || (selfTeam != null && p.Team == selfTeam)) ? 1 : 2)
                    .ThenBy(p => p.Slot ?? 99)
                    .ToList();
            }

            return
            [
                new RecapPlayer
                {
                    Name = "You",
                    IsSelf = true,
                    Won = r.Won,
                    Legend = r.Legend,
                    LegendIconUrl = r.LegendIconUrl,
                    Score = r.Score,
                    Grade = r.Grade,
                    Badges = r.Badges,
                    Stats = r.Stats,
                    WeaponBreakdown = r.WeaponBreakdown,
                    BestWeapon = r.BestWeapon,
                    DodgeDirections = r.DodgeDirections,
                    TopHabits = r.TopHabits,
                },
            ];
        }

        RecapPlayer ActivePlayer => _players[Math.Clamp(_selectedIdx, 0, _players.Count - 1)];

        bool IsAllied(RecapPlayer p)
        {
            if (p.SelfFlag || p.IsTeammate) return true;
            var self = _players.FirstOrDefault(x => x.SelfFlag);
            return self?.Team != null && p.Team != null && p.Team == self.Team;
        }

        public void SelectPlayer(int idx)
        {
            if (idx < 0 || idx >= _players.Count || idx == _selectedIdx) return;
            _selectedIdx = idx;
            ReflowWidth(Width);
            _onHeightChanged?.Invoke();
        }

        public void ReflowWidth(int newWidth)
        {
            Width = newWidth;
            Height = (int)Math.Ceiling(Draw(OverlayTheme.MeasureGraphics, OverlayTheme.Scale(this), false));
            Invalidate();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            var hit = _tiles.FindIndex(t => t.Contains(e.Location));
            if (hit == _hoverIdx) return;
            _hoverIdx = hit;
            Cursor = hit >= 0 ? Cursors.Hand : Cursors.Default;
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (_hoverIdx != -1) { _hoverIdx = -1; Cursor = Cursors.Default; Invalidate(); }
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            if (e.Button == MouseButtons.Left) SelectPlayer(_tiles.FindIndex(t => t.Contains(e.Location)));
        }

        protected override bool IsInputKey(Keys k) => k is Keys.Left or Keys.Right || base.IsInputKey(k);
        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Right) SelectPlayer(_selectedIdx + 1);
            else if (e.KeyCode == Keys.Left) SelectPlayer(_selectedIdx - 1);
        }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            OverlayTheme.Prepare(e.Graphics);
            Draw(e.Graphics, OverlayTheme.Scale(this), true);
        }

        /// <summary>One pass for both measuring and painting, so the height always fits the content.</summary>
        float Draw(Graphics g, float s, bool draw)
        {
            var p = ActivePlayer;
            var won = p.Won ?? (IsAllied(p) ? _r.Won : (_r.Won.HasValue ? !_r.Won.Value : (bool?)null));
            var y = 0f;

            if (_players.Count > 1)
            {
                if (draw) DrawPlayers(g, s);
                y += 56f * s;
            }

            var left = 18f * s;
            var right = Width - 18f * s;
            var innerW = right - left;
            if (draw) OverlayTheme.DrawCard(g, new RectangleF(0, y, Width, Height - y), s, won == null ? OverlayTheme.AccentCyan : OverlayTheme.ResultColor(won));
            y += 16f * s;

            // result, opponent, map; grade on the right
            if (draw)
            {
                OverlayTheme.DrawLegendAvatar(g, p.LegendIconUrl, p.Legend ?? p.Name, new RectangleF(left, y, 60f * s, 60f * s), 8f * s, OverlayTheme.HairlineRim, 1f, s);
                var x = left + 74f * s;
                var stop = right;
                if (!string.IsNullOrWhiteSpace(p.Grade))
                {
                    MatchParts.GradeTile(g, p.Grade!, p.Score, new RectangleF(right - 58f * s, y, 58f * s, 60f * s), s);
                    stop -= 72f * s;
                }
                var title = p.SelfFlag
                    ? won switch { true => "VICTORY", false => "DEFEAT", null => "MATCH OVER" }
                    : string.IsNullOrWhiteSpace(p.Name) ? "Player" : p.Name;
                var col = won == null ? OverlayTheme.TextPrimary : OverlayTheme.ResultColor(won);
                OverlayTheme.Text(g, title, p.SelfFlag ? OverlayTheme.F(Face.DisplayBold, 28f, s) : OverlayTheme.F(Face.Semi, 20f, s), col, new RectangleF(x, y - 2f * s, stop - x, 32f * s));
                string line;
                if (p.SelfFlag)
                {
                    var vs = string.IsNullOrWhiteSpace(_r.OpponentName) ? "" : $"against {_r.OpponentName}{(string.IsNullOrWhiteSpace(_r.OpponentLegend) ? "" : $" ({_r.OpponentLegend})")}";
                    line = $"{p.Legend} {vs}".Trim();
                }
                else line = $"{(IsAllied(p) ? "Teammate" : "Opponent")}{(string.IsNullOrWhiteSpace(p.Legend) ? "" : $", {p.Legend}")}{(won == null ? "" : won == true ? ", won" : ", lost")}";
                OverlayTheme.Text(g, line, OverlayTheme.F(Face.Semi, OverlayTheme.SizeBody, s), OverlayTheme.TextPrimary, new RectangleF(x, y + 28f * s, stop - x, 18f * s));
                var sub = string.Join(", ", new[] { _r.Mode, _r.Map }.Where(t => !string.IsNullOrWhiteSpace(t)));
                OverlayTheme.Text(g, sub, OverlayTheme.F(Face.Text, OverlayTheme.SizeSmall, s), OverlayTheme.TextDim, new RectangleF(x, y + 45f * s, stop - x, 17f * s));
            }
            y += 60f * s;

            if (p.Badges.Any(b => !string.IsNullOrWhiteSpace(b)))
            {
                y += 12f * s;
                if (draw)
                {
                    var x = left;
                    foreach (var b in p.Badges.Where(b => !string.IsNullOrWhiteSpace(b)).Take(6))
                    {
                        if (x + OverlayTheme.TagWidth(g, b, s) > right) break;
                        x = OverlayTheme.Tag(g, b, x, y, 21f * s, OverlayTheme.AccentCyan, s) + 6f * s;
                    }
                }
                y += 21f * s;
            }

            if (p.Stats is { } st)
            {
                var cells = new List<(string, string, Color)>();
                if (st.Kos != null || st.Falls != null) cells.Add(("KOs – Falls", $"{st.Kos ?? 0} – {st.Falls ?? 0}", OverlayTheme.TextPrimary));
                if (st.Accuracy is double acc) cells.Add(("Accuracy", $"{acc:0.0}%", acc >= 42 ? OverlayTheme.AccentGreen : OverlayTheme.TextPrimary));
                if (st.NeutralWinPct is double nw) cells.Add(("Neutral won", $"{nw:0.0}%", nw >= 52 ? OverlayTheme.AccentGreen : nw >= 45 ? OverlayTheme.TextPrimary : OverlayTheme.AccentRed));
                if (st.DmgPerOpening is double dpo) cells.Add(("Damage per opening", $"{dpo:0.0}", OverlayTheme.TextPrimary));
                var bar = st.DamageDealt is int && st.DamageTaken is int;
                if (!bar && st.DamageDealt is int d1) cells.Add(("Damage dealt", $"{d1:N0}", OverlayTheme.TextPrimary));
                if (!bar && st.DamageTaken is int d2) cells.Add(("Damage taken", $"{d2:N0}", OverlayTheme.TextPrimary));
                if (cells.Count > 0)
                {
                    y += 16f * s;
                    y += MatchParts.Columns(g, cells, new RectangleF(left, y, innerW, 0), s, draw);
                }
                if (bar)
                {
                    y += 12f * s;
                    if (draw) MatchParts.DamageBar(g, st.DamageDealt!.Value, st.DamageTaken!.Value, new RectangleF(left, y, innerW, 28f * s), s);
                    y += 28f * s;
                }
            }

            var hasWeapons = p.WeaponBreakdown.Count > 0 || !string.IsNullOrWhiteSpace(p.BestWeapon);
            var hasDodge = p.DodgeDirections != null && p.DodgeDirections.HasAnyData();
            if (hasWeapons || hasDodge)
            {
                y += 16f * s;
                const float h = 170f;
                var half = (innerW - 12f * s) / 2f;
                if (draw)
                {
                    DrawWeapons(g, p, new RectangleF(left, y, half, h * s), s);
                    DrawDodges(g, p.DodgeDirections, new RectangleF(left + half + 12f * s, y, half, h * s), s);
                }
                y += h * s;
            }

            y += MatchParts.Habits(g, p.SelfFlag ? "Your habits" : "Their habits", p.TopHabits, 3, new RectangleF(left, y, innerW, 0), s, draw);
            return y + 16f * s;
        }

        void DrawPlayers(Graphics g, float s)
        {
            _tiles.Clear();
            var gap = 6f * s;
            var w = (Width - gap * (_players.Count - 1)) / _players.Count;
            for (var i = 0; i < _players.Count; i++)
            {
                var p = _players[i];
                var r = new RectangleF(i * (w + gap), 0, w, 46f * s);
                _tiles.Add(r);
                var on = i == _selectedIdx;
                var team = IsAllied(p) ? OverlayTheme.AccentCyan : OverlayTheme.AccentRed;
                OverlayTheme.FillRoundedSolid(g, new RectangleF(r.X + 0.75f, r.Y + 0.75f, r.Width - 1.5f, r.Height - 1.5f), OverlayTheme.RadiusControl * s,
                    on ? OverlayTheme.BgRaised : i == _hoverIdx ? OverlayTheme.BgCardTop : OverlayTheme.BgCardBot, on ? team : OverlayTheme.HairlineDivider, on ? 1.5f * s : 1f);
                OverlayTheme.DrawLegendAvatar(g, p.LegendIconUrl, p.Legend ?? p.Name, new RectangleF(r.X + 8f * s, r.Y + 8f * s, 30f * s, 30f * s), 4f * s, OverlayTheme.HairlineRim, 1f, s);
                var x = r.X + 46f * s;
                var stop = r.Right - 8f * s;
                if (!string.IsNullOrWhiteSpace(p.Grade))
                {
                    Grade(g, p.Grade!, new RectangleF(stop - 20f * s, r.Y + 13f * s, 20f * s, 20f * s), 15f, s);
                    stop -= 26f * s;
                }
                OverlayTheme.Text(g, p.SelfFlag ? "You" : IsAllied(p) ? "Teammate" : "Opponent", OverlayTheme.F(Face.Semi, OverlayTheme.SizeLabel, s), team, new RectangleF(x, r.Y + 6f * s, stop - x, 16f * s));
                OverlayTheme.Text(g, string.IsNullOrWhiteSpace(p.Name) || p.SelfFlag ? p.Legend ?? p.Name : p.Name, OverlayTheme.F(Face.Semi, OverlayTheme.SizeSmall, s), on ? OverlayTheme.TextPrimary : OverlayTheme.TextMuted, new RectangleF(x, r.Y + 22f * s, stop - x, 17f * s));
                if (on && Focused && ShowFocusCues) RoundedButton.Focus(g, r, OverlayTheme.RadiusControl * s, s);
            }
        }

        static void Section(Graphics g, RectangleF r, string title, float s)
        {
            OverlayTheme.FillRoundedSolid(g, new RectangleF(r.X + 0.5f, r.Y + 0.5f, r.Width - 1, r.Height - 1), OverlayTheme.RadiusControl * s, Color.FromArgb(120, OverlayTheme.BgInset), OverlayTheme.HairlineDivider);
            OverlayTheme.Text(g, title, OverlayTheme.F(Face.Semi, OverlayTheme.SizeSmall, s), OverlayTheme.TextMuted, new RectangleF(r.X + 14f * s, r.Y + 9f * s, r.Width - 28f * s, 18f * s));
        }

        static void DrawWeapons(Graphics g, RecapPlayer p, RectangleF r, float s)
        {
            Section(g, r, "Weapons", s);
            var x0 = r.X + 14f * s;
            var xr = r.Right - 14f * s;
            var w = xr - x0;
            var ordered = p.WeaponBreakdown.OrderByDescending(wp => wp.IsBest).ThenByDescending(wp => wp.EffectiveDamage).ToList();
            var main = ordered.Where(wp => !wp.DisplayName.Equals("Unarmed", StringComparison.OrdinalIgnoreCase)).Take(2).ToList();
            if (main.Count < 2) main = ordered.Take(2).ToList();
            var best = !string.IsNullOrWhiteSpace(p.BestWeapon) ? p.BestWeapon! : main.FirstOrDefault(wp => wp.EffectiveDamage > 0)?.DisplayName;

            var y = r.Y + 36f * s;
            if (main.Count == 0)
            {
                OverlayTheme.Text(g, string.IsNullOrWhiteSpace(best) ? "No weapon stats for this match" : $"Best weapon: {best}", OverlayTheme.F(Face.Text, OverlayTheme.SizeBody, s), OverlayTheme.TextMuted, new RectangleF(x0, y, w, 20f * s));
                return;
            }

            var max = Math.Max(1, main.Max(wp => wp.EffectiveDamage));
            var small = OverlayTheme.F(Face.Text, OverlayTheme.SizeSmall, s);
            foreach (var wp in main)
            {
                var dmg = wp.EffectiveDamage;
                var isBest = dmg > 0 && (wp.IsBest || string.Equals(wp.DisplayName, best, StringComparison.OrdinalIgnoreCase));
                var icon = 30f * s;
                OverlayTheme.DrawIconFit(g, AssetIcons.GetWeaponIcon(wp.DisplayName), new RectangleF(x0, y + 2f * s, icon, icon));
                var x = x0 + icon + 10f * s;
                var num = OverlayTheme.F(Face.DisplayBold, 17f, s);
                var dw = OverlayTheme.Width(g, $"{dmg:N0}", num);
                var unit = OverlayTheme.Width(g, "dmg", small);
                OverlayTheme.Text(g, "dmg", small, OverlayTheme.TextDim, new RectangleF(xr - unit, y, unit + 1, 19f * s));
                OverlayTheme.Text(g, $"{dmg:N0}", num, dmg == 0 ? OverlayTheme.TextDim : OverlayTheme.TextPrimary, new RectangleF(xr - unit - 4f * s - dw, y - 1f * s, dw + 1, 19f * s));

                var nameF = OverlayTheme.F(Face.Semi, OverlayTheme.SizeBody, s);
                var stop = xr - unit - dw - 12f * s;
                var nw = Math.Min(OverlayTheme.Width(g, wp.DisplayName, nameF), stop - x);
                OverlayTheme.Text(g, wp.DisplayName, nameF, dmg == 0 ? OverlayTheme.TextDim : OverlayTheme.TextPrimary, new RectangleF(x, y - 1f * s, nw + 1, 19f * s));
                if (isBest && main.Count > 1 && x + nw + 8f * s + OverlayTheme.TagWidth(g, "Best", s) <= stop) OverlayTheme.Tag(g, "Best", x + nw + 8f * s, y + 1f * s, 16f * s, OverlayTheme.AccentGreen, s);

                var bits = new List<string>();
                if (wp.EffectiveAccuracyPct is double a) bits.Add($"{a:0}% accuracy");
                if (wp.Kos > 0) bits.Add($"{wp.Kos} KO{(wp.Kos == 1 ? "" : "s")}");
                OverlayTheme.Text(g, bits.Count > 0 ? string.Join(", ", bits) : dmg == 0 ? "Not used" : "", small, OverlayTheme.TextDim, new RectangleF(x, y + 17f * s, xr - x, 17f * s));
                OverlayTheme.Bar(g, new RectangleF(x0, y + 41f * s, w, 6f * s), dmg / (double)max, isBest ? OverlayTheme.AccentGreen : OverlayTheme.BorderBright);
                y += 64f * s;
            }
        }

        static void DrawDodges(Graphics g, DodgeDirections? dd, RectangleF r, float s)
        {
            Section(g, r, "Dodges", s);
            var x0 = r.X + 14f * s;
            var xr = r.Right - 14f * s;
            if (dd == null || !dd.HasAnyData())
            {
                OverlayTheme.Text(g, "No dodges recorded for this match", OverlayTheme.F(Face.Text, OverlayTheme.SizeBody, s), OverlayTheme.TextMuted, new RectangleF(x0, r.Y + 36f * s, xr - x0, 20f * s));
                return;
            }

            var (spot, u, ur, rt, dr, d, dl, lt, ul, rel) = dd.ToPercentages();
            var entries = new (string Name, double Pct, float Angle)[]
            {
                ("Up", u, -90), (rel ? "Up and away" : "Up right", ur, -45), (rel ? "Away" : "Right", rt, 0), (rel ? "Down and away" : "Down right", dr, 45),
                ("Down", d, 90), (rel ? "Down and in" : "Down left", dl, 135), (rel ? "In" : "Left", lt, 180), (rel ? "Up and in" : "Up left", ul, 225),
            };
            var max = Math.Max(1.0, Math.Max(spot, entries.Max(e => e.Pct)));

            // compass: the longer and brighter a wedge, the more they dodge that way
            var R = 58f * s;
            var core = 19f * s;
            var c = new PointF(x0 + R + 2f * s, r.Y + 35f * s + R + 4f * s);
            using (var ring = new Pen(OverlayTheme.HairlineDivider, 1f)) g.DrawEllipse(ring, c.X - R, c.Y - R, R * 2, R * 2);
            var pctFont = OverlayTheme.F(Face.DisplayBold, 12f, s);
            foreach (var en in entries)
            {
                var heat = (float)(en.Pct / max);
                if (en.Pct < 0.5) continue;
                var top = en.Pct >= max - 0.5;
                var len = core + (R - core) * (0.35f + 0.65f * heat);
                using var path = new GraphicsPath();
                path.AddArc(c.X - len, c.Y - len, len * 2, len * 2, en.Angle - 20.5f, 41f);
                path.AddArc(c.X - core - 2 * s, c.Y - core - 2 * s, (core + 2 * s) * 2, (core + 2 * s) * 2, en.Angle + 20.5f, -41f);
                path.CloseFigure();
                using (var b = new SolidBrush(top ? OverlayTheme.AccentGold : Color.FromArgb((int)(50 + 110 * heat), OverlayTheme.AccentCyan))) g.FillPath(b, path);
                if (en.Pct < 8) continue; // its wedge is too short for a number; the list has the leaders
                var at = (core + len) / 2f + 2f * s;
                var rad = en.Angle * MathF.PI / 180f;
                OverlayTheme.Text(g, $"{Math.Round(en.Pct)}", pctFont, top ? OverlayTheme.OnAccent : OverlayTheme.TextPrimary, new RectangleF(c.X + MathF.Cos(rad) * at - 14f * s, c.Y + MathF.Sin(rad) * at - 9f * s, 28f * s, 18f * s), StringAlignment.Center);
            }
            var spotTop = spot >= max - 0.5 && spot > 0;
            using (var b = new SolidBrush(spotTop ? OverlayTheme.AccentGold : spot > 0.5 ? Color.FromArgb(30, 84, 104) : OverlayTheme.BgRaised)) g.FillEllipse(b, c.X - core, c.Y - core, core * 2, core * 2);
            OverlayTheme.Text(g, $"{Math.Round(spot)}", OverlayTheme.F(Face.DisplayBold, 17f, s), spotTop ? OverlayTheme.OnAccent : OverlayTheme.TextPrimary, new RectangleF(c.X - core, c.Y - core, core * 2, core * 2), StringAlignment.Center);

            // the three most used, in words
            var lx = c.X + R + 16f * s;
            var ly = r.Y + 40f * s;
            var name = OverlayTheme.F(Face.Text, OverlayTheme.SizeSmall, s);
            foreach (var t in entries.Select(e => (e.Name, e.Pct)).Append(("On the spot", spot)).Where(t => t.Item2 >= 1).OrderByDescending(t => t.Item2).Take(3))
            {
                OverlayTheme.Text(g, $"{Math.Round(t.Item2)}%", OverlayTheme.F(Face.DisplayBold, 18f, s), t.Item2 >= max - 0.5 ? OverlayTheme.AccentGold : OverlayTheme.TextPrimary, new RectangleF(lx, ly, xr - lx, 21f * s));
                OverlayTheme.Text(g, t.Item1, name, OverlayTheme.TextMuted, new RectangleF(lx, ly + 20f * s, xr - lx, 16f * s));
                ly += 41f * s;
            }
            if (dd.Total is int n and > 0) OverlayTheme.Text(g, $"{n} dodges", name, OverlayTheme.TextDim, new RectangleF(x0, r.Y + 9f * s, xr - x0, 18f * s), StringAlignment.Far);
        }
    }
}

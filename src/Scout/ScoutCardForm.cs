using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace HallaStatsUploader.Scout;

/// <summary>
/// Passive, 100% click-through, non-focus-stealing Valorant-Tracker-style opponent scout cards.
/// Uses WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TRANSPARENT so it NEVER steals focus or intercepts clicks
/// from Borderless Windowed Brawlhalla, and auto-hides ScoutAutoHideSeconds after the loading screen ends.
/// </summary>
sealed class ScoutCardForm : Form
{
    const int WS_EX_TOOLWINDOW = 0x00000080;
    const int WS_EX_NOACTIVATE = 0x08000000;
    const int WS_EX_TRANSPARENT = 0x00000020;
    const int SW_SHOWNOACTIVATE = 4;

    static readonly Color BgGlass = Color.FromArgb(10, 16, 32);
    static readonly Color CardBg = Color.FromArgb(16, 25, 48);
    static readonly Color CardBorder = Color.FromArgb(44, 72, 122);
    static readonly Color TextMain = Color.FromArgb(240, 246, 255);
    static readonly Color TextMuted = Color.FromArgb(148, 168, 204);
    static readonly Color AccentCyan = Color.FromArgb(34, 211, 238);
    static readonly Color AccentGold = Color.FromArgb(250, 204, 21);
    static readonly Color AccentGreen = Color.FromArgb(52, 211, 153);
    static readonly Color AccentRed = Color.FromArgb(248, 113, 113);

    readonly System.Windows.Forms.Timer _hideTimer = new();
    readonly FlowLayoutPanel _cardsFlow;
    readonly Label _footer;
    bool _allowClose;

    public ScoutCardForm()
    {
        FormBorderStyle = FormBorderStyle.None;
        TopMost = true;
        ShowInTaskbar = false;
        BackColor = BgGlass;
        ForeColor = TextMain;
        Opacity = 0.94;
        Font = new Font("Segoe UI", 9f);
        Padding = new Padding(8, 8, 8, 6);
        AutoSize = false;

        _cardsFlow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            AutoSize = false,
            BackColor = Color.Transparent,
        };
        _footer = new Label
        {
            Dock = DockStyle.Bottom,
            Height = 18,
            ForeColor = Color.FromArgb(124, 146, 184),
            Font = new Font("Segoe UI", 7.8f),
            TextAlign = ContentAlignment.MiddleCenter,
            Text = "HallaStats Live Scout · Alt+T Tactical HUD · Auto-hides in match",
        };

        Controls.Add(_cardsFlow);
        Controls.Add(_footer);

        Paint += (_, e) =>
        {
            using var pen = new Pen(Color.FromArgb(56, 98, 164), 1);
            e.Graphics.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
        };

        _hideTimer.Tick += (_, _) =>
        {
            _hideTimer.Stop();
            Hide();
        };

        FormClosing += (_, e) =>
        {
            if (_allowClose || e.CloseReason != CloseReason.UserClosing) return;
            e.Cancel = true;
            Hide();
        };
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

    public void ShowOpponents(List<ScoutPlayer> players, Rectangle viewport16x9, int autoHideSeconds, string hudHotkey)
    {
        if (players.Count == 0) return;

        _hideTimer.Stop();
        _cardsFlow.SuspendLayout();
        _cardsFlow.Controls.Clear();

        var count = Math.Min(2, players.Count);
        var cardWidth = count == 1 ? 450 : 410;
        var cardHeight = 148;

        for (var i = 0; i < count; i++)
            _cardsFlow.Controls.Add(BuildOpponentCard(players[i], cardWidth, cardHeight));

        _cardsFlow.ResumeLayout();

        var totalW = count * cardWidth + (count - 1) * 10 + 18;
        var totalH = cardHeight + 36;
        Size = new Size(totalW, totalH);

        // Dock cleanly near the bottom-center of the Brawlhalla viewport
        var target = viewport16x9.Width >= 640 ? viewport16x9 : Screen.PrimaryScreen!.WorkingArea;
        var x = target.Left + (target.Width - totalW) / 2;
        var y = target.Bottom - totalH - 28;
        Location = new Point(Math.Max(target.Left + 8, x), Math.Max(target.Top + 8, y));

        var hk = string.IsNullOrWhiteSpace(hudHotkey) ? "Alt+T" : hudHotkey;
        _footer.Text = $"HallaStats Live Scout · {hk} Tactical HUD · Click-through";

        // Show without activating so Brawlhalla never loses focus
        ShowWindow(Handle, SW_SHOWNOACTIVATE);
        TopMost = true;

        // Safety auto-hide cap (replaced by tighter countdown once loading screen ends)
        var capSeconds = Math.Clamp(autoHideSeconds + 20, 12, 60);
        _hideTimer.Interval = capSeconds * 1000;
        _hideTimer.Start();
    }

    public void ScheduleHideAfterLoading(int autoHideSeconds)
    {
        if (!Visible) return;
        _hideTimer.Stop();
        var secs = Math.Clamp(autoHideSeconds, 4, 45);
        _hideTimer.Interval = secs * 1000;
        _hideTimer.Start();
    }

    public static Panel BuildOpponentCard(ScoutPlayer p, int width, int height, Action<string>? onOpenProfile = null)
    {
        var card = new Panel
        {
            Size = new Size(width, height),
            BackColor = CardBg,
            Margin = new Padding(0, 0, 10, 0),
            Padding = new Padding(12, 9, 12, 9),
        };
        card.Paint += (_, e) =>
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using var pen = new Pen(CardBorder, 1);
            e.Graphics.DrawRectangle(pen, 0, 0, card.Width - 1, card.Height - 1);
        };

        if (!p.Found)
        {
            card.Controls.Add(new Label
            {
                Text = p.QueryName,
                ForeColor = TextMain,
                Font = new Font("Segoe UI", 11.5f, FontStyle.Bold),
                AutoSize = true,
                Location = new Point(12, 12),
            });
            card.Controls.Add(new Label
            {
                Text = "Not yet indexed on HallaStats",
                ForeColor = TextMuted,
                Font = new Font("Segoe UI", 9.5f),
                AutoSize = true,
                Location = new Point(12, 42),
            });
            card.Controls.Add(new Label
            {
                Text = "Play one match & your replay auto-upload will index them automatically.",
                ForeColor = Color.FromArgb(118, 138, 174),
                Font = new Font("Segoe UI", 8.5f),
                MaximumSize = new Size(width - 24, 0),
                AutoSize = true,
                Location = new Point(12, 68),
            });
            return card;
        }

        // Top row: Name + Ambiguous ~ badge + Grade badge on far right
        var displayName = string.IsNullOrWhiteSpace(p.Name) ? p.QueryName : p.Name!;
        var nameLbl = new Label
        {
            Text = p.Ambiguous ? $"{displayName} ~" : displayName,
            ForeColor = TextMain,
            Font = new Font("Segoe UI", 11.5f, FontStyle.Bold),
            AutoSize = false,
            Size = new Size(width - 108, 23),
            AutoEllipsis = true,
            Location = new Point(12, 8),
        };
        card.Controls.Add(nameLbl);

        if (!string.IsNullOrWhiteSpace(p.AvgGrade))
        {
            var gradeCol = GradeColor(p.AvgGrade!);
            var gradeBadge = new Label
            {
                Text = p.AvgScore is int sc ? $"{p.AvgGrade} · {sc}" : $"Grade {p.AvgGrade}",
                ForeColor = Color.FromArgb(8, 14, 28),
                BackColor = gradeCol,
                Font = new Font("Segoe UI", 8.5f, FontStyle.Bold),
                TextAlign = ContentAlignment.MiddleCenter,
                Size = new Size(76, 22),
                Location = new Point(width - 88, 9),
            };
            card.Controls.Add(gradeBadge);
        }

        // Row 2: Tier · Elo / Peak · Winrate
        var statParts = new List<string>();
        if (!string.IsNullOrWhiteSpace(p.Tier)) statParts.Add(p.Tier!);
        if (p.Elo is int elo)
            statParts.Add(p.PeakElo is int pk && pk > elo ? $"{elo:N0} Elo (Peak {pk:N0})" : $"{elo:N0} Elo");
        if (p.Winrate is double wr)
            statParts.Add(p.Wins is int w && p.Losses is int l ? $"{wr:0.0}% WR ({w}W-{l}L)" : $"{wr:0.0}% WR");
        if (!string.IsNullOrWhiteSpace(p.Region)) statParts.Add(p.Region!);

        card.Controls.Add(new Label
        {
            Text = statParts.Count > 0 ? string.Join(" · ", statParts) : "Unranked / No cached Elo",
            ForeColor = AccentCyan,
            Font = new Font("Segoe UI", 8.8f, FontStyle.Bold),
            AutoSize = false,
            Size = new Size(width - 24, 18),
            AutoEllipsis = true,
            Location = new Point(12, 34),
        });

        // Row 3: Top Legends · Analysed count · H2H
        var metaFlow = new FlowLayoutPanel
        {
            Location = new Point(10, 56),
            Size = new Size(width - 20, 24),
            WrapContents = false,
            BackColor = Color.Transparent,
        };
        if (p.TopLegends.Count > 0)
        {
            var legText = "Mains: " + string.Join(", ", p.TopLegends.Take(3).Select(l => l.Name));
            metaFlow.Controls.Add(new Label
            {
                Text = legText,
                ForeColor = TextMain,
                Font = new Font("Segoe UI", 8.5f),
                AutoSize = true,
                Margin = new Padding(2, 3, 8, 0),
            });
        }
        if (p.H2H != null)
        {
            var h2hColor = p.H2H.Wins >= p.H2H.Losses ? AccentGreen : AccentRed;
            metaFlow.Controls.Add(new Label
            {
                Text = $"H2H {p.H2H.Wins}W-{p.H2H.Losses}L",
                ForeColor = h2hColor,
                BackColor = Color.FromArgb(24, 38, 66),
                Font = new Font("Segoe UI", 8f, FontStyle.Bold),
                AutoSize = true,
                Padding = new Padding(5, 2, 5, 2),
                Margin = new Padding(0, 1, 6, 0),
            });
        }
        if (p.AnalyzedMatches > 0)
        {
            metaFlow.Controls.Add(new Label
            {
                Text = $"{p.AnalyzedMatches} replays",
                ForeColor = TextMuted,
                Font = new Font("Segoe UI", 8f),
                AutoSize = true,
                Margin = new Padding(0, 3, 0, 0),
            });
        }
        card.Controls.Add(metaFlow);

        // Row 4: Top 2-3 Public Habits pills
        var habitsFlow = new FlowLayoutPanel
        {
            Location = new Point(10, 84),
            Size = new Size(width - 20, height - 90),
            WrapContents = true,
            BackColor = Color.Transparent,
        };
        if (p.TopHabits.Count > 0)
        {
            foreach (var habit in p.TopHabits.Take(3))
            {
                habitsFlow.Controls.Add(new Label
                {
                    Text = habit,
                    ForeColor = AccentGold,
                    BackColor = Color.FromArgb(38, 34, 24),
                    Font = new Font("Segoe UI", 8f, FontStyle.Bold),
                    AutoSize = true,
                    Padding = new Padding(6, 2, 6, 2),
                    Margin = new Padding(2, 2, 5, 3),
                });
            }
        }
        else
        {
            habitsFlow.Controls.Add(new Label
            {
                Text = p.AnalyzedMatches > 0 ? "Habits balanced (no dominant pattern)" : "No analysed public replays yet",
                ForeColor = Color.FromArgb(124, 144, 178),
                Font = new Font("Segoe UI", 8.2f, FontStyle.Italic),
                AutoSize = true,
                Margin = new Padding(2, 4, 0, 0),
            });
        }
        card.Controls.Add(habitsFlow);

        if (onOpenProfile != null && p.BrawlhallaId is long pid)
        {
            var openBtn = new Button
            {
                Text = "Profile ↗",
                Size = new Size(68, 22),
                Location = new Point(width - 80, height - 29),
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(24, 40, 74),
                ForeColor = AccentCyan,
                Font = new Font("Segoe UI", 7.8f, FontStyle.Bold),
                Cursor = Cursors.Hand,
            };
            openBtn.FlatAppearance.BorderColor = Color.FromArgb(44, 82, 134);
            openBtn.Click += (_, _) => onOpenProfile($"/player/{pid}");
            card.Controls.Add(openBtn);
            openBtn.BringToFront();
        }

        return card;
    }

    public static Color GradeColor(string grade) => grade.ToUpperInvariant() switch
    {
        "S" => Color.FromArgb(250, 204, 21),
        "A" => Color.FromArgb(52, 211, 153),
        "B" => Color.FromArgb(56, 189, 248),
        "C" => Color.FromArgb(251, 146, 60),
        _ => Color.FromArgb(248, 113, 113),
    };

    public void ForceClose()
    {
        _allowClose = true;
        _hideTimer.Stop();
        _hideTimer.Dispose();
        if (!IsDisposed) Close();
    }

    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
}

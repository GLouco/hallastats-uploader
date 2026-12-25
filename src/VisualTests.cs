using System.Drawing.Imaging;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using HallaStatsUploader.Scout;

namespace HallaStatsUploader;

/// <summary>
/// --test-ui &lt;outDir&gt; [group]: renders every window of the app with sample data so a UI change can be compared before / after.
/// Groups run on their own (podium, scout, hud, windows, web, or all), so they can be started side by side. The session tab reads
/// from a small server inside this process: no token, no upload and no write to the live site. Only the "web" group opens the site itself.
/// </summary>
static class VisualTests
{
    static string _out = "";
    static readonly Rectangle Vp1080 = new(0, 0, 1920, 1080);

    public static int Run(string outDir, string group)
    {
        ApplicationConfiguration.Initialize();
        Directory.CreateDirectory(outDir);
        _out = outDir;
        PrefetchPortraits();
        // DoEvents outside Application.Run takes the UI thread's context away: keep our own, so awaits in the forms come back to this thread
        WindowsFormsSynchronizationContext.AutoInstall = false;
        SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
        bool Want(string g) => group is "all" || group == g;
        if (Want("podium")) Podium();
        if (Want("scout")) ScoutCards();
        if (Want("hud")) Hud();
        if (Want("windows")) Windows();
        if (group == "web") Web();
        return 0;
    }

    static void PrefetchPortraits()
    {
        var urls = new[] { "teros", "yumiko", "mordex", "diana", "tezca", "kaya", "bodvar", "wushang", "koji", "ada" }.Select(Icon);
        Task.Run(() => PortraitCache.PrefetchUrlsAsync(urls)).Wait(15_000);
    }

    static string Icon(string legend) => $"https://hallastats.app/legends/{legend}.png";

    // ---- captures ----
    static void Pump(int ms)
    {
        var end = Environment.TickCount64 + ms;
        do { Application.DoEvents(); Thread.Sleep(10); } while (Environment.TickCount64 < end);
    }

    /// <summary>PrintWindow with the full content flag: the window as it is on screen, with input hints and WebView2 pages.</summary>
    static void Shot(Form f, string file)
    {
        Pump(150);
        using var bmp = new Bitmap(f.Width, f.Height);
        using (var g = Graphics.FromImage(bmp))
        {
            var dc = g.GetHdc();
            PrintWindow(f.Handle, dc, 2);
            g.ReleaseHdc(dc);
        }
        bmp.Save(Path.Combine(_out, file + ".png"), ImageFormat.Png);
    }

    // ---- groups ----
    static void Podium()
    {
        void Case(string name, List<ScoutPlayer> opps, SessionResult? sess, RecapResult? recap, Rectangle vp)
        {
            using var p = new PodiumOverlayForm();
            p.ShowForPodium(vp, "GLOUCO WINS!", opps, sess, "Alt+T", recap);
            Pump(60);
            var (l, r) = p.RenderWingsToBitmaps();
            l?.Save(Path.Combine(_out, $"podium_{name}_left.png"), ImageFormat.Png);
            r?.Save(Path.Combine(_out, $"podium_{name}_right.png"), ImageFormat.Png);
            File.WriteAllText(Path.Combine(_out, $"podium_{name}.txt"),
                $"{Rect(p.LeftWingScreenBounds)} {Rect(p.RightWingScreenBounds)}");
            l?.Dispose(); r?.Dispose();
            p.Hide();
        }
        Case("1v1", [Gold()], Session(), Recap1v1(), Vp1080);
        Case("1v1_defeat", [Gold()], Session(), Defeat(), Vp1080);
        Case("2v2", [Valhallan(), NonLatin()], Session(), Recap2v2(), Vp1080);
        Case("live", [Gold()], Session(), null, Vp1080);
        Case("sparse", [NotFound()], null, new RecapResult { Status = "done", MatchId = 1 }, Vp1080);
        Case("720p", [Gold()], Session(), Recap1v1(), new Rectangle(0, 0, 1280, 720));
        Case("1440p", [Gold()], Session(), Recap1v1(), new Rectangle(0, 0, 2560, 1440));
        Case("ultrawide", [Valhallan(), NonLatin()], Session(), Recap2v2(), WindowMonitor.Compute16x9Viewport(new Rectangle(0, 0, 3440, 1440)));
    }

    static void ScoutCards()
    {
        void Case(string name, List<ScoutPlayer> opps, Rectangle vp)
        {
            using var f = new ScoutCardForm();
            f.ShowOpponents(opps, vp, 3, "Alt+T");
            Pump(250);
            Shot(f, "scout_" + name);
            File.WriteAllText(Path.Combine(_out, $"scout_{name}.txt"), Rect(f.Bounds));
            f.ForceClose();
        }
        Case("1v1", [Gold()], Vp1080);
        Case("2v2", [Valhallan(), NonLatin()], Vp1080);
        Case("notfound", [NotFound()], Vp1080);
        Case("sparse", [Sparse()], Vp1080);
        Case("mixed", [NotFound(), Gold()], Vp1080);
        Case("720p", [Valhallan(), NonLatin()], new Rectangle(0, 0, 1280, 720));
        Case("1440p", [Gold()], new Rectangle(0, 0, 2560, 1440));
    }

    static void Hud()
    {
        using var server = new SampleServer();
        var cfg = new Config { Token = "hsu_test", SiteUrl = server.Url };
        var api = new Api(() => cfg);
        using var scout = new ScoutController(() => cfg, api, () => ("GLouco", "EU", 2062), startTimer: false);
        var snap = new LastMatchSnapshot { Recap = Recap2v2(), Opponents = [Gold()], PendingMatchId = 13535, UpdatedAtUtc = DateTime.UtcNow };
        using var hud = new TacticalHudForm(() => cfg, api, scout, () => snap, _ => { }, () => { }, () => { });
        hud.Show();
        hud.ShowPlayersForTest([Gold()], "Last scouted 0m ago (1v1)");
        Shot(hud, "hud_live");
        hud.ShowPlayersForTest([Valhallan(), NonLatin()], "Last scouted 0m ago (2v2)");
        Shot(hud, "hud_live_2v2");
        hud.ShowPlayersForTest([NotFound()], "Manual scout");
        Shot(hud, "hud_live_notfound");
        hud.ShowPlayersForTest([]);
        Shot(hud, "hud_live_empty");
        hud.SelectTabForTest(1);
        Shot(hud, "hud_last");
        snap.Recap = null; snap.IsAnalysing = true;
        hud.RefreshLastMatch();
        Shot(hud, "hud_last_analysing");
        hud.SelectTabForTest(2);
        Pump(900);
        Shot(hud, "hud_session");
        server.Empty = true;
        hud.SelectTabForTest(2);
        Pump(600);
        Shot(hud, "hud_session_empty");
        hud.SelectTabForTest(3);
        Shot(hud, "hud_combos");
        hud.ForceClose();
    }

    static void Windows()
    {
        var folder = Directory.CreateDirectory(Path.Combine(Config.Home, "BrawlhallaReplays")).FullName;
        var cfg = new Config { Token = "hsu_test_sample_token", ReplayFolder = folder };
        using (var main = new MainForm(() => cfg, _ => { }, () => { }, () => { }, () => { }, () => { }, () => { }))
        {
            main.ClientSize = new Size(1200, 720);
            main.UpdateStatus(Engine.Phase.Idle, "Watching for new replays", "GLouco · 2,062 Elo · 6W-1L (+48)");
            main.UpdateWatching(folder, "[10.02] Brawlhaven (3) (24 Dec 14:32)", null);
            main.Show();
            Shot(main, "main_loading");
            main.ForceClose();
        }
        using (var ov = new OverlayForm(() => cfg, _ => { }, _ => { }))
        {
            ov.Show();
            Shot(ov, "overlay_loading");
            ov.ForceClose();
        }
        using (var st = new SettingsForm(cfg, new Api(() => cfg)))
        {
            st.Show();
            Shot(st, "settings");
            st.Close();
        }
    }

    /// <summary>MainForm and OverlayForm with the public site loaded, signed out, in the isolated test profile.</summary>
    static void Web()
    {
        var cfg = new Config { Token = "", ReplayFolder = Config.Home };
        using (var main = new MainForm(() => cfg, _ => { }, () => { }, () => { }, () => { }, () => { }, () => { }))
        {
            main.ClientSize = new Size(1280, 780);
            main.UpdateStatus(Engine.Phase.Idle, "Watching for new replays", "GLouco · 2,062 Elo · 6W-1L (+48)");
            main.UpdateWatching(@"C:\Users\You\BrawlhallaReplays", "[10.02] Brawlhaven (3) (24 Dec 14:32)", null);
            main.ShowAndNavigate("/");
            Pump(14_000);
            Shot(main, "main_loaded");
            main.ForceClose();
        }
        using (var ov = new OverlayForm(() => cfg, _ => { }, _ => { }))
        {
            ov.ToggleForPath("/combos?overlay=1");
            Pump(9_000);
            Shot(ov, "overlay_loaded");
            ov.ForceClose();
        }
    }

    static string Rect(Rectangle r) => $"{r.X},{r.Y},{r.Width},{r.Height}";

    // ---- sample data ----
    static ScoutPlayer Gold() => new()
    {
        QueryName = "cosmin0211", Name = "cosmin0211", Found = true, BrawlhallaId = 9990211, Tier = "Gold 4", Region = "EU",
        Elo = 1611, PeakElo = 1694, Wins = 48, Losses = 44, Winrate = 52.2, GamesPlayed = 92,
        CurrentLegend = "Teros", CurrentLegendIconUrl = Icon("teros"), OnMain = false,
        PredictedElo = new ScoutPredictedElo { WinGain = 2, LossDrop = 30 },
        Tags = ["OFF-MAIN", "HIGH RISK"], AvgGrade = "B", AvgScore = 584, AnalyzedMatches = 6,
        H2H = new ScoutH2H { Wins = 2, Losses = 0 },
        TopHabits = ["Spot-dodges in hitstun 58%", "Jumps on landing 64%"],
        TopLegends =
        [
            new ScoutLegend { Name = "Yumiko", Level = 42, Elo = 1640, Winrate = 56.1, IconUrl = Icon("yumiko") },
            new ScoutLegend { Name = "Teros", Level = 14, Elo = 1588, Winrate = 48.5, IconUrl = Icon("teros") },
            new ScoutLegend { Name = "Mordex", Level = 29, Elo = 1552, Winrate = 51.0, IconUrl = Icon("mordex") },
        ],
    };

    static ScoutPlayer Valhallan() => new()
    {
        QueryName = "wave dash shine dair down b", Name = "wave dash shine dair down b", Found = true, BrawlhallaId = 1,
        Tier = "Valhallan", Region = "EU", Elo = 2380, PeakElo = 2460, Wins = 112, Losses = 64, Winrate = 63.6, Best2v2Elo = 2412,
        CurrentLegend = "Teros", CurrentLegendIconUrl = Icon("teros"), OnMain = true,
        PredictedElo = new ScoutPredictedElo { WinGain = 21, LossDrop = 11 },
        Tags = ["ON MAIN", "CLIMBING", "PEAKED +80"], AvgGrade = "A", AvgScore = 712, AnalyzedMatches = 14,
        H2H = new ScoutH2H { Wins = 2, Losses = 1 },
        TopHabits = ["Spot-dodges out of hitstun 68%", "Attacks on landing 54%", "Dodges away out of hitstun 41%"],
        TopLegends =
        [
            new ScoutLegend { Name = "Teros", Level = 88, Elo = 2371, Winrate = 64.1, IconUrl = Icon("teros") },
            new ScoutLegend { Name = "Wu Shang", Level = 51, Elo = 2210, Winrate = 58.0, IconUrl = Icon("wushang") },
            new ScoutLegend { Name = "Bödvar", Level = 37, Winrate = 45.2, IconUrl = Icon("bodvar") },
        ],
    };

    static ScoutPlayer NonLatin() => new()
    {
        QueryName = "鬼滅の刃 | 炎柱さん", Name = "鬼滅の刃 | 炎柱さん Владимир", Found = true, Ambiguous = true, BrawlhallaId = 2,
        Tier = "Diamond", Region = "SEA", Elo = 2195, PeakElo = 2280, Wins = 1089, Losses = 1071, Winrate = 50.4,
        CurrentLegend = "Wu Shang", CurrentLegendIconUrl = Icon("wushang"),
        Tags = ["OFF-MAIN", "HIGH RISK"], AvgGrade = "C", AvgScore = 490, AnalyzedMatches = 3,
        H2H = new ScoutH2H { Wins = 1, Losses = 4 }, TopHabits = ["Jumps after hitstun 61%"],
        TopLegends = [new ScoutLegend { Name = "Kaya", Level = 62, Elo = 2188, Winrate = 53.3, IconUrl = Icon("kaya") }],
    };

    static ScoutPlayer Sparse() => new() { QueryName = "newbie", Name = "newbie", Found = true, GamesPlayed = 3 };

    static ScoutPlayer NotFound() => new()
    {
        QueryName = "ʟᴏɴɢ ᴜɴᴋɴᴏᴡɴ ᴘʟᴀʏᴇʀ ɴᴀᴍᴇ 1234567", Found = false, CurrentLegend = "Koji", CurrentLegendIconUrl = Icon("koji"),
    };

    static SessionResult Session() => new()
    {
        Name = "GLouco", Region = "EU", Elo = 2062, PeakElo = 2140, Tier = "Diamond", SessionWins = 6, SessionLosses = 1, Streak = 4, AvgGrade = "A", AvgScore = 718,
        RecentMatches =
        [
            M(9, true, "Diana", "cosmin0211", "S", 996, 4), M(8, true, "Tezca", "ADIO | Itachi & Quitus", "B", 613, 16),
            M(7, true, "Diana", "鬼滅の刃 | 炎柱さん", "A", 742, 29), M(6, true, "Koji", "wave dash shine dair down b", "A", 701, 43),
            M(5, false, "Diana", "Burger", "C", 431, 58), M(4, true, "Tezca", "senju HSZBSQ", "B", 588, 74), M(3, true, "Diana", "Napal", null, null, 95),
        ],
    };

    static SessionMatchItem M(long id, bool won, string leg, string opp, string? grade, int? score, int minsAgo) => new()
    {
        Id = id, Won = won, Legend = leg, OpponentName = opp, Grade = grade, Score = score, PlayedAt = DateTime.UtcNow.AddMinutes(-minsAgo).ToString("o"),
    };

    static RecapPlayer Self1v1() => new()
    {
        Slot = 0, Name = "GLouco", Team = 1, IsSelf = true, Won = true, Legend = "Diana", LegendIconUrl = Icon("diana"),
        Score = 996, Grade = "S", Badges = ["Flawless", "Neutral King", "KO Machine"], BestWeapon = "Bow",
        Stats = new RecapStats { DamageDealt = 540, DamageTaken = 162, Accuracy = 54.8, NeutralWinPct = 71.4, DmgPerOpening = 26.2, Kos = 3, Falls = 0 },
        WeaponBreakdown = [new WeaponStat { Weapon = "Bow", Damage = 412, Accuracy = 54.8, Kos = 3, IsBest = true }, new WeaponStat { Weapon = "Blasters", Damage = 128, Accuracy = 41.0 }],
        DodgeDirections = new DodgeDirections { Spot = 28, UpAway = 24, Away = 18, In = 12, Up = 9, Down = 5, UpIn = 4, Total = 22 },
        TopHabits = ["Won neutral with bow dlight 68%", "Spot-dodged out of hitstun 45%", "Clean edgeguard punish 80%"],
    };

    static RecapResult FromSelf(RecapPlayer p, string mode, string map, string opp, string oppLegend) => new()
    {
        Status = "done", MatchId = 13541, Link = "/match/13541", Map = map, Mode = mode, Legend = p.Legend, LegendIconUrl = p.LegendIconUrl,
        Won = p.Won, Score = p.Score, Grade = p.Grade, Badges = p.Badges, BestWeapon = p.BestWeapon, Stats = p.Stats, WeaponBreakdown = p.WeaponBreakdown,
        DodgeDirections = p.DodgeDirections, TopHabits = p.TopHabits, OpponentName = opp, OpponentLegend = oppLegend, OpponentLegendIconUrl = Icon("teros"),
    };

    static RecapResult Recap1v1() => FromSelf(Self1v1(), "Ranked 1v1", "Small Brawlhaven", "cosmin0211", "Teros");

    static RecapResult Defeat()
    {
        var p = Self1v1();
        (p.Won, p.Grade, p.Score) = (false, "D", 312);
        p.Badges = ["Comeback Attempt"];
        p.Stats = new RecapStats { DamageDealt = 318, DamageTaken = 1625, Accuracy = 31.4, NeutralWinPct = 38.2, DmgPerOpening = 12.1, Kos = 0, Falls = 3 };
        return FromSelf(p, "Ranked 1v1", "Small Fortress of Lions", "cosmin0211", "Teros");
    }

    static RecapResult Recap2v2()
    {
        var self = Self1v1();
        (self.Legend, self.LegendIconUrl, self.Score, self.Grade) = ("Tezca", Icon("tezca"), 613, "B");
        self.BestWeapon = "Battle Boots";
        self.WeaponBreakdown = [new WeaponStat { Weapon = "Battle Boots", Damage = 342, Accuracy = 49.2, Kos = 1, IsBest = true }, new WeaponStat { Weapon = "Gauntlets", Damage = 195, Accuracy = 40.4 }];
        self.Stats = new RecapStats { DamageDealt = 537, DamageTaken = 488, Accuracy = 45.5, NeutralWinPct = 55.1, DmgPerOpening = 19.9, Kos = 1, Falls = 2 };
        var r = FromSelf(self, "Ranked 2v2", "Eternity's End", "ADIO | Itachi & Quitus", "Bödvar");
        RecapPlayer P(int slot, string name, int team, string legend, string icon, string grade, int score, bool won, string wep) => new()
        {
            Slot = slot, Name = name, Team = team, IsTeammate = team == 1, Won = won, Legend = legend, LegendIconUrl = Icon(icon), Grade = grade, Score = score,
            Badges = ["Neutral King"], BestWeapon = wep, Stats = self.Stats, WeaponBreakdown = [new WeaponStat { Weapon = wep, Damage = 289, Accuracy = 41.0, Kos = 2, IsBest = true }],
            DodgeDirections = self.DodgeDirections, TopHabits = ["Dodged inward in hitstun 62%"],
        };
        r.Players = [self, P(1, "senju HSZBSQ", 1, "Kaya", "kaya", "A", 768, true, "Bow"), P(2, "ADIO | Itachi", 2, "Bödvar", "bodvar", "C", 442, false, "Hammer"), P(3, "Quitus", 2, "Wu Shang", "wushang", "B", 556, false, "Spear")];
        return r;
    }

    /// <summary>Answers /api/uploader/session with the sample session on a free loopback port.</summary>
    sealed class SampleServer : IDisposable
    {
        readonly HttpListener _l = new();
        public string Url { get; }
        public volatile bool Empty;

        public SampleServer()
        {
            var probe = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            Url = $"http://127.0.0.1:{((IPEndPoint)probe.LocalEndpoint).Port}";
            probe.Stop();
            _l.Prefixes.Add(Url + "/");
            _l.Start();
            _ = Task.Run(async () =>
            {
                while (_l.IsListening)
                {
                    try
                    {
                        var ctx = await _l.GetContextAsync();
                        var body = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(Empty ? new SessionResult { Name = "GLouco", Region = "EU" } : Session()));
                        ctx.Response.ContentType = "application/json";
                        ctx.Response.OutputStream.Write(body);
                        ctx.Response.Close();
                    }
                    catch { return; }
                }
            });
        }

        public void Dispose() => _l.Close();
    }

    [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr hWnd, IntPtr hdc, uint flags);
}

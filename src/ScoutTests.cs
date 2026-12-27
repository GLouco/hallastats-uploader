using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Net;
using System.Text;
using System.Text.Json;
using HallaStatsUploader.Scout;

namespace HallaStatsUploader;

/// <summary>
/// --test-ui &lt;outDir&gt; ocr: how names are read from the loading screen. Shows no window. The screens are drawn here with made-up
/// players and go through the real text reader of Windows. Results: ocr.txt, and the exit code is the number of failures.
/// </summary>
static class ScoutTests
{
    static readonly StringBuilder Out = new();
    static int _failed;

    static void Check(string what, bool ok, object? got = null)
    {
        if (!ok) _failed++;
        Out.AppendLine($"{(ok ? "ok  " : "FAIL")} {what}{(ok || got == null ? "" : $"   got: {got}")}");
    }

    public static int Run(string outDir)
    {
        Directory.CreateDirectory(outDir);
        Task.Run(async () =>
        {
            Rows();
            Votes();
            await Screens(outDir);
            await Lookup();
            Names();
        }).GetAwaiter().GetResult();
        Out.AppendLine($"{_failed} failed");
        File.WriteAllText(Path.Combine(outDir, "ocr.txt"), Out.ToString());
        return _failed;
    }

    // ---- which line is what ----
    static void Rows()
    {
        static CardLine L(double y, string t, double x = 0.3) => new(t, y, x);
        static string Show(CardRead r) => $"{r.Name ?? "-"} / {r.Legend ?? "-"} / {(r.Unreadable ? "unreadable" : "readable")}";
        void Case(string what, string expected, bool nameRow, params CardLine[] lines)
        {
            var got = Show(CardReader.Read(lines, nameRow));
            Check(what, got == expected, got);
        }
        Case("title above, name below", "Sam / KOJI / readable", true, L(.31, "KOJI"), L(.45, "S32 Combat Master"), L(.59, "Sam"), L(.73, "<Some Clan>"));
        Case("no title: the name is higher up", "Sam 12 / KAYA / readable", false, L(.31, "KAYA"), L(.49, "Sam 12"), L(.69, "<Some Clan>"));
        foreach (var title in new[] { "S32 Combat Master", "Touching Grass", "The Reaper", "Crew Battle Player" })
            Case($"the title \"{title}\" is no name when the name can't be read", "- / KOJI / unreadable", true, L(.31, "KOJI"), L(.45, title), L(.73, "<Some Clan>"));
        Case("a player really called like a title, without a title", "The Reaper / KOJI / readable", false, L(.31, "KOJI"), L(.49, "The Reaper"));
        Case("only the legend was read", "- / MORGWYN / unreadable", true, L(.31, "MORGWYN"));
        Case("the legend read twice is no name", "- / RAYMAN / unreadable", true, L(.28, "RAYMAN"), L(.34, "RAYMAN"));
        Case("a player with a legend's name", "RAYMAN / RAYMAN / readable", true, L(.31, "RAYMAN"), L(.45, "Magical"), L(.59, "RAYMAN"));
        Case("a clan without brackets is no name", "- / KOJI / unreadable", true, L(.31, "KOJI"), L(.45, "Magical"), L(.73, "Some Clan 290"));
        Case("brackets in a name stay", "< Kai 3 > / KOJI / readable", true, L(.31, "KOJI"), L(.45, "Magical"), L(.59, "< Kai 3 >"));
        Case("a name of digits", "9 / KOJI / readable", true, L(.31, "KOJI"), L(.45, "Magical"), L(.59, "9"));
        Case("a name read as two pieces", "Big Sam / KOJI / readable", true, L(.31, "KOJI"), L(.60, "Sam", .5), L(.59, "Big", .3));
        Case("artwork above the legend is left out", "Sam / KOJI / readable", true, L(.05, "WWW"), L(.31, "KOJI"), L(.59, "Sam"));
        // the ranked screen of 2026-12-27, read with crops for the casual one: only ends of lines were in the picture
        Case("a piece of a title at the edge is no name", "- / - / readable", false, new CardLine("ter", .44, 0.001, .09));
        Case("nor is it in the name row", "- / - / readable", false, new CardLine("ter", .58, 0.001, .09));
        Case("a name that runs out of the crop is no name", "- / - / readable", false, new CardLine("Seo", .58, .82, .999), new CardLine("SHO", .37, .8, .999));
        Check("a name in the middle is whole", !CardReader.Read([L(.31, "EREN"), new("GLouco", .59, .41, .59)], true).Partial);
        Check("a lost first letter is noticed", CardReader.Read([L(.31, "EREN"), new("Louco", .59, .45, .59)], true).Partial);
        Check("a lost last letter too", CardReader.Read([L(.31, "EREN"), new("GLouc", .59, .41, .55)], true).Partial);
        Case("nothing on the card yet", "- / - / readable", false);
    }

    // ---- many looks ----
    static void Votes()
    {
        static CardVotes Of(params string?[] names)
        {
            var v = new CardVotes();
            foreach (var n in names) v.Add(new CardRead(n, "KOJI", n == null, ["KOJI @0.31"]));
            return v;
        }
        void Case(string what, CardVotes v, string? name, bool sure, bool settled) =>
            Check(what, v.Name == name && v.Sure == sure && v.Settled == settled, $"{v.Name ?? "-"}, sure {v.Sure}, settled {v.Settled}");
        Case("one bad look loses", Of("Dizz-yDolphin*4", "Dizz-yDolphin94", "Dizz-yDolphin94"), "Dizz-yDolphin94", true, false);
        Case("three looks alike are enough", Of("Sam", "Sam", "Sam"), "Sam", true, true);
        Case("a rival spelling asks for more looks", Of("Sam", "Sam", "Sam", "5am", "5am"), "Sam", true, false);
        Case("different mistakes, one right spelling", Of("5am1", "5am1", "Sam1", "San1", "San1", "Sam1", "Sam1", "Sam1"), "Sam1", true, true);
        Case("half of a name fading in loses", Of("Set", "Set your", "Set your heart", "Set your heart"), "Set your heart", false, false);
        Case("all different: the one closest to the others, unsure", Of("Bur r", "Burger", "Burqer"), "Burger", false, false);
        Case("capitals do not split the vote", Of("sam", "Sam", "Sam"), "Sam", true, true);
        Case("one name against several looks without one is not trusted", Of(null, "Reaper", null, null), null, false, false);
        Case("five looks without a name: unreadable", Of(null, null, null, null, null), null, false, true);
        Case("two noise readings against five looks without a name", Of("*HID", null, null, null, "*HID", null, null), null, true, false);
        Case("a late name still counts", Of(null, "Sam", "Sam", "Sam"), "Sam", true, true);
        Case("a last _ that some looks miss", Of("BOOGEYMAN", "BOOGEYMAN_", "BOOGEYMAN"), "BOOGEYMAN_", true, true);
        CardVotes Mixed(params (string Name, bool Partial)[] reads)
        {
            var v = new CardVotes();
            foreach (var (n, p) in reads) v.Add(new CardRead(n, "EREN", false, [n], true, p));
            return v;
        }
        Case("one whole name beats many with a letter missing", Mixed(("Louco", true), ("Louco", true), ("Louco", true), ("GLouco", false)), "GLouco", false, false);
        Case("only pieces: used, but never sure or settled", Mixed(("Louco", true), ("Louco", true), ("Louco", true), ("Louco", true)), "Louco", false, false);
        var empty = new CardVotes();
        for (var i = 0; i < 8; i++) empty.Add(new CardRead(null, null, true, []));
        Check("a card without any text keeps being looked at", !empty.Settled);
        var legend = new CardVotes();
        foreach (var l in new[] { "INGHUA", "QINGHUA", "QINGHUA" }) legend.Add(new CardRead("Sam", l, false, []));
        Check("the legend is voted on too", legend.Legend == "QINGHUA", legend.Legend);
        Check("a card nobody saw is not there", !new CardVotes().Seen);
    }

    // ---- whole screens through the real reader ----
    sealed record Card(string Legend, string? Title, string Name, string? Clan, Color? TitleColor = null);

    static Bitmap Screen(Card[] cards, string header, Action<Graphics, int>? extra = null, int height = 1080, bool ranked = false, bool casual = false)
    {
        const int w = 1920, h = 1080;
        var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            g.Clear(Color.FromArgb(226, 196, 120));
            using (var navy = new SolidBrush(Color.FromArgb(4, 6, 48))) g.FillRectangle(navy, 0, 52, w, 54);
            Text(g, header, 26, FontStyle.Bold, Color.FromArgb(210, 235, 255), w / 2f, 80);
            var rois = cards.Length != 2 ? (casual ? VsDetector.CardsCasual2v2 : VsDetector.Cards2v2) : ranked ? VsDetector.CardsRanked1v1 : VsDetector.Cards1v1;
            for (var i = 0; i < cards.Length; i++)
            {
                var (r, c) = (rois[i], cards[i]);
                float x = r.X * w, y = r.Y * h, rw = r.W * w, rh = r.H * h, mid = x + rw / 2;
                using (var body = new SolidBrush(Color.FromArgb(2, 3, 44))) g.FillRectangle(body, x + 8, y - 20, rw - 16, 480);
                Text(g, c.Legend, 24, FontStyle.Bold, Color.White, mid, y + rh * .31f);
                if (c.Title != null) Text(g, c.Title, 14, FontStyle.Regular, c.TitleColor ?? Color.FromArgb(90, 200, 225), mid, y + rh * .455f);
                Text(g, c.Name, 14, FontStyle.Regular, Color.FromArgb(125, 150, 190), mid, y + rh * (c.Title != null ? .59f : .49f));
                if (c.Clan != null) Text(g, c.Clan, 14, FontStyle.Regular, Color.FromArgb(120, 50, 190), mid, y + rh * (c.Title != null ? .73f : .69f));
                extra?.Invoke(g, i);
            }
        }
        if (height == h) return bmp;
        using (bmp)
        {
            var scaled = new Bitmap(height * 16 / 9, height, PixelFormat.Format32bppArgb);
            using var g = Graphics.FromImage(scaled);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.DrawImage(bmp, new Rectangle(0, 0, scaled.Width, scaled.Height));
            return scaled;
        }
    }

    /// <summary>Text with its middle at (x, y), measured by its drawn letters.</summary>
    static void Text(Graphics g, string t, float px, FontStyle style, Color color, float x, float y)
    {
        using var f = new Font("Segoe UI", px, style, GraphicsUnit.Pixel);
        using var b = new SolidBrush(color);
        using var fmt = new StringFormat(StringFormat.GenericTypographic) { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        g.DrawString(t, f, b, x, y, fmt);
    }

    static async Task Screens(string outDir)
    {
        Check("Windows can read text on this PC", NameOcr.IsAvailable);
        if (!NameOcr.IsAvailable) return;

        async Task<VsDetector.DetectionResult> Look(Func<int, Bitmap> frame, bool is2v2, int frames = 99, string? self = "TestPlayer", string header = "LOADING (test)") =>
            await VsDetector.ScanCardsAsync(is2v2, header, self, (r, look) =>
            {
                using var full = frame(look);
                return ScreenCapture.CropFromBitmap(full, WindowMonitor.NormToPixels(new Rectangle(0, 0, full.Width, full.Height), r.X, r.Y, r.W, r.H));
            }, look => Task.FromResult(look < frames));
        static string Show(VsDetector.DetectionResult d) => string.Join(", ", d.Opponents.Select(o => $"{(o.Name == "" ? "(unreadable)" : o.Name)}/{o.Legend}{(o.Sure ? "" : " ?")}"));
        void Expect(string what, VsDetector.DetectionResult d, string expected) => Check(what, Show(d) == expected, Show(d));

        var me = new Card("KOJI", "Touching Grass", "TestPlayer", "<Some Clan>");
        var mate = new Card("KAYA", null, "Partner", "<Other Clan>");
        var dolphin = new Card("TEROS", "I Was There", "Sam-yDolphin94", "<Some Clan>", Color.FromArgb(225, 140, 110));
        var plain = new Card("ULGRIM", null, "Hollow Knight", null);
        var foreign = new Card("MORGWYN", "Crew Battle Player", "根の葉 風", "<Some Clan>", Color.White);
        const string head2 = "LOADING 2V2 STOCK - SMALL WASTELAND", head1 = "LOADING - MAMMOTH FORTRESS";

        using (var s = Screen([me, mate, dolphin, plain], head2)) s.Save(Path.Combine(outDir, "ocr_2v2.png"));
        using (var s = Screen([me, foreign], head1)) s.Save(Path.Combine(outDir, "ocr_unreadable.png"));

        foreach (var h in new[] { 1080, 1440 })
        {
            var d = await Look(_ => Screen([me, mate, dolphin, plain], head2, height: h), true);
            Check($"2v2 at {h}p: with and without a title", d.OpponentNames is ["Sam-yDolphin94", "Hollow Knight"] && d.Opponents.Select(o => o.Legend).SequenceEqual(["TEROS", "ULGRIM"]), Show(d));
        }
        Expect("1v1", await Look(_ => Screen([me, dolphin], head1), false), "Sam-yDolphin94/TEROS");
        Expect("you on the right side: the left side is the opponent", await Look(_ => Screen([dolphin, me], head1), false), "Sam-yDolphin94/TEROS");
        Expect("a name that can't be read: not the title, not the legend, not the clan", await Look(_ => Screen([me, foreign], head1), false), "(unreadable)/MORGWYN");
        Expect("one readable and one unreadable opponent", await Look(_ => Screen([me, mate, foreign, plain], head2), true), "(unreadable)/MORGWYN, Hollow Knight/ULGRIM");
        Expect("a header read without its 2V2", await Look(_ => Screen([me, mate, dolphin, plain], head2), false), "Sam-yDolphin94/TEROS, Hollow Knight/ULGRIM");

        var boogey = new Card("GNASH", "Showtime", "BOOGEYMAN_", "<Some Clan>");
        var king = new Card("VOLKOV", null, "KING SENTINO", null);
        const string headR = "LOADING 1V1 STOCK - SMALL WASTELAND", misread = "LOADING IVI STOCK - SMALL WASTELAND";
        using (var s = Screen([me, boogey], headR, ranked: true)) s.Save(Path.Combine(outDir, "ocr_ranked1v1.png"));
        foreach (var h in new[] { 1080, 1440 })
        {
            var d = await Look(_ => Screen([me, boogey], headR, height: h, ranked: true), false, header: misread);
            Check($"ranked 1v1 at {h}p", Show(d) is "BOOGEYMAN_/GNASH" or "BOOGEYMAN/GNASH", Show(d)); // Windows does not always see the last _
            Expect($"ranked 1v1 at {h}p, no title", await Look(_ => Screen([me, king], headR, height: h, ranked: true), false, header: misread), "KING SENTINO/VOLKOV");
        }
        Expect("ranked 1v1 with a header that does not say so", await Look(_ => Screen([me, boogey], headR, ranked: true), false), "BOOGEYMAN_/GNASH");
        Expect("casual 1v1 with a header that says ranked", await Look(_ => Screen([me, boogey], head1), false, header: misread), "BOOGEYMAN_/GNASH");

        var blank = new Card("", null, "", null);
        const string headC = "LOADING STOCK - SMALL WASTELAND";
        using (var s = Screen([me, mate, dolphin, plain], headC, casual: true)) s.Save(Path.Combine(outDir, "ocr_casual2v2.png"));
        foreach (var h in new[] { 1080, 1440 })
            foreach (var says2v2 in new[] { true, false })
            {
                var d = await Look(_ => Screen([me, mate, dolphin, plain], headC, height: h, casual: true), says2v2);
                Check($"casual 2v2 at {h}p, header {(says2v2 ? "with" : "without")} 2V2", d.Is2v2 && d.OpponentNames is ["Sam-yDolphin94", "Hollow Knight"] && d.Opponents.Select(o => o.Legend).SequenceEqual(["TEROS", "ULGRIM"]), Show(d));
            }
        Expect("casual 2v2, you on an inner card on the right", await Look(_ => Screen([dolphin, plain, me, mate], headC, casual: true), false), "Sam-yDolphin94/TEROS, Hollow Knight/ULGRIM");
        Expect("casual 2v2, outer cards a little later than the inner ones", await Look(look => Screen(look < 2 ? [blank, mate, dolphin, blank] : [me, mate, dolphin, plain], headC, casual: true), false), "Sam-yDolphin94/TEROS, Hollow Knight/ULGRIM");
        Check("casual 1v1 is not taken for 2v2", !(await Look(_ => Screen([me, dolphin], head1), false)).Is2v2);
        Check("ranked 1v1 is not taken for 2v2", !(await Look(_ => Screen([me, dolphin], headR, ranked: true), false)).Is2v2);
        Expect("the same, with cards that fade in", await Look(look => look < 2 ? Screen([blank, blank, blank, blank], head2) : Screen([me, mate, dolphin, plain], head2), false), "Sam-yDolphin94/TEROS, Hollow Knight/ULGRIM");

        // something passes over the end of the name in the first two looks
        void Spark(Graphics g, int card)
        {
            if (card != 1) return;
            var r = VsDetector.Cards1v1[1];
            using var b = new SolidBrush(Color.FromArgb(125, 150, 190));
            g.FillEllipse(b, (r.X + r.W / 2) * 1920 + 34, (r.Y + r.H * .59f) * 1080 - 6, 13, 13);
        }
        var glitch = await Look(_ => Screen([me, dolphin], head1, Spark), false, frames: 1);
        Check("the glitch in this test spoils a single look", glitch.OpponentNames is not ["Sam-yDolphin94"], Show(glitch));
        Expect("a glitch in the first two looks is outvoted", await Look(look => Screen([me, dolphin], head1, look < 2 ? Spark : null), false), "Sam-yDolphin94/TEROS");

        // the text fades in: nothing at first
        var looks = 0;
        Expect("cards that fade in", await Look(look => { looks = look + 1; return look < 2 ? Screen([me with { Legend = "", Title = null, Name = "", Clan = null }, dolphin with { Legend = "", Title = null, Name = "", Clan = null }], head1) : Screen([me, dolphin], head1); }, false), "Sam-yDolphin94/TEROS");
        Check($"it stops as soon as the name is settled ({looks} looks)", looks is 5 or 6, looks); // two empty ones, three that agree, and one misread at most
        var brief = await Look(_ => Screen([me, dolphin], head1), false, frames: 1);
        Check("a loading screen seen once still gives a name, marked unsure", brief.Opponents is [{ Name: "Sam-yDolphin94", Sure: false }], Show(brief));

        var log = Path.Combine(Config.Home, "scout-log.txt");
        var text = File.Exists(log) ? File.ReadAllText(log) : "";
        Check("the raw lines are in scout-log.txt", text.Contains("card 2:") && text.Contains("Crew Battle Player @") && text.Contains("name not readable"));
        Check("log.txt does not get them", !File.Exists(Path.Combine(Config.Home, "log.txt")) || !File.ReadAllText(Path.Combine(Config.Home, "log.txt")).Contains("Crew Battle Player"));
    }

    // ---- what the site is asked, and what comes back ----
    static async Task Lookup()
    {
        var port = Random.Shared.Next(20000, 60000);
        using var site = new HttpListener();
        site.Prefixes.Add($"http://127.0.0.1:{port}/");
        site.Start();
        var asked = new List<string>();
        _ = Task.Run(async () =>
        {
            while (site.IsListening)
            {
                try
                {
                    var c = await site.GetContextAsync();
                    var names = c.Request.QueryString.GetValues("name") ?? [];
                    lock (asked) asked.Add(string.Join("+", names));
                    var body = JsonSerializer.SerializeToUtf8Bytes(new { players = names.Select(n => n is "Known" or "dude" or "LongerName" ? (object)new { queryName = n, found = true, name = n, brawlhallaId = 1 } : new { queryName = n, found = false }) });
                    c.Response.ContentType = "application/json";
                    await c.Response.OutputStream.WriteAsync(body);
                    c.Response.Close();
                }
                catch { return; }
            }
        });
        var cfg = new Config { Token = "hsu_test", SiteUrl = $"http://127.0.0.1:{port}" };
        var api = new Api(() => cfg);
        async Task<List<ScoutPlayer>> Ask(params VsDetector.OpponentScan[] o) { asked.Clear(); return await ScoutController.ScoutWithOcrFallbackAsync(api, [.. o], "EU", 1800); }

        var r = await Ask(new("", "MORGWYN"), new("Known", "KOJI"));
        Check("an unreadable name is never sent, and keeps its place", asked is ["Known"] && r is [{ Found: false, QueryName: "", CurrentLegend: "Morgwyn" }, { Found: true, Name: "Known", Ambiguous: false }], string.Join(" | ", asked));
        r = await Ask(new VsDetector.OpponentScan("", "WU SHANG"));
        Check("nothing readable: the site is not asked", asked.Count == 0 && r is [{ Found: false, CurrentLegend: "Wu Shang" }]);
        r = await Ask(new VsDetector.OpponentScan("Known", "KOJI", Sure: false));
        Check("looks that disagree give a ~", r is [{ Found: true, Ambiguous: true }]);
        r = await Ask(new VsDetector.OpponentScan("LongerName", "KOJI", Sure: false));
        Check("but not when a player has exactly that longer name", r is [{ Found: true, Ambiguous: false }]);
        r = await Ask(new VsDetector.OpponentScan("clude", null));
        Check("found under a repaired spelling gives a ~", r is [{ Found: true, Name: "dude", Ambiguous: true }], string.Join(" | ", asked));
        r = await Ask(new("Known", "KOJI"), new("Known", "KAYA"));
        Check("two opponents with the same name are both shown", r is [{ Found: true }, { Found: true }], r.Count);
        r = await Ask(new VsDetector.OpponentScan("Zzyzx", "KOJI"));
        Check("no match keeps the text that was read", r is [{ Found: false, QueryName: "Zzyzx" }]);
        site.Stop();
    }

    static void Names()
    {
        Check("unmatched text is shown as such", OpponentCard.DisplayName(new ScoutPlayer { QueryName = "Zzyzx" }) == "Unmatched: Zzyzx");
        Check("a name nobody could read", OpponentCard.DisplayName(new ScoutPlayer()) == "Name not readable");
        Check("a found player is shown by name", OpponentCard.DisplayName(new ScoutPlayer { Found = true, QueryName = "zzyzx", Name = "Zzyzx" }) == "Zzyzx");
    }
}

namespace HallaStatsUploader.Scout;

/// <summary>
/// The two weapons of each legend (public game data). A legend that is not in the list, such as a new one, simply shows no weapon icons.
/// </summary>
static class LegendWeapons
{
    const string Table =
        "ada:blasters,spear;arcadia:spear,greatsword;artemis:rocketlance,scythe;asuri:katars,sword;aurus:spear,chakram;azoth:bow,axe;" +
        "barraza:axe,blasters;bodvar:hammer,sword;brynn:axe,spear;caspian:gauntlets,katars;cassidy:blasters,hammer;cross:blasters,gauntlets;" +
        "diana:bow,blasters;dusk:spear,orb;ember:bow,katars;ezio:sword,orb;fait:scythe,orb;gnash:hammer,spear;hattori:sword,spear;" +
        "imugi:axe,greatsword;isaiah:cannon,blasters;jaeyun:sword,greatsword;jhala:axe,sword;jiro:sword,scythe;kaya:spear,bow;" +
        "kingzuva:hammer,boots;koji:bow,sword;kor:gauntlets,hammer;ladyvera:chakram,scythe;linfei:katars,cannon;loki:katars,scythe;" +
        "lordvraxx:rocketlance,blasters;lucien:katars,blasters;magyar:hammer,greatsword;mako:katars,greatsword;mirage:scythe,spear;" +
        "mordex:scythe,gauntlets;morgwyn:gauntlets,greatsword;munin:bow,scythe;nix:scythe,blasters;onyx:gauntlets,cannon;" +
        "orion:rocketlance,spear;petra:gauntlets,orb;priya:chakram,sword;qinghua:orb,cannon;qinghuabaobao:orb,cannon;queennai:spear,katars;ragnir:katars,axe;" +
        "ransom:bow,chakram;rayman:gauntlets,axe;redraptor:boots,orb;reno:blasters,orb;rupture:katars,rocketlance;scarlet:hammer,rocketlance;" +
        "sentinel:hammer,katars;seven:spear,cannon;sidra:cannon,sword;sirroland:rocketlance,sword;teros:axe,hammer;tezca:gauntlets,boots;" +
        "thatch:sword,blasters;thea:boots,rocketlance;thor:hammer,orb;ulgrim:axe,rocketlance;val:gauntlets,sword;vector:rocketlance,bow;" +
        "vivi:boots,blasters;volkov:axe,scythe;wushang:gauntlets,spear;xull:cannon,axe;yumiko:bow,hammer;zariel:gauntlets,bow";

    static readonly Dictionary<string, (string, string)> Map = Table.Split(';').Select(e => e.Split(':', ',')).ToDictionary(p => p[0], p => (p[1], p[2]));

    public static (string? A, string? B) For(string? legend)
    {
        if (string.IsNullOrWhiteSpace(legend)) return (null, null);
        var key = string.Concat(legend.ToLowerInvariant().Replace('ö', 'o').Where(char.IsAsciiLetter));
        return Map.TryGetValue(key, out var w) ? (w.Item1, w.Item2) : (null, null);
    }
}

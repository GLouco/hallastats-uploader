using System.Collections.Concurrent;
using System.Reflection;

namespace HallaStatsUploader.Scout;

/// <summary>
/// Offline, zero-latency embedded PNG icon loader for official Brawlhalla rank tier emblems (Tin..Valhallan)
/// and weapon icons (Bow, Battle Boots, Blasters, Gauntlets, Katars, etc.).
/// </summary>
static class AssetIcons
{
    static readonly Assembly Asm = typeof(AssetIcons).Assembly;
    static readonly ConcurrentDictionary<string, Image?> Cache = new(StringComparer.OrdinalIgnoreCase);

    static readonly Dictionary<string, string> WeaponAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["battle boots"] = "boots",
        ["battleboots"] = "boots",
        ["boots"] = "boots",
        ["blasters"] = "pistol",
        ["pistol"] = "pistol",
        ["gauntlets"] = "fists",
        ["fists"] = "fists",
        ["katars"] = "katar",
        ["katar"] = "katar",
        ["rocket lance"] = "rocketlance",
        ["rocketlance"] = "rocketlance",
        ["lance"] = "rocketlance",
        ["chakrams"] = "chakram",
        ["chakram"] = "chakram",
        ["greatsword"] = "greatsword",
        ["great sword"] = "greatsword",
        ["hammer"] = "hammer",
        ["sword"] = "sword",
        ["spear"] = "spear",
        ["axe"] = "axe",
        ["bow"] = "bow",
        ["scythe"] = "scythe",
        ["cannon"] = "cannon",
        ["orb"] = "orb",
        ["unarmed"] = "unarmed",
    };

    /// <summary>Maps tier string (e.g. "Gold 4", "Platinum 2", "Diamond", "Valhallan") to its embedded PNG emblem.</summary>
    public static Image? GetTierIcon(string? tier)
    {
        if (string.IsNullOrWhiteSpace(tier)) return LoadEmbedded("tiers.unranked.png");
        var slug = string.Join("-", tier.Trim().ToLowerInvariant().Split([' ', '_', '-'], StringSplitOptions.RemoveEmptyEntries));
        var exact = LoadEmbedded($"tiers.{slug}.png");
        if (exact != null) return exact;

        var baseTier = slug.Split('-')[0];
        return LoadEmbedded($"tiers.{baseTier}.png") ?? LoadEmbedded("tiers.unranked.png");
    }

    /// <summary>Maps weapon display name (e.g. "Battle Boots", "Bow", "Blasters") to its embedded PNG icon.</summary>
    public static Image? GetWeaponIcon(string? weaponName)
    {
        if (string.IsNullOrWhiteSpace(weaponName)) return null;
        var clean = weaponName.Trim();
        var key = WeaponAliases.TryGetValue(clean, out var mapped)
            ? mapped
            : new string(clean.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());
        if (string.IsNullOrEmpty(key)) return null;
        return LoadEmbedded($"weapons.{key}.png");
    }

    static Image? LoadEmbedded(string logicalName)
    {
        return Cache.GetOrAdd(logicalName, static name =>
        {
            try
            {
                using var stream = Asm.GetManifestResourceStream(name);
                if (stream == null) return null;
                using var raw = Image.FromStream(stream);
                return new Bitmap(raw); // decoupled bitmap copy
            }
            catch
            {
                return null;
            }
        });
    }
}

using System;
using System.Collections.Generic;
using System.Xml.Linq;

namespace Ms2.Ui;

/// <summary>
/// The older guild level system, which the global client keeps beside the newer one and uses while feature GuildSystem01 is off: the levels
/// of table/GuildExp.xml (LoadGuildExp @0x140319d50 there), and what the client script computes from the places a guild has: the most its
/// fund holds, the price of a guild skill, and the next step of places with its price.
/// </summary>
public static class OldGuildLevels
{
    /// <summary>No guild has more places (CanExtendCapacity @0x140310f10 there).</summary>
    public const int MostPlaces = 70;

    /// <summary>The experience each level ends at.</summary>
    public static Dictionary<int, int> Levels(XDocument guildExp)
    {
        var levels = new Dictionary<int, int>();
        if (guildExp?.Root is not { Name.LocalName: "ms2" } root) return levels;
        foreach (var e in root.Elements("guildExp"))
            if (int.TryParse((string)e.Attribute("level"), out int level) && int.TryParse((string)e.Attribute("value"), out int value) && level > 0) levels[level] = value;
        return levels;
    }

    /// <summary>From how many places on: the fund's limit, and the next step's places and price.</summary>
    static readonly (int Places, int FundMax, int Next, int Price)[] Steps =
    {
        (70, 20000, -1, 0), (60, 17000, 70, 20_000_000), (50, 14000, 60, 10_000_000), (45, 12000, 50, 5_000_000), (40, 10000, 45, 2_000_000),
        (35, 9000, 40, 1_000_000), (30, 8000, 35, 500_000), (25, 5000, 30, 200_000),
    };

    static (int FundMax, int Next, int Price) Step(int places)
    {
        foreach (var s in Steps) if (places >= s.Places) return (s.FundMax, s.Next, s.Price);
        return (0, -1, 0);
    }

    /// <summary>calcGuildFundMax.</summary>
    public static int FundMax(int places) => Step(places).FundMax;
    /// <summary>calcGetExtendCapacity.</summary>
    public static int NextPlaces(int places) => Step(places).Next;
    /// <summary>calcGetExtendCapacityPrice.</summary>
    public static int NextPlacesPrice(int places) => Step(places).Price;

    /// <summary>calcGuildSkillCost: from the eleventh member on each one adds to the price, 5 % up to the twentieth and one more in each ten
    /// after them; the price is then rounded to tens. Past the most places it is a hundredfold. The script takes the guild's places too and
    /// does not use them.</summary>
    public static int SkillCost(int members, int cost)
    {
        if (members <= 10) return cost;
        if (members > MostPlaces) return cost * 100;
        int percent = 100;
        for (int ten = 1; ten * 10 < members; ten++) percent += Math.Min(members - ten * 10, 10) * (ten + 4);
        return (int)(Math.Floor(cost * (long)percent / 1000.0 + 0.5) * 10);
    }
}

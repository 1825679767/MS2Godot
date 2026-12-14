using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>UIGuildDialog::vfunc_45 (@0x141962650, uiguilddialog.cpp:431-562): the movie's "getTooltip" by control name.</summary>
public class GuildTooltipTests
{
    // levels 1..3: accumulated exp 0 (level 0), 100, 300, 600
    static readonly int[] Accum = { 0, 100, 300, 600 };

    static GuildDialogController Make(int exp, int rate = 0, Func<int, bool> features = null)
    {
        var b = GuildDialogTests.InGuild();
        b.Info.Exp = exp;
        b.LevelByExp = e => { for (int i = 1; i < Accum.Length; i++) if (e < Accum[i]) return i; return 3; };
        b.Property = level => level > 0 ? new GuildProperty(level * 1000L, 5) : null;
        var strings = new Dictionary<string, string>
        {
            ["s_guild_ui_info_guild_exp"] = "Exp {0}/{1}",
            ["s_guild_ui_info_guild_exp_event"] = "Exp x{0}: {1}/{2}",
            ["s_guild_ui_info_guild_exp_max"] = "Max level",
            ["s_guild_ui_info_guild_exp_tooltip"] = "about exp.",
            ["s_guild_ui_info_guild_fund_tooltip"] = "fund max {0}.",
            ["s_guild_ui_info_guild_raid_tooltip"] = " raid.",
        };
        return new GuildDialogController(b)
        {
            Common = id => id == 0x3f6 ? "joined {0} / {1}" : id == 0x3f7 ? "{0} pts" : $"c{id:x}",
            CommonByKey = k => strings.GetValueOrDefault(k, ""),
            LevelByExp = b.LevelByExp,
            AccumExp = l => l <= 0 || l >= Accum.Length ? 0 : Accum[l],
            MaxLevel = () => 3,
            GuildExpRate = () => rate,
            PlayerName = () => "Ma",
            FeatureEnabled = features ?? (_ => false),
        };
    }

    static string Text(IDictionary<string, object> tip) => tip == null ? null : (string)tip["text"];

    /// <summary>:504-538: the exp of the level (have/need), the event bonus text with one decimal unless the factor is whole,
    /// the max level text on the last level, and no tooltip at level 0 (align 1 in every case).</summary>
    [Test]
    public void TheGaugeTooltipShowsTheLevelsExpAndTheEventBonus()
    {
        var gauge = new object[] { "m_guildLevelGauge" };
        Assert.That(Text(Make(150).GetTooltip(gauge)), Is.EqualTo("Exp 50/200"), "level 2: 150-100 of 300-100");
        Assert.That(Text(Make(150, 5000).GetTooltip(gauge)), Is.EqualTo("Exp x1.5: 50/200"), "rate 5000 = 1.5, one decimal");
        Assert.That(Text(Make(150, 10000).GetTooltip(gauge)), Is.EqualTo("Exp x2: 50/200"), "a whole factor has no decimal");
        Assert.That(Text(Make(150, 10500).GetTooltip(gauge)), Is.EqualTo("Exp x2: 50/200"), "2.05: the tenths (20) are whole, so %.0f");
        Assert.That(Text(Make(150, 15000).GetTooltip(gauge)), Is.EqualTo("Exp x2.5: 50/200"));
        Assert.That(Text(Make(700, 5000).GetTooltip(gauge)), Is.EqualTo("Max level"), "the last level replaces the text");
        Assert.That(Make(150).GetTooltip(gauge)["tooltipAlign"], Is.EqualTo(1));
        var none = Make(0);
        none.LevelByExp = _ => 0;
        Assert.That(none.GetTooltip(gauge), Is.Null, "level 0: the return value stays unset");
    }

    /// <summary>:475-500: the info texts of m_expInfo and m_goldInfo (the fund max of the level), the raid line only with feature 0x79.</summary>
    [Test]
    public void TheInfoTooltipsAddTheRaidLineOnlyWithItsFeature()
    {
        Assert.That(Text(Make(150).GetTooltip(new object[] { "m_expInfo" })), Is.EqualTo("about exp."));
        Assert.That(Text(Make(150, 0, id => id == 0x79).GetTooltip(new object[] { "m_expInfo" })), Is.EqualTo("about exp. raid."));
        Assert.That(Text(Make(150).GetTooltip(new object[] { "m_goldInfo" })), Is.EqualTo("fund max 2,000."));
        Assert.That(Text(Make(150, 0, id => id == 0x79).GetTooltip(new object[] { "m_goldInfo" })), Is.EqualTo("fund max 2,000. raid."));
        var noProperty = Make(150);
        noProperty.Book.Property = _ => null;
        Assert.That(noProperty.GetTooltip(new object[] { "m_goldInfo" }), Is.Null);
    }

    /// <summary>member_memo (align 5; none for an empty memo or an unknown member) and m_participate (the local player's two counts, no align).</summary>
    [Test]
    public void TheMemberTooltipsReadTheMembersRecord()
    {
        var c = Make(150);
        var me = c.Book.FindMemberByName("Ma");
        me.Memo = "hello";
        me.Fe0 = 3; me.Fe4 = 9;
        var memo = c.GetTooltip(new object[] { "member_memo", "Ma" });
        Assert.That((Text(memo), memo["tooltipAlign"]), Is.EqualTo(("hello", 5)));
        me.Memo = "";
        Assert.That(c.GetTooltip(new object[] { "member_memo", "Ma" }), Is.Null);
        Assert.That(c.GetTooltip(new object[] { "member_memo", "Nobody" }), Is.Null);
        var part = c.GetTooltip(new object[] { "m_participate" });
        Assert.That(Text(part), Is.EqualTo("joined 3 / 9"));
        Assert.That(part.ContainsKey("tooltipAlign"), Is.False);
        Assert.That(c.GetTooltip(new object[] { "unknown" }), Is.Null);
    }

    /// <summary>campionship_grade: the seven grades' names and points of the season, none without a season.</summary>
    [Test]
    public void TheChampionshipGradeTooltipListsTheSevenGrades()
    {
        var c = Make(150);
        c.Book.ServerTime = () => 4_000_000_000;
        c.StringTableText = (table, id) => $"T{table:x}:{id}";
        Assert.That(c.GetTooltip(new object[] { "campionship_grade" }), Is.Null, "no season: nothing");
        c.Book.Seasons = new Ms2.Formats.World.SeasonDataTable(System.Xml.Linq.XDocument.Parse(SeasonXml), "GuildPvP");
        c.Book.ServerTime = () => 4_000_000_000;
        c.Book.ZoneOffset = () => 0;
        var tip = c.GetTooltip(new object[] { "campionship_grade" });
        Assert.That(tip["tooltip"], Is.EqualTo("guild_champion_ship_tooltip"));
        Assert.That(tip["tooltipAlign"], Is.EqualTo(7));
        for (int g = 1; g < 8; g++)
            Assert.That((tip["rankName" + g], tip["score" + g]), Is.EqualTo(($"T2d:{g}", $"{g * 10} pts")));
    }

    const string SeasonXml = "<ms2><Season seasonID=\"4\" seasonName=\"s\" eventStart=\"2022-1-1-0-0-0\" eventEnd=\"2099-1-1-0-0-0\" grade1=\"10\" grade2=\"20\" grade3=\"30\" grade4=\"40\" grade5=\"50\" grade6=\"60\" grade7=\"70\"/></ms2>";
}

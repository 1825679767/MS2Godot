using System.Xml.Linq;
using Ms2.Formats.Options;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>The character file's "etc" block, the tracked quest (Unk_GsEtc: FUN_141261780, LoadGameOptionEtc @0x141261810,
/// SaveGameOptionEtc @0x1412619e0; CQuestNavigator OnCreateMyPC reads it and SelectQuest writes it, questnavigator.cpp:247-299).</summary>
public class EtcOptionTests
{
    static GameOption.Etc Loaded(string xml)
    {
        var e = new GameOption.Etc();
        e.Load(XDocument.Parse(xml));
        return e;
    }

    [Test]
    public void TheTrackedQuestResetsToNoneAndIsReadFromTracingQuestId()
    {
        Assert.That(Loaded("<ms2/>").TracingQuestId, Is.EqualTo(0u));
        Assert.That(Loaded("<ms2><etc notAKeyOfOurs=\"4\"/></ms2>").TracingQuestId, Is.EqualTo(0u));
        Assert.That(Loaded("<ms2><etc tracingQuestID=\"60100045\"/></ms2>").TracingQuestId, Is.EqualTo(60100045u));
        Assert.That(Loaded("<ms2><etc tracingQuestID=\"junk\"/></ms2>").TracingQuestId, Is.EqualTo(0u), "no digits read as 0");
    }

    [Test]
    public void SavingWritesTheQuestIdAndKeepsTheBlocksOtherKeys()
    {
        var d = XDocument.Parse("<ms2><etc notAKeyOfOurs=\"3\" tracingQuestID=\"5\"/><status x=\"1\"/></ms2>");
        var e = new GameOption.Etc { TracingQuestId = 91000070 };
        e.Save(d);
        Assert.That((string)d.Root.Element("etc").Attribute("tracingQuestID"), Is.EqualTo("91000070"));
        Assert.That((string)d.Root.Element("etc").Attribute("notAKeyOfOurs"), Is.EqualTo("3"));
        Assert.That(d.Root.Elements("etc").Count(), Is.EqualTo(1));
        Assert.That(Loaded(d.ToString()).TracingQuestId, Is.EqualTo(91000070u));

        // a file without the block gets it; the cleared quest is written as 0, so a relog does not bring the old one back
        var bare = XDocument.Parse("<ms2/>");
        new GameOption.Etc { TracingQuestId = 7 }.Save(bare);
        Assert.That((string)bare.Root.Element("etc").Attribute("tracingQuestID"), Is.EqualTo("7"));
        new GameOption.Etc().Save(bare);
        Assert.That((string)bare.Root.Element("etc").Attribute("tracingQuestID"), Is.EqualTo("0"));
    }
    /// <summary>m_nAutoFishingLastExtendMoneyType (+0x2c): reset -1 (FUN_141261780), read with ReadGameOptionInt and written with
    /// WriteGameOptionInt between the instrument package index and the traced quest (LoadGameOptionEtc / SaveGameOptionEtc).</summary>
    [Test]
    public void TheAutoFishingMoneyTypeResetsToMinusOneAndRoundTrips()
    {
        Assert.That(Loaded("<ms2/>").AutoFishingLastExtendMoneyType, Is.EqualTo(-1));
        Assert.That(Loaded("<ms2><etc autoFishingLastExtendMoneyType=\"2\"/></ms2>").AutoFishingLastExtendMoneyType, Is.EqualTo(2));
        Assert.That(Loaded("<ms2><etc autoFishingLastExtendMoneyType=\"0\"/></ms2>").AutoFishingLastExtendMoneyType, Is.EqualTo(0));
        Assert.That(Loaded("<ms2><etc autoFishingLastExtendMoneyType=\"-1\"/></ms2>").AutoFishingLastExtendMoneyType, Is.EqualTo(-1));
        var d = XDocument.Parse("<ms2><etc notAKeyOfOurs=\"1\"/></ms2>");
        new GameOption.Etc { AutoFishingLastExtendMoneyType = 2 }.Save(d);
        Assert.That((string)d.Root.Element("etc").Attribute("autoFishingLastExtendMoneyType"), Is.EqualTo("2"));
        Assert.That(Loaded(d.ToString()).AutoFishingLastExtendMoneyType, Is.EqualTo(2));
        Assert.That((string)d.Root.Element("etc").Attribute("notAKeyOfOurs"), Is.EqualTo("1"), "the other keys stay");
        new GameOption.Etc().Save(d);
        Assert.That((string)d.Root.Element("etc").Attribute("autoFishingLastExtendMoneyType"), Is.EqualTo("-1"));
    }

    /// <summary>m_nAutoFishingLastPackageIndex and m_nAutoPlayInstrumentLastPackageIndex: reset 2 (gameoptionstruct.cpp:3260-3261), written
    /// between the quest flags and the money type (:3297-3298).</summary>
    [Test]
    public void TheLastPackagesResetToTwoAndRoundTripInTheClientsOrder()
    {
        var none = Loaded("<ms2/>");
        Assert.That((none.AutoFishingLastPackageIndex, none.AutoPlayInstrumentLastPackageIndex), Is.EqualTo((2, 2)));
        var d = XDocument.Parse("<ms2/>");
        new GameOption.Etc { AutoFishingLastPackageIndex = 0, AutoPlayInstrumentLastPackageIndex = 1 }.Save(d);
        var back = Loaded(d.ToString());
        Assert.That((back.AutoFishingLastPackageIndex, back.AutoPlayInstrumentLastPackageIndex), Is.EqualTo((0, 1)));
        var keys = d.Root.Element("etc").Attributes().Select(a => a.Name.LocalName).ToList();
        int at = keys.IndexOf("displayRepeatQuest");
        Assert.That(keys.GetRange(at + 1, 3), Is.EqualTo(new[] { "autoFishingLastPackageIndex", "autoPlayInstrumentLastPackageIndex", "autoFishingLastExtendMoneyType" }));
    }

    /// <summary>m_bInformGuildArenaMatching: reset true (FUN_141261780), read and written as "etc"/"informGuildArenaMatching"
    /// (LoadGameOptionEtc / SaveGameOptionEtc); the guild dialog's championship check box sets it (OnChangedInformArenaMatching).</summary>
    [Test]
    public void TheGuildArenaMatchingFlagResetsOnAndRoundTrips()
    {
        Assert.That(Loaded("<ms2/>").InformGuildArenaMatching, Is.True);
        Assert.That(Loaded("<ms2><etc informGuildArenaMatching=\"false\"/></ms2>").InformGuildArenaMatching, Is.False);
        Assert.That(Loaded("<ms2><etc informGuildArenaMatching=\"junk\"/></ms2>").InformGuildArenaMatching, Is.True, "neither word keeps the value");
        var d = XDocument.Parse("<ms2><etc notAKeyOfOurs=\"3\"/></ms2>");
        new GameOption.Etc { InformGuildArenaMatching = false }.Save(d);
        Assert.That((string)d.Root.Element("etc").Attribute("informGuildArenaMatching"), Is.EqualTo("false"));
        Assert.That(Loaded(d.ToString()).InformGuildArenaMatching, Is.False);
        Assert.That((string)d.Root.Element("etc").Attribute("notAKeyOfOurs"), Is.EqualTo("3"));
    }

    /// <summary>m_bInformRankDuelMatchingObserve: reset false (FUN_141261780), read and written as
    /// "etc"/"informRankDuelMatchingObserve" right after the guild championship flag (LoadGameOptionEtc / SaveGameOptionEtc).</summary>
    [Test]
    public void TheRankDuelObserveFlagResetsOffAndRoundTrips()
    {
        Assert.That(Loaded("<ms2/>").InformRankDuelMatchingObserve, Is.False);
        Assert.That(Loaded("<ms2><etc informRankDuelMatchingObserve=\"true\"/></ms2>").InformRankDuelMatchingObserve, Is.True);
        var d = XDocument.Parse("<ms2><etc notAKeyOfOurs=\"3\"/></ms2>");
        new GameOption.Etc { InformRankDuelMatchingObserve = true }.Save(d);
        Assert.That((string)d.Root.Element("etc").Attribute("informRankDuelMatchingObserve"), Is.EqualTo("true"));
        Assert.That(Loaded(d.ToString()).InformRankDuelMatchingObserve, Is.True);
        Assert.That((string)d.Root.Element("etc").Attribute("notAKeyOfOurs"), Is.EqualTo("3"));
        new GameOption.Etc().Save(d);
        Assert.That((string)d.Root.Element("etc").Attribute("informRankDuelMatchingObserve"), Is.EqualTo("false"));
    }

    /// <summary>m_bDisplayEpicQuest, m_bDisplayWorldQuestV2, m_bDisplayRepeatQuest: reset true (FUN_141261780), read and written
    /// between the currency overflow time and the auto fishing keys (LoadGameOptionEtc :3275-3277, SaveGameOptionEtc :3294-3296).</summary>
    [Test]
    public void TheQuestDisplayFlagsResetOnAndRoundTripInTheClientsOrder()
    {
        static (bool, bool, bool) Flags(GameOption.Etc e) => (e.DisplayEpicQuest, e.DisplayWorldQuestV2, e.DisplayRepeatQuest);
        Assert.That(Flags(Loaded("<ms2/>")), Is.EqualTo((true, true, true)));
        Assert.That(Flags(Loaded("<ms2><etc displayEpicQuest=\"false\" displayRepeatQuest=\"junk\"/></ms2>")), Is.EqualTo((false, true, true)));
        for (int bits = 0; bits < 8; bits++)
        {
            var want = ((bits & 1) != 0, (bits & 2) != 0, (bits & 4) != 0);
            var d = XDocument.Parse("<ms2/>");
            var e = new GameOption.Etc();
            (e.DisplayEpicQuest, e.DisplayWorldQuestV2, e.DisplayRepeatQuest) = want;
            e.Save(d);
            Assert.That(Flags(Loaded(d.ToString())), Is.EqualTo(want));
            var names = d.Root.Element("etc").Attributes().Select(a => a.Name.LocalName).ToList();
            int at = names.IndexOf("lastCheckDontAskCurrencyOverflow");
            Assert.That(names.Skip(at + 1).Take(4), Is.EqualTo(new[]
                { "displayEpicQuest", "displayWorldQuestV2", "displayRepeatQuest", "autoFishingLastPackageIndex" }));
        }
    }

    [Test]
    public void TheCubeBuyDontAskTimeReadsLikeAtoi64AndSavesAfterTheObserveFlag()
    {
        Assert.That(Loaded("<ms2/>").LastCheckDontAskCubeBuy, Is.EqualTo(0L), "reset 0");
        Assert.That(Loaded("<ms2><etc lastCheckDontAskCubeBuy=\"1765000000\"/></ms2>").LastCheckDontAskCubeBuy, Is.EqualTo(1765000000L));
        Assert.That(Loaded("<ms2><etc lastCheckDontAskCubeBuy=\"junk\"/></ms2>").LastCheckDontAskCubeBuy, Is.EqualTo(0L), "no digits read as 0");
        Assert.That(Loaded("<ms2><etc lastCheckDontAskCubeBuy=\" -5x\"/></ms2>").LastCheckDontAskCubeBuy, Is.EqualTo(-5L));
        Assert.That(Loaded("<ms2><etc lastCheckDontAskCubeBuy=\"99999999999999999999\"/></ms2>").LastCheckDontAskCubeBuy, Is.EqualTo(long.MaxValue), "overflow saturates");
        Assert.That(Loaded("<ms2><etc lastCheckDontAskCubeBuy=\"-9223372036854775809\"/></ms2>").LastCheckDontAskCubeBuy, Is.EqualTo(long.MinValue));

        var d = XDocument.Parse("<ms2><etc notAKeyOfOurs=\"3\"/></ms2>");
        new GameOption.Etc { LastCheckDontAskCubeBuy = 1765000123L }.Save(d);
        var etc = d.Root.Element("etc");
        Assert.That((string)etc.Attribute("lastCheckDontAskCubeBuy"), Is.EqualTo("1765000123"));
        Assert.That((string)etc.Attribute("notAKeyOfOurs"), Is.EqualTo("3"), "the other keys stay");
        var names = new System.Collections.Generic.List<string>();
        foreach (var a in etc.Attributes()) names.Add(a.Name.LocalName);
        Assert.That(names.IndexOf("lastCheckDontAskCubeBuy"), Is.EqualTo(names.IndexOf("informRankDuelMatchingObserve") + 1),
            "written right after the rank duel observe flag (SaveGameOptionEtc :3290-3291)");
        Assert.That(Loaded(d.ToString()).LastCheckDontAskCubeBuy, Is.EqualTo(1765000123L));
    }

    [Test]
    public void OpenBoxAndCurrencyOverflowDontAskTimesReadLikeAtoi64AndRoundTrip()
    {
        // LoadGameOptionEtc (gameoptionstruct.cpp:3273-3274) reads both with ReadGameOptionInt64, matching lastCheckDontAskCubeBuy.
        Assert.That(Loaded("<ms2/>").LastCheckDontAskOpenBoxMessage, Is.EqualTo(0L));
        Assert.That(Loaded("<ms2/>").LastCheckDontAskCurrencyOverflow, Is.EqualTo(0L));
        Assert.That(Loaded("<ms2><etc lastCheckDontAskOpenBoxMessage=\" -5x\" lastCheckDontAskCurrencyOverflow=\" -9y\"/></ms2>") is var neg
            && (neg.LastCheckDontAskOpenBoxMessage, neg.LastCheckDontAskCurrencyOverflow) == (-5L, -9L), Is.True);
        Assert.That(Loaded("<ms2><etc lastCheckDontAskOpenBoxMessage=\"99999999999999999999\" lastCheckDontAskCurrencyOverflow=\"99999999999999999999\"/></ms2>") is var sat
            && (sat.LastCheckDontAskOpenBoxMessage, sat.LastCheckDontAskCurrencyOverflow) == (long.MaxValue, long.MaxValue), Is.True,
            "ReadGameOptionInt64 saturates overflow to long.MaxValue");
        var d = XDocument.Parse("<ms2/>");
        new GameOption.Etc
        {
            LastCheckDontAskCubeBuy = 1765000100L,
            LastCheckDontAskOpenBoxMessage = 1765000200L,
            LastCheckDontAskCurrencyOverflow = 1765000300L,
        }.Save(d);
        var back = Loaded(d.ToString());
        Assert.That((back.LastCheckDontAskCubeBuy, back.LastCheckDontAskOpenBoxMessage, back.LastCheckDontAskCurrencyOverflow),
            Is.EqualTo((1765000100L, 1765000200L, 1765000300L)));
    }
}

using Ms2.Formats.Text;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The upper HUD notice's open client items: the notice map's CAtlMap iteration order (gamerule.cpp m_c18), the item commands
/// SetEventBoardText / SetEventBoardTextSpeed (usercommandcli.cpp:1138-1139) and the link's code page narrowing (FUN_1401d4330).
/// </summary>
public class NoticeFamilyPortTests
{
    static GameEventMessage Board(byte kind, params object[] events) =>
        new(kind, Array.Empty<ShutdownInteractObjectEvent>(), Array.Empty<int>(), false) { EventContexts = events };

    static string Joined(GameNotices n)
    {
        Assert.That(n.TryTakePending(out var text), Is.True);
        return text;
    }

    [Test]
    public void NoticeTextsFollowTheHashBinsNotTheArrivalOrder()
    {
        var n = new GameNotices(null);
        // 18 and 1 share bin 1 of the 17 bins; the later one is the head of the chain; bin 2 follows
        n.Apply(Board(1, new StringBoardEvent(18, 0, "t18"), new StringBoardEvent(1, 0, "t1"), new StringBoardEvent(2, 0, "t2")));
        Assert.That(Joined(n), Is.EqualTo("t1       t18       t2       "));
    }

    [Test]
    public void ALowIdComesBeforeAHighOneWhateverCameFirst()
    {
        var n = new GameNotices(null);
        n.Apply(Board(1, new StringBoardEvent(9, 0, "nine")));
        n.Apply(Board(1, new StringBoardEvent(3, 0, "three")));
        Assert.That(Joined(n), Is.EqualTo("three       nine       "));
    }

    [Test]
    public void AnEndedAndStartedAgainTextMovesToTheHeadOfItsBin()
    {
        var n = new GameNotices(null);
        n.Apply(Board(1, new StringBoardEvent(1, 0, "a"), new StringBoardEvent(18, 0, "b")));   // bin 1: 18, 1
        Assert.That(Joined(n), Is.EqualTo("b       a       "));
        n.Apply(Board(3, new StringBoardEvent(1, 0, "a2")));                                    // End + Start: 1 is the head again
        Assert.That(Joined(n), Is.EqualTo("a2       b       "));
    }

    [Test]
    public void AMapPastItsHighLoadRehashesAndReversesTheChainsItMerges()
    {
        var map = new AtlUintMap<int>();
        for (uint k = 0; k < 37; k++) map.SetAt(k, (int)k);
        map.SetAt(47, 47);                                      // 38 = floor(17 * 2.25): no rehash yet
        Assert.That(map.InOrder().Select(p => p.Key).Take(12), Is.EqualTo(new uint[]
        {   // bin 0: 34 17 0, bin 1: 35 18 1, bin 2: 36 19 2, bin 3: 20 3, ...
            34, 17, 0, 35, 18, 1, 36, 19, 2, 20, 3, 21
        }));
        map.SetAt(100, 100);                                    // the 39th: 53 bins (smallest prime >= 39 / 0.75)
        var order = map.InOrder().Select(p => p.Key).ToList();
        // 47 (old bin 13) is rehashed before 100 (old bin 15); both belong to bin 47 of 53, and the second one lands at its head
        Assert.That(order, Is.EqualTo(Enumerable.Range(0, 37).Select(i => (uint)i).Concat(new uint[] { 100, 47 })));
        Assert.That(map.Count, Is.EqualTo(39));
    }

    [Test]
    public void SetAtOfAHeldIdKeepsItsPlaceAndRemoveKeyDropsIt()
    {
        var map = new AtlUintMap<string>();
        map.SetAt(1, "a"); map.SetAt(18, "b"); map.SetAt(2, "c");   // bin 1: 18, 1
        map.SetAt(1, "a2");
        Assert.That(map.InOrder().Select(p => p.Value), Is.EqualTo(new[] { "b", "a2", "c" }));
        Assert.That(map.RemoveKey(18), Is.True);
        Assert.That(map.RemoveKey(18), Is.False);
        Assert.That(map.InOrder().Select(p => p.Value), Is.EqualTo(new[] { "a2", "c" }));
        map.RemoveAll();
        Assert.That(map.Count, Is.Zero);
    }

    [Test]
    public void ThePrimeTableAndThePickSizeFollowAtlcollH()
    {
        // s_anPrimes (atlcoll.h:2273): the table past 65537 has 82571, 104033, 131101, 165161, 208067, 262147 ...
        Assert.That(AtlUintMap<int>.PickSize(0), Is.EqualTo(17u));
        Assert.That(AtlUintMap<int>.PickSize(39), Is.EqualTo(53u));                // 52
        Assert.That(AtlUintMap<int>.PickSize(49153), Is.EqualTo(65537u));          // 65537.33 truncates to the prime itself
        Assert.That(AtlUintMap<int>.PickSize(49154), Is.EqualTo(82571u));
        Assert.That(AtlUintMap<int>.PickSize(78000), Is.EqualTo(104033u));         // 104000
        Assert.That(AtlUintMap<int>.PickSize(98326), Is.EqualTo(131101u));         // 131101.33 truncates to the prime itself
        Assert.That(AtlUintMap<int>.PickSize(120000), Is.EqualTo(165161u));
        Assert.That(AtlUintMap<int>.PickSize(156000), Is.EqualTo(208067u));        // 208000
        Assert.That(AtlUintMap<int>.PickSize(196000), Is.EqualTo(262147u));        // 261333
        Assert.That(AtlUintMap<int>.PickSize(240000), Is.EqualTo(330287u));
    }

    [Test]
    public void AMapGrowsWithItsCountShrinksBelowAQuarterAndRemoveAllStartsOver()
    {
        var map = new AtlUintMap<int>();
        for (uint k = 0; k < 120; k++) map.SetAt(k, 0);      // 39 -> 53 bins, 120 > 119 -> 163 bins
        Assert.That(map.BinCount, Is.EqualTo(163));
        // FreeNode (atlcoll.h:2572): below floor(163 / 4) = 40 elements the table shrinks to PickSize(count)
        for (uint k = 0; k < 80; k++) map.RemoveKey(k);      // 40 left: not below 40
        Assert.That(map.BinCount, Is.EqualTo(163));
        map.RemoveKey(80);                                   // 39 -> PickSize(39) = 53
        Assert.That(map.BinCount, Is.EqualTo(53));
        // the low threshold of a table under 83 bins is 0: a small table never shrinks
        for (uint k = 81; k < 119; k++) map.RemoveKey(k);
        Assert.That((map.Count, map.BinCount), Is.EqualTo((1, 53)));
        for (uint k = 0; k < 120; k++) map.SetAt(k, 0);
        map.RemoveAll();                                     // InitHashTable(PickSize(0)): 17 bins again
        Assert.That((map.Count, map.BinCount), Is.EqualTo((0, 17)));
    }

    [Test]
    public void AShrinkRehashKeepsTheBinOrderOfTheClient()
    {
        // the walk after a shrink: old bins in order, each chain head first, every pair pushed at the head of its new bin
        var map = new AtlUintMap<int>();
        for (uint k = 0; k < 120; k++) map.SetAt(k, 0);      // 163 bins, every key alone in its bin
        for (uint k = 0; k < 81; k++) map.RemoveKey(k);      // 39 left (81..119) -> 53 bins
        Assert.That(map.BinCount, Is.EqualTo(53));
        // 81..119 sit alone in their old bins, walked ascending, so within a new bin the larger key was pushed last = head
        var got = map.InOrder().Select(p => p.Key).ToList();
        Assert.That(got.Count, Is.EqualTo(39));
        foreach (var chain in got.GroupBy(k => k % 53)) Assert.That(chain.ToList(), Is.EqualTo(chain.OrderByDescending(k => k).ToList()));
        Assert.That(got.Select(k => k % 53), Is.Ordered);
    }

    [Test]
    public void OneIdMapHoldsEveryNoticeEventLikeTheClientsEventManager()
    {
        // GameEventManagerCli::Add (:211): an id held by any event type is rejected; Packet2 removes only held ids
        var n = new GameNotices(null);
        n.Apply(new GameEventMessage(1, Array.Empty<ShutdownInteractObjectEvent>(), Array.Empty<int>(), false)
        { HotTimes = new[] { new SpecialAbilityHotTimeEvent(5, false, "1", "1", "hot") } });
        n.Apply(Board(1, new StringBoardEvent(5, 0, "board")));                 // same id, another type: rejected
        Assert.That(Joined(n), Is.EqualTo("hot       "));
        // a hot time without text still holds its id: a later StringBoard of that id is rejected as well
        n.Apply(new GameEventMessage(1, Array.Empty<ShutdownInteractObjectEvent>(), Array.Empty<int>(), false)
        { HotTimes = new[] { new SpecialAbilityHotTimeEvent(6, false, "1", "1", "") } });
        n.Apply(Board(1, new StringBoardEvent(6, 0, "late")));
        Assert.That(n.Count, Is.EqualTo(1));
        n.Apply(new GameEventMessage(2, Array.Empty<ShutdownInteractObjectEvent>(), new[] { 6 }, false));
        n.Apply(Board(1, new StringBoardEvent(6, 0, "late")));                  // freed by the removal
        Assert.That(n.Count, Is.EqualTo(2));
    }

    sealed class Probe
    {
        public readonly List<string> Texts = new();
        public readonly List<float> Speeds = new();
        public readonly UserCommands.Hooks Hooks;
        public Probe() { Hooks = new() { SetNotice = Texts.Add, SetNoticeSpeed = Speeds.Add }; }
    }

    static readonly UserCommands Commands = new();

    [Test]
    public void SetEventBoardTextPassesTheWholeArgumentTextToTheNotice()
    {
        var p = new Probe();
        Assert.That(Commands.Execute("/SetEventBoardText Server  maintenance at 5", p.Hooks), Is.EqualTo(1));
        Assert.That(p.Texts, Is.EqualTo(new[] { "Server  maintenance at 5" }));
        Assert.That(Commands.Execute("/SetEventBoardText", p.Hooks), Is.EqualTo(1), "no text clears it");
        Assert.That(p.Texts[1], Is.EqualTo(""));
    }

    [Test]
    public void SetEventBoardTextSpeedTakesTheFirstArgumentAsAFloat()
    {
        var p = new Probe();
        Assert.That(Commands.Execute("/SetEventBoardTextSpeed 2.5 ignored", p.Hooks), Is.EqualTo(1));
        Assert.That(Commands.Execute("/SetEventBoardTextSpeed", p.Hooks), Is.EqualTo(1));
        Assert.That(Commands.Execute("/SetEventBoardTextSpeed abc", p.Hooks), Is.EqualTo(1));
        Assert.That(p.Speeds, Is.EqualTo(new[] { 2.5f, 0f, 0f }));
    }

    [Test]
    public void TheNoticeCommandsAnswerOneWithoutTheDialog()
    {
        var h = new UserCommands.Hooks();
        Assert.That(Commands.Execute("/SetEventBoardText x", h), Is.EqualTo(1));
        Assert.That(Commands.Execute("/SetEventBoardTextSpeed 3", h), Is.EqualTo(1));
    }

    [TestCase(949, "http://x.kr/a?q=\uD55C", "http://x.kr/a?q=\uD55C")]      // Korean page holds Hangul
    [TestCase(1252, "http://x.com/a?q=\uD55C", "http://x.com/a?q=?")]        // Western page: unrepresentable becomes ?
    [TestCase(1252, "http://x.com/caf\u00E9", "http://x.com/caf\u00E9")]      // but keeps its own accented letters
    [TestCase(932, "http://x.jp/\u3042\uD55C", "http://x.jp/\u3042?")]
    [TestCase(936, "http://x.cn/\u4E2D\u00E9", "http://x.cn/\u4E2D\u00E9")]
    public void TheLinkNarrowsToTheCodePage(int page, string link, string expected) =>
        Assert.That(CodePageText.Narrow(link, page), Is.EqualTo(expected));

    [Test]
    public void TheEmptyLinkStaysEmpty() => Assert.That(CodePageText.Narrow("", 949), Is.EqualTo(""));

    [Test]
    public void TheCodePageFollowsTheLanguage()
    {
        int[] pages = { 949, 932, 1252, 936, 1252, 1252, 1252, 1252, 949 };   // 0..7, 8 = any other
        for (int l = 0; l < pages.Length; l++) Assert.That(CodePageText.ForLanguage(l), Is.EqualTo(pages[l]), "language " + l);
        Assert.That(CodePageText.ForRegion("kr"), Is.EqualTo(949));
        Assert.That(CodePageText.ForRegion("na"), Is.EqualTo(1252));
    }
}

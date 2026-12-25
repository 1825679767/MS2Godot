using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The trade summary box through the real message box (MessageBoxController's movie and MessageBoxQueue, not a stubbed
/// AskSummary): Esc cancels and Enter confirms, a box shown over it keeps it queued, a queue clear never confirms, an offer
/// change or the trade's close takes it down, and the longest summary keeps the box with its buttons inside the stage.
/// The message box queue and its hooks are shared: the data sets run one after the other.
/// </summary>
[DataFixture]
[NonParallelizable]
public class TradeSummaryBoxTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();
    static GameTables tables { get => tablesBySet.Value; set => tablesBySet.Value = value; }
    static readonly PerDataSet<GameTables> tablesBySet = new();

    static void Init()
    {
        if (packs != null) return;
        packs = TestData.Packs(DataSets.Dir());
        src = TestData.Movies(packs);
        tables = GameTables.Shared(packs, "en");
    }

    Func<string, string> savedCommon;
    bool commonSaved;
    UiHost boxHost;
    MessageBoxController box;
    long nowMs = 1_000_000;

    /// <summary>The message box layer, as the HUD loads it, at the 1280x720 stage.</summary>
    void LoadBox()
    {
        Init();
        savedCommon = MessageBoxData.CommonByKey;
        commonSaved = true;
        MessageBoxData.CommonByKey = new GameStrings(packs, "en").Common();
        box = new MessageBoxController { NowMs = () => nowMs };    // the box's input grace on the ticks' clock
        var (_, p) = src.Open(box.Movie, r => r.Budget = 20_000_000);
        p.StageW = 1280; p.StageH = 720;
        boxHost = new UiHost(p, box, new UiModel(tables));
        Assert.That(boxHost.Load(), Is.True);
        for (int i = 0; i < 10; i++) p.Tick();
        MessageBoxQueue.Clear(0);
        KeyInput.ReleaseAll();
        MessageBoxQueue.Layer = box;
    }

    /// <summary>The trade window with both sides locked, the summary on, its box the real one (the default AskSummary).</summary>
    (UiHost, TradeDialogController, List<IOutPacket>) LoadTrade()
    {
        var sent = new List<IOutPacket>();
        var book = new TradeBook { Send = sent.Add, Common = id => $"#{id:x}" };
        var c = new TradeDialogController { Book = book, OwnedMeso = () => 5000 };
        var m = new UiModel(new GameTables(packs, "en")) { FeatureEnabledByName = f => LobbyFeatures.IsEnabled(packs, f) };
        m.Tables.TradeMinMeso = 100; m.Tables.TradeMaxMeso = 1_000_000; m.HasLocalPlayer = true;
        var (_, p) = src.Open(c.Movie, r => r.Budget = 20_000_000);
        p.StageW = 1280; p.StageH = 720; p.Translate = k => k.TrimStart('$');
        var h = new UiHost(p, c, m);
        Assert.That(h.Load(), Is.True);
        for (int i = 0; i < 10; i++) p.Tick();
        c.SetLatch(true, true);
        c.SetLatch(false, true);
        return (h, c, sent);
    }

    [TearDown]
    public void Drop()
    {
        if (commonSaved) MessageBoxData.CommonByKey = savedCommon;    // null by default: put back as it was
        commonSaved = false;
        MessageBoxQueue.Clear(1);
        MessageBoxQueue.Layer = null;
        KeyInput.ReleaseAll();
    }

    /// <summary>The movie's Confirm clicked a second after the last click (its ButtonDelayTimer drops a quicker one).</summary>
    static void ClickConfirm(UiHost h)
    {
        for (int i = 0; i < h.Player.FrameRate; i++) h.Player.Tick();
        h.Invoke(h.Child("m_btnConfirm"), "dispatchEvent",
            h.RT.Construct(h.RT.GetClass("flash.events.MouseEvent"), new object[] { "click" }));
    }

    void Ticks(int n) { for (int i = 0; i < n; i++) { nowMs += 17; boxHost.Player.Tick(); } }

    static (bool Confirm, bool Cancel) Buttons(UiHost h) =>
        (Rt.ToBoolean(h.Get(h.Child("m_btnConfirm"), "enabled")), Rt.ToBoolean(h.Get(h.Child("m_btnCancel"), "enabled")));

    [Test] [GameData]
    public void EscCancelsTheRealBoxAndEnterConfirms()
    {
        LoadBox();
        var (h, c, sent) = LoadTrade();
        ClickConfirm(h);
        Ticks(60);
        Assert.That(c.SummaryShown, Is.True);
        Assert.That(MessageBoxQueue.Current()?.Msg, Does.StartWith(TradeSummary.Title), "the summary is the box shown");
        Assert.That(Buttons(h), Is.EqualTo((false, false)), "the trade buttons wait under the box");

        box.ProcessKey("escape");
        Ticks(30);
        Assert.That(sent, Is.Empty, "Esc confirms nothing");
        Assert.That((c.SummaryShown, MessageBoxQueue.IsIdle), Is.EqualTo((false, true)));
        Assert.That(Buttons(h), Is.EqualTo((true, true)), "both trade buttons back");

        ClickConfirm(h);
        Ticks(60);
        box.ProcessKey("enter");
        Ticks(30);
        Assert.That(sent, Is.EqualTo(new[] { TradeRequest.Confirm() }), "Enter is the box's Yes: the one confirm");
        Assert.That(c.SummaryShown, Is.False);
    }

    /// <summary>The bag fills up while the question is open: its Yes confirms nothing, the question comes again and says so.</summary>
    [Test] [GameData]
    public void ABagThatFillsUpUnderTheBoxIsAskedAboutAgain()
    {
        LoadBox();
        var (h, c, sent) = LoadTrade();
        bool takes = true;
        c.BagTakes = _ => takes;
        ClickConfirm(h);
        Ticks(60);
        Assert.That(MessageBoxQueue.Current()?.Msg, Does.StartWith(TradeSummary.Title).And.Not.Contain(TradeSummary.NoRoomWarning));
        takes = false;
        box.ProcessKey("enter");
        h.Player.Tick();
        Ticks(60);
        Assert.That((sent.Count, c.SummaryShown), Is.EqualTo((0, true)));
        Assert.That(MessageBoxQueue.Current()?.Msg, Does.StartWith(TradeSummary.Title).And.Contain(TradeSummary.NoRoomWarning));
        box.ProcessKey("enter");
        h.Player.Tick();
        Ticks(30);
        Assert.That(sent, Is.EqualTo(new[] { TradeRequest.Confirm() }), "told, and still wanted");
        Assert.That((c.SummaryShown, MessageBoxQueue.IsIdle), Is.EqualTo((false, true)));
    }

    [Test] [GameData]
    public void ABoxShownOverTheSummaryLeavesItQueuedAndUnanswered()
    {
        LoadBox();
        var (h, c, sent) = LoadTrade();
        ClickConfirm(h);
        Ticks(60);
        int other = -1;
        MessageBoxQueue.ShowWithCallback("other", 1, (b, _) => { other = b; return true; });
        Ticks(30);
        Assert.That(MessageBoxQueue.Current()?.Msg, Is.EqualTo("other"));
        Assert.That((sent.Count, c.SummaryShown), Is.EqualTo((0, true)), "the summary waits behind it, unanswered");

        box.ProcessKey("escape");
        Ticks(30);
        Assert.That(other, Is.EqualTo(1), "Esc answered the box on top");
        Assert.That(MessageBoxQueue.Current()?.Msg, Does.StartWith(TradeSummary.Title), "the summary is back");
        Assert.That(sent, Is.Empty);

        box.ProcessKey("escape");
        Ticks(30);
        Assert.That((sent.Count, c.SummaryShown), Is.EqualTo((0, false)));
        Assert.That(Buttons(h), Is.EqualTo((true, true)));
    }

    [Test] [GameData]
    public void AQueueClearNeverConfirms()
    {
        LoadBox();
        var (h, c, sent) = LoadTrade();
        ClickConfirm(h);
        Ticks(60);
        Assert.That(c.SummaryShown, Is.True);
        MessageBoxQueue.Clear(0);    // a scene change closes every box with 0, the box's first button
        Ticks(30);
        Assert.That(sent, Is.Empty, "a box closed by the queue is no Yes");
        Assert.That(c.SummaryShown, Is.False);
        Assert.That(Buttons(h), Is.EqualTo((true, true)));
    }

    [Test] [GameData]
    public void AnOfferChangeOrTheCloseTakesTheRealBoxDown()
    {
        LoadBox();
        var (h, c, sent) = LoadTrade();
        ClickConfirm(h);
        Ticks(60);
        c.SetSideMeso(0, 700);
        Ticks(30);
        Assert.That((c.SummaryShown, MessageBoxQueue.IsIdle, MessageBoxQueue.Count), Is.EqualTo((false, true, 0)),
            "the stale box is gone, not left in the queue");

        c.SetLatch(false, true);
        ClickConfirm(h);
        Ticks(60);
        Assert.That(c.SummaryShown, Is.True);
        c.Close();
        Ticks(30);
        Assert.That((c.SummaryShown, MessageBoxQueue.IsIdle, MessageBoxQueue.Count), Is.EqualTo((false, true, 0)));
        Assert.That(sent.Where(p => p.Equals(TradeRequest.Confirm())), Is.Empty, "no confirm at any point");
    }

    [Test] [GameData]
    public void TheBoxFailingToShowGivesTheButtonsBack()
    {
        LoadBox();
        var (h, c, sent) = LoadTrade();
        MessageBoxQueue.Layer = null;    // no message box layer: the box cannot show
        ClickConfirm(h);
        for (int i = 0; i < 2; i++) h.Player.Tick();
        Assert.That(c.SummaryShown, Is.False);
        Assert.That(Buttons(h), Is.EqualTo((true, true)), "the trade is not left with both buttons off");
        Assert.That(sent, Is.Empty);
    }

    /// <summary>Both sides with five items, the item table's longest names, every level, five items no longer offered,
    /// mesos changed, the fee note: the box and its buttons stay inside the 720 high stage (the UI scales with the window,
    /// so this holds at 1080 too).</summary>
    [TestCase("Swift Shadow Top")]
    [TestCase(null)]    // the longest names of the data's item table
    [GameData]
    public void TheLongestSummaryKeepsTheBoxAndItsButtonsOnTheStage(string itemName)
    {
        LoadBox();
        if (itemName == null)
        {
            var longest = tables.ItemNames.Where(n => n != null).OrderByDescending(n => n.Length).Take(5).ToList();
            TestContext.WriteLine("longest names: " + string.Join(" | ", longest.Select(n => n.Length + " " + n)));
            itemName = longest[0];
        }
        static TradeSummary.Entry E(int id, long uid) => new(id, 1, 15, 5, 5, uid);
        var give = new TradeSummary.Offer(Enumerable.Range(0, 5).Select(i => E(11300073 + i, 100 + i)).ToList(), 999_999_999);
        var get = new TradeSummary.Offer(Enumerable.Range(0, 5).Select(i => E(11400048 + i, 200 + i)).ToList(), 999_999_999);
        var atLock = new TradeSummary.Offer(Enumerable.Range(0, 5).Select(i => E(11500048 + i, 300 + i)).ToList(), 888_888_888);
        // the longest meso line too: a fee (with the premium note, shown only with a fee) and the mesos at the first lock
        string text = TradeSummary.Text(give, get, atLock, 99_999_999, _ => itemName, r => 0xffe5a300u, "(Premium Discount)", noRoom: true);
        Assert.That(text, Does.Contain(TradeSummary.ChangedWarning).And.Contain(TradeSummary.RemovedHeader).And.Contain(TradeSummary.NoRoomWarning)
            .And.Contain("(fee 99,999,999) (Premium Discount)").And.Contain("(was 888,888,888)"));
        Assert.That(text.Split("<br>").Sum(TradeSummary.Lines), Is.LessThanOrEqualTo(TradeSummary.MaxLines),
            "the budget counts every line, the long meso line too (the stage has room past the budget, so the box alone would not show it)");
        MessageBoxQueue.ShowWithCallback(text, 1, (_, _) => true);
        Ticks(60);
        var mb = box.MovieBox();
        double y = Rt.ToNumber(boxHost.Get(mb, "y")), hgt = Rt.ToNumber(boxHost.Get(mb, "height"));
        TestContext.WriteLine($"'{itemName}': box y {y} height {hgt}");
        Assert.That(y, Is.GreaterThanOrEqualTo(0), "the box top on the stage");
        Assert.That(y + hgt, Is.LessThanOrEqualTo(720), "the box bottom, with its Yes and No, on the stage");
    }
}

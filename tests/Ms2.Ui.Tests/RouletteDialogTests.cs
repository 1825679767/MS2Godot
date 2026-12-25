using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The roulette dialog (uiroulettedialog, UIRouletteDialog 0x4e6d, uirewardnotify.cpp): <see cref="RouletteBoard"/> (what the two packet modes
/// keep and when they are dropped, the senders) and the movie of <see cref="RouletteDialogController"/> on the restored data (MS2_DATA) and the GMS2
/// data (MS2_GMS2_DATA). The board and the controller are new, so these do not compile on the old code.
/// </summary>
[DataFixture]
public class RouletteDialogTests
{
    static RouletteMessage Open(byte flag = 1) =>
        new(RouletteMessage.Open, flag, Enumerable.Range(0, 12).Select(i => new RouletteItem(0, 1, i + 1)).ToList(), 5, Array.Empty<RouletteSpin>());

    static RouletteMessage Spins(params int[] slots) =>
        new(RouletteMessage.Spin, 0, Array.Empty<RouletteItem>(), 0, slots.Select(s => new RouletteSpin(s, 0, 2, 1)).ToList());

    // ---- the board ----

    [Test]
    public void ModeOneOpensWhileClosedAndIsDroppedWhileOpen()
    {
        bool open = false;
        var b = new RouletteBoard { DialogOpen = () => open };
        Assert.That(b.Apply(Open()), Is.True);
        Assert.That((b.Items.Count, b.Flag, b.Extra), Is.EqualTo((12, (byte)1, 5)));
        open = true;
        Assert.That(b.Apply(Open(0)), Is.False, "a second open while the dialog is up is dropped");
        Assert.That(b.Flag, Is.EqualTo((byte)1));
    }

    [Test]
    public void ModeTwoNeedsTheOpenDialogAndRestartsTheIndex()
    {
        bool open = false;
        var b = new RouletteBoard { DialogOpen = () => open };
        Assert.That(b.Apply(Spins(3)), Is.False, "no dialog, no spins");
        open = true;
        b.SpinIndex = 4;
        Assert.That(b.Apply(Spins(3, 8)), Is.True);
        Assert.That((b.Spins.Count, b.SpinIndex), Is.EqualTo((2, 0)));
        Assert.That(b.Apply(Spins()), Is.False, "nothing to spin");
    }

    [Test]
    public void AnUnboundHookReadsClosedInsteadOfThrowing()
    {
        // the HUD teardown used to set the hook to null: a BonusGame packet or a talk set 16 button before the next HUD bound threw
        var b = new RouletteBoard { DialogOpen = null };
        Assert.That(b.Apply(Spins(3)), Is.False, "no hook, no spins");
        Assert.That(b.Apply(Open()), Is.True, "no hook reads closed, so mode 1 keeps the slots");
        var hud = new HookOwner(true);
        b.DialogOpen = hud.IsOpen;
        b.Unbind(new HookOwner(true));
        Assert.That(b.DialogOpen(), Is.True, "another owner's unbind keeps the hook");
        b.Unbind(hud);
        Assert.That(b.DialogOpen(), Is.False, "the owner's unbind sets it back to closed");
    }

    sealed class HookOwner
    {
        readonly bool open;
        public HookOwner(bool open) => this.open = open;
        public bool IsOpen() => open;
    }

    [Test]
    public void TheSendersWriteTheStartWithAtoiAndTheEnd()
    {
        var sent = new List<IOutPacket>();
        var b = new RouletteBoard { Send = sent.Add };
        b.SendStart("12abc"); b.SendStart(""); b.SendEnd();
        Assert.That(sent, Is.EqualTo(new IOutPacket[] { new BonusGameRequest(BonusGameRequest.LoadCommand, 12), new BonusGameRequest(BonusGameRequest.LoadCommand, 0), new BonusGameRequest(BonusGameRequest.EndCommand) }));
    }

    // ---- the movie ----

    static readonly PerDataSet<(PackSet, MovieSource)> dataBySet = new();
    static (PackSet, MovieSource) SetData()
    {
        if (dataBySet.Value.Item1 == null)
        {
            var p = TestData.Packs(DataSets.Dir());
            dataBySet.Value = (p, TestData.Movies(p));
        }
        return dataBySet.Value;
    }

    static IEnumerable<TestCaseData> Sets()
    {
        yield return DataSets.Name != "gms2" ? new TestCaseData("restore").SetName("Restore") : new TestCaseData("gms2").SetName("Gms2");
    }

    sealed class Opened
    {
        public RouletteDialogController C; public RouletteBoard Board; public UiHost Host; public Runtime Rt; public Player P;
        public List<IOutPacket> Sent = new(); public int TalkEnds;
    }

    static Opened OpenDialog(string set, int first = 11300001)
    {
        var (packs, src) = SetData();
        var tables = GameTables.Shared(packs, "en");
        var model = new UiModel(tables) { FeatureEnabledByName = f => LobbyFeatures.IsEnabled(packs, f), HasLocalPlayer = true };
        var o = new Opened();
        o.Board = new RouletteBoard { Send = o.Sent.Add };
        var ids = new[] { first, 12000001, 20000001, 30000001, 20300001 }.Where(i => !string.IsNullOrEmpty(tables.ItemName(i))).ToArray();
        Assume.That(ids, Is.Not.Empty, "no known item to put on the roulette");
        var items = Enumerable.Range(0, 12).Select(i => new RouletteItem(ids[i % ids.Length], 1, i + 1)).ToList();
        Assert.That(o.Board.Apply(new RouletteMessage(RouletteMessage.Open, 1, items, 0, Array.Empty<RouletteSpin>())), Is.True);
        o.Board.DialogOpen = () => true;     // the dialog is up from here on
        var c = new RouletteDialogController(o.Board) { SendTalkEnd = () => o.TalkEnds++ };
        var (rt, p) = src.Open(c.Movie, x => x.Budget = 40_000_000);
        p.StageW = 1280; p.StageH = 720;
        var host = new UiHost(p, c, model);
        Assert.That(host.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 30; i++) p.Tick();
        o.C = c; o.Host = host; o.Rt = rt; o.P = p;
        return o;
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void TheMovieBindsTheTwelveSlotsAndTheirTooltips(string set)
    {
        var o = OpenDialog(set);
        var c = o.C;
        Assert.That(c.Movie, Is.EqualTo("uiroulettedialog"));
        Assert.That(c.TypeName, Is.EqualTo("RouletteDialog"));
        Assert.That(c.Binds, Has.Count.EqualTo(12));
        Assert.That(c.Binds[0], Is.EqualTo("RouletteDialog_1"));
        Assert.That(c.Model.ItemSlots.ContainsKey("RouletteDialog_12"), Is.True);
        Assert.That(c.GetTooltip(new object[] { "slot_3" }), Is.Not.Null);
        Assert.That(c.GetTooltip(new object[] { "resultItem", 5u }), Is.Not.Null);
        Assert.That(c.GetTooltip(new object[] { "resultItem", 13u }), Is.Null, "past the twelve slots");
        Assert.That(c.GetTooltip(new object[] { "other" }), Is.Null);
        Assert.That(o.Rt.Errors, Is.Empty);
    }

    /// <summary>uirewardnotify.cpp:1058 and :1079: a skill book of the global data shows the skill it teaches beside it.</summary>
    [TestCaseSource(nameof(Sets))]
    [GameData("gms2")]
    public void ASkillBookOnTheRouletteShowsItsSkill(string set)
    {
        var o = OpenDialog(set, Gms2SkillBookTooltipTests.Book);
        Gms2SkillBookTooltipTests.SetPlayer(o.C.Model);
        Gms2SkillBookTooltipTests.IsBook(o.C.GetTooltip(new object[] { "slot_1" }), o.C.Model, Gms2SkillBookTooltipTests.Book);
        Gms2SkillBookTooltipTests.IsBook(o.C.GetTooltip(new object[] { "resultItem", 1u }), o.C.Model, Gms2SkillBookTooltipTests.Book);
        Assert.That(o.C.GetTooltip(new object[] { "slot_2" })["tooltip"], Is.Not.EqualTo(ItemTooltip.CompareSkill));
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void OneSpinPlaysTheSelectSoundShowsTheRewardAndSendsTheEnd(string set)
    {
        var o = OpenDialog(set);
        var c = o.C;
        var notices = new List<(int, int)>();
        c.RewardNotice = (id, rank) => notices.Add((id, rank));
        var stopped = new List<long>();
        c.PlayHandleSound = _ => 7;
        c.StopSound = stopped.Add;
        o.Board.Apply(Spins(6));
        c.StartSpins();
        Assert.That(c.SpinCalls, Is.EqualTo(new[] { 7 }), "the slot is 1-based in the movie");
        Assert.That(c.Played, Is.EqualTo(new[] { RouletteDialogController.StartSound }));
        c.OnCallback("onSpinResult", Array.Empty<object>());
        Assert.That(c.Played[^1], Is.EqualTo(RouletteDialogController.SelectSound));
        c.OnCallback("onSpinComplete", Array.Empty<object>());
        Assert.That(notices, Has.Count.EqualTo(1));
        Assert.That(o.Sent, Is.EqualTo(new IOutPacket[] { new BonusGameRequest(BonusGameRequest.EndCommand) }));
        Assert.That(c.Hidden, Is.EqualTo(1), "Close asks the movie to hide");
        Assert.That(stopped, Is.EqualTo(new long[] { 7 }), "Close stops the spin's start sound by its handle (vfunc_67)");
        Assert.That(c.Binds, Is.Empty);
        for (int i = 0; i < 200 && !c.IsClosed; i++) o.P.Tick();
        Assert.That(c.IsClosed, Is.True);
        Assert.That(o.TalkEnds, Is.EqualTo(1), "the talk window is told the roulette is over");
        Assert.That(o.Rt.Errors, Is.Empty);
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void SeveralSpinsRunOneAfterTheOtherAndSendTheEndOnce(string set)
    {
        var o = OpenDialog(set);
        var c = o.C;
        var notices = new List<(int, int)>();
        c.RewardNotice = (id, rank) => notices.Add((id, rank));
        o.Board.Apply(Spins(0, 5, 11));
        c.StartSpins();
        Assert.That(c.Played, Is.EqualTo(new[] { RouletteDialogController.MultiStartSound }));
        for (int n = 0; n < 3; n++)
        {
            c.OnCallback("onSpinResult", Array.Empty<object>());
            c.OnCallback("onSpinComplete", Array.Empty<object>());
        }
        Assert.That(c.SpinCalls, Is.EqualTo(new[] { 1, 6, 12 }));
        Assert.That(c.Played.Count(p => p == RouletteDialogController.MultiSelectSound), Is.EqualTo(3));
        Assert.That(notices, Is.Empty, "the reward notice is the single spin's");
        Assert.That(o.Sent.OfType<BonusGameRequest>().Count(r => r.Command == BonusGameRequest.EndCommand), Is.EqualTo(1));
        Assert.That(o.Board.SpinIndex, Is.EqualTo(3));
        Assert.That(o.Rt.Errors, Is.Empty);
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void MultiSpinCallsShowRewardPageAndModifyScriptOnOpenTalk(string set)
    {
        var o = OpenDialog(set);
        var (packs, src) = SetData();
        var tables = GameTables.Shared(packs, "en");
        var model = new UiModel(tables) { HasLocalPlayer = true };
        var talk = new TalkCinematicController
        {
            Talking = true,
            TalkNpcId = 11000001,
            Content = new TalkCinematicController.TalkContent { Script = "Spin result" },
            ButtonSet = 16,
            ClientWidth = 1280,
            ClientHeight = 720,
            MovieScale = 1.43,
        };
        var (tRt, tP) = src.Open(talk.Movie, x => x.Budget = 40_000_000);
        tP.StageW = 1837; tP.StageH = 1034;
        var tHost = new UiHost(tP, talk, model);
        Assert.That(tHost.Load(), Is.True, "talk load: " + string.Join("; ", tRt.Errors));
        Assert.That(talk.ShowRewardPage(Array.Empty<Item>(), "before"), Is.False, "no page shown before load");
        for (int i = 0; i < 60 && !talk.IsLoaded; i++) tP.Tick();
        Assert.That(talk.IsLoaded, Is.True, "talk loaded");
        if (!talk.IsTalkComplete) talk.OnCallback("OnTalkComplete", Array.Empty<object>());

        int rewardCalls = 0, modifyCalls = 0;
        var c = o.C;
        c.CurrentPageName = () => "Next spin text";
        c.ReplaceWords = s => "[" + s + "]";
        c.ShowSpinPage = (item, title, page) =>
        {
            if (item != null && talk.ShowRewardPage(new[] { item }, title, 0, 0, 0)) rewardCalls++;
            if (talk.ModifyScript(page, "")) modifyCalls++;
        };
        int rewardItemId = o.Board.Items[0].ItemId;
        o.Board.Apply(new RouletteMessage(RouletteMessage.Spin, 0, Array.Empty<RouletteItem>(), 0,
            new[] { new RouletteSpin(0, rewardItemId, 2, 1), new RouletteSpin(5, rewardItemId, 2, 1) }));
        c.StartSpins();
        c.OnCallback("onSpinComplete", Array.Empty<object>());
        for (int i = 0; i < 10; i++) tP.Tick();

        Assert.That(rewardCalls, Is.EqualTo(1), "ShowRewardPage invoked on intermediate multi-spin (uitalkcinematic.cpp:365, uirewardnotify.cpp:969)");
        Assert.That(modifyCalls, Is.EqualTo(1), "ModifyScript invoked after ShowRewardPage (uirewardnotify.cpp:970)");
        Assert.That(model.ItemSlots.ContainsKey($"{talk.TypeName}_0"), Is.True, "reward1 item slot registered");
        Assert.That(tRt.Errors, Is.Empty);
        Assert.That(o.Rt.Errors, Is.Empty);
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void TheDialogSitsUnderTheTalkWindowsLowerCut(string set)
    {
        // vfunc_43 (@0x141ac4d70, uirewardnotify.cpp:905-921): lower cut n != -1 -> Align(1, 0, n - ceil(height) - 2), else Align(1, 0, 0).
        var o = OpenDialog(set);
        var c = o.C;
        double Y() => Ms2.Avm2.Rt.ToNumber(o.Host.Get(o.Host.Entity, "y"));
        c.LowerCutGlobalY = () => -1;
        c.Layout(1280, 720);
        double flush = Y();
        double h = Math.Ceiling(Ms2.Avm2.Rt.ToNumber(o.Host.Get(o.Host.Entity, "height")));
        c.LowerCutGlobalY = () => 600;
        c.Layout(1280, 720);
        Assert.That(Y() - flush, Is.EqualTo(600 - h - 2).Within(0.01), "n - GetHeightCeil - 2 below the unplaced position");
        c.LowerCutGlobalY = () => -1;
        c.Layout(1280, 720);
        Assert.That(Y(), Is.EqualTo(flush).Within(0.01), "no talk window: Align(1, 0, 0)");
        Assert.That(o.Rt.Errors, Is.Empty);
    }

    /// <summary>
    /// The wheel and its title are on the window above the talk window's strip at every UI scale. The window is 1920 x 1080 at 100, 110,
    /// 125 and 150 %, 1280 x 720 at 100 % (the client's own smallest stage, drawn as before), and 1024 x 768. At 150 % the title
    /// and the top of the wheel used to be off the window.
    /// </summary>
    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void TheWheelIsOnTheWindowAtEveryUiScale(string set)
    {
        var o = OpenDialog(set);
        var (packs, src) = SetData();
        var model = new UiModel(GameTables.Shared(packs, "en")) { HasLocalPlayer = true };
        AsDisplayObject Part(string name) => (AsDisplayObject)o.Host.Get(o.Host.Entity, name);
        // GetMovieScale: 2.1 - w / 1920 below 1920
        foreach (var (w, h, ui) in new[] { (1920, 1080, 1f), (1920, 1080, 1.1f), (1920, 1080, 1.25f), (1920, 1080, 1.5f), (1280, 720, 1 / 1.4333f), (1024, 768, 1 / 1.5667f) })
        {
            string at = $"{w}x{h} at {ui:0.00}";
            (double, double) Stage(float s) => (Math.Floor((w + 2) / s), Math.Floor((h + 2) / s));
            float own = o.C.StageScale(w, h, ui);
            if (ui <= 1f) Assert.That(own, Is.EqualTo(ui), at + ": as the client draws it");
            var (talkW, talkH) = Stage(ui);
            var talk = new TalkCinematicController
            {
                Talking = true, TalkNpcId = 11000001, Content = new TalkCinematicController.TalkContent { Script = "Spin" }, ButtonSet = 3,
                ClientWidth = w, ClientHeight = h, MovieScale = 1 / ui,
            };
            var (rt, p) = src.Open(talk.Movie, x => x.Budget = 40_000_000);
            p.StageW = talkW; p.StageH = talkH;
            Assert.That(new UiHost(p, talk, model).Load(), Is.True, "talk load: " + string.Join("; ", rt.Errors));
            for (int i = 0; i < 60 && !talk.IsLoaded; i++) p.Tick();
            int line = talk.GetLowerCutGlobalY();
            Assert.That(line, Is.GreaterThan(0));
            o.C.LowerCutGlobalY = () => line;
            o.C.TalkStageH = () => talkH;
            (o.P.StageW, o.P.StageH) = Stage(own);
            o.C.Layout(o.P.StageW, o.P.StageH);
            var wheel = Part("m_board").GetBounds(null);
            double titleTop = Rt.ToNumber(o.Host.Get(o.Host.Entity, "y")) + TitleTop;
            TestContext.Out.WriteLine($"{at}: drawn {own:0.000}, strip {line * ui:0}, wheel {wheel.Y * own:0}..{(wheel.Y + wheel.H) * own:0}, title {titleTop * own:0}");
            Assert.That(titleTop, Is.GreaterThanOrEqualTo(0), at + ": title");
            Assert.That(wheel.Y, Is.GreaterThan(0), at + ": wheel");
            Assert.That((wheel.Y + wheel.H) * own, Is.LessThan(line * ui), at + ": over the strip");
            var all = o.Host.Entity is AsDisplayObject e ? e.GetBounds(null) : default;
            Assert.That((all.Y + all.H) * own, Is.EqualTo(line * ui).Within(6), at + ": right on the strip");
        }
        Assert.That(o.Rt.Errors, Is.Empty);
    }

    /// <summary>The top of the title plate in the dialog (uiroulettedialog: 132 units under the entity's top at y -2, x 895).</summary>
    const double TitleTop = 134;
}

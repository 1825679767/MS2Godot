using Ms2.Avm2.Flash;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The character list's burning level-up parts (UICharacterListDialog, uicharacterlistdialog.cpp:1298-1310, 1395, 1991-2130): which
/// held event the pick box after a create offers (ShowBurningLevelupPopup @0x1418ef980), which characters get the burning icon
/// (AttachBurningLevelupIcons @0x1418ef700) and the reply's icon (OnBurningLevelupRewardTaken @0x1418ed6b0). The old code had none of
/// these (the methods are new, so these do not compile on it).
/// </summary>
public class BurningLevelupPickTests
{
    const long Me = BurningLevelupTests.Me;

    static BurningLevelupEvent Ev(int eventId, int[] targets = null, int targetLevel = 0, bool jumping = false) =>
        BurningLevelupTests.Event(eventId, eventId, target: targetLevel, jumping: jumping) with { Targets = targets ?? Array.Empty<int>() };

    static BurningLevelupEvents Held(params BurningLevelupEvent[] e)
    {
        var b = new BurningLevelupEvents();
        b.Apply(BurningLevelupTests.Msg(0, e));
        return b;
    }

    [Test]
    public void ThePickBoxEventIsTheFirstNotReachedNotJumpingDoneNotPickedForTheJob()
    {
        var b = Held(Ev(101), Ev(102, targetLevel: 30, jumping: true), Ev(103), Ev(104, new[] { 20 }), Ev(105, new[] { 10, 30 }));
        var v = BurningLevelupTests.Values((0x7d1, 101, 1), (0x7d4, 102, 1), (2000, 103, Me));
        Assert.That(b.PickPopupEvent(10, v)?.EventId, Is.EqualTo(105), "101 reached, 102 jumping done, 103 picked, 104 another job");
        Assert.That(b.PickPopupEvent(20, v)?.EventId, Is.EqualTo(104));
        Assert.That(b.PickPopupEvent(40, v), Is.Null, "no event targets the job");
        // 0x7d4 counts only with a target level and a jumping item
        var noJump = Held(Ev(106, targetLevel: 30));
        Assert.That(noJump.PickPopupEvent(40, BurningLevelupTests.Values((0x7d4, 106, 1)))?.EventId, Is.EqualTo(106));
        Assert.That(new BurningLevelupEvents().PickPopupEvent(10, v), Is.Null);
    }

    [Test]
    public void TheIconsAreThePickedCharactersOfTheNotReachedEvents()
    {
        var b = Held(Ev(101), Ev(102), Ev(103), Ev(104));
        var v = BurningLevelupTests.Values((2000, 101, Me), (0x7d1, 101, 1), (2000, 102, Me + 1), (2000, 104, Me));
        Assert.That(b.IconCharacters(v), Is.EqualTo(new[] { Me + 1, Me }));
        Assert.That(b.HoldsPickFor(Me, v), Is.True);
        Assert.That(b.HoldsPickFor(Me + 2, v), Is.False);
        Assert.That(b.FirstHeld()?.EventId, Is.EqualTo(101));
        Assert.That(new BurningLevelupEvents().FirstHeld(), Is.Null);
    }
}

/// <summary>The character list movie (uicharacterlistdialog) with the burning events over the tables of MS2_DATA and MS2_GMS2_DATA: the
/// row icons (attachBurningLevelupIcon), the desc button (attachBurningLevelupDescBtn) and the pick and desc boxes with their items
/// (FUN_1418f4df0, the second item through SetSecondItem and FillObj's flag 0x20).</summary>
[NonParallelizable]
[DataFixture]
public class BurningLevelupCharacterListTests
{
    const long Me = BurningLevelupTests.Me;
    static readonly string MeSn = Me.ToString(System.Globalization.CultureInfo.InvariantCulture);
    static readonly string OtherSn = (Me + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);

    sealed record List(CharacterListController C, UiHost H, List<MessageBoxData> Boxes, List<long> Picks);

    static List Open(BurningLevelupEvents events, GameEventUserValues values)
    {
        var packs = TestData.Packs(DataSets.Dir());
        var tables = GameTables.Shared(packs, "en");
        var c = new CharacterListController { Burning = events, UserValues = values };
        c.Characters.Add(new("Alice", 1, 10, "Lv. 1", "d.png", "2026/11/18", "Tria", OtherSn));
        c.Characters.Add(new("Bob", 1, 20, "Lv. 1", "d.png", "2026/11/18", "Tria", MeSn));
        var boxes = new List<MessageBoxData>();
        var picks = new List<long>();
        c.ShowBurningBox = boxes.Add;
        c.BurningLevelupPick += picks.Add;
        var (_, p) = TestData.Movies(packs).Open(c.Movie, r => { r.Budget = 20_000_000; });
        p.StageW = 1920; p.StageH = 1080;
        var h = new UiHost(p, c, new UiModel(tables));
        Assert.That(h.Load(), Is.True);
        for (int i = 0; i < 60; i++) p.Tick();
        return new List(c, h, boxes, picks);
    }

    static bool IconShown(UiHost h, int row) =>
        h.Get(h.Invoke(h.Entity, "getCharacterRenderer", row), "m_burningLevelupEventIcon") is { } icon && h.Get(icon, "visible") is true;

    static bool DescShown(UiHost h) => h.Get(h.Get(h.Entity, "m_burningEventDescBtn"), "visible") is true;

    /// <summary>Two items both data sets have.</summary>
    static (int A, int B) Items(GameTables t)
    {
        var ids = new[] { 12200297, 20000027, 20300001, 30000001, 11000001, 20000001 }.Where(i => t.Items.Get(i) != null).ToList();
        Assert.That(ids, Has.Count.GreaterThanOrEqualTo(2));
        return (ids[0], ids[1]);
    }

    static BurningLevelupEvent Ev(int eventId, (int A, int B) items, bool jumping, int[] targets = null) =>
        BurningLevelupTests.Event(eventId, eventId, target: jumping ? 30 : 0, rewardId: items.B) with
        {
            Targets = targets ?? Array.Empty<int>(),
            JumpingItem = jumping ? new GuildStorageItem(items.A, 4, 2, false, false, false, false) : null,
            SetCharacterPopupKey = "s_beauty_tooltip_color_desc", SetCharacterPopupBottomKey = "s_beauty_tooltip_color_desc",
            DescPopupKey = "s_worldmap_search_map_title", JumpingItemDescPopupKey = "s_word_compose_result",
        };

    [Test]
    [GameData]
    public void TheRowsOfThePickedCharactersShowTheIconAndAnyEventShowsTheDescButton()
    {
        var none = Open(new BurningLevelupEvents(), BurningLevelupTests.Values());
        Assert.That((IconShown(none.H, 0), IconShown(none.H, 1), DescShown(none.H)), Is.EqualTo((false, false, false)), "no event");

        var t = GameTables.Shared(TestData.Packs(DataSets.Dir()), "en");
        var events = new BurningLevelupEvents();
        events.Apply(BurningLevelupTests.Msg(0, Ev(101, Items(t), false), Ev(102, Items(t), false)));
        // 101 picked for Bob (row 1) and not reached; 102 picked for Alice but reached: no icon for her
        var l = Open(events, BurningLevelupTests.Values((2000, 101, Me), (2000, 102, Me + 1), (0x7d1, 102, 1)));
        Assert.That((IconShown(l.H, 0), IconShown(l.H, 1), DescShown(l.H)), Is.EqualTo((false, true, true)));

        // the reply (EventReward 0x10) for Alice, whom 102 names: her icon too; an id no event names: nothing
        l.C.OnBurningLevelupRewardTaken(Me + 7);
        Assert.That(IconShown(l.H, 0), Is.False);
        l.C.OnBurningLevelupRewardTaken(Me + 1);
        Assert.That(IconShown(l.H, 0), Is.True);
    }

    [Test]
    [GameData]
    public void ThePickBoxNamesTheCharacterShowsBothItemsAndItsOkSendsThePick()
    {
        var t = GameTables.Shared(TestData.Packs(DataSets.Dir()), "en");
        var items = Items(t);
        var events = new BurningLevelupEvents();
        // Bob is job 20: 101 targets job 10 only, 102 is his
        events.Apply(BurningLevelupTests.Msg(0, Ev(101, items, true, new[] { 10 }), Ev(102, items, true, new[] { 20 })));
        var l = Open(events, BurningLevelupTests.Values());
        var box = l.C.ShowBurningLevelupPopup(Me);
        Assert.That(l.Boxes, Is.EqualTo(new[] { box }));
        string text = Ms2.Quest.ClientFormat.Format(t.Common("s_beauty_tooltip_color_desc") ?? "", "Bob");
        Assert.That(text, Does.Contain("Bob"));
        Assert.That((box.Type, box.Msg, box.Title), Is.EqualTo((0x2a, text, text)));
        Assert.That((box.Btn0, box.Btn1), Is.EqualTo((MessageBoxData.Common(0x475), MessageBoxData.Common(0x476))), "preset 2");
        Assert.That(box.Msg2, Is.EqualTo(Ms2.Quest.ClientFormat.Format(t.Common("s_word_compose_result") ?? "")));
        Assert.That(box.ArgLong(0, 0), Is.EqualTo(Me));
        Assert.That(box.Flags & 0x21, Is.EqualTo(0x21), "the jumping item (flag 1) and the first reward (flag 0x20)");
        Assert.That((box.ItemEntry.Item.ItemId, box.ItemEntry.Count, box.ItemEntry.IconType), Is.EqualTo((items.A, (int)Math.Min(2u, t.Items.Get(items.A).SlotMax), 0x411)), "count clamped to the slot max");
        Assert.That((box.SecondItem.Item.ItemId, box.SecondItem.Count, box.SecondItem.IconType), Is.EqualTo((items.B, 1, 0x411)));
        Assert.That(box.SecondItem.Name, Does.Contain(t.ItemName(items.B)));

        var model = l.H.Model;
        var o = box.FillObj(false, false, model);
        string bag2 = "MsgBoxData2_" + box.Id;
        Assert.That((o["bagId2"], o["itemName2"], o["itemCount2"], o["itemMax2"], o["itemUnitCount2"]),
            Is.EqualTo((bag2, box.SecondItem.Name, 1, -1, 1)));
        Assert.That(o.ContainsKey("itemPrice2"), Is.False, "no price");
        Assert.That(model.ItemSlots[bag2].Item.ItemId, Is.EqualTo(items.B));
        box.ReleaseItems(model);
        Assert.That(model.ItemSlots.ContainsKey(bag2), Is.False);

        Assert.That(box.InvokeCallback(1, null), Is.True);
        Assert.That(l.Picks, Is.Empty, "cancel sends nothing");
        box.InvokeCallback(0, null);
        Assert.That(l.Picks, Is.EqualTo(new[] { Me }));

        // Alice (job 10) gets 101; no box for a character not on the list or when every event is picked
        Assert.That(l.C.ShowBurningLevelupPopup(Me + 1)?.Msg, Does.Contain("Alice"));
        Assert.That(l.C.ShowBurningLevelupPopup(Me + 9), Is.Null);
        var picked = Open(events, BurningLevelupTests.Values((2000, 101, Me + 1), (2000, 102, Me)));
        Assert.That(picked.C.ShowBurningLevelupPopup(Me), Is.Null);
    }

    [Test]
    [GameData]
    public void TheDescButtonShowsTheFirstEventsDescWithTheRewardAsTheOnlyItem()
    {
        var t = GameTables.Shared(TestData.Packs(DataSets.Dir()), "en");
        var items = Items(t);
        var events = new BurningLevelupEvents();
        events.Apply(BurningLevelupTests.Msg(0, Ev(101, items, false), Ev(102, items, true)));
        var l = Open(events, BurningLevelupTests.Values());
        l.C.OnCallback("onClickBurningLevelupDescBtn", Array.Empty<object>());
        Assert.That(l.Boxes, Has.Count.EqualTo(1));
        var box = l.Boxes[0];
        Assert.That((box.Type, box.Msg, box.Btn0, box.Btn1), Is.EqualTo((0x2a, t.Common("s_worldmap_search_map_title") ?? "", MessageBoxData.Common(0x475), "")));
        Assert.That(box.Flags & 0x21, Is.EqualTo(1), "without a jumping item the first reward is the box's item, no second item");
        Assert.That((box.ItemEntry.Item.ItemId, box.SecondItem, box.Msg2, box.Args.Count), Is.EqualTo((items.B, (MessageBoxItem)null, "", 0)));
    }
}

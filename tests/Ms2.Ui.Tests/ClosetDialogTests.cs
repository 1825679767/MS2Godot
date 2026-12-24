using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>UIClosetDialog (uiclosetdialog.cpp) over its movie (needs MS2_DATA): the tab rows and slots the movie gets, the
/// two-handed and suit mirrors, and the Save / Apply / Clear / Rename sends with their confirm boxes.</summary>
[DataFixture]
public class ClosetDialogTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();
    static (int TwoHanded, int Suit, int Other) ids { get => idsBySet.Value; set => idsBySet.Value = value; }
    static readonly PerDataSet<(int, int, int)> idsBySet = new();

    static void Packs()
    {
        if (packs != null) return;
        packs = TestData.Packs(DataSets.Dir());
        src = TestData.Movies(packs);
    }

    /// <summary>A two-handed weapon, a suit and a plain equipment item of the data (0 when the data has none).</summary>
    static (int TwoHanded, int Suit, int Other) Items()
    {
        if (ids.TwoHanded != 0 || ids.Suit != 0) return ids;
        Packs();
        var table = new UiModel(new GameTables(packs, "en")).Tables.Items;
        int two = 0, suit = 0, other = 0;
        foreach (int id in ItemFunctionSweepTests.ItemIds(packs))
        {
            var d = table.Get(id);
            if (d == null || d.Type != 1) continue;
            if (two == 0 && d.EquipSubtype is >= 0x32 and <= 0x38) two = id;
            else if (suit == 0 && d.EquipSubtype == 0x16) suit = id;
            else if (other == 0 && d.EquipSubtype is >= 1 and < 0x16) other = id;
            if (two != 0 && suit != 0 && other != 0) break;
        }
        return ids = (two, suit, other);
    }

    sealed class Env
    {
        public ClosetDialogController C;
        public UiHost Host;
        public List<IOutPacket> Sent = new();
        public List<MessageBoxData> Boxes = new();
        public List<string> Notices = new();
        public Dictionary<long, Item> Owned = new();
        public int Worn = 1;
        public bool Battle;
        public int? MaxClosetMaxCount;
    }

    static Env Open(Action<Env> setup = null)
    {
        Packs();
        var e = new Env();
        var c = new ClosetDialogController();
        e.C = c;
        c.Send = e.Sent.Add;
        c.ShowBox = e.Boxes.Add;
        c.Notice = e.Notices.Add;
        c.FindOwnedItem = uid => e.Owned.TryGetValue(uid, out var i) ? i : null;
        c.WornCount = _ => e.Worn;
        c.InBattle = () => e.Battle;
        c.InputText = b => b.ClickedTag;     // the box's m_textInput: what the test typed
        setup?.Invoke(e);
        if (!DataMovies.Held(packs, c.Movie)) Assert.Ignore("no " + c.Movie + " in this data");
        var (rt, p) = src.Open(c.Movie, r => r.Budget = 40_000_000);
        p.StageW = 1280; p.StageH = 720;
        p.Translate = k => k.TrimStart('$');
        var tables = new GameTables(packs, "en");
        if (e.MaxClosetMaxCount is int max) tables.MaxClosetMaxCount = max;
        e.Host = new UiHost(p, c, new UiModel(tables) { HasLocalPlayer = true });
        Assert.That(e.Host.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 10; i++) p.Tick();
        Assert.That(rt.Errors, Is.Empty, "movie errors");
        return e;
    }

    static WardrobeMessage Tab(int index, int layer, string name, params WardrobeSlot[] slots) =>
        new(WardrobeMessage.TabType, new WardrobeTab(index, layer, 0, name, slots));

    static Item Make(Env e, int id, long uid)
    {
        var item = Item.Create(e.C.Model.Tables.Items, id, 1);
        item.Uid = uid;
        return item;
    }

    [Test]
    [GameData]
    public void OpeningWithoutATabMakesTheDefaultOneAndSendsItsName()
    {
        var e = Open();
        Assert.That(e.C.Tabs[0], Is.Not.Null);
        Assert.That(e.C.Tabs[0].Name, Is.Not.Empty);
        Assert.That(e.Sent, Is.EqualTo(new IOutPacket[] { WardrobeRequest.RenameTab(0, e.C.Tabs[0].Name) }));
        var bar = e.Host.Child("m_tab");
        var dp = e.Host.Get(bar, "dataProvider");
        Assert.That(Rt.ToInt32(e.Host.Get(dp, "length")), Is.EqualTo(1));
        Assert.That(e.C.Selected, Is.EqualTo(0));
        Assert.That(e.C.Layer, Is.EqualTo(0));
    }

    [Test]
    [GameData]
    public void TabsGivenBeforeTheLoadAreKeptUpToTheTableLimit()
    {
        // ReceiveTab (uiclosetdialog.cpp:963) sizes the tabs to MaxClosetMaxCount: a tab the server sends before the movie loaded
        // is kept when its index is under that constant, even past the default 5, and one past it is dropped.
        var e = Open(x =>
        {
            x.MaxClosetMaxCount = 8;
            x.C.OnWardrobe(Tab(0, 0, "zero"));
            x.C.OnWardrobe(Tab(6, 1, "six"));
            x.C.OnWardrobe(Tab(9, 0, "nine"));
        });
        Assert.That(e.C.MaxTabs, Is.EqualTo(8));
        Assert.That(e.C.TabAt(6)?.Name, Is.EqualTo("six"));
        Assert.That(e.C.TabAt(9), Is.Null, "past the limit");
        e.C.OnWardrobe(Tab(8, 0, "eight"));
        Assert.That(e.C.TabAt(8), Is.Null, "after the load an index past the limit is dropped");
        e.C.OnWardrobe(Tab(7, 0, "seven"));
        Assert.That(e.C.TabAt(7)?.Name, Is.EqualTo("seven"));
    }

    [Test]
    [GameData]
    public void ATabFromTheServerFillsTheMatchingGroups()
    {
        var (two, suit, _) = Items();
        if (two == 0 || suit == 0) Assert.Ignore("no two-handed weapon or suit in this data");
        var e = Open();
        e.C.OnWardrobe(Tab(0, 0, "look", new WardrobeSlot(11, two, ClosetDialogController.RightHand - 1, 1), new WardrobeSlot(12, suit, ClosetDialogController.Clothes - 1, 2)));
        int rh = ClosetDialogController.GroupOf(ClosetDialogController.RightHand), lh = ClosetDialogController.GroupOf(ClosetDialogController.LeftHand);
        int cl = ClosetDialogController.GroupOf(ClosetDialogController.Clothes), pa = ClosetDialogController.GroupOf(ClosetDialogController.Pants);
        Assert.That(e.C.Cells[rh].Item.ItemId, Is.EqualTo(two));
        Assert.That(e.C.Cells[rh].Owned, Is.False, "the player has no such item: shown disabled");
        Assert.That(e.C.Cells[lh].Item, Is.Not.Null, "a two-handed weapon grays the left hand");
        Assert.That(e.C.Cells[lh].Gray, Is.True);
        Assert.That(e.C.Cells[pa].Gray && e.C.Cells[pa].Item != null, Is.True, "a suit grays the pants");
        Assert.That(e.C.Cells[cl].Gray, Is.False);
    }

    [Test]
    [GameData]
    public void APacketSlotIsTheEquipSlotBelowIt()
    {
        var (_, _, other) = Items();
        if (other == 0) Assert.Ignore("no equipment item in this data");
        var e = Open();
        e.C.OnWardrobe(Tab(0, 0, "look", new WardrobeSlot(71, other, 4, 1)));
        Assert.That(e.C.Cells[0].Item, Is.Not.Null, "packet slot 4 is the right hand, the movie's first group");
        Assert.That(e.C.Cells[ClosetDialogController.GroupOf(ClosetDialogController.LeftHand)].Item, Is.Null, "not the left hand (equip slot 4)");
    }

    [Test]
    [GameData]
    public void AnOwnedItemIsNotDisabled()
    {
        var (_, _, other) = Items();
        if (other == 0) Assert.Ignore("no equipment item in this data");
        var e = Open();
        e.Owned[21] = Make(e, other, 21);
        int slot = 8;
        e.C.OnWardrobe(Tab(0, 0, "look", new WardrobeSlot(21, other, slot, 1)));
        Assert.That(e.C.Cells[ClosetDialogController.GroupOf(ClosetDialogController.EquipSlotOf(slot))].Owned, Is.True);
    }

    [Test]
    [GameData]
    public void TheSlotTooltipIsAskedByGroupIndex()
    {
        var (_, _, other) = Items();
        if (other == 0) Assert.Ignore("no equipment item in this data");
        var e = Open();
        int slot = 7, g = ClosetDialogController.GroupOf(ClosetDialogController.EquipSlotOf(slot));
        e.C.OnWardrobe(Tab(0, 0, "look", new WardrobeSlot(31, other, slot, 1)));
        var notOwned = e.C.GetTooltip(new object[] { "slot", g });
        Assert.That(notOwned, Is.Not.Null);
        Assert.That(notOwned.ContainsKey("textBgArr"), Is.True, "a missing item carries the remove hint");
        Assert.That(e.C.GetTooltip(new object[] { "slot", g == 0 ? 1 : 0 }), Is.Null, "an empty group has no tooltip");
        e.Owned[31] = Make(e, other, 31);
        e.C.OnWardrobe(Tab(0, 0, "look", new WardrobeSlot(31, other, slot, 1)));
        Assert.That(e.C.GetTooltip(new object[] { "slot", g })!.ContainsKey("textBgArr"), Is.False);
    }

    [Test]
    [GameData]
    public void SavingAnEmptyTabSendsSaveForTheLayerAtOnce()
    {
        var e = Open();
        e.Sent.Clear();
        e.C.OnSave();
        Assert.That(e.Sent, Is.EqualTo(new IOutPacket[] { WardrobeRequest.SaveTab(0, 0) }));
        Assert.That(e.Boxes, Is.Empty);
    }

    [Test]
    [GameData]
    public void SavingOverItemsAsksFirst()
    {
        var (_, _, other) = Items();
        if (other == 0) Assert.Ignore("no equipment item in this data");
        var e = Open();
        e.C.OnWardrobe(Tab(0, 0, "look", new WardrobeSlot(41, other, 8, 1)));
        e.Sent.Clear();
        e.C.OnSave();
        Assert.That(e.Boxes, Has.Count.EqualTo(1));
        Assert.That(e.Sent, Is.Empty);
        Assert.That(e.Boxes[0].Callback(1, e.Boxes[0]), Is.True, "the cancel button sends nothing");
        Assert.That(e.Sent, Is.Empty);
        Assert.That(e.Boxes[0].Callback(0, e.Boxes[0]), Is.True);
        Assert.That(e.Sent, Is.EqualTo(new IOutPacket[] { WardrobeRequest.SaveTab(0, 0) }));
    }

    [Test]
    [GameData]
    public void SavingWithNothingWornOnlyTells()
    {
        var e = Open(x => x.Worn = 0);
        e.Sent.Clear();
        e.C.OnSave();
        Assert.That(e.Boxes, Has.Count.EqualTo(1));
        Assert.That(e.Sent, Is.Empty);
    }

    [Test]
    [GameData]
    public void ClearAsksThenSendsClear()
    {
        var (_, _, other) = Items();
        if (other == 0) Assert.Ignore("no equipment item in this data");
        var e = Open();
        e.C.OnWardrobe(Tab(0, 0, "look", new WardrobeSlot(41, other, 8, 1)));
        e.Sent.Clear();
        e.C.OnClear();
        Assert.That(e.Boxes, Has.Count.EqualTo(1));
        Assert.That(e.Sent, Is.Empty);
        e.Boxes[0].Callback(0, e.Boxes[0]);
        Assert.That(e.Sent, Is.EqualTo(new IOutPacket[] { WardrobeRequest.ClearTab(0) }));
    }

    [Test]
    [GameData]
    public void ASaveAnsweredLaterSavesTheLayerTheBoxAskedFor()
    {
        // OnSaveConfirmed (@0x140bdfdd0): SendSave(arg 1, tab of arg 0); the shown layer may have changed since the box was asked
        var (_, _, other) = Items();
        if (other == 0) Assert.Ignore("no equipment item in this data");
        var e = Open();
        e.C.OnWardrobe(Tab(0, 0, "look", new WardrobeSlot(41, other, 8, 1)));
        e.Sent.Clear();
        e.C.OnSave();
        Assert.That(e.Boxes, Has.Count.EqualTo(1));
        Assert.That((e.Boxes[0].ArgInt(0, -1), e.Boxes[0].ArgInt(1, -1)), Is.EqualTo((0, 0)), "the tab and the layer go into the box");
        var asked = MessageBoxQueue.Create(1, "", null, "");
        asked.Append(0);
        asked.Append(2);
        Assert.That(e.C.OnSaveConfirmed(0, asked), Is.True);
        Assert.That(e.Sent, Is.EqualTo(new IOutPacket[] { WardrobeRequest.SaveTab(0, 2) }));
        e.Sent.Clear();
        e.C.OnSaveConfirmed(1, asked);
        Assert.That(e.Sent, Is.Empty, "button 1 sends nothing");
    }

    [Test]
    [GameData]
    public void ClearOfADescribedTabWithoutItemsIsSentToo()
    {
        // OnClearConfirmed (@0x140be00d0) checks CTab::IsEmpty (no info) only, not the saved items
        var e = Open();
        e.C.OnWardrobe(Tab(0, 0, "look"));
        e.Sent.Clear();
        e.C.OnClear();
        Assert.That(e.Boxes, Has.Count.EqualTo(1));
        e.Boxes[0].Callback(0, e.Boxes[0]);
        Assert.That(e.Sent, Is.EqualTo(new IOutPacket[] { WardrobeRequest.ClearTab(0) }));
    }

    [Test]
    [GameData]
    public void AClearAnsweredAfterTheMovieWentDownSendsNothing()
    {
        // OnClearConfirmed (@0x140be00d0, uiclosetdialog.cpp:1292) and OnClear (:1027) return while m_30 (the movie) is 0;
        // the question's text is the key's, unformatted (:1032)
        var e = Open();
        e.C.OnWardrobe(Tab(0, 0, "look"));
        e.Sent.Clear();
        e.C.OnClear();
        Assert.That(e.Boxes, Has.Count.EqualTo(1));
        Assert.That(e.Boxes[0].Msg, Is.EqualTo(e.Host.Model.Tables.Common("s_closet_ask_clear_tab_not_empty") ?? ""));
        e.Host.Unload();
        e.Boxes[0].Callback(0, e.Boxes[0]);
        Assert.That(e.Sent, Is.Empty, "the answer is dropped with the movie down");
        e.C.OnClear();
        Assert.That(e.Boxes, Has.Count.EqualTo(1), "no question without the movie");
    }

    [Test]
    [GameData]
    public void PutOnNeedsItemsAndNoBattle()
    {
        var (_, _, other) = Items();
        if (other == 0) Assert.Ignore("no equipment item in this data");
        var e = Open();
        e.Sent.Clear();
        e.C.OnPutOn();
        Assert.That(e.Boxes, Has.Count.EqualTo(1), "an empty tab tells instead");
        Assert.That(e.Sent, Is.Empty);
        e.C.OnWardrobe(Tab(0, 1, "look", new WardrobeSlot(41, other, 8, 1)));
        e.Battle = true;
        e.C.OnPutOn();
        Assert.That(e.Sent, Is.Empty);
        Assert.That(e.Notices, Has.Count.EqualTo(1));
        e.Battle = false;
        e.C.OnPutOn();
        Assert.That(e.Sent, Is.EqualTo(new IOutPacket[] { WardrobeRequest.ApplyTab(0, 1) }));
    }

    [Test]
    [GameData]
    public void AddTabTakesTheNameFromTheBoxAndSendsRename()
    {
        var e = Open();
        e.Sent.Clear();
        e.C.OnTabAdd();
        Assert.That(e.Boxes, Has.Count.EqualTo(1));
        var box = e.Boxes[0];
        Assert.That(box.InputDefault, Is.Not.Empty);
        box.ClickedTag = "";
        Assert.That(box.Callback(0, box), Is.False, "an empty name keeps the box open");
        box.ClickedTag = "Mine";
        Assert.That(box.Callback(0, box), Is.True);
        Assert.That(e.Sent, Is.EqualTo(new IOutPacket[] { WardrobeRequest.RenameTab(1, "Mine") }));
        Assert.That(e.C.Tabs[1].Name, Is.EqualTo("Mine"));
        Assert.That(e.C.Selected, Is.EqualTo(1));
        var dp = e.Host.Get(e.Host.Child("m_tab"), "dataProvider");
        Assert.That(Rt.ToInt32(e.Host.Get(dp, "length")), Is.EqualTo(2));
    }

    /// <summary>OnTabAdd / OnTabMenu give the box input type 0, any text (uiclosetdialog.cpp:1071, :1166), and take the typed name
    /// as it is (CMsgBoxData::GetInputText): commas at its ends stay.</summary>
    [Test]
    [GameData]
    public void TheNameBoxesTakeAnyTextAndKeepIt()
    {
        var e = Open();
        e.C.OnTabMenu();
        e.C.OnTabAdd();
        Assert.That(e.Boxes.Select(b => b.InputType), Is.EqualTo(new[] { 0, 0 }));
        e.Sent.Clear();
        e.Boxes[0].ClickedTag = ",a b,";
        Assert.That(e.Boxes[0].Callback(0, e.Boxes[0]), Is.True);
        Assert.That(e.Sent, Is.EqualTo(new IOutPacket[] { WardrobeRequest.RenameTab(0, ",a b,") }));
    }

    [Test]
    [GameData]
    public void RenameSendsOnlyAChangedName()
    {
        var e = Open();
        e.Sent.Clear();
        e.C.OnTabMenu();
        var box = e.Boxes[0];
        Assert.That(box.InputDefault, Is.EqualTo(e.C.Tabs[0].Name));
        box.ClickedTag = e.C.Tabs[0].Name;
        box.Callback(0, box);
        Assert.That(e.Sent, Is.Empty);
        box.ClickedTag = "Other";
        box.Callback(0, box);
        Assert.That(e.Sent, Is.EqualTo(new IOutPacket[] { WardrobeRequest.RenameTab(0, "Other") }));
        Assert.That(e.C.Tabs[0].Name, Is.EqualTo("Other"));
    }

    [Test]
    [GameData]
    public void AnItemEventRefreshesOnlyItsSlotsAfterTheInterval()
    {
        var (two, _, _) = Items();
        if (two == 0) Assert.Ignore("no two-handed weapon in this data");
        var e = Open();
        e.C.OnWardrobe(Tab(0, 0, "look", new WardrobeSlot(61, two, ClosetDialogController.RightHand - 1, 1)));
        Assert.That(e.C.Cells[ClosetDialogController.GroupOf(ClosetDialogController.RightHand)].Owned, Is.False);
        e.Owned[61] = Make(e, two, 61);
        e.C.InvalidateItem(61);
        e.C.Process(1000);
        Assert.That(e.C.Cells[ClosetDialogController.GroupOf(ClosetDialogController.RightHand)].Owned, Is.True);
    }

    [Test]
    [GameData]
    public void TheBattleStateRefusesToOpen()
    {
        Packs();
        var c = new ClosetDialogController();
        var model = new UiModel(new GameTables(packs, "en"));
        var notices = new List<string>();
        c.Notice = notices.Add;
        c.InBattle = () => true;
        Assert.That(c.CanOpen(model), Is.False);
        Assert.That(notices, Has.Count.EqualTo(1));
        c.InBattle = () => false;
        Assert.That(c.CanOpen(model), Is.True);
    }

    [Test]
    [GameData]
    public void ShortcutKeyInputAssignsRefusesNonRebindableAndConfirmsConflict()
    {
        var e = Open();
        var keys = new KeyTable(packs, "en");
        keys.LoadDefaultKeys();
        keys.ClosetTabName = e.C.Store.NameOf;
        e.Host.Model.Keys = keys;
        e.Sent.Clear();

        // Pick an unassigned rebindable key and a key already bound to a non-category-12 action (e.g. inventory)
        int freeKey = 0, conflictKey = 0;
        for (int k = 2; k < 0xd0; k++)
        {
            if (!KeyTable.IsKeyRebindable(k) || !keys.TryGetBinding(k, out var b)) continue;
            if (freeKey == 0 && b.Code == 0) freeKey = k;
            else if (conflictKey == 0 && b.Code != 0 && !keys.IsListedInCategory12(b.Code)) conflictKey = k;
            if (freeKey != 0 && conflictKey != 0) break;
        }
        Assert.That((freeKey, conflictKey), Is.Not.EqualTo((0, 0)), "default key table has both an unassigned and a bound key");

        // Non-rebindable key (Escape = 1) shows box 0x84c and sends nothing
        e.C.OnInputKey();
        Assert.That(e.C.WaitingForKey, Is.True);
        Assert.That(e.C.OnKeyInput(1), Is.True);
        Assert.That((e.C.WaitingForKey, e.Sent.Count, e.Boxes.Last().Msg),
            Is.EqualTo((false, 0, e.Host.Model.Tables.Common(0x84c))));

        // Unassigned key assigns immediately, updates KeyTable and sends WardrobeRequest.SetKeyId (mode 4)
        e.C.OnInputKey();
        Assert.That(e.C.OnKeyInput(freeKey), Is.True);
        Assert.That(e.C.WaitingForKey, Is.False);
        Assert.That(e.C.Tabs[0].KeyId, Is.EqualTo(ClosetDialogController.FirstKeyId));
        Assert.That(keys.GetKeyAction(freeKey), Is.EqualTo(ClosetDialogController.FirstKeyId));
        Assert.That(e.Sent, Is.EqualTo(new IOutPacket[] { WardrobeRequest.SetKeyId(0, ClosetDialogController.FirstKeyId) }));

        // Conflict key opens confirm box 0x84f; cancel restores previous key, yes binds conflictKey
        e.Sent.Clear(); e.Boxes.Clear();
        e.C.OnInputKey();
        Assert.That(keys.GetKeyAction(freeKey), Is.EqualTo(0L), "OnInputKey clears old binding while capturing");
        Assert.That(e.C.OnKeyInput(conflictKey), Is.True);
        Assert.That(e.Boxes, Has.Count.EqualTo(1), "conflict asks confirmation (box 0x84f)");
        e.Boxes[0].Callback(1, e.Boxes[0]);
        Assert.That(keys.GetKeyAction(freeKey), Is.EqualTo(ClosetDialogController.FirstKeyId), "cancel restores previous key");

        e.Boxes.Clear();
        e.C.OnInputKey();
        Assert.That(e.C.OnKeyInput(conflictKey), Is.True);
        e.Boxes[0].Callback(0, e.Boxes[0]);
        Assert.That(keys.GetKeyAction(conflictKey), Is.EqualTo(ClosetDialogController.FirstKeyId), "yes assigns conflict key");
    }

    [Test]
    [GameData]
    public void RepeatedOnInputKeyDoesNotAccumulateFocusOutListeners()
    {
        var e = Open();
        var inputKey = e.Host.Child("m_inputKey") as AsEventDispatcher;
        Assert.That(inputKey, Is.Not.Null);
        int FocusOutCount() => inputKey.ListenerCount("focusOut");

        int initial = FocusOutCount();
        Assert.That(initial, Is.GreaterThanOrEqualTo(1), "focusOut bound once in OnLoadComplete");
        for (int i = 0; i < 5; i++)
        {
            e.C.OnInputKey();
            Assert.That(e.C.WaitingForKey, Is.True);
            e.C.OnInputEnd();
            Assert.That(e.C.WaitingForKey, Is.False);
        }
        Assert.That(FocusOutCount(), Is.EqualTo(initial), "repeated OnInputKey clicks must not leak duplicate focusOut listeners");
    }

    /// <summary>EmptyTabIndex() == 0 in vfunc_65 (@0x140bd97c0): the default tab is made when tab 0 has no info, also with a
    /// later tab there.</summary>
    [Test]
    [GameData]
    public void TheDefaultTabIsMadeBesideALaterTab()
    {
        var e = Open(x => x.C.OnWardrobe(Tab(2, 0, "later")));
        Assert.That(e.C.TabAt(0), Is.Not.Null);
        Assert.That(e.C.TabAt(2).Name, Is.EqualTo("later"));
        Assert.That(e.Sent, Is.EqualTo(new IOutPacket[] { WardrobeRequest.RenameTab(0, e.C.TabAt(0).Name) }));
    }

    /// <summary>A received tab is selected by its row in the list, not by its index: with tabs 0 and 3 the second row is tab 3.</summary>
    [Test]
    [GameData]
    public void AReceivedTabPastAGapIsSelected()
    {
        var e = Open(x => x.C.OnWardrobe(Tab(0, 0, "zero")));
        e.C.OnWardrobe(Tab(3, 1, "three"));
        Assert.That((e.C.Selected, e.C.Layer), Is.EqualTo((3, 1)));
    }

    /// <summary>OnAddConfirmed (@0x140bdf500) and OnRenameConfirmed (@0x140bdf9f0) return while m_30 (the movie) is 0.</summary>
    [Test]
    [GameData]
    public void ANameAnsweredAfterTheMovieWentDownChangesNothing()
    {
        var e = Open(x => x.C.OnWardrobe(Tab(0, 0, "zero")));
        e.C.OnTabMenu();
        e.C.OnTabAdd();
        Assert.That(e.Boxes, Has.Count.EqualTo(2));
        e.Host.Unload();
        e.Sent.Clear();
        foreach (var box in e.Boxes)
        {
            box.ClickedTag = "late";
            Assert.That(box.Callback(0, box), Is.True, "the box closes");
        }
        Assert.That(e.Sent, Is.Empty);
        Assert.That(e.C.Tabs.Select(t => t.Name), Is.EqualTo(new[] { "zero" }));
    }

    /// <summary>The window's tabs are the session's (the client's dialog object, with its tabs, lives as long as the game scene):
    /// a reopen shows the name, the shortcut and the added tab of the last open and sends no default name.</summary>
    [Test]
    [GameData]
    public void AReopenKeepsTheEditsAndSendsNoDefaultName()
    {
        var session = new ClosetTabStore();
        var first = Open(x => x.C.Store = session);
        first.C.OnTabMenu();
        first.Boxes[0].ClickedTag = "Mine";
        first.Boxes[0].Callback(0, first.Boxes[0]);
        first.C.OnTabAdd();
        first.Boxes[1].ClickedTag = "Second";
        first.Boxes[1].Callback(0, first.Boxes[1]);
        session.At(1).KeyId = ClosetDialogController.FirstKeyId + 1;
        first.Host.Unload();

        var again = Open(x => x.C.Store = session);
        Assert.That(again.Sent, Is.Empty, "the default name does not go over the saved one");
        Assert.That(again.C.Tabs.Select(t => (t.Index, t.Name, t.KeyId)),
            Is.EqualTo(new[] { (0, "Mine", 0), (1, "Second", ClosetDialogController.FirstKeyId + 1) }));
    }
}

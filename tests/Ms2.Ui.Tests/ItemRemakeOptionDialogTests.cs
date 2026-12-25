using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Quest;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using Ms2.Ui.Phone;
using NUnit.Framework;
using Maple2.PacketLib.Tools;

namespace Ms2.Ui.Tests;

/// <summary>The Change Attributes window (uiitemenchantdialog as UIItemRemakeOptionDialog, UI 0x4eeb; needs MS2_DATA): the open
/// send, the pick, the price, the lock and high-roll boxes, the sends, the answers and the close. Every refusal sends nothing and
/// leaves the held item as it was.</summary>
[NonParallelizable]   // a test sets MessageBoxQueue.Layer
[DataFixture]
public partial class ItemRemakeOptionDialogTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();

    static void Packs()
    {
        if (packs != null) return;
        var d = DataSets.Dir();
        packs = TestData.Packs(d);
        src = TestData.Movies(packs);
    }

    static string Hex(IOutPacket p) { var w = new ByteWriter(); p.Write(w); return Convert.ToHexString(w.Buffer.AsSpan(0, w.Length).ToArray()); }

    /// <summary>A level 50 armour item (equip subtype 0xd) whose random option has a high stat for stat 0 in the KMS data.</summary>
    const int ArmourId = 11300073;

    sealed class Rig
    {
        public ItemRemakeOptionDialogController C = new();
        public List<IOutPacket> Sent = new();
        public List<string> Notices = new(), Sounds = new();
        public List<(string, int)> Chat = new();
        public List<int> Talks = new();
        public List<MessageBoxData> Boxes = new();
        public List<Item> Stored = new();
        public List<(int Tag, int Rarity)> TagAsks = new();
        public Dictionary<long, Item> Inv = new();
        public List<Item> Bag = new(), Worn = new();
        public Dictionary<int, int> ByTag = new();
        public long Meso;
        public List<MessageBoxData> Taken = new();
        public int ClosedCount, PetClosed;
        public (int State, bool Locked, int Sent) AtPetClose;
        public UiModel Model;
        public UiHost Host;

        /// <summary>The window the engine draws, null for the movie.</summary>
        public RemakeWindowHost N;
        /// <summary>The window for fingers, null for the others.</summary>
        public PhoneRemakeHost P;
        public long Now = 1000;

        /// <param name="before">The same player's window that was open in another look: this one goes on with its paid change.</param>
        public Rig(bool gms2 = false, bool native = false, Rig before = null, PhoneScreen? phone = null)
        {
            if (before != null) (C, Inv, Bag) = (new() { TakeOver = before.C.Unanswered }, before.Inv, before.Bag);
            C.Gms2 = gms2;
            Packs();
            Model = new UiModel(new GameTables(packs, "en")) { HasLocalPlayer = true };
            if (Model.Tables.Items.Get(ArmourId) == null) Assert.Ignore("the data has no item " + ArmourId);
            C.Send = Sent.Add;
            C.FindItem = u => Inv.GetValueOrDefault(u);
            C.BagItems = _ => Bag;
            C.WornItems = () => Worn;
            C.CountByTag = (t, r) => { TagAsks.Add((t, r)); return ByTag.GetValueOrDefault(t); };
            C.Meso = () => Meso;
            C.Store = Stored.Add;
            C.ShowData = Boxes.Add;
            C.CloseBox = Taken.Add;
            C.ClosePetWindow = () => { PetClosed++; AtPetClose = (C.State, C.InputLocked, Sent.Count); };
            C.NoticeText += Notices.Add;
            C.ChatLine += (t, k) => Chat.Add((t, k));
            C.PlaySound += Sounds.Add;
            C.TalkModify += Talks.Add;
            C.Closed += () => ClosedCount++;
            C.Clock = () => Now;
            if (native) N = new RemakeWindowHost(C);
            if (phone is { } screen) P = new PhoneRemakeHost(C, new PhoneRemakeWindow(new PhoneKit(new PhoneMetrics(screen, PhoneUpgradeWindow.LayoutWidth), new PhonePartsTests.Letters())) { Clock = () => Now / 1000.0 });
            var p = N?.Player ?? P?.Player ?? src.Open(C.Movie, r => r.Budget = 20_000_000).Item2;
            var rt = p.RT;
            p.StageW = 1280; p.StageH = 720;
            p.Translate = k => k.TrimStart('$');
            Host = new UiHost(p, C, Model);
            Assert.That(Host.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
            for (int i = 0; i < 10; i++) p.Tick();
        }

        public void Run(int ticks) { for (int i = 0; i < ticks; i++) { Now += 17; N.Window.Advance(1 / 60.0); } }
        public void Click(double x, double y) { N.Window.MouseDown(x, y); N.Window.MouseUp(x, y, false); }
        public void Pick(int shown) { var (x, y) = RemakeWindow.SlotPlace(shown); Click(x + 30, y + 30); }
        public void Press() => Click(RemakeWindow.ButtonX + 20, RemakeWindow.ButtonY + 20);
        public void Set(int i) => Click(RemakeWindow.BoxX + 200, RemakeWindow.SetTop(i) + 60);
        public void Error(byte flag, int code) => C.OnPacket(new ChangeAttributesPacket(5) { Flag = flag, Code = code }, null);
        public void Rolled(long uid) => C.OnPacket(new ChangeAttributesPacket(1) { ApplyUid = uid, HasBody = true }, Body(4, (5, 7), (6, 8)));
        public void Applied(long uid) => C.OnPacket(new ChangeAttributesPacket(2) { ApplyUid = uid, HasBody = true }, Body(4, (5, 7), (6, 8)));

        public string T(string key) => Model.Tables.Common(key);
        public string F(string key, params object[] a) => ClientFormat.Format(T(key), a);

        /// <summary>A held item of the armour id with the given group 2 stats (none: an option that can not be remade).</summary>
        public Item Add(long uid, int rarity = 4, bool worn = false, params (int Stat, int Value)[] stats)
        {
            var it = Item.Create(Model.Tables.Items, ArmourId, rarity);
            it.Uid = uid; it.Rarity = rarity;
            var e = new EquipItem { Id = ArmourId, Uid = uid, RemakeCount = 3 };
            foreach (var (s, v) in stats) e.Options.Stat[2][s] = v;
            it.Record = e;
            Inv[uid] = it;
            (worn ? Worn : Bag).Add(it);
            return it;
        }

        public Item AddGood(long uid, int rarity = 4) => Add(uid, rarity, false, (1, 10), (3, 12));

        public void Open() { if (N != null || P != null) C.BagChanged(); C.OnPacket(new ChangeAttributesPacket(6) { Result = 0 }, null); Sent.Clear(); }

        /// <summary>The server accepts the pick of <paramref name="uid"/> with the ingredients.</summary>
        public void Accept(long uid, params EnchantIngredient[] ing)
        {
            C.OnPacket(new ChangeAttributesPacket(4) { Uid = uid, Ingredients = ing.ToList() }, null);
            Sent.Clear();
        }

        /// <summary>A body reader that gives a copy with the stats and the remake count.</summary>
        public static Func<EquipItem, EquipItem> Body(int remakeCount, params (int Stat, int Value)[] stats) => held =>
        {
            var e = new EquipItem { Id = held.Id, Uid = held.Uid, RemakeCount = remakeCount };
            foreach (var (s, v) in stats) e.Options.Stat[2][s] = v;
            return e;
        };
    }

    static string Stats(Item i) => string.Join(",", i.Record.Options.Stat[2].OrderBy(k => k.Key).Select(k => $"{k.Key}={k.Value}"));

    /// <summary>An item given from outside is picked when the window can take one: after the answer to its opening, or at once.
    /// An old result that is still open comes first.</summary>
    [GameData]
    [Test]
    public void AnItemItIsOpenedForIsPicked()
    {
        var g = new Rig(gms2: true);
        var it = g.AddGood(41);
        g.C.Pick(41);
        Assert.That((g.C.State, g.C.Cur), Is.EqualTo((2, it)));
        var r = new Rig();
        r.AddGood(41); r.AddGood(42);
        r.Sent.Clear();
        r.C.Pick(41);
        Assert.That(r.Sent, Is.Empty, "before the answer to the opening");
        r.C.OnPacket(new ChangeAttributesPacket(6) { Result = 0 }, null);
        var asked = r.Sent.Select(Hex).ToArray();
        var click = new Rig();
        click.AddGood(41);
        click.Open();
        click.C.OnCallback("onSelectItem", new object[] { "41" });
        Assert.That(asked, Is.EqualTo(click.Sent.Select(Hex)).And.Not.Empty, "the same as a click");
        r.C.Pick(42);
        Assert.That(r.Sent, Has.Count.EqualTo(asked.Length * 2));
        var old = new Rig();
        old.AddGood(41); old.AddGood(42);
        old.C.Pick(42);
        old.C.OnPacket(new ChangeAttributesPacket(6) { Result = 1, Uid = 41, HasBody = true }, Rig.Body(4, (5, 7)));
        Assert.That((old.C.FirstItem, old.C.Cur?.Uid), Is.EqualTo((0L, 41L)));
    }

    /// <summary>...and stands there as a clicked one: its tile alone is marked, and after a finished change the movie's button changes the new
    /// item instead of choosing it once more.</summary>
    [GameData]
    [Test]
    public void AnItemFromOutsideAfterAChangeIsTheOneTheButtonTakes()
    {
        var r = new Rig();
        r.AddGood(41); r.AddGood(42);
        r.C.FillBag();
        r.Open();
        for (int i = 0; i < 5; i++) r.Host.Player.Tick();
        var ani = r.Host.Child("m_enchantAni");
        foreach (long uid in new long[] { 41, 42 })
        {
            r.C.Pick(uid);
            r.Accept(uid);
            for (int i = 0; i < 40; i++) r.Host.Player.Tick();
            Assert.That(r.Host.Get(ani, "m_step"), Is.EqualTo("try"), $"{uid}");
            var tile = r.Host.Invoke(ani, "getSelectedSlot");
            Assert.That(tile, Is.Not.Null, $"{uid} has no tile");
            Assert.That(r.Host.Invoke(tile, "getSelected"), Is.True, $"{uid}'s tile is not marked");
            r.Host.Invoke(ani, "setStep", r.Host.Get(ani, "step_retry"));    // as after a change
        }
    }

    /// <summary>An item clicked in the movie before the answer for one from outside: the late answer marks no tile.</summary>
    [GameData]
    [Test]
    public void AClickInTheListTakesTheMarkFromAnItemFromOutside()
    {
        var r = new Rig();
        r.AddGood(41); r.AddGood(42);
        r.C.FillBag();
        r.Open();
        for (int i = 0; i < 5; i++) r.Host.Player.Tick();
        r.C.Pick(41);
        r.C.OnCallback("onSelectItem", new object[] { "42" });
        r.Accept(41);
        Assert.That(r.Host.Invoke(r.Host.Invoke(r.Host.Child("m_enchantAni"), "getSelectedSlot"), "getSelected"), Is.False);
    }

    [GameData]
    [Test]
    public void Gms2LoadKeepsInputOnAndSendsNothing()
    {
        // the GMS2 client's OnLoadComplete (@0x1409ea4e0): state 1 (@0x1409ea4f7), no open send, input left on
        var r = new Rig(gms2: true);
        Assert.That(r.Sent, Is.Empty);
        Assert.That((r.C.State, r.C.InputLocked, r.C.IsClosed), Is.EqualTo((1, false, false)));
        Assert.That(r.Host.Child("m_enchantAni"), Is.Not.Null);
    }

    [GameData]
    [Test]
    public void Gms2SelectComputesIngredientsLocallyAndHandlesKindsFourAndSix()
    {
        // GMS2 UIItemRemakeOptionDialog::onSelectItem (@0x1409ec180) and vfunc_79 (@0x1409eaaf0):
        // local ingredient computation (calcGetItemRemakeIngredientNew), kind 4 error, kind 6 debug resend, no mode 3 keep.
        var r = new Rig(gms2: true);
        var it = r.AddGood(41, rarity: 4); // armour subtype 13, limitLevel 50, remakeCount 3
        Assert.That(r.C.OnCallback("onSelectItem", new object[] { "41" }), Is.True);
        Assert.That(r.Sent, Is.Empty, "GMS2 selects locally without mode 4");
        Assert.That((r.C.State, r.C.Cur, r.C.OptionCount), Is.EqualTo((2, it, 2)));
        Assert.That(r.Model.ItemSlots.ContainsKey(ItemRemakeOptionDialogController.IngredientPrefix + "0"), Is.True);
        Assert.That(r.Model.ItemSlots.ContainsKey(ItemRemakeOptionDialogController.IngredientPrefix + "1"), Is.True);
        Assert.That(r.Model.ItemSlots.ContainsKey(ItemRemakeOptionDialogController.IngredientPrefix + "2"), Is.True);

        // Short ingredients refuse without sending anything.
        r.C.OnClickRemake(41, -1);
        Assert.That((r.Sent.Count, r.Notices.Last(), r.C.State), Is.EqualTo((0, r.T("s_itemremake_error_server_lack_price"), 2)));

        // Supply exact calcGetItemRemakeIngredientNew counts (BlueCrystal=1, CrystalPiece=390, MetaCell=14).
        r.ByTag[ItemTags.ByName("BlueCrystal")] = 1;
        r.ByTag[ItemTags.ByName("CrystalPiece")] = 390;
        r.ByTag[ItemTags.ByName("MetaCell")] = 14;
        r.C.OnClickRemake(41, -1);
        Assert.That(r.Sent.Select(Hex).Single(), Is.EqualTo(Hex(ChangeAttributesRequest.Remake(41))));
        Assert.That((r.C.State, r.C.InputLocked), Is.EqualTo((3, true)));

        // GMS2 kind 4 is OnRemakeError (flag 0 returns state 3 -> 2).
        r.C.OnPacket(new ChangeAttributesPacket(4) { IsGms2 = true, Flag = 0, Code = 5 }, null);
        Assert.That((r.C.State, r.C.InputLocked, r.Notices.Last()), Is.EqualTo((2, false, r.F("s_itemremake_error_server_lack_price", 0, 5))));

        // GMS2 kind 6 is the GM debug resend (does NOT run KMS OnLastResult).
        int resends = 0;
        r.C.DebugResend += () => resends++;
        r.C.OnPacket(new ChangeAttributesPacket(6) { IsGms2 = true }, null);
        Assert.That((resends, r.C.State), Is.EqualTo((1, 2)));

        // Kind 1 result followed by keep (0) sends nothing on GMS2.
        r.Sent.Clear();
        r.C.OnPacket(new ChangeAttributesPacket(1) { IsGms2 = true, ApplyUid = 41, HasBody = true }, Rig.Body(4, (5, 7)));
        r.C.OnClickApply(0);
        Assert.That(r.Sent, Is.Empty, "GMS2 has no mode 3 keep send");
    }

    [Test]
    public void Gms2RemakeIngredientsMatchLuaOracle()
    {
        static (int c1, int c2, int c3, int t1) Calc(int sub, int cnt, int rar, int lv)
        {
            var it = Item.Create(new ItemData { Id = 1, Type = 1, Subtype = sub, LevelLimit = lv }, rar);
            it.Record = new EquipItem { Id = 1, RemakeCount = cnt };
            var list = ItemRemakeOptionDialogController.Gms2RemakeIngredients(it);
            return (list[0].Count, list[1].Count, list[2].Count, list[0].Tag);
        }
        int blue = ItemTags.ByName("BlueCrystal"), red = ItemTags.ByName("RedCrystal"), green = ItemTags.ByName("GreenCrystal");
        Assert.That(Calc(13, 0, 4, 50), Is.EqualTo((1, 200, 11, blue)));
        Assert.That(Calc(13, 3, 4, 50), Is.EqualTo((1, 390, 14, blue)));
        Assert.That(Calc(13, 14, 4, 50), Is.EqualTo((1, 4063, 25, blue)));
        Assert.That(Calc(13, 20, 4, 50), Is.EqualTo((1, 4063, 25, blue)));
        Assert.That(Calc(13, 3, 5, 60), Is.EqualTo((5, 1600, 210, blue)));
        Assert.That(Calc(13, 5, 6, 70), Is.EqualTo((5, 3600, 240, blue)));
        Assert.That(Calc(22, 2, 4, 50), Is.EqualTo((2, 624, 26, blue)));
        Assert.That(Calc(30, 4, 5, 60), Is.EqualTo((10, 4000, 450, red)));
        Assert.That(Calc(31, 4, 5, 60), Is.EqualTo((5, 2000, 225, red)));
        Assert.That(Calc(40, 0, 4, 50), Is.EqualTo((1, 200, 11, red)));
        Assert.That(Calc(41, 3, 5, 60), Is.EqualTo((5, 1600, 210, red)));
        Assert.That(Calc(18, 0, 4, 45), Is.EqualTo((2, 200, 11, green)));
        Assert.That(Calc(18, 0, 5, 42), Is.EqualTo((1, 400, 165, green)));
        Assert.That(Calc(18, 0, 5, 45), Is.EqualTo((10, 400, 165, green)));
        Assert.That(Calc(18, 3, 5, 50), Is.EqualTo((25, 1600, 210, green)));
    }

    [GameData]
    [Test]
    public void LoadSendsOpenedAndLocksInput()
    {
        // OnLoadComplete (:238): state 0, input off, mode 6 [1]
        var r = new Rig();
        Assert.That(r.Sent.Select(Hex).Single(), Is.EqualTo(Hex(ChangeAttributesRequest.Opened())));
        Assert.That((r.C.State, r.C.InputLocked, r.C.IsClosed), Is.EqualTo((0, true, false)));
        Assert.That(r.Host.Child("m_enchantAni"), Is.Not.Null);
        r.Open();
        Assert.That((r.C.State, r.C.InputLocked), Is.EqualTo((1, false)), "kind 6 result 0: input on, state 1");
    }

    /// <summary>The load closes the pet window once, after the state and before the input lock and the open send (:246-256).</summary>
    [GameData]
    [Test]
    public void TheLoadClosesThePetWindow([Values] bool gms2)
    {
        var r = new Rig(gms2);
        Assert.That(r.PetClosed, Is.EqualTo(1));
        Assert.That(r.AtPetClose, Is.EqualTo((gms2 ? 1 : 0, false, 0)));
        r.C.FillBag();
        r.C.Close();
        Assert.That(r.PetClosed, Is.EqualTo(1), "only the load closes it");
    }

    [GameData]
    [Test]
    public void BagHoldsOnlyRemakeableItems()
    {
        // FUN_14129dd50: the category 0 items, then the worn ones, that CanRemakeOption(2) passes
        var r = new Rig();
        r.AddGood(1);
        r.Add(2, 3, false, (1, 10));          // rarity 3
        r.Add(3, 4, false);                   // no group 2 option
        r.Add(4, 4, true, (1, 10));           // worn
        r.C.FillBag();
        var bound = r.C.GetBagSlotBindings(ItemRemakeOptionDialogController.Bag).ToHashSet();
        Assert.That(bound, Is.EquivalentTo(new[] { 1L, 4L }.Select(ItemRemakeOptionDialogController.BagName)));
    }

    [GameData]
    [Test]
    public void AnItemAddedWhileOpenJoinsTheBagAtTheNextFill()
    {
        // OnLoadComplete registers an item event listener (:243) whose vftable 0x142ed6b28 keeps every empty base slot:
        // only the load and the apply (:555) fill the bag
        var r = new Rig();
        r.AddGood(1);
        r.C.FillBag();
        r.AddGood(2);
        var name = ItemRemakeOptionDialogController.BagName;
        Assert.That(r.C.GetBagSlotBindings(ItemRemakeOptionDialogController.Bag), Is.EquivalentTo(new[] { name(1) }));
        r.C.FillBag();
        Assert.That(r.C.GetBagSlotBindings(ItemRemakeOptionDialogController.Bag), Is.EquivalentTo(new[] { name(1), name(2) }));
    }

    [GameData]
    [Test]
    public void PickNeedsTheOpenAnswerAndARemakeableHeldItem()
    {
        // SendChangeAttributesMode4 (:602)
        var r = new Rig();
        r.AddGood(41);
        r.Add(42, 3, false, (1, 10));
        r.Sent.Clear();
        r.C.SendChangeAttributesMode4(41);
        Assert.That(r.Sent, Is.Empty, "state 0: nothing");
        r.Open();
        r.C.SendChangeAttributesMode4(99);
        Assert.That((r.Sent.Count, r.Notices.Single()), Is.EqualTo((0, r.T("s_itemremake_error_server_not_in_inven"))));
        r.C.SendChangeAttributesMode4(42);
        Assert.That((r.Sent.Count, r.Notices.Last()), Is.EqualTo((0, r.T("s_itemremake_error_server_impossible"))));
        Assert.That(r.C.OnCallback("onSelectItem", new object[] { "41" }), Is.True);
        Assert.That(r.Sent.Select(Hex).Single(), Is.EqualTo(Hex(ChangeAttributesRequest.Select(41))));
    }

    [GameData]
    [Test]
    public void AcceptedPicksTheItemAndCountsItsOptions()
    {
        // FUN_14129f940 (:626)
        var r = new Rig();
        var it = r.AddGood(41);
        r.Open();
        r.Accept(99);
        Assert.That((r.C.State, r.C.Cur, r.Notices.Single()), Is.EqualTo((2, (Item)null, r.T("s_itemremake_error_server_not_in_inven"))));
        r.Accept(41);
        Assert.That((r.C.State, r.C.Cur, r.C.OptionCount), Is.EqualTo((2, it, 2)));
        Assert.That(r.Talks, Is.EqualTo(new[] { 100 }));
        Assert.That(r.Sounds, Is.EqualTo(new[] { "Enchant_ItemChoice" }));
        Assert.That(r.Model.ItemSlots.ContainsKey(ItemRemakeOptionDialogController.SelectedSlot), Is.True);
    }

    [GameData]
    [Test]
    public void ShortIngredientRefusesTheRemakeAndSendsNothing()
    {
        // CanPayRemakePrice (:775): a short row that is not the meso tag fails with lack_price
        var r = new Rig();
        var it = r.AddGood(41);
        r.Open();
        int lockItem = r.Model.Tables.Items.TagItemId(0x66);
        Assert.That(lockItem, Is.Not.Zero);
        r.Accept(41, new EnchantIngredient(lockItem, 0, 2));
        r.ByTag[0x66] = 1;
        string before = Stats(it);
        r.C.OnClickRemake(41, -1);
        Assert.That((r.Sent.Count, r.Notices.Single(), r.C.State), Is.EqualTo((0, r.T("s_itemremake_error_server_lack_price"), 2)));
        Assert.That((Stats(it), it.Record.RemakeCount), Is.EqualTo((before, 3)), "nothing changes before the server answers");
        r.ByTag[0x66] = 2;
        r.C.OnClickRemake(41, -1);
        Assert.That(r.Sent.Select(Hex).Single(), Is.EqualTo(Hex(ChangeAttributesRequest.Remake(41))));
        Assert.That((r.C.State, r.C.InputLocked, r.C.SwallowsKeys), Is.EqualTo((3, true, true)));
    }

    [GameData]
    [Test]
    public void IngredientCountAboveTheSlotMaxIsNotCapped()
    {
        // FUN_1412a0e30 (:823) makes each cost item with InitWithCount (item.cpp:2644), which keeps the count as given
        var r = new Rig();
        r.AddGood(41);
        r.Open();
        int lockItem = r.Model.Tables.Items.TagItemId(0x66);
        var data = r.Model.Tables.Items.Get(lockItem);
        Assert.That(data, Is.Not.Null);
        int need = (int)data.SlotMax + 1;
        r.Accept(41, new EnchantIngredient(lockItem, 0, need));
        r.ByTag[0x66] = need - 1;
        r.C.OnClickRemake(41, -1);
        Assert.That((r.Sent.Count, r.Notices.Single()), Is.EqualTo((0, r.T("s_itemremake_error_server_lack_price"))), "one short of the full count");
        r.ByTag[0x66] = need;
        r.C.OnClickRemake(41, -1);
        Assert.That(r.Sent.Select(Hex).Single(), Is.EqualTo(Hex(ChangeAttributesRequest.Remake(41))));
    }

    [GameData]
    [Test]
    public void ShortMesoTagRowIsPaidWithMeso()
    {
        // a short tag 0x60 row costs (need - have) * 1000 meso
        var r = new Rig();
        r.AddGood(41);
        r.Open();
        r.Accept(41, new EnchantIngredient(0, 0x60, 3));
        Assert.That(r.Model.ItemSlots.ContainsKey(ItemRemakeOptionDialogController.IngredientPrefix + "0"), Is.True);
        r.ByTag[0x60] = 1;
        r.Meso = 1999;
        r.C.OnClickRemake(41, -1);
        Assert.That((r.Sent.Count, r.Notices.Single()), Is.EqualTo((0, r.T("s_itemremake_error_server_lack_price"))));
        r.Meso = 2000;
        r.C.OnClickRemake(41, -1);
        Assert.That(r.Sent.Select(Hex).Single(), Is.EqualTo(Hex(ChangeAttributesRequest.Remake(41))));
    }

    [GameData]
    [Test]
    public void LockAsksThenNeedsTwoRowsAndALockItem()
    {
        // OnClickRemake (:487) asks; the yes runs SendRemakeRequest (:988)
        var r = new Rig();
        r.AddGood(41);
        var one = r.Add(42, 4, false, (1, 10));
        r.Open();

        r.C.OnClickRemake(99, 0);
        Assert.That((r.Boxes.Count, r.Sent.Count, r.Notices.Single()), Is.EqualTo((0, 0, r.T("s_itemremake_error_server_not_in_inven"))));

        r.Accept(42);
        r.C.OnClickRemake(42, 0);
        var ask = r.Boxes.Single();
        Assert.That(ask.Type, Is.EqualTo(1));
        Assert.That(r.Sent, Is.Empty, "the ask sends nothing");
        ask.Callback(0, ask);
        Assert.That(r.Boxes.Last().Msg, Is.EqualTo(r.T("s_itemremake_notice_disable_lock_item_option_error_count")));
        Assert.That((r.Sent.Count, r.C.State), Is.EqualTo((0, 2)), "one row: no lock");

        r.Accept(41);
        r.Boxes.Clear();
        r.C.OnClickRemake(41, 0);
        r.Boxes.Single().Callback(1, r.Boxes[0]);
        Assert.That((r.Sent.Count, r.Boxes.Count), Is.EqualTo((0, 1)), "no: nothing");
        r.Boxes[0].Callback(0, r.Boxes[0]);
        Assert.That(r.Sent, Is.Empty, "no lock item held");
        Assert.That(r.Boxes.Last().Msg, Is.EqualTo(r.F("s_itemremake_notice_disable_lock_item_option_when_click_remake", r.C.LockItemText(0x66, 0))));
        Assert.That(r.TagAsks.Last(), Is.EqualTo((0x66, 0)), "without feature 0xa5 the lock level is 0");

        r.ByTag[0x66] = 1;
        r.Model.Features.Add(0xa5);
        r.Boxes.Clear();
        r.C.OnClickRemake(41, 1);
        r.Boxes.Single().Callback(0, r.Boxes[0]);
        Assert.That(r.TagAsks.Last(), Is.EqualTo((0x66, 4)), "feature 0xa5: the rarity");
        // the second row (by the stat order) is stat 3: index 0 (a stat) and its id
        Assert.That(r.Sent.Select(Hex).Single(), Is.EqualTo(Hex(ChangeAttributesRequest.Remake(41, new RemakeLock(0, 3)))));
        Assert.That(r.C.State, Is.EqualTo(3));
        Assert.That(one.Record.Options.Stat[2][1], Is.EqualTo(10));
    }

    [GameData]
    [Test]
    public void LockButtonAsksTheSameTests()
    {
        // GetEnableLockOption (:566)
        var r = new Rig();
        r.AddGood(41);
        r.Add(42, 4, false, (1, 10));
        r.Open();
        r.Accept(42);
        Assert.That(r.C.LockEnabled(), Is.False);
        Assert.That(r.Boxes.Last().Msg, Is.EqualTo(r.T("s_itemremake_notice_disable_lock_item_option_error_count")));
        r.Accept(41);
        Assert.That(r.C.LockEnabled(), Is.False, "no lock item");
        r.ByTag[0x66] = 1;
        int boxes = r.Boxes.Count;
        Assert.That(r.C.LockEnabled(), Is.True);
        Assert.That(r.Boxes.Count, Is.EqualTo(boxes));
    }

    [Test]
    [GameData]
    public void HighRollAsksBeforeTheRemake()
    {
        // StartRemake (:944): rarity 5 or more with a high roll (FUN_1409e4950) asks in box 0x11
        var r = new Rig();
        var it = r.Add(41, 5, false, (0, 1_000_000), (3, 12));
        if (!r.Model.Tables.ItemOptions.IsHighRoll(it.Data, 0, 0, 1_000_000))
        {
            Assert.That(UiDataRows.IsKr(packs), Is.False, "the KMS data has the high stat");
            Assert.Ignore("no highStat in this data");
        }
        var four = r.Add(42, 4, false, (0, 1_000_000), (3, 12));
        r.Open();
        r.Accept(42);
        r.C.StartRemake(42, -1, true);
        Assert.That((r.Boxes.Count, r.Sent.Select(Hex).Single()), Is.EqualTo((0, Hex(ChangeAttributesRequest.Remake(42)))), "rarity 4 sends at once");
        r.Sent.Clear();

        r.Accept(41);
        r.C.StartRemake(41, -1, true);
        var box = r.Boxes.Single();
        Assert.That((box.Type, box.ItemUid, r.Sent.Count), Is.EqualTo((0x11, 41L, 0)));
        Assert.That(box.Msg, Does.EndWith("\n" + r.T("s_itemremake_ask_high_sa_item_option")));
        box.Callback(1, box);
        Assert.That((r.Sent.Count, r.C.Cur, r.C.OptionCount), Is.EqualTo((0, (Item)null, 0)), "no: the pick is cleared");
        Assert.That(r.Model.ItemSlots.ContainsKey(ItemRemakeOptionDialogController.SelectedSlot), Is.False);

        r.Accept(41);
        r.C.StartRemake(41, -1, true);
        r.Boxes.Last().Callback(0, r.Boxes.Last());
        Assert.That(r.Sent.Select(Hex).Single(), Is.EqualTo(Hex(ChangeAttributesRequest.Remake(41))));
        Assert.That(Stats(four), Is.EqualTo("0=1000000,3=12"));

        // the scene ends with the question open: it goes too, and its yes would pay nothing
        r = new Rig();
        r.Add(41, 5, false, (0, 1_000_000));
        r.Open();
        r.Accept(41);
        r.C.StartRemake(41, -1, true);
        r.Sent.Clear();
        int gone = 0;
        r.C.Gone += () => gone++;
        r.Host.Unload();
        Assert.That((r.Taken.Count, gone), Is.EqualTo((1, 1)));
        r.Boxes.Last().Callback(0, r.Boxes.Last());
        Assert.That(r.Sent, Is.Empty);
    }

    [GameData]
    [Test]
    public void RemakeResultThenApplyNewSendsApplyAndStores()
    {
        // FUN_1412a30f0 (:1110), OnClickApply (:520), FUN_1412a3330 (:1131)
        var r = new Rig();
        var it = r.AddGood(41);
        r.Open();
        r.Accept(41);
        r.C.OnClickRemake(41, -1);
        r.Sent.Clear();
        Assert.That((Stats(it), it.Record.RemakeCount), Is.EqualTo(("1=10,3=12", 3)), "nothing changes before the result");

        r.C.OnPacket(new ChangeAttributesPacket(1) { ApplyUid = 41, HasBody = true }, Rig.Body(4, (5, 7), (6, 8)));
        Assert.That(r.C.New, Is.Not.Null.And.Not.SameAs(it));
        Assert.That((Stats(r.C.New), Stats(it), it.Record.RemakeCount), Is.EqualTo(("5=7,6=8", "1=10,3=12", 4)),
            "the result only moves the held item's remake count");
        Assert.That(r.Sounds.Last(), Is.EqualTo("Enchant_Progress"));
        Assert.That(r.Stored, Is.Empty);

        var next = r.C.New;
        r.C.OnClickApply(1);
        Assert.That(r.Sent.Select(Hex).Single(), Is.EqualTo(Hex(ChangeAttributesRequest.Apply(41))));
        Assert.That(r.Stored.Single(), Is.SameAs(next), "the client stores the pick before the server's answer");
        Assert.That((r.C.State, r.Talks.Last(), r.Sounds.Last()), Is.EqualTo((4, 0x67, "Enchant_SuccessEffect")));
        Assert.That(r.C.New, Is.SameAs(next), "after mode 2 the pick stays for the answer");

        r.C.OnPacket(new ChangeAttributesPacket(2) { ApplyUid = 41, HasBody = true }, Rig.Body(4, (5, 7), (6, 8)));
        Assert.That(r.Stored.Count, Is.EqualTo(2));
        Assert.That(Stats(r.Stored[1]), Is.EqualTo("5=7,6=8"));
        Assert.That((r.C.Cur, r.C.New), Is.EqualTo(((Item)null, (Item)null)));
    }

    [GameData]
    [Test]
    public void ApplyKeepAndRefusal()
    {
        var r = new Rig();
        var it = r.AddGood(41);
        r.Open();
        r.Accept(41);
        r.C.OnClickRemake(41, -1);
        r.C.OnPacket(new ChangeAttributesPacket(1) { ApplyUid = 41, HasBody = true }, Rig.Body(4, (5, 7)));
        r.Sent.Clear();

        r.C.OnClickApply(-1);
        Assert.That((r.Sent.Count, r.Stored.Count, r.Notices.Single()), Is.EqualTo((0, 0, r.T("s_itemremake_error_server_fail_apply_option"))));
        Assert.That(Stats(it), Is.EqualTo("1=10,3=12"));

        r.C.OnClickApply(0);
        Assert.That(r.Sent.Select(Hex).Single(), Is.EqualTo(Hex(ChangeAttributesRequest.Keep())));
        Assert.That(r.Stored.Single(), Is.SameAs(it));
        Assert.That((r.C.Cur, r.C.New, Stats(it)), Is.EqualTo(((Item)null, (Item)null, "1=10,3=12")));
    }

    [GameData]
    [Test]
    public void RemakeResultForAGoneItemShowsItsNotice()
    {
        var r = new Rig();
        r.AddGood(41);
        r.Open();
        r.C.OnPacket(new ChangeAttributesPacket(1) { ApplyUid = 41, HasBody = true }, Rig.Body(4));
        Assert.That(r.C.New, Is.Null, "no pick: nothing");
        r.Accept(41);
        r.C.OnPacket(new ChangeAttributesPacket(1) { ApplyUid = 77, HasBody = true }, Rig.Body(4, (5, 7)));
        Assert.That(r.Notices.Single(), Is.EqualTo(r.T("s_itemremake_error_server_not_in_inven")));
        Assert.That(r.Sounds, Does.Not.Contain("Enchant_Progress"));
    }

    [GameData]
    [Test]
    public void LastResultKinds()
    {
        // FUN_1412a2c50 (:1069)
        var r = new Rig();
        var it = r.AddGood(41);
        r.Add(42, 3, false, (1, 10));
        r.C.OnPacket(new ChangeAttributesPacket(6) { Result = 2, ItemId = ArmourId }, null);
        string gone = r.F("s_itemremake_error_prev_option_item_not_exist", r.Model.Tables.ItemName(ArmourId));
        Assert.That((r.C.State, r.Boxes.Single().Msg, r.Boxes[0].Type), Is.EqualTo((1, gone, 0)));
        Assert.That(r.Chat.Single(), Is.EqualTo((gone, 0x14)));

        r.C.OnPacket(new ChangeAttributesPacket(6) { Result = 1, ItemId = ArmourId, Uid = 42, ApplyUid = 42, HasBody = true }, Rig.Body(4));
        Assert.That((r.C.State, r.C.Cur, r.Notices.Single()), Is.EqualTo((1, (Item)null, r.T("s_itemremake_error_server_impossible"))));

        r.C.OnPacket(new ChangeAttributesPacket(6) { Result = 1, ItemId = ArmourId, Uid = 41, ApplyUid = 41, HasBody = true }, Rig.Body(9, (5, 7)));
        Assert.That((r.C.State, r.C.Cur, Stats(r.C.New), it.Record.RemakeCount), Is.EqualTo((3, it, "5=7", 9)));
        Assert.That(Stats(it), Is.EqualTo("1=10,3=12"));
        Assert.That(r.Sent.Count(p => Hex(p) != Hex(ChangeAttributesRequest.Opened())), Is.Zero);
    }

    [GameData]
    [Test]
    public void ASaleRemakeChangeAsksForThePickedItemAgain()
    {
        // OnGameEventChanged (:355-363): only SaleRemake, only with the movie and an item picked (state 2): mode 4 again
        var r = new Rig();
        r.AddGood(41);
        r.Open();
        r.C.OnGameEventChanged("SaleRemake");
        Assert.That(r.Sent, Is.Empty, "state 1: nothing picked");
        r.Accept(41);
        r.C.OnGameEventChanged("SaleGemStoneUpgrade");
        Assert.That(r.Sent, Is.Empty, "another event");
        r.C.OnGameEventChanged("SaleRemake");
        Assert.That(r.Sent.Select(Hex), Is.EqualTo(new[] { Hex(ChangeAttributesRequest.Select(41)) }));
    }

    [GameData]
    [Test]
    public void ErrorShowsTheCodesNoticeAndEndsTheRemake()
    {
        // OnRemakeError (:1152)
        var r = new Rig();
        r.AddGood(41);
        r.Open();
        r.Accept(41);
        r.C.OnClickRemake(41, -1);
        Assert.That(r.C.State, Is.EqualTo(3));
        r.C.OnPacket(new ChangeAttributesPacket(5) { Flag = 1, Code = 9 }, null);
        Assert.That((r.C.State, r.C.InputLocked), Is.EqualTo((3, false)), "flag 1 keeps the remake");
        r.C.OnPacket(new ChangeAttributesPacket(5) { Flag = 0, Code = 9 }, null);
        Assert.That(r.C.State, Is.EqualTo(2));
        var keys = new Dictionary<int, string>
        {
            [1] = "s_itemremake_error_server_not_in_inven", [2] = "s_itemremake_error_server_impossible",
            [3] = "s_itemremake_error_server_null_status", [4] = "s_itemremake_error_server_null_status",
            [5] = "s_itemremake_error_server_lack_price", [6] = "s_itemremake_error_server_fail_apply_option",
            [7] = "s_itemremake_error_server_fail_apply_option", [8] = "s_itemremake_error_server_default",
            [9] = "s_itemremake_error_server_fail_lack_lock_consume_item", [10] = "s_content_shutdown_notice",
            [0] = "s_itemremake_error_server_default",
        };
        r.Notices.Clear();
        foreach (var (code, key) in keys)
        {
            r.C.OnPacket(new ChangeAttributesPacket(5) { Flag = 0, Code = code }, null);
            Assert.That(r.Notices.Last(), Is.EqualTo(r.F(key, 0, code)), "code " + code);
        }
        Assert.That(r.Sent.Count, Is.EqualTo(1), "only the remake");
    }

    [GameData]
    [Test]
    public void CloseClearsTheBoxesAndSlotsAndIgnoresLaterAnswers()
    {
        // vfunc_67 (:302)
        var r = new Rig();
        r.AddGood(41);
        r.Open();
        r.C.FillBag();
        r.Accept(41);
        r.C.OnClickRemake(41, 0);
        var ask = r.Boxes.Single();
        r.C.Close();
        Assert.That(r.Taken, Is.EqualTo(new[] { ask }));
        Assert.That((r.ClosedCount, r.C.IsClosed, r.C.State, r.C.Cur), Is.EqualTo((1, true, 0, (Item)null)));
        Assert.That(r.Model.ItemSlots.Keys.Where(k => k.StartsWith(ItemRemakeOptionDialogController.Bag + ".", StringComparison.Ordinal)), Is.Empty);
        r.ByTag[0x66] = 1;
        int boxes = r.Boxes.Count;
        ask.Callback(0, ask);
        Assert.That(r.Boxes.Count, Is.EqualTo(boxes), "a yes after the close does nothing");
        r.C.OnPacket(new ChangeAttributesPacket(4) { Uid = 41, Ingredients = new() }, null);
        Assert.That((r.Sent.Count, r.C.Cur), Is.EqualTo((0, (Item)null)), "after the close nothing is sent or picked");
        r.C.Close();
        Assert.That(r.Taken, Has.Count.EqualTo(1));
    }

    /// <summary>An invitation that came while the window asked stays when the window closes; the window's own box behind it goes.</summary>
    [GameData]
    [Test]
    public void ClosingTheWindowLeavesABoxOfAnotherWindow()
    {
        var before = MessageBoxQueue.Layer;
        var layer = new MessageBoxController();
        try
        {
            HudTests.Load(layer, HudTests.Model());
            MessageBoxQueue.Layer = layer;
            var r = new Rig();
            var live = new ItemRemakeOptionDialogController();
            MessageBoxData own = null;
            r.C.ShowData = b => live.ShowData(own = b);
            r.C.CloseBox = live.CloseBox;
            r.AddGood(41);
            r.Open();
            r.Accept(41);
            r.C.OnClickRemake(41, 0);
            Assert.That(MessageBoxQueue.Current(), Is.SameAs(own).And.Not.Null);
            var other = MessageBoxQueue.Create(1, "an invitation", null, "");
            MessageBoxQueue.Show(other);
            r.C.Close();
            Assert.That(MessageBoxQueue.Current(), Is.SameAs(other));
            Assert.That(MessageBoxQueue.Contains(own), Is.False);
        }
        finally
        {
            MessageBoxQueue.Clear(1);
            MessageBoxQueue.Layer = before;
        }
    }

    [Test]
    [GameData]
    public void Statics()
    {
        // itemremakescrolldata.cpp: FUN_140616b60, GetDiscountedIngredientCount, GetLockItemId, CanLockOptions
        Assert.That(ItemRemakeOptionDialogController.Sale(0, 0, out uint d0), Is.EqualTo(0));
        Assert.That((ItemRemakeOptionDialogController.Sale(500, 300, out uint d1), d1), Is.EqualTo((1, 500u)));
        Assert.That((ItemRemakeOptionDialogController.Sale(300, 500, out uint d2), d2), Is.EqualTo((2, 500u)));
        Assert.That((ItemRemakeOptionDialogController.Sale(500, 500, out uint d3), d3), Is.EqualTo((1, 500u)));
        Assert.That(d0, Is.Zero);
        Assert.That(ItemRemakeOptionDialogController.DiscountedIngredientCount(10, 2000, 0.5f), Is.EqualTo(8));
        Assert.That(ItemRemakeOptionDialogController.DiscountedIngredientCount(10, 9000, 0.5f), Is.EqualTo(5), "capped at the limit");
        Assert.That(ItemRemakeOptionDialogController.DiscountedIngredientCount(1, 5000, 0.5f), Is.EqualTo(1), "at least 1");

        Packs();
        var t = new GameTables(packs, "en");
        var d = t.Items.Get(ArmourId);
        if (d == null) Assert.Ignore("the data has no item " + ArmourId);
        var it = Item.Create(d, 4);
        var on = new HashSet<int> { 0x8a, 0x8b, 0x9b };
        Assert.That(ItemRemakeOptionDialogController.LockItemId(it, t.ItemModels), Is.EqualTo(0x66));
        Assert.That(ItemRemakeOptionDialogController.CanLockOptions(it, t.ItemModels, on.Contains), Is.True);
        Assert.That(ItemRemakeOptionDialogController.CanLockOptions(it, t.ItemModels, _ => false), Is.False);
        Assert.That(ItemRemakeOptionDialogController.LockItemLevel(it, _ => true), Is.EqualTo(4));
        Assert.That(ItemRemakeOptionDialogController.LockItemLevel(it, _ => false), Is.Zero);
        d.Subtype = 0x12;
        Assert.That(ItemRemakeOptionDialogController.LockItemId(it, t.ItemModels), Is.EqualTo(0x67));
        d.Subtype = 0; d.Type = 0xb;
        Assert.That(ItemRemakeOptionDialogController.LockItemId(it, t.ItemModels), Is.EqualTo(0x68));
        Assert.That(ItemRemakeOptionDialogController.LockItemLevel(it, _ => true), Is.Zero, "a pet's level is 0");
        Assert.That(ItemRemakeOptionDialogController.CanLockOptions(it, t.ItemModels, on.Contains), Is.True);
    }

    /// <summary>
    /// UIItemRemakeOptionDialog::FUN_14129dd50 (unit_14129cfa0_itemremakeoptiondialog.cpp:402) populates m_itemBag through
    /// ItemEnchantSlotBag::vfunc_16 (0x535, itemcustomizecontroller_2.cpp:170) so RemakeOptionAni.onSelectItem receives
    /// l2.data.itemGUID when a tile is clicked.
    /// </summary>
    [GameData]
    [Test]
    public void ClickingABagSlotSendsSelectRequestWithItemGuid()
    {
        var r = new Rig();
        r.AddGood(77);
        r.Open();
        r.C.FillBag();
        for (int i = 0; i < 10; i++) r.Host.Player.Tick();

        var binding = r.C.GetBinding(ItemRemakeOptionDialogController.BagName(77));
        Assert.That(binding, Is.Not.Null);
        Assert.That(Rt.ToString(r.Host.Get(binding, "itemGUID")), Is.EqualTo("77"), "bag slot binding must carry itemGUID (iconType 0x535)");

        var ani = r.Host.Child("m_enchantAni");
        var bag = r.Host.Child("m_itemBag", ani);
        Assert.That(bag, Is.Not.Null);
        object tile = r.Host.Player.Call(bag, "getRendererAt", new object[] { 0 });
        Assert.That(tile, Is.Not.Null, "m_itemBag renders the remakeable item tile");

        r.Sent.Clear();
        var click = r.Host.RT.GetClass("flash.events.MouseEvent").Construct("click", true, false);
        r.Host.Player.Call(tile, "dispatchEvent", new object[] { click });
        for (int i = 0; i < 5; i++) r.Host.Player.Tick();

        var req = r.Sent.OfType<ChangeAttributesRequest>().SingleOrDefault();
        Assert.That(req, Is.Not.Null, "clicking a tile in m_itemBag must send ChangeAttributesRequest.Select");
        Assert.That(req, Is.EqualTo(ChangeAttributesRequest.Select(77)));
        Assert.That(r.Host.RT.Errors, Is.Empty);
    }

    /// <summary>UIItemRemakeOptionDialog keeps UIItemModifyDialogBase::vfunc_43 (@0x1419be8e0, uiitemenchantdialog.cpp:336-352):
    /// with the talk window open, align 5 at (illustX - 0x50, lowerCutY - height); without it, align 1 (top centre, y = 0).</summary>
    [Test]
    [GameData]
    public void LayoutPlacesWindowAboveTalkLowerCutAndTopCentreWithoutTalk()
    {
        var r = new Rig();
        var e = r.Host.Entity;
        int h = (int)Math.Ceiling(Rt.ToNumber(r.Host.Get(e, "height")));
        Assert.That(h, Is.GreaterThan(0));

        r.C.Layout(1280, 720);
        Assert.That(Rt.ToNumber(r.Host.Get(e, "y")), Is.EqualTo(0), "without talk window, align 1 puts dialog at y = 0");
        Assert.That(Rt.ToNumber(r.Host.Get(e, "x")), Is.EqualTo((int)((1280 - (int)Rt.ToNumber(r.Host.Get(e, "width"))) * 0.5f)));

        int lowerCutY = h + 200, illustX = 400;
        r.C.LowerCutGlobalY = () => lowerCutY;
        r.C.IllustGlobalX = () => illustX;
        r.C.Layout(1280, 720);
        Assert.That(Rt.ToNumber(r.Host.Get(e, "x")), Is.EqualTo(illustX - 0x50));
        Assert.That(Rt.ToNumber(r.Host.Get(e, "y")), Is.EqualTo(lowerCutY - h), "dialog bottom sits flush on lowerCutY");
    }

    /// <summary>The drawn window and the movie send the same for the same steps: open, pick, roll, choose, and the next roll.</summary>
    [GameData]
    [TestCase(0)]
    [TestCase(1)]
    public void TheDrawnWindowSendsWhatTheMovieSends(int set)
    {
        var movie = new Rig(); var drawn = new Rig(native: true);
        foreach (var r in new[] { movie, drawn })
        {
            r.AddGood(41); r.AddGood(42);
            r.C.BagChanged();
            r.C.OnPacket(new ChangeAttributesPacket(6) { Result = 0 }, null);
        }
        movie.C.OnCallback("onSelectItem", new object[] { "41" });
        drawn.Pick(0);
        foreach (var r in new[] { movie, drawn }) r.C.OnPacket(new ChangeAttributesPacket(4) { Uid = 41, Ingredients = new() }, null);
        drawn.Run(60);
        movie.C.OnCallback("onClickRemake", new object[] { "41", -1.0 });
        drawn.Press();
        foreach (var r in new[] { movie, drawn }) r.Rolled(41);
        movie.C.OnCallback("onEndRemakeAni", Array.Empty<object>());
        drawn.Run(130);
        drawn.Set(set);
        movie.C.OnCallback("onClickApply", new object[] { (double)set });
        drawn.Press();
        Assert.That(drawn.Sent.Select(Hex), Is.EqualTo(movie.Sent.Select(Hex)));
        Assert.That(drawn.Sounds, Is.EqualTo(movie.Sounds));
        Assert.That(drawn.Talks, Is.EqualTo(movie.Talks));
        Assert.That(drawn.Stored.Select(Stats), Is.EqualTo(movie.Stored.Select(Stats)));
        Assert.That(drawn.N.Window.Phase, Is.EqualTo(RemakePhase.Applied));
    }

    [GameData]
    [Test]
    public void ASecondPressPaysNothingAndTheLateAnswerIsShownOnce()
    {
        var r = new Rig(native: true);
        r.AddGood(41); r.AddGood(42);
        r.Open();
        r.Pick(0); r.Pick(0);
        Assert.That(r.Sent, Has.Count.EqualTo(1));
        r.Accept(41);
        r.Run(60);
        r.Press(); r.Press(); r.Pick(1);
        r.Run(1200);
        r.Press();
        Assert.That(r.Sent, Has.Count.EqualTo(1), "one remake, however long its answer takes");
        Assert.That((r.N.Window.Phase, r.Stored.Count), Is.EqualTo((RemakePhase.Chosen, 0)), "no result before the answer");
        r.Rolled(41);
        r.Run(130);
        Assert.That(r.N.Window.Phase, Is.EqualTo(RemakePhase.Choice));
        r.Set(1);
        r.Press();
        Assert.That(r.Sent, Has.Count.EqualTo(2), "the choice goes once");
        for (int i = 0; i < 3; i++) r.Press();
        Assert.That(r.Sent, Has.Count.EqualTo(3), "the button then asks for the item again, which costs nothing");
    }

    /// <summary>A window that is shown in the other look while a change is out asks and pays nothing again; the late answer is shown
    /// and chosen once.</summary>
    [GameData]
    [Test]
    public void APaidChangeIsCarriedIntoTheOtherLook([Values] bool gms2, [Values] bool toNative, [Values] bool answered)
    {
        var a = new Rig(gms2, !toNative);
        a.AddGood(41); a.AddGood(42);
        Assert.That(a.C.Unanswered, Is.Null);
        a.Open();
        a.C.OnCallback("onSelectItem", new object[] { "41" });
        Select(a, gms2);
        a.C.OnCallback("onClickRemake", new object[] { "41", -1.0 });
        Assert.That(a.C.Unanswered, Is.Not.Null);
        if (answered) a.Rolled(41);
        Assert.That(a.C.Unanswered.New != null, Is.EqualTo(answered));

        var b = new Rig(gms2, toNative, a);
        Assert.That(b.Sent, Is.Empty, "nothing is asked or paid again");
        b.C.OnCallback("onClickRemake", new object[] { "41", -1.0 });
        Assert.That(b.Sent, Is.Empty);
        if (!answered) b.Rolled(41);
        if (toNative)
        {
            b.Run(130);
            Assert.That(b.N.Window.Phase, Is.EqualTo(RemakePhase.Choice));
            b.Set(1);
            b.Press();
        }
        else b.C.OnCallback("onClickApply", new object[] { 1.0 });
        Assert.That(b.Sent.Select(Hex), Is.EqualTo(new[] { Hex(ChangeAttributesRequest.Apply(41)) }));
        Assert.That(b.C.Unanswered, Is.Null, "a choice that is made is not carried on");
    }

    static void Select(Rig r, bool gms2)
    {
        if (!gms2) r.Accept(41);
        foreach (var tag in new[] { "BlueCrystal", "CrystalPiece", "MetaCell" }) r.ByTag[ItemTags.ByName(tag)] = 1000;
        r.Sent.Clear();
    }

    /// <summary>A result can be chosen without a change of this window before it, as the one the server kept is; without a result
    /// nothing is chosen.</summary>
    [GameData]
    [Test]
    public void AChoiceNeedsAResultAndIsMadeOnce()
    {
        var r = new Rig(native: true);
        r.AddGood(41);
        r.Open();
        r.Pick(0);
        r.Accept(41);
        r.C.OnCallback("onClickApply", new object[] { 1.0 });
        Assert.That(r.Sent, Is.Empty);
        r.Rolled(41);
        r.C.OnCallback("onClickApply", new object[] { 1.0 });
        r.C.OnCallback("onClickApply", new object[] { 1.0 });
        Assert.That(r.Sent, Has.Count.EqualTo(1));
    }

    [GameData]
    [Test]
    public void ARefusedRemakeGivesTheButtonBack()
    {
        var r = new Rig(native: true);
        r.AddGood(41);
        r.Open(); r.Pick(0); r.Accept(41); r.Run(60);
        r.Press();
        Assert.That(r.N.Window.ButtonOn, Is.False);
        r.Error(0, 1);
        r.Run(2);
        Assert.That((r.N.Window.Phase, r.Stored.Count), Is.EqualTo((RemakePhase.Chosen, 0)));
        Assert.That(r.Notices, Is.Not.Empty);
        r.Press();
        Assert.That(r.Sent, Has.Count.EqualTo(2), "it can be tried again");
    }

    /// <summary>A choice the server never answers does not hold the window.</summary>
    [GameData]
    [Test]
    public void AChoiceWithoutAnswerIsGivenUp()
    {
        var r = new Rig(native: true);
        r.AddGood(41); r.AddGood(42);
        r.Open(); r.Pick(0);
        Assert.That(r.C.Waits, Is.EqualTo(RemakeWait.Select));
        r.Now += ItemRemakeOptionDialogController.AnswerMs;
        Assert.That(r.C.Waits, Is.EqualTo(RemakeWait.None));
        r.Pick(1);
        Assert.That(r.Sent, Has.Count.EqualTo(2));
    }

    [GameData]
    [Test]
    public void ABagChangeIsTakenOver()
    {
        var r = new Rig(native: true);
        var it = r.AddGood(41);
        r.Open(); r.Pick(0); r.Accept(41, new EnchantIngredient(0, 0x60, 3)); r.Run(60);
        string before = r.N.Window.Shown.Ingredients[0].Count;
        r.ByTag[0x60] = 3;
        r.AddGood(42);
        r.C.BagChanged();
        Assert.That(r.N.Window.Items, Has.Count.EqualTo(2));
        Assert.That(r.N.Window.Shown.Ingredients[0].Count, Is.Not.EqualTo(before), "the material got since is counted");
        Assert.That(r.N.Window.Frame, Is.EqualTo(RemakeWindowState.ChooseRest), "and nothing moves for it");
        r.Bag.Remove(it); r.Inv.Remove(41);
        r.C.BagChanged();
        Assert.That((r.N.Window.Phase, r.N.Window.ButtonOn, r.N.Window.Items.Count), Is.EqualTo((RemakePhase.Empty, false, 1)), "the chosen item is gone");
        Assert.That(r.Sent, Is.Empty);
    }

    /// <summary>During the film and the choice the list stays; what changed is taken over with the choice.</summary>
    [GameData]
    [Test]
    public void ABagChangeWaitsForTheChoice()
    {
        var r = new Rig(native: true);
        r.AddGood(41);
        r.Open(); r.Pick(0); r.Accept(41); r.Run(60); r.Press();
        r.AddGood(42);
        r.C.BagChanged();
        r.Rolled(41);
        r.Run(130);
        Assert.That((r.N.Window.Phase, r.N.Window.Items.Count), Is.EqualTo((RemakePhase.Choice, 1)));
        r.Set(1); r.Press();
        r.Applied(41);
        Assert.That(r.N.Window.Items, Has.Count.EqualTo(2));
    }

    /// <summary>An item chosen a moment before the remake: its answer does not take the place of the item remade.</summary>
    [GameData]
    [Test]
    public void TheAnswerToAnEarlierChoiceIsNotTaken()
    {
        var r = new Rig(native: true);
        r.AddGood(41); r.AddGood(42);
        r.Open(); r.Pick(0); r.Accept(41); r.Run(60); r.Press();
        r.C.OnPacket(new ChangeAttributesPacket(4) { Uid = 42, Ingredients = new() }, null);
        Assert.That(r.C.Cur.Uid, Is.EqualTo(41));
        r.Rolled(41);
        Assert.That(r.N.Window.Outcome.Uid, Is.EqualTo(41));
    }

    [GameData]
    [Test]
    public void ARefusedChoiceShowsTheOldValuesAgain()
    {
        var r = new Rig(native: true);
        r.AddGood(41);
        r.Open(); r.Pick(0); r.Accept(41); r.Run(60); r.Press(); r.Rolled(41); r.Run(130);
        r.Set(1); r.Press();
        Assert.That(Stats(r.Stored[^1]), Is.EqualTo("5=7,6=8"));
        r.Error(0, 1);
        Assert.That(Stats(r.Stored[^1]), Is.EqualTo("1=10,3=12"));
        Assert.That(r.N.Window.Phase, Is.EqualTo(RemakePhase.Empty));
    }

    /// <summary>The box before a remake with a kept attribute: asked once, no sends nothing, yes sends once, another item takes it
    /// back, Escape closes nothing under it.</summary>
    [GameData]
    [Test]
    public void TheBoxBeforeARemakeIsAskedOnce()
    {
        var before = MessageBoxQueue.Layer;
        var layer = new MessageBoxController();
        var r = new Rig(native: true);
        r.ByTag[0x66] = 1;
        r.Model.Features.UnionWith(new[] { 0x89, 0x8a, 0x8b });
        r.AddGood(41); r.AddGood(42);
        r.C.ShowData = b => { r.Boxes.Add(b); MessageBoxQueue.Show(b); };
        r.C.CloseBox = b => { r.Taken.Add(b); MessageBoxQueue.Withdraw(b); };
        try
        {
            HudTests.Load(layer, HudTests.Model());
            MessageBoxQueue.Layer = layer;
            r.Open(); r.Pick(0); r.Accept(41); r.Run(60);
            var (x, y) = r.N.Window.LockPlace(0);
            r.Click(x + 12, y + 9);
            Assert.That(r.N.Window.Locked, Is.Zero);
            r.Press(); r.Press();
            Assert.That((r.Boxes.Count, r.Sent.Count), Is.EqualTo((1, 0)));
            r.Pick(1);
            Assert.That(r.Taken, Is.EqualTo(r.Boxes), "another item takes the box back");
            r.Accept(41); r.Run(60);
            var (x2, y2) = r.N.Window.LockPlace(0);
            r.Click(x2 + 12, y2 + 9);
            r.Press();
            var box = r.Boxes[^1];
            box.Callback(1, box); MessageBoxQueue.Withdraw(box);
            Assert.That(r.Sent, Is.Empty, "no");
            r.Press();
            box = r.Boxes[^1];
            box.Callback(0, box); MessageBoxQueue.Withdraw(box);
            r.Press();
            Assert.That((r.Boxes.Count, r.Sent.Count), Is.EqualTo((3, 1)), "yes sends once");
        }
        finally
        {
            MessageBoxQueue.Clear(1);
            MessageBoxQueue.Layer = before;
        }
    }

    [GameData]
    [Test]
    public void EscapeDoesNotLeaveAnOpenChoice()
    {
        var r = new Rig(native: true);
        r.AddGood(41);
        r.Open(); r.Pick(0); r.Accept(41); r.Run(60); r.Press(); r.Rolled(41); r.Run(130);
        Assert.That((r.C.EscapeKey(), r.ClosedCount), Is.EqualTo((true, 0)));
        r.Press();
        r.C.EscapeKey();
        r.C.Close();
        Assert.That(r.ClosedCount, Is.EqualTo(1));
    }
}

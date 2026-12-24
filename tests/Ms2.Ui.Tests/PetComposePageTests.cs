using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Formats.Text;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Quest;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The pet window's compose tab (needs MS2_DATA): TabContentsPetCompose (tabcontentspetcompose.cpp, label 0xcce,
/// feature 0x8d) with its card, ingredient and enchant parts, the PetCardSlotBag / PetConsumeSlotBag bags (petcardslot.cpp), the
/// notices of FUN_140cb5c90, the gains (FUN_140cb4ed0) and the projected level (FUN_140cb5300), SendComposeRequest
/// (@0x140cb48a0, RequestPet 0xc) and its bind box (HandleComposeBindPetButton @0x1419fd260).</summary>
[DataFixture]
public class PetComposePageTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();
    static ItemData petExpItem { get => petExpBySet.Value; set => petExpBySet.Value = value; }
    static readonly PerDataSet<ItemData> petExpBySet = new();

    const long PetUid = 7, OtherUid = 8, ExpUid = 9;

    static void Packs()
    {
        if (packs != null) return;
        packs = TestData.Packs(DataSets.Dir());
        src = TestData.Movies(packs);
    }

    /// <summary>The first misc item that gives a pet experience and names how much, in the misc file 300.</summary>
    static ItemData PetExpItem(ItemDataTable items)
    {
        if (petExpItem != null) return petExpItem;
        for (int id = 30000000; id < 30100000; id++)
            if (items.Get(id) is { } d && d.IsPetExp && d.FunctionArgs.Count > 0
                && d.FunctionArgInt(0, 0) > 0)
                return petExpItem = d;
        return null;
    }

    /// <summary>The KMS items are known by their tag "PetEXP", the GMS2 ones by their function "AddPetEXP" (GMS2 FUN_140cb5600): the page
    /// offers both.</summary>
    [Test]
    [GameData]
    public void TheDataHasItemsThatGiveAPetExperience()
    {
        Packs();
        var items = GameTables.Shared(packs, "en").Items;
        var found = Enumerable.Range(30000000, 1100000).Select(items.Get).Where(d => d is { IsPetExp: true }).ToList();
        TestContext.Out.WriteLine($"{found.Count}: {string.Join(" ", found.Take(20).Select(d => $"{d.Id} '{d.StringTag}' {d.FunctionName}({string.Join(",", d.FunctionArgs)})"))}");
        Assert.That(found, Is.Not.Empty);
        Assert.That(PetExpItem(items), Is.Not.Null, "one names its experience");
    }

    static PetData BattlePet(GameTables t) =>
        t.Pets.Ids.Select(t.Pets.Find)
            .FirstOrDefault(p => p.Type == 1 && t.Items.Get((int)p.GetItemId()) is { IsPetItem: true } d && d.PetId == p.Id);

    sealed class Rig
    {
        public readonly PetSystemDialogController C;
        public readonly UiModel Model;
        public readonly UiHost Host;
        public readonly PetData Row;
        public readonly ItemData ExpData;
        public readonly List<IOutPacket> Sent = new();
        public readonly List<MessageBoxData> Boxes = new();
        public readonly List<string> Notices = new(), Sounds = new();
        public readonly Dictionary<long, Item> Items = new();
        public long Summon, Now = 1000;
        public int Fusions;

        public Rig()
        {
            Packs();
            Model = new UiModel(GameTables.Shared(packs, "en")) { HasLocalPlayer = true };
            Model.Features.Add(0x8d);
            Row = BattlePet(Model.Tables);
            if (Row == null) Assert.Ignore("no battle pet item in this data");
            ExpData = PetExpItem(Model.Tables.Items);
            if (ExpData == null) Assert.Ignore("no PetEXP item in this data");
            MakePet(PetUid, 3, 40);
            MakePet(OtherUid, 2, 10);
            var exp = Item.Create(ExpData, 1);
            exp.Uid = ExpUid;
            exp.Count = 5;
            exp.Record = new EquipItem { Id = ExpData.Id, Uid = ExpUid };
            Items[ExpUid] = exp;
            C = new PetSystemDialogController
            {
                Pet = () => Items.GetValueOrDefault(PetUid),
                Info = () => new PetIdentity("pet", 40, 0, 3, 1, 1),
                Send = p => { Sent.Add(p); return true; },
                ShowBox = Boxes.Add,
                Checker = BanTextChecker.FromPacks(packs, "en"),
                TabItems = tab => tab == PetComposePage.PetTab ? Items.Values.Where(i => i.Data.IsPetItem).ToList()
                    : tab == PetComposePage.MiscTab ? Items.Values.Where(i => !i.Data.IsPetItem).ToList() : new List<Item>(),
                FindItem = uid => Items.GetValueOrDefault(uid),
                TabSlotCount = _ => 48,
                SummonUid = () => Summon,
                FusionCount = () => Fusions,
                ServerTime = () => Now,
                Notice = Notices.Add,
                SystemSound = Sounds.Add,
            };
            var (rt, p) = src.Open(C.Movie, r => r.Budget = 20_000_000, C.Libraries);
            p.StageW = 1280; p.StageH = 720;
            p.Translate = k => k.TrimStart('$');
            Host = new UiHost(p, C, Model);
            Assert.That(Host.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
            for (int i = 0; i < 10; i++) p.Tick();
        }

        public Item MakePet(long uid, int level, long exp)
        {
            int id = (int)Row.GetItemId();
            var it = Item.Create(Model.Tables.Items, id, 1);
            it.Uid = uid;
            it.Record = new EquipItem { Id = id, Uid = uid, PetLevel = level, PetExp = exp, PetName = "pet" };
            Items[uid] = it;
            return it;
        }

        /// <summary>The compose tab selected on the bar (OnChangeTab(petCompose)).</summary>
        public PetComposePage Open()
        {
            var bar = Host.Child("m_buttonBar");
            int index = C.Tabs.ToList().FindIndex(t => t is PetComposePage);
            Host.Set(bar, "selectedIndex", index);
            for (int i = 0; i < 5; i++) Host.Player.Tick();
            Assert.That(C.Current, Is.SameAs(C.Compose), "the bar's change called OnChangeTab(petCompose)");
            Assert.That(C.Compose.Root, Is.Not.Null);
            return C.Compose;
        }

        public object Enchant => Host.Child("m_petEnchant", C.Compose.Root);
        public string Text(object clip) => Rt.ToString(Host.Get(Host.Child("textField", clip), "htmlText") is string h && h.Length > 0
            ? h : Host.Get(Host.Child("textField", clip), "text"));
    }

    [Test, GameData]
    public void TheComposeTabListsTheCardsAndBindsTheCardBag()
    {
        var r = new Rig();
        Assert.That(r.C.Tabs.Select(t => t.Name), Is.EqualTo(new[] { "petInfo", "petCompose", "petCollect" }),
            "feature 0x8d: compose before collect (vfunc_65)");
        var page = r.Open();
        Assert.That(page.Cards, Is.EquivalentTo(new[] { PetUid, OtherUid }), "the pet tab's pets with a typed PetDataTable row");
        Assert.That(page.Candidates, Is.EqualTo(new[] { ExpUid }), "the misc tab's PetEXP item");
        Assert.That(page.Pool, Is.Empty, "no pet picked: no pool");

        var bag = r.C.Bags[PetComposePage.CardBag];
        Assert.That(bag.Consume, Is.False);
        Assert.That(bag.Slots, Is.EqualTo(15), "max(n, 15), the pet tab's 48 at most");
        Assert.That(r.Host.Get(r.Host.Child("m_itemBag", r.Host.Child("m_petCard", page.Root)), "bagId"), Is.EqualTo(PetComposePage.CardBag));
        Assert.That(r.C.GetBagSlotBindings(PetComposePage.CardBag).First(), Is.EqualTo("PetComposePetCard.PETCARD0"));
        Assert.That(r.C.GetBinding("PetComposePetCard.PETCARD0"), Is.Not.Null, "the first card");
        Assert.That(r.C.GetBinding("PetComposePetCard.PETCARD2"), Is.Null, "past the entries");
        Assert.That(r.C.GetSlotTooltip("PetComposePetCard.PETCARD0"), Is.Not.Empty);
        Assert.That(r.C.Bags.ContainsKey(PetComposePage.IngredientBag) && r.C.Bags.ContainsKey(PetComposePage.EnchantBag), Is.True);
        Assert.That(r.Host.Get(r.Host.Child("m_submit", r.Enchant), "enabled"), Is.EqualTo(false));
        Assert.That(r.Host.RT.Errors, Is.Empty);

        r.Host.Set(r.Host.Child("m_buttonBar"), "selectedIndex", 0);
        for (int i = 0; i < 5; i++) r.Host.Player.Tick();
        Assert.That(page.Root, Is.Null, "left: the root dropped (the client keeps m_ui until vfunc_1)");
        Assert.That(page.Cards, Is.Empty);
        Assert.That(r.C.Bags, Is.Empty, "each part's bags dropped");
    }

    [Test, GameData]
    public void PickingACardFillsThePoolAndTheTarget()
    {
        var r = new Rig();
        r.Summon = OtherUid;
        var page = r.Open();
        int pet = page.Cards.ToList().IndexOf(PetUid);
        Assert.That(r.C.OnCallback("OnSelectPetCard", new object[] { pet }), Is.True);
        Assert.That(page.UidPet, Is.EqualTo(PetUid));
        Assert.That(page.Pool, Is.EqualTo(new[] { (ExpUid, 5) }), "the summoned pet and the picked one stay out");
        Assert.That(r.C.Bags[PetComposePage.IngredientBag].Entries, Is.EqualTo(page.Pool));
        Assert.That(r.C.Bags[PetComposePage.TargetBag].Entries, Is.EqualTo(new[] { (PetUid, 1) }));
        Assert.That(r.Sounds, Does.Contain(PetComposePage.ClickSound));
        string name = new ItemTooltip(r.Model, 0).Name(r.Items[PetUid]);
        Assert.That(r.Text(r.Host.Child("m_itemName", r.Enchant)), Is.EqualTo(name));
        int limit = r.Model.Tables.DailyPetEnchantMaxCount;
        Assert.That(page.BonusLeft(), Is.EqualTo(Math.Max(0, limit)));
        var need = r.Model.Tables.PetExp.Need(3, r.Items[PetUid].Rarity, (ushort)r.Items[PetUid].Data.LevelLimit);
        Assert.That(page.BarText(3, 40, need), Does.Contain(PetSystemDialogController.Num(need)));

        r.Summon = 0;
        Assert.That(r.C.OnCallback("OnSelectPetCard", new object[] { pet }), Is.True);
        Assert.That(page.Pool, Is.EqualTo(new[] { (OtherUid, 1), (ExpUid, 5) }), "cards first, then the candidates");
        Assert.That(r.C.OnCallback("OnSelectPetCard", new object[] { 9 }), Is.True);
        Assert.That(page.UidPet, Is.EqualTo(PetUid), "an index past the cards does nothing");
        Assert.That(r.Host.RT.Errors, Is.Empty);
    }

    [Test, GameData]
    public void IngredientsMoveBetweenThePoolAndTheSelectionWithTheCost()
    {
        var r = new Rig();
        var page = r.Open();
        page.OnPetCardClicked(page.Cards.ToList().IndexOf(PetUid));
        int exp = page.Pool.ToList().FindIndex(e => e.Uid == ExpUid);
        r.Sounds.Clear();
        Assert.That(r.C.OnCallback("OnSelectPetIngredient", new object[] { exp }), Is.True);
        Assert.That(page.Selected, Is.EqualTo(new[] { (ExpUid, 1) }));
        Assert.That(page.Pool.Single(e => e.Uid == ExpUid).Count, Is.EqualTo(4));
        Assert.That(page.AvailableCount(ExpUid), Is.EqualTo(4));
        page.OnIngredientClicked(page.Pool.ToList().FindIndex(e => e.Uid == ExpUid));
        Assert.That(page.Selected, Is.EqualTo(new[] { (ExpUid, 1), (ExpUid, 1) }), "one entry per pick");
        page.OnIngredientClicked(page.Pool.ToList().FindIndex(e => e.Uid == OtherUid));
        Assert.That(page.Pool.Any(e => e.Uid == OtherUid), Is.False, "the pet card's only one left the pool");
        Assert.That(r.C.Bags[PetComposePage.EnchantBag].Entries, Is.EqualTo(page.Selected));

        int rar = r.Items[PetUid].Rarity;
        var other = r.Items[OtherUid];
        long cost = 2 * PetFormulas.EnchantBookCost(rar) + PetFormulas.EnchantCost(rar, other.Rarity, 2, 10);
        Assert.That(page.TotalCost(), Is.EqualTo(cost), "ApplyPetComposeSale(cost) x count over the selection");
        Assert.That(r.Text(r.Host.Child("m_cost", r.Enchant)), Does.Contain(PetSystemDialogController.Num(cost)));
        Assert.That(r.Sounds, Has.Count.EqualTo(3), "each pick plays the click");
        Assert.That(r.Host.Get(r.Host.Child("m_submit", r.Enchant), "enabled"), Is.EqualTo(true));

        Assert.That(r.C.OnCallback("OnSelectPetEnchant", new object[] { 2 }), Is.True);
        Assert.That(page.Pool.Single(e => e.Uid == OtherUid).Count, Is.EqualTo(1), "back to the pool as a new entry");
        Assert.That(page.Selected, Has.Count.EqualTo(2));

        r.Items[ExpUid].Count = 20;
        page.OnPetCardClicked(page.Cards.ToList().IndexOf(PetUid));
        for (int i = 0; i < 14; i++) page.OnIngredientClicked(page.Pool.ToList().FindIndex(e => e.Uid == ExpUid));
        Assert.That(page.Selected, Has.Count.EqualTo(PetComposePage.MaxSelected), "12 at most");
        Assert.That(r.Host.RT.Errors, Is.Empty);
    }

    [Test, GameData]
    public void HeldLockedAndMaxedPetsGiveTheNotices()
    {
        var r = new Rig();
        var page = r.Open();
        page.OnPetCardClicked(page.Cards.ToList().IndexOf(PetUid));
        int other() => page.Pool.ToList().FindIndex(e => e.Uid == OtherUid);

        r.Items[OtherUid].Record.PetHasItems = true;
        page.OnIngredientClicked(other());
        r.Items[OtherUid].Record.PetHasItems = false;
        r.Items[OtherUid].LockState = 1;
        page.OnIngredientClicked(other());
        r.Items[OtherUid].LockState = 0;
        r.Items[OtherUid].UnlockTime = r.Now + 60;
        page.OnIngredientClicked(other());
        Assert.That(r.Notices, Is.EqualTo(new[] { "s_err_cannot_compose_petitem_hasitem", "s_itemlock_invalid_petcompose", "s_itemlock_invalid_petcompose" }));
        Assert.That(page.Selected, Is.Empty);
        r.Items[OtherUid].UnlockTime = r.Now;
        page.OnIngredientClicked(other());
        Assert.That(page.Selected, Is.EqualTo(new[] { (OtherUid, 1) }), "an unlock time reached is no lock");
        Assert.That(r.C.IsUnavailable(OtherUid), Is.False);
        r.Items[OtherUid].LockState = 1;
        Assert.That(r.C.IsUnavailable(OtherUid), Is.True, "the consume slot's seal");

        r.Notices.Clear();
        r.Items[PetUid].Record.PetLevel = (int)r.Model.Tables.PetMaxLevel;
        page.OnIngredientClicked(page.Pool.ToList().FindIndex(e => e.Uid == ExpUid));
        Assert.That(r.Notices, Is.EqualTo(new[] { "s_pet_not_enchant" }));
    }

    [Test, GameData]
    public void TheSendSumsPerUidAndTheGainsProjectTheLevel()
    {
        var r = new Rig();
        var page = r.Open();
        page.OnPetCardClicked(page.Cards.ToList().IndexOf(PetUid));
        page.OnIngredientClicked(page.Pool.ToList().FindIndex(e => e.Uid == OtherUid));
        page.OnIngredientClicked(page.Pool.ToList().FindIndex(e => e.Uid == ExpUid));
        page.OnIngredientClicked(page.Pool.ToList().FindIndex(e => e.Uid == ExpUid));

        var pet = r.Items[PetUid];
        var other = r.Items[OtherUid];
        uint limit = (uint)r.Model.Tables.DailyPetEnchantMaxCount;
        var (pb, px) = PetFormulas.EnchantExp(pet.Rarity, other.Rarity, 2, 10, 0, limit, (ushort)other.Data.LevelLimit);
        long expArg = r.ExpData.FunctionArgInt(0, 0);
        Assert.That(page.ComputeGains(), Is.EqualTo((pb + 2 * expArg, px)));

        // FUN_140cb5300, checked from its result, not by a copy of its loop: the needs of the levels passed plus the exp left
        // give the total, and under the max the exp left is short of the next level's need.
        long total = 40 + pb + 2 * expArg + px;
        var ll = (ushort)pet.Data.LevelLimit;
        var (level, exp) = page.Projected();
        uint max = r.Model.Tables.PetMaxLevel;
        Assert.That(level, Is.GreaterThanOrEqualTo((ushort)3));
        long spent = 0;
        for (ushort l = 3; l < level; l++) spent += r.Model.Tables.PetExp.Need(l, pet.Rarity, ll);
        if (level < max)
        {
            Assert.That(spent + exp, Is.EqualTo(total), "the gains spent on the levels passed, the rest kept");
            Assert.That(exp, Is.LessThan(r.Model.Tables.PetExp.Need(level, pet.Rarity, ll)), "stops short of the next need");
        }
        else
        {
            Assert.That((level, exp), Is.EqualTo(((ushort)max, 0L)), "at the max the exp is dropped");
            Assert.That(spent, Is.LessThanOrEqualTo(total));
        }

        Assert.That(r.C.OnCallback("OnPetEnchant", Array.Empty<object>()), Is.True);
        var sent = (PetComposeRequest)r.Sent.Single();
        Assert.That(sent.PetUid, Is.EqualTo(PetUid));
        Assert.That(sent.Items, Is.EqualTo(new[] { (OtherUid, 1), (ExpUid, 2) }), "summed per uid, ascending");
        Assert.That(page.Gains, Is.EqualTo((pb + 2 * expArg, px)));

        r.C.NotifyPage(PetComposePage.FusionCount);
        Assert.That(page.Selected, Is.Empty, "the answer rebuilds the lists");
        Assert.That(r.Text(r.Host.Child("m_successMsg", r.Enchant)),
            Is.EqualTo(ClientFormat.Format(r.C.T("s_pet_compose_compose_success"), pb + 2 * expArg, px)));
        Assert.That(r.Host.RT.Errors, Is.Empty);
    }

    [Test, GameData]
    public void APetThatBindsAsksFirstAndTheYesSends()
    {
        var r = new Rig();
        r.Items[PetUid].Record.Transfer = new ItemTransfer { Rule = 8 };
        var page = r.Open();
        page.OnPetCardClicked(page.Cards.ToList().IndexOf(PetUid));
        page.OnIngredientClicked(page.Pool.ToList().FindIndex(e => e.Uid == ExpUid));
        page.SendComposeRequest(false);
        Assert.That(r.Sent, Is.Empty, "the bind box first");
        var box = r.Boxes.Single();
        Assert.That((box.Type, box.Extra, box.ItemUid), Is.EqualTo((0x11, PetComposePage.BindPetTag, PetUid)));

        Func<long, Item> find = uid => r.Items.GetValueOrDefault(uid);
        var boxes = new MessageBoxController
        {
            ComposeBindPet = (b, u) => PetSystemDialogController.AnswerBindPet<PetComposePage>(r.C, find, b, u, p => p.SendComposeRequest(true)),
            data = box,
        };
        Assert.That(boxes.HandlePlainTag(1, PetComposePage.BindPetTag), Is.True, "no: 1, nothing sent");
        Assert.That(r.Sent, Is.Empty);
        Assert.That(boxes.HandlePlainTag(0, PetComposePage.BindPetTag), Is.True);
        Assert.That(r.Sent.Single(), Is.InstanceOf<PetComposeRequest>(), "yes: SendComposeRequest(1)");
        Assert.That(PetSystemDialogController.AnswerBindPet<PetComposePage>(r.C, _ => null, 0, PetUid, _ => Assert.Fail()), Is.False,
            "the pet gone: 0, the box kept");
        Assert.That(PetSystemDialogController.AnswerBindPet<PetCollectPage>(r.C, find, 0, PetUid, _ => Assert.Fail()), Is.False,
            "another page shown: 0");
        boxes.ComposeBindPet = null;
        Assert.That(boxes.HandlePlainTag(0, PetComposePage.BindPetTag), Is.False, "no local player: 0");
        boxes.data = null;
        Assert.That(boxes.HandlePlainTag(0, PetComposePage.BindPetTag), Is.True, "no record: 1");
        r.C.Close();
        Assert.That(PetSystemDialogController.AnswerBindPet<PetComposePage>(r.C, find, 0, PetUid, _ => Assert.Fail()), Is.False,
            "the window closing (vfunc_55): 0");
        Assert.That(PetSystemDialogController.AnswerBindPet<PetComposePage>(null, find, 0, PetUid, _ => Assert.Fail()), Is.True,
            "no window: 1");
    }
}

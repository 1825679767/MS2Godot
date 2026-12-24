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

/// <summary>The pet window's evolution tab (needs MS2_DATA): TabContentsPetEvolution (tabcontentspetevolution.cpp, label 0xccf,
/// feature 0xeb) with its card, ingredient and enchant parts, the notices of FUN_140acbe00, the cost (FUN_140ac9140), the preview
/// (FUN_140ac9e20), OnPetEnchant (@0x140acaf50, RequestPet 0x11 / 0x12), its bind box and the answers (window events 7 and 8).</summary>
[DataFixture]
public class PetEvolutionPageTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();

    const long PetUid = 7, OtherUid = 8, ThirdUid = 9, LowUid = 10;

    static void Packs()
    {
        if (packs != null) return;
        packs = TestData.Packs(DataSets.Dir());
        src = TestData.Movies(packs);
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
        public readonly List<IOutPacket> Sent = new();
        public readonly List<MessageBoxData> Boxes = new();
        public readonly List<string> Notices = new(), Sounds = new(), Chats = new();
        public readonly List<long> Evolved = new();
        public readonly Dictionary<long, Item> Items = new();
        public long Summon, Now = 1000;
        public bool Debug;
        public readonly uint Need;

        public Rig()
        {
            Packs();
            Model = new UiModel(GameTables.Shared(packs, "en")) { HasLocalPlayer = true };
            Model.Features.Add(0x8d);
            Model.Features.Add(PetEvolutionPage.Feature);
            Row = BattlePet(Model.Tables);
            if (Row == null) Assert.Ignore("no battle pet item in this data");
            int max = (int)Model.Tables.PetMaxLevel;
            var pet = MakePet(PetUid, max);
            Need = Model.Tables.PetEvolution(pet.Data.LevelLimit, pet.Rarity);
            if (Need < 3) Assert.Ignore("no evolution need for this pet's level limit and rarity");
            MakePet(OtherUid, max);
            MakePet(ThirdUid, max);
            MakePet(LowUid, 3);
            C = new PetSystemDialogController
            {
                Pet = () => Items.GetValueOrDefault(PetUid),
                Info = () => new PetIdentity("pet", 40, 0, (short)max, 1, 1),
                Send = p => { Sent.Add(p); return true; },
                ShowBox = Boxes.Add,
                Checker = BanTextChecker.FromPacks(packs, "en"),
                TabItems = tab => tab == PetEvolutionPage.PetTab ? Items.Values.ToList() : new List<Item>(),
                FindItem = uid => Items.GetValueOrDefault(uid),
                TabSlotCount = _ => 48,
                SummonUid = () => Summon,
                FusionCount = () => 0,
                ServerTime = () => Now,
                Notice = Notices.Add,
                SystemSound = Sounds.Add,
                ChatCommand = Chats.Add,
                PetEvolved = Evolved.Add,
                DebugMode = () => Debug,
            };
            var (rt, p) = src.Open(C.Movie, r => r.Budget = 20_000_000, C.Libraries);
            p.StageW = 1280; p.StageH = 720;
            p.Translate = k => k.TrimStart('$');
            Host = new UiHost(p, C, Model);
            Assert.That(Host.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
            for (int i = 0; i < 10; i++) p.Tick();
        }

        public Item MakePet(long uid, int level)
        {
            int id = (int)Row.GetItemId();
            var it = Item.Create(Model.Tables.Items, id, 1);
            it.Uid = uid;
            it.Record = new EquipItem { Id = id, Uid = uid, PetLevel = level, PetName = "pet" };
            Items[uid] = it;
            return it;
        }

        /// <summary>The evolution tab selected on the bar (OnChangeTab(petEvolution)).</summary>
        public PetEvolutionPage Open()
        {
            var bar = Host.Child("m_buttonBar");
            int index = C.Tabs.ToList().FindIndex(t => t is PetEvolutionPage);
            Host.Set(bar, "selectedIndex", index);
            for (int i = 0; i < 5; i++) Host.Player.Tick();
            Assert.That(C.Current, Is.SameAs(C.Evolution), "the bar's change called OnChangeTab(petEvolution)");
            Assert.That(C.Evolution.Root, Is.Not.Null);
            return C.Evolution;
        }

        public PetEvolutionPage Picked()
        {
            var page = Open();
            page.OnPetCardClicked(page.Cards.ToList().IndexOf(PetUid));
            return page;
        }

        public void Pick(PetEvolutionPage page, long uid) => page.OnIngredientClicked(page.Pool.ToList().FindIndex(e => e.Uid == uid));

        public object Enchant => Host.Child("m_petEnchant", C.Evolution.Root);
        public string Text(string name) => Text(Host.Child(name, Enchant));
        public string Text(object clip) => Rt.ToString(Host.Get(Host.Child("textField", clip), "text"));
        public string Html(string name) => Rt.ToString(Host.Get(Host.Child("textField", Host.Child(name, Enchant)), "htmlText"));
    }

    [Test, GameData]
    public void TheEvolutionTabListsTheMaxLevelPetsAndBindsTheCardBag()
    {
        var r = new Rig();
        Assert.That(r.C.Tabs.Select(t => t.Name), Is.EqualTo(new[] { "petInfo", "petCompose", "petEvolution", "petCollect" }),
            "features 0x8d and 0xeb: compose, evolution, then collect (vfunc_65)");
        var page = r.Open();
        Assert.That(page.Cards, Is.EquivalentTo(new[] { PetUid, OtherUid, ThirdUid }), "the pets at the max level only");
        Assert.That(page.Pool, Is.Empty, "no pet picked: no pool");
        Assert.That(r.C.Bags[PetEvolutionPage.CardBag].Consume, Is.False);
        Assert.That(r.Host.Get(r.Host.Child("m_itemBag", r.Host.Child("m_petCard", page.Root)), "bagId"), Is.EqualTo(PetEvolutionPage.CardBag));
        Assert.That(r.C.Bags.ContainsKey(PetEvolutionPage.IngredientBag) && r.C.Bags.ContainsKey(PetEvolutionPage.EnchantBag), Is.True);
        Assert.That(r.Host.RT.Errors, Is.Empty);

        r.Host.Set(r.Host.Child("m_buttonBar"), "selectedIndex", 0);
        for (int i = 0; i < 5; i++) r.Host.Player.Tick();
        Assert.That(page.Root, Is.Null, "left: the root dropped (the client keeps m_ui until vfunc_1)");
        Assert.That(page.Cards, Is.Empty);
        Assert.That(r.C.Bags, Is.Empty, "each part's bags dropped");
        Assert.That(r.Model.ItemSlots.ContainsKey(PetEvolutionPage.ResultSlot), Is.False, "the preview slot dropped");
    }

    [Test, GameData]
    public void PickingACardFillsThePoolTheTargetAndThePreview()
    {
        var r = new Rig();
        r.Summon = ThirdUid;
        ItemOptionReader.Set(r.Items[PetUid].Record.Options, ItemOptionReader.Random, 0, 0, 77, false);
        var page = r.Open();
        r.Sounds.Clear();
        Assert.That(r.C.OnCallback("OnSelectPetCard", new object[] { page.Cards.ToList().IndexOf(PetUid) }), Is.True);
        Assert.That(page.UidPet, Is.EqualTo(PetUid));
        Assert.That(page.Pool, Is.EqualTo(new[] { (OtherUid, 1), (LowUid, 1) }),
            "the same pet id and rarity, but not the summoned pet or the picked one");
        Assert.That(r.C.Bags[PetEvolutionPage.IngredientBag].Entries, Is.EqualTo(page.Pool));
        Assert.That(r.C.Bags[PetEvolutionPage.TargetBag].Entries, Is.EqualTo(new[] { (PetUid, 1) }));
        Assert.That(r.Sounds, Does.Contain(PetEvolutionPage.ClickSound));
        var it = r.Items[PetUid];
        string plain = new ItemTooltip(r.Model, 0).Name(it);
        string color = $"{r.Model.Tables.Items.TextColor(it.Rarity) & 0xffffff:x6}";
        Assert.That(r.Text("m_itemName"), Is.EqualTo(plain));
        Assert.That(r.Html("m_itemName"), Does.Contain("FONT").IgnoreCase.And.Contain(color).IgnoreCase,
            "CItem::FUN_140528160: the name in the rarity's colour");
        Assert.That(page.BarText(1, r.Need), Is.EqualTo(ClientFormat.Format("{0}/{1}", 1, r.Need)));

        var pet = r.Items[PetUid];
        if (PetFormulas.EvolutionResultLevel(pet.Rarity + 1, (ushort)pet.Data.LevelLimit) > 0
            && r.Host.Child("m_evolutionSlot", r.Enchant) != null)
        {
            var slot = r.Model.ItemSlots[PetEvolutionPage.ResultSlot];
            Assert.That(slot.Item.Rarity, Is.EqualTo(pet.Rarity + 1), "the next rarity");
            Assert.That(slot.Item.Record.PetLevel, Is.EqualTo(PetFormulas.EvolutionResultLevel(pet.Rarity + 1, (ushort)pet.Data.LevelLimit)));
            Assert.That(slot.Item.Record.PetName, Is.EqualTo("pet"));
            // the constant options of the next rarity, and just the pet's own random ones
            var constant = r.Model.Tables.ItemOptions.ConstantOptionValues(slot.Item.Data, slot.Item.Rarity);
            Assert.That(constant, Is.Not.Empty, "the pet has no constant option to show");
            Assert.That(ItemOptionReader.Group(slot.Item.Record.Options, ItemOptionReader.Constant).Select(o => (o.Stat, o.Special, o.Value.Units)),
                Is.EqualTo(constant.Select(o => (o.Stat, o.Special, o.Value.Units))));
            Assert.That(ItemOptionReader.Group(slot.Item.Record.Options, ItemOptionReader.Random).Select(o => (o.Stat, o.Special, o.Value.Units)),
                Is.EqualTo(new[] { (0, 0, 77) }));
        }

        Assert.That(r.C.OnCallback("OnSelectPetCard", new object[] { 9 }), Is.True);
        Assert.That(page.UidPet, Is.EqualTo(PetUid), "an index past the cards does nothing");
        Assert.That(r.Host.RT.Errors, Is.Empty);
    }

    [Test, GameData]
    public void IngredientsMoveWithThePointsAndTheCost()
    {
        var r = new Rig();
        var page = r.Picked();
        r.Items[ThirdUid].Record.PetEvolutionPoint = 1;
        r.Sounds.Clear();
        Assert.That(r.C.OnCallback("OnSelectPetIngredient", new object[] { page.Pool.ToList().FindIndex(e => e.Uid == OtherUid) }), Is.True);
        r.Pick(page, ThirdUid);
        Assert.That(page.Selected, Is.EqualTo(new[] { (OtherUid, 1), (ThirdUid, 1) }));
        Assert.That(page.Pool.Any(e => e.Uid == OtherUid || e.Uid == ThirdUid), Is.False);
        Assert.That(r.C.Bags[PetEvolutionPage.EnchantBag].Entries, Is.EqualTo(page.Selected));
        Assert.That(page.SelectedPointTotal(), Is.EqualTo(2), "1 for a pet without points, else its points");
        long cost = 2 * PetFormulas.EvolutionCostOf(r.Items[PetUid].Rarity);
        Assert.That(page.TotalCost(), Is.EqualTo(cost));
        Assert.That(r.Text("m_cost"), Does.Contain(PetSystemDialogController.Num(cost)));
        Assert.That(r.Sounds, Has.Count.EqualTo(2), "each pick plays the click");
        Assert.That(r.Host.Get(r.Host.Child("m_submit", r.Enchant), "enabled"), Is.EqualTo(true), "max level with a selection");

        Assert.That(r.C.OnCallback("OnSelectPetEnchant", new object[] { 0 }), Is.True);
        Assert.That(page.Selected, Is.EqualTo(new[] { (ThirdUid, 1) }));
        Assert.That(page.Pool.Single(e => e.Uid == OtherUid).Count, Is.EqualTo(1), "back to the pool as a new entry");
        Assert.That(r.Host.RT.Errors, Is.Empty);
    }

    [Test, GameData]
    public void TheSelectionStopsAtTwelve()
    {
        var r = new Rig();
        if (r.Need < 14) Assert.Ignore("the need is under 14 points");
        for (long uid = 20; uid < 34; uid++) r.MakePet(uid, (int)r.Model.Tables.PetMaxLevel);
        var page = r.Picked();
        for (long uid = 20; uid < 34; uid++) r.Pick(page, uid);
        Assert.That(page.Selected, Has.Count.EqualTo(PetEvolutionPage.MaxSelected), "12 at most");
        Assert.That(r.Notices, Is.Empty);
    }

    [Test, GameData]
    public void HeldLockedReachedAndLowPetsGiveTheNotices()
    {
        var r = new Rig();
        var page = r.Picked();
        r.Items[OtherUid].Record.PetHasItems = true;
        r.Pick(page, OtherUid);
        r.Items[OtherUid].Record.PetHasItems = false;
        r.Items[OtherUid].LockState = 1;
        r.Pick(page, OtherUid);
        r.Items[OtherUid].LockState = 0;
        r.Items[OtherUid].UnlockTime = r.Now + 60;
        r.Pick(page, OtherUid);
        r.Items[OtherUid].UnlockTime = r.Now;
        r.Items[PetUid].Record.PetEvolutionPoint = (int)r.Need - 1;
        r.Pick(page, OtherUid);
        Assert.That(page.Selected, Is.EqualTo(new[] { (OtherUid, 1) }), "an unlock time reached is no lock");
        r.Pick(page, ThirdUid);
        Assert.That(page.Selected, Has.Count.EqualTo(1), "the points reached with the selection");
        r.Items[PetUid].Record.PetEvolutionPoint = 0;
        r.Items[PetUid].Record.PetLevel = 3;
        r.Pick(page, ThirdUid);
        Assert.That(r.Notices, Is.EqualTo(new[] { "s_err_cannot_evolution_petitem_hasitem", "s_itemlock_invalid_petevolution",
            "s_itemlock_invalid_petevolution", "s_err_cannot_evolution_consume", "s_pet_not_evolution" }));
    }

    [Test, GameData]
    public void ThePointSendAndTheEvolveSendWithTheirAnswers()
    {
        var r = new Rig();
        var page = r.Picked();
        r.Items[ThirdUid].Record.PetEvolutionPoint = 1;
        r.Pick(page, ThirdUid);
        r.Pick(page, OtherUid);
        Assert.That(r.C.OnCallback("OnPetEnchant", Array.Empty<object>()), Is.True);
        var sent = (PetEvolutionPointRequest)r.Sent.Single();
        Assert.That((sent.PetUid, sent.Uids), Is.EqualTo((PetUid, (IReadOnlyList<long>)new[] { ThirdUid, OtherUid })), "the selection's order");
        Assert.That(page.State, Is.EqualTo(2), "the selection's points");

        r.Items[PetUid].Record.PetEvolutionPoint = 2;
        r.Sounds.Clear();
        r.C.NotifyPage(PetEvolutionPage.PointUp);
        Assert.That(page.Selected, Is.Empty, "the answer rebuilds the lists");
        Assert.That(page.UidPet, Is.EqualTo(PetUid), "the pet stays");
        Assert.That(r.Text("m_resultMsg"), Is.EqualTo(ClientFormat.Format(r.C.T("s_pet_evolution_pointup_success"), 2u)));
        Assert.That(r.Sounds, Is.EqualTo(new[] { PetEvolutionPage.PointUpSound }));

        r.Items[PetUid].Record.PetEvolutionPoint = (int)r.Need;
        r.C.NotifyPage(PetEvolutionPage.PointUp);
        Assert.That(r.Text("m_evolutionMsg"), Is.EqualTo(r.C.T("s_pet_evolution_enable_evolution")));
        Assert.That(r.Host.Get(r.Host.Child("m_submit", r.Enchant), "enabled"), Is.EqualTo(true), "the points reached");
        r.Sent.Clear();
        page.OnPetEnchant(false);
        Assert.That(r.Sent.Single(), Is.EqualTo(new PetEvolveRequest(PetUid)));
        Assert.That(page.State, Is.EqualTo(0));

        r.Sounds.Clear();
        r.C.NotifyPage(PetEvolutionPage.Evolved);
        Assert.That(r.Text("m_resultMsg"), Is.EqualTo(ClientFormat.Format(r.C.T("s_pet_evolution_success"), 0u)));
        Assert.That(r.Sounds, Is.EqualTo(new[] { PetEvolutionPage.SuccessSound }));
        Assert.That(r.Evolved, Is.EqualTo(new[] { PetUid }), "the inventory slot refreshed");
        Assert.That(r.Host.RT.Errors, Is.Empty);
    }

    [Test, GameData]
    public void APetThatBindsAsksFirstAndTheYesSends()
    {
        var r = new Rig();
        r.Items[PetUid].Record.Transfer = new ItemTransfer { Rule = 8 };
        var page = r.Picked();
        r.Pick(page, OtherUid);
        page.OnPetEnchant(false);
        Assert.That(r.Sent, Is.Empty, "the bind box first");
        var box = r.Boxes.Single();
        Assert.That((box.Type, box.Extra, box.ItemUid), Is.EqualTo((0x11, PetEvolutionPage.BindPetTag, PetUid)));

        Func<long, Item> find = uid => r.Items.GetValueOrDefault(uid);
        var boxes = new MessageBoxController
        {
            EvolutionBindPet = (b, u) => PetSystemDialogController.AnswerBindPet<PetEvolutionPage>(r.C, find, b, u, p => p.OnPetEnchant(true)),
            data = box,
        };
        Assert.That(boxes.HandlePlainTag(1, PetEvolutionPage.BindPetTag), Is.True, "no: 1, nothing sent");
        Assert.That(r.Sent, Is.Empty);
        Assert.That(boxes.HandlePlainTag(0, PetEvolutionPage.BindPetTag), Is.True);
        Assert.That(r.Sent.Single(), Is.InstanceOf<PetEvolutionPointRequest>(), "yes: OnPetEnchant(1)");
        boxes.EvolutionBindPet = null;
        Assert.That(boxes.HandlePlainTag(0, PetEvolutionPage.BindPetTag), Is.False, "no local player: 0");
        boxes.data = null;
        Assert.That(boxes.HandlePlainTag(0, PetEvolutionPage.BindPetTag), Is.True, "no record: 1");
    }

    [Test, GameData]
    public void TheDebugButtonsFollowTheDebugModeAndSendTheChatCommand()
    {
        var r = new Rig();
        var page = r.Picked();
        Assert.That(r.Host.Get(r.Host.Child("m_debug", r.Enchant), "visible"), Is.EqualTo(false), "hidden outside the debug mode");
        r.Debug = true;
        r.C.NotifyPage(PetEvolutionPage.CardPicked);
        Assert.That(r.Host.Get(r.Host.Child("m_debug", r.Enchant), "visible"), Is.EqualTo(true));

        Assert.That(r.C.OnCallback("OnPetEnchantDebug", new object[] { 30 }), Is.True);
        Assert.That(r.Chats, Is.EqualTo(new[] { "/petevolutionpoint 7 30" }));
        Assert.That(page.State, Is.EqualTo(30));
        r.Items[PetUid].Record.PetEvolutionPoint = (int)r.Need;
        page.OnPetEnchantDebug(1);
        Assert.That(r.Chats, Has.Count.EqualTo(1), "the points reached: nothing");
        Assert.That(r.Sent, Is.Empty);
    }
}

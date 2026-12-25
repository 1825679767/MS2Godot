using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The highlight menu (UIHighlightGameMenu, uihighlightgamemenu.cpp) run by its movie: each alarm kind shows on the
/// client's check and clears when the check stops holding, the click of each button, the tooltip, the 1 s tick and the bottom
/// centre stacking with the recall notices (reads each data set).</summary>
[DataFixture]
public partial class HighlightGameMenuTests
{
    static readonly PerDataSet<PackSet> packsBySet = new();
    static readonly PerDataSet<MovieSource> srcBySet = new();
    static readonly PerDataSet<GameTables> tablesBySet = new();
    static readonly PerDataSet<GameMenuTable> menuTableBySet = new();
    static readonly PerDataSet<List<ItemData>> allItemsBySet = new();
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static GameTables tables { get => tablesBySet.Value; set => tablesBySet.Value = value; }
    static GameMenuTable menuTable { get => menuTableBySet.Value; set => menuTableBySet.Value = value; }
    static List<ItemData> allItems { get => allItemsBySet.Value; set => allItemsBySet.Value = value; }

    sealed class Rig
    {
        public HighlightGameMenuController C;
        public UiHost H;
        public Runtime RT;
        public Player P;
        public int? Level = 10;
        public bool Hide;
        public int StatLeft;
        public int Rank = 1;
        public int SkillLeft;
        public int SkillUsed;
        public int JobGroup;
        public readonly MailBook Mail = new(MailTexts.Empty()) { CharacterId = () => 7 };
        public readonly Dictionary<int, int> TabOf = new();
        public readonly int[] NextSlot = new int[ItemBook.Tabs];
        public ItemBook Book;
        public InventoryView View;
        public readonly List<EquipItem> Worn = new();
        public long Now = 1_700_000_000;
        public ulong Ms = 10_000;
        public bool InventoryClosed = true;
        public readonly List<int> Toggled = new();
        public readonly List<GameMenuDef> Actions = new();
        public readonly List<int> Tabs = new();
        public readonly List<string> Calls = new();
        public readonly List<Item> Used = new();
        public readonly List<int> SocketTabs = new();
        public int SetMenuCalls;
    }

    static void Data()
    {
        var d = DataSets.Dir();
        if (packs != null) return;
        packs = TestData.Packs(d);
        src = TestData.Movies(packs);
        tables = GameTables.Shared(packs, "en");
        var model = new UiModel(tables) { FeatureEnabledByName = f => LobbyFeatures.IsEnabled(packs, f) };
        menuTable = GameMenuTable.Load(packs, model.IsFeatureEnabled);
    }

    static List<ItemData> AllItems()
    {
        Data();
        return allItems ??= EmotionCastTests.ItemIds(packs).Distinct().Select(tables.Items.Get).Where(x => x != null).ToList();
    }

    static Rig New(bool load = true)
    {
        Data();
        var g = new Rig();
        g.Book = new ItemBook { TabOf = id => g.TabOf.TryGetValue(id, out var t) ? t : 7, BaseSlots = _ => 300 };
        g.View = new InventoryView(g.Book);
        Item Find(long uid) => g.View.FindByUid(uid) is { } e ? InventoryController.ToItem(e, tables.Items) : null;
        long FirstUid(int id)
        {
            for (int t = 0; t < ItemBook.Tabs; t++)
                for (int i = 0; i < g.View.Cells(t).Count; i++)
                    if (g.View.ItemAt(t, i) is { } e && e.Id == id) return e.Uid;
            return 0;
        }
        g.C = new HighlightGameMenuController
        {
            Level = () => g.Level,
            HideMenu = () => g.Hide,
            StatPointsLeft = () => g.StatLeft,
            JobRank = () => g.Rank,
            SkillPointsLeft = rank => rank == 1 ? g.SkillLeft : 0,
            UsedSkillPoints = rank => rank == 1 ? g.SkillUsed : 0,
            MailBox = () => g.Mail,
            Bag = () => g.View,
            WornGear = () => g.Worn,
            WornForCompare = item => WornEquipment.Of(new PcInfo { Equips = g.Worn }, tables.Items)?.ForCompare(item, tables.ItemModels, false),
            ItemUseError = _ => 0,
            JobGroup = () => g.JobGroup,
            ServerNow = () => g.Now,
            NowMs = () => g.Ms,
            FirstBagItemUid = FirstUid,
            FindItemByUid = Find,
            FindMenu = menuTable.FindByName,
            MenuAction = g.Actions.Add,
            ToggleDialog = g.Toggled.Add,
            InventoryClosed = () => g.InventoryClosed,
            InventorySelectTab = g.Tabs.Add,
            OpenInventory = () => { g.Calls.Add("open"); g.InventoryClosed = false; },
            UseItem = item => { g.Used.Add(item); return true; },
            SocketSystemSelectTab = g.SocketTabs.Add,
            CommonByKey = key => tables.Common(key) ?? "",
        };
        g.C.GameStart();
        g.Mail.Apply(new MailMessage.EndList(), false, g.Now);        // the list is the current character's
        if (load) Load(g);
        return g;
    }

    static void Load(Rig g)
    {
        var (rt, p) = src.Open(g.C.Movie, r => r.Budget = 20_000_000);
        p.StageW = 1920; p.StageH = 1080;
        g.RT = rt; g.P = p;
        g.H = new UiHost(p, g.C, new UiModel(tables));
        Assert.That(g.H.Load(), Is.True, g.C.Movie + " load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 5; i++) p.Tick();
    }

    /// <summary>The buttons the movie holds (its children by name, in child order).</summary>
    static List<string> Buttons(Rig g)
    {
        var h = g.H;
        int n = (int)Rt.ToNumber(h.Get(h.Entity, "numChildren"));
        var names = new List<string>();
        for (int i = 0; i < n; i++)
        {
            var name = Rt.ToString(h.Get(h.Invoke(h.Entity, "getChildAt", i), "name"));
            if (HighlightGameMenuController.Kinds.Contains(name)) names.Add(name);
        }
        return names;
    }

    static void Update(Rig g)
    {
        g.C.UpdateMenu();
        for (int i = 0; i < 3; i++) g.P.Tick();
        Assert.That(g.RT.Errors, Is.Empty, string.Join("; ", g.RT.Errors));
    }

    static void AssertShows(Rig g, string kind, string why)
    {
        Assert.That(g.C.Shows(kind), Is.True, why + ": the controller's row has " + kind);
        Assert.That(Buttons(g), Does.Contain(kind), why + ": the movie has the " + kind + " button");
        Assert.That(g.C.IsActive, Is.True, why + ": active");
    }

    static void AssertClear(Rig g, string kind, string why)
    {
        Assert.That(g.C.Shows(kind), Is.False, why + ": the controller's row has no " + kind);
        Assert.That(Buttons(g), Does.Not.Contain(kind), why + ": the movie has no " + kind + " button");
    }

    /// <summary>An item put into a bag tab (ItemBook's add, at the tab's next slot): the bag's record.</summary>
    static EquipItem Bagged(Rig g, ItemData d, int tab, long uid, long created, int rarity = 1, ItemSocket socket = null)
    {
        var rec = new EquipItem { Id = d.Id, Uid = uid, Rarity = rarity, Amount = 1, CreationTime = created, InventorySlot = (short)g.NextSlot[tab]++ };
        if (socket != null) rec.Socket = socket;
        Assert.That(InventoryController.ToItem(rec, tables.Items), Is.Not.Null, $"item {d.Id}");
        g.TabOf[d.Id] = tab;
        g.Book.Apply(new ItemMessage.Add(rec));
        Assert.That(g.View.FindByUid(uid), Is.SameAs(rec), $"item {d.Id} in tab {tab}");
        return rec;
    }

    [Test, GameData]
    public void TheMovieStartsEmptyAndTheDialogIsInactive()
    {
        var g = New();
        Assert.That(Buttons(g), Is.Empty, "no kind holds: no buttons");
        Assert.That(g.C.IsActive, Is.False);
        Assert.That(g.C.Count, Is.EqualTo(0));
        Assert.That(g.RT.Errors, Is.Empty);
    }

    [Test, GameData]
    public void StatPointsShowTheCharacterInfoButtonUntilSpent()
    {
        var g = New();
        g.StatLeft = 2;
        Update(g);
        AssertShows(g, "characterinfo", "2 stat points left");
        g.StatLeft = 0;
        Update(g);
        AssertClear(g, "characterinfo", "the points spent");
        Assert.That(g.C.IsActive, Is.False);
    }

    [Test, GameData]
    public void SkillPointsShowTheSkillBookButtonUnderTheRankOneCap()
    {
        var g = New();
        g.SkillLeft = 3;
        Update(g);
        AssertShows(g, "skillbook", "3 rank 1 points left at level 10, none used");
        g.SkillUsed = HighlightGameMenuController.AvailableSkillPoint(10);
        Update(g);
        AssertClear(g, "skillbook", "rank 1's used points reach calcAvailableSkillPoint(10)");
        g.SkillUsed = 0; g.SkillLeft = 0;
        Update(g);
        AssertClear(g, "skillbook", "no points left");
        g.SkillLeft = 1; g.Rank = 0;
        Update(g);
        AssertClear(g, "skillbook", "a job rank of 0 checks no rank");
    }

    [Test]
    public void TheScriptsAvailableSkillPointFormula()
    {
        Assert.That(HighlightGameMenuController.AvailableSkillPoint(1), Is.EqualTo(0));
        Assert.That(HighlightGameMenuController.AvailableSkillPoint(10), Is.EqualTo(3));
        // level 12: rows 1 and 2 give 1 + (6 - 4) = 3 each, row 3 round(1.5) = 2, row 4 on 0: 8 - 2
        Assert.That(HighlightGameMenuController.AvailableSkillPoint(12), Is.EqualTo(6));
        // every row held at 10: 15 * 10 - 2
        Assert.That(HighlightGameMenuController.AvailableSkillPoint(200), Is.EqualTo(148));
    }

    /// <summary>An equip item with data the menu can compare: a type 1 item whose model has a slot (not slot 0: GMS2 data
    /// has item 1 on it), for any job.</summary>
    static ItemData Equipment(Func<ItemData, bool> also = null) =>
        AllItems().FirstOrDefault(x => x is { Type: 1, HasSkinType: false } && x.RecommendJobs.Count == 0
            && tables.ItemModels.Get(x.ItemPreset) is { SlotTypes.Count: > 0, FirstSlotType: > 0 } && (also == null || also(x)));

    [Test, GameData]
    public void ANewBetterItemShowsTheInventoryButtonForTenMinutes()
    {
        var g = New();
        var d = Equipment();
        Assume.That(d, Is.Not.Null, "an equip item for any job");
        Bagged(g, d, 0, 11, g.Now - 30);
        Update(g);
        AssertShows(g, "inven", $"item {d.Id} made 30 s ago, nothing worn to compare");
        g.Now += 600;
        Update(g);
        AssertClear(g, "inven", "10 minutes after it was made");
    }

    [Test, GameData]
    public void ANewItemNoBetterThanTheWornOneShowsNothing()
    {
        var g = New();
        var d = Equipment();
        Assume.That(d, Is.Not.Null);
        int slot = tables.ItemModels.Get(d.ItemPreset).FirstSlotType;
        Assume.That(slot, Is.GreaterThan(0));
        g.Worn.Add(new EquipItem { Id = d.Id, Uid = 1, Slot = (EquipSlot)slot, Amount = 1, Rarity = 1 });
        Bagged(g, d, 0, 11, g.Now - 30);
        Update(g);
        AssertClear(g, "inven", "the same item is worn: the item level is not higher");
    }

    [Test, GameData]
    public void AnotherJobsItemShowsNothing()
    {
        var g = New();
        var d = AllItems().FirstOrDefault(x => x is { Type: 1 } && x.RecommendJobs.Count > 0 && !x.RecommendJobs.Contains(10));
        Assume.That(d, Is.Not.Null);
        g.JobGroup = 10;
        Bagged(g, d, 0, 11, g.Now - 30);
        Update(g);
        AssertClear(g, "inven", $"item {d.Id} recommends {string.Join(",", d.RecommendJobs)}, the job group is 10");
    }

    [Test, GameData]
    public void TheUnreadAlarmShowsTheMailButtonUntilTheListIsRead()
    {
        var g = New();
        g.Mail.Apply(new MailMessage.New(1, true, 1), false, g.Now);
        Update(g);
        AssertShows(g, "mail", "a new mail's unread alarm");
        // opening the mail list: the list resets the alarm, its mail is read
        g.Mail.Apply(new MailMessage.Listed(new[] { new MailInfo { Kind = 1, Id = 5, ReadTime = g.Now } }), true, g.Now);
        g.Mail.Apply(new MailMessage.EndList(), true, g.Now);
        Update(g);
        AssertClear(g, "mail", "the list opened");
    }

    [Test, GameData]
    public void AnUnreadSystemMailShowsTheMailButtonUntilRead()
    {
        var g = New();
        g.Mail.Apply(new MailMessage.Listed(new[] { new MailInfo { Kind = 100, Id = 5 } }), false, g.Now);
        g.Mail.Apply(new MailMessage.EndList(), false, g.Now);
        Update(g);
        AssertShows(g, "mail", "an unread kind 100 mail");
        g.Mail.Apply(new MailMessage.MarkedRead(5, g.Now), false, g.Now);
        Update(g);
        AssertClear(g, "mail", "the mail read");
        g.Mail.Apply(new MailMessage.Listed(new[] { new MailInfo { Kind = 1, Id = 6 } }), false, g.Now);
        Update(g);
        AssertClear(g, "mail", "an unread mail of kind 1 is not a kind 100-112 one");
    }

    [Test, GameData]
    public void AUsableGemShowsTheGemstoneButtonUntilTheSocketIsFilled()
    {
        // the load's update (OnLoadComplete) spends the game start's gem bit: the worn item and the gem are there before it
        var g = New(false);
        var gem = AllItems().FirstOrDefault(x => x.IsGemstone && tables.GemstoneUpgrades.Find(x.Id) is { } r && (r.Mask & 7) != 0);
        Assume.That(gem, Is.Not.Null, "a gemstone with an upgrade row for the equip parts");
        var d = Equipment();
        Assume.That(d, Is.Not.Null);
        int slot = tables.ItemModels.Get(d.ItemPreset).FirstSlotType;
        var socket = new ItemSocket { MaxSlot = 1 };
        socket.Gems.Add(new SocketGem());
        g.Worn.Add(new EquipItem { Id = d.Id, Uid = 1, Slot = (EquipSlot)slot, Amount = 1, Socket = socket });
        Bagged(g, gem, 6, 21, g.Now - 100000);
        Load(g);
        Update(g);
        AssertShows(g, "gemstone", $"gem {gem.Id} in the bag, an empty open socket on worn {d.Id}");
        Assert.That(g.C.SocketBit, Is.True, "the socket bit keeps the check going");
        Assert.That(g.C.GemBit, Is.False, "the gem bit is spent");
        socket.Gems[0].GemId = gem.Id;
        Update(g);
        AssertClear(g, "gemstone", "the socket filled");
        Assert.That(g.C.SocketBit, Is.False);
        // with both bits clear nothing is checked until an event sets the gem bit: emptying the socket alone shows nothing
        socket.Gems[0].GemId = 0;
        Update(g);
        AssertClear(g, "gemstone", "no gem or socket bit");
        g.C.OnItemAdded(gem);
        Update(g);
        AssertShows(g, "gemstone", "a gem put into the bag sets the gem bit");
    }

    [Test, GameData]
    public void TheGemBitEventsFollowTheClient()
    {
        var g = New();
        var gem = AllItems().First(x => x.IsGemstone);
        var other = Equipment();
        g.C.Bits.Gem = false;
        g.C.OnItemNotifiedNew(gem, 0);
        Assert.That(g.C.GemBit, Is.False, "a new item without a count");
        g.C.OnItemNotifiedNew(other, 1);
        Assert.That(g.C.GemBit, Is.False, "a new item that is no gem");
        g.C.OnItemNotifiedNew(gem, 1);
        Assert.That(g.C.GemBit, Is.True, "a new gem");
        var open = new ItemSocket(); open.Gems.Add(new SocketGem());
        g.C.Bits.Gem = false; g.C.Bits.Socket = false;
        g.C.OnOwnPutOff(open);
        Assert.That(g.C.GemBit, Is.False, "a put off needs the socket bit");
        g.C.OnOwnPutOn(open);
        Assert.That(g.C.GemBit, Is.True, "a put on item with an empty open socket");
        g.C.Bits.Gem = false; g.C.Bits.Socket = true;
        g.C.OnOwnPutOn(open);
        Assert.That(g.C.GemBit, Is.False, "a put on needs the socket bit clear");
        g.C.OnOwnPutOff(open);
        Assert.That(g.C.GemBit, Is.True, "a put off item with an empty open socket");
        g.C.GameStart();
        Assert.That((g.C.GemBit, g.C.SocketBit), Is.EqualTo((true, false)), "the game start");
    }

    [Test, GameData]
    public void AnEnchantTargetShowsTheEnchantScrollButtonOnlyInTheNaRegion()
    {
        var g = New();
        var scroll = HighlightGameMenuController.ScrollIds.Select(tables.Items.Get)
            .FirstOrDefault(x => x is { FunctionName: "EnchantScroll" } && tables.EnchantScrolls.Find(x.FunctionArgInt(0, 0)) != null);
        Assume.That(scroll, Is.Not.Null, "the data has one of the scroll items with its scroll row");
        var ench = tables.EnchantScrolls.Find(scroll.FunctionArgInt(0, 0));
        var target = AllItems().FirstOrDefault(x => x is { Type: 1 } && (ushort)x.LevelLimit >= 50 && ench.Slots.Contains((uint)x.EquipSubtype)
            && ench.Grade > 0 && tables.ItemOptions.CanEnchant(Item.Create(x, 3)));
        Assume.That(target, Is.Not.Null, $"an enchantable rarity 3 target of scroll {scroll.Id}");
        Bagged(g, scroll, 2, 31, g.Now - 100000);
        var it = Bagged(g, target, 0, 32, g.Now - 100000, 3);
        Update(g);
        AssertClear(g, "enchantscroll", "outside the NA region the check is not run");
        g.C.RegionNA = true;
        Update(g);
        AssertShows(g, "enchantscroll", $"scroll {scroll.Id} and target {target.Id}");
        Assert.That((g.C.ScrollItem, g.C.TargetItem), Is.EqualTo((31L, 32L)));
        it.Options = ItemOptions.ForGms2();
        it.Enchant.HistoryItemId = 11;
        Update(g);
        AssertClear(g, "enchantscroll", "a target its enchant damaged");
        it.Enchant.HistoryItemId = 0;
        Update(g);
        AssertShows(g, "enchantscroll", "the target whole again");
        it.Enchant.Level = ench.Grade;
        Update(g);
        AssertClear(g, "enchantscroll", "the target at the scroll's grade");
        Assert.That((g.C.ScrollItem, g.C.TargetItem), Is.EqualTo((0L, 0L)));
    }

    [Test, GameData]
    public void TheOptionAndTheUsingLevelHideTheMenu()
    {
        var g = New();
        g.StatLeft = 1;
        g.Hide = true;
        Update(g);
        AssertClear(g, "characterinfo", "the hide option");
        Assert.That(g.C.IsActive, Is.False);
        g.Hide = false;
        Update(g);
        AssertShows(g, "characterinfo", "the option off");
        g.C.UsingLevel = 20;
        g.StatLeft = 0;
        Update(g);
        AssertShows(g, "characterinfo", "below the using level the menu is left as it was");
        Assert.That(HighlightGameMenuController.UsingLevelConstant, Is.EqualTo("HighlightMenuUsingLevel"));
    }

    [Test, GameData]
    public void TheButtonsFollowTheMovieOrder()
    {
        var g = New();
        g.StatLeft = 1; g.SkillLeft = 1;
        g.Mail.Apply(new MailMessage.New(1, true, 1), false, g.Now);
        Update(g);
        var names = Buttons(g);
        Assert.That(names, Is.EquivalentTo(new[] { "characterinfo", "skillbook", "mail" }));
        Assert.That(g.C.Count, Is.EqualTo(3));
        // alignMenu: x = -53 * n / 2 + index * 53 in m_menus order
        double X(string n) => Rt.ToNumber(g.H.Get(g.H.Invoke(g.H.Entity, "getChildByName", n), "x"));
        Assert.That(X("characterinfo"), Is.EqualTo(-79.5));
        Assert.That(X("skillbook"), Is.EqualTo(-26.5));
        Assert.That(X("mail"), Is.EqualTo(26.5));
    }

    [Test, GameData]
    public void AClickOnAButtonRunsItsGameMenuEntry()
    {
        var g = New();
        g.StatLeft = 1; g.SkillLeft = 1;
        g.Mail.Apply(new MailMessage.New(1, true, 1), false, g.Now);
        var d = Equipment();
        Bagged(g, d, 0, 11, g.Now);
        Update(g);
        foreach (var kind in new[] { "characterinfo", "skillbook", "inven", "mail" })
        {
            var def = menuTable.FindByName(kind);
            Assert.That(def, Is.Not.Null, kind + " is a game menu entry");
            g.Toggled.Clear(); g.Actions.Clear(); g.Tabs.Clear();
            // the movie's button: HighlightGameMenubutton.onClickButton calls the dialog with its layer name
            var button = g.H.Invoke(g.H.Invoke(g.H.Entity, "getChildByName", kind), "getChildByName", "m_button");
            var b = ((AsDisplayObject)button).GetBounds(null);
            g.P.Click(b.X + b.W / 2, b.Y + b.H / 2);
            for (int i = 0; i < 3; i++) g.P.Tick();
            if (def.Action != null) Assert.That(g.Actions, Is.EqualTo(new[] { def }), kind);
            else Assert.That(g.Toggled, Is.EqualTo(new[] { def.UiId }), kind + " toggles its dialog");
            Assert.That(g.Tabs, Is.EqualTo(def.UiId == 0x4e2d ? new[] { 0 } : Array.Empty<int>()), kind + ": the closed inventory is set to tab 0");
        }
        Assert.That(g.C.Click("nosuchmenu"), Is.False);
    }

    [Test, GameData]
    public void TheEnchantScrollClickUsesTheKeptScrollAndTheGemstoneClickTheSocketTab()
    {
        var g = New();
        var scroll = Bagged(g, Equipment(), 2, 31, g.Now);
        typeof(HighlightGameMenuController).GetField("scrollItem", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .SetValue(g.C, 31L);
        Assert.That(g.C.Click("enchantscroll"), Is.True);
        Assert.That(g.Used.Select(i => i.Uid), Is.EqualTo(new[] { 31L }), "the kept scroll's item");
        Assert.That(g.Tabs, Is.EqualTo(new[] { 0 }));
        Assert.That(g.Calls, Is.EqualTo(new[] { "open" }));
        Assert.That(g.C.Click("gemstone"), Is.True);
        Assert.That(g.SocketTabs, Is.EqualTo(new[] { 1 }));
    }

    [Test, GameData]
    public void TheTooltipIsTheKindsCommonString()
    {
        var g = New();
        foreach (var kind in HighlightGameMenuController.Kinds)
        {
            var t = g.C.GetTooltip(new object[] { kind });
            if (string.IsNullOrEmpty(tables.Common(HighlightGameMenuController.TooltipKey(kind))))
            {
                Assert.That(t, Is.Null, kind + ": no text, no tooltip");
                continue;
            }
            Assert.That(t, Is.Not.Null, kind);
            Assert.That((t["onDelay"], t["offDelay"]), Is.EqualTo((0, 0)), kind);
            Assert.That(HighlightGameMenuController.TooltipKey(kind), Is.EqualTo("s_highlightgamemenu_" + kind));
        }
    }

    [Test, GameData]
    public void TheTickRunsOnceASecondAndASameRowIsNotSentAgain()
    {
        var g = New();
        g.StatLeft = 1;
        g.C.Update();
        Assert.That(g.C.Shows("characterinfo"), Is.False, "the first tick only starts the clock");
        g.Ms += 999;
        g.C.Update();
        Assert.That(g.C.Shows("characterinfo"), Is.False, "under a second");
        g.Ms += 1;
        g.C.Update();
        Assert.That(g.C.Shows("characterinfo"), Is.True, "a second");
        // the same row: the movie is not called again (its child objects stay the same)
        var before = g.H.Invoke(g.H.Entity, "getChildByName", "characterinfo");
        // alloc-window: a report of 10 ticks (no limit on the bytes)
        long alloc = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 10; i++) { g.Ms += 1000; g.C.Update(); }
        alloc = GC.GetAllocatedBytesForCurrentThread() - alloc;
        Assert.That(g.H.Invoke(g.H.Entity, "getChildByName", "characterinfo"), Is.SameAs(before));
        TestContext.WriteLine($"10 ticks with an unchanged row: {alloc} bytes");
    }

    [Test, GameData]
    public void AnActiveMenuRaisesTheRecallNotices()
    {
        var g = New();
        var align = new BottomCenterAlignManager { Menu = g.C };
        var recall = new RecallScrollNotifyController { AlignManager = align };
        align.Recall = recall;
        g.C.AlignManager = align;
        typeof(RecallScrollNotifyController).GetMethod("SetActive", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .Invoke(recall, new object[] { true });
        Assert.That(recall.Offset, Is.EqualTo(0), "no menu");
        g.StatLeft = 1;
        Update(g);
        Assert.That(recall.Offset, Is.EqualTo(-60), "an active menu: the recall dialog 60 px up");
        g.StatLeft = 0;
        Update(g);
        Assert.That(recall.Offset, Is.EqualTo(0), "the menu cleared");
    }

    [Test, GameData]
    public void NothingWithoutThePlayer()
    {
        var g = New();
        g.Level = null;
        g.StatLeft = 1;
        Update(g);
        Assert.That(Buttons(g), Is.Empty);
    }

    /// <summary>
    /// The 1 s tick over a full bag and worn set that do not change (GitHub issue #47): the client's checks read the items the
    /// bag already holds (GetItemsInCategory hands over its CItems), so the tick allocates nothing. The checks still answer:
    /// the usable gem shows, the old items and the targets at their scroll's grade do not.
    /// </summary>
    [Test, GameData]
    public void TheTickOverAnUnchangedBagAllocatesNothing()
    {
        var g = New(false);
        var s = HighlightTickScenario.Build(tables, AllItems(), g.Now);
        Assume.That(s, Is.Not.Null, "the data has an enchant scroll and a usable gem");
        g.Book = s.Book; g.View = s.View;
        g.Worn.AddRange(s.Worn);
        g.C.RegionNA = true;
        Load(g);
        g.C.Bits.Socket = true;
        for (int i = 0; i < 5; i++) g.C.UpdateMenu();                  // warm-up: JIT and the item data files
        const int ticks = 100;
        long perTick = Alloc.Least(() => { for (int i = 0; i < ticks; i++) g.C.UpdateMenu(); }) / ticks;
        TestContext.Out.WriteLine($"highlight tick: {perTick} B/tick over {s.Bag0} tab 0, {s.Tab6} tab 6 and {s.Worn.Count} worn items");
        Assert.That((g.C.Shows("gemstone"), g.C.Shows("inven"), g.C.Shows("enchantscroll")), Is.EqualTo((true, false, false)));
        Assert.That(perTick, Is.LessThanOrEqualTo(16), "bytes per tick with nothing changed");
    }

    /// <summary>NotifyGameStart runs on every game start: the bits are kept across field scenes of one start, and a new start
    /// gets new bits even for the same character (a logout and login).</summary>
    [Test]
    public void TheGemBitsAreNewOnEachGameStartAndKeptWithinOne()
    {
        var byStart = new GemBitsByGameStart();
        var first = byStart.For(1, out bool fresh);
        Assert.That(fresh, Is.True, "the first start");
        first.Socket = true;
        Assert.That(byStart.For(1, out fresh), Is.SameAs(first), "a field scene of the same start keeps the bits");
        Assert.That(fresh, Is.False);
        var second = byStart.For(2, out fresh);
        Assert.That(fresh, Is.True, "a re-login of the same character is a new start");
        Assert.That(second, Is.Not.SameAs(first));
        Assert.That((second.Gem, second.Socket), Is.EqualTo((false, false)));
        Assert.That(new GemBitsByGameStart().For(0, out fresh), Is.Not.Null);
        Assert.That(fresh, Is.True, "no start counted yet (an offline entry) still makes the bits once");
    }

    /// <summary>On a phone the main panel's message line (a quest's progress) stands over this row; without the lift the icons cover it.</summary>
    [Test]
    [GameData]
    public void ThePhonesMessageLineStandsOverTheRow()
    {
        var g = New();
        g.StatLeft = 3; g.SkillLeft = 3;
        Update(g);
        Assert.That(Buttons(g), Is.Not.Empty);
        var row = ((AsDisplayObject)g.H.Entity).GetBounds(null);
        var align = new BottomCenterAlignManager { Menu = g.C };

        var c = new MainPlayerInfoController();
        var h = HudTests.Load(c, HudTests.Model());
        RectD Line()
        {
            c.AppendMessage("Defeat monsters in the field (1/15)", "quest");
            for (int i = 0; i < 120; i++) h.Player.Tick();       // it grows into its place
            // the field is a box of several lines; the text in it is one line at its top
            var field = (AsTextField)h.Child("textField", h.Child("step1", h.Child("m_message")));
            var box = field.GetBounds(null);
            return new RectD(box.X, box.Y, box.W, box.H * field.textHeight / field.height);
        }
        var home = Line();
        Assert.That(home.Y < row.Y + row.H && home.Y + home.H > row.Y, Is.True, $"at home the line {home} runs through the row {row}");
        c.MessageLift = align.Height;
        var lifted = Line();
        Assert.That(lifted.Y + lifted.H, Is.LessThanOrEqualTo(row.Y), $"the line {lifted} over the row {row}");
        Assert.That(home.Y - lifted.Y, Is.EqualTo(BottomCenterAlignManager.Step).Within(.01));
        // the row is empty again: the line goes home
        g.StatLeft = 0; g.SkillLeft = 0;
        Update(g);
        c.MessageLift = align.Height;
        Assert.That(Line().Y, Is.EqualTo(home.Y).Within(.01));
    }
}

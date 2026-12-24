using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>UIRewardNotify (uirewardnotify.cpp, UI id 0x4e5d) run by its own movie (needs MS2_DATA).</summary>
[DataFixture]
public class RewardNotifyTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();

    static PackSet Packs()
    {
        if (packs == null)
        {
            var d = DataSets.Dir();
            packs = TestData.Packs(d);
            src = TestData.Movies(packs);
        }
        return packs;
    }

    static (UiHost Host, RewardNotifyController C, Player P) Load(int subScene = 0, bool? bookOpenBeforeLoad = null)
    {
        var model = new UiModel(GameTables.Shared(Packs(), "en")) { HasLocalPlayer = true };
        var c = new RewardNotifyController { SubSceneId = () => subScene };
        if (bookOpenBeforeLoad is bool b) c.NotifySkillBookDialog(b);
        var (rt, p) = src.Open(c.Movie, r => r.Budget = 20_000_000);
        p.StageW = 1280; p.StageH = 720;
        p.Translate = k => k;
        var h = new UiHost(p, c, model);
        Assert.That(h.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 30; i++) p.Tick();
        return (h, c, p);
    }

    static string NotifyType(UiHost h)
    {
        var n = h.Get(h.Entity, "m_notify");
        return n == null ? null : Rt.ToString(h.Invoke(n, "getType"));
    }

    [Test]
    [GameData]
    public void MeratNoticeReachesTheMovieAsAMeratToast()
    {
        var (h, c, p) = Load();
        c.ShowMeratNotice(1500);
        for (int i = 0; i < 5; i++) p.Tick();
        Assert.That(c.Pending, Is.EqualTo(0));
        Assert.That(NotifyType(h), Is.EqualTo("merat"));
    }

    [Test]
    [GameData]
    public void RedMeratNoticeIsTheMeratRedToast()
    {
        var (h, c, p) = Load();
        c.ShowMeratRedNotice(20);
        for (int i = 0; i < 5; i++) p.Tick();
        Assert.That(NotifyType(h), Is.EqualTo("merat_red"));
    }

    [Test]
    [GameData]
    public void BlockedOrHeldSubSceneKeepsTheToastQueuedUntilItClears()
    {
        var (h, c, p) = Load();
        c.Block = true;
        c.ShowMeratNotice(5);
        Assert.That(c.Pending, Is.EqualTo(1));
        c.Update();
        Assert.That(c.Pending, Is.EqualTo(1), "still blocked");
        c.Block = false;
        c.Update();
        for (int i = 0; i < 5; i++) p.Tick();
        Assert.That(c.Pending, Is.EqualTo(0));
        Assert.That(NotifyType(h), Is.EqualTo("merat"));

        var (_, c2, _) = Load(RewardNotifyController.HeldSubScene);
        c2.ShowMeratNotice(5);
        Assert.That(c2.Pending, Is.EqualTo(1), "sub scene 0x6200031 holds it");
    }

    [Test]
    [GameData]
    public void AchieveRewardPlaysTheTrophySoundAndSkillLevelUpOpensTheDialog()
    {
        var (_, c, _) = Load();
        var sounds = new List<string>(); var opened = new List<int>();
        c.Sound = sounds.Add; c.OpenDialog += opened.Add;
        c.OnCallback("onReward", new object[] { "merat" });
        Assert.That(sounds, Is.Empty);
        c.OnCallback("onReward", new object[] { "achieve" });
        Assert.That(sounds, Is.EqualTo(new[] { "system_Trophy_Hero" }));
        c.OnCallback("onSkillLevelUp", Array.Empty<object>());
        Assert.That(opened, Is.EqualTo(new[] { 0x4f2d }));
    }

    /// <summary>The movie's own skill point button (m_notify.m_levelUp, uirewardnotify.cpp:239 "onSkillLevelUp") opens the skill book when clicked.</summary>
    [Test]
    [GameData]
    public void ClickingTheSkillPointButtonOpensTheSkillBook()
    {
        var (h, c, p) = Load();
        var opened = new List<int>();
        c.OpenDialog += opened.Add;
        c.ShowSkillLevelUp();
        for (int i = 0; i < 10; i++) p.Tick();
        Assert.That(NotifyType(h), Is.EqualTo("skillLevelUp"));
        var button = h.Get(h.Get(h.Entity, "m_notify"), "m_levelUp");
        Assert.That(Rt.IsNullish(button), Is.False, "the movie has the skill point button");
        Assert.That(opened, Is.Empty, "nothing opens before the click");
        h.Invoke(button, "dispatchEvent", h.RT.Construct(h.RT.GetClass("scaleform.clik.events.ButtonEvent"), new object[] { "buttonClick" }));
        h.Invoke(button, "dispatchEvent", h.RT.Construct(h.RT.GetClass("flash.events.MouseEvent"), new object[] { "click" }));
        for (int i = 0; i < 3; i++) p.Tick();
        Assert.That(opened, Is.EqualTo(new[] { 0x4f2d }));
        Assert.That(h.RT.Errors, Is.Empty);
    }

    [Test]
    [GameData]
    public void ToastStringsAndIconKeysResolveInTheData()
    {
        var t = GameTables.Shared(Packs(), "en");
        foreach (int id in new[] { 0x681, 0x683, 0x687, 0x689, 0x68c, 0x68d, 0x68e, 0x68f, 0x804, 0x85b, 0xbd8, 0xbd9 })
            Assert.That(t.Common(id), Is.Not.Empty, "string 0x" + id.ToString("x"));
        foreach (var k in new[] { "s_system_achieve_reward_reverse_coin", "s_system_achieve_reward_star_point", "s_reward_notify_skill_point", "s_reward_notify_stat_point" })
            Assert.That(t.Common(k), Is.Not.Empty, k);
        foreach (var k in new[] { "meso_icon_path", "title_icon_path", "honor_token_icon_path", "karma_token_icon_path", "skill_point_icon_path", "stat_point_icon_path" })
            Assert.That(t.CommonResource(k), Is.Not.Empty, k);
    }

    [Test]
    [GameData]
    public void ExpMoneyAndStampToastsReachTheMovieWithTheirTypes()
    {
        var (h, c, p) = Load();
        c.ShowExp(1200, 0);
        for (int i = 0; i < 5; i++) p.Tick();
        Assert.That(NotifyType(h), Is.EqualTo("exp"));
        c.RewardComplete();
        for (int i = 0; i < 40; i++) p.Tick();
        c.ShowStamp("m", 1, "tag");
        for (int i = 0; i < 5; i++) p.Tick();
        Assert.That(NotifyType(h), Is.EqualTo("stamp"));
    }

    [Test]
    [GameData]
    public void SkillLevelUpAndFishingToastsAreQueuedByType()
    {
        var (h, c, p) = Load();
        c.OriginalToasts = true;        // the movie's own queue takes the second toast
        c.ShowSkillLevelUp();
        for (int i = 0; i < 5; i++) p.Tick();
        Assert.That(NotifyType(h), Is.EqualTo("skillLevelUp"));
        c.ShowFishingSuccess(1, "Carp", "icon.png", 30, 3, 1);
        Assert.That(c.Pending, Is.EqualTo(0));
    }

    [Test]
    [GameData]
    public void ChangedTokenMoneyIsIgnoredWithoutACountAndForUnknownKinds()
    {
        var (h, c, p) = Load();
        c.Block = true;
        c.NotifyChangedTokenMoney(3, 0);
        c.NotifyChangedTokenMoney(7, 5);
        Assert.That(c.Pending, Is.EqualTo(0));
        foreach (int kind in new[] { 3, 4, 5, 6, 9, 10, 11, 12, 13 }) c.NotifyChangedTokenMoney(kind, 12);
        Assert.That(c.Pending, Is.EqualTo(9));
    }

    [Test]
    [GameData]
    public void SkillBookOpenedBeforeTheMovieLoadsReachesItOnLoad()
    {
        // the HUD builds this movie on the first toast, so the book can be open first (OnLoadInit, uiskillbookautodistributedialog.cpp:538):
        // the HUD hands its kept state to the new controller, which sends it when the movie loads
        var (h, _, _) = Load(bookOpenBeforeLoad: true);
        Assert.That(Rt.ToBoolean(h.Get(h.Entity, "m_openSkillBook")), Is.True);
        var (h2, _, _) = Load(bookOpenBeforeLoad: false);
        Assert.That(Rt.ToBoolean(h2.Get(h2.Entity, "m_openSkillBook")), Is.False);
    }

    [Test]
    [GameData]
    public void IdleUpdateDoesNotLookAtTheHoldConditions()
    {
        var (_, c, _) = Load();      // loaded, so Held reaches the sub scene lookup
        int asked = 0;
        c.SubSceneId = () => { asked++; return 0; };
        c.Update();
        Assert.That(asked, Is.EqualTo(0));
    }

    [Test]
    [GameData]
    public void SkillBookDialogCallDoesNotThrowBeforeAndAfterLoad()
    {
        var (_, c, _) = Load();
        Assert.DoesNotThrow(() => c.NotifySkillBookDialog(true));
        Assert.DoesNotThrow(() => new RewardNotifyController().NotifySkillBookDialog(false));
    }

    [Test]
    [GameData]
    public void MeratMessageIsTheRawNumberWithoutSeparators()
    {
        var (_, c, _) = Load();
        string msg = c.MeratMessage(1234567);
        Assert.That(msg, Does.Contain("1234567"));
        Assert.That(msg, Does.Not.Contain("1,234,567"));
    }

    [Test]
    [GameData]
    public void LearnEmotionToastsOnlyAnEmotionSkill()
    {
        var (_, c, _) = Load();
        c.Skill = id => id switch
        {
            7 => new Ms2.Ui.Skills.SkillData { Id = 7, MainType = 14, Icon = "emote.png" },
            8 => new Ms2.Ui.Skills.SkillData { Id = 8, MainType = 3, Icon = "other.png" },
            _ => null,
        };
        c.Block = true;
        c.OnLearnEmotion(0);
        c.OnLearnEmotion(8);
        Assert.That(c.Pending, Is.EqualTo(0));
        c.OnLearnEmotion(7);
        Assert.That(c.Pending, Is.EqualTo(1));
    }

    [Test]
    [GameData]
    public void ItemRewardNeedsTheItemData()
    {
        var (_, c, _) = Load();
        c.ItemOf = id => id == 5 ? new Ms2.Ui.Items.ItemData { Id = 5 } : null;
        c.Block = true;
        c.ShowItemReward(4, 2);
        Assert.That(c.Pending, Is.EqualTo(0), "FUN_141abf6e0: no item data, no toast");
        c.ShowItemReward(5, 2);
        Assert.That(c.Pending, Is.EqualTo(1));
    }

    /// <summary>uirewardnotify.cpp:345, :383 of the global client: a survival item (category 14) has no toast on a survival field.</summary>
    [Test]
    [GameData]
    public void ASurvivalItemHasNoToastOnASurvivalField()
    {
        var (_, c, _) = Load();
        bool survival = true;
        c.SurvivalField = () => survival;
        c.ItemOf = id => new Ms2.Ui.Items.ItemData { Id = id, Survival = id == 5 ? 1 : 0 };
        c.Block = true;
        c.ShowItemReward(5, 2);
        c.ShowPickedItem(5, 2);
        c.ShowPickedItem(5, 2, "Own", "x.png");
        Assert.That(c.Pending, Is.Zero);
        c.ShowItemReward(6, 2);
        c.ShowPickedItem(6, 2, "Own", "x.png");
        Assert.That(c.Pending, Is.EqualTo(2), "every other item keeps its toast");
        survival = false;
        c.ShowItemReward(5, 2);
        c.ShowPickedItem(5, 2, "Own", "x.png");
        Assert.That(c.Pending, Is.EqualTo(4), "and so does the survival item on another field");
    }

    [Test]
    [GameData]
    public void ExplorationRoundRewardToastsOnlyItemRounds()
    {
        // OnQuest mode 0x1a (questmanager_2.cpp:1112-1123): the round of m_group from CFieldMissionTable; type 1 shows the
        // item toast FUN_141abf6e0(id, rank); stat / skill point rounds and a round without a row show nothing
        var (_, c, _) = Load();
        var asked = new List<int>();
        c.ItemOf = id => { asked.Add(id); return new Ms2.Ui.Items.ItemData { Id = id }; };
        var table = Ms2.Ui.WorldMap.FieldMissionTable.Parse(System.Xml.Linq.XDocument.Parse(@"<ms2>
            <round mission=""10"" type=""item"" value=""20000001,3,1"" />
            <round mission=""20"" type=""statpoint"" value=""1"" />
            <round mission=""30"" type=""skillpoint"" value=""1"" /></ms2>"));
        c.Block = true;
        c.ShowFieldMissionReward(table.GetReward(20));
        c.ShowFieldMissionReward(table.GetReward(30));
        c.ShowFieldMissionReward(table.GetReward(40));
        Assert.That(c.Pending, Is.Zero);
        Assert.That(asked, Is.Empty);
        c.ShowFieldMissionReward(table.GetReward(10));
        Assert.That(c.Pending, Is.EqualTo(1));
        Assert.That(asked, Is.EqualTo(new[] { 20000001 }));
    }

    [Test]
    [GameData]
    public void AnAddedStickerPackGivesTheIconNoticeWithItsItemName()
    {
        // CChatEmoticonCli::FUN_140a39360 (chatemoticoncli.cpp:221-239), ChatStamp mode 2: the item's data or nothing; the
        // notice text s_msg_chat_emoticon_add_notify_message with the item's name, an icon notice with effect 1
        var (h, c, _) = Load();
        var t = h.Model.Tables;
        int itemId = EmotionCastTests.ItemIds(Packs()).FirstOrDefault(id => t.Items.Get(id)?.FunctionName == "ChatEmoticonAdd");
        if (itemId == 0) Assert.Inconclusive("no ChatEmoticonAdd item in this data");
        c.Block = true;
        Assert.That(t.Items.Get(999999999), Is.Null);
        Assert.That(c.OnChatEmoticonAdded(999999999), Is.Null, "no item data: the assert's return, no notice");
        Assert.That(c.Pending, Is.Zero);
        string msg = c.OnChatEmoticonAdded(itemId);
        Assert.That(t.Common("s_msg_chat_emoticon_add_notify_message"), Is.Not.Empty);
        Assert.That(msg, Is.EqualTo(t.ReservedWords.ReplaceValueWords(
            Ms2.Quest.ClientFormat.Format(t.Common("s_msg_chat_emoticon_add_notify_message"), t.ItemName(itemId)), h.Model.Player?.Name)));
        Assert.That(msg, Does.Contain(t.ItemName(itemId)));
        Assert.That(c.Pending, Is.EqualTo(1));
        c.Block = false;
        c.Update();
        Assert.That(c.Pending, Is.Zero);
        Assert.That(NotifyType(h), Is.EqualTo("icon"));
    }

    [Test]
    [GameData]
    public void APickedUpSpecialIdHasNoToast()
    {
        var (_, c, _) = Load();
        c.ItemOf = id => new Ms2.Ui.Items.ItemData { Id = id };
        c.Block = true;
        c.ShowPickedItem(90000010, 1);
        Assert.That(c.Pending, Is.EqualTo(0), "FUN_141abfa10: the EP ball (FUN_14053f900) returns");
        c.ShowPickedItem(20000001, 1);
        Assert.That(c.Pending, Is.EqualTo(1));
    }

    /// <summary>OnMastery modes 1 and 2: every item of the list is FUN_141abf6e0(id, amount) in the toast queue, the amount in the
    /// grade's place; an item the data does not know shows nothing.</summary>
    [Test]
    [GameData]
    public void AMasteryRewardListQueuesOneToastPerKnownItem()
    {
        var (h, c, _) = Load();
        var model = new UiModel(GameTables.Shared(Packs(), "en"));
        int id = Enumerable.Range(20000000, 1000000).First(i => model.Tables.Items.Get(i) is { IconPath.Length: > 0 } && !string.IsNullOrEmpty(model.Tables.ItemName(i)));
        c.ItemOf = i => i == id ? model.Tables.Items.Get(i) : null;
        c.Block = true;
        c.ShowMasteryItems(new[] { (id, 3), (id + 1, 1), (id, 1) });
        Assert.That(c.Pending, Is.EqualTo(2), "the unknown item has no toast");
        Assert.That(Rt.ToInt32(h.Get(c.PendingReward(0), "grade")), Is.EqualTo(3), "the amount is the grade argument");
    }

    /// <summary>FUN_141abfa10 puts CItem::FUN_140527b10 in the msg: the dropped item's own name (a UGC look's name, a music title,
    /// a pet's name), not the table name; no name given keeps the table name.</summary>
    [Test]
    [GameData]
    public void APickedItemToastCarriesTheItemsOwnName()
    {
        var (h, c, _) = Load();
        var model = new UiModel(GameTables.Shared(Packs(), "en"));
        int id = Enumerable.Range(20000000, 1000000).First(i => model.Tables.Items.Get(i) is { IconPath.Length: > 0 } && !string.IsNullOrEmpty(model.Tables.ItemName(i)));
        c.ItemOf = i => model.Tables.Items.Get(i);
        c.Block = true;
        c.ShowPickedItem(id, 2, "My Pet Rock");
        c.ShowPickedItem(id, 2);
        Assert.That(c.Pending, Is.EqualTo(2));
        Assert.That(Rt.ToString(h.Get(c.PendingReward(0), "msg")), Does.Contain("My Pet Rock"));
        Assert.That(Rt.ToString(h.Get(c.PendingReward(1), "msg")), Does.Contain(model.Tables.ItemName(id)));
    }

    /// <summary>The list this covers: every pet of the pet table whose item has item data (the pets' own items, KMS and GMS2 alike):
    /// FUN_140527b10 wraps the pet's name in the pet word (0xcd5 / 0xcd6) and a named pet shows its own name; CItem::GetIconPath
    /// is the data icon. The counts print for the report.</summary>
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    [GameData]
    public void EveryPetItemsPickedToastCarriesTheFormattedNameAndTheDataIcon(string variable)
    {
        var tables = GameTables.Shared(Packs(), "en");
        int pets = 0, wrapped = 0, named = 0;
        var wrong = new List<string>();
        foreach (uint petId in tables.Pets.Ids)
        {
            var pet = tables.Pets.Find(petId);
            if (tables.Items.Get((int)pet.GetItemId()) is not { IsPetItem: true } d) continue;
            pets++;
            var plain = RewardNotifyController.PickedItemLook(new Ms2.Net.Packets.EquipItem { Id = d.Id, Uid = 1, Rarity = 1, Amount = 1 }, tables);
            var named1 = RewardNotifyController.PickedItemLook(new Ms2.Net.Packets.EquipItem { Id = d.Id, Uid = 2, Rarity = 1, Amount = 1, PetName = "Bibi" }, tables);
            if (plain is not { } p1 || named1 is not { } p2) { wrong.Add($"{d.Id}: no look"); continue; }
            if (p1.Name != tables.ItemName(d.Id)) wrapped++;
            if (p2.Name.Contains("Bibi", StringComparison.Ordinal)) named++; else wrong.Add($"{d.Id}: the pet's own name is missing: {p2.Name}");
            if (p1.Icon != d.IconPath || p2.Icon != d.IconPath) wrong.Add($"{d.Id}: icon {p1.Icon} / {p2.Icon} is not the data icon {d.IconPath}");
        }
        TestContext.WriteLine($"{variable}: pet items {pets}, with the pet word {wrapped}, with the pet's own name {named}");
        Assert.That(pets, Is.GreaterThan(0), "the pet table's items are read");
        Assert.That(wrapped, Is.GreaterThan(0), "FUN_140527b10: the pet word wraps a pet item's name");
        Assert.That(wrong, Is.Empty);
    }

    /// <summary>The toast's icon is CItem::GetIconPath (item.cpp:2319): a UGC look whose m_n30 is set shows its own design icon (a
    /// downloaded file under Custom/Download/Icon, or the data icon for the uid 1 look), a pet skin gem shows its pet's item icon,
    /// else the data icon; the name is the look's own item name, never the table's.</summary>
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    [GameData]
    public void AUgcAndAPetGemPickedToastCarryTheirOwnNameAndIcon(string variable)
    {
        var tables = GameTables.Shared(Packs(), "en");
        var model = new UiModel(tables);
        int plainId = Enumerable.Range(20000000, 1000000).First(i => tables.Items.Get(i) is { IconPath.Length: > 0, IsPetItem: false, IsScoreItem: false, IsGemItem: false } && !string.IsNullOrEmpty(tables.ItemName(i)));
        var plainData = tables.Items.Get(plainId);
        var look = new Ms2.Net.Packets.UgcLook { Uid = 5, Flag30 = 1, Url = "item/ms2/01/11400607/48.m2u", ItemName = "My Own Chair" };
        var ugc = new Ms2.Net.Packets.EquipItem { Id = plainId, Uid = 3, Rarity = 2, Amount = 1, HasUgc = true, Ugc = look };
        var got = RewardNotifyController.PickedItemLook(ugc, tables);
        Assert.That(got, Is.Not.Null);
        Assert.That(got.Value.Name, Is.EqualTo("My Own Chair"));
        Assert.That(got.Value.Icon, Is.EqualTo(UgcProductIcons.LocalPath(look)).And.StartWith("./Custom/Download/Icon"));
        Assert.That(got.Value.Icon, Is.Not.EqualTo(plainData.IconPath), "the design's icon, not the template's");

        var uidOne = new Ms2.Net.Packets.EquipItem { Id = plainId, Uid = 4, Rarity = 2, Amount = 1, HasUgc = true, Ugc = new Ms2.Net.Packets.UgcLook { Uid = 1, Flag30 = 1, Url = look.Url, ItemName = "x" } };
        Assert.That(RewardNotifyController.PickedItemLook(uidOne, tables)!.Value.Icon, Is.EqualTo(plainData.IconPath), "CUgcItemLook::FUN_1408934f0: uid 1 keeps the data icon");

        // a pet skin gem (type 11) shows its pet's item icon
        uint petId = tables.Pets.Ids.First(i => tables.Items.Get((int)tables.Pets.Find(i).GetItemId()) is { IconPath.Length: > 0 });
        var petItem = tables.Items.Get((int)tables.Pets.Find(petId).GetItemId());
        var gem = new Ms2.Net.Packets.EquipItem { Id = plainId, Uid = 6, Rarity = 1, Amount = 1, GemType = 11, GemPetId = (int)petId };
        Assert.That(RewardNotifyController.PickedItemLook(gem, tables)!.Value.Icon, Is.EqualTo(petItem.IconPath));

        Assert.That(RewardNotifyController.PickedItemLook(null, tables), Is.Null);
        Assert.That(RewardNotifyController.PickedItemLook(new Ms2.Net.Packets.EquipItem { Id = -5 }, tables), Is.Null, "no item data, no look");
    }

    [Test]
    [GameData]
    public void APickedItemToastShowsTheGivenIcon()
    {
        var (h, c, _) = Load();
        var model = new UiModel(GameTables.Shared(Packs(), "en"));
        int id = Enumerable.Range(20000000, 1000000).First(i => model.Tables.Items.Get(i) is { IconPath.Length: > 0 } && !string.IsNullOrEmpty(model.Tables.ItemName(i)));
        c.ItemOf = i => model.Tables.Items.Get(i);
        c.Block = true;
        c.ShowPickedItem(id, 2, "Own", "./Custom/Download/Icon/x.png");
        c.ShowPickedItem(id, 2, "Own2");
        Assert.That(Rt.ToString(h.Get(c.PendingReward(0), "icon")), Is.EqualTo("./Custom/Download/Icon/x.png"));
        Assert.That(Rt.ToString(h.Get(c.PendingReward(1), "icon")), Is.EqualTo(model.Tables.Items.Get(id).IconPath));
    }

    [Test]
    [GameData]
    public void ACashCouponIsTheBoxOpenToastWithTheItemsIconAndName()
    {
        var (h, c, p) = Load();
        var model = new UiModel(GameTables.Shared(Packs(), "en"));
        int id = Enumerable.Range(20000000, 1000000).First(i => model.Tables.Items.Get(i) is { IconPath.Length: > 0 } && !string.IsNullOrEmpty(model.Tables.ItemName(i)));
        c.ItemOf = i => i == id ? model.Tables.Items.Get(i) : null;
        c.Block = true;
        c.ShowCashCoupon(id + 1);
        Assert.That(c.Pending, Is.EqualTo(0), "FUN_141ac1d10: no item data, no toast");
        c.ShowCashCoupon(id);
        Assert.That(c.Pending, Is.EqualTo(1));
        object shown = c.PendingReward(0);
        Assert.That(Rt.ToString(h.Get(shown, "type")), Is.EqualTo("boxOpen"));
        Assert.That(Rt.ToString(h.Get(shown, "nextType")), Is.EqualTo("cashCoupon"));
        Assert.That(Rt.ToString(h.Get(shown, "icon")), Is.EqualTo(model.Tables.Items.Get(id).IconPath));
        Assert.That(Rt.ToString(h.Get(shown, "msg")), Is.EqualTo(model.Tables.ItemName(id)));
        c.Block = false;
        c.Update();
        for (int i = 0; i < 5; i++) p.Tick();
        Assert.That(NotifyType(h), Is.EqualTo("boxOpen"), "the movie shows it");
    }
    /// <summary>UIRewardNotify::vfunc_43 (@0x141abe680): the toast movie sits bottom centre (dx 8) the bottom inset and 0x2c above the
    /// stage's bottom, whatever the window: 1280x720, 1920x1080 and an odd 1913x1007.</summary>
    [TestCase(1280, 720)]
    [TestCase(1920, 1080)]
    [TestCase(1913, 1007)]
    [GameData]
    public void TheMovieIsPlacedBottomCentreOnEveryStageSize(int w, int h)
    {
        var (host, c, p) = Load();
        double oldW = p.StageW, oldH = p.StageH;
        p.StageW = w; p.StageH = h;
        c.Resize(oldW, oldH, w, h);
        c.LayoutAndClear(w, h);
        int ew = (int)Rt.ToNumber(host.Get(host.Entity, "width")), eh = (int)Rt.ToNumber(host.Get(host.Entity, "height"));
        int x = (int)Rt.ToNumber(host.Get(host.Entity, "x")), y = (int)Rt.ToNumber(host.Get(host.Entity, "y"));
        int inset = 21 - 2 + 193;                      // FUN_1418dd0d0 without the adventure bar (feature 0xbd is off in this model)
        Assert.That(x, Is.EqualTo((int)((w - ew) * 0.5f) + 8), $"{w}x{h}: centred on the stage, not the movie's own corner");
        Assert.That(y, Is.EqualTo(h - eh - (inset + 0x2c)), $"{w}x{h}: the bottom inset and 0x2c over the stage's bottom");
    }

    // ---- quick toasts (the Original reward toasts option off, the default) ----

    static string ShownText(UiHost h)
    {
        var n = h.Get(h.Entity, "m_notify");
        return n == null ? null : Rt.ToString(h.Get(h.Get(h.Get(n, "title"), "textField"), "htmlText"));
    }

    static (UiHost Host, RewardNotifyController C, Player P, long[] Clock) LoadTimed(bool original = false)
    {
        var (h, c, p) = Load();
        var clock = new long[1];
        c.NowMs = () => clock[0];
        c.OriginalToasts = original;
        return (h, c, p, clock);
    }

    [Test]
    [GameData]
    public void RepeatedItemToastsAddUpAsACountInsteadOfBeingDropped()
    {
        var (h, c, p, _) = LoadTimed();
        for (int i = 0; i < 3; i++) c.ShowItem(5, 2, 0xffffffff, "Apple", "icon.png", false);
        for (int i = 0; i < 3; i++) p.Tick();
        Assert.That(ShownText(h), Does.Contain("Apple x3"), "the shown toast counts the repeats");
        Assert.That(c.Pending, Is.Zero);
        c.ShowItem(6, 1, 0xffffffff, "Pear", "icon.png", false);
        c.ShowItem(6, 1, 0xffffffff, "Pear", "icon.png", false);
        c.ShowItem(6, 1, 0xffffffff, "Pear", "icon.png", false);
        Assert.That(c.Pending, Is.EqualTo(1), "a waiting toast counts its repeats");
        Assert.That(Rt.ToString(h.Get(c.PendingReward(0), "msg")), Does.Contain("Pear x3"));
        c.ShowExp(10, 0);
        c.ShowExp(10, 0);
        Assert.That(c.Pending, Is.EqualTo(3), "only item toasts add up");
        Assert.That(h.RT.Errors, Is.Empty);
    }

    [Test]
    [GameData]
    public void OriginalToastsDropTheRepeatAsTheMovieDoes()
    {
        var (h, c, p, _) = LoadTimed(original: true);
        for (int i = 0; i < 3; i++) c.ShowItem(5, 2, 0xffffffff, "Apple", "icon.png", false);
        for (int i = 0; i < 3; i++) p.Tick();
        Assert.That(ShownText(h), Does.Contain("Apple").And.Not.Contain("x3").And.Not.Contain("x2"));
        Assert.That(Rt.ToNumber(h.Get(h.Get(h.Entity, "m_queue"), "length")), Is.Zero, "checkDuplicate dropped both repeats");
    }

    /// <summary>Every toast is shown, in order, each for its time; two catches of the same fish (the movie would drop the
    /// second as a duplicate) both show.</summary>
    [Test]
    [GameData]
    public void WaitingToastsDrainOneAtATimeAndNoneIsDropped()
    {
        var (h, c, p, clock) = LoadTimed();
        c.ShowMeratNotice(1);
        c.ShowExp(10, 0);
        c.ShowFishingSuccess(7, "Carp", "icon.png", 30, 1, 0);
        c.ShowFishingSuccess(7, "Carp", "icon.png", 31, 1, 0);
        c.ShowStamp("m", 0, "tag");
        var seen = new System.Collections.Generic.List<string> { NotifyType(h) };
        object clip = h.Get(h.Entity, "m_notify");
        Assert.That(c.Pending, Is.EqualTo(4));
        for (int step = 0; step < 4; step++)
        {
            int show = c.Pending >= 4 ? RewardNotifyController.BusyShowMs : RewardNotifyController.QuickShowMs;
            clock[0] += show - 1;
            c.Update();
            p.Tick();
            Assert.That(h.Get(h.Entity, "m_notify"), Is.SameAs(clip), $"step {step}: not before its time");
            clock[0] += 1;
            c.Update();
            p.Tick();
            var now = h.Get(h.Entity, "m_notify");
            Assert.That(now, Is.Not.SameAs(clip), $"step {step}: the next one replaces it");
            clip = now;
            seen.Add(NotifyType(h));
        }
        Assert.That(seen, Is.EqualTo(new[] { "merat", "exp", "fishing_success", "fishing_success", "stamp" }));
        Assert.That(c.Pending, Is.Zero);
        Assert.That(h.RT.Errors, Is.Empty);
    }

    [Test]
    [GameData]
    public void FourOrMoreWaitingShortenTheShowTime()
    {
        var (h, c, p, clock) = LoadTimed();
        for (int i = 0; i < 6; i++) c.ShowMeratNotice(i + 1);
        object clip = h.Get(h.Entity, "m_notify");
        clock[0] += RewardNotifyController.BusyShowMs;
        c.Update();
        Assert.That(h.Get(h.Entity, "m_notify"), Is.Not.SameAs(clip), "5 waiting: the busy time");
        Assert.That(c.Pending, Is.EqualTo(4));
    }

    /// <summary>The clip rewardComplete removes early must not end the next toast when its own timeline would have ended.</summary>
    [Test]
    [GameData]
    public void AToastEndedEarlyDoesNotCutTheNextShort()
    {
        var (h, c, p, clock) = LoadTimed();
        c.ShowMeratNotice(1);
        int natural = 0;
        while (h.Get(h.Entity, "m_notify") != null && natural < 2000) { p.Tick(); natural++; }
        Assert.That(natural, Is.InRange(10, 1999), "a lone toast ends on its own");

        c.ShowMeratNotice(2);
        c.ShowExp(10, 0);
        c.ShowStamp("m", 0, "tag");
        for (int i = 0; i < 3; i++) p.Tick();
        clock[0] += RewardNotifyController.QuickShowMs;
        c.Update();                                   // ends the merat toast 3 frames in
        Assert.That(NotifyType(h), Is.EqualTo("exp"));
        object exp = h.Get(h.Entity, "m_notify");
        int frames = 0;                               // the clock stands, so only the exp clip's own end moves on
        while (ReferenceEquals(h.Get(h.Entity, "m_notify"), exp) && frames < 2000) { p.Tick(); frames++; }
        Assert.That(frames, Is.GreaterThan(natural - 5), "the exp toast had its own full length");
    }

    [Test]
    [GameData]
    public void ABoxOpeningAndASkillMessageAreNeverCutAndTheSkillPointNoticeWaitsLonger()
    {
        var (h, c, p, clock) = LoadTimed();
        c.ShowBoxOpen("Box", "icon.png");
        c.ShowMeratNotice(1);
        clock[0] += 60_000;
        c.Update();
        Assert.That(NotifyType(h), Is.EqualTo("boxOpen"), "its cash coupon follows on its own end");

        var (h2, c2, _, clock2) = LoadTimed();
        c2.ShowSkillLevelUp();
        c2.ShowMeratNotice(1);
        clock2[0] += RewardNotifyController.QuickShowMs;
        c2.Update();
        Assert.That(NotifyType(h2), Is.EqualTo("skillLevelUp"));
        clock2[0] = RewardNotifyController.SkillLevelUpShowMs;
        c2.Update();
        Assert.That(NotifyType(h2), Is.EqualTo("merat"));
    }

    [Test]
    [GameData]
    public void AQuickToastWaitsWhileHeldAndHideDropsTheWaitingOnes()
    {
        var (h, c, p, clock) = LoadTimed();
        c.Block = true;
        c.ShowMeratNotice(1);
        c.ShowExp(1, 0);
        Assert.That(c.Pending, Is.EqualTo(2));
        Assert.That(h.Get(h.Entity, "m_notify"), Is.Null);
        c.Block = false;
        c.Update();
        Assert.That(NotifyType(h), Is.EqualTo("merat"));
        Assert.That(c.Pending, Is.EqualTo(1));
        c.Hide();
        Assert.That(c.Pending, Is.Zero, "vfunc_3 drops the queue");
    }

    /// <summary>The same item at another grade (another frame and colour), a piece of it or a trophy of the same name is a
    /// toast of its own, shown or waiting; only the same item at the same grade counts up.</summary>
    [Test]
    [GameData]
    public void AnItemAtAnotherGradeOrATrophyIsItsOwnToast()
    {
        var (h, c, p, _) = LoadTimed();
        c.ShowItem(5, 1, 0xffffffff, "Apple", "icon.png", false);
        c.ShowItem(5, 3, 0xff4f8bff, "Apple", "icon.png", false);
        for (int i = 0; i < 3; i++) p.Tick();
        Assert.That(ShownText(h), Does.Contain("Apple").And.Not.Contain("x2"), "the shown grade 1 toast does not take the grade 3 one");
        Assert.That(c.Pending, Is.EqualTo(1));
        c.ShowItem(5, 3, 0xff4f8bff, "Apple", "icon.png", false);
        Assert.That(c.Pending, Is.EqualTo(1));
        Assert.That(Rt.ToString(h.Get(c.PendingReward(0), "msg")), Does.Contain("Apple x2"), "the waiting grade 3 toast counts its own repeat");
        c.ShowItem(5, 1, 0xffffffff, "Apple", "icon.png", false);
        Assert.That(ShownText(h), Does.Contain("Apple x2"), "the shown grade 1 toast counts its own repeat");
        Assert.That(c.Pending, Is.EqualTo(1));
        c.ShowItem(5, 3, 0xff4f8bff, "Apple", "icon.png", true);
        Assert.That(c.Pending, Is.EqualTo(2), "a piece is not the item");
        c.ShowAchieve("Apple", "icon.png", 1);
        c.ShowAchieve("Apple", "icon.png", 1);
        Assert.That(c.Pending, Is.EqualTo(4), "a trophy never adds up, with an item or another trophy");
        Assert.That(Rt.ToString(h.Get(c.PendingReward(0), "msg")), Does.Contain("Apple x2"));
        Assert.That(h.RT.Errors, Is.Empty);
    }

    /// <summary>A repeat that comes once the shown toast is fading out, or after the soonest a waiting toast may replace it,
    /// is a toast of its own: a count written then would be seen only for a moment.</summary>
    [Test]
    [GameData]
    public void ARepeatOfAToastAboutToGoIsItsOwnToast()
    {
        var (h, c, p, _) = LoadTimed();
        c.ShowItem(5, 2, 0xffffffff, "Apple", "icon.png", false);
        var clip = h.Get(h.Entity, "m_notify");
        for (int i = 0; i < 400 && Rt.ToNumber(h.Get(clip, "currentFrame")) <= RewardNotifyController.ShownCountLastFrame; i++) p.Tick();
        Assert.That(h.Get(h.Entity, "m_notify"), Is.SameAs(clip), "still up, near its end");
        c.ShowItem(5, 2, 0xffffffff, "Apple", "icon.png", false);
        Assert.That(ShownText(h), Does.Not.Contain("x2"), "the fading toast keeps its text");
        Assert.That(c.Pending, Is.EqualTo(1), "the repeat waits as a toast of its own");
        Assert.That(Rt.ToString(h.Get(c.PendingReward(0), "msg")), Does.Contain("Apple").And.Not.Contain("x2"));

        var (h2, c2, _, clock) = LoadTimed();
        c2.ShowItem(5, 2, 0xffffffff, "Apple", "icon.png", false);
        c2.ShowExp(10, 0);
        clock[0] += RewardNotifyController.BusyShowMs - 1;
        c2.ShowItem(5, 2, 0xffffffff, "Apple", "icon.png", false);
        Assert.That(ShownText(h2), Does.Contain("Apple x2"), "in time: the shown toast counts it");
        clock[0] += 1;
        c2.ShowItem(5, 2, 0xffffffff, "Apple", "icon.png", false);
        Assert.That(ShownText(h2), Does.Contain("Apple x2").And.Not.Contain("x3"), "past the busy time: not on the shown one");
        Assert.That(c2.Pending, Is.EqualTo(2));
        Assert.That(Rt.ToString(h2.Get(c2.PendingReward(1), "msg")), Does.Contain("Apple").And.Not.Contain("x2"));
    }

    /// <summary>A movie loaded again on the same controller: the toast shown before the load is not this one's, a repeat
    /// does not count on it.</summary>
    [Test]
    [GameData]
    public void ALoadForgetsTheToastShownBefore()
    {
        var (h, c, p, _) = LoadTimed();
        c.ShowItem(5, 2, 0xffffffff, "Apple", "icon.png", false);
        c.OnLoadComplete();
        c.ShowItem(5, 2, 0xffffffff, "Apple", "icon.png", false);
        Assert.That(ShownText(h), Does.Not.Contain("x2"));
        Assert.That(c.Pending, Is.EqualTo(1));
    }

    static void SkillsOf(RewardNotifyController c) =>
        c.Skill = id => id == 9 ? new Ms2.Ui.Skills.SkillData { Id = 9, MainType = 3, Icon = "skill.png" } : null;

    /// <summary>FUN_141ac05d0's skill message (the lapenshard shield's): it ends the shown toast and shows at once, ahead of the
    /// waiting ones; it is never cut and never ends itself; the shield bar's RewardComplete ends it and the waiting toasts
    /// follow.</summary>
    [Test]
    [GameData]
    public void ASkillMessageShowsAheadOfTheWaitingToastsUntilItsShieldEnds()
    {
        var (h, c, p, clock) = LoadTimed();
        SkillsOf(c);
        c.ShowMeratNotice(1);
        c.ShowExp(10, 0);
        c.ShowStamp("m", 0, "tag");
        Assert.That(NotifyType(h), Is.EqualTo("merat"));
        Assert.That(c.Pending, Is.EqualTo(2));
        c.ShowSkillMessage(9, "shield", 1);
        Assert.That(NotifyType(h), Is.EqualTo("skill_msg"), "shows now, ahead of the waiting ones");
        Assert.That(c.Pending, Is.EqualTo(2));
        clock[0] += 60_000;
        for (int i = 0; i < 300; i++) { c.Update(); p.Tick(); }
        Assert.That(NotifyType(h), Is.EqualTo("skill_msg"), "not cut, not ended by its own clip");
        c.RewardComplete();                         // the shield bar ends
        Assert.That(NotifyType(h), Is.EqualTo("exp"), "the waiting toasts follow at once");
        Assert.That(c.Pending, Is.EqualTo(1));
        clock[0] += RewardNotifyController.QuickShowMs;
        c.Update();
        Assert.That(NotifyType(h), Is.EqualTo("stamp"));
        Assert.That(h.RT.Errors, Is.Empty);
    }

    /// <summary>A skill message whose shield came and went while the toasts were held is dropped: shown later, nothing would
    /// end it and every toast after it would wait for ever.</summary>
    [Test]
    [GameData]
    public void ASkillMessageWhoseShieldEndedWhileHeldIsDropped()
    {
        var (h, c, p, clock) = LoadTimed();
        SkillsOf(c);
        c.Block = true;
        c.ShowMeratNotice(1);
        c.ShowSkillMessage(9, "shield", 1);
        Assert.That(c.Pending, Is.EqualTo(2));
        Assert.That(Rt.ToString(h.Get(c.PendingReward(0), "type")), Is.EqualTo("skill_msg"), "it goes first");
        c.RewardComplete();
        Assert.That(c.Pending, Is.EqualTo(1));
        c.Block = false;
        c.Update();
        Assert.That(NotifyType(h), Is.EqualTo("merat"));
        c.ShowExp(10, 0);
        clock[0] += RewardNotifyController.QuickShowMs;
        c.Update();
        Assert.That(NotifyType(h), Is.EqualTo("exp"), "the queue moves on");
    }

    static double ShownFrame(UiHost h) => Rt.ToNumber(h.Get(h.Get(h.Entity, "m_notify"), "currentFrame"));
    static double TitleAlpha(UiHost h) => Rt.ToNumber(h.Get(h.Get(h.Get(h.Entity, "m_notify"), "title"), "alpha"));

    /// <summary>Reduce UI motion: a toast starts at the frame its title has come in (merat: frame 16, 1-based; exp: 21), at
    /// full alpha, and then plays on to its end and onRewardComplete as before. Off: the toast starts at frame 1.</summary>
    [Test]
    [GameData]
    public void ReduceMotionStartsAToastAtItsEndState()
    {
        var (h, c, p) = Load();
        c.ReduceMotion = () => true;
        c.ShowMeratNotice(1500);
        p.Tick();
        Assert.That(NotifyType(h), Is.EqualTo("merat"));
        Assert.That(ShownFrame(h), Is.InRange(16, 18), "merat starts where its title has come in");
        Assert.That(TitleAlpha(h), Is.EqualTo(1).Within(0.01));
        for (int i = 0; i < 130 && h.Get(h.Entity, "m_notify") != null; i++) p.Tick();
        Assert.That(h.Get(h.Entity, "m_notify"), Is.Null, "it still ends by itself (frame 120's onRewardComplete)");

        c.ShowExp(1200, 0);
        p.Tick();
        Assert.That(NotifyType(h), Is.EqualTo("exp"));
        Assert.That(ShownFrame(h), Is.InRange(21, 23), "the exp toast's title comes in later (moves on 7-20)");
        Assert.That(h.RT.Errors, Is.Empty);
    }

    [Test]
    [GameData]
    public void WithoutReduceMotionAToastPlaysItsIntro()
    {
        var (h, c, p) = Load();
        c.ReduceMotion = () => false;
        c.ShowMeratNotice(1500);
        p.Tick();
        Assert.That(ShownFrame(h), Is.LessThan(5), "starts at its first frames");
        Assert.That(TitleAlpha(h), Is.LessThan(1), "its title is still fading in");
    }

    /// <summary>The cash coupon a box opening's onOpenComplete starts (the movie calls no "onReward" for it) also starts at
    /// its end state with Reduce UI motion, and plays its intro without it. The box opening itself has no title and keeps its
    /// motion.</summary>
    [TestCase(true)]
    [TestCase(false)]
    [GameData]
    public void TheCashCouponAfterABoxOpeningFollowsReduceMotion(bool reduce)
    {
        var (h, c, p) = Load();
        c.ReduceMotion = () => reduce;
        c.ShowBoxOpen("Box", "icon.png");
        p.Tick();
        Assert.That(NotifyType(h), Is.EqualTo("boxOpen"));
        Assert.That(ShownFrame(h), Is.LessThan(5), "the box opening keeps its motion");
        for (int i = 0; i < 120 && NotifyType(h) != "cashCoupon"; i++) p.Tick();
        Assert.That(NotifyType(h), Is.EqualTo("cashCoupon"), "the movie's onOpenComplete starts the coupon");
        if (reduce)
        {
            Assert.That(ShownFrame(h), Is.InRange(16, 18), "the coupon starts where its title has come in");
            Assert.That(TitleAlpha(h), Is.EqualTo(1).Within(0.01));
        }
        else
        {
            Assert.That(ShownFrame(h), Is.LessThan(5), "starts at its first frames");
            Assert.That(TitleAlpha(h), Is.LessThan(1), "its title is still fading in");
        }
        Assert.That(h.RT.Errors, Is.Empty);
    }

    /// <summary>The toast clips' title runs read from the movie: the box opening and the skill point notice have no title and
    /// keep their motion.</summary>
    [Test]
    [GameData]
    public void TitleSettledFrameOfEveryToastClip()
    {
        var (h, _, _) = Load();
        var want = new Dictionary<string, int>
        {
            ["UIRewardNotify_icon"] = 20, ["UIRewardNotify_exp"] = 20, ["UIRewardNotify_merat"] = 15, ["UIRewardNotify_merat_red"] = 15,
            ["UIRewardNotify_learn_skill"] = 15, ["UIRewardNotify_skill_msg"] = 15, ["UIRewardNotify_stamp"] = 15,
            ["UIRewardNotify_fishing_fail"] = 15, ["UIRewardNotify_fishing_success"] = 15, ["UIRewardNotify_achieve"] = 15,
            ["UIRewardNotify_cashCoupon"] = 15, ["UIRewardNotify_boxOpen"] = -1, ["UIRewardNotify_skillLevelUp"] = -1,
        };
        foreach (var (cls, frame) in want)
        {
            var clip = h.RT.GetClass(cls).Construct() as AsMovieClip;
            Assert.That(clip?.TL, Is.Not.Null, cls);
            Assert.That(RewardNotifyController.TitleSettledFrame(clip.TL.Placements, clip.TL.Frames), Is.EqualTo(frame), cls);
        }
    }

    [Test]
    public void TitleSettledFrameTakesTheFirstRunOfTitleMoves()
    {
        static System.Text.Json.Nodes.JsonObject Pl(string name, params int[] moves) => new()
        {
            ["name"] = name, ["first"] = 0,
            ["moves"] = new System.Text.Json.Nodes.JsonArray(moves.Select(f => (System.Text.Json.Nodes.JsonNode)new System.Text.Json.Nodes.JsonObject { ["frame"] = f }).ToArray()),
        };
        var title = Pl("title", 6, 7, 8, 9, 101, 102);
        Assert.That(RewardNotifyController.TitleSettledFrame(new[] { Pl("icon", 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11), title }, 120), Is.EqualTo(10));
        Assert.That(RewardNotifyController.TitleSettledFrame(new[] { Pl("icon", 1, 2) }, 120), Is.EqualTo(-1), "no title");
        Assert.That(RewardNotifyController.TitleSettledFrame(new[] { Pl("title") }, 120), Is.EqualTo(-1), "a title that never moves");
        Assert.That(RewardNotifyController.TitleSettledFrame(new[] { Pl("title", 50, 51, 52, 53, 54, 55, 56, 57, 58, 59, 60) }, 120), Is.EqualTo(-1),
            "a run past the first half is the toast's own motion");
        Assert.That(RewardNotifyController.TitleSettledFrame(null, 120), Is.EqualTo(-1));
    }
}

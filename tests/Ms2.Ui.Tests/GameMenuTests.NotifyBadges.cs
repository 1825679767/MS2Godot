using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Quest;
using QuestRecord = Ms2.Quest.QuestRecord;
using Ms2.Ui.Hud;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

public partial class GameMenuTests
{
    static object TopButton(UiHost h, GameMenuController c, int menuId)
    {
        int topId = c.Table.FindTopId(menuId);
        if (topId == 0) return null;
        string topName = c.Table.Find(topId)?.Name;
        if (string.IsNullOrEmpty(topName)) return null;
        var entry = h.Invoke(h.Child("m_menus"), "getChildByName", topName);
        if (Rt.IsNullish(entry)) return null;
        var btn = h.Invoke(entry, "getChildByName", "m_button");
        return Rt.IsNullish(btn) ? null : btn;
    }

    static (bool Visible, int Count, string Text) ButtonNotifyCount(UiHost h, object button)
    {
        var nc = h.Get(button, "m_notifyCount");
        if (Rt.IsNullish(nc)) return (false, 0, "");
        bool vis = Rt.ToBoolean(h.Get(nc, "visible"));
        int cnt = (int)Rt.ToNumber(h.Get(nc, "count"));
        var tf = h.Get(nc, "m_textField");
        string txt = Rt.IsNullish(tf) ? "" : Rt.ToString(h.Get(tf, "text"));
        return (vis, cnt, txt);
    }

    static int? ChildNotifyCount(UiHost h, object button, string childName)
    {
        var dp = h.Get(button, "dataProvider");
        if (Rt.IsNullish(dp)) return null;
        int len = (int)Rt.ToNumber(h.Get(dp, "length"));
        for (int i = 0; i < len; i++)
        {
            var item = h.Invoke(dp, "requestItemAt", i);
            if (Rt.ToString(h.Get(item, "name")) == childName)
                return (int)Rt.ToNumber(h.Get(item, "notifyCount"));
        }
        return null;
    }

    static bool ButtonNotifyUp(UiHost h, object button)
    {
        var up = h.Get(button, "m_notifyUp");
        return !Rt.IsNullish(up) && Rt.ToBoolean(h.Get(up, "visible"));
    }

    /// <summary>
    /// GitHub issue #198: UIGameMenuDialog::FUN_1419391c0 (@0x1419391c0, uigamemenudialog.cpp:1404-1414) +
    /// CubeMapInformationService::FUN_1410d4940 (@0x1410d4940, cubemapinformationservice_3.cpp:3564-3602).
    /// When today's interior bonus is unclaimed and the furnishing stock reaches at least one bonus category threshold,
    /// the home icon (menu 0x16) displays 1; once claimed today or below threshold, it clears to 0.
    /// </summary>
    [Test]
    [GameData]
    public void HomeNotifyCountShowsOneWhenBonusReachedAndNotClaimedToday()
    {
        var model = NewModel();
        model.HasLocalPlayer = true;
        var housing = model.Tables.Housing;
        var interiors = model.Tables.CubeInteriors;
        Assert.That(housing, Is.Not.Null);
        Assert.That(interiors, Is.Not.Null);

        // Pick a real bonus category and a real housing item belonging to it from the loaded dataset.
        int bonusCat = 0;
        uint need = 0, point = 0;
        int sampleItemId = 0;
        foreach (int cat in interiors.BonusCategories)
        {
            if (interiors.Bonus(cat) is not { Count: > 0, Point: > 0 } b) continue;
            var item = housing.Rows.FirstOrDefault(r => r.CategoryIndex == cat);
            if (item == null) continue;
            bonusCat = cat; need = b.Count; point = b.Point; sampleItemId = item.ItemId;
            break;
        }
        Assert.That(sampleItemId, Is.GreaterThan(0), "dataset has a bonus housing category with an item");

        var stock = new FurnishingStock();
        Assert.That(stock.BonusInteriorPoints(housing, interiors), Is.EqualTo(0UL), "empty stock gives 0 bonus points");

        // Add (need - 1) items: still below threshold.
        long uid = 100;
        for (uint i = 0; i + 1 < need; i++)
            stock.Apply(new FurnishingInventory(1, sampleItemId, uid++, 0, false, null, 0));
        Assert.That(stock.BonusInteriorPoints(housing, interiors), Is.EqualTo(0UL), "below threshold gives 0");

        // Add the item that hits the threshold: reaches bonusPoint.
        stock.Apply(new FurnishingInventory(1, sampleItemId, uid++, 0, false, null, 0));
        ulong pts = stock.BonusInteriorPoints(housing, interiors);
        Assert.That(pts, Is.EqualTo((ulong)point), $"category {bonusCat} at count {need} yields {point} bonus points");

        bool takenToday = false;
        var (h, c) = Load(model);
        c.HomeNotifyCount = () => GameMenuController.HomeBonusNotifyCount(takenToday, stock.BonusInteriorPoints(housing, interiors));
        c.RefreshMenu();

        var homeBtn = TopButton(h, c, 0x16);
        Assert.That(homeBtn, Is.Not.Null);
        var (vis1, cnt1, txt1) = ButtonNotifyCount(h, homeBtn);
        Assert.That(vis1, Is.True, "home badge visible when bonus > 0 and unclaimed today");
        Assert.That(cnt1, Is.EqualTo(1));
        Assert.That(txt1, Is.EqualTo("1"));

        // After claiming today (ResponseCube 0x27 updates DayChangeTime -> TakenToday = true), UpdateHomeNotifyCount clears it.
        takenToday = true;
        c.UpdateHomeNotifyCount();
        var (vis0, cnt0, _) = ButtonNotifyCount(h, homeBtn);
        Assert.That(vis0, Is.False, "home badge hidden once claimed today");
        Assert.That(cnt0, Is.EqualTo(0));
    }

    /// <summary>
    /// GitHub issue #198 comment: Lifestyle (gamegroup) sums its children's notification counts, including Life Skills
    /// (mastery, 0x4f1e) and Maple Guide (learning, 0x4f18). Updating 0x4f18 on RefreshMenu, quest reward, level change,
    /// or dialog close updates both the Maple Guide sub-menu item and the Lifestyle top-level icon count.
    /// </summary>
    [Test]
    [GameData]
    public void LifestyleSubMenuSumsMasteryAndMapleGuideCounts()
    {
        var model = NewModel();
        model.HasLocalPlayer = true;
        int masteryCount = 2, learningCount = 9;
        var (h, c) = Load(model);
        c.NotifyCount = id => id switch { 0x4f1e => masteryCount, 0x4f18 => learningCount, _ => 0 };
        c.RefreshMenu();

        var lifeBtn = TopButton(h, c, 24);
        Assert.That(lifeBtn, Is.Not.Null, "gamegroup (Lifestyle) exists");
        Assert.That(c.Table.FindTopId(26), Is.EqualTo(c.Table.FindTopId(24)), "learning and mastery share Lifestyle group");

        var (vis, total, txt) = ButtonNotifyCount(h, lifeBtn);
        Assert.That(vis, Is.True);
        Assert.That(total, Is.EqualTo(11), "Lifestyle icon sums Life Skills (2) + Maple Guide (9)");
        Assert.That(txt, Is.EqualTo("11"));
        Assert.That(ChildNotifyCount(h, lifeBtn, "mastery"), Is.EqualTo(2));
        Assert.That(ChildNotifyCount(h, lifeBtn, "learning"), Is.EqualTo(9));

        // Quest reward lowers Maple Guide count -> OnQuestRewarded updates 0x4f18 and Lifestyle sum drops to 10.
        learningCount = 8;
        c.OnQuestRewarded(100);
        Assert.That(ButtonNotifyCount(h, lifeBtn).Count, Is.EqualTo(10));
        Assert.That(ChildNotifyCount(h, lifeBtn, "learning"), Is.EqualTo(8));

        // Level up raises Maple Guide count -> OnChangeMyLevel updates 0x4f18.
        learningCount = 10;
        c.OnChangeMyLevel();
        Assert.That(ButtonNotifyCount(h, lifeBtn).Count, Is.EqualTo(12));

        // Closing the dialog (vfunc_dl_2) recounts 0x4f18.
        learningCount = 0;
        c.OnDialogClosed(0x4f18);
        Assert.That(ButtonNotifyCount(h, lifeBtn).Count, Is.EqualTo(2));
        Assert.That(ChildNotifyCount(h, lifeBtn, "learning"), Is.EqualTo(0));
    }

    /// <summary>
    /// Whole-list sweep over every HUD menu icon and sub-menu entry that has a notification count in UIGameMenuDialog
    /// (all 23 FUN_141938ae0 dialog ids across 22 menu entries + menu 0x16 home + menu 0x24 adventure bar) on KMS and GMS2
    /// data: every entry listed in table/gamemenu.xml updates its top button count (and sub-menu child count when nested)
    /// and clears to 0. Unhandled dialog ids (such as 0x4f1c) return early without invoking NotifyCount or setNotifyCount.
    /// </summary>
    [Test]
    [GameData]
    public void EveryMenuBadgeEntryUpdatesItsTopButtonAndSubMenuCount()
    {
        var model = NewModel();
        model.HasLocalPlayer = true;
        var (h, c) = Load(model, enabledBy: _ => true);
        c.FilterPasses = _ => true;
        c.RefreshMenu();
        c.RefreshMenu();   // second refresh matches order so setNotifyNew does not shadow m_notifyCount in updateNotifyVisibility

        // All 23 dialog ids (22 menu entries) in UIGameMenuDialog::FUN_141938ae0 (uigamemenudialog.cpp:1321-1396)
        int[] uiIds =
        {
            0x4e2d, 0x4e49, 0x4e4d, 0x4e73, 0x4f2d, 0x4efa, 0x4f53, 0x4f1e, 0x4f18, 0x4f0c,
            0x4f2f, 0x4e4f, 0x4f43, 0x4f1b, 0x4eb8, 0x4eb9, 0x4f4b, 0x4f59, 0x4f5f, 0x4f87,
            0x4f71, 0x4f33, 0x4f67,
        };

        int activeUi = 0;
        c.NotifyCount = id => id == activeUi ? 3 : 0;

        int listedCount = 0;
        foreach (int uiId in uiIds)
        {
            Assert.That(GameMenuController.IsNotifyCountUiId(uiId), Is.True);
            int menuId = c.Table.FindIdByUiId(uiId);
            if (menuId == 0 || !c.Listed.Contains(menuId))
            {
                TestContext.WriteLine($"  ui 0x{uiId:x4} menu {menuId}: not listed in this dataset");
                continue;
            }
            var def = c.Table.Find(menuId);
            int topId = c.Table.FindTopId(menuId);
            var topDef = c.Table.Find(topId);
            var btn = TopButton(h, c, menuId);
            Assert.That(btn, Is.Not.Null, $"top button for ui 0x{uiId:x4} ({def.Name} -> {topDef?.Name})");

            activeUi = uiId;
            int expected = uiId == GameMenuController.CharacterAbilityUiId ? 1 : 3;
            c.UpdateNotifyCount(uiId, expected);
            var (vis, cnt, _) = ButtonNotifyCount(h, btn);
            Assert.That(vis, Is.True, $"ui 0x{uiId:x4} ({def.Name}) should show badge on {topDef?.Name}");
            Assert.That(cnt, Is.EqualTo(expected), $"ui 0x{uiId:x4} ({def.Name}) top count on {topDef?.Name}");
            if (c.Table.IsChild(menuId))
                Assert.That(ChildNotifyCount(h, btn, def.Name), Is.EqualTo(expected), $"child count for {def.Name}");

            // Clear back to 0 so the next entry starts clean.
            activeUi = 0;
            c.UpdateNotifyCount(uiId, 0);
            Assert.That(ButtonNotifyCount(h, btn).Count, Is.EqualTo(0), $"ui 0x{uiId:x4} ({def.Name}) cleared");
            TestContext.WriteLine($"  ui 0x{uiId:x4} menu {menuId} ({def.Name}) -> top {topId} ({topDef?.Name}): OK");
            listedCount++;
        }
        Assert.That(listedCount, Is.GreaterThanOrEqualTo(10), "sweep exercised the visible notify-count menu entries");

        // Unhandled dialog ids (e.g. 0x4f1c dungeon search, 0x4e6a maview) must NOT invoke NotifyCount (uigamemenudialog.cpp:1395).
        int unhandledCalls = 0;
        c.NotifyCount = _ => { unhandledCalls++; return 5; };
        Assert.That(GameMenuController.IsNotifyCountUiId(0x4f1c), Is.False);
        c.UpdateNotifyCount(0x4f1c);
        c.OnDialogClosed(0x4e6a);
        Assert.That(unhandledCalls, Is.EqualTo(0), "unhandled ui ids return before NotifyCount / setNotifyCount");
    }

    /// <summary>
    /// CQuestManager::CountCompletedLevelGuideQuests (0x4efa, guideType 1/2) and CountCompletedDailyMissionQuests (0x4f53,
    /// guideType 3/4/5) count only complete type-3 quests; UIGameMenuDialog::vfunc_o178_8 (OnType3QuestChanged) refreshes
    /// both only when the updated quest is complete or rewarded.
    /// </summary>
    [Test]
    [GameData]
    public void Type3QuestCountsAndEventsDriveLevelGuideAndDailyMissionBadges()
    {
        var table = QuestTable.Load(Packs(), new[] { "en" }, LobbyFeatures.LocaleOf(Packs()), f => LobbyFeatures.IsEnabled(Packs(), f));
        var lgQuest = table.CollectType3QuestsByGuideType(1).FirstOrDefault() ?? table.CollectType3QuestsByGuideType(2).FirstOrDefault();
        var dmQuest = table.CollectType3QuestsByGuideType(3).FirstOrDefault() ?? table.CollectType3QuestsByGuideType(4).FirstOrDefault()
                      ?? table.CollectType3QuestsByGuideType(5).FirstOrDefault();
        Assert.That(lgQuest, Is.Not.Null, "dataset has a level guide quest");
        Assert.That(dmQuest, Is.Not.Null, "dataset has a daily mission quest");

        var state = new FakeQuestState();
        // Active but incomplete -> 0
        state.Set(lgQuest.Id, state: 1, complete: false);
        state.Set(dmQuest.Id, state: 1, complete: false);
        Assert.That(QuestCommon.CountCompletedLevelGuideQuests(table, state), Is.EqualTo(0));
        Assert.That(QuestCommon.CountCompletedDailyMissionQuests(table, state), Is.EqualTo(0));

        // Complete -> 1 each
        state.Set(lgQuest.Id, state: 1, complete: true);
        state.Set(dmQuest.Id, state: 1, complete: true);
        Assert.That(QuestCommon.CountCompletedLevelGuideQuests(table, state), Is.EqualTo(1));
        Assert.That(QuestCommon.CountCompletedDailyMissionQuests(table, state), Is.EqualTo(1));

        // Rewarded (state 2, complete false) -> 0
        state.Set(lgQuest.Id, state: 2, complete: false);
        Assert.That(QuestCommon.CountCompletedLevelGuideQuests(table, state), Is.EqualTo(0));
        Assert.That(QuestCommon.CountCompletedDailyMissionQuests(table, state), Is.EqualTo(1));

        // Event gating on GameMenuController (vfunc_o178_8, vfunc_o178_10, vfunc_o178_11)
        var model = NewModel();
        model.HasLocalPlayer = true;
        var (h, c) = Load(model, enabledBy: _ => true);
        var asked = new List<int>();
        c.NotifyCount = id =>
        {
            asked.Add(id);
            return id switch
            {
                0x4efa => QuestCommon.CountCompletedLevelGuideQuests(table, state),
                0x4f53 => QuestCommon.CountCompletedDailyMissionQuests(table, state),
                _ => 0,
            };
        };

        c.OnType3QuestChanged(complete: false, rewarded: false);
        Assert.That(asked, Is.Empty, "incomplete non-rewarded type-3 update is ignored");

        c.OnType3QuestChanged(complete: true, rewarded: false);
        Assert.That(asked, Is.EqualTo(new[] { 0x4efa, 0x4f53 }));
        var contentsBtn = TopButton(h, c, 43);
        if (contentsBtn != null && c.Listed.Contains(43))
            Assert.That(ButtonNotifyCount(h, contentsBtn).Count, Is.EqualTo(1));

        asked.Clear();
        c.OnType5QuestChanged();
        Assert.That(asked, Is.EqualTo(new[] { 0x4f2f, 0x4f43, 0x4f59, 0x4f5f, 0x4f71, 0x4f33 }));

        asked.Clear();
        c.OnType7QuestChanged();
        Assert.That(asked, Is.EqualTo(new[] { 0x4f4b }));
    }

    /// <summary>
    /// Unk_Inventory::FUN_140a616e0 (0x4e2d): bag items flagged IsNew (OnItemInventory mode 7) feed the inventory badge on
    /// the character group, and clearing IsNew / closing the bag (vfunc_dl_2) drops the count to 0.
    /// </summary>
    [Test]
    [GameData]
    public void InventoryNewItemCountDrivesCharacterGroupBadgeAndClearsOnClose()
    {
        var bag = new ItemBook { TabOf = _ => 1 };
        bag.Apply(new ItemMessage.Add(new EquipItem { Id = 20000001, Uid = 10, Amount = 1, InventorySlot = 0 }));
        bag.Apply(new ItemMessage.Add(new EquipItem { Id = 20000002, Uid = 11, Amount = 1, InventorySlot = 1 }));
        Assert.That(bag.NewCount(), Is.EqualTo(0));

        bag.Apply(new ItemMessage.NotifyNew(10, 1, ""));
        bag.Apply(new ItemMessage.NotifyNew(11, 1, ""));
        Assert.That(bag.NewCount(), Is.EqualTo(2));

        var model = NewModel();
        model.HasLocalPlayer = true;
        var (h, c) = Load(model);
        c.NotifyCount = id => id == 0x4e2d ? bag.NewCount() : 0;

        c.UpdateNotifyCount(0x4e2d);
        var charBtn = TopButton(h, c, 9);
        Assert.That(charBtn, Is.Not.Null);
        Assert.That(ButtonNotifyCount(h, charBtn).Count, Is.EqualTo(2));
        Assert.That(ChildNotifyCount(h, charBtn, "inven"), Is.EqualTo(2));

        // Remove one new item -> count drops to 1.
        bag.Apply(new ItemMessage.Remove(10));
        c.UpdateNotifyCount(0x4e2d);
        Assert.That(ButtonNotifyCount(h, charBtn).Count, Is.EqualTo(1));

        // Inventory clears IsNew on view, then closes (vfunc_dl_2) -> badge clears.
        bag.Get(11).IsNew = false;
        c.OnDialogClosed(0x4e2d);
        Assert.That(ButtonNotifyCount(h, charBtn).Count, Is.EqualTo(0));
    }

    /// <summary>
    /// UIGameMenuDialog::vfunc_oa0_29 (menu 8 stat points) and UpdateSkillUpgradeNotify (menu 10 skill upgrade) raise and
    /// lower m_notifyUp on charactergroup on events (never per frame).
    /// </summary>
    [Test]
    [GameData]
    public void StatPointAndSkillUpgradeRaiseCharacterGroupNotifyUp()
    {
        var model = NewModel();
        model.HasLocalPlayer = true;
        model.Player.Level = 10;
        var tables = model.Tables.Skills;
        var book = UiFixture.NewCharacterSkillBook(tables.Jobs, 10); // Knight (job 10)
        var jobs = new JobSystem(tables) { IsFeatureEnabled = FeatureOn };
        jobs.Read(book);

        // With 0 remaining skill points, no skill can be upgraded; with 10 remaining points at level 10, at least one can.
        Assert.That(SkillBookTreeController.HasUpgradableSkill(jobs, tables, 10, _ => 0, _ => true), Is.False);
        Assert.That(SkillBookTreeController.HasUpgradableSkill(jobs, tables, 10, _ => 10, _ => true), Is.True);

        int statLeft = 0;
        bool skillUp = false;
        var (h, c) = Load(model);
        c.StatPointsLeft = () => statLeft;
        c.CanUpgradeAnySkill = () => skillUp;
        c.RefreshMenu();

        var charBtn = TopButton(h, c, 8);
        Assert.That(charBtn, Is.Not.Null);
        Assert.That(ButtonNotifyUp(h, charBtn), Is.False, "neither stat nor skill up mark set");

        statLeft = 3;
        c.UpdateStatPointNotify();
        Assert.That(ButtonNotifyUp(h, charBtn), Is.True, "stat points remaining raises characterinfo up mark");

        statLeft = 0;
        c.UpdateStatPointNotify();
        Assert.That(ButtonNotifyUp(h, charBtn), Is.False, "0 stat points lowers characterinfo up mark");

        skillUp = true;
        c.UpdateSkillUpgradeNotify();
        Assert.That(ButtonNotifyUp(h, charBtn), Is.True, "upgradable skill raises skillbook up mark");

        skillUp = false;
        c.UpdateSkillUpgradeNotify();
        Assert.That(ButtonNotifyUp(h, charBtn), Is.False, "no upgradable skill lowers skillbook up mark");
    }

    /// <summary>
    /// No per-frame polling or allocation: when not dirty, GameMenuController.Update() returns false, invokes none of the
    /// notify callbacks, and allocates 0 bytes.
    /// </summary>
    [Test]
    public void GameMenuUpdateDoesNotPollOrAllocateWhenClean()
    {
        int calls = 0;
        var c = new GameMenuController
        {
            NotifyCount = _ => { calls++; return 1; },
            HomeNotifyCount = () => { calls++; return 1; },
            StatPointsLeft = () => { calls++; return 1; },
            CanUpgradeAnySkill = () => { calls++; return true; },
        };
        Assert.That(c.Update(), Is.False);
        long Run()
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 1000; i++) c.Update();
            return GC.GetAllocatedBytesForCurrentThread() - before;
        }
        Run();
        Assert.That(Alloc.Least(Run), Is.EqualTo(0), "clean Update allocates 0 bytes");
        Assert.That(calls, Is.EqualTo(0), "clean Update never polls badge callbacks");
    }

    /// <summary>
    /// FUN_141938ae0 (uigamemenudialog.cpp:1394-1396): unhandled dialog ids (such as 0x4f1c) return early before reading
    /// NotifyCount or invoking setNotifyCount.
    /// </summary>
    [Test]
    [GameData]
    public void UnhandledDialogIdDoesNotInvokeNotifyCount()
    {
        var model = NewModel();
        model.HasLocalPlayer = true;
        var (_, c) = Load(model);
        int calls = 0;
        c.NotifyCount = _ => { calls++; return 5; };
        c.UpdateNotifyCount(0x4f1c);
        c.UpdateNotifyCount(0x4e6a);
        Assert.That(calls, Is.EqualTo(0), "unhandled dialog ids must not query NotifyCount");
    }

    /// <summary>
    /// UIGameMenuDialog::FUN_14193b320 (uigamemenudialog.cpp:795, 1753-1757): GameEventUserValueManager type 0x69
    /// dispatches OnAttendUserValueChanged, refreshing both attendance (0x4eb8) and cash attendance (0x4eb9) counts.
    /// </summary>
    [Test]
    [GameData]
    public void AttendUserValueType69RefreshesAttendAndCashAttendBadges()
    {
        var model = NewModel();
        model.HasLocalPlayer = true;
        var (h, c) = Load(model, enabledBy: _ => true);
        c.FilterPasses = _ => true;
        c.OnFieldUnloaded();
        c.RefreshMenu();

        var asked = new List<int>();
        int attendCount = 2, cashAttendCount = 1;
        c.NotifyCount = id =>
        {
            asked.Add(id);
            return id switch { 0x4eb8 => attendCount, 0x4eb9 => cashAttendCount, _ => 0 };
        };

        var values = new GameEventUserValues(() => 100);
        Action<GameEventVariable> listener = _ => c.OnAttendUserValueChanged();
        values.RegisterListener(0x69, listener);
        values.Apply(new GameEventUserValueMessage(1, 1, new[] { new GameEventVariable(0x69, 10, "1", 500) }));
        Assert.That(asked, Is.EqualTo(new[] { 0x4eb8, 0x4eb9 }));

        if (c.Table.FindIdByUiId(0x4eb8) is > 0 and var mAttend && c.Listed.Contains(mAttend))
            Assert.That(ButtonNotifyCount(h, TopButton(h, c, mAttend)).Count, Is.GreaterThanOrEqualTo(2));
        if (c.Table.FindIdByUiId(0x4eb9) is > 0 and var mCash && c.Listed.Contains(mCash))
            Assert.That(ButtonNotifyCount(h, TopButton(h, c, mCash)).Count, Is.GreaterThanOrEqualTo(1));

        // Claiming clears both counts on the next type-0x69 update; unregistered listener stops firing.
        asked.Clear();
        attendCount = 0; cashAttendCount = 0;
        values.Apply(new GameEventUserValueMessage(1, 1, new[] { new GameEventVariable(0x69, 10, "0", 500) }));
        Assert.That(asked, Is.EqualTo(new[] { 0x4eb8, 0x4eb9 }));
        values.UnregisterListener(0x69, listener);
        asked.Clear();
        values.Apply(new GameEventUserValueMessage(1, 1, new[] { new GameEventVariable(0x69, 10, "2", 500) }));
        Assert.That(asked, Is.Empty);
    }

    /// <summary>
    /// UIGameMenuDialog::vfunc_67 (uigamemenudialog.cpp:831-832) + FUN_14092f420 (unit_14092f420_accountsessionstate.cpp:300-301):
    /// FurnishingStock.Clear drops storage and stock so BonusInteriorPoints resets to 0; OnFieldUnloaded clears m_order
    /// and m_enabled so the next field's RefreshMenu updates badges without raising spurious setNotifyNew marks.
    /// </summary>
    [Test]
    [GameData]
    public void FieldUnloadAndFurnishingClearResetBadgesWithoutSpuriousNew()
    {
        var model = NewModel();
        model.HasLocalPlayer = true;
        var housing = model.Tables.Housing;
        var interiors = model.Tables.CubeInteriors;
        int sampleItemId = 0;
        uint need = 0;
        foreach (int cat in interiors.BonusCategories)
        {
            if (interiors.Bonus(cat) is not { Count: > 0, Point: > 0 } b) continue;
            var item = housing.Rows.FirstOrDefault(r => r.CategoryIndex == cat);
            if (item == null) continue;
            sampleItemId = item.ItemId; need = b.Count; break;
        }
        Assert.That(sampleItemId, Is.GreaterThan(0));

        var stock = new FurnishingStock();
        for (uint i = 0; i < need; i++)
            stock.Apply(new FurnishingInventory(1, sampleItemId, 500 + i, 0, false, null, 0));
        stock.Apply(new FurnishingStorage(3, 1, sampleItemId, 900, 1, 0, new EquipItem { Id = sampleItemId, Uid = 900, Amount = 1 }, 1));
        Assert.That(stock.BonusInteriorPoints(housing, interiors), Is.GreaterThan(0UL));
        Assert.That(stock.StorageCount, Is.EqualTo(1));

        stock.Clear();
        Assert.That(stock.StockCount, Is.EqualTo(0));
        Assert.That(stock.StorageCount, Is.EqualTo(0));
        Assert.That(stock.BonusInteriorPoints(housing, interiors), Is.EqualTo(0UL));

        bool allowFiltered = false;
        int homeCount = 1;
        var (h, c) = Load(model);
        c.FilterPasses = _ => allowFiltered;
        c.HomeNotifyCount = () => homeCount;
        c.RefreshMenu();

        // Simulate field unload -> field reload with changed filter and cleared home count.
        c.OnFieldUnloaded();
        Assert.That(c.Listed, Is.Empty);
        allowFiltered = true;
        homeCount = 0;
        c.RefreshMenu();

        var homeBtn = TopButton(h, c, 0x16);
        Assert.That(ButtonNotifyCount(h, homeBtn).Count, Is.EqualTo(0));
        // None of the newly listed items should have m_notifyNew visible after OnFieldUnloaded.
        foreach (int id in c.Listed)
        {
            if (c.Table.IsChild(id)) continue;
            var btn = TopButton(h, c, id);
            if (btn == null) continue;
            var nn = h.Get(btn, "m_notifyNew");
            if (!Rt.IsNullish(nn))
                Assert.That(Rt.ToBoolean(h.Get(nn, "visible")), Is.False, $"top menu {id} has no spurious notifyNew after field unload");
        }
    }

    /// <summary>
    /// UIGameMenuDialog::vfunc_dl_1 / vfunc_dl_2 / SetMenuButtonFocused (@0x14193ac40, uigamemenudialog.cpp:943-953, 1685-1698):
    /// opening a top-level menu dialog focuses and selects its m_button; closing clears focus/selection and refreshes
    /// its notify count (e.g. clearing 0x4f0c to 0).
    /// </summary>
    [Test]
    [GameData]
    public void DialogOpenAndCloseToggleTopButtonFocusAndRefreshNotifyCount()
    {
        var model = NewModel();
        model.HasLocalPlayer = true;
        var (h, c) = Load(model);

        // Menu 7 (option, 0x4e21) is a top-level button in both KMS and GMS2 layouts.
        var optionBtn = TopButton(h, c, 7);
        Assert.That(optionBtn, Is.Not.Null, "option top-level button exists");
        Assert.That(c.Table.IsChild(7), Is.False);

        c.OnDialogOpened(0x4e21);
        Assert.That(Rt.ToBoolean(h.Get(optionBtn, "selected")), Is.True);

        c.OnDialogClosed(0x4e21);
        Assert.That(Rt.ToBoolean(h.Get(optionBtn, "selected")), Is.False);

        // With focusable enabled, SetMenuButtonFocused also drives UIComponent.focused (0 -> 1 -> 0).
        h.Set(optionBtn, "focusable", true);
        c.OnDialogOpened(0x4e21);
        Assert.That((int)Rt.ToNumber(h.Get(optionBtn, "focused")), Is.EqualTo(1));
        Assert.That(Rt.ToBoolean(h.Get(optionBtn, "selected")), Is.True);
        c.OnDialogClosed(0x4e21);
        Assert.That((int)Rt.ToNumber(h.Get(optionBtn, "focused")), Is.EqualTo(0));
        Assert.That(Rt.ToBoolean(h.Get(optionBtn, "selected")), Is.False);

        // Closing 0x4f0c (character ability) clears its badge to 0 (vfunc_dl_2 passes value 0).
        c.UpdateNotifyCount(GameMenuController.CharacterAbilityUiId, 1);
        var charBtn = TopButton(h, c, 20);
        if (charBtn != null && c.Listed.Contains(20))
        {
            Assert.That(ButtonNotifyCount(h, charBtn).Count, Is.EqualTo(1));
            c.OnDialogClosed(GameMenuController.CharacterAbilityUiId);
            Assert.That(ButtonNotifyCount(h, charBtn).Count, Is.EqualTo(0));
        }

        // Unknown UI id safely no-ops.
        Assert.DoesNotThrow(() => { c.OnDialogOpened(0x7fff); c.OnDialogClosed(0x7fff); });
    }

    /// <summary>
    /// UIGameMenuDialog::FUN_141938100 (@0x141938100, uigamemenudialog.cpp:1179-1187): menu 0x2e (skyFortress) enable
    /// state follows the current field and FUN_1409312f0 re-entry rule on RefreshMenu (:1512) and OnQuestRewarded (:1003).
    /// </summary>
    [Test]
    [GameData]
    public void SkyFortressMenuEnableFollowsFieldAndReEntryRules()
    {
        Assert.That(GameMenuGoto.SkyFortressMenuEnabled(fieldId: 2000001, targetField: 62000001, canLeaveHere: true), Is.True);
        Assert.That(GameMenuGoto.SkyFortressMenuEnabled(fieldId: 62000001, targetField: 62000001, canLeaveHere: true), Is.False, "disabled on target map");
        Assert.That(GameMenuGoto.SkyFortressMenuEnabled(fieldId: 2000001, targetField: 62000001, canLeaveHere: false), Is.False, "disabled outside 62000000 when cannot leave");
        Assert.That(GameMenuGoto.SkyFortressMenuEnabled(fieldId: 62000000, targetField: 62000001, canLeaveHere: false), Is.True, "allowed inside 62000000 even when cannot leave");

        var model = NewModel();
        model.HasLocalPlayer = true;
        bool skyEnabled = false;
        int queried = 0;
        var (h, c) = Load(model, enabledBy: _ => true);
        c.FilterPasses = _ => true;
        c.SkyFortressEnabled = () => { queried++; return skyEnabled; };
        c.OnFieldUnloaded();
        c.RefreshMenu();
        Assert.That(queried, Is.EqualTo(1), "RefreshMenu runs UpdateSkyFortressMenu");

        bool hasSky = c.Listed.Contains(0x2e);
        if (hasSky)
        {
            var top = TopButton(h, c, 0x2e);
            Assert.That(top, Is.Not.Null);
        }

        skyEnabled = true;
        c.OnQuestRewarded(12345);
        Assert.That(queried, Is.EqualTo(2), "OnQuestRewarded runs UpdateSkyFortressMenu");
    }

    /// <summary>
    /// Removing/abandoning a completed type-3 quest drops CountCompletedLevelGuideQuests / CountCompletedDailyMissionQuests
    /// to 0, and OnType3QuestChanged(complete: false, rewarded: true) recounts both 0x4efa and 0x4f53.
    /// </summary>
    [Test]
    [GameData]
    public void RemovedType3QuestClearsLevelGuideAndDailyMissionCount()
    {
        var table = QuestTable.Load(Packs(), new[] { "en" }, LobbyFeatures.LocaleOf(Packs()), f => LobbyFeatures.IsEnabled(Packs(), f));
        var dmQuest = table.CollectType3QuestsByGuideType(3).FirstOrDefault() ?? table.CollectType3QuestsByGuideType(4).FirstOrDefault()
                      ?? table.CollectType3QuestsByGuideType(5).FirstOrDefault();
        Assert.That(dmQuest, Is.Not.Null);

        var state = new FakeQuestState();
        state.Set(dmQuest.Id, state: 1, complete: true);
        Assert.That(QuestCommon.CountCompletedDailyMissionQuests(table, state), Is.EqualTo(1));

        var model = NewModel();
        model.HasLocalPlayer = true;
        var (h, c) = Load(model, enabledBy: _ => true);
        c.NotifyCount = id => id switch
        {
            0x4efa => QuestCommon.CountCompletedLevelGuideQuests(table, state),
            0x4f53 => QuestCommon.CountCompletedDailyMissionQuests(table, state),
            _ => 0,
        };
        c.RefreshMenu();
        var contentsBtn = TopButton(h, c, 43);
        if (contentsBtn != null && c.Listed.Contains(43))
            Assert.That(ButtonNotifyCount(h, contentsBtn).Count, Is.EqualTo(1));

        // Quest removed from state (abandoned): Get(id) == null -> recount clears badge to 0.
        state.Remove(dmQuest.Id);
        Assert.That(QuestCommon.CountCompletedDailyMissionQuests(table, state), Is.EqualTo(0));
        c.OnType3QuestChanged(complete: false, rewarded: true);
        if (contentsBtn != null && c.Listed.Contains(43))
            Assert.That(ButtonNotifyCount(h, contentsBtn).Count, Is.EqualTo(0));
    }

    /// <summary>
    /// ItemMessage.Reset raises ItemBook.Changed(0) and drops NewCount to 0; an unguarded bag listener clears 0x4e2d.
    /// </summary>
    [Test]
    [GameData]
    public void InventoryResetFiresZeroUidAndClearsNewItemCount()
    {
        var bag = new ItemBook { TabOf = _ => 1 };
        var model = NewModel();
        model.HasLocalPlayer = true;
        var (h, c) = Load(model);
        c.NotifyCount = id => id == 0x4e2d ? bag.NewCount() : 0;
        var changedUids = new List<long>();
        bag.Changed += uid =>
        {
            changedUids.Add(uid);
            c.UpdateNotifyCount(0x4e2d);
        };

        bag.Apply(new ItemMessage.Add(new EquipItem { Id = 20000001, Uid = 77, Amount = 1, InventorySlot = 0 }));
        bag.Apply(new ItemMessage.NotifyNew(77, 1, ""));
        var charBtn = TopButton(h, c, 9);
        Assert.That(ButtonNotifyCount(h, charBtn).Count, Is.EqualTo(1));

        changedUids.Clear();
        bag.Apply(new ItemMessage.Reset(1));
        Assert.That(changedUids, Does.Contain(0L), "Reset fires Changed(0)");
        Assert.That(bag.NewCount(), Is.EqualTo(0));
        Assert.That(ButtonNotifyCount(h, charBtn).Count, Is.EqualTo(0), "unguarded bag listener clears 0x4e2d on Reset");
    }

    sealed class FakeQuestState : IQuestState
    {
        readonly Dictionary<int, QuestRecord> map = new();
        public void Set(int id, int state, bool complete) => map[id] = new QuestRecord(id, state, 0, 0, 0, complete, false);
        public void Remove(int id) => map.Remove(id);
        public IReadOnlyList<QuestRecord> Records => map.Values.ToList();
        public QuestRecord Get(int questId) => map.TryGetValue(questId, out var r) ? r : null;
        public bool CanStart(int questId) => false;
        public int PlayerLevel => 50;
        public long CharacterId => 1;
        public bool NpcFieldOpen(int npcId, int fieldId) => false;
    }

    /// <summary>The folded menu's sign: on with a badge of any entry but the bag's, off again with it.</summary>
    [Test]
    [GameData]
    public void TheMenuWantsALookForItsBadgesButNotForNewItemsInTheBag()
    {
        var model = NewModel();
        model.HasLocalPlayer = true;
        int counted = 0;
        var (h, c) = Load(model, enabledBy: _ => true);
        c.FilterPasses = _ => true;
        c.HomeNotifyCount = () => 0;
        c.NotifyCount = id => id == counted ? 3 : 0;
        c.RefreshMenu();
        c.EntriesSeen();
        Assert.That(c.WantsLook, Is.False);
        foreach (int id in new[] { 0x4f1e, 0x4f18, 0x4e4d })
        {
            counted = id;
            c.UpdateNotifyCount(id);
            Assert.That(c.WantsLook, Is.True, id.ToString("x"));
            c.RefreshMenu();
            Assert.That(c.WantsLook, Is.True, "after the menu is made again");
            counted = 0;
            c.UpdateNotifyCount(id);
            Assert.That(c.WantsLook, Is.False, id.ToString("x"));
        }
        counted = 0x4e2d;
        c.UpdateNotifyCount(counted);
        Assert.That(ButtonNotifyCount(h, TopButton(h, c, c.Table.FindIdByUiId(counted))).Count, Is.EqualTo(3));
        Assert.That(c.WantsLook, Is.False, "every fight brings new items");
    }
}

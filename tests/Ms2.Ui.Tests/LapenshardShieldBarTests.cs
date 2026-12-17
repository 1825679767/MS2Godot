using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The lapenshard shield bar (uilapenshardshieldbar, UILapenshardShieldBar 0x4f73) run by its own ActionScript: an npc's
/// shield effect with a uiType becomes its list's m_spShield (AdditionalCliList::Add, additionalcli_2.cpp:220-234), the
/// target bar's hit hands it to the bar (uiupperhpbar.cpp:330-338) and its RemoveBuff of it plays the end (:160-170).
/// </summary>
public partial class HudTests
{
    sealed class LapenshardRecorder : ILapenshardShieldBar
    {
        public readonly List<string> Calls = new();
        public bool IsLoaded { get; set; }
        public AdditionalBuff Buff { get; set; }
        public void SetBuff(AdditionalBuff buff) { Calls.Add($"set {buff.Key}"); Buff = buff; }
        public void Hide() => Calls.Add("hide");
        public void PlayEnd() => Calls.Add("end");
    }

    const uint LapenshardShield = 1, LapenshardPlainShield = 2;

    static AdditionalLevelData LapenshardLevel(uint id, ushort level) => id switch
    {
        LapenshardShield => new AdditionalLevelData { Level = level, ShieldHpValue = 1000, ShieldUiType = 3, ShieldUiTypeValue = 60300114, Parent = new AdditionalData { Id = id } },
        LapenshardPlainShield => new AdditionalLevelData { Level = level, ShieldHpValue = 1000, Parent = new AdditionalData { Id = id } },
        _ => null,
    };

    [Test]
    public void AShieldEffectWithAUiTypeIsTheListsShieldAndGoesToTheBarOfTheTargetBarsActor()
    {
        var upper = new UpperPanelRecorder { CurrentId = 9 };
        var bar = new LapenshardRecorder();
        var list = new AdditionalBuffList(LapenshardLevel) { OwnerIsNpc = true, UpperBar = () => upper, LapenshardBar = () => bar };
        list.Apply(StripAdd(30, 1, LapenshardPlainShield));
        Assert.That(list.ShieldBuff, Is.Null, "a shield without a uiType is not m_spShield");
        list.Apply(StripAdd(30, 2, LapenshardShield));
        Assert.That(list.ShieldBuff?.Key, Is.EqualTo(2));
        Assert.That(bar.Calls, Is.Empty, "the target bar shows another actor");

        upper.CurrentId = 30;
        list.Apply(StripAdd(30, 3, LapenshardShield));
        Assert.That(list.ShieldBuff?.Key, Is.EqualTo(3), "the last added one");
        Assert.That(bar.Calls, Is.EqualTo(new[] { "set 3" }), "the target bar's current entity is the owner: SetBuff");

        list.Apply(StripRemove(30, 2));
        Assert.That(list.ShieldBuff?.Key, Is.EqualTo(3), "another effect's remove keeps it");
        list.Apply(StripRemove(30, 3));
        Assert.That(list.ShieldBuff, Is.Null, "its remove clears it");
        list.Apply(StripAdd(30, 4, LapenshardShield));
        list.ClearAll();
        Assert.That(list.ShieldBuff, Is.Null, "ClearAll clears it");
    }

    sealed class LapenshardRig
    {
        public UpperHpBarController Upper;
        public UiHost UpperHost, Host;
        public LapenshardShieldBarController Bar;
        public AdditionalBuffList List;
        public UpperHpBarController.Actor Boss;
        public uint Now = 1000, Server = 500_000;
        public int Loads, Closes, Completes;
        public readonly List<(uint, string)> Messages = new();
        public object Gauge => Host.Get(Host.Entity, "m_gauge");
        public string HpText => Rt.ToString(Host.Get(Host.Get(Gauge, "m_hp"), "text"));
        public string TimeText => Rt.ToString(Host.Get(Host.Get(Gauge, "m_remainTime"), "text"));
        public double Render => Rt.ToNumber(Host.Get(Host.Get(Gauge, "m_renderShield"), "width"));
        public double Guide => Rt.ToNumber(Host.Get(Host.Get(Gauge, "m_guideShield"), "width"));
    }

    /// <summary>The target bar with a boss (or normal mob) and its list, and the lapenshard bar that the bar's hits load.</summary>
    static LapenshardRig LapenshardOpen(int npcClass = 4, bool boss = true)
    {
        const int self = 1;
        var g = new LapenshardRig();
        var m = Model();
        g.Upper = new UpperHpBarController { LocalTargetId = self };
        g.UpperHost = LoadWithLibraries(g.Upper, m);
        g.Bar = new LapenshardShieldBarController
        {
            NowMs = () => g.Now, ServerTick = () => g.Server, UpperHpBar = g.Upper,
            SkillMessage = (skill, msg) => g.Messages.Add((skill, msg)), RewardComplete = () => g.Completes++,
        };
        g.Bar.OpenRequested = () => { g.Loads++; g.Host = LoadWithLibraries(g.Bar, m); };
        g.Bar.CloseRequested = () => { g.Closes++; g.Host.Unload(); };
        g.Upper.Lapenshard = g.Bar;
        g.Boss = TrackedNpc(g.Upper, 30, npcClass, boss: boss);
        g.List = new AdditionalBuffList(tables.Additional.GetLevel)
        {
            OwnerIsNpc = true, OwnerIsBoss = boss, UpperBar = () => g.Upper, UpperTargetId = self, LapenshardBar = () => g.Bar,
            ServerTick = () => g.Server,
        };
        g.Upper.ShieldOf = id => id == g.Boss.ObjectId ? g.List.ShieldBuff : null;
        return g;
    }

    /// <summary>Effect 62100016 level 1 (both data sets): shield hpValue 95000, uiType 3, uiTypeValue 60300114,
    /// attackPossibleSkillIDs 90003005, 15 s.</summary>
    static BuffPacket LapenshardAdd(LapenshardRig g, int key) =>
        new(BuffPacket.Add, g.Boss.ObjectId, key, g.Boss.ObjectId, 0, new BuffState(g.Server, g.Server + 15000, 62100016, 1, 1, 1), 95000);

    [Test, GameData]
    public void TheTargetsShieldEffectOpensTheLapenshardBarCountsDownAndEnds()
    {
        var g = LapenshardOpen();
        g.List.Apply(LapenshardAdd(g, 7));
        Assert.That(g.Loads, Is.EqualTo(0), "no target yet: the add only keeps it as m_spShield");

        // the hit shows the boss and hands its shield effect over (SetBuff loads the bar; OnLoadComplete opens it)
        g.Upper.Damaged(g.Boss.ObjectId, 1, 1);
        Assert.That(g.Loads, Is.EqualTo(1));
        Assert.That((g.Bar.IsLoaded, g.Bar.Buff?.Key), Is.EqualTo((true, 7)));
        Assert.That(Rt.ToBoolean(g.Host.Get(g.Host.Entity, "visible")), Is.True);
        Assert.That(g.HpText, Is.EqualTo("95000"), "open(shield value, ...)");
        Assert.That(g.TimeText, Is.EqualTo("00:15"), "the time left, {0:02}:{1:02}");
        Assert.That(g.Render, Is.EqualTo(g.Guide).Within(0.01), "95000 / hpValue 95000 of the guide's width");
        Assert.That(Rt.ToString(g.Host.Get(g.Host.Get(g.Gauge, "m_slot"), "binding")), Is.EqualTo(LapenshardShieldBarController.BindName));
        Assert.That(g.Bar.GetBinding(LapenshardShieldBarController.BindName), Is.Not.Null, "the uiTypeValue skill's slot");
        var skillMsg = ClientFormatOf("s_lapenshard_skill_possible_msg", tables.SkillName(90003005));
        Assert.That(g.Messages, Is.EqualTo(new[] { (90003005u, skillMsg) }), "the reward notify names the first attackPossibleSkillIDs skill");

        // place: under the target bar's root, 30 down (vfunc_43)
        var upperRoot = g.UpperHost.Entity;
        int expect = (int)((float)Rt.ToNumber(g.UpperHost.Get(upperRoot, "y")) + (float)(int)Math.Ceiling(Rt.ToNumber(g.UpperHost.Get(upperRoot, "height"))) + 30f);
        g.Bar.Layout(1920, 1080);
        Assert.That(Rt.ToNumber(g.Host.Get(g.Host.Entity, "y")), Is.EqualTo(expect));

        // a hit takes half the shield: the next 100 ms step sets it
        g.List.Apply(new BuffPacket(BuffPacket.Modify, g.Boss.ObjectId, 7, g.Boss.ObjectId, BuffPacket.ModifyValue, null, 47500));
        g.Now += 50;
        g.Bar.Process();
        Assert.That(g.HpText, Is.EqualTo("95000"), "not before 100 ms");
        g.Now += 50;
        g.Server += 1000;
        g.Bar.Process();
        Assert.That(g.HpText, Is.EqualTo("47500"));
        Assert.That(g.TimeText, Is.EqualTo("00:14"));
        Assert.That(g.Render, Is.EqualTo(g.Guide / 2).Within(0.5));
        Assert.That(g.Bar.Impending, Is.False);
        g.Now += 100;
        g.Server += 10_500;
        g.Bar.Process();
        Assert.That(g.Bar.Impending, Is.True, "less than 5000 ms left");

        // the shield effect goes: the target bar's RemoveBuff plays the end; the movie's end reports onEndComplete, which unloads
        g.List.Apply(StripRemove(g.Boss.ObjectId, 7));
        Assert.That(g.List.ShieldBuff, Is.Null);
        Assert.That(g.Bar.Ended, Is.True);
        var host = g.Host;
        for (int i = 0; i < 200 && g.Closes == 0; i++) host.Player.Tick();
        Assert.That(g.Closes, Is.EqualTo(1), "onEndComplete -> vfunc_3");
        Assert.That((g.Bar.IsLoaded, g.Bar.Buff), Is.EqualTo((false, (AdditionalBuff)null)));
        Assert.That(g.Completes, Is.GreaterThan(0), "RewardComplete");
        Assert.That(host.RT.Errors, Is.Empty);
        Assert.That(g.UpperHost.RT.Errors, Is.Empty);
    }

    [Test, GameData]
    public void TheShieldBarsSkillSlotShowsTheCooldownGrayStateAndTheFirstQuickSlotsKey()
    {
        // OpenShieldBar's SkillSlot(m_strBind, 0, uiTypeValue, 0, 0) is built by SkillSlot::vfunc_8: IsDisabled, GetHotkey(0)
        // (FindKeyByQuickSlot(0, 0) for index 0), the cooldown's total and remaining time, fixed
        var g = LapenshardOpen();
        var keys = new KeyTable(packs, "en");
        keys.LoadDefaultKeys();
        int key = keys.FindKeyByQuickSlot(0, 0);
        Assume.That(key, Is.Not.Zero, "DefaultKey.xml binds the first quick slot");
        g.Upper.Model.Keys = keys; // the bar loads into the same model
        var w = new SlotWorld { Tables = tables.Skills, HasPc = false };
        g.Bar.SlotWorld = () => w;
        g.List.Apply(LapenshardAdd(g, 7));
        g.Upper.Damaged(g.Boss.ObjectId, 1, 1);
        object Slot() => g.Bar.GetBinding(LapenshardShieldBarController.BindName);
        double Num(string f) => Rt.ToNumber(g.Host.Get(Slot(), f));
        Assert.That(Rt.ToString(g.Host.Get(Slot(), "iconPath")), Is.EqualTo(tables.Skills.GetSkillData(60300114).Icon));
        Assert.That((Num("grayColor"), Num("disableDrag"), Num("totalTime"), Num("remainTime")), Is.EqualTo((1d, 1d, 0d, 0d)),
            "no local player: IsDisabled 1, no cooldown");
        Assert.That(Rt.ToString(g.Host.Get(Slot(), "shortcutKey")), Is.EqualTo(keys.GetKeyName(key)).And.Not.Empty, "the first quick slot's key");
        Assert.That(Rt.ToString(g.Host.Get(Slot(), "cooldownSecStr")), Is.EqualTo(tables.Common("s_word_sec")));

        w.HasPc = true;
        w.CooldownRemain = (id, _) => id == 60300114 ? 3f : 0f;
        // vfunc_8 zeroes both times of a skill whose condition has no useCoolDownShowUI (skillslot.cpp:801-805)
        bool shows = tables.Skills.GetSkillData(60300114).Condition.UseCoolDownShowUI;
        Assert.That(Num("remainTime"), Is.EqualTo(shows ? 3d : 0d), "the skill's cooldown left, shown only with useCoolDownShowUI");
        Assert.That(Num("grayColor"), Is.EqualTo(new SkillSlotState(w, 60300114, 0, 0).IsDisabled(key) ? 1d : 0d), "IsDisabled(GetHotkey) of the same world");
        Assert.That(g.Host.RT.Errors, Is.Empty);
    }

    /// <summary>FUN_140c5f9e0's "{0:02}:{1:02}" of a span past the end: fmt counts the minus sign in the width of two.</summary>
    [Test, GameData]
    public void ATimeLeftPastTheEndIsWrittenTheClientsWay()
    {
        var g = LapenshardOpen();
        g.List.Apply(LapenshardAdd(g, 7));
        g.Upper.Damaged(g.Boss.ObjectId, 1, 1);
        Assert.That(g.Bar.RemainText(), Is.EqualTo("00:15"));
        g.Server += 18_000;
        Assert.That(g.Bar.RemainText(), Is.EqualTo("00:-3"), "3 s past the end");
        g.Server += 72_000;
        Assert.That(g.Bar.RemainText(), Is.EqualTo("-1:-15"), "75 s past the end");
    }

    [Test, GameData]
    public void AHitOnAnotherActorHidesTheLapenshardBarAndAnEmptyShieldEndsAtOnce()
    {
        var g = LapenshardOpen();
        g.List.Apply(LapenshardAdd(g, 7));
        g.Upper.Damaged(g.Boss.ObjectId, 1, 1);
        Assert.That(g.Bar.IsLoaded, Is.True);
        g.Upper.Damaged(g.Boss.ObjectId, 1, 1);
        Assert.That((g.Loads, g.Closes), Is.EqualTo((1, 0)), "the same effect again: SetBuff does nothing");

        // another boss without a shield effect takes the bar: the loaded bar holds another effect, so it is hidden
        var other = TrackedNpc(g.Upper, 31, 4, boss: true);
        g.Upper.Damaged(other.ObjectId, 1, 1);
        Assert.That((g.Bar.IsLoaded, g.Closes), Is.EqualTo((false, 1)));

        // back to the boss: loaded and opened again; an empty shield's end (end(0)) unloads at once (onEnd)
        g.Upper.Damaged(g.Boss.ObjectId, 1, 1);
        Assert.That((g.Bar.IsLoaded, g.Loads), Is.EqualTo((true, 2)));
        g.List.Apply(new BuffPacket(BuffPacket.Modify, g.Boss.ObjectId, 7, g.Boss.ObjectId, BuffPacket.ModifyValue, null, 0));
        var host = g.Host;
        g.List.Apply(StripRemove(g.Boss.ObjectId, 7));
        Assert.That((g.Bar.IsLoaded, g.Closes), Is.EqualTo((false, 2)));
        Assert.That(host.RT.Errors, Is.Empty);
    }

    /// <summary>
    /// Effect 62100016 has an empty icon (ShowIcon is false on both data sets), so UIUpperHpBar::AddBuff never adds a strip
    /// for the boss. When FieldRemoveNpc untracks the boss (UIUpperHpBar::vfunc_o70_2) and then runs PCBase::vfunc_15
    /// (AdditionalCliList::ClearAll, worldservice_1.cpp:3215-3216), UpperHpBarController.RemoveBuff must still reach
    /// PlayEnd() (uiupperhpbar.cpp:160-170) and unload the bar.
    /// </summary>
    [Test, GameData]
    public void AnUntrackedBossWithOnlyAnIconlessShieldStillEndsTheLapenshardBarWhenItsBuffsClear()
    {
        var g = LapenshardOpen();
        g.List.Apply(LapenshardAdd(g, 7));
        g.Upper.Damaged(g.Boss.ObjectId, 1, 1);
        Assert.That(g.Bar.IsLoaded, Is.True);
        Assert.That(g.Upper.StripOf(g.Boss.ObjectId), Is.Null, "62100016 has no icon so no buff strip exists");

        // FieldRemoveNpc: vfunc_o70_2 untracks, then PCBase::vfunc_15 runs ClearAll (worldservice_1.cpp:3215-3216)
        g.Upper.Untrack(g.Boss.ObjectId);
        g.List.ClearAll();
        Assert.That(g.Bar.Ended, Is.True, "RemoveBuff must still call PlayEnd on the iconless shield");
        var host = g.Host;
        for (int i = 0; i < 200 && g.Closes == 0; i++) host.Player.Tick();
        Assert.That((g.Closes, g.Bar.IsLoaded, g.Bar.Buff), Is.EqualTo((1, false, (AdditionalBuff)null)));
        Assert.That(host.RT.Errors, Is.Empty);
    }

    /// <summary>
    /// Field unload order (WorldService::FUN_141bbc580, worldservice_1.cpp:10019-10075): RemoveAllBuffDisplays (:10019),
    /// then <see cref="FieldBuffUnload.UnloadField"/> runs PCBase::vfunc_15 -> ClearAll (:10029-10035) while npcBuffs and
    /// remote are still live so <see cref="UpperHpBarController.ShieldOf"/> resolves the shield, before clearing the maps,
    /// dropping remote state, and calling UntrackAll (:10071-10075).
    /// </summary>
    [Test, GameData]
    public void AFieldUnloadClearsTheBossBuffsBeforeUntrackAllAndEndsTheLapenshardBar()
    {
        var g = LapenshardOpen();
        var npcBuffs = new Dictionary<int, AdditionalBuffList> { [g.Boss.ObjectId] = g.List };
        bool remoteCleared = false;
        g.Upper.ShieldOf = id => !remoteCleared && npcBuffs.TryGetValue(id, out var l) ? l.ShieldBuff : null;
        g.List.Apply(LapenshardAdd(g, 7));
        g.Upper.Damaged(g.Boss.ObjectId, 1, 1);
        Assert.That(g.Bar.IsLoaded, Is.True);

        g.Upper.RemoveAllBuffDisplays();
        FieldBuffUnload.UnloadField(npcBuffs, Array.Empty<AdditionalBuffList>(), () => remoteCleared = true, g.Upper);
        Assert.That(npcBuffs, Is.Empty);
        Assert.That(remoteCleared, Is.True);
        Assert.That(g.Bar.Ended, Is.True);
        var host = g.Host;
        for (int i = 0; i < 200 && g.Closes == 0; i++) host.Player.Tick();
        Assert.That((g.Closes, g.Bar.IsLoaded, g.Bar.Buff), Is.EqualTo((1, false, (AdditionalBuff)null)));
        Assert.That(host.RT.Errors, Is.Empty);
    }

    /// <summary>
    /// A non-boss mob (class 1, OwnerIsBoss false) with a non-category-9 shield buff (62100016, Category 0, ShieldUiType 3):
    /// KeepShield (additionalcli_2.cpp:220-234) and UpperHpBarController.Hit (uiupperhpbar.cpp:330-338) open the bar without
    /// checking OnTargetPanels, so RemoveBuffUI must also clear it on buff remove and on npc buff drop (Untrack + ClearAll).
    /// </summary>
    [Test, GameData]
    public void NonBossNonCategory9ShieldBuffClearsOnRemoveAndNpcBuffDrop()
    {
        var g = LapenshardOpen(npcClass: 1, boss: false);
        Assert.That(tables.Additional.GetLevel(62100016, 1)?.Parent?.Category, Is.Not.EqualTo(9));

        // Open via Hit, then buff Remove clears it
        g.List.Apply(LapenshardAdd(g, 7));
        g.Upper.Damaged(g.Boss.ObjectId, 1, 1);
        Assert.That((g.Bar.IsLoaded, g.Bar.Buff?.Key), Is.EqualTo((true, 7)));
        g.List.Apply(StripRemove(g.Boss.ObjectId, 7));
        Assert.That(g.Bar.Ended, Is.True, "RemoveBuffUI must reach UpperBar.RemoveBuff for a non-boss, non-category-9 shield");
        var host1 = g.Host;
        for (int i = 0; i < 200 && g.Closes == 0; i++) host1.Player.Tick();
        Assert.That((g.Closes, g.Bar.IsLoaded, g.Bar.Buff), Is.EqualTo((1, false, (AdditionalBuff)null)));

        // Reopen via KeepShield (target bar already holds the mob), then FieldRemoveNpc (Untrack + ClearAll / DropNpcBuffs)
        g.Upper.Damaged(g.Boss.ObjectId, 1, 1);
        g.List.Apply(LapenshardAdd(g, 8));
        Assert.That((g.Bar.IsLoaded, g.Bar.Buff?.Key), Is.EqualTo((true, 8)));
        g.Upper.Untrack(g.Boss.ObjectId);
        g.List.ClearAll();
        Assert.That(g.Bar.Ended, Is.True, "DropNpcBuffs ClearAll must end the shield bar for a non-boss mob");
        var host2 = g.Host;
        for (int i = 0; i < 200 && g.Closes == 1; i++) host2.Player.Tick();
        Assert.That((g.Closes, g.Bar.IsLoaded, g.Bar.Buff), Is.EqualTo((2, false, (AdditionalBuff)null)));
        Assert.That(host1.RT.Errors, Is.Empty);
        Assert.That(host2.RT.Errors, Is.Empty);
    }

    /// <summary>
    /// Field unload (CUIService::FUN_141adad20(0x620001d) -> FUN_141add0b0(0x4f73), uiservice.cpp:896): a non-boss,
    /// non-category-9 mob's shield bar hides immediately on FieldBuffUnload.UnloadField, even without waiting for an end tween
    /// or when npcBuffs is already empty.
    /// </summary>
    [Test, GameData]
    public void NonBossNonCategory9ShieldBuffHidesImmediatelyOnFieldUnload()
    {
        var g = LapenshardOpen(npcClass: 1, boss: false);
        var npcBuffs = new Dictionary<int, AdditionalBuffList> { [g.Boss.ObjectId] = g.List };
        bool remoteCleared = false;
        g.Upper.ShieldOf = id => !remoteCleared && npcBuffs.TryGetValue(id, out var l) ? l.ShieldBuff : null;
        g.List.Apply(LapenshardAdd(g, 7));
        g.Upper.Damaged(g.Boss.ObjectId, 1, 1);
        Assert.That(g.Bar.IsLoaded, Is.True);

        g.Upper.RemoveAllBuffDisplays();
        FieldBuffUnload.UnloadField(npcBuffs, Array.Empty<AdditionalBuffList>(), () => remoteCleared = true, g.Upper);
        Assert.That((g.Closes, g.Bar.IsLoaded, g.Bar.Buff), Is.EqualTo((1, false, (AdditionalBuff)null)),
            "UnloadField / UntrackAll must hide 0x4f73 immediately (uiservice.cpp:896)");

        // Even with an empty buff map, UntrackAll still hides a loaded shield bar on field leave
        var mob2 = TrackedNpc(g.Upper, 31, 1, boss: false);
        var list2 = new AdditionalBuffList(tables.Additional.GetLevel)
        {
            OwnerIsNpc = true, OwnerIsBoss = false, UpperBar = () => g.Upper, UpperTargetId = 1, LapenshardBar = () => g.Bar,
            ServerTick = () => g.Server,
        };
        g.Upper.ShieldOf = id => id == mob2.ObjectId ? list2.ShieldBuff : null;
        list2.Apply(new BuffPacket(BuffPacket.Add, mob2.ObjectId, 9, mob2.ObjectId, 0, new BuffState(g.Server, g.Server + 15000, 62100016, 1, 1, 1), 95000));
        g.Upper.Damaged(mob2.ObjectId, 1, 1);
        Assert.That(g.Bar.IsLoaded, Is.True);
        FieldBuffUnload.UnloadField(new Dictionary<int, AdditionalBuffList>(), Array.Empty<AdditionalBuffList>(), null, g.Upper);
        Assert.That((g.Closes, g.Bar.IsLoaded, g.Bar.Buff), Is.EqualTo((2, false, (AdditionalBuff)null)));
    }

    /// <summary>Untracking the owner whose shield bar is open hides the bar when no matching shield buff remains to play its end.</summary>
    [Test, GameData]
    public void UntrackingOwnerWithoutMatchingShieldHidesLapenshardBar()
    {
        var g = LapenshardOpen(npcClass: 1, boss: false);
        bool hasShield = true;
        g.Upper.ShieldOf = id => hasShield && id == g.Boss.ObjectId ? g.List.ShieldBuff : null;
        g.List.Apply(LapenshardAdd(g, 7));
        g.Upper.Damaged(g.Boss.ObjectId, 1, 1);
        Assert.That(g.Bar.IsLoaded, Is.True);

        hasShield = false;
        g.Upper.Untrack(g.Boss.ObjectId);
        Assert.That((g.Closes, g.Bar.IsLoaded, g.Bar.Buff), Is.EqualTo((1, false, (AdditionalBuff)null)));
    }

    sealed class UpperBuffRecorder : IUpperBuffPanel
    {
        public readonly List<(int OwnerId, int Key)> Removed = new();
        public int CurrentId => 0;
        public void AddBuff(AdditionalBuff buff) { }
        public void UpdateBuff(AdditionalBuff buff) { }
        public void RemoveBuff(int ownerId, int key) => Removed.Add((ownerId, key));
    }

    /// <summary>
    /// RemoveBuffUI must not call UpperBar.RemoveBuff when a non-shield buff has null LevelData (lifted int? != 0 is true
    /// for null) or when the list belongs to the local player (OwnerMine).
    /// </summary>
    [Test, GameData]
    public void RemovingBuffWithNullLevelDataOrOwnOwnerDoesNotNotifyUpperBar()
    {
        var upper = new UpperBuffRecorder();

        // 1. Non-boss NPC non-shield buff with LevelData cleared to null must not trigger UpperBar.RemoveBuff.
        var npcList = new AdditionalBuffList((_, _) => new AdditionalLevelData())
        {
            OwnerIsNpc = true,
            OwnerIsBoss = false,
            UpperBar = () => upper,
        };
        npcList.Apply(new BuffPacket(BuffPacket.Add, 40, 12, 40, 0, new BuffState(0, 10000, 1, 1, 1, 1), 0));
        var b = npcList.Find(12);
        Assert.That(b, Is.Not.Null);
        b.LevelData = null;
        npcList.ClearAll();
        Assert.That(upper.Removed, Is.Empty, "null LevelData must not spuriously notify UpperBar.RemoveBuff");

        // 2. Local player's own buff list (OwnerIsMyPc) must route only to Strip, never UpperBar.RemoveBuff.
        var ownList = new AdditionalBuffList(tables.Additional.GetLevel)
        {
            OwnerIsMyPc = true,
            UpperBar = () => upper,
        };
        ownList.Apply(new BuffPacket(BuffPacket.Add, 1, 13, 1, 0, new BuffState(0, 10000, 62100016, 1, 1, 1), 95000));
        ownList.Apply(StripRemove(1, 13));
        Assert.That(upper.Removed, Is.Empty, "OwnerMine shield buff removal must not notify UpperBar.RemoveBuff");
    }

    static string ClientFormatOf(string key, string arg) => Ms2.Quest.ClientFormat.Format(tables.Common(key) ?? "", arg);
}

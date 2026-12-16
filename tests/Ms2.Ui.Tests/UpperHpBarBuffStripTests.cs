using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The target bar's buff strips (UIUpperHpBar::AddBuff / UpdateBuff / RemoveBuff, uiupperhpbar.cpp:363-365, and
/// UpperHpBarEntity::AddBuff :110-133): an npc's list reaches the bar through AdditionalCliList::AddBuffUI / UpdateBuffUI /
/// RemoveBuffUI when the npc is a boss or the effect's category is 9 (FUN_140973680, additionalcli_2.cpp:1192-1213).
/// </summary>
public partial class HudTests
{
    sealed class UpperPanelRecorder : IUpperBuffPanel
    {
        public readonly List<string> Calls = new();
        public void AddBuff(AdditionalBuff b) => Calls.Add($"add {b.OwnerId} {b.Key}");
        public void UpdateBuff(AdditionalBuff b) => Calls.Add($"update {b.OwnerId} {b.Key}");
        public void RemoveBuff(int ownerId, int key) => Calls.Add($"remove {ownerId} {key}");
        public int CurrentId { get; set; }
    }

    const uint StripPlain = 1, StripCategory9 = 2;

    /// <summary>Two shown effects with an icon: effect 1 of category 0, effect 2 of category 9.</summary>
    static AdditionalLevelData StripLevel(uint id, ushort level) => id switch
    {
        StripPlain => new AdditionalLevelData { Level = level, IconOnOff = 1, Icon = "a.png", Parent = new AdditionalData { Id = id } },
        StripCategory9 => new AdditionalLevelData { Level = level, IconOnOff = 1, Icon = "b.png", Parent = new AdditionalData { Id = id, Category = 9 } },
        _ => null,
    };

    static BuffPacket StripAdd(int owner, int key, uint id, int count = 1) =>
        new(BuffPacket.Add, owner, key, owner, 0, new BuffState(0, 0, id, 1, count, 1), 0);
    static BuffPacket StripModify(int owner, int key, uint id, int count) =>
        new(BuffPacket.Modify, owner, key, owner, BuffPacket.ModifyState, new BuffState(0, 0, id, 1, count, 1), null);
    static BuffPacket StripRemove(int owner, int key) => new(BuffPacket.Remove, owner, key, owner, 0, null, null);

    [Test]
    public void NpcBuffsReachTheTargetBarForABossOrACategory9Effect()
    {
        // AddBuffUI / RemoveBuffUI: another owner's effect goes to UIUpperHpBar when FUN_140973680 holds (a boss, or category 9);
        // UpdateBuffUI (additionalcli_1.cpp:556-580) updates the bar only for a boss
        var r = new UpperPanelRecorder();
        var boss = new AdditionalBuffList(StripLevel) { OwnerIsNpc = true, OwnerIsBoss = true, UpperBar = () => r };
        boss.Apply(StripAdd(30, 1, StripPlain));
        boss.Apply(StripModify(30, 1, StripPlain, 2));
        boss.Apply(StripRemove(30, 1));
        Assert.That(r.Calls, Is.EqualTo(new[] { "add 30 1", "update 30 1", "remove 30 1" }), "a boss's effect");

        r.Calls.Clear();
        var mob = new AdditionalBuffList(StripLevel) { OwnerIsNpc = true, UpperBar = () => r };
        mob.Apply(StripAdd(10, 2, StripPlain));
        mob.Apply(StripModify(10, 2, StripPlain, 2));
        mob.Apply(StripRemove(10, 2));
        Assert.That(r.Calls, Is.Empty, "a normal npc's category 0 effect stays off the bar");
        mob.Apply(StripAdd(10, 3, StripCategory9));
        mob.Apply(StripModify(10, 3, StripCategory9, 2));
        mob.Apply(StripRemove(10, 3));
        Assert.That(r.Calls, Is.EqualTo(new[] { "add 10 3", "remove 10 3" }), "a category 9 effect of a normal npc: no update (not a boss)");

        r.Calls.Clear();
        var pc = new AdditionalBuffList(StripLevel) { UpperBar = () => r };
        pc.Apply(StripAdd(50, 4, StripCategory9));
        pc.Apply(StripRemove(50, 4));
        Assert.That(r.Calls, Is.Empty, "another PC outside PK and PvP");
        var own = new AdditionalBuffList(StripLevel) { OwnerIsMyPc = true, UpperBar = () => r };
        own.Apply(StripAdd(1, 5, StripCategory9));
        own.Apply(StripRemove(1, 5));
        Assert.That(r.Calls, Is.Empty, "the own PC's effects go to the main player info only");
    }

    /// <summary><see cref="Load"/> with the controller's libraries (the root movie's classes the client finds by name).</summary>
    static UiHost LoadWithLibraries(UiController c, UiModel m)
    {
        var (rt, p) = src.Open(c.Movie, r => r.Budget = 20_000_000, c.Libraries);
        p.StageW = 1920; p.StageH = 1080;
        var h = new UiHost(p, c, m);
        Assert.That(h.Load(), Is.True, c.Movie + " load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 30; i++) p.Tick();
        return h;
    }

    static (double X, double Y) XY(UiHost h, object o) => (Rt.ToNumber(h.Get(o, "x")), Rt.ToNumber(h.Get(o, "y")));

    [Test, GameData]
    public void UpperHpBarBossStripSitsInTheGaugeAtTheBossPositions()
    {
        const int self = 1;
        var c = new UpperHpBarController { LocalTargetId = self };
        var h = LoadWithLibraries(c, Model());
        var boss = TrackedNpc(c, 30, 4, boss: true);
        var list = new AdditionalBuffList(StripLevel) { OwnerIsNpc = true, OwnerIsBoss = true, UpperBar = () => c, UpperTargetId = self };

        // before the boss slot has its clip the effect waits in m_pending (UpperHpBarEntity::AddBuff :112)
        list.Apply(StripAdd(boss.ObjectId, 7, StripPlain));
        Assert.That(c.PendingKeysOf(boss.ObjectId), Is.EquivalentTo(new[] { 7 }));
        Assert.That(c.StripOf(boss.ObjectId), Is.Null);

        // the first hit sets the clip (SetClip :110): the pending effect goes into the boss's strip
        c.Damaged(boss.ObjectId, self, self);
        Assert.That(c.PendingKeysOf(boss.ObjectId), Is.Empty);
        var strip = c.StripOf(boss.ObjectId);
        Assert.That(strip, Is.Not.Null);
        Assert.That(c.BuffKeysOf(boss.ObjectId), Is.EquivalentTo(new[] { 7 }));
        Assert.That((strip.Max, strip.Columns), Is.EqualTo((15, 0x14)), "SetMax(0xf); the boss slot keeps the default columns");
        Assert.That(XY(h, strip.ContainerA), Is.EqualTo((72.0, -32.0)), "kind 1 posA (0x48, -32)");
        Assert.That(XY(h, strip.ContainerB), Is.EqualTo((72.0, 86.0)), "kind 1 posB (0x48, 0x56)");
        var gauge = h.Get(c.ShownClip, "m_gauge");
        Assert.That(h.Get(h.Get(strip.ContainerA, "parent"), "parent"), Is.SameAs(gauge), "the strip's clip is a child of m_gauge");

        // the shown id's strip updates per frame (UpdateHp :176): the effect's clip goes into a container
        c.Process();
        h.Player.Tick();
        Assert.That(Rt.ToNumber(h.Get(strip.ContainerA, "numChildren")) + Rt.ToNumber(h.Get(strip.ContainerB, "numChildren")), Is.EqualTo(1));

        list.Apply(StripModify(boss.ObjectId, 7, StripPlain, 3));
        Assert.That(c.BuffKeysOf(boss.ObjectId), Is.EquivalentTo(new[] { 7 }), "an update keeps the effect");
        list.Apply(StripRemove(boss.ObjectId, 7));
        Assert.That(c.BuffKeysOf(boss.ObjectId), Is.Empty, "the remove drops it");
        Assert.That(h.RT.Errors, Is.Empty);
    }

    [Test, GameData]
    public void UpperHpBarStripsTakeTheSlotPositionsAndOnlyTheShownNpcsStripShows()
    {
        const int self = 1;
        var c = new UpperHpBarController { LocalTargetId = self };
        var h = LoadWithLibraries(c, Model());
        // two normal npcs share the normal slot (kind 3): (0x2e, -42) / (0x2e, 0x34); after setHP only the shown id's strip is
        // visible (FUN_141b4b860 :203)
        var a = TrackedNpc(c, 10, 1);
        var b = TrackedNpc(c, 11, 2);
        c.Damaged(a.ObjectId, self, self);
        new AdditionalBuffList(StripLevel) { OwnerIsNpc = true, UpperBar = () => c, UpperTargetId = self }.Apply(StripAdd(a.ObjectId, 2, StripCategory9));
        new AdditionalBuffList(StripLevel) { OwnerIsNpc = true, UpperBar = () => c, UpperTargetId = self }.Apply(StripAdd(b.ObjectId, 3, StripCategory9));
        var sa = c.StripOf(a.ObjectId);
        var sb = c.StripOf(b.ObjectId);
        Assert.That(XY(h, sa.ContainerA), Is.EqualTo((46.0, -42.0)));
        Assert.That(XY(h, sa.ContainerB), Is.EqualTo((46.0, 52.0)));
        c.Damaged(b.ObjectId, self, self);
        Assert.That(((AsDisplayObject)h.Get(sa.ContainerA, "parent")).IsVisible, Is.False, "the other npc's strip is hidden");
        Assert.That(((AsDisplayObject)h.Get(sb.ContainerA, "parent")).IsVisible, Is.True, "the shown npc's strip");

        // kind 0 (the accumulated-damage slot): (0x5c, 0x5a) / (0x1a6, 0x5a), 7 columns
        var accum = TrackedNpc(c, 40, 1, tag5: true);
        c.Damaged(accum.ObjectId, self, self);
        new AdditionalBuffList(StripLevel) { OwnerIsNpc = true, UpperBar = () => c, UpperTargetId = self }.Apply(StripAdd(accum.ObjectId, 1, StripCategory9));
        var s0 = c.StripOf(accum.ObjectId);
        Assert.That((s0.Max, s0.Columns), Is.EqualTo((15, 7)));
        Assert.That(XY(h, s0.ContainerA), Is.EqualTo((92.0, 90.0)));
        Assert.That(XY(h, s0.ContainerB), Is.EqualTo((422.0, 90.0)));

        // the buff option filters an npc's debuffs (SetFilter with DisplayOnlyMyEffectToMonster, FUN_141b4ceb0)
        c.SetBuffFilter(true);
        Assert.That((sa.Filter, sb.Filter, s0.Filter), Is.EqualTo((true, true, true)));

        // the field move takes the strips out of m_gauge and keeps them (RemoveBuffDisplays, FUN_141b4d0a0)
        c.RemoveAllBuffDisplays();
        Assert.That(Rt.IsNullish(h.Get(h.Get(sb.ContainerA, "parent"), "parent")), Is.True);
        Assert.That(c.StripOf(b.ObjectId), Is.SameAs(sb));
        Assert.That(h.RT.Errors, Is.Empty);
    }

    [Test, GameData]
    public void ANpcThatLeftHasItsStripEmptiedAndItsLapenshardShieldEnded()
    {
        // FieldRemoveNpc untracks the npc (UIUpperHpBar::vfunc_o70_2) before its list's ClearAll; the client's RemoveBuffUI hands
        // RemoveBuff the owner itself (uiupperhpbar.cpp:155-170), so the strip still loses the effects and the shown shield
        // effect still ends the lapenshard shield bar (GetShield is cleared last, additionalcli_2.cpp:470)
        const int self = 1;
        var c = new UpperHpBarController { LocalTargetId = self };
        LoadWithLibraries(c, Model());
        var boss = TrackedNpc(c, 30, 4, boss: true);
        var lapenshard = new LapenshardRecorder { IsLoaded = true };
        c.Lapenshard = lapenshard;
        AdditionalBuffList list = null;
        c.ShieldOf = id => id == boss.ObjectId ? list?.ShieldBuff : null;
        list = new AdditionalBuffList((id, lv) => id == 9 ? LapenshardLevel(LapenshardShield, lv) : StripLevel(id, lv))
        {
            OwnerIsNpc = true, OwnerIsBoss = true, UpperBar = () => c, UpperTargetId = self, LapenshardBar = () => lapenshard,
        };
        c.Damaged(boss.ObjectId, self, self);
        list.Apply(StripAdd(boss.ObjectId, 7, StripPlain));
        list.Apply(StripAdd(boss.ObjectId, 8, 9));
        Assert.That(lapenshard.Calls, Is.EqualTo(new[] { "set 8" }), "the shown boss's shield effect");
        var strip = c.StripOf(boss.ObjectId);
        Assert.That(strip.Keys, Does.Contain(7));

        c.Untrack(boss.ObjectId);
        list.ClearAll();
        Assert.That(strip.Keys, Is.Empty, "the left npc's strip lost its effects");
        Assert.That(lapenshard.Calls, Is.EqualTo(new[] { "set 8", "end" }), "its shield effect ended the lapenshard shield bar");
    }

    [Test, GameData]
    public void AShownStripsFrameAllocatesNothingOnceItsEffectsSettled()
    {
        // UpdateHp (:176) runs the shown actor's ASEffectManager::Update every frame: once its effects are attached and ended
        // (nothing timed), a frame allocates nothing
        const int self = 1;
        uint tick = 10_000;
        var c = new UpperHpBarController { LocalTargetId = self, TickMs = () => tick };
        LoadWithLibraries(c, Model());
        var boss = TrackedNpc(c, 30, 4, boss: true);
        var list = new AdditionalBuffList(StripLevel) { OwnerIsNpc = true, OwnerIsBoss = true, UpperBar = () => c, UpperTargetId = self, ServerTick = () => 9_000 };
        c.Damaged(boss.ObjectId, self, self);
        for (int k = 1; k <= 6; k++)
            list.Apply(new BuffPacket(BuffPacket.Add, boss.ObjectId, k, boss.ObjectId, 0, new BuffState(1_000, 2_000, StripPlain, 1, 1, 1), 0));
        tick += 1_000;
        var strip = c.StripOf(boss.ObjectId);
        for (int i = 0; i < 5; i++) strip.Update();
        long bytes = Alloc.Least(() => { for (int i = 0; i < 200; i++) strip.Update(); });
        Assert.That(bytes, Is.LessThan(512), "200 frames of a strip of 6 ended effects");
    }

    [Test, GameData]
    public void BossStripShowsOverflowBadgePast15AndFiltersRaidVsPersonalDebuffs()
    {
        const int self = 1, otherPc = 2;
        uint tick = 1000;
        var c = new UpperHpBarController { LocalTargetId = self, TickMs = () => tick };
        var h = LoadWithLibraries(c, Model());
        var boss = TrackedNpc(c, 30, 4, boss: true);
        var ally = c.Track(otherPc);
        ally.IsPc = true;

        var raidDebuff = new AdditionalLevelData
        {
            Level = 1, IconOnOff = 1, Icon = "r.png",
            SpecialAbilities = new Dictionary<int, int> { [123] = -100 },   // nddRate defense shred
            Parent = new AdditionalData { Id = 9001, IsDebuff = true },
        };
        var personalDot = new AdditionalLevelData
        {
            Level = 1, IconOnOff = 1, Icon = "d.png",
            DotCondition = 1, IntervalTick = 1000,
            Parent = new AdditionalData { Id = 9002, IsDebuff = true },
        };
        AdditionalLevelData Lookup(uint id, ushort lv) => id == 9001 ? raidDebuff : personalDot;

        var list = new AdditionalBuffList(Lookup) { OwnerIsNpc = true, OwnerIsBoss = true, UpperBar = () => c, UpperTargetId = self, ServerTick = () => 1000 };
        c.Damaged(boss.ObjectId, self, self);

        // 1 own personal DoT, 1 ally raid debuff, 1 boss-cast debuff, and 14 ally personal DoTs = 17 debuffs total (+2 overflow past Max 15)
        list.Apply(new BuffPacket(BuffPacket.Add, boss.ObjectId, 1, self, 0, new BuffState(1000, 61000, 9002, 1, 1, 1), 0));
        list.Apply(new BuffPacket(BuffPacket.Add, boss.ObjectId, 2, otherPc, 0, new BuffState(1000, 61000, 9001, 1, 1, 1), 0));
        list.Apply(new BuffPacket(BuffPacket.Add, boss.ObjectId, 3, boss.ObjectId, 0, new BuffState(1000, 61000, 9002, 1, 1, 1), 0));
        for (int k = 4; k <= 17; k++)
            list.Apply(new BuffPacket(BuffPacket.Add, boss.ObjectId, k, otherPc, 0, new BuffState(1000, 61000, 9002, 1, 1, 1), 0));

        var strip = c.StripOf(boss.ObjectId);
        strip.Update();
        var debuffClips = ((AsContainer)strip.ContainerB).Children;
        Assert.That(debuffClips.Count(x => x.visible), Is.EqualTo(15), "Default (All): shows 15 debuffs");
        Assert.That(strip.DebuffOverflow, Is.EqualTo(2), "17 debuffs -> +2 overflow");
        Assert.That(strip.DebuffOverflowBadge?.Text, Is.EqualTo("+2"));
        Assert.That(strip.DebuffOverflowBadge?.visible, Is.True);

        // MineOnly: shows only key 1 (own), overflow clears
        c.SetBuffFilterOverride(Ms2.Formats.Options.CombatOptions.BossDebuffFilterMode.MineOnly);
        strip.Update();
        Assert.That(debuffClips.Count(x => x.visible), Is.EqualTo(1), "MineOnly: only own debuff");
        Assert.That(strip.DebuffOverflow, Is.EqualTo(0));
        Assert.That(strip.DebuffOverflowBadge?.visible, Is.False);

        // MineAndRaid: shows key 1 (own) + key 2 (ally defense shred) + key 3 (boss self-cast mechanic) = 3, hides 14 ally personal DoTs
        c.SetBuffFilterOverride(Ms2.Formats.Options.CombatOptions.BossDebuffFilterMode.MineAndRaid);
        strip.Update();
        Assert.That(debuffClips.Count(x => x.visible), Is.EqualTo(3), "MineAndRaid: own + raid debuff + boss mechanic");
        Assert.That(strip.DebuffOverflow, Is.EqualTo(0));

        // All override: shows all 15 + "+2" even when Status tab BuffFilter is true
        c.SetBuffFilter(true);
        c.SetBuffFilterOverride(Ms2.Formats.Options.CombatOptions.BossDebuffFilterMode.All);
        strip.Update();
        Assert.That(debuffClips.Count(x => x.visible), Is.EqualTo(15));
        Assert.That(strip.DebuffOverflow, Is.EqualTo(2));

        // Default: falls back to Status tab BuffFilter (true -> MineOnly)
        c.SetBuffFilterOverride(Ms2.Formats.Options.CombatOptions.BossDebuffFilterMode.Default);
        strip.Update();
        Assert.That(debuffClips.Count(x => x.visible), Is.EqualTo(1));
        Assert.That(h.RT.Errors, Is.Empty);
    }
}

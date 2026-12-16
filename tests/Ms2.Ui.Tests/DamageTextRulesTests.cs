using Ms2.Formats.Options;
using Ms2.Formats.Pack;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// UIDamageText's model: the names it passes the movie (GetGradeName, GetDamageValueText, GetTargetKindName,
/// FUN_141914890, FUN_1419149d0), the movie factory's picks, InsertDamageInfo's list order and counters, and the
/// UpdateNormals stacking pass.
/// </summary>
[DataFixture]
public class DamageTextRulesTests
{
    [Test]
    public void GradesAndValues()
    {
        Assert.That(new[] { 0, 1, 2, 3, 4, 5, 6, 7 }.Select(DamageTextNames.GradeName),
            Is.EqualTo(new[] { "Normal", "Critical", "Normal", "Normal", "", "Recover", "Recover", "Recover" }));
        Assert.That(DamageTextNames.ValueText(120, 0), Is.EqualTo("120"));
        Assert.That(DamageTextNames.ValueText(120, 1), Is.EqualTo("120"));
        Assert.That(DamageTextNames.ValueText(120, 5), Is.EqualTo("+120"));
        Assert.That(DamageTextNames.ValueText(120, 2), Is.EqualTo("Miss"));
        Assert.That(DamageTextNames.ValueText(120, 3), Is.EqualTo("Block"));
        Assert.That(DamageTextNames.ValueText(120, 6), Is.EqualTo(""));
        Assert.That(DamageTextNames.TargetKindName(0, true), Is.EqualTo("User"));
        Assert.That(DamageTextNames.TargetKindName(0, false), Is.EqualTo("Monster"));
        Assert.That(DamageTextNames.TargetKindName(1, true), Is.EqualTo("Monster"));
        Assert.That(DamageTextNames.GainValueText(7, 2), Is.EqualTo("+7"));
        Assert.That(DamageTextNames.GainGradeName(1), Is.EqualTo("Meso"));
        Assert.That(DamageTextNames.GainShows(2, false, false), Is.True);
        Assert.That(DamageTextNames.GainShows(1, false, true), Is.False);
        Assert.That(DamageTextNames.GainShows(0, false, true), Is.True);
        Assert.That(DamageTextNames.QuestExp(0xc1f) && DamageTextNames.QuestExp(0xc22), Is.True);
        Assert.That(DamageTextNames.QuestExp(0xc1e) || DamageTextNames.QuestExp(0xc23) || DamageTextNames.QuestExp(0), Is.False);
    }

    /// <summary>
    /// A number on another player names its target User or Monster by bUser (uidamagetext.cpp:356-372): the target's
    /// PC::vfunc_122 on a PC caster (pc.cpp:3112, pcbase.cpp:2784) and the caster's forceApplyTarget bit 2, the own PC always
    /// User. Every branch of both, with the field's pkMode on and off.
    /// </summary>
    [Test]
    public void TargetUserEveryCase()
    {
        static Ms2.Ui.Skills.HitCandidate Pc(int id, long party = 0, bool pvp = false, bool point = false, int team = 1, int fat = 0) =>
            new() { Id = id, Kind = Ms2.Ui.Skills.HitKind.Pc, Team = team, PartyId = party, PvpOnOff = pvp, PvPPoint = point, ForceApplyTarget = fat };
        string Name(Ms2.Ui.Skills.HitCandidate target, Ms2.Ui.Skills.HitCandidate caster, bool pk, bool targetMe = false, bool casterPc = true)
        {
            bool hostile = Ms2.Ui.Skills.SkillHit.PcHostile(target, caster, pk);
            return DamageTextNames.TargetKindName(DamageTextNames.TargetKind(true),
                DamageTextNames.TargetUser(targetMe, casterPc, hostile, caster.ForceApplyTarget));
        }
        var cases = new (string what, Ms2.Ui.Skills.HitCandidate target, Ms2.Ui.Skills.HitCandidate caster, bool pk, bool targetMe, bool casterPc, string name)[]
        {
            ("same team, no pk", Pc(1), Pc(2), false, false, true, "User"),
            ("forceApplyTarget 2", Pc(1), Pc(2, fat: 2), false, false, true, "Monster"),
            ("forceApplyTarget 1", Pc(1), Pc(2, fat: 1), false, false, true, "User"),
            ("forceApplyTarget 3", Pc(1), Pc(2, fat: 3), false, false, true, "Monster"),
            ("the target's forceApplyTarget is not read", Pc(1, fat: 2), Pc(2), false, false, true, "User"),
            ("other team, no pk", Pc(1, team: 0), Pc(2), false, false, true, "Monster"),
            ("other PvP point, no pk", Pc(1, point: true, team: 0), Pc(2), false, false, true, "User"),
            ("pk, no party", Pc(1), Pc(2), true, false, true, "Monster"),
            ("pk, both party 0", Pc(1, party: 0), Pc(2, party: 0), true, false, true, "Monster"),
            ("pk, same party", Pc(1, party: 7), Pc(2, party: 7), true, false, true, "User"),
            ("pk, other party", Pc(1, party: 7), Pc(2, party: 8), true, false, true, "Monster"),
            ("pk, target pvp on/off", Pc(1, pvp: true), Pc(2), true, false, true, "User"),
            ("pk, caster pvp on/off", Pc(1), Pc(2, pvp: true), true, false, true, "User"),
            ("pk, the PC itself", Pc(1), Pc(1), true, false, true, "User"),
            ("pk, a PvP point mismatch does not matter", Pc(1, point: true), Pc(2), true, false, true, "Monster"),
            ("pk, same party with forceApplyTarget 2", Pc(1, party: 7), Pc(2, party: 7, fat: 2), true, false, true, "Monster"),
            ("the own PC, hostile", Pc(1), Pc(2, fat: 2), true, true, true, "User"),
            ("a caster that is no PC", Pc(1), Pc(2, fat: 2), true, false, false, "User"),
        };
        foreach (var c in cases)
            Assert.That(Name(c.target, c.caster, c.pk, c.targetMe, c.casterPc), Is.EqualTo(c.name), c.what);
        Assert.That(DamageTextNames.TargetKindName(DamageTextNames.TargetKind(false), false), Is.EqualTo("Monster"), "an npc target");
    }

    /// <summary>
    /// UIDamageText observer mode (SetObserver / SetObservedId, uidamagetext.cpp:367-372, 386-398, 720-721):
    /// 1) bUser becomes User when m_bObserver is true and a PC caster's character id matches m_nObservedId (even if hostile or forceApplyTarget bit 2);
    /// 2) IsWithinShowDistance always passes in observer mode regardless of distance;
    /// 3) diffScale and diffAlpha from OtherDamageForm are skipped in observer mode.
    /// </summary>
    [Test]
    public void ObserverModeOverridesTargetDistanceAndOtherDamageStyle()
    {
        // bUser override: hostile PC caster normally yields Monster, but matching observedId under observer mode forces User
        Assert.That(DamageTextNames.TargetUser(false, true, true, 0, observer: false, observedId: 500, casterCharacterId: 500), Is.False);
        Assert.That(DamageTextNames.TargetUser(false, true, true, 0, observer: true, observedId: 500, casterCharacterId: 500), Is.True);
        Assert.That(DamageTextNames.TargetUser(false, true, false, 2, observer: true, observedId: 500, casterCharacterId: 500), Is.True);
        Assert.That(DamageTextNames.TargetUser(false, true, true, 0, observer: true, observedId: 500, casterCharacterId: 600), Is.False);
        Assert.That(DamageTextNames.TargetUser(false, true, true, 0, observer: true, observedId: 0, casterCharacterId: 0), Is.False);

        // IsWithinShowDistance: observer mode ignores distance cap
        Assert.That(DamageTextNames.WithinShowDistance(observer: false, targetMe: false, distance: 3000f, showDistance: 1500f), Is.False);
        Assert.That(DamageTextNames.WithinShowDistance(observer: true, targetMe: false, distance: 3000f, showDistance: 1500f), Is.True);
        Assert.That(DamageTextNames.WithinShowDistance(observer: false, targetMe: true, distance: 3000f, showDistance: 1500f), Is.True);

        // OtherDamageStyle: observer mode skips diffScale (bit 1) and diffAlpha (bit 2)
        var normalOther = DamageTextNames.OtherDamageStyle(mine: false, mySummon: false, observer: false, otherForm: 3, baseScale: 1f, otherScale: 0.7f, otherAlpha: 0.5f);
        Assert.That(normalOther, Is.EqualTo((0.7f, 0.5f)));
        var observerOther = DamageTextNames.OtherDamageStyle(mine: false, mySummon: false, observer: true, otherForm: 3, baseScale: 1f, otherScale: 0.7f, otherAlpha: 0.5f);
        Assert.That(observerOther, Is.EqualTo((1f, -1f)));
    }

    [Test]
    public void FactoryPicks()
    {
        var npc = DamageLook.For("120", "Monster", "Normal", "", "", myDamage: true);
        Assert.That((npc.Glyphs, npc.Ani, npc.Container), Is.EqualTo(("Monster", DamageAni.NpcNormal, DamageLook.MyNormal)));
        var crit = DamageLook.For("120", "Monster", "Critical", "", "7", myDamage: true);
        Assert.That((crit.Glyphs, crit.Ani, crit.CritText, crit.Container, crit.NumberSpacing),
            Is.EqualTo(("MonsterCri", DamageAni.NpcCritical, "dmg_mc_monstercri", DamageLook.MyCritical, -17)));
        var otherCrit = DamageLook.For("120", "Monster", "Critical", "User");
        Assert.That((otherCrit.CritText, otherCrit.Container), Is.EqualTo(("dmg_mc_monstercri", DamageLook.ListCritical)), "caster dropped");
        var miss = DamageLook.For("Miss", "Monster", "Normal");
        Assert.That((miss.Ani, miss.ExEffect), Is.EqualTo((DamageAni.Miss, "dmg_mc_miss_monster")));
        var block = DamageLook.For("Block", "User", "Normal");
        Assert.That((block.Ani, block.ExEffect), Is.EqualTo((DamageAni.BlockPc, "dmg_mc_block_pc")));
        Assert.That(DamageLook.For("+50", "User", "Recover").Ani, Is.EqualTo(DamageAni.Recover));
        Assert.That(DamageLook.For("", "Monster", "Recover").Glyphs, Is.Null, "no MonsterRecover array: no number");
        var meso = DamageLook.ForItem("300", "User", "Meso");
        Assert.That((meso.Glyphs, meso.Ani, meso.Container, meso.SignSpacing), Is.EqualTo(("Meso", DamageAni.Meso, DamageLook.MyNormal, -14)));
        var item = DamageLook.ForItem("+2", "User", "Item");
        Assert.That((item.Glyphs, item.Ani, item.NumberSpacing), Is.EqualTo(("Monster", DamageAni.ItemDown, -11)));
        Assert.That(DamageLook.GlyphKey('+'), Is.EqualTo("Plus"));
        Assert.That(DamageLook.GlyphKey('7'), Is.EqualTo("7"));
        Assert.That(DamageLook.GlyphKey(','), Is.Null);
    }

    sealed class Info : DamageInfo { public Info(object owner, int grade = 0) { Owner = owner; Grade = grade; } }

    static int[] Order(DamageList<Info> l, Dictionary<Info, int> ids)
    {
        var r = new List<int>();
        for (var n = l.First; n != null; n = n.Next) r.Add(ids[n.Value]);
        return r.ToArray();
    }

    [Test]
    public void AppendKeepsTheHeadAndDropsAtTheLastPosition()
    {
        var l = new DamageList<Info>();
        var a = new object();
        var e = Enumerable.Range(0, 4).Select(_ => new Info(a)).ToArray();
        var ids = e.Select((x, i) => (x, i)).ToDictionary(t => t.x, t => t.i);
        Assert.That(l.Insert(true, e[0], 1), Is.Null);
        Assert.That(l.Insert(true, e[1], 1), Is.Null);
        Assert.That(Order(l, ids), Is.EqualTo(new[] { 1, 0 }));
        Assert.That(l.Insert(true, e[2], 1), Is.SameAs(e[0]), "over: the first appended (the last position) leaves");
        Assert.That(Order(l, ids), Is.EqualTo(new[] { 2, 1 }));
        Assert.That(l.Insert(true, e[3], 1), Is.SameAs(e[1]), "the position moved to the one before");
        Assert.That(e.Select(x => x.Index), Is.EqualTo(new[] { 0, 1, 2, 3 }));
        Assert.That(l.TryCounter(a, out var c) ? c.Count : -1, Is.EqualTo(2));
    }

    [Test]
    public void InsertAfterDropsTheTailAndDecrementsRemovedOwner()
    {
        // Intentional fix over InsertDamageInfo (@0x141914da0, uidamagetext.cpp:1023): evicting the tail on !append
        // overflow decrements removed.Owner (b), not info.Owner (a), so evicted owners never leak stale counters.
        var l = new DamageList<Info>();
        object a = new(), b = new();
        var x0 = new Info(a); var x1 = new Info(b); var x2 = new Info(b); var x3 = new Info(a);
        var ids = new Dictionary<Info, int> { [x0] = 0, [x1] = 1, [x2] = 2, [x3] = 3 };
        l.Insert(true, x0, 1);
        l.Insert(false, x1, 1);
        Assert.That(Order(l, ids), Is.EqualTo(new[] { 0, 1 }), "after the last position");
        Assert.That(l.Insert(false, x2, 1), Is.SameAs(x1), "the tail leaves");
        Assert.That(Order(l, ids), Is.EqualTo(new[] { 0, 2 }));
        l.TryCounter(b, false, out var cb);
        Assert.That(cb.Count, Is.EqualTo(1), "b's counter dropped to 0 and left, then a new one for the new entry");
        Assert.That(l.Insert(false, x3, 1), Is.SameAs(x2), "b's entry was the tail");
        Assert.That(Order(l, ids), Is.EqualTo(new[] { 0, 3 }));
        Assert.That(l.TryCounter(a, false, out var ca) ? ca.Count : -1, Is.EqualTo(2), "a keeps both of its live entries");
        Assert.That(l.TryCounter(b, false, out _), Is.False, "b's counter is removed cleanly when its last entry leaves");
    }

    [Test]
    public void CounterIndexWrapsAndDecrementDrops()
    {
        var l = new DamageList<Info>(maxIndex: 3);
        var a = new object();
        var e = Enumerable.Range(0, 4).Select(_ => new Info(a)).ToArray();
        foreach (var x in e) l.Insert(true, x, 100);
        Assert.That(e.Select(x => x.Index), Is.EqualTo(new[] { 0, 1, 2, 0 }));
        l.Decrement(a, 3);
        Assert.That(l.TryCounter(a, out _), Is.True);
        l.Decrement(a, 1);
        Assert.That(l.TryCounter(a, out _), Is.False);
        l.Insert(true, new Info(a), 100);
        l.Decrement(a, -1);
        Assert.That(l.HasCounters, Is.False);
    }

    [Test]
    public void InfoClock()
    {
        var i = new Info(null);
        i.Tick(500);
        Assert.That(i.Elapsed, Is.EqualTo(0u));
        i.Begin(500);
        i.Begin(900);
        i.Tick(650);
        Assert.That((i.Elapsed, i.MayJump), Is.EqualTo((150u, true)));
        i.Tick(1501);
        Assert.That(i.Expired, Is.True);
        i.Tick(100);
        Assert.That((i.Start, i.Elapsed), Is.EqualTo((100u, 0u)), "a clock that went back restarts");
        i.State = 3;
        Assert.That(i.RemovesClipOnDrop, Is.True);
        i.State = 1;
        Assert.That(i.RemovesClipOnDrop, Is.False);
    }

    static readonly DamageTextLayout Layout = new(30, 3, 25, 35, 1000, 0.8f, 0.5f, 2500);

    [Test]
    public void LineHeights()
    {
        Assert.That(Layout.Lines(100, 0), Is.EqualTo((30, 30)));
        Assert.That(Layout.Lines(150, 2), Is.EqualTo((45, 45)));
        Assert.That(Layout.Lines(50, 3), Is.EqualTo((15, 24)));
        // Above the client's 150% cap: both mine and shrunken other-player line heights scale up proportionally.
        Assert.That(Layout.Lines(200, 0), Is.EqualTo((60, 60)));
        Assert.That(Layout.Lines(200, 1), Is.EqualTo((60, 48)));
        Assert.That(DamageTextNames.EffectiveScaleStep(100, 0), Is.EqualTo(100));
        Assert.That(DamageTextNames.EffectiveScaleStep(180, 0), Is.EqualTo(180));
        Assert.That(DamageTextNames.EffectiveScaleStep(100, 200), Is.EqualTo(200));
        Assert.That(DamageTextNames.EffectiveScaleStep(250, 0), Is.EqualTo(200));
    }

    /// <summary>
    /// Above the client's 150% cap (e.g. 200%), simultaneous normal hits and stacked critical hits each receive distinct
    /// vertical lift so enlarged numbers stay readable instead of colliding on the exact same pixel; at 100..150% the
    /// client's exact stacking rule is unchanged.
    /// </summary>
    [Test]
    public void LargeScaleStackingSeparatesSimultaneousHitsAndStackedCrits()
    {
        var a = new object();

        // 1. Three simultaneous normals (within JumpCount = 3): at 100% the two newest share lift 0; at 200% each gets its own 60px step.
        var normals = new DamageList<Info>();
        for (int i = 0; i < 3; i++) normals.Insert(true, new Info(a) { Mine = true }, 35);
        var pass100 = new DamageNormalsPass(Layout, 100, 0);
        var pass200 = new DamageNormalsPass(Layout, 200, 0);
        var lifts100 = new List<float>();
        var lifts200 = new List<float>();
        for (var n = normals.First; n != null; n = n.Next)
        {
            if (!pass100.Hidden(n.Value, normals)) lifts100.Add(pass100.Place(n.Value).Lift);
            if (!pass200.Hidden(n.Value, normals)) lifts200.Add(pass200.Place(n.Value).Lift);
        }
        Assert.That(lifts100, Is.EqualTo(new[] { 0f, 0f, 30f }), "100% keeps client stacking");
        Assert.That(lifts200, Is.EqualTo(new[] { 0f, 60f, 120f }), "200% gives every simultaneous hit its own line");

        // 2. Two stacked crits followed by a normal: P3 cascades crits vertically at all scales (60 -> 120 at 100%,
        // 120 -> 240 at 200% so the second crit's "CRITICAL!" banner never obscures the earlier crit's digits).
        var mixed = new DamageList<Info>();
        mixed.Insert(true, new Info(a) { Mine = true }, 35);
        mixed.Insert(true, new Info(a, grade: 1) { Mine = true }, 35);
        mixed.Insert(true, new Info(a, grade: 1) { Mine = true }, 35);
        var mp100 = new DamageNormalsPass(Layout, 100, 0, passId: mixed.NextPass());
        var ml100 = new List<float>();
        for (var n = mixed.First; n != null; n = n.Next)
            if (!mp100.Hidden(n.Value, mixed)) ml100.Add(mp100.Place(n.Value, mixed).Lift);
        var mp200 = new DamageNormalsPass(Layout, 200, 0, passId: mixed.NextPass());
        var ml200 = new List<float>();
        for (var n = mixed.First; n != null; n = n.Next)
            if (!mp200.Hidden(n.Value, mixed)) ml200.Add(mp200.Place(n.Value, mixed).Lift);
        Assert.That(ml100, Is.EqualTo(new[] { 60f, 120f, 0f }));
        Assert.That(ml200, Is.EqualTo(new[] { 120f, 240f, 0f }));
    }

    /// <summary>
    /// P3(a): Own and party hits on the same boss use independent counter buckets so 3+ party hits arriving right after
    /// an own hit never push the own hit outside DamageRenderCount (3) or hide it.
    /// </summary>
    [Test]
    public void PartyHitsNeverHideOwnDamageNumbersOnSameBoss()
    {
        var l = new DamageList<Info>();
        var boss = new object();
        var ownHit = new Info(boss) { Mine = true };
        l.Insert(true, ownHit, 35);
        // 5 party hits arrive on the same boss (DamageRenderCount = 3)
        var partyHits = Enumerable.Range(0, 5).Select(_ => new Info(boss) { Mine = false }).ToArray();
        foreach (var p in partyHits) l.Insert(false, p, 35);

        var pass = new DamageNormalsPass(Layout, 100, 0, passId: l.NextPass());
        Assert.That(pass.Hidden(ownHit, l), Is.False, "own hit stays visible in its own budget despite 5 party hits");
        int partyVisible = 0;
        for (var n = l.First; n != null; n = n.Next)
        {
            if (pass.Hidden(n.Value, l)) continue;
            pass.Place(n.Value, l);
            if (!n.Value.Mine) partyVisible++;
        }
        Assert.That(partyVisible, Is.EqualTo(Layout.JumpCount), "party hits still respect their own JumpCount (3)");
    }

    /// <summary>
    /// P3(b): Consecutive crits on a boss cascade vertically with distinct Y lifts (60, 120, 180, 240 at 100% scale)
    /// independently per target, cycling cleanly so long crit chains stay on screen.
    /// </summary>
    [Test]
    public void ConsecutiveCritsCascadeVerticallyPerTarget()
    {
        var l = new DamageList<Info>();
        var bossA = new object();
        var mobB = new object();
        for (int i = 0; i < 4; i++) l.Insert(true, new Info(bossA, grade: 1) { Mine = true }, 35);
        l.Insert(true, new Info(mobB, grade: 1) { Mine = true }, 35);

        var pass = new DamageNormalsPass(Layout, 100, 0, passId: l.NextPass());
        var liftsA = new List<float>();
        var liftsB = new List<float>();
        for (var n = l.First; n != null; n = n.Next)
        {
            Assert.That(pass.Hidden(n.Value, l), Is.False);
            float lift = pass.Place(n.Value, l).Lift;
            if (ReferenceEquals(n.Value.Owner, bossA)) liftsA.Add(lift);
            else liftsB.Add(lift);
        }
        Assert.That(liftsA, Is.EqualTo(new[] { 60f, 120f, 180f, 240f }), "4 consecutive crits get 4 distinct non-overlapping Y lifts");
        Assert.That(liftsB, Is.EqualTo(new[] { 60f }), "second target starts its own independent crit stack");
    }

    [Test]
    public void LargeScaleConsecutiveCritsCycleThreeSlotsBelowBossBar()
    {
        var l = new DamageList<Info>();
        var boss = new object();
        for (int i = 0; i < 4; i++) l.Insert(true, new Info(boss, grade: 1) { Mine = true }, 35);

        var pass200 = new DamageNormalsPass(Layout, 200, 0, passId: l.NextPass());
        var lifts = new List<float>();
        for (var n = l.First; n != null; n = n.Next)
        {
            Assert.That(pass200.Hidden(n.Value, l), Is.False);
            lifts.Add(pass200.Place(n.Value, l).Lift);
        }
        Assert.That(lifts, Is.EqualTo(new[] { 120f, 240f, 360f, 120f }),
            "at 200% scale, crits cycle 3 slots (120/240/360) instead of climbing to 480 behind the upper boss HP bar");
    }

    /// <summary>
    /// P3(f): Other-player crits are throttled per target (JumpCount) and under DamageRenderTotalCount so raid crit
    /// bursts cannot flood the screen, while all own crits remain visible.
    /// </summary>
    [Test]
    public void OtherPlayerCritsAreCappedWhileOwnCritsAlwaysShow()
    {
        var l = new DamageList<Info>();
        var boss = new object();
        for (int i = 0; i < 4; i++) l.Insert(true, new Info(boss, grade: 1) { Mine = true }, 50);
        for (int i = 0; i < 10; i++) l.Insert(false, new Info(boss, grade: 1) { Mine = false }, 50);

        var pass = new DamageNormalsPass(Layout, 100, 0, passId: l.NextPass());
        int ownShown = 0, otherShown = 0;
        for (var n = l.First; n != null; n = n.Next)
        {
            if (pass.Hidden(n.Value, l)) continue;
            pass.Place(n.Value, l);
            if (n.Value.Mine) ownShown++;
            else otherShown++;
        }
        Assert.That(ownShown, Is.EqualTo(4), "all own crits show");
        Assert.That(otherShown, Is.EqualTo(Layout.JumpCount), "other-player crits capped at JumpCount per target");
    }

    /// <summary>
    /// P3(d)-(e): Horizontal spread defaults off (0 offset), alternates deterministically by hit index when enabled,
    /// and ValueChars with Grouped/Compact formats allocates 0 bytes per hit.
    /// </summary>
    [Test]
    public void HorizontalSpreadAndFormattedValueCharsAllocateNothing()
    {
        for (int i = 0; i < 8; i++)
            Assert.That(DamageTextNames.HorizontalSpread(i, 0, 0, 100, enabled: false), Is.EqualTo(0f), "default off");

        var offsets = Enumerable.Range(0, 4).Select(i => DamageTextNames.HorizontalSpread(i, 0, 0, 100, enabled: true)).ToArray();
        Assert.That(offsets, Is.EqualTo(new[] { -18f, 18f, -10f, 10f }), "alternates left/right by index");
        Assert.That(DamageTextNames.HorizontalSpread(0, 1, 1, 100, enabled: true), Is.EqualTo(0f), "gains never spread");

        System.Span<char> buf = stackalloc char[32];
        Assert.That(new string(buf[..DamageTextNames.ValueChars(1_482_935, 0, buf, DamageNumberFormat.Grouped)]), Is.EqualTo("1,482,935"));
        Assert.That(new string(buf[..DamageTextNames.ValueChars(1_482_935, 1, buf, DamageNumberFormat.Compact)]), Is.EqualTo("1.48M"));
        Assert.That(new string(buf[..DamageTextNames.ValueChars(450_000, 5, buf, DamageNumberFormat.Compact)]), Is.EqualTo("+450K"));
        Assert.That(new string(buf[..DamageTextNames.ValueChars(0, 2, buf, DamageNumberFormat.Compact)]), Is.EqualTo("Miss"));

        long bytes = Alloc.Least(() =>
        {
            System.Span<char> b = stackalloc char[32];
            for (int i = 0; i < 1000; i++)
            {
                DamageTextNames.ValueChars(1_482_935 + i * 37, i % 6, b, DamageNumberFormat.Grouped);
                DamageTextNames.ValueChars(1_482_935 + i * 37, i % 6, b, DamageNumberFormat.Compact);
            }
        });
        Assert.That(bytes, Is.EqualTo(0), "formatted ValueChars must allocate 0 bytes");
    }

    [Test]
    public void NewestThreeShowAndOlderOnesLift()
    {
        var l = new DamageList<Info>();
        var a = new object();
        var e = Enumerable.Range(0, 5).Select(_ => new Info(a) { Mine = true }).ToArray();
        foreach (var x in e) l.Insert(true, x, 35);
        var pass = new DamageNormalsPass(Layout, 100, 0);
        var hidden = new List<bool>();
        var lifts = new List<float>();
        for (var n = l.First; n != null; n = n.Next)
        {
            bool h = pass.Hidden(n.Value, l);
            hidden.Add(h);
            if (!h) lifts.Add(pass.Place(n.Value).Lift);
        }
        Assert.That(hidden, Is.EqualTo(new[] { false, false, false, true, true }), "head first: indices 4, 3, 2 show");
        Assert.That(lifts, Is.EqualTo(new[] { 0f, 0f, 30f }), "behind 0, 1, 2: lifted max(0, behind - 1) lines");
    }

    [Test]
    public void CriticalLiftsTwoLinesAndTakesTheLineBehindIt()
    {
        var l = new DamageList<Info>();
        var a = new object();
        var n0 = new Info(a) { Mine = true };
        var c1 = new Info(a, grade: 1);
        l.Insert(true, n0, 35);
        l.Insert(true, c1, 35);
        c1.Begin(1); c1.Tick(500);
        n0.Begin(1); n0.Tick(500);
        var pass = new DamageNormalsPass(Layout, 100, 1);
        Assert.That(pass.Hidden(c1, l), Is.False);
        var crit = pass.Place(c1);
        Assert.That(crit, Is.EqualTo((48f, false)), "another's crit: two lines of gap x DamageOtherScale (24)");
        Assert.That(pass.Hidden(n0, l), Is.False);
        var norm = pass.Place(n0);
        Assert.That(norm, Is.EqualTo((0f, false)), "one behind, but the stacked crit takes it: behind 2 - 1 - 0 - 1 = 0");
    }

    [Test]
    [GameData]
    public void TableLayout()
    {
        var d = DataSets.Dir();
        using var packs = new PackSet(d);
        var l = DamageTextLayout.From(FeatureElements.Constants(packs));
        // the constants table of KR Live and of the restore data: DamageGap 30, DamageRenderCount 3, DamageRenderTotalCount 25,
        // DamageOtherScale 0.5, DamageOtherAlpha 0.3, DamageDistance 2500
        Assert.That(l, Is.EqualTo(new DamageTextLayout(30, 3, 25, 35, 1000, 0.5f, 0.3f, 2500f)), $"layout {l}");
    }
}

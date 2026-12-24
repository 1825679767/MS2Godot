using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using Ms2.Formats.Options;
using Ms2.Formats.World;
using Ms2.Swf;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The local player's head HP bar (<see cref="OwnHpBarState"/>; MyPC::vfunc_80 @0x141523390, mypc.cpp:1271-1278;
/// UIHpBar::Entity uihpbar.cpp:88-376; PCBase::UpdateHpBar pcbase.cpp:2300-2310; PCBase::vfunc_74 :1631-1636;
/// MyPC::vfunc_112 mypc.cpp:4912-4931; CSceneStateGame::OnStat scenestategame.cpp:9440-9442; CGameOptionStatus
/// gameoptionstruct.cpp:796,925,1021,1351,1383,1417).
/// </summary>
[DataFixture]
public class OwnHpBarStateTests
{
    [Test]
    public void OptionOffPreventsEntityCreationAndDrawingAcrossAllEvents()
    {
        var s = new OwnHpBarState();
        s.Spawn(500, 1000, inBattle: false, isDead: false, displayMyHpGauge: false);
        Assert.That(s.Created, Is.False, "hurt spawn with option off: MyPC::vfunc_80 returns null");
        Assert.That(s.Active, Is.False);
        Assert.That(s.ShouldDraw(0.016, displayMyHpGauge: false), Is.False);

        s.Stance(true, displayMyHpGauge: false);
        s.Stat(400, 1000, displayMyHpGauge: false);
        s.Hit();
        s.Stance(false, displayMyHpGauge: false);
        Assert.That(s.Created, Is.False, "stance/stat/hit with option off never creates m_spA58");
        Assert.That(s.ShouldDraw(0.016, displayMyHpGauge: false), Is.False);

        // Turning the option on alone does not materialize an entity that was never created (MyPC::vfunc_80 is lazy);
        // the next stat + stance creates, shows, and activates it.
        Assert.That(s.ShouldDraw(0.016, displayMyHpGauge: true), Is.False);
        s.Stat(400, 1000, displayMyHpGauge: true);
        Assert.That((s.Created, s.Shown, s.Active), Is.EqualTo((true, true, false)));
        s.Stance(true, displayMyHpGauge: true);
        Assert.That(s.ShouldDraw(0.016, displayMyHpGauge: true), Is.True);
    }

    [Test]
    public void RuntimeOptionToggleHidesAndShowsExistingBarAtOnce()
    {
        var s = new OwnHpBarState();
        s.Spawn(1000, 1000, inBattle: false, isDead: false, displayMyHpGauge: true);
        s.Stat(1000, 1000, displayMyHpGauge: true);
        s.Stance(true, displayMyHpGauge: true);
        Assert.That(s.ShouldDraw(0.016, displayMyHpGauge: true), Is.True, "active and shown with option on");

        // FUN_1419923f0 re-reads DisplayMyHpGauge every frame: toggling off hides immediately, toggling back on shows immediately.
        Assert.That(s.ShouldDraw(0.016, displayMyHpGauge: false), Is.False, "toggle off hides on the next frame");
        Assert.That(s.ShouldDraw(0.016, displayMyHpGauge: true), Is.True, "toggle back on shows on the next frame");

        // Even out of battle at full HP, keep-alive keeps the existing bar visible after toggling off and back on.
        s.Stance(false, displayMyHpGauge: true);
        Assert.That(s.ShouldDraw(5.0, displayMyHpGauge: false), Is.False);
        Assert.That(s.ShouldDraw(0.016, displayMyHpGauge: true), Is.True);
    }

    [Test]
    public void SpawnFullNeedsStanceAndStatWhileSpawnHurtActivatesImmediately()
    {
        // Full HP spawn (PC::vfunc_10: cur == max -> no UpdateHpBar)
        var full = new OwnHpBarState();
        full.Spawn(1000, 1000, inBattle: false, isDead: false, displayMyHpGauge: true);
        Assert.That((full.Created, full.Active, full.Shown), Is.EqualTo((false, false, false)));
        Assert.That(full.ShouldDraw(0.016, true), Is.False);

        // First OnStat at full HP (e.g., login or SP-only Stat 0x2E): entity's m_a0/m_a8 start at 0, so bChanged = 1 -> shown!
        full.Stat(1000, 1000, displayMyHpGauge: true);
        Assert.That((full.Created, full.Active, full.Shown, full.Period), Is.EqualTo((true, false, true, 2000)));
        Assert.That(full.ShouldDraw(0.016, true), Is.False, "not active until UpdateHpBar runs");

        // Battle stance change activates -> draws at full HP!
        full.Stance(true, displayMyHpGauge: true);
        Assert.That((full.Active, full.KeepAlive), Is.EqualTo((true, true)));
        Assert.That(full.ShouldDraw(0.016, true), Is.True);

        // Stance BEFORE Stat (e.g., casting a skill at full HP: UserBattle(1) then SP-only Stat with unchanged full HP):
        var stanceFirst = new OwnHpBarState();
        stanceFirst.Spawn(1000, 1000, inBattle: false, isDead: false, displayMyHpGauge: true);
        stanceFirst.Stance(true, displayMyHpGauge: true);
        Assert.That((stanceFirst.Active, stanceFirst.Shown, stanceFirst.Dirty), Is.EqualTo((true, false, true)));
        Assert.That(stanceFirst.ShouldDraw(0.016, true), Is.False, "not shown before Stat");
        // m_bc is still 1 (never drawn while hidden), so OnStat(1000, 1000) sees bChanged = 1 and sets shown = 1!
        stanceFirst.Stat(1000, 1000, displayMyHpGauge: true);
        Assert.That(stanceFirst.Shown, Is.True);
        Assert.That(stanceFirst.ShouldDraw(0.016, true), Is.True);

        // Hurt spawn (PC::vfunc_10: cur != max -> UpdateHpBar(false)): active + dirty, waiting for Stat to set shown.
        var hurt = new OwnHpBarState();
        hurt.Spawn(600, 1000, inBattle: false, isDead: false, displayMyHpGauge: true);
        Assert.That((hurt.Created, hurt.Active, hurt.KeepAlive, hurt.Shown, hurt.Dirty), Is.EqualTo((true, true, true, false, true)));
        Assert.That(hurt.ShouldDraw(0.016, true), Is.False);
        // Same-HP OnStat sees dirty == true -> sets shown = true!
        hurt.Stat(600, 1000, displayMyHpGauge: true);
        Assert.That(hurt.Shown, Is.True);
        Assert.That(hurt.ShouldDraw(0.016, true), Is.True);
    }

    [Test]
    public void StanceOffAndHealToFullKeepBarVisibleViaKeepAlive()
    {
        var s = new OwnHpBarState();
        s.Spawn(600, 1000, inBattle: false, isDead: false, displayMyHpGauge: true);
        s.Stat(600, 1000, displayMyHpGauge: true);
        s.Dirty = false;
        Assert.That(s.ShouldDraw(0.016, true), Is.True);

        // Damage then heal to full
        s.Stance(true, displayMyHpGauge: true);
        s.Stat(300, 1000, displayMyHpGauge: true);
        Assert.That((s.Cur, s.Max, s.Dirty, s.Period), Is.EqualTo((300, 1000, true, 0)));
        s.Dirty = false;

        s.Stat(1000, 1000, displayMyHpGauge: true);
        Assert.That((s.Cur, s.Max, s.Dirty, s.Period), Is.EqualTo((1000, 1000, true, 2000)));
        s.RestartTimer();
        s.Dirty = false;
        Assert.That(s.TimerLeft, Is.EqualTo(2000));

        // Leave battle and let 10 seconds pass (well past the 2000ms timer): keep-alive m_60 stays on, bar remains visible.
        s.Stance(false, displayMyHpGauge: true);
        Assert.That(s.ShouldDraw(10.0, true), Is.True, "TimerEntity::vfunc_8 keeps bar visible while m_60 is 1");
        Assert.That(s.TimerLeft, Is.EqualTo(0));
    }

    [Test]
    public void HitAloneDoesNotShowOwnBarBecauseMyPcOverridesVfunc112()
    {
        // MyPC::vfunc_112 (@0x1415231f0, mypc.cpp:4912-4931) does not call PCBase::vfunc_112 or vfunc_80.
        var s = new OwnHpBarState();
        s.Spawn(600, 1000, inBattle: false, isDead: false, displayMyHpGauge: true);
        Assert.That((s.Active, s.Shown), Is.EqualTo((true, false)));
        s.Hit();
        Assert.That(s.Shown, Is.False, "MyPC::vfunc_112 does not set m_b8");
        Assert.That(s.ShouldDraw(0.016, true), Is.False);
        // The accompanying OnStat packet shows the bar.
        s.Stat(500, 1000, displayMyHpGauge: true);
        Assert.That(s.Shown, Is.True);
        Assert.That(s.ShouldDraw(0.016, true), Is.True);
    }

    [Test]
    public void DeathHidesAndBlocksActivationAndReviveRestoresExistingBar()
    {
        var s = new OwnHpBarState();
        s.Spawn(1000, 1000, inBattle: false, isDead: false, displayMyHpGauge: true);
        s.Stat(1000, 1000, displayMyHpGauge: true);
        s.Stance(true, displayMyHpGauge: true);
        Assert.That(s.ShouldDraw(0.016, true), Is.True);

        // Die: vfunc_8 hides immediately
        s.Died(true);
        Assert.That(s.ShouldDraw(0.016, true), Is.False, "dead hides bar");
        Assert.That(s.ShouldDraw(0.016, true, hasPvpPoint: true), Is.False, "dead hides even with PvP point");

        // Revive: existing active+shown bar reappears immediately
        s.Died(false);
        Assert.That(s.ShouldDraw(0.016, true), Is.True, "revive restores bar");

        // Spawn dead (hp == 0): PCBase::UpdateHpBar returns early while dead; stance while dead does not activate.
        var deadSpawn = new OwnHpBarState();
        deadSpawn.Spawn(0, 1000, inBattle: false, isDead: true, displayMyHpGauge: true);
        Assert.That(deadSpawn.Active, Is.False, "PCBase::UpdateHpBar skips while dead");
        deadSpawn.Stance(true, displayMyHpGauge: true);
        Assert.That(deadSpawn.Active, Is.False, "stance change while dead does not activate");
        deadSpawn.Died(false);
        deadSpawn.Stat(1000, 1000, displayMyHpGauge: true);
        deadSpawn.Stance(false, displayMyHpGauge: true);
        Assert.That(deadSpawn.ShouldDraw(0.016, true), Is.True, "revive + stat + stance activates and shows");
    }

    [Test]
    public void FieldChangeResetClearsAllEntityState()
    {
        var s = new OwnHpBarState();
        s.Spawn(500, 1000, inBattle: false, isDead: false, displayMyHpGauge: true);
        s.Stat(500, 1000, displayMyHpGauge: true);
        Assert.That(s.ShouldDraw(0.016, true), Is.True);

        // Field change releases entity (PCBase::vfunc_16 -> RefreshHpBar -> vfunc_4) and creates fresh MyPC.
        s.Reset();
        Assert.That((s.Created, s.Active, s.KeepAlive, s.Shown, s.Dead, s.InBattle, s.Cur, s.Max),
            Is.EqualTo((false, false, false, false, false, false, 0L, 0L)));
        Assert.That(s.ShouldDraw(0.016, true), Is.False);

        // Full-HP spawn on the new field stays hidden until Stat + Stance on the new field.
        s.Spawn(1000, 1000, inBattle: false, isDead: false, displayMyHpGauge: true);
        Assert.That(s.ShouldDraw(0.016, true), Is.False);
        s.Stat(1000, 1000, displayMyHpGauge: true);
        Assert.That(s.ShouldDraw(0.016, true), Is.False);
        s.Stance(true, displayMyHpGauge: true);
        Assert.That(s.ShouldDraw(0.016, true), Is.True);
    }

    [Test]
    public void MountPvpBuffCullObserverTruthTableMatchesClientVfunc8()
    {
        // Sweep all 2^6 = 64 combinations of (rideHidesTag, hasPvpPoint, battle, hurt, buffHidden, baseHide)
        // for an active, shown, alive own bar with DisplayMyHpGauge = true.
        int checkedCases = 0;
        for (int bits = 0; bits < (1 << 6); bits++)
        {
            bool B(int i) => (bits & (1 << i)) != 0;
            bool rideHide = B(0), pvp = B(1), battle = B(2), hurt = B(3), buffHidden = B(4), observer = B(5);
            var s = new OwnHpBarState();
            s.Spawn(1000, 1000, inBattle: false, isDead: false, displayMyHpGauge: true);
            s.Stat(hurt ? 700 : 1000, 1000, displayMyHpGauge: true);
            s.Stance(battle, displayMyHpGauge: true);

            bool got = s.ShouldDraw(0.016, displayMyHpGauge: true, rideHidesTag: rideHide, hasPvpPoint: pvp,
                buffHidden: buffHidden, culled: false, observer: observer, far: false);

            // Exact UIHpBar::Entity::vfunc_8 (uihpbar.cpp:205-234) + Entity::vfunc_8 (uihudentity.cpp:185-214):
            bool want;
            if (rideHide) want = false;
            else if (pvp) want = !buffHidden;
            else if (battle || hurt) want = true;
            else want = !buffHidden && !observer;

            Assert.That(got, Is.EqualTo(want), $"bits={bits} rideHide={rideHide} pvp={pvp} battle={battle} hurt={hurt} buffHidden={buffHidden} observer={observer}");
            checkedCases++;
        }
        Assert.That(checkedCases, Is.EqualTo(64));

        // Culled hides only when reaching base (no PvP point, out of battle, full HP)
        var c = new OwnHpBarState();
        c.Spawn(1000, 1000, false, false, true);
        c.Stat(1000, 1000, true);
        c.Stance(false, true);
        Assert.That(c.ShouldDraw(0.016, true, culled: true), Is.False, "culled at full HP out of battle hides");
        c.Stance(true, true);
        Assert.That(c.ShouldDraw(0.016, true, culled: true), Is.True, "in battle shows before base cull check");
    }

    [Test]
    public void ShouldDrawAllocatesZeroBytesPerFrame()
    {
        var s = new OwnHpBarState();
        s.Spawn(1000, 1000, false, false, true);
        s.Stat(1000, 1000, true);
        s.Stance(true, true);
        // Warm up
        for (int i = 0; i < 64; i++) s.ShouldDraw(0.016, true);
        long before = GC.GetAllocatedBytesForCurrentThread();
        int shownCount = 0;
        for (int i = 0; i < 1000; i++)
            if (s.ShouldDraw(0.016, (i & 1) == 0)) shownCount++;
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.That(shownCount, Is.EqualTo(500));
        Assert.That(allocated, Is.EqualTo(0), $"per-frame ShouldDraw allocated {allocated} bytes");
    }

    [Test, GameData]
    public void OptionDefaultXmlAndClientConstantsMatchBothDataSets()
    {
        // Option ctor default: false (FUN_14125bdd0, gameoptionstruct.cpp:1351)
        var fresh = new GameOption.Status(regionKr: true);
        Assert.That(fresh.DisplayMyHpGauge, Is.False);

        // Shipped defaultgameoption.xml loads cleanly on both KMS and GMS2
        var dir = DataSets.Dir();
        var packs = TestData.Packs(dir);
        var defaultDoc = XDocument.Parse(Encoding.UTF8.GetString(packs.Read("Xml", "table/default/defaultgameoption.xml")).TrimStart('\uFEFF'));
        var loaded = new GameOption(0);
        loaded.Load(defaultDoc, _ => true);
        // Round-trip save/load for DisplayMyHpGauge true and false
        var xmlDoc = new XDocument(new XElement("ms2"));
        loaded.StatusOption.DisplayMyHpGauge = true;
        loaded.StatusOption.Save(xmlDoc);
        var reread = new GameOption.Status(regionKr: true);
        reread.Load(xmlDoc);
        Assert.That(reread.DisplayMyHpGauge, Is.True);
        loaded.StatusOption.DisplayMyHpGauge = false;
        loaded.StatusOption.Save(xmlDoc);
        reread.Load(xmlDoc);
        Assert.That(reread.DisplayMyHpGauge, Is.False);

        // ClientConstants: OffsetPcNametag & OffsetPcHpbar place the own HP bar directly under the name tag
        var constants = FeatureElements.Constants(packs);
        float nameTagY = constants.Float("OffsetPcNametag", 30f);
        float hpBarY = constants.Float("OffsetPcHpbar", 32f);
        Assert.That(hpBarY, Is.GreaterThanOrEqualTo(nameTagY), $"OffsetPcHpbar ({hpBarY}) should sit at or below OffsetPcNametag ({nameTagY})");

        // uihpbar.gfx has hpbar_entity_HPBar with _rank1, _rank100, friendly, hostile, m_guideHp, m_renderHp
        var swf = SwfMovie.Parse(packs.Read("Resource/Gfx", "uihpbar.gfx"));
        var labels = new HashSet<string>();
        foreach (var ch in swf.Characters.Values)
            if (ch.Timeline != null)
                foreach (var l in ch.Timeline.Labels) labels.Add(l.Name);
        Assert.That(labels, Does.Contain("_rank1").And.Contain("_rank100").And.Contain("friendly").And.Contain("hostile"));
        Assert.That(swf.Exports.Values.Concat(swf.SymbolClasses.Values), Does.Contain("hpbar_entity_HPBar"));
    }

    [Test]
    public void OnASurvivalFieldTheOwnBarShowsAtFullHpUntilAHideReason()
    {
        var other = new OwnHpBarState();
        other.Spawn(1000, 1000, inBattle: false, isDead: false, displayMyHpGauge: true);
        Assert.That(other.ShouldDraw(0.016, displayMyHpGauge: true), Is.False, "another field: none at full HP out of battle");

        var s = new OwnHpBarState();
        s.Spawn(1000, 1000, false, false, true, survival: true);
        Assert.That(s.ActorHp, Is.EqualTo((1000L, 1000L)));
        Assert.That(s.ShouldDraw(0.016, true, survivalHidden: false), Is.True);
        Assert.That(s.ShouldDraw(5, true, survivalHidden: false), Is.True, "it does not time out");
        Assert.That(s.ShouldDraw(0.016, true, survivalHidden: true), Is.False);

        var off = new OwnHpBarState();
        off.Spawn(1000, 1000, false, false, displayMyHpGauge: false, survival: true);
        Assert.That(off.ShouldDraw(0.016, false, survivalHidden: false), Is.False, "the option off");
    }
}

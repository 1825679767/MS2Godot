using System.Globalization;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Options;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>Revival flow improvements (non-overlapping layout below boss UpperHpBar, cost formatting, invincibility countdown, dungeon HUD revive counter).</summary>
[DataFixture]
public class RevivalFlowTests
{
    [Test]
    public void ComputeBossSafeYReturnsBaseWhenNoBossBarIsShown()
    {
        Assert.That(RevivalDialogController.ComputeBossSafeY(20, 340, 1035, false, 135), Is.EqualTo(20));
        Assert.That(RevivalDialogController.ComputeBossSafeY(-10, 340, 828, false, 150), Is.EqualTo(-10));
    }

    [Test]
    public void ComputeBossSafeYClearsBossBarAndMainPlayerInfoAcrossResolutions()
    {
        // 1280x720, 1920x1080, 2560x1440, 3840x2160 at default UI scale 1.0 (and 0.8 on 720p)
        var stages = new (string Name, double StageH, double BaseY, double DialogH)[]
        {
            ("720p@0.8", 827.9, -21.5, 340),
            ("720p@1.0", 1034.9, 20.0, 340),
            ("1080p@1.0", 1082.0, 30.0, 340),
            ("1440p@1.0", 1442.0, 102.0, 340),
            ("4K@1.0", 2162.0, 246.0, 340),
        };
        const double bossBottom = 134.9;
        foreach (var s in stages)
        {
            double y = RevivalDialogController.ComputeBossSafeY(s.BaseY, s.DialogH, s.StageH, true, bossBottom);
            Assert.That(y, Is.GreaterThanOrEqualTo(bossBottom + RevivalDialogController.BossBarGap), $"{s.Name}: must sit below UpperHpBar");
            Assert.That(y + s.DialogH, Is.LessThanOrEqualTo(s.StageH - RevivalDialogController.MainPlayerInfoReserve), $"{s.Name}: must stay above MainPlayerInfo");
            if (s.BaseY >= bossBottom + RevivalDialogController.BossBarGap)
                Assert.That(y, Is.EqualTo(s.BaseY), $"{s.Name}: already below UpperHpBar, keep original Y");
        }
    }

    [Test, GameData]
    public void RevivalDialogMovesBelowBossUpperHpBarOnlyWhileBossBarIsShownAcrossResolutions()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var src = TestData.Movies(packs);
        var tables = GameTables.Shared(packs, "en");
        var model = new UiModel(tables) { Keys = new KeyTable(packs, "en"), HasLocalPlayer = true };
        UiFixture.Apply(model);

        foreach (var (rw, rh) in new[] { (1280f, 720f), (1920f, 1080f), (2560f, 1440f), (3840f, 2160f) })
        {
            float opt = GameOption.Interface.EffectiveScale(1f, rw);
            float vf = GameOption.Interface.ViewportFactor(rw, opt);
            double sw = (rw + 2) * vf, sh = (rh + 2) * vf;

            // UpperHpBar with a boss and a normal mob
            var ub = new UpperHpBarController { LocalTargetId = 1 };
            var (_, pu) = src.Open(ub.Movie, r => r.Budget = 20_000_000, ub.Libraries);
            pu.StageW = sw; pu.StageH = sh;
            var hu = new UiHost(pu, ub, model);
            Assert.That(hu.Load(), Is.True);
            ub.Layout(sw, sh);

            var normal = ub.Track(10);
            normal.IsNpc = true; normal.NpcClass = 1; normal.IsBoss = false; normal.Name = "Mob"; normal.Hp = 100; normal.MaxHp = 100;
            var boss = ub.Track(20);
            boss.IsNpc = true; boss.NpcClass = 4; boss.Tag4 = true; boss.IsBoss = true; boss.Name = "Boss"; boss.Hp = 1000; boss.MaxHp = 1000;

            // MainPlayerInfo top edge (stage Y of the player info clip)
            var pi = new MainPlayerInfoController();
            var (_, ppi) = src.Open(pi.Movie, r => r.Budget = 20_000_000);
            ppi.StageW = sw; ppi.StageH = sh;
            var hpi = new UiHost(ppi, pi, model);
            Assert.That(hpi.Load(), Is.True);
            pi.Layout(sw, sh);
            ppi.Tick();
            double piEntY = Rt.ToNumber(hpi.Get(hpi.Entity, "y"));

            // RevivalDialog wired to UpperHpBar
            var rv = new RevivalDialogController { CommonById = id => tables.Common(id) ?? "", CommonByKey = k => tables.Common(k) ?? "" };
            rv.Env.BossBarShown = () => ub.BossBarShown;
            rv.Env.BossBarBottom = () => ub.BossBarBottom;
            var (_, pr) = src.Open(rv.Movie, r => r.Budget = 20_000_000);
            pr.StageW = sw; pr.StageH = sh;
            var hr = new UiHost(pr, rv, model);
            Assert.That(hr.Load(), Is.True);
            rv.Layout(sw, sh);
            pr.Tick();

            // 1. No bar shown: original alignment Y
            Assert.That(ub.BossBarShown, Is.False);
            double baseY = Rt.ToNumber(hr.Get(hr.Entity, "y"));

            // 2. Normal mob bar shown: BossBarShown remains false -> stays at original Y
            ub.Hit(normal, 1);
            pu.Tick();
            Assert.That(ub.BossBarShown, Is.False, $"{rw}x{rh}: normal mob must not count as a boss bar");
            rv.SyncBossBarPlacement();
            pr.Tick();
            Assert.That(Rt.ToNumber(hr.Get(hr.Entity, "y")), Is.EqualTo(baseY).Within(0.01), $"{rw}x{rh}: normal mob keeps base Y");

            // 3. Boss bar shown: dialog shifts below UpperHpBar and stays above MainPlayerInfo
            ub.Hit(boss, 1);
            pu.Tick();
            Assert.That(ub.BossBarShown, Is.True, $"{rw}x{rh}: boss bar must be reported as shown");
            double bossBottom = ub.BossBarBottom;
            rv.SyncBossBarPlacement();
            pr.Tick();
            double shiftedY = Rt.ToNumber(hr.Get(hr.Entity, "y"));
            double bgH = hr.Child("m_bg") is { } bg ? Rt.ToNumber(hr.Get(bg, "height")) : 340;
            Assert.That(shiftedY, Is.GreaterThanOrEqualTo(bossBottom), $"{rw}x{rh}: dialog top ({shiftedY}) must clear boss bar bottom ({bossBottom})");
            Assert.That(shiftedY + bgH, Is.LessThan(piEntY), $"{rw}x{rh}: dialog bottom ({shiftedY + bgH}) must stay above MainPlayerInfo ({piEntY})");
            if (baseY < bossBottom)
                Assert.That(shiftedY, Is.GreaterThan(baseY), $"{rw}x{rh}: dialog must move down when base alignment overlaps boss bar");

            // 4. Boss leaves: dialog returns to exact original alignment Y
            ub.Remove(boss);
            ub.Unloaded();
            pu.Tick();
            Assert.That(ub.BossBarShown, Is.False);
            rv.SyncBossBarPlacement();
            pr.Tick();
            Assert.That(Rt.ToNumber(hr.Get(hr.Entity, "y")), Is.EqualTo(baseY).Within(0.01), $"{rw}x{rh}: returns to original Y once boss bar hides");
        }
    }

    [Test]
    public void MesoAndMeratReviveCostsFormatWithThousandsSeparators()
    {
        Assert.That(RevivalDialogController.FormatCost(0), Is.EqualTo("0"));
        Assert.That(RevivalDialogController.FormatCost(20), Is.EqualTo("20"));
        Assert.That(RevivalDialogController.FormatCost(57599), Is.EqualTo("57,599"));
        Assert.That(RevivalDialogController.FormatCost(1_234_567), Is.EqualTo("1,234,567"));

        var boxes = new List<MessageBoxData>();
        var c = new RevivalDialogController
        {
            CommonById = id => id switch
            {
                0x280 => "merat:{0}",
                0x283 => "box:{0}",
                0x285 => "meso:{0}:{1}",
                0x286 => "event:{0}",
                _ => $"#{id:x}",
            },
            CommonByKey = k => k + "|{0}",
        };
        var e = c.Env;
        e.Field = () => new RevivalField(0, 1, false, false);
        e.FieldId = () => 100;
        e.Level = () => 60;
        e.MesoRateCap = () => 0.5f;
        e.MeratRateCap = () => 0.5f;
        e.MesoAbilityRate = () => 0.04f; // 60000 * 0.96 = 57600; test exact 57,599 via 57599/60000
        e.MesoRevivalRemaining = () => 3;
        e.Meso = () => 1_000_000;
        e.CanPayMerat = _ => true;
        e.ShowBox = boxes.Add;
        e.ReplaceBox = _ => { };

        // Level 60 base meso = 60,000; with 0.0400167 reduction -> ScaleValue = 57,599
        e.MesoAbilityRate = () => 1f - (57599f / 60000f);
        c.Refresh();
        Assert.That(c.MesoCost, Is.EqualTo(57599));
        Assert.That(c.Label2, Is.EqualTo("meso:57,599:3"));

        // Event rule flat 10,000
        e.MesoAbilityRate = () => 0f;
        e.MesoRevivalRule = () => 1;
        c.Refresh();
        Assert.That(c.Label2, Is.EqualTo("event:10,000"));

        // Merat mode with high overlap (10 * 100 + 20 = 1,020): button label & confirm box both grouped
        e.MesoRevivalRule = () => 0;
        e.MesoRevivalRemaining = () => 0;
        e.RevivalOverlapCount = () => 100;
        c.Refresh();
        Assert.That(c.MeratCost, Is.EqualTo(1020));
        Assert.That(c.Label2, Is.EqualTo("merat:1,020"));
        c.OnRevival(2);
        Assert.That(boxes, Has.Count.EqualTo(1));
        Assert.That(boxes[0].Msg, Is.EqualTo("box:1,020"));

        // Open confirm box updates with grouped cost when overlap changes
        e.RevivalOverlapCount = () => 200;
        c.Update(2000);
        Assert.That(c.Label2, Is.EqualTo("merat:2,020"));
        Assert.That(c.ConfirmBox.Msg, Is.EqualTo("box:2,020"));
    }

    [Test]
    public void InvincibleBlinkExposesExistingExpiryWithZeroDrift()
    {
        var inv = new InvincibleBlink();
        Assert.That((inv.Active, inv.EndMs, inv.RemainingMs(1000)), Is.EqualTo((false, 0u, 0u)));

        inv.Start(5000, InvincibleBlink.RevivalTimer, 10_000);
        Assert.That(inv.Active, Is.True);
        Assert.That(inv.StartMs, Is.EqualTo(10_000u));
        Assert.That(inv.EndMs, Is.EqualTo(15_000u));
        Assert.That(inv.RemainingMs(10_000), Is.EqualTo(5000u));
        Assert.That(inv.RemainingMs(12_350), Is.EqualTo(2650u));
        Assert.That(inv.RemainingMs(14_999), Is.EqualTo(1u));
        Assert.That(inv.RemainingMs(15_000), Is.EqualTo(0u));
        Assert.That(inv.RemainingMs(20_000), Is.EqualTo(0u));

        inv.Stop();
        Assert.That((inv.Active, inv.EndMs, inv.RemainingMs(12_000)), Is.EqualTo((false, 0u, 0u)));
    }

    [Test, GameData]
    public void PostReviveProtectionCountdownShowsImmediatelyFollowsInvincibleExpiryAndAllocatesZero()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var src = TestData.Movies(packs);
        var tables = GameTables.Shared(packs, "en");
        var model = new UiModel(tables) { Keys = new KeyTable(packs, "en"), HasLocalPlayer = true };
        UiFixture.Apply(model);

        var inv = new InvincibleBlink();
        uint tick = 10_000;
        uint server = 50_000;
        var c = new MainPlayerInfoController { Invincible = inv, TickMs = () => tick, LocalObjectId = () => 1 };
        var list = new AdditionalBuffList(tables.Additional.GetLevel) { UpperTargetId = 1, Strip = c, ServerTick = () => server };
        c.IsUpperTargetId = list.IsUpperTargetId;
        c.OwnBuffs = list;

        // Safe before movie load (Model is still null): must not throw
        inv.Start(5000, InvincibleBlink.RevivalTimer, tick);
        Assert.DoesNotThrow(() => c.InvincibleBuff(0, InvincibleBlink.RevivalTimer, 0));

        var (rt, p) = src.Open(c.Movie, r => r.Budget = 20_000_000);
        p.StageW = 1280; p.StageH = 720;
        var h = new UiHost(p, c, model);
        Assert.That(h.Load(), Is.True);

        var buffs = (h.Child("m_effectManager") as AsContainer).Children[^2] as AsContainer;

        // Sync after load using LiveSession.Invincible's existing expiry
        c.InvincibleBuff(0, InvincibleBlink.RevivalTimer, InvincibleBlink.BuffEnd(InvincibleBlink.RevivalTimer, (int)server, null));
        c.UpdateEffects();
        p.Tick();
        Assert.That(buffs.Children, Has.Count.EqualTo(1));
        Assert.That(c.BuffShown(InvincibleBlink.RevivalTimer), Is.True, "custom buff id must be reported as shown");

        var icon = buffs.Children[0];
        var tf = h.Get(icon, "m_textField");
        string atStart = (string)h.Get(tf, "text");
        Assert.That(atStart, Is.Not.Empty, "timer must show immediately on frame 0 without the 500 ms appear delay");
        Assert.That(atStart, Does.StartWith("5"), $"expected 5s countdown at t=0, got '{atStart}'");

        // Even if ServerTick jumps far ahead, countdown still follows Invincible's existing expiry (TickMs)
        server += 60_000;
        tick = 12_500;
        c.UpdateEffects();
        p.Tick();
        Assert.That(Rt.ToBoolean(h.Get(icon, "visible")), Is.True, "icon stays active while Invincible is active despite ServerTick jump");
        Assert.That((string)h.Get(tf, "text"), Does.StartWith("2"));

        // Steady per-frame tick while remaining second has not changed must allocate 0 B
        tick = 12_600;
        c.UpdateEffects();
        long alloc = Alloc.Least(() =>
        {
            for (int i = 0; i < 60; i++) c.UpdateEffects();
        });
        Assert.That(alloc, Is.EqualTo(0), $"steady invincible buff tick allocated {alloc} B over 60 frames");

        // Sub-second tenths near expiry (prefix-checked so unit suffix variations stay compatible)
        tick = 14_400;
        c.UpdateEffects();
        p.Tick();
        Assert.That((string)h.Get(tf, "text"), Does.StartWith("0.6"));

        // Expiry removes the icon when Invincible ends
        tick = 15_001;
        inv.Tick(tick, out _, out bool ended);
        Assert.That(ended, Is.True);
        c.InvincibleBuff(InvincibleBlink.RevivalTimer, 0, 0);
        c.UpdateEffects();
        p.Tick();
        Assert.That(buffs.Children, Is.Empty);
        Assert.That(c.BuffShown(InvincibleBlink.RevivalTimer), Is.False);
        Assert.That(rt.Errors, Is.Empty);
    }

    [Test]
    public void DungeonReviveCounterComputesSignedClampedAtZeroAndAllocatesZeroWhenUnchanged()
    {
        Assert.That(DungeonReviveCounterState.ComputeRemaining(0, 0), Is.EqualTo(0));
        Assert.That(DungeonReviveCounterState.ComputeRemaining(-1, 0), Is.EqualTo(0));
        Assert.That(DungeonReviveCounterState.ComputeRemaining(3, 0), Is.EqualTo(3));
        Assert.That(DungeonReviveCounterState.ComputeRemaining(3, 1), Is.EqualTo(2));
        Assert.That(DungeonReviveCounterState.ComputeRemaining(3, 3), Is.EqualTo(0));
        Assert.That(DungeonReviveCounterState.ComputeRemaining(3, 5), Is.EqualTo(0), "used above limit must clamp to 0 (signed, no unsigned wrap)");
        Assert.That(DungeonReviveCounterState.ComputeRemaining(3, int.MaxValue), Is.EqualTo(0));
        Assert.That(DungeonReviveCounterState.ComputeRemaining(3, -2), Is.EqualTo(3), "negative used clamps to limit");

        var s = new DungeonReviveCounterState();
        // Outside a limited room: hidden
        Assert.That(s.Update(0, 0), Is.False);
        Assert.That(s.Visible, Is.False);

        // Entering a room with DefaultRevivalLimitCount = 3: visible immediately as "Revives 3/3"
        Assert.That(s.UpdateRoom(new DungeonRoomData { DefaultRevivalLimitCount = 3 }, 0), Is.True);
        Assert.That((s.Visible, s.Remaining, s.Limit, s.Exhausted, s.Text), Is.EqualTo((true, 3, 3, false, "Revives 3/3")));

        // Steady frame: returns false and allocates 0 B
        long alloc = Alloc.Least(() =>
        {
            for (int i = 0; i < 1000; i++) s.Update(3, 0);
        });
        Assert.That(alloc, Is.EqualTo(0), $"steady DungeonReviveCounterState.Update allocated {alloc} B");

        // Using revives updates immediately
        Assert.That(s.Update(3, 1), Is.True);
        Assert.That((s.Remaining, s.Exhausted, s.Text), Is.EqualTo((2, false, "Revives 2/3")));
        Assert.That(s.Update(3, 3), Is.True);
        Assert.That((s.Remaining, s.Exhausted, s.Text), Is.EqualTo((0, true, "Revives 0/3")));
        // Exceeding limit stays clamped at 0 with no redundant change
        Assert.That(s.Update(3, 5), Is.False);
        Assert.That((s.Remaining, s.Exhausted, s.Text), Is.EqualTo((0, true, "Revives 0/3")));

        // Leaving to an unlimited room hides the counter
        Assert.That(s.UpdateRoom(new DungeonRoomData { DefaultRevivalLimitCount = 0 }, 0), Is.True);
        Assert.That((s.Visible, s.Text), Is.EqualTo((false, "")));
        Assert.That(s.UpdateRoom(null, 0), Is.False);
    }

    [Test, GameData]
    public void DungeonReviveCounterCoversAllLimitedRoomsInGameData()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var tables = GameTables.Shared(packs, "en");
        int limited = 0;
        var s = new DungeonReviveCounterState();
        for (int group = 0; group < 20; group++)
        {
            foreach (var room in tables.DungeonRooms.GetGroupRooms(group))
            {
                if (room.DefaultRevivalLimitCount == 0)
                {
                    s.Reset();
                    s.UpdateRoom(room, 0);
                    Assert.That(s.Visible, Is.False, $"room {room.Id} has limit 0");
                    continue;
                }
                limited++;
                s.Reset();
                Assert.That(s.UpdateRoom(room, 0), Is.True);
                Assert.That(s.Visible, Is.True);
                Assert.That(s.Text, Is.EqualTo($"Revives {room.DefaultRevivalLimitCount}/{room.DefaultRevivalLimitCount}"));
                s.UpdateRoom(room, (int)room.DefaultRevivalLimitCount + 2);
                Assert.That(s.Text, Is.EqualTo($"Revives 0/{room.DefaultRevivalLimitCount}"));
            }
        }
        Assert.That(limited, Is.GreaterThan(0), "game data must contain rooms with DefaultRevivalLimitCount > 0");
    }

    [Test, GameData]
    public void RevivalDialogRepositionsWhenBossBarGrowsWithDebuffsOrSwapsSlotWhileVisible()
    {
        const int self = 1;
        var packs = TestData.Packs(DataSets.Dir());
        var tables = GameTables.Shared(packs, "en");
        var model = new UiModel(tables) { Keys = new KeyTable(packs, "en"), HasLocalPlayer = true };
        UiFixture.Apply(model);
        var src = TestData.Movies(packs);

        var ub = new UpperHpBarController { LocalTargetId = self, TickMs = () => 10_000 };
        var (ubRt, ubP) = src.Open(ub.Movie, r => r.Budget = 20_000_000, ub.Libraries);
        ubP.StageW = 1920; ubP.StageH = 1080;
        var ubHost = new UiHost(ubP, ub, model);
        Assert.That(ubHost.Load(), Is.True, string.Join("; ", ubRt.Errors));
        for (int i = 0; i < 30; i++) ubP.Tick();

        var boss = ub.Track(30);
        boss.IsNpc = true; boss.IsBoss = true; boss.NpcClass = 4; boss.NpcId = 23000101;
        boss.Name = "Boss"; boss.Level = 70; boss.MaxHp = 10_000; boss.Hp = 9_000; boss.PrevHp = 10_000;
        ub.Damaged(boss.ObjectId, self, self);
        ub.Process();
        ubP.Tick();
        Assert.That(ub.BossBarShown, Is.True);
        double bottomWithoutDebuff = ub.BossBarBottom;

        var rv = new RevivalDialogController { CommonById = id => tables.Common(id) ?? "", CommonByKey = k => tables.Common(k) ?? "" };
        rv.Env.BossBarShown = () => ub.BossBarShown;
        rv.Env.BossBarBottom = () => ub.BossBarBottom;
        rv.Env.BossBarVersion = () => ub.BossLayoutVersion;
        var (rvRt, rvP) = src.Open(rv.Movie, r => r.Budget = 20_000_000);
        rvP.StageW = 1920; rvP.StageH = 1080;
        var rvHost = new UiHost(rvP, rv, model);
        Assert.That(rvHost.Load(), Is.True, string.Join("; ", rvRt.Errors));
        rv.Layout(1920, 1080);
        rvP.Tick();
        double yBeforeDebuff = Rt.ToNumber(rvHost.Get(rvHost.Entity, "y"));
        Assert.That(yBeforeDebuff, Is.GreaterThanOrEqualTo(Math.Max(bottomWithoutDebuff, RevivalDialogController.DefaultBossBarBottom) + RevivalDialogController.BossBarGap));

        // Steady frame when BossBarShown and BossLayoutVersion are unchanged must allocate 0 B
        long alloc = Alloc.Least(() =>
        {
            for (int i = 0; i < 60; i++) rv.SyncBossBarPlacement();
        });
        Assert.That(alloc, Is.EqualTo(0), $"steady SyncBossBarPlacement allocated {alloc} B");

        // Apply a visible debuff below the boss bar while BossBarShown stays true
        int verBefore = ub.BossLayoutVersion;
        AdditionalLevelData DebuffLevel(uint id, ushort level) => new()
        {
            Level = level,
            IconOnOff = 1,
            Icon = "a.png",
            Parent = new AdditionalData { Id = id, IsDebuff = true },
        };
        var bossBuffs = new AdditionalBuffList(DebuffLevel) { OwnerIsNpc = true, OwnerIsBoss = true, UpperBar = () => ub, UpperTargetId = self };
        bossBuffs.Apply(new BuffPacket(BuffPacket.Add, boss.ObjectId, 77, self, 0, new BuffState(0, 0, 9001, 1, 1, 1), 0));
        ub.Process();
        ubP.Tick();

        Assert.That(ub.BossBarShown, Is.True);
        Assert.That(ub.BossLayoutVersion, Is.GreaterThan(verBefore), "adding a boss debuff must bump BossLayoutVersion");
        double bottomWithDebuff = ub.BossBarBottom;
        Assert.That(bottomWithDebuff, Is.GreaterThan(bottomWithoutDebuff), "boss debuff row must extend BossBarBottom");

        rv.SyncBossBarPlacement();
        double yAfterDebuff = Rt.ToNumber(rvHost.Get(rvHost.Entity, "y"));
        double expectedMin = Math.Clamp(bottomWithDebuff, RevivalDialogController.DefaultBossBarBottom, RevivalDialogController.MaxBossBarBottom)
            + RevivalDialogController.BossBarGap;
        Assert.That(yAfterDebuff, Is.GreaterThanOrEqualTo(expectedMin - 0.01), "dialog must shift down when boss debuff row grows while BossBarShown stays true");
        Assert.That(yAfterDebuff, Is.GreaterThan(yBeforeDebuff));

        // Direct swap from boss slot to elite-boss slot while BossBarShown stays true also bumps BossLayoutVersion
        int verBeforeSwap = ub.BossLayoutVersion;
        var eliteBoss = ub.Track(31);
        eliteBoss.IsNpc = true; eliteBoss.IsBoss = true; eliteBoss.NpcClass = 3; eliteBoss.NpcId = 23000102;
        eliteBoss.Name = "EliteBoss"; eliteBoss.Level = 70; eliteBoss.MaxHp = 10_000; eliteBoss.Hp = 9_000; eliteBoss.PrevHp = 10_000;
        ub.Damaged(eliteBoss.ObjectId, self, self);
        ub.Process();
        ubP.Tick();
        Assert.That(ub.BossBarShown, Is.True);
        Assert.That(ub.BossLayoutVersion, Is.GreaterThan(verBeforeSwap), "swapping visible boss slot must bump BossLayoutVersion");
        rv.SyncBossBarPlacement();

        Assert.That(ubRt.Errors, Is.Empty);
        Assert.That(rvRt.Errors, Is.Empty);
    }

    [Test]
    public void DungeonReviveCounterFollowsHudLayerVisibilityAcrossSubScenes()
    {
        var layers = new MovieLayers();
        var s = new DungeonReviveCounterState();
        bool panelVisible = false;
        int callbacks = 0;
        Action unwatch = s.WatchLayer(layers, v => { panelVisible = v; callbacks++; });

        Assert.That(s.EffectiveVisible, Is.False);
        Assert.That(panelVisible, Is.False);

        // Inside a limited-revive dungeon room on the normal field subscene: visible
        Assert.That(s.Update(3, 0), Is.True);
        Assert.That(s.EffectiveVisible, Is.True);

        // Cutscene hides the badge and restores it on leave
        layers.EnterCutScene();
        Assert.That((s.Visible, s.LayerVisible, s.EffectiveVisible, panelVisible), Is.EqualTo((true, false, false, false)));
        layers.LeaveCutScene();
        Assert.That((s.EffectiveVisible, panelVisible), Is.EqualTo((true, true)));

        // Hide UI / Photo Mode hides the badge and restores it on leave
        layers.EnterUiHidden();
        Assert.That((s.EffectiveVisible, panelVisible), Is.EqualTo((false, false)));
        layers.LeaveUiHidden();
        Assert.That((s.EffectiveVisible, panelVisible), Is.EqualTo((true, true)));

        // Visibility step 1..3 hides the badge; step 0 restores it
        layers.SetVisibleStep(1);
        Assert.That((s.EffectiveVisible, panelVisible), Is.EqualTo((false, false)));
        layers.SetVisibleStep(0);
        Assert.That((s.EffectiveVisible, panelVisible), Is.EqualTo((true, true)));

        // NPC Talk hides the badge and restores it on leave
        layers.EnterTalk();
        Assert.That((s.EffectiveVisible, panelVisible), Is.EqualTo((false, false)));
        layers.LeaveTalk();
        Assert.That((s.EffectiveVisible, panelVisible), Is.EqualTo((true, true)));

        // Beauty Shop hides field HUD (UpperHud stays on, but dungeon badge must hide!)
        layers.EnterSubScene(SubSceneId.BeautyShop);
        Assert.That(layers.IsVisible(CommonDepth.UpperHud), Is.True);
        Assert.That((s.EffectiveVisible, panelVisible), Is.EqualTo((false, false)));
        // Updates while hidden update Text without forcing EffectiveVisible true
        Assert.That(s.Update(3, 1), Is.True);
        Assert.That(s.Text, Is.EqualTo("Revives 2/3"));
        Assert.That(s.EffectiveVisible, Is.False);
        layers.LeaveSubScene(SubSceneId.BeautyShop);
        Assert.That((s.EffectiveVisible, panelVisible), Is.EqualTo((true, true)));

        // Mini-Game hides field HUD and restores it on leave
        layers.EnterSubScene(SubSceneId.MiniGame);
        Assert.That((s.EffectiveVisible, panelVisible), Is.EqualTo((false, false)));
        // Leaving dungeon while hidden keeps badge hidden after returning to field
        Assert.That(s.Update(0, 0), Is.True);
        layers.LeaveSubScene(SubSceneId.MiniGame);
        Assert.That((s.EffectiveVisible, panelVisible), Is.EqualTo((false, false)));

        // Unwatch stops receiving layer callbacks
        Assert.That(s.Update(3, 0), Is.True);
        int cbBeforeUnwatch = callbacks;
        unwatch();
        layers.EnterCutScene();
        Assert.That(callbacks, Is.EqualTo(cbBeforeUnwatch));
    }

    [Test]
    public void DungeonReviveCounterTickAvoidsPerFrameIsInstanceValidAndUnwatchesOnExit()
    {
        var root = RepoRoot();
        string counterSrc = File.ReadAllText(Path.Combine(root, "game", "ui", "HudScene.DungeonReviveCounter.cs"));
        string hudSrc = File.ReadAllText(Path.Combine(root, "game", "ui", "HudScene.cs"));

        // Must bind to MovieLayerHost.Layers and clean up in HudScene._ExitTree
        Assert.That(counterSrc, Does.Contain("MovieLayerHost.Layers"));
        Assert.That(counterSrc, Does.Contain("UnwatchDungeonReviveCounter()"));
        Assert.That(hudSrc, Does.Contain("UnwatchDungeonReviveCounter();"));

        // Steady-state fast path in DungeonReviveCounterTick must return before any Godot IsInstanceValid interop call
        int tickIdx = counterSrc.IndexOf("void DungeonReviveCounterTick()", StringComparison.Ordinal);
        Assert.That(tickIdx, Is.GreaterThan(0));
        string tickBody = counterSrc[tickIdx..];
        int fastPathIdx = tickBody.IndexOf("if (roomId == dungeonReviveLastRoomId && used == dungeonReviveLastUsed) return;", StringComparison.Ordinal);
        Assert.That(fastPathIdx, Is.GreaterThan(0), "steady fast path return must exist");
        string beforeFastPath = tickBody[..fastPathIdx];
        Assert.That(beforeFastPath, Does.Not.Contain("IsInstanceValid("),
            "DungeonReviveCounterTick must not call Godot IsInstanceValid on steady frames before the fast-path return");

        // DungeonReviveCounterPane must not eagerly construct PanelContainer / StyleBoxFlat / LabelSettings on field load
        int paneIdx = counterSrc.IndexOf("void DungeonReviveCounterPane(", StringComparison.Ordinal);
        int ensureIdx = counterSrc.IndexOf("bool EnsureDungeonRevivePanel()", StringComparison.Ordinal);
        Assert.That(paneIdx, Is.GreaterThan(0));
        Assert.That(ensureIdx, Is.GreaterThan(paneIdx));
        string paneBody = counterSrc[paneIdx..ensureIdx];
        Assert.That(paneBody, Does.Not.Contain("new StyleBoxFlat"), "pane init must defer StyleBoxFlat creation");
        Assert.That(paneBody, Does.Not.Contain("new PanelContainer"), "pane init must defer PanelContainer creation");
        Assert.That(paneBody, Does.Not.Contain("new LabelSettings"), "pane init must defer LabelSettings creation");
    }

    [Test]
    public void DungeonReviveCounterFormatsWithInvariantCulture()
    {
        var root = RepoRoot();
        string src = File.ReadAllText(Path.Combine(root, "src", "Ms2.Ui", "Hud", "DungeonReviveCounter.cs"));
        Assert.That(src, Does.Contain("CultureInfo.InvariantCulture"));

        var prev = CultureInfo.CurrentCulture;
        try
        {
            foreach (string name in new[] { "tr-TR", "de-DE", "ar-SA" })
            {
                CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(name);
                var s = new DungeonReviveCounterState();
                Assert.That(s.Update(3, 1), Is.True);
                Assert.That(s.Text, Is.EqualTo("Revives 2/3"));
            }
        }
        finally
        {
            CultureInfo.CurrentCulture = prev;
        }
    }

    static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "MS2Godot.sln"))) dir = dir.Parent;
        Assert.That(dir, Is.Not.Null, "MS2Godot.sln not found above test directory");
        return dir!.FullName;
    }
}

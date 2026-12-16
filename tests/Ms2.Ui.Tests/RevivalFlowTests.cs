using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Options;
using Ms2.Ui.Hud;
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
}

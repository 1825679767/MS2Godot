using Ms2.Avm2;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The target bar's trail (GitHub issue #74). UpperHPBarEntity.setHP takes a hit on the shown target (same id) as
/// applyHP(cur, max, true): ActiveStatusBar.setValue tweens the front (m_mask, ease-out) and the trail behind it
/// (m_leadmask, ease-in) to the new width over 300 ms, from the widths they have now. A new target is set at once.
/// The cur 0 hit is processLastDamage: the same tween down to empty.
/// </summary>
public partial class HudTests
{
    const double BarWidth = 303;   // the bar's m_fullwidth

    sealed class TrailRig
    {
        public UpperHpBarController C;
        public UiHost H;
        public const int Self = 1;

        public TrailRig()
        {
            C = new UpperHpBarController { LocalTargetId = Self };
            H = Load(C, Model());
        }

        public void Hit(UpperHpBarController.Actor a, long hp)
        {
            a.Hp = hp;
            if (hp == 0) a.Dead = true;
            C.Damaged(a.ObjectId, Self, Self);
        }

        /// <summary>One game frame: the controller's UpdateHp, then the movie's frame (the tweens run on enterFrame).</summary>
        public void Frames(int n)
        {
            for (int i = 0; i < n; i++) { C.Process(); H.Player.Tick(); }
        }

        public (double Front, double Trail) Widths()
        {
            var pb = H.Get(H.Get(C.ShownClip, "m_gauge"), "m_progressBar");
            return (Rt.ToNumber(H.Get(H.Get(pb, "m_mask"), "width")), Rt.ToNumber(H.Get(H.Get(pb, "m_leadmask"), "width")));
        }
    }

    static double W(long hp) => BarWidth * hp / 1000;

    [Test, GameData]
    public void UpperHpBarTrailFollowsEachHitOnTheShownTarget()
    {
        var r = new TrailRig();
        var mob = TrackedNpc(r.C, 10, 1);
        r.Hit(mob, 800);
        r.Frames(30);
        Assert.That(r.Widths().Front, Is.EqualTo(W(800)).Within(0.01), "a new target is set at once");
        Assert.That(r.Widths().Trail, Is.EqualTo(W(800)).Within(0.01));

        r.Hit(mob, 600);
        r.Frames(1);
        var (front, trail) = r.Widths();
        TestContext.WriteLine($"frame 1: front {front} trail {trail}");
        Assert.That(front, Is.LessThan(W(800) - 0.5).And.GreaterThan(W(600) + 1), "the front eases down, not a jump");
        Assert.That(trail, Is.GreaterThan(front + 1), "the trail stays behind the front");
        r.Frames(8);
        (front, trail) = r.Widths();
        TestContext.WriteLine($"150 ms: front {front} trail {trail}");
        Assert.That(trail - front, Is.GreaterThan(5), "the trail still behind half way");
        r.Frames(20);
        Assert.That(r.Widths().Front, Is.EqualTo(W(600)).Within(0.01), "both end at the new HP");
        Assert.That(r.Widths().Trail, Is.EqualTo(W(600)).Within(0.01));
        Assert.That(r.H.RT.Errors, Is.Empty);
    }

    [Test, GameData]
    public void UpperHpBarSecondHitWhileTheTrailMovesGoesOnFromWhereItIs()
    {
        var r = new TrailRig();
        var mob = TrackedNpc(r.C, 10, 1);
        r.Hit(mob, 800);
        r.Frames(30);
        r.Hit(mob, 600);
        r.Frames(5);
        var (f5, t5) = r.Widths();
        Assert.That(t5, Is.GreaterThan(f5 + 1), "the first hit's trail is moving");

        r.Hit(mob, 400);
        r.Frames(1);
        var (front, trail) = r.Widths();
        TestContext.WriteLine($"5 frames into hit 1: front {f5} trail {t5}; 1 frame into hit 2: front {front} trail {trail}");
        Assert.That(front, Is.LessThanOrEqualTo(f5).And.GreaterThan(W(400) + 1), "the front goes on from its width");
        Assert.That(trail, Is.LessThanOrEqualTo(t5 + 0.01).And.GreaterThan(front + 1), "the trail goes on from its width, behind");
        r.Frames(30);
        Assert.That(r.Widths().Front, Is.EqualTo(W(400)).Within(0.01));
        Assert.That(r.Widths().Trail, Is.EqualTo(W(400)).Within(0.01));
        Assert.That(r.H.RT.Errors, Is.Empty);
    }

    [Test, GameData]
    public void UpperHpBarTargetChangeSetsTheBarAtOnceThenTrailsTheNewTarget()
    {
        var r = new TrailRig();
        var a = TrackedNpc(r.C, 10, 1);
        var b = TrackedNpc(r.C, 11, 1);
        r.Hit(a, 800);
        r.Frames(30);
        r.Hit(a, 600);
        r.Frames(3);

        // setHP: another id is a new target, applyHP(prev) and applyHP(cur) with no tween
        r.Hit(b, 500);
        Assert.That(r.C.Shown, Is.EqualTo(b.ObjectId));
        r.Frames(1);
        Assert.That(r.Widths().Front, Is.EqualTo(W(500)).Within(0.01), "the new target's HP at once");
        Assert.That(r.Widths().Trail, Is.EqualTo(W(500)).Within(0.01), "no trail left from the old target");

        r.Hit(b, 300);
        r.Frames(1);
        var (front, trail) = r.Widths();
        TestContext.WriteLine($"new target's hit, frame 1: front {front} trail {trail}");
        Assert.That(front, Is.GreaterThan(W(300) + 1), "the new target's hit eases");
        Assert.That(trail, Is.GreaterThan(front + 1), "with the trail behind");

        r.Hit(a, 600);
        Assert.That(r.C.Shown, Is.EqualTo(a.ObjectId));
        r.Frames(1);
        Assert.That(r.Widths().Front, Is.EqualTo(W(600)).Within(0.01), "back to the first target: set at once");
        Assert.That(r.Widths().Trail, Is.EqualTo(W(600)).Within(0.01));
        Assert.That(r.H.RT.Errors, Is.Empty);
    }

    [Test, GameData]
    public void UpperHpBarUnloadedDropsItsShownTargetAndShowsTheNextHit()
    {
        // CUIService::FUN_141add0b0 (the duel bar opening, hide and seek) -> UIUpperHpBar::vfunc_3: its entities are Reset and
        // m_current is 0, so the target it showed is gone when the bar loads again
        var r = new TrailRig();
        var a = TrackedNpc(r.C, 10, 1);
        var b = TrackedNpc(r.C, 11, 1);
        r.Hit(a, 800);
        Assert.That(r.C.Shown, Is.EqualTo(a.ObjectId));
        Assert.That(r.C.ShownClip, Is.Not.Null);

        r.C.Unloaded();
        Assert.That(r.C.Shown, Is.Zero, "no shown target after the unload");
        Assert.That(r.C.CurrentId, Is.Zero, "m_current is 0");
        r.Frames(2);
        Assert.That(r.C.Shown, Is.Zero, "the frame update shows nothing again");

        r.Hit(b, 500);
        Assert.That(r.C.Shown, Is.EqualTo(b.ObjectId), "the next hit shows its target again");
        r.C.Unloaded();
        r.Hit(b, 400);
        Assert.That(r.C.Shown, Is.EqualTo(b.ObjectId), "the same target again after an unload shows too");
        Assert.That(r.H.RT.Errors, Is.Empty);
    }

    [Test, GameData]
    public void UpperHpBarKillingHitTrailsDownFromTheLastHp()
    {
        var r = new TrailRig();
        var mob = TrackedNpc(r.C, 10, 1);
        r.Hit(mob, 800);
        r.Frames(30);
        r.Hit(mob, 300);
        r.Frames(30);
        Assert.That(r.Widths().Front, Is.EqualTo(W(300)).Within(0.01));

        // cur 0: processLastDamage, applyHP(0, max, true)
        r.Hit(mob, 0);
        r.Frames(1);
        var (front, trail) = r.Widths();
        TestContext.WriteLine($"kill, frame 1: front {front} trail {trail}");
        Assert.That(front, Is.LessThan(W(300)).And.GreaterThan(1), "the front eases down from the last HP, not from full");
        Assert.That(trail, Is.LessThanOrEqualTo(W(300) + 0.01).And.GreaterThan(front + 1), "the trail behind, from the last HP");
        r.Frames(30);
        Assert.That(r.Widths().Front, Is.LessThanOrEqualTo(1.01), "empty");
        Assert.That(r.Widths().Trail, Is.LessThanOrEqualTo(1.01));
        Assert.That(r.H.RT.Errors, Is.Empty);
    }

    [Test, GameData]
    public void UpperHpBarLayoutShowsTheRootWithoutTheShowEvent()
    {
        // vfunc_43 (uiupperhpbar.cpp:269): vfunc_2(1, 0, 0) then vfunc_4(true), the display flag only; no AS3 show event.
        var r = new TrailRig();
        int events = 0;
        Func<object[], object> count = _ => { events++; return null; };
        r.H.Invoke(r.H.Entity, "addEventListener", "show", count, false, 0, false);
        r.H.Invoke(r.H.Entity, "addEventListener", "hide", count, false, 0, false);
        r.H.SetDisplayVisible(r.H.Entity, false);
        r.C.Layout(1920, 1080);
        Assert.That(Rt.ToBoolean(r.H.Get(r.H.Entity, "visible")), Is.True, "shown");
        r.C.Layout(1920, 1080);
        Assert.That(events, Is.Zero, "no show / hide event");
        Assert.That(r.H.RT.Errors, Is.Empty);
    }
}

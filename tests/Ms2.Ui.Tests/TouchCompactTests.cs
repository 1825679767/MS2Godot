using System;
using System.Collections.Generic;
using System.Linq;
using Ms2.Ui.Touch;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The compact touch controls of a phone: their ring of six skills on four pages, what a flick and a held button do in it,
/// and how the skills fade.</summary>
public class TouchCompactTests
{
    static readonly TouchButton[] Shown =
    {
        TouchButton.Slot1, TouchButton.Slot2, TouchButton.Slot3, TouchButton.Slot4, TouchButton.Slot5, TouchButton.Slot6,
        TouchButton.Attack, TouchButton.Jump, TouchButton.Interact, TouchButton.Dash, TouchButton.Item1,
    };

    TouchLayout layout;
    TouchReader reader;

    [SetUp]
    public void SetUp()
    {
        layout = new TouchLayout();
        layout.Resolve(3120, 1440, 512, 100, false, compact: true);
        for (int i = 0; i < TouchLayout.Buttons; i++) layout.Show((TouchButton)i, true);
        reader = new TouchReader(layout);
        Array.Fill(reader.Uses, TouchUse.Aim);
    }

    float Mm(float mm) => mm * layout.PxPerMm;

    List<TouchEvent> Events()
    {
        var l = new List<TouchEvent>();
        while (reader.Next(out var e)) l.Add(e);
        return l;
    }

    /// <summary>One finger from a point by (dx, dy) millimetres (y up), lifted after <paramref name="ms"/>.</summary>
    List<TouchEvent> Swipe(float x, float y, float dx, float dy, double ms, double at)
    {
        reader.Down(1, x, y, at);
        for (int i = 1; i <= 4; i++)
        {
            reader.Move(1, x + Mm(dx) * i / 4, y - Mm(dy) * i / 4, at + ms * i / 5);
            reader.Tick(at + ms * i / 5);
        }
        reader.Up(1, x + Mm(dx), y - Mm(dy), at + ms);
        return Events();
    }

    List<TouchEvent> Swipe(TouchButton b, float dx, float dy, double ms = 130, double at = 0) => Swipe(layout.X(b), layout.Y(b), dx, dy, ms, at);

    /// <summary>The guide's arrow: a page of six, and no page button to point at.</summary>
    [Test]
    public void ASlotOfAnotherPageIsBehindNoButton()
    {
        Assert.That(reader.ButtonOf(5), Is.EqualTo(TouchButton.Slot6));
        Assert.That(reader.ButtonOf(6), Is.EqualTo(TouchButton.None));
        reader.TurnPage(1, 0);
        Assert.That(reader.ButtonOf(6), Is.EqualTo(TouchButton.Slot1));
        Assert.That(reader.ButtonOf(5), Is.EqualTo(TouchButton.None));
    }

    /// <summary>A flick of 8 mm along the arc from a skill, up over the thumb for the next page.</summary>
    List<TouchEvent> Along(TouchButton b, int step, double at)
    {
        float dx = layout.X(b) - layout.PivotPxX, dy = layout.PivotPxY - layout.Y(b), d = MathF.Sqrt(dx * dx + dy * dy), s = (layout.Mirrored ? -8 : 8) * step / d;
        return Swipe(b, dy * s, -dx * s, at: at);
    }

    // ---- the layout ----

    [TestCase(3120, 1440, 512, 1.5f, 145)]
    [TestCase(3120, 1440, 512, 1f, 145)]
    [TestCase(3120, 1440, 512, 2f, 145)]
    [TestCase(2400, 1080, 405, 1f, 100)]
    [TestCase(1920, 1080, 339, 1f, 0)]
    public void EveryButtonFitsAndNoneOverlap(int w, int h, int dpi, float unit, int inset)
    {
        foreach (bool mirrored in new[] { false, true })
        foreach (bool byStick in new[] { false, true })
        foreach (int size in new[] { 90, 100, 150 })
        foreach (bool right in new[] { false, true })
        {
            string at = $"mirrored {mirrored}, by the stick {byStick}, {size} %, inset right {right}";
            layout.Resolve(w, h, dpi, size, mirrored, right ? 0 : inset, 0, right ? inset : 0, 0, new TouchFloor(unit, byStick, MapWidth: 268f, MapBottom: 210f), compact: true);
            for (var b = TouchButton.Slot1; b < TouchButton.Cancel; b++) Assert.That(layout.Radius(b) > 0f, Is.EqualTo(Shown.Contains(b)), $"{b}, {at}");
            foreach (var a in Shown)
            {
                float r = layout.Radius(a);
                Assert.That(2 * r / layout.PxPerMm, Is.GreaterThanOrEqualTo(TouchLayout.MinOtherMm), $"{a}, {at}");
                Assert.That(layout.X(a) - r, Is.GreaterThanOrEqualTo(right ? 0f : inset), $"{a} left, {at}");
                Assert.That(layout.X(a) + r, Is.LessThanOrEqualTo(w - (right ? inset : 0f)), $"{a} right, {at}");
                Assert.That(layout.Y(a) - r, Is.GreaterThanOrEqualTo(-.5f), $"{a} top, {at}");
                Assert.That(layout.Y(a) + r, Is.LessThanOrEqualTo(h), $"{a} bottom, {at}");
                Assert.That(layout.InStickZone(layout.X(a)), Is.False, $"{a} in the stick's third, {at}");
                foreach (var b in Shown)
                    if (b > a) Assert.That(Far(layout.X(a), layout.Y(a), layout.X(b), layout.Y(b)), Is.GreaterThan(r + layout.Radius(b)), $"{a} and {b}, {at}");
                for (int page = 0; page < layout.PageCount; page++)
                {
                    var dot = layout.Dot(page);
                    Assert.That(Far(layout.X(a), layout.Y(a), dot.X, dot.Y), Is.GreaterThan(r + dot.Radius), $"{a} and the dot of page {page + 1}, {at}");
                }
            }
            for (int page = 1; page < layout.PageCount; page++)
                Assert.That(layout.Dot(page).X > layout.Dot(page - 1).X, Is.EqualTo(!mirrored), "the dots run the way the thumb goes to the next page");
        }
    }

    static float Far(float ax, float ay, float bx, float by) => MathF.Sqrt((ax - bx) * (ax - bx) + (ay - by) * (ay - by));

    [Test]
    public void TheAttackIsTheLargeButtonInTheMiddle()
    {
        Assert.That(layout.Pivot, Is.EqualTo(TouchButton.Attack));
        Assert.That((layout.X(TouchButton.Attack), layout.Y(TouchButton.Attack)), Is.EqualTo((layout.PivotPxX, layout.PivotPxY)));
        Assert.That(Shown.Max(layout.Radius), Is.EqualTo(layout.Radius(TouchButton.Attack)));
    }

    [Test]
    public void FourPagesHoldTheTwentyTwoSlotsOnceEach()
    {
        var all = Enumerable.Range(0, layout.PageCount).SelectMany(p => Enumerable.Range(0, layout.PagePlaces).Select(i => layout.SlotOf(i, p))).Where(s => s >= 0);
        Assert.That(all, Is.EqualTo(Enumerable.Range(0, TouchLayout.Slots)));
        Assert.That((layout.SlotOf(6, 0), layout.SlotOf(-1, 0)), Is.EqualTo((-1, -1)), "no seventh place");
    }

    /// <summary>The guide's arrow at a skill's slot: there is no page button, so a slot of another page is at that page's dot.</summary>
    [Test]
    public void TheArrowOfASlotIsAtItsButtonOrItsPagesDot()
    {
        layout.Show(TouchButton.Page, false);
        (float, float) Top(TouchButton b) => (layout.X(b), layout.Y(b) - layout.Radius(b));
        (float, float) Dot(int page) => (layout.Dot(page).X, layout.Dot(page).Y - layout.Dot(page).Radius);
        Assert.That(reader.TopOf(4), Is.EqualTo(Top(TouchButton.Slot5)));
        Assert.That(reader.TopOf(6), Is.EqualTo(Dot(1)), "the first slot of the second page");
        Assert.That(reader.TopOf(21), Is.EqualTo(Dot(3)));
        reader.TurnPage(1, 0);
        Assert.That(reader.TopOf(6), Is.EqualTo(Top(TouchButton.Slot1)));
        Assert.That(reader.TopOf(4), Is.EqualTo(Dot(0)));
        Assert.That((reader.TopOf(-1), reader.TopOf(TouchLayout.Slots)), Is.EqualTo(((ValueTuple<float, float>?)null, (ValueTuple<float, float>?)null)));
    }

    [Test]
    public void TheFullLayoutComesBackWhole()
    {
        var full = new TouchLayout();
        full.Resolve(3120, 1440, 512, 100, false);
        layout.Resolve(3120, 1440, 512, 100, false);
        Assert.That((layout.IsCompact, layout.PagePlaces, layout.PageCount, layout.Pivot), Is.EqualTo((false, 8, 3, TouchButton.Slot1)));
        for (var b = TouchButton.Slot1; b <= TouchButton.Cancel; b++) Assert.That((layout.X(b), layout.Y(b), layout.Radius(b)), Is.EqualTo((full.X(b), full.Y(b), full.Radius(b))), $"{b}");
    }

    [TestCase(3120, 1440, 512, true)]
    [TestCase(2400, 1080, 405, true)]
    [TestCase(1920, 1080, 339, true)]
    [TestCase(2560, 1600, 302, false)]
    [TestCase(1920, 1080, 96, false)]
    public void OnlyASmallScreenIsAPhone(int w, int h, int dpi, bool phone) => Assert.That(TouchHudPlaces.IsPhone(w, h, dpi), Is.EqualTo(phone));

    // ---- the pages ----

    [Test]
    public void AFlickAlongTheArcTurnsThroughAllPagesAndEverySkillAnswers([Values] bool mirrored)
    {
        layout.Resolve(3120, 1440, 512, 100, mirrored, compact: true);
        double at = 0;
        for (int page = 0; page < 4; page++, at += 1000)
        {
            Assert.That(reader.Page, Is.EqualTo(page));
            for (int i = 0; i < 6; i++, at += 1000)
            {
                int slot = page * 6 + i;
                var got = Swipe((TouchButton)i, 0, 0, 60, at);
                if (slot < TouchLayout.Slots) Assert.That(got, Is.EqualTo(new[] { new TouchEvent(TouchAct.SlotUse, (TouchButton)i, slot, 0, 0) }));
                else Assert.That(got, Is.Empty, "the last page ends at slot 22");
                Assert.That(reader.Page, Is.EqualTo(page), "a cast leaves the page");
            }
            Assert.That(Along(TouchButton.Slot4, 1, at), Is.Empty);
        }
        Assert.That(reader.Page, Is.Zero, "round the end");
        Along(TouchButton.Slot4, -1, at);
        Assert.That(reader.Page, Is.EqualTo(3), "and back");
    }

    /// <summary>The page stays by default; with the option it goes back 5 s after the last skill.</summary>
    [Test]
    public void ThePageGoesBackOnlyWithTheOption()
    {
        Along(TouchButton.Slot4, 1, 0);
        reader.Tick(100_000);
        Assert.That(reader.Page, Is.EqualTo(1));
        reader.PageReturns = true;
        Swipe(TouchButton.Slot1, 0, 0, 60, 200_000);
        reader.Tick(200_060 + TouchReader.CompactPageMs - 1);
        Assert.That(reader.Page, Is.EqualTo(1), "not yet 5 s after the skill");
        reader.Tick(200_060 + TouchReader.CompactPageMs);
        Assert.That(reader.Page, Is.Zero);
    }

    /// <summary>A skill dragged out of its window goes to the page that shows: it must not turn under the finger.</summary>
    [Test]
    public void ThePageStaysWhileTheSkillWindowOrTheBagIsOpen()
    {
        reader.PageReturns = reader.HoldPage = true;
        Along(TouchButton.Slot4, 1, 0);
        reader.Tick(60_000);
        Assert.That(reader.Page, Is.EqualTo(1));
        reader.HoldPage = false;
        reader.Tick(60_000 + TouchReader.CompactPageMs - 1);
        Assert.That(reader.Page, Is.EqualTo(1), "5 s from the closing on");
        reader.Tick(60_000 + TouchReader.CompactPageMs);
        Assert.That(reader.Page, Is.Zero);
    }

    [Test]
    public void AnotherLayoutStartsOnItsFirstPage()
    {
        Along(TouchButton.Slot4, -1, 0);
        Assert.That(reader.Page, Is.EqualTo(3), "the full layout has no fourth page");
        reader.FirstPage();
        Assert.That(reader.Page, Is.Zero);
    }

    // ---- the other buttons ----

    [Test]
    public void AFlickOnTheAttackIsTheNextTarget()
    {
        Assert.That(Swipe(TouchButton.Attack, 0, 9).Select(e => (e.Act, e.Button)),
            Is.EqualTo(new[] { (TouchAct.ButtonDown, TouchButton.Attack), (TouchAct.ButtonUp, TouchButton.Attack), (TouchAct.ButtonTap, TouchButton.NextTarget) }));
        Assert.That(Swipe(TouchButton.Attack, 1, 1, at: 1000), Has.Count.EqualTo(2), "a tap that slips attacks only");
        Assert.That(Swipe(TouchButton.Attack, 0, 9, 1500, 2000), Has.Count.EqualTo(2), "a held attack whose finger wanders keeps its target");
        layout.Resolve(3120, 1440, 512, 100, false);
        Assert.That(Swipe(TouchButton.Attack, 0, 9, at: 5000), Has.Count.EqualTo(2), "the full layout has a button for it");
    }

    [Test]
    public void TheItemButtonHeldIsTheSecondItemAndTappedTheFirst()
    {
        var (x, y) = (layout.X(TouchButton.Item1), layout.Y(TouchButton.Item1));
        reader.Down(1, x, y, 0);
        for (int i = 0; i < 5; i++) reader.Tick(300);
        Assert.That(Events(), Is.Empty);
        for (int i = 0; i < 5; i++) reader.Tick(TouchReader.LongMs);
        Assert.That(Events().Select(e => (e.Act, e.Button)), Is.EqualTo(new[] { (TouchAct.ButtonLong, TouchButton.Item1) }), "once, while the finger is down");
        reader.Up(1, x, y, 900);
        Assert.That(Events(), Is.Empty, "the lift uses nothing more");
        Assert.That(Swipe(TouchButton.Item1, 0, 0, 80, 2000).Select(e => (e.Act, e.Button)), Is.EqualTo(new[] { (TouchAct.ButtonTap, TouchButton.Item1) }));
    }

    [Test]
    public void AFingerOnTheSkillsIsNoFingerOnTheAttack()
    {
        foreach (var (b, on) in new[] { (TouchButton.Slot1, true), (TouchButton.Dash, true), (TouchButton.Item1, true), (TouchButton.Attack, false), (TouchButton.Jump, false) })
        {
            reader.Down(1, layout.X(b), layout.Y(b), 0);
            Assert.That(reader.OnSkills, Is.EqualTo(on), $"{b}");
            reader.Up(1, layout.X(b), layout.Y(b), 50);
            Assert.That(reader.OnSkills, Is.False);
        }
    }

    // ---- the fade ----

    [Test]
    public void TheSkillsFadeInHalfASecondThreeSecondsAfterTheFight()
    {
        var f = new TouchFade();
        Assert.That(f.Tick(10, wanted: true, busy: true), Is.EqualTo(1f));
        f.Tick(3, true, false);
        Assert.That(f.Alpha, Is.EqualTo(1f), "3 s after the fight");
        Assert.That(f.Tick(.25, true, false), Is.EqualTo((1f + TouchFade.Least) / 2).Within(.001f), "half way");
        f.Tick(.25, true, false);
        float faint = f.Alpha;
        Assert.That(faint, Is.EqualTo(TouchFade.Least).Within(.001f));
        Assert.That(f.Tick(.1, true, false), Is.EqualTo(faint), "nothing to draw anew");
        Assert.That(f.Tick(.016, true, true), Is.EqualTo(1f), "whole at once with a fight or a finger");
        f.Tick(9, true, false);
        f.Tick(.016, false, false);
        Assert.That(f.Alpha, Is.EqualTo(1f), "always shown with the option off");
    }

    [Test]
    public void ReadingAndFadingAllocateNothing()
    {
        var f = new TouchFade();
        void Round(int n)
        {
            for (int i = 0; i < n; i++)
            {
                double at = i * 1000;
                reader.Down(1, layout.X(TouchButton.Item1), layout.Y(TouchButton.Item1), at);
                for (int k = 0; k < 6; k++) reader.Tick(at + 80 * k);
                reader.Up(1, layout.X(TouchButton.Item1), layout.Y(TouchButton.Item1), at + 500);
                while (reader.Next(out _)) { }
                f.Tick(.1, true, reader.OnSkills);
            }
        }
        Round(50);
        long before = GC.GetAllocatedBytesForCurrentThread();
        Round(200);
        Assert.That(GC.GetAllocatedBytesForCurrentThread() - before, Is.Zero);
    }

    [Test]
    public void AHitIsAFallOfTheHealthAndNotItsReturn()
    {
        var f = new TouchFade();
        Assert.That(new long[] { 900, 900, 880, 880, 900, 1200, 1199 }.Select(f.Hit), Is.EqualTo(new[] { false, false, true, false, false, false, true }));
    }

    [Test]
    public void ATapOnTheControlsOwnPiecesIsTheirsAndADragThereStillWalks()
    {
        const int hud = 5;
        Assert.That(TouchRoute.Of(hud, false, false, true, own: true), Is.EqualTo(TouchOwner.Own));
        Assert.That(TouchRoute.Of(-1, false, false, true, own: true), Is.EqualTo(TouchOwner.Own));
        Assert.That(TouchRoute.Of(hud, false, true, true, own: true), Is.EqualTo(TouchOwner.Controls), "a round button over one");
        Assert.That(TouchRoute.Of(CommonDepth.Dialog, false, false, true, own: true), Is.EqualTo(TouchOwner.Ui), "a window over one");
    }

    /// <summary>The original bar of slots, 1030 x 159 units in the middle over the experience bars, comes with the skill window only where it
    /// reaches no skill button: that is up to the rectangles, not to a number of the scale.</summary>
    [TestCase(3120, 1440, 512, 1f, 0, 0, false)]
    [TestCase(3120, 1440, 512, 1.5f, 145, 0, false)]
    [TestCase(3120, 1440, 512, 1.5f, 0, 145, false)]
    [TestCase(3120, 1440, 512, 2f, 145, 0, true)]
    [TestCase(3120, 1440, 512, 2f, 0, 145, true)]
    [TestCase(2400, 1080, 405, 1f, 100, 0, false)]
    public void TheOriginalBarReachesTheRoundButtons(int w, int h, int dpi, float unit, int left, int right, bool reaches)
    {
        var (a, b) = (Bar(w, h, dpi, unit, left, right, false), Bar(w, h, dpi, unit, right, left, true));
        Assert.That(a, Is.EqualTo(reaches));
        Assert.That(b, Is.EqualTo(reaches), "the other hand with the camera on the other side");
    }

    /// <summary>A camera moves the buttons in, so the bar reaches them at a smaller scale than without one.</summary>
    [Test]
    public void ACameraMakesTheBarReachSooner([Values] bool mirrored)
    {
        float First(int side)
        {
            for (int percent = 100; percent <= 200; percent++) if (Bar(3120, 1440, 512, percent / 100f, side, side, mirrored)) return percent;
            return 999f;
        }
        TestContext.Out.WriteLine($"first reached at {First(0)} % without a camera, at {First(145)} % with one");
        Assert.That(First(145), Is.LessThan(First(0)));
        Assert.That(First(145), Is.GreaterThan(150f).And.LessThanOrEqualTo(200f));
    }

    static bool Bar(int w, int h, int dpi, float unit, int left, int right, bool mirrored)
    {
        var l = new TouchLayout();
        l.Resolve(w, h, dpi, 100, mirrored, left, 0, right, 0, new TouchFloor(unit, true, Math.Max(left, right), 268f, 210f), compact: true);
        return l.ReachesSlots(w * .5f - 526 * unit, h - 222 * unit, 1030 * unit, 159 * unit);
    }

    /// <summary>A button a page or an item has hidden still has its place; one that is not in the layout has none.</summary>
    [Test]
    public void AHiddenButtonIsReachedToo()
    {
        var b = TouchButton.Slot3;
        layout.Show(b, false);
        Assert.That(layout.ReachesSlots(layout.X(b) - 1, layout.Y(b) - 1, 2, 2));
        Assert.That(layout.ReachesSlots(0, 0, 100, 100), Is.False);
        Assert.That(layout.ReachesSlots(layout.X(TouchButton.Dash) - 1, layout.Y(TouchButton.Dash) - 1, 2, 2), Is.False, "the dodge takes no skill");
    }

    /// <summary>With the skill window open a skill dragged off its button is out of its slot; brought back, or let go in the ring of the
    /// buttons, it stays. Nothing is cast by it, and a tap and a flick are what they always are.</summary>
    [Test]
    public void ASkillDraggedOffItsButtonIsTakenOutWhileItsWindowIsOpen([Values] bool mirrored, [Values(TouchUse.Aim, TouchUse.Press, TouchUse.Held)] TouchUse use)
    {
        layout.Resolve(3120, 1440, 512, 100, mirrored, compact: true);
        for (int i = 0; i < TouchLayout.Buttons; i++) layout.Show((TouchButton)i, Shown.Contains((TouchButton)i));
        Array.Fill(reader.Uses, use);
        reader.Arranging = true;
        float far = mirrored ? 60f : -60f;
        reader.TurnPage(1, 0);
        int slot = layout.SlotOf((int)TouchButton.Slot3, 1);

        Assert.That(Swipe(TouchButton.Slot3, far, 5, 600, 1000), Is.EqualTo(new[] { new TouchEvent(TouchAct.SlotOff, TouchButton.Slot3, slot, 0f, 0f) }));
        Assert.That((reader.TakenSlot, reader.AimSlot, reader.AnyFinger), Is.EqualTo((-1, -1, false)));

        // out and back
        var (x, y) = (layout.X(TouchButton.Slot3), layout.Y(TouchButton.Slot3));
        reader.Down(1, x, y, 2000);
        for (int i = 1; i <= 5; i++) { reader.Move(1, x + Mm(far) * i / 5, y, 2000 + 100 * i); reader.Tick(2000 + 100 * i); }
        Assert.That((reader.TakenSlot, reader.TakenOff, reader.CanCancel), Is.EqualTo((slot, true, false)));
        reader.Move(1, x, y, 2700);
        Assert.That(reader.TakenOff, Is.False);
        reader.Up(1, x, y, 2800);
        Assert.That(Events(), Is.Empty);

        // held, then the window closes under it
        reader.Down(1, x, y, 3000);
        for (int i = 1; i <= 5; i++) reader.Tick(3000 + 100 * i);
        Assert.That((reader.TakenSlot, reader.TakenOff), Is.EqualTo((slot, false)));
        reader.Arranging = false;
        reader.Up(1, x + Mm(far), y, 3600);
        Assert.That(Events(), Is.Empty);
        Assert.That(reader.TakenSlot, Is.EqualTo(-1));

        // something else takes over while it is carried
        reader.Arranging = true;
        reader.Down(1, x, y, 4000);
        for (int i = 1; i <= 5; i++) reader.Tick(4000 + 100 * i);
        reader.ReleaseAll();
        reader.Up(1, x + Mm(far), y, 4600);
        Assert.That((Events().Count, reader.TakenSlot), Is.EqualTo((0, -1)));

        Assert.That(Swipe(TouchButton.Slot3, 0, 0, 80, 5000).Select(e => (e.Act, e.Slot)), Is.EqualTo(new[] { (TouchAct.SlotUse, slot) }));
        Assert.That(Along(TouchButton.Slot3, 1, 6000), Is.Empty);
        Assert.That(reader.Page, Is.EqualTo(2));
    }

    /// <summary>What is not meant to empty a slot does not: a held finger that slips off its button, a flick that takes too long, a drag
    /// that began before the window was open, a second finger after the first has let go, and a drop on the original bar.</summary>
    [Test]
    public void NothingButADragOffTheButtonsEmptiesASlot([Values] bool mirrored, [Range(0, 5)] int place, [Values(600.0, 260.0)] double ms)
    {
        layout.Resolve(3120, 1440, 512, 100, mirrored, compact: true);
        for (int i = 0; i < TouchLayout.Buttons; i++) layout.Show((TouchButton)i, Shown.Contains((TouchButton)i));
        reader.Arranging = true;
        var b = (TouchButton)place;
        var (x, y) = (layout.X(b), layout.Y(b));
        double at = 0;
        for (int angle = 0; angle < 360; angle += 15)
            foreach (float mm in new[] { 2f, 5f, 8f, 11f })
            {
                float a = angle * MathF.PI / 180f;
                Assert.That(Swipe(b, MathF.Cos(a) * mm, MathF.Sin(a) * mm, ms, at += 1000).Select(e => e.Act), Has.None.EqualTo(TouchAct.SlotOff), $"{mm} mm to {angle}");
                Assert.That(reader.TakenSlot, Is.EqualTo(-1));
            }

        float far = mirrored ? 60f : -60f;
        reader.Arranging = false;
        reader.Down(1, x, y, at += 1000);
        reader.Tick(at + 50);
        reader.Arranging = true;
        for (int i = 1; i <= 5; i++) { reader.Move(1, x + Mm(far) * i / 5, y, at + 100 * i); reader.Tick(at + 100 * i); }
        reader.Up(1, x + Mm(far), y, at + 600);
        Assert.That(Events().Select(e => e.Act), Has.None.EqualTo(TouchAct.SlotOff), "began before the window");

        var other = (TouchButton)((place + 1) % 6);
        reader.Down(1, x, y, at += 1000);
        for (int i = 1; i <= 5; i++) reader.Tick(at + 100 * i);
        reader.Down(2, layout.X(other), layout.Y(other), at + 600);
        reader.Move(2, layout.X(other) + Mm(far), layout.Y(other), at + 700);
        for (int i = 1; i <= 5; i++) reader.Tick(at + 700 + 100 * i);
        reader.Up(1, x, y, at + 1300);
        for (int i = 1; i <= 5; i++) reader.Tick(at + 1300 + 100 * i);
        reader.Up(2, layout.X(other) + Mm(far), layout.Y(other), at + 1900);
        Assert.That(Events(), Is.Empty, "a second finger");

        reader.KeepOn(x + Mm(far) - 50, y - 50, 100, 100);
        at += 3000;
        Assert.That(Swipe(b, far, 0, 600, at).Select(e => e.Act), Has.None.EqualTo(TouchAct.SlotOff), "on the original bar");
        reader.KeepOn(0, 0, 0, 0);
        Assert.That(Swipe(b, far, 0, 600, at + 1000).Select(e => e.Act), Is.EqualTo(new[] { TouchAct.SlotOff }), "beside the buttons");
    }

    [Test]
    public void OnlyAFilledSlotIsTakenOutAndByOneFingerAtATime()
    {
        reader.Arranging = true;
        reader.Uses[layout.SlotOf((int)TouchButton.Slot3, 0)] = TouchUse.Empty;
        Assert.That(Swipe(TouchButton.Slot3, -60, 5, 600, 0), Is.Empty);
        reader.ChainPlace = layout.SlotOf((int)TouchButton.Slot2, 0);
        Assert.That(Swipe(TouchButton.Slot2, -60, 5, 600, 1000).Any(e => e.Act == TouchAct.SlotOff), Is.False, "the chain's place shows another skill than its slot's");
        reader.ChainPlace = -1;
        reader.Down(1, layout.X(TouchButton.Slot4), layout.Y(TouchButton.Slot4), 3000);
        reader.Down(2, layout.X(TouchButton.Slot5), layout.Y(TouchButton.Slot5), 3000);
        for (int i = 1; i <= 5; i++) reader.Tick(3000 + 100 * i);
        reader.Up(2, layout.X(TouchButton.Slot5) - Mm(60), layout.Y(TouchButton.Slot5), 3600);
        Assert.That(Events(), Is.Empty);
        reader.Up(1, layout.X(TouchButton.Slot4) - Mm(60), layout.Y(TouchButton.Slot4), 3700);
        Assert.That(Events().Select(e => (e.Act, e.Slot)), Is.EqualTo(new[] { (TouchAct.SlotOff, layout.SlotOf((int)TouchButton.Slot4, 0)) }));
        reader.Arranging = false;
        Assert.That(Swipe(TouchButton.Slot4, -60, 5, 600, 5000).Select(e => e.Act), Is.EqualTo(new[] { TouchAct.SlotUse }), "without the window it aims");
    }
}

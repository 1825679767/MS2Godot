using System;
using System.Collections.Generic;
using Ms2.Ui.Touch;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The touch controls' gesture reader and layout (<see cref="TouchReader"/>, <see cref="TouchLayout"/>).</summary>
public class TouchControlsTests
{
    TouchLayout layout;
    TouchReader reader;

    [SetUp]
    public void SetUp()
    {
        layout = new TouchLayout();
        layout.Resolve(2400, 1080, 405, 100, false);
        for (int i = 0; i < TouchLayout.Buttons; i++) layout.Show((TouchButton)i, true);
        reader = new TouchReader(layout);
        Array.Fill(reader.Uses, TouchUse.Aim);
    }

    float Mm(float mm) => mm * layout.PxPerMm;
    (float X, float Y) At(TouchButton b) => (layout.X(b), layout.Y(b));

    List<TouchEvent> Events()
    {
        var l = new List<TouchEvent>();
        while (reader.Next(out var e)) l.Add(e);
        return l;
    }

    /// <summary>One finger from a button by (dx, dy) millimetres (y up), lifted after <paramref name="ms"/>.</summary>
    List<TouchEvent> Swipe(TouchButton b, float dx, float dy, double ms, double at = 0)
    {
        var (x, y) = At(b);
        reader.Down(1, x, y, at);
        for (int i = 1; i <= 4; i++)
        {
            reader.Move(1, x + Mm(dx) * i / 4, y - Mm(dy) * i / 4, at + ms * i / 5);
            reader.Tick(at + ms * i / 5);
        }
        reader.Up(1, x + Mm(dx), y - Mm(dy), at + ms);
        return Events();
    }

    /// <summary>The unit direction out of the arc at a button.</summary>
    (float X, float Y) Out(TouchButton b)
    {
        float dx = layout.X(b) - layout.PivotPxX, dy = layout.PivotPxY - layout.Y(b), d = MathF.Sqrt(dx * dx + dy * dy);
        return d < 1 ? (-0.7071f, 0.7071f) : (dx / d, dy / d);
    }

    /// <summary>The frames a finger rests before the reader takes the time as a hold.</summary>
    private void Frames(double now)
    {
        for (int i = 0; i < TouchReader.DecideFrames; i++) reader.Tick(now);
    }

    // ---- the layout ----

    [TestCase(2400, 1080, 405, 90)]
    [TestCase(2400, 1080, 405, 100)]
    [TestCase(2400, 1080, 405, 150)]
    [TestCase(3120, 1440, 512, 100)]
    [TestCase(3120, 1440, 512, 150)]
    [TestCase(1920, 1080, 400, 100)]
    [TestCase(1280, 720, 267, 100)]
    [TestCase(1280, 720, 267, 90)]
    public void EveryButtonFitsAndNoneOverlap(int w, int h, int dpi, int size)
    {
        foreach (bool mirrored in new[] { false, true })
        {
            layout.Resolve(w, h, dpi, size, mirrored);
            for (int i = 0; i < TouchLayout.Buttons; i++)
            {
                var a = (TouchButton)i;
                float r = layout.Radius(a), mm = 2 * r / layout.PxPerMm;
                Assert.That(mm, Is.GreaterThanOrEqualTo((i < TouchLayout.Places ? TouchLayout.MinArcMm : TouchLayout.MinOtherMm) - 0.01f), $"{a}");
                Assert.That(layout.X(a) - r, Is.GreaterThanOrEqualTo(-0.5f), $"{a} left");
                Assert.That(layout.X(a) + r, Is.LessThanOrEqualTo(w + 0.5f), $"{a} right");
                Assert.That(layout.Y(a) - r, Is.GreaterThanOrEqualTo(-0.5f), $"{a} top");
                Assert.That(layout.Y(a) + r, Is.LessThanOrEqualTo(h + 0.5f), $"{a} bottom");
                if (a == TouchButton.Cancel) continue;
                Assert.That(layout.InStickZone(layout.X(a)), Is.False, $"{a} in the stick's third");
                for (int j = i + 1; j < TouchLayout.Buttons; j++)
                {
                    var b = (TouchButton)j;
                    if (b == TouchButton.Cancel) continue;
                    float dx = layout.X(a) - layout.X(b), dy = layout.Y(a) - layout.Y(b);
                    Assert.That(MathF.Sqrt(dx * dx + dy * dy), Is.GreaterThan(r + layout.Radius(b)), $"{a} and {b}");
                }
            }
        }
    }

    /// <summary>The icons of a row are a cell apart to the pixel, however wide the cell is and wherever the row begins.</summary>
    [Test]
    public void TheMenusIconsStandOneCellApart([Values(56, 90, 91, 108, 109)] int cell, [Values(0f, 5f, 1366f, 1366.4f, 1366.5f)] float from)
    {
        for (int i = 1; i < TouchMenu.Columns; i++)
            Assert.That(TouchMenu.Middle(from + i * cell, cell) - TouchMenu.Middle(from + (i - 1) * cell, cell), Is.EqualTo(cell), $"icon {i}");
        Assert.That(TouchMenu.Middle(from, cell), Is.EqualTo(from + cell * .5f).Within(.5f));
    }

    /// <summary>The menu's bottom icons grow with the interface size, not with the screen: whatever the density and the size setting,
    /// the buttons are above them by the gap they have to each other, and still in the window.</summary>
    [Test]
    public void TheButtonsStayAboveTheMenusBottomIcons([Values(320, 420, 512)] int dpi, [Values(90, 100, 120, 150)] int size, [Values] bool mirrored)
    {
        layout.Resolve(3120, 1440, dpi, size, mirrored, 145, 0, 0, 0, new TouchFloor(1.5f));
        float row = TouchMenu.Top(1.5f, layout.PxPerMm, row: true, above: false);
        float gap = TouchLayout.GapMm * layout.PxPerMm * layout.Scale;
        for (var b = TouchButton.Slot1; b < TouchButton.Cancel; b++)
        {
            Assert.That(layout.Y(b) + layout.Radius(b), Is.LessThanOrEqualTo(1440f - row - gap + 0.01f), $"{b} bottom");
            Assert.That(layout.Y(b) - layout.Radius(b), Is.GreaterThanOrEqualTo(-1.5f), $"{b} top");
        }
    }

    /// <summary>With the menu's icons in the stick's corner the large button is nearer to its own one, as far from the side as from the
    /// experience bars, and nothing else about the ring changes; the stick rests over the icons.</summary>
    [TestCase(3120, 1440, 512, 100, 1.5f, 145)]
    [TestCase(3120, 1440, 512, 150, 1.5f, 145)]
    [TestCase(3120, 1440, 512, 100, 1f, 0)]
    [TestCase(2400, 1080, 405, 100, 1f, 0)]
    [TestCase(1920, 1080, 339, 100, 1f, 0)]
    [TestCase(1280, 720, 226, 100, .697f, 0)]
    [TestCase(1280, 720, 226, 150, .697f, 0)]
    [TestCase(2560, 1600, 302, 100, 1f, 0)]
    public void AFreeCornerTakesTheLargeButton(int w, int h, int dpi, int size, float unit, int inset)
    {
        foreach (bool mirrored in new[] { false, true })
        {
            layout.Resolve(w, h, dpi, size, mirrored, inset, 0, 0, 0, new TouchFloor(unit));
            var (stickX, stickR, x, y) = (layout.StickX, layout.StickRadius, layout.PivotPxX, layout.PivotPxY);
            layout.Resolve(w, h, dpi, size, mirrored, inset, 0, 0, 0, new TouchFloor(unit, ByStick: true));
            Assert.That((layout.StickX, layout.StickRadius), Is.EqualTo((stickX, stickR)), "the stick");
            Assert.That(layout.PivotPxY, Is.GreaterThan(y), "further down");
            float side = mirrored ? layout.PivotPxX - inset : w - inset - layout.PivotPxX, was = mirrored ? x - inset : w - inset - x;
            Assert.That(side, Is.LessThan(was), "further out");
            float mm = layout.PxPerMm * layout.Scale, r = layout.Radius(TouchButton.Slot1);
            Assert.That(side - r, Is.EqualTo(3.5f * mm).Within(1f), "from the side");
            Assert.That(h - layout.PivotPxY - r, Is.EqualTo(MathF.Max(3.5f * mm, 31f * unit + TouchLayout.GapMm * mm)).Within(1.01f), "from the bottom");
            for (var a = TouchButton.Slot1; a <= TouchButton.Cancel; a++)
            {
                Assert.That(layout.X(a) - layout.Radius(a), Is.GreaterThanOrEqualTo((float)inset), $"{a} left");
                Assert.That(layout.X(a) + layout.Radius(a), Is.LessThanOrEqualTo(w - inset + .01f), $"{a} right");
                Assert.That(layout.Y(a) - layout.Radius(a), Is.GreaterThanOrEqualTo(-1.5f), $"{a} top");
                if (a == TouchButton.Cancel) continue;
                Assert.That(layout.InStickZone(layout.X(a)), Is.False, $"{a} in the stick's third");
                for (var b = a + 1; b < TouchButton.Cancel; b++)
                {
                    float dx = layout.X(a) - layout.X(b), dy = layout.Y(a) - layout.Y(b);
                    Assert.That(MathF.Sqrt(dx * dx + dy * dy) - layout.Radius(a) - layout.Radius(b), Is.GreaterThanOrEqualTo(TouchLayout.GapMm * mm - 2f), $"{a} and {b}");
                }
            }
        }
    }

    [Test]
    public void AButtonArcAlreadyAboveTheMenusIconsStaysWhereItIs()
    {
        layout.Resolve(3120, 1440, 512, 150, false);
        float y = layout.PivotPxY, scale = layout.Scale;
        layout.Resolve(3120, 1440, 512, 150, false, floor: new TouchFloor(.25f));
        Assert.That((layout.PivotPxY, layout.Scale), Is.EqualTo((y, scale)));
    }

    /// <summary>Each ring has buttons of one size with one gap between neighbours and to the ring outside it, to a pixel; the page
    /// button is level with slot 4; the large button is as far from its side as the stick's rest place is from the other.</summary>
    [TestCase(3120, 1440, 512, 100)]
    [TestCase(3120, 1440, 512, 150)]
    [TestCase(1280, 720, 226, 100)]
    public void TheRingsHaveOneSizeAndOneGap(int w, int h, int dpi, int size)
    {
        TouchButton[][] rings =
        {
            new[] { TouchButton.Slot2, TouchButton.Slot3, TouchButton.Slot4 },
            new[] { TouchButton.Slot5, TouchButton.Slot6, TouchButton.Slot7, TouchButton.Slot8 },
            new[] { TouchButton.Attack, TouchButton.Jump, TouchButton.Dash, TouchButton.Interact, TouchButton.NextTarget },
            new[] { TouchButton.Item1, TouchButton.Item2 },
        };
        foreach (bool mirrored in new[] { false, true })
        {
            layout.Resolve(w, h, dpi, size, mirrored);
            float mm = layout.PxPerMm * layout.Scale, gap = TouchLayout.GapMm * mm, inner = TouchLayout.InnerGapMm * mm;
            float Off(TouchButton b) => MathF.Sqrt(MathF.Pow(layout.X(b) - layout.PivotPxX, 2) + MathF.Pow(layout.Y(b) - layout.PivotPxY, 2));
            float outer = layout.Radius(TouchButton.Slot1);
            foreach (var ring in rings)
            {
                for (int i = 0; i < ring.Length; i++)
                {
                    float r = layout.Radius(ring[i]);
                    Assert.That(r, Is.EqualTo(layout.Radius(ring[0])), $"{ring[i]}'s size");
                    Assert.That(Off(ring[i]) - r - outer, Is.EqualTo(ring == rings[0] ? inner : gap).Within(1.5f), $"{ring[i]} to the ring inside");
                    if (i == 0) continue;
                    float dx = layout.X(ring[i]) - layout.X(ring[i - 1]), dy = layout.Y(ring[i]) - layout.Y(ring[i - 1]);
                    Assert.That(MathF.Sqrt(dx * dx + dy * dy) - 2f * r, Is.EqualTo(gap).Within(1.5f), $"{ring[i - 1]} to {ring[i]}");
                }
                outer = Off(ring[0]) + layout.Radius(ring[0]);
            }
            Assert.That(layout.Y(TouchButton.Page), Is.EqualTo(layout.Y(TouchButton.Slot4)).Within(1f));
        }
    }

    [Test]
    public void TheCancelMarkNeverTakesTheArcsPlace()
    {
        foreach (var (w, h, dpi, size) in new[] { (3120, 1440, 512, 100), (3120, 1440, 512, 150), (1920, 1080, 400, 100), (1280, 720, 267, 150) })
        {
            layout.Resolve(w, h, dpi, size, false);
            for (var b = TouchButton.Slot1; b <= TouchButton.Slot8; b++) Assert.That(layout.UnderCancel(b), Is.False, $"{b} at {w}x{h}, {size} %");
        }
    }

    [Test]
    public void SafeAreaMovesTheArcInward()
    {
        float x = layout.X(TouchButton.Slot1), y = layout.Y(TouchButton.Slot1);
        layout.Resolve(2400, 1080, 405, 100, false, 80, 0, 90, 40);
        Assert.That(layout.X(TouchButton.Slot1), Is.EqualTo(x - 90).Within(0.01));
        Assert.That(layout.Y(TouchButton.Slot1), Is.EqualTo(y - 40).Within(0.01));
    }

    [TestCase(145f, 0f)]
    [TestCase(0f, 145f)]
    public void ACameraHoleOnEitherSideCoversNoButton(float left, float right)
    {
        // 6.7 inch, 3120x1440, 512 dpi, the hole at the end the phone is turned to
        foreach (int size in new[] { TouchLayout.SizeDefault, TouchLayout.SizeMax })
            foreach (bool mirrored in new[] { false, true })
            {
                layout.Resolve(3120, 1440, 512, size, mirrored, left, 0, right, 0);
                for (var b = TouchButton.Slot1; b <= TouchButton.Cancel; b++)
                {
                    Assert.That(layout.X(b) - layout.Radius(b), Is.GreaterThanOrEqualTo(left - 0.5f), $"{b} left");
                    Assert.That(layout.X(b) + layout.Radius(b), Is.LessThanOrEqualTo(3120 - right + 0.5f), $"{b} right");
                    Assert.That(layout.Y(b) - layout.Radius(b), Is.GreaterThanOrEqualTo(-0.5f), $"{b} top");
                    Assert.That(layout.InStickZone(layout.X(b)), Is.False, $"{b} in the stick's third");
                }
            }
    }

    [Test]
    public void APhoneTurnedRoundKeepsEveryButtonInItsPlace()
    {
        foreach (bool mirrored in new[] { false, true })
        {
            layout.Resolve(3120, 1440, 512, 100, mirrored, 145, 0, 0, 0);
            var was = new (float X, float Y)[(int)TouchButton.Cancel + 1];
            for (var b = TouchButton.Slot1; b <= TouchButton.Cancel; b++) was[(int)b] = (layout.X(b), layout.Y(b));
            layout.Resolve(3120, 1440, 512, 100, mirrored, 0, 0, 145, 0);
            for (var b = TouchButton.Slot1; b <= TouchButton.Cancel; b++) Assert.That((layout.X(b), layout.Y(b)), Is.EqualTo(was[(int)b]), $"{b}");
        }
    }

    [Test]
    public void AMonitorIsLaidOutAsATabletAndAPhoneByItsOwnDensity()
    {
        layout.Resolve(1920, 1080, 96, 100, false);
        Assert.That(layout.PxPerMm, Is.EqualTo(1080 / TouchLayout.ShortSideMm).Within(1e-3));
        Assert.That(layout.Radius(TouchButton.Slot2) * 2, Is.GreaterThan(60), "a button's width in pixels");
        layout.Resolve(3120, 1440, 512, 100, false);
        Assert.That(layout.PxPerMm, Is.EqualTo(512 / 25.4f).Within(1e-3));
    }

    [Test]
    public void HiddenButtonsTakeNoFinger()
    {
        var (x, y) = At(TouchButton.Interact);
        layout.Show(TouchButton.Interact, false);
        Assert.That(layout.Hit(x, y), Is.EqualTo(TouchButton.None));
    }

    // ---- taps, slips, flicks ----

    [Test]
    public void ATapUsesTheSlotOnce()
    {
        for (int p = 0; p < TouchLayout.Places; p++)
            Assert.That(Swipe((TouchButton)p, 0, 0, 60, p * 1000), Is.EqualTo(new[] { new TouchEvent(TouchAct.SlotUse, (TouchButton)p, p, 0, 0) }));
    }

    [Test]
    public void ATapThatSlipsIsNeverAFlick()
    {
        for (int p = 0; p < TouchLayout.Places; p++)
            for (int deg = 0; deg < 360; deg += 15)
                foreach (float mm in new[] { 1f, 2.4f, 3f, 4.9f })
                    foreach (double ms in new[] { 40.0, 110, 200 })
                    {
                        float a = deg * MathF.PI / 180;
                        var got = Swipe((TouchButton)p, MathF.Cos(a) * mm, MathF.Sin(a) * mm, ms);
                        Assert.That(got.TrueForAll(e => e.Slot == p), Is.True, $"place {p}, {deg} degrees, {mm} mm, {ms} ms");
                        Assert.That(got.Count, Is.GreaterThan(0));
                        Assert.That(reader.Page, Is.Zero);
                    }
    }

    [Test]
    public void AFlickOutUsesTheSecondPageAndInTheThird()
    {
        for (int p = 0; p < TouchLayout.Places; p++)
        {
            var b = (TouchButton)p;
            var (ox, oy) = Out(b);
            Assert.That(Swipe(b, ox * 8, oy * 8, 130), Is.EqualTo(new[] { new TouchEvent(TouchAct.SlotUse, b, p + 8, 0, 0) }), $"{b} out");
            var inward = Swipe(b, -ox * 8, -oy * 8, 130);
            if (p < 6) Assert.That(inward, Is.EqualTo(new[] { new TouchEvent(TouchAct.SlotUse, b, p + 16, 0, 0) }), $"{b} in");
            else Assert.That(inward, Is.Empty, "the third page ends at slot 22");
            Assert.That(reader.Page, Is.Zero, "the page shown stays");
        }
    }

    /// <summary>At six frames a second a flick takes longer than its limit, and a stall eats a whole tap: still a flick and a tap.</summary>
    [Test]
    public void ASlowGameStillReadsAFlickAndATap()
    {
        var (x, y) = At(TouchButton.Slot3);
        var o = Out(TouchButton.Slot3);
        reader.Down(1, x, y, 0);
        reader.Tick(160);
        reader.Move(1, x + Mm(4) * o.X, y - Mm(4) * o.Y, 160);
        reader.Tick(320);
        reader.Up(1, x + Mm(7) * o.X, y - Mm(7) * o.Y, 480);
        var e = Events();
        Assert.That(e, Has.Count.EqualTo(1));
        Assert.That((e[0].Act, e[0].Slot), Is.EqualTo((TouchAct.SlotUse, TouchLayout.Places + 2)), "page 2, not the first page's skill");

        Array.Fill(reader.Uses, TouchUse.Held);
        reader.Down(1, x, y, 1000);
        reader.Tick(1600);
        reader.Up(1, x, y, 1600);
        e = Events();
        Assert.That(e, Has.Count.EqualTo(1));
        Assert.That((e[0].Act, e[0].Slot), Is.EqualTo((TouchAct.SlotUse, 2)), "a tap, no hold");
    }

    [Test]
    public void AFlickToAnEmptySlotCastsNothing()
    {
        reader.Uses[9] = TouchUse.Empty;
        var (ox, oy) = Out(TouchButton.Slot2);
        Assert.That(Swipe(TouchButton.Slot2, ox * 8, oy * 8, 130), Is.Empty);
    }

    [Test]
    public void AFlickAlongTheArcTurnsThePage()
    {
        foreach (bool mirrored in new[] { false, true })
        {
            layout.Resolve(2400, 1080, 405, 100, mirrored);
            var (ox, oy) = Out(TouchButton.Slot3);
            float s = mirrored ? -1 : 1;   // up over the thumb
            Assert.That(Swipe(TouchButton.Slot3, oy * 8 * s, -ox * 8 * s, 130), Is.Empty);
            Assert.That(reader.Page, Is.EqualTo(1), $"mirrored {mirrored}");
            Assert.That(Swipe(TouchButton.Slot3, -oy * 8 * s, ox * 8 * s, 130, 200), Is.Empty);
            Assert.That(reader.Page, Is.Zero);
        }
    }

    // ---- pages ----

    [Test]
    public void EverySlotOfEveryPageIsWithinTwoTouches()
    {
        for (int slot = 0; slot < TouchLayout.Slots; slot++)
        {
            double at = slot * 10000;
            for (int i = 0; i < slot / 8; i++) Assert.That(Swipe(TouchButton.Page, 0, 0, 50, at + i * 100), Is.Empty);
            var b = (TouchButton)(slot % 8);
            Assert.That(Swipe(b, 0, 0, 50, at + 500), Is.EqualTo(new[] { new TouchEvent(TouchAct.SlotUse, b, slot, 0, 0) }));
            Assert.That(reader.Page, Is.Zero, "the first page again after a cast");
            if (slot < 8) continue;
            var (ox, oy) = Out(b);
            float s = slot < 16 ? 8 : -8;
            Assert.That(Swipe(b, ox * s, oy * s, 130, at + 1000)[0].Slot, Is.EqualTo(slot), "one flick reaches it");
        }
    }

    [Test]
    public void ThePageGoesBackAfterThreeSeconds()
    {
        Swipe(TouchButton.Page, 0, 0, 50);
        Frames(3000);
        Assert.That(reader.Page, Is.EqualTo(1));
        Frames(3051);
        Assert.That(reader.Page, Is.Zero);
    }

    [Test]
    public void ThePageWaitsForAFingerOnTheArc()
    {
        Swipe(TouchButton.Page, 0, 0, 50);
        reader.Down(1, layout.X(TouchButton.Slot3), layout.Y(TouchButton.Slot3), 2900);
        Frames(5000);
        Assert.That(reader.Page, Is.EqualTo(1));
        reader.Up(1, layout.X(TouchButton.Slot3), layout.Y(TouchButton.Slot3), 5010);
        Assert.That(Events()[^1], Is.EqualTo(new TouchEvent(TouchAct.SlotUp, TouchButton.Slot3, 10, 0, 0)));
        Assert.That(reader.Page, Is.Zero);
    }

    [Test]
    public void KeepPageStays()
    {
        reader.KeepPage = true;
        Swipe(TouchButton.Page, 0, 0, 50);
        Frames(60000);
        Assert.That(Swipe(TouchButton.Slot1, 0, 0, 50, 60000)[0].Slot, Is.EqualTo(8));
        Assert.That(reader.Page, Is.EqualTo(1));
    }

    // ---- hold, aim, cancel ----

    [Test]
    public void ASlotThatDoesNotAimHoldsSooner()
    {
        reader.Uses[0] = TouchUse.Held;
        var (x, y) = At(TouchButton.Slot1);
        reader.Down(1, x, y, 0);
        Frames(TouchReader.HoldMs - 1);
        Assert.That(Events(), Is.Empty);
        Frames(TouchReader.HoldMs);
        Assert.That(Events(), Has.Count.EqualTo(1));
    }

    [Test]
    public void AStillFingerHoldsTheKeyUntilItLifts()
    {
        var (x, y) = At(TouchButton.Slot1);
        reader.Down(1, x, y, 0);
        Frames(TouchReader.AimHoldMs - 1);
        Assert.That(Events(), Is.Empty);
        Frames(TouchReader.AimHoldMs);
        Assert.That(Events(), Is.EqualTo(new[] { new TouchEvent(TouchAct.SlotDown, TouchButton.Slot1, 0, 0, 0) }));
        Frames(4000);
        Assert.That(Events(), Is.Empty);
        reader.Move(1, x + Mm(10), y, 4100);
        Assert.That((reader.AimX, reader.AimY), Is.EqualTo((1f, 0f)), "a drag turns the held skill");
        Assert.That(reader.CanCancel, Is.False);
        reader.Up(1, x + Mm(10), y, 4200);
        Assert.That(Events(), Is.EqualTo(new[] { new TouchEvent(TouchAct.SlotUp, TouchButton.Slot1, 0, 0, 0) }));
        Assert.That(reader.AimSlot, Is.EqualTo(-1));
    }

    [Test]
    public void ADragAimsAndTheLiftCasts()
    {
        var got = Swipe(TouchButton.Slot3, 0, 12, 600);
        Assert.That(got, Has.Count.EqualTo(1));
        Assert.That(got[0].Act, Is.EqualTo(TouchAct.SlotUse));
        Assert.That(got[0].Slot, Is.EqualTo(2));
        Assert.That(got[0].Y, Is.EqualTo(1f).Within(1e-4));
    }

    [Test]
    public void ALiftOnTheCancelMarkCastsNothing()
    {
        var (x, y) = At(TouchButton.Slot3);
        reader.Down(1, x, y, 0);
        reader.Move(1, x, y - Mm(8), 50);
        Frames(300);
        Assert.That(reader.CanCancel, Is.True);
        reader.Move(1, layout.X(TouchButton.Cancel), layout.Y(TouchButton.Cancel), 400);
        Assert.That(reader.OnCancel, Is.True);
        reader.Up(1, layout.X(TouchButton.Cancel), layout.Y(TouchButton.Cancel), 450);
        Assert.That(Events(), Is.Empty);
        Assert.That(reader.CanCancel, Is.False);
    }

    [Test]
    public void AnAimBackOnItsButtonCastsWithoutADirection()
    {
        var (x, y) = At(TouchButton.Slot3);
        reader.Down(1, x, y, 0);
        reader.Move(1, x, y - Mm(8), 50);
        Frames(300);
        reader.Up(1, x, y, 500);
        Assert.That(Events(), Is.EqualTo(new[] { new TouchEvent(TouchAct.SlotUse, TouchButton.Slot3, 2, 0, 0) }));
    }

    [Test]
    public void ADraggedBuffIsCancelledOffItsButton()
    {
        reader.Uses[2] = TouchUse.Press;
        Assert.That(Swipe(TouchButton.Slot3, 0, 12, 600), Is.Empty);
        var (x, y) = At(TouchButton.Slot3);
        reader.Down(1, x, y, 1000);
        reader.Move(1, x, y - Mm(6), 1050);
        Frames(1300);
        reader.Up(1, x, y - Mm(5.5f), 1400);
        Assert.That(Events(), Is.EqualTo(new[] { new TouchEvent(TouchAct.SlotUse, TouchButton.Slot3, 2, 0, 0) }));
    }

    [Test]
    public void AChargeStartsOnThePressAndEndsOnTheLift()
    {
        reader.Uses[1] = TouchUse.Held;
        var (x, y) = At(TouchButton.Slot2);
        reader.Down(1, x, y, 0);
        reader.Move(1, x - Mm(10), y, 60);
        Frames(230);
        Assert.That(Events(), Is.EqualTo(new[] { new TouchEvent(TouchAct.SlotDown, TouchButton.Slot2, 1, -1, 0) }));
        Assert.That(reader.CanCancel, Is.False);
        reader.Up(1, x - Mm(10), y, 900);
        Assert.That(Events(), Is.EqualTo(new[] { new TouchEvent(TouchAct.SlotUp, TouchButton.Slot2, 1, 0, 0) }));
    }

    [Test]
    public void TheChainPlaceIsOneUseForOnePress()
    {
        reader.ChainPlace = 1;
        var (x, y) = At(TouchButton.Slot2);
        reader.Down(1, x, y, 0);
        for (int t = 0; t < 5000; t += 16) reader.Tick(t);
        reader.Up(1, x, y, 5000);
        Assert.That(Events(), Is.EqualTo(new[] { new TouchEvent(TouchAct.SlotUse, TouchButton.Slot2, 1, 0, 0) }));
    }

    /// <summary>The chain is the first page's: the same place holds its own slot on page 2, and a flick out from it uses that.</summary>
    [Test]
    public void TheChainPlaceHoldsItsOwnSlotOnTheOtherPages()
    {
        reader.ChainPlace = 1;
        var (ox, oy) = Out(TouchButton.Slot2);
        Assert.That(Swipe(TouchButton.Slot2, ox * 8, oy * 8, 120)[0].Slot, Is.EqualTo(layout.SlotOf(1, 1)));
        reader.TurnPage(1, 200);
        var (x, y) = At(TouchButton.Slot2);
        reader.Down(1, x, y, 300);
        Frames(300 + TouchReader.AimHoldMs);
        Assert.That(Events(), Is.EqualTo(new[] { new TouchEvent(TouchAct.SlotDown, TouchButton.Slot2, layout.SlotOf(1, 1), 0, 0) }));
    }

    /// <summary>The guide's arrow at a skill's slot: its place on the page shown, else the page button.</summary>
    [Test]
    public void ASlotIsBehindItsPlaceOrThePageButton()
    {
        Assert.That(reader.ButtonOf(1), Is.EqualTo(TouchButton.Slot2));
        Assert.That(reader.ButtonOf(layout.SlotOf(1, 1)), Is.EqualTo(TouchButton.Page));
        reader.TurnPage(1, 0);
        Assert.That(reader.ButtonOf(layout.SlotOf(1, 1)), Is.EqualTo(TouchButton.Slot2));
        Assert.That(reader.ButtonOf(1), Is.EqualTo(TouchButton.Page));
        Assert.That(reader.ButtonOf(-1), Is.EqualTo(TouchButton.None));
        Assert.That(reader.ButtonOf(TouchLayout.Slots), Is.EqualTo(TouchButton.None));
    }

    // ---- several fingers ----

    [Test]
    public void StickCameraAndSkillAtOnce()
    {
        reader.Down(0, 300, 800, 0);
        reader.Move(0, 300, 800 - layout.StickRadius * 2, 20);
        reader.Down(1, 1300, 300, 30);
        reader.Move(1, 1300 + Mm(5), 300, 40);
        reader.Move(1, 1300 + Mm(9), 300, 50);
        var (x, y) = At(TouchButton.Slot1);
        reader.Down(2, x, y, 60);
        Frames(60 + TouchReader.AimHoldMs);
        Assert.That((reader.StickX, reader.StickY, reader.StickLean), Is.EqualTo((0f, 1f, 1f)));
        reader.TakeLook(out float lx, out float ly);
        Assert.That(lx, Is.EqualTo(Mm(4)).Within(0.01));
        Assert.That(ly, Is.Zero);
        Assert.That(Events(), Is.EqualTo(new[] { new TouchEvent(TouchAct.SlotDown, TouchButton.Slot1, 0, 0, 0) }));
        reader.Up(0, 300, 500, 500);
        Assert.That(reader.StickLean, Is.Zero);
        Assert.That(reader.Pressed(TouchButton.Slot1), Is.True, "another finger's lift leaves the skill held");
    }

    [Test]
    public void AFingerKeepsTheControlItBeganOn()
    {
        reader.Down(0, 300, 800, 0);
        reader.Move(0, layout.X(TouchButton.Slot1), layout.Y(TouchButton.Slot1), 100);
        Frames(1000);
        reader.Up(0, layout.X(TouchButton.Slot1), layout.Y(TouchButton.Slot1), 1100);
        Assert.That(Events(), Is.Empty);
    }

    [Test]
    public void TwoFingersZoomAndNeitherTurnsNorTaps()
    {
        reader.Down(1, 1200, 400, 0);
        reader.Down(2, 1400, 400, 10);
        reader.Move(2, 1400 + Mm(6), 400, 30);
        reader.Move(1, 1200 - Mm(6), 400, 40);
        Assert.That(reader.TakePinch(), Is.EqualTo(12f).Within(0.01));
        reader.TakeLook(out float lx, out _);
        Assert.That(lx, Is.Zero);
        reader.Up(1, 1200 - Mm(6), 400, 60);
        reader.Up(2, 1400 + Mm(6), 400, 70);
        Assert.That(Events(), Is.Empty);
    }

    [Test]
    public void AThirdCameraFingerDoesNotZoom()
    {
        reader.Down(1, 1300, 400, 0);
        reader.Down(2, 1400, 400, 0);
        reader.Down(3, 1300, 900, 0);
        reader.Move(3, 1301, 900, 10);
        Assert.That(reader.TakePinch(), Is.EqualTo(0f).Within(0.1f), "the third finger is no part of the pinch");
        reader.Move(1, 1301, 400, 20);
        reader.Move(2, 1401, 400, 30);
        Assert.That(reader.TakePinch(), Is.EqualTo(0f).Within(0.1f), "the first two stay as far apart as they were");
        reader.Up(1, 1301, 400, 40);
        reader.Move(2, 1402, 400, 50);
        Assert.That(MathF.Abs(reader.TakePinch()), Is.LessThan(0.5f), "the two left start from where they are");
    }

    [Test]
    public void AHeldSkillKeepsItsAimWhenAnotherSlotIsUsed()
    {
        reader.Uses[1] = TouchUse.Held;
        var (x, y) = At(TouchButton.Slot2);
        reader.Down(1, x, y, 0);
        Frames(TouchReader.HoldMs);
        reader.Move(1, x - Mm(9), y, 200);
        Assert.That((reader.AimSlot, reader.AimX), Is.EqualTo((1, -1f)));
        var (x2, y2) = At(TouchButton.Slot5);
        reader.Down(2, x2, y2, 210);
        reader.Move(2, x2, y2 - Mm(9), 220);
        Frames(210 + TouchReader.FlickMs);
        Assert.That(reader.AimSlot, Is.EqualTo(4));
        reader.Up(2, x2, y2 - Mm(9), 500);
        Assert.That((reader.AimSlot, reader.AimButton, reader.AimX), Is.EqualTo((1, TouchButton.Slot2, -1f)), "the finger still down aims again");
        reader.Up(1, x - Mm(9), y, 600);
        Assert.That(reader.AimSlot, Is.EqualTo(-1));
    }

    [Test]
    public void ShortTapsOnTheFieldAreClicks()
    {
        reader.Down(1, 1300, 300, 0);
        reader.Up(1, 1302, 300, 90);
        reader.Down(1, 300, 700, 100);
        reader.Up(1, 300, 700, 190);
        reader.Down(1, 1300, 300, 200);
        Frames(850);
        reader.Up(1, 1300, 300, 900);
        Assert.That(Events(), Is.EqualTo(new[]
        {
            new TouchEvent(TouchAct.FieldTap, TouchButton.None, -1, 1302, 300), new TouchEvent(TouchAct.FieldTap, TouchButton.None, -1, 300, 700),
            new TouchEvent(TouchAct.FieldHold, TouchButton.None, -1, 1300, 300),
        }));
    }

    [Test]
    public void OnlyAStillFingerAloneHoldsOnTheField()
    {
        reader.Down(1, 1300, 300, 0);
        reader.Move(1, 1300 + Mm(4), 300, 50);
        Frames(900);
        reader.Up(1, 1300 + Mm(4), 300, 950);
        Assert.That(Events(), Is.Empty, "a finger that turns the camera");
        reader.Down(1, 1300, 300, 1000);
        reader.Down(2, 1100, 300, 1010);
        Frames(1900);
        reader.Up(2, 1100, 300, 1950);
        reader.Up(1, 1300, 300, 2000);
        Assert.That(Events(), Is.Empty, "two fingers");
        reader.Down(1, 300, 350, 2100);
        Frames(2900);
        Assert.That(Events(), Is.EqualTo(new[] { new TouchEvent(TouchAct.FieldHold, TouchButton.None, -1, 300, 350) }), "once, on the stick's side too");
    }

    /// <summary>The menu a hold opens takes the move and skill keys: it does not open under a thumb that steers.</summary>
    [Test]
    public void AFingerHeldOnTheFieldWhileAnotherSteersOpensNoMenu()
    {
        reader.Down(1, layout.StickX, layout.StickY, 0);
        reader.Move(1, layout.StickX + Mm(5), layout.StickY, 50);
        reader.Down(2, 1300, 300, 100);
        Frames(900);
        Assert.That(reader.StickHeld, Is.True);
        Assert.That(Events().Where(e => e.Act == TouchAct.FieldHold), Is.Empty);
        reader.Up(1, layout.StickX + Mm(5), layout.StickY, 950);
        Frames(1900);
        Assert.That(Events().Where(e => e.Act == TouchAct.FieldHold), Is.Empty, "nor when the thumb lifts later");
    }

    [Test]
    public void AThumbThatWaitsOnTheStickOpensNoMenu()
    {
        reader.Down(1, layout.StickX, layout.StickY, 0);
        Frames(900);
        Assert.That(reader.StickHeld, Is.True);
        reader.Up(1, layout.StickX, layout.StickY, 950);
        Assert.That(Events(), Is.Empty);
        float beside = layout.StickRadius + 1f;
        reader.Down(1, layout.StickX, layout.StickY - beside, 1000);
        Frames(1900);
        Assert.That(Events(), Is.EqualTo(new[] { new TouchEvent(TouchAct.FieldHold, TouchButton.None, -1, layout.StickX, layout.StickY - beside) }), "beside its circle");
    }

    [Test]
    public void ALostFingerCastsNothingAndHoldsNothing()
    {
        var (x, y) = At(TouchButton.Slot3);
        reader.Down(1, x, y, 0);
        reader.Up(1, x, y, 50, lost: true);
        Assert.That(Events(), Is.Empty);
        reader.Down(1, x, y, 100);
        Frames(400);
        reader.Down(1, x, y, 500);          // the same finger again: its lift was lost
        var got = Events();
        Assert.That(got[0].Act, Is.EqualTo(TouchAct.SlotDown));
        Assert.That(got[1].Act, Is.EqualTo(TouchAct.SlotUp));
    }

    [Test]
    public void ReleaseAllLetsGoOfEverything()
    {
        var (x, y) = At(TouchButton.Slot1);
        var (jx, jy) = At(TouchButton.Jump);
        reader.Down(0, 300, 800, 0);
        reader.Move(0, 300, 500, 10);
        reader.Down(1, x, y, 20);
        reader.Down(2, jx, jy, 20);
        Frames(300);
        Events();
        reader.ReleaseAll();
        Assert.That(Events(), Is.EquivalentTo(new[]
        {
            new TouchEvent(TouchAct.SlotUp, TouchButton.Slot1, 0, 0, 0), new TouchEvent(TouchAct.ButtonUp, TouchButton.Jump, -1, 0, 0),
        }));
        Assert.That(reader.StickLean, Is.Zero);
        reader.Move(0, 300, 300, 400);
        Frames(900);
        reader.Up(1, x, y, 1000);
        Assert.That(Events(), Is.Empty, "a finger still down does nothing more");
        Assert.That(reader.StickLean, Is.Zero);
        reader.Down(1, x, y, 1100);
        reader.Up(1, x, y, 1150);
        Assert.That(Events(), Has.Count.EqualTo(1));
    }

    [Test]
    public void ReadingFingersAllocatesNothing()
    {
        var (x, y) = At(TouchButton.Slot1);
        void Round(double t)
        {
            reader.Down(0, 300, 800, t);
            reader.Down(1, x, y, t);
            for (int i = 0; i < 20; i++) { reader.Move(0, 300 + i * 5, 800, t + i * 16); reader.Move(1, x + i * 5, y, t + i * 16); reader.Tick(t + i * 16); }
            reader.Up(0, 400, 800, t + 400);
            reader.Up(1, x, y, t + 400);
            while (reader.Next(out _)) { }
        }
        for (int i = 0; i < 50; i++) Round(i * 1000);
        // the rounds' clock runs on (a round starts a second after the last): the 100 rounds are cut into 5 parts, not run again
        long bytes = Alloc.LeastOfParts(5, k => { for (int i = 50 + k * 20; i < 70 + k * 20; i++) Round(i * 1000); });
        Assert.That(bytes, Is.LessThan(256));
    }
}

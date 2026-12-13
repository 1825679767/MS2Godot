using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>UGCKeyController (uiugccubepalettedialog.cpp:2136-2216): the F1-F3 mode switch and what each mode lets the
/// mouse do.</summary>
public class UgcKeyControllerTests
{
    [Test]
    public void TheControllerStartsInModeOne()
    {
        var k = new UgcKeyController();
        Assert.That(k.Mode, Is.EqualTo(UgcKeyMode.Pick));
        Assert.That((k.Picks, k.PickSkips, k.PlaceRemove, k.Wheel), Is.EqualTo((true, true, true, true)));
    }

    [Test]
    public void FOneTakesEveryMouseActionAwayAndFTwoBringsThemBack()
    {
        var k = new UgcKeyController();
        Assert.That(k.KeyReleased(0x3b, inCubeMode: true), Is.True);
        Assert.That(k.Mode, Is.EqualTo(UgcKeyMode.Plain));
        Assert.That((k.Picks, k.PickSkips, k.PlaceRemove, k.Wheel), Is.EqualTo((false, false, false, false)));
        Assert.That(k.KeyReleased(0x3c, inCubeMode: true), Is.True);
        Assert.That(k.Mode, Is.EqualTo(UgcKeyMode.Pick));
        Assert.That((k.Picks, k.PlaceRemove, k.Wheel), Is.EqualTo((true, true, true)));
    }

    [Test]
    public void FThreePicksWithoutTheSkipsAndHasNoWheel()
    {
        var k = new UgcKeyController();
        Assert.That(k.KeyReleased(0x3d, inCubeMode: true), Is.True);
        Assert.That(k.Mode, Is.EqualTo(UgcKeyMode.PickAll));
        Assert.That((k.Picks, k.PickSkips, k.PlaceRemove, k.Wheel), Is.EqualTo((true, false, true, false)));
    }

    [Test]
    public void TheKeysDoNothingOutsideCubeModeOrForOtherKeys()
    {
        var k = new UgcKeyController();
        Assert.That(k.KeyReleased(0x3b, inCubeMode: false), Is.False);
        Assert.That(k.Mode, Is.EqualTo(UgcKeyMode.Pick));
        Assert.That(k.KeyReleased(0x3e, inCubeMode: true), Is.False);
        Assert.That(k.KeyReleased(0x39, inCubeMode: true), Is.False);
        Assert.That(k.Mode, Is.EqualTo(UgcKeyMode.Pick));
    }

    [Test]
    public void ModeOneHoldsTheWheelFromTheCameraEachFrameWithAGuide()
    {
        // UGCKeyMode1::vfunc_1 (:1977) sets the UI service's flag, and GetMouseDelta then gives the wheel as 0 to the zoom keys
        var k = new UgcKeyController();
        Assert.That(k.WheelHeld, Is.False);
        k.Frame(inCubeMode: true, hasGuide: false);
        Assert.That(k.WheelHeld, Is.False, "no construction guide: the mode returns before the flag");
        k.Frame(inCubeMode: true, hasGuide: true);
        Assert.That(k.WheelHeld, Is.True);
        k.Frame(inCubeMode: true, hasGuide: false);
        Assert.That(k.WheelHeld, Is.True, "the flag stays as it was without a guide");
        k.Frame(inCubeMode: false, hasGuide: true);
        Assert.That(k.WheelHeld, Is.True, "out of cube mode vfunc_0 returns first");
    }

    [Test]
    public void FOneAndFThreeGiveTheWheelBackAndTheCloseLetsItGo()
    {
        var k = new UgcKeyController();
        k.Frame(inCubeMode: true, hasGuide: true);
        k.KeyReleased(0x3b, inCubeMode: true);
        k.Frame(inCubeMode: true, hasGuide: false);
        Assert.That(k.WheelHeld, Is.False, "UGCKeyMode::vfunc_1 lets it go with no guide check");
        k.KeyReleased(0x3c, inCubeMode: true);
        k.Frame(inCubeMode: true, hasGuide: true);
        Assert.That(k.WheelHeld, Is.True);
        k.KeyReleased(0x3d, inCubeMode: true);
        k.Frame(inCubeMode: true, hasGuide: false);
        Assert.That(k.WheelHeld, Is.True, "UGCKeyMode2::vfunc_1 needs the guide too");
        k.Frame(inCubeMode: true, hasGuide: true);
        Assert.That(k.WheelHeld, Is.False);
        k.KeyReleased(0x3c, inCubeMode: true);
        k.Frame(inCubeMode: true, hasGuide: true);
        k.PaletteClosed();
        Assert.That(k.WheelHeld, Is.False, "the palette's vfunc_67 (:809)");
    }
}

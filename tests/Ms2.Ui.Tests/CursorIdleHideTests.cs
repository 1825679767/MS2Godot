using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The cursor's idle hide rule (<see cref="CursorIdleHide"/>, GitHub issue riyukuro/MS2Godot#186): keyboard control
/// type only, in play with nothing open that needs the mouse, and the idle clock.</summary>
public class CursorIdleHideTests
{
    // Allowed(mouseControl, active, inPlay, uiOpen, popupShown, buttonHeld, padCursorMode)
    [Test]
    public void KeyboardInPlayWithNothingOpenMayHide() =>
        Assert.That(CursorIdleHide.Allowed(false, true, true, false, false, false, false), Is.True);

    [Test]
    public void MouseAndKeyboardNeverHides() =>
        Assert.That(CursorIdleHide.Allowed(true, true, true, false, false, false, false), Is.False);

    [Test]
    public void EveryBlockStopsIt()
    {
        Assert.That(CursorIdleHide.Allowed(false, false, true, false, false, false, false), Is.False, "the window is inactive");
        Assert.That(CursorIdleHide.Allowed(false, true, false, false, false, false, false), Is.False, "login, server and character screens (not in play)");
        Assert.That(CursorIdleHide.Allowed(false, true, true, true, false, false, false), Is.False, "a dialog, popup menu or message box is open");
        Assert.That(CursorIdleHide.Allowed(false, true, true, false, true, false, false), Is.False, "a Godot window is shown");
        Assert.That(CursorIdleHide.Allowed(false, true, true, false, false, true, false), Is.False, "a mouse button is held (click, drag)");
        Assert.That(CursorIdleHide.Allowed(false, true, true, false, false, false, true), Is.False, "the pad's cursor mode");
    }

    [Test]
    public void ShownWaitsOutTheIdleTimeThenHides()
    {
        double wait = CursorIdleHide.NextCheck(false, true, 1000, 3.0, out bool hide);
        Assert.That(hide, Is.False);
        Assert.That(wait, Is.EqualTo(2.0).Within(1e-9), "the rest of the idle time");
        CursorIdleHide.NextCheck(false, true, 3000, 3.0, out hide);
        Assert.That(hide, Is.True, "idle time over");
    }

    [Test]
    public void ABlockedCursorRechecksSoonAndNeverHides()
    {
        double wait = CursorIdleHide.NextCheck(false, false, 60_000, 3.0, out bool hide);
        Assert.That(hide, Is.False);
        Assert.That(wait, Is.EqualTo(CursorIdleHide.RecheckSeconds), "so the idle time starts soon after the block ends");
    }

    [Test]
    public void AHiddenCursorRechecksSoon()
    {
        double wait = CursorIdleHide.NextCheck(true, true, 60_000, 3.0, out bool hide);
        Assert.That(hide, Is.False);
        Assert.That(wait, Is.EqualTo(CursorIdleHide.RecheckSeconds));
    }

    [Test]
    public void IdleHideIsTheHideUiKeysNoCursorMode()
    {
        Assert.That(SystemCursorShapes.Mode(true, true, false, false, 0, false, true), Is.EqualTo((false, true, false)), "movie off, OS cursor hidden");
        Assert.That(SystemCursorShapes.Mode(true, true, false, true, 0, false, true), Is.EqualTo((false, true, false)), "with the system cursor option too");
        Assert.That(SystemCursorShapes.Mode(false, true, false, false, 0, false, true), Is.EqualTo((false, false, false)), "inactive window: the OS arrow as before");
        Assert.That(SystemCursorShapes.Mode(true, true, false, false, 0), Is.EqualTo((true, true, false)), "not idle: unchanged");
    }
}

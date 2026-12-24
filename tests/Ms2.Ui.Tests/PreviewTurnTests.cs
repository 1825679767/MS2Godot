using System.Collections.Generic;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// GitHub issue #54: a right-button drag turns the preview character on the character select and character creation
/// screens by UICameraEditDialog's rule (uicameraeditdialog.cpp:334-356 and :420-429): (x - pressed x) / 256 * 180 degrees
/// added to the rotation at the press, the face toward the drag. Both screens share <see cref="PreviewTurn"/>.
/// </summary>
[TestFixture]
public class PreviewTurnTests
{
    const float Rate = 180f / 256f;

    /// <summary>Where a character that faces +Z (toward a camera looking down -Z, whose right is +X) faces after the turn.</summary>
    static (float x, float z) Face(PreviewTurn t) => (MathF.Sin(t.YawRadians), MathF.Cos(t.YawRadians));

    /// <summary>The rate is the client's 180 degrees per 256 pixels (this compiles on the earlier 0.8 rate and fails by value there);
    /// the sign and the press-point angle are checked through the scene's input path by the headless lobby_turn check.</summary>
    [Test]
    public void TheRateIs180DegreesPer256Pixels() => Assert.That(PreviewTurn.DegreesPerPixel, Is.EqualTo(180f / 256f));

    [Test]
    public void TheLostFocusEndsADragAndPutsTheCursorBack()
    {
        var cursors = new List<int>();
        var t = new PreviewTurn { SetCursor = cursors.Add };
        t.Drop();
        Assert.That(cursors, Is.Empty, "no drag, nothing to end");
        t.Button(PreviewTurn.RightButton, true, 500);
        t.Move(600);
        t.Drop();
        Assert.That((t.Dragging, t.Move(900)), Is.EqualTo((false, 100 * Rate)));
        Assert.That(cursors, Is.EqualTo(new[] { PreviewTurn.CursorRotate, PreviewTurn.CursorNormal }));
    }

    /// <summary>UICameraEditDialog::FUN_1418de980 sets the target's rotation, not the drag's.</summary>
    [Test]
    public void FacingTheSpawnWayLeavesAHeldDragItsPress()
    {
        var t = new PreviewTurn();
        t.Button(PreviewTurn.RightButton, true, 500);
        t.Move(600);
        t.Face();
        Assert.That((t.Yaw, t.Dragging), Is.EqualTo((0f, true)));
        Assert.That(t.Move(601), Is.EqualTo(101 * Rate).Within(1e-3));
    }

    [Test]
    public void ARightDragOf100PixelsTurnsTheFaceTowardTheDragByTheClientRate()
    {
        var t = new PreviewTurn();
        t.Button(PreviewTurn.RightButton, true, 500);
        for (int x = 510; x <= 600; x += 10) t.Move(x);
        t.Move(600);
        Assert.That(t.Yaw, Is.EqualTo(100 * Rate).Within(1e-3), "70.3125 degrees: dx / 256 * 180");
        Assert.That(t.YawRadians, Is.EqualTo(100 * Rate * MathF.PI / 180f).Within(1e-5));
        var (fx, fz) = Face(t);
        Assert.That(fx, Is.GreaterThan(0.9f), "toward the right of a camera facing the character");
        Assert.That(fz, Is.GreaterThan(0f));
    }

    [Test]
    public void ALeftDragTurnsTheFaceTowardTheLeft()
    {
        var t = new PreviewTurn();
        t.Button(PreviewTurn.RightButton, true, 500);
        t.Move(400);
        Assert.That(t.Yaw, Is.EqualTo(360 - 100 * Rate).Within(1e-3), "a negative angle wraps by 360, as the client does");
        Assert.That(Face(t).x, Is.LessThan(-0.9f));
    }

    [Test]
    public void TheAngleIsAbsoluteFromThePressPoint()
    {
        var t = new PreviewTurn();
        t.Button(PreviewTurn.RightButton, true, 500);
        t.Move(700);
        t.Move(600);   // the pointer came back part of the way: the angle follows the pointer, it does not add steps
        Assert.That(t.Yaw, Is.EqualTo(100 * Rate).Within(1e-3));
    }

    [Test]
    public void ANewPressStartsFromTheAngleKeptAndItsOwnPointer()
    {
        var t = new PreviewTurn();
        t.Button(PreviewTurn.RightButton, true, 500);
        t.Move(600);
        t.Button(PreviewTurn.RightButton, false, 600);
        Assert.That(t.Move(900), Is.EqualTo(100 * Rate).Within(1e-3), "a move without the button turns nothing, no snap back");
        t.Button(PreviewTurn.RightButton, true, 300);
        t.Move(400);
        Assert.That(t.Yaw, Is.EqualTo(200 * Rate).Within(1e-3));
    }

    [Test]
    public void OtherButtonsDoNothing()
    {
        var t = new PreviewTurn();
        t.Button(1, true, 100);   // left
        t.Button(3, true, 100);   // middle
        Assert.That(t.Dragging, Is.False);
        Assert.That(t.Move(300), Is.EqualTo(0f));
        Assert.That(t.Yaw, Is.EqualTo(0f));
    }

    [Test]
    public void ANewCharacterStartsAtTheSpawnFacing()
    {
        var t = new PreviewTurn();
        t.Button(PreviewTurn.RightButton, true, 0);
        t.Move(300);
        t.Reset();   // a new job, gender or random look at creation, a new preview at select
        Assert.That(t.Yaw, Is.EqualTo(0f));
        Assert.That(t.Dragging, Is.False, "the press belonged to the old preview");
        Assert.That(t.Move(310), Is.EqualTo(0f));
    }

    /// <summary>vfunc_35 (@0x1418de060) returns before it clears the drag when the pointer is over the UI: the drag stays held and
    /// a later move still turns; a release off the UI ends it.</summary>
    [Test]
    public void ARightReleaseOverTheUiKeepsTheDrag()
    {
        var t = new PreviewTurn();
        t.Button(PreviewTurn.RightButton, true, 500);
        t.Move(600);
        t.Button(PreviewTurn.RightButton, false, 600, overUi: true);
        Assert.That(t.Dragging, Is.True, "a release over the UI keeps the drag");
        t.Move(700);
        Assert.That(t.Yaw, Is.EqualTo(200 * Rate).Within(1e-3), "the move after it still turns from the press point");
        t.Button(PreviewTurn.RightButton, false, 700);
        Assert.That(t.Dragging, Is.False);
    }

    /// <summary>vfunc_33 (@0x1418de010): a left press over the UI ends a held drag; a left press off the UI does not.</summary>
    [Test]
    public void ALeftPressOverTheUiEndsAHeldDrag()
    {
        var t = new PreviewTurn();
        t.Button(PreviewTurn.RightButton, true, 500);
        t.Button(PreviewTurn.LeftButton, true, 500);
        Assert.That(t.Dragging, Is.True, "a left press off the UI leaves the drag");
        t.Button(PreviewTurn.LeftButton, false, 500, overUi: true);
        Assert.That(t.Dragging, Is.True, "a left release does nothing");
        t.Button(PreviewTurn.LeftButton, true, 500, overUi: true);
        Assert.That(t.Dragging, Is.False, "a left press over the UI ends the drag");
        Assert.That(t.Move(800), Is.EqualTo(0f), "and the angle stays");
    }

    /// <summary>vfunc_36 (@0x1418de110) returns on the over-UI gate: a right press over the UI starts no drag.</summary>
    [Test]
    public void ARightPressOverTheUiStartsNoDrag()
    {
        var t = new PreviewTurn();
        t.Button(PreviewTurn.RightButton, true, 500, overUi: true);
        Assert.That(t.Dragging, Is.False);
    }

    /// <summary>
    /// GitHub issue #105 (character select): vfunc_36 (@0x1418de110) ends with GetMouseCursor(6)->ChangeType(4) (the rotate
    /// cursor) and vfunc_35 (@0x1418de060) with ChangeType(0) (the hand): the right press and release are the only lobby calls,
    /// the left button, the hover and a move set none.
    /// </summary>
    [Test]
    public void TheRightPressTurnsTheCursorToRotateAndTheReleaseBackToTheHand()
    {
        var types = new List<int>();
        var t = new PreviewTurn { SetCursor = types.Add };
        t.Move(300);
        t.Button(PreviewTurn.LeftButton, true, 300);
        t.Button(PreviewTurn.LeftButton, false, 300);
        Assert.That(types, Is.Empty, "hover, a move and the left button set no cursor");
        t.Button(PreviewTurn.RightButton, true, 500);
        Assert.That(types, Is.EqualTo(new[] { 4 }), "rotate (MouseCursorController type 4)");
        t.Move(600);
        t.Button(PreviewTurn.LeftButton, true, 600);
        Assert.That(types, Is.EqualTo(new[] { 4 }), "a move and a left press off the UI change nothing");
        t.Button(PreviewTurn.RightButton, false, 600);
        Assert.That(types, Is.EqualTo(new[] { 4, 0 }), "the release: the hand");
        t.Button(PreviewTurn.RightButton, false, 600);
        Assert.That(types, Is.EqualTo(new[] { 4, 0, 0 }), "a release with no drag still sends the hand");
    }

    /// <summary>The gates return before the ChangeType: over the UI neither the press nor the release touches the cursor, and
    /// with no target (GetTargetObject null) a press starts no drag and sets no cursor.</summary>
    [Test]
    public void TheCursorFollowsTheSameGatesAsTheDrag()
    {
        var types = new List<int>();
        var t = new PreviewTurn { SetCursor = types.Add };
        t.Button(PreviewTurn.RightButton, true, 500, overUi: true);
        t.Button(PreviewTurn.RightButton, false, 500, overUi: true);
        Assert.That(types, Is.Empty, "over the UI");
        t.Button(PreviewTurn.RightButton, true, 500, hasTarget: false);
        Assert.That(types, Is.Empty, "no preview character");
        Assert.That(t.Dragging, Is.False);
        t.Button(PreviewTurn.RightButton, true, 500);
        t.Button(PreviewTurn.RightButton, false, 500, overUi: true);
        Assert.That(types, Is.EqualTo(new[] { 4 }), "a release over the UI keeps the drag and the rotate cursor (vfunc_35 returns first)");
        Assert.That(t.Dragging, Is.True);
    }
}

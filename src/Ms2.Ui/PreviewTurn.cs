namespace Ms2.Ui;

/// <summary>
/// The turn of the preview character on the lobby maps (character select and character creation) by a right-button drag,
/// as UICameraEditDialog does it (uicameraeditdialog.cpp:334-356 vfunc_38 @0x1418ddcd0, :420-429 vfunc_36 @0x1418de110,
/// :400-410 vfunc_35 @0x1418de060): the right press keeps the pointer and the target's rotation z; every move sets the
/// rotation z to that rotation plus (x - pressed x) / 256 * 180 degrees, wrapped once into [0, 360]; the release only ends
/// the drag (the angle stays, no snap back). The left button, the wheel and a vertical drag do nothing. The rotation z of a
/// client entity is Godot's yaw about the up axis in the same direction (the model faces +Z at yaw 0), so a drag to the right
/// turns the face toward the drag. A new preview starts at the spawn facing again (<see cref="Reset"/>).
/// The press is gated by the scene (LobbyFieldScene.TurnPressBlocked, FUN_1418de260 @0x1418de260: the UI movie's cursor-over-UI
/// sample or a shown message box) and a double-click press starts no drag; this type only holds the angle.
/// The same gate decides the other two buttons' cases: a right release over the UI returns early and keeps the drag (vfunc_35
/// @0x1418de060), and a left press over the UI ends a held drag (vfunc_33 @0x1418de010); a left press elsewhere does nothing.
/// The client's m_bEnable, which UICharacterCreateDialog::vfunc_15 (uicameraeditdialog.cpp:1428) clears while the cursor is on the
/// edit item's part, is a part of the create scene's gate (CharacterCreateScene.TurnPressBlocked).
/// </summary>
public sealed class PreviewTurn
{
    /// <summary>Degrees of yaw per pixel dragged sideways: (dx / 256) * 180 (uicameraeditdialog.cpp:346).</summary>
    public const float DegreesPerPixel = 180f / 256f;

    /// <summary>Godot's MouseButton.Left.</summary>
    public const int LeftButton = 1;

    /// <summary>Godot's MouseButton.Right.</summary>
    public const int RightButton = 2;

    /// <summary>The cursor types the drag sets on the HUD cursor (GetMouseCursor(6)->ChangeType): the rotate cursor on the
    /// right press, the hand on the right release (<see cref="Hud.CameraEditDialogController.CursorDrag"/>, the same dialog).</summary>
    public const int CursorRotate = Hud.CameraEditDialogController.CursorDrag, CursorNormal = Hud.CameraEditDialogController.CursorNormal;

    /// <summary>GetMouseCursor(6)->ChangeType(type), through the one cursor path every dialog uses (null: no cursor movie).</summary>
    public Action<int> SetCursor;

    float pressX, pressYaw;

    /// <summary>The right button is held since a press.</summary>
    public bool Dragging { get; private set; }

    /// <summary>The turn so far, degrees about the up axis from the spawn facing, in [0, 360] (a drag to the right adds).</summary>
    public float Yaw { get; private set; }

    /// <summary>The turn in radians, to set as the preview's yaw (Rotation.Y) in Godot.</summary>
    public float YawRadians => Yaw * (MathF.PI / 180f);

    /// <summary>
    /// A mouse button press or release at pointer x <paramref name="x"/>; <paramref name="overUi"/> is the scene's
    /// FUN_1418de260 sample (the pointer over the UI movie, or a message box shown). A right press starts a drag unless over the UI
    /// (vfunc_36); a right release ends it unless over the UI (vfunc_35 returns first, the drag stays held); a left press over
    /// the UI ends a held drag (vfunc_33). Other buttons do nothing. The right press that starts a drag turns the cursor to
    /// <see cref="CursorRotate"/> (vfunc_36's ChangeType(4), only with a target: <paramref name="hasTarget"/>, GetTargetObject), the
    /// right release that is not over the UI to <see cref="CursorNormal"/> (vfunc_35's ChangeType(0), with or without a drag).
    /// </summary>
    public void Button(int button, bool pressed, float x, bool overUi = false, bool hasTarget = true)
    {
        if (button == LeftButton)
        {
            if (pressed && overUi) Dragging = false;
            return;
        }
        if (button != RightButton || overUi) return;
        if (!pressed) { Dragging = false; SetCursor?.Invoke(CursorNormal); return; }
        if (!hasTarget) return;
        Dragging = true;
        pressX = x;
        pressYaw = Yaw;
        SetCursor?.Invoke(CursorRotate);
    }

    /// <summary>A mouse move to pointer x <paramref name="x"/>: the new <see cref="Yaw"/>; unchanged outside a drag.</summary>
    public float Move(float x)
    {
        if (!Dragging) return Yaw;
        float z = pressYaw + (x - pressX) / 256f * 180f;
        if (z < 0f) z += 360f;
        if (360f < z) z -= 360f;
        Yaw = z;
        return z;
    }

    /// <summary>The window lost its focus: the button's release goes to another window, so the drag ends here (the client keeps
    /// turning the character with no button held).</summary>
    public void Drop()
    {
        if (!Dragging) return;
        Dragging = false;
        SetCursor?.Invoke(CursorNormal);
    }

    /// <summary>The target faces the spawn point's way again (UICameraEditDialog::FUN_1418de980, uicameraeditdialog.cpp:529: its
    /// rotation z is the spawn point's); a held drag goes on from the angle at its press.</summary>
    public void Face() => Yaw = 0f;

    /// <summary>A new preview was built: facing as it spawns, no drag held.</summary>
    public void Reset()
    {
        Dragging = false;
        Yaw = 0f;
    }
}

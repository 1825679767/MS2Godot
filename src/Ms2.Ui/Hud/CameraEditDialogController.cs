using Ms2.Avm2;

namespace Ms2.Ui.Hud;

/// <summary>
/// UICameraEditDialog in the game scene (dialog 0x4ef2, vfunc_48 @0x1418def90; movie uicameraeditdialog, GetTypeName
/// "CameraEditDialog", uicameraeditdialog.cpp:75-592): the beauty shop sub scene opens it (CUIService's open list for scene
/// 0x620001f, uiservice.cpp:782-783) and closes it when the scene is left (FUN_141ada610, :1155-1156). Its movie is empty (no
/// stage instance and no host method; the library classes compiled into it raise nothing), so it is all C++: a right-button
/// drag turns the target (the local player: GetTargetObject @0x1418dea40 with m_nTargetId 0) about its up axis.
/// <para>The ctor (@0x1418dd5e0, :78-88): m_2c 0xc (the scene depth), SetFlag(0, 1) (always on), no SetTweenEnabled; m_bEnable 1
/// and the saved camera value 40.</para>
/// <para>Not run, by what the client does: the wheel (vfunc_39 @0x1418dded0) only changes the zoom state while m_1f0 is set,
/// and nothing sets it, so vfunc_15's StepZoomIn/StepZoomOut (states 4 and 5) never run; vfunc_15's other work, keeping the
/// current camera value in m_fSavedCamera, is overwritten by vfunc_67's reset to 40 before its one reader (the restore), so it
/// is not run per frame. The presets (LoadCustomizeCamera @0x1418de2b0) and FUN_1418de980 have no caller in the game scene.
/// The lobby's dialog (character select and create) is <see cref="PreviewTurn"/>.</para>
/// </summary>
public sealed class CameraEditDialogController : UiController
{
    public const int UiId = 0x4ef2;
    /// <summary>UICharacterCreateDialog's id: with it as m_nDialogId the over-UI gate never blocks (FUN_1418de260 @0x1418de260).</summary>
    public const int CharacterCreateDialogId = 0x4ec2;
    /// <summary>m_fSavedCamera as the ctor and vfunc_67 set it: the camera value the close restores.</summary>
    public const float SavedCameraDefault = 40f;
    /// <summary>The cursor types the drag sets on cursor 6 (GetMouseCursor(6)->ChangeType): 4 on the press, 0 on the release.</summary>
    public const int CursorDrag = 4, CursorNormal = 0;

    public override string Movie => "uicameraeditdialog";
    /// <summary>Unused: the movie defines no entity method (<see cref="FindEntity"/>).</summary>
    protected override string EntityMethod => "";
    /// <summary>The movie has no entity class, so its root stands in (the client's UISwfEntity loads the swf with no
    /// script hook either): the dialog is its C++ side only.</summary>
    public override AsObject FindEntity() => Host.Player.Root;
    public override string TypeName => "CameraEditDialog";
    public override bool KeysWhileTextFocused => true;   // FUN_1422dc3b0(1) in the ctor (uicameraeditdialog.cpp:225)
    /// <summary>The ctor's m_2c 0xc.</summary>
    public override int LoadLayer => CommonDepth.Scene;
    /// <summary>The ctor's SetFlag(0, 1).</summary>
    public override bool AlwaysOn => true;
    /// <summary>No SetTweenEnabled in the ctor: CloseDialog unloads at once.</summary>
    protected override bool TweenEnabled => false;

    /// <summary>m_nDialogId: the dialog that runs this one; 0 in the game scene.</summary>
    public int DialogId;
    /// <summary>m_bEnable: a right press starts a drag only while set (1 from the ctor and vfunc_67).</summary>
    public bool Enable { get; private set; } = true;
    /// <summary>m_bDragging.</summary>
    public bool Dragging { get; private set; }
    /// <summary>The rotation z of the last turn (MS2 degrees, [0, 360]); NaN before any.</summary>
    public float LastTurn { get; private set; } = float.NaN;

    /// <summary>GetTargetObject found a target (the local player in the game scene).</summary>
    public Func<bool> HasTarget;
    /// <summary>The camera manager has a camera (CameraMgr::FUN_140a18070).</summary>
    public Func<bool> HasCamera;
    /// <summary>The target's rotation z now (vfunc_20().z, MS2 degrees).</summary>
    public Func<float> TargetRotZ;
    /// <summary>The target turned to a rotation z: vfunc_21 and, for a PC, SetTargetYaw with the same z.</summary>
    public Action<float> TurnTarget;
    /// <summary>CUIService::FUN_141adbd10: the pointer is over the UI movie, or the UI holds the wheel
    /// (<see cref="InputBlock.MouseHeld"/>).</summary>
    public Func<bool> MouseOverUi;
    /// <summary>GetMouseCursor(6)->ChangeType(type).</summary>
    public Action<int> SetCursor;
    /// <summary>FUN_140ad4ff0 (the current camera mode's vfunc_11, its fov) with the saved value, when the close finds a camera.</summary>
    public Action<float> RestoreCamera;

    float pressRotZ;
    int pressX;

    bool Camera => HasCamera?.Invoke() ?? false;
    bool Ready => (HasTarget?.Invoke() ?? false) && Camera;

    /// <summary>FUN_1418de260 (@0x1418de260): 0 for the character create dialog's, else the UI service's over-UI flag.</summary>
    public bool Blocked => DialogId != CharacterCreateDialogId && (MouseOverUi?.Invoke() ?? false);

    /// <summary>SetEnableFlagIfHidden (@0x1418dda30): m_bEnable unless the dialog is hidden (vfunc_55). The beauty shop's
    /// vfunc_15 (@0x1418c41d0, uibeautyshopdialog.cpp:610-611) calls it every frame with no edit item drag on.</summary>
    public void SetEnableFlagIfHidden(bool enable)
    {
        if (IsClosed) return;
        Enable = enable;
    }

    /// <summary>vfunc_36 (@0x1418de110), the right press: not over the UI, with a target and a camera, and enabled, the drag
    /// starts from the target's rotation and the pointer, and the cursor turns to type 4.</summary>
    public void RightDown(float x)
    {
        if (Blocked || !Ready || !Enable) return;
        Dragging = true;
        pressRotZ = TargetRotZ?.Invoke() ?? 0f;
        pressX = (int)x;
        SetCursor?.Invoke(CursorDrag);
    }

    /// <summary>vfunc_35 (@0x1418de060), the right release: not over the UI, the drag ends and the cursor turns to type 0
    /// (with or without a drag).</summary>
    public void RightUp()
    {
        if (Blocked) return;
        Dragging = false;
        SetCursor?.Invoke(CursorNormal);
    }

    /// <summary>vfunc_33 (@0x1418de010), the left press: while enabled, one over the UI ends the drag.</summary>
    public void LeftDown()
    {
        if (Enable && Blocked) Dragging = false;
    }

    /// <summary>vfunc_38 (@0x1418ddcd0, :333-356), a move: in a drag the target turns to the pressed rotation plus
    /// (x - pressed x) / 256 * 180 degrees, wrapped once into [0, 360] (the pointer as whole pixels, a CPoint).</summary>
    public void MouseMove(float x)
    {
        if (!Ready) return;
        if (!Dragging) return;   // no drag and over the UI returns early too: nothing else runs without a drag
        float z = pressRotZ + ((int)x - pressX) / 256f * 180f;
        if (z < 0f) z += 360f;
        if (360f < z) z -= 360f;
        LastTurn = z;
        TurnTarget?.Invoke(z);
    }

    /// <summary>vfunc_67 (@0x1418dd8a0, :111-133): UIDialog's close, every field back to the ctor's, then with a camera the
    /// saved value (40 after the reset) to the current camera mode.</summary>
    public override void Close()
    {
        base.Close();
        DialogId = 0;
        Enable = true;
        Dragging = false;
        pressRotZ = 0f;
        pressX = 0;
        if (Camera) RestoreCamera?.Invoke(SavedCameraDefault);
    }
}

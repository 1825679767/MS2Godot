using Godot;
using Ms2.Ui;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// UICameraEditDialog in the game scene (0x4ef2, <see cref="CameraEditDialogController"/>): the beauty shop sub scene opens it
/// (CUIService's open list for scene 0x620001f, uiservice.cpp:782-783) and its leave closes it (FUN_141ada610, :1155-1156).
/// A right-button drag outside the UI turns the own player; the beauty shop and item edit dialogs gate the press every frame
/// (SetEnableFlagIfHidden), and closing restores the beauty lock/fly-by camera FOV (FUN_140ad4ff0 with 40).
/// </summary>
public partial class HudScene
{
    CameraEditDialogController cameraEdit;
    MovieDialog cameraEditMovie;

    /// <summary>CUIService::OpenDialog(0x4ef2) at the beauty sub scene's enter, CloseDialog(0x4ef2) at its leave.</summary>
    internal void SetCameraEdit(bool open)
    {
        if (!open)
        {
            if (cameraEditMovie != null && cameraEdit?.IsClosed == false) cameraEdit.Close();
            return;
        }
        if (cameraEditMovie != null && cameraEdit?.IsClosed == false) return;
        if (cameraEditMovie != null)
        {
            cameraEditMovie.Host.Unload();
            cameraEditMovie.QueueFree();
            cameraEditMovie = null;
        }
        var c = cameraEdit = new CameraEditDialogController
        {
            HasTarget = () => OwnPlayer() != null,   // GetTargetObject: m_nTargetId 0, the local player
            HasCamera = () => GetViewport()?.GetCamera3D() != null,   // CameraMgr::FUN_140a18070
            TargetRotZ = () => OwnPlayer()?.FacingRotZ ?? 0f,   // vfunc_20().z
            TurnTarget = z => OwnPlayer()?.SetRotZ(z),   // vfunc_21 and SetTargetYaw
            // CUIService::FUN_141adbd10: over the UI, or a window with the skill channel is up
            MouseOverUi = () => InputBlock.MouseHeld(As3View.AnyMouseOverUi(GetViewport()), Ms2Godot.Net.LiveSession.Instance?.CubeKeys),
            SetCursor = t => MouseCursorLayer.Cursor?.ChangeType(t),   // GetMouseCursor(6)->ChangeType
            RestoreCamera = fov => (field ?? FindField(this))?.RestoreBeautyShopCameraFov(fov),   // FUN_140ad4ff0 on lock/fly-by
        };
        var m = cameraEditMovie = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        c.Unloaded += () =>
        {
            m.Host.Unload();
            m.QueueFree();
            if (cameraEditMovie == m) cameraEditMovie = null;
        };
        uiRoot.AddChild(m);
    }

    Player OwnPlayer()
    {
        if (player == null || !IsInstanceValid(player)) player = FindPlayer(this);
        return player;
    }

    /// <summary>SetEnableFlagIfHidden on the open camera dialog (FindCameraEditDialog finds none when it is not open).</summary>
    void CameraEditEnable(bool enable)
    {
        if (cameraEdit?.IsClosed == false) cameraEdit.SetEnableFlagIfHidden(enable);
    }

    /// <summary>
    /// The mouse slots the dialog reads, from the scene's _Input (the event stays unhandled): the right press (vfunc_36) and
    /// release (vfunc_35), the left press (vfunc_33) and a move (vfunc_38). A right double-click arrives as WM_RBUTTONDBLCLK
    /// (the window class has CS_DBLCLKS), not the press slot, so it starts no drag.
    /// </summary>
    void CameraEditInput(InputEvent e)
    {
        if (cameraEdit is not { IsClosed: false } c) return;
        if (e is InputEventMouseButton b)
        {
            if (b.ButtonIndex == MouseButton.Right)
            {
                if (!b.Pressed) c.RightUp();
                else if (!b.DoubleClick) c.RightDown(b.Position.X);
            }
            else if (b.ButtonIndex == MouseButton.Left && b.Pressed && c.Dragging) c.LeftDown();
        }
        else if (e is InputEventMouseMotion mm && c.Dragging) c.MouseMove(mm.Position.X);
    }
}

namespace Ms2.Ui;

/// <summary>
/// Where the camera looks while the own pc has a construction guide. CGuideObject::vfunc_127 (@0x1410a1780,
/// cubecraft_1.cpp:457-462) runs when the own guide is made: MyPC::FocusConstructionGuideCamera (@0x14152a360,
/// mypc.cpp:3800-3821) sets CameraMgr's target to the guide, SetTarget(guide, 0) in the follow mode (mode type 2) and
/// SetTarget(guide, 1) in any other. CGuideObject::vfunc_128 (@0x1410a17d0, :465-473) runs when it goes: only while the
/// camera's target is still that guide, MyPC::FUN_14152a700 (@0x14152a700, mypc.cpp:3823-3858) sets the target back to the
/// own pc the same way. <see cref="Tick"/> is asked each frame with the guide the own pc holds now and says which of the two
/// happens; a guide replaced by another goes first, the new one is focused on the next frame.
/// Each step also moves the farthest zoom (<see cref="Zoom"/>): out to ConstructionGuideCamDistance for the guide, back to
/// the field camera's distance for the pc, with ConstructionGuideCamZoomVelocity as the follow mode's zoom velocity.
/// STILL-OPEN: the follow mode's m_bc (FUN_14183cc80), the fly-by back to the pc (duration = the pc to guide distance /
/// ConstructionGuideCamVelocity) and WorldService m_ae0 (FUN_141bdb5a0).
/// </summary>
public sealed class GuideCameraFocus
{
    /// <summary>The follow camera's mode type (CTargetCameraMode).</summary>
    public const int FollowModeType = 2;

    public enum Step { None, Focus, Return }

    /// <summary>Client::Constants ConstructionGuideCamDistance: the farthest zoom on the guide (client default 1500).</summary>
    public float GuideDistance = 1500f;
    /// <summary>Client::Constants ConstructionGuideCamZoomVelocity: the zoom velocity's size for both steps (client default 70).</summary>
    public float GuideZoomVelocity = 70f;

    /// <summary>
    /// The step's farthest zoom (CameraMgr::FUN_140af9b40, the mode's vfunc_16) and the follow mode's zoom velocity
    /// (SetZoomVelocity, + toward the target): FocusConstructionGuideCamera (mypc.cpp:3808-3815) takes
    /// (ConstructionGuideCamDistance, -ConstructionGuideCamZoomVelocity), so the camera coasts out; FUN_14152a700 with
    /// WorldService::FUN_141bbbda0 (mypc.cpp:3836-3841, worldservice_1.cpp:602-607) takes the field's camera distance (the
    /// field data's m_23c) and +ConstructionGuideCamZoomVelocity, so it coasts back in.
    /// </summary>
    public (float Farthest, float Velocity) Zoom(Step step, float fieldDistance) =>
        step == Step.Focus ? (GuideDistance, -GuideZoomVelocity) : (fieldDistance, GuideZoomVelocity);

    /// <summary>
    /// Applies the step's zoom. CameraMgr::FUN_140af9b40 is m_spMode->vfunc_16 (camera.h:254): only the current mode's farthest
    /// zoom (m_54) moves; the home camera's while it is up (vfunc_16 @0x140b66120), and in the follow mode with the zoom
    /// velocity (vfunc_16 @0x14183bb70, SetZoomVelocity @0x14183c3b0). The follow mode is one object made once (camera.cpp:779-784)
    /// and gone back to with no copy (m_spMode = m_spTargetMode, camera.cpp:2021, :2107); the copy from the previous mode
    /// (FUN_140afdaa0, cameramode.cpp:84-88 -> :276-291) only seeds new modes, and the field's farthest is re-read only on a map
    /// entry (FUN_140aec8a0). So a Focus under another mode leaves the follow camera alone, as the client does.
    /// Deviation (fixes the stuck zoom): after a Focus in the follow mode, a Return under another mode (the free camera, a
    /// trigger camera, the home camera) leaves the client's follow mode at the guide distance until the next map entry, and
    /// its entry snap (m_50 = m_54, targetcameramode.cpp:136-142) keeps the view there. Ours puts the field's farthest back
    /// on the follow camera and snaps its view to it.
    /// </summary>
    public void ApplyZoom(Step step, float fieldDistance, Ms2.Formats.World.TargetCameraZoom follow,
        Ms2.Formats.World.HomeCameraMode home, bool followActive)
    {
        var (farthest, velocity) = Zoom(step, fieldDistance);
        home?.SetMaxZoom(farthest);
        if (followActive)
        {
            follow.SetMaxZoom(farthest);
            follow.Push(velocity);
        }
        else if (step == Step.Return)
        {
            follow.SetMaxZoom(farthest);
            follow.SetView(farthest, null);
        }
    }

    object focused;

    /// <summary>The guide the camera was turned to, null for none.</summary>
    public object Focused => focused;

    /// <summary>
    /// One frame: <paramref name="guide"/> the own pc's construction guide now (null for none), <paramref name="targetIsGuide"/>
    /// whether the camera's target is still the focused guide, <paramref name="modeType"/> the camera mode's type.
    /// <paramref name="snap"/> is SetTarget's second argument for the step: false in the follow mode, true in any other.
    /// </summary>
    public Step Tick(object guide, bool targetIsGuide, int modeType, out bool snap)
    {
        snap = modeType != FollowModeType;
        if (focused != null && !ReferenceEquals(guide, focused))
        {
            focused = null;
            return targetIsGuide ? Step.Return : Step.None;
        }
        if (guide != null && focused == null)
        {
            focused = guide;
            return Step.Focus;
        }
        return Step.None;
    }
}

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
/// In the follow mode the camera then flies back to the pc in <see cref="FlyBackSeconds"/>.
/// STILL-OPEN: the follow mode's m_bc (FUN_14183cc80) and WorldService m_ae0 (FUN_141bdb5a0).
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

    /// <summary>Client::Constants ConstructionGuideCamVelocity: the fly-back's speed, units a second (client default 1500).</summary>
    public float GuideVelocity = 1500f;

    /// <summary>MyPC::FUN_14152a700's fly-by (@0x14152a700, mypc.cpp:3837-3850): after the target is the own pc again, in the follow
    /// mode only, a fly-by of kind 1 from the mode's setting to the new follow place, as long as the pc's distance to the guide takes at
    /// <see cref="GuideVelocity"/>. 0 for no fly-by: another step or mode, or no way to go.</summary>
    public float FlyBackSeconds(Step step, bool followActive, System.Numerics.Vector3 pc, System.Numerics.Vector3 guide) =>
        step == Step.Return && followActive && GuideVelocity > 0f ? (pc - guide).Length() / GuideVelocity : 0f;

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
    /// <param name="other">The free or trigger camera's farthest zoom while no home camera is under it (<see cref="OtherModeFarthest"/>):
    /// a step under that mode moves it.</param>
    public void ApplyZoom(Step step, float fieldDistance, Ms2.Formats.World.TargetCameraZoom follow,
        Ms2.Formats.World.HomeCameraMode home, bool followActive, OtherModeFarthest other = null)
    {
        var (farthest, velocity) = Zoom(step, fieldDistance);
        home?.SetMaxZoom(farthest);
        if (home == null && !followActive) other?.Moved(step, farthest);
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

/// <summary>
/// The farthest zoom (m_54) of the free camera or a trigger camera when no home camera is under it, as the home camera copies it
/// on entry. UgcHomeOptionData::ApplyCamera (ugchomebgdata.cpp:167-172) runs SetMode(0x11), whose new CHomeCameraMode copies the
/// current mode's m_54 (FUN_140afdaa0, cameramode.cpp:84-88 -> :285). The free mode (made by each SetMode(6), camera.cpp:2030-2031)
/// and a trigger mode copy it the same way from the mode they replace, and only CameraMgr::FUN_140af9b40 (m_spMode->vfunc_16,
/// camera.h:254; CCameraMode::vfunc_16 at cameramode.cpp:196) moves it while they are current. With the home camera under them ours
/// keeps the home camera's (<see cref="GuideCameraFocus.ApplyZoom"/> moves it), and with the follow camera under them the copy is the
/// follow camera's farthest, which nothing moves while another mode is current except a Return (<see cref="GuideCameraFocus.ApplyZoom"/>
/// puts the field's farthest back on it, the same value WorldService::FUN_141bbbda0 gives the current mode, worldservice_1.cpp:602-607).
/// So the copy differs from the follow camera's only after a Focus under that mode (MyPC::FocusConstructionGuideCamera,
/// mypc.cpp:3808: ConstructionGuideCamDistance), which this keeps. The other writers are not a retail player's: the map camera
/// reset FUN_140aec8a0 (camera.cpp:1109-1116) runs from the local mode (localtargetcameramode.cpp:170, :184), the console mode, the
/// lobby and the developer dialogs UICameraDialog and UIMinimapEditDialog (registered with the debug dialogs, uiservice.cpp:2415).
/// </summary>
public sealed class OtherModeFarthest
{
    /// <summary>The mode's farthest zoom after a Focus under it; null while it is the follow camera's.</summary>
    public float? Value { get; private set; }

    /// <summary>A guide step under the free or a trigger camera with no home camera under it: a Focus sets the guide distance, a
    /// Return the field's, which is the follow camera's again.</summary>
    public void Moved(GuideCameraFocus.Step step, float farthest) => Value = step == GuideCameraFocus.Step.Focus ? farthest : null;

    /// <summary>The follow or the home camera is current: the next free or trigger mode copies that one's farthest.</summary>
    public void Clear() => Value = null;

    /// <summary>The farthest zoom the home camera copies on entry: the home camera's while it is under the mode left, else the free or
    /// trigger mode's, else the follow camera's.</summary>
    public float Copy(float? home, float follow) => home ?? Value ?? follow;
}

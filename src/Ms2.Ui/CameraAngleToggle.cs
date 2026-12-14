namespace Ms2.Ui;

/// <summary>
/// The "changeCameraAngle" action (0x493f6) and CameraMgr's toggle m_240 (+0x240) it flips. The action has no default key,
/// but it is a row of the options input page, so a player can bind it. UISceneGame::vfunc_13 (uiscenegame.cpp:1455-1461) takes
/// a press of the bound key and, while the field camera is set up (CameraMgr::FUN_140a18070, m_1b0: 1 from
/// CameraMgr::FUN_140ae9ed0 at camera.cpp:803 to FUN_140aead90 at :855), calls CameraMgr::FUN_140aefa70 (camera.cpp:1241-1248).
/// That flips m_240 only in the game scene (0x620000c) with the follow mode current (vfunc_1 2), then runs the follow mode's
/// vfunc_33. The minimap call after it (UIMinimapDialog::FUN_141a39e40, uiminimapentity.cpp:1881-1884) only asks
/// FUN_1418fd2f0 and drops the answer, so it changes nothing.
/// m_240 starts at 0 (camera.cpp:754) and only FUN_140aefa70 writes it; the field leave (FUN_140aead90) leaves it, so it holds
/// for the session. CameraMgr::FUN_140af01d0 (camera.cpp:1440-1445) reads it, as 0 outside the game scene.
/// With it on:
/// <list type="bullet">
/// <item>the follow, local and boss modes' vfunc_11 (CTargetCameraMode @0x14183ba70, targetcameramode.cpp:402-408) and the
/// home mode's (@0x140b660b0, homecameramode.cpp:355-360) put <see cref="Fov"/> in place of the given fov: m_ac and m_a4,
/// both 40 from the constructors (targetcameramode.cpp:117, homecameramode.cpp:115) and never written again;</item>
/// <item>vfunc_12 adds m_a8 to the yaw (targetcameramode.cpp:412-416). m_a8 is 0 from the constructor
/// (targetcameramode.cpp:116) and never written, so the yaw is the field's as with the toggle off;</item>
/// <item>vfunc_16 takes m_b0 (targetcameramode.cpp:420-425; the home mode m_a8, homecameramode.cpp:365-370) as the farthest
/// distance m_54. Neither is ever written: the target mode's constructor (@0x14183a020) stores +0xa8 and +0xac but not +0xb0,
/// and the only +0xb0 uses in the mode's code are the reads at 0x14183bb95 (vfunc_16) and 0x14183bef1 (vfunc_33); the follow
/// mode comes from operator new (camera.cpp:781, mfc140 ordinal 1485 at 0x140aea055), which does not clear the memory. So the
/// client's distance under the toggle is whatever the heap held. Deviation: ours keeps the camera option's distance;</item>
/// <item>vfunc_31 (targetcameramode.cpp:782-787) only loads TestCamerValue.xml into the camera's test table
/// (LoadTestCamerValue, camera.cpp:458-487); neither the target nor the home mode reads that table.</item>
/// </list>
/// </summary>
public static class CameraAngleToggle
{
    /// <summary>The "changeCameraAngle" action id (300022).</summary>
    public const long Action = 0x493f6;

    /// <summary>CTargetCameraMode m_ac / CHomeCameraMode m_a4: the fov while the toggle is on.</summary>
    public const float Fov = 40f;

    /// <summary>The follow mode's type (CTargetCameraMode::vfunc_1, targetcameramode.h:28).</summary>
    public const int FollowModeType = 2;

    /// <summary>Whether <paramref name="dik"/> is bound to <see cref="Action"/> in the key table.</summary>
    public static bool IsKey(KeyTable keys, int dik) => dik > 0 && keys != null && keys.IsKeyBoundToAction(dik, Action);

    /// <summary>CameraMgr::FUN_140aefa70's gate with UISceneGame::vfunc_13's: the field camera is set up (m_1b0), the scene is
    /// the game scene and the follow mode is current.</summary>
    public static bool Flips(bool fieldCamera, bool gameScene, int modeType) =>
        fieldCamera && gameScene && modeType == FollowModeType;

    /// <summary>A target or home mode's vfunc_11: <see cref="Fov"/> while the toggle is on, else <paramref name="fov"/>.</summary>
    public static float ModeFov(bool on, float fov) => on ? Fov : fov;
}

using System.Collections.Generic;
using Ms2.Ui;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The "changeCameraAngle" key (0x493f6): UISceneGame::vfunc_13 (uiscenegame.cpp:1455-1461) -> CameraMgr::FUN_140aefa70
/// (camera.cpp:1241-1248) flips m_240 in the follow mode only, and the target and home modes' vfunc_11
/// (targetcameramode.cpp:402-408, homecameramode.cpp:355-360) take m_ac / m_a4 (40) while it is on.
/// </summary>
public class CameraAngleToggleTests
{
    const int KeyF9 = 0x43;

    [Test]
    public void TheBoundKeyIsTheChangeCameraAngleAction()
    {
        var keys = new KeyTable(new Dictionary<string, string> { [KeyF9.ToString()] = "f9", [CameraAngleToggle.Action.ToString()] = "angle" });
        Assert.That(CameraAngleToggle.IsKey(keys, KeyF9), Is.False, "no default key");
        Assert.That(keys.SetBinding(KeyF9, 1, CameraAngleToggle.Action, 0, 0), Is.True);
        Assert.That(CameraAngleToggle.IsKey(keys, KeyF9), Is.True);
        Assert.That(CameraAngleToggle.IsKey(keys, 0), Is.False);
    }

    [Test]
    public void OnlyTheFollowModeInTheGameSceneFlipsTheToggle()
    {
        Assert.That(CameraAngleToggle.Flips(true, true, 2), Is.True, "the follow mode");
        Assert.That(CameraAngleToggle.Flips(true, true, 0x10), Is.False, "the local mode");
        Assert.That(CameraAngleToggle.Flips(true, true, 17), Is.False, "the home mode");
        Assert.That(CameraAngleToggle.Flips(true, true, 6), Is.False, "the free camera");
        Assert.That(CameraAngleToggle.Flips(false, true, 2), Is.False, "no field camera (m_1b0 0)");
        Assert.That(CameraAngleToggle.Flips(true, false, 2), Is.False, "not the game scene");
    }

    [Test]
    public void TheToggleSetsTheModeFovTo40()
    {
        Assert.That(CameraAngleToggle.ModeFov(true, 56f), Is.EqualTo(40f));
        Assert.That(CameraAngleToggle.ModeFov(false, 56f), Is.EqualTo(56f));
    }
}

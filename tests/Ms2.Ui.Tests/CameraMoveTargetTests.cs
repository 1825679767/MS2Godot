using Ms2.Ui;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>CameraMgr::FUN_140af0e40 (camera.cpp:2199-2313) hangs a cameraMove part's path under the camera target m_1c0.</summary>
public class CameraMoveTargetTests
{
    [Test]
    public void SetTargetZeroLeavesNoTarget() =>
        Assert.That(CameraMoveTarget.Of(true, 77, true), Is.EqualTo(CameraMoveTarget.Kind.None), "attachToNode with no target returns (:2204-2205)");

    [Test]
    public void TheLocalModesNpcIsTheTarget() =>
        Assert.That(CameraMoveTarget.Of(false, 77, true), Is.EqualTo(CameraMoveTarget.Kind.Npc));

    [Test]
    public void AWatchedPcRideeOrGuideIsTheTarget() =>
        Assert.That(CameraMoveTarget.Of(false, 0, true), Is.EqualTo(CameraMoveTarget.Kind.Other));

    [Test]
    public void ElseTheOwnPcIsTheTarget() =>
        Assert.That(CameraMoveTarget.Of(false, 0, false), Is.EqualTo(CameraMoveTarget.Kind.OwnPlayer));
}

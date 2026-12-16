using Ms2.Formats.Pack;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// Same-field portal teleport camera fly-by constant (MyPC::FUN_141528e50 @0x141528e50, mypc.cpp:2773-2788;
/// unit_1402ab440_constantsblocks.cpp:836): CameraVelocityInPortalMove is 6000 u/s in both KMS and GMS2 constants.xml.
/// </summary>
[DataFixture]
public class PortalFlyByTests
{
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    [GameData]
    public void CameraVelocityInPortalMoveIsLoadedInBothDataSets(string env)
    {
        using var packs = new PackSet(DataSets.DirOf(env));
        var k = FeatureElements.Constants(packs);
        float vel = k.Float("CameraVelocityInPortalMove", 600f);
        Assert.That(vel, Is.EqualTo(6000f).Within(1e-3f), env);
        Assert.That(1800f / vel, Is.EqualTo(0.30f).Within(1e-5f), env);
    }
}

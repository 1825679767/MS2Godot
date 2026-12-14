using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>StateCoupleEmotion::vfunc_24's ground drop (statecoupleemotion.cpp:566-579).</summary>
public class CoupleTeleportTests
{
    [Test]
    public void GroundUnderTheFeetDropsThemToOneAboveIt()
    {
        Assert.That(CoupleTeleport.DropZ(300f, 40f, 100f), Is.EqualTo(261f));
        Assert.That(CoupleTeleport.DropZ(300f, 0f, null), Is.EqualTo(301f), "the feet on the ground rise by 1");
    }

    [Test]
    public void NoGroundTakesThePartnersHeightElseStays()
    {
        Assert.That(CoupleTeleport.DropZ(300f, null, 120f), Is.EqualTo(120f));
        Assert.That(CoupleTeleport.DropZ(300f, null, null), Is.EqualTo(300f));
    }
}

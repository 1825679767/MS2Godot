using Ms2.Ui;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The effect nif outline's numbers (PCBase::FUN_141678ad0 bOutline; ExtractOutline's clip offset).</summary>
public class NpcEffectOutlineTests
{
    [Test]
    public void TheOutlineIsWidthThreeInTheYellowColour()
    {
        Assert.That((NpcEffectOutline.Width, NpcEffectOutline.Red, NpcEffectOutline.Green, NpcEffectOutline.Blue), Is.EqualTo((3f, 1f, 0.95f, 0.5058f)));
    }

    [Test]
    public void TheClipOffsetIsTheUnitProjectedNormalTimesTwiceTheWidth()
    {
        var (x, y) = NpcEffectOutline.ClipOffset(3f, 4f, NpcEffectOutline.Width);
        Assert.That((x, y), Is.EqualTo((3f * 2f * 3f / 5f, 4f * 2f * 3f / 5f)).Within(1e-5f));
        Assert.That(NpcEffectOutline.ClipOffset(0f, 0f, 3f), Is.EqualTo((0f, 0f)), "a normal facing the camera has no direction");
        Assert.That(NpcEffectOutline.ClipOffset(-2f, 0f, 1f), Is.EqualTo((-2f, 0f)));
    }
}

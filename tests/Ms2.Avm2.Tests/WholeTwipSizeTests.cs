using System.Text.Json.Nodes;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using NUnit.Framework;

namespace Ms2.Avm2.Tests;

/// <summary>
/// DisplayObject width and height answer whole twips, as Scaleform's DisplayObjectBase::GetWidth / GetHeight
/// (sfr_gfx_06.cpp:634-638 / :466-470) floor the bounds in twips: the furnishing palette's 60 px cell frame at scale 1.567
/// is 94.02 px exact and 94 px in the client, which decides how many rows a CLIK list fits.
/// </summary>
public class WholeTwipSizeTests
{
    static AsSprite Square(double w, double h)
    {
        var rt = new Runtime();
        var layout = new JsonObject { ["movie"] = "t", ["stage"] = new JsonObject { ["width"] = 800, ["height"] = 600 }, ["symbols"] = new JsonObject(), ["root"] = new JsonObject() };
        var p = new Player(rt, layout);
        Runtime.Current = rt;
        var s = (AsSprite)rt.GetClass("flash.display.Sprite").Construct();
        s.graphics.beginFill(0xffffff); s.graphics.drawRect(0, 0, w, h);
        p.Stage.addChild(s);
        return s;
    }

    [Test]
    public void AScaledSizeFloorsToAWholeTwip()
    {
        var s = Square(60, 60);
        s.scaleX = 1.567; s.scaleY = 1.567;
        Assert.That((s.width, s.height), Is.EqualTo((94.0, 94.0)));
    }

    [Test]
    public void AWholeTwipSizeStaysAsItIs()
    {
        var s = Square(184, 70.05);
        Assert.That((s.width, s.height), Is.EqualTo((184.0, 70.05)));
        s.scaleX = 0.1 * 3; s.scaleY = 1.0 / 3 * 3;
        Assert.That((s.width, s.height), Is.EqualTo((55.2, 70.05)), "a size a double rounding below a whole twip stays whole");
    }
}

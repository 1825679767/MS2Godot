using System.Text.Json.Nodes;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using NUnit.Framework;

namespace Ms2.Avm2.Tests;

/// <summary>AsContainer.VisibleBounds follows the renderer's mask rules: a timeline mask covers the children up to its clip depth,
/// the range ends at the first deeper child, and a script child (depth int.MinValue) is never a mask and is cut only while a
/// timeline mask's range is open.</summary>
public class VisibleBoundsTests
{
    static (Runtime rt, Player p) Make()
    {
        var rt = new Runtime();
        var layout = new JsonObject { ["movie"] = "t", ["stage"] = new JsonObject { ["width"] = 800, ["height"] = 600 }, ["symbols"] = new JsonObject(), ["root"] = new JsonObject() };
        return (rt, new Player(rt, layout));
    }

    static AsShape Box(Runtime rt, double w, double h)
    {
        var s = (AsShape)rt.GetClass("flash.display.Shape").Construct();
        s.Symbol = new JsonObject { ["kind"] = "shape", ["bounds"] = new JsonObject { ["x"] = 0, ["y"] = 0, ["w"] = w, ["h"] = h } };
        return s;
    }

    [Test]
    public void ATimelineMaskCutsItsRangeAndScriptChildrenAndDeeperChildrenAreNotCut()
    {
        var (rt, _) = Make();
        var holder = (AsSprite)rt.GetClass("flash.display.Sprite").Construct();
        var mask = Box(rt, 50, 100); var covered = Box(rt, 100, 100); var beyond = Box(rt, 300, 10); var script = Box(rt, 200, 10);
        mask.Depth = 1; mask.ClipDepth = 2; covered.Depth = 2; beyond.Depth = 3;
        holder.addChild(mask); holder.addChild(covered); holder.addChild(beyond); holder.addChild(script);

        var vb = holder.VisibleBounds();
        Assert.That(vb.W, Is.EqualTo(300).Within(0.01), "the child past the mask's range and the script child keep their width");

        holder.removeChild(beyond); holder.removeChild(script);
        Assert.That(holder.VisibleBounds().W, Is.EqualTo(50).Within(0.01), "the covered child is cut to the mask");
    }

    [Test]
    public void AScriptChildWithAClipDepthIsNotAMask()
    {
        var (rt, _) = Make();
        var holder = (AsSprite)rt.GetClass("flash.display.Sprite").Construct();
        var script = Box(rt, 50, 100); var other = Box(rt, 100, 100);
        script.ClipDepth = 5; other.Depth = 2;
        holder.addChild(script); holder.addChild(other);
        Assert.That(holder.VisibleBounds().W, Is.EqualTo(100).Within(0.01));
    }

    [Test]
    public void AScriptChildWithNoMaskOpenCountsInFull()
    {
        var (rt, _) = Make();
        var holder = (AsSprite)rt.GetClass("flash.display.Sprite").Construct();
        holder.addChild(Box(rt, 200, 10));
        Assert.That(holder.VisibleBounds().W, Is.EqualTo(200).Within(0.01));
    }

    [Test]
    public void AScriptChildIsCutWhileATimelineMasksRangeIsOpen()
    {
        var (rt, _) = Make();
        var holder = (AsSprite)rt.GetClass("flash.display.Sprite").Construct();
        var mask = Box(rt, 50, 100);
        mask.Depth = 1; mask.ClipDepth = 5;
        holder.addChild(mask);
        holder.addChild(Box(rt, 200, 10));
        Assert.That(holder.VisibleBounds().W, Is.EqualTo(50).Within(0.01));
    }
}

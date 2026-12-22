using System.Text.Json.Nodes;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using NUnit.Framework;

namespace Ms2.Avm2.Tests;

/// <summary>
/// DisplayObject.mask as the client keeps it (DisplayObject::SetMask @0x1425f4a10, sfr_gfx_06.cpp:1441): one object has
/// one mask or is the mask of one object, and a script mask takes the timeline mask and the scroll window off.
/// </summary>
public class ScriptMaskOwnerTests
{
    Runtime rt;
    AsSprite a, b, m, n;

    [SetUp]
    public void Start()
    {
        rt = new Runtime();
        var p = new Player(rt, new JsonObject
        {
            ["movie"] = "t", ["stage"] = new JsonObject { ["width"] = 800, ["height"] = 600 },
            ["symbols"] = new JsonObject(), ["root"] = new JsonObject { ["frames"] = 1 },
        });
        Runtime.Current = rt;
        Assert.That(p.Start(), Is.True);
        AsSprite Make()
        {
            var s = (AsSprite)rt.GetClass("flash.display.Sprite").Construct();
            ((AsContainer)p.Root).addChild(s);
            return s;
        }
        a = Make(); b = Make(); m = Make(); n = Make();
    }

    [TearDown]
    public void NoErrors() => Assert.That(rt.Errors, Is.Empty);

    static void Pair(AsDisplayObject owner, AsDisplayObject mask) =>
        Assert.That((owner.mask, mask.MaskOwner), Is.EqualTo((mask, owner)));
    static void Free(params AsDisplayObject[] all)
    {
        foreach (var o in all) Assert.That((o.mask, o.MaskOwner), Is.EqualTo(((AsDisplayObject)null, (AsDisplayObject)null)));
    }

    [Test]
    public void AMaskGivenToAnotherObjectLeavesTheFirst()
    {
        a.mask = m; b.mask = m;
        Pair(b, m); Free(a);
        a.mask = null;
        Pair(b, m);
    }

    [Test]
    public void AnObjectThatWasAMaskIsShownOnceItIsMasked()
    {
        a.mask = m; m.mask = n;
        Pair(m, n); Free(a);
        Assert.That(m.MaskOwner, Is.Null);
    }

    [Test]
    public void AMaskLosesItsOwnMask()
    {
        m.mask = n; a.mask = m;
        Pair(a, m); Free(n);
        Assert.That(m.mask, Is.Null);
    }

    [Test]
    public void TwoObjectsAsEachOthersMask()
    {
        a.mask = b; b.mask = a;
        Pair(b, a);
        Assert.That((a.mask, b.MaskOwner), Is.EqualTo(((AsDisplayObject)null, (AsDisplayObject)null)));
    }

    [Test]
    public void AnObjectIsNotItsOwnMask()
    {
        a.mask = m; a.mask = a;
        Free(a, m);
    }

    [Test]
    public void NullOnAMaskTakesItFromItsOwner()
    {
        a.mask = m; m.mask = null;
        Free(a, m);
    }

    [Test]
    public void AScriptMaskTakesTheTimelineMaskOff()
    {
        a.ClipDepth = 5; m.ClipDepth = 7;
        a.mask = m;
        Assert.That((a.ClipDepth, m.ClipDepth), Is.EqualTo(((int?)null, (int?)null)));
        m.ClipDepth = 7;
        a.mask = m;
        Assert.That(m.ClipDepth, Is.Null, "the same mask set again");
        Pair(a, m);
        b.ClipDepth = 5; b.mask = null;
        Assert.That(b.ClipDepth, Is.Null);
    }

    [Test]
    public void AMaskAndAScrollWindowExcludeEachOther()
    {
        a.scrollRect = AsRectangle.New(rt, new RectD(1, 2, 30, 40));
        a.mask = m;
        Assert.That(a.scrollRect, Is.Null);
        a.scrollRect = AsRectangle.New(rt, new RectD(1, 2, 30, 40));
        Free(a, m);
        Assert.That(a.ScrollRect, Is.EqualTo((RectD?)new RectD(1, 2, 30, 40)));
        b.mask = n;
        n.scrollRect = AsRectangle.New(rt, new RectD(1, 2, 30, 40));
        Assert.That(n.scrollRect, Is.Null, "a mask gets no window");
        b.scrollRect = null;
        Free(b, n);
    }

    [Test]
    public void TheMaskTakesNoTopmostHit()
    {
        m.graphics.beginFill(0xffffff); m.graphics.drawRect(0, 0, 100, 100);
        b.graphics.beginFill(0xffffff); b.graphics.drawRect(0, 0, 200, 200);
        var p = rt.Player;
        Assert.That(p.TopMost(50, 50, true), Is.SameAs(m));
        b.mask = m;
        Assert.That(p.TopMost(50, 50, true), Is.SameAs(b));
        Assert.That(p.TopMost(150, 150, true), Is.Not.SameAs(b));
    }
}

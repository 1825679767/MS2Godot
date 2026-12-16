using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The cursor's press and release: main.gfx's DelegateMouseCursor sends fireCursorMouseEvent("down") on every left press and
/// fireCursorEvent(CURSOR_HAND) then fireCursorMouseEvent("up") on every release over a plain target, through ExternalInterface
/// "MouseCursor" to the cursor movie (<see cref="MouseCursorController.MouseDown"/>, <see cref="MouseCursorController.MouseUp"/>).
/// </summary>
[NonParallelizable]
[DataFixture]
public class MouseCursorClickTests
{
    [TearDown]
    public void Clear() => UiHost.MouseCursor = null;

    static (MouseCursorController c, Player p) Open(string env)
    {
        var packs = TestData.Packs(RcGap.Data(env));
        var c = new MouseCursorController();
        var (_, p) = TestData.Movies(packs).Open(c.Movie, r => r.Budget = 20_000_000);
        p.StageW = 1280; p.StageH = 720;
        var h = new UiHost(p, c, new UiModel(GameTables.Shared(packs, "en")));
        h.Load();
        for (int i = 0; i < 5 && !c.Ready; i++) p.Tick();
        Assert.That(c.Ready, Is.True, "initializeClass(root, cursor)");
        UiHost.MouseCursor = c;
        return (c, p);
    }

    static AsMovieClip Find(AsDisplayObject o, string name)
    {
        if (o.name == name && o is AsMovieClip mc) return mc;
        if (o is AsContainer dc)
            for (int i = 0; i < dc.numChildren; i++)
                if (Find(dc.getChildAt(i), name) is { } f) return f;
        return null;
    }

    static int LabelFrame(AsMovieClip mc, string label) => mc.TL.Labels.First(l => l.Name == label).Frame + 1;

    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void APressPlaysTheHandsDownAndAReleaseItsUp(string env)
    {
        var (c, p) = Open(env);
        Assert.That(c.GetCursorType(), Is.EqualTo(MouseCursorController.Hand));
        var hand = Find(p.Stage, "m_hand");
        Assert.That(hand, Is.Not.Null, "the hand frame's clip");
        int down = LabelFrame(hand, "down"), up = LabelFrame(hand, "up");
        Assert.That(hand.currentFrame, Is.LessThan(down), "idle before the press");

        c.MouseDown();
        Assert.That(hand.currentFrame, Is.EqualTo(down), "gotoAndPlay(\"down\")");
        p.Tick();
        Assert.That(hand.currentFrame, Is.GreaterThanOrEqualTo(down).And.LessThan(up), "plays on from down");

        c.MouseUp();
        hand = Find(p.Stage, "m_hand");
        Assert.That(c.GetCursorType(), Is.EqualTo(MouseCursorController.Hand));
        Assert.That(hand.currentFrame, Is.EqualTo(up), "gotoAndPlay(\"up\")");
    }

    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void AReleaseSetsTheHandBack(string env)
    {
        var (c, p) = Open(env);
        c.ChangeType(MouseCursorController.Interact);
        Assert.That(c.GetCursorType(), Is.EqualTo(MouseCursorController.Interact));
        c.MouseDown();
        Assert.That(c.GetCursorType(), Is.EqualTo(MouseCursorController.Interact), "checkTargetDown leaves a plain target's type");
        c.MouseUp();
        Assert.That(c.GetCursorType(), Is.EqualTo(MouseCursorController.Hand), "checkTargetUp's last branch: CURSOR_HAND");
        var hand = Find(p.Stage, "m_hand");
        Assert.That(hand?.currentFrame, Is.EqualTo(LabelFrame(hand, "up")));
    }

    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void AReleaseOverAPickKeepsInteract(string env)
    {
        var (c, p) = Open(env);
        c.ChangeType(MouseCursorController.Interact);
        c.HoverKind = 1;                                                // the last hover check found a pick
        c.MouseDown();
        c.MouseUp();
        Assert.That(c.GetCursorType(), Is.EqualTo(MouseCursorController.Interact), "no hand between the release and the next hover check");
        var interact = Find(p.Stage, "m_interact");
        if (interact != null && interact.TL.Labels.Any(l => l.Name == "up"))
            Assert.That(interact.currentFrame, Is.EqualTo(LabelFrame(interact, "up")), "interact's own \"up\"");

        c.HoverKind = 0;                                                // the pick left: the release sets the hand as before
        c.ChangeType(MouseCursorController.Interact);
        c.MouseUp();
        Assert.That(c.GetCursorType(), Is.EqualTo(MouseCursorController.Hand));
    }

    [Test]
    public void OnlyInteractOverAPickIsKept()
    {
        Assert.That(MouseCursorController.KeepOnRelease(MouseCursorController.Interact, 1), Is.True);
        Assert.That(MouseCursorController.KeepOnRelease(MouseCursorController.Interact, 0), Is.False);
        Assert.That(MouseCursorController.KeepOnRelease(MouseCursorController.Hand, 1), Is.False);
        Assert.That(MouseCursorController.KeepOnRelease(2, 1), Is.False, "move (a drag button's type) still falls to the hand");
    }
}

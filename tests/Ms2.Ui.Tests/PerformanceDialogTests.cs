using Ms2.Avm2.Flash;
using Ms2.Avm2;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>UIPerformanceDialog (0x4e7d, uipartydialog.cpp:1425-1475) and CMainSystem's frame rate (mainsystem.cpp:540-561).</summary>
public partial class HudTests
{
    [Test]
    public void TheFrameRateIsTheFramesOverMoreThanASecond()
    {
        var f = new FrameRateMeter();
        f.Tick(10.0);                                    // the first tick only starts the count
        Assert.That(f.Fps, Is.EqualTo(0f));
        int frames = 0;
        for (double t = 10.0 + 1 / 50.0; frames < 50; t += 1 / 50.0, frames++) f.Tick(t);
        Assert.That(f.Fps, Is.EqualTo(0f), "a second is not more than a second");
        f.Tick(10.0 + 51 / 50.0);                        // 51 frames over 1.02 s
        Assert.That(f.Fps, Is.EqualTo(50f).Within(0.01f));
        for (int i = 1; i <= 20; i++) f.Tick(10.0 + 51 / 50.0 + i * 0.1);   // 10 fps from here: the old rate holds a second
        Assert.That(f.Fps, Is.EqualTo(10f).Within(0.01f));
    }

    /// <summary>The movie's m_text gets "{0:0.1f}({1})": the rate with one decimal and the time sync average.</summary>
    [Test]
    [GameData]
    public void ThePerformanceDialogShowsTheRateAndTheTimeSyncRoundTrip()
    {
        var c = new PerformanceDialogController();
        var h = Load(c, Model());
        var t = h.FindNamed("m_text") as AsTextField;
        Assert.That(t, Is.Not.Null);
        Assert.That(c.IsClosed, Is.False);
        Assert.That(c.AlwaysOn, Is.True);
        TestContext.WriteLine($"placed at {Rt.ToNumber(h.Get(h.Entity, "x"))},{Rt.ToNumber(h.Get(h.Entity, "y"))}, text '{t.Text}'");
        c.Update(59.96f, 23);
        Assert.That(t.Text, Is.EqualTo("60.0(23)"));
        c.Update(12.34f, 0);
        Assert.That(t.Text, Is.EqualTo("12.3(0)"));
        Assert.That(PerformanceDialogController.Line(144.04f, 7), Is.EqualTo("144.0(7)"));
        c.Close();
        Assert.That(c.IsClosed, Is.True, "no tween: the close unloads at once");
    }

    /// <summary>The frame update writes the line only when the rate or the round trip changed: a steady frame allocates nothing.</summary>
    [Test]
    [GameData]
    public void ASteadyFrameOfThePerformanceDialogAllocatesNothing()
    {
        var c = new PerformanceDialogController();
        Load(c, Model());
        var f = new FrameRateMeter();
        double now = 100.0;
        for (int i = 0; i < 125; i++) { f.Tick(now += 1 / 60.0); c.Update(f.Fps, 31); }   // new rates near frames 61 and 122
        // frames 125-175 (the next rate comes near 183) in 5 parts of 10, the least part asserted (Alloc.LeastOfParts)
        long bytes = Alloc.LeastOfParts(5, _ => { for (int i = 0; i < 10; i++) { f.Tick(now += 1 / 60.0); c.Update(f.Fps, 31); } });
        TestContext.WriteLine($"10 steady frames: {bytes} B");
        Assert.That(bytes, Is.EqualTo(0));
    }

    /// <summary>Ours: the packet loss follows the line as " 0.3%"; none (-1) leaves the client's line byte for byte.</summary>
    [Test]
    public void TheLineAddsThePacketLossOnlyWhenThereIsOne()
    {
        Assert.That(PerformanceDialogController.Line(59.96f, 45), Is.EqualTo("60.0(45)"));
        Assert.That(PerformanceDialogController.Line(59.96f, 45, -1), Is.EqualTo("60.0(45)"), "no value: the client's line");
        Assert.That(PerformanceDialogController.Line(59.96f, 45, 0), Is.EqualTo("60.0(45) 0.0%"), "clean shows 0.0%");
        Assert.That(PerformanceDialogController.Line(59.96f, 45, 3), Is.EqualTo("60.0(45) 0.3%"));
        Assert.That(PerformanceDialogController.Line(144.04f, 7, 25), Is.EqualTo("144.0(7) 2.5%"));
        Assert.That(PerformanceDialogController.Line(30f, 120, 1000), Is.EqualTo("30.0(120) 100.0%"));
    }

    /// <summary>The loss changes the written text, drops back to the client's line when it goes, and the widest line fits the movie's field.</summary>
    [Test]
    [GameData]
    public void ThePerformanceDialogWritesAndDropsThePacketLoss()
    {
        var c = new PerformanceDialogController();
        var h = Load(c, Model());
        var t = h.FindNamed("m_text") as AsTextField;
        double client = Rt.ToNumber(h.Get(t, "width"));
        c.Update(59.96f, 23);
        Assert.That(Rt.ToNumber(h.Get(t, "width")), Is.EqualTo(client), "the client's line keeps the client's field");
        c.Update(59.96f, 23, 3);
        Assert.That(t.Text, Is.EqualTo("60.0(23) 0.3%"));
        Assert.That(Rt.ToNumber(h.Get(t, "width")), Is.EqualTo(PerformanceDialogController.LossFieldWidth), "the field is wide enough for the % (86 px clipped it in the live shot)");
        c.Update(59.96f, 23, 4);
        Assert.That(t.Text, Is.EqualTo("60.0(23) 0.4%"), "only the loss changed: the line is still rewritten");
        c.Update(59.96f, 23, -1);
        Assert.That(t.Text, Is.EqualTo("60.0(23)"), "the loss went away (switched off, new connection): the client's line");
        Assert.That(Rt.ToNumber(h.Get(t, "width")), Is.EqualTo(client), "and the client's width");
        c.Update(144.04f, 9999, 1000);
        double wide = Rt.ToNumber(h.Get(t, "width")), textWidth = Rt.ToNumber(h.Get(t, "textWidth"));
        TestContext.WriteLine($"widest line '{t.Text}' ({t.Text.Length} chars, {textWidth} px), field width {wide}");
        Assert.That(wide, Is.GreaterThan(client), "the loss widens the client's field");
        Assert.That(textWidth, Is.LessThan(wide - 4), "the widest line (144.0(9999) 100.0%) fits the widened field");
    }

    /// <summary>A steady frame with the loss on allocates nothing either.</summary>
    [Test]
    [GameData]
    public void ASteadyFrameWithThePacketLossAllocatesNothing()
    {
        var c = new PerformanceDialogController();
        Load(c, Model());
        var f = new FrameRateMeter();
        double now = 100.0;
        for (int i = 0; i < 125; i++) { f.Tick(now += 1 / 60.0); c.Update(f.Fps, 31, 3); }
        long bytes = Alloc.LeastOfParts(5, _ => { for (int i = 0; i < 10; i++) { f.Tick(now += 1 / 60.0); c.Update(f.Fps, 31, 3); } });
        TestContext.WriteLine($"10 steady frames with loss: {bytes} B");
        Assert.That(bytes, Is.EqualTo(0));
    }
}

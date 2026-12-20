using System.Collections.Generic;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The dungeon revive badge: its text, and its place moved like a dialog's (clamp, snap, transform file, resize
/// rate) and kept for the install (<see cref="HudBadgePlacement"/>).</summary>
public class HudBadgePlacementTests
{
    const string Type = "DungeonReviveCounter";
    const float W = 92f, H = 21f;

    sealed class MemoryFolder : ICharacterFolder
    {
        public readonly Dictionary<string, string> Files = new();
        public string Read(string file) => Files.TryGetValue(file, out var t) ? t : null;
        public void Write(string file, string text) => Files[file] = text;
    }

    [Test]
    public void BadgeTextCountsDownAndKeepsTheTextWhenExhausted()
    {
        var s = new DungeonReviveCounterState();
        Assert.That(s.Update(3, 0), Is.True);
        Assert.That((s.Text, s.Exhausted), Is.EqualTo(("Revives 3/3", false)));
        s.Update(3, 2);
        Assert.That((s.Text, s.Exhausted), Is.EqualTo(("Revives 1/3", false)));
        s.Update(3, 3);
        Assert.That((s.Text, s.Exhausted), Is.EqualTo(("Revives 0/3", true)), "0 left keeps the same text; only the colour differs");
        Assert.That(s.Update(0, 0), Is.True);
        Assert.That((s.Visible, s.Text), Is.EqualTo((false, "")));
    }

    [TestCase(-40f, -9f, 0f, 0f)]
    [TestCase(5000f, 5000f, 1280f - W, 720f - H)]
    [TestCase(300f, 200f, 300f, 200f)]
    [TestCase(1275f, 715f, 1280f - W, 720f - H)]
    public void ClampKeepsTheWholeBadgeOnTheStage(float x, float y, float ex, float ey)
    {
        var (cx, cy) = HudBadgePlacement.Clamp(x, y, W, H, 1280, 720);
        Assert.That((cx, cy), Is.EqualTo((ex, ey)));
    }

    [Test]
    public void DragClampsAndSnapsToTheEdgesOnlyWithEdgeSnapOn()
    {
        var off = new UiModel(null) { WindowEdgeSnap = () => false };
        var on = new UiModel(null) { WindowEdgeSnap = () => true, BottomHudMargin = () => 0f };
        Assert.That(HudBadgePlacement.Drag(off, false, 6f, 300f, W, H, 1280, 720), Is.EqualTo((6f, 300f)));
        Assert.That(HudBadgePlacement.Drag(on, false, 6f, 300f, W, H, 1280, 720), Is.EqualTo((0f, 300f)), "within the snap distance of the left edge");
        Assert.That(HudBadgePlacement.Drag(on, true, 6f, 300f, W, H, 1280, 720), Is.EqualTo((6f, 300f)), "Alt held: no snap, as for dialogs");
        Assert.That(HudBadgePlacement.Drag(off, false, 1400f, -50f, W, H, 1280, 720), Is.EqualTo((1280f - W, 0f)));
        Assert.That(HudBadgePlacement.Drag(null, false, 1400f, 900f, W, H, 1280, 720), Is.EqualTo((1280f - W, 720f - H)));
    }

    [Test]
    public void SaveWritesTheDialogTransformAndLoadReadsItBack()
    {
        var f = new MemoryFolder();
        Assert.That(HudBadgePlacement.Load(f, Type, W, H, 1280, 720), Is.Null, "nothing saved: the default place");
        HudBadgePlacement.Save(f, Type, 640f, 180f, 1280, 720);
        Assert.That(f.Files.ContainsKey(Type + ".xml"));
        var xml = f.Files[Type + ".xml"];
        Assert.That(xml, Does.Contain("<" + Type + ">").And.Contain("x=\"640\"").And.Contain("y=\"180\"")
            .And.Contain("rateX=\"0.5\"").And.Contain("rateY=\"0.25\""));
        Assert.That(HudBadgePlacement.Load(f, Type, W, H, 1280, 720), Is.EqualTo((640f, 180f)), "same stage: same place");
        Assert.That(HudBadgePlacement.Load(f, Type, W, H, 1920, 1080), Is.EqualTo((960f, 270f)), "another stage: same ratio");
    }

    [Test]
    public void LoadClampsAPlaceThatNoLongerFitsAndRefusesBrokenFiles()
    {
        var f = new MemoryFolder();
        HudBadgePlacement.Save(f, Type, 1270f, 700f, 0, 0);          // no stage known: x and y only
        Assert.That(HudBadgePlacement.Load(f, Type, W, H, 1024, 600), Is.EqualTo((1024f - W, 600f - H)));
        f.Files[Type + ".xml"] = "<Other><transform x=\"1\" y=\"2\" /></Other>";
        Assert.That(HudBadgePlacement.Load(f, Type, W, H, 1280, 720), Is.Null, "another type's root");
        f.Files[Type + ".xml"] = "not xml";
        Assert.That(HudBadgePlacement.Load(f, Type, W, H, 1280, 720), Is.Null);
        f.Files[Type + ".xml"] = "<" + Type + "><transform x=\"5\" /></" + Type + ">";
        Assert.That(HudBadgePlacement.Load(f, Type, W, H, 1280, 720), Is.Null, "half a place");
        Assert.That(HudBadgePlacement.Load(null, Type, W, H, 1280, 720), Is.Null);
    }

    [Test]
    public void ResizeKeepsTheRateAndStaysOnTheStage()
    {
        Assert.That(HudBadgePlacement.Resize(640f, 360f, W, H, 1280, 720, 1920, 1080), Is.EqualTo((960f, 540f)));
        // 1188/1280 x 800 = 742.5 and 699/720 x 450 = 436.9 would leave the badge's right and bottom off the smaller stage
        Assert.That(HudBadgePlacement.Resize(1188f, 699f, W, H, 1280, 720, 800, 450), Is.EqualTo((800f - W, 450f - H)));
        Assert.That(HudBadgePlacement.Resize(2000f, 10f, W, H, 0, 0, 1280, 720), Is.EqualTo((1280f - W, 10f)), "unknown old stage: clamp only");
    }
}

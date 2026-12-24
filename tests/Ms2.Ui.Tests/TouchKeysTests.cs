using System;
using Ms2.Formats.Options;
using Ms2.Ui.Touch;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The keys the touch buttons hold (<see cref="TouchKeys"/>), whose a finger is (<see cref="TouchRoute"/>) and the
/// options' values (<see cref="TouchOptions"/>).</summary>
public class TouchKeysTests
{
    const int Q = 16, W = 17;

    [Test]
    public void AHeldKeyIsDownUntilItIsLetGo()
    {
        var k = new TouchKeys();
        k.Press(0, Q);
        for (int i = 0; i < 100; i++) k.Frame();
        Assert.That(k.NextTapEnd(1000, out _, out _), Is.False);
        Assert.That((k.Any, k.Down(Q), k.Down(W), k.Down(0)), Is.EqualTo((true, true, false, false)));
        Assert.That(k.Release(0), Is.EqualTo(Q));
        Assert.That((k.Any, k.Down(Q), k.Release(0)), Is.EqualTo((false, false, 0)));
    }

    /// <summary>A tap stays down through one whole frame and one physics step, whichever is longer.</summary>
    [Test]
    public void ATapIsSeenByAFrameAndAPhysicsStep()
    {
        var k = new TouchKeys();
        k.Tap(3, W, 50);
        k.Frame();
        Assert.That(k.NextTapEnd(51, out _, out _), Is.False, "the frame it came in");
        k.Frame();
        Assert.That(k.NextTapEnd(50, out _, out _), Is.False, "no physics step yet");
        Assert.That(k.Down(W), Is.True);
        k.Frame();
        Assert.That(k.NextTapEnd(51, out int source, out int key), Is.True);
        Assert.That((source, key, k.Any), Is.EqualTo((3, W, false)));
        Assert.That(k.NextTapEnd(51, out _, out _), Is.False);
    }

    [Test]
    public void TwoSourcesOnOneKeyHoldItTogether()
    {
        var k = new TouchKeys();
        k.Press(0, Q);
        k.Press(TouchKeys.SourceOf(TouchButton.Dash), Q);
        k.Release(0);
        Assert.That(k.Down(Q), Is.True);
        k.Clear();
        Assert.That((k.Any, k.Down(Q)), Is.EqualTo((false, false)));
    }

    [Test]
    public void ASecondTapStartsAgain()
    {
        var k = new TouchKeys();
        k.Tap(0, Q, 1);
        k.Frame();
        k.Frame();
        k.Tap(0, Q, 2);
        k.Frame();
        Assert.That(k.NextTapEnd(9, out _, out _), Is.False);
        k.Frame();
        Assert.That(k.NextTapEnd(9, out _, out _), Is.True);
    }

    [Test]
    public void ATapMarksWhatIsUnderTheFinger()
    {
        Assert.That(TouchRoute.Marked(7, 7, false), Is.EqualTo(7));
        Assert.That(TouchRoute.Marked(7, 7, true), Is.EqualTo(7), "a monster before the npc behind it");
        Assert.That(TouchRoute.Marked(0, 7, false), Is.EqualTo(7), "a near miss");
        Assert.That(TouchRoute.Marked(0, 7, true), Is.Zero, "an npc under the finger before a monster beside it");
        Assert.That(TouchRoute.Marked(0, 0, false), Is.Zero, "the free ground takes the mark away");
    }

    [Test]
    public void ATapOnAPlayerIsOnItsWholeFigure()
    {
        System.Numerics.Vector2 foot = new(500, 400), head = new(500, 300);
        Assert.That(TouchRoute.Beside(new(500, 350), foot, head), Is.EqualTo(-30f).Within(0.01), "the middle");
        Assert.That(TouchRoute.Beside(new(520, 300), foot, head), Is.Negative, "the side of the head");
        Assert.That(TouchRoute.Beside(new(540, 350), foot, head), Is.EqualTo(10f).Within(0.01), "beside it");
        Assert.That(TouchRoute.Beside(new(500, 240), foot, head), Is.EqualTo(30f).Within(0.01), "above its head");
        Assert.That(TouchRoute.Beside(new(503, 404), foot, foot), Is.EqualTo(5f).Within(0.01), "a figure without height");
    }

    [Test]
    public void ATapInTheWorldMeansTheNearestPlayerItCanSee()
    {
        static int Of(System.Numerics.Vector2 at, params (int Id, float X, float Y, bool Unseen)[] figures)
        {
            var tap = new PlayerTap(at, 20f);
            foreach (var f in figures) tap.Add(f.Id, new(f.X, f.Y), new(f.X, f.Y - 100), f.Unseen);
            return tap.Id;
        }
        Assert.That(Of(new(500, 350), (7, 500, 400, false)), Is.EqualTo(7));
        Assert.That(Of(new(500, 350), (7, 500, 400, true)), Is.Zero, "a hidden player is not given away");
        Assert.That(Of(new(500, 350), (7, 500, 400, true), (8, 510, 400, false)), Is.EqualTo(8), "nor does it take the tap of another");
        Assert.That(Of(new(500, 350), (7, 510, 400, false), (0, 500, 400, false)), Is.Zero, "the own figure in front");
        Assert.That(Of(new(530, 350), (7, 540, 400, false), (0, 500, 400, false)), Is.EqualTo(7), "beside the own figure");
        Assert.That(Of(new(700, 350), (7, 500, 400, false)), Is.Zero, "far from all");
        var crowd = Enumerable.Range(1, 10).Select(i => (i, 400f + 20 * i, 400f, false)).ToArray();
        for (int i = 1; i <= 10; i++) Assert.That(Of(new(400 + 20 * i, 350), crowd), Is.EqualTo(i), "in a crowd the one under the finger");
    }

    [Test]
    public void NoMenuOfAPlayerOpensInAFightOrBesideAnotherFinger()
    {
        Assert.That(TouchRoute.TapMayOpenMenu(fight: false, otherFinger: false), Is.True);
        Assert.That(TouchRoute.TapMayOpenMenu(fight: true, otherFinger: false), Is.False);
        Assert.That(TouchRoute.TapMayOpenMenu(fight: false, otherFinger: true), Is.False);
    }

    [Test]
    public void AHeldFingerMeansThePlayerATapMeans()
    {
        Assert.That(TouchRoute.Held(met: 7, tapped: 9), Is.EqualTo(9), "the ray meets the player behind the one that a tap means");
        Assert.That(TouchRoute.Held(met: 0, tapped: 9), Is.EqualTo(9), "the ray meets one's own figure");
        Assert.That(TouchRoute.Held(met: 7, tapped: 0), Is.EqualTo(7), "a tablet, where a tap means nobody");
        Assert.That(TouchRoute.Held(met: 0, tapped: 0), Is.Zero);
    }

    [Test]
    public void WindowsGetAFingerBeforeTheControls()
    {
        Assert.That(TouchRoute.Of(CommonDepth.Dialog, false, true, true), Is.EqualTo(TouchOwner.Ui));
        Assert.That(TouchRoute.Of(CommonDepth.PopupModal, false, true, false), Is.EqualTo(TouchOwner.Ui));
        Assert.That(TouchRoute.Of(int.MaxValue, false, true, true), Is.EqualTo(TouchOwner.Ui), "a movie outside the layers");
        Assert.That(TouchRoute.Of(-1, true, true, true), Is.EqualTo(TouchOwner.Ui), "an engine control");
        Assert.That(TouchRoute.Of(-1, false, false, true), Is.EqualTo(TouchOwner.Controls));
        const int hud = 5;
        Assert.That(TouchRoute.IsWindow(hud), Is.False);
        Assert.That(TouchRoute.Of(hud, false, true, false), Is.EqualTo(TouchOwner.Controls), "a button over a HUD piece");
        Assert.That(TouchRoute.Of(hud, false, false, true), Is.EqualTo(TouchOwner.Either));
        Assert.That(TouchRoute.Of(hud, false, false, false), Is.EqualTo(TouchOwner.Ui));
        int chat = TouchRoute.LayerOf(CommonDepth.Dialog, true);
        Assert.That(TouchRoute.IsWindow(chat), Is.False, "a standing HUD piece in the windows' layer");
        Assert.That(TouchRoute.Of(chat, false, false, true), Is.EqualTo(TouchOwner.Either));
        Assert.That(TouchRoute.LayerOf(CommonDepth.Dialog, false), Is.EqualTo(CommonDepth.Dialog));
        Assert.That(TouchRoute.IsWindow(new Ms2.Ui.Hud.SnowmanEventDialogController(new Ms2.Ui.SnowmanBoard()).LoadLayer), Is.False, "the snowman board is a HUD piece");
        Assert.That(TouchRoute.LayerOf(CommonDepth.PopupModal, true), Is.EqualTo(CommonDepth.PopupModal));
        foreach (int notice in new[] { CommonDepth.HeadUpDisplay, CommonDepth.SystemText, CommonDepth.Tooltip, CommonDepth.TopLayerNotify, CommonDepth.MassiveEvent })
            Assert.That(TouchRoute.IsWindow(notice), Is.False, notice.ToString());
    }

    /// <summary>They come by themselves, also in a fight: a finger on the stick stays there, and their buttons take a tap.</summary>
    [Test]
    public void ANoticeInTheLayerAboveTheWindowsIsNoWindowButADialogThereIs()
    {
        foreach (UiController c in new UiController[] { new Ms2.Ui.Hud.SidePopupTalkController(), new Ms2.Ui.Hud.ReconnectTopLayerNotifyController() })
        {
            int layer = TouchRoute.LayerOf(c.LoadLayer, false, c.IsHudPiece);
            Assert.That(TouchRoute.IsWindow(layer), Is.False, c.TypeName);
            Assert.That(TouchRoute.Of(layer, false, false, true), Is.EqualTo(TouchOwner.Either), c.TypeName);
            Assert.That(TouchRoute.Of(layer, false, true, false), Is.EqualTo(TouchOwner.Controls), c.TypeName);
        }
        var buy = new Ms2.Ui.Hud.SmartRecommendBillingDialogController();
        Assert.That(TouchRoute.IsWindow(TouchRoute.LayerOf(buy.LoadLayer, false, buy.IsHudPiece)), Is.True, "a dialog that asks for money");
        Assert.That(TouchRoute.IsWindow(TouchRoute.LayerOf(CommonDepth.Dialog, false, true)), Is.True, "the fishing float's layer");
    }

    [Test]
    public void TheChatsLinesScrollAndTheChatAndTheQuestsNeverStartTheStickOrTheCamera()
    {
        const int hud = 5;
        foreach (bool stick in new[] { false, true })
        {
            Assert.That(TouchRoute.Of(hud, false, false, stick, TouchPiece.Lines), Is.EqualTo(TouchOwner.Scroll));
            Assert.That(TouchRoute.Of(hud, false, false, stick, TouchPiece.Taps), Is.EqualTo(TouchOwner.Ui));
            Assert.That(TouchRoute.Of(hud, false, true, stick, TouchPiece.Lines), Is.EqualTo(TouchOwner.Controls), "a button before the chat");
            Assert.That(TouchRoute.Of(CommonDepth.Dialog, false, false, stick, TouchPiece.Lines), Is.EqualTo(TouchOwner.Ui), "a window over the chat");
        }
    }

    static bool OnPhone(TouchOptions.Mode m, bool device, double shortPx, double dpi, bool original = false) =>
        WindowFit.OwnLayout(m, device, (float)(shortPx * 25.4 / dpi), original);

    [Test]
    public void TheScreenIsMeasuredOnlyWhereItsSizeDecides()
    {
        foreach (var m in Enum.GetValues<TouchOptions.Mode>())
            foreach (bool device in new[] { false, true })
                Assert.That(WindowFit.FormOf(m, device, 60) != WindowFit.FormOf(m, device, 300), Is.EqualTo(WindowFit.BySize(m, device)), $"{m}, touch {device}");
        Assert.That(WindowFit.BySize(TouchOptions.Mode.Auto, false), Is.False, "a PC, whose display server answers a frame later");
    }

    /// <summary>The fishing float fills the screen in the popups' layer and is played with the action key alone.</summary>
    [Test]
    public void AFingerAnywhereIsTheActionKeyOfAGameThatNeedsOnlyThat()
    {
        foreach (bool button in new[] { false, true })
            foreach (int layer in new[] { -1, 5, CommonDepth.Dialog, CommonDepth.HeadUpDisplay, new Ms2.Ui.Hud.FishingFloatDialogController().LoadLayer })
                Assert.That(TouchRoute.Of(layer, false, button, true, TouchPiece.Lines, true), Is.EqualTo(TouchOwner.Action), $"layer {layer}, button {button}");
        Assert.That(TouchRoute.Of(CommonDepth.PopupModal, false, false, false, TouchPiece.None, true), Is.EqualTo(TouchOwner.Ui), "a message box over the game");
        Assert.That(TouchRoute.Of(-1, true, false, false, TouchPiece.None, true), Is.EqualTo(TouchOwner.Ui), "an engine control over the game");
    }

    [Test]
    public void OptionValues()
    {
        foreach (var m in Enum.GetValues<TouchOptions.Mode>())
            Assert.That(TouchOptions.ParseMode(TouchOptions.ModeValue(m)), Is.EqualTo(m));
        Assert.That(TouchOptions.ParseMode(null), Is.EqualTo(TouchOptions.Mode.Auto));
        Assert.That(TouchOptions.Wanted(TouchOptions.Mode.Auto, false), Is.False, "a desktop keeps its controls");
        Assert.That(TouchOptions.Wanted(TouchOptions.Mode.Auto, true), Is.True);
        Assert.That(TouchOptions.Wanted(TouchOptions.Mode.On, false), Is.True);
        Assert.That(TouchOptions.Wanted(TouchOptions.Mode.Off, true), Is.False);
        Assert.That(OnPhone(TouchOptions.Mode.Auto, true, 1440, 512), Is.True, "a phone: 71 mm");
        Assert.That(OnPhone(TouchOptions.Mode.Auto, true, 1600, 299), Is.False, "a tablet: 136 mm");
        Assert.That(OnPhone(TouchOptions.Mode.Auto, false, 720, 512), Is.False, "a desktop, whatever its screen");
        Assert.That(OnPhone(TouchOptions.Mode.On, false, 2160, 96), Is.True);
        Assert.That(OnPhone(TouchOptions.Mode.Off, true, 1440, 512), Is.False);
        foreach (var m in Enum.GetValues<TouchOptions.Mode>())
            Assert.That(OnPhone(m, true, 1440, 512, original: true), Is.False, "the original windows were asked for");
        Assert.That(TouchOptions.ParseNumber("999", 100, 90, 150), Is.EqualTo(150));
        Assert.That(TouchOptions.ParseNumber("x", 100, 90, 150), Is.EqualTo(100));
        Assert.That(TouchOptions.Snap(104, 90, 150, 10), Is.EqualTo(100));
        Assert.That(TouchOptions.Snap(105, 90, 150, 10), Is.EqualTo(110));
    }
}

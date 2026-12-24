using Ms2.Avm2.Flash;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using Ms2.Ui.Phone;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>What the native talk window asks to hear for each way to press a part: the same as the original window, at the same step.</summary>
public partial class TalkWindowTests
{
    static PressGestures.Side PressSide(bool native, int kind, int rows)
    {
        var t = Open(native, kind == 0 ? new() { Script = "One", OpenTalkReward = true } : Page(kind), kind == 0 ? 3 : kind, c =>
        {
            Setup(c, kind);
            if (kind == 0) { c.Reward.Meso = 99; c.Reward.Items.Add(Item.Create(GameTables.Shared(TalkCinematicTests.Packs(), "en").Items, 20000001, 1)); }
        });
        t.Run(120);
        for (int i = 0; i < rows; i++) { t.MouseTo(900, 1000); t.Player.Wheel(-1); t.Run(3); }
        return new(t.Player, (AsDisplayObject)t.Host.Entity, () => t.Run(3), t.Host, t.Run);
    }

    [Test, GameData, NonParallelizable]   // sets UiSound.Requested
    public void EveryPressSoundsAsInTheOriginal()
    {
        double end = TalkWindow.ButtonY + 40, bar = TalkWindow.ScrollX + 12;
        (string, double, double) next = ("next", 1380, end), leave = ("end", 1200, end), panel = ("panel", 100, 1100),
            up = ("scroll up", bar, TalkWindow.ScrollY + 12), down = ("scroll down", bar, TalkWindow.ScrollY + TalkWindow.ViewHeight - 8);
        PressGestures.Compare(n => PressSide(n, 9, 2), new[] { next, leave, panel, ("choice", 900.0, ChoiceY(0)), ("text", 600.0, TalkWindow.ViewY + 20),
            up, ("scroll thumb", bar, 1000.0) }, 100, 1000, leaves: "end");
        PressGestures.Compare(n => PressSide(n, 9, 0), new[] { up, down, ("track", bar, TalkWindow.ScrollY + TalkWindow.ViewHeight - 40) }, 100, 1000);         // the upper arrow is off at the first row
        PressGestures.Compare(n => PressSide(n, 0, 0), new[] { next, leave, ("item", ItemAt.X, ItemAt.Y) }, 100, 1000, leaves: "end");
    }

    static (double X, double Y) ItemAt
    {
        get
        {
            var t = Open(true, new() { Script = "One", OpenTalkReward = true }, 3, c => c.Reward.Items.Add(Item.Create(GameTables.Shared(TalkCinematicTests.Packs(), "en").Items, 20000001, 1)));
            var (x, y) = t.Window.ItemPlace(0);
            return (x + 20, y + 20);
        }
    }

    /// <summary>A tap on the phone clicks for a button and a card, once, and not for an item, a text or a swipe.</summary>
    [Test, GameData]
    public void ATapOnThePhoneClicksOnce()
    {
        int Clicks(int kind, Action<Talk, TalkPhoneWindow> act)
        {
            var (t, w) = OpenPhone(Page(kind), kind, c =>
            {
                Setup(c, kind);
                if (kind == 3) c.Reward.Items.Add(Item.Create(GameTables.Shared(TalkCinematicTests.Packs(), "en").Items, 20000001, 1));
            });
            int n = 0;
            w.Click = () => n++;
            act(t, w);
            Assert.That(t.Log, Has.None.StartsWith("no "));
            return n;
        }
        Assert.That(Clicks(3, (t, w) => Tap(t, w, "next")), Is.EqualTo(1));
        Assert.That(Clicks(2, (t, w) => Tap(t, w, "end")), Is.EqualTo(1));
        Assert.That(Clicks(9, (t, w) => Tap(t, w, "choice 1")), Is.EqualTo(1));
        Assert.That(Clicks(3, (t, w) => Tap(t, w, "item 0")), Is.EqualTo(0), "an item");
        Assert.That(Clicks(9, (t, w) =>
        {
            var list = w.Areas.First(a => a.Find("choice 1") != null);
            var b = list.Find("choice 1").Box;
            double x = b.X + b.W / 2.0 + list.List.View.X, y = b.Y + b.H / 2.0 + list.List.View.Y - list.List.Scroll.Offset;
            t.Player.MouseMove(x, y); t.Player.MouseButton(true); t.Run(1); t.Player.MouseMove(x, y - 200); t.Run(1); t.Player.MouseButton(false); t.Run(1);
        }), Is.EqualTo(0), "a swipe");
    }
}

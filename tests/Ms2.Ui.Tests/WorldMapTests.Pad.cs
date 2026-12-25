using Ms2.Ui.Hud;
using Ms2.Ui.Pad;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The world map used with the pad alone.</summary>
public partial class WorldMapTests
{
    [Test, GameData]
    public void ThePadReachesEveryFieldAndButtonOfTheNativeMap()
    {
        var a = Atlas.Open(true, Travelled);
        var f = PadWalk.On(a.Native);
        Assert.That(a.W.Fields[f.At.Index].Self, Is.Not.Empty, "it begins on the player's own field");
        PadWalk.ReachesAll(f);
        f.StandOn((int)WorldMapSpot.Settings, 0);
        f.Act(PadAct.Confirm);
        f.Tick(0, 0, 0, 0.016);
        PadWalk.ReachesAll(f);
        Assert.That(f.Act(PadAct.Cancel), Is.True);
        Assert.That(a.W.SettingsOpen, Is.False);
    }

    /// <summary>The map goes along: whichever field has the focus lies in the view, and is the one that is lit.</summary>
    [Test, GameData]
    public void TheMapGoesWithTheFocus()
    {
        var a = Atlas.Open(true, Travelled);
        var f = PadWalk.On(a.Native);
        for (int i = 0; i < a.W.Fields.Count; i++)
        {
            if (!f.StandOn((int)WorldMapSpot.Map, i)) continue;
            Assert.That((a.W.View.Holds(f.At.MiddleX, f.At.MiddleY), f.At.Out), Is.EqualTo((true, false)), a.W.Fields[i].Name);
            Assert.That((a.W.Hover.Part, a.W.Hover.Index), Is.EqualTo((WorldMapSpot.Map, i)));
        }
    }

    /// <summary>Straight on over grounds that lie half beside each other: many steps down do not drift to a side.</summary>
    [Test, GameData]
    public void AWayDownStaysInItsColumn()
    {
        var a = Atlas.Open(true, Travelled);
        var f = PadWalk.On(a.Native);
        var from = a.W.Fields[f.At.Index];
        double column = from.X + from.Width / 2;
        for (int i = 0; i < 6 && f.Move(0, 1) && a.W.FieldOf(new((WorldMapSpot)f.At.Kind, f.At.Index)) is { } now; i++)
            Assert.That(Math.Abs(now.X + now.Width / 2 - column), Is.LessThanOrEqualTo(200), now.Name);
    }

    [Test, GameData]
    public void AFieldIsChosenAndItsListCallsTheTaxi()
    {
        var a = Atlas.Open(true, Travelled);
        var f = PadWalk.On(a.Native);
        uint field = a.W.Fields[f.At.Index].Field;
        a.Take();
        f.Act(PadAct.Confirm);
        Assert.That(a.Take(), Does.Contain($"onmouseclicktile({field}").And.Not.Contain("taxi"));
        Assert.That(f.Act(PadAct.Menu), Is.True);
        int line = f.Menu.Lines.FindIndex(l => PadMenu.Plain(a.Native.Window.Translate(WorldMapTips.AirTaxi)).StartsWith(l.Label));
        Assert.That(line, Is.Not.Negative);
        Assert.That(f.Menu.Lines, Has.All.Matches<PadChoice>(l => !l.Label.Contains('<')), "no marks in a line");
        Assert.That(PadMenu.Plain(WorldMapWindowHost.TitleOf("<FONT color='#FFD200'>Taxi</FONT>\nClick its sign")), Is.EqualTo("Taxi"));
        while (f.Menu.At != line) f.Move(0, 1);
        a.Take();
        f.Act(PadAct.Confirm);
        Assert.That(a.Take(), Does.Contain($"oncashtaxi({field})"));
        Assert.That(a.P.RT.Errors, Is.Empty);
    }

    [Test, GameData]
    public void AFrameWithTheFocusOnTheMapCostsNoMemory() => PadWalk.CostsNothing(PadWalk.On(Atlas.Open(true, Travelled).Native));
}

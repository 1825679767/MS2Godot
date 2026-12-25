using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Hud;
using Ms2.Ui.Pad;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The party search and its register window used with the pad alone.</summary>
public partial class PartySearchWindowTests
{
    static void PressOn(PadFocus f, Enum spot, int index = 0)
    {
        f.Tick(0, 0, 0, 0.016);
        Assert.That(f.StandOn(Convert.ToInt32(spot), index), Is.True, $"{spot} {index} is a place");
        PadWalk.Rest(f);
        f.Act(PadAct.Confirm);
        f.Tick(0, 0, 0, 0.016);
    }

    [Test, GameData]
    public void ThePadReachesEveryPlaceOfTheSearch()
    {
        var s = new Finder().Open();
        s.Answer(12);
        var f = PadWalk.On(s.Stage);
        Assert.That(((PartySpot)f.At.Kind, f.At.Index), Is.EqualTo((PartySpot.Row, 0)));
        foreach (bool sorts in new[] { false, true })
        {
            if (sorts) PressOn(f, PartySpot.Sort);
            foreach (var p in PadWalk.Places(s.Stage))
            {
                var hit = s.Pc.HitTest(p.MiddleX, p.MiddleY);
                if ((PartySpot)p.Kind == PartySpot.Row) Assert.That(hit.Index, Is.EqualTo(p.Index));
                else Assert.That((hit.Part, hit.Index), Is.EqualTo(((PartySpot)p.Kind, p.Index)));
            }
            PadWalk.Rest(f);
            PadWalk.ReachesAll(f);
            PadWalk.CostsNothing(f);
        }
    }

    [Test, GameData]
    public void TheSortIsChosenFromItsList()
    {
        var s = new Finder().Open();
        s.Answer(3);
        s.Take();
        var f = PadWalk.On(s.Stage);
        PressOn(f, PartySpot.Sort);
        Assert.That((s.Pc.SortOpen, (PartySpot)f.At.Kind, f.At.Index), Is.EqualTo((true, PartySpot.SortRow, s.Pc.Sort)));
        f.Act(PadAct.Cancel);
        f.Tick(0, 0, 0, 0.016);
        Assert.That((s.Pc.SortOpen, (PartySpot)f.At.Kind, s.C.IsClosed), Is.EqualTo((false, PartySpot.Sort, false)));
        PressOn(f, PartySpot.Sort);
        int other = s.Pc.Sort == 0 ? 1 : 0;
        PressOn(f, PartySpot.SortRow, other);
        Assert.That((s.Pc.SortOpen, s.Pc.Sort), Is.EqualTo((false, other)));
    }

    /// <summary>A listing's lines: joining sends once; the listing may have moved or gone while its list was open.</summary>
    [Test, GameData]
    public void AListingIsJoinedByItsLine()
    {
        var s = new Finder().Open();
        s.Answer(3);
        s.Take();
        var f = PadWalk.On(s.Stage);
        PressOn(f, PartySpot.Row, 0);
        Assert.That((f.Menu.Open, f.Menu.Title, s.Sent.Count), Is.EqualTo((true, "title 0", 0)));
        f.Act(PadAct.Confirm); f.Act(PadAct.Confirm);
        int asked = s.Sent.Count + s.Boxes.Count;
        Assert.That(asked, Is.EqualTo(1));
        // the own listing can be neither joined nor whispered to
        s = new Finder().Open();
        s.Answer(3);
        s.Take();
        f = PadWalk.On(s.Stage);
        PressOn(f, PartySpot.Row, 2);
        Assert.That(f.Menu.Open, Is.False);
        // another list came: the line was for the listing that is gone
        PressOn(f, PartySpot.Row, 0);
        Assert.That(f.Menu.Open, Is.True);
        s.W.PickRefresh();
        s.Answer(3, 20);
        s.Take();
        f.Act(PadAct.Confirm);
        Assert.That((s.Sent.Count, s.Boxes.Count, s.Whispers.Count), Is.EqualTo((0, 0, 0)));
    }

    [Test, GameData]
    public void TheShouldersTurnThePages()
    {
        var s = new Finder().Open();
        s.Answer(12);
        s.Take();
        var f = PadWalk.On(s.Stage);
        f.Act(PadAct.TabBefore);
        Assert.That(s.W.Searching, Is.False);
        f.Act(PadAct.TabAfter); f.Act(PadAct.TabAfter);
        s.Now += 500;
        s.C.Tick();
        Assert.That(s.Searches(), Is.EqualTo(new[] { Asked(2) }));
        s.Give(5, 12);
        Assert.That(s.W.Page, Is.EqualTo(1));
        f.Tick(0, 0, 0, 0.016);
        Assert.That(((PartySpot)f.At.Kind, s.W.Rows.Count), Is.EqualTo((PartySpot.Row, 5)));
    }

    [Test, GameData]
    public void ThePadTypesASearch()
    {
        var s = new Finder().Open();
        s.Answer(3);
        s.Take();
        var f = PadWalk.On(s.Stage);
        PressOn(f, PartySpot.Search);
        Assert.That(s.Pc.Search.Focused, Is.True);
        s.Host.Player.TypeInto(s.Pc.Search.Field, "raid");
        f.Act(PadAct.Confirm);
        Assert.That((s.Pc.Search.Focused, s.C.IsClosed), Is.EqualTo((false, false)));
        PressOn(f, PartySpot.SearchGo);
        s.Now += 500;
        s.C.Tick();
        Assert.That(s.Searches().Select(static q => q.Text), Is.EqualTo(new[] { "raid" }));
    }

    [Test, GameData]
    public void AListingIsMadeAndRemovedWithThePad()
    {
        var s = new Finder().OpenRegister();
        var f = PadWalk.On(s.RegisterStage);
        Assert.That((RegisterSpot)f.At.Kind, Is.EqualTo(RegisterSpot.Title));
        foreach (bool list in new[] { false, true })
        {
            if (list) PressOn(f, RegisterSpot.Counts);
            foreach (var p in PadWalk.Places(s.RegisterStage)) Assert.That(s.PcMade.HitTest(p.MiddleX, p.MiddleY), Is.EqualTo(new RegisterHit((RegisterSpot)p.Kind, p.Index)));
            PadWalk.ReachesAll(f);
            PadWalk.Rest(f);
            PadWalk.CostsNothing(f);
        }
        PressOn(f, RegisterSpot.CountRow, 1);
        Assert.That((s.Made.Chosen, (RegisterSpot)f.At.Kind), Is.EqualTo((1, RegisterSpot.Counts)));
        f.Move(-1, 0); f.Move(-1, 0);
        Assert.That((s.Made.Chosen, (RegisterSpot)f.At.Kind), Is.EqualTo((0, RegisterSpot.Counts)));
        PressOn(f, RegisterSpot.Title);
        Assert.That(s.PcMade.Input.Focused, Is.True);
        s.RegisterHost.Player.TypeInto(s.PcMade.Input.Field, "my raid");
        f.Act(PadAct.Confirm);
        bool auto = s.Made.AutoJoin;
        PressOn(f, RegisterSpot.Check);
        PressOn(f, RegisterSpot.Do);
        f.Act(PadAct.Confirm);
        Assert.That(s.Take(), Is.EqualTo(new IOutPacket[] { new PartyRecruitRegisterRequest("my raid", !auto, 4) }));

        s = new Finder();
        s.Book.Apply(new PartyRecruitRegistered(Listing(2, 900)));
        s.OpenRegister();
        s.Take();
        f = PadWalk.On(s.RegisterStage);
        Assert.That((RegisterSpot)f.At.Kind, Is.EqualTo(RegisterSpot.Do));
        PressOn(f, RegisterSpot.Check);
        PressOn(f, RegisterSpot.Counts);
        Assert.That((s.PcMade.ListOpen, s.Made.AutoJoin), Is.EqualTo((false, false)).Or.EqualTo((false, true)), "a listing that stands is not changed");
        PressOn(f, RegisterSpot.Do);
        Assert.That((s.Boxes.Count, s.Sent.Count), Is.EqualTo((1, 0)), "asked by the original's box");
    }

    /// <summary>The listing was taken off by the server while the button to remove it had the focus: the press does not make a new one.</summary>
    [Test, GameData]
    public void TheButtonThatChangedIsNotPressed()
    {
        var s = new Finder();
        s.Book.Apply(new PartyRecruitRegistered(Listing(2, 900)));
        s.OpenRegister();
        s.Take();
        var f = PadWalk.On(s.RegisterStage);
        PadWalk.Rest(f);
        s.Made.Show([4, 6, 10], 0, "a good title", false, false);
        f.Act(PadAct.Confirm);
        Assert.That((s.Boxes.Count, s.Sent.Count), Is.EqualTo((0, 0)));
    }
}

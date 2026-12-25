using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Quest;
using Ms2.Ui.Hud;
using Ms2.Ui.Pad;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The guild window used with the pad alone.</summary>
public partial class GuildWindowTests
{
    static void PressOn(PadFocus f, GuildSpot spot, int index = 0)
    {
        f.Tick(0, 0, 0, 0.016);
        Assert.That(f.StandOn((int)spot, index), Is.True, $"{spot} {index} is a place");
        PadWalk.Rest(f);
        f.Act(PadAct.Confirm);
        f.Tick(0, 0, 0, 0.016);
    }

    /// <summary>Goes down to a line of the open list and takes it.</summary>
    static void Choose(PadFocus f, int line)
    {
        Assert.That(f.Menu.Open, Is.True, "the list is open");
        while (f.Menu.At != line) f.Move(0, 1);
        f.Act(PadAct.Confirm);
    }

    static Box PadBox(GuildBook guild) => new(guild, before: c => { c.EffectIcon = (_, _) => "x.png"; c.EffectText = (_, _, what) => what; c.FieldCapacity = _ => 50; c.Events = guild.Events; });

    [Test, GameData]
    public void ThePadReachesEveryPlaceOfEveryPage()
    {
        var wrong = new List<string>();
        foreach (var b in new[] { PadBox(RichGuild()), PadBox(Seeking()) })
        {
            var f = PadWalk.On(b.Host);
            foreach (var page in b.W.Tabs.Select(t => t.Page).ToList())
            {
                b.Tab(page);
                if (page == GuildPage.Join) Found(b, 5);
                for (int inner = 0; inner == 0 || inner < GuildWindowState.InnerTabs(b.W.Page).Count; inner++) { b.W.PickInner(inner); Check(page + " " + inner); }
            }
            if (!b.Book.InGuild) continue;
            b.Tab(GuildPage.Member);
            b.Click(GuildSpot.Sort);
            Check("the sorts");
            b.W.CloseMenu();
            b.Tab(GuildPage.Manage);
            b.W.PickMember("Boss");
            foreach (var open in new Action[] { b.W.PickGrades, b.W.PickMail, b.W.PickPropensity, b.W.PickMemberGrade, b.W.PickDonate })
            {
                open();
                Check(b.W.Popup.ToString());
                b.W.ClosePopup();
            }
            b.C.OpenCategoryPage("Storage");
            b.Click(GuildSpot.Slot, 0);
            b.Click(GuildSpot.Gift);
            Check("a gift");
            b.Click(GuildSpot.Receiver);
            Check("who gets it");

            void Check(string where)
            {
                PadWalk.Rest(f);
                foreach (var p in PadWalk.Places(b.Host))
                {
                    var hit = b.W.HitTest((GuildSpot)p.Kind == GuildSpot.Row ? p.X + 2 : p.MiddleX, p.MiddleY);
                    if ((hit.Part, hit.Index) != ((GuildSpot)p.Kind, p.Index)) wrong.Add($"{where}: {(GuildSpot)p.Kind} {p.Index} is {hit}");
                }
                PadWalk.ReachesAll(f);
                PadWalk.CostsNothing(f);
            }
        }
        Assert.That(wrong, Is.Empty, string.Join("\n", wrong));
    }

    /// <summary>The game measures the overview's notice with its font each time it is asked how high it is; a frame does not ask.</summary>
    [Test, GameData]
    public void ARestingFocusDoesNotMeasureTheNotice()
    {
        var b = PadBox(RichGuild());
        int asked = 0;
        b.W.TextHeight = (_, _) => { asked++; return 300; };
        b.Tab(GuildPage.Info);
        var f = PadWalk.On(b.Host);
        PadWalk.Rest(f);
        asked = 0;
        PadWalk.CostsNothing(f);
        Assert.That(asked, Is.Zero);
        b.W.PickDonate();
        f.Tick(0, 0, 0, 0.016);
        PadWalk.Rest(f);
        asked = 0;
        PadWalk.CostsNothing(f);
        Assert.That(asked, Is.Zero);
    }

    static void Found(Box b, int count, int from = 0) => b.Book.Apply(new GuildMessage(0x57)
    {
        SearchCount = count, Results = Enumerable.Range(from, count).Select(i => new GuildSearchEntry { GuildId = 50 + i, Name = "Guild" + i, MemberCount = 5, Capacity = 60, MasterId = 70 + i, MasterName = "M" + i }).ToList(),
    });

    /// <summary>Every page is come to with the triggers and its inner tabs with the shoulders, there and back.</summary>
    [Test, GameData]
    public void TheTriggersAndShouldersGoThroughAllTabs()
    {
        var b = PadBox(RichGuild());
        var f = PadWalk.On(b.Host);
        var seen = new List<GuildPage>();
        for (int i = 0; i < b.W.Tabs.Count; i++)
        {
            seen.Add(b.W.Page);
            int inner = GuildWindowState.InnerTabs(b.W.Page).Count;
            for (int n = 0; n < inner; n++) { Assert.That(b.W.Inner, Is.EqualTo(n)); f.Act(PadAct.TabAfter); }
            f.Act(PadAct.CategoryAfter);
        }
        Assert.That((seen.Distinct().Count(), b.W.Page), Is.EqualTo((b.W.Tabs.Count, seen[0])), "once round");
        f.Act(PadAct.CategoryBefore);
        Assert.That(b.W.Page, Is.EqualTo(seen[^1]));
    }

    [Test, GameData]
    public void ADonationIsCountedWithTheDirectionAskedAndSentOnce()
    {
        var b = PadBox(Guild(false));
        var f = PadWalk.On(b.Host);
        PressOn(f, GuildSpot.Donate);
        Assert.That((b.W.Popup, (GuildSpot)f.At.Kind), Is.EqualTo((GuildPopup.Donate, GuildSpot.Slider)));
        for (int i = 0; i < 9; i++) f.Move(1, 0);
        f.Move(-1, 0);
        Assert.That(b.W.DonateCount, Is.EqualTo(3), "one less than the most");
        PressOn(f, GuildSpot.PopupOk);
        Assert.That((f.Menu.Open, f.Menu.At, b.Sent.Count), Is.EqualTo((true, 0, 0)));
        Assert.That(f.Menu.Title, Does.EndWith("3"));
        f.Act(PadAct.Confirm);
        Assert.That((f.Menu.Open, b.W.Popup, b.Sent.Count), Is.EqualTo((false, GuildPopup.Donate, 0)), "it begins on no");
        PressOn(f, GuildSpot.PopupOk);
        Choose(f, 1);
        for (int i = 0; i < 4; i++) { f.Act(PadAct.Confirm); f.Tick(0, 0, 0, 0.016); }
        Assert.That(b.TakeSent(), Is.EqualTo(new IOutPacket[] { new GuildDonateRequest(3) }));
        Assert.That((b.W.Popup, (GuildSpot)f.At.Kind), Is.EqualTo((GuildPopup.None, GuildSpot.Donate)), "back on the button");
        PressOn(f, GuildSpot.Donate);
        Assert.That((b.Sent.Count, b.W.Popup), Is.EqualTo((0, GuildPopup.None)), "until the answer");
    }

    [Test, GameData]
    public void AnApplicantIsTakenInOrTurnedAwayOnce([Values] bool accept)
    {
        var b = PadBox(RichGuild());
        b.Tab(GuildPage.Accept);
        b.TakeSent();
        var f = PadWalk.On(b.Host);
        Assert.That(((GuildSpot)f.At.Kind, f.At.Index), Is.EqualTo((GuildSpot.Row, 0)));
        PressOn(f, GuildSpot.Row, 1);
        string who = b.W.Requests[1].Name;
        Assert.That((f.Menu.Title, b.Sent.Count), Is.EqualTo((who, 0)));
        Choose(f, accept ? 0 : 1);
        if (!accept)
        {
            Assert.That((f.Menu.Open, f.Menu.At, b.Sent.Count), Is.EqualTo((true, 0, 0)), "a refusal is asked, beginning on no");
            f.Act(PadAct.Confirm);
            Assert.That((f.Menu.Open, b.Sent.Count), Is.EqualTo((false, 0)));
            PressOn(f, GuildSpot.Row, 1);
            Choose(f, 1);
            Choose(f, 1);
        }
        f.Act(PadAct.Confirm);
        f.Act(PadAct.Confirm);
        Assert.That(b.TakeSent().OfType<GuildRespondRequest>().Count(), Is.EqualTo(1));
    }

    /// <summary>The list of applicants comes anew while a line of one of them is under the finger.</summary>
    [Test, GameData]
    public void ALineIsNotForTheOneWhoCameInTheApplicantsPlace()
    {
        var b = PadBox(RichGuild());
        b.Tab(GuildPage.Accept);
        b.TakeSent();
        var f = PadWalk.On(b.Host);
        PressOn(f, GuildSpot.Row, 0);
        string who = b.W.Requests[0].Name;
        b.Book.Apply(new GuildMessage(0x55) { GuildRequests = Enumerable.Range(5, 3).Select(i => new GuildJoinRequestForGuild { Id = 900 + i, GuildId = 7, CharId = 300 + i, Name = "Asks" + i, JobCode = 10, Level = 20, Time = 1_700_000_000 }).ToList() });
        Assert.That(b.W.Requests.Any(q => q.Name == who), Is.False);
        f.Act(PadAct.Confirm);
        Assert.That(b.TakeSent().OfType<GuildRespondRequest>(), Is.Empty);
        f.Tick(0, 0, 0, 0.016);
        f.Act(PadAct.Confirm);
        Assert.That((f.Menu.Open, b.Sent.OfType<GuildRespondRequest>().Count()), Is.EqualTo((false, 0)), "a press of that moment is for nobody");
    }

    [Test, GameData]
    public void AGuildIsLookedForAndAskedToJoin()
    {
        var b = PadBox(Seeking());
        Found(b, 3);
        uint tick = 10_000;
        b.Book.TickMs = () => tick;
        var f = PadWalk.On(b.Host);
        b.TakeSent();
        PressOn(f, GuildSpot.Row, 1);
        Assert.That(f.Menu.Title, Is.EqualTo("Guild1"));
        Choose(f, 0);
        f.Act(PadAct.Confirm);
        Assert.That(b.TakeSent().Select(p => p.GetType()), Is.EqualTo(new[] { typeof(GuildJoinRequestSend) }));
        // founding one asks for its name by the original's box
        b.Refuse();
        f.Act(PadAct.CategoryAfter);
        Assert.That((b.W.Page, (GuildSpot)f.At.Kind), Is.EqualTo((GuildPage.Create, GuildSpot.Create)));
        PressOn(f, GuildSpot.Create);
        Assert.That((b.Boxes.Count, b.Sent.OfType<GuildCreateRequest>().Count()), Is.EqualTo((1, 0)));
    }

    /// <summary>The grades and their rights: the shoulders go through the grades, a right is ticked, and saving is asked.</summary>
    [Test, GameData]
    public void TheRightsOfAGradeAreTickedAndSavedAfterAQuestion()
    {
        var b = PadBox(Guild(true));
        b.Tab(GuildPage.Manage);
        var f = PadWalk.On(b.Host);
        PressOn(f, GuildSpot.EditGrades);
        Assert.That((b.W.Popup, (GuildSpot)f.At.Kind), Is.EqualTo((GuildPopup.Grades, GuildSpot.GradeTab)));
        f.Act(PadAct.TabAfter); f.Act(PadAct.TabAfter);
        Assert.That(b.W.EditGrade, Is.EqualTo(2));
        PressOn(f, GuildSpot.Right, 1);
        Assert.That(b.W.RightOn(1), Is.True);
        PressOn(f, GuildSpot.Field, (int)GuildField.GradeName);
        Assert.That(b.W.Focus, Is.EqualTo(GuildField.GradeName));
        b.Type(GuildField.GradeName, "Knights");
        f.Act(PadAct.Cancel);
        Assert.That((b.W.Focus, b.W.Popup), Is.EqualTo((GuildField.None, GuildPopup.Grades)), "cancel ends the typing only");
        PressOn(f, GuildSpot.PopupOk);
        Assert.That((f.Menu.Open, b.Sent.Count), Is.EqualTo((true, 0)));
        Choose(f, 1);
        Assert.That(b.Sent.OfType<GuildGradeRequest>().Select(r => (r.Index, r.Grade.Name, r.Grade.Permissions)), Does.Contain((2, "Knights", GuildWindowState.MarkRight)));
        int sent = b.Sent.Count;
        f.Tick(0, 0, 0, 0.016);
        Assert.That((GuildSpot)f.At.Kind, Is.EqualTo(GuildSpot.EditGrades), "back on its button");
        for (int i = 0; i < 4; i++) { f.Act(PadAct.Confirm); f.Tick(0, 0, 0, 0.016); }
        Assert.That(b.Sent, Has.Count.EqualTo(sent), "a bounced yes saves once");
    }

    [Test, GameData]
    public void AMembersGradeAndExpulsionAreForTheMemberChosen()
    {
        var b = PadBox(Guild(true));
        b.Tab(GuildPage.Manage);
        var f = PadWalk.On(b.Host);
        PressOn(f, GuildSpot.Row, 3);
        string name = b.W.Chosen.Name;
        PressOn(f, GuildSpot.MemberGrade);
        Assert.That((b.W.Popup, (GuildSpot)f.At.Kind), Is.EqualTo((GuildPopup.MemberGrade, GuildSpot.NewGrade)));
        PressOn(f, GuildSpot.NewGrade);
        Assert.That((GuildSpot)f.At.Kind, Is.EqualTo(GuildSpot.MenuRow));
        PressOn(f, GuildSpot.MenuRow, 2);
        Assert.That((b.W.Menu, b.W.NewGrade, (GuildSpot)f.At.Kind), Is.EqualTo((GuildMenu.None, 3, GuildSpot.NewGrade)));
        b.Told.Clear();
        PressOn(f, GuildSpot.PopupOk);
        Assert.That(f.Menu.Title, Does.StartWith(name));
        Choose(f, 1);
        Assert.That(b.TakeTold(), Is.EqualTo(new[] { $"onChangeMemberGrade({name},3)" }));
        b.Refuse();
        b.Boxes.Clear();
        // to expel is the original's question; when the member leaves first there is nobody to expel
        f.StandOn((int)GuildSpot.Expel, 0);
        PadWalk.Rest(f);
        b.TakeSent();
        b.Answer(new GuildMessage(0x13) { Name = name });
        if (b.W.Chosen?.Name != name)
        {
            f.Act(PadAct.Confirm);
            Assert.That((b.Boxes.Count, b.Sent.Count), Is.EqualTo((0, 0)));
        }
    }

    [Test, GameData]
    public void AGiftIsChosenCountedAndAskedAbout()
    {
        var b = PadBox(Guild(false, All));
        b.C.OpenCategoryPage("Storage");
        var f = PadWalk.On(b.Host);
        Assert.That(((GuildSpot)f.At.Kind, f.At.Index), Is.EqualTo((GuildSpot.Slot, 0)));
        PressOn(f, GuildSpot.Slot, 0);
        PressOn(f, GuildSpot.Gift);
        Assert.That((b.W.Popup, (GuildSpot)f.At.Kind), Is.EqualTo((GuildPopup.Gift, GuildSpot.Receiver)));
        PressOn(f, GuildSpot.PopupOk);
        Assert.That((f.Menu.Open, b.Sent.Count), Is.EqualTo((false, 0)), "nobody is chosen");
        PressOn(f, GuildSpot.Receiver);
        PressOn(f, GuildSpot.MenuRow, 1);
        f.StandOn((int)GuildSpot.Field, (int)GuildField.Count);
        for (int i = 0; i < 20; i++) f.Move(1, 0);
        Assert.That(b.W.GiftCount, Is.EqualTo(7), "no more than there are");
        for (int i = 0; i < 3; i++) f.Move(-1, 0);
        Assert.That(b.Host.Fields.Of(GuildField.Count).text, Is.EqualTo("4"));
        b.Told.Clear();
        PressOn(f, GuildSpot.PopupOk);
        Assert.That(b.Told, Is.Empty);
        Choose(f, 1);
        Assert.That(b.TakeTold(), Is.EqualTo(new[] { $"onGiftGuildItem({b.W.Receivers[1].Name},20000004,1,4)" }));
    }

    /// <summary>A list longer than its page is gone through to its end, and the focus goes along with a member when others come and go.</summary>
    [Test, GameData]
    public void ALongListIsGoneThrough()
    {
        var b = PadBox(Guild(false, 0, 40));
        b.Tab(GuildPage.Member);
        var f = PadWalk.On(b.Host);
        for (int i = 0; i < 39; i++) f.Move(0, 1);
        Assert.That(((GuildSpot)f.At.Kind, f.At.Index), Is.EqualTo((GuildSpot.Row, 39)));
        PadWalk.Rest(f);
        string name = b.W.Members[f.At.Index].Name, first = b.W.Members[0].Name == "Ma" ? b.W.Members[1].Name : b.W.Members[0].Name;
        b.Answer(new GuildMessage(0x13) { Name = first });
        f.Tick(0, 0, 0, 0.016);
        Assert.That(b.W.Members[f.At.Index].Name, Is.EqualTo(name));
    }
}

using System.Xml.Linq;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The quest tracker and the party frames change between the movie's and the engine's while they run: the page, the fold, the traced
/// quest, the members and an open vote come along, and nothing is asked of the server or told twice.
/// </summary>
public partial class HudTests
{
    /// <summary>A window leaves its form, as the view's change of it does (MovieDialog.ReplacedBy).</summary>
    static void LeaveForm(UiController c, UiHost h)
    {
        h.Unload();
        c.PartHost?.Release();
    }

    static UiHost InForm(UiController c, NativePartHost form, UiModel m)
    {
        var h = new UiHost(form.Player, c, m);
        Assert.That(h.Load(), Is.True);
        return h;
    }

    /// <summary>Nine quests of an Explorer's list, all on the tracker, the last accepted first.</summary>
    static TrackerRig NineQuests(bool native)
    {
        static XDocument Each(Func<int, string> of) => XDocument.Parse("<ms2>" + string.Concat(Enumerable.Range(1, 9).Select(of)) + "</ms2>");
        var t = new Ms2.Quest.QuestTable("KR", _ => true) { Common = k => k == "s_quest_name_with_level" ? "{0} (Lv. {1})" : "" };
        t.AddQuests(Each(i => $"<quest id=\"{i}\"><basic questType=\"1\" standardLevel=\"{i}\" /><condition type=\"npc\" code=\"7\" value=\"1\" /></quest>"));
        t.BuildIndexes();
        t.AddDescriptions(Each(i => $"<quest questID=\"{i}\" name=\"Quest {i}\" />"));
        var quests = new ChangingQuests();
        for (int i = 1; i <= 9; i++) quests.Set(new(i, 1, 10 * i, 0, 1, false, false, new long[] { 0 }));
        return new TrackerRig(native, t, quests);
    }

    static string Seen(TrackerRig t) => $"{t.Place} {t.Rows} {t.Bar} page {t.Page} fold {t.C.Collapsed}";

    [Test, GameData]
    public void TheTrackersPageRowsAndPlaceStayWhenItsFormIsSwitched([Values] bool native)
    {
        var t = NineQuests(native);
        string first = t.Place;
        t.To(100, 80); t.Down(); t.By(0, 60); t.Let();
        Assert.That(t.Place, Is.Not.EqualTo(first));
        t.Click(240, 16);
        t.To(-60, 60);
        t.Frames(40);
        string seen = Seen(t);
        Assert.That(t.Page, Is.EqualTo("2"));
        Assert.That(t.Rows.Split(' '), Has.Length.EqualTo(4));
        for (int turn = 0; turn < 3; turn++)
        {
            t.Switch();
            Assert.That(Seen(t), Is.EqualTo(seen), $"switch {turn}, native {t.Native}");
        }
        Assert.That(t.H.RT.Errors, Is.Empty);
    }

    [Test, GameData]
    public void AFoldedListStaysFoldedInTheFormSwitchedTo([Values] bool native)
    {
        var t = NineQuests(native);
        t.C.SetCollapsed(true);
        t.Switch();
        Assert.That(t.C.Collapsed, Is.True);
        Assert.That(t.Bar, Does.EndWith("hidden"));
        t.C.SetCollapsed(false);
        t.Frames(30);
        Assert.That(t.Rows.Split(' '), Has.Length.EqualTo(4));
        Assert.That(t.H.RT.Errors, Is.Empty);
    }

    [Test, GameData]
    public void TheQuestsGoOnInTheFormSwitchedTo([Values] bool native)
    {
        var t = NineQuests(native);
        var quests = (ChangingQuests)t.C.State;
        // one is rewarded in the frame of the change, one after it
        quests.Set(quests.Get(9) with { State = 2 });
        t.C.OnQuestRewarded(9);
        t.Switch();
        Assert.That(t.Rows, Does.StartWith("8:"));
        quests.Set(quests.Get(8) with { State = 2 });
        t.C.OnQuestRewarded(8);
        t.Frames(60);
        Assert.That(t.Rows.Split(' ').Select(r => r[..1]), Is.EqualTo(new[] { "7", "6", "5", "4" }));
        Assert.That(t.H.RT.Errors, Is.Empty);
    }

    [Test, GameData]
    public void ATracedQuestStaysOnTopInTheFormSwitchedTo([Values] bool native)
    {
        var t = NineQuests(native);
        t.C.IsTraced = id => id == 3;
        t.Switch();
        Assert.That(t.Rows, Does.StartWith("3:"));
        string seen = Seen(t);
        t.Switch();
        t.Switch();
        Assert.That(Seen(t), Is.EqualTo(seen));
        t.Switch();
        Assert.That(t.Rows, Does.StartWith("3:"));
        Assert.That(t.H.RT.Errors, Is.Empty);
    }

    [Test, GameData]
    public void TheMembersPlaceAndVoteStayWhenThePartysFormIsSwitched([Values] bool native)
    {
        var p = new PartyRig(native);
        var v = PartyVote.Create(PartyVote.KickUser);
        (v.Id, v.Owner, v.Target, v.Name, v.Expires) = (7, 3, 4, "FixturePriest", 100);
        p.Book.Apply(new PartyVoteStart(PartyVote.KickUser, v), PartyFixture.SelfCharacterId, false);
        p.C.RefreshVote();
        p.Frames(30);
        string seen = Seen(p);
        Assert.That(p.Below, Does.Contain("m_partyVote"));
        for (int turn = 0; turn < 3; turn++)
        {
            p.Switch();
            Assert.That(Seen(p), Is.EqualTo(seen), $"switch {turn}, native {p.Native}");
        }
        Assert.That(p.Told(), Is.Empty, "a change of form asks and answers nothing");
        p.Book.Apply(new PartyVoteEnd(), PartyFixture.SelfCharacterId, false);
        p.C.RefreshVote();
        p.Frames(5);
        Assert.That(p.Below, Does.Not.Contain("m_partyVote"));
        Assert.That(p.H.RT.Errors, Is.Empty);

        static string Seen(PartyRig p) => $"{p.Place} {p.Rows} {p.Below}";
    }
}

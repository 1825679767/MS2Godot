using Ms2.Avm2;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The talk window of a maid npc: its own name over its lines, the maid words of its text and answers replaced when a page is
/// shown (cinematiccomponent.cpp:310-315, :511-525).</summary>
public partial class TalkCinematicTests
{
    static TalkCinematicController.TalkContent MaidPage(int speaker = 0) => new()
    {
        Script = "I am $MaidName$, my pay is $MaidSalary$.", SpeakerNpc = speaker,
        Distractors = { ("Pay $MaidSalary$", true), ("Later", false) },
    };

    static string Word(string t) => t.Replace("$MaidName$", "Mia").Replace("$MaidSalary$", "90 mesos");

    static string Speaker(UiHost h) => Rt.ToString(h.Get(h.Get(h.Get(Script(h), "m_npc"), "textField"), "text"));
    static string Typed(UiHost h) => Rt.ToString(h.Get(h.Get(h.FindNamed("typingText"), "textField"), "text"));
    static string Answer(UiHost h, int i) => Rt.ToString(h.Get(h.FindNamed("distractor" + i), "label"));

    [Test, GameData]
    public void AMaidsPageShowsItsOwnNameAndNoMaidWord()
    {
        var page = MaidPage();
        var (h, c, _, rt) = Load(page, 9, x => { x.TalkNpcIsMaid = () => true; x.MaidName = () => "Mia"; x.MaidWords = Word; });
        Assert.That(c.IsTalkComplete, Is.True);
        Assert.That(Speaker(h), Is.EqualTo("Mia"));
        Assert.That(Typed(h), Is.EqualTo("I am Mia, my pay is 90 mesos."));
        Assert.That((Answer(h, 0), Answer(h, 1)), Is.EqualTo(("Pay 90 mesos", "Later")));
        Assert.That(c.ShownChoices, Is.EqualTo(new[] { "Pay 90 mesos", "Later" }));
        Assert.That(page.Script, Does.Contain("$MaidName$"), "the script's own page is not written to: the next show reads the record again");
        Assert.That(page.Distractors[0].Text, Is.EqualTo("Pay $MaidSalary$"));
        Assert.That(rt.Errors, Is.Empty);
    }

    /// <summary>A maid's name is free text: the movie's name field shows it as written.</summary>
    [Test, GameData]
    public void AMaidsNameWithMarkupIsShownAsWritten()
    {
        var (h, _, _, rt) = Load(MaidPage(), 9, x => { x.TalkNpcIsMaid = () => true; x.MaidName = () => "<b>x</b> & y"; x.MaidWords = Word; });
        Assert.That(Speaker(h), Is.EqualTo("<b>x</b> & y"));
        Assert.That(rt.Errors, Is.Empty);
    }

    /// <summary>Another npc's page keeps its text (only a maid's goes through the words, :310); its answers go through them always (:511).</summary>
    [Test, GameData]
    public void AnotherNpcsPageKeepsItsTextAndNameButItsAnswersAreWorded()
    {
        var (h, _, _, rt) = Load(MaidPage(), 9, x => { x.MaidName = () => "Mia"; x.MaidWords = Word; });
        Assert.That(Speaker(h), Is.EqualTo("Royal Guard"));
        Assert.That(Typed(h), Does.Contain("$MaidName$"));
        Assert.That(Answer(h, 0), Is.EqualTo("Pay 90 mesos"));
        Assert.That(rt.Errors, Is.Empty);
    }

    [Test, GameData]
    public void APageSpokenByAnotherNpcKeepsThatNpcsName()
    {
        var (h, _, _, rt) = Load(MaidPage(speaker: Guard), 9, x => { x.TalkNpcIsMaid = () => true; x.MaidName = () => "Mia"; x.MaidWords = Word; });
        Assert.That(Speaker(h), Is.EqualTo("Royal Guard"));
        Assert.That(rt.Errors, Is.Empty);
    }
}

using Ms2.Formats.World;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The Design Lab's client side that needs no data: when the console opens (the instance type the server sends, the map id only as
/// the fallback), and that the lab is no home for the home-only entry dialogs.
/// </summary>
[TestFixture]
public class DesignLabClientTests
{
    // ----- the opener

    [Test] public void AGameMakerInstanceOpensTheConsole() => Assert.That(GameMakerEntry.Decide(62900000, 5, true, false), Is.True);
    [Test] public void AGameMakerInstanceOpensItOnAnyMap() => Assert.That(GameMakerEntry.Decide(2000001, 5, true, false), Is.True);

    [TestCase(0)] [TestCase(1)] [TestCase(2)] [TestCase(3)] [TestCase(4)] [TestCase(6)]
    public void OtherInstanceTypesDoNotOpenIt(int type) => Assert.That(GameMakerEntry.Decide(2000001, type, true, false), Is.False);

    [Test]
    public void TheMapIdDecidesOnlyWithoutAnInstanceType()
    {
        Assert.That(GameMakerEntry.Decide(62900000, null, true, false), Is.True, "no packet gave a type: the map id is the fallback");
        Assert.That(GameMakerEntry.Decide(2000001, null, true, false), Is.False);
        Assert.That(GameMakerEntry.Decide(62900000, 0, true, false), Is.False, "a known type other than GameMaker wins over the map id");
    }

    [Test] public void AnOpenConsoleIsNotOpenedAgain() => Assert.That(GameMakerEntry.Decide(62900000, 5, true, true), Is.False);
    [Test]
    public void TheGms2ProfileNeverOpensTheConsole()
    {
        Assert.That(GameMakerEntry.Decide(62900000, 5, true, false, isGms2: true), Is.False, "GMS2 has no Design Lab: even a GameMaker instance type opens nothing");
        Assert.That(GameMakerEntry.Decide(62900000, null, true, false, isGms2: true), Is.False);
        Assert.That(GameMakerEntry.Decide(62900000, 5, true, false, isGms2: false), Is.True, "the other profile is unchanged");
    }

    [Test]
    public void TheBrowseDialogAndTheEditorOpenOnlyFromTheConsoleAndNeverOnGms2()
    {
        Assert.That(GameMakerEntry.MayOpenLabDialog(consoleOpen: true, isGms2: false), Is.True);
        Assert.That(GameMakerEntry.MayOpenLabDialog(consoleOpen: false, isGms2: false), Is.False, "no console, no lab dialog");
        Assert.That(GameMakerEntry.MayOpenLabDialog(consoleOpen: true, isGms2: true), Is.False, "GMS2: never, even with a console");
        Assert.That(GameMakerEntry.MayOpenLabDialog(consoleOpen: false, isGms2: true), Is.False);
    }

    [Test]
    public void ThePublishedAnswersGoToTheBrowseDialogAndTheRestToTheConsole()
    {
        for (short sub = 0x20; sub <= 0x27; sub++) Assert.That(GameMakerEntry.IsBrowseAnswer(sub), Is.False, $"sub {sub:x}");
        for (short sub = 0x28; sub <= 0x2D; sub++) Assert.That(GameMakerEntry.IsBrowseAnswer(sub), Is.True, $"sub {sub:x}");
        Assert.That(GameMakerEntry.IsBrowseAnswer(0x2E), Is.False);
        Assert.That(GameMakerEntry.IsBrowseAnswer(0x1E), Is.False);
    }

    [TestCase(0, false)] [TestCase(1, false)] [TestCase(49, false)] [TestCase(50, true)] [TestCase(255, true)]
    public void OnlyAGmGradeIsAGm(int grade, bool gm) => Assert.That(GameMakerEntry.IsGmGrade(grade), Is.EqualTo(gm));

    [Test] public void WithoutALocalPlayerNothingOpens() => Assert.That(GameMakerEntry.Decide(62900000, 5, false, false), Is.False);

    // ----- the lab is no home

    [Test]
    public void TheDesignLabIsNoHomeForTheHomeDialogs()
    {
        Assert.That(HomeMenuEntry.EntryMapType(DesignLabField.MapId, 3), Is.Not.EqualTo(HomeMenuEntry.HomeMapType));
        Assert.That(HomeMenuEntry.EntryMapType(62000000, 3), Is.EqualTo(HomeMenuEntry.HomeMapType), "a home keeps its map type");
        Assert.That(HomeMenuEntry.EntryMapType(2000001, 0), Is.EqualTo(0));
    }
}

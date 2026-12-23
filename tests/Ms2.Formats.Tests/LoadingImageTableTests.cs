using System.Linq;
using System.Xml.Linq;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>The field-move loading picture choice (UILoadingProgress::GetLoadingImagePath / CLoadingImageTable), on made-up rows.</summary>
public class LoadingImageTableTests
{
    const string Always = "startTime=\"0-0-0-0-0-0\" endTime=\"0-0-0-0-0-0\"";

    static LoadingImageTable Table(params string[] rows) =>
        new(XDocument.Parse("<ms2>" + string.Concat(rows) + "</ms2>"));

    static string Row(int code, string bg, string extra = "") => $"<image code=\"{code:D8}\" locale=\"\" {Always} bgLoading=\"{bg}\" {extra} />";

    [Test]
    public void AnNaPackKeepsItsOwnRowsAndDropsKr()
    {
        string Loc(int code, string bg, string loc) => $"<image code=\"{code:D8}\" locale=\"{loc}\" {Always} bgLoading=\"{bg}\" />";
        var doc = XDocument.Parse("<ms2>" + Loc(100, "Na_01", "NA") + Loc(100, "Kr_01", "KR") + "</ms2>");
        Assert.That(new LoadingImageTable(doc, "NA").Candidates(100, DateTime.Now).Single(), Does.Contain("na_01"));
        Assert.That(new LoadingImageTable(doc).Candidates(100, DateTime.Now).Single(), Does.Contain("kr_01"));
    }

    [Test]
    public void SameOwnPicturesGiveTheScreenshot()
    {
        // two towns listing the same pictures: the client keeps the field on screen
        var t = Table(Row(100, "Town_01"), Row(100, "Town_02"), Row(200, "Town_02"), Row(200, "Town_01"));
        Assert.That(t.SameImages(200, 100, DateTime.Now), Is.True);
        Assert.That(t.PickForMove(200, 100, new Random(1)), Is.Null);
    }

    [Test]
    public void OtherOwnPicturesGiveATargetPicture()
    {
        var t = Table(Row(100, "Town_01"), Row(300, "Forest_01"), Row(300, "Forest_02"));
        var pick = t.PickForMove(300, 100, new Random(1));
        Assert.That(pick, Is.AnyOf("loadingimage/forest_01.dds", "loadingimage/forest_02.dds"));
    }

    [Test]
    public void CommonRowsCountForHasImageButNotForSameImages()
    {
        // neither map has pictures of its own: IsSameImages compares two empty sets, so the screenshot, even with a common row
        var common = "<image code=\"0\" locale=\"\" " + Always + " bgLoading=\"Common_01\" exceptMap=\"\" />";
        var t = Table(common);
        Assert.That(t.Candidates(400, DateTime.Now), Is.EqualTo(new[] { "loadingimage/common_01.dds" }));
        Assert.That(t.PickForMove(400, 500, new Random(1)), Is.Null);
        // the target has its own row, the map left has none: a picture, chosen among the common and own rows
        var t2 = Table(common, Row(400, "Own_01"));
        Assert.That(t2.PickForMove(400, 500, new Random(1)), Is.AnyOf("loadingimage/common_01.dds", "loadingimage/own_01.dds"));
    }

    [Test]
    public void NoPictureForTheTargetGivesTheScreenshot()
    {
        var t = Table(Row(100, "Town_01"));
        Assert.That(t.PickForMove(600, 100, new Random(1)), Is.Null);
    }

    [Test]
    public void ATransitionMovieOfTheMapLeftGivesTheScreenshot()
    {
        var t = Table(Row(100, "Town_01"), Row(300, "Forest_01"),
            $"<image code=\"{100:D8}\" locale=\"\" {Always} bgLoading=\"\" playOneTime=\"0\" movieFileName=\"Common/Leave.usm\" />");
        Assert.That(t.HasMovie(100, 100), Is.True);
        Assert.That(t.PickForMove(300, 100, new Random(1), serverMove: true), Is.Null, "the world is still the map left");
        Assert.That(t.PickForMove(300, 100, new Random(1)), Is.EqualTo("loadingimage/forest_01.dds"),
            "a field move: the world's field id is the target already (worldservice_1.cpp:3316)");
    }

    /// <summary>HasSceneVideo at a field move (GetMovieFile(target, map left)): the movie the target's entry will play keeps the field on
    /// screen until it starts, only when the row has one for the map left, and a playOneTime row only while the target is not visited.</summary>
    [Test]
    public void AFieldMoveIntoATransitionMovieKeepsTheScreenshot()
    {
        var t = Table(Row(100, "Town_01"), Row(300, "Forest_01"), Row(400, "Cave_01"), MovieRow(300, "100:Common/Gate.usm"), MovieRow(400, "Common/Once.usm", once: 1));
        Assert.That(t.PickForMove(300, 100, new Random(1)), Is.Null);
        Assert.That(t.PickForMove(300, 100, new Random(1), serverMove: true), Is.EqualTo("loadingimage/forest_01.dds"));
        Assert.That(t.PickForMove(300, 200, new Random(1)), Is.EqualTo("loadingimage/forest_01.dds"), "no movie from there");
        Assert.That(t.PickForMove(400, 100, new Random(1), visited: _ => false), Is.Null);
        Assert.That(t.PickForMove(400, 100, new Random(1), visited: id => id == 400), Is.EqualTo("loadingimage/cave_01.dds"));
    }

    [Test]
    public void ExpiredOwnRowsDoNotCount()
    {
        var old = $"<image code=\"{300:D8}\" locale=\"\" startTime=\"2001-1-1-0-0-0\" endTime=\"2001-2-1-0-0-0\" bgLoading=\"Event_01\" />";
        var t = Table(Row(100, "Town_01"), Row(300, "Town_01"), old);
        Assert.That(t.PickForMove(300, 100, new Random(1)), Is.Null);
    }

    static string MovieRow(int code, string files, int once = 0) =>
        $"<image code=\"{code:D8}\" locale=\"\" {Always} bgLoading=\"\" playOneTime=\"{once}\" movieFileName=\"{files}\" />";

    [Test]
    public void TheMovieIsTheRowOfTheMapLeftElseTheRowsFirst()
    {
        // GetMovieFile(field, index): the file of that index, else index 0's, else none (loadingimagetable.cpp:265-281)
        var t = Table(MovieRow(2000146, "3000014:Common/shadow_to_normal.usm"), MovieRow(52000001, "Common/Opening.usm"),
            MovieRow(2000189, "2000158:Common/Down.usm,2000226:Common/Other.usm"));
        Assert.That(t.MovieFile(2000146, 3000014), Is.EqualTo("Common/shadow_to_normal.usm"));
        Assert.That(t.MovieFile(2000146, 2000062), Is.Empty, "another map left, and the row has no index 0");
        Assert.That(t.MovieFile(52000001, 2000062), Is.EqualTo("Common/Opening.usm"), "index 0 plays from wherever");
        Assert.That(t.MovieFile(2000189, 2000226), Is.EqualTo("Common/Other.usm"));
        Assert.That(t.MovieFile(3000014, 2000146), Is.Empty, "no row");
        Assert.That(t.Movies().Count(), Is.EqualTo(4));
    }

    [Test]
    public void APlayOneTimeMovieStopsOnceTheFieldIsVisited()
    {
        var t = Table(MovieRow(52000001, "Common/Opening.usm", once: 1), MovieRow(2000146, "3000014:Common/a.usm"));
        var visited = new HashSet<int>();
        Assert.That(t.MovieFile(52000001, 0, visited.Contains), Is.EqualTo("Common/Opening.usm"));
        visited.Add(52000001);
        Assert.That(t.MovieFile(52000001, 0, visited.Contains), Is.Empty);
        visited.Add(2000146);
        Assert.That(t.MovieFile(2000146, 3000014, visited.Contains), Is.EqualTo("Common/a.usm"), "a row without playOneTime plays every time");
    }

    [Test]
    public void AWaitingTalkSceneGivesTheScreenshot()
    {
        // HasSceneVideo: m_strScenePath not empty (uicutscenemovie.cpp:186-193), whatever the table holds
        var t = Table(Row(100, "Town_01"), Row(300, "Forest_01"));
        Assert.That(t.PickForMove(300, 100, new Random(1)), Is.Not.Null);
        Assert.That(t.PickForMove(300, 100, new Random(1), pendingScene: true), Is.Null);
    }

    [Test]
    public void AVisitedOneTimeMovieOfTheMapLeftNoLongerHidesThePicture()
    {
        var t = Table(Row(300, "Forest_01"), MovieRow(100, "Common/Leave.usm", once: 1));
        Assert.That(t.PickForMove(300, 100, new Random(1), visited: _ => false, serverMove: true), Is.Null);
        Assert.That(t.PickForMove(300, 100, new Random(1), visited: id => id == 100, serverMove: true), Is.EqualTo("loadingimage/forest_01.dds"));
    }

    /// <summary>The period rows are held against the time the caller gives (CMsTime now(GetServerTime()), the server's time in
    /// the server's zone, loadingimagetable.cpp:115-131), not the PC's clock: a one-day event picture shows on its day only.</summary>
    [Test]
    public void PeriodRowsUseTheGivenTime()
    {
        var day = $"<image code=\"{300:D8}\" locale=\"\" startTime=\"2026-12-8-0-0-0\" endTime=\"2026-12-9-0-0-0\" bgLoading=\"Event_01\" />";
        var t = Table(Row(100, "Town_01"), day);
        Assert.That(t.PickForMove(300, 100, new Random(1), at: new DateTime(2026, 12, 8, 5, 4, 5)), Is.EqualTo("loadingimage/event_01.dds"));
        Assert.That(t.PickForMove(300, 100, new Random(1), at: new DateTime(2026, 12, 7, 14, 4, 5)), Is.Null);
        Assert.That(t.Pick(300, new Random(1), new DateTime(2026, 12, 8, 23, 0, 0)), Is.EqualTo("loadingimage/event_01.dds"));
        // IsInPeriod: now > end ends it, in whole seconds, so the end second still shows it
        Assert.That(t.Pick(300, new Random(1), new DateTime(2026, 12, 9, 0, 0, 0)), Is.EqualTo("loadingimage/event_01.dds"));
        Assert.That(t.Pick(300, new Random(1), new DateTime(2026, 12, 9, 0, 0, 0, 900)), Is.EqualTo("loadingimage/event_01.dds"));
        Assert.That(t.Pick(300, new Random(1), new DateTime(2026, 12, 9, 0, 0, 1)), Is.Null);
    }
}

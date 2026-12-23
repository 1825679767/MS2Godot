using System.Xml.Linq;
using Ms2.Formats.World;
using Ms2.Ui.WorldMap;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// DAT_143ab3058 as its readers see it (VisitedFieldList): the fields entered are folded in, each one's parent then the field, when
/// its world map tile is loaded (WorldService::FUN_141bd7bf0 / FUN_141bd7c60, worldservice_1.cpp:8161-8194), before any read; the
/// field enter's movie leaves its own entry out (it joins after PlayCurrentCutScene, :6942-6943), the loading screen of a later
/// move does not.
/// </summary>
public class VisitedFieldListTests
{
    static readonly Func<int, int?> Parent = id => id == 2000062 ? 2000001 : null;
    static readonly Func<int, bool> Tile = id => id is 2000001 or 2000062 or 100;

    [Test]
    public void TheEnteredFieldsFoldInWithTheirParentsWhenTheirTileIsLoaded()
    {
        var visited = new HashSet<int> { 7 };
        var loaded = new List<int> { 2000062, 63000001 };
        Assert.That(VisitedFieldList.Contains(2000001, visited, loaded, Parent, Tile), Is.True, "the parent of an entered field");
        Assert.That(visited, Is.EquivalentTo(new[] { 7, 2000001, 2000062 }), "63000001 has no loaded tile");
        Assert.That(loaded, Is.Empty);
    }

    [Test]
    public void ThisEntrysOwnFieldStaysOutUntilAfterItsMovie()
    {
        var visited = new HashSet<int>();
        var loaded = new List<int> { 2000062, 100 };
        Assert.That(VisitedFieldList.Contains(100, visited, loaded, Parent, Tile, exceptField: 100), Is.False);
        Assert.That(visited, Is.EquivalentTo(new[] { 2000001, 2000062 }), "the earlier entry is in");
        Assert.That(loaded, Is.EqualTo(new[] { 100 }), "the own entry waits in the list");
        Assert.That(VisitedFieldList.Contains(100, visited, loaded, Parent, Tile), Is.True, "after the entry it counts");
        Assert.That(loaded, Is.Empty);
    }

    [Test]
    public void TheLoadingScreenOfTheNextMoveSeesTheFieldLeftAsVisited()
    {
        // HasSceneVideo at a move from 100 to another server (uiloadingprogress.cpp:129-130, GetMovieFile(100, 100)): 100's playOneTime movie is
        // gone once 100 is visited, which it is since its entry (FUN_141bd7bf0), so the target's picture shows. The bare set
        // (the old lookup) has not folded the entry in yet and kept the screenshot.
        var t = new LoadingImageTable(XDocument.Parse("<ms2>"
            + "<image code=\"00000300\" locale=\"\" startTime=\"0-0-0-0-0-0\" endTime=\"0-0-0-0-0-0\" bgLoading=\"Forest_01\" />"
            + "<image code=\"00000100\" locale=\"\" startTime=\"0-0-0-0-0-0\" endTime=\"0-0-0-0-0-0\" bgLoading=\"\" playOneTime=\"1\" movieFileName=\"Common/Leave.usm\" />"
            + "</ms2>"));
        var visited = new HashSet<int>();
        var loaded = new List<int> { 100 };
        Func<int, bool> lookup = id => VisitedFieldList.Contains(id, visited, loaded, Parent, Tile);
        Assert.That(t.PickForMove(300, 100, new Random(1), visited: lookup, serverMove: true), Is.EqualTo("loadingimage/forest_01.dds"));
    }
}

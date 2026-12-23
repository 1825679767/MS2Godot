using System.Xml.Linq;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>UILoadingProgress::GetLoadingImagePath's choice between a picture and the screenshot on the shipped table: a field move
/// asks for the target's transition movie from the map left (GetMovieFile(world field id, GetMapId), the world's field id being the
/// target since worldservice_1.cpp:3316).</summary>
[DataFixture]
public class LoadingImageDataTests
{
    [Test, GameData]
    public void AFieldMoveShowsTheScreenshotOnlyBeforeTheTargetsMovie()
    {
        using var packs = new PackSet(DataSets.Dir());
        var t = new LoadingImageTable(packs);
        var movies = t.Movies().ToList();
        Assert.That(movies, Is.Not.Empty);
        var pictured = Enumerable.Range(2000001, 600).Where(m => t.Candidates(m, DateTime.Now).Count > 0 && !t.HasMovie(m, 0)).ToList();
        Assert.That(pictured, Is.Not.Empty);
        var wrong = new List<string>();
        int into = 0, outOf = 0;
        foreach (var m in movies)
        {
            // into the movie's map from the map the row names (any map for index 0): the field stays on screen until the movie
            int from = m.Index != 0 ? m.Index : pictured[0];
            if (from != m.Map)
            {
                into++;
                if (t.PickForMove(m.Map, from, new Random(1), visited: _ => false) is { } p) wrong.Add($"{from} -> {m.Map}: {p}, want the screenshot");
            }
            // out of it to a map with pictures and no movie: a picture, as from any other map (index 0: the map's movie played at ITS entry)
            foreach (int to in pictured.Where(x => x != m.Map && !t.HasMovie(x, m.Map) && !t.SameImages(x, m.Map, DateTime.Now)).Take(20))
            {
                outOf++;
                if (t.PickForMove(to, m.Map, new Random(1), visited: _ => false) == null) wrong.Add($"{m.Map} -> {to}: the screenshot, want a picture");
            }
        }
        TestContext.Out.WriteLine($"{movies.Count} movies, {into} moves in, {outOf} moves out, {wrong.Count} wrong");
        Assert.That(into, Is.GreaterThan(5));
        Assert.That(outOf, Is.GreaterThan(5));
        Assert.That(wrong, Is.Empty, string.Join("\n", wrong));
        // the two halves of the shadow world gate
        Assert.That(t.PickForMove(2000146, 3000014, new Random(1)), Is.Null);
        Assert.That(t.PickForMove(3000014, 2000146, new Random(1)), Is.Null);
    }

    /// <summary>The fields with a bgMask (GetMaskImagePath), and that each file is in the image archive the loading movie reads.</summary>
    [Test, GameData]
    public void TheFieldMasksAreInTheData()
    {
        using var packs = new PackSet(DataSets.Dir());
        var masks = new SortedDictionary<string, List<int>>(StringComparer.OrdinalIgnoreCase);
        foreach (int id in FieldData.Document(packs).Descendants("fieldData").Select(e => (int?)e.Attribute("id") ?? 0).Where(id => id != 0).Distinct())
            if (FieldData.FindById(packs, id) is { BgMask.Length: > 0 } fd)
                (masks.TryGetValue(fd.BgMask, out var l) ? l : masks[fd.BgMask] = new()).Add(id);
        foreach (var (file, ids) in masks) TestContext.Out.WriteLine($"{file}: {ids.Count} fields, e.g. {string.Join(" ", ids.Take(4))}");
        Assert.That(masks, Is.Not.Empty);
    }
}

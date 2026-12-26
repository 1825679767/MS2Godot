using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Video;
using NUnit.Framework;

namespace Ms2.Video.Tests;

/// <summary>
/// Every field-enter movie of table/loadingimage.xml (UICutSceneMovie::PlayDefaultScene, CLoadingImageTable::GetMovieFile) in each data
/// set: the rows the field enter can play, the map pairs the portals between them give (the map entered, the map left), and each file
/// found in the movie archives and decoding, as the player (VideoPlayerNode.Load) looks it up by its base name.
/// </summary>
[DataFixture]
public class LoadingImageMovieSweepTests
{
    static UsmVideo Open(PackSet packs, string path)
    {
        var (archive, entry) = MovieFiles.Find(packs, path);
        return entry == null ? null : UsmVideo.Open(packs.Read(archive, entry));
    }

    /// <summary>The expectations follow the data read (its region folder), not the fixture's variable: a GMS2 run points both at GMS2.</summary>
    [Test]
    [GameData]
    public void EveryFieldEnterMovieResolvesAndDecodes()
    {
        var data = DataSets.Dir();
        string variable = DataSets.Var;
        using var packs = new PackSet(data);
        string region = TablePath.Region(e => packs.Exists("Xml", e));
        const int rows = 18;
        var (startMapMovie, startMapOnce) = region != "na" ? ("Common/Common_Opening.usm", false) : ("Common/MS2IntroStory.usm", true);
        var table = new LoadingImageTable(packs, Ms2.Ui.LobbyFeatures.LocaleOf(packs));
        var movies = table.Movies().ToList();
        foreach (var m in movies) TestContext.Out.WriteLine($"{variable}: {m.Map} from {m.Index}: {m.File}{(m.OneTime ? " (once)" : "")}");
        Assert.That(movies, Has.Count.EqualTo(rows));

        // the portal pairs (both ways through the gate and the elevators, the prison's exit): the map left is the row's index
        Assert.That(table.MovieFile(2000146, 3000014), Does.EndWith("shadow_to_normal.usm").IgnoreCase);
        Assert.That(table.MovieFile(3000014, 2000146), Does.EndWith("normal_to_shadow.usm").IgnoreCase);
        Assert.That(table.MovieFile(2000158, 2000189), Does.EndWith("GoldusElevatorUP.usm").IgnoreCase);
        Assert.That(table.MovieFile(2000189, 2000158), Does.EndWith("GoldusElevatorDOWN.usm").IgnoreCase);
        Assert.That(table.MovieFile(2000062, 2000124), Does.EndWith("prison_to_Lith.usm").IgnoreCase);
        Assert.That(table.MovieFile(2000146, 2000062), Is.Empty, "the gate from another map plays nothing");
        // the start map's row is index 0: it plays from wherever, once only where the row says so
        Assert.That(table.MovieFile(52000001, 0), Is.EqualTo(startMapMovie));
        Assert.That(movies.Single(m => m.Map == 52000001).OneTime, Is.EqualTo(startMapOnce));
        Assert.That(table.MovieFile(52000001, 0, id => id == 52000001), startMapOnce ? Is.Empty : Is.EqualTo(startMapMovie));

        if (MovieFiles.ArchivesOf(data).Length == 0) Assert.Ignore($"{variable} has no movie archives");
        var bad = new List<string>();
        foreach (var file in movies.Select(m => m.File).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            UsmVideo v;
            try { v = Open(packs, file); } catch (Exception e) { bad.Add($"{file}: {e.GetType().Name} {e.Message}"); continue; }
            if (v == null) { bad.Add($"{file}: not in the movie archives"); continue; }
            var f = v.Next();
            if (v.Width <= 0 || f == null) bad.Add($"{file}: {v.Width}x{v.Height}, no frame");
        }
        Assert.That(bad, Is.Empty, string.Join("\n", bad));
    }
}

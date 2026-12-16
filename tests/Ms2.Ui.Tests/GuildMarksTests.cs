using Ms2.Ui;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The guild mark paths and downloads (FUN_141029590, GetGuildMarkPath, CUgcManager::DownloadGuildMark,
/// CUgcDownloadGuildMark).</summary>
public class GuildMarksTests
{
    const string Key = "ugc/x/1234/5678/abc.png";

    static (GuildMarks m, List<(string key, string url, string file)> asked, List<(long, string)> ready) New(HashSet<string> files)
    {
        var m = new GuildMarks { NoGuild = "no-guild.png", Host = "http://web", Exists = files.Contains };
        var asked = new List<(string, string, string)>();
        var ready = new List<(long, string)>();
        m.DownloadRequested += (k, u, f) => asked.Add((k, u, f));
        m.Ready += (id, k) => ready.Add((id, k));
        return (m, asked, ready);
    }

    /// <summary>FUN_141029590: no key gives the default, else the no-guild image, and downloads nothing; a key whose file is in the
    /// folder gives "./Custom/Download/Guild/" + FUN_141027490's name.</summary>
    [Test]
    public void AMarkInTheFolderGivesItsPathAndNoKeyTheDefault()
    {
        var files = new HashSet<string>();
        var (m, asked, _) = New(files);
        Assert.That((m.Path(5, "", "battle.png"), m.Path(5, "", "")), Is.EqualTo(("battle.png", "no-guild.png")));
        Assert.That(asked, Is.Empty);
        files.Add("x1234_5678_abc.png");
        Assert.That(m.Path(5, Key, "battle.png"), Is.EqualTo("./Custom/Download/Guild/x1234_5678_abc.png"));
        Assert.That(asked, Is.Empty, "the file is there: no download");
    }

    /// <summary>A missing file starts one download of "{host}/{key}" (GetCacheKey) and shows the default meanwhile; a second guild asking
    /// for the same key is added to it (AddProxy); success raises Ready for each guild, after which the path is the file's. A failed
    /// download raises nothing and can be asked for again; a key that is not five parts downloads nothing.</summary>
    [Test]
    public void AMissingMarkIsDownloadedOnceAndEveryGuildThatAskedIsTold()
    {
        var files = new HashSet<string>();
        var (m, asked, ready) = New(files);
        Assert.That(m.Path(5, Key, "battle.png"), Is.EqualTo("battle.png"));
        Assert.That(m.Path(6, Key, ""), Is.EqualTo("no-guild.png"));
        m.Path(5, Key, "");
        Assert.That(asked, Is.EqualTo(new[] { (Key, "http://web/" + Key, "x1234_5678_abc.png") }));
        files.Add("x1234_5678_abc.png");
        m.Downloaded(Key, true);
        Assert.That(ready, Is.EqualTo(new[] { (5L, Key), (6L, Key) }));
        Assert.That(m.Path(5, Key, ""), Is.EqualTo(GuildMarks.MarkPath(Key)));

        files.Clear(); ready.Clear(); asked.Clear();
        m.Path(5, Key, "");
        int v = m.Version;
        m.Downloaded(Key, false);
        Assert.That(ready, Is.Empty, "failed: no Ready");
        Assert.That(m.Version, Is.EqualTo(v), "failed: the answer stays, so Version does");
        m.Path(5, Key, "");
        Assert.That(asked.Count, Is.EqualTo(2), "asked again after the failure");
        m.Path(5, "bad", "");
        Assert.That(asked.Count, Is.EqualTo(2), "no file name: nothing to download");
    }

    /// <summary>The movies' mark paths map back to the file name; profile and poster paths do not.</summary>
    [Test]
    public void TheMarkPathsMapBackToTheirFile()
    {
        Assert.That(GuildMarks.FileOfPath("./Custom/Download/Guild/a_b_c.png"), Is.EqualTo("a_b_c.png"));
        Assert.That(GuildMarks.FileOfPath(".\\Custom\\Download\\Guild\\a_b_c.png"), Is.EqualTo("a_b_c.png"));
        Assert.That(GuildMarks.FileOfPath("./Custom/Download/Guild/Poster/a.png"), Is.Null);
        Assert.That(GuildMarks.FileOfPath("./Custom/Download/Profile/a.png"), Is.Null);
        Assert.That(GuildMarks.FileOfPath(""), Is.Null);
    }
}

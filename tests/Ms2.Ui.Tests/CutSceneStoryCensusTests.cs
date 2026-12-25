using System.Text.RegularExpressions;
using Ms2.Formats.Pack;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The story movies of a data set, whole list. Their names are data (the trigger scripts' PlaySceneMovie file names), not literals in
/// the client's code, so a search of the code for them finds nothing. Every story swf the Gfx archive ships (the cut_* family and
/// the other story movies) is played by a trigger through the cut scene pane (UICutSceneMovie::PlaySwf @0x141910110), which
/// <see cref="CutSceneMovieSwfTests.EveryTriggerSwfMovieLoadsAndReachesItsEnd"/> loads to its last frame; every usm a trigger plays
/// is in the movie archives (UICutSceneMovie::PlayUsm @0x14190ffc0 reads CommonPath.movie plus the name).
/// </summary>
[DataFixture]
public class CutSceneStoryCensusTests
{
    /// <summary>The Gfx names of the story movies: the swf a trigger plays beside the UI movies (ui*) and the job change / skill
    /// preview ones. The cut_* swfs, the intro and history movies, the epic cut scenes of the Kritias story and the dream and vision
    /// ones.</summary>
    static readonly Regex StoryName = new(@"^(cut_|nutaman_intro|katvanintromovie|lumieragonhistory|kritias_epiccutscene|memoryofdragon|prophecyoffall|the_empress_of_a_dungeon|destinyofmika|aftermath_madria|awaken)[^/]*\.gfx$", RegexOptions.IgnoreCase);

    static string Leaf(string name) => name[(name.LastIndexOf('/') + 1)..];

    [Test]
    [GameData]
    public void EveryStorySwfOfTheDataIsPlayedByATrigger()
    {
        var packs = new PackSet(DataSets.Dir());
        var played = new HashSet<string>(CutSceneMovieSwfTests.SwfPaths(packs).Select(p => Path.ChangeExtension(Path.GetFileName(p), ".gfx")), StringComparer.OrdinalIgnoreCase);
        var story = packs.List("Resource/Gfx").Where(n => n.EndsWith(".gfx", StringComparison.OrdinalIgnoreCase) && StoryName.IsMatch(Leaf(n))).ToList();
        Assert.That(story.Count, Is.GreaterThan(10), "the cut_* family and the other story movies are in the archive");
        Assert.That(story.Count(n => Leaf(n).StartsWith("cut_", StringComparison.OrdinalIgnoreCase)), Is.EqualTo(5), "cut_BeyondLink_CCTV, Blackstar_Crash, Farewell_Vision, Remember_Vision, Vivid_Dream");
        var orphans = story.Where(n => !played.Contains(Leaf(n))).ToList();
        TestContext.Out.WriteLine($"{story.Count} story swfs: {string.Join(", ", story.Select(Leaf))}");
        Assert.That(orphans, Is.Empty, "a story movie no trigger plays");
    }

    static readonly Regex Usm = new(@"<action\s+name=""PlaySceneMovie""[^>]*?fileName=[""'](?<f>[^""']*\.usm)[""']", RegexOptions.IgnoreCase);

    [Test]
    [GameData]
    public void EveryUsmATriggerPlaysIsInTheMovieArchives()
    {
        var packs = new PackSet(DataSets.Dir());
        var wanted = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var n in packs.List("Xml").Where(n => n.StartsWith("trigger/", StringComparison.OrdinalIgnoreCase) && n.EndsWith(".xml")))
        {
            var text = System.Text.Encoding.UTF8.GetString(packs.Read("Xml", n));
            if (!text.Contains(".usm", StringComparison.OrdinalIgnoreCase)) continue;
            foreach (Match m in Usm.Matches(text)) wanted.Add(m.Groups["f"].Value);
        }
        Assert.That(wanted, Is.Not.Empty);
        var missing = wanted.Where(w => MovieFiles.Find(packs, Path.GetFileName(w)).Entry == null).ToList();
        TestContext.Out.WriteLine($"{wanted.Count} usm movies played by triggers, missing: {string.Join(", ", missing)}");
        Assert.That(missing, Is.Empty, "the client's player would find no file");
    }
}

using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Video.Usm;
using NUnit.Framework;

namespace Ms2.Video.Tests;

/// <summary>Every movie of the movie archives, read through the shared demux: which carry a subtitle stream, and whether each cue is one
/// the cut scene pane can show (channel 0, the channel the player selects; an end after its start; a key the Flash translator knows,
/// NiGFxLocalizeManager::LoadStringTables @0x1422eb940 loading usmSubtitleText.xml). One known gap: the GMS2 data plays
/// KiliansTruth.usm (trigger 52000199, PlaySceneMovie) but its string tables have no KiliansTruth_caption keys, so the client
/// shows each cue's raw key over the movie (FontTranslator::Translate @0x1422f9d10 sets no result for a key it lacks). Ours differs on
/// purpose: a cue without a caption shows nothing (CutSceneMovieController.Subtitle).</summary>
[DataFixture]
public class UsmSubtitleListTests
{
    static readonly string[] Both = { "customize_intro.usm", "kilianstruth.usm", "lapenta_frontier.usm" };
    static readonly string[] KmsOnly = { "skyfortress_intro.usm" };
    static readonly string[] Gms2Only =
    {
        "na/common_opening.usm", "na/jobintro_assassin.usm", "na/jobintro_berserker.usm", "na/jobintro_heavygunner.usm", "na/jobintro_knight.usm",
        "na/jobintro_priest.usm", "na/jobintro_ranger.usm", "na/jobintro_thief.usm", "na/jobintro_wizard.usm", "na/runeblader_intro.usm",
        "na/skyfortress_intro.usm",
    };

    static readonly string[] Chinese =      // one archive for all movies, so the names have the folder
    {
        "common/cn/common_opening.usm", "common/cn/jobintro_assassin.usm", "common/cn/jobintro_berserker.usm", "common/cn/jobintro_heavygunner.usm",
        "common/cn/jobintro_knight.usm", "common/cn/jobintro_priest.usm", "common/cn/jobintro_ranger.usm", "common/cn/jobintro_thief.usm",
        "common/cn/jobintro_wizard.usm", "common/cn/kilianstruth.usm", "common/cn/skyfortress_intro.usm", "common/lapenta_frontier.usm",
    };

    [Test]
    [GameData]
    public void EveryMovieSubtitleIsOnTheShownChannelAndTranslates()
    {
        var data = DataSets.Dir();
        if (MovieFiles.ArchivesOf(data).Length == 0) Assert.Ignore($"{DataSets.Var}: no movie archives");
        using var packs = new PackSet(data);
        string region = TablePath.Region(e => packs.Exists("Xml", e));
        bool kms = region == "kr", cn = region == "cn";
        var table = GameStrings.FlashTable(packs, kms ? "kr" : cn ? "cn" : "en", Ms2.Ui.LobbyFeatures.LocaleOf(packs));
        var withCues = new List<string>();
        var bad = new List<string>();
        var untranslated = new SortedSet<string>(StringComparer.Ordinal);
        int movies = 0, cues = 0;
        foreach (var archive in MovieFiles.ArchivesOf(data))
        foreach (var name in packs.List(archive).Where(n => n.EndsWith(".usm", StringComparison.OrdinalIgnoreCase)).OrderBy(n => n, StringComparer.Ordinal))
        {
            movies++;
            var usm = UsmFile.Read(packs.Read(archive, name));
            if (usm.Subtitles.Count == 0) continue;
            withCues.Add(name.ToLowerInvariant());
            foreach (var c in usm.Subtitles)
            {
                cues++;
                if (c.Channel != 0 || !(c.End > c.Start)) bad.Add($"{name}: {c}");
                if (!table.ContainsKey(c.Text)) untranslated.Add(name.ToLowerInvariant());
            }
            TestContext.Out.WriteLine($"{name}: {usm.Subtitles.Count} cues");
        }
        TestContext.Out.WriteLine($"{DataSets.Var}: {movies} movies, {withCues.Count} with subtitles, {cues} cues, {bad.Count} bad, untranslated in [{string.Join(", ", untranslated)}]");
        Assert.That(withCues, Is.SupersetOf(cn ? Chinese : Both.Concat(kms ? KmsOnly : Gms2Only)));
        Assert.That(bad, Is.Empty);
        // a key the tables lack shows nothing (CutSceneMovieController.Subtitle): these movies play without those lines
        Assert.That(untranslated, Is.EqualTo(region != "na" ? Array.Empty<string>() : new[] { "kilianstruth.usm" }), "movies with a cue key the string tables lack (shown without those lines)");
    }
}

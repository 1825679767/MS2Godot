using System.Text;
using System.Text.RegularExpressions;
using Ms2.Formats.Pack;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The movie popups the field triggers raise (Trigger 0x13 kind 1, OnSidePopupTalk @0x1418629b0: the action
/// SideNpcTalk type="movie" usm="...") play a .usm of the movie archives and end on that video's NetStream.Play.Stop
/// (duration 0): a name no archive holds would keep the popup, and the minimap and quest guide it hides
/// (SetMinimapAndQuestGuideVisible @0x140e886f0), on screen for good.
/// </summary>
[DataFixture]
public class SidePopupMovieDataTests
{
    static readonly Regex Action = new("<action\\b[^<>]*>", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    static readonly Regex Attr = new("\\b(name|type|usm)\\s*=\\s*\"([^\"]*)\"", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    static bool Held(PackSet packs, string movie) => MovieFiles.Find(packs, movie).Entry != null;

    [Test]
    [GameData]
    public void EveryMovieSideNpcTalkOfTheTriggersNamesAMovieTheArchivesHold()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var found = new List<(string File, string Usm)>();
        foreach (var e in packs.List("Xml"))
        {
            if (!e.StartsWith("trigger/", StringComparison.OrdinalIgnoreCase) || !e.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)) continue;
            var text = Encoding.UTF8.GetString(packs.Read("Xml", e));
            foreach (Match m in Action.Matches(text))
            {
                var a = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (Match kv in Attr.Matches(m.Value)) a[kv.Groups[1].Value] = kv.Groups[2].Value;
                if (a.GetValueOrDefault("name") == "SideNpcTalk" && string.Equals(a.GetValueOrDefault("type"), "movie", StringComparison.OrdinalIgnoreCase))
                    found.Add((e, a.GetValueOrDefault("usm") ?? ""));
            }
        }
        TestContext.Out.WriteLine($"movie side popups in the triggers: {found.Count}, {found.Select(f => f.Usm).Distinct().Count()} movies");
        Assert.That(found, Is.Not.Empty, "the data's triggers raise movie popups");
        var missing = found.Where(f => !Held(packs, f.Usm)).Select(f => $"{f.File}: '{f.Usm}'").ToList();
        Assert.That(missing, Is.Empty, "movie popups without a movie");
    }
}

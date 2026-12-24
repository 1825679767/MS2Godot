using System.Text.RegularExpressions;
using Ms2.Avm2;
using Ms2.Formats.World;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The words the minimap can write: a field's name is plain text in every language of the data, so its title and its portals' labels
/// are; a quest's label at the guide arrow (UIMinimapDialog::GetQuestGuideText, uiminimapentity.cpp:2533, the common texts of
/// FUN_140763210) is html with one picture, and the minimap's movie has that picture.
/// </summary>
[NonParallelizable]
[DataFixture]
public partial class MinimapSignTextsTests
{
    [GeneratedRegex("<img[^>]*src='([^']+)'", RegexOptions.IgnoreCase)]
    private static partial Regex Img();

    static readonly string[] Signs =
    {
        "completable_epic", "completable_event", "completable_world", "completable_repeat",
        "ablenow_epic", "ablenow_event", "ablenow_world", "ablenow_repeat", "progress", "ableupper",
    };

    [Test, GameData]
    public void NoFieldNameHasAPicture()
    {
        var packs = TestData.Packs(DataSets.Dir());
        int names = 0;
        foreach (string language in new[] { "en", "kr" })
            foreach (var (id, name) in new GameStrings(packs, language).Shared("mapname"))
            {
                names++;
                Assert.That(name ?? "", Does.Not.Match("(?i)<img|<font|<br"), $"{language} {id}");
            }
        TestContext.Out.WriteLine($"{names} field names");
        Assert.That(names, Is.GreaterThan(1000));
    }

    [Test, GameData]
    public void EveryQuestSignIsOnePictureTheMovieHas()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var (_, player) = TestData.Movies(packs).Open(new MinimapController().Movie, r => r.Budget = 200_000_000);
        player.RT.Budget = 0;   // the look-ups below are outside a guard
        var tables = GameTables.Shared(packs, "en");
        foreach (string sign in Signs)
        {
            string text = tables.Common("s_minimap_icon_quest_" + sign);
            var found = Img().Matches(text ?? "");
            Assert.That(found, Has.Count.EqualTo(1), $"{sign}: {text}");
            string picture = found[0].Groups[1].Value;
            Assert.That(Rt.IsUndef(player.RT.GetGlobal(picture)), Is.False, $"{sign}: no {picture} in the movie");
            TestContext.Out.WriteLine($"{sign}: {picture}");
        }
    }
}

using Ms2.Formats.Pack;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>The Chinese files hold string/cn alone: every reader that asks for another language gets that folder there, and the language it
/// asked for everywhere else.</summary>
[DataFixture]
public class GameStringsFolderTests
{
    [Test]
    [GameData]
    public void OnlyTheChineseFilesAnswerWithTheirOwnFolder()
    {
        using var packs = new PackSet(DataSets.Dir());
        bool cn = DataSets.Name == "cms2";
        foreach (string asked in new[] { "en", "kr", "de" })
        {
            Assert.That(GameStrings.Folder(packs, asked), Is.EqualTo(cn ? "cn" : asked));
            Assert.That(GameStrings.WithOwnFolder(packs, [asked]), Is.EqualTo(cn ? new[] { "cn", asked } : new[] { asked }));
            Assert.That(new GameStrings(packs, asked).Languages[0], Is.EqualTo(cn ? "cn" : asked));
        }
        if (cn) Assert.That(GameStrings.WithOwnFolder(packs, ["cn"]), Is.EqualTo(new[] { "cn" }), "not twice");
    }

    [Test]
    public void WithoutFilesTheLanguageStays()
    {
        Assert.That(GameStrings.Folder(null, "en"), Is.EqualTo("en"));
        Assert.That(GameStrings.WithOwnFolder(null, ["en", "kr"]), Is.EqualTo(new[] { "en", "kr" }));
    }
}

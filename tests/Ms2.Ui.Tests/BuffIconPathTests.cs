using Ms2.Formats.Pack;
using Ms2.Ui.ChatEmoticons;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The own buff bar's icons (UIProperty icon path, ASEffect::UpdateIcon aseffect.cpp:249-256 setIcon): every icon of a level that
/// shows is a file of the Resource/Image archive after the normalisation As3View.ResolveImage applies to the movie's
/// "img://icon:" + path url, on each data set.
/// </summary>
[DataFixture]
public class BuffIconPathTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static GameTables tables { get => tablesBySet.Value; set => tablesBySet.Value = value; }
    static readonly PerDataSet<GameTables> tablesBySet = new();

    static GameTables Tables()
    {
        if (packs == null)
        {
            packs = TestData.Packs(DataSets.Dir());
            tables = GameTables.Shared(packs, "en");
        }
        return tables;
    }

    [Test]
    public void TheUrlPathDropsThePrefixAndTheLeadingDots()
    {
        Assert.That(ChatEmoticonTable.ImageUrlPath("img://icon:./Data/Resource/Image/skill/a.png"), Is.EqualTo("Data/Resource/Image/skill/a.png"));
        Assert.That(ChatEmoticonTable.ImageUrlPath("img://icon:skill\\a.dds"), Is.EqualTo("skill/a.dds"));
        Assert.That(ChatEmoticonTable.ImageUrlPath("IMG://x:/a/b.png"), Is.EqualTo("a/b.png"));
        Assert.That(ChatEmoticonTable.ImageUrlPath("img://nocolon"), Is.EqualTo("nocolon"));
        Assert.That(ChatEmoticonTable.ImageUrlPath("./Custom/Thumbnail/t.png"), Is.EqualTo("Custom/Thumbnail/t.png"));
    }

    /// <summary>Archive entries with the file stem of <paramref name="icon"/> (any folder, any extension), for the report.</summary>
    static IEnumerable<string> Near(string icon)
    {
        var stem = Path.GetFileNameWithoutExtension(icon.Replace('\\', '/')).ToLowerInvariant();
        return packs.List("Resource/Image").Where(n => Path.GetFileNameWithoutExtension(n).Equals(stem, StringComparison.OrdinalIgnoreCase)).Take(5);
    }

    [Test]
    [GameData]
    public void EveryShowableBuffIconIsInTheImageArchive()
    {
        var t = Tables().Additional;
        var seen = new Dictionary<string, bool>();
        var missing = new SortedDictionary<string, List<uint>>(StringComparer.Ordinal);
        int levels = 0;
        var byName = new List<string>();
        foreach (var d in t.LoadAll().OrderBy(d => d.Id))
            foreach (var lv in d.Levels)
            {
                if (!ReferenceEquals(t.GetLevel(d.Id, lv.Level), lv) || !(lv.ShowIcon(true) || lv.ShowIcon(false))) continue;
                levels++;
                if (!seen.TryGetValue(lv.Icon, out bool found))
                {
                    // the chain of As3View.ResolveImage after the host's lookups: the url path, the archive entry, the file name fallback
                    var entry = ChatEmoticonTable.ResourceImageEntry(ChatEmoticonTable.ImageUrlPath("img://icon:" + lv.Icon));
                    found = packs.Exists("Resource/Image", entry);
                    if (!found && packs.FindByFileName("Resource/Image", Path.GetFileName(entry)) != null) { found = true; byName.Add(lv.Icon); }
                    seen[lv.Icon] = found;
                }
                if (!found)
                {
                    if (!missing.TryGetValue(lv.Icon, out var ids)) missing[lv.Icon] = ids = new();
                    if (!ids.Contains(d.Id)) ids.Add(d.Id);
                }
            }
        TestContext.WriteLine($"{DataSets.Name}: {levels} showable levels, {seen.Count} icons, {missing.Count} not in the archive, {byName.Count} found by file name only: {string.Join(", ", byName.Take(8))}" +
            string.Concat(missing.Select(m => $"\n  {m.Key}: ids {string.Join(",", m.Value)}; same stem: {string.Join(", ", Near(m.Key))}")));
        Assert.That(seen.Count, Is.GreaterThan(500), "the icons of the showable levels: the table read too few");
        // the data's own gaps: no file with these names (nor one with the stem under another folder or extension) is in the archive,
        // so the client's strip draws these buffs without an icon too; a new gap or a fixed one changes this list
        var gaps = new List<string>
        {
            "./Data/Resource/Image/Item/icon/20001184.png",        // 90001184
            "./Data/Resource/Image/Skill/icon/70000121.png",       // 70000121
            "./Data/Resource/Image/skill/icon/10600021_buff.png",  // 10600021
        };
        if (UiDataRows.IsNa(packs)) gaps.Add("./Data/Resource/Image/Skill/icon/destroyFirePlayerBody.png");   // 95000017, 95000019
        // two icons name a folder the file is not in; the loader's file name fallback (UiAssets.ImageFileUncached) finds them
        Assert.That(byName.Order(StringComparer.Ordinal), Is.EqualTo(new[]
        {
            "./Data/Resource/Image/skill/icon/10500131_buff.png", "./Data/Resource/Image/skill/icon/20000689.png",
        }), $"the {DataSets.Name} icons found by file name only changed: a data update? the output lists them");
        Assert.That(missing.Keys.Order(StringComparer.Ordinal), Is.EqualTo(gaps.Order(StringComparer.Ordinal)), $"the {DataSets.Name} icons not in the archive changed: a data update? the output lists each with its ids and same-stem files");
    }
}

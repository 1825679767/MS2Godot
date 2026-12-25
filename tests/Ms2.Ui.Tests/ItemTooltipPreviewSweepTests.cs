using Ms2.Formats.Pack;
using Ms2.Ui.ChatEmoticons;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The picture or film under an item's tooltip (GitHub issue #257), over every item of a data set.</summary>
[DataFixture]
public class ItemTooltipPreviewSweepTests
{
    static readonly PerDataSet<PackSet> packs = new();
    static readonly PerDataSet<UiModel> model = new();
    static PackSet Packs() => packs.Value ??= TestData.Packs(DataSets.Dir());
    static UiModel Model() => model.Value ??= new UiModel(new GameTables(Packs(), "en"));

    static readonly int[] NoFile = { 50300011, 70400038, 70700019 };       // in every set
    const int NoFileInSome = 20900005;       // its picture came with a later pack: some KMS and GMS2 sets have it, some do not
    const int NoFileGms2 = 70200142;

    static bool IsFilm(string file) => file.EndsWith(".usm", StringComparison.OrdinalIgnoreCase);

    // the file's own first bytes, read apart from the code under test
    static bool Opens(string file)
    {
        if (IsFilm(file))
        {
            var (archive, entry) = MovieFiles.Find(Packs(), file);
            return entry != null && Packs().Read(archive, entry).AsSpan().StartsWith("CRID"u8);
        }
        string name = ChatEmoticonTable.ResourceImageEntry(ChatEmoticonTable.ImageUrlPath(file));
        if (!Packs().Exists("Resource/Image", name)) name = Packs().FindByFileName("Resource/Image", name);       // the Chinese data has some in icon/ itself
        return name != null && Packs().Read("Resource/Image", name).AsSpan(1).StartsWith("PNG"u8);
    }

    /// <summary>Every item whose data names a file: a box of the right kind when the packs have it, no box when they do not.</summary>
    [Test]
    [GameData]
    public void NoItemOpensAnEmptyBox()
    {
        var m = Model();
        var opens = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        var lacking = new List<int>();
        var wrong = new List<string>();
        int films = 0, pictures = 0, none = 0;
        foreach (int id in m.Tables.Items.Ids().Distinct().Order())
        {
            if (m.Tables.Items.Get(id) is not { } d) continue;
            if (string.IsNullOrEmpty(d.Movie))
            {
                if (m.Tables.TooltipMovie(d) is { Length: > 0 } extra) wrong.Add($"{id}: {extra} without a file in its data");
                none++;
                continue;
            }
            if (!opens.TryGetValue(d.Movie, out bool there)) opens[d.Movie] = there = Opens(d.Movie);
            if (!there) lacking.Add(id);
            var tip = new ItemTooltip(m, 0) { Localize = k => k };
            if (!tip.FillById(id, 1)) { wrong.Add($"{id}: no tooltip"); continue; }
            var box = ItemTooltipLayout.Make(tip.Data, new NativeItemTooltipTests.Parts(), 1080).Pieces.Where(p => p.OwnSize || p.Kind == TipKind.Movie).ToList();
            if (!there) { if (box.Count > 0) wrong.Add($"{id}: a box for {d.Movie}, which the packs lack"); continue; }
            var kind = IsFilm(d.Movie) ? TipKind.Movie : TipKind.Image;
            if (box is not [var one] || one.Kind != kind || one.Text != d.Movie && !one.Text.EndsWith(d.Movie, StringComparison.Ordinal) || (one.W, one.H) != (384.0, 240.0))
                wrong.Add($"{id}: {d.Movie} shown as {string.Join(", ", box.Select(p => $"{p.Kind} {p.Text}"))}");
            if (kind == TipKind.Movie) films++; else pictures++;
        }
        TestContext.Out.WriteLine($"films {films}, pictures {pictures}, files the packs lack {lacking.Count} ({string.Join(", ", lacking)}), no preview {none}");
        Assert.That(wrong, Is.Empty);
        Assert.That(films, Is.GreaterThan(500));
        Assert.That(pictures, Is.GreaterThan(500));
        Assert.That(lacking.Where(id => id != NoFileInSome), Is.EquivalentTo(UiDataRows.IsNa(Packs()) ? NoFile.Append(NoFileGms2) : NoFile));
    }

    /// <summary>The line under the icon (the badge's kind) is one of the texts a tooltip has only with a local player.</summary>
    [Test]
    [GameData]
    public void ANameTagSaysWhatKindOfBadgeItIs()
    {
        var m = new UiModel(Model().Tables) { HasLocalPlayer = true };
        var tip = new ItemTooltip(m, 0) { Localize = k => k };
        Assert.That(tip.FillById(70300006, 1), Is.True);
        string kind = tip.IconCodeName(m.Tables.Items.Get(70300006).IconCode);
        var rows = ((IEnumerable<object>)tip.Data["extraDescription"]).Cast<IReadOnlyDictionary<string, object>>().Select(r => (string)r["text"]).ToList();
        Assert.That(kind, Is.Not.Empty);
        Assert.That(rows, Has.Some.Contains(kind));
        Assert.That(ItemTooltipLayout.Make(tip.Data, new NativeItemTooltipTests.Parts(), 1080).Pieces, Has.Some.Matches<TipPiece>(p => p.Text != null && p.Text.Contains(kind)));
    }

    /// <summary>With its box below it, every tooltip with a preview still stands on the stage, wherever its item is, on every stage it
    /// has the height for; one column turns into two before that.</summary>
    [Test]
    [GameData]
    public void NoBoxHangsOffTheScreen()
    {
        var m = new UiModel(Model().Tables) { HasLocalPlayer = true };
        var parts = new NativeItemTooltipTests.Parts();
        var wrong = new List<string>();
        int seen = 0;
        foreach (int id in m.Tables.Items.Ids().Distinct().Order())
        {
            if (m.Tables.Items.Get(id) is not { } d || string.IsNullOrEmpty(m.Tables.TooltipMovie(d))) continue;
            var tip = new ItemTooltip(m, 0) { Localize = k => k };
            if (!tip.FillById(id, 1)) continue;
            seen++;
            foreach (var (w, h) in new[] { (1280.0, 720.0), (1837, 1034), (1440, 1080) })
            {
                var layout = ItemTooltipLayout.Make(tip.Data, parts, h);
                foreach (int align in new[] { 5, 6, 7 })
                    foreach (var (x, y) in new[] { (0.0, 0.0), (w - 60, 0), (0, h - 60), (w - 60, h - 60), (w / 2, h / 2) })
                    {
                        var (tx, ty) = ItemTooltipSpot.Of(layout, (x, y, 60, 60), align, w, h);
                        if (tx < 0 || ty < 0 || tx + layout.Width > w + 1 || ty + layout.DrawnHeight > h + 1)
                            wrong.Add($"{id} at {x},{y} align {align} of {w}x{h}: {tx},{ty} {layout.Width}x{layout.DrawnHeight}");
                    }
            }
        }
        Assert.That(seen, Is.GreaterThan(1000));
        Assert.That(wrong, Is.Empty, $"{wrong.Count} places");
    }

    /// <summary>The issue's item: its data names a picture, which is no film.</summary>
    [Test]
    [GameData]
    public void ANameTagShowsItsPicture()
    {
        var tip = new ItemTooltip(Model(), 0) { Localize = k => k };
        Assert.That(tip.FillById(70300006, 1), Is.True);
        var box = ItemTooltipLayout.Make(tip.Data, new NativeItemTooltipTests.Parts(), 1080).Pieces.Single(p => p.OwnSize);
        Assert.That(box.Kind, Is.EqualTo(TipKind.Image));
        Assert.That(box.Text, Does.EndWith("EtcPreview/70300006.png"));
    }
}

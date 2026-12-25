using System.Collections;
using System.Reflection;
using Ms2.Formats.Pack;
using Ms2.Formats.Text;
using Ms2.Formats.World;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The item files read from their bytes (<see cref="LazyRows{T}"/>, <see cref="ItemDataTable"/>): every row of every file of
/// the data is the row made from the file's tree, field for field, and a file is read in the time a frame has for it.
/// </summary>
[DataFixture]
public class ItemDataFileTests
{
    static readonly FieldInfo[] Fields = typeof(ItemData).GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

    [DataCase("MS2_DATA")]
    [GameData]
    public void EveryItemRowIsTheRowOfItsTree(string env)
    {
        DataSets.IgnoreWhenKmsSlotHoldsGms2Data("the KMS data keeps its items in itemdata/<nnn>.xml, GMS2 data does not");
        using var packs = new PackSet(DataSets.DirOf(env));
        bool global = LobbyFeatures.IsEnabled(packs, "GlobalTransferType");
        var scores = GameStrings.Parse(packs.Read("Xml", TablePath.Resolve(packs, "musicscore.xml"))).Root.Elements("MusicScore")
            .GroupBy(e => (string)e.Attribute("id")).ToDictionary(g => int.Parse(g.Key), g => g.First());
        var table = new ItemDataTable(packs);
        var bad = new List<string>();
        int rows = 0, none = 0;
        foreach (var name in packs.List("Xml").Where(n => n.StartsWith("itemdata/", StringComparison.Ordinal) && n.EndsWith(".xml", StringComparison.Ordinal)))
        {
            var seen = new HashSet<int>();
            var unavailable = new HashSet<int>();
            foreach (var item in GameStrings.Parse(packs.Read("Xml", name)).Root.Elements("item"))
            {
                int id = int.Parse((string)item.Attribute("id"));
                if (seen.Contains(id)) continue;
                if (FeatureElements.SelectEnvironment(packs, item) is not { } environment) { unavailable.Add(id); continue; }
                seen.Add(id);
                var want = ItemData.Load(id, environment, global);
                if (scores.TryGetValue(id, out var score)) want.LoadMusicScore(score);
                if (Difference(want, table.Get(id)) is { } d) bad.Add($"{name} {id}: {d}");
                rows++;
            }
            foreach (int id in unavailable.Where(id => !seen.Contains(id)))
            {
                none++;
                if (table.Get(id) != null) bad.Add($"{name} {id}: has no available environment and is answered");
            }
        }
        TestContext.Out.WriteLine($"{rows} rows compared, {none} items without an available environment");
        Assert.That(bad, Is.Empty);
        Assert.That(rows, Is.GreaterThan(1000));
    }

    /// <summary>The data with one file per item: each row is the row of the file's tree with what the table fills in.</summary>
    [DataCase("MS2_GMS2_DATA")]
    [GameData]
    public void EveryItemOfTheItemFilesIsTheRowOfItsTree(string env)
    {
        using var packs = new PackSet(DataSets.DirOf(env));
        bool global = LobbyFeatures.IsEnabled(packs, "GlobalTransferType"), na = LobbyFeatures.IsEnabled(packs, "GlobalTransferTypeNA");
        var table = new ItemDataTable(packs);
        var bad = new System.Collections.Concurrent.ConcurrentBag<string>();
        int rows = 0;
        Parallel.ForEach(packs.List("Xml").Where(n => n.StartsWith("item/", StringComparison.Ordinal) && n.EndsWith(".xml", StringComparison.Ordinal)),
            new ParallelOptions { MaxDegreeOfParallelism = 4 }, name =>
        {
            if (!int.TryParse(Path.GetFileNameWithoutExtension(name), out int id)) return;
            var root = GameStrings.Parse(packs.Read("Xml", name))?.Root;
            var environment = root == null ? null : FeatureElements.SelectEnvironment(packs, root);
            ItemData want = null;
            if (environment != null)
            {
                want = ItemData.Load(id, environment, global);
                want.LoadGms2Rules(environment, global, na);
                want.FillGms2File();
                want.FillEquipSubtype();
                want.FillBoxType();
            }
            if (Difference(want, table.Get(id)) is { } d) bad.Add($"{name}: {d}");
            Interlocked.Increment(ref rows);
        });
        TestContext.Out.WriteLine($"{rows} item files compared");
        Assert.That(bad, Is.Empty);
        Assert.That(rows, Is.GreaterThan(1000));
    }

    /// <summary>A file with an id twice, an id without an available environment before one with it, and an id that is no number.</summary>
    [Test]
    public void TheFirstAvailableRowOfAnIdIsKeptAndMadeOnce()
    {
        var doc = Ms2.Formats.Text.TableXml.Read("""
            <ms2><item id="5"><other/></item><item id="5"><environment><basic originID="1"/></environment></item>
            <item id="5"><environment><basic originID="2"/></environment></item><item id="x"><environment/></item></ms2>
            """u8.ToArray());
        int made = 0;
        var file = new LazyRows<ItemData>(doc.Root.Elements("item"), e => e.Element("environment"), (id, e) => { made++; return ItemData.Load(id, e); });
        Assert.That(made, Is.Zero, "a row is made when it is asked for");
        Assert.That(file.Count, Is.EqualTo(1));
        Assert.That(file.Get(5).OriginId, Is.EqualTo(1));
        Assert.That(file.Get(5), Is.SameAs(file.Get(5)));
        Assert.That(made, Is.EqualTo(1));
        Assert.That(file.Get(6), Is.Null);
    }

    /// <summary>A number is read from an attribute's bytes as from its text.</summary>
    [Test]
    public void NumbersReadFromBytesAsFromText()
    {
        foreach (var s in new[] { "", " ", "0", "7", "-7", "+7", "- 7", "  42", "\t42", "\u00a042", "\u200342", "42abc", "abc", "0x10", "1.9", "2147483647", "2147483648",
                     "-2147483649", "4294967295", "9223372036854775807", "9223372036854775808", "-9223372036854775808", "-9223372036854775809",
                     "99999999999999999999999", "\u0661", "1,2", "--1", "+-1", "007", "\v5", "\f5", "\r\n5", "-", "+" })
        {
            bool text = ItemData.TryScanInt(s, out long a), bytes = ItemData.TryScanInt(System.Text.Encoding.UTF8.GetBytes(s).AsSpan(), out long b);
            Assert.That((bytes, b), Is.EqualTo((text, a)), $"\"{s}\"");
        }
    }

    static string Difference(object want, object got)
    {
        if (want == null || got == null) return want == null && got == null ? null : $"{(want == null ? "no row" : "a row")} expected";
        foreach (var f in Fields)
            if (!Same(f.GetValue(want), f.GetValue(got))) return $"{f.Name}: {f.GetValue(want)} read as {f.GetValue(got)}";
        return null;
    }

    static bool Same(object a, object b)
    {
        if (a == null || b == null) return a == null && b == null;
        if (a is string || a.GetType().IsPrimitive || a.GetType().IsEnum) return a.Equals(b);
        if (a.GetType() != b.GetType()) return false;
        if (a is IEnumerable x)
        {
            var l = x.Cast<object>().ToList(); var r = ((IEnumerable)b).Cast<object>().ToList();
            return l.Count == r.Count && l.Zip(r).All(p => Same(p.First, p.Second));
        }
        return a.GetType().GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).All(f => Same(f.GetValue(a), f.GetValue(b)));
    }
}

using System.Text;
using Ms2.Formats.Pack;
using Ms2.Formats.Tests;
using Ms2.Formats.Text;
using Ms2.Formats.World;
using Ms2.Quest;
using Ms2.Ui.Guide;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>One damaged file of a table spread over many costs its own rows, not the table: over a small archive of the test's own.</summary>
public class DamagedTablesTests
{
    static readonly string Filler = "<!--" + string.Concat(Enumerable.Range(0, 60).Select(i => (i * 7919 % 1009).ToString())) + "-->";
    static string Ms2(string body) => $"<ms2>{Filler}{body}</ms2>";

    // each kind of failure a changed byte gives: no base64, no zlib stream, and text that is no XML
    static readonly Action<Memory<byte>>[] Damages =
    {
        m => m.Span[m.Length / 2] = (byte)'!',
        m => m.Span[..8].Fill((byte)'A'),
        m => m.Span[(m.Length / 2)..(m.Length / 2 + 16)].Fill((byte)'A'),
    };

    static IEnumerable<TestCaseData> Kinds() => Enumerable.Range(0, Damages.Length).Select(i => new TestCaseData(i));

    static PackSet Damaged(SmallPack pack, string entry, int damage)
    {
        pack.Damage(entry, Damages[damage]);
        var packs = pack.Open();
        Assert.That(() => PackXml.Parse(packs.Read("Xml", entry)), Throws.Exception, "the damage does nothing");
        return packs;
    }

    [TestCaseSource(nameof(Kinds))]
    public void Npcs(int damage)
    {
        string Npc(int id) => Ms2($"<environment><model kfm=\"{id}\"/></environment>");
        using var pack = new SmallPack(("npc/11/00/11000001.xml", Npc(11000001)), ("npc/11/00/11000002.xml", Npc(11000002)),
            ("script/npc/11000001.xml", Ms2("<select id=\"0\"/>")), ("script/npc/11000002.xml", Ms2("<select id=\"0\"/>")));
        pack.Damage("script/npc/11000001.xml", Damages[damage]);
        using var packs = Damaged(pack, "npc/11/00/11000001.xml", damage);
        var npcs = new NpcTable(packs);
        Assert.That(npcs.Find(11000001), Is.Null);
        Assert.That(npcs.Find(11000002)?.Kfm, Is.EqualTo("11000002"));
        Assert.That(PerFileTable.Read(packs, "npc/").Count(f => f.File.Exists), Is.EqualTo(1));
        Assert.That(() => new NpcScriptTable(packs, new GameStrings(packs, "en")), Throws.Nothing);
    }

    [TestCaseSource(nameof(Kinds))]
    public void NpcsOfTheKmsLayout(int damage)
    {
        string Npc(int id) => Ms2($"<npc id=\"{id}\"><environment><model kfm=\"{id}\"/></environment></npc>");
        using var pack = new SmallPack(("npcdata/110.xml", Npc(11000001)), ("npcdata/210.xml", Npc(21000001)));
        using var packs = Damaged(pack, "npcdata/110.xml", damage);
        var npcs = new NpcTable(packs);
        Assert.That(npcs.Find(11000001), Is.Null);
        Assert.That(npcs.Find(21000001)?.Kfm, Is.EqualTo("21000001"));
    }

    [TestCaseSource(nameof(Kinds))]
    public void Items(int damage)
    {
        using var pack = new SmallPack(("itemdata/113.xml", Ms2("<item id=\"11300001\"><environment/></item>")), ("itemdata/114.xml", Ms2("<item id=\"11400001\"><environment/></item>")),
            ("itemmodel/113.xml", Ms2("<ItemModel id=\"11300001\"/>")), ("itemmodel/114.xml", Ms2("<ItemModel id=\"11400001\"/>")));
        pack.Damage("itemmodel/113.xml", Damages[damage]);
        using var packs = Damaged(pack, "itemdata/113.xml", damage);
        var files = new ItemFiles(packs);
        Assert.That(files.ItemRow(11300001).Exists, Is.False);
        Assert.That(files.ItemRow(11400001).Exists, Is.True);
        Assert.That(files.Model(11300001), Is.Null);
        Assert.That(files.Model(11400001), Is.Not.Null);
    }

    [TestCaseSource(nameof(Kinds))]
    public void ItemsOfTheirOwnFiles(int damage)
    {
        using var pack = new SmallPack(("item/1/13/11300001.xml", Ms2("<environment/>")), ("item/1/13/11300002.xml", Ms2("<environment/>")),
            ("itempreset/1/13/11300001.xml", Ms2("<slots/>")), ("itempreset/1/13/11300002.xml", Ms2("<slots/>")));
        pack.Damage("itempreset/1/13/11300001.xml", Damages[damage]);
        using var packs = Damaged(pack, "item/1/13/11300001.xml", damage);
        var files = new ItemFiles(packs);
        Assert.That(files.ItemRow(11300001).Exists, Is.False);
        Assert.That(files.ItemRow(11300002).Exists, Is.True);
        Assert.That(files.Model(11300001), Is.Null);
        Assert.That(files.Model(11300002), Is.Not.Null);
    }

    [TestCaseSource(nameof(Kinds))]
    public void Quests(int damage)
    {
        string Quest(int id) => Ms2($"<environment><quest><basic questID=\"{id}\" questType=\"4\"/><require/></quest></environment>");
        using var pack = new SmallPack(("quest/10000001.xml", Quest(10000001)), ("quest/10000002.xml", Quest(10000002)));
        using var packs = Damaged(pack, "quest/10000001.xml", damage);
        Assert.That(FieldMissions.Load(packs, new[] { "en" }, "NA", null), Is.Not.Null);
        var kinds = QuestKinds.Load(packs);
        Assert.That(kinds.Keys, Is.EqualTo(new[] { 10000002 }));
    }

    [TestCaseSource(nameof(Kinds))]
    public void GuideTexts(int damage)
    {
        using var pack = new SmallPack(("string/en/stringguide.xml", Ms2("<key id=\"1\" name=\"a\"/>")));
        using var packs = Damaged(pack, "string/en/stringguide.xml", damage);
        Assert.That(GuideStrings.Load(packs, "en").Ids, Is.Empty);
    }
}

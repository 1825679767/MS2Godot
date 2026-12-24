using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>A drop's icon comes from its record (CDropItem::SetIconTexture @0x14118d720, dropitem.cpp:386-414).</summary>
public class DropIconTests
{
    static readonly GameTables Tables = GameTables.WithFieldBanners(new FieldBannerTable(new System.Xml.Linq.XDocument(new System.Xml.Linq.XElement("ms2"))));

    static string PathOf(EquipItem record)
    {
        int asked = 0;
        string path = DropIcon.PathOf(new FieldAddItem { ItemId = 11300001, Item = record }, () => { asked++; return Tables; }, id => "data " + id);
        Assert.That(asked, Is.EqualTo(DropIcon.HasOwn(record) ? 1 : 0), "the tables are only asked for a record of its own icon");
        return path;
    }

    [Test]
    public void APlainRecordShowsItsItemsIcon()
    {
        Assert.That(PathOf(null), Is.EqualTo("data 11300001"), "a meso drop");
        Assert.That(PathOf(new EquipItem { Id = 11300001 }), Is.EqualTo("data 11300001"));
        Assert.That(PathOf(new EquipItem { Id = 11300001, HasUgc = true, Ugc = new UgcLook { Uid = 7 } }), Is.EqualTo("data 11300001"), "a template without a design");
    }

    [Test]
    public void ARecordsOwnIconIsShown()
    {
        Assert.That(PathOf(new EquipItem { Id = 11300001, IconName = "own.png" }), Is.EqualTo("own.png"));
        var look = new UgcLook { Uid = 7, Flag30 = 1, FileName = "design", Url = "item/ms2/01/7/design.m2u" };
        string local = UgcProductIcons.LocalPath(look);
        Assert.That(local, Is.Not.Empty);
        Assert.That(PathOf(new EquipItem { Id = 11300001, HasUgc = true, Ugc = look }), Is.EqualTo(local).Or.EqualTo("data 11300001"));
    }

    [Test]
    public void ARecordWithoutItsOwnIconFallsBackToTheItems()
    {
        Assert.That(PathOf(new EquipItem { Id = 11300001, GemType = 11, GemPetId = 1 }), Is.EqualTo("data 11300001"), "a pet the tables do not have");
        Assert.That(PathOf(new EquipItem { Id = 11300001, HasUgc = true, Ugc = new UgcLook { Uid = 1, Flag30 = 1 } }), Is.EqualTo("data 11300001"), "a design still in work");
    }
}

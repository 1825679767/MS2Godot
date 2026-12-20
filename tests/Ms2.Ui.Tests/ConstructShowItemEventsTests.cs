using System.Xml.Linq;
using Maple2.PacketLib.Tools;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>GameEventConstructShowItem (gameevent.cpp:3709-3787) through the palette's boxes (ugccubepalette.cpp:678-753) and
/// UGCCubeCategoryTable AddMenu / AddMenuById / RemoveMenu (ugccubecategorytable.cpp:176-205).</summary>
[DataFixture]
public class ConstructShowItemEventsTests
{
    const string Xml = """
        <ms2>
          <menus>
            <menu name="101" filter="100" category="1" delegator="1"/>
            <menu name="102" filter="101" category="2" delegator="1"/>
            <menu name="103" filter="90" category="3" delegator="0"/>
          </menus>
        </ms2>
        """;

    static CubeCategoryTable T() => new(XDocument.Parse(Xml));

    static GameEventMessage Read(byte kind, int id, int nameId, string name, short order, params int[] items)
    {
        var w = new ByteWriter();
        w.WriteByte(kind); w.WriteInt(2);
        w.WriteUnicodeString("ConstructShowItem"); w.WriteInt(id);
        w.WriteInt(nameId); w.WriteUnicodeString(name); w.WriteShort(order);
        w.WriteShort((short)items.Length);
        foreach (int i in items) w.WriteInt(i);
        w.WriteUnicodeString("CharacterCountRestricted"); w.WriteInt(id + 1); w.WriteInt(3);
        return GameEventMessage.Read(new ByteReader(w.Buffer.AsSpan(0, w.Length).ToArray()));
    }

    static GameEventMessage Removed(params int[] ids) =>
        new(2, Array.Empty<ShutdownInteractObjectEvent>(), ids, false);

    static (ConstructShowItemEvents e, CubeCategoryTable t) New()
    {
        var t = T();
        return (new ConstructShowItemEvents { Table = () => t }, t);
    }

    [Test]
    public void TheEventIsReadWithItsNameOrderAndItems()
    {
        var m = Read(0, 7, 610, "Event Box", 3, 50100001, 50100002);
        Assert.That(m.Truncated, Is.False, "the items and the next event are read");
        var e = m.EventContexts.OfType<ConstructShowItemEvent>().Single();
        Assert.That((e.Id, e.NameId, e.Name, e.Order), Is.EqualTo((7, 610, "Event Box", 3)));
        Assert.That(e.Items, Is.EqualTo(new[] { 50100001, 50100002 }));
        Assert.That(Read(0, 7, 610, "", unchecked((short)0xFFFF)).EventContexts.OfType<ConstructShowItemEvent>().Single().Order,
            Is.EqualTo(0xFFFF), "the order is a u16");
    }

    [Test]
    public void StartAddsANamedMenuWithTheNextFilterAndABoxOfTheItemsInOrder()
    {
        var (s, t) = New();
        int changed = 0;
        s.Changed += () => changed++;
        s.Apply(Read(0, 7, 610, "Event Box", 0, 50100002, 50100001, 50100002));
        Assert.That(changed, Is.EqualTo(1));
        int box = s.Held[7];
        Assert.That(box, Is.EqualTo(102), "NextFilter: the highest filter + 1");
        var menu = t.Menus.Single(m => m.Filter == box);
        Assert.That((menu.Name, menu.Text, menu.Category, menu.Delegator, menu.Order), Is.EqualTo((0, "Event Box", 4, 0, 1)),
            "AddMenu: NextCategory, delegator 0, order 0 takes NextOrder");
        Assert.That(t.Menus[0], Is.SameAs(menu), "SortMenus: the boxes above 0x65 come first, the others after in their order");
        Assert.That(t.Menus.Skip(1).Select(m => m.Filter), Is.EqualTo(new[] { 100, 101, 90 }));
        Assert.That(s.Boxes.Items(box), Is.EqualTo(new[] { 50100001, 50100002 }), "AddTail moves an id already there to the tail");
    }

    [Test]
    public void AnEmptyNameAddsTheMenuByIdAndTheBoxesSortByOrder()
    {
        var (s, t) = New();
        s.Apply(Read(0, 7, 610, "", 9, 1));
        s.Apply(Read(0, 8, 0, "Second", 4, 2));
        var first = t.Menus[0];
        Assert.That((first.Name, first.Text, first.Order, first.Filter), Is.EqualTo((0, "Second", 4, 103)), "order 4 before order 9");
        Assert.That((t.Menus[1].Name, t.Menus[1].Text, t.Menus[1].Order), Is.EqualTo((610, (string)null, 9)), "AddMenuById keeps the name id");
        Assert.That(s.Boxes.Items(s.Held[7]), Is.EqualTo(new[] { 1 }));
        Assert.That(s.Boxes.Items(s.Held[8]), Is.EqualTo(new[] { 2 }));
    }

    [Test]
    public void AHeldEventIsNotStartedAgainAndStopRemovesItsMenuAndBox()
    {
        var (s, t) = New();
        s.Apply(Read(0, 7, 610, "A", 0, 1));
        int box = s.Held[7];
        s.Apply(Read(1, 7, 610, "A", 0, 1));
        Assert.That(t.Menus.Count(m => m.Filter > 0x65), Is.EqualTo(1), "kind 1 starts only an event not held yet");
        s.Apply(Removed(7));
        Assert.That(s.Held, Is.Empty);
        Assert.That(t.Menus.Select(m => m.Filter), Is.EqualTo(new[] { 100, 101, 90 }), "RemoveMenu");
        Assert.That(s.Boxes.Has(box), Is.False, "RemoveBox");
    }

    [Test]
    public void AnUpdateStopsTheOldBoxAndStartsTheNewOne()
    {
        var (s, t) = New();
        s.Apply(Read(0, 7, 610, "A", 0, 1));
        int old = s.Held[7];
        s.Apply(Read(3, 7, 610, "B", 0, 2, 3));
        int box = s.Held[7];
        Assert.That(box, Is.EqualTo(old), "the old menu went first, so NextFilter gives its filter again");
        Assert.That(s.Boxes.Items(box), Is.EqualTo(new[] { 2, 3 }), "a new box, the old items gone");
        Assert.That(t.Menus.Where(m => m.Filter > 0x65).Select(m => m.Text), Is.EqualTo(new[] { "B" }));
    }

    [Test]
    public void ClearDropsEveryBoxAndItsMenu()
    {
        var (s, t) = New();
        s.Apply(Read(0, 7, 610, "A", 0, 1));
        s.Apply(Read(0, 8, 611, "", 0, 2));
        int changed = 0;
        s.Changed += () => changed++;
        s.Clear();
        Assert.That(changed, Is.EqualTo(1));
        Assert.That(s.Held, Is.Empty);
        Assert.That(t.Menus, Has.Count.EqualTo(3));
        Assert.That(s.Boxes.Has(CubePalette.RecentBox), Is.True, "the recent box stays");
    }

    [Test]
    public void ThePaletteLoadsAnEventBoxFromTheSessionBoxes()
    {
        var (s, _) = New();
        s.Apply(Read(0, 7, 610, "A", 0, 50100001));
        var ctx = new CubePaletteContext { Boxes = s.Boxes };
        Assert.That(new CubePalette(ctx).BoxItems(s.Held[7]), Is.EqualTo(new[] { 50100001 }));
    }

    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void OnTheDataTableAnEventMenuKeepsEveryLoadedMenu(string variable)
    {
        var t = new CubeCategoryTable(TestData.Packs(DataSets.Dir()), _ => true);
        var before = t.Menus.ToList();
        Assume.That(before, Is.Not.Empty);
        int filter = t.AddMenu("Event", 0);
        TestContext.Out.WriteLine($"{variable}: {before.Count} menus, filters {string.Join(",", before.Select(m => m.Filter))}; new {filter}");
        Assert.That(filter, Is.GreaterThan(CubePalette.RecentBox), "a box filter, past the recent box");
        Assert.That(t.Menus.Where(m => m.Filter != filter), Is.EquivalentTo(before));
        t.RemoveMenu(filter);
        Assert.That(t.Menus, Is.EquivalentTo(before));
    }
}

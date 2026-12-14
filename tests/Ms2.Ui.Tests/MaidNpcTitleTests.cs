using Ms2.Net.Packets;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>CNpc::GetTitle of a maid npc (the name tag's guild row, uinametag.cpp:540): the maid's own profile title, else its
/// CMaidDescTable row, else the npc's function name.</summary>
[DataFixture]
public class MaidNpcTitleTests
{
    static MaidRecord Maid(int id, MaidProfile profile) =>
        new(0, 0, 77, 0, 0, 0, 50800001, id, 0, 50, 2, 10, 0, Array.Empty<int>(), profile);

    [Test]
    public void ProfileThenDescThenFunction()
    {
        MaidDescData Row(int id) => id == 1 ? new MaidDescData(1, "", "Desc title", "", "", "", "", "", "", "", "", "", "", "", "", "") : null;
        Assert.That(MaidBook.NpcTitle(Maid(1, MaidProfile.Empty with { Title = "Mine" }), Row, "Shop"), Is.EqualTo("Mine"), "the profile wins");
        Assert.That(MaidBook.NpcTitle(Maid(1, MaidProfile.Empty), Row, "Shop"), Is.EqualTo("Desc title"), "an empty profile title reads the table");
        Assert.That(MaidBook.NpcTitle(Maid(2, MaidProfile.Empty), Row, "Shop"), Is.EqualTo("Shop"), "no row: the function name");
        Assert.That(MaidBook.NpcTitle(null, Row, "Shop"), Is.EqualTo("Shop"), "no maid record: the function name");
        Assert.That(MaidBook.NpcTitle(null, Row, null), Is.EqualTo(""));
        Assert.That(MaidBook.NpcTitle(Maid(1, MaidProfile.Empty), null, "Shop"), Is.EqualTo("Shop"), "no table: the function name");
    }

    [Test, GameData]
    public void EveryDescRowOfTheDataGivesItsOwnTitleUnlessTheProfileHasOne()
    {
        var tables = GameTables.Shared(TestData.Packs(DataSets.Dir()), "en");
        int rows = 0;
        for (int id = 0; id < 20_000_000; id++)
        {
            var d = tables.MaidDesc(id);
            if (d == null) continue;
            rows++;
            Assert.That(MaidBook.NpcTitle(Maid(id, MaidProfile.Empty), tables.MaidDesc, "fn"), Is.EqualTo(d.Title ?? ""), "row " + id);
            Assert.That(MaidBook.NpcTitle(Maid(id, MaidProfile.Empty with { Title = "own" }), tables.MaidDesc, "fn"), Is.EqualTo("own"), "row " + id);
        }
        TestContext.Out.WriteLine("maid desc rows swept: " + rows);
        Assert.That(rows, Is.GreaterThan(0));
    }
}

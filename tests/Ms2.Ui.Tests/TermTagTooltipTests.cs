using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>An item whose period is a term tag (ASTooltip::FUN_1409d6a40, astooltip.cpp:3139) shows the end of the tag the TermTag
/// packet gave (TermTagManagerCli::GetEndTime). Needs MS2_DATA with an item that has a termTag.</summary>
[NonParallelizable]   // the term tag store is the client's singleton
[DataFixture]
public class TermTagTooltipTests
{
    [Test]
    [GameData]
    public void ATermTagItemShowsTheTagsEnd()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var model = new UiModel(GameTables.Shared(packs, "en"));
        int id = ItemFunctionSweepTests.ItemIds(packs).FirstOrDefault(i =>
            model.Tables.Items.Get(i) is { TermTag.Length: > 0, UsePeriod: 0, ExpirationTime: 0, ExpirationType: 0, PCBang: false });
        if (id == 0) Assert.Ignore("no term tag item in this data");
        string tag = model.Tables.Items.Get(id).TermTag;
        long end = 1_800_000_000;
        var store = TermTagStore.Instance;
        store.Clear();
        try
        {
            var w = new Maple2.PacketLib.Tools.ByteWriter();
            w.WriteByte(1); w.WriteInt(1);
            w.WriteInt(1); w.WriteUnicodeString(tag); w.WriteLong(end - 1000); w.WriteLong(end); w.WriteBool(false);
            store.Apply(TermTagMessage.Read(new(w.Buffer.AsSpan(0, w.Length).ToArray())));
            var tip = new ItemTooltip(model, 0x200);
            tip.Fill(Item.Create(model.Tables.Items, id, 1));
            var t = Ms2.Net.MsTime.LocalTm(end);
            Assert.That((string) tip.Data["itemUsePeriod"], Does.Contain(DataSets.Name == "cms2" ? $"{t.Year}\u5e74{t.Month}\u6708{t.Day}\u65e5" : $"{t.Month}/{t.Day}/{t.Year}"));
        }
        finally { store.Clear(); }
    }
}

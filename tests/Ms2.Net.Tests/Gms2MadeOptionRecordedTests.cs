using Maple2.PacketLib.Tools;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Net.Tests;

/// <summary>The options the client gives an item it makes itself, against the items of the recorded GMS2 bags: the retail server's own numbers.</summary>
[DataFixture]
public class Gms2MadeOptionRecordedTests
{
    [Test, GameData("gms2")]
    public void TheConstantOptionsAreTheServers()
    {
        var packets = Gms2Sniffs.Inbound("gms2", ProtocolProfile.Gms2.Number(Inbound.ItemInventory));
        Assert.That(packets, Is.Not.Empty);
        using var packs = new PackSet(DataSets.Dir());
        var items = new ItemDataTable(packs);
        var options = new ItemOptionTables(packs, new(), new());
        var seen = new Dictionary<string, (EquipItem Item, string File)>();
        Gms2Sniffs.WithGms2ItemData(() =>
        {
            foreach (var (file, data) in packets)
            {
                ItemMessage m;
                try { m = ItemMessage.Read(new ByteReader(data), _ => null, ProtocolProfile.Gms2); } catch { continue; }
                foreach (var i in m switch { ItemMessage.Add a => new[] { a.Item }, ItemMessage.Load l => l.Items, ItemMessage.LoadTab t => t.Items, _ => Array.Empty<EquipItem>() })
                    if (i?.Options != null) seen.TryAdd($"{i.Id} {i.Rarity} {Text(ItemOptionReader.Group(i.Options, 0))}", (i, file));
            }
        });
        int same = 0, empty = 0;
        var wrong = new List<string>();
        foreach (var (i, file) in seen.Values.OrderBy(v => v.Item.Id))
        {
            if (items.Get(i.Id) is not { } d) continue;
            string server = Text(ItemOptionReader.Group(i.Options, 0)), ours = Text(options.ConstantOptionValues(d, i.Rarity).Select(o => (o.Stat, o.Special, o.Value)));
            if (server == ours) { same++; if (ours == "") empty++; }
            else wrong.Add($"{i.Id} grade {i.Rarity} type {d.ConstantMakeType} ({file}): server {server} | ours {ours}");
        }
        TestContext.Out.WriteLine($"{same} the same ({empty} without one), {wrong.Count} not\n" + string.Join("\n", wrong));
        Assert.That(same, Is.GreaterThan(0));
        Assert.That(wrong, Is.Empty);
    }

    static string Text(IEnumerable<(int Stat, int Special, OptionValue Value)> options) =>
        string.Join(" ", options.Where(o => o.Value.IsSet).Select(o => $"{o.Stat}/{o.Special}={o.Value.Value}:{o.Value.Rate:0.####}").OrderBy(s => s, StringComparer.Ordinal));
}

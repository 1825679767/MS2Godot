using Maple2.PacketLib.Tools;
using Ms2.Net.Packets;
using NUnit.Framework;

namespace Ms2.Net.Tests;

/// <summary>The recorded global chat item links (0x1E): the items of the chat line that follows.</summary>
[DataFixture, NonParallelizable]
public class Gms2ChatItemLinkTests {
    [Test, GameData("gms2")]
    public void EveryRecordedLinkIsReadToItsEnd() {
        var all = Gms2Sniffs.Inbound("gms2", ProtocolProfile.Gms2.Number(Inbound.UserChatItemLink));
        Assert.That(all, Is.Not.Empty);
        Gms2Sniffs.WithGms2ItemData(() => {
            foreach (var (file, data) in all) {
                var r = new ByteReader(data);
                var links = ChatItemLinks.Read(r, ProtocolProfile.Gms2);
                Assert.That((links.Items.Count > 0, r.Available), Is.EqualTo((true, 0)), file);
                Assert.That(links.Items.Select(i => i.Amount), Has.All.GreaterThan(0), file);
            }
        });
    }
}

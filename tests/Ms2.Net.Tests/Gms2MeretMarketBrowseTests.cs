using Maple2.PacketLib.Tools;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using NUnit.Framework;

namespace Ms2.Net.Tests;

/// <summary>GMS2 MeretMarket browse answers (Inbound 0x6E): every recorded packet of each mode the client handles reads whole.
/// Mode 0x65 (home page, 7 identical answers of 955 bytes) has no three product groups on GMS2: u8 1, u8 14 and 14 entries (2 empty,
/// 4 products, 8 empty). The modes with no sample (0x0e, 0x12-0x14, 0x17-0x1a, 0x1c, 0x1f, 0x20-0x22, 0x6e, 0x72 and error 0x00) are read from the client's layout in MeretMarketAllModesTests; mode 201 has no client handler.</summary>
public class Gms2MeretMarketBrowseTests {
    [TestCase(0x66)] [TestCase(0x67)] [TestCase(0x0b)] [TestCase(0x0c)] [TestCase(0x0d)]
    [TestCase(0x15)] [TestCase(0x16)] [TestCase(0x1b)] [TestCase(0x6b)] [TestCase(0x65)]
    public void EveryRecordedAnswerOfTheModeReadsWhole(int mode) {
        var all = Gms2Sniffs.Inbound("gms2", 0x6E).Where(p => p.Data[0] == mode).ToList();
        Assert.That(all, Is.Not.Empty, $"mode 0x{mode:x2}");
        foreach (var (file, d) in all) {
            var r = new ByteReader(d);
            var m = MeretMarketBrowse.Read(r, ProtocolProfile.Gms2);
            Assert.That(m.Known, Is.True, file);
            Assert.That(r.Available, Is.EqualTo(0), $"{file} mode 0x{mode:x2}: bytes left");
        }
    }

    /// <summary>A layout error that shifts one field and cancels in the next would still end on the last byte, so the values are checked too:
    /// every product of every recorded browse answer has a key, a price and a name, and the recordings carry both kinds (kind 1, the UGC
    /// runs CUgcItemLook / CUgcItemMusicNote / CBlueprintItemData, appears in modes 0x0b, 0x0d, 0x1b and 0x66).</summary>
    [Test]
    public void RecordedProductsCarryRealValues() {
        int premium = 0, ugc = 0; var ugcModes = new HashSet<byte>(); bool badge = false;
        foreach (var (file, d) in Gms2Sniffs.Inbound("gms2", 0x6E)) {
            var m = MeretMarketBrowse.Read(new ByteReader(d), ProtocolProfile.Gms2);
            if (!m.Known) continue;
            foreach (var p in m.Products) {
                if (p.Kind == 0) {
                    premium++;
                    Assert.That(p.Premium.Id, Is.GreaterThan(0), file);
                    Assert.That(p.Premium.Id, Is.EqualTo(p.Key.PremiumId), file);
                    Assert.That(p.Premium.Name, Is.Not.Empty, file);
                    Assert.That(p.Premium.Price, Is.InRange(0, 100_000_000), file);
                    if (p.Premium.Id == 140500130) { badge = true; Assert.That((p.Premium.ItemId, p.Premium.Price), Is.EqualTo((70100005, 360L)), file); }
                } else {
                    ugc++; ugcModes.Add(m.Mode);
                    Assert.That(p.Ugc.Uid, Is.EqualTo(p.Key.UgcId), file);
                    Assert.That(p.Ugc.ItemId, Is.GreaterThan(0), file);
                    Assert.That(p.Ugc.Seller, Is.Not.Empty, file);
                    Assert.That(p.Ugc.Price, Is.InRange(0, 100_000_000), file);
                }
            }
        }
        Assert.That(premium, Is.GreaterThan(0)); Assert.That(ugc, Is.GreaterThan(0));
        Assert.That(ugcModes, Is.SupersetOf(new byte[] { 0x0b, 0x0d, 0x1b, 0x66 }));
        Assert.That(badge, Is.True, "the Auto-Gathering Badge (30 Day) product of mode 0x1b");
    }

    /// <summary>The GMS2 client's market errors (@0x14072ae70, @0x1407272e0) lack the KMS2 codes 0x8c, 0xa1, 0xa2 and 0xa3.</summary>
    [TestCase(0x8b, 0x8b)] [TestCase(0x8c, 0x8d)] [TestCase(0x9f, 0xa0)] [TestCase(0xa0, 0xa4)] [TestCase(0xa1, 0xa5)]
    public void AMarketErrorHasItsKmsNumber(int wire, int code)
    {
        var w = new ByteWriter();
        w.WriteByte(0); w.WriteByte(2); w.WriteInt(wire);
        w.WriteInt(1); w.WriteLong(2); w.WriteLong(3); w.WriteByte(0);
        byte[] body = w.Buffer.AsSpan(0, w.Length).ToArray();
        var error = MeretMarketBrowse.Read(new ByteReader(body), ProtocolProfile.Gms2).Error;
        Assert.That(error.Code, Is.EqualTo(code));
        Assert.That(error.ShownCode, Is.EqualTo(wire), "a text shows the server's own number");
        Assert.That(MeretMarketBrowse.Read(new ByteReader(body), ProtocolProfile.Kms2525).Error.Code, Is.EqualTo(wire));
    }

    [Test]
    public void SearchConditionRoundTrips() {
        var c = new MeratSearchCond(300, 3, 0xFFF, 4, "", 0, 0, 0, 0, 0);
        var w = new ByteWriter(); c.Write(w);
        var r = new ByteReader(w.Buffer.AsSpan(0, w.Length).ToArray());
        Assert.That(MeratSearchCond.Read(r), Is.EqualTo(c));
        Assert.That(r.Available, Is.EqualTo(0));
    }

    [Test]
    public void EveryRecordedSearchRequestRewrites() {
        var all = Gms2Sniffs.Outbound("gms2", 0x3A).Where(p => p.Data[0] == 0x1b).ToList();
        Assert.That(all, Is.Not.Empty);
        foreach (var (file, d) in all) {
            var r = new ByteReader(d); r.ReadByte();
            var c = MeratSearchCond.Read(r);
            Assert.That(r.Available, Is.EqualTo(0), file);
            var w = new ByteWriter(); w.WriteByte(0x1b); c.Write(w);
            Assert.That(w.Buffer.AsSpan(0, w.Length).ToArray(), Is.EqualTo(d), file);
        }
    }

    [Test]
    public void EveryRecordedAddProductRequestRewrites() {
        var all = Gms2Sniffs.Outbound("gms2", 0x3A).Where(p => p.Data[0] == MeratAddProduct.Mode).ToList();
        Assert.That(all, Is.Not.Empty);
        foreach (var (file, d) in all) {
            var r = new ByteReader(d); r.ReadByte();
            var a = MeratAddProduct.Read(r);
            Assert.That(r.Available, Is.EqualTo(0), file);
            var w = new ByteWriter(); w.WriteByte(MeratAddProduct.Mode); a.Write(w);
            Assert.That(w.Buffer.AsSpan(0, w.Length).ToArray(), Is.EqualTo(d), file);
        }
    }

    [Test]
    public void AddProductRoundTrips() {
        var a = new MeratAddProduct(1234567890123L, 42L, true, "Name", "Description text", 500000L);
        var w = new ByteWriter(); a.Write(w);
        var r = new ByteReader(w.Buffer.AsSpan(0, w.Length).ToArray());
        Assert.That(MeratAddProduct.Read(r), Is.EqualTo(a));
        Assert.That(r.Available, Is.EqualTo(0));
    }
}

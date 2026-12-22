using Maple2.PacketLib.Tools;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using NUnit.Framework;

namespace Ms2.Net.Tests;

/// <summary>LoadUgcMap: hasInfo=0 is the map alone; with hasInfo=1 the home follows, and after it the design and blueprint
/// lists, which the client reads for its own account's house only (scenestategame.cpp:2219). Layouts: the GMS2 packet layout notes §B9.</summary>
public class RcLoadUgcMapTests {
    // gms2 recording: 1-Audience chamber.msb packet 2251, 9 bytes (0x7F)
    static readonly byte[] NoInfo = RcPkt.Hex(
        "000000000000000000");
    // gms2 recording: Air_Mounts-A76FE.msb packet 3915, 458 bytes (0x7F, names/message masked with '*' and account id with 0x11;
    // the mask had run over the message's length too: 0x60 again, the only length with which the rest of the packet fits)
    static readonly byte[] HasInfo = RcPkt.Hex(
        "410B0000000000000111111111111111110D002A002A002A002A002A002A002A002A002A002A002A002A002A0060002A",
        "002A002A002A002A002A002A002A002A002A002A002A002A002A002A002A002A002A002A002A002A002A002A002A002A",
        "002A002A002A002A002A002A002A002A002A002A002A002A002A002A002A002A002A002A002A002A002A002A002A002A",
        "002A002A002A002A002A002A002A002A002A002A002A002A002A002A002A002A002A002A002A002A002A002A002A002A",
        "002A002A002A002A002A002A002A002A002A002A002A002A002A002A002A002A002A002A002A002A002A002A002A0000",
        "00000000630000000100000097841E0000190F0204000900000000000000000005040000000A002A002A002A002A002A",
        "002A002A002A002A002A005B6F815E00000000020000000D002A002A002A002A002A002A002A002A002A002A002A002A",
        "002A00361AA55C00000000050000000B002A002A002A002A002A002A002A002A002A002A002A00287D2C5E0000000003",
        "0000000C002A002A002A002A002A002A002A002A002A002A002A002A001D7B125E00000000010000000B002A002A002A",
        "002A002A002A002A002A002A002A002A00DDC59F5D0000000000");
    // kms2 recording: ApplyingLayoutWithPortals.msb packet 561, 292 bytes (0x7D, extracted with extract.py;
    // names/message masked with '*' and account id with 0x11)
    static readonly byte[] KmsHasInfo = RcPkt.Hex(
        "040000000000000001111111111111111103002A002A002A0020002A002A002A002A002A002A002A002A002A002A002A",
        "002A002A002A002A002A002A002A002A002A002A002A002A002A002A002A002A002A002A002A002A002A000000000000",
        "0000000000000000000000000019040D000009000000000000000000040300000008002A002A002A002A002A002A002A",
        "002A000C9ADF5F000000000400000008002A002A002A002A002A002A002A002A00EFFFB160000000000100000008002A",
        "002A002A002A002A002A002A002A00E4F96358000000000200000005002A002A002A002A002A00F700015B0000000002",
        "0200000004002A002A002A002A00431BEF66000000000100000008002A002A002A002A002A002A002A002A00101BEF66",
        "00000000");

    [Test] public void HasInfoZeroReadsTheMapOnly() {
        var r = new ByteReader(NoInfo);
        var m = LoadUgcMap.Read(r, 0);
        Assert.That((m.Mode, m.MapId), Is.EqualTo((0, 0)));
        Assert.That(m.Home, Is.Null);
        Assert.That(r.Available, Is.EqualTo(0));
    }

    // the client reads the layouts only for its own account's house (scenestategame.cpp:2219); another account's house loads
    // with the rest of the packet unread (the GMS2 server writes the two layout counts for a visitor too)
    [Test] public void AnotherAccountsHouseLoadsWithTheLayoutsUnread() {
        var r = new ByteReader(KmsHasInfo);
        var m = LoadUgcMap.Read(r, 0L);
        Assert.That(m.Home, Is.Not.Null);
        Assert.That(m.Home.Owner, Is.EqualTo(0x1111111111111111L));
        Assert.That(m.Home.Permissions.Count, Is.EqualTo(9));
        Assert.That((m.Home.Designs.Count, m.Home.Blueprints.Count), Is.EqualTo((0, 0)));
        Assert.That(r.Available, Is.EqualTo(168), "the layouts stay unread");
        var visitor = RcPkt.Hex("04000000" + "00000000" + "01" + "1111111111111111" + new string('0', 56),
            "0000");   // mode 4, map 0, info: owner, empty name and message, zeros to the permission count 0; then the two layout counts
        var v = LoadUgcMap.Read(new ByteReader(visitor), 0L);
        Assert.That((v.Home.Owner, v.Home.Permissions.Count, v.Home.Designs.Count), Is.EqualTo((0x1111111111111111L, 0, 0)));
    }

    [Test] public void TheOwnHouseReadsItsLayoutsToTheEnd() {
        var r = new ByteReader(KmsHasInfo);
        var m = LoadUgcMap.Read(r, 0x1111111111111111L);
        Assert.That((m.Home.Designs.Count, m.Home.Blueprints.Count), Is.EqualTo((4, 2)));
        Assert.That(r.Available, Is.EqualTo(0));
        Assert.That(() => LoadUgcMap.Read(new ByteReader(KmsHasInfo[..^1]), 0x1111111111111111L), Throws.Exception,
            "a short own house still faults");
        var longer = new byte[KmsHasInfo.Length + 1];
        KmsHasInfo.CopyTo(longer, 0);
        Assert.Throws<PacketLayoutException>(() => LoadUgcMap.Read(new ByteReader(longer), 0x1111111111111111L),
            "a byte past the own house's layouts still faults");
    }

    [Test] public void Gms2OwnHouseReadsEveryFieldAndItsDesigns() {
        var r = new ByteReader(HasInfo);
        var m = LoadUgcMap.Read(r, 0x1111111111111111L);
        Assert.That((m.Mode, m.MapId), Is.EqualTo((2881, 0)));
        var h = m.Home;
        Assert.That(h, Is.Not.Null);
        Assert.That(h.Owner, Is.EqualTo(0x1111111111111111L), "the recorded account id is masked");
        Assert.That(h.Name, Has.Length.EqualTo(13));
        Assert.That(h.Message, Has.Length.EqualTo(96));
        Assert.That(h.HeadByte, Is.EqualTo((byte) 0));
        Assert.That((h.CurrentArchitectScore, h.ArchitectScore), Is.EqualTo((0, 99)));
        Assert.That((h.PlotGroup, h.PlotMap), Is.EqualTo((1, 2000023)));
        Assert.That((h.PlotMode, h.Area, h.Height), Is.EqualTo(((byte) 0, (byte) 25, (byte) 15)));
        Assert.That((h.Background, h.Lighting, h.Camera), Is.EqualTo(((byte) 2, (byte) 4, (byte) 0)));
        Assert.That(h.Permissions.Count, Is.EqualTo(9));
        Assert.That(h.Designs.Count, Is.EqualTo(5));
        Assert.That(h.Blueprints, Is.Empty);
        Assert.That((h.Designs[0].Id, h.Designs[0].Name.Length, h.Designs[0].Time), Is.EqualTo((4, 10, 1585540955L)));
        Assert.That(r.Available, Is.EqualTo(0), "the 186-byte tail (5 designs, 0 blueprints) must be read");
    }

    [Test] public void KmsOwnHouseReadsEveryFieldItsDesignsAndBlueprints() {
        var r = new ByteReader(KmsHasInfo);
        var m = LoadUgcMap.Read(r, 0x1111111111111111L);
        Assert.That((m.Mode, m.MapId), Is.EqualTo((4, 0)));
        var h = m.Home;
        Assert.That(h, Is.Not.Null);
        Assert.That(h.Owner, Is.EqualTo(0x1111111111111111L), "the recorded account id is masked");
        Assert.That(h.Name, Has.Length.EqualTo(3));
        Assert.That(h.Message, Has.Length.EqualTo(32));
        Assert.That(h.HeadByte, Is.EqualTo((byte) 0));
        Assert.That((h.CurrentArchitectScore, h.ArchitectScore), Is.EqualTo((0, 0)));
        Assert.That((h.PlotGroup, h.PlotMap), Is.EqualTo((0, 0)));
        Assert.That((h.PlotMode, h.Area, h.Height), Is.EqualTo(((byte) 0, (byte) 25, (byte) 4)));
        Assert.That((h.Background, h.Lighting, h.Camera), Is.EqualTo(((byte) 13, (byte) 0, (byte) 0)));
        Assert.That(h.Permissions.Count, Is.EqualTo(9));
        Assert.That(h.Designs.Count, Is.EqualTo(4));
        Assert.That(h.Blueprints.Count, Is.EqualTo(2));
        Assert.That((h.Designs[0].Id, h.Designs[0].Name.Length, h.Designs[0].Time), Is.EqualTo((3, 8, 1608489484L)));
        Assert.That((h.Blueprints[0].Id, h.Blueprints[0].Name.Length, h.Blueprints[0].Time), Is.EqualTo((2, 4, 1726946115L)));
        Assert.That(r.Available, Is.EqualTo(0), "the 168-byte tail (4 designs, 2 blueprints) must be read");
    }
}

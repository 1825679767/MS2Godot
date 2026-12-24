using Maple2.PacketLib.Tools;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using NUnit.Framework;

namespace Ms2.Net.Tests;

// The home ownership packets: RequestCube 2 / 6 / 9 / 0x25 / 0x26 / 0x2c / 0x2d (uirealestatedialog.cpp, uirealestatesell.cpp,
// uihomeresizedialog.cpp) and ResponseCube 2 / 4 / 5 / 7 (scenestategame.cpp:9890-9976).
public class RealEstatePacketTests {
    static byte[] Bytes(IOutPacket p) { var w = new ByteWriter(); p.Write(w); return w.Buffer.AsSpan(0, w.Length).ToArray(); }
    static byte[] Of(System.Action<ByteWriter> f) { var w = new ByteWriter(); f(w); return w.Buffer.AsSpan(0, w.Length).ToArray(); }
    static ByteReader R(System.Action<ByteWriter> f) => new(Of(f));

    [Test] public void TheSendsWriteTheClientsBytes() {
        Assert.That(Bytes(new HomeContractRequest(3, 0)), Is.EqualTo(Of(w => { w.WriteByte(2); w.WriteInt(3); w.WriteInt(0); })));
        Assert.That(Bytes(new HomeExtendRequest()), Is.EqualTo(new byte[] { 9 }));
        Assert.That(Bytes(new HomeForfeitRequest()), Is.EqualTo(new byte[] { 6 }));
        Assert.That(Bytes(new HomeResizeRequest(HomeResizeRequest.AreaUp)), Is.EqualTo(new byte[] { 0x25 }));
        Assert.That(Bytes(new HomeResizeRequest(HomeResizeRequest.AreaDown)), Is.EqualTo(new byte[] { 0x26 }));
        Assert.That(Bytes(new HomeResizeRequest(HomeResizeRequest.HeightUp)), Is.EqualTo(new byte[] { 0x2c }));
        Assert.That(Bytes(new HomeResizeRequest(HomeResizeRequest.HeightDown)), Is.EqualTo(new byte[] { 0x2d }));
        Assert.That(Bytes(new HousingRewardRequest()), Is.EqualTo(new byte[] { 0x28 }), "the housing point reward claim");
        foreach (IOutPacket p in new IOutPacket[] { new HomeContractRequest(0, 0), new HomeExtendRequest(), new HomeForfeitRequest(), new HomeResizeRequest(0x25), new HousingRewardRequest() })
            Assert.That(p.Op, Is.EqualTo(Outbound.RequestCube));
        // both servers take RequestCube at 0x37 and answer at ResponseCube
        Assert.That(ProtocolProfile.Kms2525.Number(Outbound.RequestCube), Is.EqualTo(0x37));
        Assert.That(ProtocolProfile.Gms2.Number(Outbound.RequestCube), Is.EqualTo(0x37));
    }

    // The model house dialog's concept pick without a plot: MyPC::SendRequestHome (mypc.cpp:3163), RequestHome 3, i32 concept;
    // with a plot it is RequestCube 2 (plot, concept).
    [Test] public void TheModelHouseConceptWithoutAPlotIsRequestHomeThree() {
        Assert.That(Bytes(new HomeConceptRequest(1)), Is.EqualTo(new byte[] { 3, 1, 0, 0, 0 }));
        Assert.That(Bytes(new HomeConceptRequest(-1)), Is.EqualTo(new byte[] { 3, 0xff, 0xff, 0xff, 0xff }));
        Assert.That(new HomeConceptRequest(0).Op, Is.EqualTo(Outbound.RequestHome));
        Assert.That(Bytes(new HomeContractRequest(7, 2)), Is.EqualTo(Of(w => { w.WriteByte(2); w.WriteInt(7); w.WriteInt(2); })));
        Assert.That((ProtocolProfile.Kms2525.Number(Outbound.RequestHome), ProtocolProfile.Gms2.Number(Outbound.RequestHome)), Is.EqualTo((0x51, 0x52)));
    }

    [Test] public void PlotOwnerReadsAfterAZeroError() {
        var r = R(w => { w.WriteByte(0); w.WriteInt(62000001); w.WriteInt(4); w.WriteUnicodeString("Abc"); w.WriteLong(5); w.WriteLong(77); });
        Assert.That(ResponseCubePlotOwner.Read(r), Is.EqualTo(new ResponseCubePlotOwner(0, 62000001, 4, "Abc", 5, 77)));
        Assert.That(r.Available, Is.Zero);
        var refused = R(w => { w.WriteByte(0x0b); w.WriteInt(1); });
        Assert.That(ResponseCubePlotOwner.Read(refused), Is.EqualTo(new ResponseCubePlotOwner(0x0b, 0, 0, "", 0, 0)));
        Assert.That(refused.Available, Is.EqualTo(4));                          // an error reads nothing more
    }

    [Test] public void PlotReleaseReadsTwoIntsAndAFlag() {
        var r = R(w => { w.WriteByte(0); w.WriteInt(62000001); w.WriteInt(4); w.WriteByte(1); });
        Assert.That(ResponseCubePlotRelease.Read(r), Is.EqualTo(new ResponseCubePlotRelease(0, 62000001, 4, true)));
        Assert.That(r.Available, Is.Zero);
        Assert.That(ResponseCubePlotRelease.Read(R(w => w.WriteByte(3))), Is.EqualTo(new ResponseCubePlotRelease(3, 0, 0, false)));
    }

    [Test] public void ForfeitReadsAShortReasonAndPicksItsNotice() {
        // :9959-9976: u16, u8, i32, i32 (the server writes u8 error, i16, i32, i32: the same eleven bytes)
        var r = R(w => { w.WriteShort(0x75); w.WriteByte(1); w.WriteInt(2000062); w.WriteInt(62000001); });
        var m = ResponseCubeForfeit.Read(r);
        Assert.That(m, Is.EqualTo(new ResponseCubeForfeit(0x75, true, 2000062, 62000001)));
        Assert.That(r.Available, Is.Zero);
        Assert.That(m.Notice, Is.EqualTo(0x6c1));
        Assert.That(new ResponseCubeForfeit(0, false, 0, 0).Notice, Is.EqualTo(0x6f2));
        // the skill whose cooldown the global client ends (GMS2 @0x140c1ab60)
        Assert.That(m.ReturnHomeSkill, Is.EqualTo(("returnHomeSkillMerat", 100000013)));
        Assert.That((m with { Flag = false }).ReturnHomeSkill, Is.EqualTo(("returnHomeSkill", 100000000)));
        Assert.That((ResponseCubeContract.Mode, ResponseCubeContract.Notice), Is.EqualTo(((byte)4, 0x6f1)));
    }

    [TestCase("gms2")]
    [TestCase("kms2")]
    public void EveryRecordedOwnershipAnswerReadsToTheEnd(string set) {
        var profile = set == "gms2" ? ProtocolProfile.Gms2 : ProtocolProfile.Kms2525;
        int seen = 0;
        foreach (var (file, data) in Gms2Sniffs.Inbound(set, profile.Number(Inbound.ResponseCube))) {
            if (data.Length == 0) continue;
            var r = new ByteReader(data);
            byte mode = r.ReadByte();
            switch (mode) {
                case ResponseCubePlotOwner.Mode: ResponseCubePlotOwner.Read(r); break;
                case ResponseCubePlotRelease.Mode: ResponseCubePlotRelease.Read(r); break;
                case ResponseCubeForfeit.Mode: ResponseCubeForfeit.Read(r); break;
                case ResponseCubeContract.Mode: break;
                default: continue;
            }
            seen++;
            Assert.That(r.Available, Is.Zero, $"{file} mode {mode}");
        }
        TestContext.Out.WriteLine($"{set}: {seen} ownership answers recorded");
        if (set == "gms2") Assert.That(seen, Is.GreaterThan(0));   // the KMS data set holds none
    }
}

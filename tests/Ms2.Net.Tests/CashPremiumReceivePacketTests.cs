using Maple2.PacketLib.Tools;
using Ms2.Net;
using Ms2.Net.Packets;
using NUnit.Framework;

namespace Ms2.Net.Tests;

/// <summary>
/// SetPcBang (KMS 0xB5, GMS2 0xB7, CSceneStateGame::OnSetPcbang scenestategame.cpp:7952) and
/// SteamCashShop (KMS 0xED, GMS2 0xEF, networkservice.cpp:703 -> IClientPlatform::vfunc_42).
/// </summary>
public class CashPremiumReceivePacketTests
{
    static ByteReader Hex(string s) => new(RcPkt.Hex(s.Replace(" ", "")));

    // Runtime failing-before proof (compiles on old code; TryInbound returns false on old code).
    [Test]
    public void SetPcBangAndSteamCashShopOpcodesResolveOnBothProfiles()
    {
        Assert.That(ProtocolProfile.Kms2525.TryInbound(0xB5, out var kmsPcBang), Is.True);
        Assert.That(kmsPcBang.ToString(), Is.EqualTo("SetPcBang"));
        Assert.That(ProtocolProfile.Gms2.TryInbound(0xB7, out var gmsPcBang), Is.True);
        Assert.That(gmsPcBang.ToString(), Is.EqualTo("SetPcBang"));

        Assert.That(ProtocolProfile.Kms2525.TryInbound(0xED, out var kmsSteam), Is.True);
        Assert.That(kmsSteam.ToString(), Is.EqualTo("SteamCashShop"));
        Assert.That(ProtocolProfile.Gms2.TryInbound(0xEF, out var gmsSteam), Is.True);
        Assert.That(gmsSteam.ToString(), Is.EqualTo("SteamCashShop"));
    }

    [Test]
    public void SetPcBangReadsObjectIdAndGrade()
    {
        var p = SetPcBang.Read(Hex("34120000 02"));
        Assert.That(p.ObjectId, Is.EqualTo(0x1234));
        Assert.That(p.Grade, Is.EqualTo((byte) 2));
        Assert.Throws<PacketLayoutException>(() => SetPcBang.Read(Hex("34120000 02 00")));
    }

    /// <summary>The global platform's kinds (GMS2 @0x1406a2dc0): kind 0 has the two numbers right after the kind, no bool.</summary>
    [Test]
    public void TheGlobalCashMessageReadsTheBalanceAndItsChange()
    {
        Assert.That(NexonCashMessage.Read(Hex("00 E803000000000000 CEFFFFFFFFFFFFFF")), Is.EqualTo(new NexonCashMessage(0, 1000, -50)));
        Assert.That(NexonCashMessage.Read(Hex("04")), Is.EqualTo(new NexonCashMessage(4)));
        Assert.That(NexonCashMessage.Read(Hex("03 0100000000000000 0200000000000000")), Is.EqualTo(new NexonCashMessage(3)), "the checkout's numbers are not the wallet's");
    }

    [Test]
    public void SteamCashShopReadsAllClientModes()
    {
        var m0 = SteamCashShop.Read(Hex("00 01 E803000000000000 6400000000000000"));
        Assert.That(m0.Kind, Is.EqualTo(SteamCashShopKind.MeretUpdate));
        Assert.That(m0.ShowMeret, Is.True);
        Assert.That(m0.Meret, Is.EqualTo(1000));
        Assert.That(m0.MeretDelta, Is.EqualTo(100));

        var m1 = SteamCashShop.Read(Hex("01 00 D007000000000000 CEFFFFFFFFFFFFFF"));
        Assert.That(m1.Kind, Is.EqualTo(SteamCashShopKind.RedMeretUpdate));
        Assert.That(m1.ShowRedMeret, Is.False);
        Assert.That(m1.RedMeret, Is.EqualTo(2000));
        Assert.That(m1.RedMeretDelta, Is.EqualTo(-50));

        var m2 = SteamCashShop.Read(Hex("02 01 0A00000000000000 01 1400000000000000"));
        Assert.That(m2.Kind, Is.EqualTo(SteamCashShopKind.BothBalances));
        Assert.That(m2.ShowMeret, Is.True);
        Assert.That(m2.Meret, Is.EqualTo(10));
        Assert.That(m2.ShowRedMeret, Is.True);
        Assert.That(m2.RedMeret, Is.EqualTo(20));

        var m4 = SteamCashShop.Read(Hex("04"));
        Assert.That(m4.Kind, Is.EqualTo(SteamCashShopKind.OpenCashShop));

        var m5 = SteamCashShop.Read(Hex("05 BC4E0000"));
        Assert.That(m5.Kind, Is.EqualTo(SteamCashShopKind.CloseDialog));
        Assert.That(m5.CloseDialogId, Is.EqualTo(0x4EBC));

        var unk = SteamCashShop.Read(Hex("09 DEADBEEF"));
        Assert.That(unk.Kind, Is.EqualTo(SteamCashShopKind.Unknown));

        Assert.Throws<PacketLayoutException>(() => SteamCashShop.Read(Hex("04 00")));
        Assert.Throws<PacketLayoutException>(() => SteamCashShop.Read(Hex("05 BC4E0000 00")));
    }
}

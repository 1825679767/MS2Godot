using Maple2.PacketLib.Tools;
using Ms2.Net;
using Ms2.Net.Packets;
using NUnit.Framework;

namespace Ms2.Net.Tests;

/// <summary>UserSkinColor as CSceneStateGame::OnUserSkinColor (scenestategame.cpp:3239) reads it.</summary>
public class UserSkinColorPacketTests {
    [Test] public void ThePacketIsAnObjectIdAndTwoColours() {
        var w = new ByteWriter();
        w.WriteInt(77); w.WriteInt(0x112233); w.WriteInt(0x445566);
        var c = UserSkinColor.Read(new ByteReader(w.Buffer.AsSpan(0, w.Length).ToArray()));
        Assert.That(c, Is.EqualTo(new UserSkinColor(77, 0x112233, 0x445566)));
        // FUN_141b6dea0 (util.cpp:245): 0xAARRGGBB -> Rgba(B, G, R, A)
        Assert.That(c.Skin, Is.EqualTo(new SkinColor(new Rgba(0x33, 0x22, 0x11, 0), new Rgba(0x66, 0x55, 0x44, 0))));
        Assert.That(UserSkinColor.UnpackRgb(unchecked((int)0xFFAA5511)), Is.EqualTo(new Rgba(0x11, 0x55, 0xAA, 0xFF)));
    }

    [Test] public void TheKmsNumberIsOpcode0x30AndGms2HasNone() {
        Assert.That(ProtocolProfile.Kms2525.Number(Inbound.UserSkinColor), Is.EqualTo((ushort) 0x30));
        Assert.That(ProtocolProfile.Kms2525.Is(0x30, Inbound.UserSkinColor));
        Assert.That(ProtocolProfile.Gms2.Is(0x30, Inbound.UserSkinColor), Is.False);   // 0x30 is UserBattle there
        Assert.That(ProtocolProfile.Gms2.Is(0x31, Inbound.UserSkinColor));
        Assert.That(ProtocolProfile.Gms2.Is(0x30, Inbound.UserBattle));
    }
}

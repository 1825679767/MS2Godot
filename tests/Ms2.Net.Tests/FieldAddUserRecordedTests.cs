using System;
using System.Linq;
using System.Numerics;
using Maple2.PacketLib.Tools;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Net.Replay;
using Ms2.Net.Wire;
using NUnit.Framework;

namespace Ms2.Net.Tests;

/// <summary>
/// Recorded-packet decode and handler-effect tests for FieldAddUser (KMS 0x17, GMS2 0x17;
/// CSceneStateGame::OnAddUser, scenestategame.cpp:11117 -> FieldTracker.Inbound and MyCharacter.Apply).
/// </summary>
public class FieldAddUserRecordedTests
{
    // kms2: 0x17, 1111 bytes (object ID, names, picture URL, account ID, character ID, and 64-bit equip UIDs masked)
    static readonly byte[] KmsFieldAddUser = Convert.FromHexString(
        "010001001111111111111101222222222222220202002A002A000101111111111111110101000000" +
        "C14DC103C14DC1030100000003000000010000000A0000005E0000005E0000000000000000000000" +
        "00009FB7AE610000000094F0AC61000000002C851E00009805460000164400089645460000006D83" +
        "BEFF6D83BEFF47CFB161000000005401000011000000300000000000000000000000000000003800" +
        "2A002A002A002A002A002A002A002A002A002A002A002A002A002A002A002A002A002A002A002A00" +
        "2A002A002A002A002A002A002A002A002A002A002A002A002A002A002A002A002A002A002A002A00" +
        "2A002A002A002A002A002A002A002A002A002A002A002A002A002A002A002A000000000000000000" +
        "00000000000000000000000000000000000000000000000000000000000000000000000000000000" +
        "00000D002A002A002A002A002A002A002A002A002A002A002A002A002A00AD59063F000000000000" +
        "000004000000000000000000F3653D01000000001824B26100000000B50100009692B26100000000" +
        "000000000000000000000000000000000000010000000100000007A9969800010000000001008196" +
        "980001000000000100B3969800010000000000008B96980001000000000100BD9698000100000000" +
        "000095969800010000000000009F969800010000000000000000000000C028C50000964400000000" +
        "000000000000000000235E00000000000000640000006400000064000000640000005E0000000000" +
        "0000640000006400000064000000640000005E000000000000006400000064000000640000006400" +
        "00000000000000000000000000000000000000000000000000010000006D83BEFF6D83BEFF38002A" +
        "002A002A002A002A002A002A002A002A002A002A002A002A002A002A002A002A002A002A002A002A" +
        "002A002A002A002A002A002A002A002A002A002A002A002A002A002A002A002A002A002A002A002A" +
        "002A002A002A002A002A002A002A002A002A002A002A002A002A002A002A0000000000009792B261" +
        "00000000000000004B0000000116010000000006C5789CE3F0C83EC9C0C80002C6C6AC200608FFFF" +
        "FFFFFFF9F31B13194800BE3155FFBD42D2FECBAA9BFEE7606060E062606060661064606360609066" +
        "E067606090611064201940DC860C38504419199520808989418B410BAB190BCD17303041FD2884EC" +
        "473712FD880C40FAC9D2C84896FCD9C5B31998C12C6363464AFCA0AFBFEAFFED569FFFC2C20960F7" +
        "430286C11EB78E063C7274F17B96D65C061630CBD8988912BF6BAA6CFDFFF8F1F7FF4CEC2260BF43" +
        "02942E7E60D8388F8115CC3036661EF034481D3FEDF8BA169CBD417EE2A0C44FC6D6F6FFA51594FF" +
        "F30B89FCE784961D542A2918709614D0848F027E56AF67608738C99873C063891A3E7AD6B909AACB" +
        "D8987B58C411A32FBACB01F6A173AD00010000000000010000000000000000000000000000000000" +
        "000000000000000000000000000000000000000000000000FFFFFF7F000000");

    // gms2: 0x17, 1400 bytes (object ID, names, picture URL, account ID, character ID, and 64-bit equip UIDs masked)
    static readonly byte[] Gms2FieldAddUser = Convert.FromHexString(
        "020002001111111111111101222222222222220204002A002A002A002A0001010000000000000000" +
        "000000004175190341751903AACE00000100000028000000900100003F0000003F00000000000000" +
        "00000000000000000000000000000000000000000000000000000000000000000000000000000000" +
        "0000B1D5FDFFB1D5FDFF7F33795E0000000000000000000000000100000000000000000000000000" +
        "000038002A002A002A002A002A002A002A002A002A002A002A002A002A002A002A002A002A002A00" +
        "2A002A002A002A002A002A002A002A002A002A002A002A002A002A002A002A002A002A002A002A00" +
        "2A002A002A002A002A002A002A002A002A002A002A002A002A002A002A002A002A002A0000000000" +
        "00000000000000000000000000000000000000000000000000000000000000000000000000000000" +
        "00000000000000004FE7B40400000000000000000000000000000000000000000000000004000000" +
        "0000000000000000000000000000D831795E00000000000000000000000000000000000000000000" +
        "0000010000000000000000009001000001280000001B00005BB19E0001000000000000C1B19E0001" +
        "00000000000029B19E0001000000000000D3B19E0001000000000000A1B19E00010000000000010B" +
        "2D3101010000000000003DB19E0001000000000000E7B19E00010000000000010BB19E0001000000" +
        "000000B5B19E000100000000000051B19E00010000000000001FB19E000100000000000197B19E00" +
        "01000000000001012D31010100000000000065B19E00010000000000000FB29E0001000000000000" +
        "BAB19E000100000000000033B19E0001000000000000DDB19E000100000000000101B19E00010000" +
        "00000000ABB19E000100000000000079B19E000100000000000023B29E000100000000000047B19E" +
        "0001000000000000F1B19E0001000000000000BFB19E000100000000000048B19E0001000000000A" +
        "00008DB19E000100000000000005B29E00010000000000016FB19E000100000000000019B29E0001" +
        "00000000000083B19E00010000000000002DB29E0001000000000000FBB19E000100000000000015" +
        "B19E0001000000000000F2B19E000100000000000025B29E000100000000000000C028C400400344" +
        "00001644000000000000000055FF334200233F000000000000006400000064000000640000006400" +
        "00003F00000000000000640000006400000064000000640000003F00000000000000640000006400" +
        "00006400000064000000000000000000000000000000000000000000000000000001000000B1D5FD" +
        "FFB1D5FDFF38002A002A002A002A002A002A002A002A002A002A002A002A002A002A002A002A002A" +
        "002A002A002A002A002A002A002A002A002A002A002A002A002A002A002A002A002A002A002A002A" +
        "002A002A002A002A002A002A002A002A002A002A002A002A002A002A002A002A002A002A002A0000" +
        "000000009133795E00000000000000000000000001E700000000000783789C635F68BE8081910104" +
        "5C5C98185C1982C03C880803C3FFFFFFFFD71857C631900940FA19E80218C992175F329B8109EE7B" +
        "0F2AF87EF39E3DFF6D6F1DFEBF6BCB86FFC20C0C60D367CD9C69875B47833DC38001F2422D456B2E" +
        "03333CD4DC181C290E354D95ADFF1F3FFEFE9F895D049C5E20A60F4EDF336C9CC7C082E47B97219A" +
        "63A8131A7BBEAE656085878633830FC5A1A1AFBFEAFFED569FFFC2C209E09080984E6B80E93B3E54" +
        "79462508606261D082426CE06BF57A063678780450216F0CEDF078D1B989811D1E1EC10C1E540F0F" +
        "2E5234930DA8151E98E6000002126D06000100000000000100000000000000000000000000000000" +
        "00000000000000000000000000000000000000000000000000FFFFFF7F0000000000000000000000");

    static void VerifyFieldAddUser(
        byte[] payload,
        ProtocolProfile profile,
        int expectedObjectId,
        string expectedName,
        Vector3 expectedPosition,
        int expectedHealth,
        long[] expectedEquipUids)
    {
        var decoded = FieldAddUser.Read(new ByteReader(payload), profile);
        Assert.That(decoded.ObjectId, Is.EqualTo(expectedObjectId));
        Assert.That(decoded.User.Name, Is.EqualTo(expectedName));
        Assert.That(decoded.Position, Is.EqualTo(expectedPosition));
        Assert.That(decoded.Stats[0].Health, Is.EqualTo(expectedHealth));
        Assert.That(decoded.Stats[2].Health, Is.EqualTo(expectedHealth));
        Assert.That(decoded.Equips.Select(e => e.Uid).ToArray(), Is.EqualTo(expectedEquipUids));

        var tracker = new FieldTracker { Profile = profile };
        tracker.Inbound(new RawPacket(0x17, payload));

        var snapshot = tracker.Snapshot();
        Assert.That(snapshot.Count, Is.EqualTo(1));
        Assert.That(snapshot[0].ObjectId, Is.EqualTo(expectedObjectId));
        Assert.That(snapshot[0].Name, Is.EqualTo(expectedName));
        Assert.That(snapshot[0].IsSelf, Is.False);
        Assert.That(snapshot[0].Position, Is.EqualTo(expectedPosition));

        Assert.That(tracker.Events.TryDequeue(out var ev), Is.True);
        var added = ev as UserAddedEvent;
        Assert.That(added, Is.Not.Null);
        Assert.That(added.IsSelf, Is.False);
        Assert.That(added.User.ObjectId, Is.EqualTo(expectedObjectId));

        var me = new MyCharacter();
        int changed = 0;
        me.Changed += () => changed++;
        me.Apply(decoded);

        Assert.That(me.ObjectId, Is.EqualTo(expectedObjectId));
        Assert.That(me.User.Name, Is.EqualTo(expectedName));
        Assert.That(me.Equips.Select(e => e.Uid).ToArray(), Is.EqualTo(expectedEquipUids));
        Assert.That(me.Stats0[PlayerStat.Health], Is.EqualTo(expectedHealth));
        Assert.That(me.Stats2[PlayerStat.Health], Is.EqualTo(expectedHealth));
        Assert.That(me.Dead, Is.False);
        Assert.That(changed, Is.EqualTo(1));
    }

    [Test]
    public void KmsFieldAddUserPopulatesFieldTrackerAndMyCharacter()
        => VerifyFieldAddUser(
            KmsFieldAddUser,
            ProtocolProfile.Kms2525,
            expectedObjectId: 65_537,
            expectedName: "**",
            expectedPosition: new Vector3(0.0f, -2700.0f, 1200.0f),
            expectedHealth: 94,
            expectedEquipUids: new[]
            {
                0x3333_0000_0000_0001L, 0x3333_0000_0000_0002L, 0x3333_0000_0000_0003L, 0x3333_0000_0000_0004L,
                0x3333_0000_0000_0005L, 0x3333_0000_0000_0006L, 0x3333_0000_0000_0007L, 0x3333_0000_0000_0008L,
            });

    [Test]
    public void Gms2FieldAddUserPopulatesFieldTrackerAndMyCharacter()
        => VerifyFieldAddUser(
            Gms2FieldAddUser,
            ProtocolProfile.Gms2,
            expectedObjectId: 131_074,
            expectedName: "****",
            expectedPosition: new Vector3(-675.0f, 525.0f, 600.0f),
            expectedHealth: 63,
            expectedEquipUids: new[]
            {
                0x4444_0000_0000_0001L, 0x4444_0000_0000_0002L, 0x4444_0000_0000_0003L, 0x4444_0000_0000_0004L,
                0x4444_0000_0000_0005L, 0x4444_0000_0000_0006L, 0x4444_0000_0000_0007L,
            });

    /// <summary>
    /// The PvP info after the revival fields (GetPvPInfo()->ReadPointTeamMode: i32 point, u8 team, u8 mode, scenestategame.cpp:11282)
    /// and the team byte after the premium time and an i32 (PCBase::FUN_141678340, :11289), the name tag's team symbols' inputs:
    /// the recorded frames (no pet) with those bytes set, counted from the end (GMS2 has its two extra ints before the wedding state).
    /// </summary>
    [TestCase(false)]
    [TestCase(true)]
    public void PvpInfoAndTeamByteReadIntoTheRecordAndMyCharacter(bool gms) {
        var payload = (byte[]) (gms ? Gms2FieldAddUser : KmsFieldAddUser).Clone();
        var profile = gms ? ProtocolProfile.Gms2 : ProtocolProfile.Kms2525;
        int extra = gms ? 8 : 0, l = payload.Length;
        Assert.That(FieldAddUser.Read(new ByteReader(payload), profile).HasPet, Is.False);
        BitConverter.GetBytes(0xca).CopyTo(payload, l - 33 - extra);
        payload[l - 29 - extra] = 2; payload[l - 28 - extra] = 3; payload[l - 3 - extra] = 1;
        var decoded = FieldAddUser.Read(new ByteReader(payload), profile);
        Assert.That((decoded.PvpPoint, decoded.PvpTeam, decoded.PvpMode, decoded.Team), Is.EqualTo((0xca, (byte) 2, (byte) 3, (byte) 1)));
        var me = new MyCharacter();
        me.Apply(decoded);
        Assert.That((me.PvpPoint, me.PvpMode, me.Team), Is.EqualTo((0xca, (byte) 3, (byte) 1)));
    }

    /// <summary>The i32 between the premium time and the team byte is the stand cell (PCBase::FUN_141678300 = m_unk_af4,
    /// scenestategame.cpp:11288), which a glide takes its start height from.</summary>
    [TestCase(false)]
    [TestCase(true)]
    public void TheStandCellIntIsReadIntoTheRecord(bool gms) {
        var payload = (byte[]) (gms ? Gms2FieldAddUser : KmsFieldAddUser).Clone();
        var profile = gms ? ProtocolProfile.Gms2 : ProtocolProfile.Kms2525;
        int extra = gms ? 8 : 0, l = payload.Length;
        BitConverter.GetBytes(20 << 16).CopyTo(payload, l - 7 - extra);
        payload[l - 3 - extra] = 1;
        var decoded = FieldAddUser.Read(new ByteReader(payload), profile);
        Assert.That((decoded.StandCell, decoded.Team), Is.EqualTo((20 << 16, (byte) 1)));
    }

    /// <summary>The i64 after the death count is proxy.m_50, the dungeon entry's end, which CMyCharacter::SetExpireAndUpdateTimer takes
    /// (scenestategame.cpp:11296); the times after it stay where they were.</summary>
    [TestCase(false)]
    [TestCase(true)]
    public void TheDungeonExpireTimeReadsIntoTheRecordAndMyCharacter(bool gms) {
        var payload = (byte[]) (gms ? Gms2FieldAddUser : KmsFieldAddUser).Clone();
        var profile = gms ? ProtocolProfile.Gms2 : ProtocolProfile.Kms2525;
        var plain = FieldAddUser.Read(new ByteReader(payload), profile);
        Assert.That(plain.User.DungeonExpire, Is.EqualTo(0));
        int at = 4 + 16 + 2 + 2 * plain.User.Name.Length + 2 + 12 + 12 + 4 + 8 + 8 + 2;
        BitConverter.GetBytes(1_700_000_600L).CopyTo(payload, at);
        var decoded = FieldAddUser.Read(new ByteReader(payload), profile);
        Assert.That(decoded.User.DungeonExpire, Is.EqualTo(1_700_000_600L));
        Assert.That((decoded.User.StorageCooldown, decoded.User.DeathCount, decoded.User.HpCurrent),
            Is.EqualTo((plain.User.StorageCooldown, plain.User.DeathCount, plain.User.HpCurrent)));
        var me = new MyCharacter();
        var set = new System.Collections.Generic.List<long>();
        me.DungeonExpireSet += set.Add;
        me.Apply(decoded);
        Assert.That((me.DungeonExpire, set.Single()), Is.EqualTo((1_700_000_600L, 1_700_000_600L)));
        me.SetDungeonExpire(0);
        Assert.That(set, Is.EqualTo(new[] { 1_700_000_600L, 0L }), "0 is told as well: it takes the icon away");
        me.SetDungeonExpire(5);
        me.ClearDungeonExpire();
        Assert.That((me.DungeonExpire, set.Count), Is.EqualTo((0L, 3)), "the server enter's clear is silent");
    }
}

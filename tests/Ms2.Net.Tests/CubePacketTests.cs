using Maple2.PacketLib.Tools;
using Ms2.Net.Packets;
using NUnit.Framework;

namespace Ms2.Net.Tests;

public class CubePacketTests
{
    static ByteReader Reader(Action<ByteWriter> write)
    {
        var w = new ByteWriter();
        write(w);
        return new ByteReader(w.Buffer.AsSpan(0, w.Length).ToArray());
    }

    [Test]
    public void OpcodesMatchClientTable()
    {
        // commonfiles/opcodes.h:113 RecvOp::ResponseCube = 0x0069; SendOp::RequestCube = 0x0037
        Assert.That((ushort)Inbound.ResponseCube, Is.EqualTo(0x0069));
        Assert.That((ushort)Outbound.RequestCube, Is.EqualTo(0x0037));
    }

    [Test]
    public void HeldItemReleaseIsRequestCubeWithOnlyMode12()
    {
        // PC::SendRequestCube (pc.cpp:1929-1937): WriteUInt8(0x12) and nothing else
        var p = new HeldItemReleaseRequest();
        var w = new ByteWriter();
        p.Write(w);
        Assert.That(p.Op, Is.EqualTo(Outbound.RequestCube));
        Assert.That(w.Buffer.AsSpan(0, w.Length).ToArray(), Is.EqualTo(new byte[] { 0x12 }));
    }

    [Test]
    public void WeaponPullIsRequestCubeWithMode11AndTheCellKey()
    {
        // PullObjectWeaponAction::vfunc_2 (actionkeyobject.cpp:1944-1948): Encode1(0x11), Encode4(FUN_1408a03c0(cell))
        var p = new WeaponPullRequest(0x030a05);
        var w = new ByteWriter();
        p.Write(w);
        Assert.That(p.Op, Is.EqualTo(Outbound.RequestCube));
        Assert.That(w.Buffer.AsSpan(0, w.Length).ToArray(), Is.EqualTo(new byte[] { 0x11, 0x05, 0x0a, 0x03, 0x00 }));
    }

    [Test]
    public void ResponseCubeMode1bReadsTheAwayCubesKeysAndTicks()
    {
        // OnResponseCube 0x1b (scenestategame.cpp:10195-10206): i32 count, then i32 cube key and i32 tick per cube
        var m = ResponseCubeAwayCubes.Read(Reader(w =>
        {
            w.WriteByte(0x1b); w.WriteInt(2);
            w.WriteInt(0x020a01); w.WriteInt(123456);
            w.WriteInt(0x030b02); w.WriteInt(-5);
        }));
        Assert.That(m, Is.Not.Null);
        Assert.That(m.Cubes, Is.EqualTo(new[] { (0x020a01, 123456), (0x030b02, -5) }));
        Assert.That(ResponseCubeAwayCubes.Read(Reader(w => { w.WriteByte(0x1b); w.WriteInt(0); }))!.Cubes, Is.Empty);
        // a count past the body (or a negative one, read unsigned) is refused, not allocated
        Assert.That(ResponseCubeAwayCubes.Read(Reader(w => { w.WriteByte(0x1b); w.WriteInt(3); w.WriteInt(1); w.WriteInt(2); })), Is.Null);
        Assert.That(ResponseCubeAwayCubes.Read(Reader(w => { w.WriteByte(0x1b); w.WriteInt(-1); })), Is.Null);
        Assert.That(ResponseCubeAwayCubes.Read(Reader(w => { w.WriteByte(0x11); w.WriteInt(0); })), Is.Null);
    }

    [Test]
    public void ResponseCubeMode12ReadsErrorThenId()
    {
        // OnResponseCube (scenestategame.cpp:9876) u8 mode; case 0x12 (:10176-10192): u8 error, i32 id
        var ok = ResponseCubeHeldItem.Read(Reader(w => { w.WriteByte(0x12); w.WriteByte(0); w.WriteInt(1234); }));
        Assert.That(ok, Is.EqualTo(new ResponseCubeHeldItem(0x12, 0, 1234)));
        var err = ResponseCubeHeldItem.Read(Reader(w => { w.WriteByte(0x12); w.WriteByte(3); w.WriteInt(77); }));
        Assert.That(err, Is.EqualTo(new ResponseCubeHeldItem(0x12, 3, 77)));
        Assert.That(ResponseCubeHeldItem.Read(Reader(w => { w.WriteByte(0x10); w.WriteByte(0); w.WriteInt(1); })), Is.Null);
    }

    [Test]
    public void ResponseCubeMode11ReadsFourIntsOnSuccessAndTheCharacterOnError()
    {
        // case 0x11 (scenestategame.cpp:10145-10167): u8 error; error 0: i32 id, i32 cube key, i32 item id, i32 value;
        // else i32 the character id
        var ok = ResponseCubeHeldItem.Read(Reader(w => { w.WriteByte(0x11); w.WriteByte(0); w.WriteInt(5); w.WriteInt(9); w.WriteInt(30000001); w.WriteInt(-2); }));
        Assert.That(ok, Is.EqualTo(new ResponseCubeHeldItem(0x11, 0, 5, 9, 30000001, -2)));
        var err = ResponseCubeHeldItem.Read(Reader(w => { w.WriteByte(0x11); w.WriteByte(4); w.WriteInt(77); }));
        Assert.That(err, Is.EqualTo(new ResponseCubeHeldItem(0x11, 4, 77)));
    }

    static byte[] Bytes(Action<ByteWriter> write)
    {
        var w = new ByteWriter();
        write(w);
        return w.Buffer.AsSpan(0, w.Length).ToArray();
    }

    // CUgcItemLook::Read (ugcdef.cpp:1551): i64, str, str, u8, i32, i64, i64, str, i64, str, u8
    static void WriteLook(ByteWriter w, string url, byte state)
    {
        w.WriteLong(900); w.WriteUnicodeString("f"); w.WriteUnicodeString("n"); w.WriteByte(3);
        w.WriteInt(-7); w.WriteLong(11); w.WriteLong(12);
        w.WriteUnicodeString("a"); w.WriteLong(13); w.WriteUnicodeString(url); w.WriteByte(state);
    }

    [Test]
    public void SetCraftModeIsRecvOp68()
    {
        // commonfiles/opcodes.h:112 RecvOp::SetCraftMode = 0x0068
        Assert.That((ushort)Inbound.SetCraftMode, Is.EqualTo(0x0068));
    }

    [Test]
    public void SetCraftModeOffReadsOnlyTheIdAndTheMode()
    {
        // OnSetCraftMode (scenestategame.cpp:7829-7844): i32 id, u8 mode; mode 0 reads nothing more
        var m = SetCraftMode.Read(Reader(w => { w.WriteInt(41); w.WriteByte(0); }));
        Assert.That(m, Is.EqualTo(new SetCraftMode(41, 0, null, 0)));
        Assert.Throws<PacketLayoutException>(() => SetCraftMode.Read(Reader(w => { w.WriteInt(41); w.WriteByte(0); w.WriteInt(2); })));
    }

    [Test]
    public void SetCraftModeOnReadsTheCubeItemThenTheCraftMode()
    {
        // :7836-7840: CubeItemInfo(packet) (ugcmapoptions.cpp:181) then i32 the craft mode
        var m = SetCraftMode.Read(Reader(w =>
        {
            w.WriteInt(41); w.WriteByte(2);
            w.WriteInt(50400001); w.WriteLong(77); w.WriteLong(1); w.WriteByte(0);
            w.WriteInt(2);
        }));
        Assert.That((m.Id, m.CubeMode, m.CraftMode), Is.EqualTo((41, (byte)2, 2)));
        Assert.That((m.Item.ItemId, m.Item.InstanceId, m.Item.Count, m.Item.Look), Is.EqualTo((50400001, 77L, 1L, (UgcLook)null)));

        var withLook = SetCraftMode.Read(Reader(w =>
        {
            w.WriteInt(41); w.WriteByte(1);
            w.WriteInt(50400001); w.WriteLong(77); w.WriteLong(1); w.WriteByte(1); WriteLook(w, "u", 2);
            w.WriteInt(3);
        }));
        Assert.That(withLook.CraftMode, Is.EqualTo(3));
        Assert.That((withLook.Item.Look.Uid, withLook.Item.Look.Value34, withLook.Item.Look.AccountId, withLook.Item.Look.CharacterId, withLook.Item.Look.State),
            Is.EqualTo((900L, -7, 11L, 12L, (byte)2)));
    }

    [Test]
    public void CubeItemInfoWritesWhatItReads()
    {
        // CubeItemInfo::FUN_1408b39c0 (ugcmapoptions.cpp:170) and CUgcItemLook::Write (ugcdef.cpp:1522) mirror the readers
        byte[] plain = Bytes(w => { w.WriteInt(50400001); w.WriteLong(77); w.WriteLong(1); w.WriteByte(0); });
        Assert.That(Bytes(CubeItemInfo.Read(new ByteReader(plain)).Write), Is.EqualTo(plain));
        byte[] looked = Bytes(w => { w.WriteInt(50400001); w.WriteLong(77); w.WriteLong(1); w.WriteByte(1); WriteLook(w, "u", 2); });
        Assert.That(Bytes(CubeItemInfo.Read(new ByteReader(looked)).Write), Is.EqualTo(looked));
    }

    [Test]
    public void IsSameItemComparesTheItemIdThenTheUploadedLook()
    {
        // CubeItemInfo::IsSameItem (@0x1408b38c0, ugcmapoptions.cpp:142-166)
        static CubeItemInfo I(int id, long uid = 0) => new() { ItemId = id, Look = uid == 0 ? null : new UgcLook { Uid = uid } };
        Assert.That(I(7).IsSameItem(null), Is.False);
        Assert.That(I(7).IsSameItem(I(7)), Is.True);
        Assert.That(I(7).IsSameItem(I(8)), Is.False);
        Assert.That(new CubeItemInfo().IsSameItem(new CubeItemInfo()), Is.True, "two cleared items");
        Assert.That(I(7).IsSameItem(I(7, 5)), Is.False, "only the other has a look");
        Assert.That(I(7, 5).IsSameItem(I(7)), Is.False, "only this one has a look");
        Assert.That(I(7, 5).IsSameItem(I(7, 5)), Is.True);
        Assert.That(I(7, 5).IsSameItem(I(7, 6)), Is.False);
        Assert.That(I(7, 5).IsSameItem(I(8, 5)), Is.False);
        Assert.That(I(7).IsSameItem(new CubeItemInfo { ItemId = 7, Look = new UgcLook() }), Is.True, "a look with uid 0 is no uploaded look");
    }

    [Test]
    public void ALookInState1WritesAnEmptyUrl()
    {
        // CUgcItemLook::Write (ugcdef.cpp:1532-1538): m_n60 == 1 writes "" for the url
        var look = new CubeItemInfo { ItemId = 1, Look = new UgcLook { Url = "u", State = 1 } };
        byte[] got = Bytes(look.Write);
        byte[] want = Bytes(w =>
        {
            w.WriteInt(1); w.WriteLong(0); w.WriteLong(0); w.WriteByte(1);
            w.WriteLong(0); w.WriteUnicodeString(""); w.WriteUnicodeString(""); w.WriteByte(0);
            w.WriteInt(0); w.WriteLong(0); w.WriteLong(0);
            w.WriteUnicodeString(""); w.WriteLong(0); w.WriteUnicodeString(""); w.WriteByte(1);
        });
        Assert.That(got, Is.EqualTo(want));
    }

    [Test]
    public void HousingGradeIsReadForTheOwnAccountOnly()
    {
        // scenestategame.cpp:10560-10574: i64 account; own: i64 time, i64 grade (u16), i64 exp, i32 n, n i32
        var mine = ResponseCubeHousingGrade.Read(Reader(w =>
        {
            w.WriteLong(42); w.WriteLong(1700000000); w.WriteLong(0x10005); w.WriteLong(900);
            w.WriteInt(3); w.WriteInt(2); w.WriteInt(4); w.WriteInt(2);
        }), 42);
        Assert.That((mine.Mine, mine.DayChangeTime, mine.Grade, mine.Exp), Is.EqualTo((true, 1700000000L, (ushort)5, 900L)));
        Assert.That(mine.RewardedGrades, Is.EqualTo(new[] { 2, 4, 2 }));
        // another account: the client returns after the id, so the rest is left unread
        var other = ResponseCubeHousingGrade.Read(Reader(w => { w.WriteLong(41); w.WriteLong(1); w.WriteLong(2); }), 42);
        Assert.That(other.Mine, Is.False);
        Assert.That(other.RewardedGrades, Is.Empty);
    }

    [Test]
    public void HomeInfoReadsTheClientsNineFieldsInOrder()
    {
        // ugcmapoptions.cpp:291: i32 x4, string, i64 x2, u8 result, u8 open type
        var m = ResponseCubeHomeInfo.Read(Reader(w =>
        {
            w.WriteInt(7); w.WriteInt(11); w.WriteInt(-2); w.WriteInt(5); w.WriteUnicodeString("Home");
            w.WriteLong(0x123456789AL); w.WriteLong(-9); w.WriteByte(1); w.WriteByte(2);
        }));
        Assert.That(m, Is.EqualTo(new ResponseCubeHomeInfo(7, 11, -2, 5, "Home", 0x123456789AL, -9, 1, 2)));
    }

    [Test]
    public void Gms2HomeInfoHasAnIntAfterField24AndNoOpenType()
    {
        // GMS2: i32 x4, i32, string, i64 x2, u8 result
        var m = ResponseCubeHomeInfo.Read(Reader(w =>
        {
            w.WriteInt(7); w.WriteInt(62000000); w.WriteInt(2010002); w.WriteInt(5); w.WriteInt(2003); w.WriteUnicodeString("Home");
            w.WriteLong(0x5EE54964L); w.WriteLong(-9); w.WriteByte(1);
        }), ProtocolProfile.Gms2);
        Assert.That(m, Is.EqualTo(new ResponseCubeHomeInfo(7, 62000000, 2010002, 5, "Home", 0x5EE54964L, -9, 1, 0) { House = 2003 }), "the int is the house number");
    }

    [TestCase("gms2")]
    [TestCase("kms2")]
    public void EveryRecordedHomeInfoReadsToTheEnd(string set)
    {
        // the field entry's 0x14 in every live-server recording reads in its profile's layout with nothing left over; the
        // debug client recording (owner object 10000001, the home named "Unknown") is no live server's and has a third layout
        var profile = set == "gms2" ? ProtocolProfile.Gms2 : ProtocolProfile.Kms2525;
        int seen = 0;
        foreach (var (file, data) in Gms2Sniffs.Inbound(set, profile.Number(Inbound.ResponseCube)))
        {
            if (data.Length == 0 || data[0] != ResponseCubeHomeInfo.Mode || file == "kmsdebug client.msb") continue;
            seen++;
            var r = new ByteReader(data);
            r.ReadByte();
            var m = ResponseCubeHomeInfo.Read(r, profile);
            Assert.That(m.PlotId, Is.EqualTo(62000000), file);
        }
        Assert.That(seen, Is.GreaterThan(0));
    }

    [Test]
    public void HomeInfoRefusesATrailingByte()
    {
        Assert.That(() => ResponseCubeHomeInfo.Read(Reader(w =>
        {
            w.WriteInt(1); w.WriteInt(1); w.WriteInt(1); w.WriteInt(1); w.WriteUnicodeString("");
            w.WriteLong(1); w.WriteLong(1); w.WriteByte(0); w.WriteByte(0); w.WriteByte(0);
        })), Throws.Exception);
    }

    [Test]
    public void HouseOwnerReadsFourLongs()
    {
        // :10590-10597: four i64, read before the account check
        var m = ResponseCubeHouseOwner.Read(Reader(w => { w.WriteLong(42); w.WriteLong(77); w.WriteLong(-3); w.WriteLong(9); }));
        Assert.That(m, Is.EqualTo(new ResponseCubeHouseOwner(42, 77, -3, 9)));
    }

    [Test]
    public void OwnerTrophiesReadAShortGradeAndPairs()
    {
        // :10746-10757: i16 grade, i32 n, n (i32 id, i32 level)
        var m = ResponseCubeOwnerTrophies.Read(Reader(w =>
        {
            w.WriteShort(6); w.WriteInt(2); w.WriteInt(2300); w.WriteInt(1); w.WriteInt(2301); w.WriteInt(3);
        }));
        Assert.That(m.OwnerGrade, Is.EqualTo(6));
        Assert.That(m.Trophies, Is.EqualTo(new[] { (2300, 1), (2301, 3) }));
        Assert.That(ResponseCubeOwnerTrophies.Read(Reader(w => { w.WriteShort(1); w.WriteInt(0); })).Trophies, Is.Empty);
    }

    static void WriteItem(ByteWriter w, int id, long uid) { w.WriteInt(id); w.WriteLong(uid); w.WriteLong(1); w.WriteByte(0); }

    static void WritePlaced(ByteWriter w, byte mode, int cell, byte noticeFlag)
    {
        w.WriteByte(mode); w.WriteByte(0); w.WriteInt(3); w.WriteInt(1234);
        if (mode == ResponseCubePlace.ModePlace) { w.WriteInt(5); w.WriteInt(2); }
        w.WriteInt(cell); w.WriteLong(99); WriteItem(w, 50100001, 7); w.WriteByte(1); w.WriteFloat(90f); w.WriteInt(11);
        if (mode != ResponseCubePlace.ModePlace) return;
        w.WriteByte(noticeFlag);
        if (noticeFlag == 1) { w.WriteUnicodeString("n"); w.WriteByte(4); }
    }

    [Test]
    public void APlaceAnswerReadsItsCubeAndOnlyAFlagOfOneHasANotice()
    {
        // CSceneStateGame::OnResponseCube 0xa (scenestategame.cpp:9984-10011): i32, i32 pc id, i32 group, i32 floor, i32 cell,
        // i64, CubeItemInfo, u8, f32, i32, u8 flag; only 1 is followed by a string and a u8
        var m = ResponseCubePlace.Read(Reader(w => WritePlaced(w, 0xa, 0x00fe0103, 1)));
        Assert.That((m.Mode, m.Error, m.CharacterId, m.Group, m.Floor, m.Cell, m.Owner), Is.EqualTo(((byte)0xa, (byte)0, 1234, 5, 2, 0x00fe0103, 99L)));
        Assert.That((m.Item.ItemId, m.Item.InstanceId, m.Liftable, m.Rotation, m.House), Is.EqualTo((50100001, 7L, true, 90f, 11)));
        Assert.That((m.NoticeText != null, m.NoticeType), Is.EqualTo((true, (byte)4)));
        foreach (byte flag in new byte[] { 0, 2 })
        {
            var plain = ResponseCubePlace.Read(Reader(w => WritePlaced(w, 0xa, 1, flag)));
            Assert.That((plain.NoticeText, plain.NoticeType), Is.EqualTo(((string)null, (byte)0)), $"flag {flag}");
        }
        Assert.That(() => ResponseCubePlace.Read(Reader(w => { WritePlaced(w, 0xa, 1, 0); w.WriteByte(0); })), Throws.Exception);   // ExpectEnd
    }

    [Test]
    public void AReplaceAnswerHasNoGroupFloorOrNotice()
    {
        // 0xf (:10102-10121): i32, i32 pc id, i32 cell, i64, CubeItemInfo, u8, f32, i32
        var m = ResponseCubePlace.Read(Reader(w => WritePlaced(w, 0xf, 0x020001, 0)));
        Assert.That((m.Mode, m.CharacterId, m.Cell, m.Item.ItemId, m.House, m.Group, m.Floor), Is.EqualTo(((byte)0xf, 1234, 0x020001, 50100001, 11, 0, 0)));
    }

    [Test]
    public void APlaceErrorIsTwoIntsAndOtherModesAreNotPlaceAnswers()
    {
        // :10012-10014 and :10122-10124: an error answer is i32, i32 pc id
        foreach (byte mode in new byte[] { 0xa, 0xf })
        {
            var m = ResponseCubePlace.Read(Reader(w => { w.WriteByte(mode); w.WriteByte(6); w.WriteInt(0); w.WriteInt(77); }));
            Assert.That(m, Is.EqualTo(new ResponseCubePlace(mode, 6, 77)));
        }
        Assert.That(ResponseCubePlace.Read(Reader(w => { w.WriteByte(0x11); w.WriteByte(0); })), Is.Null);
    }

    [Test]
    public void TheRemoveAnswerReadsTheCellAndTheKeepByte()
    {
        // scenestategame.cpp:10037-10054: u8 0xc, u8 error 0, i32, i32 pc id, i32 packed cell, u8 keep (== 1). The fields of
        // the Knight tutorial's consumed cube (pc 5788958, cell 655105 = 0x000a0001, keep byte 0)
        var m = ResponseCubeRemove.Read(Reader(w => { w.WriteByte(0xc); w.WriteByte(0); w.WriteInt(5788958); w.WriteInt(5788958); w.WriteInt(655105); w.WriteByte(0); }));
        Assert.That(m, Is.EqualTo(new ResponseCubeRemove(0, 5788958, 655105, false)));
        var keep = ResponseCubeRemove.Read(Reader(w => { w.WriteByte(0xc); w.WriteByte(0); w.WriteInt(0); w.WriteInt(1); w.WriteInt(2); w.WriteByte(1); }));
        Assert.That(keep.Keep, Is.True);
        var two = ResponseCubeRemove.Read(Reader(w => { w.WriteByte(0xc); w.WriteByte(0); w.WriteInt(0); w.WriteInt(1); w.WriteInt(2); w.WriteByte(2); }));
        Assert.That(two.Keep, Is.False, "only a byte of 1 keeps (:10044)");
        Assert.That(() => ResponseCubeRemove.Read(Reader(w => { w.WriteByte(0xc); w.WriteByte(0); w.WriteInt(0); w.WriteInt(1); w.WriteInt(2); w.WriteByte(0); w.WriteByte(0); })), Throws.Exception);   // ExpectEnd
    }

    [Test]
    public void TheRemoveErrorIsTwoIntsAndOtherModesAreNotRemoves()
    {
        // :10057-10059: an error answer is i32, i32 pc id
        var m = ResponseCubeRemove.Read(Reader(w => { w.WriteByte(0xc); w.WriteByte(9); w.WriteInt(0); w.WriteInt(77); }));
        Assert.That(m, Is.EqualTo(new ResponseCubeRemove(9, 77)));
        Assert.That(ResponseCubeRemove.Read(Reader(w => { w.WriteByte(0xa); w.WriteByte(0); })), Is.Null);
    }

    [Test]
    public void ResponseCubeRotateReadsCellAndRotation()
    {
        // OnResponseCube 0xe (scenestategame.cpp:10073-10091): u8 error 0, i32, i32 character, i32 cell, f32 rotation
        var r = Reader(w => { w.WriteByte(0); w.WriteInt(0); w.WriteInt(77); w.WriteInt(655105); w.WriteFloat(90f); });
        Assert.That(ResponseCubeRotate.Read(r), Is.EqualTo(new ResponseCubeRotate(0, 77, 655105, 90f)));
        // an error (:10092-10104): i32, i32 character only
        Assert.That(ResponseCubeRotate.Read(Reader(w => { w.WriteByte(4); w.WriteInt(0); w.WriteInt(77); })), Is.EqualTo(new ResponseCubeRotate(4, 77)));
        Assert.That(() => ResponseCubeRotate.Read(Reader(w => { w.WriteByte(4); w.WriteInt(0); w.WriteInt(77); w.WriteByte(0); })), Throws.Exception);
    }

    [Test]
    public void ResponseCubeResizeReadsTheModesValues()
    {
        // :10411-10550: 0x25 / 0x26 area, 0x2c / 0x2d height, 0x3e area then height; an error carries no value
        Assert.That(ResponseCubeResize.Read(Reader(w => { w.WriteByte(0); w.WriteByte(8); }), 0x25), Is.EqualTo(new ResponseCubeResize(0x25, 0, 8, null)));
        Assert.That(ResponseCubeResize.Read(Reader(w => { w.WriteByte(0); w.WriteByte(8); }), 0x26), Is.EqualTo(new ResponseCubeResize(0x26, 0, 8, null)));
        Assert.That(ResponseCubeResize.Read(Reader(w => { w.WriteByte(0); w.WriteByte(6); }), 0x2c), Is.EqualTo(new ResponseCubeResize(0x2c, 0, null, 6)));
        Assert.That(ResponseCubeResize.Read(Reader(w => { w.WriteByte(0); w.WriteByte(6); }), 0x2d), Is.EqualTo(new ResponseCubeResize(0x2d, 0, null, 6)));
        Assert.That(ResponseCubeResize.Read(Reader(w => { w.WriteByte(0); w.WriteByte(12); w.WriteByte(7); }), 0x3e), Is.EqualTo(new ResponseCubeResize(0x3e, 0, 12, 7)));
        Assert.That(ResponseCubeResize.Read(Reader(w => { w.WriteByte(3); }), 0x3e), Is.EqualTo(new ResponseCubeResize(0x3e, 3, null, null)));
        Assert.That(ResponseCubeResize.Read(Reader(w => { w.WriteByte(0); }), 0x27), Is.Null);
    }

    [Test]
    public void LoadCubesModeZeroReadsEachCubeAndItsNotice()
    {
        // commonfiles/opcodes.h:114 RecvOp::LoadCubes = 0x006A; OnLoadCubes (scenestategame.cpp:10857-10897) mode 0:
        // u8 state, i32 n, per cube i32 cell, i64 owner, CubeItemInfo, i32, i32, u8, f32, i32, u8 notice flag (1: text, u8 type)
        Assert.That((ushort)Inbound.LoadCubes, Is.EqualTo(0x006A));
        var m = LoadCubes.Read(Reader(w =>
        {
            w.WriteByte(0); w.WriteByte(2); w.WriteInt(2);
            w.WriteInt(0x00ff0102); w.WriteLong(77);
            w.WriteInt(50100001); w.WriteLong(9); w.WriteLong(1); w.WriteByte(0);
            w.WriteInt(3); w.WriteInt(4); w.WriteByte(1); w.WriteFloat(90f); w.WriteInt(5); w.WriteByte(0);
            w.WriteInt(0x00000003); w.WriteLong(78);
            w.WriteInt(50100002); w.WriteLong(10); w.WriteLong(1); w.WriteByte(0);
            w.WriteInt(0); w.WriteInt(0); w.WriteByte(0); w.WriteFloat(0f); w.WriteInt(0); w.WriteByte(1);
            w.WriteUnicodeString("x"); w.WriteByte(6);
        }));
        Assert.That(m, Is.Not.Null);
        Assert.That((m.FloorState, m.Cubes.Count), Is.EqualTo(((byte)2, 2)));
        var a = m.Cubes[0];
        Assert.That((a.Cell, a.Owner, a.Item.ItemId, a.Item.InstanceId, a.Group, a.Floor, a.Liftable, a.Rotation, a.House, a.NoticeText),
            Is.EqualTo((0x00ff0102, 77L, 50100001, 9L, 3, 4, true, 90f, 5, (string)null)));
        var b = m.Cubes[1];
        Assert.That((b.Cell, b.Item.ItemId, b.NoticeText != null, b.NoticeType), Is.EqualTo((3, 50100002, true, (byte)6)));
        Assert.That(LoadCubes.Read(Reader(w => { w.WriteByte(1); w.WriteInt(0); })), Is.Null);
    }

    [Test]
    public void LoadCubesModesOneToThreeReadThePlotStatesOwnersAndSaleStates()
    {
        // OnLoadCubes (scenestategame.cpp:10902-10944): i32 n, then mode 1: i32 plot, u8 state; mode 2: i32 plot,
        // i32 block, unicode name, i64 owner id; mode 3: i32 plot, i32 block, u8 state, i64 value
        var m1 = LoadCubesPlots.Read(Reader(w => { w.WriteByte(1); w.WriteInt(2); w.WriteInt(7); w.WriteByte(1); w.WriteInt(-3); w.WriteByte(0); }));
        Assert.That((m1.Mode, m1.States.Count, m1.Owners.Count, m1.Sales.Count), Is.EqualTo(((byte)1, 2, 0, 0)));
        Assert.That(m1.States, Is.EqualTo(new[] { (7, (byte)1), (-3, (byte)0) }));

        var m2 = LoadCubesPlots.Read(Reader(w =>
        {
            w.WriteByte(2); w.WriteInt(1);
            w.WriteInt(4); w.WriteInt(101); w.WriteUnicodeString("o"); w.WriteLong(0x1_0000_0002);
        }));
        Assert.That((m2.Mode, m2.States.Count, m2.Owners.Count, m2.Sales.Count), Is.EqualTo(((byte)2, 0, 1, 0)));
        Assert.That(m2.Owners[0], Is.EqualTo(new LoadCubesPlots.PlotOwner(4, 101, "o", 0x1_0000_0002)));

        var m3 = LoadCubesPlots.Read(Reader(w =>
        {
            w.WriteByte(3); w.WriteInt(1);
            w.WriteInt(5); w.WriteInt(102); w.WriteByte(2); w.WriteLong(-9);
        }));
        Assert.That((m3.Mode, m3.States.Count, m3.Owners.Count, m3.Sales.Count), Is.EqualTo(((byte)3, 0, 0, 1)));
        Assert.That(m3.Sales[0], Is.EqualTo(new LoadCubesPlots.PlotSale(5, 102, 2, -9)));

        // mode 0 is LoadCubes', and the switch has no default (:10944): neither is read here
        Assert.That(LoadCubesPlots.Read(Reader(w => { w.WriteByte(0); w.WriteByte(0); w.WriteInt(0); })), Is.Null);
        Assert.That(LoadCubesPlots.Read(Reader(w => { w.WriteByte(4); w.WriteInt(0); })), Is.Null);
    }

    [Test]
    public void SelectUidReadsTheClientsUid()
    {
        // scenestategame.cpp:10699-10706: i64 the uid, nothing after it
        Assert.That(ResponseCubeSelectUid.Read(Reader(w => w.WriteLong(0x1122334455667788))), Is.EqualTo(new ResponseCubeSelectUid(0x1122334455667788)));
        Assert.That(() => ResponseCubeSelectUid.Read(Reader(w => { w.WriteLong(5); w.WriteByte(0); })), Throws.Exception);
    }

    [Test]
    public void RowSwitchAndLevelReadTheClientsTwoBytes()
    {
        // scenestategame.cpp:10619-10633: u8 row, u8 value; the switch is on only for exactly 1
        Assert.That(ResponseCubeRowSwitch.Read(Reader(w => { w.WriteByte(4); w.WriteByte(1); })), Is.EqualTo(new ResponseCubeRowSwitch(4, true)));
        Assert.That(ResponseCubeRowSwitch.Read(Reader(w => { w.WriteByte(4); w.WriteByte(2); })).On, Is.False);
        Assert.That(ResponseCubeRowLevel.Read(Reader(w => { w.WriteByte(8); w.WriteByte(3); })), Is.EqualTo(new ResponseCubeRowLevel(8, 3)));
        Assert.That(() => ResponseCubeRowLevel.Read(Reader(w => { w.WriteByte(8); w.WriteByte(3); w.WriteByte(0); })), Throws.Exception);
    }

    [Test]
    public void CraftModeOffIsRequestSetCraftModeZeroZero()
    {
        // mypc.cpp:4507-4510; SendOp::RequestSetCraftMode = 0x0036 (opcodes.h:359)
        var req = new CraftModeOffRequest();
        Assert.That((ushort)req.Op, Is.EqualTo(0x0036));
        var w = new ByteWriter(); req.Write(w);
        Assert.That(w.Buffer.AsSpan(0, w.Length).ToArray(), Is.EqualTo(new byte[] { 0, 0 }));
    }

    [Test]
    public void CraftModeStartIsTheModeAFlagAndTheCube()
    {
        // mypc.cpp:4175-4187: u8 mode, u8 1, CubeItemInfo (i32 item, i64 uid, i64 count, u8 no look)
        var req = new CraftModeStartRequest(1, new CubeItemInfo { ItemId = 50400024, InstanceId = 0x1122334455, Count = 1 });
        Assert.That((ushort)req.Op, Is.EqualTo(0x0036));
        var w = new ByteWriter(); req.Write(w);
        Assert.That(w.Buffer.AsSpan(0, w.Length).ToArray(), Is.EqualTo(new byte[] {
            1, 1, 0x18, 0x0b, 0x01, 0x03, 0x55, 0x44, 0x33, 0x22, 0x11, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0, 0, 0 }));
        var none = new ByteWriter(); new CraftModeStartRequest(1, null).Write(none);
        Assert.That(none.Buffer.AsSpan(0, none.Length).ToArray(), Is.EqualTo(new byte[] { 1, 0 }));
    }

    [Test]
    public void GoHomeIsRequestHomeThreeAndTheTemplate()
    {
        // MyPC::SendRequestHome, mypc.cpp:3165-3167
        var req = new HomeWarpRequest(-1);
        Assert.That(req.Op, Is.EqualTo(Outbound.RequestHome));
        var w = new ByteWriter(); req.Write(w);
        Assert.That(w.Buffer.AsSpan(0, w.Length).ToArray(), Is.EqualTo(new byte[] { 3, 0xff, 0xff, 0xff, 0xff }));
    }
}

[TestFixture]
public class ResponseCubeBillTests
{
    static ByteReader Reader(Action<ByteWriter> write)
    {
        var w = new ByteWriter();
        write(w);
        return new ByteReader(w.Buffer.AsSpan(0, w.Length).ToArray());
    }

    [Test] public void CubeBillReadsRowsAsAMapByPayType()
    {
        var m = ResponseCubeBill.Read(Reader(w => { w.WriteByte(3); w.WriteInt(9); w.WriteByte(3); w.WriteLong(30); w.WriteByte(1); w.WriteLong(5); w.WriteByte(3); w.WriteLong(40); }), ResponseCubeBill.ModeCube);
        Assert.That((m.Count, m.Arg, m.Preview), Is.EqualTo((3, 9, false)));
        Assert.That(m.Amounts.Select(x => (x.Key, x.Value)), Is.EqualTo(new[] { (1, 5L), (3, 40L) }));
    }

    [Test] public void BlueprintBillHasThePreviewFlagAndTheCubeBillDoesNot()
    {
        Assert.That(ResponseCubeBill.Read(Reader(w => { w.WriteByte(0); w.WriteInt(1); w.WriteBool(true); }), ResponseCubeBill.ModeBlueprint).Preview, Is.True);
        // trailing bytes are ignored, as the client does
        Assert.That(ResponseCubeBill.Read(Reader(w => { w.WriteByte(0); w.WriteInt(1); w.WriteBool(true); }), ResponseCubeBill.ModeCube).Preview, Is.False);
    }

    [Test] public void BuyRequests()
    {
        var w = new ByteWriter(); new CubeBuyRequest(6).Write(w);
        Assert.That(w.Buffer[..w.Length], Is.EqualTo(new byte[] { 0x30, 6, 0, 0, 0 }));
        w = new ByteWriter(); new BlueprintBuyRequest(2).Write(w);
        Assert.That(w.Buffer[..w.Length], Is.EqualTo(new byte[] { 0x46, 2, 0, 0, 0, 0, 0, 0, 0 }));
        w = new ByteWriter(); new BlueprintBillAskRequest(3).Write(w);
        Assert.That(w.Buffer[..w.Length], Is.EqualTo(new byte[] { 0x42, 3, 0, 0, 0, 0, 0, 0, 0, 1 }));
    }

    static CubeMapInfo HouseOf(long owner)
    {
        var info = new CubeMapInfo();
        info.Apply(new LoadUgcMap(2, 1, new UgcMapHome(owner, "n", "m", 0, 0, 0, 0, 0, 0, 10, 5, 0, 0, 0,
            Array.Empty<(bool, byte)>(), new[] { new UgcMapLayout(1, "a", 10) }, new[] { new UgcMapLayout(2, "b", 20) })));
        return info;
    }

    [Test]
    public void SaveSlotReplyReadsErrorOrTheSlot()
    {
        // scenestategame.cpp:10655-10697: u8 error; with none i64 character id, i32 slot, name, i64 time; an error leaves the body unread
        var err = ResponseCubeSaveSlot.Read(Reader(w => w.WriteByte(7)), 0x2e);
        Assert.That((err.Error, err.Mode), Is.EqualTo(((byte) 7, (byte) 0x2e)));
        var ok = ResponseCubeSaveSlot.Read(Reader(w => { w.WriteByte(0); w.WriteLong(5); w.WriteInt(3); w.WriteUnicodeString("x"); w.WriteLong(99); }), 0x40);
        Assert.That(ok, Is.EqualTo(new ResponseCubeSaveSlot(0x40, 0, 5, 3, "x", 99)));
        // trailing bytes stay unread (the client does not check the end)
        var more = ResponseCubeSaveSlot.Read(Reader(w => { w.WriteByte(0); w.WriteLong(5); w.WriteInt(3); w.WriteUnicodeString("x"); w.WriteLong(99); w.WriteByte(1); }), 0x2e);
        Assert.That(more, Is.EqualTo(new ResponseCubeSaveSlot(0x2e, 0, 5, 3, "x", 99)));
    }

    [Test]
    public void HomeOptionReplyReadsErrorOrTheIndex()
    {
        // scenestategame.cpp:10699-10743: u8 error; with none u8 the chosen index; the end is not checked
        var err = ResponseCubeHomeOption.Read(Reader(w => w.WriteByte(7)), 0x33);
        Assert.That(err, Is.EqualTo(new ResponseCubeHomeOption(0x33, 7, 0)));
        var ok = ResponseCubeHomeOption.Read(Reader(w => { w.WriteByte(0); w.WriteByte(5); w.WriteByte(9); }), 0x36);
        Assert.That(ok, Is.EqualTo(new ResponseCubeHomeOption(0x36, 0, 5)));
    }

    [Test]
    public void HomeSettingBytesAreSetOneByOne()
    {
        var info = HouseOf(77);
        info.SetBackground(3);
        info.SetLighting(4);
        info.SetCamera(5);
        Assert.That((info.Background, info.Lighting, info.Camera), Is.EqualTo(((byte) 3, (byte) 4, (byte) 5)));
        info.SetLighting(1);
        Assert.That((info.Background, info.Lighting, info.Camera), Is.EqualTo(((byte) 3, (byte) 1, (byte) 5)));
    }

    [Test]
    public void SaveSlotUpdatesTheOwnersListsOnly()
    {
        // FUN_1410d4450 / FUN_1410d4710 (cubemapinformationservice_3.cpp:2025-2062): a known slot takes the name and time, a new slot appends; another id changes nothing
        var info = HouseOf(77);
        info.SetDesignSlot(77, 1, "z", 11);
        info.SetDesignSlot(77, 4, "n", 12);
        info.SetBlueprintSlot(77, 2, "y", 21);
        info.SetBlueprintSlot(78, 9, "other", 1);
        Assert.That(info.Designs, Is.EqualTo(new[] { new UgcMapLayout(1, "z", 11), new UgcMapLayout(4, "n", 12) }));
        Assert.That(info.Blueprints, Is.EqualTo(new[] { new UgcMapLayout(2, "y", 21) }));
    }

    [Test]
    public void DesignChangedFlagFollowsTheOwner()
    {
        // FUN_1410d54f0 (:1162): only while the service's owner is the own account; a reset clears it
        var info = HouseOf(77);
        info.SetDesignChanged(true, 78);
        Assert.That(info.DesignChanged, Is.False);
        info.SetDesignChanged(true, 77);
        Assert.That(info.DesignChanged, Is.True);
        info.SetDesignChanged(false, 77);
        Assert.That(info.DesignChanged, Is.False);
        info.SetDesignChanged(true, 77);
        info.Reset();
        Assert.That(info.DesignChanged, Is.False);
    }

    [Test]
    public void SecondOwnerReadsTwoLongs()
    {
        // :10608-10617: i64 account, i64 owner
        var m = ResponseCubeSecondOwner.Read(Reader(w => { w.WriteLong(42); w.WriteLong(77); }));
        Assert.That(m, Is.EqualTo(new ResponseCubeSecondOwner(42, 77)));
        Assert.That(() => ResponseCubeSecondOwner.Read(Reader(w => { w.WriteLong(42); w.WriteLong(77); w.WriteByte(0); })), Throws.Exception);
    }
}

/// <summary>The cube edit requests of Unk_PCCubeCraft (cubecraft_2.cpp:1062-1334).</summary>
public class CubeEditPacketTests
{
    static byte[] Bytes(Action<ByteWriter> write)
    {
        var w = new ByteWriter();
        write(w);
        return w.Buffer.AsSpan(0, w.Length).ToArray();
    }

    // FUN_1410aded0 (cubecraft_2.cpp:1284-1334): u8 mode, i32 key, CubeItemInfo, f32 angle, u8 side
    [TestCase(CubeAttachRequest.AttachMode)]
    [TestCase(CubeAttachRequest.ReplaceMode)]
    public void TheAttachWritesModeKeyItemAngleAndSide(byte mode)
    {
        var item = new CubeItemInfo { ItemId = 50400001, InstanceId = 77, Count = 1 };
        var p = new CubeAttachRequest(0x020d06, item, 270f, 1, mode);
        Assert.That(p.Op, Is.EqualTo(Outbound.RequestCube));
        Assert.That(Bytes(p.Write), Is.EqualTo(Bytes(w =>
        {
            w.WriteByte(mode); w.WriteInt(0x020d06);
            w.WriteInt(50400001); w.WriteLong(77); w.WriteLong(1); w.WriteByte(0);
            w.WriteFloat(270f); w.WriteByte(1);
        })));
        // the Maple2 server's PlaceAttachedCube / ReplaceAttachedCube read a 4-byte cell (x, y, z, pad), the cube, the
        // rotation and the side
        var r = new ByteReader(Bytes(p.Write));
        Assert.That(r.ReadByte(), Is.EqualTo(mode));
        Assert.That((r.ReadByte(), r.ReadByte(), r.ReadByte(), r.ReadByte()), Is.EqualTo(((byte)6, (byte)0x0d, (byte)2, (byte)0)));
        Assert.That(CubeItemInfo.Read(r).ItemId, Is.EqualTo(50400001));
        Assert.That((r.ReadFloat(), r.ReadByte(), r.Available), Is.EqualTo((270f, (byte)1, 0)));
    }

    // RemoveCube (@0x1410ab5c0, cubecraft_2.cpp:1062-1110): u8 0xe, i32 key, bool bNotice
    [Test]
    public void TheRotateWritesModeKeyAndTheNotice()
    {
        var p = new CubeRotateRequest(0x020d06);
        Assert.That(p.Op, Is.EqualTo(Outbound.RequestCube));
        Assert.That(Bytes(p.Write), Is.EqualTo(new byte[] { 0xe, 6, 0x0d, 2, 0, 1 }));
        Assert.That(Bytes(new CubeRotateRequest(5, false).Write), Is.EqualTo(new byte[] { 0xe, 5, 0, 0, 0, 0 }));
    }

    // FUN_1410abb40 (cubecraft_2.cpp:1112-1176): u8 0xc, i32 key
    [Test]
    public void TheRemoveWritesModeAndKey()
    {
        var p = new CubeRemoveRequest(0x020d06);
        Assert.That(p.Op, Is.EqualTo(Outbound.RequestCube));
        Assert.That(Bytes(p.Write), Is.EqualTo(new byte[] { 0xc, 6, 0x0d, 2, 0 }));
    }

    // FUN_1410ac540 (cubecraft_2.cpp:1241-1282): HomeAction u8 0xd, i32 key
    [Test]
    public void TheHomeActionWritesModeAndKey()
    {
        var p = new HomeActionCubeRequest(0x020d06);
        Assert.That(p.Op, Is.EqualTo(Outbound.HomeAction));
        Assert.That(Bytes(p.Write), Is.EqualTo(new byte[] { 0xd, 6, 0x0d, 2, 0 }));
    }

    [Test]
    public void TheEditOpsHaveTheirNumbersOnKmsAndGms2()
    {
        // commonfiles/opcodes.h: SendOp RequestCube 0x37, HomeAction 0x90; the GMS2 table keeps RequestCube and sends
        // HomeAction at 0x91, where the upstream server reads it
        Assert.That(ProtocolProfile.Kms2525.Number(Outbound.RequestCube), Is.EqualTo(0x37));
        Assert.That(ProtocolProfile.Kms2525.Number(Outbound.HomeAction), Is.EqualTo(0x90));
        Assert.That(ProtocolProfile.Gms2.Number(Outbound.RequestCube), Is.EqualTo(0x37));
        Assert.That(ProtocolProfile.Gms2.Number(Outbound.HomeAction), Is.EqualTo(0x91));
    }

    [TestCase("kms")]
    [TestCase("gms2")]
    public void PaletteCraftRequestsAreRequestCubeModes0And1(string set)
    {
        // Unk_PCCubeCraft::SendRequestCubeMode0 (cubecraft_2.cpp:315): u8 0, i32 value; RequestCube (:600): u8 1, CubeItemInfo
        var profile = set == "gms2" ? ProtocolProfile.Gms2 : ProtocolProfile.Kms2525;
        var mode = new CubeCraftModeRequest(1);
        var item = new CubeCraftItemRequest(new CubeItemInfo { ItemId = 50200001, InstanceId = 0x1122334455667788, Count = 3 });
        Assert.That(profile.Number(mode.Op), Is.EqualTo(0x37));
        Assert.That(profile.Number(item.Op), Is.EqualTo(0x37));
        var w = new ByteWriter();
        mode.Write(w);
        Assert.That(w.Buffer.AsSpan(0, w.Length).ToArray(), Is.EqualTo(new byte[] { 0, 1, 0, 0, 0 }));
        w = new ByteWriter();
        item.Write(w);
        var r = new ByteReader(w.Buffer.AsSpan(0, w.Length).ToArray());
        Assert.That(r.ReadByte(), Is.EqualTo(1));
        var back = CubeItemInfo.Read(r);
        Assert.That((back.ItemId, back.InstanceId, back.Count, back.Look), Is.EqualTo((50200001, 0x1122334455667788L, 3L, (UgcLook)null)));
        Assert.That(r.Available, Is.EqualTo(0));
        // no item writes an empty CubeItemInfo: id 0, uid 0, count 0, no look
        w = new ByteWriter();
        new CubeCraftItemRequest(null).Write(w);
        Assert.That(w.Length, Is.EqualTo(1 + 4 + 8 + 8 + 1));
    }
    [TestCase("kms")]
    [TestCase("gms2")]
    public void BannerReserveIsUgcMode13WithOneReservePerHour(string set)
    {
        // CUgcManager::FUN_141883400 (ugcmanager_4.cpp:1486-1520) + CUgcPreReserve/CUgcBannerReserve::Write (ugcdef.cpp)
        var profile = set == "gms2" ? ProtocolProfile.Gms2 : ProtocolProfile.Kms2525;
        var req = new UgcBannerReserveRequest(10013, 7, 20261206, [14, 3, 14]);
        Assert.That(profile.Number(req.Op), Is.EqualTo(set == "gms2" ? 0x39 : 0x38));
        var w = new ByteWriter();
        req.Write(w);
        var r = new ByteReader(w.Buffer.AsSpan(0, w.Length).ToArray());
        Assert.That(r.ReadByte(), Is.EqualTo(0x13));
        Assert.That(r.ReadLong(), Is.EqualTo(10013L));
        Assert.That(r.ReadInt(), Is.EqualTo(2));
        foreach (int hour in new[] { 3, 14 })
        {
            Assert.That(r.ReadLong(), Is.EqualTo(0L));
            Assert.That(r.ReadInt(), Is.EqualTo(7));
            Assert.That(r.ReadLong(), Is.EqualTo(10013L));
            Assert.That(r.ReadInt(), Is.EqualTo(20261206));
            Assert.That(r.ReadInt(), Is.EqualTo(hour));
            Assert.That(r.ReadLong(), Is.EqualTo(0L));
        }
        Assert.That(r.Available, Is.EqualTo(0));
    }
}

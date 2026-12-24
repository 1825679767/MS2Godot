using Maple2.PacketLib.Tools;
using Ms2.Net.Wire;

namespace Ms2.Net.Packets;

/// <summary>PC::SendRequestCube (@0x14165f170, pc.cpp:1929-1937): with an item held, the item is let go and RequestCube
/// (0x37) is sent with u8 0x12 and nothing else.</summary>
public sealed record HeldItemReleaseRequest : IOutPacket
{
    public Outbound Op => Outbound.RequestCube;
    public void Write(ByteWriter w) => w.WriteByte(0x12);
}

/// <summary>Unk_PCCubeCraft::SendRequestCubeMode0 (cubecraft_2.cpp:315): RequestCube (0x37) with the u8 0 and an i32, the craft
/// mode asked for. The cube palette's RequestCubeByIndex sends 1 for a row without a cube; RequestCube sends 0 first in mode 1.</summary>
public sealed record CubeCraftModeRequest(int Value) : IOutPacket
{
    public const byte Mode = 0;
    public Outbound Op => Outbound.RequestCube;
    public void Write(ByteWriter w)
    {
        w.WriteByte(Mode);
        w.WriteInt(Value);
    }
}

/// <summary>Unk_PCCubeCraft::RequestCube (cubecraft_2.cpp:600): RequestCube (0x37) with the u8 1 and the CubeItemInfo the
/// palette picked (FUN_1408b39c0; an empty one for none).</summary>
public sealed record CubeCraftItemRequest(CubeItemInfo Item) : IOutPacket
{
    public const byte Mode = 1;
    public Outbound Op => Outbound.RequestCube;
    public void Write(ByteWriter w)
    {
        w.WriteByte(Mode);
        (Item ?? new CubeItemInfo()).Write(w);
    }
}

/// <summary>PullObjectWeaponAction::vfunc_2 (@0x14095a730, actionkeyobject.cpp:1919-1950): RequestCube (0x37) with the u8 0x11
/// and the cell key of the picked weapon cube (FUN_1408a03c0 of its cell). The server answers with ResponseCube 0x11 (the pc holds
/// the item) or an error.</summary>
public sealed record WeaponPullRequest(int CellKey) : IOutPacket
{
    public const byte Mode = 0x11;
    public Outbound Op => Outbound.RequestCube;
    public void Write(ByteWriter w)
    {
        w.WriteByte(Mode);
        w.WriteInt(CellKey);
    }
}

/// <summary>Unk_PCCubeCraft::ConfirmPlacement (@0x1410aad50, cubecraft_2.cpp:936-1063): RequestCube (0x37) with the u8
/// mode, the cell key, the craft's CubeItemInfo (FUN_1408b39c0) and the yaw as a float. Mode <see cref="PlaceMode"/> for a
/// free cell (:996-1002, the key FUN_1408a13d0), <see cref="ReplaceMode"/> for a cell holding another item (:1025-1030,
/// the key FUN_1408a03c0(FUN_1408a1430), the same key).</summary>
public sealed record CubePlaceRequest(int CellKey, CubeItemInfo Item, float Yaw, byte Mode = CubePlaceRequest.PlaceMode) : IOutPacket
{
    public const byte PlaceMode = 10;
    public const byte ReplaceMode = 0xf;
    public Outbound Op => Outbound.RequestCube;
    public void Write(ByteWriter w)
    {
        w.WriteByte(Mode);
        w.WriteInt(CellKey);
        Item.Write(w);
        w.WriteFloat(Yaw);
    }
}

/// <summary>Unk_PCCubeCraft::FUN_1410aded0 (@0x1410aded0, cubecraft_2.cpp:1284-1334), ConfirmPlacement's attach path
/// (:971-974): RequestCube (0x37) with the u8 mode, the cell key (FUN_1408a03c0(FUN_1408a1430)), the craft's CubeItemInfo
/// (FUN_1408b39c0), the side's angle (DirectionToAngle) as a float and the side (FUN_1410ba5f0) as a u8. Mode
/// <see cref="AttachMode"/> for a free cell (:1302-1310), <see cref="ReplaceMode"/> for a cell holding another item
/// (:1311-1321).</summary>
public sealed record CubeAttachRequest(int CellKey, CubeItemInfo Item, float Angle, byte Side, byte Mode = CubeAttachRequest.AttachMode) : IOutPacket
{
    public const byte AttachMode = 0xb;
    public const byte ReplaceMode = 0x10;
    public Outbound Op => Outbound.RequestCube;
    public void Write(ByteWriter w)
    {
        w.WriteByte(Mode);
        w.WriteInt(CellKey);
        Item.Write(w);
        w.WriteFloat(Angle);
        w.WriteByte(Side);
    }
}

/// <summary>Unk_PCCubeCraft::RemoveCube (@0x1410ab5c0, cubecraft_2.cpp:1062-1110; the name is the decomp's, it turns the
/// cube), from FUN_1410ab5a0 (:1055) with bNotice true: RequestCube (0x37) u8 0xe, the cell key, bool bNotice.</summary>
public sealed record CubeRotateRequest(int CellKey, bool Notice = true) : IOutPacket
{
    public const byte Mode = 0xe;
    public Outbound Op => Outbound.RequestCube;
    public void Write(ByteWriter w)
    {
        w.WriteByte(Mode);
        w.WriteInt(CellKey);
        w.WriteBool(Notice);
    }
}

/// <summary>Unk_PCCubeCraft::FUN_1410abb40 (@0x1410abb40, cubecraft_2.cpp:1112-1176): RequestCube (0x37) u8 0xc and the cell
/// key. Its u8 0xd branch (:1136-1146) is dead: bTake is the constant 1 (the exe stores 1 at [rsp+0x40] and branches on it,
/// 0x1410abe37), so 0xd is never sent.</summary>
public sealed record CubeRemoveRequest(int CellKey) : IOutPacket
{
    public const byte Mode = 0xc;
    public Outbound Op => Outbound.RequestCube;
    public void Write(ByteWriter w)
    {
        w.WriteByte(Mode);
        w.WriteInt(CellKey);
    }
}

/// <summary>Unk_PCCubeCraft::FUN_1410ac540 (@0x1410ac540, cubecraft_2.cpp:1241-1282): HomeAction u8 0xd and the cell key
/// (FUN_1408a13d0) of a configurable cube.</summary>
public sealed record HomeActionCubeRequest(int CellKey) : IOutPacket
{
    public const byte Mode = 0xd;
    public Outbound Op => Outbound.HomeAction;
    public void Write(ByteWriter w)
    {
        w.WriteByte(Mode);
        w.WriteInt(CellKey);
    }
}

/// <summary>UIUGCCubeNoticeDialog::OnApply (@0x140fafbd0, uiugccubenoticedialog.cpp:93): HomeAction u8 0xc, u8 1, the cube key,
/// the notice text and the show distance.</summary>
public sealed record HomeActionCubeNoticeSet(int CubeKey, string Text, byte Distance) : IOutPacket
{
    public Outbound Op => Outbound.HomeAction;
    public void Write(ByteWriter w)
    {
        w.WriteByte(0xc);
        w.WriteByte(1);
        w.WriteInt(CubeKey);
        w.WriteUnicodeString(Text);
        w.WriteByte(Distance);
    }
}

/// <summary>UIUGCPortalDialog::OnApply (@0x140fb0a70, uiugcportaldialog.cpp:220): HomeAction u8 6, u8 0, the cube key, the
/// portal name, the trigger and target type bytes and the chosen target row's "id".</summary>
public sealed record HomeActionPortalSet(int CubeKey, string Name, byte Trigger, byte TargetType, string TargetId) : IOutPacket
{
    public Outbound Op => Outbound.HomeAction;
    public void Write(ByteWriter w)
    {
        w.WriteByte(6);
        w.WriteByte(0);
        w.WriteInt(CubeKey);
        w.WriteUnicodeString(Name);
        w.WriteByte(Trigger);
        w.WriteByte(TargetType);
        w.WriteUnicodeString(TargetId);
    }
}

/// <summary>
/// Inbound ResponseCube (RecvOp 0x69, commonfiles/opcodes.h:113), CSceneStateGame::OnResponseCube
/// (scenestategame.cpp:9876): a u8 mode. Read are the two held-item modes; other modes are read as null.
/// <list type="bullet">
/// <item>0x11 (:10145-10167): u8 error; error 0: i32 pc id, i32 cube key, i32 item id, i32 value (the cube's weapon value
/// m_n1c, then the pc holds the item); otherwise i32 the character the build notice is for.</item>
/// <item>0x12 (:10176-10192): u8 error; then i32 id, which with error 0 is the pc whose held item is let go
/// (PC::FUN_14165f1f0(0, 0)) and otherwise the character the build notice is for.</item>
/// </list>
/// </summary>
public sealed record ResponseCubeHeldItem(byte Mode, byte Error, int Id, int CubeKey = 0, int ItemId = 0, int Value = 0)
{
    public const byte ModeHold = 0x11;
    public const byte ModeRelease = 0x12;

    public static ResponseCubeHeldItem Read(ByteReader r)
    {
        byte mode = r.ReadByte();
        if (mode is not (ModeHold or ModeRelease)) return null;
        byte error = r.ReadByte();
        if (mode == ModeHold && error == 0)
        {
            int id = r.ReadInt(), cube = r.ReadInt(), item = r.ReadInt(), value = r.ReadInt();
            return new ResponseCubeHeldItem(mode, error, id, cube, item, value);
        }
        return new ResponseCubeHeldItem(mode, error, r.ReadInt());
    }
}

/// <summary>
/// ResponseCube 0x1b (CSceneStateGame::OnResponseCube, scenestategame.cpp:10195-10206): i32 count, then per cube i32 its cell
/// key and i32 the server tick it comes back at; each cube GetCubeByKey finds goes away until then
/// (CubeMapInformationService::FUN_1410caf20). The count is read as unsigned (:10198); null when the body is short.
/// </summary>
public sealed record ResponseCubeAwayCubes(IReadOnlyList<(int Key, int RespawnTick)> Cubes)
{
    public const byte Mode = 0x1b;

    public static ResponseCubeAwayCubes Read(ByteReader r)
    {
        if (r.ReadByte() != Mode) return null;
        uint count = unchecked((uint)r.ReadInt());
        // each entry is 8 bytes: a count past the body is a broken packet, not a list to allocate
        if (count > (uint)(r.Available / 8)) return null;
        var cubes = new List<(int, int)>((int)count);
        for (uint i = 0; i < count; i++) cubes.Add((r.ReadInt(), r.ReadInt()));
        r.ExpectEnd("ResponseCube 0x1b");
        return new ResponseCubeAwayCubes(cubes);
    }
}

/// <summary>
/// ResponseCube 0x14 (CSceneStateGame::OnResponseCube, scenestategame.cpp:10199-10203), the home's map info:
/// UserUGCMapInfo::FUN_1408b4220 (@0x1408b4220, ugcmapoptions.cpp:291) reads i32 the owner's object id (+0x18), i32 the plot id
/// (+0x1c), i32 (+0x20), i32 (+0x24), the unicode string (+0x28), i64 (+0x30) when the home runs out (0 = no home), i64 (+0x38) when
/// the home's password runs out (the home password dialog compares the server time with it, uihomepassworddialog.cpp:88-115), u8 the result
/// (the client's nResult, which the taxi refresh reads) and u8 the open type (+0x40: 0 public, 1 password, 2 private).
/// GMS2 (every recorded 0x14) has one more i32 after +0x24 (<see cref="House"/>, 0 in all of them), so the expiry is at +0x40 there, and one byte after it, which this reads as
/// the result (1 as in the KMS2 recordings); it has no open type byte, so OpenType stays 0.
/// STILL-OPEN: what +0x20, +0x24 and +0x28 mean is not recovered, so they keep the client's offsets as names.
/// </summary>
public sealed record ResponseCubeHomeInfo(int OwnerObjectId, int PlotId, int Field20, int Field24, string Field28,
                                          long HomeExpiry, long PasswordExpiry, byte Result, byte OpenType)
{
    public const byte Mode = 0x14;

    /// <summary>The global client's i32 after +0x24 (its +0x28): the house number, building and room of an apartment. 0 on KMS2.</summary>
    public int House { get; init; }

    /// <summary>The body after the mode byte.</summary>
    public static ResponseCubeHomeInfo Read(ByteReader r) => Read(r, ProtocolProfile.Kms2525);

    /// <summary>The body after the mode byte, in the profile's layout.</summary>
    public static ResponseCubeHomeInfo Read(ByteReader r, ProtocolProfile profile)
    {
        int owner = r.ReadInt(), plot = r.ReadInt(), f20 = r.ReadInt(), f24 = r.ReadInt();
        int house = profile.IsGms2 ? r.ReadInt() : 0;
        var m = new ResponseCubeHomeInfo(owner, plot, f20, f24, r.ReadUnicodeString(), r.ReadLong(), r.ReadLong(), r.ReadByte(),
                                         profile.IsGms2 ? (byte)0 : r.ReadByte()) { House = house };
        r.ExpectEnd("ResponseCube 0x14");
        return m;
    }
}

/// <summary>ResponseCube 0x27 (CSceneStateGame::OnResponseCube, scenestategame.cpp:10560-10589): i64 account id; for the
/// own account (DAT_143ab2820) i64 the day-change time (DAT_143ab2928), i64 the housing grade (kept as u16, DAT_143ab291c),
/// i64 the housing exp (DAT_143ab2930), i32 n and n i32 the grades whose reward is taken (DAT_143ab32b8). Another account's
/// packet stops after the id (<see cref="Mine"/> false), as the client returns there.</summary>
public sealed record ResponseCubeHousingGrade(bool Mine, long DayChangeTime, ushort Grade, long Exp, int[] RewardedGrades)
{
    public const byte Mode = 0x27;

    /// <summary>The body after the mode byte.</summary>
    public static ResponseCubeHousingGrade Read(ByteReader r, long ownAccount)
    {
        if (r.ReadLong() != ownAccount) return new ResponseCubeHousingGrade(false, 0, 0, 0, Array.Empty<int>());
        long time = r.ReadLong();
        ushort grade = (ushort)r.ReadLong();
        long exp = r.ReadLong();
        int n = r.ReadInt();
        if (n > r.Available / 4) throw new PacketLayoutException($"ResponseCube 0x27 count {n}");
        var grades = new int[Math.Max(n, 0)];
        for (int i = 0; i < n; i++) grades[i] = r.ReadInt();
        r.ExpectEnd("ResponseCube 0x27");
        return new ResponseCubeHousingGrade(true, time, grade, exp, grades);
    }
}

/// <summary>ResponseCube 0x35 (scenestategame.cpp:10590-10606): i64 account id, i64 the house owner's id, i64, i64; for the
/// own account the pc is in a house (DAT_143ab2857) of that owner (DAT_143ab2938), and the two last values are the home's balance,
/// meso and merat (CubeMapInformationService f420 / f428 through FUN_1410d5700 / FUN_1410d5750, the same setters ResponseCube 0x38
/// uses), shown by the home info dialog's UpdateBalance (uihomeinfodialog.cpp @0x1412c6220).</summary>
public sealed record ResponseCubeHouseOwner(long AccountId, long OwnerId, long Meso, long Merat)
{
    public const byte Mode = 0x35;

    public static ResponseCubeHouseOwner Read(ByteReader r)
    {
        var m = new ResponseCubeHouseOwner(r.ReadLong(), r.ReadLong(), r.ReadLong(), r.ReadLong());
        r.ExpectEnd("ResponseCube 0x35");
        return m;
    }
}

/// <summary>ResponseCube 0x3c (scenestategame.cpp:10608-10617): i64 account id, i64 an owner id; for the own account
/// (DAT_143ab2820) the flag DAT_143ab291e is set and the id kept in DAT_143ab2948, which FUN_140930d20 compares with a cube's
/// owner (the cube owner rules, ugcbuildvalidator.cpp:711, :739; cubemapinformationservice_3.cpp:2234).
/// STILL-OPEN: what this second owner is (no ported packet names it). FUN_14092f420 clears both on server enter
/// (accountsessionstate.cpp:306-307).</summary>
public sealed record ResponseCubeSecondOwner(long AccountId, long OwnerId)
{
    public const byte Mode = 0x3c;

    public static ResponseCubeSecondOwner Read(ByteReader r)
    {
        var m = new ResponseCubeSecondOwner(r.ReadLong(), r.ReadLong());
        r.ExpectEnd("ResponseCube 0x3c");
        return m;
    }
}

/// <summary>ResponseCube 0x37 (scenestategame.cpp:10746-10759): i16 the house owner's housing grade (DAT_143ab2940), i32 n,
/// n (i32 trophy id, i32 grade): the owner's trophy set (DAT_143ab32d8), a set, so a repeated pair counts once.</summary>
public sealed record ResponseCubeOwnerTrophies(ushort OwnerGrade, (int Id, int Level)[] Trophies)
{
    public const byte Mode = 0x37;

    public static ResponseCubeOwnerTrophies Read(ByteReader r)
    {
        ushort grade = (ushort)r.ReadShort();
        int n = r.ReadInt();
        var list = new List<(int, int)>();
        for (uint i = 0; i < (uint)n; i++) list.Add((r.ReadInt(), r.ReadInt()));
        r.ExpectEnd("ResponseCube 0x37");
        return new ResponseCubeOwnerTrophies(grade, list.ToArray());
    }
}

/// <summary>
/// ResponseCube 0xa and 0xf, the place answers (CSceneStateGame::OnResponseCube, scenestategame.cpp:9984-10034 and
/// :10102-10140): u8 error, i32, i32 character id, and with error 0 the cube.
/// <list type="bullet">
/// <item>0xa (:9984-10011): i32 (passed on unused), i32 character id, i32 group and i32 floor (Cube field50 / field54),
/// i32 the packed cell (FUN_1408a0400), i64 owner (Cube field18), the CubeItemInfo, u8 liftable (Cube field4c), f32
/// rotation, i32 house (Cube fieldD8), u8 notice flag; flag 1: the notice's text and u8 type (NoticeCubeInfo::Set).</item>
/// <item>0xf (:10102-10121): i32 (unused), i32 character id, i32 the packed cell, i64 owner, the CubeItemInfo, u8
/// liftable, f32 rotation, i32 house; group and floor are the replaced cube's.</item>
/// <item>An error (:10012-10016, :10123-10127): i32, i32 character id.</item>
/// </list>
/// </summary>
public sealed record ResponseCubePlace(byte Mode, byte Error, int CharacterId, int Cell = 0, long Owner = 0, CubeItemInfo Item = null,
    bool Liftable = false, float Rotation = 0, int House = 0, int Group = 0, int Floor = 0, string NoticeText = null, byte NoticeType = 0)
{
    public const byte ModePlace = 0xa;
    public const byte ModeReplace = 0xf;

    public static ResponseCubePlace Read(ByteReader r)
    {
        byte mode = r.ReadByte();
        if (mode is not (ModePlace or ModeReplace)) return null;
        byte error = r.ReadByte();
        r.ReadInt();
        int character = r.ReadInt();
        if (error != 0)
        {
            r.ExpectEnd("ResponseCube place");
            return new ResponseCubePlace(mode, error, character);
        }
        int group = 0, floor = 0;
        if (mode == ModePlace) { group = r.ReadInt(); floor = r.ReadInt(); }
        int cell = r.ReadInt();
        long owner = r.ReadLong();
        var item = CubeItemInfo.Read(r);
        bool liftable = r.ReadByte() != 0;
        float rotation = r.ReadFloat();
        int house = r.ReadInt();
        string text = null;
        byte type = 0;
        // :10003-10010: only a flag of 1 has a notice
        if (mode == ModePlace && r.ReadByte() == 1) { text = r.ReadUnicodeString(); type = r.ReadByte(); }
        r.ExpectEnd("ResponseCube place");
        return new ResponseCubePlace(mode, error, character, cell, owner, item, liftable, rotation, house, group, floor, text, type);
    }
}

/// <summary>
/// ResponseCube 0xc, a cube leaves the map (CSceneStateGame::OnResponseCube, scenestategame.cpp:10037-10071): u8 error;
/// error 0: i32 (unused), i32 character id, i32 the packed cell (FUN_1408a0400), u8 keep (1 when the byte is 1, the
/// second argument of CubeMapInformationService::FUN_1410c4b50). An error (:10057-10069): i32, i32 character id. The server
/// sends it when a placed cube is lifted again or consumed by a delivery.
/// </summary>
public sealed record ResponseCubeRemove(byte Error, int CharacterId, int Cell = 0, bool Keep = false)
{
    public const byte Mode = 0xc;

    public static ResponseCubeRemove Read(ByteReader r)
    {
        if (r.ReadByte() != Mode) return null;
        byte error = r.ReadByte();
        r.ReadInt();
        int character = r.ReadInt();
        if (error != 0)
        {
            r.ExpectEnd("ResponseCube 0xc");
            return new ResponseCubeRemove(error, character);
        }
        int cell = r.ReadInt();
        bool keep = r.ReadByte() == 1;
        r.ExpectEnd("ResponseCube 0xc");
        return new ResponseCubeRemove(error, character, cell, keep);
    }
}

/// <summary>
/// ResponseCube 0xe, a cube turned (CSceneStateGame::OnResponseCube, scenestategame.cpp:10073-10104): u8 error; error 0:
/// i32, i32 the character id (the own PC plays a sound), i32 the packed cell (FUN_1408a0400) and f32 the rotation about z in
/// degrees, given to FUN_1410c4d80; else i32, i32 the character id (notice 0x6c9 or ShowBuildNotice for the own PC).
/// </summary>
public sealed record ResponseCubeRotate(byte Error, int CharacterId, int Cell = 0, float Rotation = 0)
{
    public const byte Mode = 0xe;

    /// <summary>Reads after the mode byte (OnResponseCube's switch).</summary>
    public static ResponseCubeRotate Read(ByteReader r)
    {
        byte error = r.ReadByte();
        r.ReadInt();
        int character = r.ReadInt();
        if (error != 0)
        {
            r.ExpectEnd("ResponseCube 0xe");
            return new ResponseCubeRotate(error, character);
        }
        int cell = r.ReadInt();
        float rotation = r.ReadFloat();
        r.ExpectEnd("ResponseCube 0xe");
        return new ResponseCubeRotate(error, character, cell, rotation);
    }
}

/// <summary>
/// ResponseCube 0x25 / 0x26 (area, FUN_1410c3490), 0x2c / 0x2d (height, FUN_1410c34d0) and 0x3e (both), the house resize
/// answers (scenestategame.cpp:10411-10550): u8 error; error 0: u8 the value (0x3e: u8 area, u8 height). The value that
/// changed is set and FUN_1410c3670 runs; an error is ShowBuildNotice. Null fields are the ones the mode does not carry.
/// </summary>
public sealed record ResponseCubeResize(byte Mode, byte Error, byte? Area, byte? Height)
{
    public const byte ModeArea = 0x25, ModeAreaOther = 0x26, ModeHeight = 0x2c, ModeHeightOther = 0x2d, ModeBoth = 0x3e;

    public static bool Handles(byte mode) =>
        mode is ModeArea or ModeAreaOther or ModeHeight or ModeHeightOther or ModeBoth;

    /// <summary>Reads after the mode byte; null for another mode. No end check, as the client reads no more.</summary>
    public static ResponseCubeResize Read(ByteReader r, byte mode)
    {
        if (!Handles(mode)) return null;
        byte error = r.ReadByte();
        if (error != 0) return new ResponseCubeResize(mode, error, null, null);
        return mode switch
        {
            ModeArea or ModeAreaOther => new ResponseCubeResize(mode, 0, r.ReadByte(), null),
            ModeHeight or ModeHeightOther => new ResponseCubeResize(mode, 0, null, r.ReadByte()),
            _ => new ResponseCubeResize(mode, 0, r.ReadByte(), r.ReadByte()),
        };
    }
}

/// <summary>
/// ResponseCube 2, a plot taken (scenestategame.cpp:9913-9934): u8 error; error 0: i32 plot, i32 block, unicode name, i64
/// (unused), i64 owner. The owner goes into the plot owners (CubeMapInformationService FUN_1410c4240); when it is the own
/// account the client sends RequestCube 0x15 with the name. An error is ShowBuildNotice.
/// </summary>
public sealed record ResponseCubePlotOwner(byte Error, int Plot, int Block, string Name, long Unused, long OwnerId)
{
    public const byte Mode = 2;

    /// <summary>Reads after the mode byte; the client reads no more.</summary>
    public static ResponseCubePlotOwner Read(ByteReader r)
    {
        byte error = r.ReadByte();
        if (error != 0) return new ResponseCubePlotOwner(error, 0, 0, "", 0, 0);
        int plot = r.ReadInt();
        int block = r.ReadInt();
        string name = r.ReadUnicodeString();
        long unused = r.ReadLong();
        long owner = r.ReadLong();
        return new ResponseCubePlotOwner(0, plot, block, name, unused, owner);
    }
}

/// <summary>
/// ResponseCube 5, a plot let go (scenestategame.cpp:9946-9958): u8 error; error 0: i32 plot, i32 block, u8 flag; the owner
/// leaves the plot owners (FUN_1410c44b0(plot, block, flag == 0)). An error is ShowBuildNotice.
/// </summary>
public sealed record ResponseCubePlotRelease(byte Error, int Plot, int Block, bool Flag)
{
    public const byte Mode = 5;

    public static ResponseCubePlotRelease Read(ByteReader r)
    {
        byte error = r.ReadByte();
        if (error != 0) return new ResponseCubePlotRelease(error, 0, 0, false);
        int plot = r.ReadInt();
        int block = r.ReadInt();
        bool flag = r.ReadByte() != 0;
        return new ResponseCubePlotRelease(0, plot, block, flag);
    }
}

/// <summary>
/// ResponseCube 4, the home contract made (scenestategame.cpp:9936-9944): no body. With a local player the client runs
/// UIUGCEventDispatcher::vfunc_5 (the plot window's SetContractEffect), plays "ugc_buyland" and "PC_buy_house"
/// (DAT_143ae79a0 / DAT_143ae79a8, :1218 / :1203) and shows system notice 0x6f1.
/// </summary>
public static class ResponseCubeContract
{
    public const byte Mode = 4;
    public const int Notice = 0x6f1;
    public const string LandSound = "ugc_buyland", HouseSound = "PC_buy_house";
}

/// <summary>
/// ResponseCube 7, the home given up (scenestategame.cpp:9959-9976): u16 reason, u8 flag, i32, i32. Reason 0x75 shows
/// system notice 0x6c1, any other 0x6f2; with a local player UIUGCEventDispatcher::vfunc_6 runs and "ugc_sellland"
/// (DAT_143ae79b0, :1221) plays. The flag picks returnHomeSkillMerat over returnHomeSkill into a local the Korean client never
/// reads; the global client (GMS2 @0x140c1ab60) ends that skill's cooldown (<see cref="ReturnHomeSkill"/>).
/// </summary>
public sealed record ResponseCubeForfeit(ushort Reason, bool Flag, int Map, int Plot)
{
    public const byte Mode = 7;
    public const ushort ExpiredReason = 0x75;
    public const string Sound = "ugc_sellland";

    /// <summary>The client constant that names the return home skill the answer is about, and the client's own number of it.</summary>
    public (string Constant, int Default) ReturnHomeSkill => Flag ? ("returnHomeSkillMerat", 100000013) : ("returnHomeSkill", 100000000);

    /// <summary>The notice the client shows: 0x6c1 for reason 0x75, else 0x6f2.</summary>
    public int Notice => Reason == ExpiredReason ? 0x6c1 : 0x6f2;

    /// <summary>Reads after the mode byte; the client reads no more.</summary>
    public static ResponseCubeForfeit Read(ByteReader r)
    {
        ushort reason = r.ReadUShort();
        bool flag = r.ReadByte() != 0;
        int a = r.ReadInt();
        int b = r.ReadInt();
        return new ResponseCubeForfeit(reason, flag, a, b);
    }
}

/// <summary>
/// Inbound LoadCubes mode 0 (RecvOp 0x6A, commonfiles/opcodes.h:114), the house's cubes: CSceneStateGame::OnLoadCubes
/// (@0x141728110, scenestategame.cpp:10857-10897). u8 mode; mode 0: u8 the floor state (FUN_1410c3f50), i32 n, then n
/// cubes of i32 the packed cell (FUN_1408a0400), i64 owner, the CubeItemInfo (CubeItemInfo(CInPacket), ugcmapoptions.cpp:91),
/// i32 group and i32 floor (Cube field50 / field54), u8 liftable (field4c), f32 rotation, i32 house (fieldD8), u8 notice flag;
/// flag 1: the notice's text and u8 type (NoticeCubeInfo::Set). Null for another mode (1-3 are the plot states, owners and
/// sale states, <see cref="LoadCubesPlots"/>). The client reads the cubes only without the launch option IsSkipLoadingUgcCube, which ours
/// does not have.
/// </summary>
public sealed record LoadCubes(byte FloorState, IReadOnlyList<ResponseCubePlace> Cubes)
{
    public const byte ModeCubes = 0;

    public static LoadCubes Read(ByteReader r)
    {
        if (r.ReadByte() != ModeCubes) return null;
        byte state = r.ReadByte();
        int n = r.ReadInt();
        var cubes = new List<ResponseCubePlace>(Math.Max(0, Math.Min(n, 4096)));
        for (int i = 0; i < n; i++)
        {
            int cell = r.ReadInt();
            long owner = r.ReadLong();
            var item = CubeItemInfo.Read(r);
            int group = r.ReadInt();
            int floor = r.ReadInt();
            bool liftable = r.ReadByte() != 0;
            float rotation = r.ReadFloat();
            int house = r.ReadInt();
            string text = null;
            byte type = 0;
            // :10882-10889: only a flag of 1 has a notice
            if (r.ReadByte() == 1) { text = r.ReadUnicodeString(); type = r.ReadByte(); }
            cubes.Add(new ResponseCubePlace(ResponseCubePlace.ModePlace, 0, 0, cell, owner, item, liftable, rotation, house, group, floor, text, type));
        }
        r.ExpectEnd("LoadCubes");
        return new LoadCubes(state, cubes);
    }
}

/// <summary>CubeItemInfo (ugcmapoptions.cpp): a cube's item id, instance id, count and its optional UGC look.</summary>
public sealed class CubeItemInfo
{
    public int ItemId;
    public long InstanceId;
    public long Count;
    /// <summary>The uploaded look (CUgcItemLook), null without one.</summary>
    public UgcLook Look;

    /// <summary>CubeItemInfo::FUN_1408b3860 (@0x1408b3860, ugcmapoptions.cpp:132-137): an item id, a look and the look's
    /// uid (CUgcItemLook m_n18) all nonzero.</summary>
    public bool HasUploadedLook => ItemId != 0 && Look != null && Look.Uid != 0;

    /// <summary>CubeItemInfo::IsSameItem (@0x1408b38c0, ugcmapoptions.cpp:142-166): false for null; without an uploaded look
    /// the other must have none and the same item id; with one the other must have one too, the same item id and the same
    /// look uid.</summary>
    public bool IsSameItem(CubeItemInfo other)
    {
        if (other == null) return false;
        if (!HasUploadedLook)
        {
            if (other.HasUploadedLook) return false;
            return other.ItemId == ItemId;
        }
        if (!other.HasUploadedLook) return false;
        if (ItemId != other.ItemId) return false;
        if (Look == null) return false;
        return Look.Uid == other.Look.Uid;
    }

    /// <summary>CubeItemInfo::FUN_1408b3aa0 (@0x1408b3aa0, ugcmapoptions.cpp:181): i32 item id, i64 instance id, i64 count,
    /// u8 has look, then the look (CUgcItemLook::Read).</summary>
    public static CubeItemInfo Read(ByteReader r)
    {
        var info = new CubeItemInfo { ItemId = r.ReadInt(), InstanceId = r.ReadLong(), Count = r.ReadLong() };
        if (r.ReadByte() != 0) info.Look = ItemReader.ReadUgcLook(r);
        return info;
    }

    /// <summary>CubeItemInfo::FUN_1408b39c0 (@0x1408b39c0, ugcmapoptions.cpp:170): the same fields, the flag 1 when a look
    /// follows.</summary>
    public void Write(ByteWriter w)
    {
        w.WriteInt(ItemId);
        w.WriteLong(InstanceId);
        w.WriteLong(Count);
        w.WriteByte((byte)(Look != null ? 1 : 0));
        if (Look != null) ItemReader.WriteUgcLook(w, Look);
    }
}

/// <summary>
/// Inbound SetCraftMode (RecvOp 0x68, commonfiles/opcodes.h:112), CSceneStateGame::OnSetCraftMode (@0x141723410,
/// scenestategame.cpp:7827-7851): i32 pc id, u8 cube mode; a nonzero mode is followed by the CubeItemInfo and an i32, the
/// craft mode PC::vfunc_135 hands to the cube craft (FUN_141659250, pc.cpp:3040; Unk_PCCubeCraft's m_nMode, 2 = a held
/// lift, cubecraft_2.cpp:332).
/// </summary>
public sealed record SetCraftMode(int Id, byte CubeMode, CubeItemInfo Item, int CraftMode)
{
    public static SetCraftMode Read(ByteReader r)
    {
        int id = r.ReadInt();
        byte mode = r.ReadByte();
        if (mode == 0) { r.ExpectEnd("SetCraftMode"); return new SetCraftMode(id, 0, null, 0); }
        var item = CubeItemInfo.Read(r);
        int craft = r.ReadInt();
        r.ExpectEnd("SetCraftMode");
        return new SetCraftMode(id, mode, item, craft);
    }
}

/// <summary>
/// Inbound LoadCubes modes 1-3, CSceneStateGame::OnLoadCubes (@0x141728110, scenestategame.cpp:10902-10944): u8 mode,
/// i32 n, then n entries:
/// <list type="bullet">
/// <item>mode 1 (:10902-10911): i32 plot, u8 state (FUN_1410bbc00 takes the state and does not use it);</item>
/// <item>mode 2 (:10912-10928): i32 plot, i32 block, unicode the owner's name, i64 the owner's id (SetCubeOwner);</item>
/// <item>mode 3 (:10929-10941): i32 plot, i32 block, u8 state, i64 value (SetSaleState).</item>
/// </list>
/// Null for mode 0 (<see cref="LoadCubes"/>) and for a mode the client does not handle (the switch has no default).
/// </summary>
public sealed record LoadCubesPlots(byte Mode, IReadOnlyList<(int Plot, byte State)> States,
    IReadOnlyList<LoadCubesPlots.PlotOwner> Owners, IReadOnlyList<LoadCubesPlots.PlotSale> Sales)
{
    public const byte ModeStates = 1, ModeOwners = 2, ModeSales = 3;

    public sealed record PlotOwner(int Plot, int Block, string Name, long OwnerId);
    public sealed record PlotSale(int Plot, int Block, byte State, long Value);

    public static LoadCubesPlots Read(ByteReader r)
    {
        byte mode = r.ReadByte();
        if (mode < ModeStates || mode > ModeSales) return null;
        int n = r.ReadInt();
        int cap = Math.Max(0, Math.Min(n, 4096));
        var states = new List<(int, byte)>(mode == ModeStates ? cap : 0);
        var owners = new List<PlotOwner>(mode == ModeOwners ? cap : 0);
        var sales = new List<PlotSale>(mode == ModeSales ? cap : 0);
        for (int i = 0; i < n; i++)
        {
            int plot = r.ReadInt();
            if (mode == ModeStates) { states.Add((plot, r.ReadByte())); continue; }
            int block = r.ReadInt();
            if (mode == ModeOwners) { string name = r.ReadUnicodeString(); owners.Add(new PlotOwner(plot, block, name, r.ReadLong())); }
            else { byte state = r.ReadByte(); sales.Add(new PlotSale(plot, block, state, r.ReadLong())); }
        }
        r.ExpectEnd("LoadCubes");
        return new LoadCubesPlots(mode, states, owners, sales);
    }
}

/// <summary>ResponseCube 0x32 (scenestategame.cpp:10699-10706): i64 the item uid the palette selects (UIUGCCubePaletteDialog::SelectCubeByUid);
/// the uid is read whether or not the palette is open.</summary>
public sealed record ResponseCubeSelectUid(long Uid)
{
    public const byte Mode = 0x32;

    public static ResponseCubeSelectUid Read(ByteReader r)
    {
        var m = new ResponseCubeSelectUid(r.ReadLong());
        r.ExpectEnd("ResponseCube 0x32");
        return m;
    }
}

/// <summary>ResponseCube 0x2a (scenestategame.cpp:10619-10625): u8 row, u8 on (1 is on, anything else off): the home option row's switch
/// (CubeMapInformationService FUN_1410c3e40 into the row map at +0x368). The packet is read whether or not the service exists.</summary>
public sealed record ResponseCubeRowSwitch(byte Row, bool On)
{
    public const byte Mode = 0x2a;

    public static ResponseCubeRowSwitch Read(ByteReader r)
    {
        var m = new ResponseCubeRowSwitch(r.ReadByte(), r.ReadByte() == 1);
        r.ExpectEnd("ResponseCube 0x2a");
        return m;
    }
}

/// <summary>
/// ResponseCube 0x2e (design) and 0x40 (blueprint) (scenestategame.cpp:10655-10697): u8 error; with no error i64 character id, i32 slot, the slot's name, i64 time.
/// An error stops the read (the client shows its build notice and leaves the rest of the body unread).
/// </summary>
public sealed record ResponseCubeSaveSlot(byte Mode, byte Error, long CharacterId, int Slot, string Name, long Time)
{
    public const byte ModeDesign = 0x2e;
    public const byte ModeBlueprint = 0x40;

    public static ResponseCubeSaveSlot Read(ByteReader r, byte mode)
    {
        byte error = r.ReadByte();
        if (error != 0) return new ResponseCubeSaveSlot(mode, error, 0, 0, "", 0);
        // the client never checks the end of the body, so trailing bytes stay unread
        return new ResponseCubeSaveSlot(mode, 0, r.ReadLong(), r.ReadInt(), r.ReadUnicodeString(), r.ReadLong());
    }
}

/// <summary>
/// ResponseCube 0x33 (background), 0x34 (light) and 0x36 (camera) (scenestategame.cpp:10699-10743): u8 error; with no error u8 the chosen
/// entry's index (the home setting's byte, FUN_1410c3560 / FUN_1410c3580 / FUN_1410c35a0, then UgcHomeOptionData::ApplyBg / ApplyLight /
/// ApplyCamera). An error shows its build notice. The client never checks the end of the body, so trailing bytes stay unread.
/// </summary>
public sealed record ResponseCubeHomeOption(byte Mode, byte Error, byte Value)
{
    public const byte ModeBackground = 0x33, ModeLight = 0x34, ModeCamera = 0x36;

    public static ResponseCubeHomeOption Read(ByteReader r, byte mode)
    {
        byte error = r.ReadByte();
        return new ResponseCubeHomeOption(mode, error, error == 0 ? r.ReadByte() : (byte) 0);
    }
}

/// <summary>ResponseCube 0x2b (scenestategame.cpp:10626-10633): u8 row, u8 level: the home option row's level (FUN_1410c3f10 into the map at +0x378).</summary>
public sealed record ResponseCubeRowLevel(byte Row, byte Level)
{
    public const byte Mode = 0x2b;

    public static ResponseCubeRowLevel Read(ByteReader r)
    {
        var m = new ResponseCubeRowLevel(r.ReadByte(), r.ReadByte());
        r.ExpectEnd("ResponseCube 0x2b");
        return m;
    }
}

/// <summary>
/// ResponseCube 0x24 (cube) and 0x43 (blueprint): the server's bill, UIUGCCubeBillDialog's FUN_140ee8190 (@0x140ee8190, uiugccubebilldialog.cpp:277-303)
/// and FUN_140ee83f0 (@0x140ee83f0, :330-358; scenestategame.cpp:10405-10409): u8 count, i32 the description's argument, count times (u8 pay type, i64 amount);
/// the blueprint's then has bool preview. The amounts keep the client's order: a map by pay type, a later row of the same type replaces the earlier.
/// </summary>
public sealed record ResponseCubeBill(byte Mode, int Arg, IReadOnlyList<KeyValuePair<int, long>> Amounts, bool Preview)
{
    public const byte ModeCube = 0x24;
    public const byte ModeBlueprint = 0x43;

    public static ResponseCubeBill Read(ByteReader r, byte mode)
    {
        int count = r.ReadByte();
        int arg = r.ReadInt();
        var map = new SortedDictionary<int, long>();
        for (int i = 0; i < count; i++) { int type = r.ReadByte(); map[type] = r.ReadLong(); }
        bool preview = mode == ModeBlueprint && r.ReadBool();
        // no ExpectEnd: the client's reader of these modes never checks the end, trailing bytes are ignored
        return new ResponseCubeBill(mode, arg, map.ToArray(), preview) { Count = count };
    }

    /// <summary>The row count the packet carried (nCount; the map can hold fewer when a pay type repeats).</summary>
    public int Count { get; init; }
}

/// <summary>CUgcManager::SendRequestCube (@0x14188feb0, ugcmanager_4.cpp:3921): RequestCube (0x37) with the u8 0x3f and nothing
/// else; the blueprint create dialog's agreed terms ask the server for a new blueprint upload with it.</summary>
public sealed record BlueprintUploadRequest : IOutPacket
{
    public const byte Mode = 0x3f;
    public Outbound Op => Outbound.RequestCube;
    public void Write(ByteWriter w) => w.WriteByte(Mode);
}

/// <summary>
/// Inbound ResponseCube mode 0x3f (CUgcManager::FUN_14188ff10 @0x14188ff10, ugcmanager_4.cpp:3931; CSceneStateGame
/// scenestategame.cpp:10835): u8 ok; when ok != 0, i64 itemUid then the new blueprint (<see cref="UgcBlueprint.Read"/>, the
/// reader the item's UGC block uses), which the client sets on that bag item (SetBlueprint, :3952).
/// </summary>
public sealed record ResponseCubeBlueprintUpload(bool Ok, long ItemUid, UgcBlueprint Blueprint)
{
    public const byte Mode = 0x3f;

    public long BlueprintUid => Blueprint?.Uid ?? 0;

    /// <summary>Reads after the leading mode byte 0x3f.</summary>
    public static ResponseCubeBlueprintUpload Read(ByteReader r)
    {
        if (r.ReadByte() == 0) return new ResponseCubeBlueprintUpload(false, 0, null);
        long itemUid = r.ReadLong();
        var blueprint = UgcBlueprint.Read(r);
        r.ExpectEnd("ResponseCube 0x3f");
        return new ResponseCubeBlueprintUpload(true, itemUid, blueprint);
    }
}

/// <summary>UIBlueprintMarketDialog::Preview (@0x140bbc870, uiblueprintmarketdialog.cpp:579-582): RequestCube (0x37) with the u8 0x44
/// and the i64 blueprint uid. The answer being the blueprint bill (<see cref="ResponseCubeBill"/> 0x43) is inferred, not seen.</summary>
public sealed record BlueprintPreviewRequest(long BlueprintUid) : IOutPacket
{
    public const byte Mode = 0x44;
    public Outbound Op => Outbound.RequestCube;
    public void Write(ByteWriter w) { w.WriteByte(Mode); w.WriteLong(BlueprintUid); }
}

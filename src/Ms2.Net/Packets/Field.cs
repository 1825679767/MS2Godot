// Layouts adapted from the Maple2 server (AGPL-3.0, github.com/MS2Community/Maple2) and checked against the restored client and recorded KMS2 traffic.
using System.Numerics;
using Maple2.PacketLib.Tools;
using Ms2.Net.Wire;

namespace Ms2.Net.Packets;

/// <summary>
/// Inbound 0x16, CSceneStateGame::OnRequestFieldEnter @0x14170f930 (scenestategame.cpp:2335): u8 error; on 0, i32 map,
/// u8 field type, u8 instance type, i32 instance id, i32 dungeon id, vec3 position, vec3 rotation, i32 portal. The client
/// passes the last int to WorldService::LoadMap(map, 1, nPortal) @0x141bbbe40, which keeps it (m_2c0, worldservice_1.cpp:3319)
/// for <see cref="ResponseFieldEnter"/>. The server sends it at login and on every move in game.
/// </summary>
public sealed record RequestFieldEnter(byte Error, int MapId, byte FieldType, byte InstanceType, int InstanceId, int DungeonId, Vector3 Position, Vector3 Rotation, int Portal) {
    public static RequestFieldEnter Read(ByteReader r) {
        byte err = r.ReadByte();
        if (err != 0) return new RequestFieldEnter(err, 0, 0, 0, 0, 0, default, default, 0);
        var p = new RequestFieldEnter(0, r.ReadInt(), r.ReadByte(), r.ReadByte(), r.ReadInt(), r.ReadInt(), r.ReadVec3(), r.ReadVec3(), r.ReadInt());
        r.ExpectEnd("RequestFieldEnter"); return p;
    }

    /// <summary>FUN_140930b40 (unit_14092f420_accountsessionstate.cpp:785): the entry's field type (DAT_143ab2878) is 2 or its
    /// instance type (DAT_143ab287c) is 8; the dungeon finder's match button and the room window's enter buttons are shut there.</summary>
    public bool SessionBlocksDungeon => FieldType == 2 || InstanceType == 8;

    /// <summary>OnRequestFieldEnter's last step (scenestategame.cpp:2360-2361), after either outcome: the entry's instance type (DAT_143ab287c) is
    /// 0xd, so GFxSceneService::SetSubScene(0x6200086) follows. 0xd is the server's squad survival instance.</summary>
    public bool EntersInstanceSubScene => InstanceType == 0xd;

    /// <summary>DAT_143ab2878 == 2 (uidungeoncategory.cpp:526): the field type that disables the finder's party search button.</summary>
    public bool PartySearchBlocked => FieldType == 2;
}

/// <summary>
/// Outbound RequestLoadUgcMap (0x0F), CSceneStateGame::vfunc_1 @0x14170d9f0 (scenestategame.cpp:1995-1997): i32 the entry's
/// portal (WorldService FUN_141bd98d0 = LoadMap's nPortal, the same value ResponseFieldEnter carries). The server answers
/// with LoadUgcMap and the field's plots and cubes (LoadCubes).
/// </summary>
public sealed record RequestLoadUgcMap(int Portal) : IOutPacket {
    public Outbound Op => Outbound.RequestLoadUgcMap;
    public void Write(ByteWriter w) => w.WriteInt(Portal);
    public static RequestLoadUgcMap Read(ByteReader r) { var p = new RequestLoadUgcMap(r.ReadInt()); r.ExpectEnd("RequestLoadUgcMap"); return p; }
}

/// <summary>
/// Inbound LoadUgcMap (RecvOp 0x7D, commonfiles/opcodes.h:133), the answer to <see cref="RequestLoadUgcMap"/>:
/// CSceneStateGame::OnLoadUgcMap @0x14170e800 (scenestategame.cpp:2172-2331). i32 mode, i32 map id, u8 has-info; with the
/// info, the house (<see cref="UgcMapHome"/>). Mode 0 answers the field entry at once (ResponseFieldEnter, :2283-2286); any
/// other mode waits for the field's cubes (the Maple2 server writes the plot cube count as the mode). The client drops the
/// whole packet unless WorldService's state is 4, the field loaded (:2174); <see cref="FieldEntry.LoadUgcMap"/> does that.
/// </summary>
public sealed record LoadUgcMap(int Mode, int MapId, UgcMapHome Home)
{
    /// <summary>The packet; <paramref name="accountId"/> is the client's DAT_143ab2820 (OnLoginResult's id,
    /// uiserverlistdialog.cpp:617): only the owner's own house carries its designs and blueprints (:2220). Another account's
    /// house is read up to its permissions and the rest is left unread, as the client leaves it (:2219-2240 reads nothing
    /// more for it); a server that writes the layout counts for a visitor too still loads the house.</summary>
    public static LoadUgcMap Read(ByteReader r, long accountId)
    {
        int mode = r.ReadInt();
        int map = r.ReadInt();
        bool hasInfo = r.ReadByte() != 0;
        var home = hasInfo ? UgcMapHome.Read(r, accountId) : null;
        if (home == null || home.Owner == accountId) r.ExpectEnd("LoadUgcMap");
        return new LoadUgcMap(mode, map, home);
    }
}

/// <summary>
/// OnLoadUgcMap's house info (scenestategame.cpp:2196-2240), the names after the Maple2 server's Home writer: i64 owner,
/// wstr name, wstr message, u8 (nC, FUN_1410c3310; the server writes 0), i32 current architect score (nA), i32 architect
/// score (nB), i32 plot group (nD, f1b4), i32 plot map (nE, f1b8), u8 plot mode (nF), u8 area (nG, default 10), u8 height (nH,
/// default 5), the rule (Unk_UhSetting::Read @0x140b68ec0, ugchomebgdata.cpp:266: u8 background, u8 lighting, u8 camera),
/// u8 n permissions, each u8 set (only 1 is set) and, when set, u8 its value; then, for the client's own account only,
/// u8 n designs and u8 n blueprints, each i32 id, wstr name (ReadUnicodeStringA), i64 time.
/// nE and nD go to CubeMapInformationService f1b8 / f1b4 (:2249-2250, :2295-2296), the pair its indoor admin-only check reads.
/// The other CubeMapInformationService setters (:2247-2280) are Ms2.Net.CubeMapInfo.Apply; rule.Apply (Unk_UhSetting::Apply,
/// :2241) is the session's ApplyHomeSetting.
/// </summary>
public sealed record UgcMapHome(long Owner, string Name, string Message, byte HeadByte, int CurrentArchitectScore, int ArchitectScore,
    int PlotGroup, int PlotMap, byte PlotMode, byte Area, byte Height, byte Background, byte Lighting, byte Camera,
    IReadOnlyList<(bool Set, byte Value)> Permissions, IReadOnlyList<UgcMapLayout> Designs, IReadOnlyList<UgcMapLayout> Blueprints)
{
    public static UgcMapHome Read(ByteReader r, long accountId)
    {
        long owner = r.ReadLong();
        string name = r.ReadUnicodeString(), message = r.ReadUnicodeString();
        byte head = r.ReadByte();
        int current = r.ReadInt(), score = r.ReadInt(), group = r.ReadInt(), map = r.ReadInt();
        byte mode = r.ReadByte(), area = r.ReadByte(), height = r.ReadByte();
        byte background = r.ReadByte(), lighting = r.ReadByte(), camera = r.ReadByte();
        int n = r.ReadByte();
        var permissions = new List<(bool, byte)>(n);
        for (int i = 0; i < n; i++)
        {
            bool set = r.ReadByte() == 1;
            permissions.Add((set, set ? r.ReadByte() : (byte) 0));
        }
        var designs = new List<UgcMapLayout>();
        var blueprints = new List<UgcMapLayout>();
        if (owner == accountId)
        {
            ReadLayouts(r, designs);
            ReadLayouts(r, blueprints);
        }
        return new UgcMapHome(owner, name, message, head, current, score, group, map, mode, area, height, background, lighting, camera,
            permissions, designs, blueprints);
    }

    static void ReadLayouts(ByteReader r, List<UgcMapLayout> into)
    {
        int n = r.ReadByte();
        for (int i = 0; i < n; i++) into.Add(new UgcMapLayout(r.ReadInt(), r.ReadUnicodeString(), r.ReadLong()));
    }
}

/// <summary>A saved house design or blueprint in <see cref="UgcMapHome"/> (UGCMapDesignInfo / UGCMapBlueprintInfo m_nId,
/// m_strName, m_nTime).</summary>
public sealed record UgcMapLayout(int Id, string Name, long Time);

/// <summary>
/// Outbound 0x10 (scenestategame.cpp:2284, OnLoadUgcMap; also CubeMapInformationService, cubemapinformationservice_3.cpp:5703):
/// the portal of the entry (WorldService FUN_141bd98d0 @0x141bd98d0 = LoadMap's nPortal), sent once the map has loaded.
/// </summary>
public sealed record ResponseFieldEnter(int Portal) : IOutPacket {
    public Outbound Op => Outbound.ResponseFieldEnter;
    public void Write(ByteWriter w) => w.WriteInt(Portal);
    public static ResponseFieldEnter Read(ByteReader r) { var p = new ResponseFieldEnter(r.ReadInt()); r.ExpectEnd("ResponseFieldEnter"); return p; }
}

/// <summary>
/// Outbound RequestMoveField (0x6C) mode 0, MyPC::SendRequestMoveFieldMode0 @0x14152a0c0 (mypc.cpp:3143) through the
/// payload encoder @0x1401fa9a0: u8 0, i32 current map (DAT_143ab2870), i32 portal id, i32, i32, wstr (+0x10, the call's
/// last argument), wstr (+0x18, the call's fifth argument: the password the password portal's box passes,
/// actionkeyobject.cpp:1160). The portal action (FUN_140956370, actionkeyobject.cpp:1136) sends (portal id, 0, 0, "", "")
/// for a default portal.
/// </summary>
public sealed record RequestMoveFieldPortal(int MapId, int PortalId, int A = 0, int B = 0, string First = "", string Password = "") : IOutPacket {
    public Outbound Op => Outbound.RequestMoveField;
    public void Write(ByteWriter w) {
        w.WriteByte(0); w.WriteInt(MapId); w.WriteInt(PortalId); w.WriteInt(A); w.WriteInt(B);
        w.WriteUnicodeString(First ?? ""); w.WriteUnicodeString(Password ?? "");
    }
}

/// <summary>Inbound 0x18.</summary>
public sealed record FieldRemoveUser(int ObjectId) {
    public static FieldRemoveUser Read(ByteReader r) { var p = new FieldRemoveUser(r.ReadInt()); r.ExpectEnd("FieldRemoveUser"); return p; }
}

/// <summary>Inbound 0x14: the sync number (a byte), also echoed as the first byte of outbound UserSync.</summary>
public sealed record SyncNumber(byte Number) {
    public static SyncNumber Read(ByteReader r) { var p = new SyncNumber(r.ReadByte()); r.ExpectEnd("SyncNumber"); return p; }
}

/// <summary>
/// Inbound 0x15, the first part: object id, character id, channel, exp, rest exp, meso, then the wallet longs.
/// The map unlock lists and urls that follow are read too. Layout from the server writer; the client reader is scenestategame.cpp OnServerEnter.
/// </summary>
public sealed class ServerEnter {
    public int ObjectId; public long CharacterId; public short Channel; public long Exp, RestExp, Meso;
    public long[] Wallet; // 4 meret slots, 1 game meret etc.: 4 + 4... as written: meret, 0, 0, 0, gameMeret, then 9 more
    public string Picture; public byte Unknown;
    public int[] UnlockedMaps, UnlockedTaxis;
    public long ChampionGuildId; public string ChampionGuildName, Url1, Url2, Url3;

    public static ServerEnter Read(ByteReader r) => Read(r, ProtocolProfile.Kms2525);

    /// <summary>
    /// GMS2 form (upstream ServerEnterPacket.cs): a second flag byte after the picture, and five trailing strings (empty, url, empty,
    /// url pattern, empty) after the champion guild id instead of the KMS2 guild name plus three urls. STILL-OPEN: the client's use of
    /// the extra byte and strings is not recovered; they are kept raw in <see cref="Gms2Flag"/> and <see cref="Gms2Strings"/>.
    /// </summary>
    public static ServerEnter Read(ByteReader r, ProtocolProfile profile) {
        if (profile.IsGms2) return ReadGms2(r);
        var s = new ServerEnter { ObjectId = r.ReadInt(), CharacterId = r.ReadLong(), Channel = r.ReadShort(), Exp = r.ReadLong(), RestExp = r.ReadLong(), Meso = r.ReadLong() };
        s.Wallet = new long[5 + 9];
        for (int i = 0; i < s.Wallet.Length; i++) s.Wallet[i] = r.ReadLong();
        s.Picture = r.ReadUnicodeString(); s.Unknown = r.ReadByte();
        s.UnlockedMaps = ReadInts(r); s.UnlockedTaxis = ReadInts(r);
        s.ChampionGuildId = r.ReadLong(); s.ChampionGuildName = r.ReadUnicodeString();
        s.Url1 = r.ReadUnicodeString(); s.Url2 = r.ReadUnicodeString(); s.Url3 = r.ReadUnicodeString();
        r.ExpectEnd("ServerEnter"); return s;
    }
    public byte Gms2Flag; public string[] Gms2Strings;
    static ServerEnter ReadGms2(ByteReader r) {
        var s = new ServerEnter { ObjectId = r.ReadInt(), CharacterId = r.ReadLong(), Channel = r.ReadShort(), Exp = r.ReadLong(), RestExp = r.ReadLong(), Meso = r.ReadLong() };
        s.Wallet = new long[5 + 9];
        for (int i = 0; i < s.Wallet.Length; i++) s.Wallet[i] = r.ReadLong();
        s.Picture = r.ReadUnicodeString(); s.Unknown = r.ReadByte(); s.Gms2Flag = r.ReadByte();
        s.UnlockedMaps = ReadInts(r); s.UnlockedTaxis = ReadInts(r);
        s.ChampionGuildId = r.ReadLong();
        s.Gms2Strings = new string[5];
        for (int i = 0; i < 5; i++) s.Gms2Strings[i] = r.ReadUnicodeString();
        r.ExpectEnd("ServerEnter"); return s;
    }
    static int[] ReadInts(ByteReader r) { int n = (ushort) r.ReadShort(); var a = new int[n]; for (int i = 0; i < n; i++) a[i] = r.ReadInt(); return a; }
}

/// <summary>
/// Inbound 0x37 (CSceneStateGame::OnExpUp, scenestategame.cpp:4129): u8 mode. Mode 0: i64 gained exp, u16 message type, i64
/// the exp counter (DAT_143ab28a0), i64 the rest exp (DAT_143ab28a8), i32 an npc id (the gain shows over that npc when it is in
/// the field), bool. Mode 1: i64 the rest exp only. Other modes carry nothing the client reads.
/// </summary>
public sealed record ExpUp(byte Mode, long Gained, int Type, long Total, long Rest, int NpcId, bool Flag) {
    public static ExpUp Read(ByteReader r) {
        byte mode = r.ReadByte();
        if (mode == 0) {
            long gained = r.ReadLong(); int type = (ushort) r.ReadShort(); long total = r.ReadLong(), rest = r.ReadLong();
            return new ExpUp(0, gained, type, total, rest, r.ReadInt(), r.ReadByte() != 0);
        }
        return mode == 1 ? new ExpUp(1, 0, 0, 0, r.ReadLong(), 0, false) : new ExpUp(mode, 0, 0, 0, 0, 0, false);
    }
}

/// <summary>Inbound 0x38 (CSceneStateGame::OnLevelUp, scenestategame.cpp:9511): i32 object id, u16 the new level.</summary>
public sealed record LevelUp(int ObjectId, int Level) {
    /// <summary>OnLevelUp's raise branch (scenestategame.cpp:9520): the new level above the PC's old one (the level-up effect, the
    /// inventory's button state and the game menu's MarkDirty).</summary>
    public bool Raises(int oldLevel) => Level > oldLevel;
    public static LevelUp Read(ByteReader r) {
        var l = new LevelUp(r.ReadInt(), (ushort) r.ReadShort());
        // The client stops after the i16 level (OnLevelUp, scenestategame.cpp:9511); the KMS2 server sends the level as an i32 (2 more bytes, high half 0).
        if (r.Available == 2) r.ReadShort();
        r.ExpectEnd("LevelUp"); return l;
    }
}

/// <summary>Inbound 0x39 (CSceneStateGame::OnMeso, scenestategame.cpp:7006): i64 the meso balance (DAT_143ab2898), i32 the
/// kind of the change (FUN_1413612c0's nType).</summary>
public sealed record MesoUpdate(long Balance, int Kind) {
    public static MesoUpdate Read(ByteReader r) { var m = new MesoUpdate(r.ReadLong(), r.ReadInt()); r.ExpectEnd("Meso"); return m; }
}

/// <summary>Inbound 0x7E (CSceneStateGame::FUN_14172f500 @0x14172f500, scenestategame.cpp:11335): 3 add player, 4 remove, 5 update
/// player; 6 add template object, 7 remove, 8 update (kind and position); 9 add spawn-point object, 10 remove, 11 update.
/// Every body is read to its end (the client reads the same fields, and the sniffs end there).</summary>
public sealed class ProxyGameObj {
    public byte Command;
    public int ObjectId; public long CharacterId, AccountId; public string Name, Picture, Motto; public bool IsDead;
    public Vector3 Position; public short Level; public short JobCode; public int Job;
    public int HomePlotMapId, HomePlotNumber, HomeApartmentNumber; public string HomeName; public int GearScore; public short State;
    public int AchievementCombat, AchievementAdventure, AchievementLifestyle;

    // Commands 6..11 (scenestategame.cpp:11392-11447). Kind = the u8 the client keeps in kind; TemplateId = the template (6) or the
    // spawn-point object's table id (9); Extra = the i32 after the kind (6) or the one before the table id (9).
    public byte Kind; public int TemplateId, Extra;

    // Command 4 (remove) and 5 (update, flag driven): CSceneStateGame::FUN_14172f500
    public int UpdateFlags; public byte UpdateKind; public Vector3? UpdatePosition; public short UpdateLevel;
    public short UpdateJobCode; public int UpdateJob; public string UpdateMotto; public int UpdateGearScore; public short UpdateState;

    /// <summary>Takes a command 5 update's fields, each by its flag (scenestategame.cpp:11368-11388); the added proxy keeps them.</summary>
    public void Take(ProxyGameObj update) {
        int f = update.UpdateFlags;
        if ((f & 1) != 0) IsDead = update.UpdateKind != 0;
        if ((f & 2) != 0) Position = update.UpdatePosition ?? Position;
        if ((f & 4) != 0) Level = update.UpdateLevel;
        if ((f & 8) != 0) { JobCode = update.UpdateJobCode; Job = update.UpdateJob; }
        if ((f & 0x10) != 0) Motto = update.UpdateMotto;
        if ((f & 0x20) != 0) GearScore = update.UpdateGearScore;
        if ((f & 0x40) != 0) State = update.UpdateState;
    }

    public static ProxyGameObj Read(ByteReader r) {
        var p = new ProxyGameObj { Command = r.ReadByte() };
        if (p.Command == 4) { p.ObjectId = r.ReadInt(); r.ExpectEnd("ProxyGameObj.Remove"); return p; }
        if (p.Command == 5) {
            p.ObjectId = r.ReadInt();
            int f = p.UpdateFlags = r.ReadByte();
            if ((f & 1) != 0) p.UpdateKind = r.ReadByte();
            if ((f & 2) != 0) p.UpdatePosition = r.ReadVec3();
            if ((f & 4) != 0) p.UpdateLevel = r.ReadShort();
            if ((f & 8) != 0) { p.UpdateJobCode = r.ReadShort(); p.UpdateJob = r.ReadInt(); }
            if ((f & 0x10) != 0) p.UpdateMotto = r.ReadUnicodeString();
            if ((f & 0x20) != 0) p.UpdateGearScore = r.ReadInt();
            if ((f & 0x40) != 0) p.UpdateState = r.ReadShort();
            r.ExpectEnd("ProxyGameObj.Update"); return p;
        }
        if (p.Command == 6) {
            p.ObjectId = r.ReadInt(); p.TemplateId = r.ReadInt(); p.Kind = r.ReadByte(); p.Extra = r.ReadInt(); p.Position = r.ReadVec3();
            r.ExpectEnd("ProxyGameObj.AddTemplate"); return p;
        }
        if (p.Command == 9) {
            p.ObjectId = r.ReadInt(); p.Extra = r.ReadInt(); p.TemplateId = r.ReadInt(); p.Kind = r.ReadByte(); p.Position = r.ReadVec3();
            r.ExpectEnd("ProxyGameObj.AddSpawn"); return p;
        }
        if (p.Command == 8 || p.Command == 11) {
            p.ObjectId = r.ReadInt(); p.Kind = r.ReadByte(); p.Position = r.ReadVec3();
            r.ExpectEnd("ProxyGameObj.UpdateObject"); return p;
        }
        if (p.Command == 7 || p.Command == 10) { p.ObjectId = r.ReadInt(); r.ExpectEnd("ProxyGameObj.RemoveObject"); return p; }
        if (p.Command != 3) return p;   // the client reads nothing for any other mode (FUN_14172f500 has no else branch)
        p.ObjectId = r.ReadInt(); p.CharacterId = r.ReadLong(); p.AccountId = r.ReadLong();
        p.Name = r.ReadUnicodeString(); p.Picture = r.ReadUnicodeString(); p.Motto = r.ReadUnicodeString();
        p.IsDead = r.ReadBool(); p.Position = r.ReadVec3(); p.Level = r.ReadShort();
        p.JobCode = r.ReadShort(); p.Job = r.ReadInt();
        p.HomePlotMapId = r.ReadInt(); p.HomePlotNumber = r.ReadInt(); p.HomeApartmentNumber = r.ReadInt(); p.HomeName = r.ReadUnicodeString();
        p.GearScore = r.ReadInt(); p.State = r.ReadShort();
        p.AchievementCombat = r.ReadInt(); p.AchievementAdventure = r.ReadInt(); p.AchievementLifestyle = r.ReadInt();
        r.ExpectEnd("ProxyGameObj.AddPlayer"); return p;
    }
}

/// <summary>RideOnAction (ReadRideOnAction, commonfiles/rideonaction.cpp): u8 type, i32, i32, bool; type 1 adds i32 item id, i64 uid, a ugc look; type 2 adds i32, i16.</summary>
public sealed record RideOnAction(byte Type, int RideId, int ObjectId, bool Flag, int ItemId, long ItemUid, int Extra, short ExtraShort, UgcLook Look = null) {
    /// <summary>PCBase::vfunc_120 (pcbase.cpp:3296-3301) and RideeItemInfo::IsValid (@0x140897300, ugcdef.cpp:2358-2364):
    /// type 1 (RideOnActionUseItem) with nonzero item id and look uid (CUgcItemLook m_n18).</summary>
    public bool HasUploadedLook => Type == 1 && ItemId != 0 && Look != null && Look.Uid != 0;

    static RideOnAction ReadBody(ByteReader r, byte type, ProtocolProfile profile) {
        int rideId = r.ReadInt(), obj = r.ReadInt(); bool flag = !profile.IsGms2 && r.ReadBool();
        int itemId = 0; long uid = 0; int extra = 0; short es = 0; UgcLook look = null;
        if (type == 1) { itemId = r.ReadInt(); uid = r.ReadLong(); look = ItemReader.ReadUgcLook(r); }
        else if (type == 2) { extra = r.ReadInt(); es = r.ReadShort(); }
        return new RideOnAction(type, rideId, obj, flag, itemId, uid, extra, es, look);
    }

    /// <summary>ReadRideOnAction (@0x14077deb0, rideonaction.cpp:46) as OnResponseRide and OnAddUser use it: a type above 3 has no
    /// case, reads as null and nothing after the type byte is read. GMS2 (upstream RideOnAction.WriteTo) has no flag byte after the
    /// object id.</summary>
    public static RideOnAction TryRead(ByteReader r, ProtocolProfile profile) {
        byte type = r.ReadByte();
        return type > 3 ? null : ReadBody(r, type, profile);
    }
}

/// <summary>One buff in a FieldAddUser list or an add-buff packet (AdditionalCli::FUN_14096be10): owner header (3 i32), state (i32, i32 end tick?, i32 skill id, i16 level, i32 overlap count, u8), i64 shield value.</summary>
public sealed record Buff(int OwnerObjectId, int BuffObjectId, int CasterObjectId, int StartTick, int EndTick, int SkillId, short Level, int OverlapCount, byte Enabled, long Shield) {
    public static Buff Read(ByteReader r) => new(r.ReadInt(), r.ReadInt(), r.ReadInt(), r.ReadInt(), r.ReadInt(), r.ReadInt(), r.ReadShort(), r.ReadInt(), r.ReadByte(), r.ReadLong());
}

/// <summary>
/// Inbound 0x17, decoded to the last byte (client reader: CSceneStateGame::OnAddUser, scenestategame.cpp).
/// </summary>
public sealed class FieldAddUser {
    public int ObjectId;
    public UserBlock User;
    public int SkillRank, SkillJobCode;
    public List<(int Id, int Level, bool Notify, bool Learned)> Skills = new();
    /// <summary>The whole skill book block (rank, job group, skills with their extra flag).</summary>
    public SkillBook Book;
    public Vector3 Position, Rotation;
    /// <summary>The player stats block: 3 sets (total, base, current) of health (i64), attack speed, move speed, mount speed, jump height.</summary>
    public (long Health, int AttackSpeed, int MoveSpeed, int MountSpeed, int JumpHeight)[] Stats = new (long, int, int, int, int)[3];
    public bool InBattle;
    public RideOnAction Ride; public (int Key, byte Value)[] Passengers = Array.Empty<(int, byte)>();
    public List<Buff> Buffs = new();
    public EquipItem Pet;
    /// <summary>The cube block (scenestategame.cpp:11189-11192): u8 the cube mode, the CubeItemInfo, i32 the craft mode, handed
    /// to PC::vfunc_135 (pc.cpp:3068).</summary>
    public byte CubeMode; public CubeItemInfo CubeItem; public int CraftMode;
    public SkinColor Skin; public string Picture;
    public List<EquipItem> Equips = new(); public List<EquipItem> Outfit2 = new(); public List<EquipItem> Badges = new();
    /// <summary>The player's four-slot item holder (PCItemCooldowns::ReadFromStream @0x140c860b0, pcitemcooldowns.cpp:45), by slot;
    /// null where the slot is empty. Nothing in the client was found that shows another player's.</summary>
    public readonly EquipItem[] HeldItems = new EquipItem[4];
    public long SkinTabStart, SkinTabEnd;
    public short BuffCount;
    /// <summary>The revival end tick, revival count and revival flag after the buffs (scenestategame.cpp:11280-11281).</summary>
    public uint RevivalEndTick; public int RevivalCount; public bool RevivalFlag;
    public int Title; public short Insignia; public bool InsigniaShown;
    public int PvpPoint; public byte PvpTeam, PvpMode;   // CPvPInfo::ReadPointTeamMode (pvpinfo.cpp:156-161): m_nPoint, m_nTeam, m_nMode
    public byte Team;                                    // PCBase::FUN_141678340 (m_unk_af8): the team field property 5's symbol picks by
    /// <summary>The pet block was read (PC::ReadPetItem, scenestategame.cpp:11286).</summary>
    public bool HasPet;
    /// <summary>The summoned pet's field object id (PCBase m_unk_b70, scenestategame.cpp:11285), 0 for none.</summary>
    public int PetObjectId;
    /// <summary>The premium club time i64 (PC::FUN_141662d60 = m_n1190, scenestategame.cpp:11287): IsVip (pc.cpp:2209) is true
    /// while it is in the future. STILL-OPEN: OnPremiumClub (scenestategame.cpp:8427) refreshes it mid-session; not parsed.</summary>
    public long PremiumTime;
    /// <summary>The i32 after the premium time (PCBase::FUN_141678300 = m_unk_af4, scenestategame.cpp:11288): the cube cell the
    /// PC stood on last, which a glide takes its start height from (StateGlide::vfunc_4).</summary>
    public int StandCell;
    /// <summary>The wedding state i16 right after the premium time (PC::FUN_141662e30 = m_n1220, scenestategame.cpp:11291);
    /// vfunc_146 (pc.cpp:2218) takes 2, 3 and 4 as the married states a wedding-limited item needs.</summary>
    public short WeddingState;
    /// <summary>GMS2 only: the number of parts of the survival maps' tail (CTailEffectObject of the PC).</summary>
    public int TailParts;
    /// <summary>GMS2 only: the skins of the survival maps the player wears (commonfiles/syncvaluemap.h), kind to value: 0 the tail effect's
    /// id, 1 the mount's item id, 2 the glider's item id. A later entry of a kind replaces the earlier one.</summary>
    public readonly Dictionary<int, string> SurvivalSkins = new();
    /// <summary>The four values after the ride block (CSceneStateGame, scenestategame.cpp:11217-11224): i32 PC::FUN_14165f090
    /// (m_n1038; pc.cpp:853 passes it to FUN_14165f1f0 when nothing is held), then the architect score: i64 the month it counts in (m_n1140),
    /// i32 that month's count (m_n1148), i32 the score (m_n114c).</summary>
    public int HeldObject; public long HomeCommendMonth; public int HomeCommendMonthly, HomeCommendPoint;

    public static FieldAddUser Read(ByteReader r, string locale = "KR") => Read(r, locale, ProtocolProfile.Kms2525);

    public static FieldAddUser Read(ByteReader r, ProtocolProfile profile) => Read(r, "KR", profile);

    /// <summary>The packet for a profile. GMS2 (upstream FieldPacket.AddPlayer): the user block with locale "NA", the skill block in its per-type
    /// layout (<see cref="SkillBook.Read(ByteReader, ProtocolProfile)"/>), the ride action without the KMS flag byte, equips, badges and the pet
    /// in the GMS2 item layout, and before the wedding state the number of tail parts and the survival skins (OnFieldAddUser @0x140c0dfd0,
    /// @0x140427970, @0x14048e470: i32 parts, i32 count, count x (i32 kind, string value)). The rest is the same as KMS2.</summary>
    public static FieldAddUser Read(ByteReader r, string locale, ProtocolProfile profile) {
        bool gms = profile.IsGms2;
        var f = new FieldAddUser { ObjectId = r.ReadInt(), User = UserBlock.Read(r, gms ? "NA" : locale) };
        f.Book = SkillBook.Read(r, profile);     // the job system block JobSystem::vfunc_7 reads (the Job packet's layout)
        f.SkillRank = f.Book.Rank; f.SkillJobCode = f.Book.JobGroup;
        foreach (var sk in f.Book.Skills) f.Skills.Add((sk.SkillId, sk.Level, sk.Changed, sk.Learned));
        f.Position = r.ReadVec3(); f.Rotation = r.ReadVec3();
        r.ReadByte();
        var stats = PcStat.ReadRows(r, r.ReadByte());   // PC::vfunc_91, the same body as the Stat packet's
        for (int i = 0; i < 3; i++) {
            long Of(byte stat) => stats.TryGetValue(stat, out var v) ? v[i] : 0;
            f.Stats[i] = (Of(PcStat.Health), (int) Of(PcStat.AttackSpeed), (int) Of(PcStat.MovementSpeed), (int) Of(PcStat.MountSpeed), (int) Of(PcStat.JumpHeight));
        }
        f.InBattle = r.ReadBool();
        f.CubeMode = r.ReadByte();
        f.CubeItem = CubeItemInfo.Read(r);
        f.CraftMode = r.ReadInt();
        f.Skin = new SkinColor(r.ReadRgba(), r.ReadRgba());
        f.Picture = r.ReadUnicodeString();
        if (r.ReadBool()) {
            f.Ride = RideOnAction.TryRead(r, profile);   // an unknown type is no ride; the passengers follow either way (scenestategame.cpp:11203-11213)
            f.Passengers = new (int, byte)[r.ReadByte()];
            for (int i = 0; i < f.Passengers.Length; i++) f.Passengers[i] = (r.ReadInt(), r.ReadByte());
        }
        f.HeldObject = r.ReadInt(); f.HomeCommendMonth = r.ReadLong(); f.HomeCommendMonthly = r.ReadInt(); f.HomeCommendPoint = r.ReadInt();

        using (var b = r.ReadDeflated()) {
            int n = b.ReadByte();
            for (int i = 0; i < n; i++) f.Equips.Add(ItemReader.ReadEquip(b, profile));
            b.ReadBool();
            f.SkinTabStart = b.ReadLong(); f.SkinTabEnd = b.ReadLong();
            n = b.ReadByte();
            for (int i = 0; i < n; i++) { var it = ItemReader.ReadEquip(b, profile); it.Variant = 2; f.Outfit2.Add(it); }   // SetVariant(2), scenestategame.cpp:11263
            b.ExpectEnd("FieldAddUser equips");
        }
        using (var b = r.ReadDeflated()) ReadHeldItems(b, f.HeldItems, profile);
        using (var b = r.ReadDeflated()) {
            int n = b.ReadByte();
            for (int i = 0; i < n; i++) f.Badges.Add(ItemReader.ReadBadge(b, profile));
            b.ExpectEnd("FieldAddUser badges");
        }
        f.BuffCount = r.ReadShort();
        for (int i = 0; i < (ushort) f.BuffCount; i++) f.Buffs.Add(Buff.Read(r));
        f.RevivalEndTick = (uint)r.ReadInt(); f.RevivalCount = r.ReadInt(); f.RevivalFlag = r.ReadByte() != 0;   // PC::FUN_141661b20, FUN_141661ba0 (scenestategame.cpp:11280-11281)
        f.PvpPoint = r.ReadInt(); f.PvpTeam = r.ReadByte(); f.PvpMode = r.ReadByte();   // GetPvPInfo()->ReadPointTeamMode (:11282)
        f.Title = r.ReadInt(); f.Insignia = r.ReadShort(); f.InsigniaShown = r.ReadBool();
        f.PetObjectId = r.ReadInt();   // PCBase::FUN_141676980 (m_unk_b70, scenestategame.cpp:11285): the summoned pet's object id
        f.HasPet = r.ReadBool();
        if (f.HasPet) f.Pet = ItemReader.ReadPetItem(r, profile);
        f.PremiumTime = r.ReadLong(); f.StandCell = r.ReadInt(); f.Team = r.ReadByte();   // FUN_141678300, FUN_141678340 (:11288-11289)
        if (gms) {
            f.TailParts = r.ReadInt();
            int skins = r.ReadInt();
            for (int i = 0; i < skins; i++) f.SurvivalSkins[r.ReadInt()] = r.ReadString();
        }
        f.WeddingState = r.ReadShort();
        r.ExpectEnd("FieldAddUser");
        return f;
    }

    /// <summary>
    /// PCItemCooldowns::ReadFromStream @0x140c860b0 (pcitemcooldowns.cpp:45): u8 count, then per entry i32 item id, i64 uid, i16 slot,
    /// i32 rarity and the item body; a later entry of a slot replaces the earlier one. A slot of 4 or more ends the read there and the
    /// rest of the block stays unread (<c>if (nSlot >= 4) break;</c>). STILL-OPEN: no GMS2 packet with an entry was seen, its body is
    /// read in that profile's item layout.
    /// </summary>
    static void ReadHeldItems(ByteReader b, EquipItem[] slots, ProtocolProfile profile) {
        int n = b.ReadByte();
        for (int i = 0; i < n; i++) {
            int id = b.ReadInt(); long uid = b.ReadLong(); short slot = b.ReadShort(); int rarity = b.ReadInt();
            if (slot >= slots.Length) return;
            if (slot < 0) throw new PacketLayoutException($"FieldAddUser held item slot {slot}");
            var it = ItemReader.ReadItem(b, id, rarity, profile);
            it.Uid = uid;
            slots[slot] = it;
        }
        b.ExpectEnd("FieldAddUser held items");
    }
}

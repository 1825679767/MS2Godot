// Layout from the restored client's CPartyManager::OnParty (partymanager.cpp:447; RecvOp::Party 0x53) and the member record it
// reads, Unk_UserProxy::FUN_1408eeb60 (commonfiles/userproxy.cpp:1367).
using Maple2.PacketLib.Tools;

namespace Ms2.Net.Packets;

/// <summary>
/// A party member's user record (Unk_UserProxy::FUN_1408eeb60, userproxy.cpp:1367). The fields the client's party code reads are
/// kept; the others are read past and written as zeros (the KR platform block, the clubs and the lists as empty).
/// </summary>
public sealed class PartyUser {
    public long AccountId;      // m_0
    public long CharacterId;    // m_8
    public string Name = "";    // SetName
    /// <summary>m_28: the field CountOnlineMembersOutsideTutorial (partymanager.cpp:847) and the world map's member icons
    /// (uiworldmapdialog.cpp:1263) look up. The Maple2 server writes the member's map id in both m_28 and m_2c.</summary>
    public int CurrentMapId;
    public int MapId;           // m_2c: the field (string table 3, the map name)
    public int MapInstanceId;   // m_30: compared when the channel is 0 (a dungeon)
    public short Level;         // m_34
    public ushort Channel;      // m_38: 0 in a dungeon
    public int JobGroup;        // m_3c: the job group (the popup menu target's m_n20)
    public int Job;             // m_40: the job code the movie's job icon frame is named by ("_" + job)
    public int MaxHp;           // m_44
    public int Hp;              // m_48
    public short TombFlags;     // m_4c: GetTombType reads the low two bits
    public int GearScore;       // m_d0
    public (int, int, int) Trophy;  // m_d4 (Unk_IntTriple): the trophy counts; the popup menu shows their sum
    public string Picture = ""; // SetImage
    public byte ReturnUserKind; // m_180: 2 = a returning user (the return icon)
    public bool IsSleeping;     // m_184: FUN_141637c40's state 2 (the movie's kStateSleep: the member's sleep icon)

    /// <summary>GetTombType @0x1408f1cf0 (userproxy.cpp:1895): m_4c &amp; 3 is 1 or 2, else 0.</summary>
    public int TombType => (TombFlags & 3) is 1 or 2 ? TombFlags & 3 : 0;

    public static PartyUser Read(ByteReader r) => Read(r, ProtocolProfile.Kms2525);

    public static PartyUser Read(ByteReader r, ProtocolProfile profile) {
        var u = new PartyUser();
        u.AccountId = r.ReadLong();
        u.CharacterId = r.ReadLong();
        u.Name = r.ReadUnicodeString();
        r.ReadByte(); r.ReadByte();                    // m_14, m_78
        r.ReadLong();                                  // m_18
        r.ReadInt();                                   // m_20
        u.CurrentMapId = r.ReadInt();                  // m_28
        u.MapId = r.ReadInt();
        u.MapInstanceId = r.ReadInt();
        u.Level = r.ReadShort();
        u.Channel = (ushort) r.ReadShort();
        u.JobGroup = r.ReadInt();                      // m_3c
        u.Job = r.ReadInt();
        u.MaxHp = r.ReadInt();
        u.Hp = r.ReadInt();
        u.TombFlags = r.ReadShort();
        r.ReadLong(); r.ReadLong(); r.ReadLong();      // m_50, m_b0, m_b8
        r.ReadInt();                                   // m_c0
        r.ReadFloat(); r.ReadFloat(); r.ReadFloat();   // m_c4 (ReadVector3)
        u.GearScore = r.ReadInt();
        r.ReadInt(); r.ReadInt();                      // m_58[2]
        r.ReadLong();                                  // m_70
        u.Trophy = (r.ReadInt(), r.ReadInt(), r.ReadInt());   // m_d4 (Unk_IntTriple::ReadFrom)
        r.ReadLong();                                  // m_80
        r.ReadUnicodeString();                         // FUN_1408f0950
        r.ReadUnicodeString();                         // FUN_1408f08c0
        u.Picture = r.ReadUnicodeString();             // ReadUnicodeStringA: the same u16 + UTF-16 on the wire
        int clubs = r.ReadByte();                      // DecodeClubs: Club::UserClub::FUN_14020cfc0 (clubcommon.cpp:248)
        for (int i = 0; i < clubs; i++)
            if (r.ReadByte() == 1) { r.ReadLong(); r.ReadUnicodeString(); }
        r.ReadByte();                                  // m_24
        for (int i = 0; i < 12; i++) r.ReadInt();      // m_140[12]
        r.ReadUnicodeString(); r.ReadLong();           // m_330: CKRPlatformProxy::vfunc_6 (userproxy.cpp:279; region 0, KMS)
        if (profile.IsGms2) { r.ReadLong(); r.ReadLong(); }   // the GMS2 platform proxy's two i64 (upstream PlayerInfo.WriteTo)
        // GMS2 reads the rest as KMS does (0x1404cd6f4-0x1404cd88b): the set, u8 m_180, bool m_184, the six values, both lists
        int set = r.ReadInt();                         // FUN_1408f1110 per value
        for (int i = 0; i < set; i++) r.ReadLong();
        u.ReturnUserKind = r.ReadByte();
        u.IsSleeping = r.ReadBool();
        r.ReadLong(); r.ReadInt(); r.ReadInt(); r.ReadLong(); r.ReadInt(); r.ReadLong();   // m_188 .. m_1b0
        int a = r.ReadInt(); for (int i = 0; i < a; i++) r.ReadLong();   // m_1b8
        int b = r.ReadInt(); for (int i = 0; i < b; i++) r.ReadLong();   // m_1e8
        r.ReadShort();                                 // m_1ac
        r.ReadLong();                                  // m_88
        return u;
    }

    /// <summary>Writes the record in the layout <see cref="Read"/> takes (tests and offline fixtures).</summary>
    public void Write(ByteWriter w) => Write(w, ProtocolProfile.Kms2525);

    public void Write(ByteWriter w, ProtocolProfile profile) {
        w.WriteLong(AccountId); w.WriteLong(CharacterId); w.WriteUnicodeString(Name);
        w.WriteByte(0); w.WriteByte(0); w.WriteLong(0); w.WriteInt(0); w.WriteInt(CurrentMapId);
        w.WriteInt(MapId); w.WriteInt(MapInstanceId); w.WriteShort(Level); w.WriteShort((short) Channel);
        w.WriteInt(JobGroup); w.WriteInt(Job); w.WriteInt(MaxHp); w.WriteInt(Hp); w.WriteShort(TombFlags);
        w.WriteLong(0); w.WriteLong(0); w.WriteLong(0); w.WriteInt(0);
        w.WriteFloat(0); w.WriteFloat(0); w.WriteFloat(0);
        w.WriteInt(GearScore); w.WriteInt(0); w.WriteInt(0); w.WriteLong(0);
        w.WriteInt(Trophy.Item1); w.WriteInt(Trophy.Item2); w.WriteInt(Trophy.Item3); w.WriteLong(0);
        w.WriteUnicodeString(""); w.WriteUnicodeString(""); w.WriteUnicodeString(Picture);
        w.WriteByte(0);                                // no clubs
        w.WriteByte(0);
        for (int i = 0; i < 12; i++) w.WriteInt(0);
        w.WriteUnicodeString(""); w.WriteLong(0);
        if (profile.IsGms2) { w.WriteLong(0); w.WriteLong(0); }
        w.WriteInt(0);
        w.WriteByte(ReturnUserKind); w.WriteBool(IsSleeping);
        w.WriteLong(0); w.WriteInt(0); w.WriteInt(0); w.WriteLong(0); w.WriteInt(0); w.WriteLong(0);
        w.WriteInt(0); w.WriteInt(0); w.WriteShort(0); w.WriteLong(0);
    }

    public PartyUser Copy() => (PartyUser) MemberwiseClone();
}

/// <summary>The party packet's message (OnParty's mode byte, then the mode's body).</summary>
public abstract record PartyMessage(int Mode) {
    /// <summary>Unk_LockedIntMap::Read (unit_140268010_sharedstatemap.cpp:85): i32 count of { i32 key, u8 value }. Not kept.</summary>
    static void SkipCounters(ByteReader r) { int n = r.ReadInt(); for (int i = 0; i < n; i++) { r.ReadInt(); r.ReadByte(); } }

    /// <summary>Unk_LockedIntMap::Read (unit_140268010_sharedstatemap.cpp:85) of a member's counters: i32 count of { i32 key (the dungeon room id),
    /// u8 value (the room's enter state) }; a later entry of a key replaces the earlier one (the map's SetAt).</summary>
    internal static IReadOnlyDictionary<int, int> ReadCounters(ByteReader r) {
        int n = r.ReadInt();
        if (n <= 0) return NoCounters;
        var map = new Dictionary<int, int>(Math.Min(n, r.Available / 5));   // a count from the wire never sizes the map past the bytes left (5 per entry)
        for (int i = 0; i < n; i++) { int key = r.ReadInt(); map[key] = r.ReadByte(); }
        return map;
    }
    internal static readonly IReadOnlyDictionary<int, int> NoCounters = new Dictionary<int, int>();

    /// <summary>Reads one party packet. Every mode this reader decodes ends with ExpectEnd, so a layout the client reads differently
    /// shows up as a PacketLayoutException; the modes it does not decode (PartyOtherMode) are returned without reading their body.</summary>
    public static PartyMessage Read(ByteReader r) => Read(r, ProtocolProfile.Kms2525);

    public static PartyMessage Read(ByteReader r, ProtocolProfile profile) {
        var m = ReadBody(r, profile);
        if (m is not PartyOtherMode) r.ExpectEnd($"Party mode {m.Mode}");
        return m;
    }

    /// <summary>The GMS2 client's OnParty (@0x140b86ae0) switches on modes up to 0x36 (the bound check at 0x140b86b1e): its 0x36 is the
    /// survival squad register (0x140b8d120 reads two bools and shows s_maple_survival_squad_register_squad, as KMS 0x37 does), and it
    /// has no 0x37 or 0x38, which are left unread.</summary>
    static PartyMessage ReadBody(ByteReader r, ProtocolProfile profile) {
        int mode = r.ReadByte();
        if (profile.IsGms2) {
            if (mode is 0x37 or 0x38) return new PartyOtherMode(mode);
            if (mode == 0x36) mode = 0x37;
        }
        switch (mode) {
            case 0: { int result = r.ReadByte(); return new PartyResult(result, r.ReadUnicodeString()); }   // OnPartyResultMessage @0x14162f030 (partymanager.cpp:1370)
            case 0xe: { long id = r.ReadLong(); return new PartyMemberCounters(id) { Counters = ReadCounters(r) }; }       // OnPartyMemberCounters @0x14162e240
            case 0x12: { long id = r.ReadLong(); return new PartyMemberResult(id, r.ReadByte()); }          // FUN_14162e3d0 @0x14162e3d0
            case 0x14: return new PartyNotice(r.ReadUnicodeString(), r.ReadUnicodeString(), r.ReadUnicodeString());   // OnPartyNotice @0x14162e5d0
            case 0x15: { var text = StringIdText.Read(r); return new PartyNoticeWithSound(text, r.ReadUnicodeString()); }   // OnPartyNoticeWithSound @0x14162e730
            case 0x1e: { int kind = r.ReadByte(); bool registered = r.ReadBool(); bool announce = r.ReadBool(); return new PartyDungeonMatchRegister(kind, registered, announce, r.ReadByte()); }   // OnPartyDungeonMatchRegister @0x14162ea90
            case 0x1f: return new PartyDungeonMatchConfirm(profile.IsGms2 ? r.ReadLong() : 0);           // OnPartyDungeonMatchConfirm @0x14162ed60: no body on KMS; GMS2 reads an i64
            case 0x23: return new PartyExpireTimer(r.ReadLong());                                          // FUN_14162ee10 @0x14162ee10
            case 0x25: { long id = r.ReadLong(); string name = r.ReadUnicodeString(); return new PartyChatNotice(id, name, StringIdText.Read(r)); }   // FUN_14162ee70 @0x14162ee70
            case 0x28: return new PartyFindDungeonCooldown(r.ReadInt());                                   // OnPartyFindDungeonCooldown @0x1416302f0
            case 0x2c: return new PartyInviteSent(r.ReadUnicodeString());                                  // OnPartyInviteSent @0x1416303b0
            case 0x37: { bool registered = r.ReadBool(); return new PartySurvivalSquadRegister(registered, r.ReadBool()); }   // OnPartySurvivalSquadRegister @0x141630790
            case 0x38: return new PartyDungeonRoomCreate(r.ReadInt());                                     // OnPartyDungeonRoomCreate @0x141630a60
            case 0x19: {                                                                                   // OnPartyMatchDungeonChange @0x14162e820
                bool matching = r.ReadBool();
                return new PartyMatchDungeonChange(matching, r.ReadInt()) { AnnouncesRoomOpen = profile.IsGms2 && matching };
            }
            case 2: { var u = PartyUser.Read(r, profile); return new PartyJoin(u) { Counters = ReadCounters(r) }; }            // OnPartyMemberJoin
            case 3: return new PartyLeave(r.ReadLong(), r.ReadBool());                                    // OnPartyMemberLeave
            case 4: return new PartyKick(r.ReadLong());                                                    // OnPartyMemberKick
            case 5: return new PartyOnline(PartyUser.Read(r, profile));                                             // OnPartyMemberOnline
            case 6: return new PartyOffline(r.ReadLong());                                                 // OnPartyMemberOffline
            case 7: return new PartyDisband();                                                             // OnPartyDisband
            case 8: return new PartyLeaderChange(r.ReadLong());                                            // OnPartyLeaderChange
            case 9: return PartyInfo.ReadBody(r, profile);                                                          // OnPartyInfo
            case 0xb: return new PartyInvite(r.ReadUnicodeString(), r.ReadInt());                          // OnPartyInvite
            case 0xc: case 0xd: {                                                                                  // OnPartyMemberInfoUpdate @0x14162e100
                long id = r.ReadLong(); var u = PartyUser.Read(r, profile);
                if (r.Available > 0) SkipCounters(r);   // the KMS2 server appends the member's counters; the client stops after the user (:1221)
                return new PartyMemberUpdate(mode, id, u);
            }
            case 0xf: return new PartyGearScore(r.ReadLong(), r.ReadInt());                                // OnPartyMemberGearScore
            case 0x13: {                                                                                   // FUN_14162dfc0: DecodeFlags
                long id = r.ReadLong();
                return new PartyMemberFlags(id, r.ReadLong(), r.ReadInt(), r.ReadInt(), r.ReadShort());   // Unk_UserProxyFlagsPacket::Decode (userproxy.cpp:838)
            }
            case 0x2f: {                                                                                   // OnPartyVoteStart
                int kind = r.ReadByte();
                var vote = PartyVote.Create(kind);
                vote?.Read(r);
                return new PartyVoteStart(kind, vote);
            }
            case 0x30: { long id = r.ReadLong(); return new PartyVoteReply(id, r.ReadBool()); }           // OnPartyVoteReply
            case 0x31: return new PartyVoteEnd();                                                          // OnPartyVoteEnd
            case 0x1a: return new PartyRecruitUpdate(r.ReadByte() != 0 ? PartyRecruit.Read(r) : new PartyRecruit());   // OnPartyRecruitUpdate
            default: return new PartyOtherMode(mode);
        }
    }

    internal static void WriteCounters(ByteWriter w, IReadOnlyDictionary<int, int> counters = null) {
        w.WriteInt(counters?.Count ?? 0);
        if (counters != null) foreach (var (key, value) in counters) { w.WriteInt(key); w.WriteByte((byte) value); }
    }
}

public sealed record PartyJoin(PartyUser User) : PartyMessage(2) {
    /// <summary>The joined member's counters (CPartyMember::counters, read after the record at partymanager.cpp:1003).</summary>
    public IReadOnlyDictionary<int, int> Counters { get; init; } = NoCounters;
    public byte[] Write() { var w = new ByteWriter(); w.WriteByte(2); User.Write(w); WriteCounters(w, Counters); return w.Buffer.AsSpan(0, w.Length).ToArray(); }
}
public sealed record PartyLeave(long CharacterId, bool Disband) : PartyMessage(3);
public sealed record PartyKick(long CharacterId) : PartyMessage(4);
public sealed record PartyOnline(PartyUser User) : PartyMessage(5);
public sealed record PartyOffline(long CharacterId) : PartyMessage(6);
public sealed record PartyDisband() : PartyMessage(7);
public sealed record PartyLeaderChange(long CharacterId) : PartyMessage(8);
public sealed record PartyMemberUpdate(int UpdateMode, long CharacterId, PartyUser User) : PartyMessage(UpdateMode);
public sealed record PartyGearScore(long CharacterId, int Value) : PartyMessage(0xf);
/// <summary>Mode 0x13: ApplyFlags (userproxy.cpp:1539) sets m_0, m_44 (max HP), m_48 (HP) and m_4c (tomb flags).</summary>
public sealed record PartyMemberFlags(long CharacterId, long AccountId, int MaxHp, int Hp, short TombFlags) : PartyMessage(0x13);
/// <summary>OnPartyInvite @0x14162c8b0 (partymanager.cpp:968): an invite, the inviter's name (partyName) and the party's
/// kind (partyKind; the Maple2 server sends its party id). The answer sends both back (SendPartyMode2).</summary>
public sealed record PartyInvite(string PartyName, int Kind) : PartyMessage(0xb);
/// <summary>Mode 0x2f, OnPartyVoteStart (partymanager.cpp:1450): u8 kind, then the vote's body (vfunc_1) for the kinds
/// CreateVote makes; <see cref="Vote"/> is null for any other kind (its body is not read) and replaces the running vote.</summary>
public sealed record PartyVoteStart(int VoteKind, PartyVote Vote) : PartyMessage(0x2f) {
    public byte[] Write() { var w = new ByteWriter(); w.WriteByte(0x2f); w.WriteByte((byte) VoteKind); Vote?.Write(w); return w.Buffer.AsSpan(0, w.Length).ToArray(); }
}
/// <summary>Mode 0x30, OnPartyVoteReply @0x141630670: i64 member, bool yes (PartyVoteCli::AddVote).</summary>
public sealed record PartyVoteReply(long CharacterId, bool Yes) : PartyMessage(0x30) {
    public byte[] Write() { var w = new ByteWriter(); w.WriteByte(0x30); w.WriteLong(CharacterId); w.WriteBool(Yes); return w.Buffer.AsSpan(0, w.Length).ToArray(); }
}
/// <summary>Mode 0x31, OnPartyVoteEnd @0x141630720: no body.</summary>
public sealed record PartyVoteEnd() : PartyMessage(0x31);

/// <summary>
/// PartyVoteCli (partyvotecli.cpp): the party's running vote. CreateVote @0x140a89240 makes kind 1 (PartyVoteKickUserCli)
/// and 2 (PartyVoteReadyCli). vfunc_1 @0x140a89380 reads i32 id, i64 end time (server seconds), then three sets of i64
/// members (i32 count each: the participants, the yes and the no votes); the kick vote then reads i64 owner, i64 target,
/// the target's name and u8 reason (the votes the kick needs).
/// </summary>
public sealed class PartyVote {
    public const int KickUser = 1, Ready = 2;
    public int Kind { get; private set; }
    public int Id;
    public long Expires;
    /// <summary>std::set&lt;unsigned __int64&gt;: sorted members.</summary>
    public readonly SortedSet<long> Participants = new(), Yes = new(), No = new();
    public long Owner, Target;
    public string Name = "";
    public byte Reason;

    /// <summary>CreateVote @0x140a89240: null for a kind other than 1 and 2.</summary>
    public static PartyVote Create(int kind) => kind is KickUser or Ready ? new PartyVote { Kind = kind } : null;

    /// <summary>vfunc_5: the party window's vote page shows the vote (the kick vote's 1; the base and the ready vote 0).</summary>
    public bool ShowsPage => Kind == KickUser;

    /// <summary>HasVoted @0x140a895c0: the own character (DAT_143ab2828) is in the yes or the no votes.</summary>
    public bool HasVoted(long self) => Yes.Contains(self) || No.Contains(self);

    public void Read(ByteReader r) {
        Id = r.ReadInt();
        Expires = r.ReadLong();
        ReadSet(r, Participants); ReadSet(r, Yes); ReadSet(r, No);
        if (Kind == KickUser) {                         // PartyVoteKickUserCli::vfunc_1 @0x140a89820
            Owner = r.ReadLong(); Target = r.ReadLong(); Name = r.ReadUnicodeString(); Reason = r.ReadByte();
        }
    }

    /// <summary>FUN_140a8a230: i32 count, then the members.</summary>
    static void ReadSet(ByteReader r, SortedSet<long> set) {
        uint n = (uint) r.ReadInt();
        for (uint i = 0; i < n; i++) set.Add(r.ReadLong());
    }

    /// <summary>The body <see cref="Read"/> takes (tests and offline fixtures).</summary>
    public void Write(ByteWriter w) => Write(w, ProtocolProfile.Kms2525);

    public void Write(ByteWriter w, ProtocolProfile profile) {
        w.WriteInt(Id); w.WriteLong(Expires);
        foreach (var set in new[] { Participants, Yes, No }) { w.WriteInt(set.Count); foreach (long id in set) w.WriteLong(id); }
        if (Kind == KickUser) { w.WriteLong(Owner); w.WriteLong(Target); w.WriteUnicodeString(Name ?? ""); w.WriteByte(Reason); }
    }
}

/// <summary>Mode 0, OnPartyResultMessage @0x14162f030: u8 result, the name the notice formats.</summary>
public sealed record PartyResult(int Result, string Name) : PartyMessage(0);
/// <summary>Mode 0xe, OnPartyMemberCounters @0x14162e240 (partymanager.cpp:1234): i64 member, then the counter map the member takes (SetCounters).</summary>
public sealed record PartyMemberCounters(long CharacterId) : PartyMessage(0xe) {
    public IReadOnlyDictionary<int, int> Counters { get; init; } = NoCounters;
    public byte[] Write() { var w = new ByteWriter(); w.WriteByte(0xe); w.WriteLong(CharacterId); WriteCounters(w, Counters); return w.Buffer.AsSpan(0, w.Length).ToArray(); }
}
/// <summary>Mode 0x12, FUN_14162e3d0: i64 member, u8 result (non zero = string id 0x327, 0 = 0x326).</summary>
public sealed record PartyMemberResult(long CharacterId, int Result) : PartyMessage(0x12);
/// <summary>Mode 0x14, OnPartyNotice: three unicode strings (text key, sound, argument).</summary>
public sealed record PartyNotice(string Key, string Sound, string Argument) : PartyMessage(0x14);
/// <summary>Mode 0x19, OnPartyMatchDungeonChange: bool matchmaking, i32 dungeon id.</summary>
public sealed record PartyMatchDungeonChange(bool Matchmaking, int DungeonId) : PartyMessage(0x19) {
    /// <summary>The GMS2 client's mode 0x19 (OnParty @0x140b86ae0, 0x140b872c3-0x140b8738d) has a matching branch the KMS handler
    /// lacks: with matchmaking set it writes the common s_party_create_dungeon line (no argument) in chat kind 2 and plays
    /// Dungeon_Room_Open. True only for a GMS2 packet with matchmaking set.</summary>
    public bool AnnouncesRoomOpen { get; init; }
}
/// <summary>Mode 0x15, OnPartyNoticeWithSound @0x14162e730 (partymanager.cpp:1281): a string-id text (StringIdInterface::FUN_141024e60),
/// then the sound name.</summary>
public sealed record PartyNoticeWithSound(StringIdText Text, string Sound) : PartyMessage(0x15);
/// <summary>Mode 0x1e, OnPartyDungeonMatchRegister @0x14162ea90 (partymanager.cpp:1318): u8 dungeon group, bool registered, bool announce,
/// then the search bits (Unk_PartyBits, one u8) that replace the kept ones.</summary>
public sealed record PartyDungeonMatchRegister(int Group, bool Registered, bool Announce, int SearchBits) : PartyMessage(0x1e);
/// <summary>Mode 0x1f, OnPartyDungeonMatchConfirm @0x14162ed60 (partymanager.cpp:1342): no body; the client opens the confirm box.
/// The GMS2 client's mode 0x1f (OnParty @0x140b86ae0, the read at 0x140b874e7) reads an i64 first, then opens the same box
/// (s_party_match_dungeon, the answer 0x140b8d2f0 sends RoomDungeon mode 3 with 0) and hands the value to 0x140340eb0, which keeps it
/// formatted "%I64u" in a string member of the box (+0x228, not the KMS box's extra at +0x58). STILL-OPEN: what the GMS2 box shows
/// with it; <see cref="LimitTime"/> is only kept.</summary>
public sealed record PartyDungeonMatchConfirm(long LimitTime = 0) : PartyMessage(0x1f);
/// <summary>Mode 0x23, FUN_14162ee10 @0x14162ee10 (partymanager.cpp:1349): i64 that CMyCharacter::SetExpireAndUpdateTimer takes: the server
/// time in seconds the dungeon entry ends at (<see cref="MyCharacter.SetDungeonExpire"/>).</summary>
public sealed record PartyExpireTimer(long Value) : PartyMessage(0x23);
/// <summary>Mode 0x25, FUN_14162ee70 @0x14162ee70 (partymanager.cpp:1357): i64 sender id, the sender's name, a string-id text; a chat
/// line unless the sender is blocked or a buddy.</summary>
public sealed record PartyChatNotice(long SenderId, string Name, StringIdText Text) : PartyMessage(0x25);
/// <summary>Mode 0x28, OnPartyFindDungeonCooldown @0x1416302f0 (partymanager.cpp:1425): i32 milliseconds.</summary>
public sealed record PartyFindDungeonCooldown(int Milliseconds) : PartyMessage(0x28);
/// <summary>Mode 0x2c, OnPartyInviteSent @0x1416303b0 (partymanager.cpp:1434): the invited player's name.</summary>
public sealed record PartyInviteSent(string Name) : PartyMessage(0x2c);
/// <summary>Mode 0x37, OnPartySurvivalSquadRegister @0x141630790 (partymanager.cpp:1481): bool registered (flag29), bool notify.</summary>
public sealed record PartySurvivalSquadRegister(bool Registered, bool Notify) : PartyMessage(0x37);
/// <summary>Mode 0x38, OnPartyDungeonRoomCreate @0x141630a60 (partymanager.cpp:1503): i32 dungeon id.</summary>
public sealed record PartyDungeonRoomCreate(int DungeonId) : PartyMessage(0x38);
/// <summary>A mode this reader does not decode; its body is left unread (no ExpectEnd).</summary>
public sealed record PartyOtherMode(int OtherMode) : PartyMessage(OtherMode);

/// <summary>A chat line the party handlers raise on their own, with the state they have just changed (see
/// <see cref="PartyBook.Noted"/>).</summary>
public abstract record PartyNote;
/// <summary>FUN_1412751b0(text, 0xe) (partymanager.cpp:1015 and the other handlers): the party notice line of a common string
/// id (GetStringCommon), or with <paramref name="Name"/> its {0} (FormatStringId).</summary>
public sealed record PartyChatNote(int CommonId, string Name) : PartyNote;
/// <summary>OnPartyMatchDungeonChange (:1300): ShowSystemNotice of s_party_change_help_dungeon with the dungeon's name (string table
/// 0x14 of the new id), when the party's matching dungeon changed to another one.</summary>
public sealed record PartyDungeonChangeNote(int DungeonId) : PartyNote;

/// <summary>One member of mode 9: the offline flag, the record and its counters.</summary>
public sealed record PartyInfoMember(bool Offline, PartyUser User) {
    public IReadOnlyDictionary<int, int> Counters { get; init; } = PartyMessage.NoCounters;
}

/// <summary>
/// Mode 9, OnPartyInfo (partymanager.cpp:1104): bool announce, i32 party id, i64 leader id, u8 count (at most 10 read) of
/// { bool offline, record, counters }, bool matchmaking, i32 dungeon id, u8 search permissions, bool survival squad, u8 has
/// recruit (then the recruit). The recruit is kept (<see cref="Recruit"/>, null without one), as are the permissions and the flag.
/// </summary>
public sealed record PartyInfo(bool Announce, int PartyId, long LeaderId, IReadOnlyList<PartyInfoMember> Members, bool Matchmaking, int DungeonId)
    : PartyMessage(9) {
    /// <summary>The party's listing (CMatchPartyRecruit::Read, matchpartyrecruitschcond.cpp:228), null when has recruit is 0.</summary>
    public PartyRecruit Recruit { get; init; }
    /// <summary>The search bits (permissions, Unk_PartyBits: one u8).</summary>
    public int SearchBits { get; init; }
    /// <summary>flag29: the survival squad is registered.</summary>
    public bool SurvivalSquad { get; init; }

    internal static PartyInfo ReadBody(ByteReader r, ProtocolProfile profile) {
        bool announce = r.ReadBool();
        int id = r.ReadInt();
        long leader = r.ReadLong();
        int count = r.ReadByte();
        var members = new List<PartyInfoMember>();
        for (int i = 0; i < count && i < 10; i++) {
            bool offline = r.ReadBool();
            var u = PartyUser.Read(r, profile);
            members.Add(new PartyInfoMember(offline, u) { Counters = ReadCounters(r) });
        }
        bool matchmaking = r.ReadBool();
        int dungeon = r.ReadInt();
        int bits = r.ReadByte();                       // >> permissions: Unk_PartyBits, one u8 (dungeonrecord.cpp:34)
        bool squad = r.ReadBool();                     // flag29 (IsSurvivalSquadRegistered)
        var recruit = r.ReadByte() != 0 ? PartyRecruit.Read(r) : null;   // the recruit (matchpartyrecruitschcond.cpp:228)
        return new PartyInfo(announce, id, leader, members, matchmaking, dungeon) { Recruit = recruit, SearchBits = bits, SurvivalSquad = squad };
    }

    /// <summary>Writes a mode 9 body (tests and offline fixtures): the search bits, the survival squad flag, the recruit when set.</summary>
    public byte[] Write() {
        var w = new ByteWriter();
        w.WriteByte(9); w.WriteBool(Announce); w.WriteInt(PartyId); w.WriteLong(LeaderId); w.WriteByte((byte) Members.Count);
        foreach (var m in Members) { w.WriteBool(m.Offline); m.User.Write(w); WriteCounters(w, m.Counters); }
        w.WriteBool(Matchmaking); w.WriteInt(DungeonId); w.WriteByte((byte) SearchBits); w.WriteBool(SurvivalSquad);
        w.WriteByte((byte) (Recruit != null ? 1 : 0)); Recruit?.Write(w);
        return w.Buffer.AsSpan(0, w.Length).ToArray();
    }
}

/// <summary>A party member (CPartyMember, partymember.cpp): the record and the client's own flags.</summary>
public sealed class PartyMember {
    public PartyUser User;
    public bool Offline;        // IsOffline (:108)
    public bool Leader;         // SetLeader
    public int ReadyState;      // SetReadyState: the ready check's 1 waiting, 2 ready, 3 not ready (0 none)
    public int Index;           // SetIndex
    /// <summary>role (partymember.cpp:18, default 1; SetRole @0x141637b10): the party window's observe button, 1 the camera icon,
    /// 2 the member the own camera watches. Set only by <see cref="PartyBook.SetObservedMemberName"/>.</summary>
    public int ObserveRole = 1;
    /// <summary>counters (CPartyMember, partymember.cpp:81 SetCounters): the member's room id to enter state map, from modes 2, 9 and 0xe.</summary>
    public IReadOnlyDictionary<int, int> Counters = PartyMessage.NoCounters;
    /// <summary>Unk_LockedIntMap::Get (@0x140268570): the value of a key, 0 without it.</summary>
    public int Counter(int key) => Counters.TryGetValue(key, out int v) ? v : 0;
    public long CharacterId => User.CharacterId;

    /// <summary>FUN_141637c40 (:115): 0 offline, 2 when m_184 is set, else 1.</summary>
    public int State => Offline ? 0 : User.IsSleeping ? 2 : 1;
    /// <summary>GetReadyState (:125): 0 offline, else the ready state.</summary>
    public int ShownReadyState => Offline ? 0 : ReadyState;
}

/// <summary>
/// CPartyManager (partymanager.cpp): the party the party packets build. The window's calls are raised as events, in the order the
/// handlers make them (FindPartyDialog(0x4e45) then the dialog's method).
/// </summary>
public sealed partial class PartyBook {
    public const int MaxMembers = 10;
    readonly List<PartyMember> members = new();
    public IReadOnlyList<PartyMember> Members => members;
    public int PartyId { get; private set; }
    public long LeaderId { get; private set; }
    public bool Matchmaking { get; private set; }
    public int DungeonId { get; private set; }
    /// <summary>permissions (partymanager.h:134, Unk_PartyBits: one u8): the dungeon groups the party is matching for, set by modes 9
    /// and 0x1e and cleared by ClearParty (:435).</summary>
    public int SearchBits { get; private set; }
    /// <summary>IsMatchSearching @0x14162ac00: false for bit 0, else the bit (HasBit; a bit past the byte is not set).</summary>
    public bool IsMatchSearching(int bit) => bit > 0 && bit < 8 && (SearchBits >> bit & 1) != 0;
    /// <summary>IsAnySearching @0x14162ac40: any search bit set (the upper HUD's search icon, uiupperhuddialog.cpp:814).</summary>
    public bool IsAnySearching => SearchBits != 0;
    /// <summary>flag29, IsSurvivalSquadRegistered @0x14162ad30: set by modes 9 and 0x37, cleared by ClearParty (:434).</summary>
    public bool SurvivalSquadRegistered { get; private set; }
    /// <summary>partyName (GetPartyName @0x14162b4f0): the last invite's name, kept for its answer.</summary>
    public string PartyName { get; private set; } = "";
    /// <summary>partyKind (GetPartyKind @0x14162b540): the last invite's kind, kept for its answer.</summary>
    public int PartyKind { get; private set; }

    /// <summary>OpenDialog(0x4e45): OnPartyInfo with more than one member, or a join while the window is closed (FUN_141924680).</summary>
    public event Action Opened;
    /// <summary>OpenDialog(0x4f23) while the chaos meter is on: OnPartyInfo with more than one member (partymanager.cpp:1137-1138) and every
    /// member join (OnPartyMemberJoin @0x14162cc40, :1011-1012); the listener tests the meter option.</summary>
    public event Action ChaosMeterAsked;
    /// <summary>CloseDialog(0x4e45): a disband, or the own leave / kick.</summary>
    public event Action Closed;
    /// <summary>UIPartyDialog::AddMember (the record's flags 0x1ff).</summary>
    public event Action<PartyMember> MemberAdded;
    /// <summary>UIPartyDialog::RemoveMemberEntry.</summary>
    public event Action<PartyMember> MemberRemoved;
    /// <summary>COptimizer::AddPreloadPlayer of a character id: a member came or went, so the hide of its player is decided
    /// again (partymanager.cpp:428, :950, :1005, :1124, :1169).</summary>
    public event Action<long> PreloadPlayer;
    /// <summary>UIPartyDialog::UpdateMember(member, flags).</summary>
    public event Action<PartyMember, int> MemberUpdated;
    /// <summary>UIPartyDialog::RefreshAllMembers (flags 0x180 for each).</summary>
    public event Action MembersRefreshed;
    /// <summary>UIPartyDialog::ChangeChief(old, new); either may be null.</summary>
    public event Action<PartyMember, PartyMember> ChiefChanged;
    /// <summary>InstrumentManager::CheckPlayState as OnPartyLeaderChange (@0x14162d2b0, partymanager.cpp:1092) calls it: the own character
    /// was the leader or is the new one, so an ensemble it plays in stops. Raised after <see cref="ChiefChanged"/>, before the note.</summary>
    public event Action OwnLeadChanged;
    /// <summary>OnPartyInvite's answer or box, after <see cref="PartyName"/> and <see cref="PartyKind"/> are kept.</summary>
    public event Action<PartyInvite> Invited;
    /// <summary>The chat lines the handlers write (FUN_1412751b0(text, 0xe), partymanager.cpp:1015, :1030, :1036, :1052, :1059, :1071, :1098,
    /// :1140, :1161, :1174, :1190, :1262), raised after the handler's own changes in the client's order.</summary>
    public event Action<PartyNote> Noted;
    void Note(int commonId, string name = null) => Noted?.Invoke(new PartyChatNote(commonId, name));

    /// <summary>invitations (partymanager.h): the names OnPartyInviteSent showed an invite line for, each with its expiry.</summary>
    readonly Dictionary<string, DateTime> invitations = new(StringComparer.Ordinal);
    /// <summary>GetServerTime (UTC), a test can set it.</summary>
    public Func<DateTime> ServerNow { get; set; } = () => DateTime.UtcNow;
    /// <summary>PurgeExpiredInvitations @0x141630cb0 (:1529): the entries whose expiry is still ahead stay.</summary>
    void PurgeExpiredInvitations()
    {
        var now = ServerNow();
        foreach (var name in invitations.Where(e => !(now < e.Value)).Select(e => e.Key).ToList()) invitations.Remove(name);
    }
    /// <summary>OnPartyInviteSent @0x1416303b0 (:1434) up to the messenger: the expired entries go; true when the name has no
    /// pending entry, so the line is shown. The entry is only made by <see cref="InviteLineShown"/>, since the client makes it
    /// only when the messenger browser (0x4e61) exists.</summary>
    public bool InviteSentIsNew(string name) { PurgeExpiredInvitations(); return !invitations.ContainsKey(name ?? ""); }
    /// <summary>The entry OnPartyInviteSent makes after the line (AddMinutes(expiry, 1)).</summary>
    public void InviteLineShown(string name) => invitations[name ?? ""] = ServerNow().AddMinutes(1);

    /// <summary>OnDungeonRoomMsgBoxAnswer @0x141630c70 (:1519): any button but the first (result 0) does nothing; the first sends
    /// SendRoomDungeon(0). Always true (the box closes).</summary>
    public bool AnswerDungeonRoom(int result)
    {
        if (result == 0) Send(new RoomDungeonEnterRequest(0));
        return true;
    }

    /// <summary>IsInParty (:526): more than one member.</summary>
    public bool IsInParty => members.Count > 1;
    public PartyMember Find(long characterId)
    {
        for (int i = 0; i < members.Count; i++) if (members[i].CharacterId == characterId) return members[i];   // no closure: the HP bars ask per frame
        return null;
    }
    /// <summary>MyPC::IsPartyMemberByAccountId (@0x141527920, mypc.cpp:1987): in a party (IsInParty) and
    /// CPartyManager::IsMemberByAccountId (partymanager.cpp:596, FindMemberByAccountId) finds a member of the account.</summary>
    public bool IsMemberByAccountId(long accountId)
    {
        if (!IsInParty) return false;
        for (int i = 0; i < members.Count; i++) if (members[i].User.AccountId == accountId) return true;
        return false;
    }
    /// <summary>FindMemberByName (partymanager.cpp:629): the first member with the name, case ignored (CompareNoCase).</summary>
    public PartyMember FindByName(string name) => members.FirstOrDefault(m => string.Equals(m.User.Name, name, StringComparison.OrdinalIgnoreCase));
    /// <summary>IsLocalPlayerLeader (:530).</summary>
    public bool IsLeader(long characterId) => IsInParty && LeaderId == characterId;

    /// <summary>The battle record tallies (TSingleton&lt;CBattleRecordManager&gt;): ClearParty clears its party groups, the member
    /// adds and removals add and remove the members' records.</summary>
    public BattleRecordManager BattleRecords { get; set; }

    /// <summary>ClearParty (:425), with ClearVote; ClearPartyGroups (:430).</summary>
    void Clear() { foreach (var m in members) if (m.User != null) PreloadPlayer?.Invoke(m.CharacterId); members.Clear(); BattleRecords?.ClearPartyGroups(); PartyId = 0; ObservedName = ""; LeaderId = 0; SurvivalSquadRegistered = false; SearchBits = 0; Vote = null; }

    uint deadline;
    /// <summary>SetPartyDeadline @0x1416312f0 (partymanager.cpp:1625): 10 seconds from now for the own party's id only. The dungeon help
    /// lines set it. STILL-OPEN: no reader of <see cref="PartyDeadlineRemaining"/> was found in the decompile.</summary>
    public void SetPartyDeadline(int partyId, int serverTick)
    {
        if (PartyId == partyId) deadline = unchecked((uint)serverTick + 10000);
    }
    /// <summary>GetPartyDeadlineRemaining @0x141631330 (partymanager.cpp:1633): the milliseconds left, 0 once past.</summary>
    public int PartyDeadlineRemaining(int serverTick) => deadline < unchecked((uint)serverTick) ? 0 : unchecked((int)(deadline - (uint)serverTick));

    /// <summary>leaderName (partymanager.h:131): the name of the member the own camera watches, "" for none. Cleared by
    /// ClearParty (:432).</summary>
    public string ObservedName { get; private set; } = "";

    /// <summary>SetLeaderByName @0x14162b560 (partymanager.cpp:681), the observed member's name: nothing when it is the same
    /// name; else the old name's member goes back to role 1 and the new name's member gets role 2, each with
    /// UpdateMember(member, 0x100) (gated by the host on the window, as FindPartyDialog(0x4e45) is), then the name is kept.
    /// Members are found by FindMemberByName (case ignored).</summary>
    public void SetObservedMemberName(string name)
    {
        name ??= "";
        if (ObservedName == name) return;
        if (FindByName(ObservedName) is { } old) { old.ObserveRole = 1; MemberUpdated?.Invoke(old, 0x100); }
        if (FindByName(name) is { } now) { now.ObserveRole = 2; MemberUpdated?.Invoke(now, 0x100); }
        ObservedName = name;
    }

    /// <summary>ClearLeaderName @0x14162b740 (:705): SetLeaderByName("").</summary>
    public void ClearObservedMemberName() => SetObservedMemberName("");

    /// <summary>ClearPartyAndRecruitment (@0x14162a480, partymanager.cpp:441): ClearParty, then ClearRecruitmentAndResetSearchUI;
    /// the game UI scene's leave calls it (UISceneGame::vfunc_49, uiscenegame.cpp:212).</summary>
    public void ClearPartyAndRecruitment() { Clear(); ClearRecruitment(); }

    /// <summary>vote (GetVote @0x14162c350): the running vote, null without one.</summary>
    public PartyVote Vote { get; private set; }
    /// <summary>The vote's start (vfunc_2), after the ready vote's member marks: the kick vote's chat notice and window
    /// refresh, the ready vote's chat line, sound and answer box (the UI's part).</summary>
    public event Action<PartyVote> VoteStarted;
    /// <summary>The vote's end (vfunc_3), before the ready vote's unanswered marks and before the vote is cleared: the ready
    /// vote's notice and the window's deadline.</summary>
    public event Action<PartyVote> VoteEnded;

    /// <summary>SetMemberReadyState @0x14162c580: the member's ready state, and UpdateMember(member, 1) (gated by the host
    /// on the window, as FindPartyDialog is).</summary>
    public void SetMemberReadyState(long characterId, int state) {
        if (Find(characterId) is not { } m) return;
        m.ReadyState = state;
        MemberUpdated?.Invoke(m, 1);
    }

    /// <summary>SetAllMembersState @0x14162c4a0's member part (the window's SetDeadline(0) is its caller's): every member's
    /// ready state, with UpdateMember(member, 1). Only with the window open.</summary>
    public void SetAllMembersState(int state) {
        foreach (var m in members) { m.ReadyState = state; MemberUpdated?.Invoke(m, 1); }
    }

    /// <summary>FUN_14162c3a0: with the window open, the members still waiting (GetReadyState 1) are not ready (3).</summary>
    void MarkUnanswered(bool windowOpen) {
        if (!windowOpen) return;
        foreach (var m in members) {
            if (m.ShownReadyState != 1) continue;
            m.ReadyState = 3;
            MemberUpdated?.Invoke(m, 1);
        }
    }

    /// <summary>OnParty (partymanager.cpp:447) for the modes the window shows; <paramref name="self"/> is DAT_143ab2828, the own
    /// character id. The party chat lines (kind 0xe) are raised as <see cref="Noted"/>; the lines of the other kinds are the UI's.</summary>
    public void Apply(PartyMessage message, long self, bool windowOpen) {
        ApplyMessage(message, self, windowOpen);
        Applied?.Invoke(message);
    }

    /// <summary>Raised after <see cref="Apply"/> for the UI's own 0x53 handlers (PacketHandlerManager::RegisterHandler, e.g.
    /// UIPopUpMenu::FUN_141a80a50, which closes its menu on modes 7 and 8). Whether the client runs them before or after
    /// CPartyManager::OnParty is not checked.</summary>
    public event Action<PartyMessage> Applied;

    void ApplyMessage(PartyMessage message, long self, bool windowOpen) {
        switch (message) {
            case PartyInfo info: {                          // :1104
                if (PartyId > 0) { Clear(); ClearRecruitment(); Closed?.Invoke(); }
                PartyId = info.PartyId; LeaderId = info.LeaderId;
                members.Clear();
                foreach (var m in info.Members) {
                    members.Add(new PartyMember { User = m.User, Offline = m.Offline, Counters = m.Counters, Index = members.Count, Leader = m.User.CharacterId == info.LeaderId });
                    PreloadPlayer?.Invoke(m.User.CharacterId);                  // :1124
                    BattleRecords?.AddPartyMemberRecord(m.User.CharacterId);    // :1125
                }
                Matchmaking = info.Matchmaking; DungeonId = info.DungeonId;
                SearchBits = info.SearchBits; SurvivalSquadRegistered = info.SurvivalSquad;     // :1129, :1130
                if (IsInParty) { Opened?.Invoke(); ChaosMeterAsked?.Invoke(); }
                if (info.Announce && members.Count > 1) Note(0x31b);                              // :1141
                ApplyInfoRecruit(info.Recruit);
                break;
            }
            case PartyRecruitUpdate update:                 // :1306, FUN_141631f30 then CopyFrom
                SetRecruitment(update.Recruit);
                break;
            case PartyJoin join: {                          // :996
                if (members.Count == MaxMembers) return;
                var m = new PartyMember { User = join.User, Counters = join.Counters, Index = members.Count };
                members.Add(m);
                PreloadPlayer?.Invoke(m.CharacterId);                           // :1005
                if (windowOpen) MemberAdded?.Invoke(m); else Opened?.Invoke();
                ChaosMeterAsked?.Invoke();                                      // :1011-1012
                BattleRecords?.AddPartyMemberRecord(m.CharacterId);             // :1013
                Note(0x31c, m.User.Name);                                       // :1016
                break;
            }
            case PartyLeave leave: {                        // :1020
                var m = Find(leave.CharacterId);
                if (m == null) return;
                if (leave.Disband) { Clear(); ClearRecruitment(); Closed?.Invoke(); Note(0x31d); }
                else {
                    string name = m.User.Name;
                    int at = members.IndexOf(m);
                    RemoveAt(at);
                    Note(0x31e, name);
                }
                break;
            }
            case PartyKick kick: {                          // :1043
                var m = Find(kick.CharacterId);
                if (m == null) return;
                if (m.CharacterId == self) { Clear(); ClearRecruitment(); Closed?.Invoke(); Note(799); }
                else {
                    string name = m.User.Name;
                    RemoveAt(members.IndexOf(m));
                    Note(800, name);
                }
                break;
            }
            case PartyInvite invite:                        // :968
                PartyName = invite.PartyName ?? ""; PartyKind = invite.Kind;
                Invited?.Invoke(invite);
                break;
            case PartyDisband:                              // :1066
                Clear(); ClearRecruitment(); Closed?.Invoke(); Note(0x321);
                break;
            case PartyLeaderChange lc: {                    // :1076
                string name = "";
                if (lc.CharacterId != 0 && lc.CharacterId != LeaderId) {
                    var old = Find(LeaderId);
                    if (old != null) old.Leader = false;
                    var now = Find(lc.CharacterId);
                    if (now != null) { now.Leader = true; name = now.User.Name; }
                    long oldId = LeaderId;
                    LeaderId = lc.CharacterId;
                    ChiefChanged?.Invoke(old, now);
                    if (self == oldId || self == lc.CharacterId) OwnLeadChanged?.Invoke();    // :1092
                }
                if (members.Count > 1) { if (self == LeaderId) Note(0x324); else Note(0x325, name); }    // :1096
                break;
            }
            case PartyOnline on: {                          // :1151
                var m = Find(on.User.CharacterId);
                if (m != null) { m.Offline = false; MemberUpdated?.Invoke(m, 0x1ff); Note(0x322, on.User.Name); }
                else {
                    if (members.Count == MaxMembers) return;
                    m = new PartyMember { User = on.User, Index = members.Count };
                    members.Add(m);
                    PreloadPlayer?.Invoke(m.CharacterId);                       // :1169
                    BattleRecords?.AddPartyMemberRecord(m.CharacterId);         // :1170
                    MemberAdded?.Invoke(m);
                    Note(0x31c, on.User.Name);
                }
                break;
            }
            case PartyOffline off: {                        // :1180
                var m = Find(off.CharacterId);
                if (m == null) return;
                m.Offline = true;
                if (Vote is { Kind: PartyVote.Ready } v) {      // vote->vfunc_6: PartyVoteReadyCli @0x140a8a040
                    v.Participants.Remove(m.CharacterId); v.Yes.Remove(m.CharacterId); v.No.Remove(m.CharacterId);
                }
                MemberUpdated?.Invoke(m, 1);
                Note(0x323, m.User.Name);
                break;
            }
            case PartyMemberCounters counters:              // :1234
                if (Find(counters.CharacterId) is { } counted) counted.Counters = counters.Counters;
                break;
            case PartyMemberUpdate up: {                    // :1215
                var m = Find(up.CharacterId);
                if (m == null) return;
                m.User = up.User;
                MemberUpdated?.Invoke(m, 399);
                if (m.CharacterId == self) MembersRefreshed?.Invoke();
                break;
            }
            case PartyMemberFlags f: {                      // :1196
                var m = Find(f.CharacterId);
                if (m == null) return;
                m.User.AccountId = f.AccountId; m.User.MaxHp = f.MaxHp; m.User.Hp = f.Hp; m.User.TombFlags = f.TombFlags;
                MemberUpdated?.Invoke(m, 399);
                if (m.CharacterId == self) MembersRefreshed?.Invoke();
                break;
            }
            case PartyVoteStart start: {                    // :1450
                Vote = start.Vote;
                if (Vote == null) return;
                if (Vote.Kind == PartyVote.Ready)               // PartyVoteReadyCli::vfunc_2 @0x140a89b30
                    foreach (long id in Vote.Participants)
                        SetMemberReadyState(id, Vote.Yes.Contains(id) ? 2 : Vote.No.Contains(id) ? 3 : 1);
                VoteStarted?.Invoke(Vote);
                break;
            }
            case PartyVoteReply reply: {                    // AddVote @0x140a894e0
                if (Vote == null) return;
                (reply.Yes ? Vote.Yes : Vote.No).Add(reply.CharacterId);
                if (Vote.Kind == PartyVote.Ready) SetMemberReadyState(reply.CharacterId, reply.Yes ? 2 : 3);   // vfunc_7 @0x140a8a100
                break;
            }
            case PartyVoteEnd: {                            // :1471
                if (Vote is { } v) {
                    VoteEnded?.Invoke(v);
                    if (v.Kind == PartyVote.Ready) MarkUnanswered(windowOpen);   // PartyVoteReadyCli::vfunc_3 @0x140a89f70
                }
                Vote = null;
                break;
            }
            case PartyMatchDungeonChange change: {          // :1293
                int previous = DungeonId;
                Matchmaking = change.Matchmaking; DungeonId = change.DungeonId;
                if (!Matchmaking && IsInParty && previous != 0 && DungeonId != 0 && previous != DungeonId)
                    Noted?.Invoke(new PartyDungeonChangeNote(DungeonId));
                break;
            }
            case PartyDungeonMatchRegister reg:             // :1318
                SearchBits = reg.SearchBits;
                break;
            case PartySurvivalSquadRegister squad:          // :1481
                SurvivalSquadRegistered = squad.Registered;
                break;
            case PartyMemberResult res: {                   // :1255
                if (Find(res.CharacterId) is { } m && m.CharacterId != self) Note(res.Result != 0 ? 0x327 : 0x326, m.User.Name);
                break;
            }
            case PartyGearScore g: {                        // :1245
                if (Find(g.CharacterId) is { } m) m.User.GearScore = g.Value;
                break;
            }
        }
    }

    /// <summary>UpdateMemberHp (:499): a member's actor in the field changed HP (UIStatusEventListener, :266).</summary>
    public void SetHp(long characterId, int hp, int maxHp) {
        if (Find(characterId) is not { } m) return;
        m.User.Hp = hp; m.User.MaxHp = maxHp;
        MemberUpdated?.Invoke(m, 2);
    }

    /// <summary>UpdateMemberJob (:489): the member's job group (m_3c) from its actor, then the window's flag 4 (the movie's job
    /// icon reads m_40, the job, which this does not change).</summary>
    public void SetJobGroup(long characterId, int jobGroup) {
        if (Find(characterId) is not { } m) return;
        m.User.JobGroup = jobGroup;
        MemberUpdated?.Invoke(m, 4);
    }

    /// <summary>UpdateMemberLevel (:511).</summary>
    public void SetLevel(long characterId, short level) {
        if (Find(characterId) is not { } m) return;
        m.User.Level = level;
        MemberUpdated?.Invoke(m, 8);
    }

    /// <summary>RemoveMemberAt (:943): the window's entry goes, the later members' indices shift.</summary>
    void RemoveAt(int index) {
        if (index < 0 || index >= members.Count) return;
        var m = members[index];
        members.RemoveAt(index);
        PreloadPlayer?.Invoke(m.CharacterId);                                   // :950
        BattleRecords?.RemovePartyMemberRecord(m.CharacterId);                  // :949 and :953
        MemberRemoved?.Invoke(m);
        for (int i = index; i < members.Count; i++) members[i].Index = i;
    }
}

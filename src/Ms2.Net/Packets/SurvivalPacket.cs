// Inbound Survival (KMS 0x119, commonfiles/opcodes.h:280; GMS2 0x11B). The stock KMS client registers no handler for it; the
// restored client's CMapleSurvivalManager::OnPacket (maplesurvival.cpp:465, after the GMS 2019 client's reader @0x6e3110) is the
// reader ported here, and the restored client's requests go out on MapleSurvival (KMS 0xC2).
using Maple2.PacketLib.Tools;
using Ms2.Net.Wire;

namespace Ms2.Net.Packets;

/// <summary>One medal (skin) row of the medal list: i32 id, i64 expiry (GMS2 packets carry long.MaxValue).</summary>
public readonly record struct SurvivalMedal(int Id, long Expiry);

/// <summary>One medal (skin) slot of the medal list: i32 equipped medal id, i32 count, then count medals.</summary>
public sealed record SurvivalMedalType(int EquippedId, IReadOnlyList<SurvivalMedal> Medals);

/// <summary>One reward row of the game result (mode 0x11): i32 item id, i16 rarity, i32 count, 4 bools (maplesurvival.cpp:503-510).</summary>
public sealed record SurvivalResultItem(int Id, short Rarity, int Count, IReadOnlyList<bool> Flags);

/// <summary>The season info (mode 0x16, maplesurvival.cpp:540-555): i32 id, i32 active, i64 time, unicode name, i32 value, 6 i32.</summary>
public sealed record SurvivalSeason(int Id, int Active, long Time, string Name, int Value, IReadOnlyList<int> Extra);

/// <summary>
/// One kill feed line (mode 0x19, maplesurvival.cpp:574-590): u8 type; type 1 is i32 value, unicode victim; any other type is
/// unicode killer, unicode victim, u8 weapon, i32 value.
/// </summary>
public sealed record SurvivalKill(byte Type, string Killer, string Victim, byte Weapon, int Value);

/// <summary>
/// Inbound Survival, CMapleSurvivalManager::OnPacket (restore maplesurvival.cpp:465-720; GMS @0x6e3110): u8 mode, then per mode
/// <list type="bullet">
/// <item>0 matching started, 1 and 3 matching cancelled or refused, 0x13 game start, 0x18 season record refreshed, 0x1D in the storm:
/// nothing more.</item>
/// <item>2 matched and 6 re-invite: i64 character id, bool short timer.</item>
/// <item>0x11 game result: 16 i32, 4 floats, u8 n, n × <see cref="SurvivalResultItem"/>.</item>
/// <item>0x12 reward level: i32. 0x15 progress: i64 exp, i32 level, i32 reward level.</item>
/// <item>0x14 game finish: bool end, i32 n, n × i64 character ids.</item>
/// <item>0x16 season: <see cref="SurvivalSeason"/>. The GMS2 client's own reader (0x14057ff20, 0x140580be4-0x140580c4e) takes the same
/// i32, i32, i64, string and seven i32.</item>
/// <item>0x17 own record: i64, i32, u8, i64 exp, i32 level, i32, i32, i64 (the restore's m_record0, m_record1, m_1c, m_exp, m_level,
/// m_1e, m_20, m_record7; the property names are the Maple2 server's).</item>
/// <item>0x19 kill feed: <see cref="SurvivalKill"/>. 0x1A own kills: i32. 0x1B alive, participants: i32, i32, u8 flag (== 1).</item>
/// <item>0x1E medal list: u8 n, n × (i32 equipped, i32 count, count × (i32 id, i64 expiry)).</item>
/// <item>0x1F medal added: u8 slot, i32 id, i64 expiry. 0x20 medal equipped: u8 slot, i32 id. 0x21 medal learned: u8 slot, i32 id.
/// A slot above 2 makes the client break with the rest of the body unread (maplesurvival.cpp:654, :666, :676), and so does this read.</item>
/// <item>0x23 pass gain: 4 i32. 0x24 name tag symbol: i32 object id, i16 symbol.</item>
/// </list>
/// Any other mode falls to the client's empty default (maplesurvival.cpp:716) with the body unread.
/// </summary>
public sealed record SurvivalPacket(byte Mode)
{
    public const byte MatchStartedMode = 0x00, MatchCancelledMode = 0x01, MatchedMode = 0x02, MatchRefusedMode = 0x03, ReinviteMode = 0x06,
        ResultMode = 0x11, RewardLevelMode = 0x12, GameStartMode = 0x13, GameFinishMode = 0x14, ProgressMode = 0x15, SeasonMode = 0x16,
        UpdateStatsMode = 0x17, SeasonRecordMode = 0x18, KillFeedMode = 0x19, OwnKillsMode = 0x1A, AliveCountsMode = 0x1B, InStormMode = 0x1D,
        LoadMedalsMode = 0x1E, MedalAddedMode = 0x1F, MedalEquippedMode = 0x20, MedalLearnedMode = 0x21, PassGainMode = 0x23, NameSymbolMode = 0x24;
    /// <summary>The highest medal slot the client takes (modes 0x1F-0x21 break above it).</summary>
    public const int MaxMedalSlot = 2;

    /// <summary>Modes 2 and 6: the character id (0 adds the first-match bind note) and the short (5 s) timer.</summary>
    public long CharacterId { get; init; }
    public bool Short { get; init; }
    /// <summary>Mode 0x11: the 16 i32 and 4 floats of the result, and the reward rows.</summary>
    public IReadOnlyList<int> ResultValues { get; init; } = Array.Empty<int>();
    public IReadOnlyList<float> ResultFloats { get; init; } = Array.Empty<float>();
    public IReadOnlyList<SurvivalResultItem> ResultItems { get; init; } = Array.Empty<SurvivalResultItem>();
    /// <summary>Modes 0x12 and 0x15: m_1a, the level the next level reward is for minus one.</summary>
    public int RewardLevel { get; init; }
    /// <summary>Mode 0x14: the flag (Korean version: the queue is idle again; global: watch the winner), and the finished character ids.</summary>
    public bool End { get; init; }
    public IReadOnlyList<long> Finished { get; init; } = Array.Empty<long>();
    /// <summary>Mode 0x16.</summary>
    public SurvivalSeason Season { get; init; }
    /// <summary>Mode 0x17 (and Exp, Level for 0x15).</summary>
    public long AccountId { get; init; }
    public int Unknown { get; init; }
    public bool GoldPass { get; init; }
    public long Exp { get; init; }
    public int Level { get; init; }
    public int SilverClaimed { get; init; }
    public int GoldClaimed { get; init; }
    public long ExpGained { get; init; }
    /// <summary>Mode 0x19.</summary>
    public SurvivalKill Kill { get; init; }
    /// <summary>Mode 0x1A: the local player's kills (the restore's m_alive).</summary>
    public int OwnKills { get; init; }
    /// <summary>Mode 0x1B: the players alive, the participants and the flag byte == 1 (the restore's m_killA / m_killB).</summary>
    public int Alive { get; init; }
    public int Participants { get; init; }
    public bool AliveFlag { get; init; }
    /// <summary>Mode 0x1E.</summary>
    public IReadOnlyList<SurvivalMedalType> Medals { get; init; } = Array.Empty<SurvivalMedalType>();
    /// <summary>Modes 0x1F-0x21: the slot, the medal id and (0x1F) the expiry.</summary>
    public byte Slot { get; init; }
    public int MedalId { get; init; }
    public long Expiry { get; init; }
    /// <summary>Mode 0x23: the 4 pass gain values (a, b, c, d).</summary>
    public IReadOnlyList<int> PassGain { get; init; } = Array.Empty<int>();
    /// <summary>Mode 0x24.</summary>
    public int ObjectId { get; init; }
    public short Symbol { get; init; }

    public static SurvivalPacket Read(ByteReader r)
    {
        byte mode = r.ReadByte();
        var o = new SurvivalPacket(mode);
        switch (mode) {
            case MatchStartedMode:
            case MatchCancelledMode:
            case MatchRefusedMode:
            case GameStartMode:
            case SeasonRecordMode:
            case InStormMode:
                break;
            case MatchedMode:
            case ReinviteMode:
                o = o with { CharacterId = r.ReadLong(), Short = r.ReadBool() };
                break;
            case ResultMode: {
                var values = new int[16];
                for (int i = 0; i < values.Length; i++) values[i] = r.ReadInt();
                var floats = new float[4];
                for (int i = 0; i < floats.Length; i++) floats[i] = r.ReadFloat();
                int n = r.ReadByte();
                var items = new List<SurvivalResultItem>(n);
                for (int i = 0; i < n; i++) {
                    int id = r.ReadInt();
                    short rarity = r.ReadShort();
                    int count = r.ReadInt();
                    var flags = new bool[4];
                    for (int j = 0; j < flags.Length; j++) flags[j] = r.ReadBool();
                    items.Add(new SurvivalResultItem(id, rarity, count, flags));
                }
                o = o with { ResultValues = values, ResultFloats = floats, ResultItems = items };
                break;
            }
            case RewardLevelMode:
                o = o with { RewardLevel = r.ReadInt() };
                break;
            case GameFinishMode: {
                bool end = r.ReadBool();
                int n = r.ReadInt();
                if (n < 0 || n > r.Available / 8) throw new InvalidDataException($"Survival finish count {n} with {r.Available} bytes left");
                var ids = new long[n];
                for (int i = 0; i < n; i++) ids[i] = r.ReadLong();
                o = o with { End = end, Finished = ids };
                break;
            }
            case ProgressMode:
                o = o with { Exp = r.ReadLong(), Level = r.ReadInt(), RewardLevel = r.ReadInt() };
                break;
            case SeasonMode: {
                int id = r.ReadInt(), active = r.ReadInt();
                long time = r.ReadLong();
                string name = r.ReadUnicodeString();
                int value = r.ReadInt();
                var extra = new int[6];
                for (int i = 0; i < extra.Length; i++) extra[i] = r.ReadInt();
                o = o with { Season = new SurvivalSeason(id, active, time, name, value, extra) };
                break;
            }
            case UpdateStatsMode:
                o = o with {
                    AccountId = r.ReadLong(), Unknown = r.ReadInt(), GoldPass = r.ReadBool(), Exp = r.ReadLong(), Level = r.ReadInt(),
                    SilverClaimed = r.ReadInt(), GoldClaimed = r.ReadInt(), ExpGained = r.ReadLong(),
                };
                break;
            case KillFeedMode:
                o = o with { Kill = ReadKill(r) };
                break;
            case OwnKillsMode:
                o = o with { OwnKills = r.ReadInt() };
                break;
            case AliveCountsMode:
                o = o with { Alive = r.ReadInt(), Participants = r.ReadInt(), AliveFlag = r.ReadByte() == 1 };
                break;
            case LoadMedalsMode: {
                int types = r.ReadByte();
                var list = new List<SurvivalMedalType>(types);
                for (int i = 0; i < types; i++) {
                    int equipped = r.ReadInt();
                    int count = r.ReadInt();
                    if (count < 0 || count > r.Available / 12) throw new InvalidDataException($"Survival medal count {count} with {r.Available} bytes left");
                    var medals = new List<SurvivalMedal>(count);
                    for (int j = 0; j < count; j++) medals.Add(new SurvivalMedal(r.ReadInt(), r.ReadLong()));
                    list.Add(new SurvivalMedalType(equipped, medals));
                }
                o = o with { Medals = list };
                break;
            }
            case MedalAddedMode:
            case MedalEquippedMode:
            case MedalLearnedMode: {
                byte slot = r.ReadByte();
                o = o with { Slot = slot };
                if (slot > MaxMedalSlot) return o;   // maplesurvival.cpp:654/:666/:676: break with the body unread
                o = o with { MedalId = r.ReadInt() };
                if (mode == MedalAddedMode) o = o with { Expiry = r.ReadLong() };
                break;
            }
            case PassGainMode:
                o = o with { PassGain = new[] { r.ReadInt(), r.ReadInt(), r.ReadInt(), r.ReadInt() } };
                break;
            case NameSymbolMode:
                o = o with { ObjectId = r.ReadInt(), Symbol = r.ReadShort() };
                break;
            default:
                return o;   // maplesurvival.cpp:716: default: break, body unread
        }
        r.ExpectEnd("Survival " + mode);
        return o;
    }

    /// <summary>Mode 0x19 (maplesurvival.cpp:574-590).</summary>
    static SurvivalKill ReadKill(ByteReader r)
    {
        byte type = r.ReadByte();
        if (type == 1) {
            int value = r.ReadInt();
            return new SurvivalKill(type, "", r.ReadUnicodeString(), 0, value);
        }
        string killer = r.ReadUnicodeString(), victim = r.ReadUnicodeString();
        byte weapon = r.ReadByte();
        return new SurvivalKill(type, killer, victim, weapon, r.ReadInt());
    }
}

/// <summary>
/// Outbound MapleSurvival (KMS 0xC2, restore maplesurvival.h:16; GMS2 0xAC): u8 mode. The restored CMapleSurvivalManager's sends
/// (maplesurvival.cpp:100-460): 0 RequestMatch, 1 AcceptMatch, 2 CancelMatch, 5 RequestSeasonRecord, 6 AcceptRejoin and 0x12
/// RequestRefresh carry nothing more, as does 4 RequestSquadMatch (the party chief registers its party); 3 RefuseMatch carries a u8 reason (<see cref="MapleSurvivalRefuse"/>).
/// <para>The global x64 client numbers three of them otherwise (its maplesurvival.cpp:573-655): CancelMatch 1 (@0x140581d40), AcceptMatch 2
/// (@0x140581de0) and CancelSquadMatch 5 (@0x1405822c0, <see cref="MapleSurvivalSquadCancel"/>), the number the Korean version's season
/// record request has, which that client does not send. <see cref="Mode"/> holds the Korean number; the wire follows the session's profile.</para>
/// </summary>
public sealed record MapleSurvivalRequest(byte Mode) : IProfileOutPacket
{
    public const byte Match = 0x00, Accept = 0x01, Cancel = 0x02, SquadMatch = 0x04, SeasonRecord = 0x05, Rejoin = 0x06, Refresh = 0x12;
    public const byte GlobalCancel = 0x01, GlobalAccept = 0x02;
    public Outbound Op => Outbound.MapleSurvival;
    public bool SentOn(ProtocolProfile profile) => !profile.IsGms2 || Mode != SeasonRecord;
    /// <summary>The request's number on the profile's wire.</summary>
    public byte WireMode(ProtocolProfile profile) => profile?.IsGms2 != true ? Mode : Mode switch
    {
        Accept => GlobalAccept,
        Cancel => GlobalCancel,
        _ => Mode,
    };
    public void Write(ByteWriter w, ProtocolProfile profile) => w.WriteByte(WireMode(profile));
    public void Write(ByteWriter w) => w.WriteByte(Mode);
}

/// <summary>The squad's leave of the queue: u8 5 on the global client (CancelSquadMatch @0x1405822c0). The Korean version has no request
/// of its own for it: its window sends the solo cancel 2 in both modes.</summary>
public sealed record MapleSurvivalSquadCancel : IProfileOutPacket
{
    public const byte GlobalMode = 0x05;
    public Outbound Op => Outbound.MapleSurvival;
    public void Write(ByteWriter w, ProtocolProfile profile) => w.WriteByte(profile?.IsGms2 == true ? GlobalMode : MapleSurvivalRequest.Cancel);
    public void Write(ByteWriter w) => w.WriteByte(MapleSurvivalRequest.Cancel);
}

/// <summary>RefuseMatch (maplesurvival.cpp:393-399): u8 3, u8 reason (the match box's cancel sends 0).</summary>
public sealed record MapleSurvivalRefuse(byte Reason) : IOutPacket
{
    public const byte Mode = 0x03;
    public Outbound Op => Outbound.MapleSurvival;
    public void Write(ByteWriter w) { w.WriteByte(Mode); w.WriteByte(Reason); }
}

/// <summary>BuyPass (maplesurvival.cpp:447-453): u8 0x22, bool paid pass, i64 price; throttled 1000 ms under key 0x22. The bundle
/// window's two buttons send false (the plain price) and true (the bundle price) in both versions; the pass window's own box
/// (<see cref="PassBox"/>) sends true in the Korean version and false in the global one (OnBuyBox, call @0x140698958), where the
/// flag says "the bundle".</summary>
public sealed record MapleSurvivalBuyPass(bool Paid, long Price) : IProfileOutPacket
{
    public const byte Mode = 0x22;
    /// <summary>The buy of the pass window's box, not of the bundle window.</summary>
    public bool PassBox { get; init; }
    public Outbound Op => Outbound.MapleSurvival;
    public void Write(ByteWriter w, ProtocolProfile profile) => Write(w, Paid && !(PassBox && profile?.IsGms2 == true));
    public void Write(ByteWriter w) => Write(w, Paid);
    void Write(ByteWriter w, bool flag) { w.WriteByte(Mode); w.WriteBool(flag); w.WriteLong(Price); }
}

/// <summary>EquipSkin (maplesurvival.cpp:432-439): u8 8, u8 slot (0 tail, 1 riding, 2 gliding), i32 skin id (0 takes the slot's
/// skin off); not throttled.</summary>
public sealed record MapleSurvivalEquipSkin(byte Slot, int Skin) : IOutPacket
{
    public const byte Mode = 0x08;
    public Outbound Op => Outbound.MapleSurvival;
    public void Write(ByteWriter w) { w.WriteByte(Mode); w.WriteByte(Slot); w.WriteInt(Skin); }
}

/// <summary>ClaimRewards (maplesurvival.cpp:454-460): u8 0x23, i32 free levels claimed up to, i32 paid levels claimed up to.</summary>
public sealed record MapleSurvivalClaimRewards(int Free, int Paid) : IOutPacket
{
    public const byte Mode = 0x23;
    public Outbound Op => Outbound.MapleSurvival;
    public void Write(ByteWriter w) { w.WriteByte(Mode); w.WriteInt(Free); w.WriteInt(Paid); }
}

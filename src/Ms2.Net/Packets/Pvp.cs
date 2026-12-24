using Maple2.PacketLib.Tools;
using Ms2.Net.Wire;

namespace Ms2.Net.Packets;

/// <summary>A Pvp message (<see cref="PvpMessage.Read"/>).</summary>
public abstract record PvpMessage(byte Mode) {
    /// <summary>
    /// Inbound Pvp (CSceneStateGame::OnPvp @0x141732350, scenestategame.cpp:4986): u8 mode.
    /// <list type="bullet">
    /// <item>'d' 0x64: i32 object id, then CPvPInfo::ReadPointTeamMode (pvpinfo.cpp:156): i32 point, u8 team, u8 mode.</item>
    /// <item>'e' 0x65: u8 win (the own PC's win or lose pose).</item>
    /// <item>'f' 0x66: CPVPManager::Clear, no body.</item>
    /// <item>0x67-0x6a, CPVPManager::OnMessage (pvpmanager.cpp:88) -> Unk_PvpTimer::OnMessage (@0x141017950,
    /// unit_141017950_pvprankinglist.cpp:143-201), the field ranking: 0x67 i64 character id, i32 score, kill, death, n1c (GMS2 @0x1408cce40: no n1c, 0 here);
    /// 0x68 i32 rank; 0x69 i32 string id, unicode name; 0x6a i64 character id, i32 damage (read as unsigned).</item>
    /// <item>4 (CGuildManager::SetTargetGuildAndNotify, guildmanager.cpp:1221): i64 guild id, unicode guild name. The client reads
    /// the packet through Unk_GuildTarget's CInputStream base: vfunc_4 is ReadInt64 and vfunc_8 ReadUnicodeString (commonfiles/stream.h).</item>
    /// <item>9: i32 arg (CPVPManager::SetPvPState(1, arg), the arena registration). 10: no body (SetPvPState(0, 0)). 11: i32 arg
    /// (SetPvPState(2, arg), the match is ready). 12: the game rule's wait times (CGameRule::ReadValues, gamerule.cpp:880): u8 count,
    /// then count x (i32 key, i32 value). 0x11: i32 result (0 = the "in the arena field" box).</item>
    /// <item>'r' (UIPvPGuildTeamDialog::FUN_14133a210, uipvpguildteamdialog.cpp:285): per guild i64 id, unicode name, unicode mark,
    /// twice. 'u' (UIPvPGuildTeamResultDialog::SetGuildBattleResult, uipvpguildteamresultdialog.cpp:170, Unk_PgtrGuild::FUN_141340650
    /// :82): per guild unicode name, i64 id, i32 score, i32 minutes, i32 seconds, unicode mark, twice; then i32 reward count.</item>
    /// <item>The rank duel (CPvpRankDuelComponent::OnMessage, pvprankduelcomponent.cpp:234): 0xe and 0xf no body; 0x10 bool matched;
    /// 0x12 the result (UIPvPRankDuelResultDialog::FUN_140f90b10, uipvprankduelresultdialog.cpp:147); 0x13 bool; 0x16 four i32;
    /// 0x17 i32 count then count x CIngredientInfo::Read (3 x i32, commonstruct_wa.cpp:113); 0x19 no body; 0x1a, 0x1c-0x1f i32;
    /// 0x1b two i32.</item>
    /// <item>The team tables (Unk_PvpEntryBlock::OnMessage @0x14101b830, unit_14101b7f0_pvpteammembertables.cpp:71): 0x6b no body;
    /// 0x6c two i32; 0x6d i64 character id, CPvPInfo::ReadRecordFromPacket (pvpinfo.cpp:172: i32 win, lose, kill); 0x6e two i32;
    /// 0x6f two i32; 0x70 two i32; 0x71 unicode name, u8 kind; in the global client 0x76 i64 character id, i32 tail length.</item>
    /// </list>
    /// Every other mode is a <see cref="PvpOther"/> with its body left unread: the client hands it to CPVPManager::OnMessage,
    /// whose three parts ignore a mode they do not know.
    /// </summary>
    public static PvpMessage Read(ByteReader r) => Read(r, ProtocolProfile.Kms2525);

    public static PvpMessage Read(ByteReader r, ProtocolProfile profile) {
        byte mode = r.ReadByte();
        PvpMessage m;
        switch (mode) {
            case (byte)'d': m = new PvpPointInfo(r.ReadInt(), r.ReadInt(), r.ReadByte(), r.ReadByte()); break;
            case (byte)'e': m = new PvpWinLose(r.ReadBool()); break;
            case (byte)'f': m = new PvpClear(); break;
            case 4: m = new PvpTargetGuild(r.ReadLong(), r.ReadUnicodeString()); break;
            case 9: m = new PvpArenaRegistered(r.ReadInt()); break;
            case 10: m = new PvpArenaCancelled(); break;
            case 11: m = new PvpArenaMatched(r.ReadInt()); break;
            case 12: m = new PvpWaitTimes(ReadPairs(r)); break;
            case 0x11: m = new PvpArenaFieldResult(r.ReadInt()); break;
            case (byte)'r': m = new PvpGuildTeams(ReadTeamGuild(r), ReadTeamGuild(r)); break;
            case (byte)'u': m = new PvpGuildBattleResult(ReadResultGuild(r), ReadResultGuild(r), r.ReadInt()); break;
            case 0xe: m = new PvpRankDuelRegistered(); break;
            case 0xf: m = new PvpRankDuelUnregistered(); break;
            case 0x10: m = new PvpRankDuelMatch(r.ReadBool()); break;
            case 0x12: m = ReadDuelResult(r); break;
            case 0x13: m = new PvpRankDuelRelease(r.ReadBool()); break;
            case 0x16: m = new PvpRankDuelOwnRecord(r.ReadInt(), r.ReadInt(), r.ReadInt(), r.ReadInt()); break;
            case 0x17: m = new PvpRankDuelRecords(ReadDuelRecords(r)); break;
            case 0x19: m = new PvpRankDuelObserve(); break;
            case 0x1b: m = new PvpRankDuelRound(r.ReadInt(), r.ReadInt()); break;
            case 0x1a: case 0x1c: case 0x1d: case 0x1e: case 0x1f: m = new PvpRankDuelBanner(mode, r.ReadInt()); break;
            case 0x67: m = new PvpRankRow(r.ReadLong(), r.ReadInt(), r.ReadInt(), r.ReadInt(), profile.IsGms2 ? 0 : (uint)r.ReadInt()); break;
            case 0x68: m = new PvpLastRank(r.ReadInt()); break;
            case 0x69: m = new PvpKillNotice(r.ReadInt(), r.ReadUnicodeString()); break;
            case 0x6a: m = new PvpDamage(r.ReadLong(), (uint)r.ReadInt()); break;
            case 0x6b: m = new PvpTeamReset(); break;
            case 0x6c: m = new PvpTeamScores(r.ReadInt(), r.ReadInt()); break;
            case 0x6d: m = new PvpTeamMemberRecord(r.ReadLong(), r.ReadInt(), r.ReadInt(), r.ReadInt()); break;
            case 0x6e: m = new PvpTeamResult(r.ReadInt(), r.ReadInt()); break;
            case 0x6f: m = new PvpTeamFlagGauge(r.ReadInt(), r.ReadInt()); break;
            case 0x70: m = new PvpTeamNotice(r.ReadInt(), r.ReadInt()); break;
            case 0x71: m = new PvpTeamFlagNotice(r.ReadUnicodeString(), r.ReadByte()); break;
            case 0x76 when profile.IsGms2: m = new PvpTailCount(r.ReadLong(), r.ReadInt()); break;
            default: return new PvpOther(mode);
        }
        r.ExpectEnd("Pvp");
        return m;
    }

    /// <summary>CGameRule::ReadValues (gamerule.cpp:880): u8 count, then count x (i32 key, i32 value).</summary>
    public static PvpPair[] ReadPairs(ByteReader r) {
        int n = r.ReadByte();
        var a = new PvpPair[n];
        for (int i = 0; i < n; i++) a[i] = new PvpPair(r.ReadInt(), r.ReadInt());
        return a;
    }

    static PvpTeamGuild ReadTeamGuild(ByteReader r) => new(r.ReadLong(), r.ReadUnicodeString(), r.ReadUnicodeString());

    static PvpResultGuild ReadResultGuild(ByteReader r) => new(r.ReadUnicodeString(), r.ReadLong(), r.ReadInt(), r.ReadInt(), r.ReadInt(), r.ReadUnicodeString());

    static PvpRankDuelResult ReadDuelResult(ByteReader r) =>
        new(r.ReadLong(), ReadDuelSide(r), ReadDuelSide(r));

    static PvpDuelSide ReadDuelSide(ByteReader r) =>
        new(r.ReadUnicodeString(), r.ReadLong(), r.ReadInt(), r.ReadInt(), r.ReadInt(), r.ReadInt());

    static PvpDuelRecord[] ReadDuelRecords(ByteReader r) {
        int n = r.ReadInt();
        var rows = new List<PvpDuelRecord>();
        for (int i = 0; i < n; i++) rows.Add(new PvpDuelRecord(r.ReadInt(), r.ReadInt(), r.ReadInt()));
        return rows.ToArray();
    }
}

/// <summary>A (key, value) pair of the game rule's value map.</summary>
public readonly record struct PvpPair(int Key, int Value);

/// <summary>Pvp 4: the guild a guild battle points at (CGuildManager m_targetGuildId and m_targetGuildName).</summary>
public sealed record PvpTargetGuild(long GuildId, string Name) : PvpMessage(4);

/// <summary>Pvp 9: SetPvPState(1, arg), the individual arena registration (the selected arena).</summary>
public sealed record PvpArenaRegistered(int Arg) : PvpMessage(9);

/// <summary>Pvp 10: SetPvPState(0, 0), the registration ends.</summary>
public sealed record PvpArenaCancelled() : PvpMessage(10);

/// <summary>Pvp 11: SetPvPState(2, arg), the match is ready (the join box).</summary>
public sealed record PvpArenaMatched(int Arg) : PvpMessage(11);

/// <summary>Pvp 12: the arena wait times, (arena key, wait milliseconds) pairs stored in the game rule.</summary>
public sealed record PvpWaitTimes(PvpPair[] Pairs) : PvpMessage(12);

/// <summary>Pvp 0x11: the answer to an arena field entry; 0 shows s_rank_duel_ui_error_in_arena_field.</summary>
public sealed record PvpArenaFieldResult(int Result) : PvpMessage(0x11);

/// <summary>A guild of the guild battle HUD (Pvp 'r'): id, name, mark.</summary>
public readonly record struct PvpTeamGuild(long GuildId, string Name, string Mark);

/// <summary>Pvp 'r': the two guilds of a guild battle (UIPvPGuildTeamDialog m_info).</summary>
public sealed record PvpGuildTeams(PvpTeamGuild A, PvpTeamGuild B) : PvpMessage((byte)'r');

/// <summary>A guild of the guild battle result (Pvp 'u'): name, id, score, minutes, seconds, mark.</summary>
public readonly record struct PvpResultGuild(string Name, long GuildId, int Score, int Minutes, int Seconds, string Mark);

/// <summary>Pvp 'u': the guild battle result, the two guilds and the reward item count.</summary>
public sealed record PvpGuildBattleResult(PvpResultGuild A, PvpResultGuild B, int RewardCount) : PvpMessage((byte)'u');

/// <summary>Pvp 0xe: the rank duel registration is accepted (CPvpRankDuelComponent m_state = 1).</summary>
public sealed record PvpRankDuelRegistered() : PvpMessage(0xe);

/// <summary>Pvp 0xf: the rank duel registration ended (m_state = 0).</summary>
public sealed record PvpRankDuelUnregistered() : PvpMessage(0xf);

/// <summary>Pvp 0x10: the rank duel match; true = matched (m_state = 2 and the join box), false = failed (m_state = 0).</summary>
public sealed record PvpRankDuelMatch(bool Matched) : PvpMessage(0x10);

/// <summary>One side of the rank duel result: name, character id, score, minutes, seconds, reward.</summary>
public readonly record struct PvpDuelSide(string Name, long CharacterId, int Score, int Minutes, int Seconds, int Reward);

/// <summary>Pvp 0x12: the rank duel result (winner character id, the left and the right side).</summary>
public sealed record PvpRankDuelResult(long WinnerId, PvpDuelSide Left, PvpDuelSide Right) : PvpMessage(0x12);

/// <summary>Pvp 0x13: true removes the local player's state flag 1, false moves the player to the origin (efd::Point3::ZERO) and adds it.</summary>
public sealed record PvpRankDuelRelease(bool Release) : PvpMessage(0x13);

/// <summary>Pvp 0x16: the own rank duel record: league, rating (GetGradeOfRating's input), the all-time best rating (the fork keeps the best across
/// seasons and sends 0 before the first result) and the reward gauge value (UIRankPvPDialog::UpdateOwnRecord, uirankpvpdialog.cpp:315: m_value24 and m_value28).</summary>
public sealed record PvpRankDuelOwnRecord(int League, int Rating, int BestRating, int Gauge) : PvpMessage(0x16);

/// <summary>A rank duel statistic row (RankDuelStatisticalData: the job group key, its wins and its losses; UpdateHistoryRows).</summary>
public readonly record struct PvpDuelRecord(int Key, int Wins, int Losses);

/// <summary>Pvp 0x17: the rank duel history; the component sums both counters over the rows.</summary>
public sealed record PvpRankDuelRecords(PvpDuelRecord[] Rows) : PvpMessage(0x17);

/// <summary>Pvp 0x19: matching complete to observe (when idle and the observer option is on).</summary>
public sealed record PvpRankDuelObserve() : PvpMessage(0x19);

/// <summary>Pvp 0x1b: the round intro's time on screen in ms, then the round number. CPvpRankDuelComponent::OnMessage
/// (pvprankduelcomponent.cpp:304-313) passes them to UIEventIntroduce::OnRound in the other order: the movie's onRound draws its
/// first argument as the round and gives the second to addMovie as the time.</summary>
public sealed record PvpRankDuelRound(int DurationMs, int Round) : PvpMessage(0x1b);

/// <summary>Pvp 0x1a OnFight, 0x1c OnWin, 0x1d OnLose, 0x1e OnDraw, 0x1f OnPerfect of UIEventIntroduce, each with the intro's
/// time on screen in ms.</summary>
public sealed record PvpRankDuelBanner(byte BannerMode, int Value) : PvpMessage(BannerMode);

/// <summary>Pvp 0x6b: the team result dialog resets and selects the own team.</summary>
public sealed record PvpTeamReset() : PvpMessage(0x6b);

/// <summary>Pvp 0x6c: the two team scores.</summary>
public sealed record PvpTeamScores(int ScoreA, int ScoreB) : PvpMessage(0x6c);

/// <summary>Pvp 0x6d: a team member's record (win, lose, kill); the client reads it only for a PC in the field.</summary>
public sealed record PvpTeamMemberRecord(long CharacterId, int Win, int Lose, int Kill) : PvpMessage(0x6d);

/// <summary>Pvp 0x6e: the team result (winning team, member count).</summary>
public sealed record PvpTeamResult(int Team, int Count) : PvpMessage(0x6e);

/// <summary>Pvp 0x6f: the flag gauge (the first i32 is unused, the second divided by 10 is the red team percent).</summary>
public sealed record PvpTeamFlagGauge(int Unused, int Value) : PvpMessage(0x6f);

/// <summary>Pvp 0x70: a team notice (kind 1 or 2, outcome 0-2).</summary>
public sealed record PvpTeamNotice(int Kind, int Outcome) : PvpMessage(0x70);

/// <summary>Pvp 0x76, global client only: the length of a player's survival tail (CPcTailCount).</summary>
public sealed record PvpTailCount(long CharacterId, int Count) : PvpMessage(0x76);

/// <summary>Pvp 0x71: a flag notice (kind 1 or 2) naming a player.</summary>
public sealed record PvpTeamFlagNotice(string Name, byte Kind) : PvpMessage(0x71);

/// <summary>
/// Inbound TeamPvp (RecvOp 0x9A, UIPvPGuildTeamDialog::vfunc_79, uipvpguildteamdialog.cpp:230): u8 type. 's' the round state: i32 round, i32 end time,
/// i32 unused, i32 count, count x i64 character id, then per guild i64 id, i32 score, twice. 't' the round result: i64 winner guild id
/// (0 = a draw).
/// </summary>
public abstract record TeamPvpMessage(byte Type) {
    public static TeamPvpMessage Read(ByteReader r) {
        byte type = r.ReadByte();
        TeamPvpMessage m;
        if (type == (byte)'s') {
            int round = r.ReadInt(), end = r.ReadInt(), unused = r.ReadInt(), n = r.ReadInt();
            var ids = new List<long>();
            for (int i = 0; i < n; i++) ids.Add(r.ReadLong());
            m = new TeamPvpRound(round, end, unused, ids.ToArray(), new TeamPvpScore(r.ReadLong(), r.ReadInt()), new TeamPvpScore(r.ReadLong(), r.ReadInt()));
        }
        else if (type == (byte)'t') m = new TeamPvpResult(r.ReadLong());
        else return new TeamPvpOther(type);
        r.ExpectEnd("TeamPvp");
        return m;
    }
}

/// <summary>A guild's id and score in a round.</summary>
public readonly record struct TeamPvpScore(long GuildId, int Score);

/// <summary>TeamPvp 's': the round state of the guild battle HUD.</summary>
public sealed record TeamPvpRound(int Round, int EndTime, int Unused, long[] CharacterIds, TeamPvpScore A, TeamPvpScore B) : TeamPvpMessage((byte)'s');

/// <summary>TeamPvp 't': the round result; the winner guild id, 0 for none.</summary>
public sealed record TeamPvpResult(long WinnerGuildId) : TeamPvpMessage((byte)'t');

/// <summary>A TeamPvp type the client does not handle (its body stays unread).</summary>
public sealed record TeamPvpOther(byte OtherType) : TeamPvpMessage(OtherType);

/// <summary>Pvp 'd': a PC's PvP point, team and mode (CPvPInfo m_nPoint, m_nTeam, m_nMode).</summary>
public sealed record PvpPointInfo(int ObjectId, int Point, byte Team, byte PvpMode) : PvpMessage((byte)'d');

/// <summary>Pvp 'e': the own PC's result pose, vfunc_59(0x28, 0, win ? 0x73 : 0x74, 0).</summary>
public sealed record PvpWinLose(bool Win) : PvpMessage((byte)'e');

/// <summary>Pvp 'f': CPVPManager::Clear.</summary>
public sealed record PvpClear() : PvpMessage((byte)'f');

/// <summary>Pvp 0x67: a character's ranking row (Unk_PvpTimer FUN_141018260).</summary>
public sealed record PvpRankRow(long CharacterId, int Score, int Kill, int Death, uint N1c) : PvpMessage(0x67);

/// <summary>Pvp 0x68: the own last rank for the result dialog (UIPvPResultDialog::SetLastResult).</summary>
public sealed record PvpLastRank(int Rank) : PvpMessage(0x68);

/// <summary>Pvp 0x69: FormatStringId(string id, name) as a system notice of type 4 with System_KillSlayer.</summary>
public sealed record PvpKillNotice(int StringId, string Name) : PvpMessage(0x69);

/// <summary>Pvp 0x6a: a character's damage (Unk_PvpTimer FUN_141018540).</summary>
public sealed record PvpDamage(long CharacterId, uint Damage) : PvpMessage(0x6a);

/// <summary>A Pvp mode the client does not handle (CPVPManager::OnMessage's three parts ignore it), so its body stays unread. Every mode
/// the client handles has its own record above (the whole list is checked by PvpPacketTests.EveryModeTheClientHandlesHasAReader).</summary>
public sealed record PvpOther(byte OtherMode) : PvpMessage(OtherMode);

/// <summary>
/// Inbound PlayerKillNotice (CSceneStateGame::OnPlayerKillNotice @0x141733850, scenestategame.cpp:4344): u8 mode. Mode 0:
/// unicode killer, unicode victim (UIPvPKillLogDialog::AddKill). Mode 1: a StringIdInterface text (the system notice, type
/// 4). The client reads nothing more for another mode (the kill log dialog still opens), so that body stays unread.
/// </summary>
public sealed record PlayerKillNotice(byte Mode, string Killer, string Victim, StringIdText Text) {
    public static PlayerKillNotice Read(ByteReader r) {
        byte mode = r.ReadByte();
        PlayerKillNotice m;
        if (mode == 0) m = new PlayerKillNotice(0, r.ReadUnicodeString(), r.ReadUnicodeString(), null);
        else if (mode == 1) m = new PlayerKillNotice(1, "", "", StringIdText.Read(r));
        else return new PlayerKillNotice(mode, "", "", null);
        r.ExpectEnd("PlayerKillNotice");
        return m;
    }
}

/// <summary>
/// The guild championship's Pvp send (SendOp::Pvp, a u8 mode and no body): 1 registers the guild (UIGuildDialog OnRegistPVP,
/// uiguilddialog.cpp:996-1052), 2 takes the registration back (the unregistPvP box's yes, :599-604), 3 joins the guild's match
/// (CGuildManager::SendPVPMode3 @0x1413bc050, guildmanager.cpp:1179) and 4 joins as the champion guild (SendPVPMode4
/// @0x1413bc190, :1204, the checkChampionGuild box's yes). The individual arena sends 10 (unregister, UIIndividualPvPDialog
/// SendPVPMode10 @0x1412cb770) and 0x0b (join the match, CPVPManager::SendCancelRequest @0x141280d40) the same way; its register
/// carries the arena (<see cref="PvpArenaRegisterRequest"/>).
/// </summary>
public sealed record PvpRequest(byte Mode) : IOutPacket {
    public Outbound Op => Outbound.Pvp;
    public void Write(ByteWriter w) => w.WriteByte(Mode);
}

/// <summary>
/// The individual arena's register send (UIIndividualPvPDialog FUN_1412cb4e0 @0x1412cb4e0, uiindividualpvpdialog.cpp:308-337):
/// SendOp::Pvp, u8 9 and the i32 arena type picked in the dialog. Mode 10 (take the registration back, SendPVPMode10 @0x1412cb770)
/// and 0x0b (join the matched arena, CPVPManager::SendCancelRequest @0x141280d40) carry no body (<see cref="PvpRequest"/>).
/// </summary>
public sealed record PvpArenaRegisterRequest(int Arena) : IOutPacket {
    public const byte Mode = 9;
    public Outbound Op => Outbound.Pvp;
    public void Write(ByteWriter w) { w.WriteByte(Mode); w.WriteInt(Arena); }
}

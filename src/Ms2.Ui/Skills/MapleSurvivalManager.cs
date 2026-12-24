using System;
using System.Collections.Generic;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Hud;

namespace Ms2.Ui.Skills;

/// <summary>
/// CMapleSurvivalManager (the restored client's maplesurvival.h:56-104, maplesurvival.cpp:296-720; GMS ctor @0x6e2dc0, OnPacket
/// @0x6e3110): the Mushking Royale state the Survival packet fills and the requests the survival windows send on MapleSurvival.
/// The host gives the text lookups, the sends, the boxes, the sounds and the own PC; the windows listen to the events (the
/// restore's MushkingUI hooks and its posted notifies).
/// </summary>
public sealed class MapleSurvivalManager
{
    /// <summary>The feature that makes the pass dialog the survival window (SurvivalContents03, maplesurvival.cpp:176-181).</summary>
    public const int PassModeFeature = 160;

    /// <summary>m_state (+4): 0 idle, 1 matching, 2 matched.</summary>
    public int State { get; private set; }
    /// <summary>m_seasonId (+8) and m_seasonValue (+0xc): the last season mode 0x16 carried with active 1.</summary>
    public int SeasonId { get; private set; }
    public int SeasonValue { get; private set; }
    /// <summary>m_exp (+0x10) and m_level (+0x18): mode 0x15 or 0x17.</summary>
    public long Exp { get; private set; }
    public int Level { get; private set; }
    /// <summary>m_1a: the last level whose reward was taken (modes 0x12, 0x15).</summary>
    public int RewardLevel { get; private set; }
    /// <summary>m_1c, m_1e, m_20 and the record's first i64, i32 and last i64 (mode 0x17).</summary>
    public bool GoldPass { get; private set; }
    public int SilverClaimed { get; private set; }
    public int GoldClaimed { get; private set; }
    public long RecordAccountId { get; private set; }
    public int RecordValue { get; private set; }
    public long RecordExpGained { get; private set; }
    /// <summary>m_result (mode 0x11).</summary>
    public SurvivalPacket Result { get; private set; }
    /// <summary>m_season (mode 0x16 with active 1).</summary>
    public SurvivalSeason Season { get; private set; }
    /// <summary>The own kills (mode 0x1a, the restore's m_alive), the players alive and the participants with the flag (mode 0x1b,
    /// the restore's m_killA / m_killB).</summary>
    public int OwnKills { get; private set; }
    public int Alive { get; private set; }
    public int Participants { get; private set; }
    public bool AliveFlag { get; private set; }
    /// <summary>m_passGain (mode 0x23).</summary>
    public IReadOnlyList<int> PassGain { get; private set; } = new int[4];

    /// <summary>CSurvivalStormManager: the storm zones of the SurvivalEvent packet.</summary>
    public SurvivalStormManager Storm { get; }

    public MapleSurvivalManager() => Storm = new SurvivalStormManager(this);

    readonly List<long> finishList = new();
    /// <summary>m_finishList (+0x30): the character ids mode 0x14 listed since the last game start.</summary>
    public IReadOnlyList<long> FinishList => finishList;

    /// <summary>The kill feed's most entries (the older ones drop first).</summary>
    public const int KillFeedMax = 8;
    readonly List<SurvivalKill> killFeed = new();
    public IReadOnlyList<SurvivalKill> KillFeed => killFeed;

    /// <summary>m_skinSlots (+0x3c, three): equipped medal and the owned ones (id, expiry).</summary>
    public sealed class SkinSlot
    {
        public int Equipped;
        public readonly List<SurvivalMedal> Skins = new();
    }
    public readonly SkinSlot[] SkinSlots = { new(), new(), new() };

    // ---- host ----
    /// <summary>GetStringCommonByKey (the restore's Key) and GetStringCommon.</summary>
    public Func<string, string> CommonByKey = _ => "";
    public Func<int, string> Common = _ => "";
    /// <summary>SystemLine: ShowSystemNotice(text, 2, 1) (maplesurvival.cpp:77-80).</summary>
    public Action<string> SystemLine = _ => { };
    /// <summary>ShowSystemNotice(text, kind, 1) for the refusal lines of the squad register (maplesurvival.cpp:417 uses kind 1).</summary>
    public Action<string, int> SystemNotice = (_, _) => { };
    /// <summary>PlaySystemSound(name, "").</summary>
    public Action<string> Sound = _ => { };
    /// <summary>FUN_140d73c60: the box shown.</summary>
    public Action<MessageBoxData> ShowBox = MessageBoxQueue.Show;
    /// <summary>FUN_140710590: the packet sent.</summary>
    public Action<IOutPacket> Send = _ => { };
    public Func<long> NowMsec = () => Environment.TickCount64;
    public PacketThrottle Throttle = PacketThrottle.Global;
    /// <summary>IsPassMode: feature <see cref="PassModeFeature"/>.</summary>
    public Func<bool> PassMode = () => false;
    /// <summary>LocalCharacterId (maplesurvival.cpp:107): the own character id, 0 without one.</summary>
    public Func<long> LocalCharacterId = () => 0;
    /// <summary>The local PC's GetCurStateId, null without a local PC (mode 0x1d).</summary>
    public Func<int?> OwnStateId = () => null;
    /// <summary>Mode 0x24: the PC of the object id takes the symbol, keeping its shown flag, and its name tag refreshes.</summary>
    public Action<int, ushort> SetSymbol = (_, _) => { };

    // ---- the windows (MushkingUI and the posted notifies) ----
    /// <summary>Lobby_OnState / Pass_OnState, then NotifySurvivalState.</summary>
    public event Action StateChanged;
    /// <summary>Lobby_OnSeason (modes 0x12, 0x15; 0x16 and 0x18 with the pass mode off).</summary>
    public event Action LobbySeasonChanged;
    /// <summary>Pass_OnSeason (modes 0x16 and 0x18 with the pass mode on).</summary>
    public event Action PassSeasonChanged;
    /// <summary>Pass_OnRecord (mode 0x17).</summary>
    public event Action RecordChanged;
    /// <summary>Result_Show (mode 0x11).</summary>
    public event Action ResultReceived;
    /// <summary>Mode 0x13: StormFx_OnClear, KillLog_OnGameStart, NotifySurvivalGameStart.</summary>
    public event Action GameStarted;
    /// <summary>Mode 0x14: Observer_OnGameFinish(in the list), NotifySurvivalGameFinishEx.</summary>
    public event Action<bool> GameFinished;
    /// <summary>KillLog_OnKill (mode 0x19).</summary>
    public event Action<SurvivalKill> Killed;
    /// <summary>KillLog_OnAlive (mode 0x1a).</summary>
    public event Action OwnKillsChanged;
    /// <summary>KillLog_OnCounts (mode 0x1b).</summary>
    public event Action<bool> AliveCountsChanged;
    /// <summary>RefreshSkins (GMS 0x6e2810: Pass_OnSkins, Skin_OnSkins).</summary>
    public event Action SkinsChanged;

    /// <summary>The sounds (maplesurvival.cpp:472, :492, :601).</summary>
    public const string MatchingSound = "guildBattle_Apply", MatchedSound = "guildBattle_MatchingSuccess", StormSound = "System_LazySpore_01";
    /// <summary>The matched box's countdown text (common 0x2b8) and seconds (short timer 5, else 15).</summary>
    public const int CountdownCommon = 0x2b8, ShortSeconds = 5, LongSeconds = 0xf;
    /// <summary>The PC states mode 0x1d says nothing in (GMS 0x6e4469).</summary>
    public static bool StormQuietState(int state) => state is 0x3f or 0xc or 0x42;

    /// <summary>The last match or rejoin box shown (tests, the HUD).</summary>
    public MessageBoxData LastBox { get; private set; }

    // ---- requests (op MapleSurvival, u8 mode first) ----
    /// <summary>RequestMatch (maplesurvival.cpp:382-390): while matched the rejoin line, else mode 0.</summary>
    public void RequestMatch()
    {
        if (State == 2) { SystemLine(CommonByKey("s_maple_survival_matching_rejoin")); return; }
        Send(new MapleSurvivalRequest(MapleSurvivalRequest.Match));
    }
    /// <summary>Whether the session talks to a global server: its client numbers the match requests differently.</summary>
    public Func<bool> Gms2 = () => false;
    /// <summary>AcceptMatch: mode 1. The global client (0x140581de0) refuses in a party with a notice and sends mode 2 only while matched.</summary>
    public void AcceptMatch()
    {
        if (!Gms2()) { Send(new MapleSurvivalRequest(MapleSurvivalRequest.Accept)); return; }
        if (InSquad(Party())) { SystemNotice(CommonByKey("s_maple_survival_error_solo_join"), 1); return; }
        if (State == 2) Send(new MapleSurvivalRequest(MapleSurvivalRequest.Gms2Accept));
    }
    /// <summary>CancelMatch: mode 2. The global client (0x140581d40) sends mode 1, only while queued.</summary>
    public void CancelMatch()
    {
        if (!Gms2()) Send(new MapleSurvivalRequest(MapleSurvivalRequest.Cancel));
        else if (State == 1) Send(new MapleSurvivalRequest(MapleSurvivalRequest.Gms2Cancel));
    }
    /// <summary>The squad's unregister: our client sends the solo one. The global client (0x1405822c0) has mode 5, throttled 1000 ms,
    /// which a party member who is not the chief cannot send.</summary>
    public void CancelSquadMatch()
    {
        if (!Gms2()) { CancelMatch(); return; }
        var party = Party();
        if (!InSquad(party) || party.IsLeader) Throttled(MapleSurvivalRequest.Gms2SquadCancel, 1000);
    }
    static bool InSquad(SquadParty p) => p.InParty && p.Members > 1;
    /// <summary>RefuseMatch: mode 3 with the reason; the global client sends it only while matched.</summary>
    public void RefuseMatch(byte reason)
    {
        if (!Gms2() || State == 2) Send(new MapleSurvivalRefuse(reason));
    }
    public void AcceptRejoin() => Send(new MapleSurvivalRequest(MapleSurvivalRequest.Rejoin));
    /// <summary>The party as the squad register sees it (CPartyManager: IsInParty, IsLocalPlayerLeader, GetMemberCount,
    /// IsSurvivalSquadRegistered).</summary>
    public readonly record struct SquadParty(bool InParty, bool IsLeader, int Members, bool Registered);
    public Func<SquadParty> Party = () => default;
    /// <summary>The party size a squad cannot reach (maplesurvival.cpp:411).</summary>
    public const int SquadOverCount = 5;
    /// <summary>The refusal line key RequestSquadMatch gives for the party, null when the register may go (maplesurvival.cpp:407-416).</summary>
    public static string SquadRefusal(SquadParty p) =>
        p.InParty && !p.IsLeader ? "s_maple_survival_error_squad_register_only_party_chief"
        : p.Members >= SquadOverCount ? "s_maple_survival_error_squad_register_over_count"
        : p.Registered ? "s_maple_survival_ui_cant_now" : null;
    /// <summary>RequestSquadMatch (:405-424): a refusal line, else mode 4 throttled 1000 ms under key 4. False when refused.</summary>
    public bool RequestSquadMatch()
    {
        string error = SquadRefusal(Party());
        if (error != null) { SystemNotice(CommonByKey(error), 1); return false; }
        Throttled(MapleSurvivalRequest.SquadMatch, 1000);
        return true;
    }
    /// <summary>BuyPass (:447-453): mode 0x22, throttled 1000 ms under key 0x22.</summary>
    public void BuyPass(bool paid, long price) =>
        Throttle.Send(new MapleSurvivalBuyPass(paid, price), MapleSurvivalBuyPass.Mode, 1000, NowMsec(), Send);
    /// <summary>EquipSkin (:432-439): mode 8 with the slot and the skin (0 = take off), not throttled; 500 ms in the global client.</summary>
    public void EquipSkin(int slot, int skin)
    {
        var request = new MapleSurvivalEquipSkin((byte)slot, skin);
        if (Gms2()) Throttle.Send(request, MapleSurvivalEquipSkin.Mode, 500, NowMsec(), Send);
        else Send(request);
    }
    /// <summary>ClaimRewards (:454-460): mode 0x23, not throttled; 1000 ms in the global client.</summary>
    public void ClaimRewards(int free, int paid)
    {
        var request = new MapleSurvivalClaimRewards(free, paid);
        if (Gms2()) Throttle.Send(request, MapleSurvivalClaimRewards.Mode, 1000, NowMsec(), Send);
        else Send(request);
    }
    /// <summary>RequestSeasonRecord (:425-430): mode 5, throttled 1000 ms under key 5. The global client has no such request: its
    /// mode 5 leaves the squad match.</summary>
    public bool RequestSeasonRecord() => !Gms2() && Throttled(MapleSurvivalRequest.SeasonRecord, 1000);
    /// <summary>RequestRefresh (:440-445): mode 0x12, throttled 500 ms under key 0x12.</summary>
    public bool RequestRefresh() => Throttled(MapleSurvivalRequest.Refresh, 500);

    bool Throttled(byte mode, int delayMsec) => Throttle.Send(new MapleSurvivalRequest(mode), mode, delayMsec, NowMsec(), Send);

    // ---- the boxes ----
    /// <summary>ShowMatchBox (:331-357): the matched text (plus the first-match bind note without a character id), type 1, 5 or 15
    /// seconds, no input block, modaless, Enter not answering, no escape, join / cancel.</summary>
    void ShowMatchBox(long charId, bool shortTimer, bool rejoin)
    {
        string text = CommonByKey("s_maple_survival_matching_complete");
        if (charId == 0) text += "\n" + CommonByKey("s_maple_survival_ui_notice_firstmatch_char_bind");
        var box = MessageBoxQueue.CreateWithCallback(text, 1, rejoin ? OnRejoinBox : OnMatchBox);
        box.SetTimer(shortTimer ? ShortSeconds : LongSeconds, 1, Common(CountdownCommon));
        box.NoInputBlock = true;       // FUN_141a02460(1)
        box.Modaless = true;
        box.EnterAllowed = false;      // FUN_141a024a0(0)
        box.NoEscape = true;           // FUN_141a024c0
        box.SetButtonLabels(CommonByKey("s_rank_duel_immediately_join"), CommonByKey("s_word_cancel"), "");
        LastBox = box;
        ShowBox(box);
    }

    /// <summary>OnMatchBox (:359-368; GMS 0x6e2110): join or the countdown run out (the box text says the player enters then) accept,
    /// cancel refuses with reason 0. The global box (0x1405828b0) reads its result only.</summary>
    public bool OnMatchBox(int result, MessageBoxData box)
    {
        if ((!Gms2() && (box?.Timer.Button ?? 0) != 0) || result == 0) AcceptMatch();
        else RefuseMatch(0);
        return true;
    }

    /// <summary>OnRejoinBox (:370-375; GMS 0x6e2140): join pressed (not the countdown) rejoins. In the global client this is the squad's
    /// match box (0x140582a40): join or the countdown accepts for a party member, mode 6 throttled 1000 ms; cancel sends nothing.</summary>
    public bool OnRejoinBox(int result, MessageBoxData box)
    {
        if (Gms2())
        {
            if (result == 0 && InSquad(Party())) Throttled(MapleSurvivalRequest.Gms2SquadAccept, 1000);
            return true;
        }
        if (result == 0 && (box?.Timer.Button ?? 0) == 0) AcceptRejoin();
        return true;
    }

    /// <summary>SetState (:320-328; GMS 0x6e2a90).</summary>
    void SetState(int state)
    {
        State = state;
        StateChanged?.Invoke();
    }

    /// <summary>RefreshSeasonUI (:185-191; GMS 0x6e40de): the pass dialog's season with the pass mode on, else the lobby's.</summary>
    void RefreshSeasonUI()
    {
        if (PassMode()) PassSeasonChanged?.Invoke();
        else LobbySeasonChanged?.Invoke();
    }

    /// <summary>OnPacket (:465-720): every mode the client handles; any other is ignored.</summary>
    public void Apply(SurvivalPacket p)
    {
        switch (p.Mode)
        {
            case SurvivalPacket.MatchStartedMode:
                SetState(1);
                Sound(MatchingSound);
                break;
            case SurvivalPacket.MatchCancelledMode:
            case SurvivalPacket.MatchRefusedMode:
                SetState(0);
                break;
            case SurvivalPacket.MatchedMode:
                SetState(2);
                ShowMatchBox(p.CharacterId, p.Short, false);
                Sound(MatchedSound);
                break;
            case SurvivalPacket.ReinviteMode:
                ShowMatchBox(p.CharacterId, p.Short, true);
                break;
            case SurvivalPacket.ResultMode:
                Result = p;
                ResultReceived?.Invoke();
                break;
            case SurvivalPacket.RewardLevelMode:
                RewardLevel = p.RewardLevel;
                LobbySeasonChanged?.Invoke();
                break;
            case SurvivalPacket.GameStartMode:
                finishList.Clear();
                Storm.OnGameStart();
                GameStarted?.Invoke();
                break;
            case SurvivalPacket.GameFinishMode:
            {
                finishList.AddRange(p.Finished);
                if (p.End) SetState(0);
                GameFinished?.Invoke(finishList.Contains(LocalCharacterId()));
                break;
            }
            case SurvivalPacket.ProgressMode:
                Exp = p.Exp;
                Level = p.Level;
                RewardLevel = p.RewardLevel;
                LobbySeasonChanged?.Invoke();
                break;
            case SurvivalPacket.SeasonMode:
                if (p.Season is { Active: 1 } s)
                {
                    SeasonId = s.Id;
                    SeasonValue = s.Value;
                    Season = s;
                }
                RefreshSeasonUI();
                break;
            case SurvivalPacket.UpdateStatsMode:
                RecordAccountId = p.AccountId;
                RecordValue = p.Unknown;
                GoldPass = p.GoldPass;
                Exp = p.Exp;
                Level = p.Level;
                SilverClaimed = p.SilverClaimed;
                GoldClaimed = p.GoldClaimed;
                RecordExpGained = p.ExpGained;
                RecordChanged?.Invoke();
                break;
            case SurvivalPacket.SeasonRecordMode:
                SystemLine(CommonByKey("s_maple_survival_ui_refresh_season_record"));
                RefreshSeasonUI();
                break;
            case SurvivalPacket.KillFeedMode:
                killFeed.Add(p.Kill);
                if (killFeed.Count > KillFeedMax) killFeed.RemoveAt(0);
                Killed?.Invoke(p.Kill);
                break;
            case SurvivalPacket.OwnKillsMode:
                OwnKills = p.OwnKills;
                OwnKillsChanged?.Invoke();
                break;
            case SurvivalPacket.AliveCountsMode:
                Alive = p.Alive;
                Participants = p.Participants;
                AliveFlag = p.AliveFlag;
                AliveCountsChanged?.Invoke(p.AliveFlag);
                break;
            case SurvivalPacket.InStormMode:
            {
                if (OwnStateId() is not int st || StormQuietState(st)) break;
                SystemLine(CommonByKey("s_maple_survival_in_storm"));
                Sound(StormSound);
                break;
            }
            case SurvivalPacket.LoadMedalsMode:
                for (int i = 0; i < p.Medals.Count && i < SkinSlots.Length; i++)
                {
                    SkinSlots[i].Equipped = p.Medals[i].EquippedId;
                    SkinSlots[i].Skins.Clear();
                    SkinSlots[i].Skins.AddRange(p.Medals[i].Medals);
                }
                SkinsChanged?.Invoke();
                break;
            case SurvivalPacket.MedalAddedMode:
                if (p.Slot > SurvivalPacket.MaxMedalSlot) break;
                SkinSlots[p.Slot].Skins.Add(new SurvivalMedal(p.MedalId, p.Expiry));
                SkinsChanged?.Invoke();
                break;
            case SurvivalPacket.MedalEquippedMode:
                if (p.Slot > SurvivalPacket.MaxMedalSlot) break;
                SkinSlots[p.Slot].Equipped = p.MedalId;
                SkinsChanged?.Invoke();
                break;
            case SurvivalPacket.MedalLearnedMode:
                if (p.Slot > SurvivalPacket.MaxMedalSlot) break;
                SystemLine(CommonByKey("s_maple_survival_learn_skin"));
                break;
            case SurvivalPacket.PassGainMode:
            {
                PassGain = p.PassGain;
                if (p.PassGain.Count < 4) break;
                if (p.PassGain[0] <= p.PassGain[1]) SystemLine(CommonByKey("s_maple_survival_pass_gain_normal"));
                if (p.PassGain[3] >= p.PassGain[2]) SystemLine(CommonByKey("s_maple_survival_pass_gain_paid"));
                break;
            }
            case SurvivalPacket.NameSymbolMode:
                SetSymbol(p.ObjectId, (ushort)p.Symbol);
                break;
        }
    }
}

using System;
using System.Collections.Generic;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Quest;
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
    public int RewardLevel { get => rewardLevel ?? Unset; private set => rewardLevel = value; }
    /// <summary>What the levels taken read before the server names them: the global client's constructor starts them at 1, the Korean
    /// one at 0.</summary>
    int Unset => Gms2() ? 1 : 0;
    int? rewardLevel, silverClaimed, goldClaimed;
    /// <summary>m_1c, m_1e, m_20 and the record's first i64, i32 and last i64 (mode 0x17).</summary>
    public bool GoldPass { get; private set; }
    public int SilverClaimed { get => silverClaimed ?? Unset; private set => silverClaimed = value; }
    public int GoldClaimed { get => goldClaimed ?? Unset; private set => goldClaimed = value; }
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
    /// <summary>The session speaks the global client's protocol: the global version's own rules hold (its maplesurvival.cpp).</summary>
    public Func<bool> Gms2 = () => false;
    /// <summary>The own field is a Mushking Royale field (map types 15 and 16).</summary>
    public Func<bool> OnSurvivalField = () => false;
    /// <summary>The events ShutdownMapleSurvival and ShutdownMapleSurvivalSquad run.</summary>
    public Func<bool> SoloShutdown = () => false, SquadShutdown = () => false;
    /// <summary>The table has a period running now (<see cref="MapleSurvivalTable.IsOpen"/>).</summary>
    public Func<bool> TableOpen = () => true;
    /// <summary>A medal's name.</summary>
    public Func<int, string> SkinName = _ => "";
    /// <summary>The skin table has a medal of the slot (CSurvivalTable::GetSkin(slot, id)).</summary>
    public Func<int, int, bool> SkinKnown = (_, _) => true;
    /// <summary>A line in the chat log with its kind.</summary>
    public Action<string, int> ChatLine = (_, _) => { };
    /// <summary>UIRewardNotify's icon notice (FUN_141ac1580) with the medal's main image and a text.</summary>
    public Action<int, string> MedalNotice = (_, _) => { };
    bool seasonSeen, seasonActive;
    /// <summary>
    /// The mode is open. The global client asks its table alone (CSurvivalTable::IsOpen), whose only period ended in 2018, so every
    /// server that runs the mode would be refused. Chosen here: a season the server has sent as running also opens it, and without any
    /// season message (a server without the mode) nothing is refused, as before.
    /// </summary>
    public bool IsOpen => !seasonSeen || seasonActive || TableOpen();
    /// <summary>The mode's lobby field (global IsInLobbyField).</summary>
    public const int LobbyField = 2000499;
    /// <summary>OnFadeInComplete (global @0x140697e90): in the lobby field, while the table has a period running, the pass window opens.
    /// The table alone decides, as there: the season choice of <see cref="IsOpen"/> only keeps requests from being refused.</summary>
    public bool OpensPassAt(int? fieldId) => Gms2() && fieldId == LobbyField && TableOpen();
    /// <summary>The menu's line while the mode is not open: its next open time, the start's and the end's date and time, or that none
    /// is known.</summary>
    public static string ClosedText(MapleSurvivalTable.OpenTime? next, Func<string, string> common) =>
        next is not { Start: var s, End: var e } ? common("s_maple_survival_game_menu_no_next_period") ?? ""
        : ClientFormat.Format(common("s_maple_survival_game_menu_next_period") ?? "",
            s.Year, s.Month, s.Day, s.Hour, s.Minute, s.Second, e.Year, e.Month, e.Day, e.Hour, e.Minute, e.Second);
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
    /// <summary>ObserveWinner (global @0x140583050, mode 0x14 with its flag set): the camera goes to the winner the player is or watches.
    /// It comes before <see cref="GameFinished"/>.</summary>
    public event Action WinnerObserved;

    /// <summary>ObserveWinner's pick: the living player is the target, a watching player's target is the one watched; 0 when that
    /// character is not among the winners.</summary>
    public long WinnerToObserve(bool dead, long? observed)
    {
        long target = observed ?? (dead ? 0 : LocalCharacterId());
        return target != 0 && finishList.Contains(target) ? target : 0;
    }

    /// <summary>UsePassItem (global @0x140583150, after mode 0x1a): the item in the pass window's slot is used.</summary>
    public event Action PassItemDue;
    /// <summary>The uid of the item in that slot, 0 for an empty one; known once the pass window was opened, as in the original, which
    /// reads it from the window's settings file.</summary>
    public long PassItemUid;
    /// <summary>KillLog_OnKill (mode 0x19).</summary>
    public event Action<SurvivalKill> Killed;
    /// <summary>KillLog_OnAlive (mode 0x1a).</summary>
    public event Action OwnKillsChanged;
    /// <summary>KillLog_OnCounts (mode 0x1b).</summary>
    public event Action<bool> AliveCountsChanged;
    /// <summary>RefreshSkins (GMS 0x6e2810: Pass_OnSkins, Skin_OnSkins).</summary>
    public event Action SkinsChanged;

    /// <summary>The sounds (maplesurvival.cpp:472, :492, :601). The global client plays <see cref="MatchBoxSound"/> with every match box
    /// instead of the matched sound.</summary>
    public const string MatchingSound = "guildBattle_Apply", MatchedSound = "guildBattle_MatchingSuccess", StormSound = "System_LazySpore_01",
        MatchBoxSound = "System_Matching_Popup_01";
    /// <summary>The label of the global client's new season record box: s_word_ok (its id 0x488, this table's 0x475).</summary>
    public const int RefreshLabelCommon = 0x475;
    /// <summary>The chat line of the royale experience a record brings, and its kind (global FUN_141361210).</summary>
    public const string ExpGainedKey = "s_msg_take_survival_level_exp";
    public const int ExpGainedKind = 8;
    /// <summary>The matched box's countdown text (common 0x2b8) and seconds (short timer 5, else 15).</summary>
    public const int CountdownCommon = 0x2b8, ShortSeconds = 5, LongSeconds = 0xf;
    /// <summary>The PC states mode 0x1d says nothing in (GMS 0x6e4469).</summary>
    public static bool StormQuietState(int state) => state is 0x3f or 0xc or 0x42;

    /// <summary>The last match or rejoin box shown (tests, the HUD).</summary>
    public MessageBoxData LastBox { get; private set; }

    // ---- requests (op MapleSurvival, u8 mode first) ----
    /// <summary>
    /// RequestMatch, false when refused (the window then says so). Korean version (maplesurvival.cpp:382-390): while matched the rejoin
    /// line, else mode 0. Global (@0x140581b60): refused while an event shuts the mode down, while it is not open, on a survival field
    /// and in a party; while matched the match box again, with the rejoin text and the short timer; nothing while queued; else mode 0
    /// throttled 1000 ms.
    /// </summary>
    public bool RequestMatch()
    {
        if (!Gms2())
        {
            if (State == 2) { SystemLine(CommonByKey("s_maple_survival_matching_rejoin")); return true; }
            Send(new MapleSurvivalRequest(MapleSurvivalRequest.Match));
            return true;
        }
        if (SoloShutdown() || !IsOpen || OnSurvivalField() || Party().InParty) return false;
        if (State == 2) { ShowMatchBox(CommonByKey("s_maple_survival_matching_rejoin"), true, false); return true; }
        if (State != 0) return false;
        Throttled(MapleSurvivalRequest.Match, 1000);
        return true;
    }
    /// <summary>AcceptMatch. Global (@0x140581de0): a party member is told the solo queue takes none, and only a matched player accepts.</summary>
    public bool AcceptMatch()
    {
        if (Gms2())
        {
            if (Party().InParty) { SystemNotice(CommonByKey("s_maple_survival_error_solo_join_have_no_party"), 1); return false; }
            if (State != 2) return false;
        }
        Send(new MapleSurvivalRequest(MapleSurvivalRequest.Accept));
        return true;
    }
    /// <summary>CancelMatch. Global (@0x140581d40): only while queued.</summary>
    public void CancelMatch()
    {
        if (Gms2() && State != 1) return;
        Send(new MapleSurvivalRequest(MapleSurvivalRequest.Cancel));
    }
    /// <summary>RefuseMatch. Global (@0x140581ee0): only while matched.</summary>
    public void RefuseMatch(byte reason)
    {
        if (Gms2() && State != 2) return;
        Send(new MapleSurvivalRefuse(reason));
    }
    /// <summary>The second box's answer, 6. Global AcceptSquadMatch (@0x140582380): only in a party.</summary>
    public void AcceptRejoin()
    {
        if (Gms2() && !Party().InParty) return;
        Send(new MapleSurvivalRequest(MapleSurvivalRequest.Rejoin));
    }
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
    /// <summary>The global client's refusal (RequestSquadMatch @0x140581fb0), in its order: not the chief, too many members, an event shuts the squads
    /// down or the mode is not open, a survival field. It does not refuse a registered squad.</summary>
    string GlobalSquadRefusal(SquadParty p) =>
        p.InParty && !p.IsLeader ? "s_maple_survival_error_squad_register_only_party_chief"
        : p.Members >= SquadOverCount ? "s_maple_survival_error_squad_register_over_count"
        : SquadShutdown() || !IsOpen ? "s_maple_survival_ui_cant_now"
        : OnSurvivalField() ? "s_maple_survival_error_not_here" : null;
    /// <summary>RequestSquadMatch (:405-424): a refusal line, else mode 4 throttled 1000 ms under key 4. False when refused.</summary>
    public bool RequestSquadMatch()
    {
        string error = Gms2() ? GlobalSquadRefusal(Party()) : SquadRefusal(Party());
        if (error != null) { SystemNotice(CommonByKey(error), 1); return false; }
        Throttled(MapleSurvivalRequest.SquadMatch, 1000);
        return true;
    }
    /// <summary>
    /// The squad mode's unregister. Global CancelSquadMatch (@0x1405822c0): nothing from a party member who is not the chief, else its
    /// own request 5 throttled 1000 ms under key 5. The Korean version sends the solo cancel in both modes, at once.
    /// </summary>
    public bool CancelSquadMatch()
    {
        if (!Gms2()) { Send(new MapleSurvivalSquadCancel()); return true; }
        if (Party() is { InParty: true, IsLeader: false }) return false;
        Throttle.Send(new MapleSurvivalSquadCancel(), MapleSurvivalSquadCancel.GlobalMode, 1000, NowMsec(), Send);
        return true;
    }
    /// <summary>The pass window's buy box: the season's price (<see cref="MapleSurvivalBuyPass.PassBox"/>), throttled as BuyPass.</summary>
    public void BuySeasonPass(long price) =>
        Throttle.Send(new MapleSurvivalBuyPass(true, price) { PassBox = true }, MapleSurvivalBuyPass.Mode, 1000, NowMsec(), Send);
    /// <summary>BuyPass (:447-453): mode 0x22, throttled 1000 ms under key 0x22.</summary>
    public void BuyPass(bool paid, long price) =>
        Throttle.Send(new MapleSurvivalBuyPass(paid, price), MapleSurvivalBuyPass.Mode, 1000, NowMsec(), Send);
    /// <summary>EquipSkin (:432-439): mode 8 with the slot and the skin (0 = take off); the global client throttles it 500 ms.</summary>
    public void EquipSkin(int slot, int skin) => GlobalThrottled(new MapleSurvivalEquipSkin((byte)slot, skin), 8, 500);
    /// <summary>ClaimRewards (:454-460): mode 0x23; the global client throttles it 1000 ms.</summary>
    public void ClaimRewards(int free, int paid) => GlobalThrottled(new MapleSurvivalClaimRewards(free, paid), 0x23, 1000);
    void GlobalThrottled(IOutPacket p, byte mode, int delayMsec)
    {
        if (Gms2()) Throttle.Send(p, mode, delayMsec, NowMsec(), Send);
        else Send(p);
    }
    /// <summary>RequestSeasonRecord (:425-430): mode 5, throttled 1000 ms under key 5.</summary>
    public bool RequestSeasonRecord() => Throttled(MapleSurvivalRequest.SeasonRecord, 1000);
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
        ShowMatchBox(text, shortTimer, rejoin);
    }

    void ShowMatchBox(string text, bool shortTimer, bool rejoin)
    {
        var box = MessageBoxQueue.CreateWithCallback(text, 1, rejoin ? OnRejoinBox : OnMatchBox);
        box.SetTimer(shortTimer ? ShortSeconds : LongSeconds, 1, Common(CountdownCommon));
        box.NoInputBlock = true;       // FUN_141a02460(1)
        box.Modaless = true;
        box.EnterAllowed = false;      // FUN_141a024a0(0)
        box.NoEscape = true;           // FUN_141a024c0
        box.SetButtonLabels(CommonByKey("s_rank_duel_immediately_join"), CommonByKey("s_word_cancel"), "");
        LastBox = box;
        ShowBox(box);
        if (Gms2()) Sound(MatchBoxSound);
    }

    /// <summary>OnMatchBox (:359-368; GMS @0x1405828b0): join accepts, cancel refuses with reason 0. The countdown's end accepts here
    /// on purpose: the global handler has no timer test and gets the end as button 1, as Escape, so it refuses, although
    /// the box text says that the player enters by itself then.</summary>
    public bool OnMatchBox(int result, MessageBoxData box)
    {
        if ((box?.Timer.Button ?? 0) != 0 || result == 0) AcceptMatch();
        else RefuseMatch(0);
        return true;
    }

    /// <summary>OnRejoinBox (:370-375; GMS @0x140582a40): join pressed (not the countdown) rejoins. In the global client this is the
    /// squad's match box; its countdown's end joins here on purpose, as <see cref="OnMatchBox"/>'s (the global handler sends
    /// nothing then).</summary>
    public bool OnRejoinBox(int result, MessageBoxData box)
    {
        bool countdown = (box?.Timer.Button ?? 0) != 0;
        if (countdown ? Gms2() : result == 0) AcceptRejoin();
        return true;
    }

    /// <summary>SetState (:320-328; GMS 0x6e2a90). The global client forgets the last game's winners when it goes idle.</summary>
    void SetState(int state)
    {
        State = state;
        if (state == 0 && Gms2()) finishList.Clear();
        StateChanged?.Invoke();
    }

    /// <summary>RefreshSeasonUI (:185-191; GMS 0x6e40de): the pass dialog's season with the pass mode on, else the lobby's.</summary>
    void RefreshSeasonUI()
    {
        if (PassMode()) PassSeasonChanged?.Invoke();
        else LobbySeasonChanged?.Invoke();
    }

    void PassGainLine(string key, int from, int to)
    {
        string text = ClientFormat.Format(CommonByKey(key) ?? "", from, to);
        if (Gms2()) SystemNotice(text, 3); else SystemLine(text);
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
                if (!Gms2()) Sound(MatchedSound);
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
                bool gms2 = Gms2();
                if (gms2) finishList.Clear();        // the global client keeps the last list only
                else if (p.End) SetState(0);
                finishList.AddRange(p.Finished);
                if (gms2 && p.End) WinnerObserved?.Invoke();    // there the flag watches the winner; the state stays as it is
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
                seasonSeen = true;
                seasonActive = p.Season is { Active: 1 };
                if (p.Season is { Active: 1 } s)
                {
                    SeasonId = s.Id;
                    SeasonValue = s.Value;
                    Season = s;
                }
                if (seasonActive || !Gms2()) RefreshSeasonUI();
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
                if (Gms2() && p.ExpGained != 0)
                    ChatLine(ClientFormat.Format(CommonByKey(ExpGainedKey) ?? "", AchieveTexts.Group(p.ExpGained)), ExpGainedKind);
                break;
            case SurvivalPacket.SeasonRecordMode:
                if (Gms2())
                {
                    var box = MessageBoxQueue.Create(0, CommonByKey("s_maple_survival_ui_refresh_season_record"), null, "");
                    box.SetButtonPreset(3);
                    box.EnterAllowed = true;
                    box.SetButtonLabels(Common(RefreshLabelCommon), "", "");
                    LastBox = box;
                    ShowBox(box);
                }
                else SystemLine(CommonByKey("s_maple_survival_ui_refresh_season_record"));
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
                if (Gms2()) PassItemDue?.Invoke();
                break;
            case SurvivalPacket.AliveCountsMode:
                Alive = p.Alive;
                Participants = p.Participants;
                AliveFlag = p.AliveFlag;
                if (p.AliveFlag && Gms2()) OwnKills = 0;     // the flag starts a new count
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
                var owned = SkinSlots[p.Slot].Skins;
                int have = Gms2() ? owned.FindIndex(x => x.Id == p.MedalId) : -1;    // the global client renews a medal it has
                if (have >= 0) owned[have] = new SurvivalMedal(p.MedalId, p.Expiry);
                else owned.Add(new SurvivalMedal(p.MedalId, p.Expiry));
                SkinsChanged?.Invoke();
                break;
            case SurvivalPacket.MedalEquippedMode:
                if (p.Slot > SurvivalPacket.MaxMedalSlot) break;
                SkinSlots[p.Slot].Equipped = p.MedalId;
                SkinsChanged?.Invoke();
                break;
            case SurvivalPacket.MedalLearnedMode:
                if (p.Slot > SurvivalPacket.MaxMedalSlot || Gms2() && !SkinKnown(p.Slot, p.MedalId)) break;
                // the global client shows the reward notice with the medal's image; the Korean version's line keeps its {0}, filled here
                string learned = ClientFormat.Format(CommonByKey("s_maple_survival_learn_skin") ?? "", SkinName(p.MedalId));
                if (Gms2()) MedalNotice(p.MedalId, learned); else SystemLine(learned);
                break;
            case SurvivalPacket.PassGainMode:
            {
                PassGain = p.PassGain;
                if (p.PassGain.Count < 4) break;
                // the lines name the levels ({0} - {1}): the Korean version's code leaves the marks in, the global one fills them, kind 3
                if (p.PassGain[0] <= p.PassGain[1]) PassGainLine("s_maple_survival_pass_gain_normal", p.PassGain[0], p.PassGain[1]);
                if (p.PassGain[3] >= p.PassGain[2]) PassGainLine("s_maple_survival_pass_gain_paid", p.PassGain[2], p.PassGain[3]);
                break;
            }
            case SurvivalPacket.NameSymbolMode:
                SetSymbol(p.ObjectId, (ushort)p.Symbol);
                break;
        }
    }
}

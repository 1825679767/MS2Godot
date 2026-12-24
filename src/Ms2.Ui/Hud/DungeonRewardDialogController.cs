using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Quest;
using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>
/// The C++ side of the dungeon result window, UIDungeonRewardDialog (client/ms2/uidungeonrewarddialog.cpp, 0x140e20ae0-0x140e26800; UI id
/// 0x4ef9, type name "DungeonRewardDialog") for its movie uidungeonrewarddialog. The inbound DungeonReward packet (0x1B, <see cref="DungeonRewardPacket"/>)
/// reaches OnPacket (@0x140e22130, :386): an open window is closed and its state reset, then mode 0 (the result, OnRewardPacket @0x140e22210),
/// 1 (a round, OnRoundPacket @0x140e225a0) and 3 (the minigame end, FUN_140e226b0) open the window, mode 2 (FUN_140e22650) only stores the rewards.
/// OnLoadComplete (@0x140e21090, :104) binds the close and the party leave buttons, fills the avatar's name and job, the meso and exp texts,
/// the reward items bag and, by the packet's kind, the clear time, the guild reward and the title (FUN_140e22d70); after 500 ms the bonus
/// effects start and 1000 ms later the totals include the bonus reward (vfunc_72 @0x140e21bd0, <see cref="Tick"/>).
/// With a stage whose missions have a maximum score (the local character's RoomStageDungeonCli, <see cref="GetStage"/>) the rank part is shown:
/// the gauge, the rank and the mission labels (FUN_140e24060 @0x140e24060, CreateMissionLabels @0x140e25dc0) and the three clips sit at the places of FUN_140e24c50(true).
/// The character: CreateAvatar (@0x140e25420) makes a copy of the local player (UIAvatarPC(local PC, false)) and LoadRenderTarget
/// (@0x140e25540) has m_rewardAvatar load its "avatar" render target; the host draws it (<see cref="Avatar"/>, <see cref="AvatarReady"/>).
/// The win pose of vfunc_25 (@0x140e21dc0, UIAvatarPC::FUN_1418bc790(14, 85): the waiting-select state, uiavatarbase.cpp:1354) is played by the
/// host through <see cref="PlayWinPose"/>.
/// </summary>
public sealed class DungeonRewardDialogController : UiController
{
    public const int UiId = 0x4ef9;
    /// <summary>s_winSound (DAT_143ac5988, uidungeonrewarddialog.cpp:47): the system sound a won result plays.</summary>
    public const string WinSound = "BattleField_Win";
    /// <summary>The reward items bag's id (m_268, the constructor @0x140e20ae0) and its slots' icon type and flags (CreateItemSlotBag 0x415, 0x800).</summary>
    public const string BagId = "DungeonReward_gainItems";
    public const int IconType = 0x415, SlotFlags = 0x800;
    /// <summary>vfunc_72: the first timer's 500 ms (FUN_140e22d70) and the second's 1000 ms (the delay constant).</summary>
    public const int BonusDelayMs = 500, TotalsDelayMs = 1000;
    /// <summary>The massive event panel type vfunc_72 sets when the first timer runs out (FUN_1419f6a70(3, L"", 1000), :349-351).</summary>
    public const int BonusPanel = 3;
    /// <summary>The reward keys of the guild reward (FUN_140e22d70): the guild fund and the guild exp.</summary>
    public const byte GuildFundKey = 4, GuildExpKey = 5;
    /// <summary>The group type of a guild raid (GroupType 6): its room shows the guild reward.</summary>
    public const int GuildRaidGroup = 6;

    public override string Movie => "uidungeonrewarddialog";
    public override int LoadLayer => CommonDepth.CinematicDialog;   // m_2c = 0x1b (uidungeonrewarddialog.cpp:294)
    protected override string EntityMethod => "alignment";
    /// <summary>The session's server speaks the global client's protocol.</summary>
    public bool IsGms2;
    /// <summary>The global client's window has flag 1 (its constructor @0x14077db40), so Escape leaves it open; the Korean one has none.</summary>
    public override bool NotClosable => IsGms2;
    /// <summary>
    /// The round boxes (dungeon_reward_numLeft, numCenter, numRight) draw their digits with the image font massive_common_fontimage,
    /// which only uimassiveevent defines; uidungeonrewarddialog does not import it. The client finds it by name because the massive
    /// event pane (0x4e4c, loaded with the game scene, uiservice.cpp:813) is in the same root movie.
    /// </summary>
    public override IEnumerable<string> Libraries => new[] { "uimassiveevent" };
    /// <summary>GetTypeName (@0x140e21000, :303).</summary>
    public override string TypeName => "DungeonRewardDialog";

    /// <summary>The tables before the movie loads (OnPacket runs before the window opens and needs the room table); after it the model's.</summary>
    public GameTables PreloadTables { get; set; }
    GameTables Tables => Host != null ? Model.Tables : PreloadTables ?? GameTables.Empty;

    /// <summary>The client's sends: DungeonReward 6 (SendDungeonReward) and Party mode 3 (SendPartyMode3).</summary>
    public Action<IOutPacket> Send = _ => { };
    /// <summary>GetTickCountMs2, for the two timers.</summary>
    public Func<long> NowMs = () => Environment.TickCount64;
    /// <summary>The weekly reward counts (GetWeeklyRewardCountText @0x140e14d70).</summary>
    public DungeonRecordBook Records = new();
    /// <summary>The local player exists (WorldService::GetLocalPlayer): CreateAvatar and SetCharacterInfo do nothing without it.</summary>
    public Func<bool> HasLocalPlayer = () => true;
    /// <summary>GetMyCharacter()->GetStage() (CMyCharacter::GetStage): the stage the dungeon packets keep, null without one.</summary>
    public Func<RoomStageDungeonCli> GetStage = () => null;
    /// <summary>UIAvatarPC::FUN_1418bce80 (uiavatarbase.cpp:1509): the avatar's PCBase::FUN_14166ed70 with the emotion's row.</summary>
    public Action<Ms2.Ui.Skills.SkillData> PlayEmotion = _ => { };
    /// <summary>GetRandomRange(n, 0): a draw in 0 to n - 1.</summary>
    public Func<int, int> RandomRange = n => Random.Shared.Next(n);
    /// <summary>PlaySystemSound(key, ""): the sound of a won result (OnRewardPacket, uidungeonrewarddialog.cpp:577).</summary>
    public Action<string> SystemSound = _ => { };
    /// <summary>FindMassiveEvent(0x4e4c): the massive event pane, null without one.</summary>
    public Func<MassiveEventController> MassiveEvent = () => null;
    /// <summary>CQuestManager::MarkField180 (@0x1416d0740), the last call of vfunc_67 (<see cref="Ms2.Quest.DungeonClearMark.Mark"/>).</summary>
    public Action MarkDungeonClear = () => { };

    /// <summary>m_avatar (CreateAvatar, dropped by ResetState): the avatar's turn and zoom for the host's view; null while none is made.
    /// The dialog has no vfunc_28 of its own, so the movie's OnAvatar mouse calls do not reach it (no turn, no zoom).</summary>
    public AvatarControl Avatar { get; private set; }
    /// <summary>UIAvatarPC::IsLoaded: the host's view of the avatar is up.</summary>
    public bool AvatarLoaded { get; private set; }

    // ---- the state ResetState (@0x140e25610) clears ----

    /// <summary>m_type: 0 nothing, 1 the result, 2 a round, 3 the minigame start, 4 the minigame end.</summary>
    public int Type { get; private set; }
    /// <summary>m_win (true after a reset), m_party, m_room (null after a reset), m_278 the clear seconds, m_294 the best and m_298 the run score.</summary>
    public bool Win { get; private set; } = true;
    public bool Party { get; private set; }
    public DungeonRoomData Room { get; private set; }
    public int Seconds { get; private set; }
    public int BestScore { get; private set; }
    public int RunScore { get; private set; }
    public int Round { get; private set; }
    public int Stage { get; private set; }
    /// <summary>m_1e8 and m_228: the main and the bonus rewards.</summary>
    public DungeonRewardInfo Main { get; private set; } = new();
    public DungeonRewardInfo Bonus { get; private set; } = new();
    /// <summary>m_tip: the lines of the bonus detail's tooltip.</summary>
    public string Tip { get; private set; } = "";

    DungeonRewardPacket last;
    object rewardInfo, titleClip, closeButton, leaveButton;
    object rankInfo;                      // m_1a0: the rank clip's m_rankInfo
    readonly List<object> labels = new(); // m_labels: the mission label clips, kept until the window unloads (vfunc_26)
    long timer1 = -1, timer2 = -1;       // m_timer1 and m_timer2 (a stop time, -1 = not running)
    /// <summary>m_restore: OnLoadComplete hid the massive event pane, the close shows it again.</summary>
    public bool RestoreMassiveEvent { get; private set; }
    readonly List<string> bagSlots = new();

    /// <summary>ResetState (@0x140e25610): the packet's state back to its start values.</summary>
    public void ResetState()
    {
        Type = 0; Win = true; Party = false; Room = null; Seconds = 0; BestScore = 0; RunScore = 0; Round = 0; Stage = 0;
        Main = new(); Bonus = new(); Tip = ""; last = null;
        DropAvatar();
        rewardInfo = rankInfo = titleClip = closeButton = leaveButton = null; labels.Clear();
        timer1 = timer2 = -1;
        RestoreMassiveEvent = false;
    }

    /// <summary>
    /// OnPacket's switch (@0x140e22130, :388) after the open window was closed and the state reset (the caller does both): the stored
    /// state of the mode. Returns whether the client opens the window (FUN_141924680) after it: modes 0, 1 and 3; mode 2 only stores;
    /// a mode the switch does not know does nothing.
    /// </summary>
    public bool OnPacket(DungeonRewardPacket p)
    {
        last = p;
        switch (p.Mode)
        {
            case 0:         // OnRewardPacket (:557)
                Type = 1; Tip = "";
                Win = p.Win;
                Room = Tables.DungeonRooms.GetRoom((uint)p.RoomId);
                Party = p.Party;
                Seconds = p.Seconds; BestScore = p.BestScore; RunScore = p.RunScore;
                Main = p.Main; Bonus = p.Bonus;
                BuildTip(p);
                if (Win && !IsGms2) SystemSound(WinSound);      // :577, before the window opens; the global client (@0x14077f200) has no sound here
                return true;
            case 1:         // OnRoundPacket (:393)
                Type = 2; Round = p.Round; Stage = p.Stage; Main = p.Main;
                return true;
            case 2:         // FUN_140e22650 (:401)
                Type = 3; Main = p.Main;
                return false;
            case 3:         // FUN_140e226b0 (:405)
                Type = 4; Win = p.Win; Main = p.Main;
                return true;
            default:
                return false;
        }
    }

    /// <summary>OnRewardPacket's loop (:568): the line of each of the ten flags that is set, joined with a newline.</summary>
    void BuildTip(DungeonRewardPacket p)
    {
        for (int i = 0; i < 10; i++)
        {
            if (!p.IsBitSet(i)) continue;
            string text = TipLine(i);
            if (text.Length == 0) continue;
            if (Tip.Length > 0) Tip += "\n";
            Tip += text;
        }
    }

    /// <summary>FUN_140e25840 (@0x140e25840, :704): the tip line of a flag. 0 and a flag of 1 without the room give "".</summary>
    public string TipLine(int kind)
    {
        string C(string key) => Tables.Common(key) ?? "";
        switch (kind)
        {
            case 0: return "";
            case 1:
                if (Room == null) return C("s_dungeon_reward_bonus_event");   // the client falls through into case 2
                return ClientFormat.Format(C("s_dungeon_reward_dungeon_reward_count"),
                    Records.WeeklyRewardCountText(Room.RewardRoomId, C("s_dungeonRoom_event_reward_count")));
            case 2: return C("s_dungeon_reward_bonus_event");
            case 3: return C("s_dungeon_reward_mission_rank");
            case 4: return C("s_dungeon_reward_dungeon_helper");
            case 5: return C("s_dungeon_reward_dungeon_helper_event");
            case 6: return C("s_dungeon_reward_mentor");
            case 7: return C("s_dungeon_reward_mentee");
            case 8: return C("s_dungeon_reward_mentee_party_gift");
            case 9: return C("s_dungeon_reward_united_weekly");
            default: return "";          // the client asserts and gives ""
        }
    }

    /// <summary>
    /// OnLoadComplete (@0x140e21090, :104): UIDialog's; the reward clip m_rewardAni's m_rewardInfo and the rank clip's m_rankInfo; the close
    /// and party leave buttons of m_buttonArea (the client throws a SwfLoad error for a missing one), the close label "leave" for a room that
    /// leaves after the reward, the party leave button hidden; the title; the timers reset; the character's name and job
    /// (SetCharacterInfo), the texts and the bag (FUN_140e22820) and the kind's own layout; last the mission rank part of a stage with a
    /// maximum score (:317-333: FUN_140e24060 then FUN_140e24c50(true), else FUN_140e24c50(false)).
    /// </summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        var reward = Host.Child("m_rewardAni");
        rewardInfo = reward == null ? null : Host.Child("m_rewardInfo", reward);
        var rankClip = Host.Child("m_rankAni");
        rankInfo = rankClip == null ? null : Host.Child("m_rankInfo", rankClip);
        var buttons = Host.Child("m_buttonArea");
        if (buttons != null)
        {
            closeButton = Host.Child("m_closeButton", buttons);
            leaveButton = Host.Child("m_partyLeaveButton", buttons);
            if (closeButton == null || leaveButton == null) { Host.RT.NoteMissing("dungeon reward: m_closeButton or m_partyLeaveButton"); return; }
            Bind(closeButton, OnCloseButton);
            if (Room != null && Room.IsLeaveAfterCloseReward) Host.Set(closeButton, "label", "$s_dungeonReward_leave");   // FUN_1422cdfb0
            Bind(leaveButton, OnPartyLeaveButton);
            Host.SetVisible(leaveButton, false);
        }
        titleClip = Host.Child("m_title");
        timer1 = timer2 = -1;
        CreateAvatar();
        SetCharacterInfo();
        ShowRewards();
        switch (Type)
        {
            case 1: ShowResult(); break;
            case 2: UpdateMinigameStage(); break;
            case 3: case 4: SetFrame(rewardInfo, "_minigame"); break;          // ShowMinigame @0x140e25050, FUN_140e250e0 @0x140e250e0
        }
        var stage = GetStage();
        if (stage != null && stage.MaxScore > 0) { ShowMissionRank(stage); PlaceClips(true); }
        else PlaceClips(false);
        // :334-335: the massive event pane showing its stage (m_bStage) is hidden while the window is open
        var pane = MassiveEvent();
        if (pane != null && pane.StageShown) { pane.SetShown(false); RestoreMassiveEvent = true; }
        LoadRenderTarget();      // vfunc_17 (@0x140e220f0): the window shown loads the render target
    }

    /// <summary>CreateAvatar (@0x140e25420, :523): nothing without the local player; else the avatar, not loaded yet. The client's
    /// UIAvatarPC(local PC, false) is the host's copy of the player in its look (ClonePC FUN_1410885b0(1), the gems FUN_141270610).</summary>
    void CreateAvatar()
    {
        if (!HasLocalPlayer()) return;
        Avatar = new AvatarControl(new AvatarRotateLimit(0, 360), 0, 0, AvatarControl.PlayerStartZ);
        AvatarLoaded = false;
    }

    /// <summary>UIAvatarPC::FUN_1418bc790(14, 85) on the avatar (uiavatarbase.cpp:1354): the weapon-stance pose of a win; the host's avatar view plays it.</summary>
    public Action PlayWinPose = () => { };

    /// <summary>
    /// The host's view of the avatar is up: vfunc_o178_1 (@0x140e227e0, the avatar's loaded event: LoadRenderTarget) and vfunc_25
    /// (@0x140e21dc0, :363), which the image loader calls once per render image it makes (gfximageloader.cpp:212): the camera of
    /// ApplyCharCamera with the 300 far zoom (the host view's own), then for the result and the minigame end (types 1 and 4) the
    /// pose: a win the weapon stance (<see cref="PlayWinPose"/>, FUN_1418bc790(14, 85)), a loss one of DungeonRewardFailEmotions at random (none when the list is empty).
    /// </summary>
    public void AvatarReady()
    {
        if (Avatar == null || AvatarLoaded) return;
        AvatarLoaded = true;
        if (Type != 1 && Type != 4) return;
        if (Win) { PlayWinPose(); return; }      // :369-370
        var emotions = Tables.DungeonRewardFailEmotions;
        if (emotions.Count == 0) return;
        int id = emotions[RandomRange(emotions.Count)];
        if (Tables.Skills.GetSkillData((uint)id) is { } row) PlayEmotion(row);   // FUN_14166ed70: an id without a row plays nothing
    }

    /// <summary>LoadRenderTarget (@0x140e25540): m_rewardAvatar.loadRenderTarget("") while it is there.</summary>
    void LoadRenderTarget()
    {
        if (Host?.Entity != null && Host.Child("m_rewardAvatar") is { } avatar) Host.Invoke(avatar, "loadRenderTarget", "");
    }

    /// <summary>UnloadRenderTarget (@0x140e255b0): m_rewardAvatar.unloadRenderTarget() while it is there.</summary>
    void UnloadRenderTarget()
    {
        if (Host?.Entity != null && Host.Child("m_rewardAvatar") is { } avatar) Host.Invoke(avatar, "unloadRenderTarget");
    }

    /// <summary>ResetState's m_avatar = 0 and UnloadRenderTarget (:541).</summary>
    void DropAvatar()
    {
        if (Avatar != null) UnloadRenderTarget();
        Avatar = null;
        AvatarLoaded = false;
    }

    void Bind(object button, Action onClick)
    {
        Func<object[], object> f = _ => { onClick(); return null; };
        Host.Invoke(button, "addEventListener", "buttonClick", f, false, 0, false);
    }

    /// <summary>FUN_140e24c50 (@0x140e24c50, :492) for the case of no rank part: the avatar, the reward and the hidden rank clip at their places; with the rank part shown, the three.</summary>
    void PlaceClips(bool show)
    {
        var avatar = Host.Child("m_rewardAvatar");
        var reward = Host.Child("m_rewardAni");
        var rank = Host.Child("m_rankAni");
        if (avatar == null || reward == null || rank == null) return;
        if (show)
        {
            Host.SetVisible(rank, true);
            SetPos(avatar, 484, 242); SetPos(reward, 896, 242); SetPos(rank, 1516, 242);
        }
        else
        {
            Host.SetVisible(rank, false);
            SetPos(avatar, 714, 242); SetPos(reward, 1126, 242);
        }
    }

    /// <summary>The first label's top and the step between labels (CreateMissionLabels @0x140e25dc0, :738).</summary>
    public const int LabelTop = 0x115, LabelStep = 0x24;
    /// <summary>The gauge's full width in pixels (FUN_140e24060: 294) and the effect's offset from its end.</summary>
    public const int GaugeWidth = 294, EffectBack = 10;
    public const string MissionLabelClass = "UIDungeonRewardDialog_MissionLabel";

    /// <summary>
    /// FUN_140e24060 (@0x140e24060, uidungeonrewarddialog.cpp:424): the stage's rank part. The gauge's mask is cur/max (0..1) of 294 pixels
    /// wide and its effect sits at the mask's end; the rank clips go to the rank's frame label (GetRankName), the S effects the ranks from 4, the SA effect from 3
    /// and the new record effect when the packet's best score is below this run's; the total "cur/max"; one label per mission with its
    /// name and "score/max", labels beyond the missions hidden.
    /// </summary>
    void ShowMissionRank(RoomStageDungeonCli stage)
    {
        if (rankInfo == null) return;
        int cur = stage.Score, max = stage.MaxScore, rank = stage.Rank;
        string rankName = RankName(rank);
        var gauge = Host.Child("m_rankGauge", rankInfo);
        if (gauge != null)
        {
            float ratio = (float)cur / max;
            if (ratio < 0f) ratio = 0f;
            if (ratio > 1f) ratio = 1f;
            int width = (int)(GaugeWidth * ratio);
            var mask = Host.Child("m_mask", gauge);
            if (mask != null) Host.Set(mask, "width", width);
            var eff = Host.Child("m_eff", gauge);
            if (eff != null && mask != null) Host.Set(eff, "x", width + Rt.ToNumber(Host.Get(mask, "x")) - EffectBack);
        }
        var movie = Host.Child("m_rankMovie", rankInfo);
        if (movie != null)
        {
            SetFrame(Host.Child("m_rank", movie), rankName);
            SetFrame(Host.Child("m_rankEffect", movie), rankName);
            var s1 = Host.Child("m_RankSEffect1", movie);
            var s2 = Host.Child("m_RankSEffect2", movie);
            if (s1 != null && s2 != null) { Host.SetVisible(s1, rank >= 4); Host.SetVisible(s2, rank >= 4); }
            var sa = Host.Child("m_rankSAEffect", movie);
            if (sa != null) Host.SetVisible(sa, rank >= 3);
            var record = Host.Child("m_effNewRecord", movie);
            if (record != null) Host.SetVisible(record, BestScore < RunScore);
        }
        SetText(Host.Child("m_missionScoreTotal", rankInfo), cur + "/" + max);
        var entries = stage.Missions;
        CreateMissionLabels(entries.Count);
        for (int i = 0; i < labels.Count; i++)
        {
            var label = labels[i];
            if (label == null) continue;
            if (i >= entries.Count) { Host.SetVisible(label, false); continue; }
            var name = Host.Child("m_missionName", label);
            var score = Host.Child("m_missionScore", label);
            if (name == null || score == null) continue;
            SetText(name, Tables.DungeonMissionName(entries[i].Id));
            SetText(score, entries[i].Score + "/" + entries[i].MaxScore);
        }
    }

    /// <summary>GetRankName (@0x14031c9d0, dungeonroom.cpp:272): the rank clips' frame label, "rank_unknown" below 0, else "rank{n}".</summary>
    public static string RankName(int rank) => rank < 0 ? "rank_unknown" : "rank" + rank.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>CreateMissionLabels (@0x140e25dc0, :738): up to the count, one clip of the label class each at (0, i * 0x24 + 0x115), added to the rank clip.</summary>
    void CreateMissionLabels(int count)
    {
        if (labels.Count > count || rankInfo == null) return;
        for (int i = labels.Count; i < count; i++)
        {
            object clip = null;
            Host.RT.Guard("mission label", () => clip = Host.RT.Construct(Host.RT.GetClass(MissionLabelClass), Array.Empty<object>()));
            if (clip == null) { Host.RT.NoteMissing("dungeon reward: " + MissionLabelClass); return; }
            Host.Invoke(rankInfo, "addChild", clip);
            SetPos(clip, 0, i * LabelStep + LabelTop);
            labels.Add(clip);
        }
    }

    void SetPos(object clip, int x, int y) { Host.Set(clip, "x", x); Host.Set(clip, "y", y); }

    /// <summary>Streamer mode switched: the own name again.</summary>
    public override void OnStreamerModeChanged()
    {
        if (!IsClosed && Host?.Entity != null) SetCharacterInfo();
    }

    /// <summary>SetCharacterInfo (@0x140e25170, :687): m_characterInfo.m_charInfo's m_charName and the job movie's frame "_{sub job}".</summary>
    void SetCharacterInfo()
    {
        if (!HasLocalPlayer()) return;
        var avatar = Host.Child("m_rewardAvatar");
        if (avatar == null) return;
        var info = Host.Child("m_characterInfo", avatar);
        if (info == null) return;
        var charInfo = Host.Child("m_charInfo", info);
        if (charInfo == null) return;
        SetText(Host.Child("m_charName", charInfo), ShownName(Pc.Name, true));
        SetFrame(Host.Child("m_jobMovie", charInfo), "_" + Pc.SubJob.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    /// <summary>
    /// FUN_140e22820 (@0x140e22820, :583): without the reward clip nothing. The meso and exp texts (grouped numbers; the exp in s_format_exp),
    /// the bonus text and detail shown for the result (kind 1), the two effects hidden, and the reward items bag with the main reward's items,
    /// started in the movie by initRewardItemData.
    /// </summary>
    void ShowRewards()
    {
        if (rewardInfo == null) return;
        SetTotals(Main.GetMeso(), Main.GetExp());
        bool normal = Type == 1;
        if (Host.FindNamed("m_bonusText", Node(rewardInfo)) is { } bonus) Host.SetVisible(bonus, normal);
        if (Host.FindNamed("m_bonusDetail", Node(rewardInfo)) is { } detail) Host.SetVisible(detail, normal);
        ShowEffects(false);
        FillBag(Main.Items);
    }

    /// <summary>The meso text FUN_1409404f0 (the grouped number) and the exp text in s_format_exp.</summary>
    void SetTotals(long meso, long exp)
    {
        if (Host.FindNamed("m_mesoText", Node(rewardInfo)) is { } m) SetText(m, NumberText.Group(meso.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        if (Host.FindNamed("m_expText", Node(rewardInfo)) is { } e)
            SetText(e, ClientFormat.Format(Tables.Common("s_format_exp") ?? "", NumberText.Group(exp.ToString(System.Globalization.CultureInfo.InvariantCulture))));
    }

    /// <summary>FUN_140e23e10 (@0x140e23e10): the meso and exp effects play (frame 1) when asked for both and the bonus has the value, else hidden.</summary>
    void ShowEffects(bool both)
    {
        ShowEffect("m_mesoEffect", both && Bonus.GetMeso() > 0);
        ShowEffect("m_expEffect", both && Bonus.GetExp() > 0);
    }

    void ShowEffect(string name, bool show)
    {
        if (Host.FindNamed(name, Node(rewardInfo)) is not { } eff) return;
        Host.SetVisible(eff, show);
        if (show) Host.Invoke(eff, "gotoAndPlay", 1);                           // vfunc_12(1)
    }

    /// <summary>The reward bag of CreateItemSlotBag (the bag's slots), built from the items that exist in the item table (BuildRewardItems @0x140e25c30, :723).</summary>
    void FillBag(IReadOnlyList<DungeonRewardItem> items, IReadOnlyList<DungeonRewardItem> more = null)
    {
        ReleaseBag();
        int i = 0;
        int total = items.Count + (more?.Count ?? 0);
        for (int k = 0; k < total; k++)
        {
            var d = k < items.Count ? items[k] : more[k - items.Count];
            if (Item.Create(Tables.Items, d.ItemId, d.Rank) is not { } item) continue;
            item.SetCountClamped(d.Count);
            string name = BagId + "." + i.ToString(System.Globalization.CultureInfo.InvariantCulture);
            Model.ItemSlots[name] = new ItemInfoSlot(name, item, i, IconType, SlotFlags);
            bagSlots.Add(name);
            i++;
        }
        Host.Invoke(Host.Entity, "initRewardItemData", Host.Obj(("bagId", BagId)));
    }

    void ReleaseBag()
    {
        foreach (var n in bagSlots) Model?.UnregisterItemSlot(n);
        bagSlots.Clear();
    }

    /// <summary>The names of the bag's slots (the movie asks for them by the bag id).</summary>
    public override IEnumerable<string> GetBagSlotBindings(string bag) => bag == BagId ? bagSlots : Array.Empty<string>();

    /// <summary>
    /// FUN_140e22d70 (@0x140e22d70, :610) for the result: the reward clip at "_dungeon", the time movie's text from string 0x97e (minutes,
    /// seconds), the guild reward block shown with the fund and exp of a guild raid's room and hidden for another, the first timer started
    /// when the bonus has rewards, the title and the clear time's name by win or loss, the party leave button shown for a party.
    /// </summary>
    void ShowResult()
    {
        if (rewardInfo == null) return;
        SetFrame(rewardInfo, "_dungeon");
        var time = Host.Child("m_timeMovie", rewardInfo);
        if (time != null)
            SetText(Host.Child("textField", time), ClientFormat.Format(Tables.Common(0x97e) ?? "", Seconds / 60, Seconds % 60));
        UpdateGuild(false);
        if (Bonus.HasRewards) timer1 = NowMs() + BonusDelayMs;
        string C(string key) => Tables.Common(key) ?? "";
        if (titleClip != null && Host.Child("m_name", titleClip) is { } name)
            Host.Set(name, "htmlText", C(Win ? "s_dungeon_reward_title_success" : "s_dungeon_reward_title_fail"));
        SetClearTimeName(time, C(Win ? "s_dungeon_reward_clear_time" : "s_dungeon_reward_fail_time"));
        if (Party && leaveButton != null) Host.SetVisible(leaveButton, true);
    }

    /// <summary>
    /// FUN_140cff310 (unit_140cff310_gfxutilwrappers.cpp:153) with the clip "m_timeMovie" and the name "m_clearTimeName": the display object named so in the
    /// time movie gets the text as its htmlText; no time movie or no such child writes nothing (the movies of the KMS2, restore and GMS2 data
    /// have none, so there the call is a no-op as in the client). True when the text was set.
    /// </summary>
    internal bool SetClearTimeName(object timeMovie, string text)
    {
        if (timeMovie is not AsDisplayObject movie || Host.FindNamed("m_clearTimeName", movie) is not { } node) return false;
        Host.Set(node, "htmlText", text);
        return true;
    }

    /// <summary>The guild reward block of FUN_140e22d70 and FUN_140e23690: shown with the fund and exp for a guild raid's room (the totals add the bonus), hidden for another.
    /// The numbers are FUN_1409eb450's text: the %ld text with its digits grouped (FUN_14083cb20, astooltip.cpp:5800).</summary>
    void UpdateGuild(bool withBonus)
    {
        var guild = Host.Child("m_rewardGuild", rewardInfo);
        if (guild == null) return;
        if (Room != null && Room.GroupType == GuildRaidGroup)
        {
            Host.SetVisible(guild, true);
            long fund = Main.GetReward(GuildFundKey) + (withBonus ? Bonus.GetReward(GuildFundKey) : 0);
            long exp = Main.GetReward(GuildExpKey) + (withBonus ? Bonus.GetReward(GuildExpKey) : 0);
            SetText(Host.Child("m_guildFund", guild), NumberText.Group(((int)fund).ToString(System.Globalization.CultureInfo.InvariantCulture)));
            SetText(Host.Child("m_guildExp", guild), NumberText.Group(((int)exp).ToString(System.Globalization.CultureInfo.InvariantCulture)));
        }
        else Host.SetVisible(guild, false);
    }

    /// <summary>UpdateMinigameStage (@0x140e24e80): a round packet's reward clip: stage 1 the "_minigame" frame (FUN_140e24fc0), another stage "_minigame_stage" with setRound(round, stage) (SetMinigameRound @0x140e24ed0).</summary>
    void UpdateMinigameStage()
    {
        if (Type != 2) return;
        if (Stage == 1) { SetFrame(rewardInfo, "_minigame"); return; }
        if (rewardInfo == null) return;
        SetFrame(rewardInfo, "_minigame_stage");
        Host.Invoke(Host.Entity, "setRound", Round, Stage);
    }

    /// <summary>
    /// vfunc_72 (@0x140e21bd0, :347): once per frame. The first timer (500 ms after the result) sets the massive event pane's panel 3 with no
    /// text for 1000 ms (FUN_1419f6a70(3, L"", 1000): the bonus reveal) and starts the second (1000 ms); the second timer shows the totals
    /// with the bonus (FUN_140e23690).
    /// </summary>
    public void Tick()
    {
        if (IsClosed || Host?.Entity == null) return;
        long now = NowMs();
        if (timer1 >= 0 && now >= timer1)
        {
            timer1 = -1;
            MassiveEvent()?.SetPanel(BonusPanel, "", TotalsDelayMs);
            timer2 = now + TotalsDelayMs;
        }
        else if (timer2 >= 0 && now >= timer2)
        {
            timer2 = -1;
            ShowTotals();
        }
    }

    /// <summary>FUN_140e23690 (@0x140e23690, :643): the meso and exp with the bonus added, the guild block, both effects, and the bag with the main and the bonus items.</summary>
    void ShowTotals()
    {
        if (rewardInfo == null) return;
        SetTotals(Main.GetMeso() + Bonus.GetMeso(), Main.GetExp() + Bonus.GetExp());
        UpdateGuild(true);
        ShowEffects(true);
        FillBag(Main.Items, Bonus.Items);
    }

    /// <summary>OnCloseButton (@0x140e22740): with the movie loaded, RequestClose.</summary>
    public void OnCloseButton()
    {
        if (Host?.Entity == null) return;
        RequestClose();
    }

    /// <summary>RequestClose (@0x140e25790): a room that leaves after the reward sends DungeonReward 6, another plays the movie's close.</summary>
    public void RequestClose()
    {
        if (Room != null && Room.IsLeaveAfterCloseReward) Send(new DungeonRewardCloseRequest());
        else Host.Invoke(Host.Entity, "gotoAndPlay", "close");
    }

    /// <summary>OnPartyLeaveButton (@0x140e22780): with the movie loaded and a party result, Party mode 3 then DungeonReward 6.</summary>
    public void OnPartyLeaveButton()
    {
        if (Host?.Entity == null || !Party) return;
        Send(new PartyLeaveRequest());
        Send(new DungeonRewardCloseRequest());
    }

    /// <summary>vfunc_45 (@0x140e21cd0): "getTooltip" for m_bonusDetail is a text tooltip with the lines of the flags.</summary>
    public override IDictionary<string, object> GetTooltip(object[] args)
    {
        if (args == null || args.Length == 0 || Rt.ToString(args[0]) != "m_bonusDetail") return null;
        var t = new AsTooltip();
        return t.ApplyTextTooltip(Tip) ? t : null;
    }

    /// <summary>vfunc_67 (@0x140e21b30, :339-342): UIDialog's close, then the massive event pane shown again if OnLoadComplete hid it and
    /// it still shows a stage, and its panel hidden (HidePanel) either way, then the quest manager's dungeon clear mark. The vfunc_26 part follows (the avatar, the labels, the state).</summary>
    public override void Close()
    {
        bool restore = RestoreMassiveEvent;
        DropAvatar();                                                     // vfunc_26's ResetState: the avatar dropped, the render target unloaded
        base.Close();
        if (MassiveEvent() is { } pane)
        {
            if (restore && pane.StageShown) { pane.SetShown(true); RestoreMassiveEvent = false; }
            pane.HidePanel();
        }
        MarkDungeonClear();                                               // vfunc_67's last call, CQuestManager::MarkField180 (:342)
        RestoreMassiveEvent = false;                                      // vfunc_26's ResetState: m_restore
        labels.Clear();                                                   // vfunc_26 (@0x140e21050): m_labels.clear(), then ResetState
        ReleaseBag();
    }

    // ---- helpers ----

    /// <summary>The meso text the window shows now (m_mesoText), "" while not there; for a check of a run.</summary>
    public string MesoShown()
    {
        if (Host?.FindNamed("m_mesoText", Node(rewardInfo)) is not { } m) return "";
        var field = Host.Has(m, "htmlText") ? m : Host.Child("textField", m);
        return field == null ? "" : Ms2.Avm2.Rt.ToString(Host.Get(field, "text"));
    }

    void SetText(object clip, string text)
    {
        if (clip == null) return;
        var field = Host.Has(clip, "htmlText") ? clip : Host.Child("textField", clip);
        if (field != null) Host.Set(field, "text", text);
    }

    void SetFrame(object clip, string label)
    {
        if (clip != null) Host.Invoke(clip, "gotoAndStop", label);              // vfunc_15
    }

    static AsDisplayObject Node(object o) => o as AsDisplayObject;
}

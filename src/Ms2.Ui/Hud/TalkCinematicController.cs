using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.World;
using Ms2.Ui.Accessibility;
using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>
/// UITalkCinematic (ms2/client/ms2/uitalkcinematic.cpp, UI id 0x4e40, "TalkCinematic"), the C++ side of uitalkcinematic:
/// the npc talk window. A plain talk opens it: UITalkManager::OnTalkPacket mode 1 (:971) -> FUN_141b1ff80 (:1456) finds
/// the talk script and switches to sub scene 0x6200031, which loads this movie (vfunc_2 :186, LoadSwf(0x1c), layer 4).
/// With it come the parts of UITalkManager and the cinematic components (cinematiccomponent.cpp) a page needs: the page
/// the server chose (<see cref="Content"/>, <see cref="ButtonSet"/>), the requests back (<see cref="SendNext"/> for
/// NpcTalk mode 2, <see cref="SendEnd"/> for mode 0) and the end of the talk (<see cref="TalkReset"/>).
/// </summary>
public sealed class TalkCinematicController : UiController
{
    public override string Movie => "uitalkcinematic";
    public override bool FullViewportOverlay => true;
    /// <summary>TalkCinematic's own method (the movie's scaleform.ms2.entity.TalkCinematic; TalkScript also has setScript).</summary>
    protected override string EntityMethod => "getCinematicScale";
    protected override bool IsDialog => false;          // a UISwfEntity, not a UIDialog
    public override int LoadLayer => CommonDepth.Cinematic;   // LoadSwf(0x1c) (uitalkcinematic.cpp:194)
    public override string TypeName => "TalkCinematic"; // GetTypeName (:186)

    /// <summary>
    /// The model of a talk run in a field, where WorldService::GetLocalPlayer is the MyPC: the reward slots' item tooltips
    /// (ItemInfoSlot's ITooltip::vfunc_0, @0x141415c90) are built only with a local player, its name fills $MyPCName in the
    /// item text (ReplaceValueWords), and the level and job group pick the complete talk's reward items (FUN_140748050).
    /// </summary>
    public static UiModel FieldModel(GameTables tables, string playerName, int level, int jobGroup)
    {
        var model = new UiModel(tables) { HasLocalPlayer = true };
        model.Player.Name = playerName ?? "";
        model.Player.Level = level;
        model.Player.JobGroup = jobGroup;
        return model;
    }

    /// <summary>
    /// A page (CCinematicContent, made from a CScriptContent by GetCinematicContent, :890): the text (m_name) with its words
    /// replaced, the content's illust (m_unk28, CScriptContent "illust", scriptcontent.cpp:64) and voice (m_unk20, "voiceID"),
    /// the image plate and the choices of a &lt;distractor&gt; page (CCinematicDistractor: the text and whether it has a goto).
    /// The left / right / speaker illusts, myTalk, otherNpcTalk and speakerNpc are the page's speakers (scriptcontent.cpp:259-265).
    /// </summary>
    public sealed class TalkContent
    {
        public string Script = "", Illust = "", Voice = "", ImagePlate = "", MovieFile = "";
        public string LeftIllust = "", RightIllust = "", SpeakerIllust = "";
        public int SpeakerNpc, MyTalk, OtherNpcTalk;
        public List<(string Text, bool HasGoto)> Distractors = new();
        /// <summary>m_questId (the page of a quest script, talkscript.cpp:595), m_redirect and m_openTalkReward (scriptcontent.cpp:255).</summary>
        public int QuestId, Redirect;
        public bool OpenTalkReward;
        /// <summary>The page's screen effect (scriptcontent.cpp:268-270): the movie ("" for none), its action and value.</summary>
        public string ScreenEffectMovie = "", ScreenEffectAction = "";
        public int ScreenEffectValue;
        /// <summary>The page's place in its script, from 0, and the script's pages; 0 for a page without a script.</summary>
        public int Page, Pages;

        /// <summary>The same page with another text and other answers.</summary>
        internal TalkContent With(string script, List<(string Text, bool HasGoto)> answers)
        {
            var c = (TalkContent)MemberwiseClone();
            (c.Script, c.Distractors) = (script, answers);
            return c;
        }

        /// <summary>
        /// GetCinematicContent (:890): the page as CCinematicContent::vfunc_2 reads a CScriptContent (scriptcontent.cpp:255-270), the text
        /// through <paramref name="resolve"/> (its words replaced), the illust, voice, speakers, screen effect and the choices.
        /// </summary>
        public static TalkContent Of(NpcScriptTable.Content c, Func<string, string> resolve)
        {
            var t = new TalkContent
            {
                Script = resolve(c.Text),
                Illust = c.Illust ?? "",
                Voice = c.VoiceId ?? "",
                QuestId = c.QuestId,
                Redirect = c.Redirect,
                OpenTalkReward = c.OpenTalkReward,
                ScreenEffectMovie = c.ScreenEffectMovie ?? "",
                ScreenEffectAction = c.ScreenEffectAction ?? "",
                ScreenEffectValue = c.ScreenEffectValue,
                // the page's speakers (scriptcontent.cpp:259-265)
                LeftIllust = c.LeftIllust ?? "", RightIllust = c.RightIllust ?? "", SpeakerIllust = c.SpeakerIllust ?? "",
                SpeakerNpc = c.SpeakerNpc, MyTalk = c.MyTalk, OtherNpcTalk = c.OtherNpcTalk, ImagePlate = c.ImagePlate ?? "",
            };
            foreach (var (text, go) in c.Distractors) t.Distractors.Add((resolve(text), go.Length > 0));
            return t;
        }
    }

    // ---- UITalkManager's state (uitalkcinematic.cpp:1500-1700) --------------------------------------------------------

    /// <summary>m_nTalking: set by FUN_141b1ff80 (:1462), cleared by SendNpcTalkMode0 (:1443) and ResetTalk.</summary>
    public bool Talking;
    /// <summary>m_nNpcId, the talk npc's id (GetTalkNpcId).</summary>
    public int TalkNpcId;
    /// <summary>The page the server chose (m_spScript->m_contents[m_nPage]), or null when there is none.</summary>
    public TalkContent Content;
    /// <summary>m_nSound, the server's button set (GetSound): CreateComponent (:700) picks the component by it.</summary>
    public int ButtonSet;
    /// <summary>
    /// m_nPending as a count: the mode 2 requests sent and not answered yet. The client sends one and drops every press until its
    /// answer is shown (SendNpcTalkMode2 :1666, FUN_141b204d0 :1542); here more than one goes out only for pages shown ahead
    /// (<see cref="PredictNext"/>).
    /// </summary>
    int inFlight;
    bool pending => inFlight > 0;
    /// <summary>A request is out and its answer is not here yet.</summary>
    public bool Waiting => pending;
    /// <summary>The script id and page index of <see cref="Content"/>, which the next-page prediction starts from (-1 when not known).</summary>
    public int ScriptId = -1, Page = -1;

    /// <summary>A page the client shows before the server's answer: what it shows and what it expects the answer to be.</summary>
    public readonly record struct PagePrediction(TalkContent Content, int ButtonSet, int ScriptId, int Page, int Flags);

    /// <summary>
    /// DELIBERATE DEPARTURE (the client has no such path): the page a plain next leads to when the local script fully decides it
    /// (the same script, the following page and its button set), given the shown page's script id and index; null when the
    /// server decides it. The client waits a round trip for every page (SendNpcTalkMode2 :1666 drops the presses made meanwhile),
    /// which a player at a high ping feels as a talk that will not skip. With a prediction the page shows at once, the request
    /// still goes out, and the server's answer is checked against it (<see cref="OnServerPage(TalkContent, int, int, int)"/>): the
    /// same page changes nothing, another page replaces it, an end or a talk ui wins. Presses on a page shown ahead send further
    /// requests while the next page is also predicted (at most <see cref="MaxAhead"/>), one per press, so a fast player goes
    /// through a long talk at the pace they press. The risk: the server answers the requests in order, so on a mismatch the
    /// answers still on their way are shown as they come.
    /// </summary>
    public Func<int, int, PagePrediction?> PredictNext;
    /// <summary>The most requests out at once for pages shown ahead.</summary>
    public const int MaxAhead = 8;
    readonly Queue<PagePrediction> predicted = new();
    /// <summary>DELIBERATE DEPARTURE: a next pressed while the answer is on its way and nothing can be shown ahead; the client drops it
    /// (m_nPending). Kept (one at most) and applied when the answer's page shows: it skips the typing, or goes on from a plain next page.</summary>
    bool bufferedNext;
    /// <summary>ShowPage is in setScript or the page's voice: the page's typing reports itself done (onTalkComplete) from inside
    /// setScript, before the page's screen effect starts and its voice plays, so a kept press waits for the caller (OnServerPage)
    /// to spend it once the page is up.</summary>
    bool showingPage;
    /// <summary>m_nFlags, the talk type of the server's mode 1 / 2 (:976): 1 dialog, 2 talk, 4 quest, 8 select, 0x10 component, 0x20 pick talk.</summary>
    public int Flags;
    /// <summary>
    /// m_ids (FUN_141b217e0 :1854): the quests of the talk, which the quest packet's mode 1 sets (questmanager_2.cpp:996,
    /// FUN_1416ce140) and the server's mode 2 replaces with the one quest it opened.
    /// </summary>
    public List<int> QuestIds = new();

    /// <summary>
    /// UITalkManager::CTalkRewardData (m_reward, :929), what the talk handed out so far: the server's mode 3 sub modes 5-9
    /// (OnRewardItems :1250, OnRewardMerat, OnRewardMeso, OnRewardExp, OnRewardAffinity) add to it, FillTalkReward shows
    /// it on a page with openTalkReward and clears it (FUN_141b1dbd0 :941), as ResetTalk does. Display only: the server
    /// grants what it sends here with its own packets.
    /// </summary>
    public sealed class TalkReward
    {
        /// <summary>Sub 6's sum, which the page and the reward notice show as exp (the decompiled reader's name says merat), and sub 7's meso.</summary>
        public long Merat, Meso;
        /// <summary>Sub 8's sum, the talking maid's mood (the decompiled reader's name says exp), and sub 9's affinity.</summary>
        public int Exp, Affinity;
        public bool Jackpot;
        public List<Item> Items = new();
        public void Clear() { Items.Clear(); Merat = Meso = 0; Exp = Affinity = 0; Jackpot = false; }
        public void Add(TalkReward other)
        {
            Items.AddRange(other.Items);
            (Merat, Meso, Exp, Affinity, Jackpot) = (Merat + other.Merat, Meso + other.Meso, Exp + other.Exp, Affinity + other.Affinity, Jackpot || other.Jackpot);
        }
    }
    public TalkReward Reward => Rewards.Reward;
    TalkReward taken;       // what the shown page took out of it

    /// <summary>The shown page's reward goes back to the talk's: another window that opens at this page shows it again.</summary>
    public void GiveRewardBack()
    {
        if (taken != null) Reward.Add(taken);
        taken = null;
    }

    /// <summary>GetTalkNpc()->GetMaid(): the maid the player talks to, null for another npc.</summary>
    public Func<Ms2.Net.Packets.MaidRecord> TalkMaid = () => null;
    /// <summary>CReservedWordTable::FUN_1416fb400 over a text for the talk npc (<see cref="MaidReservedWords"/>), null in a talk without
    /// an npc. The page's text goes through it for a maid only (<see cref="TalkNpcIsMaid"/>, cinematiccomponent.cpp:310-315), an
    /// answer always (CDistractorCinematicComponent::vfunc_6, :511-525).</summary>
    public Func<string, string> MaidWords;
    /// <summary>CNpc::vfunc_128 of the talk npc: it has a maid uid.</summary>
    public Func<bool> TalkNpcIsMaid = () => false;
    /// <summary>CNpc::GetName of a maid talk npc (cinematiccomponent.cpp:315), shown over its lines.</summary>
    public Func<string> MaidName = () => "";

    /// <summary>The talk manager's rewards: the session's own in the game (m_reward is the manager's, not the window's), so one
    /// that comes with no window up is still shown by the next page that lists rewards.</summary>
    public TalkRewardIntake Rewards = new();

    /// <inheritdoc cref="TalkRewardIntake.GambleDialogOpen"/>
    public Func<bool> GambleDialogOpen { get => Rewards.GambleDialogOpen; set => Rewards.GambleDialogOpen = value; }
    /// <inheritdoc cref="TalkRewardIntake.ItemNotice"/>
    public Action<int, int> RewardItemNotify { get => Rewards.ItemNotice; set => Rewards.ItemNotice = value; }
    public void OnRewardItems(IReadOnlyList<(int ItemId, int Rarity, int Amount)> list, ItemDataTable items) => Rewards.OnRewardItems(list, items);
    public void OnRewardMeso(long v) => Rewards.OnRewardMeso(v);

    /// <summary>A quest of the talk's choice list (component 5): the name (GetQuestName), its level (m_level), the kind
    /// suffix of its icon (SelectStringByQuestId: "_epic", "", "_repeat", "_event").</summary>
    public sealed record QuestEntry(string Name, int Level, string IconSuffix);
    /// <summary>GetQuestData + the quest's text: null for an unknown quest.</summary>
    public Func<int, QuestEntry> QuestOf = _ => null;
    /// <summary>FUN_1416e6100(quest, 1) (questuidata.cpp:421): the quest's state string id with the talk npc: 0x5dc rewarded,
    /// 0x5db completable, 0x5da in progress, 0x5d9 can be started, 0x5d8 not yet.</summary>
    public Func<int, int> QuestStateString = _ => 0;
    /// <summary>CQuestManagerCommon IsQuestActive / IsQuestRewarded.</summary>
    public Func<int, bool> IsQuestActive = _ => false, IsQuestRewarded = _ => false;
    /// <summary>Optional accessibility callback: when true, bright white screen-effect flashes (e.g. mask_white) are
    /// suppressed while dark/black fades are preserved (deliberate improvement over the original client; off by default).</summary>
    public Func<bool> ReduceFlashing;

    /// <summary>
    /// The complete talk's reward (CQuestCompleteCinematicComponent::vfunc_5, cinematiccomponent.cpp:664): exp
    /// (FUN_140761ba0), meso (FUN_140761cc0), karma, lu, guild exp, guild fund, fame points, the quest's choice rewards
    /// (m_complete.m_choiceRewards, all of them: the component keeps those of the player's job group) and the guild coins
    /// (FUN_140761c60).
    /// </summary>
    public sealed class QuestReward
    {
        public long Exp, Meso, Karma, Lu, GuildExp, GuildFund;
        public int FamePoint, GuildCoin;
        public List<(int ItemId, int Rarity, int Count)> ChoiceRewards = new();
        /// <summary>The first rows that are everybody's (<see cref="Ms2.Quest.CompleteReward.ForEveryone"/>); 0: every row asks for the job.</summary>
        public int ForEveryone;
    }
    /// <summary>The guild coin item the complete talk adds for a quest's guild coins (cinematiccomponent.cpp:699).</summary>
    public const int GuildCoinItem = 0x1c9c6dd;
    public Func<int, QuestReward> QuestRewardOf = _ => null;

    /// <summary>SendQuestAccept (:577): Quest mode 2 with the quest and the talk npc (UITalkManager::GetNpcId).</summary>
    public event Action<int, int> SendQuestAccept;
    /// <summary>CQuestCompleteCinematicComponent::vfunc_2 (:630): Quest mode 4 with the quest, the talk npc and the choice (0).</summary>
    public event Action<int, int, int> SendQuestComplete;
    /// <summary>NpcTalk mode 7 (cinematiccomponent.cpp:586, :652): the quest and 2 after an accept, the following quest and 0 after a
    /// complete; the talk goes on with that quest's script instead of mode 2.</summary>
    public event Action<int, short> SendQuestRedirect;
    /// <summary>CQuestProgressCinematicComponent::vfunc_2 (:611): Quest mode 0x12 with the quest.</summary>
    public event Action<int> SendQuestProgress;
    /// <summary>FUN_14074b840 (questdata.cpp @0x14074b840): with the QuestProgress feature, a quest without conditions whose start
    /// npc is its complete npc; a redirect page's accept then sends mode 7.</summary>
    public Func<int, bool> AcceptRedirects = _ => false;
    /// <summary>FUN_14074b950 (questdata.cpp @0x14074b950): with the QuestProgress feature, the one following quest when it starts
    /// at this quest's complete npc, else 0; a redirect page's complete then sends mode 7 with it.</summary>
    public Func<int, int> CompleteRedirectTo = _ => 0;
    /// <summary>The quest data's &lt;summonPortal&gt; fieldID (m_318.m_0) is set: the progress page sends Quest mode 0x12.</summary>
    public Func<int, bool> HasSummonPortal = _ => false;
    /// <summary>The quest's data has unrequire groups (m_require.m_unrequireGroup is not empty): its accept asks first.</summary>
    public Func<int, bool> HasUnrequireGroup = _ => false;
    /// <summary>FUN_140d73c60: show a box on the message box layer.</summary>
    public Action<MessageBoxData> ShowBox = MessageBoxQueue.Show;

    /// <summary>FUN_1401aa6a0: the npc's "title name".</summary>
    public Func<int, string> NpcName = id => id.ToString(System.Globalization.CultureInfo.InvariantCulture);
    /// <summary>NpcDataTableCli::GetIllust: the npc's illust name.</summary>
    public Func<int, string> NpcIllust = _ => "";
    /// <summary>The size of the texts in percent (the option "Text size"), read at each page.</summary>
    public Func<int> TextPercent = () => TextSizePolicy.DefaultPercent;
    /// <summary>FUN_141b70ea0: the file exists in the client's data (the path as FUN_140cc2c70 builds it).</summary>
    public Func<string, bool> FileExists = _ => false;
    /// <summary>The local player's name (PC::vfunc_77, the speaker of a myTalk page, cinematiccomponent.cpp:307).</summary>
    public Func<string> PlayerName = () => "";
    /// <summary>
    /// The illust name FUN_141b1c720 builds for a myTalk page (uitalkcinematic.cpp:682-688): "{job group}_{f|m}" when feature 0x96
    /// and the status option byte 6 are on, "" otherwise.
    /// </summary>
    public Func<string> PlayerIllustName = () => "";

    /// <summary>SendNpcTalkMode2 (:1666): NpcTalk mode 2 with the pick (0 = next).</summary>
    public event Action<int> SendNext;
    /// <summary>SendNpcTalkMode0 (:1439): NpcTalk mode 0, the player ended the talk.</summary>
    public event Action SendEnd;
    /// <summary>
    /// CTakeBoatCinematicComponent::vfunc_2 (cinematiccomponent.cpp:1159-1161): the TakeBoat packet with the talk npc
    /// (UITalkManager::GetNpcId), after the page's mode 2.
    /// </summary>
    public event Action<int> SendTakeBoat;
    /// <summary>
    /// CTakeBoatCinematicComponent::vfunc_2's SetSubScene(0x620001d) (cinematiccomponent.cpp:1157), before the page's mode 2:
    /// the talk scene leaves for the field's (UISceneGameCinematicTalk::vfunc_49, uiscenegame.cpp:866), whose
    /// CUIService::FUN_141adad20(0x6200031) closes this dialog (uiservice.cpp:880, FUN_141add0b0(0x4e40)):
    /// UITalkCinematic::vfunc_3 (uitalkcinematic.cpp:200) unloads the movie at once, no hide animation. The talk goes on
    /// (UITalkManager's m_nTalking) until the server's close.
    /// </summary>
    public event Action LeaveForField;
    /// <summary>
    /// CPaneltyResolveCinematicComponent::vfunc_2 (cinematiccomponent.cpp:1081-1083): the ResolvePenalty packet with the talk npc
    /// (UITalkManager::GetNpcId), sent before the page's mode 2.
    /// </summary>
    public event Action<int> SendResolvePenalty;
    /// <summary>
    /// CHomeDoctorCinematicComponent::vfunc_2 (cinematiccomponent.cpp:1110-1131): RequestHomeDoctor (no body) when the meso covers
    /// the client's own price check; then ResetTalk.
    /// </summary>
    public event Action SendHomeDoctor;
    /// <summary>
    /// CCustomSelectableDistractorCinematicComponent::vfunc_1 (cinematiccomponent.cpp:752-759): NpcTalk mode 0xB with the choice; the sender
    /// writes the talk npc's object id before it (UITalkManager::GetNpcId, uitalkcinematic.cpp:1757, not the npc table id). Unlike the
    /// plain choice list it sends no mode 2 and sets no pending request.
    /// </summary>
    public event Action<int> SendCustomSelect;
    /// <summary>
    /// CSellUGCMapCinematicComponent::vfunc_2 (cinematiccomponent.cpp:1180-1195): a player with no home gets the 0x6bf notice, else the
    /// sell-ugc-map dialog (0x4e82) toggles; then mode 2. True when the player has no home.
    /// </summary>
    public Func<bool> HasNoHome = () => false;
    /// <summary>
    /// CRouletteCinematicComponent::vfunc_2 (cinematiccomponent.cpp:1210-1220): with the roulette dialog (0x4e6d) up, a next sends BonusGame
    /// mode 2 (the spin request) and then the page's mode 2, once per page (m_nSent).
    /// </summary>
    public event Action SendBonusSpin;
    /// <summary>CUIService::FUN_141adc9e0(0x4e6d) of CRouletteCinematicComponent (:1213): whether the roulette dialog is open.</summary>
    public Func<bool> RouletteDialogOpen = () => false;
    /// <summary>MyPC::FUN_141529620 (m_n15d0, mypc.cpp:2818): the plot number CUgcSignCinematicComponent::vfunc_2 sends; 0x7fffffff
    /// (the constructor's value, mypc.cpp:879) until something sets it. STILL-OPEN: no recovered code writes +0x15d0, so the host
    /// leaves the default and the sign's next sends only mode 2, as the client does with no plot.</summary>
    public Func<int> UgcSignPlot = () => int.MaxValue;
    /// <summary>FUN_1408a0890 (field id, plot, out kind) of CUgcSignCinematicComponent::vfunc_2 (:1029): whether the field has the plot.</summary>
    public Func<int, bool> UgcSignPlotKnown = _ => false;
    /// <summary>CubeMapInformationService::GetOwnerId(plot, 0) (:1032): the plot's owner account, 0 for none.</summary>
    public Func<int, long> UgcSignPlotOwner = _ => 0;
    /// <summary>PC::GetAccountId of the local player (:1032).</summary>
    public Func<long> OwnAccount = () => 0;
    /// <summary>rand() % 3 (:1045): the value a player with no home sends with the purchase.</summary>
    public Func<int> UgcSignRandom = () => Random.Shared.Next(3);
    /// <summary>RequestCube sub, plot, value of CUgcSignCinematicComponent::vfunc_2 (:1034-1049): 5 (the owner's own plot, value 0) or 2 (the purchase).</summary>
    public event Action<byte, int, int> SendUgcSign;
    /// <summary>The sell-ugc-map dialog (0x4e82) of CSellUGCMapCinematicComponent (:1190).</summary>
    public event Action ToggleSellUgcMapDialog;
    /// <summary>
    /// CChangeJobComponent::OnMessage (cinematiccomponent.cpp:984-1002): the confirm box's first button sends Job mode 2 with the talk
    /// npc (UITalkManager::GetNpcId through WriteNpcId: the npc's field object id, which the listener has), then SendNpcTalkMode0 and
    /// the job change dialog's close.
    /// </summary>
    public event Action SendJobChange;
    /// <summary>CUIService::CloseDialog(0x4e7c) of CChangeJobComponent (its dtor :960-964, vfunc_2 :968-970, OnMessage :998).</summary>
    public event Action CloseJobChangeDialog;
    /// <summary>UIJobChangeDialog::IsHardJob (uijobchangedialog.cpp:333) of the open job change dialog (FindJobChangeDialog,
    /// cinematiccomponent.cpp:946); false without the dialog (nResult 0, :974).</summary>
    public Func<bool> JobChangeHard = () => false;
    /// <summary>FUN_14151f6e0 (messageboxqueue.cpp:110): no box is shown.</summary>
    public Func<bool> BoxFree = () => MessageBoxQueue.IsIdle;
    /// <summary>FUN_14151f200: the shown box closes and the newest queued one shows (a listener's answer).</summary>
    public Action NextBox = MessageBoxQueue.Next;
    /// <summary>Takes back one box of this window.</summary>
    public Action<MessageBoxData> CloseBox = MessageBoxQueue.Withdraw;
    /// <summary>FUN_141275260(id, 1, 1): the common string <c>id</c> as a system notice (cinematiccomponent.cpp:1080, :1088).</summary>
    public event Action<int> SystemNotice;
    /// <summary>s_nextKey (cinematiccomponent.cpp:45): SkipTalk, CNext and CDistractor play it.</summary>
    public const string NextKeySound = "cinematic_nextkey";
    /// <summary>s_getItem (cinematiccomponent.cpp:46): CNext and CClose play it when the page showed a talk reward (m_nReward).</summary>
    public const string GetItemSound = "cinematic_getItem";
    /// <summary>PlaySystemSound(name, ""): s_nextKey, s_getItem and the ResolvePenalty send's "PC_cure_deadPanelty" (cinematiccomponent.cpp:442-444, 472, 502, 1085, s_deadPanelty :47).</summary>
    public event Action<string> PlaySystemSound;
    /// <summary>PC::FUN_141661aa0, m_n10ec: the RevivalConfirm count, the deaths whose penalty is still on.</summary>
    public Func<int> RevivalConfirmCount = () => 0;
    /// <summary>The local player's PCBase vfunc_78, its level.</summary>
    public Func<int> PlayerLevel = () => 0;
    /// <summary>DAT_143ab2898, the meso balance.</summary>
    public Func<long> Meso = () => 0;
    /// <summary>CFieldData::GetShadowContinent (fielddata.cpp:817): the field continent's shadowContinent value.</summary>
    public Func<int> ShadowContinent = () => 0;
    /// <summary>ResetTalk (:1507): the talk ended; the npc's PlayEndSound and CloseTalkUi are the host's.</summary>
    public event Action TalkReset;
    /// <summary>ShowPage (:430): CEffectService::PlayVoiceAt(voice, the talk npc's position).</summary>
    public event Action<string> PlayVoice;

    /// <summary>A page is about to show (ShowPage, before its voice): the page it replaces is done. The client has no event
    /// here; <see cref="TalkVoice"/> uses it.</summary>
    public event Action PageStarted;
    /// <summary>ShowPage (:430) and ModifyScript (:326) finished showing a page's text and started any game voice line:
    /// passes the resolved speaker name (CCinematicComponent::vfunc_5, cinematiccomponent.cpp:297) and the raw script text.
    /// Deliberate addition for accessibility text-to-speech (<see cref="Accessibility.TalkTts"/>).</summary>
    public event Action<string, string> PageTextShown;
    string lastSpeaker = "";
    /// <summary>OnCloseComplete (vfunc_28 :285): FUN_1422dc080 unloads the movie.</summary>
    public event Action CloseComplete;
    /// <summary>
    /// FUN_141b204d0's end (:1562-1565): the page was shown; the talk npc's vfunc_83 emoticon gets FUN_14192f9f0(m_nSubMode)
    /// (<c>EmoticonController.TalkPageShown</c>).
    /// </summary>
    public event Action PageShown;

    /// <summary>DAT_143af62d4 / DAT_143af62d8, the client size, and GFxManager::GetMovieScale(m_28) (vfunc_43 :231).</summary>
    public int ClientWidth = 1280, ClientHeight = 720;
    public double MovieScale = 1;
    /// <summary>Reads the client size and the movie scale again at each layout, as vfunc_43 does; null keeps the three values above.</summary>
    public Func<(int Width, int Height, double MovieScale)> ClientSize;
    /// <summary>Port extension, not in the client: the pixels left of the part of the screen <see cref="ClientSize"/> tells of,
    /// when that is not all of it (a touch screen's safe area).</summary>
    public Func<double> ClientLeft;
    double clientLeft;

    // ---- UITalkCinematic ---------------------------------------------------------------------------------------------

    bool loaded;                 // m_nLoaded (ctor :172: 0)
    bool talkComplete = true;    // m_nTalkComplete (ctor: 1)
    TalkContent shown;           // m_spContent
    Component component;         // m_spComponent

    public bool IsLoaded => loaded;

    /// <summary>The window that shows the talk in place of the movie (<see cref="BagUiMode.Native"/>); null = the movie.</summary>
    public ITalkWindow Native;

    public override AsObject FindEntity() => Native != null ? Native.Open(Host) : base.FindEntity();

    /// <summary>OnLoadComplete's end (uitalkcinematic.cpp:276-279): m_nLoaded set and the page shown, then OpenPendingDialogs.</summary>
    public event Action LoadComplete;
    public bool IsTalkComplete => talkComplete;

    /// <summary>
    /// OnLoadComplete (:208): with a talk on and the entity there, init(page) with the current content's illust
    /// (FUN_141b1bfe0); the movie plays "show" and calls OnLoadComplete when the script panel comes in.
    /// </summary>
    public override void OnLoadComplete()
    {
        if (!Talking || Host.Entity == null || Content == null) return;
        var (left, right) = Faces(Content);
        if (Native != null) { Native.Start(left, right); return; }
        var page = Host.Obj();
        SetIllust(page, left, right);
        Host.Invoke("init", page);
    }

    /// <summary>vfunc_43 (:231): the entity aligned (vfunc_2(5, 0, 0)), then setStageSize(client w, h, movie scale).</summary>
    public override void Layout(double stageW, double stageH)
    {
        if (Host.Entity == null) return;
        if (ClientSize != null) (ClientWidth, ClientHeight, MovieScale) = ClientSize();
        clientLeft = ClientLeft?.Invoke() ?? 0;
        if (Native != null) { Native.SetStage(ClientWidth, ClientHeight, MovieScale, clientLeft); return; }
        Host.Align(Host.Entity, 5, 0, 0);
        Host.Invoke("setStageSize", ClientWidth, ClientHeight, MovieScale);
        if (clientLeft > 0) Host.Set(Host.Entity, "x", Rt.ToNumber(Host.Get(Host.Entity, "x")) + clientLeft * MovieScale);
        FitLetterbox(stageW);
        FitScreenEffect(stageW, stageH);
    }

    /// <summary>
    /// The page's screen fade (m_container.m_screenEffect, TalkCinematicScreenEffect) over the whole stage. Its setStageSize
    /// moves it by -(movie x / movie scaleX) and sizes the next fade to stage / scaleX, but the movie's scaleX is the CLIK
    /// getter (UIComponent: _width / _originalWidth), not the scale TalkCinematic.setStageSize just set; it also moves from
    /// where the last layout left it. So a fade began 142 px down at 1920x1080 and lower on each resize, started 183 px in
    /// at 4:3, and covered about half the stage at 2560x1080. Here it sits at the stage's top left with m_width / m_height
    /// the stage in its own units, which every fade setData makes afterwards takes. An improvement over the original.
    /// </summary>
    void FitScreenEffect(double stageW, double stageH)
    {
        if (Host.Get(Host.Get(Host.Entity, "m_container"), "m_screenEffect") is not AsDisplayObject fx || fx.Parent is not { } parent) return;
        var (x, y) = parent.GlobalToLocal(0, 0);
        Host.Set(fx, "x", x);
        Host.Set(fx, "y", y);
        var m = fx.ToGlobalMatrix();
        if (m.A == 0 || m.D == 0) return;
        // protected in TalkCinematicScreenEffect: Host.Set would only add a dynamic property setData never reads
        Host.SetSlot(fx, "m_width", stageW / m.A);
        Host.SetSlot(fx, "m_height", stageH / m.D);
    }

    /// <summary>
    /// The letterbox bars on a window 2:1 or wider. TalkCinematic.setStageSize's height branch (h/w &lt;= 0.5 with h*1.6 &lt; w)
    /// moves the movie right by l8 = (w - h*1.6)/2*scale and gives the bars width w*scale at x -l8, both in the bars'
    /// own units, which are the stage's divided by m_scale: at 2560x1080 (m_scale 0.9) the bars cover only 41..2347 of the
    /// 2560 px, and at a larger m_scale they reach past the edges. Here the two bars are laid over the whole stage in their
    /// own units. An improvement over the original (whose movie leaves the gaps); 16:9, 16:10 and 4:3 take the other
    /// branch and are left as they are, unless the talk has only a part of the screen (<see cref="ClientLeft"/>).
    /// </summary>
    void FitLetterbox(double stageW)
    {
        if (!(clientLeft > 0) && !(ClientHeight * 1.6 < ClientWidth && (double)ClientHeight / ClientWidth <= 0.5)) return;
        var container = Host.Get(Host.Entity, "m_container");
        foreach (var name in LetterboxBars)
        {
            if (Host.Get(Host.Get(container, name), "instance") is not AsDisplayObject bar || bar.Parent is not { } parent) continue;
            var (left, _) = parent.GlobalToLocal(0, 0);
            var (right, _) = parent.GlobalToLocal(stageW, 0);
            Host.Set(bar, "x", left);
            Host.Set(bar, "width", right - left);
        }
    }
    static readonly string[] LetterboxBars = { "m_upperCut", "m_lowerCut" };

    /// <summary>vfunc_28 (:269).</summary>
    public override bool OnCallback(string name, object[] args)
    {
        switch (name.ToLowerInvariant())
        {
            case "onloadcomplete":
                loaded = true;
                ShowCurrent();                  // UITalkManager FUN_141b204d0
                LoadComplete?.Invoke();         // then OpenPendingDialogs (:276-279)
                return true;
            case "onclosecomplete":
                closing = false;
                CloseComplete?.Invoke();
                return true;
            case "ontalkcomplete":
                talkComplete = true;
                if (!showingPage) ApplyBufferedNext();      // from inside setScript the page is not up yet: OnServerPage spends it
                return true;
            case "onend":
                Message(1);
                return true;
            case "onnext":
                Message(0x493e2);
                return true;
            case "onmoviecomplete":
                talkComplete = true;
                Message(0x493e2);
                return true;
            case "onselect":
                if (clickPicked) return true;
                if (args.Length > 0)
                {
                    int index = Rt.ToInt32(args[0]);
                    if (index != -1) component?.Select(index);
                }
                return true;
        }
        return false;
    }

    /// <summary>The keys vfunc_13 (:243) takes while the window is up.</summary>
    public enum TalkKey { Next, End, Up, Down }

    /// <summary>
    /// Whether the open talk takes a key press ahead of the build palette. The key walk (UISwfEntityManager::FUN_1422d1c20,
    /// uiswfentitymanager.cpp:296-357) asks each layer's entities from the tail, and both the talk (UITalkCinematic) and the
    /// palette (UIUGCCubePaletteDialog) are in layer 4; the talk opens after the palette, so it is asked first, and a non-zero
    /// vfunc_13 (@0x141b1a3b0, uitalkcinematic.cpp:243-270) stops the walk: the next key (IsNextKeyPressed, action 0x493e2,
    /// Space in DefaultKey.xml) advances the talk and never reaches the palette's place key (FUN_140eee630, Space 0x39).
    /// <paramref name="next"/> is a press of the key the key table binds to 0x493e2; <paramref name="talkKey"/> the end and
    /// focus keys of the same handler (Esc, the cancel action, the arrow keys, the move up and down actions). Keys the
    /// talk does not read (the digits, E, R and the rest) go on to the palette.
    /// </summary>
    public static bool TakesKeyBeforePalette(bool talkOpen, bool next, TalkKey? talkKey) => talkOpen && (next || talkKey != null);

    /// <summary>The pad's d-pad up and down keys (NiInputGamePad buttons 0x92 and 0x93), the fixed rows of vfunc_13 (:243).</summary>
    public const int PadUpKey = 0x92, PadDownKey = 0x93;

    /// <summary>
    /// vfunc_13's pad rows (uitalkcinematic.cpp:243-270) for the pad key <paramref name="id"/> pressed this frame: the d-pad
    /// 0x92 and 0x93 (WasKeyPressed, fixed) or a pad key the key table binds to the move up or down action 0x30d41 or 0x30d42
    /// (the left stick in the xbox preset, IsActionKeyPressed). Null when it is neither. 0 B.
    /// </summary>
    public static TalkKey? PadKeyOf(int id, KeyTable keys)
    {
        long action = keys?.GetKeyAction(id) ?? 0;
        if (id == PadUpKey || action == KeyTable.MoveUpAction) return TalkKey.Up;
        if (id == PadDownKey || action == KeyTable.MoveDownAction) return TalkKey.Down;
        return null;
    }

    /// <summary>
    /// vfunc_13 (:243): the next key (action 0x493e2) is 0x493e2; action 0x49409 or Esc is 1 (end); the up keys (0x79,
    /// action 0x30d41, 0x92) and down keys (0x7e, action 0x30d42, 0x93) move the choice focus.
    /// </summary>
    public void Key(TalkKey key) => Message(key switch
    {
        TalkKey.Next => 0x493e2, TalkKey.End => 1, TalkKey.Up => 0x79, _ => 0x7e,
    });

    /// <summary>
    /// FUN_141b1bce0 (:533): nothing before the load or a page; a next while the page is still typing skips the typing
    /// (SkipTalk: onSkip and the s_nextKey sound); nothing while the entity's canNext is false; else the component's
    /// vfunc_2.
    /// </summary>
    void Message(int msg)
    {
        if (!loaded || shown == null) return;
        if (!talkComplete && msg == 0x493e2)
        {
            if (Host.Entity == null) return;             // SkipTalk (uitalkcinematic.cpp:501-502): nothing without the entity
            if (Native == null) Host.Invoke("onSkip");
            PlaySystemSound?.Invoke(NextKeySound);       // SkipTalk (uitalkcinematic.cpp:504-505)
            if (Native != null) Native.Skip(); else SkipRewardReveal();
            return;
        }
        if (Host.Entity == null) return;
        if (!CanNext) return;   // a press in a screen effect's fade is dropped, not kept
        if (msg == 0x493e2 && pending && Ahead() == null)
        {
            bufferedNext = true;                         // DELIBERATE DEPARTURE (bufferedNext): the client drops it
            return;
        }
        component?.Message(msg);
    }

    void MoveFocus(int step)
    {
        if (Native != null) Native.MoveFocus(step); else Host.Invoke(step < 0 ? "onFocusUp" : "onFocusDown");
    }

    bool CanNext => Native != null ? Native.CanNext : Rt.ToBoolean(Host.Invoke("canNext"));

    /// <summary>
    /// DELIBERATE DEPARTURE (choice keys): the number keys 1 to 9 pick the choice of that place on a choice page (CSelectableDistractor,
    /// CCustomSelectableDistractor, CSelectableTalk; uitalkcinematic.cpp:711-714). The client reads only Esc, the next key and the
    /// focus keys (vfunc_13, :243-270), so a choice took the arrows and Space, or a double click (TalkScript.handleDistractorDbClick).
    /// The press focuses that choice in the list (m_distGroup.setSelectedButtonByIndex, m_distractorIndex, as onPressKeyDown does)
    /// and then goes as a next key (<see cref="Message"/>): the same checks, sound and onSelect as the arrows and Space. Nothing
    /// changes on the screen beyond what those keys show. True when the open page is a choice page (the key is taken, so the
    /// quick slot of the same key does not also fire); a press while the page still types, or past the last choice, picks nothing.
    /// </summary>
    public bool ChoiceKey(int number)
    {
        if (!loaded || shown == null || Host.Entity == null || component is not { IsChoice: true }) return false;
        if (talkComplete && number >= 1 && number <= ShownChoiceCount()) PickChoice(number - 1);
        return true;
    }

    /// <summary>The talk movie's script panel (TalkCinematic.script, m_container.m_script: the TalkScript), which holds the choice
    /// list m_distGroup.</summary>
    object ScriptPanel() => Host.Get(Host.Entity, "script");

    /// <summary>How many choices the keys can pick, 0 for none.</summary>
    int ShownChoiceCount()
    {
        if (Native != null) return Native.PickCount;
        return Host.GetSlot(ScriptPanel(), "m_distGroup") is { } group ? Rt.ToInt32(Host.Get(group, "length")) : 0;
    }

    /// <summary>Focuses the choice at place <paramref name="at"/> of the list as TalkScript.onPressKeyDown does (the group's
    /// selection, m_distractorIndex = that button's m_index) and sends it as a next key (<see cref="Message"/>). Nothing, and
    /// false, while the next key would be dropped (the entity's canNext false in a screen fade) or the shown page has already
    /// sent its request (more requests out than pages shown ahead): the focus does not move to a choice that is not picked. On
    /// a page shown ahead, with only the requests for the pages before it out, the pick is kept as a next key is.</summary>
    bool PickChoice(int at)
    {
        if (Host.Entity == null || inFlight > predicted.Count || !CanNext) return false;
        if (Native != null) Native.FocusChoice(at);
        else
        {
            var script = ScriptPanel();
            var group = Host.GetSlot(script, "m_distGroup");
            Host.Invoke(group, "setSelectedButtonByIndex", at);
            var button = Host.Invoke(group, "getButtonAt", at);
            Host.SetSlot(script, "m_distractorIndex", button != null ? Host.Get(button, "m_index") : at);
        }
        Message(0x493e2);
        return true;
    }

    /// <summary>The shown page's choice went by a single click: the double click's own onSelect (handleDistractorDbClick) that
    /// follows is dropped, as the custom pick (SendCustomSelect) has no pending guard of its own.</summary>
    bool clickPicked;

    /// <summary>Option "Single-click talk choices" ([ui] talk_single_click, off by default): when true, one click on a choice picks it.</summary>
    public Func<bool> SingleClickChoices = () => false;

    /// <summary>
    /// DELIBERATE DEPARTURE (single-click choices, an option, off by default): the client picks a choice on a double click only
    /// (TalkScript.appendDistractor adds handleDistractorClick, which only focuses, and handleDistractorDbClick, which calls onSelect).
    /// With the option on, a click on a choice of the shown page, once the page is typed, picks it as the number key of its place
    /// does (<see cref="PickChoice"/>): one pick per page, and the double click's own onSelect that follows sends nothing more
    /// (<see cref="clickPicked"/>). Added after setScript, when appendDistractor has made the buttons. The option is read again
    /// on each click, so turning it off on an open choice page gives the double click back at once; turning it on takes effect
    /// on the next choice page (off adds no listener). A click the page cannot take (a fade, a request in flight) picks nothing
    /// and leaves the page open to the next pick.
    /// </summary>
    void HookSingleClickChoices(TalkContent page)
    {
        clickPicked = false;
        if (Native != null || component is not { IsChoice: true } || SingleClickChoices?.Invoke() != true) return;   // the native window calls ChoiceClicked itself
        var script = ScriptPanel();
        var group = Host.GetSlot(script, "m_distGroup");
        if (group == null) return;
        int count = Rt.ToInt32(Host.Get(group, "length"));
        for (int i = 0; i < count; i++)
        {
            int at = i;
            var button = Host.Invoke(group, "getButtonAt", at);
            if (button == null) continue;
            Host.Invoke(button, "addEventListener", "click", (Func<object[], object>)(_ =>
            {
                if (ReferenceEquals(shown, page)) ChoiceClicked(at);
                return null;
            }), false, 0, false);
        }
    }

    /// <summary>A choice of the shown page was clicked: picked with the option <see cref="SingleClickChoices"/> on, or when the
    /// window has no other way to pick (<paramref name="always"/>: a tap). True when the pick went out.</summary>
    public bool ChoiceClicked(int at, bool always = false)
    {
        if (shown == null || !loaded || !talkComplete || clickPicked || component is not { IsChoice: true }) return false;
        if (!always && SingleClickChoices?.Invoke() != true || !PickChoice(at)) return false;
        clickPicked = true;
        return true;
    }

    /// <summary>
    /// DELIBERATE DEPARTURE (reward skip): a reward page's talk is complete only when its reward clip (TalkScriptReward:
    /// talk_movie_reward, the maid ones) reaches the frame that stops it and dispatches playButton (frame 59, about a second;
    /// TalkScript.onButtonPlay then calls OnTalkComplete), and TalkCinematic.onSkip is empty, so the next key only played its
    /// sound meanwhile. Here that press runs the clip to that frame: each frame on the way runs its script (the reward items
    /// come in), and the talk completes; the next press acts on the page as before. A clip not yet started by
    /// onScriptComplete is left alone.
    /// </summary>
    void SkipRewardReveal()
    {
        var script = Host.Invoke(Host.Get(Host.Entity, "m_container"), "getChildByName", "m_script");
        if (Host.Get(script, "m_container") is not AsContainer box) return;
        for (int i = 0; i < box.numChildren; i++)
        {
            if (box.getChildAt(i) is not AsMovieClip clip || !clip.isPlaying || !IsRewardClip(clip)) continue;
            while (!talkComplete && clip.currentFrame < clip.totalFrames) clip.gotoAndStop(clip.currentFrame + 1);
            return;
        }
    }

    bool IsRewardClip(AsMovieClip clip)
    {
        for (var c = Host.RT.ClassOf(clip); c != null; c = c.Super)
            if (c.LocalName == "TalkScriptReward") return true;
        return false;
    }

    /// <summary>The page a next on the shown page leads to, when it can be shown ahead (<see cref="PredictNext"/>): a plain next page,
    /// fully shown, while every request out is for a page shown ahead and fewer than <see cref="MaxAhead"/> are out.</summary>
    PagePrediction? Ahead() =>
        PredictNext != null && Talking && loaded && talkComplete && shown != null && component is { IsNext: true }
        && predicted.Count == inFlight && inFlight < MaxAhead && ScriptId >= 0 && Page >= 0
            ? PredictNext(ScriptId, Page) : null;

    /// <summary>
    /// ShowPage (:430): with the movie loaded and the last page typed, the component for the button set (CreateComponent,
    /// :700), the page (the illust FUN_141b1bfe0, the image plate SetImagePlate, the component's vfunc_5) to setScript, and
    /// the page's voice at the npc.
    /// </summary>
    bool ShowPage(TalkContent content)
    {
        if (content == null || !loaded || !talkComplete) return false;
        if (Host.Entity == null) return false;
        content = Worded(content);
        shown = content;
        taken = null;
        talkComplete = false;
        SetComponent(CreateComponent(ButtonSet));
        if (component == null) return false;
        PageStarted?.Invoke();
        var page = new TalkPage { ImagePlate = content.ImagePlate };   // SetImagePlate (:640)
        (page.Left, page.Right) = Faces(content);
        component.Fill(page);
        showingPage = true;
        try
        {
            if (Native != null) Native.SetPage(page);
            else Host.Invoke("setScript", MoviePage(page));
            HookSingleClickChoices(content);
            if (!string.IsNullOrEmpty(content.Voice)) PlayVoice?.Invoke(content.Voice);
            PageTextShown?.Invoke(lastSpeaker, content.Script);
        }
        finally { showingPage = false; }
        return true;
    }

    /// <summary>The page with the maid words of its text and answers replaced, as the components' vfunc_5 do when a page is shown (the
    /// maid's record may have changed since the page was built); the page itself when there is nothing to replace.</summary>
    TalkContent Worded(TalkContent content)
    {
        if (MaidWords == null) return content;
        string script = content.SpeakerNpc == 0 && content.MyTalk == 0 && content.OtherNpcTalk == 0 && TalkNpcIsMaid() ? MaidWords(content.Script) : content.Script;
        var answers = content.Distractors;
        for (int i = 0; i < answers.Count; i++)
        {
            string text = MaidWords(answers[i].Text);
            if (text == answers[i].Text) continue;
            if (ReferenceEquals(answers, content.Distractors)) answers = new(answers);
            answers[i] = (text, answers[i].HasGoto);
        }
        return script == content.Script && ReferenceEquals(answers, content.Distractors) ? content : content.With(script, answers);
    }

    /// <summary>
    /// ModifyScript (@0x141b1a8e0, :326): with a page shown, the movie loaded and the page typed, "modifyScript" with the page's
    /// illust (the current content's, FUN_141b1bfe0) and the new script; the sound is the voice at the talk npc. The manufacture
    /// dialog's maid lines (UIManufactureDialog) go through it, and the server's NpcTalk mode 4, whose illust name replaces the page's
    /// illust (<paramref name="illustName"/>, :326-362). False when nothing was shown.
    /// </summary>
    public bool ModifyScript(string script, string sound, string illustName = null)
    {
        if (shown == null || !loaded || !talkComplete) return false;
        if (Host?.Entity == null) return false;
        // uitalkcinematic.cpp:341-346: the packet's illust name replaces the page's illust, on the left and speaking
        var (left, right) = string.IsNullOrEmpty(illustName) ? Faces(shown) : (new TalkFace(IllustPath(illustName), true), null);
        if (Native != null) Native.SetText(script ?? "", left, right);
        else
        {
            var page = Host.Obj();
            SetIllust(page, left, right);
            Host.Set(page, "script", Enlarged(script ?? ""));
            Host.Invoke("modifyScript", page);
        }
        if (!string.IsNullOrEmpty(sound)) PlayVoice?.Invoke(sound);
        PageTextShown?.Invoke(lastSpeaker, script ?? "");
        return true;
    }

    /// <summary>
    /// ShowRewardPage (@0x141b1ac40, uitalkcinematic.cpp:365-395): with a page shown and the movie loaded, invokes "modifyReward"
    /// with title, meso, exp, merat, and reward1..N item slots ("&lt;type name&gt;_&lt;i&gt;", icon type 0x11, tooltip flags 0x800).
    /// Used by UIRouletteDialog on multi-spin rewards (uirewardnotify.cpp:969).
    /// </summary>
    public bool ShowRewardPage(IReadOnlyList<Item> items, string title, uint meso = 0, uint exp = 0, long merat = 0)
    {
        if (shown == null || !loaded) return false;
        if (Host?.Entity == null) return false;
        var reward = new TalkPageReward { Title = title ?? "" };
        reward.Gain(TalkGain.Meso, (int)meso);
        reward.Gain(TalkGain.Exp, (int)exp);
        reward.Gain(TalkGain.Merat, (double)merat);
        KeepReward(reward, items);
        return true;
    }

    /// <summary>The items as slots "&lt;type name&gt;_&lt;i&gt;" (0x11, 0x800), and the reward to the window ("modifyReward").</summary>
    void KeepReward(TalkPageReward reward, IReadOnlyList<Item> items)
    {
        for (int i = 0; i < (items?.Count ?? 0); i++)
        {
            string key = $"{TypeName}_{i}";
            ItemSlot(items[i], key);
            reward.Items.Add(key);
        }
        if (Native != null) Native.KeepReward(reward);
        else Host.Invoke("modifyReward", MovieReward(reward));
    }

    /// <summary>PlayFireworkEffect (@0x141b1be50, :555): the movie's "onFireworkEffect" (the enchant success, uiitemenchantdialog.cpp:772).</summary>
    public bool PlayFireworkEffect()
    {
        if (Host?.Entity == null) return false;
        if (Native != null) Native.PlayFirework(); else Host.Invoke("onFireworkEffect");
        return true;
    }

    /// <summary>
    /// ShowMaidRewardPage (@0x141b1b000, :397): with a page shown, the movie loaded and at least one item, "modifyReward" with
    /// the title, mood, affinityExp, maidJackpot and reward1.. = the items as slots "&lt;type name&gt;_&lt;i&gt;" (0x11, 0x800).
    /// </summary>
    public bool ShowMaidRewardPage(IReadOnlyList<Item> items, string title, string mood, string affinityExp, bool jackpot)
    {
        if (shown == null || !loaded || items == null || items.Count == 0) return false;
        if (Host?.Entity == null) return false;
        KeepReward(new TalkPageReward { Title = title ?? "", Mood = mood ?? "", Affinity = affinityExp ?? "", Jackpot = jackpot }, items);
        return true;
    }

    /// <summary>Option "Fast talk" ([ui] talk_fast, off by default): <see cref="FrameSpeed"/> and <see cref="Hold"/>.</summary>
    public Func<bool> FastTalk = () => false;

    /// <summary>The "hide" label plays (<see cref="Hide"/> until OnCloseComplete).</summary>
    bool closing;

    /// <summary>How fast the open and the close play with the option on: twice the movie's rate.</summary>
    public const double FastTalkSpeed = 2;

    /// <summary>
    /// DELIBERATE DEPARTURE (fast talk, an option, off by default): the movie's frame rate multiplier the host's view plays it at.
    /// The client plays the open ("show", 29 frames to onShowScript's OnLoadComplete) and the close ("hide", 15 frames to
    /// OnCloseComplete) at the movie's 60 fps; with the option on both play at <see cref="FastTalkSpeed"/> times that. The pages
    /// themselves (typing, fades, the reward reveal) keep the movie's rate.
    /// </summary>
    public double FrameSpeed => Host?.Entity != null && (closing || !loaded) && FastTalk?.Invoke() == true ? FastTalkSpeed : 1;

    /// <summary>How long the action key is held before the first page it moves on, and the time between pages after it.</summary>
    public const double HoldDelay = 0.4, HoldRepeat = 0.25;

    double held;

    /// <summary>AutoPressActionKeyDuration (clientconstants.h:805, +0xe0f8), in seconds: the time between two next keys of a held key.</summary>
    public double AutoPressSeconds { get; init; } = 0.5;

    // m_nextKeyTimer: the time since its last Init or passed Check. A new one has m_nLast 0, so its first Check passes
    double sinceAutoPress = double.PositiveInfinity;

    /// <summary>
    /// The action key each frame, with its state and the frame's real time: UITalkCinematic::IsNextKeyPressed (@0x141b1c530,
    /// uitalkcinematic.cpp:644-657). While the key is down, m_nextKeyTimer.Check(<see cref="AutoPressSeconds"/>) gives one more next
    /// each time it passes, on every page as a press does (<see cref="Message"/>); a frame with the key up starts it again (Init).
    /// The key that opened the talk and is still down passes the first Check, which the load drops.
    /// DELIBERATE DEPARTURE (fast talk, an option, off by default): with the option on this takes the place of that repeat. A key
    /// held for <see cref="HoldDelay"/> presses next once every <see cref="HoldRepeat"/> while the shown page is a plain next
    /// page whose next page is plain too (the host's <see cref="PredictNext"/>, the script's NextPageIsPlain): a press while it
    /// types shows it out, a press on it shown out goes on. It stops on a choice, a reward, a page with a screen effect, the last
    /// page and a page the server decides (no prediction); a release starts the delay again.
    /// </summary>
    public void Hold(bool down, double seconds)
    {
        if (!down || !Talking) { ReleaseHold(); return; }
        if (FastTalk?.Invoke() != true)
        {
            held = 0;
            sinceAutoPress += seconds;
            if (sinceAutoPress < AutoPressSeconds) return;
            sinceAutoPress = 0;
            // the client drops a next while the answer is out (m_nPending); a repeat is not kept as a press is (bufferedNext)
            if (!(talkComplete && pending && Ahead() == null)) Key(TalkKey.Next);
            return;
        }
        sinceAutoPress = 0;
        held += seconds;
        if (held < HoldDelay) return;
        // one long frame (a hitch) sends one next, never a burst of them on the frames after
        held = Math.Min(held - HoldRepeat, HoldDelay - HoldRepeat);
        if (HoldGoesOn()) Key(TalkKey.Next);
    }

    /// <summary>The held key let go: a key up, a close, a talk ui.</summary>
    public void ReleaseHold() => held = sinceAutoPress = 0;

    /// <summary>Whether the host's action key counts as held for <see cref="Hold"/>: the game window active (a focus loss lets go,
    /// the pad's key too), the talk's keys open (<see cref="KeysOpen"/>), no text typed and no field move cover up.</summary>
    public static bool HoldKeyDown(bool appActive, bool keysOpen, bool typing, bool coverUp, bool keyDown) =>
        appActive && keysOpen && !typing && !coverUp && keyDown;

    /// <summary>Whether the added talk keys (the number keys, the held key of fast talk) reach the talk: as the client's key walk
    /// (UISwfEntityManager::FUN_1422d1c20) gives a key to a visible entity only, after the message box layer, the talk window is
    /// shown and no cutscene covers it, no modal message box is up (nor its key still down), no input block (typing game,
    /// instrument ensemble, a text field, the field move cover) or photo mode holds the keys, and the player is alive.</summary>
    public static bool KeysOpen(bool viewShown, bool inCutScene, bool messageBox, bool inputBlocked, bool photoMode, bool dead) =>
        viewShown && !inCutScene && !messageBox && !inputBlocked && !photoMode && !dead;

    bool HoldGoesOn() =>
        Talking && loaded && shown is { OpenTalkReward: false, ScreenEffectMovie.Length: 0 } && component is { IsNext: true }
        && (talkComplete ? Ahead() != null : PredictNext != null && PredictNext(ScriptId, Page) != null);

    /// <summary>FUN_141b1b8b0 (:477): the state reset and the entity's "hide" (gotoAndPlay, asmovieclip.cpp:111).</summary>
    void Hide()
    {
        shown = null;
        talkComplete = true;
        loaded = false;
        SetComponent(null);
        ReleaseHold();
        closing = Host?.Entity != null;
        if (Host?.Entity != null && Native != null) Native.Close();
        else if (Host?.Entity != null) Host.Invoke(Host.Entity, "gotoAndPlay", (object)"hide");
        else CloseComplete?.Invoke();
    }

    /// <summary>
    /// FUN_141b1bfe0 (:585), the page's illust: the content's left / right illusts (speaking = the speaker's), else myTalk,
    /// else the content's illust on the left, else otherNpcTalk on the right, else (no speaker npc or the talk npc) the
    /// talk npc's illust on the left; all speaking. The npc preview dialog case (FUN_141b213c0) is not a plain talk.
    /// </summary>
    (TalkFace? Left, TalkFace? Right) Faces(TalkContent c)
    {
        TalkFace? left = null, right = null;
        if (c.LeftIllust.Length != 0 || c.RightIllust.Length != 0)
        {
            left = new(IllustPath(c.LeftIllust), c.LeftIllust == c.SpeakerIllust);
            right = new(IllustPath(c.RightIllust), c.RightIllust == c.SpeakerIllust);
        }
        else if (c.MyTalk != 0) { }
        else if (c.Illust.Length != 0) return (new(IllustPath(c.Illust), true), null);
        else if (c.OtherNpcTalk != 0) return (null, new(IllustPath(NpcIllust(c.OtherNpcTalk)), true));
        else if (c.SpeakerNpc == 0 || c.SpeakerNpc == TalkNpcId) return (new(IllustPath(NpcIllust(TalkNpcId)), true), null);
        if (c.MyTalk == 2) left = PlayerFace();
        else if (c.MyTalk != 0) right = PlayerFace();
        return (left, right);
    }

    /// <summary>
    /// FUN_141b1c720 (uitalkcinematic.cpp:674-699): a myTalk page's local player illust, left (myTalk 2) or right, speaking. With the
    /// feature or the option off its name is empty, which still replaces the side (the client sets the member to "").
    /// </summary>
    TalkFace PlayerFace()
    {
        string name = PlayerIllustName();
        return new(name.Length != 0 ? IllustPath(name) : "", true);
    }

    /// <summary>GetIllustPath (:664): FUN_140cc2c70 (commonresource.cpp:58, ILLUST_PATH + name + ".dds"), "empty" when the file is not there.</summary>
    public string IllustPath(string name)
    {
        if (string.IsNullOrEmpty(name)) return "empty";
        var path = Model.Tables.CommonResource("ILLUST_PATH") + name + ".dds";
        return FileExists(path) ? path : "empty";
    }

    // ---- the page as the movie takes it

    void SetIllust(AsObject page, TalkFace? left, TalkFace? right)
    {
        var illust = Host.Obj();
        if (left is { } l) { Host.Set(illust, "lNpc", l.Picture); Host.Set(illust, "lNpcSpeak", l.Speaks); }
        if (right is { } r) { Host.Set(illust, "rNpc", r.Picture); Host.Set(illust, "rNpcSpeak", r.Speaks); }
        Host.Set(page, "illust", illust);
    }

    /// <summary>
    /// The words for the movie at the size the player chose. The movie puts the choices and the reward below the lines it measures, so
    /// the words have to have that size when it measures them: enlarged only where they are drawn, they lose their last lines. The
    /// size they grow from is the movie's own, the largest whose line fits a row.
    /// </summary>
    string Enlarged(string script)
    {
        if (Host.FindNamed("typingText") is not AsObject typing || Host.Get(typing, "textField") is not AsTextField field) return script;
        int percent = TextPercent();
        field.HasChosenSize = percent > TextSizePolicy.DefaultPercent;
        if (!field.HasChosenSize) return script;
        double size = field.FontSize;
        while (size > 1 && TextMeasure.LineHeight(field.FontClass, size, field.Leading) > TalkWindow.RowHeight + 0.01) size--;
        return TextSizePolicy.Enlarge(script, percent, size);
    }

    AsObject MoviePage(TalkPage p)
    {
        var h = Host;
        var page = h.Obj();
        SetIllust(page, p.Left, p.Right);
        h.Set(page, "imagePlate", p.ImagePlate);
        h.Set(page, "npc", p.Npc);
        h.Set(page, "script", Enlarged(p.Script));
        h.Set(page, "movie", p.Movie);
        if (p.Fade is { } f) h.Set(page, "screenEffect", h.Obj(("movie", f.Movie), ("action", f.Action), ("value", f.Value)));
        if (p.Reward != null) h.Set(page, "reward", MovieReward(p.Reward));
        if (p.Choices != null)
        {
            var list = new List<object>(p.Choices.Count);
            foreach (var c in p.Choices) list.Add(h.Obj(("iconClass", c.Icon), ("text", c.Text)));
            h.Set(page, "distractor", new AsArray(h.RT, list));
        }
        if (p.Button != null) h.Set(page, "button", p.Button);
        return page;
    }

    AsObject MovieReward(TalkPageReward r)
    {
        var h = Host;
        var reward = h.Obj();
        h.Set(reward, "title", r.Title);
        foreach (var (gain, amount) in r.Gains) h.Set(reward, GainMember(gain), amount);
        if (r.Mood != null) h.Set(reward, "mood", r.Mood);
        if (r.Affinity != null) h.Set(reward, "affinityExp", r.Affinity);
        if (r.Jackpot is { } jackpot) h.Set(reward, "maidJackpot", jackpot ? 1 : 0);
        for (int i = 0; i < r.Items.Count; i++) if (r.Items[i] != null) h.Set(reward, $"reward{i + 1}", r.Items[i]);
        return reward;
    }

    static string GainMember(TalkGain gain) => gain switch
    {
        TalkGain.Exp => "exp", TalkGain.Meso => "meso", TalkGain.Karma => "karma", TalkGain.Lu => "lu", TalkGain.GuildExp => "guildExp",
        TalkGain.GuildFund => "guildFund", TalkGain.Fame => "famePoint", _ => "merat",
    };

    // ---- UITalkManager -----------------------------------------------------------------------------------------------

    /// <summary>
    /// FUN_141b204d0 (:1542) after the load and on the server's mode 2 (:1010): ShowCurrentPage (:1636) shows the page
    /// (a page past the script's end shows nothing and counts as shown), and when ShowPage fails (not loaded, the last
    /// page still typing, no component) the talk ends (SendNpcTalkMode0); then nothing is pending and the talk npc's
    /// emoticon is told (<see cref="PageShown"/>, :1562-1565).
    /// </summary>
    public bool ShowCurrent()
    {
        if (Content != null && !ShowPage(Content))
        {
            EndTalk();
            return false;
        }
        PageShown?.Invoke();
        return true;
    }

    /// <summary>The server's mode 2 (:1003): the next page and its button set, shown.</summary>
    public bool OnServerPage(TalkContent content, int buttonSet) => OnServerPage(content, buttonSet, -1, -1);

    /// <summary>
    /// The server's mode 2 (:1003) for page <paramref name="page"/> of script <paramref name="scriptId"/>: shown, then a next kept
    /// while it was on its way (<see cref="bufferedNext"/>). DELIBERATE DEPARTURE (<see cref="PredictNext"/>): when the oldest request
    /// out was for a page shown ahead, the answer is checked against it: the same page (script, index, button set, talk type,
    /// quest, text) changes nothing, so the page does not show twice and its voice does not play again; another page drops every page shown
    /// ahead and the server's page replaces the one shown.
    /// </summary>
    public bool OnServerPage(TalkContent content, int buttonSet, int scriptId, int page)
    {
        if (inFlight > 0) inFlight--;
        if (predicted.Count > 0)
        {
            var p = predicted.Dequeue();
            // quest scripts share their ids (100 / 200 / 300), so the page's quest and text are compared too
            if (p.ScriptId == scriptId && p.Page == page && p.ButtonSet == buttonSet && p.Flags == Flags
                && content != null && p.Content.QuestId == content.QuestId && p.Content.Script == content.Script)
            {
                ApplyBufferedNext();     // a slot is open again: the kept press is spent now, not when every answer is in
                return true;
            }
            // the requests still out stay counted: their answers are on the wire and the server moves on by them
            predicted.Clear();
            bufferedNext = false;
            talkComplete = true;        // the page shown ahead gives way at once, typed or not
        }
        Content = content;
        ButtonSet = buttonSet;
        ScriptId = scriptId;
        Page = page;
        if (!ShowCurrent()) return false;
        ApplyBufferedNext();
        return true;
    }

    /// <summary>
    /// The kept next (<see cref="bufferedNext"/>) once a request can go (nothing on its way, or the next page can be shown ahead) and the
    /// page is shown out: it goes on from a plain next
    /// page. This build's typing ends by itself (TypingText.start calls onTalkComplete at once; the page reports it when its show
    /// is done, OnTalkComplete), and a press before that only skips a typing that is not there (SkipTalk's onSkip is empty), so
    /// the kept press waits for the report instead of being spent on it. A choice, accept, complete, close or reward page waits
    /// for a press made on it.
    /// </summary>
    void ApplyBufferedNext()
    {
        if (!bufferedNext || !talkComplete || pending && Ahead() == null) return;
        bufferedNext = false;
        if (component is not { IsNext: true } || shown is not { OpenTalkReward: false }) return;
        Message(0x493e2);
    }

    /// <summary>Every page shown ahead and the kept next dropped; nothing on its way.</summary>
    void ClearAhead()
    {
        inFlight = 0;
        predicted.Clear();
        bufferedNext = false;
    }

    /// <summary>
    /// The server's page is past the script's end: ShowCurrentPage (:1636) shows nothing and returns 1, so FUN_141b204d0 (:1561) still
    /// clears m_nPending and tells the npc's emoticon; the window keeps its page and its Next works again.
    /// </summary>
    public void OnServerPagePastEnd()
    {
        ClearAhead();
        PageShown?.Invoke();
    }

    /// <summary>The server's mode 0 (:1030): the talk is over (ResetTalk).</summary>
    public void OnServerEnd()
    {
        Talking = false;
        ResetTalk();
    }

    /// <summary>
    /// ShowCurrentPage (:1636-1663) with no script and a talk ui to open: CNpc::OpenTalkUi, then FUN_141b1b8b0 (:477) hides the
    /// window. Unlike ResetTalk this sends nothing and does not end the talk: the talk ui's close sends NpcTalk 0.
    /// </summary>
    public void HideForTalkUi()
    {
        Talking = false;
        ClearAhead();
        Content = null;
        Hide();
    }

    /// <summary>SendNpcTalkMode0 (:1439): only while talking; the request, then ResetTalk.</summary>
    public void EndTalk()
    {
        if (!Talking) return;
        Talking = false;
        ClearAhead();
        SendEnd?.Invoke();
        ResetTalk();
    }

    /// <summary>CUgcSignCinematicComponent::vfunc_2 after the base (:1027-1050): mode 2, then with the plot known to the field
    /// RequestCube 5 for the plot's owner, else 2 (a player with no home also sends a random 0 to 2). The boundary mark hide before it
    /// (FUN_1410ccc00(plot, 0, 0), :1025) is the plot marks' own, not drawn here.</summary>
    void UgcSignNext()
    {
        RequestNext(0);
        int plot = UgcSignPlot();
        if (!UgcSignPlotKnown(plot)) return;
        if (UgcSignPlotOwner(plot) == OwnAccount()) SendUgcSign?.Invoke(5, plot, 0);
        else SendUgcSign?.Invoke(2, plot, HasNoHome() ? UgcSignRandom() : 0);
    }

    /// <summary>
    /// SendNpcTalkMode2 (:1666): one request until the answer shows its page (m_nPending). A plain next (CNext,
    /// <paramref name="plain"/>) whose page the local script decides shows that page right after the request (DELIBERATE
    /// DEPARTURE, <see cref="PredictNext"/>), after the send so the page left stops its voice first.
    /// </summary>
    void RequestNext(int pick, bool plain = false)
    {
        var ahead = plain ? Ahead() : null;
        if (pending && ahead == null) return;
        int sent = ++inFlight;
        bufferedNext = false;           // this press goes out itself; a kept one is never spent on top of it
        SendNext?.Invoke(pick);
        if (ahead is not { } p || inFlight != sent || !Talking || !loaded || !talkComplete || Host?.Entity == null) return;
        Content = p.Content;
        ButtonSet = p.ButtonSet;
        if (!ShowPage(p.Content)) { EndTalk(); return; }
        ScriptId = p.ScriptId;
        Page = p.Page;
        predicted.Enqueue(p);
        PageShown?.Invoke();
    }

    /// <summary>ResetTalk (:1507): the window hides (FUN_141b1b8b0), the npc's end sound, the talk state cleared.</summary>
    void ResetTalk()
    {
        Hide();
        TalkReset?.Invoke();
        Talking = false;
        Content = null;
        ClearAhead();
        ScriptId = Page = -1;
        Reward.Clear();                 // m_reward.FUN_141b1dbd0 (:1537)
    }

    // ---- the cinematic components (cinematiccomponent.cpp) -----------------------------------------------------------

    /// <summary>m_spComponent's assignment: the component it held is released (its dtor runs; only CChangeJob's has a body).</summary>
    void SetComponent(Component next)
    {
        var old = component;
        component = next;
        if (old != null && old != next) old.Release();
    }

    /// <summary>
    /// GetLowerCutGlobalY @0x141b1d3d0 (uitalkcinematic.cpp:731): -1 without the entity, else the movie's getLowerCutGlobalY.
    /// UIJobChangeDialog::vfunc_43 places itself above that line.
    /// </summary>
    public int GetLowerCutGlobalY()
    {
        if (Host?.Entity == null) return -1;
        return Native != null ? (int)Native.LowerCutY : (int)Rt.ToUint32(Host.Invoke("getLowerCutGlobalY"));
    }

    /// <summary>GetIllustGlobalX @0x141b1d460 (uitalkcinematic.cpp:739): -1 without the entity, else the movie's getIllustGlobalX.
    /// UIMaidDialog::vfunc_43 places itself left of it.</summary>
    public int GetIllustGlobalX()
    {
        if (Host?.Entity == null) return -1;
        return Native != null ? (int)Native.IllustX : (int)Rt.ToUint32(Host.Invoke("getIllustGlobalX"));
    }

    /// <summary>
    /// The vfunc_43 of the limit break (uiunlimitedenchantdialog.cpp:202), enchant transform (uiitemenchanttransformdialog.cpp:127) and
    /// wedding invitation, guest and hall reservation windows (uiweddinginvitationdialog.cpp:138, uiweddingguestdialog.cpp:162,
    /// uiweddinghallreservationdialog.cpp:171): with the talk window's lower cut line and illustration x (the line and illustX - 0x50 not -1: the client tests the difference), the entity
    /// aligned vfunc_2(5, illustX - 0x50, line - GetHeightCeil + yAdd); else vfunc_2(1, 0, 0). The treasure map dialog
    /// (uiitemtreasuremapdialog.cpp:111) is the one with a yAdd (0x46).
    /// </summary>
    public static void PlaceBesideTalk(UiHost host, int lowerCutY, int illustX, int yAdd = 0)
    {
        if (host?.Entity == null) return;
        int x = illustX - 0x50;
        if (lowerCutY != -1 && x != -1)
        {
            int height = (int)Math.Ceiling(Rt.ToNumber(host.Get(host.Entity, "height")));
            host.Align(host.Entity, 5, x, lowerCutY - height + yAdd);
            return;
        }
        host.Align(host.Entity, 1, 0, 0);
    }

    /// <summary>
    /// CreateComponent (:700): 6 CQuestAccept, 7 CQuestComplete, 8 CQuestProgress, 4 CNext, 3 CClose, 9
    /// CSelectableDistractor, 5 CSelectableTalk, 13 CPaneltyResolve (uitalkcinematic.cpp:716), 14 CTakeBoat (:718), 18 CHomeDoctor (:717),
    /// 1 CEmpty (:722), 10 CSelectableBeauty (:714, the distractor list), 17 CRouletteSkip (:721, CClose with its own button),
    /// 19 CCustomSelectableDistractor (:711), 15 CSellUGCMap (:719), 16 CRoulette (:720) and 11 CChangeJob (:713), 12 CUgcSign (:715) and 2 CStop (:709) here. An unknown
    /// set ends the talk (SendNpcTalkMode0).
    /// </summary>
    Component CreateComponent(int set)
    {
        switch (set)
        {
            case 6: return new Component(this, Component.Kind.QuestAccept);
            case 7: return new Component(this, Component.Kind.QuestComplete);
            case 8: return new Component(this, Component.Kind.QuestProgress);
            case 4: return new Component(this, Component.Kind.Next);
            case 3: return new Component(this, Component.Kind.Close);
            case 9: return new Component(this, Component.Kind.SelectableDistractor);
            case 5: return new Component(this, Component.Kind.SelectableTalk);
            case 14: return new Component(this, Component.Kind.TakeBoat);
            case 13: return new Component(this, Component.Kind.ResolvePenalty);
            case 18: return new Component(this, Component.Kind.HomeDoctor);    // uitalkcinematic.cpp:717
            case 1: return new Component(this, Component.Kind.Empty);           // :722
            case 10: return new Component(this, Component.Kind.SelectableDistractor);   // :714, CSelectableBeauty forwards all to the distractor (cinematiccomponent.cpp:769-773)
            case 17: return new Component(this, Component.Kind.RouletteSkip);   // :721
            case 16: return new Component(this, Component.Kind.Roulette);       // :720
            case 19: return new Component(this, Component.Kind.CustomSelectable);   // :711
            case 15: return new Component(this, Component.Kind.SellUgcMap);     // :719
            case 11: return new Component(this, Component.Kind.ChangeJob);      // :713
            case 12: return new Component(this, Component.Kind.UgcSign);        // :715
            case 2: return new Component(this, Component.Kind.Stop);            // :709
        }
        EndTalk();
        return null;
    }

    /// <summary>
    /// CQuestAcceptCinematicComponent::vfunc_2 (cinematiccomponent.cpp:533): nothing for a quest already active; a quest with
    /// unrequire groups (m_require.m_unrequireGroup) first asks with a type 1 box of s_alliance_quest_unreq_group_warn
    /// (:540-547) and accepts only on its first button (OnMsgBoxResult, :561: any other button ends the talk with
    /// SendNpcTalkMode0); else SendQuestAccept at once. DELIBERATE DEPARTURE: the client sends the accept of an answer given
    /// after the talk ended (:577 checks no talk); here such an answer does nothing, as the npc is no longer talked to.
    /// </summary>
    void QuestAccept(TalkContent c)
    {
        if (IsQuestActive(c.QuestId)) return;
        int quest = c.QuestId;
        bool redirect = c.Redirect != 0;
        if (QuestOf(quest) != null && HasUnrequireGroup(quest))
        {
            ShowBox(MessageBoxQueue.CreateWithCallback(MessageBoxData.CommonByKey("s_alliance_quest_unreq_group_warn") ?? "", 1, (button, _) =>
            {
                if (!Talking) return true;
                if (button != 0) EndTalk();
                else SendAccept(quest, redirect);
                return true;
            }));
            return;
        }
        SendAccept(quest, redirect);
    }

    /// <summary>SendQuestAccept (:577): Quest mode 2, then NpcTalk mode 7 for a redirect the quest allows, else mode 2 of the talk.</summary>
    void SendAccept(int quest, bool redirect)
    {
        SendQuestAccept?.Invoke(quest, TalkNpcId);
        if (redirect && AcceptRedirects(quest)) { SendQuestRedirect?.Invoke(quest, 2); return; }
        RequestNext(0);
    }

    /// <summary>CQuestCompleteCinematicComponent::vfunc_2 (:630): nothing for an unknown or rewarded quest; else Quest mode 4
    /// (quest, npc, choice 0; the global client's 0x1408fc100 sends the item picked from the quest's selectedItem rows, which no quest
    /// of its data has, so 0 there too), then (no redirect) mode 2 of the talk.</summary>
    void QuestComplete(TalkContent c)
    {
        if (QuestOf(c.QuestId) == null) return;
        if (IsQuestRewarded(c.QuestId)) return;
        SendQuestComplete?.Invoke(c.QuestId, TalkNpcId, 0);
        if (c.Redirect != 0 && CompleteRedirectTo(c.QuestId) is var next and not 0) { SendQuestRedirect?.Invoke(next, 0); return; }
        RequestNext(0);
    }

    static string Num(long v) => NumberText.Group(v.ToString(System.Globalization.CultureInfo.InvariantCulture));   // FUN_1409404f0

    string ItemSlot(Item item, string key)
    {
        if (item == null) return null;
        Model.ItemSlots[key] = new ItemInfoSlot(key, item, 0, 0x11, 0x800);   // CreateItemInfoSlot(key, item, 0, 0x11, 0x800)
        return key;
    }

    /// <summary>The affinity line (:386-397): the gain (0x7c2), after a jackpot the maid's level too (0x7c3); "" for an npc that is no maid.</summary>
    internal string AffinityLine(int gain, bool jackpot)
    {
        if (TalkMaid() is not { } maid) return "";
        string line = Ms2.Quest.ClientFormat.Format(Common("s_manufacture_cinematic_affinity"), gain);
        return jackpot ? line + " " + Ms2.Quest.ClientFormat.Format(Common("s_manufacture_cinematic_affinity_grade_up"), maid.Level) : line;
    }

    /// <summary>
    /// FillTalkReward (:353): with the page's openTalkReward, a "reward" of what the talk handed out: title
    /// s_talk_reward_title (0x94b), "exp" the merat, "meso", "mood" (title s_manufacture_cinematic_title 0x7c1;
    /// s_manufacture_cinematic_mood_plus / _minus 0x7c4 / 0x7c5 with the value), "affinityExp" of a maid (0x7c2, with 0x7c3 of the maid's level after a jackpot),
    /// and reward1.. the items as slots "&lt;type name&gt;_&lt;n&gt;"; then the data is cleared. True when anything was shown.
    /// </summary>
    bool FillTalkReward(TalkPage page)
    {
        if (shown == null || !shown.OpenTalkReward) return false;
        bool any = false;
        var reward = new TalkPageReward { Title = Common("s_talk_reward_title") };
        if (Reward.Merat != 0) { any = true; reward.Gain(TalkGain.Exp, Num(Reward.Merat)); }
        if (Reward.Meso != 0) { any = true; reward.Gain(TalkGain.Meso, Num(Reward.Meso)); }
        if (Reward.Exp != 0)
        {
            reward.Title = Common("s_manufacture_cinematic_title");
            any = true;
            string mood = "";
            if (Reward.Exp > 0) mood = Ms2.Quest.ClientFormat.Format(Common("s_manufacture_cinematic_mood_plus"), Reward.Exp);
            else if (Reward.Exp < 0) mood = Ms2.Quest.ClientFormat.Format(Common("s_manufacture_cinematic_mood_minus"), Math.Abs(Reward.Exp));
            reward.Mood = mood;
        }
        if (Reward.Affinity != 0)
        {
            reward.Title = Common("s_manufacture_cinematic_title");
            any = true;
            reward.Affinity = AffinityLine(Reward.Affinity, Reward.Jackpot);
        }
        for (int i = 0; i < Reward.Items.Count; i++)
        {
            any = true;
            string key = $"{TypeName}_{i + 1}";
            ItemSlot(Reward.Items[i], key);
            reward.Items.Add(key);
        }
        if (any)
        {
            page.Reward = reward;
            taken = new();
            taken.Add(Reward);
        }
        Reward.Clear();
        return any;
    }

    /// <summary>
    /// CQuestCompleteCinematicComponent::vfunc_5 (:664): "reward" titled s_quest_talk_reward_title (0x5d7) with exp and meso
    /// (with separators), karma, lu, guildExp, guildFund, famePoint when not 0, the items (FillRewardItems :333: slots
    /// "&lt;type name&gt;_&lt;i&gt;" as reward&lt;i+1&gt;), then the button s_quest_talk_complete (0x5d4).
    /// </summary>
    void FillQuestReward(TalkPage page, int questId)
    {
        if (RewardOfQuest(questId) is not { } reward) return;
        page.Reward = reward;
        page.Button = Button("s_quest_talk_complete");
    }

    TalkPageReward RewardOfQuest(int questId)
    {
        var r = QuestRewardOf(questId);
        if (r == null) return null;
        var reward = new TalkPageReward { Title = Common("s_quest_talk_reward_title") };
        if (r.Exp != 0) reward.Gain(TalkGain.Exp, Num(r.Exp));
        if (r.Meso != 0) reward.Gain(TalkGain.Meso, Num(r.Meso));
        if (r.Karma != 0) reward.Gain(TalkGain.Karma, (double)r.Karma);
        if (r.Lu != 0) reward.Gain(TalkGain.Lu, (double)r.Lu);
        if (r.GuildExp != 0) reward.Gain(TalkGain.GuildExp, (double)r.GuildExp);
        if (r.GuildFund != 0) reward.Gain(TalkGain.GuildFund, (double)r.GuildFund);
        if (r.FamePoint != 0) reward.Gain(TalkGain.Fame, r.FamePoint);
        // :692: the choice rewards with an item that suits the player's job group (FUN_140748050, ItemLimit::IsJobRecommended; the
        // global client, GMS2 @0x1408fc490, asks only for the rows of its job list),
        // then the guild coins (:697) as the coin item with its rank as the rarity (GetItemRank) and the coins as the count
        var items = r.ChoiceRewards.Where((x, i) => x.ItemId != 0 && Model.Tables.Items.Reward(x.ItemId) is { } d
                                                    && (i < r.ForEveryone || d.IsJobRecommended(Model.Player.JobGroup))).ToList();
        if (r.GuildCoin != 0) items.Add((GuildCoinItem, Model.Tables.Items.Get(GuildCoinItem)?.Rank ?? 0, r.GuildCoin));
        for (int i = 0; i < items.Count; i++)      // FillRewardItems (:333)
        {
            var (id, rarity, count) = items[i];
            var item = Item.Create(Model.Tables.Items, id, rarity);
            if (item == null) { reward.Items.Add(null); continue; }
            item.SetCountClamped(count);
            string key = $"{TypeName}_{i}";
            ItemSlot(item, key);
            reward.Items.Add(key);
        }
        return reward;
    }

    /// <summary>A quest of the talk for a window that shows its name and its state apart, null for an unknown one. The words behind
    /// the name are those of the choice list's own text.</summary>
    TalkQuest QuestShown(int quest, int state)
    {
        if (QuestOf(quest) is not { } e) return null;
        string words = Ms2.Quest.ClientFormat.Format(Common("s_quest_distactor_quest_name"), "", Common(StateKey(state)), e.Level).Trim().Trim('(', ')', '\uff08', '\uff09');
        return new TalkQuest(e.Name, state switch
        {
            0x5db => TalkQuestState.Complete, 0x5da => TalkQuestState.InProgress, 0x5d9 or 0x5dc => TalkQuestState.Available, _ => TalkQuestState.NotYet,
        }, words);
    }

    /// <summary>The texts of the shown page's choice list (a live run logs them): the select list or a page's distractors; empty on a page without one.</summary>
    public IReadOnlyList<string> ShownChoices { get; private set; } = Array.Empty<string>();
    /// <summary>The text of the shown page (a live run logs it); empty without one.</summary>
    public string ShownText => shown?.Script ?? "";

    /// <summary>
    /// CSelectableTalkCinematicComponent::vfunc_5 (:849), the choice list: with flag 0x20 the choices of the npc's pick talk
    /// (<see cref="PickTalkChoices"/>, talk_icon_distractor, :861-880); with flag 4 each quest of the talk with its
    /// state's icon (talk_icon_quest_complete / _progress / _accept, plus the kind suffix) and s_quest_distactor_quest_name
    /// (name, state string, level); with flag 1 the job choice (talk_icon_job, the npc's action name from string table 0xe,
    /// common 0x62d when it has none; this is the shop / bank / function entry, :912-920); with flag 2 the talk choice
    /// (talk_icon_distractor, s_action_talk_normal_cinematic 0x62e).
    /// </summary>
    void FillTalkChoices(TalkPage page)
    {
        var list = new List<TalkChoice>();
        var texts = new List<string>();
        foreach (var kind in ChoiceOrder(Flags))
        {
            if (kind == ChoiceKind.Pick)
            {
                foreach (string t in PickTalkChoices?.Invoke() ?? Array.Empty<string>())
                {
                    list.Add(new TalkChoice("talk_icon_distractor", t));
                    texts.Add(t);
                }
            }
            else if (kind == ChoiceKind.Quest)
            {
                foreach (int q in QuestIds)
                {
                    int state = QuestStateString(q);
                    if (state == 0x5dc) state = 0x5d9;
                    string icon = state switch
                    {
                        0x5db => "talk_icon_quest_complete",
                        0x5da => "talk_icon_quest_progress",
                        0x5d9 => "talk_icon_quest_accept",
                        _ => "talk_icon_quest_progress",
                    };
                    var e = QuestOf(q);
                    if (e == null) continue;
                    string text = Ms2.Quest.ClientFormat.Format(Common("s_quest_distactor_quest_name"), e.Name, Common(StateKey(state)), e.Level);
                    list.Add(new TalkChoice(icon + e.IconSuffix, text, QuestShown(q, state)));
                    texts.Add(text);
                }
            }
            else if (kind == ChoiceKind.Job) { string t = JobChoiceText(); list.Add(new TalkChoice("talk_icon_job", t)); texts.Add(t); }
            else { string t = Common("s_action_talk_normal_cinematic"); list.Add(new TalkChoice("talk_icon_distractor", t)); texts.Add(t); }
        }
        ShownChoices = texts;
        page.Choices = list;
    }

    /// <summary>The kinds of entry in the select list (CSelectableTalkCinematicComponent::vfunc_5).</summary>
    public enum ChoiceKind { Pick, Quest, Job, Talk }

    /// <summary>The choices of the talk npc's pick talk (GetNpcPickTalk(npc, 0), its first content's m_distractors), for flag 0x20.</summary>
    public Func<IReadOnlyList<string>> PickTalkChoices { get; init; }

    /// <summary>The select list's order for a talk type (vfunc_5 :849-930): the pick talk's choices (flag 0x20), the quests (flag 4), the job choice (flag 1), the talk (flag 2).</summary>
    public static IReadOnlyList<ChoiceKind> ChoiceOrder(int flags)
    {
        var order = new List<ChoiceKind>(4);
        if ((flags & 0x20) != 0) order.Add(ChoiceKind.Pick);
        if ((flags & 4) != 0) order.Add(ChoiceKind.Quest);
        if ((flags & 1) != 0) order.Add(ChoiceKind.Job);
        if ((flags & 2) != 0) order.Add(ChoiceKind.Talk);
        return order;
    }

    /// <summary>The job choice's text (vfunc_5 :912-920): the npc's action name (string table 0xe), common 0x62d when empty.</summary>
    public static string JobChoiceText(GameTables tables, int npcId)
    {
        string text = tables.StringTableText(0xe, npcId);
        return text.Length != 0 ? text : tables.Common(0x62d) ?? "";
    }

    string JobChoiceText() => JobChoiceText(Model.Tables, TalkNpcId);

    /// <summary>The common string keys of the quest states 0x5d8-0x5dc (commonstringtable.cpp:3109).</summary>
    static string StateKey(int id) => id switch
    {
        0x5d8 => "s_quest_state_init", 0x5d9 => "s_quest_state_beginAble", 0x5da => "s_quest_state_progress",
        0x5db => "s_quest_state_completeAble", 0x5dc => "s_quest_state_complete", _ => "",
    };

    /// <summary>
    /// CLua::CalcResolvePaneltyPrice (luautil.cpp:686): the lua calcResolvePaneltyPrice(level, count, shadow) of
    /// Data/lua/Precompiled.m2d (the same in both data sets), (int) of its first result. The count is not read; shadow 0 is
    /// floor(p + 0.5), shadow 1 floor(p * 1.1 + 0.5), p = 2.7296 * level ^ 2 + -12.841 * level + 262.03; any other shadow
    /// returns nothing, which reads as 0.
    /// </summary>
    public static int ResolvePenaltyPrice(int level, int shadow)
    {
        double p = 2.7296 * Math.Pow(level, 2) + -12.841 * level + 262.03;
        return shadow switch
        {
            0 => (int)Math.Floor(p + 0.5),
            1 => (int)Math.Floor(p * 1.1 + 0.5),
            _ => 0,
        };
    }

    /// <summary>GetStringCommon: a common string (the titles; GameStrings.Common puts in the $key:N$ key names).</summary>
    string Common(string key) => Model.Tables.Common(key) ?? "";

    /// <summary>
    /// FUN_14107dfa0 (@0x14107dfa0, cinematiccomponent.cpp:418-430), the talk page's button text: the common string with its
    /// key names put in (ReplaceValueWords), then the keys it names swapped for the key table's bindings. With the game pad
    /// option on (GetGamepadState, <see cref="KeyTable.PromptPriority"/> 2) the name of Esc (key 1) becomes the pad's cancel
    /// key (GetActionKeyName(0x49409, 2)); the name of Space (key 0x39) becomes the next key's binding at that priority
    /// (GetActionKeyName(0x493e2, 0 or 2)), so a rebound next key or the mouse preset's shows too. The table is the game's
    /// (GetKeyTable(), <see cref="KeyTable.Game"/>): the talk window's own model holds an empty one; a test's model table
    /// stands in when no game table is set.
    /// </summary>
    string Button(string key)
    {
        string text = Common(key);
        var keys = KeyTable.Game ?? Model.Keys;
        if (text.Length == 0) return text;
        int priority = KeyTable.PromptPriority;
        string confirm = keys.GetKeyName(1), next = keys.GetKeyName(0x39);
        if (priority == 2 && confirm.Length != 0) text = text.Replace(confirm, keys.GetActionKeyName(KeyTable.CancelAction, 2));
        if (next.Length != 0) text = text.Replace(next, keys.GetActionKeyName(KeyTable.InteractAction, priority));
        return text;
    }

    sealed class Component
    {
        public enum Kind { Next, Close, SelectableDistractor, SelectableTalk, QuestAccept, QuestComplete, QuestProgress, TakeBoat, ResolvePenalty, HomeDoctor, Empty, RouletteSkip, Roulette, CustomSelectable, SellUgcMap, ChangeJob, UgcSign, Stop }
        readonly TalkCinematicController owner;
        readonly Kind kind;
        bool started;            // m_nStarted
        bool reward;             // m_nReward (CNext / CClose: FillTalkReward showed something)
        bool sent;               // CRouletteCinematicComponent m_nSent

        public Component(TalkCinematicController owner, Kind kind) { this.owner = owner; this.kind = kind; }

        /// <summary>CNextCinematicComponent: a plain next, the only page a kept or ahead next goes on from.</summary>
        public bool IsNext => kind == Kind.Next;

        /// <summary>A choice page: the components whose next picks the focused choice (CDistractor::vfunc_2, :497).</summary>
        public bool IsChoice => kind is Kind.SelectableDistractor or Kind.CustomSelectable or Kind.SelectableTalk;

        /// <summary>
        /// vfunc_5. CCinematicComponent's (:297): "npc" (no speaker npc, myTalk or otherNpcTalk: FUN_1401aa6a0 of the talk
        /// npc; an npc spawned offline has no owner, vfunc_128), "script", "movie" and, when the page has a screen effect movie,
        /// "screenEffect" { movie, action, value } (:323-328). Then CNext (:453) button 0x5d5,
        /// CClose (:484) 0x5d6, CSelectableDistractor (:731) the "distractor" list (CDistractor::vfunc_6 :512, icon
        /// talk_icon_distractor) and 0x5d5 when a choice has a goto, else 0x5d6. 0x5d5 / 0x5d6 are s_quest_talk_progress /
        /// s_quest_talk_end (commonstringtable.cpp:3106). The talk rewards (FillTalkReward) need the server's reward packets.
        /// </summary>
        public void Fill(TalkPage page)
        {
            var c = owner.shown;
            string npc = c.SpeakerNpc != 0 ? owner.NpcName(c.SpeakerNpc)
                : c.MyTalk != 0 ? owner.PlayerName()
                : c.OtherNpcTalk != 0 ? owner.NpcName(c.OtherNpcTalk)
                : owner.TalkNpcIsMaid() ? owner.MaidName() : owner.NpcName(owner.TalkNpcId);
            owner.lastSpeaker = npc ?? "";
            page.Npc = npc;
            page.Script = c.Script;
            page.Movie = c.MovieFile;
            if (Ms2.Ui.Accessibility.FlashLimiter.ClampCinematicScreenEffect(
                    c.ScreenEffectMovie, c.ScreenEffectAction, c.ScreenEffectValue,
                    owner.ReduceFlashing?.Invoke() == true, out var fxMovie, out var fxAction, out var fxValue))
                page.Fade = new(fxMovie, fxAction, (uint)fxValue);
            (page.At, page.Count) = (c.Page, c.Pages);
            bool quest = owner.Native?.ShowsQuest == true && c.QuestId != 0;
            if (quest) page.Quest = owner.QuestShown(c.QuestId, owner.QuestStateString(c.QuestId));
            owner.ShownChoices = Array.Empty<string>();
            switch (kind)
            {
                case Kind.Next:                 // :453
                    reward = owner.FillTalkReward(page);
                    page.Button = owner.Button("s_quest_talk_progress");
                    page.Turns = true;
                    break;
                case Kind.Close:                // :484; CQuestProgress has no vfunc_5 of its own
                case Kind.QuestProgress:
                    reward = owner.FillTalkReward(page);
                    page.Button = owner.Button("s_quest_talk_end");
                    page.OnlyNext = kind == Kind.QuestProgress;
                    break;
                case Kind.TakeBoat:             // :1170, 0x669 s_take_boat_accept
                    page.Button = owner.Button("s_take_boat_accept");
                    break;
                case Kind.ResolvePenalty:       // :1100, 0x66a s_resolve_panelty_accept
                case Kind.HomeDoctor:           // CHomeDoctorCinematicComponent::vfunc_5 (:1137), the same 0x66a
                    page.Button = owner.Button("s_resolve_panelty_accept");
                    break;
                case Kind.Empty:                // CEmpty::vfunc_5 (:1257) is the base alone: no button
                    break;
                case Kind.RouletteSkip:         // :1241, CClose's page with 0x66d s_roulette_talk_skip
                    reward = owner.FillTalkReward(page);
                    page.Button = owner.Button("s_roulette_talk_skip");
                    break;
                case Kind.Roulette:             // :1229, 0x66c s_roulette_accept
                    page.Button = owner.Button("s_roulette_accept");
                    break;
                case Kind.SellUgcMap:           // :1199, 0x66b
                    page.Button = owner.Button("s_sell_ugc_map_accept");
                    break;
                case Kind.ChangeJob:            // CChangeJobComponent::vfunc_5 @0x141080890 (:1004-1008), 0x668
                    page.Button = owner.Button("s_changejob_accept");
                    break;
                case Kind.QuestAccept:          // :557, 0x5d3
                    // the client shows what a quest gives only where it is completed
                    if (quest && owner.RewardOfQuest(c.QuestId) is { } gives)
                    {
                        gives.Ahead = true;
                        page.Reward = gives;
                    }
                    page.Button = owner.Button("s_quest_talk_accept");
                    break;
                case Kind.UgcSign:              // CUgcSignCinematicComponent::vfunc_5 @0x141080c20 (:1056-1060), the same 0x5d3
                    page.Button = owner.Button("s_quest_talk_accept");
                    break;
                case Kind.Stop:                 // CStopCinematicComponent::vfunc_5 @0x141081980 (:1274-1278), 0x958
                    page.Button = owner.Button("s_itemenchant_cinematic_btn");
                    break;
                case Kind.QuestComplete:        // :664
                    owner.FillQuestReward(page, c.QuestId);
                    break;
                case Kind.SelectableTalk:       // :849
                    owner.FillTalkChoices(page);
                    page.Button = owner.Button("s_quest_talk_progress");
                    break;
                case Kind.SelectableDistractor:
                case Kind.CustomSelectable:     // inherits CSelectableDistractor::vfunc_5 (:725)
                {
                    var list = new List<TalkChoice>();
                    var texts = new List<string>();
                    bool anyGoto = false;
                    foreach (var (text, hasGoto) in c.Distractors)
                    {
                        list.Add(new("talk_icon_distractor", text));
                        texts.Add(text);
                        anyGoto |= hasGoto;
                    }
                    owner.ShownChoices = texts;
                    page.Choices = list;
                    page.Button = owner.Button(anyGoto ? "s_quest_talk_progress" : "s_quest_talk_end");
                    break;
                }
            }
        }

        /// <summary>
        /// vfunc_2. CCinematicComponent's (:275): one next per page (m_nStarted), 1 ends the talk (SendNpcTalkMode0), 0x79 /
        /// 0x7e move the focus. Then a next: CNext (:437) and CClose (:466) request mode 2 with 0; CDistractor (:497)
        /// picks the focused choice (SelectOption: onSelect, which calls back OnSelect with its index).
        /// </summary>
        public void Message(int msg)
        {
            if (kind == Kind.Empty) return;     // CEmpty::vfunc_2 (:1253): returns 1 for every message, so not even Esc ends the talk
            if (kind == Kind.Roulette)
            {
                // CRouletteCinematicComponent::vfunc_2 (:1212-1220) skips the base: Esc and the focus keys do nothing; the next with the dialog up
                // sends BonusGame 2 and then mode 2, once
                if (msg == 0x493e2 && !sent && owner.RouletteDialogOpen())
                {
                    owner.SendBonusSpin?.Invoke();
                    owner.RequestNext(0);
                    sent = true;
                }
                return;
            }
            if (kind == Kind.ChangeJob) { ChangeJobMessage(msg); return; }     // CChangeJobComponent::vfunc_2 skips the base (:966)
            if (kind == Kind.QuestProgress)
            {
                // CQuestProgressCinematicComponent::vfunc_2 (:604) skips the base: nothing once started (it never sets the
                // flag), and a next requests mode 2, Quest mode 0x12 first for a quest whose m_318.m_0 is set (:611). The
                // client's mode 2 goes once until the answer (m_nPending), but its 0x12 goes on every next; here a next while
                // the mode 2 is pending sends nothing, so Space and the button in one press cannot send 0x12 twice.
                if (started || msg != 0x493e2 || owner.pending) return;
                if (owner.Content is { } pc && owner.QuestOf(pc.QuestId) != null && owner.HasSummonPortal(pc.QuestId)) owner.SendQuestProgress?.Invoke(pc.QuestId);
                owner.RequestNext(0);
                return;
            }
            if (msg == 0x493e2)
            {
                if (started) return;
                started = true;
            }
            if (msg == 1) { owner.EndTalk(); return; }
            if (msg == 0x79) { owner.MoveFocus(-1); return; }
            if (msg == 0x7e) { owner.MoveFocus(1); return; }
            if (msg != 0x493e2) return;
            switch (kind)
            {
                case Kind.SelectableDistractor:
                case Kind.CustomSelectable:
                case Kind.SelectableTalk:
                    owner.PlaySystemSound?.Invoke(NextKeySound);    // CDistractor (:502)
                    if (owner.Native != null) owner.Native.PickFocused();
                    else owner.Host.Invoke("onSelect");     // CDistractor (:497): SelectOption
                    break;
                case Kind.SellUgcMap:
                    // CSellUGCMapCinematicComponent::vfunc_2 (:1180-1195), after the base: no home shows the 0x6bf notice, else the
                    // dialog 0x4e82 toggles; mode 2 follows either way.
                    if (owner.HasNoHome()) owner.SystemNotice?.Invoke(0x6bf);
                    else owner.ToggleSellUgcMapDialog?.Invoke();
                    owner.RequestNext(0);
                    break;
                case Kind.Close:
                case Kind.RouletteSkip:         // inherits CClose::vfunc_2
                    if (reward) owner.PlaySystemSound?.Invoke(GetItemSound);    // :472
                    // :466: FUN_141b213c0 (the npc preview) is not a plain talk, so mode 2
                    owner.RequestNext(0);
                    break;
                case Kind.UgcSign:
                    owner.UgcSignNext();
                    break;
                case Kind.Stop:                 // CStopCinematicComponent::vfunc_2 (:1265-1270): the base alone
                    break;
                case Kind.QuestAccept:
                    owner.QuestAccept(owner.shown);
                    break;
                case Kind.QuestComplete:
                    owner.QuestComplete(owner.shown);
                    break;
                case Kind.TakeBoat:
                    // CTakeBoatCinematicComponent::vfunc_2 (:1150-1164), after the base: no local player returns 0 (the talk
                    // only runs with one). SetSubScene(0x620001d) first (:1157): the talk window closes, then mode 2 (m_nPending)
                    // and the TakeBoat packet, once per page (m_nStarted).
                    owner.loaded = false;                       // UITalkCinematic::vfunc_3: m_nLoaded = 0
                    owner.LeaveForField?.Invoke();
                    owner.RequestNext(0);
                    owner.SendTakeBoat?.Invoke(owner.TalkNpcId);
                    break;
                case Kind.ResolvePenalty:
                    // CPaneltyResolveCinematicComponent::vfunc_2 (:1068-1092), after the base: with a RevivalConfirm count, too
                    // little meso for the price shows 0x34 s_err_lack_meso, else ResolvePenalty goes with the sound; no count
                    // shows 0x79 s_err_job_no_penalty. Mode 2 follows in every case.
                    if (owner.RevivalConfirmCount() != 0)
                    {
                        if (owner.Meso() < ResolvePenaltyPrice((ushort)owner.PlayerLevel(), owner.ShadowContinent()))
                            owner.SystemNotice?.Invoke(0x34);
                        else
                        {
                            owner.SendResolvePenalty?.Invoke(owner.TalkNpcId);
                            owner.PlaySystemSound?.Invoke("PC_cure_deadPanelty");
                        }
                    }
                    else owner.SystemNotice?.Invoke(0x79);
                    owner.RequestNext(0);
                    break;
                case Kind.HomeDoctor:
                    // CHomeDoctorCinematicComponent::vfunc_2 (:1110-1131): the ResolvePenalty checks with the same price, but the
                    // send is RequestHomeDoctor with no body, and the talk resets instead of turning the page. The server takes
                    // the meso and answers HomeDoctor; the client only refuses when its wallet is short.
                    if (owner.RevivalConfirmCount() != 0)
                    {
                        if (owner.Meso() < ResolvePenaltyPrice((ushort)owner.PlayerLevel(), owner.ShadowContinent()))
                            owner.SystemNotice?.Invoke(0x34);
                        else
                        {
                            owner.SendHomeDoctor?.Invoke();
                            owner.PlaySystemSound?.Invoke("PC_cure_deadPanelty");
                        }
                    }
                    else owner.SystemNotice?.Invoke(0x79);
                    owner.ResetTalk();
                    break;
                default:
                    owner.PlaySystemSound?.Invoke(NextKeySound);                // CNext (:442)
                    if (reward) owner.PlaySystemSound?.Invoke(GetItemSound);    // :443-444
                    owner.RequestNext(0, plain: true);      // CNext (:437)
                    break;
            }
        }

        /// <summary>
        /// CChangeJobComponent::vfunc_2 @0x141080680 (cinematiccomponent.cpp:966-980), which skips the base: 1 ends the talk and
        /// closes the job change dialog; a next asks the confirm box (0x75 s_job_difficulty for a hard job, else 0x7cb
        /// s_cinematic_job_change, yes / no) when no box is shown, on every press. Other messages do nothing.
        /// </summary>
        void ChangeJobMessage(int msg)
        {
            if (msg == 1)
            {
                owner.EndTalk();
                owner.CloseJobChangeDialog?.Invoke();
                return;
            }
            if (msg != 0x493e2) return;
            bool hard = owner.JobChangeHard();
            if (!owner.BoxFree()) return;
            confirm = MessageBoxQueue.CreateWithCallback(MessageBoxData.Common(hard ? 0x75 : 0x7cb), 1, (button, _) =>
            {
                // OnMessage @0x141080780 (:984-1002): the box closes first (FUN_14151f200), so the talk's end below finds no box
                // to close; a box answered after this component left goes to nobody (the dtor took it back).
                confirm = null;
                owner.NextBox();
                if (released || button != 0) return false;
                owner.SendJobChange?.Invoke();
                owner.EndTalk();
                owner.CloseJobChangeDialog?.Invoke();
                return false;
            });
            owner.ShowBox(confirm);
        }

        bool released;
        /// <summary>The confirm box asked and not answered yet.</summary>
        MessageBoxData confirm;

        /// <summary>The component's dtor: CChangeJobComponent's (@0x141080610, :960-964) closes the confirm box and the job change
        /// dialog. The client's FUN_14151f460(1) closes every box, also another window's or an invitation's, which would then go
        /// unanswered. The other components' dtors only free their members.</summary>
        public void Release()
        {
            if (released) return;
            released = true;
            if (kind != Kind.ChangeJob) return;
            if (confirm != null) owner.CloseBox(confirm);
            confirm = null;
            owner.CloseJobChangeDialog?.Invoke();
        }

        /// <summary>vfunc_1: CSelectableDistractor (:722) requests mode 2 with the choice; the others do nothing (:281).</summary>
        public void Select(int index)
        {
            if (kind is Kind.SelectableDistractor or Kind.SelectableTalk) owner.RequestNext(index);   // :722, :781
            else if (kind == Kind.CustomSelectable) owner.SendCustomSelect?.Invoke(index);   // :754-758
        }
    }
}

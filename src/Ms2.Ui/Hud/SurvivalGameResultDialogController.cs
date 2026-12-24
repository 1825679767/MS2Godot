using Ms2.Avm2;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Quest;
using Ms2.Ui.Items;
using Ms2.Ui.Skills;

namespace Ms2.Ui.Hud;

/// <summary>
/// UISurvivalGameResultDialog (the restored client's survivalgameresultdialog.cpp, ported from the GMS 2019 client 0x899aa0-0x89b290;
/// UI id 0x4fc4, type name "SurvivalGameResultDialog", movie uisurvivalgameresultdialog): the Mushking Royale result window, opened
/// by the Survival packet's result mode 0x11 (MushkingUI::Result_Show). It shows the manager's kept result
/// (<see cref="MapleSurvivalManager.Result"/>): the headline by rank, the game record, the rating change, the hero, survival and
/// character level results and up to five reward items. Its exit button (the movie's popdown, then "OnExit") closes it and, unless
/// the watch button was used, leaves the game field (RequestMoveField 1); the watch button ("OnWatch") spectates the player's killer.
/// </summary>
public sealed class SurvivalGameResultDialogController : UiController
{
    public SurvivalGameResultDialogController(MapleSurvivalManager survival) => Survival = survival ?? new MapleSurvivalManager();

    public override string Movie => "uisurvivalgameresultdialog";
    /// <summary>The movie's own method (UISurvivalGameResultDialog's class adds setGameRecord).</summary>
    protected override string EntityMethod => "setGameRecord";
    public override string TypeName => Name;                 // GetTypeName (GMS 0x8999e0)
    public const string Name = "SurvivalGameResultDialog";
    public const int UiId = 0x4fc4;

    /// <summary>CanWatch (GMS 0x899b30): feature SurvivalObserver (KMS 162, GMS 0xb2).</summary>
    public const int ObserverFeature = 162;
    /// <summary>The notice of a refused watch button (its id is 0x30a in the global client, another text here).</summary>
    public const string ShutdownNoticeKey = "s_content_shutdown_notice";
    /// <summary>The rank bound of the "top n" headline (GMS constants +0x7ca4; the restore's kTopN).</summary>
    public const int TopN = 10;
    /// <summary>Reward slots under m_bottom.m_RewardItems (GMS 0x89af40: five, indexes 1..5; the movie names them m_slot1..5).</summary>
    public const int SlotCount = 5;

    /// <summary>The index of each field in the 16 result values (the restore's enum: the mode 0x11 handler GMS 0x6e3110 passes
    /// them to the setter 0x89b290; value 1 is dropped).</summary>
    public const int Result0 = 0, RatingBefore = 2, RatingAfter = 3, Record4 = 4, Rank = 5, Level0 = 6, LevelNow = 10, Result11 = 11,
        CharLevel = 12, HeroLevel = 13, Seconds = 14, Record15 = 15;

    public const string VictoryKey = "s_maple_survival_ui_result_message_victory", TopNKey = "s_maple_survival_ui_result_message_top_n",
        EtcKey = "s_maple_survival_ui_result_message_etc", DeltaUpKey = "s_maple_survival_ui_result_rating_delta_up",
        DeltaDownKey = "s_maple_survival_ui_result_rating_delta_down", GameFinishKey = "s_maple_survival_ui_observer_game_finish";

    public MapleSurvivalManager Survival { get; }

    /// <summary>GetStringCommonByKey.</summary>
    public Func<string, string> CommonByKey = _ => "";
    /// <summary>ShowSystemNotice(text, 1, 1).</summary>
    public Action<string> Notice = _ => { };
    /// <summary>CMapleSurvivalTable::Get (null: no rows).</summary>
    public Func<MapleSurvivalTable> Table = () => null;
    /// <summary>CFeatureManager::IsFeatureEnabled.</summary>
    public Func<int, bool> FeatureEnabled = _ => false;
    /// <summary>IsMapleSurvivalShutdown(3): the observer content switched off by a game event.</summary>
    public Func<bool> ObserverShutdown = () => false;
    /// <summary>WorldService::GetLocalPlayer != 0.</summary>
    public Func<bool> HasLocalPlayer = () => false;
    /// <summary>WorldService::GetFieldId.</summary>
    public Func<int> FieldId = () => 0;
    /// <summary>UISurvivalKillLogDialog::s_killerId: the character id of the player who killed the local player.</summary>
    public Func<long> KillerId = () => 0;
    /// <summary>OnWatch's sends: the kill log's SetVisiblePlayInfo(false), then SpectateMushtopia u8 0 + the killer id.</summary>
    public Action<long> Watch = _ => { };
    /// <summary>The kill log's SetVisiblePlayInfo(false), before the watch is sent.</summary>
    public Action HidePlayInfo = () => { };
    /// <summary>RequestMoveField u8 1 (leave the field).</summary>
    public Action Leave = () => { };
    /// <summary>
    /// The HUD windows under the result window, shown (true) or hidden (false). Show(bool) slot 8 (GMS 0x899ef0) hides them
    /// when the window shows: the main player info SetHideReason(8, false) (GMS id 0x4e60, RTTI UIMainPlayerInfo; KMS 0x4e5f),
    /// the game menu 0x4e28 and the quest guide 0x4e43 Show(false); vfunc_67 (GMS 0x899f60) shows the same three again before
    /// its leave check. The restore leaves this out (survivalgameresultdialog.cpp:201-202).
    /// </summary>
    public Action<bool> ShowHud = _ => { };
    /// <summary>The trigger timer (UITriggerTimerDialog 0x4e95) is open and shown: the field countdown, which the map's trigger
    /// keeps after the end and which draws over the result header.</summary>
    public Func<bool> CountdownShown = () => false;
    /// <summary>The trigger timer shown (true) or hidden (false). Chosen here: GMS slot 8 does not hide it (only the three windows
    /// of <see cref="ShowHud"/>); the result window hides an open countdown and shows it again on close.</summary>
    public Action<bool> ShowCountdown = _ => { };

    /// <summary>The session speaks the global client's protocol: its result window's own rules hold.</summary>
    public Func<bool> Gms2 = () => false;
    /// <summary>The observer content's shutdown notice (global common 0x30a).</summary>
    public Action ShutdownNotice = () => { };
    /// <summary>The own field is the squad field (map type 16).</summary>
    public Func<bool> SquadField = () => false;
    /// <summary>A party member is still in the game on this field (CPartyManager::FUN_141631dd0).</summary>
    public Func<bool> PartyMemberAlive = () => true;
    /// <summary>The winners' names joined by ", " (global GetWinnerNames @0x1405824a0).</summary>
    public Func<string> WinnerNames = () => "";
    string finishMessage = "";      // the squad's own win, in place of the headline

    /// <summary>The death effect of the global window (StartDeathEffect): the grey field until the window shows.</summary>
    public const string DeathEffect = "BG/weather/Eff_monochrome_03.xml";
    /// <summary>The client constants' own defaults: MapleSurvivalTopNRanking, MapleSurvivalResultDialogDelayTime (ms) and the leave wait
    /// of a squad without a living member (FinishObserverTime, ms).</summary>
    public const int DefaultDelayMs = 3000, SquadLeaveMs = 5000;

    /// <summary>GetTickCount in ms.</summary>
    public Func<long> NowMs = () => 0;
    /// <summary>The local player's IsDead.</summary>
    public Func<bool> OwnDead = () => false;
    /// <summary>MapleSurvivalTopNRanking: the last rank that gets the top n headline.</summary>
    public Func<int> TopNRanking = () => TopN;
    /// <summary>MapleSurvivalResultDialogDelayTime: how long the death effect holds the window back.</summary>
    public Func<int> ShowDelayMs = () => DefaultDelayMs;
    /// <summary>The window itself shown or hidden (slot 8 on the entity).</summary>
    public Action<bool> ShowWindow = _ => { };
    /// <summary>SetAreaEffectName: the field's area effect; null gives the field its own one back.</summary>
    public Action<string> AreaEffect = _ => { };
    /// <summary>UIDamageEffect FUN_141910660: the low health effect goes.</summary>
    public Action HideDamageEffect = () => { };

    long showAt, leaveAt;           // m_nShowTick with its flag, and the squad's leave timer (0: off)
    bool areaEffectOn;

    /// <summary>The death effect still holds the window back, for checks.</summary>
    public bool Delayed => showAt != 0;

    /// <summary>Global OnGameStart (@0x1407d0d50): the kept headline is dropped.</summary>
    public void OnGameStart() => finishMessage = "";

    /// <summary>Global OnGameFinish (@0x1407d0d70): on the squad field an own win makes "{names} wins!" the headline, of the open window
    /// at once; on any other survival field a notice names the last player.</summary>
    public void OnGameFinish(bool win)
    {
        if (!Gms2()) return;
        if (!SquadField()) { Notice(ClientFormat.Format(CommonByKey("s_maple_survival_finish") ?? "", WinnerNames())); return; }
        if (!win) return;
        HideDamageEffect();
        finishMessage = ClientFormat.Format(CommonByKey("s_maple_survival_squad_finish") ?? "", WinnerNames());
        if (Loaded) Host.Invoke(Host.Entity, "setGameMessage", finishMessage);
    }

    /// <summary>The buff icon's tooltip (global vfunc_45 @0x1407d00a0): the result's four exp bonuses that are not 0 (the pass's for
    /// kills and for time, an event's for kills and for time), one per line; nothing without one.</summary>
    public override IDictionary<string, object> GetTooltip(object[] args)
    {
        if (args is not { Length: > 0 } || Rt.ToString(args[0]) != "buffIcon" || Survival.Result is not { } res) return null;
        var lines = new List<string>();
        for (int i = 0; i < BuffKeys.Length && i < res.ResultFloats.Count; i++)
            if (res.ResultFloats[i] > 0f) lines.Add(ClientFormat.Format(CommonByKey(BuffKeys[i]) ?? "", res.ResultFloats[i]));
        if (lines.Count == 0) return null;
        var tip = AsTooltip.Text(string.Join("\n", lines));
        tip?.SetTooltipAlign(5);
        return tip;
    }
    static readonly string[] BuffKeys =
    {
        "s_maple_survival_pass_buff_improve_kill_exp", "s_maple_survival_pass_buff_improve_time_exp",
        "s_maple_survival_event_buff_improve_kill_exp", "s_maple_survival_event_buff_improve_time_exp",
    };

    readonly object[] slots = new object[SlotCount];
    readonly int[] itemIds = new int[SlotCount], ranks = new int[SlotCount];
    bool watching, pending;
    bool hudHidden, countdownHidden;       // slot 8's hide is on; the countdown was open and hidden by it
    int fieldId;

    /// <summary>m_bWatching: OnWatch closed the window (no leave).</summary>
    public bool Watching => watching;

    bool Loaded => Host?.Entity != null;

    /// <summary>CanWatch (GMS 0x899b30): the observer feature on and the observer content not shut down.</summary>
    public bool CanWatch() => FeatureEnabled(ObserverFeature) && !ObserverShutdown();

    /// <summary>
    /// OnLoadComplete (GMS 0x89af40, survivalgameresultdialog.cpp:117-149): the five reward slots of m_bottom.m_RewardItems, then
    /// initData({visibleWatchButton: CanWatch}), then the result kept for a load still running. (The close button bind finds no
    /// m_closeButton in this movie; its exit button is the movie's own.)
    /// </summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        leaveAt = 0;
        levelIconPlaced = false;
        var bottom = Host.Child("m_bottom");
        var items = bottom != null ? Host.Child("m_RewardItems", bottom) : Host.Child("m_RewardItems");
        for (int i = 0; i < SlotCount; i++)
        {
            slots[i] = items != null ? Host.Child("m_slot" + (i + 1), items) : null;
            if (slots[i] != null) HookTooltip(i);
        }
        Host.Invoke(Host.Entity, "initData", Host.Obj(("visibleWatchButton", (object)CanWatch())));
        if (pending)
        {
            pending = false;
            Populate();
        }
    }

    /// <summary>OnShow (GMS 0x89b290 with its caller 0x6e3110's open): the field id kept, watching cleared, then Populate. The
    /// open's Show(true) (slot 8, GMS 0x899ef0) hides the HUD under the window once per open (<see cref="ShowHud"/>, and the
    /// countdown, chosen here).</summary>
    public void Show()
    {
        fieldId = FieldId();
        watching = false;
        if (Gms2() && RankOf(Survival.Result) != 1)
        {
            // StartDeathEffect: anyone but the winner sees the grey field first
            ShowWindow(false);
            showAt = Math.Max(1, NowMs() + ShowDelayMs());
            areaEffectOn = true;
            AreaEffect(DeathEffect);
        }
        else ShowNow();
        Populate();
    }

    static int RankOf(SurvivalPacket result) => result != null && result.ResultValues.Count > Rank ? result.ResultValues[Rank] : 0;

    /// <summary>Slot 8 with true.</summary>
    void ShowNow()
    {
        showAt = 0;
        ShowWindow(true);
        if (!hudHidden)
        {
            hudHidden = true;
            ShowHud(false);
            countdownHidden = CountdownShown();
            if (countdownHidden) ShowCountdown(false);
        }
    }

    bool levelIconPlaced;
    /// <summary>The movie shows the level up icon 8 right of the level text's textWidth once its opening is over; a larger UI text size
    /// draws the text wider than that, so the icon moves on by the rest, once.</summary>
    void PlaceLevelIcon()
    {
        if (levelIconPlaced || Host.Child("m_bottom") is not { } bottom) return;
        if (Host.Child("m_svlLevelBuffUpIcon", bottom) is not { } icon || !Rt.ToBoolean(Host.Get(icon, "visible"))) return;
        levelIconPlaced = true;
        if (Host.Child("m_txtMapleSurvivalLevel", bottom) is not { } level) return;
        object field = Host.Get(level, "textField") ?? level;
        double more = Accessibility.DrawnText.Width(Host, field) - Rt.ToNumber(Host.Get(field, "textWidth"));
        if (more > 0) Host.Set(icon, "x", Rt.ToNumber(Host.Get(icon, "x")) + more);
    }

    /// <summary>Global vfunc_72 (each frame): the window shows when the death effect's time is over, the due squad timer closes it (and
    /// leaves the field), and on the squad field a fallen player whose party has nobody left alive gets that timer, with the watch
    /// button off.</summary>
    public void Tick()
    {
        if (!Loaded || CloseAsked) return;
        long now = NowMs();
        if (showAt != 0 && now > showAt) ShowNow();
        PlaceLevelIcon();
        if (!Gms2()) return;
        if (leaveAt != 0)
        {
            if (now < leaveAt) return;
            leaveAt = 0;
            watching = false;
            Close();
            return;
        }
        if (!SquadField() || !HasLocalPlayer() || !OwnDead() || PartyMemberAlive()) return;
        leaveAt = Math.Max(1, now + SquadLeaveMs);
        if (Host.Child("m_bottom") is { } bottom && Host.Child("m_btnWatch", bottom) is { } button) Host.Set(button, "enabled", false);
    }

    /// <summary>vfunc_28 (GMS 0x89a090): "OnExit" closes; "OnWatch" spectates the killer.</summary>
    public override bool OnCallback(string name, object[] args)
    {
        if (string.Equals(name, "OnExit", StringComparison.OrdinalIgnoreCase))
        {
            watching = false;
            Close();
            return true;
        }
        if (!string.Equals(name, "OnWatch", StringComparison.OrdinalIgnoreCase)) return false;
        return OnWatch();
    }

    /// <summary>
    /// "OnWatch" (GMS 0x89a090, survivalgameresultdialog.cpp:172-197): nothing without CanWatch; a finish list already holding
    /// players gives the notice s_maple_survival_ui_observer_game_finish; without a local player nothing; else the kill log hides
    /// its play info, SpectateMushtopia u8 0 + s_killerId is sent, and the window closes as watching (no leave).
    /// </summary>
    public bool OnWatch()
    {
        if (!CanWatch()) { if (Gms2()) ShutdownNotice(); return false; }
        if (Survival.FinishList.Count > 0)
        {
            Notice(CommonByKey(GameFinishKey));
            return false;
        }
        if (!HasLocalPlayer()) return false;
        if (Gms2() && SquadField() && !PartyMemberAlive())
        {
            Notice(CommonByKey("s_maple_survival_ui_observer_not_exist_alive_party_member"));
            return false;
        }
        HidePlayInfo();
        Watch(KillerId());
        watching = true;
        Close();
        return true;
    }

    /// <summary>vfunc_26 (GMS 0x899e50) drops the slots; vfunc_67 (GMS 0x899f60) shows the hidden HUD again, then, unless
    /// watching, a local player still in the result's field sends RequestMoveField 1.</summary>
    public override void Close()
    {
        bool wasOpen = !CloseAsked;      // a close still tweening counts as closed: one leave per open
        Array.Clear(slots); Array.Clear(itemIds); Array.Clear(ranks);
        base.Close();
        showAt = leaveAt = 0;
        RestoreHud();
        if (!wasOpen || watching) return;
        if (!HasLocalPlayer() || FieldId() != fieldId) return;
        Leave();
    }

    /// <summary>vfunc_67's first part (GMS 0x899f60): the HUD hidden by <see cref="Show"/> shown again, before the leave check; the
    /// countdown only if it was open and hidden here (a closed one is not opened again). Also for a window dropped without its
    /// close (the HUD's teardown).</summary>
    public void RestoreHud()
    {
        if (areaEffectOn)
        {
            areaEffectOn = false;
            AreaEffect(null);
        }
        if (!hudHidden) return;
        hudHidden = false;
        ShowHud(true);
        if (countdownHidden) ShowCountdown(true);
        countdownHidden = false;
    }

    /// <summary>The headline key by rank (GMS 0x89a4d0): 1 victory, 2..<see cref="TopN"/> top n, else etc.</summary>
    public static string MessageKey(int rank, int topN = TopN) => rank == 1 ? VictoryKey : rank > 1 && rank <= topN ? TopNKey : EtcKey;

    /// <summary>The survival time "%02d:%02d:%02d" of a second count.</summary>
    public static string Time(int seconds) => $"{seconds / 3600:00}:{seconds % 3600 / 60:00}:{seconds % 60:00}";

    /// <summary>
    /// Populate (GMS 0x89a4d0, survivalgameresultdialog.cpp:218-339): the movie's setters in the GMS order
    /// (setGameMessage, setGameRecord, setResult, setHeroLevelResult, setSurvivalLevelResult, setCharLevelResult), then the reward
    /// slots: the first items shown, the rest hidden. Before the load ends it waits for OnLoadComplete.
    /// </summary>
    public void Populate()
    {
        if (!Loaded) { pending = true; return; }
        var res = Survival.Result;
        var r = new int[16];
        if (res != null)
            for (int i = 0; i < r.Length && i < res.ResultValues.Count; i++) r[i] = res.ResultValues[i];

        string delta = "";
        if (r[RatingBefore] < r[RatingAfter]) delta = CommonByKey(DeltaUpKey).Replace("{0}", (r[RatingAfter] - r[RatingBefore]).ToString());
        if (r[RatingAfter] < r[RatingBefore]) delta = CommonByKey(DeltaDownKey).Replace("{0}", (r[RatingBefore] - r[RatingAfter]).ToString());

        var table = Table();
        int maxLevel = 0;
        if (table != null) foreach (int lv in table.Levels.Keys) maxLevel = Math.Max(maxLevel, lv);   // levels.rbegin() (GMS 0x89b510)
        bool isMax = maxLevel <= r[LevelNow];
        bool buff = false;
        if (res != null) foreach (float f in res.ResultFloats) buff |= f > 0f;
        // GMS 0x626320(level + 1): the next level's reqExp, low 32 bits; no row gives -1.
        int nextReq = table != null && table.Levels.TryGetValue(r[LevelNow] + 1, out var next) ? (int)next.ReqExp : -1;

        var e = Host.Entity;
        Host.Invoke(e, "setGameMessage", finishMessage.Length != 0 ? finishMessage : CommonByKey(MessageKey(r[Rank], TopNRanking())));
        Host.Invoke(e, "setGameRecord", r[Record4], r[Rank], Time(r[Seconds]), r[Record15]);
        Host.Invoke(e, "setResult", r[RatingBefore], r[RatingAfter], delta, r[Result11], r[Result0]);
        Host.Invoke(e, "setHeroLevelResult", r[HeroLevel], 0, 0);
        Host.Invoke(e, "setSurvivalLevelResult", r[Level0], r[Level0 + 1], r[Level0 + 2], r[Level0 + 3], r[LevelNow], nextReq, isMax, buff);
        Host.Invoke(e, "setCharLevelResult", r[CharLevel], 0, 0);
        int count = res?.ResultItems.Count ?? 0;
        for (int i = 0; i < SlotCount; i++)
        {
            if (slots[i] == null) continue;
            if (i < count)
            {
                var it = res.ResultItems[i];
                SetItem(i, it.Id, it.Rarity, it.Count);
                Host.SetVisible(slots[i], true);
            }
            else Host.SetVisible(slots[i], false);
        }
    }

    /// <summary>ASItemSlot::SetItem(id, rank, count).</summary>
    void SetItem(int i, int itemId, int rank, int count)
    {
        itemIds[i] = itemId; ranks[i] = rank;
        var data = new List<(string, object)>();
        if (!ItemSlot.BuildById(data, itemId, rank, (uint)count, Model, Model.ItemSlotSources))
        {
            if (itemId != 0) return;
            data.Add(("itemID", 0u));
        }
        Host.Invoke(slots[i], "setSlotData", Host.Obj(data.ToArray()));
    }

    /// <summary>The ASItemSlot ctor: SetTooltipFunction then the tooltip manager's registerMouseEvent.</summary>
    void HookTooltip(int i)
    {
        Host.Invoke(slots[i], "setTooltipFunction", new AsPlainFunction(Host.RT, new NativeMethod("getTooltip", (_, _) => Host.ToAs(Tooltip(i)))));
        if (Host.RT.GetClass("scaleform.ms2.manager.TooltipManager") is { } tm) Host.Invoke(tm, "registerMouseEvent", slots[i]);
    }

    /// <summary>ASItemSlot::OnGetTooltip: nothing for item id 0; the slot's item in ASTooltip(0x20).</summary>
    AsTooltip Tooltip(int i)
    {
        if (itemIds[i] == 0 || Model?.Tables == null) return null;
        if (Item.Create(Model.Tables.Items, itemIds[i], ranks[i]) is not { } item) return null;
        var host = Host;
        var tip = new ItemTooltip(Model, 0x20) { Localize = k => host?.Player.Translate?.Invoke(k) ?? k };
        return tip.Fill(item) ? tip.Data : null;
    }
}

using Ms2.Avm2;
using Ms2.Quest;
using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>
/// UIQuestDialog (ms2/client/ms2/uiquestdialog.cpp): the quest log. It drives the list: the tab and sub-tab (SetTab /
/// SetSubTab / GetTab / GetSubTab), the filter check boxes (ChangeTab, RefreshTab's reads) and the list data
/// (RefreshEpisodes / RefreshList / RefreshCompleted build the tree, then setList and updatePaper), and the detail pane
/// (RefreshDetail, SelectQuest: m_questInfo's setData). The tree and the detail come from <see cref="QuestLog"/> and
/// <see cref="QuestDetail"/>. The calls that act on the game (give up, tracking, the goto buttons, the settings) are
/// raised as events for the game to carry out.
/// </summary>
public sealed class QuestDialogController : UiController
{
    public override string Movie => "uiquestdialog";
    protected override bool TweenEnabled => true;   // UIQuestDialog ctor: SetTweenEnabled(1) (uiquestdialog.cpp:297)
    protected override string EntityMethod => "setList";

    /// <summary>The window drawn by the engine instead of the movie (<see cref="QuestWindowHost"/>), null with the movie.</summary>
    public IQuestWindow Native { get; set; }

    /// <summary>The native window's search field asks for its own Escape (<see cref="EscapeKey"/>); the movie has no text field.</summary>
    public override bool KeysWhileTextFocused => Native is { SearchFocused: true };
    /// <summary>Escape empties the search and leaves its field before it closes the journal.</summary>
    public override bool EscapeKey() => !IsClosed && Native?.LeaveSearch() == true || base.EscapeKey();
    /// <summary>Enter ends the typing in the native window's search field, unless somebody writes in the chat. True = the key was the field's.</summary>
    public bool EnterKey(bool chatTyping = false) => !chatTyping && Native?.EndSearch() == true;
    /// <summary>A quest's name without its level; null before the log is there.</summary>
    public string QuestName(int id) => Log?.QuestTitle(id);

    public override AsObject FindEntity() => Native != null ? Native.Open(Host) : base.FindEntity();

    public override bool CoversStage => Native is { CoversStage: true };

    protected override bool AlignEntity(double stageW, double stageH)
    {
        if (Native == null) return base.AlignEntity(stageW, stageH);
        if (CoversStage) { SetPositionInt(0, 0); return true; }
        var (w, h) = Native.CentredSize;
        Host.Set(Host.Entity, "x", (stageW - w) / 2);
        Host.Set(Host.Entity, "y", (stageH - h) / 2);
        return true;
    }

    public QuestLog Log;
    /// <summary>The live inputs of the detail pane (field, guild, time zone, button rules).</summary>
    public QuestDetailContext Detail = new();

    /// <summary>s_strChapterOpen / s_strChapterClose (uiquestdialog.cpp:115-116), the system sounds of SelectChapter (:1895-1907).</summary>
    public const string ChapterOpenSound = "QuestChapter_Open", ChapterCloseSound = "QuestChapter_Close";
    /// <summary>PlaySystemSound(name, "").</summary>
    public Action<string> PlaySound = UiSound.PlayName;
    /// <summary>m_180 / m_184: the tab and sub-tab the dialog opens on (ctor: 0 and 1).</summary>
    public int OpenTab = 0, OpenSubTab = 1;
    /// <summary>m_filterA / m_filterB per tab (ResetFilters): "proper level" and "progress only".</summary>
    readonly bool[] filterA = { false, false, true, false }, filterB = { true, true, true, true };
    readonly Ms2.Formats.Options.GameOption.Etc ownOptions = new();
    /// <summary>CGameOption::GetEtc: the character's options, whose displayEpicQuest, displayWorldQuestV2 and displayRepeatQuest
    /// (m_20 / m_21 / m_22) the settings pane shows and onOkSetting writes; the log's own without a host.</summary>
    public Func<Ms2.Formats.Options.GameOption.Etc> Options;
    Ms2.Formats.Options.GameOption.Etc Etc => Options?.Invoke() ?? ownOptions;

    /// <summary>GiveUpQuest / OnGiveUpConfirm's packet (uiquestdialog.cpp:1813, :1826): Quest mode 6 with the quest id.</summary>
    public event Action<int> SendGiveUp;
    /// <summary>GiveUpQuest's confirm box (CreateMessageBox type 1, then FUN_140d73c60).</summary>
    public Action<MessageBoxData> ShowMessageBox = MessageBoxQueue.Show;
    /// <summary>Whether a box shows or waits to be shown.</summary>
    public Func<MessageBoxData, bool> BoxWaits = MessageBoxQueue.Contains;
    readonly Dictionary<int, MessageBoxData> giveUpBoxes = new();       // the give-up questions not answered yet, by quest
    /// <summary>The local player is in the world (WorldService::GetLocalPlayer, which vfunc_o178_2 needs).</summary>
    public Func<bool> HasLocalPlayer = () => true;
    /// <summary>onRegister: CQuest::RequestTrackingState(regist) of the quest (the tracking packet, questmanager_1.cpp).</summary>
    public event Action<int, bool> RegisterQuest;
    /// <summary>
    /// onOkSetting: the three display options were saved (CGameOption etc m_20..m_22); the client then refreshes the world
    /// map guide and the minimap quest icons, FUN_141bd3880, and SaveCharacterSettings.
    /// </summary>
    public event Action SettingsChanged;
    /// <summary>
    /// onGotoNpc (SendQuestMode12), onGotoDungeon (SendQuestMode13), onGotoDispatch (FUN_1416cf870), onGotoReEntry
    /// (SendQuestMode19), onGotoFindParty / onGotoFindPartyCancel (FUN_1416cf980(id, 0 / 1)): the callback name and the quest.
    /// </summary>
    public event Action<string, int> Goto;
    /// <summary>
    /// The quest tracker dialog (UIQuestGuideDialog 0x4e43, Unk_SptGetUI), null while it is not open. CanAdd asks its CanAdd
    /// (not handled without it).
    /// </summary>
    public Func<QuestGuideController> Guide = () => null;

    /// <summary>FUN_141275260(id, 1, 1): the system notice of a common string id (ShowLimitMessage's 0x5f1).</summary>
    public Action<int> Notice;

    /// <summary>OnLoadInit (uiquestdialog.cpp:314) and OnLoadComplete: the focus quest the log was opened on (m_188), else the
    /// tab and sub-tab it was last closed on (m_180 / m_184); the focus is cleared after its row is scrolled to.</summary>
    public override void OnLoadComplete()
    {
        RefreshDetail();
        int focus = Log?.Focus ?? 0;
        if (focus != 0) { FocusQuestTab(focus); FocusQuestSubTab(focus); }
        else { SetTab(OpenTab); SetSubTab(OpenSubTab); }
        ChangeTab(GetTab());
        RefreshTab();
        if (focus != 0) ScrollToQuest(focus);
        if (Log != null) Log.Focus = 0;
        InitializeSettings();
        base.OnLoadComplete();
        if (Native != null) Native.SetGuide(HasWebGuide());
        else BindWebGuideButton("m_webGuideButton");   // FUN_1419260d0(name, 0), uiquestdialog.cpp:345
    }

    /// <summary>The guide button of a window without a movie.</summary>
    public void OpenGuide() => OpenWebGuide();

    /// <summary>The members of a goal's or reward's item slot, for a window that draws it; false = no item.</summary>
    public bool SlotMembers(string name, List<(string, object)> members)
    {
        members.Clear();
        return Model != null && Model.ItemSlots.TryGetValue(name, out var slot) && slot.Members(members, Model, Model.ItemSlotSources);
    }

    void InitializeSettings()
    {
        var etc = Etc;
        if (Native != null) { Native.SetSettings(etc.DisplayEpicQuest, etc.DisplayWorldQuestV2, etc.DisplayRepeatQuest); return; }
        Host.Invoke(Host.Entity, "initializeSetting", "epic", etc.DisplayEpicQuest);
        Host.Invoke(Host.Entity, "initializeSetting", "world", etc.DisplayWorldQuestV2);
        Host.Invoke(Host.Entity, "initializeSetting", "repeat", etc.DisplayRepeatQuest);
    }

    /// <summary>The setting boxes take the imported options: the open log would send the old ones back on its next OK.</summary>
    public override void ReloadAfterImport()
    {
        base.ReloadAfterImport();
        if (Host?.Entity != null && !IsClosed) InitializeSettings();
    }

    /// <summary>vfunc_28 (uiquestdialog.cpp:349): the movie's calls.</summary>
    public override bool OnCallback(string name, object[] args)
    {
        uint UInt(int i) => i < args.Length ? Rt.ToUint32(args[i]) : 0;
        int Int(int i) => i < args.Length ? Rt.ToInt32(args[i]) : 0;
        bool Bool(int i) => i < args.Length && Rt.ToBoolean(args[i]);
        switch (name.ToLowerInvariant())       // _stricmp
        {
            case "onselectquest":
                if (args.Length == 0) return false;
                SelectQuest((int)UInt(0));
                Log?.Pinned.Remove((int)UInt(0));        // RemovePinned
                return true;
            case "onselectchapter":
                if (args.Length != 0)
                {
                    // SelectChapter (:1895-1907): the chapter's flag turned over, with the sound of the way it went
                    if (Log?.SelectChapter(Int(0)) is { } wasOpen) PlaySound(wasOpen ? ChapterCloseSound : ChapterOpenSound);
                    RefreshDetail();
                }
                return true;
            case "onfoldfoundchapter":     // a chapter of the native window's search (QuestWindowState.FoldCallback): as above, but the log's flags stay
                if (args.Length == 0) return false;
                PlaySound(Bool(0) ? ChapterOpenSound : ChapterCloseSound);
                RefreshDetail();
                return true;
            case "onchangetab":
                ChangeTab(GetTab());
                RefreshTab();
                RefreshDetail();
                return true;
            case "ongiveupquest":
                if (args.Length != 0) GiveUpQuest((int)UInt(0));
                return true;
            case "onregister":
                if (args.Length != 0) RegisterQuest?.Invoke((int)UInt(0), Bool(1));
                return true;
            case "canadd":
                if (Guide()?.CanAddForLog() is not { } can) return false;
                Host.ReturnValue = can;
                return true;
            case "showlimitmessage":
                Notice?.Invoke(0x5f1);      // FUN_141275260(0x5f1, 1, 1), uiquestdialog.cpp:414: from the log itself, whether or not the tracker is open
                return true;
            case "onselectproperlevel":
                SetFilter(filterA, args);
                return true;
            case "onselectprogressonly":
                SetFilter(filterB, args);
                return true;
            case "onoksetting":
                if (args.Length != 0)
                {
                    var etc = Etc;
                    (etc.DisplayEpicQuest, etc.DisplayWorldQuestV2, etc.DisplayRepeatQuest) = (Bool(0), Bool(1), Bool(2));
                    SettingsChanged?.Invoke();
                }
                return true;
            case "ongotonpc":
            case "ongotodungeon":
                if (args.Length != 0) Goto?.Invoke(name, (int)UInt(0));
                return true;
            case "ongotodispatch":
            case "ongotoreentry":
            case "ongotofindparty":
            case "ongotofindpartycancel":
                // these return 1 only with an argument (:478-530)
                if (args.Length == 0) return false;
                Goto?.Invoke(name, (int)UInt(0));
                return true;
        }
        return false;
    }

    /// <summary>onSelectProperLevel / onSelectProgressOnly: the tab's filter (not on tab 4), then RefreshTab.</summary>
    void SetFilter(bool[] filter, object[] args)
    {
        if (args.Length == 0) return;
        int tab = GetTab();
        if (tab != 4) filter[tab] = Rt.ToBoolean(args[0]);
        RefreshTab();
    }

    // IsExpired: the record's own flag (an unknown end time reads as not expired)
    static bool GiveUpAsks(QuestData d, QuestRecord q) => QuestCommon.IsTimeLimited(d) && !q.Expired;

    /// <summary>Whether <see cref="GiveUpQuest"/> asks before it sends: only for a quest with a time limit.</summary>
    public bool GiveUpAsks(int id) => Log?.State.Get(id) is { } q && Log.Table.Quest(id) is { } d && GiveUpAsks(d, q);

    /// <summary>
    /// GiveUpQuest @0x141aa1b50 (uiquestdialog.cpp:1792): a taken quest with data; a time-limited one (FUN_14074b090) not
    /// yet expired asks first (s_quest_giveup_warning, OnGiveUpConfirm @0x141aa1fa0 sends on button 0), else the packet goes
    /// at once; RefreshDetail after the send. Unlike the client's, a quest has one question at a time, and its yes sends only
    /// while the quest is still in progress: it can be finished or given up elsewhere before the answer.
    /// </summary>
    public void GiveUpQuest(int id)
    {
        if (Log?.State.Get(id) is not { } q) return;
        if (Log.Table.Quest(id) is not { } d) return;
        if (q.State != 1) return;
        if (GiveUpAsks(d, q))
        {
            if (giveUpBoxes.TryGetValue(id, out var asked) && BoxWaits(asked)) return;
            var box = MessageBoxQueue.CreateWithCallback(MessageBoxData.CommonByKey("s_quest_giveup_warning"), 1, (button, _) =>
            {
                giveUpBoxes.Remove(id);
                if (button != 0 || Log?.State.Get(id) is not { State: 1 }) return true;
                SendGiveUp?.Invoke(id);
                RefreshDetail();
                return true;
            });
            giveUpBoxes[id] = box;
            ShowMessageBox(box);
            return;
        }
        SendGiveUp?.Invoke(id);
        RefreshDetail();
    }

    /// <summary>vfunc_55 with the movie up: the dialog is open.</summary>
    bool Open => !IsClosed && Host?.Entity != null;

    /// <summary>vfunc_o178_1 @0x141a9aa90 (uiquestdialog.cpp:586): a quest taken goes into m_pinned; RefreshTab when open.</summary>
    public void OnQuestAccepted(int id)
    {
        Log?.Pinned.Add(id);
        if (Open) RefreshTab();
    }

    /// <summary>
    /// vfunc_o178_2 @0x141a9ab10 (:594): a quest rewarded, with a local player: CloseChapter of its chapter (m_28); when
    /// open, RefreshTab, SelectListIndex(-1), RefreshDetail and updatePaper(1).
    /// </summary>
    public void OnQuestRewarded(int chapter)
    {
        if (!HasLocalPlayer()) return;
        CloseChapter(chapter);
        if (Open) RefreshAll();
    }

    /// <summary>vfunc_o178_5 @0x141a9acc0 (:617): a quest given up or expired; when open, the same refresh as a reward.</summary>
    public void OnQuestRemoved()
    {
        if (Open) RefreshAll();
    }

    /// <summary>OnPacketParty (uiquestdialog.cpp:1856-1875), the open log's party packet handler (OnLoadInit :300): a match search
    /// that starts or ends (mode 0x1e) selects the shown quest again, so its party search button follows the search.</summary>
    public void OnParty(int mode)
    {
        if (!Open || mode != 0x1e) return;
        SelectQuest(GetSelectedID());
    }

    /// <summary>GetSelectedID (@0x141a9c950, uiquestdialog.cpp:958-964): the quest of the list's selected row, 0 without one.</summary>
    public int GetSelectedID() => Native != null ? Native.SelectedId : Rt.ToInt32(Host.Invoke("getSelectedID"));

    /// <summary>vfunc_o178_6 @0x141a9ada0 (:630): a quest's tracking changed; RefreshTab when open. vfunc_o178_3 (progress)
    /// is empty: <see cref="OnQuestProgress"/>.</summary>
    public void OnQuestTracking()
    {
        if (Open) RefreshTab();
    }

    /// <summary>A quest's goals moved on. The client's log does nothing (vfunc_o178_3); a window of ours that shows the counts is
    /// told (port extension).</summary>
    public void OnQuestProgress(int id)
    {
        if (Open) Native?.Progressed(id);
    }

    void RefreshAll()
    {
        RefreshTab();
        SelectListIndex(-1);
        RefreshDetail();
        if (Native != null) Native.ShowHint();
        else if (Host.Entity != null) Host.Invoke("updatePaper", 1);
    }

    /// <summary>CloseChapter @0x141aa2520 (:1910) on the sub-tab GetSubTab reads. Without the movie (before the first open,
    /// and after each close: OnEndClose -> Unload, uiswfentity.cpp:241, m_30 = 0) GetButtonBar is null
    /// (uidailymissiondialog.cpp:687), GetSubTab gives 3 and GetFlags none: the reward closes nothing, and nothing is kept
    /// for the next open.</summary>
    public void CloseChapter(int chapter)
    {
        if (Log == null) return;
        Log.SubTab = Host?.Entity != null ? GetSubTab() : 3;
        Log.CloseChapter(chapter);
    }

    /// <summary>SelectListIndex @0x141a9c0e0 (:832): m_questList's selected index, vfunc_24(true) (invalidate, validateNow),
    /// then ScrollToSelected (scrollToSelected, ascorelist.cpp:133).</summary>
    public void SelectListIndex(int index)
    {
        if (Native != null) { Native.SelectRow(index); return; }
        if (Host.Child("m_questList") is not { } list) return;
        Host.Set(list, "selectedIndex", index);
        Host.Invoke(list, "invalidate");
        Host.Invoke(list, "validateNow");
        Host.Invoke(list, "scrollToSelected");
    }

    /// <summary>
    /// FocusQuest (@0x141a9bff0, uiquestdialog.cpp:814-830): an open log focuses the quest on its tab and sub-tab, refreshes
    /// the list and selects the quest's row (ScrollToQuest). A shut log keeps the quest in m_188 for OnLoadInit and the host
    /// opens it (the client's OpenDialog(0x4e3e)).
    /// </summary>
    public void FocusQuest(int id)
    {
        if (Log == null) return;
        if (Native != null ? Open : Host?.Child("m_questList") != null)
        {
            Log.Focus = id;
            FocusQuestTab(id);
            FocusQuestSubTab(id);
            RefreshTab();
            ScrollToQuest(id);
        }
        else Log.Focus = id;
    }

    /// <summary>FocusQuestTab (:1724): the quest's tab when the log shows another one (the movie's setTabIndex, then
    /// ChangeTab); IsInCurrentTab is GetTab() == TabOfQuest(id).</summary>
    void FocusQuestTab(int id)
    {
        if (id == 0 || Host?.Entity == null || Log == null) return;
        int tab = Log.TabOfQuest(id);
        if (GetTab() == tab) return;
        if (tab != -1)
        {
            if (Native != null) Native.SetTab(tab);
            else Host.Invoke("setTabIndex", tab);
            ChangeTab(tab);
        }
    }

    /// <summary>FocusQuestSubTab (:1738): sub-tab 0 for a quest that can start, 1 in progress, 2 rewarded; a rewarded quest
    /// on the epic tab keeps the sub-tab (:1746).</summary>
    void FocusQuestSubTab(int id)
    {
        if (Log == null) return;
        int state = Log.State.Get(id) switch
        {
            { IsRewarded: true } => 2,
            { IsActive: true } => 1,
            _ => 0,
        };
        if (GetTab() == 0 && state == 2) return;
        SetSubTab(state);
    }

    /// <summary>ScrollToQuest (@0x141a9c1c0, :843): the quest's row in m_questList (the movie's getIndex), selected and
    /// scrolled to; getIndex -1 leaves the list as it is.</summary>
    public void ScrollToQuest(int id)
    {
        if (Native == null && Host.Child("m_questList") == null) return;
        int index = Native != null ? Native.RowOf(id) : Rt.ToInt32(Host.Invoke("getIndex", (uint)id));
        if (index == -1 && id != 0 && Native != null)
        {
            // the search may hide it
            Native.ClearSearch();
            index = Native.RowOf(id);
        }
        if (index != -1) SelectListIndex(index);
    }

    /// <summary>GetSubTabFilter (:932): the sub-tab 0, 1 or 2, else 4.</summary>
    public int GetSubTabFilter() => GetSubTab() switch { 0 => 0, 1 => 1, 2 => 2, _ => 4 };

    /// <summary>m_opened (uiquestdialog.cpp:1220): item info slot names opened by RewardIconName since the last ClearOpened.</summary>
    readonly List<string> openedSlots = new();

    /// <summary>ClearOpened (@0x141a9e7f0, uiquestdialog.cpp:1220-1225): destroys every reward and condition item info slot
    /// opened for the previous detail pane.</summary>
    public void ClearOpened()
    {
        if (Model != null)
            foreach (var name in openedSlots)
                if (name.Length > 0) Model.UnregisterItemSlot(name);
        openedSlots.Clear();
    }

    /// <summary>Ensure hosted quest item info slots are released if the movie is unloaded directly without Close().</summary>
    protected internal override void OnUnload()
    {
        ClearOpened();
        base.OnUnload();
    }

    /// <summary>RewardIconName (@0x141a9cad0, uiquestdialog.cpp:980-992): creates an item (FUN_14052b130) with its clamped
    /// count and registers an item info slot "{TypeName}_{bindName}" (index 0, iconType 0x11, flags 0x800); "" when the item
    /// has no table row.</summary>
    string RewardIconName(int itemId, int rarity, int count, string bindName)
    {
        if (Model?.Tables?.Items is not { } items) return "";
        var made = Item.Create(items, itemId, rarity);
        if (made == null) return "";
        made.SetCountClamped(count);
        string icon = $"{TypeName}_{bindName}";
        Model.ItemSlots[icon] = new ItemInfoSlot(icon, made, 0, 0x11, 0x800);
        openedSlots.Add(icon);
        return icon;
    }

    /// <summary>RefreshDetail (@0x141a9e870, uiquestdialog.cpp:1228): clears opened slots and sets the empty pane.</summary>
    public void RefreshDetail()
    {
        ClearOpened();
        if (Native != null) Native.SetDetail(QuestDetail.Empty(GetTab()));
        else if (Host.Child("m_questInfo") is { } info) Host.Invoke(info, "setData", Info(QuestDetail.Empty(GetTab())));
    }

    /// <summary>SelectQuest (@0x141a9bb30, uiquestdialog.cpp:777): clears opened slots and shows the quest's detail, when the
    /// quest has data (and a record off sub-tab 0).</summary>
    public void SelectQuest(int id)
    {
        if (Log == null || Log.Table.Quest(id) == null) return;
        ClearOpened();
        var info = Native == null ? Host.Child("m_questInfo") : null;
        if (Native == null && info == null) return;
        Detail.EndTime ??= (d, q) => QuestCommon.EndTimeOn(d, q, Log?.State);      // CQuest::GetEndTime
        var ctx = DetailForSelect();
        var data = QuestDetail.Select(Log, id, GetSubTabFilter(), ctx);
        if (data == null) return;
        if (Native != null) Native.SetDetail(data);
        else Host.Invoke(info, "setData", Info(data));
    }

    QuestDetailContext DetailForSelect()
    {
        var items = Model?.Tables?.Items;
        if (items == null) return Detail;
        return new QuestDetailContext
        {
            FieldId = Detail.FieldId,
            GuildNpcLevel = Detail.GuildNpcLevel,
            JobGroup = Detail.JobGroup != 0 ? Detail.JobGroup : Model.Player.JobGroup,
            LocalTm = Detail.LocalTm,
            Map = Detail.Map,
            Buttons = Detail.Buttons,
            EndTime = Detail.EndTime,
            ItemMatchesJob = Detail.ItemMatchesJob ?? ((itemId, job) => items.Reward(itemId) is { } d && d.IsJobRecommended(job)),
            ItemRank = Detail.ItemRank ?? (itemId => items.Get(itemId)?.Rank ?? 0),
            BindRewardIcon = Detail.BindRewardIcon ?? RewardIconName,
        };
    }

    AsObject Info(QuestInfoObject o) => Host.Obj(o.Members.Select(m => (m.Name, Value(m.Value))).ToArray());

    object Value(object v) => v switch
    {
        QuestInfoObject o => Info(o),
        IReadOnlyList<object> list => new AsArray(Host.RT, list.Select(Value).ToList()),
        _ => v,
    };

    object Bar(string name) => Host.Child(name);

    /// <summary>GetTab: m_tab's selected index, 4 without the bar.</summary>
    public int GetTab() => Native != null ? Native.Tab : Bar("m_tab") is { } b ? (int)Rt.ToNumber(Host.Get(b, "selectedIndex")) : 4;
    /// <summary>GetSubTab: m_subTab's selected index, 3 without the bar.</summary>
    public int GetSubTab() => Native != null ? Native.SubTab : Bar("m_subTab") is { } b ? (int)Rt.ToNumber(Host.Get(b, "selectedIndex")) : 3;

    /// <summary>SetTab: m_tab's selected index (not for 4), then updateSubTab.</summary>
    public void SetTab(int tab)
    {
        if (tab == 4) return;
        if (Native != null) { Native.SetTab(tab); return; }
        if (Bar("m_tab") is { } b) Host.Set(b, "selectedIndex", tab);
        Host.Invoke("updateSubTab");
    }

    /// <summary>SetSubTab: m_subTab's selected index (not for 3), then updateSubTab.</summary>
    public void SetSubTab(int tab)
    {
        if (tab == 3) return;
        if (Native != null) { Native.SetSubTab(tab); return; }
        if (Bar("m_subTab") is { } b) Host.Set(b, "selectedIndex", tab);
        Host.Invoke("updateSubTab");
    }

    public override string TypeName => "QuestDialog";

    /// <summary>
    /// vfunc_67 (uiquestdialog.cpp:544): the tab and sub-tab are kept for the next open (m_180 / m_184), opened item info
    /// slots are destroyed (ClearOpened, :546), then UIDialog's close runs.
    /// </summary>
    public override void Close()
    {
        if (Host?.Entity != null) (OpenTab, OpenSubTab) = (GetTab(), GetSubTab());
        ClearOpened();
        base.Close();
    }

    static readonly (string Name, int Tab)[] FilterKeys = { ("World", 2), ("Epic", 0), ("Event", 1) };

    /// <summary>vfunc_53 (uiquestdialog.cpp:559): tab.properLevel* then tab.progressOnly*, World, Epic, Event (tabs 2, 0, 1).</summary>
    protected override void SaveSettings(DialogSettings s)
    {
        foreach (var (n, t) in FilterKeys) s.Set("tab", "properLevel" + n, filterA[t] ? 1 : 0);
        foreach (var (n, t) in FilterKeys) s.Set("tab", "progressOnly" + n, filterB[t] ? 1 : 0);
    }

    /// <summary>vfunc_54 (uiquestdialog.cpp:572): ResetFilters (:1836), then the saved filters over them.</summary>
    protected override void LoadSettings(DialogSettings s)
    {
        bool[] a = { false, false, true, false }, b = { true, true, true, true };
        a.CopyTo(filterA, 0);
        b.CopyTo(filterB, 0);
        foreach (var (n, t) in FilterKeys) { int v = filterA[t] ? 1 : 0; s.Get("tab", "properLevel" + n, ref v); filterA[t] = v != 0; }
        foreach (var (n, t) in FilterKeys) { int v = filterB[t] ? 1 : 0; s.Get("tab", "progressOnly" + n, ref v); filterB[t] = v != 0; }
    }

    /// <summary>ChangeTab: the tab's filters onto the two check boxes.</summary>
    public void ChangeTab(int tab)
    {
        if (tab == 4) return;
        if (Native != null) { Native.SetFilters(filterA[tab], filterB[tab]); return; }
        if (Host.Child("m_properLevel") is { } a) Host.Set(a, "selected", filterA[tab]);
        if (Host.Child("m_progressOnly") is { } p) Host.Set(p, "selected", filterB[tab]);
    }

    bool Selected(object o) => o != null && Rt.ToBoolean(Host.Get(o, "selected"));

    /// <summary>
    /// RefreshTab: the tree for the tab and sub-tab, with "proper level" selected and "progress only" shown and selected,
    /// then setList(root) and updatePaper. No tree (no local player) leaves the list as it is.
    /// </summary>
    public void RefreshTab()
    {
        if (Log == null) return;
        (Log.Tab, Log.SubTab) = (GetTab(), GetSubTab());
        if (Native != null) (Log.ProperLevel, Log.ProgressOnly) = (Native.ProperLevel, Native.ProgressOnlyShown && Native.ProgressOnly);
        else
        {
            Log.ProperLevel = Selected(Host.Child("m_properLevel"));
            var po = Host.Child("m_progressOnly");
            Log.ProgressOnly = po != null && Rt.ToBoolean(Host.Get(po, "visible")) && Selected(po);
        }
        var root = Log.Build();
        if (root == null) return;
        if (Native != null) { Native.SetList(root); return; }
        Host.Invoke("setList", Node(root, Log.SubTab == 0, true));
        Host.Invoke("updatePaper");
    }

    /// <summary>
    /// The GFx object of a tree node, with the members in the order the client sets them: the root (type, nodes); a quest
    /// (AddQuestNode: id, regist, forceRegist, progress, label, isNew, icon, rendererClassName; RefreshCompleted's: id,
    /// regist, progress as an int, label, isNew, icon, rendererClassName); a chapter (chapter, level, label, type,
    /// rendererClassName, nodes); a continent (label, type, rendererClassName); a region (code, field, type,
    /// rendererClassName).
    /// </summary>
    AsObject Node(QuestLogNode n, bool startable, bool root = false)
    {
        var m = new List<(string, object)>();
        if (root) { m.Add(("type", n.Type)); m.Add(("nodes", Nodes(n, startable))); return Host.Obj(m.ToArray()); }
        // a chapter whose text the data lacks: AddQuestNode pushes the empty object it made for it (uiquestdialog.cpp:1305-1318)
        if (string.IsNullOrEmpty(n.Renderer)) return Host.Obj();
        switch (n.Renderer)
        {
            case "qd_renderer_questList" when startable:
                m.AddRange(new (string, object)[] { ("id", n.Id), ("regist", 0), ("progress", 0), ("label", n.Label), ("isNew", 0), ("icon", "") });
                break;
            case "qd_renderer_questList":
                m.AddRange(new (string, object)[] { ("id", n.Id), ("regist", n.Regist), ("forceRegist", n.ForceRegist), ("progress", n.Progress),
                                                    ("label", n.Label), ("isNew", n.IsNew), ("icon", n.Icon) });
                break;
            case "qd_renderer_chapter":
                m.AddRange(new (string, object)[] { ("chapter", n.Chapter), ("level", n.Level), ("label", n.Label), ("type", n.Type) });
                break;
            case "qd_renderer_continent":
                m.AddRange(new (string, object)[] { ("label", n.Label), ("type", n.Type) });
                break;
            case "qd_renderer_region":
                m.AddRange(new (string, object)[] { ("code", n.Code), ("field", n.Field), ("type", n.Type) });
                break;
            default: throw new InvalidOperationException("quest log node renderer " + n.Renderer);
        }
        m.Add(("rendererClassName", n.Renderer));
        if (n.Renderer == "qd_renderer_chapter") m.Add(("nodes", Nodes(n, startable)));
        return Host.Obj(m.ToArray());
    }

    AsArray Nodes(QuestLogNode n, bool startable) =>
        new(Host.RT, (n.Nodes ?? new()).Select(c => (object)Node(c, startable)).ToList());
}

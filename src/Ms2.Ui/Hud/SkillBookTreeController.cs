using Ms2.Avm2;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Skills;

namespace Ms2.Ui.Hud;

/// <summary>
/// UISkillBookTreeDialog (client/ms2/uiskillbookautodistributedialog.cpp; UI id 0x4f2d, action 400005 = K), the C++ side of the
/// skill window movie uiskillbooktreedialog (uiskillbooktreedialog_jobchange01 with feature 0xca, GetTypeName :471). The movie
/// draws the window, the tab bar, the tree (setSkill places a skillbooktree_dialog_skill per skill) and the buttons; this
/// gives it the saved tabs, each skill's state and level text, the slot bindings ("skillTreeSlot.N"), the remaining points
/// and the tooltips, through the client's own skill point preview (<see cref="SkillPointSimulator"/>).
/// <para>The +/- buttons change only the preview, as in the client (SkillPointUp / SkillPointDown, :1355). Apply, reset, the
/// auto distribute (its preset window, then <see cref="ApplyDistribute"/>), a tab add (SkillBookTreeAddPaid), rename (SkillBookTreeRename) and switch to the used tab (SkillBookTreeSave,
/// then Job mode 0xb) send the client's requests; the sub job switch is local, as in the client (onChangeSubJob :2272); the
/// close sends JobSystemCli::RequestReset (Job mode 8, vfunc_67 :505) once per open. The shortcut key registration goes to
/// <see cref="RegisterShortcut"/>. The lapenshard button (ToggleDialog(0x4f6d), UILapenshardSystemDialog) is raised as
/// <see cref="Button"/> and the host toggles the window.</para>
/// </summary>
public sealed class SkillBookTreeController : UiController, IDragSlotOwner
{
    /// <summary>Feature 0xca (JobChange_01): the jobchange01 movie and its rank 1 / rank 2 trees.</summary>
    public bool JobChange01;
    /// <summary>A global session: its reset box asks for a rank only when there are two (0x1407fb9d0).</summary>
    public bool IsGms2;

    public override string Movie => JobChange01 ? "uiskillbooktreedialog_jobchange01" : "uiskillbooktreedialog";
    protected override bool TweenEnabled => true;   // UISkillBookTreeDialog ctor: SetTweenEnabled(1) (uiskillbookautodistributedialog.cpp:461)
    protected override string EntityMethod => "setRemainSkillPoint";
    /// <summary>GetTypeName @0x140ec51c0.</summary>
    public override string TypeName => JobChange01 ? "SkillBookTreeDialog_jobchange01" : "SkillBookTreeDialog";

    /// <summary>m_strSlotPrefix: the BookSlotBag's name; its slots are "skillTreeSlot.&lt;i&gt;" (SkillSlot.setData).</summary>
    public const string BagName = "skillTreeSlot";

    /// <summary>The local player's job system (PC::GetJobSystem).</summary>
    public JobSystem Jobs;
    /// <summary>The OnSkillPoint state (DAT_143ab32e8 / DAT_143ab32f8 and MyPC m_n179c).</summary>
    public SkillPoints Points = new();
    /// <summary>CQuestManagerCommon::IsQuestRewarded of the player.</summary>
    public Func<uint, bool> IsQuestRewarded = _ => false;
    /// <summary>ASTooltip::FUN_1409e1c50(skill, level, 1) with this dialog's simulator: the skill tooltip, null when none.</summary>
    public Func<SkillBookTreeController, uint, int, AsTooltip> SkillTooltip;

    /// <summary>RequestSkillBookTree mode 0 (OnLoadComplete :1954): the host sends it live, or answers with a fixture 0x10C.</summary>
    public event Action RequestTree;
    /// <summary>A callback whose client path sends a request or opens a part not here (by its callback name).</summary>
    public event Action<string> Button;

    /// <summary>FUN_140710590(packet): the connection's send. Without one (no live session) a request goes nowhere.</summary>
    /// <summary>Returns false when the packet went nowhere (offline, or an op the connection cannot number): the caller must not
    /// wait for the server then.</summary>
    public Func<IOutPacket, bool> Send;
    bool TrySend(IOutPacket pk)
    {
        if (Send == null) return false;
        try { return Send(pk); } catch (Exception) { return false; }
    }
    /// <summary>PC::vfunc_65 of the local player (CanApply :612): in battle, the skill set cannot be applied.</summary>
    public Func<bool> InBattle = () => false;
    /// <summary>CFieldDataCli::HasLimitContent(0x10) (CanApply :612, uiskillbookautodistributedialog.cpp:625); false until the HUD wires the current field's.</summary>
    public Func<bool> FieldLimitsSkillSet = () => false;
    /// <summary>ShowMessageBox / FUN_140d73c60: show a box.</summary>
    public Action<MessageBoxData> ShowBox = MessageBoxQueue.Show;
    /// <summary>IsCheckbox0Checked / IsCheckbox1Checked of the box the callback got; the box's own flags without a loaded layer.</summary>
    public Func<MessageBoxData, int, bool> CheckboxChecked = (b, n) =>
        MessageBoxQueue.Layer != null ? MessageBoxQueue.Layer.CheckboxChecked(b, n) : n == 0 ? b.Check0Selected : b.Check1Selected;
    /// <summary>FUN_1412751b0(text, kind): a chat log line of the kind (0x14 for the apply notice).</summary>
    public event Action<string, int> ChatLine;
    /// <summary>ShowSystemNotice(text, 1, 1): the screen notice.</summary>
    public event Action<string> SystemNotice;
    /// <summary>The input text of the box the callback got (GetInputText @0x141a04da0).</summary>
    public Func<MessageBoxData, string> InputText = box => MessageBoxQueue.Layer?.InputText(box) ?? "";
    /// <summary>CBanTextChecker::CheckAutoDistributeEntryName: the notice text of a refused name, null when it passes.</summary>
    public Func<string, string> CheckEntryName = _ => null;
    /// <summary>The platform's Execute("AddTab", name, 0) (IClientPlatform slot +0x128, command 0x4f2d): 1 when it took the tab. The
    /// KMS platform (CClientPlatformNexonKorea) keeps CClientPlatformBase::vfunc_37 @0x140c75bb0 (ms2clientplatformbase.cpp:311),
    /// which returns 1, so the tab is always added; only the Tencent platform has its own.</summary>
    public Func<string, bool> PlatformAddTab = _ => true;
    /// <summary>FindItemByTag(0x76) != null (the item tag SkillBookTreeAddTabCoupon): the player holds a usable tab coupon. The host
    /// reads the bag; the window only shows the coupon checkbox and sends whether it was ticked, the server takes the coupon.</summary>
    public Func<bool> HasTabCoupon = () => false;
    /// <summary>The platform's State() == 1 (slot +0x120, CheckApply @0x140ecd6d0 :634): busy with a request. The KMS platform keeps
    /// CClientPlatformBase::vfunc_36 @0x140c75ba0 (ms2clientplatformbase.cpp:309), which returns 0, so the host leaves it false;
    /// only the Tencent platform answers from a player value.</summary>
    public Func<bool> PlatformBusy = () => false;
    /// <summary>The number the busy notice carries: the client constant at +0x6aa8 of the constants block (its name is not recovered).
    /// STILL-OPEN: the value; the notice is only reachable with <see cref="PlatformBusy"/>.</summary>
    public Func<int> PlatformBusyValue = () => 0;
    /// <summary>The paid tab's price: the constant SkillBookTreeAddTabFeeMerat (+0x8bb8, 1000 unless the tables set it).</summary>
    public Func<uint> TabPrice = () => 1000;
    /// <summary>OnAddTabPayConfirm's HasMeret(price) (slot +0x140). On the KMS platform HasMeret is
    /// CClientPlatformBase::vfunc_40 @0x140c75bf0: GetMeratBalance() (DAT_143ab2978, the four merat wallet kinds summed) covers the
    /// price; the host answers with that sum. HasMoney, asked first, is <see cref="HasRedMeratFor"/>.</summary>
    public Func<uint, bool> CanPayTab = _ => false;
    /// <summary>DAT_143ab2914: the account's GM level.</summary>
    public Func<int> GmLevel = () => 0;
    /// <summary>GetRedMeratBalance(): the red merat wallet.</summary>
    public Func<long> RedMeratBalance = () => 0;
    /// <summary>The platform merat payment box (CUIService FUN_141add1f0) for a short balance: raised instead of the AddPaid request,
    /// so nothing is sent. The host opens the purchase dialog; where it is not ported it only logs.</summary>
    public event Action PaymentShort;
    /// <summary>PlaySystemSound(key).</summary>
    public event Action<string> Sound;

    /// <summary>m_nWaitServer: a request is out; the +/-, apply and tab callbacks wait for the server's Job answer
    /// (RefreshSlotsIfShown :699) or the close.</summary>
    public bool WaitServer { get; private set; }

    /// <summary>m_nJobLevel: the rank whose tree is shown (1, or 2 with feature 0xca after the second job change).</summary>
    public int JobLevel = 1;
    int maxTabs = 1;                    // m_nMaxTabs
    long tabId, shownTabId;             // m_nTabId (the tab in use), m_nShownTabId
    bool ready;                         // m_n290: a tab packet arrived (vfunc_28 takes callbacks only then)
    /// <summary>A saved tab. A class: a list of tuples with an id in them is compiled in the frame that opens the window.</summary>
    public sealed record SavedTab(long Id, string Name, Dictionary<uint, uint> Slots);
    readonly List<SavedTab> tabs = new();      // m_tabs
    readonly Dictionary<long, SkillPointSimulator> simulators = new();                       // m_simulators
    SkillPointSimulator sim;            // m_spSimulator
    readonly Dictionary<uint, int> slotOrder = new();       // m_slotOrder
    readonly List<JobSkill> bag = new();                    // the BookSlotBag's skills
    static long lastId;

    public SkillPointSimulator Simulator => sim;
    public IReadOnlyList<SavedTab> Tabs => tabs;

    /// <summary>The window drawn by the engine, null when the dialog is its movie.</summary>
    public ISkillWindow Native { get; set; }

    public override AsObject FindEntity() => Native != null ? Native.Open(Host) : base.FindEntity();

    public override bool CoversStage => Native is { CoversStage: true };

    public override bool EscapeKey() => !IsClosed && Native?.StepBack() == true || base.EscapeKey();

    protected override bool AlignEntity(double stageW, double stageH)
    {
        if (Native == null) return base.AlignEntity(stageW, stageH);
        if (CoversStage) { SetPositionInt(0, 0); return true; }
        var (w, h) = Native.CentredSize;
        Host.Set(Host.Entity, "x", (stageW - w) / 2);
        Host.Set(Host.Entity, "y", (stageH - h) / 2);
        return true;
    }

    /// <summary>The drawn window's frame reaches past the panel and the X, which are its size on the stage.</summary>
    public override DialogRect ShownBounds()
    {
        var b = base.ShownBounds();
        return Native is SkillWindow { CoversStage: false } && b.Width > 0f ? b with { Width = (float)SkillWindow.FrameWidth, Height = (float)SkillWindow.FrameHeight } : b;
    }

    SkillTables T => Model.Tables.Skills;
    int Level => Pc.Level;
    bool Feature(int id) => Model.IsFeatureEnabled(id);
    string Common(string key, params object[] args) => Ms2.Quest.ClientFormat.Format(Model.Tables.Common(key) ?? "", args);

    /// <summary>CSkillBookTreeTabConfig's id (GenerateUniqueId): unique within the session here.</summary>
    static long NewTabId()
    {
        long now = DateTime.UtcNow.Ticks;
        lastId = Math.Max(lastId + 1, now);
        return lastId;
    }

    /// <summary>
    /// OnLoadComplete @0x140ec5570 (:1938): UIDialog's, m_buttonBar / m_addButton and SetMaxTabCount(3), the web guide button
    /// hidden (FUN_1419260d0), with feature 0xca m_nJobLevel = the rank of the sub job; then the dialog is hidden (vfunc_8(0))
    /// until the tab packet, and RequestSkillBookTree mode 0 is sent.
    /// </summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        if (Native == null) Host.Invoke("SetMaxTabCount", 3u);
        BindWebGuideButton("m_webGuideButton");   // FUN_1419260d0(name, 0)
        if (ready) { ShowAgain(); return; }
        closeSent = false;
        if (JobChange01 && Jobs != null) JobLevel = JobTable.GetJobRank(Jobs.SubJob);
        Host.SetVisible(Host.Entity, false);
        RequestTree?.Invoke();
    }

    /// <summary>Another window takes the place of the one before while the skills are open (the screen changed): the builds, the levels
    /// not saved yet, the shown rank and a request that is out all stay, and nothing is asked of the server again.</summary>
    void ShowAgain()
    {
        if (Native == null) SelectTab(tabId);      // the movie's buttons choose the build in use
        RefreshTabButtons(Native != null);
        RefreshSlots(false);
    }

    bool closeSent;

    /// <summary>The slot bag's slots unregistered before the list goes (DragSlotBag::ClearSlots, dragslotbag.cpp:42): each bound
    /// setter is called with null.</summary>
    void DropBagBindings()
    {
        if (Model != null) for (int i = 0; i < bag.Count; i++) Model.UnregisterBinding(SlotName(i));
    }

    /// <summary>vfunc_67 @0x140ec5340 (:505): the local player's JobSystem RequestReset (Job mode 8), the slot bag dropped, the
    /// state cleared, UIDialog's close. The mode 8 packet goes out once per open.</summary>
    public override void Close()
    {
        if (Jobs != null && !closeSent) { closeSent = true; TrySend(new JobCloseRequest()); }
        DropBagBindings();
        bag.Clear();
        ready = false;
        WaitServer = false;
        shownTabId = 0;
        maxTabs = 1;
        simulators.Clear();
        sim = null;
        base.Close();
    }

    // ---- vfunc_79: the SkillBookTree packet ---------------------------------------------------------------------------

    /// <summary>vfunc_79 @0x140ec7890 (:1962), opcode 0x10C. Mode 0 loads the tabs (an empty name becomes the default tab name;
    /// none: one free tab "Build 1"), selects the one in use and shows the dialog. Mode 1 commits a tab's preview; mode 2 renames
    /// a tab, or shows the box s_ban_check_err_any_word (0x8b9) with the refused name; mode 4 (a paid tab) needs the add-tab flow, which is not here.</summary>
    public void OnSkillBookTree(SkillBookTreePacket p)
    {
        if (p.Mode == 0)
        {
            tabs.Clear();
            simulators.Clear();
            maxTabs = p.MaxTabs;
            tabId = p.TabId;
            foreach (var t in p.Tabs)
            {
                string name = t.Name.Length == 0 ? Common("s_skillbook_tree_config_default_tab_name", tabs.Count + 1) : LeftTen(t.Name);   // CSkillBookTreeTabConfig::Read @0x14026a860
                var slots = new Dictionary<uint, uint>();
                foreach (var (s, pts) in t.Slots) slots[(uint)s] = (uint)pts;
                tabs.Add(new SavedTab(t.Id, name, slots));
                LoadTab(tabs[^1]);
            }
            if (tabs.Count == 0)
            {
                long id = AddTab(Common("s_skillbook_tree_config_default_tab_name", 1), false);
                tabId = id;
                shownTabId = id;
            }
            else if (FindTab(tabId) == null)
            {
                tabId = tabs[0].Id;
            }
            SelectTab(tabId);
            RefreshTabs(tabId);
            RefreshTabButtons(false);
            RefreshSlots(false);
            if (!Rt.ToBoolean(Host.Get(Host.Entity, "visible"))) Host.SetVisible(Host.Entity, true);
            ready = true;
        }
        else if (p.Mode == 1)
        {
            tabId = p.TabId;
            if (!simulators.TryGetValue(p.SavedTabId, out var s)) return;
            s.Commit(p.Rank);
            RefreshPoints();
        }
        else if (p.Mode == 2)
        {
            if (p.Result == 0) RenameTab(p.TabId, p.Name);
            else ShowBox(MessageBoxQueue.Create(0, Ms2.Quest.ClientFormat.Format(MessageBoxData.Common(0x8b9), p.Name), null, ""));   // :2040
        }
        else if (p.Mode == 4)
        {
            // vfunc_79 :2014: max tabs, the success notice, the new tab named by its number, then the wait ends
            maxTabs = p.MaxTabs;
            SystemNotice?.Invoke(Common("s_skillbook_tree_config_payment_sucess"));
            AddPaidTab(Common("s_skillbook_tree_config_default_tab_name", tabs.Count + 1));
            WaitServer = false;
        }
    }

    SavedTab FindTab(long id)
    {
        foreach (var t in tabs) if (t.Id == id) return t;
        return null;
    }

    SkillPointSimulator NewSimulator()
    {
        var s = new SkillPointSimulator(T, Jobs, IsQuestRewarded)
        { LimitLevel1 = Model.Tables.SkillPointLimitLevel1, LimitLevel2 = Model.Tables.SkillPointLimitLevel2 };
        ResetSimulator(s);
        return s;
    }

    /// <summary>Reset(level, sub job, GetSkills(0, true), DAT_143ab32f8, m_n179c).</summary>
    void ResetSimulator(SkillPointSimulator s) =>
        s.Reset(Level, Jobs?.SubJob ?? 0, Jobs?.GetSkills(false, true) ?? new List<JobSkill>(), Points.ByRank, Points.Extra);

    /// <summary>AddTab @0x140ece8b0 (:782): a new tab over the player's book (a free tab from no points spent), its slots the
    /// preview's used points.</summary>
    long AddTab(string name, bool free)
    {
        if (Jobs == null) return 0;
        var s = NewSimulator();
        if (free) s.ResetRank(0);
        var slots = new Dictionary<uint, uint>();
        foreach (var (id, pts) in s.GetUsedPoints(0)) slots[id] = (uint)pts;
        long tab = NewTabId();
        simulators[tab] = s;
        tabs.Add(new SavedTab(tab, name, slots));
        return tab;
    }

    /// <summary>LoadTab @0x140ecec20 (:806): the player's book auto-distributed by the tab's slots, then committed.</summary>
    void LoadTab(SavedTab tab)
    {
        if (Jobs == null) return;
        var s = NewSimulator();
        s.AutoDistribute(tab.Slots.Keys.ToList(), tab.Slots.Values.ToList());
        s.Commit(0);
        simulators[tab.Id] = s;
    }

    /// <summary>RefreshTabs @0x140ecef10 (:832): the tab's preview reset to the player's book and its slots recomputed.</summary>
    void RefreshTabs(long id)
    {
        if (FindTab(id) is not { } tab || !simulators.TryGetValue(tab.Id, out var s)) return;
        tab.Slots.Clear();
        ResetSimulator(s);
        foreach (var (skill, pts) in s.GetUsedPoints(0)) tab.Slots[skill] = (uint)pts;
    }

    /// <summary>SelectTab @0x140ecf1c0 (:577).</summary>
    void SelectTab(long id)
    {
        if (FindTab(id) == null || !simulators.TryGetValue(id, out var s)) return;
        sim = s;
        shownTabId = id;
    }

    /// <summary>RenameTab @0x140ecb1a0 (:725): the tab (none: nothing) takes the name, the movie renames its button and the tabs are
    /// saved with RequestTree(id, 0, 0).</summary>
    void RenameTab(long id, string name)
    {
        if (FindTab(id) == null) return;
        for (int i = 0; i < tabs.Count; i++)
            if (tabs[i].Id == id) tabs[i] = tabs[i] with { Name = name };
        if (Native != null) Native.RenameTab(id, name);
        else Host.Invoke(Host.Entity, "renameTab", ((ulong)id).ToString(System.Globalization.CultureInfo.InvariantCulture), name);
        SaveTree(id, 0, 0);
    }

    /// <summary>RefreshTabButtons @0x140ecb5c0 (:676): m_buttonBar's data provider emptied, AddTab(name, id, false) per tab, and
    /// the tab in use selected.</summary>
    void RefreshTabButtons(bool keepSelection)
    {
        if (tabs.Count == 0) return;
        if (Native != null)
        {
            var (ids, names) = (new long[tabs.Count], new string[tabs.Count]);
            for (int i = 0; i < ids.Length; i++) (ids[i], names[i]) = (tabs[i].Id, tabs[i].Name);
            Native.SetTabs(ids, names, tabs.FindIndex(t => t.Id == (keepSelection ? shownTabId : tabId)));
            return;
        }
        var bar = Host.Child("m_buttonBar");
        if (bar == null) return;
        ClearDataProvider(bar);
        int selected = 0;
        for (int i = 0; i < tabs.Count; i++)
        {
            Host.Invoke(Host.Entity, "AddTab", tabs[i].Name, ((ulong)tabs[i].Id).ToString(System.Globalization.CultureInfo.InvariantCulture), false);
            if (tabs[i].Id == tabId) selected = i;
        }
        if (!keepSelection) Host.Set(bar, "selectedIndex", selected);
    }

    /// <summary>ASButtonBar::ClearDataProvider: an empty data provider.</summary>
    void ClearDataProvider(object bar)
    {
        var dp = Host.RT.Construct(Host.RT.GetClass("scaleform.clik.data.DataProvider"), Array.Empty<object>());
        Host.Set(bar, "dataProvider", dp);
    }

    // ---- the tree -----------------------------------------------------------------------------------------------------

    /// <summary>RefreshSlots @0x140ecb300 (:737): unless kept, the slot bag rebuilt from the preview's merged skills (slot order =
    /// that order); the job, then the whole tree (setSkill) or an update (updateSkill); the slots pushed again (Invalidate).</summary>
    public void RefreshSlots(bool keep)
    {
        if (sim == null) return;
        if (!keep)
        {
            DropBagBindings();
            bag.Clear();
            bag.AddRange(sim.GetMerged(0));
            slotOrder.Clear();
            for (int i = 0; i < bag.Count; i++) slotOrder[bag[i].Id] = i;
        }
        RefreshJob();
        if (keep) RefreshTree();
        else RefreshAll();
        for (int i = 0; i < bag.Count; i++) PushSlot(i);
    }

    // ---- status events (UIStatusEventDispatcher::NotifyStatusChanged, uistatuseventlistener.cpp:257) ----------------------

    /// <summary>vfunc_oa0_7 @0x140ec7750 (:873), event 4 (OnJob modes 0, 2 and 7 of the local player,
    /// scenestategame.cpp:7463-7509): the window closes.</summary>
    public void OnJobChanged() => Close();

    /// <summary>CSceneStateGame::OnJob @0x14171f8a0 (scenestategame.cpp:7456-7513) for the local player, after the packet's book
    /// reached the session (<paramref name="book"/>): modes 0, 2 and 7 send status 4 (:7463, :7485, :7509), which closes the window;
    /// mode 1, the level-up book, sends none (:7473), so the window stays open and its job system takes the new book; modes 9, 10
    /// and 11 take the book and refresh an open window (FUN_140ec8220).</summary>
    public void OnJob(int mode, SkillBook book)
    {
        if (mode is 0 or 2 or 7) OnJobChanged();
        else if (mode == 1) { if (book != null) Jobs?.Read(book); }
        else if (mode is 9 or 10 or 11 && book != null) { Jobs?.Read(book); RefreshSlotsIfShown(); }
    }

    /// <summary>vfunc_oa0_9 @0x140ec76d0 (:879), event 6 (OnLevelUp, scenestategame.cpp:9563): the shown tab's preview takes the
    /// level, then RefreshJob and RefreshTree.</summary>
    public void OnLevelChanged(int level)
    {
        Jobs?.FollowLevel(level);
        if (sim == null) return;
        sim.SetLevel(level);
        RefreshJob();
        RefreshTree();
    }

    /// <summary>vfunc_oa0_28 @0x140ec77b0 (:889), event 0xf (OnSkillPoint, scenestategame.cpp:4241): the shown tab's preview takes
    /// the per-rank points (DAT_143ab32f8; the bonus m_n179c is not reapplied), then RefreshJob and RefreshTree.</summary>
    public void OnSkillPointsChanged()
    {
        if (sim == null) return;
        sim.SetExtraPoints(Points.ByRank);
        RefreshJob();
        RefreshTree();
    }

    /// <summary>vfunc_oa0_21 @0x140ec7830 (:899), event 0xe (the skill tier options changed, PC::vfunc_53 pc.cpp:4474): RefreshJob
    /// and RefreshTree. The HUD calls it on <see cref="StatusEvent.SkillTier"/>.</summary>
    public void OnSkillTierChanged()
    {
        if (sim == null) return;
        RefreshJob();
        RefreshTree();
    }

    void PushSlot(int i)
    {
        Host.Push(SlotName(i));
        Native?.SlotChanged(i);
    }

    /// <summary>The binding of a book slot.</summary>
    public static string SlotName(int i) => BagName + "." + i.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>RefreshJob @0x140ecb540 (:662).</summary>
    void RefreshJob()
    {
        RefreshJobSkills(Jobs?.JobGroupId ?? 0);
        RefreshRemainPoint();
        RefreshPoints();
    }

    /// <summary>RefreshJobSkills @0x140ecb820 (:1527): with feature 0xca the tree body's "job0" / "job1" frame and its job
    /// symbol "_&lt;job&gt;", the sub job buttons (hidden for job 1) and their icons, SetSelectedSubJobLevel; else the job
    /// symbol. The tree line shows the job's frame (hidden on the rank 2 tree with 0xca).</summary>
    void RefreshJobSkills(int job)
    {
        if (Native != null) { Native.SetJob(job, JobLevel, job != 1); return; }
        string frame = "_" + job.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (JobChange01)
        {
            if (Host.Child("m_skillTreeBody") is { } body)
            {
                string j = JobLevel == 2 ? "job1" : "job0";
                Host.Invoke(body, "gotoAndStop", j);
                if (Host.Get(body, j) is AsObject jc && Host.Get(jc, "m_jobSymbol") is AsObject sym) Host.Invoke(sym, "gotoAndStop", frame);
            }
            for (int i = 1; i < 3; i++)
            {
                if (Host.Child(i == 1 ? "m_subJobBtn0" : "m_subJobBtn1") is not AsObject btn) continue;
                Host.SetVisible(btn, !(job == 1 && i > 0));
                if (Host.Get(btn, "m_jobIconOn") is AsObject on) Host.Invoke(on, "gotoAndStop", frame);
                if (Host.Get(btn, "m_jobIconOff") is AsObject off) Host.Invoke(off, "gotoAndStop", frame);
            }
            Host.Invoke("SetSelectedSubJobLevel", (uint)(JobLevel - 1));        // UpdateSubJobLevel (:656)
        }
        else if (Host.Child("m_jobSymbol") is { } sym) Host.Invoke(sym, "gotoAndStop", frame);
        if (Host.Child("m_treeLine") is { } line)
        {
            Host.SetVisible(line, true);
            if (JobChange01 && JobLevel == 2) Host.SetVisible(line, false);
            else Host.Invoke(line, "gotoAndStop", frame);
        }
    }

    /// <summary>MyPC::GetRemainingSkillPoints (<see cref="SkillPoints.Remaining"/>) at the window's level and the book's used points.</summary>
    public int RemainingSkillPoints(int rank) =>
        Points.Remaining(rank, Level, Jobs?.GetUsedPoint(rank) ?? 0, Model.Tables.SkillPointLimitLevel1, Model.Tables.SkillPointLimitLevel2);

    /// <summary>RefreshRemainPoint @0x140ecc030 (:1463): setRemainSkillPoint(the preview's remaining points, changed from the
    /// book's), and m_point's tooltip function (OnPointClick).</summary>
    void RefreshRemainPoint()
    {
        if (sim == null) return;
        int remain = sim.GetRemainPoints(JobLevel);
        if (Native != null) { Native.SetRemainPoint(remain, RemainingSkillPoints(JobLevel) != remain); return; }
        Host.Invoke("setRemainSkillPoint", (uint)remain, RemainingSkillPoints(JobLevel) != remain);
        if (Host.Child("m_point") is AsObject point)
        {
            Host.Set(point, "externalTooltipFunction", new AsPlainFunction(Host.RT, new NativeMethod("OnPointClick", (_, _) => Host.ToAs(PointTooltip()))));
            // GetTooltipManager(2)->RegisterMouseEvent: the movie's TooltipManager (astooltipmanager.cpp:26)
            if (Host.RT.GetClass("scaleform.ms2.manager.TooltipManager") is { } tm) Host.Invoke(tm, "registerMouseEvent", point);
        }
    }

    /// <summary>GetJobSkillPoint @0x140ecb130 (:552): DAT_143ab32e8[source][m_nJobLevel].</summary>
    int GetJobSkillPoint(int source) => Points.Source(source, JobLevel);

    /// <summary>OnPointClick @0x140ec8720 (:1427): the point tooltip, total = level points + source points + bonus.</summary>
    public AsTooltip PointTooltip()
    {
        int lv1 = Model.Tables.SkillPointLimitLevel1, lv2 = Model.Tables.SkillPointLimitLevel2;
        uint baseP = (uint)JobSystem.GetLevelSkillPoint(Level, JobLevel, lv1, lv2);
        uint extra = (uint)Points.RankTotal(JobLevel);
        uint first = (uint)GetJobSkillPoint(1), second = (uint)GetJobSkillPoint(2);
        uint total = baseP + extra + (uint)Points.Extra;
        string text = JobChange01
            ? Common("s_msg_skillbook_skillpoint_tooltip_jobchange", total, baseP, second, first, (ushort)(JobLevel == 2 ? lv2 : lv1))
            : Common("s_msg_skillbook_skillpoint_tooltip", total, baseP, second, first);
        var t = new AsTooltip { ["tooltip"] = "export_common_tooltip_tooltipText" };
        t.SetTooltipAlign(4);
        t["text"] = text;
        return t;
    }

    /// <summary>RefreshPoints @0x140ecc2e0 (:1485): Save Skills enabled by a changed preview, Reset Skills by spent points, the
    /// use-tab / current-tab buttons by whether the shown tab is the one in use, auto distribute by the rank's points.</summary>
    void RefreshPoints()
    {
        if (Native != null)
        {
            Native.SetButtons(sim != null && sim.IsChanged(), HasPendingChanges(), FindTab(shownTabId) is { } shown ? shown.Id == tabId : null,
                sim != null && sim.GetTotalPoints(JobLevel) > 0);
            return;
        }
        if (Host.Child("m_applySkill") is { } apply) Host.Set(apply, "enabled", sim != null && sim.IsChanged());
        if (Host.Child("m_skillReset") is { } reset) Host.Set(reset, "enabled", HasPendingChanges());
        if (FindTab(shownTabId) is { } tab)
        {
            bool current = tab.Id == tabId;
            if (Host.Child("m_useCurrentTab") is { } use) Host.SetVisible(use, !current);
            if (Host.Child("m_currentTab") is { } cur) { Host.Set(cur, "enabled", false); Host.SetVisible(cur, current); }
        }
        if (Host.Child("m_autoDistribute") is { } auto) Host.Set(auto, "enabled", sim != null && sim.GetTotalPoints(JobLevel) > 0);
    }

    /// <summary>HasPendingChanges @0x140ecce40 (:599).</summary>
    bool HasPendingChanges()
    {
        if (sim == null) return false;
        if (shownTabId == tabId) return (Jobs?.TotalPoint ?? 0) > 0 || sim.GetSpentPoints(JobLevel) > 0;
        return sim.GetSpentPoints(JobLevel) > 0;
    }

    /// <summary>RefreshAll @0x140ecc8b0 (:1743): resetSkillTree, then setSkill for each skill of the shown rank (not extra, with
    /// skill data). A GMS2 row without a uiPosition is left out (<see cref="JobSkillData.OutOfTree"/>).</summary>
    void RefreshAll()
    {
        if (sim == null) return;
        if (Native != null) Native.ResetTree(); else Host.Invoke("resetSkillTree");
        foreach (var s in sim.EditSkills)
        {
            if (s.Extra || s.JobLevel != JobLevel || T.GetSkillData(s.Id) == null || s.Data?.OutOfTree == true) continue;
            if (FillSkill(s) is not { } info) continue;
            if (Native != null) Native.SetSkill(info); else Host.Invoke("setSkill", ToAs(info));
        }
    }

    /// <summary>RefreshTree @0x140eccbb0 (:1773): updateSkill for each skill (not extra, with skill data; not a GMS2 row out of
    /// the tree).</summary>
    void RefreshTree()
    {
        if (sim == null) return;
        foreach (var s in sim.EditSkills)
        {
            if (s.Extra || T.GetSkillData(s.Id) == null || s.Data?.OutOfTree == true) continue;
            if (FillSkill(s) is not { } info) continue;
            if (Native != null) Native.UpdateSkill(info); else Host.Invoke("updateSkill", ToAs(info));
        }
    }

    /// <summary>FillSkill @0x140ece300 (:1706).</summary>
    SkillSlotInfo? FillSkill(JobSkill s)
    {
        var d = T.GetSkillData(s.Id);
        if (d == null || s.Data == null) return null;
        bool learn = IsLearnable(s), passive = d.IsPassive, change = IsChangedSkill(s), disable = IsDisabled(s);
        bool highlight = !disable && s.Data.UiHighlight;
        return new SkillSlotInfo(slotOrder.GetValueOrDefault(s.Id), s.Data.UiX, s.Data.UiY, s.Id, passive, s.Changed, change, learn, disable, highlight,
            GetLevelText(s), sim.CanLevelDown(s.Id), sim.CanLevelUp(s.Id));
    }

    AsObject ToAs(SkillSlotInfo i) =>
        Host.Obj(("index", (uint)i.Index), ("x", i.X), ("y", i.Y), ("skillID", i.Id), ("passive", i.Passive),
            ("newSkill", i.New), ("change", i.Change), ("learn", i.Learn), ("disable", i.Disable), ("highlight", i.Highlight),
            ("currentLevel", i.Level), ("canPrevLevel", i.CanPrev ? 1 : 0), ("canNextLevel", i.CanNext ? 1 : 0));

    ushort Tier(uint id) => Jobs?.TierLevel(id) ?? 0;

    /// <summary>IsChangedSkill @0x140ecd7e0 (:1605): the preview's learnt flag or level differs from the book's.</summary>
    bool IsChangedSkill(JobSkill s) => Jobs?.FindSkill(s.Id) is { } cur && (cur.Learned != s.Learned || cur.Level != s.Level);

    /// <summary>IsLearnable @0x140ece040 (:1621): learnt, or a skill tree (tier) level.</summary>
    bool IsLearnable(JobSkill s) => s != null && (s.Learned || Tier(s.Id) > 0);

    /// <summary>IsDisabled @0x140ece160 (:1639): the level's requirements unmet, unless it has a tier level.</summary>
    bool IsDisabled(JobSkill s) => s == null || (!sim.CheckRequirements(s.Id, s.Level) && Tier(s.Id) == 0);

    /// <summary>GetLevelValue @0x140ecdd90 (:1657): learnable: min(max level, learnt level + tier); else the level.</summary>
    public ushort GetLevelValue(JobSkill s)
    {
        if (s == null) return 0;
        if (!IsLearnable(s)) return s.Level;
        var d = T.GetSkillData(s.Id);
        if (d == null) return 0;
        int owned = s.Learned ? s.Level : 0;
        return (ushort)Math.Min((int)d.MaxLevelRaw, owned + Tier(s.Id));
    }

    /// <summary>GetLevelText @0x140ecd960 (:1679): "level/max" (0 when not learnable) in the changed, tier or plain format.</summary>
    string GetLevelText(JobSkill s)
    {
        ushort level = GetLevelValue(s);
        if (!IsLearnable(s)) level = 0;
        var d = T.GetSkillData(s.Id);
        if (d == null) return "";
        ushort max = T.MaxLevel(d);
        if (IsChangedSkill(s)) return Common("s_msg_skillbook_job_and_level_change", level, max);
        if (Tier(s.Id) > 0) return Common("s_mag_skillbook_job_and_level_tier", level, max);
        return Common("s_mag_skillbook_job_and_level", level, max);
    }

    // ---- the slot bag -------------------------------------------------------------------------------------------------

    /// <summary>
    /// BookSlot::vfunc_8 @0x140a367a0 (bookslot.cpp:84): ASSlot(2).FUN_1409c4360(skill, 0x401) (asitemslot.cpp:1408): the skill
    /// data's icon path, upgradeCondition (CanUpgrade with the rank's remaining points), disable = not learnt, and a passive
    /// skill's disableDrag. Other names go to the base.
    /// </summary>
    public override object GetBinding(string name)
    {
        if (!name.StartsWith(BagName + ".", StringComparison.Ordinal) || !int.TryParse(name.AsSpan(BagName.Length + 1), out int i))
            return base.GetBinding(name);
        if (SlotLook(i) is not { } look) return null;
        var slot = new List<(string, object)>
        {
            ("iconPath", look.Icon),
            ("upgradeCondition", look.Upgrade),
            ("disable", look.Learned ? 0 : 1),
        };
        if (look.NoDrag) slot.Add(("disableDrag", 1));
        return Host.Obj(slot.ToArray());
    }

    /// <summary>What the book slot shows (<see cref="GetBinding"/>), null for a slot that is not there.</summary>
    public SkillSlotLook? SlotLook(int i)
    {
        if (i < 0 || i >= bag.Count) return null;
        var s = bag[i];
        return T.GetSkillData(s.Id) is { } d ? new SkillSlotLook(d.Icon, CanUpgrade(s, RemainingSkillPoints(s.JobLevel)), s.Learned, d.IsPassive) : null;
    }

    /// <summary>The book slot index of a name ("skillTreeSlot.&lt;i&gt;" inside the bag), else -1.</summary>
    int BookSlotIndex(string name) =>
        name != null && name.StartsWith(BagName + ".", StringComparison.Ordinal)
        && int.TryParse(name.AsSpan(BagName.Length + 1), System.Globalization.NumberStyles.None, null, out int i) && i < bag.Count ? i : -1;

    /// <summary>A BookSlot of the bag (DynamicCast&lt;DragSlot&gt; of its binding).</summary>
    public bool IsDragSlot(string name) => BookSlotIndex(name) >= 0;

    /// <summary>DragSlot::vfunc_10: the slot pushed again.</summary>
    public void RefreshSlot(string name) { if (BookSlotIndex(name) is >= 0 and var i) PushSlot(i); }

    /// <summary>BookSlot::vfunc_18 @0x140a36730 (bookslot.cpp:69): the source and the slot pushed again, nothing else.</summary>
    public void SlotDroppedOn(string name, string source, IDragSlotOwner sourceOwner)
    {
        sourceOwner?.RefreshSlot(source);
        RefreshSlot(name);
    }

    /// <summary>BookSlot keeps DragSlot's vfunc_12 and vfunc_17 (dragslot.cpp:51, :95: vfunc_17 is vfunc_12), so either branch
    /// of the open FUN_1422aeed0(2) pick pushes the slot again.</summary>
    public void SlotDropUnresolved(string name) => RefreshSlot(name);

    /// <summary>BookSlot::FUN_140a366a0 @0x140a366a0 (bookslot.cpp:54): the slot's skill id (JobSkill::GetID), 0 for a name
    /// that is not a book slot.</summary>
    public uint BookSkillId(string name) => BookSlotIndex(name) is var i and >= 0 ? bag[i].Id : 0;

    public override IEnumerable<string> GetBagSlotBindings(string bag) =>
        bag == BagName ? Enumerable.Range(0, this.bag.Count).Select(SlotName) : Array.Empty<string>();

    /// <summary>CanUpgrade @0x140ecf630 (:1801): not learnt: CanLearn; else CanLevelUp. The check argument is the rank's
    /// remaining points (0 = no).</summary>
    public bool CanUpgrade(JobSkill s, int check) => CanUpgrade(Jobs, T, Level, IsQuestRewarded, s, check);

    /// <summary>
    /// UISkillBookTreeDialog::CanUpgrade (@0x140ecf630, uiskillbookautodistributedialog.cpp:1801) over explicit player state
    /// so <see cref="GameMenuController.UpdateSkillUpgradeNotify"/> can check without opening the skill book dialog.
    /// </summary>
    public static bool CanUpgrade(JobSystem jobs, SkillTables tables, int playerLevel, Func<uint, bool> isQuestRewarded, JobSkill s, int check)
    {
        if (s == null || jobs == null || tables == null) return false;
        if (!s.Learned) return CanLearn(jobs, playerLevel, isQuestRewarded, s.Id, s.Level, check);
        return CanLevelUp(jobs, tables, playerLevel, isQuestRewarded, s.Id, s.Level, check);
    }

    /// <summary>
    /// UIGameMenuDialog::UpdateSkillUpgradeNotify (@0x141938700, uigamemenudialog.cpp:1256-1275): walks
    /// JobSystem::GetSkills(false, true) and returns true on the first skill that passes <see cref="CanUpgrade"/> with its
    /// rank's remaining skill points.
    /// </summary>
    public static bool HasUpgradableSkill(JobSystem jobs, SkillTables tables, int playerLevel,
        Func<int, int> remainingSkillPoints, Func<uint, bool> isQuestRewarded)
    {
        if (jobs == null || tables == null || remainingSkillPoints == null) return false;
        foreach (var s in jobs.GetSkills(false, true))
            if (CanUpgrade(jobs, tables, playerLevel, isQuestRewarded, s, remainingSkillPoints(s.JobLevel)))
                return true;
        return false;
    }

    /// <summary>CanLevelUp @0x140ecf740 (:1813).</summary>
    static bool CanLevelUp(JobSystem jobs, SkillTables tables, int playerLevel, Func<uint, bool> isQuestRewarded, uint id, ushort level, int check)
    {
        if (check == 0) return false;
        var d = tables.GetSkillData(id);
        if (d == null || tables.MaxLevel(d) <= level) return false;
        return CanReachLevel(jobs, playerLevel, isQuestRewarded, id, (ushort)(level + 1), check);
    }

    /// <summary>CanLearn @0x140ecf840 (:1829).</summary>
    static bool CanLearn(JobSystem jobs, int playerLevel, Func<uint, bool> isQuestRewarded, uint id, ushort level, int check)
    {
        if (level > 1 || jobs == null) return false;
        if (jobs.IsLearned(id)) return false;
        return CanReachLevel(jobs, playerLevel, isQuestRewarded, id, level, check);
    }

    /// <summary>CanReachLevel @0x140ecf8d0 (:1842): against the player's book (not the preview): the level the skill level
    /// needs, a rank the player has, the required skills learnt at their levels, the required quest rewarded.</summary>
    static bool CanReachLevel(JobSystem jobs, int playerLevel, Func<uint, bool> isQuestRewarded, uint id, ushort level, int check)
    {
        if (check == 0 || jobs?.Job is not { } job) return false;
        var data = job.FindSkill(id);
        if (data == null) return true;
        if (data.GetRequireLevel(level) > playerLevel) return false;
        if (jobs.FindSkill(id) is not { } s) return false;
        if (s.JobLevel > JobTable.GetJobRank(jobs.SubJob)) return false;
        for (int i = 0; i < data.RequireSkillIds.Count; i++)
        {
            if (!jobs.IsLearned(data.RequireSkillIds[i])) return false;
            if (jobs.SkillLevel(data.RequireSkillIds[i]) < data.RequireSkillLevel(i)) return false;
        }
        return data.RequireQuestId == 0 || (isQuestRewarded != null && isQuestRewarded(data.RequireQuestId));
    }

    // ---- vfunc_45 / vfunc_28 ------------------------------------------------------------------------------------------

    /// <summary>vfunc_45 @0x140ec5820 (:2046): the skill tooltip at the shown level; the next level's (when below the max, one
    /// up when learnable) and the previous level's (when it can go down), both aligned 7 with an empty enablePuton.</summary>
    public override IDictionary<string, object> GetUserData(string name, object[] args)
    {
        if (sim == null || SkillTooltip == null) return base.GetUserData(name, args);
        uint id = args.Length > 0 ? (uint)Rt.ToNumber(args[0]) : 0;
        if (string.Equals(name, "getTooltipFromSkillID", StringComparison.OrdinalIgnoreCase))
            return sim.GetEditSkill(id) is { } s ? SkillTooltip(this, s.Id, GetLevelValue(s)) : null;
        if (string.Equals(name, "getTooltipFromNextLevel", StringComparison.OrdinalIgnoreCase))
        {
            if (sim.GetEditSkill(id) is not { } s || T.GetSkillData(id) is not { } d) return null;
            ushort level = GetLevelValue(s);
            if (!(T.MaxLevel(d) > level)) return null;
            int next = IsLearnable(s) ? level + 1 : level;
            return Shifted(SkillTooltip(this, s.Id, next));
        }
        if (string.Equals(name, "getTooltipFromPrevLevel", StringComparison.OrdinalIgnoreCase))
        {
            if (!sim.CanLevelDown(id) || sim.GetEditSkill(id) is not { } s || s.Level == 1) return null;
            return Shifted(SkillTooltip(this, s.Id, s.Level - 1));
        }
        return base.GetUserData(name, args);
    }

    static AsTooltip Shifted(AsTooltip t)
    {
        if (t == null) return null;
        t.SetTooltipAlign(7);
        t["enablePuton"] = "";
        return t;
    }

    /// <summary>vfunc_28 @0x140ec5e20 (:2109): only after the tab packet (m_n290). The preview's +/- (SkillPointUp / Down), the
    /// required skill marks and a tab switch are local; apply and reset send; the rest are raised unsent.</summary>
    public override bool OnCallback(string name, object[] args)
    {
        if (!ready) return false;
        switch (name)
        {
            case "onSkillPointUp": if (WaitServer) return false; SkillPointUp((uint)Rt.ToNumber(args.ElementAtOrDefault(0))); return true;
            case "onSkillPointDown": if (WaitServer) return false; SkillPointDown((uint)Rt.ToNumber(args.ElementAtOrDefault(0))); return true;
            case "onRequireSkillEffect":
                // ASData pops in call order: the flag, then the skill id
                RequireSkillEffect((uint)Rt.ToNumber(args.ElementAtOrDefault(1)), Rt.ToBoolean(args.ElementAtOrDefault(0)));
                return true;
            case "onChangeTab":
                if (WaitServer) return false;
                if (ulong.TryParse(Rt.ToString(args.ElementAtOrDefault(0)), out var tab))      // ParseUInt64W
                {
                    SelectTab((long)tab);
                    RefreshSlots(true);
                }
                return false;
            case "onApplySkill":
                if (WaitServer) return false;
                return ApplySkill();
            case "onResetSkill":
                if (WaitServer) return false;
                PromptReset();
                return true;
            case "onAutoDistribute":
                if (WaitServer) return false;
                ApplyAutoDistribute();
                return true;
            case "onUseTab":
                if (WaitServer) return false;   // vfunc_28 m_nWaitServer guard
                PromptChangeTab();
                return true;
            case "OnRegisterShortcutkey":
                // :2192, no m_nWaitServer check: the movie's right click on a learnt, enabled, unchanged, non-passive slot
                // (the tree slot's SkillSlot, its rightClick listener onRegisterShortcutkey) passes the skill id
                if (args.Length == 0) return false;     // SetArgsIfAny
                RegisterShortcut?.Invoke((int)(uint)Rt.ToNumber(args[0]));
                return true;
            case "onRenameTab":
                if (WaitServer) return false;
                if (ulong.TryParse(Rt.ToString(args.ElementAtOrDefault(0)), out var renameId))     // ParseUInt64W
                    PromptRenameTab((long)renameId, Rt.ToString(args.ElementAtOrDefault(1)) ?? "");
                return false;                   // the client's handler ends without a result after the box
            case "onAddTab":
                if (WaitServer) return false;
                return AddTabClicked();
            case "onChangeSubJob":
                if (WaitServer) return false;
                return args.Length > 0 && ChangeSubJob((int)Rt.ToNumber(args[0]) + 1);      // SetArgsIfAny
            case "onRemoveTab":
                // The client's dispatch (uiskillbookautodistributedialog.cpp:2211-2301) handles onChangeTab, onRenameTab, onAddTab,
                // onChangeSubJob and onLapenshardBtn only; any other method ends at "return 0".
                return false;
            case "onLapenshardBtn":
                // ToggleDialog(0x4f6d) (:2301): the host toggles the lapenshard window.
                Button?.Invoke(name);
                return true;
        }
        return false;
    }

    string TabPriceIcon()
    {
        bool rainbow = Feature(0x43);
        return Shop.ShopController.CurrencyIcon(rainbow ? 10 : 3, 0, rainbow).Icon;
    }

    /// <summary>onAddTab (:2242): three tabs at most; below the tab limit the name box, else the paid-tab box (price from the
    /// constant; the icon FUN_1418fe870 of currency 10 with feature 0x43 (FUN_14036d6d0), the rainbow merat, else of 3, the
    /// merat) with the coupon checkbox.</summary>
    bool AddTabClicked()
    {
        if (tabs.Count >= 3) return false;
        if (tabs.Count < maxTabs)
        {
            PromptAddTab();
            return true;
        }
        var box = MessageBoxQueue.CreateWithCallback(Common("s_skillbook_tree_config_payment_add_tab", TabPrice(), TabPriceIcon()), 0x19, OnAddTabPayConfirm);
        box.SetButtonPreset(1);
        bool coupon = HasTabCoupon();
        box.SetCheckbox0(Common("s_skillbook_tree_config_payment_add_tab_coupon"), coupon);
        box.Check0Enabled = coupon;
        ShowBox(box);
        return true;
    }

    /// <summary>PromptAddTab @0x140ecf3d0 (:859).</summary>
    void PromptAddTab()
    {
        var box = MessageBoxQueue.CreateWithCallback(Common("s_skillbook_tree_config_add_tab"), 10, OnAddTabConfirm);
        box.SetInput(0, "", 10, 0, 0);
        ShowBox(box);
    }

    /// <summary>OnAddTabConfirm @0x140ec8d30: a full tab list or an empty name keeps the box; the platform's AddTab command then adds
    /// the tab (AddPaidTab). The client makes no name check here (the rename box does, OnRenameConfirm).</summary>
    bool OnAddTabConfirm(int result, MessageBoxData box)
    {
        if (result != 0) return true;
        if (tabs.Count >= maxTabs) return false;
        string text = InputText(box) ?? "";
        string name = text.Substring(text.IndexOf(',') + 1);
        if (name.Length == 0) return false;
        return !PlatformAddTab(name) || AddPaidTab(name);
    }

    /// <summary>AddPaidTab @0x140ec9130 (:715).</summary>
    bool AddPaidTab(string name)
    {
        SelectTab(AddTab(name, true));
        SaveTree(shownTabId, 0, 0);
        RefreshTabButtons(true);
        RefreshSlots(false);
        return true;
    }

    /// <summary>HasMoney: CClientPlatformBase::vfunc_41 @0x140c75c80 (ms2clientplatformbase.cpp:328): only with feature 0x43
    /// (RedMerat, FUN_14036d650) and a GM level of 52 and up, the red merat balance covers the price.</summary>
    bool HasRedMeratFor(uint price) => Feature(0x43) && GmLevel() >= 52 && RedMeratBalance() - price >= 0;

    /// <summary>OnAddTabPayConfirm @0x140ec8f60: with the coupon (item tag 0x76 held) or the price payable (HasMoney, then
    /// HasMeret), mode 4 and wait for the server; else the platform payment box (FUN_141add1f0).</summary>
    bool OnAddTabPayConfirm(int result, MessageBoxData box)
    {
        if (result != 0) return true;
        if (tabs.Count >= 3) return false;
        bool coupon = CheckboxChecked(box, 0);
        bool hasCoupon = coupon && HasTabCoupon();
        uint price = TabPrice();
        if (!hasCoupon && !HasRedMeratFor(price) && !CanPayTab(price)) { PaymentShort?.Invoke(); return true; }
        if (TrySend(new SkillBookTreeAddPaid(coupon))) WaitServer = true;
        return true;
    }

    /// <summary>onChangeSubJob (:2272): the rank the button stands for; the same one does nothing, one above the sub job's rank
    /// shows the notice and puts the button back, else the slots are rebuilt for it.</summary>
    bool ChangeSubJob(int job)
    {
        if (job == JobLevel) return true;
        if (Jobs == null) return false;
        if (JobTable.GetJobRank(Jobs.SubJob) < job)
        {
            SystemNotice?.Invoke(Common("s_skillbook_tree_disable_sub_job_skill"));
            if (Native == null) Host.Invoke("SetSelectedSubJobLevel", (uint)(JobLevel - 1));        // UpdateSubJobLevel (:656)
            return true;
        }
        JobLevel = job;
        RefreshSlots(false);
        return true;
    }

    /// <summary>onRenameTab (:2162): a type 10 box s_skillbook_tree_config_rename_tab with the name in its input (10 chars) and the tab id.</summary>
    void PromptRenameTab(long id, string name)
    {
        var box = MessageBoxQueue.CreateWithCallback(Common("s_skillbook_tree_config_rename_tab"), 10, OnRenameConfirm);
        box.SetInput(0, name, 10, 0, 0);
        box.Append(id);
        ShowBox(box);
    }

    /// <summary>OnRenameConfirm @0x140ec8b20: on yes, the input's text after the first ','; empty is refused, a banned name shows its
    /// notice, else RequestSkillBookTree mode 2 and the box closes. The name is renamed when the server answers (OnSkillBookTree).</summary>
    bool OnRenameConfirm(int result, MessageBoxData box)
    {
        if (result != 0) return true;
        string text = InputText(box) ?? "";
        string name = text.Substring(text.IndexOf(',') + 1);
        long id = box.ArgLong(0, 0);
        if (name.Length == 0) return false;
        if (CheckEntryName(name) is { } msg) { SystemNotice?.Invoke(msg); return false; }
        TrySend(new SkillBookTreeRename(id, name));
        return true;
    }

    /// <summary>PromptChangeTab @0x140ec9fd0 (:1165): CanApply, CheckApply(true), then the shown tab's name in a type 1 box
    /// s_skillbook_tree_config_change_tab.</summary>
    void PromptChangeTab()
    {
        if (!CanApply()) return;
        if (CheckApply(true)) return;
        if (FindTab(shownTabId) is not { } tab) return;
        ShowBox(MessageBoxQueue.CreateWithCallback(Common("s_skillbook_tree_config_change_tab", tab.Name), 1, OnApplyTabConfirm));
    }

    /// <summary>OnApplyTabConfirm @0x140eca8c0 (:1018): yes makes the shown tab the one in use, saves it (RequestTree(0, 1, 0)), sends
    /// every rank (RequestJob(0, 1, 0)) and shows the notice s_skillbook_tree_config_apply_tab with the tab's name.</summary>
    bool OnApplyTabConfirm(int result, MessageBoxData box)
    {
        if (result != 0) return true;
        if (FindTab(shownTabId) is not { } tab) return false;
        tabId = tab.Id;
        SaveTree(0, 1, 0);
        if (!RequestJob(false, true, 0)) return true;
        SystemNotice?.Invoke(Common("s_skillbook_tree_config_apply_tab", tab.Name));
        return true;
    }

    /// <summary>Escape in the key walk: vfunc_69, the same guarded close as the close button.</summary>
    public override void EscapeClose() => RequestClose();

    /// <summary>The close button and Escape (UIDialog vfunc_69 / vfunc_70: vfunc_71 first, vfunc_67 when it returns 0).</summary>
    public void RequestClose()
    {
        if (!CloseGuard()) Close();
    }

    public override bool OnCallbackBeforeDialog(string name, object[] args)
    {
        if (!string.Equals(name, "onCloseDialog", StringComparison.OrdinalIgnoreCase)) return false;
        RequestClose();
        return true;
    }

    /// <summary>vfunc_71 @0x140ec7420 (:907): with a changed preview in any tab the close is asked and true is returned, but with
    /// the platform busy (CheckApply(false), no notice) the window closes at once, nothing saved; nothing changed: false.</summary>
    bool CloseGuard()
    {
        if (!simulators.Values.Any(s => s.IsChanged())) return false;
        if (CheckApply(false)) { Close(); return true; }
        ShowBox(MessageBoxQueue.CreateWithCallback(Common("s_msg_skillbook_close_apply_msg"), 1, OnCloseConfirm));
        return true;
    }

    /// <summary>OnCloseConfirm @0x140eca7e0 (:936): yes saves every tab, shows the tab in use, sends the apply and the notice;
    /// then the box closes and the window with it (vfunc_67), also on no.</summary>
    bool OnCloseConfirm(int result, MessageBoxData box)
    {
        if (result == 0)
        {
            SaveTree(0, 0, 0);
            SelectTab(tabId);
            if (RequestJob(false, false, 0)) ChatLine?.Invoke(Common("s_msg_skillbook_apply_skill"), 0x14);
        }
        Close();
        return true;
    }

    /// <summary>Table/skillAutoDistribute.xml (LoadAutoDistribute @0x140eccf50).</summary>
    public AutoDistributeTable AutoTable = AutoDistributeTable.Empty;
    /// <summary>The auto distribute dialog (UISkillBookAutoDistributeDialog, UI id 0x4f20) is opened with the presets the player's
    /// sub job can use; it answers with <see cref="ApplyDistribute"/>.</summary>
    public Action<IReadOnlyList<AutoDistributePreset>> OpenAutoDistribute;

    /// <summary>RegisterShortcut @0x140ec91c0 (:708): FUN_14092fac0(skill, 0, 0, CKeyTable::FUN_140a700b0, the key table's
    /// page), the skill put on the first free quick slot of the page (<see cref="MainPlayerInfoController.AddSkillFromBook"/>).</summary>
    public Action<int> RegisterShortcut;

    /// <summary>The auto distribute dialog's UIDialog::vfunc_55 (@0x1419247d0, uidialog.cpp:487: m_68 &amp;&amp; m_c0 == 2, closed
    /// with its close tween done). A dialog not made yet counts as closed (UIDialog's ctor leaves m_68 1 and m_c0 2).</summary>
    public Func<bool> AutoDistributeClosed = () => true;
    /// <summary>The auto distribute dialog's vfunc_67 (Close).</summary>
    public Action CloseAutoDistribute;

    /// <summary>ApplyAutoDistribute @0x140eca230 (:1318): CanApply, CheckApply(true), the presets of the player's job group (none:
    /// nothing), then UIDialog::FUN_1419246f0 (uidialog.cpp:455) on the dialog: a closed dialog (vfunc_55, :1336) takes the names of
    /// the presets for the sub job and opens; an open one (or one still in its close tween) is closed, its names kept.</summary>
    void ApplyAutoDistribute()
    {
        if (!CanApply() || CheckApply(true) || Jobs == null) return;
        if (!AutoTable.HasPresets(Jobs.JobGroupId)) return;   // the client returns only on an empty list for the job group
        if (!AutoDistributeClosed()) { CloseAutoDistribute?.Invoke(); return; }
        OpenAutoDistribute?.Invoke(AutoTable.For(Jobs.JobGroupId, Jobs.SubJob) ?? new List<AutoDistributePreset>());
    }

    /// <summary>ApplyDistribute @0x140ec8280 (:1272): the chosen preset of the job group's list the sub job can use; the preview is
    /// reset and spends the preset's points (SkillPointSimulator.AutoDistribute; false: nothing more). On the tab in use the tabs are
    /// saved and Job mode 0xb is sent (RequestJob, confirmed); on another tab it is saved, the slots refreshed and the fixed sound
    /// plays. The notice s_msg_skillbook_auto_distribute_skill follows.</summary>
    public void ApplyDistribute(int index)
    {
        if (Jobs == null || sim == null) return;
        var presets = AutoTable.For(Jobs.JobGroupId, Jobs.SubJob);
        if (presets == null || index < 0 || index >= presets.Count) return;
        var p = presets[index];
        if (!sim.AutoDistribute(p.SkillIds.ToList(), p.SkillPoints.ToList())) return;
        if (shownTabId == tabId)
        {
            SaveTree(shownTabId, 0, 0);
            if (!RequestJob(true, false, 0)) return;
        }
        else
        {
            SaveTree(shownTabId, 0, 0);
            RefreshSlots(true);
            Sound?.Invoke("System_Skillbook_Skill_Fixed_01");
        }
        ChatLine?.Invoke(Common("s_msg_skillbook_auto_distribute_skill"), 0x14);
    }

    /// <summary>CanApply @0x140ecd4b0 (:612): not in battle and not in a field that limits the skill set; each refusal shows its box.</summary>
    bool CanApply()
    {
        if (InBattle()) { ShowBox(MessageBoxQueue.Create(0, Common("s_msg_skillbook_set_disable_battle"), null, "")); return false; }
        if (FieldLimitsSkillSet()) { ShowBox(MessageBoxQueue.Create(0, Common("s_msg_skillbook_set_disable_field"), null, "")); return false; }
        return true;
    }

    /// <summary>CheckApply @0x140ecd6d0 (:632): the platform state is busy (1): with bNotify the notice, FUN_14028dee0(0x688, the
    /// constant at +0x6aa8, BlockFormat(0x5c0)) = s_system_property_protection_time with the number and the word s_word_skill, in a
    /// plain box; true holds the caller back. Display only: the window sends nothing either way.</summary>
    bool CheckApply(bool notify)
    {
        if (!PlatformBusy()) return false;
        if (notify) ShowBox(MessageBoxQueue.Create(0, BusyNoticeText(), null, ""));
        return true;
    }

    string BusyNoticeText()
    {
        return Ms2.Quest.ClientFormat.Format(MessageBoxData.Common(0x688), PlatformBusyValue(), MessageBoxData.Common(0x5c0));
    }

    /// <summary>The apply branch of vfunc_28 (:2118): CanApply, CheckApply(true), then with feature 0xca and a sub job of rank above 1 the rank box (OnApplyConfirm answers
    /// it), otherwise RequestTree, RequestJob for every rank and the notice s_msg_skillbook_apply_skill.</summary>
    bool ApplySkill()
    {
        if (!CanApply() || CheckApply(true)) return false;   // the callback answers 0 (:2122-2125)
        if (Feature(0xca) && Jobs != null)
        {
            int rank = JobTable.GetJobRank(Jobs.SubJob);
            if (rank > 1)
            {
                var box = MessageBoxQueue.CreateWithCallback(Common("s_msg_skillbook_apply_skill_joblevel"), 0x19, OnApplyConfirm);
                box.SetButtonPreset(1);
                box.MustCheck = true;
                box.SetCheckbox0(Common("s_msg_skillbook_skill_level_0"), JobLevel == 1);
                box.SetCheckbox1(Common("s_msg_skillbook_skill_level_1"), JobLevel == 2);
                box.Append(rank);
                ShowBox(box);
                return true;
            }
        }
        SaveTree(shownTabId, 0, 0);
        if (RequestJob(false, false, 0)) ChatLine?.Invoke(Common("s_msg_skillbook_apply_skill"), 0x14);
        return true;
    }

    /// <summary>OnApplyConfirm @0x140eca690 (:992): button 0 reads the rank from the two checkboxes (both: 0, the first: 1, the
    /// second: 2; none: 0) when the box carries a sub job rank above 1, then RequestTree, RequestJob and the notice. The layer
    /// takes the next box after the callback.</summary>
    bool OnApplyConfirm(int result, MessageBoxData box)
    {
        if (result != 0) return true;
        int rank = 0;
        if (box.ArgInt(0, 0) > 1)
        {
            bool first = CheckboxChecked(box, 0), second = CheckboxChecked(box, 1);
            if (first && second) rank = 0;
            else if (first) rank = 1;
            else if (second) rank = 2;
        }
        SaveTree(shownTabId, 0, rank);
        if (RequestJob(false, false, rank)) ChatLine?.Invoke(Common("s_msg_skillbook_apply_skill"), 0x14);
        return true;
    }

    /// <summary>PromptReset @0x140ec9610 (:1235): CanApply, then only with pending changes, then CheckApply(true). With feature 0xca the box carries the sub job rank; a rank above 0 adds the two
    /// rank checkboxes (the global client's rank counts from 0, so there only a second rank does). OnResetConfirm answers it.</summary>
    void PromptReset()
    {
        if (!CanApply()) return;
        if (!HasPendingChanges()) return;
        if (CheckApply(true)) return;
        MessageBoxData box;
        if (Feature(0xca))
        {
            if (Jobs == null) return;
            int rank = JobTable.GetJobRank(Jobs.SubJob);
            if (rank > (IsGms2 ? 1 : 0))
            {
                box = MessageBoxQueue.CreateWithCallback(Common("s_msg_skillbook_reset_desc"), 0x19, OnResetConfirm);
                box.SetButtonPreset(1);
                box.MustCheck = true;
                box.SetCheckbox0(Common("s_msg_skillbook_skill_level_0"), JobLevel == 1);
                box.SetCheckbox1(Common("s_msg_skillbook_skill_level_1"), JobLevel == 2);
            }
            else box = MessageBoxQueue.CreateWithCallback(Common("s_msg_skillbook_reset_desc"), 1, OnResetConfirm);
            box.Append(rank);
        }
        else box = MessageBoxQueue.CreateWithCallback(Common("s_msg_skillbook_reset_desc"), 1, OnResetConfirm);
        ShowBox(box);
    }

    /// <summary>OnResetConfirm @0x140eca480 (:950): button 0 takes the rank from the checkboxes (feature 0xca, box argument above
    /// 1: both 0, the first 1, the second 2), resets that rank in the preview, saves the tab, and for the tab in use sends Job
    /// mode 10 and waits, else refreshes the slots; the notice s_msg_skillbook_reset_skill. The layer takes the next box.</summary>
    bool OnResetConfirm(int result, MessageBoxData box)
    {
        if (result != 0 || sim == null) return true;
        int rank = 0;
        if (Feature(0xca) && box.ArgInt(0, 0) > 1)
        {
            bool first = CheckboxChecked(box, 0), second = CheckboxChecked(box, 1);
            if (first && second) rank = 0;
            else if (first) rank = 1;
            else if (second) rank = 2;
        }
        sim.ResetRank(rank);
        SaveTree(shownTabId, 0, rank);
        if (shownTabId == tabId)
        {
            if (!TrySend(new JobResetRequest(rank))) return true;   // nothing went out: no wait, no notice
            WaitServer = true;
        }
        else RefreshSlots(true);
        ChatLine?.Invoke(Common("s_msg_skillbook_reset_skill"), 0x14);
        return true;
    }

    /// <summary>The longest tab name a tab keeps: CString::Left(10) in CSkillBookTreeTabConfig::Write / Read (the server takes 64).</summary>
    const int TabNameMax = 10;

    static string LeftTen(string name) => name.Length > TabNameMax ? name.Substring(0, TabNameMax) : name;

    /// <summary>RequestTree @0x140ec9c20 (:1122), mode 1: with <paramref name="keep"/> 0 the tab (all with id 0) takes the used
    /// points of its preview for the rank; then the tabs are saved, the tab in use first.</summary>
    void SaveTree(long id, int keep, int rank)
    {
        if (keep == 0)
        {
            foreach (var t in tabs)
            {
                if (id != 0 && t.Id != id) continue;
                if (!simulators.TryGetValue(t.Id, out var s)) continue;
                t.Slots.Clear();
                foreach (var (skill, pts) in s.GetUsedPoints(rank)) t.Slots[skill] = (uint)pts;
            }
        }
        for (int i = 0; i < tabs.Count; i++)                      // CSkillBookTreeTabConfig::Write @0x14026a6e0 keeps the left ten characters
            if (tabs[i].Name.Length > TabNameMax) tabs[i] = tabs[i] with { Name = LeftTen(tabs[i].Name) };
        TrySend(new SkillBookTreeSave(tabId, id, rank, tabs.Select(t =>
            new SkillTreeTab(t.Id, t.Name, t.Slots.Select(kv => ((int)kv.Key, (int)kv.Value)).ToList())).ToList()));
    }

    /// <summary>RequestJob @0x140ec9200 (:1180): the preview must validate; a tab not in use is only saved (RequestTree with the
    /// arguments as the client passes them); otherwise Job mode 9 (0xb confirmed) carries the merged (all: the snapshot) skills,
    /// the wait starts, the changed skills play their effect, the preview commits and the fixed sound plays.</summary>
    /// <returns>False when the Job packet went nowhere: nothing waits, plays or commits then, and the caller shows no notice.</returns>
    bool RequestJob(bool confirm, bool all, int rank)
    {
        if (sim == null || !CanApply()) return true;
        if (!sim.Validate(out _)) return true;
        if (shownTabId != tabId)
        {
            SaveTree(shownTabId, rank, 0);
            return true;
        }
        var skills = all ? sim.GetSnapshot(0) : sim.GetMerged(rank);
        if (!TrySend(new JobSkillsRequest(confirm ? 0xb : 9, skills.Select(k => ((int)k.Id, (int)k.Level, k.Learned)).ToList()))) return false;   // nothing went out: keep the preview, no wait, no effect, no sound
        WaitServer = true;
        var applied = new List<JobSkill>();
        if (!all)
        {
            applied = sim.GetChanged(rank);
            sim.Commit(rank);
        }
        foreach (var k in applied) PlayChangeEffect(k.Id);
        Sound?.Invoke("System_Skillbook_Skill_Fixed_01");
        return true;
    }

    /// <summary>RefreshSlotsIfShown @0x140ec8220 (:699), called by OnJob modes 9, 10 and 11 of the local player
    /// (scenestategame.cpp:7513) after the job system took the packet's book: an open window refreshes its slots and the wait ends.</summary>
    public void RefreshSlotsIfShown()
    {
        if (!ready || sim == null) return;
        RefreshSlots(true);
        WaitServer = false;
    }

    void PlayChangeEffect(uint id)
    {
        if (Native != null) Native.PlayChangeEffect(id);
        else Host.Invoke("playChangeEffect", id);
    }

    /// <summary>SkillPointUp @0x140ecaa30 (:1355): the preview one level up, the tree updated, the change effect, the job part.</summary>
    void SkillPointUp(uint id)
    {
        if (sim == null) return;
        sim.LevelUp(id);
        RefreshTree();
        PlayChangeEffect(id);
        RefreshJob();
    }

    /// <summary>SkillPointDown @0x140ecaab0 (:1366): the preview one level down; when a learnt skill needs it, the notice
    /// s_msg_skillbook_require_learn_skill with that skill's name (string table 4), :1373.</summary>
    void SkillPointDown(uint id)
    {
        if (sim == null) return;
        if (!sim.LevelDown(id, out uint bad))
        {
            SystemNotice?.Invoke(Common("s_msg_skillbook_require_learn_skill", Model.Tables.SkillName(bad)));
            return;
        }
        RefreshTree();
        PlayChangeEffect(id);
        RefreshJob();
    }

    /// <summary>The mouse came to (<paramref name="on"/>) or left a skill of the native window: onRequireSkillEffect.</summary>
    public void HoverSkill(uint id, bool on) { if (ready) RequireSkillEffect(id, on); }

    /// <summary>RequireSkillEffect @0x140ecac10 (:1384): for a skill not learnt that cannot level up, each required skill not
    /// at its level gets requireSkillEffect(id, flag, s_mag_skillbook_skillslot_require_level).</summary>
    void RequireSkillEffect(uint id, bool flag)
    {
        if (sim?.GetEditSkill(id) is not { } s || s.Learned || sim.CanLevelUp(id)) return;
        if (Jobs?.Job?.FindSkill(s.Id) is not { } data) return;
        if (T.Skills.GetSkillLevelData(s.Id, s.Level) == null) return;
        for (int i = 0; i < data.RequireSkillIds.Count; i++)
        {
            if (sim.GetEditSkill(data.RequireSkillIds[i]) is not { } req) continue;
            ushort need = data.RequireSkillLevel(i);
            if (!req.Learned || req.Level < need)
            {
                string text = Common("s_mag_skillbook_skillslot_require_level", need);
                if (Native != null) Native.RequireEffect(req.Id, flag, text);
                else Host.Invoke("requireSkillEffect", req.Id, flag, text);
            }
        }
    }
}

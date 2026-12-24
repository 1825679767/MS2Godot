using Ms2.Formats.Text;
using Ms2.Quest;

namespace Ms2.Ui.Hud;

/// <summary>The parts of a quest window whose picture changed since it was last drawn.</summary>
[Flags]
public enum QuestDirty
{
    None = 0, Back = 1, Buttons = 2, Tabs = 4, SubTabs = 8, Filter = 16, ListBar = 32, Paper = 64, Head = 128, Detail = 256, DetailPlace = 512,
    Actions = 1024, Panel = 2048, Motion = 4096, Search = 8192, All = 16383,
}

/// <summary>One goal of the shown quest: its text (html), and the binding of its item's slot or an empty text.</summary>
public readonly record struct QuestGoal(string Text, string Binding);

/// <summary>One of the shown quest's buttons: its label's key and the callback it reports. Tooltip: what it explains itself with, null for nothing.</summary>
public readonly record struct QuestAction(string Name, string Label, string Callback, string Tooltip = null);

/// <summary>
/// The quest journal without its places: what it shows, what a click does to it and what it reports, the same for every layout
/// of the window. It holds no quest logic: <see cref="QuestDialogController"/> (UIQuestDialog, uiquestdialog.cpp) fills it through
/// <see cref="IQuestWindow"/> and gets the player's input back through <see cref="Report"/>, by the same callback names and
/// arguments as from the movie.
/// </summary>
public abstract class QuestWindowState : IQuestWindow
{
    public const int Settings = 3;

    // what the window asks of its host
    /// <summary>A callback of the window to its controller, by the movie's callback name.</summary>
    public Action<string, object[]> Report;
    /// <summary>One more quest may be tracked (the callback "CanAdd").</summary>
    public Func<bool> CanTrack = static () => false;
    /// <summary>A link in a quest's text was clicked: its address.</summary>
    public Action<string> LinkAsked;
    public Action CloseAsked, GuideAsked;
    /// <summary>A slot's members from the controller; false = no item.</summary>
    public Func<string, List<(string, object)>, bool> SlotMembers;
    /// <summary>Makes the window's objects on its host's stage and gives the dialog's entity.</summary>
    public Func<UiHost, Ms2.Avm2.AsObject> Opening;
    /// <summary>The scroll speed option (<see cref="UiModel.EffectiveUiScrollSpeed"/>).</summary>
    public Func<int> ScrollSpeed;
    /// <summary>Gives the text of a "$key" in the player's language.</summary>
    public Func<string, string> Translate = static k => k;

    Ms2.Avm2.AsObject IQuestWindow.Open(UiHost host) => Opening(host);
    public abstract (double Width, double Height) CentredSize { get; }
    public virtual bool CoversStage => false;

    // ---- what a layout does about a change

    protected abstract void Mark(QuestDirty what);
    /// <summary>The rows are other ones, or stand elsewhere.</summary>
    protected abstract void RowsChanged();
    /// <summary>One row looks different.</summary>
    protected abstract void RowChanged(int row);
    /// <summary>The list goes to a row, as its first one.</summary>
    protected abstract void ScrollTo(int row);
    /// <summary>Where the list stands, in the layout's own count.</summary>
    protected abstract int ListPlace { get; set; }
    /// <summary>The detail pane shows another quest, from its top.</summary>
    protected abstract void DetailChanged();
    /// <summary>What lies under the mouse may have moved.</summary>
    protected virtual void Moved() { }

    // ---- the categories and the states

    static readonly string[] TabLabels = { "$s_quest_tab_main", "$s_quest_tab_event", "$s_quest_tab_sub", "$s_quest_tab_fame" };
    public static string TabLabel(int tab) => TabLabels[tab];
    public string SubTabLabel(int sub) => sub switch
    {
        0 => Tab == 0 ? "$s_quest_tab_beginable_epic" : "$s_quest_tab_beginable",
        1 => "$s_quest_tab_progress",
        _ => "$s_quest_tab_complete",
    };

    /// <summary>Whether the faction quests have their category (<see cref="Feature.FameContents"/>).</summary>
    public bool Factions { get => factions; set { if (value == factions) return; factions = value; Mark(QuestDirty.Tabs); } }
    bool factions;
    public int Tabs => factions ? 4 : 3;

    public int Tab { get; private set; }
    public int SubTab { get; private set; } = 1;
    /// <summary>The event and faction quests have no list of completed ones.</summary>
    public int SubTabs => Tab is 1 or 3 ? 2 : 3;

    /// <summary>The controller can show the faction quests without their category too.</summary>
    public void SetTab(int tab)
    {
        if ((uint)tab >= (uint)TabLabels.Length || tab == Tab) return;
        Tab = tab;
        SubTab = Math.Min(SubTab, SubTabs - 1);
        OtherList();
    }

    public void SetSubTab(int sub)
    {
        sub = Math.Clamp(sub, 0, SubTabs - 1);
        if (sub == SubTab) return;
        SubTab = sub;
        OtherList();
    }

    void OtherList()
    {
        (Selected, hidden) = (-1, default);
        hint = true;
        Mark(QuestDirty.Tabs | QuestDirty.SubTabs | QuestDirty.Filter | QuestDirty.Paper);
        ScrollTo(0);
        begun = (0, Chosen);
    }

    static readonly object[] NoArguments = Array.Empty<object>();
    protected void Tell(string callback) => Report?.Invoke(callback, NoArguments);

    /// <summary>Shows a category; the one that is open is not reported again.</summary>
    public void PickTab(int tab)
    {
        if ((uint)tab >= (uint)Tabs || tab == Tab) return;
        SetTab(tab);
        Tell("OnChangeTab");
    }

    public void PickSubTab(int sub)
    {
        if ((uint)sub >= (uint)SubTabs || sub == SubTab) return;
        SetSubTab(sub);
        Tell("OnChangeTab");
    }

    // ---- the filters

    public bool ProperLevel { get; private set; }
    public bool ProgressOnly { get; private set; }
    /// <summary>The list in progress leaves out what is done; the other lists leave out low levels.</summary>
    public bool ProgressOnlyShown => SubTab == 1;
    /// <summary>The level filter is for quests one can still take: with the completed ones its box shows but is off.</summary>
    public bool FilterEnabled => SubTab != 2;
    public bool FilterOn => ProgressOnlyShown ? ProgressOnly : ProperLevel;
    public string FilterLabel => ProgressOnlyShown ? "$s_quest_list_progress_only" : "$s_quest_list_proper_level";

    public void SetFilters(bool properLevel, bool progressOnly)
    {
        if (ProperLevel == properLevel && ProgressOnly == progressOnly) return;
        (ProperLevel, ProgressOnly) = (properLevel, progressOnly);
        Mark(QuestDirty.Filter);
    }

    /// <summary>Turns the filter that shows on or off.</summary>
    public void PickFilter()
    {
        if (!FilterEnabled) return;
        bool on = !FilterOn;
        if (ProgressOnlyShown) ProgressOnly = on; else ProperLevel = on;
        Mark(QuestDirty.Filter);
        ScrollTo(0);
        begun = (0, Chosen);
        Report?.Invoke(ProgressOnlyShown ? "onSelectProgressOnly" : "onSelectProperLevel", new object[] { on });
    }

    // ---- the list

    public const string QuestRow = "qd_renderer_questList", ChapterRow = "qd_renderer_chapter", ContinentRow = "qd_renderer_continent", RegionRow = "qd_renderer_region";

    readonly List<QuestLogNode> rows = new();
    QuestLogNode root;
    public int RowCount => rows.Count;
    public QuestLogNode Row(int row) => rows[row];
    /// <summary>The selected row, -1 for none.</summary>
    public int Selected { get; private set; } = -1;
    /// <summary>The selected quest, also while the search hides its row; 0 for none.</summary>
    public int SelectedId => (int)Chosen.Quest;

    static bool IsOpen(QuestLogNode n) => n.Type == QuestLogTree.TypeOpen;
    /// <summary>The chapter shows its quests: what a search found is open whatever the list's chapters are.</summary>
    public bool Opened(QuestLogNode n) => Searching ? !folded.Contains(n.Chapter) : IsOpen(n);
    /// <summary>The row has a box that turns its tracking on and off.</summary>
    public static bool HasCheck(QuestLogNode n) => n.Renderer == QuestRow && n.Progress;
    public static bool CanCheck(QuestLogNode n) => HasCheck(n) && n.ForceRegist == 0;
    public static bool Checked(QuestLogNode n) => n.Regist != 0 || n.ForceRegist != 0;
    /// <summary>The row has the mark of a new quest; a done quest has none, as in the original window.</summary>
    public static bool HasNew(QuestLogNode n) => n.IsNew != 0 && n.Progress;
    /// <summary>The sign at a quest row's end: a quest that is not in progress has the one of a done quest.</summary>
    public static string StateOf(QuestLogNode n) => n.Progress ? n.Icon : "complete";

    public void SetList(QuestLogNode list)
    {
        var chosen = Chosen;
        root = list;
        Fill();
        Choose(chosen);
        RowsChanged();
        if (hint) Mark(QuestDirty.Paper);     // it says so when there is nothing to pick
    }

    /// <summary>What the selection stands for: a quest or a chapter, nothing for a heading.</summary>
    (uint Quest, int Chapter) Chosen => (uint)Selected < (uint)rows.Count ? (rows[Selected].Id, rows[Selected].Chapter) : hidden;
    /// <summary>The selected quest or chapter whose row the search hides.</summary>
    (uint Quest, int Chapter) hidden;

    /// <summary>The selection goes with its quest or chapter, not with the place it had. One that the search hides comes back with its row.</summary>
    void Choose((uint Quest, int Chapter) what)
    {
        Selected = what == default ? -1 : rows.FindIndex(n => n.Id == what.Quest && n.Chapter == what.Chapter);
        hidden = Selected < 0 && Searching && InList(what) ? what : default;
    }

    bool InList((uint Quest, int Chapter) what)
    {
        if (what == default || root?.Nodes == null) return false;
        foreach (var n in root.Nodes)
        {
            if (n.Id == what.Quest && n.Chapter == what.Chapter) return true;
            if (what.Chapter == 0 && n.Nodes != null) foreach (var q in n.Nodes) if (q.Id == what.Quest) return true;
        }
        return false;
    }

    void Fill()
    {
        rows.Clear();
        if (root?.Nodes == null) return;
        if (Searching) { FillFound(); return; }
        foreach (var n in root.Nodes)
        {
            rows.Add(n);
            if (IsOpen(n) && n.Nodes != null) rows.AddRange(n.Nodes);
        }
    }

    public int RowOf(int quest) => quest == 0 ? -1 : rows.FindIndex(n => n.Id == (uint)quest);

    void Select(int row)
    {
        hidden = default;
        if (row == Selected) return;
        int before = Selected;
        Selected = row;
        if (before >= 0) RowChanged(before);
        if (row >= 0) RowChanged(row);
    }

    void SetHint(bool on) { if (hint != on) { hint = on; Mark(QuestDirty.Paper); } }

    public void SelectRow(int row)
    {
        if (row < 0 || row >= rows.Count) { Select(-1); return; }
        ScrollTo(row);
        if (rows[row].Renderer == QuestRow) PickQuest(row); else Select(row);
    }

    void PickQuest(int row)
    {
        uint id = rows[row].Id;
        Select(row);
        SetHint(false);
        Report?.Invoke("OnSelectQuest", new object[] { id });
    }

    /// <summary>A click on a row: a quest shows its detail, a chapter opens or closes.</summary>
    public void PickRow(int row)
    {
        if ((uint)row >= (uint)rows.Count) return;
        var n = rows[row];
        if (n.Renderer == QuestRow) { PickQuest(row); return; }
        if (n.Renderer != ChapterRow) { Select(row); return; }     // a heading takes the mark, no more
        bool open = !Opened(n), found = Searching;
        if (!found) n.Type = open ? QuestLogTree.TypeOpen : QuestLogTree.TypeClosed;
        else if (open) folded.Remove(n.Chapter);
        else folded.Add(n.Chapter);
        Fill();
        (Selected, hidden) = (row, default);
        SetHint(true);
        RowsChanged();
        // the list's own chapters stay as they were before the search
        if (found) Report?.Invoke(FoldCallback, new object[] { open }); else Report?.Invoke("OnSelectChapter", new object[] { n.Chapter });
    }

    /// <summary>A click on a row's box: tracks the quest or stops that, and shows it. One more than may be tracked is told so.</summary>
    public void PickCheck(int row)
    {
        if ((uint)row >= (uint)rows.Count) return;
        var n = rows[row];
        if (!CanCheck(n)) { PickRow(row); return; }
        bool on = n.Regist == 0;
        if (on && !CanTrack())
        {
            on = false;
            Tell("ShowLimitMessage");
        }
        n.Regist = on ? 1 : 0;
        RowChanged(row);
        Report?.Invoke("onRegister", new object[] { n.Id, on });
        // the answer may have come at once, with other rows
        int at = RowOf((int)n.Id);
        if (at >= 0) PickQuest(at);
    }

    // ---- the search

    public const string SearchHint = "$s_achieve_search", NothingFoundText = "$s_gamedictionary_notice_no_result";
    public const int SearchMaxChars = 31;
    /// <summary>A chapter of what was found was opened (true) or shut: the log keeps its own chapters as they are.</summary>
    public const string FoldCallback = "OnFoldFoundChapter";

    /// <summary>Puts a text into the host's field, and gives the field the keyboard focus or takes it.</summary>
    public Action<string> SearchTextSet;
    public Action<bool> SearchFocus;
    /// <summary>A quest's name alone; without it the search looks at what its row says.</summary>
    public Func<int, string> PlainName;

    public string SearchText { get; private set; } = "";
    public bool SearchFocused { get; private set; }
    /// <summary>The list shows only what the search finds.</summary>
    public bool Searching => find.Length > 0;
    public bool NothingFound => Searching && rows.Count == 0;

    string find = "";                                 // the search's form
    readonly HashSet<int> folded = new();             // the chapters shut in what was found
    (int Place, (uint, int) Chosen) begun;            // the whole list's place and choice when the search began
    // the names' forms, each made when a search first looks at it
    readonly Dictionary<uint, string> questForms = new();
    readonly Dictionary<int, string> chapterForms = new();

    /// <summary>What names and the search are compared in: no case, and letters instead of syllables, so a half typed one finds its name.</summary>
    static string FormOf(string text) => JamoSearchText.Lower(JamoSearchText.Of(text));

    bool Finds(QuestLogNode quest)
    {
        if (!questForms.TryGetValue(quest.Id, out string form)) questForms[quest.Id] = form = FormOf(PlainName?.Invoke((int)quest.Id) ?? quest.Label);
        return form.Contains(find, StringComparison.Ordinal);
    }

    bool FindsChapter(QuestLogNode chapter)
    {
        if (!chapterForms.TryGetValue(chapter.Chapter, out string form)) chapterForms[chapter.Chapter] = form = FormOf(chapter.Label);
        return form.Contains(find, StringComparison.Ordinal);
    }

    /// <summary>The found quests under their chapters, and all quests of a found chapter. A heading shows when something under it does.</summary>
    void FillFound()
    {
        QuestLogNode continent = null, region = null;     // the headings nothing was found under yet
        foreach (var n in root.Nodes)
        {
            if (n.Renderer == ContinentRow) { (continent, region) = (n, null); continue; }
            if (n.Renderer == RegionRow) { region = n; continue; }
            if (n.Renderer != ChapterRow) continue;       // a chapter without a text has nothing to find or to show
            bool whole = FindsChapter(n);
            if (!whole && (n.Nodes == null || !n.Nodes.Exists(Finds))) continue;
            if (continent != null) rows.Add(continent);
            if (region != null) rows.Add(region);
            (continent, region) = (null, null);
            rows.Add(n);
            if (!Opened(n) || n.Nodes == null) continue;
            foreach (var q in n.Nodes) if (whole || Finds(q)) rows.Add(q);
        }
    }

    /// <summary>The field's text and focus, as the host's text field has them.</summary>
    public void SearchChanged(string text)
    {
        text ??= "";
        if (text == SearchText) return;
        // the field itself draws what is typed; the window draws its hint and the button that empties it
        if (!SearchFocused || text.Length == 0 || SearchText.Length == 0) Mark(QuestDirty.Search);
        SearchText = text;
        string form = FormOf(text.Trim());
        if (form == find) return;
        var chosen = Chosen;
        if (!Searching) begun = (ListPlace, chosen);
        find = form;
        folded.Clear();
        Fill();
        Choose(chosen);
        RowsChanged();
        if (Searching) ScrollTo(0);
        else if (Selected >= 0 && chosen != begun.Chosen) ScrollTo(Selected);     // to what was chosen in the search
        else ListPlace = begun.Place;
    }

    public void SearchFocusChanged(bool on)
    {
        if (on == SearchFocused) return;
        SearchFocused = on;
        Mark(QuestDirty.Search);
    }

    public void SetSearch(string text) { SearchTextSet?.Invoke(text); SearchChanged(text); }
    public void ClearSearch() => SetSearch("");

    /// <summary>Escape: empties the field that has the focus, then leaves it. False when the key is not the search's.</summary>
    public virtual bool LeaveSearch()
    {
        if (!SearchFocused) return false;
        if (SearchText.Length > 0) ClearSearch(); else SearchFocus?.Invoke(false);
        return true;
    }

    /// <summary>Enter: the search stands, the keys are the game's again.</summary>
    public virtual bool EndSearch()
    {
        if (!SearchFocused) return false;
        SearchFocus?.Invoke(false);
        return true;
    }

    // ---- the detail pane

    /// <summary>The shown quest's id, 0 for none.</summary>
    public uint Id { get; private set; }
    public string Title { get; private set; } = "";
    public string Level { get; private set; } = "";
    public string Date { get; private set; } = "";
    /// <summary>The quest's story, html.</summary>
    public string Story { get; private set; } = "";
    /// <summary>An epic quest's ribbon shows.</summary>
    public bool Main { get; private set; }
    /// <summary>The quest is in progress: the pane leaves room for its buttons.</summary>
    public bool InProgress { get; private set; }
    readonly List<QuestGoal> goals = new();
    readonly List<QuestAction> actions = new();
    public IReadOnlyList<QuestGoal> Goals => goals;
    public IReadOnlyList<QuestAction> Actions => actions;
    public readonly RewardRows Rewards = new();

    /// <summary>The buttons the client's rules (AddButtons, uiquestdialog.cpp:1483) can give a quest.</summary>
    static readonly QuestAction[] AllActions =
    {
        new("giveup", "$s_quest_giveup", "onGiveUpQuest"),
        new("gotoNpc", "$s_quest_guide_move_field", "onGotoNpc"),
        new("gotoDungeon", "$s_quest_guide_move_dungeon", "onGotoDungeon", "$s_quest_guide_tooltip_goto_dungeon"),
        new("gotoReEntry", "$s_quest_guide_move_reentry", "onGotoReEntry"),
        new("gotoDispatch", "$s_quest_guide_dispatch", "onGotoDispatch"),
        new("partyFind", "$s_quest_guide_party_find", "onGotoFindParty", "$s_quest_guide_tooltip_party_search"),
        new("partyFindCancel", "$s_quest_guide_party_find_cancel", "onGotoFindPartyCancel"),
    };
    /// <summary>The labels of all buttons a quest can have.</summary>
    public static IEnumerable<string> ActionLabels => AllActions.Select(a => a.Label);

    public void SetDetail(QuestInfoObject d)
    {
        Id = d["id"] switch { uint u => u, int i => (uint)i, _ => 0 };
        (Title, Level, Date, Story) = (Text(d, "title"), Text(d, "level"), Text(d, "date"), Text(d, "story"));
        Main = d["main"] is true;
        InProgress = d["progress"] is true;
        goals.Clear();
        if (d["summary"] is IReadOnlyList<object> summary)
            foreach (var o in summary) if (o is QuestInfoObject goal) goals.Add(new(Text(goal, "condition"), Text(goal, "binding")));
        actions.Clear();
        if (d["gotoButton"] is IReadOnlyList<object> names)
            foreach (var name in names) foreach (var a in AllActions) if (a.Name == name as string) actions.Add(a);
        Rewards.Read(d["reward"] as QuestInfoObject, Translate);
        if (Id != 0) SetHint(false);
        DetailChanged();
        Mark(QuestDirty.Head | QuestDirty.Detail | QuestDirty.DetailPlace | QuestDirty.Actions);
        Moved();
    }

    static string Text(QuestInfoObject o, string name) => o[name] as string ?? "";

    /// <summary>Presses one of the shown quest's buttons.</summary>
    public void PickAction(int action)
    {
        if ((uint)action < (uint)actions.Count && Id != 0) Report?.Invoke(actions[action].Callback, new object[] { Id });
    }

    bool hint = true;
    /// <summary>The pane asks for a quest to be picked.</summary>
    public bool Hint => hint && Id == 0;
    public string HintText => (SubTab, root?.Nodes is { Count: > 0 }) switch
    {
        (0, true) => "$s_quest_select_beginable",
        (0, false) => "$s_quest_select_no_beginable",
        (1, true) => "$s_quest_select_quest",
        (1, false) => "$s_quest_find_new_quest",
        (_, true) => "$s_quest_select_complete_quest",
        _ => "$s_quest_no_have_quest",
    };
    public void ShowHint() => SetHint(true);

    // ---- the item slots of the goals and rewards

    readonly List<(string, object)> members = new(48);
    /// <summary>Reads what a slot shows.</summary>
    public void ReadSlot(string binding, BagSlotLook look)
    {
        members.Clear();
        look.Read(SlotMembers != null && SlotMembers(binding, members) && BagSlotLook.Text(members, "iconPath") is { Length: > 0 } ? members : null);
    }

    // ---- the guide button and the indicator options

    public bool Guide { get; private set; }
    public void SetGuide(bool shown) { if (Guide != shown) { Guide = shown; Mark(QuestDirty.Buttons); Moved(); } }

    readonly bool[] settings = new bool[Settings];
    static readonly string[] SettingNames = { "epic", "world", "repeat" };
    public bool Setting(int box) => settings[box];
    public static string SettingLabel(int box) => "$s_quest_setting_" + SettingNames[box];
    public static string SettingTooltip(int box) => "$s_quest_setting_tooltip_" + SettingNames[box];
    public bool SettingsOpen { get; private set; }

    public void SetSettings(bool epic, bool world, bool repeat)
    {
        (settings[0], settings[1], settings[2]) = (epic, world, repeat);
        Mark(QuestDirty.Panel);
    }

    public void ToggleSettings() { SettingsOpen = !SettingsOpen; Mark(QuestDirty.Panel | QuestDirty.Buttons); Moved(); }

    public void PickSetting(int box)
    {
        if ((uint)box >= Settings) return;
        settings[box] = !settings[box];
        Mark(QuestDirty.Panel);
    }

    /// <summary>Saves the indicator options and closes them.</summary>
    public void SaveSettings()
    {
        if (SettingsOpen) ToggleSettings();
        Report?.Invoke("onOkSetting", new object[] { settings[0], settings[1], settings[2] });
    }
}

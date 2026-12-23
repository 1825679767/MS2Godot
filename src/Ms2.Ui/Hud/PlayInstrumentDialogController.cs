using Ms2.Avm2;
using Ms2.Quest;
using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>
/// UIPlayInstrumentDialog (client/ms2/uiplayinstrumentdialog.cpp, "PlayInstrumentDialog", UI id 0x4eec, movie uiplayinstrumentdialog): the
/// instrument window opened by the server's answer to the OpenInstrument item use (<see cref="InstrumentManager.SetInstrument"/>). Tab 0
/// is the keyboard (OnKeyPress / OnKeyUp play <c>octave * 12 + 11 + key</c> through <see cref="InstrumentManager.NoteOn"/> and NoteOff,
/// OnOctave moves the octave inside 1..7, default 4; per-frame keyboard scan plays <c>octave * 12 + 12 + index</c> with 5 s idle reset),
/// tab 1 is the score page: mastery bar (<see cref="UpdateMasteryBar"/>), three score slots (drag a score item in, onClearSlot empties
/// one), onPlayNote plays the first filled slot solo or as the party's ensemble, onStopNote stops it and closes auto-play pane 0x4f07.
/// SetMode: 1 idle (play button), 2 locked waiting for the server, 3 playing (stop button and the time text).
/// </summary>
public sealed class PlayInstrumentDialogController : UiController
{
    public const int UiId = 0x4eec;
    /// <summary>UIDialog m_164 = 1: registers in s_openDialogs.</summary>
    public override int ListedType => UiId;
    public const int ScoreSlots = 3, MinOctave = 1, MaxOctave = 7, DefaultOctave = 4;
    public const int OctaveDownValue = 100, OctaveUpValue = 101, EnsembleIdleResetMs = 5000;

    /// <summary>The 24 keyboard scan codes bound to m_key1..m_key24 (BindKeyButtons @0x14100e060, uiplayinstrumentdialog.cpp:1094-1095).</summary>
    public static readonly int[] NoteScanKeys =
    {
        0x2c, 0x1f, 0x2d, 0x20, 0x2e, 0x2f, 0x22, 0x30, 0x23, 0x31, 0x24, 0x32,
        0x15, 0x08, 0x16, 0x09, 0x17, 0x18, 0x0b, 0x19, 0x0c, 0x1a, 0x0d, 0x1b,
    };

    /// <summary>The 10 octave scan codes (F1..F8 -> 1..8, LShift -> 100 down, RShift -> 101 up; uiplayinstrumentdialog.cpp:1105-1114).</summary>
    public static readonly (int Key, int Value)[] OctaveScanKeys =
    {
        (0x3b, 1), (0x3c, 2), (0x3d, 3), (0x3e, 4), (0x3f, 5), (0x40, 6), (0x41, 7), (0x42, 8),
        (0x2a, OctaveDownValue), (0x36, OctaveUpValue),
    };

    public override string Movie => "uiplayinstrumentdialog";
    protected override bool TweenEnabled => true;   // UIPlayInstrumentDialog ctor: SetTweenEnabled(1) (uiplayinstrumentdialog.cpp:396)
    protected override string EntityMethod => "";
    const string EntityClass = "scaleform.ms2.controls.dialog.Instrument.PlayInstrumentDialog";
    public override string TypeName => "PlayInstrumentDialog";

    public override AsObject FindEntity()
    {
        static bool Is(AsClass k) { for (; k != null; k = k.Super) if (k.Name == EntityClass) return true; return false; }
        static Ms2.Avm2.Flash.AsDisplayObject Walk(Ms2.Avm2.Flash.AsDisplayObject o)
        {
            if (Is(o.Class)) return o;
            if (o is Ms2.Avm2.Flash.AsContainer c) foreach (var k in c.Children) if (Walk(k) is { } r) return r;
            return null;
        }
        return Host.Player.Root == null ? null : Walk(Host.Player.Root);
    }

    public InstrumentManager Manager;
    public InstrumentTable Table = InstrumentTable.Of(Array.Empty<InstrumentTable.Instrument>(), Array.Empty<InstrumentTable.Category>());
    public Func<long, Item> FindItem = _ => null;
    /// <summary>GetInvenSlot(FindBinding(name)) and its item's uid (OnItemDragEnd): the movie sends the dragged slot's binding name
    /// ("InventoryDialog.&lt;i&gt;"); 0 for no slot or an empty one.</summary>
    public Func<string, long> SlotItemUid = _ => 0;
    /// <summary>CUIService::IsDialogClosed(0x4e2d): the inventory is closed (OnLoadComplete opens it).</summary>
    public Func<bool> InventoryClosed = () => false;
    /// <summary>OpenDialog(0x4e2d), then, when it is open (vfunc_55 0), UIInventoryDialog::FUN_141999d40(tab) (uiinventorydialog.cpp:1078).</summary>
    public Action<int> OpenInventoryAtTab = _ => { };
    public Action<string> Notice = _ => { };
    public Action<Ms2.Ui.Hud.MessageBoxData> ShowBox = MessageBoxQueue.Show;
    /// <summary>The local player is the leader of the party (the play button of an ensemble reads "play" instead of "ready").</summary>
    public Func<bool> IsPartyLeader = () => false;
    /// <summary>The client tick in ms (the playing time text and 5 s keyboard idle reset).</summary>
    public Func<int> Tick = () => 0;
    /// <summary>PC::GetMastery(2) (uiplayinstrumentdialog.cpp:802): instrument mastery exp.</summary>
    public Func<uint> GetMasteryExp = () => 0u;
    /// <summary>PC::GetMasteryGrade(2) (uiplayinstrumentdialog.cpp:803): instrument mastery grade (1..4).</summary>
    public Func<int> GetMasteryGrade = () => 1;
    /// <summary>CMasteryTable::Value(2, level) (uiplayinstrumentdialog.cpp:822-823): mastery exp threshold for grade.</summary>
    public Func<int, uint> MasteryGradeValue;
    /// <summary>CUIService::IsDialogOpen(0x4f07) (uiplayinstrumentdialog.cpp:494,666): UISystemShopDialog auto-play pane open.</summary>
    public Func<bool> IsAutoPlayPaneOpen = () => false;
    /// <summary>CUIService::CloseDialog(0x4f07) (uiplayinstrumentdialog.cpp:495,667): closes the auto-play pane.</summary>
    public Action CloseAutoPlayPane = () => { };
    /// <summary>CKeyTable::GetKeyName(key) (uiplayinstrumentdialog.cpp:1101): key label on m_key1..m_key24.</summary>
    public Func<int, string> KeyName;
    /// <summary>CKeyTable::GetKeyDisplayName(key) (uiplayinstrumentdialog.cpp:1127,1132,1137): key label on octave buttons.</summary>
    public Func<int, string> KeyDisplayName;
    /// <summary>WasKeyPressedGated / WasKeyReleasedGated (uiplayinstrumentdialog.cpp:564,575,591).</summary>
    public Func<int, bool> WasKeyPressed = _ => false;
    public Func<int, bool> WasKeyReleased = _ => false;
    /// <summary>CUIService::IsTextFieldFocused (uiplayinstrumentdialog.cpp:560).</summary>
    public Func<bool> IsTextFieldFocused = () => false;
    /// <summary>The page the dialog opens on: 0 the keyboard, 1 the scores (<see cref="LoadSettings"/>).</summary>
    public int SavedTab;
    ImportedIndex importedTab;      // ours: the page of a file replaced while the dialog is up

    string Common(string key) => Model.Tables.Common(key) ?? "";

    // ---- the state (m_nMode, m_nKind, m_nTab, m_nOctave, the slots) -------------------------------------------------
    public int Mode { get; private set; }
    /// <summary>UIPlayInstrumentDialog::GetSelectedTabIndex (@0x14100c8a0, uiplayinstrumentdialog.cpp:857-862): -1 without m_tab.</summary>
    public int SelectedTabIndex => tab == null ? -1 : TabIndex;
    /// <summary>UIPlayInstrumentDialog::HasAnyScore (@0x14100d8e0, uiplayinstrumentdialog.cpp:1008-1016): any of the 3 score slots filled.</summary>
    public bool HasAnyScore => Scores[0] != null || Scores[1] != null || Scores[2] != null;
    /// <summary>0 solo, 1 ensemble (the radio of the score page).</summary>
    public int Kind { get; private set; }
    public int TabIndex { get; private set; }
    /// <summary>What the client's one dialog object keeps from one opening to the next (CUIService makes each dialog once): the
    /// unload (vfunc_26 @0x14100ac50, uiplayinstrumentdialog.cpp:466-483) does not reset it. The host hands the same one to every opening.</summary>
    public sealed class KeptState
    {
        public int Octave = DefaultOctave;
    }
    public KeptState Kept = new();
    /// <summary>m_nOctave: 4 from the constructor (uiplayinstrumentdialog.cpp:398) and kept over a close (<see cref="KeptState"/>); the
    /// category's defaultOctave is not read here.</summary>
    public int Octave { get => Kept.Octave; private set => Kept.Octave = value; }
    public int Current { get; private set; }
    public bool Stopped { get; private set; }
    public bool AutoPlay { get; private set; }
    public int StartTick { get; private set; }
    public int EndTick { get; private set; }
    /// <summary>m_nSlotCount: 1 from the constructor and vfunc_26, the instrument's soloRelayScoreCount on load.</summary>
    public int SlotCount { get; private set; } = 1;
    public readonly Item[] Scores = new Item[ScoreSlots];

    object page, scorePage, tab, fold, stopButton, playButton, timeText, lowerOctave, upperOctave;
    readonly object[] keyButtons = new object[24];
    readonly int[] pressedNotes = new int[24]; // -1 = not pressed; 0+ = MIDI note pressed on NoteScanKeys[i]
    int pressedCount;
    int idleTick;

    /// <summary>Last mastery bar values passed to m_playScorePage.SetMasteryExp (for tests and diagnostics).</summary>
    public string MasteryProgressText { get; private set; } = "";
    public float MasteryProgress { get; private set; }
    public string MasteryGradeText { get; private set; } = "";

    /// <summary>OnLoadComplete @0x14100a470 (uiplayinstrumentdialog.cpp:419): the pages, key bindings, the octave clamped and shown,
    /// m_tab (a movie without it fails the load), UpdateMasteryBar, m_nKind 0, the saved tab selected (SetSelectedIndex, then the root's
    /// onSelectTab, which answers OnSelectTab); an unknown instrument stops here. Else the name text, m_nCurrent 0, the slot count of the
    /// instrument (UpdateSlotCount) and a closed inventory opened at tab 7.</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        Array.Fill(pressedNotes, -1);
        pressedCount = 0;
        idleTick = 0;
        page = Host.Child("m_playDirectPage");
        if (page != null)
        {
            lowerOctave = Host.Child("m_lowerOctave", page);
            upperOctave = Host.Child("m_upperOctave", page);
        }
        scorePage = Host.Child("m_playScorePage");
        fold = Host.Child("m_foldText");
        BindKeyButtons();
        ClampAndApplyOctave();
        tab = Host.Child("m_tab");
        if (tab == null) { Close(); return; }                          // GfxExceptionSwfLoad (:438)
        Manager.InstrumentSet += OnInstrumentSet;
        Manager.ScorePlayStarted += OnScorePlayStart;
        Manager.ScorePlayEnded += OnScorePlayEnd;
        Manager.PlayModeReset += ResetMode;
        Manager.PlayModeRefresh += RefreshMode;
        UpdateMasteryBar();
        Kind = 0;
        Host.Set(tab, "selectedIndex", SavedTab);
        Call(Host.Entity, "onSelectTab", SavedTab);
        if (Table.FindInstrument(Manager.InstrumentId) is not { } inst) return;
        SetText("m_currentInstrument", InstrumentName());
        Current = 0;
        SlotCount = inst.SoloRelayScoreCount;
        UpdateSlotCount();
        if (InventoryClosed()) OpenInventoryAtTab(7);
    }

    /// <summary>vfunc_54 (@0x14100aec0, uiplayinstrumentdialog.cpp:503-508): after UIDialog's own, the saved tab (child "Histroy", the
    /// client's spelling, attribute lastRadioIndex); a file without it keeps the value.</summary>
    protected override void LoadSettings(DialogSettings s)
    {
        importedTab.Clear();
        s.Get("Histroy", "lastRadioIndex", ref SavedTab);
    }

    /// <summary>vfunc_53 (@0x14100af20, :511-518): the tab bar's selected index becomes the saved tab and is written.</summary>
    protected override void SaveSettings(DialogSettings s)
    {
        if (ShownTab() is { } shown) SavedTab = importedTab.Save(SavedTab, shown);
        s.Set("Histroy", "lastRadioIndex", SavedTab);
    }

    int? ShownTab() => tab != null ? Rt.ToInt32(Host.Get(tab, "selectedIndex")) : null;

    public override void ReloadAfterImport()
    {
        base.ReloadAfterImport();
        importedTab.Hold(ShownTab());
    }

    /// <summary>BindKeyButtons @0x14100e060 (uiplayinstrumentdialog.cpp:1090-1141): binds m_key1..m_key24 and octave keys.</summary>
    void BindKeyButtons()
    {
        Array.Clear(keyButtons);
        if (page == null) return;
        Func<int, string> keyName = KeyName ?? (k => Model?.Keys?.GetKeyName(k) ?? "");
        Func<int, string> dispName = KeyDisplayName ?? (k => Model?.Keys?.GetKeyDisplayName(k) ?? keyName(k));
        for (int i = 0; i < NoteScanKeys.Length; i++)
        {
            var btn = Host.Child("m_key" + (i + 1), page);
            keyButtons[i] = btn;
            if (btn != null) Host.Set(btn, "label", keyName(NoteScanKeys[i]));
        }
        for (int i = 0; i < OctaveScanKeys.Length; i++)
        {
            var (key, val) = OctaveScanKeys[i];
            string label = dispName(key);
            if (val <= 8)
            {
                var ctrl = Host.Child("m_octave" + val, page);
                var tf = ctrl != null ? Host.Child("textField", ctrl) : null;
                if (tf != null) Host.Set(tf, "text", label);
            }
            else if (val == OctaveDownValue && lowerOctave != null) Host.Set(lowerOctave, "label", label);
            else if (val == OctaveUpValue && upperOctave != null) Host.Set(upperOctave, "label", label);
        }
    }

    /// <summary>UpdateMasteryBar @0x14100c2c0 (uiplayinstrumentdialog.cpp:794-831, scenestategame.cpp:3954): updates
    /// m_playScorePage.SetMasteryExp(progressText, progress, gradeText) from instrument mastery (type 2).</summary>
    public void UpdateMasteryBar()
    {
        if (Model == null || !Model.HasLocalPlayer || scorePage == null) return;
        int exp = (int)GetMasteryExp();
        int level = GetMasteryGrade();
        string grade = level is >= 1 and <= 4 ? Common("s_play_instrument_grade_Lv" + level) : "";
        string progressText;
        float progress;
        if (level == 4)
        {
            progressText = "MAX";
            progress = 1.0f;
        }
        else
        {
            Func<int, uint> valOf = MasteryGradeValue ?? (g => Model.Tables.MasteryRecipes.Value(2, g));
            uint startU = valOf(level), endU = valOf(level + 1);
            int start = startU == uint.MaxValue ? 0 : (int)startU;
            int end = endU == uint.MaxValue ? 0 : (int)endU;
            int need = end - start;
            int have = exp - start;
            progress = need != 0 ? (float)have / need : 0f;
            progressText = ClientFormat.Format("{0} / {1}", have, need);
        }
        MasteryProgressText = progressText;
        MasteryProgress = progress;
        MasteryGradeText = grade;
        Call(scorePage, "SetMasteryExp", progressText, (double)progress, grade);
    }

    /// <summary>UIPlayInstrumentDialog::vfunc_45 @0x14100afc0 (uiplayinstrumentdialog.cpp:521-534): getItemTooltip(uid).</summary>
    public override IDictionary<string, object> GetTooltip(object[] args)
    {
        if (args == null || args.Length == 0 || Model == null) return null;
        string s = Rt.IsNullish(args[0]) ? "" : Rt.ToString(args[0]);
        if (!long.TryParse(s, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out long uid) || uid == 0)
            return null;
        var it = FindItem(uid);
        if (it == null) return null;
        var tip = new ItemTooltip(Model, 0x20);
        return tip.Fill(it) ? tip.Data : null;
    }

    void OnInstrumentSet(int id) { SetText("m_currentInstrument", InstrumentName()); }

    /// <summary>ClampAndApplyOctave @0x14100e910: m_nOctave inside 1..7, then the keyboard page's setOctave.</summary>
    void ClampAndApplyOctave()
    {
        Octave = Math.Clamp(Octave, MinOctave, MaxOctave);
        Call(page, "setOctave", Octave);
    }

    /// <summary>"{0} {1}" of GetCategoryName and GetName (:449), untrimmed: only instruments 1 and 2 have a name key (the table's name text).</summary>
    public string InstrumentName()
    {
        int id = Manager.InstrumentId;
        string cat = Common("s_play_instrument_instrument_category_name_" + (Table.FindInstrument(id)?.Category ?? 0));
        string name = id is 1 or 2 ? Common("s_play_instrument_instrument_name_" + id) : "";
        return cat + " " + name;
    }

    void SetText(string child, string text)
    {
        if (Host.Child(child) is { } f) Host.Set(f, "text", text ?? "");
    }

    /// <summary>A call on the movie's own page that a movie without that method skips.</summary>
    void Call(object target, string method, params object[] args)
    {
        if (target != null) Host.RT.Guard("play instrument " + method, () => Host.Invoke(target, method, args));
    }

    // ---- the callbacks of the movie ---------------------------------------------------------------------------------
    public override bool OnCallbackBeforeDialog(string name, object[] args)
    {
        if (!string.Equals(name, "OnCloseDialog", StringComparison.OrdinalIgnoreCase)) return false;
        RequestClose();
        return true;
    }

    public override bool OnCallback(string name, object[] args)
    {
        int Arg(int i) => args != null && args.Length > i ? (int)Rt.ToNumber(args[i]) : 0;
        switch (name.ToLowerInvariant())
        {
            case "onkeypress": Manager.NoteOn(NoteOf(Arg(0))); return true;
            case "onkeyup": Manager.NoteOff(NoteOf(Arg(0))); return true;
            case "onoctave": Octave += Arg(0); ClampAndApplyOctave(); return true;
            case "onselecttab": Select(Arg(0)); return true;
            case "onnoteradioselectchange": Kind = Arg(0); SetMode(Mode); return true;
            case "onplaynote": if (OnPlayNote()) AutoPlay = true; return true;
            case "onstopnote": OnStopNote(); return true;
            case "onclearslot": SetScore(Arg(0) - 1, null); return true;
            case "onitemdragend":
                OnItemDragEnd(Arg(0), args != null && args.Length > 1 && !Rt.IsNullish(args[1]) ? Rt.ToString(args[1]) : "");
                return true;
            default: return false;
        }
    }

    /// <summary>OnKeyPress / OnKeyUp: the note of key <paramref name="key"/> of the octave.</summary>
    public int NoteOf(int key) => Octave * 12 + 11 + key;

    /// <summary>SetPage (OnSelectTab): the keyboard tab is the ensemble (SetEnsemble true, the score play stopped), the score tab
    /// leaves it (SetEnsemble false, the slots cleared).</summary>
    void Select(int n)
    {
        TabIndex = SavedTab = n;
        if (n == 0)
        {
            Manager.SetEnsemble(true);
            Manager.StopPerform();
            SetMode(0); // SetPage (uiplayinstrumentdialog.cpp:782)
        }
        else
        {
            Manager.SetEnsemble(false);
            for (int i = 0; i < ScoreSlots; i++) SetScore(i, null);
            SetMode(1);
        }
    }

    // ---- the score slots ------------------------------------------------------------------------------------------
    /// <summary>OnItemDragEnd(index, name, value) (vfunc_28, uiplayinstrumentdialog.cpp:740): only on the score page; the slot of the
    /// binding name (GetInvenSlot(FindBinding(name))) gives the item uid, FindItemByUid the item; the value is popped and not read. The item
    /// fills slot index - 1 and leaves any other slot holding it.</summary>
    void OnItemDragEnd(int index, string binding)
    {
        if (Mode != 1) return;                                         // IsScorePageShown
        long uid = SlotItemUid(binding);
        if (uid == 0) return;
        var it = FindItem(uid);
        if (it == null) return;
        SetScore(index - 1, it);
        for (int i = 0; i < ScoreSlots; i++)
            if (i != index - 1 && Scores[i]?.Uid == uid) SetScore(i, null);
    }

    /// <summary>The common string key of why a right-clicked bag item cannot be added (invenslot.cpp:1034-1049), null when it can.</summary>
    internal string AddScoreError(Item it)
    {
        if (!it.Data.IsScoreItem) return "s_item_err_cannot_play_instrument";
        if (IsEmptyCustomScore(it)) return "s_item_err_cannot_play_instrument_empty_custom";
        if ((it.Record?.RemainUses ?? 0) < 1) return "s_item_err_cannot_play_none_count";
        if (Mode != 1) return "s_item_err_cannot_play_now";                  // IsScorePageShown
        if (!Manager.IsValid(it)) return "s_item_err_cannot_invaild_item";
        return null;
    }

    /// <summary>AddScore @0x14100c910: only on the score page; an item already in a slot stays; the first empty slot below min(3, the
    /// slot count) (an ensemble, kind 1, has one), else slot 0, takes it (SetScore).</summary>
    public void AddScore(Item it)
    {
        if (Mode != 1) return;
        for (int i = 0; i < ScoreSlots; i++)
            if (Scores[i]?.Uid == it.Uid) return;
        int limit = Math.Min(ScoreSlots, Kind == 0 ? SlotCount : 1);
        int slot = 0;
        for (int i = 0; i < limit; i++)
            if (Scores[i] == null) { slot = i; break; }
        SetScore(slot, it);
    }

    /// <summary>SetScore @0x14100ca90 (uiplayinstrumentdialog.cpp:898): only on the score page, a slot below 3 and the slot count; an item
    /// needs a use left (FUN_140527340), a score item, not an empty custom score (FUN_140525730) and FUN_140528980. The slot is set, then
    /// an item's ASSlot(2) (FUN_1409c3860 with the local player, 0x415) with its five members goes to the root's OnSetScore(i + 1, slot);
    /// an empty slot sends OnSetScore(i + 1, 0).</summary>
    public void SetScore(int i, Item it)
    {
        if (Host?.Entity == null || Mode != 1 || i < 0 || i >= ScoreSlots || i >= SlotCount) return;
        if (it != null)
        {
            if ((it.Record?.RemainUses ?? 0) < 1) return;
            if (!it.Data.IsScoreItem) return;
            if (IsEmptyCustomScore(it)) return;
            if (!Manager.IsValid(it)) return;
        }
        Scores[i] = it;
        if (it == null) { Call(Host.Entity, "OnSetScore", i + 1, 0); return; }
        if (ScoreInfo(it) is { } slot) Call(Host.Entity, "OnSetScore", i + 1, slot);
    }

    /// <summary>CItem::FUN_140525730 (item.cpp:813): a custom-note score (FUN_140525680) whose music block is there and empty
    /// (CItemCustomMusicScore::IsEmpty: m_str20, the writer string, empty); no block is not empty.</summary>
    public static bool IsEmptyCustomScore(Item it) => it.Data.IsScoreItem && it.Data.CustomNote && it.Record is { HasMusic: true } r && r.MusicWriter.Length == 0;

    /// <summary>The slot of OnSetScore (:922-939): ASSlot(2).FUN_1409c3860(item, local player, 0x415), null when it fails; then title,
    /// writer ("" without one), recommendInstrument (FUN_140529aa0), playTime (the duration cut to whole seconds, as min/sec) and itemGUID.</summary>
    internal AsObject ScoreInfo(Item it)
    {
        var slot = new List<(string, object)>();
        if (!ItemSlot.Build(slot, it, Model.HasLocalPlayer, 0x415, Model, Model.ItemSlotSources)) return null;
        var rec = it.Record;
        string title = ItemTooltip.MusicTitle(it, Model.Tables.ItemName(it.Data.Id));
        string writer = rec is { HasMusic: true } ? ShownName(rec.MusicWriter) : "";
        int seconds = (int)(InstrumentManager.ScoreDuration(it) / 1000.0f);
        int ms = seconds * 1000;
        slot.Add(("title", ClientFormat.Format(Common("s_play_instrument_ui_score_info_title"), title)));
        slot.Add(("writer", writer.Length > 0 ? ClientFormat.Format(Common("s_play_instrument_ui_score_info_writer"), writer) : ""));
        slot.Add(("recommendInstrument", ClientFormat.Format(Common("s_play_instrument_ui_score_info_instrument"), RecommendCategoryName(it))));
        slot.Add(("playTime", ClientFormat.Format(Common("s_writemusic_text_playtimer_cur"), ms / 60000, ms / 1000 % 60)));
        slot.Add(("itemGUID", it.Uid.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        return Host.Obj(slot.ToArray());
    }

    /// <summary>CItem::FUN_140529aa0 (item.cpp:2563): "" for a non-score; a custom-note score names its music block's category
    /// (m_n1c; "" without the block), else the musicscore row's recommendCategoryId (GetRecommendCategoryName); a category the table
    /// does not hold is "" (CInstrumentCategoryData::GetName, unit_14072bdc0_instrumenttable.cpp:115).</summary>
    internal string RecommendCategoryName(Item it)
    {
        if (!it.Data.IsScoreItem) return "";
        int category;
        if (it.Data.CustomNote)
        {
            if (it.Record is not { HasMusic: true } r) return "";
            category = r.MusicCategory;
        }
        else category = it.Data.MusicRecommendCategory;
        return Table.FindCategory(category) is { } c ? Common("s_play_instrument_instrument_category_name_" + c.Id) : "";
    }

    /// <summary>OnPlayNote @0x14100c750: the first filled slot is the current one, none gives the "need a score" box.</summary>
    public bool OnPlayNote()
    {
        Current = -1;
        for (int i = 0; i < ScoreSlots; i++) if (Scores[i] != null) { Current = i; break; }
        if (Current < 0) { Current = 0; Box("s_play_instrument_ui_need_score"); return false; }
        Stopped = false;
        return PlayCurrentScore();
    }

    int Limit => Math.Min(ScoreSlots, SlotCount);

    /// <summary>PlayCurrentScore @0x14100f2e0: the current slot inside min(3, m_nSlotCount) with a score; kind 0 solo, kind 1 ensemble;
    /// a sent request locks the dialog (mode 2).</summary>
    bool PlayCurrentScore()
    {
        if (Current < 0 || Current >= Limit) return false;
        var it = Scores[Current];
        if (it == null) return false;
        bool ok = Kind == 0 ? Manager.PlayScore(it.Uid) : Manager.PlayEnsemble(it.Uid);
        if (ok) SetMode(2);
        return ok;
    }

    public void OnStopNote()
    {
        Stopped = true;
        if (Mode == 3) Manager.StopPerform();
        else if (Mode == 2) { if (Kind == 0) Manager.StopPerform(); else Manager.StopEnsemble(); }
        CancelAutoPlayPane();
        AutoPlay = false;
    }

    /// <summary>uiplayinstrumentdialog.cpp:492-499,664-671: when not remote, closes auto-play pane 0x4f07 if open, notices
    /// extension cancel when AutoPlayVolume &gt; 0, and resets AutoPlayVolume to 0.</summary>
    void CancelAutoPlayPane()
    {
        if (Manager == null || Manager.Remote) return;
        if (IsAutoPlayPaneOpen()) CloseAutoPlayPane();
        if (Manager.AutoPlayVolume > 0) Notice("s_msg_auto_play_instrument_extend_cancel");
        Manager.SetAutoPlayVolume(0);
    }

    void Box(string key) => Manager.Box(key);

    // ---- the mode ------------------------------------------------------------------------------------------------------
    /// <summary>SetMode @0x14100e9a0 (uiplayinstrumentdialog.cpp:1160): 0 does nothing (the keyboard page keeps the mode), nor does a
    /// score page without m_stop / m_play; 1 unlocks the movie (the root's UnLockComponent, which also enables m_tab), any other mode
    /// locks it, then m_nMode is set: 1 idle, 2 locked, 3 playing. Mode 1 of an ensemble without the local player stops before
    /// UpdateSlotCount, every other mode ends with it.</summary>
    public void SetMode(int n)
    {
        if (scorePage == null || n == 0) return;
        stopButton = Host.Child("m_stop", scorePage);
        playButton = Host.Child("m_play", scorePage);
        timeText = Host.Child("m_timeText", scorePage);
        if (stopButton == null || playButton == null) return;
        Call(Host.Entity, n == 1 ? "UnLockComponent" : "LockComponent");
        Mode = n;
        switch (n)
        {
            case 1:
                Show(stopButton, false); Show(playButton, true); Show(timeText, false);
                if (Kind == 0) SetLabel(playButton, "s_play_instrument_ui_button_play_solo");
                else if (Kind == 1)
                {
                    if (!Model.HasLocalPlayer) return;
                    SetLabel(playButton, IsPartyLeader() ? "s_play_instrument_ui_button_play_ensemble" : "s_play_instrument_ui_button_ready_ensemble");
                }
                break;
            case 2:
                Show(stopButton, true); Show(playButton, false); Show(timeText, false);
                SetLabel(stopButton, Kind == 0 ? "s_play_instrument_ui_button_stop_solo" : "s_play_instrument_ui_button_stop_ready_ensemble");
                break;
            case 3:
                Show(stopButton, true); Show(playButton, false); Show(timeText, true);
                SetLabel(stopButton, Kind == 0 ? "s_play_instrument_ui_button_stop_solo" : "s_play_instrument_ui_button_stop_ensemble");
                break;
        }
        UpdateSlotCount();
    }

    /// <summary>UpdateSlotCount @0x14100f1f0: solo shows m_nSlotCount slots, the ensemble one; the slots past it are emptied
    /// (SetScore null), then the score page's setSlotCount.</summary>
    public void UpdateSlotCount()
    {
        if (scorePage == null) return;
        int count = Kind == 0 ? SlotCount : 1;
        for (int i = count; i < ScoreSlots; i++) SetScore(i, null);
        Call(scorePage, "setSlotCount", count);
    }

    void Show(object o, bool on) { if (o != null) Host.SetVisible(o, on); }
    void SetLabel(object button, string key) { if (button != null) Host.Set(button, "label", Common(key)); }

    void ResetMode() { if (Mode != 0) SetMode(1); }
    void RefreshMode() => SetMode(Mode);

    string ScoreTitle(Item it) => ItemTooltip.MusicTitle(it, Model.Tables.ItemName(it.Data.Id));
    string UnfoldKey => Kind == 0 ? "s_play_instrument_ui_unfold_solo_text" : "s_play_instrument_ui_unfold_ensemble_text";

    /// <summary>OnScorePlayStart @0x14100d260: the play time window and the playing mode; the fold text names the score only when the
    /// fold field and the score are there.</summary>
    void OnScorePlayStart(int start, int end)
    {
        StartTick = start; EndTick = end;
        SetMode(3);
        Call(scorePage, "setPlaying", Current + 1, true);
        if (fold != null && Current is >= 0 and < ScoreSlots && Scores[Current] is { } it)
            Host.Set(fold, "text", ClientFormat.Format(Common(UnfoldKey), ScoreTitle(it)));
    }

    /// <summary>OnScorePlayEnd @0x14100d600: back to idle; the next filled slot below min(3, m_nSlotCount) plays on unless stopped, else
    /// the slots are redrawn and the first is current.</summary>
    void OnScorePlayEnd()
    {
        StartTick = EndTick = 0;
        SetMode(1);
        Call(scorePage, "setPlaying", Current + 1, false);
        if (fold != null) Host.Set(fold, "text", "");
        int limit = Limit;
        Current++;
        while (Current < limit && Scores[Current] == null) Current++;
        if (!Stopped && Current < limit)
        {
            PlayCurrentScore();
            return;
        }
        for (int i = 0; i < ScoreSlots; i++) SetScore(i, Scores[i]);
        Current = 0;
    }

    /// <summary>vfunc_72 @0x14100b1e0 (uiplayinstrumentdialog.cpp:548-620): a passed end tick stops the play and clears both ticks,
    /// UpdatePlayTimer, TickAutoPlay, then keyboard note/octave scan and 5 s idle reset while in keyboard (ensemble) mode.</summary>
    public void Update()
    {
        if (Host?.Entity == null || IsClosed) return;
        int now = Tick();
        if (EndTick != 0 && EndTick < now) { Manager.StopPerform(); StartTick = EndTick = 0; }
        UpdatePlayTimer(now);
        TickAutoPlay();
        TickKeyboardKeys(now);
    }

    /// <summary>vfunc_72 keyboard scan (uiplayinstrumentdialog.cpp:558-619): zero allocations per frame.</summary>
    void TickKeyboardKeys(int now)
    {
        if (Manager == null || !Manager.Ensemble || IsTextFieldFocused()) return;
        for (int i = 0; i < NoteScanKeys.Length; i++)
        {
            if (WasKeyPressed(NoteScanKeys[i]))
            {
                int note = Octave * 12 + 12 + i;
                if (pressedNotes[i] < 0) pressedCount++;
                pressedNotes[i] = note;
                Manager.NoteOn(note);
                if (keyButtons[i] != null) Call(keyButtons[i], "onForcePress");
            }
        }
        for (int i = 0; i < OctaveScanKeys.Length; i++)
        {
            var (key, val) = OctaveScanKeys[i];
            if (WasKeyPressed(key))
            {
                if (val == OctaveDownValue) Octave--;
                else if (val == OctaveUpValue) Octave++;
                else Octave = val;
                ClampAndApplyOctave();
            }
        }
        int before = pressedCount;
        for (int i = 0; i < NoteScanKeys.Length; i++)
        {
            if (pressedNotes[i] >= 0 && WasKeyReleased(NoteScanKeys[i]))
            {
                int note = pressedNotes[i];
                pressedNotes[i] = -1;
                pressedCount--;
                Manager.NoteOff(note);
                if (keyButtons[i] != null) Call(keyButtons[i], "onForceRelease");
            }
        }
        if (before != 0 && pressedCount == 0) idleTick = now;
        if (pressedCount == 0 && idleTick != 0 && unchecked((uint)(idleTick + EnsembleIdleResetMs)) < unchecked((uint)now))
        {
            idleTick = 0;
            Manager.SetEnsemble(false);
            Manager.SetEnsemble(true);
        }
    }

    int shownElapsed = -1, shownTotal = -1, shownScore = -1;

    /// <summary>UpdatePlayTimer @0x14100da10 (uiplayinstrumentdialog.cpp:1047): only while playing (mode 3, both ticks set) with the score
    /// page's m_timeText: "{0} {1}" of the elapsed and total min/sec; with the fold field and the current score, the fold shows that text
    /// and the unfold line of the score's title. The text is the client's each frame; it is only rebuilt when a shown second changes.</summary>
    void UpdatePlayTimer(int now)
    {
        if (scorePage == null || EndTick == 0 || StartTick == 0 || Mode != 3) return;
        var time = Host.Child("m_timeText", scorePage);
        if (time == null) return;
        int elapsed = now > StartTick ? now - StartTick : 0, total = EndTick - StartTick;
        int score = Current is >= 0 and < ScoreSlots && Scores[Current] != null ? Current * 2 + Kind : -1;
        if (elapsed / 1000 == shownElapsed && total / 1000 == shownTotal && score == shownScore && time == timeText) return;
        shownElapsed = elapsed / 1000; shownTotal = total / 1000; shownScore = score; timeText = time;
        string text = ClientFormat.Format(Common("s_writemusic_text_playtimer_cur"), elapsed / 60000, elapsed / 1000 % 60) + " " +
                      ClientFormat.Format(Common("s_writemusic_text_playtimer_total"), total / 60000, total / 1000 % 60);
        Host.Set(time, "text", text);
        if (fold != null && score >= 0)
            Host.Set(fold, "text", text + " " + ClientFormat.Format(Common(UnfoldKey), ScoreTitle(Scores[Current])));
    }

    /// <summary>TickAutoPlay @0x14100d920: idle score page with auto-play on, no play window, solo, the manager neither performing,
    /// in the ensemble nor remote, and CanPlayEnsemble: the next play starts, its result is the new auto-play flag.</summary>
    void TickAutoPlay()
    {
        if (Mode != 1 || !AutoPlay || EndTick != 0 || Kind == 1) return;
        if (Manager.Performing || Manager.Ensemble || Manager.Remote || !Manager.CanPlayEnsemble()) return;
        AutoPlay = OnPlayNote();
    }

    /// <summary>A score is playing: the close asks first.</summary>
    public bool NeedsCloseAsk => Manager.Performing;

    public const string AskCloseKey = "s_play_instrument_ui_ask_close_while_playing_score", AskCloseTag = "askClose";

    /// <summary>The close box (ShowMessageBox of <see cref="AskCloseKey"/>, tag askClose): yes closes.</summary>
    public Action<MessageBoxData> ShowCloseBox = MessageBoxQueue.Show;

    /// <summary>UIPlayInstrumentDialog::vfunc_67 (@0x14100ad90, uiplayinstrumentdialog.cpp:489-490): leaves state 0x2f
    /// so StatePlayInstrument::vfunc_5 calls CInstrumentManager::Stop() acyclically.</summary>
    public Action LeavePlayState;

    /// <summary>vfunc_71 (@0x14100b0f0): while a score plays the close asks first; else the dialog closes.</summary>
    public void RequestClose()
    {
        if (!NeedsCloseAsk) { Close(); return; }
        var box = MessageBoxQueue.Create(1, Common(AskCloseKey), null, AskCloseTag);
        box.Callback = (result, _) => { if (result == 0 && !IsClosed) Close(); return true; };
        ShowCloseBox(box);
    }

    bool closing;

    /// <summary>UIPlayInstrumentDialog::vfunc_67 (@0x14100ad90, uiplayinstrumentdialog.cpp:486-500): closes the dialog and
    /// auto-play pane first, then leaves state 0x2f via <see cref="LeavePlayState"/> so StatePlayInstrument::vfunc_5 calls
    /// CInstrumentManager::Stop acyclically (falling back to Manager.Stop when hosted without a player state machine).</summary>
    public override void Close()
    {
        if (closing || IsClosed) return;
        closing = true;
        try
        {
            var mgr = Manager;
            if (mgr != null)
            {
                mgr.InstrumentSet -= OnInstrumentSet;
                mgr.ScorePlayStarted -= OnScorePlayStart;
                mgr.ScorePlayEnded -= OnScorePlayEnd;
                mgr.PlayModeReset -= ResetMode;
                mgr.PlayModeRefresh -= RefreshMode;
                // vfunc_67 (uiplayinstrumentdialog.cpp:492-499) closes 0x4f07 and cancels any auto-play extension
                CancelAutoPlayPane();
                Stopped = true; AutoPlay = false;
            }
            base.Close();
            page = scorePage = tab = fold = stopButton = playButton = timeText = lowerOctave = upperOctave = null;
            Array.Clear(keyButtons);
            Array.Fill(pressedNotes, -1);
            pressedCount = 0; idleTick = 0;
            shownElapsed = shownTotal = shownScore = -1;
            Mode = 0; AutoPlay = false;
            Array.Clear(Scores);

            if (LeavePlayState != null) LeavePlayState();
            if (mgr != null && (LeavePlayState == null || mgr.InstrumentSelected)) mgr.Stop();
        }
        finally { closing = false; }
    }
}

using Ms2.Avm2;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Skills;

namespace Ms2.Ui.Hud;

/// <summary>
/// UIDynamicActionDialog (ms2/client/ms2/uidynamicactiondialog.cpp, UI 0x4e7a, "DynamicAction"), the C++ side of
/// uidynamicaction: the local player's learned emotions (main type 0xe) as a grid, with the sort, favorite-only and search
/// filters, the favorite toggle (Emote mode 4) and the use of a clicked emotion (onSelectEmotion, <see cref="UseAction"/>).
/// The hot key bind: onFocusIn takes the focused action's key off (<see cref="FocusIn"/>), the next key press binds it
/// (<see cref="OnKey"/>, vfunc_13) and the 0x84f box answer decides a used key (<see cref="OnMessageBox"/>).
/// Enter in <c>m_inputSearch</c> commits the search text and shifts focus to the dialog (<see cref="EnterKey"/>, vfunc_13);
/// hovering an emotion builds its tooltip with keywords and expiry period (<see cref="GetTooltip"/>, vfunc_49).
/// STILL-OPEN: FUN_14142a8b0 (the binding's name-changed notify) has no reader. onShiftRClick is
/// <see cref="PreviewAction"/>. NotifyClearAchieve (FUN_14192c660) is <see cref="Refresh"/>, which the HUD calls on a trophy clear.
/// </summary>
public sealed class DynamicActionDialogController : UiController, IMessageBoxListener
{
    public override string Movie => "uidynamicaction";
    protected override bool TweenEnabled => true;   // UIDynamicActionDialog ctor: SetTweenEnabled(1) (uidynamicactiondialog.cpp:119)
    protected override string EntityMethod => "buildActions";
    public override string TypeName => "DynamicAction";
    public override bool KeysWhileTextFocused => true;   // m_5c = 1 in the ctor (uidynamicactiondialog.cpp:116)

    /// <summary>The skill main type the list keeps (FUN_14192c6b0: GetMainType() != 0xe is skipped).</summary>
    public const int DynamicActionMainType = 0xe;
    /// <summary>PadEntriesToGrid (@0x14192d960): rows of 6, at least 0x18 cells.</summary>
    public const int GridColumns = 6, GridMinimum = 0x18;
    /// <summary>The GMS2 client's (the list of @0x140d3f330): rows of 5, at least 15 cells.</summary>
    public const int Gms2GridColumns = 5, Gms2GridMinimum = 0xf;

    readonly EmotionList emotions;
    readonly List<Emotion> valid = new();
    readonly SortedDictionary<uint, Emotion> listed = new();      // m_190, std::map keyed by the unsigned id
    readonly List<Emotion> order = new();                         // the listed ones as they were learnt
    readonly List<Emotion> sorted = new();
    readonly List<object> actions = new();
    bool sortFlag;          // m_1b0: onSort
    bool favoriteOnly;      // m_1b1: onFavoriteSort
    string search = "";     // m_1b8

    /// <summary>The GMS2 client's list (@0x140d3f330): the emotions in the order they were learnt, and one whose skill the player cannot
    /// use now is locked.</summary>
    public bool IsGms2;
    /// <summary>Taken at each GMS2 list: whether the skill system refuses a skill now (CSkillSystem::FUN_141765b80, its messages off).</summary>
    public Func<Func<uint, bool>> LockedNow = () => null;

    /// <summary>SkillDataTableCli::GetSkillData; null when unknown.</summary>
    public Func<uint, SkillData> Skill = _ => null;
    /// <summary>CStringTable::FUN_141811980(4, id), the skill's name.</summary>
    public Func<uint, string> ActionName = _ => "";
    /// <summary>CDynamicActionData::Find(id)->m_reserved; null when no row (<see cref="GameTables.DynamicActionReserved"/>).</summary>
    public Func<uint, IReadOnlyList<string>> Reserved = _ => null;
    /// <summary>GetKeyTable()->GetKeyName(FindKeyByActionAndPriority(id, 0)); null = the model's key table.</summary>
    public Func<uint, string> ActionKeyName;
    /// <summary>The local player exists (WorldService::GetLocalPlayer, FUN_14192c6b0 returns without one).</summary>
    public Func<bool> HasPlayer = () => true;
    /// <summary>The server time the emotions' expiry is tested against (stEmotion::FUN_1417643d0).</summary>
    public Func<long> Now = () => 0;
    /// <summary>FUN_140710590, the send.</summary>
    public Action<IOutPacket> Send = _ => { };
    /// <summary>PC::IsInCubeMode of the local player (pc.cpp:1845).</summary>
    public Func<bool> InCubeMode = () => false;
    /// <summary>MyPC::FUN_141525480(id, 0) @0x141525480 (mypc.cpp:2379-2388): the own cast of the skill at GetSkillLevel, through
    /// MyPC::vfunc_102.</summary>
    public Action<uint> UseSkill = _ => { };
    /// <summary>PreviewAction @0x14192ca10 (uidynamicactiondialog.cpp:473-481): the skill preview dialog (0x4ec3) opened
    /// (OpenDialog) and the action previewed at level 0 (<see cref="SkillPreviewController.Preview"/>), nothing when the
    /// HUD has no such dialog (GetSkillPreviewDialog null).</summary>
    public Action<uint> PreviewAction = _ => { };

    /// <summary>The message box show (ShowMessageBox / FUN_140d73bc0).</summary>
    public Action<MessageBoxData> ShowBox = MessageBoxQueue.Show;
    /// <summary>The player context for <see cref="SkillTooltip.Build"/> (ASTooltip owner PC, FUN_1409e1b80).</summary>
    public Func<SkillTooltipPlayer> TooltipPlayer;
    /// <summary>Optional skill tooltip builder override (tests); null uses <see cref="SkillTooltip.Build"/> with flags 0x10.</summary>
    public Func<uint, AsTooltip> BuildSkillTooltip;

    // m_178 (the action being bound, m_4; its used key, m_8; the box is up, m_0) and m_184 (the focused action and the key it had)
    bool boxUp;
    uint bindAction, prevAction;
    int bindKey, prevKey;

    /// <summary>m_178.IsSet (@0x14192e660, m_4 != 0) and no box up: vfunc_13 reads a key (the host forwards key presses then).</summary>
    public bool CapturingKey => bindAction != 0 && !boxUp;

    public DynamicActionDialogController(EmotionList emotions) { this.emotions = emotions; }

    /// <summary>The last buildActions array: one member map per action, then nulls up to the grid.</summary>
    public IReadOnlyList<object> Actions => actions;
    /// <summary>The emotion the last build focused (setFocusByEmotion); 0 = none.</summary>
    public uint FocusId { get; private set; }
    public bool SortFlag => sortFlag;
    public bool FavoriteOnly => favoriteOnly;
    public string SearchText => search;
    public int ListedCount => listed.Count;

    bool NoMovie => Host?.Entity == null;

    /// <summary>vfunc_65 (@0x14192ad70), run when the dialog opens: the key bind state (m_178) and the search text are
    /// cleared, both sort flags off.</summary>
    public void Opened()
    {
        ClearBind();
        search = "";
        sortFlag = false;
        favoriteOnly = false;
    }

    /// <summary>OnLoadInit (@0x14192aff0): FUN_14192c6b0, then NotifyLearnEmotion (FUN_14192c630) refreshes. OnLoadComplete
    /// (@0x14192b1c0) adds m_inputSearch's change handler FUN_14192c690, which is empty.</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        emotions.Learned -= OnLearned;
        emotions.Learned += OnLearned;
        Unloaded -= Unhook;
        Unloaded += Unhook;
        Refresh();
    }

    void OnLearned(int id) => Refresh();
    void Unhook() => emotions.Learned -= OnLearned;

    /// <summary>vfunc_67 (@0x14192ade0): the skill system's new marks cleared (FUN_141769280), m_190 cleared, then
    /// UIDialog's close.</summary>
    public override void Close()
    {
        emotions.ClearNew();
        listed.Clear();
        base.Close();
    }

    /// <summary>
    /// FUN_14192c6b0: m_190 cleared; without the movie or the player nothing more. The valid emotions
    /// (GetValidEmotions) whose skill exists with main type 0xe go into m_190 by id (std::map insert: the first one of an
    /// id stays), then the build in the sort order m_1b0 picks.
    /// </summary>
    public void Refresh()
    {
        listed.Clear();
        order.Clear();
        if (NoMovie || !HasPlayer()) return;
        valid.Clear();
        emotions.GetValid(Now(), valid);
        for (int i = 0; i < valid.Count; i++)
        {
            var e = valid[i];
            uint id = (uint)e.Id;
            var skill = Skill(id);
            if (skill == null || skill.MainType != DynamicActionMainType) continue;
            if (listed.TryAdd(id, e)) order.Add(e);
        }
        Build(sortFlag);
    }

    /// <summary>
    /// FUN_14192ca70 (m_1b0 off: std::set with Unk_EmotionGreater, the 0x141764410 body, <see cref="EmotionList.CompareAscending"/>)
    /// and FUN_14192d100 (m_1b0 on: Unk_EmotionLess, the 0x141764570 body, <see cref="CompareDescending"/>): each action
    /// whose skill exists, a favorite when m_1b1 is on, and with a search text (never "/") whose name (string table 4)
    /// or one of whose keywords (GetActionKeywords split at ", ", FUN_140988d60) holds it (CStringW::Find, case
    /// sensitive) is pushed as {id, key, isNew, isLocked 0, iconPath, isFavorite}; a new one is focused (the last wins).
    /// PadEntriesToGrid, buildActions, then setFocusByEmotion (SetFocusByEmotion @0x14192c930) when one was focused.
    /// </summary>
    void Build(bool descending)
    {
        sorted.Clear();
        sorted.AddRange(IsGms2 ? order : listed.Values);
        var locked = IsGms2 ? LockedNow() : null;
        if (!IsGms2) sorted.Sort(descending ? CompareDescending : EmotionList.CompareAscending);
        actions.Clear();
        uint focus = 0;
        for (int i = 0; i < sorted.Count; i++)
        {
            var e = sorted[i];
            uint id = (uint)e.Id;
            var skill = Skill(id);
            if (skill == null) continue;
            if (favoriteOnly && !e.Entry.Favorite) continue;
            if (search.Length != 0)
            {
                if (search == "/") continue;
                if (!Matches(id)) continue;
            }
            if (e.IsNew) focus = id;
            actions.Add(new Dictionary<string, object>
            {
                ["id"] = id,
                ["key"] = KeyName(id),
                ["isNew"] = e.IsNew ? 1 : 0,
                ["isLocked"] = locked?.Invoke(id) == true ? 1 : 0,
                ["iconPath"] = skill.Icon ?? "",
                ["isFavorite"] = e.Entry.Favorite,
            });
        }
        PadEntriesToGrid(actions, IsGms2);
        FocusId = focus;
        Host.Invoke("buildActions", actions);
        if (focus != 0) Host.Invoke("setFocusByEmotion", focus);
    }

    bool Matches(uint id)
    {
        if ((ActionName(id) ?? "").Contains(search, StringComparison.Ordinal)) return true;
        string keywords = ActionKeywords(id);
        foreach (var word in keywords.Split(KeywordSeparators, StringSplitOptions.RemoveEmptyEntries))
            if (word.Contains(search, StringComparison.Ordinal)) return true;
        return false;
    }

    static readonly char[] KeywordSeparators = { ',', ' ' };

    /// <summary>GetActionKeywords (@0x14192d820): "" without a CDynamicActionData row, else each reserved path followed by
    /// a space ("%s "), right-trimmed.</summary>
    public string ActionKeywords(uint id)
    {
        var reserved = Reserved(id);
        if (reserved == null) return "";
        return string.Concat(reserved.Select(r => r + " ")).TrimEnd();
    }

    string KeyName(uint id)
    {
        if (ActionKeyName != null) return ActionKeyName(id) ?? "";
        var keys = Model.Keys;
        return keys.GetKeyName(keys.FindKeyByActionAndPriority(id, 0));
    }

    /// <summary>PadEntriesToGrid (@0x14192d960): nulls up to max(ceil(count / 6.0f) * 6, 0x18).</summary>
    public static void PadEntriesToGrid(List<object> list, bool gms2 = false)
    {
        int columns = gms2 ? Gms2GridColumns : GridColumns;
        int rounded = (int)(MathF.Ceiling(list.Count / (float)columns) * columns);
        int missing = Math.Max(rounded, gms2 ? Gms2GridMinimum : GridMinimum) - list.Count;
        for (int i = 0; i < missing; i++) list.Add(null);
    }

    /// <summary>Unk_SsEmotionGreater (@0x141764570, skillslot.cpp:1804): the non-permanent first; permanent ones by id
    /// descending, the others by sort time descending, ties by id descending (ids unsigned).</summary>
    public static int CompareDescending(Emotion a, Emotion b)
    {
        if (a.Entry.Permanent != b.Entry.Permanent) return a.Entry.Permanent ? 1 : -1;
        if (!a.Entry.Permanent && a.Entry.SortTime != b.Entry.SortTime) return b.Entry.SortTime.CompareTo(a.Entry.SortTime);
        return ((uint)b.Id).CompareTo((uint)a.Id);
    }

    /// <summary>vfunc_28 (@0x14192bed0); the names are matched without case (_stricmp).</summary>
    public override bool OnCallback(string name, object[] args)
    {
        if (base.OnCallback(name, args)) return true;
        switch (name.ToLowerInvariant())
        {
            case "onfavoritesort":
                if (args.Length == 0) return false;         // SetArgsIfAny fails: return 0
                favoriteOnly = Rt.ToBoolean(args[0]);
                Refresh();
                return false;
            case "onsort":
                if (args.Length == 0) return false;
                sortFlag = Rt.ToBoolean(args[0]);
                Refresh();
                return false;
            case "onfavorite":
            {
                if (args.Length == 0) return false;
                uint id = Rt.ToUint32(args[0]);
                if (id == 0) return false;
                if (!listed.TryGetValue(id, out var e)) return false;
                ushort level = e.Level;
                bool favorite = args.Length > 1 && Rt.ToBoolean(args[1]);
                e.Entry = e.Entry with { Favorite = favorite };
                Send(new EmoteFavoriteRequest((int)id, level, favorite));
                if (favoriteOnly) Refresh();
                return false;
            }
            case "onsearch":
                if (args.Length == 0) return false;
                SetSearchText(Rt.ToString(args[0]) ?? "");
                return false;
            case "onselectemotion":
            {
                // vfunc_28 (uidynamicactiondialog.cpp:311-318): PopUInt, 0 ignored
                if (args.Length == 0) return false;
                uint id = Rt.ToUint32(args[0]);
                if (id == 0) return false;
                UseAction(id);
                return false;
            }
            case "onshiftrclick":
            {
                // vfunc_28 (uidynamicactiondialog.cpp:336-343): PopUInt, 0 ignored
                if (args.Length == 0) return false;
                uint id = Rt.ToUint32(args[0]);
                if (id == 0) return false;
                PreviewAction(id);
                return false;
            }
            case "onfocusin":
            {
                if (args.Length == 0) return false;
                uint id = Rt.ToUint32(args[0]);
                if (id == 0) return false;
                FocusIn(id);
                return false;
            }
            case "onfocusout":
                if (!boxUp) ClearBind();            // m_178.m_0 == 0: m_178.Clear
                return false;
        }
        return false;
    }

    KeyTable Keys => Model.Keys;

    void ClearBind() { boxUp = false; bindAction = 0; bindKey = 0; }

    /// <summary>onFocusIn (vfunc_28 @0x14192bed0, uidynamicactiondialog.cpp:319-331): m_178 is cleared and takes the action,
    /// m_184 keeps the action with the key it had (FindKeyByActionAndPriority(action, 0)), and that key is bound to
    /// nothing (FUN_14192df00(key, 0)) so the next key press can take its place.</summary>
    public void FocusIn(uint action)
    {
        ClearBind();
        bindAction = action;
        int key = Keys.FindKeyByActionAndPriority(action, 0);
        prevKey = key;
        prevAction = action;
        Bind(key, 0);
    }

    /// <summary>FUN_14192df00 @0x14192df00 (:697-705): SetKeyBindingAndSync(key, 2, action, 0, 0); on success the list is
    /// rebuilt (FUN_14192c6b0) and FUN_14142a8b0 (no reader) follows.</summary>
    bool Bind(int key, uint action)
    {
        if (!Keys.SetKeyBindingAndSync(key, 2, action, 0, 0)) return false;
        Refresh();
        return true;
    }

    /// <summary>
    /// vfunc_13 @0x14192b520 (:210-265) once a key is held (FindActiveKey) while m_178 holds an action and no box is up: a key
    /// that cannot be rebound (IsKeyRebindable) clears m_178 and shows box 0x84c; a free key is bound (m_178 clears when that
    /// worked); a used one asks (box 0x84f with the other action's name, a quick slot's with its key) unless that action is in
    /// key setting category 12, which is replaced at once. True = the key was taken.
    /// </summary>
    public bool OnKey(int key)
    {
        if (!CapturingKey || key == 0) return false;
        if (key == 1) return false;   // DIK Escape: UIDialog::vfunc_13 runs first and closes the window (uidialog.cpp:848, vfunc_69)
        if (!KeyTable.IsKeyRebindable(key))
        {
            ClearBind();
            ShowBox(MessageBoxQueue.Create(0, MessageBoxData.Common(0x84c), null, ""));        // FUN_140d73bc0
            return true;
        }
        if (Keys.GetKeyAction(key) == 0)                                                        // IsKeyUnbound
        {
            if (Bind(key, bindAction)) ClearBind();
            return true;
        }
        boxUp = true;
        bindKey = key;
        long other = Keys.GetKeyAction(key);
        string name = KeyTable.IsQuickSlotAction(other)
            ? Ms2.Quest.ClientFormat.Format("{0}[{1}]", Keys.ActionName(other), Keys.GetKeyName(key))
            : Keys.ActionName(other);
        if (!Keys.IsListedInCategory12(other))
        {
            ShowBox(MessageBoxQueue.Create(1, Ms2.Quest.ClientFormat.Format(MessageBoxData.Common(0x84f), name), this, ""));
            return true;
        }
        if (Bind(key, bindAction)) ClearBind();
        return true;
    }

    /// <summary>OnMessage @0x14192ae40 (:155-175): the box closed (FUN_14151f200); OK binds the used key to the action being
    /// bound, anything else gives the focused action its old key back and clears m_list's selection; m_178 is cleared.</summary>
    public bool OnMessageBox(MessageBoxController sender, int button, string tag)
    {
        MessageBoxQueue.Next();
        if (button == 0) Bind(bindKey, bindAction);
        else
        {
            Bind(prevKey, prevAction);
            if (Host?.Child("m_list") is { } list) Host.Set(list, "selectedIndex", -1);        // SetSelectedIndex(-1)
        }
        ClearBind();
        return true;
    }

    /// <summary>UseAction @0x14192c9b0 (uidynamicactiondialog.cpp:449-457): nothing without the local player or in cube mode;
    /// else MyPC::FUN_141525480(id, 0) (<see cref="UseSkill"/>).</summary>
    public void UseAction(uint id)
    {
        if (!HasPlayer()) return;
        if (InCubeMode()) return;
        UseSkill(id);
    }

    /// <summary>
    /// vfunc_13 @0x14192b520 (uidynamicactiondialog.cpp:210-226): Enter (0x1c) while this dialog is on top and
    /// <c>m_inputSearch</c> has focus commits <see cref="SetSearchText"/>, focuses the dialog, and unfocuses the input.
    /// </summary>
    public bool EnterKey()
    {
        if (Host?.Entity == null || IsClosed) return false;
        if (Model.TopLayer != Host.Id) return false;
        if ((Host.Child("m_inputSearch") ?? Host.FindNamed("m_inputSearch")) is { } input && Rt.ToBoolean(Host.Get(input, "focused")))
        {
            SetSearchText(Rt.ToString(Host.Get(input, "text")) ?? "");
            Host.Set(Host.Entity, "focused", true);
            Host.Set(input, "focused", false);
            return true;
        }
        return false;
    }

    /// <summary>
    /// vfunc_49 @0x14192bb30 (uidynamicactiondialog.cpp:270-303): emotion hover tooltip. Needs a CDynamicActionData row,
    /// an entry in <c>m_190</c> (<c>listed</c>), and a local player; builds the skill tooltip via FUN_1409e1b80 (flags 0x10),
    /// replaces <c>statDescription</c> with <c>{ type 1, level "", cooltime keywords }</c>, clears <c>enablePuton</c>,
    /// and when the emotion has a positive expiry sets <c>skillPeriod</c> with common string 0xb8 (or 0xb9 if expired).
    /// </summary>
    public override IDictionary<string, object> GetTooltip(object[] args)
    {
        if (args == null || args.Length == 0) return null;
        uint action = Rt.ToUint32(args[0]);
        if (Reserved(action) == null) return null;
        if (!listed.TryGetValue(action, out var e)) return null;
        if (!HasPlayer()) return null;
        var tooltip = BuildSkillTooltip != null ? BuildSkillTooltip(action) : DefaultSkillTooltip(action);
        if (tooltip == null) return null;
        tooltip["statDescription"] = new Dictionary<string, object>
        {
            ["type"] = 1,
            ["level"] = "",
            ["cooltime"] = ActionKeywords(action),
        };
        tooltip["enablePuton"] = "";
        long period = e.Entry.Expire;
        if (period > 0)
        {
            var tm = Ms2.Net.MsTime.LocalTm(period);
            int stringId = Now() > period ? 0xb9 : 0xb8;
            tooltip["skillPeriod"] = Ms2.Quest.ClientFormat.Format(
                Model?.Tables?.Common(stringId) ?? "", tm.Year, tm.Month, tm.Day, tm.Hour, tm.Minute);
        }
        return tooltip;
    }

    AsTooltip DefaultSkillTooltip(uint action)
    {
        if (Model?.Tables is not { } tables) return null;
        var player = TooltipPlayer?.Invoke();
        int level = player?.Jobs?.FindSkill(action) is { } js ? js.Level : 1;
        return SkillTooltip.Build(tables, player, action, level, 0x10, false);
    }

    /// <summary>SetSearchText (@0x14192d790): an equal text (CompareNoCase) changes nothing; else it is kept and the list
    /// refreshed.</summary>
    public void SetSearchText(string text)
    {
        if (string.Equals(search, text, StringComparison.OrdinalIgnoreCase)) return;
        search = text;
        Refresh();
    }
}

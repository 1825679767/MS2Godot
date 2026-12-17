using Ms2.Avm2;

namespace Ms2.Ui.Hud;

/// <summary>
/// UIGamePadMenuDialog (client/ms2/uigamepadmenudialog.cpp; UI id 0x4f63 @0x140c1d3f0, the dialog the key row 800004 toggles,
/// keytable.cpp:843), the C++ side of the movie uigamepadmenudialog: the pad's menu bar. It shows the top items of the
/// "gamePad" menu set of table/gamemenu.xml (EGameMenuSet 1, GetMenuSet @0x140c1c770), one drop-down per group. The movie
/// builds the drop-downs (addMenuEntity), moves its cursor (moveMenu) and opens the current one (menuClick); a click on an entry
/// comes back as ExternalInterface.call(id, the entry's layer name), which runs the entry's m_onClick or toggles its dialog and
/// then closes the menu (vfunc_28 @0x140c1afc0). The entries are the game menu's definitions (<see cref="GameMenuTable"/>).
/// The ctor sets no open / close tween move (m_80 = 0: no transform saved or loaded) and keys while a text field has the focus (m_5c).
/// The keys come as key table ids: the pad's buttons through <see cref="GamePadKeys"/>, the keyboard's through the host's key map.
/// <see cref="NewBy"/> wires CMeratMarketMan::HasBuyableAdProduct (meratmarketman.cpp:2939, <see cref="Shop.MeratHeldProducts.HasBuyableAdProduct"/>).
/// </summary>
public sealed class GamePadMenuController : UiController
{
    public const int UiId = 0x4f63;

    public override string Movie => "uigamepadmenudialog";
    protected override string EntityMethod => "updateAlignment";
    /// <summary>GetTypeName (@0x140c1ae70).</summary>
    public override string TypeName => "GamePadMenuDialog";

    /// <summary>m_5c = 1 (FUN_1422dc3b0(1) in the ctor, uigamepadmenudialog.cpp:108-112).</summary>
    public override bool KeysWhileTextFocused => true;

    /// <summary>m_80 = 0 (:106): no transform saved or loaded (uidialog.cpp:263, :281).</summary>
    public override void SaveTransform() { }
    public override void LoadTransform() { }

    /// <summary>The set GetMenuSet answers (EGameMenuSet gamePad).</summary>
    public const int MenuSet = 1;
    /// <summary>m_nMoveMs (:104): the pause between two menus handed to the movie.</summary>
    public const int MoveMs = 0x32;
    /// <summary>Feature 0xc4: a top entry keeps its tooltip.</summary>
    public const int TooltipFeature = 0xc4;

    /// <summary>CGameMenuTable (the singleton GetGameMenuTable @0x140c1d2f0 returns).</summary>
    public GameMenuTable Table;
    /// <summary>The functions RegisterDefs binds to m_isEnabled / m_hasNew (as <see cref="GameMenuController"/>).</summary>
    public Func<GameMenuDef, bool> EnabledBy = _ => false;
    public Func<GameMenuDef, bool> NewBy = _ => false;
    /// <summary>CGameMenuItem::IsVisible for an item with a filter.</summary>
    public Func<GameMenuItem, bool> FilterPasses = _ => false;
    /// <summary>An entry's m_onClick, and CUIService::ToggleDialog(m_nUiId) for an entry without one.</summary>
    public event Action<GameMenuDef> MenuAction;
    public event Action<int> ToggleDialog;

    readonly List<GameMenuItem> menus = new();                 // m_menus: the top items not yet handed to the movie
    readonly Dictionary<int, int> enable = new();              // m_enable (SetMenuEnable)
    readonly Dictionary<int, int> pages = new();               // m_pages: page -> the child count
    int page, item;                                            // m_nPage, m_nItem
    long timerEnd = -1;                                        // m_timer (-1 = stopped)
    /// <summary>The ms clock the timer runs on.</summary>
    public Func<long> Clock = () => 0;

    public IReadOnlyList<int> PendingMenus => menus.ConvertAll(m => m.Id);
    public int Page => page;
    public int Item => item;
    public IReadOnlyDictionary<int, int> Pages => pages;

    /// <summary>OnLoadComplete (@0x140c1af40): UIDialog's, the root's mouse off (FUN_1412761e0(m_30, 0): the pad navigates by key
    /// only), then UpdateAlignment.</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        if (Host.Player.Root != null)
        {
            Host.Set(Host.Player.Root, "mouseChildren", false);
            Host.Set(Host.Player.Root, "mouseEnabled", false);
        }
        UpdateAlignment();
    }

    /// <summary>vfunc_67 (@0x140c1aec0): UIDialog's close, then the pages, the timer and the queued menus are dropped.</summary>
    public override void Close()
    {
        base.Close();
        pages.Clear();
        timerEnd = -1;
        menus.Clear();
    }

    /// <summary>UpdateAlignment (@0x140c1b550): the menus to show (FUN_140c1c010) are queued, the movie told their count
    /// (updateAlignment) and the timer started.</summary>
    public void UpdateAlignment()
    {
        if (Host?.Entity == null || Table == null) return;
        CollectMenus();
        if (menus.Count == 0) return;
        Host.Invoke("updateAlignment", menus.Count);
        timerEnd = Clock() + MoveMs;
    }

    /// <summary>FUN_140c1c010 (@0x140c1c010): the set's top items that have a definition whose m_isEnabled is unset or true.</summary>
    void CollectMenus()
    {
        menus.Clear();
        foreach (var top in Table.TopItems(MenuSet))
        {
            var def = Table.Find(top.Id);
            if (def == null) continue;
            if (def.EnabledBy != null && !EnabledBy(def)) continue;
            menus.Add(top);
        }
    }

    /// <summary>vfunc_72 (@0x140c1b400): when the timer has run out, the first queued menu goes to the movie; with the queue
    /// empty the cursor is put on the last row of the first page (m_nItem = its count - 1, moveMenu), else the timer runs on.</summary>
    public void Tick(long nowMs)
    {
        if (timerEnd < 0 || nowMs < timerEnd) return;
        timerEnd = -1;
        if (menus.Count == 0) return;
        AddFirstMenu();
        menus.RemoveAt(0);
        if (menus.Count == 0)
        {
            item = pages.TryGetValue(page, out int n) ? n : item;
            item -= 1;
            Host.Invoke("moveMenu", page, item);
        }
        else timerEnd = nowMs + MoveMs;
    }

    /// <summary>FUN_140c1b620 (@0x140c1b620): {row, col} and the item's fields; a hidden, undefined-condition-false or disabled
    /// item is not sent. The visible, enabled children with fields go into a DataProvider as "child" and their count under the next
    /// page index; then addMenuEntity.</summary>
    void AddFirstMenu()
    {
        var node = menus[0];
        var obj = new Members();
        obj.Add("row", node.Row);
        obj.Add("col", node.Col);
        if (!IsVisible(node) || !Fields(node.Id, obj, false) || !IsMenuEnabled(node.Id)) return;
        if (node.Children.Count > 0)
        {
            var dp = Host.RT.Construct(Host.RT.GetClass("scaleform.clik.data.DataProvider"), Array.Empty<object>());
            int count = 0;
            foreach (var child in node.Children)
            {
                if (!IsVisible(child) || !IsMenuEnabled(child.Id)) continue;
                var co = new Members();
                if (!Fields(child.Id, co, true)) continue;
                Host.Invoke(dp, "push", Host.Obj(co.Done()));
                count++;
            }
            obj.Add("child", dp);
            pages[pages.Count] = count;
        }
        else pages[pages.Count] = 0;
        Host.Invoke("addMenuEntity", Host.Obj(obj.Done()));
    }

    /// <summary>The members of one entry object: at most six (row, col, name, layerName, tooltipName, child).</summary>
    sealed class Members
    {
        public (string, object)[] Items = new (string, object)[6];
        int n;
        public void Add(string key, object value)
        {
            if (n == Items.Length) Array.Resize(ref Items, n + 2);
            Items[n++] = (key, value);
        }
        public (string, object)[] Done() { Array.Resize(ref Items, n); return Items; }
    }

    bool IsVisible(GameMenuItem i) => i.FilterType.Length == 0 || FilterPasses(i);

    /// <summary>FUN_140c1c160 (@0x140c1c160): an entry's fields; false when its m_isEnabled says no. An entry with no definition
    /// is answered true with no fields. The name carries "_event" while m_hasNew says so; the tooltip is the localized caption
    /// (a child's with " [key]" of its key command), empty for a top entry without feature 0xc4.</summary>
    bool Fields(int id, Members obj, bool child)
    {
        var def = Table.Find(id);
        if (def == null) return true;
        if (def.EnabledBy != null && !EnabledBy(def)) return false;
        string tip = Host.Player.Translate?.Invoke(def.Label) ?? def.Label;
        bool isChild = Table.IsChild(id, MenuSet);
        if (isChild && def.KeyBind != 0)
        {
            string key = Model.Keys.GetKeyName(Model.Keys.FindKeyByActionAndPriority(def.KeyBind, 0));
            if (key.Length > 0) tip += " [" + key + "]";
        }
        string name = def.NewBy != null && NewBy(def) ? def.Name + "_event" : def.Name;
        obj.Add("name", name);
        obj.Add("layerName", name);
        obj.Add("tooltipName", !Model.IsFeatureEnabled(TooltipFeature) && !isChild ? "" : tip);
        return true;
    }

    /// <summary>IsMenuEnabled (@0x140c1bf90): the kept enable state, 1 when none.</summary>
    public bool IsMenuEnabled(int id) => !enable.TryGetValue(id, out int v) || v != 0;

    /// <summary>FUN_140c1bfe0 (@0x140c1bfe0), NotifyCompleteMyPC: the kept enable states are forgotten.</summary>
    public void ClearEnabled() => enable.Clear();

    /// <summary>SetMenuEnable (@0x140c1ba90): setMenuEnable(name, state) on the top entry's drop-down when it is built, else the
    /// state is kept for its build.</summary>
    public void SetMenuEnable(int id, int state)
    {
        int top = Table?.FindTopId(id, MenuSet) ?? 0;
        if (MenuButton(Table?.Find(top)?.Name ?? "") is { } b) Host.Invoke(b, "setMenuEnable", Table.Find(id)?.Name ?? "", state);
        else enable[id] = state;
    }

    /// <summary>GetMenuButton (@0x140c1be20): m_menus' entry of that name, its m_button.</summary>
    object MenuButton(string name)
    {
        if (Host?.Entity == null || Host.Child("m_menus") is not AsObject menusClip) return null;
        var entry = Host.Invoke(menusClip, "getChildByName", name);
        return Rt.IsNullish(entry) ? null : Host.Invoke(entry, "getChildByName", "m_button") is { } b && !Rt.IsNullish(b) ? b : null;
    }

    /// <summary>
    /// vfunc_28 (@0x140c1afc0): "OnMove" is taken. Else the entry of the name (its "_event" suffix cut): its m_onClick, or without one
    /// ToggleDialog of its UI id, then the menu closes. A name with no entry is not taken.
    /// </summary>
    public override bool OnCallback(string name, object[] args)
    {
        if (string.Equals(name, "OnMove", StringComparison.OrdinalIgnoreCase)) return true;
        int e = name.IndexOf("_event", StringComparison.Ordinal);
        var def = Table?.FindByName(e >= 0 ? name[..e] : name);
        if (def == null) return false;
        if (def.Action != null) MenuAction?.Invoke(def);
        else if (def.UiId != 0) ToggleDialog?.Invoke(def.UiId);
        Close();
        return true;
    }

    /// <summary>The action vfunc_13 asks for (IsActionKeyPressed(0x493e2)): the default pad and keyboard rows bind it (DefaultXboxKey
    /// X 0x9c, DefaultPSKey 0x9b, DefaultKey Space).</summary>
    public const long ConfirmAction = 0x493e2;

    /// <summary>
    /// vfunc_13 (@0x140c1b230) for one pressed key id: a closed dialog (vfunc_55) or one without its movie takes nothing; the pad's
    /// d-pad keys 0x92-0x95 (<see cref="GamePadKeys"/>) step the cursor (WasKeyPressed, <see cref="MoveCursor"/>); otherwise a key
    /// the key table binds to <see cref="ConfirmAction"/> calls the movie's menuClick (opens the current drop-down). Any other key
    /// is left to the next handler (vfunc_13 returns 0). The base UIDialog::vfunc_13 first is the host's Esc walk.
    /// </summary>
    public bool KeyPressed(int key)
    {
        if (IsClosed || Host?.Entity == null) return false;
        if (key is >= GamePadKeys.DpadUp and <= GamePadKeys.DpadRight) { MoveCursor(key); return true; }
        if (!Host.Model.Keys.IsKeyBoundToAction(key, ConfirmAction)) return false;
        Host.Invoke("menuClick");
        return true;
    }

    /// <summary>MoveCursor (@0x140c1c530): the page or row stepped by the key, wrapped (a page past either end goes to the other
    /// end; a row past either end of the page's rows likewise), then moveMenu(page, row).</summary>
    public void MoveCursor(int key)
    {
        int count = pages.Count;
        pages.TryGetValue(page, out int sub);
        switch (key)
        {
            case 0x92: item -= 1; break;
            case 0x93: item += 1; break;
            case 0x94: page -= 1; pages.TryGetValue(page, out sub); item = sub - 1; break;
            case 0x95: page += 1; pages.TryGetValue(page, out sub); item = sub - 1; break;
            default: return;
        }
        if (page < 0) page = count - 1;
        else if (page >= count) page = 0;
        else if (item < 0) item = sub - 1;
        else if (item >= sub) item = 0;
        Host.Invoke("moveMenu", page, item);
    }
}

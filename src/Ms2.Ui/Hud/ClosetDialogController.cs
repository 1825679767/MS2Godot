using Ms2.Avm2;
using Ms2.Net.Wire;
using Ms2.Net.Packets;
using Ms2.Quest;
using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>One closet tab (UIClosetDialog's CTab: the layer m_1c, the index, the key id m_20, the name and the saved slots).</summary>
public sealed class ClosetTab
{
    public int Index, Layer, KeyId;
    public string Name = "";
    public List<WardrobeSlot> Slots = new();
    /// <summary>CTab::IsEmpty: a tab the server never described (no info).</summary>
    public bool HasInfo;
    /// <summary>CTab::ItemsEmpty: no saved slot.</summary>
    public bool ItemsEmpty => Slots.Count == 0;

    public static ClosetTab From(WardrobeTab t) => new() { Index = t.Index, Layer = t.Layer, KeyId = t.KeyId, Name = t.Name ?? "", Slots = t.Slots.ToList(), HasInfo = true };
}

/// <summary>
/// UIClosetDialog (client/ms2/uiclosetdialog.cpp, UI id 0x4f76, type name "ClosetDialog", movie uiclosetdialog): the wardrobe of
/// saved looks. Each tab (MaxClosetMaxCount of them) stores up to 14 slots of one equipment layer (game 0, skin 1, costume 2
/// with feature 0x8e); the server sends a tab with Wardrobe type 5 (OnPacket @0x140bdc020, ReceiveTab @0x140bddcf0), and the
/// buttons send Save / Apply (put on) / Clear / Rename (SendSave, SendApply, SendClear, SendRename). The window opens from
/// the character window's closet button, which the feature 0xe3 shows.
/// <para>
/// OnLoadComplete @0x140bd9c00 finds m_save, m_clear, m_putOn, m_inputKey, m_tab, m_tabAdd, m_equipLayer and m_symbol, listens
/// to their clicks and index changes, then initData (the tab rows, the layer rows, the tab limit) and selects tab 0. The tab's
/// slots reach the movie as updateData's dataSlot list (one object per group, in the movie's slot index order RH CP PD CL PA MT
/// EY LH EA BE GL RI SH FH); an item the player no longer has is shown disabled, a two-handed item's left hand and a suit's
/// pants gray. The movie asks each slot's tooltip with getTooltip(slot, index).
/// </para>
/// <para>
/// The shortcut key input is ported below: OnInputKey (@0x140bdea60), OnInputEnd (@0x140bdee80), the key press handler
/// (vfunc_13 @0x140bdb1e0), AssignKey with its swap box (OnKeyConfirmed @0x140bdfe00), the key's name on each tab, and
/// <see cref="RequestById"/> applying the tab of a key id.
/// </para>
/// <para>
/// Server difference (not a client gap): the upstream GMS2 server sends the equip slot itself (RH 5) where the client reads the
/// packet slot n as the equip slot n + 1, so its saved items show one group over; the KMS server sends the client's numbering.
/// </para>
/// <para>
/// A row's packet slot goes through GetEquipSlotGroup (@0x140be4750, uiclosetdialog.cpp:179), which reads DAT_142d34e50
/// (data_rdata_game.cpp:103): row n gives the equip slot n + 1 (packet slot 4 = RH 5).
/// </para>
/// <para>
/// The tab name's ban word check (IClientPlatform::vfunc_37) passes every name on every platform this client builds
/// (CClientPlatformBase::vfunc_37 returns 1, ms2clientplatformbase.cpp:311; the Tencent one too, ms2clientplatformtencent.cpp:155),
/// so no check is made. The battle state of vfunc_73 (:619) and SendApply (:1490) is PCBase::vfunc_65 (pcbase.cpp:1286) == 1,
/// the own emotion battle state the host gives as <see cref="InBattle"/>.
/// </para>
/// </summary>
public sealed class ClosetDialogController : UiController
{
    public override string Movie => "uiclosetdialog";
    protected override bool TweenEnabled => true;   // UIClosetDialog ctor: SetTweenEnabled(1) (uiclosetdialog.cpp:400)
    protected override string EntityMethod => "initData";
    /// <summary>GetTypeName.</summary>
    public override string TypeName => Name;
    public const string Name = "ClosetDialog";
    public const int UiId = 0x4f76;
    /// <summary>The feature that shows the closet (vfunc_75), and the one that adds the costume layer.</summary>
    public const int ClosetFeature = 0xe3, CostumeFeature = 0x8e;
    /// <summary>The slot ids of the movie's groups, in its slot index order: RH CP PD CL PA MT EY LH EA BE GL RI SH FH.</summary>
    public static readonly int[] Groups = { 5, 6, 15, 8, 9, 7, 13, 4, 14, 17, 10, 16, 11, 12 };
    /// <summary>The tab shortcut key ids the client hands out (0xdbba1 to 0xdbbaa, one per tab).</summary>
    public const int FirstKeyId = 0xdbba1, KeyIdCount = 10;
    /// <summary>The changed-slot refresh period of vfunc_72, in milliseconds.</summary>
    public const int RefreshMsec = 500;
    public const int LeftHand = 4, Pants = 9, Clothes = 8, RightHand = 5;

    /// <summary>The tab limit (Client::Constants MaxClosetMaxCount) and the name length (MaxClosetTabNameLength).</summary>
    public int MaxTabs = 5, MaxNameLength = 10;

    public IReadOnlyList<ClosetTab> Tabs => tabs;
    readonly List<ClosetTab> tabs = new();
    public int Selected { get; private set; } = -1;
    /// <summary>The equipment layer the dropdown shows (0 game, 1 skin, 2 costume, 3 none).</summary>
    public int Layer { get; private set; }
    /// <summary>The slots updateData last gave, by group (null = empty).</summary>
    public IReadOnlyList<ClosetCell> Cells => cells;
    ClosetCell[] cells = new ClosetCell[Groups.Length];
    readonly HashSet<int> changed = new();
    long lastFlushMsec;

    /// <summary>MessageBoxQueue.Show.</summary>
    public Action<MessageBoxData> ShowBox = MessageBoxQueue.Show;
    /// <summary>ShowSystemNotice(common string).</summary>
    public Action<string> Notice = _ => { };
    /// <summary>SendOp::Wardrobe.</summary>
    public Action<IOutPacket> Send = _ => { };
    /// <summary>FindItemByUid in the bag, else the worn item of that uid (null = the player no longer has it).</summary>
    public Func<long, Item> FindOwnedItem = _ => null;
    /// <summary>The worn items of an equipment layer (0 game, 1 skin, 2 costume): what Save stores.</summary>
    public Func<int, int> WornCount = _ => 1;
    /// <summary>The battle state (vfunc_73 refuses to open, Apply is refused).</summary>
    public Func<bool> InBattle = () => false;
    /// <summary>The key a tab's shortcut action is bound to: its name, "" when none.</summary>
    public Func<int, string> KeyName = _ => "";

    public readonly record struct ClosetCell(Item Item, bool Owned, bool Gray);

    object save, clear, putOn, inputKey, tabBar, tabAdd, equipLayer, symbol;

    /// <summary>The tab at an index (null when none was received or created).</summary>
    public ClosetTab TabAt(int index) => (uint)index < (uint)tabs.Count ? tabs[index] : null;

    /// <summary>The first index without a tab with info, -1 when all <see cref="MaxTabs"/> are used (EmptyTabIndex).</summary>
    public int EmptyTabIndex()
    {
        for (int i = 0; i < MaxTabs; i++)
            if (TabAt(i) is not { HasInfo: true }) return i;
        return -1;
    }

    /// <summary>The layer name the dropdown rows and the messages use: $s_myInfo_game / _skin / _codi, Flash table keys
    /// (GFxManager::Localize), as the dropdown rows' labels.</summary>
    public string LayerName(int layer)
    {
        string key = layer switch { 0 => "$s_myInfo_game", 1 => "$s_myInfo_skin", _ => "$s_myInfo_codi" };
        return Host.Player.Translate?.Invoke(key) ?? key;
    }

    string Str(string key) => Model.Tables.Common(key) ?? "";
    string Fmt(string key, params object[] args) => ClientFormat.Format(Str(key), args);

    // ---- loading ----

    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        save = Host.Child("m_save"); clear = Host.Child("m_clear"); putOn = Host.Child("m_putOn"); inputKey = Host.Child("m_inputKey");
        tabBar = Host.Child("m_tab"); tabAdd = Host.Child("m_tabAdd"); equipLayer = Host.Child("m_equipLayer"); symbol = Host.Child("m_symbol");
        if (save == null || clear == null || putOn == null || inputKey == null || tabBar == null || tabAdd == null || equipLayer == null || symbol == null) return;
        Click(save, OnSave); Click(clear, OnClear); Click(putOn, OnPutOn); Click(tabAdd, OnTabAdd);
        Listen(inputKey, "focusIn", _ => OnInputKey());
        Listen(inputKey, "focusOut", _ => OnInputEnd());
        Listen(tabBar, "clikIndexChange", _ => SelectTab(Rt.ToInt32(Host.Get(tabBar, "selectedIndex"))));
        Listen(tabBar, "listIndexChange", _ => OnTabMenu());
        Listen(equipLayer, "listIndexChange", _ => OnEquipLayer(Rt.ToInt32(Host.Get(equipLayer, "selectedIndex"))));
        MaxTabs = Math.Max(1, Model.Tables.MaxClosetMaxCount);
        MaxNameLength = Math.Max(1, Model.Tables.MaxClosetTabNameLength);
        if (tabs.Count > MaxTabs) tabs.RemoveRange(MaxTabs, tabs.Count - MaxTabs);   // the tabs given before the load, at the real limit
        if (tabs.Count == 0) EnsureDefaultTab();
        Host.Invoke("initData", Host.Obj(("dpTab", TabRows()), ("dpEquipLayer", LayerRows()), ("maxTabCount", MaxTabs)));
        Host.Set(tabBar, "selectedIndex", 0);
        SelectTab(0);
    }

    void Click(object button, Action action) => Listen(button, "buttonClick", _ => action());

    void Listen(object target, string ev, Action<object[]> handler)
    {
        Func<object[], object> f = a => { Host.RT.Guard("closet " + ev, () => handler(a)); return null; };
        Host.Invoke(target, "addEventListener", ev, f, false, 0, false);
    }

    /// <summary>vfunc_65: tab 0 empty, a default tab named s_closet_default_tab_name (arg 1) is made and sent as a rename.</summary>
    void EnsureDefaultTab()
    {
        if (TabAt(0) is { HasInfo: true }) return;
        var t = new ClosetTab { Index = 0, Name = Fmt("s_closet_default_tab_name", 1), HasInfo = true };
        PutTab(t);
        Send(WardrobeRequest.RenameTab(0, t.Name));
    }

    void PutTab(ClosetTab t)
    {
        while (tabs.Count <= t.Index) tabs.Add(null);
        tabs[t.Index] = t;
    }

    object TabRows()
    {
        var rows = new List<object>();
        foreach (var t in tabs)
            if (t is { HasInfo: true }) rows.Add(TabRow(t));
        return DataProvider(rows);
    }

    object TabRow(ClosetTab t) => Host.Obj(
        ("label", t.Name),
        ("tooltipData", Host.Obj(("className", "export_common_tooltip_tooltipText"), ("id", Fmt("s_closet_tooltip_tab", t.Name)), ("align", "topLeft"))),
        ("menuDp", DataProvider(new List<object> { Host.Obj(("label", "$s_closet_menu_change_name")) })),
        ("tabIndex", t.Index));

    object LayerRows()
    {
        var rows = new List<object>();
        for (int i = 0; i < 3; i++)
        {
            if (i == 2 && !Model.IsFeatureEnabled(CostumeFeature)) continue;
            rows.Add(Host.Obj(("label", i switch { 0 => "$s_myInfo_game", 1 => "$s_myInfo_skin", _ => "$s_myInfo_codi" }), ("tabIndex", i)));
        }
        return DataProvider(rows);
    }

    /// <summary>ASDataProvider: a scaleform.clik.data.DataProvider with the rows pushed (the movie's setters take that type).</summary>
    object DataProvider(IEnumerable<object> values)
    {
        var dp = Host.RT.Construct(Host.RT.GetClass("scaleform.clik.data.DataProvider"), Array.Empty<object>());
        foreach (var v in values) Host.Invoke(dp, "push", v);
        return dp;
    }

    /// <summary>vfunc_73: the closet does not open in the battle state (notice s_closet_msg_cant_use_when_battle_state).</summary>
    public bool CanOpen(UiModel model)
    {
        if (!InBattle()) return true;
        Notice(model.Tables.Common("s_closet_msg_cant_use_when_battle_state") ?? "");
        return false;
    }

    // ---- packets ----

    /// <summary>OnPacket type 5 (ReceiveTab): the tab replaces the one at its index; an open closet selects it.</summary>
    public void OnWardrobe(WardrobeMessage m)
    {
        if (m.Tab == null) return;
        var t = ClosetTab.From(m.Tab);
        // ReceiveTab (:963) sizes m_tabs to MaxClosetMaxCount and drops an index past it; before the load the limit is not read
        // yet, so the tab is kept and OnLoadComplete trims to the limit.
        if (t.Index < 0 || (Host?.Entity != null && t.Index >= MaxTabs)) return;
        PutTab(t);
        if (Host?.Entity == null || IsClosed || tabBar == null) return;
        Host.Invoke("initData", Host.Obj(("dpTab", TabRows()), ("maxTabCount", MaxTabs)));
        Host.Set(tabBar, "selectedIndex", RowOf(t.Index));
        SelectTab(t.Index);
    }

    /// <summary>The tab's row in the movie's list (the rows are the tabs with info, in index order).</summary>
    int RowOf(int index) => tabs.Take(index).Count(t => t is { HasInfo: true });

    // ---- selection ----

    /// <summary>SelectTab: the tab's slots, layer and buttons pushed to the movie; the key name under the key button.</summary>
    public void SelectTab(int row)
    {
        if (Host?.Entity == null) return;
        var visible = tabs.Where(t => t is { HasInfo: true }).ToList();
        var tab = (uint)row < (uint)visible.Count ? visible[row] : null;
        Selected = tab?.Index ?? -1;
        changed.Clear();
        if (tab == null)
        {
            cells = new ClosetCell[Groups.Length];
            Host.Invoke("updateData", Host.Obj());
            return;
        }
        Layer = tab.Layer;
        cells = Populate(tab);
        var list = new List<object>();
        for (int g = 0; g < cells.Length; g++) list.Add(SlotObject(g, cells[g]));
        Host.Invoke("updateData", Host.Obj(
            ("dataSlot", Host.Obj(("list", list))),
            ("selectedEquipLayerTabIndex", Layer),
            ("enableEquipLayer", tab.ItemsEmpty),
            ("enableClear", !tab.ItemsEmpty),
            ("shortCutKeyName", KeyName(KeyOf(tab)))));
    }

    /// <summary>TabIdentifier: the tab's key id, else the first free id of the ten.</summary>
    public int KeyOf(ClosetTab tab)
    {
        if (tab.KeyId != 0) return tab.KeyId;
        for (int i = 0; i < KeyIdCount; i++)
            if (!tabs.Any(t => t is { } x && x.KeyId == FirstKeyId + i)) return FirstKeyId + i;
        return 0;
    }

    // ---- shortcut key input (uiclosetdialog.cpp:540-620, :1078-1126, :1265-1366) ----------------------------------------

    /// <summary>KeyTable priority/layout used by AssignKey (GetKeyTable()->FUN_1414319f0(), 0 = keyboard).</summary>
    public Func<int> KeyLayout = () => 0;
    /// <summary>CKeyTable::FUN_14142a8b0(nId): optional notification that an action's binding changed.</summary>
    public Action<long> NotifyKeyChanged;

    ClosetTab pendingKeyTab, pendingSwapTab;
    int pendingKey, pendingSwapKey;
    bool pendingKeyBusy;

    /// <summary>Whether the closet shortcut input is waiting for a key press (m_pendingKey active and not awaiting a
    /// swap confirmation box).</summary>
    public bool WaitingForKey => pendingKeyTab != null && !pendingKeyBusy;

    /// <summary>UIClosetDialog::TabName (stringtable.cpp:820): tab name for closet key id 0xdbba1..0xdbbaa.</summary>
    public string TabNameForKeyId(long keyId) =>
        tabs.FirstOrDefault(t => t is { HasInfo: true } x && x.KeyId == keyId)?.Name ?? "";

    /// <summary>UIClosetDialog::OnInputKey (@0x140bdea60, uiclosetdialog.cpp:1078-1109): clears the key input text,
    /// records the current tab and its existing key for rollback, and unassigns the old key while waiting for a press.</summary>
    public void OnInputKey()
    {
        if (Host?.Entity == null || IsClosed) return;
        if (inputKey != null)
        {
            Host.Set(inputKey, "text", "");
            Host.Set(inputKey, "focused", false);
        }
        ClearPendingKey();
        var tab = TabAt(Selected);
        if (tab == null) return;
        pendingKeyTab = tab;
        int layout = KeyLayout();
        int oldKey = Model?.Keys?.FindKeyByActionAndPriority(KeyOf(tab), layout) ?? 0;
        pendingSwapTab = tab;
        pendingSwapKey = oldKey;
        if (oldKey != 0) AssignKey(oldKey, 0);
    }

    /// <summary>UIClosetDialog::OnInputEnd (@0x140bdee80, uiclosetdialog.cpp:1111-1120): cancels pending capture unless a
    /// swap confirmation box is currently open (m_pendingKey->IsBusy()).</summary>
    public void OnInputEnd()
    {
        if (Host?.Entity == null) return;
        if (pendingKeyTab != null && !pendingKeyBusy) ClearPendingKey();
    }

    void ClearPendingKey() { pendingKeyTab = null; pendingKey = 0; pendingKeyBusy = false; }

    /// <summary>UIClosetDialog::vfunc_13 (@0x140bdb1e0, uiclosetdialog.cpp:540-615): handles a keyboard key press while
    /// waiting for a closet shortcut assignment. Returns true when consumed.</summary>
    public bool OnKeyInput(int key)
    {
        if (!WaitingForKey || key == 0 || Model?.Keys is not { } keys) return false;
        int index = Selected;
        if (index < 0 || TabAt(index) == null) return false;
        if (!KeyTable.IsKeyRebindable(key))
        {
            ClearPendingKey();
            ShowBox(MessageBoxQueue.Create(0, Model.Tables.Common(0x84c) ?? "", null, ""));
            return true;
        }
        int id = KeyOf(TabAt(index));
        if (keys.IsKeyUnassigned(key))
        {
            if (AssignKey(key, id)) { SelectTab(index); ClearPendingKey(); }
            return true;
        }
        long existing = keys.GetKeyAction(key);
        if (keys.IsListedInCategory12(existing))
        {
            if (AssignKey(key, id)) { SelectTab(index); ClearPendingKey(); }
            return true;
        }
        pendingKeyBusy = true;
        pendingKey = key;
        string label = keys.GetKeyActionLabel(key);
        var box = MessageBoxQueue.CreateWithCallback(ClientFormat.Format(Model.Tables.Common(0x84f) ?? "", label), 1, OnKeyConfirmed);
        box.Append(index);
        ShowBox(box);
        return true;
    }

    /// <summary>UIClosetDialog::OnKeyConfirmed (@0x140bdfe00, uiclosetdialog.cpp:1265-1288): yes assigns the pressed key
    /// to the tab; no restores the tab's previous key.</summary>
    public bool OnKeyConfirmed(int result, MessageBoxData box)
    {
        if (Host?.Entity == null || pendingKeyTab == null) return true;
        int index = box.ArgInt(0, -1);
        var tab = TabAt(index);
        if (tab == null) { ClearPendingKey(); return true; }
        int id = KeyOf(tab);
        if (result == 0)
        {
            AssignKey(pendingKey, id);
            SelectTab(index);
        }
        else if (pendingSwapKey != 0)
        {
            AssignKey(pendingSwapKey, id);
            SelectTab(index);
        }
        ClearPendingKey();
        return true;
    }

    /// <summary>UIClosetDialog::AssignKey (@0x140be03a0, uiclosetdialog.cpp:1338-1366): binds key to closet action id in
    /// CKeyTable (SetKeyBindingAndSync, type 2), and when id differs from the current tab's stored KeyId sends
    /// WardrobeRequest.SetKeyId (mode 4) and updates the tab's KeyId.</summary>
    public bool AssignKey(int key, long id)
    {
        if (Model?.Keys is not { } keys) return false;
        int layout = KeyLayout();
        if (!keys.SetKeyBindingAndSync(key, 2, id, 0, layout)) return false;
        NotifyKeyChanged?.Invoke(id);
        var tab = TabAt(Selected);
        if (tab == null || !tab.HasInfo) return false;
        if (id != tab.KeyId)
        {
            Send(WardrobeRequest.SetKeyId(tab.Index, (int)id));
            tab.KeyId = (int)id;
        }
        return true;
    }

    void OnEquipLayer(int index)
    {
        Layer = index is >= 0 and <= 2 ? index : 3;
        Host.Invoke(symbol, "gotoAndStop", Layer switch { 0 => "_game", 1 => "_skin", 2 => "_codi", _ => "_empty" });
    }

    /// <summary>GetEquipSlotGroup: the equip slot of a packet slot (DAT_142d34e50 row n gives n + 1).</summary>
    public static int EquipSlotOf(int packetSlot) => packetSlot + 1;

    /// <summary>The group of an equip slot: -1 when the closet has none.</summary>
    public static int GroupOf(int equipSlot) => Array.IndexOf(Groups, equipSlot);

    bool TwoHanded(Item item) => WornEquipment.IsTwoHanded(item.Data, Model.Tables.ItemModels);
    static bool Suit(Item item) => item.Data.EquipSubtype == 0x16;

    /// <summary>PopulateItems: the tab's slots as items (the owned one by uid, else the saved id and rarity shown disabled),
    /// a two-handed right hand mirrored gray into the left hand and a suit into the pants.</summary>
    ClosetCell[] Populate(ClosetTab tab)
    {
        var r = new ClosetCell[Groups.Length];
        foreach (var s in tab.Slots)
        {
            if (s.ItemId == 0 || s.Uid == 0) continue;
            int equip = EquipSlotOf(s.Slot), g = GroupOf(equip);
            if (g < 0) continue;
            var own = FindOwnedItem(s.Uid);
            var item = own ?? Item.Create(Model.Tables.Items, s.ItemId, s.Rarity);
            if (item?.Data == null) continue;
            r[g] = new ClosetCell(item, own != null, false);
            int mirror = equip == RightHand && TwoHanded(item) ? LeftHand : equip == Clothes && Suit(item) ? Pants : -1;
            if (mirror >= 0 && GroupOf(mirror) is var mg and >= 0 && r[mg].Item == null) r[mg] = new ClosetCell(item, own != null, true);
        }
        return r;
    }

    /// <summary>BuildSlots' object of a group: the item slot data with flags 0x44d (disable when not owned, grayColor when mirrored),
    /// or just the slot type name for an empty group.</summary>
    object SlotObject(int group, ClosetCell cell)
    {
        var o = new List<(string, object)>();
        if (cell.Item != null && ItemSlot.Build(o, cell.Item, true, 0x44d, Model, Model.ItemSlotSources))
        {
            if (!cell.Owned) o.Add(("disable", 1));
            if (cell.Gray) o.Add(("grayColor", 1));
        }
        o.Add(("strSlotType", ItemModelTable.SlotName(Groups[group])));
        o.Add(("slotIndex", group));
        return Host.Obj(o.ToArray());
    }

    /// <summary>The movie's getTooltip("slot", index): an item's tooltip (flags 0x200 owned, 0x800 and the remove hint when not owned).</summary>
    public override IDictionary<string, object> GetTooltip(object[] args)
    {
        if (args is not { Length: >= 2 } || !string.Equals(Convert.ToString(args[0]), "slot", StringComparison.OrdinalIgnoreCase)) return null;
        int g = Rt.ToInt32(args[1]);
        if ((uint)g >= (uint)cells.Length || cells[g].Item == null) return null;
        var cell = cells[g];
        var tip = new ItemTooltip(Model, cell.Owned ? 0x200 : 0x800);
        if (!tip.Fill(cell.Item)) return null;
        if (!cell.Owned) tip.Data["textBgArr"] = new List<object> { Str("s_closet_tooltip_msg_for_remove") };
        return tip.Data;
    }

    // ---- item events ----

    /// <summary>InvalidateItem: an item event of a uid in the open tab marks its slot (and a mirrored one) for the next refresh.</summary>
    public void InvalidateItem(long uid)
    {
        var tab = TabAt(Selected);
        if (tab == null) return;
        foreach (var s in tab.Slots)
        {
            if (s.Uid != uid) continue;
            int equip = EquipSlotOf(s.Slot), g = GroupOf(equip);
            if (g >= 0) changed.Add(g);
            int mirror = equip == RightHand ? LeftHand : equip == Clothes ? Pants : -1;
            if (mirror >= 0 && GroupOf(mirror) is var mg and >= 0) changed.Add(mg);
        }
    }

    /// <summary>vfunc_72: every 500 ms the changed slots are recomputed and pushed with updateSlotItems.</summary>
    public void Process(long ms)
    {
        if (changed.Count == 0 || Host?.Entity == null || IsClosed || ms - lastFlushMsec < RefreshMsec) return;
        lastFlushMsec = ms;
        var tab = TabAt(Selected);
        if (tab == null) { changed.Clear(); return; }
        cells = Populate(tab);
        var list = new List<object>();
        foreach (int g in changed.OrderBy(x => x)) list.Add(SlotObject(g, cells[g]));
        changed.Clear();
        Host.Invoke("updateSlotItems", list);
    }

    // ---- buttons ----

    public void OnSave()
    {
        var tab = TabAt(Selected);
        if (tab == null || !tab.HasInfo || Layer >= 3) return;
        if (WornCount(Layer) == 0)
        {
            ShowBox(MessageBoxQueue.Create(0, Fmt("s_closet_msg_empty_items_when_click_save", LayerName(Layer)), null, ""));
            return;
        }
        if (tab.ItemsEmpty) { SendSave(tab.Index); return; }
        var box = MessageBoxQueue.Create(1, Fmt("s_closet_ask_save_tab_not_empty", tab.Index + 1, LayerName(Layer)), null, "");
        box.Append(tab.Index);
        box.Append(Layer);
        box.Callback = OnSaveConfirmed;
        ShowBox(box);
    }

    /// <summary>UIClosetDialog::OnSaveConfirmed (@0x140bdfdd0, uiclosetdialog.cpp:1244-1258): not on button 1; else the tab of
    /// arg 0, when it has info, is saved with the layer of arg 1 (the layer the box was asked for, not the one shown now).</summary>
    public bool OnSaveConfirmed(int button, MessageBoxData b)
    {
        if (button == 1) return true;
        int index = b.ArgInt(0, -1), layer = b.ArgInt(1, 0);
        if (index < 0) return true;
        if (TabAt(index) is { HasInfo: true } t) SendSave(t.Index, layer);
        return true;
    }

    void SendSave(int index) => SendSave(index, Layer);
    void SendSave(int index, int layer) => Send(WardrobeRequest.SaveTab(index, layer));

    /// <summary>UIClosetDialog::OnClear (@0x140bde400, uiclosetdialog.cpp:1024-1039): with the movie up (m_30), the question for the
    /// selected tab, any tab (the info is checked when it is answered); the text is the key's, unformatted (:1032).</summary>
    public void OnClear()
    {
        if (Host?.Entity == null) return;
        int index = Selected;
        if (index < 0) return;
        var box = MessageBoxQueue.Create(1, Str("s_closet_ask_clear_tab_not_empty"), null, "");
        box.Append(index);
        box.Callback = OnClearConfirmed;
        ShowBox(box);
    }

    /// <summary>UIClosetDialog::OnClearConfirmed (@0x140be00d0, uiclosetdialog.cpp:1290-1305): nothing once the movie is down (m_30,
    /// :1292) or on button 1; else the tab of arg 0 is cleared when the server described it (CTab::IsEmpty false), saved items or not.</summary>
    public bool OnClearConfirmed(int button, MessageBoxData b)
    {
        if (Host?.Entity == null) return true;
        if (button == 1) return true;
        int index = b.ArgInt(0, -1);
        if (index < 0) return true;
        if (TabAt(index) is { HasInfo: true } t) Send(WardrobeRequest.ClearTab(t.Index));
        return true;
    }

    public void OnPutOn()
    {
        var tab = TabAt(Selected);
        if (tab == null || !tab.HasInfo) return;
        if (tab.ItemsEmpty)
        {
            ShowBox(MessageBoxQueue.Create(0, Str("s_closet_msg_empty_items_when_click_puton"), null, ""));
            return;
        }
        Apply(tab);
    }

    void Apply(ClosetTab tab)
    {
        if (InBattle()) { Notice(Str("s_closet_msg_cant_use_when_battle_state")); return; }
        Send(WardrobeRequest.ApplyTab(tab.Index, tab.Layer));
    }

    /// <summary>RequestById: the tab bound to a shortcut key id is put on.</summary>
    public bool RequestById(int keyId)
    {
        var tab = tabs.FirstOrDefault(t => t is { HasInfo: true, ItemsEmpty: false } && t.KeyId == keyId);
        if (tab == null) return false;
        Apply(tab);
        return true;
    }

    /// <summary>OnTabAdd: a name box (default the closet's default name of the new index) for the first free tab.</summary>
    public void OnTabAdd()
    {
        int index = EmptyTabIndex();
        if (index < 0 || index >= MaxTabs) return;
        var box = MessageBoxQueue.Create(10, Str("s_closet_ask_add_tab"), null, "");
        box.Append(index);
        box.SetInput(2, Fmt("s_closet_default_tab_name", index + 1), MaxNameLength, 0, 0);
        box.Callback = (button, b) =>
        {
            if (button != 0) return true;
            string name = (b.ClickedTag ?? "").Trim(',');
            if (name.Length == 0) return false;
            int i = b.ArgInt(0, -1);
            if (i < 0 || i >= MaxTabs || TabAt(i) is { HasInfo: true }) return true;
            var t = new ClosetTab { Index = i, Name = name, HasInfo = true };
            PutTab(t);
            Send(WardrobeRequest.RenameTab(i, name));
            Host.Invoke("initData", Host.Obj(("dpTab", TabRows()), ("maxTabCount", MaxTabs)));
            Host.Invoke(tabBar, "set_selectedIndex", RowOf(i));
            SelectTab(RowOf(i));
            return true;
        };
        ShowBox(box);
    }

    /// <summary>OnTabMenu: the rename box of the selected tab.</summary>
    public void OnTabMenu()
    {
        var tab = TabAt(Selected);
        if (tab == null || !tab.HasInfo) return;
        var box = MessageBoxQueue.Create(10, Str("s_closet_ask_rename_tab"), null, "");
        box.Append(tab.Index);
        box.SetInput(2, tab.Name, MaxNameLength, 0, 0);
        box.Callback = (button, b) =>
        {
            if (button != 0) return true;
            string name = (b.ClickedTag ?? "").Trim(',');
            if (name.Length == 0) return false;
            if (TabAt(b.ArgInt(0, -1)) is not { HasInfo: true } t) return true;
            if (t.Name != name)
            {
                t.Name = name;
                Send(WardrobeRequest.RenameTab(t.Index, name));
                Host.Invoke("initData", Host.Obj(("dpTab", TabRows()), ("maxTabCount", MaxTabs)));
                Host.Set(tabBar, "selectedIndex", RowOf(t.Index));
            }
            return true;
        };
        ShowBox(box);
    }

    /// <summary>vfunc_26: the open state reset.</summary>
    public override void Close()
    {
        changed.Clear();
        Selected = -1;
        save = clear = putOn = inputKey = tabBar = tabAdd = equipLayer = symbol = null;
        base.Close();
    }
}

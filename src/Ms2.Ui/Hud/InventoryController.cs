using Ms2.Avm2;
using Ms2.Net.Packets;
using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>The owner of the inventory's bag slots (InvenSlot: AsDragSlot's TypeCast 0x6200023 casts a drag slot to it),
/// with the inventory's (g_143ab2a90, Unk_Inventory) lookup and equip request.</summary>
public interface IInvenSlotOwner : IDragSlotOwner
{
    /// <summary>InvenSlot::GetItemUid: the slot's item uid (m_nItemUid, 0 for an empty cell); null for a name that is not one
    /// of the bag's slots.</summary>
    long? InvenSlotUid(string name);
    /// <summary>Unk_Inventory::FindItemByUid: null when the inventory has no item of the uid.</summary>
    Item FindItem(long uid);
    /// <summary>Unk_Inventory::CanEquipItem(item, slot, layer) (inventory.cpp:1418), its boxes shown.</summary>
    bool CanEquipItem(Item item, int slot, int layer);
    /// <summary>Unk_Inventory::RequestEquipItem(item, slot, layer, 0) (inventory.cpp:1236) with its checks.</summary>
    void RequestEquipItem(Item item, int slot, int layer);
}

/// <summary>The owner of a worn lapenshard slot (LapenshardSlot): a quick slot it is dropped on takes its skill
/// (SkillSlot::vfunc_18, skillslot.cpp:612-640).</summary>
public interface ILapenshardSlotOwner : IDragSlotOwner
{
    /// <summary>The skill of the worn red lapenshard in the slot, in the equipped table; 0 for any other slot.</summary>
    int QuickSlotSkillOf(string name);
}

/// <summary>StoreSlot owner (StoreDialogController, invenslot.cpp:1170): withdraw/swapstoreout when dropped on a bag slot.</summary>
public interface IStoreSlotOwner : IDragSlotOwner
{
    EquipItem StoreSlotItem(string name);
    bool DropToInventory(string source, int targetInvenSlot, InventoryView bag, Action<Item> itemSound);
}

/// <summary>FittingDollSlot owner (invenslot.cpp:1233): destroys the fitting doll item when dropped on a bag slot.</summary>
public interface IFittingDollSlotOwner : IDragSlotOwner
{
    void FittingDollDroppedOnBag(string source);
}

/// <summary>TabContentsPetInfo::EquipSlot owner (invenslot.cpp:1271): unsummons the pet when dropped on its matching bag tab.</summary>
public interface IPetEquipSlotOwner : IDragSlotOwner
{
    (Item Pet, long PetUid)? PetEquipSlot(string source);
    void UnequipPetFromSlot(long petUid);
}

/// <summary>ItemScrollSlot owner (invenslot.cpp:1281): calls ItemScrollSlot::vfunc_17 (remove from scroll slot) when dropped on a bag slot.</summary>
public interface IItemScrollSlotOwner : IDragSlotOwner
{
    bool ScrollSlotDroppedOnBag(string source);
}

/// <summary>
/// UIInventoryDialog (client/ms2/uiinventorydialog.cpp; UI id 0x4e2d), the C++ side of the inventory movie uiinventorydialog,
/// over an <see cref="InventoryView"/> (the client's g_143ab2a90 as the dialog reads it). The movie draws the window, the tab
/// bar, the slot list (m_itemBagEx, a TileList of InventorySlot renderers bound by name) and the buttons; this sends it the
/// tabs, the slot names of the shown tab, the used/total label, the tabs' new marks, the button state and the mesos.
/// <para>A slot's contents are InvenSlot::vfunc_8 (invenslot.cpp:1592), ASSlot::FUN_1409c3860 over the item and its item
/// data; that path is not here yet, so every slot is pushed as an empty one (BindData::PushBinding's null).</para>
/// <para>Nothing here sends a packet: the sort, the slot expansion, the bank call and item use are raised as
/// <see cref="Button"/> / <see cref="ToggleDialog"/> for the host to leave unsent.</para>
/// </summary>
public sealed partial class InventoryController : UiController, IInventoryBinding, IInvenSlotOwner
{
    /// <summary>The dialog's UI id (eUIClassID 0x4e2d).</summary>
    public const int UiId = 0x4e2d;
    /// <summary>The movie of the bag, whose pictures and layout the native window takes too.</summary>
    public const string MovieName = "uiinventorydialog";
    public override string Movie => MovieName;
    /// <summary>UIInventoryDialog ctor: SetTweenEnabled(1) (uiinventorydialog.cpp:490). Inside another window there is no picture whose
    /// fading would end the close.</summary>
    protected override bool TweenEnabled => Native is not { Inside: true };
    protected override string EntityMethod => "changeMoney";
    public override string TypeName => "InventoryDialog";      // GetTypeName @0x141997190
    public override bool KeysWhileTextFocused => true;   // m_5c = 1 in the ctor (uiinventorydialog.cpp:489)

    /// <summary>m_188: the slot bag's name (GetTypeName); its slots are "InventoryDialog.&lt;i&gt;" (FUN_1422cc860 "%s.%d").</summary>
    public const string BagName = "InventoryDialog";

    /// <summary>The inventory the dialog shows.</summary>
    public InventoryView View;
    /// <summary>Model used by <see cref="Use"/> and box confirmations before the inventory movie has ever been opened.</summary>
    public UiModel BoundModel;
    new UiModel Model => Host != null && !IsClosed ? Host.Model : BoundModel;
    public new PlayerState Pc => Model?.Player;
    /// <summary>True while this dialog controller is open and still bound to <paramref name="view"/> and <paramref name="model"/>.</summary>
    public bool IsOpenFor(InventoryView view, UiModel model) =>
        !IsClosed && ReferenceEquals(View, view) && ReferenceEquals(BoundModel, model);
    /// <summary>FUN_140a66510 / FUN_140a66750: a tab's base slot count and its expand maximum (<see cref="BagSlots"/>).</summary>
    public Func<int, int> BaseSlots = _ => BagSlots.Default, MaxSlots = _ => BagSlots.Default;
    /// <summary>The local player's record (MyPC): its equipment answers the hover's compare and "equipped" line; null: no
    /// equipment is known (nothing is compared or marked equipped).</summary>
    public Func<PcInfo> Wearer;
    /// <summary>PCBase::IsDead of the local player (the live MyCharacter.Dead); unset: false.</summary>
    public Func<bool> LocalPlayerDead = () => false;
    /// <summary>CUIService m_n128 (FUN_141adcb40): a Shift key is held (DIK 0x2a / 0x36, uiscenegame.cpp:1128).</summary>
    public Func<bool> ShiftHeld = () => false;
    /// <summary>The local player state the tooltip's owned counts read (g_143ab2a90 and PC::CanUseItem); null counts none.</summary>
    public Func<Skills.SlotWorld> SlotWorld;
    /// <summary>300045, held at a put-on: a skin item goes on with layer 1 instead of 2 (<see cref="PutOnLayer"/>).</summary>
    public const int SkinPutOnAction = 0x4940d;
    /// <summary>CInputKeyHandler::IsActionKeyDown(action, 0, 0) (FUN_14025e7c0): the keys of the action are held. Actions read
    /// here: 0x49406 (MS2DragSlot::vfunc_19, the right-click preview) and 0x4940d (FUN_1414056b0, the skin tab put-on).</summary>
    public Func<int, bool> ActionKeyDown = _ => false;
    /// <summary>ItemPreviewMgr::IsHudOn (ms2dragslot.cpp:53): the HUD preview mode is active while action 0x49406 is held.</summary>
    public Func<bool> IsPreviewHudOn = () => true;
    /// <summary>ItemPreviewMgr::OpenPreview(item, 0) (MS2DragSlot::vfunc_16 @0x140a7bbd0, ms2dragslot.cpp:46-56).</summary>
    public Action<Item> PreviewItem;
    /// <summary>DAT_143af62d0, initData's second argument (the dev mode: the auto pick-up option button enabled).</summary>
    public bool DevMode;
    /// <summary>UIInventoryDialog::s_nAlignMode (uiinventorydialog.cpp:481), set by SetAlignMode (@0x141999d20, :1071-1074) from
    /// CGuideActionEquipWeaponTutorial's isUse while that guide action runs (guideaction.cpp:1078-1090); 0 = UIDialog's own place.</summary>
    public Func<int> AlignMode = static () => 0;

    /// <summary>The window that shows the bag in place of the movie (<see cref="BagUiMode.Native"/>); null = the movie.</summary>
    public IBagWindow Native { get; set; }

    public override AsObject FindEntity() => Native != null ? Native.Open(Host) : base.FindEntity();

    /// <summary>
    /// UIInventoryDialog::vfunc_43 (@0x1419974e0, uiinventorydialog.cpp:564-576): in the tutorial align mode the bag goes right of
    /// centre, ASDisplayObject::vfunc_2(4 = CENTERRIGHT, -200, 0), and loses its drag, FUN_141923710(0) = ASWindow::SetCanDrag(0)
    /// (uidialog.cpp:244-251, aswindow.cpp:37-41: Window.setCanDrag). Otherwise UIDialog's (<see cref="UiController.Layout"/>).
    /// </summary>
    public override void Layout(double stageW, double stageH)
    {
        if (AlignMode() == 0) { base.Layout(stageW, stageH); return; }
        AlignTo(4, -200, 0);
        if (Native != null) Native.SetCanDrag(false);
        else Host.Invoke("setCanDrag", false);
    }

    public override bool CoversStage => Native is { CoversStage: true };
    /// <summary>The bag is a part of another window (<see cref="IBagWindow.Inside"/>): that one is in front and takes the Escape key.</summary>
    protected override bool ListedLast => Native is { Inside: true };
    public override bool EscapeKey() => Native is not { Inside: true } && base.EscapeKey();

    protected override bool AlignEntity(double stageW, double stageH)
    {
        if (Native == null) return base.AlignEntity(stageW, stageH);
        if (CoversStage) { SetPositionInt(0, 0); return true; }
        var (w, h) = Native.CentredSize;
        Host.Set(Host.Entity, "x", (stageW - w) / 2);
        Host.Set(Host.Entity, "y", (stageH - h) / 2);
        return true;
    }

    /// <summary>CUIService::ToggleDialog(id) of a button: item break 0x4e8d, item lock 0x4f08, socket and gem 0x4f0a, enchant 0x4e91.</summary>
    public event Action<int> ToggleDialog;
    /// <summary>CUIService::OpenDialog of a UI id after the dialog's SetMode (the second argument), as onClickItemOption does
    /// with UIItemGetOptionDialog (uiinventorydialog.cpp:858-866).</summary>
    public event Action<int, int> OpenDialogMode;
    /// <summary>A button whose client path sends a request or opens a part not here (by its callback name): OnClickSort,
    /// onClickSlotExpand, onClickItemMerge, onClickItemRemakeOption, onClickItemEnchantTransform,
    /// onClickUnlimitedEnchant (as the movie spells it; compare without case), notifySlotUse (the double click, the preview and the
    /// right-click modes other than put-on).</summary>
    public event Action<string> Button;

    /// <summary>m_1f0 (BuildTabList @0x14199d1c0): the tab buttons in order, by name and tab.</summary>
    readonly List<(string Name, int Tab)> tabs = new();
    int slotCount;          // the slots of the bag built last (GetSlotCount of m_194 then)

    bool Feature(int id) => Model.IsFeatureEnabled(id);
    string Localize(string key) => Host.Player.Translate?.Invoke(key) ?? key;

    /// <summary>
    /// OnLoadComplete @0x141997dd0: UIDialog's, m_itemBagEx (a load error without it), UpdateButtonState, the search input's change
    /// handler, the tab bar (FUN_14199ca90), initData(GetTabButtonIndex(m_194), DAT_143af62d0), the new marks and the
    /// expand label pending, the mesos (vfunc_oa0_11 with DAT_143ab2898). Then UISwfEntityManager::vfunc_9 calls vfunc_46
    /// (uiswfentitymanager.cpp:554-561).
    /// </summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        // FUN_1409c34e0 asks the inventory dialog (0x4e2d) of every flag-0x8000 slot, in this movie and the others of the model
        if (Model != null) (Model.ItemSlotSources ??= new()).Sealed = Sealed;
        if (Native == null && SlotList() == null) { Host.RT.NoteMissing("inventory: m_itemBagEx"); return; }
        UpdateButtonState();
        BindSearchInput();
        BuildTabs();
        if (View != null)
        {
            View.TabButtons = TabButtons();
            View.Bind(this, View.Tab, DevMode);
        }
        SetMesos(Pc.Mesos);
        RefreshFeatureButtons();
    }

    /// <summary>vfunc_46 @0x1419994e0: the item break button's tooltip, the buttons hidden by their features (socket and gem
    /// 0x2e, merge 0x6f, open bank 0x75, enchant transform 0xa6, unlimited enchant 0x10d), then updateButtonPos.</summary>
    void RefreshFeatureButtons()
    {
        if (Native != null)
        {
            Native.SetBreakTooltip(GetItemBreakTooltip());
            foreach (var (feature, name) in FeatureButtons) if (!Feature(feature)) Native.HideButton(name);
            Native.LayoutButtons();
            return;
        }
        if (Host.Child("m_itemBreak") is { } brk) Host.SetTooltipText(brk, GetItemBreakTooltip());   // ASUIComponent::SetTooltipText
        foreach (var (feature, name) in FeatureButtons)
            if (!Feature(feature) && Host.Child(name) is { } b) Host.SetVisible(b, false);
        Host.Invoke("updateButtonPos");
    }

    static readonly (int Feature, string Name)[] FeatureButtons =
        { (0x2e, "m_itemSocketAndGem"), (0x6f, "m_itemMerge"), (0x75, "m_openBank"), (0xa6, "m_itemEnchantTransform"), (0x10d, "m_unlimitedEnchant") };

    /// <summary>vfunc_67 @0x141997330: SetNew(0) on every item of all 15 tabs (FUN_14199be00), the bag dropped, UIDialog's
    /// close, m_19c = 0.</summary>
    public override void Close()
    {
        if (View != null)
            for (int t = 0; t < ItemBook.Tabs; t++) View.ClearNewInTab(t);
        slotCount = 0;
        base.Close();
        View?.Unbind();
    }

    /// <summary>vfunc_15 @0x141997580: the pending new marks, expand label and tab rebuild (the view's flags).</summary>
    public void Process() => View?.Update();

    /// <summary>The status listener: Meso redraws m_meso (vfunc_oa0_11); Level (vfunc_oa0_9 @0x141997800,
    /// uiinventorydialog.cpp:626) and Job (vfunc_oa0_7 @0x141997880, :636) re-push every slot of the open bag
    /// (DragSlotBag::FUN_1422cca90, dragslotbag.cpp:51), so GetItemUsableState re-runs and the lock / disable marks follow
    /// the new level or job.</summary>
    public override void OnStatus(StatusEvent e)
    {
        if (e == StatusEvent.Meso) SetMesos(Pc.Mesos);
        else if (e is StatusEvent.Level or StatusEvent.Job) PushAllSlots();
    }

    /// <summary>InvenSlot's UIQuestEventListener slots 1, 2 and 5 (vfunc_o178_1/2/5 @0x141405e20-e80, invenslot.cpp:735-751) call
    /// FUN_14140c100 (:1785): IsItemUsedByQuest answers 0 or 1, never 2, so the slot is always refreshed (vfunc_10); the quest
    /// mark of the item follows the quest state.</summary>
    public void OnQuestChanged()
    {
        if (Host?.Entity == null || Model == null) return;
        for (int i = 0; i < slotCount; i++)
        {
            // the refresh only changes the quest mark of the slot, so a slot whose mark is as drawn is left alone
            int mark = ShownItemAt(i) is { } e && ToItem(e, Model.Tables.Items) is { } item ? ItemSlot.QuestMarkOf(item, Model, Model.ItemSlotSources) : NoMark;
            if (i >= questMarks.Length || questMarks[i] != mark) PushSlot(i);
        }
    }

    void SetQuestMark(int i, int mark)
    {
        if (i >= questMarks.Length)
        {
            int old = questMarks.Length;
            Array.Resize(ref questMarks, Math.Max(slotCount, i + 1));
            Array.Fill(questMarks, Unbuilt, old, questMarks.Length - old);
        }
        questMarks[i] = mark;
    }

    const int Unbuilt = int.MinValue;

    const int NoMark = -1;
    int[] questMarks = Array.Empty<int>();    // the quest mark each slot was built with (GetBinding), NoMark for an empty cell

    /// <summary>The slot drawn again from its binding (BindData::PushBinding), or by the native window.</summary>
    void PushSlot(int i)
    {
        if (Native != null) Native.SlotChanged(i);
        else Host.Push(SlotName(i));
    }

    void PushAllSlots()
    {
        if (Host?.Entity == null) return;
        for (int i = 0; i < slotCount; i++) PushSlot(i);
    }

    /// <summary>vfunc_oa0_11 @0x1419976e0: m_meso's text, the amount with separators (FUN_1409404f0).</summary>
    public void SetMesos(long mesos)
    {
        string text = NumberText.Group(mesos.ToString(System.Globalization.CultureInfo.InvariantCulture));
        if (Native != null) Native.SetMesos(text);
        else if (Host.Child("m_meso") is { } t) Host.Set(t, "text", text);
    }

    /// <summary>The GMS2 client's tab list (@0x140d87010) only, null on the KMS2 client: the current field's mapType is 15 or 16
    /// (CFieldData::m_nMapType +0x4c, the test @0x1402a00c0 on the field data the list reads first; the 82000000 survival fields).</summary>
    public Func<bool> Gms2SurvivalField;

    /// <summary>
    /// The GMS2 client's tab numbers. Its tab list (@0x140d87010) gives each button its own tabIndex, which OnTabChanged stores
    /// in m_194: equip 0 (@0x140d8713c), skin 1 (@0x140d8716c), summon 2 (@0x140d8719f), material 3 (@0x140d871d2), life 4
    /// (@0x140d87277), quest 5 (@0x140d872a6), gem 6 (@0x140d872ea), misc 7 (@0x140d8742e), mastery 9 (@0x140d87248), pet 10
    /// (@0x140d8732e), activeskill 11 (@0x140d873a1), coin 12 (@0x140d873d0), badge 13 (@0x140d873ff), survival 14
    /// (@0x140d8710c), lapenshard 15 (@0x140d87372), piece 16 (@0x140d87219) -- its wire numbers
    /// (<see cref="Gms2InventoryTab.ToWire"/>), where the KMS2 client's are its 0-14 categories. The view keeps the KMS2
    /// numbers on both clients; <see cref="SelectedTab"/> answers in the client's own.
    /// </summary>
    public bool Gms2TabIds;

    /// <summary>The extended server dialect (with <see cref="Gms2TabIds"/>): its client's tab list hook (@0x180016fd0 of its client
    /// DLL) adds "instrument" (wire 17) and "score" (wire 18) right after "life", or at the end without a life tab; the labels
    /// $s_inventory_tab_instrument and $s_inventory_tab_score come from that server's string data. Null or false: the stock list.</summary>
    public Func<bool> ExtendedTabs;

    /// <summary>The bag has the extended dialect's instrument and score tabs.</summary>
    bool HasExtendedTabs => Gms2TabIds && ExtendedTabs?.Invoke() == true;

    /// <summary>GetSelectedTab (uiinventorydialog.cpp:1094, m_194) in the client's own tab numbers, the ones the guide's
    /// inventoryTab condition compares its value with (CGuideConditionInventoryTab @0x1413a7a50, unit_1413a76f0.cpp:135-141):
    /// the view's tab on the KMS2 client, its GMS2 number with <see cref="Gms2TabIds"/>; -1 without a view.</summary>
    public int SelectedTab => View == null ? -1 : Gms2TabIds ? Gms2InventoryTab.ToWire(View.Tab) : View.Tab;

    /// <summary>
    /// BuildTabList @0x14199d1c0: the tabs in button order; piece with feature 0xed, gem 0x2e, pet 0x8c, lapenshard 0xd3. The
    /// GMS2 client's (@0x140d87010, its only caller the tab bar's build @0x140d868b0) is the same list by the same feature
    /// names (0x104, 0x3b, 0x9c, 0xe8 there) with survival in front: on a survival field (<see cref="Gms2SurvivalField"/>) the
    /// survival tab comes first and becomes the selected one (m_194 = 14); elsewhere a selected survival tab goes back to 0.
    /// Neither list has a button for the GMS2 pet equipment tab (wire 8, s_inventory_tab_petequip unused).
    /// </summary>
    void BuildTabList()
    {
        tabs.Clear();
        if (Gms2SurvivalField != null && View != null)
        {
            if (Gms2SurvivalField()) { tabs.Add(("survival", ItemBook.SurvivalTab)); View.SelectTab(ItemBook.SurvivalTab); }
            else if (View.Tab == ItemBook.SurvivalTab) View.SelectTab(0);
        }
        tabs.Add(("equip", 0)); tabs.Add(("skin", 1)); tabs.Add(("summon", 2)); tabs.Add(("material", 3));
        if (Feature(0xed)) tabs.Add(("piece", 14));
        tabs.Add(("mastery", 8)); tabs.Add(("life", 4));
        if (HasExtendedTabs) { tabs.Add(("instrument", ItemBook.InstrumentTab)); tabs.Add(("score", ItemBook.ScoreTab)); }
        tabs.Add(("quest", 5));
        if (Feature(0x2e)) tabs.Add(("gem", 6));
        if (Feature(0x8c)) tabs.Add(("pet", 9));
        if (Feature(0xd3)) tabs.Add(("lapenshard", 13));
        tabs.Add(("activeskill", 10)); tabs.Add(("coin", 11)); tabs.Add(("badge", 12)); tabs.Add(("misc", 7));
    }

    /// <summary>m_1a8: the button index of each tab, -1 for a tab without a button.</summary>
    int[] TabButtons()
    {
        var a = Enumerable.Repeat(-1, ItemBook.Tabs).ToArray();
        for (int i = 0; i < tabs.Count; i++) a[tabs[i].Tab] = i;
        return a;
    }

    public IReadOnlyList<(string Name, int Tab)> Tabs => tabs;

    const string PlainInstrumentLabel = "Instruments", PlainScoreLabel = "Music Scores";

    /// <summary>FUN_14199ca90: m_tab's dataProvider, per tab {label "$s_inventory_tab_&lt;name&gt;", tooltipData {className
    /// export_common_tooltip_tooltipText, id "$s_tooltip_inven_&lt;name&gt;", align topLeft}, tabIndex}, and its
    /// clikIndexChange handler (ASButtonBar::AddIndexChangeHandler) OnTabChanged.</summary>
    /// <summary>A tab's label: "$s_inventory_tab_&lt;name&gt;", which the movie translates. Only the extended dialect's server data has
    /// the instrument and score keys; on other data (<paramref name="translate"/> leaves the key as it is, or gives nothing) those two
    /// tabs take a plain label instead of showing the key.</summary>
    internal static string TabLabel(string name, Func<string, string> translate)
    {
        string key = "$s_inventory_tab_" + name;
        if (name is not ("instrument" or "score")) return key;
        string s = translate(key);
        return string.IsNullOrEmpty(s) || s == key || s == key[1..] ? (name == "instrument" ? PlainInstrumentLabel : PlainScoreLabel) : key;
    }

    void BuildTabs()
    {
        if (Native != null)
        {
            BuildTabList();
            var made = new BagTab[tabs.Count];
            for (int i = 0; i < made.Length; i++) made[i] = new BagTab(TabLabel(tabs[i].Name, Localize), "$s_tooltip_inven_" + tabs[i].Name, tabs[i].Tab);
            Native.SetTabs(made);
            return;
        }
        var bar = Host.Child("m_tab");
        if (bar == null) return;
        BuildTabList();
        var items = new List<object>();
        foreach (var (name, tab) in tabs)
            items.Add(Host.Obj(("label", TabLabel(name, Localize)),
                ("tooltipData", Host.Obj(("className", "export_common_tooltip_tooltipText"), ("id", "$s_tooltip_inven_" + name), ("align", "topLeft"))),
                ("tabIndex", tab)));
        Host.Set(bar, "dataProvider", DataProvider(items));
        Func<object[], object> onChange = a => { RT(() => OnTabChanged(a.Length > 0 ? a[0] : null)); return null; };
        Host.Invoke(bar, "addEventListener", "clikIndexChange", onChange, false, 0, false);
    }

    void RT(Action a) => Host.RT.Guard("inventory tab", a);

    /// <summary>The tab bar's index set to the tab of the id, as a click on it does (the bar's clikIndexChange runs OnTabChanged);
    /// false when the bag has no such tab or no bar.</summary>
    public bool ShowTab(int tab)
    {
        int index = -1;
        for (int i = 0; i < tabs.Count; i++) if (tabs[i].Tab == tab) { index = i; break; }
        if (index < 0) return false;
        if (Native != null) Native.SelectTab(index);
        else if (Host.Child("m_tab") is { } bar) Host.Set(bar, "selectedIndex", index);
        else return false;
        return View?.Tab == tab;
    }

    /// <summary>OnTabChanged @0x14199a4b0: a valid index with data sets m_194 to its tabIndex, m_19c = 7, UpdateButtonState.</summary>
    void OnTabChanged(object ev)
    {
        if (ev == null || Rt.ToNumber(Host.Get(ev, "index")) < 0) return;
        var data = Host.Get(ev, "data");
        if (Rt.IsNullish(data)) return;
        SelectTabData((int)Rt.ToNumber(Host.Get(data, "tabIndex")));
    }

    void SelectTabData(int tab)
    {
        View?.SelectTab(tab);
        UpdateButtonState();
    }

    /// <summary>OnTabChanged from the native window's tab bar: the button's index.</summary>
    public void SelectTabButton(int index) { if (index >= 0 && index < tabs.Count) SelectTabData(tabs[index].Tab); }

    /// <summary>The item lock dialog (0x4f08) / the item break dialog (0x4e8d) / the donation dialog (0x4e8e) is open
    /// (UIDialog::vfunc_55 == 0 of each in UpdateButtonState). Set by the host; closed when unset.</summary>
    public Func<bool> LockDialogOpen = () => false, BreakDialogOpen = () => false, DonationDialogOpen = () => false;
    /// <summary>m_1a4 (UpdateButtonState): 0 none, 1 break, 2 donation, 3 lock, 4 item extraction open, 5 pet extraction open
    /// (the last one found open wins, in that order).</summary>
    public int ButtonMode { get; private set; }

    /// <summary>CItemBreakManager::CanAddItem and CItemLockManager::CanAddItem for <see cref="Sealed"/> (modes 1-2 and 3); null refuses.</summary>
    public Func<Item, bool> BreakCanAdd, LockCanAdd;

    /// <summary>
    /// ASSlot::FUN_1409c34e0 @0x1409c34e0 (asitemslot.cpp:1188-1230), the slot's itemSeal (flag 0x8000): with the inventory
    /// (0x4e2d) open, GetMode (m_1a4, <see cref="ButtonMode"/>) 1 or 2 seals an item CItemBreakManager::CanAddItem refuses (not
    /// breakable, or already in the break bag), 3 one CItemLockManager::CanAddItem refuses, 4 one with GetExtractionCount &lt; 1, 5 one
    /// that is not a pet item or whose CPetData is missing or has enablePetExtraction off. Mode 0 and a closed inventory: none.
    /// </summary>
    public bool Sealed(Item item)
    {
        if (item?.Data == null || IsClosed) return false;
        switch (ButtonMode)
        {
            case 1: case 2: return BreakCanAdd?.Invoke(item) != true;
            case 3: return LockCanAdd?.Invoke(item) != true;
            case 4: return ItemExtractionScrollDialogController.Tries(item) < 1;
            case 5:
                if (!item.Data.IsPetItem) return true;
                return Model?.Tables.Pets.Find((uint)item.Data.PetId) is not { EnablePetExtraction: true };
            default: return false;
        }
    }

    /// <summary>
    /// UpdateButtonState @0x141999f60. bAutoPickup: level &gt;= 1 (the auto-loot button, m_itemOption). bOpenBank: PC bang or VIP
    /// (FUN_141658f30 || IsVip, uiinventorydialog.cpp:1146), the own player's states from <see cref="PlayerItemUse"/> (none: 0); the
    /// premium club packet pushes the buttons again (scenestategame.cpp:8439-8441). An open lock dialog turns bItemBreak off (m_1a4 3); an open break
    /// dialog (1) or donation dialog (2) turns bItemLock off; an open item extraction scroll dialog (0x4f49, 4) or pet extraction scroll dialog (0x4f4a, 5) turns both off
    /// (uiinventorydialog.cpp:1150-1151, 1170-1181; both read through <see cref="IsDialogOpen"/>). The client's early return when none of the lock, break and
    /// extraction dialogs exists (uiinventorydialog.cpp:1152) never fires: CUIService::CreateAllDialogs (uiservice.cpp:2321, :2481,
    /// :2563, :2620-2621) registers every one of them at start, so the state is always pushed. Answering that test from this HUD's
    /// lazily made lock/break controllers left the movie's own button defaults on a first open (auto-loot disabled). Public: the
    /// break and lock dialogs call it after their load and close (uiinventorydialog.cpp:2347, 2359).
    /// </summary>
    public void UpdateButtonState()
    {
        bool bank = PlayerItemUse?.Invoke() is { } use && (use.InPcBang || use.IsVip);
        int itemBreak = 1, itemLock = 1;
        ButtonMode = 0;
        if (LockDialogOpen()) { ButtonMode = 3; itemBreak = 0; }
        if (BreakDialogOpen()) { ButtonMode = 1; itemLock = 0; }
        if (DonationDialogOpen()) { ButtonMode = 2; itemLock = 0; }
        if (IsDialogOpen(ItemExtractionScrollDialogController.UiId)) { ButtonMode = 4; itemBreak = 0; itemLock = 0; }
        if (IsDialogOpen(PetExtractionScrollDialogController.UiId)) { ButtonMode = 5; itemBreak = 0; itemLock = 0; }
        if (Native != null)
        {
            Native.SetButtons(new InventoryButtonState(Pc.Level >= 1, true, itemBreak != 0, GetItemBreakTooltip(), itemLock != 0, true, true, true,
                GetExpandTooltip(), bank, GetOpenBankTooltip(bank)));
            return;
        }
        Host.Invoke("updateButtonState", Host.Obj(
            ("bAutoPickup", Pc.Level >= 1 ? 1 : 0),
            ("bItemEchant", true),
            ("bItemBreak", itemBreak),
            ("itemBreakToolTip", GetItemBreakTooltip()),
            ("bItemLock", itemLock),
            ("bRemakeOption", true),
            ("bUnlimitedEnchant", true),
            ("bGem", true),
            ("slotExpandToolTip", GetExpandTooltip()),
            ("bOpenBank", bank ? 1 : 0),
            ("openBankTooltip", GetOpenBankTooltip(bank))));
    }

    /// <summary>What the item lock and break dialogs do to the inventory after their load and unload (uiinventorydialog.cpp:2340-2362,
    /// uiitemlockdialog.cpp:160-185): nothing while it is closed, else UpdateButtonState, then FUN_141999e00.</summary>
    public void ItemDialogChanged()
    {
        if (IsClosed) return;
        UpdateButtonState();
        AddFlags();
    }

    /// <summary>FUN_141999e00 (@0x141999e00): m_19c = 7, the new marks, the expand label and the tab rebuild pending again.</summary>
    public void AddFlags() => View?.MarkAllPending();

    /// <summary>RefreshItemSlot @0x14199a3f0: not while closed; the shown tab's slot holding the item is pushed again
    /// (InventorySlotBag::RefreshSlotForItem); the slot that draws it (<see cref="ShownItemAt"/>, ours with a waiting move).</summary>
    public void RefreshItemSlot(long uid)
    {
        if (IsClosed || View == null || View.FindByUid(uid) == null) return;
        int n = View.Cells(View.Tab).Count;
        for (int i = 0; i < n; i++)
            if (ShownItemAt(i) is { } e && e.Uid == uid) { PushSlot(i); return; }
    }

    /// <summary>GetItemBreakTooltip @0x14199d9c0: with m_itemBreak enabled or level &gt;= 20 the break tooltip (+ the skin line
    /// with feature 0x3a, the socket line with 0x2e), else the disabled one.</summary>
    string GetItemBreakTooltip()
    {
        object b = Native == null ? Host.Child("m_itemBreak") : null;
        if (Native == null && b == null) return "";
        if ((Native?.BreakEnabled ?? Rt.ToBoolean(Host.Get(b, "enabled"))) || (ushort)Pc.Level >= 0x14)
        {
            string s = Localize("$s_inventory_item_break_tooltip");
            if (Feature(0x3a)) s += "\n" + Localize("$s_itembreak_tooltip_skin");
            if (Feature(0x2e)) s += "\n" + Localize("$s_itembreak_tooltip_socket");
            return s;
        }
        return Localize("$s_inventory_item_break_disable_tooltip");
    }

    /// <summary>GetExpandTooltip @0x14199ddd0: "$s_inventory_slotexpand_tooltip" with 6 and FUN_140a66510 + FUN_140a66750 of m_194.</summary>
    string GetExpandTooltip()
    {
        int tab = View?.Tab ?? 0;
        return Format(Localize("$s_inventory_slotexpand_tooltip"), 6, BaseSlots(tab) + MaxSlots(tab));
    }

    /// <summary>GetOpenBankTooltip @0x14199deb0: the open text, or the disabled one (+ the PC bang line with feature 0x3c, the
    /// VIP line with 0x4a).</summary>
    string GetOpenBankTooltip(bool bank)
    {
        if (Native == null && Host.Child("m_openBank") == null) return "";
        if (bank) return Localize("$s_inventory_open_bank_tooltip");
        string s = Localize("$s_inventory_open_bank_disable_tooltip");
        if (Feature(0x3c)) s += "\n" + Localize("$s_inventory_open_bank_tooltip_pcbang");
        if (Feature(0x4a)) s += "\n" + Localize("$s_inventory_open_bank_tooltip_vip");
        return s;
    }

    /// <summary>ASDataProvider (asdataprovider.cpp:18): a scaleform.clik.data.DataProvider with the values pushed.</summary>
    object DataProvider(IEnumerable<object> values)
    {
        var dp = Host.RT.Construct(Host.RT.GetClass("scaleform.clik.data.DataProvider"), Array.Empty<object>());
        foreach (var v in values) Host.Invoke(dp, "push", v);
        return dp;
    }

    /// <summary>StringFormat: "{n}" replaced by the n-th argument.</summary>
    static string Format(string f, params object[] args)
    {
        for (int i = 0; i < args.Length; i++) f = f.Replace("{" + i + "}", Convert.ToString(args[i], System.Globalization.CultureInfo.InvariantCulture));
        return f;
    }

    /// <summary>CContentShutdown::Get(0x39) == 1 (the item merge is shut down). Default: not shut down.</summary>
    public Func<bool> MergeShutdown = () => false;
    /// <summary>CGameEventValueManager::ShutdownFunctionItem()->IsShutdown(item id) (itemfunctiondispatch.cpp:500). Default: none.</summary>
    public Func<int, bool> FunctionShutdown = _ => false;
    /// <summary>FUN_140a661e0 of an item id: true (after its notice) when a Mushking Royale field closes the item's tab
    /// (<see cref="Ms2.Ui.Items.SurvivalItemRule"/>).</summary>
    public Func<int, bool> SurvivalRefused = _ => false;
    /// <summary>MyPC::vfunc_65 == 1 (the local player is in the state that refuses a forced talk).</summary>
    public Func<bool> TalkRefused = () => false;

    /// <summary>onClickItemMerge (uiinventorydialog.cpp:920-943): the shutdown notice 0x2f7, the battle-state notice, then
    /// raised: the HUD begins the merge smith's talk script without the npc (BeginTalkWithoutNpc, MergeSmithScriptID) and
    /// opens the option dialog through the talk route (FUN_141b1eb90("ItemMergeOptionDialog")).</summary>
    void OnClickItemMerge(string name)
    {
        if (MergeShutdown()) { NoticeText?.Invoke(Model.Tables.Common(0x2f7) ?? ""); return; }
        if (TalkRefused()) { NoticeText?.Invoke(Model.Tables.Common("s_error_talk_battle_state_force_talk") ?? ""); return; }
        Button?.Invoke(name);
    }

    /// <summary>MyPC::FUN_141528970 (@0x141528970, mypc.cpp:2699): in a forced battle talk the talk error notice; else raised:
    /// the HUD begins the talk script of NPC 0xa7dabc kind 0x1e without the npc (BeginTalkWithoutNpc; no window without it)
    /// and opens the window through the talk route (FUN_141b1eb90("ItemRemakeOptionDialog")).</summary>
    void OnClickItemRemakeOption(string name)
    {
        if (TalkRefused()) { NoticeText?.Invoke(Model.Tables.Common("s_error_talk_battle_state_force_talk") ?? ""); return; }
        Button?.Invoke(name);
    }

    /// <summary>
    /// vfunc_28 @0x141998680 after UIDialog's. The sort is the client's; the buttons that open a dialog toggle it; the rest
    /// send a request (the slot expansion's box and request, the bank call) or open a part not here, and are only raised.
    /// </summary>
    public override bool OnCallback(string name, object[] args)
    {
        switch (name.ToLowerInvariant())
        {
            case "onclickitembreak": ToggleDialog?.Invoke(0x4e8d); return true;
            case "onclickitemlock": ToggleDialog?.Invoke(0x4f08); return true;
            case "onclickitemsocketandgem": ToggleDialog?.Invoke(0x4f0a); return true;
            case "onclickitemenchant": ToggleDialog?.Invoke(0x4e91); return true;           // OnClickItemEnchant @0x14199aaa0
            case "onclicksort": OnClickSort(); return true;
            case "notifyslotuse": return SlotUse(args);
            case "notifyslotshiftclick": return SlotShiftClick(args);
            case "onclickitemmerge": OnClickItemMerge(name); return true;
            case "onclickitemoption": OpenDialogMode?.Invoke(ItemGetOptionDialogController.UiId, 1); return true;
            // :889: the enchant transform button refuses in the forced-talk battle state first (vfunc_65 == 1)
            case "onclickitemenchanttransform":
                if (TalkRefused()) { NoticeText?.Invoke(Model.Tables.Common("s_error_talk_battle_state_force_talk") ?? ""); return true; }
                Button?.Invoke(name); return true;
            case "onclickunlimitedenchant":
                Button?.Invoke(name); return true;
            // :952: with an argument (ASData::SetArgsIfAny) the search of its text (FUN_1422b8f40); answered 1 either way
            case "onitemsearch":
                if (args is { Length: > 0 }) Search(Rt.ToString(args[0]) ?? "");
                return true;
            case "onclickslotexpand": OnClickSlotExpand(args); return true;
            // these two fall through to "return 0" in the client (:945-951, :979-981)
            // :945: MyPC::FUN_141528970 (mypc.cpp:2699) begins the talk and opens the Change Attributes window, then the client falls through to 0
            case "onclickitemremakeoption": OnClickItemRemakeOption(name); return false;
            case "onclickopenbank": OnClickOpenBank(); return false;
            // the movie raises these too; UIInventoryDialog::vfunc_28 (@0x141998680, :832-981) has no branch for them and UIDialog's
            // does not either, so the client answers 0 and nothing happens: onClickMesoDrop (the meso drop button; the drop is the
            // slot drag's, notifySlotDragEnd) and OnSelected (a pick in the search input's candidate list; the search itself runs
            // from OnItemSearch, :952, and the candidates from OnSearchTextChanged, :1232).
            case "onclickmesodrop": case "onselected":
                return false;
        }
        return false;
    }

    /// <summary>
    /// A callback's int argument (NotifyDragSlot::SlotUse's button, notifydragslot.cpp:42). The client's Value::GetInt
    /// (gfx_value.h:237) returns the union's IValue without a type check, so only an int Value (VT_Int) has a defined
    /// result; another type reads other bits of the union (a double's low word, a string's pointer). Here a number is
    /// truncated to an int, and anything else (NaN or infinite) is 0. That last case is the port's own choice; there is
    /// no client value to match.
    /// </summary>
    internal static int ArgInt(object v)
    {
        double d = Rt.ToNumber(v);
        return double.IsNaN(d) || double.IsInfinity(d) ? 0 : (int)d;
    }

    /// <summary>Each bag slot's own AS object, the data its binding was made with (ASSlot's m_value18); null = not bound.</summary>
    object[] slotObjects = Array.Empty<object>();

    /// <summary>UIInventoryDialog::vfunc_26 (uiinventorydialog.cpp:748, run by UISwfEntity::Unload, uiswfentity.cpp:241) drops the
    /// dialog's per-movie values (m_210, m_1c8 and m_1e0 set to 0) after UIDialog's own; the slots' AS objects are the movie's
    /// and go with it here (the next load binds the new movie's slots again).</summary>
    protected internal override void OnUnload() => slotObjects = Array.Empty<object>();

    /// <summary>InvenSlot's bind (invenslot.cpp:1334): the slot keeps its AS object, which the cooldown events call.</summary>
    public override void OnBindData(string name, object data)
    {
        int i = SlotIndexOf(name);
        if (i < 0) return;
        if (slotObjects.Length < slotCount) Array.Resize(ref slotObjects, slotCount);
        slotObjects[i] = data;
    }

    /// <summary>
    /// InvenSlot::vfunc_23 @0x141409110 (invenslot.cpp:1664) with ASSlot::FUN_1409c2af0 (asitemslot.cpp:1032): a cooldown started
    /// on <paramref name="key"/> (<see cref="Skills.SkillCooltimes.Started"/>). Each bag slot whose item casts a skill that shows
    /// the cooldown on that key runs the slot's onCooldownStart(remain, total).
    /// </summary>
    public void OnCooldownStarted(ulong key)
    {
        int n = Native != null ? slotCount : slotObjects.Length;
        if (Model == null || n == 0) return;
        Skills.SlotWorld w = null;
        for (int i = 0; i < n; i++)
        {
            object o = Native == null ? slotObjects[i] : null;
            if ((Native == null && o == null) || ItemSkillId(i) is not uint id) continue;
            if (!Skills.SkillSlotState.NotifyCooldownStart(w ??= World(), id, key, out float remain, out float total)) continue;
            if (Native != null) Native.CooldownStart(i, remain, total);
            else Host?.Invoke(o, "onCooldownStart", (double)remain, (double)total);
        }
    }

    /// <summary>
    /// InvenSlot::vfunc_24 (invenslot.cpp:1672) with the ASSlot end handler: a cooldown ended on <paramref name="key"/>
    /// (<see cref="Skills.SkillCooltimes.Ended"/>). A bag slot whose item's skill has no time left runs the slot's onCooldownEnd.
    /// </summary>
    public void OnCooldownEnded(ulong key)
    {
        int n = Native != null ? slotCount : slotObjects.Length;
        if (Model == null || n == 0) return;
        Skills.SlotWorld w = null;
        for (int i = 0; i < n; i++)
        {
            object o = Native == null ? slotObjects[i] : null;
            if ((Native == null && o == null) || ItemSkillId(i) is not uint id) continue;
            if (!Skills.SkillSlotState.NotifyCooldownEnd(w ??= World(), id, key)) continue;
            if (Native != null) Native.CooldownEnd(i);
            else Host?.Invoke(o, "onCooldownEnd");
        }
    }

    /// <summary>The fed player state, else one with only the model's tables and level (no job system: no cooldown shows).</summary>
    Skills.SlotWorld World() => SlotWorld?.Invoke()
        ?? new Skills.SlotWorld { Tables = Model.Tables.Skills, ItemData = Model.Tables.Items.Get, ItemIcon = e => Item.GetIconPath(e, Model.Tables.Items.Get(e.Id), Model.Tables), Level = Model.Player.Level, HasPc = Model.HasLocalPlayer };

    /// <summary>The skill the item in bag cell <paramref name="i"/> of the shown tab casts; null = an empty cell or none.</summary>
    uint? ItemSkillId(int i)
    {
        if (ShownItemAt(i) is not { } e) return null;
        int id = Model.Tables.Items.Get(e.Id)?.SkillId ?? 0;
        return id <= 0 ? null : (uint)id;
    }

    /// <summary>The bag slot index of a slot name of the shown bag, -1 for another name.</summary>
    int SlotIndexOf(object name) =>
        name is string n && n.StartsWith(BagName + ".", StringComparison.Ordinal) && int.TryParse(n.AsSpan(BagName.Length + 1), out int i)
        && i >= 0 && i < slotCount ? i : -1;

    // ---- the bag's drag slots (InvenSlot), through NotifyDragSlot ----------------------------------------------------

    /// <summary>The slots of the shown bag are its drag slots.</summary>
    public bool IsDragSlot(string name) => SlotIndexOf(name) >= 0;

    /// <summary>DragSlot::vfunc_10: the slot pushed again.</summary>
    public void RefreshSlot(string name) { if (SlotIndexOf(name) is int i and >= 0) PushSlot(i); }

    BagMovePrediction moves;
    /// <summary>The bag moves sent and not yet answered, drawn over the shown tab's cells (ours, see the class).</summary>
    BagMovePrediction Moves => moves ??= new BagMovePrediction((tab, slot) =>
    {
        if (View != null && tab == View.Tab && slot < slotCount) PushSlot(slot);
    });
    /// <summary>The clock of the waiting moves' timeout, in ms.</summary>
    public Func<long> NowMs = () => Environment.TickCount64;
    /// <summary>The bag moves waiting for the server's answer.</summary>
    public int PredictedMoves => moves?.Pending ?? 0;

    /// <summary>The item cell <paramref name="i"/> of the shown tab draws: a waiting move's, else the view's (null: empty).
    /// Every read of a shown cell goes through here, so a slot, its hover, drag and menu agree with what it draws.</summary>
    EquipItem ShownItemAt(int i)
    {
        if (View == null) return null;
        if (moves is not { Pending: > 0 }) return View.ItemAt(View.Tab, i);
        long uid = moves.ShownUid(View, View.Tab, i);
        return uid == 0 ? null : View.FindByUid(uid);
    }

    /// <summary>The uid of the item cell <paramref name="i"/> of the shown tab draws, 0 when it is empty.</summary>
    public long ShownUidAt(int i) => ShownItemAt(i)?.Uid ?? 0;

    /// <summary>The moves sent <see cref="BagMovePrediction.TimeoutMs"/> ago without an answer are dropped; their cells
    /// show the bag again.</summary>
    public void ExpireMoves() { if (moves is { Pending: > 0 }) moves.Expire(NowMs()); }

    /// <summary>A field move: the waiting moves are dropped and their cells show the bag; a later answer still rebuilds the
    /// tab.</summary>
    public void DropMoves() => moves?.Clear(true);

    /// <summary>InvenSlot::vfunc_20 (invenslot.cpp:1299): UIDialogEventDispatcher::vfunc_3 when an inventory slot begins dragging.</summary>
    public event Action<Item> ItemDragStarted;
    /// <summary>InvenSlot::vfunc_21 (invenslot.cpp:1316): UIDialogEventDispatcher::vfunc_4 when an inventory slot finishes dragging.</summary>
    public event Action ItemDragEnded;
    /// <summary>InvenSlot::vfunc_14 case 4 (invenslot.cpp:953-959): right-clicking an equip item while FittingDollDialog leads.</summary>
    public Action<Item> FittingDollEquip;

    /// <summary>FUN_14140d350 (invenslot.cpp:1938-1950): the fitting doll takes the item (an equipment item whose skin kind and
    /// gender fit the doll). Unset: no.</summary>
    public Func<Item, bool> FittingDollCanEquip = _ => false;

    /// <summary>
    /// InvenSlot::vfunc_20 (invenslot.cpp:1299) for a slot with an item: its material sound, the item's new flag cleared (SetNew(0)) and
    /// UIDialogEventDispatcher::vfunc_3 broadcast to listening dialogs (e.g. UIFittingDollDialog::vfunc_dl_3).
    /// </summary>
    public void SlotDragStarted(string name)
    {
        dragUid = 0;
        if (SlotIndexOf(name) is int i and >= 0 && ShownItemAt(i) is { } e)
        {
            dragUid = e.Uid;
            if (FindItem(e.Uid) is { } picked) ItemSound?.Invoke(picked);
            View.ClearNew(e.Uid);
            if (ItemDragStarted != null && Model != null && ToItem(e, Model.Tables.Items) is { } dragged)
                ItemDragStarted(dragged);
        }
    }

    /// <summary>The item the drag took up: a move shown before its answer (<see cref="BagMovePrediction"/>) has emptied the
    /// slot by the drag's end, where the client's slot still holds it.</summary>
    long dragUid;

    /// <summary>InvenSlot::vfunc_21 (invenslot.cpp:1316): the material sound while the bag still has the item, then
    /// UIDialogEventDispatcher::vfunc_4 broadcast, as every bag drag's end.</summary>
    public void SlotDragDone(string name)
    {
        if (dragUid != 0 && FindItem(dragUid) is { } item) ItemSound?.Invoke(item);
        dragUid = 0;
        ItemDragEnded?.Invoke();
    }

    /// <summary>
    /// InvenSlot::vfunc_18 (invenslot.cpp:1141), something dropped on a slot of this bag. A slot of this bag: the move
    /// request (mode 3: the source slot's item uid, 0 for an empty cell as m_nItemUid, and this slot's index), then the
    /// source's vfunc_10 (pushed again: nothing moves until the server's item packets do; ours shows a move to an empty cell
    /// or a swap with another item id at once, <see cref="BagMovePrediction"/>). The character window's equip
    /// slot (EquipSlot, FUN_14120d560): <see cref="WornDroppedOnBag"/>. A trade slot: <see cref="ITradeSlotOwner"/>; a gem slot
    /// (with this slot's item): <see cref="IGemSlotOwner"/>; the lock and dismantle slots and a pet bag slot
    /// (<see cref="IPetSlotOwner"/>, :1261): their owners' hooks. The store, fitting doll, item break, pet equip and item scroll
    /// slot branches (:1171-1286) are the owners' hooks too. Any other source ends in the source slot's vfunc_10 (:1288): pushed
    /// again. A bag move plays the item's sound (PlayItemSoundByUid, :1150).
    /// </summary>
    public void SlotDroppedOn(string name, string source, IDragSlotOwner sourceOwner)
    {
        int to = SlotIndexOf(name);
        if (to < 0) return;
        if (sourceOwner == this && SlotIndexOf(source) is int from and >= 0)
        {
            long uid = ShownItemAt(from)?.Uid ?? 0;
            // Ours: a move to an empty cell or a swap with another item id shows at its send (BagMovePrediction); the client
            // pushes the source back and waits for the server's Move.
            bool shown = uid != 0 && View?.RequestMove != null && Moves.Predict(View, View.Tab, from, to, NowMs());
            View?.RequestMove?.Invoke(uid, (short)to);
            if (FindItem(uid) is { } moved) ItemSound?.Invoke(moved);      // PlayItemSoundByUid, :1150
            RefreshSlot(source);
            if (shown) PushSlot(to);
        }
        else if (sourceOwner is IEquipSlotOwner equips && equips.IsEquipSlot(source))
        {
            if (equips.WornSlot(source) is { } worn) WornDroppedOnBag(worn.Item, worn.Slot, worn.Kind, to, equips);
        }
        else if (sourceOwner is IStoreSlotOwner store && store.IsDragSlot(source))
        {
            store.DropToInventory(source, to, View, item => ItemSound?.Invoke(item));
        }
        else if (sourceOwner is ITradeSlotOwner trade && trade.TradeSlotDroppedOnBag(source)) { }
        else if (sourceOwner is IGemSlotOwner gems && gems.GemSlotDroppedOnBag(source, ShownItemAt(to) is { } g && Model != null ? ToItem(g, Model.Tables.Items) : null)) { }
        else if (sourceOwner is IFittingDollSlotOwner doll && doll.IsDragSlot(source))
        {
            doll.FittingDollDroppedOnBag(source);
            sourceOwner.RefreshSlot(source);
        }
        else if (sourceOwner is IItemLockSlotOwner lk && lk.LockSlotUid(source) is long old and not 0 && LockSlotDropped != null)
        {
            Item mine = ShownItemAt(to) is { } e && Model != null ? ToItem(e, Model.Tables.Items) : null;
            LockSlotDropped(old, mine);
            sourceOwner.RefreshSlot(source);
        }
        else if (sourceOwner is IPetSlotOwner pets && pets.PetSlotUid(source) is long petUid)
        {
            PetSlotDropped?.Invoke(petUid, to);
            sourceOwner.RefreshSlot(source);
        }
        else if (sourceOwner is IPetEquipSlotOwner petEq && petEq.PetEquipSlot(source) is var (petItem, eqPetUid))
        {
            // invenslot.cpp:1271-1279: only unsummon when inventory's selected tab matches the pet item's tab
            if (View != null && View.Tab == View.TabOfItem(petItem.ItemId))
                petEq.UnequipPetFromSlot(eqPetUid);
            else
                sourceOwner.RefreshSlot(source);
        }
        else if (sourceOwner is IItemBreakSlotOwner bk && bk.BreakSlotUid(source) is long oldB and not 0 && BreakSlotDropped != null)
        {
            Item mine = ShownItemAt(to) is { } e && Model != null ? ToItem(e, Model.Tables.Items) : null;
            BreakSlotDropped(oldB, mine);
            sourceOwner.RefreshSlot(source);
        }
        else if (sourceOwner is IItemScrollSlotOwner scroll && scroll.ScrollSlotDroppedOnBag(source)) { }
        else sourceOwner?.RefreshSlot(source);                              // :1288: the source slot's vfunc_10, pushed again
    }

    /// <summary>
    /// NotifyDragSlot::SlotDragEnd (notifydragslot.cpp:113-118) for a drag that ended on no drag slot: GFxManager::FUN_1422aeed0(2),
    /// the UI movie's cursor hit flag (CUIService::FUN_141aec760 sets it from the UI movie's hit test every 50 ms,
    /// uiservice.cpp:2896-2910), picks vfunc_12 (over the UI: the slot pushed again) or vfunc_17 (over the world: the item
    /// leaves the bag, <see cref="DragOut"/>).
    /// </summary>
    public void SlotDropUnresolved(string name)
    {
        if (CursorOverUi()) { RefreshSlot(name); return; }
        DragOut(name);
    }

    // ---- an item dragged off the bag (InvenSlot::vfunc_17 @0x141407ab0, vfunc_26 @0x1414092c0, invenslot.cpp:1109, :1379) ----

    /// <summary>The drop and destroy boxes' tags (s_strDrop "drop", s_strDestroyItem "destroy_item", uimessagebox.cpp:57-58),
    /// answered by UIMessageBox::HandleDropButton / HandleDestroyItemButton.</summary>
    public const string DropBox = "drop", DestroyBox = "destroy_item";
    /// <summary>The pet dialog (0x4f38) and the VIP dialog vfunc_26 opens for a VIP item (0x4f1b).</summary>
    public const int PetDialogId = 0x4f38, MyInfoDialogId = 0x2711, VipDialogId = 0x4f1b;
    /// <summary>FUN_141275260(0x88a, 1, 1): common 2186 (commonstringtable.cpp:3799), the guide's item drop limit.</summary>
    public const string ItemDropLimitNotice = "s_tutorial_itemdrop_limit";
    /// <summary>PCBase::FUN_141656a80: the local player's character id (GetBindingOwnerName gives its own name for its binding).</summary>
    public Func<long> CharacterId = () => 0;

    /// <summary>GFxManager::FUN_1422aeed0(2): the cursor is over the UI, as last sampled. True by default: a drag off a slot
    /// returns the item.</summary>
    public Func<bool> CursorOverUi = () => true;
    /// <summary>MyPC::FUN_141676a10()->GetMaidUid() (pcbase.cpp:3254-3258): the item uid of the player's summoned pet, 0 with none.</summary>
    public Func<long> RideMaidUid = () => 0;
    /// <summary>MyPC::FUN_141676b00(uid): the item is summoned (the summoned pet's item).</summary>
    public Func<long, bool> IsSummoned = _ => false;
    /// <summary>CUIService::IsDialogOpen(id).</summary>
    public Func<int, bool> IsDialogOpen = _ => false;
    /// <summary>CUIService::OpenDialog(id).</summary>
    public Action<int> OpenDialog;
    /// <summary>GetGFxManager()->GetMouseCursor(6)->ChangeType(type): the shop's sell cursor on a sellable item's tooltip
    /// (InvenSlot::vfunc_0, invenslot.cpp:1516-1522) and the hand after a sell (vfunc_14 case 2, :919-925).</summary>
    public Action<int> SetCursor;
    /// <summary>Unk_MouseCursorType 8 (DelegateMouseCursor.CURSOR_SELL) and 0 (CURSOR_HAND).</summary>
    public const int SellCursor = 8, HandCursor = 0;
    /// <summary>CPhysXHelper::CastRay from the player straight down (groups 0x389): a floor under the player. True by default.</summary>
    public Func<bool> FloorBelow = () => true;
    /// <summary>Unk_Inventory::GetItemUseError (inventory.cpp:1578) for the local player; 0 by default.</summary>
    public Func<Item, int> ItemUseError = _ => 0;

    /// <summary>The quests that use the item (CQuestManager::GetQuestItemLinks, <see cref="UiModel.QuestItemLinks"/>).</summary>
    IReadOnlyList<QuestItemLink> QuestLinks(Item item) => Model?.QuestItemLinks?.Invoke(item) ?? Array.Empty<QuestItemLink>();

    /// <summary>FUN_14140c2b0 (invenslot.cpp:1819): the names of the quests that use the item, one per line
    /// (GetQuestNameWithLevel with s_msg_tooltip_quest_name).</summary>
    string QuestNames(Item item)
    {
        var links = QuestLinks(item);
        if (links.Count == 0) return "";
        var t = new ItemTooltip(Model, 0);
        return string.Join("\n", links.Select(l => t.QuestNameWithLevel(l.QuestId, "s_msg_tooltip_quest_name")));
    }

    /// <summary>
    /// InvenSlot::vfunc_17: the slot's item through vfunc_26; the slot is pushed again (vfunc_12) whatever the result, and
    /// result 1 drops the item (FUN_14140c4d0) unless action 0x14 is blocked (CBlockManager::FindBlockedAction, then
    /// ShowBlockNotice: invenslot.cpp:1122).
    /// </summary>
    /// <param name="ask">Asks before an item that the client drops without a question; null: as the client does.</param>
    public void DragOut(string name, Action<Item> ask = null)
    {
        Item item = FindSlotItem(name);
        int result = CanDragOut(item);
        RefreshSlot(name);
        if (result != 1) return;
        if (Model.Blocks?.Blocked(DropAction) == true) return;
        if (ask != null && item.Count <= 1 && QuestLinks(item).Count == 0) { ask(item); return; }
        DropItem(item.Uid, (int)item.Count, (int)item.Data.SlotMax);
    }

    /// <summary>The blocked action of dropping an item on the ground (invenslot.cpp:1122).</summary>
    public const int DropAction = 0x14;

    /// <summary>
    /// InvenSlot::vfunc_26, in the client's order: no item or data, 0. The guide restriction 6 (item drop): notice 0x88a. A dead
    /// player: box 0x42. The ride's maid or a summoned item: box 0x71. CItemLockManager::CanUseItem refuses (its box). A
    /// socketed gem (CItemSocket::FUN_140622750): box s_itembreak_usedgemstone_item. A pet item, or a PetEXP item, while the
    /// pet dialog is open: box s_err_cannot_destroy_petsystem_opendialog. The score being played: box
    /// s_play_instrument_cant_destroy_score. An item that cannot go on the ground (CanDestroyItem) shows the destroy box
    /// (<see cref="ShowDestroyBox"/>) and gives 0 when it has a reason. No floor under the player: 0. Else 1.
    /// The GMS2 client (@0x140abacc0) asks before all of them whether the item's file forbids the drop: box s_item_err_drop, and
    /// a survival mode item that cannot go on the ground is refused without the destroy box. For a pet experience item it asks whether the
    /// taming gauge (0x4f3b) is up, not the pet dialog: a slip the KMS client no longer has, so the pet dialog is asked on both.
    /// </summary>
    public int CanDragOut(Item item)
    {
        if (item?.Data == null || Model == null) return 0;
        if (item.Data.Gms2 is { DisableDrop: true }) { ShowCommonBox("s_item_err_drop"); return 0; }
        if (Guide.GuideManager.Current?.IsRestricted(Guide.GuideLimit.ItemDrop) == true)
        {
            SystemNotice?.Invoke(ItemDropLimitNotice);
            return 0;
        }
        if (LocalPlayerDead()) { ShowBox(MessageBoxQueue.Create(0, Model.Tables.Common(0x42), null, "")); return 0; }
        long ride = RideMaidUid();
        if ((ride != 0 && ride == item.Uid) || IsSummoned(item.Uid)) { ShowBox(MessageBoxQueue.Create(0, Model.Tables.Common(0x71), null, "")); return 0; }
        if (!LockAllows(item)) return 0;
        if (!ItemTradeRules.NoSetGem(item.Record?.Socket, GemData)) { ShowCommonBox("s_itembreak_usedgemstone_item"); return 0; }
        if ((item.Data.IsPetItem || item.Data.IsPetExp) && IsDialogOpen(PetDialogId))
        {
            ShowCommonBox("s_err_cannot_destroy_petsystem_opendialog");
            return 0;
        }
        if (item.Data.IsScoreItem && PlayingScoreUid() == item.Uid) { ShowCommonBox("s_play_instrument_cant_destory_score"); return 0; }
        if (!ItemTradeRules.CanDrop(item, GemData, Now) && (item.Data is { Gms2: not null, Survival: not 0 } || ShowDestroyBox(item))) return 0;
        return FloorBelow() ? 1 : 0;
    }

    /// <summary>CItemTransfer::GetBindingOwnerName (itemsocketsystemutil.cpp:2865): the local player's name when the binding is
    /// its own character id, else the binding's name.</summary>
    string BindingOwnerName(ItemTransfer t) => Model.HasLocalPlayer && CharacterId() == t.BindingId ? Pc.Name : t.BindingName;

    /// <summary>CItemLockManager::CanUseItem (unit_1406125d0_itemlockmanager.cpp:230): a locked item or gem shows the box 0x22
    /// (for a gem with confirmMsg = "$s_itemlock_msgbox_lock_gemstone_notice") and refuses.</summary>
    bool LockAllows(Item item)
    {
        if (ItemTradeRules.NotLocked(item, Now, out int lockReason)) return true;
        var box = MessageBoxQueue.Create(0x22, "", null, "");
        if (lockReason == 2) box.Values["confirmMsg"] = "$s_itemlock_msgbox_lock_gemstone_notice";
        ShowBox(box);
        return false;
    }

    /// <summary>
    /// vfunc_26's CanDestroyItem branch (invenslot.cpp:1433-1488): the reason, in order: a quest uses the item
    /// (s_item_err_questitem_destroy with the quest names); a bound item (common 0xd9 with the binding's owner name,
    /// CItemTransfer::GetBindingOwnerName); a bound gem (FindFirstBoundGem) with a bind name
    /// (s_item_err_cannot_drop_if_binding_in_socket; a bound gem without a name gives no reason); a VIP item (GetItemUseError
    /// 7: s_item_err_cannot_vip_drop, and the VIP dialog opens); else common 0xd8 with the item's name. With a reason, the box
    /// (type 0x11, tag "destroy_item", the item uid, Enter does not answer, the item entry with its count, buttons 0x475 /
    /// 0x476) shows the high option text (FUN_1409e4950) on a line before it, and true; without one, false.
    /// </summary>
    bool ShowDestroyBox(Item item)
    {
        string error = "";
        var t = Model.Tables;
        if (QuestLinks(item).Count != 0)
            error = Ms2.Quest.ClientFormat.Format(t.Common("s_item_err_questitem_destroy") ?? "", QuestNames(item));
        else if (item.Record?.Transfer is { HasBinding: true } tr)
            error = Ms2.Quest.ClientFormat.Format(t.Common(0xd9), Model.ShownName(BindingOwnerName(tr)));
        else if (item.Record?.Socket?.Gems.FirstOrDefault(g => g != null && ItemTradeRules.GemBound(g)) is { } gem)
        {
            if (!string.IsNullOrEmpty(gem.BindName))
                error = Ms2.Quest.ClientFormat.Format(t.Common("s_item_err_cannot_drop_if_binding_in_socket") ?? "", Model.ShownName(gem.BindName));
        }
        else if (ItemUseError(item) == 7)
        {
            error = t.Common("s_item_err_cannot_vip_drop") ?? "";
            OpenDialog?.Invoke(VipDialogId);
        }
        else error = Ms2.Quest.ClientFormat.Format(t.Common(0xd8), t.ItemName(item.ItemId));
        if (error.Length == 0) return false;
        string prefix = ItemBreakManager.HighSaOptionText(item, Model);     // FUN_1409e4950 (invenslot.cpp:1474)
        string text = string.IsNullOrEmpty(prefix) ? error : prefix + "\n" + error;
        var box = MessageBoxQueue.Create(0x11, text, null, DestroyBox);
        box.ItemUid = item.Uid;
        box.EnterAllowed = false;
        box.SetItemEntry(item, new ItemTooltip(Model, 0).Name(item), 1, (int)item.Count, -1, -1, 1, t.Items.TextColor);
        box.SetButtonLabelIds(0x475, 0x476, 0);
        ShowBox(box);
        return true;
    }

    /// <summary>
    /// FUN_14140c4d0 (invenslot.cpp:1840): one item no quest uses goes at once (SendRequestItemInventoryMode4(uid, count)); else
    /// a box asks, tag "drop": a stack, type 0xd with s_msg_item_drop (s_msg_quest_item_drop_stack with the quest names when a
    /// quest uses it); one quest item, type 0x11 with s_msg_quest_item_drop. The box has the item uid, the count input (mode 1,
    /// the count, as many digits as the slot max has), the item entry, buttons 0x477 / 0x478.
    /// </summary>
    public void DropItem(long uid, int count, int max)
    {
        var item = FindItem(uid);
        bool quest = item != null && QuestLinks(item).Count != 0;
        if (count > 1 || quest)
        {
            var t = Model.Tables;
            int type;
            string text;
            if (count > 1)
            {
                type = 0xd;
                text = quest ? Ms2.Quest.ClientFormat.Format(t.Common("s_msg_quest_item_drop_stack") ?? "", QuestNames(item)) : t.Common("s_msg_item_drop") ?? "";
            }
            else
            {
                type = 0x11;
                text = Ms2.Quest.ClientFormat.Format(t.Common("s_msg_quest_item_drop") ?? "", QuestNames(item));
            }
            if (item == null) return;
            var box = MessageBoxQueue.Create(type, text, null, DropBox);
            box.ItemUid = uid;
            box.SetInput(1, count.ToString(System.Globalization.CultureInfo.InvariantCulture), DigitCount(max), 0, 0);
            box.SetItemEntry(item, new ItemTooltip(Model, 0).Name(item), 1, 0, -1, -1, 1, t.Items.TextColor);
            box.SetButtonLabelIds(0x477, 0x478, 0);
            ShowBox(box);
        }
        else View?.RequestDrop?.Invoke(uid, count);
    }

    /// <summary>UIMessageBox::HandleDropButton @0x1419fe790 (uimessagebox.cpp:2008), the yes: the count check (FUN_141a002b0,
    /// <see cref="IsItemCountValid"/>), then SendRequestItemInventoryMode4(uid, count).</summary>
    public void ConfirmDrop(long uid, int count)
    {
        if (!IsItemCountValid(uid, count)) return;
        View?.RequestDrop?.Invoke(uid, count);
    }

    /// <summary>UIMessageBox::HandleDestroyItemButton @0x1419fba50 (uimessagebox.cpp:1352), the yes: the box's item still in the
    /// bag, SendRequestItemInventoryMode5(uid), then the default UI material sound at the local player's position
    /// (GetDefaultUiMaterialSound, <see cref="DestroySound"/>).</summary>
    public void ConfirmDestroy(long uid)
    {
        if (FindItem(uid) is not { } item) return;
        View?.RequestDestroy?.Invoke(item.Uid);
        DestroySound?.Invoke();
    }

    // ---- the bag expand (vfunc_28 "onClickSlotExpand" :959, OnMessage "expandSlot" :779, RequestExpandSlots :1874) --------

    /// <summary>The expand box's tag (vfunc_28 :966), answered by OnMessage (the dialog is the box's listener).</summary>
    public const string ExpandSlotBox = "expandSlot";
    /// <summary>CClientPlatformBase::GetMeratBalance (vfunc_40's balance, ms2clientplatformbase.cpp:316).</summary>
    public Func<long> MeratBalance = () => 0;
    /// <summary>CUIService::FUN_141add1f0: the meret purchase dialog. Null: not shown.</summary>
    public Action MeretPurchase;

    /// <summary>Unk_Inventory::FUN_140a5d0f0: Client::Constants InventoryExpandPrice1Row (+0x6ee8).</summary>
    long ExpandPrice => Model?.Tables.InventoryExpandPrice1Row ?? 0;

    /// <summary>CanExpandTab @0x14199d980: not IsExtraSlotsMaxed(m_194) (inventory.cpp:461: the tab's extra slots equal FUN_140a66750).</summary>
    public bool CanExpandTab()
    {
        if (View == null) return false;
        return !TabMaxed(View.Tab);
    }

    /// <summary>
    /// "onClickSlotExpand" (vfunc_28 :959-975), with an argument: CanExpandTab, a yes/no box (type 1, this dialog its listener,
    /// tag "expandSlot") of common 0x266 formatted with the price, the argument and 6 (FUN_14028dee0); else a box of BlockFormat(0x267).
    /// </summary>
    public void OnClickSlotExpand(object[] args)
    {
        if (args == null || args.Length == 0 || Model == null) return;
        string arg = Rt.ToString(args[0]);
        if (CanExpandTab())
        {
            string text = Ms2.Quest.ClientFormat.Format(Model.Tables.Common(0x266), ExpandPrice, arg, 6);
            var box = MessageBoxQueue.Create(1, text, null, ExpandSlotBox);
            box.Callback = (result, _) => { if (result == 0) RequestExpandSlots(); return true; };
            ShowBox(box);
        }
        else ShowBox(MessageBoxQueue.Create(0, Model.Tables.Common(0x267), null, ""));
    }

    /// <summary>RequestExpandSlots @0x14199e2a0: the platform's vfunc_40 (GetMeratBalance() - price &gt;= 0) fails, the meret
    /// purchase dialog (FUN_141add1f0); else SendRequestItemInventory(m_194), the expand request.</summary>
    public void RequestExpandSlots()
    {
        if (View == null) return;
        if (MeratBalance() - ExpandPrice < 0) { MeretPurchase?.Invoke(); return; }
        View.RequestExpand?.Invoke(View.Tab);
    }


    /// <summary>
    /// InvenSlot::vfunc_18's EquipSlot branch (invenslot.cpp:1153): the target cell's item, when its model has the worn item's
    /// group type (CItem::FUN_140527a20: m_68 for equip subtype 0x1f / 0x22, else the model's first group), is put on at that
    /// slot with the equip slot's kind: RequestEquipItem(mine, slot, kind, 0) (<see cref="RequestEquip"/>); else, when the
    /// shown tab (FUN_140a65b70) is the worn item's tab, the worn item is taken off (RequestUnequipItem, with the character window's checks: <see cref="IEquipSlotOwner.RequestUnequip"/>). Nothing moves here.
    /// The source's vfunc_21 (its sound) is not here.
    /// </summary>
    void WornDroppedOnBag(Item worn, int wornSlot, int kind, int target, IEquipSlotOwner equips)
    {
        if (View == null || Model == null) return;
        var models = Model.Tables.ItemModels;
        int group = wornSlot != 0 && worn.Data.EquipSubtype is 0x1f or 0x22 ? wornSlot : models.Get(worn.Data.ItemPreset)?.FirstSlotType ?? 0;
        var mine = ShownItemAt(target) is { } e ? ToItem(e, Model.Tables.Items) : null;
        if (mine != null && models.Get(mine.Data.ItemPreset)?.HasSlotType(group) == true) RequestEquip(mine, group, kind);
        else if (View.Tab == View.TabOfItem(worn.Data.Id)) equips.RequestUnequip(worn);
    }

    /// <summary>FUN_140d2cfc0 (chatlinkhelpers.cpp:578): the item linked into the chat input (the chat log's
    /// <see cref="MessengerBrowser.LinkItem(Item)"/>); null leaves it out.</summary>
    public Action<Item> LinkItem;

    /// <summary>
    /// NotifyDragSlot::SlotShiftClick (notifydragslot.cpp:63) for a slot of this bag: InvenSlot::vfunc_15 (invenslot.cpp:1099)
    /// links the slot's item (FindItemByUid of m_nItemUid, then FUN_140d2cfc0: <see cref="LinkItem"/>), then
    /// DragSlot::vfunc_15 (dragslot.cpp:80) is vfunc_10, the slot pushed again. No name does nothing; another name is
    /// raised (notifySlotShiftClick).
    /// </summary>
    bool SlotShiftClick(object[] args)
    {
        if (args.Length < 1 || args[0] == null || args[0] is Ms2.Avm2.Undefined) return true;
        int i = SlotIndexOf(args[0]);
        if (i < 0) { Button?.Invoke("notifySlotShiftClick"); return true; }
        if (ShownItemAt(i) is { } e && e.Uid != 0 && FindItem(e.Uid) is { } item) LinkItem?.Invoke(item);
        RefreshSlot(SlotName(i));
        return true;
    }

    /// <summary>A diagnostic line of the inventory click path (the live harness logs it); not part of the client.</summary>
    public event Action<string> Diag;

    /// <summary>The slot name of the shown bag's cell that holds item <paramref name="itemId"/>, null when none does.</summary>
    public string SlotNameOfItem(int itemId)
    {
        if (View == null) return null;
        for (int i = 0; i < slotCount; i++)
            if (ShownItemAt(i) is { } e && e.Id == itemId) return SlotName(i);
        return null;
    }

    /// <summary>
    /// NotifyDragSlot::SlotUse (notifydragslot.cpp:33) for a slot of this bag: the button is the second argument (0 without
    /// one). Button 0, the double click: nothing while Shift is held (GetKeyState(VK_SHIFT)), else <see cref="DoubleClick"/>.
    /// Button 1, the right click: MS2DragSlot::vfunc_19 (ms2dragslot.cpp:60; InvenSlot::InvenSlot calls SetEnabled(true),
    /// invenslot.cpp:630) with action 0x49406 held calls MS2DragSlot::vfunc_16 (@0x140a7bbd0, ms2dragslot.cpp:46-56:
    /// ItemPreviewMgr::OpenPreview(item, 0) when IsHudOn), else <see cref="RightClick"/>. Other names are raised (notifySlotUse).
    /// The client guards neither against a repeat: each call goes through.
    /// </summary>
    bool SlotUse(object[] args)
    {
        int i = args.Length > 0 ? SlotIndexOf(args[0]) : -1;
        int button = args.Length > 1 ? ArgInt(args[1]) : 0;
        Diag?.Invoke($"slot use: slot {(args.Length > 0 ? args[0] : "-")} index {i} button {button} dialog head {HeadDialog()} preview key {ActionKeyDown(0x49406)}");
        if (i >= 0 && button == 0)
        {
            if (!ShiftHeld()) DoubleClick(i);
            return true;
        }
        if (i < 0 || button != 1) { Diag?.Invoke($"slot use raised: index {i} button {button}"); Button?.Invoke("notifySlotUse"); return true; }
        if (ActionKeyDown(0x49406))
        {
            if (PreviewItem != null)
            {
                if (ShownItemAt(i) is { } e && Model != null && ToItem(e, Model.Tables.Items) is { } pv && IsPreviewHudOn())
                    PreviewItem(pv);
            }
            else
            {
                Diag?.Invoke($"slot use raised: index {i} button {button}");
                Button?.Invoke("notifySlotUse");
            }
            return true;
        }
        RightClick(i);
        return true;
    }

    /// <summary>
    /// InvenSlot::vfunc_14 (invenslot.cpp:904): none for an empty cell; the item's new flag cleared (SetNew(0), FUN_14199bc00);
    /// then by FUN_14140d3e0 (<see cref="UseMode"/>): mode 1 is <see cref="TryAddToTrade"/>, mode 6 puts it on, FUN_140a621c0(uid, 0, FUN_1414056b0) =
    /// RequestEquipItem(item, 0, layer, 0) (<see cref="RequestEquip"/>). FUN_1414056b0 (:601): 0 for a non-skin item; a skin
    /// item 1, or with feature 0x8e 2 unless action 0x4940d is held. Mode 7 is <see cref="AddToQuickSlot"/>, mode 12
    /// <see cref="FindMyInfoDialog"/>'s EquipGem. Mode 5 (the my info dialog on its codi tab) puts it on with layer 1 for a skin item,
    /// mode 13 adds a score to the play instrument dialog (<see cref="InstrumentDialog"/>) or says why not, mode 15 (FUN_141405440) opens
    /// the UGC item's rename (<see cref="OpenItemRename"/>), mode 18 gives the extraction dialog its item (<see cref="ExtractionDrop"/>
    /// with feature 0x8f). Mode 16 (the pet dialog leads) uses the pet item (<see cref="UsePetItem"/>).
    /// Mode 11 (the black market at the head) registers it on the open register page (<see cref="CanRegisterToBlackMarket"/>, then FUN_1418d0fc0 -> setRegisterItem).
    /// </summary>
    void RightClick(int i)
    {
        if (ShownItemAt(i) is not { } e || Model == null) return;
        var item = ToItem(e, Model.Tables.Items);
        if (item == null) return;
        View.ClearNew(e.Uid);
        int mode = UseMode(item, false);
        Diag?.Invoke($"right click: item {item.Data.Id} type {item.Data.Type} use mode {mode}");
        if (mode == 1) { TryAddToTrade(item); return; }
        if (mode == 2) { if (TrySellItem(item) != 0) SetCursor?.Invoke(HandCursor); return; }   // case 2: the hand after a sell
        if (mode == 3 && BankDeposit != null) { BankDeposit(item); return; }
        if (mode == 4 && FittingDollEquip != null) { FittingDollEquip(item); return; }   // case 4 (invenslot.cpp:953-959): put on fitting doll
        if (mode is 8 or 9 && BreakAdd != null) { BreakAdd(item); return; }              // cases 8, 9: the open break dialog lists it
        if (mode == 10 && LockSelect != null) { LockSelect(item); return; }       // case 10: the open lock dialog selects it
        if (mode == 17 && RevertSelect != null) { RevertSelect(item); return; }    // case 17: the open merge revert dialog checks and shows it
        if (mode == 7 && AddToQuickSlot != null) { AddToQuickSlot(item); return; }  // case 7: FUN_14092fac0 on the quick slot page
        if (mode == 12 && FindMyInfoDialog != null) { FindMyInfoDialog()?.EquipGem(item, -1, false); return; }   // case 12: EquipGem(item, -1, 0) only with the my info dialog
        if (mode == 5) { RequestEquip(item, 0, item.Data.HasSkinType ? 1 : 0); return; }   // case 5 (:992-998): bCodi = HasSkin
        if (mode == 11)                                                           // case 11 (:1016-1029): the black market's register slot
        {
            if (CanRegisterToBlackMarket(item)) BlackMarketRegister?.Invoke(item, BuildSlot(i, false));
            return;
        }
        if (mode == 13 && InstrumentDialog?.Invoke() is { } play) { AddScoreFromBag(play, item); return; }   // case 13 (:1030-1055)
        if (mode == 15) { OpenItemRename(item); return; }                          // case 15 (:1068): FUN_141405440
        if (mode == 18) { if (Feature(0x8f) && ExtractionDrop != null) ExtractionDrop(item.Uid); return; }   // case 18 (:1009-1015)
        if (mode == 14 && PetBagPut != null) { PetBagPut(item); return; }          // case 14 (:1056-1066): into the pet bag
        if (mode == 16)                                                   // case 16 (:1071-1078): no local player 0; a pet item is used
        {
            if (Model.HasLocalPlayer && item.Data.IsPetItem) UsePetItem(item, false);
            return;
        }
        if (mode != 6) { Button?.Invoke("notifySlotUse"); return; }
        RequestEquip(item, 0, PutOnLayer(item));
    }

    /// <summary>Case 13 (invenslot.cpp:1030-1055): a score item is added to the play instrument dialog when none of the errors holds, in
    /// this order: an empty custom score (s_item_err_cannot_play_instrument_empty_custom), no use left (..._none_count), the score page
    /// not shown (..._now), the item not usable (s_item_err_cannot_invaild_item); not a score item: s_item_err_cannot_play_instrument.
    /// An error is a system notice, else AddScore.</summary>
    void AddScoreFromBag(PlayInstrumentDialogController play, Item item)
    {
        string error = play.AddScoreError(item);
        if (error == null) play.AddScore(item);
        else NoticeText?.Invoke(Model.Tables.Common(error) ?? error);
    }

    /// <summary>FUN_1414056b0 (invenslot.cpp:601), the right click's layer for putting <paramref name="item"/> on: 0 for a non-skin
    /// item; a skin item 1, or with feature 0x8e 2 unless action 0x4940d is held.</summary>
    public int PutOnLayer(Item item) => !item.Data.HasSkinType ? 0 : !Feature(0x8e) ? 1 : ActionKeyDown(SkinPutOnAction) ? 1 : 2;

    /// <summary>The right click's put on (InvenSlot::vfunc_14 mode 6): RequestEquipItem(item, 0, <see cref="PutOnLayer"/>, 0).</summary>
    public void PutOn(Item item) => RequestEquipItem(item, 0, PutOnLayer(item));

    /// <summary>
    /// The functions with a handler of their own (RegisterItemUseFuncs, unit_140d1ae30_itemfunctiondispatch.cpp:373): UseItem
    /// runs it in place of the plain use request. The ported ones are in <see cref="OwnUse"/> and UseItem's item box,
    /// blueprint, merge revert, air taxi and party recall lines. All of them are ported; the handler of a name that needs the game scene
    /// (a window, a send, a world fact) runs through a host delegate, and only with that delegate unset (an unwired test, offline) is the use
    /// raised (notifySlotUse, which the game scene does not answer). The function sweep in the tests checks that no name raises with them wired.
    /// </summary>
    public static readonly IReadOnlySet<string> OwnUseFunctions = new HashSet<string>(StringComparer.Ordinal)
    {
        "OpenItemBox", "OpenItemBoxWithKey", "OpenDungeonItemBox", "CallAirTaxi", "CallMedic", "CallBlackMarket", "OpenBank",
        "LevelPotion", "OpenInstrument", "ExpandInven", "ChangeCharName", "ChangeGuildName", "ChangeGender", "ResetAbilityCoolTime",
        "RecallGuild", "RecallWedding", "RecallParty", "EnchantScroll", "FishingRod", "UGCMapPackage", "SelectItemBox",
        "OpenItemBoxLullu", "OpenItemBoxLulluSimple", "OpenPetBox", "ItemRemakeScroll", "ItemRePackingScroll", "PetTraining",
        "OpenWebPage", "ItemSocketScroll", "ItemExchangeScroll", "ItemExtraction", "PetExtraction", "QuestScroll", "ItemMergeRevert",
        "OpenMassive", "ItemActiveCodiTab", "ItemChangeBeauty", "InstallBillBoard", "OpenCoupleEffectBox", "SuperWorldChat",
        "WeddingChat", "TreasureMap", "CreateReactor", "FestivalEvent", "BlueprintImport", "ChatEmoticonAdd",
        "OpenItemBoxLimitedQuantity", "OpenGachaBox", "QuestStart",
    };

    /// <summary>The common strings the use checks show (commonstringtable.cpp; the level and job ones by key).</summary>
    public const string UseLevelKey = "s_err_not_enough_level";

    /// <summary>
    /// InvenSlot::vfunc_13 (invenslot.cpp:765): no local player or an empty cell, nothing. A cube texture item (UGC edit,
    /// <see cref="OpenUgcItemEdit"/>) and a music score item (<see cref="OpenMusicScore"/>) come first; an unset hook raises the slot use. An item with a function: FUN_140a661e0
    /// (always 1), FUN_14140dea0 (:2082) on the record: CItem::FUN_140528980 false (item.cpp:1717: expired, not a pet, no maid
    /// id): box 225 (0xe1) when expired; the level: ShowMessageBox(s_err_not_enough_level) (:2106, a box here: CanUseItem's
    /// notice comes after it); the job: s_item_err_disable_job; the gender: box 45. Then TryUseItem (:532) and
    /// <see cref="UseItem"/>. An item without a function: a shop id opens the system shop (<see cref="SendItemShop"/>, invenslot.cpp:859-866; raised while unset) and a pet item is used (<see cref="UsePetItem"/>, :868-871); on the GMS2 data a skill
    /// book item (subtype 8, GMS2 only) runs <see cref="LearnSkillBook"/>; an emotion item (type
    /// 0x18, FUN_14053ce40) that passes FUN_14140dea0 asks first (<see cref="LearnEmotionBox"/>); an equipment item (type 1, :886) is put on as by the right click (FUN_1414056b0's layer) only while the
    /// shop dialog 0x4e3b is open, else nothing; type 0x13 does nothing; others pass FUN_14140dea0 and go to <see cref="UseItemSkill"/>.
    /// TryUseItem's use cooldown (FUN_141409060, box 0x55) is <see cref="CanUseItem"/>'s first check.
    /// The PC bang (0xe2), VIP, wedding and owner-bind (0xfe) checks of FUN_14140dea0 read <see cref="UsePc"/> (<see cref="UseChecks"/>).
    /// First of all (invenslot.cpp:773-779): while the cube craft holds a lift (pc.cpp:1854 FUN_141659690: GetCubeCraft()->m_nMode == 2) a double click
    /// on any bag item confirms the placement (Unk_PCCubeCraft::ConfirmPlacement, <see cref="ConfirmCubePlacement"/>) and does nothing else.
    /// Without the wearer's record the requirement checks are skipped.
    /// </summary>
    void DoubleClick(int i)
    {
        if (Model == null || !Model.HasLocalPlayer || ShownItemAt(i) is not { } e) return;
        var item = ToItem(e, Model.Tables.Items);
        if (item == null) return;
        if (HoldsCubeLift?.Invoke() == true) { ConfirmCubePlacement?.Invoke(); return; }
        var d = item.Data;
        if (d.IsScoreItem && OpenMusicScore != null) { OpenMusicScore(item); return; }
        // invenslot.cpp:780-795: a cube texture item without a ugc id (CItem::HasUgcId: the look's m_n18 > 0) whose look is in state 2
        // (CItem::FUN_140525fc0 -> CItemUgc::FUN_1406321d0 -> CUgcItemLook::FUN_140893520, m_n60 == 2) asks its name (FUN_141405440);
        // another one opens the item design dialog on it (SetEditItem, OpenDialog(0x4e69)) when that dialog is closed. Unset: raised.
        if (d.HasCubeTextureMesh && item.Record is not { HasUgc: true, Ugc.Uid: > 0 })
        {
            if (item.Record is { HasUgc: true, Ugc.State: 2 }) { OpenItemRename(item); return; }
            if (OpenUgcItemEdit != null) { OpenUgcItemEdit(item); return; }
        }
        if (d.HasCubeTextureMesh || d.IsScoreItem) { Button?.Invoke("notifySlotUse"); return; }
        if (!d.HasFunction)
        {
            // :853-872: a shop id opens the system shop (below); a pet has its own handler (raised); type 0x13 none
            if (d.ShopId > 0)
            {
                // :859-867: the record checks, then the shop dialog's open guard (FUN_141adc7f0(0x4e3b)); an open shop is asked to close
                // and SystemShop(10, 1, item id) goes out. Unset: raised (notifySlotUse).
                if (SendItemShop == null) { Button?.Invoke("notifySlotUse"); return; }
                if (!UseChecks(item)) return;
                if (CanOpenShop != null && !CanOpenShop()) return;
                CloseShop?.Invoke();
                SendItemShop(new Ms2.Net.Packets.SystemShopCoinRequest(item.ItemId));
                return;
            }
            if (d.IsPetItem) { UsePetItem(item, false); return; }          // :868-871: MyPC::FUN_14152aa90(item, 0)
            // GMS2 only (@0x140ab83e5-0x140ab8820, between the pet and the emotion item): a skill book item (subtype 8)
            if (d.IsGms2SkillBook) { LearnSkillBook(item); return; }
            // :873-884 (FUN_14053ce40, type 0x18; the GMS2 client's subtype 14 @0x140346cd0): FUN_14140dea0, then the learn box
            if (d.IsEmotionItem)
            {
                if (UseChecks(item)) ShowBox(LearnEmotionBox(item));
                return;
            }
            // :886-893 (FUN_14053cbc0, type 1): only while the shop dialog (0x4e3b) is open, the item is put on as by the right click
            if (d.Type == 1)
            {
                if (Shop() != null) RequestEquip(item, 0, !d.HasSkinType ? 0 : !Feature(0x8e) ? 1 : ActionKeyDown(SkinPutOnAction) ? 1 : 2);
                return;
            }
            if (d.Type == 0x13) return;
            if (UseItemSkill == null) { Button?.Invoke("notifySlotUse"); return; }
            if (UseChecks(item)) UseItemSkill(item);    // :894-897, FUN_14053c8b0
            return;
        }
        if (item.Data.HasFunction && SurvivalRefused(item.Data.Id)) return;      // GMS invenslot.cpp:940: before the use checks
        if (UseChecks(item)) UseItem(item, false);
    }

    /// <summary>The tag of the emotion item's box (s_strLearnEmotion, invenslot.cpp:347).</summary>
    public const string LearnEmotionTag = "learn_emotion";

    /// <summary>InvenSlot::vfunc_13's emotion box (invenslot.cpp:877-882): CreateMessageBox(1, FormatStringId(0x85a, the
    /// item's skill's name (CStringTable FUN_141811980(4, id))), 0, "learn_emotion") with the item uid, shown
    /// (FUN_140d73c60).</summary>
    MessageBoxData LearnEmotionBox(Item item)
    {
        string text = Ms2.Quest.ClientFormat.Format(Model.Tables.Common(0x85a), Model.Tables.SkillName((uint)item.Data.SkillId));
        var box = MessageBoxQueue.Create(1, text, null, LearnEmotionTag);
        box.ItemUid = item.Uid;
        return box;
    }

    /// <summary>The tag of the skill book item's box (<see cref="SkillBookItem.LearnTag"/>).</summary>
    public const string LearnSkillTag = SkillBookItem.LearnTag;

    /// <summary>The local player's job system's job group (JobSystemCli::GetJobGroupID); null: no job system, the skill book
    /// check (a job system method) does not run and nothing is sent.</summary>
    public Func<int> JobGroup;
    /// <summary>The local player's job system's learned test (the GMS2 JobSystemCli::vfunc_2,
    /// <see cref="Skills.JobSystem.IsLearned"/>); null counts none learned.</summary>
    public Func<uint, bool> SkillLearned;
    /// <summary>The local player's PC bang, VIP and wedding states (<see cref="ItemUse"/>); null counts them all false.</summary>
    public Func<ItemUse> PlayerItemUse;
    /// <summary>Sends Job mode 7 (JobSystemCli::RequestSkill's packet).</summary>
    public Action<Ms2.Net.Packets.JobSkillLearnRequest> SendSkillLearn;

    /// <summary>
    /// The GMS2 client's skill book double click (InvenSlot::vfunc_13 @0x140ab83e5-0x140ab8820): the job system (MyPC+0x2490,
    /// @0x140b9a9c0) checks the item (<see cref="SkillBookItem.Check"/>, @0x14057d8b0); 0: CreateMessageBox(1,
    /// s_msg_skillbook_learn_messagebox, 0, "learn_skill") with the slot's item uid (@0x140dc9350), shown; 1, 3, 4, 5, 6, 7:
    /// a type-0 box with <see cref="SkillBookItem.BoxKey"/>; 2, 8, 9, 10: nothing. Handled (1) either way. Without the
    /// local player's record or job system the check has no owner (10): nothing.
    /// </summary>
    void LearnSkillBook(Item item)
    {
        var record = Wearer?.Invoke();
        var use = PlayerItemUse?.Invoke();
        SkillBookItem.Owner? owner = record == null || JobGroup == null ? null
            : new(record.Level, JobGroup(), use?.InPcBang ?? false, use?.IsVip ?? false, use?.WeddingInProgress ?? false);
        int result = SkillBookItem.Check(item, owner, View?.ServerTime() ?? 0, SkillLearned);
        if (SkillBookItem.BoxKey(result) is not { } key) return;
        if (result != SkillBookItem.Ok) { ShowCommonBox(key); return; }
        var box = MessageBoxQueue.Create(1, Model.Tables.Common(key) ?? "", null, LearnSkillTag);
        box.ItemUid = item.Uid;
        ShowBox(box);
    }

    /// <summary>UIMessageBox::HandleLearnSkillButton @0x1419fb7b0 (uimessagebox.cpp:1294-1309; GMS2 @0x140dc24ba), the OK: no
    /// local player, nothing; FindItemByUid of the box's item uid; found: the job system's RequestSkill(uid, the item's skill
    /// id, its skill level) (<see cref="Ms2.Net.Packets.JobSkillLearnRequest"/> with GetJobGroupID). Nothing changes locally:
    /// the server's Job answer does.</summary>
    public void ConfirmLearnSkill(long uid)
    {
        if (Model == null || !Model.HasLocalPlayer || JobGroup == null) return;
        if (View?.FindByUid(uid) is not { } e) return;
        var item = ToItem(e, Model.Tables.Items);
        if (item?.Data is not { } d) return;
        SendSkillLearn?.Invoke(new Ms2.Net.Packets.JobSkillLearnRequest(JobGroup(), uid, d.SkillId, (ushort)d.SkillLevel));
    }

    /// <summary>The own CSkillSystem's emotions (IsEmotionLearned); null counts none learned.</summary>
    public EmotionList Emotions;
    /// <summary>Sends Emote mode 1 (Unk_Inventory::SendEmotion's packet).</summary>
    public Action<Ms2.Net.Packets.EmoteLearnRequest> SendEmoteLearn;

    /// <summary>UIMessageBox::HandleLearnEmotionButton @0x1419fc550 (uimessagebox.cpp:1451-1466), the OK after the box closed
    /// (FUN_14151f200): no local player, nothing; FindItemByUid of the box's item uid, then <see cref="SendEmotion"/>.</summary>
    public void ConfirmLearnEmotion(long uid)
    {
        if (Model == null || !Model.HasLocalPlayer) return;
        if (View?.FindByUid(uid) is not { } e) return;
        var item = ToItem(e, Model.Tables.Items);
        if (item != null) SendEmotion(item);
    }

    /// <summary>Unk_Inventory::SendEmotion @0x140a65bb0 (inventory.cpp:1615-1627): no local player or an item that is no
    /// emotion item (<see cref="ItemData.IsEmotionItem"/>): box 2135; its skill id and level learned (IsEmotionLearned): box 2136; else Emote mode 1 with
    /// the item uid (<see cref="EmotionList.LearnFromItem"/>).</summary>
    void SendEmotion(Item item)
    {
        if (!Model.HasLocalPlayer) { ShowBox(MessageBoxQueue.Create(0, Model.Tables.Common(EmotionList.NotEmotionItemString), null, "")); return; }
        var req = (Emotions ?? new EmotionList()).LearnFromItem(item.Uid, item.Data.IsEmotionItem, item.Data.SkillId, (ushort)item.Data.SkillLevel,
            View?.ServerTime() ?? 0, out int notice);
        if (req == null) { ShowBox(MessageBoxQueue.Create(0, Model.Tables.Common(notice), null, "")); return; }
        SendEmoteLearn?.Invoke(req);
    }

    /// <summary>The own player's state for the item requirements (PC bang grade, premium time, wedding state, character id): the
    /// PC the client's checks read (MyPC FUN_141658f30, IsVip, vfunc_146, FUN_141656a80). Unset: those four checks are skipped.</summary>
    public Func<PcItemUse.Pc> UsePc;

    /// <summary>The use-cooldown box (FUN_140d73bc0(0x55)).</summary>
    const int CooldownBoxId = 0x55;

    /// <summary>The common string box of a string id (FUN_140d73bc0(id, 0, 0, "")).</summary>
    void ShowCommonBox(int id) => ShowBox(MessageBoxQueue.Create(0, Model.Tables.Common(id) ?? "", null, ""));

    /// <summary>The PC bang box, FUN_140d73bc0(0xe2).</summary>
    public const int PcBangBoxId = 0xe2;
    /// <summary>The owner bind box, FUN_140d73bc0(0xfe).</summary>
    public const int OwnerBindBoxId = 0xfe;
    public const string VipKey = "s_item_err_puton_vip", WeddingKey = "s_item_err_puton_wedding";

    /// <summary>The PC bang, VIP and wedding requirements of an item (FUN_14140dea0 invenslot.cpp:2090-2105, CanUseItem
    /// unit_140d1ae30_itemfunctiondispatch.cpp:445-459): the box that refuses it, shown. No PC state: not checked.</summary>
    bool RequirementsHold(Item item, PcItemUse.Pc pc)
    {
        if (pc == null) return true;
        var d = item.Data;
        if (!PcItemUse.PcBangOk(d, pc)) { ShowCommonBox(PcBangBoxId); return false; }
        if (!PcItemUse.VipOk(d, pc)) { ShowCommonBox(VipKey); return false; }
        if (!PcItemUse.WeddingOk(d, pc)) { ShowCommonBox(WeddingKey); return false; }
        return true;
    }

    /// <summary>The owner bind (FUN_1406343b0, itemsocketsystemutil.cpp:2534) of the item's record: box 0xfe. An item without a
    /// packet record carries no bind. No PC state: not checked.</summary>
    bool OwnerBindHolds(Item item, PcItemUse.Pc pc)
    {
        if (pc == null || item.Record == null || PcItemUse.OwnerBindOk(item.Record, pc)) return true;
        ShowCommonBox(OwnerBindBoxId);
        return false;
    }

    /// <summary>FUN_14140dea0 (invenslot.cpp:2080) on the record, in the client's order: box 225 for an expired item that is not a
    /// pet and has no maid id; the PC bang box (0xe2), the VIP and wedding boxes; the level and job boxes; the owner bind box (0xfe);
    /// the gender box. Without the wearer's record only the expiry is checked (and the PC state, if set, the requirements).</summary>
    bool UseChecks(Item item)
    {
        var d = item.Data;
        var record = Wearer?.Invoke();
        var pc = UsePc?.Invoke();
        bool expired = item.ExpiryTime > 0 && item.ExpiryTime <= View.ServerTime();
        if (expired && !d.IsPetItem && !d.HasMaidId) { ShowCommonBox(ExpiredKey); return false; }
        if (!RequirementsHold(item, pc)) return false;
        if (record != null && !d.IsLevelAllowed(record.Level)) { ShowCommonBox(UseLevelKey); return false; }
        if (record != null && !d.IsJobAllowed(record.JobGroup)) { ShowCommonBox(DisabledJobKey); return false; }
        if (!OwnerBindHolds(item, pc)) return false;
        if (record != null && !d.IsGenderAllowed(record.Gender)) { ShowCommonBox(GenderKey); return false; }
        return true;
    }

    /// <summary>Unk_Inventory::FUN_140a635f0 (inventory.cpp:1379), the double click of an item without a function that is
    /// not type 0x13: a type 2, skill (5) or ride (9) item casts its item skill (FUN_141769320) at level 1 with the item uid on
    /// the record; other types do nothing there. Unset: raised (notifySlotUse).</summary>
    public Action<Item> UseItemSkill;

    /// <summary>The system shop open of an item with a shop id (invenslot.cpp:859-866): SystemShop (u8 10, u8 1, i32 item id). Unset:
    /// the double click is raised.</summary>
    public Action<Ms2.Net.Packets.SystemShopCoinRequest> SendItemShop;
    /// <summary>CUIService::FUN_141adc7f0(0x4e3b) (UIDialog::vfunc_73, uidialog.cpp:666): false refuses the open and nothing is sent. Unset: may open.</summary>
    public Func<bool> CanOpenShop;
    /// <summary>RequestCloseDialog(0x4e3b): closes the npc shop that is open with vfunc_67 only (its close sends SystemShop(kind, 0) and the talk end;
    /// a purchase box or a market bill stays).</summary>
    public Action CloseShop;

    /// <summary>The common string GetStringCommon(0xea) (commonstringtable.cpp:1851): CanUseItem's box for an item
    /// FUN_140528980 refuses that has not expired.</summary>
    public const string InvalidUseKey = "s_item_err_puton_invalid";

    /// <summary>CItem::FUN_140528980 (item.cpp:1717-1738): an expired item that is not a pet and has no maid id is not usable;
    /// a score item also needs remaining uses (unless it is an empty custom score) and, if custom, a score block in state 0 or 1.</summary>
    static bool Usable(Item item, bool expired) => ItemUse.IsUsable(item, expired);

    /// <summary>
    /// CanUseItem (unit_140d1ae30_itemfunctiondispatch.cpp:430): no local player, false; the item's skill still cooling
    /// (FUN_141765fe0(skill, 0) nonzero, by its group too; the client's InvenSlot::TryUseItem asks the same first,
    /// unit_140d1c3a0:535): box 0x55; CItem::FUN_140528980 false: box 225
    /// (0xe1) when expired, else box 0xea; the level: ShowSystemNotice(s_err_not_enough_level, 1, 1) (:461), a notice, not a
    /// box; the job: ShowMessageBox(s_item_err_disable_job); the gender: box 45 (0x2d).
    /// The PC bang (0xe2), VIP, wedding and owner-bind (0xfe) checks read <see cref="UsePc"/>, at the client's places (the bind last).
    /// Without the wearer's record the level, job and gender checks are skipped; without <see cref="UsePc"/> the other four.
    /// </summary>
    bool CanUseItem(Item item)
    {
        if (Model == null || !Model.HasLocalPlayer) return false;
        var d = item.Data;
        if (d.SkillId > 0 && World().CooldownRemain((uint)d.SkillId, 0) != 0f) { ShowCommonBox(CooldownBoxId); return false; }
        bool expired = item.ExpiryTime > 0 && item.ExpiryTime <= (View?.ServerTime() ?? 0);
        if (!Usable(item, expired)) { ShowCommonBox(expired ? ExpiredKey : InvalidUseKey); return false; }
        var record = Wearer?.Invoke();
        var pc = UsePc?.Invoke();
        if (!RequirementsHold(item, pc)) return false;
        if (record != null && !d.IsLevelAllowed(record.Level)) { SystemNotice?.Invoke(UseLevelKey); return false; }
        if (record != null && !d.IsJobAllowed(record.JobGroup)) { ShowCommonBox(DisabledJobKey); return false; }
        if (record != null && !d.IsGenderAllowed(record.Gender)) { ShowCommonBox(GenderKey); return false; }
        return OwnerBindHolds(item, pc);
    }

    /// <summary>The global UseItem(item, 0) for callers outside the window (UIHighlightGameMenu's "enchantscroll" click).</summary>
    public bool Use(Item item) => UseItem(item, false);

    /// <summary>
    /// UseItem(item, bConfirmed) (unit_140d1ae30_itemfunctiondispatch.cpp:491): <see cref="CanUseItem"/>; FUN_140a661e0 (always
    /// 1); unless confirmed, an item that binds on use and is not bound (<see cref="NeedsBindConfirm"/>) asks first: box 0x11
    /// with s_msg_transfer_bind_when_use formatted with the player's name (vfunc_77, FUN_14028dfa0), tag
    /// <see cref="BindOnUseBox"/>, the item uid and the item entry (its name coloured, count 0), the yes / no labels
    /// (0x477 / 0x478), shown; its yes comes back as <see cref="ConfirmBindUse"/>. Then a function of
    /// <see cref="OwnUseFunctions"/> has its own handler (raised); else FUN_140a63880 = <see cref="RequestUseItem"/>(uid, "").
    /// Nothing is used up here: the server's item packets do.
    /// The function shutdown list (ShutdownFunctionItem()->IsShutdown of the item id) refuses with notice 0x2f7 before FUN_140a661e0.
    /// No item sound: the client's UseItem (@0x140d1bd60) calls none. PlayItemSound* is called from the bag slot's drops
    /// (invenslot.cpp:1150, :1201), the lapenshard and pet slots, the trade slot (trademanagerex_2.cpp:65, :151), the message box and the
    /// auto use option dialog (uiitemautouseoptiondialog.cpp:327), never from a use.
    /// </summary>
    internal bool UseItem(Item item, bool confirmed)
    {
        if (!CanUseItem(item)) return false;
        var d = item.Data;
        // :500-504: a function item an event shut down shows the notice and is not used (the player and item data are set here)
        if (FunctionShutdown(d.Id)) { NoticeText?.Invoke(Model.Tables.Common(0x2f7) ?? ""); return false; }
        if (SurvivalRefused(d.Id)) return false;
        if (!confirmed && NeedsBindConfirm(item))
        {
            ShowBox(BindBox(item, BindOnUseKey, BindOnUseBox));
            return true;
        }
        if (item.Data.FunctionName == "ItemMergeRevert" && RevertOpen != null) { RevertOpen(item); return true; }   // ItemMergeRevert @0x140d21480
        if (item.Data.FunctionName == "OpenItemBox" && OpenMultiBox != null) return OpenItemBox(item);                // @0x140d259d0
        if (item.Data.FunctionName == "SelectItemBox" && OpenSelectBox != null) return SelectItemBox(item);          // @0x140d22430
        if (item.Data.FunctionName == "BlueprintImport" && BlueprintOpenAnswer != null && BlueprintUgcUid(item) is long and not 0)
            return BlueprintImport(item);                                                                             // @0x140d1f6d0
        if (item.Data.FunctionName == "BlueprintImport" && BlueprintUgcUid(item) == 0 && item.Record.Ugc.State == 2)
        { OpenItemRename(item); return true; }                                                                        // @0x140d1f6d0 (:993): FUN_1406321d0 → FUN_141405440
        if (item.Data.FunctionName == "BlueprintImport" && BlueprintUgcUid(item) == 0 && OpenBlueprintCreate != null)
        { if (!IsDialogOpen(BlueprintCreateDialogId)) OpenBlueprintCreate(item.Uid); return true; }                   // @0x140d1f6d0 (:999): UIItemBlueprintCreateDialog(0x4f7b)->OpenForItem
        if (item.Data.FunctionName == "CallAirTaxi" && CallAirTaxi != null) { CallAirTaxi(); return true; }          // @0x140d24e10
        if (CashCallItems.IsCallItem(item.Data.FunctionName) && CashCallUse != null && CashCallUse(item.Data.FunctionName, item.Uid)) return true;   // @0x140d24cc0, @0x140d24d30, @0x140d24da0: 1 whatever the checks said
        if (item.Data.FunctionName == "RecallParty") return true;                                                     // @0x140d1df70: 1, nothing
        if (item.Data.FunctionName == "RecallGuild" && RecallGuild != null) return RecallGuild(item);                 // @0x140d226b0
        if (item.Data.FunctionName == "RecallWedding" && RecallWedding != null) return RecallWedding(item);           // @0x140d228e0
        if (item.Data.FunctionName == "ChatEmoticonAdd") return ChatEmoticonAdd(item);                               // @0x140d1fba0
        if (OwnUse(item) is bool own) return own;                                                                    // InventoryController.UseFunctions
        if (OwnUseFunctions.Contains(item.Data.FunctionName)) { Button?.Invoke("notifySlotUse"); return true; }
        RequestUseItem(item, "");
        return true;
    }

    /// <summary>
    /// Unk_Inventory::RequestUseItem (@0x140a61db0, inventory.cpp:1201-1226): a dead local player gets box 66
    /// (<see cref="MyInfoController.DeadKey"/>) unless the function is one of <see cref="NoStateCheckFunctions"/>;
    /// FUN_140a65e30 (@0x140a65e30, inventory.cpp:1630-1652) runs GetItemUseError (@0x140a65770, :1578) and
    /// GetItemRequirementError (@0x140a65860, :1590) — expired without maid id (5 -> box 225), PC bang (6 -> box 226),
    /// gender (2 -> s_warningGender + box 45), job (3 -> s_warningClass + box 232 for type 1 else 233), level
    /// (1 -> s_warningLevel + box 224), VIP / wedding (7 -> s_item_err_puton_vip), and CItem::FUN_140528980
    /// (10 -> silent refusal); then the use request with the argument and the item's material sound.
    /// Returns whether it was sent. The exemption is for the item box handlers (<see cref="OwnUseFunctions"/> holds them),
    /// which reach this later with their own argument; plain uses never have those functions.
    /// </summary>
    public bool RequestUseItem(Item item, string argument)
    {
        if (!SendUse(item, argument)) return false;
        ItemSound?.Invoke(item);      // the material sound, inventory.cpp:1223
        return true;
    }

    /// <summary><see cref="RequestUseItem"/> without its sound.</summary>
    bool SendUse(Item item, string argument)
    {
        if (item?.Data == null || View == null) return false;
        if (!NoStateCheckFunctions.Contains(item.Data.FunctionName))
        {
            if (Model != null && !Model.HasLocalPlayer) return false;                                     // :1208-1209 player == nullptr
            if (LocalPlayerDead()) { ShowCommonBox(MyInfoController.DeadKey); return false; }             // :1210
        }
        if (HasUseError(item)) return false;                                                              // :1212 FUN_140a65e30
        View.RequestUse?.Invoke(item.Uid, argument);
        return true;
    }

    /// <summary>
    /// Unk_Inventory::FUN_140a65e30 (@0x140a65e30, inventory.cpp:1630-1652) over GetItemUseError (:1578) and
    /// GetItemRequirementError (:1590): returns true (and shows the matching box / plays the warning sound) when the item
    /// must not be used or equipped. Without a wearer record (<see cref="Wearer"/> null), the gender/job/level checks are
    /// skipped (matches FUN_140a65e30 treating GetItemRequirementError's error 11 as non-blocking).
    /// </summary>
    internal bool HasUseError(Item item)
    {
        var d = item.Data;
        bool expired = item.ExpiryTime > 0 && item.ExpiryTime <= View.ServerTime();
        if (expired && !d.HasMaidId) { ShowCommonBox(ExpiredKey); return true; }                          // error 5 (:1581, :1645)
        var use = PlayerItemUse?.Invoke();
        var record = Wearer?.Invoke();
        if (use != null && d.PCBang && !use.InPcBang) { ShowCommonBox(PcBangBoxId); return true; }        // error 6 (:1594, :1646)
        if (record != null && !d.IsGenderAllowed(record.Gender))
        { WarningSound?.Invoke(GenderWarningSound); ShowCommonBox(GenderKey); return true; }              // error 2 (:1595, :1636-1638)
        if (record != null && !d.IsJobAllowed(record.JobGroup))
        { WarningSound?.Invoke(ClassWarningSound); ShowCommonBox(d.Type == 1 ? EquipJobKey : DisabledJobKey); return true; } // error 3 (:1596, :1639-1643)
        if (record != null && !d.IsLevelAllowed(record.Level))
        { WarningSound?.Invoke(LevelWarningSound); ShowCommonBox(LowLevelKey); return true; }             // error 1 (:1597, :1633-1635)
        if (use != null && (d.Vip && !use.IsVip || d.Wedding && !use.WeddingInProgress))
        { ShowCommonBox(VipKey); return true; }                                                           // error 7 (:1598-1599, :1647)
        if (use != null && d.IsEmotionItem && use.EmotionLearned?.Invoke(d.SkillId, d.SkillLevel) == true)
            return false;                                                                                 // error 9 (:1600-1602: GetItemUseError returns 9 before FUN_140528980; FUN_140a65e30 returns 0)
        if (!ItemUse.IsUsable(item, expired)) return true;                                                // error 10 (:1584, :1648: silent refusal)
        return false;
    }

    /// <summary>InvenSlot::vfunc_14 case 7: the main player info's <see cref="MainPlayerInfoController.AddItemFromBag"/>. Null:
    /// raised as unported.</summary>
    public Action<Item> AddToQuickSlot;
    /// <summary>FindMyInfoDialog(0x2711) for InvenSlot::vfunc_14 case 12 (invenslot.cpp:1026): the open my info dialog, whose
    /// EquipGem(item, -1, 0) puts the gem on, or null when it is not open (nothing is done). Null: raised as unported.</summary>
    public Func<MyInfoController> FindMyInfoDialog;

    /// <summary>CallAirTaxi (@0x140d24e10, unit_140d1ae30_itemfunctiondispatch.cpp): the world map (0x4e42) opened when it is
    /// closed (IsDialogClosed, OpenDialog); 1. Nothing is sent: the world map's air taxi asks the server. Null: raised as unported.</summary>
    public Action CallAirTaxi;

    /// <summary>CallMedic, CallBlackMarket and OpenBank (@0x140d24da0, @0x140d24d30, @0x140d24cc0), given the item function and the
    /// item's uid: the cash call manager's checks (<see cref="CashCallItems"/>) with the call they start (StateCashCall kind 4, 5 or
    /// 6 with the item, a rider rides off first) or the notice they show. The item function returns 1 either way, so the use is
    /// over and nothing is sent here: the state's SendRequest sends the item's use at its end. False (no live session) and null: the
    /// use goes on as for any item (raised as unported).</summary>
    public Func<string, long, bool> CashCallUse;

    /// <summary>RecallGuild (@0x140d226b0, unit_140d1ae30_itemfunctiondispatch.cpp:1346): the guild recall's checks, then
    /// StateRecall with the scroll (<see cref="RecallChecks.Guild"/>); its result is UseItem's. Null: raised as unported.</summary>
    public Func<Item, bool> RecallGuild;

    /// <summary>RecallWedding (@0x140d228e0, unit_140d1ae30_itemfunctiondispatch.cpp:1371): the wedding recall's checks,
    /// then StateRecall with the scroll (<see cref="RecallChecks.Wedding"/>); its result is UseItem's. Null: raised as unported.</summary>
    public Func<Item, bool> RecallWedding;

    /// <summary>RequestUseItem's functions that skip the player state check (checkState 0, inventory.cpp:1205-1207).</summary>
    public static readonly HashSet<string> NoStateCheckFunctions = new(StringComparer.Ordinal) { "OpenItemBox", "OpenItemBoxLullu", "OpenItemBoxLulluSimple" };

    /// <summary>The bind boxes' common strings, by key (FUN_14028dfa0 formats them with the player's name).</summary>
    public const string BindOnUseKey = "s_msg_transfer_bind_when_use", BindOnEquipKey = "s_msg_transfer_bind_when_equip";

    /// <summary>
    /// The bind box of RequestEquipItem (inventory.cpp:1245-1256) and UseItem (unit_140d1ae30_itemfunctiondispatch.cpp:509-518):
    /// CreateMessageBox(0x11 / 17, the key's text with the player's name, no listener, the tag), SetItemUid, SetItemEntry(item,
    /// FUN_140527b10 (the item's name), 1, 0, -1, -1, 1), SetButtonLabelIds(0x477, 0x478, 0). The equip box appends its slot
    /// and mode first.
    /// </summary>
    MessageBoxData BindBox(Item item, string key, string tag) => InventoryEquip.BindBox(Model, item, key, tag);

    /// <summary>
    /// MyPC::FUN_14152aa90 (mypc.cpp:3735-3796) for the item, run by the session (<see cref="PetItemUse.Decide"/> and its
    /// outcomes), with bConfirmed and whether the use binds the item (<see cref="NeedsBindConfirm"/>). Null: the use is
    /// raised (notifySlotUse).
    /// </summary>
    public Func<Item, bool, bool, PetItemUse.Outcome> UsePet;

    /// <summary>MyPC::FUN_14152aa90(item, bConfirmed) through <see cref="UsePet"/>; its bind box (:3755-3768: box 0x11 with
    /// <see cref="PetItemUse.BindKey"/> and the player's name, tag <see cref="PetItemUse.BindBoxTag"/>, the item uid and entry,
    /// labels 0x477 / 0x478) is shown here.</summary>
    void UsePetItem(Item item, bool confirmed)
    {
        if (UsePet == null) { Button?.Invoke("notifySlotUse"); return; }
        UsePetItem(Model, item, confirmed, UsePet, ShowBox);
    }

    /// <summary>MyPC::FUN_14152aa90(item, bConfirmed) through <paramref name="use"/> (the session's outcomes), with whether the
    /// use binds the item (<see cref="NeedsBindConfirm"/>); the bind box (:3755-3768) goes to <paramref name="show"/>. The
    /// inventory's use and UseStateSkill's kind 0x26 pet branch (stateskill.cpp:2018-2019, <see cref="RideItemUse.StateSkillItemKind"/>)
    /// both come here.</summary>
    public static PetItemUse.Outcome UsePetItem(UiModel model, Item item, bool confirmed, Func<Item, bool, bool, PetItemUse.Outcome> use,
        Action<MessageBoxData> show)
    {
        var outcome = use(item, confirmed, NeedsBindConfirm(item));
        if (outcome == PetItemUse.Outcome.BindConfirm) show(InventoryEquip.BindBox(model, item, PetItemUse.BindKey, PetItemUse.BindBoxTag));
        return outcome;
    }

    /// <summary>UIMessageBox::HandleSummonBindPetButton @0x1419fd130 (uimessagebox.cpp:1669-1686) past the record test: no
    /// local player, false (0); the yes (button 0) finds the item (false without it) and uses it confirmed
    /// (<see cref="UsePetItem"/>); else true.</summary>
    public bool ConfirmSummonBindPet(long uid, int button)
    {
        if (Model == null || !Model.HasLocalPlayer) return false;
        if (button != 0) return true;
        if (View?.FindByUid(uid) is not { } e) return false;
        var item = ToItem(e, Model.Tables.Items);
        if (item == null) return false;
        UsePetItem(item, true);
        return true;
    }

    /// <summary>HandleUseBindFuncItemButton @0x1419fde80 (uimessagebox.cpp:1868), the yes: FindItemByUid of the box's item uid,
    /// then UseItem(item, 1). False when the inventory no longer has the item (the handler's 0).</summary>
    public bool ConfirmBindUse(long uid)
    {
        if (View?.FindByUid(uid) is not { } e || Model == null) return false;
        var item = ToItem(e, Model.Tables.Items);
        if (item == null) return false;
        UseItem(item, true);
        return true;
    }

    /// <summary>HandleUseBindEquipItemButton @0x1419fdf80 (uimessagebox.cpp:1885), the yes:
    /// <see cref="InventoryEquip.ConfirmBindEquip"/>: RequestEquipItem's result, null when the inventory no longer has the item
    /// (the handler's 0).</summary>
    public int? ConfirmBindEquip(long uid, uint slot, uint mode) => Equip.ConfirmBindEquip(uid, slot, mode);

    /// <summary>FUN_141275260(id, 1, 1) (unit_141274d10_uihelpers.cpp:267) and ShowSystemNotice of a common string: the
    /// notice, by its key.</summary>
    public event Action<string> SystemNotice;

    // ---- the item inventory's answers (CSceneStateGame::OnItemInventory modes 0xa and 0xd, scenestategame.cpp:2973-3027) --------

    /// <summary>The text of an ItemInventory answer (<see cref="Ms2.Net.Packets.ItemInventoryAnswer"/>): the common string by id or
    /// key, formatted with the item's name (FUN_141811980(1, id)) and the count, or with the code (BlockFormat(0xcd, code)); "" for
    /// the service answer, which has no text.</summary>
    public static string AnswerText(Ms2.Net.Packets.ItemInventoryAnswer a, GameTables t)
    {
        if (t == null) return "";
        return a.Kind switch
        {
            Ms2.Net.Packets.ItemAnswerKind.BoxKey => t.Common(a.Key) ?? "",
            Ms2.Net.Packets.ItemAnswerKind.BoxItem or Ms2.Net.Packets.ItemAnswerKind.NoticeItem =>
                Ms2.Quest.ClientFormat.Format(t.Common(a.StringId), t.ItemName(a.ItemId), a.Number),
            Ms2.Net.Packets.ItemAnswerKind.BoxCode => Ms2.Quest.ClientFormat.Format(t.Common(a.StringId), a.Number),
            Ms2.Net.Packets.ItemAnswerKind.Service => "",
            _ => t.Common(a.StringId),
        };
    }

    /// <summary>OnItemInventory's show of an answer (scenestategame.cpp:2973-3027): error 0x22 (<see cref="Ms2.Net.Packets.ItemAnswerKind.Service"/>)
    /// opens the meret purchase dialog, CUIService::FUN_141add1f0 (uiservice.cpp:1101, ShowLackMeratAsk: the
    /// s_err_lack_merat_ask box); a box answer a message box; any other its system notice. Returns the text shown ("" for the service).</summary>
    public static string ShowAnswer(Ms2.Net.Packets.ItemInventoryAnswer a, GameTables t, Action<string> box, Action<string> notice, Action lackMerat)
    {
        string text = AnswerText(a, t);
        if (a.Kind == Ms2.Net.Packets.ItemAnswerKind.Service) lackMerat?.Invoke();
        else if (AnswerIsBox(a)) box?.Invoke(text);
        else notice?.Invoke(text);
        return text;
    }

    /// <summary>Whether the answer shows a message box (else a system notice, or the service dialog).</summary>
    public static bool AnswerIsBox(Ms2.Net.Packets.ItemInventoryAnswer a) => a.Kind is Ms2.Net.Packets.ItemAnswerKind.Box
        or Ms2.Net.Packets.ItemAnswerKind.BoxKey or Ms2.Net.Packets.ItemAnswerKind.BoxItem or Ms2.Net.Packets.ItemAnswerKind.BoxCode;

    /// <summary>
    /// PlayExpandEffect @0x141999e50 (uiinventorydialog.cpp:1116), called by OnItemInventory mode 0xc while the dialog is open
    /// (vfunc_55() == 0): m_19c = 7 (the new marks, the expand label and the tab rebuilt on the next update), then m_expandEff
    /// gotoAndPlay(1) (ASMovieClip vfunc_12).
    /// </summary>
    public void PlayExpandEffect()
    {
        View?.MarkAllPending();
        if (Native != null) Native.PlayExpandEffect();
        else if (Host?.Child("m_expandEff") is { } eff) Host.Invoke(eff, "gotoAndPlay", 1);
    }

    // ---- trade (InvenSlot::TryAddToTrade, invenslot.cpp:1678) -------------------------------------------------------------

    /// <summary>The trade dialog (0x4e83, Unk_InvGetDialogById&lt;UITradeDialogEx&gt;): its book while it is open, else null.</summary>
    public Func<TradeBook> Trade = () => null;
    /// <summary>The npc shop dialog (0x4e3b, Unk_BreakDialog&lt;UIShopDialog&gt;): its controller while it is open, else null.</summary>
    public Func<Shop.ShopController> Shop = () => null;
    /// <summary>A test's own head of DAT_143af2258; null = the model's list of the open dialogs that register (m_164,
    /// <see cref="UiModel.OpenDialogHead"/>), the latest opened or raised.</summary>
    public Func<int> DialogHead;

    internal int HeadDialog() => DialogHead != null ? DialogHead() : Host?.Model.OpenDialogHead ?? 0;
    /// <summary>Unk_ImGetDialog&lt;UIPlayInstrumentDialog&gt;(0x4eec) of case 13: the open play instrument dialog, else null.</summary>
    public Func<PlayInstrumentDialogController> InstrumentDialog;
    /// <summary>GetItemUseDialog&lt;UIItemExtractionScrollDialog&gt;(0x4f49)->FUN_140e4a920(uid) of case 18: gives the open extraction
    /// dialog the item; null while it is not open.</summary>
    public Action<long> ExtractionDrop;
    /// <summary>FUN_141659690 (pc.cpp:1854): the cube craft holds a lift (mode 2); a double click then confirms the placement.</summary>
    public Func<bool> HoldsCubeLift;
    /// <summary>Unk_PCCubeCraft::ConfirmPlacement of the active craft (invenslot.cpp:777). Unset: raised, nothing sent.</summary>
    public Action ConfirmCubePlacement;
    /// <summary>The bank at the head of the dialogs (0x4e47): its CStore::Allowed (FUN_14140d3e0's mode 3 test).</summary>
    public Func<Item, bool> BankAllowed = _ => true;
    /// <summary>InvenSlot::vfunc_14 case 3: the right-clicked item goes to the bank. Null: raised, not sent.</summary>
    public Action<Item> BankDeposit;
    /// <summary>InvenSlot::vfunc_14 case 10 (the item lock dialog at the head): the item goes to the lock bag when it is open. Null: raised, not sent.</summary>
    public Action<Item> LockSelect;
    /// <summary>Mode 17: the open merge revert dialog's CheckItem, its pick, and the scroll's own handler (ItemMergeRevert).</summary>
    public Func<Item, int> RevertCheck = _ => 0;
    public Action<Item> RevertSelect, RevertOpen;
    /// <summary>InvenSlot::vfunc_18 with an ItemLockSlot as the source (invenslot.cpp:1245): the slot's item uid and this slot's item (null for an empty cell).</summary>
    public Action<long, Item> LockSlotDropped;
    /// <summary>CPetInventory::GetSlotCount: the summoned pet's bag slots (the use mode 14 with the pet dialog at the head).</summary>
    public Func<int> PetBagSlots = () => 0;
    /// <summary>UIBlackMarketDialog::IsRegisterPageSelected (@0x1418d0be0) of the open black market (0x4e97); false while it is not open.</summary>
    public Func<bool> BlackMarketRegisterPageSelected = () => false;
    /// <summary>Mode 11 (invenslot.cpp:1016-1029): UIBlackMarketDialog::FUN_1418d0fc0 (the slot, the item) of the open black market, which
    /// puts the item in its register slot; the slot is the bag binding's data (<see cref="GetBinding"/>). Null: nothing happens.</summary>
    public Action<Item, object> BlackMarketRegister;
    /// <summary>Mode 14 (invenslot.cpp:1056-1066): the open pet window puts the item into the pet bag.</summary>
    public Action<Item> PetBagPut;
    /// <summary>InvenSlot::vfunc_18 with a PetSlot as the source (invenslot.cpp:1261-1269): its pet bag item uid and this
    /// slot's index; the pet window moves it out (MoveItemFromPetInventory) and plays its sound.</summary>
    public Action<long, int> PetSlotDropped;
    /// <summary>CItemBreakManager::CanBreakItem (the use mode of the break dialogs, invenslot.cpp:1986).</summary>
    public Func<Item, bool> BreakCanBreak = _ => false;
    /// <summary>InvenSlot::vfunc_14 cases 8 and 9: TryAddItem(item, -1) while the break dialog is open and idle. Null: raised, not sent.</summary>
    public Action<Item> BreakAdd;
    /// <summary>InvenSlot::vfunc_18 with an ItemBreakSlot as the source (invenslot.cpp:1238): the slot's item uid and this slot's item (null for an empty cell).</summary>
    public Action<long, Item> BreakSlotDropped;
    /// <summary>FUN_140c8dab0(GetInstrumentManager()): the uid of the score being played, 0 with none.</summary>
    public Func<long> PlayingScoreUid = () => 0;
    /// <summary>PlayItemSoundByUid: the item's sound.</summary>
    public event Action<Item> ItemSound;
    /// <summary>HandleDestroyItemButton's sound: <see cref="ItemDataTable.DefaultUiMaterialSound"/> at the local player.</summary>
    public event Action DestroySound;
    /// <summary>ShowSystemNotice(text, 1, 1) of a resolved text (FUN_141275460 with its arguments).</summary>
    public event Action<string> NoticeText;

    long Now => View?.ServerTime() ?? 0;
    ItemData GemData(int id) => Model.Tables.Items.Get(id);

    /// <summary>
    /// InvenSlot::CanRegisterToBlackMarket (@0x141409150, invenslot.cpp:1355): CItemLockManager::CanUseItem first (a locked item or gem
    /// shows the box 0x22, <see cref="LockAllows"/>), then FUN_140633fb0 (<see cref="ItemTradeRules.CanRegisterToBlackMarket"/>); its
    /// refusal is a system notice, s_blackmarket_error_disable_registitem_by_gemstone for reason 2 else the common string 0x92c.
    /// </summary>
    public bool CanRegisterToBlackMarket(Item item)
    {
        if (item == null || Model == null) return false;
        if (!LockAllows(item)) return false;
        if (ItemTradeRules.CanRegisterToBlackMarket(item, GemData, Now, out int reason)) return true;
        NoticeText?.Invoke(reason == 2 ? Model.Tables.Common("s_blackmarket_error_disable_registitem_by_gemstone") ?? "" : Model.Tables.Common(0x92c));
        return false;
    }

    /// <summary><see cref="CanRegisterToBlackMarket"/> without its notice and box.</summary>
    public bool BlackMarketTakes(Item item) => item != null && Model != null && ItemTradeRules.NotLocked(item, Now, out _) && ItemTradeRules.CanRegisterToBlackMarket(item, GemData, Now, out _);

    /// <summary>The id of the first item on the shown tab that <see cref="CanRegisterToBlackMarket"/> takes (a scripted run's pick); 0 for none.
    /// The items it passes over raise no notice and no lock box: nobody clicked them.</summary>
    public int FirstRegisterableItemId()
    {
        if (View == null || Model == null) return 0;
        for (int i = 0; i < slotCount; i++)
            if (ShownItemAt(i) is { } e && ToItem(e, Model.Tables.Items) is { } item && BlackMarketTakes(item)) return e.Id;
        return 0;
    }

    /// <summary>FUN_140633e40 (CanTradeItem) over this inventory's server time and item table.</summary>
    bool CanTradeItem(Item item, out int reason) => ItemTradeRules.CanTrade(item, GemData, Now, out reason);

    /// <summary>TryAddToTrade's CanTradeItem step: the notice it shows for an item that may not be traded
    /// (s_trade_tradelimit_by_gemstone for reason 2, else GetStringCommon(0x83f)), null for one that may.</summary>
    public string TradeLimitNotice(Item item) =>
        CanTradeItem(item, out int reason) ? null
        : reason == 2 ? Model?.Tables.Common("s_trade_tradelimit_by_gemstone") ?? "" : Model?.Tables.Common(0x83f) ?? "";

    /// <summary>The trade box's tag (ShowTradeCountInput @0x14140d200), answered by UIMessageBox::HandleArgTag.</summary>
    public const string TradeInBox = "tradein";

    /// <summary>
    /// InvenSlot::TryAddToTrade (@0x14140b6d0), in the client's order: no item or no transfer, 0. CItemLockManager::CanUseItem
    /// (unit_1406125d0_itemlockmanager.cpp:230): a locked item or gem shows the box 0x22 (for a gem with the member
    /// confirmMsg = "$s_itemlock_msgbox_lock_gemstone_notice"), 0. CanTradeItem fails: the notice
    /// s_trade_tradelimit_by_gemstone (reason 2) or GetStringCommon(0x83f), 0. A score being played: the notice
    /// s_trade_tradelimit_playing_score, 0. With the trade dialog: no free slot shows a box of GetStringCommon(0x82f), 0;
    /// else with Shift held (DIK 0x2a / 0x36) or an item that does not ask a count (CItem::FUN_140526850) the whole stack
    /// is added (SendTradeMode8(uid, count, slot)) with the item's sound, else the count box. Then 1.
    /// </summary>
    public int TryAddToTrade(Item item)
    {
        if (item?.Record?.Transfer == null || Model == null) return 0;
        long now = Now;
        if (!ItemTradeRules.NotLocked(item, now, out int lockReason))
        {
            var box = MessageBoxQueue.Create(0x22, "", null, "");
            if (lockReason == 2) box.Values["confirmMsg"] = "$s_itemlock_msgbox_lock_gemstone_notice";
            ShowBox(box);
            return 0;
        }
        if (TradeLimitNotice(item) is { } notice)
        {
            NoticeText?.Invoke(notice);
            return 0;
        }
        if (item.Data.IsScoreItem && PlayingScoreUid() == item.Uid)
        {
            NoticeText?.Invoke(Model.Tables.Common("s_trade_tradelimit_playing_score") ?? "");
            return 0;
        }
        if (Trade() is { } book)
        {
            int slot = book.Items.FindFreeSlot();
            if (slot < 0)
            {
                ShowBox(MessageBoxQueue.Create(0, Model.Tables.Common(0x82f), null, ""));
                return 0;
            }
            if (!ItemTradeRules.AsksCount(item, now) || ShiftHeld())
            {
                if (book.SendAddItem(item.Uid, (int)item.Count, slot)) ItemSound?.Invoke(item);
            }
            else
            {
                countAskedIn = book.Number;
                ShowTradeCountInput(item.Uid, (int)item.Count, (int)item.Data.SlotMax);
            }
        }
        return 1;
    }

    int? countAskedIn;      // the trade the count was asked for: its box outlives it

    /// <summary>A window that shows the bag inside asks for the part of a stack itself (the item, how many there are): true, and no box
    /// opens. Its answer is <see cref="TradeIn"/>.</summary>
    public Func<long, int, bool> TradeCountAsked;

    /// <summary>ShowTradeCountInput (@0x14140d200): FUN_140d73e40(5, 0x842, 0, "tradein"), a count box of
    /// GetStringCommon(0x842) with the item uid; the input (mode 1) starts at the count and takes as many digits as the
    /// slot max has (FUN_1412773a0, unit_141274d10_uihelpers.cpp:967).</summary>
    void ShowTradeCountInput(long uid, int count, int max)
    {
        if (TradeCountAsked?.Invoke(uid, count) == true) return;
        var box = MessageBoxQueue.Create(5, Model.Tables.Common(0x842), null, TradeInBox);
        box.ItemUid = uid;
        box.SetInput(1, count.ToString(System.Globalization.CultureInfo.InvariantCulture), DigitCount(max), 0, 0);
        ShowBox(box);
    }

    /// <summary>FUN_1412773a0: the length of _itoa(value, 10) (a minus sign counts).</summary>
    public static int DigitCount(int value) => value.ToString(System.Globalization.CultureInfo.InvariantCulture).Length;

    /// <summary>
    /// UIMessageBox::HandleTradeInButton (uimessagebox.cpp:2042)'s yes: FUN_141a002b0 (uid 0 passes; IsItemCountValid
    /// :2390, a count of 0 or less or above the stack shows Unk_BreakMessage(0xee, 1, 1, 1, have)); then, with the trade
    /// dialog open and a free slot (FUN_141b283f0), SendTradeMode8(uid, count, slot) and the item's sound.
    /// </summary>
    public void TradeIn(long uid, int count)
    {
        if (Model == null) return;
        if (uid != 0 && FindItem(uid) is { } item && (count <= 0 || count > (int)item.Count))
        {
            NoticeText?.Invoke(Ms2.Quest.ClientFormat.Format(Model.Tables.Common(0xee), 1, item.Count));
            return;
        }
        if (Trade() is not { } book || countAskedIn is { } asked && asked != book.Number) return;
        int slot = book.Items.FindFreeSlot();
        if (slot < 0 || !book.SendAddItem(uid, count, slot)) return;
        if (FindItem(uid) is { } sounded) ItemSound?.Invoke(sounded);
    }

    // ---- npc shop sell (InvenSlot::FUN_14140be60, invenslot.cpp:1756, :1882; UIMessageBox SellItem, uimessagebox.cpp:670) ----

    /// <summary>The sell boxes' tags (invenslot.cpp:348, uimessagebox.cpp:84-85), answered by UIMessageBox::HandlePlainTag / HandleArgTag.</summary>
    public const string SellBox = "sell", SellConfirmBox = "sellconfirm";

    /// <summary>CItem::GetSellPrice (item.cpp:1235), <see cref="GameTables.SellPrice"/> at the item's rarity.</summary>
    public long SellPriceOf(Item item) => Model == null ? 0 : Model.Tables.SellPrice(item?.Data, item?.Rarity ?? 0);

    /// <summary>Resolves an inventory slot binding name ("InventoryDialog.&lt;i&gt;") to its item, or null.</summary>
    public Item FindSlotItem(string slotKey)
    {
        if (SlotIndexOf(slotKey) is int i and >= 0 && ShownItemAt(i) is { } e && Model != null)
            return ToItem(e, Model.Tables.Items);
        return null;
    }

    /// <summary>
    /// InvenSlot::FUN_14140be60 (@0x14140be60, invenslot.cpp:1756): checks the open shop's CanSellItem (FUN_14140e3f0 :2132);
    /// with Shift held or an expiry item (CItem::FUN_140525c60) calls RequestSellItem immediately for the whole stack;
    /// else opens the sell quantity / confirmation flow (<see cref="ShowSellDialog"/>).
    /// </summary>
    public int TrySellItem(Item item)
    {
        if (item == null || Model == null) return 0;
        var shop = Shop();
        if (shop == null || !shop.CanSellItem(item)) return 0;
        if (ShiftHeld() || ItemTradeRules.HasPeriod(item))
        {
            shop.RequestSellItem(item, (int)item.Count);
            return 1;
        }
        ShowSellDialog(item);
        return 1;
    }

    /// <summary>
    /// FUN_14140cb90 (@0x14140cb90, invenslot.cpp:1882-1917): a stack, or an item a quest uses
    /// (CQuestManager::IsItemUsedByQuest, questmanager_2.cpp:1217), asks first, tag "sell", the item uid, title 0x460,
    /// buttons 0x47e / 0x476 and the item entry: a stack, type 0x12 with s_msg_item_sell (s_msg_quest_item_sell_stack with
    /// the quest names when a quest uses it); one quest item, type 0x11 with s_msg_quest_item_sell. Else
    /// <see cref="SellItemConfirmedStep"/> (uimessagebox.cpp:670).
    /// </summary>
    void ShowSellDialog(Item item)
    {
        int count = (int)item.Count;
        bool quest = QuestLinks(item).Count != 0;
        if (count > 1 || quest)
        {
            var t = Model.Tables;
            int type;
            string text;
            if (count > 1)
            {
                type = 0x12;
                text = quest ? Ms2.Quest.ClientFormat.Format(t.Common("s_msg_quest_item_sell_stack") ?? "", QuestNames(item)) : t.Common("s_msg_item_sell") ?? "";
            }
            else
            {
                type = 0x11;
                text = Ms2.Quest.ClientFormat.Format(t.Common("s_msg_quest_item_sell") ?? "", QuestNames(item));
            }
            var box = MessageBoxQueue.Create(type, text, null, SellBox);
            box.ItemUid = item.Uid;
            box.Title = t.Common(0x460);
            box.SetButtonLabelIds(0x47e, 0x476, 0);
            box.SetItemEntry(item, new ItemTooltip(Model, 0).Name(item), 1, count, count, (int)SellPriceOf(item), 1, t.Items.TextColor);
            ShowBox(box);
        }
        else
        {
            SellItemConfirmedStep(item, count);
        }
    }

    /// <summary>
    /// SellItem (@0x1419f8920, uimessagebox.cpp:670): asks once more (box 0x11, tag "sellconfirm,&lt;count&gt;", message 0x28c,
    /// buttons 0x47e/0x476) when rarity &gt; 3 (GMS2 @0x140dc8800: rarity 3 or more), skin item, or sellPrice * count &gt;= ShopSellConfirmPrice; otherwise calls
    /// RequestSellItem directly.
    /// </summary>
    void SellItemConfirmedStep(Item item, int count)
    {
        if (item == null || Model == null) return;
        if (AsksToSell(item, count))
        {
            var box = MessageBoxQueue.Create(0x11, Model.Tables.Common(0x28c), null, $"{SellConfirmBox},{count}");
            box.ItemUid = item.Uid;
            var copy = Item.Create(Model.Tables.Items, item.ItemId, item.Rarity);
            if (copy != null)
            {
                copy.Rarity = item.Rarity;
                copy.Count = (uint)Math.Max(count, 0);
                copy.Uid = item.Uid;
                copy.Record = item.Record;
                box.SetItemEntry(copy, new ItemTooltip(Model, 0).Name(copy), 1, 0, -1, -1, 1, Model.Tables.Items.TextColor);
            }
            box.SetButtonLabelIds(0x47e, 0x476, 0);
            ShowBox(box);
        }
        else
        {
            Shop()?.RequestSellItem(item, count);
        }
    }

    bool AsksToSell(Item item, int count) =>
        item.Rarity > (Shop()?.IsGms2 == true ? 2 : 3) || item.Data.HasSkinType || SellPriceOf(item) * count >= Model.Tables.ShopSellConfirmPrice;

    /// <summary>What a window that has the amount on itself asks before it sells: the texts of the boxes the client shows for this item
    /// (a quest needs it; it is rare or worth much), null when it sells without one.</summary>
    public string SellQuestion(Item item, int count)
    {
        if (item == null || Model == null) return null;
        string text = null;
        if (QuestLinks(item).Count != 0)
            text = Ms2.Quest.ClientFormat.Format(Model.Tables.Common(item.Count > 1 ? "s_msg_quest_item_sell_stack" : "s_msg_quest_item_sell") ?? "", QuestNames(item));
        if (!AsksToSell(item, count)) return text;
        string sure = Model.Tables.Common(0x28c) ?? "";
        return string.IsNullOrEmpty(text) ? sure : text + "\n" + sure;
    }

    /// <summary>What a shop pays for one piece.</summary>
    public long SellPrice(Item item) => item == null || Model == null ? 0 : SellPriceOf(item);

    /// <summary>Sells some of an item after the window's own question, with the checks of the client's boxes.</summary>
    public bool SellNow(long uid, int count)
    {
        if (uid == 0 || count <= 0 || FindItem(uid) is not { } item || !IsItemCountValid(uid, count)) return false;
        return Shop() is { } shop && shop.CanSellItem(item) && shop.RequestSellItem(item, count);
    }

    /// <summary>The click sells this item without any question: one plain cheap piece, or an item with a time limit
    /// (<see cref="TrySellItem"/>, <see cref="ShowSellDialog"/>).</summary>
    public bool SellsUnasked(Item item) => item != null && Model != null
        && (ShiftHeld() || ItemTradeRules.HasPeriod(item) || item.Count <= 1 && QuestLinks(item).Count == 0 && !AsksToSell(item, 1));

    /// <summary>FUN_141a002b0 (uimessagebox.cpp:2390; the sell, sell confirm and drop boxes' yes): uid 0 passes; otherwise
    /// 1 &lt;= count &lt;= item.Count, else notice 0xee formatted with (1, have) and returns false.</summary>
    public bool IsItemCountValid(long uid, int count)
    {
        if (Model == null) return false;
        if (uid != 0 && FindItem(uid) is { } item && (count <= 0 || count > (int)item.Count))
        {
            NoticeText?.Invoke(Ms2.Quest.ClientFormat.Format(Model.Tables.Common(0xee), 1, item.Count));
            return false;
        }
        return true;
    }

    /// <summary>UIMessageBox::HandleSellButton (@0x1419fe830, uimessagebox.cpp:2024): after validation, calls SellItem.</summary>
    public void SellCountStep(long uid, int count)
    {
        if (FindItem(uid) is { } item) SellItemConfirmedStep(item, count);
    }

    /// <summary>UIMessageBox::HandleSellConfirmButton (@0x1419fea00, uimessagebox.cpp:2070): after validation, sends sell.</summary>
    public void SellConfirmStep(long uid, int count)
    {
        if (FindItem(uid) is { } item) Shop()?.RequestSellItem(item, count);
    }

    /// <summary>The common string ids the equip checks show (commonstringtable.cpp:1841).</summary>
    public const string InvalidCodiSlotKey = "s_item_err_Invalid_slot_codi", InvalidSlotKey = "s_item_err_Invalid_slot";
    public const string LowLevelKey = "s_item_err_puton_low_level", ExpiredKey = "s_item_err_puton_expired", GenderKey = "s_err_gender",
        EquipJobKey = "s_item_err_puton_job", DisabledJobKey = "s_item_err_disable_job";

    /// <summary>The global inventory's equip request (<see cref="InventoryEquip"/>) over this dialog's view, wearer, boxes and
    /// notices, read at each call.</summary>
    InventoryEquip Equip => equip ??= new InventoryEquip
    {
        Model = () => Model, View = () => View, Wearer = () => Wearer?.Invoke(), LocalPlayerDead = () => LocalPlayerDead(),
        PlayerItemUse = () => PlayerItemUse?.Invoke(),
        SystemNotice = key => SystemNotice?.Invoke(key), ShowBox = box => ShowBox(box),
        SystemNoticeId = id => NoticeText?.Invoke(Model?.Tables.Common(id) ?? ""),
        WarningSound = key => WarningSound?.Invoke(key), ItemSound = item => ItemSound?.Invoke(item),
        SurvivalRefused = id => SurvivalRefused(id),
    };
    InventoryEquip equip;

    /// <summary>Unk_Inventory::RequestEquipItem(item, slot, layer, skipBinding) (inventory.cpp:1236):
    /// <see cref="InventoryEquip.RequestEquipItem"/>.</summary>
    int RequestEquip(Item item, int slot, int layer, bool skipBinding = false) => Equip.RequestEquipItem(item, slot, layer, skipBinding);

    /// <summary>CanEquipItem (inventory.cpp:1418): <see cref="InventoryEquip.CanEquipItem"/>.</summary>
    public bool CanEquipItem(Item item, int slot, int layer) => Equip.CanEquipItem(item, slot, layer);

    /// <summary>RequestEquipItem(item, slot, layer, 0): <see cref="RequestEquip"/>.</summary>
    public void RequestEquipItem(Item item, int slot, int layer) { if (Model != null && View != null) RequestEquip(item, slot, layer); }

    /// <summary>InvenSlot::GetItemUid of a slot of the shown tab.</summary>
    public long? InvenSlotUid(string name) => SlotIndexOf(name) is int i and >= 0 ? ShownItemAt(i)?.Uid ?? 0 : null;

    /// <summary>FindItemByUid over the view (<see cref="InventoryView.FindByUid"/>).</summary>
    public Item FindItem(long uid) => FindItem(View, Model?.Tables.Items, uid);

    /// <summary>CItemTransfer::HasBindingRule (itemsocketsystemutil.cpp:2788, rule &amp; 8) and no binding (HasBinding, :2795): the
    /// client asks first, box 17 / 0x11, and sends only on its confirm.</summary>
    internal static bool NeedsBindConfirm(Item item) => item.Record?.Transfer is { } t && (t.Rule & 8) != 0 && !t.HasBinding;

    /// <summary>The bind boxes' tags (s_useBindEquipItem inventory.cpp:196, s_strUseBindFuncItem
    /// unit_140d1ae30_itemfunctiondispatch.cpp:304), which UIMessageBox::HandlePlainTag answers (uimessagebox.cpp:1052-1061).</summary>
    public const string BindOnEquipBox = "useBindEquipItem", BindOnUseBox = "useBindFuncItem";

    void ShowCommonBox(string key) => ShowBox(MessageBoxQueue.Create(0, Model.Tables.Common(key) ?? "", null, ""));

    /// <summary>The message box text GetStringCommon(0x2a1) (commonstringtable.cpp:2289).</summary>
    public const string ExpiredItemsKey = "s_msg_item_remove_expired_item_in_inventory";

    /// <summary>"OnClickSort" (:836-857): the view's checks; with expired items, FUN_140d73e40(1, 0x2a1): a type-1 box with
    /// OnSortConfirm as callback, SetButtonPreset(1), FUN_141a024a0 (Enter does not answer it), modaless, shown (FUN_140d73c60).</summary>
    void OnClickSort()
    {
        if (View == null || View.ClickSort() != InventoryView.SortClick.Confirm) return;
        var box = MessageBoxQueue.Create(1, MessageBoxData.CommonByKey(ExpiredItemsKey) ?? "", null, "");
        box.Callback = (result, _) => { View?.OnSortConfirm(result); return true; };
        box.SetButtonPreset(1);
        box.EnterAllowed = false;
        box.Modaless = true;
        ShowBox(box);
    }

    /// <summary>FUN_140d73c60: the box goes to the message box queue (FUN_14151f150).</summary>
    public Action<MessageBoxData> ShowBox = MessageBoxQueue.Show;

    // ---- IInventoryBinding: the view's calls into the movie -------------------------------------------------------------

    void IInventoryBinding.initData(int tabButtonIndex, bool devMode)
    {
        if (Native != null) Native.Start(tabButtonIndex, devMode);
        else Host.Invoke("initData", tabButtonIndex, devMode);
    }

    void IInventoryBinding.updateButtonState(InventoryButtonState state) => UpdateButtonState();

    /// <summary>FUN_14199bc00: setNew(button, bNew).</summary>
    void IInventoryBinding.setNew(int buttonIndex, bool bNew)
    {
        if (Native != null) Native.SetTabNew(buttonIndex, bNew);
        else Host.Invoke("setNew", buttonIndex, bNew);
    }

    /// <summary>UpdateExpandLabel @0x14199c0d0: m_expand's text (ASLabel FUN_1422e4a50), then vfunc_24(true): invalidate, validateNow.</summary>
    void IInventoryBinding.m_expand(string text)
    {
        if (Native != null) { Native.SetExpandText(text); return; }
        if (Host.Child("m_expand") is not { } l) return;
        Host.Set(l, "text", text);
        Host.Invoke(l, "invalidate");
        Host.Invoke(l, "validateNow");
    }

    /// <summary>FUN_14199ba10: the search text cleared (m_1d8), the bag made again with GetSlotCount(m_194) slots (CreateSlotBag), m_itemBagEx's dataProvider
    /// its slot names (GetSlotNames, ASCoreList::vfunc_25), then invalidate + validateNow.</summary>
    void IInventoryBinding.bindSlotBag(int tab, IReadOnlyList<BagCell> cells)
    {
        moves?.Reconcile(View);
        object list = Native == null ? SlotList() : null;
        if (Native == null && list == null) return;
        if (!keepSearchOnRebuild) searchText = "";
        slotCount = cells.Count;
        if (Native != null) { Native.SetSlots(slotCount); return; }
        if (Host.Child("m_itemBagEx") == null)
        {
            // GMS2 movie (uiinventorydialog.gfx): m_itemBag is an ItemBag (TileCacheList) whose bagId setter runs update(), i.e.
            // dataProvider = GameDataModel.getBagSlotBindings(bagId): it asks for the names, no dataProvider is passed. The same
            // bagId path the KMS enchant, lock and merge dialogs use (ItemEnchantDialogController.BindEnchantable). The bag id is
            // GetTypeName, inferred: the GMS2 C++ is not in the tree.
            Host.Set(list, "bagId", BagName);
            Host.Invoke(list, "invalidate");
            Host.Invoke(list, "validateNow");
            return;
        }
        Host.Set(list, "dataProvider", DataProvider(Enumerable.Range(0, slotCount).Select(i => (object)SlotName(i))));
        Host.Invoke(list, "invalidate");
        Host.Invoke(list, "validateNow");
    }

    /// <summary>The slot list: KMS m_itemBagEx (a TileList), else the GMS2 movie's m_itemBag (an ItemBag).</summary>
    object SlotList() => Host.Child("m_itemBagEx") ?? Host.Child("m_itemBag");

    /// <summary>InventorySlotBag::RefreshSlotForItem: the slot's binding pushed again (DragSlot::vfunc_10, PushBinding).</summary>
    void IInventoryBinding.refreshSlot(int tab, int slot, BagCell cell)
    {
        moves?.Reconcile(View);
        PushSlot(slot);
    }

    public static string SlotName(int i) => BagName + "." + i;

    /// <summary>
    /// The slot "InventoryDialog.&lt;i&gt;" of the shown tab: InvenSlot::vfunc_8 (invenslot.cpp:1592): null for an empty
    /// cell, an unknown item or no local player; else an ASSlot(2) object built by ASSlot::FUN_1409c3860 with flags 0x1c01f
    /// and updateIconSearchOn (FUN_14140c180, <see cref="SearchOn"/>). Other names go to the base (the item slot table).
    /// </summary>
    public override object GetBinding(string name)
    {
        if (!name.StartsWith(BagName + ".", StringComparison.Ordinal) || !int.TryParse(name.AsSpan(BagName.Length + 1), out int i))
            return base.GetBinding(name);
        return BuildSlot(i, true);
    }

    /// <summary>The binding of bag slot <paramref name="name"/> for a reader of its own (test hooks): the drawn quest marks stay as they are.</summary>
    public object GetBindingUnrecorded(string name) =>
        name != null && name.StartsWith(BagName + ".", StringComparison.Ordinal) && int.TryParse(name.AsSpan(BagName.Length + 1), out int i) ? BuildSlot(i, false) : null;

    /// <summary>
    /// The binding of slot <paramref name="i"/>. <paramref name="record"/> notes the quest mark it drew for OnQuestChanged,
    /// which only the host's draw may do: a caller that reads the binding for its own use leaves the drawn marks as they are.
    /// </summary>
    public object BuildSlot(int i, bool record)
    {
        var slot = new List<(string, object)>();
        return BuildSlotMembers(i, record, slot) ? Host.Obj(slot.ToArray()) : null;
    }

    /// <summary>The members of <see cref="BuildSlot"/>'s object added to <paramref name="slot"/>; false = the slot shows no item.</summary>
    public bool BuildSlotMembers(int i, bool record, List<(string, object)> slot)
    {
        if (i < 0 || i >= slotCount) return false;
        if (record) SetQuestMark(i, NoMark);
        if (ShownItemAt(i) is not { } e || Model == null || !Model.HasLocalPlayer) return false;
        var item = ToItem(e, Model.Tables.Items);
        if (item == null) return false;
        if (!ItemSlot.Build(slot, item, true, SlotFlags, Model, Model.ItemSlotSources, out int mark)) return false;
        if (record) SetQuestMark(i, mark);
        slot.Add(("updateIconSearchOn", SearchOn(item)));
        return true;
    }

    /// <summary>
    /// The slot "InventoryDialog.&lt;i&gt;"'s tooltip through NotifyDragSlot::GetSlotTooltip: null for another name or a slot
    /// past the bag; an empty object when the slot gives none (GetSlotTooltip makes the object before asking the slot).
    /// </summary>
    public override IDictionary<string, object> GetSlotTooltip(string name)
    {
        if (!name.StartsWith(BagName + ".", StringComparison.Ordinal) || !int.TryParse(name.AsSpan(BagName.Length + 1), out int i))
            return base.GetSlotTooltip(name);
        if (i < 0 || i >= slotCount) return null;
        return SlotTooltip(i) ?? new AsTooltip();
    }

    /// <summary>MyPC::FUN_14152e2f0 (WornEquipment.ForCompare): the worn item <paramref name="item"/> is compared with in a
    /// tooltip; null when none.</summary>
    public Item WornCompare(Item item) =>
        item == null || Model == null ? null
        : WornEquipment.Of(Wearer?.Invoke(), Model.Tables.Items)?.ForCompare(item, Model.Tables.ItemModels, ShiftHeld());

    /// <summary>s_strChangeDagger (invenslot.cpp, petslot.cpp): the system sound of a dagger's or thrown star's tooltip that
    /// Shift compares with the left hand.</summary>
    public const string ChangeDaggerSound = "Change_Dagger";

    /// <summary>
    /// The swap sound of a bag slot's tooltip (InvenSlot invenslot.cpp:1572-1580, PetSlot petslot.cpp:326-333): with Shift
    /// held and a dual-wield weapon in the slot, when the item it is compared with (<paramref name="worn"/>) is the left
    /// hand's top item the player can use (PC::FUN_141655e10(4), PC::CanUseItem).
    /// </summary>
    public void PlayDaggerSwap(Item item, Item worn)
    {
        if (worn == null || Model == null || !WornEquipment.IsDualWieldWeapon(item?.Data) || !ShiftHeld()) return;
        var record = Wearer?.Invoke();
        long now = Now;
        bool CanUse(Item w) => ItemLevels.Usable(w, now) && (record?.CodiActive == true || record?.Outfit2?.Any(o => o.Uid == w.Uid) != true);
        if (WornEquipment.Of(record, Model.Tables.Items)?.TopUsable(4, CanUse)?.Uid == worn.Uid) UiSound.Play(ChangeDaggerSound);
    }

    /// <summary>
    /// InvenSlot::vfunc_0 (ITooltip, invenslot.cpp:1507): none for an empty cell, an unknown item or no local player. A
    /// GMS2 skill book shows the skill it teaches beside it (invenslot.cpp:1752, <see cref="ItemTooltip.FillSkillBook"/>). An
    /// ItemExchangeScroll item shows its exchange result instead (<see cref="ExchangeScrollTooltip"/>). Else the
    /// worn item it is compared with (FUN_14140c030: MyPC::FUN_14152e2f0); none when that is the item itself. ASTooltip(the
    /// player, 0x80, 2).FUN_1409e13a0(worn, item), then SetEnablePutonBoth("", vfunc_22) and, the slot being enabled (the
    /// ctor's SetEnabled(true), invenslot.cpp:630), SetEnablePreviewBoth(none, item). Use mode 2 (an item the open
    /// shop buys) sets the sell cursor (8) first, <see cref="SetCursor"/>. Between the two, <see cref="PlayDaggerSwap"/>
    /// (:1572-1580). The use mode 2 customizeColor clearing needs an open dialog and is not here.
    /// </summary>
    AsTooltip SlotTooltip(int i)
    {
        if (ShownItemAt(i) is not { } e || Model == null || !Model.HasLocalPlayer) return null;
        var item = ToItem(e, Model.Tables.Items);
        if (item == null) return null;
        if (UseMode(item, true) == 2) SetCursor?.Invoke(SellCursor);     // an item the open shop buys: the sell cursor
        if (item.Data.IsGms2SkillBook)
        {
            var wearer = Wearer?.Invoke();
            var book = NewTooltip(0x80, wearer, WornEquipment.Of(wearer, Model.Tables.Items));
            return book.FillSkillBook(item) ? book.Data : null;
        }
        if (item.Data.FunctionName == "ItemExchangeScroll") return ExchangeScrollTooltip(item);
        var record = Wearer?.Invoke();
        var equipment = WornEquipment.Of(record, Model.Tables.Items);
        var worn = equipment?.ForCompare(item, Model.Tables.ItemModels, ShiftHeld());
        if (worn != null && worn.Uid == item.Uid) return null;
        var tip = NewTooltip(0x80, record, equipment);
        if (!tip.FillCompare(worn, item)) return null;
        tip.SetEnablePutonBoth("", UseHint(item));
        PlayDaggerSwap(item, worn);
        tip.SetEnablePreviewBoth(null, item);
        return tip.Data;
    }

    /// <summary>ASTooltip(the player, flags, 2) with the owner's wear and count sources.</summary>
    ItemTooltip NewTooltip(int flags, PcInfo record, WornEquipment equipment)
    {
        Skills.SlotWorld world = null;                                    // built once per hover, on the first count
        return new ItemTooltip(Model, flags)
        {
            Owner = record != null ? (record.CharacterId, record.Name) : null,
            Localize = Localize,
            OwnerWearsUid = uid => equipment?.Wears(uid) == true,
            OwnerEquipment = equipment,
            OwnerGender = record?.Gender ?? 2,
            ShiftHeld = ShiftHeld,
            OwnedCount = id => (world ??= SlotWorld?.Invoke())?.CountById(id) ?? 0,
        };
    }

    /// <summary>
    /// The ItemExchangeScroll branch of InvenSlot::vfunc_0 (invenslot.cpp:1523-1553), <see cref="ItemTooltip.ExchangeScroll"/>
    /// with the wearer as the owner of the 0x800 tooltip. None without a row or when the result item is unknown.
    /// </summary>
    AsTooltip ExchangeScrollTooltip(Item scroll) => ItemTooltip.ExchangeScroll(Model, scroll, () =>
    {
        var record = Wearer?.Invoke();
        return NewTooltip(0x800, record, WornEquipment.Of(record, Model.Tables.Items));
    });

    /// <summary>
    /// FUN_14140d3e0 (invenslot.cpp:1957) with the hint flag. Its first branches follow the head of DAT_143af2258, the open
    /// dialogs that register there (UIDialog m_164: the shop, trade, item break, item lock and the like). Ported: the item
    /// lock dialog (0x4f08: 10 when CanBeItemLocked, else 0 for the hint and 10 for the click), the shop and the bank (as
    /// the trade dialog below), and the trade dialog (0x4e83): mode 1 when the item can be traded (FUN_140633e40), else 0 for the hint and 1 for
    /// the click (TryAddToTrade then says why). With no ported dialog at the head only the last part runs: 15 for a UGC
    /// item whose look state is 2 (CItem::FUN_140525fc0, CUgcItemLook::FUN_140893520), 6 an equipment item
    /// (CItemData::FUN_14053cbc0), 7 a quick slot item (FUN_14053e460), 12 a gem, else 0.
    /// The head is <see cref="UiModel.OpenDialogHead"/>, the dialog opened or raised last of those that register (UIDialog m_164). The
    /// mode 4 test is FUN_14140d350 (invenslot.cpp:1938, <see cref="FittingDollCanEquip"/>): 4 when the doll takes the item, else 0 for the hint and 4 for the click.
    /// </summary>
    internal int UseMode(Item item, bool hint)
    {
        int head = HeadDialog();
        if (head == TradeBook.DialogId)
            return CanTradeItem(item, out _) ? 1 : hint ? 0 : 1;
        if (head == Ms2.Ui.Shop.ShopController.UiId)
            return ItemTradeRules.CanSellToShop(item, GemData, Now) ? 2 : hint ? 0 : 2;
        if (head == StoreDialogController.UiId || head == ObjectStoreDialogController.UiId)     // 0x4e47 and 0x4e78 (invenslot.cpp:1974)
            return BankAllowed(item) ? 3 : hint ? 0 : 3;
        if (head == FittingDollDialogController.UiId)
            return FittingDollCanEquip(item) ? 4 : hint ? 0 : 4;
        if (head == ItemBreakDialogController.UiId || head == ItemBreakDialogController.DonationUiId)
            return BreakCanBreak(item) ? 8 : hint ? 0 : 8;
        if (head == ItemLockDialogController.UiId)       // 0x4f08: CanBeItemLocked ? 10 : hint ? 0 : 10
            return ItemLockDialogController.CanBeItemLocked(item.Record, item.Data) ? 10 : hint ? 0 : 10;
        // 0x4f3d (invenslot.cpp:2024): 17 for the click and for a hint the dialog accepts; a refused hint falls through
        if (head == ItemMergeRevertDialogController.UiId && (!hint || RevertCheck(item) == ItemMergeRevertDialogController.CheckOk))
            return 17;
        if (head == ItemExtractionScrollDialogController.UiId) return 18;     // 0x4f49 (invenslot.cpp:1998)
        // 0x4e97 (:2002-2008): 11 for the click; for a hint only when FUN_140633b80 (the listing test, no reason) holds and the
        // register page is selected (IsRegisterPageSelected)
        if (head == BlackMarketDialogController.UiId)
            return ItemTradeRules.CanRegisterToBlackMarket(item, GemData, Now, out _) && BlackMarketRegisterPageSelected() ? 11 : hint ? 0 : 11;
        // 0x4eec (:2009-2015): 13 for a score item that is not an empty custom score, else 0 for the hint and 13 for the click
        if (head == PlayInstrumentDialogController.UiId)
            return item.Data.IsScoreItem && !PlayInstrumentDialogController.IsEmptyCustomScore(item) ? 13 : hint ? 0 : 13;
        // 0x4f38, the pet dialog (:2015-2021): 16 for a pet item, else 14 while the pet inventory has slots
        if (head == PetDialogId && item.Data.IsPetItem) return 16;
        if (head == PetDialogId && PetBagSlots() > 0) return 14;
        // 0x2711 (:2032-2039): 5 for an equip item with a skin on the codi tab (1) of the open dialog, feature 0x8e
        if (head == MyInfoDialogId && Feature(0x8e) && item.Data.Type == 1 && item.Data.HasSkinType && FindMyInfoDialog?.Invoke() is { Tab: 1 }) return 5;
        var d = item.Data;
        if (item.Record is { HasUgc: true, Ugc.State: 2 }) return 15;
        if (d.Type == 1) return 6;
        if (d.IsQuickSlotUsable) return 7;
        if (d.IsGemItem) return 12;
        return 0;
    }

    /// <summary>The open window that the bag's items go to (<see cref="UseMode"/>), by its dialog id; 0 while there is none.</summary>
    public int ItemsGoTo => HeadDialog() is var head && (head == TradeBook.DialogId || head == Ms2.Ui.Shop.ShopController.UiId
        || head == StoreDialogController.UiId || head == ObjectStoreDialogController.UiId || head == FittingDollDialogController.UiId
        || head == ItemBreakDialogController.UiId || head == ItemBreakDialogController.DonationUiId || head == ItemLockDialogController.UiId
        || head == ItemMergeRevertDialogController.UiId || head == ItemExtractionScrollDialogController.UiId || head == BlackMarketDialogController.UiId
        || head == PlayInstrumentDialogController.UiId || head == PetDialogId) ? head : 0;

    /// <summary>
    /// InvenSlot::vfunc_22 (@0x14140b030): the use mode's right-click hint. Mode 6: with feature 0x8e and a skin item
    /// s_msg_rclick_puton_equip_to_coditab, then, when action 0x4940d has a key (CKeyTable::GetActionKeyName(0x4940d, 0)),
    /// a line s_msg_rclick_puton_equip_to_skintab_with_key with it; else s_msg_rclick_puton_equip (0x751). Mode 7:
    /// s_msg_rclick_puton_qslot (0x75a). Mode 1 (the trade dialog): GetStringCommon(0x74f). Modes 2 to 5, 8 to 11, 13, 17 and 18: their common string, shown only when <see cref="UseMode"/> gives the mode for the hint (mode 4: when the doll takes the item); the rest "".
    /// </summary>
    string UseHint(Item item)
    {
        string Common(string key) => Model.Tables.Common(key) ?? "";
        switch (UseMode(item, true))
        {
            case 1:
                return Model.Tables.Common(0x74f);
            case 2:
                return Model.Tables.Common(0x755);
            case 6:
                if (Feature(0x8e) && item.Data.HasSkinType)
                {
                    string text = Common("s_msg_rclick_puton_equip_to_coditab");
                    var keys = Model.Keys;
                    string key = keys.GetKeyName(keys.FindKeyByActionAndPriority(SkinPutOnAction, 0));
                    if (key.Length != 0) text += "\n" + Ms2.Quest.ClientFormat.Format(Common("s_msg_rclick_puton_equip_to_skintab_with_key"), key);
                    return text;
                }
                return Common("s_msg_rclick_puton_equip");
            case 7:
                return Common("s_msg_rclick_puton_qslot");
            case 3: return Model.Tables.Common(0x753);
            case 4: return Model.Tables.Common(0x75b);
            case 5: return Common("s_msg_rclick_puton_equip_to_skintab");
            case 8: case 9: case 10: return Model.Tables.Common(0x75f);
            case 11: return Model.Tables.Common(0x760);
            case 13: return Model.Tables.Common(0x761);
            case 17: return Common("s_msg_rclick_item_merge_revert");
            case 18: return Common("s_msg_rclick_item_extraction");
        }
        return "";
    }

    /// <summary>The flags InvenSlot::vfunc_8 builds its slot with.</summary>
    public const int SlotFlags = 0x1c01f;

    /// <summary>A bag item (the parsed CItem::ReadFromStream record) as the slot's CItem: its data, rarity, count, bag slot,
    /// uid, new flag and expiry; the parts the record parse does not keep yet (enchant, lock) stay 0.</summary>
    public static Item ToItem(EquipItem e, ItemDataTable table)
    {
        var item = Item.Create(table, e.Id, e.Rarity);
        if (item == null) return null;
        item.Rarity = e.Rarity;
        item.Count = (uint)Math.Max(e.Amount, 0);
        item.Slot = e.InventorySlot;
        item.Uid = e.Uid;
        item.IsNew = e.IsNew;
        item.ExpiryTime = e.ExpiryTime;
        item.LockState = e.LockState;
        item.UnlockTime = e.UnlockTime;
        item.EnchantLevel = e.Enchant.Level;
        item.UnlimitedEnchantLevel = e.LimitBreak.Level;
        item.Record = e;
        return item;
    }

    /// <summary>The names of the bag built last.</summary>
    public override IEnumerable<string> GetBagSlotBindings(string bag) =>
        bag == BagName ? Enumerable.Range(0, slotCount).Select(SlotName) : Array.Empty<string>();
}

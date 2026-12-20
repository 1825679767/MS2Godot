using System.Globalization;
using Ms2.Avm2;
using Ms2.Formats.Text;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Quest;
using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>
/// The pet window (uipetsystemdialog): UIPetSystemDialog (0x4f38, uipetsystemdialog.cpp), a plain dialog with the tab bar of
/// its pages. vfunc_65 (@0x140e735e0) builds the tabs, the CAtlMap m_198 walked in key order: petInfo (TabContentsPetInfo,
/// label 0xccd); compose (0xcce, FUN_140e74be0: own, feature 0x8d), evolution (0xccf, FUN_140e74ee0: own, feature 0xeb),
/// remakeOption (0xcd1, FUN_140e74df0: own, feature 0x9a) and collect (0xcd0, FUN_140e74d00: own, feature 0x8d); a tab the
/// check refuses is null and left out of the bar. OnLoadComplete (@0x140e73db0) pushes one bar row per tab ({label, frame}),
/// selects GetCollectTabIndex and hides the web guide button; the movie's onChangeTab then calls OnRemoveTab and OnChangeTab(frame, the tab's root), which ShowTab
/// (@0x140e74970) gives the page of that name. vfunc_28 (@0x140e74120) tries the page's callbacks before those two.
/// <see cref="OtherPetSystemDialogController"/> is the same window on another player's pet (vfunc_84 0).
/// </summary>
public partial class PetSystemDialogController : UiController, IPetEquipSlotOwner
{
    public override string Movie => "uipetsystemdialog";
    protected override bool TweenEnabled => true;   // UIPetSystemDialog ctor: SetTweenEnabled(1) (uipetsystemdialog.cpp:81)
    protected override string EntityMethod => "alignment";     // Dialog's public method (onChangeTab is private)
    public override string TypeName => "PetSystemDialog";
    /// <summary>UIPetSystemDialog::vfunc_82 (@0x140e74420, uipetsystemdialog.cpp:203): current page's vfunc_8, -1 without one.</summary>
    public override int GuideSubIndex => page?.TabSubIndex ?? -1;
    public const int UiId = 0x4f38;
    /// <summary>UIDialog m_164 = 1: registers in s_openDialogs.</summary>
    public override int ListedType => UiId;

    /// <summary>The petInfo tab: its frame and the common string id of its label (GetStringCommon(0xccd)).</summary>
    public const string InfoFrame = "petInfo";
    public const int InfoLabelId = 0xccd;

    /// <summary>vfunc_84: 1 the local player's pet (nPet 1), 0 another player's.</summary>
    protected virtual int PetKind => 1;
    public bool Own => PetKind != 0;

    /// <summary>vfunc_85: the pet item of the window (own: Inventory.FindItemByUid(CPetManager's summoned uid)).</summary>
    public Func<Item> Pet = () => null;
    /// <summary>GetPetInfo: own the pet manager's info (CPetManager m_info), else none.</summary>
    public Func<PetIdentity> Info = () => null;
    public Func<IOutPacket, bool> Send = _ => false;
    /// <summary>MyPC::SendRequestPet (unsummon) with the pet's uid (EquipSlot vfunc_13 / vfunc_14).</summary>
    public Action<long> Unsummon = _ => { };
    /// <summary>MyPC::FUN_14152b2d0 with a bag item's uid dropped on the pet slot (EquipSlot vfunc_18).</summary>
    public Action<long> Summon = _ => { };
    /// <summary>UIItemGetOptionDialog (0x4e6c) SetMode(0) then OpenDialog.</summary>
    public Action OpenItemGetOption = () => { };
    /// <summary>OpenDialog(0x4ef4), the auto item use options (UIItemAutoUseOptionDialog); false when it did not open.</summary>
    public Func<bool> OpenAutoItemUse = () => false;
    /// <summary>FUN_140cbe1c0(0x4ef4) found and shown (vfunc_55() == 0 / FUN_141924630): the auto item use dialog is open.</summary>
    public Func<bool> AutoItemUseOpen = () => false;
    /// <summary>UIItemAutoUseOptionDialog::FUN_140f4fc40: a pet bag item goes in the open dialog's rows.</summary>
    public Action<Item> AutoItemUseAdd = _ => { };
    /// <summary>FUN_14151f200: the shown box closes and the queue shows its next one.</summary>
    public Action NextBox = MessageBoxQueue.Next;
    public Action<MessageBoxData> ShowBox = MessageBoxQueue.Show;
    public Func<MessageBoxData, string> InputText = box => MessageBoxQueue.Layer?.InputText(box) ?? "";
    public Action<string> UpdateBoxError = text => MessageBoxQueue.Layer?.UpdateErrorMessage(text);
    /// <summary>CommonString GetChecker; null: the rename keeps the box (the client returns true without a checker).</summary>
    public BanTextChecker Checker;

    /// <summary>GetPetManager()->GetCountByKey: the collected count (grade) of a pet id, 0 when none.</summary>
    public Func<int, int> CollectCount = _ => 0;
    /// <summary>CFieldMetaTable::GetPetFields (fieldmetatable.cpp:389): the fields a pet is found in, in table order.</summary>
    public Func<uint, IEnumerable<uint>> PetFields = _ => Array.Empty<uint>();
    /// <summary>CGameEventValueBattlePetSpawn::GetFields (@0x140426bc0, gameeventvalue.cpp:1139): the active battle pet spawn
    /// event fields for a pet, in insertion order.</summary>
    public Func<uint, IEnumerable<uint>> EventPetFields = _ => Array.Empty<uint>();
    /// <summary>The tooltip's map test (tabcontentspetcollect.cpp:396-410): the field has a map row with its map search flag on and
    /// the world map has a tile for the field or its outdoor field (GetParentField, FindMapTileByKey).</summary>
    public Func<uint, bool> FieldOnWorldMap = _ => false;
    /// <summary>FindNpcData(pet id) finds the npc (a pet without one is left out of the collect lists).</summary>
    public Func<uint, bool> NpcKnown = _ => true;
    /// <summary>Unk_Inventory::GetItemUidsInCategory(tab) then FindItemByUid: the tab's items in slot order.</summary>
    public Func<int, IEnumerable<Item>> TabItems = _ => Array.Empty<Item>();
    /// <summary>Unk_Inventory::FindItemByUid.</summary>
    public Func<long, Item> FindItem = _ => null;
    /// <summary>Unk_Inventory::GetSlotCount(tab): base slots + extra slots.</summary>
    public Func<int, int> TabSlotCount = _ => 0;
    /// <summary>CPetManager::GetSummonUid: the summoned pet's item uid, 0 when none.</summary>
    public Func<long> SummonUid = () => 0;
    /// <summary>PC::FUN_141663a20: today's pet compose count of the local player (ResponsePet 0xc).</summary>
    public Func<int> FusionCount = () => 0;
    /// <summary>GetServerTime.</summary>
    public Func<long> ServerTime = () => DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    /// <summary>FUN_1412752d0(key, 1): the common string's system notice.</summary>
    public Action<string> Notice = _ => { };
    /// <summary>PlaySystemSound(name, "").</summary>
    public Action<string> SystemSound = _ => { };
    /// <summary>FUN_141276f80: a chat command (Unk_CommandChat kind 0) sent as the player's chat.</summary>
    public Action<string> ChatCommand = _ => { };
    /// <summary>The evolution's follow-up (OnEvolutionSuccess @0x140ac9520): UIInventoryDialog::RefreshItemSlot of the pet, then
    /// PC::SetPetItem when the player's pet item is this pet.</summary>
    public Action<long> PetEvolved = _ => { };
    /// <summary>The remade pet applied (TabContentsPetRemakeOption::ApplyRemadeItem, tabcontentspetremakeoption.cpp:1216-1220):
    /// the own equipment's refresh flag (CEquipment::FUN_1411e7660, m_54) and the MyInfo dialog's (0x2711) MarkDirty.</summary>
    public Action RemadeApplied = () => { };
    /// <summary>CInputKeyHandler::IsDebugMode (the evolution tab's debug buttons); off in the release client.</summary>
    public Func<bool> DebugMode = () => false;
    /// <summary>DAT_143ab2914, the account's GM grade: the remake tab's debug sends need 0x32.</summary>
    public Func<int> GmGrade = () => 0;
    /// <summary>CGameRule::ApplyPetComposeSale (gamerule.cpp:2837): the value itself while the sale rate is 0; the rate is the
    /// "PetComposeSale" game event rule (m_e78, <see cref="GameRuleSales"/>).</summary>
    public Func<long, long> ComposeSale = v => v;
    /// <summary>CGameRule::GetPetComposeSaleRate (gamerule.cpp:2813).</summary>
    public Func<long> ComposeSaleRate = () => 0;
    /// <summary>GetItemCountByTag(tag, rarity) of the inventory (the remake tab's held cost and lock items).</summary>
    public Func<int, int, int> CountByTag = (_, _) => 0;
    /// <summary>The local player's meso; 0 without the HUD.</summary>
    public Func<long> Meso = () => 0;
    /// <summary>The equipment's GetAbilityRate of an ability (0xad the pet remake sale); 0 without the HUD.</summary>
    public Func<int, float> AbilityRate = _ => 0f;
    /// <summary>The game rule's remake sale rate of the item (FUN_140616c50's first rate): CGameRule::FUN_140478cd0, the
    /// "SaleRemake" game event rule of the item's class (<see cref="GameRuleSales.RemakeRateOf"/>).</summary>
    public Func<ItemData, uint> SaleRate = _ => 0;
    /// <summary>FUN_1412a1650: the remade item stored over the inventory's.</summary>
    public Action<Item> Store = _ => { };
    /// <summary>The side popup's word replacement (FUN_141a01a50) of a notice text.</summary>
    public Func<string, string> ReplaceWords = s => s;
    /// <summary>The system notice of a text already formatted (the remake errors).</summary>
    public Action<string> NoticeText = _ => { };
    /// <summary>FUN_1412751b0(text, kind): a chat log line.</summary>
    public Action<string, int> ChatLine = (_, _) => { };
    /// <summary>CContentShutdown::Get (uipetsystemdialog.cpp:337, tabcontentspetcompose.cpp:757,
    /// tabcontentspetevolution.cpp:901, tabcontentspetremakeoption.cpp:945): 0x37 compose, 0x4d remake, 0x67 evolution.</summary>
    public Func<int, bool> IsContentShutdown = _ => false;
    /// <summary>FUN_1418fc760 (uichatballoon.cpp:463, uipetsystemdialog.cpp:172): OnGameExit / OnGameOption callbacks.</summary>
    public Action GameExit = () => { };
    public Action GameOption = () => { };
    /// <summary>FUN_141924680 (uipetsystemdialog.cpp:238): OpenCollectTab opens a closed window with the pending group.</summary>
    public Action RequestOpen;

    readonly List<PetSystemTab> tabs = new();
    readonly Dictionary<string, PetSlotBag> bags = new();
    PetSystemTab page;
    bool closing;
    int collectGroup;                                       // m_180

    public PetSystemDialogController() => tabs.Add(new PetInfoPage(this));

    /// <summary>The tabs of the bar in order (null tabs left out).</summary>
    public IReadOnlyList<PetSystemTab> Tabs => tabs;
    /// <summary>m_188: the page the movie last opened.</summary>
    public PetSystemTab Current => page;
    /// <summary>The info page while it is the current one.</summary>
    public PetInfoPage Page => page as PetInfoPage;
    public PetCollectPage Collect => tabs.OfType<PetCollectPage>().FirstOrDefault();
    public PetComposePage Compose => tabs.OfType<PetComposePage>().FirstOrDefault();
    public PetEvolutionPage Evolution => tabs.OfType<PetEvolutionPage>().FirstOrDefault();
    public PetRemakeOptionPage Remake => tabs.OfType<PetRemakeOptionPage>().FirstOrDefault();
    public bool IsClosing => closing;

    /// <summary>FUN_140e73590(n) (uipetsystemdialog.cpp:91): FUN_1412761e0 on the movie, its mouseChildren and mouseEnabled.</summary>
    public void SetInputEnabled(bool enabled)
    {
        InputEnabled = enabled;
        if (Host?.Entity is not { } r) return;
        Host.Set(r, "mouseChildren", enabled);
        Host.Set(r, "mouseEnabled", enabled);
    }

    /// <summary>The last <see cref="SetInputEnabled"/>.</summary>
    public bool InputEnabled { get; private set; } = true;

    internal string T(string key) => Model?.Tables.Common(key) ?? key;
    internal string Id(int id) => Model?.Tables.Common(id) ?? "";
    internal static string Num(long n) => NumberText.Group(n.ToString(CultureInfo.InvariantCulture));

    /// <summary>GetPetItem(nPet) (tabcontentspetinfo.cpp): the window's pet item.</summary>
    public Item PetItem => Pet?.Invoke();
    /// <summary>HasPetItem: a pet item with a uid above 0.</summary>
    public bool HasPetItem => PetItem is { Uid: > 0 };
    /// <summary>The current page's avatar in its render target (the info page's preview, the collect page's); null without one.</summary>
    public PetPreviewAvatar PreviewAvatar => page?.Avatar;
    /// <summary>Raised when a page drops its avatar (UnloadRenderTarget, m_avatar = 0): the view of it goes.</summary>
    public event Action<PetPreviewAvatar> PreviewDropped;
    internal void DropPreview(PetPreviewAvatar a) { if (a != null) PreviewDropped?.Invoke(a); }

    /// <summary>FUN_140cbda70: the pet's PetDataTable row.</summary>
    public PetData PetRow => PetItem?.Data is { } d && Model != null ? Model.Tables.Pets.Find((uint)d.PetId) : null;

    /// <summary>vfunc_65's tab checks past petInfo, in m_198 key order: 1 compose (FUN_140e74be0: the own window, content 0x37
    /// not shut down, feature 0x8d), 2 evolution (FUN_140e74ee0: feature 0xeb), 3 remakeOption (FUN_140e74df0: feature 0x9a),
    /// 4 collect (FUN_140e74d00: feature 0x8d).</summary>
    void BuildTabs()
    {
        if (tabs.Count > 1 || !Own || Model == null) return;
        if (!IsContentShutdown(0x37) && Model.IsFeatureEnabled(0x8d)) tabs.Add(new PetComposePage(this));
        if (Model.IsFeatureEnabled(PetEvolutionPage.Feature)) tabs.Add(new PetEvolutionPage(this));
        if (Model.IsFeatureEnabled(PetRemakeOptionPage.Feature)) tabs.Add(new PetRemakeOptionPage(this));
        if (Model.IsFeatureEnabled(0x8d)) tabs.Add(new PetCollectPage(this));
    }

    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        BuildTabs();
        if (Host.Child("m_buttonBar") is { } bar)
        {
            int sel = GetCollectTabIndex();
            foreach (var t in tabs)
                Host.Invoke(Host.Get(bar, "dataProvider"), "push", Host.Obj(("label", Id(t.LabelId)), ("frame", t.Name)));
            Host.Invoke(bar, "invalidate");                   // vfunc_24(true)
            Host.Invoke(bar, "validateNow");
            Host.Set(bar, "selectedIndex", sel);              // SetSelectedIndex(GetCollectTabIndex())
        }
        BindWebGuideButton("m_webGuideButton");   // FUN_1419260d0(name, 0)
    }

    /// <summary>GetCollectTabIndex (@0x140e74790): 0 without a pending group (m_180); else the collect tab's bar index after its
    /// GotoGroup(m_180), 0 when there is none.</summary>
    public int GetCollectTabIndex()
    {
        if (collectGroup == 0) return 0;
        for (int i = 0; i < tabs.Count; i++)
            if (tabs[i] is PetCollectPage p)
            {
                p.GotoGroup(collectGroup);
                return i;
            }
        return 0;
    }

    /// <summary>OpenCollectTab (@0x140e74550, uipetsystemdialog.cpp:226-240), the "petCollectGroup" text link
    /// (uiobject.cpp:169): m_180 = the group; with m_buttonBar selects the collect tab when it is not already selected;
    /// without it asks the host to open the dialog (FUN_141924680) so OnLoadComplete opens straight to the group.</summary>
    public void OpenCollectTab(int group)
    {
        collectGroup = group;
        if (Host?.Child("m_buttonBar") is not { } bar)
        {
            RequestOpen?.Invoke();
            return;
        }
        int tab = GetCollectTabIndex();
        if (Rt.ToInt32(Host.Get(bar, "selectedIndex")) != tab) Host.Set(bar, "selectedIndex", tab);
    }

    /// <summary>vfunc_45 (@0x140e74090): UIObject's answer, then the page's vfunc_5 over it.</summary>
    public override IDictionary<string, object> GetUserData(string name, object[] args)
    {
        var r = base.GetUserData(name, args);
        return page?.GetUserData(name, args) ?? r;
    }

    /// <summary>vfunc_67: the item listener dropped, OnRemoveTab, each tab's vfunc_1.</summary>
    public override void Close()
    {
        if (closing) return;
        closing = true;
        OnRemoveTab();
        foreach (var t in tabs) t.Destroy();
        ReleasePetBagSlots();
        collectGroup = 0;                                     // vfunc_67: m_180 = 0, m_198.RemoveAll (the next load builds them)
        if (tabs.Count > 1) tabs.RemoveRange(1, tabs.Count - 1);
        page = null;
        base.Close();
    }

    /// <summary>vfunc_28 (@0x140e74120, uipetsystemdialog.cpp:168-193) after UIDialog's: FUN_1418fc760 (OnGameExit /
    /// OnGameOption), the page's callbacks (vfunc_6), OnRemoveTab, OnChangeTab(frame, root), then the pet slot's
    /// notifyslotuse.</summary>
    public override bool OnCallback(string name, object[] args)
    {
        if (name.Equals("OnGameExit", StringComparison.OrdinalIgnoreCase)) { GameExit?.Invoke(); return true; }
        if (name.Equals("OnGameOption", StringComparison.OrdinalIgnoreCase)) { GameOption?.Invoke(); return true; }
        if (page != null && page.OnCallback(name, args)) return true;
        if (name.Equals("OnRemoveTab", StringComparison.OrdinalIgnoreCase)) { OnRemoveTab(); return true; }
        if (name.Equals("OnChangeTab", StringComparison.OrdinalIgnoreCase) && args is { Length: > 0 })
        {
            ShowTab(args[0] as string ?? Rt.ToString(args[0]), args.Length > 1 ? args[1] : null);
            return true;
        }
        if (name.Equals("notifyslotuse", StringComparison.OrdinalIgnoreCase) && args is { Length: > 0 }
            && PetBagIndex(args[0] as string) is int bagSlot and >= 0)
            return PetBagSlotUse(bagSlot, args);
        if (name.Equals("notifyslotuse", StringComparison.OrdinalIgnoreCase) && args is { Length: > 0 } && args[0] as string == SlotBinding)
            return UsePetSlot();
        return base.OnCallback(name, args);
    }

    /// <summary>OnRemoveTab: the page's vfunc_4 (the parts drop their bags).</summary>
    public void OnRemoveTab() => page?.Leave();

    /// <summary>ShowTab (@0x140e74970): the tab of that name is the page and gets the root (vfunc_3).</summary>
    public void ShowTab(string name, object root)
    {
        var t = tabs.FirstOrDefault(x => x.Name == name);
        if (t == null) return;
        page = t;
        page.Show(root);
    }

    /// <summary>FUN_140e74640: an event of the pet manager (1 info, 2 unsummon, 6 exp, 7 item data, 8 value, 9 level up, 0xc
    /// fusion count, 0xd rename) goes to the page's vfunc_2, not while closing.</summary>
    public void NotifyPage(int ev)
    {
        if (closing || IsClosed) return;
        page?.Notify(ev);
    }

    /// <summary>UIPetSystemDialog::vfunc_3 (@0x140e744e0, uipetsystemdialog.cpp:218): UIItemEventListener item-removed event
    /// forwarded to the current page's vfunc_10 (TabContentsPetRemakeOption clears its selection and rebuilds cards).</summary>
    public void OnItemRemoved(Item item)
    {
        if (closing || IsClosed || item == null) return;
        page?.OnItemRemoved(item);
    }

    // ---- the pet slot (TabContentsPetInfo::EquipSlot, "<bag>.EQUIP0") ----------------------------------------------------

    public string SlotBag => Own ? "PetInfoBasic" : "OtherPetInfoBasic";
    public string SlotBinding => SlotBag + ".EQUIP0";      // EquipSlotBag::vfunc_15
    public const int SlotFlags = 0x49;
    public const int TipFlags = 0x100;

    /// <summary>EquipSlot vfunc_13 / vfunc_14 (the use and the right click): own only, with the local player and the pet, the
    /// unsummon of its uid.</summary>
    public bool UsePetSlot()
    {
        if (!Own || Model == null || !Model.HasLocalPlayer || PetItem is not { } pet) return false;
        Unsummon(pet.Uid);
        return true;
    }

    /// <summary>EquipSlot vfunc_18: a bag slot dropped on the pet slot summons its item (own, with the local player and a pet
    /// shown).</summary>
    public void DropOnPetSlot(long uid)
    {
        if (!Own || Model == null || !Model.HasLocalPlayer || PetItem == null) return;
        Summon(uid);
    }

    public override IEnumerable<string> GetBagSlotBindings(string bag) =>
        bag == SlotBag ? new[] { SlotBinding }
        : bag == PetBagName && petSlots != null ? PetBagBindings()
        : bag != null && bags.TryGetValue(bag, out var b) ? b.Bindings()
        : page?.BagSlotBindings(bag) ?? Array.Empty<string>();

    /// <summary>EquipSlot vfunc_8: ASSlot(2) of the pet with the flags 0x49; own: useRightClick.</summary>
    public override object GetBinding(string name)
    {
        if (FindBag(name, out var bag, out int index)) return BagBinding(bag, index);
        if (PetBagIndex(name) is int petSlot and >= 0) return PetBagBinding(petSlot);
        if (name != SlotBinding) return page?.Binding(name) ?? base.GetBinding(name);
        if (Model == null || !Model.HasLocalPlayer || PetItem is not { } pet) return null;
        var s = new List<(string, object)>();
        if (!ItemSlot.Build(s, pet, Model.HasLocalPlayer, SlotFlags, Model, Model.ItemSlotSources)) return null;
        if (Own) s.Add(("useRightClick", true));
        return Host.Obj(s.ToArray());
    }

    /// <summary>EquipSlot vfunc_0 (@0x140cbc7d0): ASTooltip(the player, 0x100, 2) of the pet; the own pet's SetEnablePuton
    /// (vfunc_22, DragSlot's empty name) does nothing under flag 0x100.</summary>
    public override IDictionary<string, object> GetSlotTooltip(string name)
    {
        if (FindBag(name, out var bag, out int index)) return BagTooltip(bag, index);
        if (PetBagIndex(name) is int petSlot and >= 0) return PetBagTooltip(petSlot);
        if (name != SlotBinding) return page?.SlotTooltip(name) ?? base.GetSlotTooltip(name);
        if (Model == null || !Model.HasLocalPlayer || PetItem is not { } pet) return new AsTooltip();
        var tip = new ItemTooltip(Model, TipFlags) { Localize = k => Host.Player.Translate?.Invoke(k) ?? k };
        if (!tip.Fill(pet)) return new AsTooltip();
        if (Own) tip.SetEnablePuton("");
        return tip.Data;
    }

    // ---- the pages' card and consume bags (petcardslot.cpp) ------------------------------------------------------------

    public const int BagSlotFlags = 0x10401;               // PetCardSlot / PetConsumeSlot vfunc_8, then DisableDrag

    public IReadOnlyDictionary<string, PetSlotBag> Bags => bags;

    /// <summary>CreatePetCardSlotBag (@0x140b773a0) / CreatePetConsumeSlotBag (@0x140b77cf0): the bag registered under its name
    /// (a bag of that name already there is replaced).</summary>
    public void CreateBag(string name, bool consume, IReadOnlyList<(long Uid, int Count)> entries) =>
        bags[name] = new PetSlotBag(name, consume, entries, TabSlotCount(PetSlotBag.PetTab));

    /// <summary>FUN_140b77500 (a card bag) / FUN_140b77e50 (a consume bag): the bag of that name dropped when it is of that kind.</summary>
    public void ReleaseBag(string name, bool consume)
    {
        if (!bags.TryGetValue(name, out var b) || b.Consume != consume) return;
        bags.Remove(name);
        // DragSlotBag::ClearSlots -> UnregisterBinding per slot (dragslotbag.cpp:42)
        if (Model != null) foreach (var n in b.Bindings()) Model.UnregisterBinding(n);
    }

    bool FindBag(string binding, out PetSlotBag bag, out int index)
    {
        foreach (var b in bags.Values)
            if ((index = b.IndexOf(binding)) >= 0) { bag = b; return true; }
        bag = null;
        index = -1;
        return false;
    }

    /// <summary>PetConsumeSlot::IsUnavailable (@0x140b77be0): the item missing, holding pet items (FUN_140528c60), locked
    /// (state 1) or the summoned pet.</summary>
    public bool IsUnavailable(long uid) =>
        FindItem(uid) is not { } item || item.Record?.PetHasItems == true || item.LockState == 1 || SummonUid() == uid;

    /// <summary>vfunc_8 (@0x140b771f0 / @0x140b779f0): ASSlot(2) of the slot's item with the flags 0x10401 and DisableDrag (the
    /// flag's disableDrag); the consume slot adds SetItemSeal(IsUnavailable) and the count above 1. None without the player or
    /// the item.</summary>
    object BagBinding(PetSlotBag bag, int index)
    {
        if (Model == null || !Model.HasLocalPlayer || !bag.TryEntry(index, out var e) || FindItem(e.Uid) is not { } item) return null;
        var s = new List<(string, object)>();
        if (!ItemSlot.Build(s, item, true, BagSlotFlags, Model, Model.ItemSlotSources)) return null;
        if (bag.Consume)
        {
            s.Add(("itemSeal", IsUnavailable(e.Uid) ? 1 : 0));
            if ((uint)e.Count > 1) s.Add(("itemCount", e.Count.ToString(CultureInfo.InvariantCulture)));
        }
        return Host.Obj(s.ToArray());
    }

    /// <summary>vfunc_0 (@0x140b770b0 / @0x140b778b0): ASTooltip(the player, 0x100, 2) of the slot's item.</summary>
    IDictionary<string, object> BagTooltip(PetSlotBag bag, int index)
    {
        if (Model == null || !Model.HasLocalPlayer || !bag.TryEntry(index, out var e) || FindItem(e.Uid) is not { } item)
            return new AsTooltip();
        var tip = new ItemTooltip(Model, TipFlags) { Localize = k => Host.Player.Translate?.Invoke(k) ?? k };
        return tip.Fill(item) ? tip.Data : new AsTooltip();
    }

    /// <summary>HandleComposeBindPetButton (@0x1419fd260) / HandleEvolutionBindPetButton (@0x1419fd4a0, uimessagebox.cpp:1689 /
    /// 1720) past the box's data and the local player: the yes needs the box's item (else 0); on the open window a closing one
    /// (vfunc_55) or a shown page of another kind is 0, else the page's send; 1 otherwise.</summary>
    public static bool AnswerBindPet<T>(PetSystemDialogController c, Func<long, Item> find, int button, long itemUid, Action<T> send)
        where T : PetSystemTab
    {
        if (button != 0) return true;
        if (find(itemUid) == null) return false;
        if (c == null || c.IsClosed) return true;
        if (c.closing || c.page is not T p) return false;
        send(p);
        return true;
    }

    /// <summary>IPetEquipSlotOwner (invenslot.cpp:1271): returns the equipped pet when dragging the own pet equip slot.</summary>
    public (Item Pet, long PetUid)? PetEquipSlot(string source) =>
        Own && source == SlotBinding && Model is { HasLocalPlayer: true } && PetItem is { } pet ? (pet, pet.Uid) : null;

    /// <summary>IPetEquipSlotOwner (invenslot.cpp:1276): MyPC::SendRequestPet(petUid) when dropped on matching bag tab.</summary>
    public void UnequipPetFromSlot(long petUid)
    {
        if (Own && Model is { HasLocalPlayer: true }) Unsummon(petUid);
    }

    public bool IsDragSlot(string name) => name != null && (name == SlotBinding || PetBagIndex(name) >= 0);
    public void RefreshSlot(string name) { if (IsDragSlot(name)) Host?.Push(name); }
    public void SlotDropUnresolved(string name) => RefreshSlot(name);
    public void SlotDroppedOn(string name, string source, IDragSlotOwner sourceOwner)
    {
        if (PetBagIndex(name) is int to and >= 0)
        {
            PetBagDroppedOn(to, source, sourceOwner);
            return;
        }
        if (name == SlotBinding && sourceOwner is IInvenSlotOwner inv && inv.InvenSlotUid(source) is long uid) DropOnPetSlot(uid);
        sourceOwner?.RefreshSlot(source);
    }

    // ---- the rename (PetInfoBasic::OnChangeName and its boxes) ---------------------------------------------------------

    /// <summary>OnChangeName (@0x140cb9900): box type 10 with FormatStringId(0xc0a, limit / 2, limit) and a text input of
    /// PetNameLengthMax characters, answered by <see cref="OnNameBox"/>; nothing while the auto item use dialog (0x4ef4) is
    /// open.</summary>
    public void OnChangeName()
    {
        if (Model == null || AutoItemUseOpen()) return;
        int limit = Model.Tables.PetNameLengthMax;
        var box = MessageBoxQueue.CreateWithCallback(ClientFormat.Format(Id(0xc0a), limit / 2, limit), 10, OnNameBox);
        box.SetInput(2, "", limit, 0, 0);
        ShowBox(box);
    }

    /// <summary>
    /// FUN_140cb9ba0: needs the local player. The yes: the input trimmed of ','; empty or 32+ characters keeps the box;
    /// CheckPetName's error goes on the box's error line; without the pet info the box stays; a new name asks in box 1
    /// (state above 0: FormatStringId(0xc19, name), else FormatStringId(0xc1a, PetChangeNameMerat, name)) with the name as its
    /// string arg, answered by <see cref="SendRename"/>, after the name box is closed (FUN_14151f200); the same name puts
    /// GetStringCommon(0xc1b) on the error line. The callback answers false after a yes; any other button closes the box.
    /// </summary>
    public bool OnNameBox(int result, MessageBoxData box)
    {
        if (Model == null || !Model.HasLocalPlayer) return false;
        if (result != 0) return true;
        if (Checker == null) return true;
        string name = (InputText(box) ?? "").Trim(',');
        if (name.Length == 0 || name.Length >= 32) return false;
        if (Checker.CheckPetName(name, Model.Tables.PetNameLengthMin, Model.Tables.PetNameLengthMax, out string err) != 0)
        {
            UpdateBoxError(err);
            return false;
        }
        if (Info?.Invoke() is not { } info) return false;
        if (info.Name != name)
        {
            string text = info.State > 0
                ? ClientFormat.Format(Id(0xc19), name)
                : ClientFormat.Format(Id(0xc1a), Model.Tables.PetChangeNameMerat, name);
            NextBox();
            var confirm = MessageBoxQueue.CreateWithCallback(text, 1, SendRename);
            confirm.AddStringArg(name);
            ShowBox(confirm);
        }
        else UpdateBoxError(Id(0xc1b));
        return false;
    }

    /// <summary>SendRequestPet (@0x140cba0f0): the yes sends RequestPet 4 with the box's name; true.</summary>
    public bool SendRename(int result, MessageBoxData box)
    {
        if (result == 0) Send(new PetRenameRequest(box.ArgString(0, "")));
        return true;
    }
}

/// <summary>
/// TabContentsPetInfo (tabcontentspetinfo.cpp): the petInfo page and its parts in the client's order, Stat, Skill, Basic,
/// Inventory, Preview. vfunc_3 (@0x140cbd490) keeps the root, calls "summon"(HasPetItem) (FUN_140cbd870) and resets then
/// fills each part (vfunc_4, vfunc_3); vfunc_2 (@0x140cbd390) "summon" again and each part's vfunc_5(event); vfunc_4 each
/// part's vfunc_2 (the bags dropped); vfunc_6 the parts' callbacks in order.
/// </summary>
public sealed class PetInfoPage : PetSystemTab
{
    public PetInfoPage(PetSystemDialogController owner) : base(owner) { }

    public override string Name => PetSystemDialogController.InfoFrame;
    /// <summary>TabContentsPetInfo::vfunc_8 (@0x140cbd860, tabcontentspetinfo.cpp:1365).</summary>
    public override int TabSubIndex => 0;
    public override int LabelId => PetSystemDialogController.InfoLabelId;
    /// <summary>The passive and option rows the last fill pushed to m_skill's list (FillSkillList).</summary>
    public List<IDictionary<string, object>> SkillRows { get; } = new();

    object Part(string name) => root == null ? null : Host.Child(name, root);

    public override void Show(object ui)
    {
        root = ui;
        Summon();
        ResetBasic(); FillStat(); FillSkill(); FillBasic(); ResetInventory(); FillInventory(); ResetPreview(); FillPreview();
    }

    public override void Notify(int ev)
    {
        if (root == null) return;
        Summon();
        if (ev is 0 or 1 or 2) FillStat();
        if (ev is 0 or 1 or 2) FillSkill();
        if (ev is 0 or 1 or 2 or 6 or 9 or 0xd) { ResetBasic(); FillBasic(); }
        if (ev is 0 or 1 or 2) { ResetInventory(); FillInventory(); }
        else if (ev is 3 or 4 or 5) InventoryCount();
        if (ev is 0 or 1) { ResetPreview(); FillPreview(); }
        else if (ev == 2) ResetPreview();
    }

    /// <summary>vfunc_4: Basic and Inventory drop their bags (RemoveEquipSlotBag; PetInfoInventory::vfunc_2 FUN_140dbc420);
    /// the preview unloads its render target and drops its avatar (PetInfoPreview::vfunc_2 @0x140cbbb30).</summary>
    public override void Leave()
    {
        c.ReleasePetBagSlots();
        UnloadRenderTarget();
        DropAvatar();
    }

    public override bool OnCallback(string name, object[] args)
    {
        if (Avatar != null && Avatar.OnCallback(name, args)) return true;                                          // PetInfoPreview::vfunc_6 @0x140cbbf70
        if (name.Equals("OnChangeName", StringComparison.OrdinalIgnoreCase)) { c.OnChangeName(); return true; }    // PetInfoBasic::vfunc_6
        if (name.Equals("OnAutoItemUse", StringComparison.OrdinalIgnoreCase))                                        // PetInfoSkill::vfunc_6
        {
            if (!c.OpenAutoItemUse()) Console.WriteLine("pet window: the auto item use options (0x4ef4) did not open");
            return true;
        }
        if (name.Equals("OnAutoItemPick", StringComparison.OrdinalIgnoreCase))                                       // @0x140cbb750
        {
            if (!c.AutoItemUseOpen()) c.OpenItemGetOption();
            return true;
        }
        return false;
    }

    /// <summary>FUN_140cbd870: "summon"(HasPetItem) on the page root.</summary>
    void Summon() { if (root != null) Host.Invoke(root, "summon", c.HasPetItem); }

    // ---- PetInfoStat ----

    /// <summary>PetInfoStat::vfunc_3 (@0x140cbb810): m_stat shown with a pet; the pet's option text (FUN_1409e34e0) as
    /// itemDescription, or s_word_not_option as itemGuideDescription.</summary>
    void FillStat()
    {
        if (Part("m_stat") is not { } stat) return;
        Host.SetVisible(stat, c.HasPetItem);
        if (c.PetItem is not { } pet) return;
        string text = new ItemTooltip(c.Model, 0).OptionDescription(pet);
        Host.Invoke(stat, "setData", text.Length == 0
            ? Host.Obj(("itemGuideDescription", c.T("s_word_not_option")))
            : Host.Obj(("itemDescription", text)));
    }

    // ---- PetInfoSkill ----

    const string IconDir = ".\\Data\\Resource\\Image\\skill\\icon\\";

    /// <summary>PetInfoSkill::vfunc_3 (@0x140cbade0): m_skill shown with a pet; its list emptied, filled and invalidated.</summary>
    void FillSkill()
    {
        if (Part("m_skill") is not { } skill) return;
        Host.SetVisible(skill, c.HasPetItem);
        if (Host.Child("m_scrollingList", skill) is not { } list) return;
        var dp = Host.Get(list, "dataProvider");
        if (!Rt.IsNullish(dp)) Host.Invoke(dp, "cleanUp");                 // FUN_1422dd1d0
        FillSkillList(dp);
        Host.Invoke(list, "invalidate");                                    // vfunc_24(true): invalidate, then validateNow
        Host.Invoke(list, "validateNow");
    }

    /// <summary>FillSkillList (@0x140cbb060), with the pet row: the revive row, the auto item use and pick rows (their buttons
    /// only on the own pet's window, m_nPet != 0), then the row's passive skill (its additional effect's level: name FormatStringId(0xc18, its name),
    /// tooltipDescription, icon); a level without data is skipped.</summary>
    void FillSkillList(object dp)
    {
        SkillRows.Clear();
        if (c.PetRow is not { } row) return;
        Add(dp, ("buffName", "$s_petsetting_auto_revive"), ("buttonTooltip", "$s_petsetting_tooltip_revive"),
            ("iconPath", IconDir + "pet_Buff_Tombstone.png"));
        AutoItemRow(dp, "onAutoItemUse", "$s_petsetting_tooltip_auto_itemuse", "$s_petsetting_auto_itemuse",
            "$s_petsetting_auto_itemuse_desc", "pet_Buff_AutoPotion.png");
        AutoItemRow(dp, "onAutoItemPick", "$s_petsetting_tooltip_auto_itempick", "$s_petsetting_auto_itempick",
            "$s_petsetting_auto_itempick_desc", "pet_Buff_ItemGet.png");
        var t = c.Model.Tables;
        var p = row.PassiveSkill;
        if (p.SkillId == 0) return;
        if (t.Additional.GetLevel((uint)p.SkillId, p.Level) is not { } rec) return;
        Add(dp, ("buffName", ClientFormat.Format(c.Id(0xc18), t.AdditionalDescription((uint)p.SkillId, p.Level, "name"))),
            ("buffTooltip", t.AdditionalDescription((uint)p.SkillId, p.Level, "tooltipDescription")), ("iconPath", rec.Icon));
    }

    /// <summary>One auto item row of FillSkillList: another player's pet window shows the row without its button.</summary>
    void AutoItemRow(object dp, string button, string buttonTooltip, string name, string tooltip, string icon)
    {
        if (c.Own)
            Add(dp, ("button", button), ("buttonTooltip", buttonTooltip), ("buffName", name), ("buffTooltip", tooltip),
                ("iconPath", IconDir + icon));
        else Add(dp, ("buffName", name), ("buffTooltip", tooltip), ("iconPath", IconDir + icon));
    }

    /// <summary>AddItem: the row pushed on the list's data provider.</summary>
    void Add(object dp, params (string, object)[] members)
    {
        SkillRows.Add(members.ToDictionary(m => m.Item1, m => m.Item2));
        if (!Rt.IsNullish(dp)) Host.Invoke(dp, "push", Host.Obj(members));
    }

    // ---- PetInfoBasic ----

    /// <summary>PetInfoBasic::vfunc_3 (@0x140cb8880), with the pet and its row: the name (auto sized), the rename button
    /// (own, with a pet), the exp bar (below PetMaxLevel: the exp and the need of the level, rarity and level limit; type 1
    /// s_word_exp_value with both grouped, else s_word_not_enchant; then setPercent; at the cap setMax), the slot background
    /// hidden with a pet, and setData {itemLevel (type 1 s_word_petlevel), itemPetRank, dropShadowDisable 1}.</summary>
    void FillBasic()
    {
        if (c.PetItem is not { } pet || c.PetRow is not { } row || Part("m_basic") is not { } basic) return;
        var t = c.Model.Tables;
        ushort level = (ushort)(pet.Record?.PetLevel ?? 1);
        int rank = pet.Rarity;
        if (Host.Child("m_name", basic) is { } name)
        {
            Host.Set(name, "text", new ItemTooltip(c.Model, 0).Name(pet));
            Host.SetTextAutoSizeShrink(name);
        }
        if (Host.Child("m_changeName", basic) is { } change)
        {
            Host.Set(change, "label", c.T("s_pet_change_name"));
            Host.Set(change, "enabled", c.Own && c.HasPetItem);       // FUN_140cba220
        }
        if (Host.Child("m_expBar", basic) is { } bar)
        {
            if (level < t.PetMaxLevel)
            {
                long exp = pet.Record?.PetExp ?? 0;
                long need = t.PetExp.Need(level, rank, (ushort)pet.Data.LevelLimit);
                Host.Invoke(bar, "setText", row.Type == 1
                    ? ClientFormat.Format(c.T("s_word_exp_value"), PetSystemDialogController.Num(exp), PetSystemDialogController.Num(need))
                    : c.T("s_word_not_enchant"));
                Host.Invoke(bar, "setPercent", (double)exp, (double)need);
            }
            else Host.Invoke(bar, "setMax");
        }
        if (Host.Child("m_slotBg", basic) is { } bg) Host.SetVisible(bg, !c.HasPetItem);   // FUN_140cba1f0
        Host.Invoke(basic, "setData", Host.Obj(
            ("itemLevel", row.Type == 1 ? ClientFormat.Format(c.T("s_word_petlevel"), level) : ""),
            ("itemPetRank", rank), ("dropShadowDisable", 1)));
    }

    /// <summary>PetInfoBasic::vfunc_4 (@0x140cb9240): name "", the rename button off, the bar " " at 0 / 0, the slot background
    /// shown, the slot bag (one EQUIP slot) made and named on m_basic's bagId, setData {itemLevel "", itemPetRank 0, dropShadowDisable 1}.</summary>
    void ResetBasic()
    {
        if (Part("m_basic") is not { } basic) return;
        if (Host.Child("m_name", basic) is { } name) Host.Set(name, "text", "");
        if (Host.Child("m_changeName", basic) is { } change)
        {
            Host.Set(change, "label", c.T("s_pet_change_name"));
            Host.Set(change, "enabled", false);
        }
        if (Host.Child("m_expBar", basic) is { } bar)
        {
            Host.Invoke(bar, "setText", " ");
            Host.Invoke(bar, "setPercent", 0.0, 0.0);
        }
        if (Host.Child("m_slotBg", basic) is { } bg) Host.SetVisible(bg, true);
        Host.Set(basic, "bagId", c.SlotBag);
        Host.Push(c.SlotBinding);
        Host.Invoke(basic, "setData", Host.Obj(("itemLevel", ""), ("itemPetRank", 0), ("dropShadowDisable", 1)));
    }

    // ---- PetInfoInventory ----

    const string BagName = PetSystemDialogController.PetBagName;

    /// <summary>PetInfoInventory::vfunc_3 (@0x140cba2e0): own: m_inventory with a pet and a bag, else m_notInventory with
    /// s_pet_not_inventory; another's: m_notInventory with s_pet_otherpet_inventory(slots) or s_pet_otherpet_not_inventory;
    /// then the count text.</summary>
    void FillInventory()
    {
        if (Part("m_inventory") is not { } inv) return;
        int max = c.BagSlots;
        var notInv = Part("m_notInventory");
        object field = notInv == null ? null : Host.Child("textField", notInv);
        if (c.Own && c.HasPetItem && max > 0)
        {
            Host.SetVisible(inv, true);
            if (notInv != null) Host.SetVisible(notInv, false);
        }
        else
        {
            Host.SetVisible(inv, false);
            if (notInv != null)
            {
                if (field != null)
                    Host.Set(field, "text", c.Own ? c.T("s_pet_not_inventory")
                        : max > 0 ? ClientFormat.Format(c.T("s_pet_otherpet_inventory"), max) : c.T("s_pet_otherpet_not_inventory"));
                Host.SetVisible(notInv, true);
            }
        }
        InventoryCount();
    }

    void InventoryCount()
    {
        if (Part("m_inventory") is { } inv && Host.Child("m_slotUseCount", inv) is { } count)
            Host.Set(count, "text", ClientFormat.Format(c.Id(0xc11), c.BagUsed, c.BagSlots));
    }

    /// <summary>PetInfoInventory::vfunc_4 (@0x140cbaa00, tabcontentspetinfo.cpp:757-769): with m_inventory the slot count
    /// (GetSlotCount of the window's pet: own the pet bag's, another's its row's); with m_itemBag the pet slot bag
    /// (CreatePetSlotBag of that count) named on its bagId and invalidated.</summary>
    void ResetInventory()
    {
        if (Part("m_inventory") is not { } inv) return;
        int slots = c.BagSlots;
        if (Host.Child("m_itemBag", inv) is not { } bag) return;
        c.CreatePetBagSlots(slots);
        Host.Set(bag, "bagId", BagName);
        Host.Invoke(bag, "invalidate");
    }

    // ---- PetInfoPreview ----

    /// <summary>PetInfoPreview::vfunc_3 (@0x140cbbb70): with the pet and its item data, the avatar (UIAvatarPet of the data, or
    /// SetItemData on the one kept) and setGrade(rarity). The avatar's load (vfunc_o178_1 @0x140cbc2b0) loads the render target
    /// (LoadRenderTarget @0x140cbc2f0); the port builds the model when the target is drawn, so it loads at once.</summary>
    void FillPreview()
    {
        if (Part("m_preview") is not { } preview || c.PetItem is not { } pet || pet.Data == null) return;
        var row = c.PetRow;
        if (Avatar != null) Avatar.SetPet(row);
        else if (row != null)
        {
            Avatar = new PetPreviewAvatar(row);
            Host.Invoke(preview, "loadRenderTarget");
        }
        Host.Invoke(preview, "setGrade", pet.Rarity);
    }

    /// <summary>PetInfoPreview::vfunc_4 (@0x140cbbe20): setGrade(-1), UnloadRenderTarget (@0x140cbc3b0), the avatar dropped.</summary>
    void ResetPreview()
    {
        if (Part("m_preview") is not { } preview) return;
        Host.Invoke(preview, "setGrade", -1);
        Host.Invoke(preview, "unloadRenderTarget");
        DropAvatar();
    }

    void UnloadRenderTarget() { if (Part("m_preview") is { } preview) Host.Invoke(preview, "unloadRenderTarget"); }

    void DropAvatar()
    {
        var a = Avatar;
        Avatar = null;
        c.DropPreview(a);
    }
}

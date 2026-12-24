using System.Globalization;
using Ms2.Avm2;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Quest;
using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>
/// UIUGCCubePaletteDialog (UI 0x4f16, uiugccubepalettedialog, client/ms2/uiugccubepalettedialog.cpp, AS class
/// scaleform.ms2.controls.dialog.UGCCubePaletteDialog): the build mode's furnishing palette. It lists the cubes of
/// <see cref="CubeHolder"/> for the type, category, sort, search and owned / usable filters, shows the selected one in the
/// preview, and asks the server for the cube the player picks (RequestCube 0 / 1, Unk_PCCubeCraft). vfunc_28 answers every
/// movie call but OnBuyCubeItem, which no case of the client takes (the buy button stays hidden and disabled,
/// FUN_140eeca50).
/// </summary>
public sealed class UgcCubePaletteDialogController : UiController
{
    public const int UiId = 0x4f16;
    public const string Name = "UGCCubePaletteDialog";
    /// <summary>The sale tag's text: Common(0x98e) formatted with the percent off.</summary>
    public const int SaleText = 0x98e;
    /// <summary>The destroy box's text, BlockFormat(Common(0xdf), count).</summary>
    public const int DestroyText = 0xdf;
    /// <summary>The digit row's notices (FUN_140eef670): the item refuses this space, indoors / outdoors.</summary>
    public const int IndoorRefusedText = 0x6f7, OutdoorRefusedText = 0x6f6;
    /// <summary>The double click's notice for a design item already in the stock or placed.</summary>
    public const string DesignInstalledKey = "s_construct_edit_design_install_empty_ugc";
    /// <summary>Unk_CubeTimer: the preview waits 200 ms after the last row change.</summary>
    public const long PreviewDelayMs = 200;
    /// <summary>The row caps of the type list (rowCount) and the drop-down menus (menuRowCount).</summary>
    public const int ListRows = 7, SortRows = 5, CategoryRows = 15;

    public override string Movie => "uiugccubepalettedialog";
    protected override string EntityMethod => "previewCube";
    public override string TypeName => Name;
    public override bool KeysWhileTextFocused => true;   // FUN_1422dc3b0(1) in the ctor (uiugccubepalettedialog.cpp:727)
    /// <summary>The ctor's SetFlag(0, 1) (uiugccubepalettedialog.cpp:728): always on, so the palette never holds the guide's
    /// open-dialog gate, the field Esc's test or CloseAllDialogs, and plays no dialog sound.</summary>
    public override bool AlwaysOn => true;

    public CubePaletteContext Ctx;
    public CubeHolder Holder;
    /// <summary>The craft state of the local player (MyPC::GetActiveCubeCraft through <see cref="CubeCraftState.Active"/>).</summary>
    public CubeCraftState Craft;
    public Func<bool> Dead = () => false;
    /// <summary>PC::FUN_141659690: the player is building (the palette steps aside).</summary>
    public Func<bool> Building = () => false;
    public Func<long> NowMs = () => Environment.TickCount64;
    public Action<IOutPacket> Send;
    /// <summary>FUN_141275260(id, 1, 1): a common text as a system notice.</summary>
    public Action<int> Notice;
    /// <summary>FUN_1412752d0(key, 1): a keyed text as a system notice.</summary>
    public Action<string> NoticeKey;
    /// <summary>ItemPreviewMgr::IsHudOn / OpenPreview(item, 0).</summary>
    public Func<bool> PreviewHudOn = () => false;
    public Action<Item> OpenPreview;
    /// <summary>The UGC item edit dialog (0x4e69) is open; <see cref="OpenEditDialog"/> sets its item and opens it.</summary>
    public Func<bool> EditDialogOpen = () => false;
    public Action<Item> OpenEditDialog;
    /// <summary>Unk_PCCubeCraft::ConfirmPlacement of the active craft.</summary>
    public Action ConfirmPlacement;
    /// <summary>Unk_PCCubeCraft::FUN_1410ac1c0 / FUN_1410ac380 (cubecraft_2.cpp:1220): W (0x11) / S (0x1f) lift step.</summary>
    public Action LiftUp, LiftDown;
    /// <summary>CMouseController::HasMode() (uiugccubepalettedialog.cpp:1637, 1655, 1666): blocks A, W, S while mouse mode is active.</summary>
    public Func<bool> MouseHasMode = () => false;
    /// <summary>GetServerTime: the Space buy box's clock (uiugccubepalettedialog.cpp:2247, :1309).</summary>
    public Func<long> ServerTime = () => 0;
    /// <summary>CGameOption GetEtc's m_nLastCheckDontAskCubeBuy (:2248): the time the buy box was last checked "don't ask".</summary>
    public Func<long> LastDontAskCubeBuy = () => 0;
    /// <summary>The buy box's check (FUN_140eec410, :1307-1311): the etc block's time set, then SaveCharacterSettings.</summary>
    public Action<long> SaveDontAskCubeBuy;
    /// <summary>FUN_14151f6e0 (messageboxqueue.cpp:110): no message box up, so the buy box may show.</summary>
    public Func<bool> NoBoxShown = () => MessageBoxQueue.IsIdle;
    /// <summary>FUN_1418fec00(kind, amount, true) (uicommon.cpp:926-935): the price text of a payment kind.</summary>
    public Func<int, long, string> PayText;
    /// <summary>Unk_UserSvc IsRegionJP: the buy box's check box is disabled there (:2273).</summary>
    public Func<bool> RegionJp = () => false;
    /// <summary>FUN_141ade9e0 / UIService::OpenDialog(0x4e85): the toggle of the A key.</summary>
    public Action ToggleConstructHelp;
    /// <summary>CUIService::IsDialogOpen(0x4e3b) / CloseDialog(0x4e3b): the npc shop window, which ExitCraftMode closes first.</summary>
    public Func<bool> ShopOpen = () => false;
    public Action CloseShop;
    /// <summary>MyPC::SendCraftModeOff: the request to leave the build mode.</summary>
    public Action CraftModeOff;
    public Action<MessageBoxData> ShowBox = MessageBoxQueue.Show;
    /// <summary>CMsgBoxData::IsCheckbox0Checked @0x141a04aa0 (uimessageboxdata.cpp:289): reads the live movie's checkbox state
    /// when the message box layer is loaded, falling back to <see cref="MessageBoxData.Check0Selected"/> without one.</summary>
    public Func<MessageBoxData, int, bool> CheckboxChecked = (b, n) =>
        MessageBoxQueue.Layer != null ? MessageBoxQueue.Layer.CheckboxChecked(b, n) : n == 0 ? b.Check0Selected : b.Check1Selected;
    public Func<int, string> Common;
    public Func<bool> AdventureLevel = () => false;

    /// <summary>m_filter (UGCCubePalette::Filter).</summary>
    public CubePaletteFilter Filter { get; private set; } = new();

    // Unk_CubeFocus
    bool focusActive;
    int focusIndex, focusCube;
    // Unk_CubeTimer
    bool timerArmed;
    long timerStart;
    int timerValue;

    bool Loaded => Host?.Entity != null && !IsClosed;
    string CommonText(int id) => Common?.Invoke(id) ?? Host?.Model?.Tables?.Common(id) ?? "";
    CubeCraftState.Craft ActiveCraft => Craft?.Active(Dead());
    bool HasPc => Ctx?.HasPc?.Invoke() ?? false;
    bool InOwnersHouse => Ctx?.InOwnersHouse?.Invoke() ?? false;

    /// <summary>vfunc_il1 (@0x140eea4b0): not closed, a player, not building and an active craft.</summary>
    public bool CanAct => !IsClosed && HasPc && !Building() && ActiveCraft != null;

    /// <summary>OnLoadComplete (@0x140eea620): UIDialog's, then with a player in cube mode with an active craft and not
    /// building: the recent box (FUN_140df1e00), the controls (FUN_140eeca50) and state 1.</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        if (!HasPc || ActiveCraft == null || Building() || Craft is not { InCubeMode: true }) return;
        Craft.CurrentItemSelected -= OnCraftItemSelected;
        Craft.CurrentItemSelected += OnCraftItemSelected;
        FillControls();
        Refresh(1);
    }

    /// <summary>Unk_PCCubeCraft::SetCurrentItem (@0x1410aa5c0, cubecraft_2.cpp:720-722): when the local pc's craft
    /// receives a new item from ResponseCube 0x1, select it in the holder so Space placement and buy-confirm see it.</summary>
    void OnCraftItemSelected(CubeItemInfo info) => Holder?.SelectCube(info);

    /// <summary>vfunc_43 (@0x140eea720): bottom right, 5 in, above the bottom bar and the adventure bar.</summary>
    public override void Layout(double stageW, double stageH)
    {
        if (Host?.Entity is not { } e) return;
        Host.Align(e, 8, 5, -(StageMargins.BottomBar + StageMargins.AdventureBar(AdventureLevel())));
    }

    /// <summary>vfunc_53 (@0x140eea350, uiugccubepalettedialog.cpp:754-768): a row for every id of the recent box.</summary>
    protected override void SaveSettings(DialogSettings s)
    {
        if (Holder == null) return;
        foreach (int id in Holder.Palette.BoxItems(CubePalette.RecentBox)) s.AddRow(RecentRow, RecentId, id);
    }

    /// <summary>vfunc_54 (@0x140eea420, :771-784): the saved ids go into the recent box.</summary>
    protected override void LoadSettings(DialogSettings s) => Holder?.Palette.LoadRecent(s.Rows(RecentRow, RecentId));

    const string RecentRow = "sort", RecentId = "id";     // DAT_142e6b390 / DAT_142e6b398, DAT_142e6b1bc / DAT_142e6b224

    /// <summary>vfunc_67 (@0x140eea550): UIDialog's close, the focus and the timer off and a new filter.</summary>
    public override void Close()
    {
        if (Craft != null) Craft.CurrentItemSelected -= OnCraftItemSelected;
        base.Close();
        focusActive = false;
        timerArmed = false;
        searchEdited = false;
        Filter = new CubePaletteFilter();
    }

    /// <summary>
    /// vfunc_13's Esc (@0x140eea8a0, uiugccubepalettedialog.cpp:953-958). The palette's own key handler never reaches
    /// UIDialog::vfunc_13, so Esc does not close it. While the craft holds a lift (PC::FUN_141659690, craft mode 2) only the
    /// place keys are read (:867-891) and Esc goes on. In cube mode 1 with an active craft (:892-897), Esc runs
    /// <see cref="ExitCraftMode"/> and takes the key. The key walk asks the palette at its own place among the shown dialogs
    /// (UISwfEntityManager::FUN_1422d1c20, uiswfentitymanager.cpp:296-329, the top-most first), so a window opened over it
    /// closes on Esc before this runs.
    /// </summary>
    public override bool EscapeKey()
    {
        if (IsClosed || Craft == null || Building()) return false;
        if (Craft.CubeMode != 1 || Craft.Active(Dead()) == null) return false;
        ExitCraftMode();
        return true;
    }

    /// <summary>
    /// vfunc_13's Enter (@0x140eea8a0, uiugccubepalettedialog.cpp:892-923). While the craft holds a lift (PC::FUN_141659690)
    /// only the place keys are read (:867-891), so Enter goes on. In cube mode 1 with an active craft: not the top-most
    /// dialog (UISwfEntityManager FUN_1422d4e20 of m_20, <see cref="UiModel.TopLayer"/>) leaves the key; with the search
    /// box (m_cubeSearch) focused, its processEnterKey runs, a true answer gives the focus back to the dialog, and the box's
    /// text becomes the search (<see cref="SetSearchText"/>); with the box not focused, the box takes the focus. Taken.
    /// </summary>
    public bool EnterKey()
    {
        if (EnterKeyGate() != null) return false;
        if (Host.Child("m_cubeSearch") is { } edit)
        {
            if (Rt.ToNumber(Host.Get(edit, "focused")) != 0)          // GetFocused (asuicomponent.cpp:132)
            {
                if (Rt.ToBoolean(Host.Invoke(edit, "processEnterKey")))
                {
                    SetFocused(Host.Entity, 1);
                    SetFocused(edit, 0);
                }
                SetSearchText(Rt.ToString(Host.Get(edit, "text")));
            }
            else
            {
                SetFocused(Host.Entity, 0);
                SetFocused(edit, 1);
            }
        }
        return true;
    }

    /// <summary>
    /// The HUD's ask for the Enter above: the palette reads it only while shown (a talk hides the dialog layer), as the tail of
    /// its layer over every live dialog (GetTopEntity, <see cref="DialogGates.IsTop"/>: a world map or party search opened
    /// over it keeps its Enter), and while no chat input has the focus (the whisper key and a pasted link focus the chat
    /// input without raising its window; that input keeps Enter to send its line).
    /// </summary>
    public bool EnterKey(IReadOnlyList<UiController> live, bool shown, bool chatTyping) =>
        EnterKeyLeftBy(live, shown, chatTyping) == null && EnterKey();

    /// <summary>Why the HUD's Enter is left before <see cref="EnterKeyGate"/> (a const string), null when it goes on.</summary>
    public string EnterKeyLeftBy(IReadOnlyList<UiController> live, bool shown, bool chatTyping) =>
        chatTyping ? "a chat input has the focus"
        : !shown ? "hidden"
        : !DialogGates.IsTop(live, this) ? "not the top of its layer"
        : null;

    bool searchEdited;     // Backspace in the search box: its text is read at the next tick

    /// <summary>
    /// vfunc_13's Backspace (:926-948, key 0xe), under the gates of <see cref="EnterKey()"/>: with the search box focused its text
    /// becomes the search at once; the movie itself reports a search only from its button. The movie takes the letter away on
    /// the same key, so the key is not taken here and the text is read at the next tick, without the letter. A held key's repeats
    /// take letters away too and come here as well.
    /// STILL-OPEN: whether the client reads the box before or after its movie handled the key.
    /// </summary>
    public void BackspaceKey(IReadOnlyList<UiController> live, bool shown, bool chatTyping)
    {
        if (EnterKeyLeftBy(live, shown, chatTyping) != null || EnterKeyGate() != null) return;
        if (Host.Child("m_cubeSearch") is { } edit && Rt.ToNumber(Host.Get(edit, "focused")) != 0) searchEdited = true;
    }

    /// <summary>ASUIComponent::SetFocused (asuicomponent.cpp:123): the int member, and losing it clears the stage focus.</summary>
    void SetFocused(object c, int n)
    {
        Host.Set(c, "focused", n);
        if (n == 0 && Host.Player?.Stage is { } stage) Host.Set(stage, "focus", null);
    }

    /// <summary>Why <see cref="EnterKey"/> leaves the key (a const string), null when it reads it.</summary>
    public string EnterKeyGate() =>
        IsClosed || Host?.Entity == null ? "closed"
        : Craft == null ? "no craft"
        : Building() ? "a lift is held"
        : Craft.CubeMode != 1 ? "not cube mode 1"
        : Craft.Active(Dead()) == null ? "no active craft"
        : Model != null && Model.TopLayer != Host.Id ? "not the top dialog"
        : null;

    /// <summary>ExitCraftMode (@0x140ef4010, uiugccubepalettedialog.cpp:2421-2433): an open npc shop (0x4e3b) closes, else
    /// MyPC::SendCraftModeOff. One step a press.</summary>
    public void ExitCraftMode()
    {
        if (ShopOpen()) CloseShop?.Invoke();
        else CraftModeOff?.Invoke();
    }

    /// <summary>vfunc_15 (@0x140eea7c0), each frame: a focus rebuilds the list once, an expired timer shows its row.</summary>
    public void Tick()
    {
        if (!Loaded) return;
        if (searchEdited)
        {
            searchEdited = false;
            if (Host.Child("m_cubeSearch") is { } edit && Rt.ToString(Host.Get(edit, "text")) is var text && text != (Filter.Text ?? "")) SetSearchText(text);
        }
        if (focusActive)
        {
            RefreshCubeList(true);
            focusActive = false;
        }
        if (timerArmed && NowMs() - timerStart >= PreviewDelayMs)
        {
            timerArmed = false;
            UpdateCubePreview(timerValue);
        }
    }

    void ArmTimer(int n)
    {
        timerArmed = true;
        timerStart = NowMs();
        timerValue = Math.Max(n, 0);
    }

    void Focus(int index, int cubeId)
    {
        focusActive = true;
        focusIndex = Math.Max(index, 0);
        focusCube = cubeId;
    }

    /// <summary>Unk_CubeFocus::GetListIndex: the focused cube's row, else the index.</summary>
    int FocusRow()
    {
        if (focusCube == 0) return focusIndex;
        var c = Holder?.FindByItemId(focusCube);
        return c != null ? Math.Max(c.Index - 1, 0) : focusIndex;
    }

    public bool TimerArmed => timerArmed;
    public bool FocusActive => focusActive;

    /// <summary>FUN_140eefc50 (@0x140eefc50): what a change refreshes.</summary>
    public void Refresh(int state)
    {
        switch (state)
        {
            case 1: case 5: case 6: case 7: case 8: case 9: Focus(0, 0); break;
            case 10: Focus(0, Holder?.SelectedItemId ?? 0); break;
            case 2:
                if (Holder?.Selected?.Data is { HasMaidId: true }) Focus(0, Holder.SelectedItemId);
                else ArmTimer((Holder?.SelectedIndex ?? 0) - 1);
                break;
            case 3: case 4: ArmTimer((Holder?.SelectedIndex ?? 0) - 1); break;
        }
    }

    /// <summary>vfunc_28 (@0x140eeb860), after UIDialog's. The client's return value is 1 for OnItemChange, OnCubeTypeChange
    /// and OnDoubleClickCube and 0 otherwise; here every taken call is handled.</summary>
    public override bool OnCallback(string name, object[] args)
    {
        bool has = args is { Length: > 0 };
        switch (name.ToLowerInvariant())
        {
            case "onitemchange":
                if (has)
                {
                    int n = Rt.ToInt32(args[0]);
                    RequestCubeByIndex(n + 1);
                    ArmTimer(n);
                }
                return true;
            case "oncubetypechange":
                if (has)
                {
                    Filter.Category = (int)Rt.ToUint32(args[0]);
                    Filter.Box = args.Length > 1 ? (int)Rt.ToUint32(args[1]) : 0;
                    FillSortCategoryList();
                    FillMainCategoryList(Filter.Category);
                    FillSubCategoryList(Filter.Category, 0);
                    Refresh(7);
                }
                return true;
            case "onmaincategorychange":
                if (has)
                {
                    FillSubCategoryList(Filter.Category, Rt.ToInt32(args[0]));
                    Refresh(7);
                }
                return true;
            case "onsubcategorychange":
                if (has)
                {
                    Filter.Tag = (int)Rt.ToUint32(args[0]);
                    Refresh(7);
                }
                return true;
            case "onsortcategorychange":
                if (has)
                {
                    Filter.SortType = (int)Rt.ToUint32(args[0]);
                    Refresh(5);
                }
                return true;
            case "onuseablecube":
                if (has)
                {
                    Filter.UsableOnly = args[0] is true;
                    Refresh(8);
                }
                return true;
            case "onownershipcube":
                if (has)
                {
                    Filter.OwnedOnly = args[0] is true;
                    Refresh(9);
                }
                return true;
            case "onsearchcubeitem":
                if (has) SetSearchText(Rt.ToString(args[0]));
                return true;
            case "ondestroycubeitem":
                OnDestroyCubeItem();
                return true;
            case "onclickpreview":
                if (has && ItemOfRow((int)Rt.ToUint32(args[0]) + 1) is { } item && PreviewHudOn()) OpenPreview?.Invoke(item);
                return true;
            case "ondoubleclickcube":
                if (has) DoubleClick((int)Rt.ToUint32(args[0]) + 1);
                return true;
        }
        return false;
    }

    /// <summary>vfunc_45 (@0x140eeb500) "getTooltipFromItemID": the row's item as ASTooltip(pc, 8, 2), aligned 7, with the
    /// preview line.</summary>
    public override IDictionary<string, object> GetUserData(string name, object[] args)
    {
        if (!string.Equals(name, "getTooltipFromItemID", StringComparison.OrdinalIgnoreCase)) return base.GetUserData(name, args);
        if (!HasPc || args is not { Length: > 0 }) return null;
        if (ItemOfRow((int)Rt.ToUint32(args[0]) + 1) is not { } item) return null;
        var tip = new ItemTooltip(Host.Model, 8);
        if (!tip.Fill(item)) return null;
        tip.Data.SetTooltipAlign(7);
        tip.SetEnablePreview(item);
        return tip.Data;
    }

    /// <summary>The item of a row (1-based) as vfunc_45 / OnClickPreview build it: id, rank, uid, count and look.</summary>
    Item ItemOfRow(int index)
    {
        var cube = Holder?.FindByIndex(index);
        if (cube?.Info == null || Ctx?.Tables?.Items is not { } items) return null;
        var item = Item.CreatePlain(items, cube.ItemId, ItemTooltip.ItemRank(items, cube.ItemId));
        if (item == null) return null;
        item.Uid = cube.InstanceId;
        item.SetCountClamped((int)Math.Min(cube.Info.Count, int.MaxValue));
        SetLook(item, cube.Info.Look);
        return item;
    }

    static void SetLook(Item item, UgcLook look)
    {
        if (look == null) return;
        item.Record ??= new EquipItem { Id = item.ItemId, Uid = item.Uid, Rarity = item.Rarity, Amount = (int)item.Count };
        item.Record.HasUgc = true;
        item.Record.Ugc = look;
    }

    /// <summary>FUN_140eeca50 (@0x140eeca50): the filter's controls.</summary>
    void FillControls()
    {
        Filter.IncludeTagged = !InOwnersHouse;
        FillCubeTypeList();
        FillSortCategoryList();
        if (Host.Child("m_cubeTypeList") is { } types) Host.Set(types, "enabled", true);
        if (Host.Child("m_buyCube") is { } buy)
        {
            Host.Set(buy, "enabled", false);
            Host.Set(buy, "visible", false);
        }
        if (Host.Child("m_useable") is { } use)
        {
            Host.Set(use, "enabled", true);
            Host.Set(use, "selected", Filter.UsableOnly);
        }
        if (Host.Child("m_ownership") is { } own)
        {
            if (InOwnersHouse) Host.Set(own, "enabled", false);
            else
            {
                Host.Set(own, "enabled", true);
                Host.Set(own, "selected", Filter.OwnedOnly);
            }
        }
        bool lists = !Filter.IsBox;
        foreach (var n in CategoryLists)
            if (Host.Child(n) is { } l) Host.Set(l, "enabled", lists);
    }

    static readonly string[] CategoryLists = { "m_mainCategory", "m_subCategory", "m_sortCategory" };

    bool Delegated(int delegator) => !InOwnersHouse || delegator != 0;

    /// <summary>
    /// UIUGCCubePaletteDialog::GetCubeTypeRowPosition (@0x140eec4d0, uiugccubepalettedialog.cpp:1327-1356): for a cube
    /// category id, walks the menu table and returns root + m_cubeTypeList + getRendererAt(i) position when the row matches
    /// and is visible in the list; null otherwise (UIGuideEventArrowDialog::GetCubeTypePosition, uiguideeventarrow.cpp:863).
    /// </summary>
    public (double X, double Y)? GetCubeTypeRowPosition(int typeId)
    {
        if (IsClosed || Host?.Entity == null || typeId == -1) return null;
        var menus = Ctx?.Tables?.CubeCategories?.Menus;
        if (menus == null || menus.Count == 0) return null;
        var list = Host.Child("m_cubeTypeList");
        if (list == null) return null;
        for (int i = 0; i < menus.Count; i++)
        {
            var m = menus[i];
            if (!Delegated(m.Delegator) || m.Category != typeId) continue;
            var row = Host.Invoke(list, "getRendererAt", i);
            if (Rt.IsNullish(row)) return null;
            double x = Rt.ToNumber(Host.Get(Host.Entity, "x")) + Rt.ToNumber(Host.Get(list, "x")) + Rt.ToNumber(Host.Get(row, "x"));
            double y = Rt.ToNumber(Host.Get(Host.Entity, "y")) + Rt.ToNumber(Host.Get(list, "y")) + Rt.ToNumber(Host.Get(row, "y"));
            return (x, y);
        }
        return null;
    }

    /// <summary>FillCubeTypeList (@0x140eecfe0): the type table's menus the space allows.</summary>
    void FillCubeTypeList()
    {
        if (Host.Child("m_cubeTypeList") is not { } list || Ctx?.Tables?.CubeCategories is not { } t) return;
        var dp = Host.Get(list, "dataProvider");
        if (Rt.IsNullish(dp)) return;
        Host.Invoke(dp, "cleanUp");
        int n = 0;
        foreach (var m in t.Menus)
        {
            if (!Delegated(m.Delegator)) continue;
            Host.Invoke(dp, "push", new Dictionary<string, object>
            {
                ["label"] = m.Text ?? Ctx.Tables.UgcCubeCategoryName(m.Name) ?? "", ["categoryID"] = (uint)m.Category, ["filter"] = m.Filter,
            });
            n++;
        }
        Host.Set(list, "rowCount", (uint)Math.Min(n, ListRows));
        Host.Set(list, "selectedIndex", 0);
        Invalidate(list);
    }

    void Invalidate(object list)
    {
        Host.Invoke(list, "invalidate");
        Host.Invoke(list, "validateNow");
    }

    void ClearList(object list)
    {
        Host.Set(list, "enabled", false);
        var dp = Host.Get(list, "dataProvider");
        if (!Rt.IsNullish(dp)) Host.Invoke(dp, "cleanUp");
        Invalidate(list);
    }

    /// <summary>FillSortCategoryList (@0x140eed2d0): the sort table, disabled and empty for a box.</summary>
    void FillSortCategoryList()
    {
        if (Host.Child("m_sortCategory") is not { } list) return;
        if (Filter.IsBox) { ClearList(list); return; }
        Host.Set(list, "enabled", true);
        var dp = Host.Get(list, "dataProvider");
        if (Rt.IsNullish(dp) || Ctx?.Tables?.CubeCategories is not { } t) return;
        Host.Invoke(dp, "cleanUp");
        foreach (var s in t.Sorts)
            Host.Invoke(dp, "push", new Dictionary<string, object>
            {
                ["label"] = Ctx.Tables.UgcCubeCategoryName(s.Name) ?? "", ["sortOrder"] = s.Order,
            });
        Host.Set(list, "menuRowCount", (uint)Math.Min(t.Sorts.Count, SortRows));
        Host.Set(list, "selectedIndex", 0);
        Invalidate(list);
    }

    /// <summary>FillMainCategoryList (@0x140eede00): the type's tabs the space allows.</summary>
    void FillMainCategoryList(int type)
    {
        if (Host.Child("m_mainCategory") is not { } list) return;
        if (Filter.IsBox) { ClearList(list); return; }
        if (Ctx?.Tables?.CubeCategories?.GetTabs(type) is not { } tabs) return;
        Host.Set(list, "enabled", true);
        var dp = Host.Get(list, "dataProvider");
        if (Rt.IsNullish(dp)) return;
        Host.Invoke(dp, "cleanUp");
        int n = 0;
        foreach (var tab in tabs)
        {
            if (!Delegated(tab.Delegator)) continue;
            Host.Invoke(dp, "push", new Dictionary<string, object> { ["label"] = Ctx.Tables.UgcCubeCategoryName(tab.Name) ?? "" });
            n++;
        }
        Host.Set(list, "menuRowCount", (uint)Math.Min(n, CategoryRows));
        Host.Set(list, "selectedIndex", 0);
        Invalidate(list);
    }

    /// <summary>FillSubCategoryList (@0x140eee1c0): the main tab's children; the first one's category is the filter's tag.
    /// A box clears the tag.</summary>
    void FillSubCategoryList(int type, int main)
    {
        if (Host.Child("m_subCategory") is not { } list) return;
        if (Filter.IsBox)
        {
            Filter.Tag = 0;
            ClearList(list);
            return;
        }
        if (Ctx?.Tables?.CubeCategories?.GetTabs(type) is not { } tabs || main < 0 || main >= tabs.Count) return;
        Host.Set(list, "enabled", true);
        var dp = Host.Get(list, "dataProvider");
        if (Rt.IsNullish(dp)) return;
        Host.Invoke(dp, "cleanUp");
        int n = 0;
        foreach (var c in tabs[main].Children)
        {
            if (!Delegated(c.Delegator)) continue;
            if (n == 0) Filter.Tag = c.Category;
            Host.Invoke(dp, "push", new Dictionary<string, object>
            {
                ["label"] = Ctx.Tables.UgcCubeCategoryName(c.Name) ?? "", ["categorylist"] = (uint)c.Category,
            });
            n++;
        }
        Host.Set(list, "menuRowCount", (uint)Math.Min(n, CategoryRows));
        Host.Set(list, "selectedIndex", 0);
        Invalidate(list);
    }

    /// <summary>RefreshCubeList (@0x140eed620): the holder's cubes for the filter as {itemID, iconPath, itemLock, sale,
    /// paymentIcon, enableDBClick}; with <paramref name="select"/> the focused row is selected, asked for and previewed.</summary>
    public void RefreshCubeList(bool select)
    {
        if (Holder == null || Host.Child("m_cubeList") is not { } list) return;
        Holder.LoadCubes(Filter);
        // The client keeps CubeHolderManager across the session (mypc.cpp:4181 SelectFirstAllowed / cubecraft_2.cpp:722
        // SelectCube); here a new holder is made on palette open, so once LoadCubes fills it, select any already-held item.
        if (Holder.Selected == null && ActiveCraft?.Item is { ItemId: not 0 } held)
            Holder.SelectCube(held);
        var dp = Host.Get(list, "dataProvider");
        if (Rt.IsNullish(dp)) return;
        Host.Invoke(dp, "cleanUp");
        foreach (var c in Holder.Cubes)
        {
            if (c.Data == null || c.Housing == null) continue;
            var row = new Dictionary<string, object>
            {
                ["itemID"] = (uint)c.ItemId, ["iconPath"] = c.IconPath, ["itemLock"] = c.IsLocked,
            };
            long price = c.SalePrice, origin = c.OriginPrice;
            if (price < origin)
                // float math as the client (uiugccubepalettedialog.cpp:1499-1502): 1 - cur/max in float, x100, +0.5
                row["sale"] = ClientFormat.Format(CommonText(SaleText), (int)((1.0f - (float)price / (float)origin) * 100.0f + 0.5f));
            if (c.Buyable) row["paymentIcon"] = c.PaymentIcon;
            if (c.Data.HasCubeTextureMesh && !c.Info.HasUploadedLook) row["enableDBClick"] = true;
            Host.Invoke(dp, "push", row);
        }
        if (select)
        {
            int focus = FocusRow();
            Host.Set(list, "selectedIndex", focus);
            Invalidate(list);
            RequestCubeByIndex(focus + 1);
            ArmTimer(focus);
        }
        else Invalidate(list);
    }

    /// <summary>UpdateCubePreview (@0x140eeea80): the row's cube in m_cubePreview, or clearPreviewCube without one. In the
    /// owner's house the counts and the destroy button are not shown. The client puts the stock-and-placed count as
    /// itemCount and the owned count as itemMaxCount.</summary>
    public void UpdateCubePreview(int row)
    {
        if (Host?.Entity is not { } e) return;
        var cube = Holder?.FindByIndex(row + 1);
        if (cube == null)
        {
            Host.Invoke(e, "clearPreviewCube");
            return;
        }
        if (cube.Data == null || cube.Housing == null) return;
        bool hide = InOwnersHouse;
        int have = hide ? 0 : cube.OwnedCount;
        int placed = hide ? 0 : cube.StockAndPlacedCount;
        var obj = new Dictionary<string, object>
        {
            ["itemID"] = (uint)cube.ItemId, ["itemName"] = cube.Name, ["iconPath"] = cube.IconPath, ["itemLock"] = cube.IsLocked,
        };
        if (!hide && (!cube.Data.HasMaidId || have > 0))
        {
            obj["itemCount"] = (uint)placed;
            obj["itemMaxCount"] = (uint)have;
        }
        if (cube.Buyable)
        {
            obj["paymentIcon"] = cube.PaymentIcon;
            long price = cube.SalePrice, origin = cube.OriginPrice;
            obj["itemPrice"] = NumberText.Group(price.ToString(CultureInfo.InvariantCulture));
            if (price < origin) obj["originPrice"] = NumberText.Group(origin.ToString(CultureInfo.InvariantCulture));
        }
        if (cube.UgcUid > 0 && !hide && (uint)placed < (uint)have) obj["destroy"] = true;
        obj["selectedindex"] = row;
        Host.Invoke(e, "previewCube", obj);
    }

    /// <summary>SetSearchText (@0x140eef510).</summary>
    public void SetSearchText(string text)
    {
        Filter.Text = text ?? "";
        Refresh(6);
    }

    /// <summary>OnDestroyCubeItem (@0x140eef140): the selected cube's bag / storage item in a box 0x11; the first button
    /// (FUN_140eec330 @0x140eec330) sends FurnishingStorage 6 with its uid. The client reads the selection again at the answer
    /// (uiugccubepalettedialog.cpp:1287-1300), so a selection that changed under the box destroys an item the box never named;
    /// ours destroys the named one, or nothing when it is gone.</summary>
    public void OnDestroyCubeItem()
    {
        if (Holder?.SelectedInfo is not { } sel || Holder.FindItemByInstanceId(sel.InstanceId) is not { } item) return;
        long uid = sel.InstanceId;
        var box = new MessageBoxData(0x11)
        {
            Msg = ClientFormat.Format(CommonText(DestroyText), item.Count), EnterAllowed = false, ItemUid = item.Uid,
        };
        string name = new ItemTooltip(Host.Model, 0).Name(item);
        box.SetItemEntry(item, name, item.Rarity, (int)item.Count, -1, -1, 1, Host.Model.Tables.Items.TextColor);
        box.SetButtonLabelIds(0x475, 0x476, 0);
        box.Callback = (btn, _) =>
        {
            if (btn == 0 && Holder?.FindItemByInstanceId(uid) != null) Send?.Invoke(new FurnishingDestroyRequest(uid));
            return true;
        };
        ShowBox?.Invoke(box);
    }

    /// <summary>FUN_140eef560 (@0x140eef560): the cube of a row is asked for and the list's selection follows it.</summary>
    public void SelectRow(int row)
    {
        RequestCubeByIndex(row);
        if (Host.Child("m_cubeList") is not { } list) return;
        int count = Holder?.Cubes.Count ?? 0;
        if (count == 0) return;
        Host.Set(list, "selectedIndex", (int)Math.Min((uint)(row - 1), (uint)(count - 1)));
    }

    /// <summary>FUN_140eef670 (@0x140eef670): a digit key picks a row of the shown page; a row the space refuses gives the
    /// indoor / outdoor notice first (the row is still selected).</summary>
    public void SelectPageRow(int row)
    {
        if (Host.Child("m_cubeList") is not { } list) return;
        int index = Rt.ToInt32(Host.Get(list, "scrollPosition")) * 10 + row;
        if (Holder?.RowState(index) == 3)
            Notice?.Invoke(Ctx?.Field?.Invoke() is { IsIndoor: true } ? IndoorRefusedText : OutdoorRefusedText);
        Host.Set(list, "selectedIndex", index - 1);
    }

    /// <summary>FUN_140eef7e0 (@0x140eef7e0): a design item without an uploaded look opens the UGC item edit dialog, unless
    /// one of it is already in the stock or placed.</summary>
    void DoubleClick(int index)
    {
        if (EditDialogOpen()) return;
        var cube = Holder?.FindByIndex(index);
        if (cube?.Data is not { HasCubeTextureMesh: true } || cube.Info.HasUploadedLook) return;
        if (cube.StockAndPlacedCount > 0)
        {
            NoticeKey?.Invoke(DesignInstalledKey);
            return;
        }
        if (Ctx?.Tables?.Items is not { } items || Item.CreatePlain(items, cube.ItemId, ItemTooltip.ItemRank(items, cube.ItemId)) is not { } item) return;
        item.Uid = cube.InstanceId;
        item.SetCountClamped(cube.OwnedCount);
        SetLook(item, cube.Info.Look);
        OpenEditDialog?.Invoke(item);
    }

    /// <summary>RequestCubeByIndex (@0x140ef41b0): the row's cube is asked for when the craft holds another one; no cube
    /// puts the craft back in mode 1 (RequestCube 0 with 1). Nothing while a lift is held, and nothing for a row that is not
    /// there (:2467-2469): a search or a tab without a result leaves the cube in the hand.</summary>
    public void RequestCubeByIndex(int index)
    {
        if (ActiveCraft is not { } craft || craft.HoldsLift) return;
        if (Holder?.FindByIndex(index) is not { } row) return;
        var info = row.Info;
        if (info != null)
        {
            if (craft.Item?.InstanceId != info.InstanceId || (craft.Item?.ItemId ?? 0) != info.ItemId) RequestCube(craft, info);
        }
        else if (craft.Mode != 1) Send?.Invoke(new CubeCraftModeRequest(1));
    }

    /// <summary>Unk_PCCubeCraft::RequestCube (cubecraft_2.cpp:600): in mode 1 a RequestCube 0 with 0 first, then RequestCube 1
    /// with the item.</summary>
    void RequestCube(CubeCraftState.Craft craft, CubeItemInfo info)
    {
        craft.RequestPending = true;   // m_bPending = true (cubecraft_2.cpp:602) until SetCurrentItem answers
        if (craft.Mode == 1) Send?.Invoke(new CubeCraftModeRequest(0));
        Send?.Invoke(new CubeCraftItemRequest(info));
    }

    /// <summary>FUN_140ef37d0 (@0x140ef37d0): the craft's cube is placed and goes to the head of the recent box.</summary>
    public void Install()
    {
        if (ActiveCraft is not { } craft) return;
        ConfirmPlacement?.Invoke();
        if (craft.Item is { ItemId: not 0 } it) Holder?.Palette.AddHead(CubePalette.RecentBox, it.ItemId);
    }

    /// <summary>vfunc_14 (@0x140eeb130): an item came to the bag or the storage. A maid refreshes at once; otherwise the cubes of
    /// the item (and of its look for a design item) take its uid, the craft's cube too, then state 2.</summary>
    public void OnItemAdded(int itemId, long uid, long ugcUid)
    {
        if (!HasPc || Craft is not { InCubeMode: true } || ActiveCraft is not { } craft) return;
        var d = Ctx?.Data(itemId);
        if (d == null) return;
        if (d.HasMaidId) { Refresh(2); return; }
        foreach (var c in Holder.Cubes)
        {
            if (c.ItemId != itemId) continue;
            if (d.HasCubeTextureMesh && c.UgcUid != ugcUid) continue;
            c.Info.InstanceId = uid;
        }
        if (craft.Item is { } sel && sel.ItemId == itemId)
        {
            if (!d.HasCubeTextureMesh) sel.InstanceId = uid;
            else if (sel.Look is { } look && look.Uid == ugcUid) sel.InstanceId = uid;
        }
        Refresh(2);
    }

    /// <summary>vfunc_15 (@0x140eeb480), the item hub's vfunc_14: an item left (the storage's mode 4, scenestategame.cpp:2769).</summary>
    public void OnItemRemoved() => Refresh(3);

    /// <summary>A ConstructShowItem event added or removed a menu (AddMenu / RemoveMenu): the type list is filled again,
    /// as FillControls does on open, so an open palette shows the event's box or drops it.</summary>
    public void OnMenusChanged() => FillCubeTypeList();

    /// <summary>vfunc_16 (@0x140eeb4c0), the item hub's vfunc_15: an item's count changed (the storage's mode 7, :2794).</summary>
    public void OnItemCountChanged() => Refresh(4);

    /// <summary>FUN_140eec480 (@0x140eec480), from CUgcDownloadCube::ProcessResult (@0x141870220, ugcmanager_2.cpp:555-557): a
    /// cube look's file came, so a palette that may act shows its selected row's preview again.</summary>
    public void OnCubeLookDownloaded()
    {
        if (CanAct) Refresh(4);
    }

    /// <summary>SelectCubeByUid (@0x140eec0b0), the craft's answer: the cube of the uid is selected. A maid rebuilds the list
    /// first, selects its row and patches the craft's uid; then the cube is placed (FUN_140ef37d0).</summary>
    public void SelectCubeByUid(long uid)
    {
        if (!HasPc || Craft is not { InCubeMode: true } || Holder?.FindItemByInstanceId(uid) is not { } item) return;
        if (ActiveCraft is not { } craft) return;
        if (item.Data.HasMaidId)
        {
            RefreshCubeList(false);
            if (Holder.FindByInstanceId(uid) is not { } cube) return;
            SelectRow(cube.Index);
            if (craft.Item is { } sel && sel.ItemId == item.ItemId)
            {
                long look = item.Record is { HasUgc: true, Ugc: { } l } ? l.Uid : 0;
                if (!item.Data.HasCubeTextureMesh) sel.InstanceId = uid;
                else if (sel.Look is { } sl && sl.Uid == look) sel.InstanceId = uid;
            }
            Install();
            return;
        }
        Holder.SelectByInstanceId(uid);
        Install();
    }

    /// <summary>
    /// FUN_140ef2fb0 (@0x140ef2fb0, uiugccubepalettedialog.cpp:2219-2300), the Space key (0x39): nothing without an active craft,
    /// while its cube request is pending (GetPending, :2227) or with no cube selected; a locked cube shows notice 0xcac. The
    /// cube is placed (<see cref="Install"/>, FUN_140ef37d0) in plot mode 1 or 3, when more are owned than stocked and placed,
    /// with the construction unlocked (FUN_1410d55d0 / FUN_1408a07b0, <see cref="CubeCraftState.ConstructionUnlocked"/>) or in
    /// the owner's house (FUN_140930c50). A buyable cube is placed when "don't ask" was checked less than a day ago (0x15180 s)
    /// or it costs nothing; else, with no box up (FUN_14151f6e0), box 0x1a asks (<see cref="BuyCubeConfirmText"/>) with the
    /// cube as its item, yes/no, the "don't ask" check (Common 0x29f, disabled for JP) and the origin price struck when on
    /// sale; yes places it (FUN_140eec410). Any other cube shows notice 0xcad. The client checks no balance here: the server's
    /// build notice 0x22 opens the lack-merat box.
    /// STILL-OPEN: FUN_140930ce0, the last of the place tests.
    /// </summary>
    public bool PlaceOrBuySelected()
    {
        if (ActiveCraft is not { } craft || craft.RequestPending) return false;
        var cube = Holder?.Selected;
        if (cube == null) return false;
        if (cube.IsLocked)
        {
            Notice?.Invoke(0xcac);
            return false;
        }
        int plotMode = Ctx?.PlotMode?.Invoke() ?? 0;
        if (plotMode is 1 or 3 || cube.OwnedCount > cube.StockAndPlacedCount || Craft?.ConstructionUnlocked == true || InOwnersHouse)
        {
            Install();
            return true;
        }
        if (!cube.Buyable)
        {
            Notice?.Invoke(0xcad);
            return false;
        }
        long now = ServerTime?.Invoke() ?? 0, price = cube.SalePrice, origin = cube.OriginPrice;
        if ((LastDontAskCubeBuy?.Invoke() ?? 0) + 0x15180 > now || price == 0)
        {
            Install();
            return true;
        }
        if (NoBoxShown != null && !NoBoxShown()) return false;
        if (Ctx?.Tables?.Items is not { } items || Item.CreatePlain(items, cube.ItemId, 1) is not { } item) return false;
        SetLook(item, cube.Info?.Look);
        var box = MessageBoxQueue.Create(0x1a, BuyCubeConfirmText(cube), null, "");
        box.SetButtonPreset(1);
        box.ItemUid = item.Uid;
        box.SetItemEntry(item, BoxItemName(item), 1, 1, 1, (int)price, 1, items.TextColor);
        box.Check0Enabled = !(RegionJp?.Invoke() ?? false);
        box.SetCheckbox0(CommonText(0x29f), false);
        box.Callback = (btn, b) =>
        {
            // FUN_140eec410 (@0x140eec410, uiugccubepalettedialog.cpp:1303-1316): yes with IsCheckbox0Checked keeps the time, then places the cube
            if (btn != 0) return true;
            if (CheckboxChecked(b, 0)) SaveDontAskCubeBuy?.Invoke(ServerTime?.Invoke() ?? 0);
            Install();
            return true;
        };
        if (price < origin) box.Strike = NumberText.Group(origin.ToString(CultureInfo.InvariantCulture));
        ShowBox?.Invoke(box);
        return true;
    }

    /// <summary>GetBuyCubeConfirmMessage (:2534-2559): s_home_buycube_sale_and_install (origin, pay) when on sale, else
    /// s_home_buycube_and_install (pay); pay = FUN_1418fec00(price kind, price, true), origin grouped (FUN_1409404f0).
    /// A maid cube whose id the furnishing storage (FUN_1408fc1b0) or the cube stock (FUN_140dfcb00) already holds asks the
    /// same two texts with the "_confirm" suffix (:2545-2553).</summary>
    public string BuyCubeConfirmText(UgcCube cube)
    {
        if (cube?.Data == null) return "";
        long price = cube.SalePrice, origin = cube.OriginPrice;
        string pay = PayText?.Invoke(cube.PriceCount, price) ?? NumberText.Group(price.ToString(CultureInfo.InvariantCulture));
        string originText = NumberText.Group(origin.ToString(CultureInfo.InvariantCulture));
        var tables = Ctx?.Tables;
        string suffix = cube.Data.HasMaidId && Ctx?.Stock is { } stock
            && (stock.StoredCount(cube.ItemId) > 0 || stock.StockAmount(cube.ItemId) > 0) ? "_confirm" : "";
        return price < origin
            ? Quest.ClientFormat.Format(tables?.Common("s_home_buycube_sale_and_install" + suffix) ?? "", originText, pay)
            : Quest.ClientFormat.Format(tables?.Common("s_home_buycube_and_install" + suffix) ?? "", pay);
    }

    /// <summary>CItem::FUN_140527b10: the item's name.</summary>
    string BoxItemName(Item item) =>
        Host?.Model != null ? new ItemTooltip(Host.Model, 0).Name(item) : Ctx?.Tables?.ItemName(item.ItemId) ?? "";

    /// <summary>The palette's own hot keys of FUN_140eee630 (@0x140eee630, uiugccubepalettedialog.cpp:1623-1720):
    /// Space (0x39) installs/buys selected cube, A (0x1e, !MouseHasMode) toggles construct help (0x4e85),
    /// W (0x11, !MouseHasMode) / S (0x1f, !MouseHasMode) step lift up/down, page keys (0x7a / 0x7f) turn pages,
    /// F (0x21) selects next cube, digits 1-0 (2..11) pick a row of the page. True = taken.</summary>
    public bool HotKey(int dik)
    {
        if (!CanAct) return false;
        switch (dik)
        {
            case 0x39: PlaceOrBuySelected(); return true;
            case 0x1e:
                if (MouseHasMode != null && MouseHasMode()) return false;
                ToggleConstructHelp?.Invoke();
                return true;
            case 0x11:
                if (MouseHasMode != null && MouseHasMode()) return false;
                LiftUp?.Invoke();
                return true;
            case 0x1f:
                if (MouseHasMode != null && MouseHasMode()) return false;
                LiftDown?.Invoke();
                return true;
            case 0x7a: Holder.GoToPrevPage(); return true;
            case 0x7f: Holder.GoToNextPage(); return true;
            case 0x21: Holder.SelectNext(); return true;
        }
        if (dik is >= 2 and <= 11)
        {
            SelectPageRow(dik - 1);
            return true;
        }
        return false;
    }
}

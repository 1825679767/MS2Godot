using Ms2.Formats.World;
using Ms2.Ui;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// The build palette (UIUGCCubePaletteDialog 0x4f16, <see cref="UgcCubePaletteDialogController"/>). FUN_140ef4330
/// (uiugccubepalettedialog.cpp:2487-2519), called from MyPC::vfunc_135 on every cube mode change (mypc.cpp:1368) and from the dead
/// state (statedead.cpp:183), opens it while the pc is in the cube mode and its craft holds no lift (PC::FUN_141659690) and closes it
/// otherwise; here the same test runs each frame. Its lists read the session's furnishing storage and cube stock
/// (<see cref="Net.LiveSession.Furnishing"/>), whose item hub calls (scenestategame.cpp:2759-2794) reach its listener slots
/// 14-16; ResponseCube 0x32 selects a cube by uid (:10699-10706), and the palette's keys come from the session's cube key reader.
/// FUN_140ef4330's swap is <see cref="ApplyCubePaletteSwap"/>.
/// The swap also refreshes the open quiz buttons' cool time (:2496, :2507), once per change of the test.
/// The bag's item events do not reach it, as in the client: its UIItemEventListener overrides only slots 1, 14, 15 and 16
/// (uiugccubepalettedialog.h:145; the hub's vfunc_N reaches slot N+1, the bag's add/remove/change/move are slots 2-5, invenslot.h:89-92).
/// </summary>
public partial class HudScene
{
    UgcCubePaletteDialogController cubePalette;
    MovieDialog cubePaletteMovie;
    Net.LiveSession cubePaletteLive;

    bool CubePaletteOpen => cubePaletteMovie != null && cubePalette?.IsClosed == false;

    /// <summary>
    /// UIUGCCubePaletteDialog::vfunc_13's Enter (uiugccubepalettedialog.cpp:897-923), asked before the chat window's Return.
    /// The palette and the messenger are both dialogs of the key walk's layer 4 (UIDialog m_e0 = 4, uidialog.cpp:200, added
    /// at the open, :582), which UISwfEntityManager::FUN_1422d1c20 walks newest first (uiswfentitymanager.cpp:304); the
    /// palette's Enter is read only while it is the top-most dialog (FUN_1422d4e20 of m_20), so opened or raised after the
    /// messenger it takes Enter first (the box takes the focus, or its text becomes the search), and a chat window raised over
    /// it leaves Enter to the chat. The palette walks with a focused text field too (FUN_1422dc3b0(1)). GitHub issue #171.
    /// The top-most test is the layer's tail over every live dialog (<see cref="DialogGates.IsTop"/>), so a world map, party
    /// search or quest log opened over it keeps its Enter; a chat input that already has the focus (the whisper key, a pasted
    /// link, a group chat) keeps Enter to send its line, and a palette hidden under a talk reads no key
    /// (<see cref="UgcCubePaletteDialogController.EnterKeyLeftBy"/>).
    /// </summary>
    bool CubePaletteEnterKey(Godot.InputEvent e) =>
        e is Godot.InputEventKey { Pressed: true, Echo: false, Keycode: Godot.Key.Enter } && !UiFocus.IsTyping && CubePaletteOpen
        && cubePalette.EnterKey(MovieDialog.Live, ViewShown(cubePaletteMovie), AnyChatInputActive());

    /// <summary>UIUGCCubePaletteDialog::vfunc_13's Backspace: the search follows the shortened text; the key goes on to the movie.</summary>
    void CubePaletteBackspaceKey(Godot.InputEvent e)
    {
        if (e is Godot.InputEventKey { Pressed: true, Echo: false, Keycode: Godot.Key.Backspace } && !UiFocus.IsTyping && CubePaletteOpen)
            cubePalette.BackspaceKey(MovieDialog.Live, ViewShown(cubePaletteMovie), AnyChatInputActive());
    }

    /// <summary>A shown chat window (a messenger or a group chat) whose input has the focus.</summary>
    bool AnyChatInputActive()
    {
        foreach (var (m, c) in messengers) if (MovieDialog.IsViewShown(m) && c.InputActive) return true;
        foreach (var (m, c) in groupWindows) if (MovieDialog.IsViewShown(m) && c.InputActive) return true;
        return false;
    }

#if MS2_TESTHOOKS
    /// <summary>Scripted runs: the palette is open, loaded, and has run its initial list refresh.</summary>
    public bool CubePaletteReadyScripted => CubePaletteOpen && cubePalette.Host?.Entity != null && !cubePalette.FocusActive;

    /// <summary>Scripted runs: the search box (m_cubeSearch) focus and text, the palette's search text, the listed rows and the
    /// first row's name; null with the palette shut.</summary>
    public (bool Focused, string Box, string Search, int Listed, string First)? CubePaletteSearchScripted()
    {
        if (!CubePaletteOpen || cubePalette.Host?.Child("m_cubeSearch") is not { } edit) return null;
        var cubes = cubePalette.Holder?.Cubes;
        return (Ms2.Avm2.Rt.ToNumber(cubePalette.Host.Get(edit, "focused")) != 0, Ms2.Avm2.Rt.ToString(cubePalette.Host.Get(edit, "text")),
            cubePalette.Filter.Text, cubes?.Count ?? 0, cubes is { Count: > 0 } ? cubes[0].Name : null);
    }

    /// <summary>Scripted runs: why the palette's Enter is left (or "open"), the top-most dialog, the palette's key and the text focus.</summary>
    public string CubePaletteEnterGateScripted() =>
        $"gate {cubePalette.EnterKeyGate() ?? cubePalette.EnterKeyLeftBy(MovieDialog.Live, ViewShown(cubePaletteMovie), AnyChatInputActive()) ?? "open"}, "
        + $"layer top {DialogGates.TopEntity(MovieDialog.Live, 4)?.Movie}, chat input {AnyChatInputActive()}, top {hudModel?.TopLayer}, palette {cubePalette.Host?.Id}, typing {UiFocus.IsTyping} (focus {GetViewport()?.GuiGetFocusOwner()?.GetPath()}), text field {Ms2.Ui.InputBlock.TextFieldFocused()}";

    /// <summary>Scripted runs: the search box's text set as typing would leave it (for a run where the typed keys miss the box).</summary>
    public void CubePaletteSearchTextScripted(string text)
    {
        if (CubePaletteOpen && cubePalette.Host?.Child("m_cubeSearch") is { } edit) cubePalette.Host.Set(edit, "text", text);
    }
    /// <summary>Scripted runs: the main chat window's input focused without raising the window (as its whisper key does);
    /// false without one.</summary>
    public bool FocusChatInputScripted()
    {
        if (messengers.Count == 0) return false;
        var c = messengers[0].Side;
        if (!c.InputActive)
        {
            foreach (int dik in c.Model?.Keys?.KeysOfAction(MessengerController.ActionWhisper) ?? System.Array.Empty<int>())
                if (c.OnKey(dik, false)) break;
            if (!c.InputActive) c.OnKey(MessengerController.DikReturn, false);
        }
        return c.InputActive;
    }

    /// <summary>Scripted runs: every chat input lets its focus go (the input's Escape).</summary>
    public void ReleaseChatInputsScripted()
    {
        foreach (var (_, c) in messengers) if (c.InputActive) c.OnKey(0, true);
        foreach (var (_, c) in groupWindows) if (c.InputActive) c.OnKey(0, true);
    }

    public bool ChatInputActiveScripted => AnyChatInputActive();

    public void OpenWorldMapScripted()
    {
        if (!WorldMapOpen) OpenWorldMap();
    }
#endif

    /// <summary>Scripted runs: the open palette's row of the item is picked as a click on it would (FUN_140eef560). The palette
    /// opens on its remembered focus row, which asks for that row's cube, so a scripted build mode with another item picks its
    /// row afterwards. A row of the item with an uploaded look (a design from the furnishing storage) is taken first; when the
    /// shown list has no row of the item, each type tab is clicked in turn (OnCubeTypeChange with its box, the list rebuilt at
    /// once) until one has it. Returns whether a row of the item was picked.</summary>
    public bool CubePaletteSelectItemScripted(int itemId)
    {
        if (!CubePaletteOpen) return false;
        var cube = ScriptedRowOf(itemId);
        if (cube == null && cubePalette.Ctx?.Tables?.CubeCategories?.Menus is { } menus)
            foreach (var m in menus)
            {
                cubePalette.OnCallback("oncubetypechange", new object[] { (uint)m.Category, (uint)m.Filter });
                cubePalette.RefreshCubeList(false);
                if ((cube = ScriptedRowOf(itemId)) != null) break;
            }
        if (cube == null) return false;
        cubePalette.SelectRow(cube.Index);
        return true;
    }

    Ms2.Ui.Hud.UgcCube ScriptedRowOf(int itemId)
    {
        Ms2.Ui.Hud.UgcCube plain = null;
        if (cubePalette.Holder?.Cubes is not { } cubes) return null;
        foreach (var c in cubes)
            if (c.ItemId == itemId)
            {
                if (c.Info?.HasUploadedLook == true) return c;
                plain ??= c;
            }
        return plain;
    }

    /// <summary>Per frame: FUN_140ef4330's test, then the open palette's vfunc_15.</summary>
    void TickCubePalette()
    {
        var live = Net.LiveSession.Instance;
        bool want = live != null && hudModel.HasLocalPlayer && live.CubeCraft.InCubeMode && live.CubeCraft.Current is not { HoldsLift: true };
        if (want && !CubePaletteOpen) OpenCubePalette(live);
        else if (!want && cubePaletteMovie != null) CloseCubePalette();
        cubePalette?.Tick();
    }

    void OpenCubePalette(Net.LiveSession live)
    {
        CloseCubePalette();
        var tables = hudModel.Tables;
        live.ConstructShowItems.Boxes.RecentOf(live.CharacterId);
        var ctx = new CubePaletteContext
        {
            Tables = tables,
            Boxes = live.ConstructShowItems.Boxes,   // s_mapBoxes, the session's
            Stock = live.Furnishing,
            HasPc = () => hudModel.HasLocalPlayer,
            PcVip = () => 0,   // PC::FUN_141663080 reads m_n119c, set only on the Tencent build (NametagSymbols)
            CubeLocked = live.CubeCraft.IsItemLocked,
            PlotMode = () => live.CubeMap?.PlotMode ?? 0,
            PlacedById = id => player?.Cubes?.Cells?.CountCubesByItemId(id) ?? 0,
            PlacedByIdAndOwner = (id, look) => player?.Cubes?.Cells?.CountCubesByItemIdAndOwner(id, look) ?? 0,
            PlacedByUid = uid => player?.Cubes?.Cells?.HasInstance(uid) ?? 0,
            Field = () => live.FieldId is int f ? FieldData.FindById(assets.Packs, f) : null,
            GradeCleared = (id, grade) => live.Achieves.IsGradeCleared(id, grade),
            AchieveLocks = id => live.Achieves.Find(id) is { Data.Locking: not 0 },
            CraftMode = () => live.CubeCraft.Current?.Mode ?? 0,
            BagItemByUid = uid => live.Inventory?.FindByUid(uid) is { } e ? InventoryController.ToItem(e, tables.Items) : null,
            InOwnersHouse = () => live.Housing.InOwnersHouse,
            SalePrice = row => live.SaleHousings.SalePrice(row.Filter, row.MoneyType, row.Price),
        };
        var holder = new CubeHolder(ctx);
        var c = cubePalette = new UgcCubePaletteDialogController
        {
            Ctx = ctx,
            Holder = holder,
            Craft = live.CubeCraft,
            Dead = () => live.Me.Dead,
            Building = () => live.CubeCraft.Current is { HoldsLift: true },
            Send = live.SendCubePalette,
            Notice = id => SystemNoticeText(tables.Common(id)),
            NoticeKey = key => SystemNoticeText(tables.Common(key)),
            PreviewHudOn = () => itemPreviewHudOn,
            OpenPreview = item => OpenItemPreview(item, 0),
            EditDialogOpen = () => ugcItemEdit is { IsClosed: false },
            OpenEditDialog = item => OpenUgcItemEdit(item.Uid),
            ConfirmPlacement = () => live.ConfirmPlacement(),
            LiftUp = () => live.CubeLiftStep(true),
            LiftDown = () => live.CubeLiftStep(false),
            MouseHasMode = () => Ms2Godot.Field.Active?.MouseMode ?? false,
            ServerTime = () => live.ServerTime,
            LastDontAskCubeBuy = () => GameOptions.Etc.LastCheckDontAskCubeBuy,
            SaveDontAskCubeBuy = time =>
            {
                GameOptions.Etc.LastCheckDontAskCubeBuy = time;
                GameOptions.SaveCharacterSettings();
            },
            PayText = (kind, amount) => Ms2.Ui.Shop.ShopController.FormatCurrencyPrice(tables, hudModel.IsFeatureEnabled(Feature.RedMerat),
                kind == 3 && hudModel.IsFeatureEnabled(0x61) ? 10 : kind, amount),
            RegionJp = () => GameOptions.RegionIndex == 1,
            ToggleConstructHelp = () => SetConstructHelp(!ConstructHelpOpen),
            ShopOpen = () => ShopOpen,
            CloseShop = () => shop.Close(),
            CraftModeOff = () => live.SendCraftModeOff(),
            AdventureLevel = () => hudModel.IsFeatureEnabled(StageMargins.AdventureLevelFeature),
        };
        holder.SelectRow = c.SelectRow;
        live.CubeSelection.Attach(holder);   // the session's one selection (CubeHolderManager)
        cubePaletteLive = live;
        live.Furnishing.Added += OnCubePaletteAdded;
        live.Furnishing.Removed += OnCubePaletteRemoved;
        live.Furnishing.Changed += OnCubePaletteCountChanged;
        live.ConstructShowItems.Changed += OnCubePaletteMenusChanged;
        Net.ProfileImageService.Looks.Ready += OnCubePaletteLookReady;
        live.PaletteSelectUid = c.SelectCubeByUid;
        live.PaletteHotKey = c.HotKey;
        live.PalettePlace = c.PlaceOrBuySelected;
        var m = cubePaletteMovie = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        c.Unloaded += () =>
        {
            if (cubePaletteMovie == m) CloseCubePalette();
        };
        uiRoot.AddChild(m);
        ApplyCubePaletteSwap(true);
    }

    /// <summary>FUN_140ef4330 (@0x140ef4330, uiugccubepalettedialog.cpp:2487-2519): the quick slot / main menu (0x4e28) goes
    /// against the build palette (0x4f16), the main player info (0x4e5f) takes hide reason 1 while the palette is open
    /// (SetHideReason(1, bShow)), and the OX quiz cool time (0x4f7d), the home menu (0x4f7c), the home info (0x4ed8,
    /// FUN_1412c72d0 = <see cref="HomeInfoDialogController.Fill"/>) and the housing point fold button (0x4f28) refresh.</summary>
    void ApplyCubePaletteSwap(bool paletteOpen)
    {
        // CloseDialog(0x4e28) at :2510, OpenDialog(0x4e28) at :2500: the movie stays loaded, hidden and read closed by the guide
        if (gameMenu != null) gameMenu.SwappedClosed = paletteOpen;
        if (gameMenuMovie != null && Godot.GodotObject.IsInstanceValid(gameMenuMovie)) gameMenuMovie.Visible = !paletteOpen;
        playerInfo?.SetHideReason(1, !paletteOpen);
        if (HomeMenuOpen) homeMenu.Refresh(paletteOpen);
        if (oxQuizMovie != null && oxQuiz != null) oxQuiz.RefreshCoolTime();
        if (HomeInfoOpen) homeInfo.Fill();
        if (HousingPointOpen) housingPoint.RefreshFoldButton();
    }

    /// <summary>Build notice 0x22 (ShowBuildNotice, cubemapinformationservice_head.cpp:308-311): CUIService::ShowLackMeratAsk.</summary>
    void LackMeratAsk() => SmartPushNotices.ShowLackMeratAsk();

    void OnCubePaletteAdded(FurnishingStock.Stored s) => cubePalette?.OnItemAdded(s.ItemId, s.Uid, s.Look?.Uid ?? 0);
    void OnCubePaletteRemoved(long uid) => cubePalette?.OnItemRemoved();
    void OnCubePaletteCountChanged(long uid) => cubePalette?.OnItemCountChanged();
    void OnCubePaletteMenusChanged() => cubePalette?.OnMenusChanged();
    /// <summary>CUgcDownloadCube::ProcessResult's end (ugcmanager_2.cpp:555-557). The loads of mount looks come here too: they
    /// only show the selected row's preview again.</summary>
    void OnCubePaletteLookReady(string key, System.Collections.Generic.IReadOnlyList<long> ids) => cubePalette?.OnCubeLookDownloaded();

    /// <summary>The session's hooks into the palette go; also from the scene's leave, where the movie goes with the tree but the
    /// session (kept across a warp that builds a new hud) would otherwise keep calling this hud's palette.</summary>
    void UnhookCubePalette()
    {
        if (cubePaletteLive is not { } live) return;
        live.CubeSelection.Detach();
        live.Furnishing.Added -= OnCubePaletteAdded;
        live.Furnishing.Removed -= OnCubePaletteRemoved;
        live.Furnishing.Changed -= OnCubePaletteCountChanged;
        live.ConstructShowItems.Changed -= OnCubePaletteMenusChanged;
        Net.ProfileImageService.Looks.Ready -= OnCubePaletteLookReady;
        live.PaletteSelectUid = null;
        live.PaletteHotKey = null;
        live.PalettePlace = null;
        live.CubeKeys.PaletteClosed();
        cubePaletteLive = null;
    }

    void CloseCubePalette()
    {
        bool wasOpen = cubePaletteMovie != null;
        UnhookCubePalette();
        var c = cubePalette;
        var m = cubePaletteMovie;
        cubePalette = null;
        cubePaletteMovie = null;
        if (c is { IsClosed: false }) c.Close();   // vfunc_67: the focus, the timer and the filter go
        if (m == null) return;
        m.Host.Unload();
        m.QueueFree();
        if (wasOpen) ApplyCubePaletteSwap(false);
    }
}

using System;
using System.Collections.Generic;
using Ms2.Ui.Guide;
using Ms2.Ui.Hud;
using Ms2.Ui.Touch;

namespace Ms2Godot.Ui;

/// <summary>
/// The guide's dialog reads over this HUD (<see cref="Ms2Godot.Net.IGuideHudState"/>): each condition's
/// CUIService::FindObject of the dialog's id, then the dialog's own getter. Set on the session with the guide's pane.
/// Also holds the guide's arrow position sources (kinds 7-12, uiguideeventarrow.cpp:582-587) and OpenDialog dispatch
/// (CGuideActionOpenDialog::vfunc_3, guideaction.cpp:377-392).
/// </summary>
public partial class HudScene : Ms2Godot.Net.IGuideHudState
{
    /// <summary>Unk_BreakDialog&lt;UIInventoryDialog&gt;(0x4e2d) and vfunc_55 == 0 (unit_1413a76f0.cpp:137-139): the open
    /// inventory's tab (m_194) in the client's own tab numbers (the GMS2 client's differ from 8 up, InventoryController.SelectedTab).</summary>
    public int? InventoryTab =>
        inventory != null && inventoryMovie != null && !inventory.IsClosed ? inventory.SelectedTab : null;

    /// <summary>CGuideConditionCanObserveMode::vfunc_3 (unit_1413a9df0.cpp:404-410): UIPartyDialog::IsObserveModeAvailable.</summary>
    public bool? CanObserveMode => party?.IsObserveModeAvailable();

    /// <summary>CGuideConditionChatEmoticon::vfunc_3 (unit_1413a9df0_2.cpp:993-996): UIChatEmoticonDialog +0x178 non-empty.</summary>
    public bool? ChatEmoticonFlag => chatEmoticon?.HasNewGroups;

    /// <summary>GetUIDialog&lt;UIMasteryDialog&gt;(0x4f1e): the controller, built with the HUD; its getter answers -1 without the movie.</summary>
    public int? MasteryMainTab => mastery?.MainTabIndex();
    public int? MasterySubTab => mastery?.SubTabIndex();

    /// <summary>CGuideConditionMentoringPage::vfunc_3 (unit_1413a9df0_2.cpp:726-741): UIMentoringDialog (0x4f4b) open, visible and showing page.</summary>
    public bool MentoringPageShown(string page) =>
        MentoringOpen && mentoring.EntityShown && string.Equals(mentoring.Page, page, StringComparison.Ordinal);

    /// <summary>CGuideConditionPlayInstrumentHasSelectItem / TabIndex (unit_1413a9df0_2.cpp:614-641): UIPlayInstrumentDialog (0x4eec).</summary>
    public bool? InstrumentHasScore => instrumentDialog?.HasAnyScore;
    public int? InstrumentTab => instrumentDialog?.SelectedTabIndex;

    /// <summary>FindGameMenuDialog(0x4e28) (unit_1413a9df0_2.cpp:521): the HUD's game menu, an always-on dialog.</summary>
    public bool? MenuExpanded(string name) => gameMenu?.IsMenuExpanded(name);

    /// <summary>CGuideActionGameMenuLimit::vfunc_3 (@0x141385ff0, guideaction.cpp:1306-1315): FindGameMenuDialog(0x4e28) and
    /// Unk_GaGetUI(0x4f63), the pad menu's controller kept after its close as the client's dialog object.</summary>
    public void SetGuideMenuEnable(int menuId, int enable) => GameMenuLimitAction.Apply(gameMenu, gamePadMenu, menuId, enable);

    /// <summary>The live run's pointer over the game menu's top entry holding <paramref name="menuId"/>, which opens its
    /// dropdown (the mouse-over the guide's "hover to expand menu" arrow asks for); the top entry's name, null without a hit.</summary>
    internal string HoverGameMenuGroupScripted(int menuId)
    {
        if (gameMenu?.Table is not { } table || table.Find(table.FindTopId(menuId))?.Name is not { } name) return null;
        return HoverGroupDropdown(name) ? name : null;
    }

    /// <summary>The open dropdown's list renderer of <paramref name="menuId"/> (SystemDropdown's list, put on the stage by
    /// PopUpManager.show, one GameMenuRenderer per entry named by it): its CLIK enabled and the frame label it shows, for
    /// the live log; null when no renderer of that name is up.</summary>
    internal string GameMenuRendererScripted(int menuId)
    {
        if (gameMenuMovie?.Host.Entity is not Ms2.Avm2.Flash.AsDisplayObject root || gameMenu?.Table.Find(menuId)?.Name is not { } name) return null;
        var h = gameMenuMovie.Host;
        var from = h.Get(root, "stage") as Ms2.Avm2.Flash.AsDisplayObject ?? root;
        return Descendant(h, from, name) is { } r
            ? $"renderer {name} enabled {Ms2.Avm2.Rt.ToString(h.Get(r, "enabled"))}, frame {Ms2.Avm2.Rt.ToString(h.Get(r, "currentLabel"))}"
            : null;
    }

    /// <summary>Whether the game menu's top entry holding <paramref name="menuId"/> has its dropdown open.</summary>
    internal bool GameMenuGroupExpandedScripted(int menuId) =>
        gameMenu?.Table is { } table && table.Find(table.FindTopId(menuId))?.Name is { } name && gameMenu.IsMenuExpanded(name);

    /// <summary>The live log's read-back of the kept game menu and pad menu states of an entry.</summary>
    public string GuideMenuState(int menuId) =>
        $"game menu {(gameMenu == null ? "none" : gameMenu.IsMenuEnabled(menuId) ? "on" : "off")}, pad menu {(gamePadMenu == null ? "none" : gamePadMenu.IsMenuEnabled(menuId) ? "on" : "off")}";

    /// <summary>CItemData's record, type, icon code and HasCubeTextureMesh, as the guide's equip and inventory checks read them.</summary>
    public Ms2.Ui.Items.ItemData GuideItemData(int itemId) => hudModel?.Tables.Items.Get(itemId);
    public int ItemType(int itemId) => hudModel?.Tables.Items.Get(itemId)?.Type ?? 0;
    public int ItemIconCode(int itemId) => hudModel?.Tables.Items.Get(itemId)?.IconCode ?? 0;
    public bool ItemHasCubeTextureMesh(int itemId) => hudModel?.Tables.Items.Get(itemId)?.HasCubeTextureMesh ?? false;
    public string ItemFunctionScripted(int itemId) => hudModel?.Tables.Items.Get(itemId)?.FunctionName ?? "";

    // ---- guide arrow kinds 7-12 (uiguideeventarrow.cpp:582-587, :781-871) -----------------------------------------------

    /// <summary>GetMinimapMarkerPosition (@0x14195eee0, uiguideeventarrow.cpp:796-816): kind 7 player, kind 8 portal id.</summary>
    (double X, double Y)? GuideMinimapMarkerPos(int kind, int portalId) => minimapSide?.GuideMarkerPosition(kind, portalId);

    /// <summary>Ours: a quick slot's round button while the touch controls are up (while another page shows the page button, or
    /// with the compact controls that page's dot), for the arrow at a skill's slot: the upper edge's middle, in stage units.</summary>
    (double X, double Y)? GuideTouchSlotPos(int slot)
    {
        if (!touchUp) return null;
        var b = touchReader.ButtonOf(slot);
        if (b == TouchButton.None && touchLayout.IsCompact && slot is >= 0 and < TouchLayout.Slots)
        {
            var (x, y, r) = touchLayout.Dot(slot / touchLayout.PagePlaces);
            return (x / u, (y - r) / u);
        }
        if (!touchLayout.Shown(b)) return null;
        return (touchLayout.X(b) / u, (touchLayout.Y(b) - touchLayout.Radius(b)) / u);
    }

    /// <summary>GetHouseMarkPosition (@0x14195f270, uiguideeventarrow.cpp:819-834): mark world pos projected at UI scale without pitch shift.</summary>
    (double X, double Y)? GuideHouseMarkPos(int group)
    {
        if (houseMark?.FindPosition(group) is not { } pos) return null;
        return ProjectActionTarget(pos) is { } pt ? (pt.X, pt.Y) : null;
    }

    /// <summary>GetPartyDialogPosition (@0x14195f3a0, uiguideeventarrow.cpp:837-848) -> UIPartyDialog::FUN_141a75680.</summary>
    (double X, double Y)? GuidePartyCameraPos() => party?.GuideCameraButtonPosition();

    /// <summary>GetMessengerTargetPosition (@0x14195f530, uiguideeventarrow.cpp:851-860): UIMessengerBrowser::GetFirstWindow root.</summary>
    GuideNode GuideMessengerFirstWindow() =>
        ChatLog?.Windows is { Count: > 0 } w ? GuideControllerDialog.Of(w[0])?.Root : null;

    /// <summary>GetCubeTypePosition (@0x14195f5a0, uiguideeventarrow.cpp:863-871): UIUGCCubePaletteDialog::GetCubeTypeRowPosition.</summary>
    (double X, double Y)? GuideCubeTypeRowPos(int typeId) => cubePalette?.GetCubeTypeRowPosition(typeId);

    // ---- guide OpenDialog (CGuideActionOpenDialog::vfunc_3 @0x141383070, guideaction.cpp:377-392) ----------------------

    /// <summary>CUIService::OpenDialog(id) for CGuideActionOpenDialog: opens only when currently closed.</summary>
    void OpenGuideDialogById(int id)
    {
        if (FindGuideDialogOf(id) is { IsOpen: true }) return;
        switch (id)
        {
            case 0x4ef3: OpenGameOption(0); return;
            case 0x4f18: OpenLearningQuest(); return;
            case 0x4f1c: OpenDungeonSearch(); return;
            case 0x4f84: OpenDungeonControlCenter(); return;
            case 0x4ed8: OpenHomeInfo(); return;
            case 0x4e85: SetConstructHelp(true); return;
            case ClosetDialogController.UiId: ToggleCloset(); return;
            case 0x4ee6: OpenFishingBook(); return;
            case KeySettingSelectController.UiId: OpenKeySettingSelect(); return;
            case KeyboardGuideDialogController.UiId: OpenKeyboardGuide(); return;
            case TimeRunEventDialogController.UiId: OpenTimeRun(); return;
            default: GameMenuToggle(id); return;
        }
    }

    /// <summary>CGuideActionOpenDialog::vfunc_3 (@0x141383070, guideaction.cpp:385-390): opens a closed dialog by type name.</summary>
    void OpenGuideDialogByName(string name)
    {
        if (string.IsNullOrEmpty(name) || FindGuideDialog(name) is { IsOpen: true }) return;
        if (GuideDialogNames.IdByName.TryGetValue(name, out int id)) OpenGuideDialogById(id);
    }
}

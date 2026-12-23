using Ms2.Net.Packets;

namespace Ms2.Ui.Hud;

/// <summary>One button of the bag's tab bar: its label and tooltip text (string table keys or plain texts) and the inventory tab.</summary>
public sealed record BagTab(string Label, string Tooltip, int Tab);

/// <summary>
/// The window <see cref="InventoryController"/> drives when the bag is not its movie (<see cref="BagUiMode.Native"/>): what the
/// controller otherwise sets on the movie's objects. The controller keeps the bag's logic and packets; the window only shows
/// it and reports input back through <see cref="UiController.OnCallback"/> and <see cref="InventoryController.SelectTabButton"/>.
/// </summary>
public interface IBagWindow
{
    /// <summary>Makes the window on its host's stage and gives the clip the dialog's placing, layer and drag work on.</summary>
    Ms2.Avm2.AsObject Open(UiHost host);

    /// <summary>The window can be moved by its title bar (off in the tutorial's fixed place).</summary>
    void SetCanDrag(bool on);
    /// <summary>The size the window is centred on the stage by.</summary>
    (double Width, double Height) CentredSize { get; }
    /// <summary>The window covers the whole screen and stays at its corner.</summary>
    bool FillsStage => false;

    void SetTabs(IReadOnlyList<BagTab> tabs);
    /// <summary>The bag opened on the tab button (initData).</summary>
    void Start(int tabButton, bool devMode);
    /// <summary>Selects a tab button as a click on it does.</summary>
    void SelectTab(int tabButton);
    void SetTabNew(int tabButton, bool on);

    void SetButtons(InventoryButtonState state);
    bool BreakEnabled { get; }
    void SetBreakTooltip(string text);
    /// <summary>Takes a button (by its name in the movie) off the window; <see cref="LayoutButtons"/> closes the gap.</summary>
    void HideButton(string name);
    void LayoutButtons();

    void SetMesos(string text);
    void SetExpandText(string text);
    void PlayExpandEffect();

    /// <summary>The bag built again with this many slots; the window reads each slot when it draws it.</summary>
    void SetSlots(int count);
    void SlotChanged(int slot);
    void ScrollToRow(int row);
    /// <summary>The search found a slot: it comes into the view.</summary>
    void ShowSlot(int slot) => ScrollToRow(slot / BagWindow.Columns);
    void CooldownStart(int slot, float remain, float total);
    void CooldownEnd(int slot);

    string SearchText { get; }
    bool SearchFocused { get; }
    void FocusSearch(bool on);
    void ClearSearch();
    void SetCandidates(IReadOnlyList<string> names);
    /// <summary>The window itself takes or drops the keyboard focus.</summary>
    void FocusWindow(bool on);
}

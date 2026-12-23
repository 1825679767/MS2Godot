using Ms2.Avm2;
using Ms2.Formats.Text;
using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>
/// The bag's item search (uiinventorydialog.cpp): the search input's candidates as it changes (OnSearchTextChanged), the
/// search by the button (OnItemSearch) or Enter (vfunc_13), which scrolls to the first slot whose item has the searched
/// name and marks every such slot (updateIconSearchOn), or empties the input and shows "no item" (box 0x937).
/// </summary>
public sealed partial class InventoryController
{
    /// <summary>m_1d8: the search's text form (<see cref="JamoSearchText"/>), "" when none; cleared by OnLoadComplete and
    /// every manual bag rebuild (FUN_14199ba10).</summary>
    string searchText = "";
    /// <summary>Preserves <see cref="searchText"/> across the programmatic tab switch performed by cross-tab search.</summary>
    bool keepSearchOnRebuild;

    /// <summary>GetSearchText @0x14199abe0.</summary>
    public string SearchText => searchText;

    /// <summary>The rows the last candidate list had (m_rowCount: at most 5).</summary>
    public int CandidateRows { get; private set; }

    MovieSearchField movieSearch;
    /// <summary>m_1e0: the search field of the window, the native one's or the movie's m_inputSearch.</summary>
    IItemSearchField SearchField => Native != null ? Native : movieSearch;

    /// <summary>OnLoadComplete's m_inputSearch (FUN_140bbe940) and its change handler; the native window calls
    /// <see cref="OnSearchTextChanged"/> itself.</summary>
    void BindSearchInput()
    {
        searchText = "";
        movieSearch = Native == null ? MovieSearchField.Bind(Host, "m_inputSearch", OnSearchTextChanged) : null;
    }

    /// <summary>OnSearchTextChanged @0x14199a620 (:1232): the shown tab's matching item names (<see cref="FindMatchingItemNames"/>)
    /// are the candidates (<see cref="ItemSearch.ShowCandidates"/>).</summary>
    public void OnSearchTextChanged()
    {
        if (Host?.Entity == null) return;
        if (ItemSearch.ShowCandidates(SearchField, FindMatchingItemNames) is { } rows) CandidateRows = rows;
    }

    /// <summary>FindMatchingItemNames @0x14199c610 (uiinventorydialog.cpp:1645): intentional QoL extension over the client,
    /// which only scans the current tab (GetItemsInCategory(m_194)). Scans the shown tab first in slot order (using
    /// <see cref="ShownItemAt"/> for waiting moves), then every other visible bag tab in button order, collecting each
    /// unique item name whose lower-cased text form holds the search.</summary>
    public List<string> FindMatchingItemNames(string form)
    {
        return View == null || Model == null ? new List<string>() : nameForms.Matching(form, HeldNames());
    }

    readonly ItemNameForms nameForms = new();

    string NameOf(Item item) => ItemTooltip.FormatName(Model.Tables, item);

    IEnumerable<string> HeldNames()
    {
        for (int t = -1; t < tabs.Count; t++)
        {
            int tab = t < 0 ? View.Tab : tabs[t].Tab;
            if (t >= 0 && tab == View.Tab) continue;
            var cells = View.Cells(tab);
            for (int i = 0; i < cells.Count; i++)
            {
                long uid = tab == View.Tab ? (ShownItemAt(i)?.Uid ?? 0) : (cells[i].Empty ? 0 : cells[i].Uid);
                if (uid != 0 && FindItem(uid) is { } item) yield return NameOf(item);
            }
        }
    }

    /// <summary>
    /// FUN_14199b800 (:1439), the "OnItemSearch" callback's and Enter's: an empty text searches "" (FUN_14199c2b0); else
    /// the platform's check of m_inputSearch (vfunc_37 with Unk_BlockList 0x4e2d) answers 1 and the text form is searched.
    /// The port has no platform check: the answer is taken as 1, so its later reply (vfunc_80, a refusal: the input emptied
    /// and box 0x8b7) never comes.
    /// </summary>
    public void Search(string text)
    {
        text ??= "";
        ApplySearch(text.Length == 0 ? "" : JamoSearchText.Of(text));
    }

    /// <summary>
    /// FUN_14199c2b0 (:1609): m_1d8 = the text; the bag's FindSlotBySearch on the current tab first. Intentional QoL
    /// extension over the client: when the current tab has no match and the search is non-empty, scans every other visible
    /// bag tab in button order; if one holds a matching item, switches to that tab (keeping the search highlight), refreshes
    /// its slots and scrolls to the first matching row instead of showing box 0x937. When no visible tab holds a match (or
    /// on an empty search), takes the focus off the input, empties it and shows box 0x937 as in the client.
    /// </summary>
    public void ApplySearch(string form)
    {
        string before = searchText;
        searchText = form ?? "";
        if (Host?.Entity == null) return;
        int slot = FindSlotBySearch(searchText, before);
        if (slot > -1)
        {
            // the GMS2 movie's m_itemBag (an ItemBag, a TileCacheList) has the same scrollPosition setter; INFERRED (no GMS2 C++)
            ScrollToSlot(slot);
            return;
        }
        if (searchText.Length > 0 && FindMatchInOtherTab(searchText, out int targetTab, out int targetSlot) && ShowTab(targetTab))
        {
            keepSearchOnRebuild = true;
            try { View?.Update(); }
            finally { keepSearchOnRebuild = false; }
            int found = FindSlotBySearch(searchText);
            if (found < 0) found = targetSlot;
            ScrollToSlot(found);
            return;
        }
        ItemSearch.ShowNoItem(Host, SearchField, ShowBox);
    }

    void ScrollToSlot(int slot)
    {
        if (Native != null) Native.ScrollToRow(slot / 6);
        else if (SlotList() is { } list) Host.Set(list, "scrollPosition", slot / 6);
    }

    /// <summary>Scans every visible bag tab other than the current one in button order for the first slot matching
    /// <paramref name="form"/>.</summary>
    bool FindMatchInOtherTab(string form, out int foundTab, out int foundSlot)
    {
        foundTab = -1;
        foundSlot = -1;
        if (View == null || Model == null || form.Length == 0) return false;
        for (int i = 0; i < tabs.Count; i++)
        {
            int tab = tabs[i].Tab;
            if (tab == View.Tab) continue;
            var cells = View.Cells(tab);
            for (int slot = 0; slot < cells.Count; slot++)
            {
                if (cells[slot].Empty || FindItem(cells[slot].Uid) is not { } item) continue;
                if (nameForms.Matches(NameOf(item), form))
                {
                    foundTab = tab;
                    foundSlot = slot;
                    return true;
                }
            }
        }
        return false;
    }

    /// <summary>
    /// InventorySlotBag::FindSlotBySearch @0x14140f620: every slot with an item has MatchSearchName run, which calls the
    /// slot's updateIconSearchOn with "its name's text form equals the search" (false for an empty search); here a push
    /// builds the slot's whole binding, so only the slots whose mark is another one than <paramref name="before"/>, the last
    /// search, gave them are pushed. The lowest matching slot, -1 for none. The slots are read as they draw (<see cref="ShownItemAt"/>, ours with a waiting move).
    /// </summary>
    public int FindSlotBySearch(string form, string before = "")
    {
        int found = -1;
        if (View == null || Model == null) return found;
        int n = View.Cells(View.Tab).Count;
        for (int i = 0; i < n && i < slotCount; i++)
        {
            if (ShownItemAt(i) is not { } cell || FindItem(cell.Uid) is not { } item) continue;
            string name = NameOf(item);
            bool marked = nameForms.Matches(name, form);
            if (marked != nameForms.Matches(name, before)) PushSlot(i);
            if (found < 0 && marked) found = i;
        }
        return found;
    }

    /// <summary>InvenSlot::FUN_14140c180 @0x14140c180, the slot binding's updateIconSearchOn: the dialog shown, a search,
    /// and the item's name matching it.</summary>
    bool SearchOn(Item item) => !IsClosed && searchText.Length > 0 && nameForms.Matches(NameOf(item), searchText);

    /// <summary>
    /// vfunc_13 @0x141999a80, Enter (DIK 0x1c): only while this dialog is the top one (FUN_1422d4e20); with the input
    /// focused the search runs (FUN_14199b800 of its text), the dialog takes the focus and the input loses it: taken. With
    /// the input not focused the dialog loses the focus and the key is not taken.
    /// </summary>
    public bool EnterKey()
    {
        if (Host?.Entity == null || IsClosed) return false;
        if (Model != null && Model.TopLayer != null && Model.TopLayer != Host.Id) return false;
        return SearchField is { } field && ItemSearch.Enter(field, Search);
    }
}

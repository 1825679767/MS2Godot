using Ms2.Avm2;
using Ms2.Formats.Text;

namespace Ms2.Ui.Hud;

/// <summary>
/// The search field of a window of items (the bag, the bank): what <see cref="ItemSearch"/> reads of it and sets on it. The
/// movie's is <see cref="MovieSearchField"/>; a window drawn natively is one itself.
/// </summary>
public interface IItemSearchField
{
    string SearchText { get; }
    bool SearchFocused { get; }
    void FocusSearch(bool on);
    void ClearSearch();
    /// <summary>The names offered under the field; none closes the list.</summary>
    void SetCandidates(IReadOnlyList<string> names);
    /// <summary>The window itself takes the keyboard focus (off the field) or drops it.</summary>
    void FocusWindow(bool on);
    /// <summary>Enter on a highlighted row of the list: its name becomes the text. A field without such a row does nothing.</summary>
    void TakeCandidate() { }
}

/// <summary>A movie's search field: its AutoCompleteTextInput child (GetChild&lt;ASTextInput&gt;).</summary>
public sealed class MovieSearchField : IItemSearchField
{
    readonly UiHost host;
    readonly object input;

    MovieSearchField(UiHost host, object input) { this.host = host; this.input = input; }

    /// <summary>The field of that name with its change handler (ASTextInput::AddChangeHandler, the "change" event); null
    /// without such a child.</summary>
    public static MovieSearchField Bind(UiHost host, string name, Action changed)
    {
        if (host.Child(name) is not { } input) return null;
        Func<object[], object> onChange = _ => { host.RT.Guard("item search", changed); return null; };
        host.Invoke(input, "addEventListener", "change", onChange, false, 0, false);
        return new MovieSearchField(host, input);
    }

    public string SearchText => Rt.ToString(host.Get(input, "text")) ?? "";
    public bool SearchFocused => Rt.ToNumber(host.Get(input, "focused")) != 0;
    public void FocusSearch(bool on) => SetFocused(input, on);

    /// <summary>SetHtmlTextW(L"") and vfunc_24(1).</summary>
    public void ClearSearch()
    {
        host.Set(input, "htmlText", "");
        host.Invoke(input, "invalidate");
        host.Invoke(input, "validateNow");
    }

    /// <summary>m_rowCount = min(5, their count), then setCandidates of the rows ({label: name}).</summary>
    public void SetCandidates(IReadOnlyList<string> names)
    {
        host.Set(input, "m_rowCount", Math.Min(ItemSearch.MaxRows, names.Count));
        var rows = host.RT.Construct(host.RT.GetClass("scaleform.clik.data.DataProvider"), Array.Empty<object>());
        foreach (var n in names) host.Invoke(rows, "push", host.Obj(("label", n)));
        host.Invoke(input, "setCandidates", rows);
    }

    /// <summary>AutoCompleteTextInput.processEnterKey, which the movie runs on the key itself; the game's keys reach the dialog first.</summary>
    public void TakeCandidate() => host.Invoke(input, "processEnterKey");

    public void FocusWindow(bool on)
    {
        if (on) { host.Set(host.Entity, "focused", 1); SetFocused(input, false); }
        else SetFocused(host.Entity, false);
    }

    /// <summary>ASUIComponent::SetFocused (asuicomponent.cpp:123): losing it clears the stage focus.</summary>
    void SetFocused(object c, bool on)
    {
        host.Set(c, "focused", on ? 1 : 0);
        if (!on) host.Set(host.Player.Stage, "focus", null);
    }
}

/// <summary>
/// The names a window searches, compared in their lower-cased text form. The client makes the form of every name again for each
/// key and each slot; here a name's is made once and kept while the window lives.
/// </summary>
public sealed class ItemNameForms
{
    readonly Dictionary<string, string> forms = new(StringComparer.Ordinal);
    readonly HashSet<string> seen = new(StringComparer.Ordinal);

    string Of(string name)
    {
        if (!forms.TryGetValue(name, out string form)) forms[name] = form = JamoSearchText.Lower(JamoSearchText.Of(name));
        return form;
    }

    /// <summary>The forms of a name and of the search are equal; never for an empty search.</summary>
    public bool Matches(string name, string search) => search.Length > 0 && Of(name ?? "") == JamoSearchText.Lower(search);

    /// <summary>The names whose form holds the search's, each once, in their order.</summary>
    public List<string> Matching(string search, IEnumerable<string> names)
    {
        var found = new List<string>();
        string key = JamoSearchText.Lower(search);
        seen.Clear();
        foreach (var n in names)
            if (seen.Add(n ?? "") && Of(n ?? "").Contains(key, StringComparison.Ordinal)) found.Add(n ?? "");
        return found;
    }
}

/// <summary>
/// The item search the bag (UIInventoryDialog, uiinventorydialog.cpp) and the bank (UIStoreDialog,
/// uistatuseventlistener.cpp) have in the same words: the names compared in their text form (<see cref="JamoSearchText"/>)
/// without case, the candidates while typing, Enter, and the box for no such item.
/// </summary>
public static class ItemSearch
{
    /// <summary>The most rows the candidate list shows without its scroll bar.</summary>
    public const int MaxRows = 5;
    /// <summary>The box of a search that found nothing (s_store_no_item).</summary>
    public const int NoItemText = 0x937;

    /// <summary>
    /// OnSearchTextChanged @0x14199a620 (uiinventorydialog.cpp:1232) and UpdateSearchCandidates @0x141b10bc0
    /// (uistatuseventlistener.cpp:946): nothing unless the field has the focus and a text; the text with its trailing blanks
    /// trimmed (CStringW::TrimRight) in its text form; when that is not empty the matching names are the candidates. The rows
    /// shown, null when nothing was set.
    /// </summary>
    public static int? ShowCandidates(IItemSearchField field, Func<string, List<string>> matching)
    {
        if (field is not { SearchFocused: true }) return null;
        string text = field.SearchText ?? "";
        if (text.Length == 0) return null;
        string form = JamoSearchText.Of(text.TrimEnd(' ', '\t', '\n', '\v', '\f', '\r'));
        var names = form.Length > 0 ? matching(form) : new List<string>();
        field.SetCandidates(names);
        return Math.Min(MaxRows, names.Count);
    }

    /// <summary>
    /// A search without a slot: the field loses the focus and its text, and box 0 of common 0x937 is shown; its OK
    /// (OnSearchNotFoundConfirm @0x14199c7b0, UIStoreDialog's @0x141b11ba0) makes the dialog the top one (FUN_1422d4dd0) and
    /// gives the field the focus back.
    /// </summary>
    public static void ShowNoItem(UiHost host, IItemSearchField field, Action<MessageBoxData> show)
    {
        field?.FocusSearch(false);
        field?.ClearSearch();
        var box = MessageBoxQueue.Create(0, host.Model?.Tables.Common(NoItemText) ?? "", null, "");
        box.Callback = (result, _) =>
        {
            if (result != 0 || field == null || host.Entity == null) return true;
            if (host.Model != null) host.Model.TopLayer = host.Id;
            field.FocusSearch(true);
            return true;
        };
        show(box);
    }

    /// <summary>
    /// Enter (DIK 0x1c) in vfunc_13 of a dialog that is the top one: with the field focused the search runs with its text and
    /// the dialog takes the focus from it, true; else the dialog loses the focus, false.
    /// </summary>
    public static bool Enter(IItemSearchField field, Action<string> search)
    {
        if (!field.SearchFocused) { field.FocusWindow(false); return false; }
        field.TakeCandidate();
        search(field.SearchText ?? "");
        field.FocusWindow(true);
        return true;
    }
}

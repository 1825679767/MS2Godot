using Ms2.Net.Packets;

namespace Ms2.Ui;

/// <summary>
/// The running game menu popup events (GameEventGameMenuPopup, commonfiles/gameevent.cpp:1456-1495, and its client side
/// GameEventGameMenuPopupCli, client/ms2/gameeventcli.cpp:236-262) and the game menu's text map they write
/// (UIGameMenuDialog::m_menuText, a CAtlMap of menu id to popup text, uigamemenudialog.h:193): OnStart (@0x140ce2aa0) sets the
/// event's text for its menu id (SetMenuText @0x141938490), vfunc_6 (@0x140ce2b10) sets "" for it (the key stays, so the next
/// UpdateEventPopups hides the popup). Both then run UpdateEventPopups while the menu is open (<see cref="Changed"/>).
/// </summary>
public sealed class GameMenuPopups
{
    /// <summary>CAtlMap's default bin count; the map rehashes only past 2.25 entries per bin (38 here).</summary>
    const int Bins = 17;

    public readonly HeldEventContexts<GameMenuPopupEvent> Held = new(e => e.Id);

    // m_menuText: menu id -> text, each key with the order it was first set (CAtlMap puts a new node at the head of its bin).
    readonly Dictionary<int, (string Text, int Order)> texts = new();
    int nextOrder;

    /// <summary>Raised after OnStart or vfunc_6 wrote the text map (the client then runs UpdateEventPopups when the menu is open).</summary>
    public event Action Changed;

    public GameMenuPopups()
    {
        Held.Started += e => { SetMenuText(e.MenuId, e.Text); Changed?.Invoke(); };
        Held.Ended += e => { SetMenuText(e.MenuId, ""); Changed?.Invoke(); };
    }

    public void Apply(GameEventMessage m) => Held.Apply(m);

    /// <summary>A new session: no events and an empty text map (the dialog is created anew).</summary>
    public void Clear()
    {
        Held.Clear();
        texts.Clear();
        nextOrder = 0;
    }

    /// <summary>SetMenuText @0x141938490 (uigamemenudialog.cpp:1237): m_menuText.SetAt(id, text); an existing key keeps its place.</summary>
    public void SetMenuText(int menuId, string text)
    {
        if (texts.TryGetValue(menuId, out var t)) texts[menuId] = (text ?? "", t.Order);
        else texts[menuId] = (text ?? "", nextOrder++);
    }

    /// <summary>
    /// The text map in UpdateEventPopups' walk (@0x1419384d0, uigamemenudialog.cpp:1243-1251, GetStartPosition / GetNext): bin by bin
    /// (the int key modulo the bin count), and inside a bin the newest key first. The order shows only when two ids share a top entry:
    /// each setEventPopup call also sets that button's own popup, so the last one walked is the one shown on it.
    /// </summary>
    public IReadOnlyList<KeyValuePair<int, string>> MenuTexts
    {
        get
        {
            var list = new List<(int Key, string Text, int Order)>(texts.Count);
            foreach (var (k, v) in texts) list.Add((k, v.Text, v.Order));
            list.Sort((a, b) =>
            {
                int c = ((uint)a.Key % Bins).CompareTo((uint)b.Key % Bins);
                return c != 0 ? c : b.Order.CompareTo(a.Order);
            });
            var r = new List<KeyValuePair<int, string>>(list.Count);
            foreach (var e in list) r.Add(new(e.Key, e.Text));
            return r;
        }
    }
}

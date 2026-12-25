using Ms2.Avm2;

namespace Ms2.Ui.Hud;

/// <summary>What of the friends window changed.</summary>
[Flags]
public enum CommunityChange { None = 0, Tabs = 1, Count = 2, Rows = 4, Memo = 8, All = 15 }

/// <summary>
/// What a drawn friends window shows and what its buttons do, for the desktop and the phone window alike: the rows of the open tab,
/// the marks, and the one note that is being typed. It talks to <see cref="CommunityController"/> under the names of the movie's
/// callbacks; how the parts stand and which one is under a finger or the mouse is the window's own.
/// </summary>
public sealed class CommunityModel : ICommunityWindow
{
    public const int Nearby = 0, Friends = 1, Requests = 2, Blocked = 3, HomeBlocked = 4;
    /// <summary>How long a row's answer buttons rest when the server says nothing about it (it refused).</summary>
    public const double AnswerSeconds = 3;

    readonly List<CommunityRow> rows = [];
    /// <summary>The entries with an answer on its way and how long their buttons still rest. It outlives the tab and a list that comes
    /// anew: neither is the server's answer, and a request answered twice brings an error back.</summary>
    readonly Dictionary<string, double> asked = [];
    readonly bool[] fresh = new bool[5];
    readonly int[] counts = new int[5];
    string refused = "";

    /// <param name="homeTab">The client blocks players from the house too (a fifth tab; not in the global client).</param>
    public CommunityModel(bool homeTab) => TabCount = homeTab ? 5 : 4;

    public Func<UiHost, AsObject> Opening;
    public Func<(double, double)> Size = () => (0, 0);
    /// <summary>A callback of the window, by the name the movie calls it with.</summary>
    public Action<string, object[]> Report;
    public Action<CommunityChange> Changed;
    /// <summary>Another list came: the window shows its top.</summary>
    public Action Restarted;
    /// <summary>The row must be on screen: its note is about to be typed.</summary>
    public Action<int> Reveal;
    /// <summary>A row's trophies by kind, null when its player is gone.</summary>
    public Func<string, (int Combat, int Adventure, int Life)?> TrophiesOf;
    public const int MemoMaxChars = 50;
    public NativeTextField Field { get; private set; }

    public AsObject Open(UiHost host) => Opening(host);
    public bool CoversStage { get; init; }
    public (double Width, double Height) CentredSize => Size();

    // ---- what is shown

    public int TabCount { get; }
    public int Tab { get; private set; }
    public IReadOnlyList<CommunityRow> Rows => rows;
    public int RowCount => rows.Count;
    public string Count { get; private set; } = "";
    public bool IsNew(int tab) => fresh[tab];
    public int NewCount(int tab) => counts[tab];
    /// <summary>The tab lists blocked players, each with a note of its own.</summary>
    public bool HasMemos => Tab is Blocked or HomeBlocked;
    /// <summary>The button beside the count blocks a player; on the other tabs it asks one to be a friend.</summary>
    public bool AddsBlocked => HasMemos;
    /// <summary>That button is there on the lists of friends and of blocked players only.</summary>
    public bool CanAdd => Tab is Friends or Blocked;
    /// <summary>The player whose note is being typed, null when none is.</summary>
    public string Editing { get; private set; }

    public int IndexOf(string id)
    {
        if (!string.IsNullOrEmpty(id))
            for (int i = 0; i < rows.Count; i++)
                if (!rows[i].Vip && rows[i].Id == id) return i;
        return -1;
    }

    /// <summary>The window's typed line, once.</summary>
    public void TakeField(NativeTextField field)
    {
        Field = field;
        field.FocusChanged += on => { if (!on) FinishMemo(); };
    }

    // ---- from the controller

    public void SelectTab(int tab) => ChangeTab(Math.Clamp(tab, 0, TabCount - 1));

    void ChangeTab(int tab)
    {
        FinishMemo();
        Tab = tab;
        rows.Clear();
        Mark(CommunityChange.Tabs | CommunityChange.Rows);
        Restarted?.Invoke();
        Send("OnChangeTab", tab);
    }

    public void SetRows(IEnumerable<CommunityRow> all)
    {
        rows.Clear();
        rows.AddRange(all);
        Sort();
        if (Editing != null && IndexOf(Editing) < 0) DropMemo();
        Mark(CommunityChange.Rows | CommunityChange.Memo);
    }

    /// <summary>The list's order: the VIP page, then the names; among the friends those who are here come before those who are not, and
    /// the ones who have not answered yet come last.</summary>
    static int Compare(CommunityRow a, CommunityRow b)
    {
        static int Group(CommunityRow r) => r.Vip ? 0 : r.Waiting ? 3 : r.Offline ? 2 : 1;
        int by = Group(a) - Group(b);
        if (by == 0) by = string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
        return by != 0 ? by : string.CompareOrdinal(a.Id, b.Id);
    }

    void Sort() => rows.Sort(Compare);

    public void AddRow(CommunityRow row)
    {
        if (IndexOf(row.Id) is >= 0 and var at) rows[at] = row;
        else rows.Add(row);
        Sort();
        Mark(CommunityChange.Rows);
    }

    public void UpdateRow(CommunityRow row)
    {
        int at = IndexOf(row.Id);
        if (at < 0) return;
        if (rows[at].New) row = row with { New = true };   // the controller tells a new row's mark once
        if (rows[at] == row) return;
        rows[at] = row;
        Sort();
        Mark(CommunityChange.Rows);
    }

    public void RemoveRow(string id)
    {
        int at = IndexOf(id);
        if (at < 0) return;
        rows.RemoveAt(at);
        asked.Remove(id);
        if (Editing == id) DropMemo();
        Mark(CommunityChange.Rows | CommunityChange.Memo);
    }

    public void SetPicture(string id, string path)
    {
        int at = IndexOf(id);
        if (at < 0) return;
        rows[at] = rows[at] with { Picture = path ?? "" };
        Mark(CommunityChange.Rows);
    }

    public void SetMemo(string id, string memo)
    {
        int at = IndexOf(id);
        if (at < 0) return;
        rows[at] = rows[at] with { Memo = memo ?? "" };
        Mark(CommunityChange.Rows);
    }

    public void SetNew(int tab, bool isNew, int count)
    {
        if (tab < 0 || tab >= fresh.Length || fresh[tab] == isNew && counts[tab] == count) return;
        (fresh[tab], counts[tab]) = (isNew, count);
        Mark(CommunityChange.Tabs);
    }

    public void SetCount(string text)
    {
        text ??= "";
        if (Count == text) return;
        Count = text;
        Mark(CommunityChange.Count);
    }

    // ---- the note

    public void EditMemo(string id, bool again)
    {
        int at = IndexOf(id);
        if (at < 0 || !HasMemos || Editing == id) return;
        if (Field == null)      // a window without a field of its own has the note asked for
        {
            Reveal?.Invoke(at);
            Send("OnEditNote", id);
            return;
        }
        FinishMemo();
        Reveal?.Invoke(at);
        Editing = id;
        Field.SetText(again ? refused : rows[at].Memo);
        Mark(CommunityChange.Memo | CommunityChange.Rows);
        Send("OnEditBanMemoStart", id);
        Field.Focus(true);
    }

    public void EndMemo(string id)
    {
        if (Editing == id) FinishMemo();
    }

    /// <summary>Ends the typing and sends the note when it is another one now.</summary>
    public void FinishMemo()
    {
        if (Editing is not { } id) return;
        var row = rows[IndexOf(id)];
        string text = refused = Field.Text;
        EndTyping();
        if (text != row.Memo) Send("OnEditBanMemo", row.Name, text, id);
        Send("OnEditBanMemoEnd");
    }

    /// <summary>Ends the typing; the old note stays. False when none was typed.</summary>
    public bool DropMemo()
    {
        if (Editing == null) return false;
        EndTyping();
        Send("OnEditBanMemoEnd");
        return true;
    }

    void EndTyping()
    {
        Editing = null;   // first: the field tells when it loses the keys
        if (Field.Focused) Field.Focus(false);
        Mark(CommunityChange.Memo | CommunityChange.Rows);
    }

    // ---- what the player does

    public void PickTab(int tab)
    {
        if (tab != Tab && tab >= 0 && tab < TabCount) ChangeTab(tab);
    }

    /// <summary>The button beside the count: asks for a name to befriend or to block.</summary>
    public void AskPerson()
    {
        if (!CanAdd) return;
        FinishMemo();
        Send(AddsBlocked ? "OnAddBan" : "OnAddBuddy");
    }

    /// <summary>The row's answer buttons take a press: none is on its way.</summary>
    public bool CanAnswer(int row) => row >= 0 && row < rows.Count && !asked.ContainsKey(rows[row].Id);

    public void Accept(int row) => Answer(row, "OnAcceptBuddy", Tab == Requests);
    public void Decline(int row) => Answer(row, "OnDeclineBuddy", Tab == Requests);
    /// <summary>Takes back the player's own request.</summary>
    public void Cancel(int row) => Answer(row, "OnCancelBuddy", Tab == Friends && row >= 0 && row < rows.Count && rows[row].Waiting);

    void Answer(int row, string name, bool offered)
    {
        if (!offered || !CanAnswer(row)) return;
        asked[rows[row].Id] = AnswerSeconds;
        Mark(CommunityChange.Rows);
        Send(name, rows[row].Id);
    }

    public bool CanVisit(int row) => row >= 0 && row < rows.Count && Tab is Nearby or Friends && !rows[row].Vip && rows[row].HomeOpen;

    public void Visit(int row)
    {
        if (CanVisit(row)) Send("onHomeVisit", rows[row].Id);
    }

    /// <summary>A whisper reaches who is in the game, as the player menu offers it.</summary>
    public bool CanWhisper(int row) =>
        row >= 0 && row < rows.Count && Tab is Nearby or Friends && rows[row] is { Vip: false, Offline: false, Waiting: false };

    public void Whisper(int row)
    {
        if (CanWhisper(row)) Send("OnWhisper", rows[row].Id);
    }

    /// <summary>A request is only answered: its player has no menu.</summary>
    public bool HasMenus => Tab != Requests;

    /// <summary>The menu of a row's player, at a place on the stage.</summary>
    public void Menu(int row, double x, double y)
    {
        if (HasMenus && row >= 0 && row < rows.Count && !rows[row].Vip) Send("OnBuddyPopupMenu", x, y, rows[row].Id);
    }

    public void OpenVip() => Send("OnVIPGMClick");

    /// <summary>An answer is out, so time counts.</summary>
    public bool Counting => asked.Count > 0;

    public void Advance(double dt)
    {
        if (asked.Count == 0) return;
        foreach (var (id, left) in asked.ToArray())
            if (left > dt) asked[id] = left - dt;
            else { asked.Remove(id); Mark(CommunityChange.Rows); }
    }

    void Mark(CommunityChange what) => Changed?.Invoke(what);
    void Send(string name, params object[] args) => Report?.Invoke(name, args);
}

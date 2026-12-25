using Ms2.Avm2;

namespace Ms2.Ui.Hud;

/// <summary>The parts of a mailbox whose picture changed since it was last drawn.</summary>
[Flags]
public enum MailDirty
{
    None = 0, Back = 1, Buttons = 2, Tabs = 4, List = 8, Page = 16, Letter = 32, LetterPlace = 64, Actions = 128, Motion = 256, All = 511,
}

/// <summary>What the open letter's first button does.</summary>
public enum MailAct { None, Take, Reply, Buy }

public enum MailMoney { Meso, Merat, MeratRed, Token }
/// <summary>An amount in a letter; a token's text is html with its picture.</summary>
public readonly record struct MailAmount(MailMoney Kind, string Text);

/// <summary>
/// The mailbox without its places: what it shows, what a click does to it and what it reports, the same for every layout of the
/// window. It holds no mail logic: <see cref="MailListController"/> (UIMailListDialog, uimaillistdialog.cpp) fills it through
/// <see cref="IMailListWindow"/> and gets the player's input back through <see cref="Report"/>, by the same callback names and
/// arguments as from the movie.
/// </summary>
public abstract class MailWindowState : IMailListWindow
{
    public const int Tabs = 2, PageRows = MailListController.PageSize, SlotCount = 5;
    /// <summary>The tab of the players' letters.</summary>
    public const int PlayerTab = 1;

    /// <summary>A callback of the window to its controller, by the movie's callback name.</summary>
    public Action<string, object[]> Report = static (_, _) => { };
    public Action CloseAsked;
    /// <summary>A link in a letter was clicked: its address.</summary>
    public Action<string> LinkAsked;
    /// <summary>A slot's members from the controller; false = no item.</summary>
    public Func<string, List<(string, object)>, bool> SlotMembers;
    public Func<UiHost, AsObject> Opening;
    /// <summary>The scroll speed option (<see cref="UiModel.EffectiveUiScrollSpeed"/>).</summary>
    public Func<int> ScrollSpeed;
    /// <summary>Gives the text of a "$key" in the player's language.</summary>
    public Func<string, string> Translate = static k => k;

    AsObject IMailListWindow.Open(UiHost host) => Opening(host);
    public abstract (double Width, double Height) CentredSize { get; }
    public virtual bool CoversStage => false;
    public virtual bool StepBack() => false;

    // ---- what a layout does about a change

    protected abstract void Mark(MailDirty what);
    /// <summary>Another letter is open, or none.</summary>
    protected virtual void Opened() { }
    /// <summary>The rows are other ones.</summary>
    protected virtual void RowsChanged() { }

    // ---- the list

    IReadOnlyList<MailRow> rows = Array.Empty<MailRow>();
    readonly int[] unread = new int[Tabs];

    public int Tab { get; private set; }
    public IReadOnlyList<MailRow> Rows => rows;
    /// <summary>The page as it is told, from 1.</summary>
    public int PageNumber { get; private set; } = 1;
    public bool CanGoBack { get; private set; }
    public bool CanGoOn { get; private set; }
    /// <summary>The mark that sets all marks of the page: it is on while every letter that can have a mark has one.</summary>
    public bool AllMarked => CanMarkAny && rows.All(static r => r.Checked || r.Ad);
    public int Unread(int tab) => unread[tab];
    public static string TabLabel(int tab) => tab == PlayerTab ? "$s_mail_tab_normal" : "$s_mail_tab_system";

    public int IndexOf(long id)
    {
        for (int i = 0; i < rows.Count; i++) if (rows[i].Id == id) return i;
        return -1;
    }

    public void SetRows(IReadOnlyList<MailRow> to)
    {
        if (rows.SequenceEqual(to)) return;
        rows = to;
        RowsChanged();
        Mark(MailDirty.List | MailDirty.Buttons);
    }

    public void SetTab(int tab)
    {
        if (tab == Tab || (uint)tab >= Tabs) return;
        Tab = tab;
        Mark(MailDirty.Tabs | MailDirty.List | MailDirty.Buttons);
    }

    public void SetPage(int page)
    {
        if (PageNumber == page + 1) return;
        PageNumber = page + 1;
        Mark(MailDirty.Page);
    }

    public void SetPageButtons(bool back, bool on)
    {
        if ((CanGoBack, CanGoOn) == (back, on)) return;
        (CanGoBack, CanGoOn) = (back, on);
        Mark(MailDirty.Page);
    }

    public void SetUnread(int players, int system)
    {
        if ((unread[PlayerTab], unread[1 - PlayerTab]) == (players, system)) return;
        (unread[PlayerTab], unread[1 - PlayerTab]) = (players, system);
        Mark(MailDirty.Tabs);
    }

    void SetRow(int row, MailRow to)
    {
        if (rows[row] == to) return;
        var changed = rows.ToArray();
        changed[row] = to;
        rows = changed;
        Mark(MailDirty.List | MailDirty.Buttons);
    }

    public void MarkRead(long id) { if (IndexOf(id) is >= 0 and var row) SetRow(row, rows[row] with { Read = true }); }

    // ---- the open letter

    public MailLetter Letter { get; private set; }
    public long OpenId => Letter?.Id ?? 0;
    /// <summary>The server has not answered the last request yet: nothing else that changes the letters can be asked for.</summary>
    public bool Waiting { get; private set; }

    public void ShowLetter(MailLetter letter)
    {
        bool other = OpenId != (letter?.Id ?? 0);
        Letter = letter;
        Amounts = AmountsOf(letter);
        if (other) Opened();
        // the list is not sent again after a single thing was taken: its picture of what is inside follows the letter
        if (letter != null && IndexOf(letter.Id) is >= 0 and var row) SetRow(row, rows[row] with { Holds = letter.Holds });
        Mark(MailDirty.Letter | MailDirty.LetterPlace | MailDirty.Actions | MailDirty.Motion | (other ? MailDirty.List : 0));
    }

    public void SetWaiting(bool waiting)
    {
        if (Waiting == waiting) return;
        Waiting = waiting;
        Mark(MailDirty.Buttons | MailDirty.Actions);
    }

    /// <summary>What the open letter's first button does. On the players' tab the original's is always "reply", switched off for a notice
    /// that takes no answer; what such a letter holds can be taken here.</summary>
    public MailAct Act => Letter switch
    {
        null => MailAct.None,
        { Ad: true } l => l.AdSold || l.AdExpired ? MailAct.None : MailAct.Buy,
        { Holds: true } => MailAct.Take,
        _ => Tab == PlayerTab ? MailAct.Reply : MailAct.Take,
    };
    public bool ActEnabled => Act switch
    {
        MailAct.Take => Letter.Holds && !Waiting,
        MailAct.Reply => Letter.Answerable,
        MailAct.Buy => !Waiting,
        _ => false,
    };
    public static string ActLabel(MailAct act) => act == MailAct.Reply ? "$s_mail_reply" : "$s_mail_take";
    public const string RemoveLabel = "$s_mail_remove";
    /// <summary>What an offer says in the place of its button when it cannot be bought; null for one that can.</summary>
    public string OfferLabel => Letter switch { { Ad: true, AdSold: true } => "$s_mail_ad_buy", { Ad: true, AdExpired: true } => "$s_mail_ad_expired", _ => null };
    /// <summary>An offer that still runs stays, as in the original.</summary>
    public bool RemoveEnabled => Letter is { } l && !Waiting && (!l.Ad || l.AdSold || l.AdExpired);

    /// <summary>The open letter's amounts from left to right and down.</summary>
    public IReadOnlyList<MailAmount> Amounts { get; private set; } = Array.Empty<MailAmount>();
    static List<MailAmount> AmountsOf(MailLetter l)
    {
        var all = new List<MailAmount>();
        if (l == null) return all;
        if (l.Meso.Length > 0) all.Add(new(MailMoney.Meso, l.Meso));
        if (l.Merat.Length > 0) all.Add(new(MailMoney.Merat, l.Merat));
        if (l.MeratRed.Length > 0) all.Add(new(MailMoney.MeratRed, l.MeratRed));
        foreach (string token in l.Tokens) all.Add(new(MailMoney.Token, token));
        return all;
    }

    /// <summary>The binding of one of the open letter's items, null for none.</summary>
    public string Binding(int slot) => Letter != null && (uint)slot < (uint)Math.Min(SlotCount, Letter.Slots) ? "MailListDialog." + slot : null;
    readonly List<(string, object)> members = new();
    public void ReadSlot(string binding, BagSlotLook look)
    {
        members.Clear();
        look.Read(SlotMembers != null && SlotMembers(binding, members) ? members : null);
    }

    // ---- what the player does

    void Tell(string callback, params object[] args) => Report(callback, args);

    public void PickTab(int tab)
    {
        if (tab == Tab) return;
        SetTab(tab);
        Tell("onSelectTab");
    }

    public void PickRow(int row) { if ((uint)row < (uint)rows.Count) Tell("onSelectMail", MailTexts.IdText(rows[row].Id)); }

    /// <summary>The letter opens with its mark, as in the original, where the mark lies on the row.</summary>
    public void PickMark(int row)
    {
        if ((uint)row >= (uint)rows.Count || !CanMark(row)) return;
        SetMark(row, !rows[row].Checked);
        PickRow(row);
    }

    /// <summary>An offer has no mark.</summary>
    public bool CanMark(int row) => !rows[row].Ad;

    void SetMark(int row, bool on)
    {
        if (rows[row].Checked == on || !CanMark(row)) return;
        SetRow(row, rows[row] with { Checked = on });
        Tell("onClickMailCheckBox", MailTexts.IdText(rows[row].Id), on);
    }

    public void PickAll()
    {
        if (!CanMarkAny) return;
        bool on = !AllMarked;
        for (int i = 0; i < rows.Count; i++) SetMark(i, on);
    }

    public bool CanMarkAny => rows.Any(static r => !r.Ad);
    public bool AnyMarked => rows.Any(static r => r.Checked);
    string MarkedIds() => string.Concat(rows.Where(static r => r.Checked).Select(static r => MailTexts.IdText(r.Id) + ","));
    /// <summary>The three buttons for the marked letters.</summary>
    public bool MarkedEnabled => AnyMarked && !Waiting;
    void TellMarked(string callback) { if (MarkedEnabled) Tell(callback, MarkedIds()); }
    public void PickReadMarked() => TellMarked("onReadList");
    public void PickTakeMarked() => TellMarked("onReceiveList");
    public void PickDeleteMarked() => TellMarked("onDeleteList");

    /// <summary>Turning the page closes the letter.</summary>
    public void PickPage(bool on)
    {
        if (!(on ? CanGoOn : CanGoBack)) return;
        Tell(on ? "onNextPage" : "onPrevPage");
        if (OpenId != 0) Tell("onSelectMail", "");
    }

    public void PickWrite() => Tell("onSendMail");
    public void PickRemove() { if (RemoveEnabled) Tell("onRemove", MailTexts.IdText(OpenId)); }

    public void PickAct()
    {
        if (!ActEnabled) return;
        Tell(Act switch { MailAct.Take => "onRecieveAll", MailAct.Reply => "onReply", _ => "onBuyAd" }, MailTexts.IdText(OpenId));
    }

    /// <summary>Asks for the menu of a letter's sender and leaves the letter closed.</summary>
    public void AskSender(long id, double x, double y)
    {
        if (IndexOf(id) is >= 0 and var row) Tell("onRClickMailSender", MailTexts.IdText(id), rows[row].Sender, x, y);
    }

    /// <summary>The menu of a letter's sender, at a place of the stage; the letter opens too.</summary>
    public void PickSender(int row, double x, double y)
    {
        if ((uint)row >= (uint)rows.Count) return;
        Tell("onRClickMailSender", MailTexts.IdText(rows[row].Id), rows[row].Sender, x, y);
        PickRow(row);
    }
}

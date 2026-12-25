using Ms2.Avm2;
using Ms2.Avm2.Flash;

namespace Ms2.Ui.Hud;

/// <summary>One letter of the mailbox's page. Sender and title are html, as the movie takes them.</summary>
/// <param name="Left">The time until it is gone, and the longer text of it for the tooltip.</param>
/// <param name="Holds">Something can still be taken out of it.</param>
public readonly record struct MailRow(long Id, string Sender, string Title, string Left, string LeftTooltip, bool Read, bool Holds, bool Checked,
    bool Ad, bool AdSold, bool AdExpired);

/// <summary>The card of a wedding invitation, or of its cancellation.</summary>
public sealed record MailWedding(string Groom, string Bride, string Date, string Hall, bool Cancelled);

/// <summary>The open letter as the mailbox shows it. Sender, title and content are html; an amount is empty when there is none.</summary>
public sealed record MailLetter(long Id, string Sender, string Title, string Content, string Date)
{
    /// <summary>Something can still be taken out of it.</summary>
    public bool Holds { get; init; }
    /// <summary>How many of its item slots ("MailListDialog.0", ...) are filled.</summary>
    public int Slots { get; init; }
    public string Meso { get; init; } = "";
    public string Merat { get; init; } = "";
    public string MeratRed { get; init; } = "";
    public IReadOnlyList<string> Tokens { get; init; } = Array.Empty<string>();
    /// <summary>A player wrote it: the letter has the sign that says so.</summary>
    public bool FromPlayer { get; init; }
    /// <summary>Who wrote it has a menu: a letter of kind 1 only (onRClickMailSender, uimaillistdialog.cpp:989).</summary>
    public bool SenderMenu { get; init; }
    /// <summary>Not marked as one that takes no answer.</summary>
    public bool Answerable { get; init; }
    /// <summary>An offer: its name and prices, whether it was bought and whether its time is over.</summary>
    public bool Ad { get; init; }
    public string Product { get; init; } = "";
    public string Price { get; init; } = "";
    public string SalePrice { get; init; } = "";
    public bool AdSold { get; init; }
    public bool AdExpired { get; init; }
    public MailWedding Wedding { get; init; }
}

/// <summary>What the mailbox's controller (<see cref="MailListController"/>) needs of a window drawn by the engine instead of the
/// movie. What the player does in it comes back by the movie's callback names.</summary>
public interface IMailListWindow
{
    /// <summary>Makes the window on its host's stage and gives the clip the dialog's placing, layer and drag work on.</summary>
    AsObject Open(UiHost host);
    /// <summary>The size the window is centred on the stage by.</summary>
    (double Width, double Height) CentredSize { get; }
    /// <summary>The window covers the whole screen and stays at its corner.</summary>
    bool CoversStage => false;

    /// <summary>The open tab: 0 the letters of the game, 1 those of the players.</summary>
    int Tab { get; }
    /// <summary>The open letter, 0 for none.</summary>
    long OpenId { get; }

    /// <summary>Opens a tab without telling it.</summary>
    void SetTab(int tab);
    /// <summary>The letters of the page; the open letter keeps its row.</summary>
    void SetRows(IReadOnlyList<MailRow> rows);
    /// <summary>The page, from 0.</summary>
    void SetPage(int page);
    void SetPageButtons(bool back, bool on);
    /// <summary>The unread letters of the two tabs.</summary>
    void SetUnread(int players, int system);
    /// <summary>Shows a letter; null for none.</summary>
    void ShowLetter(MailLetter letter);
    /// <summary>A letter was read: its row says so.</summary>
    void MarkRead(long id);
    /// <summary>The server was asked for something that changes the letters, and has not answered yet.</summary>
    void SetWaiting(bool waiting);

    /// <summary>Back or Escape closed something inside the window.</summary>
    bool StepBack() => false;
}

/// <summary>What the controller of the window a letter is written in (<see cref="MailSendDialogController"/>) needs of a window drawn by
/// the engine instead of the movie.</summary>
public interface IMailSendWindow
{
    AsObject Open(UiHost host);
    (double Width, double Height) CentredSize { get; }
    bool CoversStage => false;

    /// <summary>The three texts as typed.</summary>
    string Receiver { get; set; }
    string Title { get; set; }
    string Content { get; set; }
    bool ReceiverFocused { get; }
    /// <summary>The field a text is typed into.</summary>
    AsTextField Field(MailField field);

    /// <summary>The texts the window opens with. Title and content are html.</summary>
    void SetTexts(string receiver, string title, string content);
    /// <summary>Texts the player has typed before, the letter as html: nothing is told about them and no names open.</summary>
    void Refill(string receiver, string title, string content);
    /// <summary>The receiver is refused: it is marked, to be typed anew.</summary>
    void SelectReceiver();
    /// <summary>The names that complete what is typed as the receiver.</summary>
    void SetCandidates(IReadOnlyList<string> names);
    void ToFront();
    /// <summary>Enter and Tab.</summary>
    void EnterKey();
    void TabKey();
    /// <summary>The keys up and down; false when no names are open.</summary>
    bool StepName(int by);
    /// <summary>The letter is on its way, or no longer.</summary>
    void SetWaiting(bool waiting);

    /// <summary>Back or Escape closed something inside the window.</summary>
    bool StepBack() => false;
}

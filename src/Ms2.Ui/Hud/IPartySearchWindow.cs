using Ms2.Avm2;

namespace Ms2.Ui.Hud;

/// <summary>A listing as the party search window shows it.</summary>
/// <param name="Members">"{count}/{most}".</param>
/// <param name="Leader">The leader's name as it is to be drawn.</param>
/// <param name="AutoJoin">Anyone can join; else the leader has to be asked.</param>
/// <param name="Mine">The local player leads it.</param>
/// <param name="Asked">Its join is on its way.</param>
public readonly record struct PartyRow(long Id, string Title, string Members, string Leader, bool AutoJoin, bool Mine, bool Asked);

/// <summary>What the party search's controller (<see cref="PartySearchDialogController"/>) needs of a window drawn by the engine instead
/// of the movie. What the player does in it comes back by the movie's callback names.</summary>
public interface IPartySearchWindow
{
    /// <summary>Makes the window on its host's stage and gives the clip the dialog's placing, layer and drag work on.</summary>
    AsObject Open(UiHost host);
    /// <summary>The size the window is centred on the stage by.</summary>
    (double Width, double Height) CentredSize { get; }
    /// <summary>The window covers the whole screen and stays at its corner.</summary>
    bool CoversStage => false;

    /// <summary>The sorts' names and which one is chosen.</summary>
    void SetSorts(IReadOnlyList<string> labels, int chosen);
    /// <summary>The player has a listing of their own: the register button changes it instead.</summary>
    void SetListed(bool on);
    /// <summary>The server's answer: how many listings are held now, and whether they are a new list or go on after the last page.</summary>
    void ShowResults(int total, bool first);
    /// <summary>The line in the list's place, "" for none.</summary>
    void SetNotice(string text);
    /// <summary>The listings are the same, what is said of them is not (a name, a join on its way).</summary>
    void RowsChanged();
    /// <summary>A search waits to be sent, or for its answer.</summary>
    void SetSearching(bool on);
    /// <summary>What stands in the search field.</summary>
    string SearchText { get; set; }
    /// <summary>Writes a text that was not searched for into the field.</summary>
    void Write(string text);

    /// <summary>Back or Escape closed something inside the window.</summary>
    bool StepBack();
    /// <summary>Enter while the search field has the keys: it searches; false when it has not.</summary>
    bool EnterKey();
}

/// <summary>What the register window's controller (<see cref="PartySearchRegisterDialogController"/>) needs of a window drawn by the
/// engine instead of the movie.</summary>
public interface IPartyRegisterWindow
{
    AsObject Open(UiHost host);
    (double Width, double Height) CentredSize { get; }
    bool CoversStage => false;

    /// <summary>What the window shows: the member counts to choose from and the chosen one (-1 for none), the title, the check, and
    /// whether it is the player's listing, which can only be taken back.</summary>
    void Show(IReadOnlyList<int> counts, int chosen, string title, bool autoJoin, bool listed);
    string Title { get; }
    bool AutoJoin { get; }
    /// <summary>The chosen member count's row.</summary>
    int Chosen { get; }

    bool StepBack();
    /// <summary>Enter or Tab; false when the window has no use for it.</summary>
    bool Key(bool enter);
}

namespace Ms2.Ui.Hud;

/// <summary>The two windows over a store's slots: the bank with its meso, search and buttons, and the storage cube with its
/// item's name and description.</summary>
public enum StoreForm { Bank, Cube }

/// <summary>
/// The window <see cref="StoreDialogController"/> drives when the storage is not its movie: what the controller otherwise sets on
/// the movie's objects. The controller keeps the store's logic and requests; the window only shows it and reports input back
/// through <see cref="UiController.OnCallback"/>.
/// </summary>
public interface IStoreWindow
{
    /// <summary>Makes the window on its host's stage and gives the clip the dialog's placing, layer and drag work on.</summary>
    /// <param name="rows">The rows of slots the store has; the bank shows six at any count.</param>
    Ms2.Avm2.AsObject Open(UiHost host, StoreForm form, int rows);
    /// <summary>The size the window is centred on the stage by.</summary>
    (double Width, double Height) CentredSize { get; }

    /// <summary>The storage cube's item: its name and what it is for.</summary>
    void SetItem(string name, string description);
    /// <summary>The bank's meso, grouped.</summary>
    void SetMesos(string text);
    /// <summary>"used/total".</summary>
    void SetCount(string text);
    /// <summary>The slots are filled again; the store has <paramref name="count"/> of them.</summary>
    void SetSlots(int count);
    /// <summary>One slot is filled again.</summary>
    void SlotChanged(int slot);
    void PlayExpandEffect();

    /// <summary>A search found its item in a slot.</summary>
    void ShowFound(int slot);
    /// <summary>A search found nothing: the field is emptied.</summary>
    void ClearSearch();
}

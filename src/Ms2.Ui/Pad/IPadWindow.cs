namespace Ms2.Ui.Pad;

/// <summary>
/// A window drawn by the engine that is used with the pad alone. It names its places (<see cref="ListPlaces"/>) from the parts it
/// already has and answers with the methods its mouse clicks call, so the pad has no rules of its own. <see cref="PadFocus"/> does the
/// rest: the way from place to place, the mark, the list of an item, the repeats.
/// </summary>
public interface IPadWindow
{
    /// <summary>The window is there, open and has places. False for one that is closing.</summary>
    bool TakesPad { get; }
    /// <summary>Whether it is the window over all others and the only one the keys go to (a question).</summary>
    bool TakesAll => false;
    /// <summary>The focus goes into the window when it opens while the pad is used; else only by the button for the next window.</summary>
    bool EntersByItself => true;
    /// <summary>What the window shows, where one window shows one thing after another (the message boxes): with another one the focus
    /// begins on its first place again. Null for a window that is always the same.</summary>
    object Page => null;
    void ListPlaces(PadParts into);
    /// <summary>What lies on a place now, by its own number (an item, a quest, a letter): with another one there the next press is not for
    /// it. 0 for an empty place and for one that is always the same thing (a button).</summary>
    long ThingAt(in PadPart place) => 0;
    /// <summary>The place such a thing is on now, for a list whose rows move up and down: the focus goes along with it. -1: it is gone, or
    /// its places are slots that keep still.</summary>
    int PlaceOf(int kind, long thing) => -1;
    /// <summary>The place the focus begins on, as (kind, index); one the window does not have now is the first in its list.</summary>
    (int Kind, int Index) FirstPlace { get; }

    /// <summary>What the mark is drawn round, in the window's own units: the place itself, or all of a thing that has its place in its middle.</summary>
    (double X, double Y, double Width, double Height) MarkOf(in PadPart place) => (place.X, place.Y, place.Width, place.Height);
    /// <summary>The focus came to a place: it lights up and its tooltip comes, as under the mouse.</summary>
    void FocusOn(in PadPart place);
    /// <summary>The focus left the window, or its mark is hidden: nothing stays lit.</summary>
    void FocusGone();
    /// <summary>The window comes in front of the others.</summary>
    void BringForward();

    /// <summary>Goes up when the window is drawn anew: what the buttons do on the focused place may be another thing then (a button that
    /// waited for the server's answer works again).</summary>
    int Drawings => 0;
    /// <summary>What the confirm button does on a place, in a word; null: nothing.</summary>
    string WordFor(in PadPart place);
    /// <summary>The confirm button: what a click does there, or for an item what its main click does.</summary>
    void Confirm(in PadPart place, PadMenu menu);
    /// <summary>Fills the list of what else can be done with a place. It stays closed without a line.</summary>
    void FillMenu(in PadPart place, PadMenu menu) { }
    /// <summary>Whether a place has such a list, asked for the labels only.</summary>
    bool HasMenu(in PadPart place) => false;
    /// <summary>The cancel button: something inside the window closes. False: the window itself is to close.</summary>
    bool Cancel() => false;

    /// <summary>Scrolls the area a place is in by a number of rows; false when it is at its end.</summary>
    bool Scroll(in PadPart place, int rows) => false;
    /// <summary>The shoulder buttons: the tab before or after. False without tabs.</summary>
    bool StepTab(int by) => false;
    /// <summary>The triggers: the category before or after. False without categories.</summary>
    bool StepCategory(int by) => false;
    bool HasTabs => false;
    bool HasCategories => false;
    /// <summary>Left and right on a number or a slider change it. False: the direction moves the focus.</summary>
    bool Adjust(in PadPart place, int by) => false;
    /// <summary>Whether a place is such a number, asked for the labels only.</summary>
    bool Adjusts(in PadPart place) => false;

    /// <summary>The slot of a place as the drags name it, null for a place without an item that can be moved.</summary>
    string ItemSlot(in PadPart place) => null;
    /// <summary>The slot of a place an item may be put on, null for a place that takes none.</summary>
    string DropSlot(in PadPart place) => null;
    /// <summary>The item in a slot, 0 for none.</summary>
    long ItemIn(string slot) => 0;
    /// <summary>The picture of the item in a slot, null for none.</summary>
    string IconIn(string slot) => null;
    /// <summary>An item of the window is picked up (its slot looks as during a drag), or with null the lifted one is no longer.</summary>
    void Lift(string slot) { }
    /// <summary>Puts what was lifted from a slot, of this window or another, on one of this window's: what letting go of a drag there does.</summary>
    void PutDown(string from, string to) { }
}

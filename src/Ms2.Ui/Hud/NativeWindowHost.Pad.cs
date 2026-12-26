using Ms2.Ui.Pad;

namespace Ms2.Ui.Hud;

/// <summary>
/// The pad's side of a window drawn by the engine (<see cref="IPadWindow"/>). A window that names its places
/// (<see cref="PadPlaces"/>, <see cref="PadLight"/>, <see cref="PadPress"/>) is used with the pad; one that does not stays with the
/// pad's mouse cursor. Slots need nothing more: an item is picked up and put down by the same names a drag uses.
/// </summary>
public abstract partial class NativeWindowHost : IPadWindow
{
    // the resting mouse does not take the light and the tooltip from the focused place: only a mouse that moves does (it hides the mark first)
    bool padOn;

    /// <summary>The window can be used with the pad: it names its places.</summary>
    protected virtual bool HasPadPlaces => false;
    protected virtual bool PadTakesAll => false;
    protected virtual bool PadEntersByItself => true;
    protected virtual object PadPage => null;
    /// <summary>The window's places as they stand now, in its own units.</summary>
    protected virtual void PadPlaces(PadParts into) { }
    /// <summary>The number of what lies on a place now, 0 for nothing and for a place that is always the same (<see cref="IPadWindow.ThingAt"/>).
    /// Asked each frame.</summary>
    protected virtual long PadThing(in PadPart place) => 0;
    /// <summary>The place in a list that moves up and down with its things, -1 elsewhere.</summary>
    protected virtual int PadPlaceOf(int kind, long thing) => -1;
    /// <summary>The place the focus begins on.</summary>
    protected virtual (int Kind, int Index) PadFirst => default;
    /// <summary>The place looks as under the mouse, and its tooltip comes.</summary>
    protected virtual void PadLight(in PadPart place) { }
    protected virtual (double X, double Y, double Width, double Height) PadMark(in PadPart place) => (place.X, place.Y, place.Width, place.Height);
    /// <summary>What confirm does on a place, in a word; null: nothing.</summary>
    protected virtual string PadWord(in PadPart place) => Common("s_word_ok", "ok");
    /// <summary>Confirm: what a click on the place does.</summary>
    protected virtual void PadPress(in PadPart place, PadMenu menu) { }
    /// <summary>What else can be done with a place, as the lines of a list.</summary>
    protected virtual void PadLines(in PadPart place, PadMenu menu) { }
    protected virtual bool PadHasLines(in PadPart place) => PadItemSlot(place) is { } slot && ItemIn(slot) != 0;
    protected virtual bool PadCancel() => false;
    protected virtual bool PadScroll(in PadPart place, int rows) => false;
    protected virtual bool PadHasTabs => false;
    protected virtual bool PadHasCategories => false;
    protected virtual bool PadTab(int by) => false;
    protected virtual bool PadCategory(int by) => false;
    protected virtual bool PadAdjust(in PadPart place, int by) => false;
    protected virtual bool PadAdjusts(in PadPart place) => false;
    /// <summary>The slot of a place whose item can be picked up: by itself the one a drag would begin on.</summary>
    protected virtual string PadItemSlot(in PadPart place) => SlotAt(place.MiddleX, place.MiddleY);

    /// <summary>The picture of the item in a slot, for the one that is carried.</summary>
    protected virtual string PadIcon(string slot) => null;

    /// <summary>The sound of the window's confirmed place, as of a pressed one.</summary>
    protected virtual void PadSound(in PadPart place) => UiSound.Play(window.PressSound(place.MiddleX, place.MiddleY));

    /// <summary>The quick slots an item or a skill can be put on, from the main display: how many there are, whether the player may fill
    /// one, what stands on it, and the drop of one of this window's slots onto it. Null: none is offered.</summary>
    public int QuickSlots;
    public Func<int, bool> QuickFree;
    public Func<int, string> QuickName;
    public Action<int, string> PutQuick;

    /// <summary>The line of a list that opens the list of the quick slots: those the player may fill, by number and by what is on them now.</summary>
    /// <param name="still">The slot still has what the list was opened for.</param>
    protected void QuickLine(PadMenu menu, string slot, Func<bool> still)
    {
        if (PutQuick == null || QuickSlots <= 0) return;
        string label = Localize(InventoryController.OfferKey + "quick_slot");
        menu.Add(label, () =>
        {
            if (!still()) return;
            menu.Begin(label);
            for (int i = 0; i < QuickSlots; i++)
            {
                if (QuickFree?.Invoke(i) == false) continue;
                int quick = i;
                string name = QuickName?.Invoke(i) ?? "";
                menu.Add($"{i + 1}  {(name.Length > 0 ? name : "-")}", () => { if (still()) PutQuick(quick, slot); });
            }
            menu.Show();
        });
    }

    /// <summary>Puts the lines of a player's menu into the pad's list, in the place of the menu itself, which only the mouse can use.</summary>
    /// <param name="open">What the right click on the player sends.</param>
    protected void PlayerLines(PadMenu menu, Action open) => PopupMenuController.ForPad(new(menu, Common("s_word_no", "no")), open);

    /// <summary>A word of the pad's own ($s_ms2godot_pad_&lt;name&gt;), which no data set has.</summary>
    protected string PadOwn(string name) => Localize(PadWords.KeyOf(name));
    /// <summary>A word of the game, or the pad's own where the data set has none.</summary>
    protected string Common(string key, string own) => Host?.Model?.Tables?.Common(key) is { Length: > 0 } s ? s : PadOwn(own);

    /// <summary>A rectangle of the window on its player's stage.</summary>
    public (double X, double Y, double Width, double Height) OnStage(double x, double y, double width, double height)
    {
        var (left, top) = Entity.LocalToGlobal(x, y);
        var (right, bottom) = Entity.LocalToGlobal(x + width, y + height);
        return (left, top, right - left, bottom - top);
    }

    /// <summary>The window's own rectangle on that stage.</summary>
    public (double X, double Y, double Width, double Height) PanelOnStage => OnStage(Places.X, Places.Y, Sizes.Width, Sizes.Height);

    bool IPadWindow.TakesPad => HasPadPlaces && Entity is { visible: true, Parent: not null } && Host != null && motion != Motion.Close;
    bool IPadWindow.TakesAll => PadTakesAll;
    bool IPadWindow.EntersByItself => PadEntersByItself;
    object IPadWindow.Page => PadPage;
    void IPadWindow.ListPlaces(PadParts into) => PadPlaces(into);
    long IPadWindow.ThingAt(in PadPart place) => PadThing(place);
    int IPadWindow.PlaceOf(int kind, long thing) => PadPlaceOf(kind, thing);
    (int Kind, int Index) IPadWindow.FirstPlace => PadFirst;

    (double X, double Y, double Width, double Height) IPadWindow.MarkOf(in PadPart place) => PadMark(place);
    void IPadWindow.FocusOn(in PadPart place) { padOn = true; PadLight(place); }
    void IPadWindow.FocusGone()
    {
        if (!padOn) return;
        padOn = false;
        if (Entity == null) return;
        window.MouseGone();
        HideTooltip();
    }
    void IPadWindow.BringForward() { if (RaisedByPress) Send("OnTopMostLayer"); }

    /// <summary>The canvas draws the window anew.</summary>
    public void DrawnAnew() => drawings++;
    int drawings;
    int IPadWindow.Drawings => drawings;
    string IPadWindow.WordFor(in PadPart place) => PadWord(place);
    void IPadWindow.Confirm(in PadPart place, PadMenu menu) { PadSound(place); PadPress(place, menu); }
    void IPadWindow.FillMenu(in PadPart place, PadMenu menu) => PadLines(place, menu);
    bool IPadWindow.HasMenu(in PadPart place) => PadHasLines(place);
    bool IPadWindow.Cancel() => PadCancel();
    bool IPadWindow.Scroll(in PadPart place, int rows) => PadScroll(place, rows);
    bool IPadWindow.HasTabs => PadHasTabs;
    bool IPadWindow.HasCategories => PadHasCategories;
    bool IPadWindow.StepTab(int by) => PadTab(by);
    bool IPadWindow.StepCategory(int by) => PadCategory(by);
    bool IPadWindow.Adjust(in PadPart place, int by) => PadAdjust(place, by);
    bool IPadWindow.Adjusts(in PadPart place) => PadAdjusts(place);

    string IPadWindow.ItemSlot(in PadPart place) => PadItemSlot(place);
    string IPadWindow.DropSlot(in PadPart place) => SlotAt(place.MiddleX, place.MiddleY);
    long IPadWindow.ItemIn(string slot) => ItemIn(slot);
    string IPadWindow.IconIn(string slot) => PadIcon(slot);
    void IPadWindow.Lift(string slot)
    {
        if (Entity == null) return;
        if (slot != null) HideTooltip();
        Dragged(slot);
    }
    void IPadWindow.PutDown(string from, string to) => Stage?.MoveNative(from, to);
}

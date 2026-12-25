using System.Globalization;
using Ms2.Avm2;

namespace Ms2.Ui.Hud;

/// <summary>What of the drawn attribute window looks different.</summary>
[Flags]
public enum RemakeDirty
{
    None = 0,
    /// <summary>The panel's or the film's frame.</summary>
    Motion = 1,
    /// <summary>What is told of the item: another item, or everything about it.</summary>
    Info = 2,
    /// <summary>The counts and the fee.</summary>
    Values = 4,
    Button = 8,
    Items = 16,
    ItemBar = 32,
    /// <summary>The locks beside the attributes.</summary>
    Locks = 64,
    /// <summary>The boxes of attributes: which one is under the mouse and which one is kept.</summary>
    Boxes = 128,
    /// <summary>The light on the slot under the mouse.</summary>
    Light = 256,
    All = 511,
}

/// <summary>Where the window is: no item, an item to change, the film, the choice between two sets, the set that was kept.</summary>
public enum RemakePhase { Empty, Chosen, Film, Choice, Applied }

/// <summary>
/// What the attribute window shows and what its clicks do, for every layout of it. The clicks reach
/// <see cref="ItemRemakeOptionDialogController"/> as the movie's callbacks; it asks and sends. The frames are those of the window's own
/// clips at 60 a second.
/// </summary>
public abstract class RemakeWindowState : IRemakeWindow
{
    public virtual bool CoversStage => false;

    /// <summary>The panel's clip: where each of its motions begins and rests.</summary>
    public const int EmptyRest = 9, ChooseFrom = 11, ChooseRest = 39, ChangeFrom = 41, ChangeRest = 69, FilmFrom = 71, FilmRest = 177, KeepFrom = 178, KeepRest = 202;
    /// <summary>Ticks of the film until its end is told and the sets can be chosen from.</summary>
    public const int ChoiceTick = 90;
    /// <summary>Ticks until the last light of the film and the one of the kept set are out.</summary>
    public const int FilmTicks = 120, KeepTicks = 120;
    public const double Rate = 60;
    /// <summary>An answer that takes longer shows on the button; a shorter one would only flicker.</summary>
    public const double WaitShows = 0.25;
    /// <summary>A longer frame counts as this much, so the film is seen after a hitch too.</summary>
    const double LongestStep = 0.1;

    // what the window asks of its host
    /// <summary>A callback of the window to its controller, by the movie's callback name.</summary>
    public Action<string, object[]> Report;
    /// <summary>A slot's members from the controller; false = no item.</summary>
    public Func<string, List<(string, object)>, bool> SlotMembers;
    /// <summary>Makes the window's objects on its host's stage and gives the dialog's entity.</summary>
    public Func<UiHost, AsObject> Opening;
    /// <summary>What the server still has to answer.</summary>
    public Func<RemakeWait> Wait = static () => RemakeWait.None;
    /// <summary>Whether an attribute can be kept now; the controller says why not.</summary>
    public Func<bool> LockAllowed = static () => false;

    readonly List<string> items = new();
    double frame, film = -1, waited;
    int rest = EmptyRest;
    bool asked;
    RemakeWait last;

    public RemakePhase Phase { get; private set; }
    /// <summary>The panel's frame.</summary>
    public int Frame => (int)frame;
    /// <summary>Ticks since the answer came or, in <see cref="RemakePhase.Applied"/>, since a set was kept; -1 without either.</summary>
    public int Film => (int)Math.Floor(film);
    public RemakeInfo Shown { get; private set; }
    public RemakeResult Outcome { get; private set; }
    public RemakeFinal Kept { get; private set; }
    public IReadOnlyList<string> Items => items;
    /// <summary>The bag item with the mark, 0 for none.</summary>
    public long Marked { get; private set; }
    /// <summary>The attribute that is kept by the change, -1 for none.</summary>
    public int Locked { get; private set; } = -1;
    /// <summary>The set that is kept: 0 the one from before, 1 the new one.</summary>
    public int Selected { get; private set; }

    AsObject IRemakeWindow.Open(UiHost host) => Opening(host);

    // ---- what a layout does about a change

    protected abstract void Mark(RemakeDirty what);
    /// <summary>One slot is filled again.</summary>
    protected abstract void SlotFilled(string binding);
    /// <summary>The list is another one.</summary>
    protected virtual void ListsChanged() { }
    /// <summary>What lies under the mouse may have moved.</summary>
    protected virtual void Moved() { }

    // ---- what the controller tells

    public void Start() => Empty();
    public void Reset() => Empty();

    void Empty()
    {
        (Phase, Shown, Outcome, Kept, Marked, Locked, Selected, asked) = (RemakePhase.Empty, null, null, null, 0, -1, 0, false);
        (frame, rest, film) = (0, EmptyRest, -1);
        Mark(RemakeDirty.All);
        Moved();
    }

    public void SetItems(IReadOnlyList<string> bindings)
    {
        items.Clear();
        if (bindings != null) items.AddRange(bindings);
        Mark(RemakeDirty.Items | RemakeDirty.ItemBar);
        ListsChanged();
        Moved();
    }

    public void Show(RemakeInfo info)
    {
        if (info == null) return;
        bool first = Phase == RemakePhase.Empty;
        (Phase, Shown, Outcome, Kept, Marked, Locked, Selected, asked) = (RemakePhase.Chosen, info, null, null, info.Uid, -1, 0, false);
        film = -1;
        (frame, rest) = first ? (ChooseFrom, ChooseRest) : (ChangeFrom, ChangeRest);
        Mark(RemakeDirty.All);
        Moved();
    }

    public void Update(RemakeInfo info)
    {
        if (Shown == null || info == null || info.Uid != Shown.Uid) return;
        (Shown.Ingredients, Shown.SaleDesc, Shown.Fee) = (info.Ingredients, info.SaleDesc, info.Fee);
        Mark(RemakeDirty.Values);
        Moved();
    }

    public void Result(RemakeResult result)
    {
        if (result == null) return;
        (Phase, Outcome, Kept, Selected, asked) = (RemakePhase.Film, result, null, 0, false);
        (frame, rest, film) = (FilmFrom, FilmRest, 0);
        Mark(RemakeDirty.All);
        Moved();
    }

    public void Applied(RemakeFinal final)
    {
        (Phase, Kept, Marked, asked) = (RemakePhase.Applied, final, 0, false);   // the work is done: no item is marked
        (frame, rest, film) = (KeepFrom, KeepRest, 0);
        Mark(RemakeDirty.All);
        Moved();
    }

    public void SlotChanged(string binding) { if (binding != null) SlotFilled(binding); }

    // ---- what a click does

    /// <summary>The item in the window: the one to change, or the one whose sets are shown.</summary>
    public long Uid => Phase switch { RemakePhase.Empty => 0, RemakePhase.Chosen => Shown.Uid, _ => Outcome?.Uid ?? Shown?.Uid ?? 0 };
    public bool HasLocks => Phase == RemakePhase.Chosen && Shown.EnableLock && Shown.OptionCount > 0;

    /// <summary>The answer is late enough to show.</summary>
    bool Held => last == RemakeWait.Remake || last != RemakeWait.None && waited >= WaitShows;
    public bool ButtonOn => Phase switch
    {
        RemakePhase.Chosen or RemakePhase.Applied => !Held,
        RemakePhase.Choice => true,
        _ => false,
    };
    /// <summary>The button says what it does next: with the choice it keeps a set, after that it takes the item once more.</summary>
    public string ButtonKey => Phase switch
    {
        RemakePhase.Choice => "$s_itemremake_apply",
        RemakePhase.Applied when !asked => "$s_itemremake_retry",
        _ => "$s_itemremake_try",
    };
    /// <summary>Between the answer and the choice the bag's items do nothing.</summary>
    public bool CanChoose => Phase is not (RemakePhase.Film or RemakePhase.Choice) && Wait() is RemakeWait.None or RemakeWait.Select;

    /// <summary>A bag item is clicked. Its mark shows at once, before the answer.</summary>
    public void ChooseItem(long uid)
    {
        if (uid == 0 || !CanChoose || Wait() == RemakeWait.Select && Marked == uid) return;
        Marked = uid;
        asked = true;
        Mark(RemakeDirty.Items | RemakeDirty.Button);
        Report?.Invoke("onSelectItem", new object[] { Text(uid) });
        Poll(0);
        if (last != RemakeWait.Select) Unask();
    }

    /// <summary>Nothing was asked, or nobody answers: the mark goes back to the item to change, if one is in the window. It
    /// stays there through the film and the choice.</summary>
    void Unask()
    {
        long own = Phase == RemakePhase.Applied ? 0 : Shown?.Uid ?? 0;
        if (Marked == own && !asked) return;
        (Marked, asked) = (own, false);
        Mark(RemakeDirty.Items | RemakeDirty.Button);
    }

    /// <summary>A lock beside an attribute: one attribute at most is kept.</summary>
    public void ToggleLock(int option)
    {
        if (!HasLocks || option < 0 || option >= Shown.OptionCount || Wait() != RemakeWait.None) return;
        if (Locked == option) Locked = -1;
        else if (LockAllowed()) Locked = option;
        else return;
        Mark(RemakeDirty.Locks);
    }

    /// <summary>One of the two sets is picked; nothing is sent before the button.</summary>
    public void Select(int set)
    {
        if (Phase != RemakePhase.Choice || set is not (0 or 1) || Selected == set) return;
        Selected = set;
        Mark(RemakeDirty.Boxes);
    }

    /// <summary>The large button: the change, the keeping of a set, or the same item again.</summary>
    public void Press()
    {
        if (!ButtonOn || Uid == 0) return;
        if (Phase == RemakePhase.Choice) { Report?.Invoke("onClickApply", new object[] { Selected }); return; }
        if (Wait() != RemakeWait.None) return;
        if (Phase == RemakePhase.Applied) { ChooseItem(Uid); return; }
        Report?.Invoke("onClickRemake", new object[] { Text(Uid), Locked });
        Poll(0);
    }

    static string Text(long uid) => uid.ToString(CultureInfo.InvariantCulture);

    // ---- time

    bool FilmRuns => film >= 0 && film < (Phase == RemakePhase.Applied ? KeepTicks : FilmTicks);

    /// <summary>Something moves, or an answer is out.</summary>
    protected bool Runs => frame < rest || FilmRuns || last != RemakeWait.None || Wait() != RemakeWait.None;

    protected void Step(double dt)
    {
        double ticks = Math.Min(dt, LongestStep) * Rate;
        if (frame < rest) { frame = Math.Min(rest, frame + ticks); Mark(RemakeDirty.Motion); }
        if (FilmRuns)
        {
            film += ticks;
            Mark(RemakeDirty.Motion);
            if (Phase == RemakePhase.Film && film >= ChoiceTick)
            {
                Phase = RemakePhase.Choice;
                Mark(RemakeDirty.Button | RemakeDirty.Boxes);
                Report?.Invoke("onEndRemakeAni", Array.Empty<object>());
                Moved();
            }
        }
        Poll(dt);
    }

    /// <summary>Follows the controller's wait, which can also end without any message.</summary>
    void Poll(double dt)
    {
        var now = Wait();
        bool held = Held;
        if (now != last)
        {
            bool ended = now == RemakeWait.None;
            (last, waited) = (now, 0);
            if (ended) Unask();
        }
        else if (now != RemakeWait.None) waited += dt;
        if (held != Held) Mark(RemakeDirty.Button);
    }
}

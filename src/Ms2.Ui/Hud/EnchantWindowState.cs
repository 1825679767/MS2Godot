using Ms2.Avm2;
using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>What of the drawn enchant window looks different.</summary>
[Flags]
public enum EnchantDirty
{
    None = 0,
    /// <summary>The panel's or the film's frame.</summary>
    Motion = 1,
    /// <summary>What is told of the item: another item, or everything about it.</summary>
    Info = 2,
    /// <summary>The chance, the charges and the counts.</summary>
    Values = 4,
    Button = 8,
    Items = 16,
    Catalysts = 32,
    Stack = 64,
    Result = 128,
    Gauge = 256,
    ItemBar = 512,
    CatalystBar = 1024,
    BagInfo = 2048,
    /// <summary>The light on the slot under the mouse.</summary>
    Light = 4096,
    All = 8191,
}

/// <summary>Where the window is: no item, an item to enchant, the result's film before and after its end.</summary>
public enum EnchantPhase { Empty, Chosen, Film, Done }

/// <summary>
/// What the enchant window shows and what its clicks do, for every layout of it. The clicks reach
/// <see cref="ItemEnchantDialogController"/> as the movie's callbacks; its book asks and sends. The frames are those of the window's own
/// clips at 60 a second.
/// </summary>
public abstract class EnchantWindowState : IEnchantWindow
{
    public virtual bool CoversStage => false;

    /// <summary>The panel's clip: where each of its motions begins and rests.</summary>
    public const int EmptyRest = 9, ChooseFrom = 11, ChooseRest = 39, ChangeFrom = 41, ChangeRest = 69, FilmFrom = 71, FilmRest = 177;
    /// <summary>Ticks of the film: the window tells its end, the result's clips begin to play, the last of them rests.</summary>
    public const int CompleteTick = 90, ResultTick = 91, FilmTicks = 211;
    /// <summary>The peachy gauge's effect.</summary>
    public const int ChargeFrom = 2, ChargeRest = 70;
    public const double Rate = 60;
    /// <summary>An answer that takes longer shows on the buttons; a shorter one would only flicker.</summary>
    public const double WaitShows = 0.25;
    /// <summary>A press this soon after the last one is its double click. The answer can be here by then, and it would pay a second time.</summary>
    public const double DoublePress = 0.5;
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
    public Func<EnchantWait> Wait = static () => EnchantWait.None;
    /// <summary>An answer came, or none will come any more.</summary>
    public Action WaitEnded;

    readonly List<string> items = new(), catalysts = new();
    readonly HashSet<long> put = new();
    double frame, film = -1, charge = -1, waited, pressed = DoublePress;
    int rest = EmptyRest;
    bool asked;
    EnchantWait last;

    public EnchantPhase Phase { get; private set; }
    /// <summary>The panel's frame.</summary>
    public int Frame => (int)frame;
    /// <summary>Ticks since the result came, -1 without one.</summary>
    public int Film => (int)Math.Floor(film);
    /// <summary>The frame of the gauge's effect, 0 at rest.</summary>
    public int ChargeFrame => charge < 0 ? 0 : (int)charge;
    /// <summary>All that is known of the chosen item; null before the first.</summary>
    public EnchantInfo Shown { get; private set; }
    public EnchantResult Outcome { get; private set; }
    public IReadOnlyList<string> Items => items;
    public IReadOnlyList<string> Catalysts => catalysts;
    /// <summary>The bag item with the mark, 0 for none.</summary>
    public long Marked { get; private set; }
    public bool IsPut(long uid) => put.Contains(uid);
    public int PutCount => put.Count;

    public bool HasGauge => Shown?.Frame == EnchantInfo.GaugeFrame;
    public bool HasStack => Shown?.Frame == EnchantInfo.FailStackFrame;

    AsObject IEnchantWindow.Open(UiHost host) => Opening(host);

    // ---- what a layout does about a change

    protected abstract void Mark(EnchantDirty what);
    /// <summary>One slot is filled again.</summary>
    protected abstract void SlotFilled(string binding);
    /// <summary>The lists are other ones.</summary>
    protected virtual void ListsChanged() { }
    /// <summary>What lies under the mouse may have moved.</summary>
    protected virtual void Moved() { }

    /// <summary>The uid in a binding, after its last dot.</summary>
    public static long UidOf(string binding) =>
        binding != null && long.TryParse(binding.AsSpan(binding.LastIndexOf('.') + 1), out long uid) ? uid : 0;

    // ---- what the controller tells

    public void Start(int mode) => Empty();
    public void Reset() => Empty();

    void Empty()
    {
        (Phase, Shown, Outcome, Marked, asked) = (EnchantPhase.Empty, null, null, 0, false);
        (frame, rest, film, charge) = (0, EmptyRest, -1, -1);
        put.Clear();
        Mark(EnchantDirty.All);
        Moved();
    }

    public void SetItems(IReadOnlyList<string> bindings) { Take(items, bindings); Mark(EnchantDirty.Items | EnchantDirty.ItemBar); ListsChanged(); Moved(); }
    public void SetIngredients(IReadOnlyList<string> bindings) { Take(catalysts, bindings); Mark(EnchantDirty.Catalysts | EnchantDirty.CatalystBar); ListsChanged(); Moved(); }
    static void Take(List<string> to, IReadOnlyList<string> from) { to.Clear(); if (from != null) to.AddRange(from); }

    public void Show(EnchantInfo info)
    {
        bool first = Phase == EnchantPhase.Empty;
        if (info != null)
        {
            Shown = new EnchantInfo();
            Merge(info);
            TakePut(info.EquipList);
            Marked = info.Uid ?? 0;
        }
        // an answer in the middle of the film ends it, as the clip's jump does
        (Phase, Outcome, film, charge, asked) = (EnchantPhase.Chosen, null, -1, -1, false);
        (frame, rest) = first ? (ChooseFrom, ChooseRest) : (ChangeFrom, ChangeRest);
        Mark(EnchantDirty.All);
        Moved();
    }

    public void Update(EnchantInfo info)
    {
        if (Shown == null || info == null) return;
        Merge(info);
        if (info.EquipList != null) TakePut(info.EquipList);
        Mark(EnchantDirty.Values | EnchantDirty.Stack | EnchantDirty.Catalysts | EnchantDirty.Gauge);
        Moved();
    }

    public void Charge(EnchantInfo info, bool up)
    {
        Update(info);
        if (up && Shown != null) { charge = ChargeFrom; Mark(EnchantDirty.Gauge); }
    }

    public void Result(EnchantResult result)
    {
        (Phase, Outcome, film, charge) = (EnchantPhase.Film, result, 0, -1);
        (frame, rest) = (FilmFrom, FilmRest);
        Mark(EnchantDirty.All);
        Moved();
    }

    public void SlotChanged(string binding) { if (binding != null) SlotFilled(binding); }

    void TakePut(IReadOnlyList<long> uids) { put.Clear(); if (uids != null) foreach (long u in uids) put.Add(u); }

    /// <summary>An update says only what it changes.</summary>
    void Merge(EnchantInfo i)
    {
        var s = Shown;
        s.Id = i.Id ?? s.Id;
        s.ItemName = i.ItemName ?? s.ItemName;
        s.Prop = i.Prop ?? s.Prop;
        s.Desc = i.Desc ?? s.Desc;
        s.Uid = i.Uid ?? s.Uid;
        s.Frame = i.Frame ?? s.Frame;
        s.SaleDesc = i.SaleDesc ?? s.SaleDesc;
        s.Options = i.Options ?? s.Options;
        s.EnchantItem = i.EnchantItem ?? s.EnchantItem;
        s.Ingredients = i.Ingredients ?? s.Ingredients;
        s.Fee = i.Fee ?? s.Fee;
        s.EquipIngredient = i.EquipIngredient ?? s.EquipIngredient;
        s.FailStack = i.FailStack ?? s.FailStack;
        s.ExpPercent = i.ExpPercent ?? s.ExpPercent;
        s.ExpText = i.ExpText ?? s.ExpText;
    }

    // ---- what a click does

    /// <summary>The film runs: no click counts until its end, as in the original.</summary>
    public bool Filming => Phase == EnchantPhase.Film;
    /// <summary>The answer is late enough to show.</summary>
    bool Held => last == EnchantWait.Enchant || last != EnchantWait.None && waited >= WaitShows;

    public bool ButtonOn => Phase is EnchantPhase.Chosen or EnchantPhase.Done && !Held;
    /// <summary>The button enchants again after the film: it takes the item once more.</summary>
    public string ButtonKey => Phase == EnchantPhase.Done && !asked ? "$s_enchant_retry" : "$s_enchant_try";
    public bool CanChoose => !Filming && Wait() != EnchantWait.Enchant;
    public bool CanPut => Phase == EnchantPhase.Chosen && Wait() is EnchantWait.None or EnchantWait.Material;
    public bool StackUpOn => Phase == EnchantPhase.Chosen && HasStack && Shown.FailStack is { } f && f.Current < f.Maximum && !Held;
    public bool StackDownOn => Phase == EnchantPhase.Chosen && HasStack && Shown.FailStack is { Current: > 0 } && !Held;

    /// <summary>A bag item is clicked. Its mark shows at once, before the answer.</summary>
    public void ChooseItem(long uid)
    {
        if (uid == 0 || !CanChoose || Wait() == EnchantWait.Select && Marked == uid) return;
        Ask(uid, false);
    }

    void Ask(long uid, bool again)
    {
        Marked = uid;
        asked = true;
        Mark(EnchantDirty.Items | EnchantDirty.Button);
        Report?.Invoke("onSelectItem", new object[] { Text(uid), again });
        Poll(0);
        if (last != EnchantWait.Select) Unask();
    }

    /// <summary>Nothing was asked, or nobody answers: the mark goes back to the item shown, which keeps it until the film's end.</summary>
    void Unask()
    {
        long own = Phase is EnchantPhase.Chosen or EnchantPhase.Film ? Shown?.Uid ?? 0 : 0;
        if (Marked == own && !asked) return;
        (Marked, asked) = (own, false);
        Mark(EnchantDirty.Items | EnchantDirty.Button);
    }

    /// <summary>A piece of equipment is put in or taken out; its mark follows the server's list.</summary>
    public void TogglePut(long uid)
    {
        if (uid == 0 || !CanPut) return;
        Report?.Invoke("onSelectEquipIngredient", new object[] { Text(uid), !put.Contains(uid) });
        Poll(0);
    }

    /// <summary>The large button: the enchant, or after a film the same item again.</summary>
    public void Press()
    {
        if (!ButtonOn || pressed < DoublePress || Wait() != EnchantWait.None || Shown?.Uid is not { } uid) return;
        pressed = 0;
        if (Phase == EnchantPhase.Done) { Ask(uid, true); return; }
        Report?.Invoke("onEnchant", new object[] { Text(uid) });
        Poll(0);
    }

    public void StackUp() { if (StackUpOn && Wait() == EnchantWait.None) { Report?.Invoke("onClickFailStackUp", Array.Empty<object>()); Poll(0); } }
    public void StackDown() { if (StackDownOn && Wait() == EnchantWait.None) { Report?.Invoke("onClickFailStackDown", Array.Empty<object>()); Poll(0); } }

    static string Text(long uid) => uid.ToString(System.Globalization.CultureInfo.InvariantCulture);

    // ---- time

    /// <summary>Something moves, or an answer is out.</summary>
    protected bool Runs => frame < rest || film >= 0 && film < FilmTicks || charge >= 0 || pressed < DoublePress || last != EnchantWait.None || Wait() != EnchantWait.None;

    protected void Step(double dt)
    {
        double ticks = Math.Min(dt, LongestStep) * Rate;
        if (pressed < DoublePress) pressed += dt;
        if (frame < rest) { frame = Math.Min(rest, frame + ticks); Mark(EnchantDirty.Motion); }
        if (charge >= 0)
        {
            charge += ticks;
            if (charge >= ChargeRest) charge = -1;
            Mark(EnchantDirty.Gauge);
        }
        if (film >= 0 && film < FilmTicks)
        {
            film = Math.Min(FilmTicks, film + ticks);
            Mark(EnchantDirty.Motion);
            if (Phase == EnchantPhase.Film && film >= CompleteTick) Complete();
        }
        Poll(dt);
    }

    void Complete()
    {
        Phase = EnchantPhase.Done;
        Marked = 0;
        put.Clear();
        Mark(EnchantDirty.Items | EnchantDirty.Catalysts | EnchantDirty.Button | EnchantDirty.Result);
        Report?.Invoke("onComplete", Array.Empty<object>());
        Moved();
    }

    /// <summary>Follows the book's wait, which can also end without any message.</summary>
    void Poll(double dt)
    {
        var now = Wait();
        bool held = Held;
        if (now != last)
        {
            bool ended = now == EnchantWait.None;
            (last, waited) = (now, 0);
            if (ended) { Unask(); WaitEnded?.Invoke(); }
        }
        else if (now != EnchantWait.None) waited += dt;
        if (held != Held) Mark(EnchantDirty.Button | EnchantDirty.Stack);
    }

    // ---- the result's clips, which stand on their first frame until the film's end

    /// <summary>The frame of a result clip which plays from <paramref name="first"/> to <paramref name="end"/>.</summary>
    public int ResultFrame(int first, int end) => Math.Clamp(first + Film - ResultTick, first, end);
    /// <summary>The frame of a light inside: it plays once when the film begins and again from the film's end.</summary>
    public int LightFrame(int born, int end) => Film < ResultTick ? Math.Clamp(Film, 0, end) : Math.Clamp(Film - ResultTick - born, 0, end);
}

using Ms2.Avm2;

namespace Ms2.Ui.Hud;

/// <summary>The parts of the trade window whose picture changed since it was last drawn. The slots have marks of their own.</summary>
[Flags]
public enum TradeDirty { None = 0, Back = 1, Names = 2, Profiles = 4, Fees = 8, Mesos = 16, Latches = 32, Buttons = 64, Hover = 128, All = 255 }

/// <summary>
/// A trade without its places: both offers, the two locks, my typed mesos and which button takes a press now, the same for every
/// layout. <see cref="TradeDialogController"/> checks, sends and is told; nothing here speaks to the server.
/// </summary>
public abstract class TradeState : ITradeWindow
{
    public const int Slots = TradeDialogController.SlotCount;
    /// <summary>The first of my slots among all of them: the partner's come before.</summary>
    public const int MySlots = Slots, AllSlots = 2 * Slots;
    /// <summary>The seconds a button waits for an answer that does not come.</summary>
    public const double LongestWait = 5;

    public Action<string, object[]> Report = static (_, _) => { };
    public Action CloseAsked;
    public Func<UiHost, AsObject> Opening;
    /// <summary>Adds a slot's members to a list; false for an empty one.</summary>
    public Func<bool, int, List<(string Name, object Value)>, bool> SlotMembers;
    /// <summary>The item's own number in a slot, 0 for none.</summary>
    public Func<bool, int, long> ItemAt = static (_, _) => 0;
    /// <summary>My mesos are another number by typing, and are done with: the last gives false when the number was refused.</summary>
    public Action MesoTyped;
    public Func<bool> MesoDone;
    /// <summary>The mesos the player has besides those laid in.</summary>
    public Action<long> OwnedChanged;
    /// <summary>A slot was filled again.</summary>
    public Action Filled;

    AsObject ITradeWindow.Open(UiHost host) => Opening(host);
    public abstract (double Width, double Height) CentredSize { get; }
    public virtual bool CoversStage => false;
    public virtual bool StepBack() => false;

    protected abstract void Mark(TradeDirty what);
    protected abstract void MarkSlot(int slot);
    /// <summary>Time has to pass: an answer is waited for.</summary>
    protected virtual void WaitBegan() { }

    // ---- the two sides

    readonly string[] names = ["", ""], profiles = ["", ""], fees = ["", ""], lines = ["", ""];
    readonly bool[] latched = new bool[2];
    static int Of(bool mine) => mine ? 1 : 0;

    public string NameOf(bool mine) => names[Of(mine)];
    /// <summary>The path of a side's profile picture.</summary>
    public string ProfileOf(bool mine) => profiles[Of(mine)];
    public string FeeOf(bool mine) => fees[Of(mine)];
    /// <summary>A side's mesos in words, "" where the feature is off.</summary>
    public string MesoLineOf(bool mine) => lines[Of(mine)];
    public bool Latched(bool mine) => latched[Of(mine)];
    public bool BothLatched => latched[0] && latched[1];
    /// <summary>The partner's mesos as the server said them.</summary>
    public string PartnerMeso { get; private set; } = "0";
    public string FeeNotice { get; private set; } = "";

    public void SetNames(string mine, string partner) { (names[1], names[0]) = (mine ?? "", partner ?? ""); Mark(TradeDirty.Names); }
    public void SetProfiles(string mine, string partner) { (profiles[1], profiles[0]) = (mine ?? "", partner ?? ""); Mark(TradeDirty.Profiles); }
    public void SetFeeNotice(string html) { FeeNotice = html ?? ""; Mark(TradeDirty.Fees); }
    public void SetFee(bool mine, string html) => SetLine(fees, mine, html);
    public void SetMesoLine(bool mine, string html) => SetLine(lines, mine, html);
    void SetLine(string[] of, bool mine, string html)
    {
        html ??= "";
        if (of[Of(mine)] == html) return;
        of[Of(mine)] = html;
        Mark(TradeDirty.Fees);
    }

    public void SetSideMeso(bool mine, string text)
    {
        if (mine)
        {
            // what the player is typing just now, or stepping to with the pad, is sent when it is done
            if (Meso is not { Focused: true } && !stepped) MesoText = text;
            return;
        }
        if (PartnerMeso != (text ?? "0")) PartnerOffer++;
        PartnerMeso = text ?? "0";
        Mark(TradeDirty.Mesos);
    }

    public void SetLatch(bool mine, bool on)
    {
        if (latched[Of(mine)] != on) PartnerOffer++;
        latched[Of(mine)] = on;
        if (mine) lockOut = false;
        if (!on) ConfirmOut = false;
        if (mine && on)
        {
            if (Meso is { Focused: true } f) { f.Release(); f.Focus(false); }
            stepped = false;        // the server takes no other number now
            ClearChanged();
        }
        Mark(TradeDirty.Latches | TradeDirty.Buttons | TradeDirty.Mesos);
    }

    /// <summary>Goes up when what the partner lays in changes, and with each lock: a press that was meant for the offer before does nothing.</summary>
    public int PartnerOffer { get; private set; }

    // ---- what the partner changed after I had locked

    int changed;
    const int MesoBit = 1 << Slots;
    /// <summary>The partner's slot, or their mesos, became another one after I had locked, and I have not locked again since.</summary>
    public bool ChangedSlot(int partnerSlot) => (changed & 1 << partnerSlot) != 0;
    public bool ChangedMeso => (changed & MesoBit) != 0;
    public bool AnyChanged => changed != 0;

    public void SetOwned(long mesos) => OwnedChanged?.Invoke(mesos);

    public virtual void MarkChanged(int slot, bool again = false)
    {
        changed |= slot < 0 ? MesoBit : 1 << slot;
        if (slot >= 0) MarkSlot(slot);
        Mark(TradeDirty.Mesos | TradeDirty.Latches);
    }

    void ClearChanged()
    {
        if (changed == 0) return;
        for (int i = 0; i < Slots; i++) if (ChangedSlot(i)) MarkSlot(i);
        changed = 0;
    }

    // ---- the slots: 0 to 4 the partner's, 5 to 9 mine

    readonly BagSlotLook[] looks = Enumerable.Range(0, AllSlots).Select(static _ => new BagSlotLook()).ToArray();
    readonly string[] itemNames = new string[AllSlots];
    readonly List<(string Name, object Value)> members = new();

    public static bool IsMine(int slot) => slot >= MySlots;
    public static int Numbered(bool mine, int slot) => mine ? MySlots + slot : slot;
    /// <summary>The binding of a slot.</summary>
    public static string BindingOf(int slot) => TradeDialogController.SlotName(IsMine(slot), slot % Slots);
    public long ItemIn(int slot) => ItemAt(IsMine(slot), slot % Slots);

    /// <summary>Reads a slot from the controller again and gives what it shows.</summary>
    public BagSlotLook ReadSlot(int slot)
    {
        members.Clear();
        bool any = SlotMembers != null && SlotMembers(IsMine(slot), slot % Slots, members);
        looks[slot].Read(any ? members : null);
        itemNames[slot] = any ? BagSlotLook.Text(members, "itemName") ?? "" : "";
        return looks[slot];
    }
    public BagSlotLook Look(int slot) => looks[slot];
    /// <summary>The item's name as html, "" for an empty slot.</summary>
    public string ItemName(int slot) => itemNames[slot] ?? "";

    public virtual void SlotChanged(bool mine, int slot)
    {
        if (mine) { removing &= ~(1 << slot); adding.Clear(); } else PartnerOffer++;
        SlotAgain(mine, slot);
    }

    public virtual void SlotAgain(bool mine, int slot)
    {
        MarkSlot(Numbered(mine, slot));
        Filled?.Invoke();
    }

    /// <summary>My items and mesos can be changed now.</summary>
    public bool Editable => !Latched(true) && !lockOut && !ConfirmOut;

    int removing;       // my slots whose item is asked back
    /// <summary>Takes an item back out of my side.</summary>
    public void Remove(int slot)
    {
        if (IsMine(slot)) Report("notifySlotUse", [BindingOf(slot), 1]);
    }

    public bool RemoveBegins(int slot)
    {
        if (!Editable || ItemIn(MySlots + slot) == 0 || (removing & 1 << slot) != 0) return false;
        removing |= 1 << slot;
        Await();
        return true;
    }

    readonly HashSet<long> adding = new();
    /// <summary>An item of the bag is on its way into my side.</summary>
    public bool Adding => adding.Count != 0;
    public bool AddBegins(long uid)
    {
        if (!adding.Add(uid)) return false;
        Await();
        return true;
    }

    /// <summary>Puts the item into the chat line, from either side.</summary>
    public void Link(int slot) { if (ItemIn(slot) != 0) Report("notifySlotShiftClick", [BindingOf(slot)]); }
    /// <summary>The other uses of a slot, as the original's: the preview while its key is held.</summary>
    public void Use(int slot)
    {
        if (IsMine(slot)) Remove(slot); else Report("notifySlotUse", [BindingOf(slot), 1]);
    }

    // ---- my mesos

    /// <summary>Where they are typed.</summary>
    public NativeTextField Meso { get; private set; }
    /// <summary>What is being composed in a field becomes text.</summary>
    public Action<NativeTextField> FinishTyping;
    int mesoMax = 13;

    public void TakeField(NativeTextField field)
    {
        Meso = field;
        field.Align = 1;
        field.Field.restrict = "0-9,";
        field.Field.maxChars = mesoMax;
        field.Changed += Typed;
        field.FocusChanged += on =>
        {
            Mark(TradeDirty.Mesos);
            if (on) return;
            if (field.Text.Length == 0) MesoText = "0";
            refused = MesoDone?.Invoke() == false;
        };
    }

    string mesoText = "0";      // without a field to type in
    public string MesoText
    {
        get => Meso?.Text ?? mesoText;
        set
        {
            if (MesoText == value) return;
            if (Meso != null) Meso.SetText(value ?? "0"); else mesoText = value ?? "0";
            Mark(TradeDirty.Mesos);
        }
    }

    /// <summary>A number that was asked for elsewhere: checked and sent as a typed one.</summary>
    public void GiveMeso(long mesos)
    {
        string text = NumberText.Group(mesos.ToString(System.Globalization.CultureInfo.InvariantCulture));
        if (!Editable || text == MesoText) return;
        MesoText = text;
        MesoTyped?.Invoke();
        MesoDone?.Invoke();
    }

    bool stepped;
    /// <summary>One step up or down by the pad. The number is sent when the player goes on, as a typed one (<see cref="EndSteps"/>).</summary>
    public void StepMeso(int by)
    {
        if (!Editable) return;
        string text = NumberText.Group(MessageBoxContent.NextMoney(NumberText.ParseInt64W(NumberText.NumericText(MesoText)), by)
            .ToString(System.Globalization.CultureInfo.InvariantCulture));
        if (text == MesoText) return;
        MesoText = text;
        MesoTyped?.Invoke();
        stepped = true;
    }

    /// <summary>The number the pad stepped to is done with: it is checked and sent.</summary>
    public void EndSteps()
    {
        if (!stepped) return;
        stepped = false;
        MesoDone?.Invoke();
    }

    public void SetMesoMax(int chars) { mesoMax = chars; if (Meso != null) Meso.Field.maxChars = chars; }

    /// <summary>The digits stand in groups as they are typed; the caret keeps the digits that were behind it.</summary>
    void Typed()
    {
        string typed = Meso.Text;
        int behind = 0;
        for (int i = Meso.Field.caretIndex; i < typed.Length; i++) if (typed[i] != ',') behind++;
        MesoTyped?.Invoke();
        string text = Grouped(Meso.Text);
        if (text != typed)
        {
            Meso.SetText(text);
            int caret = text.Length;
            for (; behind > 0 && caret > 0; caret--) if (text[caret - 1] != ',') behind--;
            Meso.Select(caret, caret);
        }
        Mark(TradeDirty.Mesos);
    }

    static string Grouped(string text)
    {
        text = text.Replace(",", "");
        if (text.Length == 0) return "";
        text = text.TrimStart('0');
        return text.Length == 0 ? "0" : NumberText.Group(text);
    }

    /// <summary>Gives the field the keys, all of its number selected.</summary>
    public void TypeMeso()
    {
        if (Meso == null || !Editable) return;
        Meso.Focus(true);
        Meso.Select(0, Meso.Text.Length);
    }

    /// <summary>The typed number is done with: it is checked and sent.</summary>
    public void EndMeso()
    {
        if (Meso is not { Focused: true } f) return;
        FinishTyping?.Invoke(f);
        f.Release();
        f.Focus(false);
        refused = false;
    }

    public bool EndTyping()
    {
        if (Meso is not { Focused: true }) return false;
        EndMeso();
        return true;
    }

    bool refused;
    /// <summary>The number typed last was just refused, by the press that ended it: that press does nothing else.</summary>
    protected bool TakeRefused() { bool was = refused; refused = false; return was; }

    // ---- the buttons

    bool lockOut;
    double waited;
    /// <summary>The confirm is on its way, or its question is being asked.</summary>
    public bool ConfirmOut { get; private set; }

    public bool CanLock => !Latched(true) && !lockOut;
    /// <summary>Only with both sides locked: the movie leaves its button on when one of them unlocks again.</summary>
    public bool CanConfirm => BothLatched && !ConfirmOut;
    public bool CanCancel => !ConfirmOut;

    public void PickLock()
    {
        if (!CanLock) return;
        lockOut = true;
        Await();
        Mark(TradeDirty.Buttons | TradeDirty.Mesos);
        Report("onLock", [MesoText.Replace(",", "")]);
    }

    public void PickConfirm()
    {
        if (!CanConfirm) return;
        ConfirmWaits();
        Report("onConfirm", []);
    }

    public void PickCancel() { if (CanCancel) Report("onCancel", []); }

    public void ConfirmWaits() { ConfirmOut = true; Mark(TradeDirty.Buttons); }

    public void AnswerCame()
    {
        lockOut = ConfirmOut = false;
        removing = 0;
        adding.Clear();
        Mark(TradeDirty.Buttons | TradeDirty.Mesos);
    }

    void Await() { waited = 0; WaitBegan(); }
    /// <summary>An answer is waited for that some servers do not give: the button comes back by itself.</summary>
    protected bool Awaits => lockOut || removing != 0 || Adding;
    protected void PassTime(double dt)
    {
        if (!Awaits || (waited += dt) < LongestWait) return;
        (lockOut, removing) = (false, 0);
        adding.Clear();
        Mark(TradeDirty.Buttons | TradeDirty.Mesos);
    }
}

/// <summary>What the mouse can be on in the trade window.</summary>
public enum TradeSpot { None, Body, DragBar, Close, Slot, Meso, Lock, Confirm, Cancel }

public readonly record struct TradeHit(TradeSpot Part, int Index = 0)
{
    // the generated comparison goes through a comparer per type, which a release build compiles at the first open
    public bool Equals(TradeHit o) => Part == o.Part && Index == o.Index;
    public override int GetHashCode() => (int)Part << 16 ^ Index;
}

/// <summary>The trade window drawn without its movie, in the original's layout (symbol UITradeDialogEx of the player's file): the
/// partner's side left, mine right.</summary>
public sealed partial class TradeWindow : TradeState, IDrawnWindow
{
    public const double Width = 563, Height = 804, BarHeight = 56;
    /// <summary>The two columns, and the first row of slots under the names.</summary>
    public const double PartnerX = 17, MyX = 286, RowsY = 229, RowStep = 71, RowWidth = 260, RowHeight = 68;
    /// <summary>An item's picture and its name in a row.</summary>
    public const double IconInset = 4, IconSize = 60;
    public const double ProfileY = 83, ProfileSize = 100;
    /// <summary>A profile picture's left end from its column's.</summary>
    public const double ProfileInset = 80;
    public const double MesoY = 585, MesoWidth = 260, MesoHeight = 30;
    /// <summary>The number in the field for mesos: how far in, how high, and what the coin leaves of it.</summary>
    public const double NumberX = 5, NumberY = 4, NumberWidth = 230, NumberHeight = 22;
    public const double CoverY = 226, PartnerCoverX = 15, MyCoverX = 284;

    public Action WindowDrag, WindowDrop;
    public Action<int> SlotDrag;
    public Action<TradeHit, TradeHit> Hovered;
    public Action Changed { get; set; }
    public Func<bool> ShiftDown = static () => false;
    public Func<uint> Now = static () => (uint)Environment.TickCount;

    /// <summary>The size the movie centres itself by: it holds the light along its title bar and the emblem too.</summary>
    public override (double Width, double Height) CentredSize => (605.5, 814.05);

    // ---- what is dirty

    TradeDirty dirty = TradeDirty.All;
    int slotDirty = (1 << AllSlots) - 1;
    protected override void Mark(TradeDirty what)
    {
        if (what == 0) return;
        bool first = !Dirty;
        dirty |= what;
        if (first) Changed?.Invoke();
    }
    protected override void MarkSlot(int slot)
    {
        bool first = !Dirty;
        slotDirty |= 1 << slot;
        if (first) Changed?.Invoke();
    }
    public void Wake() => Changed?.Invoke();
    protected override void WaitBegan() => Wake();
    public bool Dirty => dirty != TradeDirty.None || slotDirty != 0;
    public void MarkAll() { (dirty, slotDirty) = (TradeDirty.All, (1 << AllSlots) - 1); Changed?.Invoke(); }
    public TradeDirty TakeDirty() { var d = dirty; dirty = TradeDirty.None; return d; }
    public int TakeSlots() { int s = slotDirty; slotDirty = 0; return s; }

    public override void SlotAgain(bool mine, int slot)
    {
        base.SlotAgain(mine, slot);
        // the tooltip of a slot that is filled again under the mouse follows what is in it now
        if (hover == new TradeHit(TradeSpot.Slot, Numbered(mine, slot))) Hovered?.Invoke(hover, hover);
    }

    /// <summary>The slot whose item is being dragged (its icon is dimmed), -1 for none.</summary>
    public int Dragged { get; private set; } = -1;
    public void SetDragged(int slot)
    {
        if (slot == Dragged) return;
        int from = Dragged;
        Dragged = slot;
        if (from >= 0) MarkSlot(from);
        if (slot >= 0) MarkSlot(slot);
    }

    // ---- places

    public static (double X, double Y) RowPlace(int slot) => (IsMine(slot) ? MyX : PartnerX, RowsY + slot % Slots * RowStep);

    public static (double X, double Y, double Width, double Height) Box(TradeSpot part) => part switch
    {
        TradeSpot.Close => (523, 16, 26, 27),
        TradeSpot.Meso => (MyX, MesoY, MesoWidth, MesoHeight),
        TradeSpot.Lock => (285, 666, 262, 42),
        TradeSpot.Confirm => (162, 753, 120, 42),
        TradeSpot.Cancel => (281, 753, 120, 42),
        _ => default,
    };

    static bool In(double x, double y, (double X, double Y, double Width, double Height) b) => x >= b.X && y >= b.Y && x < b.X + b.Width && y < b.Y + b.Height;

    public TradeHit HitTest(double x, double y)
    {
        if (!In(x, y, (0, 0, Width, Height))) return default;
        if (In(x, y, Box(TradeSpot.Close))) return new(TradeSpot.Close);
        if (y < BarHeight) return new(TradeSpot.DragBar);
        if (y >= RowsY && y < RowsY + Slots * RowStep)
        {
            int row = (int)((y - RowsY) / RowStep);
            if (y - RowsY - row * RowStep >= RowHeight) return new(TradeSpot.Body);
            if (x >= PartnerX && x < PartnerX + RowWidth) return new(TradeSpot.Slot, row);
            if (x >= MyX && x < MyX + RowWidth) return new(TradeSpot.Slot, MySlots + row);
            return new(TradeSpot.Body);
        }
        for (var p = TradeSpot.Meso; p <= TradeSpot.Cancel; p++)
            if (In(x, y, Box(p))) return p == TradeSpot.Lock && Latched(true) ? new(TradeSpot.Body) : new(p);
        return new(TradeSpot.Body);
    }

    // ---- the mouse

    TradeHit hover, pressed;
    double pressX, pressY;
    long pressedItem, rightItem;
    int rightPressed = -1;
    bool barTaken;
    public TradeHit Hover => hover;
    public TradeHit Pressed => pressed;
    public bool Pressing => pressed.Part != TradeSpot.None;
    public bool Counting => Awaits;
    public void Advance(double dt) => PassTime(dt);

    static TradeDirty PartDirty(TradeHit h) => h.Part switch
    {
        TradeSpot.Slot => TradeDirty.Hover,
        TradeSpot.Meso => TradeDirty.Mesos,
        TradeSpot.Close or TradeSpot.Lock or TradeSpot.Confirm or TradeSpot.Cancel => TradeDirty.Buttons,
        _ => TradeDirty.None,
    };

    void SetHover(TradeHit to)
    {
        if (to == hover) return;
        var from = hover;
        hover = to;
        Mark(PartDirty(from) | PartDirty(to));
        Hovered?.Invoke(from, to);
    }

    void SetPressed(TradeHit to)
    {
        if (to == pressed) return;
        Mark(PartDirty(pressed) | PartDirty(to));
        pressed = to;
    }

    static readonly PressSounds PartSounds = PressSounds.Of(
        (TradeSpot.None, "no part"), (TradeSpot.Body, "the window's picture"), (TradeSpot.DragBar, "the title bar"),
        (TradeSpot.Slot, "an item slot; its item sounds by itself"), (TradeSpot.Meso, "a text field"));
    public PressSounds Sounds => PartSounds;
    public string PressSound(double x, double y) => HitTest(x, y) is var h && Enabled(h) ? PartSounds[(int)h.Part] : null;

    public bool Enabled(TradeHit h) => h.Part switch
    {
        TradeSpot.Lock => CanLock,
        TradeSpot.Confirm => CanConfirm,
        TradeSpot.Cancel => CanCancel,
        TradeSpot.Meso => Editable,
        _ => true,
    };

    public void MouseMove(double x, double y)
    {
        if (Meso is { Dragging: true } f) { f.Drag(InNumber(x)); return; }
        if (pressed.Part == TradeSpot.Slot && Math.Max(Math.Abs(x - pressX), Math.Abs(y - pressY)) >= BagWindow.DragDistance)
        {
            int slot = pressed.Index;
            SetPressed(default);
            if (Editable && IsMine(slot) && pressedItem != 0 && ItemIn(slot) == pressedItem) SlotDrag?.Invoke(slot);
        }
        SetHover(HitTest(x, y));
    }

    static double InNumber(double x) => x - Box(TradeSpot.Meso).X - NumberX - MessageBoxWindow.TextInset;

    void LetGo()
    {
        SetPressed(default);
        Meso?.Release();
        if (!barTaken) return;
        barTaken = false;
        WindowDrop?.Invoke();
    }

    public void MouseGone() { SetHover(default); LetGo(); rightPressed = -1; EndSteps(); }
    public void PressedOutside() => TakeRefused();

    public void MouseDown(double x, double y)
    {
        MouseMove(x, y);
        // the press took the keys from my mesos, and the number was refused: its message is up now
        if (TakeRefused() && hover.Part is TradeSpot.Lock or TradeSpot.Confirm) return;
        SetPressed(hover);
        (pressX, pressY) = (x, y);
        switch (hover.Part)
        {
            case TradeSpot.DragBar: barTaken = true; WindowDrag?.Invoke(); break;
            case TradeSpot.Slot: pressedItem = ItemIn(hover.Index); break;
            case TradeSpot.Meso when Editable && Meso is { } f: f.Press(InNumber(x), ShiftDown(), Now()); break;
        }
    }

    public void MouseUp(double x, double y, bool shift)
    {
        var from = pressed;
        LetGo();
        MouseMove(x, y);
        if (from.Part == TradeSpot.None || hover != from) return;
        if (shift && from.Part == TradeSpot.Slot) Link(from.Index); else Click(from);
    }

    void Click(TradeHit on)
    {
        if (!Enabled(on)) return;
        switch (on.Part)
        {
            case TradeSpot.Close: CloseAsked?.Invoke(); break;
            case TradeSpot.Lock: PickLock(); break;
            case TradeSpot.Confirm: PickConfirm(); break;
            case TradeSpot.Cancel: PickCancel(); break;
        }
    }

    public void RightDown(double x, double y)
    {
        rightPressed = HitTest(x, y) is { Part: TradeSpot.Slot } h ? h.Index : -1;
        rightItem = rightPressed >= 0 ? ItemIn(rightPressed) : 0;
    }

    public void RightUp(double x, double y)
    {
        int slot = rightPressed;
        rightPressed = -1;
        if (slot >= 0 && rightItem != 0 && HitTest(x, y) == new TradeHit(TradeSpot.Slot, slot) && ItemIn(slot) == rightItem) Use(slot);
    }

    public bool Wheel(double x, double y, int steps) => false;
}

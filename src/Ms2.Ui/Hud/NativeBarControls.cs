using Ms2.Avm2.Flash;

namespace Ms2.Ui.Hud;

/// <summary>
/// What the mouse finds on the main bar without its movie (ours): the quick slots, the two buttons that fold the rows beside them
/// and the page with its buttons. The slots are drawn by their row; this part draws the buttons and the page's number. The movie's
/// invisible slots and buttons still take the mouse; here nothing takes it where nothing is seen.
/// </summary>
public sealed class NativeBarControls : NativeHudPart
{
    [Flags]
    public enum Marks { Skills = 1, Common = 2, Previous = 4, Next = 8, Number = 16, Places = 32, All = 63 }

    /// <summary>One of the four buttons. Each of its states is one still picture of the button's clip.</summary>
    public sealed class Button
    {
        /// <summary>The frames of the button's states; those of a folded row's button begin <see cref="SelectedFrames"/> later.</summary>
        const int OverFrame = 10, DownFrame = 20, OffFrame = 30, SelectedFrames = 40;
        public const double Size = 26;

        internal Marks Mark;
        internal PartTrack Keys, Pad;
        internal bool Over, Down;

        public bool On { get; internal set; }
        public bool Folded { get; internal set; }
        public PartPlace Place { get; internal set; }
        public int Frame => (Folded ? SelectedFrames : 0) + (!On ? OffFrame : Down ? DownFrame : Over ? OverFrame : 0);
    }

    /// <summary>The movie counts a slot's tooltip place a little larger than its picture: measured.</summary>
    const double TipWidth = 65.35, TipHeight = 65.75;
    /// <summary>How far the mouse goes with a held slot before it is dragged.</summary>
    const double DragDistance = 4;
    /// <summary>The mouse's buttons as the slot's callback numbers them.</summary>
    const int Left = 0, Right = 1;

    readonly MainPlayerInfoController controller;
    readonly NativeBarSlots slots;
    readonly PartTrack numberKeys, numberPad;
    readonly Button[] buttons;
    Marks marks = Marks.All;
    // what the button went down on, whether the mouse has been on it ever since, and a button that folded its row: it shows no light
    // until the mouse left it
    object pointed, pressed, held, pressedRight;
    Button quiet;
    double pressX, pressY;

    /// <summary>The button of the skill row on the right, and of the common row on the left.</summary>
    public Button Skills { get; } = new() { Mark = Marks.Skills };
    public Button Common { get; } = new() { Mark = Marks.Common };
    public Button Previous { get; } = new() { Mark = Marks.Previous, On = true };
    public Button Next { get; } = new() { Mark = Marks.Next, On = true };

    /// <summary>The page of the quick slots, from 1.</summary>
    public int Page { get; private set; } = 1;
    /// <summary>Where the clip stands that the page's number is in.</summary>
    public PartPlace NumberPlace { get; private set; }

    /// <summary>The held slot was moved far enough to be dragged; true when the drag began.</summary>
    internal Func<NativeSlot, bool> DragStart;
    /// <summary>A slot is being dragged: no tooltip meanwhile.</summary>
    internal bool Dragging { get; private set; }

    protected override int TooltipId => -13;

    NativeBarControls(MainPlayerInfoController controller, object clip, NativeBarSlots slots, PartTrack[] keys, PartTrack[] pad)
        : base(controller.Host, clip)
    {
        (this.controller, this.slots) = (controller, slots);
        buttons = [Skills, Common, Previous, Next];
        for (int i = 0; i < buttons.Length; i++) (buttons[i].Keys, buttons[i].Pad) = (keys[i], pad[i]);
        (numberKeys, numberPad) = (keys[^1], pad[^1]);
        Listen("mouseDown", Down);
        Listen("mouseUp", Up);
        Listen("rightMouseDown", () => pressedRight = pointed);
        Listen("rightMouseUp", () => QuietTip(pointed as NativeSlot));
        Listen("rightClick", () =>
        {
            if (pressedRight is NativeSlot s && s == pointed) Use(s, Right);
            pressedRight = null;
        });
        slots.Placed += Place;
        Place();
    }

    /// <summary>Null when the player's file lacks one of the buttons.</summary>
    internal static NativeBarControls Of(MainPlayerInfoController controller, object clip, IPartPlaces places, NativeBarSlots slots) =>
        Tracks(places, false) is { } keys && Tracks(places, true) is { } pad ? new(controller, clip, slots, keys, pad) : null;

    /// <summary>Whether the player's file has all the buttons.</summary>
    internal static bool In(IPartPlaces places) => Tracks(places, false) != null && Tracks(places, true) != null;

    static PartTrack[] Tracks(IPartPlaces places, bool pad)
    {
        var (part, list) = pad ? (NativeBarSlots.PadPart, NativeBarSlots.PadList) : (NativeBarSlots.KeyPart, NativeBarSlots.KeyList);
        if (places.At(NativeBarSlots.Body, part, 0) is not { } body) return null;
        var all = new List<PartTrack>();
        foreach (var (clip, child) in new[] { ("m_skillExpansion", "m_toggle"), ("m_commonExpansion", "m_toggle"),
                                              ("m_page", "m_prev"), ("m_page", "m_next"), ("m_page", "m_pageNum") })
        {
            if (PartTrack.Of(places, list, clip) is not { } track || places.At(list + "/" + clip, child, 0) is not { } inner) return null;
            track = track.In(body);
            all.Add(child == "m_pageNum" ? track : track.With(inner));       // the number is drawn with its place in the page's clip
        }
        return all.ToArray();
    }

    void Place()
    {
        foreach (var b in buttons) b.Place = (slots.PadShown ? b.Pad : b.Keys)[slots.Frame];
        NumberPlace = (slots.PadShown ? numberPad : numberKeys)[slots.Frame];
        Mark(Marks.Places);
        HitsChanged();
    }

    // ---- what the controller says

    internal void Fold(bool skills, bool common)
    {
        Set(Skills, Skills.On, skills);
        Set(Common, Common.On, common);
        slots.Fold(skills, common);
    }

    internal void EnableRows(bool on)
    {
        Set(Skills, on, Skills.Folded);
        Set(Common, on, Common.Folded);
    }

    internal void EnablePages(bool on)
    {
        Set(Previous, on, false);
        Set(Next, on, false);
    }

    internal void SetPage(int page)
    {
        if (page == Page) return;
        Page = page;
        Mark(Marks.Number);
    }

    // ---- the mouse

    static bool Seen(in PartPlace p) => p.Alpha > 0;
    static bool Seen(NativeSlot s) => s.Shown && s.Alpha > 0;
    static RectD Box(in PartPlace p, double size) => new(p.X, p.Y, size * p.ScaleX, size * p.ScaleY);

    protected override void AddHits(AsGraphics g)
    {
        foreach (var b in buttons) if (Seen(b.Place)) Add(Box(b.Place, Button.Size));
        foreach (var s in slots.Row.Slots) if (Seen(s)) Add(PlaceOf(s));
        void Add(RectD r) => g.drawRect(r.X, r.Y, r.W, r.H);
    }

    public override object At(double x, double y)
    {
        foreach (var b in buttons) if (Seen(b.Place) && In(Box(b.Place, Button.Size))) return b;
        foreach (var s in slots.Row.Slots) if (Seen(s) && In(PlaceOf(s))) return s;
        return null;
        bool In(RectD r) => x >= r.X && y >= r.Y && x < r.X + r.W && y < r.Y + r.H;
    }

    public override RectD PlaceOf(object hit) => hit switch
    {
        Button b => Box(b.Place, Button.Size),
        NativeSlot s => new RectD(s.X, s.Y, NativeSlot.Size * s.Scale, NativeSlot.Size * s.Scale),
        _ => default,
    };

    protected override RectD TooltipPlaceOf(object hit) =>
        hit is NativeSlot s ? new RectD(s.X, s.Y, TipWidth * s.Scale, TipHeight * s.Scale) : PlaceOf(hit);

    public override AsTooltip TooltipOf(object hit) =>
        !Dragging && hit is NativeSlot s ? controller.SlotTooltip(slots.Row.IndexOf(s)) : null;

    /// <summary>The binding of the slot at a point of the part's own space, null where there is none.</summary>
    internal string BindingAt(double x, double y) => At(x, y) is NativeSlot s ? BindingOf(s) : null;

    internal string BindingOf(NativeSlot s) =>
        MainPlayerInfoController.SlotBag + "." + slots.Row.IndexOf(s).ToString(System.Globalization.CultureInfo.InvariantCulture);

    protected override void HoverChanged(object hit)
    {
        if (pointed is NativeSlot left) left.SetOver(false);
        if (hit is NativeSlot on) on.SetOver(true);
        if (hit != pointed) (held, quiet) = (null, null);
        pointed = hit;
        Light();
    }

    // a button held down shows it only until the mouse leaves it, also when the mouse comes back
    void Light()
    {
        foreach (var b in buttons)
        {
            int before = b.Frame;
            (b.Over, b.Down) = (b == pointed && b != quiet, b == pointed && b == held);
            if (b.Frame != before) Mark(b.Mark);
        }
    }

    void Down()
    {
        pressed = held = pointed;
        if (pressed == null) return;
        (pressX, pressY) = (Host.Player.MouseX, Host.Player.MouseY);
        QuietTip(pressed as NativeSlot);
        Host.Player.External?.Invoke(Host.Id, new object[] { "OnTopMostLayer" });
        Light();
    }

    void Up()
    {
        var was = pressed ?? taken;
        (pressed, held, taken) = (null, null, null);
        QuietTip(pointed as NativeSlot);
        Light();
        clicked = was;
    }

    // what the button came up on after it went down there: the click that follows is that thing's
    object clicked;
    // the slot a drag took away: dropped onto itself it counts as clicked (measured)
    object taken;

    /// <summary>The mouse moved anywhere on the stage.</summary>
    internal void Moved()
    {
        if (pressed is not NativeSlot s || Math.Max(Math.Abs(Host.Player.MouseX - pressX), Math.Abs(Host.Player.MouseY - pressY)) < DragDistance) return;
        if (string.IsNullOrEmpty(s.Look.Icon) || controller.IsFixedOrBound(slots.Row.IndexOf(s)) || DragStart?.Invoke(s) != true) return;
        (pressed, held, taken) = (null, null, s);
        QuietTip(s);
    }

    internal void BeginDrag() => Dragging = true;

    internal void EndDrag() => Dragging = false;

    /// <summary>A slot was told what it holds: under the mouse its tooltip is made anew, also after a click or a drag had taken it
    /// away (measured; not that of a slot without an icon).</summary>
    internal void SlotTold(int index)
    {
        var s = slots.Row.Slots[index];
        if (Dragging || !ReferenceEquals(pointed, s) || string.IsNullOrEmpty(s.Look.Icon)) return;
        HideTip(s);
        TipFollows();
    }

    /// <summary>The bar is hidden or goes: the buttons that are down will come up elsewhere.</summary>
    internal void LetGo()
    {
        pressed = held = taken = clicked = pressedRight = null;
        Light();
    }

    /// <summary>The mouse button came up anywhere on the stage.</summary>
    internal void Released()
    {
        taken = null;
        if (pressed == null) return;
        (pressed, held) = (null, null);
        Light();
    }

    protected override void Clicked(object hit)
    {
        if (hit == clicked) Press(hit);
        clicked = null;
    }

    public override void Press(object hit)
    {
        if (hit is NativeSlot s) Use(s, Left);
        else if (hit is Button { On: true } b)
        {
            if (b == Previous) controller.OnCallback("onPrevPage", Array.Empty<object>());
            else if (b == Next) controller.OnCallback("onNextPage", Array.Empty<object>());
            else
            {
                quiet = b;
                Light();
                Fold(Skills.Folded ^ b == Skills, Common.Folded ^ b == Common);
                controller.OnCallback(b == Skills ? "OnToggleSkillExpansionSlot" : "OnToggleCommonExpansionSlot", new object[] { b.Folded });
            }
        }
    }

    void Use(NativeSlot s, int button) => controller.OnCallback("notifySlotUse", new object[] { BindingOf(s), button });

    void Set(Button b, bool on, bool folded)
    {
        int before = b.Frame;
        (b.On, b.Folded) = (on, folded);
        if (b.Frame != before) Mark(b.Mark);
    }

    // ---- what has to be drawn

    void Mark(Marks what)
    {
        marks |= what;
        Mark();
    }

    public override void MarkAll() => Mark(Marks.All);

    /// <summary>What changed since the last call.</summary>
    public Marks TakeMarks()
    {
        var m = marks;
        marks = 0;
        return m;
    }
}

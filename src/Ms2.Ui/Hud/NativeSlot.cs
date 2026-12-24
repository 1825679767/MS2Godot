using Ms2.Avm2.Flash;

namespace Ms2.Ui.Hud;

/// <summary>What shows a quick slot in the place of the movie's own slot (ours): the calls that slot gets from the controller.</summary>
public interface IQuickSlotView
{
    /// <summary>The slot's object on a stage, for what asks where a slot is and whether it shows; null for a view without a stage.</summary>
    AsDisplayObject Place { get; }
    /// <summary>What the slot holds, as its data's members; the list is the caller's and is used again.</summary>
    void Show(List<(string Name, object Value)> members);
    void SetElement(uint element, string icon, bool gray);
    void ClearElement(string icon, bool gray);
    /// <summary>A cooldown of <paramref name="total"/> seconds with <paramref name="remain"/> left.</summary>
    void StartCooldown(float remain, float total);
    /// <summary>The cooldown is over, and the slot says so.</summary>
    void EndCooldown();
    /// <summary>The icon shrinks and grows back, as for a click.</summary>
    void TweenIcon();
    /// <summary>The icon's size now, 1 at rest.</summary>
    double IconScale { get; }
}

/// <summary>
/// One quick slot without its movie (ours): what it holds, and what of it moves with time. It knows nothing of the bar it is
/// in: its owner says where it stands (<see cref="PlaceAt"/>), so the main bar and the touch buttons use the same one. It
/// draws nothing; a canvas takes the marks.
/// </summary>
public sealed class NativeSlot : IQuickSlotView
{
    /// <summary>The slot's ground, and the icon's place in it.</summary>
    public const double Size = 64, IconInset = 2;
    /// <summary>The icon's size at the end of a click's shrink, and how long the shrink and the way back take each.</summary>
    public const double TweenLeast = 0.8, TweenMs = 100;

    /// <summary>What has to be drawn again. <see cref="Place"/> and <see cref="Icon"/> only move what is drawn.</summary>
    [Flags]
    public enum Marks { None = 0, Look = 1, Key = 2, Place = 4, Icon = 8, Clock = 16, Recharge = 32, Ready = 64, Over = 128, Flash = 256, Element = 512, All = 1023 }

    readonly Action changed;
    double tween = -1;

    /// <param name="changed">Hears of every mark, also while nobody takes them: what is not drawn moves on too.</param>
    public NativeSlot(Action changed) => this.changed = changed;

    public AsDisplayObject Place { get; init; }
    public Marks Marked { get; private set; } = Marks.All;

    // ---- where it stands

    public double X { get; private set; }
    public double Y { get; private set; }
    public double Scale { get; private set; } = 1;
    public bool Shown { get; private set; }
    /// <summary>How much of the slot shows, 0 to 1, while its owner lets it come or go by itself.</summary>
    public double Alpha { get; private set; } = 1;

    /// <summary>The slot's left and top in its owner's own space, and its size there.</summary>
    public void PlaceAt(double x, double y, double scale = 1, bool shown = true, double alpha = 1)
    {
        if (x == X && y == Y && scale == Scale && shown == Shown && alpha == Alpha) return;
        (X, Y, Scale, Shown, Alpha) = (x, y, scale, shown, alpha);
        if (Place is { } p) (p.x, p.y, p.scaleX, p.scaleY, p.visible, p.alpha) = (x, y, scale, scale, shown, alpha);
        Mark(Marks.Place);
    }

    /// <summary>The mouse is over the slot; a pressed button changes nothing more (measured).</summary>
    public bool Over { get; private set; }
    public void SetOver(bool over)
    {
        if (over == Over) return;
        Over = over;
        Mark(Marks.Over);
    }

    /// <summary>The slot is being dragged away.</summary>
    public bool Dragged { get; private set; }
    /// <summary>Measured on the running movie: only the icon is dark while it is dragged, and it shrinks and grows back both as
    /// the drag begins and as it ends.</summary>
    public void SetDragged(bool dragged)
    {
        if (dragged == Dragged) return;
        Dragged = dragged;
        Mark(Marks.Look);
        TweenIcon();
    }

    // ---- what it holds

    public BagSlotLook Look { get; } = new();
    /// <summary>The caption of the slot's key.</summary>
    public string Key { get; private set; } = "";
    /// <summary>The slot cannot be used now: a lock's picture lies over its icon and its count.</summary>
    public bool Gray { get; private set; }
    /// <summary>The uses left of a skill that recharges, -1 for another one.</summary>
    public int Recharge { get; private set; } = -1;
    /// <summary>The element of the skill that takes the slot's place for a while, null without one.</summary>
    public uint? Element { get; private set; }

    public void Show(List<(string Name, object Value)> members)
    {
        // the bag's look reads a count as the text it is there
        for (int i = 0; i < members.Count; i++)
            if (members[i] is ("itemCount", int count)) members[i] = ("itemCount", count > 0 ? CountText(count) : null);
        string was = Look.Icon;
        Look.Read(members);
        Mark(Marks.Look);
        ComeIn(was);
        string key = BagSlotLook.Text(members, "shortcutKey") ?? "";
        if (key != Key) { Key = key; Mark(Marks.Key); }
        SetGray(BagSlotLook.On(members, "grayColor"));
        int recharge = BagSlotLook.Find(members, "rechargeRemainCount", out _) ? BagSlotLook.Int(members, "rechargeRemainCount") : -1;
        SetRecharge(recharge);
        // as the movie: data without a cooldown's length lights a slot that holds something, and one that holds nothing shows no cooldown
        bool holds = !string.IsNullOrEmpty(Look.Icon);
        if (holds && Look.Total <= 0) Light();
        SetClock(holds ? Look.Remain : 0, Look.Total);
    }

    /// <summary>Another icon shrinks and grows as it is put in, also into an empty slot (measured).</summary>
    void ComeIn(string was)
    {
        if (!string.IsNullOrEmpty(Look.Icon) && Look.Icon != was) TweenIcon();
    }

    // the number the slot showed last, also while it shows none: only another one flashes
    int lastUses;

    void SetRecharge(int left)
    {
        if (left >= 0 && left != lastUses) FlashMs = 0;
        if (left >= 0) lastUses = left;
        if (left == Recharge) return;
        Recharge = left;
        Mark(Marks.Recharge | Marks.Flash | Marks.Clock);                       // the disc shows only while no use is left
    }

    int countOf = -1;
    string countText;

    /// <summary>The slot is told its data often while it does not change.</summary>
    string CountText(int count)
    {
        if (count != countOf) (countOf, countText) = (count, count.ToString(System.Globalization.CultureInfo.InvariantCulture));
        return countText;
    }

    void SetGray(bool gray)
    {
        if (gray == Gray) return;
        Gray = gray;
        Mark(Marks.Look);
    }

    public void SetElement(uint element, string icon, bool gray) => ShowIcon(element, icon, gray);
    public void ClearElement(string icon, bool gray) => ShowIcon(null, icon, gray);

    void ShowIcon(uint? element, string icon, bool gray)
    {
        if (element != Element) { Element = element; Mark(Marks.Element); }
        if (icon != Look.Icon)
        {
            string was = Look.Icon;
            Look.Icon = icon;
            Mark(Marks.Look);
            ComeIn(was);
        }
        SetGray(gray);
    }

    // ---- what moves with time

    /// <summary>The seconds left of the cooldown and all of them, 0 without one.</summary>
    public float Remain { get; private set; }
    public float Total { get; private set; }
    /// <summary>The time since the cooldown ended, in milliseconds; below 0 once its light is over.</summary>
    public double ReadyMs { get; private set; } = -1;
    /// <summary>The frames of the light of a cooldown's end, as measured on the running movie: the one it is first seen at, and
    /// the last, which shows nothing any more.</summary>
    public const int ReadyFirst = 2, ReadyLast = 29;
    /// <summary>How long that light is, at the movie's 60 frames a second.</summary>
    public const double ReadyLength = (ReadyLast - ReadyFirst) * 1000 / 60.0;
    /// <summary>The frame of the light now.</summary>
    public int ReadyFrame => Math.Min(ReadyLast, ReadyFirst + (int)(ReadyMs * 60 / 1000 + 1e-6));

    /// <summary>The time since the number of uses changed, in milliseconds; below 0 without a light for it. It goes on while the slot
    /// shows no number.</summary>
    public double FlashMs { get; private set; } = -1;
    /// <summary>The frames of that light: the first one seen, and the last, which is empty again.</summary>
    public const int FlashFirst = 1, FlashLast = 39;
    public int FlashFrame => Math.Min(FlashLast, FlashFirst + (int)(FlashMs * 60 / 1000 + 1e-6));

    public void StartCooldown(float remain, float total)
    {
        if (total <= 0) Light();
        SetClock(remain, total);
    }

    /// <summary>The movie's slot looks at its clock this often: a cooldown it counted to its end by itself is over for it only then.</summary>
    const double ClockMs = 100;
    // the time since the clock ran out by itself, below 0 once nothing waits for the word of its end
    double overMs = -1;

    /// <summary>As the movie: only a cooldown that was running lights the slot, so the word of an end that comes again, or for a slot
    /// without one, shows nothing.</summary>
    public void EndCooldown()
    {
        bool ran = Remain > 0 || overMs >= 0;
        SetClock(0, 0);
        if (ran) Light();
    }

    /// <summary>A light on its way goes on.</summary>
    void Light()
    {
        if (ReadyMs >= 0) return;
        ReadyMs = 0;
        Mark(Marks.Ready);
    }

    void SetClock(float remain, float total)
    {
        overMs = -1;
        if (remain <= 0 || total <= 0) remain = total = 0;
        if (remain == Remain && total == Total) return;
        (Remain, Total) = (remain, total);
        MarkClock();
    }

    /// <summary>The gauge around the number of uses turns with the disc.</summary>
    void MarkClock() => Mark(Recharge < 0 ? Marks.Clock : Marks.Clock | Marks.Recharge);

    /// <summary>The icon shrinks and grows back; one that does so already goes on as it is (measured).</summary>
    public void TweenIcon()
    {
        if (tween >= 0) return;
        tween = 0;
        Mark(Marks.Icon);
    }

    /// <summary>The icon's size now, 1 at rest.</summary>
    public double IconScale => tween < 0 ? 1 : 1 - (1 - TweenLeast) * (1 - Math.Abs(tween / TweenMs - 1));

    /// <summary>Something of the slot moves by itself.</summary>
    public bool Moves => Remain > 0 || overMs >= 0 || ReadyMs >= 0 || FlashMs >= 0 || tween >= 0;

    public void Step(double ms) => Step(ms, ms);

    /// <summary>Lets <paramref name="ms"/> pass, and <paramref name="passed"/> for the cooldown: the clock is drawn again only when its disc or
    /// its text moves a step.</summary>
    public void Step(double ms, double passed)
    {
        if (overMs >= 0 && (overMs += passed) >= ClockMs) overMs = -1;
        if (Remain > 0)
        {
            float before = Remain;
            Remain = Math.Max(0, before - (float)(passed / 1000));
            if (Remain <= 0 || BagWindow.CooldownStep(Remain, Total) != BagWindow.CooldownStep(before, Total)
                || BagWindow.TextStep(Remain) != BagWindow.TextStep(before)) MarkClock();
            if (Remain <= 0) overMs = 0;
        }
        if (ReadyMs >= 0)
        {
            ReadyMs += ms;
            if (ReadyMs >= ReadyLength) ReadyMs = -1;
            Mark(Marks.Ready);
        }
        if (FlashMs >= 0)
        {
            FlashMs += ms;
            if (FlashMs >= (FlashLast - FlashFirst) * 1000 / 60.0) FlashMs = -1;
            Mark(Marks.Flash);
        }
        if (tween >= 0)
        {
            tween += ms;
            if (tween >= 2 * TweenMs) tween = -1;
            Mark(Marks.Icon);
        }
    }

    // ---- marks

    void Mark(Marks what)
    {
        Marked |= what;
        changed?.Invoke();
    }

    public void MarkAll() => Mark(Marks.All);

    /// <summary>What is to be drawn again, once.</summary>
    public Marks TakeMarks() { var m = Marked; Marked = Marks.None; return m; }
}

/// <summary>Quick slots drawn together, each where the owner puts it.</summary>
public sealed class NativeSlotRow : IDrawn
{
    readonly NativeSlot[] slots;
    bool moves;

    /// <param name="places">The slots' objects on the owner's stage; null for an owner without one.</param>
    public NativeSlotRow(int count, Func<int, AsDisplayObject> places = null)
    {
        slots = new NativeSlot[count];
        for (int i = 0; i < count; i++) slots[i] = new NativeSlot(Wake) { Place = places?.Invoke(i) };
    }

    public IReadOnlyList<NativeSlot> Slots => slots;

    public int IndexOf(NativeSlot slot) => Array.IndexOf(slots, slot);

    /// <summary>The slots as the controller tells them what they hold.</summary>
    public IQuickSlotView[] Views => slots;

    public Action Changed { get; set; }
    public bool Dirty { get; private set; } = true;

    void Wake()
    {
        moves = true;
        if (Dirty) return;
        Dirty = true;
        Changed?.Invoke();
    }

    public void MarkAll() { foreach (var s in slots) s.MarkAll(); }

    /// <summary>The canvas has taken every slot's marks.</summary>
    public void Drawn() => Dirty = false;

    public void Step(double ms) => Step(ms, ms);

    /// <summary>Lets <paramref name="ms"/> pass, <paramref name="passed"/> for the cooldowns, for the slots something moves in; nothing is looked at while none does.</summary>
    public void Step(double ms, double passed)
    {
        if (!moves) return;
        bool more = false;
        foreach (var s in slots)
            if (s.Moves) { s.Step(ms, passed); more |= s.Moves; }
        moves = more;                                                           // a slot's own marks wake the row, this settles it
    }
}

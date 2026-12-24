using System.Globalization;
using Ms2.Ui.Phone;
using Ms2.Ui.Touch;

namespace Ms2.Ui.Hud;

/// <summary>A round button of the touch controls as the skill window draws it: its box, and what is on it.</summary>
/// <param name="Quick">The quick slot it is on the shown page, -1 for a button that takes no skill.</param>
/// <param name="Empty">A slot with nothing in it.</param>
public readonly record struct PhoneDisc(PhoneRect Box, int Quick, bool Empty);

// The quick slots, where the touch controls have them: the same buttons in the same places, so that the thumb knows them again.
public sealed partial class PhoneSkillWindow
{
    readonly TouchLayout touch;
    readonly List<(int Place, PhoneRect Box)> places = new();
    readonly List<(TouchButton Button, PhoneRect Box)> others = new();
    readonly List<PhoneDisc> discs = new();
    /// <summary>What the canvas draws under the slots' icons.</summary>
    public IReadOnlyList<PhoneDisc> Discs => discs;
    /// <summary>The slots have the sizes and the arrangement that they have in play. On a screen without that room they are smaller.</summary>
    public bool AsInPlay { get; private set; }
    /// <summary>How far all of them stand from their places in play, as little as the area's edge asks for.</summary>
    public (int X, int Y) Shift { get; private set; }

    const string SlotPart = "place ";

    static TouchButton[] Beside => [TouchButton.Attack, TouchButton.Jump];

    double TouchScale => touch.Width > 0 ? M.Screen.Width / (double)touch.Width : 1;

    PhoneRect BoxOf(TouchButton b)
    {
        double k = TouchScale;
        int r = (int)Math.Round(touch.Radius(b) * k), x = (int)Math.Round(touch.X(b) * k), y = (int)Math.Round(touch.Y(b) * k);
        return new PhoneRect(x - r, y - r, 2 * r, 2 * r);
    }

    /// <summary>The width the slots need to stand where they do in play.</summary>
    int SlotsWidth()
    {
        int left = int.MaxValue, right = 0;
        for (int i = 0; i < touch.PagePlaces; i++)
        {
            var b = BoxOf((TouchButton)i);
            (left, right) = (Math.Min(left, b.X), Math.Max(right, b.Right));
        }
        int need = touch.Mirrored ? right + M.Gap - Inside.X : Inside.Right - left + M.Gap;
        return Math.Max(Math.Max(need, right - left + 2 * M.Gap), M.S(760));
    }

    int HintSize => M.S(36);
    int HintY => ContentTop + M.Button + M.Gap + PhoneKit.LinePitch(HintSize);

    void PlaceSlots()
    {
        places.Clear();
        others.Clear();
        int g = M.Gap, x0 = int.MaxValue, y0 = int.MaxValue, x1 = 0, y1 = 0;
        for (int i = 0; i < touch.PagePlaces; i++)
        {
            var b = BoxOf((TouchButton)i);
            places.Add((i, b));
            (x0, y0, x1, y1) = (Math.Min(x0, b.X), Math.Min(y0, b.Y), Math.Max(x1, b.Right), Math.Max(y1, b.Bottom));
        }
        int top = HintY + PhoneKit.LinePitch(HintSize) + g;
        var room = new PhoneRect(arc.Box.X + g, top, arc.Box.W - 2 * g, arc.Box.Bottom - g - top);
        var all = new PhoneRect(x0, y0, x1 - x0, y1 - y0);
        AsInPlay = all.W <= room.W && all.H <= room.H;
        Shift = default;
        if (AsInPlay)
        {
            int dx = Math.Clamp(all.X, room.X, room.Right - all.W) - all.X, dy = Math.Clamp(all.Y, room.Y, room.Bottom - all.H) - all.Y;
            Shift = (dx, dy);
            for (int i = 0; i < places.Count; i++) places[i] = (places[i].Place, places[i].Box.Moved(dx, dy));
            foreach (var b in Beside)
                if (touch.Radius(b) > 0 && BoxOf(b).Moved(dx, dy) is var box && room.Has(box)) others.Add((b, box));
            return;
        }
        // closer together, never smaller than a finger hits
        double f = Math.Min(1, Math.Min(room.W / (double)all.W, room.H / (double)all.H));
        int px = room.X + (int)((room.W - all.W * f) / 2), py = room.Bottom - (int)Math.Ceiling(all.H * f);
        for (int i = 0; i < places.Count; i++)
        {
            var b = places[i].Box;
            int d = Math.Max(M.Tap, (int)(b.W * f));
            double cx = px + (b.X + b.W / 2.0 - x0) * f, cy = py + (b.Y + b.H / 2.0 - y0) * f;
            int x = Math.Clamp((int)Math.Round(cx - d / 2.0), room.X, room.Right - d), y = Math.Clamp((int)Math.Round(cy - d / 2.0), room.Y, room.Bottom - d);
            places[i] = (places[i].Place, new PhoneRect(x, y, d, d));
        }
    }

    /// <summary>The quick slot that holds a skill, -1 for none.</summary>
    public int SlotOf(uint skill)
    {
        if (skill == 0) return -1;
        for (int i = 0; i < TouchLayout.Slots; i++) if (QuickId(i) == skill) return i;
        return -1;
    }

    void BuildSlots()
    {
        var c = ContentOf(arc);
        discs.Clear();
        var tabs = new PhoneKit.Cell[touch.PageCount];
        for (int i = 0; i < tabs.Length; i++) { int page = i; tabs[i] = new("page " + (i + 1), T(OwnKey + "page", i + 1), () => TurnTo(page)); }
        Kit.TabRow(arc.Parts, "pages", new PhoneRect(c.X, c.Y, c.W, M.Button), tabs, Page, M.Big);
        foreach (var p in arc.Parts) p.Keeps = true;
        if (IsPlacing) arc.Parts.Add(Kit.Text("hint", Own(moving >= 0 ? "swap" : "tap_place"), HintSize, PhoneKit.Yellow, c.X + c.W / 2,
            places.Min(p => p.Box.Y) - M.Gap - PhoneKit.LinePitch(HintSize) / 2, PhoneAlign.Middle, c.W - 2 * M.Gap));
        int holds = ChosenSlot >= 0 ? -1 : SlotOf(Chosen), lowest = 0;
        foreach (var (place, box) in places)
        {
            int slot = touch.SlotOf(place, Page);
            if (slot < 0) continue;
            long id = QuickId(slot);
            var p = new PhonePart
            {
                Name = SlotPart + (place + 1).ToString(CultureInfo.InvariantCulture), Kind = PhoneKind.Field, Box = box, Round = true, Clicks = true,
                Key = slot.ToString(CultureInfo.InvariantCulture), Tap = () => ChooseSlot(slot), Slot = slot, Chosen = slot == ChosenSlot, Marked = slot == holds,
            };
            if (id != 0 && QuickIcon(slot) is { Length: > 0 } icon) p.Icons.Add(new PhoneIcon(icon, Inner(box)));
            discs.Add(new PhoneDisc(box, slot, id == 0));
            arc.Parts.Add(p);
            lowest = Math.Max(lowest, box.Bottom);
        }
        foreach (var (b, box) in others)
        {
            discs.Add(new PhoneDisc(box, -1, false));
            lowest = Math.Max(lowest, box.Bottom);
            if (ButtonWord(b) is not { Length: > 0 } word) continue;
            var p = new PhonePart { Name = "button " + b, Kind = PhoneKind.Picture, Box = box };
            // the word lies inside the circle: a square of 0.86 of its width does, at the height of two lines
            int wide = (int)(box.W * 0.86);
            arc.Parts.Add(Kit.Face(p, word, M.Small, PhoneKit.OffInk, within: new PhoneRect(box.X + (box.W - wide) / 2 - M.TextMargin, box.Y, wide + 2 * M.TextMargin, box.H)));
        }
        int note = arc.Box.Bottom - M.Gap - M.S(20);
        if (AsInPlay && lowest + M.Gap <= note - M.S(20))
            arc.Parts.Add(Kit.Text("in place", Own("same_places"), M.Small, PhoneKit.Quiet, c.X + c.W / 2, note, PhoneAlign.Middle, c.W - 2 * M.Gap));
    }

    /// <summary>The icon's share of its disc: its corners stay inside the circle.</summary>
    static PhoneRect Inner(PhoneRect disc)
    {
        int side = (int)Math.Round(disc.W * 0.56 / 2) * 2 + disc.W % 2, by = (disc.W - side) / 2;
        return new PhoneRect(disc.X + by, disc.Y + by, side, side);
    }

    void TurnTo(int page)
    {
        if (page == Page) return;
        Page = page;
        if (!IsPlacing && ChosenSlot >= 0) { ChosenSlot = -1; Mark(detail); }
        Mark(arc);
    }

    /// <summary>A tap on a slot shows what is in it; it is changed only by the buttons under the details.</summary>
    void ChooseSlot(int slot)
    {
        long id = QuickId(slot);
        if (id == 0)
        {
            // nothing to show: the chosen skill stays, and the button says how one gets here
            if (ChosenSlot >= 0) { ChosenSlot = -1; Mark(detail); Mark(arc); }
            Say(Own("empty_place"));
            return;
        }
        ChosenSlot = slot;
        Take(id > 0 ? (uint)id : 0, true);
    }

    // ---- put, move, take out

    /// <summary>The slot whose content waits for another place, -1 while a skill comes from the tree.</summary>
    int moving = -1;
    /// <summary>What was in it as the wait began.</summary>
    long movingId;

    IReadOnlyList<PhoneKit.Cell> Feet(bool item, int index)
    {
        int from = ChosenSlot >= 0 ? ChosenSlot : SlotOf(Chosen);
        string why = Waits;
        if (why != null) { }
        else if (from >= 0) { if (!QuickFree(from)) why = Own("fixed_place"); }
        else if (index >= 0 && Skills.Skill(index) is { Passive: true }) why = Own("passive");
        else if (index < 0 || !Skills.Skill(index).Learn) why = Own("learn_first");
        else if (!InBook(Chosen)) why = Own("save_first");
        else if (PutQuick == null) why = Own("not_now");
        var cells = new List<PhoneKit.Cell> { new("put", Own(from >= 0 ? "move" : "put"), StartPut, why, Look: PhoneLook.Yellow, Key: PutKey(from)) };
        if (ChosenSlot >= 0)
        {
            int slot = ChosenSlot;
            cells.Add(new("take out", Own("take_out"), () => TakeOut(slot), Waits ?? (QuickFree(slot) ? null : Own("fixed_place")), Key: PutKey(slot)));
        }
        return cells;
    }

    string PutKey(int from) => FormattableString.Invariant($"{Chosen}/{from}");

    void StartPut()
    {
        int from = ChosenSlot >= 0 ? ChosenSlot : SlotOf(Chosen);
        uint skill = Chosen;
        (moving, movingId) = (from, from >= 0 ? QuickId(from) : 0);
        StartPlacing(null, (area, p) => area == arc && p.Round && p.Slot >= 0 && p.Slot != from && QuickFree(p.Slot), (_, p) =>
        {
            int to = p.Slot;
            if (MovingGone) return;
            if (from >= 0) MoveQuick?.Invoke(from, to);
            else PutQuick?.Invoke(skill, to);
            if (ChosenSlot >= 0) ChosenSlot = to;
            Mark(arc);
            Mark(detail);
        });
    }

    /// <summary>The slot whose content was to be moved holds something else now: the server or another window changed it.</summary>
    bool MovingGone => moving >= 0 && QuickId(moving) != movingId;

    void TakeOut(int slot)
    {
        ChosenSlot = -1;
        ClearQuick?.Invoke(slot);
        if (Skills.IndexOf(Chosen) < 0) Take(Skills.SkillCount > 0 ? First() : 0, true);
        Mark(arc);
        Mark(detail);
    }

    /// <summary>Why a button is off while a slot is waited for: a tap on it only ends the wait.</summary>
    string Waits => IsPlacing ? Own("tap_place") : null;

    protected override void PlacingChanged()
    {
        Mark(arc);
        Mark(tree);
        Mark(detail);
        Mark(Bar);
    }

    // ---- the slots change without the window

    readonly long[] seen = new long[TouchLayout.Slots];

    /// <summary>Compares the quick slots with what is shown, every frame: the server's answer, or another window's change.</summary>
    public void Watch()
    {
        bool changed = false;
        for (int i = 0; i < seen.Length; i++)
        {
            long id = QuickId(i);
            if (id == seen[i]) continue;
            seen[i] = id;
            changed = true;
        }
        if (!changed) return;
        if (IsPlacing && MovingGone) StopPlacing();
        if (ChosenSlot >= 0)
        {
            long id = QuickId(ChosenSlot);
            if (id == 0) ChosenSlot = -1;
            Chosen = id > 0 ? (uint)id : id < 0 ? 0 : Skills.IndexOf(Chosen) >= 0 ? Chosen : 0;
        }
        Mark(arc);
        Mark(detail);
        Mark(tree);
    }
}

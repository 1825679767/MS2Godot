using System;

namespace Ms2.Ui.Touch;

/// <summary>What the table of places names: first the things a place is measured from, then the HUD parts it moves, in the order
/// they are placed (a part keeps clear of the ones before it).</summary>
public enum TouchHudPart : sbyte
{
    /// <summary>The part's own place without the touch controls.</summary>
    Home,
    /// <summary>That place, pushed out of the safe area's insets: at home where there are none.</summary>
    Safe,
    /// <summary>The window without the safe area's insets.</summary>
    Screen,
    /// <summary>The stick at rest.</summary>
    Stick,
    /// <summary>The box round all buttons.</summary>
    Buttons,
    BigButton, Slot2,
    BossBar, StatBar,
    /// <summary>The menu's bottom row of icons.</summary>
    MenuRow,
    Party, Minimap,
    /// <summary>The level-up package's icon, at the minimap's side: goes where that goes.</summary>
    Navigator,
    /// <summary>The two strips of icons beside the health globe.</summary>
    Buffs, Debuffs,
    Chat, Quests, GroupChat, Notice, MenuIcons, Portrait, CastBar,
    /// <summary>The kill combo: comes and goes in a fight, so it is last and moves nothing else.</summary>
    KillCount,
}

/// <summary>The class of screen a place is for: a phone's short side is under <see cref="TouchHudPlaces.PhoneShortMm"/>.</summary>
public enum TouchScreen : byte { Any, Phone, Tablet }

/// <summary>What the left-handed layout does with a place: nothing, mirrors it with the stick and the buttons, or has none.</summary>
public enum TouchSide : byte { Fixed, Follows, RightHanded }

/// <summary>One axis of a place: the point <paramref name="At"/> along the anchor (0 left or top, 1 right or bottom), which the point
/// <paramref name="Own"/> along the part comes to, <paramref name="Offset"/> stage units further.</summary>
public readonly record struct TouchAnchor(TouchHudPart Part, float At, float Own, float Offset);

/// <summary>One place of a HUD part, as data.</summary>
public readonly record struct TouchHudPlace(TouchHudPart Part, TouchScreen Screen, TouchSide Side, TouchAnchor X, TouchAnchor Y);

/// <summary>
/// Port extension, not in the client: where the HUD's parts go while the touch controls show, so that none lies under a thumb.
/// The places are one table (<see cref="Default"/>); a part takes the first one that is in the safe area and clear of the buttons,
/// the stick at rest and the parts placed before it, and stays at home when there is none. It then keeps that place while it can,
/// also when what it stands beside goes away or a better one comes free: a part does not jump while the player reads it
/// (<see cref="Forget"/>). <see cref="Resolve"/> works in window pixels and knows no movie: whoever draws the parts gives their
/// boxes and moves them.
/// </summary>
public sealed class TouchHudPlaces
{
    public const int Parts = (int)TouchHudPart.KillCount + 1;
    public const TouchHudPart FirstPlaced = TouchHudPart.Party;
    /// <summary>A screen with a shorter side than this, in millimetres, is a phone's.</summary>
    public const float PhoneShortMm = 100f;
    /// <summary>The room between two parts, and between a part and a button, in stage units.</summary>
    public const float Gap = 3f;

    static TouchAnchor A(TouchHudPart part, float at, float own, float offset = 0f) => new(part, at, own, offset);
    static readonly TouchAnchor Stay = A(TouchHudPart.Home, 0f, 0f), Safe = A(TouchHudPart.Safe, 0f, 0f);

    /// <summary>The standard table.</summary>
    public static readonly TouchHudPlace[] Default =
    {
        // the party and the minimap: at home, but not under a camera or a round corner; a party the player left where a thumb is now
        // goes to the client's own place
        new(TouchHudPart.Party, TouchScreen.Any, TouchSide.Fixed, Safe, Safe),
        new(TouchHudPart.Party, TouchScreen.Any, TouchSide.Fixed, A(TouchHudPart.Screen, 0f, 0f, 3f), A(TouchHudPart.Screen, 0f, 0f, 69f)),
        new(TouchHudPart.Minimap, TouchScreen.Any, TouchSide.Fixed, Safe, Safe),

        // the buffs and debuffs: the strip on the buttons' side has them over it, so it goes above the other one
        new(TouchHudPart.Buffs, TouchScreen.Any, TouchSide.Fixed, Stay, Stay),
        new(TouchHudPart.Buffs, TouchScreen.Any, TouchSide.Fixed, A(TouchHudPart.Debuffs, 0f, 0f), A(TouchHudPart.Debuffs, 0f, 1f, -4f)),
        new(TouchHudPart.Debuffs, TouchScreen.Any, TouchSide.Fixed, Stay, Stay),
        new(TouchHudPart.Debuffs, TouchScreen.Any, TouchSide.Fixed, A(TouchHudPart.Buffs, 0f, 0f), A(TouchHudPart.Buffs, 0f, 1f, -4f)),

        // the chat: just above the stick, its edge on the party's; beside a party too tall for that (a raid's)
        new(TouchHudPart.Chat, TouchScreen.Any, TouchSide.Follows, A(TouchHudPart.Screen, 0f, 0f, 3f), A(TouchHudPart.Stick, 0f, 1f, -4f)),
        new(TouchHudPart.Chat, TouchScreen.Any, TouchSide.RightHanded, A(TouchHudPart.Party, 1f, 0f, 4f), A(TouchHudPart.Stick, 0f, 1f, -4f)),

        // the quest tracker: a phone has no room beside the buttons, so it goes to the top, beside the party or in its place; with a
        // mission panel too high for that (a large interface on a flat screen), beside the chat
        new(TouchHudPart.Quests, TouchScreen.Tablet, TouchSide.Fixed, Safe, Safe),
        new(TouchHudPart.Quests, TouchScreen.Any, TouchSide.Fixed, A(TouchHudPart.Party, 1f, 0f, 3f), A(TouchHudPart.Party, 0f, 0f)),
        new(TouchHudPart.Quests, TouchScreen.Any, TouchSide.Fixed, A(TouchHudPart.Party, 1f, 0f, 3f), A(TouchHudPart.Screen, 0f, 0f, 48f)),
        new(TouchHudPart.Quests, TouchScreen.Any, TouchSide.Fixed, A(TouchHudPart.Screen, 0f, 0f, 3f), A(TouchHudPart.Screen, 0f, 0f, 48f)),
        new(TouchHudPart.Quests, TouchScreen.Any, TouchSide.Follows, A(TouchHudPart.Chat, 1f, 0f, 4f), A(TouchHudPart.Screen, 0f, 0f, 145f)),

        // the group chat's tab: at the chat's side, or beside the minimap or the tracker
        new(TouchHudPart.GroupChat, TouchScreen.Any, TouchSide.Follows, A(TouchHudPart.Chat, 1f, 0f, 4f), A(TouchHudPart.Chat, 1f, 1f)),
        new(TouchHudPart.GroupChat, TouchScreen.Any, TouchSide.Follows, A(TouchHudPart.Chat, 1f, 0f, 4f), A(TouchHudPart.Chat, 1f, 0f, 4f)),
        new(TouchHudPart.GroupChat, TouchScreen.Any, TouchSide.Fixed, A(TouchHudPart.Minimap, 0f, 1f, -4f), A(TouchHudPart.Minimap, 1f, 1f)),
        new(TouchHudPart.GroupChat, TouchScreen.Any, TouchSide.Follows, A(TouchHudPart.Quests, 1f, 0f, 4f), A(TouchHudPart.Quests, 0f, 0f)),

        // the notices' handle slides its list out of the left edge: only its height may change
        new(TouchHudPart.Notice, TouchScreen.Any, TouchSide.Fixed, Stay, Stay),
        new(TouchHudPart.Notice, TouchScreen.Any, TouchSide.Fixed, Stay, A(TouchHudPart.Party, 1f, 0f, 4f)),
        new(TouchHudPart.Notice, TouchScreen.Any, TouchSide.Fixed, Stay, A(TouchHudPart.Stick, .5f, .5f)),
        new(TouchHudPart.Notice, TouchScreen.Any, TouchSide.Fixed, Stay, A(TouchHudPart.Chat, 1f, 0f, 4f)),
        new(TouchHudPart.Notice, TouchScreen.Any, TouchSide.Fixed, Stay, A(TouchHudPart.Screen, 0f, 0f, 48f)),

        // the menu's icons above its bottom row (Rank Up and the like): the free corner under the minimap
        new(TouchHudPart.MenuIcons, TouchScreen.Tablet, TouchSide.RightHanded, A(TouchHudPart.Screen, 1f, 1f), A(TouchHudPart.Quests, 1f, 0f, 4f)),
        new(TouchHudPart.MenuIcons, TouchScreen.Any, TouchSide.RightHanded, A(TouchHudPart.Screen, 1f, 1f), A(TouchHudPart.Minimap, 1f, 0f, 4f)),

        // the portrait: beside the large button, down at the experience bar, where the ring leaves room; else at the top, beside
        // what is left of the minimap
        new(TouchHudPart.Portrait, TouchScreen.Any, TouchSide.Fixed, Stay, Stay),
        new(TouchHudPart.Portrait, TouchScreen.Any, TouchSide.Fixed, Stay, A(TouchHudPart.Screen, 1f, 1f, -31f)),
        new(TouchHudPart.Portrait, TouchScreen.Any, TouchSide.RightHanded, A(TouchHudPart.BigButton, 0f, 1f, -4f), A(TouchHudPart.Screen, 1f, 1f, -31f)),
        new(TouchHudPart.Portrait, TouchScreen.Any, TouchSide.RightHanded, A(TouchHudPart.Slot2, 0f, 1f, -4f), Stay),
        new(TouchHudPart.Portrait, TouchScreen.Any, TouchSide.RightHanded, A(TouchHudPart.Buttons, 0f, 1f, -4f), A(TouchHudPart.Screen, 1f, 1f, -31f)),
        new(TouchHudPart.Portrait, TouchScreen.Any, TouchSide.Fixed, A(TouchHudPart.Navigator, 0f, 1f, -4f), A(TouchHudPart.Screen, 0f, 0f, 3f)),
        new(TouchHudPart.Portrait, TouchScreen.Any, TouchSide.Fixed, A(TouchHudPart.Minimap, 0f, 1f, -4f), A(TouchHudPart.Screen, 0f, 0f, 3f)),

        new(TouchHudPart.CastBar, TouchScreen.Any, TouchSide.Fixed, Stay, Stay),
        new(TouchHudPart.CastBar, TouchScreen.Any, TouchSide.Fixed, Stay, A(TouchHudPart.Debuffs, 0f, 1f, -4f)),
        new(TouchHudPart.CastBar, TouchScreen.Any, TouchSide.Fixed, Stay, A(TouchHudPart.Buffs, 0f, 1f, -4f)),
        new(TouchHudPart.CastBar, TouchScreen.Any, TouchSide.Follows, A(TouchHudPart.Buttons, 0f, 1f, -4f), Stay),
        new(TouchHudPart.CastBar, TouchScreen.Any, TouchSide.Follows, A(TouchHudPart.Buttons, 0f, 1f, -4f), A(TouchHudPart.Debuffs, 0f, 1f, -4f)),
        new(TouchHudPart.CastBar, TouchScreen.Any, TouchSide.Follows, A(TouchHudPart.Buttons, 0f, 1f, -4f), A(TouchHudPart.Buffs, 0f, 1f, -4f)),

        // the kill combo: over the player's head, under the boss bar's place
        new(TouchHudPart.KillCount, TouchScreen.Any, TouchSide.Fixed, Stay, Stay),
        new(TouchHudPart.KillCount, TouchScreen.Any, TouchSide.Fixed, A(TouchHudPart.Screen, .5f, .5f), A(TouchHudPart.Screen, 0f, 0f, 145f)),
        new(TouchHudPart.KillCount, TouchScreen.Any, TouchSide.Follows, A(TouchHudPart.Buttons, 0f, 1f, -4f), A(TouchHudPart.Screen, 0f, 0f, 145f)),
        new(TouchHudPart.KillCount, TouchScreen.Any, TouchSide.Follows, A(TouchHudPart.Quests, 1f, 0f, 4f), A(TouchHudPart.Screen, 0f, 0f, 145f)),
        new(TouchHudPart.KillCount, TouchScreen.Any, TouchSide.Follows, A(TouchHudPart.Quests, 1f, 0f, 4f), A(TouchHudPart.Screen, 0f, 0f, 245f)),
    };

    struct Box
    {
        public float X, Y, W, H;
        public bool Shown;
        public readonly float Right => X + W;
        public readonly float Bottom => Y + H;
    }

    struct Placed
    {
        public Box Home;
        public float MinH, Room;
        public bool Moved;
    }

    /// <summary>The row a part took last, counted from 1, its box then, and whether it had to go without the gap.</summary>
    struct Kept
    {
        public int Row;
        public float X, Y, W, H;
        public bool Close;
    }

    readonly Box[] box = new Box[Parts];
    readonly Placed[] placed = new Placed[Parts];
    readonly Kept[] kept = new Kept[Parts];
    float hungX, hungY;   // how far the minimap was moved when it showed last
    TouchLayout layout;
    int resolved = -1;
    float unit = 1f;

    /// <summary>The next <see cref="Resolve"/> gives every part the first place that is free, whatever it had. Another layout or
    /// scale of the interface does that by itself.</summary>
    public void Forget()
    {
        Array.Clear(kept);
        (hungX, hungY) = (0f, 0f);
    }

    /// <summary>Takes every part out, for a new round of <see cref="Set"/>.</summary>
    public void Clear()
    {
        Array.Clear(box);
        Array.Clear(placed);
    }

    /// <summary>A part that shows: its box at home. With <paramref name="minH"/> the part may be cut down to that height
    /// (<see cref="Room"/>).</summary>
    public void Set(TouchHudPart part, float x, float y, float w, float h, float minH = 0f)
    {
        if (w <= 0f || h <= 0f) return;
        var b = new Box { X = x, Y = y, W = w, H = h, Shown = true };
        box[(int)part] = b;
        placed[(int)part] = new Placed { Home = b, MinH = minH };
    }

    /// <summary>The part is not at home.</summary>
    public bool Moved(TouchHudPart part) => placed[(int)part].Moved;
    public float X(TouchHudPart part) => box[(int)part].X;
    public float Y(TouchHudPart part) => box[(int)part].Y;
    public float Width(TouchHudPart part) => box[(int)part].W;
    public float Height(TouchHudPart part) => box[(int)part].H;
    /// <summary>The free height from the part's top down to the next thing below it, for a part that may be cut down; 0 with no
    /// place found.</summary>
    public float Room(TouchHudPart part) => placed[(int)part].Room;

    /// <summary>Whether a window laid out by <paramref name="layout"/> is a phone's.</summary>
    public static bool IsPhone(TouchLayout layout) => MathF.Min(layout.Width, layout.Height) / layout.PxPerMm < PhoneShortMm;

    /// <summary>Places every part that was <see cref="Set"/>.</summary>
    /// <param name="unit">Window pixels per stage unit.</param>
    public void Resolve(TouchLayout layout, float unit)
    {
        if (layout != this.layout || layout.Resolved != resolved || unit != this.unit) Forget();
        (this.layout, resolved, this.unit) = (layout, layout.Resolved, unit);
        bool phone = IsPhone(layout);
        Anchors();
        for (var i = FirstPlaced; (int)i < Parts; i++) box[(int)i].Shown = false;   // nothing keeps clear of a part that has no place yet
        for (var part = FirstPlaced; (int)part < Parts; part++)
        {
            ref var p = ref placed[(int)part];
            ref var b = ref box[(int)part];
            if (p.Home.W <= 0f) continue;
            (b, p.Moved, p.Room) = (p.Home, false, 0f);
            b.Shown = false;   // not in its own way
            int had = kept[(int)part].Row - 1;
            bool close = kept[(int)part].Close;
            if (had < 0 || !(Take(part, had, true, close) || Take(part, had, false, close)))
            {
                kept[(int)part].Row = 0;
                if (!TakeFirst(part, phone, false)) TakeFirst(part, phone, true);   // side by side is better than under a thumb
            }
            b.Shown = true;
            if (part == TouchHudPart.Navigator) WithMinimap(ref p, ref b);
        }
    }

    bool TakeFirst(TouchHudPart part, bool phone, bool close)
    {
        for (int i = 0; i < Default.Length; i++)
        {
            ref readonly var row = ref Default[i];
            if (row.Part != part || (row.Screen == TouchScreen.Phone && !phone) || (row.Screen == TouchScreen.Tablet && phone)) continue;
            if (row.Side == TouchSide.RightHanded && layout.Mirrored) continue;
            if (Take(part, i, false, close)) return true;
        }
        return false;
    }

    /// <summary>The part goes to a row's place if that is free; with <paramref name="stay"/> to where it was when it took the row,
    /// wherever that row's anchors are now; with <paramref name="close"/> it may touch another part.</summary>
    bool Take(TouchHudPart part, int index, bool stay, bool close)
    {
        ref readonly var row = ref Default[index];
        ref var p = ref placed[(int)part];
        ref var was = ref kept[(int)part];
        bool mirror = row.Side == TouchSide.Follows && layout.Mirrored;
        float need = p.MinH > 0f ? p.MinH : p.Home.H, ownX = mirror ? 1f - row.X.Own : row.X.Own;
        if (!Along(row.X, mirror, p.Home, p.Home.W, true, out float x) && !stay) return false;
        if (!Along(row.Y, false, p.Home, need, false, out float y) && !stay) return false;
        bool ownPlaceX = AtHome(row.X), ownPlaceY = AtHome(row.Y);
        if (stay && !ownPlaceX) x = was.X + ownX * (was.W - p.Home.W);     // the same size: the same place to the bit
        if (stay && !ownPlaceY) y = was.Y + row.Y.Own * (was.H - need);
        var at = new Box { X = x, Y = y, W = p.Home.W, H = need };
        if (!Inside(at, row) || !Free(at, close || (ownPlaceX && ownPlaceY) ? 0f : Gap * unit - .05f, close)) return false;
        was = new Kept { Row = index + 1, X = x, Y = y, W = at.W, H = need, Close = close };
        if (p.MinH > 0f)
        {
            p.Room = RoomBelow(at);
            at.H = MathF.Min(p.Home.H, p.Room);
        }
        p.Moved = at.X != p.Home.X || at.Y != p.Home.Y;
        box[(int)part] = at;
        return true;
    }

    /// <summary>The part at the minimap's side is moved as far as that is, or was when it showed last.</summary>
    void WithMinimap(ref Placed p, ref Box b)
    {
        ref readonly var map = ref placed[(int)TouchHudPart.Minimap];
        ref readonly var at = ref box[(int)TouchHudPart.Minimap];
        if (map.Home.W > 0f) (hungX, hungY) = (at.X - map.Home.X, at.Y - map.Home.Y);
        b.X += hungX;
        b.Y += hungY;
        p.Moved = hungX != 0f || hungY != 0f;
    }

    static bool AtHome(in TouchAnchor a) => a.Part is TouchHudPart.Home or TouchHudPart.Safe;

    /// <summary>The boxes that come from the layout itself.</summary>
    void Anchors()
    {
        var (l, t, r, b) = (layout.InsetLeft, layout.InsetTop, layout.InsetRight, layout.InsetBottom);
        box[(int)TouchHudPart.Screen] = new Box { X = l, Y = t, W = layout.Width - l - r, H = layout.Height - t - b, Shown = true };
        float s = layout.StickRadius;
        box[(int)TouchHudPart.Stick] = new Box { X = layout.Width - layout.PivotPxX - s, Y = layout.PivotPxY - s, W = 2f * s, H = 2f * s, Shown = true };
        box[(int)TouchHudPart.BigButton] = Round(TouchButton.Slot1);
        box[(int)TouchHudPart.Slot2] = Round(TouchButton.Slot2);
        float x0 = float.MaxValue, y0 = float.MaxValue, x1 = 0f, y1 = 0f;
        for (var i = TouchButton.Slot1; i < TouchButton.Cancel; i++)
        {
            var c = Round(i);
            (x0, y0) = (MathF.Min(x0, c.X), MathF.Min(y0, c.Y));
            (x1, y1) = (MathF.Max(x1, c.Right), MathF.Max(y1, c.Bottom));
        }
        box[(int)TouchHudPart.Buttons] = new Box { X = x0, Y = y0, W = x1 - x0, H = y1 - y0, Shown = true };
    }

    Box Round(TouchButton b)
    {
        float r = layout.Radius(b);
        return new Box { X = layout.X(b) - r, Y = layout.Y(b) - r, W = 2f * r, H = 2f * r, Shown = true };
    }

    /// <summary>One axis of a row; false while its anchor does not show. A part that has no place yet counts at home.</summary>
    bool Along(in TouchAnchor a, bool mirror, in Box home, float own, bool wide, out float at)
    {
        if (a.Part == TouchHudPart.Safe)
        {
            at = wide ? OutOfInsets(home.X, home.W, layout.InsetLeft, layout.InsetRight, layout.Width)
                : OutOfInsets(home.Y, home.H, layout.InsetTop, layout.InsetBottom, layout.Height);
            return true;
        }
        ref readonly var b = ref a.Part == TouchHudPart.Home ? ref home : ref box[(int)a.Part];
        var (point, self, offset) = mirror ? (1f - a.At, 1f - a.Own, -a.Offset) : (a.At, a.Own, a.Offset);
        at = (wide ? b.X + b.W * point : b.Y + b.H * point) - own * self + offset * unit;
        return b.W > 0f;
    }

    /// <summary>What reaches into an inset goes out of it, as far from the safe area's edge as it was from the window's but no
    /// further than the gap of the parts beside it.</summary>
    float OutOfInsets(float at, float size, float before, float after, float length)
    {
        float gap = Gap * unit;
        if (after > 0f) at = MathF.Min(at, length - after - MathF.Min(length - at - size, gap) - size);
        return before > 0f ? MathF.Max(at, before + MathF.Min(at, gap)) : at;
    }

    /// <summary>In the safe area, on the axes the row moves the part along: a part's home is where the client puts it.</summary>
    bool Inside(in Box at, in TouchHudPlace row)
    {
        ref readonly var s = ref box[(int)TouchHudPart.Screen];
        const float slack = .5f;
        return (AtHome(row.X) || (at.X >= s.X - slack && at.Right <= s.Right + slack))
            && (AtHome(row.Y) || (at.Y >= s.Y - slack && at.Bottom <= s.Bottom + slack));
    }

    /// <summary>Clear of the buttons, by <paramref name="between"/> of the stick and the other parts, and by the gap of a part that was
    /// moved: what the client itself puts side by side needs none, nor does a part that is taken <paramref name="close"/>.</summary>
    bool Free(in Box at, float between, bool close)
    {
        float gap = Gap * unit;
        for (var i = TouchButton.Slot1; i < TouchButton.Cancel; i++)   // shown or not: a page or an item may bring one back
            if (Meets(at, layout.X(i), layout.Y(i), layout.Radius(i) + gap - .05f)) return false;   // a part right beside a button is free of it
        if (Meets(at, layout.Width - layout.PivotPxX, layout.PivotPxY, layout.StickRadius + between)) return false;
        for (var i = TouchHudPart.BossBar; (int)i < Parts; i++)
        {
            ref readonly var b = ref box[(int)i];
            float room = placed[(int)i].Moved && !close ? gap - .05f : between;
            if (b.Shown && at.X < b.Right + room && at.Right + room > b.X && at.Y < b.Bottom + room && at.Bottom + room > b.Y) return false;
        }
        return true;
    }

    /// <summary>Whether a circle reaches into a box.</summary>
    static bool Meets(in Box b, float x, float y, float r)
    {
        float dx = x - Math.Clamp(x, b.X, b.Right), dy = y - Math.Clamp(y, b.Y, b.Bottom);
        return dx * dx + dy * dy < r * r;
    }

    float RoomBelow(in Box at)
    {
        float end = box[(int)TouchHudPart.Screen].Bottom, gap = Gap * unit;
        for (var i = TouchButton.Slot1; i < TouchButton.Cancel; i++) Under(at, Round(i), gap, ref end);
        Under(at, box[(int)TouchHudPart.Stick], gap, ref end);
        for (var i = TouchHudPart.BossBar; (int)i < Parts; i++) Under(at, box[(int)i], gap, ref end);
        return end - at.Y;
    }

    static void Under(in Box at, in Box b, float gap, ref float end)
    {
        if (b.Shown && b.X - gap < at.Right && b.Right + gap > at.X && b.Bottom > at.Bottom) end = MathF.Min(end, MathF.Max(at.Bottom, b.Y - gap));
    }
}

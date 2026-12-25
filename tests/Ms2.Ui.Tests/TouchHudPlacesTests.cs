using System;
using System.Linq;
using Ms2.Ui.Touch;
using NUnit.Framework;
using P = Ms2.Ui.Touch.TouchHudPart;

namespace Ms2.Ui.Tests;

/// <summary>The HUD's places while the touch controls show (<see cref="TouchHudPlaces"/>), with the boxes the client's movies have
/// at home on the screens of docs/touch-controls.md.</summary>
public class TouchHudPlacesTests
{
    /// <summary>A screen: its size in pixels, its density, the interface's scale, the insets left and right, and what the
    /// interface leaves free at either side.</summary>
    public sealed record Screen(string Name, float W, float H, float Dpi, float Unit, float L = 0, float R = 0, int Size = 100, float Side = 0)
    {
        /// <summary>Where the interface ends at the left and the right.</summary>
        public float Left => MathF.Max(L, Side);
        public float Right => W - MathF.Max(R, Side);
        public override string ToString() => Name;
    }

    static readonly Screen[] Screens =
    {
        new("3120x1440 at 150 %, inset left", 3120, 1440, 512, 1.5f, L: 145),
        new("3120x1440 at 150 %, inset right", 3120, 1440, 512, 1.5f, R: 145),
        new("3120x1440 at 150 %, a lower density", 3120, 1440, 420, 1.5f, L: 145),
        new("3120x1440 at 100 %, inset left", 3120, 1440, 512, 1f, L: 145),
        new("3120x1440 at 125 %, inset right", 3120, 1440, 512, 1.25f, R: 145),
        new("3120x1440 at 150 %, no inset", 3120, 1440, 512, 1.5f),
        new("2400x1080, inset right", 2400, 1080, 405, 1f, R: 100),
        new("2400x1080", 2400, 1080, 405, 1f),
        new("1920x1080", 1920, 1080, 339, 1f),
        new("3120x1440 at 100 %, the interface 16:9, inset left", 3120, 1440, 512, 1f, L: 145, Side: 280),
        new("1280x720", 1280, 720, 226, .697f),
        new("2560x1600, 10 inch", 2560, 1600, 302, 1f),
    };

    /// <summary>With the largest interface too: the client's own chat, tracker and party have no room side by side then.</summary>
    internal static readonly Screen[] AlsoLarge = Screens.Prepend(new("3120x1440 at 200 %, inset left", 3120, 1440, 512, 2f, L: 145)).ToArray();

    static readonly Screen Wide = Screens.First(s => s.Name == "1920x1080");

    static readonly P[] Moves = Enumerable.Range((int)TouchHudPlaces.FirstPlaced, TouchHudPlaces.Parts - (int)TouchHudPlaces.FirstPlaced)
        .Select(i => (P)i).ToArray();

    const float Bars = 226f, Row = 105f;   // the tracker's mission panel with its bar, and one quest

    internal static TouchLayout Layout(Screen s, bool left, bool byStick)
    {
        var layout = new TouchLayout();
        layout.Resolve(s.W, s.H, s.Dpi, s.Size, left, s.L, 0, s.R, 0, new TouchFloor(s.Unit, byStick, s.Side));
        return layout;
    }

    static (TouchLayout, TouchHudPlaces) Place(Screen s, bool left, bool party = true, float mission = Bars, bool byStick = false, bool boss = true, float partyH = 224f, bool free = false)
    {
        var layout = Layout(s, left, byStick);
        var p = new TouchHudPlaces();
        Round(p, layout, s, party, mission, boss, partyH, free: free);
        return (layout, p);
    }

    /// <summary>One placing round: every part is measured and placed again.</summary>
    internal static void Round(TouchHudPlaces p, TouchLayout layout, Screen s, bool party = true, float mission = Bars, bool boss = true, float partyH = 224f, float mapH = 311f, bool free = false, bool compact = false, bool quest = false, float strip = 28f, float popupW = 66f, bool panel = false, bool entrance = false, bool outer = false)
    {
        float u = s.Unit, from = s.Side, to = s.W - s.Side;
        void Set(P part, float x, float y, float w, float h, float min = 0) => p.Set(part, x, y, w * u, h * u, min * u);
        p.Clear();
        if (boss) Set(P.BossBar, s.W / 2 - 372 * u, 40 * u, 744, 100);
        Set(P.StatBar, s.W / 2 - 69 * u, s.H - 230 * u, 140, 200);
        if (free)
        {
            // icons of 4.6 mm at least, as the display asks for
            float icon = MathF.Round(MathF.Max(40f * u, 4.6f * layout.PxPerMm));
            p.SetGrid(P.Buffs, icon, icon * 1.05f, 10, 7, 3);
            p.SetGrid(P.Debuffs, icon, icon * 1.05f, 6, 7, 3);
        }
        else
        {
            Set(P.Buffs, s.W / 2 - 395 * u, s.H - 242 * u, 292, 40);
            Set(P.Debuffs, s.W / 2 + 72 * u, s.H - 242 * u, 292, 40);
        }
        if (compact)
        {
            float mm = layout.PxPerMm;
            p.SetNew(P.QuestStrip, strip * mm, 30f * mm, 8f * mm);
            p.SetNew(P.ChatLine, TouchLayout.ChatLineW * mm, TouchLayout.ChatLineH * mm);
            p.SetNew(P.ChatText, 26f * mm, 10.5f * mm);
        }
        else if (panel) p.SetNew(P.QuestStrip, 294f * .1054f * layout.PxPerMm, 30f * layout.PxPerMm, 8f * layout.PxPerMm);
        if (party && !compact && !panel) Set(P.Party, from + 3 * u, 69 * u, 256, partyH);
        if (mapH > 0f) Set(P.Minimap, to - 297 * u, 0, 298, mapH);
        Set(P.Navigator, to - 375 * u, 0, 89, 120);
        if (!compact) Set(P.Chat, from, s.H - 306 * u, 408, 270);
        float tracker = mission + 3 * Row;
        if (!compact && !panel) Set(P.Quests, to - 299 * u, 329 * u, 298, tracker, mission + Row);
        if (!compact) Set(P.GroupChat, from, s.H - 393 * u, 131, 94);
        Set(P.Notice, from, s.H / 2 - 50 * u, 40, 100);
        float cell = TouchMenu.Cell(u, layout.PxPerMm), row = 66f * TouchMenu.Scale(u, layout.PxPerMm) * u, above = row * 60f / 66f;
        p.Set(P.MenuRow, to - 6 * u - 6 * cell, s.H - 40 * u - row, 6 * cell, row);
        p.Set(P.MenuIcons, to - 6 * u - 6 * cell, s.H - 40 * u - above, 6 * cell, above);
        if (outer) p.SetOuterIcon(cell, 6);     // the last icon of the open menu
        Set(P.Portrait, to - 466 * u, s.H - (quest ? 213 : 162) * u, 111, quest ? 172 : 121);    // the quest button stands over it
        Set(P.CastBar, s.W / 2 - 195 * u, s.H - 331 * u, 390, 44);
        Set(P.SidePopup, from, 699 * u, popupW, 103);
        if (entrance) Set(P.EventEntrance, to - 464 * u, s.H - 430 * u, 464, 220);
        Set(P.KillCount, to - 681 * u, s.H * .525f, 384, 114);
        p.Resolve(layout, u);
    }

    static bool Meets(TouchHudPlaces p, P part, TouchLayout l, TouchButton b)
    {
        float dx = l.X(b) - Math.Clamp(l.X(b), p.X(part), p.X(part) + p.Width(part));
        float dy = l.Y(b) - Math.Clamp(l.Y(b), p.Y(part), p.Y(part) + p.Height(part));
        return dx * dx + dy * dy < l.Radius(b) * l.Radius(b);
    }

    static bool Overlap(TouchHudPlaces p, P a, P b) =>
        p.Width(a) > 0 && p.Width(b) > 0
        && p.X(a) < p.X(b) + p.Width(b) && p.X(a) + p.Width(a) > p.X(b)
        && p.Y(a) < p.Y(b) + p.Height(b) && p.Y(a) + p.Height(a) > p.Y(b);

    [Test]
    public void No_part_lies_under_a_button_or_on_another_part([ValueSource(nameof(Screens))] Screen s, [Values] bool left, [Values] bool byStick,
        [Values(0, 60, 224, 420)] int partyH, [Values] bool boss, [Values] bool free)
    {
        // the client's own tracker with a mission has no room beside a raid's party, its chat and the large interface there
        if (s is { Unit: 1.5f, W: 3120 } && left && !byStick && partyH == 420) return;
        var (l, p) = Place(s, left, partyH > 0, byStick: byStick, boss: boss, partyH: partyH, free: free);
        foreach (var part in Moves)
        {
            for (var b = TouchButton.Slot1; b < TouchButton.Cancel; b++)
                Assert.That(Meets(p, part, l, b), Is.False, $"{part} at {p.X(part):0},{p.Y(part):0} meets {b}");
            for (var o = P.BossBar; (int)o < TouchHudPlaces.Parts; o++)
                if (o != part && !(part is P.Minimap or P.Navigator && o is P.Minimap or P.Navigator))
                    Assert.That(Overlap(p, part, o), Is.False, $"{part} at {p.X(part):0},{p.Y(part):0} lies on {o} at {p.X(o):0},{p.Y(o):0}");
        }
    }

    /// <summary>The menu's row is on the side the option names, the icons above it always on the stick's, at the same distance from the
    /// edge and the bottom on either side and with cells of at least 7 mm. The stick rests over them.</summary>
    [Test]
    public void The_menu_has_the_corner_the_option_names([ValueSource(nameof(AlsoLarge))] Screen s, [Values] bool left, [Values] bool byStick)
    {
        var (l, p) = Place(s, left, byStick: byStick);
        Assert.That((p.MenuOnLeft(P.MenuRow), p.MenuOnLeft(P.MenuIcons)), Is.EqualTo((left != byStick, !left)));
        foreach (var part in new[] { P.MenuRow, P.MenuIcons })
        {
            Assert.That(p.MenuOnLeft(part) ? p.X(part) : s.W - p.X(part) - p.Width(part), Is.EqualTo(s.Side + 6f * s.Unit).Within(.01f), $"{part} from the side");
            Assert.That(MathF.Min(p.Width(part) / 6f, p.Height(part)) / l.PxPerMm, Is.GreaterThanOrEqualTo(6.99f), $"{part}: a cell");
        }
        Assert.That(p.Y(P.MenuRow) + p.Height(P.MenuRow), Is.EqualTo(s.H - 40f * s.Unit).Within(.01f), "from the bottom");
        Assert.That(p.Y(P.MenuIcons) + p.Height(P.MenuIcons), Is.EqualTo(byStick ? p.Y(P.MenuRow) : s.H - 40f * s.Unit).Within(.01f), "on the row or in its place");
        if (s.Unit < 2f) Assert.That(l.StickY + l.StickRadius, Is.LessThanOrEqualTo(p.Y(P.MenuIcons) + 1f), "the stick over the icons");
        Assert.That(l.InStickZone(l.StickX) && l.StickY - l.StickRadius > 0f, Is.True);
    }

    /// <summary>The compact parts of a phone: each has its place in the safe area, with nothing on another part or under a button; the
    /// strip can open downward, the line of chat is under the minimap where the menu is beside the stick.</summary>
    [Test]
    public void The_compact_parts_have_their_places([ValueSource(nameof(AlsoLarge))] Screen s, [Values] bool left, [Values] bool byStick, [Values] bool boss)
    {
        var layout = Layout(s, left, byStick);
        if (!TouchHudPlaces.IsPhone(layout)) return;
        var p = new TouchHudPlaces();
        Round(p, layout, s, boss: boss, free: true, compact: true);
        foreach (var part in Compact)
        {
            TestContext.Out.WriteLine($"{part} {p.X(part):0},{p.Y(part):0} {p.Width(part):0}x{p.Height(part):0} room {p.Room(part):0}");
            Assert.That(p.Width(part), Is.GreaterThan(0f), $"{part} has no place");
            Assert.That(p.X(part) >= s.Left && p.X(part) + p.Width(part) <= s.Right && p.Y(part) + p.Height(part) <= s.H, Is.True, $"{part} is not in the safe area");
            for (var b = TouchButton.Slot1; b < TouchButton.Cancel; b++) Assert.That(Meets(p, part, layout, b), Is.False, $"{part} meets {b}");
            for (var o = P.BossBar; (int)o < TouchHudPlaces.Parts; o++) if (o != part) Assert.That(Overlap(p, part, o), Is.False, $"{part} lies on {o}");
        }
        Assert.That(p.Height(P.QuestStrip), Is.GreaterThanOrEqualTo(8f * layout.PxPerMm));
        if (s.Unit < 2f && (byStick || left)) Assert.That(p.Y(P.ChatLine), Is.EqualTo(314f * s.Unit).Within(.01f), "under the minimap");
        if (byStick && s.Unit < 2f) Assert.That(p.Y(P.ChatText) + p.Height(P.ChatText), Is.LessThan(p.Y(P.MenuIcons)), "over the menu's icons");
    }

    /// <summary>The compact quests and party beside the full controls: the client's own chat has a place that is not on the panel, the
    /// menu's icons or a button.</summary>
    [Test]
    public void The_chat_has_a_place_beside_the_compact_panel([ValueSource(nameof(Screens))] Screen s, [Values] bool left, [Values] bool byStick, [Values] bool boss, [Values] bool free)
    {
        var layout = Layout(s, left, byStick);
        var p = new TouchHudPlaces();
        Round(p, layout, s, boss: boss, free: free, panel: true);
        TestContext.Out.WriteLine(string.Join("; ", Enumerable.Range(0, TouchHudPlaces.Parts).Select(i => (P)i).Where(i => p.Width(i) > 0)
            .Select(i => $"{i} {p.X(i):0},{p.Y(i):0} {p.X(i) + p.Width(i):0},{p.Y(i) + p.Height(i):0}")));
        TestContext.Out.WriteLine($"stick {layout.StickX:0},{layout.StickY:0} r {layout.StickRadius:0}");
        if (!TouchHudPlaces.IsPhone(layout)) return;
        Assert.That(p.HasPlace(P.Chat), "no place");
        foreach (var o in new[] { P.QuestStrip, P.MenuIcons, P.MenuRow, P.Minimap, P.CastBar, P.Buffs, P.Debuffs, P.BossBar, P.StatBar })
            Assert.That(Overlap(p, P.Chat, o), Is.False, $"on {o}");
        for (var b = TouchButton.Slot1; b < TouchButton.Cancel; b++) Assert.That(Meets(p, P.Chat, layout, b), Is.False, $"under {b}");
    }

    /// <summary>The side popup's folded button beside the compact quests and party: with the skills at its own edge, under the panel,
    /// it goes to the panel's other side and not under a button.</summary>
    [Test]
    public void The_side_popup_has_a_place_beside_the_compact_panel([Values] bool left, [Values] bool byStick, [Values] bool boss, [Values] bool free)
    {
        var layout = Layout(Wide, left, byStick);
        var p = new TouchHudPlaces();
        Round(p, layout, Wide, boss: boss, free: free, panel: true, popupW: 97f);
        Assert.That(p.HasPlace(P.SidePopup), "no place");
        foreach (var o in Moves.Where(o => o != P.SidePopup && p.HasPlace(o)).Append(P.BossBar)) Assert.That(Overlap(p, P.SidePopup, o), Is.False, $"on {o}");
        for (var b = TouchButton.Slot1; b < TouchButton.Cancel; b++) Assert.That(Meets(p, P.SidePopup, layout, b), Is.False, $"under {b}");
        // away from the edge the piece that lies outside the screen at home shows too
        if (p.X(P.SidePopup) > Wide.Side + 1f) Assert.That(p.X(P.SidePopup) - TouchHudPlaces.SidePopupOutside * Wide.Unit, Is.GreaterThanOrEqualTo(p.X(P.QuestStrip) + p.Width(P.QuestStrip)), "its outer piece on the panel");
    }

    /// <summary>A large interface on a short screen leaves the quests' panel no width beside the boss bar: it goes under it, and
    /// back beside where the bar would be when it is gone.</summary>
    [Test]
    public void The_quests_go_under_a_boss_bar_that_leaves_no_width([Values] bool left)
    {
        var s = Wide with { Unit = 1.5f };
        var layout = Layout(s, left, true);
        var p = new TouchHudPlaces();
        string At(P part) => $"{p.X(part):0},{p.Y(part):0} {p.Width(part):0}x{p.Height(part):0}";
        bool seen = false;      // it goes down for the first boss and stays there: it does not jump up when the bar goes
        foreach (bool boss in new[] { false, true, false, true })
        {
            seen |= boss;
            Round(p, layout, s, boss: boss, free: true, compact: true, strip: 31f);
            Assert.That(p.Width(P.QuestStrip), Is.EqualTo(31f * layout.PxPerMm).Within(1f));
            Assert.That(p.Height(P.QuestStrip), Is.GreaterThanOrEqualTo(8f * layout.PxPerMm));
            // the open list's page buttons take a touch from 10 units, 1.06 mm, above it on
            Assert.That(p.Y(P.QuestStrip), seen ? Is.GreaterThanOrEqualTo(140.4f * s.Unit + 1.06f * layout.PxPerMm) : Is.LessThan(80f * s.Unit));
            // the client puts away what found no place
            foreach (var o in Moves.Where(o => o != P.QuestStrip && p.HasPlace(o)).Append(P.BossBar)) Assert.That(Overlap(p, P.QuestStrip, o), Is.False, $"{At(P.QuestStrip)} lies on {o} {At(o)}");
            for (var b = TouchButton.Slot1; b < TouchButton.Cancel; b++) Assert.That(Meets(p, P.QuestStrip, layout, b), Is.False, $"meets {b}");
        }
    }

    [Test]
    public void The_open_chat_has_the_sticks_side_and_leaves_the_character([ValueSource(nameof(Screens))] Screen s, [Values] bool left, [Values] bool byStick)
    {
        var l = Layout(s, left, byStick);
        var (x, y, w, h) = TouchHudPlaces.OpenChat(l, s.Unit);
        Assert.That(x, Is.GreaterThanOrEqualTo(s.Left));
        Assert.That(x + w, Is.LessThanOrEqualTo(s.Right));
        Assert.That(left ? x - s.W * .5f : s.W * .5f - x - w, Is.EqualTo(100f * s.Unit).Within(.1f), "beside the character");
        Assert.That(w, Is.GreaterThan(35f * l.PxPerMm));
        Assert.That(y >= 0f && y + h <= s.H - TouchLayout.BarsTop * s.Unit + .1f);
        for (var b = TouchButton.Slot1; b < TouchButton.Cancel; b++) Assert.That(l.X(b) + l.Radius(b) < x || l.X(b) - l.Radius(b) > x + w, $"{b}");
    }

    /// <summary>The menu's quest button stands over the portrait and goes with it: the taller portrait finds a place too.</summary>
    [Test]
    public void The_portrait_with_its_quest_button_has_a_place([ValueSource(nameof(Screens))] Screen s, [Values] bool left, [Values] bool byStick, [Values] bool compact)
    {
        var l = Layout(s, left, byStick);
        var p = new TouchHudPlaces();
        Round(p, l, s, free: true, compact: compact, quest: true);
        for (var b = TouchButton.Slot1; b < TouchButton.Cancel; b++) Assert.That(Meets(p, P.Portrait, l, b), Is.False, $"{p.X(P.Portrait):0},{p.Y(P.Portrait):0} meets {b}");
        foreach (var other in Moves.Concat(Compact).Append(P.MenuRow).Where(o => o != P.Portrait).Distinct())
            Assert.That(Overlap(p, P.Portrait, other), Is.False, $"{p.X(P.Portrait):0},{p.Y(P.Portrait):0} lies on {other}");
    }

    static readonly P[] Compact = { P.QuestStrip, P.ChatLine, P.ChatText };

    /// <summary>With the menu in the stick's corner the two hands are mirrored, but for what the client has at one side only.</summary>
    [Test]
    public void The_two_hands_mirror_each_other([ValueSource(nameof(Screens))] Screen s)
    {
        if (s.L != s.R) return;
        var (rl, r) = Place(s, false, byStick: true, free: true);
        var (ll, l) = Place(s, true, byStick: true, free: true);
        foreach (var part in new[] { P.MenuRow, P.MenuIcons, P.Portrait, P.Chat })
            Assert.That((l.X(part) + l.Width(part), l.Y(part)), Is.EqualTo((s.W - r.X(part), r.Y(part))).Using<(float, float)>(Near), $"{part}");
        for (var b = TouchButton.Slot1; b <= TouchButton.Cancel; b++) Assert.That((ll.X(b), ll.Y(b)), Is.EqualTo((s.W - rl.X(b), rl.Y(b))), $"{b}");
        Assert.That((ll.StickX, ll.StickY), Is.EqualTo((s.W - rl.StickX, rl.StickY)));
    }

    static bool Near((float, float) a, (float, float) b) => MathF.Abs(a.Item1 - b.Item1) < .02f && MathF.Abs(a.Item2 - b.Item2) < .02f;

    [Test]
    public void The_moved_parts_are_in_the_safe_area([ValueSource(nameof(Screens))] Screen s, [Values] bool left, [Values] bool byStick)
    {
        var (_, p) = Place(s, left, byStick: byStick);
        foreach (var part in new[] { P.Party, P.Minimap, P.Navigator, P.Chat, P.Quests, P.GroupChat, P.MenuIcons, P.Portrait })
        {
            if (part == P.MenuIcons) continue;    // at the window's edge, as the bottom row
            Assert.That(p.X(part), Is.GreaterThanOrEqualTo(s.Left - 1f), $"{part}");
            Assert.That(p.X(part) + p.Width(part), Is.LessThanOrEqualTo(s.Right + s.Unit + .01f), $"{part}");   // the minimap's frame ends a unit outside in the client too
        }
    }

    [Test]
    public void A_phone_moves_the_quest_tracker_and_leaves_room_for_a_quest([ValueSource(nameof(Screens))] Screen s, [Values] bool left, [Values] bool byStick)
    {
        var (l, p) = Place(s, left, byStick: byStick);
        if (!TouchHudPlaces.IsPhone(l)) return;
        Assert.That(p.Moved(P.Quests), Is.True);
        Assert.That(p.Room(P.Quests), Is.GreaterThanOrEqualTo((Bars + Row) * s.Unit));
    }

    [Test]
    public void A_tablet_keeps_the_quest_tracker_at_home()
    {
        var (l, p) = Place(Screens[^1], false);
        Assert.That(TouchHudPlaces.IsPhone(l), Is.False);
        Assert.That(p.Moved(P.Quests), Is.False);
    }

    /// <summary>The mission panel comes and goes with the field: at the interface's own size the tracker does not jump with it, and
    /// without the panel it is at the top on every phone.</summary>
    [Test]
    public void The_quest_tracker_is_beside_the_party([ValueSource(nameof(Screens))] Screen s, [Values] bool mission)
    {
        var (l, p) = Place(s, false, mission: mission ? Bars : 36f);
        if (!TouchHudPlaces.IsPhone(l) || (mission && s.Unit > 1f)) return;
        float beside = p.X(P.Party) + p.Width(P.Party) + 3f * s.Unit;
        bool boss = beside + 298f * s.Unit > p.X(P.BossBar);     // a narrow screen has the boss bar there: beside the chat then
        Assert.That(p.X(P.Quests), Is.EqualTo(boss ? p.X(P.Chat) + p.Width(P.Chat) + 4f * s.Unit : beside).Within(.01f));
        Assert.That(p.Y(P.Quests), Is.EqualTo((boss ? 145f : 69f) * s.Unit).Within(.01f),
            "level with the party or under the boss bar");
    }

    /// <summary>What stands in one column has one edge, in the safe area as without insets.</summary>
    [Test]
    public void The_columns_have_one_edge([ValueSource(nameof(Screens))] Screen s)
    {
        var (_, p) = Place(s, false);
        Assert.That(p.X(P.Party), Is.EqualTo(s.Left + 3f * s.Unit).Within(.01f));
        Assert.That(p.X(P.Minimap) + p.Width(P.Minimap), Is.EqualTo(s.Right + s.Unit).Within(.01f));
        Assert.That(p.X(P.Minimap) - p.X(P.Navigator), Is.EqualTo(78f * s.Unit).Within(.01f), "the icon at the minimap's side goes with it");
        if (s is { L: 0, R: 0 }) Assert.That((p.Moved(P.Party), p.Moved(P.Minimap), p.Moved(P.Navigator)), Is.EqualTo((false, false, false)));
    }

    /// <summary>A part the table moves is a gap away from the stick, the buttons and every other part.</summary>
    [Test]
    public void The_moved_parts_keep_a_gap([ValueSource(nameof(Screens))] Screen s, [Values] bool left, [Values] bool party, [Values] bool byStick)
    {
        var (l, p) = Place(s, left, party, byStick: byStick);
        float gap = TouchHudPlaces.Gap * s.Unit - .1f;
        foreach (var part in Moves)
        {
            if (!p.Moved(part) || part is P.Party or P.Minimap or P.Navigator or P.MenuRow or P.MenuIcons) continue;
            float x0 = p.X(part) - gap, y0 = p.Y(part) - gap, x1 = p.X(part) + p.Width(part) + gap, y1 = p.Y(part) + p.Height(part) + gap;
            for (var o = P.BossBar; (int)o < TouchHudPlaces.Parts; o++)
                if (o != part && p.Width(o) > 0)
                    Assert.That(x0 < p.X(o) + p.Width(o) && x1 > p.X(o) && y0 < p.Y(o) + p.Height(o) && y1 > p.Y(o), Is.False, $"{part} and {o}");
            float dx = l.StickX - Math.Clamp(l.StickX, x0, x1), dy = l.StickY - Math.Clamp(l.StickY, y0, y1);
            Assert.That(dx * dx + dy * dy, Is.GreaterThanOrEqualTo(l.StickRadius * l.StickRadius - 1f), $"{part} and the stick");
        }
    }

    /// <summary>The field war's popup folds into a button that reaches further in from the edge: that lies under no skill either.</summary>
    [Test]
    public void The_field_wars_wider_button_is_clear_too([ValueSource(nameof(Screens))] Screen s, [Values] bool left, [Values] bool byStick, [Values(60, 224)] int partyH)
    {
        var l = Layout(s, left, byStick);
        var p = new TouchHudPlaces();
        foreach (float w in new[] { 66f, 97f, 66f })       // another popup's button came before it, and comes after
        {
            Round(p, l, s, partyH: partyH, free: true, popupW: w);
            for (var b = TouchButton.Slot1; b < TouchButton.Cancel; b++) Assert.That(Meets(p, P.SidePopup, l, b), Is.False, $"{w} wide at {p.X(P.SidePopup):0},{p.Y(P.SidePopup):0} it meets {b}");
            for (var o = P.BossBar; (int)o < TouchHudPlaces.Parts; o++)
                if (o != P.SidePopup) Assert.That(Overlap(p, P.SidePopup, o), Is.False, $"{w} wide at {p.X(P.SidePopup):0},{p.Y(P.SidePopup):0} it lies on {o}");
        }
    }

    /// <summary>The button an npc's side popup folds into keeps the left edge, on the menu's icons where those have its corner.</summary>
    [Test]
    public void The_side_popups_button_keeps_the_edge([ValueSource(nameof(Screens))] Screen s, [Values] bool left, [Values] bool byStick, [Values(0, 224, 420)] int partyH)
    {
        var (l, p) = Place(s, left, partyH > 0, partyH: partyH, byStick: byStick, free: true);
        // the tracker without a party over it and the buttons under it leave nothing at the edge there: it is beside the tracker
        if (s.Side > 0f && left && !byStick && partyH == 0) Assert.That(p.X(P.SidePopup), Is.EqualTo(p.X(P.Quests) + p.Width(P.Quests) + (TouchHudPlaces.SidePopupOutside + 4f) * s.Unit).Within(.01f));
        else Assert.That((p.X(P.SidePopup), p.Width(P.SidePopup)), Is.EqualTo((s.Side, 66f * s.Unit)));
        Assert.That(p.Y(P.SidePopup), Is.GreaterThan(0f));
        if (left) Assert.That(p.Y(P.SidePopup) + p.Height(P.SidePopup), Is.LessThan(s.H - 40f * s.Unit));
        else Assert.That(p.Y(P.SidePopup) + p.Height(P.SidePopup), Is.LessThan(p.Y(P.MenuIcons) - 3f * s.Unit + .01f));
    }

    /// <summary>The party leaves, the boss bar comes and goes: nothing that is still free jumps, and what had to give way does not
    /// jump back. A new field starts from the table again.</summary>
    [Test]
    public void The_parts_do_not_jump_when_others_come_and_go([ValueSource(nameof(Screens))] Screen s, [Values] bool left, [Values] bool byStick)
    {
        (float, float)[] At(TouchHudPlaces p) => Moves.Where(m => m != P.Party).Select(m => (p.X(m), p.Y(m))).ToArray();
        var layout = Layout(s, left, byStick);
        var p = new TouchHudPlaces();
        Round(p, layout, s);
        var with = At(p);
        Round(p, layout, s, party: false);
        Assert.That(At(p), Is.EqualTo(with), "the party left");
        Round(p, layout, s, party: false, boss: false);
        Assert.That(At(p), Is.EqualTo(with), "the boss bar went");
        Round(p, layout, s);
        Assert.That(At(p), Is.EqualTo(with), "both are back");
        Round(p, layout, s, partyH: 60f);
        Assert.That(At(p), Is.EqualTo(with), "one member left");
        p.Forget();
        Round(p, layout, s, party: false);
        var without = At(p);
        var fresh = new TouchHudPlaces();
        Round(fresh, layout, s, party: false);
        Assert.That(without, Is.EqualTo(At(fresh)));
    }

    /// <summary>The kill combo has the client's place on the skill buttons: a phone shows it under the boss bar's place.</summary>
    [Test]
    public void The_kill_combo_is_off_the_buttons([ValueSource(nameof(Screens))] Screen s, [Values] bool left, [Values] bool party, [Values] bool byStick)
    {
        var (l, p) = Place(s, left, party, byStick: byStick);
        for (var b = TouchButton.Slot1; b < TouchButton.Cancel; b++) Assert.That(Meets(p, P.KillCount, l, b), Is.False, $"{b}");
        Assert.That(p.Y(P.KillCount) + p.Height(P.KillCount), Is.LessThan(s.H * .75f));
    }

    /// <summary>The entrance of a field event has the client's place on the skill buttons: it is under no thumb and on no other part of
    /// the HUD, and moves none of them when it comes.</summary>
    [Test]
    public void The_entrance_of_an_event_is_off_the_buttons([ValueSource(nameof(Screens))] Screen s, [Values] bool left, [Values] bool byStick, [Values] bool compact, [Values] bool boss)
    {
        var l = Layout(s, left, byStick);
        if (compact && !TouchHudPlaces.IsPhone(l)) return;
        var p = new TouchHudPlaces();
        Round(p, l, s, boss: boss, free: true, compact: compact);
        var before = Moves.Where(m => m != P.EventEntrance).Select(m => (m, p.X(m), p.Y(m))).ToArray();
        Round(p, l, s, boss: boss, free: true, compact: compact, entrance: true);
        Assert.That(before.Select(b => (b.m, p.X(b.m), p.Y(b.m))), Is.EqualTo(before));
        for (var b = TouchButton.Slot1; b < TouchButton.Cancel; b++) Assert.That(Meets(p, P.EventEntrance, l, b), Is.False, $"it meets {b}");
        Assert.That(p.X(P.EventEntrance), Is.GreaterThanOrEqualTo(0f));
        Assert.That(p.Y(P.EventEntrance), Is.GreaterThanOrEqualTo(0f));
        Assert.That(p.X(P.EventEntrance) + p.Width(P.EventEntrance), Is.LessThanOrEqualTo(s.W));
        Assert.That(p.Y(P.EventEntrance) + p.Height(P.EventEntrance), Is.LessThanOrEqualTo(s.H));
        for (var o = P.BossBar; (int)o < TouchHudPlaces.Parts; o++)
        {
            // the large interface has no free room of that size: rather on what only shows something than on a button
            if (o == P.EventEntrance || o == P.KillCount && s.Unit >= 1.5f || !compact && o is P.KillCount or P.Quests or P.Chat or P.GroupChat) continue;
            Assert.That(Overlap(p, P.EventEntrance, o), Is.False, $"at {p.X(P.EventEntrance):0},{p.Y(P.EventEntrance):0} it lies on {o} at {p.X(o):0},{p.Y(o):0}");
        }
    }

    /// <summary>An npc's side talk opens right under a phone's strip of quests; where that has no room (the left hand's buttons stand there), or
    /// nothing is in its way, it stays.</summary>
    [Test]
    public void The_open_side_talk_is_under_the_quests([ValueSource(nameof(Screens))] Screen s, [Values] bool left, [Values] bool byStick, [Values(2f, 8f, 16f, 40f)] float used)
    {
        var l = Layout(s, left, byStick);
        if (!TouchHudPlaces.IsPhone(l)) return;
        var p = new TouchHudPlaces();
        Round(p, l, s, boss: false, free: true, compact: true, outer: true);
        float u = s.Unit, home = 182f * u, w = 600f * u, h = 502f * u, end = p.Y(P.QuestStrip) + used * l.PxPerMm;
        float down = p.UnderQuests(s.Side, home, w, h, used * l.PxPerMm), top = home + down;
        if (end < home - 4f * u) Assert.That(down, Is.Zero);
        if (down == 0f) return;
        Assert.That(top, Is.EqualTo(end + 4f * u).Within(.1f));
        Assert.That(top + h, Is.LessThanOrEqualTo(s.H));
        for (var b = TouchButton.Slot1; b < TouchButton.Cancel; b++)
        {
            float dx = l.X(b) - Math.Clamp(l.X(b), s.Side, s.Side + w), dy = l.Y(b) - Math.Clamp(l.Y(b), top, top + h);
            Assert.That(l.Radius(b) > 0f && dx * dx + dy * dy < l.Radius(b) * l.Radius(b), Is.False, $"it meets {b}");
        }
        foreach (var o in new[] { P.MenuRow, P.BossBar, P.StatBar, P.Buffs, P.Debuffs, P.Minimap, P.CastBar, P.ChatLine })
            Assert.That(p.Width(o) > 0f && p.X(o) < s.Side + w && p.X(o) + p.Width(o) > s.Side && p.Y(o) < top + h && p.Y(o) + p.Height(o) > top, Is.False, $"it lies on {o}");
    }

    /// <summary>The notices' handle on a phone never shows on the line of chat, nor on the quests or a folded talk: where they leave it no
    /// room it has no place, and the game folds it away.</summary>
    [Test]
    public void The_notices_handle_is_beside_the_line_of_chat([ValueSource(nameof(AlsoLarge))] Screen s, [Values] bool left, [Values] bool byStick, [Values] bool boss, [Values(0f, 170f, 311f)] float mapH)
    {
        var l = Layout(s, left, byStick);
        if (!TouchHudPlaces.IsPhone(l)) return;
        var p = new TouchHudPlaces();
        Round(p, l, s, mapH: mapH, boss: boss, free: true, compact: true, outer: true);
        if (!p.HasPlace(P.Notice)) return;
        foreach (var o in new[] { P.ChatLine, P.QuestStrip, P.SidePopup }) Assert.That(Overlap(p, P.Notice, o), Is.False, $"at {p.Y(P.Notice):0} it lies on {o}");
    }

    /// <summary>The two phones the fault was seen on have the room.</summary>
    [TestCase(2400, 1080), TestCase(1280, 720)]
    public void The_right_hand_has_room_for_the_side_talk(int width, int height)
    {
        var s = Screens.First(o => o.W == width && o.H == height);
        var l = Layout(s, false, true);
        var p = new TouchHudPlaces();
        Round(p, l, s, boss: false, free: true, compact: true, outer: true);
        float used = 200f * s.Unit - p.Y(P.QuestStrip);     // the strip ends in the talk's first lines
        Assert.That(p.UnderQuests(s.Side, 182f * s.Unit, 600f * s.Unit, 502f * s.Unit, used), Is.EqualTo(22f * s.Unit).Within(.1f));
    }

    /// <summary>A left-handed player's buttons are where the talk opens: it goes over to the other edge, or stays where that has no
    /// room for it (a short 16:9 screen, the interface at 150 %).</summary>
    [Test]
    public void The_open_side_talk_leaves_the_left_hands_buttons([ValueSource(nameof(Screens))] Screen s, [Values] bool byStick, [Values(2f, 16f, 40f)] float used)
    {
        var l = Layout(s, true, byStick);
        if (!TouchHudPlaces.IsPhone(l)) return;
        var p = new TouchHudPlaces();
        Round(p, l, s, mapH: 170f, boss: false, free: true, compact: true, outer: true);
        float u = s.Unit, home = 182f * u, w = 600f * u, h = 502f * u, side = Math.Max(s.Side, s.L);
        var (across, down) = p.PopupShift(side, home, w, h, used * l.PxPerMm);
        if (s.W == 2400) Assert.That(across, Is.GreaterThan(0f), "this one has the room");
        if (across == 0f) return;
        float x = side + across, top = home + down;
        Assert.That(top, Is.GreaterThanOrEqualTo(home));
        Assert.That((x + w, top + h), Is.LessThanOrEqualTo(((float)s.W - s.R, (float)s.H)));
        for (var b = TouchButton.Slot1; b < TouchButton.Cancel; b++)
        {
            float dx = l.X(b) - Math.Clamp(l.X(b), x, x + w), dy = l.Y(b) - Math.Clamp(l.Y(b), top, top + h);
            Assert.That(l.Radius(b) > 0f && dx * dx + dy * dy < l.Radius(b) * l.Radius(b), Is.False, $"it meets {b}");
        }
        foreach (var o in new[] { P.MenuRow, P.BossBar, P.StatBar, P.Buffs, P.Debuffs, P.Minimap, P.CastBar, P.ChatLine })
            Assert.That(p.Width(o) > 0f && p.X(o) < x + w && p.X(o) + p.Width(o) > x && p.Y(o) < top + h && p.Y(o) + p.Height(o) > top, Is.False, $"it lies on {o}");
    }

    /// <summary>With three quests and four party members on the strip the talk has no room under them: it opens beside them, clear of
    /// everything, or stays where there is no room for that either.</summary>
    [Test]
    public void The_open_side_talk_is_beside_a_long_strip([ValueSource(nameof(Screens))] Screen s, [Values] bool byStick, [Values(16f, 26f, 30f)] float used)
    {
        var l = Layout(s, false, byStick);
        if (!TouchHudPlaces.IsPhone(l)) return;
        var p = new TouchHudPlaces();
        Round(p, l, s, mapH: 170f, boss: false, free: true, compact: true, outer: true);
        float u = s.Unit, home = 182f * u, w = 600f * u, h = 502f * u, side = Math.Max(s.Side, s.L), end = p.Y(P.QuestStrip) + used * l.PxPerMm;
        var (across, down) = p.PopupShift(side, home, w, h, used * l.PxPerMm);
        if (s.W == 2400 && used >= 26f) Assert.That(across, Is.GreaterThan(0f));
        if (across == 0f) return;
        float x = side + across, top = home + down;
        Assert.That(end, Is.GreaterThan(home), "nothing was in its way");
        Assert.That(x, Is.GreaterThanOrEqualTo(p.X(P.QuestStrip) + p.Width(P.QuestStrip)));
        Assert.That((x + w, top + h), Is.LessThanOrEqualTo(((float)s.W - s.R, (float)s.H)));
        for (var b = TouchButton.Slot1; b < TouchButton.Cancel; b++)
        {
            float dx = l.X(b) - Math.Clamp(l.X(b), x, x + w), dy = l.Y(b) - Math.Clamp(l.Y(b), top, top + h);
            Assert.That(l.Radius(b) > 0f && dx * dx + dy * dy < l.Radius(b) * l.Radius(b), Is.False, $"it meets {b}");
        }
        foreach (var o in new[] { P.MenuRow, P.BossBar, P.StatBar, P.Buffs, P.Debuffs, P.Minimap, P.CastBar, P.ChatLine })
            Assert.That(p.Width(o) > 0f && p.X(o) < x + w && p.X(o) + p.Width(o) > x && p.Y(o) < top + h && p.Y(o) + p.Height(o) > top, Is.False, $"it lies on {o}");
    }

    /// <summary>A button that comes or goes moves nothing; a new layout does.</summary>
    [Test]
    public void A_button_that_hides_is_no_new_layout()
    {
        var (l, p) = Place(Wide, false);
        float x = p.X(P.Quests);
        l.Show(TouchButton.Interact, !l.Shown(TouchButton.Interact));
        Round(p, l, Wide, party: false);
        Assert.That(p.X(P.Quests), Is.EqualTo(x));
        l.Resolve(1920, 1080, 339, 100, false, 0, 0, 0, 0, new TouchFloor(1f));
        Round(p, l, Wide, party: false);
        Assert.That(p.X(P.Quests), Is.EqualTo(3f));
    }

    /// <summary>A raid's party reaches down to the stick: the chat is beside it and the stick, not under the thumb.</summary>
    [Test]
    public void The_chat_is_beside_a_tall_party()
    {
        var s = Wide;
        var (l, p) = Place(s, false);
        Round(p, l, s, partyH: 560f);
        Assert.That((p.X(P.Chat), p.Moved(P.Chat)), Is.EqualTo((l.StickX + l.StickRadius + 4f, true)));
    }

    /// <summary>A party frame that was left where the buttons or the stick are now is at the client's own place meanwhile.</summary>
    [Test]
    public void A_party_left_under_a_thumb_goes_to_the_top([Values] bool stick)
    {
        var layout = new TouchLayout();
        layout.Resolve(1920, 1080, 339, 100, false);
        var p = new TouchHudPlaces();
        p.Set(P.Party, stick ? 200 : 1500, 700, 256, 224);
        p.Resolve(layout, 1f);
        Assert.That((p.X(P.Party), p.Y(P.Party)), Is.EqualTo((3f, 69f)));
        p.Set(P.Party, 700, 300, 256, 224);
        p.Resolve(layout, 1f);
        Assert.That((p.X(P.Party), p.Y(P.Party)), Is.EqualTo((3f, 69f)), "it stays there");
        p.Forget();
        p.Resolve(layout, 1f);
        Assert.That(p.Moved(P.Party), Is.False, "the player's own place is free");
    }

    /// <summary>Buffs drawn in a shape of our own: beside the health globe on one line, as far from it on both sides, the buffs on
    /// the stick's side; they hold what a fight brings, and stay while other parts come and go.</summary>
    [Test]
    public void The_free_buffs_stand_beside_the_globe([ValueSource(nameof(AlsoLarge))] Screen s, [Values] bool left, [Values] bool byStick)
    {
        var (l, p) = Place(s, left, byStick: byStick, free: true);
        TestContext.Out.WriteLine($"buffs {p.Columns(P.Buffs)}x{p.Rows(P.Buffs)}, debuffs {p.Columns(P.Debuffs)}x{p.Rows(P.Debuffs)}, icon {p.IconSize(P.Buffs)}, portrait {p.X(P.Portrait):0},{p.Y(P.Portrait):0}");
        Assert.That(p.Columns(P.Buffs) * p.Rows(P.Buffs), Is.GreaterThanOrEqualTo(s.W < 2000 ? 4 : s.Side > 0f ? 6 : s.Unit > 1.5f ? 8 : 10));
        Assert.That(p.Columns(P.Debuffs) * p.Rows(P.Debuffs), Is.GreaterThanOrEqualTo(3));
        Assert.That(p.Y(P.Buffs) + p.Height(P.Buffs), Is.EqualTo(p.Y(P.Debuffs) + p.Height(P.Debuffs)).Within(.01f), "one line");
        Assert.That(p.Y(P.Buffs) + p.Height(P.Buffs), Is.EqualTo(s.H - 40f * s.Unit).Within(.01f), "the menu row's line");
        float Away(P part) => p.Leftward(part) ? p.X(P.StatBar) - p.X(part) - p.Width(part) : p.X(part) - p.X(P.StatBar) - p.Width(P.StatBar);
        Assert.That((Away(P.Buffs), Away(P.Debuffs)), Is.EqualTo((4f * s.Unit, 4f * s.Unit)).Using<(float, float)>(Near));
        Assert.That(p.X(P.Buffs) < s.W / 2, Is.EqualTo(!left), "the buffs are on the stick's side");
        var at = (p.X(P.Buffs), p.Y(P.Buffs), p.Width(P.Buffs), p.X(P.Debuffs), p.Width(P.Debuffs));
        Round(p, l, s, party: false, boss: false, free: true);
        Assert.That((p.X(P.Buffs), p.Y(P.Buffs), p.Width(P.Buffs), p.X(P.Debuffs), p.Width(P.Debuffs)), Is.EqualTo(at));
    }

    /// <summary>A phone's compact controls: five buffs beside the globe's middle, or all of them on the menu row's line; the parts lie
    /// under no button and on no other part.</summary>
    [Test]
    public void The_compact_controls_have_one_shape_of_buffs([ValueSource(nameof(AlsoLarge))] Screen s, [Values] bool left, [Values] bool byStick)
    {
        if (!TouchHudPlaces.IsPhone(s.W, s.H, s.Dpi)) return;
        var l = new TouchLayout();
        l.Resolve(s.W, s.H, s.Dpi, s.Size, left, s.L, 0, s.R, 0, new TouchFloor(s.Unit, byStick, s.Side, 268f, 210f), compact: true);
        var p = new TouchHudPlaces();
        foreach (bool all in new[] { false, true })
        {
            p.AllBuffs = all;
            float icon = MathF.Round(MathF.Max(40f * s.Unit, 4.6f * l.PxPerMm));
            p.Clear();
            p.Set(P.StatBar, s.W / 2 - 69 * s.Unit, s.H - 230 * s.Unit, 140 * s.Unit, 200 * s.Unit);
            p.Set(P.Minimap, s.W - s.Side - 268 * s.Unit, 0, 268 * s.Unit, 180 * s.Unit);
            // the portrait and the notices come with the menu: the first gives way to the buffs
            float cell = TouchMenu.Cell(s.Unit, l.PxPerMm), row = 66f * TouchMenu.Scale(s.Unit, l.PxPerMm) * s.Unit;
            if (!all)
            {
                p.Set(P.MenuRow, s.W - s.Side - 6 * s.Unit - 6 * cell, s.H - 40 * s.Unit - row, 6 * cell, row);
                p.Set(P.Portrait, s.W - s.Side - 466 * s.Unit, s.H - 162 * s.Unit, 111 * s.Unit, 121 * s.Unit);
                p.Set(P.Notice, s.Side, s.H / 2 - 50 * s.Unit, 40 * s.Unit, 100 * s.Unit);
            }
            if (all) p.SetGrid(P.Buffs, icon, icon * 1.05f, 60, 12, 5);
            else p.SetGrid(P.Buffs, icon, icon * 1.05f, 6, 3, 2);
            p.Resolve(l, s.Unit);
            Assert.That(p.X(P.Buffs) < s.W / 2, Is.EqualTo(!left), "on the stick's side");
            float bottom = p.Y(P.Buffs) + p.Height(P.Buffs), globe = s.H - 130f * s.Unit;
            if (all) Assert.That(bottom, Is.EqualTo(s.H - 40f * s.Unit).Within(.01f));
            else
            {
                Assert.That((p.Columns(P.Buffs), p.Rows(P.Buffs)), Is.EqualTo((3, 2)));
                Assert.That((p.Y(P.Buffs) + bottom) / 2, Is.EqualTo(globe).Within(1f), "level with the globe's middle");
                Assert.That(Overlap(p, P.Buffs, P.Portrait), Is.False, "the portrait lies on the buffs");
                if (s.L > 0 && s.Side == 0) Assert.That(p.Y(P.Notice) + p.Height(P.Notice) <= (s.H - s.L) / 2f || p.Y(P.Notice) >= (s.H + s.L) / 2f, "the notices' handle lies on the camera");
            }
            for (var b = TouchButton.Slot1; b < TouchButton.Cancel; b++) if (l.Radius(b) > 0f) Assert.That(Meets(p, P.Buffs, l, b), Is.False, $"under {b}");
            Assert.That(Overlap(p, P.Buffs, P.StatBar), Is.False);
        }
    }

    /// <summary>The compact controls with the largest interface each screen takes: the party is in the safe area and under no button with
    /// the menu closed and open, and so is the portrait, which comes with the menu.</summary>
    [Test]
    public void A_large_interface_keeps_the_party_and_the_portrait_off_the_buttons([ValueSource(nameof(Tight))] Screen s, [Values] bool left, [Values] bool byStick)
    {
        float u = s.Unit;
        var l = new TouchLayout();
        l.Resolve(s.W, s.H, s.Dpi, s.Size, left, s.L, 0, s.R, 0, new TouchFloor(u, byStick, s.Side, 268f, 210f), compact: true);
        var p = new TouchHudPlaces();
        foreach (bool menu in new[] { false, true, false })
        {
            p.Clear();
            if (!menu) p.Set(P.BossBar, s.W / 2 - 372 * u, 40 * u, 744 * u, 100 * u);
            p.Set(P.StatBar, s.W / 2 - 83.5f * u, s.H - 230.5f * u, 169.6f * u, 200 * u);
            p.Set(P.Minimap, s.W - 268 * u, 0, 268 * u, 180 * u);
            p.Set(P.Party, 3.3f * u, 69.3f * u, 256 * u, 224 * u);
            float icon = MathF.Round(MathF.Max(40f * u, 4.6f * l.PxPerMm)), cell = TouchMenu.Cell(u, l.PxPerMm), row = 66f * TouchMenu.Scale(u, l.PxPerMm) * u, above = row * 60f / 66f;
            p.SetGrid(P.Buffs, icon, icon * 1.05f, 6, 3, 2);
            p.Set(P.CastBar, s.W / 2 - 194 * u, s.H - 331 * u, 388 * u, 44 * u);
            if (menu)
            {
                p.Set(P.Navigator, s.W - 375 * u, 0, 89 * u, 120 * u);
                p.Set(P.MenuRow, s.W - 6 * u - 6 * cell, s.H - 40 * u - row, 6 * cell, row);
                p.Set(P.MenuIcons, s.W - 6 * u - 6 * cell, s.H - 40 * u - above, 6 * cell, above);
                p.Set(P.Portrait, s.W - 466 * u, s.H - 162 * u, 116 * u, 121 * u);
            }
            p.Resolve(l, u);
            foreach (var part in menu ? new[] { P.Party, P.Portrait } : new[] { P.Party })
            {
                string at = $"{part}, menu {menu}: {p.X(part)}, {p.Y(part)}, {p.Width(part)} x {p.Height(part)}";
                Assert.That(p.HasPlace(part), at);
                Assert.That(p.X(part) >= s.L && p.X(part) + p.Width(part) <= s.W - s.R, $"{at} is outside the safe area");
                for (var b = TouchButton.Slot1; b < TouchButton.Cancel; b++) if (l.Radius(b) > 0f) Assert.That(Meets(p, part, l, b), Is.False, $"{at} is under {b}");
                foreach (var other in new[] { P.StatBar, P.Minimap, P.Buffs, P.MenuRow, P.MenuIcons, P.Navigator, P.CastBar }) Assert.That(Overlap(p, part, other), Is.False, $"{at} is on {other}");
            }
            if (!menu) continue;
            Assert.That(Overlap(p, P.Party, P.Portrait), Is.False);
            // the icon whose place the menu's button has stands alone over the outermost one
            float outer = left ? p.X(P.MenuIcons) + p.Width(P.MenuIcons) - cell : p.X(P.MenuIcons), top = p.Y(P.MenuIcons) - above;
            Assert.That(!byStick || p.X(P.Portrait) >= outer + cell || p.X(P.Portrait) + p.Width(P.Portrait) <= outer || p.Y(P.Portrait) >= top + above || p.Y(P.Portrait) + p.Height(P.Portrait) <= top,
                $"the portrait at {p.X(P.Portrait)}, {p.Y(P.Portrait)} is on the seventh icon at {outer}, {top}");
        }
    }
    static readonly Screen[] Tight =
    {
        new("3120x1440 at 200 %, inset left", 3120, 1440, 512, 2f, L: 145),
        new("3120x1440 at 200 %, inset right", 3120, 1440, 512, 2f, R: 145),
        new("3120x1440 at 150 %, inset left", 3120, 1440, 512, 1.5f, L: 145),
        new("2400x1080 at 150 %, inset left", 2400, 1080, 405, 1.5f, L: 100),
        new("2400x1080 at 150 %, inset right", 2400, 1080, 405, 1.5f, R: 100),
        new("1920x1080 at 150 %", 1920, 1080, 339, 1.5f),
        new("1920x1080", 1920, 1080, 339, 1f),
    };

    /// <summary>A part whose rows are all taken says so: at home it would be under the buttons.</summary>
    [Test]
    public void A_part_without_a_free_row_has_no_place()
    {
        var (l, p) = Place(Wide, false);
        Assert.That(p.HasPlace(P.Quests));
        p.Clear();
        p.Set(P.BossBar, 0, 0, 1920, 1080);
        p.Set(P.Quests, 1500, 329, 298, 400);
        p.Resolve(l, 1f);
        Assert.That(p.HasPlace(P.Quests), Is.False);
    }

    /// <summary>The compact controls put such a part away: what comes after it goes where it would without it.</summary>
    [Test]
    public void A_part_that_is_put_away_blocks_no_other_one()
    {
        var s = Tight[^1];
        var l = new TouchLayout();
        l.Resolve(s.W, s.H, s.Dpi, s.Size, false, 0, 0, 0, 0, new TouchFloor(1f, true, 0f, 268f, 210f), compact: true);
        (bool, float, float) Notice(bool quests)
        {
            var p = new TouchHudPlaces();
            p.Set(P.Minimap, s.W - 268, 0, 268, 180);
            p.Set(P.Notice, 700, 200, 300, 60);
            if (quests) p.Set(P.Quests, 0, 0, s.W, s.H);
            p.Resolve(l, 1f);
            Assert.That(p.HasPlace(P.Quests), Is.False);
            return (p.HasPlace(P.Notice), p.X(P.Notice), p.Y(P.Notice));
        }
        var alone = Notice(false);
        Assert.That(alone.Item1);
        Assert.That(Notice(true), Is.EqualTo(alone));
    }

    /// <summary>With the compact controls no window of text stands on the player's character: it goes elsewhere, is cut down to the
    /// room over it, or goes away.</summary>
    [Test]
    public void No_compact_part_stands_on_the_players_character([ValueSource(nameof(Tight))] Screen s, [Values] bool left, [Values] bool boss, [Values(60f, 330f)] float panel)
    {
        float u = s.Unit;
        var l = new TouchLayout();
        l.Resolve(s.W, s.H, s.Dpi, s.Size, left, s.L, 0, s.R, 0, new TouchFloor(u, true, s.Side, 268f, 210f), compact: true);
        var p = new TouchHudPlaces();
        foreach (bool fight in new[] { false, boss, false })
        {
            p.Clear();
            if (fight) p.Set(P.BossBar, s.W / 2 - 372 * u, 40 * u, 744 * u, 100 * u);
            p.Set(P.StatBar, s.W / 2 - 83.5f * u, s.H - 230.5f * u, 169.6f * u, 200 * u);
            p.Set(P.Minimap, s.W - 268 * u, 0, 268 * u, 180 * u);
            p.Set(P.Party, 3.3f * u, 69.3f * u, 256 * u, 224 * u);
            p.Set(P.CastBar, s.W / 2 - 194 * u, s.H - 331 * u, 388 * u, 44 * u);
            p.Set(P.Chat, 3 * u, s.H - 300 * u, 408 * u, 270 * u);
            p.Set(P.Quests, s.W - 298 * u, 329 * u, 298 * u, (panel + 240) * u, minH: (panel + 60) * u);
            p.Set(P.GroupChat, 3 * u, s.H - 393 * u, 131 * u, 94 * u);
            p.Resolve(l, u);
            float x0 = s.W / 2 - s.H * .035f, x1 = s.W / 2 + s.H * .035f, y0 = s.H * .42f, y1 = s.H * .57f;
            foreach (var part in new[] { P.Chat, P.Quests, P.GroupChat })
            {
                // the gauge of a stance, under the character on a high window
                Assert.That(part != P.GroupChat || !p.HasPlace(part) || p.X(part) >= s.W / 2 + 130 * u || p.X(part) + p.Width(part) <= s.W / 2 - 110 * u || p.Y(part) >= s.H - 322 * u || p.Y(part) + p.Height(part) <= s.H - 394 * u,
                    $"{part} on the gauge, boss {fight}: {p.X(part)}, {p.Y(part)}, {p.Width(part)} x {p.Height(part)}");
                Assert.That(!p.HasPlace(part) || p.X(part) >= x1 || p.X(part) + p.Width(part) <= x0 || p.Y(part) >= y1 || p.Y(part) + p.Height(part) <= y0,
                    $"{part}, boss {fight}: {p.X(part)}, {p.Y(part)}, {p.Width(part)} x {p.Height(part)}");
            }
        }
    }

    static readonly Screen[] Large = Tight.Append(new("2400x1080 at 150 %", 2400, 1080, 405, 1.5f)).Append(new("2400x1080", 2400, 1080, 405, 1f)).ToArray();

    /// <summary>A chat made smaller is moved wherever it stands, also on the very spot of its own place: the scene gives back the size
    /// of a moved part only.</summary>
    [Test]
    public void A_smaller_chat_on_the_spot_of_its_home_is_moved([ValueSource(nameof(Large))] Screen s, [Values] bool left, [Values] bool byStick)
    {
        float u = s.Unit;
        var l = new TouchLayout();
        l.Resolve(s.W, s.H, s.Dpi, s.Size, left, s.L, 0, s.R, 0, new TouchFloor(u, byStick, s.Side, 268f, 210f), compact: true);
        var p = new TouchHudPlaces();
        float x = 3 * u, y = s.H - 300 * u;
        for (int round = 0; round < 2; round++)
        {
            p.Clear();
            p.Set(P.StatBar, s.W / 2 - 83.5f * u, s.H - 230.5f * u, 169.6f * u, 200 * u);
            p.Set(P.Minimap, s.W - 268 * u, 0, 268 * u, 180 * u);
            p.Set(P.Party, 3.3f * u, 69.3f * u, 256 * u, 224 * u);
            p.Set(P.CastBar, s.W / 2 - 194 * u, s.H - 331 * u, 388 * u, 44 * u);
            p.Set(P.Chat, x, y, 408 * u, 270 * u);
            p.Resolve(l, u);
            if (!p.HasPlace(P.Chat) || p.Scale(P.Chat) == 1f) return;
            if (round == 1) Assert.That((p.X(P.Chat), p.Y(P.Chat)), Is.EqualTo((x, y)), "the test's chat is not on its home");
            Assert.That(p.Moved(P.Chat));
            (x, y) = (p.X(P.Chat), p.Y(P.Chat));
        }
    }

    /// <summary>The original's chat window beside the compact controls is clear of a field's timer and of a stance's gauge, on both
    /// hands. A large interface makes it smaller for that, one of the usual size does not; a second round changes nothing.</summary>
    [Test]
    public void The_chat_window_keeps_clear_of_the_timer_and_the_gauge([ValueSource(nameof(Large))] Screen s, [Values] bool left, [Values] bool byStick)
    {
        float u = s.Unit;
        var l = new TouchLayout();
        l.Resolve(s.W, s.H, s.Dpi, s.Size, left, s.L, 0, s.R, 0, new TouchFloor(u, byStick, s.Side, 268f, 210f), compact: true);
        var p = new TouchHudPlaces();
        (float, float, float, float) first = default;
        for (int round = 0; round < 3; round++)
        {
            p.Clear();
            p.Set(P.StatBar, s.W / 2 - 83.5f * u, s.H - 230.5f * u, 169.6f * u, 200 * u);
            p.Set(P.Minimap, s.W - 268 * u, 0, 268 * u, 180 * u);
            p.Set(P.Party, 3.3f * u, 69.3f * u, 256 * u, 224 * u);
            p.Set(P.CastBar, s.W / 2 - 194 * u, s.H - 331 * u, 388 * u, 44 * u);
            p.Set(P.Chat, 3 * u, s.H - 300 * u, 408 * u, 270 * u);
            p.Resolve(l, u);
            // a very large interface has no room for it at all with some hands: it is put away
            Assert.That(p.HasPlace(P.Chat) || u > 1f && !(s.W == 2400 && byStick));
            if (!p.HasPlace(P.Chat)) return;
            Assert.That(p.Scale(P.Chat), u > 1f ? Is.InRange(.75f, 1f) : Is.EqualTo(1f));
            Assert.That(p.Width(P.Chat), Is.EqualTo(408 * u * p.Scale(P.Chat)).Within(.1f));
            float x0 = p.X(P.Chat), y0 = p.Y(P.Chat), x1 = x0 + p.Width(P.Chat), y1 = y0 + p.Height(P.Chat);
            Assert.That(x0 >= s.W / 2 + 129 * u || x1 <= s.W / 2 - 136 * u || y0 >= 262 * u || y1 <= 183 * u, "on the timer");
            Assert.That(x0 >= s.W / 2 + 130 * u || x1 <= s.W / 2 - 110 * u || y0 >= s.H - 322 * u || y1 <= s.H - 394 * u, "on the gauge");
            if (round == 0) first = (x0, y0, x1, y1);
            Assert.That((x0, y0, x1, y1), Is.EqualTo(first));
        }
    }

    /// <summary>With all the buttons shown a large interface on a phone has no room for the chat window in its own size: it is made
    /// smaller for a place clear of them. With the usual size it is not, and further rounds change nothing.</summary>
    [Test]
    public void With_all_buttons_the_chat_is_made_smaller_before_it_lies_under_them([ValueSource(nameof(Large))] Screen s, [Values] bool left,
        [Values] bool byStick, [Values(0, 60, 224)] int partyH)
    {
        var (l, p) = Place(s, left, partyH > 0, byStick: byStick, partyH: partyH, free: true);
        if (s is { W: 2400, Unit: 1.5f, L: 0, R: 0 }) Assert.That(p.HasPlace(P.Chat));
        if (s.Unit <= 1.25f) Assert.That((p.HasPlace(P.Chat), p.Scale(P.Chat)), Is.EqualTo((true, 1f)));
        if (!p.HasPlace(P.Chat)) return;       // the other hand's or a cut-out's edge leaves none: at home, as before
        Assert.That(p.Scale(P.Chat), Is.InRange(.7f, 1f));
        Assert.That(p.Width(P.Chat), Is.EqualTo(408 * s.Unit * p.Scale(P.Chat)).Within(.1f));
        var first = (p.X(P.Chat), p.Y(P.Chat), p.Width(P.Chat));
        for (int round = 0; round < 3; round++)
        {
            for (var b = TouchButton.Slot1; b < TouchButton.Cancel; b++) Assert.That(Meets(p, P.Chat, l, b), Is.False, $"{b}");
            foreach (var o in new[] { P.BossBar, P.StatBar, P.Party, P.Minimap, P.MenuRow, P.MenuIcons, P.Buffs, P.Debuffs, P.CastBar, P.Portrait })
                Assert.That(Overlap(p, P.Chat, o), Is.False, $"{o}");
            Round(p, l, s, partyH > 0, partyH: partyH, free: true);
            Assert.That((p.X(P.Chat), p.Y(P.Chat), p.Width(P.Chat)), Is.EqualTo(first));
        }
    }

    /// <summary>A quest to take makes the portrait higher: the smaller chat still has a place, and its old one again after that.</summary>
    [Test]
    public void The_smaller_chat_has_a_place_beside_the_quest_button([Values] bool left, [Values] bool byStick, [Values(0, 60, 224)] int partyH)
    {
        var s = Large.First(x => x is { W: 2400, Unit: 1.5f, L: 0, R: 0 });
        var (l, p) = Place(s, left, partyH > 0, byStick: byStick, partyH: partyH, free: true);
        for (int round = 0; round < 3; round++)
        {
            Round(p, l, s, partyH > 0, partyH: partyH, free: true, quest: round != 2);
            // a left hand with the menu by the stick and a party has no room beside the higher portrait: only until the button goes
            if (left && byStick && partyH > 0 && round != 2) continue;
            Assert.That(p.HasPlace(P.Chat), $"round {round}");
        }
    }

    /// <summary>The chat made smaller gives way where the quest tracker has a place without it.</summary>
    [Test]
    public void The_smaller_chat_does_not_take_the_trackers_place([Values(3120, 2400)] int width)
    {
        var s = Large.First(x => x.W == width && x.L > 0 && x.Unit == (width == 3120 ? 2f : 1.5f));
        var (l, p) = Place(s, false, party: false, free: true);
        for (int round = 0; round < 3; round++)
        {
            Assert.That(p.HasPlace(P.Quests));
            if (p.HasPlace(P.Chat)) Assert.That(Overlap(p, P.Chat, P.Quests), Is.False);
            Round(p, l, s, false, free: true);
        }
    }

    /// <summary>The icon that stands alone over the compact menu's upper row is under nothing: the notices' handle was on it.</summary>
    [Test]
    public void Nothing_lies_on_the_menus_seventh_icon([ValueSource(nameof(Tight))] Screen s, [Values] bool left, [Values] bool byStick)
    {
        float u = s.Unit;
        var l = new TouchLayout();
        l.Resolve(s.W, s.H, s.Dpi, s.Size, left, s.L, 0, s.R, 0, new TouchFloor(u, byStick, s.Side, 268f, 210f), compact: true);
        var p = new TouchHudPlaces();
        float cell = TouchMenu.Cell(u, l.PxPerMm), row = 66f * TouchMenu.Scale(u, l.PxPerMm) * u, above = row * 60f / 66f;
        for (float y = 0f; y < s.H; y += 60 * u)
        {
            p.Forget();
            p.Clear();
            p.Set(P.StatBar, s.W / 2 - 83.5f * u, s.H - 230.5f * u, 169.6f * u, 200 * u);
            p.Set(P.Minimap, s.W - 268 * u, 0, 268 * u, 180 * u);
            p.Set(P.Party, 3.3f * u, 69.3f * u, 256 * u, 224 * u);
            p.Set(P.MenuRow, s.W - 6 * u - 6 * cell, s.H - 40 * u - row, 6 * cell, row);
            p.Set(P.MenuIcons, s.W - 6 * u - 6 * cell, s.H - 40 * u - above, 6 * cell, above);
            p.SetOuterIcon(cell, 6);
            p.Set(P.Notice, 0, y, 40 * u, 100 * u);
            p.Resolve(l, u);
            if (!p.HasPlace(P.Notice)) continue;
            float x = left ? p.X(P.MenuIcons) + p.Width(P.MenuIcons) - cell : p.X(P.MenuIcons), top = p.Y(P.MenuIcons) - above;
            Assert.That(p.X(P.Notice) >= x + cell || p.X(P.Notice) + p.Width(P.Notice) <= x || p.Y(P.Notice) >= top + above || p.Y(P.Notice) + p.Height(P.Notice) <= top,
                $"the handle from {y} is at {p.Y(P.Notice)}, on the icon at {x}, {top}");
        }
    }

    /// <summary>The kill list of a survival round is at home on the left, or clear of the left-handed buttons.</summary>
    [Test]
    public void The_kill_list_is_under_no_button([ValueSource(nameof(Tight))] Screen s, [Values] bool left, [Values] bool compact)
    {
        float u = s.Unit;
        var l = new TouchLayout();
        l.Resolve(s.W, s.H, s.Dpi, s.Size, left, s.L, 0, s.R, 0, new TouchFloor(u, true, s.Side, 268f, 210f), compact: compact);
        var p = new TouchHudPlaces();
        p.Set(P.StatBar, s.W / 2 - 83.5f * u, s.H - 230.5f * u, 169.6f * u, 200 * u);
        p.Set(P.Minimap, s.W - 268 * u, 0, 268 * u, 180 * u);
        p.Set(P.Party, 3.3f * u, 69.3f * u, 256 * u, 224 * u);
        p.Set(P.KillLog, 4.7f * u, 343 * u, 417 * u, 66 * u);
        p.Resolve(l, u);
        Assert.That(p.HasPlace(P.KillLog));
        for (var b = TouchButton.Slot1; b < TouchButton.Cancel; b++) if (l.Radius(b) > 0f) Assert.That(Meets(p, P.KillLog, l, b), Is.False, $"{b}");
        foreach (var other in new[] { P.Minimap, P.Party, P.StatBar }) Assert.That(Overlap(p, P.KillLog, other), Is.False, $"{other}");
    }

    /// <summary>The strip under the buttons goes above the other one, which stays.</summary>
    [Test]
    public void The_buffs_and_debuffs_share_the_free_side([Values] bool left)
    {
        var (_, p) = Place(Wide, left);
        var (under, free) = left ? (P.Buffs, P.Debuffs) : (P.Debuffs, P.Buffs);
        Assert.That((p.Moved(under), p.Moved(free)), Is.EqualTo((true, false)));
        Assert.That(p.X(under), Is.EqualTo(p.X(free)));
        Assert.That(p.Y(under) + p.Height(under), Is.EqualTo(p.Y(free) - 4f).Within(.01f));
    }

    [Test]
    public void The_left_handed_chat_is_the_mirror_of_the_right_handed_one()
    {
        var (_, right) = Place(Wide, false);
        var (_, left) = Place(Wide, true);
        Assert.That(left.X(P.Chat) + left.Width(P.Chat), Is.EqualTo(1920f - right.X(P.Chat)).Within(.01f));
        Assert.That(left.Y(P.Chat), Is.EqualTo(right.Y(P.Chat)).Within(.01f));
    }

    /// <summary>The icon at the minimap's side waits where it is while the minimap is away.</summary>
    [Test]
    public void The_minimaps_icon_stays_without_the_minimap()
    {
        var s = Screens[1];
        var (l, p) = Place(s, false);
        float at = p.X(P.Navigator);
        Round(p, l, s, mapH: 0f);
        Assert.That((p.X(P.Navigator), p.Moved(P.Navigator)), Is.EqualTo((at, true)));
        Round(p, l, s);
        Assert.That(p.X(P.Navigator), Is.EqualTo(at));
    }

    /// <summary>With no room for the gap a part stands right beside another one, not under a button.</summary>
    [Test]
    public void A_part_does_without_the_gap_before_it_lies_under_a_button()
    {
        var s = Screens[0];
        var (l, p) = Place(s, true);
        float high = p.Y(P.Chat) / s.Unit - 1f;   // the minimap ends a unit above the chat
        p.Forget();
        Round(p, l, s, mapH: high);
        Assert.That(p.Moved(P.Chat), Is.True);
        for (var b = TouchButton.Slot1; b < TouchButton.Cancel; b++) Assert.That(Meets(p, P.Chat, l, b), Is.False, $"{b}");
        Assert.That(Overlap(p, P.Chat, P.Minimap), Is.False);
        float at = p.Y(P.Chat);
        Round(p, l, s, mapH: high);
        Assert.That(p.Y(P.Chat), Is.EqualTo(at), "and keeps the place");
    }

    [Test]
    public void A_part_with_no_free_place_stays_at_home()
    {
        var layout = new TouchLayout();
        layout.Resolve(1920, 1080, 339, 100, false);
        var p = new TouchHudPlaces();
        p.Set(P.Chat, 0, 200, 1500, 850);
        p.Resolve(layout, 1f);
        Assert.That(p.Moved(P.Chat), Is.False);
        Assert.That((p.X(P.Chat), p.Y(P.Chat)), Is.EqualTo((0f, 200f)));
    }

    [Test]
    public void A_part_that_does_not_show_has_no_place_and_keeps_none_from_the_others()
    {
        var layout = new TouchLayout();
        layout.Resolve(1920, 1080, 339, 100, false);
        var p = new TouchHudPlaces();
        p.Set(P.Quests, 1621, 329, 298, 541, minH: 331);
        p.Resolve(layout, 1f);
        Assert.That(p.Moved(P.Chat), Is.False);
        Assert.That(p.X(P.Quests), Is.EqualTo(3f), "the party's place is free");
        p.Clear();
        p.Resolve(layout, 1f);
        Assert.That(p.Moved(P.Quests), Is.False);
    }

    [Test]
    public void Resolving_allocates_nothing([Values] bool free)
    {
        var (l, p) = Place(Screens[0], false, byStick: true, free: free);
        p.Resolve(l, 1.5f);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100; i++) p.Resolve(l, 1.5f);
        Assert.That(GC.GetAllocatedBytesForCurrentThread() - before, Is.Zero);
    }
}

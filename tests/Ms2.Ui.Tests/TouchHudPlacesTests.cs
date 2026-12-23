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
    /// <summary>A screen: its size in pixels, its density, the interface's scale and the insets left and right.</summary>
    public sealed record Screen(string Name, float W, float H, float Dpi, float Unit, float L = 0, float R = 0, int Size = 100)
    {
        public override string ToString() => Name;
    }

    static readonly Screen[] Screens =
    {
        new("3120x1440 at 150 %, inset left", 3120, 1440, 512, 1.5f, L: 145),
        new("3120x1440 at 150 %, inset right", 3120, 1440, 512, 1.5f, R: 145),
        new("3120x1440 at 150 %, a lower density", 3120, 1440, 420, 1.5f, L: 145),
        new("2400x1080", 2400, 1080, 405, 1f),
        new("1920x1080", 1920, 1080, 339, 1f),
        new("1280x720", 1280, 720, 226, .697f),
        new("2560x1600, 10 inch", 2560, 1600, 302, 1f),
    };

    static readonly P[] Moves = Enumerable.Range((int)TouchHudPlaces.FirstPlaced, TouchHudPlaces.Parts - (int)TouchHudPlaces.FirstPlaced)
        .Select(i => (P)i).ToArray();

    const float Bars = 226f, Row = 105f;   // the tracker's mission panel with its bar, and one quest

    static (TouchLayout, TouchHudPlaces) Place(Screen s, bool left, bool party = true, float mission = Bars)
    {
        var layout = new TouchLayout();
        layout.Resolve(s.W, s.H, s.Dpi, s.Size, left, s.L, 0, s.R, 0, 106f * s.Unit);
        var p = new TouchHudPlaces();
        Round(p, layout, s, party, mission);
        return (layout, p);
    }

    /// <summary>One placing round: every part is measured and placed again.</summary>
    static void Round(TouchHudPlaces p, TouchLayout layout, Screen s, bool party = true, float mission = Bars, bool boss = true, float partyH = 224f, float mapH = 311f)
    {
        float u = s.Unit;
        void Set(P part, float x, float y, float w, float h, float min = 0) => p.Set(part, x, y, w * u, h * u, min * u);
        p.Clear();
        if (boss) Set(P.BossBar, s.W / 2 - 372 * u, 40 * u, 744, 100);
        Set(P.StatBar, s.W / 2 - 69 * u, s.H - 230 * u, 140, 200);
        Set(P.Buffs, s.W / 2 - 395 * u, s.H - 242 * u, 292, 40);
        Set(P.Debuffs, s.W / 2 + 72 * u, s.H - 242 * u, 292, 40);
        if (party) Set(P.Party, 3 * u, 69 * u, 256, partyH);
        if (mapH > 0f) Set(P.Minimap, s.W - 297 * u, 0, 298, mapH);
        Set(P.Navigator, s.W - 375 * u, 0, 89, 120);
        Set(P.Chat, 0, s.H - 306 * u, 408, 270);
        float tracker = mission + 3 * Row;
        Set(P.Quests, s.W - 299 * u, 329 * u, 298, tracker, mission + Row);
        Set(P.GroupChat, 0, s.H - 393 * u, 131, 94);
        Set(P.Notice, 0, s.H / 2 - 50 * u, 40, 100);
        Set(P.MenuRow, s.W - 345 * u, s.H - 106 * u, 341, 66);
        Set(P.MenuIcons, s.W - 226 * u, s.H - 180 * u, 224, 120);
        Set(P.Portrait, s.W - 466 * u, s.H - 162 * u, 111, 121);
        Set(P.CastBar, s.W / 2 - 195 * u, s.H - 331 * u, 390, 44);
        Set(P.KillCount, s.W - 681 * u, s.H * .525f, 384, 114);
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
    public void No_part_lies_under_a_button_or_on_another_part([ValueSource(nameof(Screens))] Screen s, [Values] bool left, [Values] bool party)
    {
        var (l, p) = Place(s, left, party);
        foreach (var part in Moves)
        {
            if (left && part == P.MenuIcons) continue;   // the menu's corner has the stick then, which starts there on a drag
            for (var b = TouchButton.Slot1; b < TouchButton.Cancel; b++)
                Assert.That(Meets(p, part, l, b), Is.False, $"{part} at {p.X(part):0},{p.Y(part):0} meets {b}");
            for (var o = P.BossBar; (int)o < TouchHudPlaces.Parts; o++)
                if (o != part && !(left && o == P.MenuIcons) && !(part is P.Minimap or P.Navigator && o is P.Minimap or P.Navigator))
                    Assert.That(Overlap(p, part, o), Is.False, $"{part} at {p.X(part):0},{p.Y(part):0} lies on {o} at {p.X(o):0},{p.Y(o):0}");
        }
    }

    [Test]
    public void The_moved_parts_are_in_the_safe_area([ValueSource(nameof(Screens))] Screen s, [Values] bool left)
    {
        var (_, p) = Place(s, left);
        foreach (var part in new[] { P.Party, P.Minimap, P.Navigator, P.Chat, P.Quests, P.GroupChat, P.MenuIcons })
        {
            if (part == P.MenuIcons && left) continue;
            Assert.That(p.X(part), Is.GreaterThanOrEqualTo(s.L - 1f), $"{part}");
            Assert.That(p.X(part) + p.Width(part), Is.LessThanOrEqualTo(s.W - s.R + s.Unit + .01f), $"{part}");   // the minimap's frame ends a unit outside in the client too
        }
    }

    [Test]
    public void A_phone_moves_the_quest_tracker_and_leaves_room_for_a_quest([ValueSource(nameof(Screens))] Screen s, [Values] bool left)
    {
        var (l, p) = Place(s, left);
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
        Assert.That(p.Y(P.Quests), Is.EqualTo((boss ? 145f : mission && s.Name == "2400x1080" ? 48f : 69f) * s.Unit).Within(.01f),
            "level with the party or under the boss bar; higher where the panel and one quest do not fit above the chat");
    }

    /// <summary>What stands in one column has one edge, in the safe area as without insets.</summary>
    [Test]
    public void The_columns_have_one_edge([ValueSource(nameof(Screens))] Screen s)
    {
        var (_, p) = Place(s, false);
        Assert.That(p.X(P.Party), Is.EqualTo(s.L + 3f * s.Unit).Within(.01f));
        Assert.That(p.X(P.Chat), Is.EqualTo(p.X(P.Party)).Within(.01f), "chat and party");
        Assert.That(p.X(P.Minimap) + p.Width(P.Minimap), Is.EqualTo(s.W - s.R + s.Unit).Within(.01f));
        Assert.That(p.X(P.MenuIcons) + p.Width(P.MenuIcons), Is.EqualTo(s.W - s.R).Within(.01f), "the icons under the minimap");
        Assert.That(p.X(P.Minimap) - p.X(P.Navigator), Is.EqualTo(78f * s.Unit).Within(.01f), "the icon at the minimap's side goes with it");
        if (s is { L: 0, R: 0 }) Assert.That((p.Moved(P.Party), p.Moved(P.Minimap), p.Moved(P.Navigator)), Is.EqualTo((false, false, false)));
    }

    /// <summary>A part the table moves is a gap away from the stick, the buttons and every other part.</summary>
    [Test]
    public void The_moved_parts_keep_a_gap([ValueSource(nameof(Screens))] Screen s, [Values] bool left, [Values] bool party)
    {
        var (l, p) = Place(s, left, party);
        float gap = TouchHudPlaces.Gap * s.Unit - .1f;
        foreach (var part in Moves)
        {
            if (!p.Moved(part) || part is P.Party or P.Minimap or P.Navigator || (left && part == P.MenuIcons)) continue;
            float x0 = p.X(part) - gap, y0 = p.Y(part) - gap, x1 = p.X(part) + p.Width(part) + gap, y1 = p.Y(part) + p.Height(part) + gap;
            for (var o = P.BossBar; (int)o < TouchHudPlaces.Parts; o++)
                if (o != part && p.Width(o) > 0 && !(left && o == P.MenuIcons))
                    Assert.That(x0 < p.X(o) + p.Width(o) && x1 > p.X(o) && y0 < p.Y(o) + p.Height(o) && y1 > p.Y(o), Is.False, $"{part} and {o}");
            float sx = l.Width - l.PivotPxX, dx = sx - Math.Clamp(sx, x0, x1), dy = l.PivotPxY - Math.Clamp(l.PivotPxY, y0, y1);
            Assert.That(dx * dx + dy * dy, Is.GreaterThanOrEqualTo(l.StickRadius * l.StickRadius - 1f), $"{part} and the stick");
        }
    }

    /// <summary>The party leaves, the boss bar comes and goes: nothing that is still free jumps, and what had to give way does not
    /// jump back. A new field starts from the table again.</summary>
    [Test]
    public void The_parts_do_not_jump_when_others_come_and_go([ValueSource(nameof(Screens))] Screen s, [Values] bool left)
    {
        (float, float)[] At(TouchHudPlaces p) => Moves.Where(m => m != P.Party).Select(m => (p.X(m), p.Y(m))).ToArray();
        var layout = new TouchLayout();
        layout.Resolve(s.W, s.H, s.Dpi, s.Size, left, s.L, 0, s.R, 0, 106f * s.Unit);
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
    public void The_kill_combo_is_off_the_buttons([ValueSource(nameof(Screens))] Screen s, [Values] bool left, [Values] bool party)
    {
        var (l, p) = Place(s, left, party);
        for (var b = TouchButton.Slot1; b < TouchButton.Cancel; b++) Assert.That(Meets(p, P.KillCount, l, b), Is.False, $"{b}");
        Assert.That(p.Y(P.KillCount) + p.Height(P.KillCount), Is.LessThan(s.H * .75f));
    }

    /// <summary>A button that comes or goes moves nothing; a new layout does.</summary>
    [Test]
    public void A_button_that_hides_is_no_new_layout()
    {
        var (l, p) = Place(Screens[4], false);
        float x = p.X(P.Quests);
        l.Show(TouchButton.Interact, !l.Shown(TouchButton.Interact));
        Round(p, l, Screens[4], party: false);
        Assert.That(p.X(P.Quests), Is.EqualTo(x));
        l.Resolve(1920, 1080, 339, 100, false, 0, 0, 0, 0, 106f);
        Round(p, l, Screens[4], party: false);
        Assert.That(p.X(P.Quests), Is.EqualTo(3f));
    }

    /// <summary>A raid's party reaches down to the stick: the chat goes beside it, not under the thumb.</summary>
    [Test]
    public void The_chat_is_beside_a_tall_party()
    {
        var s = Screens[4];
        var (l, p) = Place(s, false);
        Round(p, l, s, partyH: 560f);
        Assert.That((p.X(P.Chat), p.Moved(P.Chat)), Is.EqualTo((3f + 256f + 4f, true)));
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

    /// <summary>The strip under the buttons goes above the other one, which stays.</summary>
    [Test]
    public void The_buffs_and_debuffs_share_the_free_side([Values] bool left)
    {
        var (_, p) = Place(Screens[4], left);
        var (under, free) = left ? (P.Buffs, P.Debuffs) : (P.Debuffs, P.Buffs);
        Assert.That((p.Moved(under), p.Moved(free)), Is.EqualTo((true, false)));
        Assert.That(p.X(under), Is.EqualTo(p.X(free)));
        Assert.That(p.Y(under) + p.Height(under), Is.EqualTo(p.Y(free) - 4f).Within(.01f));
    }

    [Test]
    public void The_left_handed_chat_is_the_mirror_of_the_right_handed_one()
    {
        var (_, right) = Place(Screens[4], false);
        var (_, left) = Place(Screens[4], true);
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
    public void Resolving_allocates_nothing()
    {
        var (l, p) = Place(Screens[0], false);
        p.Resolve(l, 1.5f);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100; i++) p.Resolve(l, 1.5f);
        Assert.That(GC.GetAllocatedBytesForCurrentThread() - before, Is.Zero);
    }
}

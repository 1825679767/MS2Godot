using System;
using Ms2.Formats.Options;

namespace Ms2.Ui.Touch;

/// <summary>What the table of places names: first the things a place is measured from, then the HUD parts it moves
/// (<see cref="TouchHudPlaces.Order"/> is the order they are placed in).</summary>
public enum TouchHudPart : sbyte
{
    /// <summary>The part's own place without the touch controls.</summary>
    Home,
    /// <summary>That place, pushed out of the safe area's insets: at home where there are none.</summary>
    Safe,
    /// <summary>The part's own place on the window's other side, as far from that edge.</summary>
    Across,
    /// <summary>The window without the safe area's insets.</summary>
    Screen,
    /// <summary>The stick at rest.</summary>
    Stick,
    /// <summary>The box round all buttons.</summary>
    Buttons,
    BigButton, Slot2,
    BossBar, StatBar,
    /// <summary>The menu's bottom row of icons; <see cref="MenuIcons"/> are the ones above it.</summary>
    MenuRow,
    Party, Minimap,
    /// <summary>The level-up package's icon, at the minimap's side: goes where that goes.</summary>
    Navigator,
    /// <summary>The two strips of icons beside the health globe.</summary>
    Buffs, Debuffs,
    Chat, Quests, GroupChat, Notice, MenuIcons, Portrait, CastBar,
    /// <summary>The compact parts a phone has in place of the party, the tracker and the chat: a strip with one quest or the party's
    /// first line, that opens downward; one line of chat with its button; and the last lines of the chat, which fade.</summary>
    QuestStrip, ChatLine, ChatText,
    /// <summary>The round button an npc's side popup folds into, at the left edge: the popup slides out of it.</summary>
    SidePopup,
    /// <summary>The counts and the list of kills of a survival round, at the left edge.</summary>
    KillLog,
    /// <summary>The kill combo: comes and goes in a fight, so it moves nothing else.</summary>
    KillCount,
    /// <summary>The buttons of a field event's entrance, which the client has in the skill buttons' corner. Last: they come in the
    /// middle of a fight and move nothing, not even the combo.</summary>
    EventEntrance,
}

/// <summary>The class of screen a place is for: a phone's short side is under <see cref="TouchOptions.PhoneShortSideMm"/>.</summary>
public enum TouchScreen : byte { Any, Phone, Tablet }

/// <summary>What the left-handed layout does with a place: nothing, or mirrors it with the stick and the buttons.</summary>
public enum TouchSide : byte { Fixed, Follows }

/// <summary>The layouts a place is for: every condition named must hold.</summary>
[Flags]
public enum TouchWhen : ushort
{
    Always = 0,
    RightHanded = 1, LeftHanded = 2,
    /// <summary>The menu's icons have the stick's corner, or the skill buttons'.</summary>
    MenuByStick = 4, MenuBySkills = 8,
    /// <summary>The buffs and debuffs are rows of icons of a free shape (<see cref="TouchHudPlaces.SetGrid"/>), or the movie's own.</summary>
    FreeBuffs = 16, MovieBuffs = 32,
    /// <summary>The place is the part's even where something else is: nothing is asked about it.</summary>
    Held = 64,
    /// <summary>The compact controls: one shape holds the buffs and the debuffs.</summary>
    Compact = 128,
    /// <summary>That shape shows every one of them (<see cref="TouchHudPlaces.AllBuffs"/>).</summary>
    AllBuffs = 256,
}

/// <summary>One axis of a place: the point <paramref name="At"/> along the anchor (0 left or top, 1 right or bottom), which the point
/// <paramref name="Own"/> along the part comes to, <paramref name="Offset"/> stage units further.</summary>
public readonly record struct TouchAnchor(TouchHudPart Part, float At, float Own, float Offset);

/// <summary>One place of a HUD part, as data.</summary>
public readonly record struct TouchHudPlace(TouchHudPart Part, TouchScreen Screen, TouchSide Side, TouchAnchor X, TouchAnchor Y,
    TouchWhen When = TouchWhen.Always);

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
    public const int Parts = (int)TouchHudPart.EventEntrance + 1;
    public const TouchHudPart FirstPlaced = TouchHudPart.MenuRow;
    /// <summary>The room between two parts, and between a part and a button, in stage units.</summary>
    public const float Gap = 3f;
    /// <summary>The side popup's button reaches this far out of the screen at home; its box starts at the edge. Away from the edge
    /// that piece shows, so its row leaves room for it.</summary>
    public const float SidePopupOutside = 22f;
    /// <summary>The menu's row of icons and the buffs end on one line.</summary>
    const float FootLine = TouchMenu.Foot;

    static TouchAnchor A(TouchHudPart part, float at, float own, float offset = 0f) => new(part, at, own, offset);
    static readonly TouchAnchor Stay = A(TouchHudPart.Home, 0f, 0f), Safe = A(TouchHudPart.Safe, 0f, 0f), Across = A(TouchHudPart.Across, 0f, 0f);

    /// <summary>The standard table.</summary>
    public static readonly TouchHudPlace[] Default = [.. Default1(), .. Default2(), .. Default3()];

    // Default in 3 parts: one method with all of it has a stack frame Mono on ARM64 may not handle (docs/stack-frames.md)
    static TouchHudPlace[] Default1() => new TouchHudPlace[]
    {
        // the menu's bottom row: in the stick's corner or the skill buttons', at the window's edge as in the original; the icons above
        // it are always in the stick's corner, where a drag that starts on them is the stick's: on the row, or in its place
        new(TouchHudPart.MenuRow, TouchScreen.Any, TouchSide.Fixed, Stay, Stay, TouchWhen.Held | TouchWhen.LeftHanded | TouchWhen.MenuByStick),
        new(TouchHudPart.MenuRow, TouchScreen.Any, TouchSide.Fixed, Stay, Stay, TouchWhen.Held | TouchWhen.RightHanded | TouchWhen.MenuBySkills),
        new(TouchHudPart.MenuRow, TouchScreen.Any, TouchSide.Fixed, Across, Stay, TouchWhen.Held),
        new(TouchHudPart.MenuIcons, TouchScreen.Any, TouchSide.Fixed, Stay, A(TouchHudPart.MenuRow, 0f, 1f), TouchWhen.Held | TouchWhen.LeftHanded | TouchWhen.MenuByStick),
        new(TouchHudPart.MenuIcons, TouchScreen.Any, TouchSide.Fixed, Across, A(TouchHudPart.MenuRow, 0f, 1f), TouchWhen.Held | TouchWhen.MenuByStick),
        new(TouchHudPart.MenuIcons, TouchScreen.Any, TouchSide.Fixed, Stay, A(TouchHudPart.MenuRow, 1f, 1f), TouchWhen.Held | TouchWhen.LeftHanded),
        new(TouchHudPart.MenuIcons, TouchScreen.Any, TouchSide.Fixed, Across, A(TouchHudPart.MenuRow, 1f, 1f), TouchWhen.Held),

        // the compact quests and party: the top left corner, under the row of the clock; under the boss bar where a large interface
        // has that reach into the corner, with room for the list's page buttons, which take a touch from above the panel's top on
        new(TouchHudPart.QuestStrip, TouchScreen.Any, TouchSide.Fixed, A(TouchHudPart.Screen, 0f, 0f, 3f), A(TouchHudPart.Screen, 0f, 0f, 48f)),
        new(TouchHudPart.QuestStrip, TouchScreen.Any, TouchSide.Fixed, A(TouchHudPart.Screen, 0f, 0f, 3f), A(TouchHudPart.Screen, 0f, 0f, 151f)),
        // the line of chat: under the minimap; with the menu under the skill buttons these reach up to that, so it is over the stick;
        // a large interface has room for it at the minimap's side only
        new(TouchHudPart.ChatLine, TouchScreen.Any, TouchSide.Fixed, A(TouchHudPart.Screen, 1f, 1f, -3f), A(TouchHudPart.Minimap, 1f, 0f, 3f)),
        new(TouchHudPart.ChatLine, TouchScreen.Any, TouchSide.Fixed, A(TouchHudPart.Screen, 0f, 0f, 3f), A(TouchHudPart.Stick, 0f, 1f, -3f), TouchWhen.RightHanded | TouchWhen.MenuBySkills),
        new(TouchHudPart.ChatLine, TouchScreen.Any, TouchSide.Fixed, A(TouchHudPart.Minimap, 0f, 1f, -3f), A(TouchHudPart.Navigator, 1f, 0f, 3f)),
        new(TouchHudPart.ChatLine, TouchScreen.Any, TouchSide.Fixed, A(TouchHudPart.Minimap, 0f, 1f, -3f), A(TouchHudPart.Screen, 0f, 0f, 145f)),
        new(TouchHudPart.ChatLine, TouchScreen.Any, TouchSide.Fixed, A(TouchHudPart.Screen, 1f, 1f, -3f), A(TouchHudPart.Screen, 0f, 0f, TouchLayout.MapBottom + 3f)),
        // its last lines: over the menu's icons, beside the stick
        new(TouchHudPart.ChatText, TouchScreen.Any, TouchSide.Follows, A(TouchHudPart.Stick, 1f, 0f, 4f), A(TouchHudPart.MenuIcons, 0f, 1f, -3f)),
        new(TouchHudPart.ChatText, TouchScreen.Any, TouchSide.Follows, A(TouchHudPart.Stick, 1f, 0f, 4f), A(TouchHudPart.Stick, .5f, 1f)),
        new(TouchHudPart.ChatText, TouchScreen.Any, TouchSide.Follows, A(TouchHudPart.Stick, 1f, 0f, 4f), A(TouchHudPart.CastBar, 0f, 1f, -4f)),
        new(TouchHudPart.ChatText, TouchScreen.Any, TouchSide.Follows, A(TouchHudPart.Stick, 1f, 0f, 4f), A(TouchHudPart.Buffs, 0f, 1f, -4f)),

        // the party and the minimap: at home, but not under a camera or a round corner; a party the player left where a thumb is now
        // goes to the client's own place
        new(TouchHudPart.Party, TouchScreen.Any, TouchSide.Fixed, Safe, Safe),
        new(TouchHudPart.Party, TouchScreen.Any, TouchSide.Fixed, A(TouchHudPart.Screen, 0f, 0f, 3f), A(TouchHudPart.Screen, 0f, 0f, 69f)),
        // one too long for the buttons under it (a raid's, for the left hand) goes beside the stick, under the boss bar
        new(TouchHudPart.Party, TouchScreen.Any, TouchSide.Follows, A(TouchHudPart.Stick, 1f, 0f, 4f), A(TouchHudPart.Screen, 0f, 0f, 145f), TouchWhen.LeftHanded),
        // the compact controls have no row of the clock until the menu opens (it takes the party's place then, OnClockRow)
        new(TouchHudPart.Party, TouchScreen.Any, TouchSide.Fixed, A(TouchHudPart.Screen, 0f, 0f, 3f), A(TouchHudPart.Screen, 0f, 0f, 3f), TouchWhen.LeftHanded | TouchWhen.Compact),
        new(TouchHudPart.Minimap, TouchScreen.Any, TouchSide.Fixed, Safe, Safe),

        // the compact controls have both in one shape, level with the health globe's middle
        new(TouchHudPart.Buffs, TouchScreen.Any, TouchSide.Follows, A(TouchHudPart.StatBar, 0f, 1f, -6f), A(TouchHudPart.Screen, 1f, 1f, -FootLine), TouchWhen.FreeBuffs | TouchWhen.Compact | TouchWhen.AllBuffs),
        new(TouchHudPart.Buffs, TouchScreen.Any, TouchSide.Follows, A(TouchHudPart.StatBar, 0f, 1f, -6f), A(TouchHudPart.StatBar, .5f, .5f), TouchWhen.FreeBuffs | TouchWhen.Compact),
        // the buffs and debuffs: beside the health globe, on the menu row's line and growing outward, the buffs on the stick's side,
        // which has more room; on a screen too narrow for that over the globe, or over the other one
        new(TouchHudPart.Buffs, TouchScreen.Any, TouchSide.Follows, A(TouchHudPart.StatBar, 0f, 1f, -4f), A(TouchHudPart.Screen, 1f, 1f, -FootLine), TouchWhen.FreeBuffs),
        new(TouchHudPart.Buffs, TouchScreen.Any, TouchSide.Follows, A(TouchHudPart.StatBar, 1f, 1f), A(TouchHudPart.StatBar, 0f, 1f, -4f), TouchWhen.FreeBuffs),
        new(TouchHudPart.Debuffs, TouchScreen.Any, TouchSide.Follows, A(TouchHudPart.StatBar, 1f, 0f, 4f), A(TouchHudPart.Screen, 1f, 1f, -FootLine), TouchWhen.FreeBuffs),
        new(TouchHudPart.Debuffs, TouchScreen.Any, TouchSide.Follows, A(TouchHudPart.StatBar, 0f, 0f), A(TouchHudPart.StatBar, 0f, 1f, -4f), TouchWhen.FreeBuffs),
        new(TouchHudPart.Debuffs, TouchScreen.Any, TouchSide.Follows, A(TouchHudPart.StatBar, 0f, 0f), A(TouchHudPart.Buffs, 0f, 1f, -4f), TouchWhen.FreeBuffs),
        // the movie's own strips: the one on the buttons' side has them over it, so it goes above the other one
        new(TouchHudPart.Buffs, TouchScreen.Any, TouchSide.Fixed, Stay, Stay, TouchWhen.MovieBuffs),
        new(TouchHudPart.Buffs, TouchScreen.Any, TouchSide.Fixed, A(TouchHudPart.Debuffs, 0f, 0f), A(TouchHudPart.Debuffs, 0f, 1f, -4f), TouchWhen.MovieBuffs),
        new(TouchHudPart.Buffs, TouchScreen.Any, TouchSide.Follows, A(TouchHudPart.MenuIcons, 1f, 0f, 4f), Stay, TouchWhen.MovieBuffs),
        new(TouchHudPart.Debuffs, TouchScreen.Any, TouchSide.Fixed, Stay, Stay, TouchWhen.MovieBuffs),
        new(TouchHudPart.Debuffs, TouchScreen.Any, TouchSide.Follows, A(TouchHudPart.MenuIcons, 1f, 0f, 4f), Stay, TouchWhen.MovieBuffs),
        new(TouchHudPart.Debuffs, TouchScreen.Any, TouchSide.Fixed, A(TouchHudPart.Buffs, 0f, 0f), A(TouchHudPart.Buffs, 0f, 1f, -4f), TouchWhen.MovieBuffs),

        // the chat: beside the stick, over the menu's icons there, level with its middle or over the cast bar; else just above the stick,
        // its edge on the party's, or beside the party; beside a raid's party that has its place; or in the free corner;
        // the compact quests and party take that corner down to the stick: beside them, over the cast bar
        new(TouchHudPart.Chat, TouchScreen.Any, TouchSide.Follows, A(TouchHudPart.Stick, 1f, 0f, 4f), A(TouchHudPart.MenuIcons, 0f, 1f, -4f), TouchWhen.MenuByStick),
    };
    static TouchHudPlace[] Default2() => new TouchHudPlace[]
    {
        new(TouchHudPart.Chat, TouchScreen.Any, TouchSide.Follows, A(TouchHudPart.Stick, 1f, 0f, 4f), A(TouchHudPart.Stick, .5f, 1f), TouchWhen.MenuBySkills),
        new(TouchHudPart.Chat, TouchScreen.Any, TouchSide.Follows, A(TouchHudPart.Stick, 1f, 0f, 4f), A(TouchHudPart.CastBar, 0f, 1f, -4f)),
        new(TouchHudPart.Chat, TouchScreen.Any, TouchSide.Follows, A(TouchHudPart.Screen, 0f, 0f, 3f), A(TouchHudPart.Stick, 0f, 1f, -3f)),
        new(TouchHudPart.Chat, TouchScreen.Any, TouchSide.Fixed, A(TouchHudPart.Party, 1f, 0f, 4f), A(TouchHudPart.Stick, 0f, 1f, -3f), TouchWhen.RightHanded),
        new(TouchHudPart.Chat, TouchScreen.Any, TouchSide.Fixed, A(TouchHudPart.Party, 0f, 1f, -4f), A(TouchHudPart.CastBar, 0f, 1f, -4f), TouchWhen.LeftHanded),
        new(TouchHudPart.Chat, TouchScreen.Any, TouchSide.Fixed, A(TouchHudPart.Screen, 0f, 0f, 3f), A(TouchHudPart.Screen, 0f, 0f, 48f), TouchWhen.LeftHanded),
        new(TouchHudPart.Chat, TouchScreen.Any, TouchSide.Fixed, A(TouchHudPart.QuestStrip, 1f, 0f, 4f), A(TouchHudPart.CastBar, 0f, 1f, -4f), TouchWhen.RightHanded),

        // the quest tracker: a phone has no room beside the buttons, so it goes to the top, beside the party or in its place; with a
        // mission panel too high for that (a large interface on a flat screen), beside the chat
        new(TouchHudPart.Quests, TouchScreen.Tablet, TouchSide.Fixed, Safe, Safe),
        new(TouchHudPart.Quests, TouchScreen.Any, TouchSide.Fixed, A(TouchHudPart.Party, 1f, 0f, 3f), A(TouchHudPart.Party, 0f, 0f)),
        new(TouchHudPart.Quests, TouchScreen.Any, TouchSide.Fixed, A(TouchHudPart.Party, 1f, 0f, 3f), A(TouchHudPart.Screen, 0f, 0f, 48f)),
        new(TouchHudPart.Quests, TouchScreen.Any, TouchSide.Fixed, A(TouchHudPart.Screen, 0f, 0f, 3f), A(TouchHudPart.Screen, 0f, 0f, 48f)),
        new(TouchHudPart.Quests, TouchScreen.Any, TouchSide.Follows, A(TouchHudPart.Chat, 1f, 0f, 4f), A(TouchHudPart.Screen, 0f, 0f, 145f)),

        new(TouchHudPart.Quests, TouchScreen.Any, TouchSide.Fixed, A(TouchHudPart.Party, 0f, 1f, -4f), A(TouchHudPart.Party, 0f, 0f), TouchWhen.LeftHanded),

        // the group chat's tab: on the chat or at its side, or beside the minimap or the tracker
        new(TouchHudPart.GroupChat, TouchScreen.Any, TouchSide.Follows, A(TouchHudPart.Chat, 0f, 0f), A(TouchHudPart.Chat, 0f, 1f, -4f), TouchWhen.MenuByStick),
        new(TouchHudPart.GroupChat, TouchScreen.Any, TouchSide.Follows, A(TouchHudPart.Chat, 1f, 0f, 4f), A(TouchHudPart.Chat, 1f, 1f)),
        new(TouchHudPart.GroupChat, TouchScreen.Any, TouchSide.Follows, A(TouchHudPart.Chat, 1f, 0f, 4f), A(TouchHudPart.Chat, 1f, 0f, 4f)),
        new(TouchHudPart.GroupChat, TouchScreen.Any, TouchSide.Fixed, A(TouchHudPart.Chat, 0f, 1f, -4f), A(TouchHudPart.Chat, 1f, 1f), TouchWhen.LeftHanded),
        new(TouchHudPart.GroupChat, TouchScreen.Any, TouchSide.Fixed, A(TouchHudPart.Minimap, 0f, 1f, -4f), A(TouchHudPart.Minimap, 1f, 1f)),
        new(TouchHudPart.GroupChat, TouchScreen.Any, TouchSide.Follows, A(TouchHudPart.Quests, 1f, 0f, 4f), A(TouchHudPart.Quests, 0f, 0f)),
        new(TouchHudPart.GroupChat, TouchScreen.Any, TouchSide.Fixed, A(TouchHudPart.Quests, 1f, 0f, 4f), A(TouchHudPart.Quests, 0f, 0f), TouchWhen.LeftHanded),
        new(TouchHudPart.GroupChat, TouchScreen.Any, TouchSide.Fixed, A(TouchHudPart.Minimap, 0f, 1f, -4f), A(TouchHudPart.Navigator, 1f, 0f, 4f)),

        // the notices' handle slides its list out of the left edge: only its height may change
        new(TouchHudPart.Notice, TouchScreen.Any, TouchSide.Fixed, Stay, Stay),
        new(TouchHudPart.Notice, TouchScreen.Any, TouchSide.Fixed, Stay, A(TouchHudPart.Party, 1f, 0f, 4f)),
        new(TouchHudPart.Notice, TouchScreen.Any, TouchSide.Fixed, Stay, A(TouchHudPart.Stick, .5f, .5f)),
        new(TouchHudPart.Notice, TouchScreen.Any, TouchSide.Fixed, Stay, A(TouchHudPart.Chat, 1f, 0f, 4f)),
        new(TouchHudPart.Notice, TouchScreen.Any, TouchSide.Fixed, Stay, A(TouchHudPart.Screen, 0f, 0f, 48f)),
        new(TouchHudPart.Notice, TouchScreen.Any, TouchSide.Fixed, Stay, A(TouchHudPart.Quests, 1f, 0f, 4f)),
        new(TouchHudPart.Notice, TouchScreen.Any, TouchSide.Fixed, Stay, A(TouchHudPart.ChatLine, 0f, 1f, -4f)),
        new(TouchHudPart.Notice, TouchScreen.Any, TouchSide.Fixed, Stay, A(TouchHudPart.QuestStrip, 1f, 0f, 4f)),
        new(TouchHudPart.Notice, TouchScreen.Any, TouchSide.Fixed, Stay, A(TouchHudPart.SidePopup, 0f, 1f, -4f)),
        new(TouchHudPart.Notice, TouchScreen.Any, TouchSide.Fixed, Stay, A(TouchHudPart.SidePopup, 1f, 0f, 4f)),

        // the portrait: the menu row's neighbour, as in the original; else beside the stick or the large button, down at the experience
        // bar, where there is room; else at the top, beside what is left of the minimap
        new(TouchHudPart.Portrait, TouchScreen.Any, TouchSide.Follows, A(TouchHudPart.MenuRow, 1f, 0f, 4f), Stay, TouchWhen.MenuByStick),
        new(TouchHudPart.Portrait, TouchScreen.Any, TouchSide.Follows, A(TouchHudPart.Stick, 1f, 0f, 4f), A(TouchHudPart.Screen, 1f, 1f, -31f), TouchWhen.MenuByStick),
        new(TouchHudPart.Portrait, TouchScreen.Any, TouchSide.Fixed, Stay, Stay, TouchWhen.RightHanded | TouchWhen.MenuBySkills),
        new(TouchHudPart.Portrait, TouchScreen.Any, TouchSide.Fixed, Stay, A(TouchHudPart.Screen, 1f, 1f, -31f), TouchWhen.RightHanded | TouchWhen.MenuBySkills),
        new(TouchHudPart.Portrait, TouchScreen.Any, TouchSide.Follows, A(TouchHudPart.MenuRow, 0f, 1f, -4f), Stay, TouchWhen.MenuBySkills),
        new(TouchHudPart.Portrait, TouchScreen.Any, TouchSide.Follows, A(TouchHudPart.BigButton, 0f, 1f, -4f), A(TouchHudPart.Screen, 1f, 1f, -31f), TouchWhen.MenuBySkills),
        new(TouchHudPart.Portrait, TouchScreen.Any, TouchSide.Follows, A(TouchHudPart.Slot2, 0f, 1f, -4f), Stay, TouchWhen.MenuBySkills),
        new(TouchHudPart.Portrait, TouchScreen.Any, TouchSide.Follows, A(TouchHudPart.Buttons, 0f, 1f, -4f), A(TouchHudPart.Screen, 1f, 1f, -31f), TouchWhen.MenuBySkills),
        // over the icons, beside the one that made room for the menu's button: that is a seventh, alone over the first
        new(TouchHudPart.Portrait, TouchScreen.Any, TouchSide.Follows, A(TouchHudPart.MenuIcons, 1f / 6f, 0f, 4f), A(TouchHudPart.MenuIcons, 0f, 1f, -4f), TouchWhen.Compact | TouchWhen.MenuByStick),
        new(TouchHudPart.Portrait, TouchScreen.Any, TouchSide.Fixed, A(TouchHudPart.Navigator, 0f, 1f, -4f), A(TouchHudPart.Screen, 0f, 0f, 3f)),
        new(TouchHudPart.Portrait, TouchScreen.Any, TouchSide.Fixed, A(TouchHudPart.Minimap, 0f, 1f, -4f), A(TouchHudPart.Screen, 0f, 0f, 3f)),

        // the cast bar: with nothing left over the health globe it goes down to that
        new(TouchHudPart.CastBar, TouchScreen.Any, TouchSide.Fixed, A(TouchHudPart.StatBar, .5f, .5f), A(TouchHudPart.StatBar, 0f, 1f, -4f), TouchWhen.FreeBuffs),
        new(TouchHudPart.CastBar, TouchScreen.Any, TouchSide.Fixed, Stay, Stay),
    };
    static TouchHudPlace[] Default3() => new TouchHudPlace[]
    {
        new(TouchHudPart.CastBar, TouchScreen.Any, TouchSide.Fixed, Stay, A(TouchHudPart.Debuffs, 0f, 1f, -4f)),
        new(TouchHudPart.CastBar, TouchScreen.Any, TouchSide.Fixed, Stay, A(TouchHudPart.Buffs, 0f, 1f, -4f)),
        new(TouchHudPart.CastBar, TouchScreen.Any, TouchSide.Follows, A(TouchHudPart.Buttons, 0f, 1f, -4f), Stay),
        new(TouchHudPart.CastBar, TouchScreen.Any, TouchSide.Follows, A(TouchHudPart.Buttons, 0f, 1f, -4f), A(TouchHudPart.Debuffs, 0f, 1f, -4f)),
        new(TouchHudPart.CastBar, TouchScreen.Any, TouchSide.Follows, A(TouchHudPart.Buttons, 0f, 1f, -4f), A(TouchHudPart.Buffs, 0f, 1f, -4f)),

        // the side popup's button: on the menu's icons, or as near to its own height as is free
        new(TouchHudPart.SidePopup, TouchScreen.Any, TouchSide.Fixed, Stay, A(TouchHudPart.MenuIcons, 0f, 1f, -3f), TouchWhen.RightHanded),
        new(TouchHudPart.SidePopup, TouchScreen.Any, TouchSide.Fixed, Stay, Stay),
        new(TouchHudPart.SidePopup, TouchScreen.Any, TouchSide.Fixed, Stay, A(TouchHudPart.MenuIcons, 0f, 1f, -3f)),
        new(TouchHudPart.SidePopup, TouchScreen.Any, TouchSide.Fixed, Stay, A(TouchHudPart.Stick, 0f, 1f, -3f)),
        new(TouchHudPart.SidePopup, TouchScreen.Any, TouchSide.Fixed, Stay, A(TouchHudPart.Chat, 0f, 1f, -4f)),
        new(TouchHudPart.SidePopup, TouchScreen.Any, TouchSide.Fixed, Stay, A(TouchHudPart.GroupChat, 0f, 1f, -4f)),
        new(TouchHudPart.SidePopup, TouchScreen.Any, TouchSide.Fixed, Stay, A(TouchHudPart.Party, 1f, 0f, 4f)),
        new(TouchHudPart.SidePopup, TouchScreen.Any, TouchSide.Fixed, Stay, A(TouchHudPart.Quests, 1f, 0f, 4f)),
        new(TouchHudPart.SidePopup, TouchScreen.Any, TouchSide.Fixed, Stay, A(TouchHudPart.Buttons, 0f, 1f, -4f)),
        new(TouchHudPart.SidePopup, TouchScreen.Any, TouchSide.Fixed, Stay, A(TouchHudPart.Buttons, 0f, 0f)),
        new(TouchHudPart.SidePopup, TouchScreen.Any, TouchSide.Fixed, Stay, A(TouchHudPart.Screen, 0f, 0f, 48f)),
        new(TouchHudPart.SidePopup, TouchScreen.Any, TouchSide.Fixed, A(TouchHudPart.Quests, 1f, 0f, SidePopupOutside + 4f), A(TouchHudPart.Screen, 0f, 0f, 48f)),
        new(TouchHudPart.SidePopup, TouchScreen.Any, TouchSide.Fixed, A(TouchHudPart.QuestStrip, 1f, 0f, SidePopupOutside + 4f), A(TouchHudPart.Screen, 0f, 0f, 48f)),

        // the survival round's list: at home, or clear of the left-handed buttons
        new(TouchHudPart.KillLog, TouchScreen.Any, TouchSide.Fixed, Stay, Stay),
        new(TouchHudPart.KillLog, TouchScreen.Any, TouchSide.Fixed, Across, Stay),
        new(TouchHudPart.KillLog, TouchScreen.Any, TouchSide.Fixed, Across, A(TouchHudPart.Minimap, 1f, 0f, 4f)),
        new(TouchHudPart.KillLog, TouchScreen.Any, TouchSide.Fixed, A(TouchHudPart.Party, 1f, 0f, 4f), A(TouchHudPart.Party, 0f, 0f)),
        new(TouchHudPart.KillLog, TouchScreen.Any, TouchSide.Fixed, A(TouchHudPart.Screen, 0f, 0f, 3f), A(TouchHudPart.Screen, 0f, 0f, 48f)),

        // the kill combo: over the player's head, under the boss bar's place
        new(TouchHudPart.KillCount, TouchScreen.Any, TouchSide.Fixed, Stay, Stay),
        new(TouchHudPart.KillCount, TouchScreen.Any, TouchSide.Fixed, A(TouchHudPart.Screen, .5f, .5f), A(TouchHudPart.Screen, 0f, 0f, 145f)),
        new(TouchHudPart.KillCount, TouchScreen.Any, TouchSide.Follows, A(TouchHudPart.Buttons, 0f, 1f, -4f), A(TouchHudPart.Screen, 0f, 0f, 145f)),
        new(TouchHudPart.KillCount, TouchScreen.Any, TouchSide.Follows, A(TouchHudPart.Quests, 1f, 0f, 4f), A(TouchHudPart.Screen, 0f, 0f, 145f)),
        new(TouchHudPart.KillCount, TouchScreen.Any, TouchSide.Follows, A(TouchHudPart.Quests, 1f, 0f, 4f), A(TouchHudPart.Screen, 0f, 0f, 245f)),
        new(TouchHudPart.KillCount, TouchScreen.Any, TouchSide.Fixed, A(TouchHudPart.Quests, 1f, 0f, 4f), A(TouchHudPart.Screen, 0f, 0f, 145f), TouchWhen.LeftHanded),
        new(TouchHudPart.KillCount, TouchScreen.Any, TouchSide.Fixed, A(TouchHudPart.StatBar, .5f, 1f, -376f), A(TouchHudPart.Screen, 0f, 0f, 48f)),
        new(TouchHudPart.KillCount, TouchScreen.Any, TouchSide.Fixed, A(TouchHudPart.StatBar, .5f, 0f, 376f), A(TouchHudPart.Screen, 0f, 0f, 48f)),
        new(TouchHudPart.KillCount, TouchScreen.Any, TouchSide.Fixed, A(TouchHudPart.Quests, 0f, 1f, -4f), A(TouchHudPart.Screen, 0f, 0f, 145f)),
        new(TouchHudPart.KillCount, TouchScreen.Any, TouchSide.Fixed, A(TouchHudPart.ChatLine, 0f, 1f, -4f), A(TouchHudPart.Screen, 0f, 0f, 145f)),

        // the entrance of a field event: under the line of chat or the minimap; beside the kill combo's place under the boss bar, or
        // under that; and rather on what only shows something than on a skill
        new(TouchHudPart.EventEntrance, TouchScreen.Any, TouchSide.Fixed, Stay, Stay),
        new(TouchHudPart.EventEntrance, TouchScreen.Any, TouchSide.Fixed, A(TouchHudPart.Screen, 1f, 1f, -3f), A(TouchHudPart.ChatLine, 1f, 0f, 4f)),
        new(TouchHudPart.EventEntrance, TouchScreen.Any, TouchSide.Fixed, A(TouchHudPart.Screen, 1f, 1f, -3f), A(TouchHudPart.Minimap, 1f, 0f, 4f)),
        new(TouchHudPart.EventEntrance, TouchScreen.Any, TouchSide.Follows, A(TouchHudPart.Buttons, 0f, 1f, -4f), A(TouchHudPart.Screen, 0f, 0f, 145f)),
        new(TouchHudPart.EventEntrance, TouchScreen.Any, TouchSide.Fixed, A(TouchHudPart.ChatLine, 0f, 1f, -4f), A(TouchHudPart.Screen, 0f, 0f, 145f)),
        new(TouchHudPart.EventEntrance, TouchScreen.Any, TouchSide.Fixed, A(TouchHudPart.Minimap, 0f, 1f, -4f), A(TouchHudPart.Screen, 0f, 0f, 145f)),
        new(TouchHudPart.EventEntrance, TouchScreen.Any, TouchSide.Fixed, A(TouchHudPart.QuestStrip, 1f, 0f, 4f), A(TouchHudPart.Screen, 0f, 0f, 145f)),
        new(TouchHudPart.EventEntrance, TouchScreen.Any, TouchSide.Fixed, A(TouchHudPart.Quests, 1f, 0f, 4f), A(TouchHudPart.Screen, 0f, 0f, 145f)),
        new(TouchHudPart.EventEntrance, TouchScreen.Any, TouchSide.Fixed, A(TouchHudPart.Quests, 0f, 1f, -4f), A(TouchHudPart.Screen, 0f, 0f, 145f)),
        new(TouchHudPart.EventEntrance, TouchScreen.Any, TouchSide.Follows, A(TouchHudPart.Buttons, 0f, 1f, -4f), A(TouchHudPart.KillCount, 1f, 0f, 4f)),
        new(TouchHudPart.EventEntrance, TouchScreen.Any, TouchSide.Fixed, A(TouchHudPart.ChatLine, 0f, 1f, -4f), A(TouchHudPart.KillCount, 1f, 0f, 4f)),
        new(TouchHudPart.EventEntrance, TouchScreen.Any, TouchSide.Fixed, A(TouchHudPart.Minimap, 0f, 1f, -4f), A(TouchHudPart.KillCount, 1f, 0f, 4f)),
        new(TouchHudPart.EventEntrance, TouchScreen.Any, TouchSide.Fixed, A(TouchHudPart.QuestStrip, 1f, 0f, 4f), A(TouchHudPart.KillCount, 1f, 0f, 4f)),
        new(TouchHudPart.EventEntrance, TouchScreen.Any, TouchSide.Fixed, A(TouchHudPart.Quests, 1f, 0f, 4f), A(TouchHudPart.KillCount, 1f, 0f, 4f)),
        new(TouchHudPart.EventEntrance, TouchScreen.Any, TouchSide.Fixed, A(TouchHudPart.Quests, 0f, 1f, -4f), A(TouchHudPart.KillCount, 1f, 0f, 4f)),
        new(TouchHudPart.EventEntrance, TouchScreen.Any, TouchSide.Follows, A(TouchHudPart.Buttons, 0f, 1f, -4f), A(TouchHudPart.Screen, 0f, 0f, 145f), TouchWhen.Held),
    };

    /// <summary>The order the parts are placed in: each keeps clear of the ones before it. The menu's icons have their corner; the
    /// cast bar is over the player's feet before the chat and the quests take the room beside it.</summary>
    public static readonly TouchHudPart[] Order =
    {
        TouchHudPart.MenuRow, TouchHudPart.MenuIcons, TouchHudPart.Minimap, TouchHudPart.Navigator, TouchHudPart.Party,
        TouchHudPart.Portrait, TouchHudPart.Buffs, TouchHudPart.Debuffs, TouchHudPart.CastBar, TouchHudPart.KillLog, TouchHudPart.ChatLine, TouchHudPart.ChatText, TouchHudPart.QuestStrip,
        TouchHudPart.Chat, TouchHudPart.Quests, TouchHudPart.GroupChat, TouchHudPart.SidePopup, TouchHudPart.Notice, TouchHudPart.KillCount,
        TouchHudPart.EventEntrance,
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
        public bool Moved, Homeless;
        public Grid Grid;
        public int Columns, Rows;
    }

    /// <summary>Icons of one size with a step between them, and which shapes they may have.</summary>
    readonly record struct Grid(float Icon, float Step, int Want, int Columns, int Rows);

    /// <summary>The row a part took last, counted from 1, its box then, whether it had to go without the gap, and how much smaller
    /// it was made (<see cref="Scale"/>; 0: not placed that way).</summary>
    struct Kept
    {
        public int Row;
        public float X, Y, W, H, Scale;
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
        (outerCell, outerIndex, outer) = (0f, 0, default);
    }

    /// <summary>The compact menu's button has the place of the bottom row's outermost icon: that one is the last of the icons above, and
    /// may stand alone over them.</summary>
    /// <param name="cell">An icon's width.</param>
    /// <param name="index">How many come before it, from the window's edge and from below.</param>
    public void SetOuterIcon(float cell, int index) => (outerCell, outerIndex) = (cell, index);
    float outerCell;
    int outerIndex;
    Box outer;

    void PlaceOuterIcon()
    {
        ref readonly var icons = ref box[(int)TouchHudPart.MenuIcons];
        outer = default;
        if (outerCell <= 0f || !icons.Shown) return;
        float h = icons.H / TouchMenu.Rows(outerIndex);
        int column = outerIndex % TouchMenu.Columns, row = outerIndex / TouchMenu.Columns;
        outer = new Box { X = MenuOnLeft(TouchHudPart.MenuIcons) ? icons.X + column * outerCell : icons.Right - (column + 1) * outerCell,
            Y = icons.Bottom - (row + 1) * h, W = outerCell, H = h, Shown = true };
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

    /// <summary>A part of our own, with no place in the client's HUD: where no row has room for it its <see cref="Width"/> is 0. With
    /// <paramref name="minH"/> it needs that much and may grow to <paramref name="h"/> (<see cref="Room"/>).</summary>
    public void SetNew(TouchHudPart part, float w, float h, float minH = 0f)
    {
        Set(part, 0f, 0f, w, h, minH);
        placed[(int)part].Homeless = true;
    }

    /// <summary>A part of <paramref name="icon"/> pixels large icons, <paramref name="step"/> from one to the next. It has no home: a
    /// row of the table gives it as few rows as hold <paramref name="want"/> icons, or else the shape that holds the most
    /// (<see cref="Columns"/>, <see cref="Rows"/>; none with no place).</summary>
    public void SetGrid(TouchHudPart part, float icon, float step, int want, int columns, int rows)
    {
        Set(part, 0f, 0f, icon, icon);
        placed[(int)part].Grid = new Grid(icon, step, want, columns, rows);
    }
    public float IconSize(TouchHudPart part) => placed[(int)part].Grid.Icon;
    public int Columns(TouchHudPart part) => placed[(int)part].Columns;
    public int Rows(TouchHudPart part) => placed[(int)part].Rows;
    /// <summary>The part's row runs from the right to the left: outward on that side of what it stands beside.</summary>
    public bool Leftward(TouchHudPart part) => (part == TouchHudPart.Buffs) != layout.Mirrored;

    /// <summary>A row of the table had room for the part. One without stands at home, where a button may be on it.</summary>
    public bool HasPlace(TouchHudPart part) => kept[(int)part].Row > 0;

    /// <summary>The compact controls put these away without a place (at home they would be under the skills); they keep nothing else
    /// out of their home then.</summary>
    public static bool MayGoAway(TouchHudPart part) => part is TouchHudPart.Quests or TouchHudPart.Chat or TouchHudPart.GroupChat or TouchHudPart.Notice;

    /// <summary>The part reaches into the row of the clock at the top.</summary>
    public bool OnClockRow(TouchHudPart part) => box[(int)part].H > 0f && box[(int)part].Y < layout.InsetTop + 48f * unit - .5f;

    /// <summary>The part is not at home.</summary>
    public bool Moved(TouchHudPart part) => placed[(int)part].Moved;
    public float X(TouchHudPart part) => box[(int)part].X;
    public float Y(TouchHudPart part) => box[(int)part].Y;
    public float Width(TouchHudPart part) => box[(int)part].W;
    public float Height(TouchHudPart part) => box[(int)part].H;
    /// <summary>The menu's bottom row, or the icons above it, have the left corner: the icon the client has nearest to the right edge
    /// is then the nearest to the left one.</summary>
    public bool MenuOnLeft(TouchHudPart part) => layout != null && (part == TouchHudPart.MenuRow ? layout.MenuByStick != layout.Mirrored : !layout.Mirrored);
    /// <summary>The free height from the part's top down to the next thing below it, for a part that may be cut down; 0 with no
    /// place found.</summary>
    public float Room(TouchHudPart part) => placed[(int)part].Room;

    /// <summary>Whether a window laid out by <paramref name="layout"/> is a phone's.</summary>
    public static bool IsPhone(TouchLayout layout) => TouchOptions.IsPhone(MathF.Min(layout.Width, layout.Height) / layout.PxPerMm);
    public static bool IsPhone(float width, float height, float dpi) => TouchOptions.IsPhone(MathF.Min(width, height) / TouchLayout.Density(width, height, dpi));

    /// <summary>The room of the open chat window, over whatever is there: from the safe edge on the stick's side to the player's
    /// character, under the row of the clock and above the experience bars.</summary>
    public static (float X, float Y, float W, float H) OpenChat(TouchLayout layout, float unit)
    {
        float edge = layout.Mirrored ? layout.Width - layout.InsetRight : layout.InsetLeft, y = layout.InsetTop + 48f * unit;
        float w = MathF.Abs(layout.Width * .5f - edge) - (Gap + 100f) * unit;
        return (layout.Mirrored ? edge - Gap * unit - w : edge + Gap * unit, y, w, layout.Height - TouchLayout.BarsTop * unit - y);
    }

    /// <summary>Places every part that was <see cref="Set"/>.</summary>
    /// <param name="unit">Window pixels per stage unit.</param>
    public void Resolve(TouchLayout layout, float unit)
    {
        bool shapes = placed[(int)TouchHudPart.Buffs].Grid.Columns > 0;
        if (layout != this.layout || layout.Resolved != resolved || unit != this.unit || shapes != free) Forget();
        (this.layout, resolved, this.unit, free) = (layout, layout.Resolved, unit, shapes);
        bool phone = IsPhone(layout);
        Anchors();
        for (var i = FirstPlaced; (int)i < Parts; i++) box[(int)i].Shown = false;   // nothing keeps clear of a part that has no place yet
        foreach (var part in Order)
        {
            // drawn by us the buffs end where the portrait begins; the movie's have their size, and the portrait gives way
            // and so it does to the compact controls' buffs: it comes with the menu, and they keep their shape
            bool portraitLater = !free || layout.IsCompact;
            if (part == TouchHudPart.Portrait && portraitLater) continue;
            Place(part, phone);
            if (part == TouchHudPart.MenuIcons) PlaceOuterIcon();
            if (part == TouchHudPart.Debuffs && portraitLater) Place(TouchHudPart.Portrait, phone);
            if (part == TouchHudPart.Quests && !HasPlace(part) && !layout.IsCompact && Scale(TouchHudPart.Chat) < 1f) PlaceQuestsFirst(phone);
            if (part is TouchHudPart.Chat or TouchHudPart.Notice) PlaceSmallerChat(phone);
        }
    }

    bool free;      // the buffs and debuffs have no shape of their own

    TouchWhen Not => (layout.Mirrored ? TouchWhen.RightHanded : TouchWhen.LeftHanded)
        | (layout.MenuByStick ? TouchWhen.MenuBySkills : TouchWhen.MenuByStick) | (free ? TouchWhen.MovieBuffs : TouchWhen.FreeBuffs)
        | (layout.IsCompact ? 0 : TouchWhen.Compact) | (AllBuffs ? 0 : TouchWhen.AllBuffs);

    /// <summary>The compact controls show every buff now.</summary>
    public bool AllBuffs { get; set; }

    /// <summary>A grid is placed anew each time: what it stands between does not come and go in a fight.</summary>
    void PlaceGrid(TouchHudPart part)
    {
        ref var p = ref placed[(int)part];
        ref var b = ref box[(int)part];
        var g = p.Grid;
        (p.Columns, p.Rows, p.Moved) = (0, 0, true);
        b = default;       // not in its own way
        Box best = default;
        for (int i = 0; i < Default.Length && p.Columns == 0; i++)
        {
            ref readonly var row = ref Default[i];
            if (row.Part != part || (row.When & Not) != 0) continue;
            bool mirror = row.Side == TouchSide.Follows && layout.Mirrored;
            for (int rows = 1; rows <= g.Rows && p.Columns * p.Rows < g.Want; rows++)
                for (int columns = g.Columns; columns * rows > p.Columns * p.Rows; columns--)
                {
                    var at = new Box { W = g.Icon + (columns - 1) * g.Step, H = g.Icon + (rows - 1) * g.Step };
                    if (!Along(row.X, mirror, at, at.W, true, out at.X) || !Along(row.Y, false, at, at.H, false, out at.Y)) break;
                    if (!Inside(at, row) || !Free(at, Gap * unit - .05f, false)) continue;
                    (best, p.Columns, p.Rows) = (at, columns, rows);
                    break;
                }
        }
        b = best;
        b.Shown = p.Columns > 0;
    }

    void Place(TouchHudPart part, bool phone)
    {
        ref var p = ref placed[(int)part];
        ref var b = ref box[(int)part];
        if (p.Home.W <= 0f) return;
        if (p.Grid.Columns > 0) { PlaceGrid(part); return; }
        (b, p.Moved, p.Room) = (p.Home, false, 0f);
        b.Shown = false;   // not in its own way
        int had = kept[(int)part].Row - 1;
        bool close = kept[(int)part].Close;
        float scale = kept[(int)part].Scale;
        if (had < 0 || !(Take(part, had, true, close, scale) || Take(part, had, false, close, scale)))
        {
            kept[(int)part].Row = 0;
            if (!TakeClear(part, phone) && !TakeFirst(part, phone, false) && !TakeFirst(part, phone, true) && p.Homeless)   // side by side is better than under a thumb
            {
                b = default;
                return;
            }
        }
        b.Shown = HasPlace(part) || !layout.IsCompact || !MayGoAway(part);
        if (part == TouchHudPart.Navigator) WithMinimap(ref p, ref b);
    }

    /// <summary>The original's chat window beside the compact controls is wide enough to reach under a field's timer and the gauge of
    /// a stance when the interface is large: it takes the first place clear of both, and is made smaller where that needs it.</summary>
    bool TakeClear(TouchHudPart part, bool phone)
    {
        if (part != TouchHudPart.Chat || !layout.IsCompact) return false;
        for (int percent = 100; percent >= ChatLeast; percent -= 5)
            if (TakeFirst(part, phone, false, percent * .01f)) return true;
        return false;
    }
    /// <summary>The smallest the chat is made, in percent. It is for a large interface: its text is then about the usual size.</summary>
    const int ChatLeast = 75;

    /// <summary>With all the buttons on the screen the chat window is made smaller only where no place has room for it, a large
    /// interface on a phone: at home it would be under the buttons. The kill count, there for some seconds, can lose its place to it.</summary>
    void PlaceSmallerChat(bool phone)
    {
        const TouchHudPart part = TouchHudPart.Chat;
        if (layout.IsCompact || placed[(int)part].Home.W <= 0f || HasPlace(part)) return;
        box[(int)part].Shown = false;       // not in its own way
        for (int percent = 95; percent >= FullChatLeast; percent -= 5)
            if (TakeFirst(part, phone, false, percent * .01f)) break;
        box[(int)part].Shown = true;
    }
    /// <summary>The smaller chat gives its place up when the quest tracker finds one without it, and looks for another after that.</summary>
    void PlaceQuestsFirst(bool phone)
    {
        var chat = kept[(int)TouchHudPart.Chat];
        kept[(int)TouchHudPart.Chat].Row = 0;
        Place(TouchHudPart.Chat, phone);
        Place(TouchHudPart.Quests, phone);
        if (HasPlace(TouchHudPart.Quests)) return;
        box[(int)TouchHudPart.Quests].Shown = false;
        kept[(int)TouchHudPart.Chat] = chat;
        Place(TouchHudPart.Chat, phone);
        box[(int)TouchHudPart.Quests].Shown = true;
    }
    /// <summary>The same for all the buttons, in percent: at 150 % the text has the size of a 100 % interface.</summary>
    const int FullChatLeast = 70;

    /// <summary>How large the part is drawn in its place, of its own size: below 1 for a chat window that had to be made smaller.</summary>
    public float Scale(TouchHudPart part) => kept[(int)part] is { Row: > 0, Scale: > 0f } k ? k.Scale : 1f;

    /// <summary>How far down a popup that opens at the left edge for a few seconds goes to stand right under what the strip of the quests
    /// shows now (<paramref name="used"/> of its place): 0 where it is clear of that, or has no room under it. A place kept for what does not
    /// show at that time is no obstacle.</summary>
    public float UnderQuests(float x, float y, float w, float h, float used)
    {
        ref readonly var strip = ref box[(int)TouchHudPart.QuestStrip];
        var at = new Box { X = x, Y = y, W = w, H = h };
        float gap = Gap * unit;
        if (layout == null || !strip.Shown || !Overlap(at, strip with { H = used + gap })) return 0f;
        at.Y = strip.Y + used + 4f * unit;
        return at.Bottom > box[(int)TouchHudPart.Screen].Bottom || OnButton(at) || UnderPopup(at) != default ? 0f : at.Y - y;
    }

    /// <summary>How far such a popup goes from its own place: down under the quests, or beside them where they or the party reach too far down
    /// for that; or, where a left-handed player's buttons are under it, over to the free right edge, below what stands at the top there.
    /// Nowhere when those have no room either.</summary>
    public (float Across, float Down) PopupShift(float x, float y, float w, float h, float used)
    {
        float down = UnderQuests(x, y, w, h, used), gap = Gap * unit;
        if (layout == null) return (0f, down);
        ref readonly var screen = ref box[(int)TouchHudPart.Screen];
        ref readonly var strip = ref box[(int)TouchHudPart.QuestStrip];
        var at = new Box { X = x, Y = y + down, W = w, H = h };
        float beside;
        if (OnButton(at)) beside = screen.Right - Math.Max(0f, x - screen.X) - w;
        else if (strip.Shown && Overlap(at, strip with { H = used + gap })) beside = strip.Right + gap;
        else return (0f, down);
        at = new Box { X = beside, Y = y, W = w, H = h };
        for (int tries = 0; tries < 4 && at.Right <= screen.Right && at.Bottom <= screen.Bottom && !OnButton(at); tries++)
        {
            if (UnderPopup(at) is not (> 0 and var part)) return (at.X - x, at.Y - y);
            // past what sticks out from the left, like the chat's line under the strip; below everything else
            ref readonly var under = ref box[(int)part];
            if (under.X < at.X && under.Right + gap + w <= screen.Right) at.X = under.Right + gap;
            else at.Y = under.Bottom + gap;
        }
        return (0f, down);
    }

    bool OnButton(in Box at)
    {
        for (var i = TouchButton.Slot1; i < TouchButton.Cancel; i++)
            if (layout.Radius(i) > 0f && Meets(at, layout.X(i), layout.Y(i), layout.Radius(i) + Gap * unit)) return true;
        return false;
    }

    /// <summary>The first part that stays in sight and that an open popup would lie on, or the default.</summary>
    TouchHudPart UnderPopup(in Box at)
    {
        float gap = Gap * unit;
        var near = new Box { X = at.X - gap, Y = at.Y - gap, W = at.W + 2f * gap, H = at.H + 2f * gap };
        for (var i = TouchHudPart.BossBar; (int)i < Parts; i++)
            if (i is not (TouchHudPart.QuestStrip or TouchHudPart.SidePopup or TouchHudPart.MenuIcons or TouchHudPart.Portrait or TouchHudPart.ChatText
                or TouchHudPart.Notice or TouchHudPart.KillCount or TouchHudPart.EventEntrance) && box[(int)i].Shown && Overlap(near, box[(int)i])) return i;
        return default;
    }

    bool TakeFirst(TouchHudPart part, bool phone, bool close, float scale = 0f)
    {
        var not = Not;
        for (int i = 0; i < Default.Length; i++)
        {
            ref readonly var row = ref Default[i];
            if (row.Part != part || (row.Screen == TouchScreen.Phone && !phone) || (row.Screen == TouchScreen.Tablet && phone)) continue;
            if ((row.When & not) != 0) continue;
            if (Take(part, i, false, close, scale)) return true;
        }
        return false;
    }

    /// <summary>The part goes to a row's place if that is free; with <paramref name="stay"/> to where it was when it took the row,
    /// wherever that row's anchors are now; with <paramref name="close"/> it may touch another part; with a <paramref name="scale"/>
    /// it has that much of its size and keeps clear of the timer and the gauge.</summary>
    bool Take(TouchHudPart part, int index, bool stay, bool close, float scale)
    {
        ref readonly var row = ref Default[index];
        ref var p = ref placed[(int)part];
        ref var was = ref kept[(int)part];
        var home = p.Home;
        if (scale > 0f) (home.W, home.H) = (home.W * scale, home.H * scale);
        bool mirror = row.Side == TouchSide.Follows && layout.Mirrored;
        float need = p.MinH > 0f ? p.MinH : home.H, ownX = mirror ? 1f - row.X.Own : row.X.Own;
        if (!Along(row.X, mirror, home, home.W, true, out float x) && !stay) return false;
        if (!Along(row.Y, false, home, need, false, out float y) && !stay) return false;
        bool ownPlaceX = AtHome(row.X), ownPlaceY = AtHome(row.Y);
        if (stay && !ownPlaceX) x = was.X + ownX * (was.W - home.W);     // the same size: the same place to the bit
        if (stay && !ownPlaceY) y = was.Y + row.Y.Own * (was.H - need);
        var at = new Box { X = x, Y = y, W = home.W, H = need };
        if ((row.When & TouchWhen.Held) == 0 && (!Inside(at, row, close) || !Free(at, close || (ownPlaceX && ownPlaceY) ? 0f : Gap * unit - .05f, close, OverStick(part, close)))) return false;
        // on what only shows something it goes last of all
        if (part == TouchHudPart.EventEntrance && ((row.When & TouchWhen.Held) != 0 ? !close : Overlap(at, Player))) return false;
        if (layout.IsCompact && MayGoAway(part) && (Overlap(at, Player) || part == TouchHudPart.GroupChat && Overlap(at, Gauge))) return false;
        if (scale > 0f && (Overlap(at, Gauge) || Overlap(at, Timer))) return false;
        if (part == TouchHudPart.Portrait && layout.IsCompact && (row.When & TouchWhen.Held) == 0 && OnName(at)) return false;
        was = new Kept { Row = index + 1, X = x, Y = y, W = at.W, H = need, Close = close, Scale = scale };
        if (p.MinH > 0f)
        {
            p.Room = RoomBelow(at);
            at.H = MathF.Min(home.H, p.Room);
        }
        p.Moved = at.X != home.X || at.Y != home.Y || scale is > 0f and < 1f;       // one made smaller is not at home, wherever it stands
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

    static bool AtHome(in TouchAnchor a) => a.Part is TouchHudPart.Home or TouchHudPart.Safe or TouchHudPart.Across;

    /// <summary>The boxes that come from the layout itself.</summary>
    void Anchors()
    {
        var (l, t, r, b) = (layout.InsetLeft, layout.InsetTop, layout.InsetRight, layout.InsetBottom);
        box[(int)TouchHudPart.Screen] = new Box { X = l, Y = t, W = layout.Width - l - r, H = layout.Height - t - b, Shown = true };
        float s = layout.StickRadius;
        box[(int)TouchHudPart.Stick] = new Box { X = layout.StickX - s, Y = layout.StickY - s, W = 2f * s, H = 2f * s, Shown = true };
        box[(int)TouchHudPart.BigButton] = Round(layout.Pivot);
        box[(int)TouchHudPart.Slot2] = Round(TouchButton.Slot2);
        float x0 = float.MaxValue, y0 = float.MaxValue, x1 = 0f, y1 = 0f;
        for (var i = TouchButton.Slot1; i < TouchButton.Cancel; i++)
        {
            if (layout.Radius(i) <= 0f) continue;       // not in this layout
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
            float side = layout.HudSide;
            at = wide ? side + OutOfInsets(home.X - side, home.W, layout.InsetLeft - side, layout.InsetRight - side, layout.Width - 2f * side)
                : OutOfInsets(home.Y, home.H, layout.InsetTop, layout.InsetBottom, layout.Height);
            return true;
        }
        if (a.Part == TouchHudPart.Across)
        {
            at = layout.Width - home.X - home.W;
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

    /// <summary>In the safe area, on the axes the row moves the part along: a part's home is where the client puts it, but not on the
    /// camera, which is at half the height of an edge with an inset (unless every other place is taken).</summary>
    bool Inside(in Box at, in TouchHudPlace row, bool close = false)
    {
        ref readonly var s = ref box[(int)TouchHudPart.Screen];
        const float slack = .5f;
        if (!close && (OnCamera(at, layout.InsetLeft, 0f) || OnCamera(at, layout.InsetRight, layout.Width - layout.InsetRight))) return false;
        return (AtHome(row.X) || (at.X >= s.X - slack && at.Right <= s.Right + slack))
            && (AtHome(row.Y) || (at.Y >= s.Y - slack && at.Bottom <= s.Bottom + slack));
    }

    /// <summary>The player's character with its name, in the middle of the window: the compact controls rather put a part away.</summary>
    Box Player => new() { X = layout.Width * .5f - layout.Height * .035f, Y = layout.Height * .42f, W = layout.Height * .07f, H = layout.Height * .15f, Shown = layout.IsCompact };
    /// <summary>The gauge of a stance or a held skill, at its height over the window's bottom.</summary>
    Box Gauge => new() { X = layout.Width * .5f - 110f * unit, Y = layout.Height - 394f * unit, W = 240f * unit, H = 72f * unit };
    /// <summary>The timer of a field, in the middle under the boss bar.</summary>
    Box Timer => new() { X = layout.Width * .5f - 136f * unit, Y = 183f * unit, W = 266f * unit, H = 80f * unit };
    static bool Overlap(in Box a, in Box b) => a.X < b.Right && a.Right > b.X && a.Y < b.Bottom && a.Bottom > b.Y;

    /// <summary>The line of the level and the name under the health globe is wider than the globe.</summary>
    bool OnName(in Box at)
    {
        ref readonly var globe = ref box[(int)TouchHudPart.StatBar];
        float middle = globe.X + globe.W * .5f;
        return globe.Shown && at.X < middle + NameHalfW * unit && at.Right > middle - NameHalfW * unit && at.Bottom > globe.Bottom - 12f * unit;
    }
    const float NameHalfW = 125f;

    bool OnCamera(in Box at, float inset, float x) => inset > 0f && at.X < x + inset && at.Right > x
        && at.Y < (layout.Height + inset) * .5f && at.Bottom > (layout.Height - inset) * .5f;

    /// <summary>The compact controls' stick rests unseen and starts under the thumb, wherever that lands: with no other place left the
    /// party, and the portrait that comes with the menu, may stand where it rests. The chat may not: a finger there scrolls it.</summary>
    bool OverStick(TouchHudPart part, bool close) => layout.IsCompact && (part == TouchHudPart.Portrait || close && part == TouchHudPart.Party);

    /// <summary>Clear of the buttons, by <paramref name="between"/> of the stick and the other parts, and by the gap of a part that was
    /// moved: what the client itself puts side by side needs none, nor does a part that is taken <paramref name="close"/>.</summary>
    bool Free(in Box at, float between, bool close, bool overStick = false)
    {
        float gap = Gap * unit;
        for (var i = TouchButton.Slot1; i < TouchButton.Cancel; i++)   // shown or not: a page or an item may bring one back
            if (layout.Radius(i) > 0f && Meets(at, layout.X(i), layout.Y(i), layout.Radius(i) + gap - .05f)) return false;   // a part right beside a button is free of it
        if (!overStick && Meets(at, layout.StickX, layout.StickY, layout.StickRadius + between)) return false;
        if (outer.Shown && at.X < outer.Right + gap - .05f && at.Right + gap - .05f > outer.X && at.Y < outer.Bottom + gap - .05f && at.Bottom + gap - .05f > outer.Y) return false;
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
        for (var i = TouchButton.Slot1; i < TouchButton.Cancel; i++) if (layout.Radius(i) > 0f) Under(at, Round(i), gap, ref end);
        Under(at, box[(int)TouchHudPart.Stick], gap, ref end);
        Under(at, Player, gap, ref end);
        Under(at, outer, gap, ref end);
        for (var i = TouchHudPart.BossBar; (int)i < Parts; i++) Under(at, box[(int)i], gap, ref end);
        return end - at.Y;
    }

    static void Under(in Box at, in Box b, float gap, ref float end)
    {
        if (b.Shown && b.X - gap < at.Right && b.Right + gap > at.X && b.Bottom > at.Bottom) end = MathF.Min(end, MathF.Max(at.Bottom, b.Y - gap));
    }
}

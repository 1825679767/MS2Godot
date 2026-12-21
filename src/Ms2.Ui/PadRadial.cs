using System;
using System.Collections.Generic;

namespace Ms2.Ui;

/// <summary>What a radial menu entry does when it is picked: a quick slot's use (<see cref="PadRadialEntry.Id"/> = the slot
/// index), an emote (the emotion's skill id), a mount call (the ride item's uid) or a pet call (the pet item's uid).</summary>
public enum PadRadialKind : byte { None, QuickSlot, Emote, Mount, Pet }

/// <summary>One sector of the pad radial menu: what it does, its caption and its icon (an image path, "" for none).</summary>
public readonly record struct PadRadialEntry(PadRadialKind Kind, long Id, string Label, string IconPath);

/// <summary>
/// Port extension, not in the client: the pad's radial menu. Holding <see cref="Button"/> (the left stick press, which only
/// clicks in the pad's cursor mode) opens it over the field; the right stick points at one of up to <see cref="Sectors"/>
/// entries, the d-pad left and right turn the pages (quick slots, emotes, mount and pet calls), and letting go of the button
/// uses the entry pointed at. The cancel button, or letting go with nothing pointed at, closes it without a use. The state
/// here is plain data; the HUD fills the pages when it opens, draws it and runs the picked entry.
/// </summary>
public sealed class PadRadial
{
    /// <summary>The most entries a page shows: the eight stick directions.</summary>
    public const int Sectors = 8;

    /// <summary>The held button: the left stick press (<see cref="GamePadKeys.LeftStick"/>).</summary>
    public const int Button = GamePadKeys.LeftStick;

    /// <summary>Whether the button's binding (<paramref name="action"/>, the key table's action of <see cref="Button"/>) leaves
    /// it to the menu: unbound, or bound to the cursor mode's left click (<see cref="PadInput.LeftClickSetting"/>, the only row
    /// DefaultXboxKey.xml and DefaultPSKey.xml give it), which acts only in that mode, where the menu stays shut. Any other
    /// binding the player gave it wins.</summary>
    public static bool ButtonFree(long action) => action == 0 || action == PadInput.LeftClickSetting;

    /// <summary>The quick slots of the first bar (0 .. 7), which the menu leaves out: the keyboard's first row, and on the pad
    /// the slots the first modifier's chords reach (FUN_1414317b0 @0x1414317b0: modifier 0xc3501 stands for slot actions from
    /// 0x7a121, the second and third for the next eight each).</summary>
    public const int FirstBarSlots = 8;

    /// <summary>Whether pad key <paramref name="key"/> is a plain button (0x92 .. 0xb2), one press away: a slot past the first
    /// bar bound to one is left out too. The combine keys (a modifier with a button, the ids from 0xf00000) are not.</summary>
    public static bool OnPlainButton(int key) => key > 0x91 && key < 0xb3;

    /// <summary>How far (0..1) the stick has to lean before it points at a sector. Less keeps the last pick, so a stick let go
    /// before the button still uses the entry it pointed at.</summary>
    public const float PickRadius = 0.5f;

    /// <summary>The pages' groups, in page order.</summary>
    public const int GroupQuickSlots = 0, GroupEmotes = 1, GroupCalls = 2, GroupCount = 3;

    readonly List<PadRadialEntry> entries = new();
    readonly List<int> pageStart = new();
    readonly List<int> pageGroup = new();

    /// <summary>True while the menu is up.</summary>
    public bool IsOpen { get; private set; }

    /// <summary>The page shown (0 .. <see cref="PageCount"/> - 1).</summary>
    public int Page { get; private set; }

    /// <summary>The page's entry pointed at, -1 for none.</summary>
    public int Selected { get; private set; } = -1;

    /// <summary>Bumped on every change the view draws (open, close, page, pick), so it redraws only then.</summary>
    public int Version { get; private set; }

    /// <summary>The pages: every group with entries spreads over pages of up to <see cref="Sectors"/>.</summary>
    public int PageCount => pageStart.Count;

    /// <summary>The group (<see cref="GroupQuickSlots"/> ..) of the page shown, -1 with no page.</summary>
    public int PageGroup => Page < pageGroup.Count ? pageGroup[Page] : -1;

    /// <summary>The entries on the page shown.</summary>
    public int PageEntryCount => Page < pageStart.Count ? PageEnd(Page) - pageStart[Page] : 0;

    /// <summary>The page's entry <paramref name="i"/> (0 .. <see cref="PageEntryCount"/> - 1).</summary>
    public PadRadialEntry PageEntry(int i) => i >= 0 && i < PageEntryCount ? entries[pageStart[Page] + i] : default;

    /// <summary>The page's entry pointed at, default (Kind None) for none.</summary>
    public PadRadialEntry SelectedEntry => Selected >= 0 ? PageEntry(Selected) : default;

    /// <summary>Which of the page's pages of its own group the shown page is, and how many the group has (the "2/3" caption).</summary>
    public (int Index, int Of) PageInGroup()
    {
        int g = PageGroup, index = 0, of = 0;
        for (int p = 0; p < pageGroup.Count; p++)
        {
            if (pageGroup[p] != g) continue;
            if (p < Page) index++;
            of++;
        }
        return (index, of);
    }

    int PageEnd(int p) => p + 1 < pageStart.Count ? pageStart[p + 1] : entries.Count;

    /// <summary>Starts filling the pages for an open: clears the old ones. Then <see cref="Add"/> each entry in group order.</summary>
    public void BeginFill()
    {
        entries.Clear();
        pageStart.Clear();
        pageGroup.Clear();
    }

    /// <summary>Adds an entry of <paramref name="group"/>: a new page starts at a new group or a full page. Groups come in
    /// order; an entry of an earlier group than the last is dropped.</summary>
    public void Add(int group, PadRadialEntry e)
    {
        int last = pageGroup.Count - 1;
        if (last >= 0 && group < pageGroup[last]) return;
        if (last < 0 || pageGroup[last] != group || entries.Count - pageStart[last] >= Sectors)
        {
            pageStart.Add(entries.Count);
            pageGroup.Add(group);
        }
        entries.Add(e);
    }

    /// <summary>Opens the filled menu on the first page of <paramref name="group"/> (the last group used, when it has entries),
    /// else the first page. False, and stays closed, with no entries at all.</summary>
    public bool Open(int group = GroupQuickSlots)
    {
        if (entries.Count == 0) { Close(); return false; }
        int page = 0;
        for (int p = 0; p < pageGroup.Count; p++)
            if (pageGroup[p] == group) { page = p; break; }
        IsOpen = true;
        Page = page;
        Selected = -1;
        Version++;
        return true;
    }

    /// <summary>Closes without a use. The pages are kept until the next fill (the view may still read them while it hides).</summary>
    public void Close()
    {
        if (!IsOpen && Selected < 0) return;
        IsOpen = false;
        Selected = -1;
        Version++;
    }

    /// <summary>Turns the page by <paramref name="step"/> (wrapping); the pick is dropped. False when closed or with one page.</summary>
    public bool TurnPage(int step)
    {
        if (!IsOpen || PageCount <= 1 || step == 0) return false;
        Page = ((Page + step) % PageCount + PageCount) % PageCount;
        Selected = -1;
        Version++;
        return true;
    }

    /// <summary>Points with the stick at (<paramref name="x"/> right, <paramref name="y"/> up, each -1..1): the sector it leans
    /// into past <see cref="PickRadius"/>; nearer the centre the last pick stays. True when the pick changed.</summary>
    public bool Steer(float x, float y)
    {
        if (!IsOpen) return false;
        int s = SectorOf(x, y, PageEntryCount, PickRadius);
        if (s < 0 || s == Selected) return false;
        Selected = s;
        Version++;
        return true;
    }

    /// <summary>The button let go: closes and returns the entry pointed at (Kind None when nothing was).</summary>
    public PadRadialEntry Release()
    {
        if (!IsOpen) return default;
        var e = SelectedEntry;
        Close();
        return e;
    }

    /// <summary>
    /// The sector of <paramref name="count"/> equal sectors (0 straight up, then clockwise) the stick at (<paramref name="x"/>
    /// right, <paramref name="y"/> up) points into, each sector centred on its direction; -1 inside <paramref name="radius"/>
    /// or with no sectors.
    /// </summary>
    public static int SectorOf(float x, float y, int count, float radius)
    {
        if (count <= 0) return -1;
        if (x * x + y * y < radius * radius) return -1;
        if (count == 1) return 0;
        double a = Math.Atan2(x, y);                   // 0 up, + to the right (clockwise)
        if (a < 0) a += 2 * Math.PI;
        double width = 2 * Math.PI / count;
        int s = (int)Math.Floor((a + width / 2) / width);
        return s % count;
    }

    /// <summary>The direction (x right, y down, unit length) of sector <paramref name="i"/> of <paramref name="count"/>, for the view.</summary>
    public static (float X, float Y) DirectionOf(int i, int count)
    {
        if (count <= 0) return (0f, -1f);
        double a = 2 * Math.PI * i / count;
        return ((float)Math.Sin(a), (float)-Math.Cos(a));
    }
}

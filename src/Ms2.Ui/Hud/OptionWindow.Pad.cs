using Ms2.Formats.Options;
using Ms2.Ui.Pad;

namespace Ms2.Ui.Hud;

/// <summary>The options window's places for the pad's focus. All rows of a page are places, those beyond the view too: the page goes
/// there with the focus. An open list is a page of its own.</summary>
public sealed partial class OptionWindow
{
    static readonly object listPage = new();
    /// <summary>Another one with each page and with each match gone to: the focus then begins on <see cref="PadFirst"/>.</summary>
    object rowsPage = new();
    internal object PadPage => MenuOpen ? listPage : rowsPage;

    /// <summary>What the list was opened from: the focus goes back there.</summary>
    OptionHit listFrom = OptionHit.None;

    void PadBegin() { rowsPage = new(); listFrom = OptionHit.None; }

    internal void PadPlaces(PadParts into)
    {
        if (MenuOpen)
        {
            // the matches have their number over them, which is a place only when there is none
            int least = menuHits && menuBar.Rows > 1 ? 1 : 0;
            into.Begin(menuBar.First > least, menuBar.First < menuBar.Last);
            for (int i = Math.Max(least, menuBar.First); i < Math.Min(menuBar.Rows, menuBar.First + menuBar.ShownRows); i++) PadBox(into, OptionSpot.MenuRow, i);
            return;
        }
        if (Page == null) return;
        into.Begin();
        PadBox(into, OptionSpot.Close);
        into.Begin();
        for (int i = 0; i < Form.Groups.Count; i++) PadBox(into, OptionSpot.Group, i);
        into.Begin();
        if (Form.CurrentGroup is { } g)
            for (int i = 0; i < g.Sheets.Count; i++) if (g.Sheets[i].Listed) PadBox(into, OptionSpot.Sheet, i);
        if (OnKeys) PadKeys(into); else PadRows(into);
        into.Begin();
        PadBox(into, OptionSpot.Defaults);
        into.Add(OptionSpot.Search, 0, SearchBox.X, SearchBox.Y, GoBox.X - SearchBox.X, SearchBox.Height);
        for (var s = OptionSpot.SearchGo; s <= OptionSpot.Hits; s++) PadBox(into, s);
        PadBox(into, OptionSpot.Apply);
        PadBox(into, OptionSpot.Ok);
    }

    void PadRows(PadParts into)
    {
        into.Begin(Scroll.First > 0, Scroll.First < Scroll.Last);
        var rows = Rows;
        for (int i = 0; i < rows.Count; i++)
        {
            if (!PadTakes(rows[i])) continue;
            var b = BoxOf(rows[i]);
            into.Add(OptionSpot.Row, i, b.X, b.Y, b.Width, b.Height, Beyond(b));
        }
    }

    /// <summary>The longest page's last row ends a unit under the view as far down as the bar goes.</summary>
    static bool Beyond(OptionBox b) => b.Y < ViewY - 2 || b.Bottom > ViewY + ViewHeight + 2;

    void PadKeys(PadParts into)
    {
        into.Begin();
        PadBox(into, OptionSpot.Filter);
        PadBox(into, OptionSpot.FilterClear);
        into.Begin(Scroll.First > 0, Scroll.First < Scroll.Last);
        for (int i = Scroll.First; i < Math.Min(Page.KeyRows.Count, Scroll.First + KeysShown); i++)
        {
            for (int s = 0; s < 3; s++) PadBox(into, OptionSpot.Cell, i * 4 + s);
            if (Page.KeyRows[i].IsClearable()) PadBox(into, OptionSpot.Unbind, i);
        }
    }

    static bool PadTakes(OptionControl c) =>
        c.Shown && c.Kind is OptionKind.Check or OptionKind.Radio or OptionKind.Slider or OptionKind.Drop or OptionKind.Input or OptionKind.Button;

    void PadBox(PadParts into, OptionSpot part, int index = 0)
    {
        var b = Box(new(part, index));
        into.Add(part, index, b.X, b.Y, b.Width, b.Height);
    }

    /// <summary>The place the focus begins on: where the list was opened, else the row pressed or searched last, else the first one in view.</summary>
    internal OptionHit PadFirst
    {
        get
        {
            if (MenuOpen) return new(OptionSpot.MenuRow, menuHits ? Math.Min(1, menuBar.Rows - 1) : Math.Max(MenuIndex, menuBar.First));
            if (listFrom.Part != OptionSpot.None) return listFrom;
            if (OnKeys) return Page.KeyRows.Count > 0 ? new(OptionSpot.Cell, Scroll.First * 4) : new(OptionSpot.Filter);
            var rows = Rows;
            int first = -1;
            for (int i = 0; i < rows.Count; i++)
            {
                if (!PadTakes(rows[i])) continue;
                if (rows[i] == focused) return new(OptionSpot.Row, i);
                if (first < 0 && BoxOf(rows[i]).Y >= ViewY) first = i;
            }
            return first >= 0 ? new(OptionSpot.Row, first) : new(OptionSpot.Sheet, SheetAt);
        }
    }

    int SheetAt => Form.CurrentGroup is { } g ? Math.Max(0, g.Sheets.IndexOf(Page)) : 0;

    /// <summary>A part looks as under the mouse, and a row beyond the view comes into it. The first and the last bring the page's end along.</summary>
    internal void Light(in PadPart p)
    {
        var on = new OptionHit((OptionSpot)p.Kind, p.Index);
        var at = Box(on);
        if (on.Part == OptionSpot.Row && Beyond(at))
        {
            var c = Rows[on.Index];
            double to = at.Y < ViewY ? c.Y - JumpRim : c.Y + at.Height + JumpRim - ViewHeight;
            if (IsEnd(on.Index, -1)) to = Math.Max(0, c.Y + at.Height + PageStep - ViewHeight);
            else if (IsEnd(on.Index, 1)) to = Math.Min(Scroll.Last, c.Y - PageStep);
            Scroll.MoveTo((int)Math.Ceiling(to / PageStep) * PageStep);
            at = Box(on);
        }
        (mouseX, mouseY) = (at.X + at.Width / 2, at.Y + at.Height / 2);
        SetHover(on);
        if (Typing && FieldAt(on) is not { Focused: true }) { FinishComposing(null); FocusField(null); }
    }

    /// <summary>No row that can be used comes before (-1) or after (1) this one.</summary>
    bool IsEnd(int row, int way)
    {
        for (int i = row + way; i >= 0 && i < Rows.Count; i += way) if (PadTakes(Rows[i])) return false;
        return true;
    }

    /// <summary>What a click on a part does. A slider is moved by the directions instead (<see cref="PadSlide"/>).</summary>
    internal void PadClick(OptionHit on)
    {
        if (!Enabled(on)) return;
        if (on.Part != OptionSpot.Cell) Form.LeaveCell();
        if (FieldAt(on) is { } field)
        {
            SetFocused(on.Part == OptionSpot.Row ? Rows[on.Index] : null);
            field.Focus(true);
            return;
        }
        FinishComposing(null);
        FocusField(null);
        var row = on.Part == OptionSpot.Row ? Rows[on.Index] : null;
        if (on.Part == OptionSpot.Cell) Form.EditKey(Page.KeyRows[on.Index / 4], on.Index % 4);
        else if (on.Part == OptionSpot.Hits) { listFrom = on; OpenMenu(null); }
        else if (row is { Kind: OptionKind.Drop }) { listFrom = on; OpenMenu(row); }
        else Click(on);
    }

    internal OptionControl PadSlider(OptionHit on) => on.Part == OptionSpot.Row && Rows[on.Index] is { Takes: true, Kind: OptionKind.Slider } c ? c : null;

    internal void PadSlide(OptionControl c, int by) => Form.Slide(c, c.Value + by * c.Step);

    bool Typing
    {
        get
        {
            if (search is { Focused: true } || filter is { Focused: true }) return true;
            for (int i = 0; i < inputRows.Count; i++) if (inputs[i].Focused) return true;
            return false;
        }
    }

    /// <summary>What closes inside the window first: a cell that waits, the typing, a list.</summary>
    internal bool PadCancel()
    {
        if (Form.Cell != null) { Form.LeaveCell(); return true; }
        if (Typing) { FocusField(null); return true; }
        return CloseMenu();
    }

    /// <summary>The next button of the bar that can be used, round at the ends.</summary>
    internal bool StepGroup(int by) => Step(by, Form.Groups.Count, GroupAt, static (w, i) => w.Form.Groups[i].Enabled, OptionSpot.Group);

    int GroupAt
    {
        get
        {
            for (int i = 0; i < Form.Groups.Count; i++) if (Form.Groups[i] == Form.CurrentGroup) return i;
            return 0;
        }
    }

    /// <summary>The next page of the side list.</summary>
    internal bool StepSheet(int by) => Step(by, Form.CurrentGroup?.Sheets.Count ?? 0, SheetAt, static (w, i) => w.Form.CurrentGroup.Sheets[i].Listed, OptionSpot.Sheet);

    bool Step(int by, int count, int at, Func<OptionWindow, int, bool> takes, OptionSpot part)
    {
        if (MenuOpen || count == 0) return false;
        for (int n = 1; n < count; n++)
        {
            int to = (at + by * n % count + count) % count;
            if (!takes(this, to)) continue;
            PadClick(new(part, to));
            return true;
        }
        return false;
    }

    /// <summary>How far a step of the right stick moves a page: about a row.</summary>
    const int PadStep = 3 * PageStep;

    internal bool ScrollBy(int rows)
    {
        var bar = MenuOpen ? menuBar : Scroll;
        int first = bar.First;
        bar.MoveTo(first + rows * (MenuOpen || OnKeys ? 1 : PadStep));
        return bar.First != first;
    }

    /// <summary>What can be taken back to its default, or a key off its cell, as the right mouse button does.</summary>
    internal bool PadResets(OptionHit on) => Enabled(on) && on.Part switch
    {
        OptionSpot.Row => Rows[on.Index] is { Name.Length: > 0, Kind: not OptionKind.Button },
        OptionSpot.Cell => OptionForm.KeyOf(Page.KeyRows[on.Index / 4], on.Index % 4).Length > 0,
        _ => false,
    };
}

using Ms2.Ui.Pad;

namespace Ms2.Ui.Shop;

/// <summary>The shop's places for the pad's focus. A product is one place: confirm buys, its list shows it. The places
/// stay while the shop waits for an answer, or the focus would go to another one and be there when the shop is back.</summary>
public sealed partial class ShopWindow
{
    internal void PadPlaces(PadParts into)
    {
        if (Opened == null) return;
        var l = Layout;
        void Add(ShopPart part, ShopBox at, int index = 0) => into.Add(part, index, at.X, at.Y, at.Width, at.Height);
        into.Begin();
        Add(ShopPart.Close, l.Close);
        if (GuideShown) Add(ShopPart.Guide, l.Guide);
        into.Begin();
        for (int i = 0; i < Tabs.Count; i++) Add(ShopPart.Tab, l.TabMouse(i), i);
        into.Begin();
        Add(ShopPart.Usable, UsableBox);
        Add(ShopPart.Search, l.Search with { Width = l.SearchGo.X - l.Search.X });
        Add(ShopPart.SearchGo, l.SearchGo);
        into.Begin();
        for (int i = 0; i < lines.Length; i++) Add(ShopPart.Category, l.CategoryAt(i), i);
        into.Begin(Scroll.First > 0, Scroll.First < Scroll.Last);
        for (int i = 0; i < ShopLayout.Cells && Shown(i) != null; i++) Add(ShopPart.Cell, l.CellAt(i), FirstCell + i);
        into.Begin();
        if (ResetButtonShown) Add(ShopPart.Reset, l.Reset);
        if (Form != ShopForm.Gacha || !FigureShown) return;
        into.Begin();
        for (int i = 0; i < worn.Count; i++) Add(ShopPart.WornDelete, ShopLayout.Worn(i), i);
        into.Begin();
        if (PosesShown) for (int i = 0; i < ShopLayout.PoseCount; i++) Add(ShopPart.Pose, ShopLayout.Pose(i), i);
        Add(ShopPart.UnequipAll, l.UnequipAll);
        Add(ShopPart.MyEquip, l.MyEquip);
        if (MainItemsShown) Add(ShopPart.MainItems, l.MainItems);
    }

    // the pad's part: a shop that waits lights none, and this one again after the answer
    ShopHit padLit;

    /// <summary>A part looks as under the mouse.</summary>
    internal void Light(ShopHit on, double x, double y)
    {
        (mouseX, mouseY) = (x, y);
        SetHover(Enabled ? on : ShopHit.None);
        padLit = on;
        if (on.Part != ShopPart.Search) EndSearch();
    }

    internal bool EndSearch()
    {
        if (!SearchFocused) return false;
        SearchFocus?.Invoke(false);
        return true;
    }

    /// <summary>A click on a part.</summary>
    internal void PadClick(ShopHit on)
    {
        if (on.Part == ShopPart.Search) SearchFocus?.Invoke(true);
        else Click(on, 0, 0, false);
    }

    internal bool StepTab(int by)
    {
        if (!Enabled || Tabs.Count < 2) return false;
        PickTab(((SelectedTab + by) % Tabs.Count + Tabs.Count) % Tabs.Count);
        return true;
    }

    internal bool StepLine(int by)
    {
        if (!Enabled || lines.Length < 2) return false;
        Click(new(ShopPart.Category, ((SelectedLine + by) % lines.Length + lines.Length) % lines.Length), 0, 0, false);
        return true;
    }

    internal bool ScrollBy(int rows)
    {
        int first = Scroll.First;
        Scroll.MoveTo(first + rows);
        return first != Scroll.First;
    }
}

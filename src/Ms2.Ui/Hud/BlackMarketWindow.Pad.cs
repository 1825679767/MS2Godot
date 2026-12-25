using System.Globalization;
using Ms2.Ui.Pad;

namespace Ms2.Ui.Hud;

/// <summary>The black market's places for the pad's focus. A listing is one place, its confirm is its button; while a list of choices is
/// open there is nothing beside it.</summary>
public sealed partial class BlackMarketWindow
{
    internal void PadPlaces(PadParts into)
    {
        void Part(MarketSpot part) { var (x, y, w, h) = Box(part); if (w > 0) into.Add(part, 0, x, y, w, h); }
        void Field(MarketField f) { var (x, y, w) = BoxOf(f); if (Shown(f)) into.Add(MarketSpot.Field, (int)f, x, y, w, BoxHeight); }
        void List(MarketList l) { var (x, y, w) = BoxOf(l); if (Shown(l)) into.Add(MarketSpot.Box, (int)l, x, y, w, BoxHeight); }
        if (OpenList != MarketList.None)
        {
            into.Begin();
            if (OpenList == MarketList.Names) Field(MarketField.Name); else List(OpenList);
            into.Begin(FirstChoice > 0, FirstChoice < Scroll.Last);
            for (int i = 0; i < ChoicesShown; i++) into.Add(MarketSpot.Choice, FirstChoice + i, listAt.X, listAt.Y + i * ChoiceHeight, ChoiceWidth, ChoiceHeight);
            return;
        }
        into.Begin();
        Part(MarketSpot.Help);
        Part(MarketSpot.Close);
        Part(MarketSpot.TabSearch);
        Part(MarketSpot.TabSell);
        into.Begin();
        Part(MarketSpot.Items);
        Part(MarketSpot.Mesos);
        into.Begin();
        for (var f = MarketField.Name; f < MarketField.None; f++)
        {
            // left and right change a number: of a range's two the upper end lies below the lower one for the way
            if (UpperEnd(f) is not (not MarketField.None and var upper)) { if (!IsUpper(f)) Field(f); continue; }
            if (!Shown(f)) continue;
            var (x, y, _) = BoxOf(f);
            var (right, _, w) = BoxOf(upper);
            into.Add(MarketSpot.Field, (int)f, x, y, right + w - x, BoxHeight / 2);
            into.Add(MarketSpot.Field, (int)upper, x, y + BoxHeight / 2, right + w - x, BoxHeight / 2);
        }
        for (var l = MarketList.Kind; l <= MarketList.MesoSale; l++) List(l);
        if (Page == 1) into.Add(MarketSpot.SaleSlot, 0, SaleSlotX, SaleSlotY, SlotSize, SlotSize);
        var details = Box(MarketSpot.Details);
        // the button to reset lies on it
        if (details.Width > 0) into.Add(MarketSpot.Details, 0, details.X, details.Y, Details ? Box(MarketSpot.Reset).X - details.X : details.Width, details.Height);
        Part(MarketSpot.Reset);
        Part(MarketSpot.Search);
        Part(MarketSpot.Register);
        Part(MarketSpot.MesoSearch);
        into.Begin();
        Part(MarketSpot.SortLevel);
        Part(MarketSpot.SortPrice);
        into.Begin();
        for (int i = 0; i < RowCount; i++) into.Add(MarketSpot.Row, i, ListX, ListY + i * RowStep, RowWidth, RowHeight);
        into.Begin();
        Part(MarketSpot.PageBack);
        Part(MarketSpot.PageOn);
    }

    static MarketField UpperEnd(MarketField f) =>
        f is MarketField.MinLevel or MarketField.EnchantMin or MarketField.SocketMin ? f + 1 : MarketField.None;
    static bool IsUpper(MarketField f) => f is MarketField.MaxLevel or MarketField.EnchantMax or MarketField.SocketMax;
    internal static (double X, double Y, double Width, double Height) FieldBox(MarketField f) => BoxOf(f) is var (x, y, w) ? (x, y, w, BoxHeight) : default;

    // the page and the open list, one object each: another one is another page for the focus
    static readonly object[] pages = Enumerable.Range(0, 5 * (int)(MarketList.MesoSale + 1)).Select(static i => (object)i).ToArray();
    MarketList listBefore;
    int listPage;
    /// <summary>The page for the focus: it goes into a list that opens and back to its box. The names that come while one is typed leave it.</summary>
    internal object PadPage
    {
        get
        {
            var list = OpenList == MarketList.Names ? MarketList.None : OpenList;
            if (list != MarketList.None || listPage != Page) (listBefore, listPage) = (list, Page);
            return pages[Page * (int)(MarketList.MesoSale + 1) + (int)list];
        }
    }

    internal MarketHit PadFirst
    {
        get
        {
            if (OpenList > MarketList.Names) return new(MarketSpot.Choice, Math.Max(0, PickedIn(OpenList)));
            if (listBefore != MarketList.None && listPage == Page && Shown(listBefore)) return new(MarketSpot.Box, (int)listBefore);
            return Page == 1 && Sale != null ? new(MarketSpot.Field, (int)MarketField.Price)
                : RowCount > 0 ? new(MarketSpot.Row)
                : Page switch { 0 => new(MarketSpot.Field), 1 => new(MarketSpot.SaleSlot), 3 => new(MarketSpot.Box, (int)MarketList.MesoSale), _ => new(MarketSpot.MesoSearch) };
        }
    }

    /// <summary>What a listing's row stands for: another listing, or another thing its button does.</summary>
    internal long PadRow(int row) => IdAt(row) * 32 + (GoodsAt(row)?.State ?? 0) * 2 + (RowEnabled(row) ? 1 : 0);

    /// <summary>A part looks as under the mouse; a row shows its item's tooltip. What is typed is done with when the focus leaves its line.</summary>
    internal void Light(MarketHit on, double x, double y)
    {
        if (on.Part == MarketSpot.Row)
        {
            on = on with { Part = Mesos ? MarketSpot.Button : MarketSpot.Slot };
            double top = ListY + on.Index * RowStep;
            (x, y) = Mesos ? (ListX + ButtonX + ButtonWidth / 2, top + ButtonY + ButtonHeight / 2) : (ListX + SlotAt + SlotSize / 2, top + SlotAt + SlotSize / 2);
        }
        if (Focused != MarketField.None && on != new MarketHit(MarketSpot.Field, (int)Focused) && on.Part != MarketSpot.Choice) { FinishTyping(); LeaveField(); }
        (mouseX, mouseY) = (x, y);
        SetHover(on);
    }

    internal void PadClick(MarketHit on)
    {
        if (on.Part == MarketSpot.Row) { PickButton(on.Index); return; }
        if (on.Part == MarketSpot.Field)
        {
            if (Focused == (MarketField)on.Index) { FinishTyping(); LeaveField(); } else PickField((MarketField)on.Index);
            return;
        }
        Click(on);
    }

    internal bool ScrollBy(int rows)
    {
        if (OpenList == MarketList.None || !ListScrolls) return false;
        int first = Scroll.First;
        Scroll.MoveTo(first + rows);
        return Scroll.First != first;
    }

    internal static bool PadSteps(MarketField f) => f is not (MarketField.Name or MarketField.Least0 or MarketField.Least1 or MarketField.Least2 or MarketField.None);

    /// <summary>A number one step up or down: money by its first digit; a count goes round, and so does the upper end of a range, which has
    /// "any" beside its highest.</summary>
    internal void Step(MarketField f, int by)
    {
        if (!Editable(f) || !PadSteps(f)) return;
        string text = Text(f);
        long now = NumberOf(text);
        long to = f switch
        {
            MarketField.Price or MarketField.MesoPrice => MessageBoxContent.NextMoney(now, by),
            MarketField.Amount => now + by < 1 ? Sale.Count : now + by > Sale.Count ? 1 : now + by,
            _ => now + by,
        };
        if (IsUpper(f))
        {
            long most = f switch { MarketField.MaxLevel => Setup.LevelCap, MarketField.EnchantMax => EnchantCap, _ => SocketCap }, least = f == MarketField.MaxLevel ? 1 : 0;
            if (text.Length == 0) to = by > 0 ? least : most;
            else if (to < least || to > most) { Enter(f, ""); return; }
        }
        Enter(f, Math.Max(f == MarketField.MinLevel ? 1 : 0, to).ToString(CultureInfo.InvariantCulture));
    }
}

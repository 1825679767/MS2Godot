using Ms2.Ui.Pad;

namespace Ms2.Ui.Hud;

/// <summary>The enchant window's places for the pad's focus: the slots in view, and of the panel what the mouse finds in its phase.</summary>
public sealed partial class EnchantWindow
{
    internal void PadPlaces(PadParts into)
    {
        void Slot(EnchantPart part, int index = 0) { var h = new EnchantHit(part, index); var (x, y) = PlaceOf(h); into.Add(part, index, x, y, SlotSize, SlotSize); }
        void Bag(EnchantPart part, ListScroll scroll, int count)
        {
            into.Begin(scroll.First > 0, scroll.First < scroll.Last);
            int first = scroll.First * Columns;
            for (int i = first; i < Math.Min(count, first + ShownSlots); i++) Slot(part, i);
        }
        Bag(EnchantPart.Item, ItemScroll, Items.Count);
        Bag(EnchantPart.Catalyst, CatalystScroll, Catalysts.Count);
        into.Begin();
        if (Phase == EnchantPhase.Done && Outcome?.Binding != null) Slot(EnchantPart.Outcome);
        if (Phase == EnchantPhase.Chosen && Shown != null)
        {
            Slot(EnchantPart.Chosen);
            Slot(EnchantPart.Equip);
            for (int i = 0; i < Rows.Ingredients; i++) Slot(EnchantPart.Ingredient, i);
            if (HasStack)
            {
                double top = ListY + Rows.Stack + StackButtonY;
                into.Add(EnchantPart.StackDown, 0, ListX + StackX + StackDownX, top, StackButtonSize, StackButtonSize);
                into.Add(EnchantPart.StackUp, 0, ListX + StackX + StackUpX, top, StackButtonSize, StackButtonSize);
            }
        }
        into.Add(EnchantPart.Enchant, 0, ButtonX, ButtonY, ButtonWidth, ButtonHeight);
    }

    /// <summary>The slots; with an item that came along from the bag, that item over the button.</summary>
    internal EnchantHit PadFirst => Phase == EnchantPhase.Chosen && Shown != null ? new(EnchantPart.Chosen) : new(EnchantPart.Item, ItemScroll.First * Columns);

    /// <summary>What the large button works on: another item, other materials or another step is another thing.</summary>
    internal long PadWork => Shown == null ? 0 : Shown.Uid.GetValueOrDefault() * 512 + (PutCount & 63) * 8 + (int)Phase + 1;

    internal int IndexOf(EnchantPart part, long uid)
    {
        var list = part switch { EnchantPart.Item => Items, EnchantPart.Catalyst => Catalysts, _ => null };
        for (int i = 0; i < (list?.Count ?? 0); i++) if (UidOf(list[i]) == uid) return i;
        return -1;
    }

    internal void Light(EnchantHit on, double x, double y)
    {
        (mouseX, mouseY) = (x, y);
        SetHover(on);
    }

    internal bool ScrollBy(bool catalysts, int rows)
    {
        var scroll = catalysts ? CatalystScroll : ItemScroll;
        int first = scroll.First;
        scroll.MoveTo(first + rows);
        return scroll.First != first;
    }
}

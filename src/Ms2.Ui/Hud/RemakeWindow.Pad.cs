using Ms2.Ui.Pad;

namespace Ms2.Ui.Hud;

/// <summary>The attribute window's places for the pad's focus: the bag's slots in view, and of the panel what the mouse finds in its phase.</summary>
public sealed partial class RemakeWindow
{
    /// <summary>The slots; with an item that came along from the bag, that item over the button.</summary>
    internal RemakeHit PadFirst => Phase == RemakePhase.Chosen ? new(RemakePart.Chosen) : new(RemakePart.Item, ItemScroll.First * Columns);

    internal void PadPlaces(PadParts into)
    {
        void Slot(RemakePart part, int index = 0) { var (x, y) = PlaceOf(new(part, index)); into.Add(part, index, x, y, SlotSize, SlotSize); }
        into.Begin(ItemScroll.First > 0, ItemScroll.First < ItemScroll.Last);
        int first = ItemScroll.First * Columns;
        for (int i = first; i < Math.Min(Items.Count, first + ShownSlots); i++) Slot(RemakePart.Item, i);
        into.Begin();
        switch (Phase)
        {
            case RemakePhase.Chosen:
                Slot(RemakePart.Chosen);
                for (int i = 0; i < Math.Min(MostIngredients, Shown.Ingredients?.Count ?? 0); i++) Slot(RemakePart.Ingredient, i);
                // the locks lie on the box: each stands for its attribute's line, the box itself only without them
                if (HasLocks)
                    for (int i = 0; i < Shown.OptionCount; i++) { var (x, y) = LockPlace(i); into.Add(RemakePart.Lock, i, x - 1, y - 1, LockSize, Math.Min(LockSize, rowStep)); }
                else into.Add(RemakePart.Option, 0, BoxX, OptionY, BoxWidth, BoxHeight);
                break;
            case RemakePhase.Film or RemakePhase.Choice:
                Slot(RemakePart.Outcome);
                for (int i = 0; i < 2 && Phase == RemakePhase.Choice; i++) into.Add(RemakePart.Set, i, BoxX, SetTop(i), BoxWidth, i == 0 ? SetStep : BoxHeight);
                break;
            case RemakePhase.Applied:
                Slot(RemakePart.Outcome);
                if (Kept != null) into.Add(RemakePart.Kept, 0, BoxX, KeptY, BoxWidth, BoxHeight);
                break;
        }
        into.Add(RemakePart.Change, 0, ButtonX, ButtonY, ButtonWidth, ButtonHeight);
    }

    /// <summary>What the large button works on: another item, lock, set or step is another thing.</summary>
    internal long PadWork => Uid == 0 ? 0 : Uid * 512 + (Locked + 1 & 15) * 16 + Selected * 8 + (int)Phase + 1;

    internal int IndexOf(long uid)
    {
        for (int i = 0; i < Items.Count; i++) if (EnchantWindowState.UidOf(Items[i]) == uid) return i;
        return -1;
    }

    /// <summary>The words over a set: which of the two it is.</summary>
    internal string SetName(int set)
    {
        string text = PadMenu.Plain((set == 0 ? Outcome?.Before : Outcome?.After)?.TrimStart()) ?? "";
        int end = text.IndexOf('\n');
        return end < 0 ? text : text[..end].Trim();
    }

    internal void Light(RemakeHit on, double x, double y)
    {
        (mouseX, mouseY) = (x, y);
        SetHover(on);
    }

    internal void PadClick(RemakeHit on) => Click(on);

    internal bool ScrollBy(int rows)
    {
        int first = ItemScroll.First;
        ItemScroll.MoveTo(first + rows);
        return ItemScroll.First != first;
    }
}

using Ms2.Net.Packets;

namespace Ms2.Ui.Hud;

/// <summary>
/// The host side of the item edit dialog (UIItemEditDialog, <see cref="ItemEditDialogController"/>): when it opens and how it ends.
/// The NPC talk's "BeautyShopDialog" action with kind "mirror" opens it (dialog 0x4e24, type 3: <see cref="BeautyTalkCommand"/>).
/// It needs the own-avatar Customize (slot 6 selected, OnLoadComplete @0x1419bca20) and stays shut without one
/// (the client's open still runs with no local player: STILL-OPEN, see <see cref="BeautyTalkCommand"/>).
/// </summary>
public sealed class ItemEditFlow
{
    public Func<IBeautyCustomize> CreateCustomize = () => null;
    public Func<ItemEditDialogController> CreateController;
    public Action<ItemEditDialogController> Show;
    public Action<string> Log = _ => { };

    public ItemEditDialogController Current { get; private set; }
    public bool IsOpen => Current != null;

    public bool Open()
    {
        if (IsOpen || CreateController == null) return false;
        var customize = CreateCustomize?.Invoke();
        if (customize == null) { Log("item edit: no own-avatar customize, the dialog stays shut"); return false; }
        customize.SelectSlot(ItemEditDialogController.EditSlot);   // OnLoadComplete @0x1419bca20
        var c = CreateController();
        c.Customize = customize;
        customize.DragListener = c;
        if (customize is BeautyCustomize bc && c.Send != null)
            ItemEditDialogController.WireCustomizeSends(bc, c.Send);
        c.Left += () => c.Close();
        c.Closed += () => { if (Current == c) Current = null; };
        Current = c;
        Show?.Invoke(c);
        return true;
    }

    /// <summary>The scene goes away with the dialog open: an unsaved edit is put back, then it closes.</summary>
    public void Shutdown()
    {
        var c = Current;
        if (c == null) return;
        if (c.Customize is { HasChanges: true }) c.Customize.RestoreSlot(ItemEditDialogController.EditSlot);
        c.Close();
        Current = null;
    }

    public void OnPacket(BeautyEditPacket p)
    {
        if (IsOpen) Current.OnPacket(p);
        else Log($"item edit: mode {p.Mode} arrived with the dialog closed");
    }
}

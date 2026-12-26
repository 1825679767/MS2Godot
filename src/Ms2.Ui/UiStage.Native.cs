using Ms2.Avm2;
using Ms2.Avm2.Flash;

namespace Ms2.Ui;

/// <summary>What stands behind a dialog whose window has no movie: the player that takes the movie's place, and what the dialog
/// tells the window.</summary>
public interface INativeWindowHost
{
    /// <summary>The player the dialog's controller, focus and stage work with, as they do with a movie's.</summary>
    Player Player { get; }
    /// <summary>The dialog entered the tree: the stage it shares with the other dialogs.</summary>
    void Join(UiStage stage);
    /// <summary>The dialog is hidden or leaves the tree: no drag, press or tooltip of the window outlives that.</summary>
    void Reset();
    /// <summary>The dialog is freed: the window lets go of the controller, which its owner may keep.</summary>
    void Release();
    /// <summary>What a finger finds at a point of the player's stage.</summary>
    Touch.WindowLook Look(double x, double y);
}

/// <summary>
/// Windows without a movie on the stage every dialog shares: their slots take part in the drag and drop between windows. Such a
/// window has no slot objects, so it says which of its slots is under the mouse; dragging out of it goes through the same
/// drag callbacks (<see cref="NotifyDragSlot"/>) as a drag that starts in a movie.
/// </summary>
public sealed partial class UiStage
{
    const string NativeSlotKey = "__nativeSlot";

    // held weakly, as the listeners above
    readonly System.Runtime.CompilerServices.ConditionalWeakTable<Player, Func<double, double, string>> nativeSlots = new();

    /// <summary>The drag slots of a window without a movie: <paramref name="slotAt"/> gives the binding of the slot at a point
    /// of its stage, null where it has none.</summary>
    public void SetNativeSlots(Player player, Func<double, double, string> slotAt) => nativeSlots.AddOrUpdate(player, slotAt);

    /// <summary>The slot under the mouse where no window is: something drawn outside the stage that shows one, null for none.</summary>
    public Func<string> OutsideSlot;

    readonly System.Runtime.CompilerServices.ConditionalWeakTable<Player, Action<string>> nativeDrops = new();

    /// <summary>A window without a movie that takes what another window drops anywhere on it: <paramref name="dropped"/> gets the
    /// binding of the slot the drag came from.</summary>
    public void SetNativeDrops(Player player, Action<string> dropped) => nativeDrops.AddOrUpdate(player, dropped);

    /// <summary>A drag ended: the frontmost window at the mouse hears it when it listens and the drag is not its own.</summary>
    void TellNativeDrop(Player source, AsDisplayObject dragged, string fromBind)
    {
        foreach (var m in movies.OrderByDescending(m => m.DrawOrder()))
        {
            if (m.Shown?.Invoke() == false) continue;
            var (x, y) = m.Mouse();
            if (m.Player.GetTopMostEntity(x, y, true, m.Player == source ? dragged : null) == null) continue;
            if (m.Player != source && nativeDrops.TryGetValue(m.Player, out var dropped)) dropped(fromBind);
            return;
        }
    }

    /// <summary>What a drag out of a movie gets for a slot of a window without one: a drag slot of its own runtime with the
    /// slot's binding.</summary>
    static AsDisplayObject NativeSlotProxy(Player source, string binding)
    {
        var rt = source.RT;
        if ((rt.GetClass(SlotProxyClass) ?? MakeProxyClass(rt))?.Construct() is not AsSprite p) return null;
        p.SetDynamic("binding", binding);
        p.SetDynamic(NativeSlotKey, Rt.True);
        return p;
    }

    /// <summary>Main.onStartDragAlertModel for a slot of a window without a movie: <paramref name="sprite"/> is the dragged
    /// picture, drawn over every window and left out of hit tests.</summary>
    public void StartNativeDrag(Player player, AsSprite sprite, string binding)
    {
        player.DrawnOnTop = sprite;
        sprite.HitTestDisabled = true;
        NotifyDragSlot.SlotDragStart(DragSlots, new object[] { binding });
        dragBindId = binding;
    }

    /// <summary>
    /// The end of such a drag: the slot under the mouse gets its drop (handleDropEvent, as DragManager sends it), then
    /// Main.onEndDragAlertModel's callback goes out with both bindings, and a movie the drop fell in hears it on its stage.
    /// </summary>
    public void EndNativeDrag(Player player, AsSprite sprite)
    {
        player.DrawnOnTop = null;
        string fromBind = dragBindId;
        dragBindId = "";
        if (string.IsNullOrEmpty(fromBind)) return;
        var (owner, slot, binding) = SlotUnderMouse(player, sprite);
        if (slot != null && owner.RT.GetClass(DragEventClass)?.Construct("drop", null, null, slot, null) is { } drop)
            owner.Call(slot, "handleDropEvent", new object[] { drop });
        NotifyDragSlot.SlotDragEnd(DragSlots, new object[] { fromBind, binding });
        TellNativeDrop(player, sprite, fromBind);
        if (slot != null) ForwardCrossMovieDragEnd(owner, slot, fromBind);
    }

    /// <summary>An item goes from one slot to another without a mouse: the callbacks of a drag that began on <paramref name="from"/>
    /// and was let go on <paramref name="to"/>, by their names.</summary>
    public void MoveNative(string from, string to)
    {
        if (string.IsNullOrEmpty(from) || string.IsNullOrEmpty(to) || !string.IsNullOrEmpty(dragBindId)) return;
        NotifyDragSlot.SlotDragStart(DragSlots, new object[] { from });
        NotifyDragSlot.SlotDragEnd(DragSlots, new object[] { from, to });
    }

    /// <summary>Such a drag ends without a drop: the source slot hears that it is over (vfunc_21), and nothing else happens.</summary>
    public void CancelNativeDrag(Player player)
    {
        player.DrawnOnTop = null;
        string fromBind = dragBindId;
        dragBindId = "";
        if (!string.IsNullOrEmpty(fromBind)) DragSlots.Find(fromBind)?.SlotDragDone(fromBind);
    }

    /// <summary>The slot at the mouse over all windows, front to back; the first window with anything there decides
    /// (<see cref="DropTarget"/>'s rule). A slot of a window without a movie has a binding and no object.</summary>
    (Player Owner, AsDisplayObject Slot, string Binding) SlotUnderMouse(Player source, AsDisplayObject dragged)
    {
        foreach (var m in movies.OrderByDescending(m => m.DrawOrder()))
        {
            if (m.Shown?.Invoke() == false) continue;
            var (x, y) = m.Mouse();
            var hit = m.Player.GetTopMostEntity(x, y, true, m.Player == source ? dragged : null);
            if (hit == null) continue;
            if (nativeSlots.TryGetValue(m.Player, out var slotAt)) return (m.Player, null, slotAt(x, y));
            var rt = m.Player.RT;
            var slotType = rt.GetClass(DragSlotInterface);
            AsDisplayObject slot = hit;
            while (slot != null && (slotType == null || !rt.IsType(slot, slotType))) slot = slot.Parent;
            if (slot == null) return default;
            string binding = AsString(Get(rt, slot, "binding"));
            if (string.IsNullOrEmpty(binding) && slot.Parent != null) binding = AsString(Get(rt, slot.Parent, "binding"));
            return (m.Player, slot, binding);
        }
        return (null, null, OutsideSlot?.Invoke());
    }
}

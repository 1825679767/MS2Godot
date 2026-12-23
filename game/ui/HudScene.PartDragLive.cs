using System.Linq;
using Godot;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>The scripted live run's view of the part drags (steps partdrag:): the open window's drag, a point of the part on
/// the screen and the edit item's floats.</summary>
public partial class HudScene
{
    BeautyCustomize PartDragCustomize => itemEditFlow.Current?.Customize as BeautyCustomize ?? beautyFlow.Current?.Customize as BeautyCustomize;

    ItemPartDrag PartDragScripted => PartDragCustomize?.Drag ?? (itemColoringFlow.Current?.Customize as ItemColoringOwnCustomize)?.Drag;

    /// <summary>The name of the open window that drags a part, null when none is open.</summary>
    public string PartDragWindow => itemEditFlow.IsOpen ? "edit" : beautyFlow.IsOpen ? "beauty" : itemColoringFlow.IsOpen ? "dye" : null;

    Ms2.Net.Packets.EquipItem PartDragItem => PartDragCustomize?.WornEditItem() ?? (itemColoringFlow.Current?.Customize as ItemColoringOwnCustomize)?.EditItem;

    /// <summary>One line: the window, the controller, its state, the picks it made and the worn edit item's floats.</summary>
    public string PartDragLine()
    {
        var d = PartDragScripted; var w = PartDragItem;
        string floats = w?.Appearance == null ? "none" : string.Join(" ", w.Appearance.Select(f => f.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)));
        return $"window {PartDragWindow ?? "none"} controller {d?.GetType().Name ?? "none"} dragging {d?.Dragging} moving {d?.Moving} turning {d?.Turning} picks {d?.Picks} item {w?.Id} floats [{floats}]";
    }

    /// <summary>The middle of the screen points at which the drag takes its part (without one: the drawn meshes of the slot), a
    /// coarse scan; null when there is none.</summary>
    public Vector2? PartDragPoint(Ms2.Net.Packets.EquipSlot slot)
    {
        if (itemDragHost == null) return null;
        var size = GetViewport().GetVisibleRect().Size;
        var sum = Vector2.Zero; int n = 0;
        var hits = new System.Collections.Generic.List<Vector2>();
        for (float y = 20; y < size.Y; y += 20)
            for (float x = 20; x < size.X; x += 20)
                if (PartDragScripted is { } d ? d.IsOver(x, y) : itemDragHost.PickPart(slot, null, x, y, out _)) { var p = new Vector2(x, y); hits.Add(p); sum += p; n++; }
        if (n == 0) return null;
        var mid = sum / n;
        return hits.MinBy(p => p.DistanceSquaredTo(mid));
    }

    /// <summary>A callback of the open window's movie (save, reset or close); false when none is open.</summary>
    public bool PartDragCallback(string what)
    {
        var none = System.Array.Empty<object>();
        if (itemEditFlow.Current is { } e) return e.OnCallback(what == "close" ? "onclickclose" : "on" + what, none);
        if (beautyFlow.Current is { } b) return b.OnCallback("onclick" + what, none);
        return itemColoringFlow.Current is { } d && d.OnCallback("onclick" + what, none);
    }

    /// <summary>The dye window's list: the worn item of a slot is chosen, as a click on its row does; false when it is not listed.</summary>
    public bool PartDragDyePick(Ms2.Net.Packets.EquipSlot slot)
    {
        if (itemColoringFlow.Current is not { } c || Ms2Godot.Net.LiveSession.Instance?.Me is not { } me) return false;
        var w = me.Outfit2.Concat(me.Equips).FirstOrDefault(e => e.Slot == slot && c.Listed.Contains(e.Uid));
        return w != null && c.OnCallback("onchangeitem", new object[] { "", w.Uid.ToString(System.Globalization.CultureInfo.InvariantCulture), (double)c.Listed.IndexOf(w.Uid) });
    }
}

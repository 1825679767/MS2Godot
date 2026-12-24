using Godot;
using Ms2.Ui.Hud;
using Ms2.Ui.Phone;

namespace Ms2Godot.Ui.Native;

/// <summary>The phone bag's picture: the bag's and the equipment's slots as their controllers fill them, and the figure.</summary>
sealed partial class PhoneBagCanvas : PhoneCanvas
{
    static readonly StringName NodeName = "PhoneBagCanvas";
    readonly PhoneBagWindow win;
    readonly Func<Texture2D> figure;
    readonly BagSlotLook look = new();
    readonly List<(string, object)> members = new();

    /// <summary><paramref name="figure"/> gives the picture of the character, null while there is none.</summary>
    public PhoneBagCanvas(PhoneBagHost host, UiAssets assets, PhoneSet set, Func<string, Texture2D> image, Func<Texture2D> figure, Action<string> missing)
        : base(InventoryController.MovieName, host, assets, set.Art, set.Ink, image, missing)
    {
        (win, this.figure) = (host.Window, figure);
        Name = NodeName;
    }

    protected override BagSlotLook LookOf(PhoneArea area, PhonePart part)
    {
        if (area == win.Popup) return null;
        // an empty place shows the picture of what goes there, also one that is closed, for which the controller has members
        if (part.Binding != null && !(win.Worn?.ItemAt?.Invoke(part.Binding) > 0)) return null;
        members.Clear();
        bool full = part.Binding != null ? win.Worn?.SlotMembers?.Invoke(part.Binding, members) == true : part.Slot >= 0 && win.SlotMembers?.Invoke(part.Slot, members) == true;
        look.Read(full ? members : null);
        if (part.Binding == null) win.SlotRead(part.Slot, look.Remain, look.Total);
        return look;
    }

    protected override void DrawOver(PhoneArea area, PhonePart part, BagSlotLook look, DrawLayer layer)
    {
        if (part.Binding == null && win.Cooldown(part.Slot) is { Total: > 0 } c) DrawClock(layer, Vector2.Zero, look, c.Remain, c.Total);
    }

    protected override void DrawPicture(PhoneArea area, DrawLayer layer)
    {
        if (area != win.Middle || win.Worn is not { FigureShown: true } || figure?.Invoke() is not { } tex) return;
        layer.Pages.Add(tex);
        var f = win.Figure;
        var size = tex.GetSize();
        float shown = size.Y * f.H / win.FigurePicture;
        RenderingServer.CanvasItemAddTextureRectRegion(layer.Id, new Rect2(f.X, f.Y, f.W, f.H), tex.GetRid(), new Rect2(0, Mathf.Round((size.Y - shown) / 2), size.X, shown), Colors.White);
    }
}

using Godot;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui.Native;

/// <summary>What the parts of the main display share that take their places from the frames of the player's movie file.</summary>
public abstract partial class NativeWindowCanvas
{
    /// <summary>One of the symbol's children without a name, counted from the bottom.</summary>
    protected static NativePicture Unnamed(NativePictures pics, string symbol, string part, int index, int frame = 0)
    {
        int n = 0;
        return pics.Part(symbol, part, (name, _) => string.IsNullOrEmpty(name) && n++ == index, frame, Transform2D.Identity);
    }

    protected static void Put(DrawLayer l, Transform2D? at) => RenderingServer.CanvasItemSetTransform(l.Id, at ?? Transform2D.Identity);

    /// <summary>Puts an item where a frame has it, with what shows of it there.</summary>
    protected static void Put(DrawLayer l, (Transform2D At, float Alpha)? place)
    {
        bool shown = place is { Alpha: > 0 };
        RenderingServer.CanvasItemSetVisible(l.Id, shown);
        if (!shown) return;
        RenderingServer.CanvasItemSetTransform(l.Id, place.Value.At);
        RenderingServer.CanvasItemSetModulate(l.Id, new Color(1, 1, 1, place.Value.Alpha));
    }

    protected static void Put(DrawLayer l, in PartPlace at, bool shown = true) =>
        Put(l, shown ? (new Transform2D(new Vector2((float)at.ScaleX, 0), new Vector2(0, (float)at.ScaleY), new Vector2((float)at.X, (float)at.Y)), (float)at.Alpha) : null);
}

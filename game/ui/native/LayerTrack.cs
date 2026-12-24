using Godot;

namespace Ms2Godot.Ui.Native;

/// <summary>A layer that stands for one child of a clip whose frames the canvas steps through (<see cref="NativePictures.Tracks"/>):
/// each frame sets the child's place and colour where they differ from what is shown, and nothing is drawn again.</summary>
public sealed class LayerTrack
{
    public readonly DrawLayer Layer;
    readonly (Transform2D Xf, Color Mul)[] frames;
    Transform2D xf = Transform2D.Identity;
    Color mul = Colors.White;
    bool shown = true;

    public LayerTrack(DrawLayer layer, NativeSweep.Part child) => (Layer, frames) = (layer, child.Frames);

    /// <summary>The child can be seen in <paramref name="frame"/>.</summary>
    public bool Seen(int frame) => (uint)frame < (uint)frames.Length && frames[frame].Mul.A > 0;

    public void Show(int frame)
    {
        bool seen = Seen(frame);
        if (seen != shown) RenderingServer.CanvasItemSetVisible(Layer.Id, shown = seen);
        if (!seen) return;
        var to = frames[frame];
        if (to.Xf != xf) RenderingServer.CanvasItemSetTransform(Layer.Id, xf = to.Xf);
        if (to.Mul != mul) RenderingServer.CanvasItemSetModulate(Layer.Id, mul = to.Mul);
    }
}

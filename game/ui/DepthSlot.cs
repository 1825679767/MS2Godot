using Godot;

namespace Ms2Godot.Ui;

/// <summary>
/// A HUD slot that holds one movie loaded and unloaded in its place (the system lines, the top layer announce, the HUD's
/// tickers and notices). The client loads such a movie into its CommonDepth layer sprite like every other one
/// (msLoader.loadSwf), so it is drawn over every movie of a lower layer whenever either was loaded. The slot takes its
/// movie's layer in <see cref="DialogLayerOrder"/>: it is placed among the dialogs by that layer when it is added, and a
/// dialog added later goes before it when the dialog's layer is lower, whether the slot's movie is loaded at that time or not.
/// </summary>
public partial class DepthSlot : Control
{
    /// <summary>The <see cref="Ms2.Ui.CommonDepth"/> layer of the movie this slot holds (a movie that swaps its layer sets it
    /// and goes to the end of the new layer's run).</summary>
    public int Layer { get; set; }

    public override void _Notification(int what)
    {
        if (what == NotificationParented && GetParent() is { } parent) DialogLayerOrder.Added(parent, this, MovieDialog.LayerOf);
    }
}

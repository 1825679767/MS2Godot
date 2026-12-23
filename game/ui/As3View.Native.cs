using Godot;
using Ms2.Avm2.Flash;

namespace Ms2Godot.Ui;

/// <summary>Draws objects of a display tree itself, in place of the view.</summary>
public interface INativeContent
{
    /// <summary>The node that shows <paramref name="o"/>, asked once per object; null when the view draws it.</summary>
    Node2D ContentOf(AsDisplayObject o);
    /// <summary>The object is there for the mouse only: nothing is made to show it.</summary>
    bool ForMouseOnly(AsDisplayObject o);
    /// <summary>The interface font, its size or the raster scale changed (<see cref="Settings.UiFontRevision"/>): every text is drawn again.</summary>
    void TextChanged();
}

/// <summary>A window drawn natively in the view of a player without a movie: the view keeps the display tree, the drag, the
/// focus and the stage's order, and takes the content of the tree's objects from the window's own drawing.</summary>
public partial class As3View
{
    /// <summary>The interface font or its size changed, for what is drawn over the movie.</summary>
    public Action FontChanged;

    INativeContent NativeContent;

    public void ShowNative(INativeContent content) => NativeContent = content;
    /// <summary>What draws the window in place of a movie, null for a movie.</summary>
    public INativeContent Native => NativeContent;

    // true when the object's content is the native window's own: put in once, nothing to follow after
    bool SyncNative(Entry e)
    {
        if (e.ContentKey == (object)NativeContent) return true;
        if (e.ContentKey != null) return false;
        if (NativeContent.ForMouseOnly(e.Obj)) { e.ContentKey = NativeContent; return true; }
        if (NativeContent.ContentOf(e.Obj) is not { } node) return false;
        e.ContentKey = NativeContent;
        e.Content = node;
        e.Holder.AddChild(node);
        return true;
    }
}

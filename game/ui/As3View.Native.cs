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

    // ---- parts drawn natively inside a movie

    /// <summary>A part of a movie that is drawn natively, the rest of the movie stays the view's: what makes its node, and the
    /// node while the part's object is in the display tree.</summary>
    sealed class NativePart
    {
        public Func<Node2D> Make;
        public Node2D Node;
        public Action TextChanged;
    }

    // null until a movie has such a part, so the others pay one comparison
    Dictionary<AsDisplayObject, NativePart> nativeParts;

    /// <summary>The content of <paramref name="root"/> is the node <paramref name="make"/> gives, at the object's own place, depth,
    /// alpha and visibility. It is freed with the object's node and made again when the object comes back.</summary>
    public void AddNative<T>(AsDisplayObject root, Func<T> make) where T : Node2D, INativeContent
    {
        var part = new NativePart();
        part.Make = () => { var node = make(); part.TextChanged = node.TextChanged; return node; };
        (nativeParts ??= new())[root] = part;
    }

    /// <summary>The view draws the object itself again (its owner takes it out of the display tree).</summary>
    public void RemoveNative(AsDisplayObject root)
    {
        if (nativeParts != null && nativeParts.Remove(root) && nativeParts.Count == 0) nativeParts = null;
    }

    bool SyncNativePart(Entry e)
    {
        if (!nativeParts.TryGetValue(e.Obj, out var part)) return false;
        if (e.ContentKey == (object)part) return true;
        if (e.Content != null) { e.Content.GetParent()?.RemoveChild(e.Content); e.Content.QueueFree(); }
        e.ContentKey = part;
        e.Content = part.Node = part.Make();
        e.ContentMaterial = null;
        e.Holder.AddChild(e.Content);
        return true;
    }

    // the same for a movie drawn as canvas items: the part's node takes the place of the object's own content
    bool RsSyncNativePart(Entry e)
    {
        if (!nativeParts.TryGetValue(e.Obj, out var part)) return false;
        if (e.ContentKey == (object)part) return true;
        RsDropContent(e);
        e.ContentKey = part;
        RsPutContent(e, e.Obj, part.Node = part.Make());
        e.ContentMaterial = null;
        return true;
    }

    void NativePartsTextChanged()
    {
        if (nativeParts == null) return;
        foreach (var part in nativeParts.Values)
            if (IsInstanceValid(part.Node)) part.TextChanged();
    }
}

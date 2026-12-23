using Godot;

namespace Ms2Godot.Ui.Native;

/// <summary>A canvas item, and what its commands draw with (the server keeps textures by id only).</summary>
public sealed class DrawLayer
{
    public readonly Rid Id;
    public readonly List<Texture2D> Pages = new();
    readonly List<Rid> cuts = new();
    int cutsUsed;

    /// <summary>A canvas item under <paramref name="parent"/>, drawn after its commands in the order of <paramref name="index"/>.</summary>
    public DrawLayer(Rid parent, int index, Material material = null)
    {
        Id = RenderingServer.CanvasItemCreate();
        RenderingServer.CanvasItemSetParent(Id, parent);
        RenderingServer.CanvasItemSetDrawIndex(Id, index);
        RenderingServer.CanvasItemSetDefaultTextureFilter(Id, RenderingServer.CanvasItemTextureFilter.Linear);
        if (material != null) RenderingServer.CanvasItemSetMaterial(Id, material.GetRid());
    }

    public void Clear()
    {
        RenderingServer.CanvasItemClear(Id);
        for (int i = 0; i < cutsUsed; i++) RenderingServer.CanvasItemClear(cuts[i]);
        cutsUsed = 0;
        Pages.Clear();
    }

    /// <summary>A canvas item over this layer that shows only what lies in <paramref name="rect"/>, until the next Clear.</summary>
    public Rid Cut(Rect2 rect)
    {
        if (cutsUsed == cuts.Count)
        {
            var id = RenderingServer.CanvasItemCreate();
            RenderingServer.CanvasItemSetParent(id, Id);
            cuts.Add(id);
        }
        RenderingServer.CanvasItemSetCustomRect(cuts[cutsUsed], true, rect);
        RenderingServer.CanvasItemSetClip(cuts[cutsUsed], true);      // clearing an item takes its clip away
        return cuts[cutsUsed++];
    }

    public void Free()
    {
        foreach (var id in cuts) RenderingServer.FreeRid(id);
        RenderingServer.FreeRid(Id);
        Pages.Clear();
    }
}

namespace Ms2.Ui.Hud;

/// <summary>
/// The live field's gathering-node mark entries: which <see cref="LiveInteractObject"/> each node mark of a
/// <see cref="MasteryObjectMarkController"/> stands for. CInteractGatheringObject::vfunc_1 (@0x141402430,
/// interactobject.cpp:1443) calls AddNodeMark for every gathering object it makes; <see cref="Sync"/> does it for each
/// object of the list that has no entry yet. The controller keys its marks by name, so an object that takes the name of
/// one still marked (a server's add of a live name, LiveInteractObjects.ApplyAdd) first removes that one's mark and entry
/// (RemoveMark @0x140e5b450), as the first object's dtor would.
/// </summary>
public sealed class MasteryNodeMarks
{
    readonly Dictionary<LiveInteractObject, MasteryObjectMarkController.Node> nodes = new();
    // LiveInteractObjects finds its objects by name in any case, so one name in any case is one object
    readonly Dictionary<string, LiveInteractObject> byName = new(StringComparer.OrdinalIgnoreCase);

    public int Count => nodes.Count;

    /// <summary>The object that holds the mark of exactly this name. A mark left under another case of a replaced object's
    /// name (RemoveMark does nothing before the movie loads) finds none, so the controller's Process removes it.</summary>
    public bool TryGetObject(string name, out LiveInteractObject obj)
    {
        if (byName.TryGetValue(name, out obj) && obj.Name == name) return true;
        obj = null;
        return false;
    }

    public bool TryGetNode(LiveInteractObject obj, out MasteryObjectMarkController.Node node) => nodes.TryGetValue(obj, out node);

    /// <summary>AddNodeMark for each object of <paramref name="all"/> with a mastery mark and no entry; <paramref name="refresh"/>
    /// fills the new node from its object.</summary>
    public void Sync(IReadOnlyList<LiveInteractObject> all, MasteryObjectMarkController controller,
        Func<LiveInteractObject, MasteryObjectMarkController.Node, MasteryObjectMarkController.Node> refresh)
    {
        for (int i = 0; i < all.Count; i++)
        {
            var o = all[i];
            if (!o.HasMasteryMark || nodes.ContainsKey(o)) continue;
            if (byName.TryGetValue(o.Name, out var old) && old != o)
            {
                controller.RemoveMark(old.Name);
                nodes.Remove(old);
                byName.Remove(old.Name);
            }
            var n = refresh(o, new MasteryObjectMarkController.Node { Name = o.Name });
            nodes[o] = n;
            byName[o.Name] = o;
            controller.AddNodeMark(n);
        }
    }

    /// <summary>A mark the controller removed (its object left the field) takes its entry here with it.</summary>
    public void Prune(MasteryObjectMarkController controller)
    {
        List<LiveInteractObject> drop = null;
        foreach (var (o, n) in nodes)
            if (!controller.Nodes.ContainsKey(n.Name)) (drop ??= new()).Add(o);
        if (drop != null)
            foreach (var o in drop)
            {
                nodes.Remove(o);
                if (byName.TryGetValue(o.Name, out var held) && held == o) byName.Remove(o.Name);
            }
    }
}

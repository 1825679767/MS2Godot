using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Net.Packets;

namespace Ms2Godot.Net;

/// <summary>
/// The pony parts of a hair under a cap. CEquipment::FUN_1411ed270 (@0x1411ed270, equipment.cpp:2534-2622), which every refresh of
/// the worn models runs behind the cap placement (FUN_1411e6ab0 equipment.cpp:1725, FUN_1411e6e70 :1777), takes the tag "Cap" off
/// every hair model but the first and gives it to each pony part whose collision volumes touch the shown cap's
/// (<see cref="NifCollision"/>); a tagged model draws none of its meshes (equipmodel.cpp:434-459, kfmmodel.cpp:626-645). The tag
/// belongs to the hair, so a cap that is taken off, hidden or changed gives the tail back. The test runs with the other steps of
/// Apply and Reapply, for every wearer they dress, and never per frame; a drag of the cap or the tail leaves it out.
/// </summary>
public sealed partial class EquipApplier
{
    /// <summary>One built kfm model: its file, its path as <see cref="Nif"/> takes it, and its first self node (GetFirstRoot).</summary>
    sealed record KfmBuilt(ModelData Model, string NifPath, SelfRoot First);

    /// <summary>One pony part of a hair.</summary>
    sealed class PonyPart
    {
        public string Asset; public KfmBuilt Built; public List<MeshInstance3D> Meshes;
        public bool Hidden; public int Unported;
    }

    /// <summary>One model of a cap in the order of CEquipItem::GetModels; no Model for one that is not hung on the body.</summary>
    sealed record CapFile(ModelData Model, bool IsKfm, int Index);

    /// <summary>What the last test said of a pony part, for the census; Bare for a file without collision data, At where its first self node is.</summary>
    public readonly record struct PonyState(string Asset, bool Hidden, bool Drawn, int Unported, bool Bare, Xform At);

    /// <summary>The pony parts of an applied character's hair (the pony census); empty for a hair without one.</summary>
    public IReadOnlyList<PonyState> PonyOf(Node3D visual) =>
        looks.TryGetValue(visual, out var l) && l.Parts.TryGetValue(EquipSlot.HR, out var hair)
            ? hair.Ponies.Select(p => new PonyState(p.Asset, p.Hidden, p.Meshes.Any(m => m.Visible), p.Unported, ModelBuilder.CollisionOf(p.Built.Model) == null,
                p.Built.First is { } f ? SelfWorld(f, l.Skel) : Xform.Identity)).ToArray()
            : Array.Empty<PonyState>();

    /// <summary>The worn cap's models with their attached nodes as the test takes them (the pony census), and how many placed
    /// nodes were not found in the collision tree; null without a cap whose file has collision data.</summary>
    public (IReadOnlyList<NifCollision.CapModel> Models, int Missing)? CapCollisionOf(Node3D visual)
    {
        if (!looks.TryGetValue(visual, out var l) || !l.Parts.TryGetValue(EquipSlot.CP, out var cap)) return null;
        var models = CapModels(l, cap, out int missing);
        return models == null ? null : (models, missing);
    }

    /// <summary>Runs the test of a worn hair and cap again and says how long it took, in ms (the pony census).</summary>
    public double PonyTestMs(Node3D visual)
    {
        if (!looks.TryGetValue(visual, out var l)) return 0;
        long from = System.Diagnostics.Stopwatch.GetTimestamp();
        HidePony(l);
        return System.Diagnostics.Stopwatch.GetElapsedTime(from).TotalMilliseconds;
    }

    void HidePony(BuiltLook look)
    {
        if (!look.Parts.TryGetValue(EquipSlot.HR, out var hair) || hair.Ponies.Count == 0) return;
        // a cap that carries a tag is not in the parts (FUN_1411dc670)
        var cap = look.Parts.TryGetValue(EquipSlot.CP, out var worn) ? CapModels(look, worn, out _) : null;
        HashSet<string> cut = null;
        bool changed = false;
        foreach (var pony in hair.Ponies)
        {
            pony.Hidden = false; pony.Unported = 0;
            if (cap != null && pony.Built.First is { } first && PonyTree(pony.Built) is { } tree
                && NodeOf(tree, pony.Built.Model, first.Key, null) is { } node)
                pony.Hidden = NifCollision.Touches(cap, new(node, SelfWorld(first, look.Skel)), out pony.Unported);
            foreach (var n in pony.Meshes)
            {
                if (!GodotObject.IsInstanceValid(n)) continue;
                bool shown = !pony.Hidden && !(cut ??= CutNames(look)).Contains((string)n.GetMeta(MeshMeta));
                if (n.Visible == shown) continue;
                n.Visible = shown;
                changed = true;
            }
        }
        if (!changed) return;
        foreach (var (n, glow) in hair.SiblingGlows)
            if (GodotObject.IsInstanceValid(n) && GodotObject.IsInstanceValid(glow)) glow.Visible = n.Visible;
        Look.FaceTexture.MeshSetsChanged();
    }

    /// <summary>The names of the meshes the worn items hide (itemmodel cutting).</summary>
    static HashSet<string> CutNames(BuiltLook look)
    {
        var cut = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var part in look.Parts.Values) foreach (var c in part.Cuts) cut.Add(c);
        return cut;
    }

    /// <summary>The tail's tree. Every tail of both data sets has collision data; for one without, the engine gives the meshes a
    /// box tree for the test (CreateCollisionData), so its file is read again for the triangles, once and only under a cap that
    /// can touch it.</summary>
    NifCollision PonyTree(KfmBuilt pony)
    {
        if (ModelBuilder.CollisionOf(pony.Model) is { } kept) return kept;
        if (bareTrees.TryGetValue(pony.Model, out var tree)) return tree;
        var (archive, entry, _) = NifKey(pony.NifPath);
        try { tree = NifCollision.Read(NifFile.Load(mb.Spec, packs.Read(archive, entry))); }
        catch (Exception ex) { tree = NifCollision.Of(); GD.PushWarning($"model {archive}/{entry} collision: {ex.Message}"); }
        bareTrees.AddOrUpdate(pony.Model, tree);
        return tree;
    }
    readonly System.Runtime.CompilerServices.ConditionalWeakTable<ModelData, NifCollision> bareTrees = new();

    static List<NifCollision.CapModel> CapModels(BuiltLook look, Part cap, out int missing)
    {
        missing = 0;
        if (!cap.CapFiles.Any(f => ModelBuilder.CollisionOf(f.Model) != null)) return null;
        var models = new List<NifCollision.CapModel>(cap.CapFiles.Count);
        foreach (var file in cap.CapFiles)
        {
            if (ModelBuilder.CollisionOf(file.Model) is not { } tree)
            {
                models.Add(new(null, file.IsKfm, Array.Empty<NifCollision.Placed>(), file.Model != null && NamesCap(file.Model)));
                continue;
            }
            var at = new Dictionary<NifCollision.Node, Xform>();
            var keys = new HashSet<string>();
            foreach (var r in cap.Roots)
            {
                if (r.ModelIndex != file.Index || !keys.Add(r.Key)) continue;
                if (NodeOf(tree, file.Model, r.Key, at) is { } node) at[node] = SelfWorld(r, look.Skel);
                else missing++;
            }
            // in the file's order, as vfunc_12 collects them
            models.Add(new(tree, file.IsKfm, tree.Roots.SelectMany(n => n.Below()).Where(at.ContainsKey)
                .Select(n => new NifCollision.Placed(n, at[n])).ToArray()));
        }
        return models;
    }

    static bool NamesCap(ModelData md) =>
        md.Bones.Any(b => (b.FileName ?? b.Name) is "CP" or "CPA") || md.Meshes.Any(m => (m.FileName ?? m.Name) is "CP" or "CPA");

    /// <summary>The tree's node of a <see cref="SelfRoot"/>'s key; of nodes with one name the next that is not taken yet.</summary>
    static NifCollision.Node NodeOf(NifCollision tree, ModelData md, string key, Dictionary<NifCollision.Node, Xform> taken)
    {
        if (key == "root") return tree.Roots.FirstOrDefault();
        string made = key[(key.IndexOf(':') + 1)..], name = made;
        if (key.StartsWith("bone:", StringComparison.Ordinal)) { if (md.Bones.FirstOrDefault(b => b.Name == made) is { FileName: { } f }) name = f; }
        else if (md.Meshes.FirstOrDefault(m => m.Name == made) is { FileName: { } f }) name = f;
        foreach (var root in tree.Roots)
            foreach (var n in root.Below())
                if (n.Name == name && taken?.ContainsKey(n) != true) return n;
        return null;
    }

    /// <summary>A self node's transform in the character skeleton's space, which is the file's.</summary>
    static Xform SelfWorld(SelfRoot r, Skeleton3D skel)
    {
        var t = ParentInSkeleton(r, skel) * LocalOf(r) * r.Rel.AffineInverse();
        float s = t.Basis.Column0.Length();
        if (s == 0) s = 1;
        Vector3 x = t.Basis.Column0 / s, y = t.Basis.Column1 / s, z = t.Basis.Column2 / s;
        return new Xform(new Vec3(t.Origin.X, t.Origin.Y, t.Origin.Z), new double[] { x.X, y.X, z.X, x.Y, y.Y, z.Y, x.Z, y.Z, z.Z }, s);
    }
}

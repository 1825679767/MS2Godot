using System;
using System.Collections.Generic;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.World;
using Ms2.Ui;

namespace Ms2Godot.World;

/// <summary>
/// The house layout plan's draws (our feature, <see cref="HouseLayout"/>): in the player's own house, each planned cube not
/// placed yet is its item's model at the planned cell and rotation, drawn as the client draws the cube in hand
/// (CNifCubeGuide / CKfmCubeGuide: the model at half alpha, <see cref="CubeGuidePose.Alpha"/>, no shadow); a planned cell
/// where the item stands at another rotation gets a yellow box, one where another item stands a red box, and a planned
/// item with no model to draw (an actor function cube) a blue box. Built cells draw nothing.
/// One node per planned item with one MultiMesh per model mesh holds a slot per planned cell of that item (the item's model
/// is looked up once): a place or a remove swaps the cell's slot out (the last slot moves into it) or appends one, and only
/// a group that outgrows its slots is built again. Nothing runs per frame: the plan's changes queue one deferred rebuild.
/// </summary>
public sealed partial class FieldCubes
{
    /// <summary>The own account id (live: the session's); the plan draws only in a house this account owns. Null: never.</summary>
    public Func<long> OwnAccount { get; set; }

    /// <summary>One planned item's draws: its node with one MultiMesh per model mesh (null: an item this layer draws no
    /// model of, drawn as marks), and a slot per drawn cell; the MultiMeshes hold <see cref="Capacity"/> instances and show
    /// the first <see cref="Slots"/>.Count.</summary>
    sealed class PlanGroup
    {
        public Node3D Node;
        public readonly List<(MultiMesh Mesh, Transform3D Local)> Parts = new();
        public readonly List<(int Key, int Rot)> Slots = new();
        public readonly Dictionary<int, int> SlotOf = new();
        public int Capacity;
    }

    HouseBlueprintPlan shownPlan;
    Node3D planRoot;
    MultiMeshInstance3D planMarks;
    readonly Dictionary<int, PlanGroup> planGroups = new();
    // the rebuild's working sets, kept between rebuilds: per item the pending cells (key -> rotation) and how many cells of
    // it the plan has in the house (a group's slot count), the groups that go, the marks
    readonly Dictionary<int, Dictionary<int, int>> planWant = new();
    readonly Dictionary<int, int> planInHouse = new();
    readonly List<int> planGone = new();
    readonly List<(int Key, Color Color, float Size)> planMarkList = new();
    bool planQueued;
    Callable? planRebuild;
    // the state boxes' mesh and material: two small resources shared by every field's cube layer for the process's life
    // (like the field's mesh cache), so a field change builds none
    static StandardMaterial3D markMaterial;
    static BoxMesh markBox;
    // a cube's basis at 0, 90, 180 and 270 degrees, as the cube's entity makes it (EntityOf: Rotation "0, 0, r", Scale 1)
    static Basis[] cellBases;

    static readonly Color WrongRotationMark = new(1f, 0.85f, 0.2f, 0.4f);
    static readonly Color OccupiedMark = new(1f, 0.3f, 0.25f, 0.4f);
    static readonly Color NoModelMark = new(0.45f, 0.75f, 1f, 0.4f);
    const float MarkOver = 156f, MarkInside = 136f;

    /// <summary>Planned cubes drawn as item models now (their instance count), and the marks.</summary>
    internal int PlanModelCopies { get; private set; }
    internal int PlanMarks { get; private set; }
    /// <summary>How many plan rebuilds ran, and the item groups (re)built by them.</summary>
    internal int PlanRebuilds { get; private set; }
    internal int PlanGroupsBuilt { get; private set; }
    internal Node3D PlanRoot => planRoot;
    /// <summary>The plan copy of a cell's item (its first mesh's instance transform), for the check; false when the cell
    /// draws no copy.</summary>
    internal bool TryPlanCopy(int itemId, int key, out Transform3D xf, out Transform3D local)
    {
        xf = local = default;
        if (!planGroups.TryGetValue(itemId, out var g) || g.Node == null || !g.SlotOf.TryGetValue(key, out int slot)) return false;
        xf = InstanceRows.Transform(g.Parts[0].Mesh, slot);
        local = g.Parts[0].Local;
        return true;
    }

    void AttachPlan()
    {
        HouseLayout.PlanChanged += OnLayoutPlan;
        cells.OwnerChanged += QueuePlan;   // a house whose owner is set without its area rule (SetHome without the info)
        OnLayoutPlan();
    }

    void DetachPlan()
    {
        HouseLayout.PlanChanged -= OnLayoutPlan;
        cells.OwnerChanged -= QueuePlan;
        ShowPlan(null);
        ClearPlanDraws();
    }

    void OnLayoutPlan() => ShowPlan(HouseLayout.Plan);

    void ShowPlan(HouseBlueprintPlan p)
    {
        if (ReferenceEquals(p, shownPlan)) return;
        if (shownPlan != null)
        {
            shownPlan.Changed -= QueuePlan;
            if (ReferenceEquals(shownPlan.Cells, cells)) shownPlan.Unbind();
        }
        shownPlan = p;
        // another plan: its groups are sized from it
        foreach (var g in planGroups.Values) FreeGroup(g);
        planGroups.Clear();
        planWant.Clear();
        if (p != null)
        {
            p.Changed += QueuePlan;
            p.Bind(cells);   // its refresh queues the draw
        }
        QueuePlan();
    }

    void QueuePlan()
    {
        if (planQueued) return;
        planQueued = true;
        planRebuild ??= Callable.From(RebuildPlan);
        planRebuild.Value.CallDeferred();
    }

    bool InOwnHouse() => cells.Owner != 0 && OwnAccount is { } own && cells.Owner == own();

    /// <summary>Runs a queued plan rebuild now (the check's timing); the deferred call then finds nothing queued.</summary>
    internal void FlushPlan() => RebuildPlan();

    void RebuildPlan()
    {
        if (!planQueued) return;
        planQueued = false;
        if (!attached) return;
        PlanRebuilds++;
        var p = shownPlan;
        foreach (var w in planWant.Values) w.Clear();
        planInHouse.Clear();
        var marks = planMarkList;
        marks.Clear();
        if (p != null && InOwnHouse())
            for (int i = 0; i < p.Count; i++)
            {
                var c = p.CubeAt(i);
                var state = p.StateAt(i);
                if (state == BlueprintCellState.Outside) continue;
                planInHouse[c.ItemId] = planInHouse.GetValueOrDefault(c.ItemId) + 1;
                switch (state)
                {
                    case BlueprintCellState.Pending:
                        if (!planWant.TryGetValue(c.ItemId, out var w)) planWant[c.ItemId] = w = new Dictionary<int, int>();
                        w[p.KeyAt(i)] = c.Rotation;
                        break;
                    case BlueprintCellState.WrongRotation: marks.Add((p.KeyAt(i), WrongRotationMark, MarkOver)); break;
                    case BlueprintCellState.Occupied: marks.Add((p.KeyAt(i), OccupiedMark, MarkOver)); break;
                }
            }
        // the items with nothing left to place go; the rest swap their changed cells
        planGone.Clear();
        foreach (var (item, g) in planGroups)
            if (!planWant.TryGetValue(item, out var w) || w.Count == 0) planGone.Add(item);
        foreach (int item in planGone)
            if (planGroups.Remove(item, out var g)) FreeGroup(g);
        int copies = 0;
        foreach (var (item, w) in planWant)
        {
            if (w.Count == 0) continue;
            // a group keeps its slots while the item's pending cells fit them (the swaps never hold more than the cells)
            if (!planGroups.TryGetValue(item, out var g) || (g.Node != null && w.Count > g.Capacity))
            {
                if (g != null) FreeGroup(g);
                planGroups[item] = g = BuildPlanItem(item, w, Math.Max(w.Count, planInHouse.GetValueOrDefault(item)));
                PlanGroupsBuilt++;
            }
            else if (g.Node != null) SwapCells(g, w);
            if (g.Node == null)
                foreach (int key in w.Keys) marks.Add((key, NoModelMark, MarkInside));
            else copies += g.Slots.Count;
        }
        PlanModelCopies = copies;
        SetPlanMarks(marks);
    }

    // the group's slots to the pending cells: a cell no longer pending (or at another rotation) is swapped out, the last
    // slot moving into its place, and a new one is appended; the MultiMeshes show the slots in use
    void SwapCells(PlanGroup g, Dictionary<int, int> want)
    {
        for (int i = g.Slots.Count - 1; i >= 0; i--)
        {
            var (key, rot) = g.Slots[i];
            if (want.TryGetValue(key, out int r) && r == rot) continue;
            int last = g.Slots.Count - 1;
            g.SlotOf.Remove(key);
            if (i != last)
            {
                var moved = g.Slots[last];
                g.Slots[i] = moved;
                g.SlotOf[moved.Key] = i;
                WriteSlot(g, i, moved.Key, moved.Rot);
            }
            g.Slots.RemoveAt(last);
        }
        foreach (var (key, rot) in want)
        {
            if (g.SlotOf.ContainsKey(key)) continue;
            int slot = g.Slots.Count;
            g.Slots.Add((key, rot));
            g.SlotOf[key] = slot;
            WriteSlot(g, slot, key, rot);
        }
        foreach (var (mm, _) in g.Parts) mm.VisibleInstanceCount = g.Slots.Count;
    }

    static void WriteSlot(PlanGroup g, int slot, int key, int rot)
    {
        var xf = CellTransform(key, rot);
        foreach (var (mm, local) in g.Parts) InstanceRows.SetTransform(mm, slot, xf * local);
    }

    /// <summary>A cube's transform at the cell and rotation (0, 90, 180 or 270), as <see cref="ModelBuilder.ToGodot"/> of its
    /// entity's (<see cref="EntityOf"/>): the cell's point times the rotation's basis.</summary>
    internal static Transform3D CellTransform(int key, int rot)
    {
        if (cellBases == null)
        {
            var b = new Basis[4];
            for (int i = 0; i < 4; i++)
            {
                var raw = new XEntity();
                raw.Props["Position"] = "0, 0, 0";
                raw.Props["Rotation"] = string.Format(System.Globalization.CultureInfo.InvariantCulture, "0, 0, {0}", i * 90);
                raw.Props["Scale"] = "1";
                b[i] = ModelBuilder.ToGodot(new FieldEntity { Raw = raw }.Transform).Basis;
            }
            cellBases = b;
        }
        var (x, y, z) = CubeCell.Unpack(key);
        return new Transform3D(cellBases[(((rot / 90) % 4) + 4) % 4], new Vector3(x * CubeCell.Size, y * CubeCell.Size, z * CubeCell.Size));
    }

    Node3D PlanParent()
    {
        if (planRoot == null || !GodotObject.IsInstanceValid(planRoot))
        {
            planRoot = new Node3D { Name = "LayoutPlan" };
            parent.AddChild(planRoot);
        }
        return planRoot;
    }

    /// <summary>One planned item's group: its model's meshes (as a placed cube of it draws them, <see cref="Build"/>, looked
    /// up once from the item's entity) with <paramref name="capacity"/> slots at half alpha, the pending cells in them; a
    /// group with no node for an item this layer draws no model of.</summary>
    PlanGroup BuildPlanItem(int itemId, Dictionary<int, int> want, int capacity)
    {
        var g = new PlanGroup { Capacity = capacity };
        int key0 = 0, rot0 = 0;
        foreach (var (k, r) in want) { key0 = k; rot0 = r; break; }
        var e0 = EntityOf(key0, itemId, rot0, out var d, count: false);
        if (e0 == null || d == null) return g;
        if (e0.Raw.ModelName == "MS2FunctionCubeKFM" || (e0.Flat != null && e0.Flat.Mixins.Contains("Actor"))) return g;
        var me = fb.PlacedModel(e0, d.InstallAsset);
        if (me == null) return g;
        var color = FieldBuilder.ColorOf(e0);
        var node = new Node3D { Name = "Plan" + itemId.ToString(System.Globalization.CultureInfo.InvariantCulture) };
        foreach (var (mesh, local) in me.Meshes)
        {
            if (mesh.Shimmer) continue;   // a shimmer mesh draws no colour (FieldCubes.Build)
            if (!meshes.TryGetValue((mesh, false), out var built)) meshes[(mesh, false)] = built = (fb.BuildFieldMesh(mesh, false), fb.GlowOf(mesh));
            var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, Mesh = built.Mesh, InstanceCount = capacity };
            for (int i = 0; i < capacity; i++) InstanceRows.SetColor(mm, i, color);
            g.Parts.Add((mm, local));
            node.AddChild(new MultiMeshInstance3D
            {
                Multimesh = mm,
                Layers = 1u | Field.KeyLit(mesh),
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                Transparency = 1f - CubeGuidePose.Alpha,
            });
        }
        if (g.Parts.Count == 0) { node.Free(); return g; }
        g.Node = node;
        PlanParent().AddChild(node);
        SwapCells(g, want);
        return g;
    }

    static void FreeGroup(PlanGroup g)
    {
        if (g.Node != null && GodotObject.IsInstanceValid(g.Node)) g.Node.QueueFree();
        g.Node = null;
    }

    // the state boxes: one MultiMesh of a unit box, per cell a colour and a size, centred on the cell (a cube stands on its
    // entity's point and is 150 high, FieldCollision.GeneratedBox)
    void SetPlanMarks(List<(int Key, Color Color, float Size)> marks)
    {
        PlanMarks = marks.Count;
        if (marks.Count == 0)
        {
            if (planMarks != null && GodotObject.IsInstanceValid(planMarks)) planMarks.Visible = false;
            return;
        }
        markBox ??= new BoxMesh { Size = Vector3.One };
        markMaterial ??= new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            VertexColorUseAsAlbedo = true,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
            DepthDrawMode = BaseMaterial3D.DepthDrawModeEnum.Disabled,
        };
        if (planMarks == null || !GodotObject.IsInstanceValid(planMarks))
        {
            planMarks = new MultiMeshInstance3D
            {
                Name = "Marks",
                MaterialOverride = markMaterial,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                Multimesh = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, Mesh = markBox },
            };
            PlanParent().AddChild(planMarks);
        }
        var mm = planMarks.Multimesh;
        if (mm.InstanceCount != marks.Count) mm.InstanceCount = marks.Count;
        for (int i = 0; i < marks.Count; i++)
        {
            var (x, y, z) = CubeCell.Unpack(marks[i].Key);
            float s = marks[i].Size;
            var at = new Vector3(x * CubeCell.Size, y * CubeCell.Size, z * CubeCell.Size + CubeCell.Size / 2f);
            InstanceRows.SetTransform(mm, i, new Transform3D(Basis.Identity.Scaled(new Vector3(s, s, s)), at));
            InstanceRows.SetColor(mm, i, marks[i].Color);
        }
        planMarks.Visible = true;
    }

    void ClearPlanDraws()
    {
        planGroups.Clear();
        planWant.Clear();
        if (planRoot != null && GodotObject.IsInstanceValid(planRoot)) planRoot.QueueFree();
        planRoot = null;
        planMarks = null;
        PlanModelCopies = 0;
        PlanMarks = 0;
    }
}

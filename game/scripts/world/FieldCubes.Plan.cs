using System;
using System.Collections.Generic;
using Godot;
using Ms2.Formats.Model;
using Ms2.Ui;

namespace Ms2Godot.World;

/// <summary>
/// The house layout plan's draws (our feature, <see cref="HouseLayout"/>): in the player's own house, each planned cube not
/// placed yet is its item's model at the planned cell and rotation, drawn as the client draws the cube in hand
/// (CNifCubeGuide / CKfmCubeGuide: the model at half alpha, <see cref="CubeGuidePose.Alpha"/>, no shadow); a planned cell
/// where the item stands at another rotation gets a yellow box, one where another item stands a red box, and a planned
/// item with no model to draw (an actor function cube) a blue box. Built cells draw nothing.
/// One node per planned item with one MultiMesh per model mesh holds every cell of that item, so a place or a remove
/// rebuilds only that item's copies. Nothing runs per frame: the plan's changes queue one deferred rebuild.
/// </summary>
public sealed partial class FieldCubes
{
    /// <summary>The own account id (live: the session's); the plan draws only in a house this account owns. Null: never.</summary>
    public Func<long> OwnAccount { get; set; }

    HouseBlueprintPlan shownPlan;
    Node3D planRoot;
    MultiMeshInstance3D planMarks;
    // per planned item: the pending cells (key, rotation) drawn and their node (null: drawn as marks)
    readonly Dictionary<int, (List<(int Key, int Rot)> Cells, Node3D Node)> planItems = new();
    bool planQueued;
    Callable? planRebuild;
    static StandardMaterial3D markMaterial;
    static BoxMesh markBox;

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

    void AttachPlan()
    {
        HouseLayout.PlanChanged += OnLayoutPlan;
        OnLayoutPlan();
    }

    void DetachPlan()
    {
        HouseLayout.PlanChanged -= OnLayoutPlan;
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
        if (p != null)
        {
            p.Changed += QueuePlan;
            p.Bind(cells);   // its refresh queues the draw
        }
        else QueuePlan();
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
        var want = new Dictionary<int, List<(int Key, int Rot)>>();
        var marks = new List<(int Key, Color Color, float Size)>();
        if (p != null && InOwnHouse())
            for (int i = 0; i < p.Count; i++)
            {
                var c = p.CubeAt(i);
                switch (p.StateAt(i))
                {
                    case BlueprintCellState.Pending:
                        if (!want.TryGetValue(c.ItemId, out var list)) want[c.ItemId] = list = new List<(int, int)>();
                        list.Add((p.KeyAt(i), c.Rotation));
                        break;
                    case BlueprintCellState.WrongRotation: marks.Add((p.KeyAt(i), WrongRotationMark, MarkOver)); break;
                    case BlueprintCellState.Occupied: marks.Add((p.KeyAt(i), OccupiedMark, MarkOver)); break;
                }
            }
        // the items whose pending cells changed go; the rest keep their copies
        List<int> gone = null;
        foreach (var (item, g) in planItems)
            if (!want.TryGetValue(item, out var now) || !SameCells(now, g.Cells)) (gone ??= new List<int>()).Add(item);
        if (gone != null)
            foreach (int item in gone)
            {
                if (planItems.Remove(item, out var g) && g.Node != null && GodotObject.IsInstanceValid(g.Node)) g.Node.QueueFree();
            }
        int copies = 0;
        foreach (var (item, now) in want)
        {
            if (!planItems.TryGetValue(item, out var g))
            {
                g = (now, BuildPlanItem(item, now));
                planItems[item] = g;
                PlanGroupsBuilt++;
            }
            if (g.Node == null)
                foreach (var (key, _) in g.Cells) marks.Add((key, NoModelMark, MarkInside));
            else copies += g.Cells.Count;
        }
        PlanModelCopies = copies;
        SetPlanMarks(marks);
    }

    static bool SameCells(List<(int Key, int Rot)> a, List<(int Key, int Rot)> b)
    {
        if (a.Count != b.Count) return false;
        for (int i = 0; i < a.Count; i++) if (a[i] != b[i]) return false;
        return true;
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

    /// <summary>One planned item's copies: its model's meshes (as a placed cube of it draws them, <see cref="Build"/>) with one
    /// copy per cell at half alpha; null for an item this layer draws no model of.</summary>
    Node3D BuildPlanItem(int itemId, List<(int Key, int Rot)> at)
    {
        var e0 = EntityOf(at[0].Key, itemId, at[0].Rot, out var d);
        if (e0 == null || d == null) return null;
        if (e0.Raw.ModelName == "MS2FunctionCubeKFM" || (e0.Flat != null && e0.Flat.Mixins.Contains("Actor"))) return null;
        var me = fb.PlacedModel(e0, d.InstallAsset);
        if (me == null) return null;
        var xfs = new Transform3D[at.Count];
        xfs[0] = ModelBuilder.ToGodot(e0.Transform);
        for (int i = 1; i < at.Count; i++)
            xfs[i] = EntityOf(at[i].Key, itemId, at[i].Rot, out _) is { } e ? ModelBuilder.ToGodot(e.Transform) : xfs[0];
        var color = FieldBuilder.ColorOf(e0);
        var node = new Node3D { Name = "Plan" + itemId.ToString(System.Globalization.CultureInfo.InvariantCulture) };
        foreach (var (mesh, local) in me.Meshes)
        {
            if (mesh.Shimmer) continue;   // a shimmer mesh draws no colour (FieldCubes.Build)
            if (!meshes.TryGetValue((mesh, false), out var built)) meshes[(mesh, false)] = built = (fb.BuildFieldMesh(mesh, false), fb.GlowOf(mesh));
            var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, Mesh = built.Mesh, InstanceCount = xfs.Length };
            for (int i = 0; i < xfs.Length; i++)
            {
                InstanceRows.SetTransform(mm, i, xfs[i] * local);
                InstanceRows.SetColor(mm, i, color);
            }
            node.AddChild(new MultiMeshInstance3D
            {
                Multimesh = mm,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                Transparency = 1f - CubeGuidePose.Alpha,
            });
        }
        if (node.GetChildCount() == 0) { node.Free(); return null; }
        PlanParent().AddChild(node);
        return node;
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
        mm.InstanceCount = marks.Count;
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
        planItems.Clear();
        if (planRoot != null && GodotObject.IsInstanceValid(planRoot)) planRoot.QueueFree();
        planRoot = null;
        planMarks = null;
        PlanModelCopies = 0;
        PlanMarks = 0;
    }
}

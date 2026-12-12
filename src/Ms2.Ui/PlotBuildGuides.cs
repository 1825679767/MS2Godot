using System;
using System.Collections.Generic;
using System.Numerics;

namespace Ms2.Ui;

/// <summary>
/// The build guide lines: CubeMapInformationService::FUN_1410cc160 (@0x1410cc160, cubemapinformationservice_3.cpp:5559-5635)
/// and its instanced Eff_Build_GuideLine_01 MS2PhysXProp (f2d8). While the own pc builds, every plot it may build on shows a
/// square frame on top of each of its cubes and a column of frames up to the plot's build height on each open +x and +y side
/// of its cubes; the plot's own boundary marks go away. The frames are made as one instancing
/// (HardwareInstancingService::FUN_1413d49f0) and destroyed as one (FUN_1413d5220) by <see cref="Draw"/> and <see cref="Remove"/>.
/// <para>Callers: PC::vfunc_135 for the own pc (pc.cpp:3083-3089: off when the cube mode becomes 0, on when it is set with a
/// craft mode other than the lift's 2) and FUN_1410c3670's tail (:4787-4794: off then on, after the build cells are rebuilt).
/// The client's "on" overwrites f2d8 without destroying the instancing it held, so a second "on" (a craft mode change while
/// building) leaves the first set drawn after the cube mode ends; here an "on" takes the old set down first.</para>
/// </summary>
public sealed class PlotBuildGuides
{
    /// <summary>A guide frame: its place (client space) and its rotation in degrees about x then z (the transform's
    /// FromEulerAnglesXYZ of the negated angles, as an entity's Rotation).</summary>
    public readonly record struct Guide(Vector3 Position, float RotX, float RotZ);

    /// <summary>The frame model (:5622-5624): a 150 x 150 square in the model's x-z plane.</summary>
    public const string Asset = "urn:gamebryo-scenegraph:Eff_Build_GuideLine_01";

    /// <summary>What the walk reads besides the cube map: the account (the local pc's GetAccountId), the owner pass of the
    /// house owner (IsHousingOwner) or the second owner (FUN_140930d20), the cube map's map id (f1b0) the owner table is keyed
    /// by, the group's sellType (FUN_1408a0890 on the field id: null without the map or the group), the field's indoor flag
    /// (f208->IsIndoor) and a group's build height (indoors the house height f2fc, else the field UGC map's heightLimit,
    /// 0 without it), and the boundary mark hide (FUN_1410ccc00(group, 0, 0)).</summary>
    public sealed class Context
    {
        public long AccountId;
        public Func<long, bool> OwnerPass;
        public int Block;
        public Func<int, int?> SellTypeOf;
        public bool Indoor;
        public Func<int, int> HeightOf;
        public Action<int> HideMarks;
    }

    readonly List<Guide> guides = new();
    readonly List<int> groups = new();
    readonly HashSet<int> seen = new();
    int[] keys = Array.Empty<int>();

    /// <summary>Makes the instancing of the frames; its handle, or null when none was made.</summary>
    public Func<IReadOnlyList<Guide>, object> Draw;
    /// <summary>Destroys an instancing <see cref="Draw"/> made.</summary>
    public Action<object> Remove;

    object handle;

    /// <summary>f2d8 holds an instancing (the "on" ran and made one).</summary>
    public bool Shown => handle != null;
    /// <summary>The frames of the last "on", in the client's order.</summary>
    public IReadOnlyList<Guide> Guides => guides;

    /// <summary>FUN_1410cc160(0) (:5632-5638): the instancing destroyed, when there is one.</summary>
    public void Off()
    {
        if (handle == null) return;
        var h = handle;
        handle = null;
        Remove?.Invoke(h);
    }

    /// <summary>FUN_1410cc160(1) (:5561-5631): the walk (<see cref="Walk"/>), then one instancing of every frame, also of
    /// none. A set already up is taken down first (see the class note).</summary>
    public void On(CubeCellMap cells, Context ctx)
    {
        Off();
        guides.Clear();
        Walk(cells, ctx, guides);
        handle = Draw?.Invoke(guides);
    }

    /// <summary>
    /// FUN_1410cc160(1)'s walk (:5564-5620). The fd8 groups in ascending order, group 0 skipped, that have an owner row
    /// (FindCubeOwner on f1b0) of the account or one the owner pass takes, and that the field's UGC map lists with sellType 0.
    /// Each such group first loses its boundary marks, then each of its map cube keys (ascending) goes to its run's base
    /// (FUN_1410b8980; none skips it); indoors a key below the area box's low corner (p300, all three axes) is skipped, and
    /// each base is taken once per group. A base gets the +x then the +y side: a side FUN_1410cba80 finds open (no cube, a
    /// cube of another group or of kind 0; a base not of kind 1 drops the side a cell) gets a column from FUN_1410cbb40
    /// mode 0 (+x turned 90 about z). Then the frame on the base: at its point, 150 up unless the base is of kind 2, turned
    /// 90 about x.
    /// </summary>
    public void Walk(CubeCellMap cells, Context ctx, List<Guide> into)
    {
        if (cells == null || ctx == null) return;
        groups.Clear();
        foreach (int g in cells.Groups) groups.Add(g);
        groups.Sort();
        var low = cells.Bounds is { } b ? (b.MinX, b.MinY, b.MinZ) : (0, 0, 0);   // p300 starts at 0 (:192)
        foreach (int group in groups)
        {
            if (group == 0) continue;
            if (cells.Plots.FindOwner(group, ctx.Block) is not { } owner) continue;
            if (ctx.SellTypeOf?.Invoke(group) is not int sell || sell != 0) continue;
            if (owner.OwnerId != ctx.AccountId && ctx.OwnerPass?.Invoke(owner.OwnerId) != true) continue;
            ctx.HideMarks?.Invoke(group);
            var set = cells.GroupKeySet(group);
            if (set == null) continue;
            if (keys.Length < set.Count) keys = new int[set.Count];
            set.CopyTo(keys);
            Array.Sort(keys, 0, set.Count);
            int height = ctx.HeightOf?.Invoke(group) ?? 0;
            seen.Clear();
            for (int i = 0; i < set.Count; i++)
            {
                var cell = CubeCell.Unpack(keys[i]);
                if (!cells.TryRunBase(cell, out var t, out var at)) continue;
                if (ctx.Indoor && !(cell.X >= low.Item1 && cell.Y >= low.Item2 && cell.Z >= low.Item3)) continue;
                if (!seen.Add(CubeCell.Key(at.X, at.Y, at.Z))) continue;
                var guide = Point(at);
                Side(cells, t.Kind, group, guide, (at.X + 1, at.Y, at.Z), 90f, height, into);
                Side(cells, t.Kind, group, guide, (at.X, at.Y + 1, at.Z), 0f, height, into);
                if (t.Kind != 2) guide.Z += 150f;
                into.Add(new Guide(guide, 90f, 0f));
            }
        }
    }

    // FUN_1410cba80 then FUN_1410cbb40 mode 0 (:4686-4710): the side cell's point moved 75 toward the base's, 150 up, then
    // one frame per level 0 .. height-1 at 150 * level + 75 above that
    static void Side(CubeCellMap cells, int kind, int group, Vector3 walk, (int X, int Y, int Z) side, float rotZ, int height,
        List<Guide> into)
    {
        if (cells.TryCubeAtCell(side, out var c) && c.Group == group && c.Kind != 0) return;
        if (kind != 1)
        {
            walk.Z -= CubeCell.Size;
            side.Z -= 1;
        }
        var at = Point(side);
        var dir = walk - at;
        float len = dir.Length();
        if (len > 0) dir /= len;   // NiPoint3::Unitize leaves a zero vector as it is
        at += dir * 75f;
        at.Z += 150f;
        for (int i = 0; i < height; i++)
            into.Add(new Guide(new Vector3(at.X, at.Y, at.Z + i * 150f + 75f), 0f, rotZ));
    }

    static Vector3 Point((int X, int Y, int Z) c) => new(c.X * CubeCell.Size, c.Y * CubeCell.Size, c.Z * CubeCell.Size);
}

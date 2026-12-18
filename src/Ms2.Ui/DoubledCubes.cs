using Ms2.Formats.Model;
using Ms2.Formats.World;
using Ms2.Net.Packets;

namespace Ms2.Ui;

/// <summary>
/// The map cubes a field draws where its xblock has two or more MS2CubeProp entities at one position (Summer Leaf Hill,
/// 63000056_CS, has three such cells; KMS has 546 such positions on 79 maps, GMS2 474 on 72, and of their cubes 428 on KMS and
/// 359 on GMS2 have the world box and shape of a cube before them there; Ms2.Ui.Tests/DoubledCubesTests).
/// The client's cube map keeps the first cube of a cell (FUN_1410c1330, cubemapinformationservice_3.cpp, which takes the cell
/// through FUN_1408a1430 and its key through FUN_1408a03c0, and returns null for a cell already taken) and does nothing more
/// with the later one's entity (FUN_1410cf160 @0x1410cf160, :4027-4051), so the client draws both, opaque, with z test and
/// write (ZFlags 15), and where their faces lie in one plane they z-fight there as they did here as the camera turned
/// (GitHub issue #211; on a still client the first one's picture held over a burst, client capture
/// 63000056_1042_719_1651_cubedup, which the draw order and the LESSEQUAL test explain).
/// <para>Ours, not the client's: of an opaque pair with the same world box (each side within <see cref="SameBoxUnits"/>) and
/// shape, a full block first (<see cref="CubeShape.Full"/>) or the same model shape turned the same way, only the first is
/// drawn, which removes the flicker and leaves the picture the still client shows. Its collision stays (the client keeps
/// its actors). A cube of another shape at the position (a stair under a floor, a block under a pully board, a part slope
/// with a block's box, two slopes turned apart) or a blended one (a fluid or a model with an alpha blended mesh, such as
/// water over a block) neither hides nor is hidden: its faces do not lie on the other's, so leaving it out would leave
/// solid geometry with no picture.</para>
/// <para>Only a plain cube takes part, one shown that nothing hides or moves after the load; these exclusions are ours too
/// (entities whose visibility other systems switch): a trigger mesh or cube (its event shows and hides it), an object weapon
/// (picked up), a vibrate object (breaks), a lift, a ugc banner, a breakable or a hide and seek entity keeps its draw and
/// takes no position. A house or plot field's map cube under an owner's cube is not handled (the later one would stay
/// hidden under the owner's cube); no field has one (0 doubled cubes in a plot group, KMS and GMS2).</para>
/// Cleared with the field build that holds it.
/// </summary>
public sealed class DoubledCubes
{
    /// <summary>Two world boxes whose sides are all within this many units are one box.</summary>
    public const double SameBoxUnits = 1;

    /// <summary>Two placements turned within this much (each rotation matrix entry, about a degree) are turned one way.</summary>
    public const double SameTurn = 0.02;

    readonly Dictionary<Vec3, List<Drawn>> drawn = new();

    readonly record struct Drawn(Vec3 Min, Vec3 Max, CubeShape Shape, Xform At);

    /// <summary>A shown MS2CubeProp that nothing hides, moves or breaks after the field load.</summary>
    public static bool Plain(FieldEntity e) =>
        e.HasMixin("MS2CubeProp") && e.Bool("IsVisible", true) && !e.Bool("IsObjectWeapon")
        && TriggerObjects.KindOf(e.HasMixin) == null
        && !FieldVibrates.Registers(e) && !e.HasMixin(LiftableObjects.Model) && !e.HasMixin(MouseInteract.UgcBannerMixin)
        && !e.HasMixin(BreakableObjects.Model)
        && !(e.HasMixin("MS2MapProperties") && e.Number("ObjectSearchIndex") is double n && n > 0);

    /// <summary>Two boxes are one when each side is within <see cref="SameBoxUnits"/>.</summary>
    public static bool SameBox(Vec3 min, Vec3 max, Vec3 otherMin, Vec3 otherMax) =>
        Near(min.X, otherMin.X) && Near(min.Y, otherMin.Y) && Near(min.Z, otherMin.Z)
        && Near(max.X, otherMax.X) && Near(max.Y, otherMax.Y) && Near(max.Z, otherMax.Z);

    static bool Near(double a, double b) => Math.Abs(a - b) <= SameBoxUnits;

    static bool Turned(double[] a, double[] b)
    {
        for (int i = 0; i < 9; i++)
            if (Math.Abs(a[i] - b[i]) > SameTurn) return false;
        return true;
    }

    /// <summary>Of two cubes with one world box, the later one (<paramref name="later"/> placed at <paramref name="laterAt"/>)
    /// draws nothing the first one does not: the first is a full block, which holds whatever shares its box, or both have one
    /// shape (triangles, and area within 1 %) turned the same way.</summary>
    public static bool Hides(CubeShape first, Xform firstAt, CubeShape later, Xform laterAt)
    {
        if (first.Full) return true;
        if (later.Triangles != first.Triangles) return false;
        double a = later.Area * laterAt.S * laterAt.S, b = first.Area * firstAt.S * firstAt.S;
        return Math.Abs(a - b) <= 0.01 * Math.Max(a, b) && Turned(laterAt.R, firstAt.R);
    }

    /// <summary>Takes a drawn model's entity in the field's entity order with its world box (<paramref name="min"/>,
    /// <paramref name="max"/>) and its model's shape: true when it is a plain opaque cube that an earlier plain opaque cube at
    /// its position with its box hides (<see cref="Hides"/>), so its draw is left out. A blended one
    /// (<paramref name="blended"/>) or one that is not plain is never left out and leaves out nothing.</summary>
    public bool Covers(FieldEntity e, Vec3 min, Vec3 max, bool blended, CubeShape shape)
    {
        if (blended || !Plain(e)) return false;
        var t = e.Transform;
        if (!drawn.TryGetValue(e.Position, out var boxes))
        {
            drawn[e.Position] = new List<Drawn> { new(min, max, shape, t) };
            return false;
        }
        foreach (var d in boxes)
            if (SameBox(min, max, d.Min, d.Max) && Hides(d.Shape, d.At, shape, t)) return true;
        boxes.Add(new(min, max, shape, t));
        return false;
    }

    /// <summary>The positions taken so far.</summary>
    public int Count => drawn.Count;

    public void Clear() => drawn.Clear();
}

/// <summary>A cube model's shape as <see cref="DoubledCubes"/> compares it: its triangles, their area in model space and
/// whether they cover its box's faces (<see cref="Full"/>).</summary>
public readonly record struct CubeShape(int Triangles, double Area, bool Full)
{
    /// <summary>The share of its box's surface a full block's triangles cover: the bevelled ground and floor blocks cover
    /// 0.98 of it, a part slope (ca/tr/ic_deform_*) 0.72, tr_deform_brick_A01 0.89.</summary>
    public const double FullShare = 0.95;

    /// <summary>The model's triangle meshes as the field build places them (each at its node, a skinned one posed, under the
    /// root; FieldBuilder's ModelEntry.Bounds).</summary>
    public static CubeShape Of(ModelData md)
    {
        int tris = 0;
        double area = 0, x0 = 0, y0 = 0, z0 = 0, x1 = 0, y1 = 0, z1 = 0;
        bool first = true;
        foreach (var m0 in md.Meshes)
        {
            if (m0.Positions == null || m0.Indices == null) continue;
            var m = m0.Skinned ? md.Posed(m0) : m0;
            var world = m.Skinned ? Xform.Identity : (m.ParentBone >= 0 ? md.Bones[m.ParentBone].World : Xform.Identity).Compose(m.Local);
            var local = md.RootLocal.R == null ? world : md.RootLocal.Compose(world);
            var pos = m.Positions;
            Vec3 P(int i) => local.Apply(new Vec3(pos[i * 3], pos[i * 3 + 1], pos[i * 3 + 2]));
            for (int i = 0; i + 2 < pos.Length; i += 3)
            {
                var p = local.Apply(new Vec3(pos[i], pos[i + 1], pos[i + 2]));
                if (first) { (x0, y0, z0, x1, y1, z1) = (p.X, p.Y, p.Z, p.X, p.Y, p.Z); first = false; continue; }
                x0 = Math.Min(x0, p.X); y0 = Math.Min(y0, p.Y); z0 = Math.Min(z0, p.Z);
                x1 = Math.Max(x1, p.X); y1 = Math.Max(y1, p.Y); z1 = Math.Max(z1, p.Z);
            }
            for (int i = 0; i + 2 < m.Indices.Length; i += 3)
            {
                var a = P(m.Indices[i]);
                var u = P(m.Indices[i + 1]) - a;
                var v = P(m.Indices[i + 2]) - a;
                double cx = u.Y * v.Z - u.Z * v.Y, cy = u.Z * v.X - u.X * v.Z, cz = u.X * v.Y - u.Y * v.X;
                area += Math.Sqrt(cx * cx + cy * cy + cz * cz) / 2;
                tris++;
            }
        }
        double dx = x1 - x0, dy = y1 - y0, dz = z1 - z0, box = 2 * (dx * dy + dy * dz + dx * dz);
        return new CubeShape(tris, area, box > 0 && area >= FullShare * box);
    }
}

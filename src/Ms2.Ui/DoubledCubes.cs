using Ms2.Formats.Model;
using Ms2.Formats.World;
using Ms2.Net.Packets;

namespace Ms2.Ui;

/// <summary>
/// The map cubes a field draws where its xblock has two or more MS2CubeProp entities at one position (Summer Leaf Hill,
/// 63000056_CS, has three such cells; KMS has 547 such positions on 80 maps, GMS2 474 on 72, and of their cubes 441 on KMS and
/// 369 on GMS2 have the world box of a cube before them there; Ms2.Ui.Tests/DoubledCubesTests).
/// The client's cube map keeps the first cube of a cell (FUN_1410c1330, cubemapinformationservice_3.cpp, which takes the cell
/// through FUN_1408a1430 and its key through FUN_1408a03c0, and returns null for a cell already taken) and does nothing more
/// with the later one's entity (FUN_1410cf160 @0x1410cf160, :4027-4051), so the client draws both, opaque, with z test and
/// write (ZFlags 15), and where their faces lie in one plane they z-fight there as they did here as the camera turned
/// (GitHub issue #211; on a still client the first one's picture held over a burst, client capture
/// 63000056_1042_719_1651_cubedup, which the draw order and the LESSEQUAL test explain).
/// <para>Ours, not the client's: of an opaque pair with the same world box (each side within <see cref="SameBoxUnits"/>) only
/// the first is drawn, which removes the flicker and leaves the picture the still client shows. Its collision stays (the
/// client keeps its actors). A cube of another shape at the position (a stair under a floor, a block under a pully board)
/// or a blended one (a fluid or a model with an alpha blended mesh, such as water over a block) neither hides nor is hidden:
/// its faces do not lie on the other's, so leaving it out would leave solid geometry with no picture.</para>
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

    readonly Dictionary<Vec3, List<(Vec3 Min, Vec3 Max)>> drawn = new();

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

    /// <summary>Takes a drawn model's entity in the field's entity order with its world box (<paramref name="min"/>,
    /// <paramref name="max"/>): true when it is a plain opaque cube whose box an earlier plain opaque cube at its position
    /// has, so its draw is left out. A blended one (<paramref name="blended"/>) or one that is not plain is never left out and
    /// leaves out nothing.</summary>
    public bool Covers(FieldEntity e, Vec3 min, Vec3 max, bool blended)
    {
        if (blended || !Plain(e)) return false;
        if (!drawn.TryGetValue(e.Position, out var boxes))
        {
            drawn[e.Position] = new List<(Vec3, Vec3)> { (min, max) };
            return false;
        }
        foreach (var (bMin, bMax) in boxes)
            if (SameBox(min, max, bMin, bMax)) return true;
        boxes.Add((min, max));
        return false;
    }

    /// <summary>The positions taken so far.</summary>
    public int Count => drawn.Count;

    public void Clear() => drawn.Clear();
}

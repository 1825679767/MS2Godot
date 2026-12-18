using System.Linq;
using Ms2.Formats.Pack;
using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// An opaque map cube with the world box of an earlier one at its position is not drawn (<see cref="DoubledCubes"/>, GitHub
/// issue #211): the two tops in one plane fought for each pixel as the camera turned. A cube of another shape there or a
/// blended one stays drawn: leaving it out would leave its collision with no picture.
/// </summary>
[DataFixture]
public class DoubledCubesTests
{
    static FieldEntity Cube(string model, string pos, params string[] mixins)
    {
        var flat = new FlatModel { Name = "MS2MapProp" };
        flat.Mixins.Add("MS2CubeProp");
        flat.Mixins.Add("Mesh");
        foreach (var m in mixins) flat.Mixins.Add(m);
        var raw = new XEntity { Id = model, ModelName = model, Name = model };
        raw.Props["Position"] = pos;
        return new FieldEntity { Raw = raw, Flat = flat };
    }

    static readonly (Vec3 Min, Vec3 Max) Block = (new Vec3(-75, -75, 0), new Vec3(75, 75, 150));

    static (Vec3 Min, Vec3 Max) At((Vec3 Min, Vec3 Max) b, FieldEntity e) => (b.Min + e.Position, b.Max + e.Position);

    // a bevelled ground block (44 triangles, 0.98 of its box's surface) and a part slope (ca/tr/ic_deform_*: 32 triangles,
    // 0.72 of it), areas in units squared
    static readonly CubeShape FullBlock = new(44, 5.88 * 22500, true);
    static readonly CubeShape Slope = new(32, 4.35 * 22500, false);

    static bool Covers(DoubledCubes d, FieldEntity e, (Vec3 Min, Vec3 Max) box, bool blended = false, CubeShape? shape = null)
    {
        var w = At(box, e);
        return d.Covers(e, w.Min, w.Max, blended, shape ?? FullBlock);
    }

    static FieldEntity Turned(FieldEntity e, double z)
    {
        e.Raw.Props["Rotation"] = $"0, 0, {z}";
        return e;
    }

    // Summer Leaf Hill's cell under the player (63000056_CS, cell 7, 4, 10): he_ground_grass_E05 first, el_ground_grass_A04
    // second, both at 1050, 600, 1500 with one box; the still client shows the first one's blue flowers
    [Test]
    public void TheSecondCubeWithOneBoxAtOnePositionIsNotDrawn()
    {
        var d = new DoubledCubes();
        var first = Cube("he_ground_grass_E05_", "1050, 600, 1500");
        var second = Cube("el_ground_grass_A04_", "1050, 600, 1500");
        var next = Cube("he_ground_grass_E05_", "1200, 600, 1500");
        Assert.That(Covers(d, first, Block), Is.False, "the first cube draws");
        Assert.That(Covers(d, second, (Block.Min + new Vec3(0.5, 0, 0), Block.Max)), Is.True, "the second with its box (within a unit) does not");
        Assert.That(Covers(d, next, Block), Is.False, "a cube at the next position draws");
        Assert.That(Covers(d, Cube("he_ground_grass_E05_", "1050, 600, 1500"), Block), Is.True, "a third one at it neither");
        d.Clear();
        Assert.That(d.Count, Is.Zero);
        Assert.That(Covers(d, second, Block), Is.False, "a new build starts empty");
    }

    // a cube one unit off is in the same cell (the cube map keeps one of them) but is a different position: it draws
    [Test]
    public void ACubeOfTheSameCellAtAnotherPositionDraws()
    {
        var d = new DoubledCubes();
        Assert.That(Covers(d, Cube("a", "1050, 600, 1500"), Block), Is.False);
        Assert.That(Covers(d, Cube("b", "1051, 600, 1500"), Block), Is.False);
    }

    // the pairs whose later cube is solid under or inside a picture of another shape (KMS 99999932 at -1500, 2100, 2400:
    // ke_deform_stair_A01 under ke_floor_asphalt_G01; 02000388_bf: pe_deform_wood_A01 under ca_fi_cubric_pullyboard_A01)
    // and a blended cube over an opaque one: each stays drawn, as does a third cube with the box of the second
    [Test]
    public void AStairUnderAFloorAndWaterOverABlockStayDrawn()
    {
        const string at = "-1500, 2100, 2400";
        var d = new DoubledCubes();
        Assert.That(Covers(d, Cube("ke_floor_asphalt_G01_", at), Block), Is.False);
        var stair = (Block.Min, new Vec3(75, 75, 179));
        Assert.That(Covers(d, Cube("ke_deform_stair_A01_", at), stair), Is.False, "the stair sticks out of the floor: drawn");
        Assert.That(Covers(d, Cube("ke_deform_stair_A01_", at), stair), Is.True, "a second stair with its box is not");
        var board = (new Vec3(-75, -75, 133), new Vec3(75, 75, 157));
        var wood = (new Vec3(-71, -72, -1), new Vec3(72, 71, 150));
        Assert.That(Covers(d, Cube("ca_fi_cubric_pullyboard_A01_", "-2250, 1050, 1800"), board), Is.False);
        Assert.That(Covers(d, Cube("pe_deform_wood_A01_", "-2250, 1050, 1800"), wood), Is.False, "the block under the board: drawn");

        const string pool = "0, 0, 0";
        Assert.That(Covers(d, Cube("block", pool), Block), Is.False);
        Assert.That(Covers(d, Cube("water", pool), Block, blended: true), Is.False, "water over the block: drawn");
        Assert.That(Covers(d, Cube("water", pool), Block, blended: true), Is.False, "a second water: drawn too");
        const string wet = "150, 0, 0";
        Assert.That(Covers(d, Cube("water", wet), Block, blended: true), Is.False);
        Assert.That(Covers(d, Cube("block", wet), Block), Is.False, "a block under water takes no box from it: drawn");
    }

    // 02000311_bf at 600, -450, 4050: ic_deform_ice_A01 at Z 90 and ic_deform_snow_D01 at Z 270, one box, the slopes facing
    // apart; each half of the cell is solid, so both draw. The same slope turned the same way draws nothing more
    [Test]
    public void TwoSlopesTurnedApartBothDraw()
    {
        const string at = "600, -450, 4050";
        var d = new DoubledCubes();
        Assert.That(Covers(d, Turned(Cube("ic_deform_ice_A01_", at), 90), Block, shape: Slope), Is.False);
        Assert.That(Covers(d, Turned(Cube("ic_deform_snow_D01_", at), 270), Block, shape: Slope), Is.False, "turned 180 degrees: drawn");
        Assert.That(Covers(d, Turned(Cube("ic_deform_snow_D01_", at), 90), Block, shape: Slope), Is.True, "turned as the first: not drawn");
        Assert.That(Covers(d, Turned(Cube("tr_deform_brick_A01_", at), 90), Block, shape: new CubeShape(64, 5.34 * 22500, false)), Is.False,
            "another shape with the box: drawn");
    }

    // 02200001_dg and 52100305_qd at 2700, 1500, 2100: ca_deform_brick_A01 first, the full ca_ground_rock_C05 second; the
    // slope leaves the block's top wedge without a picture, so the block draws
    [Test]
    public void AFullBlockUnderASlopeFirstDraws()
    {
        const string at = "2700, 1500, 2100";
        var d = new DoubledCubes();
        Assert.That(Covers(d, Cube("ca_deform_brick_A01_", at), Block, shape: Slope), Is.False);
        Assert.That(Covers(d, Cube("ca_ground_rock_C05_", at), Block, shape: FullBlock), Is.False, "the block: drawn");
        Assert.That(Covers(d, Cube("ca_ground_rock_C05_", at), Block, shape: FullBlock), Is.True, "a second block: not drawn");
    }

    // a full block first holds whatever shares its box: the slope after it, turned any way, draws nothing more
    [Test]
    public void ASlopeInsideAFullBlockFirstIsNotDrawn()
    {
        const string at = "1050, 750, 1650";
        var d = new DoubledCubes();
        Assert.That(Covers(d, Cube("tr_floor_brick_C01_", at), Block, shape: FullBlock), Is.False);
        Assert.That(Covers(d, Turned(Cube("tr_deform_brick_C01_", at), 270), Block, shape: Slope), Is.True, "the slope: not drawn");
    }

    // a cube something hides, moves or breaks after the load keeps its draw and takes no position
    [Test]
    public void OnlyPlainShownCubesTakePart()
    {
        const string at = "0, 0, 0";
        var hidden = Cube("h", at);
        hidden.Raw.Props["IsVisible"] = "False";
        var weapon = Cube("w", at);
        weapon.Raw.Props["IsObjectWeapon"] = "True";
        var search = Cube("s", at, "MS2MapProperties");
        search.Raw.Props["ObjectSearchIndex"] = "3";
        var others = new[]
        {
            hidden, weapon, search,
            Cube("t", at, "MS2TriggerObject", "MS2TriggerCube"),
            Cube("m", at, "MS2TriggerObject", "MS2TriggerMesh"),
            Cube("l", at, LiftableObjects.Model),
            Cube("u", at, MouseInteract.UgcBannerMixin),
            Cube("b", at, BreakableObjects.Model),
        };
        foreach (var e in others) Assert.That(DoubledCubes.Plain(e), Is.False, e.ModelName);
        var d = new DoubledCubes();
        foreach (var e in others) Assert.That(Covers(d, e, Block), Is.False, e.ModelName + " first");
        Assert.That(Covers(d, Cube("p", at), Block), Is.False, "the plain one is the first plain one there");
        foreach (var e in others) Assert.That(Covers(d, e, Block), Is.False, e.ModelName + " after the plain one");
        Assert.That(d.Count, Is.EqualTo(1));
    }

    static string Reason(FieldEntity e) =>
        !e.Bool("IsVisible", true) ? "hidden" : e.Bool("IsObjectWeapon") ? "weapon"
        : Ms2.Net.Packets.TriggerObjects.KindOf(e.HasMixin) is { } k ? "trigger " + k
        : FieldVibrates.Registers(e) ? "vibrate" : e.HasMixin(LiftableObjects.Model) ? "lift"
        : e.HasMixin(MouseInteract.UgcBannerMixin) ? "banner" : e.HasMixin(BreakableObjects.Model) ? "breakable" : "search";

    static NifSpec Spec()
    {
        var nx = Environment.GetEnvironmentVariable("MS2_NIFXML");
        if (string.IsNullOrEmpty(nx))
            for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
                if (File.Exists(Path.Combine(dir.FullName, "MS2Godot.sln"))) { nx = Path.Combine(dir.FullName, "external", "nifxml", "nif.xml"); break; }
        if (string.IsNullOrEmpty(nx) || !File.Exists(nx)) Assert.Ignore("MS2_NIFXML is not set and external/nifxml is not checked out");
        return new NifSpec(nx);
    }

    /// <summary>The model's box in model space as the field build takes it (FieldBuilder's ModelEntry.Bounds: each mesh and
    /// line mesh at its node, a skinned one posed, under the root) and whether a mesh blends.</summary>
    static (Vec3 Min, Vec3 Max, bool Blend) ModelBox(ModelData md)
    {
        double x0 = 0, y0 = 0, z0 = 0, x1 = 0, y1 = 0, z1 = 0;
        bool first = true, blend = false;
        foreach (var m0 in md.Meshes.Concat(md.Lines))
        {
            var m = m0.Skinned ? md.Posed(m0) : m0;
            if (!m.Lines) blend |= m.AlphaBlendOn;
            var world = m.Skinned ? Xform.Identity : (m.ParentBone >= 0 ? md.Bones[m.ParentBone].World : Xform.Identity).Compose(m.Local);
            var local = md.RootLocal.Compose(world);
            for (int i = 0; i + 2 < m.Positions.Length; i += 3)
            {
                var p = local.Apply(new Vec3(m.Positions[i], m.Positions[i + 1], m.Positions[i + 2]));
                if (first) { (x0, y0, z0, x1, y1, z1) = (p.X, p.Y, p.Z, p.X, p.Y, p.Z); first = false; continue; }
                x0 = Math.Min(x0, p.X); y0 = Math.Min(y0, p.Y); z0 = Math.Min(z0, p.Z);
                x1 = Math.Max(x1, p.X); y1 = Math.Max(y1, p.Y); z1 = Math.Max(z1, p.Z);
            }
        }
        return (new Vec3(x0, y0, z0), new Vec3(x1, y1, z1), blend);
    }

    /// <summary>The box round the model box moved by the entity's transform (Godot's Transform3D * Aabb).</summary>
    static (Vec3 Min, Vec3 Max) WorldBox(Xform t, Vec3 min, Vec3 max)
    {
        var lo = new Vec3(double.MaxValue, double.MaxValue, double.MaxValue);
        var hi = new Vec3(double.MinValue, double.MinValue, double.MinValue);
        foreach (var x in new[] { min.X, max.X })
            foreach (var y in new[] { min.Y, max.Y })
                foreach (var z in new[] { min.Z, max.Z })
                {
                    var p = t.Apply(new Vec3(x, y, z));
                    lo = new Vec3(Math.Min(lo.X, p.X), Math.Min(lo.Y, p.Y), Math.Min(lo.Z, p.Z));
                    hi = new Vec3(Math.Max(hi.X, p.X), Math.Max(hi.Y, p.Y), Math.Max(hi.Z, p.Z));
                }
        return (lo, hi);
    }

    /// <summary>
    /// Every xblock in the entity order the field builds them, each map cube with its NIF's world box: a cube left out has
    /// the world box of a plain opaque cube drawn at its position that hides it (DoubledCubes.Hides), and no plain opaque cube
    /// is drawn at one position with a box and shape an earlier drawn one hides. Pinned: the maps with a shared position, the
    /// shared positions, the cubes left out, the later plain opaque cubes kept for another box, those kept with the box of an
    /// earlier one for another shape or turn (part slopes over a block, slopes turned apart) and the plain blended cubes kept
    /// beside another plain cube, and the maps of those kept for shape or turn (02000311_bf: 8 ice and snow slopes turned
    /// 180 degrees apart; the others a part slope first over a full block). The KMS pins hold on KMS2_DEV; a map only some
    /// sets hold (InSomeSets) is checked on its own. The cubes there that are not plain are the same 125 on both: 107
    /// loaded hidden, 10 vibrate objects, 8 object weapons.
    /// </summary>
    // xblocks that one KMS data set holds and another does not: 61000035_me_item (sw_fa_floor_marble_A02 twice at
    // 150, 3150, 900, one left out) is in the restored set and not in KMS2_DEV. Its own row (shared positions, left out,
    // kept for another box, for shape or turn, blended) is checked where it loads and kept out of the totals
    static readonly Dictionary<string, (int, int, int, int, int)> InSomeSets = new(StringComparer.OrdinalIgnoreCase)
    {
        ["61000035_me_item"] = (1, 1, 0, 0, 0),
    };

    [GameData]
    [DataCase("MS2_DATA", 79, 546, 428, 35, 12, 47, "02000311_bf 8, 02200001_dg 1, 52100305_qd 1, 84000004_wd 1, 99999932 1")]
    [DataCase("MS2_GMS2_DATA", 72, 474, 359, 35, 10, 44, "02000311_bf 8, 84000004_wd 1, 99999932 1")]
    public void EveryMapDrawsOneCubeOfEachSharedBox(string variable, int maps, int positions, int leftOut, int otherBox, int otherShape, int withBlend, string otherShapeMaps)
    {
        // the KMS numbers are the KMS data's: a run whose KMS slot holds the GMS2 data counts the GMS2 maps in the GMS2 case below
        if (variable == "MS2_DATA") DataSets.IgnoreWhenKmsSlotHoldsGms2Data("the KMS counts are not the GMS2 data's");
        using var packs = new PackSet(RcGap.Data(variable));
        var flats = new FlatLibrary(packs);
        var assets = AssetIndex.For(packs);
        var spec = Spec();
        var boxes = new Dictionary<string, (Vec3 Min, Vec3 Max, bool Blend, CubeShape Shape)?>(StringComparer.OrdinalIgnoreCase);
        int hitMaps = 0, shared = 0, covered = 0, noModel = 0, kept = 0, keptBlend = 0, keptShape = 0;
        var shapeRows = new List<string>();
        var shapeMaps = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var reasons = new SortedDictionary<string, int>(StringComparer.Ordinal);
        foreach (var x in packs.List(XBlock.Archive))
        {
            if (!x.StartsWith("xblock/", StringComparison.OrdinalIgnoreCase) || !x.EndsWith(".xblock", StringComparison.OrdinalIgnoreCase)) continue;
            FieldMap map;
            try { map = FieldMap.Load(packs, flats, Path.GetFileNameWithoutExtension(x)); } catch (Exception) { continue; }
            var d = new DoubledCubes();
            int c0 = covered, k0 = kept, s0 = keptShape, b0 = keptBlend;
            var drawn = new Dictionary<Vec3, List<(FieldEntity E, Vec3 Min, Vec3 Max, bool Blend, CubeShape Shape)>>();
            var all = new Dictionary<Vec3, int>();
            foreach (var e in map.Entities)
            {
                if (!e.HasMixin("MS2CubeProp")) continue;
                all[e.Position] = all.GetValueOrDefault(e.Position) + 1;
                // an entity whose NIF does not load draws nothing (FieldBuilder: me == null)
                var llid = FieldCollision.NifLlid(e);
                if (llid == null) { noModel++; continue; }
                if (!boxes.TryGetValue(llid, out var mb))
                {
                    mb = null;
                    try
                    {
                        var (archive, entry) = assets.Resolve(llid);
                        if (entry != null && packs.Exists(archive, entry))
                        {
                            var md = ModelData.Load(NifFile.Load(spec, packs.Read(archive, entry)));
                            var (bMin, bMax, bBlend) = ModelBox(md);
                            mb = (bMin, bMax, bBlend, CubeShape.Of(md));
                        }
                    }
                    catch (Exception) { mb = null; }
                    boxes[llid] = mb;
                }
                if (mb is not { } b) { noModel++; continue; }
                var (lo, hi) = WorldBox(e.Transform, b.Min, b.Max);
                bool blend = b.Blend || (e.HasMixin("Mesh") && e.Get("CubeType") == "Fluid");
                if (!drawn.TryGetValue(e.Position, out var l)) drawn[e.Position] = l = new();
                if (d.Covers(e, lo, hi, blend, b.Shape))
                {
                    covered++;
                    Assert.That(l.Any(o => !o.Blend && DoubledCubes.Plain(o.E) && DoubledCubes.SameBox(lo, hi, o.Min, o.Max)
                        && DoubledCubes.Hides(o.Shape, o.E.Transform, b.Shape, e.Transform)), Is.True,
                        $"{x} {e.Position} {e.ModelName}: left out under a drawn cube with its box and shape");
                    continue;
                }
                l.Add((e, lo, hi, blend, b.Shape));
            }
            int here = 0;
            foreach (var (p, n) in all)
            {
                if (n < 2) continue;
                here++;
                if (!drawn.TryGetValue(p, out var l)) continue;
                var opaque = l.Where(o => !o.Blend && DoubledCubes.Plain(o.E)).ToList();
                for (int j = 1; j < opaque.Count; j++)
                {
                    bool sameBox = false;
                    for (int i = 0; i < j; i++)
                    {
                        if (!DoubledCubes.SameBox(opaque[i].Min, opaque[i].Max, opaque[j].Min, opaque[j].Max)) continue;
                        if (!sameBox) shapeRows.Add($"{Path.GetFileNameWithoutExtension(x)} {p.X},{p.Y},{p.Z}: {opaque[i].E.ModelName}"
                            + $" Z {opaque[i].E.RotationDeg.Z} ({opaque[i].Shape.Triangles}) then {opaque[j].E.ModelName} Z {opaque[j].E.RotationDeg.Z} ({opaque[j].Shape.Triangles})");
                        sameBox = true;
                        Assert.That(DoubledCubes.Hides(opaque[i].Shape, opaque[i].E.Transform, opaque[j].Shape, opaque[j].E.Transform), Is.False,
                            $"{x} {p}: {opaque[j].E.ModelName} drawn under {opaque[i].E.ModelName}, which hides it");
                    }
                    if (sameBox) { keptShape++; shapeMaps[Path.GetFileNameWithoutExtension(x)] = shapeMaps.GetValueOrDefault(Path.GetFileNameWithoutExtension(x)) + 1; }
                    else kept++;
                }
                if (l.Count(o => DoubledCubes.Plain(o.E)) > 1) keptBlend += l.Count(o => o.Blend && DoubledCubes.Plain(o.E));
                foreach (var o in l)
                    if (!DoubledCubes.Plain(o.E)) reasons[Reason(o.E)] = reasons.GetValueOrDefault(Reason(o.E)) + 1;
            }
            if (here == 0) continue;
            var name = Path.GetFileNameWithoutExtension(x);
            var row = (here, covered - c0, kept - k0, keptShape - s0, keptBlend - b0);
            TestContext.Out.WriteLine($"  map {name}: {here} shared positions, {row.Item2} left out");
            if (InSomeSets.TryGetValue(name, out var only))
            {
                Assert.That(row, Is.EqualTo(only), $"{name}: the xblock only some data sets hold");
                (covered, kept, keptShape, keptBlend) = (c0, k0, s0, b0);
                continue;
            }
            hitMaps++;
            shared += here;
        }
        TestContext.Out.WriteLine($"{variable}: {hitMaps} maps, {shared} shared positions, {covered} cubes left out, {kept} later opaque cubes"
            + $" kept for another box, {keptShape} kept with a box before them for another shape or turn, {keptBlend} blended cubes kept beside another, {noModel} map cubes anywhere with no model; not plain there (kept as they are): "
            + string.Join(", ", reasons.Select(kv => $"{kv.Key} {kv.Value}")));
        foreach (var r in shapeRows) TestContext.Out.WriteLine("  kept for shape or turn: " + r);
        Assert.That((hitMaps, shared, covered, kept, keptShape, keptBlend), Is.EqualTo((maps, positions, leftOut, otherBox, otherShape, withBlend)));
        Assert.That(string.Join(", ", shapeMaps.Select(kv => $"{kv.Key} {kv.Value}")), Is.EqualTo(otherShapeMaps));
    }
}

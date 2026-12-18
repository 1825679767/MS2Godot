using System.Linq;
using Ms2.Formats.Pack;
using Ms2.Formats.Model;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The map cubes at a position an earlier map cube took are not drawn (<see cref="DoubledCubes"/>, GitHub issue #211): the
/// two opaque tops in one plane fought for each pixel as the camera turned, the client's picture is the first cube's.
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

    // Summer Leaf Hill's cell under the player (63000056_CS, cell 7, 4, 10): he_ground_grass_E05 first, el_ground_grass_A04
    // second, both at 1050, 600, 1500; the client shows the first one's blue flowers
    [Test]
    public void TheSecondCubeAtOnePositionIsNotDrawn()
    {
        var d = new DoubledCubes();
        var first = Cube("he_ground_grass_E05_", "1050, 600, 1500");
        var second = Cube("el_ground_grass_A04_", "1050, 600, 1500");
        var next = Cube("he_ground_grass_E05_", "1200, 600, 1500");
        Assert.That(d.Covers(first), Is.False, "the first cube draws");
        Assert.That(d.Covers(second), Is.True, "the second at its position does not");
        Assert.That(d.Covers(next), Is.False, "a cube at the next position draws");
        Assert.That(d.Covers(Cube("he_ground_grass_E05_", "1050, 600, 1500")), Is.True, "a third one at it neither");
        d.Clear();
        Assert.That(d.Count, Is.Zero);
        Assert.That(d.Covers(second), Is.False, "a new build starts empty");
    }

    // a cube one unit off is in the same cell (the cube map keeps one of them) but is a different position: it draws
    [Test]
    public void ACubeOfTheSameCellAtAnotherPositionDraws()
    {
        var d = new DoubledCubes();
        Assert.That(d.Covers(Cube("a", "1050, 600, 1500")), Is.False);
        Assert.That(d.Covers(Cube("b", "1051, 600, 1500")), Is.False);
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
        foreach (var e in others) Assert.That(d.Covers(e), Is.False, e.ModelName + " first");
        Assert.That(d.Covers(Cube("p", at)), Is.False, "the plain one is the first plain one there");
        foreach (var e in others) Assert.That(d.Covers(e), Is.False, e.ModelName + " after the plain one");
        Assert.That(d.Count, Is.EqualTo(1));
    }

    static string Reason(FieldEntity e) =>
        !e.Bool("IsVisible", true) ? "hidden" : e.Bool("IsObjectWeapon") ? "weapon"
        : Ms2.Net.Packets.TriggerObjects.KindOf(e.HasMixin) is { } k ? "trigger " + k
        : FieldVibrates.Registers(e) ? "vibrate" : e.HasMixin(LiftableObjects.Model) ? "lift"
        : e.HasMixin(MouseInteract.UgcBannerMixin) ? "banner" : e.HasMixin(BreakableObjects.Model) ? "breakable" : "search";

    /// <summary>
    /// Every xblock in the entity order the field builds them: each position two or more map cubes share draws exactly one
    /// of them when one is plain, the first plain one, and a cube left out always shares its position with the drawn one (the
    /// cubes of one cell at other positions are left alone). Pinned: the maps, the shared positions and the cubes left out. The
    /// cubes there that are not plain are the same 125 on both: 107 loaded hidden, 10 vibrate objects, 8 object weapons.
    /// </summary>
    [GameData]
    [DataCase("MS2_DATA", 80, 547, 542)]
    [DataCase("MS2_GMS2_DATA", 72, 474, 468)]
    public void EveryMapDrawsOneCubeAtEachSharedPosition(string variable, int maps, int positions, int leftOut)
    {
        using var packs = new PackSet(RcGap.Data(variable));
        var flats = new FlatLibrary(packs);
        int hitMaps = 0, shared = 0, covered = 0;
        var reasons = new SortedDictionary<string, int>(StringComparer.Ordinal);
        foreach (var x in packs.List(XBlock.Archive))
        {
            if (!x.StartsWith("xblock/", StringComparison.OrdinalIgnoreCase) || !x.EndsWith(".xblock", StringComparison.OrdinalIgnoreCase)) continue;
            FieldMap map;
            try { map = FieldMap.Load(packs, flats, Path.GetFileNameWithoutExtension(x)); } catch (Exception) { continue; }
            var d = new DoubledCubes();
            var drawn = new Dictionary<Vec3, List<FieldEntity>>();
            var all = new Dictionary<Vec3, int>();
            foreach (var e in map.Entities)
            {
                if (!e.HasMixin("MS2CubeProp")) continue;
                all[e.Position] = all.GetValueOrDefault(e.Position) + 1;
                if (d.Covers(e)) { covered++; continue; }
                if (!drawn.TryGetValue(e.Position, out var l)) drawn[e.Position] = l = new List<FieldEntity>();
                l.Add(e);
            }
            int here = 0;
            foreach (var (p, n) in all)
            {
                if (n < 2) continue;
                here++;
                var l = drawn[p];
                int plain = l.Count(DoubledCubes.Plain);
                Assert.That(plain, Is.EqualTo(1).Or.EqualTo(0), $"{x} {p}: one plain cube drawn");
                foreach (var e in l)
                    if (!DoubledCubes.Plain(e)) reasons[Reason(e)] = reasons.GetValueOrDefault(Reason(e)) + 1;
            }
            if (here == 0) continue;
            hitMaps++;
            shared += here;
        }
        TestContext.Out.WriteLine($"{variable}: {hitMaps} maps, {shared} shared positions, {covered} cubes left out; not plain there (kept as they are): "
            + string.Join(", ", reasons.Select(kv => $"{kv.Key} {kv.Value}")));
        Assert.That((hitMaps, shared, covered), Is.EqualTo((maps, positions, leftOut)));
    }
}

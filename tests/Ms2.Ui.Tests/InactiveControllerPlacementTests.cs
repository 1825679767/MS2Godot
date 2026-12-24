using System.Collections.Concurrent;
using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// Who starts the controllers a nif has inactive (<see cref="TimeCtl.Runs"/>), over every model nif and every placed entity. A trigger
/// mesh's record (triggeractioncli.cpp:643-686) and a switched instancing's shared root (meshinstancing.cpp:120-131) start them too; the
/// field here plays both as their files are. That holds while the inactive node controllers of the instanced props keep a constant pose,
/// and while a trigger mesh's (the ice patterns' pulse, <see cref="Pulse"/>) have at time 0, where a record without the animation flag
/// leaves them, the alpha the file stores, and no script of their field gives them the flag. Any other placed prop stands still.
/// </summary>
[DataFixture]
public class InactiveControllerPlacementTests
{
    static readonly string[] Archives = { "Map", "Npc", "Item", "Effect", "Path", "Character", "Camera" };
    const string Donation = "sf/indoor/sf_in_prop_donation_a01.nif", Pulse = "iceland/field/ic_fi_decal_pattern_a04.nif";

    static bool Moves(NifFile nif, NifStruct c) => c.IntOr("Interpolator", -1) is >= 0 and var i && nif.Blocks[(int)i].IntOr("Data", -1) >= 0;

    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void NoPlacedPropNeedsAnInactiveController(string env)
    {
        var spec = new NifSpec(CoupleEmotionTableTests.NifXmlPath());
        using var packs = new PackSet(DataSets.Dir());
        var bad = new ConcurrentBag<string>();
        // nif -> its inactive controllers would move a node, or anything at all
        var inactive = new ConcurrentDictionary<string, (bool Nodes, bool Any)>(StringComparer.OrdinalIgnoreCase);
        int read = 0;
        foreach (var archive in Archives.Select(a => "Resource/Model/" + a))
            Parallel.ForEach(packs.List(archive).Where(e => e.EndsWith(".nif", StringComparison.OrdinalIgnoreCase)), new ParallelOptions { MaxDegreeOfParallelism = 6 }, entry =>
            {
                var nif = NifFile.Load(spec, packs.Read(archive, entry));
                Interlocked.Increment(ref read);
                string name = archive + ":" + entry;
                bool still = false, nodes = false, any = false;
                foreach (var c in nif.Blocks.Where(b => b.ContainsKey("Next Controller")))
                {
                    if (c.ContainsKey("Phase") && c.Float("Phase") != 0) bad.Add($"{name}: a {c.Type} has a phase, which a start replaces");
                    bool xf = c.Type == "NiTransformController";
                    if (xf && (c.IntOr("Flags", 0) & TimeCtl.ManagerControlled) != 0 && c.IntOr("Interpolator", -1) >= 0) bad.Add($"{name}: a manager controlled transform has its own keys");
                    if (!TimeCtl.StartedOnly(c)) continue;
                    still = true;
                    nodes |= xf && Moves(nif, c);
                    any |= !xf || Moves(nif, c);
                }
                if (still) inactive[name] = (nodes, any);
            });
        Assert.That(bad, Is.Empty);
        Assert.That(inactive, Is.Not.Empty);

        var flats = new FlatLibrary(packs);
        var assets = new AssetIndex(packs);
        var moving = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var started = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);   // a trigger mesh's nif -> time 0 is as stored
        var scripts = packs.List("Xml").Where(n => n.StartsWith("trigger/", StringComparison.OrdinalIgnoreCase) && n.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
            .ToLookup(n => n.Split('/')[1], StringComparer.OrdinalIgnoreCase);
        int placed = 0;
        foreach (var x in packs.List(XBlock.Archive).Where(x => x.StartsWith("xblock/", StringComparison.OrdinalIgnoreCase) && x.EndsWith(".xblock", StringComparison.OrdinalIgnoreCase)))
        {
            string field = Path.GetFileNameWithoutExtension(x);
            HashSet<int> animated = null;
            foreach (var e in FieldMap.Load(packs, flats, field).Entities)
            {
                if (FieldCollision.NifLlid(e) is not { } llid) continue;
                var (archive, entry) = assets.Resolve(llid);
                if (archive == null || entry == null || !inactive.TryGetValue(archive + ":" + entry, out var moves)) continue;
                placed++;
                if (moves.Any && TriggerObjects.KindOf(e.HasMixin) is { } kind)
                {
                    if (!started.TryGetValue(entry, out bool same))
                        started[entry] = same = kind == TriggerObjectKind.Mesh && SameAtStart(NifFile.Load(spec, packs.Read(archive, entry)));
                    if (!same) bad.Add($"{x} {e.Name}: a record changes the {kind} of {entry} by its inactive controllers");
                    animated ??= TriggerMeshAnimationCensusTests.Scripts(packs, scripts[field].ToList()).Animated;
                    if (animated.Contains((int)e.Number("TriggerObjectID"))) bad.Add($"{x} {e.Name}: a script starts the inactive controllers of {entry}");
                }
                if (!moves.Nodes) continue;
                moving.Add(entry);
                if (e.Bool("UseInstancing")) bad.Add($"{x} {e.Name}: an instancing starts the inactive nodes of {entry}");
            }
        }
        TestContext.Out.WriteLine($"{env}: {read} nifs, {inactive.Count} with inactive controllers, {placed} placed entities use one; moving nodes held still: {string.Join(", ", moving)}; trigger meshes: {string.Join(", ", started.Keys)}");
        Assert.That(bad, Is.Empty);
        Assert.That(started.Keys, Is.EquivalentTo(new[] { Pulse }));
        Assert.That(moving, Is.EquivalentTo(new[] { Donation }));
    }

    // what a record without the animation flag leaves: every inactive controller is a material's alpha, whose keys start at the stored one
    static bool SameAtStart(NifFile nif)
    {
        if (nif.Blocks.Any(b => TimeCtl.StartedOnly(b) && b.Type != "NiAlphaController")) return false;
        var stored = ModelData.Load(nif, started: false).Meshes;
        var run = ModelData.Load(nif, started: true).Meshes;
        return stored.Zip(run).All(m => m.First.AlphaAnim != null || (m.Second.AlphaAnim?.At(0f) ?? m.Second.AlphaAtStart) == m.First.MaterialAlpha)
               && run.Any(m => m.AlphaAnim != null);
    }

    /// <summary>The donation machine's turning points are inactive, and nothing starts a placed prop's: they stand.</summary>
    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void AnInactivePropStandsStill(string env)
    {
        using var packs = new PackSet(DataSets.Dir());
        var nif = NifFile.Load(new NifSpec(CoupleEmotionTableTests.NifXmlPath()), packs.Read("Resource/Model/Map", Donation));
        Assert.That(KfAnimation.PropControllers(nif), Is.Null);
        Assert.That(KfAnimation.FromControllers(nif, started: true).Channels, Has.Count.EqualTo(7), "played as an effect");
    }
}

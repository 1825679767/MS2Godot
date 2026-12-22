using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The field entities whose model has shimmer meshes (ModelMesh.Shimmer), by the hide paths of the field build: trigger mesh
/// and cube objects, interact meshes, breakables, lifts, vibrate objects and fade targets. The client keeps a shimmer mesh in
/// its entity's scene graph, so app-culling the entity also drops it from the shimmer list (unit_14150c5e0.cpp:97-128 walks
/// the visible array only): each of these must hide its haze with its colour.
/// </summary>
[DataFixture]
public class ShimmerEntityCensusTests
{
    static bool MentionsShimmer(byte[] raw)
    {
        ReadOnlySpan<byte> w = "shimmer"u8;
        for (int i = 0; i + w.Length <= raw.Length; i++)
        {
            int k = 0;
            while (k < w.Length && (raw[i + k] | 0x20) == w[k]) k++;
            if (k == w.Length) return true;
        }
        return false;
    }

    static Ms2.Formats.Nif.NifSpec Spec()
    {
        var nx = Environment.GetEnvironmentVariable("MS2_NIFXML");
        if (string.IsNullOrEmpty(nx))
            for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
                if (File.Exists(Path.Combine(d.FullName, "MS2Godot.sln"))) { nx = Path.Combine(d.FullName, "external", "nifxml", "nif.xml"); break; }
        if (string.IsNullOrEmpty(nx) || !File.Exists(nx)) Assert.Ignore("MS2_NIFXML is not set and external/nifxml is not checked out");
        return new Ms2.Formats.Nif.NifSpec(nx);
    }

    static IEnumerable<string> Paths(FieldEntity e)
    {
        bool any = false;
        var kind = Ms2.Net.Packets.TriggerObjects.KindOf(e.HasMixin);
        if (kind is Ms2.Net.Packets.TriggerObjectKind.Mesh or Ms2.Net.Packets.TriggerObjectKind.Rope or Ms2.Net.Packets.TriggerObjectKind.Cube) { any = true; yield return "trigger " + kind; }
        else if (kind != null) { any = true; yield return "trigger " + kind + " (not drawn by trigger)"; }
        if (e.HasMixin("MS2InteractMesh")) { any = true; yield return "interact mesh"; }
        if (e.HasMixin("MS2Breakable")) { any = true; yield return "breakable"; }
        if (e.HasMixin(LiftableObjects.Model)) { any = true; yield return "liftable"; }
        if (FieldVibrates.Registers(e)) { any = true; yield return "vibrate"; }
        if (e.HasMixin("MS2MapProperties") && e.Bool("Transparency")) { any = true; yield return "fade target"; }
        if (!any) yield return "plain";
    }

    static (int Fields, int Entities, SortedDictionary<string, int> ByPath, List<string> Hideable) Census(string variable)
    {
        using var packs = new PackSet(RcGap.Data(variable));
        var flats = new FlatLibrary(packs);
        var assets = AssetIndex.For(packs);
        var spec = Spec();
        var shimmerOf = new Dictionary<string, (string Path, int Count)>(StringComparer.Ordinal);
        var byPath = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var hideable = new List<string>();
        int fields = 0, entities = 0;
        foreach (var x in packs.List(XBlock.Archive).Where(n => n.StartsWith("xblock/") && n.EndsWith(".xblock")).OrderBy(n => n, StringComparer.Ordinal))
        {
            string name = x["xblock/".Length..^".xblock".Length];
            FieldMap map;
            if (!SweepMap.TryLoad(packs, flats, name, out map)) { continue; }
            fields++;
            foreach (var e in map.Entities)
            {
                var llid = FieldCollision.NifLlid(e);
                if (llid == null) continue;
                if (!shimmerOf.TryGetValue(llid, out var s))
                {
                    s = (null, 0);
                    var (archive, entry) = assets.Resolve(llid);
                    if (archive != null && packs.Exists(archive, entry))
                    {
                        var raw = packs.Read(archive, entry);
                        if (MentionsShimmer(raw))
                        {
                            int n = ModelData.Load(Ms2.Formats.Nif.NifFile.Load(spec, raw)).Meshes.Count(m => m.Shimmer);
                            if (n > 0) s = (archive + "/" + entry, n);
                        }
                    }
                    shimmerOf[llid] = s;
                }
                if (s.Count == 0) continue;
                entities++;
                foreach (var p in Paths(e))
                {
                    byPath[p] = byPath.GetValueOrDefault(p) + 1;
                    if (p != "plain" && !p.EndsWith("(not drawn by trigger)"))
                        hideable.Add($"{name} {e.Name} {e.ModelName} {p} {s.Path} ({s.Count} shimmer)");
                }
            }
        }
        TestContext.Out.WriteLine($"{variable}: {fields} fields, {entities} entities with shimmer meshes, by path: " +
                                  string.Join(", ", byPath.Select(kv => $"{kv.Key} {kv.Value}")));
        foreach (var h in hideable) TestContext.Out.WriteLine("  " + h);
        return (fields, entities, byPath, hideable);
    }

    /// <summary>The census itself (slow: every field, every shimmer model loaded once); counts in the shimmer report.</summary>
    [Explicit, GameData, DataCase("MS2_DATA"), DataCase("MS2_GMS2_DATA")]
    public void ShimmerEntitiesByHidePath(string variable)
    {
        var (fields, entities, _, _) = Census(variable);
        Assert.That(fields, Is.GreaterThan(1000));
        Assert.That(entities, Is.GreaterThan(0));
    }
}

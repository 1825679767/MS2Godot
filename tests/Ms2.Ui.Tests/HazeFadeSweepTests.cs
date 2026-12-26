using System;
using System.Collections.Generic;
using System.Linq;
using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The haze meshes (ModelMesh.Shimmer) of the map entities something fades: a trigger, a vibrate, a breakable or a lift
/// (SetNodeAlpha @0x14098b3e0), or the camera (BGTransparencyMgr::Apply). SetNodeAlpha leaves a material with an
/// NiAlphaController alone (HasAlphaControllerProperty, alphaanimation.cpp:412-421, :497), so such a haze is not weakened by the
/// fade of its entity, and the client's look is the one of a haze that stays until the fade ends (TriggerFade).
/// </summary>
[DataFixture]
public class HazeFadeSweepTests
{
    /// <summary>Every haze that fades has the controller, but the one trigger mesh whose script shows it over 0.3 s
    /// (52000032's main.xml, set mesh 3004).</summary>
    [Test, GameData]
    public void AHazeThatFadesHasItsOwnAlphaController()
    {
        using var packs = new PackSet(DataSets.Dir());
        var flats = new FlatLibrary(packs);
        var assets = AssetIndex.For(packs);
        var spec = Spec();
        var haze = new Dictionary<string, List<ModelMesh>>(StringComparer.OrdinalIgnoreCase);
        var kinds = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var free = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var x in packs.List(XBlock.Archive).Where(n => n.StartsWith("xblock/") && n.EndsWith(".xblock")))
        {
            var field = x["xblock/".Length..^".xblock".Length];
            if (!SweepMap.TryLoad(packs, flats, field, out var map)) continue;
            foreach (var e in map.Entities)
            {
                var llid = e.Get("NifAsset");
                if (llid == null || !llid.StartsWith("urn:llid:", StringComparison.Ordinal)) continue;
                if (!haze.TryGetValue(llid, out var meshes))
                {
                    var (archive, entry) = assets.Resolve(llid);
                    try
                    {
                        if (archive != null && entry != null) meshes = ModelData.Load(NifFile.Load(spec, packs.Read(archive, entry))).Meshes.Where(m => m.Shimmer).ToList();
                    }
                    catch (Exception) { }   // a file the reader refuses is another sweep's finding
                    haze[llid] = meshes ??= new List<ModelMesh>();
                }
                if (meshes.Count == 0) continue;
                void Fades(string kind)
                {
                    kinds[kind] = kinds.GetValueOrDefault(kind) + 1;
                    if (meshes.Any(m => !m.HasAlphaController)) free.Add($"{kind} {field} {e.Get("TriggerObjectID")}");
                }
                if (TriggerObjects.KindOf(e.HasMixin) is TriggerObjectKind.Mesh or TriggerObjectKind.Rope) Fades("trigger");
                if (FieldVibrates.Registers(e)) Fades("vibrate");
                if (e.HasMixin("MS2Breakable")) Fades("breakable");
                if (e.HasMixin(LiftableObjects.Model)) Fades("lift");
                if (e.HasMixin("MS2MapProperties") && e.Bool("Transparency")) Fades("camera");
            }
        }
        TestContext.Out.WriteLine($"{DataSets.Name}: {string.Join(", ", kinds.Select(k => $"{k.Key} {k.Value}"))}");
        Assert.Multiple(() =>
        {
            Assert.That(kinds.Keys, Is.EqualTo(new[] { "breakable", "camera", "lift", "trigger", "vibrate" }), "the kinds with a haze");
            Assert.That(free, Is.EqualTo(new[] { "trigger 52000032_qd 3004" }), "hazes with no controller");
        });
    }

    static NifSpec Spec()
    {
        var nx = Environment.GetEnvironmentVariable("MS2_NIFXML");
        if (string.IsNullOrEmpty(nx))
            for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
                if (File.Exists(Path.Combine(dir.FullName, "MS2Godot.sln"))) { nx = Path.Combine(dir.FullName, "external", "nifxml", "nif.xml"); break; }
        if (string.IsNullOrEmpty(nx) || !File.Exists(nx)) Assert.Ignore("MS2_NIFXML is not set and external/nifxml is not checked out");
        return new NifSpec(nx);
    }
}

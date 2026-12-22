using Ms2.Formats.Nif;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The field's trigger meshes, ropes / ladders and cubes loaded hidden (IsVisible False) whose NIF holds a particle system
/// (NiPSParticleSystem or NiPSMeshParticleSystem): the field build runs a model's particle systems only for a dynamic entity
/// shown at load (FieldBuilder.ParticleEntities), so a dynamic one loaded hidden would stay without them when a trigger event
/// shows it. A static one (FieldBuilder.IsStatic: Bakeable with IsStatic) is updated once and runs none, shown or hidden.
/// The count of dynamic ones holds the STILL-OPEN note in FieldBuilder: 0 on KMS and GMS2. A model counts when any block is a
/// particle system, an upper bound on what the field build runs.
/// </summary>
[DataFixture]
public class TriggerHiddenParticlesCensusTests
{
    static void Census(string variable)
    {
        var nx = CoupleEmotionTableTests.NifXmlPath();
        if (nx == null) Assert.Ignore("MS2_NIFXML is not set and external/nifxml is not checked out");
        var spec = new NifSpec(nx);
        using var packs = new PackSet(DataSets.Dir());
        var flats = new FlatLibrary(packs);
        var assets = new AssetIndex(packs);
        var particles = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        var unread = new UnreadFiles();
        int fields = 0, hidden = 0, withParticles = 0, dynamic = 0;
        var maps = new SortedSet<string>();
        var models = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var x in packs.List(XBlock.Archive))
        {
            if (!x.StartsWith("xblock/", StringComparison.OrdinalIgnoreCase) || !x.EndsWith(".xblock", StringComparison.OrdinalIgnoreCase)) continue;
            string name = Path.GetFileNameWithoutExtension(x);
            var map = FieldMap.Load(packs, flats, name);
            fields++;
            foreach (var e in map.Entities)
            {
                if (TriggerObjects.KindOf(e.HasMixin) is not (TriggerObjectKind.Mesh or TriggerObjectKind.Rope or TriggerObjectKind.Cube)) continue;
                if (e.Bool("IsVisible", true)) continue;
                hidden++;
                var llid = FieldCollision.NifLlid(e);
                if (llid == null) continue;
                if (!particles.TryGetValue(llid, out bool has))
                {
                    var (archive, entry) = assets.Resolve(llid);
                    has = false;
                    if (archive != null && entry != null)
                        has = unread.Read(entry, () => NifFile.Load(spec, packs.Read(archive, entry)).Blocks.Any(b => b.Type is "NiPSParticleSystem" or "NiPSMeshParticleSystem"));
                    particles[llid] = has;
                    if (has) models.Add(entry);
                }
                if (!has) continue;
                withParticles++;
                if (!(e.HasMixin("Bakeable") && e.Bool("IsStatic"))) dynamic++;
                maps.Add(name);
            }
        }
        TestContext.Progress.WriteLine($"{variable}: {fields} fields, {hidden} hidden trigger draws, {withParticles} with a particle model on {maps.Count} maps ({string.Join(", ", maps)}), {dynamic} of them dynamic; models {string.Join(", ", models)}");
        unread.Check();
        Assert.That(hidden, Is.GreaterThan(0));
        Assert.That(dynamic, Is.EqualTo(0), "a dynamic trigger draw loaded hidden has particle systems: FieldBuilder's STILL-OPEN note no longer holds");
    }

    [Test] [GameData("kms")] public void KmsHiddenTriggerDrawsWithParticles() => Census("MS2_DATA");
    [Test] [GameData("gms2")] public void Gms2HiddenTriggerDrawsWithParticles() => Census("MS2_GMS2_DATA");
}

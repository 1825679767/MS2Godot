using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The field entities that are static (Bakeable with IsStatic, FieldBuilder.IsStatic) and whose NIF animates its own nodes
/// with a clamped clip (KfAnimation.FromControllers as FieldBuilder reads it). The client updates such an entity once, at the
/// game time, which holds every APP_TIME clamped controller at its last key (scenegraphservice.cpp:849-850,
/// NiTimeController.cpp:110-142), and FieldProps.Build holds the clip's end. A clip with an APP_INIT controller starts at
/// that update and keeps its first pose. An upper bound: FieldProps.TakesModel draws only the clips that move a node the
/// model has. The footprint model (bg/common/eff_light_footprint.nif) must be among them.
/// </summary>
[DataFixture]
public class StaticClampedPropCensusTests
{
    static void Census(string variable)
    {
        var nx = CoupleEmotionTableTests.NifXmlPath();
        if (nx == null) Assert.Ignore("MS2_NIFXML is not set and external/nifxml is not checked out");
        var spec = new NifSpec(nx);
        using var packs = new PackSet(DataSets.Dir());
        var flats = new FlatLibrary(packs);
        var assets = new AssetIndex(packs);
        var clips = new Dictionary<string, (string Entry, KfAnimation Anim)>(StringComparer.OrdinalIgnoreCase);
        var unread = new UnreadFiles();
        int fields = 0, statics = 0, held = 0, appInit = 0;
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
                if (!(e.HasMixin("Bakeable") && e.Bool("IsStatic"))) continue;
                var llid = FieldCollision.NifLlid(e);
                if (llid == null) continue;
                statics++;
                if (!clips.TryGetValue(llid, out var c))
                {
                    var (archive, entry) = assets.Resolve(llid);
                    KfAnimation anim = null;
                    if (archive != null && entry != null)
                        anim = unread.Read(entry, () => KfAnimation.FromControllers(NifFile.Load(spec, packs.Read(archive, entry)), loopWhenAnyLoops: true));
                    clips[llid] = c = (entry, anim);
                }
                if (c.Anim == null || KfCycle.Of(c.Anim.Cycle) != KfCycle.Run.Clamp) continue;
                if (c.Anim.AppInit) { appInit++; continue; }
                held++;
                maps.Add(name);
                models.Add(c.Entry);
            }
        }
        TestContext.Progress.WriteLine($"{variable}: {fields} fields, {statics} static model entities, {held} with a clamped APP_TIME clip " +
                                       $"(held at its end) on {maps.Count} maps, {appInit} clamped with an APP_INIT controller; " +
                                       $"{models.Count} models: {string.Join(", ", models)}");
        unread.Check();
        Assert.That(models.Any(m => m.EndsWith("eff_light_footprint.nif", StringComparison.OrdinalIgnoreCase)), Is.True,
                    "the footprint model is not among the static clamped props");
    }

    [Test] [GameData("kms")] public void KmsStaticClampedProps() => Census("MS2_DATA");
    [Test] [GameData("gms2")] public void Gms2StaticClampedProps() => Census("MS2_GMS2_DATA");
}

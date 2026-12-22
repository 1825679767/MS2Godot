using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The material alpha an active CLAMP NiAlphaController holds (ModelData.ReadAlphaHold, GitHub issue #134): the trigger
/// footprints of 02000331 (bg/common/eff_light_footprint.nif) store an alpha of 0 that their controllers raise and hold,
/// and drew nothing. Over every placed model of every field:
/// <list type="bullet">
/// <item>the entities and models with a held alpha other than the stored one, split into the ones that now draw (stored 0)
/// and the ones that now hide (held 0);</item>
/// <item>the trigger mesh, rope and cube objects FieldProps draws (world/FieldProps.TakesModel), which FieldBuilder never
/// built when they loaded hidden and no trigger event reached (world/FieldTriggers.UseProps now switches them).</item>
/// </list>
/// </summary>
[DataFixture]
public class MaterialAlphaHoldCensusTests
{
    const string FootprintLlid = "urn:llid:4f04b6c7-0000-0000-0000-000000000000";    // bg/common/eff_light_footprint.nif

    sealed class Model { public bool Taken; public int Held, Shown, Hidden, Entities; public string Name; }

    static ModelData Load(NifSpec spec, PackSet packs, AssetIndex assets, string llid, out NifFile nif)
    {
        nif = null;
        var (archive, entry) = assets.Resolve(llid);
        if (archive == null || entry == null) return null;
        nif = NifFile.Load(spec, packs.Read(archive, KfmFile.ModelEntry(packs, archive, entry)));
        return ModelData.Load(nif);
    }

    static Model Read(NifSpec spec, PackSet packs, AssetIndex assets, string llid, UnreadFiles unread)
    {
        var r = new Model();
        try
        {
            var md = Load(spec, packs, assets, llid, out var nif);
            if (md == null) return r;
            foreach (var m in md.Meshes)
            {
                if (!m.AlphaHeld || m.MaterialAlpha == m.NifAlpha) continue;
                r.Held++;
                if (m.NifAlpha <= 0f) r.Shown++;
                else if (m.MaterialAlpha <= 0f) r.Hidden++;
            }
            // FieldProps.TakesModel
            var kf = KfAnimation.FromControllers(nif, loopWhenAnyLoops: true);
            r.Taken = kf != null && kf.Channels.Keys.Any(n => md.BoneIndex(n) >= 0 || md.Meshes.Any(m => !m.Skinned && m.Name == n));
        }
        catch (Exception x) { unread.Add(llid, x); }
        return r;
    }

    static (NifSpec, PackSet) Open()
    {
        var nx = CoupleEmotionTableTests.NifXmlPath();
        if (nx == null) Assert.Ignore("MS2_NIFXML is not set and external/nifxml is not checked out");
        return (new NifSpec(nx), new PackSet(DataSets.Dir()));
    }

    /// <summary>The footprint model draws: each mesh's material holds its controller's last key, not the stored 0.</summary>
    static void Footprint()
    {
        var (spec, packs) = Open();
        using var owned = packs;
        var md = Load(spec, packs, new AssetIndex(packs), FootprintLlid, out _);
        Assert.That(md, Is.Not.Null, "no eff_light_footprint.nif");
        var stored0 = md.Meshes.Where(m => m.NifAlpha <= 0f).ToList();
        TestContext.Progress.WriteLine($"eff_light_footprint.nif: {md.Meshes.Count} meshes, {stored0.Count} with a stored alpha of 0, alphas {string.Join(" ", md.Meshes.Select(m => m.MaterialAlpha.ToString("0.###")))}");
        Assert.That(stored0, Is.Not.Empty);
        Assert.That(stored0.Where(m => m.MaterialAlpha <= 0f).Select(m => m.Name), Is.Empty, "meshes still drawn with alpha 0");
    }

    static void Census(string variable)
    {
        var (spec, packs) = Open();
        using var owned = packs;
        var flats = new FlatLibrary(packs);
        var assets = new AssetIndex(packs);
        var models = new Dictionary<string, Model>(StringComparer.OrdinalIgnoreCase);
        var unread = new UnreadFiles();
        int fields = 0, held = 0, shown = 0, hidden = 0, triggers = 0, triggerProps = 0, triggerPropsHidden = 0;
        var heldMaps = new SortedSet<string>();
        var shownMaps = new SortedSet<string>();
        var triggerMaps = new SortedSet<string>();
        foreach (var x in packs.List(XBlock.Archive))
        {
            if (!x.StartsWith("xblock/", StringComparison.OrdinalIgnoreCase) || !x.EndsWith(".xblock", StringComparison.OrdinalIgnoreCase)) continue;
            string name = Path.GetFileNameWithoutExtension(x);
            var map = FieldMap.Load(packs, flats, name);
            fields++;
            foreach (var e in map.Entities)
            {
                if (e.Get("NifAsset") is not { } llid) continue;
                if (!models.TryGetValue(llid, out var m)) { models[llid] = m = Read(spec, packs, assets, llid, unread); m.Name = e.ModelName; }
                m.Entities++;
                if (TriggerObjects.KindOf(e.HasMixin) is TriggerObjectKind.Mesh or TriggerObjectKind.Rope or TriggerObjectKind.Cube)
                {
                    triggers++;
                    if (m.Taken)
                    {
                        triggerProps++;
                        triggerMaps.Add(name);
                        if (!e.Bool("IsVisible", true)) triggerPropsHidden++;
                    }
                }
                if (m.Held == 0) continue;
                held++;
                heldMaps.Add(name);
                if (m.Shown > 0) { shown++; shownMaps.Add(name); }
                if (m.Hidden > 0) hidden++;
            }
        }
        int heldModels = models.Values.Count(m => m.Held > 0), shownModels = models.Values.Count(m => m.Shown > 0), hiddenModels = models.Values.Count(m => m.Hidden > 0);
        TestContext.Progress.WriteLine($"{variable}: {fields} fields, {models.Count} placed models; {heldModels} models ({held} entities on {heldMaps.Count} maps) hold a CLAMP controller alpha other than the stored one");
        TestContext.Progress.WriteLine($"{variable}: stored 0 -> drawn: {shownModels} models, {shown} entities on {shownMaps.Count} maps; held 0 -> hidden: {hiddenModels} models, {hidden} entities");
        TestContext.Progress.WriteLine($"{variable}: {triggers} trigger mesh/rope/cube entities, {triggerProps} drawn as props on {triggerMaps.Count} maps ({triggerPropsHidden} loaded hidden)");
        foreach (var (llid, m) in models.Where(p => p.Value.Held > 0).Take(40))
            TestContext.Progress.WriteLine($"  {m.Name} ({llid[9..17]}): {m.Entities} entities, {m.Held} held meshes ({m.Shown} from 0, {m.Hidden} to 0), {(m.Taken ? "prop" : "multimesh")}");
        unread.Check();
        Assert.That(shown, Is.GreaterThan(0), "no placed model whose stored alpha 0 a CLAMP controller raises");
        Assert.That(triggerProps, Is.GreaterThan(0), "no trigger object drawn as a prop");
    }

    [Test] [GameData("kms")] public void KmsFootprintAlpha() => Footprint();
    [Test] [GameData("gms2")] public void Gms2FootprintAlpha() => Footprint();
    [Test] [GameData("kms")] public void KmsMaterialAlphaHold() => Census("MS2_DATA");
    [Test] [GameData("gms2")] public void Gms2MaterialAlphaHold() => Census("MS2_GMS2_DATA");
}

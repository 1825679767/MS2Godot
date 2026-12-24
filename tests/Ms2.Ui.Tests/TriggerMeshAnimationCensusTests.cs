using System.Text.RegularExpressions;
using System.Xml.Linq;
using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The field's trigger meshes whose NIF animates itself, by what a mesh record's second flag does to them
/// (TriggerObjectMesh::vfunc_2, triggeractioncli.cpp:643-686: NiTimeController::StartAnimations or StopAnimations on the
/// whole scene graph at every record). Counted apart: a static entity, which the client updates only at a record, and a
/// dynamic one, which it updates every frame. A server that sends the flag as the original does sends 1 only after the
/// field's script ran set_mesh_animation; one that sends the map's MinimapInVisible there sends 1 for the meshes that have it.
/// </summary>
[DataFixture]
public class TriggerMeshAnimationCensusTests
{
    sealed record Kind(string Entry, bool Material, bool Moves, bool Particles, bool Held, bool Clear, bool Haze, bool Tested);

    // the script actions' names: set the mesh, set a random one of the meshes, set the mesh's animation
    const string SetMesh = "\uba54\uc26c\ub97c\uc124\uc815\ud55c\ub2e4", SetRandomMesh = "\ub79c\ub364" + SetMesh,
                 SetMeshAnimation = "\uba54\uc26c\uc560\ub2c8\ub97c\uc124\uc815\ud55c\ub2e4";

    static readonly Regex Range = new(@"^(\d+)-(\d+)$");

    static IEnumerable<int> Ids(string s)
    {
        foreach (var raw in (s ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (int.TryParse(raw, out int id)) yield return id;
            else if (Range.Match(raw) is { Success: true } m)
                for (int i = int.Parse(m.Groups[1].Value); i <= int.Parse(m.Groups[2].Value); i++) yield return i;
        }
    }

    // the ids a field's scripts show with set_mesh, and the ids they animate with set_mesh_animation
    internal static (HashSet<int> Shown, HashSet<int> Animated) Scripts(PackSet packs, List<string> files)
    {
        var shown = new HashSet<int>();
        var animated = new HashSet<int>();
        foreach (var f in files)
        {
            XDocument doc;
            try { doc = XDocument.Parse(System.Text.Encoding.UTF8.GetString(packs.Read("Xml", f)).TrimStart('\uFEFF')); }
            catch (System.Xml.XmlException) { continue; }
            foreach (var a in doc.Descendants("action"))
            {
                string name = (string)a.Attribute("name");
                if (name is not (SetMesh or SetRandomMesh or SetMeshAnimation)) continue;
                if ((string)a.Attribute("arg2") != "1") continue;
                (name == SetMeshAnimation ? animated : shown).UnionWith(Ids((string)a.Attribute("arg1")));
            }
        }
        return (shown, animated);
    }

    static void Census(string variable)
    {
        var nx = CoupleEmotionTableTests.NifXmlPath();
        if (nx == null) Assert.Ignore("MS2_NIFXML is not set and external/nifxml is not checked out");
        var spec = new NifSpec(nx);
        using var packs = new PackSet(DataSets.Dir());
        var flats = new FlatLibrary(packs);
        var assets = new AssetIndex(packs);
        var kinds = new Dictionary<string, Kind>(StringComparer.OrdinalIgnoreCase);
        var unread = new UnreadFiles();
        var scripts = packs.List("Xml").Where(n => n.StartsWith("trigger/", StringComparison.OrdinalIgnoreCase) && n.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
            .GroupBy(n => n.Split('/')[1], StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);
        int fields = 0, meshes = 0, still = 0, moving = 0;
        var rows = new List<string>();
        // dynamic meshes with their own animation: shown at the load or by a script, and of those the ones each server stops
        int apart = 0, shownAtLoad = 0, everShown = 0, mapFlagStops = 0, mapFlagRuns = 0, scriptRuns = 0;
        foreach (var x in packs.List(XBlock.Archive))
        {
            if (!x.StartsWith("xblock/", StringComparison.OrdinalIgnoreCase) || !x.EndsWith(".xblock", StringComparison.OrdinalIgnoreCase)) continue;
            string name = Path.GetFileNameWithoutExtension(x);
            var map = FieldMap.Load(packs, flats, name);
            fields++;
            (HashSet<int> Shown, HashSet<int> Animated)? script = null;
            foreach (var e in map.Entities)
            {
                if (TriggerObjects.KindOf(e.HasMixin) is not TriggerObjectKind.Mesh) continue;
                meshes++;
                var llid = FieldCollision.NifLlid(e);
                if (llid == null) continue;
                if (!kinds.TryGetValue(llid, out var k))
                {
                    var (archive, entry) = assets.Resolve(llid);
                    if (archive != null && entry != null)
                        k = unread.Read(entry, () =>
                        {
                            var nif = NifFile.Load(spec, packs.Read(archive, entry));
                            var md = ModelData.Load(nif);
                            return new Kind(entry, md.Meshes.Any(m => m.AnimatesMaterial), SelfAnimation.MovesModel(KfAnimation.FromControllers(nif, loopWhenAnyLoops: true), md),
                                            EffectScene.LoadParticlesOnly(nif, started: false) != null, md.Meshes.Any(m => m.AlphaHeld || m.UvHolds.Count > 0),
                                            md.Meshes.All(m => m.AlphaAnim is { } a && a.At(0) < 0.02f),
                                            md.Meshes.Any(m => m.Shimmer && m.HasOwnControllers), md.Meshes.Any(m => !m.Shimmer && !m.AlphaBlendOn && m.AlphaTests && m.HasOwnControllers));
                        });
                    kinds[llid] = k;
                }
                if (k == null || !(k.Material || k.Moves || k.Particles || k.Held)) continue;
                bool isStatic = e.HasMixin("Bakeable") && e.Bool("IsStatic");
                if (isStatic) still++; else moving++;
                if (!isStatic && (k.Haze || k.Tested)) apart++;
                script ??= Scripts(packs, scripts.GetValueOrDefault(name) ?? new());
                int id = (int)e.Number("TriggerObjectID");
                bool load = e.Bool("IsVisible", true), shown = load || script.Value.Shown.Contains(id), animated = script.Value.Animated.Contains(id), flag = e.Bool("MinimapInVisible");
                if (!isStatic)
                {
                    if (load) shownAtLoad++;
                    if (shown) { everShown++; if (flag) mapFlagRuns++; else mapFlagStops++; if (animated) scriptRuns++; }
                }
                rows.Add(string.Join('\t', name, id, k.Entry, isStatic ? "static" : "dynamic",
                                     (k.Material ? "M" : "") + (k.Moves ? "T" : "") + (k.Particles ? "P" : "") + (k.Held ? "H" : "") + (k.Clear ? "0" : "") + (k.Haze ? "S" : "") + (k.Tested ? "A" : ""),
                                     load ? "load" : shown ? "script" : "never", flag ? 1 : 0, animated ? 1 : 0));
            }
        }
        if (Environment.GetEnvironmentVariable("MS2_TRIGGER_MESH_OUT") is { Length: > 0 } dir) File.WriteAllLines(Path.Combine(dir, variable + ".tsv"), rows);
        TestContext.Progress.WriteLine($"{variable}: {fields} fields, {meshes} trigger meshes, {still} static and {moving} dynamic ones whose model animates itself; of the dynamic ones " +
                                       $"{shownAtLoad} shown at the load, {everShown} shown at the load or by a script: {mapFlagRuns} with MinimapInVisible, {mapFlagStops} without, {scriptRuns} animated by a script");
        unread.Check();
        Assert.That(moving, Is.GreaterThan(0));
        // world/TriggerMeshAnimation holds the colour draws only: a haze or an alpha tested shadow would move on
        Assert.That(apart, Is.Zero, "dynamic trigger meshes whose haze or alpha tested shadow animates");
    }

    [Test] [GameData("kms")] public void KmsTriggerMeshesThatAnimateThemselves() => Census("MS2_DATA");
    [Test] [GameData("gms2")] public void Gms2TriggerMeshesThatAnimateThemselves() => Census("MS2_GMS2_DATA");
}

using System.Text;
using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The whole list of placeable cube items (GitHub issue #174): every item with an install model, sorted by what the client
/// draws on it beyond a still model, and the cause each draw takes in the field.
/// <list type="bullet">
/// <item>function cube (its install object's function cube is enabled): the action key outlines it while polled
/// (FunctionCubeAction::vfunc_1 @0x14095ae90, actionkeyobject.cpp:2054-2059), every one whatever draws it;</item>
/// <item>see-through preset (MS2MapProperties Transparency): a camera fade target (WorldService::FUN_141bbfe30,
/// worldservice_1.cpp:3631-3659);</item>
/// <item>self-animating preset (its nif's own controllers move a node it has): drawn with its controllers running (FieldProps);</item>
/// <item>KFM function cube: its actor's meshes with a detail map draw it (MS2StandardMaterial::HandleDetailMap,
/// ms2standardmaterial.cpp:681-694), and their maps' transforms;</item>
/// <item>STILL-OPEN leftovers, listed with the reason: a KFM sequence that drives particle emitters (NiPSEmitParticlesCtlr /
/// NiPSForceActiveCtlr evaluators: a KFM actor draws no particle systems), and one that drives a texture transform
/// (NiTextureTransformController evaluators: a sequence's texture transform is not drawn on a KFM actor).</item>
/// </list>
/// </summary>
[DataFixture]
public class FurnishingCubeSweepTests
{
    // the issue's items: the Twinkling Starlight Pink Bean Speaker, the Sparkling Disco Ball, the Garden Party Acorn Fence
    const int Speaker = 50400320, DiscoBall = 50400090, Fence = 50200996;
    // the archives an actor's model is found in by file name (PlayerRide.ModelArchives)
    static readonly string[] ModelArchives = { "Resource/Model/Npc", "Resource/Model/Map", "Resource/Model/Item", "Resource/Model/Effect" };

    static (string, string) FindModel(PackSet packs, string fileName)
    {
        foreach (var a in ModelArchives)
            if (packs.FindByFileName(a, fileName) is { } e) return (a, e);
        return (null, null);
    }

    sealed class Row
    {
        public int Id;
        public bool Function, OtherPath, Kfm, SeeThrough, SelfAnimating, Detail, Emits, SeqUv, Unresolved;
        public string Model = "";
    }

    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void EveryPlaceableCubeIsSortedByWhatItDraws(string variable)
    {
        var packs = TestData.Packs(RcGap.Data(variable));
        var tables = GameTables.Shared(packs, "en");
        var nx = CoupleEmotionTableTests.NifXmlPath();
        if (nx == null) Assert.Ignore("MS2_NIFXML is not set and external/nifxml is not checked out");
        var spec = new NifSpec(nx);
        var flats = new FlatLibrary(packs);
        var assets = AssetIndex.For(packs);
        var kfmRows = new Dictionary<string, (bool Detail, bool Emits, bool SeqUv)?>(StringComparer.OrdinalIgnoreCase);
        var nifRows = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);

        var rows = new List<Row>();
        for (int id = 50000000; id < 60000000; id++)
        {
            var d = tables.Items.Get(id);
            if (d == null || (string.IsNullOrEmpty(d.InstallPreset) && string.IsNullOrEmpty(d.InstallAsset))) continue;
            var r = new Row { Id = id };
            rows.Add(r);
            var fc = d.InstallObjCode != 0 ? tables.ObjectDataOf(d.InstallObjCode)?.Cube : null;
            r.Function = fc is { Enabled: true };
            // a fitting doll (ControlType 3, UiFunction 2) and an InstallNPC cube (0xb) are not drawn from the install model
            // (FieldCubes.FunctionCubeDrawn, cubemapinformationservice_3.cpp:2624-2632, :2660-2663)
            r.OtherPath = r.Function && (fc.ControlType == 3 && fc.UiFunction == 2 || fc.ControlType == 0xb);
            if (r.OtherPath) continue;
            FieldEntity e = null;
            if (!string.IsNullOrEmpty(d.InstallPreset) && flats.Get(d.InstallPreset) is { } flat)
            {
                e = new FieldEntity { Raw = new XEntity { ModelName = d.InstallPreset }, Flat = flat };
                r.SeeThrough = e.HasMixin("MS2MapProperties") && e.Bool("Transparency");
            }
            // an actor: an actor preset, else MS2FunctionCubeKFM for a KFM function cube without one (FieldCubes.EntityOf / Add)
            r.Kfm = r.Function && (!string.IsNullOrEmpty(d.InstallPreset) ? e?.Flat.Mixins.Contains("Actor") == true : fc.UseKfm != 0);
            if (r.Kfm)
            {
                // the KFM the actor loads (FieldCubes.KfmNameOf, FieldNpcs.PlaceSpawned): the preset's KfmAsset (an asset id, or
                // a file name after its last ':'), else the install asset's file name, found in the model archives
                string name = !string.IsNullOrEmpty(d.InstallPreset) ? e?.Get("KfmAsset") : Path.GetFileNameWithoutExtension(d.InstallAsset ?? "");
                (string archive, string entry) kfm = (null, null);
                if (!string.IsNullOrEmpty(name))
                    kfm = name.StartsWith("urn:llid:", StringComparison.OrdinalIgnoreCase)
                        ? assets.Resolve(name)
                        : FindModel(packs, name[(name.LastIndexOf(':') + 1)..].ToLowerInvariant() + ".kfm");
                if (kfm.entry == null || !packs.Exists(kfm.archive, kfm.entry)) { r.Unresolved = true; r.Model = name ?? ""; continue; }
                r.Model = kfm.entry;
                if (!kfmRows.TryGetValue(kfm.entry, out var k)) kfmRows[kfm.entry] = k = KfmRow(packs, spec, kfm.archive, kfm.entry);
                if (k is not { } kr) { r.Unresolved = true; continue; }
                (r.Detail, r.Emits, r.SeqUv) = kr;
            }
            else
            {
                // preset NifAsset (urn:llid:), else the item's InstallAsset (FieldBuilder.PlacedModel)
                (string archive, string entry) nifEntry = (null, null);
                if (e?.Get("NifAsset") is { Length: > 0 } nif && nif.StartsWith("urn:llid:", StringComparison.OrdinalIgnoreCase))
                    nifEntry = assets.Resolve(nif["urn:llid:".Length..]);
                else if (!string.IsNullOrEmpty(d.InstallAsset) && Items.ItemData.ModelPackEntry(d.InstallAsset) is var (pack, file))
                {
                    try
                    {
                        string low = file.ToLowerInvariant();
                        string resolved = packs.Exists(pack, low) ? low : packs.FindByFileName(pack, Path.GetFileName(file));
                        if (resolved != null) nifEntry = (pack, resolved);
                    }
                    catch (FileNotFoundException) { }
                }
                if (nifEntry.archive != null && nifEntry.entry != null && nifEntry.entry.EndsWith(".nif", StringComparison.OrdinalIgnoreCase)
                    && packs.Exists(nifEntry.archive, nifEntry.entry))
                {
                    r.Model = nifEntry.entry;
                    if (!nifRows.TryGetValue(nifEntry.entry, out bool moves)) nifRows[nifEntry.entry] = moves = SelfAnimating(packs, spec, nifEntry.archive, nifEntry.entry);
                    r.SelfAnimating = moves;
                }
            }
        }

        var sb = new StringBuilder();
        int Count(Func<Row, bool> f) => rows.Count(f);
        sb.Append($"{variable}: {rows.Count} cube items; {Count(r => r.Function)} function cubes (outlined while polled; "
                  + $"{Count(r => r.OtherPath)} fitting dolls or InstallNPC cubes drawn by their own path), "
                  + $"{Count(r => r.Kfm)} KFM function cubes ({Count(r => r.Unresolved)} KFM not in the data), "
                  + $"{Count(r => r.SeeThrough)} see-through presets (fade targets), {Count(r => r.SelfAnimating)} self-animating models "
                  + $"(drawn with their controllers), {Count(r => r.Detail)} KFM cubes with a standard detail-mapped mesh (drawn)\n");
        sb.Append($"  leftover: {Count(r => r.Emits)} KFM cubes whose sequences drive particle emitters, "
                  + $"{Count(r => r.SeqUv)} whose sequences drive a texture transform\n");
        foreach (var r in rows.Where(r => r.Emits || r.SeqUv || r.Unresolved))
            sb.Append($"  {r.Id} {(r.Unresolved ? "KFM not in the data:" : (r.Emits ? "emitters " : "") + (r.SeqUv ? "texture transform" : ""))} {r.Model}\n");
        TestContext.Out.Write(sb.ToString());

        Row Of(int id) => rows.FirstOrDefault(r => r.Id == id);
        Assert.Multiple(() =>
        {
            Assert.That(Of(Speaker), Is.Not.Null.And.Matches<Row>(r => r.Function && r.Kfm && r.Emits), "the speaker: a KFM function cube whose On drives emitters");
            Assert.That(Of(DiscoBall), Is.Not.Null.And.Matches<Row>(r => r.Function && r.Kfm && r.Detail), "the disco ball: a KFM function cube with a detail-mapped mesh");
            Assert.That(Of(Fence), Is.Not.Null.And.Matches<Row>(r => r.SeeThrough && r.SelfAnimating && !r.Function), "the fence: a see-through, self-animating preset");
            Assert.That(Of(50710013), Is.Not.Null.And.Matches<Row>(r => r.Function && r.Kfm && !r.Detail), "the darkwind cube (_HO detail slot) is not counted as standard detail");
            Assert.That(rows.Where(r => r.Unresolved).Select(r => r.Id), Is.Empty, "every KFM function cube's KFM is in the data");
            Assert.That(Count(r => r.Function), Is.GreaterThan(100));
            Assert.That(Count(r => r.SeeThrough), Is.GreaterThan(0));
            Assert.That(Count(r => r.SelfAnimating), Is.GreaterThanOrEqualTo(140), "includes InstallAsset-only self-animating cubes");
        });
    }

    /// <summary>A KFM's model has a detail-mapped mesh, and its sequences drive particle emitters or a texture transform; null
    /// when the KFM or its model does not load.</summary>
    static (bool Detail, bool Emits, bool SeqUv)? KfmRow(PackSet packs, NifSpec spec, string archive, string kfm)
    {
        try
        {
            var k = KfmFile.Load(packs, archive, kfm);
            var md = ModelData.Load(NifFile.Load(spec, packs.Read(archive, KfmFile.ModelEntry(packs, archive, kfm))));
            // standard/default materials only: _HO shaders (EffectUVDistortionMask*_HO) use the detail slot for UV distortion/masking
            bool detail = md.Meshes.Any(m => m.Textures.ContainsKey("detail") && (ModelData.IsStandardMaterial(m.ActiveMaterial) || m.ActiveMaterial == null));
            bool emits = false, seqUv = false;
            foreach (var s in k.Sequences)
            {
                var entry = KfmFile.Resolve(kfm, s.KfPath);
                if (!packs.Exists(archive, entry)) continue;
                var kf = NifFile.Load(spec, packs.Read(archive, entry));
                foreach (var b in kf.Blocks)
                {
                    if (!b.Type.EndsWith("Evaluator", StringComparison.Ordinal)) continue;
                    var ctl = kf.StrField(b, "Controller Type");
                    emits |= ctl is "NiPSEmitParticlesCtlr" or "NiPSForceActiveCtlr";
                    seqUv |= ctl == "NiTextureTransformController";
                }
            }
            return (detail, emits, seqUv);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or KeyNotFoundException or FormatException or IndexOutOfRangeException)
        {
            return null;
        }
    }

    /// <summary>The preset model's own controllers move a node or rigid mesh it has (FieldProps.TakesModel).</summary>
    static bool SelfAnimating(PackSet packs, NifSpec spec, string archive, string entry)
    {
        var nif = NifFile.Load(spec, packs.Read(archive, entry));
        var md = ModelData.Load(nif);
        KfAnimation anim;
        try { anim = KfAnimation.FromControllers(nif, loopWhenAnyLoops: true); }
        catch (InvalidDataException) { return false; }
        return anim != null && anim.Channels.Keys.Any(n => md.BoneIndex(n) >= 0 || md.Meshes.Any(m => !m.Skinned && m.Name == n));
    }
}

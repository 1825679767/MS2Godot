using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>The lamp parts that glow at night under the day and night cycle (<see cref="NightGlow"/>).</summary>
[DataFixture]
public class NightGlowTests
{
    const int Mix = 1 | 6 << 1 | 7 << 5, Add = 1 | 6 << 1;

    static ModelMesh Mesh(int alpha = -1, string material = null, float[] emissive = null, bool glow = false)
    {
        var m = new ModelMesh { AlphaFlags = alpha, Material = material, Emissive = emissive };
        if (glow) m.Textures["glow"] = "glow.dds";
        return m;
    }

    static NightGlowForm[] Forms(string entry, params ModelMesh[] meshes) => NightGlow.Forms(NightGlow.Archive, entry, meshes);

    [Test]
    public void LampModelsByName()
    {
        foreach (var e in new[] { "kerningcity/field/ke_fi_prop_light_a01.nif", "ca_fi_prop_lamp_a01.nif", "ks_fi_prop_drilllight_a01.nif",
                     "co_fi_prop_whitelight_c01.nif", "eff_co_streetlight_a01.nif", "ks_fi_prop_walllamp_a01.nif", "xx_fi_prop_lantern_a01.nif",
                     "light_a01.nif" })
            Assert.That(NightGlow.LampModel(NightGlow.Archive, e), Is.True, e);
        foreach (var e in new[] { "xx_fi_prop_spotlight_a01.nif", "xx_fi_sunlight_a01.nif", "xx_fi_prop_lighthouse_a01.nif",
                     "xx_fi_prop_torch_a01.nif", "ry_floor_window_a01.nif" })
            Assert.That(NightGlow.LampModel(NightGlow.Archive, e), Is.False, e);
        Assert.That(NightGlow.LampModel("Resource/Model/Item", "ca_fi_prop_lamp_a01.nif"), Is.False);
    }

    /// <summary>The lamp-name check allocates nothing on any thread: models load on several threads, and a check that took a
    /// shared cached matcher (the one .NET keeps per Regex) made every other thread build its own, a few kilobytes a call.
    /// Several threads check names at once while this one counts.</summary>
    [Test]
    public void LampNameCheckAllocatesNothingWhileOtherThreadsCheckToo()
    {
        string[] names = { "kerningcity/field/ke_fi_prop_light_a01.nif", "xx_fi_prop_tree_a01.nif", "ca_fi_prop_lamp_a01.nif",
                           "xx_fi_prop_spotlight_a01.nif", "co_fi_prop_whitelight_c01.nif", "ry_floor_window_a01.nif" };
        bool[] lamp = { true, false, true, false, true, false };
        foreach (var n in names) NightGlow.LampModel(NightGlow.Archive, n);
        using var stop = new CancellationTokenSource();
        int bad = 0;
        var workers = Enumerable.Range(0, 4).Select(_ => Task.Factory.StartNew(() =>
        {
            while (!stop.IsCancellationRequested)
                for (int i = 0; i < names.Length; i++)
                    if (NightGlow.LampModel(NightGlow.Archive, names[i]) != lamp[i]) Interlocked.Increment(ref bad);
        }, TaskCreationOptions.LongRunning)).ToArray();
        long bytes;
        try
        {
            bytes = Alloc.Least(() =>
            {
                for (int i = 0; i < 2000; i++)
                    for (int j = 0; j < names.Length; j++) NightGlow.LampModel(NightGlow.Archive, names[j]);
            });
        }
        finally
        {
            stop.Cancel();
            Task.WaitAll(workers);
        }
        Assert.That(bad, Is.Zero, "the answers while other threads check");
        Assert.That(bytes, Is.Zero, "a lamp-name check beside other threads checking");
    }

    /// <summary>The rule the allocation-free name check replaced, kept here as its reference.</summary>
    static readonly Regex OldLampName = new(@"lamp|lantern|(^|_)(street|white|drill)?light(_|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    static bool Old(string entry) => OldLampName.IsMatch(Path.GetFileNameWithoutExtension(entry.AsSpan()));

    /// <summary>The span matcher gives the regex's answer on edge names: each word at the start, the end, between underscores and
    /// inside another word, the three prefixes, other cases, a prefix without the word, doubled and trailing underscores, a line
    /// feed at the end (a regex's end anchor), and every other character in place of each letter of the names that match.</summary>
    [Test]
    public void LampNameMatchesTheRegexOnEdgeNames()
    {
        var names = new List<string> { "", "_", "__", "light", "LIGHT", "Light_", "_light", "_light_", "a_light_b", "a_light", "light_b", "lighthouse",
            "lights", "sunlight", "spotlight", "torchlight", "a_spotlight_b", "streetlight", "whitelight", "drilllight", "StreetLight_a01",
            "a_streetlight_b", "a_street_light_b", "street", "white", "drill", "street_", "_street", "streetlamp", "drilllamp", "xwhitelight",
            "xstreetlight", "a__light", "light__", "light\n", "light\n\n", "a_light\n", "light\nx", "\nlight", "a\nlight", "lamp", "LAMP", "Lantern",
            "lanter", "lan", "lam", "lamplight", "a_lamp_b", "xlampx", "xlanternx", "ligh", "ligh_t", "lig_ht", "whitewhitelight", "streetwhitelight",
            "_whitelight", "_streetlight_", "drill_light", "wh_light", "ke_fi_prop_light_a01", "ca_fi_prop_lamp_a01.nif", "dir/light.nif",
            "a.b.light", "light.b", "a_light.nif.nif" };
        var lampy = new[] { "lamp", "lantern", "light", "streetlight", "whitelight", "drilllight", "a_light_b", "x_streetlight_" };
        foreach (var n in lampy)
            for (int i = 0; i < n.Length; i++)
                for (char c = '\0'; c < 0x3000; c++)
                    if (c != n[i]) names.Add(n[..i] + c + n[(i + 1)..]);
        // every character, alone at the end of "light" and of "_light"
        for (char c = '\0'; c < 0xFFFF; c += (char)1)
        {
            names.Add("light" + c);
            names.Add("_light" + c);
            names.Add(c + "light");
        }
        int lamps = 0;
        foreach (var n in names)
        {
            bool want = Old(n + ".nif");
            if (want) lamps++;
            Assert.That(NightGlow.LampModel(NightGlow.Archive, n + ".nif"), Is.EqualTo(want), "[" + n + "]");
        }
        TestContext.Progress.WriteLine($"{names.Count} edge names, {lamps} lamps, none differ from the regex");
        Assert.That(lamps, Is.GreaterThan(50));
    }

    /// <summary>The span matcher gives the regex's answer on every map model name of the data set: the counts are logged.</summary>
    [Test]
    [GameData]
    public void LampNameMatchesTheRegexOnEveryMapModel()
    {
        var (packs, _) = NifEnv.Open();
        int n = 0, lamps = 0;
        var diff = new List<string>();
        foreach (var en in packs.List(NightGlow.Archive))
        {
            n++;
            bool want = Old(en);
            if (want) lamps++;
            if (NightGlow.LampModel(NightGlow.Archive, en) != want) diff.Add(en);
        }
        TestContext.Progress.WriteLine($"{DataSets.Var}: {n} map models, {lamps} lamps, {diff.Count} differ from the regex");
        Assert.That(diff, Is.Empty);
        Assert.That(lamps, Is.GreaterThan(0));
    }

    [Test]
    public void HeadGlowsWholeAndTheBodyStaysDark()
    {
        // the glass material, or an alpha-blended mesh with its own emissive
        Assert.That(Forms("ke_fi_prop_light_a01.nif", Mesh(), Mesh(Mix, "MS2GlassMaterial", new[] { 0.2f, 0.2f, 0.2f })),
            Is.EqualTo(new[] { NightGlowForm.None, NightGlowForm.Whole }));
        Assert.That(Forms("ke_fi_prop_light_a01.nif", Mesh(), Mesh(Mix, null, new[] { 0.5f, 0.4f, 0f })),
            Is.EqualTo(new[] { NightGlowForm.None, NightGlowForm.Whole }));
        // a glow-mapped glass head lights itself already, and an alpha-blended part without emissive is no head
        Assert.That(Forms("ke_fi_prop_light_a01.nif", Mesh(), Mesh(Mix, "MS2GlassMaterial", glow: true)),
            Is.EqualTo(new[] { NightGlowForm.None, NightGlowForm.None }));
        Assert.That(Forms("ke_fi_prop_light_a01.nif", Mesh(), Mesh(Mix, null, new[] { 0f, 0f, 0f })),
            Is.EqualTo(new[] { NightGlowForm.Bright, NightGlowForm.None }));
    }

    /// <summary>The marking a model read makes runs only where the day and night cycle does: with the option off a lamp's
    /// meshes stay unmarked and nothing is allocated (the option-off rule: no per-load work), with it on the head is marked;
    /// a model that is no lamp is left with no array made.</summary>
    [Test]
    public void MarkOnlyWhereTheCycleRuns()
    {
        const string lamp = "kerningcity/field/ke_fi_prop_light_a01.nif", tree = "xx_fi_prop_tree_a01.nif";
        static ModelData Model() => new() { Meshes = { Mesh(), Mesh(Mix, "MS2GlassMaterial", new[] { 0.2f, 0.2f, 0.2f }) } };
        var off = Model();
        NightGlow.Mark(NightGlow.Archive, lamp, off, false);
        Assert.That(off.Meshes.Select(m => m.NightGlow), Is.All.EqualTo(NightGlowForm.None));
        var on = Model();
        NightGlow.Mark(NightGlow.Archive, lamp, on, true);
        Assert.That(on.Meshes.Select(m => m.NightGlow), Is.EqualTo(new[] { NightGlowForm.None, NightGlowForm.Whole }));
        var other = Model();
        NightGlow.Mark(NightGlow.Archive, tree, other, true);
        Assert.That(other.Meshes.Select(m => m.NightGlow), Is.All.EqualTo(NightGlowForm.None));

        long offBytes = Alloc.Least(() => { for (int i = 0; i < 100; i++) NightGlow.Mark(NightGlow.Archive, lamp, off, false); });
        long otherBytes = Alloc.Least(() => { for (int i = 0; i < 100; i++) NightGlow.Mark(NightGlow.Archive, tree, other, true); });
        Assert.That(offBytes, Is.Zero, "a lamp read with the option off");
        Assert.That(otherBytes, Is.Zero, "a model that is no lamp");
    }

    [Test]
    public void SelfLitLampsStayAsTheyAre()
    {
        Assert.That(Forms("ca_fi_prop_lamp_a02.nif", Mesh(), Mesh(Add)), Is.EqualTo(new[] { NightGlowForm.None, NightGlowForm.None }));
        Assert.That(Forms("ca_fi_prop_lamp_a02.nif", Mesh(), Mesh(glow: true)), Is.EqualTo(new[] { NightGlowForm.None, NightGlowForm.None }));
    }

    [Test]
    public void BodyOnlyLampGlowsOnItsBrightTexels()
    {
        Assert.That(Forms("fa_fi_prop_light_a01.nif", Mesh(), Mesh()), Is.EqualTo(new[] { NightGlowForm.Bright, NightGlowForm.Bright }));
        Assert.That(Forms("xx_fi_prop_tree_a01.nif", Mesh(), Mesh(Mix, "MS2GlassMaterial", new[] { 1f, 1f, 1f })),
            Is.EqualTo(new[] { NightGlowForm.None, NightGlowForm.None }));
        var (k, lo, hi) = NightGlow.Param(NightGlowForm.Bright);
        Assert.That(k, Is.GreaterThan(0f));
        Assert.That(lo, Is.GreaterThanOrEqualTo(0f).And.LessThan(hi));
        Assert.That(NightGlow.Param(NightGlowForm.Whole).Low, Is.LessThan(0f));
        Assert.That(NightGlow.Param(NightGlowForm.None).Strength, Is.EqualTo(0f));
    }

    [Test]
    public void PaintedMaskSitsUnderTheTexturesTop()
    {
        // a texture painted up to white: the mask starts at 0.9 and is full at 0.97 (pale trim at 0.5 to 0.9 stays dark)
        var (k, lo, hi) = NightGlow.Param(NightGlowForm.Bright, 1f);
        Assert.That((lo, hi), Is.EqualTo((0.9f, 0.97f)));
        Assert.That(k, Is.EqualTo(NightGlow.BrightStrength));
        // a dim one, or one not read: the fixed mask, never lower
        Assert.That(NightGlow.Param(NightGlowForm.Bright, 0.5f), Is.EqualTo(NightGlow.Param(NightGlowForm.Bright)));
        Assert.That(NightGlow.Param(NightGlowForm.Bright, 0f).Low, Is.EqualTo(NightGlow.BrightLow));
        Assert.That(NightGlow.Param(NightGlowForm.Bright, 0.85f).Low, Is.EqualTo(0.9f * 0.85f).Within(1e-6));
        // the head's whole-surface glow takes no top
        Assert.That(NightGlow.Param(NightGlowForm.Whole, 1f), Is.EqualTo(NightGlow.Param(NightGlowForm.Whole)));
    }

    [Test]
    public void TopIsReadOnTheTexelsTheMeshShows()
    {
        // a 2 by 1 grid: grey on the left half, white on the right; a quad mapped to the left half alone tops at grey, one
        // over both halves at white (half its surface is)
        var bright = new[] { 0.6f, 1f };
        var quad = new ModelMesh { Positions = new float[] { 0, 0, 0, 10, 0, 0, 10, 0, 10, 0, 0, 10 }, Indices = new[] { 0, 1, 2, 0, 2, 3 } };
        quad.Uvs = new[] { 0f, 1f, 0.45f, 1f, 0.45f, 0f, 0f, 0f };
        Assert.That(NightGlow.Top(quad, bright, 2, 1), Is.EqualTo(MathF.Round(0.6f * 255) / 255f));
        quad.Uvs = new[] { 0f, 1f, 1f, 1f, 1f, 0f, 0f, 0f };
        Assert.That(NightGlow.Top(quad, bright, 2, 1), Is.EqualTo(1f));
        Assert.That(NightGlow.Top(new ModelMesh(), bright, 2, 1), Is.Zero);
    }

    [Test]
    public void LightTextureIsTheGlowMapElseAnAdditivePartsOwn()
    {
        var glow = Mesh(glow: true);
        Assert.That(NightGlow.LightTexture(glow), Is.EqualTo(("glow.dds", false)));
        var sp = Mesh();
        sp.Textures["glow"] = "ugc_ground_asphalt_A01_sp.dds";
        Assert.That(NightGlow.LightTexture(sp), Is.Null, "a specular map in the glow slot");
        var add = Mesh(Add);
        add.Textures["base"] = "flame.dds";
        Assert.That(NightGlow.LightTexture(add), Is.EqualTo(("flame.dds", true)));
        var plain = Mesh();
        plain.Textures["base"] = "wall.dds";
        Assert.That(NightGlow.LightTexture(plain), Is.Null);
        Assert.That(NightGlow.LightTexture(Mesh(Mix, emissive: new[] { 1f, 1f, 1f })), Is.Null);
    }

    static readonly string[] TextureArchives = { NightGlow.Archive, "Resource/Model/Textures", "Resource/Model/Effect" };

    static Pixels.GlowTexels.Result? Texels(PackSet packs, string name, bool alpha)
    {
        foreach (var n in new[] { name, Path.ChangeExtension(name, ".dds") })
            foreach (var a in TextureArchives)
                if (packs.FindByFileName(a, n) is { } en) return Pixels.GlowTexels.Of(packs.Read(a, en), alpha);
        return null;
    }

    /// <summary>The map models in Tria, Ellinia and Kerning that are no lamp but light themselves, through the glow light rule
    /// (<see cref="NightGlow.LightTexture"/>, <see cref="NightLamps.Glows"/>): the taxi station's sign, the Ellinia star crates,
    /// chimneys and gems and the Tria lit windows give a light, the asphalt floor (a specular map in its glow slot) none; the
    /// counts per field are logged for the report.</summary>
    [Test]
    [GameData]
    public void GlowingObjectsInTheCityFields()
    {
        var (packs, spec) = NifEnv.Open();
        var flats = new FlatLibrary(packs);
        var idx = AssetIndex.For(packs);
        var models = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);   // map model entry -> gives a glow light
        foreach (var (name, field) in new[] { ("Tria", 2000001), ("Ellinia", 2000023), ("Kerning", 2000100) })
        {
            var xblock = FieldData.Document(packs).Root!.Elements("fieldData").Select(e => FieldData.FromEntry(packs, e)).Single(f => f?.Id == field).XBlock;
            int lamps = 0, glows = 0, kinds = 0;
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var e in FieldMap.Load(packs, flats, xblock).Entities)
            {
                if (!e.Bool("IsVisible", true) || e.Get("NifAsset") is not { } llid || !llid.StartsWith("urn:llid:", StringComparison.Ordinal)) continue;
                var (a, en) = idx.Resolve(llid);
                if (!string.Equals(a, NightGlow.Archive, StringComparison.OrdinalIgnoreCase) || en == null) continue;
                if (NightGlow.LampModel(a, en)) { lamps++; continue; }
                if (!models.TryGetValue(en, out bool gives))
                {
                    gives = false;
                    try
                    {
                        foreach (var m in ModelData.Load(NifFile.Load(spec, packs.Read(a, en))).Meshes)
                            if (NightGlow.LightTexture(m) is var (tex, alpha) && Texels(packs, tex, alpha) is { } lit && NightLamps.Glows(lit))
                                gives = true;
                    }
                    catch (Exception) { }
                    models[en] = gives;
                }
                if (!gives) continue;
                glows++;
                if (seen.Add(en)) kinds++;
            }
            TestContext.Progress.WriteLine($"{DataSets.Var} {name}: {lamps} lamps, {glows} glowing objects ({kinds} models)");
            Assert.That(glows, Is.GreaterThan(5), name);
        }
        bool Gives(string file) => models.Single(m => Path.GetFileName(m.Key).Equals(file, StringComparison.OrdinalIgnoreCase)).Value;
        Assert.That(Gives("co_fi_struc_station_a01.nif"), Is.True, "the taxi station's sign");
        Assert.That(Gives("el_fi_prop_woodbox_b01.nif") && Gives("el_fi_prop_chimney_a01.nif") && Gives("el_fi_prop_gem_a01.nif"), Is.True);
        Assert.That(Gives("ugc_floor_asphalt_a01.nif"), Is.False, "the asphalt floor");
        Assert.That(models.Where(m => Path.GetFileName(m.Key).StartsWith("tr_fi_prop_glass", StringComparison.OrdinalIgnoreCase)).All(m => m.Value), Is.True, "the Tria lit windows");
    }

    /// <summary>Every lamp model the cycle fields place, through the rule: the Kerning street lamp's globe and the Tria
    /// lantern glow, and the counts (models and placed instances per form) are logged for the report.</summary>
    [Test]
    [GameData]
    public void CycleFieldLamps()
    {
        var (packs, spec) = NifEnv.Open();
        var flats = new FlatLibrary(packs);
        var idx = AssetIndex.For(packs);
        var placed = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var x in FieldData.Document(packs).Root!.Elements("fieldData"))
        {
            var fd = FieldData.FromEntry(packs, x);
            if (fd?.XBlock == null) continue;
            string bg;
            try { bg = (string)MapXBlock.Load(packs, fd.XBlock)?.Root?.Element("clientProperty")?.Attribute("bgDay"); }
            catch (Exception) { continue; }
            if (!DayNightFields.Applies(fd, bg)) continue;
            FieldMap map;
            try { map = FieldMap.Load(packs, flats, fd.XBlock); }
            catch (Exception) { continue; }
            foreach (var e in map.Entities)
            {
                var llid = e.Get("NifAsset");
                if (llid == null || !llid.StartsWith("urn:llid:", StringComparison.Ordinal)) continue;
                var (a, en) = idx.Resolve(llid);
                if (!NightGlow.LampModel(a, en)) continue;
                placed[en] = placed.GetValueOrDefault(en) + 1;
            }
        }
        var models = new Dictionary<string, NightGlowForm>();   // per lamp model: Whole if it has a head, else Bright or None
        var forms = new Dictionary<string, NightGlowForm[]>();
        foreach (var en in placed.Keys)
        {
            ModelData md;
            try { md = ModelData.Load(NifFile.Load(spec, packs.Read(NightGlow.Archive, en))); }
            catch (Exception) { continue; }
            var f = NightGlow.Forms(NightGlow.Archive, en, md.Meshes);
            forms[en] = f;
            models[en] = f.Contains(NightGlowForm.Whole) ? NightGlowForm.Whole : f.Contains(NightGlowForm.Bright) ? NightGlowForm.Bright : NightGlowForm.None;
        }
        string Count(NightGlowForm f) => $"{models.Count(m => m.Value == f)} models, {models.Where(m => m.Value == f).Sum(m => placed[m.Key])} placed";
        TestContext.Progress.WriteLine($"{DataSets.Var}: {models.Count} lamp models in the cycle fields; head {Count(NightGlowForm.Whole)}; "
            + $"painted {Count(NightGlowForm.Bright)}; self-lit {Count(NightGlowForm.None)}; painted: "
            + string.Join(", ", models.Where(m => m.Value == NightGlowForm.Bright).OrderByDescending(m => placed[m.Key]).Select(m => $"{Path.GetFileNameWithoutExtension(m.Key)} {placed[m.Key]}")));

        string kerning = forms.Keys.Single(k => Path.GetFileName(k).Equals("ke_fi_prop_light_a01.nif", StringComparison.OrdinalIgnoreCase));
        Assert.That(forms[kerning].Count(f => f == NightGlowForm.Whole), Is.EqualTo(1));
        Assert.That(forms[kerning].Count(f => f == NightGlowForm.Bright), Is.Zero);
        string tria = forms.Keys.Single(k => Path.GetFileName(k).Equals("fa_fi_prop_light_a01.nif", StringComparison.OrdinalIgnoreCase));
        Assert.That(forms[tria], Has.Some.EqualTo(NightGlowForm.Bright));
        Assert.That(models.Count(m => m.Value == NightGlowForm.Bright), Is.GreaterThan(5));
        Assert.That(models.Count(m => m.Value == NightGlowForm.None), Is.GreaterThan(models.Count / 2));   // most lamps light themselves
    }

    /// <summary>The path tracer's lamp lights per field (<see cref="NightLamps.Traced"/>), over every field: the cycle fields'
    /// lamps and every field's glowing objects, less those a field light already reaches (taken at the entity's position
    /// with the smallest reach, so the count is if anything high), against the tracer's cap of 39 (its 64 lights less the
    /// sun and the 24 field and effect lights). Slow (every field read, every map model's glow read once); the counts are
    /// logged for the report.</summary>
    [Test]
    [Explicit, GameData]
    public void TracedLampCensus()
    {
        const int cap = 64 - 1 - 24;
        var (packs, spec) = NifEnv.Open();
        var flats = new FlatLibrary(packs);
        var idx = AssetIndex.For(packs);
        var gives = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        var rows = new List<(int Id, bool Cycle, int Lamps, int Glows, int Free)>();
        foreach (var x in FieldData.Document(packs).Root!.Elements("fieldData"))
        {
            var fd = FieldData.FromEntry(packs, x);
            if (fd?.XBlock == null) continue;
            string bg;
            FieldMap map;
            try
            {
                bg = (string)MapXBlock.Load(packs, fd.XBlock)?.Root?.Element("clientProperty")?.Attribute("bgDay");
                map = FieldMap.Load(packs, flats, fd.XBlock);
            }
            catch (Exception) { continue; }
            bool cycle = DayNightFields.Applies(fd, bg);
            var set = FieldLightSet.Read(map.Entities);
            var cands = new List<NightLamps.Lamp>();
            int lamps = 0, glows = 0;
            foreach (var e in map.Entities)
            {
                if (!e.Bool("IsVisible", true) || e.Get("NifAsset") is not { } llid || !llid.StartsWith("urn:llid:", StringComparison.Ordinal)) continue;
                var (a, en) = idx.Resolve(llid);
                if (!string.Equals(a, NightGlow.Archive, StringComparison.OrdinalIgnoreCase) || en == null) continue;
                if (NightGlow.LampModel(a, en))
                {
                    if (!cycle) continue;
                    lamps++;
                    cands.Add(new NightLamps.Lamp(e.Position, NightLamps.MinRange));
                    continue;
                }
                if (!gives.TryGetValue(en, out bool g))
                {
                    try
                    {
                        g = ModelData.Load(NifFile.Load(spec, packs.Read(a, en))).Meshes.Any(m =>
                            NightGlow.LightTexture(m) is var (tex, alpha) && Texels(packs, tex, alpha) is { } lit && NightLamps.Glows(lit));
                    }
                    catch (Exception) { g = false; }
                    gives[en] = g;
                }
                if (!g) continue;
                glows++;
                cands.Add(new NightLamps.Lamp(e.Position, NightLamps.MinGlowRange, NightLamps.Colour));
            }
            if (cands.Count == 0) continue;
            rows.Add((fd.Id, cycle, lamps, glows, NightLamps.Free(set, cands).Count));
        }
        int over = rows.Count(r => r.Free > cap);
        TestContext.Progress.WriteLine($"{DataSets.Var}: {rows.Count} fields with lamp lights ({rows.Count(r => r.Cycle)} cycle fields), "
            + $"{over} over the cap of {cap}; most: "
            + string.Join(", ", rows.OrderByDescending(r => r.Free).Take(15).Select(r => $"{r.Id} {r.Free} ({r.Lamps} lamps, {r.Glows} glowing{(r.Cycle ? ", cycle" : "")})")));
        foreach (var id in new[] { 2000001, 2000023, 2000100 })
            if (rows.FirstOrDefault(r => r.Id == id) is { Id: > 0 } r)
                TestContext.Progress.WriteLine($"{DataSets.Var} {id}: {r.Free} lights ({r.Lamps} lamps, {r.Glows} glowing objects, {r.Lamps + r.Glows - r.Free} lit by the field)");
        Assert.That(rows.Count, Is.GreaterThan(10));
    }
}

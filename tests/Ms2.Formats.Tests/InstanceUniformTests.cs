using System.Text.RegularExpressions;
using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// Godot gives every geometry instance whose materials declare an <c>instance uniform</c> one block of 16 vec4s of the global
/// shader-parameter buffer (rendering/limits/global_shader_variables/buffer_size, 65536 vec4s: about 4096 instances), even
/// when every value stays at its default; past the end it prints "Too many instances using shader instance variables" and
/// the instance's values are not applied. A busy field (82000000, 275 trigger actors) made 4862 such instances, 3852 of
/// them character meshes that never set one. So the shaders declare their instance uniforms only in the INSTANCE_PARAMS
/// form, and the default form holds the same names as constants with the same defaults; a mesh takes the form only while
/// something sets one of them (ModelBuilder.InstanceForm / UseInstanceParams).
/// </summary>
[DataFixture]
public class InstanceUniformTests
{
    /// <summary>The reviewed instance uniforms, by shader file: each name, its default, and who sets it.</summary>
    static readonly Dictionary<string, (string Name, string Default, string Setter)[]> Reviewed = new()
    {
        ["character_lit.gdshader"] = new[]
        {
            ("own_lights", "0.0", "PortraitView.OwnLights (UIPortrait / UIModelView's own light pair)"),
            ("own_sun_dir", "vec3(0.0, -1.0, 0.0)", "PortraitView.OwnLights"),
            ("node_alpha", "1.0", "NodeFade (SetNodeAlpha), through its override in the instance form"),
            ("own_ambient", "vec3(0.0)", "PortraitView.OwnLights"),
            ("own_sun_color", "vec3(0.0)", "PortraitView.OwnLights"),
            ("own_sun_ambient", "vec3(0.0)", "PortraitView.OwnLights"),
            ("own_sun_specular", "vec3(0.0)", "PortraitView.OwnLights"),
            ("chaos_on", "0.0", "ChaosLayers.Apply (a chaos light layer)"),
            ("chaos_color", "vec3(0.0)", "ChaosLayers.Apply"),
            ("chaos_boost", "0.0", "ChaosLayers.Apply"),
            ("chaos_exponent", "1.0", "ChaosLayers.Apply"),
            ("chaos_dimmer", "1.0", "ChaosLayers.Apply"),
            ("seq_alpha", "-1.0", "a kf sequence's material alpha track (BuildAnimation): built in the instance form for a mesh with an NiAlphaController"),
            ("seq_flip_base", "-1.0", "a kf sequence's base-map texture flip track (BuildAnimation): built in the instance form (!BAKED_SKIN) for a mesh with FlipMaps"),
            ("seq_flip_glow", "-1.0", "a kf sequence's glow-map texture flip track (BuildAnimation): built in the instance form (!BAKED_SKIN) for a mesh with FlipMaps"),
        },
        ["field_glow.gdshader"] = new[]
        {
            ("seq_alpha", "-1.0", "the glow twin of a mesh with an NiAlphaController (the same track as the mesh)"),
            ("node_alpha", "1.0", "NodeFade.ApplyGlow (SetNodeAlpha on a glow twin): only the fade copy, built in the instance form by GlowFadeForm, while its mesh fades"),
            ("seq_flip_base", "-1.0", "the glow twin of a mesh with a kf-driven base flip (the same track as the mesh, !BAKED_SKIN)"),
            ("seq_flip_glow", "-1.0", "the glow twin of a mesh with a kf-driven glow flip (the same track as the mesh, !BAKED_SKIN)"),
        },
        ["field_lit.gdshader"] = new[]
        {
            // STILL-OPEN: field_lit keeps its two in every form (the field's own multimeshes and props, 770 instances on 82000000)
            ("ms2_light_off", "0.0", "FieldBuilder / FieldProps / FieldFade: the lights a copy does not take"),
            ("ms2_receive", "1.0", "FieldBuilder / FieldProps / FieldFade / TriggerFade: a copy out of the shadow's receivers"),
        },
        ["ms2_bake_skin.gdshaderinc"] = new[]
        {
            // included only under #ifdef BAKED_SKIN (character_lit, field_glow), a form that is also an INSTANCE_PARAMS form:
            // only a baked npc mesh takes them
            ("bake_a", "vec4(0.0, 1.0, 0.0, 0.0)", "AnimBake.BakedPlayer: the playing clip"),
            ("bake_b", "vec4(0.0, 1.0, 0.0, 0.0)", "AnimBake.BakedPlayer: the clip it fades from"),
            ("bake_t", "vec4(0.0, 0.0, 0.0, 0.0)", "AnimBake.BakedPlayer: the clips' start times and the fade"),
        },
    };

    /// <summary>The shaders whose instance uniforms are declared only in the INSTANCE_PARAMS form.</summary>
    static readonly HashSet<string> Gated = new() { "character_lit.gdshader", "field_glow.gdshader" };

    static readonly Regex Decl = new(@"^\s*instance\s+uniform\s+\w+\s+(\w+)\s*=\s*([^;]+);", RegexOptions.Compiled);
    static readonly Regex Const = new(@"^\s*const\s+\w+\s+(\w+)\s*=\s*([^;]+);", RegexOptions.Compiled);

    [Test]
    public void EveryInstanceUniformIsReviewedAndGated()
    {
        var shaders = Path.Combine(GameDir(), "shaders");
        var found = new Dictionary<string, List<(string Name, string Default)>>();
        var fails = new List<string>();
        foreach (var path in Directory.EnumerateFiles(shaders).Where(p => p.EndsWith(".gdshader", StringComparison.Ordinal) || p.EndsWith(".gdshaderinc", StringComparison.Ordinal)).OrderBy(p => p, StringComparer.Ordinal))
        {
            var file = Path.GetFileName(path);
            var conds = new Stack<(string Cond, bool Else)>();
            var consts = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var raw in File.ReadLines(path))
            {
                var line = raw.Split("//")[0];
                var t = line.Trim();
                if (t.StartsWith("#ifdef ", StringComparison.Ordinal) || t.StartsWith("#ifndef ", StringComparison.Ordinal) || t.StartsWith("#if ", StringComparison.Ordinal)) { conds.Push((t, false)); continue; }
                if (t.StartsWith("#else", StringComparison.Ordinal) && conds.Count > 0) { conds.Push((conds.Pop().Cond, true)); continue; }
                if (t.StartsWith("#endif", StringComparison.Ordinal) && conds.Count > 0) { conds.Pop(); continue; }
                bool inForm = conds.Any(c => c.Cond == "#ifdef INSTANCE_PARAMS" && !c.Else);
                bool inBase = conds.Any(c => c.Cond == "#ifdef INSTANCE_PARAMS" && c.Else);
                if (Decl.Match(line) is { Success: true } d)
                {
                    (found.TryGetValue(file, out var l) ? l : found[file] = new()).Add((d.Groups[1].Value, d.Groups[2].Value.Trim()));
                    if (Gated.Contains(file) && !inForm) fails.Add($"{file}: instance uniform {d.Groups[1].Value} outside #ifdef INSTANCE_PARAMS");
                }
                else if (inBase && Const.Match(line) is { Success: true } c) consts[c.Groups[1].Value] = c.Groups[2].Value.Trim();
            }
            // the default form reads the same names as constants with the instance form's defaults
            if (Gated.Contains(file) && found.TryGetValue(file, out var decls))
                foreach (var (name, def) in decls)
                    if (!consts.TryGetValue(name, out var cv)) fails.Add($"{file}: no constant {name} in the #else of INSTANCE_PARAMS");
                    else if (cv != def) fails.Add($"{file}: constant {name} = {cv}, the instance uniform's default is {def}");
        }
        foreach (var (file, decls) in found)
        {
            if (!Reviewed.TryGetValue(file, out var want)) { fails.Add($"{file}: instance uniforms {string.Join(", ", decls.Select(d => d.Name))} not reviewed"); continue; }
            var got = decls.Select(d => (d.Name, d.Default)).ToList();
            var exp = want.Select(w => (w.Name, w.Default)).ToList();
            if (!got.SequenceEqual(exp)) fails.Add($"{file}: declares {string.Join(", ", got)}; reviewed {string.Join(", ", exp)}");
            TestContext.Progress.WriteLine($"{file}: {decls.Count} instance uniforms{(Gated.Contains(file) ? ", only in the INSTANCE_PARAMS form" : ", in every form")}");
        }
        foreach (var file in Reviewed.Keys.Where(f => !found.ContainsKey(f))) fails.Add($"{file}: reviewed but declares none");
        Assert.That(fails, Is.Empty, string.Join("\n", fails));
    }

    /// <summary>
    /// The sequence-flip samplers and map mask (flip_base_tex, flip_glow_tex, flip_maps) exist only in the shader forms
    /// that can sample them (INSTANCE_PARAMS without BAKED_SKIN); default and BAKED_SKIN forms declare none of them.
    /// </summary>
    [TestCase("character_lit.gdshader")]
    [TestCase("field_glow.gdshader")]
    public void FlipSamplersAndUniformsAreGatedToTheirForms(string file)
    {
        var path = Path.Combine(GameDir(), "shaders", file);
        var src = File.ReadAllText(path);
        var flipNames = new[] { "flip_base_tex", "flip_glow_tex", "flip_maps" };

        static List<string> ActiveLines(string code, params string[] initialDefines)
        {
            var defined = new HashSet<string>(initialDefines, StringComparer.Ordinal);
            var stack = new Stack<(bool parentLive, bool taken)>();
            bool live = true;
            var outLines = new List<string>();
            bool Eval(string t)
            {
                if (t.StartsWith("#ifdef ", StringComparison.Ordinal)) return defined.Contains(t.Split(' ', StringSplitOptions.RemoveEmptyEntries)[1]);
                if (t.StartsWith("#ifndef ", StringComparison.Ordinal)) return !defined.Contains(t.Split(' ', StringSplitOptions.RemoveEmptyEntries)[1]);
                if (t.StartsWith("#if ", StringComparison.Ordinal) || t.StartsWith("#elif ", StringComparison.Ordinal))
                {
                    var expr = t[(t.IndexOf(' ') + 1)..];
                    bool all = true;
                    foreach (var part in expr.Split("&&"))
                    {
                        var p = part.Trim();
                        bool neg = p.StartsWith("!", StringComparison.Ordinal);
                        if (neg) p = p[1..].Trim();
                        var m = Regex.Match(p, @"^defined\s*\(\s*(\w+)\s*\)$");
                        if (!m.Success) return false;
                        bool has = defined.Contains(m.Groups[1].Value);
                        if (neg) has = !has;
                        all = all && has;
                    }
                    return all;
                }
                return false;
            }
            foreach (var raw in code.Split('\n'))
            {
                var line = raw.Split("//")[0].Trim();
                if (line.StartsWith("#ifdef ", StringComparison.Ordinal) || line.StartsWith("#ifndef ", StringComparison.Ordinal) || line.StartsWith("#if ", StringComparison.Ordinal))
                {
                    bool c = Eval(line);
                    stack.Push((live, c));
                    live = live && c;
                }
                else if (line.StartsWith("#elif ", StringComparison.Ordinal))
                {
                    var (p, taken) = stack.Pop();
                    bool c = !taken && Eval(line);
                    stack.Push((p, taken || c));
                    live = p && c;
                }
                else if (line.StartsWith("#else", StringComparison.Ordinal))
                {
                    var (p, taken) = stack.Peek();
                    live = p && !taken;
                }
                else if (line.StartsWith("#endif", StringComparison.Ordinal))
                {
                    live = stack.Pop().parentLive;
                }
                else if (live)
                {
                    if (line.StartsWith("#define ", StringComparison.Ordinal)) defined.Add(line.Split(' ', StringSplitOptions.RemoveEmptyEntries)[1]);
                    else outLines.Add(line);
                }
            }
            return outLines;
        }

        foreach (var (form, defs, want) in new[]
        {
            ("default", Array.Empty<string>(), false),
            ("INSTANCE_PARAMS", new[] { "INSTANCE_PARAMS" }, true),
            ("BAKED_SKIN", new[] { "INSTANCE_PARAMS", "BAKED_SKIN" }, false),
        })
        {
            var lines = ActiveLines(src, defs);
            foreach (var name in flipNames)
            {
                bool has = lines.Any(l => l.Contains(name, StringComparison.Ordinal));
                Assert.That(has, Is.EqualTo(want), $"{file} ({form}): {name}");
            }
        }
    }

    static readonly string[] Archives = { "Resource/Model/Character", "Resource/Model/Effect", "Resource/Model/Item", "Resource/Model/Map", "Resource/Model/Npc" };

    /// <summary>
    /// Whole list: every material alpha a kf sequence drives (through every kfm of every model archive) lands on a mesh whose
    /// material holds an NiAlphaController (ModelMesh.HasAlphaController). Playing a sequence binds its NiAlphaController
    /// evaluator to that controller of the named object's material (Gamebryo's NiMultiTargetPoseHandler, as
    /// KfMaterialAlphaSweepTests), so the client drives no other; ModelBuilder builds exactly those meshes (and their glow
    /// twins) in the INSTANCE_PARAMS form, where the seq_alpha track lands.
    /// </summary>
    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void EverySequenceAlphaLandsOnAMeshWithAnAlphaController(string env)
    {
        var dir = DataSets.DirOf(env);
        if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) Assert.Ignore($"{env} not set");
        using var packs = new PackSet(dir);
        var spec = new NifSpec(NifEnv.NifXml());
        var marker = System.Text.Encoding.ASCII.GetBytes("NiAlphaController");
        int models = 0, pairs = 0, unbound = 0;
        var bad = new SortedSet<string>(StringComparer.Ordinal);
        var alphaKfs = new Dictionary<string, KfAnimation>(StringComparer.Ordinal);
        foreach (var archive in Archives)
            foreach (var kfmEntry in packs.List(archive).Where(e => e.EndsWith(".kfm", StringComparison.Ordinal)).OrderBy(e => e, StringComparer.Ordinal))
            {
                string folder = kfmEntry[..kfmEntry.LastIndexOf('/')];
                KfmFile kfm;
                try { kfm = KfmFile.Load(packs.Read(archive, kfmEntry)); } catch (Exception) { continue; }
                var seqs = new List<KfAnimation>();
                foreach (var (k, seqName) in kfm.Sequences
                    .Select(s => (Entry: $"{folder}/{Path.GetFileName(s.KfPath.Replace('\\', '/')).ToLowerInvariant()}", s.Name)).Distinct())
                {
                    if (!packs.Exists(archive, k)) continue;
                    var key = $"{archive}/{k}|{seqName}";
                    if (!alphaKfs.TryGetValue(key, out var kf))
                    {
                        var bytes = packs.Read(archive, k);
                        kf = bytes.AsSpan().IndexOf(marker) < 0 ? null : KfAnimation.Load(NifFile.Load(spec, bytes), seqName);
                        alphaKfs[key] = kf;
                    }
                    if (kf != null && kf.MaterialAlpha.Count > 0) seqs.Add(kf);
                }
                if (seqs.Count == 0) continue;
                string nifEntry = $"{folder}/{Path.GetFileName(kfm.Nif.Replace('\\', '/')).ToLowerInvariant()}";
                if (!packs.Exists(archive, nifEntry)) continue;
                var md = ModelData.Load(NifFile.Load(spec, packs.Read(archive, nifEntry)));
                models++;
                foreach (var kf in seqs)
                    foreach (var node in kf.MaterialAlpha.Keys)
                    {
                        var meshes = md.Meshes.Where(m => m.Name == node).ToList();
                        if (meshes.Count == 0) { unbound++; continue; }
                        foreach (var m in meshes)
                        {
                            pairs++;
                            if (!m.HasAlphaController) bad.Add($"{archive}/{nifEntry} {node} ({kf.Name})");
                        }
                    }
            }
        TestContext.Progress.WriteLine($"{env}: {models} models with sequence alphas, {pairs} sequence/mesh pairs, {bad.Count} on a mesh without an alpha controller, {unbound} naming no mesh");
        Assert.That(pairs, Is.GreaterThan(0));
        Assert.That(bad, Is.Empty, string.Join("\n", bad.Take(40)));
    }

    static string GameDir()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (Directory.Exists(Path.Combine(d.FullName, "src", "Ms2.Formats")) && File.Exists(Path.Combine(d.FullName, "game", "project.godot")))
                return Path.Combine(d.FullName, "game");
        Assert.Ignore("source tree not found");
        return null!;
    }
}

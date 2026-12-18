using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Options;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2Godot.Net;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/swoosh_multi_map.tscn, game data) of the nif swoosh's multi-map form (SwooshEffect.MultiMap,
/// swoosheffectparam.cpp:347-405 with the CMesh's NiStandardMaterial, mesh.cpp:27):
/// - The 2 walked meshes whose texture transform controllers scroll their maps (the soulbird ball trail, the ballet ground
///   tail) draw through their own material with the base, detail and glow maps; each moved map's rows follow its controllers
///   looped on the game time (the map's own transform with each controller's value set on it), come back after the period,
///   and an unmoved map keeps its own transform's rows. A second swoosh of the same nif has its own material, and the
///   opacity group goes on that material without a rebind.
/// - A walked mesh with a detail and glow map and no controller (a mount trail) shares its form per opacity group: a group
///   change rebinds that swoosh alone.
/// - A walked mesh with neither keeps the shared single-map material.
/// - Every nif swoosh of the data (each effect xml's swoosh part with a nifPath) draws its base map times the walked mesh's
///   material emissive (SwooshEffect.EmissiveOf: the nif's own SOURCE_IGNORE vertex colour property and material, no light
///   under the EffectNode), on the single-map and the multi-map form alike, kept over an opacity group change; a swoosh form
///   never takes the ribbon's detail alpha; single-map swooshes of one texture and tint share a material; the texture-path
///   swoosh keeps 1.
/// - The captured trail (the Moon Rabbit cape swoosh, D3D9 capture: VS c12 = g_MaterialEmissive) draws with that emissive as
///   its tint and 0.4 as its opacity.
/// Needs MS2_DATA and MS2_NIFXML (or local.cfg). Quits with 0 when all hold, else 1.
/// </summary>
public partial class SwooshMultiMapCheck : Node3D
{
    const string Archive = "Resource/Model/Effect";
    const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    static readonly string[] Moved = { "ch/skill/soulbinder/eff_soulbinder_soulbird_ball_01_trail.nif", "item/specialskin/ballet01/eff_ballet01_groundeffect_tail.nif" };
    const string Static = "ch/fly/40400040_f_hooverboard_run_a_trail_01.nif", Plain = "ch/common/eff_exp_trail.nif";
    static readonly string[] Slots = { "base", "detail", "glow" };
    readonly List<string> fails = new();
    readonly Dictionary<string, EffectScene> scenes = new();
    ModelBuilder builder;
    NifSpec spec;
    PackSet packs;
    Node3D actor;

    public override void _Ready()
    {
        try { Run(); }
        catch (Exception e) { fails.Add($"{e.InnerException ?? e}"); }
        foreach (var f in fails) GD.PrintErr("swoosh multi map: FAIL " + f);
        GD.Print(fails.Count == 0 ? "swoosh multi map: PASS" : $"swoosh multi map: FAIL ({fails.Count})");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    void Expect(bool ok, string what) { if (!ok) fails.Add(what); }

    EffectScene Scene(string nif)
    {
        if (!scenes.TryGetValue(nif, out var sc)) scenes[nif] = sc = EffectScene.Load(NifFile.Load(spec, packs.Read(Archive, nif)));
        return sc;
    }

    SwooshEffect Make(string nif)
    {
        var part = new EffectPart { Type = "swoosh", TypeId = EffectSkipTable.TypeSwoosh, Loop = true, Strip = new EffectStripParam { NifPath = nif, Node1 = "A", Node2 = "B" } };
        var sw = SwooshEffect.Make(new[] { part }, part, actor, 1, builder, Scene);
        if (sw != null) AddChild(sw);
        return sw;
    }

    static Material MaterialOf(SwooshEffect sw) => (Material)typeof(SwooshEffect).GetField("material", Any).GetValue(sw);

    /// <summary>The rows the client's transform takes at <paramref name="t"/>: the map's own transform (or the controller
    /// default), each controller on the map setting its component.</summary>
    static (Vector3, Vector3) Expected(ModelMesh m, string slot, double t)
    {
        var on = m.UvAnims.Concat(m.UvHolds).Where(u => u.Slot == slot).ToList();
        var tt = m.Maps[slot].Transform?.Clone() ?? (on.Count > 0 ? TexTransform.ControllerDefault() : null);
        if (tt == null) return (new(1, 0, 0), new(0, 1, 0));
        foreach (var u in on) tt.Set(u.Operation, u.At((float)t));
        var r = tt.Rows();
        return (new(r[0], r[1], r[2]), new(r[3], r[4], r[5]));
    }

    static bool Near(Vector3 a, Vector3 b) => (a - b).Length() < 1e-4f;

    /// <summary>The emissive tint a strip material draws with (1, 1, 1 when the parameter is left at its default).</summary>
    static Vector3 TintOf(Material m)
    {
        var v = ((ShaderMaterial)m).GetShaderParameter("emissive_tint");
        return v.VariantType == Variant.Type.Nil ? Vector3.One : v.AsVector3();
    }

    /// <summary>Every nif swoosh of the data: its drawn material's tint is the walked mesh's emissive. Returns the nifs checked.</summary>
    int WholeList()
    {
        var nifs = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var entry in packs.List("Xml"))
        {
            if (!entry.StartsWith("effect/", StringComparison.Ordinal) || !entry.EndsWith(".xml", StringComparison.Ordinal)) continue;
            if (Ms2.Formats.World.EffectTable.For(packs).Get(entry.Substring("effect/".Length)) is not { } parts) continue;
            foreach (var part in parts)
                if (part.Strip != null && part.TypeId == EffectSkipTable.TypeSwoosh && part.Strip.NifPath.Length > 0)
                {
                    string nif = part.Strip.NifPath.Replace('\\', '/').ToLowerInvariant();
                    if (packs.Exists(Archive, nif)) nifs.Add(nif);
                }
        }
        int n = 0, coloured = 0, single = 0, multi = 0;
        var shared = new Dictionary<(string, Vector3, BlendForm, float), Material>();
        foreach (var nif in nifs)
        {
            var m = Scene(nif).WalkedMesh;
            if (m == null) continue;
            var sw = Make(nif);
            if (sw == null) { fails.Add($"{nif}: no swoosh"); continue; }
            n++;
            var want = m.Emissive is { } e ? new Vector3(e[0], e[1], e[2]) : Vector3.One;
            if (want != Vector3.One) coloured++;
            var mat = MaterialOf(sw);
            Expect(Near(TintOf(mat), want), $"{nif}: tint {TintOf(mat)}, want the emissive {want}");
            if (sw.Multi != null)
            {
                multi++;
                Expect(Near(sw.Multi.Tint, want), $"{nif}: multi form tint {sw.Multi.Tint}, want {want}");
                Expect(!((ShaderMaterial)mat).GetShaderParameter("detail_alpha").AsBool(), $"{nif}: the swoosh took the ribbon's detail alpha");
            }
            else
            {
                single++;
                var key = (m.Textures.GetValueOrDefault("base") ?? "", want, m.Blend, m.MaterialAlpha);
                if (shared.TryGetValue(key, out var other)) Expect(other == mat, $"{nif}: a single-map swoosh of the same texture and tint has its own material");
                else shared[key] = mat;
            }
            sw.SetOpacityGroup(EffectOpacityGroup.Party);
            Expect(Near(TintOf(MaterialOf(sw)), want), $"{nif}: the party material lost the tint ({TintOf(MaterialOf(sw))})");
            sw.QueueFree();
        }
        Expect(n >= 150 && coloured >= 100 && single > 0 && multi > 0, $"coverage: {n} swoosh nifs, {coloured} coloured, {single} single-map, {multi} multi-map");
        // the texture-path swoosh: the texture's own colour (white emissive vertex colours, swoosheffectparam.cpp:425-427)
        var tp = new EffectPart { Type = "swoosh", TypeId = EffectSkipTable.TypeSwoosh, Loop = true, Strip = new EffectStripParam { TexturePath = "x.dds", Node1 = "A", Node2 = "B" } };
        var tsw = SwooshEffect.Make(new[] { tp }, tp, actor, 1, builder, Scene);
        if (tsw != null) { Expect(TintOf(MaterialOf(tsw)) == Vector3.One, $"texture-path swoosh: tint {TintOf(MaterialOf(tsw))}"); tsw.Free(); }
        else fails.Add("texture-path swoosh: none made");
        GD.Print($"swoosh multi map: whole list {n} nifs ({coloured} coloured, {single} single-map, {multi} multi-map)");
        return n;
    }

    /// <summary>The captured trail (Moon Rabbit cape battle idle, D3D9 capture: VS <c>mov o1, c12</c>, c12 = g_MaterialEmissive =
    /// 0.866667, 0.6, 0.137255, 0.4; PS alpha = base alpha * c12.w) draws with that emissive as its tint and 0.4 as its opacity.</summary>
    void Captured()
    {
        const string nif = "item/cape/eff_mantle_moonrabbit_trail.nif";
        if (!packs.Exists(Archive, nif)) { fails.Add($"{nif}: the captured trail is missing from the data"); return; }
        var sw = Make(nif);
        if (sw == null) { fails.Add($"{nif}: no swoosh"); return; }
        var mat = (ShaderMaterial)MaterialOf(sw);
        var tint = TintOf(mat);
        Expect((tint - new Vector3(0.866667f, 0.6f, 0.137255f)).Length() < 1e-3f,
            $"{nif}: tint {tint}, the capture draws c12 = 0.867, 0.6, 0.137");
        float op = mat.GetShaderParameter("opacity").AsSingle();
        Expect(Mathf.Abs(op - 0.4f) < 1e-3f, $"{nif}: opacity {op}, the capture draws alpha c12.w = 0.4");
        sw.QueueFree();
    }

    void Run()
    {
        packs = PackSet.Shared(Settings.DataDir);
        spec = ModelBuilder.SharedSpec(Settings.NifXml);
        builder = new ModelBuilder(spec, packs) { TextureArchives = new[] { ModelBuilder.TextureArchive, Archive } };
        actor = new Node3D { Name = "Actor" };
        actor.AddChild(new Node3D { Name = "A" });
        actor.AddChild(new Node3D { Name = "B", Position = new Vector3(0, 100, 0) });
        AddChild(actor);
        int movedMaps = 0, rowChecks = 0;
        foreach (var nif in Moved)
        {
            var m = Scene(nif).WalkedMesh;
            var sw = Make(nif);
            if (m == null || sw == null) { fails.Add($"{nif}: walked mesh {m != null}, swoosh {sw != null}"); continue; }
            var mm = sw.Multi;
            if (mm == null || mm.Shared) { fails.Add($"{nif}: multi form {mm != null}, shared {mm?.Shared}, want its own moved form"); continue; }
            var mat = mm.Mat;
            Expect(MaterialOf(sw) == mat, $"{nif}: the swoosh draws another material than its form's");
            Expect(mat.GetShaderParameter("has_detail").AsBool() && mat.GetShaderParameter("detail_tex").As<Texture2D>() != null,
                $"{nif}: detail map not set ({m.Textures.GetValueOrDefault("detail")})");
            Expect(mat.GetShaderParameter("has_glow").AsBool() && mat.GetShaderParameter("glow_tex").As<Texture2D>() != null,
                $"{nif}: glow map not set ({m.Textures.GetValueOrDefault("glow")})");
            Expect(mat.GetShaderParameter("tex").As<Texture2D>() != null, $"{nif}: base map not set");
            for (int k = 0; k < 3; k++)
                if (m.Maps.TryGetValue(Slots[k], out var map))
                {
                    Expect(mat.GetShaderParameter(Slots[k] + "_clamp").AsInt32() == ((map.ClampS ? 1 : 0) | (map.ClampT ? 2 : 0)), $"{nif}: {Slots[k]} clamp");
                    Expect(mat.GetShaderParameter(Slots[k] + "_filter").AsInt32() == map.Filter, $"{nif}: {Slots[k]} filter");
                }
            Expect(mm.Period > 0, $"{nif}: no controller period");
            foreach (double t in new[] { 0.05, 0.37, 1.3, 7.9, 23.42 })
            {
                mm.Animate(t);
                for (int k = 0; k < 3; k++)
                {
                    if (!m.Maps.ContainsKey(Slots[k])) continue;
                    var (r0, r1) = Expected(m, Slots[k], t);
                    rowChecks++;
                    Expect(Near(mm.Last[2 * k], r0) && Near(mm.Last[2 * k + 1], r1), $"{nif} t {t}: {Slots[k]} rows {mm.Last[2 * k]} {mm.Last[2 * k + 1]}, want {r0} {r1}");
                    Expect(Near(mat.GetShaderParameter(Slots[k] + "_r0").AsVector3(), mm.Last[2 * k]) && Near(mat.GetShaderParameter(Slots[k] + "_r1").AsVector3(), mm.Last[2 * k + 1]),
                        $"{nif} t {t}: {Slots[k]} rows not on the material");
                }
            }
            for (int k = 0; k < 3; k++)
            {
                if (!mm.Moves(k)) continue;
                movedMaps++;
                double t0 = 3.1;
                mm.Animate(t0);
                Vector3 a0 = mm.Last[2 * k], a1 = mm.Last[2 * k + 1];
                mm.Animate(t0 + mm.Period * 0.25);
                Expect(!Near(a0, mm.Last[2 * k]) || !Near(a1, mm.Last[2 * k + 1]), $"{nif}: {Slots[k]} rows do not move over a quarter period ({mm.Period} s)");
                mm.Animate(t0 + mm.Period);
                Expect((a0 - mm.Last[2 * k]).Length() < 1e-3f && (a1 - mm.Last[2 * k + 1]).Length() < 1e-3f, $"{nif}: {Slots[k]} rows after a period {mm.Last[2 * k]}, want {a0}");
            }
            var sw2 = Make(nif);
            Expect(sw2?.Multi != null && sw2.Multi.Mat != mat, $"{nif}: a second swoosh shares the moved material");
            sw.SetOpacityGroup(EffectOpacityGroup.Party);
            Expect(MaterialOf(sw) == mat && mat.GetShaderParameter("fx_opacity_group").AsInt32() == (int)EffectOpacityGroup.Party
                && sw2?.Multi?.Mat.GetShaderParameter("fx_opacity_group").AsInt32() == 0, $"{nif}: the opacity group did not go on its own material alone");
            sw.QueueFree(); sw2?.QueueFree();
        }
        Expect(movedMaps >= 2, $"coverage: {movedMaps} moved maps");

        // a mount trail: detail and glow maps, no controller, the form shared per opacity group
        var s1 = Make(Static);
        var s2 = Make(Static);
        if (s1?.Multi == null || s2?.Multi == null) fails.Add($"{Static}: no multi form ({s1 != null}, {s2 != null})");
        else
        {
            var shared = s1.Multi.Mat;
            Expect(s1.Multi.Shared && s2.Multi.Mat == shared && MaterialOf(s2) == shared, $"{Static}: the form is not shared");
            Expect(shared.GetShaderParameter("has_detail").AsBool() && shared.GetShaderParameter("has_glow").AsBool(), $"{Static}: detail or glow not set");
            s1.SetOpacityGroup(EffectOpacityGroup.Party);
            var party = MaterialOf(s1);
            Expect(party != shared && ((ShaderMaterial)party).GetShaderParameter("fx_opacity_group").AsInt32() == (int)EffectOpacityGroup.Party
                && shared.GetShaderParameter("fx_opacity_group").AsInt32() == 0 && MaterialOf(s2) == shared, $"{Static}: the group change did not rebind that swoosh alone");
            s2.SetOpacityGroup(EffectOpacityGroup.Party);
            Expect(MaterialOf(s2) == party, $"{Static}: the party form is not shared");
            s1.SetOpacityGroup(EffectOpacityGroup.Full);
            Expect(MaterialOf(s1) == shared, $"{Static}: back to full did not take the shared form");
        }
        s1?.QueueFree(); s2?.QueueFree();

        // neither: the shared single-map material
        var p = Make(Plain);
        Expect(p != null && p.Multi == null && MaterialOf(p) is ShaderMaterial pm
            && (pm.Shader == ((ShaderMaterial)SwooshEffect.MaterialFor(null, EffectStripParam.AlphaStandard, 1f)).Shader
                || pm.Shader == ((ShaderMaterial)SwooshEffect.MaterialFor(null, EffectStripParam.AlphaAdd, 1f)).Shader), $"{Plain}: not on the single-map material");
        p?.QueueFree();
        int tinted = WholeList();
        Captured();
        GD.Print($"swoosh multi map: {movedMaps} moved maps, {rowChecks} row checks, {tinted} swoosh nifs tinted");
    }
}

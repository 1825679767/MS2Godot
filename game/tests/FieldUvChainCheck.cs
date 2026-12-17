using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/field_uv_chain.tscn, game data) of the field shaders' uv controllers of more than 4 keys
/// (ModelBuilder.SetUvTransforms, field_uv.gdshaderinc): the field material (and the glow twin's, when one is drawn)
/// of each listed model carries every key of its 5-7-key controllers in chained slots, and the slots evaluated as map_uv
/// does give the controller's whole key curve (FloatAnim.At, NiFloatKey::GenInterp) across its loop.
/// Needs MS2_DATA and MS2_NIFXML (or local.cfg). A model missing from the data is skipped; none found fails. Quits with 0
/// when all hold, else 1.
/// </summary>
public partial class FieldUvChainCheck : Node
{
    const string Archive = "Resource/Model/Map";
    static readonly string[] Nifs =
    {
        "henesys/field/he_fi_struc_bank_a01.nif", "common/field/co_fi_funct_comicshelf_a01.nif",
        "common/quest/co_quest_lamestone_a01_on.nif", "effect/eff_co_magicsquare_a01.nif", "sf/indoor/sf_in_decal_picture_c01.nif",
    };
    static readonly string[] UvMaps = { "base", "dark", "glow", "decal0", "detail" };
    readonly List<string> fails = new();

    public override void _Ready()
    {
        try { Run(); }
        catch (Exception e) { fails.Add($"{e.InnerException ?? e}"); }
        foreach (var f in fails) GD.PrintErr("field uv chain: FAIL " + f);
        GD.Print(fails.Count == 0 ? "field uv chain: PASS" : $"field uv chain: FAIL ({fails.Count})");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    void Run()
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var spec = ModelBuilder.SharedSpec(Settings.NifXml);
        var builder = new ModelBuilder(spec, packs) { TextureArchives = new[] { ModelBuilder.TextureArchive, "Resource/Model/Effect" } };
        int models = 0, controllers = 0, samples = 0;
        foreach (var nif in Nifs)
        {
            if (!packs.Exists(Archive, nif)) { GD.Print($"field uv chain: {nif}: not in this data"); continue; }
            models++;
            var md = ModelData.Load(NifFile.Load(spec, packs.Read(Archive, nif)));
            foreach (var m in md.Meshes)
            {
                var longs = m.UvAnims.Where(u => u.Times.Length > 4).ToList();
                if (longs.Count == 0) continue;
                var mats = new List<(string, ShaderMaterial)> { ("field", builder.BuildMesh(m, skin: false, instanceColor: true).SurfaceGetMaterial(0) as ShaderMaterial) };
                // the glow twin, when the field draws one (FieldBuilder.GlowOf)
                if (longs.Any(u => u.Slot == "glow") && builder.GlowMaterial(m, m.Uvs1 != null) is ShaderMaterial gm) mats.Add(("glow", gm));
                foreach (var (form, mat) in mats)
                {
                    if (mat == null) { fails.Add($"{nif} {m.Name}: no {form} material"); continue; }
                    foreach (var ua in longs)
                    {
                        int map = Array.IndexOf(UvMaps, ua.Slot);
                        if (form == "glow" && ua.Slot != "glow" || map < 0) continue;
                        controllers++;
                        float t0 = ua.Times[0], t1 = ua.Times[^1];
                        for (int i = 0; i <= 64; i++)
                        {
                            float t = t0 + (t1 - t0) * i / 64f + 0.013f;
                            float? got = Shader(mat, map, ua.Operation, t);
                            float want = ua.At(t);
                            samples++;
                            if (got is not { } g || MathF.Abs(g - want) > 1e-4f)
                            {
                                fails.Add($"{nif} {m.Name} {form} {ua.Slot} op {ua.Operation} ({ua.Times.Length} keys) t {t}: shader {got?.ToString() ?? "static"}, want {want}");
                                break;
                            }
                        }
                    }
                }
            }
        }
        GD.Print($"field uv chain: {models} models, {controllers} long controllers, {samples} samples");
        if (models == 0 || controllers == 0) fails.Add($"nothing checked ({models} models, {controllers} controllers)");
    }

    // field_uv's map_uv over the material's uv_ctl params for one map component: the last slot on it that runs at scene time
    // t (a continuation slot only past its first key), or null when no slot moves it.
    static float? Shader(ShaderMaterial mat, int map, int op, float t)
    {
        int n = mat.GetShaderParameter(ShaderParam.UvCtlCount).AsInt32();
        if (n == 0) return null;
        var target = mat.GetShaderParameter(ShaderParam.UvCtlTarget).AsInt32Array();
        var keys = mat.GetShaderParameter(ShaderParam.UvCtlKeys).AsInt32Array();
        var time = Vec4s(mat, ShaderParam.UvCtlTime);
        var kt = Vec4s(mat, ShaderParam.UvCtlT);
        var kv = Vec4s(mat, ShaderParam.UvCtlV);
        var kin = Vec4s(mat, ShaderParam.UvCtlIn);
        var kout = Vec4s(mat, ShaderParam.UvCtlOut);
        float? r = null;
        for (int c = 0; c < n; c++)
        {
            if (target[c] != map * 8 + op) continue;
            var tm = time[c];
            float span = tm.Y - tm.X;
            float lt = span == 0f ? tm.X : tm.X + Mod(tm.Z * t + tm.W - tm.X, span);
            if (keys[c] >= ModelBuilder.UvCtlContinuation && lt <= kt[c].X) continue;
            int k = keys[c] % 32 / 4;
            var fa = new FloatAnim { KeyType = keys[c] % 4, Times = new float[k], Values = new float[k], InTans = new float[k], OutTans = new float[k] };
            for (int j = 0; j < k; j++) { fa.Times[j] = kt[c][j]; fa.Values[j] = kv[c][j]; fa.InTans[j] = kin[c][j]; fa.OutTans[j] = kout[c][j]; }
            r = fa.KeyAt(lt);
        }
        return r;
    }

    static Vector4[] Vec4s(ShaderMaterial mat, StringName p) => mat.GetShaderParameter(p).AsVector4Array();
    static float Mod(float x, float y) => x - y * MathF.Floor(x / y);
}

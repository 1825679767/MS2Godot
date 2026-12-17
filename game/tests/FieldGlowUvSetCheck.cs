using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/field_glow_uv_set.tscn, game data) of a field glow map on the mesh's third uv set (the lapenta
/// lamps, NiStandardMaterialDescriptor::SetTextureMapUVsDescriptor reading the map's texture index as its uv set):
/// - the model carries TEXCOORD2 (ModelMesh.Uvs2), and the field mesh arrays carry it in CUSTOM1 as RG float, vertex for
///   vertex, with the format bit set;
/// - its glow material reads CUSTOM1 (glow_uv_custom) rather than UV or UV2;
/// - a glow map on another set in the same models keeps no CUSTOM1 and does not read it.
/// Needs MS2_DATA and MS2_NIFXML (or local.cfg). A model missing from the data fails. Quits with 0 when all hold, else 1.
/// </summary>
public partial class FieldGlowUvSetCheck : Node
{
    const string Archive = "Resource/Model/Map";
    static readonly string[] HighNifs = { "common/indoor/co_in_prop_lapenta_a01.nif", "common/indoor/co_in_prop_lapenta_a03.nif" };
    readonly List<string> fails = new();

    public override void _Ready()
    {
        try { Run(); }
        catch (Exception e) { fails.Add($"{e.InnerException ?? e}"); }
        foreach (var f in fails) GD.PrintErr("field glow uv set: FAIL " + f);
        GD.Print(fails.Count == 0 ? "field glow uv set: PASS" : $"field glow uv set: FAIL ({fails.Count})");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    void Expect(bool ok, string what) { if (!ok) fails.Add(what); }

    void Run()
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var spec = ModelBuilder.SharedSpec(Settings.NifXml);
        var builder = new ModelBuilder(spec, packs) { TextureArchives = new[] { ModelBuilder.TextureArchive, "Resource/Model/Effect" } };
        int high = 0, low = 0;
        foreach (var nif in HighNifs)
        {
            if (!packs.Exists(Archive, nif)) { fails.Add($"{nif}: not in this data"); continue; }
            var md = ModelData.Load(NifFile.Load(spec, packs.Read(Archive, nif)));
            foreach (var m in md.Meshes)
            {
                if (!m.Maps.TryGetValue("glow", out var map)) continue;
                var arrays = ModelBuilder.MeshArrays(m, out ulong format, skin: false, instanceColor: true);
                var gm = builder.GlowMaterial(m, m.Uvs1 != null) as ShaderMaterial;
                bool custom = gm != null && gm.GetShaderParameter(ShaderParam.GlowUvCustom).AsBool();
                ulong c1 = (format >> (int)Mesh.ArrayFormat.FormatCustom1Shift) & (ulong)Mesh.ArrayFormat.FormatCustomMask;
                if (map.UvSet == 2)
                {
                    high++;
                    Expect(m.Uvs2 != null && m.Uvs2.Length == m.Uvs.Length, $"{nif} {m.Name}: TEXCOORD2 not read ({m.Uvs2?.Length}, uv {m.Uvs.Length})");
                    Expect(m.Uvs2 == null || !m.Uvs2.SequenceEqual(m.Uvs), $"{nif} {m.Name}: TEXCOORD2 equals TEXCOORD (no difference to check)");
                    var got = arrays[(int)Mesh.ArrayType.Custom1].Obj as float[];
                    Expect(got != null && m.Uvs2 != null && got.SequenceEqual(m.Uvs2), $"{nif} {m.Name}: CUSTOM1 is not TEXCOORD2 ({got?.Length})");
                    Expect(c1 == (ulong)Mesh.ArrayCustomFormat.RgFloat, $"{nif} {m.Name}: CUSTOM1 format {c1}, want RG float");
                    Expect(gm != null, $"{nif} {m.Name}: no glow material");
                    Expect(custom, $"{nif} {m.Name}: glow material does not read CUSTOM1");
                }
                else
                {
                    low++;
                    Expect(!custom && c1 == 0, $"{nif} {m.Name}: glow on set {map.UvSet} reads CUSTOM1 ({custom}, format {c1})");
                }
            }
        }
        GD.Print($"field glow uv set: {high} glow maps on set 2, {low} on other sets");
        Expect(high > 0, "no glow map on set 2 checked");
    }
}

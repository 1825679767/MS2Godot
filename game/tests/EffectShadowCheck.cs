using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Options;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2Godot.Net;
using Ms2Godot.Ui;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/effect_shadow.tscn, game data) of a nif part's useShadow (EffectInstance.CastShadows;
/// SetShadowCaster, nifeffectparam.cpp:804): every opaque mesh of a useShadow part has one shadow-only twin on its own mesh and
/// skin, a part without useShadow has none, in the field and as an item's hung model, and a counted copy goes only to a part
/// that casts alike. Counts the shadow draws and triangles of twenty gliders. Needs MS2_DATA and MS2_NIFXML (or local.cfg).
/// With a display and EFFECT_SHADOW_SHOT=&lt;png&gt; it draws one glider over a plane under a sun instead and saves that picture, a
/// second one without its shadow meshes beside it. Quits with 0 when all hold, else 1.
/// </summary>
public partial class EffectShadowCheck : Node3D
{
    const int Other = 3;   // a caster that is not the own pc
    int fails;
    void Want(bool ok, string what) { if (ok) return; fails++; if (fails < 40) GD.PrintErr("effect shadow: FAIL " + what); }

    public override void _Ready()
    {
        if (System.Environment.GetEnvironmentVariable("EFFECT_SHADOW_SHOT") is { Length: > 0 } png) { Shot(png); return; }
        try { Run(); }
        catch (Exception e) { fails++; GD.PrintErr($"effect shadow: FAIL {e}"); }
        GD.Print(fails == 0 ? "effect shadow: PASS" : $"effect shadow: FAIL ({fails})");
        GetTree().Quit(fails == 0 ? 0 : 1);
    }

    async void Shot(string png)
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var spec = ModelBuilder.SharedSpec(Settings.NifXml);
        var builder = new ModelBuilder(spec, packs);
        var table = EffectTable.For(packs);
        var part = packs.List("Xml").Where(e => e.StartsWith("effect/ch/fly/", StringComparison.Ordinal)).SelectMany(e => table.Get(e["effect/".Length..]) ?? new())
            .First(p => p.UseShadow && p.FilePath != null && packs.Exists("Resource/Model/Effect", p.FilePath.Replace('\\', '/').ToLowerInvariant())
                && EffectScene.Load(NifFile.Load(spec, packs.Read("Resource/Model/Effect", p.FilePath.Replace('\\', '/').ToLowerInvariant()))).Meshes.Any(m => !m.Master && EffectInstance.Casts(m.Mesh)));
        AddChild(new MeshInstance3D { Mesh = new PlaneMesh { Size = new Vector2(1500, 1500) }, MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.6f, 0.7f, 0.6f) } });
        var sun = new DirectionalLight3D { ShadowEnabled = true, DirectionalShadowMaxDistance = 2500 };
        AddChild(sun);
        sun.LookAtFromPosition(new Vector3(200, 600, 150), Vector3.Zero);
        var cam = new Camera3D { Far = 5000 };
        AddChild(cam);
        cam.LookAtFromPosition(new Vector3(0, 420, 620), new Vector3(0, 60, 0));
        var fx = EffectInstance.For(part, Other, EffectScene.Load(NifFile.Load(spec, packs.Read("Resource/Model/Effect", part.FilePath.Replace('\\', '/').ToLowerInvariant()))), builder, 60, 0, false, EffectOpacityGroup.Full);
        fx.Transform = new Transform3D(new Basis(Vector3.Right, -Mathf.Pi / 2), new Vector3(0, 160, 0));
        AddChild(fx);
        for (int i = 0; i < 90; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        using var with = GetViewport().GetTexture().GetImage();
        foreach (var c in Casters(fx)) c.Visible = false;
        for (int i = 0; i < 5; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        using var without = GetViewport().GetTexture().GetImage();
        using var both = Image.CreateEmpty(with.GetWidth() * 2, with.GetHeight(), false, with.GetFormat());
        both.BlitRect(with, new Rect2I(Vector2I.Zero, with.GetSize()), Vector2I.Zero);
        both.BlitRect(without, new Rect2I(Vector2I.Zero, without.GetSize()), new Vector2I(with.GetWidth(), 0));
        GD.Print($"effect shadow: {part.FilePath}: {Casters(fx).Count} shadow meshes, {both.SavePng(png)}");
        GetTree().Quit(0);
    }

    static void Collect<T>(Node n, List<T> into) where T : Node
    {
        if (n is T t) into.Add(t);
        for (int i = 0; i < n.GetChildCount(); i++) Collect(n.GetChild(i), into);
    }

    static List<MeshInstance3D> Casters(Node root)
    {
        var all = new List<MeshInstance3D>();
        Collect(root, all);
        return all.Where(m => m.CastShadow != GeometryInstance3D.ShadowCastingSetting.Off).ToList();
    }

    static int Triangles(MeshInstance3D m)
    {
        int n = 0;
        for (int s = 0; s < m.Mesh.GetSurfaceCount(); s++)
        {
            using var a = m.Mesh.SurfaceGetArrays(s);
            int idx = a[(int)Mesh.ArrayType.Index].AsInt32Array().Length;
            n += (idx > 0 ? idx : a[(int)Mesh.ArrayType.Vertex].AsVector3Array().Length) / 3;
        }
        return n;
    }

    void Run()
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var spec = ModelBuilder.SharedSpec(Settings.NifXml);
        var builder = new ModelBuilder(spec, packs);
        var table = EffectTable.For(packs);
        const string archive = "Resource/Model/Effect";
        var parts = new Dictionary<string, (EffectPart Part, string Xml)>();
        var plain = new Dictionary<string, (EffectPart Part, string Xml)>();
        foreach (var e in packs.List("Xml").Where(e => e.StartsWith("effect/", StringComparison.Ordinal) && e.EndsWith(".xml", StringComparison.Ordinal)))
        {
            string xml = e["effect/".Length..];
            foreach (var p in table.Get(xml) ?? new())
            {
                if (p.Type != "nif" || string.IsNullOrEmpty(p.FilePath)) continue;
                string nif = p.FilePath.Replace('\\', '/').ToLowerInvariant();
                if (!packs.Exists(archive, nif)) continue;
                if (p.UseShadow) parts.TryAdd(nif, (p, xml)); else if (plain.Count < 60 && xml.StartsWith("ch/", StringComparison.Ordinal)) plain.TryAdd(nif, (p, xml));
            }
        }
        EffectInstance Made(EffectPart p, string nif) =>
            EffectInstance.For(p, Other, EffectScene.Load(NifFile.Load(spec, packs.Read(archive, nif))), builder, 5, 0, false, EffectOpacityGroup.Full);

        int twins = 0, own = 0, none = 0;
        var gliders = new List<(string Nif, int Draws, int Tris)>();
        foreach (var (nif, (part, xml)) in parts)
        {
            var fx = Made(part, nif);
            AddChild(fx);
            fx._Process(0.1); fx._Process(0.3);
            var c = Casters(fx);
            var want = EffectScene.Load(NifFile.Load(spec, packs.Read(archive, nif))).Meshes.Where(m => !m.Master && EffectInstance.Casts(m.Mesh)).ToList();
            Want(c.Count <= want.Count && (c.Count > 0 || want.Count == 0), $"{xml}: {c.Count} shadow meshes for {want.Count} opaque ones");
            foreach (var m in c)
            {
                var of = m.GetParent() as MeshInstance3D;
                Want(m.CastShadow == GeometryInstance3D.ShadowCastingSetting.ShadowsOnly && of != null && of.Mesh == m.Mesh && of.Skin == m.Skin
                    && (m.Skin == null || m.GetNodeOrNull(m.Skeleton) == of.GetNodeOrNull(of.Skeleton)), $"{xml}: {m.Name} is not its mesh's shadow");
                var mat = m.MaterialOverride as ShaderMaterial; var drawn = of?.MaterialOverride as ShaderMaterial;
                Want(mat?.Shader != null, $"{xml}: {m.Name} has no material");
                foreach (var name in new[] { "morph_w", "base_r0", "base_r1", "tex" })
                {
                    using var a = mat?.GetShaderParameter(name) ?? default; using var b = drawn?.GetShaderParameter(name) ?? default;
                    if (a.VariantType == Variant.Type.Nil) continue;
                    own++;
                    Want(a.Obj.Equals(b.Obj), $"{xml}: {m.Name}'s shadow has {name} {a}, the mesh {b}");
                }
            }
            twins += c.Count;
            if (c.Count == 0) none++;
            if (xml.StartsWith("ch/fly/", StringComparison.Ordinal)) gliders.Add((nif, c.Count, c.Sum(Triangles)));
            fx.Free();
        }
        Want(parts.Count > 200 && twins > 200, $"{parts.Count} nifs with {twins} shadow meshes");
        gliders.Sort((a, b) => b.Draws.CompareTo(a.Draws));
        GD.Print($"effect shadow: {parts.Count} nifs, {twins} shadow meshes, {none} nifs without an opaque mesh, {own} parameters followed");
        GD.Print($"effect shadow: 20 gliders: {20 * gliders.Average(g => g.Draws):0} draws and {20 * gliders.Average(g => g.Tris):0} triangles for each shadow split on average, {gliders.Take(20).Sum(g => g.Draws)} draws and {gliders.OrderByDescending(g => g.Tris).Take(20).Sum(g => g.Tris)} triangles for the twenty largest");

        foreach (var (nif, (part, xml)) in plain)
        {
            var fx = Made(part, nif);
            AddChild(fx);
            Want(Casters(fx).Count == 0, $"{xml}: no useShadow, but {Casters(fx).Count} meshes cast");
            fx.Free();
            var hung = EffectNif.Build(builder, packs, part, 0);
            AddChild(hung);
            Want(Casters(hung).Count == 0, $"{xml}: no useShadow, but {Casters(hung).Count} of the hung model's meshes cast");
            hung.Free();
        }
        int hungCast = 0;
        foreach (var (nif, (part, xml)) in parts.Take(40))
        {
            var hung = EffectNif.Build(builder, packs, part, 0);
            AddChild(hung);
            hungCast += Casters(hung).Count;
            hung.Free();
        }
        Want(hungCast > 0, "no hung model with useShadow casts");

        // a character whose shadow is disabled: the effect on it still casts, its own mesh does not, and both do after
        var (key, (some, _)) = parts.First(p => CastersOf(p.Value.Part, p.Key) > 0);
        var owner = new Node3D(); AddChild(owner);
        var body = new MeshInstance3D { Mesh = new BoxMesh() }; owner.AddChild(body);
        var worn = Made(some, key); owner.AddChild(worn);
        int before = Casters(worn).Count;
        bool Cast() => body.CastShadow != GeometryInstance3D.ShadowCastingSetting.Off;
        int Shown() => Casters(worn).Count(c => c.Visible);
        FieldShadows.SetShadowEnabled(owner, false);
        Want(!Cast() && Shown() == before, $"shadow disabled: the body casts {Cast()}, {Shown()} of the effect's {before} casters are left");
        FieldShadows.SetShadowEnabled(owner, true);
        Want(Cast() && Shown() == before, $"shadow enabled again: the body casts {Cast()}, {Shown()} of the effect's {before} casters are left");
        owner.Free();

        // a counted copy that casts is not given to a part that does not
        int CastersOf(EffectPart p, string nif) { var fx = Made(p, nif); AddChild(fx); int n = Casters(fx).Count; fx.Free(); return n; }
        var (my, others) = (some.MyReferCount, some.OtherReferCount);
        some.OtherReferCount = 1;
        string refer = some.ReferKey;
        some.ReferKey ??= key;
        var scene = EffectScene.Load(NifFile.Load(spec, packs.Read(archive, key)));
        EffectInstance Counted() => EffectInstance.For(some, Other, scene, builder, 5, 0, false, EffectOpacityGroup.Full);
        var one = Counted(); AddChild(one);
        var two = Counted(); if (two.GetParent() == null) AddChild(two);
        Want(one == two && Casters(two).Count > 0, "a copy taken over lost its shadow");
        some.UseShadow = false;
        var three = Counted(); if (three.GetParent() == null) AddChild(three);
        Want(three != two && Casters(three).Count == 0, "a part without useShadow took a copy that casts");
        some.UseShadow = true;
        (some.MyReferCount, some.OtherReferCount, some.ReferKey) = (my, others, refer);
        EffectInstance.ForgetCounted();
    }
}

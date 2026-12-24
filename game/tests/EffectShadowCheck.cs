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
/// SetShadowCaster, nifeffectparam.cpp:804): every mesh of a useShadow part that the client's shadow culling keeps
/// (EffectInstance.Casts) has one shadow-only twin on its own mesh and skin, culled as its mesh also under a mirrored basis,
/// a part without useShadow has none, in the field, on the ground and as an item's hung model, and a counted copy goes only to a part that casts alike. The shadow level's and the owner's walks leave an
/// effect's shadow as it is, a cleared model's do not, and a node factor below 1 takes it. A blended mesh casts while its alpha is 1.
/// Counts the shadow draws and triangles of twenty gliders. Needs MS2_DATA and MS2_NIFXML (or local.cfg).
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
                && EffectScene.Load(NifFile.Load(spec, packs.Read("Resource/Model/Effect", p.FilePath.Replace('\\', '/').ToLowerInvariant()))).Meshes.Any(m => !m.Master && EffectInstance.Casts(m)));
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

        // the culled side in a material's render modes
        static string Culls(Material m)
        {
            string code = (m as ShaderMaterial)?.Shader?.Code ?? "";
            return new[] { "cull_back", "cull_front", "cull_disabled" }.FirstOrDefault(code.Contains) ?? "none";
        }
        int twins = 0, own = 0, none = 0, sided = 0;
        var gliders = new List<(string Nif, int Draws, int Tris)>();
        foreach (var (nif, (part, xml)) in parts)
        {
            var fx = Made(part, nif);
            AddChild(fx);
            fx._Process(0.1); fx._Process(0.3);
            var c = Casters(fx);
            var want = EffectScene.Load(NifFile.Load(spec, packs.Read(archive, nif))).Meshes.Where(m => !m.Master && EffectInstance.Casts(m)).ToList();
            Want(c.Count <= want.Count && (c.Count > 0 || want.Count == 0), $"{xml}: {c.Count} shadow meshes for {want.Count} that cast");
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
            // the same under a mirrored basis (an x-mirrored effect): the drawn side turns, and the shadow's with it
            if (c.Count == 0 || sided >= 60) continue;
            var mirror = Made(part, nif);
            mirror.Transform = new Transform3D(Basis.FromScale(new Vector3(-1, 1, 1)), Vector3.Zero);
            AddChild(mirror);
            foreach (var m in Casters(mirror))
            {
                var of = m.GetParent() as MeshInstance3D;
                string side = Culls(of?.MaterialOverride);
                if (side != "cull_disabled") sided++;
                Want(Culls(m.MaterialOverride) == side, $"{xml}: mirrored, {m.Name} is drawn {side}, its shadow {Culls(m.MaterialOverride)}");
            }
            mirror.Free();
        }
        Want(sided > 10, $"{sided} mirrored meshes with one side");
        Want(parts.Count > 200 && twins > 200, $"{parts.Count} nifs with {twins} shadow meshes");
        Blended(parts.Select(p => (p.Key, p.Value.Part)), Made);
        gliders.Sort((a, b) => b.Draws.CompareTo(a.Draws));
        GD.Print($"effect shadow: {parts.Count} nifs, {twins} shadow meshes, {none} nifs where nothing casts, {own} parameters followed");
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
        var (key, (some, _)) = parts.First(p => SolidOnly(p.Value.Part, p.Key));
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
        // the shadow level's walk (UpdateShadow) passes an effect by, hung as a model too: at the level where the sun's shadow is on
        // and a character's is still the simple one, a glider casts and the character does not
        var item = EffectNif.Build(builder, packs, some, 0); owner.AddChild(item);
        int itemCasts = Casters(item).Count;
        int ItemShown() => Casters(item).Count(c => c.IsVisibleInTree() && c.Visible);
        FieldShadows.Begin(packs, 0);
        FieldShadows.ApplyLevel(packs, 2);
        Want(FieldShadows.MapObjects && !FieldShadows.RealShadow(GraphicOptionTable.MyPC), $"level {FieldShadows.Level}: the sun casts {FieldShadows.MapObjects}, the own pc {FieldShadows.RealShadow(GraphicOptionTable.MyPC)}");
        FieldShadows.ModelCasters(owner, GraphicOptionTable.MyPC);
        FieldShadows.Recast(owner);
        Want(!Cast() && Shown() == before && itemCasts > 0 && ItemShown() == itemCasts, $"below the level: the body casts {Cast()}, {Shown()} of the effect's {before} and {ItemShown()} of the item's {itemCasts} casters are left");
        FieldShadows.SetShadowEnabled(owner, false);
        Want(ItemShown() == itemCasts, $"shadow disabled: {ItemShown()} of the item's {itemCasts} casters are left");
        FieldShadows.SetShadowEnabled(owner, true);

        // a node factor below 1 blends it, so the shadow culling leaves it out (SetNodeAlpha); its end or a new run gives it back
        worn.ExternalAlpha = 0.5f; worn.ExternalAlpha = 0.4f;
        Want(Shown() == 0, $"faded: {Shown()} of the effect's {before} casters are left");
        worn.ExternalAlpha = 1f;
        Want(Shown() == before, $"faded in: {Shown()} of the effect's {before} casters are back");
        worn.ExternalAlpha = 0.5f; worn.Restart(0);
        Want(Shown() == before, $"started again in a fade: {Shown()} of the effect's {before} casters are back");
        // a fade-out turns no blending on: an opaque mesh's shadow stays to its end, a blended one's goes with its alpha
        worn.OffFadeOut = false; worn.StartFadeOut(5f); worn._Process(0.1);
        int solid = Casters(worn).Count(EffectInstance.CastsAlways);
        Want(Shown() == solid, $"fading out: {Shown()} of the effect's {before} casters are left, {solid} are opaque");

        // SetShadowCaster(model, false) enters the effects on it
        FieldShadows.CastersOff(owner);
        Want(Shown() == 0 && ItemShown() == 0, $"casters cleared: {Shown()} of the effect's and {ItemShown()} of the item's casters are left");
        owner.Free();

        // a counted copy that casts is not given to a part that does not
        bool SolidOnly(EffectPart p, string nif) { var fx = Made(p, nif); AddChild(fx); var c = Casters(fx); bool ok = c.Count > 0 && c.TrueForAll(EffectInstance.CastsAlways); fx.Free(); return ok; }
        var (my, others) = (some.MyReferCount, some.OtherReferCount);
        some.OtherReferCount = 1;
        string refer = some.ReferKey;
        some.ReferKey ??= key;
        var scene = EffectScene.Load(NifFile.Load(spec, packs.Read(archive, key)));
        EffectInstance Counted() => EffectInstance.For(some, Other, scene, builder, 5, 0, false, EffectOpacityGroup.Full);
        var one = Counted(); AddChild(one);
        var two = Counted(); if (two.GetParent() == null) AddChild(two);
        Want(one == two && Casters(two).Count > 0, "a copy taken over lost its shadow");
        // also one whose casts were cleared with the model it hung on, or that was fading
        FieldShadows.CastersOff(two); two.ExternalAlpha = 0.2f;
        two = Counted(); if (two.GetParent() == null) AddChild(two);
        Want(one == two && Casters(two).Count > 0 && Casters(two).All(c => c.Visible), "a copy taken over from a model without casters casts nothing");
        some.UseShadow = false;
        var three = Counted(); if (three.GetParent() == null) AddChild(three);
        Want(three != two && Casters(three).Count == 0, "a part without useShadow took a copy that casts");
        some.UseShadow = true;
        (some.MyReferCount, some.OtherReferCount, some.ReferKey) = (my, others, refer);
        EffectInstance.ForgetCounted();
        Ground(packs, builder, table);
    }

    /// <summary>A blended mesh's shadow is there while the alpha its material draws with is 1 and gone else, through three seconds of the
    /// effect, and a fade-out takes it; a mesh that never blends is left alone.</summary>
    void Blended(IEnumerable<(string Nif, EffectPart Part)> parts, Func<EffectPart, string, EffectInstance> made)
    {
        int nifs = 0, shown = 0, held = 0, flips = 0, faded = 0;
        foreach (var (nif, part) in parts)
        {
            var fx = made(part, nif);
            AddChild(fx);
            var twins = Casters(fx).Where(c => !EffectInstance.CastsAlways(c)).ToList();
            if (twins.Count > 0) nifs++;
            var last = new bool?[twins.Count];
            void Look(string when)
            {
                for (int i = 0; i < twins.Count; i++)
                {
                    var sm = (twins[i].GetParent() as MeshInstance3D)?.MaterialOverride as ShaderMaterial;
                    using var a = sm?.GetShaderParameter("alpha") ?? default; using var ho = sm?.GetShaderParameter("ho_emi") ?? default;
                    float alpha = ho.VariantType == Variant.Type.Vector4 ? ho.AsVector4().W : a.VariantType == Variant.Type.Float ? a.AsSingle() : float.NaN;
                    bool want = MathF.Abs(alpha - 1f) < 1e-6f;
                    Want(twins[i].Visible == want, $"{nif}: {twins[i].Name} {when}: alpha {alpha}, its shadow is {(twins[i].Visible ? "shown" : "hidden")}");
                    if (want) shown++; else held++;
                    if (last[i] is { } was && was != want) flips++;
                    last[i] = want;
                }
            }
            Look("new");
            if (twins.Count > 0) for (int i = 0; i < 30; i++) { fx._Process(0.1); Look($"step {i}"); }
            if (twins.Exists(t => t.Visible))
            {
                fx.OffFadeOut = false; fx.StartFadeOut(5f); fx._Process(0.5);
                Look("fading out");
                if (!twins.Exists(t => t.Visible)) faded++;
            }
            fx.Free();
        }
        GD.Print($"effect shadow: {nifs} nifs with a blended mesh that can cast: {shown} readings with a shadow, {held} without, {flips} changes, {faded} gone in the fade-out");
        Want(nifs > 0 && shown > 0 && faded > 0, $"blended: {nifs} nifs, {shown} shown, {faded} faded");
    }

    /// <summary>A step's or a landing's effect with useShadow casts, and its kept copy is not given to one without.</summary>
    void Ground(PackSet packs, ModelBuilder builder, EffectTable table)
    {
        const string xml = "ch/fly/";
        var (file, part) = packs.List("Xml").Where(e => e.StartsWith("effect/" + xml, StringComparison.Ordinal)).Select(e => e["effect/".Length..])
            .Select(x => (x, table.Get(x) is { Count: 1 } l ? l[0] : null))
            .First(x => x.Item2 is { UseShadow: true, StartDelay: 0 } p && !string.IsNullOrEmpty(p.FilePath) && packs.Exists("Resource/Model/Effect", p.FilePath.Replace('\\', '/').ToLowerInvariant())
                && EffectScene.Load(NifFile.Load(builder.Spec, packs.Read("Resource/Model/Effect", p.FilePath.Replace('\\', '/').ToLowerInvariant()))).Meshes.Any(m => !m.Master && EffectInstance.Casts(m)));
        var ground = new GroundEffects(packs, builder) { ProcessMode = ProcessModeEnum.Disabled };
        AddChild(ground);
        float duration = part.Duration;
        part.Duration = 0.5f;
        void End() { for (int i = ground.GetChildCount() - 1; i >= 0; i--) ground.GetChild(i)._Process(1); }
        ground.Play(file, Vector3.Zero, 0);
        Want(Casters(ground).Count > 0, $"{file} on the ground casts nothing");
        End();
        part.UseShadow = false;
        ground.Play(file, Vector3.Zero, 0);
        Want(ground.Released == 1 && Casters(ground).Count == 0, $"{file} on the ground without useShadow took the copy that casts");
        End();
        (part.UseShadow, part.Duration) = (true, duration);
        ground.Free();
    }
}

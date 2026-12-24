using System.Collections.Generic;
using System.Reflection;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2Godot.Net;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/node_fade.tscn, no game data): SetNodeAlpha on a built character (NodeFade) and the own
/// player's invincible blink driving it (LiveSession's combat effects tick, PC::FUN_1416615f0 pc.cpp:2612).
/// - ModelBuilder.Attached marks the character meshes without an alpha controller with their blended form;
/// - a factor below 1 swaps an opaque mesh to the blended form (a material override) and sets the node_alpha instance
///   uniform; a blended mesh keeps its material and takes the factor;
/// - the faded tree casts no shadow (SetNodeAlpha's blended root, which ShadowCullingProcess::Process skips with everything
///   under it, unit_141753550.cpp:114-118): the meshes cast nothing and the blended mesh's shadow-only twin is hidden, no node
///   is added, and the restore gives the casts back; an owner's shadow disabled during the fade keeps them until it is
///   enabled again, one enabled during the fade gives none back before the restore, and a model whose casters were cleared
///   during the fade gets none back (FieldShadows);
/// - the walk-skipped meshes (an alpha controller, the particle flag) are not faded but stop casting with the faded tree
///   (the same shadow culling) and cast again with the restore; a marked mesh's glow twin fades with it (the glow pass reads
///   the same material alpha, MS2GlowMaterial ms2glowmaterial.cpp:30-108): a blended copy of its glow material in the
///   instance form takes the factor, the restore puts its own material back, and the cached fade (Collect, Set(list)) does
///   the same;
/// - the meshes draw in their shaders' form that declares no instance uniform until a fade (the opaque mesh's swapped form,
///   the blended mesh's own material copied) puts them in the INSTANCE_PARAMS form; the alpha-controller mesh is built in it;
/// - the instance forms of the built meshes' forms are warmed (ModelBuilder.WarmInstanceForms, as the load does): no fade,
///   chaos change or portrait copy gives an instance form its first material; a blended mesh is put in the instance form once
///   when its fade starts, not every fade frame; a portrait copy leaves the shadow-only twins in their form; the face layer
///   follows its layer into the instance form;
/// - a mesh flagged 0x400 (IS_PARTICLE_SYSTEM) is not marked; a mesh without its own material takes the root's added one
///   (-1 times the factor, clamped to 0);
/// - a hidden mesh is skipped unless forced, a shown mesh under a hidden node is not; 1 forced restores every mesh, hidden ones
///   too;
/// - the blink's 0.9 frame reaches the own player's meshes, a mesh shown mid-blink takes it on the next frame, and the end
///   restores them; the game going, a field change (the icon kept) and the quit end it with the alpha restored.
/// Quits with 0 when all hold, else 1.
/// </summary>
public partial class NodeFadeCheck : Node
{
    const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;
    readonly List<string> fails = new();
    void Check(bool ok, string what) { if (!ok) fails.Add(what); }

    static ModelMesh Quad(string name)
    {
        return new ModelMesh
        {
            Name = name, FileName = name, Positions = new[] { -1f, -1, 0, 1, -1, 0, 1, 1, 0, -1, 1, 0 }, Normals = new[] { 0f, 0, 1, 0, 0, 1, 0, 0, 1, 0, 0, 1 },
            Indices = new[] { 0, 1, 2, 0, 2, 3 }, Ambient = new float[] { 0, 0, 0 }, Diffuse = new float[] { 0, 0, 0 }, Emissive = new float[] { 1, 1, 1 },
        };
    }

    static bool Unset(MeshInstance3D mi) => mi.GetInstanceShaderParameter(ShaderParam.NodeAlpha).VariantType == Variant.Type.Nil;
    static float Param(MeshInstance3D mi) => mi.GetInstanceShaderParameter(ShaderParam.NodeAlpha).VariantType == Variant.Type.Nil ? 1f : mi.GetInstanceShaderParameter(ShaderParam.NodeAlpha).AsSingle();

    /// <summary>A portrait copy (PortraitView.OwnLights) of a build the load warmed: no instance form compiled at the open, and
    /// the shadow-only twin of a blended mesh (ModelBuilder.Attached) stays in its form, which declares no instance uniform.</summary>
    void PortraitCopy(ModelBuilder mb)
    {
        var cast = Quad("cast"); cast.AlphaFlags = 0xED;   // blended, material alpha 1: the shadow culling keeps it, a twin casts
        var md = new ModelData { RootLocal = Xform.Identity };
        md.Meshes.AddRange(new[] { cast, Quad("plain") });
        var copy = mb.Build(md, "portrait");
        AddChild(copy);
        ModelBuilder.WarmInstanceForms();
        int cold = ModelBuilder.ColdInstanceForms;
        var skel = copy.GetNode("Model/" + ModelBuilder.SkeletonName);
        var c = skel.GetNode<MeshInstance3D>("cast");
        var twin = c.GetNodeOrNull<MeshInstance3D>("cast_shadow");
        Check(twin != null && twin.CastShadow == GeometryInstance3D.ShadowCastingSetting.ShadowsOnly, "the blended mesh has no shadow-only twin");
        Ui.PortraitView.OwnLights(copy, Ui.PortraitView.PortraitLightDir);
        Check(c.GetActiveMaterial(0) is ShaderMaterial cm && ModelBuilder.HasInstanceParams(cm.Shader)
              && skel.GetNode<MeshInstance3D>("plain").GetActiveMaterial(0) is ShaderMaterial pm && ModelBuilder.HasInstanceParams(pm.Shader),
            "the portrait copy's meshes are not in the instance form");
        Check(twin?.GetActiveMaterial(0) is ShaderMaterial tm && !ModelBuilder.HasInstanceParams(tm.Shader), "the shadow-only twin was put in the instance form");
        Check(ModelBuilder.ColdInstanceForms == cold, $"the portrait copy compiled {ModelBuilder.ColdInstanceForms - cold} instance form(s) at its open");
        RemoveChild(copy);
        copy.Free();
    }

    /// <summary>
    /// The face layer (Look.FaceTexture) on a mesh a chaos layer puts in the instance form while an emotion frame shows
    /// (ModelBuilder.UseInstanceParams replaces the layer with a copy in that form): the next frame and the stop still put the
    /// face's own material back, in the instance form (the chaos values stay declared); a stop right after the change too.
    /// </summary>
    void FaceLayer(ModelBuilder mb)
    {
        foreach (bool showAgain in new[] { true, false })
        {
            var md = new ModelData { RootLocal = Xform.Identity };
            md.Meshes.Add(Quad("face"));
            var pc = mb.Build(md, "face_pc");
            AddChild(pc);
            var face = pc.GetNode<MeshInstance3D>("Model/" + ModelBuilder.SkeletonName + "/face");
            // the face's own material told from an emotion frame's copy: Show with no texture entry sets has_tex false
            ((ShaderMaterial)face.Mesh.SurfaceGetMaterial(0)).SetShaderParameter(ShaderParam.HasTex, true);
            var ft = new Look.FaceTexture(pc, mb);
            Check(ft.Show("face", "", ""), "the face layer found no face mesh");
            ModelBuilder.UseInstanceParams(face);
            if (showAgain) ft.Show("face", "", "");
            ft.Stop();
            Check(face.GetActiveMaterial(0) is ShaderMaterial fm && fm.GetShaderParameter(ShaderParam.HasTex).AsBool() && ModelBuilder.HasInstanceParams(fm.Shader),
                $"the face layer's stop{(showAgain ? " after another frame" : "")} did not put the face's own material back in the instance form (an emotion frame, or the form without the chaos values)");
            RemoveChild(pc);
            pc.Free();
        }
        {
            // a stop, then a new material of the face's own (a dye copy, EquipApplier.SetColors), then a chaos layer: the next
            // frame's stop puts that dye back, not the material from before the stop
            var md = new ModelData { RootLocal = Xform.Identity };
            md.Meshes.Add(Quad("face"));
            var pc = mb.Build(md, "face_pc");
            AddChild(pc);
            var face = pc.GetNode<MeshInstance3D>("Model/" + ModelBuilder.SkeletonName + "/face");
            ((ShaderMaterial)face.Mesh.SurfaceGetMaterial(0)).SetShaderParameter(ShaderParam.HasTex, true);
            var ft = new Look.FaceTexture(pc, mb);
            ft.Show("face", "", "");
            ft.Stop();
            var dye = (ShaderMaterial)((ShaderMaterial)face.GetActiveMaterial(0)).Duplicate();
            var dyed = new Godot.Vector3(0.25f, 0.5f, 0.75f);
            dye.SetShaderParameter(ShaderParam.Color0, dyed);
            face.SetSurfaceOverrideMaterial(0, dye);
            ModelBuilder.UseInstanceParams(face);
            ft.Show("face", "", "");
            ft.Stop();
            Check(face.GetActiveMaterial(0) is ShaderMaterial fm && fm.GetShaderParameter(ShaderParam.HasTex).AsBool()
                  && fm.GetShaderParameter(ShaderParam.Color0).AsVector3() == dyed && ModelBuilder.HasInstanceParams(fm.Shader),
                "the face layer's stop after a dye change and a chaos layer put the face's material from before the dye back");
            RemoveChild(pc);
            pc.Free();
        }
    }

    /// <summary>The faded tree casts nothing, and the restore gives the casts back or leaves them to FieldShadows.</summary>
    void FadeCasts(ModelBuilder mb)
    {
        var cast = Quad("cast"); cast.AlphaFlags = 0xED;   // blended, material alpha 1: the shadow culling keeps it, a twin casts
        var md = new ModelData { RootLocal = Xform.Identity };
        md.Meshes.AddRange(new[] { cast, Quad("opaque") });
        var root = mb.Build(md, "caster");
        AddChild(root);
        var skel = root.GetNode("Model/" + ModelBuilder.SkeletonName);
        var o = skel.GetNode<MeshInstance3D>("opaque");
        var c = skel.GetNode<MeshInstance3D>("cast");
        var twin = c.GetNodeOrNull<MeshInstance3D>("cast_shadow");
        var oCast = o.CastShadow;
        var cCast = c.CastShadow;
        Check(oCast != GeometryInstance3D.ShadowCastingSetting.Off && twin is { Visible: true, CastShadow: GeometryInstance3D.ShadowCastingSetting.ShadowsOnly },
            "the caster model has no casting opaque mesh or no shown shadow-only twin");
        if (twin == null) { RemoveChild(root); root.Free(); return; }
        int kids = c.GetChildCount();
        bool None() => o.CastShadow == GeometryInstance3D.ShadowCastingSetting.Off && c.CastShadow == GeometryInstance3D.ShadowCastingSetting.Off && !twin.Visible;
        bool Back() => o.CastShadow == oCast && c.CastShadow == cCast && twin.Visible && twin.CastShadow == GeometryInstance3D.ShadowCastingSetting.ShadowsOnly;
        string State() => $"opaque {o.CastShadow}, blended {c.CastShadow}, twin {(twin.Visible ? "shown" : "hidden")}";

        NodeFade.Set(root, 0.5f, false);
        Check(None() && c.GetChildCount() == kids && o.GetChildCount() == 0, $"the faded model casts or got a node: {State()}");
        NodeFade.Set(root, 0.7f, false);
        Check(None(), $"the fade's next factor gave a cast back: {State()}");
        NodeFade.Set(root, 1f, true);
        Check(Back(), $"the restore did not give the casts back: {State()}");

        // the owner's shadow disabled during the fade: the restore keeps the casts for SetShadowEnabled(true)
        NodeFade.Set(root, 0.5f, false);
        FieldShadows.SetShadowEnabled(root, false);
        NodeFade.Set(root, 1f, true);
        Check(None() && FieldShadows.Holds(o, FieldShadows.CastHold.Disabled), $"the restore under a disabled shadow gave a cast back or kept none: {State()}");
        FieldShadows.SetShadowEnabled(root, true);
        Check(Back(), $"the shadow enabled after the fade did not give the casts back: {State()}");

        // disabled before the fade and enabled during it: nothing comes back until the restore
        FieldShadows.SetShadowEnabled(root, false);
        NodeFade.Set(root, 0.5f, false);
        FieldShadows.SetShadowEnabled(root, true);
        Check(None(), $"the shadow enabled during the fade gave a cast back: {State()}");
        NodeFade.Set(root, 1f, true);
        Check(Back(), $"the restore after the shadow came back did not give the casts back: {State()}");

        // the casters cleared during the fade: the restore gives none back
        NodeFade.Set(root, 0.5f, false);
        FieldShadows.CastersOff(root);
        NodeFade.Set(root, 1f, true);
        Check(None(), $"the restore gave a cast back to a model whose casters were cleared: {State()}");
        RemoveChild(root);
        root.Free();
    }

    /// <summary>The meshes SetNodeAlpha's walk skips stop casting with the faded tree (ShadowCullingProcess::Process
    /// @0x141753590, unit_141753550.cpp:92-99), and a marked mesh's glow twin fades with its mesh, through the walk and the
    /// cached fade.</summary>
    void FadeSkippedAndGlow(ModelBuilder mb)
    {
        bool wanted = GlowPass.Wanted;
        GlowPass.Wanted = true;
        var cache = (Dictionary<string, Texture2D>)typeof(ModelBuilder).GetField("textures", Private).GetValue(mb);
        var img = Image.CreateEmpty(4, 4, false, Image.Format.Rgba8);
        img.Fill(Colors.White);
        cache["glow.dds"] = ImageTexture.CreateFromImage(img);
        var lit = Quad("lit"); lit.Textures["glow"] = "glow.dds";
        var ctl = Quad("ctl"); ctl.AlphaFlags = 0xED; ctl.HasAlphaController = true;
        ctl.AlphaAnim = new AlphaAnim { Start = 0, Stop = 1, KeyType = 1, Times = new[] { 0f, 1f }, Values = new[] { 0.5f, 0.5f } };
        var part = Quad("part"); part.Flags = 0x400;
        var md = new ModelData { RootLocal = Xform.Identity };
        md.Meshes.AddRange(new[] { lit, ctl, part });
        var root = mb.Build(md, "glowfade");
        GlowPass.Wanted = wanted;
        AddChild(root);
        var skel = root.GetNode("Model/" + ModelBuilder.SkeletonName);
        var l = skel.GetNode<MeshInstance3D>("lit");
        var c = skel.GetNode<MeshInstance3D>("ctl");
        var p = skel.GetNode<MeshInstance3D>("part");
        var g = skel.GetNodeOrNull<MeshInstance3D>("lit" + ModelBuilder.GlowSuffix);
        Check(g != null && g.MaterialOverride is ShaderMaterial, "the glow-mapped mesh has no glow twin");
        Check(!c.HasMeta(NodeFade.Meta) && !p.HasMeta(NodeFade.Meta), "a walk-skipped mesh is marked for the fade");
        // the blended controller mesh casts through its shadow-only twin (ModelBuilder.Attached), the opaque particle mesh itself
        var ct = c.GetNodeOrNull<MeshInstance3D>("ctl_shadow");
        static bool Casting(GeometryInstance3D m) => m != null && m.Visible && m.CastShadow != GeometryInstance3D.ShadowCastingSetting.Off;
        Check(Casting(ct) && Casting(p), $"a walk-skipped mesh casts nothing before the fade: controller twin {ct?.CastShadow}, particle {p.CastShadow}");
        if (g == null || ct == null) { RemoveChild(root); root.Free(); return; }
        var own = g.MaterialOverride;
        bool Off() => !Casting(ct) && !Casting(p);
        bool Back() => Casting(ct) && Casting(p);
        string Casts() => $"controller twin {(ct.Visible ? ct.CastShadow.ToString() : "hidden")}, particle {p.CastShadow}";

        void Fades(string how, System.Action<float> set)
        {
            set(0.5f);
            var copy = g.MaterialOverride as ShaderMaterial;
            Check(copy != null && copy != own && g.HasMeta(NodeFade.Glow)
                && copy.Shader == ModelBuilder.GlowFadeForm(((ShaderMaterial)own).Shader, g.GetMeta(NodeFade.Glow).AsBool())
                && ModelBuilder.HasInstanceParams(copy.Shader), $"{how}: the glow twin does not draw the blended instance form at the fade");
            Check(Param(g) == 0.5f, $"{how}: the glow twin's node_alpha is {Param(g)} at the factor 0.5");
            Check(Off(), $"{how}: a walk-skipped mesh casts during the fade: {Casts()}");
            Check(Param(c) == 1f && Param(p) == 1f, $"{how}: a walk-skipped mesh took the factor");
            set(0.7f);
            Check(g.MaterialOverride == copy && Param(g) == 0.7f, $"{how}: the glow twin's next factor made a new copy or kept {Param(g)}");
            Check(Off(), $"{how}: the fade's next factor gave a walk-skipped mesh its cast back: {Casts()}");
            set(1f);
            Check(g.MaterialOverride == own && Param(g) == 1f, $"{how}: the restore did not put the glow twin's material back");
            Check(Back(), $"{how}: the restore did not give the walk-skipped meshes their casts back: {Casts()}");
        }
        Fades("the walk", f => NodeFade.Set(root, f, false));
        var list = new List<MeshInstance3D>();
        Fades("the cached fade", f => NodeFade.SetCached(root, list, f));
        // the sight fade's frames (SetCached on most frames): no allocation, and the cost per model frame
        NodeFade.SetCached(root, list, 0.5f);
        NodeFade.SetCached(root, list, 0.6f);
        var sw = new System.Diagnostics.Stopwatch();
        long bytes = System.GC.GetAllocatedBytesForCurrentThread();
        sw.Start();
        for (int i = 0; i < 1000; i++) NodeFade.SetCached(root, list, (i & 1) == 0 ? 0.5f : 0.6f);
        sw.Stop();
        bytes = System.GC.GetAllocatedBytesForCurrentThread() - bytes;
        GD.Print($"node fade: cached fade frame on {list.Count} meshes {sw.Elapsed.TotalMilliseconds:0.000} us ({bytes} B in 1000 frames)");
        Check(bytes == 0, $"1000 cached fade frames allocated {bytes} B");
        NodeFade.SetCached(root, list, 1f);
        RemoveChild(root);
        root.Free();
    }

    /// <summary>
    /// A glow twin's other writers and its mesh's visibility under the fade: a KF texture transform's SEQ_UV copy put on
    /// mid-fade (ActorSeqEffects, through NodeFade.SetGlowBase) draws in its own fade form and is what the restore puts back;
    /// a chaos layer's switch mid-fade (ChaosLayers, NodeFade.GlowParam) shows on the fade's copy and is kept after it; a
    /// chaos layer's made twin (ChaosGlowSource) fades with its mesh, joining a fade that runs, in a form the load warmed. A
    /// mesh hidden at the fade's start, shown and hidden again before the restore leaves no fade state behind, and the next
    /// fade takes its cast again.
    /// </summary>
    void FadeGlowFollowers(ModelBuilder mb)
    {
        bool wanted = GlowPass.Wanted;
        GlowPass.Wanted = true;
        var lit = Quad("flit"); lit.Textures["glow"] = "glow.dds"; lit.Material = "MS2CharacterMaterial";
        var bare = Quad("fbare"); bare.Material = "MS2CharacterMaterial";
        var md = new ModelData { RootLocal = Xform.Identity };
        md.Meshes.AddRange(new[] { lit, bare });
        var root = mb.Build(md, "glowfollow");
        GlowPass.Wanted = wanted;
        AddChild(root);
        ModelBuilder.WarmInstanceForms();
        var skel = root.GetNode("Model/" + ModelBuilder.SkeletonName);
        var l = skel.GetNode<MeshInstance3D>("flit");
        var b = skel.GetNode<MeshInstance3D>("fbare");
        var g = skel.GetNodeOrNull<MeshInstance3D>("flit" + ModelBuilder.GlowSuffix);
        Check(g != null && NodeFade.TwinOf(l) == g && b.HasMeta(NodeFade.Meta) && b.HasMeta(ChaosLayers.GlowSource),
            "glow followers: the fixture has no linked glow twin or no chaos glow source");
        if (g == null || !b.HasMeta(ChaosLayers.GlowSource)) { RemoveChild(root); root.Free(); return; }
        var own = (ShaderMaterial)g.MaterialOverride;
        static bool Casting(GeometryInstance3D m) => m.Visible && m.CastShadow != GeometryInstance3D.ShadowCastingSetting.Off;

        NodeFade.Set(root, 0.5f, false);
        var first = NodeFade.GlowFadeCopy(g);
        Check(NodeFade.GlowBase(g) == own && first != null && g.MaterialOverride == first,
            "glow followers: under the fade the twin's base is not its own material or it does not draw the fade's copy");
        // a null base mid-fade (a writer taking its material off): the fade state goes with the copy, the next step makes one again
        NodeFade.SetGlowBase(g, null);
        Check(g.MaterialOverride == null && NodeFade.GlowFadeCopy(g) == null && NodeFade.GlowBase(g) == null && Param(g) == 1f
            && first != null && !GodotObject.IsInstanceValid(first),
            $"glow followers: a null base mid-fade left fade state (copy {NodeFade.GlowFadeCopy(g) != null}, node_alpha {Param(g)}, old copy alive {first != null && GodotObject.IsInstanceValid(first)})");
        NodeFade.SetGlowBase(g, own);
        NodeFade.Set(root, 0.5f, false);
        first = NodeFade.GlowFadeCopy(g);
        Check(first != null && g.MaterialOverride == first && NodeFade.GlowBase(g) == own && Param(g) == 0.5f,
            "glow followers: after a null base the fade's next step did not make a copy of the base put back");
        // ActorSeqEffects.EnsureGlowMat's SEQ_UV copy, put on mid-fade
        var seq = MaterialCopy.Of(own);
        seq.Shader = ModelBuilder.SeqUvForm(own.Shader);
        NodeFade.SetGlowBase(g, seq);
        var fc = g.MaterialOverride as ShaderMaterial;
        Check(fc != null && fc != seq && NodeFade.GlowBase(g) == seq && fc == NodeFade.GlowFadeCopy(g) && ModelBuilder.HasSeqUv(fc.Shader)
            && ModelBuilder.HasInstanceParams(fc.Shader) && Param(g) == 0.5f,
            $"glow followers: a SEQ_UV copy put on mid-fade does not draw in the SEQ_UV fade form ({(fc == seq ? "the copy itself" : fc?.Shader?.ResourcePath)}, node_alpha {Param(g)})");
        Check(first != null && !GodotObject.IsInstanceValid(first), "glow followers: the fade copy SetGlowBase replaced was not disposed");
        // a chaos layer on the twin's mesh, mid-fade: the switch writes the base and the fade's copy
        var onLit = ChaosLayers.Add(l, 5, default);
        Check(fc.GetShaderParameter(ShaderParam.ChaosGlow).AsBool() && seq.GetShaderParameter(ShaderParam.ChaosGlow).AsBool(),
            $"glow followers: the chaos switch mid-fade missed the fade's copy ({fc.GetShaderParameter(ShaderParam.ChaosGlow)}) or the base ({seq.GetShaderParameter(ShaderParam.ChaosGlow)})");
        // a chaos layer on the mesh without a twin, mid-fade: the made twin joins the fade, in a warmed form
        int cold = ModelBuilder.ColdInstanceForms;
        var onBare = ChaosLayers.Add(b, 5, default);
        var ct = b.GetNodeOrNull<MeshInstance3D>("fbare" + ChaosGlowSource.TwinSuffix);
        var ctOwn = ct != null ? NodeFade.GlowBase(ct) : null;
        Check(ct != null && ct.Visible && ct.HasMeta(NodeFade.Glow) && NodeFade.TwinOf(b) == ct && ct.MaterialOverride is ShaderMaterial cm
            && cm != ctOwn && ModelBuilder.HasInstanceParams(cm.Shader) && Param(ct) == 0.5f,
            $"glow followers: the chaos layer's made twin does not fade with its mesh (node_alpha {(ct != null ? Param(ct) : -1)})");
        Check(ModelBuilder.ColdInstanceForms == cold, "glow followers: the made chaos twin's fade form was not warmed with the load");
        NodeFade.Set(root, 0.6f, false);
        Check(ct != null && Param(ct) == 0.6f && Param(g) == 0.6f, "glow followers: a twin did not take the fade's next factor");
        NodeFade.Set(root, 1f, true);
        Check(g.MaterialOverride == seq && seq.GetShaderParameter(ShaderParam.ChaosGlow).AsBool() && Param(g) == 1f && !NodeFade.Active(l),
            "glow followers: the restore did not put the SEQ_UV copy back with its chaos switch");
        Check(ct != null && ct.MaterialOverride == ctOwn && ctOwn != null && !NodeFade.Active(b), "glow followers: the restore did not put the made twin's chaos glow back");
        ChaosLayers.Remove(onLit);
        ChaosLayers.Remove(onBare);
        Check(!seq.GetShaderParameter(ShaderParam.ChaosGlow).AsBool() && g.MaterialOverride == seq, "glow followers: the chaos layer's end missed the twin's base");
        NodeFade.SetGlowBase(g, own);
        Check(g.MaterialOverride == own, "glow followers: SetGlowBase outside a fade is not the override");

        // hidden at the start, shown, hidden again before the restore
        Check(Casting(l), "glow followers: the glow-mapped mesh casts nothing before the fade");
        l.Visible = false;
        NodeFade.Set(root, 0.5f, false);
        Check(NodeFade.Active(l) && NodeFade.AlphaOf(l) == null && NodeFade.GlowFadeCopy(g) == null && l.CastShadow == GeometryInstance3D.ShadowCastingSetting.Off,
            "glow followers: a mesh hidden at the fade's start is not held by it (its cast) or its twin faded without it");
        l.Visible = true;
        NodeFade.Set(root, 0.6f, false);
        Check(NodeFade.AlphaOf(l) == 0.6f && NodeFade.GlowFadeCopy(g) != null && Param(g) == 0.6f, "glow followers: a mesh shown mid-fade did not join it with its twin");
        l.Visible = false;
        NodeFade.Set(root, 1f, false);
        l.Visible = true;
        Check(!NodeFade.Active(l) && l.MaterialOverride == null && g.MaterialOverride == own && Casting(l),
            $"glow followers: a mesh hidden again before the restore kept the fade (active {NodeFade.Active(l)}, override {l.MaterialOverride != null}, casting {Casting(l)})");
        NodeFade.Set(root, 0.5f, false);
        Check(!Casting(l) && l.MaterialOverride != null, "glow followers: the next fade did not take the cast or swap of a mesh hidden at the last restore");
        NodeFade.Set(root, 1f, true);
        RemoveChild(root);
        root.Free();
    }

    /// <summary>
    /// A fade on a dyed opaque mesh: the client's SetNodeAlpha only scales the material alpha, so the fade's blended copy
    /// draws what the mesh drew before it (the dye's copy, its decal), not the mesh's own undyed material, and a hit boost
    /// running on that copy is not frozen into it. The restore leaves the dyed material on. A dye, a makeup decal or a face
    /// frame set during the fade shows on the copy, and leaves no blended-form material on the surface after the restore.
    /// </summary>
    void FadeDye(ModelBuilder mb)
    {
        var md = new ModelData { RootLocal = Xform.Identity };
        md.Meshes.AddRange(new[] { Quad("dyed"), Quad("plain"), Quad("face") });
        var pc = mb.Build(md, "dye_pc");
        AddChild(pc);
        var skel = pc.GetNode("Model/" + ModelBuilder.SkeletonName);
        var d = skel.GetNode<MeshInstance3D>("dyed");
        var p = skel.GetNode<MeshInstance3D>("plain");
        var face = skel.GetNode<MeshInstance3D>("face");
        var own = (ShaderMaterial)d.Mesh.SurfaceGetMaterial(0);
        Check(d.HasMeta(NodeFade.Swap) && p.HasMeta(NodeFade.Swap) && face.HasMeta(NodeFade.Swap), "the dye meshes are not opaque swap meshes");
        var red = new Rgba(0x20, 0x10, 0xC0, 0xFF);
        var blue = new Rgba(0xC0, 0x20, 0x10, 0xFF);
        static Vector3 V(Rgba c) => new(c.R / 255f, c.G / 255f, c.B / 255f);
        static Vector3 C0(Material m) => m is ShaderMaterial s ? s.GetShaderParameter(ShaderParam.Color0).AsVector3() : Vector3.Zero;
        var dyed = EquipApplier.SetColors(d, false, red, null, null);
        Check(dyed != null && d.GetSurfaceOverrideMaterial(0) == dyed, "the dye made no surface override");
        using var img = Image.CreateEmpty(1, 1, false, Image.Format.Rgba8);
        var decal = ImageTexture.CreateFromImage(img);
        dyed.SetShaderParameter(ShaderParam.HasDecal, true);
        using (var v = Variant.From(decal)) dyed.SetShaderParameter(ShaderParam.DecalTex, v);
        float ownBoost = own.GetShaderParameter(ShaderParam.ColorBoost).AsSingle();
        dyed.SetShaderParameter(ShaderParam.ColorBoost, ownBoost + 3f);   // a hit flash's scale at the fade's start
        // the own face material told from a frame: a frame with no texture entry sets has_tex false
        ((ShaderMaterial)face.Mesh.SurfaceGetMaterial(0)).SetShaderParameter(ShaderParam.HasTex, true);

        NodeFade.Set(pc, 0.5f, false);
        var fd = d.MaterialOverride as ShaderMaterial;
        Check(fd != null && fd != dyed && fd.Shader == d.GetMeta(NodeFade.Meta).As<Shader>(), "the fade put no blended copy on the dyed mesh");
        Check(fd != null && C0(fd) == V(red), $"the fade's copy lost the dye: color0 {C0(fd)}, want {V(red)}");
        Check(fd != null && fd.GetShaderParameter(ShaderParam.HasDecal).AsBool() && fd.GetShaderParameter(ShaderParam.DecalTex).As<Texture2D>() == decal,
            "the fade's copy lost the decal");
        Check(fd != null && fd.GetShaderParameter(ShaderParam.ColorBoost).AsSingle() == ownBoost,
            $"the fade's copy froze the boost running at its start ({fd?.GetShaderParameter(ShaderParam.ColorBoost).AsSingle()}, want {ownBoost})");

        // a dye during the fade: on the dyed mesh's override and the copy; on an undyed mesh a new override of the mesh's own
        // material (not the blended copy), shown by the copy
        EquipApplier.SetColors(d, false, blue, null, null);
        Check(d.GetSurfaceOverrideMaterial(0) == dyed && C0(dyed) == V(blue) && C0(d.MaterialOverride) == V(blue),
            $"a dye during the fade: override {C0(dyed)}, copy {C0(d.MaterialOverride)}, want {V(blue)}");
        var pd = EquipApplier.SetColors(p, false, blue, null, null);
        Check(pd != null && pd.Shader == own.Shader, $"a dye during the fade copied the blended copy ({pd?.Shader?.ResourcePath}): the surface keeps that form after the restore");
        Check(C0(p.MaterialOverride) == V(blue), $"a dye during the fade on an undyed mesh does not show: copy {C0(p.MaterialOverride)}");
        // a face frame during the fade: its layer is a copy of the face's material, shown by the fade's copy
        var ft = new Look.FaceTexture(pc, mb);
        Check(ft.Show("face", "", ""), "the face layer found no face mesh");
        var layer = face.GetSurfaceOverrideMaterial(0) as ShaderMaterial;
        Check(layer != null && layer.Shader == ((ShaderMaterial)face.Mesh.SurfaceGetMaterial(0)).Shader,
            "a face frame during the fade copied the blended copy: the surface keeps that form after the restore");
        Check(face.MaterialOverride is ShaderMaterial ff && !ff.GetShaderParameter(ShaderParam.HasTex).AsBool(), "a face frame during the fade does not show");
        ft.Stop();
        Check(face.MaterialOverride is ShaderMaterial ff2 && ff2.GetShaderParameter(ShaderParam.HasTex).AsBool(), "the face frame's stop during the fade still shows the frame");
        ft.Show("face", "", "");

        // the fade's start allocates one copy per swapped mesh (as before): printed for the report
        NodeFade.Set(pc, 1f, false);
        NodeFade.Set(pc, 0.5f, false);
        NodeFade.Set(pc, 1f, false);
        long before = System.GC.GetAllocatedBytesForCurrentThread();
        NodeFade.Set(pc, 0.5f, false);
        long start = System.GC.GetAllocatedBytesForCurrentThread() - before;
        before = System.GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 10; i++) NodeFade.Set(pc, 0.4f - i * 0.01f, false);
        long frames = System.GC.GetAllocatedBytesForCurrentThread() - before;
        GD.Print($"node fade: fade start on 3 swapped meshes allocated {start} B; 10 fade frames {frames} B");
        Check(frames == 0, $"10 fade frames on dyed meshes allocated {frames} B");
        NodeFade.Set(pc, 1f, false);
        Check(d.MaterialOverride == null && d.GetSurfaceOverrideMaterial(0) == dyed && C0(dyed) == V(blue), "the restore did not leave the dyed override on");
        Check(p.GetSurfaceOverrideMaterial(0) is ShaderMaterial po && po.Shader == own.Shader && C0(po) == V(blue), "the restore left the undyed mesh's dye in the blended form or lost it");
        Check(face.GetSurfaceOverrideMaterial(0) is ShaderMaterial fo && fo.Shader == ((ShaderMaterial)face.Mesh.SurfaceGetMaterial(0)).Shader,
            "the restore left the face frame in the blended form");
        ft.Stop();
        pc.Free();
    }

    /// <summary>
    /// A texture override (the freeze's ice, a bleed) and a fade on the same opaque mesh: the client's texture layer sits on
    /// the texturing property and SetNodeAlpha only scales the material alpha, so the layer shows through the fade and stays
    /// for as long as it runs, whichever starts first. An override started during the fade goes on the surface (not over the
    /// fade's copy) and is still on after the fade ends; one that stops during the fade leaves the copy at once.
    /// </summary>
    void FadeOverride(ModelBuilder mb)
    {
        var md = new ModelData { RootLocal = Xform.Identity };
        md.Meshes.Add(Quad("iced"));
        var pc = mb.Build(md, "ice_pc");
        AddChild(pc);
        var m = pc.GetNode("Model/" + ModelBuilder.SkeletonName).GetNode<MeshInstance3D>("iced");
        using var img = Image.CreateEmpty(1, 1, false, Image.Format.Rgba8);
        var ice = ImageTexture.CreateFromImage(img);
        static bool Iced(Material mat, Texture2D t) => mat is ShaderMaterial s && s.GetShaderParameter(ShaderParam.HasTex).AsBool()
            && s.GetShaderParameter(ShaderParam.BaseTex).As<Texture2D>() == t;
        TextureOverrideEffect On()
        {
            var fx = TextureOverrideEffect.Make(new EffectPart { TypeId = EffectSkipTable.TypeTextureOverride, Loop = true }, pc, mb);
            typeof(TextureOverrideEffect).GetField("texture", Private)!.SetValue(fx, ice);
            pc.AddChild(fx);
            return fx;
        }
        void Off(TextureOverrideEffect fx) { pc.RemoveChild(fx); fx.Free(); }

        // A: the fade first, the override during it
        NodeFade.Set(pc, 0.5f, false);
        var copy = m.MaterialOverride as ShaderMaterial;
        var fx = On();
        Check(m.MaterialOverride == copy && copy != null, "an override during the fade replaced the fade's copy");
        Check(Iced(m.GetSurfaceOverrideMaterial(0), ice), "an override during the fade is not on the surface");
        Check(Iced(m.MaterialOverride, ice), "an override during the fade does not show on the fade's copy");
        Check(TextureOverrideEffect.Covers(m, null), "an override during the fade does not cover the face layer's surface");
        NodeFade.Set(pc, 1f, false);
        Check(Iced(m.GetActiveMaterial(0), ice), "an override started during the fade is lost when the fade ends while it runs");
        Off(fx);
        Check(!Iced(m.GetActiveMaterial(0), ice), "the override's end left its texture on");

        // B: the override first, then the fade, the override ending during the fade
        fx = On();
        NodeFade.Set(pc, 0.5f, false);
        copy = m.MaterialOverride as ShaderMaterial;
        Check(Iced(copy, ice), "a fade over a running override does not show it");
        float boost = copy?.GetShaderParameter(ShaderParam.ColorBoost).AsSingle() ?? 0f;
        copy?.SetShaderParameter(ShaderParam.ColorBoost, boost + 2f);   // a hit flash writing the copy
        Off(fx);
        Check(m.MaterialOverride == copy, "the override's end during the fade replaced the fade's copy (a hit flash holding it writes nothing drawn)");
        Check(copy != null && !Iced(copy, ice), "the override's end during the fade still shows its texture until the fade ends");
        Check(copy != null && copy.GetShaderParameter(ShaderParam.ColorBoost).AsSingle() == boost + 2f, "the override's end during the fade dropped the copy's running boost");
        Check(copy != null && copy.Shader == m.GetMeta(NodeFade.Meta).As<Shader>(), "the copy left the blended form");
        NodeFade.Set(pc, 1f, false);
        Check(m.MaterialOverride == null && !Iced(m.GetActiveMaterial(0), ice), "the surface is not plain after the fade");

        // C: a colour-cycling item under an override during a fade: its step dyes what the override puts back, not the copy
        EquipApplier.SetColors(m, false, new Rgba(10, 20, 30, 0xFF), null, null);
        var cycled = new Vector3(0.9f, 0.1f, 0.2f);
        var slots = new[] { new Ms2.Ui.Items.ItemColorCycle.Slot(default, default, default, 0), new Ms2.Ui.Items.ItemColorCycle.Slot(default, default, default, 0) };
        var rig = new EquipApplier.DyeCycleRig(new[] { new EquipApplier.DyeCycleRig.Entry(EquipSlot.CL, new Ms2.Ui.Items.ItemColorCycle(slots, 0),
            new[] { new EquipApplier.DyeCycleRig.VecColors(cycled, cycled, cycled), new EquipApplier.DyeCycleRig.VecColors(cycled, cycled, cycled) },
            new[] { m }) });
        fx = On();
        NodeFade.Set(pc, 0.5f, false);
        copy = m.MaterialOverride as ShaderMaterial;
        Check(rig.Tick(10) == 1, "the colour cycle did not step");
        static Vector3 Dye(Material mat) => mat is ShaderMaterial s ? s.GetShaderParameter(ShaderParam.Color0).AsVector3() : Vector3.Zero;
        Check(Iced(copy, ice) && Dye(copy) == Dye(m.GetSurfaceOverrideMaterial(0)) && Dye(copy) != cycled,
            $"a colour cycle step during a fade under an override dyed the fade's copy ({Dye(copy)}) over the override ({Dye(m.GetSurfaceOverrideMaterial(0))})");
        Off(fx);
        Check(m.MaterialOverride == copy && copy != null && !Iced(copy, ice) && Dye(copy) == cycled,
            $"the override's end during the fade does not show the cycled dye on the copy ({Dye(copy)})");
        NodeFade.Set(pc, 1f, false);
        Check(Dye(m.GetActiveMaterial(0)) == cycled, "the cycled dye is lost when the fade ends");

        // the copy's update on a change during the fade: no new material, printed for the report
        NodeFade.Set(pc, 0.5f, false);
        EquipApplier.SetColors(m, false, new Rgba(1, 2, 3, 0xFF), null, null);
        fx = On();
        NodeFade.Resync(m);
        long before = System.GC.GetAllocatedBytesForCurrentThread();
        NodeFade.Resync(m);
        long resync = System.GC.GetAllocatedBytesForCurrentThread() - before;
        GD.Print($"node fade: the fade copy's update (a texture on the surface) allocated {resync} B");
        Off(fx);
        NodeFade.Set(pc, 1f, false);
        pc.Free();
    }

    public override void _Ready()
    {
        var mb = new ModelBuilder(null, null);
        var opaque = Quad("opaque");
        var blend = Quad("blend"); blend.AlphaFlags = 0xED; blend.MaterialAlpha = 0.5f;
        var anim = Quad("anim"); anim.AlphaFlags = 0xED; anim.HasAlphaController = true;   // as the nif reader marks a material whose controller gives AlphaAnim
        anim.AlphaAnim = new AlphaAnim { Start = 0, Stop = 1, KeyType = 1, Times = new[] { 0f, 1f }, Values = new[] { 0.5f, 0.5f } };
        var hidden = Quad("hidden");
        var psys = Quad("psys"); psys.Flags = 0x400;
        var bare = Quad("bare"); bare.Ambient = bare.Diffuse = bare.Emissive = null;
        var under = Quad("under");
        var md = new ModelData { RootLocal = Xform.Identity };
        md.Meshes.AddRange(new[] { opaque, blend, anim, hidden, psys, bare, under });
        var root = mb.Build(md, "pc");
        AddChild(root);
        var skel = root.GetNode("Model/" + ModelBuilder.SkeletonName);
        var o = skel.GetNode<MeshInstance3D>("opaque");
        var b = skel.GetNode<MeshInstance3D>("blend");
        var a = skel.GetNode<MeshInstance3D>("anim");
        var h = skel.GetNode<MeshInstance3D>("hidden");
        var bm = skel.GetNode<MeshInstance3D>("bare");
        var u = skel.GetNode<MeshInstance3D>("under");
        var group = new Node3D { Name = "group", Visible = false };
        skel.AddChild(group);
        u.Reparent(group);
        var oMat = (ShaderMaterial)o.Mesh.SurfaceGetMaterial(0);
        var oCast = o.CastShadow;
        // the load warms the instance forms of the built meshes' forms (ModelBuilder.WarmInstanceForms): no fade, chaos layer
        // or portrait copy below gives an instance form its first material, a shader compile in that frame
        Check(ModelBuilder.WarmInstanceForms() > 0, "the build marked no instance form to warm");
        Check(ModelBuilder.WarmInstanceForms() == 0, "a second warm made materials again");
        int cold = ModelBuilder.ColdInstanceForms;

        Check(o.HasMeta(NodeFade.Meta) && o.GetMeta(NodeFade.Meta).As<Shader>() is { } os && os.Code.Contains("#define BLEND") && os.Code.Contains("blend_mix"),
            "the opaque mesh has no blend_mix form (no alpha property: SRCALPHA / INVSRCALPHA)");
        var bMat = (ShaderMaterial)b.Mesh.SurfaceGetMaterial(0);
        Check(b.HasMeta(NodeFade.Meta) && b.GetMeta(NodeFade.Meta).As<Shader>() == ModelBuilder.InstanceForm(bMat.Shader) && !b.HasMeta(NodeFade.Swap),
            "the blended mesh's form is not its own shader's instance form, or it is swapped");
        // an instance uniform takes a block of Godot's shader-parameter buffer for every instance whose materials declare it:
        // a mesh that sets none draws in the form that declares none; the one a sequence's alpha can drive in the other
        Check(!ModelBuilder.HasInstanceParams(oMat.Shader) && !ModelBuilder.HasInstanceParams(bMat.Shader), "an unfaded mesh's material declares instance uniforms");
        Check(ModelBuilder.HasInstanceParams(((ShaderMaterial)a.Mesh.SurfaceGetMaterial(0)).Shader), "the alpha-controller mesh's material has no seq_alpha");
        Check(o.GetMeta(NodeFade.Meta).As<Shader>() is { } of && ModelBuilder.HasInstanceParams(of), "the opaque mesh's fade form declares no node_alpha");
        Check(!a.HasMeta(NodeFade.Meta), "the alpha-controller mesh is marked (SetNodeAlpha skips its material)");
        Check(!skel.GetNode("psys").HasMeta(NodeFade.Meta), "the 0x400 mesh is marked (SetNodeAlpha skips it)");
        Check(bm.HasMeta(NodeFade.Inherit) && !o.HasMeta(NodeFade.Inherit), "the material-less mesh is not told from one with a material");

        // a restore of meshes no fade reached (the end of a fade on a model shown at 1) sets no instance value: an
        // undeclared name would take a block of the instance uniform buffer for good (InstanceUniformCensus)
        NodeFade.Set(root, 1f, true);
        Check(Unset(o) && Unset(b) && Unset(h) && Unset(u) && Unset(bm), "a restore of never-faded meshes set node_alpha on them");

        h.Visible = false;
        int calls = ModelBuilder.UseInstanceParamsCalls;
        NodeFade.Set(root, 0.5f, false);
        int fadeCalls = ModelBuilder.UseInstanceParamsCalls - calls;
        Check(fadeCalls > 0, "the fade's start put no blended mesh in the instance form");
        Check(o.MaterialOverride is ShaderMaterial ov && ov.Shader == o.GetMeta(NodeFade.Meta).As<Shader>() && ov != oMat, "the opaque mesh is not drawn in its blended form at 0.5");
        Check(Param(o) == 0.5f && Param(b) == 0.5f, $"node_alpha {Param(o)} / {Param(b)}, want 0.5");
        Check(b.MaterialOverride == null, "the blended mesh got an override");
        Check(b.GetSurfaceOverrideMaterial(0) is ShaderMaterial bs && bs != bMat && bs.Shader == ModelBuilder.InstanceForm(bMat.Shader),
            "the faded blended mesh does not draw a copy of its material in the instance form");
        Check(o.CastShadow == GeometryInstance3D.ShadowCastingSetting.Off && o.GetChildCount() == 0, $"the faded opaque mesh casts ({o.CastShadow}) or got {o.GetChildCount()} child(ren)");
        Check(Param(h) == 1f && h.MaterialOverride == null, "the hidden mesh was faded without force");
        Check(Param(u) == 0.5f, $"the shown mesh under a hidden node has node_alpha {Param(u)}, want 0.5 (its children are walked)");
        Check(Param(bm) == 0f, $"the material-less mesh has node_alpha {Param(bm)}, want 0 (the root's -1 times 0.5)");
        NodeFade.Set(root, 0.9f, false);
        Check(Param(o) == 0.9f && o.GetChildCount() == 0 && o.CastShadow == GeometryInstance3D.ShadowCastingSetting.Off, "a second factor added a node or gave the cast back");
        Check(ModelBuilder.UseInstanceParamsCalls - calls == fadeCalls, $"the fade's next frame made {ModelBuilder.UseInstanceParamsCalls - calls - fadeCalls} more UseInstanceParams calls, want 0 (once when a fade starts)");

        NodeFade.Set(root, 0.5f, true);
        Check(Param(h) == 0.5f && h.MaterialOverride != null, "the forced factor skipped the hidden mesh");
        NodeFade.Set(root, 1f, true);
        Check(o.MaterialOverride == null && h.MaterialOverride == null && Param(o) == 1f && Param(b) == 1f && Param(h) == 1f && Param(bm) == 1f && Param(u) == 1f,
            "1 forced did not restore every mesh");
        Check(o.CastShadow == oCast && o.GetChildCount() == 0, $"the restore gave the opaque mesh {o.CastShadow}, not its cast {oCast}");
        // an instance value set while the swapped form's override is on (a chaos layer going on mid-fade, ChaosLayers.Apply)
        // is still declared by the material that draws once the restore drops the override
        NodeFade.Set(root, 0.5f, true);
        ModelBuilder.UseInstanceParams(h);
        NodeFade.Set(root, 1f, true);
        Check(h.MaterialOverride == null && h.GetActiveMaterial(0) is ShaderMaterial hm && ModelBuilder.HasInstanceParams(hm.Shader),
            "a mesh put in the instance form during a swap fade draws the form without instance uniforms after the restore");
        // a new fade after the restore starts once more
        calls = ModelBuilder.UseInstanceParamsCalls;
        NodeFade.Set(root, 0.5f, false);
        NodeFade.Set(root, 0.6f, false);
        Check(ModelBuilder.UseInstanceParamsCalls - calls == fadeCalls, $"a fade after the restore made {ModelBuilder.UseInstanceParamsCalls - calls} UseInstanceParams calls, want {fadeCalls}");
        NodeFade.Set(root, 1f, true);
        Check(ModelBuilder.ColdInstanceForms == cold, $"{ModelBuilder.ColdInstanceForms - cold} instance form(s) got their first material (a compile) at a fade or chaos use, not with the load");
        PortraitCopy(mb);
        FaceLayer(mb);
        FadeCasts(mb);
        FadeSkippedAndGlow(mb);
        FadeGlowFollowers(mb);
        FadeDye(mb);
        FadeOverride(mb);

        // the own player's blink: the first frame is 0.9 (not dimmed), the end restores
        var ls = new LiveSession();
        AddChild(ls);
        ((System.Threading.CancellationTokenSource)typeof(LiveSession).GetField("exitCts", Private).GetValue(ls)).Cancel();
        var player = new Player();
        RemoveChild(root);
        player.AddChild(root);
        typeof(LiveSession).GetField("player", Private).SetValue(ls, player);
        var tick = typeof(LiveSession).GetMethod("TickCombatEffects", Private);
        uint now = (uint)Time.GetTicksMsec();
        ls.Invincible.Start(10000, InvincibleBlink.PortalTimer, now);
        tick.Invoke(ls, null);
        Check(Param(o) == 0.9f && o.MaterialOverride != null, $"the blink frame left node_alpha {Param(o)}, want 0.9");
        Check(Param(h) == 1f, "the hidden mesh took the blink");
        h.Visible = true;
        tick.Invoke(ls, null);
        Check(Param(h) == 0.9f, $"the mesh shown mid-blink has node_alpha {Param(h)} on the next frame, want 0.9");
        // the walk runs every frame of the blink: 0 B
        var frame = tick.CreateDelegate<System.Action>(ls);
        frame();
        long before = System.GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 10; i++) frame();
        long bytes = System.GC.GetAllocatedBytesForCurrentThread() - before;
        Check(bytes == 0, $"10 blink frames allocated {bytes} B");
        before = System.GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 10; i++) NodeFade.Set(player, 0.9f, false);
        bytes = System.GC.GetAllocatedBytesForCurrentThread() - before;
        Check(bytes == 0, $"10 walks allocated {bytes} B");
        ls.Invincible.Start(1, InvincibleBlink.PortalTimer, (uint)Time.GetTicksMsec());
        OS.DelayMsec(5);
        tick.Invoke(ls, null);
        Check(!ls.Invincible.Active && Param(o) == 1f && o.MaterialOverride == null, $"the blink's end left node_alpha {Param(o)}");
        // the game going ends a running invincible: the link lost (StopCombatEffects, as _Process calls it) and GameToLogin
        int lastOld = -1, lastNew = -1, lastEnd = -1;
        bool? lastOn = null;
        ls.InvincibleBuffChanged += (a, b, c) => { lastOld = a; lastNew = b; lastEnd = c; };
        ls.InvincibleChanged += on => lastOn = on;
        ls.Invincible.Start(10000, InvincibleBlink.PortalTimer, (uint)Time.GetTicksMsec());
        tick.Invoke(ls, null);
        typeof(LiveSession).GetMethod("StopCombatEffects", Private).Invoke(ls, null);   // _Process's game.IsClosed branch
        Check(!ls.Invincible.Active && lastOld == InvincibleBlink.PortalTimer && lastNew == 0 && lastEnd == 0 && lastOn == false && ls.InvincibleBuffEnd == 0,
            $"the link lost left the invincible (active {ls.Invincible.Active}, icon {lastOld}->{lastNew}, effect {lastOn})");
        Check(Param(o) == 1f && o.MaterialOverride == null, $"the link lost left node_alpha {Param(o)}");
        lastOld = lastNew = lastEnd = -1; lastOn = null;
        ls.Invincible.Start(10000, InvincibleBlink.PortalTimer, (uint)Time.GetTicksMsec());
        tick.Invoke(ls, null);
        typeof(LiveSession).GetMethod("OnGameToLogin", Private).Invoke(ls, [new Ms2.Net.Packets.GameToLogin(0, [127, 0, 0, 1], 1, 0, 0)]);
        Check(!ls.Invincible.Active && lastOld == InvincibleBlink.PortalTimer && lastNew == 0 && lastEnd == 0 && lastOn == false,
            $"GameToLogin left the invincible (active {ls.Invincible.Active}, icon {lastOld}->{lastNew}, effect {lastOn})");
        Check(Param(o) == 1f && o.MaterialOverride == null, $"GameToLogin left node_alpha {Param(o)}");
        // a field change (RequestFieldEnter in game, GameToGame) drops the own PC: the invincible and its effect end, the
        // icon is left to its own end tick (~PC does not remove it), the old PC's alpha comes back
        typeof(LiveSession).GetField("player", Private).SetValue(ls, player);
        lastOld = lastNew = lastEnd = -1; lastOn = null;
        ls.Invincible.Start(10000, InvincibleBlink.PortalTimer, (uint)Time.GetTicksMsec());
        typeof(LiveSession).GetMethod("StartInvincible", Private).Invoke(ls, [InvincibleBlink.PortalTimer]);
        int buffEnd = ls.InvincibleBuffEnd;
        lastOld = lastNew = lastEnd = -1; lastOn = null;
        tick.Invoke(ls, null);
        var drop = typeof(LiveSession).GetMethod("DropOwnPc", Private);
        Check(drop != null, "no DropOwnPc (the field change's SetMyPC(0))");
        ls.OwnPassengers[5] = 1;
        drop?.Invoke(ls, new object[] { false });
        Check(ls.OwnPassengers.Count == 0, $"the field change kept {ls.OwnPassengers.Count} own passenger(s) (~MyPC drops m_mapB28)");
        Check(!ls.Invincible.Active && ls.Invincible.TimerId == 0 && lastOn == false,
            $"the field change left the invincible (active {ls.Invincible.Active}, timer {ls.Invincible.TimerId}, effect {lastOn})");
        Check(lastOld == -1 && lastNew == -1 && ls.InvincibleBuffEnd == buffEnd, $"the field change touched the icon ({lastOld}->{lastNew}, end {ls.InvincibleBuffEnd})");
        Check(Param(o) == 1f && o.MaterialOverride == null, $"the field change left node_alpha {Param(o)}");
        Check(typeof(LiveSession).GetField("player", Private).GetValue(ls) == null && !player.Live, "the field change kept the own player");
        // the quit: the blink's end still reaches the player
        typeof(LiveSession).GetField("player", Private).SetValue(ls, player);
        ls.Invincible.Start(10000, InvincibleBlink.PortalTimer, (uint)Time.GetTicksMsec());
        tick.Invoke(ls, null);
        ls.SendRequestQuitAndDisconnect();
        Check(!ls.Invincible.Active && Param(o) == 1f && o.MaterialOverride == null, $"the quit left node_alpha {Param(o)}");
        typeof(LiveSession).GetField("player", Private).SetValue(ls, null);
        player.Free();

        foreach (var f in fails) GD.PrintErr("FAIL " + f);
        GD.Print(fails.Count == 0 ? "node fade: ok" : $"node fade: {fails.Count} FAILED");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Linq;
using Godot;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/trigger_fade.tscn) of a trigger mesh's timed fade on Dancing Sands (02000347), meshes
/// 6001-6010. TriggerObjectMesh::vfunc_2 (triggeractioncli.cpp:650-651) calls WorldService::FadeEntity with the event's
/// Fade times 0.1 seconds: a hide fades the mesh from its alpha to 0 (CEntityHider) and leaves it hidden, a show from 0
/// to 1 (CEntityShower), and a fade the other way starts from the running one's alpha (FUN_141bd8860 / FUN_141bd8ae0,
/// worldservice_1.cpp:8299-8388; TLinearInterpolator, alphaanimation.h:108-118). The fade node is ticked by hand with
/// fixed steps. The field's FieldTriggers hid and showed at once. Needs MS2_DATA and MS2_NIFXML (or local.cfg). Quits
/// with 0 when it holds, else 1.
/// </summary>
public partial class TriggerFadeCheck : Node
{
    const int FieldId = 2000347;
    const int FirstId = 6001, LastId = 6010;
    const uint Mask = 5;            // a light-off mask no field light uses
    const int Fade = 10;            // tenths: one second

    FieldTriggers triggers;
    Node fader;
    Node3D world;
    readonly List<int> ids = new();
    readonly List<string> fails = new();
    int frame;
    int lightOffDraws;   // the faded meshes' draws some light does not reach (FieldBuilder.FadeDraw.LightOff)

    public override void _Ready()
    {
        try { Build(); }
        catch (Exception e) { fails.Add(e.ToString()); }
    }

    void Build()
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        var fd = FieldData.FindById(packs, FieldId) ?? throw new InvalidOperationException($"no field {FieldId}");
        var map = FieldMap.Load(packs, new FlatLibrary(packs), fd.XBlock);
        var fb = new FieldBuilder(packs, AssetIndex.For(packs), builder);
        foreach (var _ in fb.BuildSteps(map)) { }
        world = fb.World;
        AddChild(world);
        // the field's construction (Field.LoadField), by reflection so the check also builds against the older FieldTriggers
        var ctor = typeof(FieldTriggers).GetConstructors().OrderByDescending(c => c.GetParameters().Length).First();
        var args = new object[ctor.GetParameters().Length];
        args[0] = map.Entities;
        args[1] = fb.TriggerMeshDraws;
        if (args.Length > 2) args[2] = typeof(FieldBuilder).GetField("TriggerColliders")?.GetValue(fb);
        if (args.Length > 3) args[3] = typeof(FieldBuilder).GetField("TriggerFadeDraws")?.GetValue(fb);
        triggers = (FieldTriggers)ctor.Invoke(args);
        // not in the tree: the steps below tick it
        fader = typeof(FieldTriggers).GetField("Fader")?.GetValue(triggers) as Node;

        foreach (var e in map.Entities)
        {
            if (TriggerObjects.KindOf(e.HasMixin) != TriggerObjectKind.Mesh) continue;
            int id = (int)e.Number("TriggerObjectID");
            if (id >= FirstId && id <= LastId && triggers.MeshShown(id) == true && !ids.Contains(id)) ids.Add(id);
        }
        if (ids.Count == 0) fails.Add($"no drawn trigger mesh {FirstId}-{LastId} on {fd.XBlock}");
        foreach (var (e, draws) in fb.TriggerFadeDraws)
            if (ids.Contains((int)e.Number("TriggerObjectID"))) lightOffDraws += draws.Count(d => d.LightOff != 0);
        // no mesh of 6001-6010 has a masked draw on this field: give the first one a mask (the one the copy must take over)
        if (lightOffDraws == 0 && ids.Count > 0)
            foreach (var (e, draws) in fb.TriggerFadeDraws)
                if ((int)e.Number("TriggerObjectID") == ids[0] && draws.Count > 0) { draws[0].LightOff = Mask; lightOffDraws = 1; break; }
        if (lightOffDraws == 0) fails.Add("no faded trigger draw to carry a light-off mask");
        Plumbing(map, new FieldBuilder(packs, AssetIndex.For(packs), builder));
    }

    /// <summary>
    /// What FieldBuilder.AddFadeDraw records for an entity's own fade draws (trigger mesh, vibrate, breakable, liftable): the
    /// light mask its draw takes, which the fading copy takes over (TriggerFade.Begin). One entity of each kind the field has
    /// gets a draw added with a mask no field light uses; its recorded draw must carry the mask.
    /// </summary>
    void Plumbing(FieldMap map, FieldBuilder fb)
    {
        var add = typeof(FieldBuilder).GetMethod("AddFadeDraw", BindingFlags.Instance | BindingFlags.NonPublic);
        var addHaze = typeof(FieldBuilder).GetMethod("AddHazeDraw", BindingFlags.Instance | BindingFlags.NonPublic);
        var kinds = new (string Name, Func<FieldEntity, bool> Is, Dictionary<FieldEntity, List<FieldBuilder.FadeDraw>> Draws)[]
        {
            ("trigger mesh", FieldBuilder.IsTriggerMesh, fb.TriggerFadeDraws),
            ("vibrate", FieldBuilder.IsVibrate, fb.VibrateFadeDraws),
            ("breakable", FieldBuilder.IsBreakable, fb.BreakableFadeDraws),
            ("liftable", FieldBuilder.IsLiftable, fb.LiftableFadeDraws),
        };
        var tried = new List<string>();
        foreach (var (name, is_, draws) in kinds)
        {
            var e = map.Entities.FirstOrDefault(x => is_(x));
            if (e == null) continue;
            var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, InstanceCount = 1 };
            var xf = Transform3D.Identity;
            add.Invoke(fb, new object[] { e, mm, 0, xf, null, null, false, Mask });
            var got = draws.TryGetValue(e, out var l) ? l.LastOrDefault(d => d.Mm == mm) : null;
            if (got == null) fails.Add($"{name}: AddFadeDraw recorded no fade draw");
            else if (got.LightOff != Mask) fails.Add($"{name}: the recorded fade draw has light-off {got.LightOff}, want {Mask}");
            // and a heat haze of the entity, which its fade draws on the shimmer's layer
            mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, InstanceCount = 1 };
            addHaze.Invoke(fb, new object[] { e, mm, 0, xf, null, null });
            if (l?.LastOrDefault(d => d.Mm == mm) is not { Haze: true }) fails.Add($"{name}: AddHazeDraw recorded no haze to fade");
            tried.Add(name);
        }
        if (!tried.Contains("trigger mesh")) fails.Add("no trigger mesh entity on the field to check AddFadeDraw with");
        GD.Print($"trigger fade check: AddFadeDraw carries the light-off mask for: {string.Join(", ", tried)}");
    }

    static byte[] Packet(int id, bool show, int fade)
    {
        // TriggerObjects.Read: type 3 (a change, one event), then the mesh object's id, show, flag, fade, model name
        // (empty), skin scale
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write(TriggerObjects.Update);
        w.Write(id);
        w.Write(show);
        w.Write((byte)0);
        w.Write(fade);
        w.Write((short)0);
        w.Write(1f);
        return ms.ToArray();
    }

    void Send(bool show, int fade)
    {
        foreach (int id in ids) triggers.Apply(new Maple2.PacketLib.Tools.ByteReader(Packet(id, show, fade)));
    }

    void Step(float seconds)
    {
        if (fader == null) return;
        ((Node)fader).Call(Node.MethodName._Process, (double)seconds);
    }

    /// <summary>The fading copies' alphas (the live ones).</summary>
    List<float> Alphas()
    {
        var list = new List<float>();
        void Walk(Node n)
        {
            for (int i = 0; i < n.GetChildCount(); i++)
            {
                var c = n.GetChild(i);
                if (c is MultiMeshInstance3D mi && mi.Name.ToString().StartsWith("trigger_fade") && !mi.IsQueuedForDeletion()
                    && mi.MaterialOverride is ShaderMaterial sm)
                    list.Add((float)sm.GetShaderParameter(ShaderParam.FadeAlpha));
                Walk(c);
            }
        }
        Walk(world);
        return list;
    }

    int LightMasked()
    {
        int n = 0;
        void Walk(Node c)
        {
            if (c is MultiMeshInstance3D mi && mi.Name.ToString().StartsWith("trigger_fade") && !mi.IsQueuedForDeletion()
                && mi.GetInstanceShaderParameter("ms2_light_off").VariantType != Variant.Type.Nil
                && mi.GetInstanceShaderParameter("ms2_light_off").AsSingle() != 0f) n++;
            for (int i = 0; i < c.GetChildCount(); i++) Walk(c.GetChild(i));
        }
        Walk(world);
        return n;
    }

    int Shown() => ids.Count(id => triggers.MeshShown(id) == true);

    public override void _Process(double delta)
    {
        if (triggers == null || fails.Count > 0) { Done(); return; }
        try
        {
            switch (frame++)
            {
                case 0: HideHalf(); break;
                case 1: HideEnd(); break;
                case 2: ShowAndReverse(); break;
                case 3: ReverseEnd(); break;
                case 4: ShadowAndEffectFade(); break;
                case 5: OwnAlphaController(); break;
                default: Done(); return;
            }
        }
        catch (Exception e) { fails.Add(e.ToString()); Done(); }
    }

    float base1;   // the meshes' own material alpha, the hide's start

    void HideHalf()
    {
        Send(false, Fade);
        var start = Alphas();
        if (start.Count == 0) { fails.Add($"hide with fade {Fade}: no fading copy ({Shown()} of {ids.Count} meshes still shown)"); return; }
        base1 = start.Max();
        // a copy draws alone, so it takes the light-off mask its draw had (as FieldFade's copy)
        int masked = LightMasked();
        GD.Print($"trigger fade check: {lightOffDraws} faded draws with lights off, {masked} copies carry the mask");
        if (lightOffDraws == 0 || masked != lightOffDraws) fails.Add($"hide start: {masked} copies carry ms2_light_off, {lightOffDraws} draws have lights off");
        if (start.Any(a => Mathf.Abs(a - base1) > 1e-4f)) fails.Add("hide start: the copies' alphas differ");
        Step(0.5f);
        var half = Alphas();
        GD.Print($"trigger fade check: {ids.Count} meshes, {start.Count} copies; hide start {base1:F3}, after 0.5 s {(half.Count > 0 ? half[0] : -1):F3}");
        if (half.Count != start.Count || half.Any(a => Mathf.Abs(a - 0.5f * base1) > 0.01f)) fails.Add("hide after 0.5 s: alpha not half");
    }

    void HideEnd()
    {
        Step(0.6f);
        int left = Alphas().Count, shown = Shown();
        GD.Print($"trigger fade check: hide after 1.1 s: {left} copies, {shown} shown");
        if (left != 0 || shown != 0) fails.Add($"hide end: {left} copies left, {shown} meshes shown");
    }

    void ShowAndReverse()
    {
        Send(true, Fade);
        var start = Alphas();
        if (start.Count == 0 || start.Any(a => Mathf.Abs(a) > 1e-4f)) { fails.Add("show start: no copy at alpha 0"); return; }
        Step(0.3f);
        var mid = Alphas();
        if (mid.Count == 0 || mid.Any(a => Mathf.Abs(a - 0.3f * base1) > 0.01f)) fails.Add("show after 0.3 s: alpha not 0.3");
        Send(false, Fade);         // the other way: from the shower's alpha
        var turned = Alphas();
        Step(0.1f);
        var after = Alphas();
        GD.Print($"trigger fade check: show after 0.3 s {(mid.Count > 0 ? mid[0] : -1):F3}, hidden again: {(turned.Count > 0 ? turned[0] : -1):F3} then {(after.Count > 0 ? after[0] : -1):F3}");
        if (turned.Count != mid.Count || after.Count != mid.Count) fails.Add("reverse: copies lost");
        else if (after.Any(a => Mathf.Abs(a - 0.3f * 0.9f * base1) > 0.01f)) fails.Add("reverse after 0.1 s: alpha not 0.27");
    }

    void ReverseEnd()
    {
        Step(1.2f);
        int hidLeft = Alphas().Count, hidShown = Shown();
        Send(true, 0);
        Step(0.01f);
        int showLeft = Alphas().Count, shown = Shown();
        GD.Print($"trigger fade check: reverse end {hidLeft} copies, {hidShown} shown; show with fade 0: {showLeft} copies, {shown} shown");
        if (hidLeft != 0 || hidShown != 0) fails.Add($"reverse end: {hidLeft} copies left, {hidShown} meshes shown");
        if (showLeft != 0 || shown != ids.Count) fails.Add($"show with fade 0: {showLeft} copies left, {shown} of {ids.Count} shown");
    }

    /// <summary>Items 302/303 + M2/M3: shadow-only MultiMesh instance zeroed during fade and kept zeroed across Place(),
    /// prop CastShadow set to Off during fade and restored on _ExitTree(), and attached EffectInstance.ExternalAlpha
    /// ramped during fade and restored on Switch(), _ExitTree(), and Restart().</summary>
    void ShadowAndEffectFade()
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var mb = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        var tf = new TriggerFade();
        AddChild(tf);

        // 302 + M2: shadow-only MultiMesh instance in Target.All (not in Target.Draws) stays hidden during fade and across Place()
        var shadowMm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = new BoxMesh(), InstanceCount = 1 };
        InstanceRows.SetTransform(shadowMm, 0, Transform3D.Identity);

        // Prop CastShadow Off during fade and restored on _ExitTree
        var propEntity = new FieldEntity { Raw = new XEntity { Id = "fade_prop_check", Name = "fade_prop_check" } };
        var propMesh = new MeshInstance3D { Name = "FadePropCheckMesh", CastShadow = GeometryInstance3D.ShadowCastingSetting.On };
        var propMat = new ShaderMaterial { Shader = new Shader { Code = "shader_type spatial; void fragment() { ALBEDO = vec3(1.0); }" } };
        var boxMesh = new BoxMesh();
        boxMesh.SurfaceSetMaterial(0, propMat);
        propMesh.Mesh = boxMesh;
        AddChild(propMesh);
        var fakeProps = new FieldProps(mb);
        var meshesField = (Dictionary<FieldEntity, List<FieldProps.PropMesh>>)typeof(FieldProps).GetField("meshesOf", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(fakeProps);
        meshesField[propEntity] = new List<FieldProps.PropMesh> { new(propMesh, new Ms2.Formats.Model.ModelMesh { MaterialAlpha = 1f }, null) };

        // 303 + M2 + M3: attached EffectInstance ExternalAlpha ramped during fade, restored on _ExitTree/Switch/Restart
        string fxNif = packs.List("Resource/Model/Effect").First(e => e.EndsWith(".nif", StringComparison.OrdinalIgnoreCase));
        var fxScene = Ms2.Formats.Model.EffectScene.Load(NifFile.Load(mb.Spec, packs.Read("Resource/Model/Effect", fxNif)));
        var ei = new Net.EffectInstance(fxScene, mb, 100f, 4) { Name = "TriggerFadeCheckFx" };
        AddChild(ei);

        var target = new TriggerFade.Target { Props = fakeProps, PropEntity = propEntity, Shown = true };
        target.All.Add((shadowMm, 0, Transform3D.Identity));
        target.Attached.Add(ei);

        if (!tf.FadeEntity(9901, target, false, 1f)) fails.Add("302/303: FadeEntity did not start");
        if (Mathf.Abs(InstanceRows.Transform(shadowMm, 0).Basis.Determinant()) > 1e-6f)
            fails.Add("302: shadow-only MultiMesh instance was not zeroed at fade begin");
        tf.Place(9901, target, shadowMm, 0, Transform3D.Identity);
        if (Mathf.Abs(InstanceRows.Transform(shadowMm, 0).Basis.Determinant()) > 1e-6f)
            fails.Add("302/M2: TriggerFade.Place restored shadow-only MultiMesh instance mid-fade");
        if (propMesh.CastShadow != GeometryInstance3D.ShadowCastingSetting.Off)
            fails.Add($"302: prop CastShadow was {propMesh.CastShadow} mid-fade (want Off)");

        tf._Process(0.5);
        if (Mathf.Abs(ei.ExternalAlpha - 0.5f) > 0.05f)
            fails.Add($"303: attached EffectInstance ExternalAlpha was {ei.ExternalAlpha:0.###} at half fade (want ~0.5)");

        // M2: removing TriggerFade mid-fade must restore prop CastShadow/MaterialOverride and EffectInstance.ExternalAlpha
        RemoveChild(tf);
        if (propMesh.CastShadow != GeometryInstance3D.ShadowCastingSetting.On)
            fails.Add($"302/M2: prop CastShadow not restored on TriggerFade._ExitTree ({propMesh.CastShadow})");
        if (propMesh.MaterialOverride != null)
            fails.Add("302/M2: prop MaterialOverride not restored on TriggerFade._ExitTree");
        if (Mathf.Abs(ei.ExternalAlpha - 1f) > 1e-4f)
            fails.Add($"303/M2: attached EffectInstance ExternalAlpha not restored on TriggerFade._ExitTree ({ei.ExternalAlpha})");

        // Switch restores ExternalAlpha on show/hide
        TriggerFade.Switch(target, false);
        if (Mathf.Abs(ei.ExternalAlpha) > 1e-4f) fails.Add($"303: Switch(false) left ExternalAlpha {ei.ExternalAlpha} (want 0)");
        TriggerFade.Switch(target, true);
        if (Mathf.Abs(ei.ExternalAlpha - 1f) > 1e-4f) fails.Add($"303: Switch(true) left ExternalAlpha {ei.ExternalAlpha} (want 1)");

        // M3: EffectInstance.Restart resets externalAlpha across pooled reuse
        ei.ExternalAlpha = 0.25f;
        ei.Restart(0f);
        if (Mathf.Abs(ei.ExternalAlpha - 1f) > 1e-4f)
            fails.Add($"303/M3: EffectInstance.Restart left ExternalAlpha {ei.ExternalAlpha} (want 1)");

        tf.Free();
        ei.QueueFree();
        propMesh.QueueFree();
    }

    /// <summary>
    /// SetNodeAlpha leaves a mesh whose material has an NiAlphaController alone (alphaanimation.cpp:497): through a hide and a
    /// show it draws with its own material, no blended copy, beside a mesh without one that fades; it is gone once the hide
    /// ends and there from the show's start. The same for a prop's meshes.
    /// </summary>
    void OwnAlphaController()
    {
        var mb = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), PackSet.Shared(Settings.DataDir));
        Ms2.Formats.Model.ModelMesh Quad(string name, bool own) => new()
        {
            Name = name, FileName = name, MaterialAlpha = 1f, HasAlphaController = own, AlphaFlags = 0xED,
            Positions = new float[] { -1, 0, -1, 1, 0, -1, 1, 0, 1, -1, 0, 1 }, Normals = new float[] { 0, -1, 0, 0, -1, 0, 0, -1, 0, 0, -1, 0 },
            Uvs = new float[] { 0, 0, 1, 0, 1, 1, 0, 1 }, Indices = new[] { 0, 1, 2, 0, 2, 3 },
            Ambient = new float[] { 1, 1, 1 }, Diffuse = new float[] { 1, 1, 1 }, Emissive = new float[] { 0, 0, 0 },
        };
        var tf = new TriggerFade();
        AddChild(tf);
        var parent = new Node3D();
        AddChild(parent);
        var target = new TriggerFade.Target { Shown = true, PropEntity = new FieldEntity { Raw = new XEntity { Id = "own_alpha", Name = "own_alpha" } } };
        // and a heat haze of each kind: on the shimmer's layer, the one without a controller weakened in its own form
        var haze = new[] { Quad("haze_own", true), Quad("haze_plain", false) };
        foreach (var m in haze) m.Shimmer = true;
        foreach (var m in new[] { Quad("own", true), Quad("plain", false), haze[0], haze[1] })
        {
            var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, Mesh = mb.BuildMesh(m, skin: false, instanceColor: true), InstanceCount = 1 };
            InstanceRows.SetTransform(mm, 0, Transform3D.Identity);
            target.All.Add((mm, 0, Transform3D.Identity));
            target.Draws.Add(new FieldBuilder.FadeDraw { Mm = mm, Index = 0, Mesh = m, Parent = parent, Haze = m.Shimmer });
        }
        var props = new FieldProps(mb);
        var pm = Quad("prop", true);
        var prop = new MeshInstance3D { Mesh = mb.BuildMesh(pm, skin: false, instanceColor: false) };
        parent.AddChild(prop);
        ((Dictionary<FieldEntity, List<FieldProps.PropMesh>>)typeof(FieldProps).GetField("meshesOf", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(props))
            [target.PropEntity] = new List<FieldProps.PropMesh> { new(prop, pm, null) };
        target.Props = props;

        foreach (bool show in new[] { false, true })
        {
            string what = show ? "show" : "hide";
            tf.FadeEntity(9902, target, show, 1f);
            tf._Process(0.5);
            var copies = parent.GetChildren().OfType<MultiMeshInstance3D>().Where(c => !c.IsQueuedForDeletion()).ToList();
            if (copies.Count != 4) { fails.Add($"own alpha controller, {what}: {copies.Count} copies, want 4"); break; }
            if (copies[2].MaterialOverride != null) fails.Add($"own alpha controller, {what}: the haze with its own alpha controller fades");
            if (copies[3].MaterialOverride is not ShaderMaterial z || z.Shader != ((ShaderMaterial)target.All[3].Mm.Mesh.SurfaceGetMaterial(0)).Shader
                || Mathf.Abs((float)z.GetShaderParameter(ShaderParam.MatAlpha) - 0.5f) > 0.01f)
                fails.Add($"own alpha controller, {what}: the haze without one is not at half in its own form");
            for (int i = 0; i < 4; i++)
                if (copies[i].Layers == Field.ShimmerLayer != i >= 2) fails.Add($"own alpha controller, {what}: copy {i} draws on layers {copies[i].Layers:x}");
            if (copies[0].MaterialOverride != null) fails.Add($"own alpha controller, {what}: the mesh with its own alpha controller fades");
            if (copies[1].MaterialOverride is not ShaderMaterial f || Mathf.Abs((float)f.GetShaderParameter(ShaderParam.FadeAlpha) - 0.5f) > 0.01f)
                fails.Add($"own alpha controller, {what}: the mesh without one is not at half");
            if (prop.MaterialOverride != null) fails.Add($"own alpha controller, {what}: the prop mesh with its own alpha controller fades");
            tf._Process(0.6);
            if (parent.GetChildren().OfType<MultiMeshInstance3D>().Any(c => !c.IsQueuedForDeletion())) fails.Add($"own alpha controller, {what}: copies left at the end");
            bool drawn = Mathf.Abs(InstanceRows.Transform(target.All[0].Mm, 0).Basis.Determinant()) > 1e-6f;
            if (drawn != show) fails.Add($"own alpha controller, {what}: drawn {drawn} at the end");
            if (prop.CastShadow != GeometryInstance3D.ShadowCastingSetting.On || prop.MaterialOverride != null) fails.Add($"own alpha controller, {what}: the prop mesh is not as it was");
        }
        tf.Free();
        parent.QueueFree();
    }

    void Done()
    {
        if (frame < 0) return;
        frame = -1000;
        if (fader != null && GodotObject.IsInstanceValid(fader) && !fader.IsInsideTree()) { fader.Free(); fader = null; }
        GD.Print($"trigger fade check: {(fails.Count == 0 ? "OK" : "FAIL\n  " + string.Join("\n  ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}

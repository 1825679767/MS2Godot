using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// The trigger mesh, rope and cube objects whose model animates itself (world/FieldProps draws them, not a MultiMesh), on
/// 02000331 (Twinkling Path, GitHub issue #134): the footprint sets 2001-2016 and on (bg/common/eff_light_footprint.nif),
/// whose materials store an alpha of 0 that an active CLAMP NiAlphaController raises and holds.
/// <list type="number">
/// <item>Every such object is built by FieldProps, whatever its load IsVisible (TriggerObjectMesh::vfunc_2,
/// triggeractioncli.cpp:643-651: FadeEntity acts on the entity's scene graph whatever draws it).</item>
/// <item>Each of their meshes draws with an alpha above 0: the controller's held last key (ModelData.ReadAlphaHold), not
/// the stored 0.</item>
/// <item>A static object's clamped clip holds its last key (FieldProps.Build): Plane03 and Plane04 grown to 4.057, the
/// client's one update at the game time (scenegraphservice.cpp:849-850, NiTimeController.cpp:110-142).</item>
/// <item>A Trigger packet hiding them hides each prop node; showing them shows it again.</item>
/// <item>A show and a hide with a fade of 10 (1 s) ramp the meshes' alpha (WorldService::FadeEntity, worldservice_1.cpp:8393-8424:
/// CEntityShower / CEntityHider over the entity's scene graph): at the start a shown node at alpha 0, half way half its
/// material alpha, at the end the own material back, shown or hidden. The fader is stepped by hand (0.5 s, then 0.6 s).</item>
/// <item>The same hide and show over meshes a camera fade holds (world/FieldFade's shell as their override) end with the
/// shell back while that fade holds them, and with no override when it lets go meanwhile (not the shell on for good).</item>
/// </list>
/// MS2_CHECK_FIELD picks another field.
/// </summary>
public partial class TriggerPropMeshCheck : Node
{
    static readonly int FieldId = int.TryParse(System.Environment.GetEnvironmentVariable("MS2_CHECK_FIELD"), out int f) ? f : 2000331;

    FieldTriggers triggers;
    FieldProps props;
    readonly List<(int Id, FieldEntity E)> objects = new();
    readonly List<string> fails = new();
    int frame;
    readonly Dictionary<MeshInstance3D, Material> baseline = new();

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
        props = new FieldProps(builder) { Clock = () => 0 };
        var fb = new FieldBuilder(packs, AssetIndex.For(packs), builder) { DrawsInstance = props.TakesModel };
        foreach (var _ in fb.BuildSteps(map)) { }
        AddChild(fb.World);
        triggers = new FieldTriggers(map.Entities, fb.TriggerMeshDraws, fb.TriggerColliders, fb.TriggerFadeDraws);
        // the field's wiring (Field.cs): the trigger objects drawn as props, then the props built with the contents
        var use = typeof(FieldTriggers).GetMethod("UseProps");
        if (use != null) use.Invoke(triggers, new object[] { props, fb.DrawnElsewhere });
        else fails.Add("FieldTriggers has no UseProps: trigger events never reach a prop-drawn object");
        props.Entities.AddRange(fb.DrawnElsewhere);
        AddChild(props.Build());

        var taken = (System.Collections.IDictionary)typeof(FieldProps).GetField("byLlid", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(props);
        int hiddenAtLoad = 0;
        foreach (var e in map.Entities)
        {
            if (TriggerObjects.KindOf(e.HasMixin) is not (TriggerObjectKind.Mesh or TriggerObjectKind.Rope or TriggerObjectKind.Cube)) continue;
            if (e.Get("NifAsset") is not { } llid || !taken.Contains(llid)) continue;
            int id = (int)e.Number("TriggerObjectID");
            objects.Add((id, e));
            if (!e.Bool("IsVisible", true)) hiddenAtLoad++;
            if (props.NodeOf(e) == null) fails.Add($"{id} ({e.ModelName}, IsVisible {e.Get("IsVisible")}): no FieldProps node");
        }
        GD.Print($"trigger prop mesh check: {fd.XBlock} {objects.Count} trigger objects drawn as props ({hiddenAtLoad} loaded hidden)");
        if (objects.Count == 0) fails.Add($"no trigger object drawn as a prop on {fd.XBlock}");
    }

    public override void _Process(double delta)
    {
        if (++frame < 3) return;            // the players have applied their poses
        try { Check(); }
        catch (Exception e) { fails.Add(e.ToString()); }
        Done();
    }

    /// <summary>The alpha a mesh draws with: its own material copy's, else its mesh's.</summary>
    static float Alpha(MeshInstance3D m) =>
        (m.GetSurfaceOverrideMaterial(0) ?? m.Mesh?.SurfaceGetMaterial(0)) is ShaderMaterial sm ? (float)sm.GetShaderParameter(ShaderParam.MatAlpha) : -1f;

    void Check()
    {
        // 1. every mesh draws with an alpha above 0 (eff_light_footprint.nif: 0 stored, its CLAMP controllers hold the last key)
        int meshes = 0, drawn = 0;
        foreach (var (id, e) in objects)
        {
            if (props.NodeOf(e) == null) continue;
            foreach (var pm in props.MeshesOf(e))
            {
                meshes++;
                float a = Alpha(pm.Node);
                if (a > 0f) drawn++;
                else if (fails.Count < 20) fails.Add($"{id} ({e.ModelName}) mesh {pm.Mesh.Name}: drawn alpha {a}");
            }
        }
        GD.Print($"trigger prop mesh check: {meshes} meshes, {drawn} drawn with an alpha above 0");
        if (drawn != meshes) fails.Add($"{meshes - drawn} of {meshes} meshes drawn with alpha 0");

        // 1b. a static object's clamped APP_TIME clip holds its last key: the client updates the entity once at the game time
        // (EntityEnterWorld -> AddToUpdateOnce), past the clip's stop (eff_light_footprint.nif: Plane03 and Plane04 grown 1 -> 4.057)
        var taken = (System.Collections.IDictionary)typeof(FieldProps).GetField("byLlid", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(props);
        int scaled = 0, held = 0;
        foreach (var (id, e) in objects)
        {
            if (props.NodeOf(e) is not { } node || !FieldBuilder.IsStatic(e)) continue;
            var (md, anim) = ((ModelData, KfAnimation))taken[e.Get("NifAsset")];
            if (anim.AppInit || ClipCache.LoopMode(anim.Cycle) != Godot.Animation.LoopModeEnum.None) continue;
            var skel = node.GetNode<Skeleton3D>($"Model/{ModelBuilder.SkeletonName}");
            foreach (var (name, ch) in anim.Channels)
            {
                int bi = md.BoneIndex(name);
                if (ch.S == null || bi < 0) continue;
                int sb = skel.FindBone(md.Bones[bi].SkeletonName);
                float want = (float)ch.S(anim.Duration), got = sb < 0 ? -1f : skel.GetBonePoseScale(sb).X;
                scaled++;
                if (Math.Abs(got - want) < 1e-3f) held++;
                else if (fails.Count < 20) fails.Add($"{id} ({e.ModelName}) node {name}: scale {got}, the clip's last key {want}");
            }
        }
        GD.Print($"trigger prop mesh check: {scaled} scaled nodes of static clamped objects, {held} at the last key");
        if (scaled == 0) fails.Add("no scaled node on a static clamped trigger object");
        else if (held != scaled) fails.Add($"{scaled - held} of {scaled} scaled nodes not at the clip's last key");

        // 2. hide, then show, every mesh object by a Trigger packet with no fade: the prop nodes follow at the fader's next tick
        var ids = objects.Where(o => TriggerObjects.KindOf(o.E.HasMixin) == TriggerObjectKind.Mesh).Select(o => o.Id).Distinct().ToList();
        var mobj = objects.Where(o => ids.Contains(o.Id) && props.NodeOf(o.E) != null).ToList();
        Send(ids, false, 0); Step(0.016f); Step(0.016f);
        int hid = mobj.Count(o => !props.NodeOf(o.E).Visible);
        Send(ids, true, 0); Step(0.016f); Step(0.016f);
        int shown = mobj.Count(o => props.NodeOf(o.E).Visible);
        GD.Print($"trigger prop mesh check: {mobj.Count} mesh objects, hide event hid {hid}, show event showed {shown}");
        if (hid != mobj.Count) fails.Add($"hide event: {hid} of {mobj.Count} prop nodes hidden");
        if (shown != mobj.Count) fails.Add($"show event: {shown} of {mobj.Count} prop nodes shown");

        // 3. a 1 s fade out, then a 1 s fade in: the alpha ramps over the prop's meshes
        foreach (var (_, e) in mobj) foreach (var pm in props.MeshesOf(e)) baseline[pm.Node] = pm.Node.MaterialOverride;
        Send(ids, false, 10);
        Ramp("hide start", mobj, true, 1f);
        Step(0.5f); Ramp("hide half", mobj, true, 0.5f);
        Step(0.6f); Ramp("hide end", mobj, false, -1f);
        Send(ids, true, 10);
        Ramp("show start", mobj, true, 0f);
        Step(0.5f); Ramp("show half", mobj, true, 0.5f);
        Step(0.6f); Ramp("show end", mobj, true, -1f);

        // 4a. a trigger fade over meshes a camera fade holds (world/FieldFade's shell as their override): at its end the shell
        // goes back, as the camera fade does not apply a target it holds again (FieldFade.Apply)
        var shells = Shells(mobj);
        foreach (var (node, shell) in shells) baseline[node] = shell;
        Send(ids, false, 10); Step(0.5f); Step(0.6f); Ramp("camera fade held, hide end", mobj, false, -1f);
        Send(ids, true, 10); Step(0.5f); Step(0.6f); Ramp("camera fade held, show end", mobj, true, -1f);
        foreach (var (node, shell) in shells) { ModelBuilder.ReleaseFadeShell(shell); node.MaterialOverride = null; }

        // 4b. the camera fade lets go during the trigger fade (FieldFade's Part.Free, which leaves an override not its own):
        // the end leaves no override, not the let-go shell on for good
        shells = Shells(mobj);
        foreach (var (node, _) in shells) baseline[node] = null;
        Send(ids, false, 10); Step(0.5f);
        foreach (var (_, shell) in shells) ModelBuilder.ReleaseFadeShell(shell);
        Step(0.6f); Ramp("camera fade let go, hide end", mobj, false, -1f);
        Send(ids, true, 10); Step(0.5f); Step(0.6f); Ramp("camera fade let go, show end", mobj, true, -1f);
    }

    /// <summary>A camera fade's shell (FieldFade: FadeShell over FadeMaterial) set as each mesh's override.</summary>
    Dictionary<MeshInstance3D, ShaderMaterial> Shells(List<(int Id, FieldEntity E)> objs)
    {
        var shells = new Dictionary<MeshInstance3D, ShaderMaterial>();
        foreach (var (_, e) in objs)
            foreach (var pm in props.MeshesOf(e))
                if (pm.Node.Mesh?.SurfaceGetMaterial(0) is ShaderMaterial colour)
                    pm.Node.MaterialOverride = shells[pm.Node] = ModelBuilder.FadeShell(ModelBuilder.FadeMaterial(colour, pm.Mesh), pm.Mesh);
        return shells;
    }

    void Send(List<int> ids, bool show, int fade) => triggers.Apply(new Maple2.PacketLib.Tools.ByteReader(Packet(ids, show, fade)));

    void Step(float dt)
    {
        if (triggers.Fader == null) { fails.Add("no trigger fader"); return; }
        triggers.Fader._Process(dt);
    }

    /// <summary>Every mesh of the objects: the node's visibility, and the faded alpha its override draws with (a fraction of
    /// its material alpha), or no fade override at all (<paramref name="frac"/> below 0).</summary>
    void Ramp(string what, List<(int Id, FieldEntity E)> objs, bool visible, float frac)
    {
        int n = 0, ok = 0;
        foreach (var (id, e) in objs)
        {
            var node = props.NodeOf(e);
            foreach (var pm in props.MeshesOf(e))
            {
                n++;
                string bad = null;
                if (node.Visible != visible) bad = $"node visible {node.Visible}";
                else if (frac < 0f) { if (pm.Node.MaterialOverride != baseline.GetValueOrDefault(pm.Node)) bad = "fade override left on"; }
                else if (pm.Node.MaterialOverride is not ShaderMaterial fm) bad = "no fade override";
                else
                {
                    float a = (float)fm.GetShaderParameter(ShaderParam.FadeAlpha), want = pm.Mesh.MaterialAlpha * frac;
                    if (Math.Abs(a - want) > 0.02f) bad = $"fade alpha {a:0.###}, want {want:0.###}";
                }
                if (bad == null) ok++;
                else if (fails.Count < 30) fails.Add($"{what}: {id} ({e.ModelName}) mesh {pm.Mesh.Name}: {bad}");
            }
        }
        GD.Print($"trigger prop mesh check: {what}: {ok} of {n} meshes as expected");
        if (ok != n && fails.Count >= 30) fails.Add($"{what}: {n - ok} of {n} meshes wrong");
    }

    static byte[] Packet(IEnumerable<int> ids, bool show, int fade)
    {
        // TriggerObjects.Read: type 2 (the field entry's states), count, then per mesh object id, show, flag, fade, model
        // name (empty), skin scale
        var list = ids.ToList();
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write(TriggerObjects.Load);
        w.Write(list.Count);
        foreach (int id in list)
        {
            w.Write(id);
            w.Write(show);
            w.Write((byte)0);
            w.Write(fade);
            w.Write((short)0);
            w.Write(1f);
        }
        return ms.ToArray();
    }

    void Done()
    {
        GD.Print($"trigger prop mesh check: {(fails.Count == 0 ? "OK" : "FAIL\n  " + string.Join("\n  ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}

using System.Collections.Generic;
using System.IO;
using Godot;
using Ms2.Formats.Model;
using Ms2.Net.Packets;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Shimmer field check (res://tests/shimmer_field.tscn; args after `--`: --field XBLOCK --mode M [--min N] [--trigger ID]): the field's
/// heat shimmer (GitHub issue #16). After the load and its effects, every draw on Field.ShimmerLayer has the shimmer shader
/// (ms2_shimmer.gdshaderinc) and a visibility notifier (ShimmerPass.Watch) and no other draw has the shader, at least N such
/// draws exist (the Lavaworks haze boxes), the field's fastshimmer mode M is in the ms2_shimmer global, the field camera
/// leaves the layer out, and the shimmer option (SetShimmer @0x14125e3b0, Field.ApplyShimmer) turns the shimmer viewport
/// off and back on. With no local player mode 1 is pushed as mode 2 (the client tests no
/// distance with pActor 0, unit_14150c5e0.cpp:106). With --trigger, the trigger mesh object ID (one whose model has a shimmer
/// mesh) is hidden by a Trigger packet: its haze instance is hidden with its colour (the client's shimmer list walks the
/// visible array only, unit_14150c5e0.cpp:97-128), and shown again by the next one. Mode 1 draws the target only while
/// a shimmer object on screen passes the near test (nShimmer, unit_14150c5e0.cpp:100-136): a haze outside the box leaves the
/// target and the scene depth off. Mode 1's near test is turned on for a few frames with a shimmer particle effect spawned
/// away from the origin: each live shimmer particle system's tested centre (its world bound centre,
/// unit_14150c5e0.cpp:108-110) lies in its culling box, its verdict is written once while it does not change, and the
/// player moved to it and away turns the verdict and the target. Quits with 0 when all hold, 1 when not, 2 when the field
/// does not load in time.
/// </summary>
public partial class ShimmerFieldCheck : Node
{
    const int LoadFrames = 60 * 300;
    const int SettleFrames = 120;   // the field's effect entities start after the load
    int frames, settled, min = 1, trigger = -1, step, wait;
    bool sweep;
    float mode = -1;
    readonly List<string> fails = new();
    readonly List<MultiMesh> shimmerMms = new();
    readonly List<MultiMeshInstance3D> shimmerParts = new();   // the shimmer particle systems (shimmer_outside in their shader)
    int hiddenAtLoad, hiddenAfterHide;
    string summary;

    public override void _Ready()
    {
        ProcessMode = ProcessModeEnum.Always;
        var args = OS.GetCmdlineUserArgs();
        for (int i = 0; i + 1 < args.Length; i++)
        {
            if (args[i] == "--mode") mode = float.Parse(args[i + 1]);
            if (args[i] == "--min") min = int.Parse(args[i + 1]);
            if (args[i] == "--trigger") trigger = int.Parse(args[i + 1]);
            if (args[i] == "--sweep") sweep = args[i + 1] == "1";
        }
        CallDeferred(MethodName.Move);
    }

    void Move()
    {
        var root = GetTree().Root;
        GetParent().RemoveChild(this);
        root.AddChild(this);
        GetTree().ChangeSceneToFile("res://field.tscn");
    }

    // field_lit's SHIMMER form (every field_lit variant holds the SHIMMER block's text) or EffectInstance.WithShimmer's tail
    static bool IsShimmer(Material m) => m is ShaderMaterial sm && sm.Shader?.Code is { } code
        && (code.Contains("#define SHIMMER\n") || code.Contains("ms2_shimmer_hidden(VERTEX, INV_VIEW_MATRIX)) discard;"));

    static IEnumerable<Material> Materials(GeometryInstance3D g)
    {
        if (g.MaterialOverride != null) yield return g.MaterialOverride;
        Mesh mesh = g switch
        {
            MeshInstance3D mi => mi.Mesh,
            MultiMeshInstance3D mm => mm.Multimesh?.Mesh,
            GpuParticles3D p => p.DrawPass1,
            _ => null,
        };
        if (mesh == null) yield break;
        for (int s = 0; s < mesh.GetSurfaceCount(); s++)
        {
            if (g is MeshInstance3D mi2 && mi2.GetSurfaceOverrideMaterial(s) is { } o) yield return o;
            if (mesh.SurfaceGetMaterial(s) is { } m) yield return m;
        }
    }

    public override void _Process(double delta)
    {
        frames++;
        if (!(Field.LoadComplete && GetTree().CurrentScene is Field f))
        {
            if (frames > LoadFrames) { GD.Print("shimmer field: FAIL the field did not load"); GetTree().Quit(2); }
            return;
        }
        if (++settled < SettleFrames) return;
        if (step >= 10) { CentreStep(f); return; }
        if (step > 0) { HideStep(f); return; }
        int shimmer = 0, other = 0;
        var stack = new Stack<Node>();
        stack.Push(f);
        while (stack.Count > 0)
        {
            var n = stack.Pop();
            foreach (var c in n.GetChildren()) stack.Push(c);
            if (n is not GeometryInstance3D g) continue;
            bool onLayer = (g.Layers & Field.ShimmerLayer) != 0;
            bool shader = false;
            foreach (var m in Materials(g)) shader |= IsShimmer(m);
            if (onLayer) shimmer++; else other++;
            if (onLayer && g is MultiMeshInstance3D mmi && mmi.Multimesh != null) shimmerMms.Add(mmi.Multimesh);
            if (onLayer && g is MultiMeshInstance3D pmi)
                foreach (var m in Materials(pmi))
                    if (m is ShaderMaterial { Shader.Code: { } pc } && pc.Contains("shimmer_outside")) { shimmerParts.Add(pmi); break; }
            if (onLayer && (g.Layers != Field.ShimmerLayer || !shader) && fails.Count < 10) fails.Add($"{g.GetPath()}: on the shimmer layer (layers {g.Layers:x}) without only it or the shimmer shader");
            if (!onLayer && shader && fails.Count < 10) fails.Add($"{g.GetPath()}: the shimmer shader off the shimmer layer (layers {g.Layers:x})");
            if (onLayer && g.GetNodeOrNull<VisibleOnScreenNotifier3D>("ShimmerWatch") is not { Layers: ShimmerPass.WatchBit } && fails.Count < 10)
                fails.Add($"{g.GetPath()}: a shimmer draw without its visibility notifier (ShimmerPass.Watch)");
        }
        if (shimmer < min) fails.Add($"{shimmer} shimmer draws, want at least {min}");
        var global = f.ShimmerShown;
        if (mode >= 0 && global.X != mode) fails.Add($"ms2_shimmer mode {global.X}, want {mode}");
        var cam = GetViewport().GetCamera3D();
        // the field camera never draws the shimmer layer and always watches it; the option turns the shimmer viewport off
        // and on (with HDR on: the bloom's final pass reads it)
        uint mask = cam.CullMask;
        if ((mask & Field.ShimmerLayer) != 0 || (mask & ShimmerPass.WatchBit) == 0)
            fails.Add($"the field camera's mask {mask:x}: draws the shimmer layer or does not watch it");
        var g0 = new Ms2.Formats.Options.GameOption.Graphic { DisplayShimmer = false };
        f.ApplyShimmer(g0);
        bool off = f.Shimmer.Enabled, offActive = f.Shimmer.Active;
        g0.DisplayShimmer = true;
        f.ApplyShimmer(g0);
        bool on = f.Shimmer.Enabled;
        if (off || offActive || on != f.PostProcessOn || cam.CullMask != mask)
            fails.Add($"the option: off {off} (drawn {offActive}), on {on} with HDR {f.PostProcessOn}, mask {cam.CullMask:x} was {mask:x}");
        // mode 1 without a local player draws every haze (mode 2); with one, and modes 0 and 2, the mode as it is
        if (Field.ShimmerGlobal(1, 10, 20, false).X != 2 || Field.ShimmerGlobal(1, 10, 20, true).X != 1
            || Field.ShimmerGlobal(0, 10, 20, false).X != 0 || Field.ShimmerGlobal(2, 10, 20, true).X != 2
            || Field.ShimmerGlobal(1, 10, 20, false).Y != 10 || Field.ShimmerGlobal(1, 10, 20, false).Z != 20)
            fails.Add("ShimmerGlobal: mode 1 without a player is not mode 2, or another mode or the radius/height changed");
        // the near scale (worldservice_1.cpp:9800-9813): a live boss within the distance across (the height left out) scales
        // mode 1's box by the size; a boss farther across, or gone (dead or removed), leaves 1
        var boss = new Node3D();
        AddChild(boss);
        boss.GlobalPosition = new Vector3(100, 900, 0);
        ShimmerPass.BossAdded(-77, boss);
        float near = Field.ShimmerScale(Vector3.Zero, 200, 3);
        boss.GlobalPosition = new Vector3(300, 0, 0);
        float far = Field.ShimmerScale(Vector3.Zero, 200, 3);
        boss.GlobalPosition = new Vector3(100, 0, 0);
        // a shimmer mesh entering the screen turns the target on and, in mode 0, asks the bloom for the scene depth; leaving
        // it turns both off again (the depth of field step keeps its own ask): a resolved depth costs GPU every frame
        // the bloom is not always first: the optional ray traced sun shadow pass runs ahead of it
        Ms2Bloom bloomFx = null;
        if (cam.Compositor != null)
            foreach (var e in cam.Compositor.CompositorEffects)
                if (e is Ms2Bloom b) { bloomFx = b; break; }
        // in mode 1 the target follows the near box: the box is put at the probe, placed far below the field so no field
        // haze on screen lies in it, and leaving takes the target off at once (not at the next frame's Near)
        var probe = new Node3D();
        f.AddChild(probe);
        var probeAt = new Vector3(0, -100000, 0);
        probe.GlobalPosition = probeAt;
        var watch = ShimmerPass.Watch(probe, new Aabb(Vector3.One * -1, Vector3.One * 2));
        watch.EmitSignal(VisibleOnScreenNotifier3D.SignalName.ScreenEntered);
        ShimmerPass.Near(probeAt, 600, 450);
        bool drawn = f.Shimmer.Active, depthOn = bloomFx?.AccessResolvedDepth == true;
        // the per-frame work (the near box with a boss tracked, the shimmer target following the camera) allocates nothing
        long bytes = CheckAlloc.Least(() =>
        {
            for (int i = 0; i < 1000; i++)
            {
                Field.ShimmerScale(Vector3.Zero, 200, 3);
                ShimmerPass.Near(probeAt, 600, 450);
                if (drawn) f.Shimmer._Process(0);
            }
        });
        if (bytes != 0) fails.Add($"the shimmer per-frame update allocates {bytes} bytes over 1000 frames (target drawn {drawn})");
        watch.EmitSignal(VisibleOnScreenNotifier3D.SignalName.ScreenExited);
        bool drawnAfter = f.Shimmer.Active, depthAfter = bloomFx?.AccessResolvedDepth == true;
        probe.QueueFree();
        bool dofFx = bloomFx?.Dof == true;
        if (on && (!drawn || bloomFx == null || depthOn != (f.Shimmer.Occlude || dofFx) || drawnAfter || depthAfter != dofFx))
            fails.Add($"a shimmer mesh on screen: target drawn {drawn}, scene depth {depthOn} (mode 0 {f.Shimmer.Occlude}, depth of field {dofFx}); off screen: drawn {drawnAfter}, depth {depthAfter}");
        NearProbe(f, on, bloomFx, dofFx);
        ShimmerPass.BossGone(-77);
        float gone = Field.ShimmerScale(Vector3.Zero, 200, 3);
        boss.QueueFree();
        if (near != 3 || far != 1 || gone != 1) fails.Add($"ShimmerScale: boss near {near} (want 3), far {far}, gone {gone} (want 1)");
        var (bossDistance, bossSize) = f.ShimmerBossScale;
        if (bossDistance != 5000 || bossSize != 3) fails.Add($"boss shimmer constants {bossDistance} / {bossSize}, want 5000 / 3");
        NpcShimmer(f);
        summary = $"shimmer field: {shimmer} shimmer draws, {other} other draws, mode {global.X}, option off {off} on {on}, {ShimmerPass.Seen} on screen, per-frame update {bytes} bytes (target drawn {drawn}), scene depth on screen {depthOn} off {depthAfter}, {nearSummary}";
        // mode 1 tests a particle system by its world bound centre (unit_14150c5e0.cpp:108-110): turned on here for a few
        // frames with an effect whose fire is a shimmer particle system placed away from the origin, every live shimmer
        // system's shimmer_centre lies in its culling box (the box of its quads, grown)
        SpawnShimmerParticles(f);
        ShimmerPass.Near(Vector3.Zero, 600, 450);
        ShimmerPass.NearTest = true; step = 10; wait = 0;
    }

    /// <summary>Two shimmer meshes of one effect on screen and near, their wrappers dropped while the nodes are still in the
    /// tree (EffectInstance.Released at predelete, FreeClone before the clone's QueueFree): the near test and the freeing
    /// read no disposed wrapper, and both leave the on-screen list.</summary>
    void DisposedProbe(Field f, Vector3 at)
    {
        int before = ShimmerPass.Seen;
        var fx = new Node3D();
        f.AddChild(fx);
        fx.GlobalPosition = at;
        var meshes = new[] { new MeshInstance3D(), new MeshInstance3D() };
        foreach (var mi in meshes)
        {
            fx.AddChild(mi);
            ShimmerPass.Watch(mi, new Aabb(Vector3.One * -1, Vector3.One * 2)).EmitSignal(VisibleOnScreenNotifier3D.SignalName.ScreenEntered);
        }
        ShimmerPass.Near(at, 600, 450);
        foreach (var mi in meshes) mi.Dispose();
        string err = null;
        try { ShimmerPass.Near(at, 600, 450); }
        catch (System.ObjectDisposedException e) { err = e.Message; }
        bool drawn = f.Shimmer.Active;
        fx.Free();   // the watchers' tree exits re-test each other (ShimmerPass.See)
        if (err != null || f.Shimmer.Enabled && !drawn || ShimmerPass.Seen != before)
            fails.Add($"shimmer meshes whose wrappers were dropped: near test {err ?? "ok"}, target drawn {drawn}, on screen after the free {ShimmerPass.Seen} (want {before})");
    }

    /// <summary>Mode 1 (MS2ShimmerSortProcessor, unit_14150c5e0.cpp:100-136): the target is drawn only while a shimmer object
    /// on screen lies in the near box around the player (radius 600 across, height 450), so a haze on screen beyond it leaves
    /// the target and the scene depth off; the player moved within the box turns them on, above it off again. A field group
    /// is tested at each instance's origin, not the group's: the player at the instance farthest from the group's origin
    /// turns the target on.</summary>
    void NearProbe(Field f, bool on, Ms2Bloom bloomFx, bool dofFx)
    {
        bool nearWas = ShimmerPass.NearTest;
        ShimmerPass.NearTest = true;
        // far below the field, so no haze of the field lies in any box tested here
        var at = new Vector3(0, -100000, 0);
        var hz = new Node3D();
        f.AddChild(hz);
        hz.GlobalPosition = at;
        var hw = ShimmerPass.Watch(hz, new Aabb(Vector3.One * -1, Vector3.One * 2));
        ShimmerPass.Near(at + new Vector3(700, 0, 0), 600, 450);
        hw.EmitSignal(VisibleOnScreenNotifier3D.SignalName.ScreenEntered);
        bool farDrawn = f.Shimmer.Active, farDepth = bloomFx?.AccessResolvedDepth == true;
        ShimmerPass.Near(at + new Vector3(400, 300, 0), 600, 450);
        bool nearDrawn = f.Shimmer.Active, nearDepth = bloomFx?.AccessResolvedDepth == true;
        ShimmerPass.Near(at + new Vector3(400, 500, 0), 600, 450);
        bool highDrawn = f.Shimmer.Active;
        hw.EmitSignal(VisibleOnScreenNotifier3D.SignalName.ScreenExited);
        hz.QueueFree();
        DisposedProbe(f, at);
        if (on && (farDrawn || farDepth != dofFx || !nearDrawn || nearDepth != (f.Shimmer.Occlude || dofFx) || highDrawn))
            fails.Add($"mode 1: a haze on screen beyond the near box: target drawn {farDrawn}, scene depth {farDepth}; within it: drawn {nearDrawn}, depth {nearDepth}; above it: drawn {highDrawn}");
        // a field group: the instance farthest from the group's own origin
        MultiMeshInstance3D group = null;
        foreach (var mm in FieldGroups(f))
            if (mm.GetNodeOrNull<ShimmerWatch>("ShimmerWatch")?.Points != null) { group = mm; break; }
        // a field without a grouped haze (Lavaworks' hazes are single props) tests a group built as FieldBuilder builds one:
        // two instances, the second 2000 across from the group's origin
        bool built = group == null;
        if (built)
        {
            var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, InstanceCount = 2, Mesh = new QuadMesh() };
            var origins = new[] { Vector3.Zero, new Vector3(2000, 0, 0) };
            for (int i = 0; i < 2; i++) mm.SetInstanceTransform(i, new Transform3D(Basis.Identity, origins[i]));
            group = new MultiMeshInstance3D { Name = "BuiltGroup", Multimesh = mm, Layers = Field.ShimmerLayer };
            f.AddChild(group);
            group.GlobalPosition = at;
            ShimmerPass.Watch(group, mm.GetAabb(), origins);
        }
        string groupText;
        var gw = group.GetNodeOrNull<ShimmerWatch>("ShimmerWatch");
        Vector3 far = group.GlobalPosition;
        float best = -1;
        for (int i = 0; i < group.Multimesh.InstanceCount; i++)
        {
            var o = group.GlobalTransform * group.Multimesh.GetInstanceTransform(i).Origin;
            float d = o.DistanceTo(group.GlobalPosition);
            if (d > best) { best = d; far = o; }
        }
        int seenBefore = ShimmerPass.Seen;
        gw.EmitSignal(VisibleOnScreenNotifier3D.SignalName.ScreenEntered);
        ShimmerPass.Near(far, 600, 450);
        bool groupDrawn = f.Shimmer.Active;
        ShimmerPass.Near(far - new Vector3(0, 100000, 0), 600, 450);
        bool groupBelow = f.Shimmer.Active;
        if (ShimmerPass.Seen > seenBefore) gw.EmitSignal(VisibleOnScreenNotifier3D.SignalName.ScreenExited);
        if (on && (!groupDrawn || groupBelow))
            fails.Add($"mode 1: field group {group.GetPath()} with the player at its instance {best:F0} from its origin: target drawn {groupDrawn}; far below it: drawn {groupBelow}");
        groupText = $"{(built ? "built" : "field")} group instance {best:F0} from its origin drawn {groupDrawn}";
        if (built) group.QueueFree();
        ShimmerPass.NearTest = nearWas;
        nearSummary = $"mode 1 near box: haze beyond it drawn {farDrawn} depth {farDepth}, within it drawn {nearDrawn}, above it drawn {highDrawn}, {groupText}";
    }

    string nearSummary;

    // the field's shimmer field groups (FieldBuilder's MultiMeshInstance3D groups, not the particle systems)
    IEnumerable<MultiMeshInstance3D> FieldGroups(Field f)
    {
        var stack = new Stack<Node>();
        stack.Push(f);
        while (stack.Count > 0)
        {
            var n = stack.Pop();
            foreach (var c in n.GetChildren()) stack.Push(c);
            if (n is MultiMeshInstance3D m && (m.Layers & Field.ShimmerLayer) != 0 && m.Multimesh?.InstanceCount > 0 && !shimmerParts.Contains(m))
                yield return m;
        }
    }

    const string ParticleEffect = "bg/common/eff_co_firewall_01.nif";
    Ms2Godot.Net.EffectInstance particleFx;

    void SpawnShimmerParticles(Field f)
    {
        const string arc = "Resource/Model/Effect";
        if (!f.Packs.Exists(arc, ParticleEffect)) { fails.Add($"effect {ParticleEffect} not in the data"); return; }
        var mb = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), f.Packs);
        var scene = EffectScene.Load(Ms2.Formats.Nif.NifFile.Load(mb.Spec, f.Packs.Read(arc, ParticleEffect)));
        particleFx = new Ms2Godot.Net.EffectInstance(scene, mb, 1e7f, 1) { FileSpace = Transform3D.Identity, Name = "ShimmerParticles" };
        f.AddChild(particleFx);
        // with a local player in mode 1 the field tests the box around that player every frame: the effect goes where the
        // player stands (the camera stays on it) and the verdict case moves the player
        verdictPlayer = f.ShimmerShown.X == 1 ? LocalPlayer(f) : null;
        particleFx.GlobalPosition = verdictPlayer?.GlobalPosition ?? new Vector3(1234, 56, -789);
    }

    static Player LocalPlayer(Node n)
    {
        if (n is Player p) return p;
        foreach (var c in n.GetChildren())
            if (LocalPlayer(c) is { } found) return found;
        return null;
    }

    // the player at (or far above) a particle system's centre: the local player itself where the field tests the box around
    // it each frame (mode 1 with a player), the box put there where nothing else does; read a few frames later
    void PlayerAt(Vector3 at)
    {
        if (verdictPlayer == null) { ShimmerPass.Near(at, 600, 450); return; }
        verdictPlayer.GlobalPosition = at;
        verdictPlayer.Velocity = Vector3.Zero;
    }

    // the near test's instance parameters of each spawned system as last read, and their changes over the frames: with the
    // player and the near box unchanged a system's verdict does not change, so more than one write per system is an engine
    // call per system per frame for nothing (a moving system's centre moves every frame)
    static readonly StringName[] NearParams = { "shimmer_centre", "shimmer_outside" };
    readonly Dictionary<MultiMeshInstance3D, Vector3> paramsShown = new();
    readonly HashSet<MultiMeshInstance3D> paramSystems = new();
    int paramChanges;

    void WatchParams()
    {
        if (particleFx == null) return;
        var stack = new Stack<Node>();
        stack.Push(particleFx);
        while (stack.Count > 0)
        {
            var n = stack.Pop();
            foreach (var c in n.GetChildren()) stack.Push(c);
            if (n is not MultiMeshInstance3D m || (m.Layers & Field.ShimmerLayer) == 0) continue;
            paramSystems.Add(m);
            var v0 = m.GetInstanceShaderParameter(NearParams[0]);
            var v1 = m.GetInstanceShaderParameter(NearParams[1]);
            var now = new Vector3(v0.VariantType == Variant.Type.Vector3 ? v0.AsVector3().Length() : 0, v1.VariantType == Variant.Type.Float ? v1.AsSingle() : 0, 0);
            if (paramsShown.TryGetValue(m, out var was) && now != was) paramChanges++;
            paramsShown[m] = now;
        }
    }

    ShimmerWatch verdictWatch;
    Player verdictPlayer;
    Vector3 verdictPlayerWas;
    bool verdictEntered, verdictNearDrawn, verdictFarDrawn;
    float verdictNear, verdictFar;
    int verdictBefore;

    static float Outside(MultiMeshInstance3D m) => m.GetInstanceShaderParameter("shimmer_outside") is { VariantType: Variant.Type.Float } v ? v.AsSingle() : -1;

    void CentreStep(Field f)
    {
        ++wait;
        if (wait < 30) { WatchParams(); return; }
        if (wait > 30) { VerdictStep(f); return; }
        int live = 0, inside = 0, spawned = 0;
        if (particleFx != null)
        {
            var stack = new Stack<Node>();
            stack.Push(particleFx);
            while (stack.Count > 0)
            {
                var n = stack.Pop();
                foreach (var c in n.GetChildren()) stack.Push(c);
                if (n is MultiMeshInstance3D m && (m.Layers & Field.ShimmerLayer) != 0) { shimmerParts.Add(m); spawned++; }
            }
            if (spawned == 0) fails.Add($"effect {ParticleEffect}: no shimmer particle system");
        }
        if (paramChanges > paramSystems.Count) fails.Add($"the near test's instance parameters set {paramChanges} times over {wait - 1} frames for {paramSystems.Count} systems, the player and the box unchanged");
        foreach (var p in shimmerParts)
        {
            if (!IsInstanceValid(p) || !p.IsVisibleInTree() || p.Multimesh.VisibleInstanceCount <= 0) continue;
            var w = p.GetNodeOrNull<ShimmerWatch>("ShimmerWatch");
            if (w == null) continue;   // a draw without its notifier failed at load
            live++;
            var box = p.GlobalTransform * p.Multimesh.CustomAabb;
            if (w.HasCentre && box.Grow(1f).HasPoint(w.Centre)) { inside++; verdictWatch ??= w; }
            else if (fails.Count < 10) fails.Add($"{p.GetPath()}: tested centre {(w.HasCentre ? w.Centre.ToString() : "unset")} outside its culling box {box}");
        }
        if (spawned > 0 && live == 0) fails.Add($"effect {ParticleEffect}: its shimmer particles never lived");
        summary += $", {shimmerParts.Count} shimmer particle systems ({spawned} spawned), {inside} of {live} live with their bound centre, near parameters set {paramChanges} times";
        if (verdictWatch == null) { EndCentre(f); return; }
        // the player at the system's centre: the target is drawn and, after the effect's next step, the verdict is near
        verdictBefore = ShimmerPass.Seen;
        verdictWatch.EmitSignal(VisibleOnScreenNotifier3D.SignalName.ScreenEntered);
        verdictEntered = ShimmerPass.Seen > verdictBefore;
        if (verdictPlayer != null) verdictPlayerWas = verdictPlayer.GlobalPosition;
        PlayerAt(verdictWatch.Centre);
    }

    void VerdictStep(Field f)
    {
        var m = verdictWatch.GetParent() as MultiMeshInstance3D;
        if (wait == 33)
        {
            // the player far above it: the target off and the verdict outside
            verdictNear = Outside(m);
            verdictNearDrawn = f.Shimmer.Active;
            PlayerAt(verdictWatch.Centre + new Vector3(0, 100000, 0));
            return;
        }
        if (wait < 36) return;
        verdictFar = Outside(m);
        verdictFarDrawn = f.Shimmer.Active;
        if (verdictEntered) verdictWatch.EmitSignal(VisibleOnScreenNotifier3D.SignalName.ScreenExited);
        if (f.Shimmer.Enabled && (!verdictNearDrawn || verdictFarDrawn) || verdictNear != 0 || verdictFar != 1)
            fails.Add($"a shimmer particle system with the player at its centre: target drawn {verdictNearDrawn}, shimmer_outside {verdictNear} (want 0); far above it: drawn {verdictFarDrawn}, shimmer_outside {verdictFar} (want 1)");
        summary += $", the {(verdictPlayer != null ? "local player" : "box")} at a system's centre drawn {verdictNearDrawn} outside {verdictNear}, far drawn {verdictFarDrawn} outside {verdictFar}";
        EndCentre(f);
    }

    void EndCentre(Field f)
    {
        if (verdictPlayer != null && verdictWatch != null) PlayerAt(verdictPlayerWas);
        ShimmerPass.NearTest = f.ShimmerShown.X == 1;
        particleFx?.QueueFree();
        step = 0;
        if (sweep) Sweep(f);
        Trigger(f);
    }

    void Trigger(Field f)
    {
        if (trigger >= 0)
        {
            hiddenAtLoad = HiddenShimmer();
            if (f.Triggers?.MeshShown(trigger) != true) fails.Add($"trigger mesh {trigger} is not a shown drawn mesh at load");
            else { f.Triggers.Apply(new Maple2.PacketLib.Tools.ByteReader(Packet(trigger, false))); step = 1; wait = 0; return; }
        }
        Finish();
    }

    /// <summary>The one NPC model with a shimmer mesh (its bone-held PolyMesh): built as NpcLayer builds it, the mesh is a
    /// shimmer draw (only the shimmer layer, the shimmer shader, a notifier), and its model is not baked (it keeps the skeleton route,
    /// which moves the haze with its bone).</summary>
    void NpcShimmer(Field f)
    {
        const string entry = "21/21430201/21430201_m_bluelapenta.nif";
        if (!f.Packs.Exists(Ms2Godot.Net.NpcLayer.NpcArchive, entry)) { fails.Add($"npc model {entry} not in the data"); return; }
        var mb = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), f.Packs);
        var md = mb.LoadModel(Ms2Godot.Net.NpcLayer.NpcArchive, entry);
        var node = mb.Build(md, "NpcShimmer");
        AddChild(node);
        int found = 0;
        for (int i = 0; i < md.Meshes.Count; i++)
        {
            if (!md.Meshes[i].Shimmer) continue;
            var mi = node.FindChild(ModelBuilder.MeshNodeName(md.Meshes[i]), true, false) as MeshInstance3D;
            bool shader = false;
            if (mi != null) foreach (var m in Materials(mi)) shader |= IsShimmer(m);
            if (mi == null || mi.Layers != Field.ShimmerLayer || !shader || mi.GetNodeOrNull<VisibleOnScreenNotifier3D>("ShimmerWatch") == null)
                fails.Add($"npc shimmer mesh {md.Meshes[i].Name}: layers {mi?.Layers:x}, shimmer shader {shader}, notifier {mi?.GetNodeOrNull("ShimmerWatch") != null}");
            found++;
        }
        if (found == 0) fails.Add($"npc model {entry}: no shimmer mesh");
        var refused = AnimBake.Compute(md, System.Array.Empty<(int, KfAnimation, int)>()).Refused;
        if (refused == null) fails.Add("npc shimmer model: baked, its bone-held haze would stop moving");
        node.QueueFree();
    }

    /// <summary>--sweep 1: every effect and every map and NPC model in the data whose file holds "shimmer", built as the game
    /// builds it: each draw on the shimmer layer has only it, the shimmer shader and a notifier, no other draw has the shader,
    /// and a file with a shimmer mesh or shimmer particle system builds at least one shimmer draw (a mesh-particle master's
    /// clones come with live particles, so those are counted, not built).</summary>
    void Sweep(Field f)
    {
        var mb = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), f.Packs);
        var needle = System.Text.Encoding.ASCII.GetBytes("shimmer");
        int files = 0, draws = 0, empty = 0, masters = 0, before = fails.Count;
        foreach (var arc in new[] { "Resource/Model/Effect", "Resource/Model/Map", "Resource/Model/Npc" })
            foreach (var name in f.Packs.List(arc))
            {
                if (!name.EndsWith(".nif", System.StringComparison.OrdinalIgnoreCase)) continue;
                var bytes = f.Packs.Read(arc, name);
                if (!HasText(bytes, needle)) continue;
                files++;
                Node3D built;
                bool want;
                try
                {
                    var nif = Ms2.Formats.Nif.NifFile.Load(mb.Spec, bytes);
                    if (arc.EndsWith("Effect"))
                    {
                        var sc = EffectScene.Load(nif);
                        // a mesh-particle system's master meshes draw only as clones of live particles (DrawClones)
                        want = sc.Meshes.Exists(m => m.Mesh?.Shimmer == true && !m.Master) || sc.Systems.Exists(d => !d.MeshParticles && d.Material?.Mesh?.Shimmer == true);
                        if (!want && sc.Meshes.Exists(m => m.Mesh?.Shimmer == true && m.Master)) masters++;
                        built = new Ms2Godot.Net.EffectInstance(sc, mb, 1e7f, 1) { FileSpace = Transform3D.Identity };
                    }
                    else
                    {
                        var md = ModelData.Load(nif);
                        want = md.Meshes.Exists(m => m.Shimmer);
                        built = mb.Build(md, "Sweep");
                    }
                }
                catch (System.Exception e) { if (fails.Count < before + 20) fails.Add($"sweep {name}: {e.Message}"); continue; }
                AddChild(built);
                int on = 0;
                var stack = new Stack<Node>();
                stack.Push(built);
                while (stack.Count > 0)
                {
                    var n = stack.Pop();
                    foreach (var c in n.GetChildren()) stack.Push(c);
                    if (n is not GeometryInstance3D g) continue;
                    bool onLayer = (g.Layers & Field.ShimmerLayer) != 0, shader = false;
                    foreach (var m in Materials(g)) shader |= IsShimmer(m);
                    if (onLayer) on++;
                    bool bad = onLayer ? g.Layers != Field.ShimmerLayer || !shader || g.GetNodeOrNull("ShimmerWatch") == null : shader;
                    if (bad && fails.Count < before + 20) fails.Add($"sweep {name} {n.Name}: layers {g.Layers:x}, shimmer shader {shader}");
                }
                draws += on;
                if (want && on == 0) { empty++; if (fails.Count < before + 20) fails.Add($"sweep {name}: a shimmer mesh or system, no shimmer draw"); }
                RemoveChild(built);
                built.Free();
            }
        summary += $", sweep {files} files {draws} shimmer draws {empty} without one, {masters} with shimmer only on mesh-particle masters";
    }

    static bool HasText(byte[] b, byte[] n)
    {
        for (int i = 0; i + n.Length <= b.Length; i++)
        {
            int j = 0;
            while (j < n.Length && (b[i + j] | 0x20) == n[j]) j++;
            if (j == n.Length) return true;
        }
        return false;
    }

    // the shimmer instances a TriggerFade.Switch left hidden (the headless renderer keeps no instance transforms)
    int HiddenShimmer()
    {
        int n = 0;
        foreach (var mm in shimmerMms)
            for (int i = 0; i < mm.InstanceCount; i++)
                if (TriggerFade.Hidden(mm, i)) n++;
        return n;
    }

    /// <summary>TriggerObjects.Read: type 3, one mesh event (id, show, flag, fade 0, model name empty, skin scale).</summary>
    static byte[] Packet(int id, bool show)
    {
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write(TriggerObjects.Update);
        w.Write(id);
        w.Write(show);
        w.Write((byte)0);
        w.Write(0);
        w.Write((short)0);
        w.Write(1f);
        return ms.ToArray();
    }

    // a zero-length fade ends on the fader's next tick; a few frames for it
    void HideStep(Field f)
    {
        if (++wait < 5) return;
        wait = 0;
        if (step == 1)
        {
            hiddenAfterHide = HiddenShimmer();
            if (f.Triggers.MeshShown(trigger) != false) fails.Add($"trigger mesh {trigger} still shown after the hide");
            if (hiddenAfterHide <= hiddenAtLoad) fails.Add($"hide: {hiddenAfterHide} hidden shimmer instances, {hiddenAtLoad} at load: the haze stayed");
            f.Triggers.Apply(new Maple2.PacketLib.Tools.ByteReader(Packet(trigger, true)));
            step = 2;
            return;
        }
        int back = HiddenShimmer();
        if (f.Triggers.MeshShown(trigger) != true) fails.Add($"trigger mesh {trigger} not shown after the show");
        if (back != hiddenAtLoad) fails.Add($"show: {back} hidden shimmer instances, {hiddenAtLoad} at load");
        summary += $", trigger {trigger} hidden shimmer instances load {hiddenAtLoad} hide {hiddenAfterHide} show {back}";
        Finish();
    }

    void Finish()
    {
        foreach (var e in fails) GD.PrintErr("FAIL " + e);
        GD.Print($"{summary}: {(fails.Count == 0 ? "ok" : "FAIL")}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}

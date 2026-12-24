using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// A mesh record's second byte (TriggerObjectMesh::vfunc_2, triggeractioncli.cpp:643-686) on 02000290, whose
/// water draws in a MultiMesh, and 02000386, 02000388 and 02020200, whose marks and cases are animated props with particle
/// systems (a data set has not every one), and 61000008, whose stones draw in three batches and are partly loaded hidden.
/// <list type="number">
/// <item>Records with each entity's MinimapInVisible there (what the community servers send) stop nothing.</item>
/// <item>Records with the original's 0 stop every dynamic mesh at time 0: its material controllers held (frozen_time 0), its
/// player paused, its particles not run, drawn where it was; one draw per batch and no other copy left in it.</item>
/// <item>A 1 starts them again, a fade copies the stopped material, and a hide with 0 followed by a show with 1 runs.</item>
/// </list>
/// MS2_CHECK_FIELD picks another field.
/// </summary>
public partial class TriggerMeshAnimationCheck : Node
{
    sealed class Draw { public FieldBuilder.FadeDraw D; public MultiMesh Batch; public Transform3D Rest; }

    readonly List<string> fails = new();
    FieldTriggers triggers;
    FieldProps props;
    FieldBuilder fb;
    FieldMap map;
    Dictionary<FieldEntity, Node3D> particles;
    readonly List<(int Id, FieldEntity E)> all = new(), animated = new();
    readonly Dictionary<int, List<Draw>> draws = new();
    int checks;

    public override void _Ready()
    {
        try
        {
            var packs = PackSet.Shared(Settings.DataDir);
            var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
            var ids = int.TryParse(System.Environment.GetEnvironmentVariable("MS2_CHECK_FIELD"), out int one) ? new[] { one } : new[] { 2000290, 2000386, 2000388, 2020200, 61000008 };
            foreach (int id in ids)
                if (FieldData.FindById(packs, id) is { } fd) Field(packs, builder, fd);
                else GD.Print($"trigger mesh animation check: {id}: SKIPPED, this data has no such field");
            if (ids.Length > 1) Is(propCount > 0 && particleCount > 0 && copyCount > 0, $"{copyCount} batch copies, {propCount} props, {particleCount} particle systems: one form is not covered");
        }
        catch (Exception e) { fails.Add(e.ToString()); }
        GD.Print($"trigger mesh animation check: {checks} checks, {(fails.Count == 0 ? "OK" : "FAIL\n  " + string.Join("\n  ", fails.Take(40)))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    int copyCount, propCount, particleCount;

    void Field(PackSet packs, ModelBuilder builder, FieldData fd)
    {
        all.Clear(); animated.Clear(); draws.Clear();
        map = FieldMap.Load(packs, new FlatLibrary(packs), fd.XBlock);
        props = new FieldProps(builder);
        fb = new FieldBuilder(packs, AssetIndex.For(packs), builder) { DrawsInstance = props.TakesModel };
        foreach (var _ in fb.BuildSteps(map)) { }
        AddChild(fb.World);
        // each draw's place, read before FieldTriggers hides the meshes the map loads hidden
        var rest = new Dictionary<(MultiMesh, int), Transform3D>();
        foreach (var list in fb.TriggerFadeDraws.Values)
            foreach (var d in list) rest[(d.Mm, d.Index)] = InstanceRows.Transform(d.Mm, d.Index);
        triggers = new FieldTriggers(map.Entities, fb.TriggerMeshDraws, fb.TriggerColliders, fb.TriggerFadeDraws)
        {
            Still = new TriggerMeshAnimation(fb.AnimatedTriggerDraws, fb.AlphaEntries, m => builder.BuildMesh(m, skin: false, instanceColor: true)),
        };
        triggers.UseProps(props, fb.DrawnElsewhere);
        props.Entities.AddRange(fb.DrawnElsewhere);
        AddChild(props.Build());
        particles = new();
        AddChild(FieldEffects.BuildParticles(builder, fb.ParticleEntities, new List<string>(), particles));
        triggers.BindParticles(particles);
        foreach (var e in map.Entities)
        {
            if (TriggerObjects.KindOf(e.HasMixin) is not TriggerObjectKind.Mesh) continue;
            int id = (int)e.Number("TriggerObjectID");
            all.Add((id, e));
            if (!FieldBuilder.IsAnimatedTrigger(e)) continue;
            var own = new List<Draw>();
            if (fb.TriggerFadeDraws.TryGetValue(e, out var list))
                foreach (var d in list)
                    if (d.Mesh.HasOwnControllers) own.Add(new Draw { D = d, Batch = d.Mm, Rest = rest[(d.Mm, d.Index)] });
            bool prop = props.NodeOf(e) != null && props.MeshesOf(e).Count > 0;
            if (own.Count == 0 && !prop && !particles.ContainsKey(e)) continue;
            draws[id] = own;
            animated.Add((id, e));
        }
        string name = fd.XBlock;
        copyCount += draws.Values.Sum(d => d.Count);
        propCount += animated.Count(a => props.NodeOf(a.E) != null);
        particleCount += animated.Count(a => particles.ContainsKey(a.E));
        GD.Print($"trigger mesh animation check: {name}: {all.Count} trigger meshes, {animated.Count} dynamic ones that animate themselves, " +
                 $"{animated.Count(a => FieldBuilder.IsFadeTarget(a.E))} of them camera fade targets, {draws.Values.Sum(d => d.Count)} batch copies, " +
                 $"{animated.Count(a => props.NodeOf(a.E) != null)} props, {animated.Count(a => particles.ContainsKey(a.E))} with particles, {animated.Count(a => !a.E.Bool("IsVisible", true))} loaded hidden");
        Is(animated.Count > 0, $"{name}: no dynamic trigger mesh with its own animation");

        Send(all, (_, e) => (true, e.Bool("MinimapInVisible") ? (byte)1 : (byte)0), 0);
        Step(0.016f); Step(0.016f);   // the ones loaded hidden are shown now
        State($"{name}: map values", false);
        Is(triggers.Still.StoppedBatches == 0, $"{name}: map values made stopped draws");
        Is(!triggers.MeshFlags.Animates, $"{name}: map values read as the animation flag");

        // a server that offers the seamless switch: its first records stop the meshes, on a field that cannot show the flag too
        triggers.MeshFlags.From(ExtensionSet.Of(ServerExtension.SeamlessChannel));
        Send(all.Where(a => !a.E.Bool("MinimapInVisible")).ToList(), (_, _) => (true, 0), 0);
        foreach (var (id, e) in animated)
            if (!e.Bool("MinimapInVisible")) Is(triggers.MeshStopped(id) == true, $"{name}: {id} runs on a server that sends the flag");
        Send(all, (_, _) => (true, 0), 0);
        State($"{name}: flag 0", true);
        int batches = draws.Values.SelectMany(d => d).Select(d => d.Batch).Distinct().Count();
        Is(triggers.Still.StoppedBatches == batches, $"{name}: {triggers.Still.StoppedBatches} stopped draws for {batches} batches");
        // the groups of one built mesh share its stopped copy
        int built = draws.Values.SelectMany(d => d).Select(d => d.Batch.Mesh).Distinct().Count(), held = draws.Values.SelectMany(d => d).Select(d => d.D.Mm.Mesh).Distinct().Count();
        Is(held == built, $"{name}: {held} stopped meshes for {built} drawn ones");
        GD.Print($"trigger mesh animation check: {name}: {batches} batches, {built} meshes, {held} stopped meshes");

        Send(all, (_, _) => (true, 1), 0);
        State($"{name}: flag 1", false);

        // only these: a static mesh's fading copies stand at time 0 with either flag
        Send(animated, (_, _) => (true, 0), 0);
        Send(animated, (_, _) => (false, 0), 10);
        Step(0.5f);
        Copies($"{name}: hide half");
        Step(0.6f);
        Hidden($"{name}: hidden");
        Send(animated, (_, _) => (true, 0), 10);
        Step(0.5f);
        Copies($"{name}: show half");
        Step(0.6f);
        State($"{name}: shown again, flag 0", true);

        Send(all, (_, _) => (false, 0), 0); Step(0.016f); Step(0.016f);
        Send(all, (_, _) => (true, 1), 0); Step(0.016f); Step(0.016f);
        State($"{name}: shown again, flag 1", false);

        Send(all, (_, _) => (true, 1), 0);
        State($"{name}: a second flag 1", false);

        // the field stays for another channel: a stopped mesh does not move before the new records, and a server that sends the
        // map's value starts it again
        Send(all, (_, _) => (true, 0), 0);
        triggers.ResetToLoad();
        Is(animated.All(a => triggers.MeshStopped(a.Id) == true), $"{name}: the channel change started a mesh before its record");
        triggers.MeshFlags.From(ExtensionSet.Empty);
        Send(all, (_, e) => (true, e.Bool("MinimapInVisible") ? (byte)1 : (byte)0), 0);
        Step(0.016f); Step(0.016f);   // the change hid the ones loaded hidden again
        State($"{name}: map values after the flag", false);
        fb.World.QueueFree();
        props = null;
    }

    void Is(bool ok, string what) { checks++; if (!ok) fails.Add(what); }

    static float Held(Material m) =>
        m is ShaderMaterial sm && sm.GetShaderParameter(ShaderParam.FrozenTime) is { VariantType: Variant.Type.Float } v ? (float)v : -1f;

    static bool Zero(in Transform3D xf) => xf.Basis.X == Vector3.Zero && xf.Basis.Y == Vector3.Zero && xf.Basis.Z == Vector3.Zero;

    void State(string what, bool stopped)
    {
        float want = stopped ? 0f : -1f;
        foreach (var (id, e) in animated)
        {
            Is(triggers.MeshStopped(id) == stopped, $"{what}: {id} ({e.ModelName}) stopped {triggers.MeshStopped(id)}");
            foreach (var d in draws[id])
            {
                Is((d.D.Mm != d.Batch) == stopped, $"{what}: {id} drawn by the {(d.D.Mm == d.Batch ? "batch" : "stopped draw")}");
                Is(Held(d.D.Mm.Mesh.SurfaceGetMaterial(0)) == want, $"{what}: {id} mesh {d.D.Mesh.Name} held at {Held(d.D.Mm.Mesh.SurfaceGetMaterial(0))}");
                Is(InstanceRows.Transform(d.D.Mm, d.D.Index).IsEqualApprox(d.Rest), $"{what}: {id} not drawn at its place");
                if (stopped) Is(Zero(InstanceRows.Transform(d.Batch, d.D.Index)), $"{what}: {id} left in its batch too");
                var nodes = fb.World.FindChildren("*", "MultiMeshInstance3D", true, false).OfType<MultiMeshInstance3D>().Where(n => n.Multimesh == d.D.Mm).ToList();
                int wanted = fb.AnimatedTriggerDraws.TryGetValue(d.Batch, out var src) ? src.Count : 0;
                Is(wanted > 0 && nodes.Count(n => !n.Name.ToString().Contains("_shadow")) == wanted, $"{what}: {id} has {nodes.Count} nodes for {wanted}");
                foreach (var n in nodes)
                    if (n.MaterialOverride != null && !n.Name.ToString().Contains("_shadow")) Is(Held(n.MaterialOverride) == want, $"{what}: {id} node {n.Name} held at {Held(n.MaterialOverride)}");
            }
            if (props.NodeOf(e) is { } node)
            {
                var player = node.GetNode<AnimationPlayer>("Model/AnimationPlayer");
                Is(node.Visible, $"{what}: {id} prop hidden");
                if (player.HasAnimation("ctrl"))
                {
                    Is(player.IsPlaying() == !stopped, $"{what}: {id} player playing {player.IsPlaying()}");
                    if (stopped) Is(player.CurrentAnimationPosition < 1e-6, $"{what}: {id} player at {player.CurrentAnimationPosition}");
                }
                foreach (var pm in props.MeshesOf(e))
                {
                    if (!pm.Mesh.HasOwnControllers) continue;
                    Is(Held(pm.Node.Mesh.SurfaceGetMaterial(0)) == want, $"{what}: {id} prop mesh {pm.Mesh.Name} held at {Held(pm.Node.Mesh.SurfaceGetMaterial(0))}");
                    if (ModelBuilder.GlowTwinOf(pm.Node) is { } g) Is(Held(g.MaterialOverride) == want, $"{what}: {id} glow of {pm.Mesh.Name} held at {Held(g.MaterialOverride)}");
                }
            }
            if (particles.TryGetValue(e, out var fx))
            {
                Is(fx.Visible, $"{what}: {id} particles hidden");
                Is((fx.ProcessMode == ProcessModeEnum.Disabled) == stopped, $"{what}: {id} particles process {fx.ProcessMode}");
            }
        }
    }

    // the running fade's copies stand at time 0 too
    void Copies(string what)
    {
        int n = 0;
        foreach (var node in fb.World.FindChildren(TriggerFade.CopyName + "*", "MultiMeshInstance3D", true, false).OfType<MultiMeshInstance3D>())
        {
            if (node.IsQueuedForDeletion()) continue;   // an earlier fade's
            if (Held(node.MaterialOverride) == 0f) n++;
        }
        int want = draws.Values.Sum(d => d.Count);
        Is(n == want, $"{what}: {n} of {want} fading copies held at time 0");
        foreach (var (id, e) in animated)
            foreach (var pm in props.MeshesOf(e))
                if (pm.Mesh.HasOwnControllers) Is(Held(pm.Node.MaterialOverride) == 0f, $"{what}: {id} fading prop mesh {pm.Mesh.Name} held at {Held(pm.Node.MaterialOverride)}");
    }

    void Hidden(string what)
    {
        foreach (var (id, e) in animated)
        {
            foreach (var d in draws[id])
                Is(Zero(InstanceRows.Transform(d.D.Mm, d.D.Index)) && Zero(InstanceRows.Transform(d.Batch, d.D.Index)), $"{what}: {id} still drawn");
            if (props.NodeOf(e) is { } node) Is(!node.Visible, $"{what}: {id} prop shown");
            if (particles.TryGetValue(e, out var fx)) Is(!fx.Visible, $"{what}: {id} particles shown");
        }
    }

    void Step(float dt) => triggers.Fader._Process(dt);

    void Send(List<(int Id, FieldEntity E)> list, Func<int, FieldEntity, (bool Show, byte Flag)> of, int fade)
    {
        // type 2 (the field entry's states): count, then id, show, flag, fade, model name (empty), skin scale
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write(TriggerObjects.Load);
        w.Write(list.Count);
        foreach (var (id, e) in list)
        {
            var (show, flag) = of(id, e);
            w.Write(id); w.Write(show); w.Write(flag); w.Write(fade); w.Write((short)0); w.Write(1f);
        }
        triggers.Apply(new Maple2.PacketLib.Tools.ByteReader(ms.ToArray()));
    }
}

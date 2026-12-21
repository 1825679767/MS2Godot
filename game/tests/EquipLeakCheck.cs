using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2Godot.Movement;
using Ms2Godot.Net;

namespace Ms2Godot.Tests;

/// <summary>
/// Leak check (res://tests/equip_leak_check.tscn): what an equip / unequip and a despawn leave behind. Every count is taken
/// after a managed collection (GC.Collect + pending finalizers) and a few frames, so a resource only the collector still holds
/// is not counted as kept; the character alpha sort's list drops freed meshes when a frame draws, which a headless run never
/// does, so the count runs its pass first.
/// <list type="bullet">
/// <item>a worn body takes off and puts on an outfit (the idle-effect staff 15200152, a coat, the kfm pilot helmet, the moon rabbit
/// cape with its idle swoosh, the toy tube) Cycles times (Reapply, the put-on / put-off path): the engine's node and object counts
/// and the live managed wrappers are back where they were; a warm put-on / put-off pair allocates under AllocKb, and a warm
/// put-on reads no effect nif model again (EffectNif.ModelsRead: the staff's and the cape's idle nifs come from the cache);</item>
/// <item>the same body dressed again with Apply Cycles times, half of them bare: the counts are back too, and the bare body shows
/// the body meshes a fresh bare body shows (the coat's hidden ones come back);</item>
/// <item>a kfm weapon (the first fishing rod's held model, with its End_Point01 bone) put off with Reapply and taken off by an
/// Apply over it: in that same frame the body has no kfm weapon in the slot (the queued model is still valid and in the tree,
/// so a glow, effect point or fishing line asked for then would hang on it);</item>
/// <item>Bodies worn bodies are built, dressed and freed, and Bodies worn remote PCs are made and freed the way the field drops a
/// player (RemotePc.Free): the counts are back at the start.</item>
/// </list>
/// On a fail it prints the kinds that grew (node class and name with its digits taken out, wrapper types); MS2_LEAK_VERBOSE=1
/// prints them on a pass too. Needs MS2_DATA and MS2_NIFXML (or local.cfg). Quits with 0 when it holds, else 1.
/// </summary>
public partial class EquipLeakCheck : Node
{
    static readonly (int Id, EquipSlot Slot)[] Outfit =
    {
        (15200152, EquipSlot.RH),   // Eternal Staff of Potency: idle particle effect
        (12200368, EquipSlot.CL),
        (11300136, EquipSlot.CP),   // pilot helmet: kfm model with its own skeleton
        (11850165, EquipSlot.MT),   // moon rabbit cape: slot 1 idle swoosh
        (11050025, EquipSlot.FH),   // toy tube: Point01 attach
    };
    const int Cycles = 20;
    const int Bodies = 10;
    /// <summary>The ceiling of a warm put-off / put-on of the outfit, about 15% over the most measured (936-985 KB; 2202-2264 KB
    /// while EffectNif.Build read the effect nif's model per instance, the cape's idle nif effect 1.3-1.7 MB of it).</summary>
    const long AllocKb = 1100;
    static readonly StringName EndPoint = "End_Point01";
    static readonly bool Verbose = OS.GetEnvironment("MS2_LEAK_VERBOSE") == "1";

    PackSet packs;
    ModelBuilder mb;
    ModelData md;
    EquipApplier applier;
    readonly NxController.FaceGrids faceGrids = new();

    static EquipItem[] Worn(bool on) => on ? Outfit.Select(o => new EquipItem { Id = o.Id, Uid = o.Id, Slot = o.Slot }).ToArray() : Array.Empty<EquipItem>();

    public override async void _Ready()
    {
        var fails = new List<string>();
        try
        {
            packs = PackSet.Shared(Settings.DataDir);
            mb = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
            md = mb.LoadModel("male/m_body.nif");
            applier = new EquipApplier(packs, mb);
            await Swap(fails);
            await Redress(fails);
            await KfmWeapon(fails);
            await Despawn(fails);
            await DespawnRemotes(fails);
        }
        catch (Exception e) { fails.Add(e.ToString()); }
        GD.Print($"equip leak: {(fails.Count == 0 ? "ok" : "FAIL\n  " + string.Join("\n  ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    Node3D Dressed(Vector3 at)
    {
        var v = mb.Build(md, "Male"); v.Position = at; AddChild(v);
        applier.Apply(v, md, 0, Worn(true));
        return v;
    }

    async System.Threading.Tasks.Task Swap(List<string> fails)
    {
        var v = Dressed(Vector3.Zero);
        for (int i = 0; i < 2; i++) { applier.Reapply(v, Worn(false)); await Frames(2); applier.Reapply(v, Worn(true)); await Frames(2); }   // warm the caches
        int modelsRead = Ui.EffectNif.ModelsRead;
        long bytes = GC.GetAllocatedBytesForCurrentThread();
        applier.Reapply(v, Worn(false)); applier.Reapply(v, Worn(true));
        bytes = GC.GetAllocatedBytesForCurrentThread() - bytes;
        GD.Print($"equip leak: a warm put-off / put-on of {Outfit.Length} items allocates {bytes / 1024} KB");
        if (bytes > AllocKb * 1024) fails.Add($"a warm put-off / put-on allocates {bytes / 1024} KB (over {AllocKb} KB)");
        foreach (var one in Worn(true))
        {
            applier.Reapply(v, new[] { one }); applier.Reapply(v, Worn(false));
            long b1 = GC.GetAllocatedBytesForCurrentThread();
            applier.Reapply(v, new[] { one });
            long b2 = GC.GetAllocatedBytesForCurrentThread();
            applier.Reapply(v, Worn(false));
            long b3 = GC.GetAllocatedBytesForCurrentThread();
            GD.Print($"equip leak:   {one.Id} {one.Slot}: put-on {(b2 - b1) / 1024} KB, put-off {(b3 - b2) / 1024} KB");
        }
        applier.Reapply(v, Worn(true));
        // counted undressed: a timed idle part (the cape's swoosh) frees itself after its time, so a dressed count would hang on
        // how long the collections took
        applier.Reapply(v, Worn(false));
        var a = await Take();
        long ticks = 0;
        for (int i = 0; i < Cycles; i++)
        {
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            applier.Reapply(v, Worn(true));
            ticks += System.Diagnostics.Stopwatch.GetTimestamp() - t0;
            await Frames(2); applier.Reapply(v, Worn(false)); await Frames(2);
        }
        GD.Print($"equip leak: outfit put-on {ticks * 1000.0 / System.Diagnostics.Stopwatch.Frequency / Cycles:F2} ms (mean of {Cycles})");
        if (Ui.EffectNif.ModelsRead != modelsRead) fails.Add($"warm put-ons read {Ui.EffectNif.ModelsRead - modelsRead} effect nif models again");
        var b = await Take();
        Compare($"put off / on x{Cycles}", a, b, fails);
        v.Free();
        await Frames(2);
    }

    async System.Threading.Tasks.Task KfmWeapon(List<string> fails)
    {
        var row = Ms2.Ui.FishingRods.Load(packs).All.OrderBy(r => r.Code).Select(r => FieldFishingModels.Row(packs, r.Code))
            .FirstOrDefault(r => r?.HeldItemId > 0);
        if (row is not { } held) { fails.Add("kfm weapon: no fishing rod with a held item"); return; }
        var rod = new[] { new EquipItem { Id = held.HeldItemId, Uid = held.HeldItemId, Slot = held.HeldSlot } };
        GD.Print($"equip leak: kfm weapon {held.HeldItemId} {held.HeldSlot}");
        var v = mb.Build(md, "Male"); v.Position = new Vector3(900, 0, 0); AddChild(v);
        applier.Apply(v, md, 0, rod);
        if (!EquipApplier.KfmWeaponBone(v, held.HeldSlot, EndPoint, out _, out _)) fails.Add($"kfm weapon {held.HeldItemId}: no {EndPoint} worn");
        else
        {
            applier.Reapply(v, Worn(false));
            if (EquipApplier.KfmWeaponBone(v, held.HeldSlot, EndPoint, out _, out _))
                fails.Add($"kfm weapon {held.HeldItemId}: put off, still the body's {held.HeldSlot} kfm weapon in the same frame");
            await Frames(2);
            applier.Reapply(v, rod);
            applier.Apply(v, md, 0, Worn(false));
            if (EquipApplier.KfmWeaponBone(v, held.HeldSlot, EndPoint, out _, out _))
                fails.Add($"kfm weapon {held.HeldItemId}: dressed again bare, still the body's {held.HeldSlot} kfm weapon in the same frame");
        }
        v.Free();
        await Frames(2);
    }

    static string Shown(Node3D v) =>
        string.Join(" ", v.GetNode<Skeleton3D>("Model/" + ModelBuilder.SkeletonName).GetChildren().OfType<MeshInstance3D>()
            .Where(n => !n.IsQueuedForDeletion() && !n.Name.ToString().StartsWith("old_")).Select(n => $"{n.Name}:{(n.Visible ? 1 : 0)}").Order());

    async System.Threading.Tasks.Task Redress(List<string> fails)
    {
        var bare = mb.Build(md, "Male"); AddChild(bare);
        applier.Apply(bare, md, 0, Worn(false));
        var v = Dressed(new Vector3(300, 0, 0));
        for (int i = 0; i < 2; i++) { applier.Apply(v, md, 0, Worn(i % 2 == 0)); await Frames(2); }
        var a = await Take();   // counted bare, as Swap
        for (int i = 0; i < Cycles; i++)
        {
            applier.Apply(v, md, 0, Worn(i % 2 == 0));
            await Frames(2);
            if (i % 2 == 1 && Shown(v) != Shown(bare))
            {
                fails.Add($"dressed again bare: the body shows {Shown(v)}, a fresh bare body {Shown(bare)}");
                break;
            }
        }
        var b = await Take();
        Compare($"dressed again x{Cycles}", a, b, fails);
        v.Free(); bare.Free();
        await Frames(2);
    }

    async System.Threading.Tasks.Task Despawn(List<string> fails)
    {
        // one body built, dressed and freed first: the shared caches (nifs, meshes, effect scenes) fill on it
        { var w = Dressed(Vector3.Zero); await Frames(4); w.QueueFree(); await Frames(2); }
        var a = await Take();
        var vs = new List<Node3D>();
        for (int i = 0; i < Bodies; i++) vs.Add(Dressed(new Vector3(i * 200, 0, 0)));
        await Frames(10);
        foreach (var v in vs) v.QueueFree();
        vs.Clear();
        var b = await Take();
        Compare($"despawn x{Bodies}", a, b, fails);
    }

    async System.Threading.Tasks.Task DespawnRemotes(List<string> fails)
    {
        ActionAnims anims = null; AnimationLibrary lib = null;
        RemotePc Make(int i)
        {
            var v = mb.Build(md, "Male");
            applier.Apply(v, md, 0, Worn(true));
            var anim = v.GetNode<AnimationPlayer>("Model/AnimationPlayer");
            if (anims == null) { anims = ActionAnims.Load(packs, mb, md, anim, "male"); lib = anim.GetAnimationLibrary(""); }
            else { anim.RemoveAnimationLibrary(""); anim.AddAnimationLibrary("", lib); }
            var pc = RemotePc.Create($"Pc{i}", v, anim, anims, MoveConfig.SceneGravity, new Vector3(i * 300, 25, 0), 0, faceGrids);
            AddChild(pc.Body);
            return pc;
        }
        { var w = Make(0); await Frames(4); w.Free(); await Frames(2); }
        var a = await Take();
        var pcs = new List<RemotePc>();
        for (int i = 0; i < Bodies; i++) pcs.Add(Make(i));
        await Frames(10);
        foreach (var pc in pcs) pc.Free();
        pcs.Clear();
        var b = await Take();
        Compare($"remote despawn x{Bodies}", a, b, fails);
    }

    async System.Threading.Tasks.Task Frames(int n)
    {
        for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    sealed class Snap
    {
        public long Objects, Nodes, Resources, Orphans;
        public Dictionary<string, int> TreeKinds = new(), Wrappers = new();
    }

    async System.Threading.Tasks.Task<Snap> Take()
    {
        for (int r = 0; r < 3; r++)
        {
            await Frames(3);
            CharacterAlphaSort.Update();   // its list's freed meshes go on a drawn frame
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
        }
        await Frames(3);
        var s = new Snap
        {
            Objects = (long)Performance.GetMonitor(Performance.Monitor.ObjectCount),
            Nodes = (long)Performance.GetMonitor(Performance.Monitor.ObjectNodeCount),
            Resources = (long)Performance.GetMonitor(Performance.Monitor.ObjectResourceCount),
            Orphans = (long)Performance.GetMonitor(Performance.Monitor.ObjectOrphanNodeCount),
        };
        Walk(GetTree().Root, s.TreeKinds);
        WrapperCensus(s.Wrappers);
        return s;
    }

    static readonly Regex Digits = new("[0-9]+", RegexOptions.Compiled);

    static void Walk(Node n, Dictionary<string, int> kinds)
    {
        var k = n.GetClass() + ":" + Digits.Replace(n.Name.ToString(), "#");
        kinds.TryGetValue(k, out var c); kinds[k] = c + 1;
        foreach (var ch in n.GetChildren()) Walk(ch, kinds);
    }

    /// <summary>The live wrappers in GodotSharp's DisposablesTracker by type (read by reflection, as FrameProbe.Census).</summary>
    static void WrapperCensus(Dictionary<string, int> byType)
    {
        var tracker = typeof(GodotObject).Assembly.GetType("Godot.DisposablesTracker");
        const BindingFlags F = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        if (tracker?.GetProperty("GodotObjectInstances", F)?.GetValue(null) is not IDictionary dict) return;
        foreach (DictionaryEntry e in dict)
        {
            var m = e.Key.GetType().GetMethod("TryGetTarget");
            var args = new object[1];
            if (m == null || !(bool)m.Invoke(e.Key, args) || args[0] is not GodotObject o) continue;
            var n = o.GetType().Name;
            byType.TryGetValue(n, out var c); byType[n] = c + 1;
        }
    }

    static IEnumerable<string> Grown(Dictionary<string, int> a, Dictionary<string, int> b) =>
        b.Keys.Union(a.Keys).Select(k => (k, d: b.GetValueOrDefault(k) - a.GetValueOrDefault(k))).Where(x => x.d != 0)
            .OrderByDescending(x => Math.Abs(x.d)).Take(25).Select(x => $"{x.k} {x.d:+#;-#}");

    static void Compare(string what, Snap a, Snap b, List<string> fails)
    {
        long dObj = b.Objects - a.Objects, dNode = b.Nodes - a.Nodes, dRes = b.Resources - a.Resources, dOrph = b.Orphans - a.Orphans;
        int dWrap = b.Wrappers.Values.Sum() - a.Wrappers.Values.Sum();
        bool ok = dObj <= 0 && dNode <= 0 && dRes <= 0 && dOrph <= 0 && dWrap <= 0;
        GD.Print($"equip leak: {what}: objects {a.Objects} -> {b.Objects} ({dObj:+#;-#;0}), nodes {a.Nodes} -> {b.Nodes} ({dNode:+#;-#;0}), " +
            $"resources {dRes:+#;-#;0}, orphans {dOrph:+#;-#;0}, wrappers {dWrap:+#;-#;0}");
        if (!ok || Verbose)
        {
            foreach (var g in Grown(a.TreeKinds, b.TreeKinds)) GD.Print($"  tree {g}");
            foreach (var g in Grown(a.Wrappers, b.Wrappers)) GD.Print($"  wrapper {g}");
        }
        if (!ok) fails.Add($"{what}: objects {dObj:+#;-#;0}, nodes {dNode:+#;-#;0}, resources {dRes:+#;-#;0}, orphans {dOrph:+#;-#;0}, wrappers {dWrap:+#;-#;0}");
    }
}

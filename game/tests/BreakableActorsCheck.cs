using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/breakable_actors.tscn) of the breakable actors (CBreakableObject::SetState with m_bHasAnim,
/// breakableobject.cpp:270-343; FieldNpcs.BreakableActors, world/FieldBreakables) on 02000088_bf, a field of breakable
/// actors whose kfm is a map model.
/// What the player should see: every breakable actor drawn at the load, playing its idle; a broken one (state 3) plays a
/// revive sequence and stays; a hidden one (state 4) fades from view in 500 ms, its shadow gone from the start (FUN_140ae07d0,
/// :755-796); back to idle (state 2) it is drawn again, whole and with its shadow, and its idle starts again; a regen (state 5)
/// in the middle of the fade does the same, one hidden again in the middle of its fade starts it again, and one brought back on
/// the frame it was hidden, before its fade began, is whole. Every actor of the field hidden at once: the starts and the ends
/// are spread over frames (ActorFades.PerFrame), each short, all in the air within a few frames, all gone after the fade, no
/// blended copy or changed mesh left, no work after it. Each breakable with NxCollision stands in a box the pc can't
/// walk into (MakeNxBoxController, breakableobject.cpp:656-705): a ray from above meets it; it goes when broken or hidden
/// and is back at state 2.
/// A broken breakable with a dead effect (reactionEffectXml) plays it once, at its place, with the own pc's object kind
/// (FUN_140ae0a90, breakableobject.cpp); one whose name is no effect ("0") plays nothing.
/// Quits with 0 when it holds, else 1. Needs MS2_DATA and MS2_NIFXML (or local.cfg).
/// </summary>
public partial class BreakableActorsCheck : Node
{
    const string XBlock = "02000088_bf";
    readonly List<string> fails = new();
    FieldNpcs fnpcs;
    BreakableObjects markers;
    FieldBreakables draws;
    Node3D colliders;
    BreakableObjects.Marker target;
    FieldNpcs.TriggerActor actor;
    int frame, hideFrame = -1;
    bool half;
    List<MeshInstance3D> casting;
    Node fades;

    public override void _Ready()
    {
        try { Build(); }
        catch (Exception e) { fails.Add(e.ToString()); }
    }

    void Build()
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        var map = FieldMap.Load(packs, new FlatLibrary(packs), XBlock);
        var fb = new FieldBuilder(packs, AssetIndex.For(packs), builder);
        foreach (var _ in fb.BuildSteps(map)) { }
        AddChild(fb.World);
        var people = new Node3D { Name = "Characters" };
        AddChild(people);
        markers = new BreakableObjects { Pick = _ => 0 };
        markers.AttachField(map.Entities);
        fnpcs = new FieldNpcs(packs, AssetIndex.For(packs), builder);
        fnpcs.PlaceActors(people, map);
        colliders = fb.Colliders;
        draws = new FieldBreakables(markers, fb.BreakableMeshDraws, fb.BreakableFadeDraws, colliders);   // markers attached first
        AddChild(draws.Fader);
        draws.BindActors(fnpcs.BreakableActors);
    }

    sealed class Fx : IRegionSkillEffects
    {
        public readonly List<(string Effect, Xform At, int Kind)> Played = new();
        public bool Has(string effect) => effect != "0";
        public int Spawn(string effect, Xform at, bool always, int randomIndex) => 0;
        public void Insert(string effect, Xform at, bool always, int randomIndex) => Played.Add((effect, at, -1));
        public void Insert(string effect, Xform at, bool always, int randomIndex, int casterKind) => Played.Add((effect, at, casterKind));
        public void FadeOut(int handle, float seconds) { }
    }

    /// <summary>The dead effect of a broken breakable, set on the marker here: this field's name none.</summary>
    void DeadEffect()
    {
        var fx = new Fx();
        // by reflection, so the check also builds against a FieldBreakables without it
        var bind = typeof(FieldBreakables).GetMethod("Bind");
        if (bind == null) { fails.Add("the breakables play no effects"); return; }
        bind.Invoke(draws, new object[] { fx });
        var set = typeof(BreakableObjects.Marker).GetProperty("DeadEffect");
        const string effect = "BG/Common/Sound/Eff_Object_SpringFarm_RockDrop_01.xml";
        set.SetValue(target, effect);
        State(3); State(4); State(2);
        set.SetValue(target, "0");
        State(3); State(2);
        set.SetValue(target, null);
        State(3); State(2);
        var p = target.Position;
        if (fx.Played.Count != 1 || fx.Played[0].Effect != effect || fx.Played[0].Kind != 1 || !fx.Played[0].At.T.Equals(p))
            fails.Add($"{target.Name}: the dead effect played {fx.Played.Count} times ({string.Join("; ", fx.Played)}), want once at {p}, kind 1");
        if (target.Effect != null) fails.Add($"{target.Name}: the dead effect is left to play");
        // a moving one that has turned at its end (moveRoundType 2) plays it turned as well
        var turned = typeof(BreakableObjects.Marker).GetProperty("Rotation");
        var rest = target.Rotation;
        turned.SetValue(target, new Vec3(rest.X, rest.Y, rest.Z + 90));
        fx.Played.Clear();
        set.SetValue(target, effect);
        State(3); State(2);
        set.SetValue(target, null);
        turned.SetValue(target, rest);
        Vec3 X(Xform x) => x.Apply(new Vec3(1, 0, 0)) - x.T;
        Vec3 was = X(target.Entity.Transform), now = fx.Played.Count == 1 ? X(fx.Played[0].At) : default;
        if (Math.Abs(now.X + was.Y) > 1e-4 || Math.Abs(now.Y - was.X) > 1e-4 || Math.Abs(now.Z - was.Z) > 1e-4)
            fails.Add($"{target.Name}: turned by 90 degrees the dead effect's x axis is {now}, the entity's {was}");
    }

    void State(byte state) =>
        markers.Apply(new BreakableUpdate(1, new[] { new BreakableEntry(target.Name, state, 0, 0, 0) }));

    public override void _PhysicsProcess(double delta)
    {
        if (markers == null || fails.Count > 0) { Done(); return; }
        frame++;
        try
        {
            if (frame == 3) Load();
            else if (hideFrame > 0 && frame == hideFrame + 6)
            {
                if (!actor.Visible) fails.Add($"{target.Name}: hidden at once by state 4, before the 500 ms fade ran");
                Fading("0.1 s after state 4");
            }
            else if (hideFrame > 0 && frame == hideFrame + 60) { Back(); State(4); }
            else if (hideFrame > 0 && frame == hideFrame + 70)
            {
                Fading("faded again");
                half = true;
                State(5);
                Whole("state 5 in the middle of the fade");
            }
            else if (hideFrame > 0 && frame == hideFrame + 120)
            {
                Whole("0.8 s after that state 5");
                All();
            }
            else if (hideFrame > 0 && frame == hideFrame + 135) AllFading();
            else if (hideFrame > 0 && frame == hideFrame + 200) { AllGone(); Spread(); }
            else if (hideFrame > 0 && frame == hideFrame + 204) TwoHundred();
            else if (hideFrame > 0 && frame == hideFrame + 208) { NothingLeft(); Done(); }
        }
        catch (Exception e) { fails.Add(e.ToString()); }
        if (fails.Count > 0) Done();
    }

    void Load()
    {
        var withAnim = markers.Sorted.Where(m => m.Entity != null && m.HasAnim).ToList();
        int drawn = withAnim.Count(m => fnpcs.BreakableActors.ContainsKey(m.Entity));
        GD.Print($"breakable actors check: {XBlock} {markers.Count} breakables, {withAnim.Count} actors ({drawn} drawn)");
        if (withAnim.Count == 0) { fails.Add("the field has no breakable actor"); return; }
        if (drawn != withAnim.Count) fails.Add($"{withAnim.Count - drawn} breakable actors not drawn");
        foreach (var m in withAnim.Where(m => fnpcs.BreakableActors.ContainsKey(m.Entity)))
        {
            var a = fnpcs.BreakableActors[m.Entity];
            if (!a.Visible) fails.Add($"{m.Name}: hidden at the load");
            if (!string.IsNullOrEmpty(m.IdleAnim) && a.Sequence != m.IdleAnim) fails.Add($"{m.Name}: plays {a.Sequence ?? "nothing"} at the load, not {m.IdleAnim}");
        }
        CheckBoxes();
        target = withAnim.FirstOrDefault(m => fnpcs.BreakableActors.ContainsKey(m.Entity) && m.ReviveAnims.Length > 0)
                 ?? withAnim.FirstOrDefault(m => fnpcs.BreakableActors.ContainsKey(m.Entity));
        if (target == null) return;
        actor = fnpcs.BreakableActors[target.Entity];
        DeadEffect();
        State(3);
        if (draws.Box(target) != null) fails.Add($"{target.Name}: the box is still up in state 3");
        string revive = target.ReviveAnims.Length > 0 ? target.ReviveAnims[0] : null;
        if (!actor.Visible) fails.Add($"{target.Name}: state 3 not drawn");
        if (revive != null && actor.Sequence != revive)
            fails.Add($"{target.Name}: state 3 plays {actor.Sequence}, not {revive}");
        casting = Casting(actor);
        GD.Print($"breakable actors check: {target.Name} has {casting.Count} casting meshes");
        if (casting.Count == 0) fails.Add($"{target.Name}: no casting mesh before the fade");
        fades = draws.Fader.GetNodeOrNull("ActorFades");
        if (fades is not { } f || f.IsProcessing()) fails.Add("the actor fades run with nothing fading");
        State(4);
        if (Casting(actor).Count > 0) fails.Add($"{target.Name}: still casts a shadow as state 4 starts the fade");
        if (draws.Box(target) != null) fails.Add($"{target.Name}: the box is up in state 4");
        hideFrame = frame;
    }

    void Back()
    {
        if (actor.Visible) fails.Add($"{target.Name}: still drawn 1 s after state 4");
        State(2);
        if (target.Physics && draws.Box(target) == null) fails.Add($"{target.Name}: no box back at state 2");
        Whole("state 2");
        if (!string.IsNullOrEmpty(target.IdleAnim) && actor.Sequence != target.IdleAnim) fails.Add($"{target.Name}: state 2 plays {actor.Sequence}, not {target.IdleAnim}");
        // the field stays for another channel: hidden or broken, it is back as loaded, and no box stays until the markers' states come
        State(3);
        State(4);
        draws.ResetToLoad();
        if (draws.Boxes != 0) fails.Add($"{draws.Boxes} boxes left after the reset to the load");
        Whole("the reset to the load");
        if (fades.IsProcessing()) fails.Add($"{target.Name}: its fade runs on after the reset to the load and would hide it");
        string first = target.Entity.Get("InitialSequence");
        if (!string.IsNullOrEmpty(first) && actor.Sequence != first) fails.Add($"{target.Name}: plays {actor.Sequence} after the reset to the load, not {first}");
        GD.Print($"breakable actors check: {target.Name} (idle {target.IdleAnim}, revive {string.Join("/", target.ReviveAnims)}) through states 3, 4 and 2");
    }

    static List<MeshInstance3D> Casting(FieldNpcs.TriggerActor a) => a.Root.FindChildren("*", "MeshInstance3D", true, false).OfType<MeshInstance3D>()
        .Where(m => m.IsVisibleInTree() && m.CastShadow != GeometryInstance3D.ShadowCastingSetting.Off).ToList();

    void Fading(string when)
    {
        if (NodeFade.AlphaUnder(actor.Root) is not (> 0.3f and < 0.99f)) fails.Add($"{target.Name}: {when}: alpha {NodeFade.AlphaUnder(actor.Root)}, not between 1 and 0");
        if (Casting(actor).Count > 0) fails.Add($"{target.Name}: {when}: it casts a shadow");
    }

    void Whole(string when)
    {
        if (!actor.Visible) fails.Add($"{target.Name}: {when}: not drawn");
        if (NodeFade.AlphaUnder(actor.Root) is { } a) fails.Add($"{target.Name}: {when}: still at alpha {a}");
        if (!Casting(actor).SequenceEqual(casting)) fails.Add($"{target.Name}: {when}: {Casting(actor).Count} casting meshes, {casting.Count} before");
        if (half && fades.IsProcessing()) fails.Add($"{target.Name}: {when}: the fades still run");
    }

    void AllTo(byte state) =>
        markers.Apply(new BreakableUpdate(1, fnpcs.BreakableActors.Keys.Select(e => markers.Find(e.Raw?.Id)).Where(m => m != null).Select(m => new BreakableEntry(m.Name, state, 0, 0, 0)).ToArray()));

    void All()
    {
        AllTo(2);
        long bytes = GC.GetAllocatedBytesForCurrentThread();
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        AllTo(4);
        GD.Print($"breakable actors check: {fnpcs.BreakableActors.Count} hidden in one frame: {System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds:0.00} ms, "
            + $"{(GC.GetAllocatedBytesForCurrentThread() - bytes) / 1024} KB");
    }

    void AllFading()
    {
        if (fades is not ActorFades f) return;
        if (f.Running != fnpcs.BreakableActors.Count) fails.Add($"{f.Running} fades for {fnpcs.BreakableActors.Count} actors hidden at once");
        int meshes = fnpcs.BreakableActors.Values.Sum(a => a.Root.FindChildren("*", "MeshInstance3D", true, false).Count(m => NodeFade.SwapOverride((MeshInstance3D)m) != null));
        int materials = fnpcs.BreakableActors.Values.SelectMany(a => a.Root.FindChildren("*", "MeshInstance3D", true, false)).Select(m => NodeFade.SwapOverride((MeshInstance3D)m)).Where(m => m != null).Distinct().Count();
        GD.Print($"breakable actors check: {meshes} meshes fade with {materials} blended materials");
        if (materials * 4 > meshes) fails.Add($"{materials} blended materials for {meshes} fading meshes: not shared");
        f._Process(0.001);
        long bytes = GC.GetAllocatedBytesForCurrentThread();
        f._Process(0.001);
        GD.Print($"breakable actors check: a frame of {f.Running} fades: {f.StepMs:0.000} ms, {GC.GetAllocatedBytesForCurrentThread() - bytes} B");
    }

    void AllGone()
    {
        int left = fnpcs.BreakableActors.Values.Count(a => a.Visible);
        if (left > 0) fails.Add($"{left} actors still drawn 1 s after state 4");
        if (fades.IsProcessing()) fails.Add("the fades run on after the last one ended");
        if (fades is ActorFades { Copies: > 0 } f) fails.Add($"{f.Copies} blended copies kept after the last fade");
    }

    /// <summary>The frames of a whole room's fade by hand: what each starts and ends and takes, hidden twice, back before its
    /// start, and what is left after many.</summary>
    void Spread()
    {
        if (fades is not ActorFades f) return;
        f.SetProcess(false);
        var all = fnpcs.BreakableActors.Values.ToList();
        AllTo(2);
        int Begun() => all.Count(a => NodeFade.AlphaUnder(a.Root) != null);
        // hidden at once: a frame's share starts, the rest within the next frames, at the alpha of their own time
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        AllTo(4);
        double first = System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds, worst = 0;
        if (Begun() > ActorFades.PerFrame) fails.Add($"{Begun()} fades started on one frame");
        if (f.Running != all.Count) fails.Add($"{f.Running} of {all.Count} fades run after the hide");
        int frames = 0, inAir = 0, wasBegun = Begun();
        var meshes = new List<MeshInstance3D>();
        var copies = new HashSet<ulong>();
        while (f.Running > 0 && frames < 120)
        {
            int shown = all.Count(a => a.Visible);
            f._Process(1.0 / 60);
            frames++;
            worst = Math.Max(worst, f.StepMs);
            int begun = Begun(), gone = shown - all.Count(a => a.Visible);
            if (begun - wasBegun > ActorFades.PerFrame || gone > ActorFades.PerFrame) fails.Add($"frame {frames}: {begun - wasBegun} fades started, {gone} ended");
            if (inAir == 0 && begun == all.Count)
            {
                inAir = frames;
                foreach (var a in all) NodeFade.Collect(a.Root, meshes);
                copies = meshes.Select(m => m.MaterialOverride).Where(m => m != null).Select(m => m.GetInstanceId()).ToHashSet();
                var alphas = all.Select(a => NodeFade.AlphaUnder(a.Root).Value).ToList();
                if (alphas.Max() - alphas.Min() > 0.002f) fails.Add($"the room's alphas run from {alphas.Min()} to {alphas.Max()}");
            }
            wasBegun = begun;
        }
        int most = (all.Count + ActorFades.PerFrame - 1) / ActorFades.PerFrame;
        if (inAir == 0 || inAir > most) fails.Add($"all {all.Count} fades in the air after {inAir} frames, want {most} at most");
        if (frames > 30 + most + 1 || all.Any(a => a.Visible)) fails.Add($"{all.Count(a => a.Visible)} actors still drawn after {frames} frames of the fade");
        // let go with the last fade, not at some later collection
        int alive = copies.Count(GodotObject.IsInstanceIdValid);
        if (copies.Count == 0 || alive > 0) fails.Add($"{alive} of {copies.Count} blended copies alive after the last fade");
        GD.Print($"breakable actors check: a room of {all.Count}: {first:0.00} ms at the hide, all fading after {inAir} frames, gone after {frames}, the longest frame after it {worst:0.00} ms");

        // brought back on the same frame, the ones whose fade had not begun too
        AllTo(2); AllTo(4); AllTo(2);
        if (f.Running > 0 || all.Any(a => !a.Visible) || Begun() > 0) fails.Add($"back on the frame it was hidden: {f.Running} fades run, {all.Count(a => !a.Visible)} not drawn");
        // hidden twice: the fade starts again
        State(4);
        for (int i = 0; i < 20; i++) f._Process(1.0 / 60);
        f.Hide(actor);
        for (int i = 0; i < 20; i++) f._Process(1.0 / 60);
        if (!actor.Visible || NodeFade.AlphaUnder(actor.Root) is not (> 0.3f and < 0.4f)) fails.Add($"{target.Name}: hidden again in its fade: alpha {NodeFade.AlphaUnder(actor.Root)} 0.33 s later");
        // a frame longer than the fade
        f._Process(0.6);
        if (actor.Visible) fails.Add($"{target.Name}: still drawn after a frame longer than the fade");
        State(2);
    }

    (int Nodes, int Resources) before;

    // two hundred fades leave nothing behind: counted some frames later, as the boxes the states take away go at a frame's end
    void TwoHundred()
    {
        if (fades is not ActorFades f) return;
        before = Counts();
        for (int i = 0; i < 200; i++)
        {
            State(4);
            for (int k = 0; k < 4; k++) f._Process(0.2);
            State(2);
        }
        f.SetProcess(f.Running > 0);
    }

    void NothingLeft()
    {
        var after = Counts();
        GD.Print($"breakable actors check: before 200 fades {before}, after them {after}");
        if (after.Nodes != before.Nodes || after.Resources > before.Resources) fails.Add($"200 fades: {before} before, {after} after");
        Whole("after 200 fades");
    }

    /// <summary>The nodes and resources alive once nothing waits for the collector.</summary>
    static (int Nodes, int Resources) Counts()
    {
        for (int i = 0; i < 2; i++) { GC.Collect(); GC.WaitForPendingFinalizers(); }
        return ((int)Performance.GetMonitor(Performance.Monitor.ObjectNodeCount), (int)Performance.GetMonitor(Performance.Monitor.ObjectResourceCount));
    }

    /// <summary>Every NxCollision marker's box: the size, the centre and the layer, and a ray down from above meets it first.</summary>
    void CheckBoxes()
    {
        var withBox = markers.Sorted.Where(m => m.Entity != null && m.Physics).ToList();
        GD.Print($"breakable actors check: {withBox.Count} breakables with NxCollision, {draws.Boxes} boxes");
        if (withBox.Count == 0) { fails.Add("no breakable with NxCollision"); return; }
        if (draws.Boxes != withBox.Count) fails.Add($"{draws.Boxes} boxes for {withBox.Count} NxCollision breakables");
        var space = colliders.GetWorld3D().DirectSpaceState;
        int hit = 0;
        foreach (var m in withBox)
        {
            var body = draws.Box(m);
            if (body == null) { fails.Add($"{m.Name}: no box"); continue; }
            var c = m.BoxCenter;
            var at = new Vector3((float)c.X, (float)c.Y, (float)c.Z);
            var shape = (BoxShape3D)((CollisionShape3D)body.GetChild(0)).Shape;
            if (body.Position.DistanceTo(at) > 0.01f || shape.Size != new Vector3((float)m.Size.X, (float)m.Size.Y, (float)m.Size.Z)
                || body.CollisionLayer != 1u << m.Group)
                fails.Add($"{m.Name}: box at {body.Position} size {shape.Size} layer {body.CollisionLayer}, not {at} {m.Size} group {m.Group}");
            var q = PhysicsRayQueryParameters3D.Create(colliders.ToGlobal(at + new Vector3(0, 0, (float)m.Size.Z)), colliders.ToGlobal(at), 1u << m.Group);
            var r = space.IntersectRay(q);
            if (r.Count > 0 && (ulong)r["collider_id"] == body.GetInstanceId()) hit++;
        }
        GD.Print($"breakable actors check: a ray from above meets {hit} of {withBox.Count} boxes first");
        if (hit == 0) fails.Add("no ray from above meets a breakable's box");
    }

    bool done;

    void Done()
    {
        if (done) return;
        done = true;
        GD.Print($"breakable actors check: {(fails.Count == 0 ? "OK" : "FAIL\n  " + string.Join("\n  ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
        SetPhysicsProcess(false);
    }
}

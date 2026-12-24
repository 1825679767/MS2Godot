using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2Godot.Net;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/field_object_settings.tscn) of the placed objects' own settings:
/// <list type="bullet">
/// <item>the actors placed to stand still (PauseEnable; the ice caves 02000353_bf, 02010052_bf and 02000344_bf, the laboratory
/// 50000006_dl) hold their InitialSequence at PauseTime, their ice effect on, over frames; a trigger still hides and shows one,
/// and a sequence it sends is taken but not played (NiActorManager::Update returns while paused);</item>
/// <item>the effects with a ClippingDistance (WorldService::UpdateEntityVisibility) show and hide where the rule says on a slow
/// walk away and back, once each, compose with what else hides them, take the time they missed, and come back with their
/// particles in the air; the animated props under the rule too;</item>
/// <item>the cats of 63000078_cs (SupportBipedLoop) keep moving past their clips' end;</item>
/// <item>the sparks with a RandomStartDelay (character_newyear2019) are not seen until their late start, begin there at 0, and
/// wait on while they are out of range.</item>
/// </list>
/// Needs MS2_DATA and MS2_NIFXML (or local.cfg). Quits with 0 when it holds, else 1.
/// </summary>
public partial class FieldObjectSettingsCheck : Node
{
    readonly List<string> fails = new();
    PackSet packs;
    ModelBuilder builder;
    FlatLibrary flats;
    readonly List<(AnimationPlayer Player, double At, string What)> held = new();
    int frames;

    public override void _Ready()
    {
        packs = PackSet.Shared(Settings.DataDir);
        builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        flats = new FlatLibrary(packs);
        Try(() => Paused("02000353_bf", 19));
        Try(() => Paused("02010052_bf", 21));
        Try(() => Paused("02000344_bf", 4));
        Try(() => Paused("50000006_dl", 6));
        foreach (var map in new[] { "02020068_bf", "02000174_bf", "02020120_bf" }) Try(() => Range(map));
        Try(() => Loops("63000078_cs"));
        Try(() => Late("character_newyear2019"));
    }

    void Try(Action a) { try { a(); } catch (Exception e) { fails.Add(e.ToString()); } }

    public override void _Process(double delta)
    {
        if (++frames < 5) return;
        foreach (var (p, at, what) in held)
            if (p.IsPlaying() || Math.Abs(p.CurrentAnimationPosition - at) > 1e-3) fails.Add($"{what}: at {p.CurrentAnimationPosition:0.###} after {frames} frames, not {at:0.###}");
        SetProcess(false);
        foreach (var f in fails.Take(40)) GD.PrintErr($"field object settings: FAIL {f}");
        GD.Print($"field object settings check: {(fails.Count == 0 ? "OK" : fails.Count + " fails")}, {held.Count} actors held");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    void Paused(string name, int count)
    {
        var map = FieldMap.Load(packs, flats, name);
        var people = new Node3D { Name = "Characters_" + name };
        AddChild(people);
        var npcs = new FieldNpcs(packs, AssetIndex.For(packs), builder);
        npcs.PlaceActors(people, map);
        if (npcs.Held != count) fails.Add($"{name}: {npcs.Held} actors stand still, not {count}");
        var want = map.Entities.Where(e => e.PausesActor).ToList();
        int stopped = 0, worn = 0, free = 0;
        for (int i = 0; i < people.GetChildCount(); i++)
        {
            if (people.GetChild(i) is not Node3D root || root.GetNodeOrNull<AnimationPlayer>("Body/Model/AnimationPlayer") is not { } p) continue;
            if (p.IsPlaying() || string.IsNullOrEmpty(p.AssignedAnimation)) continue;
            stopped++;
            // the nif's own controllers are the scene's, not the paused actor manager's (NiActorManager.cpp:452-461): they go on
            if (FreeControllers.Of(p.GetParent()) is { } own) { free++; if (!own.IsPlaying()) fails.Add($"{name} {root.Name}: its own controllers stand still too"); }
            held.Add((p, p.CurrentAnimationPosition, $"{name} {root.Name}"));
            double len = p.CurrentAnimationLength;
            // the entity placed here
            var e = want.OrderBy(x => FieldBuilder.ToGodotPoint(x.Position).DistanceSquaredTo(root.Position)).First();
            double t = e.PauseTime, pos = p.CurrentAnimationPosition;
            double loop = len > 0 ? t % len : 0, clamp = Math.Min(t, len);
            if (Math.Abs(pos - loop) > 2e-3 && Math.Abs(pos - clamp) > 2e-3) fails.Add($"{name} {e.Name}: stands at {pos:0.###} of {len:0.###}, asked for {t}");
            int fx = 0;
            for (int c = 0; c < root.GetChildCount(); c++) if (root.GetChild(c) is ChaosLightEffect or TextureOverrideEffect) fx++;
            if (fx > 0) worn++;
            if (fx > 0 != (e.PauseEffect != null)) fails.Add($"{name} {e.Name}: {fx} effect parts on it, PauseEffect {e.PauseEffect ?? "none"}");
        }
        if (stopped != count) fails.Add($"{name}: {stopped} players stand still, not {count}");
        int triggers = 0;
        foreach (var a in npcs.TriggerActors.Where(a => a.Held))
        {
            triggers++;
            double before = a.Root.GetNode<AnimationPlayer>("Body/Model/AnimationPlayer").CurrentAnimationPosition;
            const string other = "Dmg_A";
            bool has = a.PlayAnimation(other);
            if (has && a.Sequence != other) fails.Add($"{name} {a.Entity.Name}: {other} is not its sequence after the trigger");
            var p = a.Root.GetNode<AnimationPlayer>("Body/Model/AnimationPlayer");
            if (p.IsPlaying() || p.CurrentAnimationPosition != before) fails.Add($"{name} {a.Entity.Name}: the trigger's sequence moved it");
            bool was = a.Visible;
            a.Visible = !was;
            if (a.Root.Visible == was) fails.Add($"{name} {a.Entity.Name}: a trigger does not switch it");
            a.Visible = was;
        }
        GD.Print($"field object settings: {name} {stopped} actors stand still, {worn} in ice, {triggers} of them trigger actors, {free} with controllers of their own");
    }

    void Range(string name)
    {
        var map = FieldMap.Load(packs, flats, name);
        double now = 0;
        var props = new FieldProps(builder) { Clock = () => now };
        var fb = new FieldBuilder(packs, AssetIndex.For(packs), builder) { DrawsInstance = props.TakesModel };
        foreach (var _ in fb.BuildSteps(map)) { }
        var ranged = new Dictionary<FieldEntity, Node3D>();
        var root = FieldEffects.Build(packs, builder, fb.EffectEntities, ranged: ranged);
        AddChild(root);
        root.ProcessMode = ProcessModeEnum.Disabled;   // run by hand below
        props.Entities.AddRange(fb.DrawnElsewhere);
        AddChild(props.Build());
        var clip = new FieldClip(props, () => null, () => 40f, () => 0);
        AddChild(clip);
        clip.ProcessMode = ProcessModeEnum.Disabled;
        foreach (var (e, fx) in ranged) clip.Add(e, new[] { fx }, false);
        var animated = fb.DrawnElsewhere.Where(e => e.ClippingDistance > 0).ToList();
        foreach (var e in animated) clip.Add(e, Array.Empty<Node3D>(), true);
        int want = map.Entities.Count(e => e.ClippingDistance > 0 && AssetIndex.For(packs).Resolve(e.Get("NifAsset") ?? "").archive != null);
        if (clip.Count != want) fails.Add($"{name}: {clip.Count} entities under the distance rule, not {want}");

        // a slow walk past the first one's border and back: hidden once and shown once, at the border
        var (one, node) = ranged.First();
        var eff = (EffectInstance)node;
        var at = FieldBuilder.ToGodotPoint(one.Position);
        float border = Math.Min(one.ClippingDistance, ClipRange.Near);
        int changes = 0; bool last = eff.Visible;
        double clock0 = eff.Clock, ran = 0;
        const double dt = 1.0 / 60;
        void Walk(float from, float to, float step)
        {
            for (float d = from; step > 0 ? d <= to : d >= to; d += step)
            {
                now += dt; ran += dt;
                clip.Advance(dt);
                clip.Step(at + Vector3.Up * d, ClipRange.Near);
                if (eff.ProcessMode != ProcessModeEnum.Disabled) eff._Process(dt);
                if (eff.Visible != last)
                {
                    changes++; last = eff.Visible;
                    float edge = last ? border : border + ClipRange.Margin;   // hidden a little past it, shown at it
                    if (Math.Abs(d - edge) > 5.01f) fails.Add($"{name} {one.Name}: {(last ? "shown" : "hidden")} at {d}, its border is {border}");
                }
                else if (eff.Visible ? d > border + ClipRange.Margin + 5.01f : d < border - 5.01f) { fails.Add($"{name} {one.Name}: {(eff.Visible ? "shown" : "hidden")} at {d}, its border is {border}"); return; }
            }
        }
        Walk(border - 1000, border + 1500, 5);
        bool off = !eff.Visible && eff.ProcessMode == ProcessModeEnum.Disabled;
        Walk(border + 1500, border - 1000, -5);
        if (changes != 2 || !off) fails.Add($"{name} {one.Name}: {changes} changes on a walk away and back{(off ? "" : ", still run past its border")}");
        if (Math.Abs(eff.Clock - clock0 - ran) > 0.05) fails.Add($"{name} {one.Name}: its clock ran {eff.Clock - clock0:0.##} s of {ran:0.##} s");
        // a camera that wavers at the border, as it does while it runs or shakes: no change
        clip.Step(at + Vector3.Up * (border - 1), ClipRange.Near);
        int flicker = 0; last = eff.Visible;
        for (int i = 0; i < 120; i++)
        {
            clip.Step(at + Vector3.Up * (border + (i % 2 == 0 ? 12 : -12)), ClipRange.Near);
            if (eff.Visible != last) { flicker++; last = eff.Visible; }
        }
        if (flicker > 0) fails.Add($"{name} {one.Name}: {flicker} changes in 120 frames at the border");
        // every one far off: all hidden; an own hide and the range compose
        var away = at + Vector3.Up * 100000;
        clip.Step(away, ClipRange.Far);
        if (clip.Hidden != clip.Count) fails.Add($"{name}: {clip.Hidden} of {clip.Count} hidden far away");
        if (animated.Any(e => props.Drawn(e))) fails.Add($"{name}: an animated prop is drawn far away");
        FieldEffects.Show(eff, false); FieldEffects.Show(eff, true);
        if (eff.Visible) fails.Add($"{name} {one.Name}: shown by its own flag out of its range");
        FieldEffects.Show(eff, false);
        clip.Advance(5);
        float stood = eff.Clock;
        for (int i = 0; i < clip.Count; i++) clip.Step(at, ClipRange.Near);
        if (eff.Visible) fails.Add($"{name} {one.Name}: its range showed what something else hid");
        if (eff.Clock != stood) fails.Add($"{name} {one.Name}: hidden by its own flag, its clock went on by {eff.Clock - stood:0.##} s in its range");
        FieldEffects.Show(eff, true);
        if (!eff.Visible) fails.Add($"{name} {one.Name}: not shown in its range");
        // one whose entity a trigger stopped: back in its range it is drawn and stands still, and runs once it is started
        var target = new TriggerFade.Target { Stopped = true };
        target.Attached.Add(eff);
        target.ShowEffects(true);
        clip.Step(away, ClipRange.Far);
        clip.Advance(5);
        stood = eff.Clock;
        for (int i = 0; i < clip.Count; i++) clip.Step(at, ClipRange.Near);
        if (!eff.Visible || eff.ProcessMode != Node.ProcessModeEnum.Disabled || eff.Clock != stood)
            fails.Add($"{name} {one.Name}: stopped by a trigger, back in its range: drawn {eff.Visible}, {eff.ProcessMode}, its clock on by {eff.Clock - stood:0.##} s");
        target.Stopped = false;
        target.ShowEffects(true);
        if (eff.ProcessMode != Node.ProcessModeEnum.Inherit) fails.Add($"{name} {one.Name}: not run once a trigger starts it again");

        // what the rule leaves out from the map's own start
        var start = map.Entities.FirstOrDefault(e => e.ModelName?.StartsWith("SpawnPointPC") == true) ?? one;
        for (int i = 0; i < clip.Count; i++) clip.Step(FieldBuilder.ToGodotPoint(start.Position) + new Vector3(0, 900, 900), ClipRange.Near);
        int meshes = 0, systems = 0, hiddenNow = 0;
        foreach (var fx in ranged.Values.Cast<EffectInstance>().Where(f => !f.Visible)) { hiddenNow++; meshes += fx.MeshCount; systems += fx.SystemCount; }
        GD.Print($"field object settings: {name} {clip.Count} under the distance rule ({animated.Count} animated props); from the start {clip.Hidden} hidden: {hiddenNow} effects with {meshes} meshes and {systems} particle systems not run");

        // the particles are in the air on the frame an effect comes back after ten seconds
        int compared = 0;
        foreach (var fx in ranged.Values.Cast<EffectInstance>().Where(f => f.SystemCount > 0).Take(8))
        {
            FieldEffects.Clip(fx, false, 0);
            for (int i = 0; i < 300; i++) fx._Process(dt);
            int before = fx.LiveParticles;
            FieldEffects.Clip(fx, true, 0);
            FieldEffects.Clip(fx, false, 10);
            int after = fx.LiveParticles;
            if (before < 5) continue;
            compared++;
            if (after < before / 3) fails.Add($"{name} {fx.Name}: {after} particles as it comes back, {before} while it ran");
        }
        // what a frame pays: the test of them all, and the ones that take the longest to come back
        var back = new List<double>();
        foreach (var fx in ranged.Values.Cast<EffectInstance>())
        {
            FieldEffects.Clip(fx, true, 0);
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            FieldEffects.Clip(fx, false, 10);
            back.Add(System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds);
        }
        back.Sort((x, y) => y.CompareTo(x));
        for (int i = 0; i < clip.Count; i++) clip.Step(at, ClipRange.Near);
        long bytes = GC.GetAllocatedBytesForCurrentThread(), t1 = System.Diagnostics.Stopwatch.GetTimestamp();
        for (int i = 0; i < 1000; i++) clip.Step(at, ClipRange.Near);
        double us = System.Diagnostics.Stopwatch.GetElapsedTime(t1).TotalMilliseconds;
        bytes = GC.GetAllocatedBytesForCurrentThread() - bytes;
        if (bytes > 0) fails.Add($"{name}: {bytes} B in 1000 passes of the distance rule");
        GD.Print($"field object settings: {name} {compared} effects back with their particles; {us:0.00} us a frame for {clip.Count}, the {FieldClip.ShowsPerFrame} dearest back at once {back.Take(FieldClip.ShowsPerFrame).Sum():0.00} ms");
        fb.World.Free();
    }

    void Loops(string name)
    {
        var map = FieldMap.Load(packs, flats, name);
        double now = 0;
        var props = new FieldProps(builder) { Clock = () => now };
        var fb = new FieldBuilder(packs, AssetIndex.For(packs), builder) { DrawsInstance = props.TakesModel };
        foreach (var _ in fb.BuildSteps(map)) { }
        props.Entities.AddRange(fb.DrawnElsewhere);
        AddChild(props.Build());
        int n = 0;
        foreach (var e in map.Entities.Where(e => e.LoopsControllers))
        {
            if (props.NodeOf(e) is not { } node) { fails.Add($"{name} {e.Name}: not drawn as an animated prop"); continue; }
            var p = node.GetNode<AnimationPlayer>("Model/AnimationPlayer");
            double len = p.CurrentAnimationLength;
            p.Advance(len + 1);
            if (!p.IsPlaying()) { fails.Add($"{name} {e.Name}: stands still past its {len:0.##} s clip"); continue; }
            n++;
        }
        GD.Print($"field object settings: {name} {n} models keep moving past their clips' end");
        if (n == 0) fails.Add($"{name}: no looping model checked");
        fb.World.Free();
    }

    void Late(string name)
    {
        var map = FieldMap.Load(packs, flats, name);
        var fb = new FieldBuilder(packs, AssetIndex.For(packs), builder);
        foreach (var _ in fb.BuildSteps(map)) { }
        var late = fb.EffectEntities.Where(x => x.entity.Number("RandomStartDelay") > 0).ToList();
        if (late.Count == 0 || late.Count != map.Entities.Count(e => e.Number("RandomStartDelay") > 0)) fails.Add($"{name}: {late.Count} of the late props are effects");
        var roll = FieldEffects.Roll;
        Node3D root;
        try { FieldEffects.Roll = r => r - 1; root = FieldEffects.Build(packs, builder, late); }
        finally { FieldEffects.Roll = roll; }
        AddChild(root);
        root.ProcessMode = ProcessModeEnum.Disabled;   // run by hand below
        const double dt = 1.0 / 60;
        for (int i = 0; i < late.Count; i++)
        {
            var fx = (EffectInstance)root.GetChild(i);
            double range = late[i].entity.Number("RandomStartDelay"), wait = fx.Delay, ran = 0;
            if (wait < range - 2 || wait > range - 1) fails.Add($"{name} {fx.Name}: waits {wait:0.##} s with the highest roll of {range}");
            FieldEffects.Clip(fx, true, 0);
            FieldEffects.Clip(fx, false, 0.5);
            if (Math.Abs(wait - 0.5 - fx.Delay) > 1e-3) fails.Add($"{name} {fx.Name}: waits {fx.Delay:0.##} s after half a second out of its range, not {wait - 0.5:0.##}");
            for (ran = 0.5; ran < wait - 2 * dt; ran += dt) { fx._Process(dt); if (fx.Drawn || fx.Clock > 0) { fails.Add($"{name} {fx.Name}: drawn {ran:0.##} s in, its start is at {wait:0.##}"); break; } }
            for (int k = 0; k < 6; k++) fx._Process(dt);
            if (!fx.Drawn || fx.Clock <= 0 || fx.Clock > 0.1) fails.Add($"{name} {fx.Name}: past its start drawn {fx.Drawn}, clock {fx.Clock:0.###}");
        }
        GD.Print($"field object settings: {name} {late.Count} props start late");
        fb.World.Free();
    }
}

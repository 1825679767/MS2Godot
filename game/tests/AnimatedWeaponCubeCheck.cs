using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Ui;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Check (res://tests/animated_weapon_cube.tscn) of the map object weapon cubes whose model animates itself (the beach's lit
/// drums, co_liftup_drum_A01_M): FieldBuilder gives such a model to world/FieldProps (DrawsInstance = TakesModel), so the cube
/// has no MultiMesh rows and its props node is what the field draws. Built as Field builds a field (the props taken, the cube
/// index, world/FieldCubes with its Props, world/FieldInteractDraws with its props and its cube hooks), for each such cube:
/// SetEntityHighlight (util.cpp:1426-1435, from PullObjectWeaponAction::vfunc_1, actionkeyobject.cpp:1888-1912) puts outline
/// copies on the node's meshes and takes them off again; the away (ResponseCube 0x11, scenestategame.cpp:10145-10168, to
/// FUN_1410caf20 / FUN_1410c9db0, cubemapinformationservice_3.cpp:3135-3160, :3639-3676) hides the node, and its respawn tick
/// shows it again. The lifts whose model animates itself (MS2Liftable, drawn by world/FieldProps the same way) are checked
/// with them: CLiftableObject::SetHighlight (liftableobject.cpp:348-353) outlines the node, SetActive(0) (:371-396) fades it out
/// and hides it, SetActive(1) shows it again. A dynamic weapon cube's particle systems (the drums' fuse sparks), which run as
/// their own effect (FieldEffects.BuildParticles), hide with its away and come back with it.
/// MS2_CHECK_FIELDS: comma-separated xblocks (default: the fields AnimatedWeaponCubeSweepTests lists on the data). Needs
/// MS2_DATA and MS2_NIFXML (or local.cfg). Quits with 0 when every check holds, else 1.
/// </summary>
public partial class AnimatedWeaponCubeCheck : Node3D
{
    // the beach (the issue's drums) and the three fields with lifts whose model animates itself (AnimatedWeaponCubeSweepTests)
    const string DefaultFields = "02000183_bf,02000387_bf,52000108_qd,52020036_qd";

    readonly List<string> fails = new();
    int liftsChecked, particlesChecked;

    public override void _Ready()
    {
        var fields = (System.Environment.GetEnvironmentVariable("MS2_CHECK_FIELDS") ?? DefaultFields)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var packs = PackSet.Shared(Settings.DataDir);
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        var flats = new FlatLibrary(packs);
        var cam = new Camera3D();
        AddChild(cam);
        var outline = OutlinePass.Attach(this, cam);
        int total = 0;
        foreach (var name in fields)
        {
            try { total += CheckField(packs, builder, flats, outline, name, out int lifted, out int sparked); total += lifted; liftsChecked += lifted; particlesChecked += sparked; }
            catch (Exception e) { fails.Add($"{name}: {e}"); }
        }
        if (total == 0) fails.Add("no weapon cube or lift drawn as an animated prop on the fields checked");
        foreach (var f in fails.Take(40)) GD.PrintErr($"animated weapon cube: FAIL {f}");
        GD.Print($"animated weapon cube: {fields.Length} fields, {total - liftsChecked} animated weapon cubes, {liftsChecked} animated lifts, {particlesChecked} weapon cubes with particles, {fails.Count} fails");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    int CheckField(PackSet packs, ModelBuilder builder, FlatLibrary flats, OutlinePass outline, string name, out int liftCount, out int particleCount)
    {
        var map = FieldMap.Load(packs, flats, name);
        var props = new FieldProps(builder) { Clock = () => 0 };
        var fb = new FieldBuilder(packs, AssetIndex.For(packs), builder) { DrawsInstance = props.TakesModel, IndexCubes = true };
        foreach (var _ in fb.BuildSteps(map)) { }
        AddChild(fb.World);
        var cells = Movement.CubeGrid.From(map).Cells;
        cells.InstallObjectOf = Net.LiveSession.InstallObjectOf;
        // the field's wiring (Field.cs): the interact draws with the props and the cube hooks, the cube layer with its Props
        var draws = new FieldInteractDraws(fb.InteractMeshDraws, fb.Colliders, fb.InteractReactableDraws, fb.InteractColliders)
        {
            OutlineParent = fb.Visuals, Outline = outline,
            CubeDraws = key => fb.MapCubes.TryGetValue(key, out var c) ? c.Draws : null,
        };
        var hook = typeof(FieldInteractDraws).GetProperty("CubeEntity");
        if (hook != null) hook.SetValue(draws, (Func<int, FieldEntity>)(key => fb.MapCubes.TryGetValue(key, out var c) ? c.Entity : null));
        else fails.Add($"{name}: FieldInteractDraws has no CubeEntity hook: an animated weapon cube's node cannot be outlined");
        draws.UseProps(props, fb.DrawnElsewhere, fb.ReactableElsewhere);
        AddChild(draws.Fader);
        // the dynamic entities' particle systems, kept by entity (Field.cs): the cube layer hides a cube's with its away
        var particles = new Dictionary<FieldEntity, Node3D>();
        var build = typeof(FieldEffects).GetMethod(nameof(FieldEffects.BuildParticles));
        Node3D particleRoot;
        if (build.GetParameters().Length == 4)
            particleRoot = (Node3D)build.Invoke(null, new object[] { builder, fb.ParticleEntities, new List<string>(), particles });
        else
        {
            particleRoot = FieldEffects.BuildParticles(builder, fb.ParticleEntities, new List<string>());
            if (fb.ParticleEntities.Count > 0) fails.Add($"{name}: FieldEffects.BuildParticles keeps no effect by entity: a cube's particles cannot hide with it");
        }
        AddChild(particleRoot);
        var cubes = new FieldCubes(fb, cells, flats, Net.LiveSession.ItemDataOf) { Props = props };
        var particlesHook = typeof(FieldCubes).GetProperty("Particles");
        if (particlesHook != null) particlesHook.SetValue(cubes, particles);
        else if (fb.ParticleEntities.Count > 0) fails.Add($"{name}: FieldCubes has no Particles: a cube's particles stay at its away");
        AddChild(cubes);
        props.Entities.AddRange(fb.DrawnElsewhere);
        var root = props.Build();
        AddChild(root);

        var elsewhere = fb.DrawnElsewhere.ToHashSet();
        int n = 0, outlined = 0, hidden = 0, back = 0;
        int tick = 100;
        int withParticles = 0, sparksHidden = 0, sparksBack = 0;
        var particleEntities = fb.ParticleEntities.Select(x => x.entity).ToHashSet();
        foreach (int key in cells.WeaponKeys)
        {
            if (!fb.MapCubes.TryGetValue(key, out var c) || !particleEntities.Contains(c.Entity)) continue;
            withParticles++;
            string what = $"{name} cube {key:x} {c.Entity.ModelName} particles";
            particles.TryGetValue(c.Entity, out var fx);
            if (fx == null && particles.Count == 0) { fails.Add($"{what}: no effect kept by entity"); continue; }
            if (fx == null) { fails.Add($"{what}: no effect"); continue; }
            if (!cells.SendAway(key, tick, tick - 100)) { fails.Add($"{what}: SendAway refused"); continue; }
            if (!fx.Visible && fx.ProcessMode == ProcessModeEnum.Disabled) sparksHidden++;
            else fails.Add($"{what}: away, its particles still run (visible {fx.Visible}, process {fx.ProcessMode})");
            cells.TickAway(tick);
            if (fx.Visible && fx.ProcessMode != ProcessModeEnum.Disabled) sparksBack++;
            else fails.Add($"{what}: back at its tick, its particles visible {fx.Visible}");
            tick += 100;
        }
        if (withParticles > 0) GD.Print($"animated weapon cube: {name} weapon cubes with particles {withParticles}: hidden away {sparksHidden}, back {sparksBack}");
        particleCount = withParticles;
        foreach (int key in cells.WeaponKeys)
        {
            if (!fb.MapCubes.TryGetValue(key, out var c) || !elsewhere.Contains(c.Entity)) continue;
            n++;
            string what = $"{name} cube {key:x} {c.Entity.ModelName}";
            if (c.Draws.Count != 0) fails.Add($"{what}: drawn by props and by {c.Draws.Count} rows");
            var node = props.NodeOf(c.Entity);
            if (node == null) { fails.Add($"{what}: no props node"); continue; }
            if (!node.Visible) { fails.Add($"{what}: props node hidden at the load"); continue; }

            draws.HighlightCube(key, true);
            int on = Outlines(node);
            draws.HighlightCube(key, false);
            int off = Outlines(node);
            if (on > 0 && off == 0) outlined++;
            else fails.Add($"{what}: highlight puts {on} outline copies on its node, {off} left after it is off");

            if (!cells.SendAway(key, tick, tick - 100)) { fails.Add($"{what}: SendAway refused"); continue; }
            if (!cubes.MapAway(key)) fails.Add($"{what}: not marked away");
            if (!node.Visible && node.ProcessMode == ProcessModeEnum.Disabled) hidden++;
            else fails.Add($"{what}: away, its props node still drawn (visible {node.Visible}, process {node.ProcessMode})");
            cells.TickAway(tick);
            if (node.Visible && !cubes.MapAway(key)) back++;
            else fails.Add($"{what}: back at its tick, its props node visible {node.Visible}, away {cubes.MapAway(key)}");
            tick += 100;
        }
        GD.Print($"animated weapon cube: {name} weapon cubes {cells.WeaponKeys.Count}, animated {n}: outlined {outlined}, hidden away {hidden}, back {back}");
        liftCount = CheckLifts(name, fb, props, draws);

        RemoveChild(cubes); cubes.QueueFree();
        RemoveChild(particleRoot); particleRoot.QueueFree();
        RemoveChild(draws.Fader); draws.Fader.QueueFree();
        RemoveChild(root); root.QueueFree();
        RemoveChild(fb.World); fb.World.QueueFree();
        return n;
    }

    // the field's lifts wiring (Field.cs): FieldLiftables with the props lifts, the interact draws' lift hooks
    int CheckLifts(string name, FieldBuilder fb, FieldProps props, FieldInteractDraws draws)
    {
        var lifts = new LiftableObjects();
        var liftables = new FieldLiftables(lifts, fb.LiftableMeshDraws, fb.LiftableFadeDraws, fb.LiftableColliders);
        var useProps = typeof(FieldLiftables).GetMethod("UseProps");
        var entityOf = typeof(FieldLiftables).GetMethod("PropEntityOf");
        var hook = typeof(FieldInteractDraws).GetProperty("LiftEntity");
        var props0 = fb.DrawnElsewhere.Where(FieldBuilder.IsLiftable).ToList();
        if (props0.Count > 0 && (useProps == null || entityOf == null || hook == null))
            fails.Add($"{name}: FieldLiftables has no UseProps / PropEntityOf or FieldInteractDraws no LiftEntity: a lift drawn as an animated prop is not faded or outlined");
        useProps?.Invoke(liftables, new object[] { props, fb.DrawnElsewhere });
        if (entityOf != null && hook != null)
            hook.SetValue(draws, (Func<string, FieldEntity>)(n => (FieldEntity)entityOf.Invoke(liftables, new object[] { n })));
        draws.LiftDraws = liftables.DrawsOf;
        AddChild(liftables.Fader);
        int outlined = 0, faded = 0, back = 0;
        foreach (var e in props0)
        {
            string lift = e.Raw?.Id?.ToLowerInvariant();
            string what = $"{name} lift {lift} {e.ModelName}";
            var node = props.NodeOf(e);
            if (lift == null || node == null) { fails.Add($"{what}: no name or no props node"); continue; }
            if (!node.Visible) { fails.Add($"{what}: props node hidden at the load"); continue; }
            draws.HighlightLift(lift, true);
            int on = Outlines(node);
            draws.HighlightLift(lift, false);
            int off = Outlines(node);
            if (on > 0 && off == 0) outlined++;
            else fails.Add($"{what}: highlight puts {on} outline copies on its node, {off} left after it is off");
            lifts.ActiveSet?.Invoke(lift, false);
            liftables.Fader._Process(1.0);   // past the 0.5 s fade
            if (!node.Visible) faded++;
            else fails.Add($"{what}: SetActive(0), its props node still drawn after the fade");
            lifts.ActiveSet?.Invoke(lift, true);
            if (node.Visible) back++;
            else fails.Add($"{what}: SetActive(1), its props node still hidden");
        }
        if (props0.Count > 0) GD.Print($"animated weapon cube: {name} lifts drawn as props {props0.Count}: outlined {outlined}, faded out {faded}, back {back}");
        liftables.Detach();
        RemoveChild(liftables.Fader); liftables.Fader.QueueFree();
        return props0.Count;
    }

    static int Outlines(Node root)
    {
        int n = 0;
        foreach (var child in root.GetChildren())
        {
            // a freed copy is queued for deletion (FieldInteractDraws.Free): gone at the frame's end
            if (child is MeshInstance3D && !child.IsQueuedForDeletion() && child.Name.ToString().StartsWith("Outline", StringComparison.Ordinal)) n++;
            n += Outlines(child);
        }
        return n;
    }
}

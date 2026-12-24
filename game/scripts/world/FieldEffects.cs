using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2Godot.Net;

namespace Ms2Godot.World;

/// <summary>
/// Entities with the EffectMesh mixin (the spawn and exit portals, effect models of props) are effect NIFs: translucent, additive,
/// alpha-animated, spinning meshes. Drawn as static meshes they show as an opaque white box, so each plays through the effect scene
/// runtime (EffectInstance) at the entity's position, rotation and scale, looping.
/// </summary>
public static class FieldEffects
{
    /// <summary>A random whole number from 0 below its argument: the client's rand() for an entity's RandomStartDelay (a check sets it).</summary>
    internal static Func<int, int> Roll = Random.Shared.Next;

    /// <summary>The effects of the field's effect entities, each looping at its place. One with a RandomStartDelay starts late, with every
    /// controller of its nif (<see cref="RandomStart"/>).</summary>
    /// <param name="portals">Filled with each portal entity's effect (Ms2.Ui.PortalDraws shows and hides it). A portal hidden
    /// at the load starts hidden and not processing.</param>
    /// <param name="timed">Only when the day and night cycle runs on the field: filled with each effect whose model shows by
    /// day or by night only (<see cref="TimeShow"/>), for the cycle to show and hide.</param>
    /// <param name="ranged">Filled with the effect of each entity that shows up to a distance only
    /// (<see cref="FieldEntity.ClippingDistance"/>), for world/FieldClip.</param>
    public static Node3D Build(PackSet packs, ModelBuilder builder, List<(FieldEntity entity, string archive, string entry)> list,
        Dictionary<FieldEntity, Node3D> portals = null, List<(TimeShowKind kind, Node3D fx)> timed = null,
        Dictionary<FieldEntity, Node3D> ranged = null)
    {
        var root = new Node3D { Name = "FieldEffects" };
        var scenes = new Dictionary<string, EffectScene>();
        int n = 0;
        foreach (var (e, archive, entry) in list)
        {
            try
            {
                int range = (int)e.Number("RandomStartDelay");
                string key = range > 0 ? entry + "|started" : entry;
                if (!scenes.TryGetValue(key, out var scene))
                    scenes[key] = scene = EffectScene.Load(GlowWeights.Load(builder.Spec, packs, archive, entry), started: range > 0);
                // the entity's full rotation R = Rx * Ry * Rz and scale (FieldEntity.EffectSpace, XBlock.cs), as the field props
                // take it; the position goes on the node
                var fx = new EffectInstance(scene, builder, 1e7f, n, cycleLit: true) { Name = "Effect_" + n, Position = FieldBuilder.ToGodotPoint(e.Position), FileSpace = ModelBuilder.ToGodot(e.EffectSpace) };
                if (range > 0) fx.Delay = (float)RandomStart.Wait(range, Roll(range), Time.GetUnixTimeFromSystem());
                if (e.HasMixin("Portal"))
                {
                    portals?.TryAdd(e, fx);
                    Show(fx, e.Bool("IsVisible", true));
                }
                else if (timed != null && TimeShow.Kind(e) is var kind && kind != TimeShowKind.Always) timed.Add((kind, fx));
                if (ranged != null && e.ClippingDistance > 0) ranged.TryAdd(e, fx);
                root.AddChild(fx);
                n++;
            }
            catch (Exception ex) { GD.PushWarning($"effect {entry}: {ex.Message}"); }
        }
        GD.Print($"field effects: {n} of {list.Count}: " + string.Join(", ", list.GroupBy(x => x.entity.ModelName).Select(g => g.Key + " x" + g.Count())));
        return root;
    }

    /// <summary>
    /// The entities' AttachedObjects effects (FieldBuilder.AttachedEffects), looping, each at its world transform (the
    /// entity's placement composed with the entry's own). <paramref name="byEntity"/> gets each entity's effects; one whose
    /// entity is loaded hidden starts hidden (world/FieldTriggers.BindAttached shows and hides a trigger object's).
    /// </summary>
    public static Node3D BuildAttached(PackSet packs, ModelBuilder builder, List<(FieldEntity entity, Xform world, string archive, string entry)> list,
        Dictionary<FieldEntity, List<Node3D>> byEntity)
    {
        var root = new Node3D { Name = "FieldAttached" };
        var scenes = new Dictionary<string, EffectScene>();
        int n = 0;
        foreach (var (e, world, archive, entry) in list)
        {
            try
            {
                if (!scenes.TryGetValue(entry, out var scene))
                    scenes[entry] = scene = EffectScene.Load(GlowWeights.Load(builder.Spec, packs, archive, entry), started: false);
                var fx = new EffectInstance(scene, builder, 1e7f, n, cycleLit: true)
                {
                    Name = "Attached_" + n,
                    Position = FieldBuilder.ToGodotPoint(world.T),
                    FileSpace = ModelBuilder.ToGodot(new Xform(new Vec3(0, 0, 0), world.R, world.S)),
                };
                Show(fx, e.Bool("IsVisible", true));
                root.AddChild(fx);
                if (!byEntity.TryGetValue(e, out var mine)) byEntity[e] = mine = new List<Node3D>();
                mine.Add(fx);
                n++;
            }
            catch (Exception ex) { GD.PushWarning($"attached effect {entry}: {ex.Message}"); }
        }
        if (list.Count > 0)
            GD.Print($"field attached effects: {n} of {list.Count}: " + string.Join(", ", list.GroupBy(x => x.entity.ModelName).Select(g => g.Key + " x" + g.Count())));
        return root;
    }

    /// <summary>An effect shown or hidden by what drives it (a portal's flag, a trigger, the night): a hidden one is not drawn
    /// and not run. One out of its range (<see cref="Clip"/>) stays hidden until both allow it.</summary>
    public static void Show(Node3D fx, bool shown)
    {
        if (!GodotObject.IsInstanceValid(fx)) return;
        if (fx is EffectInstance ei) { ei.OwnShown = shown; shown &= !ei.OutOfRange; }
        Apply(fx, shown);
    }

    /// <summary>An effect out of its range from the camera (world/FieldClip), or back in it after <paramref name="missed"/>
    /// seconds. One that something else hides too, or that a trigger stopped, takes no time: its clock stands still.</summary>
    public static void Clip(Node3D fx, bool clipped, double missed)
    {
        if (!GodotObject.IsInstanceValid(fx) || fx is not EffectInstance ei) return;
        ei.OutOfRange = clipped;
        if (!clipped && ei.OwnShown && !ei.Stopped) ei.CatchUp(missed);
        Apply(ei, ei.OwnShown && !clipped);
    }

    /// <summary>Whether what drives the effect shows it, in its range or not.</summary>
    public static bool Shown(Node3D fx) => GodotObject.IsInstanceValid(fx) && (fx is EffectInstance ei ? ei.OwnShown : fx.Visible);

    static void Apply(Node3D fx, bool shown)
    {
        fx.Visible = shown;
        fx.ProcessMode = shown && fx is not EffectInstance { Stopped: true } ? Node.ProcessModeEnum.Inherit : Node.ProcessModeEnum.Disabled;
    }

    /// <summary>
    /// The shared particle systems of the switched instancings of static models (FieldBuilder.InstancedParticleBatches), one
    /// world/FieldInstancedParticles each, with each member entity's batch and copy index in <paramref name="copies"/>.
    /// </summary>
    public static Node3D BuildInstancedParticles(ModelBuilder builder, List<(EffectScene particles, List<FieldEntity> members)> batches,
                                                 Dictionary<FieldEntity, (FieldInstancedParticles batch, int copy)> copies)
    {
        var root = new Node3D { Name = "FieldInstancedParticles" };
        int n = 0;
        foreach (var (scene, members) in batches)
        {
            try
            {
                var b = new FieldInstancedParticles(builder, scene, members, n) { Name = "Instancing_" + n };
                root.AddChild(b);
                for (int i = 0; i < members.Count; i++) copies[members[i]] = (b, i);
                n++;
            }
            catch (Exception ex) { GD.PushWarning($"instanced particles {members[0].ModelName}: {ex.Message}"); }
        }
        if (n > 0) GD.Print($"field instanced particles: {n} instancings, {copies.Count} copies: " + string.Join(", ", batches.Select(b => Ms2.Ui.FieldCollision.NifLlid(b.members[0]) + " x" + b.members.Count)));
        return root;
    }

    /// <summary>
    /// The particle systems of dynamic field models (FieldBuilder.ParticleEntities). A dynamic entity is updated every tick
    /// on the game clock (FieldBuilder.IsStatic), and its NiPSParticleSystems with it, so each plays as a looping effect at the
    /// entity's position, rotation and scale, with the model's meshes left to the field draw. Each entity's effect goes into
    /// <paramref name="byEntity"/> (null: not kept): what hides with the entity (a map weapon cube's away, world/FieldCubes).
    /// </summary>
    public static Node3D BuildParticles(ModelBuilder builder, List<(FieldEntity entity, EffectScene particles)> list, IReadOnlyList<string> staticModels,
        Dictionary<FieldEntity, Node3D> byEntity = null)
    {
        var root = new Node3D { Name = "FieldParticles" };
        int n = 0;
        foreach (var (e, scene) in list)
        {
            try
            {
                var fx = new EffectInstance(scene, builder, 1e7f, n, cycleLit: true) { Name = "Particles_" + n, Position = FieldBuilder.ToGodotPoint(e.Position), FileSpace = ModelBuilder.ToGodot(e.EffectSpace) };
                root.AddChild(fx);
                if (byEntity != null) byEntity[e] = fx;
                n++;
            }
            catch (Exception ex) { GD.PushWarning($"particles {e.ModelName}: {ex.Message}"); }
        }
        if (staticModels.Count > 0) GD.Print($"field particles not run, static entities outside a switched instancing: " + string.Join(", ", staticModels.GroupBy(x => x).Select(g => g.Key + " x" + g.Count())));
        if (n > 0) GD.Print($"field particles: {n} entities, {list.Select(x => x.particles).Distinct().Sum(s => s.Systems.Count)} systems in {list.Select(x => x.particles).Distinct().Count()} models: " + string.Join(", ", list.GroupBy(x => x.entity.ModelName).Select(g => g.Key + " x" + g.Count())));
        return root;
    }
}

using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2Godot.Net;

namespace Ms2Godot.Ui;

/// <summary>
/// The effects of a window avatar (the Mushking skin preview's tail links, glide effect and mount loop effect, a mount
/// portrait's loop effect, a pet window's keep effect) in the
/// window's own scene: the client plays them through the same CEffectService as the field's (FUN_1411a49c0 with the
/// avatar's object as the actor, InsertEffect at a place), here a node in the view's own world so they draw with the
/// avatar and not in the field.
/// Nif parts are made, the field's way (<see cref="World.RegionSkills"/>' nif branch: the owner's filters, the effect
/// step's lodSkipLevel, types 1-4 hung on the actor's node, type 0 at the actor's node in the world), and chaoslight
/// parts (<see cref="ChaosLightEffect"/>, a rim light on the actor's own meshes: three pets' keep effects), and swoosh parts
/// (<see cref="SwooshEffect"/>, the strips of two mounts). The tails' links
/// and end effects and the glide rows' idle effects are nif parts only. Nothing is out of view: the window has no field
/// camera actor, and CreateEffect tests a sound's distance for kinds 5 and 6 only (effectservice.cpp:286-350), so a mount's
/// or pet's soundEvent part plays (two mounts), at the model's own place in the window's world. A looping part stays until
/// <see cref="FadeOut"/>. STILL-OPEN: the soundEvent parts of the avatar's own effects (its buffs, gems, chair) are not
/// played by the window, so a buff heard in the field is not heard twice.
/// A part's onGround is set on its root as on the field's (CNifEffect::vfunc_3, nifeffectparam.cpp:715; the snap on each
/// frame, EffectNode::UpdateWorldData, effectservice.cpp:971-983): the cast runs in the view's own world, which has no
/// colliders, so such a root stays where it was placed.
/// </summary>
public sealed partial class WindowEffects : Node3D, ITailEffects
{
    readonly PackSet packs;
    readonly ModelBuilder builder;
    readonly EffectTable table;
    readonly Dictionary<string, EffectScene> scenes = new(StringComparer.OrdinalIgnoreCase);
    readonly NifCache.Lease lease = new();
    readonly Dictionary<int, List<Node3D>> kept = new();
    readonly Dictionary<int, List<(int Voice, bool DoNotStop)>> keptSounds = new();
    readonly List<EffectPart> playParts = new();
    int nextHandle = 1, seed;

    /// <summary>The parts made so far (for the checks).</summary>
    public int Spawned { get; private set; }

#if MS2_TESTHOOKS
    /// <summary>The effects' own builder (for the checks: its texture counts).</summary>
    internal ModelBuilder Builder => builder;
#endif

    /// <summary>The effects' own builder on <paramref name="spec"/>: the window builder's look order (the shared UI
    /// builder, <see cref="ModelBuilder.Ui"/>) has no effect textures, so effect meshes look theirs up as the field's
    /// effects do (the model textures, then Effect.m2d, <see cref="FieldBuilder"/>), the map archive aside.</summary>
    public WindowEffects(PackSet packs, NifSpec spec)
    {
        this.packs = packs;
        builder = new ModelBuilder(spec, packs) { TextureArchives = new[] { ModelBuilder.TextureArchive, "Resource/Model/Effect" } };
        table = EffectTable.For(packs);
        Name = "WindowEffects";
    }

    Node3D ITailEffects.LinkRoot => this;

#if MS2_TESTHOOKS
    /// <summary>The parts and the sound voices of a kept effect (for the checks).</summary>
    internal IReadOnlyList<Node3D> KeptNodes(int handle) => kept.TryGetValue(handle, out var n) ? n : Array.Empty<Node3D>();
    internal int KeptSounds(int handle) => keptSounds.TryGetValue(handle, out var s) ? s.Count : 0;
#endif

    /// <summary>A kept effect on <paramref name="actor"/>: its handle, 0 when no part was made.</summary>
    public int SpawnOn(string effect, Node3D actor, int casterKind) => Keep(effect, actor, casterKind, false);

    /// <summary>The same; with <paramref name="sound"/> its soundEvent parts play too, stopped with it.</summary>
    public int SpawnOn(string effect, Node3D actor, int casterKind, bool sound) => Keep(effect, actor, casterKind, sound);

    int Keep(string effect, Node3D actor, int casterKind, bool sound)
    {
        if (string.IsNullOrEmpty(effect) || actor == null || !IsInstanceValid(actor) || !IsInsideTree()) return 0;
        List<(int Voice, bool DoNotStop)> sounds = sound ? new() : null;
        var nodes = Play(effect, Xform.Identity, actor, casterKind, sounds);
        if (nodes == null && sounds is not { Count: > 0 }) return 0;
        int h = nextHandle++;
        kept[h] = nodes ?? new();
        if (sounds is { Count: > 0 }) keptSounds[h] = sounds;
        return h;
    }

    /// <summary>InsertEffect on <paramref name="actor"/>: a one-shot effect on it, kept by nothing (its own life ends it).</summary>
    public void InsertOn(string effect, Node3D actor, int casterKind)
    {
        if (string.IsNullOrEmpty(effect) || actor == null || !IsInstanceValid(actor) || !IsInsideTree()) return;
        Play(effect, Xform.Identity, actor, casterKind);
    }

    /// <summary>A model nif of the Effect archive (<paramref name="entry"/>, the archive's lower case entry) hung on
    /// <paramref name="actor"/>'s own root, kept (its handle, 0 when the file is missing) until <see cref="FadeOut"/>: the
    /// instrument row's asset of StatePlayInstrument (CNifLoadingService::Load of FUN_140cc2ba0("Effect", asset), AttachChild
    /// under the owner entity's scene root and Update(0), stateplayinstrumentdata.cpp:282-298). It is no effect part: no
    /// effect xml, no lod tags; its active controllers loop while it hangs (<see cref="TimeCtl.Runs"/>).</summary>
    public int HangModel(string entry, Node3D actor) => HangModel(CombatLayer.EffectArchive, entry, actor);

    /// <summary>A model nif of any archive (<paramref name="archive"/>, its lower case <paramref name="entry"/>) hung on
    /// <paramref name="actor"/>'s own root as <see cref="HangModel(string, Node3D)"/>: the fishing rod's chair of StateFishing::EquipRod
    /// (CNifLoadingService::Load of the row's "Data/Resource/Model/Item/..." path, AvatarPC::AddExternalNode for a window avatar,
    /// statefishingdata.cpp:500-509).</summary>
    public int HangModel(string archive, string entry, Node3D actor)
    {
        if (string.IsNullOrEmpty(entry) || actor == null || !IsInstanceValid(actor) || !IsInsideTree()) return 0;
        var sc = ModelScene(archive, entry);
        if (sc == null) return 0;
        var fx = new EffectInstance(sc, builder, 1e7f, seed++) { Name = "WindowModel_" + seed };
        actor.AddChild(fx);
        int h = nextHandle++;
        kept[h] = new List<Node3D> { fx };
        Spawned++;
        return h;
    }

    /// <summary>A one-shot effect at a place in the window's world (client space), owned by nothing.</summary>
    public void Insert(string effect, Xform at, bool always, int randomIndex, int casterKind)
    {
        if (!string.IsNullOrEmpty(effect) && IsInsideTree()) Play(effect, at, null, casterKind);
    }

    /// <summary>FUN_1411a68f0: a kept effect's parts shown or hidden.</summary>
    public void SetVisible(int handle, bool visible)
    {
        if (!kept.TryGetValue(handle, out var nodes)) return;
        foreach (var n in nodes)
            if (IsInstanceValid(n)) n.Visible = visible;
    }

    /// <summary>FUN_1411a6060 / FUN_1411a67f0: a kept effect stopped (at once for 0 seconds, else faded over seconds).</summary>
    public void FadeOut(int handle, float seconds)
    {
        if (!kept.Remove(handle, out var nodes)) return;
        StopSounds(handle);
        foreach (var n in nodes)
        {
            if (!IsInstanceValid(n)) continue;
            if (seconds <= 0 || !IsInsideTree()) { n.QueueFree(); continue; }
            if (n is EffectInstance fx) { fx.StartFadeOut(seconds); continue; }
            n.QueueFree();
        }
    }

    /// <summary>Whether a kept effect's handle still names parts (for the checks).</summary>
    public bool IsKept(int handle) => kept.ContainsKey(handle);

    /// <summary>CSoundEventEffect::vfunc_5 (soundeventmgr.cpp:612-626): a stopped effect's sounds stop at once, a doNotStop one
    /// 10 s later.</summary>
    void StopSounds(int handle)
    {
        if (!keptSounds.Remove(handle, out var sounds)) return;
        foreach (var (voice, doNotStop) in sounds) FieldAudio.Instance?.StopEffectSound(voice, doNotStop);
    }

    public override void _ExitTree()
    {
        foreach (var sounds in keptSounds.Values)
            foreach (var (voice, doNotStop) in sounds) FieldAudio.Instance?.StopEffectSound(voice, doNotStop);
        keptSounds.Clear();
        kept.Clear();
        lease.Dispose();
        scenes.Clear();
    }

    List<Node3D> Play(string xml, Xform at, Node3D actor, int casterKind, List<(int Voice, bool DoNotStop)> sounds = null)
    {
        var all = table.Get(xml);
        if (all == null) return null;
        var owner = EffectOwners.Of(casterKind, actor);
        var parts = EffectRandom.PlayList(all, 0, EffectRandom.Tick, playParts, owner);
        List<Node3D> nodes = null;
        foreach (var part in parts)
        {
            if (part.SkippedFor(owner)) continue;   // CEffectParam::vfunc_7 (effectservice.cpp:245-259)
            if (part.TypeId == EffectSkipTable.TypeChaosLight)
            {
                // ChaosLightEffect::vfunc_3: none without an owner; the layers leave the meshes with the node
                if (ChaosLightEffect.Make(part, actor) is not { } light) continue;
                actor.AddChild(light);
                (nodes ??= new()).Add(light);
                Spawned++;
                continue;
            }
            if (part.TypeId == EffectSkipTable.TypeSwoosh)
            {
                // CSwooshEffect on the actor (none on a place, swoosheffectparam.cpp:293-295)
                if (actor == null || SwooshEffect.Make(all, part, actor, casterKind, builder, Scene) is not { } sw) continue;
                actor.AddChild(sw);
                (nodes ??= new()).Add(sw);
                Spawned++;
                continue;
            }
            if (part.Type == "soundEvent" && part.SoundEvent != null)
            {
                if (sounds == null || actor == null) continue;
                int voice = FieldAudio.Instance?.PlayEffectSound(part, owner, actor.GlobalPosition, actor) ?? 0;
                if (voice != 0) sounds.Add((voice, part.DoNotStop));
                continue;
            }
            if (part.Type != "nif" || string.IsNullOrEmpty(part.FilePath)) continue;
            // lodSkipLevel above the effect step: the part is not made (CNifEffect::vfunc_3, nifeffectparam.cpp:768-771)
            if (EffectLod.PartSkipped(part.LodSkipLevel, EffectLod.Step)) continue;
            var sc = Scene(part.FilePath);
            if (sc == null) continue;
            EffectAttach.Hung hung = default;
            if (actor != null && part.AttachKind != 0 && !EffectAttach.Hang(part, actor, out hung)) continue;
            var local = new Xform(new Vec3(part.Translate[0], part.Translate[1], part.Translate[2]),
                DummyWorld.EulerXyz(part.Rotation[0], part.Rotation[1], part.Rotation[2]), part.Scale <= 0 ? 1 : part.Scale);
            float duration = part.Loop ? 1e7f : part.Duration;
            var fx = new EffectInstance(sc, builder, duration, seed++, part.UseLighting, true, part.Duration <= 0)
            {
                Name = "WindowEffect_" + seed,
                Delay = part.StartDelay,
                OffFadeOut = part.OffFadeOut,
                LoopPeriod = part.LoopPeriod,
            };
            fx.Bird = BirdMovement.For(part);
            if (actor != null && part.AttachKind == 0)
            {
                // AttachToOwnerNode (nifeffectparam.cpp:1044): in the world at the actor's node, not following it
                fx.FileSpace = ModelBuilder.ToGodot(at.Compose(local));
                fx.Transform = GlobalTransform.AffineInverse() * CombatLayer.ActorPlace(part, actor);
                if (part.OnGround) fx.PlaceOnGround(fx.Transform, this);
                AddChild(fx);
            }
            else if (actor != null)
            {
                fx.FileSpace = hung.OwnTransform ? ModelBuilder.ToGodot(at.Compose(local)) : Transform3D.Identity;
                fx.Transform = hung.Place;
                if (part.OnGround) fx.PlaceOnGround(hung.Place, hung.Host);
                hung.Host.AddChild(fx);
            }
            else
            {
                fx.FileSpace = ModelBuilder.ToGodot(at.Compose(local));
                if (part.OnGround) fx.PlaceOnGround(Transform3D.Identity, this);
                AddChild(fx);
            }
            (nodes ??= new()).Add(fx);
            Spawned++;
        }
        return nodes;
    }

    // a nif attached as it is, not as an effect: its own cache key, as the effect of the same file starts every controller
    EffectScene ModelScene(string archive, string entry)
    {
        entry = entry.Replace('\\', '/').ToLowerInvariant();
        string key = archive.ToLowerInvariant() + "/" + entry;
        if (scenes.TryGetValue(key, out var sc)) return sc;
        return scenes[key] = NifCache.Model(packs, "plainscene:" + key, NifCache.CacheClass.DependTime, lease, () =>
        {
            if (!packs.Exists(archive, entry)) return null;
            try { return EffectScene.Load(GlowWeights.Load(builder.Spec, packs, archive, entry), started: false); }
            catch (Exception ex) { GD.PushWarning($"window model {archive}/{entry}: {ex.Message}"); return null; }
        });
    }

    EffectScene Scene(string nifPath)
    {
        string entry = nifPath.Replace('\\', '/').ToLowerInvariant();
        if (scenes.TryGetValue(entry, out var sc)) return sc;
        return scenes[entry] = CombatLayer.SharedScene(packs, builder, entry, NifCache.CacheClass.DependTime, lease, "window effect");
    }
}

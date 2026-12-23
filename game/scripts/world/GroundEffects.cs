using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2Godot.Net;

namespace Ms2Godot.World;

/// <summary>
/// The visual half of CGroundEffectDataManager::PlayEffects (@0x141377420): each effect file a ground action picks (the steps' and
/// StateLand's "land", e.g. CH/Common/Tile/default/default_e_land.xml) goes to CEffectService::InsertEffect at the character. Its nif
/// parts play here through the effect scene runtime, at the character's feet and facing, not attached (attachToNode false), for the
/// part's duration after its startDelay, and its vibrate parts shake the camera. The sound parts play in FootstepSounds.
/// </summary>
public partial class GroundEffects : Node3D
{
    const string EffectArchive = "Resource/Model/Effect";
    readonly PackSet packs;
    readonly ModelBuilder builder;
    readonly EffectTable table;
    readonly Dictionary<string, EffectScene> scenes = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>The field's hold on the effect scenes played here (NifCache); null holds nothing.</summary>
    public NifCache.Lease Lease;
    int seed;
    public int Played;

    public GroundEffects(PackSet packs, ModelBuilder builder)
    {
        this.packs = packs; this.builder = builder; table = EffectTable.For(packs);
        Name = "GroundEffects";
    }

    readonly List<Ms2.Formats.World.EffectPart> playParts = new();

    /// <summary>The kind of the character the effects play at (1 the own PC, 3 another PC's): a vibrate part shakes the camera
    /// only for one not of kind 3 (<see cref="CameraShakes.Makes"/>).</summary>
    public int CasterKind = EffectOwner.KindMyPc;

    /// <summary>Plays the nif parts of an effect file at a Godot point, turned by <paramref name="yawRadians"/> about the up axis.</summary>
    public void Play(string effectFile, Vector3 at, float yawRadians)
    {
        var parts = table.Get(effectFile);
        if (parts == null) return;
        // a random part makes one child (CRandomEffect::vfunc_3, randomeffectparam.cpp:143-178)
        foreach (var part in Ms2.Formats.World.EffectRandom.PlayList(parts, 0, Ms2.Formats.World.EffectRandom.Tick, playParts))
        {
            if (part.TypeId == EffectSkipTable.TypeVibrate) { CameraShakes.Play(parts, part, EffectOwner.OfKind(CasterKind)); continue; }
            if (part.Type != "nif" || string.IsNullOrEmpty(part.FilePath)) continue;
            // lodSkipLevel above the effect step: the part is not made (CNifEffect::vfunc_3, nifeffectparam.cpp:768-771)
            if (Ms2.Formats.World.EffectLod.PartSkipped(part.LodSkipLevel, Ms2.Formats.World.EffectLod.Step)) continue;
            var sc = Scene(part.FilePath);
            if (sc == null) continue;
            float s = part.Scale <= 0 ? 1 : part.Scale;
            var q = new Quaternion(Vector3.Back, Mathf.DegToRad(part.Rotation[2])) * new Quaternion(Vector3.Up, Mathf.DegToRad(part.Rotation[1])) * new Quaternion(Vector3.Right, Mathf.DegToRad(part.Rotation[0]));
            // a finished effect of the same scene, duration, lighting and shadow is played again (Restart) in place of a new one
            var bin = BinOf(sc, part.Duration, part.UseLighting, part.UseShadow);
            bool reuse = bin.Free.Count > 0;
            var fx = reuse ? bin.Free.Pop() : new EffectInstance(sc, builder, part.Duration, seed++, part.UseLighting, true, part.Duration <= 0);
            if (!reuse && part.UseShadow) fx.CastShadows();
            fx.Position = at; fx.Rotation = new Vector3(0, yawRadians, 0);
            fx.FileSpace = new Transform3D(new Basis(q).Scaled(new Vector3(s, s, s)), new Vector3(part.Translate[0], part.Translate[1], part.Translate[2]));
            // onGround (EffectNode::UpdateWorldData, effectservice.cpp:971-983): the root on the ground below it, at the start
            // and on each step; a kept effect played again for a part without it stops snapping
            if (part.OnGround) fx.PlaceOnGround(fx.Transform, this);
            else if (reuse) fx.SetOnGround(false, default);
            fx.Bird = Ms2.Formats.World.BirdMovement.For(part);   // the part's lerp (nifeffectparam.cpp:693-702); a reused one takes the new part's
            if (reuse) fx.Restart(part.StartDelay);
            else { fx.Delay = part.StartDelay; fx.Release = bin.Release; Built++; }
            AddChild(fx);
            Played++;
        }
    }

    /// <summary>The effects built so far (the rest of <see cref="Played"/> were finished ones played again).</summary>
    public int Built;
    /// <summary>The finished effects taken back to be played again.</summary>
    public int Released;

    /// <summary>The finished effects of one scene, duration, lighting and shadow, out of the tree, and the callback that takes one back
    /// (EffectInstance.Release), made once per bin. A scene's other durations and lightings chain on <see cref="Next"/>.</summary>
    sealed class Bin
    {
        public readonly float Duration;
        public readonly bool UseLighting, UseShadow;
        public Bin Next;
        public readonly Stack<EffectInstance> Free = new();
        public readonly Action<EffectInstance> Release;
        public Bin(GroundEffects owner, float duration, bool useLighting, bool useShadow)
        {
            Duration = duration;
            UseLighting = useLighting;
            UseShadow = useShadow;
            Release = fx => { owner.RemoveChild(fx); Free.Push(fx); owner.Released++; };
        }
    }
    // keyed by the scene alone (a reference key), so the lookup runs the shared precompiled code; a value tuple key with
    // the duration and lighting made a generic instance compiled at its first step
    readonly Dictionary<EffectScene, Bin> pool = new();

    Bin BinOf(EffectScene sc, float duration, bool useLighting, bool useShadow)
    {
        pool.TryGetValue(sc, out var first);
        for (var b = first; b != null; b = b.Next)
            if (b.Duration == duration && b.UseLighting == useLighting && b.UseShadow == useShadow) return b;
        var bin = new Bin(this, duration, useLighting, useShadow) { Next = first };
        pool[sc] = bin;
        return bin;
    }

    /// <summary>The kept effects are out of the tree, so nothing frees them with this node.</summary>
    public override void _Notification(int what)
    {
        if (what != NotificationPredelete) return;
        foreach (var first in pool.Values)
            for (var bin = first; bin != null; bin = bin.Next)
                while (bin.Free.Count > 0) bin.Free.Pop().Free();
    }

    // the scenes by the part's path as written, so a step makes no entry string; one scene per entry
    readonly Dictionary<string, EffectScene> byPath = new(StringComparer.Ordinal);

    EffectScene Scene(string nifPath)
    {
        if (byPath.TryGetValue(nifPath, out var sc)) return sc;
        string entry = nifPath.Replace('\\', '/').ToLowerInvariant();
        if (!scenes.TryGetValue(entry, out sc))
        {
            // the process's scene of the file (CombatLayer.SharedScene), held by the field
            scenes[entry] = sc = Ms2Godot.Net.CombatLayer.SharedScene(packs, builder, entry, NifCache.CacheClass.DependTime, Lease, "ground effect");
        }
        return byPath[nifPath] = sc;
    }
}

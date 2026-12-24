using System;
using System.Collections.Generic;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Options;
using Ms2.Formats.World;

namespace Ms2Godot.Net;

/// <summary>
/// The finished effects of a layer whose plays keep no handle (<see cref="CombatLayer"/>: hits, casts, magic ends), out of the
/// tree, to be played again: a hit then makes no node, material or particle buffer. A play of the same nif with the same
/// lighting, danger colour and shadow takes one as the constructor leaves a new one (<see cref="EffectInstance.Again"/>), so
/// what is drawn is the same; only its random stream goes on where the last play left it. An effect with a count of copies
/// (<see cref="EffectReferRings{T}"/>) keeps its counted place when it comes here; the place names it no longer.
/// At most <see cref="Cap"/> are kept, the oldest one goes first. A child of the layer's node, freed with it.
/// </summary>
internal sealed partial class EffectPool : Node
{
    /// <summary>The finished effects kept at most: about a second of the plays of a crowd on one target.</summary>
    internal const int Cap = 96;

    readonly Dictionary<EffectScene, List<EffectInstance>> free = new();   // by the scene alone: a reference key
    readonly LinkedList<EffectInstance> order = new();                    // by age, the oldest first; the nodes are the effects' own
    readonly Action<EffectInstance> release;
    /// <summary>Effects built, played again and dropped over the cap so far (the checks and the bench).</summary>
    internal int Built, Reused, Dropped;
    internal int Count => order.Count;
#if MS2_TESTHOOKS
    /// <summary>The bench only (HitEffectCrowdPerfCheck): every play builds a new effect, the cost before the pool.</summary>
    internal static bool Paused;
#else
    const bool Paused = false;
#endif

    public EffectPool()
    {
        Name = "EffectPool";
        release = Take;
    }

    /// <summary>The effect of a play: past its count of copies the oldest one in play (<see cref="EffectInstance.For"/>), else a
    /// finished one as new, else a new one; it comes back here when it ends.</summary>
    internal EffectInstance For(EffectPart part, int casterKind, EffectScene scene, ModelBuilder mb, float duration, bool danger, EffectOpacityGroup opacityGroup)
    {
        var fx = EffectInstance.For(part, casterKind, scene, mb, duration, NewSeed(), danger, opacityGroup, Paused ? null : this);
        if (!Paused) fx.Release = release;
        return fx;
    }

    /// <summary>The latest finished effect that <paramref name="part"/> can play, as new and out of here; null for none.</summary>
    internal EffectInstance Kept(EffectPart part, EffectScene scene, ModelBuilder mb, float duration, bool danger, EffectOpacityGroup opacityGroup)
    {
        if (!free.TryGetValue(scene, out var list)) return null;
        for (int i = list.Count - 1; i >= 0; i--)
        {
            var fx = list[i];
            if (!fx.Again(part, scene, mb, duration, danger, opacityGroup)) continue;
            list.RemoveAt(i);
            order.Remove(fx.PoolSlot);
            Reused++;
            return fx;
        }
        return null;
    }

    static int NewSeed() => (int)(GD.Randi() & 0x7fffffff);

    void Take(EffectInstance fx)
    {
        // an effect on an actor of another layer (the own player) can outlive this one
        if (!IsInstanceValid(this) || IsQueuedForDeletion()) { fx.QueueFree(); return; }
        fx.LeavePlay();
        fx.GetParent()?.RemoveChild(fx);
        if (order.Count >= Cap)
        {
            var old = order.First.Value;
            order.RemoveFirst();
            var olds = free[old.PoolScene];
            olds.Remove(old);
            if (olds.Count == 0) free.Remove(old.PoolScene);   // a nif not played any more holds no parsed scene here
            old.Free();
            Dropped++;
        }
        if (!free.TryGetValue(fx.PoolScene, out var list)) free[fx.PoolScene] = list = new();
        list.Add(fx);
        order.AddLast(fx.PoolSlot ??= new LinkedListNode<EffectInstance>(fx));
    }

    /// <summary>The kept effects are out of the tree, so nothing frees them with this node.</summary>
    public override void _Notification(int what)
    {
        if (what != NotificationPredelete) return;
        foreach (var fx in order) if (IsInstanceValid(fx)) fx.Free();
        order.Clear();
        free.Clear();
    }
}

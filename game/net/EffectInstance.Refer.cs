using System.Collections.Generic;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Options;
using Ms2.Formats.World;

namespace Ms2Godot.Net;

/// <summary>
/// A nif part's myReferCount and otherReferCount (<see cref="EffectReferRings{T}"/>): CNifLoadingService::Load (@0x141551ea0,
/// nifeffectparam.cpp:2404-2422) gives the play past the count the oldest copy, detached from its parent, with an identity
/// transform and updated at time 0. The older effect keeps nothing of it. Loops and a count of -1 do not occur in the data with a count.
/// </summary>
public sealed partial class EffectInstance
{
    static readonly EffectReferRings<EffectInstance> refer = new();
    /// <summary>Counted plays that took over a copy still in play, and those that had it freed and built their own (another
    /// lighting or danger colour, which are set as an effect is built).</summary>
    public static long ReferTaken, ReferReplaced;

    /// <summary>The kept effect's lists that name this part: a play that takes it over takes it out of them, so the older
    /// effect's later stop, fade or visibility leaves it alone.</summary>
    internal List<Node3D> KeptIn;
    internal List<EffectInstance> OnNodeIn;

    /// <summary>The effect of a nif part for a caster of <paramref name="casterKind"/>: a new one, or past the part's count the
    /// oldest copy of its nif, as new (no placement, delay or owner; the caller sets them and adds it to its host).</summary>
    internal static EffectInstance For(EffectPart part, int casterKind, EffectScene scene, ModelBuilder mb, float duration, int seed, bool danger, EffectOpacityGroup opacityGroup)
    {
        int count = part.ReferCount(casterKind);
        if (count <= 0) return Made();
        bool own = casterKind == EffectOwner.KindMyPc;
        var old = refer.Take(part.ReferKey, own, count);
        EffectInstance fx = null;
        if (old != null && IsInstanceValid(old) && !old.Finished && !old.IsQueuedForDeletion())
        {
            if (old.TakeOver(part, scene, mb, duration, danger, opacityGroup)) { fx = old; ReferTaken++; }
            else { old.LeaveKept(); old.Finished = true; old.QueueFree(); ReferReplaced++; }
        }
        fx ??= Made();
        refer.Put(part.ReferKey, own, count, fx);
        return fx;

        EffectInstance Made()
        {
            var made = new EffectInstance(scene, mb, duration, seed, part.UseLighting, true, part.Duration <= 0, danger: danger, opacityGroup: opacityGroup);
            if (part.UseShadow) made.CastShadows();
            return made;
        }
    }

    /// <summary>The counted copies are forgotten: the field they play in goes.</summary>
    internal static void ForgetCounted() => refer.Clear();

    void LeaveKept()
    {
        KeptIn?.Remove(this);
        OnNodeIn?.Remove(this);
        KeptIn = null; OnNodeIn = null;
    }

    /// <summary>This effect, still in play, as the constructor leaves a new one for <paramref name="part"/>: out of the tree and
    /// of its older effect, nothing of its placement, owner, fade or end time kept. False when it was built otherwise.</summary>
    bool TakeOver(EffectPart part, EffectScene scene, ModelBuilder mb, float duration, bool danger, EffectOpacityGroup opacityGroup)
    {
        if (this.scene != scene || this.mb != mb || useLighting != part.UseLighting || this.danger != danger || cycleLit || casts != part.UseShadow || actorSkel != null) return false;
        GetParent()?.RemoveChild(this);
        LeaveKept();
        SetLife(duration, part.Duration <= 0);
        Release = null;
        NotForceStop = OffFadeOut = LoopPart = AttachNode = false;
        GlowLights = GlowOwnLight = false;
        OffViewRadius = 0; offView = false;
        LoopPeriod = 0;
        Visible = true;
        Transform = Transform3D.Identity;
        FileSpace = Transform3D.Identity;
        Bird = null;
        SetOnGround(false, default);
        SetOpacityGroup(opacityGroup);
        OwnCasts();
        Restart(0);
        return true;
    }
}

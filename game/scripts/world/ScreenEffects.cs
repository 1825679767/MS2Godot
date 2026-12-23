using Godot;
using Ms2.Formats.Pack;
using Ms2.Formats.World;

namespace Ms2Godot.World;

/// <summary>
/// ApplyEffect's map of the full-screen post effects (applyeffect.cpp:237-300), keyed by the kind: monochrome, radialBlur,
/// screenMasking, gaussianBlur, postShimmer. One effect of a kind runs at a time: a new one takes the place of the one before at
/// once, held or fading, and the later end of the one replaced finds another effect in its place and does nothing
/// (FUN_1409a3f80's type test, :297). The picture of the one replaced stays as it was until the new one starts
/// (<see cref="ScreenEffectNode"/>). Effects of different kinds run together, in the client's step order
/// (<see cref="ScreenPassNode"/>). The field's effect player (<see cref="RegionSkills"/>) owns it and its nodes, so a map
/// change, a reconnect or a leave ends every effect (ClearEffects, scenestategame.cpp:1322, worldservice_1.cpp:10134);
/// <see cref="Current"/> is the running field's, for the hits' and casts' effects (<c>CombatLayer</c>).
/// </summary>
public sealed class ScreenEffects
{
    /// <summary>The running field's effects; null outside one.</summary>
    public static ScreenEffects Current { get; private set; }

    readonly Node3D host;
    readonly PackSet packs;
    readonly ScreenEffectNode[] running = new ScreenEffectNode[EffectSkipTable.TypePostShimmer + 1];   // by kind

    public ScreenEffects(Node3D host, PackSet packs) { this.host = host; this.packs = packs; }

    /// <summary>The host is in the tree: its effects are the running ones.</summary>
    public void Enter() => Current = this;
    /// <summary>The host leaves the tree; the next field's may already be the running ones.</summary>
    public void Leave() { if (Current == this) Current = null; }

    /// <summary>The effects of a kind (<see cref="EffectSkipTable"/>'s type number) running now, null for none.</summary>
    public Node3D Running(int kind)
    {
        var n = kind >= 0 && kind < running.Length ? running[kind] : null;
        return GodotObject.IsInstanceValid(n) && !n.IsQueuedForDeletion() ? n : null;
    }

    /// <summary>Starts a post effect part (CPostEffect::vfunc_3 @0x140dbcfd0, ApplyEffect::AddEffect) and gives its node, null
    /// when the part is refused (<see cref="EffectPostParam.Makes"/>). The node ends by itself or by <see cref="RequestEnd"/>;
    /// <paramref name="kept"/> says that the caller will ask for it.</summary>
    public Node3D Play(EffectPart part, in EffectOwner owner, bool kept)
    {
        if (!EffectPostParam.Makes(part, owner, kept)) return null;
        if (part.ScreenMask != null)
        {
            // When ReduceFlashing is on, carry the outgoing limiter state across to avoid a 1-frame snap to 0.
            Ms2.Ui.Accessibility.FlashLimiter.ScreenMaskLimiter? carry = Settings.ReduceFlashing
                && Running(EffectSkipTable.TypeScreenMasking) is ScreenMaskEffectNode mask ? mask.LimiterState : null;
            return Start(EffectSkipTable.TypeScreenMasking, new ScreenMaskEffectNode(part.ScreenMask, packs, carry));
        }
        return Start(part.ScreenPass.Kind, new ScreenPassNode(part.ScreenPass, packs));
    }

    ScreenEffectNode Start(int kind, ScreenEffectNode next)
    {
        next.TakePlaceOf(Running(kind) as ScreenEffectNode);
        host.AddChild(running[kind] = next);
        return next;
    }

    /// <summary>Takes back a looping effect just made for an insert that keeps no id: the one it replaced is the running one
    /// again. Nothing for another node, one that has started or one that is not the running one.</summary>
    public void TakeBack(Node3D node)
    {
        if (node is not ScreenEffectNode { Loops: true } n || !GodotObject.IsInstanceValid(n)) return;
        for (int kind = 0; kind < running.Length; kind++)
            if (running[kind] == n && !n.Started) { running[kind] = n.GiveBack(); n.QueueFree(); return; }
    }

    /// <summary>Asks a post effect's node to end by its own fade out; false for any other node.</summary>
    public static bool RequestEnd(Node3D node)
    {
        if (node is not ScreenEffectNode n) return false;
        if (!n.Replaced) n.RequestEnd();
        return true;
    }
}

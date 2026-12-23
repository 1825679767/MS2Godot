using Godot;
using Ms2.Formats.Pack;
using Ms2.Formats.World;

namespace Ms2Godot.World;

/// <summary>
/// ApplyEffect's map of the full-screen post effects (applyeffect.cpp:237-300), keyed by the kind: monochrome, radialBlur,
/// screenMasking, gaussianBlur, postShimmer. One effect of a kind runs at a time: a new one takes the place of the one before at
/// once, held or fading, and the later end of the one replaced finds another effect in its place and does nothing
/// (FUN_1409a3f80's type test, :297). Effects of different kinds run together, in the client's step order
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
    readonly ScreenPassNode[] passes = new ScreenPassNode[EffectSkipTable.TypePostShimmer + 1];
    ScreenMaskEffectNode mask;

    public ScreenEffects(Node3D host, PackSet packs) { this.host = host; this.packs = packs; }

    /// <summary>The host is in the tree: its effects are the running ones.</summary>
    public void Enter() => Current = this;
    /// <summary>The host leaves the tree; the next field's may already be the running ones.</summary>
    public void Leave() { if (Current == this) Current = null; }

    /// <summary>The effects of a kind (<see cref="EffectSkipTable"/>'s type number) running now, null for none.</summary>
    public Node3D Running(int kind)
    {
        Node3D n = kind == EffectSkipTable.TypeScreenMasking ? mask : kind >= 0 && kind < passes.Length ? passes[kind] : null;
        return GodotObject.IsInstanceValid(n) && !n.IsQueuedForDeletion() ? n : null;
    }

    /// <summary>Starts a post effect part (CPostEffect::vfunc_3 @0x140dbcfd0, ApplyEffect::AddEffect) and gives its node, null
    /// when the part is refused (<see cref="EffectPostParam.Makes"/>). The node ends by itself or by <see cref="RequestEnd"/>.</summary>
    public Node3D Play(EffectPart part, in EffectOwner owner)
    {
        if (!EffectPostParam.Makes(part, owner)) return null;
        if (part.ScreenMask != null)
        {
            // When ReduceFlashing is on, carry the outgoing limiter state across to avoid a 1-frame snap to 0.
            Ms2.Ui.Accessibility.FlashLimiter.ScreenMaskLimiter? carry = Settings.ReduceFlashing && GodotObject.IsInstanceValid(mask) ? mask.LimiterState : null;
            var next = new ScreenMaskEffectNode(part.ScreenMask, packs, carry);
            Drop(mask);
            host.AddChild(mask = next);
            return next;
        }
        int kind = part.ScreenPass.Kind;
        var pass = new ScreenPassNode(part.ScreenPass, packs);
        Drop(passes[kind]);
        host.AddChild(passes[kind] = pass);
        return pass;
    }

    static void Drop(Node3D old)
    {
        if (!GodotObject.IsInstanceValid(old)) return;
        old.QueueFree();
    }

    /// <summary>Asks a post effect's node to end by its own fade out; false for any other node.</summary>
    public static bool RequestEnd(Node3D node)
    {
        if (node is ScreenMaskEffectNode m) { m.RequestEnd(); return true; }
        if (node is ScreenPassNode p) { p.RequestEnd(); return true; }
        return false;
    }
}

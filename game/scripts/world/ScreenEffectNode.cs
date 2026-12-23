using Godot;

namespace Ms2Godot.World;

/// <summary>
/// A full-screen post effect while it runs (<see cref="ScreenMaskEffectNode"/>, <see cref="ScreenPassNode"/>) and its change of
/// place with another of its kind. ApplyEffect::AddEffect (applyeffect.cpp:237-300) only puts the new effect in the kind's slot:
/// the post step stays on with the values the effect before it left, until the new one starts after its start delay and sets its
/// own. So the replaced node stops running but keeps its picture, and the new one frees it when it starts. A new effect that is
/// asked to end before it has started turns the step off, and the picture goes with it.
/// </summary>
public abstract partial class ScreenEffectNode : Node3D
{
    ScreenEffectNode before;   // the replaced one whose picture stays until this one starts

    /// <summary>Another effect of the kind has taken its place: a later request to end does nothing.</summary>
    public bool Replaced { get; private set; }
    /// <summary>Its start delay is over.</summary>
    public bool Started { get; private protected set; }
    /// <summary>The part loops: only a request ends it.</summary>
    public abstract bool Loops { get; }
    /// <summary>CScreenEffectBase::vfunc_3 through CEffectService::FUN_1411a6060: the fade out.</summary>
    public abstract void RequestEnd();

    /// <summary>Takes the place of the running one of its kind, null for none.</summary>
    internal virtual void TakePlaceOf(ScreenEffectNode old)
    {
        if (old == null) return;
        before = old;
        old.Replaced = true;
        old.SetProcess(false);
    }

    /// <summary>The replaced one runs again in this one's place; null when there was none.</summary>
    internal ScreenEffectNode GiveBack()
    {
        var old = before;
        before = null;
        if (!IsInstanceValid(old)) return null;
        old.Replaced = false;
        old.SetProcess(true);
        return old;
    }

    /// <summary>This one has started, or never will: the picture it replaced goes, and with it the one that waited for it.</summary>
    private protected void FreeReplaced()
    {
        for (var old = before; IsInstanceValid(old);)
        {
            var next = old.before;
            old.before = null;
            old.QueueFree();
            old = next;
        }
        before = null;
    }
}

using System.Collections.Generic;
using System.Diagnostics;
using Godot;

namespace Ms2Godot.World;

/// <summary>
/// The hide of a breakable's actor, CBreakableObject::FUN_140ae07d0 (@0x140ae07d0, breakableobject.cpp:755-776). Hiding runs
/// the alpha of the model's root from 1 to 0 in 500 ms (FUN_140ae1e80, :99-107: two keys, a straight line), its shadow off
/// as the fade starts (UpdateShadow(0), :791-795), and when the timer ends Update sets IsVisible false (:429-434). Showing
/// drops a running fade and puts the alpha, the shadow and IsVisible back at once.
/// The alpha is <see cref="NodeFade"/>'s, as an npc's death fade: the meshes are collected once at the start, a frame sets
/// one instance uniform per mesh. The fades running together share one blended copy per material (a room of boxes is a few
/// models many times over), let go with the last of them. Nothing runs while no fade does.
/// <para>
/// A trigger can hide a whole room at once. A start and an end touch every mesh of the actor, so a frame makes at most
/// <see cref="PerFrame"/> of each: the ones after them stand as they were for a few frames more (5 for the last of 48), then join at the alpha
/// their own time has reached, and one that has faded out waits for its end unseen. The fade's time is not moved.
/// </para>
/// </summary>
public sealed partial class ActorFades : Node
{
    public const double Seconds = 0.5;
    /// <summary>The fades started, and the ones ended, on one frame.</summary>
    public const int PerFrame = 8;
    // SetNodeAlpha takes the fade off at 1: the start, which already blends and casts nothing, is the value below it
    static readonly float Start = System.MathF.BitDecrement(1f);

    sealed class Run
    {
        public FieldNpcs.TriggerActor Actor;
        public readonly List<MeshInstance3D> Meshes = new();
        public double At;
        public bool Begun, Out;   // its meshes fade; they are at alpha 0 already, only its end is left
    }

    readonly List<Run> runs = new();
    readonly Stack<Run> spare = new();
    readonly Dictionary<ShaderMaterial, ShaderMaterial> copies = new();
    int started;   // on this frame

    /// <summary>The fades running now.</summary>
    public int Running => runs.Count;
    /// <summary>The blended copies the running fades share.</summary>
    internal int Copies => copies.Count;
    /// <summary>For the checks: what the last frame's step took (ms).</summary>
    internal double StepMs;

    public override void _Ready() => SetProcess(runs.Count > 0);

    /// <summary>FUN_140ae07d0(0). An actor not shown stays so; one that is fading starts again.</summary>
    public void Hide(FieldNpcs.TriggerActor a)
    {
        if (!a.Visible) return;
        if (!IsInsideTree()) { a.Visible = false; return; }
        var run = Find(a);
        if (run == null)
        {
            run = spare.Count > 0 ? spare.Pop() : new Run();
            run.Actor = a;
            runs.Add(run);
        }
        run.At = 0;
        run.Out = false;
        if (run.Begun) NodeFade.Set(run.Meshes, Start, copies);
        else if (started < PerFrame) Begin(run);
        SetProcess(true);
    }

    void Begin(Run run)
    {
        started++;
        run.Begun = true;
        if (!IsInstanceValid(run.Actor.Root)) return;   // gone with its field
        NodeFade.Collect(run.Actor.Root, run.Meshes);
        NodeFade.Set(run.Meshes, AlphaAt(run.At), copies);
    }

    static float AlphaAt(double at) => System.Math.Clamp((float)(1 - at / Seconds), 0f, Start);

    /// <summary>FUN_140ae07d0(1).</summary>
    public void Show(FieldNpcs.TriggerActor a)
    {
        if (Find(a) is { } run) End(run);
        a.Visible = true;
    }

    Run Find(FieldNpcs.TriggerActor a)
    {
        for (int i = 0; i < runs.Count; i++) if (runs[i].Actor == a) return runs[i];
        return null;
    }

    void End(Run run)
    {
        if (run.Begun) NodeFade.Set(run.Meshes, 1f);
        runs.Remove(run);
        run.Meshes.Clear();
        run.Actor = null;
        run.Begun = run.Out = false;
        spare.Push(run);
        if (runs.Count > 0) return;
        foreach (var copy in copies.Values) copy.Dispose();   // no mesh draws one now
        copies.Clear();
        started = 0;
        SetProcess(false);
    }

    public override void _Process(double delta)
    {
        long t0 = Stopwatch.GetTimestamp();
        started = 0;
        int ended = 0;
        // the oldest first, so none waits behind later ones
        for (int i = 0; i < runs.Count; i++)
        {
            var run = runs[i];
            run.At += delta;
            if (run.At >= Seconds && ended < PerFrame)
            {
                ended++;
                run.Actor.Visible = false;
                End(run);
                i--;
            }
            else if (!run.Begun) { if (started < PerFrame) Begin(run); }
            else if (!run.Out)
            {
                run.Out = run.At >= Seconds;
                NodeFade.Set(run.Meshes, AlphaAt(run.At), copies);
            }
        }
        StepMs = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
    }
}

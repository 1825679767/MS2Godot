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
/// </summary>
public sealed partial class ActorFades : Node
{
    public const double Seconds = 0.5;
    // SetNodeAlpha takes the fade off at 1: the start, which already blends and casts nothing, is the value below it
    static readonly float Start = System.MathF.BitDecrement(1f);

    sealed class Run
    {
        public FieldNpcs.TriggerActor Actor;
        public readonly List<MeshInstance3D> Meshes = new();
        public double At;
    }

    readonly List<Run> runs = new();
    readonly Stack<Run> spare = new();
    readonly Dictionary<ShaderMaterial, ShaderMaterial> copies = new();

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
            NodeFade.Collect(a.Root, run.Meshes);
            runs.Add(run);
        }
        run.At = 0;
        NodeFade.Set(run.Meshes, Start, copies);
        SetProcess(true);
    }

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
        NodeFade.Set(run.Meshes, 1f);
        runs.Remove(run);
        run.Meshes.Clear();
        run.Actor = null;
        spare.Push(run);
        if (runs.Count > 0) return;
        copies.Clear();
        SetProcess(false);
    }

    public override void _Process(double delta)
    {
        long t0 = Stopwatch.GetTimestamp();
        for (int i = runs.Count - 1; i >= 0; i--)
        {
            var run = runs[i];
            run.At += delta;
            if (run.At >= Seconds) { run.Actor.Visible = false; End(run); }
            else NodeFade.Set(run.Meshes, System.MathF.Min(Start, (float)(1 - run.At / Seconds)), copies);
        }
        StepMs = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
    }
}

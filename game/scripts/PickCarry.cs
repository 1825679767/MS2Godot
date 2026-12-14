using Godot;

namespace Ms2Godot;

/// <summary>
/// Records whose actor picks (<see cref="ActorPick.Trace"/>) wait for a frame's pick budget, in arrival order. Cost (ours,
/// not the client's): a record that comes when this frame's full picks took <see cref="ActorPick.FrameBudgetMs"/> (or behind
/// one waiting) runs at the first later frame with budget left; one that waited <see cref="MaxFrames"/> frames runs then
/// with the budget still spent, its picks taking the box point unless another pick this frame shares its ray. A record
/// that started runs all its picks fully (the budget is checked between records). No allocation once the queue has grown.
/// </summary>
public sealed class PickCarry<T>
{
    /// <summary>Frames a record waits at most (a frame is ~16 ms; three are not seen).</summary>
    public const int MaxFrames = 3;

    readonly Queue<(T Item, ulong Frame)> waiting = new();
    readonly Action<T, int> run;

    /// <summary>Records run after waiting 0..<see cref="MaxFrames"/> frames.</summary>
    public readonly long[] Delays = new long[MaxFrames + 1];

    /// <summary><paramref name="run"/> takes the record and the frames it waited.</summary>
    public PickCarry(Action<T, int> run) => this.run = run;

    public int Count => waiting.Count;

    /// <summary>Runs <paramref name="item"/> now when nothing waits and the budget is not spent, else queues it and runs
    /// what may run.</summary>
    public void Add(T item)
    {
        if (waiting.Count == 0 && !ActorPick.OverBudget)
        {
            Delays[0]++;
            run(item, 0);
            return;
        }
        waiting.Enqueue((item, Engine.GetProcessFrames()));
        Pump();
    }

    /// <summary>Runs the waiting records this frame's budget allows, oldest first, and the ones that waited
    /// <see cref="MaxFrames"/> frames (box points unless shared). Once a frame, before the frame's new records.</summary>
    public void Pump()
    {
        ulong now = Engine.GetProcessFrames();
        while (waiting.Count > 0)
        {
            var (item, frame) = waiting.Peek();
            int late = (int)Math.Min(now - frame, (ulong)MaxFrames);
            bool over = ActorPick.OverBudget;
            if (over && late < MaxFrames) break;
            waiting.Dequeue();
            Delays[late]++;
            ActorPick.BoxOnly = over;
            try { run(item, late); }
            finally { ActorPick.BoxOnly = false; }
        }
    }

    /// <summary>Runs every waiting record now, oldest first, with box points unless shared: before a death or a removal,
    /// which the client reads after the records that came before it (FUN_14171cdf0 runs a record's hits and numbers as it
    /// reads it, scenestategame.cpp:5607-5659), so a carried hit lands on the living actor and its number shows.</summary>
    public void FlushBoxOnly()
    {
        if (waiting.Count == 0) return;
        ulong now = Engine.GetProcessFrames();
        ActorPick.BoxOnly = true;
        try
        {
            while (waiting.Count > 0)
            {
                var (item, frame) = waiting.Dequeue();
                int late = (int)Math.Min(now - frame, (ulong)MaxFrames);
                Delays[late]++;
                run(item, late);
            }
        }
        finally { ActorPick.BoxOnly = false; }
    }

    /// <summary>Drops the waiting records (a field change: their objects are gone).</summary>
    public void Clear() => waiting.Clear();

    public void ResetDelays() => Array.Clear(Delays);
}

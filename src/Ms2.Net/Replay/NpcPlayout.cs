using System.Numerics;

namespace Ms2.Net.Replay;

/// <summary>
/// The connection's playout delay for npc sync blocks, from the lateness the blocks show (<see cref="NpcPlayout{T}"/>).
/// A deliberate departure from the client, which applies a block the moment it is read (CNpc::ApplySyncBlock,
/// unit_14108e1e0_npcactorandvibrate.cpp:883) and draws the npc on from it along the block's velocity (CNpc::vfunc_53
/// @0x1410952f0, :2350): with a steady ping that is exact, but blocks that arrive unevenly make the drawn npc jump at
/// each block by its velocity times the change in lateness, and a late stop block lets it walk past the stop and snap back.
/// <para>
/// The delay is the high percentile (<see cref="Percentile"/>) of the recent lateness samples plus <see cref="Margin"/>,
/// 0 while that is under <see cref="Floor"/> (a steady connection plays every block at once, as the client does), and at
/// most <see cref="Max"/>. It rises at <see cref="RiseRate"/> and falls at <see cref="FallRate"/> (seconds per second), so
/// a change moves a walking npc's due points by a few units, not a jump.
/// </para>
/// </summary>
public sealed class PlayoutClock
{
    public const int Window = 128;
    public const double Percentile = 0.95, Margin = 0.005, Floor = 0.02, Max = 0.25;
    public const double RiseRate = 0.25, FallRate = 0.02;

    readonly double[] ring = new double[Window];
    readonly double[] sorted = new double[Window];
    int count, head;
    bool dirty;
    double target, typical;

    /// <summary>The current delay in seconds: a block is played this long after the time it would have come on time.</summary>
    public double Delay { get; private set; }

    /// <summary>The delay the samples ask for (<see cref="Delay"/> moves toward it).</summary>
    public double Target { get { if (dirty) Recompute(); return target; } }

    /// <summary>The median lateness of the recent samples: how late a block that cannot be stamped from its motion is taken to be.</summary>
    public double Typical { get { if (dirty) Recompute(); return typical; } }

    /// <summary>The lateness samples taken so far (all time).</summary>
    public long Samples { get; private set; }

    /// <summary>A block's lateness in seconds: how much later than its stamp it arrived.</summary>
    public void Sample(double lateness)
    {
        ring[head] = Math.Clamp(lateness, 0, 1);
        head = (head + 1) % Window;
        if (count < Window) count++;
        Samples++;
        dirty = true;
    }

    /// <summary>Moves <see cref="Delay"/> toward <see cref="Target"/> by the frame time.</summary>
    public void Tick(double dt)
    {
        double t = Target;
        if (Delay < t) Delay = Math.Min(t, Delay + RiseRate * dt);
        else if (Delay > t) Delay = Math.Max(t, Delay - FallRate * dt);
    }

    /// <summary>Starts over (a field change): no samples, no delay.</summary>
    public void Reset()
    {
        count = head = 0; dirty = false; target = typical = 0; Delay = 0;
    }

    void Recompute()
    {
        dirty = false;
        if (count < 8) { target = typical = 0; return; }
        Array.Copy(ring, sorted, count);
        Array.Sort(sorted, 0, count);
        double p = sorted[Math.Min(count - 1, (int)(Percentile * count))] + Margin;
        target = p < Floor ? 0 : Math.Min(Max, p);
        typical = sorted[count / 2];
    }
}

/// <summary>Which npc blocks the playout may hold (<see cref="NpcPlayout{T}"/>'s <c>eligible</c>).</summary>
public static class NpcBlockPlayout
{
    /// <summary>
    /// A block that only moves a standing or walking npc: block state idle 1 or walk 2, or 0 (keeps the state) for an npc
    /// standing or walking (0, 1, 2); not a jump arc (sequence -2 / -3, <see cref="NpcJumpArc"/>); an npc not dead, pushed,
    /// in a jump arc, easing or riding another actor. A hit, a skill, a stun, a talk or a ride plays at once.
    /// </summary>
    public static bool Eligible(byte blockState, short sequence, byte npcState, bool dead, bool pushed, bool arcMoving, bool eases, int rideOwner) =>
        blockState is 0 or 1 or 2
        && (blockState != 0 || npcState is 0 or 1 or 2)
        && sequence is not (-2 or -3)
        && !dead && !pushed && !arcMoving && !eases && rideOwner == 0;
}

/// <summary>
/// A per-npc playout queue for sync blocks (see <see cref="PlayoutClock"/> for why). The server sends no time with a block
/// (NpcControl 0x58), so each block is stamped from the npc's own motion: an npc that moved from the last block along its
/// velocity onto this block's point took the distance over the speed, and the block would have come that long after the
/// last one's stamp. A block off that line (a curve, a stop after a slow-down, a standing npc) is taken to be as late as
/// blocks typically are (<see cref="PlayoutClock.Typical"/>). A stamp is never after the block's arrival, nor more than <see cref="MaxLateness"/> before it.
/// <para>
/// A block that only moves the npc (<c>eligible</c>: idle or walk, no jump, hit, skill or death) is played at its stamp plus
/// the clock's delay; when that has passed already it is played at once with the time it is behind (<see cref="Apply"/>'s
/// <c>ahead</c>) so the caller can draw it that far along its velocity. Any other block, and any other event about the
/// npc, plays the npc's queued blocks first (<see cref="Flush"/>), so the order of what the server sent is kept.
/// With the delay at 0 and nothing queued a block is played as it is read, as in the client.
/// </para>
/// </summary>
public sealed class NpcPlayout<T>
{
    /// <summary>The most a stamp is put before the block's arrival.</summary>
    public const double MaxLateness = 0.4;
    /// <summary>The slowest velocity whose line stamps the next block (units per second).</summary>
    public const float MinSpeed = 20f;
    /// <summary>How far a block's point may be off the last block's line to be stamped from it: this plus 5% of the run.</summary>
    public const float LineTolerance = 15f;
    /// <summary>The most time a block is drawn ahead of its point when it is played late.</summary>
    public const float MaxAhead = 0.3f;

    struct Stamp { public Vector3 Pos, Vel; public double S; }
    struct Pending { public int Id; public T Item; public double S; }

    public readonly PlayoutClock Clock;
    readonly Dictionary<int, Stamp> stamps = new();
    readonly List<Pending> pending = new();
    readonly Dictionary<int, int> waiting = new();     // blocks waiting per npc (the ids in pending)
    readonly HashSet<int> blocked = new();             // Update: npcs with an earlier block not due yet
    readonly List<Pending> ready = new();              // Update: the due blocks, played after pending is compacted
    readonly Action<T, float> apply;
    double frame;

    /// <param name="apply">Plays a block: the block and how many seconds late it is played (0 or more).</param>
    public NpcPlayout(Action<T, float> apply, PlayoutClock clock = null)
    {
        this.apply = apply;
        Clock = clock ?? new PlayoutClock();
    }

    /// <summary>Blocks waiting.</summary>
    public int Count => pending.Count;

    /// <summary>Blocks played after a wait (counts).</summary>
    public long Held { get; private set; }

    /// <summary>
    /// A block read at <paramref name="now"/> (seconds, the caller's clock): stamped, then queued or played. The npc's
    /// queued blocks play first when this one is not <paramref name="eligible"/> or the npc has none waiting and the
    /// block is due already.
    /// </summary>
    public void Push(int id, T item, Vector3 pos, Vector3 vel, bool eligible, double now)
    {
        double s = StampOf(id, pos, vel, now);
        if (!eligible) { Flush(id); apply(item, 0f); return; }
        double due = s + Clock.Delay;
        if (due <= now && !Waiting(id)) { apply(item, Ahead(now - due)); return; }
        pending.Add(new Pending { Id = id, Item = item, S = s });
        System.Runtime.InteropServices.CollectionsMarshal.GetValueRefOrAddDefault(waiting, id, out _)++;
    }

    /// <summary>Plays every block that is due at <paramref name="now"/>, each npc's in order.</summary>
    public void Update(double now, double dt)
    {
        frame = dt;
        Clock.Tick(dt);
        if (pending.Count == 0) return;
        double delay = Clock.Delay;
        // one pass: a block is due when its time has come and no earlier block of its npc still waits; the rest keep their
        // order. The due ones play after the list is compacted, so a block pushed while one plays queues behind.
        blocked.Clear();
        int kept = 0;
        for (int i = 0; i < pending.Count; i++)
        {
            var p = pending[i];
            if (p.S + delay <= now && !blocked.Contains(p.Id)) { ready.Add(p); Unwait(p.Id); }
            else { blocked.Add(p.Id); pending[kept++] = p; }
        }
        if (ready.Count == 0) return;
        pending.RemoveRange(kept, pending.Count - kept);
        for (int i = 0; i < ready.Count; i++)
        {
            Held++;
            apply(ready[i].Item, Ahead(now - (ready[i].S + delay)));
        }
        ready.Clear();
    }

    /// <summary>Plays the npc's waiting blocks now, in order (another event about it came).</summary>
    public void Flush(int id)
    {
        if (!Waiting(id)) return;
        int i = 0;
        while (i < pending.Count)
        {
            if (pending[i].Id != id) { i++; continue; }
            var p = pending[i];
            pending.RemoveAt(i);
            Unwait(id);
            apply(p.Item, 0f);
        }
    }

    /// <summary>Plays every waiting block now (a field change, a test's end).</summary>
    public void FlushAll()
    {
        while (pending.Count > 0)
        {
            var p = pending[0];
            pending.RemoveAt(0);
            Unwait(p.Id);
            apply(p.Item, 0f);
        }
    }

    /// <summary>The npc left: its waiting blocks are dropped with its stamp.</summary>
    public void Forget(int id)
    {
        stamps.Remove(id);
        if (!waiting.Remove(id)) return;
        for (int i = pending.Count - 1; i >= 0; i--) if (pending[i].Id == id) pending.RemoveAt(i);
    }

    /// <summary>A new field: nothing waits, nothing is stamped, the delay starts at 0.</summary>
    public void Reset()
    {
        stamps.Clear();
        pending.Clear();
        waiting.Clear();
        Clock.Reset();
    }

    float Ahead(double late) => Clock.Delay > 0 ? (float)Math.Min(MaxAhead, late) : 0f;   // no playout: the block's own point, as the client

    bool Waiting(int id) => waiting.ContainsKey(id);

    void Unwait(int id)
    {
        ref int n = ref System.Runtime.InteropServices.CollectionsMarshal.GetValueRefOrNullRef(waiting, id);
        if (System.Runtime.CompilerServices.Unsafe.IsNullRef(ref n)) return;
        if (--n <= 0) waiting.Remove(id);
    }

    double StampOf(int id, Vector3 pos, Vector3 vel, double now)
    {
        double s = now - Clock.Typical;   // off the line: as late as a block typically is
        bool chained = false;
        if (stamps.TryGetValue(id, out var last))
        {
            var v = new Vector2(last.Vel.X, last.Vel.Y);
            float speed = v.Length();
            if (speed >= MinSpeed)
            {
                var d = new Vector2(pos.X - last.Pos.X, pos.Y - last.Pos.Y);
                var dir = v / speed;
                float along = Vector2.Dot(d, dir);
                float off = (d - dir * along).Length();
                if (along >= 0 && off <= LineTolerance + 0.05f * along)
                {
                    s = last.S + along / speed;
                    chained = true;
                }
            }
            s = Math.Max(s, last.S);
        }
        s = Math.Clamp(s, now - MaxLateness, now);
        if (chained) Clock.Sample(Math.Max(0, now - s - frame));   // a block is read at the frame after it came: up to a frame is not lateness
        stamps[id] = new Stamp { Pos = pos, Vel = vel, S = s };
        return s;
    }
}

/// <summary>
/// The drawn offset of an actor whose sync moved it by a small step: the actor is placed where the sync says, and the
/// step is drawn away over <see cref="Tau"/> instead of in one frame (a deliberate departure from the client, which
/// places the block's point at once, CNpc::ApplySyncBlock :883). A step of <see cref="Max"/> or more is a real move
/// (a warp, a respawn, a pull) and snaps as in the client.
/// </summary>
public struct SmoothOffset
{
    public const float Max = 150f;
    public const float Tau = 0.1f;

    /// <summary>The offset drawn now (client units, added to the synced point).</summary>
    public Vector3 Offset;

    /// <summary>The actor was moved from <paramref name="drawn"/> to <paramref name="placed"/>: the step is drawn away
    /// from now on, or snapped (returns false) when it is <see cref="Max"/> or more.</summary>
    public bool Place(Vector3 drawn, Vector3 placed)
    {
        var o = drawn - placed;
        if (o.Length() >= Max) { Offset = Vector3.Zero; return false; }
        Offset = o;
        return true;
    }

    /// <summary>The offset after <paramref name="dt"/> more seconds (exponential, zero once under 0.05 units).</summary>
    public Vector3 Step(float dt)
    {
        if (Offset == Vector3.Zero) return Offset;
        Offset *= MathF.Exp(-dt / Tau);
        if (Offset.LengthSquared() < 0.0025f) Offset = Vector3.Zero;
        return Offset;
    }

    public void Clear() => Offset = Vector3.Zero;
}

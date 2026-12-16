using System.Numerics;
using Ms2.Net.Replay;

namespace Ms2.Net.Tests;

/// <summary>One npc sync block as the server sends it: the npc, the send time, its point and velocity, and whether it only moves
/// the npc (idle or walk, no jump, hit, skill or death).</summary>
readonly record struct SimBlock(int Id, double Sent, Vector3 Pos, Vector3 Vel, bool Moves);

/// <summary>
/// The network between the server and the client: a fixed latency, a uniform jitter of ±<see cref="Jitter"/>, in-order delivery
/// (a packet never arrives before the one sent before it), and a share <see cref="Bunch"/> of packets held back until the next
/// one arrives (two packets read in one frame). Blocks sent at the same time go in one packet.
/// </summary>
readonly record struct SimNet(double Latency, double Jitter, double Bunch, int Seed = 1)
{
    public double[] Arrivals(IReadOnlyList<SimBlock> blocks)
    {
        var a = new double[blocks.Count];
        var rng = new Random(Seed);
        var starts = new List<int>();
        double prev = double.MinValue;
        for (int k = 0; k < blocks.Count; k++)
        {
            if (k > 0 && blocks[k].Sent == blocks[k - 1].Sent) { a[k] = a[k - 1]; continue; }
            starts.Add(k);
            double t = blocks[k].Sent + Latency + (rng.NextDouble() * 2 - 1) * Jitter;
            a[k] = prev = Math.Max(t, prev);
        }
        for (int g = starts.Count - 2; g >= 0; g--)
        {
            if (rng.NextDouble() >= Bunch) continue;
            int end = starts[g + 1];
            for (int k = starts[g]; k < end; k++) a[k] = a[end];
        }
        return a;
    }
}

/// <summary>What one drawing of a block stream gave, per npc-minute of drawing.</summary>
sealed class SimResult
{
    public double Frames, ErrSum, ErrMax, Minutes, MeanDelay, EndDelay, Lag;
    public long Pops, Stalls, Overshoot, Back;
    public List<double> Errors = new();
    public double MeanErr => Frames == 0 ? 0 : ErrSum / Frames;
    public double PopsPerMin => Minutes == 0 ? 0 : Pops / Minutes;
    public double P99 { get { if (Errors.Count == 0) return 0; Errors.Sort(); return Errors[Math.Min(Errors.Count - 1, (int)(0.99 * Errors.Count))]; } }

    public void Add(SimResult o)
    {
        Frames += o.Frames; ErrSum += o.ErrSum; ErrMax = Math.Max(ErrMax, o.ErrMax); Minutes += o.Minutes;
        Pops += o.Pops; Stalls += o.Stalls; Back += o.Back; Overshoot += o.Overshoot; Errors.AddRange(o.Errors);
    }

    public override string ToString() =>
        $"mean {MeanErr,6:F1} p99 {P99,6:F1} max {ErrMax,6:F1} pops/min {PopsPerMin,6:F2} stalls {Stalls,5} back {Back,5} overshoot {Overshoot,5} delay {MeanDelay * 1000,4:F0} ms";
}

/// <summary>
/// Draws a block stream the way the client does (<see cref="Mode.Client"/>: CNpc::ApplySyncBlock places the block's point when it
/// is read, CNpc::vfunc_53 moves it on by the block's velocity every frame) or through <see cref="NpcPlayout{T}"/> and
/// <see cref="SmoothOffset"/> as NpcLayer does, at 60 frames a second, and measures the drawn npcs against the server's path.
/// <para>
/// The server's path at time t is the last block sent by t moved on by its velocity. The drawn npc follows it some time behind
/// (the latency, and the playout's delay): the error of an npc is taken at the lag that fits it best, so a constant lag is not an
/// error. A pop is a frame whose drawn step is more than <see cref="PopUnits"/> off the step of the frame before (a visible
/// jump); a stall is <see cref="StallFrames"/> frames (0.1 s) or more the npc stands while the path moves; an overshoot is a frame the drawn npc is more than
/// <see cref="PopUnits"/> past a point the path stands on.
/// </para>
/// </summary>
static class PlayoutSim
{
    public enum Mode { Client, Playout }
    public const double Dt = 1.0 / 60;
    public const float PopUnits = 10f;
    public const int StallFrames = 6;

    sealed class Drawn
    {
        public Vector3 Base, Vel;
        public SmoothOffset Smooth;
        public bool Has;
        public Vector3 At => Base + Smooth.Offset;
    }

    public static SimResult Run(IReadOnlyList<SimBlock> blocks, SimNet net, Mode mode, double warm = 2)
    {
        var arrive = net.Arrivals(blocks);
        var order = Enumerable.Range(0, blocks.Count).OrderBy(k => arrive[k]).ThenBy(k => k).ToArray();
        double t0 = blocks.Min(b => b.Sent), tEnd = blocks.Max(b => b.Sent) + net.Latency + net.Jitter + 1;
        int frames = (int)((tEnd - t0) / Dt) + 1;
        var ids = blocks.Select(b => b.Id).Distinct().ToArray();
        var state = ids.ToDictionary(id => id, _ => new Drawn());
        var drawn = ids.ToDictionary(id => id, _ => new Vector3[frames]);
        var jump = ids.ToDictionary(id => id, _ => new float[frames]);
        var has = ids.ToDictionary(id => id, _ => new bool[frames]);
        NpcPlayout<int> playout = null;
        if (mode == Mode.Playout)
            playout = new NpcPlayout<int>((k, late) =>
            {
                var b = blocks[k];
                var d = state[b.Id];
                var to = b.Pos + b.Vel * late;
                if (d.Has && playout.Clock.Delay > 0 && b.Moves && d.Smooth.Place(d.At, to)) { }
                else d.Smooth.Clear();
                d.Base = to; d.Vel = b.Vel; d.Has = true;
            });
        int next = 0;
        double delaySum = 0;
        for (int f = 0; f < frames; f++)
        {
            double t = t0 + f * Dt;
            while (next < order.Length && arrive[order[next]] <= t)
            {
                int k = order[next++];
                var b = blocks[k];
                if (playout != null) playout.Push(b.Id, k, b.Pos, b.Vel, b.Moves, t);
                else { var d = state[b.Id]; d.Base = b.Pos; d.Vel = b.Vel; d.Has = true; }
            }
            playout?.Update(t, Dt);
            delaySum += playout?.Clock.Delay ?? 0;
            foreach (var id in ids)
            {
                var d = state[id];
                if (!d.Has) continue;
                drawn[id][f] = d.At;
                has[id][f] = true;
                d.Base += d.Vel * (float)Dt;
                d.Smooth.Step((float)Dt);
            }
            // a step more than PopUnits off the step of the frame before is a pop
            foreach (var id in ids)
            {
                if (!has[id][f] || f == 0 || !has[id][f - 1]) continue;
                var own = f >= 2 && has[id][f - 2] ? drawn[id][f - 1] - drawn[id][f - 2] : Vector3.Zero;
                jump[id][f] = Flat(drawn[id][f] - drawn[id][f - 1] - own).Length();
            }
        }
        var r = new SimResult { MeanDelay = delaySum / frames, EndDelay = playout?.Clock.Delay ?? 0 };
        var byId = blocks.GroupBy(b => b.Id).ToDictionary(g => g.Key, g => g.OrderBy(b => b.Sent).ToArray());
        double lagSum = 0; int lagN = 0;
        foreach (var id in ids)
        {
            var path = byId[id];
            double first = path[0].Sent + warm;
            Vector3? Truth(double at)
            {
                if (at < path[0].Sent) return null;
                int lo = 0, hi = path.Length - 1;
                while (lo < hi) { int mid = (lo + hi + 1) / 2; if (path[mid].Sent <= at) lo = mid; else hi = mid - 1; }
                return path[lo].Pos + path[lo].Vel * (float)(at - path[lo].Sent);
            }
            double best = net.Latency, bestErr = double.MaxValue;
            for (double lag = Math.Max(0, net.Latency - 0.05); lag <= net.Latency + 0.4; lag += 0.005)
            {
                double s = 0; int n = 0;
                for (int f = 0; f < frames; f += 3)
                {
                    double t = t0 + f * Dt;
                    if (!has[id][f] || t - lag < first) continue;
                    var tr = Truth(t - lag);
                    if (tr == null) continue;
                    s += Flat(drawn[id][f] - tr.Value).Length(); n++;
                }
                if (n > 0 && s / n < bestErr) { bestErr = s / n; best = lag; }
            }
            lagSum += best; lagN++;
            var one = new SimResult();
            Vector3? prevTruth = null; int prevF = -1, still = 0;
            for (int f = 0; f < frames; f++)
            {
                double t = t0 + f * Dt;
                if (!has[id][f] || t - best < first) { prevTruth = null; continue; }
                var tr = Truth(t - best);
                if (tr == null) { prevTruth = null; continue; }
                float e = Flat(drawn[id][f] - tr.Value).Length();
                one.Frames++; one.ErrSum += e; one.ErrMax = Math.Max(one.ErrMax, e); one.Errors.Add(e);
                if (jump[id][f] > PopUnits) one.Pops++;
                if (prevTruth != null && prevF == f - 1)
                {
                    var step = Flat(tr.Value - prevTruth.Value);
                    var dstep = Flat(drawn[id][f] - drawn[id][f - 1]);
                    if (step.Length() > 0.5f && dstep.Length() < 0.05f) { if (++still == StallFrames) one.Stalls++; }
                    else still = 0;
                    if (step.Length() > 0.5f && Vector3.Dot(dstep, Vector3.Normalize(step)) < -0.3f) one.Back++;
                    if (step.Length() < 0.01f && e > PopUnits) one.Overshoot++;
                }
                prevTruth = tr; prevF = f;
            }
            one.Minutes = one.Frames * Dt / 60;
            r.Add(one);
        }
        r.Lag = lagN == 0 ? 0 : lagSum / lagN;
        return r;
    }

    static Vector3 Flat(Vector3 v) => new(v.X, v.Y, 0);

    /// <summary>
    /// Npcs walking and standing as the server sends them: a block at every start, stop, turn and speed change, and while walking
    /// or standing one every <paramref name="moveCadence"/> or <paramref name="standCadence"/> seconds; the blocks lie on the path
    /// (the server's drift tolerance).
    /// </summary>
    public static List<SimBlock> Walkers(int npcs, double seconds, int seed, float minSpeed = 120, float maxSpeed = 250,
        double moveCadence = 0.3, double standCadence = 0.4)
    {
        var rng = new Random(seed);
        var all = new List<SimBlock>();
        for (int id = 1; id <= npcs; id++)
        {
            var pos = new Vector3(rng.Next(-2000, 2000), rng.Next(-2000, 2000), 0);
            double t = rng.NextDouble() * 0.5;
            float heading = (float)(rng.NextDouble() * Math.PI * 2);
            while (t < seconds)
            {
                bool walk = rng.NextDouble() < 0.7;
                double len = walk ? 0.8 + rng.NextDouble() * 2.5 : 0.4 + rng.NextDouble() * 1.6;
                heading += (float)((rng.NextDouble() - 0.5) * 2.5);
                float speed = walk ? minSpeed + (float)rng.NextDouble() * (maxSpeed - minSpeed) : 0f;
                var vel = new Vector3(MathF.Cos(heading), MathF.Sin(heading), 0) * speed;
                double cad = walk ? moveCadence : standCadence;
                for (double u = 0; u < len && t + u < seconds; u += cad)
                    all.Add(new SimBlock(id, Math.Round(t + u, 4), pos + vel * (float)u, vel, true));
                pos += vel * (float)len;
                t += len;
            }
        }
        all.Sort((a, b) => a.Sent.CompareTo(b.Sent));
        return all;
    }
}

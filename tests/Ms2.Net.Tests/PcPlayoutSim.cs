using System.Numerics;
using Ms2.Net.Replay;

namespace Ms2.Net.Tests;

/// <summary>
/// Other players as the client draws them (<see cref="RemotePcStates"/> on the fake body of <see cref="RemotePcStatesTests"/>),
/// fed through <see cref="SimNet"/>: senders that run in one of the eight key directions and stand, each sending a run record
/// every <c>cadence</c> seconds (its m_fTime) and one stand record when it stops, nothing while it stands. The records go out
/// one per packet, or in batches every <c>batch</c> seconds (the sender's own bunching). The drawn PCs are measured against
/// the sender's path as <see cref="PlayoutSim"/> measures npcs, with the PC's run steps (350 units a second) under the pop limit.
/// </summary>
static class PcPlayoutSim
{
    public const double Dt = 1.0 / 60;
    public const float PopUnits = 15f;
    const float Speed = 350f;

    readonly record struct Seg(double Start, double Len, Vector2 Move);
    readonly record struct Send(int Id, double Sent, double At, int State, Vector2 Move, float Time);

    // the camera of RemotePcStatesTests (its flat view (1, 1)/sqrt 2): forward and left of a key direction
    static readonly Vector3 Fwd = Vector3.Normalize(new Vector3(1, 1, 0)), Left = Vector3.Normalize(new Vector3(-1, 1, 0));

    static Vector3 Dir(Vector2 move) => move == Vector2.Zero ? Vector3.Zero : Vector3.Normalize(Fwd * move.Y + Left * move.X);

    sealed class Sender
    {
        public Vector3 Start;
        public List<Seg> Segs = new();

        public Vector3 At(double t)
        {
            var p = Start;
            foreach (var s in Segs)
            {
                if (t <= s.Start) break;
                p += Dir(s.Move) * Speed * (float)Math.Min(s.Len, t - s.Start);
            }
            return p;
        }
    }

    static List<Sender> Senders(int pcs, double seconds, int seed)
    {
        var rng = new Random(seed);
        var all = new List<Sender>();
        for (int k = 0; k < pcs; k++)
        {
            var s = new Sender { Start = new Vector3(rng.Next(-3000, 3000), rng.Next(-3000, 3000), 0) };
            double t = 0.5 + rng.NextDouble() * 0.5;
            var last = Vector2.Zero;
            while (t < seconds)
            {
                bool run = rng.NextDouble() < 0.7;
                var move = Vector2.Zero;
                if (run) do { move = new Vector2(rng.Next(-1, 2), rng.Next(-1, 2)); } while (move == Vector2.Zero || move == last);
                double len = run ? 0.6 + rng.NextDouble() * 2.4 : 0.4 + rng.NextDouble() * 1.6;
                s.Segs.Add(new Seg(t, Math.Min(len, seconds - t), move));
                last = move;
                t += len;
            }
            all.Add(s);
        }
        return all;
    }

    static List<Send> Records(List<Sender> senders, double cadence, double batch)
    {
        var all = new List<Send>();
        for (int id = 0; id < senders.Count; id++)
        {
            var segs = senders[id].Segs;
            for (int g = 0; g < segs.Count; g++)
            {
                var s = segs[g];
                if (s.Move == Vector2.Zero)
                {
                    if (g > 0 && segs[g - 1].Move != Vector2.Zero) all.Add(new Send(id, SentAt(s.Start, batch), s.Start, 1, Vector2.Zero, (float)cadence));
                    continue;
                }
                for (double u = 0; u < s.Len - 1e-6; u += cadence)
                {
                    double at = s.Start + u;
                    all.Add(new Send(id, SentAt(at, batch), at, 2, s.Move, (float)Math.Min(cadence, s.Len - u)));
                }
            }
        }
        all.Sort((a, b) => a.Sent != b.Sent ? a.Sent.CompareTo(b.Sent) : a.At.CompareTo(b.At));
        return all;
    }

    // a record goes out at its start, or with the sender's next batch
    static double SentAt(double at, double batch) => Math.Round(batch > 0 ? Math.Ceiling((at + 1e-6) / batch) * batch : at, 4);

    /// <summary>Draws <paramref name="pcs"/> senders for <paramref name="seconds"/> through <paramref name="net"/>, as the client
    /// (<paramref name="playout"/> false) or with the playout; the result also carries the client's snaps (<see cref="RemotePcStates.Snaps"/>).</summary>
    public static SimResult Run(int pcs, double seconds, int seed, double cadence, double batch, SimNet net, bool playout, out int snaps, out int smoothed)
    {
        var senders = Senders(pcs, seconds, seed);
        var sends = Records(senders, cadence, batch);
        // the network: records sent at the same time go in one packet (SimNet), each packet one arrival
        var blocks = sends.Select(s => new SimBlock(s.Id * 100000 + (int)Math.Round(s.Sent * 1000), s.Sent, Vector3.Zero, Vector3.Zero, true)).ToList();
        var arrive = net.Arrivals(blocks);
        var order = Enumerable.Range(0, sends.Count).OrderBy(k => arrive[k]).ThenBy(k => k).ToArray();
        var clock = playout ? new PlayoutClock() : null;
        var bodies = new RemotePcStatesTests.Body[pcs];
        var states = new RemotePcStates[pcs];
        for (int k = 0; k < pcs; k++)
        {
            bodies[k] = new RemotePcStatesTests.Body { Position = senders[k].Start };
            states[k] = new RemotePcStates(bodies[k]) { Playout = clock };
            states[k].Spawn();
            for (int f = 0; f < 6; f++) states[k].Update((float)Dt);
            states[k].SequenceEnded(RemotePcStates.ActJumpLand);
        }
        double tEnd = seconds + net.Latency + net.Jitter + 1;
        int frames = (int)(tEnd / Dt) + 1;
        var drawn = new Vector3[pcs, frames];
        int next = 0;
        double delaySum = 0;
        for (int f = 0; f < frames; f++)
        {
            double t = f * Dt;
            while (next < order.Length && arrive[order[next]] <= t)
            {
                var s = sends[order[next++]];
                var pos = senders[s.Id].At(s.At);
                states[s.Id].Receive(RemotePcStatesTests.Rec(s.State, s.State == 2 ? 0x18 : 1, pos, s.Move, s.Time));
            }
            clock?.Tick(Dt);
            delaySum += clock?.Delay ?? 0;
            for (int k = 0; k < pcs; k++)
            {
                states[k].Update((float)Dt);
                drawn[k, f] = bodies[k].Position + states[k].DrawOffset;
            }
        }
        snaps = states.Sum(s => s.Snaps);
        smoothed = states.Sum(s => s.Smoothed);
        var r = new SimResult { MeanDelay = delaySum / frames, EndDelay = clock?.Delay ?? 0 };
        for (int k = 0; k < pcs; k++)
        {
            var path = senders[k];
            double first = 1.5;
            double best = net.Latency, bestErr = double.MaxValue;
            for (double lag = Math.Max(0, net.Latency - 0.05); lag <= net.Latency + 0.4; lag += 0.005)
            {
                double sum = 0; int n = 0;
                for (int f = 0; f < frames; f += 3)
                {
                    double t = f * Dt;
                    if (t - lag < first || t - lag > seconds) continue;
                    sum += Flat(drawn[k, f] - path.At(t - lag)).Length(); n++;
                }
                if (n > 0 && sum / n < bestErr) { bestErr = sum / n; best = lag; }
            }
            var one = new SimResult();
            for (int f = 2; f < frames; f++)
            {
                double t = f * Dt;
                if (t - best < first || t - best > seconds) continue;
                float e = Flat(drawn[k, f] - path.At(t - best)).Length();
                one.Frames++; one.ErrSum += e; one.ErrMax = Math.Max(one.ErrMax, e); one.Errors.Add(e);
                var jump = Flat(drawn[k, f] - drawn[k, f - 1] - (drawn[k, f - 1] - drawn[k, f - 2])).Length();
                if (jump > PopUnits) one.Pops++;
                var step = Flat(path.At(t - best) - path.At(t - best - Dt));
                var dstep = Flat(drawn[k, f] - drawn[k, f - 1]);
                if (step.Length() > 0.5f && Vector3.Dot(dstep, Vector3.Normalize(step)) < -0.3f) one.Back++;
                if (step.Length() < 0.01f && e > PopUnits) one.Overshoot++;
            }
            one.Minutes = one.Frames * Dt / 60;
            r.Add(one);
        }
        return r;
    }

    static Vector3 Flat(Vector3 v) => new(v.X, v.Y, 0);
}

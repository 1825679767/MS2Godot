using Godot;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Net.Replay;
using Ms2Godot.Net;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/npc_playout.tscn) of an npc walking and standing as the server sends it (a block at every start,
/// stop and turn, one every 0.3 s while walking and 0.4 s while standing), read through NpcLayer at 60 frames a second:
/// - on a steady connection every block puts the npc on its point the frame it is read, as CNpc::ApplySyncBlock (@0x1410918e0) does;
/// - on a connection whose blocks come up to 50 ms early or late, 2% of them a packet late, the drawn npc makes no jump of more than
///   10 units in a frame against its motion, and never stands more than 10 units past a point where the server's npc stands
///   (the client draws each block's point when it is read, so it jumps by the velocity times the change in lateness, and walks
///   past a late stop and back: a deliberate departure, see NpcPlayout);
/// - a block 600 units off the path right after the jittery walk still snaps the npc there in one frame;
/// - a block that keeps the state (0) for an npc in its hit state plays at once, not after the delay.
/// Quits with 0 when all hold, else 1.
/// </summary>
public partial class NpcPlayoutCheck : Node3D
{
    const float Dt = 1f / 60f;

    readonly struct Sent
    {
        public readonly double At; public readonly short X, Vx;
        public Sent(double at, float x, float vx) { At = at; X = (short)Mathf.RoundToInt(x); Vx = (short)Mathf.RoundToInt(vx); }
    }

    public override void _Ready()
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        var table = new Ms2.Formats.World.NpcTable(packs);
        var fails = new System.Collections.Generic.List<string>();
        int npcId = 0;
        foreach (int id in new[] { 21000001, 21000002, 21000003, 11000001 })
            if (table.Find(id) != null) { npcId = id; break; }
        if (npcId == 0) { GD.Print("npc playout: FAIL no npc row"); GetTree().Quit(1); return; }

        // the server's npc: walks 3 s at 200, stands 1.2 s, walks back 2.4 s at 150, stands, ... for 24 s
        var path = new System.Collections.Generic.List<Sent>();
        {
            double t = 0; float x = 0; int leg = 0;
            float[] speeds = { 200f, 0f, -150f, 0f, 250f, 0f, -200f, 0f };
            double[] lens = { 3, 1.2, 2.4, 0.8, 2.0, 1.0, 3.0, 1.6 };
            while (t < 24)
            {
                float v = speeds[leg % speeds.Length]; double len = lens[leg % lens.Length];
                double cad = v == 0 ? 0.4 : 0.3;
                for (double u = 0; u < len - 1e-6; u += cad) path.Add(new Sent(t + u, x + v * (float)u, v));
                x += v * (float)len; t += len; leg++;
            }
        }

        string Run(string name, double jitter, double bunch, int obj, out int pops, out float overshoot, out float placeOff, out NpcLayer npcs)
        {
            npcs = new NpcLayer(packs, builder, table, this);
            npcs.Add(new NpcAddedEvent(0, new FieldAddNpc { ObjectId = obj, NpcId = npcId }));
            var rng = new System.Random(5);
            var arrive = new double[path.Count];
            double prev = 0;
            for (int k = 0; k < path.Count; k++) arrive[k] = prev = System.Math.Max(prev, path[k].At + 0.3 + (rng.NextDouble() * 2 - 1) * jitter);
            for (int k = path.Count - 2; k >= 0; k--) if (rng.NextDouble() < bunch) arrive[k] = arrive[k + 1];
            pops = 0; overshoot = 0; placeOff = 0;
            float x1 = float.NaN, x2 = float.NaN;
            int next = 0;
            for (int f = 0; f * Dt < 25.5; f++)
            {
                double t = f * Dt;
                while (next < path.Count && arrive[next] <= t)
                {
                    var s = path[next++];
                    npcs.Move(new NpcMovedEvent(0, new NpcSync { ObjectId = obj, Position = new Vector3S(s.X, 0, 0), Velocity = new Vector3S(s.Vx, 0, 0) }));
                    if (jitter == 0) placeOff = Mathf.Max(placeOff, Mathf.Abs(X(npcs, obj) - s.X));
                }
                npcs.Process(Dt);
                float x = X(npcs, obj);
                if (t > 5 && !float.IsNaN(x2) && Mathf.Abs((x - x1) - (x1 - x2)) > 10f) pops++;
                x2 = x1; x1 = x;
                // the server's npc stands from a stop block's send time until the next block's; the drawn one is checked once
                // the stop is surely read (latency plus jitter plus a packet)
                int k0 = LastSent(path, t - 0.3 - jitter - 0.35);
                if (t > 5 && k0 >= 1 && path[k0].Vx == 0 && path[k0 - 1].Vx != 0)
                {
                    float dir = Mathf.Sign(path[k0 - 1].Vx);
                    overshoot = Mathf.Max(overshoot, (x - path[k0].X) * dir);
                }
            }
            return $"{name}: pops {pops}, overshoot {overshoot:F1}" + (jitter == 0 ? $", block place error {placeOff:F2}" : "");
        }

        string steady = Run("steady", 0, 0, 1, out int pops0, out _, out float place0, out _);
        if (place0 > 0.01f) fails.Add($"on a steady connection a block did not put the npc on its point: {place0:F2} off");
        if (pops0 != 0) fails.Add($"on a steady connection the npc jumped {pops0} times");
        string jittery = Run("50 ms jitter, 2% a packet late", 0.05, 0.02, 2, out int pops1, out float over1, out _, out var layer);
        if (pops1 != 0) fails.Add($"the drawn npc jumped {pops1} times on a jittery connection");
        if (over1 > 10f) fails.Add($"the drawn npc stood {over1:F1} past a stop point");

        // a warp: right after the jittery walk the npc is sent 600 units away (an idle block); it is drawn there in one frame
        string warp;
        {
            float before = X(layer, 2);
            layer.Move(new NpcMovedEvent(0, new NpcSync { ObjectId = 2, Position = new Vector3S(-600, 0, 0) }));
            float maxStep = 0, last = before;
            for (int f = 0; f < 30; f++) { layer.Process(Dt); float x = X(layer, 2); maxStep = Mathf.Max(maxStep, Mathf.Abs(x - last)); last = x; }
            warp = $"warp from {before:F0}: at {last:F1}, largest frame step {maxStep:F0}";
            if (Mathf.Abs(last + 600) > 0.5f) fails.Add($"the warp block did not put the npc at -600: {last:F1}");
            else if (maxStep < 500f) fails.Add($"the warp was drawn as a slide (largest frame step {maxStep:F0}), not a snap");
        }
        // a block that keeps the state (state 0) for an npc in its hit state is no walk: it plays at once, not after the delay
        string kept;
        {
            var tail = new byte[13];
            System.Buffers.Binary.BinaryPrimitives.WriteSingleLittleEndian(tail, 1f);   // a 1 s hit
            layer.Move(new NpcMovedEvent(0, new NpcSync { ObjectId = 2, Position = new Vector3S(-600, 0, 0), State = 0xd, Serial = 1, Tail = tail }));
            layer.Process(Dt);
            byte state = layer.StateOf(2);
            layer.Move(new NpcMovedEvent(0, new NpcSync { ObjectId = 2, Position = new Vector3S(-560, 0, 0), Serial = 1 }));
            layer.Process(Dt);
            float x = X(layer, 2);
            kept = $"delay {layer.PlayoutDelay * 1000:0} ms, state {state:x} keep block at {x:F1}";
            if (layer.PlayoutDelay <= 0) fails.Add("no playout delay after the jittery walk");
            else if (state != 0xd) fails.Add($"the hit block left the npc in state {state:x}");
            else if (Mathf.Abs(x + 560) > 0.5f) fails.Add($"a state-keeping block for a hit npc waited for the delay: at {x:F1}, not -560");
        }
        GD.Print($"npc playout: npc {npcId}, {steady}; {jittery}; {warp}; {kept}, {(fails.Count == 0 ? "ok" : "FAIL " + string.Join("; ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    static float X(NpcLayer npcs, int obj) => npcs.Info(obj)?.root.Position.X ?? float.NaN;

    static int LastSent(System.Collections.Generic.List<Sent> path, double t)
    {
        int k = -1;
        for (int i = 0; i < path.Count && path[i].At <= t; i++) k = i;
        return k;
    }
}

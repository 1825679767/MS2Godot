using Ms2.Net.Replay;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The per-frame steps of the npc states NpcLayer runs each frame for every npc in them: the hit timeline (StateHitNPC's
/// height and end), the spawn and removal fades, the skill state's loop keys (and the walk of all its keys) and the regen state allocate nothing per frame
/// once warmed up.
/// </summary>
public class NpcStateStepAllocTests
{
    const int Npcs = 100, Frames = 600;
    const double Dt = 1.0 / 60;

    static readonly List<(double time, string text)> Keys = new()
    {
        (0.1, "fx_a"), (0.2, "loopstart"), (0.25, "startLoopKeepEffect"), (0.3, "fx_b"), (0.32, "Hit_01"), (0.35, "endLoopKeepEffect"),
        (0.6, "loopend"), (0.7, "fx_c"), (0.75, "Hit_02"), (0.8, "end"),
    };
    static readonly string[] Points = { "Hit_01", "Hit_01", "Hit_02" };
    static readonly Dictionary<string, string> Tags = new(StringComparer.Ordinal) { ["fx_a"] = "a.xml", ["fx_b"] = "b.xml", ["fx_c"] = "c.xml" };

    sealed class Counter : NpcCastLoop.IKeys
    {
        public int N;
        public void TagEffect(int owner, string key) => N++;
        public void LoopEffect(int owner, bool start) => N++;
        public void LoopKeep(int owner, int key) => N++;
        public int Attacks;
        public void Attack(int owner, int attack) { N++; Attacks++; }
    }

    [Test]
    public void TheNpcStateStepsAllocateNothingPerFrame()
    {
        var counter = new Counter();
        var hits = new NpcHitState[Npcs];
        var fades = new AlphaFade[Npcs];
        var loops = new NpcCastLoop[Npcs];
        var regens = new NpcRegenState[Npcs];
        var names = new[] { "Regen_A", "Regen_B" };
        for (int k = 0; k < Npcs; k++)
        {
            hits[k] = new NpcHitState();
            hits[k].Enter(new NpcHitData(0.1f, 0.5f, 100f, k % 2 == 0), 0f, 0f);
            fades[k] = k % 2 == 0 ? AlphaFade.In(0) : AlphaFade.Out(0);
            loops[k] = new NpcCastLoop();
            // half with the sequence's keys walked through a sink (the tag, loop and loop keep effects and the attacks)
            if (k % 2 == 0) loops[k].Begin(3, false, 0, 0f, 1f, 0.2f, 0.6f);
            else loops[k].Begin(3, false, 0, 0f, 1f, 0.2f, 0.6f, Keys, 1.0, Tags, Points, counter, k);
            regens[k] = new NpcRegenState();
            regens[k].Enter(1000 + k, true, 0);
        }
        float sink = 0;
        void Frame(double now)
        {
            for (int k = 0; k < Npcs; k++)
            {
                sink += hits[k].Height((float)now);
                if (hits[k].Update((float)now) == NpcHitState.Step.Hold && now > 0.4) hits[k].OnSequenceEnd(false);
                sink += fades[k].Over(now) ? 1f : fades[k].Alpha(now);
                sink += loops[k].Step(now, (uint)(now * 1000));
                if (regens[k].Update(now * 1000) == NpcRegenState.Step.Show) sink += 1;
                if (NpcRegenState.EndsState("Regen_A", names)) sink += 1;
            }
        }
        for (int f = 0; f < 60; f++) Frame(f * Dt);       // warm-up (the JIT's first calls)
        // each window (Alloc.Least: the least of 5) casts the key-walked sequences anew at its first frame, outside the count, so
        // that every window plays keys and fires attacks: a per-key allocation shows in all of them, and a window that played
        // none would read 0 whatever the keys cost. The counters are read around the frames and checked after the last read.
        int frame = 60;
        long bytes = Alloc.Least(() =>
        {
            double t0 = frame * Dt;
            for (int k = 1; k < Npcs; k += 2) loops[k].Begin(3, false, t0, 0f, 1f, 0.2f, 0.6f, Keys, 1.0, Tags, Points, counter, k);
            int keysBefore = counter.N, attacksBefore = counter.Attacks;
            // summed per frame: one read pair around the whole loop read a constant 24 B (one minimal object) under some JIT
            // layouts while every frame's own pair read 0, so the loop's bookkeeping stays out of the count
            long window = 0;
            for (int end = frame + Frames; frame < end; frame++)
            {
                long before = GC.GetAllocatedBytesForCurrentThread();
                Frame(frame * Dt);
                window += GC.GetAllocatedBytesForCurrentThread() - before;
            }
            Assert.That(counter.N, Is.GreaterThan(keysBefore), "the walked casts played keys in the measured frames");
            Assert.That(counter.Attacks, Is.GreaterThan(attacksBefore), "the walked casts fired attacks in the measured frames");
            return window;
        });
        TestContext.WriteLine($"npc state steps: {Npcs} npcs x {Frames} frames, {bytes} bytes ({sink}, {counter.N} key effects)");
        Assert.That(bytes, Is.Zero);
    }
}

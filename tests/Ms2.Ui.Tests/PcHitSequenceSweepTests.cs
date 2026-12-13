using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Net.Replay;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// Every hit sequence of the PC bodies (male and female, every weapon prefix: the sequences named Damg, the fly sequence
/// Jump_FlyDamg_A and the down sequence Damg_C among them) under StateHit (statehit.cpp:65-175) as <see cref="StateHitTimeline"/>
/// runs it for the own PC: EndOfSequence comes from the kf's "end" key (NiActorManager.cpp:1079-1093, once per pass of a looping
/// kf), so a hit ends at the later of its key and its duration, a down hit plays Damg_C then and ends at Damg_C's own key. The
/// fly sequence's kf loops: waiting for its clip to stop left a lifting hit (a spring trap's push) flying for good. A sequence
/// without the key never throws EndOfSequence, in the client too: those are counted. StateHit (vfunc_4) plays the hit data's
/// animation instead when the body has it (StateHitData.Animation, the skills' pushAnimation): every one of those is swept too,
/// two of them (Push_A, Emotion_Dance_E) looping kfs the old clip-stop wait left stuck the same way.
/// </summary>
[DataFixture]
public class PcHitSequenceSweepTests
{
    const string Arc = "Resource/Model/Character";
    const float Dt = 1f / 60f, Duration = 0.2f;
    static readonly string[] Bodies = { "male/male.kfm", "female/female.kfm" };
    /// <summary>Data animations the sweep must reach on some body (hit_picks lists them as the skills' push animations).</summary>
    static readonly string[] DataFloor = { "Push_A", "Emotion_Dance_E", "Emotion_Sleep_A", "GM_Skill_Love_A" };

    [Test, GameData]
    public void EveryPcHitSequenceEndsTheHitStateAtTheClientsTime()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var spec = new NifSpec(NifXml());
        var dataAnims = PushAnimations(GameTables.Shared(packs, "en").SkillDamage);
        var dataSwept = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        int seqs = 0, loops = 0, holds = 0, runs = 0;
        var bad = new List<string>();
        foreach (var body in Bodies)
        {
            if (!packs.Exists(Arc, body)) { bad.Add($"{body}: missing"); continue; }
            var kfm = KfmFile.Load(packs.Read(Arc, body));
            string folder = body[..body.LastIndexOf('/')];
            var cache = new Dictionary<string, KfAnimation>(StringComparer.Ordinal);
            KfAnimation Kf(string name)
            {
                if (cache.TryGetValue(name, out var c)) return c;
                var q = kfm.ByName(name);
                string entry = q == null ? null : $"{folder}/{Path.GetFileName(q.KfPath.Replace('\\', '/')).ToLowerInvariant()}";
                var kf = entry != null && packs.Exists(Arc, entry) ? KfAnimation.Load(NifFile.Load(spec, packs.Read(Arc, entry))) : null;
                return cache[name] = kf;
            }
            var getUp = Kf(StateHitTimeline.DownSequence);
            if (getUp == null || SequenceEndClock.EndKey(getUp.TextKeys) < 0) { bad.Add($"{body}: no {StateHitTimeline.DownSequence} with an end key"); continue; }
            double upKey = SequenceEndClock.EndKey(getUp.TextKeys);
            var fly = Kf(StateHitTimeline.FlySequence);
            if (fly == null) bad.Add($"{body}: no {StateHitTimeline.FlySequence}");
            else if (fly.Cycle != 0) bad.Add($"{body}: {StateHitTimeline.FlySequence} does not loop (cycle {fly.Cycle}): the spring case is not this one");
            foreach (var s in kfm.Sequences.Where(s => s.Name.Contains("Damg", StringComparison.Ordinal) || dataAnims.Contains(s.Name))
                         .Select(s => s.Name).Distinct())
            {
                var kf = Kf(s);
                if (kf == null) continue;
                seqs++;
                if (dataAnims.Contains(s)) dataSwept.Add(s);
                if (kf.Cycle == 0) loops++;
                double key = SequenceEndClock.EndKey(kf.TextKeys);
                bool lifts = s == StateHitTimeline.FlySequence;
                if (key < 0 || key > kf.Duration + 1e-4)
                {
                    holds++;
                    if (Run(s, kf, getUp, lifts, down: false) is { } t) bad.Add($"{body} {s}: no end key, but the hit ended at {t:0.###}");
                    continue;
                }
                double want = Math.Max(key, Duration);
                // Damg_C's own end goes to StateIdle down or not (EndOfSequence's down-sequence test)
                foreach (bool down in s == StateHitTimeline.DownSequence ? new[] { false } : new[] { false, true })
                {
                    runs++;
                    double w = down ? want + upKey : want;
                    // the end key is taken on the frame it falls in, the end time on that frame or the next
                    if (Run(s, kf, getUp, lifts, down) is not { } t || t < w - 1e-4 || t > w + Dt * 2.5)
                        bad.Add($"{body} {s}{(down ? " down" : "")} (cycle {kf.Cycle}, key {key:0.###}): ended at {Run(s, kf, getUp, lifts, down)?.ToString("0.###") ?? "never"}, want {w:0.###}");
                }
            }
        }
        foreach (var f in DataFloor.Where(f => !dataSwept.Contains(f))) bad.Add($"data animation {f}: not swept on either body");
        TestContext.WriteLine($"{DataSets.Var}: pc hit sequences {seqs} (looping {loops}), without an end key {holds}; runs {runs}; "
            + $"data animations {dataAnims.Count}, swept {string.Join(",", dataSwept)}; failing {bad.Count}");
        foreach (var b in bad.Take(50)) TestContext.WriteLine("  BAD " + b);
        Assert.That(seqs, Is.GreaterThan(10), "pc hit sequences read");
        Assert.That(bad, Is.Empty);
    }

    /// <summary>StateHit as PlayerHit.HitUpdate runs it: the sequence <paramref name="seq"/> played at the entry, its "end" key
    /// through <see cref="StateHitTimeline.Played"/>, the fly replay and Damg_C at the end time. The time the state goes to
    /// StateIdle, null when not within 30 s.</summary>
    static double? Run(string seq, KfAnimation kf, KfAnimation getUp, bool lifts, bool down)
    {
        var hit = new StateHitTimeline();
        hit.Enter(new StateHitData { SpeedRate = 1f, Duration = Duration, UpDistance = lifts ? 100f : 0f, Down = down ? 1 : 0 }, 0, 0f);
        void Play(string name, KfAnimation k, double now) =>
            hit.Played(now, SequenceEndClock.EndKey(k.TextKeys), k.Duration, k.Cycle == 0, 1);
        string playing = seq;
        Play(seq, kf, 0);
        for (int f = 1; f < 30 * 60; f++)
        {
            double now = f * (double)Dt;
            if (hit.SequenceEnded(now))
            {
                var end = hit.EndOfSequence(playing);
                if (end == HitStep.Idle) return now;
                if (end == HitStep.ReplayFly) Play(playing, kf, now);
            }
            var step = hit.Update(now);
            if (step == HitStep.Idle) return now;
            if (step == HitStep.Down && playing != StateHitTimeline.DownSequence) { playing = StateHitTimeline.DownSequence; Play(playing, getUp, now); }
        }
        return null;
    }

    /// <summary>The pushAnimation values of every skill's attacks (HitReaction: StateHitData.Animation), as hit_picks reads them.</summary>
    static HashSet<string> PushAnimations(SkillDamageTable table)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (uint id in table.SkillIds)
            for (int level = 0; level < 256; level++)
            {
                if (!table.HasLevel((int)id, level)) { if (level > 1) break; continue; }
                for (int m = 0; m < 32; m++)
                    for (int a = 0; table.Get((int)id, level, m, a) is { } d; a++)
                        if (!string.IsNullOrEmpty(d.PushAnimation)) seen.Add(d.PushAnimation);
            }
        return seen;
    }

    /// <summary>MS2_NIFXML, else the tree's external/nifxml.</summary>
    static string NifXml()
    {
        var nx = Environment.GetEnvironmentVariable("MS2_NIFXML");
        if (string.IsNullOrEmpty(nx))
            for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
                if (File.Exists(Path.Combine(d.FullName, "MS2Godot.sln"))) { nx = Path.Combine(d.FullName, "external", "nifxml", "nif.xml"); break; }
        if (string.IsNullOrEmpty(nx) || !File.Exists(nx)) Assert.Ignore("MS2_NIFXML is not set and external/nifxml is not checked out");
        return nx;
    }
}

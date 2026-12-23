using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Net.Replay;
using Ms2Godot.Net;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/npc_death_keys.tscn) of the effects the text keys of a death sequence play (a stump's death
/// sound is an "effect_" key at the start of its Dead_ sequence), on the baked and on the skeleton route. StateDeadNPC::vfunc_4
/// (@0x1417c2c30, statedead.cpp:249) plays the sequence once, from its start at speed 1, and the sequence throws each key once
/// a pass (NiControllerSequence.cpp:542-589), so over <see cref="Lies"/> seconds dead:
/// - a sequence that clamps plays each key once, at its time after the death;
/// - one that loops plays each once a pass;
/// - whatever the npc did before: its looping Idle_A, a looping Walk_A or Run_A at another speed, a one-shot (Damg_A) under way.
/// A looping sequence asked for again while it plays keeps its keys at once a pass too (<see cref="AskedAgain"/>), and a
/// cast's repeats throw theirs once a round at their times (<see cref="Rounds"/>).
/// MS2_DEATHKEYS: the npc rows (comma list, default the three stumps and a ghost stump), or "all": the first row of every
/// model and death sequence with such keys; "a/b" after it takes part a of b. Rows the data lacks are skipped. Quits with 0
/// when all hold, else 1.
/// </summary>
public partial class NpcDeathKeysCheck : Node3D
{
    const string NpcArchive = "Resource/Model/Npc";
    /// <summary>How long a killed npc lies here: the stumps' dead time.</summary>
    const double Lies = 5.0;
    const float Step = 1f / 60f;
    /// <summary>The speed of the block that plays what the npc did before its death; the death's own is 1.</summary>
    const float BlockSpeed = 1.6f;
    static readonly string[] Before = { "Idle_A", "Walk_A", "Run_A", "Damg_A" };

    readonly List<string> fails = new();

    public override void _Ready()
    {
        string dir = null;
        bool baked = Settings.BakedNpcAnimation;
        try
        {
            dir = Path.Combine(OS.GetUserDataDir(), "checks", $"npc-death-keys-{System.Environment.ProcessId}");
            Directory.CreateDirectory(dir);
            NpcBakes.StoreDir = dir;
            NpcBakes.Blocking = true;
            var packs = PackSet.Shared(Settings.DataDir);
            var mb = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
            var table = new NpcTable(packs);
            var cases = Cases(packs, mb, table);
            if (cases.Count == 0) fails.Add("no death sequence with an effect key in these rows");
            var loops = Loops(packs, mb, table, 4);
            var casts = Casts(packs, mb, table, 8);
            foreach (bool route in new[] { true, false })
            {
                Settings.BakedNpcAnimation = route;
                AskedAgain(packs, mb, table, loops, route);
                Rounds(packs, mb, table, casts, route);
                Run(packs, mb, table, cases, route);
            }
        }
        catch (Exception e) { fails.Add(e.ToString()); }
        Settings.BakedNpcAnimation = baked;
        NpcBakes.Blocking = false;
        if (dir != null && Directory.Exists(dir)) Directory.Delete(dir, true);
        foreach (var f in fails) GD.PrintErr("FAIL " + f);
        GD.Print(fails.Count == 0 ? "npc death keys: ok" : $"npc death keys: {fails.Count} FAILED");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    sealed record Case(NpcRow Row, KfmFile Kfm, string Sequence, double Duration, bool Loops, List<(double Time, string File)> Keys);

    /// <summary>The death sequences with effect keys, each with the keys its kf and its kfm's companion xml hold.</summary>
    static List<Case> Cases(PackSet packs, ModelBuilder mb, NpcTable table)
    {
        string asked = System.Environment.GetEnvironmentVariable("MS2_DEATHKEYS") ?? "21000041,21000044,21000045,22000001";
        bool all = asked.StartsWith("all", StringComparison.Ordinal);
        int part = 0, parts = 1;
        if (all && asked.Length > 3 && asked[3..].Split('/') is [var a, var b]) { part = int.Parse(a); parts = int.Parse(b); }
        var rows = all
            ? table.Rows.Where(r => !string.IsNullOrEmpty(r.Kfm)).OrderBy(r => r.Id)
            : asked.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(s => table.Find(int.Parse(s))).Where(r => r != null && !string.IsNullOrEmpty(r.Kfm));
        var kfms = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in packs.List(NpcArchive))
            if (e.EndsWith(".kfm", StringComparison.OrdinalIgnoreCase)) kfms[Path.GetFileNameWithoutExtension(e)] = e;
        var cases = new List<Case>();
        var seen = new HashSet<(string, string)>();
        var models = new Dictionary<string, (KfmFile Kfm, Dictionary<string, List<(double time, string text)>> Xml)>();
        int looping = 0, twice = 0;
        foreach (var row in rows)
        {
            if (!kfms.TryGetValue(row.Kfm, out var entry)) continue;
            var names = row.DeadDefaultActions.Concat(row.DeadUpActions).ToList();
            if (row.DeadDefaultActions.Length == 0) names.Add("Dead_A");
            foreach (string name in names.Distinct())
            {
                if (!seen.Add((entry, name))) continue;
                if (!models.TryGetValue(entry, out var m))
                {
                    m = models[entry] = (KfmFile.Load(packs, NpcArchive, entry), Companion(packs, entry));
                }
                if (Of(packs, mb, row, entry, m.Kfm, m.Xml, name) is not { } c) continue;
                if (c.Loops) looping++;
                if (c.Keys.Distinct().Count() != c.Keys.Count) twice++;
                cases.Add(c);
            }
        }
        GD.Print($"npc death keys: {cases.Count} death sequences with effect keys ({looping} loop, {twice} hold the same key twice)");
        foreach (var c in cases.Where(c => !all || c.Loops))
            GD.Print($"  {c.Row.Id} {c.Row.Kfm} {c.Sequence} {c.Duration:0.###} s {(c.Loops ? "loops" : "clamps")}: {string.Join(", ", c.Keys.Select(k => $"{k.Time:0.###} {k.File}"))}");
        return cases.Where((_, n) => n % parts == part).ToList();
    }

    /// <summary>The kfm's companion xml as the layer reads it: null for none, and for one this reader refuses (the layer warns and
    /// goes on without its keys).</summary>
    static Dictionary<string, List<(double time, string text)>> Companion(PackSet packs, string entry)
    {
        string x = KfCompanionKeys.XmlEntry(entry);
        if (!packs.Exists(NpcArchive, x)) return null;
        try { return KfCompanionKeys.Parse(Ms2.Formats.Text.PackXml.Parse(packs.Read(NpcArchive, x))); }
        catch (System.Xml.XmlException e) { GD.Print($"  not read: {x}: {e.Message}"); return null; }
    }

    /// <summary>The sequence of the row's model with its effect keys, null when it has none or cannot be read.</summary>
    static Case Of(PackSet packs, ModelBuilder mb, NpcRow row, string entry, KfmFile kfm, Dictionary<string, List<(double time, string text)>> xml, string name)
    {
        if (kfm.ByName(name) is not { } seq) return null;
        string kfEntry = KfmFile.ResolveIn(KfmFolder(entry), seq.KfPath);
        if (!packs.Exists(NpcArchive, kfEntry)) return null;
        KfAnimation kf;
        try { kf = KfAnimation.Read(mb.Spec, packs.Read(NpcArchive, kfEntry), seq.Name); }
        catch (Exception e) when (e is IOException or InvalidDataException or ArgumentException or IndexOutOfRangeException or NotSupportedException) { return null; }
        var files = new List<(double, string)>();
        foreach (var (t, text) in KfCompanionKeys.Join(kf.TextKeys, seq.KfPath, xml))
            if (text != null && text.StartsWith(PcEffectKeys.EffectPrefix, StringComparison.Ordinal) && t <= kf.Duration)
                files.Add((t, text[PcEffectKeys.EffectPrefix.Length..]));
        return files.Count == 0 ? null : new Case(row, kfm, name, kf.Duration, kf.Cycle == 0, files);
    }

    /// <summary>The first few models whose looping idle, walk or run has an effect key.</summary>
    static List<Case> Loops(PackSet packs, ModelBuilder mb, NpcTable table, int count)
    {
        var kfms = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in packs.List(NpcArchive))
            if (e.EndsWith(".kfm", StringComparison.OrdinalIgnoreCase)) kfms[Path.GetFileNameWithoutExtension(e)] = e;
        var found = new List<Case>();
        var seen = new HashSet<string>();
        foreach (var row in table.Rows.Where(r => !string.IsNullOrEmpty(r.Kfm)).OrderBy(r => r.Id))
        {
            if (!kfms.TryGetValue(row.Kfm, out var entry) || !seen.Add(entry)) continue;
            if (Companion(packs, entry) is not { } xml) continue;
            var kfm = KfmFile.Load(packs, NpcArchive, entry);
            foreach (string name in new[] { "Walk_A", "Run_A", "Idle_A" })
                if (Of(packs, mb, row, entry, kfm, xml, name) is { Loops: true, Duration: > 0.4 } c) { found.Add(c); break; }
            if (found.Count == count) break;
        }
        return found;
    }

    /// <summary>A looping sequence asked for again while it plays (PlaySequence, not forced) goes on where it is
    /// (CAnimationManager::PlayAnimation returns for the target it has, animationmanager.cpp:238-290): its keys stay once a pass.</summary>
    void AskedAgain(PackSet packs, ModelBuilder mb, NpcTable table, List<Case> loops, bool route)
    {
        var npcs = new NpcLayer(packs, mb, table, this);
        int thrown = 0, looked = 0;
        npcs.InsertOn = (_, _, _) => thrown++;
        foreach (var c in loops)
        {
            const int id = 1;
            npcs.Add(new NpcAddedEvent(0, new FieldAddNpc { ObjectId = id, NpcId = c.Row.Id }));
            if (!npcs.HoldInfo(id, out _, out _, out var body) || body?.GetNodeOrNull<AnimationPlayer>("Model/AnimationPlayer") is not { } player)
            { npcs.Remove(id, false); continue; }
            player.CallbackModeProcess = AnimationMixer.AnimationCallbackModeProcess.Manual;
            string other = c.Sequence == "Idle_A" ? "Walk_A" : "Idle_A";
            npcs.PlaySequence(id, other);
            for (int n = 0; n < 5; n++) { player.Advance(Step); npcs.Process(Step); }
            if (npcs.PlaySequence(id, c.Sequence) == null) { npcs.Remove(id, false); continue; }
            thrown = 0;
            const int passes = 4;
            int frames = (int)(passes * c.Duration / Step), ask = Math.Max((int)(0.3 * c.Duration / Step), 2);
            for (int n = 1; n <= frames; n++)
            {
                if (n % ask == 0) npcs.PlaySequence(id, c.Sequence);
                player.Advance(Step);
                npcs.Process(Step);
            }
            looked++;
            // the last pass's end and the next one's start may fall on either side of the last frame
            if (Math.Abs(thrown - passes * c.Keys.Count) > c.Keys.Count)
                fails.Add($"{(route ? "baked" : "skeleton")}: {c.Row.Id} {c.Row.Kfm} {c.Sequence} asked for again while it plays: {thrown} keys in {passes} passes of {c.Keys.Count}");
            npcs.Remove(id, false);
        }
        GD.Print($"npc death keys, {(route ? "baked" : "skeleton")} route: {looked} looping sequences asked for again");
        if (looked == 0) fails.Add("no looping sequence with an effect key was looked at");
        npcs.DropBakes();
    }

    sealed record CastCase(Case Seq, double LoopStart, double LoopEnd);

    /// <summary>The sequences with "loopstart", "loopend" and an effect key before the loop's end, one a model, those whose loop
    /// starts latest first (most start at 0.02; none has an effect key after "loopend").</summary>
    static List<CastCase> Casts(PackSet packs, ModelBuilder mb, NpcTable table, int count)
    {
        var kfms = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in packs.List(NpcArchive))
            if (e.EndsWith(".kfm", StringComparison.OrdinalIgnoreCase)) kfms[Path.GetFileNameWithoutExtension(e)] = e;
        var found = new List<CastCase>();
        var seen = new HashSet<string>();
        foreach (var row in table.Rows.Where(r => !string.IsNullOrEmpty(r.Kfm) && r.SkillIds.Length > 0).OrderBy(r => r.Id))
        {
            if (!kfms.TryGetValue(row.Kfm, out var entry) || !seen.Add(entry)) continue;
            if (Companion(packs, entry) is not { } xml || !xml.Values.Any(l => l.Any(k => k.text == Ms2.Ui.Skills.NpcCastLoop.LoopEndKey))) continue;
            var kfm = KfmFile.Load(packs, NpcArchive, entry);
            foreach (var seq in kfm.Sequences)
            {
                if (seq.Name == null) continue;
                if (Of(packs, mb, row, entry, kfm, xml, seq.Name) is not { } c) continue;
                var kf = KfAnimation.Read(mb.Spec, packs.Read(NpcArchive, KfmFile.ResolveIn(KfmFolder(entry), seq.KfPath)), seq.Name);
                var keys = KfCompanionKeys.Join(kf.TextKeys, seq.KfPath, xml);
                double from = Ms2.Ui.Skills.NpcCastLoop.KeyTime(keys, Ms2.Ui.Skills.NpcCastLoop.LoopStartKey),
                    to = Ms2.Ui.Skills.NpcCastLoop.KeyTime(keys, Ms2.Ui.Skills.NpcCastLoop.LoopEndKey);
                if (from < 0 || to < from + 0.1 || c.Keys.Any(k => Math.Abs(k.Time - to) < 0.05)) continue;
                if (!c.Keys.Any(k => k.Time < to)) continue;
                found.Add(new CastCase(c, from, to));
            }
        }
        return found.OrderByDescending(c => c.LoopStart).ThenBy(c => c.Seq.Row.Id).DistinctBy(c => c.Seq.Kfm).Take(count).ToList();
    }

    /// <summary>A cast with two repeats left: each "loopend" takes the sequence back to "loopstart" (StateSkill::TextKeyEvent,
    /// stateskill.cpp:930-942), played again from its start, so the round throws the keys before it at once and the others at
    /// their times; the keys after "loopend" come once, after the last round.</summary>
    void Rounds(PackSet packs, ModelBuilder mb, NpcTable table, List<CastCase> casts, bool route)
    {
        const int id = 1, repeats = 2;
        const double slack = 3.5 * Step;   // a frame for each round, and the first
        var npcs = new NpcLayer(packs, mb, table, this);
        var thrown = new List<(double At, string File)>();
        double now = 0;
        npcs.InsertOn = (fx, _, _) => thrown.Add((now, fx));
        int looked = 0;
        foreach (var (c, from, to) in casts)
        {
            npcs.Add(new NpcAddedEvent(0, new FieldAddNpc { ObjectId = id, NpcId = c.Row.Id }));
            if (!npcs.HoldInfo(id, out _, out _, out var body) || body?.GetNodeOrNull<AnimationPlayer>("Model/AnimationPlayer") is not { } player)
            { npcs.Remove(id, false); continue; }
            player.CallbackModeProcess = AnimationMixer.AnimationCallbackModeProcess.Manual;
            npcs.SetAttackSpeed(id, 100);   // the cast plays at the motion's own speed, 1
            for (int n = 0; n < 20; n++) { player.Advance(Step); npcs.Process(Step); }
            var motion = new Ms2.Formats.World.SkillMotion { SequenceName = c.Sequence, LoopCount = repeats };
            string anim = npcs.PlayCastSequence(id, motion, true);
            if (anim == null || !npcs.BeginCast(id, 77, 0, true, motion, anim)) { npcs.Remove(id, false); continue; }
            thrown.Clear();
            now = 0;
            double all = c.Duration + repeats * (to - from);
            while (now < all - 2 * Step) { now += Step; player.Advance(Step); npcs.Process(Step); }
            looked++;
            GD.Print($"  {c.Row.Id} {c.Row.Kfm} {c.Sequence} {(c.Loops ? "loops" : "clamps")} {from:0.###}-{to:0.###}, {repeats} repeats: {string.Join(", ", thrown.Select(t => $"{t.At:0.##}"))}");
            foreach (var g in c.Keys.Where(k => k.Time < c.Duration - 0.1).GroupBy(k => k.File))
            {
                var want = new List<double>();
                foreach (var (t, _) in g)
                    if (t > to) want.Add(t + repeats * (to - from));
                    else for (int r = 0; r <= repeats; r++) want.Add(r == 0 ? t : to + (r - 1) * (to - from) + Math.Max(t - from, 0));
                want.Sort();
                var at = thrown.Where(t => t.File == g.Key).Select(t => t.At).ToList();
                if (at.Count == want.Count && at.Zip(want).All(p => Math.Abs(p.First - p.Second) <= slack)) continue;
                fails.Add($"{(route ? "baked" : "skeleton")}: {c.Row.Id} {c.Row.Kfm} {c.Sequence} ({(c.Loops ? "loops" : "clamps")}) cast with {repeats} repeats of {from:0.###}-{to:0.###}: {g.Key} at {string.Join(", ", at.Select(x => x.ToString("0.##")))}, want {string.Join(", ", want.Select(x => x.ToString("0.##")))}");
            }
            npcs.Remove(id, false);
        }
        GD.Print($"npc death keys, {(route ? "baked" : "skeleton")} route: {looked} casts with repeats");
        if (looked == 0) fails.Add("no cast sequence with loop keys and an effect key was looked at");
        npcs.DropBakes();
    }

    static string KfmFolder(string entry) => entry.LastIndexOf('/') is >= 0 and int s ? entry[..s] : "";

    void Run(PackSet packs, ModelBuilder mb, NpcTable table, List<Case> cases, bool route)
    {
        var npcs = new NpcLayer(packs, mb, table, this);
        var thrown = new List<(double At, string File)>();
        double now = 0;
        npcs.InsertOn = (fx, _, _) => thrown.Add((now, fx));
        int kills = 0, bad = 0, bodies = 0;
        foreach (var c in cases)
        {
            var (actions, ups) = (c.Row.DeadDefaultActions, c.Row.DeadUpActions);
            c.Row.DeadDefaultActions = new[] { c.Sequence };
            c.Row.DeadUpActions = Array.Empty<string>();
            foreach (string before in Before)
            {
                const int id = 1;
                var add = new FieldAddNpc { ObjectId = id, NpcId = c.Row.Id };
                add.Stats[0].Health = add.Stats[2].Health = 100;
                npcs.Add(new NpcAddedEvent(0, add));
                if (!npcs.HoldInfo(id, out _, out _, out var body) || body?.GetNodeOrNull<AnimationPlayer>("Model/AnimationPlayer") is not { } player)
                { npcs.Remove(id, false); continue; }
                bool onBake = body.FindChildren("*", "Skeleton3D", true, false).FirstOrDefault() is Skeleton3D sk && BakedPlayer.Of(sk) != null;
                if (route && !onBake) { npcs.Remove(id, false); continue; }   // a model whose bake is refused stays on its skeleton
                bodies++;
                player.CallbackModeProcess = AnimationMixer.AnimationCallbackModeProcess.Manual;
                void Go(double seconds)
                {
                    for (double end = now + seconds; now < end - 1e-6;)
                    {
                        now += Step;
                        player.Advance(Step);
                        npcs.Process(Step);
                    }
                }
                Go(0.5);
                if (before != "Idle_A")
                {
                    if (c.Kfm.ByName(before) is not { } b) { npcs.Remove(id, false); continue; }
                    npcs.Move(new NpcMovedEvent(0, new NpcSync { ObjectId = id, Sequence = (short)b.Id, AnimSpeed = BlockSpeed }));
                }
                Go(0.4);
                thrown.Clear();
                double died = now;
                npcs.Remove(id, true);       // FieldDeadNpc
                thrown.Clear();              // the row's own dead effect is not a key
                Go(Lies);
                kills++;
                foreach (var g in c.Keys.GroupBy(k => k.File))
                {
                    var at = thrown.Where(t => t.File == g.Key).Select(t => t.At - died).ToList();
                    // a key within two frames of the time looked at, or of a pass's end, may fall on either side
                    int least = 0, most = 0;
                    foreach (var (t, _) in g)
                    {
                        least += c.Loops ? Passes(Lies - t - 2 * Step, c.Duration) : 1;
                        most += c.Loops ? Passes(Lies - t + 2 * Step, c.Duration) : 1;
                    }
                    double first = g.Min(k => k.Time);
                    if (at.Count >= least && at.Count <= most && at.Count > 0 && Math.Abs(at[0] - first) <= 2.5 * Step) continue;
                    if (bad++ < 40)
                        fails.Add($"{(route ? "baked" : "skeleton")}: {c.Row.Id} {c.Row.Kfm} {c.Sequence} after {before}: {g.Key} played {at.Count} times (want {least}{(most != least ? $"-{most}" : "")}, the first at {first:0.###}) at {string.Join(", ", at.Select(x => x.ToString("0.##")))}");
                }
                npcs.Remove(id, false);
            }
            (c.Row.DeadDefaultActions, c.Row.DeadUpActions) = (actions, ups);
        }
        GD.Print($"npc death keys, {(route ? "baked" : "skeleton")} route: {kills} kills of {cases.Count} death sequences, {bad} keys wrong");
        if (kills == 0 && cases.Count > 0) fails.Add($"{(route ? "baked" : "skeleton")}: no npc was killed ({bodies} bodies)");
        npcs.DropBakes();
    }

    static int Passes(double left, double duration) => left < 0 ? 0 : 1 + (duration > 0 ? (int)(left / duration) : 0);
}

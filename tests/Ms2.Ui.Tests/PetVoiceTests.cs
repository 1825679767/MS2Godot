using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The pet voice line (<see cref="PetVoice"/>: StateIdlePet::PlayPetVoice, CPet::FUN_140b114e0, CPet::UpdateIdleTime) over the
/// npc scripts of MS2_DATA and MS2_GMS2_DATA: every pet monologue of a voice kind is shown and voiced as the client does.
/// </summary>
[DataFixture]
public class PetVoiceTests
{
    static NpcScriptTable scripts { get => scriptsBySet.Value; set => scriptsBySet.Value = value; }
    static readonly PerDataSet<NpcScriptTable> scriptsBySet = new();

    static readonly int[] Kinds = { PetVoice.Idle, PetVoice.Sub2To5, PetVoice.Sub0F, PetVoice.Skill, PetVoice.Hungry, PetVoice.Revive, PetVoice.Sub13, PetVoice.Tired };

    static void Data()
    {
        if (scripts != null) return;
        var packs = TestData.Packs(DataSets.Dir());
        scripts = new NpcScriptTable(packs, new GameStrings(packs, "en"), e => FeatureElements.IsAvailable(packs, e));
    }

    sealed class Log
    {
        public readonly List<string> Balloons = new(), Voices = new();
        public int Hides;
        public bool BalloonShown, Kept, Visible = true, NoBalloon;
    }

    static PetVoice Voice(Log log, Func<uint> rand = null)
    {
        var v = new PetVoice(scripts)
        {
            ShowTimeMs = 3000,
            Rand = rand ?? (() => 0u),
            Visible = _ => log.Visible,
            ShowBalloon = (_, t) => { log.Balloons.Add(t); log.BalloonShown = true; },
            HideBalloon = _ => { log.Hides++; log.BalloonShown = false; },
            PlayVoice = (_, s) => log.Voices.Add(s),
            Balloon = _ => log.NoBalloon ? null : (log.BalloonShown, log.Kept),
        };
        return v;
    }

    /// <summary>Every npc's monologues of the voice kinds, by kind.</summary>
    static SortedDictionary<int, List<(int Npc, NpcScriptTable.Script Script)>> VoiceLines()
    {
        var byKind = new SortedDictionary<int, List<(int, NpcScriptTable.Script)>>();
        foreach (int npc in scripts.MonologueNpcIds.OrderBy(x => x))
            foreach (var s in scripts.Monologues(npc))
                if (Array.IndexOf(Kinds, s.PopupState) >= 0)
                {
                    if (!byKind.TryGetValue(s.PopupState, out var l)) byKind[s.PopupState] = l = new();
                    l.Add((npc, s));
                }
        return byKind;
    }

    /// <summary>
    /// Every pet monologue of a voice kind: with the roll at 0 (FUN_140856fa0 picks the first of the kind) the balloon shows that
    /// script's first text and its voice plays; the same kind again does nothing while the balloon shows it (m_nTargetId); after
    /// MonologueShowTime the balloon closes and the kind speaks again. A pet not shown (vfunc_127) says nothing.
    /// </summary>
    [Test, GameData]
    public void EveryPetVoiceLineShowsItsTextAndVoice()
    {
        Data();
        var byKind = VoiceLines();
        TestContext.Progress.WriteLine($"pet voice lines ({DataSets.Name}): " + (byKind.Count == 0 ? "none" : string.Join("; ",
            byKind.Select(kv => $"0x{kv.Key:x} {kv.Value.Count} lines, {kv.Value.Select(x => x.Npc).Distinct().Count()} npcs"))));
        int checkedLines = 0;
        foreach (var (kind, lines) in byKind)
            foreach (var npc in lines.Select(x => x.Npc).Distinct())
            {
                var first = scripts.Monologues(npc).FirstOrDefault(s => s.PopupState == kind && s.PopupProp > 0);
                var content = first?.Contents.Count > 0 ? first.Contents[0] : null;
                var log = new Log();
                var v = Voice(log);
                var p = new PetVoice.Pet { NpcId = npc };
                v.Say(p, kind);
                bool text = !string.IsNullOrEmpty(content?.Text), voice = !string.IsNullOrEmpty(content?.VoiceId);
                Assert.That(log.Balloons, Is.EqualTo(text ? new[] { content.Text } : Array.Empty<string>()), $"{npc} 0x{kind:x} text");
                Assert.That(log.Voices, Is.EqualTo(voice ? new[] { content.VoiceId } : Array.Empty<string>()), $"{npc} 0x{kind:x} voice");
                Assert.That(p.Shown, Is.EqualTo(text ? kind : 0), $"{npc} 0x{kind:x} m_nTargetId");
                if (text)
                {
                    v.Say(p, kind);
                    Assert.That(log.Balloons.Count, Is.EqualTo(1), $"{npc} 0x{kind:x}: the kind shown says nothing again");
                    v.Update(p, 2.9f);
                    Assert.That(log.Hides, Is.EqualTo(0), $"{npc} 0x{kind:x}: shown under MonologueShowTime");
                    v.Update(p, 0.2f);
                    Assert.That((log.Hides, p.Shown, p.IdleMs), Is.EqualTo((1, 0, 0)), $"{npc} 0x{kind:x}: closed after MonologueShowTime");
                    v.Say(p, kind);
                    Assert.That(log.Balloons.Count, Is.EqualTo(2), $"{npc} 0x{kind:x}: speaks again once closed");
                }
                var hidden = new Log { Visible = false };
                Voice(hidden).Say(new PetVoice.Pet { NpcId = npc }, kind);
                Assert.That(hidden.Balloons.Count + hidden.Voices.Count, Is.EqualTo(0), $"{npc} 0x{kind:x}: not shown (vfunc_127)");
                checkedLines++;
            }
        TestContext.Progress.WriteLine($"pet voice ({DataSets.Name}): {checkedLines} npc/kind pairs checked");
    }

    /// <summary>
    /// StateSummonExpire (Ms2.Net.Replay.PetExpireState) over every pet with a tired line (0x5b): the line shows at the entry,
    /// closes after MonologueShowTime, and shows again at PetTiredTime (10000 ms in both tables) with no m_nVoiced between.
    /// </summary>
    [Test, GameData]
    public void EveryTiredPetSpeaksAtTheEntryAndEachTiredTime()
    {
        Data();
        var tired = VoiceLines().TryGetValue(PetVoice.Tired, out var l) ? l.Select(x => x.Npc).Distinct().ToList() : new List<int>();
        TestContext.Progress.WriteLine($"tired pets ({DataSets.Name}): {tired.Count}");
        int spoke = 0;
        foreach (int npc in tired)
        {
            var first = scripts.Monologues(npc).FirstOrDefault(s => s.PopupState == PetVoice.Tired && s.PopupProp > 0);
            if (first?.Contents.Count is not > 0 || string.IsNullOrEmpty(first.Contents[0].Text)) continue;
            var log = new Log();
            var v = Voice(log);
            var p = new PetVoice.Pet { NpcId = npc };
            var state = new Ms2.Net.Replay.PetExpireState();
            state.Sync(true);
            for (long ms = 0; ms <= 25000; ms += 50)
            {
                if (state.Update(ms, Ms2.Net.Replay.PetExpireState.DefaultTiredTimeMs)) v.Say(p, PetVoice.Tired);
                v.Update(p, 0.05f);
            }
            Assert.That(log.Balloons, Is.EqualTo(Enumerable.Repeat(first.Contents[0].Text, 3)), $"{npc}: lines at 0, 10 and 20 s");
            Assert.That(log.Hides, Is.EqualTo(3), $"{npc}: each closed after MonologueShowTime");
            spoke++;
        }
        TestContext.Progress.WriteLine($"tired pets ({DataSets.Name}): {spoke} spoke");
    }

    /// <summary>
    /// The sub-state's voice once (m_nVoiced): Play again does nothing until a sequence ends with no balloon shown
    /// (EndOfSequence); a balloon still shown keeps m_nVoiced; a kept balloon holds the idle count.
    /// </summary>
    [Test, GameData]
    public void TheSubStateSpeaksOnceUntilASequenceEndsWithoutABalloon()
    {
        Data();
        var line = VoiceLines().SelectMany(kv => kv.Value.Select(x => (Kind: kv.Key, x.Npc, x.Script)))
            .FirstOrDefault(x => x.Script.Contents.Count > 0 && !string.IsNullOrEmpty(x.Script.Contents[0].Text));
        if (line.Script == null) Assert.Ignore($"no pet voice line with text in {DataSets.Name}");
        var log = new Log();
        var v = Voice(log);
        var p = new PetVoice.Pet { NpcId = line.Npc };
        v.Play(p, line.Kind);
        Assert.That((log.Balloons.Count, p.Voiced), Is.EqualTo((1, true)));
        Assert.That(v.SequenceEnded(p), Is.False, "the balloon shows: m_nVoiced stays");
        log.Kept = true;
        v.Update(p, 10f);
        Assert.That((log.Hides, p.IdleMs), Is.EqualTo((0, 0)), "a kept balloon holds the count");
        log.Kept = false;
        v.Update(p, 10f);
        Assert.That(log.Hides, Is.EqualTo(1));
        v.Play(p, line.Kind);
        Assert.That(log.Balloons.Count, Is.EqualTo(1), "m_nVoiced: the sub-state spoke already");
        Assert.That(v.SequenceEnded(p), Is.True, "no balloon: m_nVoiced back to 0");
        v.Play(p, line.Kind);
        Assert.That(log.Balloons.Count, Is.EqualTo(2));
        log.NoBalloon = true;
        Assert.That(v.SequenceEnded(p), Is.False, "no balloon component: EndOfSequence leaves m_nVoiced");
        Assert.That(p.Voiced, Is.True);
    }
}

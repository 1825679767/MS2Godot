using Ms2.Net.Replay;
using NUnit.Framework;

namespace Ms2.Net.Tests;

/// <summary>The effects of StatePlayInstrument (FUN_140ddfc00 @0x140ddfc00 and vfunc_4 / vfunc_5, stateplayinstrumentdata.cpp:227-382,
/// 481-587) on a fake effect service: what starts, what is removed and what is inserted at enter, each sub, exit and despawn.</summary>
public sealed class PlayInstrumentEffectsTests
{
    sealed class Fake
    {
        public readonly List<string> Inserted = new();
        public readonly List<(int Id, string Path)> Live = new();
        public readonly List<string> Log = new();
        public object Layer = new();
        public bool Muted;
        int next = 100;
        public PlayInstrumentEffects Fx;

        public Fake()
        {
            Fx = new PlayInstrumentEffects
            {
                CommonResource = key => "fx/" + key + ".xml",
                Insert = p => { Inserted.Add(p); Log.Add("insert " + p); },
                Spawn = p => { int id = next++; Live.Add((id, p)); Log.Add("spawn " + p); return id; },
                Remove = id => { Live.RemoveAll(l => l.Id == id); Log.Add("remove " + id); },
                Layer = () => Layer,
                Muted = () => Muted,
            };
        }

        public IEnumerable<string> Paths => Live.Select(l => l.Path);
    }

    static readonly InstrumentEffectRow Row = new(false, "fx/ready.xml", "fx/play.xml");

    [Test]
    public void EnterInsertsStartMusicAndStartsTheIdleEffects()
    {
        var f = new Fake();
        f.Fx.Enter(Row);
        Assert.That(f.Inserted, Is.EqualTo(new[] { "fx/EFFECT_INSTRUMENT_START_MUSIC.xml" }));
        Assert.That(f.Paths, Is.EqualTo(new[] { "fx/ready.xml" }), "sub 0x7d: no state effect, the row's ready effect");
        Assert.That(f.Fx.Active);
    }

    [Test]
    public void EachSubRemovesTheOldPairAndStartsTheNewOne()
    {
        var f = new Fake();
        f.Fx.Enter(Row);
        f.Fx.SubChanged(PlayInstrumentState.SubScore);
        Assert.That(f.Paths, Is.EquivalentTo(new[] { "fx/EFFECT_INSTRUMENT_PLAY_SCORE_SOLO.xml", "fx/play.xml" }));
        f.Fx.SubChanged(PlayInstrumentState.SubNotes);
        Assert.That(f.Paths, Is.EquivalentTo(new[] { "fx/EFFECT_INSTRUMENT_PLAY_DIRECT.xml", "fx/play.xml" }));
        f.Fx.SubChanged(PlayInstrumentState.SubEnsemble);
        Assert.That(f.Paths, Is.EquivalentTo(new[] { "fx/EFFECT_INSTRUMENT_WAIT_SCORE_ENSEMBLE.xml", "fx/ready.xml" }));
        Assert.That(f.Inserted, Has.Count.EqualTo(1), "a sub change inserts nothing");
        int before = f.Log.Count;
        f.Fx.SubChanged(PlayInstrumentState.SubEnsemble);
        Assert.That(f.Log, Has.Count.EqualTo(before), "the same sub again does nothing");
    }

    [Test]
    public void ExitRemovesTheKeptEffectsThenInsertsStopMusic()
    {
        var f = new Fake();
        f.Fx.Enter(Row);
        f.Fx.SubChanged(PlayInstrumentState.SubScore);
        f.Log.Clear();
        f.Fx.Exit();
        Assert.That(f.Live, Is.Empty);
        Assert.That(f.Inserted.Last(), Is.EqualTo("fx/EFFECT_INSTRUMENT_STOP_MUSIC.xml"));
        Assert.That(f.Log.Last(), Does.StartWith("insert"), "the removals come before STOP_MUSIC");
        Assert.That(f.Fx.Active, Is.False);
        f.Log.Clear();
        f.Fx.Exit();
        f.Fx.SubChanged(PlayInstrumentState.SubNotes);
        Assert.That(f.Log, Is.Empty, "a second exit and a sub after it do nothing");
    }

    [Test]
    public void ABlockedBuddyGetsTheMuteVariantsAndARefreshTakesTheChange()
    {
        var f = new Fake();
        f.Fx.Enter(Row);
        f.Fx.SubChanged(PlayInstrumentState.SubRemote);
        Assert.That(f.Paths, Does.Contain("fx/EFFECT_INSTRUMENT_PLAY_SCORE_ENSEMBLE.xml"));
        f.Muted = true;
        f.Fx.Refresh();
        Assert.That(f.Paths, Does.Contain("fx/EFFECT_INSTRUMENT_MUTE_SCORE_ENSEMBLE.xml"));
        Assert.That(f.Paths, Does.Not.Contain("fx/EFFECT_INSTRUMENT_PLAY_SCORE_ENSEMBLE.xml"));
        Assert.That(f.Live, Has.Count.EqualTo(2));
    }

    [Test]
    public void ExpensiveRowsUseTheExpensiveKeys()
    {
        var f = new Fake();
        f.Fx.Enter(new InstrumentEffectRow(true, "", ""));
        f.Fx.SubChanged(PlayInstrumentState.SubScore);
        Assert.That(f.Paths, Is.EqualTo(new[] { "fx/EFFECT_INSTRUMENT_PLAY_SCORE_SOLO_EXPENSIVE.xml" }), "no row effect when the row has none");
    }

    [Test]
    public void NoRowStartsNothingButStillInsertsStopMusic()
    {
        var f = new Fake();
        f.Fx.Enter(null);
        f.Fx.SubChanged(PlayInstrumentState.SubScore);
        Assert.That(f.Inserted, Is.Empty);
        Assert.That(f.Live, Is.Empty);
        f.Fx.Exit();
        Assert.That(f.Inserted, Is.EqualTo(new[] { "fx/EFFECT_INSTRUMENT_STOP_MUSIC.xml" }), "vfunc_5 inserts STOP_MUSIC whatever the row");
    }

    [Test]
    public void DropRemovesWithoutAnInsertAndAnotherFieldLayerIsLeftAlone()
    {
        var f = new Fake();
        f.Fx.Enter(Row);
        f.Fx.SubChanged(PlayInstrumentState.SubScore);
        f.Fx.Drop();
        Assert.That(f.Live, Is.Empty);
        Assert.That(f.Inserted, Has.Count.EqualTo(1), "no STOP_MUSIC on a despawn");

        var g = new Fake();
        g.Fx.Enter(Row);
        g.Fx.SubChanged(PlayInstrumentState.SubScore);
        var kept = g.Live.ToList();
        g.Layer = new object();   // the field changed: the ids belong to the old layer
        g.Log.Clear();
        g.Fx.Drop();
        Assert.That(g.Log, Is.Empty, "ids of the old layer are not removed in the new one");
        Assert.That(g.Fx.Handles, Is.EqualTo((0, 0, 0)));
        Assert.That(kept, Is.Not.Empty);
    }

    [Test]
    public void ANewEnterReleasesTheOldStateFirst()
    {
        var f = new Fake();
        f.Fx.Enter(Row);
        f.Fx.SubChanged(PlayInstrumentState.SubScore);
        f.Fx.Enter(Row);
        Assert.That(f.Live, Has.Count.EqualTo(1));
        Assert.That(f.Paths, Is.EqualTo(new[] { "fx/ready.xml" }));
    }

    [Test]
    public void ThePreviewKeepsStartMusicAndRemovesItWithTheState()
    {
        var f = new Fake();
        f.Fx.Enter(Row, keepStart: true);
        Assert.That(f.Inserted, Is.Empty);
        Assert.That(f.Paths, Does.Contain("fx/EFFECT_INSTRUMENT_START_MUSIC.xml"));
        f.Fx.Exit(stopMusic: false);
        Assert.That(f.Live, Is.Empty);
        Assert.That(f.Inserted, Is.Empty);
    }

    [Test, Category("Allocation")]
    public void ASubChangeAllocatesNothing()
    {
        var f = new Fake();
        var paths = new Dictionary<string, string>();
        f.Fx.CommonResource = key => paths.TryGetValue(key, out var v) ? v : paths[key] = "fx/" + key + ".xml";
        f.Fx.Enter(Row);
        int id = 500;
        f.Fx.Spawn = _ => id++;
        f.Fx.Remove = _ => { };
        f.Fx.Insert = _ => { };
        f.Fx.SubChanged(PlayInstrumentState.SubScore);
        f.Fx.SubChanged(PlayInstrumentState.SubNotes);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1000; i++)
            f.Fx.SubChanged(i % 2 == 0 ? PlayInstrumentState.SubNotes : PlayInstrumentState.SubScore);
        long used = GC.GetAllocatedBytesForCurrentThread() - before;
        // the keys are cached strings; a per-change allocation would show as thousands of bytes
        Assert.That(used, Is.LessThan(64 * 1024), $"{used} bytes for 1000 sub changes");
    }
}

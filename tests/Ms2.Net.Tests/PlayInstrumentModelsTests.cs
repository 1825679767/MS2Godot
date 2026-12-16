using Ms2.Net.Packets;
using Ms2.Net.Replay;
using NUnit.Framework;

namespace Ms2.Net.Tests;

/// <summary>The models of StatePlayInstrument (vfunc_4 @0x140dde460 and vfunc_5 @0x140ddf110, stateplayinstrumentdata.cpp:247-369,
/// and FUN_140de0780, :661-670) on fake hooks: the hung model, the kfm entity and the held preset item at enter, the entity's
/// animations, and what goes at exit and at a despawn.</summary>
public sealed class PlayInstrumentModelsTests
{
    sealed class Fake
    {
        public readonly Dictionary<int, InstrumentModelRow> Rows = new();
        public readonly List<string> Log = new();
        public readonly HashSet<int> Hung = new();
        public readonly List<string> Actors = new();
        public object Layer = new();
        public int HeldChanges;
        int next = 10;
        public readonly PlayInstrumentModels M = new();

        public Fake()
        {
            M.Lookup = id => Rows.TryGetValue(id, out var r) ? r : null;
            M.HeldChanged = () => { HeldChanges++; Log.Add("held " + (M.Held?.Id.ToString() ?? "none")); };
            M.Hang = asset => { int h = next++; Hung.Add(h); Log.Add("hang " + asset); return h; };
            M.Unhang = h => { Hung.Remove(h); Log.Add("unhang " + h); };
            M.Spawn = (kfm, ready) => { Actors.Add(kfm); Log.Add($"spawn {kfm} {ready}"); return kfm; };
            M.Play = (a, name, speed) => Log.Add($"play {a} {name} {speed}");
            M.Destroy = a => { Actors.Remove((string)a); Log.Add("destroy " + a); };
            M.Layer = () => Layer;
        }
    }

    const int Lute = 34000001, Harp = 34000002, Plain = 34000003, Clarinet = 34000004, Guitar = 34000005, GuitarModel = 19100001;

    static Fake Make()
    {
        var f = new Fake();
        f.Rows[Lute] = new InstrumentModelRow(Lute, EquipSlot.RH, @"BG\Perform\Eff_perform_lute_A01.nif", "");
        f.Rows[Harp] = new InstrumentModelRow(Harp, EquipSlot.RH, @"BG/Perform/Eff_perform_harp_A01.kfm", "Ready_A");
        f.Rows[Plain] = new InstrumentModelRow(0, EquipSlot.RH, "", "");
        // a model of an LH group only (a clarinet's), and a row whose item names no preset but whose row names an equip item
        f.Rows[Clarinet] = new InstrumentModelRow(Clarinet, EquipSlot.LH, "", "");
        f.Rows[Guitar] = new InstrumentModelRow(GuitarModel, EquipSlot.RH, "", "");
        return f;
    }

    [Test]
    public void KfmNameIsTheFileNameWithoutFolderOrExtension()
    {
        Assert.That(PlayInstrumentModels.KfmName(@"BG/Perform/Eff_perform_harp_A01.kfm"), Is.EqualTo("Eff_perform_harp_A01"));
        Assert.That(PlayInstrumentModels.KfmName(@"Music_Harp\Eff_perform_HalloweenHalf_A01.kfm"), Is.EqualTo("Eff_perform_HalloweenHalf_A01"));
        Assert.That(PlayInstrumentModels.KfmName("plain"), Is.EqualTo("plain"));
        Assert.That(PlayInstrumentModels.IsKfm("a/b.kfm"), Is.True);
        Assert.That(PlayInstrumentModels.IsKfm("a/b.nif"), Is.False);
    }

    [Test]
    public void EnterHangsTheModelThenHoldsThePresetItem()
    {
        var f = Make();
        f.M.Enter(Lute);
        Assert.That(f.Log, Is.EqualTo(new[] { @"hang BG\Perform\Eff_perform_lute_A01.nif", "held " + Lute }));
        Assert.That(f.M.Held, Is.Not.Null);
        Assert.That(f.M.Held.Id, Is.EqualTo(Lute));
        Assert.That(f.M.Held.Slot, Is.EqualTo(EquipSlot.RH));
        Assert.That(f.M.Held.Variant, Is.EqualTo(5));
        Assert.That(f.M.Model, Is.Not.Zero);
        Assert.That(f.M.Actor, Is.Null);
    }

    [Test]
    public void HeldItemTakesTheRowsItemAndItsModelsFirstSlot()
    {
        var f = Make();
        f.M.Enter(Clarinet);
        Assert.That(f.M.Held.Id, Is.EqualTo(Clarinet));
        Assert.That(f.M.Held.Slot, Is.EqualTo(EquipSlot.LH));   // the worn right hand item stays
        f.M.Enter(Guitar);
        Assert.That(f.M.Held.Id, Is.EqualTo(GuitarModel));
        Assert.That(f.M.Held.Slot, Is.EqualTo(EquipSlot.RH));
        Assert.That(f.M.Held.Variant, Is.EqualTo(5));
        f.M.Exit();
        Assert.That(f.M.Held, Is.Null);
    }

    [Test]
    public void KfmRowSpawnsTheEntityAndPlaysThePcAnimationsOnIt()
    {
        var f = Make();
        f.M.Enter(Harp);
        f.M.Anim("Play_A", 1.5f);
        Assert.That(f.Log, Is.EqualTo(new[] { "spawn Eff_perform_harp_A01 Ready_A", "held " + Harp, "play Eff_perform_harp_A01 Play_A 1.5" }));
        Assert.That(f.M.Model, Is.Zero);
    }

    [Test]
    public void ExitTakesModelItemAndEntityOffInTheClientOrder()
    {
        var f = Make();
        f.M.Enter(Harp);
        f.Log.Clear();
        f.M.Exit();
        Assert.That(f.Log, Is.EqualTo(new[] { "held none", "destroy Eff_perform_harp_A01" }));
        f.M.Enter(Lute);
        f.Log.Clear();
        f.M.Exit();
        Assert.That(f.Log, Is.EqualTo(new[] { "unhang 10", "held none" }));
        Assert.That(f.Hung, Is.Empty);
        Assert.That(f.Actors, Is.Empty);
        Assert.That(f.M.Held, Is.Null);
        f.Log.Clear();
        f.M.Exit();   // a second exit (another path out) changes nothing
        Assert.That(f.Log, Is.Empty);
    }

    [Test]
    public void NoRowOrNoPresetLeavesTheHeldItemAlone()
    {
        var f = Make();
        f.M.Enter(Plain);
        f.M.Enter(99);
        f.M.Exit();
        Assert.That(f.HeldChanges, Is.Zero);
        Assert.That(f.Log, Is.Empty);
    }

    [Test]
    public void ReenterTakesTheLastStatesModelsFirst()
    {
        var f = Make();
        f.M.Enter(Harp);
        f.M.Enter(Lute);
        Assert.That(f.Actors, Is.Empty);
        Assert.That(f.Hung, Has.Count.EqualTo(1));
        Assert.That(f.M.Held.Id, Is.EqualTo(Lute));
    }

    [Test]
    public void DropTakesTheModelsWithoutDressingTheBodyAgain()
    {
        var f = Make();
        f.M.Enter(Harp);
        f.M.Drop();
        Assert.That(f.Actors, Is.Empty);
        Assert.That(f.M.Held, Is.Null);
        Assert.That(f.HeldChanges, Is.EqualTo(1));   // the enter's only
        f.M.Enter(Lute);
        f.M.Drop();
        Assert.That(f.Hung, Is.Empty);
    }

    [Test]
    public void ModelOfAnotherFieldsLayerIsNotTakenFromTheNewOne()
    {
        var f = Make();
        f.M.Enter(Lute);
        f.Layer = new object();   // a field change: the old layer went with its effects
        f.M.Exit();
        Assert.That(f.Log, Has.No.Member("unhang 10"));
        Assert.That(f.M.Model, Is.Zero);
    }
}

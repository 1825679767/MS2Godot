using Ms2.Formats.Model;
using NUnit.Framework;

namespace Ms2.Net.Tests;

/// <summary>
/// The sequence an npc's new actor starts with after a kfm change (NpcModelSwap.StartSequence): Gamebryo's UnsetActorManager
/// keeps the old sequence by id, SetActorManager falls back to the entity's InitialSequence ("Idle_A") only without one, and
/// SetActorSceneGraph targets the id on the new actor.
/// </summary>
public class NpcModelSwapTests
{
    static KfmFile Kfm(params (int Id, string Name)[] seqs)
    {
        var k = new KfmFile();
        foreach (var (id, name) in seqs) k.Sequences.Add(new KfmFile.Sequence(id, name + ".kf", name));
        return k;
    }

    [Test]
    public void OldSequenceIdCarriesOverNotItsName()
    {
        // the old kfm played id 5 ("Attack_01_A"); the new kfm has id 5 under another name and the old name under another id
        var next = Kfm((1, "Idle_A"), (5, "Run_A"), (9, "Attack_01_A"));
        Assert.That(NpcModelSwap.StartSequence(next, 5), Is.EqualTo(5));
    }

    [Test]
    public void OldSequenceIdTheNewKfmLacksPlaysNothing()
    {
        var next = Kfm((1, "Idle_A"), (2, "Walk_A"));
        Assert.That(NpcModelSwap.StartSequence(next, 7), Is.EqualTo(-1));
    }

    [Test]
    public void NoOldSequenceStartsTheInitialSequence()
    {
        Assert.That(NpcModelSwap.StartSequence(Kfm((2, "Walk_A"), (3, "Idle_A")), -1), Is.EqualTo(3));
        Assert.That(NpcModelSwap.StartSequence(Kfm((2, "Walk_A")), -1), Is.EqualTo(-1));
        Assert.That(NpcModelSwap.StartSequence(null, 2), Is.EqualTo(-1));
    }
}

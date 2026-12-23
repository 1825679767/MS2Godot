using Ms2.Formats.Pack;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The game menu portrait's face takes the own pc's emotion (ClonePC::FUN_141087850 @0x141087850, clonepc.cpp:507-519;
/// <see cref="FaceEmotion.Follow"/>).</summary>
[DataFixture]
public class PortraitFaceTests
{
    sealed class Face : IFaceTexture
    {
        public int Shows;
        public bool Has(string target) => target == "FA";
        public bool Show(string target, string baseEntry, string controlEntry) { Shows++; return true; }
        public void Stop() { }
    }

    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void ItPlaysTheOwnFacesEmotionOnlyWhenItChanges(string env)
    {
        using var packs = new PackSet(DataSets.Dir());
        var group = new EmotionTable(packs, EmotionTable.Item).Group(10300003);
        var drawn = new Face();
        FaceEmotion own = new(new Face()), portrait = new(drawn);
        var spawned = new List<string>();
        portrait.EffectHost = (f => { spawned.Add(f); return 1; }, _ => { });
        portrait.SetGroup(group, 0);
        portrait.Follow(null, false, 0);
        portrait.Follow(own, false, 0);
        Assert.That(portrait.Current, Is.Empty, "no source, or one that played nothing yet");
        own.SetGroup(group, 0);
        own.Tick(10); portrait.Tick(10);

        own.Play("Trigger_panic", false, 100);
        portrait.Follow(own, false, 100);
        Assert.That(portrait.Current, Is.EqualTo("Trigger_panic"));
        int shows = drawn.Shows;
        for (int ms = 101; ms < 120; ms++) portrait.Follow(own, false, ms);
        Assert.That(drawn.Shows, Is.EqualTo(shows), "the same emotion does not start again");
        portrait.Follow(own, true, 120);
        Assert.That(drawn.Shows, Is.GreaterThan(shows), "after the models were made again it does");

        own.ToRest(true, 200);
        portrait.Follow(own, false, 200);
        Assert.That(portrait.Current, Is.EqualTo("default"));

        own.Play("Trigger_panic", false, 300);
        portrait.Follow(own, false, 300);
        portrait.Follow(null, false, 310);
        Assert.That(portrait.Current, Is.EqualTo("Trigger_panic"), "without the own pc the portrait's own timer ends it");

        var angry = new EmotionTable(packs, EmotionTable.Item).CommonGroup("FemaleCustom");
        own.UseGroup(angry); portrait.UseGroup(angry);
        own.Play("angry", false, 400);
        portrait.Follow(own, false, 400);
        Assert.That(portrait.Current, Is.EqualTo("angry"));
        Assert.That(spawned, Is.Empty, "a portrait plays no emotion effects");

        long b0 = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1000; i++) portrait.Follow(own, false, 500);
        Assert.That(GC.GetAllocatedBytesForCurrentThread() - b0, Is.Zero);
    }
}

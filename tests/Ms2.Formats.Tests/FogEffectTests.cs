using System.Xml.Linq;
using Ms2.Formats.Pack;
using Ms2.Formats.Text;
using Ms2.Formats.World;
using Ms2Godot.Tests;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>The fog part of an effect (<see cref="EffectFogParam"/>, CFogEffectParam::vfunc_1 @0x141220910) and the running fog
/// effects of a field (<see cref="FogEffects"/>, CFogEffect).</summary>
[DataFixture]
public class FogEffectTests
{
    static readonly FogState Own = new(2000, 10000, 0xff00a0ff);

    static EffectPart Part(string effect) =>
        EffectTable.Parse(XDocument.Parse("<ms2><effects>" + effect + "</effects></ms2>"))[0];
    static EffectPart Fog(string color, int near, int far, string duration, string more = "") =>
        Part($"<effect type=\"fog\" startDelay=\"0\" duration=\"{duration}\" {more}><fog color=\"{color}\" near=\"{near}\" far=\"{far}\"/></effect>");

    /// <summary>A field's fog and the effects over it: what the effects set, and how often.</summary>
    sealed class FieldOf
    {
        public FogState Now = Own;
        public int Sets;
        public readonly FogEffects Effects;
        public FieldOf(bool open = true)
        {
            Effects = new FogEffects(() => Now, s => { Now = s; Sets++; });
            if (open) Effects.Open();
        }
    }

    [Test]
    public void ThePartReadsItsFog()
    {
        var p = Fog("195, 191,255", 500, 3500, "8.0");
        Assert.That(p.TypeId, Is.EqualTo(EffectSkipTable.TypeFog));
        Assert.That(p.Fog.State, Is.EqualTo(new FogState(500, 3500, 0xffc3bfff)));
    }

    [Test]
    public void AbsentValuesKeepTheClientsDefaults()
    {
        Assert.That(Part("<effect type=\"fog\" duration=\"1\"/>").Fog.State, Is.EqualTo(new FogState(100, 10000, 0)), "no fog element");
        Assert.That(Part("<effect type=\"fog\" duration=\"1\"><fog color=\"1,2\"/></effect>").Fog.State, Is.EqualTo(new FogState(100, 10000, 0xffffffff)), "a short colour is white");
        Assert.That(Part("<effect type=\"light\" duration=\"1\"/>").Fog, Is.Null, "another part has none");
    }

    [Test]
    public void ItBlendsFromTheFogShownAndStaysAtItsEnd()
    {
        var f = new FieldOf();
        Assert.That(f.Effects.Start(Fog("0,0,0", 0, 150, "1"), 5), Is.True);
        f.Effects.Step(0.5f);
        Assert.That(f.Now, Is.EqualTo(new FogState(1000, 5075, 0xff00507f)), "half way, each colour byte cut to a whole number");
        f.Effects.Step(0.4f);
        Assert.That(f.Now.Far, Is.EqualTo(10000 * 0.1f + 150 * 0.9f).Within(0.01f));
        f.Effects.Step(0.2f);
        Assert.That(f.Now, Is.EqualTo(new FogState(0, 150, 0xff000000)), "the end values, exactly");
        Assert.That(f.Effects.Count, Is.Zero);
        int sets = f.Sets;
        f.Effects.Stop(5);
        for (int i = 0; i < 100; i++) f.Effects.Step(0.1f);
        Assert.That((f.Now, f.Sets), Is.EqualTo((new FogState(0, 150, 0xff000000), sets)), "it stays, a stop after the end sets nothing");
    }

    [Test]
    public void AStoppedOneGoesToItsEndAtOnce()
    {
        var f = new FieldOf();
        f.Effects.Start(Fog("0,0,0", 0, 150, "8"), 5);
        f.Effects.Step(0.1f);
        f.Effects.Stop(6);
        f.Effects.Step(0.1f);
        Assert.That(f.Now.Far, Is.GreaterThan(9000), "another handle's stop leaves it");
        f.Effects.Stop(5);
        f.Effects.Step(0.1f);
        Assert.That((f.Now, f.Effects.Count), Is.EqualTo((new FogState(0, 150, 0xff000000), 0)));
    }

    [Test]
    public void OfTwoTheLaterIsSeen()
    {
        var f = new FieldOf();
        f.Effects.Start(Fog("0,0,0", 0, 1000, "4"), 5);
        f.Effects.Step(2);
        var half = f.Now;
        f.Effects.Start(Fog("255,255,255", 7000, 46000, "1"), 6);
        f.Effects.Step(0.5f);
        Assert.That(f.Now, Is.EqualTo(FogState.Blend(half, new FogState(7000, 46000, 0xffffffff), 0.5)), "from the fog it found, over the first");
        f.Effects.Stop(5);
        f.Effects.Step(0.25f);
        Assert.That(f.Now, Is.EqualTo(FogState.Blend(half, new FogState(7000, 46000, 0xffffffff), 0.75)), "the first one's end does not show through");
        f.Effects.Step(1);
        Assert.That(f.Now, Is.EqualTo(new FogState(7000, 46000, 0xffffffff)));
    }

    [Test]
    public void AnEarlierLongerOneIsSeenAgainWhenTheLaterEnds()
    {
        var f = new FieldOf();
        f.Effects.Start(Fog("0,0,0", 0, 1000, "4"), 5);
        f.Effects.Start(Fog("255,255,255", 7000, 46000, "1"), 6);
        f.Effects.Step(2);
        Assert.That(f.Now, Is.EqualTo(FogState.Blend(Own, new FogState(0, 1000, 0xff000000), 0.5)));
    }

    [Test]
    public void AnythingElseThatSetsTheFogIsCoveredWhileOneRuns()
    {
        var f = new FieldOf();
        f.Effects.Start(Fog("0,0,0", 0, 150, "2"), 5);
        f.Effects.Step(1);
        f.Now = Own;   // the telescope, or the field's own again
        f.Effects.Step(0.5f);
        Assert.That(f.Now, Is.EqualTo(FogState.Blend(Own, new FogState(0, 150, 0xff000000), 0.75)));
        f.Effects.Step(1);
        f.Now = Own;
        f.Effects.Step(1);
        Assert.That(f.Now, Is.EqualTo(Own), "after it, that one stays");
    }

    [Test]
    public void TheStartDelayWaitsAndALoopHoldsItsEnd()
    {
        var f = new FieldOf();
        var p = Fog("0,0,0", 0, 150, "1", "loop=\"true\"");
        p.StartDelay = 1;
        f.Effects.Start(p, 5);
        f.Effects.Step(0.5f);
        Assert.That((f.Now, f.Sets), Is.EqualTo((Own, 0)), "in the delay");
        f.Effects.Step(1);
        Assert.That(f.Now, Is.EqualTo(FogState.Blend(Own, new FogState(0, 150, 0xff000000), 0.5)));
        f.Effects.Step(10);
        Assert.That((f.Now, f.Effects.Count), Is.EqualTo((new FogState(0, 150, 0xff000000), 1)));
        f.Effects.Stop(5);
        f.Effects.Step(0.1f);
        Assert.That(f.Effects.Count, Is.Zero);
    }

    [Test]
    public void OneWithoutADurationIsNotMade()
    {
        var f = new FieldOf();
        Assert.That(f.Effects.Start(Fog("0,0,0", 0, 150, "0"), 5), Is.False);
        Assert.That(f.Effects.Start(Part("<effect type=\"light\" duration=\"1\"/>"), 5), Is.False);
        Assert.That(f.Effects.Count, Is.Zero);
    }

    [Test]
    public void ALoopOfAnEffectThatIsNotKeptIsNotMade()
    {
        var f = new FieldOf();
        var p = Fog("0,0,0", 0, 150, "1", "loop=\"true\"");
        Assert.That(f.Effects.Start(p, 0), Is.False, "nothing could stop it");
        f.Effects.Step(5);
        Assert.That((f.Now, f.Effects.Count), Is.EqualTo((Own, 0)));
        Assert.That(f.Effects.Start(p, 5), Is.True, "a kept one runs");
    }

    [Test]
    public void TheFieldEntrysEffectsBeginWhenTheFieldStands()
    {
        var f = new FieldOf(open: false) { Now = default };
        f.Effects.Start(Fog("0,0,0", 0, 150, "1"), 5);
        Assert.That(f.Effects.Count, Is.Zero, "nothing runs while the field is built");
        f.Effects.Step(5);
        Assert.That(f.Sets, Is.Zero);
        f.Now = Own;
        f.Effects.Open();
        f.Effects.Step(0.5f);
        Assert.That(f.Now, Is.EqualTo(FogState.Blend(Own, new FogState(0, 150, 0xff000000), 0.5)));
    }

    [Test]
    public void AFrameAllocatesNothingAndAnIdleOneSetsNothing()
    {
        var f = new FieldOf();
        var p = Fog("0,0,0", 0, 150, "1");
        f.Effects.Start(p, 0);
        f.Effects.Step(2);   // the list has its room
        int sets = f.Sets;
        long idle = Alloc.Least(() => { for (int i = 0; i < 10000; i++) f.Effects.Step(0.016f); });
        Assert.That((idle, f.Sets), Is.EqualTo((0L, sets)), "no fog effect");
        long running = Alloc.Least(() => { f.Effects.Start(p, 0); for (int i = 0; i < 100; i++) f.Effects.Step(0.016f); });
        Assert.That(running, Is.Zero, "one from start to end");
        Assert.That(f.Effects.Count, Is.Zero);
    }

    /// <summary>The fog script of 51000003_dg (trigger/51000003_dg/fog.xml): its Round_check turns the round effects off and the
    /// clearing one on, which was on before, and a round turns its own on. The clearing one starts from the round's fog each time.</summary>
    [Test, GameData]
    public void TheRoundsOfTheFogScriptCloseAndClear()
    {
        using var packs = new PackSet(DataSets.Dir());
        EffectPart Of(string name) => EffectTable.Parse(PackXml.Parse(packs.Read("Xml", $"effect/bg/common/{name}.xml"))).Single(p => p.Fog != null);
        var clear = Of("eff_fog_massive_restore");
        var f = new FieldOf();
        int handle = 0, clearing = 0;
        void Run(float seconds) { for (int i = 0; i < seconds * 50; i++) f.Effects.Step(0.02f); }
        void RoundCheck(int round)   // the trigger object's event: the old effect stops, then it starts when on
        {
            f.Effects.Stop(round);
            f.Effects.Stop(clearing);
            f.Effects.Start(clear, clearing = ++handle);
        }
        RoundCheck(0);
        Run(25);
        Assert.That(f.Now, Is.EqualTo(clear.Fog.State));
        foreach (var name in new[] { "eff_fog_massive", "eff_fog_massive_02", "eff_fog_massive_02", "eff_fog_massive_03", "eff_fog_massive_05" })
        {
            var part = Of(name);
            int round = ++handle;
            f.Effects.Start(part, round);
            Run(part.Duration / 2);
            Assert.That(f.Now.Far, Is.GreaterThan(part.Fog.Far).And.LessThan(clear.Fog.Far), name + " closes in");
            Run(30 - part.Duration / 2);
            Assert.That(f.Now, Is.EqualTo(part.Fog.State), name + " stays for its round");
            RoundCheck(round);
            Run(clear.Duration / 2);
            Assert.That(f.Now.Far, Is.EqualTo((part.Fog.Far + clear.Fog.Far) / 2).Within(200f), "it clears from there");
            Run(25 - clear.Duration / 2);
            Assert.That((f.Now, f.Effects.Count), Is.EqualTo((clear.Fog.State, 0)), "clear before the next");
        }
    }

    /// <summary>The blackout of 02000349_bf covers the player too, by the client's own numbers: the shaders' share is
    /// (depth - near - the camera mode's distance) / (far - near), and with that field's steep camera the player is farther from
    /// the eye than its distance on the ground. At the nearest zoom the view is level and the player stays clear.</summary>
    [Test, GameData]
    public void TheBlackoutCoversThePlayerAtTheFieldsCameraAndNotAtTheNearestZoom()
    {
        using var packs = new PackSet(DataSets.Dir());
        var black = EffectTable.Parse(PackXml.Parse(packs.Read("Xml", "effect/bg/common/eff_fog_black_500.xml"))).Single(p => p.Fog != null).Fog.State;
        var (near, far) = CameraFrustum.GameplayDefault.ShaderFogRange(black.Near, black.Far);
        var zoom = new TargetCameraZoom { Setting = FieldData.FindByXBlock(packs, "02000349_BF").Camera };
        zoom.Reset();
        Assert.That((zoom.Distance, zoom.Setting.VAngleDeg), Is.EqualTo((1100f, 30f)));
        float Share(float dist, float height)
        {
            zoom.Place(System.Numerics.Vector3.Zero, dist, 0, out var eye, out var look, out _);
            float depth = System.Numerics.Vector3.Dot(new System.Numerics.Vector3(0, height, 0) - eye, System.Numerics.Vector3.Normalize(look - eye));
            return Math.Clamp((depth - near - dist) / (far - near), 0, 1);
        }
        Assert.That((Share(zoom.Distance, 0), Share(zoom.Distance, 150)), Is.EqualTo((1f, 1f)), "feet and head");
        Assert.That(Share(TargetCameraZoom.Nearest, 60), Is.EqualTo(0f).Within(0.1f), "the nearest zoom");
    }

    /// <summary>Every fog part of the data: it has a &lt;fog&gt;, is made, needs neither a delay nor a loop, and runs from the
    /// field's fog to its own.</summary>
    [Test, GameData]
    public void EveryFogPartRunsToItsOwnFog()
    {
        using var packs = new PackSet(DataSets.Dir());
        var found = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var entry in packs.List("Xml").Where(e => e.StartsWith("effect/", StringComparison.Ordinal) && e.EndsWith(".xml", StringComparison.Ordinal)))
        {
            List<EffectPart> list;
            try { list = EffectTable.Parse(PackXml.Parse(packs.Read("Xml", entry))); } catch { continue; }
            foreach (var p in list.Where(p => p.TypeId == EffectSkipTable.TypeFog))
            {
                var f = new FieldOf();
                Assert.That(f.Effects.Start(p, 1), Is.True, entry);
                Assert.That((p.StartDelay, p.Loop, p.TopLevel), Is.EqualTo((0f, false, true)), entry);
                f.Effects.Step(p.Duration / 2);
                Assert.That(f.Now, Is.EqualTo(FogState.Blend(Own, p.Fog.State, 0.5)), entry);
                f.Effects.Step(p.Duration);
                Assert.That((f.Now, f.Effects.Count), Is.EqualTo((p.Fog.State, 0)), entry);
                found.Add(entry, $"{p.Fog.Near} {p.Fog.Far} {p.Fog.Color:x8} {p.Duration} s");
            }
        }
        TestContext.Out.WriteLine(string.Join("\n", found.Select(f => f.Key + " " + f.Value)));
        Assert.That(found, Has.Count.EqualTo(16));
        Assert.That(found["effect/bg/common/eff_fog_black_500.xml"], Is.EqualTo("0 150 ff000000 1 s"));
        Assert.That(found["effect/bg/common/eff_kanduraimpact_k.xml"], Is.EqualTo("0 2500 ff964141 3 s"));
    }
}

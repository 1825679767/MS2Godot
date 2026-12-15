using System.Numerics;
using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;
using Ms2.Formats.Text;
using Ms2.Formats.World;
using Ms2Godot.Tests;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// CEffectObject (effectobject.cpp): the kfm actor a nif part with an effectObjectKfmName makes (CNifEffect::vfunc_3,
/// nifeffectparam.cpp:685-701), its id in the owner PC's set, its seek (PC::FUN_141663be0, CEffectObject::FUN_140a539d0),
/// its turn (FUN_141663d00, vfunc_21), what it plays each frame (vfunc_53) and the part's lerp bird (CBirdMovement).
/// </summary>
[DataFixture]
public class EffectObjectTests
{
    const string VisionXml = "effect/ch/skill/soulbinder/eff_soulbinder_visiontorrent_keep_02.xml";
    const string VisionKfm = "11001560_M_Vision";

    sealed class Owner : IEffectObjectOwner
    {
        public HashSet<int> EffectObjects { get; } = new();
        public string AskedSequence { get; set; }
        public bool Skill;
        public float Speed = 1f;
        public int MoveType;
        public bool InSkillState(out float speed, out int moveType)
        {
            speed = Skill ? Speed : 0f; moveType = Skill ? MoveType : 0;
            return Skill;
        }
    }

    sealed class Clips : IEffectObjectClips
    {
        public readonly Dictionary<string, int> Ids = new(StringComparer.Ordinal);
        public readonly Dictionary<int, KfAnimation> Kfs = new();
        public readonly List<(int id, float blend, float speed)> Plays = new();
        public readonly List<bool> Holds = new();
        public readonly List<double> Seeks = new();
        public int Finds;
        public int Find(string name) { Finds++; return Ids.TryGetValue(name, out int id) ? id : -1; }
        public KfAnimation Kf(int id) => Kfs.TryGetValue(id, out var k) ? k : null;
        public void Play(int id, float blend, float speed, bool hold) { Plays.Add((id, blend, speed)); Holds.Add(hold); }
        public void Seek(double time) => Seeks.Add(time);
    }

    static Clips TwoSequences()
    {
        var c = new Clips();
        c.Ids["Idle_A"] = 0; c.Ids["Skill_B"] = 1;
        c.Kfs[0] = new KfAnimation { Name = "Idle_A", Duration = 2.0 };
        var b = new KfAnimation { Name = "Skill_B", Duration = 3.0 };
        b.TextKeys.Add((0.0, "start")); b.TextKeys.Add((1.25, "loopstart")); b.TextKeys.Add((2.5, "loopend"));
        c.Kfs[1] = b;
        return c;
    }

    // ---- the part's lerp --------------------------------------------------------------------------------------------

    [Test]
    public void ALerpTakesItsTypeAndValuesAndThePartWithoutOneTheDefaults()
    {
        var parts = EffectTable.Parse(System.Xml.Linq.XDocument.Parse(
            "<ms2><effect type=\"nif\" filePath=\"\" effectObjectKfmName=\"k\"><lerp type=\"bird\" Step=\"3\" MaxLength=\"150\" Velocity=\"350\" MinLength=\"2\"/></effect>"
            + "<effect type=\"nif\" filePath=\"a.nif\"/></ms2>"));
        Assert.That((parts[0].LerpType, parts[0].LerpStep, parts[0].LerpMaxLength, parts[0].LerpVelocity, parts[0].LerpMinLength),
            Is.EqualTo(("bird", 3f, 150f, 350f, 2f)));
        Assert.That((parts[1].LerpType ?? "", parts[1].LerpMaxLength, parts[1].LerpMinLength, parts[1].LerpVelocity),
            Is.EqualTo(("", 500f, 1f, 300f)));
        Assert.That(BirdMovement.For(parts[0]), Is.Not.Null);
        Assert.That(BirdMovement.For(parts[1]), Is.Null);
    }

    [Test, GameData]
    public void TheVisionTorrentPartIsAnEffectObjectWithABird()
    {
        using var packs = new PackSet(DataSets.Dir());
        var parts = EffectTable.Parse(PackXml.Parse(packs.Read("Xml", VisionXml)));
        var p = parts.Single(x => x.EffectObjectKfm.Length > 0);
        Assert.That((p.Type, p.FilePath ?? "", p.EffectObjectKfm, p.Loop, p.OnGround), Is.EqualTo(("nif", "", VisionKfm, true, false)));
        var bird = BirdMovement.For(p);
        Assert.That(bird, Is.Not.Null);
        Assert.That((bird.Rate, bird.MaxLength, bird.Velocity), Is.EqualTo((3f, 150f, 350f)));
    }

    // ---- the bird ---------------------------------------------------------------------------------------------------

    [Test]
    public void TheBirdTakesItsFirstTargetThenFliesAtItsVelocityAndLandsWithinAStep()
    {
        var b = new BirdMovement { Velocity = 300f, MaxLength = 300f, Rate = 0.0003f };
        b.Update(0.1f, new Vector3(10, 20, 30), Quaternion.Identity);
        Assert.That(b.Translate, Is.EqualTo(new Vector3(10, 20, 30)), "the first update snaps to the target");
        b.Update(0.1f, new Vector3(110, 20, 30), Quaternion.Identity);
        Assert.That(b.Translate.X, Is.EqualTo(40f).Within(1e-3), "100 away at 300/s: 30 in 0.1 s");
        Assert.That((b.Translate.Y, b.Translate.Z), Is.EqualTo((20f, 30f)));
        b.Update(0.5f, new Vector3(110, 20, 30), Quaternion.Identity);
        Assert.That(b.Translate, Is.EqualTo(new Vector3(110, 20, 30)), "70 left is within 0.5 s: the target is taken");
    }

    [Test]
    public void TheBirdFliesFasterByItsRateBeyondTheMaxLength()
    {
        var b = new BirdMovement { Velocity = 350f, MaxLength = 150f, Rate = 3f };
        b.Update(0.01f, Vector3.Zero, Quaternion.Identity);
        b.Update(0.01f, new Vector3(450, 0, 0), Quaternion.Identity);
        // 300 past 150: 350 + 350 * 2 * 3 = 2450/s
        Assert.That(b.Translate.X, Is.EqualTo(24.5f).Within(1e-3));
    }

    [Test]
    public void TheBirdTurnsAThirdOfTheWayEachUpdate()
    {
        var b = new BirdMovement();
        b.Update(0.1f, Vector3.Zero, Quaternion.Identity);
        var goal = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2);
        b.Update(0.1f, Vector3.Zero, goal);
        float angle = 2 * MathF.Acos(Math.Clamp(b.Rotate.W, -1f, 1f));
        Assert.That(angle, Is.EqualTo(MathF.PI / 2 * 0.33f).Within(1e-3));
    }

    // ---- the world's ids and the owner's set -------------------------------------------------------------------------

    [Test]
    public void AnObjectTakesTheLowestFreeIdAndItsOwnerListsItUntilItIsDestroyed()
    {
        var w = new EffectObjectWorld();
        var o = new Owner();
        var a = w.Create(o, null, 1.3f, null);
        var b = w.Create(o, null, 1f, null);
        Assert.That((a.Id, b.Id, a.Scale), Is.EqualTo((EffectObjectWorld.FirstId, EffectObjectWorld.FirstId + 1, 1.3f)));
        Assert.That(o.EffectObjects, Is.EquivalentTo(new[] { a.Id, b.Id }));
        w.Destroy(a);
        Assert.That((a.Freed, w.Count, w.Find(a.Id)), Is.EqualTo((true, 1, (EffectObject)null)));
        Assert.That(o.EffectObjects, Is.EquivalentTo(new[] { b.Id }));
        Assert.That(w.Create(null, null, 1f, null).Id, Is.EqualTo(EffectObjectWorld.FirstId), "the freed id is the lowest again");
        w.Destroy(a);
        Assert.That(w.Count, Is.EqualTo(2), "a second destroy leaves the id's new object");
    }

    // ---- the seek (FUN_141663be0 -> FUN_140a539d0) -------------------------------------------------------------------

    [Test]
    public void TheSeekStartsTheSequenceAtOnceAndLandsOnItsKey()
    {
        var w = new EffectObjectWorld();
        var o = new Owner();
        var c = TwoSequences();
        var obj = w.Create(o, new EffectObjectAnim(null, c), 1f, null);
        Assert.That(w.Seek(o, "Skill_B", 1.5f, "loopstart"), Is.EqualTo(1));
        Assert.That(c.Plays, Is.EqualTo(new[] { (1, 0f, 1.5f) }), "forced, no blend, at the skill's speed");
        Assert.That(c.Seeks, Is.EqualTo(new[] { 1.25 }));
        Assert.That(obj.Anim.Target, Is.EqualTo(1));
        Assert.That(obj.Anim.Seek("Skill_B", 1f, "nokey"), Is.EqualTo(3.0), "no such key: the sequence's length");
        Assert.That(obj.Anim.Seek("Missing", 1f, "loopstart"), Is.EqualTo(-1));
        Assert.That(w.Seek(o, "Missing", 1f, "loopstart"), Is.Zero);
        w.Destroy(obj);
        Assert.That(w.Seek(o, "Skill_B", 1f, "loopstart"), Is.Zero, "a freed object is no longer reached");
    }

    [Test, GameData]
    public void EveryVisionKfmBlendHoldsItsDestinationAndNoOtherTransitionDoes()
    {
        // the one kfm effect object of the data (EffectObjectKfmTests): each ordered pair of its sequences, played one after the
        // other, holds the second on its first frame exactly when the kfm gives the pair a BLEND with a duration
        // (NiControllerSequence::StartBlend, NiControllerSequence.cpp:1096-1117); a CROSSFADE and a cut play at once
        var (packs, _) = NifEnv.Open();
        using var __ = packs;
        const string archive = "Resource/Model/Npc";
        var kfmEntry = packs.FindByFileName(archive, VisionKfm.ToLowerInvariant() + ".kfm");
        Assert.That(kfmEntry, Is.Not.Null, "the kfm is in the npc models");
        var kfm = KfmFile.Load(packs.Read(archive, kfmEntry));
        var byType = new SortedDictionary<string, int>(StringComparer.Ordinal);
        int pairs = 0, held = 0;
        foreach (var a in kfm.Sequences)
            foreach (var b in kfm.Sequences)
            {
                if (a.Id == b.Id) continue;
                var clips = new Clips();
                clips.Ids["A"] = a.Id; clips.Ids["B"] = b.Id;
                var anim = new EffectObjectAnim(kfm, clips);
                anim.Play("A", 1f);
                anim.Play("B", 1.2f);
                var tr = kfm.GetTransition(a.Id, b.Id);
                bool blend = tr.Type == KfmFile.TransitionType.Blend && tr.Duration > 0;
                string key = $"{tr.Type} {tr.Duration:0.###}";
                byType[key] = byType.GetValueOrDefault(key) + 1;
                pairs++;
                if (blend) held++;
                Assert.That(clips.Holds, Is.EqualTo(new[] { false, blend }), $"{a.Name} -> {b.Name}: {key}");
                Assert.That(clips.Plays[^1], Is.EqualTo((b.Id, tr.Duration, 1.2f)), $"{a.Name} -> {b.Name}");
            }
        TestContext.Out.WriteLine($"{pairs} pairs, {held} held: " + string.Join(", ", byType.Select(kv => $"{kv.Key} x{kv.Value}")));
        // both data sets: every pair cross fades over 0.1 s, so no effect object of the data holds a sequence today
        Assert.That((pairs, held), Is.EqualTo((17 * 16, 0)));
        Assert.That(byType, Is.EqualTo(new SortedDictionary<string, int> { ["CrossFade 0.1"] = 17 * 16 }));
    }

    [Test, GameData]
    public void AKfmBlendHoldsTheDestinationAndACrossfadeDoesNot()
    {
        // the effect object's actor plays any kfm's transitions as the actor manager does: the first BLEND and the first
        // CROSSFADE row of the worn item kfms (ItemKfmBlendSweepTests counts them) through the effect object's play
        using var packs = new PackSet(DataSets.Dir());
        const string archive = "Resource/Model/Item";
        (KfmFile kfm, int a, int b)? blend = null, cross = null;
        foreach (var e in packs.List(archive).Where(e => e.EndsWith(".kfm", StringComparison.Ordinal)).Order(StringComparer.Ordinal))
        {
            KfmFile k;
            try { k = KfmFile.Load(packs.Read(archive, e)); } catch (InvalidDataException) { continue; }
            foreach (var x in k.Sequences)
                foreach (var y in k.Sequences)
                {
                    if (x.Id == y.Id) continue;
                    var t = k.GetTransition(x.Id, y.Id);
                    if (t.Duration <= 0) continue;
                    if (t.Type == KfmFile.TransitionType.Blend) blend ??= (k, x.Id, y.Id);
                    else if (t.Type == KfmFile.TransitionType.CrossFade) cross ??= (k, x.Id, y.Id);
                }
            if (blend != null && cross != null) break;
        }
        Assert.That((blend != null, cross != null), Is.EqualTo((true, true)), "the item kfms carry both kinds");
        foreach (var (pair, hold) in new[] { (blend.Value, true), (cross.Value, false) })
        {
            var clips = new Clips();
            clips.Ids["A"] = pair.a; clips.Ids["B"] = pair.b;
            var anim = new EffectObjectAnim(pair.kfm, clips);
            anim.Play("A", 1f);
            anim.Play("B", 1f);
            float d = pair.kfm.GetTransition(pair.a, pair.b).Duration;
            Assert.That(clips.Holds, Is.EqualTo(new[] { false, hold }), $"{pair.kfm.Nif} {pair.a} -> {pair.b}");
            Assert.That(clips.Plays[^1], Is.EqualTo((pair.b, d, 1f)));
        }
    }

    [Test]
    public void ASeekAndAFirstPlayNeverHold()
    {
        var c = TwoSequences();
        var anim = new EffectObjectAnim(null, c);
        anim.Play("Idle_A", 1f);
        anim.Play("Skill_B", 1f);
        anim.Seek("Idle_A", 1f, "loopstart");
        Assert.That(c.Holds, Is.EqualTo(new[] { false, false, false }), "no kfm: no transition; a forced seek starts at once");
    }

    [Test, GameData]
    public void TheVisionKfmSequencesSeekToTheirEndForTheyHaveNoLoopStart()
    {
        var (packs, spec) = NifEnv.Open();
        using var _ = packs;
        const string archive = "Resource/Model/Npc";
        var kfmEntry = packs.FindByFileName(archive, VisionKfm.ToLowerInvariant() + ".kfm");
        Assert.That(kfmEntry, Is.Not.Null, "the kfm is in the npc models");
        string folder = kfmEntry[..kfmEntry.LastIndexOf('/')];
        var kfm = KfmFile.Load(packs.Read(archive, kfmEntry));
        var clips = new Clips();
        int withLoop = 0;
        var lines = new List<string>();
        foreach (var s in kfm.Sequences)
        {
            clips.Ids[s.Name] = s.Id;
            var kf = KfAnimation.Load(NifFile.Load(spec, packs.Read(archive, $"{folder}/{Path.GetFileName(s.KfPath.Replace('\\', '/')).ToLowerInvariant()}")));
            clips.Kfs[s.Id] = kf;
            var key = kf.TextKeys.FirstOrDefault(k => k.text == "loopstart");
            if (key.text != null) withLoop++;
            lines.Add($"{s.Name}={(key.text != null ? key.time.ToString("0.###") : "-")}/{kf.Duration:0.###}[{string.Join(",", kf.TextKeys.Select(k => k.text + "@" + k.time.ToString("0.###")))}]");
        }
        TestContext.Out.WriteLine($"{kfm.Sequences.Count} sequences: " + string.Join(" ", lines));
        // the actor's kfs hold only "start" and "end": FUN_141b6fe90 finds no "loopstart" and gives the length
        Assert.That((kfm.Sequences.Count, withLoop), Is.EqualTo((17, 0)));
        Assert.That(clips.Ids.ContainsKey("Soulbinder_VisionTorrent_A"), Is.True);
        var anim = new EffectObjectAnim(kfm, clips);
        foreach (var s in kfm.Sequences)
        {
            clips.Seeks.Clear();
            double t = anim.Seek(s.Name, 1f, "loopstart");
            Assert.That(t, Is.EqualTo(clips.Kfs[s.Id].Duration), s.Name);
            Assert.That(clips.Seeks, Is.EqualTo(new[] { t }), s.Name);
        }
    }

    // ---- the turn (FUN_141663d00 -> FUN_140a53b30; vfunc_21) ----------------------------------------------------------

    [Test]
    public void ANewDirectionIsRefusedInASkillOfMoveTypeTwoButThePcTurnIsTaken()
    {
        var w = new EffectObjectWorld();
        var o = new Owner { Skill = true, MoveType = 2 };
        var obj = w.Create(o, null, 1f, null);
        var yaw = EffectObjectWorld.Yaw(90f);
        Assert.That(obj.Turn(yaw), Is.False);
        Assert.That(obj.Direction, Is.EqualTo(Quaternion.Identity));
        Assert.That(obj.Turn(Quaternion.Identity), Is.True, "the same direction is not new");
        o.MoveType = 1;
        Assert.That(obj.Turn(yaw), Is.True);
        Assert.That(obj.Direction, Is.EqualTo(yaw));
        o.MoveType = 2;
        w.Turn(o, EffectObjectWorld.Yaw(30f));
        Assert.That(obj.Direction, Is.EqualTo(EffectObjectWorld.Yaw(30f)), "the PC's turn has no test");
        var v = Vector3.Transform(Vector3.UnitX, EffectObjectWorld.Yaw(90f));
        Assert.That(v.X, Is.EqualTo(0f).Within(1e-5));
        Assert.That(v.Y, Is.EqualTo(1f).Within(1e-5), "the client's turn about z: x goes to y");
    }

    // ---- each frame (CNifEffect::vfunc_9, vfunc_53) ------------------------------------------------------------------

    [Test]
    public void EachFrameTheObjectStandsAtTheRootAndPlaysWhatItsOwnerAskedAtTheSkillSpeed()
    {
        var w = new EffectObjectWorld();
        var o = new Owner { AskedSequence = "Idle_A" };
        var c = TwoSequences();
        var obj = w.Create(o, new EffectObjectAnim(null, c), 1f, null);
        var r = EffectObjectWorld.Yaw(45f);
        obj.Update(0.016f, new Vector3(1, 2, 3), r);
        Assert.That((obj.Position, obj.Direction), Is.EqualTo((new Vector3(1, 2, 3), r)));
        Assert.That(c.Plays, Is.EqualTo(new[] { (0, 0f, 1f) }), "out of the skill state: speed 1");
        obj.Update(0.016f, new Vector3(1, 2, 3), r);
        Assert.That(c.Plays, Has.Count.EqualTo(1), "the playing target is not restarted");
        o.Skill = true; o.Speed = 1.4f; o.AskedSequence = "Skill_B";
        obj.Update(0.016f, new Vector3(1, 2, 3), r);
        Assert.That(c.Plays[^1], Is.EqualTo((1, 0f, 1.4f)));
        Assert.That(obj.Anim.Speed, Is.EqualTo(1.4f));
        o.AskedSequence = "NotInTheKfm";
        obj.Update(0.016f, new Vector3(1, 2, 3), r);
        Assert.That((c.Plays.Count, obj.Anim.Target), Is.EqualTo((2, 1)), "a name the actor lacks keeps the target");
        w.Destroy(obj);
        obj.Update(0.016f, new Vector3(9, 9, 9), r);
        Assert.That(obj.Position, Is.EqualTo(new Vector3(1, 2, 3)), "a freed object no longer moves");
    }

    [Test]
    public void AFrameOfAnObjectWithABirdAllocatesNothing()
    {
        var w = new EffectObjectWorld();
        var o = new Owner { AskedSequence = "Idle_A", Skill = true, Speed = 1.2f };
        var obj = w.Create(o, new EffectObjectAnim(null, TwoSequences()), 1.3f, new BirdMovement { MaxLength = 150, Rate = 3, Velocity = 350 });
        var r = EffectObjectWorld.Yaw(10f);
        int i = 0;
        void Frames()
        {
            for (int n = 0; n < 1000; n++, i++)
                obj.Update(0.016f, new Vector3(i % 200, (i * 7) % 90, 50), r);
        }
        Frames();
        Assert.That(Alloc.Least(Frames), Is.EqualTo(0));
    }
}

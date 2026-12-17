using System;
using System.Collections.Generic;
using System.Xml.Linq;
using Ms2.Formats.World;
using Ms2.Net.Replay;
using Ms2.Ui;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// Tests for couple emotion ground placement entity refusals (StateCoupleEmotion FUN_140b84dc0,
/// statecoupleemotion.cpp:1298-1309) and NPC emo_ text key dispatch into FaceEmotion
/// (PCBase::TextKeyEvent, pcbase.cpp:1032-1039).
/// </summary>
[DataFixture]
public class EmoteAndFaceGapTests
{
    static FieldEntity Entity(string modelName, string[] mixins, Dictionary<string, string> props = null)
    {
        var raw = new XEntity { Id = "test-id", ModelName = modelName };
        if (props != null)
            foreach (var (k, v) in props) raw.Props[k] = v;
        var flat = new FlatModel { Name = modelName };
        if (mixins != null)
            foreach (var m in mixins) flat.Mixins.Add(m);
        return new FieldEntity { Raw = raw, Flat = flat };
    }

    [Test]
    public void CouplePlacementRefusesAllFiveClientEntityKindsAndAllowsGround()
    {
        // Normal ground block: allowed
        var ground = Entity("MS2CubeProp", new[] { "MS2CubeProp" }, new() { ["CubeType"] = "Ground" });
        Assert.That(CoupleEmotionCast.EntityRefusesPlacement(ground), Is.False);

        // 1. CubeType == "Fluid" (0x15014205 -> FUN_1408a01e0 == 0x40)
        var fluid = Entity("MS2CubeProp", new[] { "MS2CubeProp" }, new() { ["CubeType"] = "Fluid" });
        Assert.That(CoupleEmotionCast.EntityRefusesPlacement(fluid), Is.True);

        // 2. Model contains MS2Breakable (0xd3b04f05)
        var breakable = Entity("Crate", new[] { "MS2Breakable" });
        Assert.That(CoupleEmotionCast.EntityRefusesPlacement(breakable), Is.True);

        // 3. Model contains MS2Liftable (0x032767dd)
        var liftable = Entity("Lift", new[] { "MS2Liftable" });
        Assert.That(CoupleEmotionCast.EntityRefusesPlacement(liftable), Is.True);

        // 4. Model contains MS2InteractObject (0x72f49865)
        var interact = Entity("Lever", new[] { "MS2InteractObject" });
        Assert.That(CoupleEmotionCast.EntityRefusesPlacement(interact), Is.True);

        // 5. WorldService::m_5e8 vibrate entity (MS2Vibrate + Enabled=True + non-zero ShapeDimensions)
        var vibrate = Entity("Tree", new[] { "MS2Vibrate" }, new() { ["Enabled"] = "True", ["ShapeDimensions"] = "150, 150, 150" });
        Assert.That(CoupleEmotionCast.EntityRefusesPlacement(vibrate), Is.True);

        // Disabled vibrate entity is NOT registered in WorldService::m_5e8 -> allowed
        var disabledVibrate = Entity("Tree", new[] { "MS2Vibrate" }, new() { ["Enabled"] = "False", ["ShapeDimensions"] = "150, 150, 150" });
        Assert.That(CoupleEmotionCast.EntityRefusesPlacement(disabledVibrate), Is.False);
    }

    sealed class FakeFaceTex : IFaceTexture
    {
        public string ShownBase;
        public bool Has(string target) => target == "FA";
        public bool Show(string target, string baseEntry, string controlEntry) { ShownBase = baseEntry; return true; }
        public void Stop() => ShownBase = null;
    }

    struct FaceSink : ITextKeySink
    {
        public FaceEmotion Face;
        public long NowMs;
        public bool Key(double time, string key) { Face.TextKey(key, NowMs); return true; }
    }

    [Test, GameData]
    public void NpcFaceTextKeyReaderPlaysEmoKeyAndRespectsTriggerLock()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var group = new EmotionTable(packs, EmotionTable.Item).Group(10300003);
        Assert.That(group, Is.Not.Null);

        var tex = new FakeFaceTex();
        var face = new FaceEmotion(tex, own: false);
        face.UseGroup(group);

        var keys = new (double, string)[] { (0.1, "step"), (0.25, "emo_Angry") };
        var reader = new TextKeyReader();
        var sink = new FaceSink { Face = face, NowMs = 100 };
        reader.Advance(keys, 0.3, wrap: false, ref sink);

        Assert.That(face.Current, Is.EqualTo("Angry").IgnoreCase);

        // Trigger lock disables text keys until rested (PCBase::TextKeyEvent m_b9d1)
        face.Trigger("default", 200);
        Assert.That(face.TextKeys, Is.False);
        reader.Restart();
        sink = new FaceSink { Face = face, NowMs = 250 };
        reader.Advance(keys, 0.3, wrap: false, ref sink);
        Assert.That(face.Current, Is.EqualTo("default").IgnoreCase);
    }
}

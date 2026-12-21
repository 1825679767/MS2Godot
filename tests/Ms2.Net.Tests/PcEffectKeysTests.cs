using Ms2.Formats.Text;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Replay;
using NUnit.Framework;

namespace Ms2.Net.Tests;

/// <summary>
/// PCBase::TextKeyEvent's effect keys (pcbase.cpp:1009-1031) and AnimActivated's removal of the kept ones (:989-995,
/// FUN_141679e90 :3592-3599): <see cref="PcEffectKeys"/>. The data part: FALL_DAMAGE's sequence carries the fall's voice on
/// both bodies, and every effect key of the PC bodies names an effect xml that is there.
/// </summary>
[NonParallelizable]
[DataFixture]
public class PcEffectKeysTests
{
    sealed class Calls
    {
        public readonly List<string> Out = new();
        public object Layer = new();
        int next = 1;
        public PcEffectKeys Keys()
        {
            var k = new PcEffectKeys();
            k.Insert = fx => Out.Add("insert:" + fx);
            k.Spawn = fx => { Out.Add("keep:" + fx); return next++; };
            k.Remove = id => Out.Add("stop:" + id);
            k.Layer = () => Layer;
            return k;
        }
    }

    [Test]
    public void AnEffectKeyInsertsItsXmlOnThePc()
    {
        var c = new Calls();
        var k = c.Keys();
        Assert.That(k.Key("effect_CH/Emotion/Eff_Female_DropDamg.xml", "Jump_Damg_A"), Is.True);
        Assert.That(c.Out, Is.EqualTo(new[] { "insert:CH/Emotion/Eff_Female_DropDamg.xml" }));
        Assert.That(k.KeptCount, Is.Zero, "an insert is kept by nothing");
    }

    /// <summary>A looping sequence passes the same effect keys each pass (an npc's step effects, a corpse's looping death
    /// sequence): the xml name is cut once per key, so a later pass gives the same string and allocates nothing; a stream of
    /// new key strings does not grow the names past their bound.</summary>
    [Test]
    public void ALoopingKeyIsCutOnceAndAllocatesNothingAfter()
    {
        var k = new PcEffectKeys();
        string inserted = null;
        int kept = 0;
        k.Insert = fx => inserted = fx;
        k.Spawn = fx => { inserted = fx; return ++kept; };
        k.Remove = _ => { };
        k.Layer = () => k;
        string step = new string("effect_NPC/Common/Eff_NPC_Step_Grass.xml".AsSpan()), aura = new string("ani_eff_NPC/Common/Eff_Aura.xml".AsSpan());
        Assert.That(k.Key(step, "Walk_A"), Is.True);
        string first = inserted;
        Assert.That(first, Is.EqualTo("NPC/Common/Eff_NPC_Step_Grass.xml"));
        Assert.That(k.Key(aura, "Walk_A"), Is.True);
        string firstKept = inserted;
        for (int i = 0; i < 4; i++) { k.Key(step, "Walk_A"); k.Key(aura, "Walk_A"); }
        // the least of three windows: a cut per pass allocates in each (88 B a key), the runtime's own one-off (tiering) in one
        long bytes = long.MaxValue;
        int played = 0;
        for (int r = 0; r < 3; r++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 1000; i++) if (k.Key(step, "Walk_A")) played++;
            bytes = Math.Min(bytes, GC.GetAllocatedBytesForCurrentThread() - before);
        }
        Assert.That(played, Is.EqualTo(3000));
        Assert.That(bytes, Is.Zero, "a repeated effect key allocates per pass");
        Assert.That(ReferenceEquals(inserted, first), Is.True, "the repeated key's name was cut again");
        k.Key(aura, "Walk_A");
        Assert.That(ReferenceEquals(inserted, firstKept), Is.True, "the repeated kept key's name was cut again");

        for (int i = 0; i < 2 * PcEffectKeys.MaxCutNames; i++) k.Key("effect_x" + i + ".xml", "Walk_A");
        Assert.That(PcEffectKeys.CutNamesHeld, Is.LessThanOrEqualTo(PcEffectKeys.MaxCutNames), "the names grew past their bound");
        Assert.That(inserted, Is.EqualTo("x" + (2 * PcEffectKeys.MaxCutNames - 1) + ".xml"), "a key past the bound is still cut");
    }

    [Test]
    public void OtherKeysAreNotEffectKeys()
    {
        var c = new Calls();
        var k = c.Keys();
        foreach (var key in new[] { "run0", "walk", "emo_Angry", "end", "EventSound_x", "effect", "ani_eff" })
            Assert.That(k.Key(key, "Idle_A"), Is.False, key);
        Assert.That(k.Key(null, "Idle_A"), Is.False);
        Assert.That(c.Out, Is.Empty);
    }

    [Test]
    public void AnEmptyPathPlaysNothing()
    {
        var c = new Calls();
        var k = c.Keys();
        Assert.That(k.Key("effect_", "A"), Is.True);
        Assert.That(k.Key("ani_eff_", "A"), Is.True);
        Assert.That(c.Out, Is.Empty);
        Assert.That(k.KeptCount, Is.Zero);
    }

    [Test]
    public void AKeptEffectStaysWhileItsSequenceRunsAndStopsWhenAnotherStarts()
    {
        var c = new Calls();
        var k = c.Keys();
        k.Key("ani_eff_Eff_Wing.xml", "MajesticWing_Jump_Damg_A");
        k.Key("ani_eff_Eff_Wing2.xml", "MajesticWing_Jump_Damg_A");
        k.Activated("MajesticWing_Jump_Damg_A");   // the same sequence again keeps them (m_unk_d20 == the sequence)
        Assert.That(k.KeptCount, Is.EqualTo(2));
        k.Activated("Idle_A");
        Assert.That(c.Out, Is.EqualTo(new[] { "keep:Eff_Wing.xml", "keep:Eff_Wing2.xml", "stop:1", "stop:2" }));
        Assert.That(k.KeptCount, Is.Zero);
        k.Activated("Run_A");
        Assert.That(c.Out, Has.Count.EqualTo(4), "nothing left to stop");
    }

    [Test]
    public void ANothingSpawnedKeepsNoHandle()
    {
        var c = new Calls();
        var k = c.Keys();
        k.Spawn = _ => 0;
        k.Key("ani_eff_Missing.xml", "A");
        Assert.That(k.KeptCount, Is.Zero);
        k.Activated("B");
        Assert.That(c.Out, Is.Empty);
    }

    [Test]
    public void AKeptEffectOfAnotherFieldIsNotStopped()
    {
        var c = new Calls();
        var k = c.Keys();
        k.Key("ani_eff_A.xml", "Idle_A");
        c.Layer = new object();   // the next field's effect layer numbers its ids again
        k.Key("ani_eff_B.xml", "Idle_A");
        k.Clear();
        Assert.That(c.Out, Is.EqualTo(new[] { "keep:A.xml", "keep:B.xml", "stop:2" }));
        Assert.That(k.KeptCount, Is.Zero);
    }

    static readonly string[] Bodies = { "female", "male" };

    /// <summary>pcactiondata FALL_DAMAGE's sequence on each body carries effect_CH/Emotion/Eff_&lt;Gender&gt;_DropDamg.xml at 0, the
    /// voice CSceneStateGame plays itself only for a pc on a mount (scenestategame.cpp:5815-5842); the effect has a sound.</summary>
    [Test]
    [GameData]
    public void FallDamageSequenceCarriesTheVoiceOnBothBodies()
    {
        using var packs = new PackSet(DataSets.Dir());
        var actions = PackXml.Parse(packs.Read("Xml", "table/pcactiondata.xml"));
        string seq = actions.Root.Elements("group").First(g => (string)g.Attribute("groupID") == "0")
            .Elements("v").First(v => (string)v.Attribute("type") == "FALL_DAMAGE").Attribute("names").Value.Split(',')[0].Trim();
        Assert.That(seq, Is.EqualTo("Jump_Damg_A"));
        var effects = new EffectTable(packs);
        foreach (var body in Bodies)
        {
            var keys = Companion(packs, body);
            Assert.That(keys.TryGetValue(seq, out var list), Is.True, body);
            string want = $"effect_CH/Emotion/Eff_{(body == "female" ? "Female" : "Male")}_DropDamg.xml";
            Assert.That(list.Select(k => k.text), Does.Contain(want), body);
            var parts = effects.Get(want[PcEffectKeys.EffectPrefix.Length..]);
            Assert.That(parts?.Any(p => p.Type is "sound" or "soundEvent"), Is.True, $"{body}: the effect has a sound");
        }
    }

    /// <summary>Every effect_ and ani_eff_ key of the PC bodies' companion xml: its effect xml is there (but the kms data's
    /// two wedding skin idles).</summary>
    [Test]
    [GameData]
    public void EveryBodyEffectKeyNamesAnEffect()
    {
        using var packs = new PackSet(DataSets.Dir());
        var effects = new EffectTable(packs);
        var missing = new List<string>();
        int keys = 0, kept = 0, withSound = 0;
        foreach (var body in Bodies)
            foreach (var (seq, list) in Companion(packs, body))
                foreach (var (_, text) in list)
                {
                    string path = text.StartsWith(PcEffectKeys.KeptPrefix, StringComparison.Ordinal) ? text[PcEffectKeys.KeptPrefix.Length..]
                        : text.StartsWith(PcEffectKeys.EffectPrefix, StringComparison.Ordinal) ? text[PcEffectKeys.EffectPrefix.Length..] : null;
                    if (path == null) continue;
                    keys++;
                    if (text.StartsWith(PcEffectKeys.KeptPrefix, StringComparison.Ordinal)) kept++;
                    var parts = effects.Get(path);
                    if (parts == null || parts.Count == 0) { missing.Add($"{body}/{seq}: {text}"); continue; }
                    if (parts.Any(p => p.Type is "sound" or "soundEvent")) withSound++;
                }
        TestContext.Out.WriteLine($"{DataSets.Name}: {keys} effect keys ({kept} kept), {withSound} with a sound, {missing.Count} missing");
        Assert.That(keys, Is.GreaterThan(100));
        // the kms data has no Item/SpecialSkin/Wedding effects: those two ani_eff_ keys spawn nothing, so nothing is kept
        // (a 0 handle, pcbase.cpp:1027); every effect_ key is there
        Assert.That(missing.Where(m => !m.Contains(": " + PcEffectKeys.KeptPrefix + "Item/SpecialSkin/Wedding/")), Is.Empty);
        Assert.That(missing, Has.Count.LessThanOrEqualTo(2));
    }

    static Dictionary<string, List<(double time, string text)>> Companion(PackSet packs, string body) =>
        KfCompanionKeys.Parse(PackXml.Parse(packs.Read("Resource/Model/Character", $"{body}/{body}.xml")));
}

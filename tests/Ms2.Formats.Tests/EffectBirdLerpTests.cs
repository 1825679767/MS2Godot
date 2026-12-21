using System.Globalization;
using System.Xml.Linq;
using Ms2.Formats.Pack;
using Ms2.Formats.Text;
using Ms2.Formats.World;
using NUnit.Framework;
using Vector3 = System.Numerics.Vector3;
using Quaternion = System.Numerics.Quaternion;

namespace Ms2.Formats.Tests;

/// <summary>The effect xmls' &lt;lerp&gt; parts: CNifEffect::vfunc_3 (nifeffectparam.cpp:693-702) makes a CBirdMovement for
/// type "bird" (CompareNoCase) and no movement for any other type; the bird goes on the root of every nif part, a kfm
/// effect object's or a plain nif scene's.</summary>
[DataFixture]
public class EffectBirdLerpTests
{
    [Test]
    public void AResetBirdTakesItsTargetAgainOnItsNextUpdate()
    {
        var b = new BirdMovement { Velocity = 350f, MaxLength = 150f, Rate = 3f };
        b.Update(0.016f, Vector3.Zero, Quaternion.Identity);
        b.Update(0.016f, new Vector3(1000, 0, 0), Quaternion.Identity);
        Assert.That(b.Started && b.Translate.X < 1000f, Is.True, "a started bird flies toward a far target");
        b.Reset();
        Assert.That(b.Started, Is.False);
        b.Update(0.016f, new Vector3(-50, 20, 5), Quaternion.Identity);
        Assert.That(b.Translate, Is.EqualTo(new Vector3(-50, 20, 5)), "the first update after the reset takes the target");
    }

    /// <summary>Every &lt;lerp&gt; in the effect xmls: on a nif part, of type bird, and the part's bird carries the xml's
    /// values (the reader's defaults where one is missing); one 1/60 s update after a target 300 away moves it by the client's
    /// speed (vfunc_2 @0x141625a40). Bad: a lerp of another type or part, a part without its bird, a value that differs, a
    /// bird that lands on the target at once, a bird part on the ground.</summary>
    [GameData]
    [DataCase("MS2_DATA", 89, 34)]
    [DataCase("MS2_GMS2_DATA", 89, 34)]
    public void EveryLerpInTheEffectXmlsIsABirdOnANifPart(string variable, int expectParts, int expectXmls)
    {
        using var packs = new PackSet(DataSets.Dir());
        int parts = 0, xmls = 0, bad = 0, delayed = 0;
        var report = new List<string>();
        var effectXmls = packs.List("Xml").Where(e => e.StartsWith("effect/", StringComparison.Ordinal) && e.EndsWith(".xml", StringComparison.Ordinal)).OrderBy(e => e, StringComparer.Ordinal).ToList();
        // the later GMS2 build (Steam depot, 15205 effect xmls, 14780 in the 2021 set) has five more lerp parts in five more xmls, whichever variable names it
        if (DataSets.IsLaterGms2Build(packs)) (expectParts, expectXmls) = (94, 39);
        foreach (var entry in effectXmls)
        {
            XDocument x;
            List<EffectPart> list;
            try { x = PackXml.Parse(packs.Read("Xml", entry)); list = EffectTable.Parse(x); } catch { continue; }
            var raw = x.Descendants("effect").Where(e => e.Element("lerp") != null).ToList();
            if (raw.Count == 0) continue;
            xmls++;
            var withLerp = list.Where(p => !string.IsNullOrEmpty(p.LerpType)).ToList();
            if (withLerp.Count != raw.Count) { bad++; report.Add($"{entry}: {raw.Count} lerps, {withLerp.Count} parts read with one"); continue; }
            for (int i = 0; i < raw.Count; i++)
            {
                parts++;
                var l = raw[i].Element("lerp");
                var p = withLerp[i];
                var b = BirdMovement.For(p);
                (float max, float min, float step, float vel) want = (F(l, "MaxLength", 500f), F(l, "MinLength", 1f), F(l, "Step", 0.01f), F(l, "Velocity", 300f));
                if ((string)raw[i].Attribute("type") != "nif" || !string.Equals((string)l.Attribute("type"), "bird", StringComparison.OrdinalIgnoreCase) || b == null)
                { bad++; report.Add($"{entry} part {i}: type {(string)raw[i].Attribute("type")} lerp {(string)l.Attribute("type")}, bird {(b == null ? "none" : "made")}"); continue; }
                // EffectInstance steps the bird after its onGround snap, the client before it (effectservice.cpp:967-983): the
                // same only while no bird part is on the ground
                if (p.OnGround) { bad++; report.Add($"{entry} part {i}: a bird part on the ground"); continue; }
                if (p.StartDelay > 0) delayed++;
                if ((b.MaxLength, b.MinLength, b.Rate, b.Velocity) != want)
                { bad++; report.Add($"{entry} part {i}: bird {(b.MaxLength, b.MinLength, b.Rate, b.Velocity)}, xml {want}"); continue; }
                b.Update(1f / 60, Vector3.Zero, Quaternion.Identity);
                b.Update(1f / 60, new Vector3(300, 0, 0), Quaternion.Identity);
                float speed = b.Velocity + b.Velocity * (MathF.Max(0, 300 - b.MaxLength) / b.MaxLength) * b.Rate;
                float expect = 300 / speed <= 1f / 60 ? 300 : speed / 60;
                if (MathF.Abs(b.Translate.X - expect) > 1e-3f || b.Translate.X >= 300)
                { bad++; report.Add($"{entry} part {i}: flew {b.Translate.X} of 300, the client {expect}"); }
            }
        }
        TestContext.Out.WriteLine($"{DataSets.Name}: {xmls} effect xmls with a lerp, {parts} lerp parts, {delayed} with a start delay, {bad} bad");
        foreach (var r in report.Take(30)) TestContext.Out.WriteLine(r);
        Assert.That(bad, Is.Zero, string.Join("\n", report.Take(10)));
        Assert.That((parts, xmls), Is.EqualTo((expectParts, expectXmls)), "the bird parts the census found (one is the kfm effect object's)");
    }

    static float F(XElement l, string name, float dflt) =>
        float.TryParse((string)l.Attribute(name), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : dflt;
}

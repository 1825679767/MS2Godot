using System.Xml.Linq;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>The monochrome, radialBlur, gaussianBlur and postShimmer parts (<see cref="EffectScreenPassParam"/>): the values each
/// kind reads, their defaults, who they are refused for, and every such part of the effect xmls on both data sets.</summary>
[DataFixture]
public class ScreenPassParamTests
{
    static EffectPart Part(string attrs) =>
        EffectTable.Parse(XDocument.Parse("<ms2><effects><effect " + attrs + "/></effects></ms2>"))[0];

    [TestCase("monochrome", 4, "saturation")]
    [TestCase("radialBlur", 5, "dist")]
    [TestCase("gaussianBlur", 0x13, "offset")]
    [TestCase("postShimmer", 0x14, "blending")]
    public void EachKindReadsItsOwnRangeAndTheSharedFade(string type, int kind, string name)
    {
        var p = Part($"type=\"{type}\" {name}Min=\"0.25\" {name}Max=\"0.5\" useFade=\"true\" loop=\"true\" fadeStartDuration=\"1\""
            + " holdDuration=\"2\" fadeEndDuration=\"3\" startDelay=\"0.4\" fadeEndInterpolator=\"exp\"");
        Assert.That(p.TypeId, Is.EqualTo(kind));
        Assert.That(p.ScreenPass, Is.Not.Null, "the part has its values");
        var s = p.ScreenPass;
        Assert.That((s.Kind, s.EffectiveMin, s.EffectiveMax), Is.EqualTo((kind, 0.25f, 0.5f)));
        Assert.That((s.UseFade, s.Loop, s.FadeStart, s.Hold, s.FadeEnd, s.StartDelay), Is.EqualTo((true, true, 1f, 2f, 3f, 0.4f)));
        Assert.That((s.FadeStartInterpolator, s.FadeEndInterpolator), Is.EqualTo((1, 3)));
        var d = Part($"type=\"{type}\"").ScreenPass;
        Assert.That((d.EffectiveMin, d.EffectiveMax, d.UseFade, d.Loop), Is.EqualTo((0f, 1f, false, false)), "absent values");
    }

    [Test]
    public void OnlyTheShimmerKeepsItsRangeInsideZeroToOne()
    {
        var m = Part("type=\"monochrome\" saturationMin=\"1.0\" saturationMax=\"-0.1\"").ScreenPass;
        Assert.That((m.EffectiveMin, m.EffectiveMax), Is.EqualTo((1f, -0.1f)), "a saturation below 0 is used as it is");
        var s = Part("type=\"postShimmer\" blendingMin=\"-1\" blendingMax=\"2\" moveX=\"-0.7\" moveY=\"0.2\" texture=\"a.tga\"").ScreenPass;
        Assert.That((s.EffectiveMin, s.EffectiveMax, s.MoveX, s.MoveY, s.Texture), Is.EqualTo((0f, 1f, -0.7f, 0.2f, "a.tga")));
        Assert.That(Part("type=\"postShimmer\"").ScreenPass.Texture, Is.EqualTo("shimmer.tga"));
    }

    [TestCase("monochrome")]
    [TestCase("radialBlur")]
    [TestCase("gaussianBlur")]
    [TestCase("postShimmer")]
    [TestCase("screenMasking")]
    public void AnotherPlayersEffectIsRefused(string type)
    {
        var p = Part($"type=\"{type}\" loop=\"true\"");
        for (int kind = 0; kind <= 6; kind++)
            Assert.That(EffectPostParam.Makes(p, EffectOwner.OfKind(kind), kept: true), Is.EqualTo(kind != 3), $"target kind {kind}");
        Assert.That(EffectPostParam.Makes(Part("type=\"nif\""), EffectOwner.OfKind(1), kept: true), Is.False, "not a post effect");
    }

    // CreateEffect (effectservice.cpp:347-352): an effect nobody keeps the id of would never be stopped
    [TestCase("monochrome")]
    [TestCase("radialBlur")]
    [TestCase("gaussianBlur")]
    [TestCase("postShimmer")]
    [TestCase("screenMasking")]
    public void ALoopIsMadeOnlyForAKeptEffect(string type)
    {
        var loop = Part($"type=\"{type}\" loop=\"true\"");
        var once = Part($"type=\"{type}\" loop=\"false\" duration=\"1\"");
        var own = EffectOwner.OfKind(1);
        Assert.That(EffectPostParam.Makes(loop, own, kept: true), Is.True, "a kept loop");
        Assert.That(EffectPostParam.Makes(loop, own, kept: false), Is.False, "a loop of a hit or a cast");
        Assert.That(EffectPostParam.Makes(once, own, kept: true), Is.True, "a kept effect with an end");
        Assert.That(EffectPostParam.Makes(once, own, kept: false), Is.True, "a hit's effect with an end");
    }

    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void EveryPartOfTheDataIsRead(string env)
    {
        using var packs = new PackSet(DataSets.DirOf(env));
        var table = new EffectTable(packs);
        int[] kinds = { EffectSkipTable.TypeMonochrome, EffectSkipTable.TypeRadialBlur, EffectSkipTable.TypeGaussianBlur, EffectSkipTable.TypePostShimmer };
        var seen = new int[kinds.Length];
        var bad = new List<string>();
        foreach (var entry in packs.List("Xml"))
        {
            if (!entry.StartsWith("effect/", StringComparison.OrdinalIgnoreCase) || !entry.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)) continue;
            var file = entry["effect/".Length..];
            if (table.Get(file) is not { } parts) continue;
            foreach (var p in parts)
            {
                int k = Array.IndexOf(kinds, p.TypeId);
                if (k < 0) continue;
                seen[k]++;
                if (p.ScreenPass == null) { bad.Add($"{file}: no values"); continue; }
                if (p.TypeId == EffectSkipTable.TypePostShimmer && !packs.Exists("Resource/Image", "screenmask/" + p.ScreenPass.Texture.ToLowerInvariant()))
                    bad.Add($"{file}: no texture {p.ScreenPass.Texture}");
                if (!p.ScreenPass.Loop && !p.ScreenPass.UseFade && p.ScreenPass.Duration <= 0) bad.Add($"{file}: never ends by itself");
            }
        }
        TestContext.Progress.WriteLine($"{env}: monochrome {seen[0]}, radialBlur {seen[1]}, gaussianBlur {seen[2]}, postShimmer {seen[3]}");
        Assert.That(bad, Is.Empty);
        Assert.That(seen, Is.EqualTo(env == "MS2_DATA" ? new[] { 16, 5, 2, 11 } : new[] { 17, 5, 2, 5 }));
    }
}

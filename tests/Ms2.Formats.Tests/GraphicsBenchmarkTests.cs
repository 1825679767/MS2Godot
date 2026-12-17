using System;
using System.Collections.Generic;
using System.Xml.Linq;
using Ms2.Formats.Options;
using Ms2.Formats.Pack;
using Ms2.Formats.Text;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// Tests for GraphicsBenchmark (CGameOption::GetBenchmarkLevel @0x1412438f0, gameoption.cpp:1943-2035;
/// SetQuality @0x14125e1f0, gameoptionstruct.cpp:2059-2076) and ScreenModes.Startup fresh-install application
/// (MS2RenderService::OnInit, ms2renderservice.cpp:708-711).
/// </summary>
[DataFixture]
public class GraphicsBenchmarkTests
{
    static readonly XDocument BenchXml = XDocument.Parse("""
        <ms2>
          <vga name="geforce gt 730" value="50" />
          <vga name="geforce gtx 1060" value="180" />
          <vga name="geforce rtx 3080" value="500" />
        </ms2>
        """);

    static readonly XDocument BenchOptXml = XDocument.Parse("""
        <ms2>
          <option level="0" value="60" bandWidth="50" />
          <option level="1" value="150" bandWidth="100" />
          <option level="2" value="300" bandWidth="200" />
          <option level="3" value="600" bandWidth="400" />
        </ms2>
        """);

    [Test]
    public void EvaluateMatchesClientHardwareTierRules()
    {
        // Low VRAM (<= 2048 MB) forces tier 0
        Assert.That(GraphicsBenchmark.Evaluate(1024, "NVIDIA GeForce RTX 3080", BenchXml, BenchOptXml), Is.EqualTo(0));
        Assert.That(GraphicsBenchmark.Evaluate(2048, "NVIDIA GeForce RTX 3080", BenchXml, BenchOptXml), Is.EqualTo(0));

        // NVIDIA prefix stripped and matched case-insensitively
        Assert.That(GraphicsBenchmark.Evaluate(4096, "NVIDIA GeForce GT 730", BenchXml, BenchOptXml), Is.EqualTo(0));
        Assert.That(GraphicsBenchmark.Evaluate(6144, "NVIDIA GeForce GTX 1060", BenchXml, BenchOptXml), Is.EqualTo(2));
        Assert.That(GraphicsBenchmark.Evaluate(10240, "NVIDIA GeForce RTX 3080", BenchXml, BenchOptXml), Is.EqualTo(3));

        // Unknown GPU defaults to tier 1 (gameoption.cpp:2033)
        Assert.That(GraphicsBenchmark.Evaluate(8192, "Unknown Future GPU 9000", BenchXml, BenchOptXml), Is.EqualTo(1));

        // Vendor 2 uses bandWidth table (gameoption.cpp:1952-1979)
        Assert.That(GraphicsBenchmark.Evaluate(8192, "Vendor2", BenchXml, BenchOptXml, isVendor2: true, bandwidth: 40), Is.EqualTo(0));
        Assert.That(GraphicsBenchmark.Evaluate(8192, "Vendor2", BenchXml, BenchOptXml, isVendor2: true, bandwidth: 150), Is.EqualTo(2));
        Assert.That(GraphicsBenchmark.Evaluate(8192, "Vendor2", BenchXml, BenchOptXml, isVendor2: true, bandwidth: 900), Is.EqualTo(3));
    }

    [Test]
    public void StartupAppliesBenchmarkQualityOnlyWhenFresh()
    {
        var modes = new ScreenModes(new[] { new DisplayMode(1920, 1080, 32), new DisplayMode(1024, 768, 32) });
        var g = new GameOption.Graphic();

        // Fresh install applies benchmark tier (Quality, ShadowLevel, EffectStep clamped 1..3)
        modes.Startup(g, fresh: true, 1920, 1080, out bool save, benchmarkQuality: 0);
        Assert.That(save, Is.True);
        Assert.That((g.Quality, g.ShadowLevel, g.EffectStep), Is.EqualTo((0, 0, 1)));

        modes.Startup(g, fresh: true, 1920, 1080, out save, benchmarkQuality: 3);
        Assert.That((g.Quality, g.ShadowLevel, g.EffectStep), Is.EqualTo((3, 3, 3)));

        // Non-fresh install preserves user's saved quality
        g.Quality = 2; g.ShadowLevel = 1; g.EffectStep = 2;
        modes.Startup(g, fresh: false, 1920, 1080, out save, benchmarkQuality: 0);
        Assert.That(save, Is.False);
        Assert.That((g.Quality, g.ShadowLevel, g.EffectStep), Is.EqualTo((2, 1, 2)));
    }

    [Test, GameData]
    public void RealDataBenchmarkTablesEvaluateWithoutError()
    {
        using var packs = new PackSet(DataSets.Dir());
        if (!packs.Exists("Xml", "table/benchmark.xml") || !packs.Exists("Xml", "table/benchmarkoption.xml"))
            Assert.Fail("Expected table/benchmark.xml and table/benchmarkoption.xml in game data");
        var benchXml = PackXml.Parse(packs.Read("Xml", "table/benchmark.xml"));
        var benchOptXml = PackXml.Parse(packs.Read("Xml", "table/benchmarkoption.xml"));
        int tier = GraphicsBenchmark.Evaluate(0, "NVIDIA GeForce GTX 1060", benchXml, benchOptXml);
        Assert.That(tier, Is.InRange(0, 5));
    }
}

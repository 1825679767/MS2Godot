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

        // Software / CPU adapters force tier 0
        Assert.That(GraphicsBenchmark.Evaluate(0, "llvmpipe (LLVM 17.0.6, 256 bits)", BenchXml, BenchOptXml, deviceKind: GpuDeviceKind.Cpu), Is.EqualTo(0));
        Assert.That(GraphicsBenchmark.Evaluate(0, "Microsoft Basic Display Driver", BenchXml, BenchOptXml), Is.EqualTo(0));
        Assert.That(GraphicsBenchmark.Evaluate(0, "AnyCpuDevice", BenchXml, BenchOptXml, deviceKind: GpuDeviceKind.Cpu), Is.EqualTo(0));

        // NVIDIA prefix stripped and matched case-insensitively (including VRAM suffix normalization)
        Assert.That(GraphicsBenchmark.Evaluate(4096, "NVIDIA GeForce GT 730", BenchXml, BenchOptXml), Is.EqualTo(0));
        Assert.That(GraphicsBenchmark.Evaluate(6144, "NVIDIA GeForce GTX 1060", BenchXml, BenchOptXml), Is.EqualTo(2));
        Assert.That(GraphicsBenchmark.Evaluate(6144, "NVIDIA GeForce GTX 1060 6GB", BenchXml, BenchOptXml), Is.EqualTo(2));
        Assert.That(GraphicsBenchmark.Evaluate(10240, "NVIDIA GeForce RTX 3080", BenchXml, BenchOptXml), Is.EqualTo(3));

        // Named post-2016 high-tier discrete GPUs get top tier; unknown discrete and integrated keep client fallback tier 1 (gameoption.cpp:2033)
        Assert.That(GraphicsBenchmark.Evaluate(0, "NVIDIA GeForce RTX 4090", BenchXml, BenchOptXml, deviceKind: GpuDeviceKind.Discrete), Is.EqualTo(3));
        Assert.That(GraphicsBenchmark.Evaluate(0, "AMD Radeon RX 7900 XTX", BenchXml, BenchOptXml, deviceKind: GpuDeviceKind.Discrete), Is.EqualTo(3));
        Assert.That(GraphicsBenchmark.Evaluate(0, "Unknown Discrete GPU", BenchXml, BenchOptXml, deviceKind: GpuDeviceKind.Discrete), Is.EqualTo(1));
        Assert.That(GraphicsBenchmark.Evaluate(8192, "Unknown Integrated GPU", BenchXml, BenchOptXml, deviceKind: GpuDeviceKind.Integrated), Is.EqualTo(1));
        Assert.That(GraphicsBenchmark.Evaluate(8192, "Unknown Adapter", BenchXml, BenchOptXml), Is.EqualTo(1));

        // Vendor 2 uses bandWidth table (gameoption.cpp:1952-1979)
        Assert.That(GraphicsBenchmark.Evaluate(8192, "Vendor2", BenchXml, BenchOptXml, isVendor2: true, bandwidth: 40), Is.EqualTo(0));
        Assert.That(GraphicsBenchmark.Evaluate(8192, "Vendor2", BenchXml, BenchOptXml, isVendor2: true, bandwidth: 150), Is.EqualTo(2));
        Assert.That(GraphicsBenchmark.Evaluate(8192, "Vendor2", BenchXml, BenchOptXml, isVendor2: true, bandwidth: 900), Is.EqualTo(3));
    }

    [Test]
    public void StartupAppliesBenchmarkQualityOnlyWhenFreshAndNeverOverridesAfterSave()
    {
        var modes = new ScreenModes(new[] { new DisplayMode(1920, 1080, 32), new DisplayMode(1024, 768, 32) });
        var g = new GameOption.Graphic();

        // Fresh install applies benchmark tier (Quality, ShadowLevel, EffectStep clamped 1..3)
        modes.Startup(g, fresh: true, 1920, 1080, out bool save, benchmarkQuality: 0);
        Assert.That(save, Is.True);
        Assert.That((g.Quality, g.ShadowLevel, g.EffectStep), Is.EqualTo((0, 0, 1)));

        modes.Startup(g, fresh: true, 1920, 1080, out save, benchmarkQuality: 3);
        Assert.That((g.Quality, g.ShadowLevel, g.EffectStep), Is.EqualTo((3, 3, 3)));

        // After user saves GameOption.xml (fresh becomes false), a second Startup call never overrides saved quality
        var doc = new XDocument(new XElement("ms2"));
        var opt = new GameOption(0);
        opt.GraphicOption.Quality = 2;
        opt.GraphicOption.ShadowLevel = 1;
        opt.GraphicOption.EffectStep = 2;
        opt.Save(doc);
        Assert.That(GameOption.IsCurrent(doc), Is.True);

        var reloaded = new GameOption(0);
        reloaded.Load(doc, _ => false);
        modes.Startup(reloaded.GraphicOption, fresh: false, 1920, 1080, out save, benchmarkQuality: 0);
        Assert.That(save, Is.False);
        Assert.That((reloaded.GraphicOption.Quality, reloaded.GraphicOption.ShadowLevel, reloaded.GraphicOption.EffectStep), Is.EqualTo((2, 1, 2)));
    }

    [Test, GameData]
    public void RealDataBenchmarkTablesEvaluateModernLegacyAndSoftwareAdapters()
    {
        using var packs = new PackSet(DataSets.Dir());
        if (!packs.Exists("Xml", "table/benchmark.xml") || !packs.Exists("Xml", "table/benchmarkoption.xml"))
            Assert.Fail("Expected table/benchmark.xml and table/benchmarkoption.xml in game data");
        var benchXml = PackXml.Parse(packs.Read("Xml", "table/benchmark.xml"));
        var benchOptXml = PackXml.Parse(packs.Read("Xml", "table/benchmarkoption.xml"));

        // Named modern high-tier discrete GPUs + real vendor trademark/spacing strings + GTX 1060 6GB / 1070 Ti / 1080 Ti get top tier (3)
        foreach (var modern in new[]
        {
            "NVIDIA GeForce RTX 2060", "NVIDIA GeForce RTX 3060", "NVIDIA GeForce RTX 3080", "NVIDIA GeForce RTX 4090",
            "NVIDIA  GeForce(R)  RTX 3060", "NVIDIA GeForce(R) GTX 1060 6GB",
            "NVIDIA GeForce GTX 1650", "NVIDIA GeForce GTX 1060 6GB",
            "NVIDIA GeForce GTX 1070 Ti", "NVIDIA GeForce GTX 1080 Ti",
            "AMD Radeon RX 580", "AMD Radeon RX 5600 XT", "AMD Radeon RX 6800 XT", "AMD Radeon RX 7900 XTX",
            "Intel Arc A750", "Intel(R) Arc(TM) A750 Graphics", "Intel(R) Arc(tm) B580 Graphics",
        })
        {
            Assert.That(GraphicsBenchmark.Evaluate(0, modern, benchXml, benchOptXml, deviceKind: GpuDeviceKind.Discrete),
                Is.EqualTo(3), modern);
        }
        Assert.That(GraphicsBenchmark.Evaluate(0, "NVIDIA GeForce GTX 1060 6GB", benchXml, benchOptXml), Is.EqualTo(3));

        // Legacy listed GPUs keep their table tiers (including GTX 1050 = tier 2, no false positive from 1070 Ti / 1080 Ti)
        Assert.That(GraphicsBenchmark.Evaluate(0, "NVIDIA GeForce GTX 1050", benchXml, benchOptXml, deviceKind: GpuDeviceKind.Discrete), Is.EqualTo(2));
        Assert.That(GraphicsBenchmark.Evaluate(0, "NVIDIA GeForce(R) GTX 1050", benchXml, benchOptXml, deviceKind: GpuDeviceKind.Discrete), Is.EqualTo(2));

        // Unlisted old/low-end discrete GPUs must NOT jump to tier 3; they keep client fallback tier 1
        foreach (var lowEnd in new[]
        {
            "NVIDIA GeForce GT 610", "NVIDIA GeForce GT 710", "NVIDIA GeForce GT 730", "NVIDIA GeForce GT 1030",
            "NVIDIA GeForce 210", "NVIDIA GeForce MX150", "NVIDIA GeForce MX250", "NVIDIA GeForce MX330",
            "AMD Radeon R5 230", "AMD Radeon R7 240", "AMD Radeon HD 5450", "AMD Radeon HD 6450",
            "AMD Radeon RX 550", "AMD Radeon RX 560",
            "NVIDIA Quadro K420", "NVIDIA Quadro NVS 310",
            "Unknown Discrete GPU",
        })
        {
            Assert.That(GraphicsBenchmark.Evaluate(0, lowEnd, benchXml, benchOptXml, deviceKind: GpuDeviceKind.Discrete),
                Is.EqualTo(1), lowEnd);
        }

        // Legacy listed GPUs keep their table tiers
        Assert.That(GraphicsBenchmark.Evaluate(0, "NVIDIA GeForce GTX 1080", benchXml, benchOptXml, deviceKind: GpuDeviceKind.Discrete), Is.EqualTo(3));
        Assert.That(GraphicsBenchmark.Evaluate(0, "NVIDIA GeForce GTX 950", benchXml, benchOptXml, deviceKind: GpuDeviceKind.Discrete), Is.EqualTo(2));
        Assert.That(GraphicsBenchmark.Evaluate(0, "NVIDIA GeForce GTX 960M", benchXml, benchOptXml, deviceKind: GpuDeviceKind.Discrete), Is.EqualTo(1));
        Assert.That(GraphicsBenchmark.Evaluate(0, "NVIDIA GeForce GT 720", benchXml, benchOptXml, deviceKind: GpuDeviceKind.Discrete), Is.EqualTo(0));
        Assert.That(GraphicsBenchmark.Evaluate(0, "Intel HD P530", benchXml, benchOptXml, deviceKind: GpuDeviceKind.Integrated), Is.EqualTo(0));

        // Software / CPU adapters get tier 0; unknown integrated keeps tier 1 fallback
        Assert.That(GraphicsBenchmark.Evaluate(0, "llvmpipe", benchXml, benchOptXml, deviceKind: GpuDeviceKind.Cpu), Is.EqualTo(0));
        Assert.That(GraphicsBenchmark.Evaluate(0, "Microsoft Basic Display Driver", benchXml, benchOptXml), Is.EqualTo(0));
        Assert.That(GraphicsBenchmark.Evaluate(0, "Intel UHD Graphics 999", benchXml, benchOptXml, deviceKind: GpuDeviceKind.Integrated), Is.EqualTo(1));
        Assert.That(GraphicsBenchmark.Evaluate(0, "Intel UHD 630", benchXml, benchOptXml, deviceKind: GpuDeviceKind.Integrated), Is.EqualTo(1));
        Assert.That(GraphicsBenchmark.Evaluate(0, "AMD Radeon 780M", benchXml, benchOptXml, deviceKind: GpuDeviceKind.Integrated), Is.EqualTo(1));

        // AMD bandwidth path preserved (benchmarkOption.xml: 76/128/264/50000)
        Assert.That(GraphicsBenchmark.Evaluate(0, "AMD Radeon", benchXml, benchOptXml, isVendor2: true, bandwidth: 64), Is.EqualTo(0));
        Assert.That(GraphicsBenchmark.Evaluate(0, "AMD Radeon", benchXml, benchOptXml, isVendor2: true, bandwidth: 100), Is.EqualTo(1));
        Assert.That(GraphicsBenchmark.Evaluate(0, "AMD Radeon", benchXml, benchOptXml, isVendor2: true, bandwidth: 200), Is.EqualTo(2));
        Assert.That(GraphicsBenchmark.Evaluate(0, "AMD Radeon", benchXml, benchOptXml, isVendor2: true, bandwidth: 512), Is.EqualTo(3));
    }
}

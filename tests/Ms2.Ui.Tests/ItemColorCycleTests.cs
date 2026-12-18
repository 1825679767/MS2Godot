using System;
using System.Collections.Generic;
using System.Xml.Linq;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// Multi-slot dye colour cycle (CItemExtraData m_colors / AdvanceCycle, itemextradata.cpp:165-174, 299-309, 418-431;
/// ItemModelHead::Load colorDelay, itemdatastruct.cpp:939-940, 1058-1064).
/// </summary>
[DataFixture]
public class ItemColorCycleTests
{
    static readonly XElement SamplePaletteXml = XElement.Parse(@"
        <ms2>
            <colorPalette id=""10"">
                <color ch0=""0xff112233"" ch1=""0xff010203"" ch2=""0xff445566"" colorSN=""100"" />
                <color ch0=""0xff778899"" ch1=""0xff040506"" ch2=""0xffaabbcc"" colorSN=""101"" />
                <color ch0=""0xffddeeff"" ch1=""0xff070809"" ch2=""0xff123456"" colorSN=""102"" />
            </colorPalette>
        </ms2>");

    static Rgba Argb(uint v) => new((byte)v, (byte)(v >> 8), (byte)(v >> 16), (byte)(v >> 24));

    [Test]
    public void SingleColorItemStaysPut()
    {
        var single = new ItemColorCycle(
            new[] { new ItemColorCycle.Slot(Argb(0xff112233), Argb(0xff010203), Argb(0xff445566), 100) },
            initialTickMs: 1000);
        Assert.That(single.IsMulti, Is.False);
        Assert.That(single.Index, Is.EqualTo(0));
        for (ulong t = 1000; t <= 10_000; t += 50)
        {
            Assert.That(single.Advance(t), Is.False);
            Assert.That(single.Index, Is.EqualTo(0));
        }

        var head = ItemModelTable.HeadOf(XElement.Parse(@"<customize color=""1"" colorPalette=""10"" defaultColorIndex=""0"" colorDelay=""200"" />"), Array.Empty<int>());
        Assert.That(head.MultiColor, Is.False);
        Assert.That(ItemColorCycle.Build(head, ColorPaletteTable.Parse(SamplePaletteXml), default, 1000), Is.Null);
    }

    [Test]
    public void MultiSlotCycleAdvancesOnScheduleAndWraps()
    {
        var slots = new[]
        {
            new ItemColorCycle.Slot(Argb(0xff112233), Argb(0xff010203), Argb(0xff445566), 500),
            new ItemColorCycle.Slot(Argb(0xff778899), Argb(0xff040506), Argb(0xffaabbcc), 1000),
            new ItemColorCycle.Slot(Argb(0xffddeeff), Argb(0xff070809), Argb(0xff123456), 250),
        };
        var cycle = new ItemColorCycle(slots, initialTickMs: 1000);
        Assert.That((cycle.IsMulti, cycle.Count, cycle.Index), Is.EqualTo((true, 3, 0)));

        // Strict '<' check (m_nNextTick < GetTickCountMs2(), itemextradata.cpp:422)
        Assert.That(cycle.Advance(1000), Is.False);
        Assert.That(cycle.Index, Is.EqualTo(0));

        // First tick past initialTickMs schedules delay[0] (500) before advancing index 0 -> 1
        Assert.That(cycle.Advance(1001), Is.True);
        Assert.That((cycle.Index, cycle.NextTickMs), Is.EqualTo((1, 1501ul)));
        Assert.That(cycle.Current.Primary, Is.EqualTo(slots[1].Primary));

        // Inside period of slot 0 (delay 500): stays at index 1
        Assert.That(cycle.Advance(1250), Is.False);
        Assert.That(cycle.Advance(1501), Is.False);
        Assert.That(cycle.Index, Is.EqualTo(1));

        // Past 1501: schedules delay[1] (1000) before advancing index 1 -> 2
        Assert.That(cycle.Advance(1502), Is.True);
        Assert.That((cycle.Index, cycle.NextTickMs), Is.EqualTo((2, 2502ul)));
        Assert.That(cycle.Current.Primary, Is.EqualTo(slots[2].Primary));

        // Inside period of slot 1 (delay 1000): stays at index 2
        Assert.That(cycle.Advance(2502), Is.False);
        Assert.That(cycle.Index, Is.EqualTo(2));

        // Past 2502: schedules delay[2] (250) and wraps index 2 -> 0
        Assert.That(cycle.Advance(2503), Is.True);
        Assert.That((cycle.Index, cycle.NextTickMs), Is.EqualTo((0, 2753ul)));
        Assert.That(cycle.Current.Primary, Is.EqualTo(slots[0].Primary));

        // Past 2753: cycles back to index 1 again
        Assert.That(cycle.Advance(2753), Is.False);
        Assert.That(cycle.Advance(2754), Is.True);
        Assert.That(cycle.Index, Is.EqualTo(1));
    }

    [Test]
    public void WireSlot0OverridesOnlySlot0AndPreservesDelaysAndOtherSlots()
    {
        var head = ItemModelTable.HeadOf(
            XElement.Parse(@"<customize color=""0"" colorPalette=""10"" defaultColorIndex=""0,1,2"" colorDelay=""300,600"" />"),
            Array.Empty<int>());
        Assert.That((head.MultiColor, head.ColorDelay(0), head.ColorDelay(1), head.ColorDelay(2)), Is.EqualTo((true, 300, 600, 0)));

        var wire = new EquipColor(Argb(0x00ff00aa), Argb(0x00102030), Argb(0x00334455), -1, 0);
        Assert.That(wire.IsDyed, Is.True);

        var cycle = ItemColorCycle.Build(head, ColorPaletteTable.Parse(SamplePaletteXml), wire, initialTickMs: 100);
        Assert.That(cycle, Is.Not.Null);
        Assert.That(cycle.Count, Is.EqualTo(3));
        Assert.That(cycle.SlotAt(0), Is.EqualTo(new ItemColorCycle.Slot(wire.Primary, wire.Secondary, wire.Tertiary, 300)));
        Assert.That(cycle.SlotAt(1), Is.EqualTo(new ItemColorCycle.Slot(Argb(0xff778899), Argb(0xff040506), Argb(0xffaabbcc), 600)));
        Assert.That(cycle.SlotAt(2), Is.EqualTo(new ItemColorCycle.Slot(Argb(0xffddeeff), Argb(0xff070809), Argb(0xff123456), 0)));

        // Cycle through all 3 slots and back to wire slot 0
        Assert.That(cycle.Advance(101), Is.True);
        Assert.That(cycle.Current.Primary, Is.EqualTo(Argb(0xff778899)));
        Assert.That(cycle.Advance(402), Is.True);
        Assert.That(cycle.Current.Primary, Is.EqualTo(Argb(0xffddeeff)));
        Assert.That(cycle.Advance(1003), Is.True);
        Assert.That(cycle.Current.Primary, Is.EqualTo(wire.Primary));
    }

    [Test]
    public void AdvanceAllocatesZeroBytesPerFrame()
    {
        var palettes = ColorPaletteTable.Parse(SamplePaletteXml);
        var head = ItemModelTable.HeadOf(
            XElement.Parse(@"<customize color=""0"" colorPalette=""10"" defaultColorIndex=""0,1,2"" colorDelay=""100,100,100"" />"),
            Array.Empty<int>());
        var cycles = new ItemColorCycle[16];
        for (int i = 0; i < cycles.Length; i++)
            cycles[i] = ItemColorCycle.Build(head, palettes, default, initialTickMs: 0);

        // Warm-up JIT
        for (ulong t = 1; t <= 200; t++)
            for (int i = 0; i < cycles.Length; i++)
                cycles[i].Advance(t);

        int transitions = 0;
        ulong tick = 201;                                      // the clock runs on across the windows (Alloc.Least)
        long alloc = Alloc.Least(() =>
        {
            transitions = 0;
            for (ulong end = tick + 10_000; tick < end; tick++)
                for (int i = 0; i < cycles.Length; i++)
                    if (cycles[i].Advance(tick)) transitions++;
        });

        Assert.That(transitions, Is.GreaterThan(1000));
        Assert.That(alloc, Is.EqualTo(0), $"ItemColorCycle.Advance allocated {alloc} B over 10,000 ticks x 16 items");
    }

    [Test]
    [GameData("kms")]
    public void RealDataMultiColorModelsBuildAndCycle()
    {
        DataSets.IgnoreWhenKmsSlotHoldsGms2Data("the KMS multi-colour item models (none in GMS2 data)");
        var packs = TestData.Packs(DataSets.Dir());
        var palettes = new ColorPaletteTable(packs);
        var items = new ItemDataTable(packs);
        var models = new ItemModelTable(packs);
        int found = 0, cycled = 0;
        var sample = new List<string>();
        foreach (var entry in packs.List("Xml"))
        {
            if (!entry.StartsWith("itemmodel/", StringComparison.OrdinalIgnoreCase)) continue;
            if (!entry.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)) continue;
            var doc = Ms2.Formats.Text.PackXml.Parse(packs.Read("Xml", entry));
            if (doc?.Root == null) continue;
            foreach (var elem in doc.Descendants("ItemModel"))
            {
                var cust = elem.Element("customize");
                if (cust == null) continue;
                var h = ItemModelTable.HeadOf(cust, Array.Empty<int>());
                if (!h.MultiColor) continue;
                found++;
                int modelId = ItemData.Atoi((string)elem.Attribute("id") ?? "0");
                var d = items.Get(modelId);
                var viaTable = models.Get(modelId);
                if (h.Palette == 0) continue;
                var c = ItemColorCycle.Build(h, palettes, default, initialTickMs: 1000, nextRandom: _ => 0);
                if (c == null) continue;
                cycled++;
                if (sample.Count < 8)
                    sample.Add($"{entry}:{modelId}(preset={d?.ItemPreset ?? -1},tableN={viaTable?.DefaultColors.Count ?? -1},pal={h.Palette},n={c.Count},d0={h.ColorDelay(0)},d1={h.ColorDelay(1)})");
                ulong t = 1001;
                for (int step = 0; step < c.Count; step++)
                {
                    Assert.That(c.Advance(t), Is.True);
                    t = c.NextTickMs + 1;
                }
                Assert.That(c.Index, Is.EqualTo(0));
            }
        }
        TestContext.Out.WriteLine($"KMS multi-color models: found={found}, cycled={cycled}, samples=[{string.Join(", ", sample)}]");
        Assert.That(found, Is.GreaterThan(0));
        Assert.That(cycled, Is.EqualTo(found));
    }

    [Test]
    [GameData("gms2")]
    public void Gms2ColorPaletteBuildsAndCyclesMultiSlotHead()
    {
        // Companion to RealDataMultiColorModelsBuildAndCycle: GMS2 itempreset/ data has no multi-slot items,
        // so verify ItemColorCycle.Build against GMS2's real ColorPaletteTable (including na/colorpalette_achieve.xml).
        var packs = TestData.Packs(DataSets.Dir());
        var palettes = new ColorPaletteTable(packs);
        var head = ItemModelTable.HeadOf(
            XElement.Parse(@"<customize color=""0"" colorPalette=""10"" defaultColorIndex=""0,1,2"" colorDelay=""500,500,500"" />"),
            Array.Empty<int>());
        var cycle = ItemColorCycle.Build(head, palettes, default, initialTickMs: 1000, nextRandom: _ => 0);
        Assert.That(cycle, Is.Not.Null);
        Assert.That((cycle.IsMulti, cycle.Count), Is.EqualTo((true, 3)));
        ulong t = 1001;
        for (int step = 0; step < cycle.Count; step++)
        {
            Assert.That(cycle.Advance(t), Is.True);
            t = cycle.NextTickMs + 1;
        }
        Assert.That(cycle.Index, Is.EqualTo(0));
    }
}

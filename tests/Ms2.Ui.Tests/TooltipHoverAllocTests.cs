using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Ui.Items;
using Ms2.UiGen;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The bytes one hover over a bag cell allocates in the tooltip movie (CommonTooltip run by its translated code, as the
/// game runs it): the last tooltip destroyed, the next gear compare pair created, one frame ticked. The item data is
/// built outside the count (needs MS2_DATA).
/// </summary>
[NonParallelizable]
[DataFixture]
public class TooltipHoverAllocTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();

    [Test]
    [GameData]
    public void AGearCompareHoverAllocatesUnderItsBudget()
    {
        var d = DataSets.Dir();
        packs ??= TestData.Packs(d);
        var src = TestData.Movies(packs);
        var tables = GameTables.Shared(packs, "en");
        var model = new UiModel(tables);
        var rect = new Dictionary<string, object> { ["x"] = 400.0, ["y"] = 200.0, ["width"] = 40.0, ["height"] = 40.0 };

        // the gear the measured scene hovers: two items of each equipment slot, compared with the next one
        var items = new List<Item>();
        foreach (int b in new[] { 11200001, 11300001, 11400001, 11500001, 11600001, 11700001, 11800001, 11900001, 12000001, 12100001, 13000001, 13100001 })
            for (int k = 0, n = 0; k < 40 && n < 2; k++)
                if (tables.Items.Get(b + k) != null && Item.Create(tables.Items, b + k, 4) is { } it) { items.Add(it); n++; }
        Assume.That(items.Count, Is.GreaterThanOrEqualTo(8), "gear items in this data set");
        var data = new List<object>();
        for (int i = 0; i < items.Count; i++)
        {
            var tip = new ItemTooltip(model, 0x80) { Localize = k => k };
            data.Add(tip.FillCompare(items[(i + 1) % items.Count], items[i]) ? tip.Data : null);
        }

        // the code blocks the movie runs (its own and its libraries'), translated as the game's setup step does
        var tc0 = new TooltipController();
        var (rt0, _) = src.Open(tc0.Movie, r => r.Budget = 20_000_000);
        var blocks = rt0.Abcs.Select(c => c.Abc).Where(a => GeneratedCode.Find(a.Hash) == null).ToList();
        var build = UiGenerator.LoadInMemory(blocks);
        try
        {
            Assert.That(build.Ok, Is.True, string.Join("; ", build.Errors));
            var tc = new TooltipController();
            var (rt, p) = src.Open(tc.Movie, r => r.Budget = 20_000_000);
            p.StageW = 1280; p.StageH = 720;
            var h = new UiHost(p, tc, new UiModel(tables));
            Assert.That(h.Load(), Is.True, string.Join("; ", rt.Errors));
            for (int i = 0; i < 5; i++) p.Tick();

            int shown = -1, next = 100;
            void Hover(int i)
            {
                if (shown >= 0) tc.Call("destroyTooltip", new object[] { shown });
                shown = ++next;
                tc.Call("createTooltip", new object[] { shown, data[i], rect });
                p.Tick();
            }
            for (int r = 0; r < 2; r++) for (int i = 0; i < data.Count; i++) Hover(i);
            Assert.That(tc.Open, Has.Count.EqualTo(1), "a hover shows one tooltip");
            long calls0 = Interp.CompiledCalls;
            Hover(0);
            Assert.That(Interp.CompiledCalls - calls0, Is.GreaterThan(1000), "the hover ran the translated code");

            long least = long.MaxValue;
            for (int w = 0; w < 3; w++)
            {
                long a0 = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < data.Count; i++) Hover(i);
                least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - a0);
            }
            if (shown >= 0) tc.Call("destroyTooltip", new object[] { shown });
            Assert.That(rt.Errors, Is.Empty, string.Join("; ", rt.Errors));
            double perHover = least / (double)data.Count;
            TestContext.Progress.WriteLine($"tooltip hover alloc: {perHover / 1024:F1} KB/hover over {data.Count} gear compare pairs");
            Assert.That(perHover, Is.LessThan(Budget), "bytes per hover");
        }
        finally { foreach (var a in blocks) GeneratedCode.Remove(a.Hash); }
    }

    /// <summary>Bytes per hover the tooltip movie may allocate: 792 KB before the fixes for GitHub issue #12, about 610 KB
    /// after. Then, measured on one base (two data sets): 597.8 / 602.5 KB, 571.2 / 576.1 KB once each clip kept its placed
    /// children in an array by placement index instead of a dictionary of its own, 568.7 / 573.7 KB once a clip dropped
    /// its two label-cache fields, and 562.0 / 566.9 KB once the clips of a symbol really shared its FrameLabels (keyed by
    /// the symbol's label list). What is left is mostly the objects the movie builds (some 650 per hover).</summary>
    const double Budget = 580 * 1024;
}

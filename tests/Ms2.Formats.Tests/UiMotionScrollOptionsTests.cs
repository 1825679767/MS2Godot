using System.Collections.Generic;
using System.Linq;
using Ms2.Formats.Options;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>Experimental option definitions for UI window drag snap, animation speed, and scroll speed.</summary>
public class UiMotionScrollOptionsTests
{
    sealed class StubStore : IExperimentalStore
    {
        public readonly Dictionary<string, bool> Bools = new();
        public readonly Dictionary<string, int> Choices = new();
        public readonly List<(string Key, bool Value)> SavedBools = new();
        public readonly List<(string Key, int Value)> SavedChoices = new();

        public bool Get(string key) => Bools.TryGetValue(key, out var v) ? v : ExperimentalOptionPage.DefaultOf(key);
        public string Lock(string key) => null;
        public void Save(IReadOnlyList<KeyValuePair<string, bool>> values)
        {
            foreach (var kv in values) { Bools[kv.Key] = kv.Value; SavedBools.Add((kv.Key, kv.Value)); }
        }
        public int GetChoice(string key) => Choices.TryGetValue(key, out var v) ? v : 0;
        public void SaveChoices(IReadOnlyList<KeyValuePair<string, int>> values)
        {
            foreach (var kv in values) { Choices[kv.Key] = kv.Value; SavedChoices.Add((kv.Key, kv.Value)); }
        }
    }

    [Test]
    public void WindowsPageHasWindowEdgeSnapDefaultOff()
    {
        var iface = ExperimentalOptionPage.Sections.FirstOrDefault(s => s.Header == "Windows");
        Assert.That(iface.Options, Is.Not.Null.And.Not.Empty);
        var opt = iface.Options.FirstOrDefault(o => o.Key == "window_edge_snap");
        Assert.That(opt.Key, Is.EqualTo("window_edge_snap"));
        Assert.That(opt.Default, Is.False, "window edge snapping defaults to off (retail)");
        Assert.That(opt.Note.Length, Is.LessThanOrEqualTo(60));
        Assert.That(ExperimentalOptionPage.TabOf("window_edge_snap"), Is.EqualTo(OwnOptionTab.Windows));

        var store = new StubStore();
        var expPage = new OwnOptionSlice(OwnOptionTab.Lighting, store);
        var ifaceSlice = new OwnOptionSlice(OwnOptionTab.Windows, store);
        Assert.That(expPage.Has("window_edge_snap"), Is.False, "window_edge_snap belongs on the Interface tab, not Experimental");
        Assert.That(ifaceSlice.Has("window_edge_snap"), Is.True);
        Assert.That(ifaceSlice.Value("window_edge_snap"), Is.False);
    }

    [Test]
    public void WindowMotionOptionsRoundTripAndPageHasClassicDefault()
    {
        Assert.That(WindowMotionOptions.Parse("classic", out bool k0), Is.EqualTo(WindowAnimationMode.Classic));
        Assert.That(k0, Is.True);
        Assert.That(WindowMotionOptions.Parse("snappy", out bool k1), Is.EqualTo(WindowAnimationMode.Snappy));
        Assert.That(k1, Is.True);
        Assert.That(WindowMotionOptions.Parse("instant", out bool k2), Is.EqualTo(WindowAnimationMode.Instant));
        Assert.That(k2, Is.True);
        Assert.That(WindowMotionOptions.Parse("bogus", out bool kBad), Is.EqualTo(WindowAnimationMode.Classic));
        Assert.That(kBad, Is.False);

        for (int i = 0; i < WindowMotionOptions.Labels.Length; i++)
        {
            var m = WindowMotionOptions.FromIndex(i);
            Assert.That((int)m, Is.EqualTo(i));
            Assert.That(WindowMotionOptions.Parse(WindowMotionOptions.Name(m), out bool ok), Is.EqualTo(m));
            Assert.That(ok, Is.True);
        }

        var choice = ExperimentalOptionPage.Choices.FirstOrDefault(c => c.Key == WindowMotionOptions.Key);
        Assert.That(choice.Key, Is.EqualTo(WindowMotionOptions.Key));
        Assert.That(choice.DefaultValue, Is.EqualTo(0));
        Assert.That(choice.Note.Length, Is.LessThanOrEqualTo(60));
        Assert.That(ExperimentalOptionPage.TabOf(WindowMotionOptions.Key), Is.EqualTo(OwnOptionTab.Windows));
        var store = new StubStore();
        var expPage = new OwnOptionSlice(OwnOptionTab.Lighting, store);
        var ifaceSlice = new OwnOptionSlice(OwnOptionTab.Windows, store);
        Assert.That(expPage.Has(WindowMotionOptions.Key), Is.False, "window_animation belongs on the Interface tab, not Experimental");
        Assert.That(ifaceSlice.HasChoice(WindowMotionOptions.Key), Is.True);
        Assert.That(ifaceSlice.ChoiceValue(WindowMotionOptions.Key), Is.EqualTo(0));
    }

    [Test]
    public void ReduceUiMotionForcesInstantAndDefaultsOffOnAccessibility()
    {
        foreach (var m in new[] { WindowAnimationMode.Classic, WindowAnimationMode.Snappy, WindowAnimationMode.Instant })
        {
            Assert.That(WindowMotionOptions.Effective(m, false), Is.EqualTo(m), $"off keeps {m}");
            Assert.That(WindowMotionOptions.Effective(m, true), Is.EqualTo(WindowAnimationMode.Instant), $"on forces Instant over {m}");
        }
        Assert.That(ExperimentalOptionPage.DefaultOf(WindowMotionOptions.ReduceMotionKey), Is.False, "Reduce UI motion defaults to off");
        Assert.That(ExperimentalOptionPage.TabOf(WindowMotionOptions.ReduceMotionKey), Is.EqualTo(OwnOptionTab.Accessibility));
        var store = new StubStore();
        var expPage = new OwnOptionSlice(OwnOptionTab.Lighting, store);
        var slice = new OwnOptionSlice(OwnOptionTab.Accessibility, store);
        Assert.That(expPage.Has(WindowMotionOptions.ReduceMotionKey), Is.False, "reduce_ui_motion belongs on Accessibility, not Experimental");
        Assert.That(slice.Has(WindowMotionOptions.ReduceMotionKey), Is.True);
        Assert.That(slice.Value(WindowMotionOptions.ReduceMotionKey), Is.False);
        Assert.That(slice.Has("msgbox_close_fade"), Is.False, "msgbox_close_fade stays its own row, not under Motion");
    }

    [Test]
    public void UiScrollOptionsRoundTripAndPageHasClassicDefault()
    {
        Assert.That(UiScrollOptions.Parse("1", out bool k1), Is.EqualTo(1));
        Assert.That(k1, Is.True);
        Assert.That(UiScrollOptions.Parse("classic", out bool kc), Is.EqualTo(1));
        Assert.That(kc, Is.True);
        Assert.That(UiScrollOptions.Parse("2", out bool k2), Is.EqualTo(2));
        Assert.That(k2, Is.True);
        Assert.That(UiScrollOptions.Parse("3", out bool k3), Is.EqualTo(3));
        Assert.That(k3, Is.True);
        Assert.That(UiScrollOptions.Parse("5", out bool k5), Is.EqualTo(5));
        Assert.That(k5, Is.True);
        Assert.That(UiScrollOptions.Parse("99", out bool kBad), Is.EqualTo(1));
        Assert.That(kBad, Is.False);

        for (int i = 0; i < UiScrollOptions.Steps.Length; i++)
        {
            int step = UiScrollOptions.FromIndex(i);
            Assert.That(UiScrollOptions.ToIndex(step), Is.EqualTo(i));
            Assert.That(UiScrollOptions.Parse(UiScrollOptions.ConfigText(step), out bool ok), Is.EqualTo(step));
            Assert.That(ok, Is.True);
        }

        var choice = ExperimentalOptionPage.Choices.FirstOrDefault(c => c.Key == UiScrollOptions.Key);
        Assert.That(choice.Key, Is.EqualTo(UiScrollOptions.Key));
        Assert.That(choice.DefaultValue, Is.EqualTo(0));
        Assert.That(choice.Note.Length, Is.LessThanOrEqualTo(60));
        Assert.That(ExperimentalOptionPage.TabOf(UiScrollOptions.Key), Is.EqualTo(OwnOptionTab.Windows));
        var store = new StubStore();
        var expPage = new OwnOptionSlice(OwnOptionTab.Lighting, store);
        var ifaceSlice = new OwnOptionSlice(OwnOptionTab.Windows, store);
        Assert.That(expPage.Has(UiScrollOptions.Key), Is.False, "ui_scroll_speed belongs on the Interface tab, not Experimental");
        Assert.That(ifaceSlice.HasChoice(UiScrollOptions.Key), Is.True);
        Assert.That(ifaceSlice.ChoiceValue(UiScrollOptions.Key), Is.EqualTo(0));
    }
}

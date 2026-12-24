using System.Collections.Generic;
using Ms2.Formats.Options;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>The handheld preset (<see cref="HandheldPreset"/>): it holds the keys it names and no other, each with a text its
/// setting reads, and the options show its values at once and the player's own again when it goes off.</summary>
public class HandheldPresetTests
{
    [Test]
    public void EveryNamedKeyHasATextAndNoOtherKeyHasOne()
    {
        foreach (var key in HandheldPreset.Keys) Assert.That(HandheldPreset.TextOf(key, 1080), Is.Not.Null.And.Not.Empty, key);
        foreach (var key in new[] { "anisotropic", "day_night", "hdr_output", "ui_scale", "idle_frame_cap", HandheldPreset.Key })
        {
            Assert.That(HandheldPreset.TextOf(key, 1080), Is.Null, key);
            Assert.That(HandheldPreset.Holds(key), Is.False, key);
        }
    }

    [Test]
    public void TheTextsAreOnesTheSettingsRead()
    {
        Assert.That(FrameLimiter.ParseForeground(HandheldPreset.TextOf("frame_limit", 800), out bool known), Is.EqualTo(30));
        Assert.That(known, Is.True);
        Assert.That(RenderFilterOptions.ScreenAaConfigName(0), Is.EqualTo(HandheldPreset.TextOf("screen_aa", 800)));
        Assert.That(FrameLimiter.BgPresets, Does.Contain(HandheldPreset.BgFrameLimit));
    }

    [TestCase(800, 0.667f)]
    [TestCase(1200, 0.667f)]
    [TestCase(1600, 0.5f)]
    public void TheImageIsDrawnSmaller(int shortSide, float scale)
    {
        Assert.That(FsrScaling.Parse(HandheldPreset.TextOf("fsr", shortSide), out bool known), Is.EqualTo(scale).Within(0.01f));
        Assert.That(known, Is.True);
    }

    [TestCase("fsr", "ultra", "ultra")]
    [TestCase("fsr", "off", "quality")]
    [TestCase("fsr", "nonsense", "quality")]
    [TestCase("frame_limit", "20", "20")]
    [TestCase("frame_limit", "off", "30")]
    [TestCase("frame_limit", "144", "30")]
    [TestCase("bg_frame_limit", "10", "10")]
    [TestCase("bg_frame_limit", "60", "15")]
    public void AnOwnValueThatSavesMoreStays(string key, string own, string text) =>
        Assert.That(HandheldPreset.TextOf(key, 1080, own), Is.EqualTo(text));

    [Test]
    public void TheRowsShowThePresetAndThenThePlayersOwn()
    {
        var store = new Store { Ints = { ["frame_limit"] = 144 } };
        var slice = new OwnOptionSlice(OwnOptionTab.Performance, store);
        slice.FillControls(new FrameLimiterTests.MiniTab());
        SetHandheld(slice, true);
        slice.Save();
        Assert.That(slice.TakeReload(), Is.True, "the preset changed other rows");
        Assert.That(slice.TakeReload(), Is.False, "once");

        var tab = Refill(slice);
        Assert.That(tab.SelectedIndex["m_frameLimit"], Is.EqualTo(FrameLimiter.PresetIndexOf(30)));
        Assert.That(tab.Enabled["m_frameLimit"], Is.False);
        Assert.That(store.Ints["frame_limit"], Is.EqualTo(144), "the player's own stays stored");

        SetHandheld(slice, false);
        slice.Save();
        tab = Refill(slice);
        Assert.That(tab.SelectedIndex["m_frameLimit"], Is.EqualTo(FrameLimiter.PresetIndexOf(144)));
        Assert.That(tab.Enabled["m_frameLimit"], Is.True);
    }

    [Test]
    public void AResetOfTheTabTurnsThePresetAndTheIdleCapOff()
    {
        var store = new Store { Bools = { [HandheldPreset.Key] = true }, Ints = { ["idle_frame_cap"] = 10 } };
        var slice = new OwnOptionSlice(OwnOptionTab.Performance, store);
        Refill(slice);
        Assert.That(slice.ResetRow("m_idleFrameCap"), Is.True);
        slice.Save();
        Assert.That(store.Ints["idle_frame_cap"], Is.EqualTo(5), "the row alone goes back to the preset's");
        slice.ResetToDefaults();
        slice.Save();
        Assert.That(store.Bools[HandheldPreset.Key], Is.False);
        Assert.That(store.Ints["idle_frame_cap"], Is.EqualTo(0));
    }

    static void SetHandheld(OwnOptionSlice slice, bool on)
    {
        var tab = Refill(slice);
        tab.Selected["m_handheldPreset"] = on;
        slice.ReadControls(tab);
    }

    static FrameLimiterTests.MiniTab Refill(OwnOptionSlice slice)
    {
        slice.ResetLoaded();
        var tab = new FrameLimiterTests.MiniTab();
        slice.FillControls(tab);
        return tab;
    }

    /// <summary>A store that answers as the game's does: the preset's value and lock while it is on.</summary>
    sealed class Store : IExperimentalStore
    {
        public readonly Dictionary<string, bool> Bools = new();
        public readonly Dictionary<string, int> Ints = new();
        bool Held(string key) => Bools.GetValueOrDefault(HandheldPreset.Key) && HandheldPreset.Holds(key);
        public bool Get(string key) => Held(key) ? HandheldPreset.TextOf(key, 1080) == "true" : Bools.GetValueOrDefault(key);
        public int GetInt(string key) => key == "frame_limit" && Held(key) ? HandheldPreset.FrameLimit
            : Ints.TryGetValue(key, out int v) ? v : ExperimentalOptionPage.DefaultInt(key);
        public string Lock(string key) => Held(key) ? HandheldPreset.LockNote : null;
        public void Save(IReadOnlyList<KeyValuePair<string, bool>> values) { foreach (var (k, v) in values) Bools[k] = v; }
        public void SaveInts(IReadOnlyList<KeyValuePair<string, int>> values) { foreach (var (k, v) in values) Ints[k] = v; }
    }
}

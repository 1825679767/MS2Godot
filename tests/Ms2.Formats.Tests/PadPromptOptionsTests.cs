using System.Collections.Generic;
using System.Linq;
using Ms2.Formats.Options;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>The game pad prompt style option (GitHub issue #241): Auto (what the client does) or one of the two button sets in the data.</summary>
public class PadPromptOptionsTests
{
    sealed class StubStore : IExperimentalStore
    {
        public readonly Dictionary<string, int> Choices = new();
        public bool Get(string key) => ExperimentalOptionPage.DefaultOf(key);
        public string Lock(string key) => null;
        public void Save(IReadOnlyList<KeyValuePair<string, bool>> values) { }
        public int GetChoice(string key) => Choices.TryGetValue(key, out var v) ? v : 0;
        public void SaveChoices(IReadOnlyList<KeyValuePair<string, int>> values)
        {
            foreach (var kv in values) Choices[kv.Key] = kv.Value;
        }
    }

    [TestCase("original", PadPromptStyle.Original, true)]
    [TestCase("auto", PadPromptStyle.Auto, true)]
    [TestCase("", PadPromptStyle.Original, true)]
    [TestCase(null, PadPromptStyle.Original, true)]
    [TestCase("xbox", PadPromptStyle.Xbox, true)]
    [TestCase(" Xbox ", PadPromptStyle.Xbox, true)]
    [TestCase("playstation", PadPromptStyle.PlayStation, true)]
    [TestCase("PS", PadPromptStyle.PlayStation, true)]
    [TestCase("dualshock", PadPromptStyle.PlayStation, true)]
    [TestCase("3", PadPromptStyle.PlayStation, true)]
    [TestCase("nintendo", PadPromptStyle.NintendoSwitch, true)]
    [TestCase("switch", PadPromptStyle.NintendoSwitch, true)]
    [TestCase("switch2", PadPromptStyle.NintendoSwitch2, true)]
    [TestCase("steamdeck", PadPromptStyle.SteamDeck, true)]
    [TestCase("steamcontroller", PadPromptStyle.SteamController, true)]
    [TestCase("generic", PadPromptStyle.Generic, true)]
    [TestCase("wii", PadPromptStyle.Original, false)]
    public void ParseReadsTheSavedValue(string raw, PadPromptStyle want, bool known)
    {
        Assert.That(PadPromptOptions.Parse(raw, out bool k), Is.EqualTo(want));
        Assert.That(k, Is.EqualTo(known));
    }

    [Test]
    public void EveryStyleRoundTripsThroughItsSavedName()
    {
        Assert.That(PadPromptOptions.Labels.Length, Is.EqualTo(9), "Original, Auto and the seven Kenney styles");
        for (int i = 0; i < PadPromptOptions.Labels.Length; i++)
        {
            var s = PadPromptOptions.FromIndex(i);
            Assert.That(PadPromptOptions.ToIndex(s), Is.EqualTo(i));
            Assert.That(PadPromptOptions.Parse(PadPromptOptions.Name(s), out bool ok), Is.EqualTo(s));
            Assert.That(ok, Is.True);
        }
        Assert.That(PadPromptOptions.FromIndex(99), Is.EqualTo(PadPromptStyle.Original));
    }

    [Test]
    public void GamepadSectionHasThePromptStyleDefaultOriginal()
    {
        var choice = ExperimentalOptionPage.Choices.FirstOrDefault(c => c.Key == PadPromptOptions.Key);
        Assert.That(choice.Key, Is.EqualTo(PadPromptOptions.Key));
        Assert.That(choice.DefaultValue, Is.EqualTo((int)PadPromptStyle.Original), "default = what the client does");
        Assert.That(choice.Note.Length, Is.LessThanOrEqualTo(60));
        Assert.That(ExperimentalOptionPage.TabOf(PadPromptOptions.Key), Is.EqualTo(OwnOptionTab.GamePad));
        var section = ExperimentalOptionPage.ChoiceSections.First(s => s.Options.Any(c => c.Key == PadPromptOptions.Key));
        Assert.That(section.Header, Is.EqualTo("Gamepad"), "beside the other pad option (the stick dead zone)");
        Assert.That(ExperimentalOptionPage.Sections.Any(s => s.Header == "Gamepad" && s.Options.Any(o => o.Key == MovementOptions.OriginalStickDeadzoneKey)), Is.True);

        var store = new StubStore();
        var expPage = new OwnOptionSlice(OwnOptionTab.Lighting, store);
        var slice = new OwnOptionSlice(OwnOptionTab.GamePad, store);
        Assert.That(new OwnOptionSlice(OwnOptionTab.Interface, store).HasChoice(PadPromptOptions.Key), Is.False, "left the Interface tab");
        Assert.That(new OwnOptionSlice(OwnOptionTab.Camera, store).HasChoice(PadPromptOptions.Key), Is.False, "left the Camera tab");
        Assert.That(expPage.Has(PadPromptOptions.Key), Is.False, "belongs on the Gamepad page, not Lighting");

        Assert.That(slice.HasChoice(PadPromptOptions.Key), Is.True);
        Assert.That(slice.ChoiceValue(PadPromptOptions.Key), Is.EqualTo(0));
        store.Choices[PadPromptOptions.Key] = 5;
        Assert.That(new OwnOptionSlice(OwnOptionTab.GamePad, store).ChoiceValue(PadPromptOptions.Key), Is.EqualTo(5));
    }
}

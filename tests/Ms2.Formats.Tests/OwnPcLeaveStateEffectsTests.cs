using System.Text.RegularExpressions;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>~State (state.cpp:574-577, pcbase.cpp:855-866): wherever the own PC leaves the field and its kept state effects stop, the
/// StatePlayInstrument effects stop in the same place, not only when the node leaves the tree later.</summary>
[TestFixture]
public class OwnPcLeaveStateEffectsTests
{
    [Test]
    public void EveryOwnPcStateEffectsStopAlsoDropsTheInstrumentEffects()
    {
        string root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "game", "project.godot"))) root = Directory.GetParent(root)!.FullName;
        string text = File.ReadAllText(Path.Combine(root, "game", "net", "LiveSession.cs")).Replace("\r\n", "\n");
        var stops = Regex.Matches(text, @"player\.StateEffects\.StopAll\(\);[^\n]*\n\s*(player\.PlayInstrumentFx\.Drop\(\);)?");
        Assert.That(stops.Count, Is.GreaterThanOrEqualTo(2), "the own PC leave sites");
        foreach (Match m in stops)
            Assert.That(m.Groups[1].Success, Is.True, $"LiveSession.cs offset {m.Index}: StateEffects.StopAll() without PlayInstrumentFx.Drop() after it");
    }
}

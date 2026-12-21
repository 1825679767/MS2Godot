using Ms2.Formats.Options;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// The output device option (<see cref="AudioOutputOptions"/>): the list puts the system default first as "System default" and
/// every other device once, and a saved device that is gone plays on the system default.
/// </summary>
public class AudioOutputOptionsTests
{
    [Test]
    public void TheListHasTheSystemDefaultFirstAndEachDeviceOnce()
    {
        var rows = AudioOutputOptions.Choices(new[] { "Default", "Speakers", "Headphones", "Speakers" });
        Assert.That(rows, Is.EqualTo(new[] { ("Default", "System default"), ("Speakers", "Speakers"), ("Headphones", "Headphones") }));
        Assert.That(AudioOutputOptions.Choices(new[] { "USB" })[0], Is.EqualTo(("Default", "System default")), "first even when the engine lists none");
        Assert.That(AudioOutputOptions.Choices(null), Has.Length.EqualTo(1));
    }

    [Test]
    public void ASavedDeviceThatIsGonePlaysOnTheSystemDefault()
    {
        var devices = new[] { "Default", "Speakers", "Headphones" };
        Assert.That(AudioOutputOptions.Resolve("Headphones", devices, out bool g1), Is.EqualTo("Headphones")); Assert.That(g1, Is.False);
        Assert.That(AudioOutputOptions.Resolve("USB headset", devices, out bool g2), Is.EqualTo("Default")); Assert.That(g2, Is.True);
        Assert.That(AudioOutputOptions.Resolve("", devices, out bool g3), Is.EqualTo("Default")); Assert.That(g3, Is.False, "nothing saved is the default");
        Assert.That(AudioOutputOptions.Resolve("default", devices, out bool g4), Is.EqualTo("Default")); Assert.That(g4, Is.False);
        Assert.That(AudioOutputOptions.Resolve("headphones", devices, out bool g5), Is.EqualTo("Default"), "device names match exactly");
        Assert.That(g5, Is.True);
    }

    [Test]
    public void AMissingSavedDeviceStaysAsANotConnectedRow()
    {
        var devices = new[] { "Default", "Speakers" };
        var rows = AudioOutputOptions.Choices(devices, "USB headset");
        Assert.That(rows, Is.EqualTo(new[] { ("Default", "System default"), ("Speakers", "Speakers"), ("USB headset", "USB headset (not connected)") }));
        Assert.That(AudioOutputOptions.Choices(devices, "Speakers"), Is.EqualTo(AudioOutputOptions.Choices(devices)), "a listed device is a plain row");
        Assert.That(AudioOutputOptions.Choices(devices, ""), Is.EqualTo(AudioOutputOptions.Choices(devices)), "the system default needs no row");
        Assert.That(AudioOutputOptions.Choices(devices, "default"), Is.EqualTo(AudioOutputOptions.Choices(devices)));
        Assert.That(AudioOutputOptions.Choices(null, "USB headset"), Has.Length.EqualTo(2));
    }

    [Test]
    public void TheDeviceIsLookedAtAgainOnFocusAndFollowsItsComingAndGoing()
    {
        var with = new[] { "Default", "Speakers", "USB headset" };
        var without = new[] { "Default", "Speakers" };
        // playing on the headset, which is unplugged: back to the system default, shown as missing
        Assert.That(AudioOutputOptions.Plan("USB headset", without, "USB headset"), Is.EqualTo(("Default", true, true)));
        // still unplugged at the next focus: nothing to change, still missing
        Assert.That(AudioOutputOptions.Plan("USB headset", without, "Default"), Is.EqualTo(("Default", false, true)));
        // plugged in again: played on again
        Assert.That(AudioOutputOptions.Plan("USB headset", with, "Default"), Is.EqualTo(("USB headset", true, false)));
        // and left alone while it plays there
        Assert.That(AudioOutputOptions.Plan("USB headset", with, "USB headset"), Is.EqualTo(("USB headset", false, false)));
        // the system default saved: never a change while the engine is on it, whatever the list holds
        Assert.That(AudioOutputOptions.Plan("", with, "Default"), Is.EqualTo(("Default", false, false)));
        Assert.That(AudioOutputOptions.Plan("Default", without, ""), Is.EqualTo(("Default", false, false)), "an empty engine name is the default");
    }
}

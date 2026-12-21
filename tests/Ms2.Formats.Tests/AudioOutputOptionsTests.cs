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
}

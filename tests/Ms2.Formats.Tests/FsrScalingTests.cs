using System.Linq;
using Ms2.Formats.Options;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// The FSR 1 resolution scaling setting (<see cref="FsrScaling"/>): each [render] fsr value gives the scale AMD names for
/// it, an unknown value is reported as unknown (the caller prints one line) and gives off, the sharpness is held to the
/// engine's 0..2, and the internal size is the window size times the scale (at least 1 pixel).
/// </summary>
public class FsrScalingTests
{
    [TestCase("off", 1f)]
    [TestCase("Off", 1f)]
    [TestCase("none", 1f)]
    [TestCase("quality", 1f / 1.5f)]
    [TestCase("QUALITY", 1f / 1.5f)]
    [TestCase("balanced", 1f / 1.7f)]
    [TestCase("performance", 0.5f)]
    [TestCase("ultra", 1f / 3f)]
    [TestCase(" quality ", 1f / 1.5f)]
    [TestCase("0.75", 0.75f)]
    [TestCase("0.4", 0.4f)]
    public void ValueGivesItsScale(string value, float scale)
    {
        Assert.That(FsrScaling.Parse(value, out var known), Is.EqualTo(scale).Within(1e-6f));
        Assert.That(known, Is.True);
    }

    [TestCase(null)]
    [TestCase("")]
    public void NoValueIsOffAndKnown(string value)
    {
        Assert.That(FsrScaling.Parse(value, out var known), Is.EqualTo(1f));
        Assert.That(known, Is.True);
    }

    [TestCase("bogus")]
    [TestCase("true")]
    [TestCase("1.5")]      // above 1 is not a reduction
    [TestCase("0.1")]      // below the setting's 0.25
    [TestCase("-1")]
    [TestCase("nan")]
    public void UnknownValueIsOffAndNotKnown(string value)
    {
        Assert.That(FsrScaling.Parse(value, out var known), Is.EqualTo(1f));
        Assert.That(known, Is.False);
    }

    [TestCase("0.99995")]   // within the engine's 1e-4 of 1: it runs at exactly 1, so it is off
    public void NearOneIsOffAndKnown(string value)
    {
        Assert.That(FsrScaling.Parse(value, out var known), Is.EqualTo(1f));
        Assert.That(known, Is.True);
        Assert.That(FsrScaling.IsOn(0.99995f), Is.False);
        Assert.That(FsrScaling.IsOn(0.9998f), Is.True);
    }

    [Test]
    public void OneIsOff()
    {
        Assert.That(FsrScaling.Parse("1", out var known), Is.EqualTo(1f));
        Assert.That(known, Is.True);
        Assert.That(FsrScaling.IsOn(1f), Is.False);
        Assert.That(FsrScaling.IsOn(FsrScaling.Quality), Is.True);
    }

    [Test]
    public void NamesRoundTrip()
    {
        foreach (var n in new[] { "off", "quality", "balanced", "performance", "ultra" })
            Assert.That(FsrScaling.Name(FsrScaling.Parse(n, out _)), Is.EqualTo(n));
        Assert.That(FsrScaling.Name(0.75f), Is.EqualTo("0.75"));
    }

    [TestCase(null, 0.2f, true)]
    [TestCase("", 0.2f, true)]
    [TestCase("0", 0f, true)]
    [TestCase("0.5", 0.5f, true)]
    [TestCase("2", 2f, true)]
    [TestCase("3", 0.2f, false)]
    [TestCase("-0.1", 0.2f, false)]
    [TestCase("sharp", 0.2f, false)]
    public void Sharpness(string value, float expect, bool known)
    {
        Assert.That(FsrScaling.ParseSharpness(value, out var k), Is.EqualTo(expect).Within(1e-6f));
        Assert.That(k, Is.EqualTo(known));
    }

    [Test]
    public void InternalSizeIsWindowTimesScale()
    {
        Assert.That(FsrScaling.InternalSize(1920, 1080, 1f), Is.EqualTo((1920, 1080)));
        Assert.That(FsrScaling.InternalSize(1920, 1080, 0.5f), Is.EqualTo((960, 540)));
        Assert.That(FsrScaling.InternalSize(1920, 1080, 1f / 1.5f), Is.EqualTo((1280, 720)));
        Assert.That(FsrScaling.InternalSize(2, 2, 0.25f), Is.EqualTo((1, 1)));
        Assert.That(FsrScaling.InternalSize(1, 1, 0.25f), Is.EqualTo((1, 1)));
    }

    [TestCase("off", 0)]
    [TestCase("quality", 1)]
    [TestCase("balanced", 2)]
    [TestCase("performance", 3)]
    [TestCase("ultra", 4)]
    public void EachNamedLevelIsOneOfTheFiveDropdownRowsAndItsValueRoundTrips(string value, int row)
    {
        float scale = FsrScaling.Parse(value, out _);
        Assert.That(FsrScaling.IsNamed(scale), Is.True);
        var rows = FsrScaling.ChoiceRows(scale);
        Assert.That(rows.Length, Is.EqualTo(5), "a named level adds no extra entry");
        Assert.That(rows[row].Value, Is.EqualTo(value));
        Assert.That(FsrScaling.Name(scale), Is.EqualTo(rows[row].Value), "the value now in force is the selected row's value");
        Assert.That(FsrScaling.Parse(rows[row].Value, out var known), Is.EqualTo(scale));
        Assert.That(known, Is.True);
        Assert.That(rows.Select(r => r.Label), Is.EqualTo(new[] { "Off", "Quality", "Balanced", "Performance", "Ultra performance" }));
    }

    [TestCase("0.6", "Custom (60%)")]
    [TestCase("0.75", "Custom (75%)")]
    [TestCase("0.25", "Custom (25%)")]
    [TestCase("0.8", "Custom (80%)")]
    [TestCase("0.6667", "Custom (67%)")]
    [TestCase("0.996", "Custom (99%)")]
    [TestCase("0.9985", "Custom (99%)")]
    public void ACustomScaleGetsASixthSelectedEntryThatKeepsItsOwnNumber(string value, string label)
    {
        float scale = FsrScaling.Parse(value, out var known);
        Assert.That(known, Is.True);
        Assert.That(FsrScaling.IsNamed(scale), Is.False);
        var rows = FsrScaling.ChoiceRows(scale);
        Assert.That(rows.Length, Is.EqualTo(6));
        Assert.That(rows[5].Label, Is.EqualTo(label));
        Assert.That(rows[5].Value, Is.EqualTo(FsrScaling.Name(scale)));
        Assert.That(FsrScaling.Parse(rows[5].Value, out _), Is.EqualTo(scale), "picking the custom entry again gives the same scale");
        Assert.That(rows.Take(5).Select(r => r.Value), Is.EqualTo(FsrScaling.LevelValues), "the five named levels stay in order");
    }

    [Test]
    public void OutOfRangeAndNearOneValuesStayOffWithNoCustomEntry()
    {
        foreach (var v in new[] { "0.1", "0.24", "1.5", "2", "-1", "abc" })
        {
            float scale = FsrScaling.Parse(v, out var known);
            Assert.That(known, Is.False, v);
            Assert.That(scale, Is.EqualTo(FsrScaling.Off), v);
            Assert.That(FsrScaling.ChoiceRows(scale).Length, Is.EqualTo(5), v);
        }
        Assert.That(FsrScaling.IsNamed(FsrScaling.Parse("0.99999", out _)), Is.True, "a scale within 1e-4 of 1 is Off");
        Assert.That(FsrScaling.Parse("1", out _), Is.EqualTo(FsrScaling.Off));
    }
}

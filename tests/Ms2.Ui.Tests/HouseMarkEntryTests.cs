using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The sale sign marks are added for every field the HUD runs: the login's first field and each field moved into
/// (FUN_1410cf160 runs from the entity change handler for every loaded entity, cubemapinformationservice_3.cpp:2366-2375).
/// </summary>
public class HouseMarkEntryTests
{
    [Test]
    public void TheFirstFieldGetsItsMarksOnceItHasLoaded()
    {
        var e = new HouseMarkEntry();
        Assert.That(e.Take(false), Is.False, "not before the field has loaded");
        Assert.That(e.Take(true), Is.True, "the login's first field");
        Assert.That(e.Take(true), Is.False, "once per field");
    }

    [Test]
    public void EachMovedIntoFieldGetsItsMarksOnce()
    {
        var e = new HouseMarkEntry();
        e.Take(true);
        e.FieldMoved();
        Assert.That(e.Take(false), Is.False, "the new field is still loading");
        Assert.That(e.Take(true), Is.True, "the new field");
        Assert.That(e.Take(true), Is.False, "once per field");
        e.FieldMoved();
        Assert.That(e.Take(true), Is.True, "the next field");
    }
}

using Ms2.Formats.Pack;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// The sounds the item drops and picks play (<see cref="ItemDropTable.SoundIds"/>), the short list the field's sound reader
/// decodes ahead: every style's drop and pick sound, each once.
/// </summary>
[DataFixture]
public class ItemDropSoundTests
{
    [Test, GameData]
    public void TheSoundIdsAreEveryStylesDropAndPickOnce()
    {
        using var packs = new PackSet(DataSets.Dir());
        var table = new ItemDropTable(packs);
        var ids = table.SoundIds();
        Assert.That(ids, Is.Not.Empty, "both KMS dropStyle and GMS2 table/itemsound.xml supply drop and pick sound ids");
        Assert.That(ids, Is.Unique);
        Assert.That(ids, Has.Count.LessThanOrEqualTo(64), "a short list");
        foreach (var s in table.Styles)
        {
            if (!string.IsNullOrEmpty(s.DropSoundId)) Assert.That(ids, Does.Contain(s.DropSoundId), $"style {s.TypeId} drop");
            if (!string.IsNullOrEmpty(s.GetSoundId)) Assert.That(ids, Does.Contain(s.GetSoundId), $"style {s.TypeId} pick");
        }
        var meso = table.Look(90000001, 1, 1, false)?.Style;
        Assert.That(meso, Is.Not.Null);
        Assert.That((meso.DropSoundId, meso.GetSoundId), Is.EqualTo(("09100002", "09200002")));
        var pet = table.Style(ItemDropTable.PetStyle);
        Assert.That(pet, Is.Not.Null);
        Assert.That((pet.Scale, pet.BounceHeight, pet.BouncePeriod), Is.EqualTo((1.5f, 0f, 0f)));
        TestContext.Out.WriteLine($"{ids.Count} sound ids: {string.Join(" ", ids)}");
    }
}

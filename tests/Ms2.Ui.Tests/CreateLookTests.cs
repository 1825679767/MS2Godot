using Ms2.Net.Packets;
using Ms2Godot.Look;
using Ms2Godot.Ui.Create;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// Character create's look (game/ui/create/CreateLook.cs, the Godot-free part, linked into this project): the preview items carry the
/// request's appearance floats (the pony's parts and the cap read them), and the skin colour picker takes its palette from the skin
/// owner, since GMS2 has no avatar colour item 10100001.
/// </summary>
[DataFixture]
public class CreateLookTests
{
    internal static CreateLook Made(int gender, out int job)
    {
        var packs = TestData.Packs(DataSets.Dir());
        var look = new CreateLook(packs, ColorPalettes.Of(packs), "en") { Rng = new Random(7) };
        look.Gender = gender;
        // the first job code that has a default outfit
        for (job = 1; job < 200; job++)
        {
            look.JobCode = job;
            if (look.SlotRows(EquipSlot.CL).Count > 0 || look.SlotRows(EquipSlot.PA).Count > 0) break;
        }
        Assert.That(job, Is.LessThan(200), "a job with default items");
        look.Create(gender, job, true);
        return look;
    }

    /// <summary>EquipColorInfo::EquipColorInfo (@0x140598b80): the request of an item without a palette (no makeup is one) names no
    /// palette row; index 0 would be a palette's first, which a server refuses for it.</summary>
    [Test, GameData]
    public void AnItemWithoutAPaletteIsSentWithoutAColour()
    {
        int plain = 0;
        foreach (int gender in new[] { 0, 1 })
        {
            var look = Made(gender, out _);
            foreach (int makeup in look.SlotRows(EquipSlot.FD).Select(r => r.Id).Distinct())
            {
                look.Items[EquipSlot.FD] = makeup;
                foreach (var e in CreateCharacter.DecodeItems(look.PacketItems()))
                    if (e.Color.PaletteId == 0) { plain++; Assert.That(e.Color, Is.EqualTo(new EquipColor(default, default, default, -1, 0)), $"{e.Slot} {e.Id}"); }
                    else Assert.That(e.Color.Index, Is.GreaterThanOrEqualTo(0), $"{e.Slot} {e.Id}");
            }
        }
        Assert.That(plain, Is.GreaterThan(0));
    }

    [Test, GameData]
    public void ThePreviewItemsCarryTheRequestsAppearanceFloats()
    {
        foreach (int gender in new[] { 0, 1 })
        {
            var look = Made(gender, out _);
            Assert.That(look.Items, Is.Not.Empty);
            // a hair and a face decal: their floats follow the customize values (hair 14, decal 4)
            foreach (var (slot, id) in look.Items.Where(kv => kv.Key is EquipSlot.HR or EquipSlot.FD))
            {
                var v = look.ValuesOf(id);
                if (slot == EquipSlot.HR) v.Scale[0] = 0.25f; else v.DecalScale = 0.75f;
            }
            var equips = look.Equips();
            Assert.That(equips.Select(e => e.Slot), Is.EquivalentTo(look.Items.Keys));
            foreach (var e in equips)
            {
                Assert.That(e.Appearance, Is.EqualTo(look.ValuesOf(e.Id).Appearance(e.Slot)), $"{e.Slot} {e.Id}");
                if (e.Slot == EquipSlot.HR) { Assert.That(e.Appearance, Has.Length.EqualTo(14)); Assert.That(e.Appearance[0], Is.EqualTo(0.25f)); }
                if (e.Slot == EquipSlot.FD) { Assert.That(e.Appearance, Has.Length.EqualTo(4)); Assert.That(e.Appearance[2], Is.EqualTo(0.75f)); }
            }
        }
    }

    [Test, GameData("gms2")]
    public void Gms2TheSkinPickerReadsTheGendersSkinBaseItemsPalette()
    {
        foreach (var (gender, baseItem) in new[] { (0, 1), (1, 2) })
        {
            var look = Made(gender, out _);
            Assert.That(look.SkinOwner, Is.EqualTo(baseItem), "GMS2 has no avatar colour item; defaultitems slot SK names the base item");
            Assert.That(look.PaletteOwner(CreateLook.SkinItem), Is.EqualTo(baseItem));
            Assert.That(look.PaletteOwner(11300001), Is.EqualTo(11300001), "any other item is its own palette owner");
            var (palette, _) = look.Palette(look.SkinOwner);
            Assert.That(palette, Is.GreaterThan(0), "the owner has a skin palette");
            Assert.That(look.PaletteRows(palette).Count, Is.EqualTo(20));
            Assert.That(look.PaletteRows(look.Palette(CreateLook.SkinItem).Palette), Is.Empty, "the skin item itself has none (the old picker read it)");
            Assert.That(look.Skin, Is.Not.Null);
        }
    }

    [Test, GameData("kms")]
    public void KmsTheSkinOwnerIsTheAvatarColourItem()
    {
        DataSets.IgnoreWhenKmsSlotHoldsGms2Data("GMS2 data has no avatar colour item 10100001, so no skin palette");
        var look = Made(0, out _);
        Assert.That(look.SkinOwner, Is.EqualTo(CreateLook.SkinItem));
        Assert.That(look.PaletteOwner(CreateLook.SkinItem), Is.EqualTo(CreateLook.SkinItem));
        Assert.That(look.Palette(CreateLook.SkinItem).Palette, Is.GreaterThan(0));
    }

    [Test, GameData]
    public void ApplyColorOnTheSkinItemSetsTheSkinRowWithinThePalette()
    {
        var look = Made(0, out _);
        int count = look.PaletteRows(look.Palette(look.SkinOwner).Palette).Count;
        Assert.That(count, Is.GreaterThan(3));
        Assert.That(look.ApplyColor(CreateLook.SkinItem, null, 3), Is.True);
        Assert.That(look.SkinRow, Is.EqualTo(3));
        Assert.That(look.ApplyColor(CreateLook.SkinItem, null, count), Is.False, "past the palette: nothing changes");
        Assert.That(look.ApplyColor(CreateLook.SkinItem, null, -1), Is.False);
        Assert.That(look.SkinRow, Is.EqualTo(3));
    }

    [Test, GameData]
    public void ApplyColorOnAWornItemSetsItsSlotsRow()
    {
        var look = Made(0, out _);
        var (slot, id) = look.Items.First(kv => look.Palette(kv.Value).Palette > 0);
        int count = look.PaletteRows(look.Palette(id).Palette).Count;
        int row = count - 1;
        Assert.That(look.ApplyColor(id, slot, row), Is.True);
        Assert.That(look.RowOf(slot), Is.EqualTo(row));
        Assert.That(look.ApplyColor(id, slot, count), Is.False);
        Assert.That(look.ApplyColor(id, null, 0), Is.False, "no slot, no row");
        Assert.That(look.RowOf(slot), Is.EqualTo(row));
    }
}

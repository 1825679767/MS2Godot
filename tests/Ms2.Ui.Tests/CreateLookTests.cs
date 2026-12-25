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

    /// <summary>CDecalExtraData::vfunc_4 (itemextradata.cpp:471): a new makeup has a value of its model's size list and a place of
    /// its decal list, also when the model has no &lt;customize&gt; (10400001 and 10400010, which were sent and drawn with size 0
    /// and refused by the server).</summary>
    [Test, GameData]
    public void EveryMakeupStartsWithASizeAndAPlaceOfItsModel()
    {
        int plain = 0;
        var seen = new HashSet<int>();
        foreach (int gender in new[] { 0, 1 })
        {
            var look = Made(gender, out _);
            for (int job = 0; job < 200; job++)
            {
                look.JobCode = job;
                foreach (int id in look.SlotRows(EquipSlot.FD).Select(r => r.Id))
                {
                    if (!seen.Add(id)) continue;
                    var model = look.DragModel(id);
                    float[] sent = look.ValuesOf(id).Appearance(EquipSlot.FD);
                    if (model.EditFlags == 0) plain++;
                    var sizes = model.RangeAt(0).Values is { Count: > 0 } v ? v : new[] { 1f };
                    Assert.That(sizes, Does.Contain(sent[2]), $"{id}: the size");
                    if (model.Positions.Count > 0)
                        Assert.That(model.Positions.Select(p => (p.Position.X, p.Position.Y, p.Rotation.Z)), Does.Contain((sent[0], sent[1], sent[3])), $"{id}: the place");
                    Assert.That(look.Customize(id).EditFlags, Is.EqualTo(model.EditFlags), $"{id}: what the player may change");
                }
            }
        }
        Assert.That(plain, Is.GreaterThan(0), "a makeup the player may not change");
    }

    /// <summary>A model without &lt;customize&gt;, of every kind: nothing the player may change (ItemModelHead::FUN_1405471d0), and
    /// its lists are still read, as CHairExtraData::vfunc_4 (itemextradata.cpp:588-621), CDecalExtraData::vfunc_4 (:471) and
    /// CCapExtraData::vfunc_4 (:735-762) read them. The dressing table's reader says the same.</summary>
    [TestCase("HR", ItemCustomize.Kind.Hair)]
    [TestCase("FD", ItemCustomize.Kind.Decal)]
    [TestCase("CP", ItemCustomize.Kind.Cap)]
    [TestCase("CL", ItemCustomize.Kind.None)]
    public void AModelWithoutACustomizeElementKeepsItsListsAndOffersNothing(string slot, ItemCustomize.Kind kind)
    {
        Assert.That(Ms2.Ui.Items.ItemCustomizeModel.Flags(null, Ms2.Ui.Items.ItemCustomizeModel.KindOf(slot)), Is.EqualTo((false, false, false)));
        var xml = System.Xml.Linq.XElement.Parse($"""
            <ItemModel><slots><slot name="{slot}">
              <scale min="0.5" max="1.5" value="0.75" />
              <asset name="a" pony="1"><custom icon="i0" position="1,2,3" rotation="4,5,6" /></asset>
              <asset name="b" pony="1"><custom icon="i1" position="1,2,3" rotation="4,5,6" /></asset>
              <decal><custom icon="d" position="1,2,3" rotation="4,5,6" /></decal>
            </slot></slots></ItemModel>
            """);
        var made = ItemCustomize.Read(xml, "m");
        var shop = Ms2.Ui.Items.ItemCustomizeModel.Read(xml);
        Assert.That(made.Type, Is.EqualTo(kind));
        Assert.That((made.EditFlags, made.Editable, shop.EditFlags), Is.EqualTo((0, false, 0)));
        Assert.That(made.RangeAt(0).Values, Is.EqualTo(new[] { 0.75f }));
        Assert.That(made.Positions, Has.Count.EqualTo(1));
        Assert.That(made.PonyCustoms, Has.Count.EqualTo(kind == ItemCustomize.Kind.Hair ? 2 : 0));
        Assert.That((shop.Ranges.Count, shop.Positions.Count, shop.PonyCustoms.Count), Is.EqualTo((made.Ranges.Count, made.Positions.Count, made.PonyCustoms.Count)));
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

using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using Ms2.Ui.Shop;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The merat preview's five avatars (InitAvatars @0x1412f7e40): OpenProduct's paths dress or make the avatar of their
/// index (0 the player, 1 the other gender's default body, 2 the cube, 4 the pet), ShowAvatarItem turns it to its preview angle
/// and EquipPreview's bB branch gives it its camera.</summary>
public partial class MeratMarketDialogTests
{
    static ModelHouseRun LoadAvatars(int gender = 0)
    {
        var r = LoadModelHouse();
        r.Model.Player.Gender = gender;
        r.Model.Player.JobGroup = 10;
        r.C.PlayerGender = () => gender;   // the host's wiring (the player's gender)
        return r;
    }

    static int FirstItem(ModelHouseRun r, Func<ItemData, bool> want, string what)
    {
        int id = EmotionCastTests.ItemIds(packs).FirstOrDefault(i => r.Model.Tables.Items.Get(i) is { } d && want(d));
        Assume.That(id, Is.Not.Zero, what + " in this data set");
        return id;
    }

    static bool Wears(ShopAvatarPreview pc, int itemId) => pc != null && pc.Items.Any(i => i.ItemId == itemId);

    static MeratProduct Bundle(params int[] items) => new() { Kind = 0, Key = new MeratKey(900, 0), Premium = Limit(items) };

    [Test, GameData]
    public void AnEquipThePlayerWearsDressesThePlayersAvatar()
    {
        var r = LoadAvatars();
        int id = Equip(r.Model.Tables, 0);
        r.C.Avatar.Face(10f);   // turned away first, so the preview angle is ShowAvatarItem's, not the start's
        r.C.PreviewProduct(PremiumProduct(id));
        Assert.That((r.C.PreviewIndex, r.C.ModelIndex), Is.EqualTo((0, 0)));
        Assert.That(Wears(r.C.AvatarPreview, id), Is.True);
        Assert.That(Wears(r.C.MyAvatarPreview, id), Is.False);
        var d = r.Model.Tables.Items.Get(id);
        int group = r.Model.Tables.ItemModels.Get(d.ItemPreset)?.FirstSlotType ?? 0;
        Assert.That(r.C.Avatar.Angle.Z, Is.EqualTo(RideeAvatar.PreviewAngle(d.Type, group)), "FUN_141b48480(type, first group type)");
        Assert.That(r.C.Camera, Is.EqualTo(MeratPreviewCamera.For(1, d, r.Model.Tables, null)));
        Assert.That((r.C.Camera.Farthest, r.C.Camera.Steps, r.C.Camera.StepsDone, r.C.Camera.Angle), Is.EqualTo((1000f, 5, 0, 270f)));
        Assert.That(r.Host.RT.Errors, Is.Empty);
    }

    [Test, GameData]
    public void AnEquipOfTheOtherGenderDressesTheOtherBodyNotThePlayer()
    {
        var r = LoadAvatars();
        int id = Equip(r.Model.Tables, 1);
        int shown = 0;
        r.C.AvatarShown += () => shown++;
        r.C.PreviewProduct(PremiumProduct(id));
        Assert.That((r.C.PreviewIndex, r.C.ModelIndex), Is.EqualTo((1, 1)), "PreviewEquipProduct: the weapon filter fails, index 1");
        Assert.That(Wears(r.C.AvatarPreview, id), Is.False, "the player's avatar is not dressed");
        Assert.That(Wears(r.C.MyAvatarPreview, id), Is.True, "m_spMyAvatarPC wears it");
        Assert.That(r.C.MyAvatarPreview.Gender(), Is.EqualTo(1), "the other gender's body");
        Assert.That(shown, Is.EqualTo(1), "one switch per selection");
        Assert.That(r.C.Camera.AvatarKind, Is.EqualTo(1));

        r.C.OnCallback("OnUnEquip", new object[] { r.C.PreviewEquip.Keys.Single() });
        Assert.That(Wears(r.C.MyAvatarPreview, id), Is.False, "the icon takes it off the body that wore it");
        Assert.That(r.Host.RT.Errors, Is.Empty);
    }

    [Test, GameData]
    public void AnInstallItemShowsOnTheCubeWithoutDressingThePlayer()
    {
        var r = LoadAvatars();
        int id = FirstItem(r, d => d.IsInstallItem && d.DoNotPreview == 0, "a previewable install item");
        r.C.PreviewProduct(PremiumProduct(id));
        Assert.That((r.C.PreviewIndex, r.C.PreviewKind, r.C.ModelIndex), Is.EqualTo((2, 2, 2)));
        Assert.That(r.C.CubeItem?.Id, Is.EqualTo(id));
        Assert.That(Wears(r.C.AvatarPreview, id), Is.False, "PreviewCubeProduct does not dress the PC");
        Assert.That(r.C.Avatar.Angle.Z, Is.EqualTo(135f), "FUN_141b48480(6, ...)");
        Assert.That((r.C.Camera.AvatarKind, r.C.Camera.Angle, r.C.Camera.Steps), Is.EqualTo((2, 135f, 1)));
        Assert.That(r.C.Camera.Closest, Is.EqualTo(r.Model.Tables.CubeCameraMinDistance));

        r.C.OnCallback("OnUnEquip", new object[] { 0x7f });
        Assert.That((r.C.ModelIndex, r.C.Camera.AvatarKind), Is.EqualTo((0, 1)), "the last icon gone: back to the player's avatar");
        Assert.That(r.Host.RT.Errors, Is.Empty);
    }

    [Test, GameData]
    public void ARideItemDressesThePlayerAndTheCameraStartsTwoStepsIn()
    {
        var r = LoadAvatars();
        int id = FirstItem(r, d => d.IsRideItem && d.DoNotPreview == 0, "a previewable ride item");
        r.C.PreviewProduct(PremiumProduct(id));
        Assert.That((r.C.PreviewIndex, r.C.ModelIndex), Is.EqualTo((0, 0)));
        Assert.That(r.C.AvatarPreview.ActionItem?.ItemId, Is.EqualTo(id), "the host plays the ride on the player");
        Assert.That(r.C.Camera.StepsDone, Is.EqualTo(2), "an action item (FUN_141b48710)");
        Assert.That(r.Host.RT.Errors, Is.Empty);
    }

    [Test, GameData]
    public void APetInASetShowsOnThePetAvatar()
    {
        var r = LoadAvatars();
        int id = FirstItem(r, d => d.IsPetItem && d.DoNotPreview == 0 && r.Model.Tables.Pets.Find((uint)d.PetId) != null, "a pet item with a pet row");
        r.C.PreviewBundle(Bundle(id));
        Assert.That((r.C.PreviewIndex, r.C.PreviewKind, r.C.ModelIndex), Is.EqualTo((4, 4, 4)), "CreatePetAvatar: preview 4");
        Assert.That(r.C.PetAvatar.Row, Is.SameAs(r.Model.Tables.Pets.Find((uint)r.Model.Tables.Items.Get(id).PetId)));
        Assert.That(r.C.PetItem?.Id, Is.EqualTo(id));
        Assert.That(Wears(r.C.AvatarPreview, id), Is.False);
        Assert.That(r.C.ControlOf(4), Is.SameAs(r.C.PetAvatar.Control));
        Assert.That((r.C.Camera.AvatarKind, r.C.Camera.Farthest, r.C.Camera.Angle), Is.EqualTo((4, 300f, 300f)));
        Assert.That(r.C.PetAvatar.Control.Angle.Z, Is.EqualTo(300f), "FUN_141b48480(0xb, ...)");
        Assert.That(r.Host.RT.Errors, Is.Empty);
    }

    [Test, GameData]
    public void APlaceableBoxDressesTheAvatarOfItsDrops()
    {
        var r = LoadAvatars();
        var t = r.Model.Tables;
        ItemPackagePreview found = null;
        int id = FirstItem(r, d => ItemPackagePreview.IsPackageItem(d) && d.DoNotPreview == 0
            && (found = ItemPackagePreview.Resolve(t, d, 0, 10, default)) is { Items.Count: > 0, UseDefault: false }, "a placeable box with an equip drop for the player");
        r.C.PreviewProduct(PremiumProduct(id));
        Assert.That(r.C.PreviewIndex, Is.EqualTo(0), "PreviewBoxProduct: the player wears a drop");
        Assert.That(r.C.PcPreview(0).Items.Count, Is.GreaterThan(0), "FUN_1418bb2a0 dressed the drops");
        Assert.That(Wears(r.C.AvatarPreview, id), Is.False, "the box itself is not put on");
        Assert.That(r.C.PreviewEquip.Values.Any(e => e.Item.ItemId == id), Is.True, "the box's one icon (event 0x79)");
        Assert.That(r.Host.RT.Errors, Is.Empty);
    }

    [Test, GameData]
    public void TheRadioSwitchesTheShownAvatarAndAnEmptyOneHasNoCamera()
    {
        var r = LoadAvatars();
        int shown = 0;
        r.C.AvatarShown += () => shown++;
        r.C.OnCallback("OnChangeModel", new object[] { 1 });
        Assert.That((r.C.ModelIndex, r.C.Camera?.AvatarKind, shown), Is.EqualTo((1, 1, 1)));
        r.C.OnCallback("OnChangeModel", new object[] { 4 });
        Assert.That((r.C.ModelIndex, r.C.Camera), Is.EqualTo((4, (MeratPreviewCamera)null)), "no pet row: EquipPreview returns");
        r.C.OnCallback("OnChangeModel", new object[] { 3 });
        Assert.That(r.C.HasObject(3), Is.False, "nothing gives the ridee data");
        Assert.That(r.Host.RT.Errors, Is.Empty);
    }

    [Test, GameData]
    public void TheRadioOutsideTheFiveAvatarsShowsNone()
    {
        var r = LoadAvatars();
        r.C.OnCallback("OnChangeModel", new object[] { 1 });
        int shown = 0;
        r.C.AvatarShown += () => shown++;
        r.C.OnCallback("OnChangeModel", new object[] { 7 });
        Assert.That((r.C.ModelIndex, r.C.Camera, shown), Is.EqualTo((-1, (MeratPreviewCamera)null, 1)),
            "GetPreview(7) is null: ShowAvatarItem(null) lets every avatar go");
        r.C.OnCallback("OnChangeModel", new object[] { 0 });
        Assert.That((r.C.ModelIndex, r.C.Camera?.AvatarKind), Is.EqualTo((0, 1)), "back on the player");
        Assert.That(r.Host.RT.Errors, Is.Empty);
    }

    [TestCase(0, new[] { 10200032, 10300198 }), TestCase(1, new[] { 10200033, 10300199 }), GameData]
    public void TheOtherBodyWearsTheConstantsDefaultItemsAlone(int gender, int[] want)
    {
        var r = LoadAvatars(1 - gender);
        var t = r.Model.Tables;
        var ids = MeratMarketDialogController.DefaultBodyItemIds(t, gender);
        Assert.That(ids, Is.EqualTo(want), "AvatarDefaultItemMale / Female, split by \", \"");
        Assert.That(ids.Select(i => i / 100000), Is.All.AnyOf(102, 103), "a hair and a face: no clothes, no weapon");
        r.C.PreviewProduct(PremiumProduct(Equip(t, gender)));
        Assert.That(r.C.OtherBodyItemIds(), Is.EqualTo(want), "the other gender's list");
    }

    [Test, GameData]
    public void ThePlayerAndCubeCamerasAreTheConstantsPresets()
    {
        var r = LoadAvatars();
        var t = r.Model.Tables;
        var ch = MeratPreviewCamera.For(1, null, t, null);
        Assert.That((ch.Target.Z, ch.EyeDistance), Is.EqualTo((70f, 220f)), "UgcshopCharCameraLookat z 70, Pos (220, 0, 0)");
        var cube = MeratPreviewCamera.For(2, null, t, null);
        Assert.That(cube.EyeDistance, Is.EqualTo(MathF.Sqrt(420f * 420f + 350f * 350f)).Within(0.01f), "UgcshopCubeCameraPos (420, 0, 350)");
        Assert.That((cube.Target.Z, cube.Closest, cube.Steps, cube.Farthest), Is.EqualTo((80f, 450f, 1, 0f)));
    }

    [Test, GameData]
    public void TheRideeCameraScalesByTheCollisionDepth()
    {
        var r = LoadAvatars();
        var t = r.Model.Tables;
        var ride = t.Items.Get(FirstItem(r, d => d.IsRideItem, "a ride item"));
        var c = MeratPreviewCamera.For(3, ride, t, _ => 100f);
        var p = t.RideeCameraPos;
        Assert.That(c.Scale, Is.EqualTo(1.8f).Within(1e-5f), "depth x 0.018");
        Assert.That(c.Eye, Is.EqualTo((p.X * c.Scale, p.Y * c.Scale, p.Z * c.Scale)));
        Assert.That((c.Farthest, c.Angle), Is.EqualTo((300f, 270f)));
        Assert.That(MeratPreviewCamera.For(3, ride, t, _ => null).Scale, Is.EqualTo(1.1f), "no depth");
        Assert.That(MeratPreviewCamera.For(3, null, t, null).Farthest, Is.Zero, "no ridee item: the preset alone");
    }

    [Test, GameData]
    public void TheCloseAndTheReopenClearEveryAvatar()
    {
        var r = LoadAvatars();
        r.C.PreviewProduct(PremiumProduct(Equip(r.Model.Tables, 1)));
        r.C.PreviewProduct(PremiumProduct(FirstItem(r, d => d.IsInstallItem && d.DoNotPreview == 0, "a previewable install item")));
        r.C.PetAvatar.SetPet(r.Model.Tables.Pets.Find((uint)r.Model.Tables.Items.Get(
            FirstItem(r, d => d.IsPetItem && r.Model.Tables.Pets.Find((uint)d.PetId) != null, "a pet item")).PetId));
        r.C.Close();
        Assert.That((r.C.MyAvatarPreview, r.C.CubeItem, r.C.PetAvatar, r.C.PetItem, r.C.Camera),
            Is.EqualTo(((ShopAvatarPreview)null, (ItemData)null, (PetPreviewAvatar)null, (ItemData)null, (MeratPreviewCamera)null)));
        Assert.That(r.C.ModelIndex, Is.Zero);

        r.C.OnCallback("OnChangeModel", new object[] { 2 });   // before InitAvatars: it runs InitAvatars
        Assert.That(r.C.MyAvatarPreview?.Items, Is.Empty, "a fresh other body");
        Assert.That((r.C.CubeItem, r.C.PetAvatar?.Row), Is.EqualTo(((ItemData)null, (PetData)null)));
        Assert.That((r.C.ModelIndex, r.C.Camera?.AvatarKind, r.C.Camera?.StepsDone), Is.EqualTo((0, 1, 0)));
    }
}

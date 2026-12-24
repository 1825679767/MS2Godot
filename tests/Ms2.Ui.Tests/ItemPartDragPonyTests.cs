using Ms2.Formats.Model;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The drags of a hair's pony parts (CPonyTailController, ponytailphysxhelper.cpp), the wheel of a hair or hat that grows
/// (CItemMorphController, itemcustomizecontroller_3.cpp) and the drags of a makeup (CMakeupController, makeupcontroller.cpp) on the
/// fake body of <see cref="ItemPartDragTests"/>: the hair is a ball of radius 8, ten pixels are one unit.</summary>
public partial class ItemPartDragTests
{
    static ItemCustomizeModel PonyHair(int parts, int zalign = 0, int placeable = 180) => Model("<ItemModel><customize scale='1' translation='1'/><slots><slot name='HR'>"
        + "<asset name='a.nif' replace='1'/>" + string.Concat(Enumerable.Repeat($"<asset name='urn:p' pony='1' zalign='{zalign}' placeable='{placeable}'>"
        + "<custom position='1,2,3' rotation='4,5,6'/><custom position='7,8,9' rotation='10,11,12'/></asset>", parts))
        + "<scale value='1' min='0.8' max='1.2'/></slot></slots></ItemModel>");

    static Rig Pony(ItemCustomizeModel model, int grabbed = 0)
    {
        var r = new Rig(model, EquipSlot.HR, Hair, 14);
        r.App[0] = r.App[7] = 1;
        r.S.Part = (names, x, y) => names.Contains("HR_Pony") && Math.Abs(x) < 50 && Math.Abs(y) < 50
            ? new ItemDragHit { Mesh = "HR_Pony", Part = 1 + grabbed, Pony = grabbed } : null;
        return r;
    }

    static Vec3 PlaceOf(float[] a, int part) => new(a[part * 7 + 1], a[part * 7 + 2], a[part * 7 + 3]);

    /// <summary>The direction a part's own axis draws in.</summary>
    static Vec3 AxisOf(float[] a, int part, int axis)
    {
        var m = DummyWorld.EulerXyz(a[part * 7 + 4], a[part * 7 + 5], a[part * 7 + 6]);
        return new Vec3(m[axis], m[3 + axis], m[6 + axis]);
    }

    static void Near(Vec3 a, Vec3 b, string why, double within = 1e-3) => Assert.That(ItemDragMath.Length(a - b), Is.LessThan(within), $"{why}: {a} not {b}");

    [Test]
    public void APonyPartMovesOverTheHairAndStandsOnIt()
    {
        var r = Pony(PonyHair(1));
        r.At(0, 0);
        Assert.That((r.S.Marked, r.S.MarkedMesh, r.C.IsDragging), Is.EqualTo((ItemDragMark.Hover, (string)null, true)), "the whole hair is marked");
        r.Down(true, 0, 0).At(40, -30);
        var hit = new Vec3(4, -Math.Sqrt(64 - 16 - 9), 3);
        Near(PlaceOf(r.App, 0), hit, "the part is at the hair's point under the cursor");
        Near(AxisOf(r.App, 0, 0), ItemDragMath.Unit(hit), "its x points away from the head");
        Assert.That(AxisOf(r.App, 0, 2).Z, Is.GreaterThan(0), "its z points up");
        Assert.That((r.App[0], r.App[7]), Is.EqualTo((1f, 1f)), "the size stays");
        Assert.That(r.App.Skip(8), Is.All.EqualTo(0f), "a hair of one part has no second");
        Assert.That(r.S.Told, Is.EqualTo(new[] { "start " + Hair }));
    }

    [Test]
    public void TheSecondPartFollowsOnTheOtherSideWhicheverIsGrabbed([Values(0, 1)] int grabbed)
    {
        var r = Pony(PonyHair(2), grabbed);
        r.At(0, 0).Down(true, 0, 0).At(40, -30);
        var hit = new Vec3(4, -Math.Sqrt(64 - 16 - 9), 3);
        Near(PlaceOf(r.App, grabbed), hit, "the grabbed part");
        Near(PlaceOf(r.App, 1 - grabbed), ItemDragMath.Mirror(hit), "the other part");
        Near(AxisOf(r.App, 1 - grabbed, 0), ItemDragMath.Unit(ItemDragMath.Mirror(hit)), "and it stands away from its side");
    }

    [Test]
    public void AZalignOfTwoTurnsTheFirstPartRoundWhicheverIsGrabbed([Values(0, 1)] int grabbed)
    {
        var r = Pony(PonyHair(2, zalign: 2), grabbed);
        r.At(0, 0).Down(true, 0, 0).At(40, -30);
        for (int part = 0; part < 2; part++)
        {
            var n = ItemDragMath.Unit(PlaceOf(r.App, part));
            Near(AxisOf(r.App, part, 0), part == 0 ? n * -1 : n, $"part {part}");
            Assert.That(AxisOf(r.App, part, 2).Z, Is.GreaterThan(0), $"part {part} stays upright");
        }
    }

    [Test]
    public void ThePlaceIsKeptInTheAttachNodesSpace()
    {
        var r = Pony(PonyHair(1));
        var attach = r.S.PonyAttach[0] = new Xform(new Vec3(1, 2, 3), DummyWorld.EulerXyz(20, 30, 40), 2);
        r.At(0, 0).Down(true, 0, 0).At(40, -30);
        var back = attach.Compose(new Xform(PlaceOf(r.App, 0), DummyWorld.EulerXyz(r.App[4], r.App[5], r.App[6]), 1));
        Near(back.T, new Vec3(4, -Math.Sqrt(39), 3), "back in the body's space");
    }

    [Test]
    public void ThePartStaysWhereTheControlMapRefusesIt()
    {
        var r = Pony(PonyHair(2, placeable: 180));
        r.At(0, 0).Down(true, 0, 0).At(10, 0);
        var at = (float[])r.App.Clone();
        Assert.That(at[1], Is.EqualTo(1f).Within(1e-4f));
        r.S.Control = 180 / 255f;
        r.At(30, 0);
        Assert.That(r.App, Is.EqualTo(at), "the limit itself is not enough");
        r.S.Control = 181 / 255f;
        r.At(31, 0);
        Assert.That(r.App[1], Is.EqualTo(3.1f).Within(1e-4f), "and the drag goes on where it is allowed again");
    }

    [Test]
    public void OnlyTheFittingPoseMovesAPartAndItStandsStillMeanwhile()
    {
        var r = Pony(PonyHair(1));
        r.S.InFittingPose = false;
        r.At(0, 0).Down(true, 0, 0).At(40, 0);
        Assert.That(r.S.Held, Is.True, "the avatar stands still");
        Assert.That(PlaceOf(r.App, 0), Is.EqualTo(default(Vec3)));
        r.S.InFittingPose = true;
        r.At(41, 0);
        Assert.That(PlaceOf(r.App, 0).X, Is.EqualTo(4.1).Within(1e-4));
        r.Up(true);
        Assert.That(r.S.Held, Is.False, "and goes on at the release");
        r.Down(true, 0, 0);
        Assert.That(r.S.Held, Is.True);
        r.C.StopDrag();
        Assert.That(r.S.Held, Is.False, "and at the window's close");
    }

    [Test]
    public void ACapThatShowsKeepsTheHairFromBeingDragged()
    {
        var r = Pony(PonyHair(1));
        r.Me.Items.Add(new EquipItem { Id = Hat, Uid = 9, Slot = EquipSlot.CP, Appearance = new float[13] });
        r.At(0, 0);
        Assert.That(r.C.IsDragging, Is.False);
        r.C.HideSlot(EquipSlot.CP);
        r.At(1, 0);
        Assert.That(r.C.IsDragging, Is.True, "with the cap hidden");
    }

    [Test]
    public void TheWheelSizesBothPartsWithinTheRange()
    {
        var r = Pony(PonyHair(2));
        r.At(0, 0);
        r.In.Scroll(1);
        r.Frame();
        Assert.That((r.App[0], r.App[7]), Is.EqualTo((1.04f, 1.04f)).Using<(float, float)>((a, b) => Math.Abs(a.Item1 - b.Item1) + Math.Abs(a.Item2 - b.Item2) < 1e-5));
        r.In.Scroll(-50);
        r.Frame();
        Assert.That((r.App[0], r.App[7]), Is.EqualTo((0.8f, 0.8f)));
        r.C.DragSpeeds = new ItemDragSpeeds(WheelItem: 0.5f);
        r.In.Scroll(1);
        r.Frame();
        Assert.That(r.App[0], Is.EqualTo(1f).Within(1e-5f), "the step is the client's constant");
    }

    [Test]
    public void TheWheelSizesNoPartThatIsDragged()
    {
        var r = Pony(PonyHair(2));
        r.At(0, 0).Down(true, 0, 0);
        r.In.Scroll(1); r.Frame();
        Assert.That((r.App[0], r.App[7]), Is.EqualTo((1f, 1f)));
        Assert.That(r.S.Told[^1], Is.EqualTo("wheel"), "the window hears of the wheel");
        r.Up(true);
        r.In.Scroll(1); r.Frame();
        Assert.That(r.App[0], Is.EqualTo(1.04f).Within(1e-5f), "let go it sizes again");
    }

    [TestCase(0.9f, 1.1f, 0.9f)]
    [TestCase(1.1f, 0.9f, 1.1f)]
    [TestCase(0f, 0f, 0.8f)]
    [TestCase(5f, 1f, 1.2f)]
    public void BothPartsTakeTheFirstOnesSizeWhenTheHairIsPicked(float first, float second, float size)
    {
        var r = Pony(PonyHair(2));
        r.App[0] = first; r.App[7] = second;
        r.App[1] = 3;
        r.C.SelectSlot((int)EquipSlot.HR);
        Assert.That((r.App[0], r.App[7], r.App[1]), Is.EqualTo((size, size, 3f)), "a new hair's two sizes are random ones; its place stays");
        int redraws = r.Me.Redraws;
        r.C.SelectSlot((int)EquipSlot.HR);
        Assert.That(r.Me.Redraws, Is.EqualTo(redraws), "equal sizes redraw nothing");
        Assert.That(r.S.Told, Is.Empty, "the window hears of no size the player set");
    }

    [Test]
    public void AHairWithoutPonyPartsKeepsItsSizesWhenItIsPicked()
    {
        var r = Pony(PonyHair(0));
        r.App[0] = 0.9f; r.App[7] = 1.1f;
        r.C.SelectSlot((int)EquipSlot.HR);
        Assert.That((r.App[0], r.App[7]), Is.EqualTo((0.9f, 1.1f)));
    }

    [Test]
    public void APresetAfterADragTakesThePartsBackToItsPlaces()
    {
        var model = PonyHair(2);
        var r = Pony(model);
        r.At(0, 0).Down(true, 0, 0).At(40, -30).Up(true);
        Assert.That(model.Selected(r.App), Is.EqualTo(-1), "no preset is picked after a drag");
        r.C.ReshapeEditItem(a => model.SetPosition(a, 1));
        Assert.That((PlaceOf(r.App, 0), PlaceOf(r.App, 1)), Is.EqualTo((new Vec3(7, 8, 9), new Vec3(7, 8, 9))));
        Assert.That(model.Selected(r.App), Is.EqualTo(1));
    }

    [Test]
    public void AResetGivesTheDraggedPartsTheirOldPlacesBack()
    {
        var r = Pony(PonyHair(2));
        r.C.SelectSlot((int)EquipSlot.HR);
        var old = (float[])r.App.Clone();
        r.At(0, 0).Down(true, 0, 0).At(40, -30);
        Assert.That(r.C.HasChanges, Is.True);
        r.C.RestoreSlotAndSelect((int)EquipSlot.HR);
        Assert.That((r.S.Held, r.C.IsDragging), Is.EqualTo((false, false)));
        Assert.That(PlaceOf(r.App, 0), Is.EqualTo(PlaceOf(old, 0)));
        Assert.That(PlaceOf(r.App, 1), Is.EqualTo(PlaceOf(old, 1)));
    }

    [Test]
    public void ALookAtPartFollowsTheClientsAngles()
    {
        // along +x: forward (-10, 0, 0), side (0, 10, 0), up z: the angles 0, 0 and half a turn, with two quarter turns on z
        var x = ItemDragMath.PlacePony(default, new Vec3(1, 0, 0), 1, false).Value;
        var e = ItemDragMath.LookAt(default, new Vec3(10, 0, 0));
        Near(new Vec3(x.R[0], x.R[3], x.R[6]), new Vec3(DummyWorld.EulerXyz(e.X, e.Y, e.Z + 90)[0], DummyWorld.EulerXyz(e.X, e.Y, e.Z + 90)[3], DummyWorld.EulerXyz(e.X, e.Y, e.Z + 90)[6]), "x");
        Assert.That(ItemDragMath.PlacePony(default, new Vec3(0, 0, 1), 0, false), Is.Null, "straight up gives no side");
    }

    // ---- a mesh that grows ---------------------------------------------------------------------------------------------

    static readonly ItemCustomizeModel GrowHair = Model("<ItemModel><customize scale='1'/><slots><slot name='HR'><asset name='a.nif' replace='1'/>"
        + "<scale value='0' min='0' max='1'/><scale value='0' min='0' max='0.5'/></slot></slots></ItemModel>");

    [Test]
    public void TheWheelSizesTheHairMeshUnderTheCursorTheOtherWayRound()
    {
        var r = new Rig(GrowHair, EquipSlot.HR, Hair, 14);
        string mesh = "HR0:0";
        r.S.Part = (names, x, y) => names.Contains(mesh) ? new ItemDragHit { Mesh = mesh, Pony = -1 } : null;
        r.At(0, 0);
        Assert.That((r.S.Marked, r.S.MarkedMesh), Is.EqualTo((ItemDragMark.Hover, mesh)), "only the mesh under the cursor");
        r.In.Scroll(-2); r.Frame();
        Assert.That((r.App[0], r.App[7]), Is.EqualTo((0.2f, 0f)));
        mesh = "HR1:1";
        r.At(1, 0);
        r.In.Scroll(-2); r.Frame();
        Assert.That((r.App[0], r.App[7]), Is.EqualTo((0.2f, 0.1f)), "the second mesh has its own size and range");
        Assert.That(r.S.Told, Is.EqualTo(new[] { "wheel", $"size {Hair} 0.2 0", "wheel", $"size {Hair} 0.1 1" }));
        r.Down(true, 1, 0);
        Assert.That(r.C.Drag.Moving, Is.False, "there is nothing to drag");
    }

    [Test]
    public void AHatThatGrowsTakesTheWheelOnItsOwnMesh()
    {
        var r = new Rig(Model("<ItemModel><customize scale='1'/><slots><slot name='CP'><asset name='a.nif'/><scale value='0' min='0' max='1'/></slot></slots></ItemModel>"));
        r.S.HatMesh = "Editable Mesh";
        r.At(0, 0);
        r.In.Scroll(-3); r.Frame();
        Assert.That(r.App[12], Is.EqualTo(0.3f).Within(1e-5f));
        r.S.HatMesh = "CP";
        r.At(1, 0);
        Assert.That(r.C.IsDragging, Is.False);
    }

    // ---- makeup --------------------------------------------------------------------------------------------------------

    static readonly ItemCustomizeModel Decal = Model("<ItemModel><customize scale='1' rotation='1' translation='1'/><slots><slot name='FD'>"
        + "<scale value='1' min='0.5' max='1.5'/><decal texture='a.dds'><custom position='0.1,0.2,0' rotation='0,0,0'/></decal></slot></slots></ItemModel>");

    static Rig Face(ItemCustomizeModel model)
    {
        var r = new Rig(model, EquipSlot.FD, 10400001, 4);
        r.App[2] = 1;
        r.S.Part = (_, _, _) => throw new AssertionException("a makeup is picked on the face, not by its item");
        r.S.Surface = (mesh, x, y) => mesh == "FA_Skin" && Math.Abs(x) <= 100 && Math.Abs(y) <= 100
            ? new ItemDragHit { Mesh = mesh, U = 0.5f + x / 200, V = 0.5f + y / 200 } : null;
        r.S.Surfaces = new() { "FA_Skin" };
        return r;
    }

    [Test]
    public void ADecalMovesToTheFacesPointUnderTheCursor()
    {
        var r = Face(Decal);
        r.At(20, 0);
        Assert.That((r.C.IsDragging, r.S.Marked), Is.EqualTo((true, ItemDragMark.None)), "the face takes the mouse and nothing is marked");
        r.Down(true, 20, 0);
        Assert.That((r.App[0], r.App[1]), Is.EqualTo((0.1f, 0f)).Using<(float, float)>((a, b) => Math.Abs(a.Item1 - b.Item1) + Math.Abs(a.Item2 - b.Item2) < 1e-6), "it jumps to the cursor");
        r.At(-40, 60);
        Assert.That(r.App[0], Is.EqualTo(-0.2f).Within(1e-6f));
        Assert.That(r.App[1], Is.EqualTo(0.3f).Within(1e-6f));
        r.At(300, 60);
        Assert.That(r.App[0], Is.EqualTo(-0.2f).Within(1e-6f), "beside the face it stays");
        Assert.That((r.App[2], r.App[3]), Is.EqualTo((1f, 0f)));
        r.Up(true);
        r.C.ReshapeEditItem(a => Decal.SetPosition(a, 0));
        Assert.That((r.App[0], r.App[1]), Is.EqualTo((0.1f, 0.2f)), "a preset after the drag");
    }

    [Test]
    public void TheRightDragTurnsADecalADegreeAPixel()
    {
        var r = Face(Decal);
        r.App[3] = MathF.PI / 2;
        r.At(0, 0).Down(false, 0, 0).At(30, 0);
        Assert.That(r.App[3] * 180 / MathF.PI, Is.EqualTo(120f).Within(1e-3f));
        Assert.That(r.S.Told[^1], Does.StartWith("turn 10400001 120"));
        r.At(330, 0);
        Assert.That(r.App[3] * 180 / MathF.PI, Is.EqualTo(420f).Within(1e-2f), "past a full turn, off the face too");
        r.Up(false).At(0, 0);
        Assert.That(r.App[3] * 180 / MathF.PI, Is.EqualTo(420f).Within(1e-2f));
    }

    [Test]
    public void TheWheelSizesADecalAndOnlyItsFlagsAreUsed()
    {
        var r = Face(Decal);
        r.At(0, 0);
        r.In.Scroll(2); r.Frame();
        Assert.That(r.App[2], Is.EqualTo(1.2f).Within(1e-5f));
        r = Face(Model("<ItemModel><customize scale='1'/><slots><slot name='FD'><scale value='1' min='0.5' max='1.5'/><decal texture='a.dds'/></slot></slots></ItemModel>"));
        r.At(0, 0).Down(true, 0, 0).At(20, 0).Up(true).Down(false, 0, 0).At(40, 0);
        Assert.That(r.App, Is.EqualTo(new float[] { 0, 0, 1, 0 }));
        Assert.That(new Rig(Model("<ItemModel><slots><slot name='FD'><decal texture='a.dds'/></slot></slots></ItemModel>"), EquipSlot.FD, 10400001, 4).C.Drag, Is.Null);
    }

    [Test]
    public void TheWheelSizesADecalWhileItIsDraggedOrTurned([Values] bool left)
    {
        var r = Face(Decal);
        r.At(0, 0).Down(left, 0, 0);
        r.In.Scroll(2); r.Frame();
        Assert.That(r.App[2], Is.EqualTo(1.2f).Within(1e-5f));
        Assert.That((r.C.Drag.Moving, r.C.Drag.Turning), Is.EqualTo((left, !left)));
        r.At(300, 0);
        r.In.Scroll(1); r.Frame();
        Assert.That(r.App[2], Is.EqualTo(left ? 1.3f : 1.2f).Within(1e-5f), "a turn sizes only over the face");
    }

    [Test]
    public void ALetGoDecalBouncesAndComesToRestAtItsSize()
    {
        var r = Face(Decal);
        r.S.Time = 5;
        r.At(0, 0).Down(true, 0, 0).At(20, 0).Up(true);
        var app = (float[])r.App.Clone();
        for (int i = 0; i <= 8; i++) { r.S.Time = 5 + i * 0.05; r.Frame(); }
        Assert.That(r.S.DecalSizes.Min(), Is.EqualTo(0.8f).Within(0.01f));
        Assert.That(r.S.DecalSizes[^1], Is.EqualTo(1f));
        Assert.That(r.App, Is.EqualTo(app), "the item's size is not touched");
        int drawn = r.S.DecalSizes.Count;
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1000; i++) r.Frame();
        Assert.That((r.S.DecalSizes.Count, GC.GetAllocatedBytesForCurrentThread() - before), Is.EqualTo((drawn, 0L)), "nothing runs after it");
        r.Down(true, 0, 0).Up(true);
        r.S.Time += 0.1; r.Frame();
        r.C.StopDrag();
        Assert.That(r.S.DecalSizes[^1], Is.EqualTo(1f), "a close in the bounce ends it at the size");
    }
}

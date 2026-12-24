using System.Xml.Linq;
using Maple2.PacketLib.Tools;
using Ms2.Formats.Model;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The drags of a worn part on the avatar (EditItems::Update @0x140ccb230, itemcustomizecontroller_1.cpp,
/// caprotationcontroller.cpp) on a fake body: the screen looks along +y, ten pixels are one unit, the hat is a ball of radius 10
/// and the hair one of radius 8, both about the head's middle.
/// </summary>
public partial class ItemPartDragTests
{
    sealed class Body : IBeautyAvatar
    {
        public readonly List<EquipItem> Items = new();
        public int Redraws;
        public IReadOnlyList<EquipItem> Worn => Items;
        public EquipItem Clone(EquipItem i) => i.Clone();
        public void Equip(EquipItem i) { Redraws++; Items.RemoveAll(w => w.Slot == i.Slot || w.Uid == i.Uid); Items.Add(i); }
        public void Unequip(EquipItem i) => Items.RemoveAll(w => w.Uid == i.Uid);
        public bool IsRealItem(EquipItem i) => true;
        public int GetSkinColor(int n) => 0;
        public void SetSkinColor(int n, int c) { }
        public void SetSlotHidden(EquipSlot s, bool h) { }
    }

    internal sealed class Screen : IItemDragHost, IItemDragListener
    {
        public ItemDragInput Input { get; } = new();
        public int ViewStamp { get; set; }
        public bool OverUi { get; set; }
        public bool BoxUp { get; set; }
        public bool CameraTurning { get; set; }
        public bool Ctrl { get; set; }
        public string HatMesh = "CP";
        public List<string> Surfaces = new() { "HR" };
        public Xform Attach = Xform.Identity;
        public Func<string, float, float, ItemDragHit?> Surface;
        public Func<IReadOnlyList<string>, float, float, ItemDragHit?> Part;
        public ItemDragMark Marked;
        public string MarkedMesh;
        public int Marks;
        public readonly List<string> Told = new();

        static bool Ball(float x, float y, double r, out Vec3 at)
        {
            double px = x / 10, pz = -y / 10, d = r * r - px * px - pz * pz;
            at = new Vec3(px, d < 0 ? 0 : -Math.Sqrt(d), pz);
            return d >= 0;
        }

        public bool PickPart(EquipSlot slot, IReadOnlyList<string> names, float x, float y, out ItemDragHit hit)
        {
            hit = default;
            if (Part != null) { var h = Part(names, x, y); hit = h ?? default; return h != null; }
            if (names != null && !names.Contains(HatMesh) || !Ball(x, y, 10, out var at)) return false;
            hit = new ItemDragHit { Mesh = HatMesh, Point = at, Normal = ItemDragMath.Unit(at) };
            return true;
        }

        public bool PickSurface(string mesh, float x, float y, out ItemDragHit hit)
        {
            hit = default;
            if (Surface != null) { var h = Surface(mesh, x, y); hit = h ?? default; return h != null; }
            if (!Ball(x, y, 8, out var at)) return false;
            hit = new ItemDragHit { Mesh = mesh, Point = at, Normal = ItemDragMath.Unit(at) };
            return true;
        }

        public float Control = 1;
        public float SurfaceControl(string mesh, float u, float v) => Control;
        public Xform[] PonyAttach = { Xform.Identity, Xform.Identity };
        public bool PonySpace(int pony, out Xform attach) { attach = pony < PonyAttach.Length ? PonyAttach[pony] : Xform.Identity; return pony < PonyAttach.Length; }
        public bool InFittingPose { get; set; } = true;
        public bool Held;
        public void HoldPose(bool hold) => Held = hold;
        public double Time { get; set; }
        public readonly List<float> DecalSizes = new();
        public void DrawDecalSize(float size) => DecalSizes.Add(size);
        public bool HasSurface(string mesh) => Surfaces.Contains(mesh);
        public bool Ray(float x, float y, out Vec3 origin, out Vec3 dir) { origin = new Vec3(x / 10, -100, -y / 10); dir = new Vec3(0, 1, 0); return true; }
        public (float X, float Y) Root;
        public bool RootOnScreen(EquipSlot slot, int part, out float x, out float y) { (x, y) = Root; return true; }
        public bool MeshOrigin(EquipSlot slot, out Vec3 origin) { origin = default; return true; }
        public bool AttachSpace(EquipSlot slot, int part, out Xform attach) { attach = Attach; return true; }
        public void Mark(EquipSlot slot, string mesh, ItemDragMark mark) { Marked = mark; MarkedMesh = mesh; Marks++; }

        public void OnPartWheel() => Told.Add("wheel");
        public void OnPartDragStarted(int itemId) => Told.Add("start " + itemId);
        public void OnPartSized(int itemId, float value, int index) => Told.Add($"size {itemId} {value:0.##} {index}");
        public void OnPartTurned(int itemId, float degrees) => Told.Add($"turn {itemId} {degrees:0.##}");
    }

    const int Hat = 11300002, Hair = 10200001;

    static ItemCustomizeModel Model(string xml) => ItemCustomizeModel.Read(XElement.Parse(xml));

    /// <summary>A hat with the turn limits of KMS 11300002.</summary>
    static readonly ItemCustomizeModel TurnHat = Model("<ItemModel><customize rotation='1'/><slots><slot name='CP'><asset name='a.nif'>"
        + "<userrotation axis='x' min='-15' max='15'/><userrotation axis='y' min='-15' max='15'/><userrotation axis='z' min='-180' max='180'/></asset></slot></slots></ItemModel>");
    /// <summary>A hat that sits on the hair (KMS 11300000).</summary>
    static readonly ItemCustomizeModel HairHat = Model("<ItemModel><customize rotation='1' capAttach='1'/><slots><slot name='CP'><asset name='a.nif'>"
        + "<userrotation axis='x'/><userrotation axis='y'/><userrotation axis='z' min='-180' max='180'/></asset></slot></slots></ItemModel>");
    static readonly ItemCustomizeModel PlainHat = Model("<ItemModel><slots><slot name='CP'><asset name='a.nif'/></slot></slots></ItemModel>");

    sealed class Rig
    {
        public readonly Body Me = new();
        public readonly Screen S = new();
        public readonly BeautyCustomize C;
        public Rig(ItemCustomizeModel model, EquipSlot slot = EquipSlot.CP, int id = Hat, int floats = 13)
        {
            Me.Items.Add(new EquipItem { Id = id, Uid = 7, Slot = slot, Appearance = new float[floats] });
            C = new BeautyCustomize(Me) { DragHost = S, DragListener = S, DragModelOf = i => i == id ? model : ItemCustomizeModel.None };
            C.SelectSlot((int)slot);
        }

        public float[] App => Me.Items.First(i => i.Uid == 7).Appearance;
        public ItemDragInput In => S.Input;
        public void Frame() => C.UpdateEditItems();
        public Rig At(float x, float y) { In.Move(x, y); Frame(); return this; }
        public Rig Down(bool left, float x, float y) { In.Move(x, y); In.Button(left, true, x, y); Frame(); return this; }
        public Rig Up(bool left) { In.Button(left, false, In.X, In.Y); Frame(); return this; }
    }

    // ---- hats that turn ------------------------------------------------------------------------------------------------

    [Test]
    public void TheHatUnderTheCursorIsMarkedAndTurnsTheCameraOff()
    {
        var r = new Rig(TurnHat);
        r.At(300, 0);
        Assert.That((r.C.IsDragging, r.S.Marked), Is.EqualTo((false, ItemDragMark.None)));
        r.At(20, 0);
        Assert.That((r.C.IsDragging, r.S.Marked, r.C.Drag.Moving), Is.EqualTo((true, ItemDragMark.Hover, false)), "hovering already keeps the camera still");
        r.At(300, 0);
        Assert.That((r.C.IsDragging, r.S.Marked), Is.EqualTo((false, ItemDragMark.None)));
    }

    [Test]
    public void TheLeftDragTurnsTheHatWithinItsLimits()
    {
        var r = new Rig(TurnHat);
        r.At(0, 0).Down(true, 0, 0);
        Assert.That(r.C.Drag.Moving, Is.True);
        r.At(0, -10);   // one unit up of ten: about 5.7 degrees about x
        Assert.That(Math.Abs(r.App[9]), Is.EqualTo(5.74f).Within(0.05f));
        Assert.That(r.App[10], Is.EqualTo(0).Within(0.01f));
        r.At(0, -80);
        Assert.That(Math.Abs(r.App[9]), Is.EqualTo(15), "clamped");
        r.At(500, 0);
        Assert.That(Math.Abs(r.App[10]), Is.LessThanOrEqualTo(15), "past the hat's edge the drag goes on");
        Assert.That(r.App[11], Is.EqualTo(0), "z belongs to the right button");
        r.Up(true);
        Assert.That(r.C.Drag.Moving, Is.False);
        Assert.That(r.S.Told, Is.EqualTo(new[] { "start " + Hat }));
        Assert.That(r.App.Take(9), Is.All.EqualTo(0f), "the place stays");
    }

    [Test]
    public void ASecondDragGoesOnFromWhereTheFirstLeftTheHat()
    {
        var r = new Rig(TurnHat);
        r.At(0, 0).Down(true, 0, 0).At(0, -10).Up(true);
        float first = r.App[9];
        r.Down(true, 0, 0);
        Assert.That(r.App[9], Is.EqualTo(first).Within(1e-3f), "a press alone turns nothing");
        r.At(0, -10);
        Assert.That(r.App[9], Is.EqualTo(first * 2).Within(0.05f));
    }

    [Test]
    public void TheRightDragTurnsHalfADegreeAPixelAndWraps()
    {
        var r = new Rig(TurnHat);
        r.At(0, 0).Down(false, 0, 0).At(-40, 0);
        Assert.That(r.App[11], Is.EqualTo(20f));
        Assert.That(r.C.Drag.Turning, Is.True);
        r.At(-400, 0);
        Assert.That(r.App[11], Is.EqualTo(-160f), "200 degrees is -160");
        Assert.That(r.S.Told[^1], Is.EqualTo($"turn {Hat} 200"));
        r.Up(false).At(-10, 0);
        Assert.That(r.App[11], Is.EqualTo(-160f), "let go");
    }

    [Test]
    public void AHatWithoutTheRotationFlagIsNotDragged()
    {
        var r = new Rig(PlainHat);
        Assert.That(r.C.Drag, Is.Null);
        r.At(0, 0).Down(true, 0, 0);
        Assert.That((r.C.IsDragging, r.S.Marks), Is.EqualTo((false, 0)));
    }

    // ---- hats that sit on the hair -------------------------------------------------------------------------------------

    [Test]
    public void AHairHatMovesOverTheHairUprightOnIt()
    {
        var r = new Rig(HairHat);
        r.S.Attach = new Xform(new Vec3(1, 2, 3), DummyWorld.EulerXyz(0, 0, 90), 2);
        r.At(0, 0).Down(true, 0, 0).At(20, -30);
        var a = r.App;
        var world = r.S.Attach.Compose(new Xform(new Vec3(a[6], a[7], a[8]), DummyWorld.EulerXyz(a[9], a[10], a[11]), 1));
        var want = new Vec3(2, -Math.Sqrt(64 - 4 - 9), 3);
        Assert.That(ItemDragMath.Length(world.T - want), Is.LessThan(1e-3), "its root is at the point of the hair");
        var z = new Vec3(world.R[2], world.R[5], world.R[8]);
        Assert.That(ItemDragMath.Dot(z, ItemDragMath.Unit(want)), Is.EqualTo(1).Within(1e-4), "its z axis is the hair's normal");
        Assert.That(a[12], Is.EqualTo(0.5f), "the size against the attach node, as the client keeps it");
        r.At(500, 0);
        Assert.That(r.App, Is.EqualTo(a), "off the hair the hat stays where it was");
    }

    [Test]
    public void TheHatKeepsItsDistanceToTheCursor()
    {
        var r = new Rig(HairHat);
        r.S.Root = (30, 0);           // the hat's root is drawn 30 pixels right of where it is taken
        r.At(0, 0).Down(true, 0, 0);
        Assert.That(r.App[6], Is.EqualTo(3f).Within(1e-3f), "a press leaves it under its own root");
        r.At(10, 0);
        Assert.That(r.App[6], Is.EqualTo(4f).Within(1e-3f));
    }

    [Test]
    public void WithCtrlAHairHatTurnsInsteadAndOnlyItsHatMeshesAreTaken()
    {
        var turning = Model("<ItemModel><customize rotation='1' capAttach='1'/><slots><slot name='CP'><asset name='a.nif'>"
            + "<userrotation axis='x' min='-30' max='30'/><userrotation axis='y' min='-30' max='30'/></asset></slot></slots></ItemModel>");
        var r = new Rig(turning);
        r.S.Ctrl = true;
        r.At(0, 0).Down(true, 0, 0).At(0, -10);
        Assert.That(r.App.Skip(6).Take(3), Is.All.EqualTo(0f));
        Assert.That(Math.Abs(r.App[9]), Is.GreaterThan(1f));
        r = new Rig(HairHat);
        r.S.HatMesh = "Ribbon";
        r.At(0, 0);
        Assert.That(r.C.IsDragging, Is.False);
    }

    // ---- nothing runs while nothing changes ---------------------------------------------------------------------------

    [Test]
    public void AFrameWithoutAChangePicksNothingAndAllocatesNothing()
    {
        var r = new Rig(TurnHat);
        r.At(20, 0);
        int picks = r.C.Drag.Picks, marks = r.S.Marks, redraws = r.Me.Redraws;
        for (int i = 0; i < 1000; i++) r.Frame();
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 10000; i++) r.Frame();
        long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.That((r.C.Drag.Picks, r.S.Marks, r.Me.Redraws), Is.EqualTo((picks, marks, redraws)));
        Assert.That(bytes, Is.EqualTo(0));
        r.S.ViewStamp++;
        r.Frame();
        Assert.That(r.C.Drag.Picks, Is.EqualTo(picks + 1), "a turned camera picks once");
        r.Down(true, 0, 0);
        r.Frame();
        picks = r.C.Drag.Picks; redraws = r.Me.Redraws;
        for (int i = 0; i < 100; i++) r.Frame();
        Assert.That((r.C.Drag.Picks, r.Me.Redraws), Is.EqualTo((picks, redraws)), "a held button on a resting mouse redraws nothing");
    }

    // ---- what ends a drag ----------------------------------------------------------------------------------------------

    static Rig Dragging()
    {
        var r = new Rig(TurnHat);
        r.At(0, 0).Down(true, 0, 0).At(0, -10);
        Assert.That(r.C.Drag.Moving, Is.True);
        return r;
    }

    static void Ended(Rig r, string why)
    {
        Assert.That((r.S.Marked, r.C.Drag?.Moving ?? false), Is.EqualTo((ItemDragMark.None, false)), why);
        var a = (float[])r.App.Clone();
        r.At(0, -14);
        Assert.That(r.App, Is.EqualTo(a), why + ": the mouse moves nothing any more");
    }

    [Test]
    public void AMessageBoxEndsTheDrag()
    {
        var r = Dragging();
        r.S.BoxUp = true;
        r.Frame();
        Ended(r, "box");
        r.S.BoxUp = false;
        r.At(0, -16);
        Assert.That(r.C.Drag.Moving, Is.False, "and it does not come back with the box gone");
    }

    [Test]
    public void ALostFocusEndsTheDrag()
    {
        var r = Dragging();
        r.In.Release();
        r.Frame();
        Assert.That(r.C.Drag.Moving, Is.False);
        var a = (float[])r.App.Clone();
        r.At(0, -14);
        Assert.That(r.App, Is.EqualTo(a));
    }

    [Test]
    public void TheWindowsCloseEndsTheDrag() { var r = Dragging(); r.C.StopDrag(); Ended(r, "close"); Assert.That(r.C.IsDragging, Is.False); }

    [Test]
    public void AResetEndsTheDragAndGivesTheOldTurnBack()
    {
        var r = Dragging();
        Assert.That(r.C.HasChanges, Is.True);
        r.C.RestoreSlotAndSelect((int)EquipSlot.CP);
        Assert.That(r.App, Is.All.EqualTo(0f));
        Assert.That(r.C.HasChanges, Is.False);
        Ended(r, "reset");
    }

    [Test]
    public void AnotherEditItemEndsTheDrag()
    {
        var r = Dragging();
        r.Me.Items.Add(new EquipItem { Id = Hair, Uid = 8, Slot = EquipSlot.HR, Appearance = new float[14] });
        r.C.SelectSlot((int)EquipSlot.HR);
        Ended(r, "another item");
        Assert.That(r.C.Drag, Is.Null);
    }

    [Test]
    public void TheItemTakenOffEndsTheDrag()
    {
        var r = Dragging();
        r.Me.Items.Clear();
        r.Frame();
        Assert.That((r.S.Marked, r.C.Drag.Moving), Is.EqualTo((ItemDragMark.None, false)));
        r.At(0, -14);
    }

    [Test]
    public void AnItemPutInTheSlotByTheServerIsNotTheOneToDrag()
    {
        var r = new Rig(TurnHat);
        r.At(0, 0);
        Assert.That(r.C.IsDragging, Is.True);
        r.Me.Items[0] = new EquipItem { Id = Hat, Uid = 9, Slot = EquipSlot.CP, Appearance = new float[13] };
        r.At(1, 0);
        Assert.That((r.C.IsDragging, r.S.Marked, r.C.Drag?.IsOver(0, 0) ?? false), Is.EqualTo((false, ItemDragMark.None, false)), "the camera is free again");
        r.In.Scroll(1);
        r.Down(true, 0, 0).At(0, -10).Up(true).Down(false, 0, 0).At(-40, 0).Up(false);
        Assert.That(r.S.Told, Is.Empty);
        Assert.That(r.Me.Items[0].Appearance, Is.All.EqualTo(0f));
    }

    // ---- both buttons and the wheel ------------------------------------------------------------------------------------

    [Test]
    public void ALeftDragBegunInATurnRunsBesideIt()
    {
        var r = new Rig(TurnHat);
        r.At(0, 0).Down(false, 0, 0).At(-20, 0);
        r.Down(true, 0, 0);
        Assert.That((r.C.Drag.Moving, r.C.Drag.Turning), Is.EqualTo((true, true)));
        r.Up(false);
        Assert.That((r.C.Drag.Moving, r.C.Drag.Turning), Is.EqualTo((true, false)));
        r.At(0, -10);
        Assert.That(Math.Abs(r.App[9]), Is.GreaterThan(1f));
        r.Down(false, 0, -10);
        Assert.That(r.C.Drag.Turning, Is.False, "a left drag that runs lets no turn begin");
        r.Up(true);
        Assert.That(r.C.IsDragging, Is.True, "the cursor is still on the hat");
    }

    [Test]
    public void TheWheelTellsTheWindowAndSizesNoHatThatTurns()
    {
        var both = Model("<ItemModel><customize rotation='1' scale='1'/><slots><slot name='CP'><asset name='a.nif'/><scale value='1' min='0.5' max='1.5'/></slot></slots></ItemModel>");
        var r = new Rig(both);
        r.At(0, 0);
        r.In.Scroll(1); r.Frame();
        r.Down(true, 0, 0);
        r.In.Scroll(1); r.Frame();
        Assert.That(r.S.Told, Is.EqualTo(new[] { "wheel", "start " + Hat, "wheel" }));
        Assert.That(r.App[12], Is.EqualTo(0f));
    }

    [Test]
    public void AButtonLetGoOverAWindowEndsTheDrag()
    {
        var r = Dragging();
        r.S.OverUi = true;
        r.At(0, -12);
        Assert.That(r.C.Drag.Moving, Is.True, "over a window the drag waits");
        r.Up(true);
        r.S.OverUi = false;
        Ended(r, "let go");
    }

    [Test]
    public void APressElsewhereOrWithTheCameraTurningTakesNothing()
    {
        var r = new Rig(TurnHat);
        r.Down(true, 300, 0).At(0, 0);
        Assert.That(r.C.Drag.Moving, Is.False, "pressed beside the hat, then moved onto it");
        r.Up(true);
        r.S.CameraTurning = true;
        r.Down(false, 0, 0);
        Assert.That((r.C.IsDragging, r.C.Drag.Turning), Is.EqualTo((false, false)));
        r.S.CameraTurning = false; r.S.OverUi = true;
        r.Up(false).Down(true, 0, 0);
        r.S.OverUi = false;
        r.At(0, -5);
        Assert.That(r.C.Drag.Moving, Is.False, "pressed on a window over the hat");
    }

    [Test]
    public void AClickInOneFrameIsPickedWhereItWasPressed()
    {
        var r = new Rig(TurnHat);
        r.In.Button(true, true, 0, 0);
        r.In.Move(0, -10);
        r.In.Button(true, false, 0, -10);
        r.Frame();
        Assert.That(Math.Abs(r.App[9]), Is.EqualTo(5.74f).Within(0.05f));
        r.Frame();
        Assert.That(r.C.Drag.Moving, Is.False);
    }

    // ---- what goes out -------------------------------------------------------------------------------------------------

    [Test]
    public void TheConfirmSendsTheDraggedValuesAndACancelSendsNothing()
    {
        var sent = new List<IOutPacket>();
        var r = Dragging();
        r.Up(true).Down(false, 0, 0).At(-40, 0).Up(false);
        ItemEditDialogController.WireCustomizeSends(r.C, sent.Add);
        r.C.CommitSlot((int)EquipSlot.CP);
        Assert.That(sent, Has.Count.EqualTo(1));
        var w = new ByteWriter();
        ((IProfileOutPacket)sent[0]).Write(w, ProtocolProfile.Kms2525);
        var bytes = w.Buffer.AsSpan(0, w.Length).ToArray();
        var tail = new float[13];
        Buffer.BlockCopy(bytes, bytes.Length - 13 * 4, tail, 0, 13 * 4);
        Assert.That(tail, Is.EqualTo(r.App), "the hat's 13 floats end the request");
        Assert.That(tail[11], Is.EqualTo(20f));
        Assert.That(r.C.Drag, Is.Not.Null, "the hat can be dragged again after the save");

        sent.Clear();
        r = Dragging();
        ItemEditDialogController.WireCustomizeSends(r.C, sent.Add);
        r.C.RestoreSlotAndSelect((int)EquipSlot.CP);
        r.C.CommitSlot((int)EquipSlot.CP);
        Assert.That(sent, Is.Empty);
    }
}

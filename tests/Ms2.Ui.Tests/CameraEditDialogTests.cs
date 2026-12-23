using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// UICameraEditDialog in the game scene (0x4ef2, uicameraeditdialog.cpp:75-592): its empty movie loads, a right drag turns the
/// target from its rotation, the beauty shop's frame gates the press, and the close resets it and restores the camera value
/// (needs MS2_DATA for the movie).
/// </summary>
[DataFixture]
public class CameraEditDialogTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();
    static GameTables tables { get => tablesBySet.Value; set => tablesBySet.Value = value; }
    static readonly PerDataSet<GameTables> tablesBySet = new();

    sealed class Rig
    {
        public CameraEditDialogController C;
        public UiHost H;
        public float Rot = 90f;
        public bool OverUi, Camera = true, Target = true;
        public readonly List<float> Turns = new();
        public readonly List<int> Cursors = new();
        public readonly List<float> Restores = new();
    }

    static Rig New()
    {
        if (packs == null)
        {
            packs = TestData.Packs(DataSets.Dir());
            src = TestData.Movies(packs);
            tables = GameTables.Shared(packs, "en");
        }
        var g = new Rig();
        g.C = new CameraEditDialogController
        {
            HasTarget = () => g.Target,
            HasCamera = () => g.Camera,
            TargetRotZ = () => g.Rot,
            TurnTarget = z => { g.Rot = z; g.Turns.Add(z); },
            MouseOverUi = () => g.OverUi,
            SetCursor = g.Cursors.Add,
            RestoreCamera = g.Restores.Add,
        };
        var (rt, p) = src.Open(g.C.Movie, r => r.Budget = 20_000_000, g.C.Libraries);
        p.StageW = 1920; p.StageH = 1080;
        g.H = new UiHost(p, g.C, new UiModel(tables));
        Assert.That(g.H.Load(), Is.True, g.C.Movie + " load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 3; i++) p.Tick();
        return g;
    }

    [Test, GameData]
    public void ARightDragTurnsTheTargetFromItsRotation()
    {
        var g = New();
        Assert.That((g.C.TypeName, g.C.AlwaysOn, g.C.LoadLayer), Is.EqualTo(("CameraEditDialog", true, CommonDepth.Scene)), "ctor: SetFlag(0, 1), m_2c 0xc");
        g.C.MouseMove(500);
        Assert.That(g.Turns, Is.Empty, "no drag: vfunc_38 turns nothing");
        g.C.RightDown(100.7f);
        Assert.That((g.C.Dragging, g.Cursors.Last()), Is.EqualTo((true, CameraEditDialogController.CursorDrag)), "vfunc_36: drag, cursor 4");
        g.C.MouseMove(356.2f);
        Assert.That(g.Turns.Last(), Is.EqualTo(90f + 256 / 256f * 180f), "pressed rotation 90 plus (356 - 100) / 256 * 180");
        g.C.MouseMove(-156f);
        Assert.That(g.Turns.Last(), Is.EqualTo(90f - 180f + 360f), "below 0 wraps once");
        g.C.MouseMove(612f);
        Assert.That(g.Turns.Last(), Is.EqualTo(90f + 360f - 360f), "past 360 wraps once");
        g.C.RightUp();
        Assert.That((g.C.Dragging, g.Cursors.Last()), Is.EqualTo((false, CameraEditDialogController.CursorNormal)), "vfunc_35");
        int n = g.Turns.Count;
        g.C.MouseMove(800);
        Assert.That(g.Turns.Count, Is.EqualTo(n), "released: the angle stays");

        g.Rot = 10f;
        g.C.RightDown(0);
        g.C.MouseMove(128);
        Assert.That(g.Turns.Last(), Is.EqualTo(100f), "the next drag starts from the target's rotation now");
        Assert.That(g.H.RT.Errors, Is.Empty);
    }

    [Test, GameData]
    public void TheUiTheEnableFlagAndAMissingTargetBlockThePress()
    {
        var g = New();
        g.OverUi = true;
        g.C.RightDown(0);
        Assert.That((g.C.Dragging, g.Cursors.Count), Is.EqualTo((false, 0)), "FUN_1418de260: over the UI");
        g.C.DialogId = CameraEditDialogController.CharacterCreateDialogId;
        g.C.RightDown(0);
        Assert.That(g.C.Dragging, Is.True, "the character create dialog's camera is never blocked");
        g.C.DialogId = 0;
        g.C.RightUp();
        Assert.That(g.C.Dragging, Is.True, "a release over the UI returns first: the drag stays");
        g.C.LeftDown();
        Assert.That(g.C.Dragging, Is.False, "vfunc_33: a left press over the UI ends it");

        g.OverUi = false;
        g.C.SetEnableFlagIfHidden(false);
        g.C.RightDown(0);
        Assert.That((g.C.Enable, g.C.Dragging), Is.EqualTo((false, false)), "the beauty shop's edit drag clears m_bEnable");
        g.C.SetEnableFlagIfHidden(true);
        g.Target = false;
        g.C.RightDown(0);
        Assert.That(g.C.Dragging, Is.False, "no target");
        g.Target = true; g.Camera = false;
        g.C.RightDown(0);
        Assert.That(g.C.Dragging, Is.False, "no camera");
    }

    [Test, GameData]
    public void TheCloseResetsAndRestoresTheCameraValue()
    {
        var g = New();
        g.C.DialogId = 7;
        g.C.SetEnableFlagIfHidden(false);
        g.C.Close();
        Assert.That((g.C.IsClosed, g.C.Enable, g.C.Dragging, g.C.DialogId), Is.EqualTo((true, true, false, 0)), "vfunc_67: the ctor's values, unloaded at once");
        Assert.That(g.Restores, Is.EqualTo(new[] { 40f }), "FUN_140ad4ff0 with the reset value 40");
        g.C.SetEnableFlagIfHidden(false);
        Assert.That(g.C.Enable, Is.True, "hidden: SetEnableFlagIfHidden does nothing");

        var h = New();
        h.Camera = false;
        h.C.Close();
        Assert.That(h.Restores, Is.Empty, "no camera: no restore");
    }

    /// <summary>UIBeautyShopDialog::vfunc_15 (@0x1418c41d0): the camera dialog enabled while no edit item drag is on.</summary>
    [Test]
    public void TheBeautyShopFrameGatesTheCameraDialog()
    {
        var got = new List<bool>();
        var shop = new BeautyShopDialogController { CameraEnable = got.Add };
        shop.Tick();
        Assert.That(got, Is.Empty, "no Customize: vfunc_15 returns first");
        shop.Customize = new DragCustomize { Drag = true };
        shop.Tick();
        ((DragCustomize)shop.Customize).Drag = false;
        shop.Tick();
        shop.Closing = true;
        shop.Tick();
        Assert.That(got, Is.EqualTo(new[] { false, true }), "!IsDragging each shown frame");
    }

    sealed class DragCustomize : IBeautyCustomize
    {
        public bool Drag;
        public bool IsDragging => Drag;
        public int EditItemId => 0;
        public bool HasChanges => false;
        public bool HasStyleChanges => false;
        public bool IsEditItemAdded => false;
        public bool IsEditItemColorChanged => false;
        public void UpdateEditItems() { }
        public bool CommitSlot(int slot) => false;
        public void RestoreSlot(int slot) { }
    }
}

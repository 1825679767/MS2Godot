using Ms2.Avm2;
using Ms2.Ui.Guide;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

public partial class InventoryTests
{
    sealed class AlignWorld : GuideWorld
    {
        public int Mode = -1;
        public override void SetInventoryTutorial(int mode) => Mode = mode;
    }

    /// <summary>CGuideActionEquipWeaponTutorial vfunc_3 / vfunc_4 (guideaction.cpp:1078-1090): SetAlignMode(m_isUse) on start,
    /// SetAlignMode(0) on stop, the isUse value as read (not a bool).</summary>
    [Test]
    public void EquipWeaponTutorialSetsTheInventoryAlignMode()
    {
        var w = new AlignWorld();
        var g = new GuideManager(w);
        var a = new EquipWeaponTutorialAction();
        a.Load(System.Xml.Linq.XElement.Parse("<action isUse=\"2\" />"));
        a.Start(g);
        Assert.That(w.Mode, Is.EqualTo(2), "start: SetAlignMode(m_isUse)");
        a.Stop(g);
        Assert.That(w.Mode, Is.EqualTo(0), "stop: SetAlignMode(0)");
    }

    /// <summary>Drags the bag by its drag bar (MOUSE_DOWN on m_dragBar is InventoryDialog.onStartDrag) 100 px left and lets go;
    /// the bag's x after it.</summary>
    internal static double DragLeft(UiHost h)
    {
        var p = h.Player;
        var bar = (Ms2.Avm2.Flash.AsDisplayObject)h.Child("m_dragBar");
        var b = bar.GetBounds(bar);
        var (gx, gy) = bar.LocalToGlobal(b.X + b.W / 2, b.Y + b.H / 2);
        p.MouseMove(gx, gy);
        p.MouseButton(true);
        p.Tick();
        for (int i = 1; i <= 10; i++) { p.MouseMove(gx - 10 * i, gy); p.Tick(); }
        p.MouseButton(false);
        p.Tick();
        return Rt.ToNumber(h.Get(h.Entity, "x"));
    }

    /// <summary>
    /// UIInventoryDialog::vfunc_43 (uiinventorydialog.cpp:564-576): with s_nAlignMode set the bag sits right of centre,
    /// vfunc_2(4 = CENTERRIGHT, -200, 0), and its drag is off (Window.setCanDrag(false): onStartDrag returns at once); with 0
    /// it is UIDialog's place, the movie's own alignment (Dialog.alignment, ALIGN_CENTER) for a bag not placed from its file.
    /// </summary>
    [Test, GameData]
    public void TutorialAlignModePlacesTheBagRightOfCentreWithoutDrag()
    {
        var (h, c, _) = Load();
        double sw = h.Player.StageW, sh = h.Player.StageH;
        int w = (int)Rt.ToNumber(h.Get(h.Entity, "width")), ht = (int)Rt.ToNumber(h.Get(h.Entity, "height"));
        Assert.That(w, Is.GreaterThan(0), "the bag has a width");

        c.Layout(sw, sh);
        double cx = Rt.ToNumber(h.Get(h.Entity, "x")), cy = Rt.ToNumber(h.Get(h.Entity, "y"));
        Assert.That(cx, Is.EqualTo((sw - w) * 0.5).Within(1), "mode 0, no settings file: ALIGN_CENTER (the movie's Align)");
        Assert.That(DragLeft(h), Is.LessThan(cx), "mode 0: the bag drags");

        c.AlignMode = () => 1;
        c.Layout(sw, sh);
        double rx = Rt.ToNumber(h.Get(h.Entity, "x"));
        Assert.That(rx, Is.EqualTo((int)sw - w - 200), "CENTERRIGHT, -200");
        Assert.That(Rt.ToNumber(h.Get(h.Entity, "y")), Is.EqualTo((int)((sh - ht) * 0.5f)), "CENTERRIGHT's middle");
        Assert.That(rx, Is.GreaterThan(cx), "right of the centred place");
        Assert.That(DragLeft(h), Is.EqualTo(rx), "FUN_141923710(0): SetCanDrag(0), the drag bar does not move the bag");
        Assert.That(h.RT.Errors, Is.Empty);

        c.AlignMode = () => 0;
        c.Layout(sw, sh);
        Assert.That(Rt.ToNumber(h.Get(h.Entity, "x")), Is.EqualTo(cx), "mode 0 again: UIDialog's place");
        Assert.That(Rt.ToNumber(h.Get(h.Entity, "y")), Is.EqualTo(cy));
    }
}

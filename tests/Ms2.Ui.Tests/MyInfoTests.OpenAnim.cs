using Ms2.Avm2;
using Ms2.Ui.Guide;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

public partial class MyInfoTests
{
    sealed class OpenAnimWorld : GuideWorld
    {
        public int Flag = -1;
        public override void SetUseOpenAnim(int n) => Flag = n;
    }

    /// <summary>CGuideActionEquipWeaponTutorial vfunc_3 / vfunc_4 (guideaction.cpp:1078-1090): SetUseOpenAnim(m_isUse) on start,
    /// SetUseOpenAnim(0) on stop, the isUse value as read.</summary>
    [Test]
    public void EquipWeaponTutorialSetsTheMyInfoOpenAnimFlag()
    {
        var w = new OpenAnimWorld();
        var g = new GuideManager(w);
        var a = new EquipWeaponTutorialAction();
        a.Load(System.Xml.Linq.XElement.Parse("<action isUse=\"2\" />"));
        a.Start(g);
        Assert.That(w.Flag, Is.EqualTo(2), "start: SetUseOpenAnim(m_isUse)");
        a.Stop(g);
        Assert.That(w.Flag, Is.EqualTo(0), "stop: SetUseOpenAnim(0)");
    }

    /// <summary>Drags the window by its drag bar 100 px left and lets go; the window's x after it.</summary>
    static double DragLeft(Ms2.Ui.UiHost h)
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
    /// UIMyInfoDialog::vfunc_43 (@0x141a58be0, uimyinfodialog.cpp:280-293): with s_nUseOpenAnim set the window goes left of
    /// centre, vfunc_2(3 = left middle, 200, 0), and its drag is off (Window.setCanDrag(false)); cleared, it is UIDialog's place
    /// again. The other player's window (UIPCInfoDialog) runs UIDialog::vfunc_43 whatever the flag.
    /// </summary>
    [Test, GameData]
    public void OpenAnimFlagPlacesTheWindowLeftOfCentreWithoutDrag()
    {
        int flag = 0;
        var (h, c, _, errors) = Load(x => x.UseOpenAnim = () => flag);
        double sw = h.Player.StageW, sh = h.Player.StageH;
        int ht = (int)Rt.ToNumber(h.Get(h.Entity, "height"));

        c.Layout(sw, sh);
        double nx = Rt.ToNumber(h.Get(h.Entity, "x")), ny = Rt.ToNumber(h.Get(h.Entity, "y"));
        Assert.That(nx, Is.Not.EqualTo(200), "flag 0: UIDialog's place, not the tutorial one");

        flag = 1;
        c.Layout(sw, sh);
        Assert.That(Rt.ToNumber(h.Get(h.Entity, "x")), Is.EqualTo(200), "left middle, +200");
        Assert.That(Rt.ToNumber(h.Get(h.Entity, "y")), Is.EqualTo((int)((sh - ht) * 0.5f)), "left middle's centre line");
        Assert.That(DragLeft(h), Is.EqualTo(200), "FUN_141923710(0): SetCanDrag(0), the drag bar does not move the window");
        Assert.That(errors, Is.Empty);

        flag = 0;
        c.Layout(sw, sh);
        Assert.That(Rt.ToNumber(h.Get(h.Entity, "x")), Is.EqualTo(nx), "cleared: UIDialog's place again");
        Assert.That(Rt.ToNumber(h.Get(h.Entity, "y")), Is.EqualTo(ny));
    }

    [Test, GameData]
    public void OpenAnimFlagLeavesTheOtherPlayersWindowAlone()
    {
        var (h, c, _, _) = Load(x => x.UseOpenAnim = () => 1, me => new MyInfoController
        {
            PcInfoDialog = true, Record = () => me.ToPcInfo(0), StatPoints = me.StatPoints, UseOpenAnim = () => 1,
        });
        c.Layout(h.Player.StageW, h.Player.StageH);
        Assert.That(Rt.ToNumber(h.Get(h.Entity, "x")), Is.Not.EqualTo(200), "UIPCInfoDialog does not read the flag");
    }
}

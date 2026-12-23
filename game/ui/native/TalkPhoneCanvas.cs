using System;
using Godot;
using Ms2.Ui.Hud;
using Ms2.Ui.Phone;

namespace Ms2Godot.Ui.Native;

/// <summary>
/// Draws the phone's npc talk: the portraits and the fades of the PC window (<see cref="TalkScenery"/>) at the places they have
/// there, in front of them the window with its areas (<see cref="PhoneCanvas"/>). The canvas counts in the screen's pixels and the
/// scenery in the original stage's units, so its layers stand in two that turn the one into the other.
/// </summary>
public sealed partial class TalkPhoneCanvas : PhoneCanvas
{
    static readonly StringName NodeName = "TalkPhoneCanvas";

    readonly TalkPhoneHost host;
    readonly TalkPhoneWindow talk;
    readonly TalkScenery scenery;
    readonly BagSlotLook look = new();
    readonly StyleBoxFlat dot = Dot(new Color(1, 1, 1, 0.4f)), dotOn = Dot(PhoneArt.Rgb(PhoneKit.Yellow));
    readonly DrawLayer[] units = new DrawLayer[2];
    DrawLayer ground, dots;

    /// <param name="stage">The talk movie's art, with what <see cref="TalkScenery.Ask"/> asks for.</param>
    public TalkPhoneCanvas(TalkPhoneHost host, UiAssets assets, PhoneArt art, NativeWindowArt stage, PhoneInk ink, Func<string, Texture2D> image, Action<string> missing)
        : base(TalkCanvas.Movie, host, assets, art, ink, image, missing)
    {
        (this.host, talk) = (host, host.Talk);
        Name = NodeName;
        scenery = new TalkScenery(talk.Stage, stage.Pictures, image, NewLayer, () => units[0]);
    }

    static StyleBoxFlat Dot(Color c)
    {
        var b = new StyleBoxFlat { BgColor = c, AntiAliasing = true, CornerDetail = 12 };
        b.SetCornerRadiusAll(1000);
        return b;
    }

    protected override Rid Ground => ground.Id;

    protected override void Make()
    {
        units[0] = NewLayer();
        scenery.MakeFade();
        scenery.MakePortraits();
        ground = NewLayer();
        base.Make();
        dots = NewLayer(inside: ground);
        units[1] = NewLayer();
        scenery.MakeFirework(units[1]);
    }

    public override void _Notification(int what)
    {
        base._Notification(what);
        if (what != NotificationPredelete) return;
        dot?.Dispose();
        dotOn?.Dispose();
    }

    protected override BagSlotLook LookOf(PhoneArea area, PhonePart part)
    {
        if (part.Binding == null) return null;
        host.ReadItem(part.Binding, look);
        return look;
    }

    /// <summary>The screen's pixels in a unit of the scenery.</summary>
    double Unit => talk.M.Screen.Width / talk.Stage.ScreenWidth;

    protected override void Fill()
    {
        var d = talk.Stage.TakeDirty();
        scenery.Draw(d);
        if ((d & (TalkDirty.Motion | TalkDirty.Page)) != 0) Pose();
        bool words = talk.Words.Dirty;
        base.Fill();
        if (words) DrawDots();
    }

    void Pose()
    {
        double k = Unit;
        var units = new Transform2D(new Vector2((float)k, 0), new Vector2(0, (float)k), new Vector2((float)(-talk.Stage.ScreenX * k), (float)(-talk.Stage.ScreenY * k)));
        foreach (var l in this.units) RenderingServer.CanvasItemSetTransform(l.Id, units);
        // the window comes from below as the original's bar does
        TalkScenery.Place(ground, 0, Math.Round(talk.Stage.LowerShift * k), talk.Stage.LowerAlpha);
        scenery.Pose();
    }

    void DrawDots()
    {
        dots.Clear();
        if (talk.Words.Hidden) return;
        for (int i = 0; i < talk.Stage.PageCount && talk.Words.Find(TalkPhoneWindow.PageDot(i)) is { } p; i++)
            (i == talk.Stage.PageAt ? dotOn : dot).Draw(dots.Id, new Rect2(p.Box.X, p.Box.Y, p.Box.W, p.Box.H));
    }
}

using Godot;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui.Native;

/// <summary>The members as bars, for the compact panel of a phone: the upper and the lower end of the row's own health bar, its
/// medal and its marks made smaller, and the name where it is needed.</summary>
public sealed partial class PartyCanvas
{
    /// <summary>The marks at the bar's end stand this far from each other and from the end; the name from the bar's start.</summary>
    const float MarkGap = 2, NameGap = 5, MarkScale = 0.6f;
    const float RowHigh = 35, MedalX = 7.5f, MedalY = -0.5f;
    /// <summary>Where the row's own marks stand.</summary>
    static readonly Rect2 TombBox = new(214, 4, 24, 27), ReadyBox = new(225.8f, 3, 19, 16), SleepBox = new(225, 3, 20, 24);
    static readonly Color OfflineName = new(0.72f, 0.72f, 0.72f);

    /// <summary>What a row has more as a bar.</summary>
    sealed class BarLook
    {
        public DrawLayer Root, Upper, Lower, UpperHp, LowerHp, Medal, Name, Marks;
        public Rid UpperCut, LowerCut;

        public void Hp(float wide)
        {
            float half = (float)NativeParty.BarHeight / 2;
            RenderingServer.CanvasItemSetCustomRect(UpperCut, true, new Rect2(HpX, 0, wide, half));
            RenderingServer.CanvasItemSetCustomRect(LowerCut, true, new Rect2(HpX, RowHigh - half, wide, half));
        }
    }

    static Transform2D Moved(float scale, Vector2 to) => new(new Vector2(scale, 0), new Vector2(0, scale), to);

    BarLook NewBar(Look look)
    {
        var root = NewLayer(look.Root);
        var b = new BarLook { Root = root, Upper = NewLayer(root), Lower = NewLayer(root) };
        (b.UpperHp, b.LowerHp) = (NewLayer(b.Upper), NewLayer(b.Lower));
        (b.Medal, b.Name, b.Marks) = (NewLayer(root), NewLayer(root), NewLayer(root));
        float half = (float)NativeParty.BarHeight / 2;
        var back = Only(pics, Member, Back);
        back.Draw(b.Upper.Cut(new Rect2(0, 0, 300, half)), Vector2.Zero);
        back.Draw(b.Lower.Cut(new Rect2(0, RowHigh - half, 300, half)), Vector2.Zero);
        var bar = Bar(pics);
        bar.Draw(b.UpperCut = b.UpperHp.Cut(default), Vector2.Zero);
        bar.Draw(b.LowerCut = b.LowerHp.Cut(default), Vector2.Zero);
        RenderingServer.CanvasItemSetTransform(b.Marks.Id, Moved(MarkScale, Vector2.Zero));
        return b;
    }

    /// <summary>A member's row, or its bar.</summary>
    void DrawAs(Look look, NativeParty.Row row)
    {
        bool bar = party.Bars;
        RenderingServer.CanvasItemSetVisible(look.Root.Id, party.MembersShown);
        if (bar) look.Bar ??= NewBar(look);
        RenderingServer.CanvasItemSetVisible(look.Back.Id, !bar);
        RenderingServer.CanvasItemSetVisible(look.Front.Id, !bar);
        if (look.Bar != null) RenderingServer.CanvasItemSetVisible(look.Bar.Root.Id, bar);
        var camera = Transform2D.Identity;
        if (!bar) { RenderingServer.CanvasItemSetTransform(look.Sleep.Id, camera); DrawBody(look, row.Member); }
        else
        {
            DrawBar(look, row);
            var box = party.PlaceOf(row.Camera);
            const float scale = (float)NativeParty.BarCameraScale;
            camera = Moved(scale, At(box.X - row.X, box.Y - row.Y) - scale * (pics.PlaceOf(Member, CameraIcon) ?? Vector2.Zero));
        }
        RenderingServer.CanvasItemSetTransform(look.Camera.Layer.Id, camera);
    }

    void DrawBar(Look look, NativeParty.Row row)
    {
        var (b, m) = (look.Bar, row.Member);
        bool narrow = party.Narrow;
        float x = (float)party.BarLeft, wide = (float)party.BarWide,
            scale = wide / (float)NativeParty.BarWidth, high = (float)NativeParty.BarHeight;
        var place = new Transform2D(new Vector2(scale, 0), new Vector2(0, 1), new Vector2(x - (float)NativeParty.BarX * scale, 0));
        RenderingServer.CanvasItemSetTransform(b.Upper.Id, place);
        RenderingServer.CanvasItemSetTransform(b.Lower.Id, place with { Origin = place.Origin + new Vector2(0, high - RowHigh) });
        b.Hp(Math.Max(HpLeast, (float)(HpWidth * m.HpShare)));
        RenderingServer.CanvasItemSetVisible(look.Hp.Id, false);
        RenderingServer.CanvasItemSetVisible(b.UpperHp.Id, !m.Offline);
        RenderingServer.CanvasItemSetVisible(b.LowerHp.Id, !m.Offline);

        RenderingServer.CanvasItemSetTransform(b.Medal.Id, Moved((float)NativeParty.MedalScale, new Vector2(narrow ? 0 : MedalX, MedalY)));
        b.Medal.Clear();
        DrawMedal(b.Medal, m);
        if (m.Chief) DrawPicture(b.Medal, Only(pics, Member, Chief), Vector2.Zero);

        float end = x + wide - MarkGap;
        if (narrow && m.Observe is 1 or 2) end = (float)(party.PlaceOf(row.Camera).X - row.X) - MarkGap;
        b.Marks.Clear();
        if (m.Ready is 1 or 2 or 3) DrawPicture(b.Marks, ReadyMark(m), NextMark(ReadyBox, ref end));
        if (m.Tomb is 1 or 2) DrawPicture(b.Marks, TombMark(m), NextMark(TombBox, ref end));
        look.Sleep.Clear();
        look.Sleeps = m.State == 2;
        if (look.Sleeps)
        {
            RenderingServer.CanvasItemSetTransform(look.Sleep.Id, Moved(MarkScale, MarkScale * NextMark(SleepBox, ref end)));
            sleep.Draw(look.Sleep, sleepAt);
        }

        b.Name.Clear();
        if (!party.Named(row)) return;
        float left = x + NameGap, tall = nameText.Rect.Size.Y;
        DrawTextWithin(b.Name, nameText, m.Name, new Vector2(left, (high - tall) / 2) - nameText.Rect.Position, end - left, m.Offline ? OfflineName : null);
    }

    /// <summary>How far a mark is moved from its place in the row, both in the marks' own scale, to stand before <paramref name="end"/>.</summary>
    static Vector2 NextMark(Rect2 mark, ref float end)
    {
        end -= mark.Size.X * MarkScale;
        var to = new Vector2(end, ((float)NativeParty.BarHeight - mark.Size.Y * MarkScale) / 2) / MarkScale - mark.Position;
        end -= MarkGap;
        return to;
    }
}

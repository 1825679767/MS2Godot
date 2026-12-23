using Godot;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui.Native;

/// <summary>A clip that plays once from its first frame and then stays as it ends.</summary>
sealed class TalkClip(DrawLayer layer, string symbol, int times = 1)
{
    public readonly DrawLayer Layer = layer;
    public readonly string Symbol = symbol;
    /// <summary>The movie has it this many times in one place: it shines brighter.</summary>
    public readonly int Times = times;
    public int Frame = -1;

    /// <summary>The frame of a clip its parent places at a frame of its own: it moves on in that same step, so only one that is
    /// there from the parent's start shows its first frame. Negative before it is there.</summary>
    public static double Age(double parent, double from) => parent < from ? -1 : from > 0 ? parent - from + 1 : parent;

    public void Play(NativePictures pics, double at)
    {
        int f = at < 0 ? -1 : (int)Math.Min(at, pics.Timeline(Symbol).Frames - 1);
        if (f == Frame) return;
        Frame = f;
        Layer.Clear();
        if (f >= 0) for (int i = 0; i < Times; i++) DrawAll(Layer, pics.Get(Symbol, f));
    }

    /// <summary>All of a picture into a layer that adds.</summary>
    public static void DrawAll(DrawLayer l, NativePicture p)
    {
        p.Draw(l.Id, Vector2.Zero, Colors.White, false);
        if (p.HasAdd) p.Draw(l.Id, Vector2.Zero, Colors.White, true);
    }
}

/// <summary>
/// What stands behind and over the npc talk on the whole screen, whichever window shows its page: the fade, the portraits with the
/// picture between them, and the firework. Places are the original stage's units.
/// </summary>
sealed class TalkScenery
{
    const string Body = "talk_entity_body", Mask = "UITalkCinematic_screeneffect_";
    const string BurstA = "export_effect_particle5", BurstB = "export_effect_particle2", BurstC = "UiFireWorks_B";
    /// <summary>The frame at which the picture's frame has come to rest.</summary>
    const int PlateIn = 10;

    /// <summary>The firework's bursts from the back to the front, and the frame each starts at.</summary>
    static readonly (string Symbol, int From, double X, double Y, double ScaleX, double ScaleY)[] Bursts =
    {
        (BurstC, 30, 1431, 232, 2.344, 2.344), (BurstA, 30, 363, 418, -2.031, 2.031), (BurstA, 15, 1560, 28, -2.187, 2.188), (BurstB, 15, 500, 298, 1.875, 1.875),
        (BurstA, 0, 571, 0, 2.344, 2.344), (BurstB, 0, 1400, 430, 1.875, 1.875), (BurstC, 0, -40, 148, 2.656, 2.656),
    };

    public delegate DrawLayer LayerMaker(bool additive, DrawLayer inside);

    readonly TalkStage win;
    readonly NativePictures pics;
    readonly Func<string, Texture2D> image;
    readonly LayerMaker layer;
    readonly Func<DrawLayer> inside;
    readonly string plateClass;
    readonly DrawLayer[] faces = new DrawLayer[2];
    readonly ColorMapState[] grey = { new(), new() };
    readonly double[] greyed = { 1, 1 };
    readonly TalkClip[] bursts = new TalkClip[Bursts.Length];
    DrawLayer fade, plate, firework;
    string maskDrawn;

    /// <param name="inside">The layer whose units are the stage's; null when the canvas has them.</param>
    public TalkScenery(TalkStage win, NativePictures pics, Func<string, Texture2D> image, LayerMaker layer, Func<DrawLayer> inside = null)
    {
        (this.win, this.pics, this.image, this.layer, this.inside) = (win, pics, image, layer, inside);
        plateClass = PlateOf(pics);
    }

    static string PlateOf(NativePictures p) => p.ClassOf(p.ClassOf(Body, "m_container"), "m_imagePlate");

    /// <summary>Everything it can show, prepared before the talk is first opened.</summary>
    public static void Ask(NativePictures p)
    {
        p.Get(PlateOf(p), PlateIn);
        foreach (string s in new[] { "mask_black", "mask_white" }) p.Get(Mask + s);
        foreach (string s in new[] { BurstA, BurstB, BurstC })
            for (int f = p.Timeline(s).Frames - 1; f >= 0; f--) p.Get(s, f);
    }

    static Vector2 At(double x, double y) => new((float)x, (float)y);

    public static void Place(DrawLayer l, double x, double y, double alpha = 1, double scaleX = 1, double? scaleY = null)
    {
        RenderingServer.CanvasItemSetTransform(l.Id, new Transform2D(new Vector2((float)scaleX, 0), new Vector2(0, (float)(scaleY ?? scaleX)), At(x, y)));
        Fade(l, alpha);
    }

    public static void Fade(DrawLayer l, double alpha)
    {
        RenderingServer.CanvasItemSetVisible(l.Id, alpha > 0);
        RenderingServer.CanvasItemSetModulate(l.Id, new Color(1, 1, 1, (float)alpha));
    }

    // ---- layers, made from the back to the front with the window's own between them

    public void MakeFade() => fade = layer(false, inside?.Invoke());

    public void MakePortraits()
    {
        faces[0] = layer(false, inside?.Invoke());
        faces[1] = layer(false, inside?.Invoke());
        plate = layer(false, inside?.Invoke());
    }

    /// <param name="over">The layer it is in, over what the window has made since; without one the scenery's own.</param>
    public void MakeFirework(DrawLayer over = null)
    {
        firework = layer(false, over ?? inside?.Invoke());
        Place(firework, 90, 110);
        for (int i = 0; i < bursts.Length; i++)
        {
            var b = Bursts[i];
            Place((bursts[i] = new TalkClip(layer(true, firework), b.Symbol)).Layer, b.X, b.Y, 1, b.ScaleX, b.ScaleY);
        }
    }

    // ---- drawing

    public void Draw(TalkDirty what)
    {
        if ((what & TalkDirty.Faces) != 0) { DrawFace(faces[0], win.Left); DrawFace(faces[1], win.Right); }
        if ((what & TalkDirty.Plate) != 0) DrawPlate();
        if ((what & TalkDirty.Fade) != 0) DrawMask();
    }

    void DrawFace(DrawLayer l, TalkStage.Face face)
    {
        l.Clear();
        if (face.Shown) DrawImage(l, face.Picture, Vector2.Zero);
    }

    void DrawImage(DrawLayer l, string path, Vector2 at, Vector2? size = null)
    {
        if (image(path) is not { } tex) return;
        l.Pages.Add(tex);
        RenderingServer.CanvasItemAddTextureRect(l.Id, new Rect2(at, size ?? tex.GetSize()), tex.GetRid());
    }

    void DrawPlate()
    {
        plate.Clear();
        if (win.PlateImage == null) return;
        DrawImage(plate, win.PlateImage, At(69, 53), new Vector2(480, 335));   // the size the original gives any picture
        pics.Get(plateClass, PlateIn).Draw(plate.Id, Vector2.Zero, Colors.White, false);
    }

    void DrawMask()
    {
        if (win.FadeMask != maskDrawn)
        {
            fade.Clear();
            if ((maskDrawn = win.FadeMask) != null && pics.Has(Mask + maskDrawn)) pics.Get(Mask + maskDrawn).Draw(fade.Id, Vector2.Zero, Colors.White, false);
        }
        // one pixel over the screen's right and lower edge: the picture's own last pixels are clear
        double more = 1 / win.Scale;
        RenderingServer.CanvasItemSetTransform(fade.Id, new Transform2D(new Vector2((float)((win.ScreenWidth + more) / TalkStage.Width), 0),
            new Vector2(0, (float)((win.ScreenHeight + more) / TalkStage.Height)), At(win.ScreenX, win.ScreenY)));
    }

    // ---- what moves

    public void Pose()
    {
        Fade(fade, win.FadeAlpha);
        Place(faces[0], 100 + win.Left.Shift, 121, win.Left.Alpha);
        Place(faces[1], 1060 + win.Right.Shift, 121, win.Right.Alpha);
        Colour(0, win.Left.Colour);
        Colour(1, win.Right.Colour);
        Place(plate, 651, 300, win.PlateAlpha);
        for (int i = 0; i < bursts.Length; i++) bursts[i].Play(pics, TalkClip.Age(win.FireworkFrame, Bursts[i].From));
    }

    void Colour(int face, double share)
    {
        if (greyed[face] == share) return;
        greyed[face] = share;
        Material map = null;
        if (share < 1)
        {
            grey[face].Set(ColorMap.Saturation((float)share));
            map = grey[face].Material(0);
        }
        RenderingServer.CanvasItemSetMaterial(faces[face].Id, map?.GetRid() ?? default);
    }
}

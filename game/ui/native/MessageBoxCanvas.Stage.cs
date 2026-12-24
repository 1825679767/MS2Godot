using Godot;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui.Native;

/// <summary>
/// The scene of the quit question: a band of light over the whole width, the figure that stands on it and looks where the pointer is,
/// and the lights at its beginning and end. The original's timeline is followed; each of its pictures is drawn once into a layer and
/// only that layer moves. The two particle clips the timeline names are empty in the original's file.
/// </summary>
public sealed partial class MessageBoxCanvas
{
    const string StageSymbol = "msgbox_imageYesNo", StageButton = "btn_imageYesNo", StageContents = "m_contents", Figure = "m_npc";
    /// <summary>The timeline: the scene stands from this frame on, and ends in the frames that follow.</summary>
    const int StageStands = 119, StageEnds = 120, StageGone = 134;
    /// <summary>The figure's frames while nothing is pointed at, for the button that stays and for the one that leaves.</summary>
    const int Looks = 0, LooksBack = 10, LooksOut = 20;
    /// <summary>Where the box begins in the scene.</summary>
    const double StageLeft = 448;
    /// <summary>The rows of the band's picture that a longer text makes higher: under the round field behind the figure, which is part of
    /// the picture, and over the band's lower edge.</summary>
    const float BandFrom = 300, BandTo = 440;
    const double LongestStep = 0.05;

    NativePictures.Placed[] scene = [];
    DrawLayer[] sceneLayers = [];
    NativePictures.Placed contents, dark;
    SheetNode sheet;
    int figure = -1, figureFrame, stageFrame;
    double stageTime;
    bool ending;

    static NativePicture StageTexts(NativePictures p) =>
        p.Part(StageSymbol, "texts", static (n, _) => n == Text, 0, Transform2D.Identity, within: StageContents, outer: StageStands);

    static void AskStage(NativePictures p)
    {
        foreach (var c in p.PlacedIn(StageSymbol))
            if (c.Name == Figure) foreach (int f in new[] { Looks, LooksBack, LooksOut }) p.Get(c.Symbol, f);
            else if (c.Name != StageContents) p.Get(c.Symbol);
        foreach (var c in p.PlacedIn(Sheet)) p.Get(c.Symbol);
    }

    void MakeStage()
    {
        var all = pics.PlacedIn(StageSymbol);
        contents = Array.Find(all, c => c.Name == StageContents);
        dark = pics.PlacedIn(Sheet) is [var picture, ..] ? picture : null;
        scene = Array.FindAll(all, c => c != contents);
        figure = Array.FindIndex(scene, c => c.Name == Figure);
        sceneLayers = Array.ConvertAll(scene, c => NewLayer(c.Add));
    }

    bool StagePlays => shown != null && shown == win.Box && win.Layout is { Staged: true } && (stageFrame < StageStands || win.Closing && stageFrame < StageGone);

    /// <summary>Another box: the scene begins, or leaves nothing behind.</summary>
    void StartStage()
    {
        foreach (var l in sceneLayers) l.Clear();
        (stageTime, stageFrame, figureFrame, ending) = (0, host.Pace > 0 ? 0 : StageStands, -1, false);
        if (win.Layout.Staged) PlaceStage();
        else { FadeContents(1); Darken(); }
    }

    void DrawStage()
    {
        for (int i = 0; i < scene.Length; i++)
        {
            if (i == figure) continue;
            sceneLayers[i].Clear();
            if (i == 0) DrawBand(sceneLayers[i], pics.Get(scene[i].Symbol), Grown);
            else TalkClip.DrawAll(sceneLayers[i], pics.Get(scene[i].Symbol));
        }
        PlaceStage();
    }

    /// <summary>How much higher the box is than the original's.</summary>
    float Grown => win.Laid == null ? 0 : (float)(win.Laid.Height - win.Layout.Height);

    static void DrawBand(DrawLayer l, NativePicture p, float grown)
    {
        foreach (var q in p.Quads)
        {
            float by = q.Src.Size.Y / q.Dst.Size.Y;
            foreach (var (from, to, at, high) in new[] { (0, BandFrom, 0, BandFrom), (BandFrom, BandTo, BandFrom, BandTo - BandFrom + grown), (BandTo, q.Dst.Size.Y, BandTo + grown, q.Dst.Size.Y - BandTo) })
                q.Tex.DrawRectRegion(l.Id, new Rect2(q.Dst.Position + new Vector2(0, at), q.Dst.Size.X, high), new Rect2(q.Src.Position + new Vector2(0, from * by), q.Src.Size.X, (to - from) * by), q.Mul);
        }
    }

    void TurnFigure(bool all)
    {
        if (figure < 0) return;
        int f = win.Hover.Part != BoxSpot.Button ? Looks : win.Hover.Index == 0 ? LooksOut : LooksBack;
        if (f == figureFrame && !all) return;
        figureFrame = f;
        sceneLayers[figure].Clear();
        DrawPicture(sceneLayers[figure], pics.Get(scene[figure].Symbol, f), Vector2.Zero);
    }

    void PlayStage(double delta)
    {
        if (win.Closing && !ending) (ending, stageTime) = (true, StageEnds / Fps);
        stageTime += Math.Min(delta, LongestStep) * Math.Max(1, host.Pace);
        int f = Math.Min((int)(stageTime * Fps + 1e-6), ending ? StageGone : StageStands);
        if (f == stageFrame) return;
        stageFrame = f;
        PlaceStage();
    }

    void PlaceStage()
    {
        // the lights of the end would still be bright when the box is taken away
        float last = Math.Clamp((StageGone - stageFrame) / 4f, 0, 1);
        for (int i = 0; i < scene.Length; i++)
        {
            var (xf, alpha) = scene[i].At(stageFrame);
            if (scene[i].Add) alpha *= last;
            // the light that lies over the whole band, the one that is placed on its side, grows with the band
            if (scene[i].Add && Math.Abs(xf.X.X) < 0.01f && Grown > 0)
            {
                var covers = xf * pics.Get(scene[i].Symbol).Bounds;
                xf = xf.Translated(new Vector2(0, -covers.Position.Y)).Scaled(new Vector2(1, 1 + Grown / covers.Size.Y)).Translated(new Vector2(0, covers.Position.Y));
            }
            RenderingServer.CanvasItemSetTransform(sceneLayers[i].Id, xf.Translated(At(-StageLeft, win.Laid?.Down ?? 0)));
            TalkScenery.Fade(sceneLayers[i], alpha);
        }
        FadeContents(contents?.At(stageFrame).Alpha ?? 1);
        Darken();
    }

    /// <summary>The stage behind the scene becomes dark over the same frames in which the scene comes, and is light again at its end.
    /// The sheet is as large as the stage and stretches what is on it.</summary>
    void Darken()
    {
        if (sheet == null || !IsInstanceValid(sheet)) return;
        if (host.Dark is not { } to || dark == null) { sheet.Show(null); return; }
        sheet.Show(pics.Get(dark.Symbol));
        var stage = host.StageSize;
        var own = sheet.Bounds;
        var scale = At(to.Side / stage.Width, to.Side / stage.Height) / own.Size;
        sheet.Transform = new Transform2D(0, scale, 0, At(to.X / stage.Width, to.Y / stage.Height) - own.Position * scale);
        float left = Math.Clamp((StageGone - stageFrame) / (float)(StageGone - StageEnds), 0, 1);
        sheet.Modulate = new Color(1, 1, 1, dark.At(Math.Min(stageFrame, StageStands)).Alpha * left);
    }

    /// <summary>The text and the buttons of the scene come and go together.</summary>
    void FadeContents(double alpha)
    {
        TalkScenery.Fade(view, alpha);
        foreach (var b in buttons) TalkScenery.Fade(b.Layer, alpha);
    }
}

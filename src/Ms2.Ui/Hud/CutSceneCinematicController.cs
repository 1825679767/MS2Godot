using Ms2.Avm2.Flash;
using Ms2.Avm2;
using Ms2.Net.Packets;

namespace Ms2.Ui.Hud;

/// <summary>
/// UICutSceneCinematic (ms2/client/ms2/uicutscenecinematic.cpp, UI id 0x4e52, movie "uicutscenecinematic"): the C++ side of the
/// movie's CutSceneCinematic entity, on the generated route (the movie runs its own ActionScript; this class makes the calls the
/// client makes on it). The state and the timed lists are <see cref="CutSceneCinematic"/>; this runs its <see cref="ICinematicPane"/>
/// calls on the movie: setCinematic, setOpening, setIntro, setScript, hideScript, setSkip, setCaption and Close's hideScript,
/// hideDirect and "_out".
/// </summary>
public sealed class CutSceneCinematicController : UiController, ICinematicPane
{
    public override string Movie => "uicutscenecinematic";
    /// <summary>CutSceneCinematic's own method (the movie's CutSceneCinematic class).</summary>
    protected override string EntityMethod => "setCinematic";
    protected override bool IsDialog => false;                  // a UISwfEntity on layer 4
    public override int LoadLayer => CommonDepth.Cinematic;   // m_2c = 0x1c (uicutscenecinematic.cpp:120)
    public override string TypeName => "CutSceneCinematic";
    public override bool FullViewportOverlay => true;

    public readonly CutSceneCinematic State;

    /// <summary>DAT_143af62d4 / DAT_143af62d8, the client size, and GFxManager::GetMovieScale (vfunc_43 @0x141907b60).</summary>
    public int ClientWidth = 1280, ClientHeight = 720;
    public double MovieScale = 1;
    /// <summary>Reads the client size and the movie scale again at each layout, as vfunc_43 does; null keeps the three values above.</summary>
    public Func<(int Width, int Height, double MovieScale)> ClientSize;

    public CutSceneCinematicController(CutSceneCinematic state)
    {
        State = state;
        State.Pane = this;
    }

    object skipListenerOn;
    Func<object[], object> skipClick;

    /// <summary>
    /// OnLoadComplete (:~165): m_skip is found and its "click" (FUN_1422c2a70, asmovieclip.cpp:236) requests the skip, the mode
    /// in force is played again (setCinematic, setOpening or setIntro) and the skip prompt is set again. The client loads the movie
    /// once per OnLoadComplete; here the click listener is added once per entity object, because each Invoke wraps the delegate anew.
    /// </summary>
    public override void OnLoadComplete()
    {
        if (Host.Entity == null) return;
        if (Host.Child("m_skip") is { } skip && !ReferenceEquals(skipListenerOn, skip))
        {
            skipListenerOn = skip;
            Host.Invoke(skip, "addEventListener", "click", skipClick ??= _ => { State.RequestSkip(); return null; }, false, 0, false);
        }
        State.Replay();
    }

    /// <summary>vfunc_43 (@0x141907b60): align the entity (5, 1, 1), then setStageSize(client width, client height, movie scale).
    /// The skip prompt and, on a 2:1 or wider window, the background are then placed again (<see cref="FitSkip"/>,
    /// <see cref="FitBackground"/>).</summary>
    public override void Layout(double stageW, double stageH)
    {
        if (Host.Entity == null) return;
        if (ClientSize != null) (ClientWidth, ClientHeight, MovieScale) = ClientSize();
        Host.Align(Host.Entity, 5, 1, 1);
        var skip = Host.Child("m_skip") as AsDisplayObject;
        double skipShift = SkipShift(skip);
        Host.Invoke("setStageSize", ClientWidth, ClientHeight, MovieScale);
        FitSkip(skip, skipShift);
        FitBackground(stageW);
    }

    object skipOf;
    double skipAuthoredX;

    /// <summary>How far setSkip moved the prompt right of m_skipMovieDefault for a short key label (setSkip: x = default +
    /// 240 - label end). The first layout of a movie takes the default configUI set (1660, the prompt's authored x).</summary>
    double SkipShift(AsDisplayObject skip)
    {
        // the runtime keeps a whole Number as int (configUI's 1660)
        double def = Host.GetSlot(Host.Entity, "m_skipMovieDefault") switch { int i => i, uint u => u, double d => d, _ => double.NaN };
        if (skip == null || double.IsNaN(def)) return 0;
        if (!ReferenceEquals(skipOf, skip)) { skipOf = skip; skipAuthoredX = def; }
        return skip.x - def;
    }

    /// <summary>
    /// CutSceneCinematic.setStageSize's height branch (4:3, 16:10 and 2:1 or wider) adds 2 * m_offsetX to the prompt's x and
    /// keeps that as m_skipMovieDefault, from wherever the prompt was: every layout (each resize) moved it again, left off the
    /// screen at 4:3 and right off it at 2:1 or wider, where the first layout already put it past the right edge (m_offsetX
    /// is in stage pixels, the prompt's x in the movie's units). Here the prompt is placed from its authored x on each layout:
    /// below 2:1 where the movie's own first layout puts it, at 2:1 or wider as far from the screen's right edge as from the
    /// centred 16:10 area's right edge; setSkip's shift for the label is kept. An improvement over the original.
    /// </summary>
    void FitSkip(AsDisplayObject skip, double shift)
    {
        if (skip == null || skipOf == null || Host.Entity is not AsDisplayObject entity) return;
        double w = ClientWidth, h = ClientHeight, a3 = MovieScale;
        double offsetX = (w - h * 1.6) * 0.5 * a3;   // setStageSize l7, the movie's m_offsetX
        double x = skipAuthoredX;
        if (UltraWide) x += entity.scaleX == 0 ? 0 : offsetX / entity.scaleX;
        else if (!(h * 1.6 < w && h / w > 0.5)) x += offsetX * 2;
        Host.SetSlot(Host.Entity, "m_skipMovieDefault", x);
        Host.Set(skip, "x", x + shift);
    }

    bool UltraWide => ClientHeight * 1.6 < ClientWidth && (double)ClientHeight / ClientWidth <= 0.5;

    /// <summary>
    /// On a 2:1 or wider window setStageSize widens m_bgLayer to the stage with the CLIK scaleX getter (UIComponent: _width /
    /// _originalWidth) rather than the scale it just set: at 2560x1080 the background covered 181..1630 of the 2560 px and
    /// narrowed on every layout. Here it is laid over the whole stage width in its own units. An improvement over the original.
    /// </summary>
    void FitBackground(double stageW)
    {
        if (!UltraWide || Host.Child("m_bgLayer") is not AsDisplayObject bg || bg.Parent is not { } parent) return;
        var (left, _) = parent.GlobalToLocal(0, 0);
        var (right, _) = parent.GlobalToLocal(stageW, 0);
        Host.Set(bg, "x", left);
        Host.Set(bg, "width", right - left);
    }

    // ---- ICinematicPane ---------------------------------------------------------------------------------------------

    public bool Loaded => Host?.Entity != null;

    public void SetCinematic(int id, string text) { if (Host?.Entity != null) Host.Invoke(Host.Entity, "setCinematic", (uint)id, text); }
    public void SetOpening(string text, bool isOpening) { if (Host?.Entity != null) Host.Invoke(Host.Entity, "setOpening", text, isOpening); }
    public void SetIntro(string text) { if (Host?.Entity != null) Host.Invoke(Host.Entity, "setIntro", text); }
    public void SetScript(string name, string text, string illust, int align) { if (Host?.Entity != null) Host.Invoke(Host.Entity, "setScript", name, text, illust, align); }
    public void HideScript() { if (Host?.Entity != null) Host.Invoke("hideScript"); }

    /// <summary>FUN_1419080b0: hideScript, hideDirect, then gotoAndPlay("_out") on m_bgInstance and m_document (FUN_140cffa50).</summary>
    public void Close()
    {
        if (Host?.Entity == null) return;
        Host.Invoke("hideScript");
        Host.Invoke("hideDirect");
        foreach (var member in new[] { "m_bgInstance", "m_document" })
            if (Host.Child(member) is { } clip) Host.Invoke(clip, "gotoAndPlay", "_out");
    }

    public void SetSkip(bool on, string key, string label, bool skipVisible)
    {
        if (Host?.Entity == null) return;
        if (skipVisible && Host.Child("m_skip") is { } skip) Host.SetVisible(skip, true);
        Host.Invoke("setSkip", on, key, label);
    }

    public void SetSkipVisible(bool visible)
    {
        if (Host?.Entity != null && Host.Child("m_skip") is { } skip) Host.SetVisible(skip, visible);
    }

    /// <summary>OnPacketSetCaption (:727): the caption object (captionID 0, the type, the translated texts, the align, the offsets, the
    /// duration and the scale) goes to setCaption.</summary>
    public void SetCaption(CinematicPacket.Caption c, string text1, string text2)
    {
        if (Host?.Entity == null) return;
        var o = Host.Obj();
        Host.Set(o, "captionID", 0);
        Host.Set(o, "captionType", c.Type);
        Host.Set(o, "captionStr1", text1);
        Host.Set(o, "captionStr2", text2);
        Host.Set(o, "captionAlign", c.Align);
        Host.Set(o, "offsetRatioX", (double)c.OffsetX);
        Host.Set(o, "offsetRatioY", (double)c.OffsetY);
        Host.Set(o, "captionDuration", c.Duration);
        Host.Set(o, "captionScale", (double)c.Scale);
        Host.Invoke("setCaption", o);
    }
}

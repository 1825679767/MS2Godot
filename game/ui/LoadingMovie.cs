using Godot;
using Ms2.Ui;

namespace Ms2Godot.Ui;

/// <summary>
/// The loading screen run from its own movie (uiloadingprogress) with UILoadingProgress's C++ side
/// (<see cref="LoadingProgressController"/>), for the flow scenes. A <see cref="MovieDialog"/> sized to the window's pixel
/// size, as GFxMovie draws to the device. The screen lives at the tree root across a scene change (the lobby or the
/// HUD leaving, the next scene entering), so it holds the window-pixel scope itself while it is in the tree
/// (<see cref="ScreenMode.UseWindowPixels"/>): the leaving scene's scope ending does not turn the project's canvas_items
/// stretch back on under it. Before, the stretch came on when the old scene left and off when the new one entered, in
/// the same frame after this node's _Process had taken the stretched transform's inverse, so the frame drawn before the
/// new scene's long first build showed the screen shrunk to the top-left (1/1.436 of a 1920 x 1034 window). It is still
/// drawn through the inverse of the root's final transform, for a window whose canvas_items stretch is on before the screen
/// comes; not through the viewport stretch of the Linux full window, which scales the finished image (undoing it drew the
/// screen at 1024 / 1440 of the screen's height, in the top left of the picture).
/// A new window size or UI scale gives the movie its new stage (<see cref="MovieDialog.Relayout"/>).
/// </summary>
public partial class LoadingMovie : Node2D
{
    public readonly LoadingProgressController Controller = new();
    public MovieDialog Dialog { get; }
    readonly As3View view;
    readonly Ms2.Formats.Pack.PackSet packs;
    Vector2I window;
    readonly LoadingScreenState state = new();

    public LoadingMovie(UiAssets assets, Vector2I windowSize)
    {
        Name = "LoadingProgressMovie";
        if (!UiCode.Load(Settings.DataDir)) GD.PushWarning("UI code is not built for this data: the loading screen runs interpreted");
        var model = StreamerView.Model(new UiModel(GameTables.Shared(assets.Packs, assets.Language)));
        window = windowSize;
        packs = assets.Packs;
        Dialog = new MovieDialog(assets, Controller, model, window);
        AddChild(Dialog);
        view = Dialog.View;
        if (view != null) view.ImageLookup = Lookup;
        Controller.FadeInComplete += () =>
        {
            // a fade the screen's last use left running says nothing about this one: the new screen stays up until its own stop
            if (!state.FadeEnded()) return;
            if (view != null) view.MaxAdvanceDelta = 0;
            Closed?.Invoke();
        };
    }

    /// <summary>Between StartProgress and the movie's OnFadeInComplete.</summary>
    public bool Active => state.Active;

    /// <summary>The screen's own stop ended: its fade is over, it was stopped without one, or it was not up when it was stopped.</summary>
    public event System.Action Closed;

    /// <summary>Between StopProgress and OnFadeInComplete: the screen is fading out and the field under it is seen.</summary>
    public bool Stopping => state.Stopping;

    /// <summary>The last start's showMove: the screen is a server move's (Travel.ProgressMap).</summary>
    public bool ShowsMove { get; private set; }

    /// <summary>
    /// StartProgress (uiloadingprogress.cpp:85-111). <paramref name="picture"/> is the table's picture (GetLoadingImagePath,
    /// an entry of LoadingImageTable.ImageArchive), or null for none: the movie then shows <paramref name="screenShot"/>.
    /// <paramref name="mask"/> is the bgMask of the field being left (GetMaskImagePath, :281-289). The guide's device is
    /// GetInputDeviceName, read at each start (:106).
    /// </summary>
    public void Start(string picture, Texture2D screenShot, string tip, bool showGuide, bool showFrame, bool showMove = false, string mask = "")
    {
        state.Start();
        if (view != null) { view.MaxAdvanceDelta = 0; view.SetProcessUnhandledInput(true); }
        ScreenShot = picture == null ? screenShot : null;
        ShowsMove = showMove;
        Controller.StartProgress(new LoadingProgressController.StartInfo
        {
            FilePath = picture ?? "", MaskPath = mask ?? "", ShowGuideType = GameOptionHost.InputDeviceName(packs), Tip = tip ?? "", ShowGuide = showGuide ? 1 : 0, ShowFrame = showFrame, ShowMove = showMove ? 1 : 0,
        });
    }

    /// <summary>SetProgress (uiloadingprogress.cpp:140-146).</summary>
    public void Progress(int count, int total)
    {
        if (Active) Controller.SetProgress("", count, total);
    }

    /// <summary>StopProgress (uiloadingprogress.cpp:115-122): stopProgress(GetFadeOutFlag); the movie fades out (or not) and
    /// answers OnFadeInComplete. When fading out, waits for one clean drawn frame and caps per-frame delta so heavy
    /// load/settle frames never snap the reveal halfway faded on frame 1. A stop always lets go of the input lock
    /// (SetModifier1(0), :117, which asks nothing of the movie): with the screen not up it does so at once.</summary>
    public void Stop(bool fade)
    {
        switch (state.Stop(fade, out int ticket))
        {
            case LoadingScreenState.StopStep.NotUp:
                GD.Print("loading screen: stopped while it was not up");
                FieldMoveCover.Lower();
                Closed?.Invoke();
                break;
            case LoadingScreenState.StopStep.Now:
                if (view != null) view.MaxAdvanceDelta = 0;
                Controller.StopProgress(0);
                break;
            case LoadingScreenState.StopStep.Fade:
                if (view != null) view.MaxAdvanceDelta = LoadingProgressController.MaxRevealStepSeconds;
                StartFadeOutAfterFrame(ticket);
                break;
        }
    }

    /// <summary>A field move starts under this screen (<see cref="LoadingScreenState.CancelStop"/>).</summary>
    public void CancelStop()
    {
        state.CancelStop();
        if (!Stopping && view != null) view.MaxAdvanceDelta = 0;
    }

    async void StartFadeOutAfterFrame(int ticket)
    {
        if (IsInsideTree()) await DrawnFrame.Next(GetTree());
        if (!IsInstanceValid(this) || !IsInsideTree() || !state.FadeDue(ticket)) return;
        // the field under the fading screen takes the mouse too: the fading movie no longer covers the HUD or the field
        // (the client's movie keeps its hit shapes until the fade ends; ours lets the clicks through at once)
        if (view != null) view.SetProcessUnhandledInput(false);
        Controller.StopProgress(1);
    }

    /// <summary>
    /// The scene screenshot the movie shows when it gets no picture of its own (filePath ""): it loads
    /// "img://" + getID + ":screenShot", which UILoadingProgress::vfunc_25 (uiloadingprogress.cpp:215-232) binds to the
    /// screenshot's render texture.
    /// </summary>
    public Texture2D ScreenShot;

    Texture2D Lookup(string url) =>
        ScreenShot != null && string.Equals(url, "img://" + Dialog.Host.Id + ":screenShot", System.StringComparison.OrdinalIgnoreCase) ? ScreenShot : null;

    public LoadingMovie() { }

    System.Action endPixels;

    public override void _EnterTree()
    {
        endPixels = ScreenMode.UseWindowPixels(GetWindow());
        Fit();
    }

    public override void _ExitTree()
    {
        endPixels?.Invoke();
        endPixels = null;
    }

    public override void _Process(double delta) => Fit();

    void Fit()
    {
        var root = GetTree()?.Root;
        if (root == null || Dialog == null) return;
        // only a canvas_items stretch of the window's own size is undone here; the emulated content (the Linux full window,
        // ScreenMode.Emulated) is laid out at its own w x h, whether its image is stretched (viewport) or the canvas is drawn
        // at the screen's pixels (canvas items, Settings.UiNativeRes)
        Transform = ScreenMode.Emulated == null && root.ContentScaleMode == Window.ContentScaleModeEnum.CanvasItems
            ? root.GetFinalTransform().AffineInverse() : Transform2D.Identity;
        var size = ScreenMode.PixelSize(root);
        if (size == window && Dialog.Fits(size)) return;
        window = size;
        Dialog.Relayout(window);
    }
}

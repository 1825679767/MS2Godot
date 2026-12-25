using Godot;

namespace Ms2Godot.Ui;

/// <summary>
/// How the client scales its UI with the window. In the game scenes the client sets one viewport scale on every movie
/// (GFxManager::SetMoviesScale with FUN_141276490(window width, UI scale option)): 1 at 1920 and wider, otherwise
/// 2.0 - w/1920 above 1366, 2.1 - w/1920 above 1279, 2.2 - w/1920 above 1024 and 2.32 - w/1920 at 1024. A movie's stage
/// is the window times that factor and is drawn back into the window, so movies are drawn at 1 / factor
/// (0.698 for a 1280 x 720 window, stage 1835 x 1032). The dialogs place themselves on that stage and do not scale themselves.
/// </summary>
public static class UiScale
{
    public const float DesignWidth = 1920f;

    static float optionScale = 1f;
    static int extraScalePercent = Ms2.Formats.Options.GameOption.Interface.DefaultExperimentalScale;
    static int hudMaxAspect;

    /// <summary>Active UI scale option from GameOption.Interface.UIScale (0.5..1.2 here, the client's 0.8..1.2 on every window up to 2400 wide; default 1.0; gameoptionstruct.cpp:398, uiservice.cpp:1191).</summary>
    public static float OptionScale => optionScale;

    /// <summary>Active Experimental UI scale multiplier in percent (100..200; default 100 = today's behaviour).</summary>
    public static int ExtraScalePercent => extraScalePercent;

    /// <summary>Ultrawide HUD horizontal safe-zone aspect cap (0 = full width default, 21 = 21:9, 16 = 16:9).</summary>
    public static int HudMaxAspect => hudMaxAspect;

    /// <summary>Fired when <see cref="SetOptionScale"/>, <see cref="SetExtraScale"/> or <see cref="SetHudMaxAspect"/> changes the
    /// scale: every loaded movie takes its new stage with it (CUIService::FUN_141adbe00, uiservice.cpp:1191, ->
    /// GFxManager::FUN_1422aff10, gfxmanager.cpp:730-752: UpdateStageSize and SetViewportScale on every movie), so whoever holds a
    /// movie lays it out again on this, as on the window's size_changed.</summary>
    public static event Action Changed;

    static float minStageHeight = Ms2.Formats.Options.GameOption.Interface.MinStageHeight;

    /// <summary>The character list and creation stand in a panel as high as the design, so on their screens the larger UI scale stops
    /// where the stage would get lower than that: the panel's title and its buttons would leave the screen. Every scene says which it is.</summary>
    public static bool SetLobby(bool on)
    {
        float next = on ? Ms2.Formats.Options.GameOption.Interface.DesignHeight : Ms2.Formats.Options.GameOption.Interface.MinStageHeight;
        if (next == minStageHeight) return false;
        minStageHeight = next;
        Changed?.Invoke();
        return true;
    }

    /// <summary>Updates <see cref="ExtraScalePercent"/> (clamped 100..200); fires <see cref="Changed"/> when it changed.</summary>
    public static bool SetExtraScale(int percent)
    {
        int next = Ms2.Formats.Options.GameOption.Interface.ClampExperimentalScale(percent);
        if (next == extraScalePercent) return false;
        extraScalePercent = next;
        Changed?.Invoke();
        return true;
    }

    /// <summary>Updates <see cref="HudMaxAspect"/> (0, 21, or 16); fires <see cref="Changed"/> when it changed.</summary>
    public static bool SetHudMaxAspect(int aspect)
    {
        int next = aspect is 16 or 21 ? aspect : 0;
        if (next == hudMaxAspect) return false;
        hudMaxAspect = next;
        Changed?.Invoke();
        return true;
    }

    /// <summary>Safe horizontal layout window and X offset for HUD movies on ultrawide monitors.</summary>
    public static (Vector2 Window, float OffsetX) SafeHudWindow(Vector2 window)
    {
        var (ox, w) = Ms2.Formats.Options.CameraOptions.HudSafeRect(window.X, window.Y, hudMaxAspect);
        return (new Vector2(w, window.Y), ox);
    }

    /// <summary>
    /// The smallest option a window of this width applies. The client's floor is 0.8 (the option's stage is then 0.8 of the
    /// window); a window wider than 2400 keeps the stage at least <see cref="DesignWidth"/> wide instead, so the UI can be
    /// drawn up to twice as large (0.5 at 3840). Up to 2400 wide it is 0.8 and everything is as the client has it.
    /// </summary>
    public static float MinOption(float width) => Ms2.Formats.Options.GameOption.Interface.MinScaleFor(width);

    /// <summary>Height-aware <see cref="MinOption(float)"/>: keeps stage height at least 1080 on ultrawide screens.</summary>
    public static float MinOption(Vector2 window) => Ms2.Formats.Options.GameOption.Interface.MinScaleFor(window.X, window.Y);

    /// <summary><see cref="MinOption(Vector2)"/> for the window the game runs in now.</summary>
    public static float MinOptionNow() =>
        (Engine.GetMainLoop() as SceneTree)?.Root is { } root ? MinOption(root.GetVisibleRect().Size) : Ms2.Formats.Options.GameOption.Interface.ClientMinScale;

    /// <summary>The option the movies are drawn with in a window this wide: the player's, but not below <see cref="MinOption(float)"/>.</summary>
    public static float EffectiveOption(float width) => Ms2.Formats.Options.GameOption.Interface.EffectiveScale(optionScale, width);

    /// <summary>Height-aware effective option for <paramref name="window"/>.</summary>
    public static float EffectiveOption(Vector2 window) => Ms2.Formats.Options.GameOption.Interface.EffectiveScale(optionScale, window.X, window.Y);

    /// <summary>Updates <see cref="OptionScale"/> (clamped to 0.5..1.2, 1.0 if non-positive; a window narrower than 3840 applies it no lower than <see cref="MinOption(float)"/>);
    /// returns true and fires <see cref="Changed"/> only when the clamped scale actually changed (CGameOptionInterface::vfunc_11, gameoptionstruct.cpp:396-401).</summary>
    public static bool SetOptionScale(float scale)
    {
        if (!Ms2.Formats.Options.GameOption.Interface.TryUpdateScale(ref optionScale, scale)) return false;
        Changed?.Invoke();
        return true;
    }

    /// <summary>The client's viewport factor for a window width and the UI scale option (1 by default).</summary>
    public static float ViewportFactor(float width, float option = 1f) => Ms2.Formats.Options.GameOption.Interface.ViewportFactor(width, option);

    /// <summary>GetMovieScale: the viewport factor with the effective option and Experimental scale, what a movie's setStageSize is told.</summary>
    public static float MovieScale(float width) =>
        Ms2.Formats.Options.GameOption.Interface.ScaledViewportFactor(width, 0f, EffectiveOption(width), extraScalePercent);

    /// <summary>Height-aware GetMovieScale for <paramref name="window"/>.</summary>
    public static float MovieScale(Vector2 window) =>
        Ms2.Formats.Options.GameOption.Interface.ScaledViewportFactor(window.X, window.Y, EffectiveOption(window), extraScalePercent, minStageHeight);

    /// <summary>What a movie's setStageSize gets from vfunc_43: the client size (DAT_143af62d4 / DAT_143af62d8) and
    /// GFxManager::GetMovieScale, both as they are at the call.</summary>
    public static (int Width, int Height, double MovieScale) ClientSize(Window window)
    {
        var size = ScreenMode.PixelSize(window);
        return (size.X, size.Y, MovieScale(size));
    }

    /// <summary>Scale at which movies are drawn (using <see cref="OptionScale"/> and <see cref="ExtraScalePercent"/>).</summary>
    public static float For(Vector2 window) => For(window, EffectiveOption(window));

    /// <summary>Scale at which movies are drawn for an explicit UI scale option.</summary>
    public static float For(Vector2 window, float option) =>
        1f / Ms2.Formats.Options.GameOption.Interface.ScaledViewportFactor(window.X, window.Y, option, extraScalePercent, minStageHeight);

    /// <summary>Stage size in stage units, the space movies place themselves in (using <see cref="OptionScale"/>).</summary>
    public static Vector2 Stage(Vector2 window) => Stage(window, EffectiveOption(window));

    /// <summary>Stage size in stage units, the space movies place themselves in.</summary>
    public static Vector2 Stage(Vector2 window, float option) => window / For(window, option);

    /// <summary>
    /// GFxMovie::vfunc_7 (gfxmovie.cpp:146) gives every movie a viewport one pixel larger than the window on every side:
    /// (-1, -1, w + 2, h + 2). A movie's stage origin is drawn at <see cref="MovieOrigin"/> in the window.
    /// </summary>
    public static readonly Vector2 MovieOrigin = new(-1, -1);

    /// <summary>
    /// A point set with ASDisplayObject::SetPositionFloat, given in window pixels at the movie scale <paramref name="u"/>:
    /// AS3ValueObjectInterface::SetDisplayInfo stores x and y as int(floor(v * 20)) twips of the stage, so the clip keeps
    /// the fraction down to 1/20 of a stage unit; it is not rounded to whole pixels.
    /// </summary>
    public static Vector2 StagePoint(Vector2 p, float u) => new(Twips(p.X, u), Twips(p.Y, u));

    static float Twips(float v, float u) => (float)(Math.Floor((double)(v / u) * 20.0) / 20.0) * u;

    /// <summary>
    /// The stage a movie sees in AS3 (Stage.stageWidth / stageHeight): the viewport (w + 2, h + 2) at the movie scale.
    /// Stage::stageWidthGet / stageHeightGet return the visible frame rect's size cast to SInt32, so it is truncated:
    /// 1837 x 1034 for a 1280 x 720 window.
    /// </summary>
    public static Vector2 MovieStage(Vector2 window) => MovieStage(window, EffectiveOption(window));

    /// <summary>The stage a movie sees in AS3 for an explicit UI scale option.</summary>
    public static Vector2 MovieStage(Vector2 window, float option) => MovieStageAt(window, For(window, option));

    /// <summary>The stage a movie drawn at <paramref name="scale"/> sees in AS3.</summary>
    public static Vector2 MovieStageAt(Vector2 window, float scale) => ((window + new Vector2(2, 2)) / scale).Floor();
}

/// <summary>Input focus for the rest of the game: movement code should ignore the keyboard while a text box has focus.</summary>
public static class UiFocus
{
    /// <summary>True while a LineEdit or TextEdit owns the keyboard focus.</summary>
    public static bool IsTyping => (Engine.GetMainLoop() as SceneTree)?.Root.GuiGetFocusOwner() is LineEdit or TextEdit;
}

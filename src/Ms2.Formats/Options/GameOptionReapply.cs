namespace Ms2.Formats.Options;

/// <summary>
/// Ours: puts a GameOption.xml read back in the middle of a run (a settings import) in force. The client reads the file only
/// at startup, so it has no such step; this one runs what the startup and the options dialog's pages run for the same
/// options: the window as MS2RenderService::OnInit makes it (<see cref="ScreenModes.Startup"/>), the Graphic page's changed
/// settings (@0x14124ce20), the sound volumes (@0x1412585a0) and the Camera, Interface, Status and Community pages' applies.
/// Options that are read where they are used need nothing here (brightness, battle, optimizer).
/// </summary>
public static class GameOptionReapply
{
    /// <param name="host">The options host; its <see cref="IGameOptionDialogHost.Options"/> are the ones read back.</param>
    /// <param name="before">The options in force until now.</param>
    /// <param name="mouseControlBefore">The mouse control flag in force until now (the character's file).</param>
    /// <param name="fresh">The file read back is missing or outdated: it starts as a first start does.</param>
    /// <param name="qualityTable">graphicoption.xml for a first start's quality; null leaves the finer settings as they are.</param>
    /// <returns>True when the options changed on the way (a first start's full window) and were saved.</returns>
    public static bool Apply(IGameOptionDialogHost host, GameOption before, bool mouseControlBefore, bool fresh, int desktopWidth, int desktopHeight,
        GraphicOptionTable qualityTable = null)
    {
        var now = host.Options;
        bool save = ApplyGraphic(host, before.GraphicOption, now.GraphicOption, fresh, desktopWidth, desktopHeight, qualityTable);

        if (!GameOption.SameFields(before.CameraOption, now.CameraOption)) host.ApplyCamera(now.CameraOption);
        if (!GameOption.SameFields(before.InterfaceOption, now.InterfaceOption))
        {
            host.ApplyInterface(now.InterfaceOption);
            host.UiScaleChanged(now.InterfaceOption.UIScale);
        }
        if (host.MouseControlFlag.Value != mouseControlBefore) host.SetMouseControl(host.MouseControlFlag.Value);
        if (!GameOption.SameFields(before.StatusOption, now.StatusOption)) host.ApplyStatus(now.StatusOption);
        if (before.CommunityOption.DisableSingleRiding != now.CommunityOption.DisableSingleRiding)
            host.SendRideMode(now.CommunityOption.DisableSingleRiding);

        host.ApplySoundVolumes(SoundVolumes.From(now.SoundOption, host.InstrumentPlaying, host.AppActive));
        host.UpdateInstrumentVolume();

        if (save) host.SaveGameSettings();
        return save;
    }

    /// <summary>Whether the player sees another display: the mode, the size or the monitor. The row alone is only the size's
    /// place in this computer's list.</summary>
    public static bool DisplayChanged(GraphicOptionPage.DisplayState before, GraphicOptionPage.DisplayState now) =>
        before.ScreenMode != now.ScreenMode || before.Width != now.Width || before.Height != now.Height || before.Monitor != now.Monitor;

    /// <summary>Puts the window back as it was stored before a change and saves it (the display keep question's no). The
    /// monitor is the caller's.</summary>
    public static void RevertWindow(IGameOptionDialogHost host, GraphicOptionPage.DisplayState prev)
    {
        var g = host.Options.GraphicOption;
        if (g.ScreenMode != prev.ScreenMode || g.ResolutionIndex != prev.ResolutionIndex || g.Width != prev.Width || g.Height != prev.Height)
        {
            var req = host.Modes.Switch(g, prev.ScreenMode, prev.ResolutionIndex, out _);
            if (req != null) host.ApplyWindow(req.Value);
        }
        g.ScreenMode = prev.ScreenMode;
        g.ResolutionIndex = prev.ResolutionIndex;
        g.Width = prev.Width;
        g.Height = prev.Height;
        host.SaveGameSettings();
    }

    static bool ApplyGraphic(IGameOptionDialogHost host, GameOption.Graphic was, GameOption.Graphic g, bool fresh, int desktopWidth, int desktopHeight,
        GraphicOptionTable qualityTable)
    {
        bool save = false;
        if (fresh || was.ScreenMode != g.ScreenMode || was.ResolutionIndex != g.ResolutionIndex || was.Width != g.Width || was.Height != g.Height)
            host.ApplyWindow(host.Modes.Startup(g, fresh, desktopWidth, desktopHeight, out save, fresh ? host.BenchmarkLevel : null, qualityTable));
        if (was.Quality != g.Quality) host.SetQuality(g, g.Quality);
        if (was.DisplayHdr != g.DisplayHdr) host.SetHdr(g, g.DisplayHdr);
        if (was.DisplayShimmer != g.DisplayShimmer) host.SetShimmer(g, g.DisplayShimmer);
        if (was.EffectStep != g.EffectStep) host.SetEffectStep(g.EffectStep);
        if (was.ShadowLevel != g.ShadowLevel) host.SetShadowLevel(g, g.ShadowLevel);
        if (was.MultisamplingIndex != g.MultisamplingIndex)
            host.SetMultisampling(g, GraphicOptionTable.GetMultisampleValue(g.MultisamplingIndex));
        if (was.Vsync != g.Vsync) host.SetVsync(g, g.Vsync);
        host.ShowFrameRate(g.ShowFrameRate);
        if (was.ShowEnchantEffect != g.ShowEnchantEffect) host.EnchantEffectChanged(g.ShowEnchantEffect);
        return save;
    }
}

namespace Ms2.Formats.Options;

/// <summary>
/// What the camera option block (<see cref="GameOption.Camera"/>) does to the field camera. The client reads the block in
/// three places: the field's camera fov (WorldService::FUN_141bcfc50), the follow camera's loose (CameraFinalLoose,
/// CameraCurrentLoose and CameraUpdateLoose scaled by the camera speed step) and the background transparency switch
/// (BGTransparencyMgr::SetUserFlags). The option page's save (CGameOptionCamera::vfunc_10 @0x141248f10,
/// gameoption.cpp:501-535) applies all three at once; the field load applies them again from the stored block
/// (CameraMgr::FUN_140aeb070 camera.cpp:906-925, CameraMgr::FUN_140aec4c0 camera.cpp:1823-1856, MyPC::vfunc_10
/// mypc.cpp:1001-1002).
/// </summary>
public static class CameraOptions
{
    /// <summary>The farthest the fov step scales the field fov down and up (FUN_141bcfc50, worldservice_1.cpp:5820-5823).</summary>
    public const float MinFovScale = 0.7f, MaxFovScale = 1.3f;

    /// <summary>The fov the client uses with no field loaded (FUN_141bcfc50, worldservice_1.cpp:5826).</summary>
    public const float NoFieldFov = 40f;

    /// <summary>GetCameraFovStep (@0x14125b6e0): the mouse mode's step while the mouse controller is in its mode
    /// (CMouseController::HasMode), else the keyboard camera's.</summary>
    public static int FovStep(GameOption.Camera c, bool mouseMode) => mouseMode ? c.CameraFovStepMouseMode : c.CameraFovStep;

    /// <summary>WorldService::FUN_141bcfc50 (@0x141bcfc50, worldservice_1.cpp:5815-5827): the field's camera fov
    /// (CFieldDataCli m_1f4, &lt;fov value&gt;) times the fov step / 100 held to 0.7 .. 1.3, in float as the client.</summary>
    public static float Fov(float fieldFov, GameOption.Camera c, bool mouseMode)
    {
        float f = FovStep(c, mouseMode) / 100.0f;
        if (f < MinFovScale) f = MinFovScale;
        if (MaxFovScale < f) f = MaxFovScale;
        return fieldFov * f;
    }

    /// <summary>WorldService::FUN_141bcfc50 on the loaded field: <see cref="Fov(float, GameOption.Camera, bool)"/> of its camera
    /// fov, and <see cref="NoFieldFov"/> unscaled with no field data (worldservice_1.cpp:5817, 5826).</summary>
    public static float FieldFov(World.FieldData field, GameOption.Camera c, bool mouseMode) =>
        field == null ? NoFieldFov : Fov(field.Camera.FovDeg, c, mouseMode);

    /// <summary>Experimental FOV offset bounds in degrees (0 = original default) and safe vertical FOV bounds.</summary>
    public const int DefaultExtraFovDeg = 0, MinExtraFovDeg = -15, MaxExtraFovDeg = 45;
    public const float MinFinalFovDeg = 15f, MaxFinalFovDeg = 90f;

    /// <summary>Experimental wider zoom-out ceiling in percent (100 = original default, up to 250%).</summary>
    public const int DefaultZoomMaxPercent = 100, MinZoomMaxPercent = 100, MaxZoomMaxPercent = 250;

    /// <summary>Ultrawide HUD horizontal safe-zone presets (0 = full width default, 21 = 21:9, 16 = 16:9).</summary>
    public static readonly string[] HudAspectLabels = { "Full (Default)", "21:9", "16:9" };
    public static readonly int[] HudAspectValues = { 0, 21, 16 };

    public static int ClampExtraFovDeg(int deg) => Math.Clamp(deg, MinExtraFovDeg, MaxExtraFovDeg);
    public static int ClampZoomMaxPercent(int percent) => percent <= 0 ? DefaultZoomMaxPercent : Math.Clamp(percent, MinZoomMaxPercent, MaxZoomMaxPercent);

    public static int ParseExtraFovDeg(string text, out bool known)
    {
        known = true;
        if (string.IsNullOrWhiteSpace(text)) return DefaultExtraFovDeg;
        if (int.TryParse(text.Trim(), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int v)
            && v >= MinExtraFovDeg && v <= MaxExtraFovDeg)
            return v;
        known = false;
        return DefaultExtraFovDeg;
    }

    public static int ParseZoomMaxPercent(string text, out bool known)
    {
        known = true;
        if (string.IsNullOrWhiteSpace(text)) return DefaultZoomMaxPercent;
        if (int.TryParse(text.Trim().TrimEnd('%').Trim(), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int v)
            && v >= MinZoomMaxPercent && v <= MaxZoomMaxPercent)
            return v;
        known = false;
        return DefaultZoomMaxPercent;
    }

    public static int ParseHudMaxAspect(string text, out bool known)
    {
        known = true;
        if (string.IsNullOrWhiteSpace(text)) return 0;
        switch (text.Trim().ToLowerInvariant())
        {
            case "0" or "full" or "off" or "default": return 0;
            case "21" or "21:9": return 21;
            case "16" or "16:9": return 16;
            default: known = false; return 0;
        }
    }

    /// <summary>Applies the Experimental FOV degree offset to <paramref name="baseFov"/>. At 0 (default), returns
    /// <paramref name="baseFov"/> bit-for-bit; otherwise clamps to <see cref="MinFinalFovDeg"/>..<see cref="MaxFinalFovDeg"/>.</summary>
    public static float ApplyExtraFov(float baseFov, int extraFovDeg)
    {
        int deg = ClampExtraFovDeg(extraFovDeg);
        return deg == 0 ? baseFov : Math.Clamp(baseFov + deg, MinFinalFovDeg, MaxFinalFovDeg);
    }

    /// <summary><see cref="FieldFov(World.FieldData, GameOption.Camera, bool)"/> with the Experimental FOV offset applied.</summary>
    public static float FieldFov(World.FieldData field, GameOption.Camera c, bool mouseMode, int extraFovDeg) =>
        ApplyExtraFov(FieldFov(field, c, mouseMode), extraFovDeg);

    /// <summary>Horizontal safe-zone (offset X and width in window pixels) for HUD movies on ultrawide 21:9/32:9 monitors.
    /// Returns (0, windowW) when <paramref name="hudMaxAspect"/> is 0 or the window is already narrower than the limit.</summary>
    public static (float OffsetX, float Width) HudSafeRect(float windowW, float windowH, int hudMaxAspect)
    {
        if (hudMaxAspect <= 0 || windowH <= 0f || windowW <= 0f) return (0f, windowW);
        float ratio = hudMaxAspect == 16 ? 16f / 9f : hudMaxAspect == 21 ? 21f / 9f : 0f;
        if (ratio <= 0f) return (0f, windowW);
        float maxW = MathF.Floor(windowH * ratio);
        if (windowW <= maxW) return (0f, windowW);
        return (MathF.Floor((windowW - maxW) * 0.5f), maxW);
    }

    /// <summary>Aspect ratio used for CTargetCameraMode::vfunc_38's blocked-near-plane probe: preserves retail on 16:9 and
    /// narrower windows, and caps at 16:9 on ultrawide 21:9/32:9 so side walls do not falsely push the camera in.</summary>
    public static float BlockedCheckAspect(float viewportAspect) => MathF.Min(viewportAspect, 16f / 9f);

    /// <summary>Half-extents (HalfW, HalfH) for CTargetCameraMode::vfunc_38's blocked-near-plane probe.
    /// Preserves retail's <c>near * tan(modeFov)</c> formula bit-for-bit when <paramref name="extraFovDeg"/> == 0; when an
    /// Experimental FOV offset is active, uses the un-offset <paramref name="baseModeFovDeg"/> (clamped below 80 deg) so
    /// wide Experimental FOVs reaching 90 deg cannot hit the <c>tan(90 deg)</c> asymptote.</summary>
    public static (float HalfW, float HalfH) BlockedCheckHalfExtents(
        float modeFovDeg, float baseModeFovDeg, int extraFovDeg, float viewportAspect, float nearClip)
    {
        float fov = extraFovDeg == 0 ? modeFovDeg : Math.Clamp(baseModeFovDeg, MinFinalFovDeg, 80f);
        float tan = MathF.Tan(fov * (MathF.PI / 180f));
        float asp = BlockedCheckAspect(viewportAspect);
        return (nearClip * tan * asp, nearClip * tan);
    }

    /// <summary>The camera speed step as the loose constants' scale: m_n04 / 100 (gameoption.cpp:513; camera.cpp:1838).</summary>
    public static float LooseScale(GameOption.Camera c) => c.CameraLooseStep / 100.0f;

    /// <summary>BGTransparencyMgr::SetUserFlags's argument: the block's first byte, bgTransparency (gameoption.cpp:534,
    /// mypc.cpp:1001-1002).</summary>
    public static int TransparencyUserFlags(GameOption.Camera c) => c.BgTransparency ? 1 : 0;
}

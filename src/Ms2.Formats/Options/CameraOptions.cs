using System.Globalization;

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

    /// <summary>Port extension: camera shake strength bounds in percent (0 = off / same as vibrateEffect false,
    /// 100 = original client amplitude, 150 = 1.5x). Stored in user://settings.cfg ([camera] shake_strength) so
    /// GameOption.xml stays compatible with the original client's camera/@vibrateEffect bool.</summary>
    public const int MinVibrateStrength = 0, MaxVibrateStrength = 150, DefaultVibrateStrength = 100;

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

    /// <summary>The camera speed step as the loose constants' scale: m_n04 / 100 (gameoption.cpp:513; camera.cpp:1838).</summary>
    public static float LooseScale(GameOption.Camera c) => c.CameraLooseStep / 100.0f;

    /// <summary>BGTransparencyMgr::SetUserFlags's argument: the block's first byte, bgTransparency (gameoption.cpp:534,
    /// mypc.cpp:1001-1002).</summary>
    public static int TransparencyUserFlags(GameOption.Camera c) => c.BgTransparency ? 1 : 0;

    /// <summary>Clamps a camera shake strength percent to 0..150.</summary>
    public static int ClampVibrateStrength(int percent) => Math.Clamp(percent, MinVibrateStrength, MaxVibrateStrength);

    /// <summary>Parses [camera] shake_strength / MS2_CAMERA_SHAKE_STRENGTH text ("0", "100%", "150"); empty returns 100.</summary>
    public static int ParseVibrateStrength(string text, out bool known)
    {
        known = true;
        if (string.IsNullOrWhiteSpace(text)) return DefaultVibrateStrength;
        var s = text.Trim().TrimEnd('%').Trim();
        if (int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int pct)
            && pct >= MinVibrateStrength && pct <= MaxVibrateStrength)
            return pct;
        known = false;
        return DefaultVibrateStrength;
    }

    /// <summary>Last non-zero shake strength (1..150) to restore when turning camera shake back on from 0% / off
    /// (default 100 when none was saved).</summary>
    public static int RememberedNonZeroStrength(int storedStrength)
    {
        int clamped = ClampVibrateStrength(storedStrength);
        return clamped > 0 ? clamped : DefaultVibrateStrength;
    }

    /// <summary>Effective shake strength percent (0..150) combining GameOption.xml's vibrateEffect bool and user://settings.cfg's
    /// stored strength: when vibrateEffect is false (e.g. saved off by the original client), shows and applies 0%; when true,
    /// uses the stored strength.</summary>
    public static int EffectiveVibrateStrength(bool vibrateEffect, int storedStrength) =>
        vibrateEffect ? ClampVibrateStrength(storedStrength) : 0;

    /// <summary>Effective shake amplitude multiplier (0f..1.5f; 1f = original client amplitude, 0f = off).</summary>
    public static float VibrateScale(bool vibrateEffect, int storedStrength) =>
        EffectiveVibrateStrength(vibrateEffect, storedStrength) / 100.0f;
}

using System;
using Godot;
using Ms2.Formats.World;
using Num = System.Numerics.Vector3;

namespace Ms2Godot;

/// <summary>
/// The day and night cycle (our own graphics option, <see cref="Settings.DayNight"/>, off by default; <see cref="DayNight"/>):
/// on an outdoor field (<see cref="DayNightFields"/>) the field's own ambient, sun, fog, clear and backdrop colours, the sun's
/// direction and its point and spot lights follow the UTC time of day. Off, or on another field, none of this runs and the
/// field keeps its values. The values the server or a trigger sets win: the ambient (field property kind 8), the sun
/// (kind 9), the fog (SetFogRange, SetFogEffect) and the backdrop (ChangeBackground) stop following the cycle once set.
/// The driver only sets light, fog and sky values; the shaders and the ray traced passes read them as they do the field's own.
/// </summary>
public partial class Field
{
    bool dayNightOn;
    /// <summary>The forced time of day (the test hook), else NaN: the clock.</summary>
    double dayNightForced = double.NaN;
    double dayNightWait;
    int dayNightStep = -1;
    int dayNightBrightness = DayNight.DefaultBrightness;
    DayNight.State dayNightState = DayNight.State.Noon;
    bool serverAmbient, serverSun, serverFog, serverHeightFog, serverBackdrop;
    // the field's own values the cycle starts from
    Vector3 dayNightSunDir;
    Color dayNightFog, dayNightClear, dayNightHeightFog, dayNightAmbient, dayNightSun;
    /// <summary>The field's night strength (DayNightFields.Night), read when the cycle starts on it.</summary>
    float dayNightNight = 1f;
    // the ambient and sun colours SetSunAndAmbient last gave the shaders while the cycle drives them
    Color dayNightShownAmbient, dayNightShownSun;

    /// <summary>The field's effects that show by day or by night only (TimeShow), filled only when the cycle runs here.</summary>
    readonly System.Collections.Generic.List<(TimeShowKind kind, Node3D fx)> timeShown = new();
    /// <summary>Whether <see cref="timeShown"/> shows its night kinds now; null before the first apply.</summary>
    bool? timeShownNight;

    static readonly StringName NightGlowName = "ms2_night_glow", EnvToneName = "ms2_env_tone";
    static readonly StringName FxOwnName = "ms2_fx_own", FxAmbientName = "ms2_fx_ambient", FxSunName = "ms2_fx_sun_color", FxSunAmbientName = "ms2_fx_sun_ambient", FxSunSpecularName = "ms2_fx_sun_specular";
    /// <summary>The ms2_env_tone the shaders hold: one unless a cycle field set it.</summary>
    static Vector3 envToneShown = Vector3.One;

    /// <summary>The environment map highlight's tone the shaders hold now (for checks).</summary>
    public static Vector3 EnvToneShown => envToneShown;
    /// <summary>Whether the effects take the field's own light (ms2_fx_own), and that ambient, as last set (the checks).</summary>
    public static bool FxOwnShown => fxOwnShown;
    public static Vector3 FxAmbientShown => fxAmbientShown;
    /// <summary>The ms2_night_glow the shaders hold (a global outlives the field): 0 unless a cycle field set it.</summary>
    static float nightGlowShown;

    /// <summary>The lamp parts' night glow the shaders hold now (for checks).</summary>
    public static float NightGlowShown => nightGlowShown;
    static readonly StringName SunDirName = "ms2_sun_dir", FogColourName = "ms2_fog_color", HeightFogColourName = "ms2_hfog_color";

    /// <summary>The seconds between clock reads; a value changes only when the cycle's step (3.5 s) does.</summary>
    const double DayNightPoll = 0.5;

    /// <summary>Whether the cycle runs on this field (for checks).</summary>
    public bool DayNightActive => dayNightOn;

    /// <summary>The backdrop's star layer strength now, or NaN without a backdrop (for checks).</summary>
    public float BackdropStars => backdrop?.StarsShown ?? float.NaN;
    /// <summary>The backdrop's moon disc value now (centre in picture UV, radius, strength; zero when none shows), for checks.</summary>
    public Vector4 BackdropMoon => backdrop?.MoonShown ?? default;
    /// <summary>Whether the field has a backdrop picture (for checks).</summary>
    public bool BackdropHere => backdrop != null;

    /// <summary>The cycle's time of day now, or NaN when it does not run.</summary>
    public double DayNightTime => dayNightOn ? DayNight.TimeOfStep(dayNightStep) : double.NaN;

    /// <summary>The direction the sun or moon shines now (the ms2_sun_dir the shaders read), for checks.</summary>
    public Vector3 DayNightSunDir { get; private set; }

    /// <summary>The field's own sun direction (unit), the one noon keeps, for checks.</summary>
    public Vector3 DayNightOwnSunDir => dayNightSunDir.Normalized();

    /// <summary>The field's own ambient and sun colours (the mapxblock's), for checks.</summary>
    public Color DayNightOwnAmbient => dayNightAmbient;
    public Color DayNightOwnSun => dayNightSun;

    /// <summary>Forces the cycle to <paramref name="timeOfDay"/> (0..1) from the next frame on, as the test hook does at load
    /// (for checks); no effect where the cycle does not run.</summary>
    public void ForceDayNightTime(double timeOfDay)
    {
        if (!dayNightOn) return;
        dayNightForced = timeOfDay - Math.Floor(timeOfDay);
        dayNightStep = -1;
        dayNightWait = 0;
    }

    /// <summary>The field's mapxblock read before the build with the option on (the cycle's field test, for the night lamps),
    /// taken by BuildEnvironment so the field reads it once; null with the option off or when it does not load (BuildEnvironment
    /// reads it again and warns).</summary>
    System.Xml.Linq.XDocument dayNightXBlock;

    static System.Xml.Linq.XDocument LoadXBlock(Ms2.Formats.Pack.PackSet packs, string fieldName)
    {
        try { return MapXBlock.Load(packs, fieldName); }
        catch (Exception) { return null; }
    }

    /// <summary>The mapxblock's bgDay (the backdrop picture the cycle's field test reads), null without one.</summary>
    static string BgDay(System.Xml.Linq.XDocument x) => (string)x?.Root?.Element("clientProperty")?.Attribute("bgDay");

    /// <summary>Called by BuildEnvironment once the field's lights, fog and backdrop are made: whether the cycle runs here,
    /// and the values it starts from.</summary>
    void PrepareDayNight(string bgDay, Vector3 sunDir, Color fog, Color clear, Color heightFog)
    {
        FieldLights.SetOwnLight(0f, Vector3.Zero);   // the last field's own light; this field's comes with its player
        if (!Settings.DayNight || !DayNightFields.Applies(fieldData, bgDay))
        {
            SetNightGlow(0f);
            SetEnvTone(Vector3.One);
            SetFxOwn(false);
            dayNightOwner = null;
            return;
        }
        dayNightOn = true;
        dayNightOwner = this;
        dayNightSunDir = sunDir; dayNightFog = fog; dayNightClear = clear; dayNightHeightFog = heightFog;
        dayNightAmbient = ambientColor; dayNightSun = sunColor;
        dayNightNight = DayNightFields.Night(fieldData.Id);
        if (DayNight.Forced(TestHooks.Env(Hook.DAY_NIGHT_TIME)) is double t) dayNightForced = t;
    }

    /// <summary>The cycle field that set the own light and the effects' own colours last; only it turns them off as it leaves.</summary>
    static Field dayNightOwner;

    /// <summary>From _ExitTree: a cycle field leaving for a scene without a field (logout to character select or login)
    /// turns its own light and the effects' own colours off, so effects and characters there take the plain light again.
    /// A field that came in after it keeps its own values.</summary>
    void LeaveDayNight()
    {
        if (dayNightOwner != this) return;
        dayNightOwner = null;
        FieldLights.SetOwnLight(0f, Vector3.Zero);
        SetFxOwn(false);
    }

    /// <summary>The first apply, after the field's lights are added (FieldLights.Add), so the lamps start at the hour too.</summary>
    void StartDayNight()
    {
        if (!dayNightOn) return;
        dayNightStep = -1;
        StepDayNight(DayNightPoll);
        GD.Print($"MS2Godot day/night: time {DayNightTime:0.000}, day {dayNightState.Day:0.00}, twilight {dayNightState.Twilight:0.00}");
    }

    /// <summary>From _Process while the cycle runs: reads the clock every <see cref="DayNightPoll"/> seconds and applies a
    /// changed step. No allocation.</summary>
    void StepDayNight(double delta)
    {
        if (ownLight > 0f || ownLightOn) StepOwnLight();
        dayNightWait -= delta;
        if (dayNightWait > 0) return;
        dayNightWait = DayNightPoll;
        double t = double.IsNaN(dayNightForced) ? DayNight.TimeOfDay(DateTime.UtcNow) : dayNightForced;
        int step = DayNight.Step(t);
        int brightness = Settings.NightBrightness;
        if (step == dayNightStep && brightness == dayNightBrightness) return;
        dayNightStep = step;
        dayNightBrightness = brightness;
        ApplyDayNight(DayNight.At(double.IsNaN(dayNightForced) ? DayNight.TimeOfStep(step) : t, brightness));
    }

    /// <summary>The own character's night light's dimmer at the shown step (DayNight.OwnLight), and whether it is lit.</summary>
    float ownLight;
    bool ownLightOn;

    /// <summary>From _Process while the own light is lit or due: follows the own character (FieldLights.SetOwnLight sets only
    /// what changed). No allocation.</summary>
    void StepOwnLight()
    {
        bool on = ownLight > 0f && player != null;
        if (!on && !ownLightOn) return;
        ownLightOn = on;
        var at = on ? player.GlobalPosition + new Vector3(0, DayNight.OwnLightHeight, 0) : Vector3.Zero;
        FieldLights.SetOwnLight(on ? ownLight : 0f, at);
    }

    /// <summary>The field camera's default facing as an azimuth (Atan2(z, x) of its forward vector, Godot space): minus the
    /// follow camera's HAngleDeg (UpdateCamera turns it by HAngleDeg + 180 degrees about the client's z axis); the user's own
    /// turn is left out, so the moon's path stays put when the view is turned.</summary>
    float ViewAzimuth => -Mathf.DegToRad(cam.HAngleDeg);

    /// <summary>The game's own full moon texture (an effect texture, the same in every data set), for the backdrop's moon disc;
    /// read at the first night and kept for the field.</summary>
    const string MoonArchive = "Resource/Model/Effect", MoonEntry = "textures/moontexture01.dds";
    Texture2D moonTexture;
    bool moonTextureRead;

    Texture2D MoonTexture()
    {
        if (moonTextureRead) return moonTexture;
        moonTextureRead = true;
        if (!packs.Exists(MoonArchive, MoonEntry)) { GD.PushWarning($"moon texture {MoonEntry} not found"); return null; }
        var img = FieldBackdrop.LoadImage(packs, MoonArchive, MoonEntry);
        if (img == null) return null;
        moonTexture = ImageTexture.CreateFromImage(img);
        img.Dispose();
        return moonTexture;
    }

    void ApplyDayNight(in DayNight.State s)
    {
        dayNightState = s;
        SetSunAndAmbient(lightScale);
        var d = ToGodot(DayNight.Direction(ToNum(dayNightSunDir), s, ViewAzimuth));
        if (sunLight != null)
        {
            sunLight.LookAtFromPosition(Vector3.Zero, d, Mathf.Abs(d.Y) > 0.99f ? Vector3.Forward : Vector3.Up);
            RenderingServer.GlobalShaderParameterSet(SunDirName, d);
            DayNightSunDir = d;
        }
        var sky = DayNight.Sky(s);
        if (!serverFog)
        {
            var fog = Tinted(dayNightFog, sky, s);
            RenderingServer.GlobalShaderParameterSet(FogColourName, fogColorShown = new Vector3(fog.R, fog.G, fog.B));
            if (environment != null) environment.FogLightColor = fog.LinearToSrgb();
        }
        if (!serverHeightFog && loadedFog.HeightFog)
        {
            var h = Tinted(dayNightHeightFog, sky, s);
            RenderingServer.GlobalShaderParameterSet(HeightFogColourName, hfogColorShown = new Vector3(h.R, h.G, h.B));
        }
        if (environment != null) environment.BackgroundColor = Tinted(dayNightClear, sky, s).LinearToSrgb();
        if (!serverBackdrop)
        {
            backdrop?.Tint(new Color(sky.X, sky.Y, sky.Z));
            backdrop?.Stars(DayNight.Stars(s));
            if (backdrop != null)
            {
                float disc = DayNight.MoonDisc(s);
                var tex = disc > 0f ? MoonTexture() : null;
                backdrop.Moon(-d, tex != null ? disc : 0f, tex);
            }
        }
        FieldLights.SetDayNight(DayNight.Lamps(s), DayNight.Glow(s));
        ownLight = DayNight.OwnLight(s);
        SetNightGlow(DayNight.Glow(s));
        SetEnvTone(ToGodot(DayNight.EnvTone(s)));
        skySight?.SetNight(pt == null ? s.Night : 0f);   // the tracer's sky is its own
        ShowTimed(s.Night);
    }

    /// <summary>Shows the night-only or the day-only effects when the night share crosses TimeShow.Threshold.</summary>
    void ShowTimed(float night)
    {
        bool isNight = night >= TimeShow.Threshold;
        if (timeShownNight == isNight) return;
        timeShownNight = isNight;
        foreach (var (kind, fx) in timeShown) World.FieldEffects.Show(fx, TimeShow.Shown(kind, night));
    }

    /// <summary>The field's night-only and day-only effects: how many show now and how many there are (for checks).</summary>
    public (int nightShown, int night, int dayShown, int day) TimeShownCounts
    {
        get
        {
            int ns = 0, n = 0, ds = 0, d = 0;
            foreach (var (kind, fx) in timeShown)
            {
                bool shown = World.FieldEffects.Shown(fx);
                if (kind == TimeShowKind.Night) { n++; if (shown) ns++; }
                else { d++; if (shown) ds++; }
            }
            return (ns, n, ds, d);
        }
    }

    /// <summary>Sets the environment map highlight's tone (field_lit ms2_env_tone) when it changes.</summary>
    static void SetEnvTone(Vector3 v)
    {
        if (v == envToneShown) return;
        envToneShown = v;
        RenderingServer.GlobalShaderParameterSet(EnvToneName, v);
    }

    /// <summary>Whether the effects take the field's own light colours (the effect shaders' ms2_fx_own), when it changes.</summary>
    static void SetFxOwn(bool own)
    {
        if (own == fxOwnShown) return;
        fxOwnShown = own;
        RenderingServer.GlobalShaderParameterSet(FxOwnName, own ? 1f : 0f);
    }
    static bool fxOwnShown;
    static Vector3 fxAmbientShown;

    /// <summary>The field's own light colours (before the hour's) for the effects (ms2_fx_*: EffectInstance's LightDecl).</summary>
    static void SetFxLight(Vector3 ambient, Vector3 sun, Vector3 sunAmbient, Vector3 sunSpecular)
    {
        fxAmbientShown = ambient;
        RenderingServer.GlobalShaderParameterSet(FxAmbientName, ambient);
        RenderingServer.GlobalShaderParameterSet(FxSunName, sun);
        RenderingServer.GlobalShaderParameterSet(FxSunAmbientName, sunAmbient);
        RenderingServer.GlobalShaderParameterSet(FxSunSpecularName, sunSpecular);
        SetFxOwn(true);
    }

    /// <summary>Sets the lamp parts' night glow (field_lit ms2_night_glow) when it changes.</summary>
    static void SetNightGlow(float v)
    {
        if (v == nightGlowShown) return;
        nightGlowShown = v;
        RenderingServer.GlobalShaderParameterSet(NightGlowName, v);
    }

    /// <summary>SetSunAndAmbient's colours at the cycle's hour (the ones the server set stay as set).</summary>
    void DayNightColours(ref Color ambient, ref Color sun, ref Color sunAmb, ref Color specular)
    {
        var s = dayNightState;
        if (!serverAmbient)
        {
            var a = DayNight.Ambient(s, dayNightNight);
            ambient = Tinted(ambient, a, s);
            sunAmb = Tinted(sunAmb, a, s);
        }
        if (!serverSun)
        {
            var m = DayNight.Sun(s, dayNightNight);
            sun = Tinted(sun, m, s);
            specular = Tinted(specular, m, s);
        }
    }

    /// <summary>The ambient colour shown: the cycle's tint while it drives the ambient, else the colour as set.</summary>
    Color DayNightShownAmbient() => dayNightOn && !serverAmbient ? dayNightShownAmbient : ambientColor;

    /// <summary>The sun colour shown: the cycle's tint while it drives the sun, else the colour as set.</summary>
    Color DayNightShownSun() => dayNightOn && !serverSun ? dayNightShownSun : sunColor;

    /// <summary>A server fade's target (<see cref="Ms2.Ui.Hud.IFieldLights.AmbientTarget"/>): back to the field's own colour while
    /// the cycle runs, the tint the cycle shows for that colour now; else the colour as set.</summary>
    System.Numerics.Vector3 Ms2.Ui.Hud.IFieldLights.AmbientTarget(System.Numerics.Vector3 set) =>
        DayNightTarget(set, dayNightAmbient, DayNight.Ambient(dayNightState, dayNightNight));

    /// <summary>The sun's fade target, as <see cref="Ms2.Ui.Hud.IFieldLights.AmbientTarget"/>.</summary>
    System.Numerics.Vector3 Ms2.Ui.Hud.IFieldLights.SunTarget(System.Numerics.Vector3 set) =>
        DayNightTarget(set, dayNightSun, DayNight.Sun(dayNightState, dayNightNight));

    System.Numerics.Vector3 DayNightTarget(System.Numerics.Vector3 set, Color own, Num mul)
    {
        var c = new Color(set.X, set.Y, set.Z);
        if (!dayNightOn || !DayNightOwnColour(c, own)) return set;
        var t = Tinted(c, mul, dayNightState);
        return new(t.R, t.G, t.B);
    }

    /// <summary>Whether a colour the server sets is the field's own (as near as its bytes carry it): then the cycle takes the
    /// light back, as it does a fog set back to the field's own (field property kinds 8 and 9 have no unapply).</summary>
    static bool DayNightOwnColour(Color set, Color own) => DayNight.SameColour(ToNum(set), ToNum(own));

    static Num ToNum(Color c) => new(c.R, c.G, c.B);

    static Color Tinted(Color c, Num mul, in DayNight.State s)
    {
        var v = DayNight.Apply(new Num(c.R, c.G, c.B), mul, s);
        return new Color(v.X, v.Y, v.Z, c.A);
    }

    static Num ToNum(Vector3 v) => new(v.X, v.Y, v.Z);
    static Vector3 ToGodot(Num v) => new(v.X, v.Y, v.Z);
}

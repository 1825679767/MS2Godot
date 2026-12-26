using Godot;

namespace Ms2Godot;

/// <summary>
/// The field under the path tracer (<see cref="Settings.PathTracing"/>, off by default; <see cref="PathTracer"/>). The traced
/// forms of field_lit and character_lit output linear albedo and emission, and the lights the raster shaders evaluate
/// themselves become Godot lights the tracer samples: the sun (its DirectionalLight3D), the ambient as a sky the rays miss
/// into, the point and spot rows (<see cref="FieldLights.Mirror"/>), and up to <see cref="FieldLights.TracedLampCap"/> lamps and
/// glowing objects, picked spread out (<see cref="Ms2.Formats.World.NightLamps.Traced"/>, day and night: a sign's glow lights what
/// is around it). So the lighting changes (bounced light, soft sun shadows, lamps casting shadows) while the textures, palette, effects, fog, bloom and HUD stay the field's own: the
/// blended surfaces and effects draw rasterized over the trace as without it, <see cref="PtEncode"/> turns the traced buffer
/// back into gamma values and adds the client's fog, and the bloom, glow, outline and shimmer passes run unchanged.
/// The characters' camera-locked key and rim stay analytic (character_lit's traced form puts them in the emission), so
/// they (and the placed models with a character material, <see cref="KeyLit"/>) carry <see cref="KeyLitLayer"/> and the traced sun does not light them (its cull mask); they still cast its shadow.
/// Nothing here runs with the setting off: the field never calls <see cref="PtSet"/> and the driver node is not made.
/// </summary>
public partial class Field
{
    /// <summary>The render layer bit of the meshes whose sun light is their own (the characters' camera-locked key): the
    /// traced sun's cull mask leaves it out. A layer no camera tells apart (every cull mask keeps it).</summary>
    public const uint KeyLitLayer = 1u << 12;

    /// <summary><see cref="KeyLitLayer"/> for a placed mesh the character light lights, under the path tracer; else no layer.</summary>
    internal static uint KeyLit(Ms2.Formats.Model.ModelMesh m) => PathTracer.Active && Ms2.Formats.Model.MeshDye.TakesCharacterLight(m) ? KeyLitLayer : 0u;

    const string TransparencyLayers = "rendering/pathtracing/max_transparency_layers";

    PtDriver pt;

    /// <summary>Whether the path tracer draws the field now (its driver runs).</summary>
    public bool PathTraced => pt != null;

    /// <summary>The lamps and glowing objects the path tracer lights (NightLamps.Traced), gathered as the field loads with it
    /// on; null with it off.</summary>
    System.Collections.Generic.List<Ms2.Formats.World.NightLamps.Lamp> ptLamps;
    // the scene time the field's static entities hold their material controllers at (FieldBuilder.FreezeAt): a frozen
    // glowing object's light cycle (NightLamps.GlowCycle) holds there too
    float ptFreezeAt;

    /// <summary>Turns the path tracer on or off for this field (the field build when <see cref="PathTracer.Active"/>; the
    /// probe's toggles). The lights and sky switch once the traced shaders are built: the engine rasterizes the frames before.</summary>
    public void PtSet(bool on)
    {
        if (on == (pt != null) || environment == null || camera == null) return;
        if (on) AddChild(pt = new PtDriver(this));
        else
        {
            pt.Restore();
            pt.QueueFree();
            pt = null;
            SetSunAndAmbient(lightScale);
        }
    }

    static Color Lin(Vector3 g) => new Color(Mathf.Max(g.X, 0f), Mathf.Max(g.Y, 0f), Mathf.Max(g.Z, 0f)).SrgbToLinear();

    static Vector3 Rgb(Color c, float m) => new(c.R * m, c.G * m, c.B * m);

    /// <summary>The traced frame's exposure (PtTone.Exposure from the light PtLight fits), for PtEncode.</summary>
    float ptExposure = 1f;

    /// <summary>
    /// The sun and the ambient sky in the tracer's units from the field's values (with the day and night cycle's tint when it
    /// runs). The fork's lights keep Godot's units: a uniform sky of radiance L lights an albedo-1 face to L and a sun of energy E
    /// to E * N.L (measured on a sunlit and a shaded floor, no pi either way). The client sums ambient + sun * N.L in gamma
    /// (MS2Light, unclamped: a lit floor can pass 1 before the texture scales it), which a linear sum cannot follow for every
    /// angle; the sun is fitted so an up-facing floor in sun lands where the client's sum does, and a face in shadow keeps
    /// the client's ambient.
    /// </summary>
    void PtLight(ShaderMaterial sky)
    {
        float sunDim = baseSunDim * lightScale, ambient = baseAmbient * lightScale;
        Color amb = ambientColor, sun = sunColor, sunAmb = sunAmbient, spec = sunSpecular;
        if (dayNightOn) DayNightColours(ref amb, ref sun, ref sunAmb, ref spec);
        var sunG = Rgb(sun, sunDim);
        var ambG = Rgb(amb, ambient);
        var sunAmbG = Rgb(sunAmb, sunDim);
        var d = -sunLight.GlobalTransform.Basis.Z.Normalized();
        float up = Mathf.Max(-d.Y, 0.1f);
        float ambMax = Mathf.Max(ambG.X, Mathf.Max(ambG.Y, ambG.Z)), sunMax = Mathf.Max(sunG.X, Mathf.Max(sunG.Y, sunG.Z));
        float floorLin = Mathf.Pow(ambMax + sunMax * up, 2.2f), ambLin = Mathf.Pow(ambMax, 2.2f);
        ptExposure = PtTone.Exposure(floorLin);
        if (sunMax > 1e-4f)
        {
            sunLight.LightColor = new Color(sunG.X / sunMax, sunG.Y / sunMax, sunG.Z / sunMax);
            sunLight.LightEnergy = Mathf.Max(floorLin - ambLin, 0f) / up;
        }
        else sunLight.LightEnergy = 0;
        environment.AmbientLightEnergy = 1f;   // SetSunAndAmbient's dimmer is in the sky's radiance here
        sunLight.ShadowEnabled = true;
        skySight?.SetNight(0f);   // the tracer's sky is its own
        sunLight.LightAngularDistance = 1f;
        sunLight.LightCullMask = 0xFFFFF & ~KeyLitLayer;
        // The client's ambient: ms2_ambient on every side, the sun's ambient colour on the side away from the sun (MS2Light:
        // sun ambient * (1 - N.L)). As a sky: the ambient everywhere, plus the sun ambient over the half the sun does not
        // shine from, so a face turned from the sun sees about all of it and a sunlit face about half.
        // Radiance: a diffuse face under an even sky of radiance L reflects albedo * L, the client's albedo * ambient
        var ambL = Lin(ambG);
        var sunAmbL = Lin(sunAmbG) * 2f;
        sky.SetShaderParameter(PtDriver.Amb, new Vector3(ambL.R, ambL.G, ambL.B));
        sky.SetShaderParameter(PtDriver.SunAmb, new Vector3(sunAmbL.R, sunAmbL.G, sunAmbL.B));
        sky.SetShaderParameter(PtDriver.SunDirParam, d);
    }

    /// <summary>Every form of this class's shader, for the compile check.</summary>
    internal static System.Collections.Generic.IEnumerable<(string Name, string Code)> ShaderForms() { yield return ("Field.PtSky", PtDriver.SkyCode); }

    /// <summary>The path tracer's per field state: what it changed (restored when it turns off), the readiness wait, and the
    /// per frame inputs (fog and background to <see cref="PtEncode"/>; the sun, sky and lamps again when the day and night
    /// cycle, the server or a trigger changes them).</summary>
    sealed partial class PtDriver : Node
    {
        public static readonly StringName Amb = "amb", SunAmb = "sun_amb", SunDirParam = "sun_dir";

        internal const string SkyCode = @"shader_type sky;
uniform vec3 amb;
uniform vec3 sun_amb;
uniform vec3 sun_dir;   // the direction the sun's light travels
void sky() {
	float away = clamp(0.5 + 0.5 * dot(EYEDIR, sun_dir), 0.0, 1.0);
	COLOR = amb + sun_amb * away;
}
";

        readonly Field field;
        readonly PtEncode encode;
        readonly Godot.Collections.Array<CompositorEffect> rasterEffects;
        readonly Variant oldLayers;
        readonly bool oldTaa;
        readonly Viewport.Scaling3DModeEnum oldScaleMode;
        readonly float oldScale, oldRatio;
        readonly Godot.Environment.AmbientSource oldAmbientSource;
        readonly Godot.Environment.ReflectionSource oldReflected;
        readonly float oldAmbientEnergy, oldSkyContribution;
        readonly Sky oldSky;
        readonly Color oldSunColour;
        bool oldSunShadow;
        readonly float oldSunAngle;
        public void SetRasterSunShadow(bool on) => oldSunShadow = on;
        readonly uint oldSunMask;
        ShaderMaterial sky;
        Node3D lights;
        readonly FieldLights.Copies lightCopies = new();
        Light3D[] lampNodes;
        float[] lampDims;
        Vector4[] lampShown, lampShownAt;
        // the lamps whose light follows their lit parts' alpha controllers (NightLamps.GlowCycle), set each frame
        int[] cycling;
        // which lamp nodes are on, and how many lamp and light copy nodes are on (the effect glow lights' room; kept where
        // they change: Mirror, Cycle, MirrorOwn)
        bool[] lampOn;
        int lightsOn;
        bool ownOn;
        bool lit;
        int lightsVersion = -1;
        // the inputs the sun and sky were last fitted from
        (float, Color, Color, Color, int, Basis, float) litFrom;

        public PtDriver() { }

        public PtDriver(Field f)
        {
            Name = "PathTracing";
            field = f;
            var env = f.environment;
            var vp = f.GetViewport();
            oldLayers = ProjectSettings.GetSetting(TransparencyLayers);
            oldTaa = vp.UseTaa;
            oldScaleMode = vp.Scaling3DMode;
            // the root's scale carries ScreenMode.ContentRatio; one that changes while the trace runs is put back rescaled
            oldScale = vp.Scaling3DScale;
            oldRatio = ScreenMode.ContentRatio;
            oldAmbientSource = env.AmbientLightSource;
            oldReflected = env.ReflectedLightSource;
            oldAmbientEnergy = env.AmbientLightEnergy;
            oldSkyContribution = env.AmbientLightSkyContribution;
            oldSky = env.Sky;
            if (f.sunLight != null)
            {
                oldSunColour = f.sunLight.LightColor;
                oldSunShadow = f.sunLight.ShadowEnabled;
                oldSunAngle = f.sunLight.LightAngularDistance;
                oldSunMask = f.sunLight.LightCullMask;
            }
            // the blended surfaces (water, glass, effects, particles) draw rasterized over the trace, in gamma as the
            // client's; TAA off as before (engine fork bug 11, every primary ray missing under TAA, no longer reproduces on
            // this engine), except under native Ray Reconstruction, which takes the TAA resolve's place and needs its
            // sub-pixel camera jitter (without it the traced detail comes out smoothed); the client's fog comes from PtEncode
            int denoiser = PathTracer.DenoiserFor(Settings.PtRayReconstruction);
            bool rrUpscale = PathTracer.UpscaleFor(denoiser, Settings.PtRrUpscale);
            ProjectSettings.SetSetting(TransparencyLayers, 0);
            vp.UseTaa = denoiser == PathTracer.DenoiserRayReconstruction && !rrUpscale;
            // the traced image is drawn at the window size: the upscaler (FSR 1, RendererSettings.ApplyFsr) is off while it runs
            // (Ray Reconstruction upscaling sets its own scale below)
            if (!rrUpscale && (oldScaleMode != Viewport.Scaling3DModeEnum.Bilinear || oldScale != oldRatio))
            {
                vp.Scaling3DMode = Viewport.Scaling3DModeEnum.Bilinear;
                vp.Scaling3DScale = ScreenMode.ContentRatio;
            }
            env.FogEnabled = false;
            encode = new PtEncode(vp.GetViewportRid());
            rasterEffects = f.camera.Compositor?.CompositorEffects ?? new Godot.Collections.Array<CompositorEffect>(); // perf-ok: once per turn on, kept to restore
            var effects = new Godot.Collections.Array<CompositorEffect> { encode.Before }; // perf-ok: once per turn on, held by the compositor
            foreach (var e in rasterEffects) { if (e == f.bloom) effects.Add(encode); effects.Add(e); }
            if (!effects.Contains(encode)) effects.Add(encode);
            f.camera.Compositor = new Compositor { CompositorEffects = effects };
            // the denoiser: none, or Ray Reconstruction from the player's plugin, at full resolution or upscaling from half
            // (it takes the temporal upscaler's place, so the viewport asks for that one); a new field starts its history afresh
            if (rrUpscale)
            {
                vp.Scaling3DMode = Viewport.Scaling3DModeEnum.Fsr2;
                vp.Scaling3DScale = 0.5f * ScreenMode.ContentRatio;
            }
            PathTracer.Enable(env, true, denoiser: denoiser);
            if (denoiser != PathTracer.DenoiserNone) PathTracer.ResetDenoiser();
        }

        public override void _Process(double delta)
        {
            // turned off this frame (PtSet(false) ran before this node's turn): the node leaves at the frame's end, and setting
            // the flags again here would leave the raster frames on the traced bloom (Restore runs once)
            if (restored) return;
            // the engine rasterizes a frame when too much of it waits for a traced pipeline; the encode and the bloom ask per frame
            bool traced = encode.Traced;
            var f = field;
            if (f.bloom != null) f.bloom.TracedBy = encode;
            if (traced && !lit) Light();
            if (lit && f.sunLight != null)
            {
                if (FieldLights.Version != lightsVersion) Mirror();
                else if (cycling is { Length: > 0 }) Cycle();
                if (FieldLights.OwnLightShown != ownFrom || FieldLights.OwnDimmerShown != ownDimFrom) MirrorOwn();
                var from = Inputs();
                if (from != litFrom || f.sunLight.LightEnergy != sunEnergy) Fit(from);
            }
            if (glowOn && traced) GlowFrame(delta);   // effect glow lights (Field.PtGlow; off: never on)
            var env = f.environment;
            if (env.FogEnabled) env.FogEnabled = false;   // a fog change turns the environment's back on
            encode.Set(f.fogParams, f.fogColorShown, f.hfogShown, f.hfogColorShown, env.BackgroundColor.SrgbToLinear(),
                env.BackgroundMode == Godot.Environment.BGMode.Canvas, f.ptExposure);
        }

        float sunEnergy;

        (float, Color, Color, Color, int, Basis, float) Inputs() =>
            (field.lightScale, field.ambientColor, field.sunColor, field.sunAmbient,
                field.dayNightOn ? field.dayNightStep * 128 + field.dayNightBrightness : -1,   // the night brightness option moves the tint too
                field.sunLight.GlobalTransform.Basis, field.baseSunDim);

        void Fit((float, Color, Color, Color, int, Basis, float) from)
        {
            field.PtLight(sky);
            sunEnergy = field.sunLight.LightEnergy;
            litFrom = from;
        }

        /// <summary>The field's and effect lights' Godot copies follow the published rows (changed slots only), and the
        /// lamps' and glowing objects' lights the night share and light scale (up to FieldLights.TracedLampCap, picked spread
        /// out at load; the night lamp rows stay dark).</summary>
        void Mirror()
        {
            if (lights == null) field.AddChild(lights = new Node3D { Name = "PathTracedLights" });
            var lamps = field.ptLamps;
            FieldLights.Mirror(lights, lightCopies, lamps != null);
            if (lamps != null)
            {
                lampNodes ??= new Light3D[lamps.Count];
                lampDims ??= new float[lamps.Count];
                lampShown ??= new Vector4[lamps.Count];
                lampShownAt ??= new Vector4[lamps.Count];
                FieldLights.MirrorLamps(lights, lamps, lampNodes, lampDims, lampShown, lampShownAt, FrameRateClock.ShaderTime, field.ptFreezeAt);
                lampOn ??= new bool[lamps.Count];
                if (cycling == null)
                {
                    int n = 0;
                    for (int i = 0; i < lamps.Count; i++)
                        if (lamps[i].Cycle is { Frozen: false }) n++;
                    cycling = new int[n];
                    n = 0;
                    for (int i = 0; i < lamps.Count; i++)
                        if (lamps[i].Cycle is { Frozen: false }) cycling[n++] = i;
                }
            }
            lightsVersion = FieldLights.Version;
            CountLights();
        }

        // the lamp and light copy nodes on now (after a Mirror: the rows or the night share changed, not each frame)
        void CountLights()
        {
            int n = 0;
            foreach (var c in lightCopies.Nodes) if (c != null && c.Visible) n++;
            if (lampNodes != null)
                for (int i = 0; i < lampNodes.Length; i++)
                    if (lampOn[i] = lampNodes[i] != null && lampNodes[i].Visible) n++;
            lightsOn = n;
        }

        /// <summary>The traced lights of the glowing objects whose lit parts fade on their alpha controllers (a signal's lenses,
        /// NightLamps.GlowCycle) follow those parts at the shaders' scene time (FrameRateClock.ShaderTime), each frame.</summary>
        void Cycle()
        {
            var lamps = field.ptLamps;
            float time = FrameRateClock.ShaderTime;
            foreach (int i in cycling)
            {
                var was = lampShown[i];
                FieldLights.CycleLamp(lamps[i], lampNodes[i], lampDims[i], time, field.ptFreezeAt, ref lampShown[i], ref lampShownAt[i]);
                // CycleLamp sets the node on (energy above 0) exactly when what it shows changed
                if (lampNodes[i] == null || lampShown[i] == was) continue;
                bool on = lampShown[i].X > 0;
                if (on != lampOn[i]) { lampOn[i] = on; lightsOn += on ? 1 : -1; }
            }
        }

        OmniLight3D own;
        Vector4 ownFrom;
        float ownDimFrom;

        /// <summary>The own character's night light (<see cref="FieldLights.SetOwnLight"/>) as a traced light: shadowless as its
        /// raster term, no distance decay but the range's fade (the raster term's (1 - d^2 / r^2)^2 window), its colour in
        /// linear light. Set only when the raster term's inputs change.</summary>
        void MirrorOwn()
        {
            var v = ownFrom = FieldLights.OwnLightShown;
            float dim = ownDimFrom = FieldLights.OwnDimmerShown;
            if (v.W <= 0f || dim <= 0f)
            {
                if (own != null) own.Visible = false;
                ownOn = false;
                return;
            }
            if (lights == null) field.AddChild(lights = new Node3D { Name = "PathTracedLights" });
            if (own == null) lights.AddChild(own = new OmniLight3D { Name = "OwnLight", ShadowEnabled = false, OmniAttenuation = 0f });
            var c = Ms2.Formats.World.DayNight.OwnLightColour * dim;
            float m = Mathf.Max(c.X, Mathf.Max(c.Y, c.Z));
            own.LightColor = new Color(c.X / m, c.Y / m, c.Z / m);
            own.LightEnergy = m * OwnTracedEnergy;
            own.OmniRange = v.W;
            own.GlobalPosition = new Vector3(v.X, v.Y, v.Z);
            own.Visible = true;
            ownOn = true;
        }

        /// <summary>The traced own light's energy per unit of its raster colour. The raster term adds its colour to a lit gamma
        /// value, which a linear light cannot follow at every albedo: this lands the traced pool near the raster one's on Tria's
        /// floor at midnight (luma added within 60, 150 and 300 px of the character: raster 15, 9, 3; traced 13, 10, 4).</summary>
        const float OwnTracedEnergy = 1.25f;

        /// <summary>The traced shaders are built: the sun, sky and lamps switch to the tracer's forms.</summary>
        void Light()
        {
            lit = true;
            var env = field.environment;
            sky = new ShaderMaterial { Shader = new Shader { Code = SkyCode } };
            env.Sky = new Sky { SkyMaterial = sky, ProcessMode = Sky.ProcessModeEnum.Realtime, RadianceSize = Sky.RadianceSizeEnum.Size64 };
            env.AmbientLightSource = Godot.Environment.AmbientSource.Sky;
            env.ReflectedLightSource = Godot.Environment.ReflectionSource.Sky;
            env.AmbientLightEnergy = 1f;
            env.AmbientLightSkyContribution = 1f;
            if (field.sunLight != null) Fit(Inputs());
            Mirror();
            GlowStart();
        }

        /// <summary>The field leaves (a field change, the scene's end) with tracing on: the encode pass's GPU resources and
        /// the project and viewport settings go back as at <see cref="PtSet"/>(false), so the next field starts from them.</summary>
        public override void _ExitTree() => Restore();

        bool restored;

        /// <summary>Puts back what the driver changed and frees the encode pass; once (turning off, then the node's exit).</summary>
        public void Restore()
        {
            if (restored) return;
            restored = true;
            var f = field;
            var env = f.environment;
            PathTracer.Enable(env, false);
            if (f.bloom != null) f.bloom.TracedBy = null;
            encode.Release();
            f.camera.Compositor = new Compositor { CompositorEffects = rasterEffects };
            ProjectSettings.SetSetting(TransparencyLayers, oldLayers);
            f.GetViewport().UseTaa = oldTaa;
            f.GetViewport().Scaling3DMode = oldScaleMode;
            f.GetViewport().Scaling3DScale = Ms2.Formats.Options.UiRaster.Rescale3D(oldScale, oldRatio, ScreenMode.ContentRatio);
            env.FogEnabled = f.fogParams.W == 0f;   // as last set: a fog effect or the telescope may have changed it meanwhile
            env.Sky = oldSky;
            env.AmbientLightSource = oldAmbientSource;
            env.ReflectedLightSource = oldReflected;
            env.AmbientLightEnergy = oldAmbientEnergy;
            env.AmbientLightSkyContribution = oldSkyContribution;
            if (f.sunLight != null)
            {
                f.sunLight.LightColor = oldSunColour;
                f.sunLight.ShadowEnabled = oldSunShadow;
                RenderingServer.GlobalShaderParameterSet("ms2_sun_shadow", oldSunShadow ? 1f : 0f);
                if (oldSunShadow) f.RefitSunBlur();
                f.skySight?.SetNight(f.dayNightOn ? f.dayNightState.Night : 0f);
                f.sunLight.LightAngularDistance = oldSunAngle;
                f.sunLight.LightCullMask = oldSunMask;
            }
            GlowStop();
            lights?.QueueFree();
            lights = null;
            own = null;
            ownOn = false;
        }
    }
}

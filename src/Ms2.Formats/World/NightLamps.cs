using Ms2.Formats.Model;

namespace Ms2.Formats.World;

/// <summary>
/// The night point lights the day and night cycle (our own graphics option, <see cref="DayNight"/>) gives the lamps of a cycle
/// field that carry no light of their own: a small warm light at the lamp's head, dark by day and faded in with the night
/// (<see cref="DayNight.Glow"/>). The client has no night; the rule is our own:
/// <list type="bullet">
/// <item>A lamp is a placed map model <see cref="NightGlow.LampModel"/> names; its light is warm (<see cref="Colour"/>) and
/// reaches by its head height (<see cref="RangeFor"/>).</item>
/// <item>Any other placed map model with parts that light themselves (a glow map or an additive part,
/// <see cref="NightGlow.LightTexture"/>: the taxi station's sign, lit windows, shop signs, gems, signal lights) gets one
/// too, at the centre of those parts, when they are lit enough (<see cref="GlowColour"/>): its own colour, from the lit
/// texels of their textures (a grey one warm, as a lamp), and a reach by their size (<see cref="RangeForSize"/>).</item>
/// <item>One whose head lies within reach of one of the field's own point or spot lights, or with one of those within its
/// own reach, already has its light and gets none.</item>
/// <item>At most <see cref="CapFor"/> per field (<see cref="Cap"/>, and never into the slots the effect lights keep,
/// <see cref="EffectReserve"/>), picked spread out (farthest point first, from the first lamp in xblock order), so the
/// light count and the per-pixel cost stay bounded whatever the lamp count.</item>
/// <item>A receiver takes at most the <see cref="PerDraw"/> nearest that reach it (<see cref="FieldLightSet.Unlit"/>); an
/// entity outside the relight takes the ones that reach it. They never take a field light's or an effect light's place.</item>
/// </list>
/// Added only when the option is on and the cycle runs on the field, so with it off the field's lights are as the client's.
/// </summary>
public static class NightLamps
{
    /// <summary>One lamp or glowing object: its head (client space, Z up), the light's reach there, its colour (null: the
    /// lamps' warm <see cref="NightLamps.Colour"/>), the radius of its own lit parts around the head (field units, 0: not
    /// known) and what those parts emit at full night (linear rgb, their mean over the parts' surface,
    /// Pixels.GlowTexels.Emitted; null: not known): the path tracer's light is a sphere of that size giving off that
    /// (<see cref="Emitter(Lamp, double, float, double)"/>). A glowing object whose lit parts fade on their alpha controllers
    /// (a traffic signal's lenses) also carries those parts (<see cref="GlowCycle"/>): the path tracer's light follows the
    /// parts the field shows lit, as does the raster's lamp grid (<see cref="LampGrid.CycleAt"/>). <paramref name="Surface"/> is the lit parts'
    /// surface (field units squared, the sum of their triangles; 0: not known, the sphere's). <paramref name="Sight"/>: which
    /// ways the light leaves the lamp's own model, its other parts shutting the rest in (<see cref="LampGrid.Sight"/>, the
    /// raster's lamp grid; null: every way). <paramref name="Drop"/>: the head's height over the lamp's own base, the ground
    /// it stands on (field units; 0: not known). <paramref name="Glow"/>: the light source behind what the lit parts show, for
    /// the path tracer only (linear rgb, as <paramref name="Emit"/> but each texel's brightest channel through the camera's
    /// grey curve inverted, Pixels.GlowTexels.Emitted's scene, as a share of the camera's white; null: not read):
    /// <see cref="ForTracer"/> lights the tracer with it.</summary>
    public readonly record struct Lamp(Vec3 Head, float Range, float[] Colour = null, float Size = 0, float[] Emit = null,
        GlowCycle Cycle = null, float Surface = 0, float[] Sight = null, float Drop = 0, float[] Glow = null)
    {
        /// <summary>A glowing object (its own colour, lit day and night), not a lamp (lit at night only).</summary>
        public bool DayLit => Colour != null;

        /// <summary>The surface that gives off <see cref="Emit"/> (field units squared): <see cref="Surface"/>, else the
        /// sphere of <see cref="Size"/>.</summary>
        public double LitSurface => Surface > 0 ? Surface : 4 * Math.PI * Size * Size;
    }

    /// <summary>How much brighter a lamp's light source is than its art shows it, one number for every lamp and glowing
    /// object (the path tracer's lights, <see cref="Emitter(Lamp, double, float, double)"/>). The art's lit parts are drawn at most
    /// white, as a display shows them, while a real lamp is thousands of times brighter than the street it lights; this
    /// gives that back. 1 would be the art's own brightness taken as the light's.</summary>
    public const float TracedScale = 500f;

    /// <summary>The path tracer's scale for a glowing object's light (<see cref="Lamp.DayLit"/>, its <see cref="Lamp.Glow"/>),
    /// as <see cref="TracedScale"/> is the lamps'. The glow takes each texel back through the camera's curve, a share of the
    /// camera's white, where a lamp's emission is its art as drawn: the two stand on different footings. Fitted on the
    /// path traced ring 0-1 m around the glowing objects of two fields' night scenes against the raster's (log-interpolated
    /// between runs at 2000 and 4000): a traffic signal 2830 (raster 41: 38 at 2000, 44 at 4000) and two lit wood boxes
    /// 2520 and 3170 (66: 61, 76; 89: 85, 91); the median, rounded. A glow is never more than its drawn art gives on
    /// <see cref="TracedScale"/> (<see cref="TracerEmit"/>).</summary>
    public const float DayLitScale = 2800f;

    // whether the path tracer lights lamp by its glow (ForTracer, TracerEmit)
    static bool UsesGlow(Lamp lamp) => lamp.DayLit && lamp.Glow is { Length: 3 };

    // a glow on TracedScale's footing: times DayLitScale / TracedScale, at most the drawn emission's brightest channel (the
    // hue the glow's own)
    static float[] OnTracedScale(float[] glow, float[] drawn)
    {
        float k = DayLitScale / TracedScale, top = Math.Max(glow[0], Math.Max(glow[1], glow[2]));
        if (drawn is { Length: 3 } && top > 0) k = Math.Min(k, Math.Max(drawn[0], Math.Max(drawn[1], drawn[2])) / top);
        return new[] { glow[0] * k, glow[1] * k, glow[2] * k };
    }

    /// <summary>What the path tracer's light of <paramref name="lamp"/> gives off, on <see cref="TracedScale"/>'s footing:
    /// a glowing object's <see cref="Lamp.Glow"/> at <see cref="DayLitScale"/>, else its <see cref="Lamp.Emit"/>. The glow is
    /// at most the drawn <see cref="Lamp.Emit"/>'s brightest channel: art drawn near white says only that the scene was at
    /// least the camera's white, and the lamps' footing stands for it (mid-tone art falls well under it). The pick
    /// (<see cref="Traced"/>) ranks by it and <see cref="ForTracer"/> lights by it.</summary>
    public static float[] TracerEmit(Lamp lamp) => UsesGlow(lamp) ? OnTracedScale(lamp.Glow, lamp.Emit) : lamp.Emit;

    /// <summary>
    /// The lamp the path tracer lights (FieldLights.MirrorLamps, CycleLamp): a glowing object giving off its
    /// <see cref="Lamp.Glow"/> at <see cref="DayLitScale"/> rather than what its art shows (<see cref="Lamp.Emit"/>), its
    /// cycle's parts too (<see cref="GlowCycle.ForTracer"/>). The art draws a light at most white, the camera's curve
    /// (PtTone) having rolled it off: a texel drawn white stands for a source at least the camera's white, one drawn mid
    /// grey for one about a sixteenth of it, so each object's light follows its own art's texels. The glow inverts the
    /// grey curve on each texel's brightest channel, the hue kept (not the shader's per-channel inverse), at exposure 1:
    /// the field's exposure is not known per texel and the scale stands for it. A lamp without <see cref="Lamp.Glow"/>, and
    /// a night lamp (not <see cref="Lamp.DayLit"/>: its head is the light source <see cref="TracedScale"/> was fitted on,
    /// the art drawing its night glow), are returned as they are.
    /// </summary>
    public static Lamp ForTracer(Lamp lamp) =>
        UsesGlow(lamp) ? lamp with { Emit = TracerEmit(lamp), Cycle = lamp.Cycle?.ForTracer() } : lamp;

    /// <summary>The traced light's reach ends where it gives a white surface facing it this much (linear): on a dark night
    /// surface about one 8-bit step of the displayed colour (1/1024 linear is 3/255 from black), under one on a lit one.</summary>
    public const double TracedFloor = 1.0 / 1024;

    /// <summary>A lamp's light in the path tracer: its colour (linear, the brightest channel 1), its energy (the brightness,
    /// linear, it gives a white surface facing it one metre away) and its reach (field units).</summary>
    public readonly record struct TracedLight(float[] Colour, double Energy, double Range);

    /// <summary>
    /// A lamp's light in the path tracer, as a physical light: a sphere of the lamp's lit parts (<see cref="Lamp.Size"/>, r)
    /// whose surface shows what the art emits (<see cref="Lamp.Emit"/>, L, linear), falling off by the inverse square of
    /// the distance outside it. Such a sphere lights a surface facing it d away by pi L r^2 / d^2, and a Lambert surface of
    /// albedo a shows a L r^2 / d^2 of it: the energy (at one metre) is L r^2 in metres, times <see cref="TracedScale"/>, the
    /// one scale for every lamp. The power is the lit parts' own (<see cref="Lamp.LitSurface"/>, S): a body of surface S
    /// shows S / 4 of it to every side on average (a convex one exactly), as a sphere of r^2 = S / (4 pi), so a lamp whose lit
    /// part is a post or a pane gives the light of its surface, not of the sphere around it. <paramref name="dim"/> is the light's dimmer in the client's gamma terms (the HDR light
    /// scale times the night share, as the art's glow fades with it), so the light takes it to the power 2.2. The reach
    /// ends where the light falls under <see cref="TracedFloor"/>, at least the sphere's diameter.
    /// <paramref name="metresPerUnit"/> is the tracer's metres per field unit; <paramref name="scale"/> the one scale. Null without a size or an emission, or dark.
    /// </summary>
    public static TracedLight? Emitter(Lamp lamp, double metresPerUnit, float dim, double scale = TracedScale)
    {
        if (lamp.Emit is not { Length: 3 } e) return null;
        var colour = new float[3];
        double energy = lamp.Size > 0 ? Power(e, lamp.LitSurface, metresPerUnit, dim, scale, colour) : 0;
        if (energy <= 0) return null;
        double range = Math.Max(Math.Sqrt(energy / TracedFloor) / metresPerUnit, 2.0 * lamp.Size);
        return new TracedLight(colour, energy, range);
    }

    /// <summary>A lamp's light as the path tracer's engine light takes it (FieldLights.PlaceTraced): an omni light at
    /// <paramref name="At"/> (Godot's y-up, field units) of <paramref name="Size"/> (field units, the sphere of the lit parts),
    /// reaching <paramref name="Range"/> (field units) with the inverse square (<paramref name="Attenuation"/> 2), its colour
    /// (linear) and energy (at one metre) the tracer's (<see cref="Emitter(Lamp, double, float, double)"/>).</summary>
    public readonly record struct TracedOmni(Vec3 At, float Size, float Range, float Attenuation, float[] Colour, float Energy);

    /// <summary>The engine light the path tracer gives <paramref name="lamp"/> at <paramref name="metresPerUnit"/> and
    /// <paramref name="dim"/> (<see cref="Emitter(Lamp, double, float, double)"/>); null without one.</summary>
    public static TracedOmni? Omni(Lamp lamp, double metresPerUnit, float dim) =>
        Emitter(lamp, metresPerUnit, dim) is { } t ? Omni(lamp, t) : null;

    /// <summary>The engine light of <paramref name="lamp"/> whose tracer light is <paramref name="t"/>.</summary>
    public static TracedOmni Omni(Lamp lamp, TracedLight t) =>
        new(LampGrid.YUp(lamp.Head), lamp.Size, (float)t.Range, 2f, t.Colour, (float)t.Energy);

    /// <summary>The energy of <see cref="Emitter(Lamp, double, float, double)"/> for a lit surface of <paramref name="surface"/>
    /// (field units squared) emitting <paramref name="emit"/>, its colour (the brightest channel 1) into
    /// <paramref name="colour"/>; 0 when dark.</summary>
    public static double Power(ReadOnlySpan<float> emit, double surface, double metresPerUnit, float dim, double scale, Span<float> colour)
    {
        colour.Clear();
        if (surface <= 0 || dim <= 0) return 0;
        float max = MathF.Max(emit[0], MathF.Max(emit[1], emit[2]));
        if (max <= 0) return 0;
        double r2 = surface / (4 * Math.PI) * metresPerUnit * metresPerUnit;
        double energy = scale * max * r2 * Math.Pow(dim, 2.2);
        if (energy <= 1e-6) return 0;
        for (int i = 0; i < 3; i++) colour[i] = emit[i] / max;
        return energy;
    }

    /// <summary>
    /// The lit parts of a glowing object at least one of which the shaders fade on its NiAlphaController (a traffic signal's
    /// red and green lenses): each part's emission (<see cref="Pixels.GlowTexels.Emitted"/>, each channel at most 1), its
    /// weight (its surface, as <see cref="Lamp.Emit"/> weighs it) and its alpha, from the controller at the scene time
    /// (<see cref="FloatAnim.At"/>) or its material's own. What the object emits then is the parts' emission times their
    /// alpha, over the surface of every part (<see cref="EmitAt"/>): a dark lens gives no light, every part lit gives
    /// <see cref="Lamp.Emit"/>. <see cref="Frozen"/>: a static entity's controllers hold at the field's add time. Each part
    /// may also carry where its light stands (<see cref="Part.At"/>, field z-up: just outside an open lens, off its housing, or
    /// a closed part's centre, <see cref="Lens"/>), that light's size (<see cref="Part.Size"/>; 0: none known), which
    /// <see cref="LightAt"/> follows, and which ways that light leaves the object's own model (<see cref="Part.Sight"/>, the
    /// raster's, <see cref="LampGrid.Sight"/> from <see cref="Part.At"/>; null: every way).
    /// </summary>
    public sealed class GlowCycle
    {
        public readonly record struct Part(float[] Emit, float Weight, AlphaAnim Anim, float Alpha, Vec3 At = default, float Size = 0,
            float[] Sight = null, bool Open = false, float[] Glow = null);

        public readonly Part[] Parts;
        public readonly bool Frozen;
        readonly float weights;

        /// <summary>The cycle of a glowing object's lit parts, or null when the shaders fade none of them.</summary>
        public static GlowCycle Of(IReadOnlyList<Part> parts, bool frozen) => AnyFades(parts) ? new GlowCycle(parts.ToArray(), frozen) : null;

        /// <summary>Whether the shaders fade one of <paramref name="parts"/> (<see cref="Of"/> then makes a cycle).</summary>
        public static bool AnyFades(IReadOnlyList<Part> parts)
        {
            foreach (var p in parts)
                if (Fades(p.Anim)) return true;
            return false;
        }

        /// <summary>The cycle the path tracer lights (<see cref="NightLamps.ForTracer"/>): each part giving off its
        /// <see cref="Part.Glow"/> at <see cref="DayLitScale"/>, at most its drawn <see cref="Part.Emit"/> (a part without one
        /// keeps its <see cref="Part.Emit"/>).</summary>
        public GlowCycle ForTracer()
        {
            var parts = new Part[Parts.Length];
            for (int i = 0; i < parts.Length; i++)
                parts[i] = Parts[i].Glow is { Length: 3 } g ? Parts[i] with { Emit = OnTracedScale(g, Parts[i].Emit) } : Parts[i];
            return new GlowCycle(parts, Frozen);
        }

        public GlowCycle(Part[] parts, bool frozen)
        {
            Parts = parts;
            Frozen = frozen;
            foreach (var p in parts) weights += p.Weight;
        }

        // the shaders run a controller with keys (ModelBuilder.SetAlphaAnim); one without keeps the material's alpha
        static bool Fades(AlphaAnim a) => a is { Times.Length: > 0 } && a.Values?.Length == a.Times.Length;

        /// <summary>What the parts emit at scene time <paramref name="time"/> (seconds), linear rgb, into <paramref name="rgb"/>.</summary>
        public void EmitAt(float time, Span<float> rgb)
        {
            float r = 0, g = 0, b = 0;
            foreach (var p in Parts)
            {
                float a = Math.Clamp(Fades(p.Anim) ? p.Anim.At(time) : p.Alpha, 0f, 1f) * p.Weight;
                r += a * p.Emit[0]; g += a * p.Emit[1]; b += a * p.Emit[2];
            }
            float over = MathF.Max(weights, 1e-12f);
            rgb[0] = r / over; rgb[1] = g / over; rgb[2] = b / over;
        }

        /// <summary>Where the light of the parts lit at scene time <paramref name="time"/> (seconds) stands and its size: the
        /// lit parts' own lights (<see cref="Part.At"/>, <see cref="Part.Size"/>), weighted by what each emits then (its alpha
        /// times its weight times its brightest channel), so the light is the lens shown lit. False while no part with a known
        /// place is lit (the light is dark then, or none of them has one).</summary>
        public bool LightAt(float time, out Vec3 at, out float size) => LightAt(time, out at, out size, default);

        /// <summary><see cref="LightAt(float, out Vec3, out float)"/>, and into <paramref name="sight"/> (four floats, when
        /// given) the lit parts' sights (<see cref="Part.Sight"/>, null: open every way) weighted the same: the sight is linear
        /// in its terms (L1), so two lenses lit at once give their mean.</summary>
        public bool LightAt(float time, out Vec3 at, out float size, Span<float> sight)
        {
            double x = 0, y = 0, z = 0, s = 0, sum = 0, v0 = 0, vx = 0, vy = 0, vz = 0;
            foreach (var p in Parts)
            {
                if (p.Size <= 0) continue;
                double w = Math.Clamp(Fades(p.Anim) ? p.Anim.At(time) : p.Alpha, 0f, 1f) * p.Weight
                    * MathF.Max(p.Emit[0], MathF.Max(p.Emit[1], p.Emit[2]));
                if (w <= 0) continue;
                x += w * p.At.X; y += w * p.At.Y; z += w * p.At.Z; s += w * p.Size; sum += w;
                if (p.Sight is { Length: 4 } v) { v0 += w * v[0]; vx += w * v[1]; vy += w * v[2]; vz += w * v[3]; }
                else v0 += w;
            }
            if (sum <= 0) { at = default; size = 0; return false; }
            at = new Vec3(x / sum, y / sum, z / sum);
            size = (float)(s / sum);
            if (sight.Length >= 4)
            {
                sight[0] = (float)(v0 / sum); sight[1] = (float)(vx / sum); sight[2] = (float)(vy / sum); sight[3] = (float)(vz / sum);
            }
            return true;
        }

        /// <summary>
        /// Where a lit part's light stands (<see cref="Part.At"/>, field z-up) from its triangles <paramref name="triangles"/>
        /// (nine floats each, placed, the field's z-up), its bound's centre <paramref name="centre"/> and its light's size
        /// <paramref name="size"/> (the bound's radius): an open lens (its triangles' summed normal more than a quarter of
        /// their area) pushes it out along that normal, turned away from the housing <paramref name="housing"/> (the model's
        /// sphere centre), past its farthest vertex that way plus the size, so the light's sphere stands just outside the lens
        /// and its own housing never shuts it in; a closed part (its normals cancel: a bulb, a cube) keeps it at its centre,
        /// as the tracer's lit parts never shut in their own light. <paramref name="open"/>: which of the two it was.
        /// </summary>
        public static Vec3 Lens(ReadOnlySpan<float> triangles, Vec3 centre, float size, Vec3 housing, out bool open)
        {
            double nx = 0, ny = 0, nz = 0, area = 0;
            for (int i = 0; i + 8 < triangles.Length; i += 9)
            {
                double ax = triangles[i + 3] - triangles[i], ay = triangles[i + 4] - triangles[i + 1], az = triangles[i + 5] - triangles[i + 2];
                double bx = triangles[i + 6] - triangles[i], by = triangles[i + 7] - triangles[i + 1], bz = triangles[i + 8] - triangles[i + 2];
                double cx = ay * bz - az * by, cy = az * bx - ax * bz, cz = ax * by - ay * bx;
                nx += cx; ny += cy; nz += cz;
                area += Math.Sqrt(cx * cx + cy * cy + cz * cz);
            }
            double len = Math.Sqrt(nx * nx + ny * ny + nz * nz);
            open = len > 0 && len > 0.25 * area;
            if (!open) return centre;
            var n = new Vec3(nx / len, ny / len, nz / len);
            var away = centre - housing;
            if (n.X * away.X + n.Y * away.Y + n.Z * away.Z < 0) n = n * -1;
            double surface = 0;
            for (int k = 0; k + 2 < triangles.Length; k += 3)
                surface = Math.Max(surface, (triangles[k] - centre.X) * n.X + (triangles[k + 1] - centre.Y) * n.Y + (triangles[k + 2] - centre.Z) * n.Z);
            return centre + n * (surface + size);
        }
    }

    /// <summary>The most night lamp lights a field gets.</summary>
    public const int Cap = 12;
    /// <summary>The light slots left free for the effect lights (FieldLightSet.Effects).</summary>
    public const int EffectReserve = 12;
    /// <summary>The most night lamp lights one receiver takes.</summary>
    public const int PerDraw = 2;
    /// <summary>The lamp light's colour (warm), before the night share and the HDR light scale.</summary>
    public static readonly float[] Colour = { 1.6f, 1.15f, 0.65f };
    /// <summary>The attenuation's quadratic term times the range squared: the light is 1 / (1 + this) at its range.</summary>
    public const float Falloff = 16f;
    /// <summary>The reach from a lamp's head height: twice it, within these bounds (field units).</summary>
    public const float MinRange = 300f, MaxRange = 900f;

    /// <summary>The light's reach for a head <paramref name="height"/> units over the lamp's base.</summary>
    public static float RangeFor(float height) => Math.Clamp(2f * height, MinRange, MaxRange);

    /// <summary>A glowing object's light reach: this times the radius of its glowing parts, within
    /// <see cref="MinGlowRange"/> and <see cref="MaxRange"/>.</summary>
    public const float GlowReach = 3f, MinGlowRange = 250f;

    /// <summary>The light's reach for glowing parts of <paramref name="radius"/> (field units).</summary>
    public static float RangeForSize(float radius) => Math.Clamp(GlowReach * radius, MinGlowRange, MaxRange);

    /// <summary>The least lit share times brightness (<see cref="Pixels.GlowTexels.Result"/>) a glowing part needs for a light:
    /// a door frame's few lit texels or a shop wall's thin trim give none.</summary>
    public const float MinGlow = 0.005f;
    /// <summary>A glowing object's light at its brightest channel (the lamps' is <see cref="Colour"/>'s 1.6).</summary>
    public const float GlowStrength = 1.6f;
    /// <summary>The saturation ((max - min) / max) below which a glow's light is the lamps' warm colour and above which it is
    /// fully its own (a grey window glow lights warm, a blue gem blue).</summary>
    public const float GreyBelow = 0.15f, OwnAbove = 0.5f;

    /// <summary>Whether a glowing part with these lit texels is lit enough for a light (<see cref="MinGlow"/>).</summary>
    public static bool Glows(Pixels.GlowTexels.Result lit) => lit.Share * MathF.Max(lit.R, MathF.Max(lit.G, lit.B)) >= MinGlow;

    /// <summary>The light colour of a glowing part from its lit texels, or null when too little of it is lit
    /// (<see cref="Glows"/>).</summary>
    public static float[] GlowColour(Pixels.GlowTexels.Result lit)
    {
        float max = MathF.Max(lit.R, MathF.Max(lit.G, lit.B)), min = MathF.Min(lit.R, MathF.Min(lit.G, lit.B));
        if (max <= 0f || !Glows(lit)) return null;
        float sat = (max - min) / max;
        float own = Math.Clamp((sat - GreyBelow) / (OwnAbove - GreyBelow), 0f, 1f);
        own = own * own * (3f - 2f * own);
        float warmMax = MathF.Max(Colour[0], MathF.Max(Colour[1], Colour[2]));
        var c = new float[3];
        Span<float> rgb = stackalloc float[] { lit.R, lit.G, lit.B };
        for (int k = 0; k < 3; k++)
            c[k] = GlowStrength * ((1f - own) * Colour[k] / warmMax + own * rgb[k] / max);
        return c;
    }

    /// <summary>How many night lamp lights <paramref name="set"/> can take.</summary>
    public static int CapFor(FieldLightSet set) => Math.Clamp(FieldLightSet.MaskBits - EffectReserve - set.Lights.Count, 0, Cap);

    /// <summary>Whether one of the field's own lights reaches the lamp head at <paramref name="head"/>, or lies within the
    /// lamp's own <paramref name="range"/>.</summary>
    public static bool HasOwnLight(FieldLightSet set, Vec3 head, float range = 0f)
    {
        foreach (var l in set.Lights)
            if (!l.Night && Distance(l.Position, head) < MathF.Max(l.Range, range)) return true;
        return false;
    }

    /// <summary>Adds the night lamp lights of <paramref name="lamps"/> (in xblock order) to <paramref name="set"/>, after its own
    /// lights; returns how many. Each starts at full dimmer; FieldLights scales it by the night share.</summary>
    public static int Add(FieldLightSet set, IReadOnlyList<Lamp> lamps)
    {
        if (set.NightLights != 0) throw new InvalidOperationException("night lamps already added");
        int cap = CapFor(set);
        if (cap == 0) return 0;
        foreach (var lamp in Spread(Free(set, lamps), cap))
        {
            set.Lights.Add(Light(lamp, set.Lights.Count));
            set.RowLamps.Add(lamp);
            set.NightLights++;
        }
        return set.NightLights;
    }

    /// <summary>The lamps of <paramref name="lamps"/> (in xblock order) that get a light: those without one of the field's own
    /// (<see cref="HasOwnLight"/>).</summary>
    public static List<Lamp> Free(FieldLightSet set, IReadOnlyList<Lamp> lamps)
    {
        var free = new List<Lamp>();
        foreach (var l in lamps)
            if (!HasOwnLight(set, l.Head, l.Range)) free.Add(l);
        return free;
    }

    /// <summary>At most <paramref name="cap"/> of <paramref name="free"/>, picked spread out: farthest point first, each next
    /// lamp the one farthest from those picked (the first in order on a tie), from the first.</summary>
    public static List<Lamp> Spread(List<Lamp> free, int cap)
    {
        var picked = new List<Lamp>(Math.Min(cap, free.Count));
        if (free.Count == 0) return picked;
        var near = new float[free.Count];
        Array.Fill(near, float.MaxValue);
        int pick = 0;
        for (int n = 0; n < cap && n < free.Count; n++)
        {
            var lamp = free[pick];
            picked.Add(lamp);
            near[pick] = -1f;
            int next = -1;
            for (int i = 0; i < free.Count; i++)
            {
                if (near[i] < 0f) continue;
                near[i] = MathF.Min(near[i], Distance(free[i].Head, lamp.Head));
                if (next < 0 || near[i] > near[next]) next = i;
            }
            if (next < 0) break;
            pick = next;
        }
        return picked;
    }

    /// <summary>A lamp's light row in slot <paramref name="index"/>: a point light at its head, its colour at full dimmer, and
    /// the attenuation that falls to 1 / (1 + <see cref="Falloff"/>) at its reach.</summary>
    public static FieldLight Light(Lamp lamp, int index) => new()
    {
        Index = index, Night = true, Position = lamp.Head, Direction = new Vec3(1, 0, 0), Range = lamp.Range,
        Dimmer = 1f, Diffuse = (float[])(lamp.Colour ?? Colour).Clone(), Ambient = new float[3], Specular = new float[3],
        Constant = 1f, Linear = 0f, Quadratic = Falloff / (lamp.Range * lamp.Range), OuterCos = -1f, InnerCos = -1f, Exponent = 1f,
    };

    /// <summary>
    /// The path tracer's form (our own optional path traced mode): every lamp and glowing object without a field light of its
    /// own gets its light, up to <paramref name="cap"/> rather than <see cref="Cap"/> (the tracer samples its lights rather
    /// than looping over them per pixel, and has no light mask whose slots the effect lights need, but its light buffer has a
    /// size), from the same candidates, rule and light as the raster's, picked spread out and by power
    /// (<see cref="SpreadByPower"/>). A glowing object's glow map is lit by day as by night, so its light is too
    /// (<see cref="Lamp.DayLit"/>); a lamp's head lights only at night, so its light takes the night share as the raster's.
    /// The pick ranks each by the light the tracer gives it (<see cref="TracerEmit"/>); the lamps come back as they are.
    /// </summary>
    public static List<Lamp> Traced(FieldLightSet set, IReadOnlyList<Lamp> lamps, int cap) =>
        SpreadByPower(Free(set, lamps), cap, TracerEmit);

    /// <summary>Whether entity <paramref name="e"/> (its model <paramref name="model"/> from <paramref name="archive"/>) can be
    /// one of the path tracer's lamps or glowing objects: not when it plays through the effect runtime
    /// (<see cref="FieldEntity.PlaysAsEffect"/>: the aurora, the light effects). The effects draw it, translucent, its alpha
    /// on its controllers and shown by the time of day, so it is not part of the traced field: the tracer has no surface of
    /// it to give its light off, and an emitter over its whole glowing area lit the field day and night (a 32 m aurora
    /// 45 m from an arena, 4 of them, the arena's brightest light by day). An effect's own light is the effect runtime's.</summary>
    public static bool LightsTracer(FieldEntity e, string archive, ModelData model) => !e.PlaysAsEffect(archive, model);

    /// <summary>At most <paramref name="cap"/> of <paramref name="free"/> for the path tracer, picked as <see cref="Spread"/>
    /// with each lamp's distance weighted by its reach: the square root of its traced light's power at full dimmer
    /// (<see cref="Power"/>, the distance at which it lights a surface by a given amount), the median reach for a lamp whose
    /// emission is not known. The brightest first, each next the one whose distance to those picked times its reach is the
    /// largest (the first in order on a tie): a bright lamp beside dim ones is kept and they go, where <see cref="Spread"/>
    /// would keep the first of them. Equal reaches pick as <see cref="Spread"/>.</summary>
    public static List<Lamp> SpreadByPower(List<Lamp> free, int cap) => SpreadByPower(free, cap, l => l.Emit);

    /// <summary><see cref="SpreadByPower(List{Lamp}, int)"/> with each lamp's emission from <paramref name="emission"/>.</summary>
    public static List<Lamp> SpreadByPower(List<Lamp> free, int cap, Func<Lamp, float[]> emission)
    {
        var picked = new List<Lamp>(Math.Min(cap, free.Count));
        if (free.Count == 0 || cap <= 0) return picked;
        var reach = new double[free.Count];
        var known = new List<double>(free.Count);
        Span<float> colour = stackalloc float[3];
        for (int i = 0; i < free.Count; i++)
        {
            var l = free[i];
            if (emission(l) is not { Length: 3 } e) { reach[i] = double.NaN; continue; }
            reach[i] = l.Size > 0 ? Math.Sqrt(Power(e, l.LitSurface, 1.0, 1f, TracedScale, colour)) : 0;
            known.Add(reach[i]);
        }
        known.Sort();
        double median = known.Count == 0 ? 1 : known.Count % 2 == 1 ? known[known.Count / 2]
            : (known[known.Count / 2 - 1] + known[known.Count / 2]) / 2;
        int pick = 0;
        for (int i = 0; i < free.Count; i++)
        {
            if (double.IsNaN(reach[i])) reach[i] = median;
            if (reach[i] > reach[pick]) pick = i;
        }
        var near = new double[free.Count];
        Array.Fill(near, double.MaxValue);
        for (int n = 0; n < cap && n < free.Count; n++)
        {
            var lamp = free[pick];
            picked.Add(lamp);
            near[pick] = -1;
            int next = -1;
            double best = -1;
            for (int i = 0; i < free.Count; i++)
            {
                if (near[i] < 0) continue;
                near[i] = Math.Min(near[i], Distance(free[i].Head, lamp.Head));
                double score = near[i] * reach[i];
                if (next < 0 || score > best) { next = i; best = score; }
            }
            if (next < 0) break;
            pick = next;
        }
        return picked;
    }

    static float Distance(Vec3 a, Vec3 b)
    {
        float dx = (float)(a.X - b.X), dy = (float)(a.Y - b.Y), dz = (float)(a.Z - b.Z);
        return MathF.Sqrt(dx * dx + dy * dy + dz * dz);
    }
}

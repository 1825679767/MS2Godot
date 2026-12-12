using System;
using System.Collections.Generic;
using Ms2.Formats.Model;

namespace Ms2.Formats.World;

/// <summary>
/// The raster's lamp lights: every lamp and glowing object the field's own lights leave free (<see cref="NightLamps.Free"/>)
/// as the path tracer's physical light (<see cref="NightLamps.Emitter"/>: the sphere of the lamp's lit parts, inverse square
/// outside it, the engine's omni range window), shut in where the lamp's own model stands around its head
/// (<see cref="Sight"/>, as the tracer's shadow rays stop at it), in a table the field shader reads (ms2_lamps.gdshaderinc),
/// and a grid over the field's ground whose cells name the <see cref="Slots"/> lamps that light the cell most (each at its
/// point in the cell nearest the lamp). A ground pixel takes the lamps of its cell, so every draw is lit by the lamps
/// nearest to it however many the field has, at a fixed cost per pixel (at most three cell fetches and <see cref="Slots"/>
/// lamps), with no light rows of the field's 24 taken. A cell whose slots are all taken also holds the ground light of the
/// lamps it leaves out at its four corners (<see cref="Rest"/>), which a pixel takes between them: the light of a crowded
/// plaza stays whole, and two cells beside each other give their shared corners the same light. <see cref="Overflow"/>
/// counts the cells whose lamps past the last slot give a share of their light.
/// <para>Positions are Godot's y-up space (x, z, -y of the field's z-up); the grid lies on x and z.</para>
/// <para>The raster's form is weaker than the tracer's in reach (<see cref="Reach"/>), in how many lamps a cell takes, in
/// what shuts the light in (the lamp's own model only, as a smooth spread over its directions: no other model's shadow),
/// in the grid lying on the ground (a lamp ranks in a cell by the light it gives at its own base's height) and in the
/// lamps a cell leaves out (<see cref="Rest"/>: their light on level ground at each lamp's base, spread evenly over the
/// cell between its corners, on what faces up only).</para>
/// </summary>
public sealed class LampGrid
{
    /// <summary>The lamps a grid cell names (three texels' four bytes each): in the towns with up to 17 lamps reaching one
    /// cell, past the twelfth their share stays under the census's (<see cref="OverflowShare"/>); a crowded plaza's cell
    /// leaves the rest to <see cref="Rest"/>.</summary>
    public const int Slots = 12;
    /// <summary>A cell names a lamp by its table index plus one in a byte (0: none).</summary>
    public const int MaxLamps = 255;
    /// <summary>The grid's most cells on a side, and its smallest cell (field units, the ground blocks' 150 less a third).</summary>
    public const int MaxSide = 256;
    public const float MinCell = 100f;
    /// <summary>The raster's longest lamp reach (field units): the tracer's reach ends at 1/1024 of white, kilometres for a
    /// bright lamp; past this the light is under the night ambient's step and the window has taken it to 0.</summary>
    public const float Reach = 1500f;
    /// <summary>A cell counts in <see cref="Overflow"/> when the lamps it leaves out give more than this share of the light
    /// at one of its corners.</summary>
    public const float OverflowShare = 0.03f;
    /// <summary>The display steps (1/255 of the sRGB encode, past white clamped) between a surface lit by
    /// <paramref name="full"/> and by <paramref name="kept"/> of the lamps' light (as <see cref="Light"/>'s brightness, at
    /// full night) on black ground, at the surface colour (linear, 1 down to 1/64) where they differ most: under one step a
    /// cell's edge never shows as a seam, as where the light is far past white.</summary>
    public static float Steps(float full, float kept)
    {
        float most = 0;
        for (float a = 1; a >= 1f / 64; a *= 0.5f) most = MathF.Max(most, Encode(a * full) - Encode(a * kept));
        return most * 255;
    }

    static float Encode(float x) => x >= 1 ? 1 : x <= 0.0031308f ? 12.92f * MathF.Max(x, 0) : 1.055f * MathF.Pow(x, 1 / 2.4f) - 0.055f;
    /// <summary>The directions <see cref="Sight"/> looks along from a lamp's head.</summary>
    public const int SightRays = 64;

    /// <summary>A lamp's raster light: its place (y-up), reach (field units), the brightness it gives a white surface facing it
    /// one field unit away (linear rgb, at full night: the tracer's energy over metres per unit squared), the radius of
    /// its lit parts' sphere, inside which the light is flat, the share of it that leaves its own model toward a direction
    /// d (unit, y-up) as V0 + (Vx, Vy, Vz)·d clamped to 0..1 (<see cref="Sight"/>; 1 every way: nothing shuts it in), and
    /// its head's height over its own base (<see cref="NightLamps.Lamp.Drop"/>, the grid's ranking only).</summary>
    public readonly record struct Light(Vec3 At, float Range, float R, float G, float B, float Size,
        float V0 = 1, float Vx = 0, float Vy = 0, float Vz = 0, float Drop = 0);

    public readonly List<Light> Lights = new();
    /// <summary>The grid's corner (x, z), cell size and cell counts; <see cref="Cells"/> holds <see cref="Slots"/> bytes a
    /// cell, row by row (z), each a lamp index plus one, brightest first, 0 after the last.</summary>
    public float X0, Z0, Cell = MinCell;
    public int Nx, Nz;
    public byte[] Cells = Array.Empty<byte>();
    /// <summary>A cell's lamps left out, the ones reaching it past its last slot: their light (as <see cref="Light"/>'s
    /// brightness, linear rgb) on level ground at each lamp's base height facing up (<see cref="Ground"/>), at
    /// <see cref="RestNodes"/> by <see cref="RestNodes"/> points evenly over the cell, its edges included, three floats (rgb)
    /// a point. Laid out as an image <see cref="Nx"/> x <see cref="RestNodes"/> points wide, row by row (z): cell (cx, cz)'s
    /// point (i, j) at row cz * RestNodes + j, column cx * RestNodes + i. 0 in a cell with a free slot, and empty when every
    /// cell has one. A traffic signal's cycling light (<see cref="Cycling"/>) takes no part. <see cref="RestAt"/> takes it
    /// between the points as the shaders do.</summary>
    public float[] Rest = Array.Empty<float>();
    /// <summary>The points a side of a cell holds its left-out light at (<see cref="Rest"/>): a lamp left out close to the cell
    /// peaks between the corners alone, so taken between them its light steps where the next cell holds it exactly (or holds
    /// the peak at other corners); a quarter cell apart the step stays under a display step or two at the worst corner of a
    /// crowded town (Ludari: from 14).</summary>
    public const int RestNodes = 5;
    /// <summary>Lamps left out: no lit parts' size or emission known (no tracer light either), or past <see cref="MaxLamps"/>.</summary>
    public int Dropped;
    /// <summary>The cells where the lamps reaching them past the last slot give more than <see cref="OverflowShare"/> of the
    /// lamps' light at one of the cell's corners (the light facing each lamp at its base's height, as the cells rank them),
    /// and the largest such share of any corner. <see cref="Visible"/>: those of them where that left-out light also shows,
    /// one display step or more (<see cref="Steps"/>), the ones a seam can show at; <see cref="WorstSteps"/> the most display
    /// steps such a corner leaves out, at (<see cref="WorstX"/>, <see cref="WorstZ"/>). On what faces up the shaders give
    /// that left-out light back from <see cref="Rest"/>.</summary>
    public int Overflow, Visible;
    public float WorstMissing, WorstSteps, WorstX, WorstZ;
    /// <summary>The lights whose own model shuts some of their light in (<see cref="Sight"/>).</summary>
    public int Shut;
    /// <summary>The lamp each of <see cref="Lights"/> is (same index).</summary>
    public readonly List<NightLamps.Lamp> Lamps = new();
    /// <summary>The lights whose lit parts fade on their controllers over the scene time (<see cref="NightLamps.GlowCycle"/>,
    /// not frozen: a traffic signal's lenses), which <see cref="CycleAt"/> follows each frame as the tracer's do.</summary>
    public readonly List<int> Cycling = new();
    /// <summary>The lights whose lit parts fade (<see cref="NightLamps.GlowCycle"/>, frozen or not), how many of their lenses
    /// stand outside an open lens and how many at a closed part's centre (<see cref="NightLamps.GlowCycle.Lens"/>), and the
    /// farthest a lens's light stands from its lamp's head (field units).</summary>
    public int CycleLights, LensesOpen, LensesClosed;
    public float LensFar;

    /// <summary>Field z-up to Godot y-up, as FieldBuilder.ToGodotPoint maps it.</summary>
    public static Vec3 YUp(Vec3 p) => new(p.X, p.Z, -p.Y);

    /// <summary>The grid of <paramref name="free"/> (the lamps the field's own lights leave, <see cref="NightLamps.Free"/>), at
    /// most <see cref="MaxLamps"/> of them (spread by power, <see cref="NightLamps.SpreadByPower"/>). A lamp whose lit parts
    /// fade (<see cref="NightLamps.GlowCycle"/>) reaches as far as with every part lit, as the tracer's, from the lens it shows
    /// (<see cref="LensAt"/>); the cells take it wherever one of its lenses' lights reaches. A frozen one (a static entity's
    /// controllers) gives what its parts show at <paramref name="frozenAt"/>, the others go into <see cref="Cycling"/>.</summary>
    public static LampGrid Build(List<NightLamps.Lamp> free, float frozenAt = -1f)
    {
        var g = new LampGrid();
        var pick = free.Count > MaxLamps ? NightLamps.SpreadByPower(free, MaxLamps) : free;
        g.Dropped = free.Count - pick.Count;
        foreach (var lamp in pick)
        {
            // the tracer's engine light (FieldLights.PlaceTraced) at metres per unit 1: its energy is then per field unit
            // squared, its reach in field units
            if (NightLamps.Omni(lamp, 1.0, 1f) is not { } t) { g.Dropped++; continue; }
            float e = t.Energy;
            var v = lamp.Sight is { Length: 4 } sight ? sight : Open;
            if (v[0] < 1) g.Shut++;
            g.Lights.Add(new Light(t.At, Math.Min(t.Range, Reach), t.Colour[0] * e, t.Colour[1] * e, t.Colour[2] * e, t.Size,
                v[0], v[1], v[2], v[3], Math.Max(lamp.Drop, 0f)));
            g.Lamps.Add(lamp);
        }
        // the cells rank every lamp by its light with every part lit from its head, a cycling one's reach grown by its
        // lenses' lights' farthest from the head, so a cell takes it wherever the lens it shows lights; it then stands at the
        // lens shown and gives what its parts show
        var reach = new float[g.Lights.Count];
        for (int i = 0; i < g.Lights.Count; i++)
        {
            reach[i] = g.Lights[i].Range;
            if (g.Lamps[i].Cycle is not { } cycle) continue;
            var head = g.Lights[i].At;
            double far = 0;
            g.CycleLights++;
            foreach (var p in cycle.Parts)
                if (p.Size > 0)
                {
                    var d = YUp(p.At) - head;
                    far = Math.Max(far, Math.Sqrt(d.X * d.X + d.Y * d.Y + d.Z * d.Z));
                    if (p.Open) g.LensesOpen++; else g.LensesClosed++;
                }
            g.LensFar = MathF.Max(g.LensFar, (float)far);
            g.Lights[i] = g.Lights[i] with { Range = (float)(reach[i] + far) };
        }
        g.Place();
        Span<float> seen = stackalloc float[4];
        for (int i = 0; i < g.Lights.Count; i++)
        {
            if (g.Lamps[i].Cycle is not { } cycle) continue;
            g.Lights[i] = g.Lights[i] with { Range = reach[i] };
            float time = cycle.Frozen ? frozenAt : 0f;
            // it stands at the lens shown, shut in by its own model as seen from there (its row 2 then)
            if (g.LensAt(i, time, out var at, out float size, seen))
            {
                g.Lights[i] = g.Lights[i] with { At = at, Size = size, V0 = seen[0], Vx = seen[1], Vy = seen[2], Vz = seen[3] };
                if (seen[0] < 1) g.Shut++;
            }
            if (!cycle.Frozen) { g.Cycling.Add(i); continue; }
            var (r, gr, b) = g.CycleAt(i, frozenAt);
            g.Lights[i] = g.Lights[i] with { R = r, G = gr, B = b };
        }
        g.Remainder();
        return g;
    }

    /// <summary>Where light <paramref name="i"/> stands at scene time <paramref name="time"/> (seconds, y-up) and its size when
    /// its lamp's lit parts fade on their controllers and carry their own lights' place: the lens shown lit, just outside it
    /// (<see cref="NightLamps.GlowCycle.LightAt"/>, as FieldLights.CycleLamp moves the tracer's light). False while none of
    /// them is lit, or none has a place: the light stays where it stood.</summary>
    public bool LensAt(int i, float time, out Vec3 at, out float size) => LensAt(i, time, out at, out size, default);

    /// <summary><see cref="LensAt(int, float, out Vec3, out float)"/>, and into <paramref name="sight"/> (four floats, when
    /// given) which ways the light leaves its own model from there (<see cref="Light"/>'s V0 Vx Vy Vz,
    /// <see cref="NightLamps.GlowCycle.Part.Sight"/> weighted as the place is).</summary>
    public bool LensAt(int i, float time, out Vec3 at, out float size, Span<float> sight)
    {
        if (Lamps[i].Cycle is { } cycle && cycle.LightAt(time, out var lens, out size, sight)) { at = YUp(lens); return true; }
        at = default;
        size = 0;
        return false;
    }

    /// <summary>What light <paramref name="i"/> gives (<see cref="Light"/>'s brightness) at scene time
    /// <paramref name="time"/> (seconds) when its lamp's lit parts fade on their controllers: the tracer's energy of what
    /// those parts emit then (<see cref="NightLamps.GlowCycle.EmitAt"/>, <see cref="NightLamps.Power"/>, as FieldLights.CycleLamp
    /// sets the tracer's light) times its colour; 0 while every part is dark.</summary>
    public (float R, float G, float B) CycleAt(int i, float time)
    {
        var lamp = Lamps[i];
        Span<float> e = stackalloc float[3], c = stackalloc float[3];
        lamp.Cycle.EmitAt(time, e);
        float k = (float)NightLamps.Power(e, lamp.Size > 0 ? lamp.LitSurface : 0, 1.0, 1f, NightLamps.TracedScale, c);
        return (c[0] * k, c[1] * k, c[2] * k);
    }

    /// <summary>The light lamp <paramref name="l"/> gives a white surface at <paramref name="p"/> facing <paramref name="n"/>
    /// (unit), linear, at full night: the tracer's omni light (decay 2, the light's size as its flat core,
    /// (1 - (d / range)^4)^2 window), times the share that leaves the lamp's own model toward <paramref name="p"/>
    /// (<see cref="Light.V0"/>). ms2_lamps.gdshaderinc's ms2_lamp_at is this.</summary>
    public static (float R, float G, float B) At(in Light l, Vec3 p, Vec3 n)
    {
        float tx = (float)(l.At.X - p.X), ty = (float)(l.At.Y - p.Y), tz = (float)(l.At.Z - p.Z);
        float d2 = tx * tx + ty * ty + tz * tz, r2 = l.Range * l.Range;
        if (d2 >= r2) return (0, 0, 0);
        float x = d2 / r2, w = 1f - x * x;
        float d = MathF.Max(MathF.Sqrt(d2), 1e-6f);
        float ndl = MathF.Max(tx * (float)n.X + ty * (float)n.Y + tz * (float)n.Z, 0f) / d;
        float seen = Math.Clamp(l.V0 - (l.Vx * tx + l.Vy * ty + l.Vz * tz) / d, 0f, 1f);
        float k = seen * w * w * ndl / MathF.Max(d2, l.Size * l.Size);
        return (l.R * k, l.G * k, l.B * k);
    }

    /// <summary>What lamp <paramref name="l"/> gives a surface facing it at (<paramref name="x"/>, <paramref name="z"/>) at
    /// the height of its own base (<see cref="Light.Drop"/> under its head), its brightest channel: how the cells rank the
    /// lamps and the census (<see cref="Overflow"/>) weighs them.</summary>
    static float Score(in Light l, double x, double z)
    {
        float dx = (float)(x - l.At.X), dz = (float)(z - l.At.Z), dy = -l.Drop;
        float d2 = dx * dx + dy * dy + dz * dz, r2 = l.Range * l.Range;
        if (d2 >= r2) return 0;
        float q = d2 / r2, w = 1f - q * q, d = MathF.Max(MathF.Sqrt(d2), 1e-6f);
        float seen = Math.Clamp(l.V0 + (l.Vx * dx + l.Vy * dy + l.Vz * dz) / d, 0f, 1f);
        return MathF.Max(l.R, MathF.Max(l.G, l.B)) * seen * w * w / MathF.Max(d2, l.Size * l.Size);
    }

    /// <summary>What lamp <paramref name="l"/> gives level ground facing up at (<paramref name="x"/>, <paramref name="z"/>) at
    /// the height of its own base (<see cref="Light.Drop"/> under its head), as <see cref="At"/> there: what a cell's
    /// <see cref="Rest"/> holds of a lamp it leaves out.</summary>
    public static (float R, float G, float B) Ground(in Light l, double x, double z)
    {
        var p = new Vec3(x, l.At.Y - l.Drop, z);
        return At(l, p, new Vec3(0, 1, 0));
    }

    static readonly float[] Open = { 1f, 0f, 0f, 0f };

    /// <summary>
    /// Which ways a lamp's light leaves its own model: from the head <paramref name="head"/> (the field's z-up) along
    /// <see cref="SightRays"/> directions spread evenly over the sphere, each open (1) or shut (0) by one of the model's
    /// triangles (<paramref name="triangles"/>, nine floats each, the field's z-up: the parts that do not light, as the
    /// tracer's shadow rays stop at them), as its constant and linear terms (L1): (V0, Vx, Vy, Vz) with V0 the open share and
    /// (Vx, Vy, Vz) three times the mean open direction, Godot's y-up. Null when every direction is open.
    /// </summary>
    public static float[] Sight(Vec3 head, ReadOnlySpan<float> triangles)
    {
        if (triangles.Length < 9) return null;
        double golden = Math.PI * (3 - Math.Sqrt(5));
        double v0 = 0, vx = 0, vy = 0, vz = 0;
        int shut = 0;
        for (int i = 0; i < SightRays; i++)
        {
            double z = 1 - (2.0 * i + 1) / SightRays, r = Math.Sqrt(1 - z * z), phi = golden * i;
            double x = r * Math.Cos(phi), y = r * Math.Sin(phi);
            if (Hits(head, x, y, z, triangles)) { shut++; continue; }
            v0 += 1; vx += x; vy += y; vz += z;
        }
        if (shut == 0) return null;
        double k = 3.0 / SightRays;
        // field (x, y, z) to Godot's y-up (x, z, -y), as YUp
        return new[] { (float)(v0 / SightRays), (float)(vx * k), (float)(vz * k), (float)(-vy * k) };
    }

    // whether the ray from o along (dx, dy, dz) meets one of the triangles (both sides) past a hair from o
    static bool Hits(Vec3 o, double dx, double dy, double dz, ReadOnlySpan<float> t)
    {
        for (int i = 0; i + 8 < t.Length; i += 9)
        {
            double ax = t[i], ay = t[i + 1], az = t[i + 2];
            double e1x = t[i + 3] - ax, e1y = t[i + 4] - ay, e1z = t[i + 5] - az;
            double e2x = t[i + 6] - ax, e2y = t[i + 7] - ay, e2z = t[i + 8] - az;
            double px = dy * e2z - dz * e2y, py = dz * e2x - dx * e2z, pz = dx * e2y - dy * e2x;
            double det = e1x * px + e1y * py + e1z * pz;
            if (Math.Abs(det) < 1e-12) continue;
            double inv = 1 / det, sx = o.X - ax, sy = o.Y - ay, sz = o.Z - az;
            double u = (sx * px + sy * py + sz * pz) * inv;
            if (u < 0 || u > 1) continue;
            double qx = sy * e1z - sz * e1y, qy = sz * e1x - sx * e1z, qz = sx * e1y - sy * e1x;
            double v = (dx * qx + dy * qy + dz * qz) * inv;
            if (v < 0 || u + v > 1) continue;
            if ((e2x * qx + e2y * qy + e2z * qz) * inv > 1e-3) return true;
        }
        return false;
    }

    /// <summary>The night lamp rows of <paramref name="set"/> (<see cref="NightLamps.Add"/>) whose lamp this grid carries,
    /// one bit per row (<see cref="FieldLightSet.GridRows"/>): the field's draws take those by the grid.</summary>
    public uint RowsOf(FieldLightSet set)
    {
        var mine = new HashSet<NightLamps.Lamp>(Lamps);
        uint rows = 0;
        int first = set.Lights.Count - set.NightLights;
        for (int k = 0; k < set.RowLamps.Count; k++)
            if (first + k < FieldLightSet.MaskBits && mine.Contains(set.RowLamps[k])) rows |= 1u << (first + k);
        return rows;
    }

    /// <summary>The lamps of the cell holding (<paramref name="x"/>, <paramref name="z"/>) (y-up), table indices brightest first;
    /// empty outside the grid.</summary>
    public List<int> CellAt(double x, double z)
    {
        var list = new List<int>();
        int cx = (int)Math.Floor((x - X0) / Cell), cz = (int)Math.Floor((z - Z0) / Cell);
        if (cx < 0 || cz < 0 || cx >= Nx || cz >= Nz) return list;
        for (int s = 0; s < Slots; s++)
        {
            int id = Cells[(cz * Nx + cx) * Slots + s];
            if (id == 0) break;
            list.Add(id - 1);
        }
        return list;
    }

    // the grid over every lamp's reach, its cells filled with the lamps reaching them brightest at their nearest point,
    // then the census of what the cells leave out (Overflow)
    void Place()
    {
        if (Lights.Count == 0) return;
        double x0 = double.MaxValue, z0 = double.MaxValue, x1 = double.MinValue, z1 = double.MinValue;
        foreach (var l in Lights)
        {
            x0 = Math.Min(x0, l.At.X - l.Range); x1 = Math.Max(x1, l.At.X + l.Range);
            z0 = Math.Min(z0, l.At.Z - l.Range); z1 = Math.Max(z1, l.At.Z + l.Range);
        }
        Cell = (float)Math.Max(MinCell, Math.Max(x1 - x0, z1 - z0) / MaxSide);
        X0 = (float)x0; Z0 = (float)z0;
        Nx = Math.Clamp((int)Math.Ceiling((x1 - x0) / Cell), 1, MaxSide);
        Nz = Math.Clamp((int)Math.Ceiling((z1 - z0) / Cell), 1, MaxSide);
        Cells = new byte[Nx * Nz * Slots];
        var scores = new float[Nx * Nz * Slots];
        var corners = Array.Empty<float>();
        for (int i = 0; i < Lights.Count; i++)
        {
            var l = Lights[i];
            int ax = Math.Max(0, (int)Math.Floor((l.At.X - l.Range - X0) / Cell)), bx = Math.Min(Nx - 1, (int)Math.Floor((l.At.X + l.Range - X0) / Cell));
            int az = Math.Max(0, (int)Math.Floor((l.At.Z - l.Range - Z0) / Cell)), bz = Math.Min(Nz - 1, (int)Math.Floor((l.At.Z + l.Range - Z0) / Cell));
            // its light at the corners of the cells it may reach, each scored once for the up to four cells sharing it
            int w = bx - ax + 2;
            if (corners.Length < w * (bz - az + 2)) corners = new float[w * (bz - az + 2)];
            for (int pz = az; pz <= bz + 1; pz++)
            for (int px = ax; px <= bx + 1; px++)
                corners[(pz - az) * w + px - ax] = Score(l, X0 + px * Cell, Z0 + pz * Cell);
            for (int cz = az; cz <= bz; cz++)
            for (int cx = ax; cx <= bx; cx++)
            {
                // reaches the cell: its nearest point within range
                double nx = Math.Clamp(l.At.X, X0 + cx * Cell, X0 + (cx + 1) * Cell), nz = Math.Clamp(l.At.Z, Z0 + cz * Cell, Z0 + (cz + 1) * Cell);
                if ((nx - l.At.X) * (nx - l.At.X) + (nz - l.At.Z) * (nz - l.At.Z) >= (double)l.Range * l.Range) continue;
                // ranked by its light at the cell's point nearest it, or at a corner where that is more (a lamp its own
                // model shuts in below lights the cell's sides, not the point under it): two cells beside each other rank
                // a lamp by what it gives their shared edge at most, not by their centres
                int o = (cz - az) * w + cx - ax;
                float s = MathF.Max(MathF.Max(Score(l, nx, nz), corners[o]), MathF.Max(corners[o + 1], MathF.Max(corners[o + w], corners[o + w + 1])));
                s = MathF.Max(s, 1e-30f);
                int at = (cz * Nx + cx) * Slots;
                int k = Slots;
                while (k > 0 && (Cells[at + k - 1] == 0 || scores[at + k - 1] < s)) k--;
                if (k >= Slots) continue;
                for (int j = Slots - 1; j > k; j--) { Cells[at + j] = Cells[at + j - 1]; scores[at + j] = scores[at + j - 1]; }
                Cells[at + k] = (byte)(i + 1);
                scores[at + k] = s;
            }
        }
        Census();
    }

    // each full cell's lamps left out: their ground light at its points (Rest)
    void Remainder()
    {
        if (Lights.Count == 0) return;
        bool any = false;
        for (int at = Slots - 1; at < Cells.Length && !any; at += Slots) any = Cells[at] != 0;
        if (!any) return;
        int wide = Nx * RestNodes;
        Rest = new float[wide * Nz * RestNodes * 3];
        var cycling = new HashSet<int>(Cycling);
        double span = (double)Cell / (RestNodes - 1);
        for (int i = 0; i < Lights.Count; i++)
        {
            if (cycling.Contains(i)) continue;
            var l = Lights[i];
            byte id = (byte)(i + 1);
            int ax = Math.Max(0, (int)Math.Floor((l.At.X - l.Range - X0) / Cell)), bx = Math.Min(Nx - 1, (int)Math.Floor((l.At.X + l.Range - X0) / Cell));
            int az = Math.Max(0, (int)Math.Floor((l.At.Z - l.Range - Z0) / Cell)), bz = Math.Min(Nz - 1, (int)Math.Floor((l.At.Z + l.Range - Z0) / Cell));
            for (int cz = az; cz <= bz; cz++)
            for (int cx = ax; cx <= bx; cx++)
            {
                int at = (cz * Nx + cx) * Slots;
                if (Cells[at + Slots - 1] == 0 || Array.IndexOf(Cells, id, at, Slots) >= 0) continue;
                for (int j = 0; j < RestNodes; j++)
                for (int k = 0; k < RestNodes; k++)
                {
                    var (r, g, b) = Ground(l, X0 + cx * Cell + k * span, Z0 + cz * Cell + j * span);
                    if (r + g + b <= 0) continue;
                    int o = ((cz * RestNodes + j) * wide + cx * RestNodes + k) * 3;
                    Rest[o] += r; Rest[o + 1] += g; Rest[o + 2] += b;
                }
            }
        }
    }

    /// <summary>The left-out light (<see cref="Rest"/>) at (<paramref name="x"/>, <paramref name="z"/>) (y-up), linear rgb,
    /// between its cell's four nearest points as ms2_lamps.gdshaderinc samples it; 0 outside the grid or with no Rest.</summary>
    public (float R, float G, float B) RestAt(double x, double z)
    {
        if (Rest.Length == 0) return (0, 0, 0);
        double gx = (x - X0) / Cell, gz = (z - Z0) / Cell;
        int cx = (int)Math.Floor(gx), cz = (int)Math.Floor(gz);
        if (cx < 0 || cz < 0 || cx >= Nx || cz >= Nz) return (0, 0, 0);
        double px = (gx - cx) * (RestNodes - 1), pz = (gz - cz) * (RestNodes - 1);
        int i = Math.Min((int)px, RestNodes - 2), j = Math.Min((int)pz, RestNodes - 2);
        float fx = (float)(px - i), fz = (float)(pz - j);
        int wide = Nx * RestNodes, o = ((cz * RestNodes + j) * wide + cx * RestNodes + i) * 3, up = wide * 3;
        float Ch(int c) => (Rest[o + c] * (1 - fx) + Rest[o + 3 + c] * fx) * (1 - fz) + (Rest[o + up + c] * (1 - fx) + Rest[o + up + 3 + c] * fx) * fz;
        return (Ch(0), Ch(1), Ch(2));
    }

    // every lamp's light at the grid's corners against the light of the lamps each cell keeps there
    void Census()
    {
        int w = Nx + 1;
        var full = new float[w * (Nz + 1)];
        foreach (var l in Lights)
        {
            int ax = Math.Max(0, (int)Math.Ceiling((l.At.X - l.Range - X0) / Cell)), bx = Math.Min(Nx, (int)Math.Floor((l.At.X + l.Range - X0) / Cell));
            int az = Math.Max(0, (int)Math.Ceiling((l.At.Z - l.Range - Z0) / Cell)), bz = Math.Min(Nz, (int)Math.Floor((l.At.Z + l.Range - Z0) / Cell));
            for (int cz = az; cz <= bz; cz++)
            for (int cx = ax; cx <= bx; cx++)
                full[cz * w + cx] += Score(l, X0 + cx * Cell, Z0 + cz * Cell);
        }
        for (int cz = 0; cz < Nz; cz++)
        for (int cx = 0; cx < Nx; cx++)
        {
            int at = (cz * Nx + cx) * Slots;
            // a cell with a free slot holds every lamp reaching it
            if (Cells[at + Slots - 1] == 0) continue;
            bool over = false, seen = false;
            for (int c = 0; c < 4; c++)
            {
                int px = cx + (c & 1), pz = cz + (c >> 1);
                float f = full[pz * w + px];
                if (f <= 0) continue;
                double x = X0 + px * Cell, z = Z0 + pz * Cell;
                float kept = 0;
                for (int s = 0; s < Slots; s++) kept += Score(Lights[Cells[at + s] - 1], x, z);
                float miss = MathF.Max(f - kept, 0f) / f;
                WorstMissing = MathF.Max(WorstMissing, miss);
                if (miss <= OverflowShare) continue;
                over = true;
                float steps = Steps(f, kept);
                seen |= steps >= 1;
                if (steps > WorstSteps) { WorstSteps = steps; WorstX = (float)x; WorstZ = (float)z; }
            }
            if (over) Overflow++;
            if (seen) Visible++;
        }
    }
}

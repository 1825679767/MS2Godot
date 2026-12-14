using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Ms2.Formats.Model;

namespace Ms2.Formats.World;

/// <summary>
/// The raster's lamp lights: every lamp and glowing object the field's own lights leave free (<see cref="NightLamps.Free"/>)
/// as the path tracer's physical light (<see cref="NightLamps.Emitter"/>: the sphere of the lamp's lit parts, inverse square
/// outside it, the engine's omni range window; the shader takes it 2.5 times, MS2_LAMP_GAIN), a lamp's light cut only where
/// its canopy stands over its head (<see cref="Canopy"/>) and its floor plate and post under it (<see cref="PlateCut"/>),
/// and a glowing object's where its own model stands around it (<see cref="Sight"/>), in a table the field shader reads
/// (ms2_lamps.gdshaderinc),
/// and a grid over the field's ground whose cells name the <see cref="Slots"/> lamps that light the cell most (each at its
/// point in the cell nearest the lamp). A ground pixel takes the lamps of its cell, so every draw is lit by the lamps
/// nearest to it however many the field has, at a fixed cost per pixel (at most three cell fetches and <see cref="Slots"/>
/// lamps), with no light rows of the field's 24 taken. A cell whose slots are all taken leaves the other lamps' ground light
/// to points over and above it (<see cref="Packed"/>), which a pixel takes between them: the light of a crowded plaza stays whole. A lamp
/// one cell names and the next leaves out fades from exact light to that ground light toward their shared edge
/// (<see cref="Masks"/>, <see cref="Share"/>), so two cells give every point of their edge the same light whatever its height,
/// facing or the camera (<see cref="Seams"/>). <see cref="Overflow"/> counts the cells whose lamps past the last slot give a
/// share of their light.
/// <para>Positions are Godot's y-up space (x, z, -y of the field's z-up); the grid lies on x and z.</para>
/// <para>The raster's form is weaker than the tracer's in reach (<see cref="Reach"/>), in how many lamps a cell takes, in
/// what shuts the light in (a lamp's canopy over its head, a glowing object's own model, as a smooth spread over its
/// directions: no shadow),
/// in the grid lying on the ground (a lamp ranks in a cell by the light it gives at the floors of the lamps reaching the
/// cell, <see cref="Floor"/>) and in the lamps a cell leaves out (<see cref="Packed"/>: their light on what faces up, taken
/// between points a quarter cell apart and a floor's height apart, and the lamps fading to it toward an edge the next cell
/// leaves them out at).</para>
/// </summary>
public sealed class LampGrid
{
    /// <summary>The lamps a grid cell names (six texels' four bytes each): the towns' up to 17 lamps reaching one cell all
    /// fit; a crowded plaza's cell leaves the rest to <see cref="Packed"/> (with twelve, the lamps it left out stood close
    /// enough that the lattice lit the points under a lamp's head over their light).</summary>
    public const int Slots = 24;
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
    /// d (unit, y-up) as V0 + (Vx, Vy, Vz)·d clamped to 0..1 (<see cref="Canopy"/>, <see cref="Sight"/>; 1 every way:
    /// nothing shuts it in), and
    /// its head's height over its own base (<see cref="NightLamps.Lamp.Drop"/>, the grid's ranking only), and the share its
    /// own model leaves under the head as F0 + (Fx, Fy, Fz)·d the same way (<see cref="PlateCut"/>; the two shares multiply).</summary>
    public readonly record struct Light(Vec3 At, float Range, float R, float G, float B, float Size,
        float V0 = 1, float Vx = 0, float Vy = 0, float Vz = 0, float Drop = 0,
        float F0 = 1, float Fx = 0, float Fy = 0, float Fz = 0);

    public readonly List<Light> Lights = new();
    /// <summary>The grid's corner (x, z), cell size and cell counts; <see cref="Cells"/> holds <see cref="Slots"/> bytes a
    /// cell, row by row (z), each a lamp index plus one, brightest first, 0 after the last.</summary>
    public float X0, Z0, Cell = MinCell;
    public int Nx, Nz;
    public byte[] Cells = Array.Empty<byte>();
    /// <summary>The light the field's points take from lamps not lit exactly there, at a lattice of points over the grid:
    /// <see cref="RestNodes"/> - 1 spans a cell on x and z (the cells' edges and corners on it, shared by the cells touching
    /// them), in layers at the heights <see cref="Layers"/> lists. A point holds each lamp reaching it that a cell
    /// touching it leaves out (<see cref="Covers"/>) by its exact light there on a surface facing up (<see cref="At"/>, as
    /// <see cref="Light"/>'s brightness, linear rgb): a lamp on an upper floor gives a lower one only what it gives it
    /// exactly, and nothing over its head; <see cref="Faces"/> the same on surfaces facing the other five ways. The lamps a
    /// cell names fade from exact light to it toward an edge or corner a cell beside it leaves them out at
    /// (<see cref="Share"/>). Point (x, z, layer) at (layer * <see cref="Wz"/> + z) * <see cref="Wx"/> + x, as RGB9E5 (9-bit
    /// rgb with a shared exponent, <see cref="PackRgb9e5"/>), a texel a point, layer by layer, as the GPU's 3D texture holds
    /// it: the CPU keeps no other copy. Empty when no cell is full (each then names every lamp reaching it). A traffic
    /// signal's cycling light (<see cref="Cycling"/>) takes no part: it fades to nothing toward a cell that leaves it out.
    /// <see cref="RestAt"/> takes it between the points as the shaders' sampler does, <see cref="RestFacing"/> on a
    /// surface facing any way.</summary>
    public uint[] Packed = Array.Empty<uint>();
    /// <summary>The left-out light on surfaces facing +x, -x, +z, -z and down (-y), at the points of <see cref="Packed"/>
    /// (same index, RGB9E5), as it holds facing up: each lamp by its exact light there on that face (a cube around the
    /// point, each lamp lighting the three faces toward it by how square each faces it). A surface takes the three faces
    /// its normal points to by the normal's x, y and z (<see cref="RestFacing"/>): a lamp's light on it is then
    /// exactly its light there wherever the lamp lies on the normal's side on each of x, y and z (a floor, a ceiling and
    /// a wall square to x or z take every lamp's exact light), and more than that only by the parts of a lamp's way
    /// that lie behind the surface on an axis (a lamp below a slope facing up and out), never less.</summary>
    public uint[][] Faces = { Array.Empty<uint>(), Array.Empty<uint>(), Array.Empty<uint>(), Array.Empty<uint>(), Array.Empty<uint>() };
    /// <summary>How steeply the lamps lighting each side face (+x, -x, +z, -z: <see cref="Faces"/>' first four) lie under
    /// (<c>[0]</c>) and over (<c>[1]</c>) the point, at the points of <see cref="Packed"/> (same index): a byte a side
    /// (r, g, b, a), the angle (0 level, 255 straight down or up) whose tangent is the lamps' vertical part over their part
    /// on that side, each lamp's vertical part shared between its two sides by its part on each. A surface facing up and
    /// out takes a side face less by its normal's y times that tangent (<see cref="RestFacing"/>): a lamp under a slope
    /// lights it by its way along the slope's normal, not by its side part alone, so a slope over a lamp it faces away
    /// from takes none of it; a wall (y 0) takes the side faces whole, a floor (no side) none of them.</summary>
    public uint[][] Tilts = { Array.Empty<uint>(), Array.Empty<uint>() };
    /// <summary>The points a side of a cell holds its left-out light at (<see cref="Packed"/>), its edges included: a lamp left
    /// out close to the cell peaks between the corners alone, so a quarter cell apart its light stays within a display step
    /// of the exact light the next cell gives it.</summary>
    public const int RestNodes = 5;
    /// <summary>The lattice's points on x and z (<see cref="RestNodes"/> - 1 a cell, plus one), its layers
    /// (<see cref="Layers"/>), the height of its lowest (y-up) and the height between two layers: <see cref="Floor"/>, a
    /// multiple of it past <see cref="RestBudget"/> points.</summary>
    public int Wx, Wz, Ny;
    public float Y0, Rise = Floor;
    /// <summary>The lattice's layers' heights (y-up), lowest first: <see cref="Y0"/> + k * <see cref="Rise"/>, on the
    /// ground blocks' tops, where the field's floors lie.</summary>
    public float[] Layers = Array.Empty<float>();
    /// <summary>Where the light on a surface facing up (r) and down (g) between a point and the one over it ends, at the
    /// points of <see cref="Packed"/> (same index, the lower point's, two bytes: r the low one), as a share of the
    /// height between them (1/255 to 1; 1, both 255, where nothing ends). A lamp lights a surface facing up under its
    /// head and nothing over it (one facing down the other way), so between two layers a left-out lamp's head lies
    /// between, the up face's light goes from the lower point's to the upper one's by the height <c>r</c> * <see cref="Rise"/>
    /// over the lower and stays the upper one's over it, never over the highest such head; the down face's from the
    /// lower's to the upper's over the height <c>g</c> * <see cref="Rise"/> under the upper one, never under the lowest
    /// such head (<see cref="RestFacing"/>). The shaders take a point's ends between the four nearest points, so each is
    /// the lowest of its own and the eight around it: no blend of them takes a point's light past its heads.</summary>
    public ushort[] Ends = Array.Empty<ushort>();
    /// <summary>A ground block's height (field units): the floors a field's lamps stand on lie a multiple of it apart.</summary>
    public const float Floor = 150f;
    /// <summary>The most points <see cref="Packed"/> holds (34 bytes each on the GPU: it, <see cref="Faces"/> and
    /// <see cref="Tilts"/>, four each, and <see cref="Ends"/>' two; at most 136 MB).</summary>
    public const int RestBudget = 4 << 20;
    /// <summary>Per slot of <see cref="Cells"/> (same index), which of the cell's edges and corners the lamp there lights
    /// exactly: bit 0 the west edge (x-), 1 east (x+), 2 north (z-), 3 south (z+), 4 the north-west corner, 5 north-east,
    /// 6 south-west, 7 south-east; set where every cell touching that edge or corner names the lamp or lies past its
    /// reach (<see cref="Covers"/>). <see cref="Share"/> takes them over the cell; 255 (every bit) lights the whole cell
    /// exactly.</summary>
    public byte[] Masks = Array.Empty<byte>();
    /// <summary>Lamps left out: no lit parts' size or emission known (no tracer light either), or past <see cref="MaxLamps"/>.</summary>
    public int Dropped;
    /// <summary>The cells where the lamps reaching them past the last slot give more than <see cref="OverflowShare"/> of the
    /// lamps' light at one of the cell's corners (the light facing each lamp at its base's height, as the cells rank them),
    /// and the largest such share of any corner. <see cref="Visible"/>: those of them where that left-out light also shows,
    /// one display step or more (<see cref="Steps"/>), the ones a seam can show at; <see cref="WorstSteps"/> the most display
    /// steps such a corner leaves out, at (<see cref="WorstX"/>, <see cref="WorstZ"/>). On what faces up the shaders give
    /// that left-out light back from <see cref="Packed"/>.</summary>
    public int Overflow, Visible;
    public float WorstMissing, WorstSteps, WorstX, WorstZ;
    /// <summary>The lights whose own model shuts some of their light in (<see cref="Canopy"/>, <see cref="Sight"/>).</summary>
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

    // a sight shuts some way when it is not 1 every way (V0 1, no direction term)
    static bool ShutsAny(ReadOnlySpan<float> v) => v[0] != 1 || v[1] != 0 || v[2] != 0 || v[3] != 0;

    /// <summary>Field z-up to Godot y-up, as FieldBuilder.ToGodotPoint maps it.</summary>
    public static Vec3 YUp(Vec3 p) => new(p.X, p.Z, -p.Y);

    /// <summary>The grid of <paramref name="free"/> (the lamps the field's own lights leave, <see cref="NightLamps.Free"/>), at
    /// most <see cref="MaxLamps"/> of them (spread by power, <see cref="NightLamps.SpreadByPower"/>). A lamp whose lit parts
    /// fade (<see cref="NightLamps.GlowCycle"/>) reaches as far as with every part lit, as the tracer's, from the lens it shows
    /// (<see cref="LensAt"/>); the cells take it wherever one of its lenses' lights reaches. A frozen one (a static entity's
    /// controllers) gives what its parts show at <paramref name="frozenAt"/>, the others go into <see cref="Cycling"/>.
    /// <paramref name="lattice"/> false leaves the left-out light's lattice (<see cref="Packed"/>, <see cref="Faces"/>,
    /// <see cref="Tilts"/>, <see cref="Ends"/>) empty, for <see cref="BuildLattice"/> to build when the lamps are first lit.</summary>
    public static LampGrid Build(List<NightLamps.Lamp> free, float frozenAt = -1f, bool lattice = true)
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
            var v = lamp.Sight is { Length: 4 or 8 } sight ? sight : Open;
            ReadOnlySpan<float> f = v.Length == 8 ? v.AsSpan(4) : Open;
            if (ShutsAny(v) || ShutsAny(f)) g.Shut++;
            g.Lights.Add(new Light(t.At, Math.Min(t.Range, Reach), t.Colour[0] * e, t.Colour[1] * e, t.Colour[2] * e, t.Size,
                v[0], v[1], v[2], v[3], Math.Max(lamp.Drop, 0f), f[0], f[1], f[2], f[3]));
            g.Lamps.Add(lamp);
        }
        // the cells take every lamp its light reaches, a cycling one's reach grown by its lenses' lights' farthest from the
        // head, so a cell takes it wherever the lens it shows lights; they rank it by its light with every part lit from its
        // head, a cycling one's from the lenses it may show (each, and all lit at once), each shut in as its sight from there:
        // a lens its own model shuts in never ranks over a lamp that lights the cell; it then stands at the lens shown and
        // gives what its parts show
        var reach = new float[g.Lights.Count];
        var lenses = new Light[g.Lights.Count][];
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
            lenses[i] = Lenses(g.Lights[i], cycle, reach[i]);
            g.Lights[i] = g.Lights[i] with { Range = (float)(reach[i] + far) };
        }
        g.Place(lenses);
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
                if (ShutsAny(seen)) g.Shut++;
            }
            if (!cycle.Frozen) { g.Cycling.Add(i); continue; }
            var (r, gr, b) = g.CycleAt(i, frozenAt);
            g.Lights[i] = g.Lights[i] with { R = r, G = gr, B = b };
        }
        if (lattice) g.Remainder();
        return g;
    }

    /// <summary>Builds the left-out light's lattice (<see cref="Packed"/>, <see cref="Faces"/>, <see cref="Tilts"/>,
    /// <see cref="Ends"/>, their layers and place) of a grid <see cref="Build"/> made without it, anew each call. No engine
    /// call, so a worker may run it while the field draws: it reads the cells and the lights that do not cycle, which
    /// nothing changes after the build (a cycling light's, which a frame may set, it never reads).</summary>
    public void BuildLattice() => Remainder();

    /// <summary>Drops the lattice's arrays once the GPU holds them (<see cref="BuildLattice"/> builds them again): the
    /// left-out light (<see cref="RestAt"/>, <see cref="RestFacing"/>, <see cref="Shown"/>) is then 0 on the CPU.</summary>
    public void DropLattice()
    {
        Packed = Array.Empty<uint>();
        for (int a = 0; a < Faces.Length; a++) Faces[a] = Array.Empty<uint>();
        for (int a = 0; a < Tilts.Length; a++) Tilts[a] = Array.Empty<uint>();
        Ends = Array.Empty<ushort>();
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
    /// (<see cref="Light.V0"/>, times <see cref="Light.F0"/>'s). ms2_lamps.gdshaderinc's ms2_lamp_at is this.</summary>
    public static (float R, float G, float B) At(in Light l, Vec3 p, Vec3 n)
    {
        float tx = (float)(l.At.X - p.X), ty = (float)(l.At.Y - p.Y), tz = (float)(l.At.Z - p.Z);
        float d2 = tx * tx + ty * ty + tz * tz, r2 = l.Range * l.Range;
        if (d2 >= r2) return (0, 0, 0);
        float x = d2 / r2, w = 1f - x * x;
        float d = MathF.Max(MathF.Sqrt(d2), 1e-6f);
        float ndl = MathF.Max(tx * (float)n.X + ty * (float)n.Y + tz * (float)n.Z, 0f) / d;
        float seen = Math.Clamp(l.V0 - (l.Vx * tx + l.Vy * ty + l.Vz * tz) / d, 0f, 1f)
            * Math.Clamp(l.F0 - (l.Fx * tx + l.Fy * ty + l.Fz * tz) / d, 0f, 1f);
        float k = seen * w * w * ndl / MathF.Max(d2, l.Size * l.Size);
        return (l.R * k, l.G * k, l.B * k);
    }

    /// <summary>What lamp <paramref name="l"/> gives a surface facing it at (<paramref name="x"/>, <paramref name="z"/>) at
    /// the height of its own base (<see cref="Light.Drop"/> under its head), its brightest channel: how the census
    /// (<see cref="Overflow"/>) weighs the lamps.</summary>
    static float Score(in Light l, double x, double z) => Score(l, x, l.At.Y - l.Drop, z);

    /// <summary>What lamp <paramref name="l"/> gives a surface facing it at (<paramref name="x"/>, <paramref name="y"/>,
    /// <paramref name="z"/>), its brightest channel; with <paramref name="plate"/> false, as if its floor plate were open (the
    /// F term left out): how the cells rank the lamps at a floor. A lamp's plate darkens the ground round its own foot, but its
    /// light at the head's height (walls, characters, its own head) is brightest there, so it ranks as before the cut and
    /// keeps its slot in its own cell.</summary>
    static float Score(in Light l, double x, double y, double z, bool plate = true)
    {
        float dx = (float)(x - l.At.X), dz = (float)(z - l.At.Z), dy = (float)(y - l.At.Y);
        float d2 = dx * dx + dy * dy + dz * dz, r2 = l.Range * l.Range;
        if (d2 >= r2) return 0;
        float q = d2 / r2, w = 1f - q * q, d = MathF.Max(MathF.Sqrt(d2), 1e-6f);
        float seen = Math.Clamp(l.V0 + (l.Vx * dx + l.Vy * dy + l.Vz * dz) / d, 0f, 1f);
        if (plate) seen *= Math.Clamp(l.F0 + (l.Fx * dx + l.Fy * dy + l.Fz * dz) / d, 0f, 1f);
        return MathF.Max(l.R, MathF.Max(l.G, l.B)) * seen * w * w / MathF.Max(d2, l.Size * l.Size);
    }

    static readonly float[] Open = { 1f, 0f, 0f, 0f };

    /// <summary>
    /// Which ways a lamp's light leaves its own model: from the head <paramref name="head"/> (the field's z-up) along
    /// <see cref="SightRays"/> directions spread evenly over the sphere, each open (1) or shut (0) by one of the model's
    /// triangles (<paramref name="triangles"/>, nine floats each, the field's z-up: the parts that do not light, as the
    /// tracer's shadow rays stop at them), as its constant and linear terms (L1): (V0, Vx, Vy, Vz) with V0 the open share and
    /// (Vx, Vy, Vz) three times the mean open direction, Godot's y-up. Null when every direction is open.
    /// </summary>
    public static float[] Sight(Vec3 head, ReadOnlySpan<float> triangles) => Sight(head, null, triangles);

    /// <summary>
    /// <see cref="Sight(Vec3, ReadOnlySpan{float})"/> of a wide source around <paramref name="head"/>: a direction the head
    /// sees out along is open; one it does not is as open as the share of the places on the source facing that way
    /// (<paramref name="from"/>, each holding an equal share of its light: LampHead.Points; those on that side of the head)
    /// that see out. A lantern's glowing disc lying close over its solid plate lights the floor past the plate from its rim,
    /// though its middle, the head, has the plate under it. Null when every direction is open.
    /// </summary>
    public static float[] Sight(Vec3 head, IReadOnlyList<Vec3> from, ReadOnlySpan<float> triangles)
    {
        if (triangles.Length < 9) return null;
        double golden = Math.PI * (3 - Math.Sqrt(5));
        double v0 = 0, vx = 0, vy = 0, vz = 0;
        bool shut = false;
        for (int i = 0; i < SightRays; i++)
        {
            var (x, y, z) = Ray(i, SightRays, -1, golden);
            double o = OpenToward(head, from, x, y, z, triangles);
            if (o < 1) shut = true;
            v0 += o; vx += o * x; vy += o * y; vz += o * z;
        }
        if (!shut) return null;
        double k = 3.0 / SightRays;
        // field (x, y, z) to Godot's y-up (x, z, -y), as YUp
        return new[] { (float)(v0 / SightRays), (float)(vx * k), (float)(vz * k), (float)(-vy * k) };
    }

    /// <summary>The ways over a lamp's head its <see cref="Canopy"/> may shut: at least this sine over level (30 degrees up),
    /// and how many of them it looks along.</summary>
    public const float CanopyFrom = 0.5f;
    public const int CanopyRays = 32;

    /// <summary>
    /// The light going up from a lamp's head in the raster: every way level with the head or below it is open here (the
    /// light going down is the floor plate's and post's to shut, <see cref="PlateCut"/>), and only the lamp's canopy shuts
    /// the light going up. Over the cone of
    /// ways <see cref="CanopyFrom"/> and more above level, each way as open as
    /// <see cref="Sight(Vec3, IReadOnlyList{Vec3}, ReadOnlySpan{float})"/> finds it, fitted (least squares) as one ramp from
    /// fully open at the cone's edge toward straight up. As (V0, Vx, Vy, Vz), Godot's y-up in the model's space (each
    /// placement turns it, <see cref="Turned"/>): V0 over 1 and Vy under 0, so V0 + Vy·d (clamped to 0..1) is 1 below the
    /// cone. Null when nothing over the head shuts its light.
    /// </summary>
    public static float[] Canopy(Vec3 head, IReadOnlyList<Vec3> from, ReadOnlySpan<float> triangles)
    {
        if (triangles.Length < 9) return null;
        double golden = Math.PI * (3 - Math.Sqrt(5)), num = 0, den = 0;
        for (int i = 0; i < CanopyRays; i++)
        {
            var (x, y, z) = Ray(i, CanopyRays, CanopyFrom, golden);
            double up = z - CanopyFrom;
            num += (1 - OpenToward(head, from, x, y, z, triangles)) * up;
            den += up * up;
        }
        if (num <= 0 || den <= 0) return null;
        double c = num / den;
        return new[] { (float)(1 + c * CanopyFrom), 0f, (float)-c, 0f };
    }

    /// <summary>The ways <see cref="PlateCut"/> fits: <see cref="PlateRays"/> sines under level (level to straight down) and
    /// the share of the bulb's places (the source's, pulled toward the head) whose light goes out along each past the
    /// triangles. Null when nothing shuts any of them, or with no triangles or places.</summary>
    public static (double[] Sin, double[] Open)? PlateOpen(Vec3 head, IReadOnlyList<Vec3> from, ReadOnlySpan<float> triangles)
    {
        if (triangles.Length < 9 || from == null || from.Count == 0) return null;
        var bulb = new Vec3[from.Count];
        for (int k = 0; k < bulb.Length; k++)
            bulb[k] = new Vec3(head.X + (from[k].X - head.X) * BulbShare, head.Y + (from[k].Y - head.Y) * BulbShare,
                head.Z + (from[k].Z - head.Z) * BulbShare);
        double golden = Math.PI * (3 - Math.Sqrt(5));
        double[] sin = new double[PlateRays], open = new double[PlateRays];
        bool shut = false;
        for (int i = 0; i < PlateRays; i++)
        {
            var (x, y, z) = Ray(i, PlateRays, 0, golden);
            sin[i] = z;
            int n = 0;
            foreach (var p in bulb)
                if (!Hits(p, x, y, -z, triangles)) n++;
            open[i] = (double)n / bulb.Length;
            if (n < bulb.Length) shut = true;
        }
        return shut ? (sin, open) : null;
    }

    /// <summary>A lamp head's raster sight past its own model's solid <paramref name="triangles"/> (nine floats each, z-up,
    /// the model's space): its <see cref="Canopy"/> from <paramref name="from"/>, then, when its floor plate and post shut
    /// some of its light going down, its <see cref="PlateCut"/> from <paramref name="under"/> as four more (an open canopy's
    /// four first). Null when neither shuts anything.</summary>
    public static float[] HeadSight(Vec3 head, IReadOnlyList<Vec3> from, IReadOnlyList<Vec3> under, ReadOnlySpan<float> triangles)
    {
        var canopy = Canopy(head, from, triangles);
        var floor = PlateCut(head, under, triangles);
        return floor == null ? canopy : [.. canopy ?? Open, .. floor];
    }

    /// <summary>How many ways under level <see cref="PlateCut"/> looks along, and from how many places across the source
    /// (LampHead.Points).</summary>
    public const int PlateRays = 64, PlatePoints = 32;

    /// <summary>How far toward the head <see cref="PlateCut"/> pulls the source's places: the light inside a lantern's
    /// clear glass, which the glass only shows, a quarter of the glass's spread round the head (its size gives the cut's
    /// soft edge).</summary>
    public const float BulbShare = 0.25f;

    /// <summary>When <see cref="PlateCut"/> takes the shut ways for a plate's edge: open on average to at least
    /// <see cref="PlateFull"/> under the sine <see cref="PlateLevel"/> (10 degrees under level) and on the fit's top level, the
    /// ways off the fitted ramp by at most <see cref="PlateMiss"/> (root mean square).</summary>
    public const float PlateLevel = 0.17f, PlateFull = 0.9f, PlateMiss = 0.15f;

    /// <summary>
    /// What a lamp's own model shuts under its head: a lantern's light leaves through its panes, and the plate they stand on
    /// and the post under it shut every way steeper than the plate's rim, so the ground close round the post and the post's
    /// own faces under the head stand in the head's shadow. Along <see cref="PlateRays"/> ways spread evenly from level down
    /// to straight down, each way as open as the share of the places across the source (<paramref name="from"/>, each holding
    /// an equal share of its light, pulled toward the <paramref name="head"/> to <see cref="BulbShare"/> of their spread: the
    /// light inside the glass, not on it) whose light goes out along it past the model's solid triangles
    /// (<paramref name="triangles"/>, nine floats each, z-up), fitted (least squares, any level of full) as one ramp on the
    /// way's sine under level: open down to the rim's way less the soft edge the source's size gives, shut past it. As
    /// (F0, Fx, Fy, Fz), Godot's y-up in the model's space (each placement turns it, <see cref="Turned"/>): F0 + Fy·d
    /// (clamped to 0..1) for d the way from the lit point to the head, its y the sine under level. Null when the fit shuts
    /// no way.
    /// </summary>
    public static float[] PlateCut(Vec3 head, IReadOnlyList<Vec3> from, ReadOnlySpan<float> triangles)
    {
        if (PlateOpen(head, from, triangles) is not { } o) return null;
        double[] sin = o.Sin, open = o.Open;
        // a plate under the light leaves the ways near level open; shut there too, the light is not over a plate but inside
        // the model's body, which in the game glows from its own faces (the tracer's light): no cut
        double near = 0; int nearN = 0;
        for (int i = 0; i < PlateRays; i++)
            if (sin[i] < PlateLevel) { near += open[i]; nearN++; }
        if (nearN == 0 || near / nearN < PlateFull) return null;
        // the ramp from 1 at mid - width / 2 (level or under) to 0 at mid + width / 2, times its best level; the closest one
        double bestErr = double.MaxValue, bestMid = 2, bestWidth = 1, bestTop = 0;
        for (int a = 0; a <= 64; a++)
            for (int b = 1; b <= 32; b++)
            {
                double mid = a / 64.0, width = b / 32.0, sr = 0, rr = 0;
                if (mid < width / 2) continue;   // open at level and over it: only the plate's ways under it shut
                for (int i = 0; i < PlateRays; i++)
                {
                    double r = Math.Clamp((mid + width / 2 - sin[i]) / width, 0, 1);
                    sr += open[i] * r; rr += r * r;
                }
                double top = rr > 0 ? sr / rr : 0, err = 0;
                for (int i = 0; i < PlateRays; i++)
                {
                    double e = open[i] - top * Math.Clamp((mid + width / 2 - sin[i]) / width, 0, 1);
                    err += e * e;
                }
                if (err < bestErr - 1e-12) { bestErr = err; bestMid = mid; bestWidth = width; bestTop = top; }
            }
        if (bestMid - bestWidth / 2 >= 1) return null;
        // one plate's edge: fully open over it, and the ramp holds the ways (a model shutting them here and there, its bars
        // and frames, is not one edge): else no cut
        if (bestTop < PlateFull || Math.Sqrt(bestErr / PlateRays) > PlateMiss) return null;
        return new[] { (float)(bestMid / bestWidth + 0.5), 0f, (float)(1 / bestWidth), 0f };
    }

    // how open the way (x, y, z) (unit, z-up) is from head: 1 when the head sees out along it, else the share of the places
    // on the source on that side of the head (from; none: 0) that do
    static double OpenToward(Vec3 head, IReadOnlyList<Vec3> from, double x, double y, double z, ReadOnlySpan<float> triangles)
    {
        if (!Hits(head, x, y, z, triangles)) return 1;
        int n = 0, open = 0;
        if (from != null)
            foreach (var p in from)
            {
                if ((p.X - head.X) * x + (p.Y - head.Y) * y + (p.Z - head.Z) * z < 0) continue;
                n++;
                if (!Hits(p, x, y, z, triangles)) open++;
            }
        return n > 0 ? (double)open / n : 0;
    }

    // the i-th of n directions (the field's z-up) spread evenly over the sphere's cap from straight up down to z = low: a
    // golden spiral from the top down
    static (double X, double Y, double Z) Ray(int i, int n, double low, double golden)
    {
        double z = 1 - (1 - low) * (2.0 * i + 1) / (2.0 * n), r = Math.Sqrt(1 - z * z), phi = golden * i;
        return (r * Math.Cos(phi), r * Math.Sin(phi), z);
    }

    /// <summary>A lamp's sight (<see cref="Sight(Vec3, ReadOnlySpan{float})"/>: the open share, then three times the mean open
    /// direction, Godot's y-up) read in its model's z-up space, turned as a placement turns the model:
    /// <paramref name="basis"/> holds the placement's turn in its upper 3x3 (System.Numerics rows: the images of the model's
    /// x, y and z axes, z-up), made orthonormal first (Gram-Schmidt, x, then y, then z, as Godot's Basis.Orthonormalized), so
    /// its scale shuts nothing more and a mirrored placement mirrors the sight. Null stays null.</summary>
    public static float[] Turned(float[] sight, System.Numerics.Matrix4x4 basis)
    {
        if (sight == null) return null;
        System.Numerics.Vector3 Row(int r) => new(basis[r, 0], basis[r, 1], basis[r, 2]);
        var x = Row(0);
        var y = Row(1);
        var z = Row(2);
        x = System.Numerics.Vector3.Normalize(x);
        y = System.Numerics.Vector3.Normalize(y - System.Numerics.Vector3.Dot(x, y) * x);
        z = System.Numerics.Vector3.Normalize(z - System.Numerics.Vector3.Dot(x, z) * x - System.Numerics.Vector3.Dot(y, z) * y);
        // y-up (x, y, z) to the model's z-up (x, -z, y), turned, back to y-up; a lamp's floor form (four more) the same
        var turned = new float[sight.Length];
        for (int o = 0; o + 3 < sight.Length; o += 4)
        {
            float mx = sight[o + 1], my = -sight[o + 3], mz = sight[o + 2];
            var v = mx * x + my * y + mz * z;
            turned[o] = sight[o]; turned[o + 1] = v.X; turned[o + 2] = v.Z; turned[o + 3] = -v.Y;
        }
        return turned;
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

    // the lights a cycling lamp l may show, reaching as far as reach: each lens's that has a place (its sight, Open when
    // none) and every one of them lit at once (LightAt's mean); null when none has a place (it ranks from its head then)
    static Light[] Lenses(in Light l, NightLamps.GlowCycle cycle, float reach)
    {
        var list = new List<Light>();
        double x = 0, y = 0, z = 0, s = 0, sum = 0, v0 = 0, vx = 0, vy = 0, vz = 0;
        foreach (var p in cycle.Parts)
        {
            if (p.Size <= 0) continue;
            var v = p.Sight is { Length: 4 } sight ? sight : Open;
            var at = YUp(p.At);
            list.Add(l with { At = at, Range = reach, Size = p.Size, V0 = v[0], Vx = v[1], Vy = v[2], Vz = v[3] });
            double w = p.Weight * MathF.Max(p.Emit[0], MathF.Max(p.Emit[1], p.Emit[2]));
            x += w * at.X; y += w * at.Y; z += w * at.Z; s += w * p.Size; sum += w;
            v0 += w * v[0]; vx += w * v[1]; vy += w * v[2]; vz += w * v[3];
        }
        if (list.Count == 0) return null;
        if (sum > 0)
            list.Add(l with { At = new Vec3(x / sum, y / sum, z / sum), Range = reach, Size = (float)(s / sum),
                V0 = (float)(v0 / sum), Vx = (float)(vx / sum), Vy = (float)(vy / sum), Vz = (float)(vz / sum) });
        return list.ToArray();
    }

    // what light i gives a surface facing it at the cell (x0, z0) of side c at height y, its brightest channel, the most of
    // the cell's point nearest it and its four corners, its floor plate left open (Place's rank, Score); lens: the lights it
    // ranks by (Lenses), null its own
    static float CellScore(in Light l, Light[] lens, double x0, double z0, double c, double y)
    {
        if (lens == null) return CellScore(l, x0, z0, c, y);
        float s = 0;
        foreach (var k in lens) s = MathF.Max(s, CellScore(k, x0, z0, c, y));
        return s;
    }

    static float CellScore(in Light l, double x0, double z0, double c, double y)
    {
        double nx = Math.Clamp(l.At.X, x0, x0 + c), nz = Math.Clamp(l.At.Z, z0, z0 + c);
        return MathF.Max(MathF.Max(Score(l, nx, y, nz, false), Score(l, x0, y, z0, false)),
            MathF.Max(MathF.Max(Score(l, x0 + c, y, z0, false), Score(l, x0, y, z0 + c, false)), Score(l, x0 + c, y, z0 + c, false)));
    }

    // the grid over every lamp's reach, its cells filled with the lamps reaching them brightest at their nearest point
    // (a cycling one's by lenses, Lenses), then the census of what the cells leave out (Overflow)
    void Place(Light[][] lenses)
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
        // the lamps reaching each cell
        var reaching = new List<int>[Nx * Nz];
        for (int i = 0; i < Lights.Count; i++)
        {
            var l = Lights[i];
            int ax = Math.Max(0, (int)Math.Floor((l.At.X - l.Range - X0) / Cell)), bx = Math.Min(Nx - 1, (int)Math.Floor((l.At.X + l.Range - X0) / Cell));
            int az = Math.Max(0, (int)Math.Floor((l.At.Z - l.Range - Z0) / Cell)), bz = Math.Min(Nz - 1, (int)Math.Floor((l.At.Z + l.Range - Z0) / Cell));
            for (int cz = az; cz <= bz; cz++)
            for (int cx = ax; cx <= bx; cx++)
                if (Reaches(l, cx, cz)) (reaching[cz * Nx + cx] ??= new List<int>()).Add(i);
        }
        Parallel.For(0, Nz, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 2) }, cz =>
        {
            var floors = new List<double>();
            var best = new List<float>();
            var rank = new List<(float Rank, float Most, int Id)>();
            var at = new List<float>();
            for (int cx = 0; cx < Nx; cx++)
            {
                var list = reaching[cz * Nx + cx];
                if (list == null) continue;
                // the floors of the lamps reaching the cell (their bases to the nearest block top)
                floors.Clear();
                foreach (int i in list)
                {
                    double f = FloorOf(Lights[i]);
                    if (!floors.Contains(f)) floors.Add(f);
                }
                // each lamp at each floor by its light at the cell's point nearest it, or at a corner where that is more (a
                // lamp its own model shuts in below lights the cell's sides, not the point under it): two cells beside each
                // other rank a lamp by what it gives their shared edge at most, not by their centres
                at.Clear();
                best.Clear();
                foreach (double y in floors) best.Add(0f);
                foreach (int i in list)
                {
                    double x0 = X0 + cx * Cell, z0 = Z0 + cz * Cell;
                    for (int f = 0; f < floors.Count; f++)
                    {
                        float s = CellScore(Lights[i], lenses[i], x0, z0, Cell, floors[f]);
                        at.Add(s);
                        best[f] = MathF.Max(best[f], s);
                    }
                }
                // ranked by the most it gives a floor against the brightest lamp there: each floor's brightest lamps take
                // the slots, not a floor's under the next floor's
                rank.Clear();
                for (int j = 0; j < list.Count; j++)
                {
                    float r = 0, most = 0;
                    for (int f = 0; f < floors.Count; f++)
                    {
                        float s = at[j * floors.Count + f];
                        most = MathF.Max(most, s);
                        if (best[f] > 0) r = MathF.Max(r, s / best[f]);
                    }
                    rank.Add((r, most, list[j]));
                }
                rank.Sort((p, q) => p.Rank != q.Rank ? q.Rank.CompareTo(p.Rank) : p.Most != q.Most ? q.Most.CompareTo(p.Most) : p.Id.CompareTo(q.Id));
                for (int k = 0; k < Math.Min(Slots, rank.Count); k++) Cells[(cz * Nx + cx) * Slots + k] = (byte)(rank[k].Id + 1);
            }
        });
        // which edges and corners each slot's lamp lights exactly: at the reach the cells were filled by (a cycling lamp's
        // grown), so the next cell's leaving it out means it reached that cell too
        Masks = new byte[Cells.Length];
        for (int cz = 0; cz < Nz; cz++)
        for (int cx = 0; cx < Nx; cx++)
        for (int s = 0, at = (cz * Nx + cx) * Slots; s < Slots && Cells[at + s] != 0; s++)
        {
            int i = Cells[at + s] - 1;
            bool w = Covers(i, cx - 1, cz), e = Covers(i, cx + 1, cz), n = Covers(i, cx, cz - 1), so = Covers(i, cx, cz + 1);
            int m = (w ? 1 : 0) | (e ? 2 : 0) | (n ? 4 : 0) | (so ? 8 : 0);
            if (w && n && Covers(i, cx - 1, cz - 1)) m |= 16;
            if (e && n && Covers(i, cx + 1, cz - 1)) m |= 32;
            if (w && so && Covers(i, cx - 1, cz + 1)) m |= 64;
            if (e && so && Covers(i, cx + 1, cz + 1)) m |= 128;
            Masks[at + s] = (byte)m;
        }
        Census();
    }

    // lamp l reaches cell (cx, cz): the cell's point nearest it (edges included) within its range, on the ground plane; the
    // light past that is 0 at any height (the window ends at the range in 3D)
    bool Reaches(in Light l, int cx, int cz)
    {
        double nx = Math.Clamp(l.At.X, X0 + cx * Cell, X0 + (cx + 1) * Cell), nz = Math.Clamp(l.At.Z, Z0 + cz * Cell, Z0 + (cz + 1) * Cell);
        return (nx - l.At.X) * (nx - l.At.X) + (nz - l.At.Z) * (nz - l.At.Z) < (double)l.Range * l.Range;
    }

    /// <summary>The floor lamp <paramref name="l"/> stands on: its base's height to the nearest block top (<see cref="Floor"/>).</summary>
    public static double FloorOf(in Light l) => Math.Floor((l.At.Y - l.Drop) / Floor + 0.5) * Floor;

    /// <summary>Whether cell (<paramref name="cx"/>, <paramref name="cz"/>) lights lamp <paramref name="i"/> exactly wherever
    /// it gives light there: it names the lamp, the lamp does not reach it, or it lies outside the grid (past every lamp's
    /// reach).</summary>
    public bool Covers(int i, int cx, int cz)
    {
        if (cx < 0 || cz < 0 || cx >= Nx || cz >= Nz) return true;
        return Array.IndexOf(Cells, (byte)(i + 1), (cz * Nx + cx) * Slots, Slots) >= 0 || !Reaches(Lights[i], cx, cz);
    }

    // lattice point (gx, gz) (Rest): whether every cell it lies on covers lamp i
    bool NodeCovers(int i, int gx, int gz)
    {
        const int q = RestNodes - 1;
        int x1 = gx / q, z1 = gz / q, x0 = gx % q == 0 ? x1 - 1 : x1, z0 = gz % q == 0 ? z1 - 1 : z1;
        for (int cz = z0; cz <= z1; cz++)
        for (int cx = x0; cx <= x1; cx++)
            if (!Covers(i, cx, cz)) return false;
        return true;
    }

    /// <summary>The share of a slot's exact light at (<paramref name="fx"/>, <paramref name="fz"/>) (0..1 across the cell)
    /// for its <paramref name="mask"/> (<see cref="Masks"/>): 1 at the points inside the cell's edges and at each edge or
    /// corner whose bit is set, 0 at the others, taken between the nearest four of the cell's <see cref="RestNodes"/> by
    /// <see cref="RestNodes"/> points as <see cref="Packed"/> is (ms2_lamps.gdshaderinc's ms2_lamp_share).</summary>
    public static float Share(byte mask, double fx, double fz)
    {
        if (mask == 255) return 1f;
        const int last = RestNodes - 1;
        double px = Math.Clamp(fx, 0, 1) * last, pz = Math.Clamp(fz, 0, 1) * last;
        int i = Math.Min((int)px, last - 1), j = Math.Min((int)pz, last - 1);
        float ux = (float)(px - i), uz = (float)(pz - j);
        float N(int k, int l)
        {
            int bit = 8;
            if (k == 0) bit = l == 0 ? 4 : l == last ? 6 : 0;
            else if (k == last) bit = l == 0 ? 5 : l == last ? 7 : 1;
            else if (l == 0) bit = 2;
            else if (l == last) bit = 3;
            return ((mask | 256) >> bit) & 1;
        }
        return (N(i, j) * (1 - ux) + N(i + 1, j) * ux) * (1 - uz) + (N(i, j + 1) * (1 - ux) + N(i + 1, j + 1) * ux) * uz;
    }

    // the lattice's points: the light facing up of the lamps a cell touching the point leaves out (Rest), from a floor
    // under the lowest lamp's (ground dipping under it) to the first layer over the highest head (none facing up there)
    void Remainder()
    {
        if (Lights.Count == 0) return;
        bool any = false;
        for (int at = Slots - 1; at < Cells.Length && !any; at += Slots) any = Cells[at] != 0;
        if (!any) return;
        var cycling = new HashSet<int>(Cycling);
        var left = new List<int>();
        double lo = double.MaxValue, hi = double.MinValue;
        for (int i = 0; i < Lights.Count; i++)
        {
            if (cycling.Contains(i)) continue;
            left.Add(i);
            lo = Math.Min(lo, Lights[i].At.Y - Lights[i].Drop);
            hi = Math.Max(hi, Lights[i].At.Y);
        }
        if (left.Count == 0) return;
        const int q = RestNodes - 1;
        Wx = Nx * q + 1;
        Wz = Nz * q + 1;
        Y0 = (float)((Math.Floor(lo / Floor) - 2) * Floor);
        double top = (Math.Ceiling(hi / Floor) + 2) * Floor;
        // layers a floor apart on the blocks' tops (wider past the budget, by whole floors)
        long most = Math.Max(2, RestBudget / ((long)Wx * Wz));
        for (Rise = Floor; (long)Math.Ceiling((top - Y0) / Rise) + 1 > most; Rise += Floor) { }
        Ny = (int)Math.Ceiling((top - Y0) / Rise) + 1;
        Layers = new float[Ny];
        for (int k = 0; k < Ny; k++) Layers[k] = Y0 + k * Rise;
        Packed = new uint[Wx * Wz * Ny];
        for (int a = 0; a < Faces.Length; a++) Faces[a] = new uint[Packed.Length];
        for (int a = 0; a < Tilts.Length; a++) Tilts[a] = new uint[Packed.Length];
        Ends = new ushort[Packed.Length];
        // at each point, between each layer and the next: the share of the height between them the highest and lowest
        // head of a lamp left out there lies at (none: -1 and 2)
        var hiHead = new float[Packed.Length];
        var loHead = new float[Packed.Length];
        Array.Fill(hiHead, -1f);
        Array.Fill(loHead, 2f);
        double span = (double)Cell / q;
        var rows = new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 2) };
        Parallel.For(0, Wz, rows, gz =>
        {
            double z = Z0 + gz * span;
            foreach (int i in left)
            {
                var l = Lights[i];
                int kh = Below(l.At.Y);
                if (kh < 0 || kh >= Ny - 1 || Layers[kh] >= l.At.Y) continue;
                double dz = z - l.At.Z, r2 = (double)l.Range * l.Range;
                if (dz * dz >= r2) continue;
                double half = Math.Sqrt(r2 - dz * dz);
                int gx0 = Math.Max(0, (int)Math.Ceiling((l.At.X - half - X0) / span)), gx1 = Math.Min(Wx - 1, (int)Math.Floor((l.At.X + half - X0) / span));
                float h = (float)((l.At.Y - Layers[kh]) / Rise);
                for (int gx = gx0; gx <= gx1; gx++)
                {
                    if (NodeCovers(i, gx, gz)) continue;
                    int t = (kh * Wz + gz) * Wx + gx;
                    hiHead[t] = MathF.Max(hiHead[t], h);
                    loHead[t] = MathF.Min(loHead[t], h);
                }
            }
        });
        // the ends: at the highest head (up) and the lowest (down) of the point and the eight around it, so the shaders'
        // blend of four points' ends never takes one of them over (under) its heads; 255 with none
        Parallel.For(0, Wz, rows, gz =>
        {
            for (int k = 0; k < Ny; k++)
            for (int gx = 0; gx < Wx; gx++)
            {
                float up = 1, down = 1;
                for (int bz = Math.Max(0, gz - 1); bz <= Math.Min(Wz - 1, gz + 1); bz++)
                for (int bx = Math.Max(0, gx - 1); bx <= Math.Min(Wx - 1, gx + 1); bx++)
                {
                    int b = (k * Wz + bz) * Wx + bx;
                    if (hiHead[b] < 0) continue;
                    up = MathF.Min(up, hiHead[b]);
                    down = MathF.Min(down, 1 - loHead[b]);
                }
                Ends[(k * Wz + gz) * Wx + gx] = (ushort)(EndByte(up) | EndByte(down) << 8);
            }
        });
        // a row of points at a time: the light on a surface facing +y, +x, -x, +z, -z and -y, rgb each, then the side
        // faces' (+x, -x, +z, -z) lamps' vertical parts, under the point and over it, their brightness's; one row buffer a
        // worker, cleared for each row (a new one a row was ~1 MB each on the large heap, Ludari ~370 MB a bake)
        const int Per = 26;
        Parallel.For(0, Wz, rows, () => new float[Wx * Ny * Per], (gz, _, row) =>
        {
            Array.Clear(row);
            double z = Z0 + gz * span;
            foreach (int i in left)
            {
                var l = Lights[i];
                double dz = z - l.At.Z, r2 = (double)l.Range * l.Range;
                if (dz * dz >= r2) continue;
                double half = Math.Sqrt(r2 - dz * dz);
                int gx0 = Math.Max(0, (int)Math.Ceiling((l.At.X - half - X0) / span)), gx1 = Math.Min(Wx - 1, (int)Math.Floor((l.At.X + half - X0) / span));
                int k0 = Math.Max(0, Below(l.At.Y - l.Range)), k1 = Math.Min(Ny - 1, Below(l.At.Y + l.Range) + 1);
                for (int gx = gx0; gx <= gx1; gx++)
                {
                    if (NodeCovers(i, gx, gz)) continue;
                    double x = X0 + gx * span;
                    for (int k = k0; k <= k1; k++)
                    {
                        // the light facing the lamp, on the three faces toward it by how square each faces it
                        double y = Layers[k], tx = l.At.X - x, ty = l.At.Y - y, tz = l.At.Z - z;
                        double d = Math.Sqrt(tx * tx + ty * ty + tz * tz);
                        if (d <= 1e-6) continue;
                        var (r, g, b) = At(l, new Vec3(x, y, z), new Vec3(tx / d, ty / d, tz / d));
                        if (r + g + b <= 0) continue;
                        int o = (k * Wx + gx) * Per;
                        void Add(int face, double cos)
                        {
                            float c = (float)cos;
                            row[o + face * 3] += r * c; row[o + face * 3 + 1] += g * c; row[o + face * 3 + 2] += b * c;
                        }
                        double ax = Math.Abs(tx) / d, ay = Math.Abs(ty) / d, az = Math.Abs(tz) / d;
                        Add(ty >= 0 ? 0 : 5, ay);
                        Add(tx >= 0 ? 1 : 2, ax);
                        Add(tz >= 0 ? 3 : 4, az);
                        if (ax + az > 0)
                        {
                            float up = (float)(ay / (ax + az)) * (r + g + b);
                            int v = o + 18 + (ty >= 0 ? 4 : 0);
                            row[v + (tx >= 0 ? 0 : 1)] += up * (float)ax;
                            row[v + (tz >= 0 ? 2 : 3)] += up * (float)az;
                        }
                    }
                }
            }
            // as the GPU holds them: the shared exponent's rgb
            for (int k = 0; k < Ny; k++)
            for (int gx = 0; gx < Wx; gx++)
            {
                int o = (k * Wx + gx) * Per, t = (k * Wz + gz) * Wx + gx;
                Packed[t] = PackRgb9e5(row[o], row[o + 1], row[o + 2]);
                for (int a = 0; a < Faces.Length; a++)
                    Faces[a][t] = PackRgb9e5(row[o + 3 + a * 3], row[o + 4 + a * 3], row[o + 5 + a * 3]);
                for (int over = 0; over < 2; over++)
                {
                    uint bytes = 0;
                    for (int h = 0; h < 4; h++)
                    {
                        float side = row[o + 3 + h * 3] + row[o + 4 + h * 3] + row[o + 5 + h * 3], up = row[o + 18 + over * 4 + h];
                        if (side > 0 && up > 0) bytes |= (uint)Math.Round(Math.Atan2(up, side) / (Math.PI / 2) * 255) << (8 * h);
                    }
                    Tilts[over][t] = bytes;
                }
            }
            return row;
        }, _ => { });
    }

    // an end (Ends) as its byte: never past the share (1/255 the least)
    static int EndByte(float share) => Math.Clamp((int)Math.Floor(share * 255), 1, 255);

    // whether some cell lamp i reaches leaves it out (a lattice point then holds it)
    bool LeftOut(int i)
    {
        var l = Lights[i];
        int ax = Math.Max(0, (int)Math.Floor((l.At.X - l.Range - X0) / Cell)), bx = Math.Min(Nx - 1, (int)Math.Floor((l.At.X + l.Range - X0) / Cell));
        int az = Math.Max(0, (int)Math.Floor((l.At.Z - l.Range - Z0) / Cell)), bz = Math.Min(Nz - 1, (int)Math.Floor((l.At.Z + l.Range - Z0) / Cell));
        for (int cz = az; cz <= bz; cz++)
        for (int cx = ax; cx <= bx; cx++)
            if (!Covers(i, cx, cz)) return true;
        return false;
    }

    // the highest layer at or under height y (-1 under the lowest)
    int Below(double y)
    {
        int k = Array.BinarySearch(Layers, (float)y);
        return k >= 0 ? k : ~k - 1;
    }

    /// <summary>The lattice's layer (fractional, 0 at <see cref="Y0"/>) at height <paramref name="y"/> (y-up).</summary>
    public double LayerOf(double y) => Ny == 0 ? 0 : (y - Y0) / Rise;

    /// <summary>The left-out light <see cref="Packed"/> holds at lattice point <paramref name="gx"/>, <paramref name="gz"/>
    /// of layer <paramref name="k"/>.</summary>
    public (float R, float G, float B) RestPoint(int gx, int gz, int k) => UnpackRgb9e5(Packed[(k * Wz + gz) * Wx + gx]);

    /// <summary>Linear rgb (0 up) as RGB9E5 (a 9-bit mantissa a channel, a shared 5-bit exponent, bias 15: red in bits 0-8,
    /// green 9-17, blue 18-26, the exponent 27-31), rounded to nearest as EXT_texture_shared_exponent packs it.</summary>
    public static uint PackRgb9e5(float r, float g, float b)
    {
        const float most = 511f / 512f * 65536f;
        r = Math.Clamp(r, 0f, most); g = Math.Clamp(g, 0f, most); b = Math.Clamp(b, 0f, most);
        float m = MathF.Max(r, MathF.Max(g, b));
        if (m <= 0) return 0;
        int e = Math.Max(-16, (int)MathF.Floor(MathF.Log2(m))) + 16;
        double scale = Math.Pow(2, e - 24);
        if ((int)Math.Floor(m / scale + 0.5) == 512) { e++; scale *= 2; }
        uint Q(float c) => (uint)Math.Min(511, Math.Floor(c / scale + 0.5));
        return Q(r) | Q(g) << 9 | Q(b) << 18 | (uint)e << 27;
    }

    /// <summary>The linear rgb RGB9E5 <paramref name="t"/> holds (<see cref="PackRgb9e5"/>).</summary>
    public static (float R, float G, float B) UnpackRgb9e5(uint t)
    {
        float scale = MathF.ScaleB(1f, (int)(t >> 27) - 24);
        return ((t & 511) * scale, (t >> 9 & 511) * scale, (t >> 18 & 511) * scale);
    }

    /// <summary>The left-out light (<see cref="Packed"/>) at <paramref name="x"/>, <paramref name="y"/>, <paramref name="z"/>
    /// (y-up), linear rgb, between its eight nearest points as ms2_lamps.gdshaderinc's sampler takes it (past the lattice's
    /// edge its edge's); 0 with no Rest.</summary>
    public (float R, float G, float B) RestAt(double x, double y, double z) => Lattice(Packed, x, y, z, 0);

    /// <summary>The left-out light at <paramref name="p"/> (y-up) on a surface facing <paramref name="n"/> (unit), as
    /// ms2_lamps.gdshaderinc takes it: the faces (<see cref="Packed"/> up, <see cref="Faces"/>) its normal points to, each
    /// between the eight nearest points, by the normal's x, y and z, a side face less by its y times the tangent of its
    /// lamps' angle under (a surface facing up) or over it (<see cref="Tilts"/>); the up or down face between two layers
    /// by where its light ends there (<see cref="Ends"/>); a surface facing up loses from the up face the light of the side
    /// faces it turns away from (the lamps on that side low enough that it no longer faces them): by the normal's part on
    /// that side the side face itself would not take against those lamps' angle over the point, never under none. (The
    /// same on a surface facing down leaves it darker than its lamps.)</summary>
    public (float R, float G, float B) RestFacing(Vec3 p, Vec3 n)
    {
        if (Packed.Length == 0) return (0, 0, 0);
        bool up = n.Y >= 0;
        var (yr, yg, yb) = Lattice(up ? Packed : Faces[4], p.X, p.Y, p.Z, up ? 0 : 1);
        var (xr, xg, xb) = Lattice(n.X >= 0 ? Faces[0] : Faces[1], p.X, p.Y, p.Z);
        var (zr, zg, zb) = Lattice(n.Z >= 0 ? Faces[2] : Faces[3], p.X, p.Y, p.Z);
        var tilt = TiltAt(Tilts[up ? 0 : 1], p.X, p.Y, p.Z);
        float wy = (float)Math.Abs(n.Y), sx = (float)Math.Abs(n.X), sz = (float)Math.Abs(n.Z);
        float wx = SideShare(sx, wy, tilt[n.X >= 0 ? 0 : 1]), wz = SideShare(sz, wy, tilt[n.Z >= 0 ? 2 : 3]);
        float lr = wy * yr, lg = wy * yg, lb = wy * yb;
        if (up)
        {
            var (ar, ag, ab) = Lattice(n.X >= 0 ? Faces[1] : Faces[0], p.X, p.Y, p.Z);
            var (cr, cg, cb) = Lattice(n.Z >= 0 ? Faces[3] : Faces[2], p.X, p.Y, p.Z);
            var over = TiltAt(Tilts[1], p.X, p.Y, p.Z);
            float kx = sx - SideShare(sx, wy, over[n.X >= 0 ? 1 : 0]), kz = sz - SideShare(sz, wy, over[n.Z >= 0 ? 3 : 2]);
            lr = MathF.Max(lr - kx * ar - kz * cr, 0);
            lg = MathF.Max(lg - kx * ag - kz * cg, 0);
            lb = MathF.Max(lb - kx * ab - kz * cb, 0);
        }
        return (lr + wx * xr + wz * zr, lg + wx * xg + wz * zg, lb + wx * xb + wz * zb);
    }

    /// <summary>The share of a side face a surface takes: its normal's part on that side less its y times the tangent of
    /// the face's lamps' angle (<paramref name="tilt"/>, 0..1 for level..straight under or over; the tangent at most 64),
    /// never under 0. The angle stops short of straight (0.996, a tangent of ~159 the cap of 64 still decides): at 1 the
    /// float tangent turns large and negative and would light the point. As ms2_lamps.gdshaderinc's ms2_lamp_side.</summary>
    public static float SideShare(float side, float y, float tilt) => MathF.Max(side - y * MathF.Min(MathF.Tan(MathF.Min(tilt, 0.996f) * (MathF.PI / 2)), 64f), 0f);

    // Tilts' four bytes between the eight nearest points, as the shaders' sampler takes them (unorm)
    float[] TiltAt(uint[] at, double x, double y, double z)
    {
        var tilt = new float[4];
        if (at.Length == 0) return tilt;
        const int q = RestNodes - 1;
        double gx = Math.Clamp((x - X0) / Cell * q, 0, Wx - 1), gz = Math.Clamp((z - Z0) / Cell * q, 0, Wz - 1), gy = Math.Clamp(LayerOf(y), 0, Ny - 1);
        int ix = Math.Min((int)gx, Wx - 2), iz = Math.Min((int)gz, Wz - 2), iy = Math.Min((int)gy, Ny - 2);
        float ux = (float)(gx - ix), uz = (float)(gz - iz), uy = (float)(gy - iy);
        for (int k = 0; k < 8; k++)
        {
            int dx = k & 1, dz = k >> 1 & 1, dy = k >> 2;
            float w = (dx == 1 ? ux : 1 - ux) * (dz == 1 ? uz : 1 - uz) * (dy == 1 ? uy : 1 - uy);
            uint t = at[((iy + dy) * Wz + iz + dz) * Wx + ix + dx];
            for (int c = 0; c < 4; c++) tilt[c] += (t >> (8 * c) & 255) / 255f * w;
        }
        return tilt;
    }

    // one of the lattice's arrays between its eight nearest points, as the shaders' sampler takes it (past the lattice's
    // edge its edge's), RGB9E5 rgb; an up face (end 0) or a down face (end 1) between two layers by its Ends there (taken
    // at the lower layer, between the four nearest points)
    (float, float, float) Lattice(uint[] at, double x, double y, double z, int end = -1)
    {
        if (at.Length == 0) return (0, 0, 0);
        const int q = RestNodes - 1;
        double gx = Math.Clamp((x - X0) / Cell * q, 0, Wx - 1), gz = Math.Clamp((z - Z0) / Cell * q, 0, Wz - 1), gy = Math.Clamp(LayerOf(y), 0, Ny - 1);
        int ix = Math.Min((int)gx, Wx - 2), iz = Math.Min((int)gz, Wz - 2), iy = Math.Min((int)gy, Ny - 2);
        float ux = (float)(gx - ix), uz = (float)(gz - iz), uy = (float)(gy - iy);
        if (end >= 0 && Ends.Length > 0)
        {
            float e = 0;
            for (int k = 0; k < 4; k++)
            {
                int dx = k & 1, dz = k >> 1;
                e += (Ends[(iy * Wz + iz + dz) * Wx + ix + dx] >> (8 * end) & 255) / 255f * (dx == 1 ? ux : 1 - ux) * (dz == 1 ? uz : 1 - uz);
            }
            e = MathF.Max(e, 1f / 255);
            uy = end == 0 ? MathF.Min(uy / e, 1f) : 1f - MathF.Min((1f - uy) / e, 1f);
        }
        float r = 0, g = 0, b = 0;
        for (int k = 0; k < 8; k++)
        {
            int dx = k & 1, dz = k >> 1 & 1, dy = k >> 2;
            float w = (dx == 1 ? ux : 1 - ux) * (dz == 1 ? uz : 1 - uz) * (dy == 1 ? uy : 1 - uy);
            uint t = at[((iy + dy) * Wz + iz + dz) * Wx + ix + dx];
            var c = UnpackRgb9e5(t);
            r += c.Item1 * w; g += c.Item2 * w; b += c.Item3 * w;
        }
        return (r, g, b);
    }

    /// <summary>The lamps' light (linear rgb, a white surface's, at full night) at <paramref name="p"/> (y-up) facing
    /// <paramref name="n"/> (unit) as cell (<paramref name="cx"/>, <paramref name="cz"/>) gives it, the point taken on
    /// the cell (its edges included): each lamp it names by its exact light (<see cref="At"/>) times its
    /// <see cref="Share"/> there, and the left-out light (<see cref="RestFacing"/>). ms2_lamps.gdshaderinc's ms2_lamps is this; the
    /// light takes no view direction.</summary>
    public (float R, float G, float B) Shown(int cx, int cz, Vec3 p, Vec3 n)
    {
        if (cx < 0 || cz < 0 || cx >= Nx || cz >= Nz) return (0, 0, 0);
        double fx = (p.X - X0) / Cell - cx, fz = (p.Z - Z0) / Cell - cz;
        float r = 0, g = 0, b = 0;
        for (int s = 0, at = (cz * Nx + cx) * Slots; s < Slots && Cells[at + s] != 0; s++)
        {
            float k = Share(Masks[at + s], fx, fz);
            if (k <= 0) continue;
            var (lr, lg, lb) = At(Lights[Cells[at + s] - 1], p, n);
            r += k * lr; g += k * lg; b += k * lb;
        }
        var (rr, rg, rb) = RestFacing(p, n);
        return (r + rr, g + rg, b + rb);
    }

    /// <summary>A seam test of the grid: every edge between two cells, at nine points along it (its ends and points
    /// included), at the base height of every lamp either cell names and 150 units over it, facing up, along each of the
    /// four ground ways, tilted halfway to each, and down, the light (<see cref="Shown"/>) each of the two cells gives the
    /// same point; an edge is a seam where the two differ by one display step or more (<see cref="Steps"/>, either way,
    /// any channel). The lamps' light takes no view direction, so what holds for one camera holds for all.</summary>
    public SeamCount Seams()
    {
        var count = new SeamCount();
        var heights = new List<double>();
        for (int axis = 0; axis < 2; axis++)
        for (int e = 1; e < (axis == 0 ? Nx : Nz); e++)
        for (int c = 0; c < (axis == 0 ? Nz : Nx); c++)
        {
            int ax = axis == 0 ? e - 1 : c, az = axis == 0 ? c : e - 1, bx = axis == 0 ? e : c, bz = axis == 0 ? c : e;
            int a = (az * Nx + ax) * Slots, b = (bz * Nx + bx) * Slots;
            if (Cells[a] == 0 && Cells[b] == 0) continue;
            heights.Clear();
            foreach (int at in new[] { a, b })
                for (int s = 0; s < Slots && Cells[at + s] != 0; s++)
                {
                    var l = Lights[Cells[at + s] - 1];
                    double y = Math.Round(l.At.Y - l.Drop);
                    if (!heights.Contains(y)) heights.Add(y);
                    if (!heights.Contains(y + 150)) heights.Add(y + 150);
                }
            count.Edges++;
            float worst = 0;
            for (int m = 0; m <= 8; m++)
            {
                double t = (c + m / 8.0) * Cell, x = axis == 0 ? X0 + e * Cell : X0 + t, z = axis == 0 ? Z0 + t : Z0 + e * Cell;
                foreach (double y in heights)
                foreach (var n in SeamNormals)
                {
                    var p = new Vec3(x, y, z);
                    var (r0, g0, b0) = Shown(ax, az, p, n);
                    var (r1, g1, b1) = Shown(bx, bz, p, n);
                    float step = MathF.Max(Apart(r0, r1), MathF.Max(Apart(g0, g1), Apart(b0, b1)));
                    if (step <= worst) continue;
                    worst = step;
                    if (step > count.Worst) (count.Worst, count.X, count.Y, count.Z) = (step, (float)x, (float)y, (float)z);
                }
            }
            if (worst >= 1) count.Seams++;
        }
        return count;
    }

    /// <summary>What <see cref="Seams"/> finds: the cell edges it looked at, those with a step of one display step or
    /// more, and the largest step, at (<see cref="X"/>, <see cref="Y"/>, <see cref="Z"/>).</summary>
    public sealed class SeamCount
    {
        public int Edges, Seams;
        public float Worst, X, Y, Z;
        public override string ToString() => $"{Seams} seams of {Edges} edges, worst {Worst:0.00} at {X:0},{Y:0},{Z:0}";
    }

    static float Apart(float a, float b) => MathF.Max(Steps(a, b), Steps(b, a));

    static readonly Vec3[] SeamNormals = MakeNormals();

    static Vec3[] MakeNormals()
    {
        var list = new List<Vec3> { new(0, 1, 0), new(0, -1, 0) };
        double h = Math.Sqrt(0.5);
        foreach (var (x, z) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
        {
            list.Add(new Vec3(x, 0, z));
            list.Add(new Vec3(x * h, h, z * h));
        }
        return list.ToArray();
    }

    /// <summary>The grid's image (Rgba8, <see cref="Slots"/> / 2 texels a cell side by side, row by row (z)): the cell's <see cref="Slots"/>
    /// lamp bytes (<see cref="Cells"/>), then their <see cref="Masks"/>.</summary>
    public byte[] Texels()
    {
        var t = new byte[Cells.Length * 2];
        for (int c = 0; c < Nx * Nz; c++)
        {
            Buffer.BlockCopy(Cells, c * Slots, t, c * Slots * 2, Slots);
            Buffer.BlockCopy(Masks, c * Slots, t, c * Slots * 2 + Slots, Slots);
        }
        return t;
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

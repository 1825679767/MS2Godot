using System;
using Godot;
using Ms2.Formats.World;

namespace Ms2Godot;

/// <summary>
/// The field's point and spot lights (FieldLightSet: the xblock's PointLight / SpotLight entities) for the shaders: their
/// values as vec4 global shader parameters, six per light (ms2_lights.gdshaderinc's layout, ms2_l&lt;light&gt;_&lt;row&gt;), and
/// their count. The shaders evaluate the client's light fragments from them; each field draw masks out the lights the client does not attach to it
/// (FieldBuilder, ms2_light_off), and characters take every light. No Godot light nodes.
/// <para>Colours are times the dimmer as the light entity gives it, times the HDR light scale: MS2LightService::
/// HandleEntityEnterWorld @0x1414c08e0 (ms2lightservice.cpp:407-435) raises every entering light's dimmer by 1.1 unless HDR
/// and the post-processing step 3 are on, and SetHdr (gameoptionstruct.cpp:2081-2090) rescales every stored light through
/// ScaleLightIntensity @0x1414c0820 (ms2lightservice.cpp:395-403; GraphicGates.LightDimmerScale). Effect lights are light
/// entities too (CLightEffect adds an "EffectPointLight", lighteffectparam.cpp:363-377), so they take the scale as well
/// (FieldLightSet.PutColourRows). A rescale only rewrites colours: OnPropertyUpdate (ms2lightservice.cpp:218-232) relights
/// on Position and Rotation only, so the receivers stay as picked. STILL-OPEN: the client's first pick at field enter may
/// see the scaled dimmer (FieldLightSet.PriorityFor's intensity term); here it is made with the entities' own dimmers.</para>
/// <para>No shadow maps: a light with CastShadows gets an NiShadowGenerator at the map-object shadow level
/// (LightService::UpdateShadowCaster, LightService.cpp:889-918; MS2LightService::UpdateLightShadow,
/// ms2lightservice.cpp:356-385). STILL-OPEN: those point and spot shadows (31 light entities set CastShadows).</para>
/// </summary>
public static class FieldLights
{
    /// <summary>Rows (vec4 globals) per light.</summary>
    const int Rows = 6;
    /// <summary>The light mask is a float instance uniform: 24 bits are exact.</summary>
    internal const int MaxLights = 24;
    /// <summary>How many lamp and glowing object lights the path tracer gets (<see cref="NightLamps.Traced"/>): what its
    /// light buffer (<see cref="EffectGlow.TracerLights"/>) holds besides the sun and the <see cref="MaxLights"/> field and effect lights, so it never drops one of
    /// those, nor a lamp's light as the camera moves.</summary>
    internal const int TracedLampCap = EffectGlow.TracerLights - 1 - MaxLights;

    static FieldLightSet current;
    /// <summary>The HDR light scale every light's dimmer is times (GraphicGates.LightDimmerScale).</summary>
    static float scale = 1;
    /// <summary>The field's own lights' extra dimmer factor (the day and night cycle's lamps at night, Field.DayNight); 1 otherwise.
    /// Effect lights keep theirs.</summary>
    static float fieldBoost = 1;
    /// <summary>The night lamp lights' dimmer factor (FieldLight.Night, the cycle's night share); 0 until the cycle sets it.</summary>
    static float nightLamps;
    /// <summary>The rows as the shaders should see them: row r of light i at (r * MaxLights + i) * 4.</summary>
    static readonly float[] data = new float[MaxLights * Rows * 4];
    /// <summary>The rows as last set on the globals (all 0 at start, as project.godot declares them).</summary>
    static readonly float[] sent = new float[MaxLights * Rows * 4];
    static readonly StringName[] rowNames = RowNames();
    static readonly StringName countName = "ms2_light_count";

    /// <summary>Sets the field's lights, each dimmer times <paramref name="dimmerScale"/>; returns how many. There are rows for
    /// as many lights as the light mask holds (<see cref="MaxLights"/>), and only the rows that changed are set, so an effect
    /// light that starts or ends only rewrites its own (<see cref="Refresh"/>), and one that follows its node only its place row
    /// when it moved (<see cref="Move"/>): nothing else is set per frame.</summary>
    public static int Add(FieldLightSet set, float dimmerScale)
    {
        scale = dimmerScale;
        SetFieldBoost(1);
        nightLamps = 0;
        SetLamps(null);
        int n = Math.Min(set?.Lights.Count ?? 0, MaxLights);
        if (set != null && set.Lights.Count > MaxLights) GD.PushWarning($"field lights: {set.Lights.Count} lights, using the first {MaxLights}");
        current = set;
        Array.Clear(data);
        for (int i = 0; i < n; i++) PutLight(i, set.Lights[i], scale * (set.Lights[i].Night ? nightLamps : 1), true);
        Publish(n);
        return n;
    }

    /// <summary>Drops the field's light set (a field change: the next field's Add comes only after its build). Effect lights
    /// started until then get null and are tried again (CombatLayer, RegionSkills), so none lands in the old field's set.
    /// <paramref name="set"/>: only when it is still the current one (a field leaving after the next one's Add keeps that).</summary>
    public static void Clear(FieldLightSet set = null)
    {
        if (set != null && current != set) return;
        current = null;
        trackedEffectSet = null;
        Array.Clear(trackedEffects);
        anyEffectClamped = false;
        lampsOn = false;
        PublishLampDim();
    }

    /// <summary>Starts an effect light at a client-space place (CLightEffect, FieldLightSet.StartEffect); null when the field has
    /// no free slot. Its rows set once, at the start.</summary>
    public static FieldLight Start(EffectLightParam p, Ms2.Formats.Model.Vec3 position)
    {
        if (current == null) return null;
        var l = current.StartEffect(p, position);
        if (l != null) Refresh();
        return l;
    }

    /// <summary>Ends an effect light: its slot goes dark and free. Its rows set once, at the end.</summary>
    public static void End(FieldLight l)
    {
        if (current == null || l == null) return;
        current.EndEffect(l);
        Refresh();
    }

    /// <summary>An effect light that follows its parent node moved (CLightEffect::vfunc_9 @0x14144acc0 to FUN_14144b0d0
    /// @0x14144b0d0, lighteffectparam.cpp: each update sets the light entity's place to its node's world translate) to
    /// <paramref name="position"/> (client space). Its rows are set only when it is <see cref="EffectMoveStep"/> from where they
    /// were last set, and then only its place row is set (and <see cref="Version"/> moves, so the path tracer's copy follows). No
    /// allocation.</summary>
    public static void Move(FieldLight l, Ms2.Formats.Model.Vec3 position)
    {
        if (current == null || l == null) return;
        if (Math.Abs(position.X - l.Position.X) < EffectMoveStep && Math.Abs(position.Y - l.Position.Y) < EffectMoveStep
            && Math.Abs(position.Z - l.Position.Z) < EffectMoveStep) return;
        int i = l.Index - current.Lights.Count, n = Math.Min(current.Lights.Count, MaxLights);
        if (i < 0 || i >= current.Effects.Length || current.Effects[i] != l || n + i >= MaxLights) return;
        l.Position = position;
        // only its place row (row 0: x, y, z and the kind flags, which stay) changes; the count does not
        int o = (n + i) * 4;
        var pos = FieldBuilder.ToGodotPoint(position);
        data[o] = sent[o] = pos.X; data[o + 1] = sent[o + 1] = pos.Y; data[o + 2] = sent[o + 2] = pos.Z;
        sent[o + 3] = data[o + 3];
        RenderingServer.GlobalShaderParameterSet(rowNames[n + i], new Vector4(pos.X, pos.Y, pos.Z, data[o + 3]));
        Version++;
    }

    /// <summary>An effect light moves only when it is this far (client units) from where its rows were last set.</summary>
    const float EffectMoveStep = 2f;

    /// <summary>An effect light's dimmer changed (CLightEffect::vfunc_10, lighteffectparam.cpp:451-456: its own or 0). Its
    /// colour rows set once.</summary>
    public static void SetDimmer(FieldLight l, float dimmer)
    {
        if (current == null || l == null || l.Dimmer == dimmer) return;
        l.Dimmer = dimmer;
        Refresh();
    }

    /// <summary>ScaleLightIntensity @0x1414c0820 (ms2lightservice.cpp:395-403): every light's own dimmer times
    /// <paramref name="dimmerScale"/>. Rewrites the field lights' and the effect lights' colour rows.</summary>
    public static void Rescale(float dimmerScale)
    {
        scale = dimmerScale;
        if (current == null) return;
        int n = Math.Min(current.Lights.Count, MaxLights);
        for (int i = 0; i < n; i++) PutLight(i, current.Lights[i], scale * (current.Lights[i].Night ? nightLamps : fieldBoost), true);
        Refresh();
        PublishLampDim();
    }

    /// <summary>Sets <see cref="fieldBoost"/> and its inverse for the effect shaders (ms2_fx_lamp), which take the field's own
    /// lights (row 0's flag 8) without it, as the rest of their light (EffectInstance's LightDecl).</summary>
    static void SetFieldBoost(float boost)
    {
        if (fieldBoost != boost) RenderingServer.GlobalShaderParameterSet(FxLampName, boost > 0 ? 1f / boost : 1f);
        fieldBoost = boost;
    }
    static readonly StringName FxLampName = "ms2_fx_lamp";

    /// <summary>Sets the field's own lights' extra dimmer factor (<see cref="fieldBoost"/>) and the night lamp lights'
    /// (<see cref="nightLamps"/>); unchanged ones do nothing.</summary>
    public static void SetDayNight(float boost, float night)
    {
        if (fieldBoost == boost && nightLamps == night) return;
        SetFieldBoost(boost);
        nightLamps = night;
        Rescale(scale);
    }

    /// <summary>The raster's lamp lights (LampGrid, ms2_lamps.gdshaderinc) as last set: on while a field's grid has any.</summary>
    static bool lampsOn;
    static float lampDimShown;
    /// <summary>The lamps' strength as last set (ms2_lamp_dim, <see cref="PublishLampDim"/>): 0 by day or without lamps.</summary>
    public static float LampDim => lampDimShown;
    static readonly StringName lampTableName = "ms2_lamp_table", lampGridName = "ms2_lamp_grid", lampCellsName = "ms2_lamp_cells",
        lampRestName = "ms2_lamp_rest", lampRiseName = "ms2_lamp_rise", lampEndsName = "ms2_lamp_ends",
        lampDimName = "ms2_lamp_dim";

    /// <summary>The raster lamp grid of the field's lamps and glowing objects the field's own lights leave
    /// (<see cref="NightLamps.Free"/>): built before the field's draws, which then take none of the night lamp rows of the
    /// lamps it carries (<see cref="FieldLightSet.GridRows"/>). <paramref name="frozenAt"/>: a static entity's controllers' held time
    /// (FieldBuilder.FreezeAt). Without its left-out light's lattice, which waits for the dusk (<see cref="PollLattice"/>).</summary>
    public static LampGrid LampsFor(FieldLightSet set, System.Collections.Generic.IReadOnlyList<NightLamps.Lamp> lamps, float frozenAt) =>
        LampGrid.Build(NightLamps.Free(set, lamps ?? Array.Empty<NightLamps.Lamp>()), frozenAt, lattice: false);

    /// <summary>Sets the raster's lamp lights to <paramref name="grid"/> (null or none: off), once per field after
    /// <see cref="Add"/>: the lamp table (a column a lamp, four rows: place, colour, sight, floor), the grid as textures, the grid's place. The left-out
    /// light (<see cref="LampGrid.Packed"/>, 3D textures) stands in empty until the lamps are first lit: then a worker
    /// builds it and <see cref="PollLattice"/> uploads it, so a day visit builds none. Frees the textures the last grid
    /// set, each global pointing at a stand-in first. Their strength follows the night share (<see cref="SetDayNight"/>);
    /// per frame only a cycling lamp's texel, when it changed (<see cref="CycleLamps"/>).</summary>
    public static void SetLamps(LampGrid grid)
    {
        FreeLamps();
        lampsOn = grid != null && grid.Lights.Count > 0;
        lampsShown = lampsOn ? grid : null;
        if (lampsOn)
        {
            int n = grid.Lights.Count;
            var table = new float[n * 4 * 4];
            for (int i = 0; i < n; i++)
            {
                var l = grid.Lights[i];
                int a = i * 4, b = (n + i) * 4, v = (2 * n + i) * 4, f = (3 * n + i) * 4;
                table[a] = (float)l.At.X; table[a + 1] = (float)l.At.Y; table[a + 2] = (float)l.At.Z; table[a + 3] = l.Range;
                table[b] = l.R; table[b + 1] = l.G; table[b + 2] = l.B; table[b + 3] = l.Size;
                table[v] = l.V0; table[v + 1] = l.Vx; table[v + 2] = l.Vy; table[v + 3] = l.Vz;
                table[f] = l.F0; table[f + 1] = l.Fx; table[f + 2] = l.Fy; table[f + 3] = l.Fz;
            }
            var bytes = new byte[table.Length * 4];
            Buffer.BlockCopy(table, 0, bytes, 0, bytes.Length);
            lampTable = Image.CreateFromData(n, 4, false, Image.Format.Rgbaf, bytes);
            lampTableTexture = ImageTexture.CreateFromImage(lampTable);
            RenderingServer.GlobalShaderParameterSet(lampTableName, lampTableTexture);
            using (var cells = Image.CreateFromData(grid.Nx * LampGrid.Slots / 2, grid.Nz, false, Image.Format.Rgba8, grid.Texels()))
                lampGridTexture = ImageTexture.CreateFromImage(cells);
            RenderingServer.GlobalShaderParameterSet(lampGridName, lampGridTexture);
            RenderingServer.GlobalShaderParameterSet(lampCellsName, new Vector3(grid.X0, grid.Z0, 1f / grid.Cell));
            // nothing left out until the lattice is in (as where no cell is full: every lamp reaching a cell lit exactly there)
            LatticeStandIns();
            latticeFor = grid;
        }
        PublishLampDim();
    }

    // the lattice's globals at the 1x1x1 stand-ins (no left-out light)
    static void LatticeStandIns()
    {
        noRest ??= Empty3D(Image.Format.Rgbe9995);
        RenderingServer.GlobalShaderParameterSet(lampRestName, noRest);
        foreach (var name in lampFaceNames) RenderingServer.GlobalShaderParameterSet(name, noRest);
        noTilt ??= Empty3D(Image.Format.Rgba8);
        foreach (var name in lampTiltNames) RenderingServer.GlobalShaderParameterSet(name, noTilt);
        noEnds ??= Empty3D(Image.Format.Rg8);
        RenderingServer.GlobalShaderParameterSet(lampEndsName, noEnds);
    }

    // the last grid's textures: each global points at a stand-in first, so no material reads a freed one; a lattice still
    // baking for it is dropped when it ends (its grid no longer the one set)
    static void FreeLamps()
    {
        latticeFor = null;
        latticeBake = null;
        latticeUp = null;
        if (lampTableTexture == null && lampGridTexture == null && lattice[0] == null) return;
        LatticeStandIns();
        if (noTable == null)
        {
            using var one = Image.CreateEmpty(1, 1, false, Image.Format.Rgbaf);
            noTable = ImageTexture.CreateFromImage(one);
        }
        RenderingServer.GlobalShaderParameterSet(lampTableName, noTable);
        if (noGrid == null)
        {
            using var one = Image.CreateEmpty(1, 1, false, Image.Format.Rgba8);
            noGrid = ImageTexture.CreateFromImage(one);
        }
        RenderingServer.GlobalShaderParameterSet(lampGridName, noGrid);
        for (int a = 0; a < lattice.Length; a++)
        {
            lattice[a]?.Dispose();
            lattice[a] = null;
        }
        lampGridTexture?.Dispose();
        lampGridTexture = null;
        lampTableTexture?.Dispose();
        lampTableTexture = null;
        lampTable?.Dispose();
        lampTable = null;
    }

    // the lattice's bake from the first night share over 0 (PublishLampDim) for the grid set: on a worker (LampGrid.BuildLattice,
    // no engine call), its time and the bytes every thread allocated meanwhile with it
    static void BeginLattice()
    {
        var grid = latticeFor;
        latticeFor = null;
        latticeBake = System.Threading.Tasks.Task.Run(() =>
        {
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp(), b0 = GC.GetTotalAllocatedBytes(true);
            grid.BuildLattice();
            return (grid, System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds, GC.GetTotalAllocatedBytes(true) - b0);
        });
    }

    /// <summary>From the field's _Process: once the lattice of <paramref name="grid"/> (the one set) is baked, makes one of its
    /// 3D textures a frame (nine, the globals still at the stand-ins, so a frame never mixes them) and with the last sets every
    /// global at once, then drops the CPU's arrays (<see cref="LampGrid.DropLattice"/>). Nothing while no bake ended.</summary>
    public static void PollLattice(LampGrid grid)
    {
        if (latticeUp == null)
        {
            if (latticeBake == null || !latticeBake.IsCompleted) return;
            var done = latticeBake;
            latticeBake = null;
            if (done.IsFaulted)
            {
                GD.PushWarning("lamp lattice: " + done.Exception?.GetBaseException().Message);
                return;
            }
            var (built, ms, bytes) = done.Result;
            if (built != grid || built != lampsShown || built.Packed.Length == 0) return;   // a field since left, or nothing left out
            latticeUp = built; latticeStep = 0; bakeMs = ms; bakeBytes = bytes; uploadMs = 0; uploadWorst = 0;
            return;
        }
        if (latticeUp != grid || latticeUp != lampsShown) { latticeUp = null; return; }   // SetLamps since: FreeLamps took the made ones
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        int k = latticeStep++;
        lattice[k] = k == 0 ? Lattice(grid, grid.Packed, Image.Format.Rgbe9995)
            : k < 6 ? Lattice(grid, grid.Faces[k - 1], Image.Format.Rgbe9995)
            : k < 8 ? Lattice(grid, grid.Tilts[k - 6], Image.Format.Rgba8)
            : Lattice(grid, grid.Ends, Image.Format.Rg8);
        if (k == lattice.Length - 1)
        {
            RenderingServer.GlobalShaderParameterSet(lampRestName, lattice[0]);
            for (int a = 0; a < lampFaceNames.Length; a++) RenderingServer.GlobalShaderParameterSet(lampFaceNames[a], lattice[1 + a]);
            for (int a = 0; a < lampTiltNames.Length; a++) RenderingServer.GlobalShaderParameterSet(lampTiltNames[a], lattice[6 + a]);
            RenderingServer.GlobalShaderParameterSet(lampEndsName, lattice[8]);
            RenderingServer.GlobalShaderParameterSet(lampRiseName, new Vector2(grid.Y0, 1f / grid.Rise));
        }
        double stepMs = System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
        uploadMs += stepMs; uploadWorst = Math.Max(uploadWorst, stepMs);
        if (k < lattice.Length - 1) return;
        latticeUp = null;
        long points = grid.Packed.Length;
        grid.DropLattice();
        GD.Print($"MS2Godot lamp lattice: {grid.Wx}x{grid.Wz}x{grid.Ny} points, bake {bakeMs:0} ms {bakeBytes / 1048576.0:0.0} MB (all threads), "
            + $"upload {uploadMs:0} ms over {lattice.Length} frames (worst {uploadWorst:0.0}), textures {points * 34 / 1048576.0:0.0} MB");
    }

    // one of the lamp lattice's arrays (LampGrid.Packed, Faces, Tilts, Ends) as a 3D texture: a texel a point, a slice a
    // layer (the sampler filters between them); one buffer carries every slice's bytes (the image copies them)
    static ImageTexture3D Lattice<T>(LampGrid grid, T[] points, Image.Format format) where T : unmanaged
    {
        int layer = grid.Wx * grid.Wz;
        var texels = new byte[layer * System.Runtime.CompilerServices.Unsafe.SizeOf<T>()];
        using var raw = new Godot.Collections.Array(); var slices = new Godot.Collections.Array<Image>(raw);
        for (int k = 0; k < grid.Ny; k++)
        {
            System.Runtime.InteropServices.MemoryMarshal.AsBytes(points.AsSpan(k * layer, layer)).CopyTo(texels);
            slices.Add(Image.CreateFromData(grid.Wx, grid.Wz, false, format, texels));
        }
        var lattice = new ImageTexture3D();
        lattice.Create(format, grid.Wx, grid.Wz, grid.Ny, false, slices);
        foreach (var slice in slices) slice.Dispose();
        return lattice;
    }

    static ImageTexture3D Empty3D(Image.Format format)
    {
        using var empty = Image.CreateEmpty(1, 1, false, format);
        using var raw = new Godot.Collections.Array { empty }; var list = new Godot.Collections.Array<Image>(raw);
        var texture = new ImageTexture3D();
        texture.Create(format, 1, 1, 1, false, list);
        return texture;
    }

    static LampGrid lampsShown;
    static ImageTexture3D noRest, noTilt, noEnds;
    static ImageTexture noTable, noGrid;
    // LampGrid.Faces' arrays' globals, in its order
    static readonly StringName[] lampFaceNames = { "ms2_lamp_pos_x", "ms2_lamp_neg_x", "ms2_lamp_pos_z", "ms2_lamp_neg_z", "ms2_lamp_down" };
    // LampGrid.Tilts' arrays' globals, in its order
    static readonly StringName[] lampTiltNames = { "ms2_lamp_tilt_under", "ms2_lamp_tilt_over" };
    static Image lampTable;
    static ImageTexture lampTableTexture, lampGridTexture;
    // the set grid's lattice textures (rest, the five faces, the two tilts, the ends), null until PollLattice makes them
    static readonly ImageTexture3D[] lattice = new ImageTexture3D[9];
    // the set grid while its lattice waits for the dusk; the bake running for it
    static LampGrid latticeFor;
    static System.Threading.Tasks.Task<(LampGrid Grid, double Ms, long Bytes)> latticeBake;
    // the baked lattice being uploaded (a texture a frame), the next of its nine, and its numbers for the log line
    static LampGrid latticeUp;
    static int latticeStep;
    static double bakeMs, uploadMs, uploadWorst;
    static long bakeBytes;

    /// <summary>The raster lamp lights whose lit parts fade on their controllers (<see cref="LampGrid.Cycling"/>, a traffic
    /// signal's lenses) follow those parts at the shaders' scene <paramref name="time"/>, as the tracer's (<see cref="CycleLamp"/>):
    /// each gives what they show from the lens shown lit (<see cref="LampGrid.LensAt"/>), shut in by its own model as seen
    /// from that lens (row 2). The lamp table's texels are set again only when one changed, and not while the lamps are off.
    /// Each frame, for the field's grid while it is the one set (<see cref="SetLamps"/>).</summary>
    public static void CycleLamps(LampGrid grid, float time)
    {
        if (grid != lampsShown || grid.Cycling.Count == 0 || lampDimShown <= 0) return;
        bool changed = false;
        Span<float> v = stackalloc float[4];
        foreach (int i in grid.Cycling)
        {
            var (r, g, b) = grid.CycleAt(i, time);
            var l = grid.Lights[i];
            var now = l with { R = r, G = g, B = b };
            if (grid.LensAt(i, time, out var at, out float size, v))
                now = now with { At = at, Size = size, V0 = v[0], Vx = v[1], Vy = v[2], Vz = v[3] };
            if (now == l) continue;
            grid.Lights[i] = now;
            if (now.At != l.At) lampTable.SetPixel(i, 0, new Color((float)at.X, (float)at.Y, (float)at.Z, l.Range));
            lampTable.SetPixel(i, 1, new Color(r, g, b, now.Size));
            if ((now.V0, now.Vx, now.Vy, now.Vz) != (l.V0, l.Vx, l.Vy, l.Vz)) lampTable.SetPixel(i, 2, new Color(now.V0, now.Vx, now.Vy, now.Vz));
            changed = true;
        }
        if (changed) lampTableTexture.Update(lampTable);
    }

    /// <summary>The lamps' strength: the night share times the HDR light scale to the power 2.2 (the tracer's lamps,
    /// NightLamps.Power); 0 by day or without lamps, which skips them in the shader. Set only when it changed.</summary>
    static void PublishLampDim()
    {
        float d = lampsOn && nightLamps > 0 ? MathF.Pow(scale * nightLamps, 2.2f) : 0f;
        if (d > 0f && latticeFor != null) BeginLattice();
        if (d == lampDimShown) return;
        lampDimShown = d;
        RenderingServer.GlobalShaderParameterSet(lampDimName, d);
    }

    /// <summary>The own character's night light (our addition, DayNight.OwnLight; ms2_lights.gdshaderinc's ms2_own_light): its own
    /// pair of globals, not a slot of the field's lights, so the draws pay for it only within its reach. As last set.</summary>
    static readonly StringName ownName = "ms2_own_light", ownColourName = "ms2_own_light_color";
    static Vector4 ownShown;
    static float ownDimmerShown;

    /// <summary>The own light as last set: its position and reach (reach 0 = off) and its dimmer, for the path tracer's copy.</summary>
    public static Vector4 OwnLightShown => ownShown;
    public static float OwnDimmerShown => ownDimmerShown;

    /// <summary>The own light moves only when it is this far (field units) from where it was last set.</summary>
    const float OwnMoveStep = 2f;

    /// <summary>The own character's night light at <paramref name="at"/> (Godot space, the light's own place) with the dimmer
    /// <paramref name="dimmer"/>; 0 turns it off. Sets the place only when it moved <see cref="OwnMoveStep"/> and the colour only
    /// when the dimmer changed; nothing otherwise. No allocation.</summary>
    public static void SetOwnLight(float dimmer, Vector3 at)
    {
        if (dimmer != ownDimmerShown)
        {
            ownDimmerShown = dimmer;
            var c = DayNight.OwnLightColour * dimmer;
            RenderingServer.GlobalShaderParameterSet(ownColourName, new Vector3(c.X, c.Y, c.Z));
        }
        var v = dimmer > 0f ? new Vector4(at.X, at.Y, at.Z, DayNight.OwnLightReach) : Vector4.Zero;
        if (v.W == ownShown.W && (v.W == 0f || (Math.Abs(v.X - ownShown.X) < OwnMoveStep && Math.Abs(v.Y - ownShown.Y) < OwnMoveStep
            && Math.Abs(v.Z - ownShown.Z) < OwnMoveStep))) return;
        ownShown = v;
        RenderingServer.GlobalShaderParameterSet(ownName, v);
    }

    // Accessibility ReduceFlashing state for effect lights (CLightEffect from CombatLayer and RegionSkills): fixed arrays, zero allocation.
    static FieldLightSet trackedEffectSet;
    static readonly FieldLight[] trackedEffects = new FieldLight[MaxLights];
    static readonly float[] effectTargetDimmer = new float[MaxLights];
    static readonly float[] effectShownDimmer = new float[MaxLights];
    static bool anyEffectClamped;

    /// <summary>Smoothly ramps active CLightEffect point lights when <see cref="Settings.ReduceFlashing"/> is enabled
    /// (covering both CombatLayer and RegionSkills effect lights), and immediately restores full dimmers if ReduceFlashing
    /// is toggled off mid-ramp. Zero allocation and no-op when ReduceFlashing is off.</summary>
    public static void TickEffects(float dt)
    {
        if (current == null) return;
        if (!ReferenceEquals(trackedEffectSet, current))
        {
            Array.Clear(trackedEffects);
            trackedEffectSet = current;
            anyEffectClamped = false;
        }
        bool reduce = Settings.ReduceFlashing;
        if (!reduce && !anyEffectClamped) return;
        bool changed = false;
        for (int i = 0; i < current.Effects.Length; i++)
        {
            var l = current.Effects[i];
            if (l == null) continue;
            if (!ReferenceEquals(trackedEffects[i], l))
            {
                trackedEffects[i] = l;
                effectTargetDimmer[i] = l.Dimmer;
                effectShownDimmer[i] = reduce ? 0f : l.Dimmer;
                changed = true;
            }
            float next = reduce
                ? Ms2.Ui.Accessibility.FlashLimiter.EffectLightDimmer(effectShownDimmer[i], effectTargetDimmer[i], dt, true)
                : effectTargetDimmer[i];
            if (MathF.Abs(next - effectShownDimmer[i]) > 1e-4f)
            {
                effectShownDimmer[i] = next;
                changed = true;
            }
        }
        if (!reduce && anyEffectClamped) changed = true;
        if (changed) Refresh();
    }

    /// <summary>Dimmer currently published for an active effect light (checks).</summary>
    internal static float ShownEffectDimmer(FieldLight l)
    {
        if (current == null || l == null) return 0f;
        for (int i = 0; i < current.Effects.Length; i++)
            if (ReferenceEquals(current.Effects[i], l)) return effectShownDimmer[i];
        return 0f;
    }

    /// <summary>Rewrites the effect lights' rows and the count: the field's lights keep theirs.</summary>
    static void Refresh()
    {
        if (!ReferenceEquals(trackedEffectSet, current))
        {
            Array.Clear(trackedEffects);
            trackedEffectSet = current;
            anyEffectClamped = false;
        }
        int n = Math.Min(current.Lights.Count, MaxLights), top = n;
        bool reduce = Settings.ReduceFlashing;
        anyEffectClamped = false;
        for (int i = 0; i < current.Effects.Length; i++)
        {
            var l = current.Effects[i];
            if (l == null)
            {
                trackedEffects[i] = null;
                effectTargetDimmer[i] = effectShownDimmer[i] = 0f;
                ClearLight(n + i);
                continue;
            }
            if (!ReferenceEquals(trackedEffects[i], l))
            {
                trackedEffects[i] = l;
                effectTargetDimmer[i] = l.Dimmer;
                effectShownDimmer[i] = reduce ? 0f : l.Dimmer;
            }
            else if (l.Dimmer != effectTargetDimmer[i])
            {
                effectTargetDimmer[i] = l.Dimmer;
                if (!reduce) effectShownDimmer[i] = l.Dimmer;
            }
            if (reduce)
            {
                anyEffectClamped = true;
                float saved = l.Dimmer;
                l.Dimmer = effectShownDimmer[i];
                PutLight(n + i, l, scale);
                l.Dimmer = saved;
            }
            else
            {
                effectShownDimmer[i] = l.Dimmer;
                PutLight(n + i, l, scale);
            }
            top = n + i + 1;
        }
        Publish(top);
    }

    static void PutLight(int i, FieldLight l, float scale, bool boosted = false)
    {
        var pos = FieldBuilder.ToGodotPoint(l.Position);
        var dir = FieldBuilder.ToGodotPoint(l.Direction).Normalized();
        float dim = l.Dimmer * scale;
        bool ambient = l.Ambient[0] * dim != 0 || l.Ambient[1] * dim != 0 || l.Ambient[2] * dim != 0;
        const int w = MaxLights;
        Put(data, w, i, 0, pos.X, pos.Y, pos.Z, (l.Spot ? 1 : 0) + (ambient ? 2 : 0) + (l.Night ? 4 : boosted ? 8 : 0));
        FieldLightSet.PutColourRows(data, w, i, l, scale);
        Put(data, w, i, 4, dir.X, dir.Y, dir.Z, l.OuterCos);
        Put(data, w, i, 5, l.InnerCos, l.Exponent, 0, 0);
    }

    /// <summary>A free slot below the highest used one: no colour, so it adds nothing.</summary>
    static void ClearLight(int i)
    {
        for (int row = 0; row < Rows; row++) Put(data, MaxLights, i, row, 0, 0, 0, 0);
        Put(data, MaxLights, i, 1, 0, 0, 0, 1);
    }

    static StringName[] RowNames()
    {
        var names = new StringName[MaxLights * Rows];
        for (int i = 0; i < MaxLights; i++)
            for (int r = 0; r < Rows; r++) names[r * MaxLights + i] = new StringName($"ms2_l{i}_{r}");
        return names;
    }

    /// <summary>Sets the rows that changed since the last call, and the count.</summary>
    static void Publish(int count)
    {
        for (int k = 0; k < rowNames.Length; k++)
        {
            int o = k * 4;
            if (data[o] == sent[o] && data[o + 1] == sent[o + 1] && data[o + 2] == sent[o + 2] && data[o + 3] == sent[o + 3]) continue;
            Array.Copy(data, o, sent, o, 4);
            RenderingServer.GlobalShaderParameterSet(rowNames[k], new Vector4(data[o], data[o + 1], data[o + 2], data[o + 3]));
        }
        RenderingServer.GlobalShaderParameterSet(countName, (float)count);
        published = count;
        Version++;
    }

    static int published;

    /// <summary>Counts the publishes: the path tracer's light copies (<see cref="Mirror"/>) follow when it moves.</summary>
    public static int Version { get; private set; }

    /// <summary>The path tracer's Godot lights for the published slots (<see cref="Mirror"/>): one node per lit slot and
    /// the rows it was last set from.</summary>
    public sealed class Copies
    {
        internal readonly Light3D[] Nodes = new Light3D[MaxLights];
        internal readonly float[] From = new float[MaxLights * Rows * 4];

        /// <summary>Slot <paramref name="i"/>'s rows are the ones its node was set from.</summary>
        internal bool Same(int i)
        {
            for (int row = 0; row < Rows; row++)
            {
                int o = (row * MaxLights + i) * 4;
                if (data[o] != From[o] || data[o + 1] != From[o + 1] || data[o + 2] != From[o + 2] || data[o + 3] != From[o + 3]) return false;
            }
            return true;
        }

        internal void Keep(int i)
        {
            for (int row = 0; row < Rows; row++) Array.Copy(data, (row * MaxLights + i) * 4, From, (row * MaxLights + i) * 4, 4);
        }
    }

    /// <summary>The published light rows as Godot omni and spot lights under <paramref name="parent"/>, for the path tracer
    /// (the raster shaders evaluate the rows themselves and ignore every Godot light but the sun's shadow). The client's
    /// attenuation 1 / max(1, C + L d + Q d^2) acts on gamma values; in linear light it is that to the power 2.2, fitted here
    /// by Godot's d^-decay through the distances where the client's falls to 0.5 and 0.05. The flat core inside the knee
    /// (max(1, ...)) has no Godot form. The slots are stable (the field's lights first, then the effect lights' slots), so
    /// a slot's node is kept and set again when its rows change (an effect light's dimmer, a rescale), made when the slot
    /// lights up and freed when it goes dark. With <paramref name="ownLamps"/> the night lamp rows (FieldLight.Night) stay
    /// dark: the caller lights up to <see cref="TracedLampCap"/> lamps and glowing objects itself, picked spread out
    /// (<see cref="MirrorLamps"/>, Ms2.Formats.World.NightLamps.Traced). Returns how many nodes it made.</summary>
    public static int Mirror(Node parent, Copies copies, bool ownLamps = false)
    {
        const int w = MaxLights;
        int made = 0;
        int nightTop = ownLamps && current != null ? Math.Min(current.Lights.Count, w) : 0;
        for (int i = 0; i < w; i++)
        {
            float R(int row, int c) => data[(row * w + i) * 4 + c];
            float r = R(1, 0), g = R(1, 1), b = R(1, 2);
            float maxc = Math.Max(r, Math.Max(g, b));
            ref var node = ref copies.Nodes[i];
            // the night lamp rows stay dark when the caller lights the lamps itself (MirrorLamps: its own spread-out pick)
            if (i >= published || maxc <= 1e-4f || i < nightTop && current.Lights[i].Night)
            {
                if (node != null) { node.QueueFree(); node = null; }
                continue;
            }
            // a night lamp light (the day and night cycle's, FieldLight.Night) sits at the lamp's head, inside the lamp's
            // own parts: traced shadows would shut it in, and its raster form casts none either
            bool shadow = !(current != null && i < current.Lights.Count && current.Lights[i].Night);
            if (node != null && copies.Same(i))
            {
                if (node.ShadowEnabled != shadow) node.ShadowEnabled = shadow;
                continue;
            }
            copies.Keep(i);
            bool spot = ((int)R(0, 3) & 1) != 0;
            if (Place(parent, ref node, new Vector3(R(0, 0), R(0, 1), R(0, 2)), r, g, b, R(1, 3), R(2, 3), R(3, 3), spot,
                    new Vector3(R(4, 0), R(4, 1), R(4, 2)), R(4, 3), shadow)) made++;
        }
        return made;
    }

    /// <summary>The path tracer's lights of the lamps and glowing objects (NightLamps.Traced): one node per lamp, as
    /// <see cref="Mirror"/> turns a row, the lamp's light (NightLamps.Light) at the HDR light scale, a lamp's also times the
    /// night share (a glowing object's glow is lit by day as by night). <paramref name="dims"/> holds the dimmer each node was
    /// last set from: only a change sets one again (the night share's steps). A glowing object whose lit parts fade
    /// (NightLamps.GlowCycle) is set to what they show at the shaders' <paramref name="time"/> (a static entity's at
    /// <paramref name="frozenAt"/>, <see cref="CycleLamp"/>; <paramref name="shown"/> holds what each was set to). Returns how
    /// many nodes it made.</summary>
    public static int MirrorLamps(Node parent, IReadOnlyList<NightLamps.Lamp> lamps, Light3D[] nodes, float[] dims,
        Vector4[] shown, Vector4[] shownAt, float time, float frozenAt)
    {
        int made = 0;
        for (int i = 0; i < lamps.Count; i++)
        {
            var lamp = lamps[i];
            float dim = scale * (lamp.DayLit ? 1 : nightLamps);
            ref var node = ref nodes[i];
            if (node != null && dims[i] == dim) continue;
            dims[i] = dim;
            // a lamp whose lit parts and their emission are known: a physical light, the sphere of those parts giving off
            // what they show times the one scale (NightLamps.Emitter)
            if (NightLamps.Emitter(lamp, WorldUnit, dim) is { } t)
            {
                if (PlaceTraced(parent, ref node, NightLamps.Omni(lamp, t))) made++;
                if (lamp.Cycle != null)
                {
                    // its reach stays the one with every part lit
                    shown[i] = new Vector4(-1f, 0f, 0f, 0f);
                    shownAt[i] = new Vector4(0f, 0f, 0f, -1f);
                    CycleLamp(lamp, node, dim, time, frozenAt, ref shown[i], ref shownAt[i]);
                }
                continue;
            }
            var l = NightLamps.Light(lamp, i);
            float r = l.Diffuse[0] * dim, g = l.Diffuse[1] * dim, b = l.Diffuse[2] * dim;
            if (Math.Max(r, Math.Max(g, b)) <= 1e-4f)
            {
                if (node != null) { node.QueueFree(); node = null; }
                continue;
            }
            // the light is the lamp's own lit parts' size (at least the core where its curve would pass the client's
            // brightest), and casts traced shadows only: its light then stops at those parts' surface rather than inside
            // them, and what stands between the lamp and the ground shades it (the raster's form casts none, as the client's)
            if (Place(parent, ref node, FieldBuilder.ToGodotPoint(l.Position), r, g, b, l.Constant, l.Linear, l.Quadratic, false,
                    Vector3.Zero, -1f, true, lamp.Size)) made++;
        }
        return made;
    }

    /// <summary>A glowing object's traced light (<see cref="MirrorLamps"/>' node) whose lit parts fade on their alpha controllers
    /// (NightLamps.GlowCycle, a traffic signal's lenses): its colour and energy are what those parts emit at the shaders' scene
    /// <paramref name="time"/> (a static entity's: <paramref name="frozenAt"/>, its controllers' held time), so the light is
    /// the lens the field shows lit and goes out while every part is dark. It stands just outside that lens, off its housing,
    /// and is that lens's size (NightLamps.GlowCycle.LightAt), so the housing never shuts it in. Sets the node only when that
    /// changed from <paramref name="shown"/> (energy, colour) and <paramref name="shownAt"/> (place, y-up, and size); the path
    /// tracer's driver runs it each frame.</summary>
    public static void CycleLamp(in NightLamps.Lamp lamp, Light3D node, float dim, float time, float frozenAt, ref Vector4 shown,
        ref Vector4 shownAt)
    {
        if (node == null || lamp.Cycle is not { } cycle) return;
        float t = cycle.Frozen ? frozenAt : time;
        Span<float> e = stackalloc float[3], c = stackalloc float[3];
        cycle.EmitAt(t, e);
        double energy = NightLamps.Power(e, lamp.Size > 0 ? lamp.LitSurface : 0, WorldUnit, dim, NightLamps.TracedScale, c);
        var now = new Vector4((float)energy, c[0], c[1], c[2]);
        if (now != shown)
        {
            shown = now;
            node.Visible = energy > 0;
            if (energy > 0)
            {
                node.LightColor = new Color(c[0], c[1], c[2]).LinearToSrgb();
                node.LightEnergy = (float)energy;
            }
        }
        if (energy <= 0 || !cycle.LightAt(t, out var lens, out float size)) return;
        var at = LampGrid.YUp(lens);
        var place = new Vector4((float)at.X, (float)at.Y, (float)at.Z, size);
        if (place == shownAt) return;
        shownAt = place;
        node.GlobalPosition = new Vector3(place.X, place.Y, place.Z);
        node.LightSize = size;
    }

    // a lamp's physical light (NightLamps.Emitter) as an omni light (NightLamps.Omni: inverse square outside the sphere of the
    // lamp's lit parts, the tracer's falloff flat inside the light's size), its art's colour (linear, given as the sRGB colour
    // the engine decodes), traced shadows only; true when made
    static bool PlaceTraced(Node parent, ref Light3D node, NightLamps.TracedOmni t)
    {
        bool made = false;
        if (node is SpotLight3D) { node.QueueFree(); node = null; }
        if (node == null)
        {
            node = new OmniLight3D();
            node.Set(ShadowRenderers, ShadowPathTracer);
            parent.AddChild(node);
            made = true;
        }
        var o = (OmniLight3D)node;
        o.LightSize = t.Size;
        o.OmniRange = t.Range;
        o.OmniAttenuation = t.Attenuation;
        o.GlobalPosition = new Vector3((float)t.At.X, (float)t.At.Y, (float)t.At.Z);
        o.ShadowEnabled = true;
        o.LightColor = new Color(t.Colour[0], t.Colour[1], t.Colour[2]).LinearToSrgb();
        o.LightEnergy = t.Energy;
        return made;
    }

    /// <summary>Metres per field unit as the path tracer takes them (rendering/pathtracing/world_unit_scale, project.godot):
    /// its lights' energy is their brightness at one metre. An engine without that setting (no pt_world_unit_scale feature
    /// tag) takes the field unit as the metre, so 1 here keeps its lights as bright as they were.</summary>
    internal static double WorldUnit => worldUnit ??= OS.HasFeature(WorldUnitFeature) && ProjectSettings.HasSetting(WorldUnitSetting)
        ? Math.Max(ProjectSettings.GetSetting(WorldUnitSetting).AsDouble(), 1e-6) : 1;
    static double? worldUnit;
    const string WorldUnitSetting = "rendering/pathtracing/world_unit_scale";
    const string WorldUnitFeature = "pt_world_unit_scale";
    /// <summary>Light3D.shadow_renderers (the engine's path tracer patches): which renderers draw a light's shadow, a flag
    /// set (rasterizer 1, path tracer 2).</summary>
    static readonly StringName ShadowRenderers = "shadow_renderers";
    const int ShadowPathTracer = 2;

    // one light (gamma colour r g b, the client's attenuation C L Q) as a Godot omni or spot light; made when node is null or
    // of the other kind; true when made. size < 0: a field or effect light (shadows for both renderers, the fixed size);
    // else a lamp's light: traced shadows only, the size the larger of size and the core inside which the fitted curve
    // would be brighter than the client's brightest (the tracer's falloff is flat inside the light's size)
    static bool Place(Node parent, ref Light3D node, Vector3 pos, float r, float g, float b, float C, float L, float Q, bool spot,
        Vector3 dir, float outerCos, bool shadow, float size = -1)
    {
        float maxc = Math.Max(r, Math.Max(g, b));
        double D(double x)   // the distance where 1 / max(1, C + L d + Q d^2) = x
        {
            double t = 1 / x - C;
            if (t <= 0) return 0;
            if (Q > 1e-12) return (-L + Math.Sqrt(L * (double)L + 4 * Q * t)) / (2 * Q);
            if (L > 1e-12) return t / L;
            return double.PositiveInfinity;
        }
        double lin = Math.Pow(maxc, 2.2), m = WorldUnit;
        double d1 = D(0.5), d2 = D(0.05), decay, energy;
        if (double.IsInfinity(d2) || d2 <= 0) { decay = 0; energy = lin * Math.Pow(1 / Math.Max(1, C), 2.2); d2 = 5000; }
        else
        {
            if (d1 < 1) d1 = Math.Max(1, d2 * 0.1);
            decay = Math.Log(Math.Pow(0.5, 2.2) / Math.Pow(0.05, 2.2)) / Math.Log(d2 / d1);
            // the energy is the brightness at one metre (the tracer's d^-decay takes metres): the client's 0.5 at d1 metres
            energy = lin * Math.Pow(0.5, 2.2) * Math.Pow(d1 * m, decay);
        }
        // the core: where lin * 0.5^2.2 * (d1 / d)^decay reaches the client's brightest, lin * (1 / max(1, C))^2.2
        double core = decay > 0 ? d1 * Math.Pow(0.5 * Math.Max(1, C), 2.2 / decay) : 0;
        // the range (field units) ends where the light falls to 1/512 of white
        double range = Math.Clamp(decay > 0 ? Math.Pow(energy * 512, 1 / decay) / m : d2 * 4, 50, 20000);
        bool made = false;
        if (node != null && (node is SpotLight3D) != spot) { node.QueueFree(); node = null; }
        if (node == null)
        {
            node = spot ? new SpotLight3D { SpotAngleAttenuation = 1f } : new OmniLight3D();
            node.LightSize = 10f;
            // the path tracer's lights only: the raster renders no shadow map for a lamp's light
            if (size >= 0) node.Set(ShadowRenderers, ShadowPathTracer);
            parent.AddChild(node);
            made = true;
        }
        if (size >= 0) node.LightSize = (float)Math.Clamp(Math.Max(core, size), 10, range * 0.5);
        if (node is SpotLight3D s)
        {
            float outer = Mathf.RadToDeg(Mathf.Acos(Math.Clamp(outerCos, -1f, 1f)));
            s.SpotRange = (float)range;
            s.SpotAttenuation = (float)decay;
            s.SpotAngle = Math.Clamp(outer, 1f, 89f);
            s.LookAtFromPosition(pos, pos + dir, Mathf.Abs(dir.Normalized().Y) > 0.99f ? Vector3.Forward : Vector3.Up);
        }
        else
        {
            var o = (OmniLight3D)node;
            o.OmniRange = (float)range;
            o.OmniAttenuation = (float)decay;
            o.GlobalPosition = pos;
        }
        node.ShadowEnabled = shadow;
        node.LightColor = new Color(r / maxc, g / maxc, b / maxc);
        node.LightEnergy = (float)energy;
        return made;
    }

    static void Put(float[] data, int w, int light, int row, float x, float y, float z, float a)
    {
        int o = (row * w + light) * 4;
        data[o] = x; data[o + 1] = y; data[o + 2] = z; data[o + 3] = a;
    }
}

using System;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using Ms2.Formats.World;

namespace Ms2Godot;

/// <summary>
/// The raster's night sky visibility (<see cref="SkyVisibility"/>) for a field with the day and night cycle: baked on the
/// thread pool from the field's static casters (FieldBuilder.SkyCasters) once the night share first rises over 0 (the dusk
/// begins, or the field is entered at night: <see cref="SetNight"/>), never on a day visit, then a 3D texture
/// (ms2_sky_vis) field_lit.gdshader reads at the night share (<see cref="SetNight"/>) to take the night ambient a surface's
/// sky does not give. Not the client's (it has no night). Until the bake is in, and by day, the share is 0: the shader takes
/// nothing and the field looks as without it.
/// </summary>
public sealed class SkySight
{
    static readonly StringName VisName = "ms2_sky_vis", OriginName = "ms2_sky_origin", ScaleName = "ms2_sky_scale", NightName = "ms2_sky_night";
    static float nightShown;

    readonly CancellationTokenSource cancel = new();
    RtCasterSet casters;        // held until the dusk starts the bake (dropped then)
    Func<string, Image> decode;
    Task<(SkyVisibility Sky, byte[][] Slices)> bake;   // dropped once settled: the texture holds the probes from then on
    ImageTexture3D texture;
    float night;

    /// <summary>The bake's time (ms), the bytes it held while it ran (triangles, hierarchy, alpha maps, probes) and the
    /// texture's, the cutout triangles and the probe grid, for the load log; set when it is in.</summary>
    public double BakeMs { get; private set; }
    public long BakeBytes { get; private set; }
    public long TextureBytes { get; private set; }
    public int Cutouts { get; private set; }

    SkySight(RtCasterSet casters, Func<string, Image> decode)
    {
        this.casters = casters;
        this.decode = decode;
    }

    /// <summary>Whether the night share <paramref name="night"/> starts the bake: any night at all, so it is in before the
    /// night is deep (the bake takes seconds on the workers), and never by day.</summary>
    internal static bool Bakes(float night) => night > 0f;

    // the bake over the held casters, on the low priority threads (LowPriorityThreads): on a loaded machine the pool's
    // normal priority ones took the main thread's core for ~8 ms a frame while it ran
    void Begin()
    {
        var casters = this.casters;
        var decode = this.decode;
        this.casters = null;
        this.decode = null;
        var token = cancel.Token;
        bake = Task.Factory.StartNew(() =>
        {
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            var (tris, cuts, albedo) = Triangles(casters, decode, token);
            var sky = SkyVisibility.Bake(tris, cuts, token, albedo: albedo, scheduler: LowPriorityThreads.Shared);
            byte[][] halfSlices = sky == null ? null : HalfSlices(sky);
            BakeMs = System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
            Cutouts = cuts.Cutouts;
            // the soup, the hierarchy's copy of it with its boxes (two nodes a triangle at most), the maps, the probes
            long n = tris.Length / 9;
            BakeBytes = tris.Length * 4L * 2 + n * 2 * 32 + n * 4 + cuts.Bytes + n * 28 + n * 4 + (sky?.Probes.Length ?? 0) * 8L;
            return (sky, halfSlices);
        }, token, TaskCreationOptions.DenyChildAttach, LowPriorityThreads.Shared);
    }

    // the probes as the texture's half float slices (a slice a height), on the worker so the frame that makes the texture
    // only copies them
    static byte[][] HalfSlices(SkyVisibility sky)
    {
        int texels = sky.Nx * sky.Nz * 4;
        var slices = new byte[sky.Ny][];
        for (int j = 0; j < sky.Ny; j++)
        {
            var bytes = slices[j] = new byte[texels * 2];
            int baseIx = j * texels;
            for (int q = 0; q < texels; q++)
                BitConverter.TryWriteBytes(bytes.AsSpan(q * 2, 2), BitConverter.HalfToInt16Bits((Half)sky.Probes[baseIx + q]));
        }
        return slices;
    }

    /// <summary>Holds <paramref name="casters"/> for the bake the dusk starts (<see cref="SetNight"/>), with
    /// <paramref name="decode"/> giving a texture name's pixels on a worker (null when it has none; the bake disposes them);
    /// null without any caster (the night option off: the field gathers none).</summary>
    public static SkySight Start(RtCasterSet casters, Func<string, Image> decode) =>
        casters == null || casters.Instances.Count == 0 ? null : new SkySight(casters, decode);

    // every copy's triangles, the field's y-up (the World node's z-up turn after the copy's placement), with the alpha
    // tests of the cutout meshes the ray traced structure tests (RtStructure: RtCasterSet.Cutout with the base map's alpha)
    // and each triangle's albedo, its base map's mean linear one (the path tracer's rays take the map's linear albedo;
    // 0, a face that gives nothing back, without a map)
    static (float[] Tris, CutoutMaps Cuts, float[] Albedo) Triangles(RtCasterSet set, Func<string, Image> decode, CancellationToken token)
    {
        long count = 0;
        foreach (var inst in set.Instances) count += set.Meshes[inst.Mesh].Indices.Length / 3;
        var t = new float[count * 9];
        var cuts = new CutoutMaps((int)count);
        var albedo = new float[count];
        var meshMap = new int[set.Meshes.Count];
        var meshAlbedo = new float[set.Meshes.Count];
        var byName = new System.Collections.Generic.Dictionary<string, (byte[] A, int W, int H, float Albedo)>();
        for (int mi = 0; mi < meshMap.Length; mi++)
        {
            meshMap[mi] = -1;
            var m = set.Meshes[mi];
            if (m.Textures == null || !m.Textures.TryGetValue("base", out string name) || string.IsNullOrEmpty(name)) continue;
            token.ThrowIfCancellationRequested();
            bool cut = RtCasterSet.Cutout(m) && !RtCasterSet.OpacityNotBaseAlpha(m) && m.Uvs.Length >= m.Positions.Length / 3 * 2;
            if (!byName.TryGetValue(name, out var map) || (cut && map.W == -1))
                byName[name] = map = Pixels(decode?.Invoke(name), cut);
            meshAlbedo[mi] = map.Albedo;
            if (!cut || map.A == null) continue;
            var (above, below, equal) = m.AlphaTestClip;
            meshMap[mi] = cuts.AddMap(map.A, map.W, map.H, m.MaterialAlpha, m.AlphaTestRef, above, below, equal);
        }
        long o = 0;
        int tri = 0;
        foreach (var inst in set.Instances)
        {
            var m = set.Meshes[inst.Mesh];
            var xf = RtAffine.ZupToYup * inst.Transform;
            float[] p = m.Positions, uv = m.Uvs;
            int[] ix = m.Indices;
            int map = meshMap[inst.Mesh];
            float al = meshAlbedo[inst.Mesh];
            for (int i = 0; i + 2 < ix.Length; i += 3, tri++)
            {
                albedo[tri] = al;
                for (int c = 0; c < 3; c++)
                {
                    int k = ix[i + c] * 3;
                    var (x, y, z) = xf.Apply(p[k], p[k + 1], p[k + 2]);
                    t[o++] = x; t[o++] = y; t[o++] = z;
                }
                if (map >= 0)
                    cuts.Set(tri, map, uv[ix[i] * 2], uv[ix[i] * 2 + 1], uv[ix[i + 1] * 2], uv[ix[i + 1] * 2 + 1], uv[ix[i + 2] * 2], uv[ix[i + 2] * 2 + 1]);
            }
        }
        return (t, cuts, albedo);
    }

    /// <summary>The smallest mip level a map's albedo is read from: 8 texels a side (two compressed blocks), the level
    /// <see cref="SkyVisibility"/>'s bounce needs only the mean of.</summary>
    const int AlbedoMip = 8;

    // a decoded base map's mean linear albedo (Rec. 709 luminance of its texels, sRGB decoded) from its smallest level of at
    // least AlbedoMip texels a side, and with alpha its top level's alpha (rows top down); under the engine calls' gate,
    // disposes the image there. W is 0 and A null when the pixels are not there (W -1 when only the albedo was asked for).
    static (byte[] A, int W, int H, float Albedo) Pixels(Image img, bool alpha)
    {
        if (img == null) return (null, 0, 0, 0f);
        lock (EngineCalls.Gate)
        {
            if (EngineCalls.Closed) return (null, 0, 0, 0f);   // the quit is past the engine calls: the image is left to it
            try
            {
                float mean = MeanAlbedo(img);
                if (!alpha) return (null, -1, 0, mean);
                if (img.IsCompressed() && img.Decompress() != Error.Ok) return (null, 0, 0, mean);
                img.ClearMipmaps();
                if (img.GetFormat() != Image.Format.Rgba8) img.Convert(Image.Format.Rgba8);
                int w = img.GetWidth(), h = img.GetHeight();
                byte[] rgba = img.GetData();
                if (w <= 0 || h <= 0 || rgba.Length < w * h * 4) return (null, 0, 0, mean);
                var a = new byte[w * h];
                for (int i = 0; i < a.Length; i++) a[i] = rgba[i * 4 + 3];
                return (a, w, h, mean);
            }
            finally { img.Dispose(); }
        }
    }

    // under the gate: the image's small level copied out (compressed bytes stay compressed), decoded and averaged
    static float MeanAlbedo(Image img)
    {
        int w = img.GetWidth(), h = img.GetHeight(), levels = img.GetMipmapCount();
        int level = 0;
        while (level < levels && (w >> (level + 1)) >= AlbedoMip && (h >> (level + 1)) >= AlbedoMip) level++;
        int lw = Math.Max(1, w >> level), lh = Math.Max(1, h >> level);
        byte[] data = img.GetData();
        int from = level == 0 ? 0 : (int)img.GetMipmapOffset(level);
        int to = level < levels ? (int)img.GetMipmapOffset(level + 1) : data.Length;
        if (from < 0 || to > data.Length || to <= from) return 0f;
        using var small = Image.CreateFromData(lw, lh, false, img.GetFormat(), data.AsSpan(from, to - from).ToArray());
        if (small == null || small.IsEmpty()) return 0f;
        if (small.IsCompressed() && small.Decompress() != Error.Ok) return 0f;
        if (small.GetFormat() != Image.Format.Rgba8) small.Convert(Image.Format.Rgba8);
        byte[] rgba = small.GetData();
        int n = rgba.Length / 4;
        if (n == 0) return 0f;
        double sum = 0;
        for (int i = 0; i < n; i++)
            sum += 0.2126 * Linear(rgba[i * 4]) + 0.7152 * Linear(rgba[i * 4 + 1]) + 0.0722 * Linear(rgba[i * 4 + 2]);
        return (float)(sum / n);
    }

    static double Linear(byte c)
    {
        double s = c / 255.0;
        return s <= 0.04045 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
    }

    /// <summary>From the field's _Process: once the bake is in, makes the texture and sets the shader's globals; true once
    /// settled (in, or failed: logged once and off), so the field stops asking.</summary>
    public bool Poll()
    {
        if (casters != null) return false;   // not started: waits for the dusk
        if (bake == null) return true;
        if (!bake.IsCompleted) return false;
        var done = bake;
        bake = null;
        if (done.IsCanceled || done.IsFaulted || done.Result.Sky == null)
        {
            if (done.IsFaulted) GD.PushWarning("sky sight: " + done.Exception?.GetBaseException().Message);
            return true;
        }
        var (sky, halfSlices) = done.Result;
        var slices = new Godot.Collections.Array<Image>();
        foreach (var bytes in halfSlices)
            slices.Add(Image.CreateFromData(sky.Nx, sky.Nz, false, Image.Format.Rgbah, bytes));
        texture = new ImageTexture3D();
        texture.Create(Image.Format.Rgbah, sky.Nx, sky.Nz, sky.Ny, false, slices);
        // the texture holds its copy: the slices' images go now, not at a later collection
        foreach (var slice in slices) slice.Dispose();
        RenderingServer.GlobalShaderParameterSet(VisName, texture);
        RenderingServer.GlobalShaderParameterSet(OriginName, new Vector4(sky.X0, sky.Y0, sky.Z0, sky.Step));
        RenderingServer.GlobalShaderParameterSet(ScaleName, new Vector3(1f / (sky.Nx * sky.Step), 1f / (sky.Ny * sky.Step), 1f / (sky.Nz * sky.Step)));
        TextureBytes = (long)sky.Nx * sky.Ny * sky.Nz * 8;
        GD.Print($"MS2Godot sky sight: {sky.Nx}x{sky.Ny}x{sky.Nz} probes of {sky.Step:0}, {Cutouts} cutout triangles, {BakeMs:0} ms, bake {BakeBytes / 1048576.0:0.0} MB, texture {TextureBytes / 1048576.0:0.0} MB");
        Publish(night);
        return true;
    }

    /// <summary>The night share the shader takes the sky visibility at (DayNight.State.Night; 0 by day and under the path
    /// tracer): set as soon as the texture is in. The first share over 0 starts the bake (<see cref="Bakes"/>).</summary>
    public void SetNight(float share)
    {
        night = share;
        if (casters != null && Bakes(share)) Begin();
        if (texture != null) Publish(share);
    }

    static void Publish(float share)
    {
        if (share == nightShown) return;
        nightShown = share;
        RenderingServer.GlobalShaderParameterSet(NightName, share);
    }

    /// <summary>As the field leaves: stops a running bake (or drops the casters of one not started), turns the shader's
    /// term off and frees the texture, the global pointing at a 1x1x1 one first so no material reads a freed one; the
    /// cancel source goes once no bake can read its token.</summary>
    public void Release()
    {
        casters = null;
        decode = null;
        cancel.Cancel();
        if (texture != null)
        {
            Publish(0f);
            RenderingServer.GlobalShaderParameterSet(VisName, Empty3D);
            texture.Dispose();
        }
        texture = null;
        if (bake == null || bake.IsCompleted) cancel.Dispose();
        else bake.ContinueWith(_ => cancel.Dispose());
    }

    static ImageTexture3D empty3D;
    // the global's stand-in once a field's texture is freed (the field_lit shaders read it only at a night share over 0)
    static ImageTexture3D Empty3D
    {
        get
        {
            if (empty3D != null) return empty3D;
            using var empty = Image.CreateEmpty(1, 1, false, Image.Format.Rgbah);
            empty3D = new ImageTexture3D();
            empty3D.Create(Image.Format.Rgbah, 1, 1, 1, false, new Godot.Collections.Array<Image> { empty });
            return empty3D;
        }
    }
}

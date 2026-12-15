namespace Ms2.Avm2.Flash;

/// <summary>Render::GradientType: a linear ramp, a radial one, or a radial one with its focus moved off centre.</summary>
public enum GradientType : byte { Linear, Radial, FocalPoint }

/// <summary>
/// A gradient of a drawing's fill (Render::GradientData, sfr_render_02b.cpp:15-140): its records (ratio 0-255 and an
/// ARGB colour), the interpolation space and the focal ratio. <see cref="Decode"/> makes the texture the client's
/// renderer samples (GradientImage::Decode @0x1425e68e0): a 256 x 1 ramp for a linear gradient, a square for a radial
/// one, sampled clamped and filtered (FillData::FillData(GradientData*) @0x14266bba0, Wrap_Clamp | Sample_Linear).
/// </summary>
public sealed class GradientData : IEquatable<GradientData>
{
    /// <summary>GradientData::DefaultImageSize (render_gradients.h:44) and GradientImage::MaxImageSize (:98).</summary>
    public const int DefaultImageSize = 64, MaxImageSize = 256;
    // GradientData::ImageSizeTable
    static readonly int[] ChannelShift = { 16, 8, 0, 24 };
    static readonly int[] ImageSizeTable = { 16, 32, 32, 64, 64, 64, 64, 128, 128, 128, 128, 128, 128, 256, 256, 256, 256, 256 };

    public readonly GradientType Type;
    public readonly bool LinearRGB;
    public float FocalRatio;
    public readonly byte[] Ratios;
    /// <summary>ARGB per record.</summary>
    public readonly uint[] Colors;

    /// <summary>GradientData::GradientData @0x1425e5970.</summary>
    public GradientData(GradientType type, int recordCount, bool linearRgb)
    {
        Type = type; LinearRGB = linearRgb;
        Ratios = new byte[recordCount]; Colors = new uint[recordCount];
    }

    public int RecordCount => Ratios.Length;

    /// <summary>Same records, space and focus: the same texture (the renderer keeps one texture per such gradient, so a
    /// redraw of an unchanged gradient does not decode it again).</summary>
    public bool Equals(GradientData o) =>
        o != null && Type == o.Type && LinearRGB == o.LinearRGB && FocalRatio.Equals(o.FocalRatio)
        && Ratios.AsSpan().SequenceEqual(o.Ratios) && Colors.AsSpan().SequenceEqual(o.Colors);
    public override bool Equals(object o) => Equals(o as GradientData);
    public override int GetHashCode()
    {
        var h = new HashCode();
        h.Add(Type); h.Add(LinearRGB); h.Add(FocalRatio);
        h.AddBytes(Ratios);
        foreach (var c in Colors) h.Add(c);
        return h.ToHashCode();
    }

    /// <summary>The texture's size (GradientImage::GradientImage @0x1425e59d0): linear 256 x 1, radial a square.</summary>
    public (int W, int H) ImageSize => Type == GradientType.Linear ? (MaxImageSize, 1) : (CalcImageSize(), CalcImageSize());

    /// <summary>GradientData::CalcImageSize @0x1425e6390: the side of a radial texture from the steepest channel change.</summary>
    public int CalcImageSize()
    {
        float maxSlope = 0;
        for (int i = 1; i < RecordCount; i++)
        {
            float dx = (float)Ratios[i] - Ratios[i - 1];
            if (!(dx > 0)) continue;
            uint a = Colors[i - 1], b = Colors[i];
            // red, green, blue, alpha
            for (int k = 0; k < 4; k++)
            {
                int sh = ChannelShift[k];
                float s = Math.Abs((int)((a >> sh) & 255) - (int)((b >> sh) & 255)) / dx;
                if (s > maxSlope) maxSlope = s;
            }
        }
        if (maxSlope == 0) return DefaultImageSize;
        if (LinearRGB) maxSlope *= 1.5f;
        if (Type == GradientType.FocalPoint)
        {
            float r = MathF.Abs(FocalRatio);
            if (r > 0.5f) maxSlope /= 1.01f - r;
        }
        if (maxSlope < 0) maxSlope = 0;
        // maxSlope is finite and not negative here (the focal ratio is clamped to [-1, 1])
        int idx = (int)Math.Min(MathF.Sqrt((maxSlope + 0.18f) * 5), ImageSizeTable.Length - 1);
        return ImageSizeTable[idx];
    }

    static readonly byte[] NoRecordRatio = { 0 };
    static readonly uint[] NoRecordColor = { 0xFF000000 };

    /// <summary>The 256 RGBA ramp entries (GradientRamp::GradientRamp @0x1425e5a90), gamma 2.17 for linearRGB.</summary>
    public void Ramp(byte[] ramp)
    {
        float gamma = LinearRGB ? 2.17f : 1.0f;
        int n = RecordCount;
        ReadOnlySpan<byte> ratios = Ratios;
        ReadOnlySpan<uint> colors = Colors;
        // no records: one black record at ratio 0
        if (n == 0) { ratios = NoRecordRatio; colors = NoRecordColor; n = 1; }

        Span<byte> c = stackalloc byte[4];
        Unpack(colors[0], c);
        if (n > 1)
        {
            int start = ratios[0], end = 0;
            float gammaInv = 1 / gamma;
            for (int i = 0; i < start; i++) c.CopyTo(ramp.AsSpan(i * 4));
            for (int i = 1; i < n; i++)
            {
                end = ratios[i];
                if (end < start) end = start;
                var c1 = ToLinear(colors[i - 1], gamma);
                var c2 = ToLinear(colors[i], gamma);
                int x0 = start, dx = end - start;
                if (gamma == 1)
                {
                    int maxRatio = (dx << 8) | dx;
                    for (; start < end; ++start)
                    {
                        int r = start - x0 + 1;
                        c[0] = (byte)(c1.R + (c2.R - c1.R) * r / maxRatio);
                        c[1] = (byte)(c1.G + (c2.G - c1.G) * r / maxRatio);
                        c[2] = (byte)(c1.B + (c2.B - c1.B) * r / maxRatio);
                        c[3] = (byte)(c1.A + (c2.A - c1.A) * r / maxRatio);
                        c.CopyTo(ramp.AsSpan(start * 4));
                    }
                }
                else
                {
                    int alphaDiv = (dx << 8) | dx;
                    for (; start < end; ++start)
                    {
                        int r = start - x0 + 1;
                        c[0] = FromLinear((ushort)(c1.R + (c2.R - c1.R) * r / dx), gammaInv);
                        c[1] = FromLinear((ushort)(c1.G + (c2.G - c1.G) * r / dx), gammaInv);
                        c[2] = FromLinear((ushort)(c1.B + (c2.B - c1.B) * r / dx), gammaInv);
                        c[3] = (byte)(c1.A + (c2.A - c1.A) * r / alphaDiv);
                        c.CopyTo(ramp.AsSpan(start * 4));
                    }
                }
                c[0] = (byte)(c2.R >> 8); c[1] = (byte)(c2.G >> 8); c[2] = (byte)(c2.B >> 8); c[3] = (byte)(c2.A >> 8);
            }
            for (; end < 256; end++) c.CopyTo(ramp.AsSpan(end * 4));
        }
        else
            for (int i = 0; i < 256; i++) c.CopyTo(ramp.AsSpan(i * 4));
    }

    static void Unpack(uint argb, Span<byte> c) { c[0] = (byte)(argb >> 16); c[1] = (byte)(argb >> 8); c[2] = (byte)argb; c[3] = (byte)(argb >> 24); }

    record struct Color16(int R, int G, int B, int A);

    static ushort ToLinear(byte v, float gamma) => (ushort)MathF.Floor(MathF.Pow(v / 255.0f, gamma) * 65535.0f + 0.5f);
    static byte FromLinear(ushort v, float gamma) => (byte)MathF.Floor(MathF.Pow(v / 65535.0f, gamma) * 255.0f + 0.5f);
    static Color16 ToLinear(uint argb, float gamma)
    {
        int a = (int)(argb >> 24);
        return new Color16(ToLinear((byte)(argb >> 16), gamma), ToLinear((byte)(argb >> 8), gamma), ToLinear((byte)argb, gamma), (a << 8) | a);
    }

    /// <summary>
    /// GradientImage::Decode @0x1425e68e0 into <paramref name="dst"/> (RGBA rows of <see cref="ImageSize"/>, made by the
    /// caller): a linear gradient is the ramp; a radial one a square whose border is the last ramp colour and whose
    /// texels take the ramp at their distance from the centre (FocalRadialGradient for a moved focus).
    /// </summary>
    public void Decode(byte[] dst, byte[] ramp)
    {
        Ramp(ramp);
        var (w, h) = ImageSize;
        if (Type == GradientType.Linear)
        {
            for (int i = 0; i < h; i++) Array.Copy(ramp, 0, dst, i * w * 4, w * 4);
            return;
        }
        int pitch = w * 4;
        // the first and last rows and the first and last texel of every row are the last colour
        for (int i = 0; i < w; i++)
        {
            Array.Copy(ramp, 255 * 4, dst, i * 4, 4);
            Array.Copy(ramp, 255 * 4, dst, (h - 1) * pitch + i * 4, 4);
        }
        float center = w / 2.0f, radius = center - 1;
        int size = w - 1;
        var gr = new FocalRadialGradient();
        if (Type == GradientType.FocalPoint) gr.Init(radius, FocalRatio * radius, 0);
        for (int j = 1; j < size; j++)
        {
            int row = j * pitch;
            Array.Copy(ramp, 255 * 4, dst, row, 4);
            Array.Copy(ramp, 255 * 4, dst, row + pitch - 4, 4);
            for (int i = 1; i < size; i++)
            {
                float y = j - center + 0.5f, x = i - center + 0.5f;
                float d = Type == GradientType.Radial ? MathF.Sqrt(x * x + y * y) : gr.Calculate(x, y);
                int ratio = FloorToInt(d * 256 / radius + 0.5f);
                if (ratio > 255) ratio = 255;
                // the client indexes the ramp unchecked; a focus past the edge can give a negative distance
                if (ratio < 0) ratio = 0;
                Array.Copy(ramp, ratio * 4, dst, row + i * 4, 4);
            }
        }
    }

    // (int)floorf(v): cvttss2si gives 0x80000000 for NaN and out-of-range values
    static int FloorToInt(float v) { v = MathF.Floor(v); return v is >= -2147483648f and < 2147483648f ? (int)v : int.MinValue; }

    /// <summary>FocalRadialGradient (sfr_render_02b.cpp:270-315): the ratio of a point in a circle whose focus is off centre.</summary>
    struct FocalRadialGradient
    {
        float radius, focusX, focusY, radius2, multiplier;

        /// <summary>@0x1425e7180: a focus exactly on the circle is pulled one unit inwards.</summary>
        public void Init(float r, float fx, float fy)
        {
            radius = r; focusX = fx; focusY = fy;
            float fx2 = focusX * focusX, fy2 = focusY * focusY;
            radius2 = radius * radius;
            float d = radius2 - (fx2 + fy2);
            if (d == 0)
            {
                if (focusX != 0) { if (focusX < 0) focusX += 1; else focusX -= 1; }
                if (focusY != 0) { if (focusY < 0) focusY += 1; else focusY -= 1; }
                fx2 = focusX * focusX; fy2 = focusY * focusY;
                d = radius2 - (fx2 + fy2);
            }
            multiplier = radius / d;
        }

        /// <summary>@0x1425e6820</summary>
        public readonly float Calculate(float x, float y)
        {
            float dx = x - focusX, dy = y - focusY;
            float d2 = dx * focusY - dy * focusX;
            float d3 = radius2 * (dx * dx + dy * dy) - d2 * d2;
            return (dx * focusX + dy * focusY + MathF.Sqrt(MathF.Abs(d3))) * multiplier;
        }
    }
}

/// <summary>
/// Render::ComplexFill (render_shapedata.h:508): a gradient or bitmap fill of a fill or stroke style, with the matrix
/// from the shape's twips to the source (a gradient's unit square, a bitmap's pixels) and how it is sampled.
/// </summary>
public sealed class ComplexFill
{
    public GradientData Gradient;
    /// <summary>The bitmap of a bitmap fill (the client's image resource).</summary>
    public AsBitmapData Image;
    /// <summary>ImageMatrix: u = Sx x + Shx y + Tx, v = Shy x + Sy y + Ty, (x, y) in twips.</summary>
    public float Sx = 1, Shx, Tx, Shy, Sy = 1, Ty;
    /// <summary>FillMode: Wrap_Repeat (else clamp) and Sample_Linear (else point). A gradient is clamped and filtered.</summary>
    public bool Repeat, Smooth = true;

    public (float U, float V) Apply(float x, float y) => (Sx * x + Shx * y + Tx, Shy * x + Sy * y + Ty);

    /// <summary>Matrix2x4::SetInverse (render_matrix2x4.h:105): a singular matrix inverts to its negated translation.</summary>
    public static (float Sx, float Shx, float Tx, float Shy, float Sy, float Ty) Inverse(float sx, float shx, float tx, float shy, float sy, float ty)
    {
        float det = sx * sy - shx * shy;
        if (det == 0) return (1, 0, -tx, 0, 1, -ty);
        float inv = 1 / det;
        float isx = sy * inv, isy = sx * inv, ishx = -shx * inv, ishy = -shy * inv;
        return (isx, ishx, -(isx * tx + ishx * ty), ishy, isy, -(ishy * tx + isy * ty));
    }
}

/// <summary>
/// The textures of one drawing's gradients across its redraws. A build first <see cref="Claim"/>s every gradient it
/// draws, so an unchanged gradient keeps its texture; <see cref="Release"/> then frees the textures no gradient claimed,
/// and a changed gradient takes a free texture of its size (<see cref="TakeFree"/>) before a new one is made. The free
/// textures nothing took are handed back by <see cref="End"/>.
/// </summary>
public sealed class GradientTextures<T> where T : class
{
    record struct Entry(T Value, int W, int H);
    Dictionary<GradientData, Entry> kept = new(), next = new();
    readonly List<Entry> free = new();

    /// <summary>The textures kept by the last build.</summary>
    public int Count => kept.Count;

    /// <summary>Keeps the texture of a gradient the last build drew (an equal one); false when it has none.</summary>
    public bool Claim(GradientData gd)
    {
        if (next.ContainsKey(gd)) return true;
        if (!kept.Remove(gd, out var e)) return false;
        next[gd] = e;
        return true;
    }

    /// <summary>After the claims: the last build's textures no gradient claimed become free.</summary>
    public void Release()
    {
        foreach (var e in kept.Values) free.Add(e);
        kept.Clear();
    }

    /// <summary>The texture this build claimed or added for the gradient.</summary>
    public bool TryGet(GradientData gd, out T value)
    {
        bool found = next.TryGetValue(gd, out var e);
        value = e.Value;
        return found;
    }

    /// <summary>A free texture of the size, taken from the free ones.</summary>
    public bool TakeFree(int w, int h, out T value)
    {
        for (int i = 0; i < free.Count; i++)
        {
            if (free[i].W != w || free[i].H != h) continue;
            value = free[i].Value;
            free[i] = free[^1];
            free.RemoveAt(free.Count - 1);
            return true;
        }
        value = null;
        return false;
    }

    /// <summary>The gradient's texture for this build (a free one taken or a new one).</summary>
    public void Add(GradientData gd, int w, int h, T value) => next[gd] = new Entry(value, w, h);

    /// <summary>Ends the build: the free textures nothing took go to <paramref name="drop"/>.</summary>
    public void End(Action<T> drop)
    {
        foreach (var e in free) drop(e.Value);
        free.Clear();
        (kept, next) = (next, kept);
        next.Clear();
    }

    /// <summary>Drops every texture (the drawing left the scene).</summary>
    public void Clear(Action<T> drop)
    {
        foreach (var e in kept.Values) drop(e.Value);
        foreach (var e in next.Values) drop(e.Value);
        foreach (var e in free) drop(e.Value);
        kept.Clear(); next.Clear(); free.Clear();
    }
}

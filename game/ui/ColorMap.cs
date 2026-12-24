using System.Text.Json.Nodes;
using Godot;
using Ms2.Avm2;
using Ms2.Avm2.Flash;

namespace Ms2Godot.Ui;

/// <summary>
/// An affine colour map, out = M·c + O on straight (not premultiplied) colours in 0..1: what a display object's colour
/// transform with offsets and its ColorMatrix filters do to the colours under it. A canvas modulate only multiplies, so
/// an object with an offset (setTint, a timeline flash to white) or a matrix filter (gray scale, adjustColor) starts a
/// map: from it down the holders are not modulated and each content node draws through a material of the map from the
/// content's own colours to the map's root (<see cref="ColorMapState"/>). The renderer folds the object's colour
/// transform into its filter matrix (sfr_d3d9_01e.cpp:2351-2364): the rgb multipliers scale the matrix's input columns
/// and each row's offset, the transform's offsets are added after, the alpha multiplier scales the alpha row.
/// Multipliers above the root stay the holders' modulate; they scale the colours going in rather than the offsets coming
/// out, exact for the alpha (a straight colour's channels are not scaled by it) and for an offset-free map.
/// A value type: a map is made on the stack on every visit of a mapped object and kept only when it changed.
/// </summary>
public readonly struct ColorMap : System.IEquatable<ColorMap>
{
    // rows of M (each times (r, g, b, a)) and the offset
    public readonly Vector4 R, G, B, A, O;

    internal ColorMap(Vector4 r, Vector4 g, Vector4 b, Vector4 a, Vector4 o) { R = r; G = g; B = b; A = a; O = o; }

    /// <summary>The map that keeps a share of the colour, 1 all of it and 0 none: the weights of the movies' own gray scale.</summary>
    internal static ColorMap Saturation(float share)
    {
        const float r = 0.3086f, g = 0.6094f, b = 0.0820f;
        float rest = 1 - share;
        return new(new Vector4(r * rest + share, g * rest, b * rest, 0), new Vector4(r * rest, g * rest + share, b * rest, 0),
            new Vector4(r * rest, g * rest, b * rest + share, 0), new Vector4(0, 0, 0, 1), Vector4.Zero);
    }

    static ColorMap Of(in Cx cx) => new(new Vector4((float)cx.Rm, 0, 0, 0), new Vector4(0, (float)cx.Gm, 0, 0), new Vector4(0, 0, (float)cx.Bm, 0),
        new Vector4(0, 0, 0, (float)cx.Am), new Vector4((float)(cx.Ra / 255), (float)(cx.Ga / 255), (float)(cx.Ba / 255), (float)(cx.Aa / 255)));

    /// <summary>
    /// The colour transform folded into the filters' map <paramref name="f"/> as the renderer folds it
    /// (sfr_d3d9_01e.cpp:2351-2364, the filter data row-major with the offsets at 16..19): each matrix column j &lt; 3 times
    /// the rgb multiplier j, each rgb offset times its own multiplier, then the transform's offsets added; the alpha row and
    /// offset times the alpha multiplier. out = F.M·(m⊙c) + m⊙F.o + add for the colour.
    /// </summary>
    static ColorMap Fold(in ColorMap f, in Cx cx)
    {
        var d = new Vector4((float)cx.Rm, (float)cx.Gm, (float)cx.Bm, 1);
        float am = (float)cx.Am;
        return new(f.R * d, f.G * d, f.B * d, f.A * d * am,
            new Vector4((float)cx.Rm * f.O.X + (float)(cx.Ra / 255), (float)cx.Gm * f.O.Y + (float)(cx.Ga / 255),
                (float)cx.Bm * f.O.Z + (float)(cx.Ba / 255), am * f.O.W + (float)(cx.Aa / 255)));
    }

    /// <summary><paramref name="outer"/> after <paramref name="inner"/>: outer.M·(inner.M·c + inner.O) + outer.O.</summary>
    static ColorMap Then(in ColorMap inner, in ColorMap outer)
    {
        Vector4 c0 = new(inner.R.X, inner.G.X, inner.B.X, inner.A.X), c1 = new(inner.R.Y, inner.G.Y, inner.B.Y, inner.A.Y),
                c2 = new(inner.R.Z, inner.G.Z, inner.B.Z, inner.A.Z), c3 = new(inner.R.W, inner.G.W, inner.B.W, inner.A.W);
        return new(Row(outer.R, c0, c1, c2, c3), Row(outer.G, c0, c1, c2, c3), Row(outer.B, c0, c1, c2, c3), Row(outer.A, c0, c1, c2, c3),
            new Vector4(outer.R.Dot(inner.O), outer.G.Dot(inner.O), outer.B.Dot(inner.O), outer.A.Dot(inner.O)) + outer.O);
    }

    static Vector4 Row(Vector4 r, Vector4 c0, Vector4 c1, Vector4 c2, Vector4 c3) => new(r.Dot(c0), r.Dot(c1), r.Dot(c2), r.Dot(c3));

    /// <summary>
    /// The map of an object's content: <paramref name="parent"/>'s map (the one its parent is under; none when null or
    /// off) after the object's colour transform folded into its ColorMatrix filters in list order. False when there is no
    /// parent map and the object's colours are only scaled: no offset and no matrix, or matrices that only scale each
    /// channel (an identity matrix, Common.setResetAdjustColor's adjustColor(o, 0, 0, 0, 0)); <paramref name="modulate"/>
    /// is then the holder's modulate, so the object's content keeps batching with its siblings.
    /// </summary>
    public static bool For(ColorMapState parent, AsDisplayObject o, out ColorMap map, out Color modulate)
    {
        var cx = o.Color;
        modulate = new Color((float)System.Math.Clamp(cx.Rm, 0, 1), (float)System.Math.Clamp(cx.Gm, 0, 1),
            (float)System.Math.Clamp(cx.Bm, 0, 1), (float)System.Math.Clamp(cx.Am, 0, 1));
        bool offset = cx.Ra != 0 || cx.Ga != 0 || cx.Ba != 0 || cx.Aa != 0;
        bool filters = Filters(o, out map);
        bool under = parent is { On: true };
        if (!under && !offset && !filters) return false;
        map = filters ? Fold(map, cx) : Of(cx);
        if (under) { map = Then(map, parent.Map); return true; }
        return !map.Scales(ref modulate);
    }

    /// <summary>True when the map only scales each channel by 0..1 (no offset, nothing mixed): <paramref name="modulate"/>
    /// becomes those scales.</summary>
    bool Scales(ref Color modulate)
    {
        if (O != Vector4.Zero || R.Y != 0 || R.Z != 0 || R.W != 0 || G.X != 0 || G.Z != 0 || G.W != 0
            || B.X != 0 || B.Y != 0 || B.W != 0 || A.X != 0 || A.Y != 0 || A.Z != 0) return false;
        if (!(In01(R.X) && In01(G.Y) && In01(B.Z) && In01(A.W))) return false;
        modulate = new Color(R.X, G.Y, B.Z, A.W);
        return true;
    }

    static bool In01(float v) => v >= 0 && v <= 1;

    /// <summary>
    /// The object's ColorMatrix filters composed in list order (the first applied first): the ones script set (an empty
    /// list too), else its placement's. False when it has none. No closures or boxed enumerators: this runs on every visit
    /// of an object with filters.
    /// </summary>
    static bool Filters(AsDisplayObject o, out ColorMap m)
    {
        m = default;
        bool any = false;
        if (o.Filters is AsArray a)
        {
            var items = a.Items;
            for (int k = 0; k < items.Count; k++)
                if (items[k] is AsColorMatrixFilter { Matrix: { Items.Count: >= 20 } mx })
                {
                    var f = OfMatrix(mx.Items);
                    m = any ? Then(m, f) : f; any = true;
                }
            return any;
        }
        if (o.PlaceFilters is not JsonArray p) return false;
        for (int k = 0; k < p.Count; k++)
            if (p[k] is JsonObject f && f["matrix"] is JsonArray { Count: >= 20 } jm && (string)f["type"] == "colorMatrix")
            {
                var fm = OfMatrix(jm);
                m = any ? Then(m, fm) : fm; any = true;
            }
        return any;
    }

    /// <summary>A ColorMatrixFilter's 20 values (row-major, R' = m0 R + m1 G + m2 B + m3 A + m4, the offsets in 0..255);
    /// a value that is not a number (script's undefined) reads 0, so the map stays equal to itself.</summary>
    static ColorMap OfMatrix(System.Collections.Generic.List<object> v)
    {
        System.Span<float> m = stackalloc float[20];
        for (int i = 0; i < 20; i++) m[i] = Num(Rt.ToNumber(v[i]));
        return OfMatrix(m);
    }

    static ColorMap OfMatrix(JsonArray v)
    {
        System.Span<float> m = stackalloc float[20];
        for (int i = 0; i < 20; i++) m[i] = Num(J.Dv(v[i]));
        return OfMatrix(m);
    }

    static float Num(double d) => double.IsFinite(d) ? (float)d : 0;

    static ColorMap OfMatrix(System.ReadOnlySpan<float> m) => new(
        new Vector4(m[0], m[1], m[2], m[3]), new Vector4(m[5], m[6], m[7], m[8]),
        new Vector4(m[10], m[11], m[12], m[13]), new Vector4(m[15], m[16], m[17], m[18]),
        new Vector4(m[4] / 255, m[9] / 255, m[14] / 255, m[19] / 255));

    /// <summary>The map applied to one straight colour, clamped as the shader does (an alpha offset above 0 scaled by the
    /// colour's alpha, so what is transparent stays so).</summary>
    public Color Apply(Color c)
    {
        var v = new Vector4(c.R, c.G, c.B, c.A);
        float a = A.Dot(v) + (O.W < 0 ? O.W : O.W * c.A);
        return new Color(Mathf.Clamp(R.Dot(v) + O.X, 0, 1), Mathf.Clamp(G.Dot(v) + O.Y, 0, 1), Mathf.Clamp(B.Dot(v) + O.Z, 0, 1), Mathf.Clamp(a, 0, 1));
    }

    public bool Equals(ColorMap m) => m.R == R && m.G == G && m.B == B && m.A == A && m.O == O;
    public override bool Equals(object obj) => obj is ColorMap m && Equals(m);
    public override int GetHashCode() => System.HashCode.Combine(R, G, B, A, O);

    // ---- materials ----

    const string Code = @"shader_type canvas_item;
render_mode {0};
global uniform float ms2_hdr_2d;
uniform vec4 cm_r; uniform vec4 cm_g; uniform vec4 cm_b; uniform vec4 cm_a; uniform vec4 cm_o;
vec3 cm_to_srgb(vec3 x) {{ x = max(x, vec3(0.0)); return mix(x * 12.92, 1.055 * pow(x, vec3(1.0 / 2.4)) - 0.055, step(vec3(0.0031308), x)); }}
vec3 cm_to_lin(vec3 x) {{ x = max(x, vec3(0.0)); return mix(x / 12.92, pow((x + 0.055) / 1.055, vec3(2.4)), step(vec3(0.04045), x)); }}
void fragment() {{
	vec4 c = COLOR;
	if (ms2_hdr_2d > 0.5) c.rgb = cm_to_srgb(c.rgb);
	float a = dot(cm_a, c) + (cm_o.a < 0.0 ? cm_o.a : cm_o.a * c.a);
	vec4 out_c = clamp(vec4(dot(cm_r, c) + cm_o.r, dot(cm_g, c) + cm_o.g, dot(cm_b, c) + cm_o.b, a), 0.0, 1.0);
	if (ms2_hdr_2d > 0.5) out_c.rgb = cm_to_lin(out_c.rgb);
	COLOR = out_c;
}}";

    static readonly Shader[] shaders = new Shader[4];
    static readonly System.Collections.Generic.Dictionary<(ColorMap, int), ShaderMaterial> shared = new();
    static readonly StringName pR = "cm_r", pG = "cm_g", pB = "cm_b", pA = "cm_a", pO = "cm_o";

    /// <summary>Distinct static maps shared; past it a map gets its node's own material (the table is never cleared, so
    /// nodes with equal maps never end up on two materials).</summary>
    const int Cap = 1024;

    /// <summary>The shader of a blend (0 normal, 1 add, 2 multiply, 3 subtract, as <see cref="CanvasItemMaterial"/> does it).</summary>
    internal static Shader ShaderOf(int blend) => shaders[blend] ??= new Shader { Code = CodeOf(blend) };

    static string CodeOf(int blend) => string.Format(Code, blend switch { 1 => "blend_add", 2 => "blend_mul", 3 => "blend_sub", _ => "blend_mix" });

    /// <summary>Every form of this class's shader, for the compile check.</summary>
    internal static System.Collections.Generic.IEnumerable<(string Name, string Code)> ShaderForms()
    {
        for (var b = 0; b < 4; b++) yield return ("ColorMap.blend" + b, CodeOf(b));
    }

    internal static void Set(ShaderMaterial mat, in ColorMap m)
    {
        mat.SetShaderParameter(pR, m.R); mat.SetShaderParameter(pG, m.G); mat.SetShaderParameter(pB, m.B);
        mat.SetShaderParameter(pA, m.A); mat.SetShaderParameter(pO, m.O);
    }

    /// <summary>The shared material drawing this map in a blend, so equal maps batch; null when the table is full.</summary>
    internal static ShaderMaterial Shared(in ColorMap m, int blend)
    {
        if (shared.TryGetValue((m, blend), out var mat)) return mat;
        if (shared.Count >= Cap) return null;
        mat = new ShaderMaterial { Shader = ShaderOf(blend) };
        Set(mat, m);
        shared[(m, blend)] = mat;
        return mat;
    }

    /// <summary>Shared materials made so far (the perf scenes report it).</summary>
    public static int SharedCount => shared.Count;
}

/// <summary>
/// A display object's colour map as its view entry last drew it, made on the entry's first map and kept (a changed map
/// is written over it, not allocated). A map that keeps changing (a tweened offset: the name tag's flash, a gauge's
/// flash) draws through the entry's own material, its 5 parameters set when the map changes, instead of a new shared
/// material per frame; a map set once (a gray icon) shares one material per distinct map and blend.
/// </summary>
public sealed class ColorMapState
{
    /// <summary>Map changes (one map to another) after which the entry draws through its own material.</summary>
    const int Animated = 2;

    public bool On;
    public ColorMap Map;
    int changes;
    ShaderMaterial own;
    int ownBlend = -1;
    bool ownSet;
    ColorMap ownMap;

    /// <summary>Sets the map; false when it is the one already drawn.</summary>
    public bool Set(in ColorMap m)
    {
        if (On && m.Equals(Map)) return false;
        if (On) changes++;
        Map = m; On = true;
        return true;
    }

    /// <summary>The map's material in a blend (see <see cref="ColorMap.ShaderOf"/>).</summary>
    public Material Material(int blend)
    {
        if (changes < Animated && ColorMap.Shared(Map, blend) is { } s) return s;
        if (own == null || ownBlend != blend) { own = new ShaderMaterial { Shader = ColorMap.ShaderOf(blend) }; ownBlend = blend; ownSet = false; }
        if (!ownSet || !ownMap.Equals(Map)) { ColorMap.Set(own, Map); ownMap = Map; ownSet = true; }
        return own;
    }

    /// <summary>Whether the entry draws through its own material (the perf scenes report it).</summary>
    public bool Own => changes >= Animated;
}

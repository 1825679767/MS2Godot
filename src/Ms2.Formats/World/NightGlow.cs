using Ms2.Formats.Model;

namespace Ms2.Formats.World;

/// <summary>How a field model's mesh lights up at night under the day and night cycle (<see cref="NightGlow"/>).</summary>
public enum NightGlowForm : byte
{
    /// <summary>Not a lamp part: the mesh draws as it does by day.</summary>
    None,
    /// <summary>A lamp's own head (its glass or lit shade): the whole surface glows.</summary>
    Whole,
    /// <summary>A lamp made of one body with the lit panes painted in: only its bright texels glow.</summary>
    Bright,
}

/// <summary>
/// The lamp parts that glow at night under the day and night cycle (our own graphics option, <see cref="DayNight"/>; the
/// client has no night and draws every field at its one hour). The rule is our own, read from the map models' data:
/// <list type="bullet">
/// <item>A lamp model is a map model whose file name says so: "lamp" or "lantern" anywhere in it, or "light" as its own
/// word ("_light_", "_whitelight_", "_streetlight_", "_drilllight_"; not "sunlight", "spotlight", "torchlight").</item>
/// <item>In a lamp model, a head is a mesh drawn with the glass material, or an alpha-blended (not additive) mesh with its
/// own emissive colour and no glow map (the Kerning street lamp's globe). Its whole surface glows.</item>
/// <item>A lamp model with no head that already lights itself (a glow map, an additive halo or flame plane) is left as it is:
/// those parts draw unlit, so they already stand out at night.</item>
/// <item>A lamp model with none of these (one body with the panes painted in, the Tria lantern) glows on its bright texels.</item>
/// </list>
/// Windows, signs and screens are left alone: a lit window or screen carries a glow map (it already glows), and the ones
/// without are painted wall tiles where no texel tells the glass from the frame. Every part that lights itself, lamp or not,
/// can still give its surroundings a night light (<see cref="LightTexture"/>, <see cref="NightLamps"/>).
/// </summary>
public static class NightGlow
{
    /// <summary>The map model archive: only its models are lamps.</summary>
    public const string Archive = "Resource/Model/Map";

    /// <summary>Whether a map model's file name (no folder, no extension) says it is a lamp: "lamp" or "lantern" anywhere in it, or
    /// "light" as a whole word between underscores (or the name's ends), optionally prefixed "street", "white" or "drill", any case.
    /// It reads the name in place and allocates nothing, on any thread: the regex it replaces
    /// (<c>lamp|lantern|(^|_)(street|white|drill)?light(_|$)</c>, ignore case) kept one cached matcher per instance, and a thread that
    /// found it taken by another built its own, a few kilobytes a call, while models load on several threads.</summary>
    internal static bool LampName(ReadOnlySpan<char> name)
    {
        if (name.Contains("lamp", StringComparison.OrdinalIgnoreCase) || name.Contains("lantern", StringComparison.OrdinalIgnoreCase)) return true;
        for (int at = 0; at < name.Length; at++)
        {
            if (at > 0 && name[at - 1] != '_') continue;
            var rest = name[at..];
            foreach (var prefix in WordPrefixes)
                if (rest.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && LightWord(rest[prefix.Length..])) return true;
            if (LightWord(rest)) return true;
        }
        return false;
    }

    static readonly string[] WordPrefixes = { "street", "white", "drill" };

    /// <summary>"light" then an underscore or the end of the name (also before a final line feed, as a regex's <c>$</c> does).</summary>
    static bool LightWord(ReadOnlySpan<char> s) =>
        s.StartsWith("light", StringComparison.OrdinalIgnoreCase)
        && (s.Length == 5 || s[5] == '_' || s.Length == 6 && s[5] == '\n');

    /// <summary>Whether a map model (its entry in <see cref="Archive"/>, e.g. "kerningcity/field/ke_fi_prop_light_a01.nif")
    /// is a lamp by its file name.</summary>
    public static bool LampModel(string archive, string entry)
    {
        if (entry == null || !string.Equals(archive, Archive, StringComparison.OrdinalIgnoreCase)) return false;
        return LampName(Path.GetFileNameWithoutExtension(entry.AsSpan()));
    }

    /// <summary>A lamp head: the glass material, or an alpha-blended (not additive) mesh with an emissive colour and no glow map.</summary>
    public static bool Head(ModelMesh m) =>
        !m.Textures.ContainsKey("glow") && m.Blend is not (BlendForm.Add or BlendForm.AddUnweighted)
        && (m.ActiveMaterial == "MS2GlassMaterial" || m.Blend == BlendForm.Mix && Lit(m.Emissive));

    /// <summary>A part that lights itself already: a glow map or an additive mesh.</summary>
    public static bool SelfLit(ModelMesh m) =>
        m.Textures.ContainsKey("glow") || m.Blend is BlendForm.Add or BlendForm.AddUnweighted;

    /// <summary>The texture a part's night light (<see cref="NightLamps"/>) takes its colour from, and whether its alpha counts:
    /// a glow map (its colour is added, the alpha unread), else an additive part's own texture (its alpha counts); null for a
    /// part that does not light itself, or a glow slot holding a specular map ("_sp": the asphalt floor's).</summary>
    public static (string Texture, bool Alpha)? LightTexture(ModelMesh m)
    {
        if (m.Textures.TryGetValue("glow", out var g) && !string.IsNullOrEmpty(g))
            return Path.GetFileNameWithoutExtension(g).EndsWith("_sp", StringComparison.OrdinalIgnoreCase) ? null : (g, false);
        if (m.Blend is BlendForm.Add or BlendForm.AddUnweighted && m.Textures.TryGetValue("base", out var b) && !string.IsNullOrEmpty(b))
            return (b, true);
        return null;
    }

    static bool Lit(float[] c) => c != null && (c[0] > 0 || c[1] > 0 || c[2] > 0);

    /// <summary>Each mesh's form in one model (<paramref name="archive"/>/<paramref name="entry"/>); every mesh of a model that
    /// is no lamp is <see cref="NightGlowForm.None"/>.</summary>
    public static NightGlowForm[] Forms(string archive, string entry, IReadOnlyList<ModelMesh> meshes)
    {
        var f = new NightGlowForm[meshes.Count];
        if (!LampModel(archive, entry)) return f;
        bool head = false, self = false;
        foreach (var m in meshes)
        {
            head |= Head(m);
            self |= SelfLit(m);
        }
        for (int i = 0; i < meshes.Count; i++)
            f[i] = head ? (Head(meshes[i]) ? NightGlowForm.Whole : NightGlowForm.None)
                 : self ? NightGlowForm.None
                 : meshes[i].Blend == BlendForm.Opaque ? NightGlowForm.Bright : NightGlowForm.None;
        return f;
    }

    /// <summary>A whole head's night emissive: the texel's own colour times this at full night.</summary>
    public const float WholeStrength = 1.0f;
    /// <summary>A painted lamp's night emissive on its bright texels, and the least brightness (the texel's largest channel)
    /// the glow starts at and is full at: the painted panes are the body's brightest texels.</summary>
    public const float BrightStrength = 1.2f, BrightLow = 0.5f, BrightHigh = 0.8f;
    /// <summary>A painted lamp's mask starts and is full at these shares of its mesh's top brightness
    /// (<see cref="Top"/>), when above <see cref="BrightLow"/> and <see cref="BrightHigh"/>: the Tria lantern's panes are
    /// painted near white (0.95 and up) and its trim, plinth and post caps 0.5 to 0.9, so a mask fixed at 0.5 to 0.8 lit the
    /// plinth as fully as the panes (a third of the lamp's glow below half its height) and the light read as coming from the
    /// base.</summary>
    public const float TopLow = 0.9f, TopHigh = 0.97f;
    /// <summary>A painted mesh's top brightness: what the brightest half percent of its surface reaches on its texture
    /// (<see cref="Top"/>; a few stray white texels do not set it).</summary>
    public const float TopShare = 0.995f;

    /// <summary>The brightness (a texel's brightest channel, 0..1) that <see cref="TopShare"/> of a mesh's surface stays at or
    /// below on its texture's <paramref name="bright"/> grid (<see cref="Pixels.GlowTexels.Brightness"/>, <paramref name="w"/>
    /// by <paramref name="h"/>, rows down as uv v grows), read at ten points a triangle weighted by its area: only the texels
    /// the mesh shows count (two lamps sharing one texture each take their own part's). 0 without triangles or uvs.</summary>
    public static float Top(ModelMesh m, float[] bright, int w, int h)
    {
        if (m.Positions is not { } p || m.Uvs is not { } uv || m.Indices is not { } ix || bright == null || w <= 0 || h <= 0) return 0f;
        Span<double> hist = stackalloc double[256];
        hist.Clear();
        double all = 0;
        for (int i = 0; i + 2 < ix.Length; i += 3)
        {
            int a = ix[i], b = ix[i + 1], c = ix[i + 2];
            if (Math.Max(a, Math.Max(b, c)) * 3 + 2 >= p.Length || Math.Max(a, Math.Max(b, c)) * 2 + 1 >= uv.Length) continue;
            float ex = p[b * 3] - p[a * 3], ey = p[b * 3 + 1] - p[a * 3 + 1], ez = p[b * 3 + 2] - p[a * 3 + 2];
            float fx = p[c * 3] - p[a * 3], fy = p[c * 3 + 1] - p[a * 3 + 1], fz = p[c * 3 + 2] - p[a * 3 + 2];
            float cx = ey * fz - ez * fy, cy = ez * fx - ex * fz, cz = ex * fy - ey * fx;
            double area = MathF.Sqrt(cx * cx + cy * cy + cz * cz) / 2 / 10;
            if (area <= 0) continue;
            for (int s = 0; s < 4; s++)
                for (int t = 0; s + t < 4; t++)
                {
                    float u = (s + 1f / 3f) / 4, v = (t + 1f / 3f) / 4, r = 1 - u - v;
                    float x = r * uv[a * 2] + u * uv[b * 2] + v * uv[c * 2], y = r * uv[a * 2 + 1] + u * uv[b * 2 + 1] + v * uv[c * 2 + 1];
                    x -= MathF.Floor(x); y -= MathF.Floor(y);
                    float k = bright[Math.Min((int)(y * h), h - 1) * w + Math.Min((int)(x * w), w - 1)];
                    hist[Math.Clamp((int)(k * 255f + 0.5f), 0, 255)] += area;
                    all += area;
                }
        }
        if (all <= 0) return 0f;
        double need = all * TopShare, sum = 0;
        for (int i = 0; i < 256; i++)
            if ((sum += hist[i]) >= need) return i / 255f;
        return 1f;
    }

    /// <summary>The shader's per-material night glow (field_lit night_glow): strength, then the brightness mask's low and high
    /// end (low below zero: the whole surface); zero strength for <see cref="NightGlowForm.None"/>. <paramref name="top"/>: the
    /// mesh's top brightness on its base texture for <see cref="NightGlowForm.Bright"/> (<see cref="ModelMesh.NightGlowTop"/>; 0 when not
    /// known: the fixed mask).</summary>
    public static (float Strength, float Low, float High) Param(NightGlowForm f, float top = 0f) => f switch
    {
        NightGlowForm.Whole => (WholeStrength, -1f, 0f),
        NightGlowForm.Bright => (BrightStrength, MathF.Max(BrightLow, TopLow * top), MathF.Max(BrightHigh, TopHigh * top)),
        _ => (0f, 0f, 0f),
    };

    /// <summary>Sets <see cref="ModelMesh.NightGlow"/> on a lamp model's meshes (at load), only where the day and night cycle
    /// runs (<paramref name="dayNight"/>): with it off, or for a model that is no lamp, nothing is read or made. With
    /// <paramref name="bright"/> (a base texture's name to its brightness grid, <see cref="Pixels.GlowTexels.Brightness"/>;
    /// null when not found) each <see cref="NightGlowForm.Bright"/> mesh not read yet takes its
    /// <see cref="ModelMesh.NightGlowTop"/> (<see cref="Top"/>).</summary>
    public static void Mark(string archive, string entry, ModelData md, bool dayNight, Func<string, (float[] Map, int W, int H)?> bright = null)
    {
        if (!dayNight || !LampModel(archive, entry)) return;
        var f = Forms(archive, entry, md.Meshes);
        for (int i = 0; i < f.Length; i++)
        {
            var m = md.Meshes[i];
            m.NightGlow = f[i];
            if (bright != null && f[i] == NightGlowForm.Bright && m.NightGlowTop == 0f && m.Textures.TryGetValue("base", out var bt)
                && !string.IsNullOrEmpty(bt) && bright(bt) is var (map, w, h))
                m.NightGlowTop = Top(m, map, w, h);
        }
    }
}

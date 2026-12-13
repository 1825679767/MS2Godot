using System.Text.RegularExpressions;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// Every form of every game/shaders shader fits Godot's varying slots. Godot refuses a shader whose varyings take more
/// slots than the device has ("Too many varyings used in shader", ShaderLanguage::_parse_shader): each varying takes one
/// slot whatever its size (ShaderNode::Varying::get_size: an array's length, 2/3/4 for mat2/3/4), the fragment-to-light
/// ones too, on top of the slots the renderer keeps for its own (base_varying_index: 15 in both forward renderers' scene
/// shaders, 9 canvas, 10 sky and particles). The device's count is min(maxVertexOutputComponents,
/// maxFragmentInputComponents) / 4 (RenderingDeviceDriverVulkan::limit_get LIMIT_MAX_SHADER_VARYINGS): 32 on the desktop
/// cards we run on. A form over it draws with the error material. The headless renderer cannot catch this (its compiler
/// keeps no base slots and allows 31), so the forms are resolved here: the source with its #include files expanded and
/// every combination of the names its conditionals test but never #define itself (the forms ModelBuilder, the path tracer
/// and the lamp shadows compile are among them). It covers the game/shaders .gdshader files only. This is the static guard that runs
/// without a GPU (CI); the full guard is the real compile check, game/tests/ShaderCompileCheck.cs (tools/shadercheck/run.sh),
/// which has the engine build every form on a Vulkan device, the shaders built from C# strings (EffectInstance and the
/// others) included, and fails on any error it logs.
/// </summary>
public class ShaderVaryingSlotsTests
{
    internal const int DeviceSlots = 32;

    static readonly Dictionary<string, int> RendererSlots = new()
    {
        ["spatial"] = 15, ["canvas_item"] = 9, ["sky"] = 10, ["particles"] = 10, ["fog"] = 0,
    };

    static readonly Regex Include = new(@"^\s*#include\s+""res://shaders/([\w.]+)""\s*$", RegexOptions.Multiline);
    static readonly Regex Varying = new(
        @"^(?:(?:flat|smooth)\s+)?varying\s+(?:(?:flat|smooth)\s+)?(?:(?:lowp|mediump|highp)\s+)?(\w+)\s+(\w+)\s*(?:\[\s*(\d+)\s*\])?\s*;");
    static readonly Regex Tested = new(@"^\s*#(?:ifdef|ifndef)\s+(\w+)|defined\s*\(\s*(\w+)\s*\)", RegexOptions.Multiline);
    static readonly Regex Defines = new(@"^\s*#define\s+(\w+)", RegexOptions.Multiline);
    static readonly Regex AnyInclude = new(@"^\s*#include\b.*$", RegexOptions.Multiline);

    /// <summary>The source with its #include lines replaced by the included files, as Godot's preprocessor does. An
    /// #include in a form this does not read throws: its varyings and names would be missed, and the count would be short.</summary>
    internal static string Expand(string src, int depth = 0)
    {
        Assert.That(depth, Is.LessThan(8), "include depth");
        var expanded = Include.Replace(src, m => Expand(FieldShaderFormsTests.ShaderSource(m.Groups[1].Value), depth + 1));
        var left = AnyInclude.Match(expanded);
        if (depth == 0 && left.Success) throw new InvalidDataException($"an #include the expansion does not read: {left.Value.Trim()}");
        return expanded;
    }

    /// <summary>The slots the varying declarations among the resolved lines take, counted as ShaderNode::Varying::get_size does.</summary>
    internal static int Slots(IEnumerable<string> lines)
    {
        int n = 0;
        foreach (var l in lines)
        {
            if (!Regex.IsMatch(l, @"^(?:(?:flat|smooth)\s+)?varying\b")) continue;
            var m = Varying.Match(l);
            Assert.That(m.Success && !l.Substring(0, l.IndexOf(';')).Contains(','), $"one varying per declaration: {l}");
            int size = m.Groups[3].Success ? int.Parse(m.Groups[3].Value) : 1;
            size *= m.Groups[1].Value switch { "mat2" => 2, "mat3" => 3, "mat4" => 4, _ => 1 };
            n += size;
        }
        return n;
    }

    /// <summary>Each form's slot count, renderer slots included: every combination of the names the expanded source tests
    /// and does not define.</summary>
    internal static IEnumerable<(string form, int slots)> FormSlots(string file)
    {
        var src = Expand(FieldShaderFormsTests.ShaderSource(file));
        var type = Regex.Match(src, @"^\s*shader_type\s+(\w+)\s*;", RegexOptions.Multiline).Groups[1].Value;
        Assert.That(RendererSlots.ContainsKey(type), $"{file}: shader_type {type}");
        var own = Defines.Matches(src).Select(m => m.Groups[1].Value).ToHashSet();
        var names = Tested.Matches(src).Select(m => m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value)
            .Where(n => !own.Contains(n)).Distinct().OrderBy(n => n, StringComparer.Ordinal).ToArray();
        Assert.That(names.Length, Is.LessThanOrEqualTo(14), $"{file}: {names.Length} names, {1 << names.Length} forms");
        for (int mask = 0; mask < 1 << names.Length; mask++)
        {
            var on = names.Where((_, i) => (mask & 1 << i) != 0).ToArray();
            yield return (on.Length == 0 ? "(none)" : string.Join(" ", on), RendererSlots[type] + Slots(FieldShaderFormsTests.Resolve(src, on)));
        }
    }

    static IEnumerable<string> ShaderFiles()
    {
        var any = FieldShaderFormsTests.ShaderSource("field_lit.gdshader");
        Assert.That(any, Is.Not.Null);
        for (var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory); dir != null; dir = dir.Parent)
        {
            var shaders = Path.Combine(dir.FullName, "game", "shaders");
            if (Directory.Exists(shaders))
                return Directory.GetFiles(shaders, "*.gdshader").Select(Path.GetFileName).OrderBy(f => f, StringComparer.Ordinal)!;
        }
        return Array.Empty<string>();
    }

    [Test]
    public void EveryFormFitsTheDeviceVaryings()
    {
        var files = ShaderFiles().ToList();
        Assert.That(files, Does.Contain("field_lit.gdshader").And.Contain("field_glow.gdshader").And.Contain("character_lit.gdshader"));
        var over = new List<string>();
        foreach (var file in files)
        {
            var forms = FormSlots(file).ToList();
            var worst = forms.MaxBy(f => f.slots);
            TestContext.Out.WriteLine($"{file}: {forms.Count} forms, most slots {worst.slots} of {DeviceSlots} ({worst.form}); forms by slots: "
                + string.Join(", ", forms.GroupBy(f => f.slots).OrderBy(g => g.Key).Select(g => $"{g.Key}: {g.Count()}")));
            over.AddRange(forms.Where(f => f.slots > DeviceSlots).Select(f => $"{file} [{f.form}]: {f.slots}"));
        }
        Assert.That(over, Is.Empty, $"forms over {DeviceSlots} varying slots:\n" + string.Join("\n", over.Take(20)));
    }

    /// <summary>The count itself, as Godot's: one slot per varying whatever its type, arrays and matrices by their size,
    /// the lamp shadows' form of field_lit at its slots (one varying added there is one slot more).</summary>
    [Test]
    public void SlotsCountAsGodotDoes()
    {
        Assert.That(Slots(new[] { "varying float a;", "varying vec4 b;", "varying flat int c;", "flat varying ivec2 d;",
            "varying mat3 e;", "varying vec2 f[3];", "varying smooth highp vec3 g;", "uniform vec4 h;" }), Is.EqualTo(1 + 1 + 1 + 1 + 3 + 3 + 1));
        var src = Expand(FieldShaderFormsTests.ShaderSource());
        var lamp = new[] { "LAMP_SHADOW" };
        int slots = Slots(FieldShaderFormsTests.Resolve(src, lamp));
        int mutant = Slots(FieldShaderFormsTests.Resolve(src.Replace("varying vec4 vcolor;", "varying vec4 vcolor;\nvarying float extra;"), lamp));
        Assert.That(mutant, Is.EqualTo(slots + 1));
        // an include in another form (a subfolder here) is not skipped
        Assert.Throws<InvalidDataException>(() => Expand(src + "\n#include \"res://shaders/sub/extra.gdshaderinc\"\n"));
    }
}

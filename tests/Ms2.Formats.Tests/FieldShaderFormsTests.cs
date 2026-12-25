using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// The forms ModelBuilder compiles from game/shaders/field_lit.gdshader (its #define lines), resolved with the shader's
/// #ifdef/#ifndef/#else/#endif: which forms are lit, so take the sun's shadow in light(). The client draws a blended
/// receiver with the shadow: its receiver list (ms2shadowclickgenerator.cpp:914-975) and the material descriptor do not
/// filter on alpha, and a shadowed light turns per-vertex lighting off (NiStandardMaterial.cpp:652-666).
/// </summary>
public class FieldShaderFormsTests
{
    static readonly (string name, string[] defines)[] Forms =
    {
        ("opaque", new string[0]),
        ("blend", new[] { "BLEND" }),
        ("add", new[] { "BLEND", "ADD" }),
        ("fade", new[] { "BLEND", "FADE" }),
        ("fade add", new[] { "BLEND", "ADD", "FADE" }),
        ("shell", new[] { "BLEND", "SHELL" }),
        ("dyed", new[] { "DYE" }),
        ("blend dyed", new[] { "BLEND", "DYE" }),
    };

    /// <summary>Every form the path tracer compiles again with RT: the colour forms above, the faded fluid shell, the shimmer
    /// mesh, the shadow casters (ModelBuilder) and the glow shader's z-write form. Kept apart from Forms, whose test holds
    /// every non-shell form lit (the shimmer is unshaded).</summary>
    static readonly (string name, string[] defines)[] TracedForms = Forms.Concat(new (string, string[])[]
    {
        ("fade shell", new[] { "BLEND", "FADE", "SHELL" }),
        ("shimmer", new[] { "SHIMMER" }),
        ("caster", new[] { "CASTER" }),
        ("blend caster", new[] { "BLEND", "CASTER" }),
        ("blend zwrite", new[] { "BLEND", "ZWRITE" }),
    }).ToArray();

    internal static string ShaderSource(string file = "field_lit.gdshader")
    {
        for (var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory); dir != null; dir = dir.Parent)
        {
            var path = Path.Combine(dir.FullName, "game", "shaders", file);
            if (File.Exists(path)) return File.ReadAllText(path);
        }
        Assert.Fail($"game/shaders/{file} not found above the test directory");
        return null!;
    }

    /// <summary>The lines left after the conditionals (#ifdef, #ifndef, #if/#elif with defined(X), !, &amp;&amp;, || and
    /// brackets, #else, #endif), with the given names defined (#define inside a live block adds one).</summary>
    internal static List<string> Resolve(string src, IEnumerable<string> defines)
    {
        var defined = new HashSet<string>(defines);
        // per open block: whether its parent is live, and whether a branch of it has been taken
        var stack = new Stack<(bool parentLive, bool taken)>();
        bool live = true;
        var output = new List<string>();
        bool Test(string line)
        {
            if (line.StartsWith("#ifdef ")) return defined.Contains(line.Split(' ', StringSplitOptions.RemoveEmptyEntries)[1]);
            if (line.StartsWith("#ifndef ")) return !defined.Contains(line.Split(' ', StringSplitOptions.RemoveEmptyEntries)[1]);
            // #if/#elif: defined(X) joined by !, &&, || and brackets, && before || as in C
            var m = System.Text.RegularExpressions.Regex.Match(line, @"^#(?:el)?if\s+(.+)$");
            Assert.That(m.Success, $"unsupported conditional: {line}");
            var tokens = System.Text.RegularExpressions.Regex.Matches(m.Groups[1].Value, @"defined\s*\(\s*\w+\s*\)|&&|\|\||[!()]|\S")
                .Select(t => t.Value).ToList();
            int at = 0;
            bool Take(string token) { if (at >= tokens.Count || tokens[at] != token) return false; at++; return true; }
            bool Any() { bool v = All(); while (Take("||")) v |= All(); return v; }
            bool All() { bool v = One(); while (Take("&&")) v &= One(); return v; }
            bool One()
            {
                if (Take("!")) return !One();
                if (Take("(")) { bool v = Any(); Assert.That(Take(")"), $"unsupported conditional: {line}"); return v; }
                Assert.That(at < tokens.Count && tokens[at].StartsWith("defined"), $"unsupported conditional: {line}");
                return defined.Contains(tokens[at++][7..].Trim(' ', '\t', '(', ')'));
            }
            bool result = Any();
            Assert.That(at, Is.EqualTo(tokens.Count), $"unsupported conditional: {line}");
            return result;
        }
        foreach (var raw in src.Split('\n'))
        {
            var line = raw.Trim();
            if (line.StartsWith("#ifdef ") || line.StartsWith("#ifndef ") || line.StartsWith("#if "))
            {
                bool cond = Test(line);
                stack.Push((live, cond));
                live = live && cond;
            }
            else if (line.StartsWith("#elif "))
            {
                Assert.That(stack, Is.Not.Empty, $"#elif without #if: {line}");
                var (parentLive, taken) = stack.Pop();
                bool cond = !taken && Test(line);
                stack.Push((parentLive, taken || cond));
                live = parentLive && cond;
            }
            else if (line.StartsWith("#else"))
            {
                Assert.That(stack, Is.Not.Empty, "#else without #if");
                var (parentLive, taken) = stack.Peek();
                live = parentLive && !taken;
            }
            else if (line.StartsWith("#endif"))
            {
                Assert.That(stack, Is.Not.Empty, "#endif without #if");
                live = stack.Pop().parentLive;
            }
            else if (live)
            {
                if (line.StartsWith("#define ")) defined.Add(line.Split(' ', StringSplitOptions.RemoveEmptyEntries)[1]);
                else output.Add(line);
            }
        }
        Assert.That(stack, Is.Empty, "unbalanced conditionals");
        return output;
    }

    [Test]
    public void BlendedFormsTakeTheSunShadow()
    {
        var src = ShaderSource();
        foreach (var (name, defines) in Forms)
        {
            var lines = Resolve(src, defines);
            var modes = lines.Where(l => l.StartsWith("render_mode ")).ToList();
            Assert.That(modes, Has.Count.EqualTo(1), name);
            bool lit = name != "shell";
            Assert.That(modes[0].Contains("unshaded"), Is.EqualTo(!lit), $"{name}: {modes[0]}");
            Assert.That(lines.Contains("void light() {"), Is.EqualTo(lit), $"{name}: light()");
            Assert.That(lines.Any(l => l.Contains("ATTENUATION")), Is.EqualTo(lit), $"{name}: shadow attenuation");
            if (lit)
            {
                Assert.That(modes[0], Does.Contain("ambient_light_disabled").And.Contain("specular_disabled"), name);
                Assert.That(lines.Any(l => l.StartsWith("instance uniform float ms2_receive")), name);
            }
        }
    }

    /// <summary>light()'s lamp-shadow term (LampShadows' omnis) is in a lit form only with LAMP_SHADOW, the form
    /// ModelBuilder.LampShadowForm picks while the lamps light: its mere presence costs by day, when no omni shows. Never in
    /// the additive forms or under the path tracer.</summary>
    [Test]
    public void LampShadowTermOnlyInTheLampForm()
    {
        var src = ShaderSource();
        static bool Term(List<string> lines) => lines.Any(l => l.Contains("lamp_add") && l.StartsWith("else if"));
        foreach (var (name, defines) in Forms)
        {
            bool lit = name != "shell", add = defines.Contains("ADD");
            Assert.That(Term(Resolve(src, defines)), Is.False, $"{name}: day form");
            Assert.That(Term(Resolve(src, defines.Append("LAMP_SHADOW"))), Is.EqualTo(lit && !add), $"{name}: lamp form");
            Assert.That(Term(Resolve(src, defines.Append("LAMP_SHADOW").Append("RT"))), Is.False, $"{name}: traced lamp form");
        }
    }

    /// <summary>The path tracer compiles each form again with RT defined: still one render_mode, and no FOG write (the client
    /// fog is applied on the traced image, so the hit shaders write none).</summary>
    [TestCase("field_lit.gdshader")]
    [TestCase("field_glow.gdshader")]
    public void TracedFormsResolve(string file)
    {
        var src = ShaderSource(file);
        foreach (var (name, defines) in TracedForms)
        {
            var lines = Resolve(src, defines.Append("RT"));
            Assert.That(lines.Count(l => l.StartsWith("render_mode ")), Is.EqualTo(1), $"{file} {name} RT");
            Assert.That(lines.Any(l => l.StartsWith("FOG =")), Is.False, $"{file} {name} RT: FOG");
        }
    }

    /// <summary>Godot gives instance uniforms their index by declaration order per shader, and one name must have one index in
    /// every material of an instance (a fluid mesh draws the shell form with a blend colour pass as next_pass): the uniforms
    /// shared by several forms come first, in the same order.</summary>
    [Test]
    public void InstanceUniformsKeepTheirIndexInEveryForm()
    {
        var src = ShaderSource();
        var decls = Forms.Select(f => Resolve(src, f.defines)
            .Where(l => l.StartsWith("instance uniform ")).Select(l => l.Split(' ')[3].TrimEnd(';', '=')).ToList()).ToList();
        foreach (var d in decls) Assert.That(d[0], Is.EqualTo("ms2_light_off"));
        // ms2_receive exists only in the lit forms, after ms2_light_off
        foreach (var d in decls.Where(d => d.Count > 1)) Assert.That(d, Is.EqualTo(new[] { "ms2_light_off", "ms2_receive" }));
    }

    /// <summary>The cull mode each cull define (ModelBuilder.CullDefine) gives, in the colour shader and the glow shader alike:
    /// the glow click swaps the material only (postprocessingservice.cpp:2830-2836), so the draw mode culls the glow too.</summary>
    [TestCase("field_lit.gdshader")]
    [TestCase("field_glow.gdshader")]
    public void CullFollowsTheDefine(string file)
    {
        var src = ShaderSource(file);
        foreach (var (cull, mode) in new[] { ((string)null, "cull_back"), ("CULL_NONE", "cull_disabled"), ("CULL_FRONT", "cull_front") })
        {
            var defines = cull == null ? new string[0] : new[] { cull };
            var modes = Resolve(src, defines).Where(l => l.StartsWith("render_mode ")).ToList();
            Assert.That(modes, Has.Count.EqualTo(1), $"{file} {cull}");
            Assert.That(modes[0].TrimEnd(';').EndsWith(", MS2_CULL"), $"{file} {cull}: {modes[0]}");
            // the live #define of MS2_CULL, read by turning it into a plain line
            var cullLine = Resolve(src.Replace("#define MS2_CULL ", "MS2_CULL= "), defines).Single(l => l.StartsWith("MS2_CULL= "));
            Assert.That(cullLine.Substring("MS2_CULL= ".Length).Trim(), Is.EqualTo(mode), $"{file} {cull}");
        }
    }
}

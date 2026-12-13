using Ms2Godot.Build;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>The shader source hash in setup's pipeline warm-up key (game/msbuild/ShaderSources.cs), with made-up files.</summary>
public class ShaderSourcesTests
{
    static KeyValuePair<string, string> F(string path, string text) => new(path, text);

    static readonly KeyValuePair<string, string>[] Files =
    {
        F("shaders/field_lit.gdshader", "shader_type spatial;\nvoid fragment() { ALBEDO = vec3(1.0); }\n"),
        F("shaders/ms2_fog.gdshaderinc", "uniform float fog_start;\n"),
        F("scripts/Ms2Bloom.cs", "class B { const string Code = \"#version 450\\n\"; }"),
    };

    [Test]
    public void ShaderFileChangeChangesTheHash()
    {
        string h = ShaderSources.Hash(Files);
        var changed = (KeyValuePair<string, string>[])Files.Clone();
        changed[1] = F("shaders/ms2_fog.gdshaderinc", "uniform float fog_end;\n");
        Assert.That(ShaderSources.Hash(changed), Is.Not.EqualTo(h));
        Assert.That(ShaderSources.Hash(Files.Take(2)), Is.Not.EqualTo(h), "a file taken away");
        Assert.That(ShaderSources.Hash(Files.Append(F("shaders/new.gdshader", ""))), Is.Not.EqualTo(h), "a file added");
        Assert.That(ShaderSources.Hash(Files.Select(f => f.Key == "shaders/ms2_fog.gdshaderinc" ? F("shaders/fog.gdshaderinc", f.Value) : f)),
                    Is.Not.EqualTo(h), "a file renamed");
        Assert.That(h, Has.Length.EqualTo(16));
    }

    [Test]
    public void SameSourcesSameHashOnAnySystem()
    {
        string h = ShaderSources.Hash(Files);
        Assert.That(ShaderSources.Hash(Files.Reverse()), Is.EqualTo(h), "file order");
        Assert.That(ShaderSources.Hash(Files.Select(f => F(f.Key.Replace('/', '\\'), f.Value.Replace("\n", "\r\n")))), Is.EqualTo(h),
                    "Windows paths and line ends");
    }

    [Test]
    public void CsFilesCountOnlyWithShaderCode()
    {
        Assert.That(ShaderSources.IsSource("shaders/a.gdshader", ""), Is.True);
        Assert.That(ShaderSources.IsSource("net/SwooshEffect.cs", "Code = \"shader_type spatial;\\n\""), Is.True);
        Assert.That(ShaderSources.IsSource("scripts/PtEncode.cs", "SourceCompute = \"#version 450\\n\" + Code"), Is.True);
        Assert.That(ShaderSources.IsSource("scripts/ModelBuilder.cs", "$\"#define {cull}\\n\""), Is.True);
        Assert.That(ShaderSources.IsSource("scripts/ModelBuilder.cs", "code.IndexOf(\"shader_type\")"), Is.False, "a search for the word is no shader code");
        Assert.That(ShaderSources.IsSource("ui/HudScene.cs", "class H { }"), Is.False);
    }

    const string Cs = "class P\n{\n    // the code is below\n    const string Code = \"shader_type spatial;\\nvoid fragment() { ALBEDO = vec3(1.0); }\\n\";\n" +
                      "    const string Header = \"#define CULL 1\";\n    void Run() { GD.Print(\"warm-up start\"); Compile(Code); }\n}\n";

    static string CsHash(string text) => ShaderSources.Hash(new[] { F("scripts/P.cs", text) });

    [Test]
    public void CsHashIgnoresWhatIsNotAShaderLiteral()
    {
        string h = CsHash(Cs);
        Assert.That(CsHash(Cs.Replace("// the code is below", "// the shader code is below, in text")), Is.EqualTo(h), "a comment");
        Assert.That(CsHash(Cs.Replace("Compile(Code);", "Compile(Code); Other();")), Is.EqualTo(h), "normal code");
        Assert.That(CsHash(Cs.Replace("\n", "\r\n")), Is.EqualTo(h), "line ends");
        Assert.That(CsHash(Cs + "class Q { char C = '\"'; }\n"), Is.EqualTo(h), "a char literal");
    }

    [Test]
    public void CsHashFollowsTheShaderLiterals()
    {
        string h = CsHash(Cs);
        Assert.That(CsHash(Cs.Replace("vec3(1.0)", "vec3(0.5)")), Is.Not.EqualTo(h), "a shader literal edited");
        Assert.That(CsHash(Cs.Replace("warm-up start", "warm-up begin")), Is.Not.EqualTo(h), "any literal edited (a render-mode word looks like a log line)");
        Assert.That(CsHash(Cs.Replace("#define CULL 1", "#define CULL 2")), Is.Not.EqualTo(h), "a define edited");
        Assert.That(CsHash(Cs + "class Q { const string Fog = \"uniform float f;\\n\"; }\n"), Is.Not.EqualTo(h), "a shader literal added");
        Assert.That(CsHash(Cs + "class Q { const string Fog = @\"uniform float f;\nvoid fragment() {}\"; }\n"), Is.Not.EqualTo(h), "a verbatim literal added");
        Assert.That(CsHash(Cs + "class Q { const string Fog = \"\"\"\n    void fragment() {}\n    \"\"\"; }\n"), Is.Not.EqualTo(h), "a raw literal added");
        Assert.That(CsHash(Cs + "// \"#define CULL 3\"\n"), Is.EqualTo(h),
                    "a marker in a comment is no literal");
    }

    [Test]
    public void LiteralsSkipCommentsAndCharsAndKeepEscapes()
    {
        Assert.That(ShaderSources.Literals("var a = \"x\\ny\"; var b = '\"'; var c = \"p\"; /* \"q\\n\" */ var d = \"\\\"#define\\n\";"),
                    Is.EqualTo("\"x\\ny\"\n\0\"p\"\n\0\"\\\"#define\\n\""));
        Assert.That(ShaderSources.Literals("var v = @\"a \"\"quoted\"\"\nline\";"), Is.EqualTo("@\"a \"\"quoted\"\"\nline\""));
        Assert.That(ShaderSources.Literals("var v = $\"#define {x}\";"), Is.EqualTo("$\"#define {x}\""));
        Assert.That(ShaderSources.Literals("var v = $\"#define A {x.ToString(\"0.0\")}\\n\"; var w = \"z\";"), Is.EqualTo("$\"#define A {x.ToString(\"0.0\")}\\n\"\n\0\"z\""));
        Assert.That(ShaderSources.Literals("var r = \"\"\"\"a \"\"\" b\"\"\"\"; var w = \"z\";"), Is.EqualTo("\"\"\"\"a \"\"\" b\"\"\"\"\n\0\"z\""));
        Assert.That(ShaderSources.Literals("var v = $\"a {x.Replace(\"}\", \"\")} b\"; var w = \"z\";"), Is.EqualTo("$\"a {x.Replace(\"}\", \"\")} b\"\n\0\"z\""), "a brace inside a literal in a hole");
        Assert.That(ShaderSources.Literals("class H { }"), Is.EqualTo(""));
    }
}

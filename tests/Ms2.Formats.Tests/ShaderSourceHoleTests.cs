using Ms2Godot.Build;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>Review probes: shader text the literal rule must see (shapes taken from game/net/EffectInstance.cs,
/// game/scripts/ModelBuilder.cs and game/scripts/Ms2Bloom.cs).</summary>
public class ShaderSourceHoleTests
{
    static string CsHash(string text) => ShaderSources.Hash(new[] { new KeyValuePair<string, string>("scripts/E.cs", text) });

    const string Fx = "class E\n{\n    const string Code = \"shader_type spatial;\\nrender_mode MODES;\\n\";\n" +
                      "    const string FogVert = \"fog_world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;\";\n" +
                      "    static string Modes(bool add) => add ? \"blend_add\" : \"blend_mix\";\n}\n";

    [Test]
    public void ARenderModeWordChangesTheHash() =>
        Assert.That(CsHash(Fx.Replace("\"blend_add\"", "\"blend_premul_alpha\"")), Is.Not.EqualTo(CsHash(Fx)));

    [Test]
    public void AOneLineCodePieceChangesTheHash() =>
        Assert.That(CsHash(Fx.Replace("1.0)).xyz;", "0.0)).xyz;")), Is.Not.EqualTo(CsHash(Fx)));

    [Test]
    public void AFormatStringInAHoleChangesTheHash()
    {
        string a = "class B { string D() => $\"#define DOF_STRENGTH {x.ToString(\"0.0###\", c)}\\n\"; }";
        Assert.That(CsHash(a.Replace("0.0###", "0.00")), Is.Not.EqualTo(CsHash(a)));
    }

    [Test]
    public void TextAfterAQuotedHoleInAVerbatimLiteralChangesTheHash()
    {
        string v = "class B { string S => $@\"shader_type spatial;\n{(x ? \"a\" : \"b\")} void fragment() { ALBEDO = vec3(1.0); }\n\"; }";
        Assert.That(CsHash(v.Replace("vec3(1.0)", "vec3(0.5)")), Is.Not.EqualTo(CsHash(v)));
    }

    [Test]
    public void TextAfterThreeQuotesInAFourQuoteRawLiteralChangesTheHash()
    {
        string r = "class B { string S = \"\"\"\"\nshader_type spatial; // \"\"\" inside\nvoid fragment() { ALBEDO = vec3(1.0); }\n\"\"\"\"; }";
        Assert.That(CsHash(r.Replace("vec3(1.0)", "vec3(0.5)")), Is.Not.EqualTo(CsHash(r)));
    }
}

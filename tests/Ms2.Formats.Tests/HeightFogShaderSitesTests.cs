using System.Text.RegularExpressions;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// Source guard over every height-fog shader site under game/ (CalculateHeightFog, NiStandardMaterialNodeLibrary MS2 v2525;
/// D3D9 capture VS 0x3c8d0960). Ensures no site keeps the old <c>clamp((y - hfog.y) / (hfog.x - hfog.y), 0.0, 1.0)</c> form
/// (which inverts the blend when <c>upper &lt; lower</c>, washing out 02000103_bf and 13 other mapxblocks) and every site
/// either calls <c>ms2_hfog_share</c> or uses the client's <c>y &gt; upper</c> then <c>else if (y &gt; lower)</c> branch order.
/// </summary>
public class HeightFogShaderSitesTests
{
    static readonly Regex OldClampForm = new(
        @"clamp\s*\(\s*\([^)]*-\s*[A-Za-z0-9_.]*hfog\.y\s*\)\s*/\s*\(\s*[A-Za-z0-9_.]*hfog\.x\s*-\s*[A-Za-z0-9_.]*hfog\.y\s*\)",
        RegexOptions.Compiled);

    static readonly Regex ClientBranchForm = new(
        @"float\s+hf\s*=\s*(?<h>[A-Za-z0-9_.]+)\.z;\s*if\s*\(\s*(?<y>[A-Za-z0-9_.]+)\s*>\s*\k<h>\.x\s*\)\s*\{\s*hf\s*=\s*0\.0;\s*\}\s*else\s+if\s*\(\s*\k<y>\s*>\s*\k<h>\.y\s*\)\s*\{\s*hf\s*=\s*\k<h>\.z\s*\*\s*\(\s*1\.0\s*-\s*\(\s*\k<y>\s*-\s*\k<h>\.y\s*\)\s*/\s*\(\s*\k<h>\.x\s*-\s*\k<h>\.y\s*\)\s*\);\s*\}",
        RegexOptions.Compiled);

    static readonly HashSet<string> ReviewedSites = new(StringComparer.Ordinal)
    {
        "shaders/field_lit.gdshader",
        "shaders/character_lit.gdshader",
        "shaders/npc_outline.gdshader",
        "shaders/field_glow.gdshader",
        "net/EffectInstance.cs",
        "scripts/PtEncode.cs",
    };

    static string GameRoot()
    {
        for (var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory); dir != null; dir = dir.Parent)
        {
            var g = Path.Combine(dir.FullName, "game");
            if (Directory.Exists(g)) return g;
        }
        Assert.Fail("game/ directory not found above the test directory");
        return null!;
    }

    static string Flat(string s) => FieldLightShaderMirrorTests.Flat(s);

    [Test]
    public void SharedHelperImplementsClientBranchOrder()
    {
        string inc = Flat(FieldLightShaderMirrorTests.GameFile("shaders", "ms2_fog.gdshaderinc"));
        Assert.That(OldClampForm.IsMatch(inc), Is.False, "ms2_fog.gdshaderinc must not use the old clamp form");
        Assert.That(inc, Does.Contain(Flat(
            "float ms2_hfog_share(float y, vec3 hfog) { if (y > hfog.x) { return 0.0; } if (y > hfog.y) { return hfog.z * (1.0 - (y - hfog.y) / (hfog.x - hfog.y)); } return hfog.z; }")),
            "ms2_hfog_share must test y > hfog.x before y > hfog.y");
    }

    [TestCase("shaders/field_lit.gdshader", "ms2_hfog_share(world_pos.y, ms2_hfog)")]
    [TestCase("shaders/character_lit.gdshader", "ms2_hfog_share(world_pos.y, ms2_hfog)")]
    [TestCase("shaders/npc_outline.gdshader", "ms2_hfog_share(world_pos.y, ms2_hfog)")]
    public void HelperCallersUseMs2HfogShare(string relPath, string expectedCall)
    {
        string src = Flat(FieldLightShaderMirrorTests.GameFile(relPath.Split('/')));
        Assert.That(OldClampForm.IsMatch(src), Is.False, $"{relPath} must not use the old clamp form");
        Assert.That(src, Does.Contain(expectedCall), $"{relPath} must call ms2_hfog_share");
    }

    [TestCase("shaders/field_glow.gdshader")]
    [TestCase("scripts/PtEncode.cs")]
    public void InlinedSitesUseClientBranchOrder(string relPath)
    {
        string src = Flat(FieldLightShaderMirrorTests.GameFile(relPath.Split('/')));
        Assert.That(OldClampForm.IsMatch(src), Is.False, $"{relPath} must not use the old clamp form");
        Assert.That(ClientBranchForm.IsMatch(src), Is.True, $"{relPath} must guard y > hfog.x before y > hfog.y");
    }

    [Test]
    public void EffectInstanceCoversBothFogDeclAndMaskCode()
    {
        string src = Flat(FieldLightShaderMirrorTests.GameFile("net", "EffectInstance.cs"));
        Assert.That(OldClampForm.IsMatch(src), Is.False, "EffectInstance.cs must not use the old clamp form");
        Assert.That(src, Does.Contain("ms2_hfog_share(fog_world.y, ms2_hfog)"), "EffectInstance FogDecl must call ms2_hfog_share");
        Assert.That(ClientBranchForm.IsMatch(src), Is.True, "EffectInstance MaskFormCode must guard y > ms2_hfog.x before y > ms2_hfog.y");
    }

    [Test]
    public void EveryHeightFogBlendSiteUnderGameIsReviewedAndFreeOfOldClamp()
    {
        string root = GameRoot();
        var unreviewed = new List<string>();
        var oldClamp = new List<string>();
        foreach (string path in Directory.EnumerateFiles(root, "*.*", SearchOption.AllDirectories))
        {
            string ext = Path.GetExtension(path);
            if (ext is not (".gdshader" or ".gdshaderinc" or ".cs")) continue;
            string rel = Path.GetRelativePath(root, path).Replace('\\', '/');
            if (rel.StartsWith(".godot/", StringComparison.Ordinal) || rel.StartsWith("tests/", StringComparison.Ordinal)) continue;
            string text = File.ReadAllText(path);
            if (OldClampForm.IsMatch(text)) oldClamp.Add(rel);
            if ((text.Contains("mix(", StringComparison.Ordinal) && (text.Contains("ms2_hfog_color", StringComparison.Ordinal) || text.Contains("f.hfog_color", StringComparison.Ordinal)))
                && !ReviewedSites.Contains(rel))
            {
                unreviewed.Add(rel);
            }
        }
        Assert.That(oldClamp, Is.Empty, "no file under game/ may keep the old height-fog clamp form");
        Assert.That(unreviewed, Is.Empty, "every height-fog blend site under game/ must be listed and checked in HeightFogShaderSitesTests");
    }
}

using System.Text.RegularExpressions;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// The rendering server reads in game/ that wait on the render thread. A value-returning server call (a MultiMesh row, a
/// texture's pixels, a mesh's arrays) made on the main thread with a separate render thread (rendering/driver/threads/
/// thread_model) waits until the render thread has drawn the frame before; a readback of a texture waits for the GPU too.
/// A read like that per frame, or per item of an open or an effect's first play, holds the main thread. Every such read
/// outside the check scenes (game/tests/) is a viewport picture (a screenshot or a capture: once, the picture is the point)
/// or is in the reviewed table below with why it is rare. MultiMesh instance rows are read only through InstanceRows, which
/// keeps them as written. A ShaderMaterial is copied through MaterialCopy, never Duplicate: Duplicate reads the shader's
/// uniform list and every uniform's default from the server (one wait each, 16 per character material).
/// Not seen by the pattern (the names are shared with calls that make no server read, so a text match cannot tell them
/// apart): MultiMesh.GetAabb / MultiMeshInstance3D.GetAabb (multimesh_get_aabb, a wait: AlphaSort reads it once per entry,
/// FieldBuilder once per draw at the build), the MultiMesh.Buffer getter (multimesh_get_buffer; the game only sets it) and
/// Viewport/RenderingServer.GetRenderingInfo. A new per-frame use of one of those needs the same review by hand.
/// </summary>
public class RenderThreadWaitTests
{
    /// <summary>A reviewed read: the file under game/, a text its line holds, and why it does not run per frame.</summary>
    sealed record Site(string File, string Key, string Why);

    static readonly Site[] Reviewed =
    {
        new("scripts/InstanceRows.cs", "mm.GetInstanceTransform(index)", "once per row nothing wrote through InstanceRows, then kept"),
        new("scripts/InstanceRows.cs", "mm.GetInstanceColor(index)", "once per row nothing wrote through InstanceRows, then kept"),
        new("scripts/GlowPass.cs", "TextureGetRdTexture(target)",
            "called from Ms2Bloom's render callback, on the render thread itself; the viewport texture's RID is kept at Attach " +
            "(Viewport.GetTexture is a node call and fails off the main thread)"),
        new("scripts/ShimmerPass.cs", "TextureGetRdTexture(target)",
            "called from Ms2Bloom's render callback (ShimmerTarget), on the thread that draws the frame, and only on frames the " +
            "shimmer target is drawn; the RID is kept at Attach as GlowPass's. The device texture under it is remade when the " +
            "target resizes (idle size while no haze is on screen), so it is looked up per frame, about 3 microseconds"),
        new("scripts/OutlinePass.cs", "TextureGetRdTexture(target)",
            "called from Ms2Bloom's render callback, on the render thread itself; the RID is kept at Attach as GlowPass's"),
        new("scripts/RtStructure.cs", "rids[t] = RenderingServer.TextureGetRdTexture(t.GetRid())",
            "the ray traced structure's field build (RtStructure.ForField, from Field.BuildEnvironment), with a ray traced " +
            "option on only: once per distinct cutout base map, kept in rids; never per frame, never with the options off"),
        new("scripts/ModelBuilder.cs", "return mesh.GetFaces()",
            "ModelBuilder.Faces for a mesh made of no known model mesh only (counted in FacesReadBack); its callers keep the " +
            "result: the field fade once per mesh in faces, the build mode click pick once per mesh the ray comes near in pickMeshes"),
        new("scripts/world/FieldProps.cs", "src.SurfaceGetArrays(0)", "the field build, once per prop mesh"),
        new("ui/native/NativeArt.cs", "img = tex.GetImage()", "once per atlas, kept in atlasImages"),
        new("ui/HudScene.Ride.cs", "rideeAvatar?.Image?.GetImage()", "the ridee avatar check (RideeAvatarScripted), a test step"),
        new("ui/SystemCursor.cs", "img = tex?.GetImage()",
            "this SubViewport's own picture (its texture held in a using line before it): the system cursor option's art build, " +
            "once per cursor type (up to Tries while nothing is drawn yet) when the option is turned on or the screen scale changes, " +
            "then Finish frees the copy"),
        new("scripts/MaterialCopy.cs", "shader.GetShaderUniformList()", "once per shader, kept in uniforms"),
        new("devtools/DevEndpoint.Material.cs", "shader.GetShaderUniformList()", "a dev endpoint request (material dump), not per frame"),
        new("devtools/DevEndpoint.Material.cs", "RenderingServer.ShaderGetParameterDefault(", "a dev endpoint request (material dump), not per frame"),
    };

    static readonly Regex Wait = new(
        @"\.GetInstance(Transform|Color|CustomData)\(|\.GetImage\(\)|TextureGetRdTexture\(|\.SurfaceGetArrays\(|\.GetFaces\(\)|" +
        @"RenderingServer\.(Texture2DGet|Texture2DLayerGet|Texture3DGet|MultimeshGet\w+|MultimeshInstanceGet\w+|MeshGetSurface\w*|MeshSurfaceGetMaterial)\(|" +
        @"\(ShaderMaterial\)[\w.?]+\.Duplicate\(|\.GetShaderUniformList\(|\.GetShaderParameterList\(|ShaderGetParameterDefault\(");

    /// <summary>A viewport's picture: Viewport.GetTexture().GetImage() (a ViewportTexture: the frame that was drawn).</summary>
    static readonly Regex Picture = new(@"GetTexture\(\)\??\.GetImage\(\)");

    [Test]
    public void EveryRenderThreadWaitIsAPictureOrReviewed()
    {
        var game = GameDir();
        var problems = new List<string>();
        var used = new HashSet<Site>();
        int found = 0;
        foreach (var path in Directory.EnumerateFiles(game, "*.cs", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(game, path).Replace(Path.DirectorySeparatorChar, '/');
            if (rel.StartsWith(".godot/", StringComparison.Ordinal) || rel.Contains("/obj/") || rel.StartsWith("tests/", StringComparison.Ordinal)) continue;
            var lines = File.ReadAllLines(path);
            for (int i = 0; i < lines.Length; i++)
            {
                var line = lines[i];
                var code = line.TrimStart();
                if (code.StartsWith("//", StringComparison.Ordinal) || code.StartsWith("///", StringComparison.Ordinal)) continue;
                foreach (Match m in Wait.Matches(line))
                {
                    found++;
                    if (m.Value == ".GetImage()" && Picture.IsMatch(line)) continue;
                    var sites = Reviewed.Where(s => s.File == rel && line.Contains(s.Key, StringComparison.Ordinal)).ToList();
                    if (sites.Count == 1) { used.Add(sites[0]); continue; }
                    problems.Add($"game/{rel}:{i + 1}: {m.Value.TrimStart('.')} waits on the render thread: " +
                                 (sites.Count == 0 ? "not a viewport picture and not in the reviewed table" : "matches several table rows"));
                }
            }
        }
        foreach (var s in Reviewed.Where(s => !used.Contains(s)))
            problems.Add($"game/{s.File}: the table row \"{s.Key}\" matches no read (removed or changed: update the table)");

        Assert.That(found, Is.GreaterThan(0), "no reads found: the scan is broken");
        Assert.That(problems, Is.Empty, string.Join("\n", problems));
    }

    static string GameDir()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (Directory.Exists(Path.Combine(d.FullName, "src", "Ms2.Formats")) && File.Exists(Path.Combine(d.FullName, "game", "project.godot")))
                return Path.Combine(d.FullName, "game");
        Assert.Ignore("source tree not found");
        return null!;
    }
}

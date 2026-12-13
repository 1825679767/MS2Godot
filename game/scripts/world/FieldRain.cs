using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.World;
using Ms2.Ui;
using Ms2Godot.Net;

namespace Ms2Godot.World;

/// <summary>
/// The rain's ground drops: CEffectService's RainDropSystem, which SetSkyObject turns on for sky objects 3 and 4
/// (SetRainEnabled @0x1411a7ce0, effectservice.cpp:1898-1910) and the service tick updates (effectservice.cpp:2349-2352).
/// Each drop is a flat 160-unit quad lying on the top face of a cube column near the local player. It shows the shared
/// ripple flipbook RainDrop0..15.dds for its 1 s life. The rules are in <see cref="RainDropEmitter"/> (where and when),
/// <see cref="RainDropParticles"/> (the live drops) and <see cref="RainDropRule"/> (the system's constants). The drops are
/// in world space: the node stays at the world origin, as the client's node does (Create), and does not follow the camera
/// as the sky object does.
/// The material is SetupProperties' (@0x1416eda10): unlit vertex colour (white) times the texture, alpha blended, alpha
/// test greater than 0, no depth write. The base map is wrapped and bilinear (NiTexturingProperty::Map defaults,
/// NiTexturingProperty.cpp:903-911), so only the top level is read. Both fogs apply: the capture of 02000083 draws the
/// system with FOGENABLE, g_FogNearFar and the height fog constants. Create builds the system in code, and only
/// NiPSParticleSystem::LoadBinary sets IS_PARTICLE_SYSTEM, the flag that turns the depth fog off for a nif's particles.
/// The system's bound is a 3000-unit sphere at the world origin, so the whole system goes unseen when that sphere is out
/// of the camera's frustum (the node's Visible here).
/// The columns are the field's height index (<see cref="RainCubeHeights"/>, owned by the field). The cubes and vibrate
/// objects that change it at run time mark the system dirty (<see cref="MarkDirty"/>). A rain that a field property turns
/// on (FieldPropertyWeather, weather 3 and 4) is a new sky object built by Field.ApplyWeatherProperty on the same index.
/// </summary>
public sealed partial class FieldRain : Node3D
{
    const string EffectArchive = "Resource/Model/Effect";

    /// <summary>Every form of this class's shader, for the compile check.</summary>
    internal static System.Collections.Generic.IEnumerable<(string Name, string Code)> ShaderForms() { yield return ("FieldRain", EffectInstance.WithFog(Code)); }

    static readonly StringName TexParam = "tex";
    static readonly Transform3D Gone = new(new Basis(Vector3.Zero, Vector3.Zero, Vector3.Zero), Vector3.Zero);

    // SetupProperties: unlit (emissive white), alpha blend, alpha test GREATER 0, no depth write; wrapped bilinear base
    // map (top level only); the depth and height fog (EffectInstance's FogDecl and FogVert)
    const string Code = @"shader_type spatial;
render_mode unshaded, cull_back, depth_draw_never, blend_mix;
uniform sampler2D tex : repeat_enable, filter_linear;
FOGDECL
void vertex() { FOGVERT }
void fragment() {
    vec4 c = textureLod(tex, UV, 0.0);
    if (c.a <= 0.0) discard;
    FOG = vec4(0.0);
    ALBEDO = clamp(mix(ms2_fog_apply(c.rgb, CAMERA_VISIBLE_LAYERS), ms2_fog_color, fog_share), 0.0, 1.0);
    ALPHA = c.a;
}";

    readonly RainCubeHeights heights;
    readonly Func<Vector3?> player;
    readonly Texture2D[] frames;
    readonly RainDropParticles drops = new();
    readonly MultiMesh mm;
    readonly ShaderMaterial mat;
    RainDropEmitter emitter;
    double clock;
    int frame = -1;

    /// <summary>The rain of a field: its entities' cube columns, the local player's position (Godot space) and the
    /// CommonResource rainDropPath. Null when no texture of the flipbook is found.</summary>
    public static FieldRain Create(ModelBuilder builder, RainCubeHeights heights, Func<Vector3?> player, string rainDropPath)
    {
        const string prefix = "./Data/" + EffectArchive + "/";
        string path = (rainDropPath ?? "").Replace('\\', '/');
        if (!path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) { GD.PushWarning($"rain: rainDropPath {rainDropPath}"); return null; }
        var frames = new Texture2D[RainDropRule.Frames];
        for (int i = 0; i < frames.Length; i++)
        {
            string entry = RainDropRule.TextureName(path[prefix.Length..], i).ToLowerInvariant();
            frames[i] = builder.TextureEntry(EffectArchive, entry);
            if (frames[i] == null) { GD.PushWarning($"rain: no {entry}"); return null; }
        }
        GD.Print($"field rain: {heights.Count} cube columns");
        return new FieldRain(heights, player, frames);
    }

    FieldRain(RainCubeHeights heights, Func<Vector3?> player, Texture2D[] frames)
    {
        Name = "FieldRain";
        this.heights = heights;
        this.player = player;
        this.frames = frames;
        mat = new ShaderMaterial { Shader = new Shader { Code = EffectInstance.WithFog(Code) } };
        mm = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            Mesh = new PlaneMesh { Size = new Vector2(2, 2) },   // faces +y (MS2 +z, the quad's normal), half width 1
            InstanceCount = RainDropRule.MaxParticles,
        };
        for (int i = 0; i < RainDropRule.MaxParticles; i++) mm.SetInstanceTransform(i, Gone);
        // Godot's own cull is off (an AABB past any view); the client's fixed sphere is tested in _Process
        mm.CustomAabb = new Aabb(new Vector3(-1e7f, -1e7f, -1e7f), new Vector3(2e7f, 2e7f, 2e7f));
        AddChild(new MultiMeshInstance3D
        {
            Name = "Drops", Multimesh = mm, MaterialOverride = mat,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        });
    }

    /// <summary>DestroyRain (effectservice.cpp:1914): the height index changed, the next tick fills the columns again
    /// (RainDropSystem's MarkDirty @0x1416f17e0).</summary>
    public void MarkDirty() => emitter?.MarkDirty();

    public override void _Ready()
    {
        TopLevel = true;
        GlobalTransform = Transform3D.Identity;
    }

    public override void _Process(double delta)
    {
        clock += delta;   // the game clock (GameClock scales the engine's time)
        if (player() is { } g)
        {
            var p = new Vec3(g.X, -g.Z, g.Y);   // FieldBuilder.ToGodotPoint backwards
            if (emitter == null) emitter = new RainDropEmitter(heights, p, clock);
            else emitter.Refresh(p, clock);
        }
        drops.Step(clock, emitter);
        for (int i = 0; i < drops.ChangedCount; i++)
        {
            int s = drops.Changed[i];
            if (!drops.IsLive(s)) { mm.SetInstanceTransform(s, Gone); continue; }
            var basis = new Basis(Vector3.Up, drops.Angle[s]).Scaled(new Vector3(RainDropRule.Size, RainDropRule.Size, RainDropRule.Size));
            mm.SetInstanceTransform(s, new Transform3D(basis, FieldBuilder.ToGodotPoint(drops.Position[s])));
        }
        int f = RainDropRule.Frame(clock);
        if (f != frame) { frame = f; mat.SetShaderParameter(TexParam, frames[f]); }
        var cam = GetViewport().GetCamera3D();
        bool seen = cam != null && SphereSeen(cam.GetCameraProjection(), cam.GlobalTransform.AffineInverse() * Vector3.Zero, RainDropRule.BoundRadius);
        if (seen != Visible) Visible = seen;
    }

    /// <summary>Whether a sphere (centre in camera space) reaches into the projection's frustum: it is out when it lies
    /// wholly outside one of the six planes (NiCullingProcess against the bound).</summary>
    internal static bool SphereSeen(Projection proj, Vector3 center, float radius)
    {
        for (int i = 0; i <= (int)Projection.Planes.Bottom; i++)
            if (proj.GetProjectionPlane((Projection.Planes)i).DistanceTo(center) > radius) return false;
        return true;
    }
}

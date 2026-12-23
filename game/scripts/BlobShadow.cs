using Godot;
using Ms2.Formats.Pack;

namespace Ms2Godot;

/// <summary>
/// The simple shadow of a character, npc or monster: the client's CObjectShadow. A square of side <c>radius</c> centred on the
/// ground point below the owner, textured with Shadow.dds, laid along the ground normal and lifted by a small offset (3 for
/// players, 1 for npcs), alpha-blended black with alpha = the field's simpleshadow (default 0.5) times a height fade: the
/// square and its alpha shrink to half at 400 units above the ground. The ground is found with a ray straight down from the
/// owner; with no hit the shadow is hidden. FieldShadows.Character adds it where the client shows it.
/// </summary>
public partial class BlobShadow : MeshInstance3D
{
    static readonly StringName StrengthParam = "strength", RayName = "GroundRay";
    public const string Archive = "Resource/Image";
    public const string Entry = "effect/shadow.dds";
    public const float FadeHeight = 400f, FadeScale = 0.5f;

    /// <summary>&lt;shadow simpleshadow&gt; of the field.</summary>
    public static float Strength = 0.5f;
    static Texture2D texture;
    static Shader shader, instancedShader;

    float radius, lift;
    /// <summary>The side of the square (CObjectShadow's size).</summary>
    public float Radius => radius;
    CollisionObject3D self;
    ShaderMaterial mat;

    /// <summary>Loads Shadow.dds from the client's image archive.</summary>
    public static void Load(PackSet packs)
    {
        if (texture != null) return;
        try
        {
            using var img = new Image();   // the texture copies the pixels
            var err = img.LoadDdsFromBuffer(Ms2.Formats.Pixels.DdsPixels.ForGodotReader(packs.Read(Archive, Entry)));
            // an image that loads empty (a DDS Godot's reader takes but cannot hold) is a failed decode too
            if (err == Error.Ok && !img.IsEmpty()) texture = ImageTexture.CreateFromImage(img);
            else EngineCalls.WarnOnce($"{Archive}/{Entry}", $"shadow texture {Entry}: {(err == Error.Ok ? Error.FileCorrupt : err)}");
        }
        catch (Exception ex) { GD.PushWarning("shadow texture: " + ex.Message); }
    }

    /// <summary>Adds the shadow under <paramref name="owner"/>; the ground ray skips <paramref name="exclude"/>, the owner
    /// itself when that is a body.</summary>
    public static BlobShadow Add(Node3D owner, float radius, float lift = 3f, CollisionObject3D exclude = null)
    {
        if (TestHooks.Env(Hook.NOSHADOW) == "1" || radius <= 0 || texture == null) return null;   // before shots
        var s = new BlobShadow
        {
            Name = FieldShadows.ShadowNode,
            radius = radius,
            lift = lift,
            TopLevel = true,
            CastShadow = ShadowCastingSetting.Off,
            Mesh = Square(),
        };
        s.MaterialOverride = s.mat = NewMaterial();
        s.self = exclude ?? owner as CollisionObject3D;
        owner.AddChild(s);
        return s;
    }

    /// <summary>The shadow can be drawn: its texture is loaded and no test hook turned it off.</summary>
    internal static bool Ready => texture != null && TestHooks.Env(Hook.NOSHADOW) != "1";

    /// <summary>CObjectShadow vertices (0,0) (0,1) (1,1) (1,0), centred: a unit square, corners at +-0.5.</summary>
    internal static QuadMesh Square() => new() { Size = new Vector2(1, 1), Orientation = PlaneMesh.OrientationEnum.Y };

    internal static ShaderMaterial NewMaterial()
    {
        shader ??= GD.Load<Shader>("res://shaders/blob_shadow.gdshader");
        var m = new ShaderMaterial { Shader = shader };
        m.SetShaderParameter(ShaderParam.ShadowTex, texture);
        return m;
    }

    /// <summary>The material of many squares in one draw, each with its strength in its instance's custom data
    /// (<see cref="Net.DropShadows"/>).</summary>
    internal static ShaderMaterial NewInstancedMaterial()
    {
        instancedShader ??= GD.Load<Shader>("res://shaders/drop_shadow.gdshader");
        var m = new ShaderMaterial { Shader = instancedShader };
        m.SetShaderParameter(ShaderParam.ShadowTex, texture);
        return m;
    }

    internal static void WriteStrength(ShaderMaterial m, float strength) { m.SetShaderParameter(StrengthParam, strength); StrengthWrites++; }

    /// <summary>What is left of the square's side and alpha <paramref name="height"/> above the ground: half at 400.</summary>
    internal static float FadeAt(float height) => 1f - Mathf.Clamp(height / FadeHeight, 0f, 1f) * (1f - FadeScale);

    /// <summary>The square of side <paramref name="size"/> on the ground point <paramref name="p"/> of normal <paramref name="n"/>:
    /// local up along the normal, a fixed heading.</summary>
    internal static Transform3D Laid(Vector3 p, Vector3 n, float size, float lift)
    {
        var x = (Vector3.Right - n * n.Dot(Vector3.Right)).Normalized();
        // + 10: the client lifts by 3 on a depth buffer with its bias; Godot z-fights at the camera distance without more
        return new Transform3D(new Basis(x, n, x.Cross(n)).Scaled(Vector3.One * size), p + n * (lift + 10f));
    }

    // One ray node per shadow, cast on demand: IntersectRay's result is a new tracked Dictionary per cast (about 22 MB of
    // garbage per 20 min of play), a RayCast3D's hit is read as plain values. Its settings are a fresh query's (bodies, not
    // areas, back faces hit, not from inside). The ground under an owner that has not moved does not change either, so a
    // still owner re-casts only now and then (a moving owner every frame).
    RayCast3D ray;
    Vector3 lastPos = new(float.NaN, 0, 0);
    float idleTime;
    const float RecastEvery = 1.5f;       // seconds (90 frames at 60 fps) a still owner keeps its last cast
    const float MovedSq = 1f;

    bool off, disabled;

    /// <summary>GameObject::SetShadowVisible (@0x14123cb20): FUN_14160fe70 sets CObjectShadow m_bFlag32 to !shown, which
    /// hides the simple shadow only (UpdateVisibility unit_14160fb10.cpp:316-329; the real shadow's "shown" ignores it).</summary>
    public bool Off
    {
        get => off;
        set
        {
            if (off == value) return;
            off = value;
            Changed();
        }
    }

    /// <summary>GameObject::vfunc_31 (@0x14123cad0): SetEnabled sets CObjectShadow m_bEnabled, which UpdateVisibility
    /// (unit_14160fb10.cpp:311-333) needs for the simple shadow as well as the real one, apart from <see cref="Off"/>.</summary>
    public bool Enabled
    {
        get => !disabled;
        set
        {
            if (disabled == !value) return;
            disabled = !value;
            Changed();
        }
    }

    void Changed()
    {
        if (off || disabled) Visible = false;
        else { lastPos = new(float.NaN, 0, 0); idleTime = 0; }   // cast again on the next frame
    }

    // The parent the shadow follows. It changes only by leaving the tree and entering again (remove_child, reparent), and
    // _Process runs only in the tree. Asked for every frame, it was about 0.7 us of engine call per shadow.
    Node3D owner;

    public override void _EnterTree() => owner = GetParent<Node3D>();

    public override void _Process(double delta)
    {
        if (off || disabled) return;
        var pos = owner.GlobalPosition;
        if (pos.DistanceSquaredTo(lastPos) < MovedSq && (idleTime += (float)delta) < RecastEvery) return;
        idleTime = 0;
        lastPos = pos;
        var from = pos + Vector3.Up * 60;
        if (ray == null)
        {
            // PCBase::vfunc_93 (pcbase.cpp:2458-2475) finds the shadow's ground with RayCastFixedDirection and mask 0,
            // which takes the default groups 0x389 (physxhelper.cpp @0x14168a310): no pc (2) or npc (4, 5) capsule is ground
            ray = new RayCast3D
            {
                Name = RayName, TopLevel = true, Enabled = false, ExcludeParent = false,
                TargetPosition = Vector3.Down * 4000, CollisionMask = Movement.MoveConfig.DownRayGroups,
            };
            if (self != null) ray.AddExceptionRid(self.GetRid());
            AddChild(ray);
        }
        ray.GlobalTransform = new Transform3D(Basis.Identity, from);
        ray.ForceRaycastUpdate();
        if (!ray.IsColliding()) { Visible = false; return; }
        Visible = true;
        var p = ray.GetCollisionPoint();
        var n = ray.GetCollisionNormal().Normalized();
        float dist = Mathf.Max(pos.Y - p.Y, 0);
        float fade = FadeAt(dist);
        GlobalTransform = Laid(p, n, radius * fade, lift);
        // written only when it changes: every write queues the material's uniform buffer rebuild for the frame, and a
        // walking owner on flat ground keeps the same value
        float strength = Strength * fade;
        if (strength != shownStrength) { shownStrength = strength; WriteStrength(mat, strength); }
    }

    float shownStrength = float.NaN;

    /// <summary>Strength writes since start, every shadow (tests).</summary>
    public static long StrengthWrites;
}

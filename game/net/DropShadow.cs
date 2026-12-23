using Godot;

namespace Ms2Godot.Net;

/// <summary>
/// The simple shadow under a dropped item: the drop's CObjectShadow (kind 4, the style row's shadowScale and shadowBias,
/// dropitem.cpp:1107-1123; the same square, texture and height fade as <see cref="BlobShadow"/>), on from its throw
/// (dropitem.cpp:480-484). The client finds the ground again with a ray on every move (dropitem.cpp:351-376), the bob at rest
/// included. Here the ground is the plane the throw's own ray landed on, so a drop casts no ray after its throw: only while it flies
/// out or to its picker over ground of another height does the square lie on another height than the client's.
/// The client shows it within 200000 units of the camera's focus, which no drop of a field exceeds.
/// </summary>
sealed class DropShadow
{
    static QuadMesh square;

    readonly MeshInstance3D node;
    readonly ShaderMaterial material;
    readonly Vector3 point, normal;
    readonly float size, lift;
    Vector3 at = new(float.NaN, 0, 0);
    float strength = float.NaN;
    bool shown = true;

    /// <summary>A shadow on the ground at <paramref name="point"/>, a child of <paramref name="layer"/>, which stands at the origin.</summary>
    public DropShadow(Node3D layer, Vector3 point, Vector3 normal, float size, float lift)
    {
        this.point = point; this.normal = normal.Normalized(); this.size = size; this.lift = lift;
        square ??= BlobShadow.Square();
        material = BlobShadow.NewMaterial();
        node = new MeshInstance3D
        {
            Name = "DropShadow", Mesh = square, MaterialOverride = material,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        layer.AddChild(node);
    }

    /// <summary>Under the drop at <paramref name="drop"/> (engine space); writes only after a move of a unit, and the strength only when
    /// a shade changes. Allocates nothing.</summary>
    public void Follow(Vector3 drop, bool visible)
    {
        if (visible != shown) node.Visible = shown = visible;
        if (!visible || drop.DistanceSquaredTo(at) < 1f) return;
        at = drop;
        float height = normal.Y > 0.01f ? drop.Y - (point.Y - (normal.X * (drop.X - point.X) + normal.Z * (drop.Z - point.Z)) / normal.Y) : drop.Y - point.Y;
        float fade = BlobShadow.FadeAt(height);
        node.Transform = BlobShadow.Laid(new Vector3(drop.X, drop.Y - height, drop.Z), normal, size * fade, lift);
        float now = BlobShadow.Strength * fade;
        if (Math.Abs(now - strength) < 1f / 255f) return;
        strength = now;
        BlobShadow.WriteStrength(material, now);
    }

    public void Free() { if (GodotObject.IsInstanceValid(node)) node.QueueFree(); }

    /// <summary>The square's place and side, for the tests.</summary>
    internal (Vector3 At, float Side, bool Shown) State => (node.Position, node.Transform.Basis.Column0.Length(), node.Visible);
}

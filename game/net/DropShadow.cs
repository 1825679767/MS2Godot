using System.Collections.Generic;
using Godot;

namespace Ms2Godot.Net;

/// <summary>
/// The simple shadows of a field's dropped items, drawn together: one MultiMesh whose instances are the squares, so a pile of
/// drops costs one draw call instead of one a drop. A freed square's instance is used again by the next drop. The culling box
/// only grows while shadows are left, by <see cref="Room"/> more than needed, so bobbing drops do not write it.
/// </summary>
sealed class DropShadows
{
    const int FirstRoom = 32;
    const float Room = 200f;

    readonly MultiMeshInstance3D node;
    readonly MultiMesh mesh;
    readonly List<DropShadow> slots = new();   // by instance; null for a free one
    readonly Stack<int> free = new();
    Aabb box;
    bool hasBox;

    /// <summary>The drops with a shadow now.</summary>
    public int Count => slots.Count - free.Count;

    /// <summary>The shadows of <paramref name="layer"/>, which stands at the origin.</summary>
    public DropShadows(Node3D layer)
    {
        mesh = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseCustomData = true, Mesh = BlobShadow.Square() };
        node = new MultiMeshInstance3D
        {
            Name = "DropShadows", Multimesh = mesh, Visible = false, MaterialOverride = BlobShadow.NewInstancedMaterial(),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        layer.AddChild(node);
    }

    /// <summary>A shadow on the ground at <paramref name="point"/>, not shown before its first <see cref="DropShadow.Follow"/>.</summary>
    public DropShadow Add(Vector3 point, Vector3 normal, float size, float lift)
    {
        if (!free.TryPop(out int slot)) { slot = slots.Count; slots.Add(null); }
        var s = slots[slot] = new DropShadow(this, slot, point, normal, size, lift);
        if (slot >= mesh.InstanceCount)
        {
            mesh.InstanceCount = Mathf.Max(FirstRoom, slots.Count * 2);   // empties every instance
            foreach (var other in slots) if (other != s) other?.Write();
        }
        if (Count == 1) node.Visible = true;
        mesh.VisibleInstanceCount = slots.Count;
        s.Write();
        return s;
    }

    internal void Remove(DropShadow s)
    {
        if (!GodotObject.IsInstanceValid(node) || s.Slot >= slots.Count || slots[s.Slot] != s) return;
        slots[s.Slot] = null;
        free.Push(s.Slot);
        Hide(s.Slot);
        if (Count > 0) return;
        slots.Clear(); free.Clear();
        node.Visible = hasBox = false;
    }

    internal void Place(int slot, in Transform3D at)
    {
        mesh.SetInstanceTransform(slot, at);
        if (hasBox && box.HasPoint(at.Origin)) return;
        var room = new Aabb(at.Origin, Vector3.Zero).Grow(Room);
        mesh.CustomAabb = box = hasBox ? box.Merge(room) : room;
        hasBox = true;
    }

    internal void Hide(int slot) => mesh.SetInstanceTransform(slot, DropShadow.Nothing);

    internal void Shade(int slot, float strength) => mesh.SetInstanceCustomData(slot, new Color(strength, 0, 0, 0));

    /// <summary>What is drawn, for the tests: reading an instance back waits on the render thread.</summary>
    internal MultiMesh Mesh => mesh;
    internal Aabb Box => box;
}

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
    /// <summary>A square without a size: nothing is drawn.</summary>
    internal static readonly Transform3D Nothing = new(new Basis(Vector3.Zero, Vector3.Zero, Vector3.Zero), Vector3.Zero);

    readonly DropShadows all;
    internal readonly int Slot;
    readonly Vector3 point, normal;
    readonly float size, lift;
    Transform3D laid = Nothing;
    Vector3 at = new(float.NaN, 0, 0);
    float strength;
    bool shown;

    internal DropShadow(DropShadows all, int slot, Vector3 point, Vector3 normal, float size, float lift)
    {
        this.all = all; Slot = slot; this.point = point; this.normal = normal.Normalized(); this.size = size; this.lift = lift;
    }

    /// <summary>Under the drop at <paramref name="drop"/> (engine space); writes only after a move of a unit, and the strength only when
    /// a shade changes. Allocates nothing.</summary>
    public void Follow(Vector3 drop, bool visible)
    {
        bool show = visible && !shown;
        if (visible != shown) { shown = visible; if (!visible) all.Hide(Slot); }
        if (!visible) return;
        if (drop.DistanceSquaredTo(at) < 1f) { if (show) all.Place(Slot, laid); return; }
        at = drop;
        float height = normal.Y > 0.01f ? drop.Y - (point.Y - (normal.X * (drop.X - point.X) + normal.Z * (drop.Z - point.Z)) / normal.Y) : drop.Y - point.Y;
        float fade = BlobShadow.FadeAt(height);
        laid = BlobShadow.Laid(new Vector3(drop.X, drop.Y - height, drop.Z), normal, size * fade, lift);
        all.Place(Slot, laid);
        float now = BlobShadow.Strength * fade;
        if (Math.Abs(now - strength) < 1f / 255f) return;
        strength = now;
        all.Shade(Slot, now);
    }

    /// <summary>The whole instance again (a new or an emptied one).</summary>
    internal void Write()
    {
        if (shown) all.Place(Slot, laid);
        else all.Hide(Slot);
        all.Shade(Slot, strength);
    }

    public void Free() => all.Remove(this);

    /// <summary>The square's place, side and strength, for the tests.</summary>
    internal (Vector3 At, float Side, float Strength, bool Shown) State => (laid.Origin, laid.Basis.Column0.Length(), strength, shown);
}

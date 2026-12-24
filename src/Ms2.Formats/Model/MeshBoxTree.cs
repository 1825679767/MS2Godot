using System.Numerics;

namespace Ms2.Formats.Model;

/// <summary>
/// The engine's tree of turned boxes over a mesh's triangles (NiOBBNode.cpp:26-374, NiOBBLeaf.cpp:25-107), in the client's
/// single precision. Two meshes touch when the walk down both trees reaches two leaves whose boxes touch
/// (NiOBBNode::TestCollision :452-531, NiOBBLeaf::TestCollision :478-513): a leaf is the flat rectangle around one triangle,
/// and the triangles themselves are never compared. A leaf's rectangle can stand out of the box above it, so which leaves
/// are reached depends on how the tree was split; the tree is therefore built as the engine builds it.
/// Built once per mesh, in the mesh's own space; a test places the boxes it looks at.
/// </summary>
public sealed class MeshBoxTree
{
    readonly struct Box
    {
        public readonly Vector3 C, X, Y, Z, E;
        public Box(Vector3 c, Vector3 x, Vector3 y, Vector3 z, Vector3 e) { C = c; X = x; Y = y; Z = z; E = e; }
    }

    // children by index, -1 for a leaf
    readonly List<(Box Box, int Left, int Right)> nodes = new();

    /// <summary>Null for a mesh without a triangle. Triangles that name a vertex twice are left out (ConstructOBBRoot).</summary>
    public static MeshBoxTree Of(float[] p, int[] t)
    {
        var used = new List<int>(t.Length);
        for (int i = 0; i + 2 < t.Length; i += 3)
            if (t[i] != t[i + 1] && t[i] != t[i + 2] && t[i + 1] != t[i + 2]) { used.Add(t[i]); used.Add(t[i + 1]); used.Add(t[i + 2]); }
        int n = used.Count / 3;
        if (n == 0) return null;
        var b = new Builder(p, used.ToArray());
        if (n == 1) b.Leaf(0); else b.Node(0, n - 1, b.Order, new int[n]);
        return b.Tree;
    }

    sealed class Builder
    {
        public readonly MeshBoxTree Tree = new();
        public readonly int[] Order;
        readonly Vector3[] corners;      // three per triangle
        readonly Vector3[] middle;
        readonly float[] area;

        public Builder(float[] p, int[] t)
        {
            corners = Array.ConvertAll(t, i => new Vector3(p[i * 3], p[i * 3 + 1], p[i * 3 + 2]));
            int n = t.Length / 3;
            middle = new Vector3[n]; area = new float[n]; Order = new int[n];
            for (int i = 0; i < n; i++)
            {
                Vector3 a = corners[i * 3], b = corners[i * 3 + 1], c = corners[i * 3 + 2];
                area[i] = 0.5f * Vector3.Cross(b - a, c - a).Length();
                middle[i] = (a + b + c) / 3f;
                Order[i] = i;
            }
        }

        int Add(Box b) { Tree.nodes.Add((b, -1, -1)); return Tree.nodes.Count - 1; }

        public int Leaf(int t)
        {
            Vector3 a = corners[t * 3], b = corners[t * 3 + 1], c = corners[t * 3 + 2];
            var x = Unit(b - a);
            var y = c - a;
            y = Unit(y - Vector3.Dot(x, y) * x);
            Span<int> one = stackalloc int[1] { t };
            return Add(Around(middle[t], x, y, Vector3.Cross(x, y), one));
        }

        /// <summary>The triangles <paramref name="from"/>[i0..i1]; <paramref name="to"/> takes their order for the children,
        /// and the two lists change places at each level.</summary>
        public int Node(int i0, int i1, int[] from, int[] to)
        {
            var box = Fit(from.AsSpan(i0, i1 - i0 + 1));
            int at = Add(box);
            var (j0, j1) = Divide(box, i0, i1, from, to);
            int left = i0 < j0 ? Node(i0, j0, to, from) : Leaf(to[i0]);
            int right = j1 < i1 ? Node(j1, i1, to, from) : Leaf(to[i1]);
            Tree.nodes[at] = (box, left, right);
            return at;
        }

        /// <summary>The axes are those of the triangles' covariance, weighted by area.</summary>
        Box Fit(ReadOnlySpan<int> tris)
        {
            Vector3 sum = default;
            float total = 0, xx = 0, xy = 0, xz = 0, yy = 0, yz = 0, zz = 0;
            foreach (int t in tris)
            {
                Vector3 p = corners[t * 3], q = corners[t * 3 + 1], r = corners[t * 3 + 2], m = middle[t];
                float w = area[t];
                total += w;
                sum += w * m;
                xx += w * (m.X * m.X + p.X * p.X + q.X * q.X + r.X * r.X);
                xy += w * (m.X * m.Y + p.X * p.Y + q.X * q.Y + r.X * r.Y);
                xz += w * (m.X * m.Z + p.X * p.Z + q.X * q.Z + r.X * r.Z);
                yy += w * (m.Y * m.Y + p.Y * p.Y + q.Y * q.Y + r.Y * r.Y);
                yz += w * (m.Y * m.Z + p.Y * p.Z + q.Y * q.Z + r.Y * r.Z);
                zz += w * (m.Z * m.Z + p.Z * p.Z + q.Z * q.Z + r.Z * r.Z);
            }
            float one = 1 / total, s = 0.25f * one;
            var c = one * sum;
            var k = new float[3, 3];
            k[0, 0] = xx * s - c.X * c.X; k[1, 1] = yy * s - c.Y * c.Y; k[2, 2] = zz * s - c.Z * c.Z;
            k[0, 1] = k[1, 0] = xy * s - c.X * c.Y;
            k[0, 2] = k[2, 0] = xz * s - c.X * c.Z;
            k[1, 2] = k[2, 1] = yz * s - c.Y * c.Z;
            var a = MeshBox.EigenVectors(k);
            return Around(c, new(a[0, 0], a[0, 1], a[0, 2]), new(a[1, 0], a[1, 1], a[1, 2]), new(a[2, 0], a[2, 1], a[2, 2]), tris);
        }

        Box Around(Vector3 c, Vector3 x, Vector3 y, Vector3 z, ReadOnlySpan<int> tris)
        {
            Vector3 lo = default, hi = default;
            foreach (int t in tris)
                for (int i = 0; i < 3; i++)
                {
                    var d = corners[t * 3 + i] - c;
                    var q = new Vector3(Vector3.Dot(x, d), Vector3.Dot(y, d), Vector3.Dot(z, d));
                    if (q.X < lo.X) lo.X = q.X; else if (q.X > hi.X) hi.X = q.X;
                    if (q.Y < lo.Y) lo.Y = q.Y; else if (q.Y > hi.Y) hi.Y = q.Y;
                    if (q.Z < lo.Z) lo.Z = q.Z; else if (q.Z > hi.Z) hi.Z = q.Z;
                }
            var mid = 0.5f * (hi + lo);
            return new Box(c + (x * mid.X + y * mid.Y + z * mid.Z), x, y, z, 0.5f * (hi - lo));
        }

        /// <summary>By the side of the box's middle the triangle's middle is on, along the first axis that parts them; when none
        /// does, by halves.</summary>
        (int, int) Divide(in Box box, int i0, int i1, int[] from, int[] to)
        {
            int half = (i0 + i1) / 2;
            for (int axis = 0; axis < 3; axis++)
            {
                var n = axis == 0 ? box.X : axis == 1 ? box.Y : box.Z;
                int j0 = i0 - 1, j1 = i1 + 1;
                for (int i = i0; i <= i1; i++)
                {
                    float d = Vector3.Dot(n, middle[from[i]] - box.C);
                    if (d > 0 || !(d < 0) && i <= half) to[++j0] = from[i]; else to[--j1] = from[i];
                }
                if (j0 >= i0 && j1 <= i1) return (j0, j1);
            }
            Array.Copy(from, i0, to, i0, i1 - i0 + 1);
            return (half, half + 1);
        }

        static Vector3 Unit(Vector3 v)
        {
            float l = v.Length();
            return l > 1e-06f ? v * (1 / l) : Vector3.Zero;
        }
    }

    /// <summary>A tree at a place in the world; the boxes that are asked for are placed once.</summary>
    public sealed class Placed
    {
        readonly MeshBoxTree tree;
        readonly Xform world;
        readonly Box[] boxes;
        readonly bool[] done;

        public Placed(MeshBoxTree tree, Xform world)
        {
            this.tree = tree; this.world = world;
            boxes = new Box[tree.nodes.Count]; done = new bool[boxes.Length];
        }

        public bool Touches(Placed other) => Walk(this, 0, other, 0);

        /// <summary>Two inner nodes go down together; a leaf waits for the other side.</summary>
        static bool Walk(Placed a, int i, Placed b, int j)
        {
            if (!Meet(a.At(i), b.At(j))) return false;
            var (_, al, ar) = a.tree.nodes[i];
            var (_, bl, br) = b.tree.nodes[j];
            if (al < 0) return bl < 0 || Walk(a, i, b, bl) || Walk(a, i, b, br);
            if (bl < 0) return Walk(a, al, b, j) || Walk(a, ar, b, j);
            return Walk(a, al, b, bl) || Walk(a, al, b, br) || Walk(a, ar, b, bl) || Walk(a, ar, b, br);
        }

        ref readonly Box At(int i)
        {
            if (!done[i])
            {
                var b = tree.nodes[i].Box;
                var c = world.Apply(new Vec3(b.C.X, b.C.Y, b.C.Z));
                boxes[i] = new Box(new Vector3((float)c.X, (float)c.Y, (float)c.Z), Turn(b.X), Turn(b.Y), Turn(b.Z), (float)world.S * b.E);
                done[i] = true;
            }
            return ref boxes[i];
        }

        Vector3 Turn(Vector3 v) => new(
            (float)(world.R[0] * v.X + world.R[1] * v.Y + world.R[2] * v.Z),
            (float)(world.R[3] * v.X + world.R[4] * v.Y + world.R[5] * v.Z),
            (float)(world.R[6] * v.X + world.R[7] * v.Y + world.R[8] * v.Z));

        /// <summary>NiOBBox::TestIntersection (NiOBBox.cpp:43-375) of boxes that stand still: fifteen axes, apart only when
        /// strictly apart. A box without a size or direction (a needle triangle) is parted by none of its own axes.</summary>
        static bool Meet(in Box a, in Box b)
        {
            Span<float> c = stackalloc float[9], d = stackalloc float[3];
            var v = b.C - a.C;
            for (int i = 0; i < 3; i++)
            {
                var n = i == 0 ? a.X : i == 1 ? a.Y : a.Z;
                c[i * 3] = Vector3.Dot(n, b.X); c[i * 3 + 1] = Vector3.Dot(n, b.Y); c[i * 3 + 2] = Vector3.Dot(n, b.Z);
                d[i] = Vector3.Dot(n, v);
                if (MathF.Abs(d[i]) > a.E[i] + (b.E.X * MathF.Abs(c[i * 3]) + b.E.Y * MathF.Abs(c[i * 3 + 1]) + b.E.Z * MathF.Abs(c[i * 3 + 2]))) return false;
            }
            for (int j = 0; j < 3; j++)
            {
                float u = Vector3.Dot(j == 0 ? b.X : j == 1 ? b.Y : b.Z, v);
                if (MathF.Abs(u) > a.E.X * MathF.Abs(c[j]) + a.E.Y * MathF.Abs(c[3 + j]) + a.E.Z * MathF.Abs(c[6 + j]) + b.E[j]) return false;
            }
            for (int i = 0; i < 3; i++)
            {
                int i1 = (i + 1) % 3, i2 = (i + 2) % 3;
                for (int j = 0; j < 3; j++)
                {
                    int j1 = (j + 1) % 3, j2 = (j + 2) % 3;
                    float r = a.E[i1] * MathF.Abs(c[i2 * 3 + j]) + a.E[i2] * MathF.Abs(c[i1 * 3 + j])
                        + (b.E[j1] * MathF.Abs(c[i * 3 + j2]) + b.E[j2] * MathF.Abs(c[i * 3 + j1]));
                    if (MathF.Abs(d[i2] * c[i1 * 3 + j] - d[i1] * c[i2 * 3 + j]) > r) return false;
                }
            }
            return true;
        }
    }
}

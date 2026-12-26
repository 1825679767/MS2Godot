namespace Ms2.Formats.Model;

/// <summary>
/// The bones a skinned mesh's vertices move with, and its joint slots renumbered into that list.
/// <list type="bullet">
/// <item><see cref="Used"/>: every bone a vertex has a nonzero weight on, ascending.</item>
/// <item><see cref="Compact"/>: per joint slot (4 per vertex, as <see cref="ModelMesh.Joints"/>), the slot's bone as an index into
/// <see cref="Used"/>. A slot whose weight is zero points at a used bone (its own when it has one, else the first). Its weight
/// still adds nothing.</item>
/// </list>
/// A skin built over <see cref="Used"/> only (one bind per used bone, in this order) moves every vertex exactly as a skin
/// with a bind for every bone of the model. The matrices a vertex sums are the same ones, under other indices, and its
/// weights are unchanged. Bones no vertex is weighted to then get no per-frame bind matrix.
/// A mesh with no nonzero weight keeps one bind (its first slot's bone), so it is still skinned. Without joints or weights
/// there is no map (null): such a mesh keeps a bind for every bone.
/// </summary>
public sealed class SkinJointMap
{
    public readonly int[] Used;
    /// <summary>Per bone of the model up to the last one a slot names: its place in <see cref="Used"/>, -1 for one with no weight.</summary>
    public readonly int[] At;
    public int[] Compact => compact ??= CompactOf(geometry);
    int[] compact;
    readonly MeshGeometry geometry;

    SkinJointMap(int[] used, int[] at, int[] compact, MeshGeometry geometry = null) { Used = used; At = at; this.compact = compact; this.geometry = geometry; }

    /// <summary>The map of a mesh whose arrays its reader holds; <see cref="Compact"/> is made when asked for.</summary>
    public static SkinJointMap Of(MeshGeometry g)
    {
        if (!g.Has(MeshArray.Joints) || !g.Has(MeshArray.Weights)) return null;
        var marks = new byte[ushort.MaxValue + 1];
        g.Joints(marks);
        int max = Array.LastIndexOf(marks, (byte)1);
        var at = new int[max + 1];
        var used = new List<int>();
        for (int b = 0; b <= max; b++)
        {
            at[b] = marks[b] != 0 ? used.Count : -1;
            if (marks[b] != 0) used.Add(b);
        }
        return new SkinJointMap(used.ToArray(), at, null, g);
    }

    int[] CompactOf(MeshGeometry g)
    {
        var o = new int[g.Count(MeshArray.Joints)];
        g.Copy(MeshArray.Joints, o);
        for (int i = 0; i < o.Length; i++) o[i] = o[i] >= 0 && o[i] < At.Length && At[o[i]] >= 0 ? At[o[i]] : 0;
        return o;
    }

    public static SkinJointMap Of(int[] joints, float[] weights)
    {
        if (joints == null || weights == null) return null;
        int max = -1;
        for (int i = 0; i < joints.Length; i++) if (joints[i] > max) max = joints[i];
        var at = new int[max + 1];
        System.Array.Fill(at, -1);
        int n = Math.Min(joints.Length, weights.Length);
        for (int i = 0; i < n; i++) if (weights[i] != 0 && joints[i] >= 0) at[joints[i]] = 0;
        int count = 0;
        for (int b = 0; b < at.Length; b++) if (at[b] == 0) count++;
        if (count == 0 && joints.Length > 0 && joints[0] >= 0) { at[joints[0]] = 0; count = 1; }
        var used = new int[count];
        for (int b = 0, k = 0; b < at.Length; b++) if (at[b] == 0) { used[k] = b; at[b] = k++; }
        var compact = new int[joints.Length];
        for (int i = 0; i < joints.Length; i++) compact[i] = joints[i] >= 0 && at[joints[i]] >= 0 ? at[joints[i]] : 0;
        return new SkinJointMap(used, at, compact);
    }
}

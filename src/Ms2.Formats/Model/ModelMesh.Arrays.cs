namespace Ms2.Formats.Model;

public sealed partial class ModelMesh
{
    /// <summary>The arrays as an outside reader holds them (<see cref="ModelData.MeshReader"/>), while none was given another
    /// value; null for a mesh read here. The array properties below copy out of it what is asked for, once.</summary>
    public MeshGeometry Geometry { get; internal set; }

    float[] positions, normals, tangents, binormals, uvs, uvs1, uvs2, uvs3, colors, weights;
    int[] joints, indices;

    /// <summary>xyz per vertex, skin space (scene root) for skinned meshes.</summary>
    public float[] Positions { get => positions ?? Out(ref positions, MeshArray.Position); set { Own(); positions = value; } }
    /// <summary>xyz per vertex, or null.</summary>
    public float[] Normals { get => normals ?? Out(ref normals, MeshArray.Normal); set { Own(); normals = value; } }
    /// <summary>xyz per vertex (normal-map tangent frame), or null.</summary>
    public float[] Tangents { get => tangents ?? Out(ref tangents, MeshArray.Tangent); set { Own(); tangents = value; } }
    /// <summary>As <see cref="Tangents"/>.</summary>
    public float[] Binormals { get => binormals ?? Out(ref binormals, MeshArray.Binormal); set { Own(); binormals = value; } }
    /// <summary>uv per vertex, or null.</summary>
    public float[] Uvs { get => uvs ?? Out(ref uvs, MeshArray.Uv0); set { Own(); uvs = value; } }
    /// <summary>The second uv set (TEXCOORD1), or null.</summary>
    public float[] Uvs1 { get => uvs1 ?? Out(ref uvs1, MeshArray.Uv1); set { Own(); uvs1 = value; } }
    /// <summary>The third uv set (TEXCOORD2), or null.</summary>
    public float[] Uvs2 { get => uvs2 ?? Out(ref uvs2, MeshArray.Uv2); set { Own(); uvs2 = value; } }
    /// <summary>The fourth uv set (TEXCOORD3), or null.</summary>
    public float[] Uvs3 { get => uvs3 ?? Out(ref uvs3, MeshArray.Uv3); set { Own(); uvs3 = value; } }
    /// <summary>rgba 0..1 per vertex, or null.</summary>
    public float[] Colors { get => colors ?? Out(ref colors, MeshArray.Color); set { Own(); colors = value; } }
    /// <summary>4 bone indices per vertex (into ModelData.Bones), skinned only.</summary>
    public int[] Joints { get => joints ?? Out(ref joints, MeshArray.Joints); set { Own(); joints = value; } }
    /// <summary>4 weights per vertex, sum 1, skinned only.</summary>
    public float[] Weights { get => weights ?? Out(ref weights, MeshArray.Weights); set { Own(); weights = value; } }
    /// <summary>Triangle list, file winding; a line mesh (<see cref="Lines"/>): one pair per line.</summary>
    public int[] Indices { get => indices ?? Out(ref indices, MeshArray.Index); set { Own(); indices = value; } }

    // what a question alone needs, with no array copied
    public bool HasTangents => Geometry?.Has(MeshArray.Tangent) ?? tangents != null;
    public bool HasNormals => Geometry?.Has(MeshArray.Normal) ?? normals != null;
    public bool HasUvs1 => Geometry?.Has(MeshArray.Uv1) ?? uvs1 != null;
    public bool HasColors => Geometry?.Has(MeshArray.Color) ?? colors != null;
    public int VertexCount => Geometry?.Vertices ?? (positions?.Length ?? 0) / 3;

    // two threads may ask at once: both copies are equal, the first one stays
    float[] Out(ref float[] field, MeshArray part)
    {
        if (Geometry is not { } g || g.Count(part) is not (> 0 and var n)) return field;
        var a = new float[n];
        g.Copy(part, a);
        return Interlocked.CompareExchange(ref field, a, null) ?? a;
    }

    int[] Out(ref int[] field, MeshArray part)
    {
        if (Geometry is not { } g || g.Count(part) is not (> 0 and var n)) return field;
        var a = new int[n];
        g.Copy(part, a);
        return Interlocked.CompareExchange(ref field, a, null) ?? a;
    }

    /// <summary>Takes every array out of <see cref="Geometry"/> and lets go of it: the mesh is about to differ from it.</summary>
    public void Own()
    {
        if (Geometry == null) return;
        _ = (Positions, Normals, Tangents, Binormals, Uvs, Uvs1, Uvs2);
        _ = (Uvs3, Colors, Joints, Weights, Indices);
        Geometry = null;
    }
}

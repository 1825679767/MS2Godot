namespace Ms2.Formats.Model;

/// <summary>The arrays of a <see cref="ModelMesh"/> a reader outside this library can hold (<see cref="MeshGeometry"/>).</summary>
public enum MeshArray { Position, Normal, Tangent, Binormal, Uv0, Uv1, Uv2, Uv3, Color, Weights, Joints, Index }

/// <summary>
/// A mesh's vertex, skin and index arrays held by the reader that took them from the file (<see cref="IMeshReader"/>). The
/// <see cref="ModelMesh"/> copies one out when something asks for it; a mesh only drawn never does. The values are those
/// <see cref="ModelData.Load"/> itself makes of the same block.
/// </summary>
public abstract class MeshGeometry
{
    public int Vertices { get; protected init; }
    /// <summary>The elements (floats or ints) of a part, 0 when the mesh has none.</summary>
    public abstract int Count(MeshArray part);
    public abstract void Copy(MeshArray part, Span<float> to);
    public abstract void Copy(MeshArray part, Span<int> to);
    /// <summary>Marks the joints a vertex has a weight on (<see cref="SkinJointMap"/>).</summary>
    public abstract void Joints(Span<byte> used);

    public bool Has(MeshArray part) => Count(part) > 0;
}

/// <summary>A reader of nif geometry straight from a file's bytes, in place of <see cref="ModelData.Load"/>'s own
/// (<see cref="ModelData.MeshReader"/>). Any thread.</summary>
public interface IMeshReader
{
    /// <summary>The file's meshes, null when the reader does not take the file.</summary>
    IMeshFile Open(byte[] nif);
}

public interface IMeshFile : IDisposable
{
    /// <summary>The NiMesh <paramref name="block"/>; null when the reader refuses it (it is then read here).</summary>
    /// <param name="joints">skinned: the bone each of the skin's bones is in the model, -1 for one it does not have</param>
    /// <param name="toRoot">skinned: what takes the vertices to the scene root, null when they are there</param>
    /// <param name="empty">no face is left (<see cref="ModelData.DropInvalidVertices"/>)</param>
    /// <param name="shared">submeshes share vertices under different bone palettes</param>
    MeshGeometry Read(int block, bool skinned, int[] joints, Xform? toRoot, out bool empty, out bool shared);
}

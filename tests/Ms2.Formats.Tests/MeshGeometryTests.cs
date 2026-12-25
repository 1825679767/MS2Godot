using System;
using System.Linq;
using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>A mesh whose arrays an outside reader holds (ModelMesh.Geometry): they are copied out when asked for, once, and a mesh
/// given another array lets go of the reader's.</summary>
public class MeshGeometryTests
{
    sealed class Fake : MeshGeometry
    {
        public int Copies;
        public readonly float[] Pos = { 0, 0, 0, 1, 0, 0, 0, 1, 0 }, W = { 1, 0, 0, 0, 0.5f, 0.5f, 0, 0, 1, 0, 0, 0 };
        public readonly int[] J = { 7, 0, 0, 0, 7, 3, 0, 0, 3, 0, 0, 0 }, Ix = { 0, 1, 2 };
        public Fake() => Vertices = 3;
        public override int Count(MeshArray part) => part switch { MeshArray.Position => 9, MeshArray.Weights => 12, MeshArray.Joints => 12, MeshArray.Index => 3, _ => 0 };
        public override void Copy(MeshArray part, Span<float> to) { Copies++; (part == MeshArray.Position ? Pos : W).CopyTo(to); }
        public override void Copy(MeshArray part, Span<int> to) { Copies++; (part == MeshArray.Joints ? J : Ix).CopyTo(to); }
        public override void Joints(Span<byte> used) { for (int i = 0; i < J.Length; i++) if (W[i] != 0) used[J[i]] = 1; }
    }

    [Test]
    public void AnArrayIsCopiedOutOnceWhenAskedFor()
    {
        var g = new Fake();
        var m = new ModelMesh { Skinned = true, Geometry = g };
        Assert.That((m.VertexCount, m.HasNormals, m.HasColors, m.HasTangents, m.HasUvs1), Is.EqualTo((3, false, false, false, false)));
        Assert.That(g.Copies, Is.Zero, "a question copies nothing");
        var p = m.Positions;
        Assert.That(p, Is.EqualTo(g.Pos));
        Assert.That(m.Positions, Is.SameAs(p));
        Assert.That(g.Copies, Is.EqualTo(1));
        Assert.That((m.Normals, m.Uvs, m.Colors), Is.EqualTo(((float[]) null, (float[]) null, (float[]) null)));
    }

    [Test]
    public void AMeshGivenAnotherArrayKeepsTheRestAndLetsGoOfTheReaders()
    {
        var g = new Fake();
        var m = new ModelMesh { Geometry = g };
        m.Indices = new[] { 2, 1, 0 };
        Assert.That(m.Geometry, Is.Null);
        Assert.That(m.Positions, Is.EqualTo(g.Pos));
        Assert.That(m.Weights, Is.EqualTo(g.W));
        Assert.That(m.Indices, Is.EqualTo(new[] { 2, 1, 0 }));
        Assert.That(m.VertexCount, Is.EqualTo(3));
    }

    [Test]
    public void TheSkinsBonesAreThoseOfTheArrays()
    {
        var g = new Fake();
        SkinJointMap held = SkinJointMap.Of(g), own = SkinJointMap.Of(g.J, g.W);
        Assert.That(g.Copies, Is.Zero, "the used bones need no array");
        Assert.That(held.Used, Is.EqualTo(own.Used));
        Assert.That(held.At, Is.EqualTo(own.At));
        Assert.That(held.Compact, Is.EqualTo(own.Compact));
    }

    [Test]
    public void ABinaryArrayStaysInTheFile()
    {
        var file = Enumerable.Range(0, 10).Select(i => (byte) i).ToArray();
        var s = new NifStruct { ["Data"] = new RawBytes(file, 3, 4), ["None"] = new RawBytes(file, 10, 0) };
        Assert.That(s.ByteSpan("Data").ToArray(), Is.EqualTo(new byte[] { 3, 4, 5, 6 }));
        Assert.That(s.Bytes("Data"), Is.EqualTo(new byte[] { 3, 4, 5, 6 }));
        Assert.That(s.Bytes("None"), Is.Empty);
        Assert.That(() => new RawBytes(file, 8, 4), Throws.InstanceOf<ArgumentException>(), "past the end of the file");
    }
}

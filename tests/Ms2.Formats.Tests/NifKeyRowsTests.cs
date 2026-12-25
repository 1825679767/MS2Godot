using System.Buffers.Binary;
using Ms2.Formats.Nif;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// The animation keys of a nif stay in the file's bytes until somebody asks for them. An item's model keeps the whole animation it was
/// exported with, and as objects one of them made 32 MB out of a file of 1.3 MB.
/// </summary>
public class NifKeyRowsTests
{
    static byte[] Bytes(uint count, uint type, int floats)
    {
        var b = new byte[8 + floats * 4];
        BinaryPrimitives.WriteUInt32LittleEndian(b, count);
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(4), type);
        for (int i = 0; i < floats; i++) BinaryPrimitives.WriteSingleLittleEndian(b.AsSpan(8 + i * 4), i * 0.25f - 3);
        return b;
    }

    /// <summary>Every kind of key group: linear, quadratic, TBC and constant keys of one number, a vector and a colour.</summary>
    [Test]
    public void TheKeysAreTheOnesReadOneByOne([Values("float", "Vector3", "Color4")] string of, [Values(1, 2, 3, 5)] int type)
    {
        var spec = new NifSpec(NifEnv.NifXml());
        int dim = of switch { "float" => 1, "Vector3" => 3, _ => 4 }, width = 1 + dim * (type == 2 ? 3 : 1) + (type == 3 ? 3 : 0);
        const int count = 7;
        var b = Bytes(count, (uint)type, count * width + 1);
        var r = new NifReader(spec, b, 0);
        var g = r.Struct("KeyGroup", of, null, null);
        Assert.That(r.Pos, Is.EqualTo(8 + count * width * 4), "the reader goes on behind the last key");
        Assert.That(g["Keys"], Is.InstanceOf<KeyRows>());
        var rows = (KeyRows)g["Keys"];
        Assert.That((rows.Count, rows.Width), Is.EqualTo((count, width)));

        var one = new NifReader(spec, b, 8);
        var keys = g.Structs("Keys");
        Assert.That(keys, Has.Length.EqualTo(count));
        for (int i = 0; i < count; i++)
        {
            var want = one.Struct("Key", of, new Dictionary<string, double> { ["ARG"] = type }, null);
            Assert.That(Flat(keys[i]), Is.EqualTo(Flat(want)), "key " + i);
            for (int k = 0; k < width; k++) Assert.That(rows.At(i, k), Is.EqualTo((i * width + k) * 0.25f - 3));
        }
    }

    [Test]
    public void AGroupCutShortIsRefused()
    {
        var spec = new NifSpec(NifEnv.NifXml());
        Assert.That(() => new NifReader(spec, Bytes(7, 1, 7 * 4 - 1), 0).Struct("KeyGroup", "Vector3", null, null), Throws.Exception);
        // a count whose bytes are more than an int holds is refused the same way: the callers catch that, not an overflow
        Assert.That(() => new NifReader(spec, Bytes(0x3fffffff, 1, 7 * 4), 0).Struct("KeyGroup", "Vector3", null, null), Throws.InstanceOf<System.ArgumentException>());
    }

    [Test]
    public void ManyKeysMakeNoGarbage()
    {
        var spec = new NifSpec(NifEnv.NifXml());
        const int count = 20000;
        var b = Bytes(count, 1, count * 4);
        Assert.That(Alloc.Least(() => new NifReader(spec, b, 0).Struct("KeyGroup", "Vector3", null, null)), Is.LessThan(20_000));
    }

    static string Flat(NifStruct s) => s.Type + "(" + string.Join(", ", s.Select(p => p.Key + "=" + (p.Value is NifStruct t ? Flat(t) : p.Value))) + ")";
}

using System.Buffers.Binary;
using System.Text;
using Ms2.Formats.Pack;
using Ms2.Formats.Text;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>The direct readers over a small archive of the test's own with bytes of an entry or of the list changed.</summary>
public class DamagedDataTests
{
    static string Rows(int n) => "<ms2>" + string.Concat(Enumerable.Range(1, n).Select(i => $"<row id=\"{i}\" v=\"{i * 7919 % 1009}\"/>")) + "</ms2>";

    [Test]
    public void TheSmallArchiveReadsAsTheClients()
    {
        using var pack = new SmallPack(("a.xml", Rows(80)), ("Folder\\b.xml", "<ms2><row id=\"5\"/></ms2>"));
        var direct = ArchiveList.Read(pack.List);
        Assert.That(direct, Is.Not.Null);
        using (var reader = new Maple2.File.IO.M2dReader(pack.Body))
            Assert.That(direct.Select(e => e.ToString()), Is.EqualTo(PackIndex.FromReader(reader).Select(e => e.ToString())));
        using var packs = pack.Open();
        Assert.That(packs.List("Xml"), Is.EqualTo(new[] { "a.xml", "Folder/b.xml" }));
        Assert.That(Encoding.UTF8.GetString(packs.Read("Xml", "a.xml")), Is.EqualTo(Rows(80)));
    }

    /// <summary>Whatever byte of an entry changes, the read either gives a document or fails with what <see cref="TableXml.Unreadable"/> names.</summary>
    [Test]
    public void ADamagedEntryFailsAsAnUnreadableFile()
    {
        int failed = 0;
        for (int seed = 0; seed < 120; seed++)
        {
            var r = new Random(seed);
            using var pack = new SmallPack(("a.xml", Rows(80)));
            pack.Damage("a.xml", m => m.Span[r.Next(m.Length)] = (byte)(seed % 2 == 0 ? "ABCDEFGHabcdefgh0123"[r.Next(20)] : r.Next(256)));
            using var packs = pack.Open();
            try { using var t = TableXml.Read(packs, "Xml", "a.xml"); }
            catch (Exception e) when (TableXml.Unreadable(e)) { failed++; }
        }
        Assert.That(failed, Is.GreaterThan(90));
    }

    /// <summary>A list whose header names a length its block can not inflate to is refused before a buffer of that length is made.</summary>
    [TestCase(20)]
    [TestCase(0x34)]
    public void AListLengthThatCanNotBeTakesNoMemory(int field)
    {
        using var pack = new SmallPack(("a.xml", Rows(80)));
        pack.DamageList(m => BinaryPrimitives.WriteInt64LittleEndian(m.Span[(4 + field)..], 0x30 * 40_000_000L));
        ArchiveList.Read(pack.List);
        PackIndex.Entry[] read = null;
        long bytes = Alloc.Least(() => { read = ArchiveList.Read(pack.List); });
        Assert.That((read, bytes < 1 << 20), Is.EqualTo(((PackIndex.Entry[])null, true)), $"{bytes} bytes");
    }

    /// <summary>A list with changed bytes is a list, none, or fails as <see cref="PackIndex.Load"/> expects it to (the package's reader is asked then).</summary>
    [Test]
    public void ADamagedListIsRefused()
    {
        int refused = 0;
        for (int seed = 0; seed < 300; seed++)
        {
            var r = new Random(seed);
            using var pack = new SmallPack(("a.xml", Rows(80)), ("b.xml", "<ms2/>"));
            pack.DamageList(m => m.Span[4 + r.Next(seed % 2 == 0 ? 0x3c : m.Length - 4)] = (byte)r.Next(256));
            try { if (ArchiveList.Read(pack.List) == null) refused++; }
            catch (Exception e) when (e is IOException or InvalidDataException) { refused++; }
        }
        Assert.That(refused, Is.GreaterThan(150));
    }
}

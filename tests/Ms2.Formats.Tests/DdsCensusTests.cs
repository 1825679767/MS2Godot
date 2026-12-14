using System.Buffers.Binary;
using Ms2.Formats.Pack;
using Ms2.Formats.Pixels;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// The header against the data of every .dds of both sets, by kind: the format (a fourCC block format or uncompressed bits), a
/// size that is not a multiple of 4 or not a power of two, a cube or volume map, and the levels the header gives against the
/// levels the data holds (one, the full chain, fewer than the full chain, or data past the header's levels). A kind not in
/// <see cref="Kinds"/> fails, and so does a file joining the short chains, the extra data or the files that are not a DDS.
/// A short chain (<see cref="DdsMipChain"/>) loaded in Godot as an empty image: the taxi effect's crash on 02000146.
/// </summary>
[DataFixture]
public class DdsCensusTests
{
    /// <summary>Every kind of the two sets.</summary>
    static readonly HashSet<string> Kinds = new(StringComparer.Ordinal)
    {
        "full", "one", "npot one", "npot full", "unc32 one", "unc32 npot one", "unc32 notdiv4 one", "unc32 notdiv4 npot one",
        "unc32 full uncmips", "unc32 notdiv4 npot full uncmips", "short", "extra", "notdds",
    };

    /// <summary>The files whose header gives 1 &lt; levels &lt; the full chain, the data holding just those levels (3 each):
    /// DXT1, but 001_scythe_c DXT5. The same in both sets.</summary>
    static readonly string[] ShortChains =
    {
        "Resource/Model/Effect/textures/001_scythe_c.dds",
        "Resource/Model/Effect/textures/004_mob_mushboo_face_a.dds",
        "Resource/Model/Effect/textures/005_mob_baraha_body.dds",
        "Resource/Model/Textures/item_hair/002_m_hair_c.dds",
        "Resource/Model/Textures/item_hair/002_m_hair_n.dds",
        "Resource/Model/Textures/item_hair/002_m_hair_s.dds",
        "Resource/Model/Textures/npc_common/02020012_m_direbat_n.dds",
        "Resource/Model/Textures/npc_common/02020012_m_direbat_s.dds",
        "Resource/Model/Textures/npc_common/02020029_m_firerak.dds",
        "Resource/Model/Textures/npc_common/02020030_m_fapokrak.dds",
        "Resource/Model/Textures/npc_common/02020030_m_fapokrak_n.dds",
        "Resource/Model/Textures/npc_common/02020030_m_fapokrak_s.dds",
    };

    /// <summary>A header of one level over data of 7 (16x64 DXT1 down to 1x1): Godot reads the header's one level, as the
    /// client's NiDDSReader does.</summary>
    static readonly string[] Extra = { "Resource/Model/Effect/textures/fx_fire/fx_fire_a02.dds" };

    /// <summary>Named .dds, not a DDS file; no NIF names it.</summary>
    static readonly string[] NotDds = { "Resource/Model/Effect/textures/toyball_in_001_g.dds" };

    static int BlockBytes(uint fourCC) => fourCC switch
    {
        0x31545844 or 0x31495441 => 8,                                               // DXT1, ATI1
        0x32545844 or 0x33545844 or 0x34545844 or 0x35545844 or 0x32495441 => 16,    // DXT2..5, ATI2
        _ => 0,
    };

    /// <summary>The file's kind, the words in <see cref="Kinds"/>.</summary>
    static string Kind(byte[] d)
    {
        if (d.Length < 128 || d[0] != 'D' || d[1] != 'D' || d[2] != 'S' || d[3] != ' ') return "notdds";
        uint U(int at) => BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(at));
        uint flags = U(8), pff = U(80);
        int h = (int)U(12), w = (int)U(16), mips = (int)U(28);
        int n = (flags & 0x20000) != 0 && mips > 0 ? mips : 1;
        var k = new List<string>();
        bool cube = (U(112) & 0x200) != 0, volume = (U(112) & 0x200000) != 0 || (flags & 0x800000) != 0 && U(24) > 1;
        if (cube) k.Add("cube");
        if (volume) k.Add("volume");
        Func<int, int, long> size = null;
        if ((pff & 4) != 0)
        {
            int bb = BlockBytes(U(84));
            if (bb == 0) k.Add($"fourcc:{U(84):x}");
            else size = (x, y) => (long)Math.Max(1, (x + 3) / 4) * Math.Max(1, (y + 3) / 4) * bb;
        }
        else
        {
            int bits = (int)U(88);
            k.Add($"unc{bits}");
            size = (x, y) => (long)x * y * bits / 8;
        }
        if (w % 4 != 0 || h % 4 != 0) k.Add("notdiv4");
        if ((w & (w - 1)) != 0 || (h & (h - 1)) != 0) k.Add("npot");
        if (size != null && !cube && !volume)
        {
            int full = DdsMipChain.FullCount(w, h);
            long Chain(int levels)
            {
                long s = 0; int x = w, y = h;
                for (int i = 0; i < levels; i++) { s += size(x, y); x = Math.Max(1, x >> 1); y = Math.Max(1, y >> 1); }
                return s;
            }
            long data = d.Length - 128, need = Chain(Math.Min(n, full));
            if (n > full) k.Add("mips>full");
            if (data == need) k.Add(n == full ? "full" : n == 1 ? "one" : "short");
            else k.Add(data > need ? "extra" : "trunc");
            if ((pff & 4) == 0 && n > 1) k.Add("uncmips");
        }
        return string.Join(' ', k);
    }

    [Test, GameData]
    public void EveryDdsHeaderMatchesItsDataOrIsAKnownCase()
    {
        var dir = DataSets.Dir();
        using var packs = new PackSet(dir);
        var root = Path.GetFullPath(dir);
        var counts = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var shortChains = new List<string>();
        var extra = new List<string>();
        var notDds = new List<string>();
        var unknown = new List<string>();
        foreach (var m2d in Directory.EnumerateFiles(root, "*.m2d", SearchOption.AllDirectories))
        {
            var archive = Path.GetRelativePath(root, m2d)[..^4].Replace('\\', '/');
            foreach (var name in packs.List(archive).Where(n => n.EndsWith(".dds", StringComparison.OrdinalIgnoreCase)))
            {
                var path = $"{archive}/{name}";
                var d = packs.Read(archive, name);
                var kind = Kind(d);
                counts[kind] = counts.GetValueOrDefault(kind) + 1;
                if (kind == "short") shortChains.Add(path);
                else if (kind == "extra") extra.Add(path);
                else if (kind == "notdds") { notDds.Add(path); TestContext.Out.WriteLine($"{path}: {d.Length} bytes, {Convert.ToHexString(d.AsSpan(0, Math.Min(16, d.Length)))}"); }
                if (!Kinds.Contains(kind) && unknown.Count < 20) unknown.Add($"{path}: {kind}");
                Assert.That(DdsMipChain.IsShort(d), Is.EqualTo(kind == "short"), $"{path}: DdsMipChain.IsShort against the kind {kind}");
            }
        }
        TestContext.Out.WriteLine(string.Join("\n", counts.Select(c => $"{c.Value,7} {c.Key}")));
        Assert.That(counts.Values.Sum(), Is.GreaterThan(48000), "DDS files read");
        Assert.That(unknown, Is.Empty, "a header against data kind not seen before");
        Assert.That(shortChains, Is.EquivalentTo(ShortChains));
        Assert.That(extra, Is.EquivalentTo(Extra));
        Assert.That(notDds, Is.EquivalentTo(NotDds));
    }

    /// <summary>Each short chain completed: the header gives the full chain, the file's own levels are kept byte for byte, the
    /// size is that of the full chain, and each made level is the last kept one box-filtered down (within the block format's
    /// error) and not empty.</summary>
    [Test, GameData]
    public void EveryShortChainCompletesToTheFullChain()
    {
        using var packs = new PackSet(DataSets.Dir());
        foreach (var path in ShortChains)
        {
            int cut = path.IndexOf('/', "Resource/Model/".Length);   // the archive: Resource/Model/Effect or Resource/Model/Textures
            var d = packs.Read(path[..cut], path[(cut + 1)..]);
            Assert.That(DdsMipChain.IsShort(d), path);
            var o = DdsMipChain.Complete(d);
            AssertCompleted(d, o, path);
        }
    }

    static void AssertCompleted(byte[] d, byte[] o, string what)
    {
        uint U(byte[] b, int at) => BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(at));
        int h = (int)U(d, 12), w = (int)U(d, 16), n = (int)U(d, 28), full = DdsMipChain.FullCount(w, h);
        uint cc = U(d, 84);
        int bb = cc == 0x31545844 ? 8 : 16;
        Assert.That(U(o, 28), Is.EqualTo((uint)full), $"{what}: header levels");
        Assert.That(o.AsSpan(0, 28).SequenceEqual(d.AsSpan(0, 28)) && o.AsSpan(32, d.Length - 32).SequenceEqual(d.AsSpan(32)), Is.True, $"{what}: the file's levels kept");
        long expect = 128; int x = w, y = h;
        int lastAt = 0, lw = 0, lh = 0, at = 128;
        for (int i = 0; i < full; i++)
        {
            int bytes = Math.Max(1, (x + 3) / 4) * Math.Max(1, (y + 3) / 4) * bb;
            if (i == n - 1) { lastAt = at; lw = x; lh = y; }
            if (i >= n)
            {
                // each made level against the last kept level box-filtered down to its size
                var made = DdsMipChain.Decode(o.AsSpan(at, bytes), x, y, cc);
                var src = DdsMipChain.Decode(o.AsSpan(lastAt, Math.Max(1, (lw + 3) / 4) * Math.Max(1, (lh + 3) / 4) * bb), lw, lh, cc);
                int fx = lw / x, fy = lh / y;
                double err = 0;
                for (int py = 0; py < y; py++)
                    for (int px = 0; px < x; px++)
                        for (int c = 0; c < 4; c++)
                        {
                            double s = 0;
                            for (int sy = 0; sy < fy; sy++) for (int sx = 0; sx < fx; sx++) s += src[((py * fy + sy) * lw + px * fx + sx) * 4 + c];
                            err += Math.Abs(s / (fx * fy) - made[(py * x + px) * 4 + c]);
                        }
                Assert.That(err / (x * y * 4), Is.LessThan(24), $"{what}: level {i} ({x}x{y}) mean error against the box filter");
            }
            expect += bytes; at += bytes;
            x = Math.Max(1, x >> 1); y = Math.Max(1, y >> 1);
        }
        Assert.That(o.Length, Is.EqualTo(expect), $"{what}: size of the full chain");
    }

    /// <summary>A made-up 16x16 file of each format with 2 levels: completed to 5, its 2 levels kept, a flat colour (and alpha)
    /// staying that colour down to 1x1; a file of one level or of the full chain is not short.</summary>
    [TestCase(0x31545844u), TestCase(0x33545844u), TestCase(0x35545844u)]
    public void AFlatTwoLevelFileCompletesToFive(uint fourCC)
    {
        int bb = fourCC == 0x31545844 ? 8 : 16;
        var d = new byte[128 + (16 + 4) * bb];
        "DDS "u8.CopyTo(d);
        BinaryPrimitives.WriteUInt32LittleEndian(d.AsSpan(4), 124);
        BinaryPrimitives.WriteUInt32LittleEndian(d.AsSpan(8), 0x21007);
        BinaryPrimitives.WriteUInt32LittleEndian(d.AsSpan(12), 16);
        BinaryPrimitives.WriteUInt32LittleEndian(d.AsSpan(16), 16);
        BinaryPrimitives.WriteUInt32LittleEndian(d.AsSpan(28), 2);
        BinaryPrimitives.WriteUInt32LittleEndian(d.AsSpan(76), 32);
        BinaryPrimitives.WriteUInt32LittleEndian(d.AsSpan(80), 4);
        BinaryPrimitives.WriteUInt32LittleEndian(d.AsSpan(84), fourCC);
        // every block one colour, 0xF800 (red) with index 0, the alpha (DXT3/5) 0x88
        for (int b = 0; b < 20; b++)
        {
            int at = 128 + b * bb, c = at + (bb - 8);
            if (fourCC == 0x33545844) for (int i = 0; i < 8; i++) d[at + i] = 0x88;
            else if (fourCC == 0x35545844) { d[at] = 0x88; d[at + 1] = 0x88; }
            d[c] = 0x00; d[c + 1] = 0xF8; d[c + 2] = 0x00; d[c + 3] = 0xF8;
        }
        Assert.That(DdsMipChain.IsShort(d), Is.True);
        var o = DdsMipChain.Complete(d);
        Assert.That(o.Length, Is.EqualTo(128 + (16 + 4 + 1 + 1 + 1) * bb));
        AssertCompleted(d, o, $"{fourCC:x}");
        var last = DdsMipChain.Decode(o.AsSpan(o.Length - bb), 1, 1, fourCC);
        Assert.That(last, Is.EqualTo(new byte[] { 255, 0, 0, fourCC == 0x31545844 ? (byte)255 : (byte)0x88 }));

        var one = (byte[])d.Clone();
        BinaryPrimitives.WriteUInt32LittleEndian(one.AsSpan(28), 1);
        Assert.That(DdsMipChain.IsShort(one), Is.False, "one level");
        Assert.That(DdsMipChain.IsShort(o), Is.False, "the full chain");
        var trunc = d.AsSpan(0, d.Length - 1).ToArray();
        Assert.That(DdsMipChain.IsShort(trunc), Is.False, "data short of the header's levels");
        Assert.That(DdsPixels.ForGodotReader(d), Is.EqualTo(o), "ForGodotReader completes it");
    }

    /// <summary>A DXT1 block with transparent texels keeps them transparent down the made levels (the punch-through index).</summary>
    [Test]
    public void ADxt1CutOutStaysCutOut()
    {
        var d = new byte[128 + (4 + 1) * 8 + 0];
        "DDS "u8.CopyTo(d);
        BinaryPrimitives.WriteUInt32LittleEndian(d.AsSpan(4), 124);
        BinaryPrimitives.WriteUInt32LittleEndian(d.AsSpan(8), 0x21007);
        BinaryPrimitives.WriteUInt32LittleEndian(d.AsSpan(12), 8);
        BinaryPrimitives.WriteUInt32LittleEndian(d.AsSpan(16), 8);
        BinaryPrimitives.WriteUInt32LittleEndian(d.AsSpan(28), 2);
        BinaryPrimitives.WriteUInt32LittleEndian(d.AsSpan(80), 4);
        BinaryPrimitives.WriteUInt32LittleEndian(d.AsSpan(84), 0x31545844);
        // 4 blocks of 8x8 then the 4x4 level: c0 = 0 <= c1 = white (three colours), every index 3 (transparent)
        for (int b = 0; b < 5; b++) { int at = 128 + b * 8; d[at + 2] = 0xFF; d[at + 3] = 0xFF; d[at + 4] = d[at + 5] = d[at + 6] = d[at + 7] = 0xFF; }
        var o = DdsMipChain.Complete(d);
        Assert.That(o.Length, Is.EqualTo(128 + (4 + 1 + 1 + 1) * 8));
        Assert.That(DdsMipChain.Decode(o.AsSpan(o.Length - 8), 1, 1, 0x31545844)[3], Is.EqualTo(0), "1x1 level transparent");
        Assert.That(DdsMipChain.Decode(o.AsSpan(o.Length - 16, 8), 2, 2, 0x31545844).Where((_, i) => i % 4 == 3), Is.All.EqualTo(0));
    }
}

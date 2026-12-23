using System.Text;
using Ms2.Net.Packets;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The house layout file (our feature, <see cref="HouseBlueprint"/>) and its plan over a house
/// (<see cref="HouseBlueprintPlan"/>): export from the cube map, the reader's checks of an untrusted file, the cell states
/// that follow the map's changes and the items still needed.</summary>
public class HouseBlueprintTests
{
    static readonly Func<int, bool> Any = _ => true;
    const int Chair = 50200001, Wall = 50100002, Lamp = 50300003;
    static bool Housing(int id) => id is Chair or Wall or Lamp;

    // a 10 x 10 house floor at cells (3..12, -4..5, 2) with area 6 (box x 7..12, y 0..5, z 2..2), height 5
    static CubeCellMap House(int area = 6, int height = 5)
    {
        var map = new CubeCellMap();
        for (int x = 3; x < 13; x++)
            for (int y = -4; y < 6; y++)
                map.AddMapCube((x, y, 2), new System.Numerics.Vector3(x * 150f, y * 150f, 300f));
        map.SetHome(owner: 77, area: area, height: height, hasInfo: true);
        return map;
    }

    static CubeItemInfo Item(int id, long lookUid = 0) =>
        new() { ItemId = id, Count = 1, Look = lookUid == 0 ? null : new UgcLook { Uid = lookUid } };

    static BlueprintReadResult Read(string json) => HouseBlueprint.Read(json, Housing);

    static string File(string cubes, string header = "\"area\": 6, \"height\": 5") =>
        "{ \"format\": \"ms2godot-house-blueprint\", \"version\": 1, " + header + ", \"cubes\": [" + cubes + "] }";

    [Test]
    public void ExportListsPlacedCubesRelativeToTheAreaCorner()
    {
        var map = House();
        Assert.That(map.Place(CubeCell.Key(7, 0, 3), Item(Wall), Any, rotation: 90), Is.True);
        Assert.That(map.Place(CubeCell.Key(9, 2, 3), Item(Chair, lookUid: 5), Any, rotation: -90), Is.True);
        Assert.That(map.Place(CubeCell.Key(8, 0, 4), Item(Lamp), Any, house: CubeCell.Key(7, 0, 3)), Is.True);
        Assert.That(map.Place(CubeCell.Key(3, 0, 3), Item(Chair), Any), Is.True);   // outside the area box (x 7..12)

        var bp = HouseBlueprint.FromCells(map, "My \u0001house", out int skipped);
        Assert.That(skipped, Is.EqualTo(1));
        Assert.That(bp.Name, Is.EqualTo("My house"));
        Assert.That((bp.Area, bp.Height), Is.EqualTo((6, 5)));
        Assert.That(bp.Cubes, Is.EqualTo(new[]
        {
            new BlueprintCube(Wall, 0, 0, 1, 90),
            new BlueprintCube(Chair, 2, 2, 1, 270, CustomLook: true),
            new BlueprintCube(Lamp, 1, 0, 2, 0, Attached: true, OnX: 0, OnY: 0, OnZ: 1),
        }));
    }

    [Test]
    public void NoHouseNoExport()
    {
        Assert.That(HouseBlueprint.FromCells(new CubeCellMap(), "x", out _), Is.Null);
        Assert.That(HouseBlueprint.FromCells(null, "x", out _), Is.Null);
    }

    [Test]
    public void TheFileReadsBackTheSame()
    {
        var bp = new HouseBlueprint("Tea \"room\"", 6, 5, new[]
        {
            new BlueprintCube(Wall, 0, 0, 1, 90),
            new BlueprintCube(Lamp, 1, 0, 2, 180, Attached: true, OnX: 0, OnY: 0, OnZ: 1, CustomLook: true),
        });
        var r = HouseBlueprint.Read(bp.ToBytes(), Housing);
        Assert.That(r.Error, Is.Null);
        Assert.That(r.Rejected, Is.Empty);
        Assert.That(r.Blueprint.Name, Is.EqualTo("Tea \"room\""));
        Assert.That((r.Blueprint.Area, r.Blueprint.Height), Is.EqualTo((6, 5)));
        Assert.That(r.Blueprint.Cubes, Is.EqualTo(bp.Cubes));
        Assert.That(bp.ToJson(), Does.StartWith("{\n  \"format\": \"ms2godot-house-blueprint\",\n  \"version\": 1,"));
    }

    [Test]
    public void AnEmptyLayoutRoundTrips()
    {
        var r = HouseBlueprint.Read(new HouseBlueprint("", 4, 3, Array.Empty<BlueprintCube>()).ToJson(), Housing);
        Assert.That(r.Error, Is.Null);
        Assert.That(r.Blueprint.Cubes, Is.Empty);
    }

    [TestCase("", "the file is empty")]
    [TestCase("[1, 2]", "the file is not a house layout")]
    [TestCase("{ \"format\": \"other\", \"version\": 1, \"area\": 6, \"height\": 5, \"cubes\": [] }", "the file is not a house layout")]
    [TestCase("{ \"format\": \"ms2godot-house-blueprint\", \"area\": 6, \"height\": 5, \"cubes\": [] }", "the file has no version")]
    [TestCase("{ \"format\": \"ms2godot-house-blueprint\", \"version\": 2, \"area\": 6, \"height\": 5, \"cubes\": [] }", "made by a newer client")]
    [TestCase("{ \"format\": \"ms2godot-house-blueprint\", \"version\": 0, \"area\": 6, \"height\": 5, \"cubes\": [] }", "the version is not valid")]
    [TestCase("{ \"format\": \"ms2godot-house-blueprint\", \"version\": \"1\", \"area\": 6, \"height\": 5, \"cubes\": [] }", "the version is not a whole number")]
    [TestCase("{ \"format\": \"ms2godot-house-blueprint\", \"version\": 1, \"area\": 0, \"height\": 5, \"cubes\": [] }", "the area is not between")]
    [TestCase("{ \"format\": \"ms2godot-house-blueprint\", \"version\": 1, \"area\": 65, \"height\": 5, \"cubes\": [] }", "the area is not between")]
    [TestCase("{ \"format\": \"ms2godot-house-blueprint\", \"version\": 1, \"area\": 6, \"height\": 99999999999, \"cubes\": [] }", "the height is not a whole number")]
    [TestCase("{ \"format\": \"ms2godot-house-blueprint\", \"version\": 1, \"area\": 6, \"height\": 5 }", "the file has no cube list")]
    [TestCase("{ \"format\": \"ms2godot-house-blueprint\", \"version\": 1, \"area\": 6, \"height\": 5, \"cubes\": {} }", "the cube list is not a list")]
    [TestCase("{ \"format\": \"ms2godot-house-blueprint\", \"version\": 1, \"version\": 1, \"area\": 6, \"height\": 5, \"cubes\": [] }", "twice")]
    [TestCase("{ \"format\": \"ms2godot-house-blueprint\", \"version\": 1, \"area\": 6, \"height\": 5, \"cubes\": [], }", "not valid JSON")]
    [TestCase("{ \"format\": \"ms2godot-house-blueprint\" /* c */, \"version\": 1, \"area\": 6, \"height\": 5, \"cubes\": [] }", "not valid JSON")]
    [TestCase("{ \"format\": \"ms2godot-house-blueprint\", \"version\": 1, \"area\": 6, \"height\": 5, \"cubes\": [[[[[[[1]]]]]]] }", "not valid JSON")]
    [TestCase("{ \"format\": \"ms2godot-house-blueprint\", \"version\": 1, \"name\": 5, \"area\": 6, \"height\": 5, \"cubes\": [] }", "the name is not text")]
    public void ABadHeaderRefusesTheFile(string json, string why)
    {
        var r = Read(json);
        Assert.That(r.Blueprint, Is.Null);
        Assert.That(r.Error, Does.Contain(why));
    }

    [Test]
    public void TooBigAFileOrTooManyCubesIsRefused()
    {
        var big = new byte[HouseBlueprint.MaxFileBytes + 1];
        Assert.That(HouseBlueprint.Read(big, Housing).Error, Does.Contain("larger than"));
        var sb = new StringBuilder();
        for (int i = 0; i <= HouseBlueprint.MaxCubes; i++) sb.Append(i == 0 ? "1" : ",1");
        Assert.That(Read(File(sb.ToString())).Error, Does.Contain("more than"));
    }

    [Test]
    public void EachBadCubeIsLeftOutWithItsReason()
    {
        var r = Read(File(string.Join(",",
            "{ \"item\": 50100002, \"x\": 0, \"y\": 0, \"z\": 1, \"rot\": 90 }",          // 0 good
            "{ \"item\": 123, \"x\": 1, \"y\": 0, \"z\": 1 }",                              // 1 not housing
            "{ \"item\": -5, \"x\": 1, \"y\": 0, \"z\": 1 }",                               // 2 not valid
            "{ \"item\": 50100002, \"x\": 6, \"y\": 0, \"z\": 1 }",                         // 3 outside the area
            "{ \"item\": 50100002, \"x\": 0, \"y\": -1, \"z\": 1 }",                        // 4 outside
            "{ \"item\": 50100002, \"x\": 1, \"y\": 1, \"z\": 128 }",                       // 5 outside (z)
            "{ \"item\": 50100002, \"x\": 1, \"y\": 1, \"z\": 1, \"rot\": 45 }",            // 6 rotation
            "{ \"item\": 50100002, \"x\": 0, \"y\": 0, \"z\": 1 }",                         // 7 same cell as 0
            "{ \"item\": 50100002, \"x\": 1.5, \"y\": 0, \"z\": 1 }",                       // 8 not whole
            "{ \"item\": 50100002, \"x\": \"1\", \"y\": 0, \"z\": 1 }",                     // 9 not a number
            "{ \"item\": 50100002, \"y\": 0, \"z\": 1 }",                                   // 10 no cell
            "{ \"x\": 2, \"y\": 0, \"z\": 1 }",                                             // 11 no item
            "7",                                                                            // 12 not an entry
            "{ \"item\": 50200001, \"x\": 2, \"y\": 2, \"z\": 1, \"look\": 1 }",            // 13 look not bool
            "{ \"item\": 50200001, \"item\": 50200001, \"x\": 2, \"y\": 2, \"z\": 1 }",     // 14 twice
            "{ \"item\": 50300003, \"x\": 3, \"y\": 3, \"z\": 1, \"on\": [3, 3] }",         // 15 on not a cell
            "{ \"item\": 50300003, \"x\": 3, \"y\": 3, \"z\": 1, \"on\": [3, 3, 1] }",      // 16 on own cell
            "{ \"item\": 50300003, \"x\": 3, \"y\": 3, \"z\": 1, \"on\": [9, 3, 1] }",      // 17 on outside
            "{ \"item\": 50200001, \"x\": 4, \"y\": 4, \"z\": 1, \"rot\": -90, \"extra\": [1] }", // 18 good, rot 270
            "{ \"item\": 50300003, \"x\": 5, \"y\": 5, \"z\": 2, \"on\": [4, 4, 1] }",      // 19 good, on 18
            "{ \"item\": 50300003, \"x\": 5, \"y\": 4, \"z\": 2, \"on\": [1, 1, 1] }")));   // 20 support left out (6): kept, counted
        Assert.That(r.Error, Is.Null);
        Assert.That(r.Blueprint.Cubes, Is.EqualTo(new[]
        {
            new BlueprintCube(Wall, 0, 0, 1, 90),
            new BlueprintCube(Chair, 4, 4, 1, 270),
            new BlueprintCube(Lamp, 5, 5, 2, 0, Attached: true, OnX: 4, OnY: 4, OnZ: 1),
            new BlueprintCube(Lamp, 5, 4, 2, 0, Attached: true, OnX: 1, OnY: 1, OnZ: 1),
        }));
        Assert.That(r.Unsupported, Is.EqualTo(new[] { 3 }));
        var why = r.Rejected.ToDictionary(i => i.Index, i => i.Reason);
        Assert.That(why.Keys, Is.EqualTo(new[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17 }));
        Assert.That(why[1], Does.Contain("not a housing item"));
        Assert.That(why[2], Does.Contain("not a valid item"));
        Assert.That(why[3], Does.Contain("outside the area"));
        Assert.That(why[5], Does.Contain("outside the area"));
        Assert.That(why[6], Does.Contain("multiple of 90"));
        Assert.That(why[7], Does.Contain("same cell"));
        Assert.That(why[8], Does.Contain("not a whole number"));
        Assert.That(why[10], Does.Contain("no cell"));
        Assert.That(why[11], Does.Contain("no item"));
        Assert.That(why[13], Does.Contain("look"));
        Assert.That(why[14], Does.Contain("twice"));
        Assert.That(why[16], Does.Contain("own cell"));
        Assert.That(why[17], Does.Contain("outside the area"));
    }

    // an export lists placed cubes only, so a cube attached to the house's own map cube reads back with its support missing
    // from the file: it stays planned (the server rules the attach on place) and is counted
    [Test]
    public void AnExportedCubeOnAMapCubeReadsBackKeptAndCounted()
    {
        var map = House();
        Assert.That(map.Place(CubeCell.Key(8, 1, 3), Item(Lamp), Any, house: CubeCell.Key(8, 1, 2)), Is.True);   // on the floor
        var bp = HouseBlueprint.FromCells(map, "h", out _);
        var r = HouseBlueprint.Read(bp.ToBytes(), Housing);
        Assert.That(r.Rejected, Is.Empty);
        Assert.That(r.Blueprint.Cubes, Is.EqualTo(new[] { new BlueprintCube(Lamp, 1, 1, 1, 0, Attached: true, OnX: 1, OnY: 1, OnZ: 0) }));
        Assert.That(r.Unsupported, Is.EqualTo(new[] { 0 }));
        var plan = new HouseBlueprintPlan(r.Blueprint);
        plan.Bind(House());
        Assert.That(plan.StateAt(0), Is.EqualTo(BlueprintCellState.Pending));
        Assert.That(HouseBlueprintText.Loaded(plan, true, 0, plan.Needs(_ => 1), null, r.Unsupported.Count),
            Does.Contain("1 attached cube hangs on a cube the file does not list"));
    }

    // a chain of attached cubes whose first support is not in the file: read in one pass (a drop loop that removed one link
    // per pass over the whole list took seconds at the cube limit)
    [Test]
    public void ALongAttachChainWithNoRootReadsInOnePass()
    {
        var sb = new StringBuilder();
        static (int X, int Y, int Z) CellOf(int i) => (i % 64, i / 64 % 64, i / 4096);
        for (int i = 0; i < HouseBlueprint.MaxCubes; i++)
        {
            var (x, y, z) = CellOf(i);
            var (ox, oy, oz) = i == 0 ? (63, 63, 127) : CellOf(i - 1);
            sb.Append(i == 0 ? "" : ",").Append($"{{\"item\":{Lamp},\"x\":{x},\"y\":{y},\"z\":{z},\"on\":[{ox},{oy},{oz}]}}");
        }
        // the fastest of up to four reads: a busy machine may lose seconds in one of them
        string text = File(sb.ToString(), "\"area\": 64, \"height\": 64");
        var r = Read(text);
        long fastest = long.MaxValue;
        for (int i = 0; i < 3 && fastest >= 2000; i++)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            r = Read(text);
            fastest = Math.Min(fastest, watch.ElapsedMilliseconds);
        }
        Assert.That(r.Error, Is.Null);
        Assert.That(r.Blueprint.Cubes, Has.Count.EqualTo(HouseBlueprint.MaxCubes));
        Assert.That(r.Rejected, Is.Empty);
        Assert.That(r.Unsupported, Is.EqualTo(new[] { 0 }));
        Assert.That(fastest, Is.LessThan(2000));
    }

    // text that is no valid UTF-16 or UTF-8 in any string or key refuses the file (GetString and the key names throw on it)
    [TestCase("\"name\": \"\\ud800x\\udfff\", \"area\": 6, \"height\": 5", "")]
    [TestCase("\"name\": \"\\udc00\", \"area\": 6, \"height\": 5", "")]
    [TestCase("\"\\ud800\": 1, \"area\": 6, \"height\": 5", "")]
    [TestCase("\"area\": 6, \"height\": 5", "\"\\udfff\": 1")]
    [TestCase("\"area\": 6, \"height\": 5", "\"\\udfff\": 1, \"\\udfff\": 2")]
    public void BrokenTextRefusesTheFile(string header, string cubeExtra)
    {
        string cube = "{ \"item\": 50100002, \"x\": 0, \"y\": 0, \"z\": 1" + (cubeExtra.Length > 0 ? ", " + cubeExtra : "") + " }";
        var r = Read(File(cube, header));
        Assert.That(r.Blueprint, Is.Null);
        Assert.That(r.Error, Does.Contain("broken text"));
    }

    [Test]
    public void FormatTextThatIsNoValidUtf16RefusesTheFile()
    {
        var r = Read("{ \"format\": \"\\udc00\", \"version\": 1, \"area\": 6, \"height\": 5, \"cubes\": [] }");
        Assert.That(r.Blueprint, Is.Null);
        Assert.That(r.Error, Does.Contain("broken text"));
    }

    [Test]
    public void BytesThatAreNoUtf8RefuseTheFile()
    {
        byte[] Cat(params object[] parts) => parts.SelectMany(p => p is string t ? Encoding.UTF8.GetBytes(t) : (byte[])p).ToArray();
        string head = "{ \"format\": \"ms2godot-house-blueprint\", \"version\": 1, \"name\": \"";
        string tail = "\", \"area\": 6, \"height\": 5, \"cubes\": [] }";
        var r = HouseBlueprint.Read(Cat(head, new byte[] { 0xFF, 0xFE }, tail), Housing);
        Assert.That(r.Blueprint, Is.Null);
        Assert.That(r.Error, Does.Contain("broken text"));
        r = HouseBlueprint.Read(Cat(head, new byte[] { 0xC3 }, tail), Housing);   // a cut two-byte sequence
        Assert.That(r.Error, Does.Contain("broken text"));
        r = HouseBlueprint.Read(Cat(new byte[] { 0xFF, 0xFE }, File("")), Housing);   // a UTF-16 byte order mark
        Assert.That(r.Blueprint, Is.Null);
        r = HouseBlueprint.Read(Cat(new byte[] { 0xEF, 0xBB, 0xBF }, head, "h\u00e9", tail), Housing);   // a UTF-8 one is fine
        Assert.That(r.Error, Is.Null);
        Assert.That(r.Blueprint.Name, Is.EqualTo("h\u00e9"));
    }

    [Test]
    public void AWholeNumberMayBeWrittenWithAPoint()
    {
        var r = Read("{ \"format\": \"ms2godot-house-blueprint\", \"version\": 1.0, \"area\": 6.0, \"height\": 5, \"cubes\": [" +
                     "{ \"item\": 50100002, \"x\": 1.0, \"y\": 0, \"z\": 1, \"rot\": 180.0 }] }");
        Assert.That(r.Error, Is.Null);
        Assert.That(r.Blueprint.Cubes, Is.EqualTo(new[] { new BlueprintCube(Wall, 1, 0, 1, 180) }));
    }

    [TestCase(-360, 0)]
    [TestCase(-90, 270)]
    [TestCase(450, 90)]
    [TestCase(720, 0)]
    public void ARotationIsAnyMultipleOf90InTheRangeKeptAsAQuarterTurn(int rot, int kept)
    {
        var r = Read(File($"{{ \"item\": 50100002, \"x\": 0, \"y\": 0, \"z\": 1, \"rot\": {rot} }}"));
        Assert.That(r.Blueprint.Cubes.Single().Rotation, Is.EqualTo(kept));
    }

    [TestCase(-450)]
    [TestCase(810)]
    [TestCase(30)]
    public void ARotationOutOfTheRangeIsLeftOut(int rot)
    {
        var r = Read(File($"{{ \"item\": 50100002, \"x\": 0, \"y\": 0, \"z\": 1, \"rot\": {rot} }}"));
        Assert.That(r.Blueprint.Cubes, Is.Empty);
        Assert.That(r.Rejected.Single().Reason, Does.Contain("multiple of 90"));
    }

    // the bounded file read: a regular file of 1 byte to the limit; links are followed and their target checked; devices,
    // pipes, folders and empty files are refused before anything is read
    [Test]
    public void TheFileReadIsBoundedToARegularFile()
    {
        string dir = Path.Combine(TestContext.CurrentContext.WorkDirectory, "house-layout-read-" + Environment.ProcessId);
        Directory.CreateDirectory(dir);
        try
        {
            string good = Path.Combine(dir, "good.ms2house");
            System.IO.File.WriteAllBytes(good, Encoding.UTF8.GetBytes(File("")));
            Assert.That(HouseBlueprint.ReadFile(good, out var bytes), Is.Null);
            Assert.That(HouseBlueprint.Read(bytes, Housing).Error, Is.Null);

            Assert.That(HouseBlueprint.ReadFile(Path.Combine(dir, "none"), out bytes), Does.Contain("not found"));
            Assert.That(bytes, Is.Null);
            Assert.That(HouseBlueprint.ReadFile(dir, out _), Does.Contain("folder"));
            string empty = Path.Combine(dir, "empty");
            System.IO.File.WriteAllBytes(empty, Array.Empty<byte>());
            Assert.That(HouseBlueprint.ReadFile(empty, out _), Does.Contain("empty"));
            string big = Path.Combine(dir, "big");
            using (var fs = System.IO.File.Create(big)) fs.SetLength(HouseBlueprint.MaxFileBytes + 1L);
            Assert.That(HouseBlueprint.ReadFile(big, out _), Does.Contain("larger than"));

            string link = Path.Combine(dir, "link.ms2house");
            System.IO.File.CreateSymbolicLink(link, good);
            Assert.That(HouseBlueprint.ReadFile(link, out bytes), Is.Null);
            Assert.That(bytes, Has.Length.EqualTo(new FileInfo(good).Length));
            if (!OperatingSystem.IsLinux()) return;
            string zero = Path.Combine(dir, "zero.ms2house");
            System.IO.File.CreateSymbolicLink(zero, "/dev/zero");
            Assert.That(HouseBlueprint.ReadFile(zero, out _), Does.Contain("not a regular file"));
            Assert.That(HouseBlueprint.ReadFile("/dev/zero", out _), Does.Contain("not a regular file"));
            Assert.That(HouseBlueprint.ReadFile("/proc/self/status", out _), Does.Contain("not a regular file"));
            string fifo = Path.Combine(dir, "fifo.ms2house");
            Assert.That(MakeFifo(fifo, 0x180), Is.Zero);
            var task = Task.Run(() => HouseBlueprint.ReadFile(fifo, out _));   // an open of a pipe with no writer would block
            Assert.That(task.Wait(5000), Is.True, "the read opened the pipe");
            Assert.That(task.Result, Does.Contain("not a regular file"));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Test]
    public void AFileThatChangesBetweenItsSizeAndTheReadIsRefused()
    {
        string dir = Path.Combine(TestContext.CurrentContext.WorkDirectory, "house-layout-change-" + Environment.ProcessId);
        Directory.CreateDirectory(dir);
        try
        {
            string path = Path.Combine(dir, "layout.ms2house");
            byte[] content = Encoding.UTF8.GetBytes(File(""));
            System.IO.File.WriteAllBytes(path, content);
            int length = (int)new FileInfo(path).Length;

            // the size as taken before the read, the file as it is when read
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                Assert.That(HouseBlueprint.ReadExact(fs, length, out var bytes), Is.Null);
                Assert.That(bytes, Is.EqualTo(content));
            }

            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                using (var writer = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite)) writer.Write("\n<x/>"u8);
                Assert.That(HouseBlueprint.ReadExact(fs, length, out var bytes), Is.EqualTo("the file changed while it was read"), "grown");
                Assert.That(bytes, Is.Null);
            }

            System.IO.File.WriteAllBytes(path, content);
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                using (var writer = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite)) writer.SetLength(length - 3);
                Assert.That(HouseBlueprint.ReadExact(fs, length, out var bytes), Is.EqualTo("the file changed while it was read"), "shrunk");
                Assert.That(bytes, Is.Null);
            }
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [System.Runtime.InteropServices.DllImport("libc", EntryPoint = "mkfifo", SetLastError = true)]
    static extern int MakeFifo(string path, uint mode);

    [Test]
    public void ANameIsCleanedAndCut()
    {
        Assert.That(HouseBlueprint.CleanName("  a\tb\u0000c  "), Is.EqualTo("abc"));
        Assert.That(HouseBlueprint.CleanName(new string('x', 200)), Has.Length.EqualTo(HouseBlueprint.MaxNameLength));
        Assert.That(HouseBlueprint.CleanName("a\uD800b"), Is.EqualTo("ab"));
        var r = Read(File("", "\"name\": \"" + new string('n', 100) + "\", \"area\": 6, \"height\": 5"));
        Assert.That(r.Blueprint.Name, Has.Length.EqualTo(HouseBlueprint.MaxNameLength));
    }

    [TestCase(0f, 0)]
    [TestCase(90f, 90)]
    [TestCase(-90f, 270)]
    [TestCase(450f, 90)]
    [TestCase(179.6f, 180)]
    [TestCase(float.NaN, 0)]
    public void RotationsSnapToQuarterTurns(float degrees, int expected) =>
        Assert.That(HouseBlueprint.SnapRotation(degrees), Is.EqualTo(expected));

    static HouseBlueprint Plan3() => new("p", 6, 5, new[]
    {
        new BlueprintCube(Wall, 0, 0, 1, 0),
        new BlueprintCube(Wall, 1, 0, 1, 90),
        new BlueprintCube(Chair, 2, 2, 1, 0),
        new BlueprintCube(Lamp, 5, 5, 0, 0),      // the floor's own cell: a map cube there is still pending
        new BlueprintCube(Chair, 5, 5, 9, 0),     // above the walls' top (z 2 + 5 + 1 = 8)
    });

    [Test]
    public void ThePlanFollowsTheHousesCubes()
    {
        var map = House();
        Assert.That(map.Place(CubeCell.Key(8, 0, 3), Item(Wall), Any, rotation: 0), Is.True);   // the wrong turn
        Assert.That(map.Place(CubeCell.Key(9, 2, 3), Item(Lamp), Any), Is.True);               // another item
        var plan = new HouseBlueprintPlan(Plan3());
        int raised = 0;
        plan.Changed += () => raised++;
        plan.Bind(map);
        Assert.That(raised, Is.EqualTo(1));
        Assert.That(Enumerable.Range(0, plan.Count).Select(plan.StateAt), Is.EqualTo(new[]
        {
            BlueprintCellState.Pending, BlueprintCellState.WrongRotation, BlueprintCellState.Occupied,
            BlueprintCellState.Pending, BlueprintCellState.Outside,
        }));
        Assert.That(plan.KeyAt(0), Is.EqualTo(CubeCell.Key(7, 0, 3)));
        Assert.That(plan.KeyAt(3), Is.EqualTo(CubeCell.Key(12, 5, 2)));

        int v = plan.Version;
        Assert.That(map.Place(CubeCell.Key(7, 0, 3), Item(Wall), Any), Is.True);
        Assert.That(plan.StateAt(0), Is.EqualTo(BlueprintCellState.Built));
        Assert.That(map.Rotate(CubeCell.Key(8, 0, 3), 90f), Is.True);
        Assert.That(plan.StateAt(1), Is.EqualTo(BlueprintCellState.Built));
        Assert.That(map.RemoveCube(CubeCell.Key(9, 2, 3), keep: false), Is.True);
        Assert.That(plan.StateAt(2), Is.EqualTo(BlueprintCellState.Pending));
        Assert.That(plan.Version, Is.EqualTo(v + 3));
        Assert.That(raised, Is.EqualTo(4));

        // a cube away from the plan's cells changes nothing
        Assert.That(map.Place(CubeCell.Key(11, 1, 3), Item(Chair), Any), Is.True);
        Assert.That(plan.Version, Is.EqualTo(v + 3));
        Assert.That(plan.Counts(), Is.EqualTo((2, 2, 0, 0, 1)));

        plan.Unbind();
        Assert.That(map.Place(CubeCell.Key(9, 2, 3), Item(Chair), Any), Is.True);
        Assert.That(plan.StateAt(2), Is.EqualTo(BlueprintCellState.Pending));
        Assert.That(raised, Is.EqualTo(4));
    }

    [Test]
    public void ASmallerHouseLeavesTheFarCellsOutsideAndAResizeBringsThemIn()
    {
        var map = House(area: 2);   // box x 11..12, y 4..5
        var plan = new HouseBlueprintPlan(Plan3());
        plan.Bind(map);
        Assert.That(plan.Counts().Outside, Is.EqualTo(3));   // only (0,0) and (1,0) fit
        Assert.That(plan.KeyAt(0), Is.EqualTo(CubeCell.Key(11, 4, 3)));
        Assert.That(map.Apply(new ResponseCubeResize(0x25, 0, 6, null)), Is.True);
        Assert.That(plan.Counts().Outside, Is.EqualTo(1));
        Assert.That(plan.KeyAt(0), Is.EqualTo(CubeCell.Key(7, 0, 3)));
    }

    // the area box's edges (box x 7..12, y 0..5): x and y run 0..area-1; a cell built past them (not through the reader) is
    // outside the house
    [Test]
    public void ACellPastTheAreaBoxIsOutside()
    {
        var map = House();
        var plan = new HouseBlueprintPlan(new HouseBlueprint("e", 6, 5, new[]
        {
            new BlueprintCube(Wall, 5, 5, 1, 0),   // the last cell inside
            new BlueprintCube(Wall, 6, 0, 1, 0),
            new BlueprintCube(Wall, 0, 6, 1, 0),
            new BlueprintCube(Wall, -1, 0, 1, 0),
            new BlueprintCube(Wall, 0, -1, 1, 0),
            new BlueprintCube(Wall, 0, 0, 6, 0),   // the walls' top: z 2 + 5 + 1 = 8, the box's z 2 plus 6
            new BlueprintCube(Wall, 0, 0, 7, 0),
            new BlueprintCube(Wall, 0, 0, -1, 0),
        }));
        plan.Bind(map);
        Assert.That(Enumerable.Range(0, plan.Count).Select(plan.StateAt), Is.EqualTo(new[]
        {
            BlueprintCellState.Pending, BlueprintCellState.Outside, BlueprintCellState.Outside, BlueprintCellState.Outside,
            BlueprintCellState.Outside, BlueprintCellState.Pending, BlueprintCellState.Outside, BlueprintCellState.Outside,
        }));
        Assert.That(plan.KeyAt(0), Is.EqualTo(CubeCell.Key(12, 5, 3)));
    }

    // a planned cell on the house's own map cube is still to place: the client's replace mode swaps a map cube for an item
    [Test]
    public void APlannedCellOnAMapCubeIsBuiltByAReplace()
    {
        var map = House();
        var plan = new HouseBlueprintPlan(Plan3());
        plan.Bind(map);
        int key = CubeCell.Key(12, 5, 2);
        Assert.That(plan.KeyAt(3), Is.EqualTo(key));
        Assert.That(map.IsMapCubeAt(key), Is.True);
        Assert.That(plan.StateAt(3), Is.EqualTo(BlueprintCellState.Pending));
        Assert.That(map.Replace(key, Item(Lamp), Any), Is.True);
        Assert.That(plan.StateAt(3), Is.EqualTo(BlueprintCellState.Built));
    }

    [Test]
    public void NoHouseLeavesEveryCellOutside()
    {
        var plan = new HouseBlueprintPlan(Plan3());
        plan.Bind(new CubeCellMap());
        Assert.That(plan.Counts().Outside, Is.EqualTo(5));
        Assert.That(plan.Needs(_ => 0), Is.Empty);
    }

    [Test]
    public void NeedsCountTheCellsNotBuiltAgainstTheStorage()
    {
        var map = House();
        Assert.That(map.Place(CubeCell.Key(8, 0, 3), Item(Wall), Any, rotation: 0), Is.True);   // only needs a turn
        Assert.That(map.Place(CubeCell.Key(9, 2, 3), Item(Lamp), Any), Is.True);               // taken by another item
        var plan = new HouseBlueprintPlan(Plan3());
        plan.Bind(map);
        var needs = plan.Needs(id => id switch { Wall => 3, Chair => 0, _ => -2 });
        Assert.That(needs, Is.EqualTo(new[]
        {
            new BlueprintNeed(Wall, 1, 3),
            new BlueprintNeed(Chair, 1, 0),
            new BlueprintNeed(Lamp, 1, 0),
        }));
        Assert.That(needs.Select(n => n.Missing), Is.EqualTo(new[] { 0, 1, 1 }));
    }

    [Test]
    public void WholeNeedsCountEveryCubeNotBuiltOutsideTheHouseToo()
    {
        var plan = new HouseBlueprintPlan(Plan3());
        plan.Bind(new CubeCellMap());   // not in a house: every cell outside
        Assert.That(plan.Needs(_ => 0), Is.Empty);
        Assert.That(plan.Needs(id => id == Wall ? 1 : 0, whole: true), Is.EqualTo(new[]
        {
            new BlueprintNeed(Chair, 2, 0),
            new BlueprintNeed(Wall, 2, 1),
            new BlueprintNeed(Lamp, 1, 0),
        }.OrderBy(n => n.ItemId)));

        var map = House();
        Assert.That(map.Place(CubeCell.Key(7, 0, 3), Item(Wall), Any), Is.True);   // built: not needed
        plan.Bind(map);
        var whole = plan.Needs(_ => 0, whole: true);
        Assert.That(whole.Single(n => n.ItemId == Wall).Needed, Is.EqualTo(1));
        Assert.That(whole.Single(n => n.ItemId == Chair).Needed, Is.EqualTo(2), "the chair above the walls still counts");
        Assert.That(plan.Needs(_ => 0).Single(n => n.ItemId == Chair).Needed, Is.EqualTo(1), "in the house only the cells that fit");
    }

    static string Name(int id) => id switch { Wall => "Wall", Chair => "Chair <b>", _ => null };

    [Test]
    public void TheSaveBoxCountsTheCubesAndEscapesTheFileName()
    {
        Assert.That(HouseBlueprintText.Saved(1, 0, "a.ms2house"), Is.EqualTo("House layout saved: 1 cube.\na.ms2house"));
        Assert.That(HouseBlueprintText.Saved(12, 2, "<x>.ms2house"),
            Is.EqualTo("House layout saved: 12 cubes.\n2 cubes outside the area were left out.\n&lt;x&gt;.ms2house"));
        Assert.That(HouseBlueprintText.LoadFailed("bad <i>"), Does.EndWith("\nbad &lt;i&gt;"));
    }

    [Test]
    public void TheLoadBoxCountsTheStatesInTheOwnHouseAndListsTheMissingItems()
    {
        var map = House();
        Assert.That(map.Place(CubeCell.Key(8, 0, 3), Item(Wall), Any, rotation: 0), Is.True);   // to turn
        Assert.That(map.Place(CubeCell.Key(9, 2, 3), Item(Lamp), Any), Is.True);               // another item
        var bp = new HouseBlueprint("My <font>house", 6, 5, Plan3().Cubes);
        var plan = new HouseBlueprintPlan(bp);
        plan.Bind(map);
        var needs = plan.Needs(id => id == Wall ? 5 : 0);
        string text = HouseBlueprintText.Loaded(plan, inOwnHouse: true, rejected: 1, needs, Name);
        Assert.That(text, Is.EqualTo(
            "House layout loaded: My &lt;font&gt;house\n" +
            "5 cubes: 0 built, 2 to place, 1 to turn, 1 where other items stand, 1 outside this house.\n" +
            "1 entry of the file was left out.\n" +
            "Missing items:\nChair &lt;b&gt; x1\nItem 50300003 x1"));
        Assert.That(HouseBlueprintText.MissingLines(needs, Name), Is.EqualTo(new[]
        {
            "House layout: items missing from your furnishing storage",
            "Chair &lt;b&gt; x1 (needs 1, stored 0)",
            "Item 50300003 x1 (needs 1, stored 0)",
        }));
    }

    [Test]
    public void TheLoadBoxAwayFromTheHouseGivesTheTotalAndCutsTheListAtFive()
    {
        var cubes = Enumerable.Range(0, 8).Select(i => new BlueprintCube(50400000 + i, i, 0, 0, 0)).ToArray();
        var plan = new HouseBlueprintPlan(new HouseBlueprint("", 6, 5, cubes));
        plan.Bind(null);
        var needs = plan.Needs(_ => 0, whole: true);
        Assert.That(needs, Has.Count.EqualTo(8));
        string text = HouseBlueprintText.Loaded(plan, inOwnHouse: false, rejected: 0, needs, _ => null);
        var lines = text.Split('\n');
        Assert.That(lines[0], Is.EqualTo("House layout loaded"));
        Assert.That(lines[1], Is.EqualTo("8 cubes. The plan shows in your own house."));
        Assert.That(lines[2], Is.EqualTo("Missing items:"));
        Assert.That(lines.Skip(3).Take(HouseBlueprintText.BoxItems), Is.EqualTo(Enumerable.Range(0, 5).Select(i => $"Item {50400000 + i} x1")));
        Assert.That(lines[^1], Is.EqualTo("and 3 more (see the chat log)"));
        Assert.That(HouseBlueprintText.MissingLines(needs, null), Has.Count.EqualTo(9));
    }

    [Test]
    public void TheLoadBoxSaysTheStorageHoldsEverythingWhenNothingIsMissing()
    {
        var plan = new HouseBlueprintPlan(new HouseBlueprint("x", 6, 5, new[] { new BlueprintCube(Wall, 0, 0, 1, 0) }));
        plan.Bind(House());
        var needs = plan.Needs(_ => 3);
        Assert.That(HouseBlueprintText.Loaded(plan, true, 0, needs, Name), Does.EndWith("\nYour furnishing storage holds every item still needed."));
        Assert.That(HouseBlueprintText.MissingLines(needs, Name), Is.Empty);
    }
}

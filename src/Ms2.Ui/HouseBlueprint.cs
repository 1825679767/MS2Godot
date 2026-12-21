using System.Globalization;
using System.Text;
using System.Text.Json;
using Ms2.Net.Packets;

namespace Ms2.Ui;

/// <summary>One cube of a <see cref="HouseBlueprint"/>: the item, its cell relative to the house area's low corner (the
/// area box's MinX / MinY and the map cubes' MinZ, <see cref="HomeAreaBounds"/>), its rotation about z in degrees (0, 90,
/// 180 or 270), the cell of the cube it hangs on when it is attached (a cell, not checked to be next to the cube: the
/// server rules the attach when the player places it), and whether the exported cube had a custom (UGC) look, which the
/// file does not carry.</summary>
public readonly record struct BlueprintCube(int ItemId, int X, int Y, int Z, int Rotation, bool Attached = false,
    int OnX = 0, int OnY = 0, int OnZ = 0, bool CustomLook = false);

/// <summary>A cube entry the reader left out: its index in the file's cube list and the reason, for the player.</summary>
public readonly record struct BlueprintIssue(int Index, string Reason);

/// <summary>What <see cref="HouseBlueprint.Read(ReadOnlySpan{byte}, Func{int, bool})"/> made of a file: the blueprint
/// (null when the file as a whole is refused, with <see cref="Error"/>) and the cube entries it left out.</summary>
public sealed class BlueprintReadResult
{
    public HouseBlueprint Blueprint { get; init; }
    public string Error { get; init; }
    public IReadOnlyList<BlueprintIssue> Rejected { get; init; } = Array.Empty<BlueprintIssue>();
    /// <summary>The kept attached cubes (indices into the blueprint's <see cref="HouseBlueprint.Cubes"/>) whose support the
    /// file does not list: the support may be the house's own map cube, which an export leaves out, so they stay planned
    /// and the player is told.</summary>
    public IReadOnlyList<int> Unsupported { get; init; } = Array.Empty<int>();
}

/// <summary>
/// A house layout as a file (our feature; the client has no such file, its own layout copies are the server's design and
/// blueprint save slots, <see cref="Ms2.Net.CubeMapInfo"/>): the placed cubes of a house with their items, cells and
/// rotations, so players can share a layout outside the game. Importing one never places anything: it becomes a
/// <see cref="HouseBlueprintPlan"/> the player builds with their own items through the normal place packets.
/// <para>The file is UTF-8 JSON, versioned (<see cref="FormatName"/>, <see cref="CurrentVersion"/>):</para>
/// <code>
/// { "format": "ms2godot-house-blueprint", "version": 1, "name": "...", "area": 10, "height": 5,
///   "cubes": [ { "item": 50100001, "x": 0, "y": 0, "z": 1, "rot": 90 },
///              { "item": 50200002, "x": 1, "y": 0, "z": 2, "rot": 0, "on": [1, 0, 1], "look": true } ] }
/// </code>
/// A file is untrusted: <see cref="ReadFile"/> reads at most <see cref="MaxFileBytes"/> of a regular file, and
/// <see cref="Read(ReadOnlySpan{byte}, Func{int, bool})"/> checks every field (valid UTF-8 text, sizes, types, ranges, known
/// housing items, rotations in 90 degree steps, one cube per cell) and leaves out a bad cube entry with its reason; a bad
/// header refuses the whole file. An attached cube whose support the file does not list is kept and counted
/// (<see cref="BlueprintReadResult.Unsupported"/>). Whole numbers may be written as 1.0; a rotation is any multiple of 90
/// from -360 to 720, kept as 0, 90, 180 or 270. A cell's z is checked against <see cref="MaxCellZ"/> here; the house's own
/// height is checked when the plan is laid over it (<see cref="HouseBlueprintPlan.Fits"/>, the Outside state).
/// </summary>
public sealed class HouseBlueprint
{
    public const string FormatName = "ms2godot-house-blueprint";
    public const int CurrentVersion = 1;
    /// <summary>The largest file the reader opens.</summary>
    public const int MaxFileBytes = 4 * 1024 * 1024;
    /// <summary>The most cube entries a file may list.</summary>
    public const int MaxCubes = 20000;
    /// <summary>The longest name kept (longer ones are cut).</summary>
    public const int MaxNameLength = 64;
    /// <summary>The largest area (cells on a side) and height a file may state; a cell's x and y are below the area and its
    /// z at most <see cref="MaxCellZ"/> (the highest cell a house can have, not the file's height: a cell above the house's
    /// walls reads as outside the house once the plan is laid over it).</summary>
    public const int MaxArea = 64, MaxHeight = 64, MaxCellZ = 127;
    /// <summary>The file name extension the dialogs offer.</summary>
    public const string Extension = "ms2house";

    public string Name { get; }
    public int Area { get; }
    public int Height { get; }
    public IReadOnlyList<BlueprintCube> Cubes { get; }

    public HouseBlueprint(string name, int area, int height, IReadOnlyList<BlueprintCube> cubes)
    {
        Name = CleanName(name);
        Area = area;
        Height = height;
        Cubes = cubes ?? Array.Empty<BlueprintCube>();
    }

    /// <summary>A housing item: item data with an install model (ItemInstallData asset or preset, the cube's entity).</summary>
    public static bool IsHousingItem(Items.ItemData d) =>
        d != null && (!string.IsNullOrEmpty(d.InstallAsset) || !string.IsNullOrEmpty(d.InstallPreset));

    /// <summary>The rotation in degrees as one of 0, 90, 180, 270 (nearest step).</summary>
    public static int SnapRotation(float degrees)
    {
        if (!float.IsFinite(degrees)) return 0;
        int steps = (int)MathF.Round(degrees / 90f);
        return ((steps % 4) + 4) % 4 * 90;
    }

    /// <summary>
    /// The placed cubes of <paramref name="cells"/> inside the house area (x and y in the area box, z from the map cubes'
    /// lowest cell), sorted by z, y, x; map cubes are the house's own and are not listed. Null when the field has no area
    /// box (no house). <paramref name="skipped"/> counts placed cubes outside the box.
    /// </summary>
    public static HouseBlueprint FromCells(CubeCellMap cells, string name, out int skipped)
    {
        skipped = 0;
        if (cells?.Bounds is not { } b) return null;
        var list = new List<BlueprintCube>(cells.PlacedKeys.Count);
        foreach (int key in cells.PlacedKeys)
        {
            if (!cells.TryCubeItemAtKey(key, out var item) || item == null || item.ItemId == 0) continue;
            var (x, y, z) = CubeCell.Unpack(key);
            int rx = x - b.MinX, ry = y - b.MinY, rz = z - b.MinZ;
            if (!b.Holds(x, y) || rz < 0 || rz > MaxCellZ) { skipped++; continue; }
            int rot = SnapRotation(cells.TryRotation(key, out var r) ? r : 0f);
            bool attached = false;
            int ox = 0, oy = 0, oz = 0;
            if (cells.TryTraits(key, out var t) && t.House != 0)
            {
                var (hx, hy, hz) = CubeCell.Unpack(t.House);
                attached = true;
                ox = hx - b.MinX;
                oy = hy - b.MinY;
                oz = hz - b.MinZ;
            }
            list.Add(new BlueprintCube(item.ItemId, rx, ry, rz, rot, attached, ox, oy, oz, item.Look != null && item.Look.Uid != 0));
        }
        list.Sort(static (p, q) => p.Z != q.Z ? p.Z.CompareTo(q.Z) : p.Y != q.Y ? p.Y.CompareTo(q.Y) : p.X.CompareTo(q.X));
        // a house area is square (HomeArea.Bounds makes the box from the max corner, area cells on each side), so the x
        // width is the area
        int area = Math.Clamp(b.MaxX - b.MinX + 1, 1, MaxArea);
        return new HouseBlueprint(name, area, Math.Clamp(cells.Height, 1, MaxHeight), list);
    }

    /// <summary>The file text: the header, then one cube a line, invariant numbers.</summary>
    public string ToJson()
    {
        var sb = new StringBuilder(128 + Cubes.Count * 64);
        sb.Append("{\n  \"format\": \"").Append(FormatName).Append("\",\n  \"version\": ").Append(CurrentVersion.ToString(CultureInfo.InvariantCulture));
        sb.Append(",\n  \"name\": ").Append(JsonSerializer.Serialize(Name ?? ""));
        sb.Append(",\n  \"area\": ").Append(Area.ToString(CultureInfo.InvariantCulture));
        sb.Append(",\n  \"height\": ").Append(Height.ToString(CultureInfo.InvariantCulture));
        sb.Append(",\n  \"cubes\": [");
        for (int i = 0; i < Cubes.Count; i++)
        {
            var c = Cubes[i];
            sb.Append(i == 0 ? "\n    " : ",\n    ");
            sb.Append(CultureInfo.InvariantCulture, $"{{ \"item\": {c.ItemId}, \"x\": {c.X}, \"y\": {c.Y}, \"z\": {c.Z}, \"rot\": {c.Rotation}");
            if (c.Attached) sb.Append(CultureInfo.InvariantCulture, $", \"on\": [{c.OnX}, {c.OnY}, {c.OnZ}]");
            if (c.CustomLook) sb.Append(", \"look\": true");
            sb.Append(" }");
        }
        sb.Append(Cubes.Count == 0 ? "]\n}\n" : "\n  ]\n}\n");
        return sb.ToString();
    }

    /// <summary>The file as UTF-8 bytes (no byte order mark).</summary>
    public byte[] ToBytes() => new UTF8Encoding(false).GetBytes(ToJson());

    static readonly JsonDocumentOptions ReadOptions = new()
    {
        MaxDepth = 6,
        AllowTrailingCommas = false,
        CommentHandling = JsonCommentHandling.Disallow,
    };

    /// <summary>Reads a blueprint file (see the class summary for the checks). <paramref name="isHousingItem"/> answers
    /// whether an item id is a known housing item (<see cref="IsHousingItem"/> of its data); a null delegate accepts any
    /// positive id.</summary>
    public static BlueprintReadResult Read(ReadOnlySpan<byte> bytes, Func<int, bool> isHousingItem)
    {
        if (bytes.Length == 0) return Refuse("the file is empty");
        if (bytes.Length > MaxFileBytes) return Refuse($"the file is larger than {MaxFileBytes / (1024 * 1024)} MB");
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF) bytes = bytes[3..];
        if (!System.Text.Unicode.Utf8.IsValid(bytes)) return Refuse(BrokenText);
        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(bytes.ToArray(), ReadOptions);
        }
        catch (JsonException)
        {
            return Refuse("the file is not a house layout (not valid JSON)");
        }
        using (doc)
        {
            try
            {
                return ReadRoot(doc.RootElement, isHousingItem);
            }
            catch (InvalidOperationException)
            {
                // a text or key that is no valid UTF-16 (a lone surrogate escape such as \ud800): GetString and Name throw
                return Refuse(BrokenText);
            }
        }
    }

    const string BrokenText = "the file has broken text (characters that are not valid)";

    /// <summary>
    /// Reads the file at <paramref name="path"/> into <paramref name="bytes"/>; null when read, else the reason for the
    /// player. The file is untrusted: a link is followed to its target, which has to be a regular file with a size from 1 to
    /// <see cref="MaxFileBytes"/> (a device, a pipe and a /proc file report no size and are refused before they are opened),
    /// opened for seeking, and read by <see cref="ReadExact"/>, so a file that grows or shrinks while it is read is refused
    /// and nothing reads past the bound.
    /// </summary>
    public static string ReadFile(string path, out byte[] bytes)
    {
        bytes = null;
        if (string.IsNullOrEmpty(path)) return "the file was not found";
        FileInfo info = new(path);
        if (info.LinkTarget != null)
        {
            if (info.ResolveLinkTarget(returnFinalTarget: true) is not FileInfo target) return "the file was not found";
            info = target;
        }
        if (!info.Exists) return (info.Attributes & FileAttributes.Directory) != 0 && Directory.Exists(info.FullName) ? "it is a folder, not a file" : "the file was not found";
        long length = info.Length;
        if (length <= 0) return "the file is empty or not a regular file";
        if (length > MaxFileBytes) return $"the file is larger than {MaxFileBytes / (1024 * 1024)} MB";
        using var fs = new FileStream(info.FullName, FileMode.Open, FileAccess.Read, FileShare.Read, 1, FileOptions.None);
        if (!fs.CanSeek || fs.Length != length) return "the file is not a regular file";
        return ReadExact(fs, (int)length, out bytes);
    }

    /// <summary>
    /// Reads exactly <paramref name="length"/> bytes of <paramref name="stream"/> into a buffer of that size, then probes
    /// one byte more: null when the stream held exactly that many, else the reason. A stream that ends early (the file
    /// shrank) or has a byte left (the file grew after its size was taken) is refused, and <paramref name="bytes"/> stays
    /// null.
    /// </summary>
    internal static string ReadExact(Stream stream, int length, out byte[] bytes)
    {
        bytes = null;
        var buf = new byte[length];
        int n = stream.ReadAtLeast(buf, buf.Length, throwOnEndOfStream: false);
        if (n != length || stream.ReadByte() != -1) return "the file changed while it was read";
        bytes = buf;
        return null;
    }

    /// <summary><see cref="Read(ReadOnlySpan{byte}, Func{int, bool})"/> of a text.</summary>
    public static BlueprintReadResult Read(string text, Func<int, bool> isHousingItem) =>
        text == null ? Refuse("the file is empty") : Read(Encoding.UTF8.GetBytes(text), isHousingItem);

    static BlueprintReadResult Refuse(string error) => new() { Error = error };

    static BlueprintReadResult ReadRoot(JsonElement root, Func<int, bool> isHousingItem)
    {
        if (root.ValueKind != JsonValueKind.Object) return Refuse("the file is not a house layout");
        string format = null, name = null;
        int? version = null, area = null, height = null;
        JsonElement cubes = default;
        bool hasCubes = false;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var p in root.EnumerateObject())
        {
            if (!seen.Add(p.Name)) return Refuse($"the header names \"{Short(p.Name)}\" twice");
            switch (p.Name)
            {
                case "format":
                    if (p.Value.ValueKind != JsonValueKind.String) return Refuse("the file is not a house layout");
                    format = p.Value.GetString();
                    break;
                case "version": version = IntOf(p.Value); if (version == null) return Refuse("the version is not a whole number"); break;
                case "name":
                    if (p.Value.ValueKind != JsonValueKind.String) return Refuse("the name is not text");
                    name = p.Value.GetString();
                    break;
                case "area": area = IntOf(p.Value); if (area == null) return Refuse("the area is not a whole number"); break;
                case "height": height = IntOf(p.Value); if (height == null) return Refuse("the height is not a whole number"); break;
                case "cubes":
                    if (p.Value.ValueKind != JsonValueKind.Array) return Refuse("the cube list is not a list");
                    cubes = p.Value;
                    hasCubes = true;
                    break;
                // other header fields are left for later versions of the same format and ignored
            }
        }
        if (format != FormatName) return Refuse("the file is not a house layout");
        if (version == null) return Refuse("the file has no version");
        if (version > CurrentVersion) return Refuse($"the file is version {version}, made by a newer client (this one reads version {CurrentVersion})");
        if (version < 1) return Refuse("the version is not valid");
        if (area is not (>= 1 and <= MaxArea)) return Refuse($"the area is not between 1 and {MaxArea}");
        if (height is not (>= 1 and <= MaxHeight)) return Refuse($"the height is not between 1 and {MaxHeight}");
        if (!hasCubes) return Refuse("the file has no cube list");
        int count = cubes.GetArrayLength();
        if (count > MaxCubes) return Refuse($"the file lists {count} cubes, more than {MaxCubes}");

        var list = new List<(BlueprintCube Cube, int Index)>(count);
        var rejected = new List<BlueprintIssue>();
        var cellsTaken = new HashSet<int>();   // the kept cubes' cells
        int index = 0;
        foreach (var e in cubes.EnumerateArray())
        {
            if (ReadCube(e, area.Value, isHousingItem, out var c) is { } why) rejected.Add(new BlueprintIssue(index, why));
            else if (!cellsTaken.Add(CubeCell.Key(c.X, c.Y, c.Z))) rejected.Add(new BlueprintIssue(index, "a second cube in the same cell"));
            else list.Add((c, index));
            index++;
        }
        // an attached cube whose support is not a kept cube of the file stays: the support may be the house's own map cube
        // (an export lists placed cubes only); it is counted for the player, and the server rules the attach on place
        List<int> unsupported = null;
        for (int i = 0; i < list.Count; i++)
        {
            var c = list[i].Cube;
            if (c.Attached && !cellsTaken.Contains(CubeCell.Key(c.OnX, c.OnY, c.OnZ))) (unsupported ??= new List<int>()).Add(i);
        }
        rejected.Sort(static (p, q) => p.Index.CompareTo(q.Index));
        var good = new BlueprintCube[list.Count];
        for (int i = 0; i < good.Length; i++) good[i] = list[i].Cube;
        return new BlueprintReadResult
        {
            Blueprint = new HouseBlueprint(name, area.Value, height.Value, good),
            Rejected = rejected,
            Unsupported = (IReadOnlyList<int>)unsupported ?? Array.Empty<int>(),
        };
    }

    // one cube entry; null when it is good, else the reason it is left out
    static string ReadCube(JsonElement e, int area, Func<int, bool> isHousingItem, out BlueprintCube cube)
    {
        cube = default;
        if (e.ValueKind != JsonValueKind.Object) return "not a cube entry";
        int? item = null, x = null, y = null, z = null, rot = null;
        bool look = false, attached = false;
        int ox = 0, oy = 0, oz = 0;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var p in e.EnumerateObject())
        {
            if (!seen.Add(p.Name)) return $"it names \"{Short(p.Name)}\" twice";
            switch (p.Name)
            {
                case "item": item = IntOf(p.Value); if (item == null) return "the item is not a whole number"; break;
                case "x": x = IntOf(p.Value); if (x == null) return "x is not a whole number"; break;
                case "y": y = IntOf(p.Value); if (y == null) return "y is not a whole number"; break;
                case "z": z = IntOf(p.Value); if (z == null) return "z is not a whole number"; break;
                case "rot": rot = IntOf(p.Value); if (rot == null) return "the rotation is not a whole number"; break;
                case "look":
                    if (p.Value.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) return "look is not true or false";
                    look = p.Value.GetBoolean();
                    break;
                case "on":
                    if (p.Value.ValueKind != JsonValueKind.Array || p.Value.GetArrayLength() != 3) return "on is not a cell (three numbers)";
                    int?[] on = new int?[3];
                    int k = 0;
                    foreach (var v in p.Value.EnumerateArray()) on[k++] = IntOf(v);
                    if (on[0] is not int a || on[1] is not int b2 || on[2] is not int c2) return "on is not a cell (three numbers)";
                    if (!InArea(a, b2, c2, area)) return "it hangs on a cell outside the area";
                    (attached, ox, oy, oz) = (true, a, b2, c2);
                    break;
                default:
                    break;   // left for later versions of the same format
            }
        }
        if (item == null) return "it has no item";
        if (x == null || y == null || z == null) return "it has no cell";
        if (item <= 0) return $"item {item} is not a valid item";
        if (!InArea(x.Value, y.Value, z.Value, area)) return $"cell {x}, {y}, {z} is outside the area";
        int r = rot ?? 0;
        if (r < -360 || r > 720 || r % 90 != 0) return $"rotation {r} is not a multiple of 90 from -360 to 720";
        if (isHousingItem != null && !isHousingItem(item.Value)) return $"item {item} is not a housing item";
        if (attached && ox == x && oy == y && oz == z) return "it hangs on its own cell";
        cube = new BlueprintCube(item.Value, x.Value, y.Value, z.Value, ((r % 360) + 360) % 360, attached, ox, oy, oz, look);
        return null;
    }

    static bool InArea(int x, int y, int z, int area) => x >= 0 && x < area && y >= 0 && y < area && z >= 0 && z <= MaxCellZ;

    // a whole number that fits an int (1.0 counts, 1.5 and 1e40 do not)
    static int? IntOf(JsonElement v)
    {
        if (v.ValueKind != JsonValueKind.Number) return null;
        if (v.TryGetInt32(out int i)) return i;
        if (v.TryGetDouble(out double d) && double.IsFinite(d) && d == Math.Floor(d) && d >= int.MinValue && d <= int.MaxValue) return (int)d;
        return null;
    }

    static string Short(string s) => s.Length <= 24 ? s : s[..24] + "...";

    /// <summary>The name without control characters, trimmed and cut to <see cref="MaxNameLength"/>.</summary>
    public static string CleanName(string name)
    {
        if (string.IsNullOrEmpty(name)) return "";
        var sb = new StringBuilder(Math.Min(name.Length, MaxNameLength));
        for (int i = 0; i < name.Length && sb.Length < MaxNameLength; i++)
        {
            char ch = name[i];
            if (char.IsControl(ch)) continue;
            if (char.IsHighSurrogate(ch))
            {
                // a pair is kept whole (when it fits), a lone half is dropped
                if (i + 1 < name.Length && char.IsLowSurrogate(name[i + 1]) && sb.Length + 2 <= MaxNameLength) sb.Append(ch).Append(name[++i]);
                else if (i + 1 < name.Length && char.IsLowSurrogate(name[i + 1])) i++;
                continue;
            }
            if (char.IsLowSurrogate(ch)) continue;
            sb.Append(ch);
        }
        var s = sb.ToString().Trim();
        return s;
    }
}

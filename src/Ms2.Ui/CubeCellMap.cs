using System.Numerics;
using Ms2.Net.Packets;

namespace Ms2.Ui;

/// <summary>
/// CubeMapInformationService's cubes by cell key (f98, cubemapinformationservice_3.cpp), with each cube's item: the map's
/// cubes (FUN_1410c1330 @0x1410c1330, :3984-4016) and the cubes the ResponseCube place answers create
/// (<see cref="Place"/>, <see cref="Replace"/>).
/// <para>Each cube's entity position is kept by cell for the climb lookups (<see cref="CubeAt"/>, <see cref="Neighbour"/>,
/// the stand-ins for GetCubeByEntity and FUN_1410b9080): a map cube's is its MS2CubeProp entity's, a placed cube's is
/// CreateCube's ptCell, the cell times 150 on each axis (FUN_1408a15b0 @0x1408a15b0, ugcmapdata_1.cpp:293-297;
/// cubemapinformationservice_3.cpp:2608-2609, made at :2634-2665).</para>
/// <para>A placed cube enters f98 only when its entity is made (FUN_1410cf5c0 @0x1410cf5c0, :5643-5716, through
/// FUN_1410c06b0 @0x1410c06b0, :5077-5088); ours makes no entity, so it enters at once, as if CreateCube's entity
/// (EntityWorldManager FUN_1411ce7c0) was made. STILL-OPEN: the removal timers (f1f8) that HasCubeAtKey and GetCubeByKey
/// skip, and the cells of the map's 0xe34a6afd entities (f2e0) that send a place to FUN_1410bca70 instead.</para>
/// </summary>
public sealed class CubeCellMap : ICubeCells
{
    readonly Dictionary<int, CubeItemInfo> cubes = new();

    // f2b8: the map cubes FUN_1410c1330 took, by key, with their entity's cell and position (the client keeps the entity's
    // model name, colour and rotation, FUN_1410be0c0's rebuild input; ours rebuilds the same static draw)
    readonly Dictionary<int, ((int X, int Y, int Z) Cell, Vector3 Position)> mapCells = new();
    // a placed cube's rotation about z in degrees (Cube fieldD4 and its entity's 0x68c7c29d z)
    readonly Dictionary<int, float> rotations = new();
    // every f98 cube's fields the build rules read (CubeTraits), and the f2b8 map cube's own, for its rebuild
    readonly Dictionary<int, CubeTraits> traits = new();
    readonly Dictionary<int, CubeTraits> mapTraits = new();
    // fd8: a map cube group (field50) -> the keys of its map cubes (FUN_1410c1330, :4012-4016); never emptied by a removal
    readonly Dictionary<int, HashSet<int>> groupKeys = new();
    // fc8: a cube's key -> the cubes attached to it (fieldD8 that key) by side (VectorToDirection of the rotation), :5096-5104
    readonly Dictionary<int, Dictionary<int, int>> attached = new();

    /// <summary>The item's data (FUN_14053f870); CreateCube's FUN_1408a0480 copies its install fields to the cube. Without it
    /// a placed cube keeps CubeTraits' zeros past its kind.</summary>
    public Func<int, Items.ItemData> ItemDataOf;

    /// <summary>A cube the layers draw came or went: raised after the map changed, in the client's order.</summary>
    public event Action<CubeChange> Changed;
    /// <summary>FUN_1410c3670 ran (<see cref="ApplyArea"/>): the f2b8 cells' cubes show or hide by <see cref="IsCellInBounds"/>
    /// and the walls are rebuilt from <see cref="Bounds"/> and <see cref="Height"/>.</summary>
    public event Action AreaApplied;
    /// <summary>The house owner changed (<see cref="SetHome"/>); raised before the area rule, which may not follow (no house
    /// info). Our addition for the layers that draw by owner (the house layout plan).</summary>
    public event Action OwnerChanged;
    /// <summary>A <see cref="Load"/> batch ended: every cube in it is placed (FUN_1410cf5c0's f248 gate,
    /// cubemapinformationservice_3.cpp:5700-5709, runs the sets once the field's cubes are in, not per cube of the batch).</summary>
    public event Action BatchLoaded;
    /// <summary>A <see cref="Load"/> batch is placing its cubes (f248 off): the Placed changes raised now are part of it.</summary>
    public bool Loading { get; private set; }

    /// <summary>A map cube's item: FUN_1410cf160 (@0x1410cf160, :4045) passes no CubeItemInfo, so FUN_1410c1330's
    /// CopyFrom(0) leaves it cleared (item id 0, no look; ugcmapoptions.cpp:103-127, CopyFrom and Clear). Shared, read only.</summary>
    static readonly CubeItemInfo MapCubeItem = new();

    // cell -> entity position (MS2 axes). The map's MS2CubeProp entities and the entities CreateCube makes are separate
    // entities in the client, so a created cube never replaces a map prop's entity at its cell, and removing it leaves the prop's
    readonly Dictionary<(int X, int Y, int Z), Vector3> mapEntities = new();
    readonly Dictionary<(int X, int Y, int Z), Vector3> cubeEntities = new();
    // key -> its entity's cell and table, beside f98: a map cube's cell can lie past the key's signed byte (a cube at x 200
    // has key 0xc8, which unpacks to -56), so the cube leaves with the entity it was added with, not one found from the key.
    // A map prop whose key f98 already holds has no row: it keeps its entity
    readonly Dictionary<int, ((int X, int Y, int Z) Cell, bool Map)> entityCells = new();

    /// <summary>The plot tables LoadCubes modes 1-3 fill, kept with the field's cubes.</summary>
    public readonly CubePlots Plots = new();

    /// <summary>The function cube objects of the placed cubes (CFunctionCubeService): a cube enters with its cell when its
    /// item's install object has a function cube (CreateCube :2620-2653 and FUN_1410d0000 :3331-3358) and leaves with it
    /// (FUN_1410c1910 :5236-5241).</summary>
    public readonly FunctionCubes Functions = new();

    /// <summary>The item's subtype and its install object's data (CItemData GetSubtype, GetObjectData(install.objCode)),
    /// null when the item has no install object with data. Without it no function cube is made.</summary>
    public Func<int, (int Subtype, Ms2.Formats.World.ObjectData Object)?> InstallObjectOf;

    public int Count => cubes.Count;

    long revision;
    /// <summary>Goes up whenever a cube comes, goes, hides or returns, a plot's owner changes or the house's height does: a
    /// value counted over the cubes (<see cref="PlaceCount"/>) holds while it stays the same.</summary>
    public long Revision => revision + Plots.Revision;

    /// <summary>The cubes with an entity position (the climb lookups' cubes).</summary>
    public int EntityCount => mapEntities.Count + cubeEntities.Count;
    public IEnumerable<KeyValuePair<(int X, int Y, int Z), Vector3>> Entities => mapEntities.Concat(cubeEntities);

    /// <summary>FUN_1410c1330: a map cube at the key; a key already held refuses it (false). The cube's traits (field44,
    /// field50 and FUN_1408a1640's entity reads) are <paramref name="t"/>; its group's key set (fd8) takes the key.</summary>
    public bool AddMapCube(int key, CubeTraits t = default)
    {
        if (!cubes.TryAdd(key, MapCubeItem)) return false;
        revision++;
        t.Placed = false;
        traits[key] = t;
        if (!groupKeys.TryGetValue(t.Group, out var set)) groupKeys[t.Group] = set = new HashSet<int>();
        set.Add(key);
        return true;
    }

    /// <summary>
    /// Whether the field layer keeps a map cube with its draws and shapes (FieldBuilder.IndexCubes, IndexPlotCubes), so a cube
    /// the server places can take its cell: OnLoadCubes mode 0 removes the cube at each loaded cube's key, map cube or not
    /// (FUN_1410c1910 with 0, scenestategame.cpp:10857-10897, <see cref="Load"/>), except a cell among the map's 0xe34a6afd
    /// entities (f2e0, FUN_1410b7da0), still open here as in <see cref="Load"/>. In a house (CFieldData m_nMapType 3) that is
    /// every map cube; in a field with plots (a UGC map file, GetUGCMap non-null) the owner's cubes go in the plots' cells, whose
    /// map cubes are the ones with a CubeSalableGroup (field50: the plot's ground and its sale post). A placed cube reaches no
    /// other map cube there: the build height test (<see cref="HeightOk"/>, FUN_1410d2590) holds a plot's cubes to the group's
    /// heightLimit above its ground, and no cell of a plot's column from its ground to that height holds a map cube without a
    /// group on either data set (PlotGroundCubeSweepTests). The client's cube map holds every cube of every field; ours keeps
    /// only the ones a placed cube can take (no per-cube rows elsewhere).
    /// </summary>
    public static bool KeepsMapCube(bool house, bool plotField, int group) => house || plotField && group != 0;

    /// <summary>A map MS2CubeProp entity at <paramref name="position"/> in its cell (FUN_1408a1430 of the position): the
    /// first cube of a cell is kept, a later one refused (false). A key f98 takes enters f2b8 too (FUN_1410c1330, :4018-4022).</summary>
    public bool AddMapCube((int X, int Y, int Z) cell, Vector3 position, CubeTraits t = default)
    {
        if (!mapEntities.TryAdd(cell, position)) return false;
        int key = CubeCell.Key(cell.X, cell.Y, cell.Z);
        if (AddMapCube(key, t))
        {
            entityCells[key] = (cell, true);
            mapCells[key] = (cell, position);
            mapTraits[key] = traits[key];
            if (t.Weapon) weaponKeys.Add(key);
        }
        return true;
    }

    /// <summary>
    /// FUN_1410c1330's traits of a map MS2CubeProp entity from its properties (FUN_1410cf160 @0x1410cf160, :4027-4060 and
    /// FUN_1408a1640 @0x1408a1640, ugcmapdata_1.cpp:300-332): CubeType (0x15014205) through FUN_1408a01e0 (Ground 1,
    /// Building 2, Object 4, Fluid 0x40, else 0) as field44, CubeSalableGroup (0x85ef19e7) as field50, InstallUnchangeable,
    /// InstallCannotStackAttach, InstallObjCode and InstallWall as field64 / 74 / B4 / 68, and each kind of the
    /// comma list InstallStackable through FUN_1408a0190 or-ed into field5c. <paramref name="get"/> reads a property with
    /// its flat default (null when neither has it).
    /// </summary>
    public static CubeTraits MapTraits(Func<string, string> get)
    {
        var t = new CubeTraits
        {
            Kind = get("CubeType") switch { "Ground" => 1, "Building" => 2, "Object" => 4, "Fluid" => 0x40, _ => 0 },
            Group = IntOf(get("CubeSalableGroup")),
            Unchangeable = BoolOf(get("InstallUnchangeable")) ? 1 : 0,
            CannotStackAttach = BoolOf(get("InstallCannotStackAttach")) ? 1 : 0,
            ObjCode = IntOf(get("InstallObjCode")),
            Wall = BoolOf(get("InstallWall")) ? 1 : 0,
            Weapon = BoolOf(get("IsObjectWeapon")),
            Pullable = BoolOf(get("IsVisible")),
            ActiveDistance = FloatOf(get("ObjectWeaponActiveDistance"), CubeCell.WeaponDefaultDistance),
            WeaponItemCode = get("ObjectWeaponItemCode") != null,
            GeneratePhysX = BoolOf(get("GeneratePhysX")) ? 1 : 0,
        };
        // XmlSplit(typeText, types, ","): each token through atoi
        if (get("InstallStackable") is { } list)
            foreach (var s in list.Split(','))
                t.Stackable |= FunctionCubes.ObjCodeOf(IntOf(s));
        return t;
    }

    static float FloatOf(string s, float fallback) =>
        float.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : fallback;

    static int IntOf(string s)
    {
        if (string.IsNullOrEmpty(s)) return 0;
        s = s.Trim();
        int i = 0, sign = 1, v = 0;
        if (i < s.Length && (s[i] == '-' || s[i] == '+')) { if (s[i] == '-') sign = -1; i++; }
        for (; i < s.Length && s[i] >= '0' && s[i] <= '9'; i++) v = v * 10 + (s[i] - '0');
        return sign * v;
    }

    static bool BoolOf(string s) => s != null && (s.Equals("True", StringComparison.OrdinalIgnoreCase) || s == "1");

    /// <summary>Whether the cube at the key raises its rain column when it enters f98 (FUN_1410c06b0, :5092-5093): its field70
    /// and field6c are set. A map cube's field70 is 1 (FUN_1410cf160 :4047, FUN_1410be0c0 :4176) and its field6c its
    /// entity's GeneratePhysX (FUN_1408a1640); a placed cube's are its item's install cubeProp and generatePhysX
    /// (FUN_1408a0480, ugcmapdata_1.cpp:136-137).</summary>
    public bool RaisesColumn(int key) =>
        traits.TryGetValue(key, out var t) && t.GeneratePhysX != 0 && (!t.Placed || t.CubeProp != 0);

    /// <summary>The traits of the cube at the key (GetCubeByKey's fields); false without a cube.</summary>
    public bool TryTraits(int key, out CubeTraits t) => traits.TryGetValue(key, out t);

    /// <summary>GetCubeAtCell (@0x1410b8a60, :603-606): the traits of the cube at the cell.</summary>
    public bool TryCubeAtCell((int X, int Y, int Z) cell, out CubeTraits t) => traits.TryGetValue(CubeCell.Key(cell.X, cell.Y, cell.Z), out t);

    /// <summary>The f330 plot mode (FUN_1410c3630 from LoadUgcMap's nF, scenestategame.cpp:2207, :2258 / :2304);
    /// FUN_1410c3600 (@0x1410c3600, :1537) compares it.</summary>
    public int PlotMode { get; private set; }

    /// <summary>CountCubesByItemId (cubemapinformationservice_3.cpp): the placed cubes (field48 set, not the map's) of the id.</summary>
    public int CountCubesByItemId(int itemId)
    {
        int n = 0;
        foreach (var c in cubes.Values)
            if (!ReferenceEquals(c, MapCubeItem) && c.ItemId == itemId) n++;
        return n;
    }

    /// <summary>CountCubesByItemIdAndOwner (@0x1410b9c20): the same, of the cubes whose look has that id (0 without a look).</summary>
    public int CountCubesByItemIdAndOwner(int itemId, long lookId)
    {
        int n = 0;
        foreach (var c in cubes.Values)
            if (!ReferenceEquals(c, MapCubeItem) && c.ItemId == itemId && (c.Look?.Uid ?? 0) == lookId) n++;
        return n;
    }

    /// <summary>FUN_1410b9d80 (@0x1410b9d80): 1 when a placed cube has the instance id.</summary>
    public int HasInstance(long uid)
    {
        foreach (var c in cubes.Values)
            if (!ReferenceEquals(c, MapCubeItem) && c.InstanceId == uid) return 1;
        return 0;
    }

    /// <summary>FUN_1410b82c0 (@0x1410b82c0, :517-527): a cube is attached to the cube at the key (fc8 has a non-empty map there).</summary>
    public bool HasAttached(int key) => attached.TryGetValue(key, out var m) && m.Count != 0;

    /// <summary>GetColumn (@0x1410b7fe0, :495-501): the keys of the cubes attached to the cube at the key, by side; empty
    /// without any.</summary>
    public IReadOnlyDictionary<int, int> AttachedTo(int key) => attached.TryGetValue(key, out var m) ? m : EmptySides;
    static readonly Dictionary<int, int> EmptySides = new();

    /// <summary>fd8's set of the group: the keys of its map cubes, null for a group with none (PlotBoundaryMarks walks it).</summary>
    internal HashSet<int> GroupKeySet(int group) => groupKeys.TryGetValue(group, out var set) ? set : null;

    /// <summary>fd8's groups, unordered (the walks that need std::map's order sort them).</summary>
    internal Dictionary<int, HashSet<int>>.KeyCollection Groups => groupKeys.Keys;

    /// <summary>FUN_1410d2da0 (@0x1410d2da0, :2082-2098): a map cube of the group (fd8) lies right under the cell.</summary>
    public bool GroupCellBelow(int group, (int X, int Y, int Z) cell)
    {
        if (!groupKeys.TryGetValue(group, out var set)) return false;
        foreach (int k in set)
        {
            var c = CubeCell.Unpack(k);
            if (c.X == cell.X && c.Y == cell.Y && c.Z + 1 == cell.Z) return true;
        }
        return false;
    }

    /// <summary>FUN_1410b8790 (@0x1410b8790, :563-587): <see cref="SupportCell"/>, then the cube at that cell
    /// (the function's GetCubeAtCell).</summary>
    public bool TrySupportCube((int X, int Y, int Z) cell, bool massive, out CubeTraits t, out (int X, int Y, int Z) at)
    {
        at = SupportCell(cell, massive);
        return TryCubeAtCell(at, out t);
    }

    /// <summary>
    /// FUN_1410b8790 (@0x1410b8790, cubemapinformationservice_3.cpp:563-587) as the client has it: down from
    /// <paramref name="cell"/> for up to the height + 1 cells with an owner (f2fc; 20 + 1 without, FUN_1410c3180), the first
    /// key of a map cube (f2b8, FUN_1410d2f40 :1155-1160) whose cube GetCubeByKey finds (in f98, not away in f1f8, :617-624)
    /// and that is in a massive construction (<paramref name="massive"/>, FUN_1408a07b0) or has a group (field50) stops the
    /// search. Returns that cell, else <paramref name="cell"/>; the function's GetCubeAtCell of it is the caller's
    /// (<see cref="HasCubeAtKey"/>, <see cref="TrySupportCube"/>).
    /// </summary>
    public (int X, int Y, int Z) SupportCell((int X, int Y, int Z) cell, bool massive)
    {
        int maxDrop = Owner != 0 ? Height : 20;
        var pt = cell;
        int drop = 0;
        while (drop++ <= maxDrop)
        {
            int key = CubeCell.Key(pt.X, pt.Y, pt.Z);
            if (mapCells.ContainsKey(key) && HasCubeAtKey(key) && traits.TryGetValue(key, out var c) && (massive || c.Group != 0))
                return pt;
            pt.Z--;
        }
        return cell;
    }

    /// <summary>
    /// FUN_1410b8980 (@0x1410b8980, :589-601): the lowest cube of the run under a cube with a kind: a cube with kind 0 at the
    /// cell gives none; else down while the next cube has the same group and a kind.
    /// </summary>
    public bool TryRunBase((int X, int Y, int Z) cell, out CubeTraits t, out (int X, int Y, int Z) at)
    {
        at = cell;
        if (!TryCubeAtCell(cell, out t)) return false;
        if (t.Kind == 0) return false;
        while (true)
        {
            var next = (cell.X, cell.Y, cell.Z - 1);
            if (!TryCubeAtCell(next, out var n) || n.Group != t.Group || n.Kind == 0) { at = cell; return true; }
            t = n;
            cell = next;
        }
    }

    /// <summary>FUN_1410ba440 (@0x1410ba440, :898-911): a side's angle (west 270, north 180, east 90, south 0; else 0).</summary>
    public static float DirectionToAngle(int dir) => dir switch { 1 => 270f, 2 => 180f, 3 => 90f, 4 => 0f, _ => 0f };

    /// <summary>
    /// VectorToDirection (@0x1410ba4a0, :914-930) of a rotation about z: FUN_140a01250's forward, compared for a dot of
    /// exactly 1 with west (1), north (2), east (3) and south (4); else 0. The forward of z degrees is (sin z, -cos z)
    /// (DirectionToAngle's inverse), so only a whole multiple of 90 gives a side.
    /// </summary>
    public static int VectorToDirection(float degrees)
    {
        if (degrees != MathF.Floor(degrees)) return 0;
        int d = (int)degrees % 360;
        if (d < 0) d += 360;
        return d switch { 270 => 1, 180 => 2, 90 => 3, 0 => 4, _ => 0 };
    }

    /// <summary>
    /// FUN_1410ba5f0 (@0x1410ba5f0, :4079-4140): the side an attachable build at the cell faces. An attachable cube at the cell
    /// keeps its rotation's side; else the reference yaw is rounded away from 0 to a multiple of 90 and its side starts a walk
    /// over { 0, 1, 2, 3, 4, 2, 3, 4 } of up to 4 entries: the first side whose neighbour (west x-1, north y+1, east x+1,
    /// south y-1) is a wall cube (field68) is the answer; else 0.
    /// </summary>
    public int AttachDirection((int X, int Y, int Z) cell, float refYaw)
    {
        if (TryCubeAtCell(cell, out var c) && c.Attachable != 0) return VectorToDirection(c.Rotation);
        float z = refYaw < 0 ? (int)((refYaw - 89f) / 90f) * 90f : (int)((refYaw + 89f) / 90f) * 90f;
        int start = VectorToDirection(z);
        int tries = 0;
        for (int i = start; tries < 4 && i < AttachWalk.Length; i++)
        {
            tries++;
            int dir = AttachWalk[i];
            var n = dir switch
            {
                1 => (cell.X - 1, cell.Y, cell.Z),
                2 => (cell.X, cell.Y + 1, cell.Z),
                3 => (cell.X + 1, cell.Y, cell.Z),
                4 => (cell.X, cell.Y - 1, cell.Z),
                _ => (int.MinValue, 0, 0),
            };
            if (dir != 0 && TryCubeAtCell(n, out var near) && near.Wall != 0) return dir;
        }
        return 0;
    }

    static readonly int[] AttachWalk = { 0, 1, 2, 3, 4, 2, 3, 4 };

    /// <summary>GetOwnerId (@0x1410c8030, :1313-1319): the plot owner of (group, floor) in the cube owner table (f138); 0 without one.</summary>
    public long OwnerIdOf(int group, int floor) => Plots.FindOwner(group, floor)?.OwnerId ?? 0;

    /// <summary>
    /// CubeMapInformationService::FUN_1410d2fb0 (@0x1410d2fb0, cubemapinformationservice_3.cpp:3525-3560): how many workbench
    /// cubes of the category the owner's plot holds. 0 without the field's UGC map (f218 = GetUGCMap(field id), :428). The map
    /// cubes' groups (fd8, a std::map, so the lowest group first) are walked to the first one whose owner in the cube owner
    /// table (FindCubeOwner(f138, group, f1b0)) is <paramref name="ownerId"/> and that f218 lists; its height is the house
    /// height indoors (f2fc), else the group's heightLimit. Every map cube key of that group counts the cells 1 to the height
    /// above it whose cube (GetCubeAtCell: none while away) has an item of the category (GetIconCode); then the walk stops.
    /// </summary>
    public int WorkbenchCount(long ownerId, int category, int mapId, bool indoor, Ms2.Formats.World.UgcMapTable ugcMaps, int fieldId,
        Func<int, int> iconCodeOf)
    {
        if (ugcMaps == null || !ugcMaps.HasMap(fieldId)) return 0;
        int group = 0;
        bool found = false;
        foreach (var g in groupKeys.Keys)
        {
            if (found && g >= group) continue;
            if (Plots.FindOwner(g, mapId) is not { } owner || owner.OwnerId != ownerId) continue;
            if (ugcMaps.GroupOf(fieldId, g) is not { }) continue;
            group = g;
            found = true;
        }
        if (!found) return 0;
        int height = indoor ? Height : ugcMaps.HeightLimitOf(fieldId, group);
        int count = 0;
        foreach (int key in groupKeys[group])
        {
            var c = CubeCell.Unpack(key);
            for (int h = 1; h <= height; h++)
                if (TryCubeItemAtKey(CubeCell.Key(c.X, c.Y, c.Z + h), out var item) && item != null && iconCodeOf(item.ItemId) == category)
                    count++;
        }
        return count;
    }

    /// <summary>
    /// FUN_1410d23f0 (@0x1410d23f0, :2101-2114): the build height of (group, floor): 0 without a row in the cube owner table;
    /// indoors (f208->IsIndoor) the house height (f2fc); outdoors the f218 group's heightLimit, f218 being the field's UGC
    /// map (<see cref="Ms2.Formats.World.UgcMapTable.HeightLimitOf"/>); null outdoors without the table.
    /// </summary>
    public int? HeightLimit(int group, int floor, bool indoor, Ms2.Formats.World.UgcMapTable ugcMaps = null, int fieldId = 0)
    {
        if (Plots.FindOwner(group, floor) == null) return 0;
        if (indoor) return Height;
        return ugcMaps?.HeightLimitOf(fieldId, group);
    }

    /// <summary>
    /// FUN_1410bb170 (@0x1410bb170, :3817-3851): the groups (field50) of the cubes around the pawn, each with its cube nearest
    /// the pawn. The base is the cube at the cell in front of the pawn at -150 (GetCellInFrontOfActor with 0, then
    /// GetCellPosition), else the one a cell up; none gives nothing. The box is the base's cell +-<paramref name="dxy"/> on x and
    /// y and +-<paramref name="dz"/> on z; a group's cube moves to a nearer one only when strictly nearer (the cell times 150).
    /// </summary>
    public void NearGroups(Vector3 pawn, float rotZ, int dxy, int dz, Dictionary<int, (int X, int Y, int Z)> into)
    {
        var at = CubeCell.Position(CubeCell.InFrontOf(pawn, rotZ, -150f, 0));
        var b = CubeCell.Of(at);
        if (!HasCubeAtKey(CubeCell.Key(b.X, b.Y, b.Z)))
        {
            at.Z += CubeCell.Size;
            b = CubeCell.Of(at);
            if (!HasCubeAtKey(CubeCell.Key(b.X, b.Y, b.Z))) return;
        }
        for (int x = b.X - dxy; x <= b.X + dxy; x++)
            for (int y = b.Y - dxy; y <= b.Y + dxy; y++)
                for (int z = b.Z - dz; z <= b.Z + dz; z++)
                {
                    int key = CubeCell.Key(x, y, z);
                    if (!HasCubeAtKey(key) || !traits.TryGetValue(key, out var t) || t.Group == 0) continue;
                    var cell = (x, y, z);
                    if (into.TryGetValue(t.Group, out var near)
                        && Vector3.Distance(pawn, CellPoint(cell)) >= Vector3.Distance(pawn, CellPoint(near))) continue;
                    into[t.Group] = cell;
                }
    }

    static Vector3 CellPoint((int X, int Y, int Z) c) => new(c.X * CubeCell.Size, c.Y * CubeCell.Size, c.Z * CubeCell.Size);

    /// <summary>FUN_1410ca900 (@0x1410ca900, :2324-2338): the (group, field) plot is the account's and its group holds map cubes
    /// (fd8 not empty).</summary>
    public bool OwnsGroupWithCubes(int group, int field, long accountId)
        => Plots.FindOwner(group, field) is { } o && o.OwnerId == accountId && groupKeys.TryGetValue(group, out var set) && set.Count != 0;

    /// <summary>The map cube cell nearest the middle of the lowest group whose plot (group, <paramref name="mapId"/>) the account
    /// owns (the lower key on a tie); false without one. The live harness stands the pc on its plot with it, so cells a few
    /// steps away are still on the plot.</summary>
    public bool OwnedPlotCell(long accountId, int mapId, out (int X, int Y, int Z) cell)
    {
        cell = default;
        if (OwnedPlotKeys(accountId, mapId) is not { } keys) return false;
        int x0 = int.MaxValue, y0 = int.MaxValue, x1 = int.MinValue, y1 = int.MinValue;
        foreach (int key in keys)
        {
            var k = CubeCell.Unpack(key);
            x0 = System.Math.Min(x0, k.X); y0 = System.Math.Min(y0, k.Y); x1 = System.Math.Max(x1, k.X); y1 = System.Math.Max(y1, k.Y);
        }
        int bestKey = int.MaxValue, bestD = int.MaxValue;
        foreach (int key in keys)
        {
            var k = CubeCell.Unpack(key);
            int d = System.Math.Abs(2 * k.X - x0 - x1) + System.Math.Abs(2 * k.Y - y0 - y1);
            if (d < bestD || (d == bestD && key < bestKey)) { bestD = d; bestKey = key; }
        }
        var c = CubeCell.Unpack(bestKey);
        cell = (c.X, c.Y, c.Z);
        return true;
    }

    /// <summary>The map cube keys of the lowest group whose plot (group, <paramref name="mapId"/>) the account owns, or null
    /// without one (the live harness keeps its cubes on them).</summary>
    public IReadOnlyCollection<int> OwnedPlotKeys(long accountId, int mapId)
    {
        int best = int.MaxValue;
        foreach (var g in groupKeys.Keys)
            if (g != 0 && g < best && groupKeys[g].Count != 0 && Plots.FindOwner(g, mapId) is { } o && o.OwnerId == accountId) best = g;
        return best == int.MaxValue ? null : groupKeys[best];
    }

    // f298: the cells the pc may ask the build mode from (FUN_1410cd440); refilled on each ask, kept to reuse its buckets
    readonly HashSet<int> buildCells = new();

    /// <summary>
    /// FUN_1410cd440 (@0x1410cd440, cubemapinformationservice_3.cpp:5724-5808): f298 cleared, then for each map cube group
    /// (fd8) but 0 with a plot owner (FindCubeOwner(f138, group, f1b0), <paramref name="mapId"/>) whose group the field's UGC
    /// map has with sellType 0 (FUN_1408a0890) and whose owner is the account, the house owner (IsHousingOwner) or the second
    /// owner (FUN_140930d20, <paramref name="housingOrSecondOwner"/>): every group key's cube (GetCubeAtCell), indoors only
    /// at or past the area box's low corner (p300), one cell lower unless it is ground (field44 1), marks the 3 x 3 cells
    /// around it from one below up to the height + 1 (the house height indoors, the group's heightLimit outdoors, 0
    /// without it). The marks are what <see cref="InBuildCells"/> reads.
    /// STILL-OPEN: p300 before any area rule (no <see cref="Bounds"/>): the indoor corner test is skipped then.
    /// </summary>
    public void RebuildBuildCells(long accountId, Func<long, bool> housingOrSecondOwner, int mapId, bool indoor,
        Ms2.Formats.World.UgcMapTable ugcMaps, int fieldId)
    {
        buildCells.Clear();
        foreach (var (group, keys) in groupKeys)
        {
            if (group == 0 || Plots.FindOwner(group, mapId) is not { } owner) continue;
            if (ugcMaps?.SellTypeOf(fieldId, group) is not 0) continue;
            if (owner.OwnerId != accountId && housingOrSecondOwner?.Invoke(owner.OwnerId) != true) continue;
            int top = (indoor ? Height : ugcMaps.HeightLimitOf(fieldId, group)) + 2;
            foreach (int key in keys)
            {
                var cell = CubeCell.Unpack(key);
                if (!traits.TryGetValue(key, out var t)) continue;
                if (indoor && Bounds is { } b && !(cell.X >= b.MinX && cell.Y >= b.MinY && cell.Z >= b.MinZ)) continue;
                if (mapCells.TryGetValue(key, out var mc)) cell = mc.Cell;   // pCube->position
                if (t.Kind != 1) cell.Z--;
                for (int dz = -1; dz < top; dz++)
                    for (int dx = -1; dx <= 1; dx++)
                        for (int dy = -1; dy <= 1; dy++)
                            buildCells.Add(CubeCell.Key(cell.X + dx, cell.Y + dy, cell.Z + dz));
            }
        }
    }

    /// <summary>
    /// FUN_1410cdd80 (@0x1410cdd80, cubemapinformationservice_3.cpp:2340-2353) with no distance and the zero offset
    /// (DAT_143ab2398), as MyPC::FUN_14152feb0 asks it (mypc.cpp:4163): the cell of FUN_1410b7ba0's point (snap 0, so the
    /// facing does not move it: the point moved by half a cell on x and y, <see cref="CubeCell.InFrontOf"/>) is one of the
    /// last <see cref="RebuildBuildCells"/>. The debug pass (DAT_143ae0fb4) and the massive construction pass are the caller's.
    /// </summary>
    public bool InBuildCells(Vector3 pcPoint) => InBuildCells(pcPoint, 0f, 0f, 0);

    /// <summary>
    /// FUN_1410cdd80 (@0x1410cdd80, cubemapinformationservice_3.cpp:2340-2353) without its debug (DAT_143ae0fb4) and massive
    /// construction (FUN_1408a07b0) passes, which are the caller's: FUN_1410b7ba0(<paramref name="from"/>, the rotation,
    /// -<paramref name="dist"/>, snap 0) (<see cref="CubeCell.InFrontOf"/>, the rotation does not move a snap 0 point), its
    /// cell (FUN_1408a1430) raised by <paramref name="dz"/> cells, is one of the last <see cref="RebuildBuildCells"/> (f298).
    /// The lift step and the construction guide's move ask it with 200 (cubecraft_2.cpp:1440-1443, cubecraft_1.cpp:874).
    /// </summary>
    public bool InBuildCells(Vector3 from, float rotZDegrees, float dist, int dz)
    {
        var c = CubeCell.Of(CubeCell.InFrontOf(from, rotZDegrees, -dist, 0));
        return buildCells.Contains(CubeCell.Key(c.X, c.Y, c.Z + dz));
    }

    /// <summary>FUN_1410cdf60 (@0x1410cdf60, cubemapinformationservice_3.cpp:1625-1631): the cell <paramref name="cell"/>
    /// moved by <paramref name="dz"/> cells is one of the last <see cref="RebuildBuildCells"/> (f298); no debug or massive
    /// pass. The lift step asks it with the cell in front at the lift (cubecraft_2.cpp:1447-1450).</summary>
    public bool InBuildCells((int X, int Y, int Z) cell, int dz) => buildCells.Contains(CubeCell.Key(cell.X, cell.Y, cell.Z + dz));

    /// <summary>
    /// FUN_1410d27c0 (@0x1410d27c0, :4603-4665): the first group in fd8's (ascending) order whose (group, field) plot is the
    /// owner's and that the field's UGC map has (<paramref name="groupRow"/>) gives the limit (<paramref name="limitOf"/>) and
    /// the count: over the group's cells, each (x, y) once from its lowest key, the cubes 1 to the height above it that <paramref name="counts"/>
    /// takes; the height is the house's indoors, the group's heightLimit outdoors. Without the map's table: 0 / 0 (false).
    /// True when the limit is above the count.
    /// </summary>
    public bool PlaceCount<TGroup>(long owner, int field, bool indoor, Func<int, TGroup> groupRow, Func<TGroup, int> heightOf,
        Func<TGroup, int> limitOf, Func<int, bool> counts, out int count, out int limit) where TGroup : class
    {
        count = limit = 0;
        int best = int.MaxValue;
        TGroup row = null;
        foreach (var (group, _) in groupKeys)
            if (group < best && Plots.FindOwner(group, field) is { } o && o.OwnerId == owner && groupRow(group) is { } r)
            {
                best = group;
                row = r;
            }
        if (row == null) return false;
        int height = indoor ? Height : heightOf(row);
        limit = limitOf(row);
        // fd8's set is a std::set<int>: of a column's keys the client takes the smallest, ours holds them in the map's order
        var columns = new Dictionary<int, int>();
        foreach (int key in groupKeys[best])
            if (!columns.TryGetValue(key & 0xffff, out int first) || key < first) columns[key & 0xffff] = key;
        foreach (int key in columns.Values)
        {
            var c = CubeCell.Unpack(key);
            for (int h = 1; h <= height; h++)
                if (TryCubeItemAtKey(CubeCell.Key(c.X, c.Y, c.Z + h), out var item) && counts(item.ItemId)) count++;
        }
        return limit > 0 && limit > count;
    }

    /// <summary>
    /// FUN_1410d2590 (@0x1410d2590, :2152-2180): the cell lies within the build height above its support. A height of 0
    /// passes. Else the support is FUN_1410b8790 of the cell below for a craft mode other than 2, FUN_1410b8980 for mode 2;
    /// none fails. Its cell, one lower unless it is ground (field44 1), must not lie above the cell, nor the cell more than
    /// the height above it. Null when the height is open (<see cref="HeightLimit"/>). The caller has checked the local pc
    /// and its craft (:2160-2163).
    /// </summary>
    public bool? HeightOk((int X, int Y, int Z) pt, int group, int floor, bool indoor, int craftMode, bool massive,
        Ms2.Formats.World.UgcMapTable ugcMaps = null, int fieldId = 0)
    {
        var below = (pt.X, pt.Y, pt.Z - 1);
        if (HeightLimit(group, floor, indoor, ugcMaps, fieldId) is not int height) return null;
        if (height == 0) return true;
        bool found = craftMode != 2 ? TrySupportCube(below, massive, out var c, out var at) : TryRunBase(below, out c, out at);
        if (!found) return false;
        int z = at.Z;
        if (c.Kind != 1) z--;
        if (z > pt.Z) return false;
        if (z + height < pt.Z) return false;
        return true;
    }

    /// <summary>The f2b8 keys: every map cube FUN_1410c1330 took (the house floor and the rest of the map's cube props).</summary>
    public IReadOnlyCollection<int> MapCellKeys => mapCells.Keys;

    /// <summary>The f2b8 record at the key: the map cube's entity cell and position.</summary>
    public bool TryMapCell(int key, out (int X, int Y, int Z) cell, out Vector3 position)
    {
        bool found = mapCells.TryGetValue(key, out var c);
        (cell, position) = c;
        return found;
    }

    /// <summary>
    /// The pullable object weapon cube at the key (PullObjectWeaponAction::FUN_140959eb0's per-cube tests, actionkeyobject.cpp
    /// :1850-1872): the map's own cube there (an entity, not placed by a player: field48 0) with IsObjectWeapon and IsVisible, no
    /// group (field50 0). <paramref name="position"/> is Cube::GetWorldPosition (@0x1408b5370, ugcmapoptions.cpp:530-534):
    /// FUN_1408a15b0 of the cube's cell, each axis the cell times 150, not the entity's own position; <paramref name="range"/>
    /// is its ObjectWeaponActiveDistance. STILL-OPEN: field78 is not modelled (only the Cube constructor writes it in the source).
    /// </summary>
    public bool TryPullableWeapon(int key, out Vector3 position, out float range)
    {
        position = default;
        range = 0f;
        if (!IsMapCubeAt(key) || away.ContainsKey(key) || !mapTraits.TryGetValue(key, out var t) || t.Placed || t.Group != 0) return false;
        if (!t.Weapon || !IsVisible(key, t) || !mapCells.TryGetValue(key, out var c)) return false;
        position = new Vector3(c.Cell.X * CubeCell.Size, c.Cell.Y * CubeCell.Size, c.Cell.Z * CubeCell.Size);
        range = t.ActiveDistance;
        return true;
    }

    /// <summary>PullObjectWeaponAction::vfunc_2's send gate (@0x14095a730, actionkeyobject.cpp:1936-1949): the cube's
    /// ObjectWeaponItemCode (0xe52a2848) is found (PropertyResult_OK) or not empty, which with the flat default means the
    /// entity's model has the property at all.</summary>
    public bool PullSends(int key) => mapTraits.TryGetValue(key, out var t) && t.WeaponItemCode;

    /// <summary>GetCubeByKey's cube has a weapon (OnResponseCube 0x11, scenestategame.cpp:10149-10165): the map's own cube at the
    /// key is an object weapon, visible or not, and not away (GetCubeByKey misses an away cube, :621-622).</summary>
    public bool IsWeaponCube(int key) => IsMapCubeAt(key) && !away.ContainsKey(key) && mapTraits.TryGetValue(key, out var t) && t.Weapon;

    /// <summary>The cube entity's IsVisible (0xa0b6b179): the one the away or the return set, else the entity's own.</summary>
    public bool IsVisible(int key, CubeTraits t) => visibleSet.TryGetValue(key, out var v) ? v : t.Pullable;

    /// <summary>The keys of the map's object weapon cubes (IsObjectWeapon), in the order the map gave them.</summary>
    public IReadOnlyList<int> WeaponKeys => weaponKeys;
    readonly List<int> weaponKeys = new();

    /// <summary>The key holds the map's own cube (cleared item, FUN_1410c1330 or FUN_1410be0c0), not a placed one.</summary>
    public bool IsMapCubeAt(int key) => cubes.TryGetValue(key, out var item) && ReferenceEquals(item, MapCubeItem);

    /// <summary>The keys of the placed cubes (every key CreateCube filled, not the map's own cubes).</summary>
    public IReadOnlyCollection<int> PlacedKeys => rotations.Keys;

    /// <summary>A placed cube's rotation about z in degrees (CreateCube's spCube->fieldD4 from the answer's rotation, then
    /// FUN_1410c2840's); false for no placed cube.</summary>
    public bool TryRotation(int key, out float degrees) => rotations.TryGetValue(key, out degrees);

    /// <summary>The house owner (f1c0, FUN_1410c31a0 from LoadUgcMap's info); 0 outside a house. IsCellInBounds
    /// tests only with an owner.</summary>
    public long Owner { get; private set; }
    /// <summary>The area (f2f8) and height (f2fc), LoadUgcMap's info (defaults 10 and 5) and the resize answers.</summary>
    public int Area { get; private set; } = 10;
    public int Height { get; private set; } = 5;
    /// <summary>The area's cell box (p300 / p30c) of the last <see cref="ApplyArea"/>; null before it or without map cubes.</summary>
    public HomeAreaBounds? Bounds { get; private set; }

    /// <summary>OnLoadUgcMap, either mode (scenestategame.cpp:2243-2264 and :2292-2310): the owner, area and height setters
    /// (FUN_1410c31a0, FUN_1410c3490, FUN_1410c34d0) and the plot mode (FUN_1410c3630, nF), then, with the house info,
    /// FUN_1410c3670.</summary>
    public void SetHome(long owner, int area, int height, bool hasInfo, int plotMode = 0)
    {
        bool ownerChanged = owner != Owner;
        Owner = owner;
        PlotMode = plotMode;
        Area = area;
        Height = height;
        revision++;
        if (ownerChanged) OwnerChanged?.Invoke();
        if (hasInfo) ApplyArea();
    }

    /// <summary>The resize answers (ResponseCube 0x25 / 0x26 area, 0x2c / 0x2d height, 0x3e both; scenestategame.cpp:10411-10550):
    /// a changed value is set and FUN_1410c3670 runs; an unchanged one does nothing. True when the rule ran.</summary>
    public bool Apply(ResponseCubeResize m)
    {
        if (m == null || m.Error != 0) return false;
        bool changed = false;
        if (m.Area is byte a && a != Area) { Area = a; changed = true; }
        if (m.Height is byte h && h != Height) { Height = h; revision++; changed = true; }
        if (changed) ApplyArea();
        return changed;
    }

    /// <summary>FUN_1410c3670 (@0x1410c3670, :4733-4796): the box from the f2b8 keys and the area (<see cref="HomeArea.Bounds"/>),
    /// then <see cref="AreaApplied"/> for the layers that show, hide and wall.</summary>
    public void ApplyArea()
    {
        Bounds = HomeArea.Bounds(mapCells.Keys, Area);
        AreaApplied?.Invoke();
    }

    /// <summary>
    /// FUN_1410c3670's tail (cubemapinformationservice_3.cpp:4787-4794): when the house owner (f1c0) is the account, the house
    /// owner (IsHousingOwner) or the second owner (FUN_140930d20, <paramref name="housingOrSecondOwner"/>) and the local pc is
    /// in cube mode with an active craft (<paramref name="activeCraftMode"/>, MyPC::GetActiveCubeCraft's GetMode) that is not
    /// the lift's mode 2, the rule rebuilds the build cells (FUN_1410cd440, <see cref="RebuildBuildCells"/>). The client reads
    /// the craft's mode without a null test; no active craft here runs nothing.
    /// FUN_1410cc160(0) and (1) run after that: the build guide lines go down and up again (<see cref="PlotBuildGuides"/>).
    /// </summary>
    public bool AreaRuleRebuildsBuildCells(long accountId, Func<long, bool> housingOrSecondOwner, bool inCubeMode, int? activeCraftMode)
        => (Owner == accountId || housingOrSecondOwner?.Invoke(Owner) == true) && inCubeMode && activeCraftMode is int mode && mode != 2;

    /// <summary>IsCellInBounds (@0x1410d2730, :1251-1259): in bounds without an owner; with one, inside the area box (x, y).</summary>
    public bool IsCellInBounds(int x, int y) => Owner == 0 || (Bounds is { } b && b.Holds(x, y));

    /// <summary>The cube at the f2b8 key is shown, with its collision, by the last area rule: FUN_1410c3670 tests the key's
    /// cell against p300 / p30c directly (:4751), with or without an owner. Before any rule ran every cube is shown.</summary>
    public bool ShowsMapCell(int key)
    {
        if (Bounds is not { } b) return true;
        var (x, y, _) = CubeCell.Unpack(key);
        return b.Holds(x, y);
    }

    /// <summary>A placed cube made at an f2b8 key draws only when IsCellInBounds holds (FUN_1410d0e30, :3741-3753: instancing
    /// off and IsVisible false, its collision kept). STILL-OPEN: the test skips keys in fb8, which ours does not keep.</summary>
    public bool DrawsPlacedAt(int key)
    {
        if (!mapCells.ContainsKey(key)) return true;
        var (x, y, _) = CubeCell.Unpack(key);
        return IsCellInBounds(x, y);
    }

    /// <summary>The cube whose box holds <paramref name="ms2Point"/> (a point just inside a hit surface, MS2 axes), as its
    /// cell: the stand-in for GetCubeByEntity on the ray's hit entity. A cube fills 150 x 150 around its position and 150 up
    /// from it.</summary>
    public (int X, int Y, int Z)? CubeAt(Vector3 ms2Point)
    {
        var k = CubeCell.Of(ms2Point);
        const float h = CubeCell.Size / 2;
        for (int dx = -1; dx <= 1; dx++)
        for (int dy = -1; dy <= 1; dy++)
        for (int dz = -1; dz <= 1; dz++)
        {
            var cell = (k.X + dx, k.Y + dy, k.Z + dz);
            if (mapEntities.TryGetValue(cell, out var c) && Holds(c, ms2Point, h)) return cell;
            if (cubeEntities.TryGetValue(cell, out c) && IsProp(cell) && Holds(c, ms2Point, h)) return cell;
        }
        return null;
    }

    /// <summary>GetCubeByEntity (@0x1410b8e60, :684-697) on the entity a ray hit, by its cell key, and that cube's Position property
    /// (MS2 axes); null when the cell has no cube with its field70 set. The key keeps the low byte of each axis: the cell is the
    /// one of that key nearest to <paramref name="hit"/>. Of two map cubes at one cell only the first is a cube in the client; here
    /// both give the first one's position.</summary>
    public Vector3? PositionOf(int key, Vector3 hit)
    {
        var (x, y, z) = CubeCell.Unpack(key);
        var at = CubeCell.Of(hit);
        var cell = (Near(x, at.X), Near(y, at.Y), Near(z, at.Z));
        if (mapEntities.TryGetValue(cell, out var p)) return p;
        return cubeEntities.TryGetValue(cell, out p) && IsProp(cell) ? p : null;
        static int Near(int low, int to) => low + 256 * (int)MathF.Round((to - low) / 256f);
    }

    static bool Holds(Vector3 c, Vector3 p, float h)
        => MathF.Abs(p.X - c.X) <= h && MathF.Abs(p.Y - c.Y) <= h && p.Z >= c.Z && p.Z <= c.Z + CubeCell.Size;

    /// <summary>FUN_1410b9080: the cube at a cell offset (x, y, z signed bytes) from another, or null; a placed cube only with its
    /// item's cubeProp (:675-678).</summary>
    public (int X, int Y, int Z)? Neighbour((int X, int Y, int Z) cell, int dx, int dy, int dz)
    {
        var n = (cell.X + dx, cell.Y + dy, cell.Z + dz);
        return mapEntities.ContainsKey(n) || cubeEntities.ContainsKey(n) && IsProp(n) ? n : null;
    }

    /// <summary>A placed cube answers the entity, neighbour and ray lookups only with its item's install cubeProp (the cube's field70,
    /// <see cref="CubeTraits.CubeProp"/>).</summary>
    bool IsProp((int X, int Y, int Z) cell)
        => traits.TryGetValue(CubeCell.Key(cell.X, cell.Y, cell.Z), out var t) && t.CubeProp != 0;

    /// <summary>The cube's entity position (MS2 axes). STILL-OPEN: a cell with both a map prop and a created cube gives the
    /// map prop's (the client's ray hits one entity; the lookups here go by cell).</summary>
    public Vector3 EntityPosition((int X, int Y, int Z) cell) => mapEntities.TryGetValue(cell, out var p) ? p : cubeEntities[cell];

    /// <summary>HasCubeAtKey (@0x1410b7ed0, :480-487): a cube is at the key and not away (f1f8, <see cref="SendAway"/>).</summary>
    public bool HasCubeAtKey(int key) => cubes.ContainsKey(key) && !away.ContainsKey(key);

    /// <summary>GetCubeByKey (@0x1410b8b00, :617-624)->item: none while the cube is away (f1f8, :621-622).</summary>
    public bool TryCubeItemAtKey(int key, out CubeItemInfo item)
    {
        if (away.ContainsKey(key)) { item = null; return false; }
        return cubes.TryGetValue(key, out item);
    }

    // f1f8: the cubes sent away until their respawn tick (Unk_CMISCubeTimer: a Timer started on the server tick, with the
    // entity's IsStatic and Transparency read at the hide, m_bFlagA / m_bFlagB; null: the entity's own value then)
    readonly Dictionary<int, (int Start, uint Period, bool? Static, bool? Transparency)> away = new();
    // the run-time IsVisible (0xa0b6b179), IsStatic (0x2a7fd9f4) and Transparency (0x9004569a) set on a cube's entity
    // (SetCachedBoolProperty); a key without a row has its entity's own value. They go with the cube's entity
    readonly Dictionary<int, bool> visibleSet = new(), staticSet = new(), transparencySet = new();
    readonly List<int> back = new();

    /// <summary>The IsStatic (0x2a7fd9f4) set on the cube's entity at run time; null: the entity's own value.</summary>
    public bool? StaticSet(int key) => staticSet.TryGetValue(key, out var v) ? v : null;
    /// <summary>The Transparency (0x9004569a) set on the cube's entity at run time; null: the entity's own value.</summary>
    public bool? TransparencySet(int key) => transparencySet.TryGetValue(key, out var v) ? v : null;
    /// <summary>SetCachedBoolProperty(0xa0b6b179) on the map cube's entity from a trigger cube event (TriggerObjectCube::vfunc_2,
    /// FUN_140b60e10, triggeractioncli.cpp:818-822): the IsVisible the pull and the mouse pick read (<see cref="TryPullableWeapon"/>);
    /// nothing without a map cube at the key (a key whose map cube was removed or replaced holds another entity or none; the
    /// trigger's entity left with it, <see cref="Remove"/>).</summary>
    public void SetVisible(int key, bool value) { if (IsMapCubeAt(key)) visibleSet[key] = value; }
    /// <summary>SetCachedBoolProperty(0x2a7fd9f4) on the cube's entity: nothing without a cube at the key. The set item and
    /// house effects set it false before they start (cubemapinformationservice_3.cpp:2948-2949 and
    /// :5124-5125, <see cref="CubeSetEffects"/>).
    /// STILL-OPEN: the client's other writers on a cube (an alpha animation, alphaanimation.cpp:582 and :614, and the hardware
    /// instancing, hardwareinstancingservice.cpp:647, :698 and :733) are not ported to call it, and no port layer reads it yet.</summary>
    public void SetStatic(int key, bool value) { if (cubes.ContainsKey(key)) staticSet[key] = value; }
    /// <summary>SetCachedBoolProperty(0x9004569a) on the cube's entity: nothing without a cube at the key. The writer is the
    /// vibrate objects' (entityvibrator.cpp:168-171, :262-264, :584-586, through <see cref="FieldVibrates.SetTransparency"/>),
    /// and the camera fade's new fades read it (bgtransparencymgr.cpp:498-500, <see cref="FieldVibrates.TransparencyOf"/>).</summary>
    public void SetTransparency(int key, bool value) { if (cubes.ContainsKey(key)) transparencySet[key] = value; }

    /// <summary>The keys away now (in f1f8), for a layer that attaches after a 0x11 or a 0x1b.</summary>
    public Dictionary<int, (int Start, uint Period, bool? Static, bool? Transparency)>.KeyCollection AwayKeys => away.Keys;

    /// <summary>The cube at the key is away (in f1f8): GetCubeByKey and HasCubeAtKey do not see it.</summary>
    public bool IsAway(int key) => away.ContainsKey(key);

    /// <summary>The cubes away now.</summary>
    public int AwayCount => away.Count;

    /// <summary>
    /// FUN_1410caf20 (@0x1410caf20, cubemapinformationservice_3.cpp:3135-3160), for the cube GetCubeByKey found at the key
    /// (ResponseCube 0x11 for a weapon cube, scenestategame.cpp:10156-10158; 0x1b for each listed cube, :10195-10204): nothing
    /// when it is away already; else its instance and IsVisible go off, a Timer of <paramref name="respawnTick"/> minus the
    /// server tick starts (Timer::Start's unsigned period: 0 never expires, a tick already past is a period of ~49 days), and a
    /// cube whose field44 is not ground (1) leaves collision (group 5). <see cref="Changed"/> raises
    /// <see cref="CubeChangeKind.Away"/>. The entity's IsStatic and Transparency at the hide are kept for the return
    /// (:3151-3152). False when nothing changed.
    /// </summary>
    public bool SendAway(int key, int respawnTick, int serverTick)
    {
        if (!cubes.TryGetValue(key, out var item) || away.ContainsKey(key)) return false;
        revision++;
        away[key] = (serverTick, unchecked((uint)(respawnTick - serverTick)), StaticSet(key), TransparencySet(key));
        visibleSet[key] = false;
        Changed?.Invoke(new CubeChange(CubeChangeKind.Away, key, item, 0f));
        return true;
    }

    /// <summary>
    /// FUN_1410c9db0 (@0x1410c9db0, :3639-3676) in CubeMapInformationService::OnTick (:4852): every away cube whose Timer
    /// expired (a period and elapsed &gt;= period, timer.cpp:167-172) comes back in the client's order: Transparency and IsStatic
    /// take the values kept at the hide (:3648-3649); a ground cube (field44 1) plays the common resource's m_strCubeEffect
    /// (regenerate_Cube, <see cref="RegenerateEffectKey"/>) at its entity, object kind 7 (<see cref="CubeChangeKind.Regenerate"/>,
    /// :3652-3658); its instance and IsVisible go on and a non-ground cube takes its PropCollisionGroup again
    /// (<see cref="CubeChangeKind.Back"/>). Returns how many came back. 0 B per call.
    /// </summary>
    public int TickAway(int serverTick)
    {
        if (away.Count == 0) return 0;
        back.Clear();
        foreach (var (key, t) in away)
            if (t.Period != 0 && unchecked((uint)(serverTick - t.Start)) >= t.Period) back.Add(key);
        for (int i = 0; i < back.Count; i++)
        {
            int key = back[i];
            away.Remove(key, out var was);
            revision++;
            Restore(transparencySet, key, was.Transparency);
            Restore(staticSet, key, was.Static);
            visibleSet[key] = true;
            if (!cubes.TryGetValue(key, out var item)) continue;
            if (traits.TryGetValue(key, out var t) && t.Kind == 1) Changed?.Invoke(new CubeChange(CubeChangeKind.Regenerate, key, item, 0f));
            Changed?.Invoke(new CubeChange(CubeChangeKind.Back, key, item, 0f));
        }
        return back.Count;
    }

    static void Restore(Dictionary<int, bool> set, int key, bool? value)
    {
        if (value is { } v) set[key] = v;
        else set.Remove(key);
    }

    /// <summary>The commonResource key of m_strCubeEffect (CommonResource +0x308, commonresource.cpp:175): the effect a ground
    /// cube plays when it comes back.</summary>
    public const string RegenerateEffectKey = "regenerate_Cube";

    /// <summary>The commonResource key of m_strRemoveEffect (CommonResource +0x2a0, commonresource.cpp:162): FUN_1410c1910
    /// (cubemapinformationservice_3.cpp:5226-5230) inserts it at each placed cube's entity as the cube leaves (object kind 7),
    /// a plot release's clear included.</summary>
    public const string RemoveEffectKey = "remove_Cube";

    /// <summary>OnResponseCube 0x11 with error 0 (scenestategame.cpp:10153-10158): the answer's cube, when GetCubeByKey finds it
    /// and it has a weapon, takes the answer's value as its weapon's respawn tick (ObjectWeaponInfo +0x1c, :10159,
    /// <see cref="WeaponRespawnTick"/>) and goes away until it, whichever pc lifted it. Run after the pc's hold, which looks
    /// the same cube up. True when it went away.</summary>
    public bool AwayOnHold(ResponseCubeHeldItem m, int serverTick)
    {
        if (m is not { Mode: ResponseCubeHeldItem.ModeHold, Error: 0 } || !IsWeaponCube(m.CubeKey)) return false;
        weaponTicks[m.CubeKey] = m.Value;
        return SendAway(m.CubeKey, m.Value, serverTick);
    }

    // ObjectWeaponInfo +0x1c of each weapon cube a 0x11 named (the ctor's 0 for the others, ugcmapoptions.cpp:330); the cube
    // keeps it while away (FUN_1410caf20 leaves fa8 alone) and a new cube at the key starts again at 0
    readonly Dictionary<int, int> weaponTicks = new();

    /// <summary>The weapon's respawn tick of the map's weapon cube at the key (ObjectWeaponInfo +0x1c, set only by
    /// ResponseCube 0x11, scenestategame.cpp:10159), away or not; null when the cube has no weapon (Cube::weapon is made only
    /// for an IsObjectWeapon entity, cubemapinformationservice_3.cpp:4000-4003).</summary>
    public int? WeaponRespawnTick(int key)
    {
        if (!IsMapCubeAt(key) || !mapTraits.TryGetValue(key, out var t) || !t.Weapon) return null;
        return weaponTicks.TryGetValue(key, out int tick) ? tick : 0;
    }

    /// <summary>
    /// WorldService::FUN_141bc3560's weapon test on a vibrate object (worldservice_1.cpp:9194-9199): FindCubeByEntityRef of
    /// its entity (<see cref="RainCubeHeights.IsCubeEntity"/>, which sees an away cube too) has a weapon whose respawn tick is
    /// past <paramref name="serverTick"/> (unsigned, as the u32 field reads), so the tag pass skips the object.
    /// </summary>
    public bool WeaponRespawning(FieldVibrates.Entry e, int serverTick)
    {
        // the cell's weapon tick first (dictionary reads); the entity test (mixin names) only for a cell whose weapon waits
        var (x, y, z) = RainCubeHeights.Cell(e.Position);
        return WeaponRespawnTick(CubeCell.Key(x, y, z)) is { } tick && unchecked((uint)tick) > unchecked((uint)serverTick)
            && RainCubeHeights.IsCubeEntity(e, this);
    }

    /// <summary>The cube keeps its collision while away: its field44 is ground (1), FUN_1410caf20 :3154 / FUN_1410c9db0 :3666.</summary>
    public bool AwayCollides(int key) => traits.TryGetValue(key, out var t) && t.Kind == 1;

    /// <summary>
    /// CSceneStateGame::OnResponseCube 0xa and 0xf with error 0 (scenestategame.cpp:9984-10011, :10102-10121): the answer's
    /// cell (FUN_1408a0400, then FUN_1408a03c0 in the service) to <see cref="Place"/> or <see cref="Replace"/>. An error
    /// answer changes no cube. True when a cube was added.
    /// </summary>
    public bool Apply(ResponseCubePlace m, Func<int, bool> itemExists)
    {
        if (m == null || m.Error != 0) return false;
        var (x, y, z) = CubeCell.Unpack(m.Cell);
        int key = CubeCell.Key(x, y, z);
        if (m.Mode == ResponseCubePlace.ModePlace) return Place(key, m.Item, itemExists, m.Rotation, m.Group, m.Floor, m.House, m.NoticeText, m.NoticeType, m.Liftable);
        if (m.Mode == ResponseCubePlace.ModeReplace) return Replace(key, m.Item, itemExists, m.Rotation, m.House, m.Liftable);
        return false;
    }

    /// <summary>
    /// FUN_1410c4850 (@0x1410c4850, :2706-2726), ResponseCube 0xa with error 0: nothing without an item; else, when the
    /// item data table has the item (FUN_1410b77e0 @0x1410b77e0, :1674-1700), CreateCube (:2599-2703), which refuses a key
    /// f98 already holds and an item without data. The cube takes the answer's group, floor and house (field50 / 54 / D8).
    /// True when a cube was added.
    /// </summary>
    public bool Place(int key, CubeItemInfo item, Func<int, bool> itemExists, float rotation = 0, int group = 0, int floor = 0, int house = 0,
        string noticeText = null, byte noticeType = 0, bool lift = false)
    {
        if (item == null) return false;
        if (!itemExists(item.ItemId)) return false;
        return Create(key, item, itemExists, rotation, group, floor, house, noticeText, noticeType, lift);
    }

    /// <summary>
    /// FUN_1410c4e20 (@0x1410c4e20, :2750-2777), ResponseCube 0xf with error 0: nothing without an item or without a cube
    /// at the cell (GetCubeAtPoint, which is GetCubeByKey and so misses an away cube; the client logs "Not Exist ReplaceCube"); else the cube is removed (FUN_1410c1910 with
    /// 1, :5190-5216: f98 erase, with its entity) and, when the item data table has the new item, CreateCube adds it. True when a cube was
    /// added. The new cube keeps the old one's group and floor (spCube->field50 / 54, :2768) and takes the answer's house.
    /// </summary>
    public bool Replace(int key, CubeItemInfo item, Func<int, bool> itemExists, float rotation = 0, int house = 0, bool lift = false)
    {
        if (item == null) return false;
        if (!traits.TryGetValue(key, out var old) || away.ContainsKey(key)) return false;
        Remove(key);
        if (!itemExists(item.ItemId)) return false;
        return Create(key, item, itemExists, rotation, old.Group, old.Floor, house, lift: lift);
    }

    /// <summary>
    /// Whether a ResponseCube 0xa or 0xf answer marks the design changed (FUN_1410d54f0(true), see Ms2.Net.CubeMapInfo.SetDesignChanged);
    /// read before <see cref="Apply(ResponseCubePlace, Func{int, bool})"/> changes the cell. Both need error 0, an item and the
    /// timer flag (f248, FUN_1410cb900, <paramref name="timerEnabled"/>). Place (FUN_1410c4850, cubemapinformationservice_3.cpp:2717-2722):
    /// when the item data table has the item (the CreateCube branch) and the plot mode (f330) is 1 or 3 (FUN_1410c3600).
    /// Replace (FUN_1410c4e20, :2757-2772): a cube at the cell (GetCubeAtPoint, so not an away one) that a player placed (field48)
    /// marks it on its removal, and a new item the table has on its CreateCube; both only in plot mode 1 (FUN_1410c35c0).
    /// STILL-OPEN: the place answer's f2e0 branch (FUN_1410bca70, :2713), which sets nothing, is not kept here.
    /// </summary>
    public bool MarksDesignChanged(ResponseCubePlace m, Func<int, bool> itemExists, bool timerEnabled)
    {
        if (m == null || m.Error != 0 || m.Item == null || !timerEnabled) return false;
        var (x, y, z) = CubeCell.Unpack(m.Cell);
        int key = CubeCell.Key(x, y, z);
        if (m.Mode == ResponseCubePlace.ModePlace) return (PlotMode == 1 || PlotMode == 3) && itemExists(m.Item.ItemId);
        if (m.Mode != ResponseCubePlace.ModeReplace || PlotMode != 1) return false;
        if (!traits.TryGetValue(key, out var old) || away.ContainsKey(key)) return false;
        return old.Placed || itemExists(m.Item.ItemId);
    }

    /// <summary>
    /// Whether a ResponseCube 0xc answer marks the design changed (FUN_1410c4b50, cubemapinformationservice_3.cpp:2733-2741): error 0,
    /// a player-placed cube at the cell (fb8, the f98 cubes with field48 set), plot mode 1 (FUN_1410c35c0) and the timer flag (f248).
    /// Read before <see cref="Apply(ResponseCubeRemove)"/>.
    /// </summary>
    public bool MarksDesignChanged(ResponseCubeRemove m, bool timerEnabled)
    {
        if (m == null || m.Error != 0 || PlotMode != 1 || !timerEnabled) return false;
        var (x, y, z) = CubeCell.Unpack(m.Cell);
        return traits.TryGetValue(CubeCell.Key(x, y, z), out var t) && t.Placed;
    }

    /// <summary>FUN_1410b8c90 (fa8, the cubes by entity) for a placed cube's entity: the traits of the player-placed cube whose
    /// item instance is <paramref name="uid"/> (a fitting doll's cube carries the doll's instance id); false without one.
    /// STILL-OPEN: the cube's own uid (m_nOwnerId, +0x18, the i64 the place answer reads before its CubeItemInfo) is not kept;
    /// ours matches the CubeItemInfo instance id, which the Maple2 server writes with the same value.</summary>
    public bool TryPlacedCubeOf(long uid, out CubeTraits t)
    {
        foreach (var (key, c) in cubes)
            if (!ReferenceEquals(c, MapCubeItem) && c.InstanceId == uid && traits.TryGetValue(key, out t) && t.Placed) return true;
        t = default;
        return false;
    }

    /// <summary>
    /// CSceneStateGame::OnResponseCube 0xc with error 0 (scenestategame.cpp:10037-10054): the answer's cell (FUN_1408a0400)
    /// to <see cref="RemoveCube"/>. An error answer removes nothing. True when a cube left.
    /// </summary>
    public bool Apply(ResponseCubeRemove m)
    {
        if (m == null || m.Error != 0) return false;
        var (x, y, z) = CubeCell.Unpack(m.Cell);
        return RemoveCube(CubeCell.Key(x, y, z), m.Keep);
    }

    /// <summary>
    /// FUN_1410c4b50 (@0x1410c4b50, cubemapinformationservice_3.cpp:2728-2748): the cube at the key leaves f98 with its entity
    /// (FUN_1410c1910, :5190-5216). With the keep byte that is all; without it FUN_1410c2610 (:1724-1747) rebuilds the map
    /// cube of an f2b8 key afterwards (FUN_1410be0c0, :4146-4183: the cleared item at the f2b8 cell, <see cref="CubeChangeKind.MapRestored"/>),
    /// with the entity's traits and the removed cube's group and floor (FUN_1410c2610, :1729-1737).
    /// True when a cube was at the key.
    /// The design changed flag it sets first is <see cref="MarksDesignChanged(ResponseCubeRemove, bool)"/>.
    /// The housing set pass a removed cube runs first (FUN_1410bec60) runs on its Removed change (<see cref="CubeSetEffects.Removed"/>).
    /// The housing category counts a removed cube changes first (FUN_1410d4cb0 @0x1410d4cb0, :2786-2821: f3c8 by the item's
    /// housing categoryIndex, then t3e0 flushes the item events 100 ms later, :4878-4881) are counted again from the placed
    /// cubes on the Removed change (HudScene's HousingCategoryCounts, read by <see cref="Hud.HousingPointDialogController"/>).
    /// The rebuilt map cube's entity is queued in f78 and made when it has loaded in the client; ours is back at once (the
    /// same cube, only without the load wait).
    /// </summary>
    public bool RemoveCube(int key, bool keep = true)
    {
        if (!traits.TryGetValue(key, out var gone)) return false;
        // FUN_1410c2610 (:1731-1735) reads the group and floor through GetCubeAtCell, which is GetCubeByKey (:607-610,
        // :617-624): an away cube (f1f8) is not found, so its rebuilt map cube takes group 0 and floor 0
        bool wasAway = away.ContainsKey(key);
        Remove(key);
        if (!keep && mapCells.TryGetValue(key, out var c) && !cubes.ContainsKey(key))
        {
            cubes[key] = MapCubeItem;
            revision++;
            var t = mapTraits[key];
            t.Group = wasAway ? 0 : gone.Group;
            t.Floor = wasAway ? 0 : gone.Floor;
            traits[key] = t;
            mapEntities[c.Cell] = c.Position;
            entityCells[key] = (c.Cell, true);
            Changed?.Invoke(new CubeChange(CubeChangeKind.MapRestored, key, MapCubeItem, 0));
        }
        return true;
    }

    /// <summary>
    /// CubeMapInformationService::FUN_1410c2a90 (@0x1410c2a90, cubemapinformationservice_3.cpp:1755-1777), run by a plot
    /// release (FUN_1410c44b0 :2568-2569, ResponseCube 5 with its flag byte 0): no sale post for the group (ff8) logs
    /// "SalePost entity doesn't exist" and clears nothing (<paramref name="hasPost"/>; the release checked the same post first,
    /// :2566); else every f98 cube a player placed (field48) in the group is taken, in f98's key order, and each goes through
    /// FUN_1410c2610 (:1724-1747): the cube leaves with its entity (FUN_1410c1910) and an f2b8 key gets its map cube back
    /// (FUN_1410be0c0, <see cref="RemoveCube"/> without keep). An away cube is in f98 too and goes the same way. The map cubes
    /// of the group (field48 0) stay. The number of cubes cleared.
    /// </summary>
    public int ClearPlotCubes(int group, Func<int, bool> hasPost)
    {
        if (hasPost?.Invoke(group) != true) return 0;
        var keys = new List<int>();
        foreach (var kv in traits) if (kv.Value.Placed && kv.Value.Group == group) keys.Add(kv.Key);
        keys.Sort();
        foreach (int key in keys) RemoveCube(key, keep: false);
        return keys.Count;
    }

    /// <summary>
    /// CSceneStateGame::OnResponseCube 0xe with error 0 (scenestategame.cpp:10073-10091) to FUN_1410c4d80 (:1272) and
    /// FUN_1410c2840 (@0x1410c2840, :1586-1600): no cube at the key logs "No cube on that position" (false); else the cube's
    /// fieldD4 takes the rotation and CCubeMotionManager::AddRotate turns its entity's z from the current to the new in 200 ms
    /// (<see cref="RotateMilliseconds"/>). An error answer turns nothing.
    /// </summary>
    public bool Apply(ResponseCubeRotate m)
    {
        if (m == null || m.Error != 0) return false;
        var (x, y, z) = CubeCell.Unpack(m.Cell);
        return Rotate(CubeCell.Key(x, y, z), m.Rotation);
    }

    /// <summary>CCubeMotionManager::AddRotate's time from FUN_1410c2840 (:1597), milliseconds.</summary>
    public const int RotateMilliseconds = 200;

    /// <summary>FUN_1410c2840: the cube at the key takes the rotation; false without one. STILL-OPEN: a map cube's rotation
    /// turns its map entity in the client; ours keeps no map rotation (the event says it is a map cube).</summary>
    public bool Rotate(int key, float degrees)
    {
        if (!cubes.TryGetValue(key, out var item)) return false;
        if (!ReferenceEquals(item, MapCubeItem)) rotations[key] = degrees;
        if (traits.TryGetValue(key, out var t)) { t.Rotation = degrees; traits[key] = t; }
        // :1598: the function cube service's FUN_141232330(key, fDist): a nest's pet turns with it
        Functions.Turn(key, degrees);
        Changed?.Invoke(new CubeChange(CubeChangeKind.Rotated, key, item, degrees));
        return true;
    }

    /// <summary>
    /// CSceneStateGame::OnLoadCubes mode 0 (@0x141728110, scenestategame.cpp:10857-10897): each loaded cube's cell
    /// (FUN_1408a0400, then FUN_1408a15b0 to a world point and HasCubeAtPoint's FUN_1408a13d0 back to its key) first loses a
    /// cube already there (FUN_1410c1910 with 0) unless FUN_1410b7da0 finds the cell among the map's 0xe34a6afd entities
    /// (f2e0, STILL-OPEN here as in <see cref="Place"/>, so never); then FUN_1410c4850 places it as ResponseCube 0xa does
    /// (<see cref="Place"/>). The number of cubes added.
    /// STILL-OPEN: the floor state (FUN_1410c3f50: f1dc and GenerateFloorPhysX).
    /// The batch raises <see cref="Loading"/> while its cubes go in and <see cref="BatchLoaded"/> once after.
    /// </summary>
    public int Load(LoadCubes m, Func<int, bool> itemExists)
    {
        if (m == null) return 0;
        int added = 0;
        Loading = true;
        try
        {
            foreach (var c in m.Cubes)
            {
                var (x, y, z) = CubeCell.Unpack(c.Cell);
                int key = CubeCell.Key(x, y, z);
                if (HasCubeAtKey(key)) Remove(key);
                if (Place(key, c.Item, itemExists, c.Rotation, c.Group, c.Floor, c.House, c.NoticeText, c.NoticeType, c.Liftable)) added++;
            }
        }
        finally
        {
            Loading = false;
        }
        BatchLoaded?.Invoke();
        return added;
    }

    readonly Dictionary<int, CubeNotice> notices = new();

    /// <summary>The notice of the placed cube at the key (Cube::notice, a NoticeCubeInfo), null when it has none.</summary>
    public CubeNotice NoticeOf(int key) => notices.TryGetValue(key, out var n) ? n : null;

    /// <summary>A notice cube's text changed (<see cref="SetNotice"/>); the key's shown popup is hidden
    /// (RemoveFunctionCubeObject) so the next show carries the new text.</summary>
    public event Action<int> NoticeSet;

    /// <summary>
    /// OnHomeAction kind 12 sub 0 (scenestategame.cpp:8360-8373): GetCubeByKey(id), a NoticeCubeInfo made when the cube has none,
    /// Set(text, type), then RemoveFunctionCubeObject(id) (@0x1410c92e0, cubemapinformationservice_3.cpp:1633). The client reads
    /// the cube without a null check; here a key with no cube is refused (false).
    /// </summary>
    public bool SetNotice(int key, string text, byte type)
    {
        if (!cubes.ContainsKey(key)) return false;
        notices[key] = new CubeNotice(text ?? "", type);
        NoticeSet?.Invoke(key);
        return true;
    }

    /// <summary>FUN_1410c1910 (@0x1410c1910, :5190-5216): the cube at the key leaves f98, with its entity.</summary>
    void Remove(int key)
    {
        if (!cubes.Remove(key, out var item)) return;
        revision++;
        notices.Remove(key);
        // :5203-5212: a cube attached to another leaves that cube's side map
        if (traits.Remove(key, out var t) && t.House != 0 && attached.TryGetValue(t.House, out var sides))
        {
            int side = -1;
            foreach (var kv in sides) if (kv.Value == key) { side = kv.Key; break; }
            if (side >= 0) sides.Remove(side);
        }
        if (item.ItemId != 0 && InstallObjectOf?.Invoke(item.ItemId) is { Object.Cube.Enabled: true } o)
            Functions.Remove(o.Subtype, key);
        if (entityCells.Remove(key, out var e)) (e.Map ? mapEntities : cubeEntities).Remove(e.Cell);
        // the entity goes, and with it the props set on it. The client keeps the cube's f1f8 timer (FUN_1410c1910 does not
        // touch it): at its end FUN_1410c9db0 reads f98[key] (:3646), a null cube or the next cube made at the key, and until
        // then GetCubeByKey and HasCubeAtKey miss that next cube. Ours drops the timer with the cube (a client fault, not kept)
        away.Remove(key);
        weaponTicks.Remove(key);
        visibleSet.Remove(key); staticSet.Remove(key); transparencySet.Remove(key);
        bool map = ReferenceEquals(item, MapCubeItem);
        if (!map) rotations.Remove(key);
        Changed?.Invoke(new CubeChange(map ? CubeChangeKind.MapRemoved : CubeChangeKind.Removed, key, item, 0));
    }

    /// <summary>CreateCube's checks (:2604-2617), then the cube with its item (spCube->item->CopyFrom(pInfo)) and its entity
    /// at ptCell (FUN_1408a15b0, the cell times 150). Its traits (:2680-2698): field44 FUN_1408a0190 of the subtype, field50 /
    /// 54 / D8 / D4 from the arguments, field48 1, then FUN_1408a0480 (ugcmapdata_1.cpp:126-147) copies the item's install
    /// placeable, unchangeable, stackable, attachable, cannotStackAttach, wall and objCode. A cube with a house enters that
    /// cube's side map at its rotation's side when the side is free (FUN_1410c06b0, :5096-5104).</summary>
    bool Create(int key, CubeItemInfo item, Func<int, bool> itemExists, float rotation, int group, int floor, int house,
        string noticeText = null, byte noticeType = 0, bool lift = false)
    {
        if (cubes.ContainsKey(key)) return false;
        if (!itemExists(item.ItemId)) return false;
        cubes[key] = item;
        revision++;
        var t = new CubeTraits { Placed = true, Group = group, Floor = floor, House = house, Rotation = rotation, Lift = lift };
        if (item.ItemId != 0 && ItemDataOf?.Invoke(item.ItemId) is { } d)
        {
            t.Kind = FunctionCubes.ObjCodeOf(d.Subtype);
            t.Placeable = d.InstallPlaceable;
            t.Unchangeable = d.InstallUnchangeable;
            t.Stackable = d.InstallStackable;
            t.Attachable = d.InstallAttachable;
            t.CannotStackAttach = d.InstallCannotStackAttach;
            t.Wall = d.InstallWall;
            t.ObjCode = d.InstallObjCode;
            t.CubeProp = d.InstallCubeProp;
            t.GeneratePhysX = d.InstallGeneratePhysX;
        }
        traits[key] = t;
        if (house != 0)
        {
            if (!attached.TryGetValue(house, out var sides)) attached[house] = sides = new Dictionary<int, int>();
            sides.TryAdd(VectorToDirection(rotation), key);
        }
        var cell = CubeCell.Unpack(key);
        var at = new Vector3(cell.X * CubeCell.Size, cell.Y * CubeCell.Size, cell.Z * CubeCell.Size);
        cubeEntities[cell] = at;
        entityCells[key] = (cell, false);
        rotations[key] = rotation;
        // CreateCube's spNotice (:2697): the answer's notice when its flag was set, else none (a replace passes none, :2767)
        if (noticeText != null) notices[key] = new CubeNotice(noticeText, noticeType);
        else notices.Remove(key);
        // CubeMapInformationService::FUN_1410d0000 (@0x1410d0000, cubemapinformationservice_3.cpp:3349): GetOwnerId(field50, field54)
        // a lift's cube makes none (FUN_1410cf5c0, :5689-5700: field4c's branch, else FUN_1410d0000)
        if (!lift && InstallObjectOf?.Invoke(item.ItemId) is { } o) Functions.Place(key, o.Subtype, o.Object, item.ItemId, OwnerIdOf(group, floor), at, rotation);
        Changed?.Invoke(new CubeChange(CubeChangeKind.Placed, key, item, rotation));
        return true;
    }
}

/// <summary>NoticeCubeInfo: a notice cube's text and its type byte (GetN20, the show distance in steps of 150 units).</summary>
public sealed record CubeNotice(string Text, byte Type);

/// <summary>What happened to the cube at a key (<see cref="CubeCellMap.Changed"/>).</summary>
public enum CubeChangeKind : byte
{
    /// <summary>A placed cube was made (CreateCube).</summary>
    Placed,
    /// <summary>A placed cube left (FUN_1410c1910).</summary>
    Removed,
    /// <summary>A cube took a new rotation (FUN_1410c2840).</summary>
    Rotated,
    /// <summary>The map's own cube at an f2b8 key left (a replace, a load or a kept remove on it).</summary>
    MapRemoved,
    /// <summary>The map's own cube came back (FUN_1410c2610 / FUN_1410be0c0).</summary>
    MapRestored,
    /// <summary>A cube went away until its respawn (FUN_1410caf20): undrawn, out of collision unless it is a ground cube.</summary>
    Away,
    /// <summary>An away cube came back (FUN_1410c9db0): drawn and colliding again.</summary>
    Back,
    /// <summary>An away ground cube comes back (FUN_1410c9db0, :3652-3658): the common resource's regenerate_Cube effect plays at
    /// its entity; raised just before its <see cref="Back"/>.</summary>
    Regenerate,
}

/// <summary>A cube change: the key, the cube's item (the shared cleared item for a map cube) and, for a place or a turn, the
/// rotation about z in degrees.</summary>
public readonly record struct CubeChange(CubeChangeKind Kind, int Key, CubeItemInfo Item, float Rotation);

/// <summary>
/// The Cube fields the build rules read (Cube ctor zeros them all, ugcmapoptions.cpp:399-433): field44 kind (a
/// FUN_1408a0190 mask: ground 1, building 2, object 4; fluid 0x40 for a map cube), field48 placed by a player, field50 group,
/// field54 floor, field58 placeable, field5c stackable, field60 attachable, field64 unchangeable, field68 wall, field74
/// cannotStackAttach, fieldB4 install objCode, fieldD4 rotation about z in degrees, fieldD8 the key of the cube it is attached to.
/// </summary>
public struct CubeTraits
{
    public int Kind;
    public bool Placed;
    public int Group, Floor;
    public int Placeable, Stackable, Attachable, Unchangeable, Wall, CannotStackAttach;
    public int ObjCode;
    /// <summary>The cube's field70, the placed item's install cubeProp (CreateCube, cubemapinformationservice_3.cpp:2694;
    /// FUN_1408a0480, ugcmapdata_1.cpp:137): GetCubeByEntity (:690), FUN_1410b9080 (:675) and GetCubeByRaycast (:721) return only a cube
    /// with it non-zero. A map cube's is 1 for its MS2CubeProp props (:4047, :4176), not kept here.</summary>
    public int CubeProp;
    /// <summary>The cube's field6c: a map cube's entity GeneratePhysX (0x38141815, FUN_1408a1640 ugcmapdata_1.cpp:331), a placed
    /// cube's item install generatePhysX (FUN_1408a0480, :136). With field70 it raises the rain column (FUN_1410c06b0).</summary>
    public int GeneratePhysX;
    public float Rotation;
    public int House;
    /// <summary>The entity's IsObjectWeapon (0x9ea356ad), IsVisible (0xa0b6b179) and ObjectWeaponActiveDistance
    /// (0x2f9d016f, 150 when unset): what PullObjectWeaponAction's pick reads (actionkeyobject.cpp:1850-1865).</summary>
    public bool Weapon, Pullable;
    public float ActiveDistance;
    /// <summary>The entity has ObjectWeaponItemCode (0xe52a2848, a String the cube flats default to "0"): PullObjectWeaponAction
    /// sends the lift only then (actionkeyobject.cpp:1938-1939).</summary>
    public bool WeaponItemCode;
    /// <summary>The cube's field4c, the place answer's liftable byte: its entity is a lift's (<see cref="CubeLifts"/>).</summary>
    public bool Lift;
}

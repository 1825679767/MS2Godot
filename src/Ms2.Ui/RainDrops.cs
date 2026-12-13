using Ms2.Formats.Model;
using Ms2.Formats.World;

namespace Ms2.Ui;

/// <summary>
/// The rain drop system's column heights: CubeMapInformationService's height index (Unk_CubeHeightIndex,
/// cubeheightindex.h), the highest cube cell z of each (x, y) column. A map entity adds its cell
/// (FUN_1410b2510, cubemapinformationservice_1.cpp:70-77, which keeps the higher z) from FUN_1410c1330
/// (cubemapinformationservice_3.cpp:3983-4011) when the cube's field70 and field6c are set. FUN_1408a1640 (ugcmapdata_1.cpp:300-332)
/// sets them from the entity: field70 when its model contains MS2CubeProp (0xd8dea70d), field6c from GeneratePhysX
/// (0x38141815). FUN_1410cf160 (cubemapinformationservice_3.cpp:4026-4048) makes the cube for an MS2CubeProp entity
/// at the cell of its Position (0xfd95ca52). It tests MS2SalePost (0xf01a7608) first, and a sale post gets no cube.
/// At run time a cube that enters f98 (FUN_1410c06b0, cubemapinformationservice_3.cpp:5092-5093: a placed cube whose item has
/// install cubeProp and generatePhysX, FUN_1408a0480 ugcmapdata_1.cpp:136-137, or a map cube coming back) adds its cell, a
/// cube that leaves (FUN_1410c1910, :5256) lowers its column (<see cref="Remove"/>), and so do a vibrate object's break and
/// drop (entityvibrator.cpp:167, :593); its return adds the cell again when the entity is a cube (:291-295). Each of these
/// marks the rain dirty (DestroyRain, effectservice.cpp:1914): see <see cref="Apply"/>, <see cref="VibrateCleared"/> and
/// <see cref="VibrateReturned"/>.
/// </summary>
public sealed class RainCubeHeights
{
    /// <summary>A cube's edge (FUN_1408a1430 / FUN_1408a15b0, ugcmapdata_1.cpp:274-297).</summary>
    public const float CubeSize = 150f;

    readonly Dictionary<int, int> heights = new();

    /// <summary>The number of columns with a height.</summary>
    public int Count => heights.Count;

    /// <summary>The height index's key (Unk_CubeHeightIndex::Key): the low 8 bits of x and y.</summary>
    public static int Key(int x, int y) => (x & 0xff) + ((y & 0xff) << 8);

    /// <summary>The cube cell of a point (FUN_1408a1430, ugcmapdata_1.cpp:274-279): each axis over 150 in float,
    /// truncated toward zero.</summary>
    public static (int X, int Y, int Z) Cell(Vec3 p) =>
        ((int)((float)p.X / CubeSize), (int)((float)p.Y / CubeSize), (int)((float)p.Z / CubeSize));

    /// <summary>The cell key of a cube point (MakeCellKey, ugcmapdata_1.cpp:113; FUN_1408a03c0): x, y and z, 8 bits each.</summary>
    public static int CellKey(int x, int y, int z) => (x & 0xff) + ((y & 0xff) << 8) + ((z & 0xff) << 16);

    /// <summary>Whether a map entity makes a cube: an MS2CubeProp that is not an MS2SalePost (FUN_1410cf160).</summary>
    public static bool MakesCube(FieldEntity e) => !e.HasMixin("MS2SalePost") && e.HasMixin("MS2CubeProp");

    /// <summary>Whether a map entity's cube raises its column: a cube with GeneratePhysX set (FUN_1408a1640).</summary>
    public static bool RaisesColumn(FieldEntity e) => MakesCube(e) && e.Bool("GeneratePhysX");

    /// <summary>The heights of a map's entities. A cell keeps the first entity's cube: FUN_1410c1330
    /// (cubemapinformationservice_3.cpp:3989) makes no cube when its cell key is taken, so a later cube in that cell
    /// raises nothing, even with GeneratePhysX when the first one had none.</summary>
    public static RainCubeHeights Build(IEnumerable<FieldEntity> entities)
    {
        var h = new RainCubeHeights();
        var taken = new HashSet<int>();
        foreach (var e in entities)
        {
            if (!MakesCube(e)) continue;
            var (x, y, z) = Cell(e.Position);
            if (!taken.Add(CellKey(x, y, z))) continue;
            if (e.Bool("GeneratePhysX")) h.Add(x, y, z);
        }
        return h;
    }

    /// <summary>FUN_1410b2510: the column's height becomes z when z is higher.</summary>
    public void Add(int x, int y, int z)
    {
        int key = Key(x, y);
        if (!heights.TryGetValue(key, out int old) || old < z) heights[key] = z;
    }

    /// <summary>
    /// FUN_1410b25a0 (cubemapinformationservice_1.cpp:81-103): a cube left the cell (x, y, z). Nothing when the column's
    /// height is above z. Otherwise the height becomes the first cell below z, going down, that holds a cube
    /// (GetCubeAtCell) whose entity is not a broken vibrate object (FindVibrator, FUN_1411cd550); the walk stops above 0
    /// (<c>while (--height &gt; 0)</c>), so a column with no such cube is left at height 0, as in the client. True when the
    /// height was set: the client then calls DestroyRain.
    /// </summary>
    public bool Remove(int x, int y, int z, Func<int, int, int, bool> standingCubeAt)
    {
        int key = Key(x, y);
        if (heights.TryGetValue(key, out int old) && old > z) return false;
        int height = z;
        while (--height > 0)
            if (standingCubeAt(x, y, height)) break;
        heights[key] = height;
        return true;
    }

    /// <summary>
    /// A cube change of the field's cube map; true when the rain is dirty (DestroyRain). A cube that enters f98 runs
    /// FUN_1410c06b0 (:5092-5093): its cell is added when its field70 and field6c are set (<see cref="CubeCellMap.RaisesColumn"/>);
    /// a placed cube is made by CreateCube and a map cube coming back by FUN_1410be0c0 (:4176-4177), both reaching
    /// FUN_1410c06b0 through the entity's create message (FUN_1410cef70 -> FUN_1410cf5c0, :2377, :5678). A cube that leaves
    /// (FUN_1410c1910) lowers its column at its point (:5256). A cube going away until its respawn, coming back, or
    /// turning does not touch the heights (only :4011, :5093 and :5256 call the index in the service).
    /// </summary>
    public bool Apply(CubeChange c, CubeCellMap cells, FieldVibrates vibrates)
    {
        var (x, y, z) = CubeCell.Unpack(c.Key);   // FUN_1408a0400: the key's signed bytes, the point FUN_1410c1910 gets
        switch (c.Kind)
        {
            case CubeChangeKind.Placed:
            case CubeChangeKind.MapRestored:
                if (!cells.RaisesColumn(c.Key)) return false;
                Add(x, y, z);
                return true;
            case CubeChangeKind.Removed:
            case CubeChangeKind.MapRemoved:
                return Remove(x, y, z, (cx, cy, cz) => StandingCubeAt(cells, vibrates, cx, cy, cz));
            default:
                return false;
        }
    }

    /// <summary>A vibrate object broke (the cast ctor, entityvibrator.cpp:162-167) or dropped (StartFall, :590-593): its
    /// rest position's cell (m_ac, FUN_1408a1430) lowers its column, whether or not the entity is a cube. True when the rain
    /// is dirty.</summary>
    public bool VibrateCleared(FieldVibrates.Entry e, CubeCellMap cells, FieldVibrates vibrates)
    {
        var (x, y, z) = Cell(e.Position);
        return Remove(x, y, z, (cx, cy, cz) => StandingCubeAt(cells, vibrates, cx, cy, cz));
    }

    /// <summary>A vibrate object came back into place (Update's return, entityvibrator.cpp:291-295): when its entity has a
    /// cube (FindCubeByEntityRef) the rest position's cell is added. True when the rain is dirty.</summary>
    public bool VibrateReturned(FieldVibrates.Entry e, CubeCellMap cells)
    {
        if (!IsCubeEntity(e, cells)) return false;
        var (x, y, z) = Cell(e.Position);
        Add(x, y, z);
        return true;
    }

    /// <summary>FindCubeByEntityRef of a vibrate object: its entity is the MS2CubeProp entity whose cube holds its cell (the
    /// first cube prop of the cell, FUN_1410c1330), and that cube is in f98.</summary>
    public static bool IsCubeEntity(FieldVibrates.Entry e, CubeCellMap cells)
    {
        if (e?.Entity == null || cells == null || !MakesCube(e.Entity)) return false;
        var (x, y, z) = Cell(e.Position);
        int key = CubeCell.Key(x, y, z);
        return cells.TryMapCell(key, out _, out var at) && cells.TryTraits(key, out _)
            && at == new System.Numerics.Vector3((float)e.Position.X, (float)e.Position.Y, (float)e.Position.Z);
    }

    /// <summary>FUN_1410b25a0's test of a cell: a cube there (GetCubeAtCell) that is not a broken vibrate object. GetCubeAtCell
    /// goes through GetCubeByKey, which returns no cube for one in the away list (cubemapinformationservice_3.cpp:617-624),
    /// so an away cube does not count.</summary>
    static bool StandingCubeAt(CubeCellMap cells, FieldVibrates vibrates, int x, int y, int z)
    {
        if (cells == null || !cells.HasCubeAtKey(CubeCell.Key(x, y, z))) return false;
        return vibrates == null || !vibrates.BrokenCubeAt(x, y, z, cells);
    }

    /// <summary>The column's top cell z, or int.MinValue when it has no cube (GetHeight, cubecraft_3.cpp:449-454).</summary>
    public int GetHeight(int x, int y) => heights.TryGetValue(Key(x, y), out int z) ? z : int.MinValue;
}

/// <summary>
/// RainDropOnCubeEmitter (raindroponcubeemitter.cpp), the emitter of the rain drop system that CEffectService::SetSkyObject
/// enables for sky objects 3 and 4, the rain (SetRainEnabled, effectservice.cpp:1898-1910). Its columns are the 20 x 20
/// cube columns around the local player's cell (FillColumns @0x1416edfd0, :179-201: dx and dy from -10 to 9). A column
/// with a cube gives the cell above its top cube. The columns are shuffled (ShuffleColumns @0x1416ee350, Fisher-Yates
/// with rand()) and each one is queued as a drop due now (the ctor @0x1416ec650). Each emission takes the front drop
/// (ComputeVolumeInitialPositionAndVelocity @0x1416eccc0, :322-347). A drop not yet due emits nothing. A due drop emits
/// at its cell times 150, 3 units above (the top face of the column's cube). It goes to the back again, due one cooldown
/// (the 1 s lifespan) later, while its column is still in the set. Refresh (@0x1416eca00, :280-320) runs each tick. When
/// the player's cell key changes, or the emitter is dirty, it fills the columns again. It queues new columns at the front
/// and replaces the set, so drops of columns that left the set fall out when next taken.
/// </summary>
public sealed class RainDropEmitter
{
    /// <summary>FillColumns' window: 20 columns per axis, from -10 to 9 around the centre cell.</summary>
    public const int Span = 20, Half = 10;
    /// <summary>The drop's lift over the column top (ComputeVolumeInitialPositionAndVelocity: z + 3).</summary>
    public const float Lift = 3f;

    readonly RainCubeHeights heights;
    readonly Random random;
    readonly float cooldown;
    // FillColumns' array (at most Span * Span columns), the column keys of the set and of the next set
    readonly (int X, int Y, int Z)[] fill = new (int, int, int)[Span * Span];
    HashSet<int> columns = new(Span * Span), next = new(Span * Span);
    // m_lstDrops, a deque (push_front for new columns, push_back for a re-queue, pop_front for each emission)
    (double Time, int X, int Y, int Z)[] drops = new (double, int, int, int)[2 * Span * Span];
    int head, count;
    int centerKey;
    bool dirty;

    /// <summary>The emitter at the player's position (the ctor: FillColumns, ShuffleColumns, each column due now).</summary>
    public RainDropEmitter(RainCubeHeights heights, Vec3 player, double now, float cooldown = 1f, Random random = null)
    {
        this.heights = heights;
        this.cooldown = cooldown;
        this.random = random ?? new Random();
        var (x, y, z) = RainCubeHeights.Cell(player);
        centerKey = RainCubeHeights.CellKey(x, y, z);
        int n = Fill(player);
        for (int i = 0; i < n; i++)
        {
            PushFront(now, fill[i]);
            columns.Add(RainCubeHeights.CellKey(fill[i].X, fill[i].Y, fill[i].Z));
        }
    }

    /// <summary>The drops queued.</summary>
    public int Queued => count;
    /// <summary>The columns in the set.</summary>
    public int Columns => columns.Count;

    /// <summary>MarkDirty (@0x1416f17e0): the next Refresh fills the columns whether the player moved or not.</summary>
    public void MarkDirty() => dirty = true;

    /// <summary>Refresh (@0x1416eca00): nothing while the player stays in the same cell key and the emitter is clean.</summary>
    public void Refresh(Vec3 player, double now)
    {
        var (cx, cy, cz) = RainCubeHeights.Cell(player);
        int key = RainCubeHeights.CellKey(cx, cy, cz);
        if (!dirty && key == centerKey) return;
        dirty = false;
        centerKey = key;
        int n = Fill(player);
        next.Clear();
        for (int i = 0; i < n; i++)
        {
            int k = RainCubeHeights.CellKey(fill[i].X, fill[i].Y, fill[i].Z);
            next.Add(k);
            if (!columns.Contains(k)) PushFront(now, fill[i]);
        }
        (columns, next) = (next, columns);
    }

    /// <summary>One emission (ComputeVolumeInitialPositionAndVelocity): the front drop's position when it is due, in MS2
    /// space; false when no drop is due.</summary>
    public bool TryEmit(double now, out Vec3 position)
    {
        position = default;
        if (count == 0) return false;
        var d = drops[head];
        if (d.Time > now) return false;
        position = new Vec3(d.X * RainCubeHeights.CubeSize, d.Y * RainCubeHeights.CubeSize, d.Z * RainCubeHeights.CubeSize + Lift);
        if (columns.Contains(RainCubeHeights.CellKey(d.X, d.Y, d.Z))) PushBack(now + cooldown, (d.X, d.Y, d.Z));
        head = (head + 1) % drops.Length;
        count--;
        return true;
    }

    // FillColumns then ShuffleColumns: the columns with a cube, each at the cell above its top
    int Fill(Vec3 player)
    {
        var (cx, cy, _) = RainCubeHeights.Cell(player);
        int n = 0;
        for (int dx = -Half; dx < Half; dx++)
            for (int dy = -Half; dy < Half; dy++)
            {
                int x = cx + dx, y = cy + dy;
                int z = heights.GetHeight(x, y);
                if (z == int.MinValue) continue;
                fill[n++] = (x, y, z + 1);
            }
        for (int i = n - 1; i >= 1; i--)
        {
            int r = random.Next(i + 1);
            if (r != i) (fill[i], fill[r]) = (fill[r], fill[i]);
        }
        return n;
    }

    void Grow()
    {
        var bigger = new (double, int, int, int)[drops.Length * 2];
        for (int i = 0; i < count; i++) bigger[i] = drops[(head + i) % drops.Length];
        drops = bigger;
        head = 0;
    }

    void PushFront(double time, (int X, int Y, int Z) c)
    {
        if (count == drops.Length) Grow();
        head = (head - 1 + drops.Length) % drops.Length;
        drops[head] = (time, c.X, c.Y, c.Z);
        count++;
    }

    void PushBack(double time, (int X, int Y, int Z) c)
    {
        if (count == drops.Length) Grow();
        drops[(head + count) % drops.Length] = (time, c.X, c.Y, c.Z);
        count++;
    }
}

/// <summary>
/// RainDropSystem (raindroponcubeemitter.cpp:370-470), the particle side of the rain. It has 512 particles at most
/// (NiPSParticleSystem::Create(0x200, ...)). Each one is a flat quad in world space: normal UNIT_Z, up UNIT_Y, both
/// ALIGN_LOCAL_FIXED, with the aligned-quad generator. Size 80 makes it 160 across, since the generator's corners sit at
/// up plus or minus right times the size. Each quad gets a random turn about the normal (NiPSVolumeEmitter rotAngleVar 2 pi)
/// and lives 1 s with no velocity. The emit controller runs at a birth rate of 512 a second, looping over keys 0..1
/// (NiPSEmitParticlesCtlr::EmitParticles, NiPSEmitParticlesCtlr.cpp:1098-1135). Over a frame from t0 to t1 it makes
/// floor(512 t1) - floor(512 t0) attempts. Attempt k is born at k / 512, so its age is t1 - k / 512. Every particle shows
/// one shared base texture, RainDrop0..15.dds of CommonResource rainDropPath (Create). SelectTexture (@0x1416eded0) sets it
/// each tick to frame floor(16 * fmod(game time, 1)), so the flipbook runs at 16 frames a second, the same frame on every
/// drop. The properties (SetupProperties @0x1416eda10) are: unlit (LIGHTING_E, vertex colour emissive, the emitter's
/// white), alpha blend with an alpha test of greater than 0, and no depth write. The system's bound is fixed: a sphere of
/// radius 3000 at the world origin (Create), so the client culls the whole system when that sphere is out of view.
/// </summary>
public static class RainDropRule
{
    public const int MaxParticles = 0x200;
    public const float BirthRate = 512f;
    public const float LifeSpan = 1f;
    /// <summary>The emitter's size (RainDropOnCubeEmitter fSize 80): the quad's half width.</summary>
    public const float Size = 80f;
    public const int Frames = 16;
    public const float BoundRadius = 3000f;

    /// <summary>The sky object indexes (fallType) that enable the rain: SetSkyObject's SetRainEnabled(nIndex &gt;= 3 &amp;&amp; nIndex &lt;= 4).</summary>
    public static bool Enabled(int fallType) => fallType >= 3 && fallType <= 4;

    /// <summary>The shared texture's frame at a game time (SelectTexture).</summary>
    public static int Frame(double gameTime)
    {
        float t = (float)gameTime;
        float r = t % 1f;     // fmodf: the sign of the dividend; the game clock is never negative
        int i = (int)(Frames * r / 1f);
        return Math.Clamp(i, 0, Frames - 1);
    }

    /// <summary>The emission attempts over a controller step from t0 to t1 (seconds of the controller's time): the
    /// birth-rate grid points in (t0, t1].</summary>
    public static int Attempts(double t0, double t1) => t1 <= t0 ? 0 : (int)(Math.Floor(BirthRate * t1) - Math.Floor(BirthRate * t0));

    /// <summary>The texture names, in frame order (Create's "%sRainDrop%d.dds").</summary>
    public static string TextureName(string rainDropPath, int frame) => $"{rainDropPath}RainDrop{frame}.dds";
}

/// <summary>
/// The rain drop system's live particles, a ring of <see cref="RainDropRule.MaxParticles"/> slots in birth order (each lives
/// the same 1 s, so they die in the order they were born). A step from t0 to t1 first removes the particles older than
/// their lifespan (NiPSSimulatorKernelHelpers.inl:264, age greater than the lifespan). It then makes the step's emission
/// attempts (<see cref="RainDropRule.Attempts"/>). Attempt k is born at k / 512 and takes the emitter's front drop
/// (NiPSEmitter::EmitParticles skips the attempt when ComputeInitialPosition returns false). It stops when all 512 slots
/// are live (AddParticle returns INVALID). Each new particle gets an angle about its normal, rotAngle 0 plus rotAngleVar
/// 2 pi times NiSymmetricRandom (NiPSEmitter.cpp:230). The slots that changed in the step are listed in
/// <see cref="Changed"/> for the renderer.
/// </summary>
public sealed class RainDropParticles
{
    const float RotAngleVar = 6.2831855f;   // NiPSVolumeEmitter's rotAngleVar under RainDropOnCubeEmitter (2 pi)

    readonly double[] born = new double[RainDropRule.MaxParticles];
    readonly Random random;
    double last;
    int first;

    /// <summary>Each slot's position (MS2 space) and angle about the normal, valid while the slot is live.</summary>
    public readonly Vec3[] Position = new Vec3[RainDropRule.MaxParticles];
    public readonly float[] Angle = new float[RainDropRule.MaxParticles];
    /// <summary>The slots born or removed in the last step, and whether each is live now.</summary>
    public readonly int[] Changed = new int[2 * RainDropRule.MaxParticles];
    public int ChangedCount { get; private set; }
    /// <summary>The live particles.</summary>
    public int Alive { get; private set; }

    public RainDropParticles(double start = 0, Random random = null)
    {
        last = start;
        this.random = random ?? new Random();
    }

    /// <summary>Whether a slot is live.</summary>
    public bool IsLive(int slot)
    {
        int i = (slot - first + born.Length) % born.Length;
        return i < Alive;
    }

    /// <summary>One controller step to <paramref name="now"/>: the old particles out, then the emitter's due drops in.</summary>
    public void Step(double now, RainDropEmitter emitter)
    {
        ChangedCount = 0;
        while (Alive > 0 && now - born[first] > RainDropRule.LifeSpan)
        {
            Changed[ChangedCount++] = first;
            first = (first + 1) % born.Length;
            Alive--;
        }
        int attempts = RainDropRule.Attempts(last, now);
        double k0 = Math.Floor(RainDropRule.BirthRate * last);
        last = now;
        if (emitter == null) return;
        for (int k = 1; k <= attempts && Alive < born.Length; k++)
        {
            if (!emitter.TryEmit(now, out var pos)) continue;
            int slot = (first + Alive) % born.Length;
            born[slot] = (k0 + k) / RainDropRule.BirthRate;
            Position[slot] = pos;
            Angle[slot] = RotAngleVar * (float)(2 * random.NextDouble() - 1);
            Alive++;
            if (ChangedCount < Changed.Length) Changed[ChangedCount++] = slot;
        }
    }
}

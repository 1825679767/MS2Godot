using System.Numerics;
using Ms2.Formats.World;
using Ms2.Net.Packets;

namespace Ms2.Ui;

/// <summary>
/// CFunctionCubeService (functioncubeobject.cpp:2383-2720): the function cube objects of the field's placed cubes, by id
/// "objCode_cellKey", and what the FunctionCube packet (FUN_14122f270 @0x14122f270, :2411) does to them.
/// <para>A placed cube whose item's install object (objCode) has a &lt;FunctionCube&gt; is first a pending cube
/// (CreateCube, cubemapinformationservice_3.cpp:2647-2653: AddPendingCube @0x1412304e0 with the cell key, the object code
/// FUN_1408a0190 of the item's subtype, and the cube's kind). When its entity is made, FUN_1410d0000 (@0x1410d0000,
/// :3331-3358) makes the real object (vfunc_2 @0x141225610, functioncubeobject.cpp:507-585), names it and adds it
/// (AddCube @0x141230c90, :2660-2671), which takes over the pending twin's state (TransferPendingState @0x141230580,
/// :2638-2647). Our placed cubes have no entity (<see cref="CubeCellMap"/> adds them at once), so <see cref="Place"/>
/// runs both steps together, as if the entity was made right away. The cube leaves with its cell (FUN_1410c1910,
/// :5236-5241: RemoveCube @0x141230df0).</para>
/// <para>The states (vfunc_12 @0x141226a90, FUN_141226c20 @0x141226c20, vfunc_10 @0x141226730): 0, 1 and 2 are the cube's
/// still states; 3, 4 and 5 are the moves into 0, 1 and 2 (FUN_141239e40 @0x141239e40 maps a state record's state to its
/// move when the record's flag is set). A state plays its sequence (ZeroSeq ... SecondIngSeq) and its sound (ZeroEffect
/// ... SecondIngEffect, vfunc_11 @0x141226950); a move without a sequence goes straight to its still state
/// (FUN_14122edc0 @0x14122edc0), and a move's sequence ending does the same (EndOfSequence @0x141226d70).</para>
/// The cube entities are drawn (FieldCubes) and the animated cubes play their state sequences (AnimatedFunctionCubeTracker,
/// FieldCubes.Animated.cs); the state sound plays through <see cref="Sounds"/> at the cube's point.
/// A still state played by the server's record (FUN_141226c20's !bFlag tail) puts a generated cube's box in group 9 or 5
/// (FUN_141227cd0, <see cref="Cube.CollisionGroup"/>; FieldCubes applies it). The same tail's forbid sets (FUN_141227dd0
/// @0x141227dd0, :1005, through FUN_141231ce0 @0x141231ce0) have no visible effect: their reader FUN_141231eb0 (@0x141231eb0,
/// :2889) has no caller in the KMS exe, and no object of the KMS or GMS2 data sets a forbid flag, so they are not kept. The
/// home-made cubes are <see cref="HomemadeState"/>, <see cref="HomemadeCubeActionState"/> and the fields here, the
/// nurturing ones <see cref="Nurturing"/>, the notice cube's popup (ShowNotice / HideNotice @0x141227780, :877)
/// <see cref="Hud.UgcCubeNoticePopupController"/>, the furniture state 0x29 <see cref="UseFurnitureState"/>. The camera modes of UpdateCameraEffect (@0x141227950) have no content:
/// only the objects 30000003-30000008 set a camera and no item installs one
/// (<see cref="Ms2.Formats.World.ObjectData.FunctionCube.Camera"/>).
/// </summary>
public sealed class FunctionCubes
{
    public sealed class Cube
    {
        /// <summary>The group FUN_141227cd0 last put the cube's generated box in (<see cref="CollisionGroupOf"/>): 9 or 5; 0 when
        /// no state wrote one yet (the made cube's first state is played with bFlag set, so the box keeps its own group). The
        /// host applies it to a cube whose entity is generated (property 0x38141815, the install's generatePhysX).</summary>
        public int CollisionGroup { get; internal set; }
        /// <summary>m_strId: "objCode_cellKey" (SetId @0x141226b80, set by FUN_1410d0000 :3352).</summary>
        public string Id { get; internal set; }
        /// <summary>The object's function cube row (ObjectData m_cube), null for a pending cube.</summary>
        public ObjectData.FunctionCube Data { get; internal set; }
        /// <summary>The placed cube's cell key (FUN_14112e110 of the object: the key GetCubeByKey takes).</summary>
        public int CellKey { get; internal set; }
        /// <summary>The object XML id (<see cref="ObjectData.Id"/>) that produced <see cref="Data"/>.</summary>
        public int ObjectId { get; internal set; }
        /// <summary>m_spData->m_nKind (GetKind): the row's ControlType.</summary>
        public int Kind { get; internal set; }
        /// <summary>m_spData->m_nSubKind (GetSubKind): the row's UiFunction.</summary>
        public int SubKind => Data?.UiFunction ?? 0;
        /// <summary>m_nState (+0x38).</summary>
        public int State { get; internal set; }
        /// <summary>m_b21: a pending cube got a state record (FUN_1412271c0 @0x1412271c0); AddCube passes the state on only then.</summary>
        public bool StateSet { get; internal set; }
        /// <summary>m_spData->m_bBuff (FUN_14122e710): a Switch (3), Breeding (7), Farming (8) or PVP (9) cube changed by
        /// the action key (StateChangeAction 1; vfunc_2 :536-539, :1471-1472, :1666-1667).</summary>
        public bool ByActionKey { get; internal set; }
        /// <summary>m_spData->m_bLike (FUN_141236a60): a kind 3 cube changed by an attack (StateChangeAction 2, :540-541).</summary>
        public bool ByAttack { get; internal set; }
        /// <summary>m_spItem: the placed cube's item.</summary>
        public int ItemId { get; internal set; }
        /// <summary>m_nArg2: the cube's owner (GetOwnerId of the cube's plot, :3348).</summary>
        public long Owner { get; internal set; }
        /// <summary>The entity position (property 0xfd95ca52): the cube's cell times 150 (CreateCube's ptCell).</summary>
        public Vector3 Position { get; internal set; }
        /// <summary>The entity's z rotation in degrees (property 0x68c7c29d; CreateCube's ptRot.z = fRot, FUN_1410c2840's turn).</summary>
        public float Rotation { get; internal set; }
        /// <summary>The sequence the last state change played (vfunc_10's PlayAnimation), "" for none.</summary>
        public string Sequence { get; internal set; } = "";
        /// <summary>The sound the last state change started (vfunc_11), "" for none.</summary>
        public string Sound { get; internal set; } = "";
        /// <summary>m_nSoundHandle: the kept effect id of <see cref="Sound"/> (CEffectService::FUN_1411a49c0), 0 for none.</summary>
        public int SoundHandle { get; internal set; }
        /// <summary>CHomemadeCubeObject::vfunc_4 / vfunc_11 (:1206, :1327): active reactable loop sound (m_str108), "" for none.</summary>
        public string LoopSound { get; internal set; } = "";
        /// <summary>CHomemadeCubeObject::m_nSoundHandle2 (:1185, :1215, :1336): kept effect id of <see cref="LoopSound"/>, 0 for none.</summary>
        public int LoopSoundHandle { get; internal set; }
        /// <summary>The service the cube is of: its <see cref="FunctionCubes.Sounds"/> plays the state sounds. Null for a
        /// pending cube.</summary>
        internal FunctionCubes Service;
        /// <summary>m_spBooty: the object has a booty popup (firstAdditionalPopup; vfunc_2 :574-582).</summary>
        public bool HasBootyPopup => Data != null && Data.FirstEffect.Popup != 0;

        /// <summary>vfunc_15 (@0x141226f30 :774-783; CHomemadeCubeObject::vfunc_15 @0x141228680 :1234-1242): the action key
        /// can target the cube (kind 3, 7, 8 or 9 with StateChangeAction == 1).</summary>
        public bool Usable => ByActionKey && Kind is 3 or 7 or 8 or 9;
        /// <summary>CHomemadeCubeObject (CreateCubeObject @0x141225470, :2223-2226): kind 7 (Breeding) or 8 (Farming).</summary>
        public bool IsHomemade => Kind is 7 or 8;
        /// <summary>CHomemadeCubeObject::vfunc_16 (CBreedingCubeObject @0x14122a350 :1586 -> 5; CFarmingCubeObject @0x14122b040 :1723 -> 6).</summary>
        public int MasteryType => Kind == 7 ? 5 : Kind == 8 ? 6 : 0;
        /// <summary>CHomemadeCubeObject m_n100 (pRow->m_n170, :1473, :1668): the breeding/farming mastery recipe id.</summary>
        public int RecipeId => Data?.RecipeId ?? 0;
        /// <summary>CHomemadeCubeObject::FUN_140e5cc00() (uimasteryobjectmark.cpp:538-541, functioncubeobject.cpp:518,
        /// objectdata.h:174): m_spData-&gt;m_n84 (StateChangeActionPermissionType == 1).</summary>
        public bool OwnerOnlyUse => Data != null && Data.StateChangePermission == 1;
        /// <summary>CHomemadeCubeObject::m_nB0 (FUN_141228fb0 @0x141228fb0, :1348): server time of the last harvest result.</summary>
        public long HarvestTime { get; internal set; }
        /// <summary>CFunctionCubeObject::m_bAlt (FUN_1412277d0 @0x1412277d0 :884-893; FUN_140967140): whether HomemadeCubeAction or
        /// NurturingCubeAction currently highlights this cube's entity.</summary>
        public bool Highlighted { get; internal set; }
        /// <summary>FUN_14122e6d0 (@0x14122e6d0): state 2 or its move 5, the only states OpenSubKindDialog opens in.</summary>
        public bool InSecondState => State is 2 or 5;
        /// <summary>HasModel (@0x1412271f0): the row's first pc animation (row +0x110 / +0x118: firstPcAnimation's animation
        /// or its UsePcMove) is set: the furniture a pc takes into use.</summary>
        public bool HasModel => Data?.FirstAnimation is { } a && (a.Animation != "" || a.UsePcMove != 0);
        /// <summary>HasSkillUrl (@0x141227270): the row has a web link.</summary>
        public bool HasWebLink => Data != null && Data.WebUrl != "";
        /// <summary>A kind 0xd cube's CNurturingCubeObject fields, null for every other kind.</summary>
        public Nurturing Nurture { get; internal set; }
    }

    /// <summary>
    /// CNurturingCubeObject (functioncubeobject.cpp:1745-2165), the kind 0xd cube: the nest of a growing pet. The state record
    /// carries its fields (vfunc_1 @0x14122b2e0); vfunc_2 (@0x14122b6e0) takes the row's &lt;nurturing&gt; and spawns the pet of
    /// level 1; a record of another level swaps the pet (ChangePetLevel @0x14122ce80).
    /// </summary>
    public sealed class Nurturing
    {
        /// <summary>m_nTime, m_nE0 (the growth), m_nC0 (given to the pet, FUN_140a4f200).</summary>
        public long Time, Growth, C0;
        /// <summary>m_nLevel and m_nMaxLevel (1 from the ctor).</summary>
        public ushort Level = 1, MaxLevel = 1;
        /// <summary>m_nF4.</summary>
        public int F4;
        /// <summary>m_nE8: the largest requiredGrowth (vfunc_2 :1838-1843), the bar's maximum.</summary>
        public long MaxGrowth;
        /// <summary>m_spPet, null until a level's npc is found.</summary>
        public Pet Pet { get; internal set; }
        /// <summary>m_bNear: the own pc was nearer than the near constant at the last update (vfunc_3, <see cref="TickNests"/>).</summary>
        public bool Near { get; internal set; }
        /// <summary>m_bNotice: set when the pc comes near, cleared when it walks away or a notice shows (ShowNoticeOnce
        /// @0x14122d2a0): one error notice per approach.</summary>
        public bool Notice { get; internal set; }
    }

    /// <summary>The nest's pet (CubeSpawnObject, cubespawnobject.cpp), as SpawnPet (@0x14122cbc0, :2113-2134) makes it:
    /// a new object id, the level's npc (pluralNpcID), the first two requiredGrowth marks (300 and 500 without them) and the
    /// row's quest tag (vfunc_124 → m_strOwner).</summary>
    public sealed class Pet
    {
        public int ObjectId { get; internal set; }
        public int NpcId { get; internal set; }
        public int GaugeA { get; internal set; }
        public int GaugeB { get; internal set; }
        public string QuestTag { get; internal set; } = "";
        /// <summary>m_pD48 (FUN_140a4f200): the nest's m_nC0.</summary>
        public long C0 { get; internal set; }
    }

    /// <summary>DAT_1439f706c: the client's object id counter for the pets (1214 at start), one per process.</summary>
    static int nextPetId = 1214;

    /// <summary>What a FunctionCube use reply (mode 6) asks the host to do.</summary>
    public enum UseAction
    {
        None,
        /// <summary>OpenSubKindDialog (@0x1412278b0): 1 trigger editor, 4 object store, 5 cube sub scene, 6 home password, 7 home summon.</summary>
        OpenDialog,
        /// <summary>vfunc_59(0x29, StateUseFurnitureData(id)): the own pc takes the furniture into use.</summary>
        UseFurniture,
        /// <summary>vfunc_59(1): the own pc, in state 0x29, leaves the furniture.</summary>
        LeaveFurniture,
        /// <summary>The cube's web link: open type 0 the system browser (FUN_1418fe220), 1 and 2 the in-game browser 0x4e6a.</summary>
        OpenWeb,
        /// <summary>FUN_14122f270 case 9 (LifeSkillSuccess, :2492-2529): homemade cube harvest succeeded (enter 0x37 sub 0x90, add gather count, set pending mastery sub).</summary>
        HomemadeSuccess,
        /// <summary>FUN_14122f270 case 10 (LifeSkillFail, :2531-2553): homemade cube harvest failed (enter 0x37 sub 0x91).</summary>
        HomemadeFail,
    }

    public readonly record struct UseResult(UseAction Action, Cube Cube, int Dialog = 0, int Count = 0);

    readonly Dictionary<string, Cube> cubes = new(StringComparer.Ordinal);
    readonly Dictionary<string, Cube> pending = new(StringComparer.Ordinal);
    /// <summary>The nests among <see cref="cubes"/>, so the per-frame near check walks only them.</summary>
    readonly List<Cube> nests = new();
    /// <summary>CFunctionCubeService::CollectNurturingCubes: the field's nests.</summary>
    public IReadOnlyList<Cube> Nests => nests;
    /// <summary>Kind 7 (Breeding) and kind 8 (Farming) cubes among <see cref="cubes"/>, so CollectHomemade is O(homemade count).</summary>
    readonly List<Cube> homemade = new();

    public int Count => cubes.Count;
    /// <summary>Bumped whenever a function cube is added or removed, for zero-alloc change detection.</summary>
    public int Version { get; private set; }
    public int PendingCount => pending.Count;
    public IEnumerable<Cube> All => cubes.Values;
    /// <summary>The cubes as the concrete value collection: a <c>foreach</c> over it does not box its enumerator.</summary>
    public Dictionary<string, Cube>.ValueCollection Values => cubes.Values;

    /// <summary>
    /// The effect service the state sounds play through (vfunc_11 @0x141226950, functioncubeobject.cpp:656-670): a kept
    /// effect at the cube (FUN_1411a49c0, the request's kind 0 and the entity's node) and its stop (FUN_1411a6060). Null:
    /// nothing plays (<see cref="Cube.Sound"/> still says what would). The client's cube plays its state's sound when it is
    /// made (vfunc_11 from the entity's state set); a cube placed here before the field's effect layer is bound had nothing to
    /// play through, so the bind plays each cube's current state sound then. A bind that replaces another service first stops
    /// the kept sounds through the old one (its ids are not the new one's).
    /// </summary>
    public ICubeSounds Sounds
    {
        get => sounds;
        set
        {
            if (ReferenceEquals(value, sounds)) return;
            foreach (var c in cubes.Values) { StopSound(c); StopLoopSound(c); }
            sounds = value;
            if (value == null) return;
            foreach (var c in cubes.Values) { PlaySound(c); UpdateHomemadeLoopSound(c); }
        }
    }
    ICubeSounds sounds;

    /// <summary>CHomemadeCubeObject::FUN_141229120 (@0x141229120, functioncubeobject.cpp:1391-1407) host predicate deciding
    /// whether a breeding (7) or farming (8) cube should play its second/reactable sound (<see cref="Cube.LoopSound"/>).</summary>
    public Func<Cube, bool> HomemadeLoopSoundAllowed { get; set; }

    /// <summary>A cube was added (AddCube) or removed (RemoveCube); the host follows it (the booty popups, the action key).</summary>
    public Action<Cube> Added, Removed;
    /// <summary>A cube's state changed (<see cref="SetState"/> / <see cref="Apply(FunctionCubeState)"/> / <see cref="EndOfSequence"/>); animated cubes follow its sequence (the state sound plays from the change itself, <see cref="Sounds"/>).</summary>
    public Action<Cube> StateChanged;

    /// <summary>A nest's pet was made (SpawnPet / ChangePetLevel → OnObjectCreated) or removed (FUN_141bbb7f0: the swap and
    /// the nest's dtor @0x14122b260, :1774-1781). The host draws the pet and its slime event bar.</summary>
    public Action<Cube, Pet> PetAdded, PetRemoved;
    /// <summary>A nest with a pet took a record (vfunc_1 / vfunc_14 → the pet's FUN_140a4f230(m_nE0, m_nE8)): the bar's values.</summary>
    public Action<Cube, Pet> NurtureChanged;
    /// <summary>A nest with a pet was turned (<see cref="Turn"/>): the pet's direction z is the cube's new
    /// <see cref="Cube.Rotation"/> (CNurturingCubeObject::vfunc_5 → the pet's vfunc_21).</summary>
    public Action<Cube> Turned;

    /// <summary>FUN_1408a0190 (@0x1408a0190, ugcmapdata_1.cpp:85-92): an item subtype's object code: 3 is 1, 4 is 2, 5 to 7
    /// are 4, else 0.</summary>
    public static int ObjCodeOf(int subtype) => subtype switch { 3 => 1, 4 => 2, 5 or 6 or 7 => 4, _ => 0 };

    /// <summary>The cube id: Format("%d_%d", objCode, cell key) (AddPendingCube :2627-2628, FUN_1410d0000 :3351).</summary>
    public static string Key(int objCode, int cellKey) => $"{objCode}_{cellKey}";

    public Cube Find(string id) => id != null && cubes.TryGetValue(id, out var c) ? c : null;

    /// <summary>
    /// Switches off and forgets the outlined cubes of <paramref name="lit"/> that have left the table. In the client the outline is
    /// on the cube's own entity, which goes with the cube (RemoveCube @0x141230df0); here it is kept by the cell, over a cube
    /// placed again in it, so the new cube starts without one and its next poll says whether it gets it. No allocation.
    /// </summary>
    internal void SwitchOffGone(List<Cube> lit, Action<int, bool> highlight)
    {
        for (int i = lit.Count - 1; i >= 0; i--)
        {
            var c = lit[i];
            if (ReferenceEquals(Find(c.Id), c)) continue;
            lit.RemoveAt(i);
            c.Highlighted = false;
            highlight?.Invoke(c.CellKey, false);
        }
    }

    public Cube FindPending(string id) => id != null && pending.TryGetValue(id, out var c) ? c : null;

    /// <summary>
    /// CreateCube's function cube part and FUN_1410d0000 for a placed cube at <paramref name="cellKey"/>: nothing unless the
    /// item's install object has a function cube; else the pending cube (AddPendingCube), then the object: vfunc_2 takes
    /// the row, plays the default state as at creation (vfunc_12(m_nState, true)), and AddCube passes on the pending
    /// cube's state when a record had set one (vfunc_14 → vfunc_12(state, false)). Null when no cube was made.
    /// </summary>
    public Cube Place(int cellKey, int itemSubtype, ObjectData obj, int itemId, long owner, Vector3 position, float rotation = 0)
    {
        if (obj == null || !obj.Cube.Enabled) return null;
        int objCode = ObjCodeOf(itemSubtype);
        string id = Key(objCode, cellKey);
        AddPending(id, obj.Cube.ControlType);
        var c = new Cube
        {
            Id = id, Service = this, Data = obj.Cube, CellKey = cellKey, ObjectId = (int)obj.Id, Kind = obj.Cube.ControlType, ItemId = itemId, Owner = owner, Position = position,
            Rotation = rotation,
            ByActionKey = obj.Cube.StateChangeAction == 1 && obj.Cube.ControlType is 3 or 7 or 8 or 9,
            ByAttack = obj.Cube.ControlType == 3 && obj.Cube.StateChangeAction == 2,
        };
        SetState(c, obj.Cube.DefaultState, true);
        if (c.Kind == 0xd)
        {
            c.Nurture = new Nurturing();
            SpawnPet(c);
        }
        AddCube(c);
        return c;
    }

    /// <summary>AddPendingCube: a pending cube of the kind (CreateCubeObject) under the id; replaces one of that id.</summary>
    void AddPending(string id, int kind) =>
        pending[id] = new Cube { Id = id, Kind = kind, Nurture = kind == 0xd ? new Nurturing() : null };

    /// <summary>AddCube (@0x141230c90): the pending twin's state when it had one (TransferPendingState → vfunc_14), then the
    /// table.</summary>
    void AddCube(Cube c)
    {
        if (pending.Remove(c.Id, out var old) && old.StateSet)
        {
            SetState(c, old.State, false);
            if (c.Nurture != null && old.Nurture != null) TakeNurture(c, old.Nurture);
        }
        if (cubes.TryGetValue(c.Id, out var was))
        {
            StopSound(was);
            StopLoopSound(was);
            if (was.Nurture != null) nests.Remove(was);
            if (was.IsHomemade) homemade.Remove(was);
        }
        cubes[c.Id] = c;
        if (c.Nurture != null) nests.Add(c);
        if (c.IsHomemade) homemade.Add(c);
        Version++;
        Added?.Invoke(c);
    }

    /// <summary>
    /// The nest's part of vfunc_2 (@0x14122b6e0, :1828-1845): m_nE8 is the largest requiredGrowth, then SpawnPet(m_nLevel):
    /// with fewer than three requiredGrowth marks nothing; else the level's pluralNpcID makes the pet.
    /// </summary>
    void SpawnPet(Cube c)
    {
        var n = c.Nurture;
        var row = c.Data?.Nurture;
        if (n == null || row == null) return;
        foreach (var v in row.RequiredGrowth.Values) if ((long)v > n.MaxGrowth) n.MaxGrowth = (long)v;
        NewPet(c, row, n.Level);
    }

    /// <summary>SpawnPet's and ChangePetLevel's common part: three marks or more and the level's npc, else nothing.</summary>
    bool NewPet(Cube c, ObjectData.Nurturing row, ushort level)
    {
        if (row.RequiredGrowth.Count < 3) return false;
        ulong a = row.RequiredGrowth.TryGetValue(1, out var ga) ? ga : 300;
        ulong b = row.RequiredGrowth.TryGetValue(2, out var gb) ? gb : 500;
        if (!row.PluralNpcIds.TryGetValue((short)level, out int npc)) return false;
        if (c.Nurture.Pet is { } old)
        {
            c.Nurture.Pet = null;
            PetRemoved?.Invoke(c, old);
        }
        var pet = c.Nurture.Pet = new Pet { ObjectId = nextPetId++, NpcId = npc, GaugeA = (int)a, GaugeB = (int)b, QuestTag = row.QuestTag };
        PetAdded?.Invoke(c, pet);
        return true;
    }

    /// <summary>ChangePetLevel (@0x14122ce80): only a nest with a pet, at another level, with three marks or more; the level's
    /// npc replaces the pet (the old one removed, FUN_141bbb7f0).</summary>
    void ChangePetLevel(Cube c, ushort level)
    {
        var n = c.Nurture;
        if (n?.Pet == null || n.Level == level || c.Data?.Nurture is not { } row) return;
        NewPet(c, row, level);
    }

    /// <summary>vfunc_14 (@0x14122b530, :1807-1826): the pending twin's nest fields, after ChangePetLevel to its level.</summary>
    void TakeNurture(Cube c, Nurturing src)
    {
        ChangePetLevel(c, src.Level);
        Store(c, src.Time, src.Growth, src.Level, src.MaxLevel, src.F4, src.C0);
    }

    /// <summary>The fields stored after ChangePetLevel (vfunc_1 :1794-1799), then the pet's m_pD48 and bar (:1800-1804).</summary>
    void Store(Cube c, long time, long growth, ushort level, ushort maxLevel, int f4, long c0)
    {
        var n = c.Nurture;
        n.Growth = growth;
        n.Time = time;
        n.MaxLevel = maxLevel;
        n.F4 = f4;
        n.Level = level;
        n.C0 = c0;
        if (n.Pet is { } pet)
        {
            pet.C0 = c0;
            NurtureChanged?.Invoke(c, pet);
        }
    }

    /// <summary>
    /// FUN_141232330 (@0x141232330, functioncubeobject.cpp:2937-2950), from FUN_1410c2840's turn of the cube at a cell: the
    /// first function cube of that cell key (m_nArg) takes vfunc_5(degrees). Only the nest's (CNurturingCubeObject::vfunc_5
    /// @0x14122b9f0) does anything: its pet faces the new z (<see cref="Turned"/>). False without a cube there.
    /// </summary>
    public bool Turn(int cellKey, float degrees)
    {
        foreach (var c in cubes.Values)
        {
            if (c.CellKey != cellKey) continue;
            c.Rotation = degrees;
            if (c.Nurture?.Pet != null || c.Kind == 7) Turned?.Invoke(c);
            return true;
        }
        return false;
    }

    /// <summary>RemoveCube (@0x141230df0): the cube of the id leaves the table (with its entity). True when one was there.
    /// The pending cube of the id stays, as in the client.</summary>
    public bool Remove(int itemSubtype, int cellKey) => Remove(Key(ObjCodeOf(itemSubtype), cellKey));

    public bool Remove(string id)
    {
        if (!cubes.Remove(id, out var c)) return false;
        StopSound(c);                                                // the dtor (@0x141225270, :425-428)
        StopLoopSound(c);                                            // ~CHomemadeCubeObject (@0x141228430, :1185-1189)
        if (c.Nurture != null) nests.Remove(c);
        if (c.IsHomemade) homemade.Remove(c);
        Version++;
        Removed?.Invoke(c);
        if (c.Nurture?.Pet is { } pet)
        {
            // the nest's dtor (:1774-1781) removes its pet
            c.Nurture.Pet = null;
            PetRemoved?.Invoke(c, pet);
        }
        return true;
    }

    /// <summary>A new field: the client makes a new service per field (the pc's field objects go with it).</summary>
    public void Clear()
    {
        foreach (var c in cubes.Values.ToList()) Remove(c.Id);
        pending.Clear();
    }

    /// <summary>FUN_141239e40 (@0x141239e40): a flagged record's state is its move: 0 → 3, 1 → 4, 2 → 5.</summary>
    public static int MoveOf(int state) => state switch { 1 => 4, 0 => 3, 2 => 5, _ => state };

    /// <summary>FUN_14122edc0 (@0x14122edc0): a move's still state: 3 → 0, 4 → 1, 5 → 2.</summary>
    public static int StillOf(int state) => state switch { 4 => 1, 3 => 0, 5 => 2, _ => state };

    /// <summary>
    /// vfunc_12 (@0x141226a90): a state outside 0-5 is refused (assert); else m_nState, then FUN_141226c20: a still state
    /// plays as is, a move with <c>vfunc_10(state, true)</c>. vfunc_10: a state without a sequence goes on to its still state
    /// when it is a move (vfunc_12(still, false), and nothing more here); else its sequence plays when the row's +0x04
    /// (m_nCubeId, the object's UseKfm) is set (one of its list at random; the list holds one name); then its sound (vfunc_11),
    /// with or without a sequence.
    /// </summary>
    public static void SetState(Cube c, int state, bool init)
    {
        if (state < 0 || state >= 6) return;
        c.State = state;
        if (c.Data == null) return;                                  // m_ent == 0 (:679): a pending cube only keeps the state
        bool move = state >= 3;
        string seq = c.Data.Sequences[state];
        if (seq == "" && move)
        {
            SetState(c, StillOf(state), false);
            return;
        }
        c.Sequence = c.Kind == 7 || c.Data.UseKfm != 0 ? seq : "";
        c.Sound = c.Data.Effects[state];
        PlaySound(c);
        UpdateHomemadeLoopSound(c);
        // FUN_141226c20's !bFlag tail: FUN_141227cd0 (@0x141227cd0, :988-1001) on a still state
        if (!init && state < 3) c.CollisionGroup = CollisionGroupOf(c.Data, state);
    }

    /// <summary>FUN_141227cd0 (@0x141227cd0, functioncubeobject.cpp:988-1001): the PhysX group a still state puts a generated
    /// cube's box in: 9 (collides) when the row's physics of the state (+0x80, ZeroPhysics / FirstPhysics / SecondPhysics) is
    /// set, else 5 (no query takes it). 0 for a move or no row.</summary>
    public static int CollisionGroupOf(ObjectData.FunctionCube row, int state) =>
        row == null || state is < 0 or >= 3 ? 0 : row.Physics[state] != 0 ? 9 : 5;

    /// <summary>The cube at the placed cell key (the client keys its cubes by id; one cube per cell), null for none.</summary>
    public Cube AtCell(int cellKey)
    {
        foreach (var c in cubes.Values) if (c.CellKey == cellKey) return c;
        return null;
    }

    /// <summary>vfunc_11 (@0x141226950, functioncubeobject.cpp:656-670): the kept sound stops, then the state's sound, when
    /// it has one, plays at the cube and is kept. The client leaves the stopped id in m_nSoundHandle when the new state
    /// has no sound (stopping it again later finds nothing); here it is cleared, as the ids of the effect layer are
    /// numbered again and a stale one could stop another effect.</summary>
    static void PlaySound(Cube c)
    {
        StopSound(c);
        if (c.Sound != "" && c.Service?.Sounds is { } fx) c.SoundHandle = fx.Play(c.Sound, c.Position);
    }

    static void StopSound(Cube c)
    {
        if (c.SoundHandle == 0) return;
        c.Service?.Sounds?.Stop(c.SoundHandle);
        c.SoundHandle = 0;
    }

    /// <summary>CHomemadeCubeObject::FUN_141229120 (@0x141229120, functioncubeobject.cpp:1391-1407) + vfunc_17 (:1635, :1729):
    /// true when a homemade cube may play its second/reactable sound (m_str108 / Data.ReactableEffect).</summary>
    public static bool CanPlayHomemadeLoopSound(Cube c, bool hasPlayer, bool designMode, long accountId, uint masteryExp, uint requiredMastery)
    {
        if (!hasPlayer || c == null || !c.IsHomemade || !c.Usable) return false;
        if (c.State == 1) return false;
        if (c.OwnerOnlyUse && c.Owner != accountId) return false;
        if (designMode) return false;
        return requiredMastery <= masteryExp;
    }

    /// <summary>CFunctionCubeService::FUN_141232260 (@0x141232260, functioncubeobject.cpp:2925-2934): calls
    /// CHomemadeCubeObject::vfunc_4 (:1199-1218) on every homemade cube when mastery 5 (breeding) or 6 (farming) changes.
    /// Zero allocations.</summary>
    public void RefreshHomemadeSounds()
    {
        for (int i = 0; i < homemade.Count; i++) UpdateHomemadeLoopSound(homemade[i]);
    }

    /// <summary>CHomemadeCubeObject::vfunc_4 (@0x1412284d0, :1199-1218) and vfunc_11 (@0x141228e40, :1319-1339):
    /// stops any kept m_nSoundHandle2, then plays m_str108 (ReactableEffect) when FUN_141229120 passes.</summary>
    static void UpdateHomemadeLoopSound(Cube c)
    {
        StopLoopSound(c);
        if (c == null || !c.IsHomemade) return;
        string effect = c.Data?.ReactableEffect ?? "";
        if (effect.Length == 0) return;
        if (c.Service?.HomemadeLoopSoundAllowed is { } allow && allow(c))
        {
            c.LoopSound = effect;
            if (c.Service.Sounds is { } fx) c.LoopSoundHandle = fx.Play(effect, c.Position);
        }
    }

    static void StopLoopSound(Cube c)
    {
        c.LoopSound = "";
        if (c.LoopSoundHandle == 0) return;
        c.Service?.Sounds?.Stop(c.LoopSoundHandle);
        c.LoopSoundHandle = 0;
    }

    /// <summary>EndOfSequence (@0x141226d70): a move's sequence ended; the cube goes to the move's still state.</summary>
    public static void EndOfSequence(Cube c)
    {
        if (c.State is 3 or 4 or 5) SetState(c, StillOf(c.State), false);
    }

    /// <summary>Instance form of <see cref="EndOfSequence(Cube)"/> that also notifies <see cref="StateChanged"/>.</summary>
    public bool CompleteMoveSequence(string cubeId)
    {
        if (Find(cubeId) is not { } c || c.State is not (3 or 4 or 5)) return false;
        SetState(c, StillOf(c.State), false);
        StateChanged?.Invoke(c);
        return true;
    }

    /// <summary>
    /// ReadCubeState (@0x141230310) applied: the cube of the id, else its pending twin, else nothing (the client reads no
    /// more of the record; <see cref="FunctionCubeReply"/> reads it whole). The flag turns the state into its move; a
    /// pending cube keeps it for AddCube (FUN_1412271c0), a cube plays it (vfunc_12(state, false)). Null when no cube.
    /// </summary>
    public Cube Apply(FunctionCubeState s)
    {
        if (s == null) return null;
        bool isPending = false;
        if (!cubes.TryGetValue(s.Id, out var c))
        {
            if (!pending.TryGetValue(s.Id, out c)) return null;
            isPending = true;
        }
        int state = s.Flag ? MoveOf(s.State) : s.State;
        if (isPending) { c.State = state; c.StateSet = true; }
        else { SetState(c, state, false); StateChanged?.Invoke(c); }
        // CNurturingCubeObject::vfunc_1: ChangePetLevel (no pet on a pending nest), then the fields
        if (c.Nurture != null && s.Nurture is { } r)
        {
            ChangePetLevel(c, r.Level);
            Store(c, r.Time, r.E0, r.Level, r.MaxLevel, r.F4, r.C0);
        }
        return c;
    }

    /// <summary>The record reader's question: is the record of this id a nurturing cube's (CNurturingCubeObject::vfunc_1
    /// reads its pet fields)? The table's kind 0xd, the cube or its pending twin.</summary>
    public bool IsNurturing(int index, string id) => (Find(id) ?? FindPending(id))?.Kind == 0xd;

    /// <summary>The 0x0B/0x0C/0x0E handler's question (functioncubeobject.cpp:2562-2570): is the owner the own pc and the id a
    /// nurturing cube in m_mapCubes (not a pending one)? Only then does the client read the daily records.</summary>
    public static bool OwnNurture(FunctionCubes cubes, long owner, string id, long ownCharacterId) =>
        owner == ownCharacterId && cubes?.Find(id) is { Kind: 0xd, Nurture: not null };

    /// <summary>FUN_1408a1360 (@0x1408a1360, ugcmapdata_1.cpp:268): both positions share the same 150-unit cube Z layer.</summary>
    public static bool SameCubeLayer(Vector3 a, Vector3 b) => (int)(a.Z / 150f) == (int)(b.Z / 150f);

    /// <summary>CNurturingCubeObject::GetPetNpcId (@0x14122c410, functioncubeobject.cpp:2003): the level's pluralNpcID.</summary>
    public static int PetNpcId(Cube c)
    {
        if (c?.Nurture is not { } n) return 0;
        return c.Data?.Nurture?.PluralNpcIds.TryGetValue((short)n.Level, out int npc) == true ? npc : 0;
    }

    /// <summary>CNurturingCubeObject::FUN_14122c340 (@0x14122c340, functioncubeobject.cpp:1988-2001): true on the owner's
    /// home when the pet reached max level and max growth (ready to gift).</summary>
    public static bool IsGiftReady(Cube c, bool ownHome)
    {
        if (!ownHome || c?.Nurture is not { } n) return false;
        if (n.Level > n.MaxLevel) return true;
        return n.Growth >= n.MaxGrowth && n.Level == n.MaxLevel;
    }

    /// <summary>CNurturingCubeObject::FUN_14122d200 (@0x14122d200, functioncubeobject.cpp:2183-2198): the StateNurturing
    /// sub-state (0xa7 gift, 0xa5 eat, 0xa6 play; 0 without a pet).</summary>
    public static int NurturingActionSub(Cube c, bool ownHome)
    {
        if (c?.Nurture?.Pet == null) return 0;
        if (ownHome) return IsGiftReady(c, true) ? NurturingPetStates.SubGift : NurturingPetStates.SubEat;
        return NurturingPetStates.SubPlay;
    }

    /// <summary>CNurturingCubeObject::ShowNoticeOnce (@0x14122d2a0, functioncubeobject.cpp:2201-2208): the notice only when
    /// m_bNotice is armed, which it disarms, so it shows once per approach.</summary>
    static NurtureNotice? ShowNoticeOnce(Nurturing n, NurtureNotice notice)
    {
        if (!n.Notice) return null;
        n.Notice = false;
        return notice;
    }

    /// <summary>CNurturingCubeObject::ShowErrorNotice (@0x14122c7b0, functioncubeobject.cpp:2048-2075) of a nest: error 1
    /// "s_error_nurturing_invalid_item" (as it is), 2 "s_error_nurturing_eat_maxcount", 3 "s_error_nurturing_play_maxcount" and
    /// 4 "s_error_nurturing_invalid_play" (with the level's npc, <see cref="PetNpcId"/>), through ShowNoticeOnce. Null for no notice.</summary>
    static NurtureNotice? ShowErrorNotice(Cube c, int error)
    {
        if (c?.Nurture is not { } n) return null;
        string key = error switch
        {
            1 => "s_error_nurturing_invalid_item",
            2 => "s_error_nurturing_eat_maxcount",
            3 => "s_error_nurturing_play_maxcount",
            4 => "s_error_nurturing_invalid_play",
            _ => null,
        };
        if (key == null) return null;
        return ShowNoticeOnce(n, error == 1 ? new NurtureNotice(key, 0, false, 0, 0, Named: false) : new NurtureNotice(key, PetNpcId(c), false, 0, 0));
    }

    /// <summary>CNurturingCubeObject::FUN_14122bda0 (@0x14122bda0, functioncubeobject.cpp:1924-1985): checks whether the local
    /// player can nurture the nest now, optionally emitting a one-shot near notice when refused.</summary>
    public static bool CanUseNurturing(Cube c, string questTag, bool termTagRunning, bool ownHome, bool hasFeedItem,
        int eatenToday, uint eatMax, bool playedThisCube, int playedToday, uint playMax, out NurtureNotice? notice)
    {
        notice = null;
        if (c?.Nurture is not { } n || c.Data?.Nurture is not { } row) return false;
        if (string.IsNullOrEmpty(questTag) || !string.Equals(row.QuestTag, questTag, StringComparison.Ordinal) || !termTagRunning)
            return false;
        if (IsGiftReady(c, ownHome))
        {
            n.Notice = false;
            return true;
        }
        if (ownHome)
        {
            if (n.Growth >= n.MaxGrowth && n.Level < n.MaxLevel)
            {
                notice = ShowNoticeOnce(n, new NurtureNotice("s_error_nurturing_invalid_eat", PetNpcId(c), false, 0, 0));
                return false;
            }
            if (!hasFeedItem)
            {
                notice = ShowErrorNotice(c, 1);
                return false;
            }
            if (eatMax == 0 || (uint)eatenToday < eatMax)
            {
                n.Notice = false;
                return true;
            }
            notice = ShowNoticeOnce(n, new NurtureNotice("s_error_nurturing_invalid_eat", PetNpcId(c), false, 0, 0));
            return false;
        }
        if (playedThisCube)
        {
            notice = ShowErrorNotice(c, 4);
            return false;
        }
        if ((uint)playedToday < playMax)
        {
            n.Notice = false;
            return true;
        }
        notice = ShowErrorNotice(c, 3);
        return false;
    }

    /// <summary>The notice FUN_14122c460 shows: the key (a common string, formatted with the pet's npc name and, unless
    /// <see cref="Counted"/> is false, the day's count and its maximum). <see cref="Named"/> false: the common string as it is.</summary>
    public readonly record struct NurtureNotice(string Key, int NpcId, bool Counted, uint Done, uint Max, bool Named = true);

    /// <summary>
    /// FunctionCubeService::OnTick (@0x141230950, :2347-2353) runs vfunc_3 of every cube; the nest's part
    /// (CNurturingCubeObject::vfunc_3 @0x14122b870, :1847-1870), with a local player: near is the pc (<paramref name="pc"/>,
    /// MS2 coordinates) closer than <paramref name="near"/> (the m_near constant); a change sets m_bNear and m_bNotice to it.
    /// No allocation.
    /// STILL-OPEN: the day reset of the same update (FUN_14122d190: m_nF4 0, m_nTime the server time) and MyPC's
    /// IsDailyRecordStale / ResetDailyRecords.
    /// </summary>
    public void TickNests(Vector3 pc, float near)
    {
        for (int i = 0; i < nests.Count; i++)
        {
            var n = nests[i].Nurture;
            bool now = Vector3.Distance(pc, nests[i].Position) < near;
            if (n.Near == now) continue;
            n.Near = now;
            n.Notice = now;
        }
    }

    /// <summary>
    /// FUN_14122f270 mode 0x0D (:2581-2597, the caller checks the own pc and owner) → ShowErrorNotice (@0x14122c7b0): the nest of
    /// the id, error 1 "s_error_nurturing_invalid_item" (as it is), 2 "s_error_nurturing_eat_maxcount", 3
    /// "s_error_nurturing_play_maxcount" and 4 "s_error_nurturing_invalid_play" (formatted with the level's npc, GetPetNpcId
    /// @0x14122c410: pluralNpcID of m_nLevel, else 0); shown once (ShowNoticeOnce @0x14122d2a0): only with m_bNotice, which
    /// it clears. Null for no notice.
    /// </summary>
    public NurtureNotice? NurtureError(string id, int error) =>
        Find(id) is { Kind: 0xd, Nurture: not null } c ? ShowErrorNotice(c, error) : null;

    /// <summary>
    /// FUN_14122c460(nMode) (@0x14122c460): with the nest's pet, its bar again (FUN_140a4f230(m_nE0, m_nE8), <see cref="NurtureChanged"/>);
    /// then mode 0 on the own home (the cube map's owner account is the pc's) says the pet ate, "s_msg_nurturing_eat_success_nocount"
    /// when NurturingEatMaxCount is 0, else "s_msg_nurturing_eat_success" with the fed count (m_list1650) of the maximum; on another's
    /// home it says it played, "s_msg_nurturing_play_success" with the played count (m_list1680) of NurturingPlayMaxCount. Mode 1
    /// updates the bar only. Null for no notice.
    /// </summary>
    public NurtureNotice? NurtureDone(string id, int mode, bool ownHome, int eaten, int played, uint eatMax, uint playMax)
    {
        if (Find(id) is not { Nurture: { Pet: { } pet } } c) return null;
        NurtureChanged?.Invoke(c, pet);
        if (mode != 0) return null;
        if (!ownHome) return new NurtureNotice("s_msg_nurturing_play_success", pet.NpcId, true, (uint) played, playMax);
        return eatMax == 0
            ? new NurtureNotice("s_msg_nurturing_eat_success_nocount", pet.NpcId, false, 0, 0)
            : new NurtureNotice("s_msg_nurturing_eat_success", pet.NpcId, true, (uint) eaten, eatMax);
    }

    /// <summary>The record reader's other question: has ReadCubeState a cube or a pending twin for this id (neither drops the
    /// record, functioncubeobject.cpp:2607-2612)?</summary>
    public bool Has(string id) => Find(id) != null || FindPending(id) != null;

    /// <summary>
    /// FUN_14122f270 modes 2 and 3 (each record, ReadCubeState) and mode 6 (the use reply, :2426-2490): nothing without the
    /// own pc; else the cube of the id, kind 3 only: a cube with a sub-kind opens its dialog when the flag is set and the
    /// reply is the own pc's (OpenSubKindDialog, which opens only in state 2 or 5); else a furniture cube (HasModel), for the
    /// own pc only, is taken into use (flag set) or left (no flag, while the pc is in state 0x29); else a cube with a web link
    /// opens it, for anyone. <paramref name="inFurniture"/> is GetCurStateId() == 0x29.
    /// </summary>
    public UseResult Apply(FunctionCubeReply r, long ownCharacterId, bool hasOwnPc = true, bool inFurniture = false)
    {
        if (r == null) return default;
        switch (r.Kind)
        {
            case FunctionCubeKind.States:
            case FunctionCubeKind.State:
                foreach (var s in r.States) Apply(s);
                return default;
            case FunctionCubeKind.Use:
            {
                if (!hasOwnPc) return default;
                bool mine = ownCharacterId == r.Owner;
                var c = Find(r.CubeId);
                if (c == null || c.Kind != 3) return default;
                if (c.SubKind != 0)
                {
                    if (r.Flag && mine && c.InSecondState && c.SubKind is 1 or 4 or 5 or 6 or 7)
                        return new UseResult(UseAction.OpenDialog, c, c.SubKind);
                    return new UseResult(UseAction.None, c);
                }
                if (c.HasModel)
                {
                    if (!mine) return new UseResult(UseAction.None, c);
                    if (r.Flag) return new UseResult(UseAction.UseFurniture, c);
                    return inFurniture ? new UseResult(UseAction.LeaveFurniture, c) : new UseResult(UseAction.None, c);
                }
                if (c.HasWebLink) return new UseResult(UseAction.OpenWeb, c);
                return new UseResult(UseAction.None, c);
            }
            case FunctionCubeKind.LifeSkillSuccess:
            {
                // FUN_14122f270 case 9 (@0x14122f270, functioncubeobject.cpp:2492-2529): local pc == owner, homemade cube
                if (!hasOwnPc || ownCharacterId != r.Owner) return default;
                if (Find(r.CubeId) is not { IsHomemade: true } c || c.Data == null) return default;
                c.HarvestTime = r.Time;
                return new UseResult(UseAction.HomemadeSuccess, c, Count: r.Count);
            }
            case FunctionCubeKind.LifeSkillFail:
            {
                // FUN_14122f270 case 10 (@0x14122f270, functioncubeobject.cpp:2531-2553): local pc == owner, homemade cube
                if (!hasOwnPc || ownCharacterId != r.Owner) return default;
                if (Find(r.CubeId) is not { IsHomemade: true } c) return default;
                c.HarvestTime = r.Time;
                return new UseResult(UseAction.HomemadeFail, c);
            }
        }
        return default;
    }

    /// <summary>ClientConstants::FunctionCubeDistance (+0xf80, constantsblocks.cpp:775): default reach for Space action key.</summary>
    public const float DefaultActionRange = 135f;

    /// <summary>
    /// FUN_141230f60 (@0x141230f60, functioncubeobject.cpp:2700-2720): the nearest usable cube (vfunc_15) within
    /// <paramref name="range"/> of <paramref name="point"/> (the 3D distance; a tie keeps the later one, `fDist &gt; fBest`),
    /// skipping cubes with StateChangePermission == 1 (m_n84, FUN_140e5cc00) owned by another account (:2705).
    /// Uses Dictionary&lt;string, Cube&gt;.ValueCollection's struct enumerator (0 B allocated).
    /// </summary>
    public Cube NearestUsable(Vector3 point, float range, long accountId = 0)
    {
        float best = float.MaxValue;
        Cube found = null;
        foreach (var c in cubes.Values)
        {
            if (c.OwnerOnlyUse && c.Owner != accountId) continue;
            if (!c.Usable) continue;
            float d = Vector3.Distance(point, c.Position);
            if (d > range || d > best) continue;
            found = c;
            best = d;
        }
        return found;
    }

    /// <summary>
    /// CFunctionCubeService::CollectHomemadeCubes (@0x141232660, functioncubeobject.cpp:2976-2992): fills
    /// <paramref name="into"/> with every kind 7 (Breeding) or 8 (Farming) cube not forbidden to
    /// <paramref name="accountId"/> (StateChangePermission == 1 &amp;&amp; Owner != accountId). O(homemade count), O(1) when
    /// empty, zero allocations when <paramref name="into"/> is reused.
    /// </summary>
    public void CollectHomemade(List<Cube> into, long accountId)
    {
        into.Clear();
        for (int i = 0; i < homemade.Count; i++)
        {
            var c = homemade[i];
            if (c.OwnerOnlyUse && c.Owner != accountId) continue;
            into.Add(c);
        }
    }

    /// <summary>
    /// CHomemadeCubeObject::FUN_141229000 (@0x141229000, functioncubeobject.cpp:1360-1370) + CBreedingCubeObject::vfunc_17
    /// (@0x14122a670, :1635-1646) / CFarmingCubeObject::vfunc_17 (@0x14122b060, :1729-1740):
    /// rejects state 1 when <paramref name="watchCooldown"/> is true, rejects design/planner mode (PlotMode == 1),
    /// and requires <paramref name="requiredMastery"/> &lt;= <paramref name="masteryExp"/>.
    /// </summary>
    public static bool CanUseHomemade(Cube c, bool watchCooldown, bool designMode, uint masteryExp, uint requiredMastery)
    {
        if (c == null || !c.IsHomemade) return false;
        if (watchCooldown && c.State == 1) return false;
        if (designMode) return false;
        return requiredMastery <= masteryExp;
    }

    /// <summary>CFunctionCubeService::FindNearestCubeOfKind (@0x1412312d0, functioncubeobject.cpp:2726-2753):
    /// nearest usable cube of <paramref name="kind"/> within 3D <paramref name="range"/> whose owner permission allows
    /// <paramref name="ownerAccountId"/>. Used by CSmartPushAutoFunctionCubeObject::FUN_140dd4230 (smartpush.cpp:1295).
    /// Zero allocations.</summary>
    public Cube FindNearestCubeOfKind(Vector3 playerPos, float range, long ownerAccountId, int kind)
    {
        if (kind <= 0) return null;
        float best = float.MaxValue;
        Cube found = null;
        if (kind is 7 or 8)
        {
            for (int i = 0; i < homemade.Count; i++)
            {
                var c = homemade[i];
                if (c.Kind != kind || !c.Usable) continue;
                if (c.OwnerOnlyUse && c.Owner != ownerAccountId) continue;
                float dist = Vector3.Distance(playerPos, c.Position);
                if (dist > range || dist > best) continue;
                best = dist;
                found = c;
            }
            return found;
        }
        foreach (var c in cubes.Values)
        {
            if (c.Kind != kind || !c.Usable) continue;
            if (c.OwnerOnlyUse && c.Owner != ownerAccountId) continue;
            float dist = Vector3.Distance(playerPos, c.Position);
            if (dist > range || dist > best) continue;
            best = dist;
            found = c;
        }
        return found;
    }

    /// <summary>
    /// CFunctionCubeService::FUN_14122f270 mode 6 web-link cube (functioncubeobject.cpp:2480-2492):
    /// openType 0 opens the system browser (FUN_1418fe220); openType 1 requires feature 0x3b and navigates UIWebBrowserBase
    /// (0x4e6a); openType 2 requires feature 0x5c and navigates 0x4e6a. Returns the URL when allowed, else null.
    /// </summary>
    public static string ResolveWebUrl(Cube c, Func<int, bool> featureEnabled, out int openType)
    {
        openType = 0;
        if (c?.Data == null || string.IsNullOrEmpty(c.Data.WebUrl)) return null;
        openType = c.Data.WebOpenType;
        if (openType == 0) return c.Data.WebUrl;
        if (openType == 1) return featureEnabled?.Invoke(0x3b) == true ? c.Data.WebUrl : null;
        if (openType == 2) return featureEnabled?.Invoke(0x5c) == true ? c.Data.WebUrl : null;
        return null;
    }
}

/// <summary>
/// FunctionCubeAction (key 1 in Unk_ActionKeyManager::m_actions, actionkeyobject.cpp:515, :2020-2120) and
/// CFunctionCubeObject::vfunc_6 / vfunc_8 / vfunc_9 (functioncubeobject.cpp:587-629): polls the nearest usable function
/// cube in reach (0 B per poll), tracks target-change refresh (m_n20), formats the action tooltip caption, and sends
/// FunctionCube mode 5 on Space press.
/// </summary>
public struct FunctionCubeActionState
{
    /// <summary>Action key code (FunctionCubeAction::vfunc_5 @0x14095b470, actionkeyobject.cpp:2024).</summary>
    public const int ActionKey = 1;
    /// <summary>Common string 0x63e prefix in CFunctionCubeObject::vfunc_6 (functioncubeobject.cpp:597).</summary>
    public const int CaptionPrefixId = 0x63e;
    /// <summary>Notice 99 when trying to use a trigger-editor cube (subKind 1) in free-build mode (actionkeyobject.cpp:2078).</summary>
    public const int FreeBuildTriggerEditorNotice = 99;

    /// <summary>m_str18: id of the currently polled cube, "" when none.</summary>
    public string CurrentId;
    /// <summary>Cached reference to the polled cube (valid for the last passing Poll).</summary>
    public FunctionCubes.Cube Current;
    /// <summary>m_n20 (vfunc_10 @0x14095b690): true when the last poll switched to a different cube id (vfunc_9).</summary>
    public bool Changed;
    /// <summary>m_id: the highlighted cube's entity (its cell key, <see cref="FunctionCubes.Cube.CellKey"/>), valid while
    /// <see cref="Highlighted"/>.</summary>
    public int HighlightedKey;
    /// <summary>m_id != kENTITY_INVALID: a cube is highlighted.</summary>
    public bool Highlighted;
    /// <summary>SetEntityHighlight(entity, on, 1, false) (util.cpp:1426-1435) on a function cube (cell key, on): the field's
    /// outline of it; null draws none.</summary>
    public Action<int, bool> Highlight;

    /// <summary>
    /// FunctionCubeAction::vfunc_1 (@0x14095ae90, actionkeyobject.cpp:2031-2061):
    /// returns false in furniture state 0x29 or when no usable cube is within <paramref name="range"/>;
    /// records m_n20 = (found.Id != m_str18) and m_str18 = found.Id, then rejects subKind 2/3, kind 7/8/0xd, or empty id.
    /// A cube that passes is highlighted (:2054-2059): a new entity switches the old one's highlight off and its own on. A
    /// refused poll leaves the highlight as it is; only <see cref="Clear"/> (vfunc_3, as another action takes the key)
    /// switches it off. Zero allocations.
    /// </summary>
    public bool Poll(FunctionCubes cubes, Vector3 playerPos, float range, bool inFurnitureState, long accountId = 0)
    {
        if (inFurnitureState || cubes == null) return false;
        var found = cubes.NearestUsable(playerPos, range, accountId);
        if (found == null) return false;
        Changed = !string.Equals(found.Id, CurrentId ?? "", StringComparison.Ordinal);
        CurrentId = found.Id;
        Current = found;
        if (found.SubKind is 2 or 3) return false;
        if (found.Kind is 7 or 8 or 0xd) return false;
        if (string.IsNullOrEmpty(found.Id)) return false;
        if (!Highlighted || HighlightedKey != found.CellKey)
        {
            if (Highlighted) Highlight?.Invoke(HighlightedKey, false);
            HighlightedKey = found.CellKey;
            Highlighted = true;
            Highlight?.Invoke(HighlightedKey, true);
        }
        return true;
    }

    /// <summary>FunctionCubeAction::vfunc_3 (@0x14095b6b0, actionkeyobject.cpp:2110-2119): the highlighted cube's highlight
    /// off, then the polled state cleared.</summary>
    public void Clear()
    {
        if (Highlighted)
        {
            Highlight?.Invoke(HighlightedKey, false);
            Highlighted = false;
        }
        Changed = false;
        CurrentId = "";
        Current = null;
    }

    /// <summary>
    /// FunctionCubeAction::vfunc_6 (@0x14095b490, actionkeyobject.cpp:2092-2098) -> CFunctionCubeObject::vfunc_6
    /// (@0x141226250, functioncubeobject.cpp:587-599): for kind 3 or 9, GetStringCommon(0x63e) + " - " + item name.
    /// </summary>
    public readonly string Caption(FunctionCubes cubes, Func<int, string> commonById, Func<int, string> itemName)
    {
        var c = cubes?.Find(CurrentId);
        if (c == null || c.Kind is not (3 or 9)) return "";
        return (commonById?.Invoke(CaptionPrefixId) ?? "") + " - " + (itemName?.Invoke(c.ItemId) ?? "");
    }

    /// <summary>
    /// FunctionCubeAction::vfunc_2 (@0x14095b280, actionkeyobject.cpp:2064-2089) -> CFunctionCubeObject::vfunc_8
    /// (@0x1412265d0, functioncubeobject.cpp:608-621):
    /// refuses trigger-editor cubes (subKind 1) in own-home free-build mode with notice 99;
    /// rides off first when riding and the cube has a furniture model (HasModel);
    /// then sends FunctionCube mode 5 (count 1) for kind 3 or 9 cubes.
    /// </summary>
    public readonly bool TryUse(FunctionCubes cubes, bool isFreeBuildOwnHome, bool riding, bool hasRideeData,
        int rideeType, bool enableRideOffUi, Action<Ms2.Net.Wire.IOutPacket> send, Action<int> notice)
    {
        var c = cubes?.Find(CurrentId);
        if (c == null) return false;
        if (isFreeBuildOwnHome && c.SubKind == 1)
        {
            notice?.Invoke(FreeBuildTriggerEditorNotice);
            return false;
        }
        if (riding && c.HasModel)
        {
            var outcome = RideOff.Request(true, hasRideeData, rideeType, enableRideOffUi, 0, false, new RideOffRequest(), send);
            if (outcome == RideOff.Outcome.CantRide) { notice?.Invoke(RideOff.CantRideNoticeId); return false; }
            if (outcome != RideOff.Outcome.Sent) return false;
        }
        if (c.Kind is 3 or 9)
        {
            send?.Invoke(new FunctionCubeUseRequest(c.Id));
            return true;
        }
        return false;
    }
}

/// <summary>CEffectService's part the function cubes use for their state sounds (<see cref="FunctionCubes.Sounds"/>).</summary>
public interface ICubeSounds
{
    /// <summary>FUN_1411a49c0: the effect kept at the client space point (kind 0); its id, 0 when it did not spawn.</summary>
    int Play(string effect, Vector3 at);
    /// <summary>FUN_1411a6060: the kept effect stops at once.</summary>
    void Stop(int handle);
}

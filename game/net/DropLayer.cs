using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Options;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;

namespace Ms2Godot.Net;

/// <summary>
/// The dropped items and meso of a live field (the client's CDropItem objects): FieldAddItem makes one drop (its model, its icon, its throw),
/// FieldRemoveItem frees it. A drop is built once; each frame moves the nodes through <see cref="DropMotion"/> without allocating.
/// </summary>
public sealed partial class DropLayer : Node3D, IKeepsFieldEffects
{
    static readonly string[] ModelArchives = { "Resource/Model/Item", "Resource/Model/Effect", "Resource/Model/Map" };
    const string IconArchive = "Resource/Image";
    const string UrnPrefix = "urn:gamebryo-scenegraph:";

    sealed class Drop
    {
        public Node3D Root;
        public DropMotion Motion;
        public FieldAddItem Packet;
        public uint LastRequest;     // CDropItem m_nTick (FUN_141191030)
        public int PickerId;         // CDropItem m_n188
        public int PetTarget;        // CDropItem m_n278 (FUN_141191330): the own pet that asked for it, the fly-to target before the picker
        public uint FadeUntil;       // CDropItem m_nFadeTime
        public bool Held;            // state 6 kept until FadeUntil (vfunc_53, dropitem.cpp:1137-1150): not launched yet
        public bool Hidden;          // vfunc_23(1) until FadeUntil
        public DropStyle Style;      // m_spEffect, the drop style row
        public NpcRow Owner;         // CDropItem m_nNpcType (InitDrop, dropitem.cpp:244-246): the source npc's row, null when it was not an npc here
        public DropEffects Effects;  // m_nEffectIdA / m_nEffectIdB and the two sounds
        public long Meso;            // m_n64Meso: the add packet's amount, then the pickup's value (SetMeso)
        public float Faded;          // seconds into the removal fade (vfunc_40(1, 0, 0, 0.5))
        public List<GeometryInstance3D> Meshes;   // the drop's meshes the fade sets
        public bool Requested;       // m_n294 (FUN_141192840): set by each pickup request, cleared by a mode 1 refusal
        public int Type;             // the item's property type (CItemData::GetType), for the auto loot options and the pet's loot flags (a meso id is type 4: the pet's meso flag)
        public DropShadow Shadow;    // its CObjectShadow (kind 4) while the level shows the simple one
        public (Vector3 Point, Vector3 Normal)? Ground;   // what the throw landed on (engine space); null without any
        public Node3D Visual;        // the model
        public DropConstants Set;    // m_f218..m_f230: the item constants, or the SP and EP orbs' (LoadSpepBallConstants)
    }

    readonly PackSet packs;
    readonly ModelBuilder builder;
    readonly ItemDropTable table;
    readonly DropConstants constants;
    readonly long ownCharacterId;
    readonly Func<int, bool> known, isPet;
    readonly Func<FieldAddItem, string> iconPath;
    readonly Dictionary<int, Drop> drops = new();
    readonly Dictionary<string, ModelData> models = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, Texture2D> icons = new();
    readonly DropRay ray;
    RayQuery query;
    RayQuery.Hit? landing;             // the last hit of the throw's rays: the ground it lands on
    int shadowLevel = FieldShadows.Level;
    DropShadows shadows;               // made with the first shadow
    /// <summary>The drops that have a simple shadow now.</summary>
    internal int ShadowCount => shadows?.Count ?? 0;
    readonly List<Drop> gone = new();
    readonly List<Drop> fading = new();
    readonly PickupPlanner planner = new();
    readonly List<Drop> planned = new();
    readonly List<int> mesoIds = new();
    uint globalUntil;                 // s_kPickTimer: the 10 ms it starts with, 150 ms after each pickup
    readonly List<PickupCandidate> petDrops = new();
    readonly List<Drop> petPlanned = new();
    uint petPickAt;                   // the own pet's m_tm1068 (Check(100))
    bool keyWasDown;

    /// <summary>The local player's position in client coordinates; null without one.</summary>
    public Func<System.Numerics.Vector3?> PlayerPosition = () => null;
    /// <summary>An actor's position by object id (the picker a drop flies to); null when it is gone.</summary>
    public Func<int, System.Numerics.Vector3?> ActorPosition = _ => null;
    public Action<Ms2.Net.Wire.IOutPacket> Send = _ => { };
    /// <summary>A drop reached its picker (CDropItem::SetState(3), the hover's start): the drop's packet, the picker's object id and the
    /// meso value it shows (m_n64Meso).</summary>
    public Action<FieldAddItem, int, long> Reached;
    /// <summary>The "get" action key is held.</summary>
    public Func<bool> GetKeyDown = () => false;
    public Func<int, int> TabOf = _ => 7;
    public Func<int, bool> HasEmptyCell = _ => true;
    public Func<FieldAddItem, bool> CanStack = _ => false;
    /// <summary>The player cannot pick up (dead, or riding a mount that disables it): MyPC::FUN_141530db0's first tests.</summary>
    public Func<bool> PickupBlocked = () => false;
    /// <summary>CBlockManager::FindBlockedAction(action) found a block (0x13 an item pick, 0x1e the meso pick).</summary>
    public Func<int, bool> ActionBlocked = _ => false;
    /// <summary>GetBlockActionMessage(block, 0x20): the account block's chat text, asked only when it is told.</summary>
    public Func<int, string> BlockedText = _ => null;
    /// <summary>FUN_1412751b0(text, 0x14): a system chat line.</summary>
    public Action<string> ChatLine;
    /// <summary>The blocked item pick (0x13) and meso pick (0x1e) actions.</summary>
    public const int ItemPickAction = 0x13, MesoPickAction = 0x1e;
    // the two static Unk_IntervalTimers (dropitem.cpp:963, mypc.cpp:4805): the last time each told its block
    uint? itemBlockToldAt, mesoBlockToldAt;

    /// <summary>The blocked text of the action, told at most once in 5 s (Unk_IntervalTimer::Check(5000)); true when blocked.</summary>
    bool Blocked(int action, ref uint? toldAt, uint now)
    {
        if (!ActionBlocked(action)) return false;
        if (toldAt is not { } t || now - t >= 5000)
        {
            toldAt = now;
            if (BlockedText(action) is { } text) ChatLine?.Invoke(text);
        }
        return true;
    }
    public Func<uint> Clock = () => (uint)Time.GetTicksMsec();
    /// <summary>The field's effect service (CEffectService) the rest effects run in; none when null.</summary>
    public Func<IRegionSkillEffects> Effects = () => null;
    /// <summary>WorldService::FUN_141bd19d0: the object kind of an object id (1 the own PC, 3 another PC, 5 an npc, 6 a boss, 0 none).</summary>
    public Func<int, int> ObjectKind = _ => 0;
    /// <summary>CEffectService::FUN_1411a5110: a sound "group/name" of an object kind at a client position.</summary>
    public Action<string, int, System.Numerics.Vector3> Sound;
    /// <summary>The local player's object id (OnPickedUp's cast of the picker to MyPC).</summary>
    public Func<int> SelfObjectId = () => 0;
    /// <summary>OnPickedUp with the local player as picker, after the get sound: the reward toast and the guide trigger.</summary>
    public Action<FieldAddItem> PickedByMe;
    /// <summary>FUN_141275260(id, 1, 1): a common system notice.</summary>
    public Action<int> Notice;
    /// <summary>PlaySystemSound: a system ui sound by its name.</summary>
    public Action<string> SystemSound;
    /// <summary>The character's auto loot options (CGameOption m_autoLoot, FUN_141533e20); none turns auto loot off.</summary>
    public Func<GameOption.AutoLoot> AutoLoot = () => null;
    /// <summary>An item's property type (CItemData::GetType).</summary>
    public Func<int, int> ItemType = _ => 0;
    /// <summary>The local player's level (vfunc_78), null without a local player.</summary>
    public Func<int?> Level = () => null;
    /// <summary>The own field is a Mushking Royale field of a global session: auto loot takes no item there.</summary>
    public Func<bool> SurvivalField = () => false;
    /// <summary>
    /// The local player's summoned pet (GetOwner() is MyPC) as its item pick reads it: object id, client-space position, whether its
    /// emotion is battle (vfunc_65) and whether it has its pet row (m_spRow); null without one.
    /// </summary>
    public Func<(int Id, System.Numerics.Vector3 Position, bool Battle, bool HasRow)?> OwnPet = () => null;
    /// <summary>CPetManager m_info.flags, the own pet's loot flags; null before the server sent them (all off: special ids only).</summary>
    public Func<PetLoot?> OwnPetLoot = () => null;
    /// <summary>The own pet asked for a drop (CPet::FUN_140b10400), before the request itself.</summary>
    public Action<FieldAddItem, int> PetRequested;
    /// <summary>Auto loot asked for a drop (mypc.cpp:4732-4733), before the request itself.</summary>
    public Action<FieldAddItem> AutoRequested;
    public int Count => drops.Count;
    /// <summary>FieldAddItems the client would not make a drop of (not the owner, no item data, no style, no model).</summary>
    public int Skipped, NoModel;

    public DropLayer(Field field, ModelBuilder builder, long ownCharacterId, Func<int, bool> known, Func<int, bool> isPet, Func<FieldAddItem, string> iconPath)
    {
        Name = "DropLayer";
        packs = field.Packs;
        this.builder = builder; this.ownCharacterId = ownCharacterId; this.known = known; this.isPet = isPet; this.iconPath = iconPath;
        table = new ItemDropTable(packs);
        constants = DropConstants.From(Ms2.Ui.FeatureElements.Constants(packs));
        ray = Cast;
        if (FieldShadows.SimpleShadow(GraphicOptionTable.DropItem)) BlobShadow.Load(packs);
        field.AddChild(this);
    }

    static Vector3 G(System.Numerics.Vector3 p) => new(p.X, p.Z, -p.Y);

    /// <summary>One ray of a throw (CPhysXHelper::CastRay): the groups are 0x389 (dropitem.cpp:540-564, FUN_14147a500 m_groups), so npc
    /// controllers (4, 5) and PCs (2) stop nothing. Called only while a drop is thrown.</summary>
    System.Numerics.Vector3? Cast(System.Numerics.Vector3 from, System.Numerics.Vector3 dir, float length)
    {
        query ??= RayQuery.CastRay(Movement.MoveConfig.DownRayGroups);
        var space = GetWorld3D().DirectSpaceState;
        var o = G(from);
        var hit = dir == -System.Numerics.Vector3.UnitZ
            ? query.NearestDown(space, o, length, default, Movement.MoveConfig.DownRayGroups)
            : query.Nearest(space, o, o + G(dir) * (length > 0f ? length : Movement.MoveConfig.UnlimitedRay), default, Movement.MoveConfig.DownRayGroups);
        if (hit is not { } h) return null;
        landing = hit;
        return new System.Numerics.Vector3(h.Position.X, -h.Position.Z, h.Position.Y);
    }

    /// <summary>The field's id: two fields throw from the money tree constants.</summary>
    public Func<int> FieldId = () => 0;
    /// <summary>WorldService::FUN_141bc6090(pos, 0): the row of the interact object nearest to a client position, in reach; null without one.</summary>
    public Func<System.Numerics.Vector3, InteractObjectRow> InteractAt = _ => null;
    /// <summary>The facing (vfunc_21's forward) of a player by its object id; null when the id is no player's.</summary>
    public Func<int, System.Numerics.Vector3?> PcForward = _ => null;
    /// <summary>The position of a player by its character id (the drop's first owner); null when it is not in the field.</summary>
    public Func<long, System.Numerics.Vector3?> CharacterPosition = _ => null;
    /// <summary>The centre of an npc's body box by its object id; null for an npc without a box, or none.</summary>
    public Func<int, System.Numerics.Vector3?> NpcBoxCentre = _ => null;

    /// <summary>FindNpcById(owner)->GetNpcData: the row of the npc with the object id, null when the field has no such npc.</summary>
    public Func<int, NpcRow> OwnerNpc = _ => null;

    /// <summary>CSceneStateGame::OnFieldAddItem: InitDrop's tests, then the object at the packet position raised by 70.</summary>
    public void Add(FieldAddItem d)
    {
        globalUntil = Clock() + DropPickup.AfterCreateMs;   // the CDropItem ctor: s_kPickTimer.Start(10), whether or not the drop is made
        Remove(d.ObjectId);
        if (!d.IsPickupAllowed(ownCharacterId) || !known(d.ItemId)) { Skipped++; return; }
        bool pet = !d.IsMeso && isPet(d.ItemId);
        var look = table.Look(d.ItemId, d.Amount, d.Rarity, pet);
        if (look == null) { Skipped++; return; }
        var md = Model(look.Asset);
        if (md == null) { NoModel++; return; }
        var visual = builder.Build(md, "DropItemNIF");
        float scale = look.Style.Scale;
        visual.Scale = new Vector3(scale, scale, scale);
        if (pet) PlayControllers(visual, md);
        if (!d.IsMeso) ApplyIcon(visual, iconPath(d));
        var root = new Node3D { Name = $"Drop{d.ObjectId}" };
        root.AddChild(visual);
        AddChild(root);
        var k = d.IsMeso ? constants : constants.ForItem(d.ItemId);   // InitDrop: LoadSpepBallConstants for an SP or EP orb (dropitem.cpp:269-270)
        var motion = new DropMotion(k, look.Style, d.ObjectId, pet);
        uint fade = DropPickup.FadeUntil(Clock(), d.DropKind, pet, d.PetTrap, constants.PetTrapVisibleDelayMs);
        var drop = new Drop { Root = root, Motion = motion, Packet = d, FadeUntil = fade, Held = fade != 0 && !pet, Hidden = fade != 0,
            Style = look.Style, Effects = new DropEffects(Effects(), PlaySound), Meso = d.Amount,
            Type = ItemType(d.ItemId), Visual = visual, Set = k, Owner = OwnerNpc(d.SourceObjectId) };
        root.Visible = !drop.Hidden;
        FieldShadows.DropCasters(visual);
        if (drop.Held) root.Position = G(DropMotion.Created70(d.Position));
        else
        {
            LaunchDrop(drop);
            if (fade != 0) drop.Effects.Trapped(constants.PetTrapEffect, motion.Origin);   // a pet item: the only one hidden and thrown at once
        }
        drops[d.ObjectId] = drop;
    }

    /// <summary>SetState(1): the throw from the packet position raised by 70; the drop sound when it found the ground.</summary>
    void LaunchDrop(Drop drop)
    {
        var from = DropMotion.Created70(drop.Packet.Position);
        landing = null;
        drop.Motion.Launch(from, Source(drop, from), drop.Packet.FixedThrow, drop.Packet.IsMeso, ray);
        var target = G(drop.Motion.Target);
        // a landing far above the throw is moved back over it (dropitem.cpp:621-625): the ground is there then
        if (landing is { } l && new Vector2(target.X - l.Position.X, target.Z - l.Position.Z).LengthSquared() > 1f)
            landing = query.NearestDown(GetWorld3D().DirectSpaceState, target, 0f, default, Movement.MoveConfig.DownRayGroups);
        drop.Ground = landing is { } g ? (g.Position, g.Normal) : null;
        ShowShadow(drop);
        drop.Root.Position = G(drop.Motion.Position);
        drop.Shadow?.Follow(drop.Root.Position, !drop.Hidden);
        if (drop.Motion.State == DropMotion.FlyOut) drop.Effects.Thrown(drop.Style, ObjectKind(drop.Packet.SourceObjectId), from);
    }

    /// <summary>What the drop's source, its kind and its field say about its throw (<see cref="DropLaunch"/>).</summary>
    DropLaunch Source(Drop drop, System.Numerics.Vector3 from)
    {
        var p = drop.Packet;
        var launch = DropLaunch.Of(drop.Owner, drop.Owner == null && p.DropKind == DropLaunch.InteractDropKind ? InteractAt(from) : null,
            DropLaunch.IsMoneyTreeField(FieldId()) ? constants : null);
        if (p.IsMeso) launch.SourceForward = PcForward(p.SourceObjectId);
        if (p.ItemId == DropLaunch.OwnerMesoId && drop.Owner != null && NpcBoxCentre(p.SourceObjectId) is { } centre && CharacterPosition(p.OwnerUid) is { } owner)
        {
            launch.BoxCentre = centre;
            launch.OwnerPosition = owner;
        }
        return launch;
    }

    /// <summary>The drop's simple shadow made or freed, as the field's shadow level has it.</summary>
    void ShowShadow(Drop d)
    {
        bool want = d.Ground != null && FieldShadows.SimpleShadow(GraphicOptionTable.DropItem) && d.Style.ShadowScale > 0f && BlobShadow.Ready;
        if (want == (d.Shadow != null)) return;
        if (want) d.Shadow = (shadows ??= new DropShadows(this)).Add(d.Ground.Value.Point, d.Ground.Value.Normal, d.Style.ShadowScale, d.Style.ShadowBias);
        else { d.Shadow.Free(); d.Shadow = null; }
    }

    /// <summary>The shadow option changed while the field runs: the simple shadows and the casters of every drop.</summary>
    void ApplyShadowLevel()
    {
        shadowLevel = FieldShadows.Level;
        if (FieldShadows.SimpleShadow(GraphicOptionTable.DropItem)) BlobShadow.Load(packs);
        foreach (var d in drops.Values) { ShowShadow(d); FieldShadows.DropCasters(d.Visual); }
    }

    void PlaySound(string group, string name, int kind, System.Numerics.Vector3 at) => Sound?.Invoke(group + "/" + name, kind, at);

    /// <summary>
    /// OnFieldRemoveItem (scenestategame.cpp:2402): a drop being picked up is kept; any other fades from alpha 1 to 0 over half a
    /// second (vfunc_40(1, 0, 0, 0.5)) out of the field's maps (FUN_141bbbcf0(id, 1)), then is freed with its effects.
    /// </summary>
    public void OnRemovePacket(int objectId)
    {
        if (!drops.TryGetValue(objectId, out var d) || DropPickup.KeepsOnRemove(d.PickerId, d.Motion.State)) return;
        drops.Remove(objectId);
        d.Meshes = new List<GeometryInstance3D>();
        CollectMeshes(d.Root, d.Meshes);
        d.Faded = 0;
        fading.Add(d);
    }

    static void CollectMeshes(Node n, List<GeometryInstance3D> into)
    {
        if (n is GeometryInstance3D g) into.Add(g);
        for (int i = 0, count = n.GetChildCount(); i < count; i++) CollectMeshes(n.GetChild(i), into);
    }

    /// <summary>What OnFieldPickupItem reads the packet by: whether the field has the drop, and its kind.</summary>
    public (bool Known, bool IsMeso, bool IsEp) Describe(int objectId) =>
        drops.TryGetValue(objectId, out var d) ? (true, d.Packet.IsMeso, d.Packet.ItemId == FieldPickupItem.EpItemId) : (false, false, false);

    /// <summary>A drop the field shows: where it is (engine space), its CDropItem state and whether its grade effect (the rarity glow)
    /// and beEffect run; null when the field has no drop of the id.</summary>
    /// <summary>The constants the drop of <paramref name="objectId"/> uses (<see cref="DropConstants.ForItem"/>), and whether they are
    /// the SP and EP orbs' set; null without the drop.</summary>
    public (DropConstants Set, bool SpepBall)? SetOf(int objectId) =>
        drops.TryGetValue(objectId, out var d) ? (d.Set, ReferenceEquals(d.Set, constants.SpepBall)) : null;

#if MS2_TESTHOOKS
    /// <summary>The object ids of the field's drops (a live run's walk to each drop).</summary>
    public int[] DropIds() => [.. drops.Keys];

    /// <summary>A drop's item, its request flag, and the distance and range auto loot reads (null without the drop or the player).</summary>
    public (int Item, bool Requested, float Distance, float Range)? Probe(int objectId) =>
        drops.TryGetValue(objectId, out var d) && PlayerPosition() is { } me
            ? (d.Packet.ItemId, d.Requested, (me - d.Motion.Position).Length(), d.Set.MaxLength) : null;
#endif

    /// <summary>The pickup key would take something now: a drop at rest that the player may take lies within its reach
    /// (the touch controls show their button then). 0 B.</summary>
    public bool KeyPickInReach()
    {
        if (drops.Count == 0 || PlayerPosition() is not { } me || PickupBlocked()) return false;
        foreach (var d in drops.Values)
        {
            if (d.Motion.State != DropMotion.Rest || !d.Packet.IsPickupAllowed(ownCharacterId)) continue;
            float reach = DropPickup.Range(d.Set, d.Packet.IsMeso);
            if ((me - d.Motion.Position).LengthSquared() <= reach * reach) return true;
        }
        return false;
    }

    public (Vector3 At, int State, bool Glow, bool BeEffect)? Shown(int objectId) =>
        drops.TryGetValue(objectId, out var d) && IsInstanceValid(d.Root)
            ? (d.Root.GlobalPosition, d.Motion.State, d.Effects.EffectA != 0, d.Effects.EffectB != 0) : null;

    /// <summary>
    /// OnFieldPickupItem (scenestategame.cpp:2420) as far as it moves the drop: a pickup sends a resting drop to its picker
    /// (CDropItem::OnPickedUp, which also starts the shared pick timer); a refusal with mode 1 clears the request flag (m_n294), so
    /// auto loot asks again; nothing the drop shows changes.
    /// </summary>
    public void OnPickupPacket(FieldPickupItem p)
    {
        if (!p.DropKnown || !drops.TryGetValue(p.ObjectId, out var d)) return;
        if (!p.Picked)
        {
            if (p.Mode == 1) d.Requested = false;   // scenestategame.cpp:2450-2454: FUN_141192840(0), so auto loot asks again
            return;
        }
        d.Meso = p.MesoShown(d.Meso, d.Packet.IsMeso);
        var at = ActorPosition(p.PickerId);
        if (p.PickerId == SelfObjectId() && at is { } mine)
        {
            d.Effects.PickedUp(d.Style, mine);
            PickedByMe?.Invoke(d.Packet);
        }
        if (d.Motion.State == DropMotion.Created) { d.Hidden = false; d.Root.Visible = true; }   // vfunc_23(0): shown, still held
        if (d.Motion.State != DropMotion.Rest) return;
        d.PickerId = p.PickerId;
        globalUntil = Clock() + DropPickup.AfterPickupMs;
        // SetState(2) flies to FindObjectById(m_n278), else to the picker m_n188 (dropitem.cpp:650-652)
        var goal = (d.PetTarget != 0 ? ActorPosition(d.PetTarget) : null) ?? at;
        d.Motion.PickedUp(goal ?? d.Motion.Position, (uint)Random.Shared.NextInt64(0, uint.MaxValue));
        d.Effects.Stop();   // SetState(2)
    }

    /// <summary>The internal removal (WorldService::FUN_141bbb7f0, also a drop of a reused id): the object and its effects go at once.</summary>
    public void Remove(int objectId)
    {
        if (!drops.Remove(objectId, out var drop)) return;
        Free(drop);
    }

    /// <summary>The grade effect and the beEffect of every drop that lies (<see cref="IKeepsFieldEffects"/>).</summary>
    public void EndFieldEffects()
    {
        foreach (var drop in drops.Values) drop.Effects.Stop();
    }

    static void Free(Drop drop)
    {
        drop.Effects.Stop();   // the dtor
        drop.Shadow?.Free();
        drop.Root.QueueFree();
    }

    ModelData Model(string asset)
    {
        if (string.IsNullOrEmpty(asset)) return null;
        if (models.TryGetValue(asset, out var md)) return md;
        md = null;
        string file = asset + ".nif";
        foreach (var archive in ModelArchives)
        {
            string entry = packs.Exists(archive, file.ToLowerInvariant()) ? file.ToLowerInvariant() : packs.FindByFileName(archive, file);
            if (entry == null) continue;
            try { md = builder.LoadModel(archive, entry); break; }
            catch (Exception e) { GD.PushWarning($"drop model {asset}: {e.Message}"); }
        }
        return models[asset] = md;
    }

    static readonly StringName ControllersClip = "controllers";
    static readonly NodePath PlayerPath = "Model/AnimationPlayer";

    /// <summary>
    /// A pet's drop runs its model's own animations, looping: InitDrop sets only that entity dynamic, starts every controller of
    /// its graph and sets each one to LOOP (dropitem.cpp:301-327). Every other drop stays static (the DropItemNIF model's IsStatic),
    /// so its nodes hold their first pose. The materials' loops are the meshes' own; this plays the nodes' (all of them active and
    /// looping in the data, PetDropControllerTests, so the file's own clip is the started one).
    /// </summary>
    internal static void PlayControllers(Node3D visual, ModelData md)
    {
        if (ModelBuilder.ControllersOf(md) is not { } kf) return;
        var player = visual.GetNode<AnimationPlayer>(PlayerPath);
        player.GetAnimationLibrary("").AddAnimation(ControllersClip, ClipCache.Build(kf, md));
        player.Play(ControllersClip);
    }

    /// <summary>CDropItem::SetIconTexture (dropitem.cpp:386): the item's icon on the model's "Item_Icon:0" mesh. The client swaps only the
    /// base map of the mesh's own NiTexturingProperty, so the mesh keeps its material, blend, lighting and billboard turn
    /// (<see cref="ApplyIconTexture"/>).</summary>
    void ApplyIcon(Node3D visual, string path)
    {
        var mesh = Find(visual);
        if (mesh == null || string.IsNullOrEmpty(path)) return;
        var tex = Icon(path);
        if (tex == null) return;
        ApplyIconTexture(mesh, tex);
    }

    /// <summary>
    /// SetIconTexture's base map swap (dropitem.cpp:386-416, NiTexturingProperty::Map::SetTexture on the mesh's base map): a copy of the
    /// mesh's own character material with the icon as its base texture, so the mesh keeps the material values, blend (Mix in the
    /// grade models), alpha test, fog and billboard face mode it was built with. The shadow-only twin of a blended mesh
    /// (ModelBuilder.Attached) is cut by the same base map in the client's shadow write, so it gets the icon too.
    /// </summary>
    internal static void ApplyIconTexture(MeshInstance3D mesh, Texture2D tex)
    {
        if ((mesh.MaterialOverride ?? mesh.Mesh?.SurfaceGetMaterial(0)) is not ShaderMaterial own) return;
        mesh.MaterialOverride = WithBaseMap(own, tex);
        if (mesh.GetNodeOrNull(mesh.Name + "_shadow") is MeshInstance3D twin && twin.MaterialOverride is ShaderMaterial caster)
            twin.MaterialOverride = WithBaseMap(caster, tex);
    }

    static ShaderMaterial WithBaseMap(ShaderMaterial own, Texture2D tex)
    {
        var copy = MaterialCopy.Of(own);
        copy.SetShaderParameter(ShaderParam.HasTex, true);
        copy.SetShaderParameter(ShaderParam.BaseTex, tex);
        return copy;
    }

    static MeshInstance3D Find(Node n)
    {
        if (n is MeshInstance3D m && m.Name.ToString().StartsWith("Item_Icon", StringComparison.OrdinalIgnoreCase)) return m;
        for (int i = 0, count = n.GetChildCount(); i < count; i++) if (Find(n.GetChild(i)) is { } f) return f;
        return null;
    }

    Texture2D Icon(string path)
    {
        // a design's icon is the downloaded file (CNifLoadingService::GetTexture opens any path), cached by its service
        if (Ms2.Ui.UgcProductIcons.FileOfPath(path, out int kind) is { } file) return ProfileImageService.ProductIconTexture(kind, file);
        string entry = path.ToLowerInvariant();
        int at = entry.IndexOf("resource/image/", StringComparison.Ordinal);
        if (at >= 0) entry = entry[(at + "resource/image/".Length)..];
        if (icons.TryGetValue(entry, out var t)) return t;
        t = null;
        try
        {
            if (packs.Exists(IconArchive, entry))
            {
                var img = new Image();
                if (img.LoadPngFromBuffer(packs.Read(IconArchive, entry)) == Error.Ok) t = ImageTexture.CreateFromImage(img);
            }
        }
        catch (Exception e) { GD.PushWarning($"drop icon {entry}: {e.Message}"); }
        return icons[entry] = t;
    }

    public override void _Process(double delta)
    {
        float dt = (float)delta;
        if (shadowLevel != FieldShadows.Level) ApplyShadowLevel();
        foreach (var d in drops.Values)
        {
            if (d.Hidden || d.Held)
            {
                // a pet trap's drop: hidden, and a non-pet one not even thrown, until its delay ends (vfunc_53); a pickup shows a
                // held one early, which still waits to be thrown
                if (DropPickup.StillHidden(Clock(), d.FadeUntil)) { if (d.Held) continue; }
                else { d.Hidden = false; d.Root.Visible = true; if (d.Held) { d.Held = false; LaunchDrop(d); } }
            }
            // vfunc_53 (dropitem.cpp:1158-1160): the target is FindObjectById(m_n278), else the picker m_n188
            System.Numerics.Vector3? picker = d.Motion.State is DropMotion.FlyToPicker or DropMotion.Hover or DropMotion.Sink
                ? (d.PetTarget != 0 ? ActorPosition(d.PetTarget) : null) ?? (d.PickerId != 0 ? ActorPosition(d.PickerId) : null) : null;
            int was = d.Motion.State;
            d.Motion.Advance(dt, picker);
            if (was != DropMotion.Hover && d.Motion.State == DropMotion.Hover && d.PickerId != 0) Reached?.Invoke(d.Packet, d.PickerId, d.Meso);
            // SetState(0) at the end of the throw (the no-ground throw and the regrow set the state without it)
            if (was == DropMotion.FlyOut && d.Motion.State == DropMotion.Rest)
                d.Effects.Rested(table.GradeEffect(d.Packet.Rarity), d.Style, d.Motion.Position);
            if (d.Motion.Done) { gone.Add(d); continue; }
            var at = G(d.Motion.Position);
            d.Root.Position = at;
            d.Shadow?.Follow(at, !d.Hidden);
            var s = d.Motion.Spin;
            d.Root.Rotation = new Vector3(Mathf.DegToRad(s.X), Mathf.DegToRad(s.Z), Mathf.DegToRad(-s.Y));
        }
        bool down = GetKeyDown();
        if (drops.Count > 0) PickupFrame(down, down && !keyWasDown);
        PetPickupFrame();
        keyWasDown = down;
        if (fading.Count > 0) Fade(dt);
        if (gone.Count == 0) return;
        foreach (var d in gone) Remove(d.Packet.ObjectId);
        gone.Clear();
    }

    /// <summary>The removed drops' alpha (<see cref="DropPickup.RemoveAlpha"/>) as the meshes' transparency; freed at 0.</summary>
    void Fade(float dt)
    {
        for (int i = fading.Count - 1; i >= 0; i--)
        {
            var d = fading[i];
            d.Faded += dt;
            float alpha = DropPickup.RemoveAlpha(d.Faded);
            if (alpha <= 0 || !IsInstanceValid(d.Root)) { Free(d); fading.RemoveAt(i); continue; }
            SetFade(d.Root, d.Meshes, alpha);
        }
    }

    /// <summary>
    /// The drop's alpha on every mesh: SetNodeAlpha's factor on the character materials (<see cref="NodeFade"/>: the blended icon and
    /// effect planes dim with it, an opaque box mesh draws blended while it fades), and the transparency of the other meshes.
    /// </summary>
    internal static void SetFade(Node root, List<GeometryInstance3D> meshes, float alpha)
    {
        NodeFade.Set(root, alpha, true);
        foreach (var m in meshes) if (IsInstanceValid(m)) m.Transparency = 1 - alpha;
    }

    /// <summary>
    /// MyPC::UpdateAutoLoot (mypc.cpp:4555), each frame unless dead, and its FUN_141530db0 (:4712-4760): the auto loot options
    /// request every item in range they take that is not flagged (m_n294) and not dropped by the player, the meso option sends the
    /// mesos in range, and with the "get" key held the mesos again and the nearest drop when the bag takes it (or the key was just pressed).
    /// </summary>
    void PickupFrame(bool key, bool pressed)
    {
        if (PlayerPosition() is not { } me || PickupBlocked()) return;
        var auto = AutoLoot();
        if (auto == null && !key) return;
        uint now = Clock();
        int self = SelfObjectId();
        int? level = Level();
        bool survival = SurvivalField();
        planner.Clear(); planned.Clear();
        foreach (var d in drops.Values)
        {
            var p = d.Packet;
            planner.Candidates.Add(new PickupCandidate
            {
                ObjectId = p.ObjectId, State = d.Motion.State, LastRequest = d.LastRequest, FadeUntil = d.FadeUntil,
                Distance = (me - d.Motion.Position).Length(), Meso = p.IsMeso, Owner = p.IsPickupAllowed(ownCharacterId),
                Requested = d.Requested, FromSelf = self != 0 && p.SourceObjectId == self,
                AutoTakes = auto != null && !p.IsMeso && auto.Takes(p.ItemId, d.Type, p.Rarity, p.DropKind == 0x3ed, level, survival), Range = d.Set.MaxLength,
            });
            planned.Add(d);
        }
        planner.Frame(now, globalUntil, constants.MaxLength, constants.MoneyMaxLength, RequestMesoPickup.MaxCount, auto?.Meso == true, key);
        foreach (int i in planner.Auto) { AutoRequested?.Invoke(planned[i].Packet); Request(planned[i], now); }
        if (planner.MesoSends > 0 && !Blocked(MesoPickAction, ref mesoBlockToldAt, now))    // MyPC::FUN_1415310e0 (mypc.cpp:4802)
        {
            mesoIds.Clear();
            foreach (int i in planner.Mesos) { planned[i].LastRequest = now; mesoIds.Add(planned[i].Packet.ObjectId); }
            var ids = mesoIds.ToArray();
            for (int n = 0; n < planner.MesoSends; n++) Send(new RequestMesoPickup(ids));
        }
        if (!key) return;
        if (planner.Nearest >= 0)
        {
            var nearest = planned[planner.Nearest];
            if (DropPickup.BagAllows(HasEmptyCell(0), CanStack(nearest.Packet), pressed)) Request(nearest, now);
        }
        else if (planner.Hop >= 0)
        {
            Notice?.Invoke(DropPickup.TooFarNotice);   // FUN_141275260(0x45, 1, 1)
            planned[planner.Hop].Motion.PickFailed();  // FUN_1411911a0
        }
    }

    /// <summary>The item id of the nearest drop the get key would take now (WorldService::FindNearestDropItem(1, 0)), 0 for none.</summary>
    public int NearestItem()
    {
        if (drops.Count == 0 || PlayerPosition() is not { } me) return 0;
        uint now = Clock();
        int item = 0;
        float nearest = float.MaxValue;
        foreach (var d in drops.Values)
        {
            var p = d.Packet;
            float distance = (me - d.Motion.Position).Length();
            if (distance >= nearest || !DropPickup.Eligible(d.Motion.State, now, globalUntil, d.LastRequest, d.FadeUntil, distance,
                    p.IsMeso ? constants.MoneyMaxLength : d.Set.MaxLength, p.IsPickupAllowed(ownCharacterId))) continue;
            nearest = distance;
            item = p.ItemId;
        }
        return item;
    }

    /// <summary>
    /// CPet::FUN_140b10400 (unit_140b0f4c0_petactor.cpp:454) from the own pet's frame (CPet::vfunc_53, :302): with its row, every
    /// 100 ms (m_tm1068), while its emotion is battle, the pet asks for a drop (<see cref="PetAsk"/>).
    /// </summary>
    void PetPickupFrame()
    {
        // m_tm1068.Check(100) runs every frame of the pet, drops or not; the owner and row checks before it only decide whether
        // the pet reaches it at all, so the timer runs here and the delegates are asked only when it fires with drops around.
        uint now = Clock();
        if (now - petPickAt < PetPick.IntervalMs) return;
        petPickAt = now;
        if (drops.Count == 0 || OwnPet() is not { } pet || !pet.HasRow || SelfObjectId() == 0) return;
        if (!PetPick.Allowed(true, pet.HasRow, pet.Battle)) return;   // vfunc_65
        PetAsk(pet, now);
    }

    /// <summary>
    /// StateSummonItemPick::vfunc_3 @0x1417f9a60 (statesummon.cpp:893-912), on each frame the local player's pet <paramref name="petObjectId"/>
    /// is in state 0x32: the same ask as <see cref="PetPickupFrame"/>, without its 100 ms timer, its row test and its battle test (the
    /// state tests only that the pet's owner is the local player, State::GetPetOwner @0x1417b83d0). The drop it asks for is stamped
    /// requested, so the next frame chooses another.
    /// </summary>
    public void PetStatePickup(int petObjectId)
    {
        if (drops.Count == 0 || OwnPet() is not { } pet || pet.Id != petObjectId || SelfObjectId() == 0) return;
        PetAsk(pet, Clock());
    }

    /// <summary>
    /// The drop WorldService::FUN_141bd1a50 chooses (<see cref="PetPick.Nearest"/>, by the loot flags <see cref="PetLoot.Takes"/>) gets
    /// the pet as its fly-to target (FUN_141191330) and is requested with the pet as picker (FUN_141190900).
    /// </summary>
    void PetAsk((int Id, System.Numerics.Vector3 Position, bool Battle, bool HasRow) pet, uint now)
    {
        var loot = OwnPetLoot() ?? default;
        int self = SelfObjectId();
        petDrops.Clear(); petPlanned.Clear();
        foreach (var d in drops.Values)
        {
            var p = d.Packet;
            petDrops.Add(new PickupCandidate
            {
                ObjectId = p.ObjectId, State = d.Motion.State, LastRequest = d.LastRequest, FadeUntil = d.FadeUntil,
                Distance = (pet.Position - d.Motion.Position).Length(), Owner = p.IsPickupAllowed(ownCharacterId),
                Requested = d.Requested, FromSelf = p.SourceObjectId == self, OtherDrop = p.DropKind == 0x3ed,
                Drift = (d.Motion.Position - d.Motion.Origin).Length(), Range = d.Set.MaxLength,
                PetTakes = loot.Takes(p.ItemId, d.Type, p.Rarity),
            });
            petPlanned.Add(d);
        }
        int i = PetPick.Nearest(petDrops, now, globalUntil, constants.MaxLength, loot.OtherDrops);
        if (i < 0) return;
        var drop = petPlanned[i];
        drop.PetTarget = pet.Id;   // FUN_141191330
        PetRequested?.Invoke(drop.Packet, pet.Id);
        Request(drop, now, pet.Id);
    }

    /// <summary>
    /// CDropItem::FUN_141190900 (dropitem.cpp:950): the request with the picker (0 for the player, the pet's object id for its pick);
    /// when the bag cannot take it, notice 0x43, the warning sound and the drop hopping back first. An item that is not a
    /// currency or a special id is not asked for while the account is blocked from picking items (action 0x13, :960): its
    /// text goes to the chat at most once in 5 s and the drop hops back (FUN_1411911a0).
    /// </summary>
    void Request(Drop d, uint now, int picker = 0)
    {
        if (DropPickup.KeepsOnRemove(d.PickerId, d.Motion.State)) return;   // FUN_1411900d0: being picked up
        int item = d.Packet.ItemId;
        if (!DropPickup.IsCurrencyId(item) && !DropPickup.IsSpecialId(item) && Blocked(ItemPickAction, ref itemBlockToldAt, now))
        {
            d.Motion.PickFailed();
            return;
        }
        d.LastRequest = now;
        d.Requested = true;   // SendRequestItemPickup: FUN_141192840(1)
        int id = d.Packet.ItemId;
        if (DropPickup.BagFull(id, HasEmptyCell(TabOf(id)), CanStack(d.Packet)))
        {
            Notice?.Invoke(DropPickup.BagFullNotice);
            SystemSound?.Invoke(DropPickup.BagFullSound);
            d.Motion.PickFailed();
        }
        Send(new RequestItemPickup(d.Packet.ObjectId, picker));
    }
}

using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Net.Replay;
using Ms2.Audio;
using Ms2Godot.Movement;

namespace Ms2Godot.Net;

/// <summary>
/// The other players and the npcs of a live field: FieldTracker events (from the game connection) become remote PCs and NpcLayer
/// instances. The own character is skipped (the walkable Player is already in the field). Each remote PC replays its UserSync
/// records through its own state machine and controller (<see cref="RemotePc"/>, Ms2.Net.Replay.RemotePcStates), as the
/// client's PC::vfunc_114 does (scenestategame.cpp:2509-2517), so its states, animations, steps, landings and ground material
/// are its own; the casts are RemoteLayer.Casts.cs.
/// </summary>
public sealed partial class RemoteLayer : Node3D, IKeepsFieldEffects
{
    sealed class Remote
    {
        public RemotePc Pc; public Node3D Root, Visual;
        /// <summary>The slots its transparency gem hides (<see cref="GemEquip.TransparentSlots"/>); null without any.</summary>
        public HashSet<Ms2.Net.Packets.EquipSlot> GemHidden;
        /// <summary>CostumeManager (costumemanager.cpp:46): active layer-4 costume set items from buff CostumeSetId.</summary>
        public readonly Ms2.Ui.Skills.CostumeManager Costume = new();
        /// <summary>The Mushking Royale skins it wears and its tail's length (a global session's).</summary>
        public readonly Ms2.Ui.Skills.SurvivalSkins Skins = new();
        /// <summary>Which of its SkillUse packets insert a no-sequence cast-start effect (one per cast on a server that sends each twice).</summary>
        public Ms2.Ui.Skills.CastStartEchoGate CastStartEcho;
        /// <summary>The body on the baked pose route (<see cref="RemoteBakes"/>) and the face texture it takes off and puts
        /// back around a move between the routes.</summary>
        public RemoteBakes.Slot Baked;
        public Look.FaceTexture FaceTex;
        /// <summary>The buff list's body (its tails).</summary>
        public PcBuffBody Body;
        public string Name, Motto;
        /// <summary>The minimap's view of it, made once.</summary>
        public ShownPc Shown;
        public int ObjectId; public long CharacterId; public string Picture = "";
        /// <summary>The summoned pet's field object id (PCBase m_unk_b70): FieldAddUser's (scenestategame.cpp:11285), then
        /// OnPetSummoned's (FUN_141676a50, petmanager.cpp:797, <see cref="SetPcPet"/>); 0 for none.</summary>
        public int PetObjectId;
        /// <summary>The PC's pet item (PCBase m_spItem11b8): FieldAddUser's, then OnPetSummoned's / OnPetUnsummoned's; the pet term of its worn abilities.</summary>
        public Ms2.Net.Packets.EquipItem PetItem;
        /// <summary>The PC's CPvPInfo: FieldAddUser's (scenestategame.cpp:11282), then Pvp 'd' (<see cref="SetPvpInfo"/>).</summary>
        public Ms2.Ui.Skills.PvpInfo Pvp;
        /// <summary>The guild name over the head (PC::GetGuildName): FieldAddUser's, then the guild packets' (<see cref="SetGuildName"/>).</summary>
        public string GuildName = "";
        public long HpCur, HpMax; public bool InBattle; public int Emotion;         // PCBase's stat pair and battle stance (m_unk_160)
        public long HpPrev;                       // the HP current before its last change (FUN_141670a60(4), m_unk_508): 0 at spawn
        public EquipApplier.WeaponRig Weapons;
        /// <summary>The PC's CEquipment set name (PC::vfunc_60 returns it while the weapons are not held), made once.</summary>
        public readonly Ms2.Ui.Items.SetNameWatch SetNames = new();
        public PcHpBar Bar;
        public PcHpBar RideeBar;   // a battle mount's own bar on a Mushking Royale field
        public byte Gender;
        /// <summary>FieldAddUser's skin colour (the user block's), which the model was built with.</summary>
        public Ms2.Net.Packets.SkinColor Skin;
        /// <summary>PC's invincible time (m_n1054/m_n1058/m_n105c, the effect m_n1060), from OnRevival.</summary>
        public readonly RemoteInvincible Invincible = new();
        /// <summary>The actor's cast record and skill state (RemoteLayer.Casts.cs), and the seconds its motion still plays.</summary>
        public ActorCast Cast;
        public Func<Vector3> Anchor;
        /// <summary>The banner's node (UIBanner::Entity::vfunc_2 sets m_28 to "Eff_Foot_World"), taken as vfunc_10 takes
        /// <see cref="Anchor"/>'s.</summary>
        public Func<Vector3> FootAnchor;
        /// <summary>vf36_GetNodePosition (client space): the effect dummy of that name, else the root's position.</summary>
        public Func<string, System.Numerics.Vector3> NodePosition;
        /// <summary>The player as a damage number's target (its Eff_Damage point, UIDamageText m_strDamageNode).</summary>
        public Ui.DamageTarget Damage;
        /// <summary>FieldAddUser's worn gem items (PCGemEquip::ReadFromStream of the packet).</summary>
        public IReadOnlyList<Ms2.Net.Packets.EquipItem> Gems = Array.Empty<Ms2.Net.Packets.EquipItem>();
        /// <summary>FieldAddUser's worn equips (the items ItemUpdate reads again).</summary>
        public IReadOnlyList<Ms2.Net.Packets.EquipItem> Equips = Array.Empty<Ms2.Net.Packets.EquipItem>();
        public IReadOnlyList<Ms2.Net.Packets.EquipItem> Outfit2 = Array.Empty<Ms2.Net.Packets.EquipItem>();
        /// <summary>The equipment's layer period (SetLayerPeriod: FieldAddUser's, then ItemUse mode 5's).</summary>
        public long CodiStart, CodiEnd; public bool CodiShown = true;
        /// <summary>The craft's gear on the body (<see cref="Ms2.Ui.CraftGear"/>); <see cref="GearDressed"/> once the spawn
        /// dressed the pc, so a later craft change redresses it.</summary>
        public IReadOnlyList<Ms2.Net.Packets.EquipItem> Gear = Array.Empty<Ms2.Net.Packets.EquipItem>();
        public bool GearDressed;
        /// <summary>FieldAddUser's premium club time and wedding state (PC m_n1190 / m_n1220) and the user block's PC bang
        /// grade (m_nFF8, scenestategame.cpp:11151), the PC::CanUseItem inputs of the balloon gem.</summary>
        public long PremiumTime; public short WeddingState; public byte PcBangGrade;
        /// <summary>PC::CanUseItem (pc.cpp:4683, <see cref="Ms2.Ui.Hud.PcItemUse"/>) of this player's worn items: its PC bang grade,
        /// premium time, wedding state and character id (<see cref="ItemUse"/>, kept up to date by the setters); made once, 0 B per call.</summary>
        public Ms2.Ui.Hud.PcItemUse.Pc ItemUse; public Func<Ms2.Net.Packets.EquipItem, bool> CanUse;
        /// <summary>The PC's level (FieldAddUser's, then LevelUp's) and its worn items' special abilities (CEquipment
        /// m_abilities), taken again after an equipment or level change; null until asked.</summary>
        public short Level; public Dictionary<int, int> WornAbilities;
        /// <summary>The buffs' itemSlotDisable <see cref="WornAbilities"/> was taken with.</summary>
        public int WornSlotDisable;
        /// <summary>The worn weapon's attackMaterial (<see cref="WeaponMaterialOf"/>), null until taken or after its items or level change.</summary>
        public int? WornWeapon;
        /// <summary>The PC's adventure level (vfunc_141: the user block's m_530, then OnPrestige kind 2's vfunc_140).</summary>
        public int AdventureLevel;
        /// <summary>The user block's job code (PC::GetSubJob), the popup menu header's job icon.</summary>
        public int Job;
        /// <summary>PC::FUN_141661c50 (m_n10f4): equipped title id (FieldAddUser, then UserEnv mode 1).</summary>
        public int Title;
        /// <summary>Reused scratch of shown equip item ids (layers 0..2) for CQuest::CheckUserFind (questmanager_1.cpp:181-189).</summary>
        public readonly List<int> ShownEquipIds = new();
        /// <summary>The PC's AdditionalCliList (FUN_1416749a0): FieldAddUser's list (DecodeListPacket, additionalcli_2.cpp:721,
        /// each one an add) and its OnBuff packets. Only what the target filter reads of it is used.</summary>
        public Ms2.Ui.Skills.AdditionalBuffList Buffs;
        /// <summary>The sight band's last result for the pc (PCBase m_unk_c0c) and the alpha and buff alpha it last set.</summary>
        public readonly Ms2.Ui.SightMemo Sight = new();
        public readonly List<MeshInstance3D> SightMeshes = new();   // the meshes the edge fade sets (NodeFade.SetCached)
        /// <summary>The revival flag and count, the tomb and its bar.</summary>
        public readonly RemoteDeath Death = new();
        /// <summary>The pc's cube mode and craft (m_nCubeModeFFC, m_pCubeCraft): only the mode and the craft's record, the
        /// guide is the local pc's.</summary>
        public readonly Ms2.Ui.CubeCraftState Cube = new();
        /// <summary>The pc's held item (PC GetHeldItem).</summary>
        public readonly Ms2.Ui.HeldItem Held = new();
        /// <summary>The PC's mount (PCBase m_spB10, RemoteLayer.Ride.cs), null when not riding.</summary>
        public RemotePc Ridee;
        /// <summary>The mount's object id, its ride action's (spAction-&gt;m_n20, pcbase.cpp:3308; Ridee SetObjectId ridee.cpp:426).</summary>
        public int RideeObjectId;
        /// <summary>Type-1 RideOnActionUseItem UGC look key and cubeTextureName mesh (PCBase m_spB18, RideeItemInfo;
        /// Ridee::FUN_1417072b0, ridee.cpp:1050-1064; CUgcManager::FUN_141887810, ugcmanager_4.cpp:2244-2274).</summary>
        public string RideLookKey, RideLookMesh;
        /// <summary>The last record whose reaction pushed this PC out of the grab state (bPush, PcHitFeedback.GrabPush), for
        /// its hit sound (PlayRecordSounds); default once played.</summary>
        public Ms2.Ui.Skills.CombatVoice.RecordKey GrabPushRecord;
        /// <summary>PCBase m_mapB28: the seat of each passenger's object id on this PC's mount (ResponseRide modes 3-5).</summary>
        public readonly Dictionary<int, int> Passengers = new();
        /// <summary>PC m_b1224 (PC::FUN_1416642c0, ResponseRide mode 6): no boarding this PC's mount.</summary>
        public bool NoBoarding;
        /// <summary>PC m_n1200, the fade delay: the tick of its last damage record (PC::vfunc_113, pc.cpp:1943), 0 for none.</summary>
        public uint HitTick;
        /// <summary>PC m_b1204, IsFaded: UpdateZoneFading put the pc's alpha under AutoHideGroupAlpha (it is in a bush).</summary>
        public bool BushFaded;
    }

    /// <summary>CItem::FUN_140523c40's outcome for an item id: false when the item data has no such item (no function = true).</summary>
    public Func<int, bool> ItemExists;
    /// <summary>The pc whose npc force zones (Player.ForceNpcs) the layer fills each frame: the live session's own player.</summary>
    public Func<Player> ForcedPc = static () => LiveSession.Instance?.OwnPlayer;
    /// <summary>The field's PC feed of the HUD entity parts (the chat balloon, the profile image); none in a bare layer.</summary>
    public Ms2.Ui.Hud.PcHudFeed Hud;

    /// <summary>
    /// UIHudEntity::Entity::vfunc_8's PC inputs (@0x140f490b0, uihudentity.cpp:185-214) of another player, given to the
    /// parts at each change of one: its action state (0x3f), its dead flag (IsDead, the n of every PC part), its hide
    /// reasons and ridee (FUN_14123c660 as the test reads it) and its buff list's hide (FUN_141674bc0).
    /// </summary>
    void FeedHud(Remote r)
    {
        if (Hud == null || r.Pc == null) return;
        Hud.Set(r.ObjectId, Ms2.Ui.Hud.PcHudState.Of(r.Pc.States.Cur, r.Pc.States.Dead, r.Pc.BarCulled, r.Buffs?.IsHidden ?? false));
    }

    readonly ModelBuilder builder;
    readonly EquipApplier equip;
    readonly NpcLayer npcs;
    /// <summary>The field's COptimizer update switch (one per field: COptimizer::Reset at the field change, worldservice_1.cpp:9990):
    /// the boss npcs' suppressors and the field's showHitEffect (<see cref="Ms2.Ui.Hud.OptimizerUpdate"/>).</summary>
    public Ms2.Ui.Hud.OptimizerUpdate Optimizer { get; } = new();
    Func<bool> optimizerEnabled;
    readonly NpcTable npcTable;
    /// <summary>FindNpcById(id)->GetNpcClass (@0x1410934c0): the npc row's class (CNpcData m_nClass), 0 without an npc or row.</summary>
    public int NpcClassOf(int objectId) => Tracker.NpcIdOf(objectId) is var id and not 0 && npcTable?.Find(id) is { } r ? r.Class : 0;
    readonly CombatLayer combat;
    readonly LiveNameTags tags;
    readonly LiveHpBars bars;
    readonly LiveBuffBalloons balloons;
    readonly LiveShieldBars shields;
    readonly LiveTamingBars tamings;
    readonly LiveBanners banners;
    readonly PackSet packs;
    /// <summary>The field's data is the global (GMS2) client's: the bodies, the hit effects and the steered shots of the
    /// others take that client's rules.</summary>
    public bool Gms2Data { get; }
    readonly Dictionary<int, Remote> users = new();

    /// <summary>The enchant glow option's toggle on the other players (WorldService FUN_141bd41d0 / FUN_141bd4260,
    /// worldservice_1.cpp:7271-7292, run over the field's PCs); the number refreshed.</summary>
    public int RefreshEnchantGlows(bool on)
    {
        int n = 0;
        foreach (var r in users.Values)
        {
            r.Baked?.Unbake();
            if (r.Visual != null && equip.RefreshEnchantGlow(r.Visual, on)) n++;
        }
        return n;
    }
    /// <summary>Per gender: the body model, its action sequences and the animation library they are in, shared by the PCs
    /// of that gender (the first one's player loads them).</summary>
    readonly Dictionary<byte, (ModelData md, ActionAnims anims, AnimationLibrary lib)> bodies = new();
    /// <summary>The bodies' meshes, one set per gender whatever the number of players.</summary>
    readonly Dictionary<byte, BuilderMeshes> bodyMeshes = new();
    /// <summary>The other players' baked pose route (null with it off).</summary>
    readonly RemoteBakes bakes;
    public RemoteBakes Bakes => bakes;
#if MS2_TESTHOOKS
    /// <summary>For checks: the dresser of the other players and the body it dressed for a player (null when not shown).</summary>
    internal EquipApplier EquipForChecks => equip;
    internal Node3D VisualOf(int objectId) => users.TryGetValue(objectId, out var r) ? r.Visual : null;
#endif
    float gravity;
    GroundEffectTable groundTable;
    readonly List<string> groundFiles = new();
    World.GroundEffects groundFx;
    readonly Random groundRng = new();
    readonly long selfCharacter;
    /// <summary>SkillDataTableCli::FUN_140aafef0, the remote PCs' buff levels.</summary>
    Func<uint, ushort, Ms2.Ui.Skills.AdditionalLevelData> levelOf;
    /// <summary>TSingleton&lt;StanceTable&gt;, the remote PCs' and npcs' stance hooks.</summary>
    Ms2.Ui.Skills.StanceTable stances;
    public readonly FieldTracker Tracker = new();
    public int UsersSpawned, NpcsAdded;
    public int UserCount => users.Count;
    public bool IsUserPlayingInstrument(int objectId) =>
        users.TryGetValue(objectId, out var r) && r.Pc?.States.Cur == RemotePcStates.StatePlayInstrument;
    public void SetUserInstrumentAnimSpeed(int objectId, float speed)
    {
        if (TakeUser(objectId, out var r)) r.Pc?.SetPlayInstrumentAnimSpeed(speed);
    }
    public void OnUserInstrumentMotionLevel(int objectId, int level)
    {
        if (TakeUser(objectId, out var r)) r.Pc?.OnPlayInstrumentMotionLevel(level);
    }
    public int NpcCount => npcs.Count;
    /// <summary><see cref="NpcLayer.CameraSources"/>.</summary>
    public Ms2.Formats.World.CameraExtraSources CameraNpcs => npcs.CameraSources;

    /// <summary>UserMaid mode 4: the npc's name tag reads its maid title again (maidmanager.cpp:162-178).</summary>
    public void MarkNpcTagDirty(int objectId) => npcs.MarkTagDirty(objectId);
    /// <summary><see cref="NpcLayer.PendingBakes"/>.</summary>
    public int NpcPendingBakes => npcs.PendingBakes;
    public int NpcModelsQueued => npcs.ModelsQueued;
    /// <summary>The field's live npcs for the talk.</summary>
    public IEnumerable<World.FieldNpcs.Placed> TalkNpcs => npcs.Talkable;
    /// <summary><see cref="NpcLayer.Motion"/>.</summary>
    public (byte State, string Sequence) NpcMotion(int id) => npcs.Motion(id);
    /// <summary><see cref="NpcLayer.NearestTalkable"/>.</summary>
    public World.FieldNpcs.Placed NearestTalkNpc(int friendly, Vector3 me, Vector3 face, float range, bool frontOnly) =>
        npcs.NearestTalkable(friendly, me, face, range, frontOnly);

    /// <summary>One other player in the field: its object, name, picture key, root, Eff_UI anchor, worn gems and the
    /// PC::CanUseItem state of its balloon gem (premium time, PC bang grade, wedding state).</summary>
    public readonly record struct Pc(int ObjectId, long CharacterId, string Name, string Picture, Node3D Root, Func<Vector3> Anchor,
        IReadOnlyList<Ms2.Net.Packets.EquipItem> Gems, long PremiumTime, byte PcBangGrade, short WeddingState);
    /// <summary>Another pc as the minimap's proxy reads it (UIMinimapDialog::AddProxy): its character id, name, today memo
    /// and picture key, its position in the client's z-up coordinates and its dead flag (the proxy's m_68).</summary>
    public sealed record ShownPc(int ObjectId, long CharacterId, string Name, string Motto, string Picture, Func<System.Numerics.Vector3> Position, Func<bool> Dead);
    /// <summary>A pc was spawned (FieldAddUser, after the own one is skipped): UIMinimapDialog::vfunc_3's AddProxy.</summary>
    public event Action<ShownPc> PcShown;
    /// <summary>A pc left (FieldRemoveUser), by object id: UIMinimapDialog::vfunc_4's RemoveProxy.</summary>
    public event Action<int> PcLeft;
    /// <summary>A pc's ~PC ran (a replaced or leaving pc), with its name (vfunc_77): the observe dialog's check (pc.cpp:769-776).</summary>
    public event Action<string> PcDestroyed;
    /// <summary>A pc with PvP points had an hp change (PC::vfunc_74, pc.cpp:1498-1507: HasPvPPoint, then the observer dialog's
    /// SetFighterHp), by character id with the current and max hp.</summary>
    public event Action<long, long, long> PvpPcHpChanged;

    /// <summary>The field is emptied (WorldService's unload, worldservice_1.cpp:10071-10072: the pc map's RemoveAll while the
    /// local player is still set; SetMyPC(0) runs only after, :10107): each pc still shown runs its ~PC, so a watched one
    /// stops the spectate (pc.cpp:769-776).</summary>
    void PcsDestroyedWithField()
    {
        if (PcDestroyed == null) return;
        foreach (var r in users.Values) PcDestroyed(r.Name ?? "");
    }
    /// <summary>The pcs spawned now, for a minimap built after them.</summary>
    public IEnumerable<ShownPc> ShownPcs => users.Values.Select(Shown);
    /// <summary>Adds the root of every pc in the field (field space, z up) to the list, without allocating: the reaction enter
    /// pass's walk of the pc map (worldservice_1.cpp:10684-10776). A pc whose model is not in the tree yet is skipped.</summary>
    public void AddPcPositions(List<Ms2.Formats.Model.Vec3> into)
    {
        foreach (var r in users.Values)
            if (r.Root != null && GodotObject.IsInstanceValid(r.Root) && r.Root.IsInsideTree())
            {
                var g = r.Root.GlobalPosition;
                into.Add(new(g.X, -g.Z, g.Y));
            }
    }
    ShownPc Shown(Remote r) => r.Shown ??= new ShownPc(r.ObjectId, r.CharacterId, r.Name ?? "", r.Motto ?? "", r.Picture ?? "",
        () => r.Root != null && GodotObject.IsInstanceValid(r.Root) && r.Root.IsInsideTree() && r.Root.GlobalPosition is var g
            ? new System.Numerics.Vector3(g.X, -g.Z, g.Y) : default,
        () => r.Pc?.States.Dead ?? false);
    /// <summary>A field pet made (OnFieldAddPet once OnObjectCreated took it): the owner part runs in the session.</summary>
    public Action<Ms2.Net.Packets.FieldAddPet> PetAdded;
    /// <summary>A field pet about to go (OnFieldRemovePet), its object still here: the owner part runs in the session.</summary>
    public Action<int> PetRemoving;
    /// <summary>WorldService::FindPCById finds another player of the id.</summary>
    public bool HasUser(int objectId) => users.ContainsKey(objectId);
    /// <summary>AddHideReason / RemoveHideReason on a field npc or pet; false when it is not here.</summary>
    public bool SetNpcHideReason(int objectId, int reason, bool on) => npcs.SetHideReason(objectId, reason, on);
    /// <summary>PCBase::IsHidden of a field npc or pet.</summary>
    public bool NpcHidden(int objectId) => npcs.IsHidden(objectId);
    /// <summary>The same without the wait for its body (<see cref="NpcLayer.IsHiddenInClient"/>), for what a pet sounds.</summary>
    public bool NpcHiddenInClient(int objectId) => npcs.IsHiddenInClient(objectId);
    /// <summary>A field npc's or pet's position in client space (vfunc_18), dead or not; null when it is not here.</summary>
    public System.Numerics.Vector3? NpcPositionOf(int objectId) => npcs.ClientPosition(objectId);
    /// <summary>The centre of a field npc's body box (<see cref="NpcLayer.BoxCentre"/>).</summary>
    public System.Numerics.Vector3? NpcBoxCentre(int objectId) => npcs.BoxCentre(objectId);
    /// <summary>A field npc's or pet's emotion is battle (PCBase m_unk_160, vfunc_65), as the sync's emotion bit set it.</summary>
    public bool NpcInBattle(int objectId) => npcs.InBattle(objectId);
    /// <summary>A player's position in the client's z-up coordinates (WorldService::FindPCById then vfunc_18): a shown
    /// player's body, or where the add put a player held for its gear prep; null when it is not here.</summary>
    public System.Numerics.Vector3? PositionOf(int objectId)
    {
        if (users.TryGetValue(objectId, out var r))
            return r.Root != null && GodotObject.IsInstanceValid(r.Root) && r.Root.IsInsideTree()
                ? new System.Numerics.Vector3(r.Root.GlobalPosition.X, -r.Root.GlobalPosition.Z, r.Root.GlobalPosition.Y) : null;
        return HeldAdd(objectId)?.Position;
    }

    /// <summary>A shown player's root place in the game's axes, where the camera follows it (CameraMgr's target); null when it
    /// is not here.</summary>
    public Vector3? RootPositionOf(int objectId) =>
        users.TryGetValue(objectId, out var r) && r.Root != null && GodotObject.IsInstanceValid(r.Root) && r.Root.IsInsideTree() ? r.Root.GlobalPosition : null;

    /// <summary>PC::SetName (pc.cpp:1997) of another player found by its object id: the motto (m_strName1030), as OnMyInfo sets
    /// it (scenestategame.cpp:4222). The shown record is made again at its next use. False when the player is not here.</summary>
    public bool SetMotto(int objectId, string motto)
    {
        if (!TakeUser(objectId, out var r)) return false;
        r.Motto = motto ?? "";
        r.Shown = null;
        return true;
    }

    /// <summary>vfunc_20().z of a shown player in degrees; null when it is not here.</summary>
    public float? UserRotZ(int objectId) => users.TryGetValue(objectId, out var r) && r.Pc != null ? r.Pc.RotationZ : null;

    /// <summary>vfunc_21 with SetTargetYaw on a shown player (<see cref="Ms2.Net.Replay.RemotePcStates.SetRotationAndTargetYaw"/>);
    /// nothing when it is not here.</summary>
    public void SetUserRotZ(int objectId, float rotZ)
    {
        if (TakeUser(objectId, out var r) && r.Pc != null) r.Pc.States.SetRotationAndTargetYaw(rotZ);
    }

    /// <summary>FUN_1416781a0 on a shown player (<see cref="Ms2.Net.Replay.RemotePcStates.SetCameraMode"/>); nothing when it
    /// is not here.</summary>
    public void SetUserCameraMode(int objectId, int mode)
    {
        if (TakeUser(objectId, out var r) && r.Pc != null) r.Pc.States.SetCameraMode(mode);
    }

    /// <summary>PCBase::FUN_141674bc0 of another player: its buffs hide it (AdditionalCliList::IsHidden, <see
    /// cref="Ms2.Ui.Skills.AdditionalBuffs.IsHidden"/>); false when it is not here.</summary>
    public bool UserBuffHidden(int objectId) => users.TryGetValue(objectId, out var u) && (u.Buffs?.IsHidden ?? false);

    /// <summary>Another player whose figure is not on the screen: in stealth, hidden by a bush, a sight zone or a trigger, or left out by the
    /// option that hides other players. Not a rider whose mount hides it: the mount is there.</summary>
    public bool UserUnseen(int objectId) => users.TryGetValue(objectId, out var u) && (u.Pc is { BarCulled: true } or { OptimalModelHidden: true } || (u.Buffs?.IsHidden ?? false));

    /// <summary>The first other player's tomb that stands in the field (in the tree, with its state), the one the tomb
    /// pass would test (<see cref="RunTombTags"/>); null without one. For the scripted live runs.</summary>
    public PlayerTombstone StandingTomb()
    {
        foreach (var r in users.Values)
            if (r.Death.Tomb is { } t && IsInstanceValid(t) && t.IsInsideTree() && t.State != null) return t;
        return null;
    }

    /// <summary>The Insignia packet on another player (CSceneStateGame::OnNametag, scenestategame.cpp:7314-7331: FindPCById, then
    /// PC::FUN_141661dc0 and the name tag's refresh, <see cref="LiveNameTags.SetSymbol"/>); false when the player is not here.</summary>
    public bool SetSymbol(int objectId, ushort symbol, bool shown)
    {
        CatchUp(objectId, npc: false);
        return users.TryGetValue(objectId, out var r) && tags.SetSymbol(r.Root, symbol, shown);
    }

    /// <summary>The Survival packet's name symbol on another player: the symbol set, the player's shown flag kept.</summary>
    public bool SetSymbolKeepShown(int objectId, ushort symbol)
    {
        CatchUp(objectId, npc: false);
        return users.TryGetValue(objectId, out var r) && tags.SetSymbolKeepShown(r.Root, symbol);
    }

    /// <summary>UserEnv mode 1 on another player (CSceneStateGame::OnUserEnv, scenestategame.cpp:4414-4422: FindPCById, then
    /// PC::FUN_141661c70 and the name tag's refresh, <see cref="LiveNameTags.SetTitle"/>); false when the player is not here.</summary>
    public bool SetTitle(int objectId, int title)
    {
        CatchUp(objectId, npc: false);
        if (!users.TryGetValue(objectId, out var r)) return false;
        r.Title = title;
        return tags.SetTitle(r.Root, title);
    }

    /// <summary>WorldService::FUN_141bd1530 (by character id): true when another live player with this character id is in the field.</summary>
    public bool HasUserByCharacter(long characterId)
    {
        if (characterId == 0) return false;
        foreach (var r in users.Values)
            if (r.CharacterId == characterId && r.Root != null && IsInstanceValid(r.Root)) return true;
        return false;
    }

    /// <summary>WorldService::FUN_141bd1530 -> PCBase::vfunc_77: name of another live player by character id, "" when absent.</summary>
    public string UserNameByCharacter(long characterId)
    {
        if (characterId == 0) return "";
        foreach (var r in users.Values)
            if (r.CharacterId == characterId && r.Root != null && IsInstanceValid(r.Root)) return r.Name ?? "";
        return "";
    }

    /// <summary>
    /// Fills <paramref name="outList"/> with live remote PC snapshots for CQuestManager::FindNearestQuestTarget
    /// (@0x1416d1e90, questmanager_2.cpp:2010-2065) and CQuest::CheckUserFind (@0x1416c67e0, questmanager_1.cpp:168-200).
    /// Reuses each remote's ShownEquipIds list so polling allocates nothing.
    /// </summary>
    public void FillUserFindCandidates(List<Ms2.Ui.UserFindCandidate> outList)
    {
        outList.Clear();
        foreach (var r in users.Values)
        {
            if (r.Root == null || !IsInstanceValid(r.Root) || r.Pc == null) continue;
            var posNode = r.Ridee is { Body: { } rb } && IsInstanceValid(rb) ? rb : r.Root;
            var g = posNode.GlobalPosition;
            Ms2.Ui.QuestUserFindAction.CollectShownEquipIds(r.ShownEquipIds, r.Equips, r.Outfit2);
            outList.Add(new Ms2.Ui.UserFindCandidate
            {
                CharacterId = r.CharacterId,
                Name = r.Name ?? "",
                Position = new System.Numerics.Vector3(g.X, -g.Z, g.Y),
                Hp = r.HpCur,
                BuffHidden = r.Buffs?.IsHidden ?? false,
                JobGroup = r.Pc.JobGroup,
                Level = (ushort)r.Level,
                Gender = r.Gender,
                TitleId = r.Title,
                RideeId = r.Ridee?.Mount?.Data?.Id ?? 0,
                ShownEquipItemIds = r.ShownEquipIds,
            });
        }
    }

    /// <summary>
    /// A guild packet's name over another player's head (CGuildManager FUN_1413c7700 / FUN_1413c7810, guildmanager.cpp:3108 /
    /// :3121): the first PC of that name in the field (WorldService::FUN_141bd1420, an exact name match) takes it
    /// (PC::vfunc_129) and its name tag is set again (<see cref="LiveNameTags.SetGuild"/>). False when no other player here has the name.
    /// </summary>
    public bool SetGuildName(string name, string guildName)
    {
        if (string.IsNullOrEmpty(name)) return false;
        int pending = -1;                     // a player of the name still queued is built first, as SetSymbol does
        foreach (var ev in Tracker.Events)
            if (ev is UserAddedEvent u && u.User.User?.Name == name) pending = u.User.ObjectId;
        if (pending >= 0) CatchUp(pending, npc: false);
        TakeHeldByName(name);
        foreach (var r in users.Values)
        {
            if (r.Name != name) continue;
            r.GuildName = guildName ?? "";
            tags.SetGuild(r.Root, r.GuildName);
            return true;
        }
        return false;
    }

    /// <summary>The name line another player's name tag shows (the live run's view), null when the player is not here.</summary>
    public string ShownName(int objectId) => users.TryGetValue(objectId, out var r) ? tags.ShownName(r.Root) : null;

    /// <summary>The guild line another player's name tag shows (the live run's view), null when no player here has the name.</summary>
    public string ShownGuild(string name)
    {
        foreach (var r in users.Values) if (r.Name == name) return tags.ShownGuild(r.Root);
        return null;
    }

    /// <summary>NpcNotice mode 1 on an npc (<see cref="NpcLayer.SetOwnerEffect"/>); false when there is no npc of the id.</summary>
    public bool SetOwnerEffect(int objectId, string effect)
    {
        CatchUp(objectId, npc: true);
        return npcs.SetOwnerEffect(objectId, effect);
    }

    /// <summary>NpcNotice mode 2 on an npc (<see cref="NpcLayer.ChangeModel"/>); false when there is no npc of the id.</summary>
    public bool ChangeNpcModel(int objectId, string kfm)
    {
        CatchUp(objectId, npc: true);
        return npcs.ChangeModel(objectId, kfm);
    }

    /// <summary>NpcRide on an npc (<see cref="NpcLayer.Ride"/>); false when there is no npc of the id.</summary>
    public bool NpcRide(Ms2.Net.Packets.NpcRide p)
    {
        CatchUp(p.ObjectId, npc: true);
        return npcs.Ride(p);
    }

    /// <summary>An npc's ride state (<see cref="NpcLayer.RideOf"/>).</summary>
    public (int Owner, long AccumDamage, Vector3 At)? NpcRideOf(int id) => npcs.RideOf(id);

    /// <summary>
    /// Applies the queued tracker events up to the last one that adds or removes the object a packet names, before that packet
    /// runs. The client handles each packet in order, so a packet that names an object an earlier packet made finds it even when
    /// both came in one frame: OnFollowNpc (scenestategame.cpp:5862-5869, then StateTriggerFollowNpc::vfunc_4's FindNpcById,
    /// stateemotionidle.cpp:497-519), OnNpcNotice mode 1 (FindNpcById, :9158-9166) and OnNametag (FindPCById, :7314-7331).
    /// Here the FieldAddNpc or FieldAddUser before it went to the tracker's queue, which _Process empties only on the next frame
    /// (<see cref="Drain"/>'s budget of 200 a frame). The Maple2 server sends the follow npc's FieldAddNpc right before its
    /// FollowNpc. Only the events before that add run now (they came first, so they apply first); the rest of a field entry's
    /// burst stays for the frames' budget, and with no queued event naming the object nothing runs.
    /// </summary>
    public void CatchUp(int objectId, bool npc)
    {
        int n = 0, upTo = 0;
        foreach (var ev in Tracker.Events)
        {
            n++;
            if (npc ? ev is NpcAddedEvent a && a.Npc.ObjectId == objectId || ev is NpcRemovedEvent r && r.ObjectId == objectId
                    : ev is UserAddedEvent u && u.User.ObjectId == objectId || ev is UserRemovedEvent g && g.ObjectId == objectId)
                upTo = n;
        }
        if (upTo > 0) Drain(upTo);
        // its add held for the gear prep (RemoteLayer.GearPrep) is dressed now
        if (!npc && heldUsers.TryGetValue(objectId, out var held)) TakeHeld(held);
    }

    /// <summary>An npc for the own pc's StateTriggerFollowNpc (<see cref="NpcLayer.FollowPoseOf"/>); null when it is not here.</summary>
    public (System.Numerics.Vector3 Pos, float RotZ, short AnimKey)? FollowPoseOf(int objectId) => npcs.FollowPoseOf(objectId);

    /// <summary>The symbol another player's name tag shows (<see cref="LiveNameTags.ShownSymbol"/>); 0 when none or not here.</summary>
    /// <summary>WorldService::FUN_141bcabf0 as field property 5 applies: every pc's tag takes its symbol again.</summary>
    public void RefreshFieldSymbols() => tags.RefreshFieldSymbols();

    public ushort ShownSymbol(int objectId) => users.TryGetValue(objectId, out var r) ? tags.ShownSymbol(r.Root) : (ushort)0;

    /// <summary>WorldService::FindPCById: a shown player as a damage number's target; null when it is not a player here.</summary>
    public Ui.DamageTarget DamageOf(int objectId) => users.TryGetValue(objectId, out var r) ? r.Damage : null;

    /// <summary>
    /// WorldService::FUN_141bd19d0 (GetObjectKind, worldservice_1.cpp:6304) of an object id (DamageHitEffects.KindOf's
    /// kinds): 1 the own PC, 3 another player, 2 a pet of the own PC and 4 any other pet (CPet::vfunc_58,
    /// unit_140b0f4c0_petactor.cpp:375-381), 6 a boss npc, 5 any other npc, 0 none here.
    /// </summary>
    public int ObjectKind(int objectId, int selfObjectId)
    {
        if (objectId == selfObjectId && selfObjectId != 0) return 1;
        if (HasUserOrHeld(objectId)) return 3;
        if (npcs.Placed(objectId) == null) return 0;
        if (npcs.PetOwnerOrNone(objectId) is var petOwner and >= 0)
            return petOwner != 0 && petOwner == selfObjectId ? 2 : 4;
        return Tracker.NpcLayoutOf(Tracker.NpcIdOf(objectId)).IsBoss ? 6 : 5;
    }

    /// <summary>The own PC's ridee's object id (its ride action's, PCBase::vfunc_120 pcbase.cpp:3308), 0 when not riding.</summary>
    public int OwnRideeObjectId;

    /// <summary>The rider's object id of the ridee registered under <paramref name="objectId"/> (the own PC's or another
    /// player's, <see cref="OwnRideeObjectId"/> and Remote.RideeObjectId), -1 when no ridee has the id.</summary>
    public int RiderOf(int objectId)
    {
        if (objectId == 0) return -1;
        if (objectId == OwnRideeObjectId) return Tracker.SelfObjectId;
        foreach (var r in users.Values)
            if (r.Ridee != null && r.RideeObjectId == objectId) return r.ObjectId;
        return HeldRiderOf(objectId);
    }

    /// <summary>WorldService::FindNpcById: whether an npc of the object id is here.</summary>
    public bool HasNpc(int objectId) => npcs.Placed(objectId) != null;
    /// <summary>The npc's or pet's state (GetCurStateId; 1 is the idle state), 0 when it is not here.</summary>
    public byte NpcState(int objectId) => npcs.StateOf(objectId);
    /// <summary>The pet's owner object id (0 for none), -1 when the object is no pet here.</summary>
    public int PetOwnerOrNone(int objectId) => npcs.PetOwnerOrNone(objectId);

    /// <summary>The pet's sub-state 0x10 as OnSkillUse gives it (<see cref="NpcLayer.PetSkillSub"/>), for the live checks.</summary>
    public bool PetSkillSub(int petObjectId) => npcs.PetSkillSub(petObjectId);

    /// <summary>The pet's idle sub-state, its voice flag and the animation playing (<see cref="NpcLayer.PetSubOf"/>), for the live checks.</summary>
    public (int Sub, bool Voiced, bool SkillSeq, int SkillSeqs, string Anim) PetSubOf(int petObjectId)
    {
        var s = npcs.PetSubOf(petObjectId);
        return (s.Sub, s.Voiced, s.SkillSeq, s.SkillSeqs, npcs.CurrentAnimation(petObjectId));
    }
    /// <summary>WorldService::FUN_141bd3ae0: every npc's quest mask again (the quest manager's dirty flag).</summary>
    public void UpdateNpcQuestVisibility() => npcs.UpdateQuestVisibility();
    /// <summary>A placed npc's or pet's position in Godot coordinates; null when it is not here. For the scripted live runs.</summary>
    public Vector3? NpcGodotPosition(int objectId) =>
        npcs.Placed(objectId)?.Root is { } r && GodotObject.IsInstanceValid(r) && r.IsInsideTree() ? r.GlobalPosition : null;
    /// <summary>The trigger's face emotion on the npc of that object id (<see cref="NpcLayer.TriggerFace"/>); false when none.</summary>
    public bool TriggerNpcFace(int objectId, string name) => npcs.TriggerFace(objectId, name);
    /// <summary>The trigger's Ui sub 9 on another player of that object id (CTriggerService::FUN_1418641e0, triggerservice.cpp:1052-1068:
    /// WorldService::FUN_141bd1200 casts any field object to PCBase, worldservice_1.cpp:6153); false when there is no such player.
    /// A ridee without a face takes it and shows nothing, as an npc placeholder does.</summary>
    public bool TriggerUserFace(int objectId, string name)
    {
        if (!TakeUser(objectId, out var r)) return false;
        r.Pc?.TriggerFace(name);
        return true;
    }
    /// <summary>Another player's face emotion by object id (a check's view); null when there is none.</summary>
    public Ms2.Ui.FaceEmotion UserFace(int objectId) => users.TryGetValue(objectId, out var r) ? r.Pc?.FaceEmotion : null;
    /// <summary>The npc of that object id stands until its next block while the own pc talks to it (<see cref="NpcLayer.HoldForTalk"/>).</summary>
    public void HoldNpcForTalk(int objectId) => npcs.HoldForTalk(objectId);
    /// <summary>The npc's face emotion by object id (a live check's view); null when there is none.</summary>
    public Ms2.Ui.FaceEmotion NpcFace(int objectId) => npcs.Face(objectId);
    /// <summary>The npc's built body by object id; null when there is none.</summary>
    public Node3D NpcBody(int objectId) => npcs.ModelOf(objectId)?.Body;
    /// <summary>An npc's id and hp pair by object id (<see cref="NpcLayer.HpOf"/>); null when the field has none.</summary>
    public (int NpcId, long Hp, long MaxHp)? NpcHp(int objectId) => npcs.HpOf(objectId);
    /// <summary>An npc's state, sequence, StateStun sub and place by object id (<see cref="NpcLayer.StunViewOf"/>).</summary>
    public (byte State, string Playing, int Sub, Godot.Vector3 At)? NpcStunView(int objectId) => npcs.StunViewOf(objectId);
    /// <summary>The stun the npc's buff list kept at its last update (AdditionalCliList::IsStunned); false without a list.</summary>
    public bool NpcBuffStunned(int objectId) => npcBuffs.TryGetValue(objectId, out var b) && b.IsStunned;
    /// <summary>The npcs' StateStun entries and the sync block sequences and states a stunned npc did not take.</summary>
    public (int Entries, int Plays, int States) NpcStunCounts => (npcs.StunEntries, npcs.StunBlockedPlays, npcs.StunBlockedStates);

    /// <summary>OnExpUp's gain of an npc (<see cref="NpcLayer.AddExp"/>); false when there is no npc of the id.</summary>
    public bool AddNpcExp(int objectId, long exp) => npcs.AddExp(objectId, exp);

    /// <summary>An npc's exp shown at the end of its death sequence (<see cref="NpcLayer.ExpShown"/>).</summary>
    public Action<World.FieldNpcs.Placed, long> NpcExpShown { set => npcs.ExpShown = value; }
    /// <summary>An npc made and an npc removed (<see cref="NpcLayer.Added"/>, <see cref="NpcLayer.Removed"/>).</summary>
    public Action<World.FieldNpcs.Placed> NpcAdded { set => npcs.Added = value; }
    public Action<int> NpcRemoved { set => npcs.Removed = value; }

    /// <summary>
    /// The field's effect nif table (WorldService m_848) on this layer's npcs: an npc of the id is the loaded object, the attach
    /// and detach are the npc's (<see cref="NpcLayer.AttachEffectNif"/>), and an npc added later gets its entry. A freed layer
    /// finds no object.
    /// </summary>
    public void UseEffectNifs(Ms2.Ui.FieldEffectNifs table)
    {
        table.Loaded = id => IsInstanceValid(this) && npcs.Has(id);
        table.Attach = (id, e) => { if (IsInstanceValid(this)) npcs.AttachEffectNif(id, e); };
        table.Detach = id => { if (IsInstanceValid(this)) npcs.DetachEffectNif(id); };
        npcs.ActorAdded = table.ActorAdded;
    }
    /// <summary>The own player's place for the npcs' hit sounds (<see cref="NpcLayer.Viewer"/>).</summary>
    public Func<Vector3?> Viewer { set => npcs.Viewer = value; }
    /// <summary>The viewer and the s_random stream the npcs' hit sounds use, for the tombs' (FUN_140ade030).</summary>
    internal Vector3? ViewerPosition => npcs.Viewer?.Invoke();
    internal Func<uint> HitSoundRand => npcs.HitSoundRand;
    /// <summary>The field's npcs, dead or not.</summary>
    public IEnumerable<World.FieldNpcs.Placed> Npcs => npcs.All;
    /// <summary>The id of npc <paramref name="id"/>'s first model sequence whose name <paramref name="pick"/> takes, -1 when there is none.</summary>
    public int NpcSequenceId(int id, Func<string, bool> pick) => npcs.SequenceId(id, pick);
    public bool NpcDead(int objectId) => npcs.IsDead(objectId);
    /// <summary>Another PC's PCBase IsDead (its state set); false without the PC.</summary>
    public bool PcDead(int objectId) => users.TryGetValue(objectId, out var r) ? r.Pc?.States.Dead ?? false : HeldDead(objectId);
    /// <summary>An npc's level (the add packet's, else its row's); 0 without the npc.</summary>
    public int NpcLevel(int objectId) => npcs.KillTarget(objectId, out _, out _, out _, out int level) ? level : 0;

    /// <summary>WorldService::FindObjectById then vfunc_18 / vfunc_20 on a shown player or an npc: its position in the client's
    /// z-up coordinates and its rotation z in degrees; null when neither is here.</summary>
    public (System.Numerics.Vector3 Pos, float RotZ)? PoseOf(int objectId) =>
        users.TryGetValue(objectId, out var r) && r.Pc != null ? (r.Pc.Position, r.Pc.RotationZ) : npcs.PoseOf(objectId);

    /// <summary>WorldService::FindObjectById's node: the local player's, a shown player's body or an npc's root; null when
    /// none is here.</summary>
    public Node3D NodeOf(int objectId) =>
        objectId == Tracker.SelfObjectId ? LiveSession.Instance?.OwnPlayer
        : users.TryGetValue(objectId, out var r) && r.Pc != null ? r.Pc.Body : npcs.RootOf(objectId);

    /// <summary>NodeOf for a packet that puts something on the player: a held player is dressed first so it is found.</summary>
    public Node3D NodeOfTaken(int objectId)
    {
        if (objectId != Tracker.SelfObjectId) TakeHeldId(objectId);
        return NodeOf(objectId);
    }

    /// <summary>StateSkill type 6 on another player: its hit state takes records again. A held player is dressed
    /// first so the flag lands on its states.</summary>
    public void TakeRecordsAgain(int objectId)
    {
        if (TakeUser(objectId, out var r)) r.Pc?.States.SetTakesRecords(true);
    }

    /// <summary>WorldService::FindPCById then GetEquipByUid (OnItemUpdate): whether the player is here, and its worn equip of the uid (null when none).</summary>
    public (bool PcKnown, Ms2.Net.Packets.EquipItem Equip) EquipOf(int objectId, long uid)
    {
        // the update is read into the worn item in place, so a held player is dressed first
        if (!TakeUser(objectId, out var r)) return (false, null);
        // CEquipment::FindItemByUid (equipment.cpp:789) looks through every equip layer
        for (int i = 0; i < r.Equips.Count; i++) if (r.Equips[i].Uid == uid) return (true, r.Equips[i]);
        for (int i = 0; i < r.Outfit2.Count; i++) if (r.Outfit2[i].Uid == uid) return (true, r.Outfit2[i]);
        return (true, null);
    }

    /// <summary>
    /// CSceneStateGame::OnItemPutOn (scenestategame.cpp:3080) for another player (FindPCById then PC::vfunc_127, pc.cpp:1400):
    /// the item goes into the player's lists and only its slot's model is rebuilt (EquipApplier.Reapply). False when the
    /// player is not here, the item has no data or it is not worn (no preset, kind above 2).
    /// </summary>
    public bool PutOn(Ms2.Net.Packets.ItemPutOn p, Func<int, int?> wornLayer, Func<int, bool> itemKnown = null)
    {
        if (!TakeUser(p.ObjectId, out var r)) return false;
        if (itemKnown != null && !itemKnown(p.Item.Id)) return false;     // CItem::FUN_140523c40 (item.cpp:3096): an id without data is not put on
        var equips = r.Equips; var outfit = r.Outfit2;
        if (!Ms2.Net.Packets.WornEquips.PutOn(ref equips, ref outfit, p, wornLayer)) return false;
        r.Equips = equips; r.Outfit2 = outfit; r.WornAbilities = null; r.WornWeapon = null;
        Redress(r);
        return true;
    }

    /// <summary>CSceneStateGame::OnItemPutOff (scenestategame.cpp:3144) for another player (PC::vfunc_128, pc.cpp:1415): the
    /// worn item of that uid leaves the lists and its slot's model is taken off. False when nothing changed.</summary>
    public bool PutOff(Ms2.Net.Packets.ItemPutOff p, Func<int, int?> wornLayer)
    {
        if (!TakeUser(p.ObjectId, out var r)) return false;
        var equips = r.Equips; var outfit = r.Outfit2;
        if (Ms2.Net.Packets.WornEquips.PutOff(ref equips, ref outfit, p.ItemUid, wornLayer) == null) return false;
        r.Equips = equips; r.Outfit2 = outfit; r.WornAbilities = null; r.WornWeapon = null;
        Redress(r);
        return true;
    }

    /// <summary>
    /// The pc's model follows a change of its worn items (EquipApplier.Reapply, only the changed slots), then takes the weapon rig
    /// the new items give and the hold its state asks for: Reapply makes a new rig (SaveRig), and a put-on or put-off of a
    /// weapon rebuilds the hands (PC::vfunc_127 / vfunc_128, pc.cpp:1400-1415, through CEquipment's RefreshModel and
    /// PC::UpdateWeaponAction, pc.cpp:2838-2874), as the own body does (PlayerLook.Redress).
    /// </summary>
    void Redress(Remote r, EquipSlot? force = null)
    {
        r.Baked?.Unbake();
        int faceBefore = equip.FaceItem(r.Visual);
        // layer 5: the instrument or fishing state's held item while active, else the held object's weapon
        equip.Reapply(r.Visual, Ms2.Ui.CraftGear.With(Ms2.Ui.Skills.CostumeManager.With(LookOf(r), r.Costume.Items), r.Gear), force,
            r.Pc.InstrumentModels.Held ?? r.Pc.FishingModels.Held ?? r.Held.WornEquip(LiveSession.WornLayer));
        r.Weapons = EquipApplier.RigOf(r.Visual);
        r.Pc.DyeCycles = EquipApplier.DyeCyclesOf(r.Visual);
        UpdateSetName(r);
        RefreshWeapons(r);
        ExpectStance(r);
        if (equip.FaceItem(r.Visual) != faceBefore) SetRemoteFace(r);   // a new face item: its group (PC::vfunc_69)
        r.Buffs?.ApplyAlphaBlending();   // PC::vfunc_127 / vfunc_128's FUN_141656710 (pc.cpp:1410, :1425): the new models take the buff alpha
        tags?.SetGear(r.Root, r.Equips);   // FUN_141656710 -> FUN_141a60f00 (pc.cpp:1458): refresh the enchant insignia on PutOn/PutOff/ItemUpdated
    }

    /// <summary>The PC's face emotion on its built model: PCBase::FUN_14166f380 with the group of PC::vfunc_69's face item
    /// (<see cref="EmotionGroup"/>); not the own pc's, so its frames wait for their textures.</summary>
    void SetRemoteFace(Remote r)
    {
        r.Baked?.Unbake();
        r.FaceTex = new Look.FaceTexture(r.Visual, builder);
        RemoteBakes.SetFace(r.Baked, r.FaceTex);
        r.Pc.SetFace(new Ms2.Ui.FaceEmotion(r.FaceTex, own: false), EmotionGroup(equip.FaceItem(r.Visual), r.Gender));
    }

    /// <summary>Another pc's weapon rig (null without one or without the pc).</summary>
    public EquipApplier.WeaponRig WeaponsOf(int objectId) => users.TryGetValue(objectId, out var r) ? r.Weapons : null;

    /// <summary>OnItemUpdate for another player's worn item (the packet read its body again, ItemUpdate.Updated):
    /// CEquipItem's model update (FUN_1411dd1c0) rebuilds that item's model; here the item's slot is rebuilt.</summary>
    public void ItemUpdated(int objectId, Ms2.Net.Packets.EquipItem item)
    {
        if (item == null || !TakeUser(objectId, out var r)) return;
        r.WornAbilities = null; r.WornWeapon = null;
        Redress(r, item.Slot);
    }

    /// <summary>
    /// CSceneStateGame::OnSetCraftMode (@0x141723410, scenestategame.cpp:7827-7851) for another pc: nothing when it is missing or
    /// dead, else PC::vfunc_135 (@0x141659450, pc.cpp:3068-3082): a pc not in the cube mode yet goes to StateIdle (StateFall
    /// while its model is not in, FUN_14123bea0), then the mode and the craft (FUN_141659250), then the weapon hold
    /// (FUN_141659000: no weapons in the cube mode). False when no pc took it.
    /// The craft's guide cube is the local pc's only (Unk_PCCubeCraft::CreateGuide returns for another owner,
    /// cubecraft_2.cpp:421-428); RebuildGuides' carried model is built for any pc (CraftChanged, Look.CarriedModel).
    /// </summary>
    public bool SetCraftMode(int objectId, int cubeMode, int craftMode, Ms2.Net.Packets.CubeItemInfo item)
    {
        if (!TakeUser(objectId, out var r) || r.Pc.States.Dead) return false;
        // vfunc_59 (PC::vfunc_59: the vfunc_124 gate, and a mounted pc's state goes to its ridee)
        if (!r.Cube.InCubeMode) r.Pc.States.ServerState(r.Cube.ModelLoaded ? RemotePcStates.StateIdle : RemotePcStates.StateFall, r.HpCur, r.HpMax);
        r.Cube.Set(cubeMode, craftMode, item, false);
        RefreshWeapons(r);
        return true;
    }

    /// <summary>ResponseCube mode 0 for another pc (scenestategame.cpp:9885-9899): its craft's SetMode, only for a pc in the cube mode
    /// with a craft. False when no pc took it.</summary>
    public bool SetCraftModeAnswer(int objectId, int craftMode)
    {
        if (!TakeUser(objectId, out var r) || !r.Cube.InCubeMode || r.Cube.Current == null) return false;
        r.Cube.SetCraftMode(craftMode);
        return true;
    }

    /// <summary>ResponseCube mode 1 for another pc (:9901-9915): its craft's SetCurrentItem. False when no pc took it.</summary>
    public bool SetCraftItemAnswer(int objectId, Ms2.Net.Packets.CubeItemInfo item)
    {
        if (!TakeUser(objectId, out var r) || !r.Cube.InCubeMode || r.Cube.Current == null) return false;
        r.Cube.SetCraftItem(item);
        return true;
    }

    /// <summary>
    /// OnResponseCube's held-item modes for another pc (scenestategame.cpp:10145-10190): 0x11 holds the item when the cube
    /// has its weapon, 0x12 lets it go (<see cref="Ms2.Ui.HeldItem.ResponseCube"/>); errors are the local pc's notice only.
    /// False when no pc took it. The held item's model follows through HeldItem.Changed (<see cref="Redress"/>).
    /// </summary>
    public bool ResponseCube(Ms2.Net.Packets.ResponseCubeHeldItem m, Func<int, bool> cubeHasWeapon)
    {
        if (m == null || !TakeUser(m.Id, out var r)) return false;
        return r.Held.ResponseCube(m, r.ObjectId, cubeHasWeapon, ItemExists?.Invoke(m.ItemId) ?? true);
    }

    /// <summary>InteractObject mode 15 for another pc (scenestategame.cpp:6482-6490): FindPCById, then
    /// PC::FUN_14165f1f0(weaponId, 1), which holds the item when it can be made (pc.cpp:3436-3447). False when no pc took it.
    /// The held item's model follows through HeldItem.Changed (<see cref="Redress"/>).</summary>
    public bool HoldWeapon(int objectId, int weaponId) =>
        TakeUser(objectId, out var r) && r.Held.Hold(weaponId, ItemExists?.Invoke(weaponId) ?? true);

    /// <summary>Another pc's craft mode and craft item id (-1 and 0 without a craft).</summary>
    public (int Mode, int ItemId) CraftOf(int objectId) =>
        users.TryGetValue(objectId, out var r) && r.Cube.Current is { } c ? (c.Mode, c.Item?.ItemId ?? 0) : (-1, 0);

    /// <summary>Another pc's cube mode (0 = none, also without the pc), held item id (0 = none), whether its craft is made
    /// and its state id.</summary>
    public (int CubeMode, int HeldItem, bool Craft, int State) CubeStateOf(int objectId) =>
        users.TryGetValue(objectId, out var r) ? (r.Cube.CubeMode, r.Held.ItemId, r.Cube.Current != null, r.Pc.States.Cur) : (0, 0, false, 0);

    /// <summary>PremiumClub mode 0 for another player (PC::FUN_141662d60 sets m_n1190): false when no such player is shown.</summary>
    public bool SetPremiumTime(int objectId, long endTime)
    {
        if (!TakeUser(objectId, out var r)) return false;
        r.PremiumTime = endTime;
        // PC::FUN_141662d60 (pc.cpp:2195-2199): FUN_1411e7680 sets m_58, and the update loop tags each VIP item again
        // (equipment.cpp:2967-2975: FUN_1411e46b0 or FUN_1411e4b30, m_48 rebuilds the model)
        if (r.ItemUse != null) { r.ItemUse.PremiumTime = endTime; ItemUseChanged(r); }
        return true;
    }

    /// <summary>SetPcBang (0xB5 / GMS2 0xB7) for another player (PC::FUN_141658ed0, scenestategame.cpp:7952): false when no such player is shown.</summary>
    public bool SetPcBangGrade(int objectId, byte grade)
    {
        if (!TakeUser(objectId, out var r)) return false;
        r.PcBangGrade = grade;
        // PC::FUN_141658ed0 (pc.cpp:1813-1817): FUN_1411e7610 sets m_4c and m_54, the update loop tags each PC bang item again
        // (equipment.cpp:2958-2966) and the worn abilities are summed again
        if (r.ItemUse != null) { r.ItemUse.PcBangGrade = grade; ItemUseChanged(r); }
        return true;
    }

    /// <summary>A CanUseItem input of the PC changed: its worn abilities are summed again and the body redrawn (only the slots
    /// whose drawn item changed are rebuilt, <see cref="EquipApplier.Reapply"/>).</summary>
    void ItemUseChanged(Remote r)
    {
        r.WornAbilities = null;
        if (r.Visual != null && GodotObject.IsInstanceValid(r.Visual)) Redress(r);
    }

    /// <summary>The items each other player wears in a slot, the outfit's before the gear's (the scripted live run's log).</summary>
    public IEnumerable<(int Object, Ms2.Net.Packets.EquipItem Item)> WornInSlot(Ms2.Net.Packets.EquipSlot slot) =>
        users.SelectMany(u => u.Value.Outfit2.Concat(u.Value.Equips).Where(e => e.Slot == slot).Select(e => (u.Key, e)));

    /// <summary>The other players shown now (the own PC is not among them).</summary>
    public IEnumerable<Pc> Pcs => users.Values.Select(PcOf);

    /// <summary><see cref="Pcs"/> as a struct walk with no iterator, for the callers that ask every frame.</summary>
    public PcWalk PcsNow => new(this);

    static Pc PcOf(Remote r) => new(r.ObjectId, r.CharacterId, r.Name ?? "", r.Picture, r.Root, r.Anchor, r.Gems,
        r.PremiumTime, r.PcBangGrade, r.WeddingState);

    /// <summary>A foreach over the shown players without an allocation; the default one walks none.</summary>
    public readonly struct PcWalk
    {
        readonly RemoteLayer layer;
        internal PcWalk(RemoteLayer layer) => this.layer = layer;
        public Enumerator GetEnumerator() => new(layer);

        public struct Enumerator
        {
            Dictionary<int, Remote>.ValueCollection.Enumerator e;
            readonly bool any;
            internal Enumerator(RemoteLayer layer)
            {
                any = layer != null;
                e = any ? layer.users.Values.GetEnumerator() : default;
            }
            public bool MoveNext() => any && e.MoveNext();
            public Pc Current => PcOf(e.Current);
        }
    }

    /// <summary>The look of the other player of that character id now on the field (the worn items the layer shows), or null: the
    /// dungeon closing photo's copy of it (PCs found by WorldService::FUN_141bd1530, uidungeonclosingphotodialog.cpp:419).</summary>
    public CharacterLook LookOfCharacter(long characterId)
    {
        TakeHeldByCharacter(characterId);     // the photo dialog's open: a held player is dressed for it
        foreach (var r in users.Values)
            if (r.CharacterId == characterId)
                return new CharacterLook(r.CharacterId, r.Name ?? "", r.Gender, r.Job, LookOf(r).ToList(), r.Skin);
        return null;
    }

    /// <summary>CSceneStateGame::OnUserSkinColor (@0x141717340, scenestategame.cpp:3239-3258) for another player on the field.</summary>
    public bool SetSkinColor(int objectId, Ms2.Net.Packets.SkinColor skin)
    {
        if (!TakeUser(objectId, out var r)) return false;
        r.Skin = skin;
        r.Baked?.Unbake();
        return r.Visual != null && GodotObject.IsInstanceValid(r.Visual) && equip.SetSkinColor(r.Visual, skin.Primary, skin.Secondary);
    }

    readonly NxController.FaceGrids faceGrids;   // the field's, shared with the player's controller

    /// <summary>The npc layer's talk test (UITalkManager::GetTalking) and the local player's client position, for the talk look.</summary>
    public Func<bool> NpcTalking { set => npcs.Talking = value; }
    public Func<System.Numerics.Vector3?> OwnPosition { set => npcs.OwnPosition = value; }
    public Func<System.Numerics.Vector3?> PortalSummonTarget { set => npcs.PortalSummonTarget = value; }

    public RemoteLayer(Field field, ModelBuilder mb, long selfCharacterId)
    {
        Name = "RemoteLayer";
        selfCharacter = selfCharacterId;
        field.AddChild(this);
        faceGrids = field.FaceGrids;
        bushes = field.Bushes;
        builder = mb;
        // the field build searched map textures only; the character bodies need the character pack's own textures too
        if (!mb.TextureArchives.Contains(ModelBuilder.ModelArchive)) mb.TextureArchives = mb.TextureArchives.Prepend(ModelBuilder.ModelArchive).ToArray();
        var packs = this.packs = field.Packs;
        Gms2Data = Ms2.Ui.LobbyFeatures.RegionOf(packs) == 2;
        equip = new EquipApplier(packs, mb) { Palettes = new Look.ColorPalettes(packs), EnchantGlow = true, OwnerKind = Ms2.Audio.SoundMusicEffectState.CasterOtherPc };
        HookGearPrep();
        if (Settings.BakedRemoteAnimation) AddChild(bakes = new RemoteBakes(packs, mb));
        var table = Ms2Godot.World.FieldContents.Npcs(packs);   // the string language, as every npc table user asks (NpcTable.For)
        Tracker.NpcLayoutOf = id => { var r = table.Find(id); return r == null ? default : new NpcLayout(r.IsBoss, r.HasDamagedHpBarTag); };
        npcs = new NpcLayer(packs, mb, table, this)
        {
            TargetBar = TargetBar,
            BuffHidden = id => npcBuffs.TryGetValue(id, out var b) && b.IsHidden,
            BuffAlpha = id => npcBuffs.TryGetValue(id, out var b) ? b.ComputeAlphaBlending() : 1f,
            BuffStunned = id => npcBuffs.TryGetValue(id, out var b) && b.IsStunned,
            SpawnAnimation = id => field.SpawnPoints?.Find(id),
            QuestMasks = () => LiveSession.Instance?.NpcQuestMasks,
            PetOwnerState = id => LiveSession.Instance?.PetOwnerState(id) ?? (false, false),
            PetOptionHides = (owner, reasons) => LiveSession.Instance?.PetOptionHides(owner, reasons) ?? reasons,
            PetReviveSend = id => LiveSession.Instance?.SendPetRevive(id),
            PetItemPickFrame = (pet, owner) => LiveSession.Instance?.PetItemPickFrame(pet, owner),
            CameraEye = () => IsInsideTree() && GetViewport().GetCamera3D() is { } cam ? cam.GlobalPosition : null,
            CameraTarget = () => IsInstanceValid(field) ? field.CameraTarget : null,
            // CNpc::AttachOwnerEffect: FindPCById (the own pc's visual or another player's), kept in the region skill node
            FindPc = id => id == 0 ? null : id == Tracker.SelfObjectId ? LiveSession.Instance?.OwnPlayer?.Visual
                : users.TryGetValue(id, out var r) ? r.Visual : null,
            SpawnKept = (fx, pc, kind) => SpawnKeptEffect(fx, pc, kind),
            // CNpc::MakeDeadPhysXActor's scene gravity (m_pScene->getGravity); no physics scene, no body
            SceneGravity = () => field.Vibrates?.Gravity,
            StopKept = StopKeptEffect,
            InsertOn = (fx, actor, kind) => ReleaseKeptEffect(SpawnKeptEffect(fx, actor, kind)),
            RideNodeOf = RideNodeOf,
            ActorPosOf = ActorPosOf,
            SelfObjectId = () => Tracker.SelfObjectId,
            CastKeySink = this,
            GateOf = () => field.GetNodeOrNull<World.FieldContents>(FieldContentsPath)?.Animations,
            // in a live session an npc no prep had (a summon, a script's spawn) waits for its model's workers, not the frame
            BodiesOnWorkers = () => LiveSession.Active,
        };
        npcTable = table;
        var effectTable = EffectTable.For(packs);
        combat = new CombatLayer(packs, mb, effectTable, this) { Lease = field.ModelLease };
        npcs.Combat = combat;
        npcs.Preload = field.EffectPreloader;
        npcs.Optimizer = Optimizer;
        Optimizer.SuppressedChanged = on => PlayerHide.SetSuppressed(on);   // AddSuppressor / RemoveSuppressor -> SetSuppressed
        optimizerEnabled = () => Optimizer.Enabled;
        remoteMagics.UpdateEnabled = npcMagics.UpdateEnabled = optimizerEnabled;
        remoteMagics.OwnerHidden = ownerHiddenCheck ??= OptimalHidden;   // only another PC is ever hidden (COptimizer::FUN_14161ce60)
        remoteMagics.IgnoresOptimize = effectTable.HasIgnoreOptimize;
        npcs.BossTargeted = field.BossTargeted;   // CBossTargetCamera::FUN_140a38550 from CNpc
        field.ObjectPosition = npcs.ClientPosition;
        // the models of the npcs the field can spawn, built under the loading screen (it comes up before the field is built);
        // a layer made in play preps none: its spawns build their own, as after the loading screen
        if (NpcBakes.Covered()) npcs.PrepareModels(field.EffectPreloader?.Npcs);
        field.AddChild(tags = new LiveNameTags(packs)
        {
            InParty = id => LiveSession.Instance?.Party is { } p && p.PartyId != 0 && p.Find(id) != null,
            FieldSymbol = () => LiveSession.Instance?.FieldProperties.UserTagSymbol,
            ProxyTrophy = id => ProxyTrophy?.Invoke(id),
            BestEnchant = (worn, table) => LiveSession.Instance?.BestEnchant(worn, table),
            Hostile = PcHostileToOwn,
            PetItemGrade = id => id == Tracker.SelfObjectId ? LiveSession.Instance?.Me?.Pet?.Rarity
                : users.TryGetValue(id, out var u) ? u.PetItem?.Rarity : null,
            PcHidden = (id, buffHidden) => users.TryGetValue(id, out var u) && u.Pc is { } pc
                ? Ms2.Ui.Hud.PcNameTagRules.Hidden(pc.States.Cur, pc.States.Dead, pc.BarCulled, buffHidden) : buffHidden,
            SurvivalKind = SurvivalKind,
            PcSight = id => users.TryGetValue(id, out var u) && u.Pc is { } pc ? (pc.States.Cur, pc.HasHideReason(Ms2.Ui.FieldSightBand.HideReason)) : default,
        });
        npcs.Tags = tags;
        field.AddChild(bars = new LiveHpBars(packs)
        {
            // FUN_1419923f0 re-reads the party per frame for a player's bar; the same lookup the client's IsMemberByCharId does
            InParty = id => LiveSession.Instance?.Party is { PartyId: not 0 } p && p.Find(id) != null,
            Hostile = PcHostileToOwn,
            HasPvpPoint = id => users.TryGetValue(id, out var u) && u.Pvp.HasPoint,
            BuffHidden = id => users.TryGetValue(id, out var u) && (u.Buffs?.IsHidden ?? false),
            Culled = id => users.TryGetValue(id, out var u) && u.Pc is { BarCulled: true },
            Observer = id => users.TryGetValue(id, out var u) && u.Pc is { } pc && pc.States.Cur == Ms2.Ui.FieldSightBand.StateObserver,
            SurvivalKind = SurvivalKind,
            AnyHidden = id => users.TryGetValue(id, out var u) && u.Pc is { IsHidden: true },
            RideeHidden = id => users.TryGetValue(id, out var u) && u.Ridee is { BodyShown: false },
            NpcCulled = npcs.IsHidden,
            NpcBuffHidden = id => npcBuffs.TryGetValue(id, out var b) && b.IsHidden,
        });
        npcs.Bars = bars;
        // UIBuffBalloon (0x4ea4): each actor's balloon, asked for by its buff list (PC::vfunc_84, CNpc::vfunc_84)
        field.AddChild(balloons = new LiveBuffBalloons(packs)
        {
            Resolve = BalloonTarget,
            SelfObjectId = () => Tracker.SelfObjectId,
            Feed = () => Hud,
            Viewer = () => LiveSession.Instance?.OwnPlayer,
        });
        if (balloons.Controller is { } balloonCtl) balloonCtl.CameraReady = OwnPcInField;
        // UIShieldBar (0x4f77): a player's shield gauge, asked for by its buff list (MyPC::vfunc_81, PC::vfunc_81)
        field.AddChild(shields = new LiveShieldBars(packs)
        {
            Resolve = ShieldTarget,
            SelfObjectId = () => Tracker.SelfObjectId,
            Feed = () => Hud,
            Viewer = () => LiveSession.Instance?.OwnPlayer,
            InParty = id => LiveSession.Instance?.Party is { PartyId: not 0 } p && p.Find(id) != null,
        });
        // UITamingBar (0x4f3b): the taming gauge of a field pet the local player tames (CPet::SetKind, SyncPetTamingPoint)
        field.AddChild(tamings = new LiveTamingBars(packs)
        {
            Resolve = TamingTarget,
            SelfObjectId = () => Tracker.SelfObjectId,
            Viewer = () => LiveSession.Instance?.OwnPlayer,
            MaxNotice = TamingMaxNotice,
            Retag = npcs.RetagPet,
            SpawnEffect = (name, node) => SpawnKeptEffect(name, node, Ms2.Ui.Hud.TamingBarController.EffectKind),
            StopEffect = StopKeptEffect,
        });
        // UIMasteryObjectMark (0x4f3a): the tooltip over each gathering node near the player
        field.AddChild(new LiveMasteryMarks(packs));
        // UIBanner (0x4e30): the micro game banner over a player in StateBanner (PC::vfunc_87, PCBase::FUN_1416700b0)
        field.AddChild(banners = new LiveBanners(packs)
        {
            Resolve = BannerTarget,
            SelfObjectId = () => Tracker.SelfObjectId,
            Feed = () => Hud,
            Viewer = () => LiveSession.Instance?.OwnPlayer,
        });
        if (banners.Controller is { } bannerCtl) bannerCtl.CameraReady = OwnPcInField;
        // GameObjectController::GetGravity: the field's scene gravity, as the field gives the local player
        // STILL-OPEN: a field without the local player (none in a live field) falls back to the default scene gravity
        gravity = field.GetNodeOrNull<Player>("Player")?.Gravity ?? MoveConfig.SceneGravity;
        field.SceneGravitySet = SetGravity;
    }

    static Vector3 G(System.Numerics.Vector3 p) => new(p.X, p.Z, -p.Y);

    /// <summary>The field's scene gravity changed (a field property of kind 1): the PCs and mounts here and the ones made later
    /// read it, as every controller reads the one NxScene's gravity.</summary>
    void SetGravity(float g)
    {
        gravity = g;
        foreach (var r in users.Values)
        {
            r.Pc.Gravity = g;
            if (r.Ridee != null) r.Ridee.Gravity = g;
        }
    }

    /// <summary>A damage number to show (UIDamageText::FUN_141911e90): the number, the npc hit (null when the target is
    /// not an npc) and the other player hit (null when the target is not one).</summary>
    public Action<Ms2.Ui.Hud.DamageNumber, World.FieldNpcs.Placed, Ui.DamageTarget> Numbered;
    /// <summary>A PC's battle stance changed (OnUserBattle -> PC::vfunc_66, after SetEmotion's change guard).</summary>
    public Action<int, int> BattleStanceChanged;

    /// <summary>The HUD's target HP bar (UIUpperHpBar, 0x4e3d), null when there is none.</summary>
    public Func<Ms2.Ui.Hud.UpperHpBarController> TargetBarOf;
    /// <summary>The HUD's npc duel bar (UINpcDuelHPBarDialog, 0x4f62), null when there is none.</summary>
    public Func<Ms2.Ui.Skills.IDuelBuffPanel> DuelBarOf;
    /// <summary>The HUD's kill counter (UIKillCount, 0x4e51), null when there is none.</summary>
    public Func<Ms2.Ui.Hud.KillCountController> KillCountOf;
    /// <summary>MyPC::vfunc_112's first part (@0x1415231f0, mypc.cpp:4913-4918): a damage record took HP from the own PC.</summary>
    public Action OwnDamaged;
    /// <summary>The own PC's level (PC::vfunc_78, m_nLevelDDC, pc.cpp:1641).</summary>
    public Func<int> OwnLevel;

    /// <summary>The target HP bar with g_upperTargetId set: the ServerEnter object id (OnServerEnter, scenestategame.cpp:2071).</summary>
    Ms2.Ui.Hud.UpperHpBarController TargetBar()
    {
        var bar = TargetBarOf?.Invoke();
        if (bar != null) bar.LocalTargetId = Tracker.SelfObjectId;
        return bar;
    }

    /// <summary>Another PC as the target bar reads it (PC / PCBase): the name (PC::vfunc_77), the level (vfunc_79), the sub job
    /// (its job name and job code), the HP stat and death. The name is PC::vfunc_77's (<see cref="TargetNameOf"/>), kept on a ride on and off too.</summary>
    void SyncTargetBar(Remote r)
    {
        if (TargetBar()?.Tracked(r.ObjectId) is not { } a) return;
        a.IsPc = true; a.IsNpc = false; a.NameOfMount = r.Ridee?.Mount?.Data is { ShowRideeNameTag: true }; a.Name = TargetNameOf(r.Name, r.Ridee?.Mount?.Data, Ms2.Ui.GameTables.Shared(packs, Ms2Godot.GameOptions.StringLanguage)); a.Level = r.Level; a.SubJob = r.Job;
        a.Hp = r.HpCur; a.MaxHp = r.HpMax; a.PrevHp = r.HpPrev;
        a.Dead = r.Pc?.States.Dead ?? false;
    }

    /// <summary>PC::vfunc_77 (pc.cpp:1527-1535): the mount's name (string table 0x31 of its id) while the PC rides a row with
    /// showRideeNameTag, else the PC's own name.</summary>
    internal static string TargetNameOf(string own, Movement.RideData ride, Ms2.Ui.GameTables tables) =>
        ride is { ShowRideeNameTag: true } ? tables.StringTableText(0x31, ride.Id) : own ?? "";

    /// <summary>The PC's battle stance (vfunc_65, m_unk_160); false for an object not shown.</summary>
    public bool InBattle(int objectId) => users.TryGetValue(objectId, out var r) && r.InBattle;
    readonly List<Ms2.Ui.Hud.DamageNumber> numbers = new();
    Func<int, int> pcMask;
    Func<int, bool> isObject;
    /// <summary>The skill attacks' damage blocks (read on the first hit).</summary>
    Ms2.Ui.Skills.SkillDamageTable skillDamage;
    /// <summary>The attack's damage block by skill, level, motion and attack (CDamageRecord::GetAttackData then m_damage),
    /// which NpcHitSound.RecordAttack takes; made on the first hit, null when the attack has none.</summary>
    Func<int, int, int, int, Ms2.Ui.Skills.SkillAttackDamage> attackOf;
    /// <summary><see cref="HasSkillLevel"/> as a delegate, made on the first hit.</summary>
    Func<int, int, bool> hasLevel;
    /// <summary>CDamageRecord::Init's test (skillrecord.cpp:465): the skill table has the skill's level.</summary>
    bool HasSkillLevel(int skill, int level) => SkillDamage?.HasLevel(skill, level) ?? false;

    /// <summary>The skill and level of a region skill object of the field by its id (OnRegionSkill mode 0); null for none.</summary>
    public Func<int, (int Skill, short Level)?> RegionSkillOf;
    /// <summary>A region skill object leaves the field (OnRegionSkill mode 1), run when the drain reaches its
    /// <see cref="RegionSkillRemovedEvent"/>: the damage queued before it has taken the object's skill and level by then.</summary>
    public Action<int> RegionSkillRemoved;

    Ms2.Ui.Skills.SkillDamageTable SkillDamage => skillDamage ??= Ms2.Ui.GameTables.Shared(packs, Ms2Godot.GameOptions.StringLanguage).SkillDamage;
    Ms2.Ui.Skills.SkillDataTable skillRows;
    /// <summary>Table/glideData.xml (or the per-skill rows), read once per pack set: StateGlide's rows of the other PCs.</summary>
    Ms2.Ui.Skills.GlideDataTable Glides => glides ??= Ms2.Ui.Skills.GlideDataTable.Shared(packs);
    Ms2.Ui.Skills.GlideDataTable glides;
    /// <summary>The field's bounds top (field z), the glide height limit's FUN_1417ca000.</summary>
    public Func<float> FieldBoundsMaxZ = () => float.MaxValue;
    /// <summary>WorldService's world box (field axes x, y, z up): the local player's <see cref="Player.BoundsMin"/> /
    /// <see cref="Player.BoundsMax"/>, which the field grows from its MS2Bounding entities. Every shown PC and ridee moves
    /// in it (<see cref="RemotePc.WorldBox"/>); null (or a null result, no local player): an open box.</summary>
    public Func<(Vector3 Min, Vector3 Max)?> FieldWorldBox;
    static readonly (Vector3 Min, Vector3 Max) OpenBox = (new Vector3(-float.MaxValue, -float.MaxValue, -float.MaxValue),
        new Vector3(float.MaxValue, float.MaxValue, float.MaxValue));
    (Vector3 Min, Vector3 Max) WorldBoxNow() => FieldWorldBox?.Invoke() ?? OpenBox;
    /// <summary>The skill rows (SkillDataTableCli), kept after the first read: the per-hit super armor reads them with no
    /// allocation (GameTables.Shared makes its factory closure on every call).</summary>
    Ms2.Ui.Skills.SkillDataTable SkillRows => skillRows ??= Ms2.Ui.GameTables.Shared(packs, Ms2Godot.GameOptions.StringLanguage).Skills.Skills;
    static readonly Ms2.Formats.Options.GameOption.Battle defaultBattle = new();
    /// <summary>CDamageRecord::GetAttackData then m_damage (<see cref="Ms2.Ui.Skills.SkillDamageTable.Get"/>); null when none.</summary>
    public Ms2.Ui.Skills.SkillAttackDamage AttackDamage(int skillId, int level, int motion, int attack) =>
        SkillDamage.Get(skillId, level, motion, attack);
    /// <summary>CDamageRecord::GetAttackData's attack (SkillLevelData's motion's attack); null when none. Its
    /// <see cref="Ms2.Ui.Skills.SkillAttackData.ArrowRecord"/> is FUN_14175acc0's test.</summary>
    public Ms2.Ui.Skills.SkillAttackData AttackData(int skillId, int level, int motion, int attack)
    {
        var motions = Ms2.Ui.GameTables.Shared(packs, Ms2Godot.GameOptions.StringLanguage).Skills.GetSkillData((uint)skillId)?.GetLevelData(level)?.Motions;
        var m = motions != null && (uint)motion < (uint)motions.Count ? motions[motion] : null;
        return m != null && (uint)attack < (uint)m.Attacks.Count ? m.Attacks[attack] : null;
    }

    readonly Ms2.Ui.Skills.StateHitData remoteHitData = new();
    int hitMapId = -1, hitMapType;

    /// <summary>The current field's map type (CFieldData), read once per field.</summary>
    int HitMapType()
    {
        int id = LiveSession.Instance?.FieldId ?? 0;
        if (id != hitMapId)
        {
            hitMapId = id;
            hitMapType = FieldData.FindById(packs, id)?.MapType ?? 0;
        }
        return hitMapType;
    }

    /// <summary>
    /// AdditionalCliList::GetSuperArmor @0x140970b30 (additionalcli_2.cpp:599-612) of another PC: in StateSkill (0x10) the larger
    /// of its cast record's skill armor (CSkillRecord::GetSuperArmor, skillrecord.cpp:410-415: the row's stateAttr armor that
    /// counts in the field) and its buffs' (<see cref="Ms2.Ui.Skills.AdditionalBuffList.SuperArmor"/>); the buffs' alone in
    /// any other state, a riding PC's included (its skill state is the ridee's).
    /// </summary>
    uint SuperArmorOf(Remote r, bool mapType9)
    {
        uint cast = 0;
        if (r.Pc.ClientStateId == RemotePcStates.StateSkill && r.Pc.States.SkillId != 0)
            cast = SkillRows.GetSkillData((uint)r.Pc.States.SkillId)?.CastSuperArmor(mapType9) ?? 0;
        return Ms2.Ui.Skills.HitReaction.SuperArmor(r.Pc.ClientStateId, cast, r.Buffs.SuperArmor(mapType9));
    }

    /// <summary>
    /// OnSkillDamage mode 1 (FUN_14171cdf0, scenestategame.cpp:5607), mode 5 (OnRegionSkillDamage, :7766-7821) and mode 6
    /// (OnSplashDamage, :5730-5753) for the records on the other PCs shown here: PC::vfunc_33 (@0x141652080, pc.cpp:885) and
    /// PC::vfunc_35 (@0x141652e20, pc.cpp:1010-1088) run for every PC, so each record on one is built and taken as the own
    /// one's (<see cref="Ms2.Ui.Skills.OwnHitRecords.TryRecord"/>, <see cref="Ms2.Ui.Skills.OwnHitRecords.React"/>: the
    /// record's position and direction, the hit facing, the owner's pose, the ground of a map type of 9 or 3), then StateHit
    /// with the data (vfunc_59(0xd, data, 0, duration > 0), pc.cpp:943, :1059) or StateIdle (pc.cpp:946-950). The record
    /// needs the attack (CDamageRecord::Init; CSplashDamageRecord::Init, skillrecord.cpp:677-694; a mode 5 record also its
    /// region skill object): a record that fails ends the handler for the packet's other targets (:5745, :7788). HasDamage
    /// does not gate it, nor a splash's hit count; a cast record with no hits never reaches vfunc_33 (CMagicService::
    /// FUN_14146b440 returns on an empty m_arrB0, magicdata.cpp:2738; <see cref="Ms2.Ui.Skills.HitRecordGate.Runs"/>).
    /// Both reactions read the PC's own state the same way: its super armor (<see cref="SuperArmorOf"/>), its invincible time
    /// (PC::FUN_140976c10, m_n1058: <see cref="RemoteInvincible"/>) and its equipment's push resistance
    /// (CEquipment::FUN_1411e0f90, equipment.cpp:705-718: the special ability 0x27 total of its worn items, buffs and hot times).
    /// The magic service hands every record over at the packet (<see cref="Ms2.Ui.Skills.HitRecordGate"/>: FUN_14146b440's
    /// callers pass bTracked 1, FUN_14146bc80 has no wait). The record's invoke effects and hit sound (pc.cpp:891-893, :955,
    /// :1016, :1079) play in the packet's target loop (PlayHitInvokeEffects, PlayRecordSounds); the colour flash here
    /// (<see cref="Ms2.Ui.Skills.PcHitFeedback"/>). An npc target's part anchor (property tag 0x1d, :7804-7817) only moves an
    /// npc's record, which no PC reaction reads; but a mode 5 target npc with that tag and no anchors ends the packet there
    /// (:7802-7803), so the targets after it get no record (<see cref="RecordsReached"/>).
    /// </summary>
    void ReactToHits(SkillDamage d)
    {
        int reached = RecordsReached(d);
        for (int i = 0; i < reached; i++)
        {
            var t = d.Targets[i];
            if (!users.TryGetValue(t.TargetId, out var r) || r.Pc == null) continue;
            if (d.Mode == 3) { ReactToDot(d, t, r); continue; }
            if (!Ms2.Ui.Skills.OwnHitRecords.TryRecord(d, t, this, out var record)) return;
            if (!Ms2.Ui.Skills.HitRecordGate.Runs(d.Mode, t.Hits.Length)) continue;
            int mapType = HitMapType();
            bool ground = mapType is 9 or 3;
            uint armor = SuperArmorOf(r, mapType == 9);
            remoteHitData.Clear();
            long total = Ms2.Ui.Skills.OwnHitRecords.Total(t);
            bool flashes = Ms2.Ui.Skills.PcHitFeedback.Flashes(record.Attack, total, r.Pc.ClientStateId, ground);   // the state before the change
            if (Ms2.Ui.Skills.PcHitFeedback.GrabPush(record.Attack, r.Pc.ClientStateId, ground))
                r.GrabPushRecord = Ms2.Ui.Skills.CombatVoice.RecordKey.Of(d);
            var change = Ms2.Ui.Skills.OwnHitRecords.React(record, total, r.Pc, this, armor,
                r.Invincible.Blink.Active, ground, AbilityTotal(r, 0x27), remoteHitData, out string grabNode);
            if (change == Ms2.Ui.Skills.HitReaction.Change.Hit) r.Pc.EnterHit(remoteHitData, remoteHitData.Duration > 0f);
            else if (change == Ms2.Ui.Skills.HitReaction.Change.Idle) r.Pc.ReactIdle();
            else if (change == Ms2.Ui.Skills.HitReaction.Change.Grab) r.Pc.States.Grab(record.OwnerId, grabNode);
            else if (total < 0) r.Pc.States.Hurt();   // pState->vfunc_6() on the state kept (pc.cpp:952, :1075)
            if (flashes) r.Pc.HitFlash();   // AddColorBoost(0.7, 0.1, 0.1), pc.cpp:953-954, :1074-1075
        }
    }

    /// <summary>How many of the packet's targets get their record before the handler ends: all, but for a mode 5 packet
    /// the ones before a target npc with property tag 0x1d and no collision anchors (<see cref="Ms2.Ui.Skills.HitRecordGate.Reached"/>,
    /// <see cref="NpcLayer.CollisionAnchors"/>). The own PC's reaction (LiveSession.ReactToHits) reads it too.</summary>
    internal int RecordsReached(SkillDamage d) =>
        Ms2.Ui.Skills.HitRecordGate.Reached(d, hitAnchors ??= npcs.CollisionAnchors, anchorScratch);

    /// <summary>
    /// PC::vfunc_34 (@0x1416529f0, pc.cpp:968-989) on another PC: a dot with no super armor, a state that takes hits and the
    /// PC's own buff of the packet's key with a hitImmuneBreak above 0 enters StateHit with no data; every dot flashes,
    /// here by its share of the max hp (<see cref="Ms2.Ui.Skills.PcHitFeedback.DotFlashStrength"/>).
    /// </summary>
    void ReactToDot(SkillDamage d, HitTarget t, Remote r)
    {
        long total = Ms2.Ui.Skills.OwnHitRecords.Total(t);
        uint armor = SuperArmorOf(r, HitMapType() == 9);
        int hib = Ms2.Ui.Skills.HitReaction.DotHitImmuneBreak(r.Buffs.Find(d.BuffId));
        if (Ms2.Ui.Skills.HitReaction.DotEntersHit(total, armor, r.Pc.StateTakesHits, hib)) r.Pc.EnterHit(null, false);
        r.Pc.HitFlash(Ms2.Ui.Skills.PcHitFeedback.DotFlashStrength(total, r.HpMax));
    }

    /// <summary>
    /// PCBase::FUN_141671c20's vfunc_111 per hit, or OnSplashDamageRecord's for a region or splash record (modes 5 and 6,
    /// the region skill objects' <see cref="RegionSkillOf"/>), (<see cref="Ms2.Ui.Hud.DamageNumbers.Records"/>) through UIDamageText's
    /// show test (FUN_141913bd0) with the battle options; the party mask is IsMemberByCharId on a player's character.
    /// A player or npc target outside the field's sight range gives none (pcbase.cpp:3930; CNpc::vfunc_33 runs the same
    /// FUN_141671c20); the local player is never outside.
    /// </summary>
    void ShowNumbers(SkillDamage d)
    {
        numbers.Clear();
        pcMask ??= PcMask;
        isObject ??= Tracker.HasObject;
        UpdateMagicPlayerPos();
        targetPosition ??= TargetPosition;
        Ms2.Ui.Hud.DamageNumbers.Records(d, numbers, isObject, SkillDamage, targetPosition, MagicSight(), RegionSkillOf, damageHitPoints,
            hitAnchors ??= npcs.CollisionAnchors, anchorScratch);
        var o = GameOptions.Current?.BattleOption ?? defaultBattle;
        var actors = DamageActorsOf();
        foreach (var n in numbers)
            if (Ms2.Ui.Hud.DamageNumbers.Shows(o, n.Grade, n.TargetId, n.CasterId, Tracker.SelfObjectId, pcMask, actors))
                Numbered(n, npcs.Placed(n.TargetId), users.TryGetValue(n.TargetId, out var r) ? r.Damage : null);
    }

    /// <summary>A record's hit effects, then its numbers (they show at its tag 0x11 npcs' aimed points); <paramref name="late"/>
    /// frames after it came (<see cref="PickCarry{T}"/>): the objects then are filled again.</summary>
    void RunDamageHits((SkillDamage D, bool Filled, ulong Played) r, int late)
    {
        if (HitLatencyTrace.On && r.D.OwnerId == Tracker.SelfObjectId) HitLatencyTrace.Row($"spark late{late}", r.D.CastUid, r.D.AttackPoint, r.D.Targets.Count);
        OnDamageHitEffects(r.D, r.Filled && late == 0, r.Played);
        if (Numbered != null) ShowNumbers(r.D);
    }

    PickCarry<(SkillDamage D, bool Filled, ulong Played)> damageCarry;
    Action<(SkillDamage D, bool Filled, ulong Played), int> runDamageHits;

    /// <summary>The aimed hit points of the last mode 1 packet's tag 0x11 npcs, client space (<see cref="OnDamageHitEffects"/>).</summary>
    readonly Dictionary<int, System.Numerics.Vector3> damageHitPoints = new();

    Func<int, System.Numerics.Vector3?> targetPosition;
    Func<int, Ms2.Ui.Skills.AdditionalBuffList> buffsOf;

    Ms2.Ui.Hud.DamageActors damageActors;

    /// <summary>What the show test asks of a pet or an npc caster and a dead npc target (cached delegates, no per-hit allocation).</summary>
    public Ms2.Ui.Hud.DamageActors DamageActorsOf() => damageActors ??= Ms2.Ui.Hud.DamageActors.ForNpcs(npcs.RowOf, npcs.IsDead, npcs.PetOwnerOrNone);

    /// <summary>A player's or an npc's position in client space (vfunc_18), the local player's too; null for any other id.</summary>
    System.Numerics.Vector3? TargetPosition(int id) =>
        users.TryGetValue(id, out var r) && r.Pc != null ? r.Pc.Position : id == Tracker.SelfObjectId ? magicPlayerPos
        : npcs.ClientPosition(id);

    /// <summary>One number on an actor of the field (CSceneStateGame::FUN_141731190's vfunc_111 call), through the same show
    /// test as a damage record's numbers; false when the id is no npc or player of the field.</summary>
    public bool ShowNumber(Ms2.Ui.Hud.DamageNumber n)
    {
        if (Numbered == null) return false;
        var npc = npcs.Placed(n.TargetId);
        users.TryGetValue(n.TargetId, out var r);
        if (npc == null && r == null) return false;
        pcMask ??= PcMask;
        var o = GameOptions.Current?.BattleOption ?? defaultBattle;
        if (Ms2.Ui.Hud.DamageNumbers.Shows(o, n.Grade, n.TargetId, n.CasterId, Tracker.SelfObjectId, pcMask, DamageActorsOf())) Numbered(n, npc, r?.Damage);
        return true;
    }

    int PcMask(int id) => !users.TryGetValue(id, out var r) ? 0
        : LiveSession.Instance?.Party is { PartyId: not 0 } p && p.Find(r.CharacterId) != null ? 2 : 4;

    /// <summary>
    /// The other players' and the npcs' bodies for an own attack's area pick, in client space (z up): a player's body box is
    /// PC::SetDefaultBoundingBox's (<see cref="Ms2.Ui.Skills.SkillHit.PlayerBody"/>), a riding one's its ridee's
    /// (<see cref="Ms2.Ui.Skills.SkillHit.RideeBody"/>, PCBase::vfunc_26), the npcs' come from
    /// <see cref="NpcLayer.HitCandidates"/>. A player is a pc of its PvP team (PC::vfunc_116, <see cref="Ms2.Ui.Skills.PvpInfo.PcTeam"/>)
    /// and HasPvPPoint with its stat pair's hp, for <see cref="Ms2.Ui.Skills.SkillHit.FilterTarget"/>.
    /// Its party id is the own party's when CPartyManager has it as a member (PC::FUN_141661bc0, pc.cpp:4438), else 0; its
    /// guild name (PC::GetGuildName) is its FieldAddUser's, then the guild packets' (<see cref="SetGuildName"/>); its hp pair
    /// is its stat pair; an npc's buff list is the one its FieldAddNpc made here. These are the range filter's and stat
    /// sort's inputs (SkillHit.Detect).
    /// Its pvp on/off, forceApplyTarget bits and invincible kind are its buff list's
    /// (<see cref="Ms2.Ui.Skills.AdditionalBuffList"/>); its state id is its state machine's current one. Hidden is FilterTarget's
    /// untargetable test (basecollision.cpp:797-805): the buff list's IsHidden, or the hide reason 6 (another bush,
    /// <see cref="UpdateFieldHides"/>) or 7 (outside the sight band).
    /// </summary>
    public void HitCandidates(List<Ms2.Ui.Skills.HitCandidate> into)
    {
        var live = LiveSession.Instance;
        var party = live?.Party;
        foreach (var (id, r) in users)
            if (r.Pc != null) into.Add(PcCandidate(id, r, party, live));
        int from = into.Count;
        npcs.HitCandidates(into);
        // an npc's additional effect list (CNpc's FUN_1416749a0) is held here, made at its FieldAddNpc
        var span = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(into);
        for (int i = from; i < span.Length; i++)
            span[i].Buffs = npcBuffs.GetValueOrDefault(span[i].Id);
    }

    static Ms2.Ui.Skills.HitCandidate PcCandidate(int id, Remote r, PartyBook party, LiveSession live = null)
    {
        var p = r.Pc.Position;
        long partyId = party is { PartyId: not 0 } && party.Find(r.CharacterId) != null ? party.PartyId : 0;
        int team = live != null ? live.PcTeamOf(id, r.Pvp) : r.Pvp.PcTeam;
        return new Ms2.Ui.Skills.HitCandidate { Id = id, Position = p, Body = r.Ridee?.Mount is { Data: { } rd } mount   // PCBase::vfunc_26: the ridee's box, at the ridee and its scale
                ? Ms2.Ui.Skills.SkillHit.RideeBody(rd.Width, rd.Depth, rd.Height, r.Ridee.Position, r.Ridee.RotationZ, mount.BodyScale, r.Ridee.SequenceLift)
                : Ms2.Ui.Skills.SkillHit.PlayerBody(p, r.Pc.RotationZ, r.Pc.BuffRatio, r.Pc.SequenceLift),
            Kind = Ms2.Ui.Skills.HitKind.Pc, Team = team, PvPPoint = r.Pvp.HasPoint, Hp = r.HpCur, HpMax = r.HpMax,
            Buffs = r.Buffs, GuildName = r.GuildName, PartyId = partyId, Survival = live?.GlobalSurvivalKind ?? 0,
            PvpOnOff = r.Buffs.IsPvpOnOff,
            ForceApplyTarget = r.Buffs.ForceApplyTarget,
            Hidden = r.Buffs.IsHidden || r.Pc.HasHideReason(Ms2.Ui.AutoHideZones.HideReason) || r.Pc.HasHideReason(Ms2.Ui.FieldSightBand.HideReason),
            StateId = r.Pc.States.Cur, Invincible = r.Buffs.Invincible, Dead = r.Pc.States.Dead,
            Lift = r.Pc.SequenceLift, Riding = r.Ridee != null, RideeHeight = r.Ridee?.Mount?.Data?.Height ?? 0f };
    }

    /// <summary>Another player of the field as <see cref="HitCandidates"/> has it (WorldService::FUN_141bd1200 finding a PC);
    /// false for any other id.</summary>
    public bool TryPcCandidate(int id, out Ms2.Ui.Skills.HitCandidate c)
    {
        var live = LiveSession.Instance;
        if (users.TryGetValue(id, out var r) && r.Pc != null) { c = PcCandidate(id, r, live?.Party, live); return true; }
        c = default;
        return false;
    }

    /// <summary>The object kind of a remote object id: PCBase 3 for a user (pcbase.cpp:1092), an npc's 5 or 6, a pet's 2 or 4,
    /// else 0.</summary>
    public int ObjectKind(int objectId) =>
        HasUserOrHeld(objectId) ? Ms2.Audio.SoundMusicEffectState.CasterOtherPc : npcs.CasterKind(objectId);

    /// <summary>Whether a remote object id is a hostile NPC (Friendly == 0, not a pet or player).</summary>
    public bool IsHostileOwner(int objectId) =>
        !users.ContainsKey(objectId) && npcs.IsHostileNpc(objectId);

    /// <summary>Whether <paramref name="objectId"/> is a remote PC in the local player's party (or a pet owned by one).</summary>
    public bool IsPartyMember(int objectId)
    {
        if (LiveSession.Instance?.Party is not { PartyId: not 0 } party) return false;
        if (users.TryGetValue(objectId, out var r)) return party.Find(r.CharacterId) != null;
        if (HeldAdd(objectId) is { } held) return party.Find(held.User.CharacterId) != null;
        if (npcs.PetOwnerOrNone(objectId) is int ownerId and > 0)
        {
            if (users.TryGetValue(ownerId, out var owner)) return party.Find(owner.CharacterId) != null;
            if (HeldAdd(ownerId) is { } heldOwner) return party.Find(heldOwner.User.CharacterId) != null;
        }
        return false;
    }

    /// <summary>Opacity group for an effect owned by <paramref name="ownerId"/> with <paramref name="casterKind"/>.</summary>
    public Ms2.Formats.Options.EffectOpacityGroup OpacityGroupOf(int ownerId, int casterKind, bool support = false) =>
        Ms2.Formats.Options.EffectOpacityOptions.Classify(casterKind, IsPartyMember(ownerId), support);

    /// <summary>Re-evaluates opacity groups for all active region skills, kept buffs/casts, and running pet casts when
    /// party membership changes mid-fight (event-driven from <see cref="LiveSession"/>, 0 per-frame work).</summary>
    public void RefreshPartyOpacity()
    {
        RegionFx?.RefreshPartyOpacity(OpacityGroupOf);
        foreach (var (id, e) in npcSkillEffects)
            if (e.Kind == 4)   // CPet::vfunc_58: another player's pet
                e.OpacityGroup = OpacityGroupOf(id, e.Kind, e.Support);
    }

    /// <summary>Whether <paramref name="skillId"/> (at <paramref name="level"/>, or its first level when 0) is a friendly
    /// heal or party buff support skill (<see cref="Ms2.Formats.World.SkillTable.IsSupportSkill"/>).</summary>
    public bool IsSupportSkill(int skillId, int level = 0) =>
        skillId != 0 && (skillMotions ??= Ms2.Formats.World.SkillTable.For(packs)).IsSupportSkill(skillId, level);

    /// <summary>An effect xml played at a point (CombatLayer.PlayEffect), the own cast's motion effect.</summary>
    public void PlayEffect(string effect, Vector3 at, float yawRadians, int casterKind)
        => combat.PlayEffect(effect, at, yawRadians, casterKind);

    /// <summary>The same turned by a full rotation (godot space).</summary>
    public void PlayEffect(string effect, Vector3 at, Basis rotation, int casterKind)
        => combat.PlayEffect(effect, at, rotation, casterKind);

    /// <summary>Feature 0x8e and the server clock, which the layer switch (WornEquips.OutfitShown) reads.</summary>
    public Func<bool> Feature8e = () => false;
    public Func<long> ServerNow = () => 0;
    bool OutfitShown(long start, long end) => Ms2.Net.Packets.WornEquips.OutfitShown(Feature8e(), start, end, ServerNow());
    System.Collections.Generic.IEnumerable<Ms2.Net.Packets.EquipItem> LookOf(Remote r)
    {
        r.CodiShown = OutfitShown(r.CodiStart, r.CodiEnd);
        return Ms2.Net.Packets.WornEquips.Look(r.Equips, r.Outfit2, r.CodiShown, r.GemHidden);
    }

    // The client re-checks the layer period on a timer (CEquipment::FUN_1411ebde0 -> FUN_1411df910) and rebuilds the model
    // when the answer flips. One coarse timer here: armed at the earliest end among the players, tested once a second.
    long codiNext = long.MaxValue;
    float codiClock;
    void ArmCodi()
    {
        long now = ServerNow(), next = long.MaxValue;
        foreach (var r in users.Values) next = Math.Min(next, Ms2.Net.Packets.WornEquips.NextFlip(r.CodiStart, r.CodiEnd, now));
        codiNext = next;
    }
    void CodiTick(float dt)
    {
        codiClock += dt;
        if (codiClock < 1f) return;
        codiClock = 0;
        if (codiNext == long.MaxValue || ServerNow() < codiNext) return;
        foreach (var r in users.Values)
            if (OutfitShown(r.CodiStart, r.CodiEnd) != r.CodiShown) Redress(r);
        ArmCodi();
    }

    /// <summary>ItemUse mode 5, OnActiveCodiTab (scenestategame.cpp:8663) for another player: SetLayerPeriod, then the
    /// model follows the layer switch. False when the player is not here.</summary>
    public bool ActiveCodiTab(Ms2.Net.Packets.CodiTab t)
    {
        if (!TakeUser(t.ActorId, out var r)) return false;
        r.CodiStart = t.Start; r.CodiEnd = t.End;
        Redress(r);
        ArmCodi();
        return true;
    }

    static string BodyDir(byte gender) => gender == 0 ? "male" : "female";

    Ms2.Formats.World.EmotionTable emotionTable;
    /// <summary>StateEffectMgr's table (Table/StateEffectPC.xml), read at the first state that asks for it.</summary>
    Ms2.Ui.StateEffectPcTable stateEffects;
    /// <summary>StateEffectMgr's one table, shared by the other PCs' states and the own PC's.</summary>
    public Ms2.Ui.StateEffectPcTable StateEffects => packs == null ? null : stateEffects ??= Ms2.Ui.StateEffectPcTable.Load(packs);
    readonly int[] defaultFace = { -1, -1 };

    /// <summary>PC::vfunc_69 (pc.cpp:3094-3108) and CEmotionManager::GetGroup: the worn face item when its model has parts,
    /// else the gender's base face item; its emotion group, null without one.</summary>
    Ms2.Formats.World.EmotionGroup EmotionGroup(int wornFace, byte gender)
    {
        int g = gender == 0 ? 0 : 1;
        int id = wornFace;
        if (id == 0)
        {
            if (defaultFace[g] < 0) defaultFace[g] = Ms2.Ui.FaceEmotion.DefaultFace(packs, g);
            id = defaultFace[g];
        }
        if (id <= 0) return null;
        emotionTable ??= new Ms2.Formats.World.EmotionTable(packs, Ms2.Formats.World.EmotionTable.Item);
        return emotionTable.Group((uint)id);
    }

    /// <summary>SkillDataTableCli::GetSkillData for StateEmotion / StateEmotionIdle: main type, paramStr, offsetNameTag.</summary>
    Ms2.Net.Replay.EmotionRow EmotionRow(int id)
    {
        var s = Ms2.Ui.GameTables.Shared(packs, Ms2Godot.GameOptions.StringLanguage).Skills.GetSkillData((uint)id);
        return s == null ? null : new Ms2.Net.Replay.EmotionRow(s.MainType, s.ParamStr, s.OffsetNameTag, s.OffsetHpBar);
    }


    /// <summary>The AnimationPlayer's default library's name (one wrapper, not one per spawn).</summary>
    static readonly StringName DefaultLib = new("");

    /// <summary>The stance prefixes the player may play with (the weapon's and the set's), into the pose bake before it plays
    /// them (RemoteBakes.ExpectPrefix).</summary>
    void ExpectStance(Remote r)
    {
        if (bakes == null) return;
        bakes.ExpectPrefix(r.Gender, r.Weapons?.Prefix);
        bakes.ExpectPrefix(r.Gender, r.SetNames.Name);
    }

    /// <summary>PCBase::SetEmotion (pcbase.cpp:1268-1273) and PC::vfunc_66 (pc.cpp:1236-1260): on a change, the battle
    /// stance (vfunc_65, m_unk_160, PlayEffects' run test), the weapons in the hands and the hp bar.</summary>
    void SetEmotion(Remote r, int emotion)
    {
        if (r.Emotion == emotion) return;
        r.Emotion = emotion;
        r.InBattle = emotion != 0;
        r.Pc.BattleStance = r.InBattle;
        RefreshWeapons(r);
        EquipApplier.SetBattleStance(r.Visual, r.InBattle);   // CEquipment::FUN_1411e89d0 (pc.cpp:1251)
        EnsureBar(r)?.Stance(r.InBattle, r.HpCur, r.HpMax);
        BattleStanceChanged?.Invoke(r.ObjectId, r.Emotion);
    }

    /// The remote's weapon hold, from its state machine: State::vfunc_15 of the current state, sub state and StateWalk's run flag.
    /// Called on a key change (RemotePcStates.WeaponKeyChanged) and on a battle-stance change, not per frame.
    static void RefreshWeapons(Remote r)
    {
        var st = r.Pc.States;
        // vfunc_15 allows the hands, vfunc_16 forces them (StateHold unless it holds a PC on its ridee, m_bRiding)
        // a change moves the weapons to other bones: a baked body sets its attachments from the bones it read at the swap
        bool riding = st.Cur == RemotePcStates.StateHold && st.HoldRiding;
        if (r.Weapons?.SetState(r.InBattle, Ms2.Ui.Items.WeaponStance.StateHoldsWeapons(st.Cur, st.Sub, st.WalkRun, riding),
            stateForces: Ms2.Ui.Items.WeaponStance.StateForces(st.Cur, riding), inCubeMode: r.Cube.InCubeMode) == true)
            r.Baked?.Rescan();
        r.Pc.WeaponActionHeld = r.Weapons is { WeaponsHeld: true, HasAction: true };   // PC::vfunc_61 (ground override, pcbase.cpp:2488)
        // PC::vfunc_60 (pc.cpp:1737-1749): the weapon's prefix while held, else the set name
        string setName = r.SetNames.Name;
        r.Pc.SetWeaponPrefix(r.Weapons?.PrefixOr(setName) ?? setName, setName);
    }

    /// <summary>The worn items as CEquipment::FUN_1411ec480 reads them (SetNameWatch.Fill, shared with the own player's), then
    /// the watch marks what came, went or expired and refreshes. Returns whether the name changed.</summary>
    bool UpdateSetName(Remote r)
    {
        if (LiveSession.SetItemTable() is not { } table) return false;
        var watch = r.SetNames;
        watch.Fill(r.Equips, r.Outfit2, LiveSession.WornLayer, LiveSession.SetItemIdOf, ServerNow());
        string was = watch.Name;
        bool ran = watch.Commit(table);
        r.Pc.SetGround = watch.Ground;                 // PCBase::FUN_141671480's m_str960 and the set name's flag
        r.Pc.SetNameShowsEffect = watch.HasName;
        return ran && watch.Name != was;
    }

    /// <summary>CEquipment::FUN_1411ebde0's 500 ms check (equipment.cpp:2081-2093) for every other player: a worn item that
    /// expired marks its set and the refresh drops it. No allocation while nothing changes.</summary>
    float setNameClock;
    void SetNameTick(float dt)
    {
        setNameClock += dt;
        if (setNameClock < 0.5f) return;
        setNameClock = 0;
        foreach (var r in users.Values)
            if (UpdateSetName(r)) { RefreshWeapons(r); ExpectStance(r); }
    }
    Remote Spawn(FieldAddUser u)
    {
        byte gender = u.User.Gender;
        string dir = BodyDir(gender);
        bodies.TryGetValue(gender, out var body);
        var md = body.md ??= builder.LoadModel($"{dir}/{(gender == 0 ? "m_body.nif" : "f_body.nif")}");
        if (!bodyMeshes.TryGetValue(gender, out var meshes)) bodyMeshes[gender] = meshes = new BuilderMeshes();
        var visual = builder.Build(md, gender == 0 ? "Male" : "Female", meshes.For(builder));
        var rule = RuleOf(u, out var itemUse);
        Func<Ms2.Net.Packets.EquipItem, bool> canUse = rule.Covers;
        SpawnCost.Enter(SpawnCost.Part.Dress);
        equip.Apply(visual, md, gender, WornOf(u), u.Skin.Primary, u.Skin.Secondary, rule: rule);
        SpawnCost.Leave();
        SpawnCost.Enter(SpawnCost.Part.Anims);
        var anim = visual.GetNode<AnimationPlayer>("Model/AnimationPlayer");
        if (body.anims == null)
        {
            // the action sequences of table/pcactiondata.xml (PCBase::vfunc_123), loaded once per body
            body.anims = ActionAnims.Load(packs, builder, md, anim, dir);
            body.lib = anim.GetAnimationLibrary("");
            bodies[gender] = body;
            bakes?.Register(gender, md, body.anims, body.lib, dir);
        }
        else
        {
            anim.RemoveAnimationLibrary(DefaultLib);
            anim.AddAnimationLibrary(DefaultLib, body.lib);
        }
        SpawnCost.Leave();
        SpawnCost.Enter(SpawnCost.Part.Casts);
        PrefetchCasts(u, gender, body.anims);   // its first cast's sequences, effects and sounds, on the worker paths
        SpawnCost.Leave();
        SpawnCost.Enter(SpawnCost.Part.Ground);
        var at = SpawnPoint(G(u.Position));
        SpawnCost.Leave();
        SpawnCost.Enter(SpawnCost.Part.Body);
        var pc = RemotePc.Create($"Pc{u.ObjectId}", visual, anim, body.anims, gravity, at, u.Rotation.Z, faceGrids);
        SpawnCost.Leave();
        equip.SetWindStill(visual, () => pc.States.Cur == RemotePcStates.StateCrawl);   // the cape wind skips a crawler
        pc.Gms2Data = Gms2Data;
        pc.JobGroup = u.User.JobCode;          // the user block's job group (CharacterInfo maps JobGroup from it)
        pc.States.ObjectId = u.ObjectId;       // GetObjectId: StateSpawn's random seed
        pc.Gender = gender;
        pc.Platforms = LiveSession.Instance?.Breakables;   // the ride on a moving marker (PCBase::vfunc_68)
        pc.WorldBox = WorldBoxNow;                          // and the world box after its move (vfunc_68)
        pc.BattleStance = u.InBattle;
        pc.Effects = PlayGroundEffects;
        pc.OptimizerUpdate = optimizerEnabled;
        // the body's effect keys, on the PC with its object kind 3 (PCBase::TextKeyEvent, pcbase.cpp:1009-1031)
        pc.EffectKeys.Insert = fx => ReleaseKeptEffect(SpawnKeptEffect(fx, visual, Ms2.Audio.SoundMusicEffectState.CasterOtherPc));
        pc.EffectKeys.Spawn = fx => SpawnKeptEffect(fx, visual, Ms2.Audio.SoundMusicEffectState.CasterOtherPc);
        pc.EffectKeys.Remove = StopKeptEffect;
        pc.EffectKeys.Layer = () => KeptEffectScope;
        int asker = u.ObjectId;
        pc.HoldLookup = (id, node) => FindHoldTarget(asker, id, node);
        pc.GrabLookup = FindGrabTarget;
        var root = pc.Body;
        SpawnCost.Enter(SpawnCost.Part.Body);
        AddChild(root);
        SpawnCost.Leave();
        // the other player's CObjectShadow, of the PC row (PC::vfunc_49, pc.cpp:3028-3035; the same size as the player's)
        SpawnCost.Enter(SpawnCost.Part.Shadow);
        FieldShadows.Character(root, visual, Ms2.Formats.Options.GraphicOptionTable.PC, 100f, 3f);
        SpawnCost.Leave();
        SpawnCost.Enter(SpawnCost.Part.NameTag);
        tags.AddPc(root, visual.GetNodeOrNull<Node3D>("Model"), md.RootName, u, false);
        SpawnCost.Leave();
        var r = new Remote { Pc = pc, Root = root, Visual = visual, Name = u.User.Name, Motto = u.User.Motto, ItemUse = itemUse, CanUse = canUse };
        r.ObjectId = u.ObjectId; r.CharacterId = u.User.CharacterId; r.GuildName = u.User.GuildName ?? ""; r.Picture = u.User.Picture ?? ""; r.Gems = u.Badges; r.Equips = u.Equips; r.Outfit2 = u.Outfit2; r.CodiStart = u.SkinTabStart; r.CodiEnd = u.SkinTabEnd;
        r.Gender = u.User.Gender; r.Skin = u.User.Skin;
        r.PremiumTime = u.PremiumTime; r.WeddingState = u.WeddingState; r.PcBangGrade = u.User.PcBangGrade; r.Level = u.User.Level; r.Job = u.User.Job;
        r.Title = u.Title;
        r.AdventureLevel = u.User.PrestigeLevel;
        r.Pvp = new Ms2.Ui.Skills.PvpInfo(u.PvpPoint, u.PvpTeam, u.PvpMode);
        r.HpCur = u.Stats[2].Health; r.HpMax = u.Stats[0].Health; r.InBattle = u.InBattle; r.Emotion = u.InBattle ? 1 : 0;
        // PC::vfunc_91 = vfunc_90's 0x23 block (pc.cpp:1645-1660): per kind health 4, attack speed 0xd, movement speed 0xe,
        // mount speed 0x20, jump height 0x16
        for (int k = 0; k < 3; k++)
        {
            var st = u.Stats[k];
            pc.SetStat(k, PcStat.Health, st.Health); pc.SetStat(k, PcStat.AttackSpeed, st.AttackSpeed);
            pc.SetStat(k, PcStat.MovementSpeed, st.MoveSpeed); pc.SetStat(k, PcStat.MountSpeed, st.MountSpeed);
            pc.SetStat(k, PcStat.JumpHeight, st.JumpHeight);
        }
        // OnAddUser (scenestategame.cpp:11185-11186): no current health after the stats -> FUN_14166ce50(1), the dead flag
        if (r.HpCur == 0) pc.States.SetDead(true);
        pc.States.SetStandCell(u.StandCell);   // FUN_141678300 (scenestategame.cpp:11288)
        levelOf ??= Ms2.Ui.GameTables.Shared(packs, Ms2Godot.GameOptions.StringLanguage).Additional.GetLevel;
        r.Buffs = new Ms2.Ui.Skills.AdditionalBuffList(levelOf)
        {
            Effects = BuffEffects, ServerTick = BuffTick, Balloon = BalloonOf(r.ObjectId),
            ShieldBar = ShieldBarOf(r.ObjectId), OwnerDead = () => r.Pc?.States.Dead ?? false,
            // FUN_140973680's PC part (additionalcli_2.cpp:1196-1204): the PK field, a map of type 3, or the PC's PvP points
            UpperBar = TargetBar, DuelBar = () => DuelBarOf?.Invoke(),
            OwnerPcOnTargetBar = () => FieldPkMode() != 0 || HitMapType() == 3 || r.Pvp.HasPoint,
            Body = r.Body = new PcBuffBody(this, r),
            Stances = stances ??= Ms2.Ui.GameTables.Shared(packs, Ms2Godot.GameOptions.StringLanguage).Stances,
            StanceBar = StanceBarLive, StanceUpperTargetId = UpperTargetLive,
        };
        r.Skins.Apply(u); ApplyTail(r);
        r.Death.BuffsDisableRevival = () => r.Buffs.IsDisableRevivalHere;
        pc.CubeState = r.Cube;              // PC::IsInCubeMode (pc.cpp:1845): no ladder or rope in cube mode
        pc.SwimKfOf = () => LiveSession.Instance?.SwimGemOf(r.ObjectId)?.Kf;   // PC::GetSwimAnimName (pc.cpp:3509-3527)
        pc.FixedZBuffs = r.Buffs;           // PCBase::vfunc_21 (pcbase.cpp:930-936): the list's fixed Z rotation
        pc.BodyShownSet = on =>   // PC::vfunc_23's tail loop (pc.cpp:4647-4653), then its random target (pc.cpp:4654-4660)
        {
            r.Body?.Tails?.Set.SetVisible(on);
            LiveSession.Instance?.RandomTargetShown(r.ObjectId, on);
        };
        pc.ItemEffectsShown = on => equip.SetItemEffectsShown(pc.Visual, on);   // the tagged models' effects (CEquipModel::vfunc_17)
        // the HUD entity parts' PC tests, on each change of their inputs (the state change below, the dead flag, a hide
        // reason, a ride on or off, the buff list's hide)
        pc.States.DeadChanged = () => FeedHud(r);
        pc.HideChanged = () => FeedHud(r);
        FeedHud(r);
        EffectOwners.Register(r.Buffs, r.Pc?.Body, r.Visual, r.Gender, r.Pc?.JobGroup ?? Ms2.Formats.World.EffectOwner.NonPcJobCode);   // an effect on this PC reads its gender, job code and sound pitch (EffectOwners.Of)
        r.Death.Revival.Apply(u);   // OnAddUser (scenestategame.cpp:11280-11281): the confirm end tick and count, the flag
        // OnAddUser (scenestategame.cpp:11189-11192): the new PC's PC::vfunc_135 before its model, after the dead flag (a dead
        // pc gets no mode); its StateFall is the spawn's own. PC::vfunc_12 (pc.cpp:844-855) on the model: the waiting craft is
        // made and the AddUser i32 is held.
        // RebuildGuides' carried model (cubecraft_2.cpp:523-531) on every craft change
        r.Cube.CraftChanged = () =>
        {
            r.Baked?.Unbake();
            bool built = Look.CarriedModel.Sync(r.Visual, r.Cube.Current, builder, packs, LiveSession.ItemDataOf, LiveSession.Instance?.GuideModels);
            pc.CarriesGuide2 = r.Cube.InCubeMode && built;
            LiveSession.Instance?.RefreshLiftMarkers();   // cubecraft_2.cpp:416, any pc's craft
            // the craft's gear on any pc (FUN_1410ad780 / FUN_1410add30, cubecraft_2.cpp:807-865); dressed once the pc is built
            var gear = LiveSession.CraftGearOf(r.Cube);
            if (gear.Count == r.Gear.Count) return;
            r.Gear = gear;
            if (r.GearDressed) Redress(r);
        };
        r.Cube.NewPc(); r.Cube.Set(u.CubeMode, u.CraftMode, u.CubeItem, pc.States.Dead); r.Cube.ModelAttached();
        r.Held.AddUser(u.HeldObject, ItemExists?.Invoke(u.HeldObject) ?? true);
        r.Weapons = EquipApplier.RigOf(visual);
        pc.DyeCycles = EquipApplier.DyeCyclesOf(visual);
        r.Pc.States.WeaponKeyChanged = () => RefreshWeapons(r);
        r.SetNames.Effects = SetEffectHost(r);
        UpdateSetName(r);   // the new PC's CEquipment: its worn models load and mark the set (equipmodel.cpp:729)
        EquipApplier.SetBattleStance(visual, r.InBattle);   // the models' stance effects (FUN_141202bd0 reads vfunc_65)
        RefreshWeapons(r);
        ExpectStance(r);
        // FUN_14165f1f0's vfunc_127 / vfunc_128 (pc.cpp:3443, :3453): the held item's model on layer 5 and its weapon action
        r.Held.Changed += () => Redress(r);
        if (r.Held.Held) Redress(r);
        r.GearDressed = true;
        if ((r.Gear.Count > 0 || r.Costume.Items.Count > 0) && !r.Held.Held) Redress(r);
        var dummies = Ms2.Formats.World.EffectDummyTable.Load(packs).Pc(u.User.Gender);
        EffectAttach.SetDummies(visual, dummies, md.RootName);
        var model = visual.GetNodeOrNull<Node3D>("Model");
        // UIHudEntity::Entity::vfunc_10 (@0x140f491e0, uihudentity.cpp:223-250): the actor's node, or its ridee's when the
        // actor is hidden (FUN_14123c660, a hideRider mount) and rides (GetRidee)
        r.Anchor = () => Ms2.Ui.Hud.PcHudState.AnchorOnRidee(r.Pc.IsHidden, r.Ridee != null)
                && r.Ridee.Mount?.EffectPoint("Eff_UI") is { } onRidee
            ? onRidee : World.DummyAnchor.Point(dummies, "Eff_UI", model, md.RootName) ?? root.GlobalPosition;
        tags.SetAnchor(root, r.Anchor);
        r.FootAnchor = () => Ms2.Ui.Hud.PcHudState.AnchorOnRidee(r.Pc.IsHidden, r.Ridee != null)
                && r.Ridee.Mount?.EffectPoint(Ms2.Ui.Hud.BannerController.Node) is { } footOnRidee
            ? footOnRidee : World.DummyAnchor.Point(dummies, Ms2.Ui.Hud.BannerController.Node, model, md.RootName) ?? root.GlobalPosition;
        r.NodePosition = node =>
        {
            var at = string.IsNullOrEmpty(node) ? root.GlobalPosition
                : World.DummyAnchor.Point(dummies, node, model, md.RootName) ?? root.GlobalPosition;
            return new System.Numerics.Vector3(at.X, -at.Z, at.Y);
        };
        // a rider: its ridee's node only, else the position, never the rider model's (PCBase::FUN_141675150, pcbase.cpp:2973-2984)
        r.Damage = new Ui.DamageTarget(root, () => r.Ridee != null ? r.Ridee.Mount?.EffectPoint("Eff_Damage") ?? root.GlobalPosition
            : World.DummyAnchor.Point(dummies, "Eff_Damage", model, md.RootName) ?? root.GlobalPosition, true);
        pc.States.DeadEntered = () => EnterDead(r);
        // StateSkill::vfunc_3's SendSkillMode4 (stateskill.cpp:613): the cast's id, as the PC's state sends it
        pc.States.SkillStopSent = () => LiveSession.Instance?.SendSkillStop(r.Cast.Uid);
        pc.States.Stunned = () => r.Buffs?.IsStunned ?? false;   // IsStunned at StateSkill::vfunc_5 (stateskill.cpp:517)
        pc.States.StunPaused = pc.SetStunPaused;                   // StateStun sub 0x41's FUN_14123d7a0("stun", 1 / 0)
        // CameraMgr FUN_140af0210 (camera.cpp:1449-1455): the viewer's home camera up axis is UNIT_Y (PCBase::vfunc_67's fixed axes)
        pc.States.CameraUpIsY = () => LiveSession.Instance?.CameraUp == System.Numerics.Vector3.UnitY;
        // StateEmotion / StateEmotionIdle: the emotion skill's row, the face item's group (PC::vfunc_69), the tag offset
        pc.States.Emotion = pc;
        // StateMicroGameRps::vfunc_3's partner (WorldService::FindPCById, the own PC too): its feet the PC faces
        pc.States.ActorPosition = id => id == Tracker.SelfObjectId ? LiveSession.Instance?.OwnClientPosition : PositionOf(id);
        pc.EmotionRowOf = EmotionRow;
        pc.EmotionGroupOf = () => EmotionGroup(equip.FaceItem(visual), r.Gender);
        // the state effects (StateEffectMgr::GetEffects, stateeffectmgr.cpp:116-146): the state's rows of the PC's gender and
        // emotion, each kept on the PC (FUN_1411a49c0, SetActor) with its object kind 3 and no sight test
        pc.States.StateEffects = (type, emotion, ids) =>
        {
            foreach (var fx in StateEffects.Effects(type, r.Gender, emotion))
            {
                int h = SpawnKeptEffect(fx, visual, Ms2.Audio.SoundMusicEffectState.CasterOtherPc);
                if (LiveSession.LiveCheck) GD.Print($"live: other player {r.Name} state {type:x} effect {fx} -> {(h != 0 ? h.ToString() : "none")}");
                if (h != 0) ids.Add(h);
            }
        };
        pc.States.StateEffectScope = () => KeptEffectScope;
        // StateGlide (stateglide.cpp): the skill level and glide rows of vfunc_38, the row's effect kept on the PC with no
        // object kind (query.m_nObject 0, SetActor, bFlag31: stateglide.cpp:142-148, :236-258), the ground probe and the
        // no-fly buff of vfunc_3 (:165-183)
        pc.States.Glide = new Ms2.Ui.Skills.RemoteGlide((id, skill, level) => Glides.Find(id, skill, level),
            (skill, level) => SkillRows.GetSkillLevelData((uint)skill, level) != null, () => FieldBoundsMaxZ(),
            () => LiveSession.PerMilleAbility(Player.GlideVerticalAbility) ? RiderAbilityRate(r, Player.GlideVerticalAbility) : 0f);   // pc.cpp:2179-2184
        // StateMoveSkill::vfunc_38 (statemanager.cpp:745-754) of StateSwimDash: the record's skill level row
        pc.States.HasSkillLevel = (skill, level) => SkillRows.GetSkillLevelData((uint)skill, level) != null;
        pc.States.ViewerClickMoves = static () => Field.Active?.MouseMoving == true;   // StateClimb::FUN_1417be990 (state.cpp:1541-1567)
        pc.States.GlideEffect = fx =>
        {
            int glideFx = SpawnKeptEffect(fx, visual, Ms2.Audio.SoundMusicEffectState.CasterSystem);
            if (LiveSession.LiveCheck) GD.Print($"live: other player {r.Name} glide effect {fx} -> {(glideFx != 0 ? glideFx.ToString() : "none")}");
            return glideFx;
        };
        pc.States.GroundDistance = pc.GroundDistanceWithin;
        // StateRope (and the ladder's) PC::FUN_141659b80 over the field's ladder and rope entities
        pc.States.Climbs = climbs;
        pc.States.GlideNoFly = () => r.Buffs?.NoFly == true;
        // the PC's face emotion (PCBase m_spD10 / m_sp638, RemotePcFace.cs) and its effects, kept on the PC with its object kind 3
        // in this field's effect layer (FieldScopedEffects)
        var faceFx = new Ms2.Ui.FieldScopedEffects(file =>
        {
            int h = SpawnKeptEffect(file, visual, Ms2.Audio.SoundMusicEffectState.CasterOtherPc);
            if (LiveSession.LiveCheck) GD.Print($"live: other player {r.Name} face {pc.FaceEmotion?.Current} effect {file} -> {(h != 0 ? h.ToString() : "none")}");
            return h;
        }, StopKeptEffect, () => KeptEffectScope);
        pc.FaceEffects = faceFx.Host;
        SetRemoteFace(r);
        // the baked pose route (RemoteBakes): the body moves onto it at its first quiet moment
        r.Baked = pc.Baked = bakes?.Add(pc, visual, gender, r.FaceTex);
        pc.NameTagOffset = v => tags.SetExtraOffset(root, v);
        pc.HpBarOffset = v => bars.SetExtraOffset(root, v);
        pc.States.StateChanged = s =>
        {
            FeedHud(r);   // the parts' state 0x3f test (GetCurStateId, uihudentity.cpp:193)
            if (LiveSession.LiveCheck && s is RemotePcStates.StateEmotion or RemotePcStates.StateEmotionIdle)
                GD.Print($"live: other player {r.Name} emotion state {s:x} sub {pc.States.Sub:x}");
        };
        pc.States.DeadLeft = pc.LeaveDead;
        pc.States.BannerChanged = type => banners?.Set(r.ObjectId, type);
        pc.States.FishingEntered = rod => AttachFishingRod(r, rod);
        pc.States.FishingLeft = () => DetachFishingRod(r);   // StateBanner -> PCBase::FUN_1416700b0
        pc.States.FurnitureEntered = key => OnRemoteFurnitureEntered(r, key);
        pc.States.FurnitureLeft = () => OnRemoteFurnitureLeft(r);
        pc.States.FurnitureFrame = () => RemoteFurnitureFrame(r);
        // StateCoupleEmotion: the partner (any PC, the own one too), the genders, the row, the table and the path nifs
        pc.CoupleObjectId = r.ObjectId;
        pc.CoupleGender = r.Gender;
        pc.CouplePartnerOf = AnyCouplePartner;
        pc.CoupleGenderOf = AnyGender;
        pc.CoupleSkillRow = id => Ms2.Ui.GameTables.Shared(packs, GameOptions.StringLanguage).Skills.GetSkillData(id);
        pc.CoupleTable = () => Ms2.Ui.GameTables.Shared(packs, GameOptions.StringLanguage).CoupleEmotions;
        pc.CouplePathLoader = CouplePathLoader;
        pc.HookCouple();
        pc.PlayInstrumentLookup = itemId =>
        {
            var t = Ms2.Ui.GameTables.Shared(packs, GameOptions.StringLanguage);
            return t.Items.Get(itemId) is { InstrumentId: > 0 } it ? t.Instruments.FindInstrument(it.InstrumentId) : null;
        };
        pc.PlayInstrumentById = id => Ms2.Ui.GameTables.Shared(packs, GameOptions.StringLanguage).Instruments.FindInstrument(id);
        pc.InstrumentFx.CommonResource = key => Ms2.Ui.GameTables.Shared(packs, GameOptions.StringLanguage).CommonResource(key);
        pc.InstrumentFx.Insert = fx =>
        {
            int instIns = SpawnKeptEffect(fx, visual, Ms2.Audio.SoundMusicEffectState.CasterOtherPc);
            if (FxTrace) GD.Print($"fx: remote instrument insert {fx} -> {instIns} on {asker} at {Time.GetTicksMsec()}");
            ReleaseKeptEffect(instIns);
        };
        pc.InstrumentFx.Spawn = fx =>
        {
            int instKeep = SpawnKeptEffect(fx, visual, Ms2.Audio.SoundMusicEffectState.CasterOtherPc);
            if (FxTrace) GD.Print($"fx: remote instrument keep {fx} -> {instKeep} on {asker} at {Time.GetTicksMsec()}");
            return instKeep;
        };
        pc.InstrumentFx.Remove = h => { if (FxTrace) GD.Print($"fx: remote instrument stop {h} on {asker} at {Time.GetTicksMsec()}"); StopKeptEffect(h); };
        pc.InstrumentFx.Layer = () => KeptEffectScope;
        pc.InstrumentFx.Muted = () => LiveSession.Instance?.IsActorBlockedBuddy(asker) ?? false;   // CBuddyManager block list: the MUTE_ variants
        // the instrument state's models on this PC (StatePlayInstrument::vfunc_4 / vfunc_5, for any PC): the row's model on
        // the body, its kfm entity at the PC, the preset item held (PC::vfunc_127 / vfunc_128)
        FieldInstrumentModels.Wire(pc.InstrumentModels, () => visual, () => RegionFx,
            () => (new Ms2.Formats.Model.Vec3(pc.Position.X, pc.Position.Y, pc.Position.Z), pc.RotationZ),
            () => FieldInstrumentModels.Actors(IsInsideTree() ? GetTree() : null), () => Redress(r), "remote");
        FieldFishingModels.Wire(pc.FishingModels, () => r.ObjectId, () => visual, () => RegionFx,
            () => (pc.Body.GlobalPosition, pc.RotationZ), Ms2.Audio.SoundMusicEffectState.CasterOtherPc, () => Redress(r));
        pc.HookPlayInstrument();
        HookMagics(r);
        pc.Spawn();
        // PC::vfunc_10 (a hurt spawn) and OnAddUser's SetEmotion of the packet's emotion byte (scenestategame.cpp:11188,
        // a change from the ctor's 0): either runs UpdateHpBar, so a member's bar is made active at once (not shown)
        if (SurvivalKind() != 0) EnsureBar(r)?.SpawnShown(r.HpCur, r.HpMax, r.InBattle);
        else if (r.HpCur != r.HpMax || r.InBattle) EnsureBar(r)?.Spawn(r.HpCur, r.HpMax, r.InBattle);
        return r;
    }

    /// <summary>
    /// StateDead::vfunc_4 for another PC (<see cref="RemoteDeath.Enter"/>): the revive in place is the field's
    /// HasAutoRevivalType1 with MODEPVP_DEAD entry ShadowWorldAutoReviveDeadAction, and a PC with a PvP point revives in place
    /// with its team as the entry (<see cref="Ms2.Ui.Skills.PvpInfo.DiesInPlace"/>).
    /// </summary>
    void EnterDead(Remote r)
    {
        bool inPlace = false; int anim = 1;
        try
        {
            bool field = LiveSession.Instance?.FieldId is int id && FieldData.FindById(packs, id)?.HasAutoRevivalType1 == true;
            inPlace = r.Pvp.DiesInPlace(field, field ? Ms2Godot.World.FieldContents.Constants(packs).Int("ShadowWorldAutoReviveDeadAction", 1) : 1, out anim);
        }
        catch (Exception ex) { GD.PushWarning($"remote death state: {ex.Message}"); }
        r.Death.Enter(this, packs, builder, r.Pc, r.Anchor, inPlace, anim, () => PcHostileToOwn(r),
            inPlace ? null : LiveSession.Instance?.TombGemOf(r.ObjectId));
    }

    /// <summary>
    /// OnAddUser's spawn point: the packet's position raised by 25 (kPos.z += 25, scenestategame.cpp:11138, set on the PC by
    /// vfunc_19 at :11146), then RayCastFixedDirection down from there (:11174-11181); the hit raised by 25 when the capsule
    /// there overlaps nothing, else the raised position.
    /// </summary>
    internal Vector3 SpawnPoint(Vector3 packet)
    {
        var at = new Vector3(packet.X, Ms2.Formats.World.SpawnGroundSnap.RaisedZ(packet.Y), packet.Z);
        var space = GetWorld3D().DirectSpaceState;
        if (RayQuery.CastDownUnlimited(space, at, MoveConfig.DownRayGroups) is not { } hit) return at;
        var hitPos = hit.Position;
        var p = hitPos + Vector3.Up * Ms2.Formats.World.SpawnGroundSnap.Lift;
        // CPhysXHelper::CheckCapsuleOverlap (@0x14168a770, physxhelper.cpp:529-556): the PC capsule at the point on 0x289
        using var shape = new CapsuleShape3D { Radius = MoveConfig.Radius, Height = MoveConfig.Height };
        using var sq = new PhysicsShapeQueryParameters3D { Shape = shape, CollisionMask = MoveConfig.CheckCapsuleOverlapGroups,
            Transform = new Transform3D(Basis.Identity, p + Vector3.Up * (MoveConfig.Height / 2)) };
        using var over = (Godot.Collections.Array)space.IntersectShape(sq, 1);
        // the overlap test has no sides: the field's one-sided mesh triangles count from behind too (NxController.Overlaps)
        bool overlaps = over.Count != 0 || TwoSidedSpace.Overlaps(GetWorld3D(), shape, sq.Transform, MoveConfig.CheckCapsuleOverlapGroups);
        return new Vector3(packet.X, Ms2.Formats.World.SpawnGroundSnap.ResolveZ(packet.Y, hitPos.Y, overlaps), packet.Z);
    }

    /// <summary>
    /// CGroundEffectDataManager::PlayEffects past its tests (groundeffectdata.cpp:293-305): the ground's effect files for the
    /// action (GetEffectFiles), each inserted at the PC (CEffectService::InsertEffect): the nif parts through GroundEffects, the
    /// sound parts as positional events whose own distances attenuate them.
    /// </summary>
    void PlayGroundEffects(string action, string ground, Vector3 at, float yaw)
    {
        groundTable ??= new GroundEffectTable(p => { try { return System.Text.Encoding.UTF8.GetString(packs.Read("Xml", p)); } catch { return null; } });
        if (groundFx == null) AddChild(groundFx = new World.GroundEffects(packs, builder) { CasterKind = 3, Lease = combat.Lease });   // another PC's
        groundTable.PickFiles(ground, action, groundRng, groundFiles);   // into a kept list: a step allocates nothing
        foreach (var f in groundFiles)
        {
            groundFx.Play(f, at, yaw);
            if (FieldAudio.Instance is { } audio)
                foreach (var ev in groundTable.SoundsOf(f)) audio.PlayEventAt(ev, at);
        }
        GroundEffectsPlayed++;
    }

    /// <summary>The field's RegionSkills node, the effect service the kept actor effects go through.</summary>
    World.RegionSkills RegionFx => GetParent()?.GetNodeOrNull<World.RegionSkills>(RegionSkillsName);
    /// <summary>The field's effect service (<see cref="RegionFx"/>) for the PCs' tails.</summary>
    internal World.RegionSkills EffectService => RegionFx;
    Ms2.Ui.Skills.TailEffectTable tailTable;
    /// <summary>A PC's tails on this field's effect service, at the tail requests' kind (<see cref="PcTails.Kind"/>);
    /// Table/tailEffect.xml is read on the first.</summary>
    public PcTails NewTails() => new(this, tailTable ??= Ms2.Ui.Skills.TailEffectTable.Load(packs));
    Ms2.Ui.Skills.CostumeSetTable costumeSets;
    Ms2.Ui.Items.ItemDataTable costumeItems;
    internal Ms2.Ui.Skills.CostumeSetTable CostumeSets() => costumeSets ??= Ms2.Ui.GameTables.Shared(packs, Ms2Godot.GameOptions.StringLanguage).CostumeSets;
    internal bool CostumeItemExists(int itemId) => (costumeItems ??= Ms2.Ui.GameTables.Shared(packs, Ms2Godot.GameOptions.StringLanguage).Items).Get(itemId) != null;
    static readonly NodePath RegionSkillsName = "RegionSkills";
    static readonly NodePath FieldContentsPath = "FieldContents";

    /// <summary>The Job packet's mode 2 (scenestategame.cpp:7476-7481): the common resource's changeJobs effect
    /// (m_strChangeJobs, CH/Common/EFF_ChangeJobs.xml) on the PC (SetActor), its object kind GetObjectKind: the local
    /// player's 1, another PC's 3. A PC FindPCById does not find plays nothing (OnJob returns at its start). Returns
    /// whether it played.</summary>
    public bool PlayJobChangeEffect(int objectId)
    {
        bool self = objectId == Tracker.SelfObjectId;
        if (!self) TakeHeldId(objectId);
        if (!self && !users.ContainsKey(objectId)) return false;
        var actor = NodeOf(objectId);
        if (actor == null) return false;
        string fx = Ms2.Ui.GameTables.Shared(packs, Ms2Godot.GameOptions.StringLanguage).CommonResource(LiveSession.JobChangeEffectKey);
        combat.PlayEffectOn(fx, actor, self ? Ms2.Audio.SoundMusicEffectState.CasterMyPc : Ms2.Audio.SoundMusicEffectState.CasterOtherPc);
        return true;
    }

    /// <summary>FUN_141661370(1, UserRevivalInvincibleTick, 100000004) on a remote PC (OnRevival, scenestategame.cpp:7408):
    /// the times, the common resource's Revival_Invincible effect at the actor (m_strInvincibleEffect), no buff icon.</summary>
    void StartInvincible(Remote r)
    {
        const int timer = Ms2.Ui.Hud.InvincibleBlink.RevivalTimer;
        var tables = Ms2.Ui.GameTables.Shared(packs, Ms2Godot.GameOptions.StringLanguage);
        r.Invincible.Parts ??= a => PartsAlpha(r, a);   // made once per pc, at its first invincible
        r.Invincible.Start(Ms2.Ui.Hud.InvincibleBlink.TickFor(timer, World.FieldContents.Constants(packs)), timer, (uint)Time.GetTicksMsec(),
            r.Root, RegionFx, tables.CommonResource("Revival_Invincible"));
    }

    /// <summary>A remote PC's invincible time, by object id (tests and the debug endpoint).</summary>
    public RemoteInvincible InvincibleOf(int objectId) => users.TryGetValue(objectId, out var r) ? r.Invincible : null;

    /// <summary>The ground effect actions the remote PCs played (steps and landings).</summary>
    public int GroundEffectsPlayed;

    /// <summary>PC::vfunc_80's gate (<see cref="Ms2.Ui.Hud.PcHpBarRules.Makes"/>): the party gauge option on (the status
    /// option the client reads at +0xc), and the PC has a PvP point, is a party member (MyPC::IsMemberByCharId) or is
    /// hostile to the local player.</summary>
    bool CanPcBar(Remote r) =>
        Ms2.Ui.Hud.PcHpBarRules.Makes(bars.PartyGauge, r.Pvp.HasPoint,
            LiveSession.Instance?.Party is { PartyId: not 0 } p && p.Find(r.CharacterId) != null, PcHostileToOwn(r),
            SurvivalKind() != 0);

    /// <summary>The player's bar, made on demand (PC::vfunc_80 is called from UpdateHpBar, OnStat and a hit, so the
    /// entity is made at the first of those, not at the spawn).</summary>
    PcHpBar EnsureBar(Remote r)
    {
        if (r.Bar != null || !CanPcBar(r)) return r.Bar;
        r.Bar = bars.AddPc(r.Root, r.Anchor, r.CharacterId, r.ObjectId);
        bars.Ride(r.Root, r.Ridee?.Mount?.Data);
        bars.SetExtraOffset(r.Root, r.Pc?.HpBarExtra ?? 0);
        return r.Bar;
    }

    /// <summary>PC::vfunc_137 ran the dying (pc.cpp:4595-4605): m_nFF4 / m_n10f0 (<see cref="RemoteDeath.Died"/>), then the PvP
    /// slow motion of a PC in mode 1 or 10.</summary>
    static void PcDied(Remote r)
    {
        r.Death.Died();
        LiveSession.Instance?.PcDied(r.Pvp);
    }

    void Drain(int budget = 200, double limitMs = 0)
    {
        if (heldUsers.Count > 0) TakeReadyHeld();
        long end = limitMs > 0 ? System.Diagnostics.Stopwatch.GetTimestamp() + (long)(limitMs * System.Diagnostics.Stopwatch.Frequency / 1000) : 0;
        // an add whose gear prep is not done is held with its player's events (HoldFor); the rest runs in order
        while (budget-- > 0 && Tracker.Events.TryDequeue(out var ev))
        {
            if (!HoldFor(ev)) Apply(ev);
            if (end != 0 && System.Diagnostics.Stopwatch.GetTimestamp() >= end) return;
        }
    }

    ulong spreadUntil;   // Time.GetTicksMsec; 0: the frames take the budget
    /// <summary>The time of one frame that goes to a new channel's objects while they are spread (<see cref="SpreadAdds"/>).</summary>
    const double SpreadMs = 4;

    /// <summary>
    /// The players and npcs of a channel that comes in on a field that stays on screen (LiveSession.Seamless) are made over the next
    /// frames, <see cref="SpreadMs"/> of each, in the order the server sent them: a loaded field makes them in one frame, but behind
    /// its loading screen. A packet that names one of them still finds it (<see cref="CatchUp"/>). It ends with the queue, or after
    /// <paramref name="ms"/>, so a slow machine is not behind the server for longer.
    /// </summary>
    public void SpreadAdds(ulong ms) => spreadUntil = Time.GetTicksMsec() + ms;

    /// <summary>The frame's <see cref="Drain"/>.</summary>
    void DrainFrame()
    {
        if (spreadUntil != 0 && Time.GetTicksMsec() >= spreadUntil) spreadUntil = 0;
        dressMs = 0; dressed = 0; inFrame = true;
        try { Drain(200, spreadUntil != 0 ? SpreadMs : 0); }
        finally { inFrame = false; }
        if (dressed > DressedAtOnce) DressedAtOnce = dressed;
    }

    void Apply(ReplayEvent ev)
    {
        switch (ev)
        {
            case UserAddedEvent add:
                if (add.User.User.CharacterId == selfCharacter) break;
                // a replaced or leaving PC: PCBase::vfunc_15 (pcbase.cpp:873) clears buffs while the PC is still in the map (worldservice_1.cpp:3216-3220);
                // ~PC drops its m_spRandomTarget12c8 (pc.cpp:738), and the new PC's starts at 1 (randomtargeteffect.cpp:149)
                if (users.TryGetValue(add.User.ObjectId, out var old)) { old.Buffs?.ClearAll(); ReleaseSetEffects(old); users.Remove(add.User.ObjectId); playerHide?.RemovePlayer(old.ObjectId); Hud?.Remove(old.ObjectId); ClearRemoteFurniture(old.ObjectId); old.Body?.Tails?.Set.Clear(); remoteMagics.Remove(old.ObjectId); hitEffects.Remove(old.ObjectId); old.Invincible.End(null, RegionFx); LiveSession.Instance?.RandomTargetPcGone(old.ObjectId); tags.Remove(old.Root); bars.Remove(old.Root); banners?.Remove(old.ObjectId); old.Death.Free(); FreeRidee(old); bakes?.Remove(old.Baked); old.Pc.Free(); }
                if (old != null) { DropMagicGuide(old); TargetBar()?.Untrack(old.ObjectId); PcLeft?.Invoke(old.ObjectId); PcDestroyed?.Invoke(old.Name ?? ""); }
                long dressAt = System.Diagnostics.Stopwatch.GetTimestamp();
                bool parts = LiveSession.LiveCheck && !SpawnCost.On;
                var paused = GC.GetTotalPauseDuration();
                if (parts) { SpawnCost.On = true; SpawnCost.Reset(); }
                try
                {
                    var gear = TakeGear(add);
                    Remote added;
                    SpawnCost.Enter(SpawnCost.Part.Hooks);
                    try { added = users[add.User.ObjectId] = Spawn(add.User); }
                    finally { if (gear != null) equip.Release(gear); }
                    UsersSpawned++; ArmCodi();
                    OptimizerAdded(add.User.ObjectId, added);   // PC::vfunc_10's ApplyModeToPlayer (pc.cpp:862)
                    added.PetObjectId = add.User.PetObjectId; added.PetItem = add.User.HasPet ? add.User.Pet : null;
                    TargetBar()?.Track(added.ObjectId);
                    SyncTargetBar(added);
                    // FieldAddUser's ride (PCBase::SetRideOnAction) and its passengers, ridden at the PC's creation
                    // (PCBase::vfunc_10 -> vfunc_120(GetRideOnAction()), pcbase.cpp:921)
                    if (add.User.Ride != null) Ms2.Ui.RidePassengers.Load(add.User.Passengers, added.Passengers);
                    SpawnCost.Enter(SpawnCost.Part.Mount);
                    RideOn(added, add.User.Ride);
                    SpawnCost.Leave();
                    SpawnCost.Enter(SpawnCost.Part.Buffs);
                    AddUserBuffs(added, add.User);
                    SpawnCost.Leave();
                    SpawnCost.Enter(SpawnCost.Part.Shown);
                    PcShown?.Invoke(Shown(added));
                    SpawnCost.Leave();
                    SpawnCost.Leave();
                }
                finally { if (parts) SpawnCost.On = false; }
                double took = System.Diagnostics.Stopwatch.GetElapsedTime(dressAt).TotalMilliseconds;
                dressMs += took; dressed++;
                if (LiveSession.LiveCheck) GD.Print($"live: other player '{add.User.User.Name}' object {add.User.ObjectId} shown at {add.User.Position}, dressed in {took:0.0} ms" +
                    $" ({(parts ? SpawnCost.Longest() : "")}; collector {(GC.GetTotalPauseDuration() - paused).TotalMilliseconds:0.0} ms)" +
                    $" (main thread reads so far: {EquipApplier.TableMainReads} item tables, {EquipApplier.ItemDataMainReads} item data, {EquipApplier.GearMainReads} gear models, {Mount.ModelsRead} mounts)");
                break;
            case UserRemovedEvent rem:
                // PCBase::vfunc_14 rides a riding PC off (vfunc_121(null), pcbase.cpp:855-859), whose ride-off effect
                // hangs on the PC's own model ("Scene Root", attachToNode: CNifEffect::AttachToModelNode,
                // nifeffectparam.cpp:1079-1108), which leaves the scene with the PC, and its sound is onlyCasterMyPC:
                // nothing shows, so FreeRidee plays no effect
                if (users.TryGetValue(rem.ObjectId, out var gone))
                {
                    SpawnCost.Enter(SpawnCost.Part.Leave);
                    gone.Buffs?.ClearAll(); ReleaseSetEffects(gone);   // PCBase::vfunc_15 (pcbase.cpp:873) before m_118.RemoveKey (worldservice_1.cpp:3216-3220)
                    damageCarry?.FlushBoxOnly();             // the records read before the removal run first (PickCarry)
                    users.Remove(rem.ObjectId);
                    playerHide?.RemovePlayer(rem.ObjectId);   // PC::vfunc_14's RemoveSelectedPlayer
                    bakes?.Remove(gone.Baked);
                    ClearRemoteFurniture(rem.ObjectId);
                    gone.Invincible.End(null, RegionFx);   // ~PC, pc.cpp:764-768
                    LiveSession.Instance?.RandomTargetPcGone(rem.ObjectId);   // ~PC: m_spRandomTarget12c8 (pc.cpp:738) and its factor go
                    Hud?.Remove(gone.ObjectId);
                    if (gone.Pvp.HasPoint) PvpPcLeft?.Invoke(gone.CharacterId);   // ~PC, pc.cpp:759-761
                    gone.Body?.Tails?.Set.Clear();           // ~PC's tail loop (pc.cpp:785-789)
                    DropMagicGuide(gone);
                    remoteMagics.Remove(rem.ObjectId);
                    hitEffects.Remove(rem.ObjectId);
                    tags.Remove(gone.Root); bars.Remove(gone.Root); banners?.Remove(gone.ObjectId); gone.Death.Free(); FreeRidee(gone); gone.Pc.Free();
                    TargetBar()?.Untrack(gone.ObjectId);      // UIUpperHpBar::vfunc_o70_2: the shown PC's bar goes
                    PcLeft?.Invoke(gone.ObjectId);
                    PcDestroyed?.Invoke(gone.Name ?? "");
                    SpawnCost.Leave();
                    if (LiveSession.LiveCheck) GD.Print($"live: other player {gone.Name} (object {rem.ObjectId}) left");
                }
                break;
            case UserMovedEvent mv:
                // CSceneStateGame::OnUserSync -> FUN_1417127b0 -> PC::vfunc_114 (scenestategame.cpp:2509-2517): each record
                // goes to the PC's state queue; a RideSync record goes to the PC's ridee (OnRideSync, scenestategame.cpp:2472),
                // dropped when it has none
                if (!users.TryGetValue(mv.ObjectId, out var r)) break;
                var to = mv.Ride ? r.Ridee : r.Pc;
                if (to == null) break;
                var rec = SyncRecord.From(mv.Record, Tracker.Profile);
                if (!LiveSession.NoPlayout) to.States.Playout ??= pcPlayout;
                if (mv.Early) to.States.ReceiveEarly(rec); else to.States.Receive(rec);
                if (pathTraceOn && LivePathTrace.On) LivePathTrace.Event(3, mv.ObjectId, new Vector3(rec.Time, rec.State, rec.Move == System.Numerics.Vector2.Zero ? 0 : 1), (float)pcPlayout.Delay);
                if (rec.State == RemotePcStates.StateFallDamage && LiveSession.LiveCheck)
                    GD.Print($"live: other player {r.Name} fall damage state at {mv.Position}");
                if (++movedSeen <= 3 || movedSeen % 100 == 0) if (LiveSession.LiveCheck)
                    GD.Print($"live: other player {r.Name} moved #{movedSeen} to {mv.Position} yaw {mv.YawDegrees}, state {to.States.Cur}, {to.States.Snaps} snap(s) (last {to.States.LastSnap:0}), {to.States.Smoothed} smoothed, playout {pcPlayout.Delay * 1000:0} ms");
                break;
            case UserStatEvent st:
                // OnStat (vfunc_74 -> FUN_141992230): an hp change shows the member's bar
                if (!users.TryGetValue(st.Stat.ObjectId, out var su)) break;
                if (st.Stat.TryGet(PcStat.Health, out long hpMax, out long hpCur))
                {
                    // PC::vfunc_90 -> SetStat(2, 4) -> PCBase::SetCurrentStat (pcbase.cpp:2375-2380): a changed
                    // current saves the old one (m_unk_508)
                    if (hpCur != su.HpCur) su.HpPrev = su.HpCur;
                    su.HpMax = hpMax; su.HpCur = hpCur;
                    if (su.Pvp.HasPoint) PvpPcHpChanged?.Invoke(su.CharacterId, hpCur, hpMax);
                }
                foreach (var (id, v) in st.Stat.Values)
                    for (int k = 0; k < 3; k++) SetStat(su, k, id, v[k]);
                su.RideeBar?.Stat(su.HpCur, su.HpMax);   // the global client's OnStat (@gms 0x140c12720): the battle mount shows its rider's hp
                EnsureBar(su)?.Stat(su.HpCur, su.HpMax);
                SyncTargetBar(su);
                break;
            case UserBattleEvent bat:
                // OnUserBattle -> SetEmotion, skipped in StateWaitingSelect (GetCurStateId() != 0xe, scenestategame.cpp:3276):
                // the change guard (pcbase.cpp:1268) runs UpdateHpBar only on a change. The ridee's emotion (spRidee) shows
                // nothing (its group 1001 stands on Idle_A for both keys, stateidle.cpp:518-531), and the own target's
                // (FUN_141bd3620, the portrait PC) is PortraitView.SetBattle.
                if (!users.TryGetValue(bat.ObjectId, out var sb)) break;
                if (sb.Pc.States.Cur != 0xe) SetEmotion(sb, bat.Emotion);
                break;
            case UserStateEvent us:
                // OnUserState (scenestategame.cpp:5759-5771): vfunc_59(state) twice, or vfunc_137 after state 12
                if (users.TryGetValue(us.ObjectId, out var uu) && uu.Pc.States.UserState(us.State, uu.HpCur, uu.HpMax)) PcDied(uu);
                break;
            case UserDeadEvent ud:
                // OnDeadUser (scenestategame.cpp:6533-6544): a set flag is FUN_141661ba0(1), then vfunc_137, which sets
                // m_nFF4 and, with a confirm count, m_n10f0 when it ran (pc.cpp:4597-4599)
                if (!users.TryGetValue(ud.ObjectId, out var du)) break;
                if (ud.Flag) du.Death.Revival.Flag = true;
                if (du.Pc.States.Die(du.HpCur)) PcDied(du);
                SyncTargetBar(du);   // the target bar reads PCBase's death live; ours is a copy
                break;
            case UserRevivalEvent rv:
                // OnRevival (scenestategame.cpp:7387-7409): FUN_141661ba0(flag), FUN_14166ce50(0); the 0x18 state is the own
                // player's only; then any revived PC's FUN_141661370(1, UserRevivalInvincibleTick, 100000004)
                if (!users.TryGetValue(rv.ObjectId, out var vu)) break;
                vu.Death.Revival.Flag = rv.Flag != 0;
                vu.Pc.States.SetDead(false);
                SyncTargetBar(vu);
                StartInvincible(vu);
                break;
            case UserRevivalConfirmEvent rc:
                // OnRevivalConfirm (scenestategame.cpp:7356): m_n10ec and m_n10e8 for any PC (expired in _Process); the effect is MyPC's
                if (users.TryGetValue(rc.ObjectId, out var cu)) cu.Death.Revival.Confirm(rc.EndTick, rc.Count);
                break;
            case UserTombstoneEvent tb:
                // OnTombstone (scenestategame.cpp:9644) -> PC::FUN_14165d300 (pc.cpp:3464): the tomb's hit or break
                // and its bar's stage, after FUN_140ade030's hit sound (relation 3: not the local player, so no event voice).
                // The pet part (state 1 and the system sound 02100201) runs in LiveSession (NpcLayer.PetTombHit, PetTombSound).
                if (users.TryGetValue(tb.ObjectId, out var tu)) tu.Death.Hit(tb.Kind, tb.Value, tb.Hitter, World.FieldContents.Constants(packs), ViewerPosition, HitSoundRand);
                break;
            case RegionSkillRemovedEvent regionGone: RegionSkillRemoved?.Invoke(regionGone.RegionId); break;
            case SkillDamageEvent dmg:
                // Each target's record runs its hit function at the packet (PC / CNpc vfunc_33 cast, vfunc_34 dot,
                // vfunc_35 splash: invoke effects, reaction, hit sound, vibrate, death, vfunc_113), whose damage part
                // (FUN_141671c20 pcbase.cpp:3922, OnDotDamageRecord :3958, OnSplashDamageRecord :3970: vfunc_112, the
                // kill count) needs the attack's HasDamage and a hit; the gates are Ms2.Ui.Skills.HitRecordGate's.
                bool byLocal = dmg.Damage.OwnerId == Tracker.SelfObjectId;
                if (HitLatencyTrace.On && byLocal) HitLatencyTrace.Row($"dmg{dmg.Damage.Mode}", dmg.Damage.CastUid, dmg.Damage.AttackPoint, dmg.Damage.Targets.Count > 0 ? dmg.Damage.Targets[0].TargetId : 0);
                bool objectsFilled = false;   // magicObjects filled for this packet (HitPushOf, OnDamageHitEffects)
                // what the owner id finds (WorldService::FUN_141bd1200, FindObjectById + DynamicCast<PCBase>): the hit
                // sound's attack material and relation (CDamageRecord::GetAttackMaterial, skillrecord.cpp:580-602; the
                // owner's kind, NpcHitSound.Owner): a PC, an npc, a pet (kind 2 for the own PC's, else 4), a ridee (its
                // rider's kind). The other PCBase objects that are neither are no owner a server can name: a CGuideObject
                // takes its owner PC's id (CGuideObject::vfunc_124, cubecraft_1.cpp:366), so the id finds the PC.
                // each lookup only when the ones before it found nothing (Owner reads petOwner only for an npc, rider only
                // for neither)
                bool ownerPc = byLocal || users.ContainsKey(dmg.Damage.OwnerId);
                bool ownerNpc = !ownerPc && npcs.Contains(dmg.Damage.OwnerId);
                var owner = Ms2.Ui.Skills.NpcHitSound.Owner(ownerPc, ownerNpc, ownerNpc ? npcs.PetOwnerOrNone(dmg.Damage.OwnerId) : -1,
                    ownerPc || ownerNpc ? -1 : RiderOf(dmg.Damage.OwnerId), Tracker.SelfObjectId);
                int ownerWeapon = owner == Ms2.Ui.Skills.HitOwner.Pc ? OwnerWeaponMaterial(dmg.Damage.OwnerId, byLocal) : -1;
                bool ownerBoss = owner == Ms2.Ui.Skills.HitOwner.Npc && npcs.CasterKind(dmg.Damage.OwnerId) == Ms2.Audio.SoundMusicEffectState.CasterBoss;
                if (dmg.Damage.Mode is 1 or 3 or 5 or 6) ReactToHits(dmg.Damage);   // PC::vfunc_33 (pc.cpp:885), vfunc_34 (:968), vfunc_35 (:1010)
                if (dmg.Damage.Mode == 7) { ReleaseGrabbed(dmg.Damage.TargetId, dmg.Damage.Released); break; }   // no records, numbers or magics
                if (dmg.Damage.Mode == 8) { OnLinkMagic(dmg.Damage); break; }   // FUN_14171e9a0: the link magics only
                int mode = dmg.Damage.Mode;
                // the own hits whose spark, flash and shake played at the hit check ("Instant hit feedback"); with none
                // kept (the option off) the reply reads no clock and scans nothing
                ulong played = byLocal && mode == 1 && !predictedHits.IsEmpty ? PredictedOf(dmg.Damage) : 0;
                if (mode is 1 or 3 or 5 or 6 && Ms2.Ui.Skills.HitRecordGate.Built(dmg.Damage, RegionSkillOf, hasLevel ??= HasSkillLevel))
                {
                    attackOf ??= (s, l, m, a) => SkillDamage?.Get(s, l, m, a);
                    // the record's attack (GetAttackData): a dot's has none here (its sound is its buff's, PlayRecordSounds)
                    var recordAttack = mode == 3 ? null : Ms2.Ui.Skills.NpcHitSound.RecordAttack(dmg.Damage, RegionSkillOf, attackOf);
                    var kind = mode == 1 ? NpcHitKind.Cast : mode == 3 ? NpcHitKind.Dot : NpcHitKind.Splash;
                    // a mode 5 target npc with property tag 0x1d and no anchors ends the packet (RecordsReached)
                    int reached = RecordsReached(dmg.Damage);
                    for (int ti = 0; ti < reached; ti++)
                    {
                        var t = dmg.Damage.Targets[ti];
                        if (!Ms2.Ui.Skills.HitRecordGate.Runs(mode, t.Hits.Length)) continue;
                        if (Ms2.Ui.Skills.HitRecordGate.Damages(mode, recordAttack, t.Hits.Length))
                        {
                            npcs.Damaged(t.TargetId, byLocal);
                            // vfunc_112's first part (pcbase.cpp:2870-2875), which FUN_141671c20 / OnDotDamageRecord /
                            // OnSplashDamageRecord run before CNpc's death block: a record of the own PC hands the target to
                            // the kill counter (UIKillCount::OnNpcKilled).
                            if (KillCountOf?.Invoke() is { } killCount
                                && npcs.KillTarget(t.TargetId, out long killPrev, out long killCur, out bool killDead, out int killLevel))
                                killCount.OnHitRecord(dmg.Damage.OwnerId, Tracker.SelfObjectId, true, killPrev, killCur, killDead,
                                    OwnLevel?.Invoke() ?? 0, killLevel);
                            // vfunc_112 of the target: the target HP bar (PCBase / CNpc / MyPC, UpperHpBarController.Damaged)
                            TargetBar()?.Damaged(t.TargetId, dmg.Damage.OwnerId, Tracker.SelfObjectId);
                            if (t.TargetId == Tracker.SelfObjectId && Ms2.Ui.Skills.NpcVibrate.TotalDamage(t.Hits) < 0) OwnDamaged?.Invoke();
                            // PCBase::vfunc_112 goes through vfunc_80: a local hit makes the member's bar, then shows it
                            if (users.TryGetValue(t.TargetId, out var barHit)) EnsureBar(barHit)?.Hit(byLocal);
                        }
                        // the hit function's invoke effects (PC::vfunc_33 pc.cpp:891-893, vfunc_35 :1016; CNpc's alike):
                        // event 1 for a cast or splash whose attack has them, the dot's own for vfunc_34
                        PlayHitInvokeEffects(t.TargetId, mode, recordAttack);
                        // the death push's record inputs (CNpc::vfunc_33 / vfunc_35); a dot (vfunc_34) has none
                        var push = kind != NpcHitKind.Dot && npcs.Contains(t.TargetId)
                            ? HitPushOf(dmg.Damage, t.TargetId, ref objectsFilled) : default;
                        npcs.Hit(t.TargetId, kind, Ms2.Ui.Skills.NpcVibrate.TotalDamage(t.Hits), byLocal, owner,
                            recordAttack, push, ownerBoss, ownerWeapon, ti < 64 && (played & (1UL << ti)) != 0);
                        // PC::vfunc_33 / 34 / 35 end with vfunc_113 (pc.cpp:963, :1006, :1086): the bush fade delay
                        if (users.TryGetValue(t.TargetId, out var hit)) hit.HitTick = Math.Max(1u, (uint)Time.GetTicksMsec());
                        else if (t.TargetId == Tracker.SelfObjectId) OwnHit((uint)Time.GetTicksMsec());   // MyPC::vfunc_113
                        PlayRecordSounds(dmg.Damage, t, owner, byLocal, ownerBoss, ownerWeapon);
                    }
                }
                // mode 4 plays the owner's buff's invoke effect before its numbers (FUN_14171d820, scenestategame.cpp:5697)
                Ms2.Ui.Hud.DamageNumbers.InvokeBuff(dmg.Damage, isObject ??= Tracker.HasObject, buffsOf ??= BuffsOf);
                // the hit effects aim first: a tag 0x11 npc's aimed point is its record's number point (FUN_14171cdf0)
                // a mode 1 record's picks may wait for a later frame's pick budget, its numbers with it (PickCarry)
                if (dmg.Damage.Mode == 1) (damageCarry ??= new(runDamageHits ??= RunDamageHits)).Add((dmg.Damage, objectsFilled, played));
                else RunDamageHits((dmg.Damage, false, 0), 0);
                PlayTamingMisses(dmg.Damage);
                OnRemoteMagics(dmg.Damage);
                break;
            case UserBuffEvent ub:
                // OnBuff for another player or an npc (FUN_141bd1200 finds both); the own PC's list took it at once
                if (ub.Buff.OwnerObjectId == Tracker.SelfObjectId) { if (ub.Buff.Mode == Ms2.Net.Packets.BuffPacket.Remove) ownRemovals.Drained(ub.Buff.Key); }
                else if (users.TryGetValue(ub.Buff.OwnerObjectId, out var rb)) rb.Buffs.Apply(ub.Buff);
                else if (npcBuffs.TryGetValue(ub.Buff.OwnerObjectId, out var nb)) nb.Apply(ub.Buff);
                break;
            case SkillUsedEvent used: OnSkillUse(used.Use); break;
            case SkillSyncedEvent ss: OnSkillSync(ss.Sync); break;
            case SkillCancelledEvent sc: OnSkillCancel(sc); break;
            case NpcHpEvent hp:
                npcs.SetHp(hp.ObjectId, hp.Current, hp.Max);
                if (hp.Max > 0 && hp.Current <= 0) LiveSession.Instance?.InteractNpcs?.SetDead(hp.ObjectId, true);
                break;
            case NpcAttackSpeedEvent asp: npcs.SetAttackSpeed(asp.ObjectId, asp.Current); break;
            case NpcMoveSpeedEvent ms: npcs.SetMoveSpeed(ms.ObjectId, ms.Current); break;
            case NpcStanceEvent st:
                npcs.Stance(st.ObjectId, st.Battle);
                if (LiveSession.LiveCheck) GD.Print($"live: npc {st.ObjectId} emotion {(st.Battle ? 1 : 0)}");
                break;
            case NpcAddedEvent na:
                if (npcs.Placed(na.Npc.ObjectId) != null) hitEffects.Remove(na.Npc.ObjectId);
                SpawnCost.Enter(SpawnCost.Part.Pet);
                npcs.Add(na); NpcsAdded++;
                SpawnCost.Leave();
                AddNpcBuffs(na.Npc);
                // the talkable byte FieldAddNpc reads (FUN_14174a560, scenestategame.cpp:3561) for InteractNpcAction
                LiveSession.Instance?.InteractNpcs?.Add(na.Npc.ObjectId, npcTable.Find(na.Npc.NpcId), na.Npc.Talkable,
                    new Vec3(na.Npc.Position.X, na.Npc.Position.Y, na.Npc.Position.Z));
                if (na.Pet != null && npcs.Placed(na.Npc.ObjectId) != null) PetAdded?.Invoke(na.Pet);   // OnFieldAddPet after OnObjectCreated (scenestategame.cpp:9710-9731)
                break;
            case PetTamingEvent pt: npcs.SetPetKind(pt.PetId, pt.Kind); tamings?.Sync(pt.PetId, pt.Kind, pt.Point); break;
            case NpcRemovedEvent nr:
                damageCarry?.FlushBoxOnly();   // the records read before the death or removal run first (PickCarry)
                if (nr.Pet) PetRemoving?.Invoke(nr.ObjectId);   // before the removal, which takes the pet's owner and hide reasons
                npcs.Remove(nr.ObjectId, nr.Dead);
                if (!nr.Dead) tamings?.Remove(nr.ObjectId);    // CPet's teardown: RemoveTamingBarEntity
                // FieldDeadNpc keeps the corpse's buffs and their keep effects (CNpc::vfunc_125 leaves the AdditionalCliList)
                if (!nr.Dead) DropNpcBuffs(nr.ObjectId);
                // the corpse stays an object (and keeps its throttle) until a later FieldRemoveNpc removes the body, or the field goes
                if (!nr.Dead) hitEffects.Remove(nr.ObjectId);
                if (!nr.Dead) NpcMagicOwnerRemoved(nr.ObjectId);
                if (nr.Dead) LiveSession.Instance?.InteractNpcs?.SetDead(nr.ObjectId, true);
                else LiveSession.Instance?.InteractNpcs?.Remove(nr.ObjectId);
                break;
            case NpcSoundEvent ns:
                // OnPlayNpcSound (scenestategame.cpp:7302-7310): FindNpcById, then PlayVoiceAt at the npc's position
                if (npcs.ClientPosition(ns.Sound.ObjectId) is { } mouth) World.NpcTalk.PlayVoiceAt(ns.Sound.Voice, new Vector3(mouth.X, mouth.Z, -mouth.Y));
                break;
            case NpcMovedEvent nm:
                npcs.Move(nm);
                {
                    var mp = nm.Sync.Position.ToVector3();
                    LiveSession.Instance?.InteractNpcs?.Move(nm.Sync.ObjectId, new Vec3(mp.X, mp.Y, mp.Z));
                }
                break;
        }
    }

    int movedSeen;

    /// <summary>The own tag areas for the other players' tombs (WorldService m_3f0, <see cref="Ms2.Ui.Hud.TombTagPass"/>).</summary>
    public readonly Ms2.Ui.Hud.TombTagPass TombTags = new();
    Ms2.Ui.Hud.TombTarget[] tombTargets = new Ms2.Ui.Hud.TombTarget[8];
    readonly List<Ms2.Ui.Hud.TombHit> tombHits = new();
    int? tombPkField;
    int tombPkMode;

    readonly List<Ms2.Ui.Hud.BreakableHit> markerHits = new();

    /// <summary>
    /// WorldService::FUN_141bc3560's named sensors' loop (worldservice_1.cpp:9262-9316), before the tombs' with the same areas:
    /// the field's breakable markers (LiveSession.Breakables, in field space as the field entities), each hit sending the
    /// Breakable request (0x27), after the marker's hit sound (<see cref="PlayTagHitSound"/>).
    /// </summary>
    void RunMarkerTags()
    {
        var live = LiveSession.Instance;
        if (live == null) return;
        if (TombTags.RunMarkers(live.Breakables, markerHits) == 0) return;
        foreach (var h in markerHits)
        {
            PlayTagHitSound(h.HitSound, h.Position);   // FUN_140ade030(1, 1) before the packet (worldservice_1.cpp:9301)
            live.SendBreakable(h.Request);
        }
    }

    readonly List<Ms2.Ui.Hud.VibrateHit> vibrateHits = new();

    /// <summary>
    /// WorldService::FUN_141bc3560's vibrate objects' loop (worldservice_1.cpp:9181-9240), the first of the pass: the field's
    /// vibrate objects (LiveSession.Vibrates, in field space; a map weapon cube's is skipped until its weapon's respawn tick,
    /// :9194-9199), each hit sending the Vibrate request (0x26) with the local player's position, then PlayHitSound (:9236-9245) of the area's level (else the own weapon's), the object's
    /// SoundMaterial, relation 1, at the object's current position (client space, z up), at VolumeMyPcToObject.
    /// </summary>
    void RunVibrateTags()
    {
        var live = LiveSession.Instance;
        if (live == null || live.Vibrates.Count == 0) return;
        var own = live.OwnPlayer;
        if (own == null || !IsInstanceValid(own)) return;
        var g = own.GlobalPosition;
        if (TombTags.RunVibrates(live.Vibrates, new System.Numerics.Vector3(g.X, -g.Z, g.Y), vibrateHits, live.FieldCubeCells(), live.ServerTick) == 0) return;
        float volume = Ms2.Ui.Hud.VibrateHit.Volume(World.FieldContents.Constants(packs));
        foreach (var h in vibrateHits)
        {
            live.SendVibrate(h.Request);
            int level = h.AttackMaterial(FieldAudio.OwnWeapon);
            var at = new Vector3(h.Position.X, h.Position.Z, -h.Position.Y);
            bool played = FieldAudio.Instance?.PlayHitSound(level, h.HitSound, 1, at, volume, ViewerPosition, HitSoundRand) ?? false;
            if (LiveSession.LiveCheck) GD.Print($"vibrate tags: hit sound attack {level} defence {h.HitSound} relation 1 volume {volume:F2} played {played}");
        }
    }

    /// <summary>
    /// WorldService::FUN_141bc3560's tomb loop (worldservice_1.cpp:9319-9375), run from the world tick only while an area is
    /// registered: every other PC's standing tomb, at its node's place in client space (z up, unrotated: PC::FUN_14165cac0 places
    /// it at the PC); each hit sends the Tombstone request (0x2A). A tomb is skipped while its PC is hostile to the local player
    /// (PC::vfunc_122 @0x14165f5d0 via <see cref="PcHostileToOwn(Remote)"/>), after the tomb's hit sound
    /// (<see cref="PlayTagHitSound"/>).
    /// </summary>
    void RunTombTags()
    {
        int n = 0;
        foreach (var (id, r) in users)
        {
            var tomb = r.Death.Tomb;
            if (tomb == null || !IsInstanceValid(tomb) || !tomb.IsInsideTree() || tomb.State == null) continue;
            if (n == tombTargets.Length) Array.Resize(ref tombTargets, n * 2);
            var g = tomb.GlobalPosition;
            tombTargets[n++] = new Ms2.Ui.Hud.TombTarget(id, PcHostileToOwn(r), tomb.State, new System.Numerics.Vector3(g.X, -g.Z, g.Y), System.Numerics.Vector3.Zero);
        }
        int hits = TombTags.RunTombs(new ReadOnlySpan<Ms2.Ui.Hud.TombTarget>(tombTargets, 0, n), tombHits);
        Array.Clear(tombTargets, 0, n);
        if (hits == 0) return;
        foreach (var h in tombHits)
        {
            PlayTagHitSound(h.HitSound, h.Position);   // FUN_140ade030(1, 1) before the packet (worldservice_1.cpp:9367)
            LiveSession.Instance?.SendRevival(h.Request);
        }
    }

    readonly List<HomeActionBallHitRequest> ballKicks = new();

    /// <summary>
    /// WorldService::FUN_141bc3560's movers loop (worldservice_1.cpp:9378-9391), after the tombs': the home balls against the
    /// first registered area (<see cref="Ms2.Ui.Hud.TombTagPass.RunMovers"/>), with the own player's position in client space;
    /// each kick sends HomeAction (7, 3) (CUGCBallObject::FUN_140ded420, ugcballobject.cpp:107-132).
    /// </summary>
    void RunBallTags()
    {
        var balls = World.FieldContents.Current?.UgcBalls?.Manager;
        if (balls == null || balls.Count == 0) return;
        var live = LiveSession.Instance;
        var own = live?.OwnPlayer;
        if (own == null || !IsInstanceValid(own)) return;
        var g = own.GlobalPosition;
        ballKicks.Clear();
        if (TombTags.RunMovers(balls, new System.Numerics.Vector3(g.X, -g.Z, g.Y), ballKicks) == 0) return;
        foreach (var k in ballKicks) live.SendHomeAction(k);
        ballKicks.Clear();
    }

    /// <summary>
    /// CBreakableObject::FUN_140ade030(1, 1) (breakableobject.cpp:233) for a tag area's hit on a tomb or a field marker
    /// (worldservice_1.cpp:9301, :9367): PlayHitSound of attack material 1 and the object's SoundMaterial, relation 1 (the
    /// local player's hit), at VolumeMyPcToBreakableObject, at the object's place (client space, z up).
    /// </summary>
    void PlayTagHitSound(int soundMaterial, System.Numerics.Vector3 clientPosition)
    {
        float volume = Ms2.Ui.Hud.Tombstone.HitVolume(1, World.FieldContents.Constants(packs));
        var at = new Vector3(clientPosition.X, clientPosition.Z, -clientPosition.Y);
        bool played = FieldAudio.Instance?.PlayHitSound(1, soundMaterial, 1, at, volume, ViewerPosition, HitSoundRand) ?? false;
        if (LiveSession.LiveCheck) GD.Print($"tomb tags: hit sound attack 1 defence {soundMaterial} relation 1 volume {volume:F2} played {played}");
    }

    const double MaxFrameDt = 0.25;

    /// <summary>The playout clock of the other PCs' sync records (<see cref="RemotePcStates.Playout"/>), one for the field's
    /// connection: a deliberate departure from the client, which pushes each record as it is read; 0 delay on a steady
    /// connection, so the records then play as in the client.</summary>
    readonly PlayoutClock pcPlayout = new();

    static readonly bool pathTraceOn = !string.IsNullOrEmpty(TestHooks.Env(Hook.LIVE_PATH_TRACE));
    /// <summary>MS2_LIVE_PATH_TRACE: the own player and the other players as drawn this frame (<see cref="LivePathTrace"/>).</summary>
    void TracePaths()
    {
        LivePathTrace.Frame();
        if (LiveSession.Instance?.OwnPlayer is { } me && IsInstanceValid(me)) LivePathTrace.Row(0, 0, me.GlobalPosition, (me.Mount?.Visual ?? me.Visual).Rotation.Y);
        foreach (var (id, a) in users)
            if (a.Visual != null && IsInstanceValid(a.Visual)) LivePathTrace.Row(1, id, a.Visual.GlobalPosition, a.Visual.Rotation.Y);
    }

    /// <summary>The PC playout's delay now, in seconds.</summary>
    public double PcPlayoutDelay => pcPlayout.Delay;

    public override void _Process(double delta)
    {
        // WorldService::OnTick (worldservice_1.cpp:9679-9703) passes the delta uncut; as the own player's Step, only a frame
        // longer than a quarter second (a field load) is cut, so every PC steps the same time
        float dt = (float)System.Math.Min(delta, MaxFrameDt);
        damageCarry?.Pump();   // the records that waited for the pick budget first, in order, before this frame's
        DrainFrame();
        // PCBase::vfunc_53 for each PC, once per drawn frame with that frame's time (the local player's step)
        // and PC's update for each (pc.cpp:4468-4470): FUN_1416615f0, the invincible blink and end, then FUN_141661ac0, the
        // confirm count expiring at its end tick
        uint now = (uint)Time.GetTicksMsec();
        uint tick = (uint)(LiveSession.Instance?.ServerTick ?? 0);
        // the markers' Update(GetTickCountMs2()) (worldservice_1.cpp:9650-9655): the fades and the move cycles, before the PCs
        // step and ride them (the actor loop, gameobject.cpp:307-312); done already when the field's MarkerStep ran first
        LiveSession.Instance?.Breakables.UpdateOnce(Engine.GetProcessFrames(), now, unchecked((int)tick));
        var forceRegions = ForceRegionsOf();
        pcPlayout.Tick(dt);
        foreach (var a in users.Values)
        {
            GiveForceZones(a, forceRegions);   // FUN_141bc8420's zones, read in each PC's move (pcbase.cpp:1771-1775)
            a.Pc.Tick(dt);
            if (a.Ridee != null) TickRide(a, dt);
            if (a.Invincible.Blink.Active && a.Invincible.Tick(now, a.Visual)) a.Invincible.End(a.Visual, RegionFx);
            a.Death.Revival.Expire(tick);
        }
        if (pathTraceOn && LivePathTrace.On) TracePaths();
        TickOptimizer(dt);   // COptimizer::Update (optimizer.cpp:158), the world tick's
        TickBuffEffects(dt);
        TickRemoteMagics(now);
        LiveSession.Instance?.Vibrates.Update(tick);   // the world tick's vibrators (worldservice_1.cpp:9243-9250)
        if (TombTags.Count > 0) { RunVibrateTags(); RunMarkerTags(); RunTombTags(); RunBallTags(); TombTags.End(); }
        CodiTick(dt);
        SetNameTick(dt);
        var npcFrame = new NpcFrame(this, dt);
        Ms2.Net.Replay.ActorFrame.Run(ref npcFrame);   // npcs.Process, then their buff lists (TickNpcBuffs)
        UpdateFieldHides(now);
        FillForceZones();   // FUN_141bc8420's npc zones
        combat.Process(dt);
    }

    /// <summary>CInstrumentManager::vfunc_buddy_4 / vfunc_buddy_7 (instrumentmanager.cpp:294-320): the PC with this character id that
    /// is in StatePlayInstrument runs FUN_140ddfc00 again, so the block list picks the PLAY_ or MUTE_ effect variants.</summary>
    public void RefreshInstrumentEffectsByCharacter(long characterId)
    {
        foreach (var r in users.Values)
        {
            if (r.CharacterId != characterId || r.Pc == null) continue;
            if (r.Pc.States.Cur == Ms2.Net.Replay.RemotePcStates.StatePlayInstrument) r.Pc.InstrumentFx.Refresh();
        }
    }

    /// <summary>Looks up a remote PC by character id for CFishingGuideObject line/visibility sync (zero allocation).</summary>
    public bool TryFishingPc(long characterId, out Node3D root, out Node3D visual, out int fishingSub, out bool optimalHidden)
    {
        foreach (var r in users.Values)
        {
            if (r.CharacterId != characterId || r.Root == null || !IsInstanceValid(r.Root)) continue;
            root = r.Root;
            visual = r.Visual;
            fishingSub = r.Pc.States.Cur == Ms2.Net.Replay.RemotePcStates.StateFishing ? r.Pc.States.Sub : 0;
            optimalHidden = r.Pc.OptimalModelHidden;
            return true;
        }
        root = null;
        visual = null;
        fishingSub = 0;
        optimalHidden = false;
        return false;
    }

    /// <summary>OnStateFishingData (@0x14173b080): updates a remote PC's fishing state/sub when known.</summary>
    public void SetRemoteFishingState(int objectId, int state, int sub, int rodItemId)
    {
        if (TakeUser(objectId, out var r) && r.Pc != null)
            r.Pc.States.EnterFishingFromPacket(state, sub, rodItemId);
    }

    /// <summary>StateFishing::EquipRod (@0x140ddb740, statefishingdata.cpp:464-492): equips the real rod item on layer 5.</summary>
    static void AttachFishingRod(Remote r, int rodItemId)
    {
        r.Baked?.Unbake();
        r.Pc?.FishingModels.Enter(rodItemId);
    }

    /// <summary>StateFishing::vfunc_5 (@0x140dda770, statefishingdata.cpp:233-238): removes the held rod on layer 5.</summary>
    static void DetachFishingRod(Remote r)
    {
        r.Pc?.FishingModels.Exit();
    }
}

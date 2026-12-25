using Godot;
using Ms2.Formats.World;
using Ms2.Quest;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2Godot.Ui;

namespace Ms2Godot.World;

/// <summary>
/// The overhead emoticons of the field's npcs (UIEmoticon): the uiemoticon movie runs once, as the client's HUD entity
/// does, and <see cref="EmoticonController"/> keeps one emoticon_entity_body clip per npc in it.
/// - Spawn: CNpc's spawn makes the entity (UIEmoticon::SpawnNpc, the friendly npcs only); the actor leaving the field
///   releases it (UIHudEntityManager::Release), and its clip waits in the pool for the next one.
/// - The actor: its add (GameObject::vfunc_12) comes before the spawn, so the spawn's vfunc_83 passes its ProgressiveLoading
///   test. The entity's OnAdded adds the model (ActorAddedMessage queued) before its abstract OnCreate ends and the
///   gameobject.flat's PreloadAssets queues the EntityPreloadRequest (EntityManager PreloadEntityAssets); the spawn
///   (CNpc::vfunc_10) runs only on the preload response's EnterWorld (OnAssetsLoaded, SendEntityEnterWorldNotification).
///   Here the npc's body being placed is the add (the live field's stand-in body for an npc with no model counts), and the
///   spawn follows it on the same frame.
/// - Every frame (UIHudEntity::vfunc_15): CNpc::vfunc_53's quest tick (once a second for an npc with quests), then each
///   clip at the npc's "Eff_UI" dummy (Entity::vfunc_10; the npc's position without one) projected to the stage, with the
///   camera-pitch shift (FUN_1412762d0) and the npc offset (OffsetNpcEmoticon).
/// - Distance: from the local player, as the name tags measure it (<see cref="NpcPresence"/>), against
///   EmoticonVisibleDistance.
/// - The talk scene (<see cref="MovieLayers.InTalk"/>) shows the status kind only, and the Emoticon layer
///   (CommonDepth 4) hides them all with the field's layers. The talk's name tag (NpcTalk mode 3 sub 1) makes the talk
///   npc's emoticon that kind with its text; a page shown drops it unless the last mode 3 packet was that name tag
///   (<see cref="NpcTalk"/>).
/// - The quest kind comes from the character's quest records through <see cref="NpcTalk.QuestMark"/> (offline the
///   sandbox's, live the session's QuestBook).
/// - An officer npc kind (fameDef.xml's officerNpcKind) shows its alliance's symbol movie (<see cref="FameTable"/>).
/// - The npcs' chat balloons (UIChatBalloon, <see cref="ChatBalloonController"/>) share the layer: one balloon actor per
///   npc, its entity made on first use by CNpc::vfunc_85 (<see cref="ChatBalloonController.NpcBalloon"/>), which the
///   emoticon's hide test asks for each frame (<see cref="EmoticonController.Actor.Balloon"/>). The balloon sits in
///   CommonDepth ChatBalloon (7).
/// - The players' chat balloons (a live field): the own PC and the remote layer's players get a balloon actor each,
///   kept by object id as the client's PC map m_118 is; a chat line shows over its speaker through
///   <see cref="ChatSpeakerBalloon"/> (UIMessengerBrowser::ShowChatBalloon, wired from the HUD's chat). A PC's balloon is
///   PC::vfunc_85 (<see cref="ChatBalloonController.PcBalloon"/>), its offset OffsetPcChatballoon (the PC constructor's
///   m_f168, pc.cpp:661), its picture the PC's profile image (FUN_141028be0(id, picture, 1)).
/// - The idle monologues (<see cref="NpcMonologue"/>): each npc's frame runs CNpc::UpdateMonologue, which shows a
///   &lt;monologue&gt; of the npc's scripts in its balloon. A mob is a CNpc as well (FieldAddNpc), so the live field's mobs
///   run it too (345 mob rows have monologues); the offline field's region spawn previews (Mob) are not client objects and
///   get none.
/// - The special npc lines (NpcTalk mode 10 sub 1, OnTalkPacket uitalkcinematic.cpp:1054): the npc's balloon is kept and the
///   packet script's first line shown in it (the npc by the packet's field object id; the client names the field m_name, the
///   decomp's guess for CScriptContent +0x18, which is m_text). The mode's other subs are the special npc's own talk page,
///   which <see cref="NpcTalk"/> shows (SpecialNpcTalk).
/// - A PC's worn chat balloon gem (PCGemEquip) is gated by PC::CanUseItem (<see cref="PcItemUse"/>) as the client gates
///   FUN_1412712e0 / FUN_141270740: the packet record's expiry and binds, the data's PC bang / vip / wedding flags against
///   the owner's state from its add packet.
/// </summary>
public sealed partial class NpcEmoticons : CanvasLayer
{
    sealed class Npc
    {
        public FieldNpcs.Placed Placed;
        public EmoticonController.Actor Actor;
        public ChatBalloonController.Actor Balloon;
        public NpcMonologue.Npc Monologue;
        /// <summary>A pet's voice state, made at its first voice line (<see cref="PetVoiceLine"/>).</summary>
        public Ms2.Ui.Items.PetVoice.Pet Voice;
        public bool Spawned;
        /// <summary>The quest mark asked for again every second (made once, as the tick runs every frame).</summary>
        public Func<NpcQuestMarks.Mark> Quest;
    }

    sealed class Pc
    {
        public int Id;          // the object id it is kept under
        public ChatBalloonController.Actor Balloon;
        /// <summary>Another PC's profile picture actor (UIPopupProfileImage); null for the own PC (MyPC::vfunc_86 gives none).</summary>
        public PopupProfileImageController.Actor Profile;
        /// <summary>The picture key, character and <see cref="ProfileImages.Version"/> the balloon's path was made for.</summary>
        public string Picture; public long PictureChar; public int PictureVersion = -1;
        public string Name = "";
        public Node3D Root;
        public Func<Vector3> Anchor;
        /// <summary>The PC's worn gems (the chat balloon gem's skin, the buddy badge).</summary>
        public GemEquip Gems;
        /// <summary>The PC's side of the buddy badge (its couple effect system, PC m_spCouple11d8).</summary>
        public CouplePc Couple;
        /// <summary>The PC's emoticon actor (PC::vfunc_83's entity), made on first use.</summary>
        public EmoticonController.Actor Emo;
    }

    /// <summary>
    /// The couple effect systems' field (<see cref="ICoupleWorld"/>): the PCs by character id (FUN_141bd1530, the own one too),
    /// the field's limit content 0x400, the kept effects at a point, the BuddyBadge sends and the constants'
    /// CoupleEffectCheckTick and CoupleEffectCheckRadius (clientconstants.h:807-808; the client's defaults 5000 and 500).
    /// </summary>
    sealed class CoupleWorld : ICoupleWorld
    {
        readonly NpcEmoticons owner;
        CharEffectGems gems;

        public CoupleWorld(NpcEmoticons owner)
        {
            this.owner = owner;
            CheckTick = (uint)Math.Max(0, owner.constants.Int("CoupleEffectCheckTick", 5000));
            CheckRadius = owner.constants.Float("CoupleEffectCheckRadius", 500);
        }

        public CouplePc FindPc(long characterId)
        {
            foreach (var x in owner.pcOrder)
                if (x.Couple != null && x.Couple.CharacterId == characterId) return x.Couple;
            return null;
        }

        public bool CoupleEffectLimited => Ms2Godot.Net.LiveSession.Instance?.FieldHasLimitContent(0x400) ?? false;
        public int SpawnEffect(string effect, System.Numerics.Vector3 at) => Ms2Godot.Net.LiveSession.Instance?.SpawnKeptEffectAt(effect, at) ?? 0;
        public void RemoveEffect(int id) => Ms2Godot.Net.LiveSession.Instance?.StopKeptEffect(id);
        public void Send(Ms2.Net.Wire.IOutPacket packet) => Ms2Godot.Net.LiveSession.Instance?.SendBuddyBadge(packet);
        public uint CheckTick { get; }
        public float CheckRadius { get; }
        public uint Now => unchecked((uint)Time.GetTicksMsec());
        public CharEffectGems Gems => gems ??= CharEffectGems.Load(owner.assets.Packs);
    }

    CoupleWorld coupleWorld;
    EffectGems effectGems;

    readonly UiAssets assets;
    readonly ClientConstants constants;
    readonly NpcTalk talk;
    GameTables tables;
    readonly bool live;
    readonly Dictionary<FieldNpcs.Placed, Npc> npcs = new();
    readonly Dictionary<EmoticonController.Actor, Npc> byActor = new();
    readonly Dictionary<ChatBalloonController.Actor, Npc> byBalloon = new();
    readonly Dictionary<NpcMonologue.Npc, Npc> byMonologue = new();
    readonly NpcQuestMarks marks;
    readonly SortedDictionary<int, Pc> pcs = new();             // by object id, as WorldService m_118
    // pcs' values in that order, kept with each PC that comes or goes: the frame walks them (a SortedDictionary walk
    // allocates its stack each time)
    readonly List<Pc> pcOrder = new();
    readonly Dictionary<ChatBalloonController.Actor, Pc> byPcBalloon = new();
    // the spawn objects' balloons (CubeSpawnObject m_spAA8, the nest pets): their anchors, and the actors by object id
    readonly Dictionary<ChatBalloonController.Actor, Func<Vector3>> spawnAnchors = new();
    readonly Dictionary<int, ChatBalloonController.Actor> spawnBalloons = new();
    ChatSpeakerBalloon speakers;
    EmoticonController controller;
    MovieDialog movie;
    ChatBalloonController balloons;
    MovieDialog balloonMovie;
    PopupProfileImageController profiles;
    MovieDialog profileMovie;
    NpcMonologue monologue;
    /// <summary>The pets' voice line (CPet::FUN_140b114e0 / UpdateIdleTime) on the monologue's balloons and scripts.</summary>
    Ms2.Ui.Items.PetVoice petVoice;
    readonly Dictionary<Ms2.Ui.Items.PetVoice.Pet, Npc> byPetVoice = new();
    Camera3D camera;
    Field field;
    Viewport sizeSource;
    int nextId = 1;
    (int Id, FieldData Data) fieldData;
    double syncIn;
    float u = 1;

    /// <summary>The local player: the distance is measured from it.</summary>
    public Node3D Viewer;
    /// <summary>The controller (null when the movie did not load).</summary>
    public EmoticonController Controller => controller;
    /// <summary>The chat balloons' controller (null when the movie did not load).</summary>
    public ChatBalloonController Balloons => balloons;
    /// <summary>The chat lines' balloons over the players (null when the balloon movie did not load).</summary>
    public ChatSpeakerBalloon Speakers => speakers;
    /// <summary>The other players' profile pictures (null when the movie did not load).</summary>
    public PopupProfileImageController Profiles => profiles;
    /// <summary>The idle monologues' timers (null when the balloon movie did not load).</summary>
    public NpcMonologue Monologue => monologue;
    /// <summary>The npcs registered with the idle monologue timers: every npc with a balloon; only those with monologue
    /// lines make a clip, on their first line.</summary>
    public int MonologueNpcs => byMonologue.Count;
    /// <summary>The live field's layer, while it is in the tree (the HUD's chat shows its lines through it).</summary>
    public static NpcEmoticons Live { get; private set; }

    /// <summary>
    /// FUN_140b87ad0's step for one field PC (the own one too): its emoticon (PC::vfunc_83) as kind 3 with the card's movie,
    /// started. False when the PC is not here or the emoticon movie is not loaded.
    /// </summary>
    public bool ShowPcMicrogame(int objectId, string movie)
    {
        if (controller == null || !pcs.TryGetValue(objectId, out var x)) return false;
        x.Emo ??= new EmoticonController.Actor { ObjectId = objectId, IsPc = true, ActorAdded = true };
        return controller.ShowKind(x.Emo, Ms2.Ui.Hud.MicroGameRpsState.EmoticonKind, movie) != null;
    }

    /// <summary>FUN_140b87cc0's step for one field PC: its emoticon stopped (vfunc_3), when it has one.</summary>
    public void ClosePcMicrogame(int objectId)
    {
        if (controller != null && pcs.TryGetValue(objectId, out var x) && x.Emo != null) controller.StopActor(x.Emo);
    }
    /// <summary>The per-frame cost (quest ticks and placing, not the movie's own frame) in ms, summed, and the frames counted.</summary>
    public double FrameMs;
    public int Frames;

    /// <summary>
    /// <paramref name="spawned"/>: the sandbox's npcs; null for a live field, whose npcs come and go with the session's
    /// (FieldAddNpc / FieldRemoveNpc).
    /// </summary>
    public NpcEmoticons(UiAssets assets, ClientConstants constants, NpcTalk talk, IEnumerable<FieldNpcs.Placed> spawned)
    {
        this.assets = assets; this.constants = constants; this.talk = talk;
        Name = "NpcEmoticons";
        Layer = MovieLayerHost.WorldCanvasLayer(CommonDepth.ChatBalloon);   // the emoticons (4) and the chat balloons (7)
        marks = NpcTalk.QuestMarks(assets.Packs);
        live = spawned == null;
        Build();
        if (spawned != null) foreach (var n in spawned) Add(n);
        ReadPortraits();
    }
    public NpcEmoticons() { }

    /// <summary>
    /// COptimizer::LoadOptimization (@0x14161c490) runs once: JoinPath(GetOptionFolder(), "Optimization.xml")
    /// (optimizer.cpp:381), the folder GameOption.xml is in (GetOptionFolder "../../Config/" @0x1412755b0,
    /// unit_141274d10_uihelpers.cpp:401-404; GetOptionFilePath gameoption.cpp:1700), not the client's root.
    /// </summary>
    /// <summary>The PC model node's name the balloon anchor reads every frame.</summary>
    static readonly NodePath ModelPath = "Model";

    static readonly Lazy<bool> ProgressiveLoading = new(() =>
        Ms2.Formats.Options.Optimization.ProgressiveLoading(System.IO.Path.GetDirectoryName(GameOptions.FilePath)));

    void Build()
    {
        var tables = GameTables.Shared(assets.Packs, GameOptions.StringLanguage);
        this.tables = tables;
        var quests = NpcTalk.ClientQuests(assets.Packs);
        controller = new EmoticonController
        {
            VisibleDistance = constants.Float("EmoticonVisibleDistance", 2500),
            NpcOffset = constants.Float("OffsetNpcEmoticon", -30),
            PcOffset = constants.Float("OffsetPcChatballoon", -30),
            QuestOf = quests.Quest,
            // GetNpcMovieName (uiemoticon.cpp:125-126): IsOfficerNpc, then GetSymbolByOfficerNpc
            OfficerSymbol = k => tables.Fame.IsOfficerNpc(k) ? tables.Fame.GetSymbolByOfficerNpc(k) : null,
            ProgressiveLoading = ProgressiveLoading.Value,
            // uiemoticon.cpp:257: hidden in the cut scene sub scenes (FUN_1422b9ea0) and the talk (0x6200031)
            SceneHidesEmoticons = () => MovieLayerHost.Layers.InTalk || MovieLayerHost.Layers.InCutScene,
        };
        if (HudScene.GateTickMs != null) controller.TickMs = HudScene.GateTickMs;
        try
        {
            movie = new MovieDialog(assets, controller, StreamerView.Model(new UiModel(tables)), new Vector2(1280, 720));
            AddChild(movie);
        }
        catch (Exception e) { GD.PushWarning("emoticon movie: " + e.Message); controller = null; movie = null; }
        if (controller == null) return;
        balloons = new ChatBalloonController
        {
            Duration = constants.Int("ChatBalloonDuration", 5000),
            VisibleDistance = constants.Float("ChatBalloonDistance", 2000),
            DefaultImage = tables.CommonResource("DEFAULT_PROFILE_IMAGE_PATH"),
            DisplayMyBalloon = () => GameOptions.Current.CommunityOption.DisplayMyChatBalloon,
            DisplayOtherBalloon = () => GameOptions.Current.CommunityOption.DisplayOtherChatBalloon,
            ProgressiveLoading = ProgressiveLoading.Value,
            IsUpperTarget = IsOwnObject,
            // uichatballoon.cpp:200: shown in the field scene (0x620001d) and the cut scene sub scenes (FUN_1422b9ea0)
            SceneShowsBalloons = () => !MovieLayerHost.Layers.InTalk,
        };
        try
        {
            balloonMovie = new MovieDialog(assets, balloons, StreamerView.Model(new UiModel(tables)), new Vector2(1280, 720));
            AddChild(balloonMovie);
        }
        catch (Exception e) { GD.PushWarning("chat balloon movie: " + e.Message); balloons = null; balloonMovie = null; }
        if (balloons == null) return;
        if (HudScene.GateTickMs != null) balloons.TickMs = HudScene.GateTickMs;
        if (live) BuildProfiles(tables);
        speakers = new ChatSpeakerBalloon(balloons)
        {
            Distance = constants.Float("ChatBalloonDistance", 2000),
            LocalPlayer = () => { SyncPcs(); return MyPc()?.Balloon; },
            FindPc = name => pcs.Values.FirstOrDefault(p => p.Name == name)?.Balloon,
            Awaited = static name => Ms2Godot.Net.LiveSession.Instance?.AwaitsDress(name) ?? false,
            Talking = () => talk?.TalkingNpc != null,
            Status = () => GameOptions.Current.StatusOption,
            Common = tables.Common,
            ReplaceValueWords = t => tables.ReservedWords.ReplaceValueWords(t, StreamerView.ShownOwnName(Ms2Godot.Net.LiveSession.Instance?.Me.User?.Name)),
            SpeakerTurn = actor => { if (actor.IsMyPc && Viewer is Player p && IsInstanceValid(p)) p.OnChatSpeak(); },
            StreamerMode = static () => Settings.StreamerMode,
        };
        if (talk == null) return;
        monologue = new NpcMonologue(balloons, talk.ScriptTable)
        {
            // MS2Ticks: the tables' seconds in ms (ParseTick)
            IntervalMs = (uint)(constants.Float("MonologueInterval", 0) * 1000f),
            RandomMs = (uint)(constants.Float("MonologueRandom", 0) * 1000f),
            ShowTimeMs = (uint)(constants.Float("MonologueShowTime", 0) * 1000f),
            // CNpc::UpdateMonologue returns in the cut scene sub scenes (FUN_1422b9ea0); the talk is kept from before
            InSubScene = () => MovieLayerHost.Layers.InTalk || MovieLayerHost.Layers.InCutScene,
            QuestState = m => byMonologue.TryGetValue(m, out var x) ? x.Actor.Quest.State : 4,     // m_questState, kept by RefreshQuestState
            TalkingObjectId = () => talk.TalkingNpc is { } t && npcs.TryGetValue(t, out var x) ? x.Actor.ObjectId : 0,
            Resolve = talk.ResolveText,
            // an affinity npc (a maid uid and its CNpc::GetMaid record) asks kind 7 / 8 (UITalkManager::ShowNpcMonologue)
            Kind = m => byMonologue.TryGetValue(m, out var x) && Ms2Godot.Net.LiveSession.Instance is { } s
                ? NpcMonologue.KindOf(x.Placed.MaidUid, s.Maids.Find(x.Placed.MaidUid), s.ServerTime) : 9,
            MaidWords = (m, t) => byMonologue.TryGetValue(m, out var x) && x.Placed.MaidUid > 0 ? talk.MaidText(x.Placed, t) : t,
            PlayVoice = (m, v) =>
            {
                if (byMonologue.TryGetValue(m, out var x) && IsInstanceValid(x.Placed.Root)) NpcTalk.PlayVoiceAt(v, x.Placed.Root.GlobalPosition);
            },
        };
        // the perf gate (MS2_PERF_GATE): the idle monologue timers are held at 0 there (_Process), so no idle balloon falls;
        // the fixed seed keeps the pick of a spawn object's script (ShowSpawnObjectScript) the same every run
        if (TestHooks.Env(Hook.PERF_GATE) is { Length: > 0 }) monologue.Rand = new QuestRandom(1).Next;
        petVoice = new Ms2.Ui.Items.PetVoice(talk.ScriptTable)
        {
            ShowTimeMs = monologue.ShowTimeMs,      // CPet::UpdateIdleTime reads MonologueShowTime too
            Rand = () => monologue.Rand(),          // s_random
            InSubScene = monologue.InSubScene,      // FUN_1422b9ea0
            Visible = p => Ms2Godot.Net.LiveSession.Instance?.PetShown(p.ObjectId) ?? false,      // CPet::vfunc_127
            // PCBase::ShowChatBalloon: the value words, the text, the balloon's start (the monologue's own)
            ShowBalloon = (p, t) => { if (byPetVoice.TryGetValue(p, out var x) && x.Monologue != null) monologue.ShowChatBalloon(x.Monologue, t); },
            HideBalloon = p => { if (byPetVoice.TryGetValue(p, out var x) && balloons.NpcBalloon(x.Balloon) is { } b) balloons.Stop(b); },
            PlayVoice = (p, v) =>
            {
                if (byPetVoice.TryGetValue(p, out var x) && IsInstanceValid(x.Placed.Root)) NpcTalk.PlayVoiceAt(v, x.Placed.Root.GlobalPosition);
            },
            Balloon = p => byPetVoice.TryGetValue(p, out var x) && balloons.NpcBalloon(x.Balloon) is { } b ? (b.Active, b.Kept) : null,
        };
    }

    /// <summary>
    /// StateIdlePet::PlayPetVoice(<paramref name="kind"/>) on the field pet of this object id (<see cref="Ms2.Ui.Items.PetVoice.Play"/>:
    /// once per sub-state, CPet::FUN_140b114e0's pick of the pet's monologues). Its voice state is made at the first line. Returns
    /// the text the balloon shows for the kind (null when nothing shows, or the pet is not on the field).
    /// </summary>
    public string PetVoiceLine(int objectId, int kind)
    {
        if (petVoice == null || NpcOf(objectId) is not { } x) return null;
        if (x.Voice == null) byPetVoice[x.Voice = new Ms2.Ui.Items.PetVoice.Pet { ObjectId = x.Actor.ObjectId, NpcId = x.Actor.NpcId }] = x;
        petVoice.Play(x.Voice, kind);
        return x.Voice.Shown == kind && x.Balloon != null ? balloons.NpcBalloon(x.Balloon)?.Text : null;
    }

    /// <summary>
    /// CPet::FUN_140b114e0(<paramref name="kind"/>) on the field pet of this object id (<see cref="Ms2.Ui.Items.PetVoice.Say"/>):
    /// the call StateSummonExpire::vfunc_3 makes (statesummon.cpp:874), with no m_nVoiced. Returns the text the balloon shows for
    /// the kind (null when nothing shows, or the pet is not on the field).
    /// </summary>
    public string PetSayLine(int objectId, int kind)
    {
        if (petVoice == null || NpcOf(objectId) is not { } x) return null;
        if (x.Voice == null) byPetVoice[x.Voice = new Ms2.Ui.Items.PetVoice.Pet { ObjectId = x.Actor.ObjectId, NpcId = x.Actor.NpcId }] = x;
        petVoice.Say(x.Voice, kind);
        return x.Voice.Shown == kind && x.Balloon != null ? balloons.NpcBalloon(x.Balloon)?.Text : null;
    }

    /// <summary>PetTiredTime in ms (Client::Constants +0x7e38, a plain uint; the client's default 10000).</summary>
    public uint PetTiredTimeMs => constants?.UInt("PetTiredTime", Ms2.Net.Replay.PetExpireState.DefaultTiredTimeMs)
        ?? Ms2.Net.Replay.PetExpireState.DefaultTiredTimeMs;

    /// <summary>StateIdlePet::EndOfSequence's voice part on the field pet of this object id (<see cref="Ms2.Ui.Items.PetVoice.SequenceEnded"/>):
    /// true when the sub-state goes back to 1; also true for a pet with no voice state here (no balloon of it shows).</summary>
    public bool PetSequenceEnded(int objectId) =>
        petVoice == null || NpcOf(objectId) is not { Voice: { } v } || petVoice.SequenceEnded(v);

    Npc NpcOf(int objectId)
    {
        foreach (var kv in npcs)
            if (kv.Key.ObjectId == objectId) return kv.Value;
        return null;
    }

    void Add(FieldNpcs.Placed n)
    {
        if (controller == null || n.Mob || n.Row == null || npcs.ContainsKey(n)) return;
        AddNew(n);
    }

    // the npc's actors (its closures are made at the method's start: here only for a new npc, not for each one a sync sees)
    void AddNew(FieldNpcs.Placed n)
    {
        var a = new EmoticonController.Actor
        {
            ObjectId = n.ObjectId != 0 ? n.ObjectId : nextId++,
            IsNpc = true,
            NpcKind = n.Row.Kind,
            NpcId = n.Row.Id,
            Friendly = n.Row.Friendly,
            Icon = n.Row.Icon ?? "",
            HasQuests = marks.HasQuests(n.Row.Id),
        };
        var x = new Npc { Placed = n, Actor = a };
        x.Quest = () => QuestMark(a);
        if (balloons != null)
        {
            var b = new ChatBalloonController.Actor
            {
                ObjectId = a.ObjectId,
                IsNpc = true,
                Portrait = n.Row.Portrait ?? "",
                // the CNpc constructor's m_f168 (npcactorandvibrate.cpp:492)
                Offset = constants.Float("OffsetNpcChatballoon", 210),
            };
            x.Balloon = b;
            byBalloon[b] = x;
            if (b.Portrait.Length > 0 && talk?.ScriptTable?.Monologues(n.Row.Id) != null) portraits.Add(Ms2.Ui.ChatEmoticons.ChatEmoticonTable.ResourceImageEntry(Ms2.Ui.ChatEmoticons.ChatEmoticonTable.ImageUrlPath(b.Portrait)));
            // CNpc::vfunc_124's ResetMonologueTimer: each npc's own head start (none without the talk's scripts)
            x.Monologue = monologue?.Spawn(a.ObjectId, n.Row.Id, b) ?? new NpcMonologue.Npc { ObjectId = a.ObjectId, NpcId = n.Row.Id, Balloon = b };
            byMonologue[x.Monologue] = x;
            a.Balloon = () => balloons.NpcBalloon(b);
        }
        npcs[n] = byActor[a] = x;
    }

    readonly List<string> portraits = new();
    readonly UiAssets.ImageReadAhead portraitReads = new();

    /// <summary>
    /// The portraits of the npcs just added that have idle monologues, read on a worker (<see cref="UiAssets.PrefetchImages"/>):
    /// a balloon's first open shows its npc's portrait (<see cref="ChatBalloonController.ImagePath"/>), and its file read was
    /// the bulk of that frame (50-150 ms on a busy disk). The entry is the one the movie's image load asks for
    /// (As3View.ResolveImage of the image path).
    /// </summary>
    void ReadPortraits()
    {
        if (portraits.Count == 0) return;
        assets.PrefetchImages(portraits, portraitReads);
        portraits.Clear();
    }

    void OnNameTag(FieldNpcs.Placed n, string text)
    {
        if (npcs.TryGetValue(n, out var x)) controller?.SetNpcNameTag(x.Actor, text);
    }

    /// <summary>
    /// NpcTalk mode 10 sub 1 (OnTalkPacket, uitalkcinematic.cpp:1054-1062): the npc (by the packet's field object id,
    /// WorldService::FindNpcById) has its balloon kept (FUN_1418fb6d0, so the monologue leaves it alone) and the
    /// script's first line shown in it (PCBase::ShowChatBalloon, pcbase.cpp:1664: the value words, SetText, vfunc_2).
    /// </summary>
    void OnSpecialNpcBalloon(FieldNpcs.Placed n, string text)
    {
        if (balloons == null || !npcs.TryGetValue(n, out var x)) return;
        var b = balloons.NpcBalloon(x.Balloon);
        if (b == null) return;
        ChatBalloonController.Keep(b);
        ChatBalloonController.SetText(b, tables?.ReservedWords.ReplaceValueWords(text ?? "",
            StreamerView.ShownOwnName(Ms2Godot.Net.LiveSession.Instance?.Me.User?.Name)) ?? "");
        balloons.Start(b);
    }

    /// <summary>The balloon entity of the field object with this id: the npc whose FieldAddNpc object id it is, else the PC
    /// (WorldService's PC list by object id). Null when the object is not on the field or its balloon is not made yet.</summary>
    ChatBalloonController.Entity ObjectBalloon(int objectId)
    {
        if (balloons == null) return null;
        foreach (var kv in npcs)
            if (kv.Key.ObjectId == objectId) return balloons.NpcBalloon(kv.Value.Balloon);
        SyncPcs();
        return pcs.TryGetValue(objectId, out var pc) ? balloons.PcBalloon(pc.Balloon) : null;
    }

    /// <summary>FUN_1410943b0 on the npc whose FieldAddNpc object id this is (<see cref="NpcMonologue.Line"/>, StateRegen's line,
    /// statemanager.cpp:1026-1039); nothing when it is not on the field or has no monologue state.</summary>
    public void ScriptLine(int objectId, int kind)
    {
        if (monologue == null) return;
        foreach (var kv in npcs)
            if (kv.Key.ObjectId == objectId)
            {
                if (kv.Value.Monologue != null) monologue.Line(kv.Value.Monologue, kind);
                return;
            }
    }

    /// <summary>UICutSceneCinematic::UpdateBalloons (uicutscenecinematic.cpp, FUN_141908750): the actor of a balloon group is
    /// on the field with a balloon to show it in.</summary>
    public bool ObjectBalloonReady(int objectId) => ObjectBalloon(objectId) != null;

    /// <summary>A cinematic balloon line: the object's balloon is kept (so the monologue leaves it alone), set to the line and
    /// started, as <see cref="OnSpecialNpcBalloon"/>. Start runs the balloon's own timer as the client's does
    /// (spBalloon->vfunc_2, TimerEntity::vfunc_2, uicutscenecinematic.cpp:451-454, uichatballoon.cpp:128-131); the line's end
    /// (m_nEnd) is only the group's hide time, at which vfunc_3 stops it (:438-442, :456,
    /// <see cref="Ms2.Ui.Hud.CutSceneCinematic"/>'s UpdateBalloons and <see cref="HideObjectBalloon"/>).</summary>
    public void ShowObjectBalloon(int objectId, string text)
    {
        if (ObjectBalloon(objectId) is not { } b) return;
        ChatBalloonController.Keep(b);
        ChatBalloonController.SetText(b, text ?? "");
        balloons.Start(b);
    }

    /// <summary>The cinematic balloon group's hide (m_nHide): the object's balloon stops.</summary>
    public void HideObjectBalloon(int objectId)
    {
        if (ObjectBalloon(objectId) is { } b) balloons.Stop(b);
    }

    /// <summary>A spawn object (CubeSpawnObject, a nest's pet) comes: its balloon actor, at OffsetNpcChatballoon (the
    /// CubeSpawnObject constructor's m_f168, cubespawnobject.cpp:161), hung from <paramref name="anchor"/>.</summary>
    public void AddSpawnObject(int objectId, Func<Vector3> anchor)
    {
        if (balloons == null) return;
        RemoveSpawnObject(objectId);
        var a = new ChatBalloonController.Actor { ObjectId = objectId, ActorAdded = true, Offset = constants.Float("OffsetNpcChatballoon", 210) };
        spawnBalloons[objectId] = a;
        spawnAnchors[a] = anchor;
    }

    /// <summary>The spawn object's teardown (PCBase::vfunc_16, pcbase.cpp:894): FUN_1418fbe30 releases its balloon.</summary>
    public void RemoveSpawnObject(int objectId)
    {
        if (!spawnBalloons.Remove(objectId, out var a)) return;
        spawnAnchors.Remove(a);
        balloons?.RemoveNpc(a);
    }

    /// <summary>
    /// CubeSpawnObject::FUN_140a4f3f0 (cubespawnobject.cpp:280) past its gate: the <paramref name="state"/> pick (FUN_140856fa0)
    /// of the npc's monologues; with a first content, its balloon (vfunc_85 @0x140a4f0b0, made on first use as CNpc's) takes
    /// the line only while it shows nothing (vfunc_8(0) hides it): the text, when not empty, through PCBase::ShowChatBalloon
    /// (pcbase.cpp:1664: PCBase::vfunc_94 does nothing, the value words, SetText, vfunc_2), and the voice at the object
    /// (PlayVoiceAt). False when nothing showed.
    /// </summary>
    public bool ShowSpawnObjectScript(int objectId, int npcId, int state)
    {
        if (balloons == null || monologue == null || !spawnBalloons.TryGetValue(objectId, out var a)) return false;
        var script = talk.ScriptTable?.PickMonologue(npcId, state, monologue.Rand);
        if (script == null || script.Contents.Count == 0) return false;
        if (balloons.NpcBalloon(a) is not { } b || balloons.HideTest(b) == 0) return false;
        var content = script.Contents[0];
        if (!string.IsNullOrEmpty(content.Text))
        {
            ChatBalloonController.SetText(b, talk.ResolveText(content.Text));
            balloons.Start(b);
        }
        if (!string.IsNullOrEmpty(content.VoiceId)) NpcTalk.PlayVoiceAt(content.VoiceId, spawnAnchors[a]());
        return true;
    }

    void OnTalkPage(FieldNpcs.Placed n, int subMode)
    {
        if (npcs.TryGetValue(n, out var x)) controller?.TalkPageShown(x.Actor, subMode);
    }

    NpcQuestMarks.Mark QuestMark(EmoticonController.Actor a) => talk?.QuestMark(a.NpcId) ?? NpcQuestMarks.Mark.None;

    /// <summary>The field stays for another channel of its map: the old channel's npcs are out of the tree from this frame on, so
    /// the next one asks the session for its npcs first, before any balloon looks for its npc.</summary>
    internal void ResetForChannel() => syncIn = 0;

    /// <summary>A live field: the session's npcs now, the new ones spawned and the gone ones released.</summary>
    void Sync()
    {
        if (Ms2Godot.Net.LiveSession.Instance is not { } s) return;
        var now = syncNpcs;     // every quarter second: one set and one list, cleared
        now.Clear();
        foreach (var n in s.TalkNpcs) now.Add(n);
        var goneNpcs = syncNpcsGone;
        goneNpcs.Clear();
        foreach (var k in npcs.Keys) if (!now.Contains(k)) goneNpcs.Add(k);
        foreach (var gone in goneNpcs)
        {
            controller.Release(npcs[gone].Actor.ObjectId);
            byActor.Remove(npcs[gone].Actor);
            if (npcs[gone].Balloon is { } b) { balloons?.RemoveNpc(b); byBalloon.Remove(b); }
            if (npcs[gone].Monologue is { } m) byMonologue.Remove(m);
            if (npcs[gone].Voice is { } pv) byPetVoice.Remove(pv);
            npcs.Remove(gone);
        }
        foreach (var n in now) Add(n);
        ReadPortraits();
        SyncPcs();
    }
    readonly HashSet<FieldNpcs.Placed> syncNpcs = new();
    readonly List<FieldNpcs.Placed> syncNpcsGone = new();

    /// <summary>
    /// The live field's PCs: the own one (the session's FieldAddUser object, the walkable player) and the remote layer's;
    /// a new one gets its balloon actor, a gone one's balloon is released (PCBase::vfunc_16), and each picture path is
    /// asked again (FUN_141028be0(id, picture, 1), as the balloon's open does).
    /// </summary>
    readonly Dictionary<int, (long Char, string Name, string Picture, Node3D Root, Func<Vector3> Anchor, bool Me,
        IReadOnlyList<Ms2.Net.Packets.EquipItem> Gems, long PremiumTime, byte PcBangGrade, short WeddingState)> syncNow = new();
    readonly List<int> syncGone = new();
    Func<Vector3> selfAnchor;      // the own PC's Eff_UI place, made once per player node and gender
    Player selfAnchorOf;
    int selfAnchorGender;

    void SyncPcs()
    {
        if (!live || balloons == null || Ms2Godot.Net.LiveSession.Instance is not { } s) return;
        var now = syncNow;      // asked every frame (the balloons' tick, the local player lookup): one map, cleared
        now.Clear();
        if (s.SelfObjectId >= 0 && s.Me.User is { } me && Viewer is Player p && IsInstanceValid(p))
        {
            if (selfAnchorOf != p || selfAnchorGender != p.Gender)
            {
                var dummies = EffectDummyTable.Load(assets.Packs).Pc(p.Gender);
                selfAnchor = () => DummyAnchor.Point(dummies, "Eff_UI", p.Visual?.GetNodeOrNull<Node3D>(ModelPath), p.RootName) ?? p.GlobalPosition;
                selfAnchorOf = p; selfAnchorGender = p.Gender;
            }
            now[s.SelfObjectId] = (me.CharacterId, me.Name ?? "", me.Picture ?? "", p, selfAnchor, true, s.Me.Gems,
                s.Me.PremiumTime, me.PcBangGrade, s.Me.WeddingState);
        }
        foreach (var r in s.FieldPcsNow)
            if (IsInstanceValid(r.Root)) now[r.ObjectId] = (r.CharacterId, r.Name, r.Picture, r.Root, r.Anchor, false, r.Gems,
                r.PremiumTime, r.PcBangGrade, r.WeddingState);
        var goneIds = syncGone;
        goneIds.Clear();
        foreach (var x in pcOrder) if (!now.ContainsKey(x.Id)) goneIds.Add(x.Id);
        foreach (var gone in goneIds)
        {
            // FieldRemoveUser: MyPC's PC::FUN_141663500 with the leaving object, then the PC's destructor (its couple
            // system's SetEffectMode(1)); the kept badge effects go with the PC's model
            MyPc()?.Couple?.UserRemoved(gone);
            pcs[gone].Gems.CharEffect?.Remove();
            pcs[gone].Gems.ReleaseEffects();
            balloons.RemovePc(pcs[gone].Balloon);
            profiles?.Remove(pcs[gone].Profile);      // FUN_141a8fbd0 (pcbase.cpp:895)
            s.PcHud.Detach(gone);
            if (pcs[gone].Emo != null) controller?.Release(gone);     // RemoveEmoticonEntity (PCBase's teardown)
            byPcBalloon.Remove(pcs[gone].Balloon);
            pcOrder.Remove(pcs[gone]);
            pcs.Remove(gone);
        }
        foreach (var (id, v) in now)
        {
            if (!pcs.TryGetValue(id, out var x) || x.Root != v.Root)
            {
                if (x != null)
                {
                    x.Gems.CharEffect?.Remove(); x.Gems.ReleaseEffects(); balloons.RemovePc(x.Balloon); byPcBalloon.Remove(x.Balloon); profiles?.Remove(x.Profile);
                    if (x.Emo != null) controller?.Release(id);
                }
                var b = new ChatBalloonController.Actor
                {
                    ObjectId = id,
                    IsPc = true,
                    IsMyPc = v.Me,
                    ActorAdded = true,
                    Offset = constants.Float("OffsetPcChatballoon", 210),
                    // a line shown before the next frame's distances (a speaker just dressed) reads its own
                    Distance = !v.Me && Viewer != null && IsInstanceValid(Viewer) ? Viewer.GlobalPosition.DistanceTo(v.Root.GlobalPosition) : 0,
                };
                pcs[id] = x = new Pc { Id = id, Balloon = b, Gems = new GemEquip(balloons, b) { GemSystem = GemSystem } };
                pcOrder.Clear(); pcOrder.AddRange(pcs.Values);
                // the buddy badge (CGemCharEffect): the wearer's effect kept on the PC's root, the couple system on the PC
                var root = v.Root;
                x.Couple = new CouplePc
                {
                    CharacterId = v.Char, ObjectId = id, Name = v.Name, IsMine = v.Me,
                    Gender = v.Me ? (Viewer as Player)?.Gender ?? 0 : s.GenderOf(id),
                    Position = () => IsInstanceValid(root) ? ClientSpace(root.GlobalPosition) : System.Numerics.Vector3.Zero,
                };
                coupleWorld ??= new CoupleWorld(this);
                // CGemCharEffect::vfunc_6 sets the query's m_nObject to 0 (itemgem.cpp:803): the system kind, not the PC's
                x.Gems.CharEffect = new CharEffectGem(coupleWorld, x.Couple,
                    e => s.SpawnKeptEffect(e, root, Ms2.Audio.SoundMusicEffectState.CasterSystem), s.StopKeptEffect);
                // CGemEffect (type 10): its effect kept on the PC (PCGemEquip::FUN_141271090, m_nObject 0 as the badge's)
                var gems = x.Gems;
                gems.Effects = effectGems ??= EffectGems.Load(assets.Packs);
                gems.SpawnEffect = g => s.SpawnKeptEffect(g, root, Ms2.Audio.SoundMusicEffectState.CasterSystem);
                gems.StopEffect = s.StopKeptEffect;
                gems.NameTag = skin => s.SetNameTagSkin(id, skin);
                // CGemTransparency (type 1): the hidden slots out of the PC's look
                gems.TransparencyChanged += () => s.SetGemTransparency(id, gems.TransparentSlots);
                byPcBalloon[b] = x;
                // PC::CanUseItem of this player (pc.cpp:4683, PcItemUse) on each gem's packet record
                var use = new PcItemUse.Pc
                {
                    PcBangGrade = v.PcBangGrade,
                    PremiumTime = v.PremiumTime,
                    WeddingState = v.WeddingState,
                    Manager = v.Me ? s.Wedding : null,   // MyPC::vfunc_146: the manager's state
                    CharacterId = v.Char,
                    ServerTime = () => s.GameSession?.ServerTime ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                };
                x.Gems.CanUse = g => g.Record is { } rec && PcItemUse.CanUseItem(rec, tables?.Items.Get(rec.Id), use);
                // PCGemEquip::ReadFromStream of the PC's packet, then FUN_141270610 at its model's load (PC::vfunc_12)
                x.Gems.Set((v.Gems ?? Array.Empty<Ms2.Net.Packets.EquipItem>()).Select(g => ((int)g.GemType, new GemEquip.Gem(g.Id, g.GemId) { Record = g })));  // perf-ok: once per PC balloon made, not per frame
                x.Gems.ApplyAll();
                // MyPC::vfunc_12 (mypc.cpp:1013-1024): the own model's load loads its type 2 gem's damage font
                if (v.Me && x.Gems.WornGemId(2) is var gem and not 0) DamageFontAsked?.Invoke(gem);
                // FieldAddUser: MyPC's PC::FUN_1416634a0 with the new PC's character id (the own one's too)
                MyPc()?.Couple?.UserAdded(v.Char);
                if (!v.Me && profiles != null)
                {
                    // PC::vfunc_12 (pc.cpp:871-875): the model added, then the profile picture's vfunc_86()->vfunc_2()
                    int pid = id;
                    x.Profile = new PopupProfileImageController.Actor
                    {
                        ObjectId = id, CharacterId = v.Char,
                        ImagePath = Ms2Godot.Net.ProfileImageService.Images.Path(v.Char, v.Picture, true),
                        // PC::vfunc_85's chat balloon entity, active (a PC without one has none up)
                        ChatBalloonActive = () => balloons.Entities.TryGetValue(pid, out var be) && be.Active,
                    };
                    profiles.ModelLoaded(x.Profile);
                }
                // the parts' Entity::vfunc_8 PC tests (state 0x3f, hidden, buff list, dead) from the field's feed
                s.PcHud.Attach(id, b, x.Profile);
            }
            x.Name = v.Name; x.Root = v.Root; x.Anchor = v.Anchor; x.Couple.Name = v.Name;
            // the path again only when the picture or the images changed (each ask splits the key and checks the file)
            var images = Ms2Godot.Net.ProfileImageService.Images;
            if (x.Picture != v.Picture || x.PictureChar != v.Char || x.PictureVersion != images.Version)
            {
                x.Balloon.ProfileImage = images.Path(v.Char, v.Picture, true);
                if (x.Profile != null) x.Profile.ImagePath = x.Balloon.ProfileImage;
                x.Picture = v.Picture; x.PictureChar = v.Char; x.PictureVersion = images.Version;
            }
        }
    }

    /// <summary>IsUpperTargetId (@0x140930110): the object is the local player's.</summary>
    static bool IsOwnObject(int id) => id != 0 && id == Ms2Godot.Net.LiveSession.Instance?.SelfObjectId;

    /// <summary>
    /// UIPopupProfileImage (0x4e57, uipopupprofileimage), made with the field (CUIService loads it with the HUD, LoadSwf(7)):
    /// the constants of the entity and of CPopupProfileImageMan, the sub scene vfunc_8 reads and the PC's chat balloon.
    /// </summary>
    void BuildProfiles(GameTables tables)
    {
        profiles = new PopupProfileImageController
        {
            SubScene = () => MovieLayerHost.Layers.OtherSubScene,
            IsUpperTarget = IsOwnObject,
        };
        profiles.ApplyConstants(constants);
        if (HudScene.GateTickMs != null) profiles.TickMs = HudScene.GateTickMs;
        try
        {
            profileMovie = new MovieDialog(assets, profiles, StreamerView.Model(new UiModel(tables)), new Vector2(1280, 720));
            AddChild(profileMovie);
        }
        catch (Exception e) { GD.PushWarning("profile image movie: " + e.Message); profiles = null; profileMovie = null; }
    }

    /// <summary>Scripted runs: the profile pictures shown, for the log.</summary>
    public string ProfileImageLine()
    {
        if (profiles == null) return "profiles none";
        var sb = new System.Text.StringBuilder("profiles");
        foreach (var (id, e) in profiles.Entities)
            sb.Append($" {id}:active={e.Active} opens={e.Opens} closes={e.Closes} path={e.OpenedPath} dead={e.OpenedDead} scale={e.Scale} visible={e.ClipVisible} x={e.X} y={e.Y}");
        return sb.ToString();
    }

    /// <summary>The own PC of the field, null when not in yet.</summary>
    Pc MyPc()
    {
        foreach (var x in pcOrder) if (x.Balloon.IsMyPc) return x;
        return null;
    }

    /// <summary>A godot position in the client's z-up space (x, -z, y).</summary>
    static System.Numerics.Vector3 ClientSpace(Vector3 g) => new(g.X, -g.Z, g.Y);

    /// <summary>
    /// OnBuddyBadge (networkservice.cpp:1187-1202) for the field's PC of the character id (none: nothing): kinds 0 and 2 its
    /// couple effect shown (PC::FUN_141663620), 1 hidden (PC::FUN_141663680), 3 the partner name given to its worn badge of
    /// the item uid (CItem::SetCoupleName).
    /// </summary>
    void OnBuddyBadge(Ms2.Net.Packets.BuddyBadgeMessage m)
    {
        SyncPcs();
        Pc x = null;
        foreach (var p in pcs.Values) if (p.Couple?.CharacterId == m.CharacterId) { x = p; break; }
        if (x == null) return;
        switch (m.Kind)
        {
            case Ms2.Net.Packets.BuddyBadgeMessage.Show:
            case Ms2.Net.Packets.BuddyBadgeMessage.ShowToNewcomer: x.Couple.Show(); break;
            case Ms2.Net.Packets.BuddyBadgeMessage.Hide: x.Couple.Hide(); break;
            case Ms2.Net.Packets.BuddyBadgeMessage.PartnerName: x.Gems.SetCoupleName(m.ItemUid, m.Name); break;
        }
    }

    /// <summary>The live checks' line on the buddy badges of the field's PCs.</summary>
    public string CoupleLine()
    {
        var sb = new System.Text.StringBuilder();
        foreach (var x in pcs.Values)
        {
            if (x.Couple == null) continue;
            var c = x.Couple.Couple;
            sb.Append($"[{x.Name} badge={(x.Gems.Item(GemEquip.CharEffectType)?.GemId ?? 0)} wearerFx={x.Gems.CharEffect?.EffectCount ?? 0} pending={x.Couple.Pending}");
            if (c != null) sb.Append($" partner={c.PartnerId} linked={c.Linked} active={c.Active} inRange={c.InRange} fx={c.EffectId} name={c.Name}");
            sb.Append("] ");
        }
        return sb.ToString();
    }

    /// <summary>The current field's gemSystem (CFieldDataCli m_bGemSystem); true without field data.</summary>
    bool GemSystem()
    {
        int id = Ms2Godot.Net.LiveSession.Instance?.FieldId ?? 0;
        if (fieldData.Data == null || fieldData.Id != id)
        {
            FieldData d = null;
            try { d = id != 0 ? FieldData.FindById(assets.Packs, id) : null; } catch { }
            fieldData = (id, d);
        }
        return fieldData.Data?.GemSystem ?? true;
    }

    /// <summary>
    /// OnBadgeEquip (scenestategame.cpp:11006) for a PC of the field: mode 0 EquipItem (EquipByGemType: stored, then applied),
    /// mode 1 RemoveByGemType.
    /// </summary>
    void OnBadgeEquip(Ms2.Net.Packets.BadgeEquipMessage b)
    {
        SyncPcs();
        if (!pcs.TryGetValue(b.ObjectId, out var x)) return;
        if (b.Mode == 0 && b.Item is { GemType: not 0 } it)
        {
            x.Gems.Equip(it.GemType, new GemEquip.Gem(it.Id, it.GemId) { Record = it });
            // scenestategame.cpp:11031-11039: a type 2 gem (vfunc_1() == 2) of a PC in battle or of the own one loads its
            // damage font (GFxMovieDamage::LoadDamageFont), with no CanUse test
            if (it.GemType == 2 && (x.Balloon.IsMyPc || (Ms2Godot.Net.LiveSession.Instance?.InBattle(b.ObjectId) ?? false)))
                DamageFontAsked?.Invoke(it.GemId);
            // scenestategame.cpp:11026-11027: the PC's current state's vfunc_29 for the gem put on; only StateSwim's and
            // StateIdle's act, on a swim gem (SwimEffects.SwimGemEquipped)
            if (it.GemType == Ms2.Ui.SwimGems.GemType) Ms2Godot.Net.LiveSession.Instance?.SwimGemEquipped(b.ObjectId);
        }
        else if (b.Mode == 1) x.Gems.Remove(b.GemType);
    }

    /// <summary>
    /// GFxMovieDamage::LoadDamageFont's callers outside the damage text, with the gem font id: the own PC's model load
    /// (MyPC::vfunc_12, mypc.cpp:1013-1024), a type 2 gem put on (OnBadgeEquip) and a PC going into battle (PC::vfunc_66,
    /// pc.cpp:1236-1259), the last two for any PC of the field.
    /// </summary>
    public static event Action<int> DamageFontAsked;

    /// <summary>FUN_141270740(type)'s gem id of a PC of the field (<see cref="GemEquip.WornGemId"/>); 0 for no gem or no such
    /// PC (an npc caster).</summary>
    public int WornGemId(int objectId, int type) => pcs.TryGetValue(objectId, out var x) ? x.Gems.WornGemId(type) : 0;

    int petSkinFeature = -1;

    /// <summary>PC::GetPetSkinGem (@0x14165df00) of a PC of the field: the worn pet skin gem's pet id, 0 for none, for a feature
    /// 0x6c off or no such PC. Read per frame by the pets' name tags: no allocation.</summary>
    public int WornPetSkinId(int objectId)
    {
        if (petSkinFeature < 0) petSkinFeature = GameOptions.FeatureEnabled(Ms2.Ui.Items.PetActor.PetSkinFeature) ? 1 : 0;
        return petSkinFeature == 1 && pcs.TryGetValue(objectId, out var x) ? x.Gems.WornPetSkinId() : 0;
    }

    /// <summary><see cref="WornGemId"/> for a PC that may have come in since the last frame's sync (a PC that spawns already
    /// dead builds its tomb before the balloons' tick saw it): the field's PCs synced first when it is not known yet.</summary>
    public int WornGemIdSynced(int objectId, int type)
    {
        if (!pcs.ContainsKey(objectId)) SyncPcs();
        return WornGemId(objectId, type);
    }

    /// <summary>PC::vfunc_66(n) (pc.cpp:1236-1259): the emotion 1 (<see cref="Ms2.Ui.Hud.DamageFonts.StanceLoadsFont"/>) with a
    /// usable type 2 gem loads its font.</summary>
    void OnBattleStance(int objectId, int emotion)
    {
        if (Ms2.Ui.Hud.DamageFonts.StanceLoadsFont(emotion) && WornGemId(objectId, 2) is var gem and not 0) DamageFontAsked?.Invoke(gem);
    }

    /// <summary>The quest event listeners (UIEmoticon::Entity::vfunc_o178_*): every npc's quest mark is asked for again on its next update.</summary>
    void OnQuestEvent(Ms2.Net.Packets.QuestMessage q, bool known) => controller?.OnQuestPacket(q, known);

    void OnStatusLevel(int was, int now) => controller?.OnOwnLevelChanged(was, now);

    void OnStatusJob() => controller?.OnOwnJobChanged();

    public override void _EnterTree()
    {
        if (talk != null) { talk.NpcNameTag += OnNameTag; talk.TalkPageShown += OnTalkPage; talk.SpecialNpcBalloon += OnSpecialNpcBalloon; }
        if (live && Ms2Godot.Net.LiveSession.Instance is { } ls) { ls.BadgeEquipped += OnBadgeEquip; ls.BattleStanceChanged += OnBattleStance; ls.BuddyBadgeReceived += OnBuddyBadge; ls.QuestReceived += OnQuestEvent; controller?.WatchQuestBook(ls.Quests); ls.OwnLevelChanged += OnStatusLevel; ls.OwnJobChanged += OnStatusJob; }
        if (live) Live = this;
        sizeSource = GetViewport();
        sizeSource.SizeChanged += Relayout;
        UiScale.Changed += Relayout;
        Relayout();
    }

    public override void _ExitTree()
    {
        if (talk != null) { talk.NpcNameTag -= OnNameTag; talk.TalkPageShown -= OnTalkPage; talk.SpecialNpcBalloon -= OnSpecialNpcBalloon; }
        if (live && Ms2Godot.Net.LiveSession.Instance is { } ls) { ls.BadgeEquipped -= OnBadgeEquip; ls.BattleStanceChanged -= OnBattleStance; ls.BuddyBadgeReceived -= OnBuddyBadge; ls.QuestReceived -= OnQuestEvent; controller?.UnwatchQuestBook(ls.Quests); ls.OwnLevelChanged -= OnStatusLevel; ls.OwnJobChanged -= OnStatusJob; }
        // the field's PCs go with the field: each one's couple system released (SetEffectMode(1))
        foreach (var x in pcs.Values) x.Gems.CharEffect?.Remove();
        if (sizeSource != null) { sizeSource.SizeChanged -= Relayout; sizeSource = null; }
        UiScale.Changed -= Relayout;
        if (Live == this) Live = null;
        assets?.DropPrefetched(portraitReads);
    }

    void Relayout()
    {
        var size = GetViewport().GetVisibleRect().Size;
        u = UiScale.For(size);
        movie?.Relayout(size);
        balloonMovie?.Relayout(size);
        profileMovie?.Relayout(size);
    }

    static readonly StringName FieldGroup = Field.Group;    // asked each frame until the field is in: no string conversion

    public override void _Process(double delta)
    {
        if (controller == null) return;
        camera ??= GetViewport().GetCamera3D();
        if (camera == null) return;
        field ??= GetTree().GetFirstNodeInGroup(FieldGroup) as Field;
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        if (live && (syncIn -= delta) <= 0) { syncIn = 0.25; Sync(); }
        var eye = Viewer != null && IsInstanceValid(Viewer) ? Viewer.GlobalPosition : camera.GlobalPosition;
        // the perf gate: the monologue timers stand still, so no npc's idle line opens a balloon in the session. Each npc
        // starts with its own random head start (NpcMonologue.Spawn), so the field's balloons open one by one over the whole
        // session, and each one still up at a window's end was counted as that window's (31 kept nodes in the inventory,
        // character info and skill book repeat opens, 22 more nodes in the move window); on one shared start they all
        // opened in one skill book repeat open instead (252 kept objects). The per-npc update still runs every frame.
        float monologueDelta = HudScene.GateTickMs != null ? 0f : (float)delta;
        foreach (var n in npcs.Values)
        {
            if (!IsInstanceValid(n.Placed.Root)) continue;
            n.Actor.Distance = eye.DistanceTo(n.Placed.Root.GlobalPosition);
            if (n.Balloon != null) n.Balloon.Distance = n.Actor.Distance;
            var a = n.Actor;
            if (!n.Spawned)
            {
                // the actor's add, then the spawn (EnterWorld waits for the preload response queued after ActorAdded)
                if (n.Placed.Body == null || !IsInstanceValid(n.Placed.Body)) continue;
                EmoticonController.OnActorAdded(a);
                if (n.Balloon != null) n.Balloon.ActorAdded = true;
                controller.SpawnNpc(a, n.Quest);
                n.Spawned = true;
            }
            controller.NpcTick(a, n.Quest);
            if (monologue != null && n.Monologue != null) monologue.Update(n.Monologue, monologueDelta);    // CNpc::vfunc_53
            if (n.Voice != null) petVoice.Update(n.Voice, monologueDelta);      // CPet::vfunc_53's UpdateIdleTime
        }
        // GameObject m_unk_bc of the PCs: from the focus (the local player)
        foreach (var x in pcOrder)
            if (IsInstanceValid(x.Root))
            {
                x.Balloon.Distance = eye.DistanceTo(x.Root.GlobalPosition);
                if (x.Emo != null) x.Emo.Distance = x.Balloon.Distance;
            }
        speakers?.ShowWaiting();
        foreach (var (a, anchor) in spawnAnchors) a.Distance = eye.DistanceTo(anchor());
        if (profiles != null)
            foreach (var x in pcOrder)
                if (x.Profile != null) x.Profile.Distance = x.Balloon.Distance;
        // PC::vfunc (pc.cpp:4476): each PC's couple effect system's Update (only the own linked one acts)
        foreach (var x in pcOrder) x.Couple?.Update();
        layer = MovieLayerHost.Layers.IsVisible(CommonDepth.Emoticon);
        controller.Process(project ??= Project);
        balloonLayer = MovieLayerHost.Layers.IsVisible(CommonDepth.ChatBalloon);
        balloons?.Process(projectBalloon ??= ProjectBalloon);
        if (profiles != null)
        {
            profiles.Manager.RemoveExpired();          // worldservice_1.cpp:9829, every world frame
            profiles.Process(projectProfile ??= ProjectProfile);
        }
        FrameMs += System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
        Frames++;
    }

    // the frame's projections, made once: as local functions over the frame's layer flags they were a closure and two
    // delegates every frame
    bool layer, balloonLayer;
    Func<EmoticonController.Actor, (float, float, float)?> project;
    Func<ChatBalloonController.Actor, (float, float)?> projectBalloon;
    Func<PopupProfileImageController.Actor, (float, float, float)?> projectProfile;

    // the profile picture's vfunc_6: the PC's anchor (vfunc_10) and the pitch shift there, on the chat balloon layer
    (float, float, float)? ProjectProfile(PopupProfileImageController.Actor a)
    {
        if (!balloonLayer) return null;
        if (!pcs.TryGetValue(a.ObjectId, out var pc) || !IsInstanceValid(pc.Root)) return null;
        var anchor = pc.Anchor?.Invoke() ?? pc.Root.GlobalPosition;
        if (camera.IsPositionBehind(anchor)) return null;
        var p = camera.UnprojectPosition(anchor);
        float shift = field == null ? 0 : PlayerNameTag.PitchShift(field, anchor);
        return ((float)(Math.Floor(p.X / u * 20.0) / 20.0), (float)(Math.Floor(p.Y / u * 20.0) / 20.0), shift);
    }

    (float, float, float)? Project(EmoticonController.Actor a)
    {
        if (!layer) return null;
        Vector3 anchor;
        if (a.IsPc)
        {
            if (!pcs.TryGetValue(a.ObjectId, out var pc) || pc.Emo != a || !IsInstanceValid(pc.Root)) return null;
            anchor = pc.Anchor?.Invoke() ?? pc.Root.GlobalPosition;
        }
        else if (!byActor.TryGetValue(a, out var n) || !IsInstanceValid(n.Placed.Root)) return null;
        else anchor = NpcPresence.Dummy(n.Placed, "Eff_UI") ?? n.Placed.Root.GlobalPosition;
        if (camera.IsPositionBehind(anchor)) return null;
        var p = camera.UnprojectPosition(anchor);
        float shift = field == null ? 0 : PlayerNameTag.PitchShift(field, anchor);
        // SetPositionFloat: the screen point times GetMovieScale, in whole twips
        return ((float)(Math.Floor(p.X / u * 20.0) / 20.0), (float)(Math.Floor(p.Y / u * 20.0) / 20.0), shift);
    }

    // UIHudEntity's projection of the actor's vfunc_10 anchor ("Eff_UI"); the balloon's vfunc_6 has no pitch shift
    (float, float)? ProjectBalloon(ChatBalloonController.Actor b)
    {
        if (!balloonLayer) return null;
        Vector3 anchor;
        if (byPcBalloon.TryGetValue(b, out var pc))
        {
            if (!IsInstanceValid(pc.Root)) return null;
            anchor = pc.Anchor?.Invoke() ?? pc.Root.GlobalPosition;
        }
        else if (spawnAnchors.TryGetValue(b, out var spawn)) anchor = spawn();
        else if (!byBalloon.TryGetValue(b, out var n) || !IsInstanceValid(n.Placed.Root)) return null;
        else anchor = NpcPresence.Dummy(n.Placed, "Eff_UI") ?? n.Placed.Root.GlobalPosition;
        if (camera.IsPositionBehind(anchor)) return null;
        var p = camera.UnprojectPosition(anchor);
        return ((float)(Math.Floor(p.X / u * 20.0) / 20.0), (float)(Math.Floor(p.Y / u * 20.0) / 20.0));
    }
}

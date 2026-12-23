using Ms2.Avm2.Flash;
using Ms2.Quest;

namespace Ms2.Ui.Hud;

/// <summary>
/// UIEmoticon (ms2/client/ms2/uiemoticon.cpp, UI 0x4e2f, "Emoticon"), the C++ side of uiemoticon: the emoticon over an actor.
/// A UIHudEntity: one movie for every actor, whose root (HudEntityFactory) makes one "emoticon_entity_body" clip per actor
/// (createEntity); a released actor's entity goes to a pool and is handed to the next actor. Each clip's open(name) shows
/// the movie class of that name (Emoticon.loadMovieClip), centred over the clip's point.
/// <para>
/// What it shows (Entity::FUN_14192fa50): kind 1 the npc's quest mark (GetQuestMovieName), else the npc's iconName (m_b8)
/// when set, else for kind 0 the movie of the npc's kind (GetNpcMovieName). The npc side (CNpc, the spawn's emoticon setup
/// and RefreshQuestState, unit_14108e1e0_npcactorandvibrate.cpp) is here too: <see cref="SpawnNpc"/>, <see cref="NpcTick"/>.
/// </para>
/// <para>
/// The status kind 2 is the talk's: <see cref="SetNpcNameTag"/> sets it and <see cref="TalkPageShown"/> drops it; it is
/// the only kind the talk scene shows.
/// The PC emoticons (PC::vfunc_83 @0x141657670, MyPC::vfunc_83 @0x141523570: GetEmoticonEntity on first use, kept as
/// m_spA88) are made by <see cref="PcEntity"/>; the rock paper scissors state's cards are kind 3 (<see cref="ShowKind"/>,
/// <see cref="StopActor"/>). STILL-OPEN: the PC's other kinds (no other caller is ported).
/// </para>
/// <para>
/// The load gate (CNpc::vfunc_83 @0x1410903b0): with <see cref="ProgressiveLoading"/> an npc has no emoticon until its actor
/// is added (<see cref="Actor.ActorAdded"/>). The spawn (<see cref="SpawnNpc"/>) asks after the add, so the test passes:
/// - The npc's entity is a "GameObject" (PCBase ctor, pcbase.cpp:795): gameobject.flat has PreloadAssets and abstract
///   lifecycle behaviors.
/// - EntityManager::AddEntity runs Entity::OnAdded (entity.cpp:2365-2400): the builtin ActorModel adds the model
///   (AnimationService AddEntityWithActorModel, SceneGraphService SetSceneGraph / ProcessFreshSceneGraph, then
///   AnimationService SetActorSceneGraph), which queues the ActorAddedMessage (SendLocal, AnimationService.cpp:1470);
///   then the abstract OnCreate ends at once and EntityManager::OnEntityEndLifecycle queues the EntityPreloadRequest
///   (PreloadEntityAssets, EntityManager.cpp:983-1007) behind it. A model still loading keeps that order:
///   SceneGraphService::SetAssetDataFromCache sets the waiting entities' scene graphs (3147, 3155) before
///   MarkPreloadsAsFound queues the preload response (3167, 3276-3290).
/// - WorldService::OnActorAdded (worldservice_1.cpp:3597-3606) calls GameObject::vfunc_12 (m_unk_c8 = 1) on the object
///   WorldService::OnObjectCreated registered (3126-3150).
/// - The preload response's OnAssetsLoaded / FinishEntitySetup / EnterWorld sends the enter-world notification
///   (SendImmediate, EntityManager.cpp:683-690, 756-762), and WorldService's handler (worldservice_1.cpp:10203) runs
///   CNpc::vfunc_10 (10331), the spawn.
/// So an npc with a kind or an iconName shows its emoticon at spawn. The test fails the spawn only when the model never
/// loaded (AnimationService answers the preload with no actor manager, so no actor add); <see cref="RefreshQuestState"/>
/// asks again on a quest mark change, and vfunc_83 gives none while the actor is not added. The talk's
/// <see cref="SetNpcNameTag"/> and <see cref="TalkPageShown"/> ask too.
/// </para>
/// </summary>
public sealed class EmoticonController : UiController
{
    public override string Movie => "uiemoticon";
    public override bool FullViewportOverlay => true;
    protected override string EntityMethod => "createEntity";
    protected override bool IsDialog => false;          // a UIHudEntity (UIHeadUpDisplay)
    public override int LoadLayer => CommonDepth.Emoticon;   // LoadSwf(4) (uiservice.cpp:948)

    /// <summary>
    /// The quest marks' classes (emoticon_movie_quest_*) are defined only in commonresource, which uiemoticon does not
    /// import: the client finds them because uiemoticon is loaded into the HUD root, where the HUD movies that import
    /// commonresource (uiupperhuddialog, uimainplayerinfo, uiexpbar) put its classes in the root VM's class table.
    /// </summary>
    public override IEnumerable<string> Libraries => new[] { "commonresource" };

    /// <summary>m_70: the movie class of each actor's clip.</summary>
    public const string EntityClass = "emoticon_entity_body";

    /// <summary>What the emoticon reads from an actor (PCBase / CNpc).</summary>
    public sealed class Actor
    {
        public int ObjectId;
        /// <summary>DynamicCast&lt;CNpc&gt;: only npcs refresh and get the npc offset.</summary>
        public bool IsNpc;
        /// <summary>DynamicCast&lt;PC&gt; (a player, not an npc): gets <see cref="PcOffset"/>.</summary>
        public bool IsPc;
        /// <summary>CNpcData GetKind (GetNpcId, @0x14192fe00): the npc kind GetNpcMovieName looks up.</summary>
        public int NpcKind;
        /// <summary>The npc id (GetNpcId of RefreshQuestState): the quest marks' key.</summary>
        public int NpcId;
        /// <summary>CNpc vfunc_116: the npc data's friendly; no emoticon at 0 (vfunc_83).</summary>
        public int Friendly;
        /// <summary>CNpcData m_strIcon (iconName): a movie name, "empty" or "".</summary>
        public string Icon = "";
        /// <summary>
        /// GameObject m_unk_c8 (FUN_14123dbd0): set by GameObject::vfunc_12 (gameobject.cpp:264), which WorldService::OnActorAdded
        /// calls when the actor's model has been added, before the spawn (see the load gate above).
        /// </summary>
        public bool ActorAdded;
        /// <summary>CNpc m_cE40: HasNpcQuests, set at spawn.</summary>
        public bool HasQuests;
        /// <summary>CNpc m_questState: the mark GetNpcQuestState last gave.</summary>
        public NpcQuestMarks.Mark Quest = NpcQuestMarks.Mark.None;
        /// <summary>CNpc m_nE10 (set by the quest and status listeners, FUN_141093e90) and m_nE14 (the last 1000 ms tick).</summary>
        public bool QuestDirty;
        public long QuestTickAt;
        /// <summary>GameObject m_unk_bc: the distance to the local player.</summary>
        public float Distance;
        /// <summary>
        /// The actor tests of Entity::vfunc_8 (uihudentity.cpp @0x140f490b0): action state 0x3f, riding (FUN_14123c660, with
        /// no ridee or a ridee that rides too), FUN_141674bc0. STILL-OPEN: no field actor reports any of them yet.
        /// </summary>
        public bool Hidden;
        /// <summary>
        /// PCBase vfunc_85, the actor's chat balloon entity (for an npc CNpc::vfunc_85, <see cref="ChatBalloonController.NpcBalloon"/>,
        /// which makes it on first use). The hide test asks for it each frame; an active one (m_4c) hides the clip.
        /// </summary>
        public Func<ChatBalloonController.Entity> Balloon;
    }

    /// <summary>
    /// The sub scene (GFxSceneService GetSubSceneId, [this+0x2c]) is a cinematic one: GFxSceneService FUN_1422b9ea0 is 1 for
    /// 0x6200041 (UISceneGameCinematicCutScene) and 0x620007f (UISceneGameCinematicPlay), and Entity::vfunc_8 adds 0x6200031
    /// (the NPC talk scene, <see cref="MovieLayers.InTalk"/> for the host): only the status kind is shown.
    /// The host gives the talk and the cut scene (<see cref="MovieLayers.InCutScene"/>).
    /// Not entered: nothing in the client calls SetSubScene(0x620007f) (uiscenegamecinematicplay.cpp:32), so the host has no
    /// state for it.
    /// </summary>
    public Func<bool> SceneHidesEmoticons = () => false;
    /// <summary>
    /// COptimizer FUN_1409f7ea0, ProgressiveLoading (DAT_143ae2b40): see <c>Ms2.Formats.Options.Optimization</c>. On (1)
    /// unless the option folder's Optimization.xml says otherwise.
    /// </summary>
    public bool ProgressiveLoading = true;
    /// <summary>The time in ms (GetTickCountMs2): the timer and the 1000 ms quest tick.</summary>
    public Func<long> TickMs = () => Environment.TickCount64;
    /// <summary>
    /// CFameTable IsOfficerNpc / GetSymbolByOfficerNpc (<see cref="FameTable"/>): the officer npc kind's alliance symbol,
    /// null for a kind that is not an officer's.
    /// </summary>
    public Func<int, string> OfficerSymbol = _ => null;
    /// <summary>The quest's data for the suffix (SelectStringByQuestId).</summary>
    public Func<int, QuestData> QuestOf = _ => null;
    /// <summary>EmoticonVisibleDistance (constants m_2600; 2500 in the client's constants): m_54 of every entity.</summary>
    public float VisibleDistance = 2500;
    /// <summary>OffsetNpcEmoticon (constants m_638; -30 in the client's constants): the npc's stage-unit y offset.</summary>
    public float NpcOffset = -30;
    /// <summary>
    /// A PC's FUN_141670500 (PCBase m_f168): the PC constructor sets it to OffsetPcChatballoon (pc.cpp:661; -30 in the
    /// client's constants) and nothing changes it, so it is one value for every PC.
    /// </summary>
    public float PcOffset = -30;

    /// <summary>UIEmoticon::Entity (uiemoticon.cpp @0x14192ef40) over UIHudEntity::TimerEntity and Entity (uihudentity.cpp).</summary>
    public sealed class Entity
    {
        public Actor Actor;          // m_1c, the actor
        public object Clip;          // m_38
        /// <summary>m_b0: 0 npc, 1 quest, 2 status, 3 microgame, 4 none.</summary>
        public int Kind = 4;
        /// <summary>m_b8: the movie name set from the npc's iconName.</summary>
        public string Icon = "";
        public bool Reopen;          // m_48: open on the next shown frame
        public bool Active;          // m_4c
        public bool Hidden;          // m_58
        public bool Held;            // m_60 (TimerEntity): shown without the timer
        public long TimerEnd = long.MinValue;   // m_68 with m_64 = 99999999 ms
        public bool ClipVisible;     // the clip's visibility as vfunc_5 / vfunc_7 left it
        public string Opened;        // the name the last open passed
        public float X, Y;           // the clip's place, stage units
        public bool Placed;

        public bool TimerRunning(long now) => now < TimerEnd;
    }

    const long TimerMs = 99999999;   // m_64

    readonly Dictionary<int, Entity> entities = new();    // m_a8
    readonly LinkedList<Entity> pool = new();             // m_78

    /// <summary>The entities by actor id, for the shots and tests.</summary>
    public IReadOnlyDictionary<int, Entity> Entities => entities;
    /// <summary>The clips made by createEntity so far.</summary>
    public int ClipsMade { get; private set; }

    /// <summary>InitNpcMovieNames (@0x14192e8f0): the movie of each npc kind; 500 has none.</summary>
    static readonly Dictionary<int, string> NpcMovies = new()
    {
        [2] = "emoticon_movie_npc_warehouse", [3] = "emoticon_movie_npc_mail",
        [0xb] = "emoticon_movie_npc_equip", [0xc] = "emoticon_movie_npc_equip",
        [0xd] = "emoticon_movie_npc_shopetc", [0xe] = "emoticon_movie_npc_ugc", [0xf] = "emoticon_movie_npc_shopetc",
        [0x51] = "emoticon_movie_npc_doctor", [0x52] = "emoticon_movie_npc_trans", [0x53] = "emoticon_movie_npc_container",
        [0x54] = "emoticon_movie_npc_landagent", [0x50] = "emoticon_movie_npc_headhunter", [500] = "",
    };

    /// <summary>OnLoadComplete (@0x14192fd10): CreateEntityCache(m_68), with a count of 0: no clip is made ahead.</summary>
    public override void OnLoadComplete() { }

    /// <summary>The root stays where the movie put it, shown.</summary>
    public override void Layout(double stageW, double stageH) => Host.SetVisible(Host.Entity, true);

    /// <summary>GetNpcMovieName (@0x14192ebf0): the kind's movie, else an officer npc's "emoticon_movie_npc_{symbol}", else "".</summary>
    public string NpcMovieName(int kind)
    {
        if (NpcMovies.TryGetValue(kind, out var name)) return name;
        return OfficerSymbol(kind) is { } s ? "emoticon_movie_npc_" + s : "";
    }

    /// <summary>GetQuestMovieName (@0x14192ed20): 0 start and 2 complete with the quest's kind suffix, 1 progress, else "".</summary>
    public string QuestMovieName(int questId, int state) => state switch
    {
        0 => "emoticon_movie_quest_start" + NpcQuestMarks.Suffix(QuestOf(questId)),
        2 => "emoticon_movie_quest_complete" + NpcQuestMarks.Suffix(QuestOf(questId)),
        1 => "emoticon_movie_quest_progress",
        _ => "",
    };

    /// <summary>FUN_14192fa50: the name open gets.</summary>
    public string MovieName(Entity e)
    {
        var a = e.Actor;
        if (e.Kind == 1 && a is { IsNpc: true }) return QuestMovieName(a.Quest.QuestId, a.Quest.State);
        if (!string.IsNullOrEmpty(e.Icon)) return e.Icon;
        if (e.Kind == 0 && a is { IsNpc: true }) return NpcMovieName(a.NpcKind);
        return "";
    }

    // ---- the entity's states (uiemoticon.cpp, uihudentity.cpp) --------------------------------------------------------

    /// <summary>vfunc_2: Entity::vfunc_2 (m_48 = m_4c = 1) and the timer started for m_64.</summary>
    void Start(Entity e) { e.Reopen = true; e.Active = true; e.TimerEnd = TickMs() + TimerMs; }

    /// <summary>vfunc_3: Entity::vfunc_3 (m_48 = m_4c = 0), m_60 = 0, the timer expired, then vfunc_7 (the clip hidden).</summary>
    void Stop(Entity e) { e.Reopen = false; e.Active = false; e.Held = false; e.TimerEnd = long.MinValue; Hide(e); }

    /// <summary>vfunc_7: the clip hidden.</summary>
    void Hide(Entity e) { e.ClipVisible = false; if (e.Clip != null) Host.SetVisible(e.Clip, false); }

    /// <summary>FUN_140f48e80: m_58 set; clearing it asks for a new open (FUN_140f48d80).</summary>
    static void SetHidden(Entity e, bool hidden)
    {
        if (e.Hidden == hidden) return;
        if (!hidden) e.Reopen = true;
        e.Hidden = hidden;
    }

    /// <summary>
    /// vfunc_5: Entity::vfunc_5 (the clip shown, m_48 = 0), open(FUN_14192fa50()) and validateNow (vfunc_24(true)); the
    /// status kind's name is used once.
    /// </summary>
    void Open(Entity e)
    {
        e.ClipVisible = true;
        e.Reopen = false;
        if (e.Clip != null)
        {
            Host.SetVisible(e.Clip, true);
            e.Opened = MovieName(e);
            Host.Invoke(e.Clip, "open", e.Opened);
            Host.Invoke(e.Clip, "validateNow");
        }
        if (e.Kind == 2) e.Icon = "";
    }

    /// <summary>
    /// FUN_14192f910: an npc's refresh. A quest mark (state not 4) is kind 1, started; else kind 0, started when it has a
    /// movie name, else kind 4 and stopped.
    /// </summary>
    public void Refresh(Entity e)
    {
        if (e.Actor is not { IsNpc: true } a) return;
        if (a.Quest.State != 4) { e.Kind = 1; Start(e); return; }
        e.Kind = 0;
        if (MovieName(e).Length != 0) Start(e);
        else { e.Kind = 4; Stop(e); }
    }

    /// <summary>
    /// GetOrCreateEntity (@0x141930000): the actor's entity is released first; a pooled one is handed over, else the root's
    /// createEntity(id, m_70, false) makes the clip and the new entity runs its constructor's refresh (@0x14192ef40).
    /// STILL-OPEN: IsActorGone and IsUpperTargetId (the pooled clip's updateEntity) are not ported; the flag is false.
    /// </summary>
    public Entity GetOrCreate(Actor a)
    {
        if (Host?.Entity == null || a == null) return null;
        Release(a.ObjectId);
        if (pool.First is { } node)
        {
            pool.RemoveFirst();
            var reused = node.Value;
            reused.Actor = a;          // FUN_140f48ce0: the actor id, the anchor cache cleared
            entities[a.ObjectId] = reused;
            return reused;
        }
        var clip = Host.Invoke(Host.Entity, "createEntity", (double)a.ObjectId, EntityClass, false);
        if (Ms2.Avm2.Rt.IsNullish(clip)) return null;
        ClipsMade++;
        var e = new Entity { Actor = a, Clip = clip };
        entities[a.ObjectId] = e;
        Hide(e);                                 // the Entity ctor's FUN_140f48dc0(0)
        Refresh(e);                              // the UIEmoticon::Entity ctor
        return e;
    }

    /// <summary>
    /// ReleaseEntity (uihudentity.cpp @0x140f49c00, RemoveEmoticonEntity from PCBase's teardown): vfunc_4 (the clip hidden;
    /// m_48, m_4c, m_50, m_58 cleared; kind 4, no icon) and the entity pooled. The timer and m_60 stay.
    /// </summary>
    public void Release(int actorId)
    {
        if (!entities.Remove(actorId, out var e)) return;
        Hide(e);
        e.Reopen = e.Active = e.Hidden = false;
        e.Kind = 4;
        e.Icon = "";
        e.Actor = null;
        pool.AddLast(e);
    }

    // ---- the pc side (pc.cpp, mypc.cpp, statemicrogame.cpp) ----------------------------------------------------------

    /// <summary>PC::vfunc_83 / MyPC::vfunc_83: the PC's entity (m_spA88), made by GetEmoticonEntity when it has none.</summary>
    public Entity PcEntity(Actor a)
    {
        if (a == null) return null;
        if (entities.TryGetValue(a.ObjectId, out var e) && e.Actor == a) return e;
        return GetOrCreate(a);
    }

    /// <summary>
    /// FUN_140b87ad0's step for one PC (@0x140b87ad0): its entity's kind (FUN_14192f8b0), icon (FUN_14192f8d0) and vfunc_2
    /// (started, the timer running for m_64).
    /// </summary>
    public Entity ShowKind(Actor a, int kind, string icon)
    {
        var e = PcEntity(a);
        if (e == null) return null;
        e.Kind = kind;
        e.Icon = icon ?? "";
        Start(e);
        return e;
    }

    /// <summary>FUN_140b87cc0's step for one PC (@0x140b87cc0): vfunc_3 on its entity (stopped, the clip hidden).</summary>
    public void StopActor(Actor a)
    {
        if (a != null && entities.TryGetValue(a.ObjectId, out var e) && e.Actor == a) Stop(e);
    }

    // ---- the npc side (unit_14108e1e0_npcactorandvibrate.cpp) -------------------------------------------------------

    /// <summary>
    /// CNpc::vfunc_83 (@0x1410903b0): none while <see cref="ProgressiveLoading"/> is on and the actor is not added; else the
    /// npc's entity (m_spA88), made for a friendly npc (vfunc_116 above 0) when it has none.
    /// </summary>
    public Entity NpcEntity(Actor a)
    {
        if (ProgressiveLoading && !a.ActorAdded) return null;
        if (entities.TryGetValue(a.ObjectId, out var e)) return e;
        return a.Friendly > 0 ? GetOrCreate(a) : null;
    }

    /// <summary>GameObject::vfunc_12 (@0x14123b9d0): the actor was added (m_unk_c8 = 1). CNpc::vfunc_12 asks for no emoticon.</summary>
    public static void OnActorAdded(Actor a) => a.ActorAdded = true;

    /// <summary>
    /// The CNpc spawn's emoticon (CNpc::vfunc_10, npcactorandvibrate.cpp:561-577): when vfunc_83 gives one, an iconName other
    /// than "empty" holds it (m_60), kind 0 with that name, started; no iconName and a kind above 0 holds it as kind 0,
    /// started; then RefreshQuestState. None (and no RefreshQuestState) when vfunc_83 gives none.
    /// </summary>
    public Entity SpawnNpc(Actor a, Func<NpcQuestMarks.Mark> questState)
    {
        var e = NpcEntity(a);
        if (e == null) return null;
        if (!string.IsNullOrEmpty(a.Icon))
        {
            if (a.Icon != "empty") { e.Held = true; e.Kind = 0; e.Icon = a.Icon; Start(e); }
        }
        else if (a.NpcKind > 0) { e.Held = true; e.Kind = 0; Start(e); }
        RefreshQuestState(a, questState);
        return e;
    }

    /// <summary>
    /// CNpc::vfunc_53, the npc's update (@0x1410952f0): with quests, every 1000 ms the mark is asked for again (m_nE10); then
    /// RefreshQuestState when asked.
    /// </summary>
    public void NpcTick(Actor a, Func<NpcQuestMarks.Mark> questState)
    {
        long now = TickMs();
        if (a.HasQuests && now - a.QuestTickAt > 1000) { a.QuestTickAt = now; a.QuestDirty = true; }
        if (a.QuestDirty) RefreshQuestState(a, questState);
    }

    /// <summary>
    /// UIEmoticon::Entity::FUN_14192fbd0 (@0x14192fbd0, uiemoticon.cpp:391) for every entity: its npc's FUN_141093e90 sets m_nE10, so
    /// the npc's next update (CNpc::vfunc_53, uiemoticon's <see cref="NpcTick"/>) refreshes its quest mark at once instead of at its
    /// next 1000 ms tick. The client's entity is a UIQuestEventListener (accepted 1, completed 2, progress 3, removed 5, result
    /// 7: uiemoticon.cpp:287-313) and a UIStatusEventListener; each of those calls reaches every entity, and an entity of a
    /// player does nothing.
    /// The status listener's slots oa0_9 (level) and oa0_7 (job) call it too (uiemoticon.cpp:275-284): the level through
    /// NotifyStatusChanged(6) at a level up (scenestategame.cpp:9562, uistatuseventlistener.cpp event 6), the job through
    /// NotifyStatusChanged(4) on a job change (scenestategame.cpp:7463/7485/7509); a quest's availability depends on both.
    /// </summary>
    public void MarkQuestChanged()
    {
        foreach (var e in entities.Values)
            if (e.Actor is { IsNpc: true } a) a.QuestDirty = true;
    }

    /// <summary>
    /// A quest packet applied to the book: the listeners the entity has are called for it (<see cref="QuestEventReachesEntities"/>).
    /// A start, a count change and a completion reach the entity only for a quest of a general type (<see cref="ReachesGeneralSlot"/>),
    /// a give-up or an expiry (vfunc_5, with the quest object) only for a quest with data, and a result (vfunc_7, the id alone)
    /// always.
    /// </summary>
    public void OnQuestPacket(Ms2.Net.Packets.QuestMessage q, bool questWasKnown)
    {
        if (!QuestEventReachesEntities(q, questWasKnown)) return;
        bool reaches = q switch
        {
            Ms2.Net.Packets.QuestMessage.Start s => ReachesGeneralSlot(s.Id),
            Ms2.Net.Packets.QuestMessage.Update u => ReachesGeneralSlot(u.Id),
            Ms2.Net.Packets.QuestMessage.Complete d => ReachesGeneralSlot(d.Id),
            Ms2.Net.Packets.QuestMessage.Abandon a => QuestOf(a.Id) != null,
            Ms2.Net.Packets.QuestMessage.Expired x => x.Ids.Any(id => QuestOf(id) != null),
            _ => true,
        };
        if (reaches) MarkQuestChanged();
    }

    /// <summary>The book's count of a quest changed (the mode 3 packet, or UpdateQuestProgress's recount of a held item, meso or worn
    /// item count in either direction, silent or not): the quest listeners' vfunc_3 (questmanager_2.cpp:1416).</summary>
    public void OnQuestProgress(int questId)
    {
        if (ReachesGeneralSlot(questId)) MarkQuestChanged();
    }

    /// <summary>
    /// UIQuestEventDispatcher vfunc_1 / vfunc_2 / vfunc_3 (@0x141aa88e0 / @0x141aa8a30 / @0x141aa8b70, uiquesteventlistener.cpp:222-320)
    /// send a start, a completion and a count change of quest types 4, 3, 5, 7 and 10 to listener slots 9, 8, 10, 11 and 12, which
    /// the entity does not override (it has 1, 2, 3, 5 and 7, uiemoticon.cpp:287-313); other types go to slots 1, 2 and 3. The
    /// client keeps no quest without data (CQuest::Init fails, questmanager_2.cpp:1010), so no slot is called for one; our book
    /// keeps its record, so each slot asks for the quest's data.
    /// </summary>
    bool ReachesGeneralSlot(int questId) => QuestOf(questId) is { } d && QuestEventListeners.GeneralType(d.Type);

    /// <summary>NotifyStatusChanged(6) at the own level up (scenestategame.cpp:9562): the status listener's oa0_9 (uiemoticon.cpp:275-284).</summary>
    public void OnOwnLevelChanged(int was, int now) => MarkQuestChanged();

    /// <summary>NotifyStatusChanged(4) at the own job change (scenestategame.cpp:7463/7485/7509): the status listener's oa0_7.</summary>
    public void OnOwnJobChanged() => MarkQuestChanged();

    /// <summary>Every count change of the book reaches <see cref="OnQuestProgress"/> (<see cref="Ms2.Net.Packets.QuestBook.ProgressUpdated"/>).</summary>
    public void WatchQuestBook(Ms2.Net.Packets.QuestBook book) => book.ProgressUpdated += OnQuestProgress;

    public void UnwatchQuestBook(Ms2.Net.Packets.QuestBook book) => book.ProgressUpdated -= OnQuestProgress;

    /// <summary>
    /// Whether a quest packet calls the quest event listeners (CQuestManager's quest packet handler, questmanager_2.cpp:1017-1073):
    /// mode 2 accepted (vfunc_1), mode 3 progress (vfunc_3), mode 4 completed (vfunc_2), mode 5 result (vfunc_7), modes 6 and 7
    /// removed or expired (vfunc_5); modes 3, 4, 6 and 7 only for a quest the book had (the vfunc_o10_3 lookup).
    /// Tracking (mode 9, vfunc_6), the lists and the other modes call none the entity listens to.
    /// </summary>
    public static bool QuestEventReachesEntities(Ms2.Net.Packets.QuestMessage q, bool questWasKnown) => q switch
    {
        Ms2.Net.Packets.QuestMessage.Start => true,
        Ms2.Net.Packets.QuestMessage.Update => questWasKnown,
        Ms2.Net.Packets.QuestMessage.Complete => questWasKnown,
        Ms2.Net.Packets.QuestMessage.Result => true,
        Ms2.Net.Packets.QuestMessage.Abandon => questWasKnown,
        Ms2.Net.Packets.QuestMessage.Expired => questWasKnown,
        _ => false,
    };

    /// <summary>
    /// CNpc::RefreshQuestState (@0x141093c80): a friendly npc with quests gets GetNpcQuestState(npc, all = 0) again; when the
    /// icon or the state changed, vfunc_83's emoticon (made now if the npc has none) refreshes (FUN_14192f910).
    /// </summary>
    public void RefreshQuestState(Actor a, Func<NpcQuestMarks.Mark> questState)
    {
        a.QuestDirty = false;
        if (a.Friendly == 0 || !a.HasQuests) return;
        var was = a.Quest;
        a.Quest = questState();
        if (was.Icon != a.Quest.Icon || was.State != a.Quest.State)
            if (NpcEntity(a) is { } e) Refresh(e);
    }

    // ---- the talk (UITalkManager, uitalkcinematic.cpp) ---------------------------------------------------------------

    /// <summary>
    /// UITalkManager::SetNpcNameTag (@0x141b1e990, NpcTalk mode 3 sub 1): the talk npc's vfunc_83 emoticon, when there is
    /// one, becomes the status kind (FUN_14192f8b0(2)) with the packet's text as its movie name (FUN_14192f8d0, m_b8),
    /// started (vfunc_2).
    /// </summary>
    public Entity SetNpcNameTag(Actor a, string text)
    {
        if (a == null || NpcEntity(a) is not { } e) return null;
        e.Kind = 2;
        e.Icon = text ?? "";
        Start(e);
        return e;
    }

    /// <summary>
    /// The talk page shown (UITalkManager FUN_141b204d0, uitalkcinematic.cpp:1562-1565): the talk npc's vfunc_83 emoticon
    /// gets FUN_14192f9f0(m_nSubMode): the status kind, unless the last mode 3 packet was the name tag (sub 1), goes back
    /// to none with no name and refreshes (FUN_14192f910).
    /// </summary>
    public void TalkPageShown(Actor a, int subMode)
    {
        if (a == null || NpcEntity(a) is not { } e) return;
        if (e.Kind != 2 || subMode == 1) return;
        e.Kind = 4;
        e.Icon = "";
        Refresh(e);
    }

    // ---- the frame (UIHudEntity::vfunc_15, uihudentity.cpp @0x140f49950) ----------------------------------------------

    /// <summary>
    /// Entity::vfunc_8 of UIEmoticon (@0x14192f5a0), TimerEntity (@0x140f49540) and Entity (@0x140f490b0): 1 hides the clip.
    /// </summary>
    int HideTest(Entity e)
    {
        var a = e.Actor;
        if (a == null) return 1;
        if (a.Balloon?.Invoke() is { Active: true } && e.Kind != 1 && e.Kind != 3) return 1;
        if (SceneHidesEmoticons())
        {
            if (e.Kind != 2) return 1;
        }
        else if (e.Kind == 2)
        {
            e.Kind = 4;
            Refresh(e);
            return 1;
        }
        if (!e.Held && !e.TimerRunning(TickMs())) return 1;
        if (a.Distance > VisibleDistance) return 1;
        if (a.Hidden) return 1;
        return 0;
    }

    /// <summary>
    /// Every frame, per entity of an actor still there: an inactive one (m_4c 0) is skipped; one the camera cannot project
    /// (<paramref name="project"/> null) or that the tests hide is hidden once; else it is opened when asked (m_48) and
    /// placed (vfunc_6). <paramref name="project"/> gives the actor's anchor (vfunc_10, its "Eff_UI" dummy) on the stage
    /// (the screen point times GetMovieScale) and the camera-pitch shift there (FUN_1412762d0).
    /// </summary>
    public void Process(Func<Actor, (float X, float Y, float Shift)?> project)
    {
        if (Host?.Entity == null) return;
        foreach (var e in entities.Values)
        {
            if (e.Actor == null || !e.Active) continue;
            var pt = project(e.Actor);
            if (pt == null || HideTest(e) != 0)
            {
                if (!e.Hidden) { SetHidden(e, true); Hide(e); }
                continue;
            }
            if (e.Hidden) SetHidden(e, false);
            if (e.Reopen) Open(e);
            Place(e, pt.Value);
        }
    }

    /// <summary>
    /// vfunc_6 (@0x14192f3a0): an npc's point moves by OffsetNpcEmoticon, a PC's by its FUN_141670500 (<see cref="PcOffset"/>);
    /// kind 3 by -90, kind 2 by 30; then the camera-pitch shift; SetPositionFloat.
    /// </summary>
    void Place(Entity e, (float X, float Y, float Shift) pt)
    {
        float x = pt.X, y = pt.Y;
        if (e.Actor.IsNpc) y += NpcOffset;
        else if (e.Actor.IsPc) y += PcOffset;
        if (e.Kind == 3) y += -90f;
        else if (e.Kind == 2) y += 30f;
        y += pt.Shift;
        if (e.Clip == null) return;
        if (e.Clip is AsDisplayObject clip) clip.OffStage = Outside(x, y);
        if (e.Placed && x == e.X && y == e.Y) return;
        e.X = x; e.Y = y; e.Placed = true;
        Host.Set(e.Clip, "x", (double)x);
        Host.Set(e.Clip, "y", (double)y);
    }

    /// <summary>How far from its point an emoticon can draw, in stage units, to either side, up and down: a little more than
    /// the largest movie the client has does in any of its frames (145, 219 and 79). They stand over their point, so one above
    /// the view is out of it much sooner than one below.</summary>
    public const double ReachSide = 180, ReachUp = 260, ReachDown = 110;

    /// <summary>
    /// No part of an emoticon at the point is on the stage: an actor in front of the camera but beside, above or below the
    /// view. The client goes on placing such a clip and its renderer culls it; ours leaves the clip undrawn while it plays on
    /// (<see cref="AsDisplayObject.OffStage"/>), so it comes back at the frame it would be at.
    /// </summary>
    bool Outside(float x, float y)
    {
        var p = Host.Player;
        return x < -ReachSide || x > p.StageW + ReachSide || y < -ReachDown || y > p.StageH + ReachUp;
    }
}

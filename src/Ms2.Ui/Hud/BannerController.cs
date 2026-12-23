namespace Ms2.Ui.Hud;

/// <summary>
/// UIBanner (client/ms2/uibanner.cpp, UI 0x4e30, "Banner"), the C++ side of uibanner: the micro game banner a player stands
/// under while waiting for a partner (rock paper scissors or the couple dance). A UIHudEntity like
/// <see cref="TamingBarController"/>: one movie for every player, whose root makes one "banner_body" clip per player
/// (createEntity); a released player's entity goes to a pool and is handed to the next one. Each clip (BannerBody) makes the
/// banner of its type (banner_rps / banner_couple_dance) on open({type, gameOID}) and plays it out on close(); a click on
/// the banner calls onClick(gameOID) back.
/// <para>
/// Who has one: a PC (PC::vfunc_87 @0x141657600 makes it through GetBannerEntity @0x140ba8cf0 on first use; PCBase's
/// teardown releases it, FUN_140ba8d70, pcbase.cpp:896). PCBase::FUN_1416700b0 (@0x1416700b0, pcbase.cpp:2285) is its
/// only feed: type 0 stops it (vfunc_3), any other sets the type and starts it (vfunc_2). The banner state (StateBanner,
/// statebannerdata.cpp, state 0x3b) calls it: entering with the record's banner id (StateBannerData::vfunc_2
/// @0x140b7ef00 reads it from the record's animation string), sub 0x97 with the id again, sub 0x98 and leaving with 0.
/// The remote PC side is RemotePcStates (BannerChanged).
/// </para>
/// </summary>
public sealed class BannerController : UiController
{
    public const int UiId = 0x4e30;

    public override string Movie => "uibanner";
    public override bool FullViewportOverlay => true;
    protected override string EntityMethod => "createEntity";
    protected override bool IsDialog => false;              // a UIHudEntity (UIHeadUpDisplay)
    public override string TypeName => "Banner";             // GetTypeName (@0x140ba89e0)
    public override int LoadLayer => CommonDepth.ChatBalloon;   // LoadSwf(7) (uiservice.cpp:955)

    /// <summary>m_70 (the ctor @0x140ba87d0): the movie class of each player's clip.</summary>
    public const string EntityClass = "banner_body";
    /// <summary>The banner types (BannerType; the movie's BannerTypeRps / BannerTypeCoupleDance) the ctor's listeners take.</summary>
    public const int BannerRps = 1, BannerCoupleDance = 2;
    /// <summary>The node the banner hangs from (vfunc_2 @0x140ba8340: FUN_140ba8740).</summary>
    public const string Node = "Eff_Foot_World";
    /// <summary>vfunc_6 (@0x140ba8540): the clip's x is the node's screen x less 110.</summary>
    public const float ShiftX = 110f;

    /// <summary>Entity m_54 (the Entity ctor @0x140ba8280): client constants +0x320, read under the HpBarDistance key with
    /// 1500 by default (constantsblocks: HpBarDistance2.Define("HpBarDistance", 1500)).</summary>
    public float VisibleDistance = 1500;
    /// <summary>IsUpperTargetId (@0x140930110): the object is the local player's.</summary>
    public Func<int, bool> IsUpperTarget = _ => false;
    /// <summary>CameraMgr FUN_140a18070, which vfunc_5 asks before it opens a clip (the camera is set up).</summary>
    public Func<bool> CameraReady = () => true;

    /// <summary>
    /// m_f0 (the ctor): the click listener per banner type, UIBannerEventListenerRpsGame (1, vfunc_1 @0x140bac2f0) and
    /// UIBannerEventListenerCoupleDance (2, vfunc_1 @0x140bac880); each is given the clicked entity's PC. The scene supplies
    /// them (<see cref="MicrogameManager.RpsChallenge"/> / <see cref="MicrogameManager.DanceChallenge"/>).
    /// </summary>
    public readonly Dictionary<int, Action<Actor>> Listeners = new();

    /// <summary>What the banner reads from a PC (PCBase).</summary>
    public sealed class Actor
    {
        public int ObjectId;
        /// <summary>The PC's character id, which the click listeners send.</summary>
        public long CharacterId;
        /// <summary>IsDead: vfunc_8 passes it to the base test as its flag (a dead PC skips the hidden tests).</summary>
        public bool Dead;
        /// <summary>GameObject m_unk_bc: the distance to the local player (Entity::FUN_140f48e20).</summary>
        public float Distance;
        /// <summary>The PC's current state is 0x3f (GetCurStateId): the banner hides (<see cref="PcHudState"/>).</summary>
        public bool StateHidden;
        /// <summary>The hidden flag (FUN_14123c660, a rider only with its ridee hidden) or the buff list's hide (FUN_141674bc0):
        /// the banner hides while the PC lives (<see cref="PcHudState"/>).</summary>
        public bool Hidden;
        /// <summary>PC m_spAC8: the PC's banner, made by vfunc_87.</summary>
        public Entity Banner;
    }

    /// <summary>UIBanner::Entity (@0x140ba8280) over UIHudEntity::Entity.</summary>
    public sealed class Entity
    {
        public Actor Actor;          // m_1c
        public object Clip;          // m_38
        /// <summary>m_60: the banner type (FUN_140ba8720 / FUN_140ba8700).</summary>
        public int Type;
        public bool Reopen;          // m_48: open on the next shown frame
        public bool Active;          // m_4c
        public bool Hidden;          // m_58
        public bool ClipVisible;     // the clip's visibility (FUN_140f48dc0)
        public int Opens, Closes;
        public float X, Y;           // the clip's place, stage units
        public bool Placed;
    }

    readonly Dictionary<int, Entity> entities = new();    // m_a8
    readonly LinkedList<Entity> pool = new();             // m_78

    /// <summary>The entities by object id, for the shots and tests.</summary>
    public IReadOnlyDictionary<int, Entity> Entities => entities;
    /// <summary>The clips made by createEntity so far.</summary>
    public int ClipsMade { get; private set; }
    /// <summary>The clicks the listeners took, and the last clicked object id.</summary>
    public int Clicks { get; private set; }
    public int LastClicked { get; private set; }

    /// <summary>OnLoadComplete (@0x140ba8a30): CreateEntityCache(m_68), whose count stays 0: no clip is made ahead.</summary>
    public override void OnLoadComplete() { }

    /// <summary>The root stays where the movie put it, shown.</summary>
    public override void Layout(double stageW, double stageH) => Host.SetVisible(Host.Entity, true);

    /// <summary>
    /// vfunc_28 (@0x140ba8a60): "onClick" pops the clip's gameOID (BannerEntity.onMouseUp) and runs OnClick
    /// (@0x140ba8b80): the entity of that object (FindEntity), the listener of its type, which takes the entity's PC. Every
    /// other name is taken (returns 1).
    /// </summary>
    public override bool OnCallback(string name, object[] args)
    {
        if (!string.Equals(name, "onClick", StringComparison.OrdinalIgnoreCase)) return true;
        if (args == null || args.Length < 1) return false;   // SetArgsIfAny failed: the assert, 0
        OnClick((int)(uint)Ms2.Avm2.Rt.ToNumber(args[0]));
        return true;
    }

    /// <summary>OnClick (@0x140ba8b80): FindEntity (none for an object gone), then the listener of the entity's m_60.</summary>
    public void OnClick(int actorId)
    {
        if (!entities.TryGetValue(actorId, out var e) || e.Actor == null) return;
        if (!Listeners.TryGetValue(e.Type, out var listener) || listener == null) return;
        Clicks++;
        LastClicked = actorId;
        listener(e.Actor);
    }

    /// <summary>FUN_140f48dc0: the clip's visibility.</summary>
    void SetClipVisible(Entity e, bool visible)
    {
        e.ClipVisible = visible;
        if (e.Clip != null) Host.SetVisible(e.Clip, visible);
    }

    /// <summary>FUN_140f48e80: m_58 set; clearing it asks for a new open (FUN_140f48d80).</summary>
    static void SetHidden(Entity e, bool hidden)
    {
        if (e.Hidden == hidden) return;
        if (!hidden) e.Reopen = true;
        e.Hidden = hidden;
    }

    /// <summary>vfunc_7 (@0x140ba85e0): the clip's close() (BannerBody plays "close" and then hides its banner).</summary>
    void Close(Entity e)
    {
        if (e.Clip == null) return;
        e.Closes++;
        Host.Invoke(e.Clip, "close");
    }

    /// <summary>vfunc_5 (@0x140ba83e0): UIHudEntity::Entity::vfunc_5 (the clip shown, m_48 = 0); then, with the camera set
    /// up and the PC there, open({type: m_60, gameOID: the PC's object id}).</summary>
    void Open(Entity e)
    {
        SetClipVisible(e, true);
        e.Reopen = false;
        if (!CameraReady()) return;
        if (e.Actor == null || e.Clip == null) return;
        e.Opens++;
        Host.Invoke(e.Clip, "open", Host.Obj(("type", e.Type), ("gameOID", (uint)e.Actor.ObjectId)));
    }

    /// <summary>
    /// GetOrCreateEntity (@0x140ba8f90): the PC's entity is released first; a pooled one is handed over (its clip moved by
    /// updateEntity when the local player's is involved), else the root's createEntity(id, m_70, false) makes the clip and
    /// a new entity (its clip hidden by the Entity ctor).
    /// </summary>
    public Entity GetEntity(Actor a)
    {
        if (Host?.Entity == null || a == null) return null;       // IsActorGone
        Release(a.ObjectId);
        Entity e;
        if (pool.First is { } node)
        {
            pool.RemoveFirst();
            e = node.Value;
            int old = e.Actor?.ObjectId ?? 0;
            if (a.ObjectId != old)
            {
                bool upper = IsUpperTarget(a.ObjectId);
                if ((IsUpperTarget(old) || upper) && e.Clip != null) Host.Invoke(Host.Entity, "updateEntity", e.Clip, upper);
            }
            e.Actor = a;               // FUN_140f48ce0
            entities[a.ObjectId] = e;
        }
        else
        {
            // the flag IsUpperTargetId gives is overwritten with false before the call
            var clip = Host.Invoke(Host.Entity, "createEntity", (double)a.ObjectId, EntityClass, false);
            if (Ms2.Avm2.Rt.IsNullish(clip)) return null;
            ClipsMade++;
            // the client's next render event runs the new clip's configUI before the first vfunc_5 can open it; our player
            // runs it on its next tick, so the clip is validated here (as the taming bar's)
            if (!Ms2.Avm2.Rt.ToBoolean(Host.Get(clip, "initialized"))) Host.Invoke(clip, "validateNow");
            e = new Entity { Actor = a, Clip = clip };
            entities[a.ObjectId] = e;
            SetClipVisible(e, false);                // the Entity ctor's FUN_140f48dc0(0)
        }
        return e;
    }

    /// <summary>
    /// ReleaseEntity (uihudentity.cpp @0x140f49c00; FUN_140ba8d70 from PCBase's teardown): vfunc_4 (@0x140ba83c0:
    /// Entity::vfunc_4 hides the clip and clears m_1c, m_48, m_4c, m_50, m_58) and the entity pooled. m_60 stays.
    /// </summary>
    public void Release(int actorId)
    {
        if (!entities.Remove(actorId, out var e)) return;
        SetClipVisible(e, false);
        e.Reopen = e.Active = e.Hidden = false;
        e.Actor = null;
        pool.AddLast(e);
    }

    // ---- the PC's side --------------------------------------------------------------------------------------------------

    /// <summary>PC::vfunc_87 (@0x141657600): the PC's banner (m_spAC8), made by GetBannerEntity(object id) on first use.</summary>
    public Entity BannerOf(Actor a)
    {
        if (a == null) return null;
        if (a.Banner != null) return a.Banner;
        return a.Banner = GetEntity(a);
    }

    /// <summary>
    /// PCBase::FUN_1416700b0 (@0x1416700b0, pcbase.cpp:2285): no banner, nothing; type 0 stops it (vfunc_3 @0x140ba8390:
    /// UIHudEntity::Entity::vfunc_3 clears m_48 and m_4c, then vfunc_7 closes the clip); any other sets m_60 and starts it
    /// (vfunc_2 @0x140ba8340: the "Eff_Foot_World" node, then m_48 = m_4c = 1).
    /// </summary>
    public void SetBanner(Actor a, int type)
    {
        var e = BannerOf(a);
        if (e == null) return;
        if (type == 0)
        {
            e.Reopen = false; e.Active = false;
            Close(e);
            return;
        }
        e.Type = type;
        e.Reopen = true; e.Active = true;
    }

    /// <summary>The PC's teardown: m_spAC8 dropped and FUN_140ba8d70(object id) releases its banner.</summary>
    public void Remove(Actor a)
    {
        if (a == null) return;
        a.Banner = null;
        Release(a.ObjectId);
    }

    // ---- the frame (UIHudEntity::vfunc_15, uihudentity.cpp @0x140f49950) ----------------------------------------------

    /// <summary>
    /// vfunc_8 (@0x140ba8640): 1 without a PC, else UIHudEntity::Entity::vfunc_8(IsDead()) (@0x140f490b0): past m_54, state
    /// 0x3f, and (only for a PC not dead) a hidden rider without a shown ridee or a hidden PC.
    /// </summary>
    int HideTest(Entity e)
    {
        var a = e.Actor;
        if (a == null) return 1;
        if (a.Distance > VisibleDistance) return 1;
        return new PcHudState(a.StateHidden, a.Hidden, a.Dead).HidesPart ? 1 : 0;
    }

    /// <summary>
    /// Every frame, per entity of a PC still there: an inactive one (m_4c 0) is skipped; one the camera cannot project
    /// (<paramref name="project"/> null) or that the tests hide is hidden once (vfunc_7); else it is opened when asked (m_48,
    /// vfunc_5) and placed (vfunc_6). <paramref name="project"/> gives the PC's "Eff_Foot_World" node (vfunc_10) on the
    /// stage (the screen point times GetMovieScale).
    /// </summary>
    public void Process(Func<Actor, (float X, float Y)?> project)
    {
        if (Host?.Entity == null) return;
        foreach (var e in entities.Values)
        {
            if (e.Actor == null || !e.Active) continue;
            var pt = project(e.Actor);
            if (pt == null || HideTest(e) != 0)
            {
                if (!e.Hidden) { SetHidden(e, true); Close(e); }
                continue;
            }
            if (e.Hidden) SetHidden(e, false);
            if (e.Reopen) Open(e);
            Place(e, pt.Value);
        }
    }

    /// <summary>vfunc_6 (@0x140ba8540): SetPositionFloat(x - 110, y) of the scaled screen point (no offset, no pitch shift).</summary>
    void Place(Entity e, (float X, float Y) pt)
    {
        if (e.Clip == null) return;
        float x = pt.X - ShiftX, y = pt.Y;
        if (e.Placed && x == e.X && y == e.Y) return;
        e.X = x; e.Y = y; e.Placed = true;
        Host.Set(e.Clip, "x", (double)x);
        Host.Set(e.Clip, "y", (double)y);
    }
}

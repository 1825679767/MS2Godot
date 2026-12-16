using Ms2.Formats.World;

namespace Ms2.Ui.Hud;

/// <summary>
/// UIPopupProfileImage (client/ms2/uipopupprofileimage.cpp, UI 0x4e57, "PopupProfileImage"), the C++ side of
/// uipopupprofileimage: another player's profile picture over its head for a while after its model loads. A UIHudEntity like
/// <see cref="BuffBalloonController"/>: one movie (LoadSwf(7), uiservice.cpp:953: the chat balloon layer) whose root
/// (HudEntityFactory) makes one "profile_ugc_balloon" clip per PC (createEntity); a released PC's entity goes to a pool. The
/// clip (profile_ugc_balloon : PopupProfileImage) shows its normal or dead frame by obj.dead, loads obj.imgPath into its
/// 50x50 picture and plays "_show" on open(obj); close() plays "_hide" (frame 32 hides it).
/// <para>
/// Who shows one: PC::vfunc_12 (pc.cpp:873-875) on the model load of a PC asks its entity (PC::vfunc_86 @0x141657470: made
/// and started on first use) and starts it (vfunc_2); MyPC::vfunc_86 (@0x141523630) gives none, so the own player never
/// shows one. The entity shows for PassengerProfileImageLifeTime, within PassengerProfileImageShowRange, while the PC's chat
/// balloon is not up; any hide (the timer, the range, the balloon, the 0x620001e sub scene) runs vfunc_7, whose
/// CPopupProfileImageMan::RemoveShown stops it until the next model load.
/// </para>
/// <para>
/// STILL-OPEN: CPopupProfileImageMan::AddShown (@0x141697760) has no recovered caller and IsExpiredWithDelay
/// (@0x141697260) none at all, so the manager's shown list stays empty in the client too; both are ported as read.
/// </para>
/// <para>
/// The Entity::vfunc_8 action state 0x3f, hidden and buff tests take <see cref="PcHudFeed"/>. PC::vfunc_12 runs once per
/// PC entity: WorldService::OnActorAdded (@0x141bbfb50) on the actor of the entity CreateObjectEntity (@0x141bbaf00) made;
/// a field PC's model path is never changed after (GameObject::ChangeModel's callers are the entity's vfunc_9, AvatarPC,
/// CloneCube and the npc), worn items load as their own KFM entities (CItemService::OnActorAdded), a ride is its own
/// Ridee entity (Ridee::vfunc_12 runs PCBase's, not PC's) and StateTransform plays an animation and an effect. So the
/// picture starts once per PC added to the field, and again only when the PC is added again.
/// </para>
/// </summary>
public sealed class PopupProfileImageController : UiController
{
    public override string Movie => "uipopupprofileimage";
    public override bool FullViewportOverlay => true;
    protected override string EntityMethod => "createEntity";
    protected override bool IsDialog => false;              // a UIHudEntity (UIHeadUpDisplay)
    public override int LoadLayer => CommonDepth.ChatBalloon;   // LoadSwf(7) (uiservice.cpp:953)
    /// <summary>GetTypeName (@0x141a8fad0).</summary>
    public override string TypeName => "PopupProfileImage";

    /// <summary>UiId of the class (GetPopupProfileImage(0x4e57)).</summary>
    public const int UiId = 0x4e57;
    /// <summary>m_70 (the ctor @0x141a8fa20): the movie class of each PC's clip.</summary>
    public const string EntityClass = "profile_ugc_balloon";
    /// <summary>The sub scene vfunc_8 hides the pictures in (GetSubSceneId() == 0x620001e; UIDamageText tests it too).</summary>
    public const int HidingSubScene = 0x620001e;

    /// <summary>What the picture reads from a PC.</summary>
    public sealed class Actor
    {
        public int ObjectId;
        /// <summary>PCBase FUN_141656a80: the character id (the picture's owner, CPopupProfileImageMan's key).</summary>
        public long CharacterId;
        /// <summary>FUN_141028be0(id, picture, 1, ""): the picture path open passes.</summary>
        public string ImagePath = "";
        /// <summary>IsDead: open's dead flag and vfunc_8's n (the riding tests skipped).</summary>
        public bool Dead;
        /// <summary>GameObject m_unk_bc: the distance to the local player.</summary>
        public float Distance;
        /// <summary>The action state 0x3f test of Entity::vfunc_8 (@0x140f490b0).</summary>
        public bool StateHidden;
        /// <summary>The riding and FUN_141674bc0 tests of Entity::vfunc_8, which a dead PC skips.</summary>
        public bool Hidden;
        /// <summary>PC::vfunc_85 (@0x1416573b0) -> FUN_140f48d40: the PC's chat balloon entity is active (m_4c).</summary>
        public Func<bool> ChatBalloonActive;
    }

    /// <summary>The time in ms (GetTickCountMs2): the entity's timer and the manager's times.</summary>
    public Func<long> TickMs = () => Environment.TickCount64;
    /// <summary>IsUpperTargetId (@0x140930110): the object is the local player's.</summary>
    public Func<int, bool> IsUpperTarget = _ => false;
    /// <summary>GFxSceneService GetSubSceneId: the sub scene now.</summary>
    public Func<int> SubScene = () => 0;
    /// <summary>PassengerProfileImageLifeTime (10000 ms): m_64 of every entity (the ctor @0x141a8f3a0) and the manager's m_expire.</summary>
    public int LifeTime = 10000;
    /// <summary>PassengerProfileImageShowRange (750): m_54 of every entity.</summary>
    public float ShowRange = 750;
    /// <summary>PassengerProfileImageSize (50): vfunc_5's scale, Size / 64 * 100 percent.</summary>
    public int Size = 50;

    /// <summary>CPopupProfileImageMan (popupprofileimagedata.cpp), the singleton: it finds a PC's entity through this
    /// controller (WorldService::FUN_141bd1530(char id) -> vfunc_86).</summary>
    public readonly PopupProfileImageMan Manager;

    public PopupProfileImageController()
    {
        Manager = new PopupProfileImageMan { TickMs = () => TickMs(), Stop = StopByCharacter };
    }

    /// <summary>
    /// Reads PassengerProfileImage* constants from table/constants.xml (placeholder/clientconstants.h:178-183).
    /// PassengerProfileImageLifeTime, PassengerProfileImageShowCooldown and PassengerProfileImageShowCooldownParty are
    /// Common::Constants::Value&lt;MS2Tick&gt; stored in seconds and converted to ms by UIPopupProfileImage::Entity::Entity
    /// (client/ms2/uipopupprofileimage.cpp:62, FUN_141a8fc10) and CPopupProfileImageMan (popupprofileimagedata.cpp:324,
    /// FUN_141697bc0).
    /// </summary>
    public void ApplyConstants(ClientConstants constants)
    {
        if (constants == null) return;
        LifeTime = (int)(constants.Float("PassengerProfileImageLifeTime", 10f) * 1000f);
        ShowRange = constants.Float("PassengerProfileImageShowRange", 750f);
        Size = constants.Int("PassengerProfileImageSize", 50);
        Manager.LifeTime = LifeTime;
        Manager.ShowNumber = constants.Int("PassengerProfileImageShowNumber", 3);
        Manager.ShowCooldown = (int)(constants.Float("PassengerProfileImageShowCooldown", 300f) * 1000f);
        Manager.ShowCooldownParty = (int)(constants.Float("PassengerProfileImageShowCooldownParty", 600f) * 1000f);
    }

    /// <summary>UIPopupProfileImage::Entity (@0x141a8f3a0) over UIHudEntity::TimerEntity and Entity.</summary>
    public sealed class Entity
    {
        public Actor Actor;          // m_1c
        public object Clip;          // m_38
        public bool Reopen;          // m_48: open on the next shown frame
        public bool Active;          // m_4c
        public bool Hidden;          // m_58
        public bool Held;            // m_60 (TimerEntity)
        public long TimerEnd = long.MinValue;   // the timer started for m_64
        public bool ClipVisible;
        /// <summary>The imgPath and dead flag the last open passed, and the scale it set.</summary>
        public string OpenedPath;
        public bool OpenedDead;
        public double Scale;
        public int Opens, Closes;
        public float X, Y;
        public bool Placed;

        public bool TimerRunning(long now) => now < TimerEnd;
    }

    readonly Dictionary<int, Entity> entities = new();    // m_a8
    readonly LinkedList<Entity> pool = new();             // m_78
    readonly Dictionary<Actor, Entity> profiles = new();  // PC m_spAB8
    readonly Dictionary<long, Actor> byCharacter = new(); // WorldService::FUN_141bd1530

    /// <summary>The entities by object id, for the shots and tests.</summary>
    public IReadOnlyDictionary<int, Entity> Entities => entities;
    /// <summary>The clips made by createEntity so far.</summary>
    public int ClipsMade { get; private set; }

    /// <summary>OnLoadComplete (@0x141a8fb20): CreateEntityCache(m_68), UIHudEntity's count of 0: no clip is made ahead.</summary>
    public override void OnLoadComplete() { }

    /// <summary>The root stays where the movie put it, shown.</summary>
    public override void Layout(double stageW, double stageH) => Host.SetVisible(Host.Entity, true);

    // ---- the entity's states (uipopupprofileimage.cpp, uihudentity.cpp) ------------------------------------------------

    /// <summary>vfunc_2 (@0x141a8f480) = TimerEntity::vfunc_2 (@0x140f49490): m_48 = m_4c = 1, the timer started for m_64.</summary>
    public void Start(Entity e)
    {
        if (e == null) return;
        e.Reopen = true; e.Active = true; e.TimerEnd = TickMs() + LifeTime;
    }

    /// <summary>vfunc_3 (@0x141a8f4a0): TimerEntity::vfunc_3 (m_48 = m_4c = 0, m_60 = 0, the timer expired), then close().</summary>
    public void Stop(Entity e)
    {
        if (e == null) return;
        e.Reopen = false; e.Active = false; e.Held = false; e.TimerEnd = long.MinValue;
        InvokeClose(e);
    }

    /// <summary>vfunc_7 (@0x141a8f880): CPopupProfileImageMan::RemoveShown(the PC's char id) (which stops it, vfunc_3), then close().</summary>
    void Close(Entity e)
    {
        if (e.Actor != null) Manager.RemoveShown(e.Actor.CharacterId);
        InvokeClose(e);
    }

    void InvokeClose(Entity e)
    {
        if (e.Clip == null) return;
        e.Closes++;
        Host.Invoke(e.Clip, "close");
    }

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

    /// <summary>
    /// vfunc_5 (@0x141a8f540): Entity::vfunc_5 (the clip shown, m_48 = 0); for a PC with a clip open({ imgPath:
    /// FUN_141028be0(char id, picture, 1, ""), dead: IsDead }), then SetScaleFloat(Size / 64 * 100) on both axes.
    /// </summary>
    void Open(Entity e)
    {
        SetClipVisible(e, true);
        e.Reopen = false;
        if (e.Actor == null || e.Clip == null) return;
        e.OpenedPath = e.Actor.ImagePath ?? "";
        e.OpenedDead = e.Actor.Dead;
        e.Opens++;
        Host.Invoke(e.Clip, "open", Host.Obj(("imgPath", e.OpenedPath), ("dead", e.OpenedDead ? 1 : 0)));
        float size = (float)Size / 64.0f * 100.0f;
        e.Scale = size / 100.0;
        // SetScaleFloat is GFx::Value::SetDisplayInfo: the display object's own matrix, past the CLIK UIComponent scaleX/Y
        // overrides (whose setter also writes width, and whose getter gives _width / _originalWidth)
        if (e.Clip is Ms2.Avm2.Flash.AsDisplayObject d) { d.scaleX = e.Scale; d.scaleY = e.Scale; }
    }

    /// <summary>
    /// GetEntity (through GetProfileImageEntity @0x141a8fb50): the PC's entity released first; a pooled one handed over (its
    /// clip moved by updateEntity when the local player's is involved), else createEntity(id, m_70, false) makes the clip
    /// and a new entity (its clip hidden).
    /// </summary>
    Entity GetEntity(Actor a)
    {
        if (Host?.Entity == null || a == null) return null;
        Release(a.ObjectId);
        if (pool.First is { } node)
        {
            pool.RemoveFirst();
            var reused = node.Value;
            int old = reused.Actor?.ObjectId ?? 0;
            if (a.ObjectId != old)
            {
                bool upper = IsUpperTarget(a.ObjectId);
                if ((IsUpperTarget(old) || upper) && reused.Clip != null) Host.Invoke(Host.Entity, "updateEntity", reused.Clip, upper);
            }
            reused.Actor = a;
            entities[a.ObjectId] = reused;
            return reused;
        }
        var clip = Host.Invoke(Host.Entity, "createEntity", (double)a.ObjectId, EntityClass, false);
        if (Ms2.Avm2.Rt.IsNullish(clip)) return null;
        ClipsMade++;
        var e = new Entity { Actor = a, Clip = clip };
        entities[a.ObjectId] = e;
        SetClipVisible(e, false);
        return e;
    }

    /// <summary>
    /// The release (FUN_141a8fbd0 @0x141a8fbd0 from PCBase's teardown, pcbase.cpp:895, into ReleaseEntity @0x140f49c00): vfunc_4
    /// (@0x141a8f510: Entity::vfunc_4, the clip hidden and m_1c, m_48, m_4c, m_50, m_58 cleared; then m_a0 = 0), the entity pooled.
    /// </summary>
    public void Release(int objectId)
    {
        if (!entities.Remove(objectId, out var e)) return;
        SetClipVisible(e, false);
        e.Reopen = e.Active = e.Hidden = false;
        e.Actor = null;
        pool.AddLast(e);
    }

    /// <summary>
    /// PC::vfunc_86 (@0x141657470, pc.cpp:1594): none while ProgressiveLoading is on and the PC's model is not added
    /// (<paramref name="notAdded"/>); else the PC's entity (m_spAB8), made and started (vfunc_2) on first use. The PC keeps
    /// its pointer after a release, until its teardown.
    /// </summary>
    public Entity ProfileOf(Actor a, bool notAdded = false)
    {
        if (a == null || notAdded) return null;
        if (profiles.TryGetValue(a, out var e)) return e;
        e = GetEntity(a);
        if (e == null) return null;
        profiles[a] = e;
        byCharacter[a.CharacterId] = a;
        Start(e);
        return e;
    }

    /// <summary>PC::vfunc_12 (pc.cpp:871-875), another PC's model loaded: the model added, then vfunc_86()->vfunc_2().</summary>
    public Entity ModelLoaded(Actor a)
    {
        var e = ProfileOf(a);
        Start(e);
        return e;
    }

    /// <summary>The PC's teardown (PCBase::vfunc_16, pcbase.cpp:895): its entity released and its pointer dropped.</summary>
    public void Remove(Actor a)
    {
        if (a == null) return;
        Release(a.ObjectId);
        profiles.Remove(a);
        if (byCharacter.TryGetValue(a.CharacterId, out var x) && x == a) byCharacter.Remove(a.CharacterId);
    }

    /// <summary>The manager's PC lookup (FUN_141bd1530(char id), then vfunc_86()->vfunc_3()): a PC of the field is stopped.</summary>
    void StopByCharacter(long characterId)
    {
        if (byCharacter.TryGetValue(characterId, out var a)) Stop(ProfileOf(a));
    }

    // ---- the frame (UIHudEntity::vfunc_15, uihudentity.cpp @0x140f49950) ----------------------------------------------

    /// <summary>
    /// vfunc_8 (@0x141a8f920): 1 without an actor, in the 0x620001e sub scene, or while the PC's chat balloon is active; else
    /// TimerEntity::vfunc_8 (@0x140f49540) with IsDead: not held and the timer over, then Entity::vfunc_8 (@0x140f490b0): past
    /// m_54, the 0x3f state, the riding tests.
    /// </summary>
    public int HideTest(Entity e)
    {
        var a = e.Actor;
        if (a == null) return 1;
        if (SubScene() == HidingSubScene) return 1;
        if (a.ChatBalloonActive?.Invoke() == true) return 1;
        if (!e.Held && !e.TimerRunning(TickMs())) return 1;
        if (a.Distance > ShowRange) return 1;
        if (a.StateHidden) return 1;
        if (a.Hidden && !a.Dead) return 1;
        return 0;
    }

    /// <summary>
    /// Every frame, per active entity: one the camera cannot project (<paramref name="project"/> null) or that the tests hide
    /// is hidden once (vfunc_7, which stops it); else opened when asked (m_48) and placed (vfunc_6). <paramref name="project"/>
    /// gives the PC's anchor (vfunc_10) on the stage (times GetMovieScale) and FUN_1412762d0's camera-pitch shift there.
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
                if (!e.Hidden) { SetHidden(e, true); Close(e); }
                continue;
            }
            if (e.Hidden) SetHidden(e, false);
            if (e.Reopen) Open(e);
            Place(e, pt.Value);
        }
    }

    /// <summary>vfunc_6 (@0x141a8f790): y plus vfunc_9 (Entity's, 0) and the pitch shift, then SetPositionFloat(x, y): no offset.</summary>
    void Place(Entity e, (float X, float Y, float Shift) pt)
    {
        if (e.Clip == null) return;
        float x = pt.X;
        float y = pt.Y + 0f;
        y += pt.Shift;
        if (e.Placed && x == e.X && y == e.Y) return;
        e.X = x; e.Y = y; e.Placed = true;
        Host.Set(e.Clip, "x", (double)x);
        Host.Set(e.Clip, "y", (double)y);
    }
}

/// <summary>
/// CPopupProfileImageMan (client/ms2/popupprofileimagedata.cpp): the PCs whose picture was shown (m_shown) and every PC ever
/// asked for (m_pending), by character id, with CPopupProfileImageData's time. RemoveExpired runs every world frame
/// (worldservice_1.cpp:9829).
/// </summary>
public sealed class PopupProfileImageMan
{
    /// <summary>CPopupProfileImageData (@0x141697140): the character id and the time it was shown.</summary>
    public sealed class Data
    {
        public long Id;
        public int Time;
    }

    public Func<long> TickMs = () => Environment.TickCount64;
    /// <summary>The PC of the character id, stopped (WorldService::FUN_141bd1530 -> vfunc_86()->vfunc_3()).</summary>
    public Action<long> Stop = _ => { };
    /// <summary>CPartyManager::IsMemberByCharId.</summary>
    public Func<long, bool> InParty = _ => false;
    /// <summary>m_expire: PassengerProfileImageLifeTime (10000 ms).</summary>
    public int LifeTime = 10000;
    /// <summary>m_maxCount: PassengerProfileImageShowNumber (3).</summary>
    public int ShowNumber = 3;
    /// <summary>m_expireA: PassengerProfileImageShowCooldown (300000 ms).</summary>
    public int ShowCooldown = 300000;
    /// <summary>m_expireB: PassengerProfileImageShowCooldownParty (600000 ms).</summary>
    public int ShowCooldownParty = 600000;

    readonly Dictionary<long, Data> pending = new();
    readonly Dictionary<long, Data> shown = new();
    readonly List<long> expired = new();

    public IReadOnlyDictionary<long, Data> Shown => shown;
    public IReadOnlyDictionary<long, Data> Pending => pending;

    int Now() => unchecked((int)TickMs());

    /// <summary>IsExpired (@0x141697200): now - time, unsigned, at least m_expire.</summary>
    public bool IsExpired(Data d, int now) => unchecked((uint)(now - d.Time)) >= unchecked((uint)LifeTime);

    /// <summary>IsExpiredWithDelay (@0x141697260): the party or other cooldown plus m_expire. No caller in the client.</summary>
    public bool IsExpiredWithDelay(Data d, int now)
    {
        uint delay = unchecked((uint)(InParty(d.Id) ? ShowCooldownParty : ShowCooldown) + (uint)LifeTime);
        return unchecked((uint)(now - d.Time)) >= delay;
    }

    /// <summary>
    /// AddShown (@0x141697760): 0 when ShowNumber are shown; a shown id gets the time again (1); an id asked for before
    /// (pending) gives 0; a new one goes into pending and shown with the time (1). No recovered caller.
    /// </summary>
    public int AddShown(long id)
    {
        int now = Now();
        if (shown.Count >= ShowNumber) return 0;
        if (shown.TryGetValue(id, out var d)) { d.Time = now; return 1; }
        if (pending.ContainsKey(id)) return 0;
        d = new Data { Id = id, Time = now };
        pending[id] = d;
        shown[id] = d;
        return 1;
    }

    /// <summary>RemoveShown (@0x1416979e0): out of the shown list, and the PC of the id stopped.</summary>
    public void RemoveShown(long id)
    {
        shown.Remove(id);
        Stop(id);
    }

    /// <summary>RemoveExpired (@0x141697430): each expired shown id's PC stopped, then the ids taken out.</summary>
    public void RemoveExpired()
    {
        if (shown.Count == 0) return;
        int now = Now();
        expired.Clear();
        foreach (var (id, d) in shown)
        {
            if (d == null) { expired.Add(id); continue; }
            if (IsExpired(d, now)) { Stop(id); expired.Add(id); }
        }
        foreach (var id in expired) shown.Remove(id);
    }
}

namespace Ms2.Ui.Hud;

/// <summary>
/// UISlimeEventBar (client/ms2/uihpbar.cpp:594-975, UI 0x4e65, "SlimeEventBar"), the C++ side of uislimeeventbar: the growth
/// gauge over a nurturing nest's pet (CubeSpawnObject, cubespawnobject.cpp). A UIHpBar like the other head-up bars: one movie
/// for every pet, whose root makes one "slimeEventBar" clip per pet (createEntity); a released pet's entity goes to the pool
/// and is handed to the next pet. Each clip (SlimeEventBar) shows the growth on its status bar (setValue) and the two growth
/// marks of the nest's requiredGrowth on its arrows (setArrow).
/// <para>
/// Who has one: the nest's pet. CubeSpawnObject::vfunc_9 (@0x140a4f710, the pet's model ready) makes the bar when the pet's
/// owner tag is the NurturingQuestTag constant and that term tag runs (FUN_140a4f690 @0x140a4f690), starts it
/// (FUN_1419933e0) and sets its flag; vfunc_53 (@0x140a4faf0) keeps the flag on that test every frame; the nest's state
/// record sets its values (FUN_140a4f230 @0x140a4f230 → FUN_141993420). See <see cref="FunctionCubes.Nurturing"/>.
/// </para>
/// The movie's clip has no "open" (UIHpBar::Entity::vfunc_5 @0x141991900 invokes open(m_a0, m_a8, m_b0, m_b4), which the
/// SlimeEventBar class lacks, and m_guideHp, which it has none of), so the open only shows the clip here.
/// </summary>
public sealed class SlimeEventBarController : UiController
{
    public const int UiId = 0x4e65;

    public override string Movie => "uislimeeventbar";
    public override bool FullViewportOverlay => true;
    protected override string EntityMethod => "createEntity";
    protected override bool IsDialog => false;              // a UIHpBar (UIHudEntity)
    public override string TypeName => "SlimeEventBar";      // GetTypeName (@0x141993650)
    public override int LoadLayer => CommonDepth.HpBar;

    /// <summary>m_70 (the ctor @0x1419935a0): the movie class of each pet's clip.</summary>
    public const string EntityClass = "slimeEventBar";

    /// <summary>HpBarDistance (constants +0x2c8, 400 by default), m_54 of every entity.</summary>
    public float VisibleDistance = 400;
    /// <summary>IsUpperTargetId (@0x140930110): the object is the local player's (never a pet's).</summary>
    public Func<int, bool> IsUpperTarget = _ => false;

    /// <summary>What the bar reads from the pet (CubeSpawnObject over PCBase).</summary>
    public sealed class Actor
    {
        public int ObjectId;
        /// <summary>FUN_141670390: OffsetNpcHpbar (m_f164, set by the ctor) plus m_f174 (0) and no mount; vfunc_6 adds it
        /// on y.</summary>
        public float Offset;
        /// <summary>GameObject m_unk_bc: the distance to the local player.</summary>
        public float Distance;
        public bool Dead;
    }

    /// <summary>UISlimeEventBar::Entity (the ctor at uihpbar.cpp:594) over UIHpBar::Entity, TimerEntity and Entity.</summary>
    public sealed class Entity
    {
        internal SlimeEventBarController Owner;
        public Actor Actor;          // m_1c
        public object Clip;          // m_38
        /// <summary>m_c8 / m_cc: the growth shown (at most the maximum) and the maximum (both 0 from the ctor).</summary>
        public int Cur, Max;
        /// <summary>m_b8 (FUN_141992140): the bar may show; vfunc_8 hides it without.</summary>
        public bool Flag;
        public bool Reopen;          // m_48
        public bool Active;          // m_4c
        public bool Hidden;          // m_58
        public bool Held;            // m_60 (TimerEntity)
        public bool ClipVisible;
        public int Opens, Sets;
        public float X, Y;
        public bool Placed;

        /// <summary>FUN_141992140 (@0x141992140): m_b8.</summary>
        public void SetFlag(bool flag) => Flag = flag;

        /// <summary>FUN_141992160: m_b8.</summary>
        public bool GetFlag() => Flag;

        /// <summary>FUN_1419933e0 (@0x1419933e0): the flag on (FUN_141992140(1)), held (FUN_140f49470: m_60 = 1) and started
        /// (TimerEntity::vfunc_2: m_48 = m_4c = 1).</summary>
        public void Start()
        {
            Flag = true;
            Held = true;
            Reopen = true;
            Active = true;
        }

        /// <summary>FUN_141993420 (@0x141993420), with the clip there: m_cc = the maximum, m_c8 = the growth up to it, then
        /// setArrow(the two marks, m_cc) and setValue(m_c8, m_cc).</summary>
        public void Set(uint markA, uint markB, int cur, int max) => Owner.Set(this, markA, markB, cur, max);

        /// <summary>FUN_141993560 (@0x141993560): a maximum and the growth at it.</summary>
        public bool IsFull => Max != 0 && Cur == Max;
    }

    readonly Dictionary<int, Entity> entities = new();    // m_a8
    readonly LinkedList<Entity> pool = new();             // m_78

    public IReadOnlyDictionary<int, Entity> Entities => entities;
    public int ClipsMade { get; private set; }

    /// <summary>OnLoadComplete (@0x1419936a0): UIHpBar's, then CreateEntityCache(m_68) with UIHudEntity's count of 0.</summary>
    public override void OnLoadComplete() { }

    public override void Layout(double stageW, double stageH) => Host.SetVisible(Host.Entity, true);

    void Set(Entity e, uint markA, uint markB, int cur, int max)
    {
        if (e.Clip == null) return;
        e.Max = max;
        e.Cur = cur < max ? cur : max;
        e.Sets++;
        // FUN_141994b30 passes the three as unsigned; FUN_1409ba0d0 the two as numbers
        Host.Invoke(e.Clip, "setArrow", (double)markA, (double)markB, (double)(uint)e.Max);
        Host.Invoke(e.Clip, "setValue", (double)e.Cur, (double)e.Max);
    }

    void SetClipVisible(Entity e, bool visible)
    {
        e.ClipVisible = visible;
        if (e.Clip != null) Host.SetVisible(e.Clip, visible);
    }

    static void SetHidden(Entity e, bool hidden)
    {
        if (e.Hidden == hidden) return;
        if (!hidden) e.Reopen = true;
        e.Hidden = hidden;
    }

    /// <summary>vfunc_5 (@0x141993290 → UIHpBar::Entity::vfunc_5): the clip shown, m_48 cleared; the movie has no open.</summary>
    void Open(Entity e)
    {
        SetClipVisible(e, true);
        e.Reopen = false;
        e.Opens++;
    }

    /// <summary>
    /// GetSlimeEventBarEntity (@0x1419936d0 → FUN_141994170 @0x141994170): the pet's entity released first; a pooled one is
    /// handed over (its clip moved by updateEntity when the local player's is involved), else the root's
    /// createEntity(id, m_70, false) makes the clip and a new entity (its clip hidden, m_c8 = m_cc = 0).
    /// </summary>
    public Entity GetEntity(Actor a)
    {
        if (Host?.Entity == null || a == null) return null;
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
            e.Actor = a;
            entities[a.ObjectId] = e;
        }
        else
        {
            var clip = Host.Invoke(Host.Entity, "createEntity", (double)a.ObjectId, EntityClass, false);
            if (Ms2.Avm2.Rt.IsNullish(clip)) return null;
            ClipsMade++;
            // the client's next render event runs configUI (m_eff, the tween hook) before the bar is set; ours on the next
            // tick, so the clip is validated here as the taming bar's is
            if (!Ms2.Avm2.Rt.ToBoolean(Host.Get(clip, "initialized"))) Host.Invoke(clip, "validateNow");
            e = new Entity { Owner = this, Actor = a, Clip = clip };
            entities[a.ObjectId] = e;
            SetClipVisible(e, false);
        }
        return e;
    }

    /// <summary>
    /// FUN_141993750 (@0x141993750, the pet's teardown) → ReleaseEntity: UIHpBar::Entity::vfunc_4 (the clip hidden, m_1c, m_48,
    /// m_4c, m_50, m_58 and m_b8 cleared) and the entity pooled. m_60, m_c8 and m_cc stay.
    /// </summary>
    public void Release(int actorId)
    {
        if (!entities.Remove(actorId, out var e)) return;
        SetClipVisible(e, false);
        e.Reopen = e.Active = e.Hidden = false;
        e.Flag = false;
        e.Actor = null;
        pool.AddLast(e);
    }

    /// <summary>
    /// vfunc_8 (@0x1419933b0 → UIHpBar::Entity::vfunc_8 @0x141991da0): FUN_1419923f0's option test passes for a pet (neither a
    /// PC nor a CNpc); 1 without an actor, without m_b8 or for a dead pet; then TimerEntity::vfunc_8: not held (the timer never
    /// runs); then Entity::vfunc_8: past m_54.
    /// </summary>
    int HideTest(Entity e)
    {
        var a = e.Actor;
        if (a == null) return 1;
        if (!e.Flag) return 1;
        if (a.Dead) return 1;
        if (!e.Held) return 1;
        if (a.Distance > VisibleDistance) return 1;
        return 0;
    }

    /// <summary>UIHudEntity::vfunc_15 each frame: as the taming bar's (<see cref="TamingBarController.Process"/>).</summary>
    public void Process(Func<Actor, (float X, float Y, float Shift)?> project)
    {
        if (Host?.Entity == null) return;
        foreach (var e in entities.Values)
        {
            if (e.Actor == null || !e.Active) continue;
            var pt = project(e.Actor);
            if (pt == null || HideTest(e) != 0)
            {
                if (!e.Hidden) { SetHidden(e, true); SetClipVisible(e, false); }
                continue;
            }
            if (e.Hidden) SetHidden(e, false);
            if (e.Reopen) Open(e);
            Place(e, pt.Value);
        }
    }

    /// <summary>vfunc_6 (@0x1419932b0): the anchor at the movie scale, plus the pet's vfunc_9 (FUN_141670390) and the
    /// camera-pitch shift on y, then SetPositionFloat(x, y - 35).</summary>
    void Place(Entity e, (float X, float Y, float Shift) pt)
    {
        if (e.Clip == null) return;
        float y = pt.Y + e.Actor.Offset;
        y += pt.Shift;
        float x = pt.X;
        y -= 35f;
        if (e.Placed && x == e.X && y == e.Y) return;
        e.X = x; e.Y = y; e.Placed = true;
        Host.Set(e.Clip, "x", (double)x);
        Host.Set(e.Clip, "y", (double)y);
    }
}

namespace Ms2.Ui.Hud;

/// <summary>
/// UITamingBar (client/ms2/uitamingbar.cpp, UI 0x4f3b, "TamingBar"), the C++ side of uitamingbar: the taming gauge over a
/// field pet that the local player is taming. A UIHudEntity like <see cref="ShieldBarController"/>: one movie for every pet,
/// whose root makes one "entity_TamingBar" clip per pet (createEntity); a released pet's entity goes to a pool and is handed
/// to the next pet. Each clip (TamingBar) shows on open(cur, max, grade): m_bar goes to its "rank" + grade frame and its
/// width becomes cur / max of the width it had at configUI.
/// <para>
/// Who has one: the pet (CPet, unnamed/unit_140b0f4c0_petactor.cpp). CSceneStateGame::OnSyncPetTamingPoint
/// (scenestategame.cpp:4068, @0x14171a5f0) gives a field pet its tamer (CPet::SetKind @0x140b107f0) and point
/// (CPet::SetTamingPoint @0x140b10a10). SetKind makes the bar when the tamer is the local player (vfunc_129 @0x140b11050,
/// its only caller), turns its tamer flag on and starts it at the pet's point; SetTamingPoint passes every later point to it
/// and, at TamingPetMaxPoint, tells the local tamer (s_pet_msg_taming_max_point) and renames the pet's tag. See
/// <see cref="Pet"/>.
/// </para>
/// </summary>
public sealed class TamingBarController : UiController
{
    public const int UiId = 0x4f3b;

    public override string Movie => "uitamingbar";
    public override bool FullViewportOverlay => true;
    protected override string EntityMethod => "createEntity";
    protected override bool IsDialog => false;              // a UIHudEntity (UIHeadUpDisplay)
    public override string TypeName => "TamingBar";          // GetTypeName (@0x140e97f00)
    public override int LoadLayer => CommonDepth.HpBar;

    /// <summary>m_70 (the ctor @0x140e97e50): the movie class of each pet's clip.</summary>
    public const string EntityClass = "entity_TamingBar";

    /// <summary>TamingPetMaxPoint (constantsblocks.cpp:1109, 10000 by default): the bar's maximum (Entity m_a8) and the point
    /// at which a pet is tamed (CPet::IsTamingPointMax).</summary>
    public long MaxPoint = 10000;
    /// <summary>HpBarDistance (constants +0x2c8, 400 by default), m_54 of every entity (the Entity ctor @0x140e97670).</summary>
    public float VisibleDistance = 400;
    /// <summary>COptimizer FUN_1409f7ea0, ProgressiveLoading (DAT_143ae2b40, see <c>Ms2.Formats.Options.Optimization</c>): on,
    /// a pet gets no bar before its model is added.</summary>
    public bool ProgressiveLoading = true;
    /// <summary>IsUpperTargetId (@0x140930110): the object is the local player's.</summary>
    public Func<int, bool> IsUpperTarget = _ => false;
    /// <summary>The local player's object id (WorldService::GetLocalPlayer()->GetObjectId()); 0 without one.</summary>
    public Func<int> SelfObjectId = () => 0;

    /// <summary>PetTrapAreaDistanceEasy / Normal / Hard (client constants +0x8068 / +0x80c0 / +0x8118, constantsblocks.cpp:1098-1100;
    /// 150 / 300 / 600 by default, 150 each in the KMS and GMS2 data): how near a pet being tamed must be for <see cref="InTrapArea"/>.</summary>
    public float TrapAreaDistanceEasy = 150, TrapAreaDistanceNormal = 300, TrapAreaDistanceHard = 600;

    /// <summary>CPet::FUN_140b11020 (unit_140b0f4c0_petactor.cpp:638): FUN_140291d10 (commonutil.cpp:1551) of the pet's
    /// m_nGradeFx: grade 1, 2 and 3 give the easy, normal and hard trap distance, any other grade 0.</summary>
    public float TrapAreaDistance(int gradeFx) => gradeFx switch
    {
        1 => TrapAreaDistanceEasy,
        2 => TrapAreaDistanceNormal,
        3 => TrapAreaDistanceHard,
        _ => 0,
    };

    /// <summary>WorldService::FindPetByKind (@0x141bd2bf0, worldservice_1.cpp:6555) for one field pet: its tamer (GetKind,
    /// m_nKind) is <paramref name="tamer"/> and its distance to the focus (FUN_140f4a450, m_unk_bc) is not above its
    /// <see cref="TrapAreaDistance"/>. The skill slot (FUN_14176a8c0, skillslot.cpp:3305-3310) asks it with the owner's object
    /// id for a main type 0x11 skill and refuses with 0x1d on a find. The position argument is unused.</summary>
    public bool InTrapArea(Actor a, int tamer, float distance) =>
        a != null && a.Kind == tamer && !(distance > TrapAreaDistance(a.GradeFx));

    /// <summary>calc_TamingPetRank (the Lua script CLua::CalcTamingPetRank calls from CPet::SetGrade): the bar's rank frame
    /// of a pet's taming rank (FieldAddPet's TamingRank): 3 from 95, 2 from 70, else 1.</summary>
    public static int CalcTamingPetRank(int rank) => rank >= 95 ? 3 : rank >= 70 ? 2 : 1;

    /// <summary>What the bar reads from a pet (CPet over PCBase), and the pet's taming state.</summary>
    public sealed class Actor
    {
        public int ObjectId;
        /// <summary>IsDead: vfunc_8 hides the bar of a dead pet, and SetKind makes none for one.</summary>
        public bool Dead;
        /// <summary>FUN_141670390: the HP bar's height over the pet (OffsetNpcHpbar, m_f174 and the mount offset); vfunc_9
        /// adds 5.</summary>
        public float Offset;
        /// <summary>GameObject m_unk_bc: the distance to the local player (Entity::FUN_140f48e20).</summary>
        public float Distance;
        /// <summary>CPet m_nGradeFx (SetGrade: CalcTamingPetRank of the add's taming rank), the bar's rank frame.</summary>
        public int GradeFx = 1;
        /// <summary>CPet m_nKind (SetKind): the object id of the player taming the pet.</summary>
        public int Kind;
        /// <summary>CPet's taming point (SetTamingPoint).</summary>
        public long Point;
        /// <summary>CPet m_spBar: the pet's bar, made by vfunc_129.</summary>
        public Entity Bar;
        /// <summary>GameObject m_unk_c8 (FUN_14123dbd0): the pet's model was added to the field.</summary>
        public bool ActorAdded = true;
        /// <summary>CNpc GetOwnerId (FieldAddPet's owner): 0 for a wild pet, the only kind that gets the trap area effect.</summary>
        public int OwnerId;
        /// <summary>CPet m_nFxOther (+0x1088) and m_nFxMax (+0x108c): the kept trap area and max point effects, 0 for none.</summary>
        public int FxOther, FxMax;
    }

    /// <summary>UITamingBar::Entity (@0x140e97670) over UIHudEntity::TimerEntity and Entity.</summary>
    public sealed class Entity
    {
        internal TamingBarController Owner;
        public Actor Actor;          // m_1c
        public object Clip;          // m_38
        /// <summary>m_a0 / m_a8: the current point and the maximum (TamingPetMaxPoint).</summary>
        public long Cur, Max;
        /// <summary>m_b0 (FUN_140e97e00: the pet's GetGradeFx): the rank frame open() shows.</summary>
        public int Grade = 1;
        /// <summary>m_b4 (FUN_140e97ca0): the local player is the tamer; vfunc_8 hides the bar without it.</summary>
        public bool Tamer;
        /// <summary>m_b8: the point changed since the bar was last set (vfunc_6).</summary>
        public bool Changed;
        /// <summary>m_bc: the clip's m_barWidth (TryGetFloat at the open), the bar's full width.</summary>
        public float BarWidth;
        public bool Reopen;          // m_48: open on the next shown frame
        public bool Active;          // m_4c
        public bool Hidden;          // m_58
        public bool Held;            // m_60 (TimerEntity): shown without the timer
        public bool ClipVisible;     // the clip's visibility (FUN_140f48dc0)
        public int Opens, Hides;
        public float X, Y;           // the clip's place, stage units
        public bool Placed;
        internal object BarClip;     // m_bar, found once

        /// <summary>FUN_140e97ca0 (@0x140e97ca0): m_b4.</summary>
        public void SetTamer(bool tamer) => Tamer = tamer;

        /// <summary>FUN_140e97ce0 (@0x140e97ce0): m_b8 = whether the point differs (or was already changed), the point kept,
        /// held (FUN_140f49470: m_60 = 1) and started (TimerEntity::vfunc_2: m_48 = m_4c = 1; the timer runs for m_64, which
        /// is never set, so the bar stays up by m_60).</summary>
        public void Start(long cur)
        {
            Changed = Changed || Cur != cur;
            Cur = cur;
            Held = true;
            Reopen = true;
            Active = true;
        }

        /// <summary>FUN_140e97d70 (@0x140e97d70): the point kept; while active, a different point sets the bar on the next
        /// frame (m_b8).</summary>
        public void Change(long cur)
        {
            bool changed = Changed || Cur != cur;
            Cur = cur;
            if (Active && changed) Changed = true;
        }

        /// <summary>vfunc_3 (@0x140e97780): TimerEntity::vfunc_3 (m_48 = m_4c = 0, m_60 = 0), then vfunc_7.</summary>
        public void Stop()
        {
            Reopen = false; Active = false; Held = false;
            Owner.Close(this);
        }
    }

    readonly Dictionary<int, Entity> entities = new();    // m_a8
    readonly LinkedList<Entity> pool = new();             // m_78

    /// <summary>The entities by pet id, for the shots and tests.</summary>
    public IReadOnlyDictionary<int, Entity> Entities => entities;
    /// <summary>The clips made by createEntity so far.</summary>
    public int ClipsMade { get; private set; }

    /// <summary>OnLoadComplete (@0x140e97f50): CreateEntityCache(m_68), with UIHudEntity's count of 0: no clip is made ahead.</summary>
    public override void OnLoadComplete() { }

    /// <summary>The root stays where the movie put it, shown.</summary>
    public override void Layout(double stageW, double stageH) => Host.SetVisible(Host.Entity, true);

    /// <summary>vfunc_7 (@0x140e97b10): the clip hidden (m_38->vfunc_3(0)); the movie's close() is not called.</summary>
    void Close(Entity e)
    {
        if (e.Clip == null) return;
        Host.SetVisible(e.Clip, false);
        e.Hides++;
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

    /// <summary>m_38 -> m_bar (FUN_1409b4560 by name), null when missing; kept once found.</summary>
    object BarClipOf(Entity e)
    {
        if (e.BarClip != null) return e.BarClip;
        if (e.Clip == null) return null;
        var bar = Host.Get(e.Clip, "m_bar");
        if (Ms2.Avm2.Rt.IsNullish(bar)) return null;
        return e.BarClip = bar;
    }

    /// <summary>vfunc_5 (@0x140e97830): Entity::vfunc_5 (the clip shown, m_48 = 0), the grade read again (FUN_140e97e00),
    /// open(m_a0, m_a8, m_b0), then m_bc = the clip's m_barWidth (TryGetFloat).</summary>
    void Open(Entity e)
    {
        SetClipVisible(e, true);
        e.Reopen = false;
        if (e.Actor != null) e.Grade = e.Actor.GradeFx;
        if (e.Clip == null) return;
        e.Opens++;
        Host.Invoke(e.Clip, "open", (double)e.Cur, (double)e.Max, e.Grade);
        var w = Host.Get(e.Clip, "m_barWidth");
        if (!Ms2.Avm2.Rt.IsNullish(w)) e.BarWidth = (float)Ms2.Avm2.Rt.ToNumber(w);
    }

    /// <summary>
    /// GetTamingBarEntity (@0x140e97f80, through FUN_140e98220 @0x140e98220): none for a pet that is gone; the pet's entity is
    /// released first; a pooled one is handed over (its clip moved by updateEntity when the local player's is involved), else
    /// the root's createEntity(id, m_70, false) makes the clip and a new entity (its clip hidden, the Entity ctor's m_a0 = 0,
    /// m_a8 = TamingPetMaxPoint, m_b0 = the pet's grade).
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
            // the client's next render event runs the new clip's configUI (m_barWidth = m_bar.width) before the first vfunc_5
            // can open it; our player runs it on its next tick, so the clip is validated here (as the shield bar's)
            if (!Ms2.Avm2.Rt.ToBoolean(Host.Get(clip, "initialized"))) Host.Invoke(clip, "validateNow");
            e = new Entity { Owner = this, Actor = a, Clip = clip, Max = MaxPoint, Grade = a.GradeFx };
            entities[a.ObjectId] = e;
            SetClipVisible(e, false);                // the Entity ctor's FUN_140f48dc0(0)
        }
        return e;
    }

    /// <summary>
    /// ReleaseEntity (uihudentity.cpp @0x140f49c00; RemoveTamingBarEntity @0x140e98000 from CPet's teardown): vfunc_4
    /// (@0x140e977b0: Entity::vfunc_4 hides the clip and clears m_1c, m_48, m_4c, m_50, m_58; then m_a0 = 0,
    /// m_a8 = TamingPetMaxPoint, m_b0 = 1, m_b4 = m_b8 = 0) and the entity pooled. m_60 stays.
    /// </summary>
    public void Release(int actorId)
    {
        if (!entities.Remove(actorId, out var e)) return;
        SetClipVisible(e, false);
        e.Reopen = e.Active = e.Hidden = false;
        e.Actor = null;
        e.Cur = 0;
        e.Max = MaxPoint;
        e.Grade = 1;
        e.Tamer = e.Changed = false;
        pool.AddLast(e);
    }

    // ---- the pet's side (CPet, unnamed/unit_140b0f4c0_petactor.cpp) ---------------------------------------------------

    /// <summary>What <see cref="SetTamingPoint"/> asks of the field.</summary>
    public readonly record struct PointResult(bool MaxNotice, bool Rename);

    /// <summary>
    /// CPet::vfunc_129 (@0x140b11050): the pet's bar (m_spBar), made by GetTamingBarEntity(actor id) on first use with its tamer
    /// flag off (FUN_140e97ca0(0)); none while progressive loading is on and the pet's model is not added yet (COptimizer
    /// FUN_1409f7ea0 &amp;&amp; !FUN_14123dbd0).
    /// </summary>
    public Entity BarOf(Actor a)
    {
        if (a == null || (ProgressiveLoading && !a.ActorAdded)) return null;
        if (a.Bar != null) return a.Bar;
        a.Bar = GetEntity(a);
        a.Bar?.SetTamer(false);
        return a.Bar;
    }

    /// <summary>
    /// CPet::SetKind (@0x140b107f0): m_nKind kept; when it is the local player's object id, the pet is alive and it has a bar
    /// (vfunc_129), the bar's tamer flag goes on (FUN_140e97ca0(1)) and it starts at the pet's point (FUN_140e97ce0).
    /// </summary>
    public void SetKind(Actor a, int kind)
    {
        if (a == null) return;
        a.Kind = kind;
        int self = SelfObjectId();
        if (self == 0 || self != kind || a.Dead) return;
        var bar = BarOf(a);
        if (bar == null) return;
        bar.SetTamer(true);
        bar.Start(a.Point);
    }

    /// <summary>
    /// CPet::SetTamingPoint (@0x140b10a10): reaching TamingPetMaxPoint tells the local tamer (ShowSystemNotice of
    /// s_pet_msg_taming_max_point) and renames the pet's tag; leaving it renames the tag as well (FUN_140b10c80: the
    /// s_pet_tamingnpc_* prefix comes and goes with IsTamingPointMax); the point is kept and passed to the bar (FUN_140e97d70).
    /// </summary>
    public PointResult SetTamingPoint(Actor a, long point)
    {
        if (a == null) return default;
        bool notice = false, rename = false;
        if (a.Point != point)
        {
            if (point == MaxPoint)
            {
                int self = SelfObjectId();
                notice = self != 0 && self == a.Kind;
                rename = true;
            }
            else if (a.Point == MaxPoint) rename = true;
        }
        a.Point = point;
        a.Bar?.Change(point);
        return new PointResult(notice, rename);
    }

    /// <summary>The pet's teardown: m_spBar dropped and RemoveTamingBarEntity(m_unk_70) releases its bar.</summary>
    public void Remove(Actor a)
    {
        if (a == null) return;
        a.Bar = null;
        Release(a.ObjectId);
    }

    // ---- the taming effects (CPet::UpdateTamingEffects @0x140b10510, unit_140b0f4c0_petactor.cpp:479) ----------------

    /// <summary>PetTrapAreaEffectEasy / Normal / Hard (FUN_140291c10 @0x140291c10, commonutil.cpp:1536: grade 1 / 2 / 3, any
    /// other grade ""), PetTrapAreaEffectOtherUser and PetTamingMaxPointEffect.</summary>
    public string TrapAreaEffectEasy = "", TrapAreaEffectNormal = "", TrapAreaEffectHard = "", TrapAreaEffectOtherUser = "",
        MaxPointEffect = "";
    /// <summary>CEffectService::FUN_1411a49c0 of a NoticeMessage on the pet (m_nKind 0, SetActor): the kept effect's id, 0 when
    /// it did not spawn.</summary>
    public Func<Actor, string, int> SpawnEffect = (_, _) => 0;
    /// <summary>CEffectService::FUN_1411a6060: a kept effect stopped.</summary>
    public Action<int> StopEffect = _ => { };
    /// <summary>The NoticeMessage's m_nKind (0) both taming effects spawn with.</summary>
    public const int EffectKind = 0;

    /// <summary>FUN_140291c10: the trap area effect of a grade (m_nGradeFx).</summary>
    public string TrapAreaEffect(int gradeFx) => gradeFx switch
    {
        1 => TrapAreaEffectEasy,
        2 => TrapAreaEffectNormal,
        3 => TrapAreaEffectHard,
        _ => "",
    };

    /// <summary>
    /// CPet::UpdateTamingEffects, which CPet::vfunc_53 (@0x140b0fb90) runs every frame. Its inputs (the taming point, the
    /// tamer, the owner, the grade and the local player) only change at a <see cref="SetKind"/> / <see cref="SetTamingPoint"/>
    /// or when the local player arrives or changes, so the field runs it after each sync and on a local player change.
    /// <list type="bullet">
    /// <item>At TamingPetMaxPoint with no max effect: PetTamingMaxPointEffect on the pet, only when the local player is the
    /// tamer. Below the maximum the max effect stops.</item>
    /// <item>An owned pet or a pet with no tamer (Kind 0) loses its trap area effect. A wild pet with a tamer and none gets one:
    /// its grade's PetTrapAreaEffect* for the local tamer, PetTrapAreaEffectOtherUser (empty in both data sets) for anyone
    /// else. The name is chosen at the spawn only; a later tamer change keeps the effect.</item>
    /// </list>
    /// An empty name spawns nothing (0), as an effect that does not load.
    /// </summary>
    public void UpdateTamingEffects(Actor a)
    {
        if (a == null) return;
        int self = SelfObjectId();
        if (a.Point == MaxPoint)
        {
            if (a.FxMax == 0 && self != 0 && self == a.Kind) a.FxMax = Spawn(a, MaxPointEffect);
        }
        else if (a.FxMax != 0)
        {
            StopEffect(a.FxMax);
            a.FxMax = 0;
        }
        if (a.OwnerId != 0 || a.Kind == 0)
        {
            if (a.FxOther != 0)
            {
                StopEffect(a.FxOther);
                a.FxOther = 0;
            }
        }
        else if (a.FxOther == 0 && self != 0)
            a.FxOther = Spawn(a, a.Kind == self ? TrapAreaEffect(a.GradeFx) : TrapAreaEffectOtherUser);
    }

    /// <summary>CPet's teardown (petactor.cpp:235-238): both kept taming effects stop.</summary>
    public void StopTamingEffects(Actor a)
    {
        if (a == null) return;
        if (a.FxOther != 0) StopEffect(a.FxOther);
        if (a.FxMax != 0) StopEffect(a.FxMax);
        a.FxOther = a.FxMax = 0;
    }

    int Spawn(Actor a, string name) => string.IsNullOrEmpty(name) ? 0 : SpawnEffect(a, name);

    // ---- the frame (UIHudEntity::vfunc_15, uihudentity.cpp @0x140f49950) ----------------------------------------------

    /// <summary>
    /// vfunc_8 (@0x140e97b70): 1 without an actor, without m_b4, for a dead pet or a pet whose tamer is not the local player;
    /// else TimerEntity::vfunc_8 (@0x140f49540): not held and the timer over (it never runs here); then Entity::vfunc_8
    /// (@0x140f490b0): past m_54.
    /// </summary>
    int HideTest(Entity e)
    {
        var a = e.Actor;
        if (a == null) return 1;
        if (!e.Tamer) return 1;
        if (a.Dead) return 1;
        int self = SelfObjectId();
        if (self != 0 && self != a.Kind) return 1;
        if (!e.Held) return 1;
        if (a.Distance > VisibleDistance) return 1;
        return 0;
    }

    /// <summary>
    /// Every frame, per entity of a pet still there: an inactive one (m_4c 0) is skipped; one the camera cannot project
    /// (<paramref name="project"/> null) or that the tests hide is hidden once (vfunc_7); else it is opened when asked (m_48,
    /// vfunc_5) and placed (vfunc_6). <paramref name="project"/> gives the pet's anchor (vfunc_10) on the stage (the screen
    /// point times GetMovieScale) and FUN_1412762d0's camera-pitch shift there.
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

    /// <summary>
    /// vfunc_6 (@0x140e97910), with m_bar there: a changed point sets m_bar's width to (int)(m_bc / m_a8 * m_a0) (as floats);
    /// then the pet's offset (vfunc_9: FUN_141670390 + 5) and the pitch shift of its anchor on y, and SetPositionFloat (no
    /// half-width shift: the clip is drawn around its own origin).
    /// </summary>
    void Place(Entity e, (float X, float Y, float Shift) pt)
    {
        var bar = BarClipOf(e);
        if (bar == null) return;
        if (e.Changed)
        {
            float rate = e.BarWidth / (float)e.Max;
            Host.Set(bar, "width", (double)(int)(rate * (float)e.Cur));
            e.Changed = false;
        }
        float y = pt.Y + (e.Actor.Offset + 5f);
        y += pt.Shift;
        float x = pt.X;
        if (e.Placed && x == e.X && y == e.Y) return;
        e.X = x; e.Y = y; e.Placed = true;
        Host.Set(e.Clip, "x", (double)x);
        Host.Set(e.Clip, "y", (double)y);
    }
}

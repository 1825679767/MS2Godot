using Godot;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2Godot.Ui;
using Ms2Godot.World;

namespace Ms2Godot.Net;

/// <summary>
/// The live field's UIHpBar (the uihpbar movie, ui id 0x4e36): the head bars over battle npcs (CNpc::vfunc_80) and
/// party-member players (PC::vfunc_80), one hpbar_entity_HPBar clip per actor, the way UIHpBar::FUN_141993d30 keeps one
/// entity per actor id, drawn in screen space like the walk path's bars (NpcPresence) and the own bar (PlayerHpBar).
/// <list type="bullet">
/// <item>Who shows one (FUN_1419923f0): an npc by DisplayMonsterHpGauge (rows with friendly="2" by DisplayPartyHpGauge,
/// CNpc::vfunc_116's value), a player by DisplayPartyHpGauge — and the pc's bar is made only for a party member
/// (MyPC::IsPartyMemberByCharId). The options are off by default in the client's option ctor; without the option store
/// loaded the bars show.</item>
/// <item>When: an npc's bar is made hidden at spawn for rows with hpBar="1" (CNpc::vfunc_80) and goes active with its
/// first stat — the client activates it on the npc's battle stance (CNpc::vfunc_66), which the server never sends —
/// and is shown by the local player's damage (PCBase::vfunc_112); a property tag 2 row's is shown and filled from the
/// spawn stat (CNpc::vfunc_12). A player's bar is made on its first stance, stat or local hit, a hurt spawn activating it
/// at once (PC::vfunc_10); an hp change shows it (FUN_141992230's PC branch) and once active it stays up at full HP too
/// (the keep-alive is never cleared, as for <see cref="PlayerHpBar"/>). An npc's death drops its bar (vfunc_8's IsDead).</item>
/// <item>Place (vfunc_6 / vfunc_10): the actor's Eff_UI dummy, moved down by OffsetNpcHpbar / OffsetPcHpbar and
/// FUN_1412762d0's camera shift, in stage units at the movie scale; hidden behind the camera and past HpBarDistance
/// (Entity::vfunc_8's m_54, the actor's camera distance; 9999999 in the shipped table).</item>
/// <item>PvP (<see cref="Ms2.Ui.Hud.PcHpBarRules"/>): a PC with a PvP point or one the local player finds hostile gets a
/// bar too (PC::vfunc_80); a hostile PC's follows the monster option (FUN_1419923f0), draws the "hostile" gauge
/// (FUN_141992580) and hides while its buffs hide it; a PC with a point opens at _rank100 (FUN_141992680) and shows at
/// any distance unless hidden by its buffs (vfunc_8).</item>
/// </list>
/// Not ported: the optimizer's spawn gate (FUN_14123dbd0).
/// </summary>
public sealed partial class LiveHpBars : CanvasLayer, IMovieLayer
{
    sealed class Entry
    {
        public Node3D Root; public Func<Vector3> Anchor; public float Offset;
        public NpcHpBar Npc; public NpcRow Row;          // npcs
        public PcHpBar Pc; public long CharId; public int ObjectId;   // players
        public Movement.RideData Ride;                   // players: the mount's row while riding
        public bool Ridee;                               // a battle mount's own bar (its rider's ids)
        public float Extra;                              // players: PCBase m_f174 (FUN_141670360)
    }

    readonly Dictionary<Node3D, Entry> bars = new();
    readonly UiMovie movie;
    readonly float npcOffset, pcOffset, distance;
    /// <summary>ReleaseEntity's free list (UIHpBar's m_78): a bar whose actor left is kept for the next one.</summary>
    readonly Stack<MovieClipNode> pool = new();
    float u = 1;
    Field field;
    Camera3D camera;
    /// <summary>Whether a character is in the local player's party (CPartyManager::IsMemberByCharId with a party), the gate
    /// FUN_1419923f0 re-reads every frame for a player's bar; on when null.</summary>
    public Func<long, bool> InParty;
    /// <summary>The local player's PC::vfunc_122 on a player of an object id (true: hostile); never hostile when null.</summary>
    public Func<int, bool> Hostile;
    /// <summary>PC::HasPvPPoint of a player of an object id; no point when null.</summary>
    public Func<int, bool> HasPvpPoint;
    /// <summary>PCBase::FUN_141674bc0 (the buff list's IsHidden) of a player of an object id; not hidden when null.</summary>
    public Func<int, bool> BuffHidden;
    /// <summary>GameObject::FUN_14123c660 (culled by a hide reason) as UIHudEntity::Entity::vfunc_8 reads it, of a player
    /// of an object id (<see cref="RemotePc.BarCulled"/>); not culled when null.</summary>
    public Func<int, bool> Culled;
    /// <summary>The player of an object id is in StateObserver (action state 0x3f, uihudentity.cpp:195-198); not when null.</summary>
    public Func<int, bool> Observer;
    /// <summary>The field's <see cref="Ms2.Ui.Skills.SurvivalFieldRules.Kind"/>; none when null.</summary>
    public Func<int> SurvivalKind;
    /// <summary>PCBase::IsHidden (any hide reason) of a player of an object id; not hidden when null.</summary>
    public Func<int, bool> AnyHidden;
    /// <summary>The mount of the player of an object id has a hide reason; not when null.</summary>
    public Func<int, bool> RideeHidden;
    bool Survival => SurvivalKind?.Invoke() is not (null or 0);
    /// <summary>The same for an npc of an object id: culled while it has any hide reason; not culled when null.</summary>
    public Func<int, bool> NpcCulled;
    /// <summary>The buff list's IsHidden of an npc of an object id; not hidden when null.</summary>
    public Func<int, bool> NpcBuffHidden;

    public LiveHpBars(Ms2.Formats.Pack.PackSet packs)
    {
        Name = "LiveHpBars";
        Layer = MovieLayerHost.WorldCanvasLayer(Ms2.Ui.CommonDepth.HpBar);
        Offset = UiScale.MovieOrigin;
        MovieLayerHost.Bind(this, Ms2.Ui.CommonDepth.HpBar);   // CUIService::HideWorldUI loads the HP bar (0x4e36) into layer 3
        var constants = FieldContents.Constants(packs);
        npcOffset = constants.Float("OffsetNpcHpbar", 5);
        pcOffset = constants.Float("OffsetPcHpbar", 32);
        distance = constants.Float("HpBarDistance", 400);
        try { movie = new UiMovie(FieldContents.Ui(packs), "uihpbar"); }
        catch (Exception e) { GD.PushWarning("live hp bars: " + e.Message); }
    }

    public LiveHpBars() { }

    /// <summary>The movies' draw scale (UiScale) for the window; the bars are built once the layer is in the tree.</summary>
    public override void _EnterTree()
    {
        u = UiScale.For(GetViewport().GetVisibleRect().Size);
        AddToGroup(IMovieLayer.Group);
    }

    /// <summary>
    /// <see cref="IMovieLayer"/>: the new viewport scale for the built bars and the ones to come. The bar clip holds no text
    /// (RemoteCloseOutCheck.GlyphRescale), so nothing needs its glyphs drawn again.
    /// </summary>
    public void Resize(Vector2 window)
    {
        u = UiScale.For(window);
        foreach (var e in bars.Values) { e.Npc?.Rescale(u); e.Pc?.Rescale(u); }
    }

    /// <summary>An option's value; on when the option store is not loaded.</summary>
    static bool On(Func<Ms2.Formats.Options.GameOption.Status, bool> read)
    {
        var status = GameOptions.Current?.StatusOption;
        return status == null || read(status);
    }

    /// <summary>DisplayPartyHpGauge: FUN_1419923f0's party option, and PC::vfunc_80's own gate for a player's bar.</summary>
    public bool PartyGauge => On(s => s.DisplayPartyHpGauge);
    /// <summary>DisplayMonsterHpGauge: FUN_1419923f0's monster option.</summary>
    public bool MonsterGauge => On(s => s.DisplayMonsterHpGauge);

    /// <summary>An npc's bar (CNpc::vfunc_80 makes it for the row's hpBar flag), hung from its Eff_UI dummy; the spawn
    /// stat fills a property tag 2 row's always-shown bar (CNpc::vfunc_12).</summary>
    public NpcHpBar AddNpc(World.FieldNpcs.Placed npc, Func<Vector3> anchor, long spawnCur, long spawnMax)
    {
        Remove(npc.Root);
        if (movie == null || !Ms2.Ui.Hud.NpcHpBarRules.HeadBar(npc.Row)) return null;
        var bar = new NpcHpBar(npc, movie, u, this, spawnCur, spawnMax, pool) { Stretch = HpBarClip.StretchOf(Survival, false) };
        bars[npc.Root] = new Entry { Root = npc.Root, Anchor = anchor, Offset = npcOffset, Npc = bar, Row = npc.Row };
        return bar;
    }

    /// <summary>A player's bar (PC::vfunc_80: a party member, a PC with a PvP point or a hostile one), hung from the Eff_UI
    /// dummy of the pc table's row for its gender.</summary>
    public PcHpBar AddPc(Node3D root, Func<Vector3> anchor, long characterId, int objectId)
    {
        Remove(root);
        if (movie == null) return null;
        var bar = new PcHpBar(movie, u, this, pool) { Stretch = HpBarClip.StretchOf(Survival, false) };
        bars[root] = new Entry { Root = root, Anchor = anchor, Offset = pcOffset, Pc = bar, CharId = characterId, ObjectId = objectId };
        return bar;
    }

    /// <summary>
    /// A battle mount's own bar on a global session's Mushking Royale field (the end of Ridee::vfunc_12): active and shown from
    /// the start at its rider's hp, at the mount's point moved by the default rider's hpBarOffsetY. Ridee::vfunc_80 (@gms
    /// 0x140c043b0) makes none while DisplayPartyHpGauge is off. It carries its rider's object id, whose relation it shows.
    /// </summary>
    public PcHpBar AddRidee(Node3D root, Func<Vector3> anchor, int riderObjectId, float offsetY, long cur, long max)
    {
        Remove(root);
        if (movie == null || !PartyGauge) return null;
        var bar = new PcHpBar(movie, u, this, pool) { Ridee = true, Stretch = HpBarClip.StretchOf(true, true) };
        bar.SpawnShown(cur, max, false);
        bars[root] = new Entry { Root = root, Anchor = anchor, Extra = offsetY, Pc = bar, ObjectId = riderObjectId, Ridee = true };
        return bar;
    }

    /// <summary>The player's ride on (the mount's row) or off (null): the bar moves by the default rider's hpBarOffsetY
    /// (PCBase::FUN_141670390, pcbase.cpp:2327-2334) and hides with its nameTagHide (UIHpBar::Entity::vfunc_8,
    /// uihpbar.cpp:204-211).</summary>
    public void Ride(Node3D root, Movement.RideData ride)
    {
        if (root != null && bars.TryGetValue(root, out var e)) e.Ride = ride;
    }

    /// <summary>PCBase m_f174 (FUN_141670360) of a player's bar: added to OffsetPcHpbar (PCBase::FUN_141670390,
    /// pcbase.cpp:2327-2334).</summary>
    public void SetExtraOffset(Node3D root, float offset)
    {
        if (root != null && bars.TryGetValue(root, out var e)) e.Extra = offset;
    }

    /// <summary>PCBase::FUN_141670390 (pcbase.cpp:2327-2334) of a player: OffsetPcHpbar (m_f164), its m_f174 and its ridee's
    /// hpBarOffsetY (none on foot), whether or not the player has a bar here.</summary>
    public float PcHpBarHeight(float extra, Movement.RideData ride) => pcOffset + extra + (ride?.HpBarOffsetY ?? 0);

    /// <summary>PCBase::FUN_141670390 of an npc (a CPet's included): OffsetNpcHpbar, plus the bar's m_f174 when it has a bar
    /// here.</summary>
    public float NpcHpBarHeight(Node3D root) =>
        npcOffset + (root != null && bars.TryGetValue(root, out var e) ? e.Extra : 0);

    /// <summary>A scripted live run's line: the bar's emotion offset (m_f174) and the screen point of its last frame.</summary>
    public string WatchLine(Node3D root) =>
        root != null && bars.TryGetValue(root, out var e) ? $"extra {e.Extra} at {(e.Pc?.LastPoint is { } p ? p.ToString() : "-")}" : "none";

    /// <summary>The actor left the field (ReleaseEntity): its bar goes with it.</summary>
    public void Remove(Node3D root)
    {
        if (root != null && bars.Remove(root, out var e)) { e.Npc?.Release(); e.Pc?.Release(); }
    }

    /// <summary>FUN_1419923f0, which vfunc_8 re-reads every frame: the option of the actor's kind, and for a player the
    /// relation then the party (a member who leaves loses the bar at once; one who joins gains it at its next stat, stance
    /// or hit; a hostile PC's follows the monster option). A friendly-2 npc row shares the party option (CNpc::vfunc_116's
    /// value).</summary>
    bool Shown(Entry e, bool hostile) =>
        e.Ridee ? true
        : e.Pc != null ? Ms2.Ui.Hud.PcHpBarRules.Gate(PartyGauge, MonsterGauge, InParty?.Invoke(e.CharId) ?? true, hostile)
                     : e.Row != null && (e.Row.Friendly == 2 ? PartyGauge : MonsterGauge);

    public override void _Process(double delta)
    {
        camera ??= GetViewport().GetCamera3D();
        if (camera == null || bars.Count == 0) return;
        field ??= GetTree().GetFirstNodeInGroup(Field.Group) as Field;
        var eye = field?.CameraEye ?? camera.GlobalPosition;      // the camera mode's eye: the distance is measured from it
        bool layer = MovieLayerHost.Layers.IsVisible(Ms2.Ui.CommonDepth.HpBar);
        bool survival = Survival;
        float raise = survival ? Ms2.Ui.Hud.PcHpBarRules.SurvivalRaise : 0;
        List<Node3D> gone = null;
        foreach (var e in bars.Values)
        {
            if (!IsInstanceValid(e.Root)) { (gone ??= new()).Add(e.Root); continue; }
            // the frame loop's own gates first (vfunc_15: the layer's flag, vfunc_8's option read, the projection of
            // vfunc_10), then the bar's vfunc_8 rules, the distance check last (Entity::vfunc_8's m_54)
            Vector2? p = null;
            bool far = true;
            // the relation is asked once per bar per frame, as FUN_1419923f0 / vfunc_8 / FUN_141992580 each re-read it
            bool hostile = e.Pc != null && Hostile != null && Hostile(e.ObjectId);
            if (layer && Shown(e, hostile) && (survival || e.Ride is not { NameTagHide: true }))
            {
                var a = e.Anchor();
                if (!camera.IsPositionBehind(a))
                {
                    far = eye.DistanceTo(e.Root.GlobalPosition) > Ms2.Formats.Options.ViewDistanceOptions.ScaleOverlayDistance(distance, Settings.ViewDistance);   // Entity::vfunc_8: FUN_140f48e20() > m_54
                    var s = camera.UnprojectPosition(a);
                    s.Y += (e.Offset + e.Extra + raise + (e.Ride?.HpBarOffsetY ?? 0) + (field == null ? 0 : PlayerNameTag.PitchShift(field, a))) * u;
                    p = s;
                }
            }
            if (e.Npc != null)
            {
                int id = e.Npc.Npc.ObjectId;
                e.Npc.Update(p, far, NpcCulled != null && NpcCulled(id), NpcBuffHidden != null && NpcBuffHidden(id));
            }
            if (e.Ridee) { e.Pc.Update(p, far, hostile, culled: RideeHidden != null && RideeHidden(e.ObjectId)); continue; }
            if (survival && e.Pc != null)
            {
                e.Pc.UpdateSurvival(p, hostile, HasPvpPoint != null && HasPvpPoint(e.ObjectId), BuffHidden != null && BuffHidden(e.ObjectId),
                    AnyHidden != null && AnyHidden(e.ObjectId));
                continue;
            }
            e.Pc?.Update(p, far, hostile, e.Pc != null && HasPvpPoint != null && HasPvpPoint(e.ObjectId),
                e.Pc != null && BuffHidden != null && BuffHidden(e.ObjectId), e.Pc != null && Culled != null && Culled(e.ObjectId), e.Pc != null && Observer != null && Observer(e.ObjectId));
        }
        if (gone != null) foreach (var r in gone) Remove(r);
    }
}

/// <summary>
/// One player's head bar: UIHpBar::Entity of a PC. Rank 1, or 100 with a PvP point (FUN_141992680, read at the open);
/// the friendly gauge, or the hostile one while the local player finds it hostile (FUN_141992580, every drawn frame). An hp change shows it (FUN_141992230's PC
/// branch) and the battle stance or a hurt spawn activates it (FUN_141992180 through UpdateHpBar), whose keep-alive is
/// never cleared: once active it stays up at full HP too, as for the own PC's <see cref="PlayerHpBar"/>. vfunc_8 hides
/// it while it is not shown or dead (hp 0) — its stance and damage rules only run inside the frame loop, which an
/// inactive entity never reaches, so the keep-alive covers them — then the distance check (Entity::vfunc_8's m_54).
/// </summary>
public sealed class PcHpBar
{
    readonly HpBarClip clip;
    public bool Active, Shown, InBattle;
    long cur, max;
    bool dirty;

    public PcHpBar(UiMovie movie, float u, Node parent, Stack<MovieClipNode> pool = null) => clip = new HpBarClip(movie, u, parent, pool);

    /// <summary>The viewport scale after a resize (<see cref="IMovieLayer"/>).</summary>
    public void Rescale(float u) => clip.Rescale(u);

    /// <summary><see cref="HpBarClip.Stretch"/>.</summary>
    public Vector2 Stretch { get => clip.Stretch; set => clip.Stretch = value; }

    /// <summary>The bar of a battle mount, no PC: vfunc_8 goes straight to its base (<see cref="Ms2.Ui.Hud.PcHpBarRules.BaseHidden"/>).</summary>
    public bool Ridee;

    /// <summary>The spawn: PC::vfunc_10 activates a hurt spawn's bar, and OnAddUser applies the packet's emotion byte
    /// with SetEmotion (scenestategame.cpp:11188, a change from the ctor's 0), which runs UpdateHpBar. Not shown.</summary>
    public void Spawn(long cur, long max, bool inBattle)
    {
        InBattle = inBattle;
        if (cur != max || inBattle) Activate(cur, max);
    }

    /// <summary>The spawn on a global session's Mushking Royale field: PC::vfunc_12 (@gms 0x140b988a0) runs UpdateHpBar(true), so the
    /// bar is active and shown at once, at full HP too; a dead one's stays off.</summary>
    public void SpawnShown(long cur, long max, bool inBattle)
    {
        InBattle = inBattle;
        if (cur <= 0) return;
        Activate(cur, max);
        Shown = true;
    }

    /// <summary>PCBase::UpdateHpBar(false) on a stance change (SetEmotion -> the battle state, pc.cpp:1253): the hp pair
    /// and the bar made active, on entering and leaving battle alike (both switch the anim set).</summary>
    public void Stance(bool battle, long cur, long max)
    {
        InBattle = battle;
        Activate(cur, max);
    }

    /// <summary>FUN_141992180: the hp pair, marked when it changed, and the bar made active (m_4c, the keep-alive m_60).</summary>
    public void Activate(long cur, long max)
    {
        dirty = dirty || this.cur != cur || this.max != max;
        this.cur = cur; this.max = max;
        Active = true;
    }

    /// <summary>FUN_141992230 (OnStat, PCBase::vfunc_74) for a PC: a change shows the bar and redraws it. The full-HP
    /// 2000 ms period only restarts the timer that is read once the keep-alive is off, which never happens here.</summary>
    public void Stat(long cur, long max)
    {
        bool changed = dirty || this.cur != cur || this.max != max;
        this.cur = cur; this.max = max;
        if (!changed) return;
        dirty = true;
        Shown = true;
    }

    /// <summary>PCBase::vfunc_112: a hit sets the shown flag only while it is off, and only for the local player's.</summary>
    public void Hit(bool byLocalPlayer)
    {
        if (!Shown) Shown = byLocalPlayer;
    }

    /// <summary>UIHpBar::Entity::vfunc_8 for a PC: not shown or dead (hp 0) hides.</summary>
    bool Hidden => !Shown || cur <= 0;

    /// <summary>The frame the bar opened at (FUN_141992680 runs at the open only).</summary>
    public int Rank { get; private set; } = 1;
    /// <summary>The gauge label of the last drawn frame (FUN_141992580's m_b4).</summary>
    public bool Friendly { get; private set; } = true;

    /// <summary>One frame (UIHudEntity::vfunc_15): an inactive entity is skipped, vfunc_8 decides
    /// (<see cref="Ms2.Ui.Hud.PcHpBarRules.Hidden"/>: a PC in battle, with hp != max or with a PvP point shows before the
    /// base's distance check m_54), vfunc_6 places at the screen point, vfunc_7 hides without one.</summary>
    public void Update(Vector2? screen, bool far = false, bool hostile = false, bool hasPoint = false, bool buffHidden = false,
        bool culled = false, bool observer = false)
    {
        if (!Active) return;
        Draw(screen, hostile, hasPoint, Hidden || (Ridee ? Ms2.Ui.Hud.PcHpBarRules.BaseHidden(far, culled, buffHidden, observer)
            : Ms2.Ui.Hud.PcHpBarRules.Hidden(hostile, buffHidden, false, hasPoint, InBattle, cur != max, far, culled, observer)));
    }

    /// <summary>The frame on a global session's Mushking Royale field (<see cref="Ms2.Ui.Hud.PcHpBarRules.SurvivalHidden"/>).</summary>
    public void UpdateSurvival(Vector2? screen, bool hostile, bool hasPoint, bool buffHidden, bool hidden)
    {
        if (Active) Draw(screen, hostile, hasPoint, Hidden || Ms2.Ui.Hud.PcHpBarRules.SurvivalHidden(hostile, buffHidden, hidden));
    }

    void Draw(Vector2? screen, bool hostile, bool hasPoint, bool hide)
    {
        if (hide || screen == null) { clip.Hide(); return; }
        if (clip.NeedsOpen) Rank = Ms2.Ui.Hud.PcHpBarRules.Rank(hasPoint);
        Friendly = Ms2.Ui.Hud.PcHpBarRules.Friendly(false, hostile);
        clip.Draw(screen.Value, Rank, Friendly, cur, max, ref dirty);
        LastPoint = screen.Value;
    }

    /// <summary>Whether the bar is on screen now (a live run's check).</summary>
    public bool Drawn => clip.Drawn;

    /// <summary>The screen point of the last frame it was drawn (a scripted live run's watch line); null before.</summary>
    public Vector2? LastPoint { get; private set; }

    /// <summary>The player left the world (ReleaseEntity).</summary>
    public void Release() => clip.Free();
}

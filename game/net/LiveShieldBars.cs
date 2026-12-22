using Godot;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2.Ui.Skills;
using Ms2Godot.Ui;
using Ms2Godot.World;

namespace Ms2Godot.Net;

/// <summary>
/// The live field's UIShieldBar (the uishieldbar movie, ui id 0x4f77): the shield gauge over a player's head, run by
/// <see cref="ShieldBarController"/>. A player's AdditionalBuffList asks <see cref="Of"/> for its bar (MyPC::vfunc_81
/// @0x141523480, PC::vfunc_81 @0x141656f80) when a shield level is added, changed or removed; an npc has none
/// (PCBase::vfunc_81).
/// <list type="bullet">
/// <item>Layer: CUIService::HideWorldUI loads 0x4f77 with LoadSwf(3) (uiservice.cpp:939-940), the HP bar's depth.</item>
/// <item>Gate (vfunc_81 and FUN_140e860f0 per frame): the local player's by DisplayMyShieldGauge; another player's while it is
/// in the local player's party (MyPC::FUN_1415278d0 by its character id) and DisplayPartyShieldGauge is on. Both are on in
/// the option ctor, and on without the option store.</item>
/// <item>Offset (vfunc_9): PCBase::FUN_141670390, the HP bar's height (OffsetPcHpbar, m_f174 and the mount's hpBarOffsetY),
/// plus ShieldBarOffsetY (constantsblocks.cpp:1562).</item>
/// <item>Distance (Entity m_54): HpBarDistance (constantsblocks.cpp:738), against the actor's distance to the local player.</item>
/// <item>Teardown (PCBase::vfunc_16, pcbase.cpp:890): an actor whose node is gone or replaced releases its bar to the pool.</item>
/// </list>
/// Entity::vfunc_8's PC tests (n 0, @0x140e85dd0: action state 0x3f, the hidden flag, FUN_141674bc0) take another player's
/// <see cref="PcHudFeed"/> on each change, and the local player's per frame from <see cref="Target.State"/>.
/// STILL-OPEN: PC::vfunc_81's optimizer test (FUN_1409f7ea0 / FUN_14123dbd0) is not ported (never gated by it).
/// </summary>
public sealed partial class LiveShieldBars : CanvasLayer, IMovieLayer
{
    /// <summary>What the field gives for an object id: its node, its Eff_UI anchor, its character id (0 for the local
    /// player), Entity::vfunc_8's inputs read per frame while no <see cref="PcHudFeed"/> part feeds them (the local player), and
    /// its FUN_141670390.</summary>
    public readonly record struct Target(Node3D Root, Func<Vector3> Anchor, long CharacterId, Func<PcHudState> State, Func<float> Height);

    sealed class Tracked
    {
        public ShieldBarController.Actor Actor; public Node3D Root; public Func<Vector3> Anchor; public Func<PcHudState> State;
        public Func<float> Height; public long CharacterId; public bool Own;
        public Action<PcHudState> Take;
    }

    readonly ShieldBarController controller;
    readonly MovieDialog movie;
    readonly Dictionary<int, Tracked> actors = new();
    readonly Dictionary<ShieldBarController.Actor, Tracked> byActor = new();
    readonly List<int> gone = new();
    readonly Func<ShieldBarController.Actor, (float, float, float)?> project;
    Camera3D camera;
    Field field;
    float u = 1;
    bool layer;

    /// <summary>The field's player of an object id; null when there is none.</summary>
    public Func<int, Target?> Resolve;
    /// <summary>The local player's object id (IsUpperTargetId).</summary>
    public Func<int> SelfObjectId = () => -1;
    /// <summary>The field's PC feed of the HUD entity parts; none in a bare layer.</summary>
    public Func<PcHudFeed> Feed;
    /// <summary>The local player: the distance is measured from it.</summary>
    public Func<Node3D> Viewer;
    /// <summary>MyPC::FUN_1415278d0: the character is in the local player's party.</summary>
    public Func<long, bool> InParty = _ => false;

    /// <summary>The live field's layer, while it is in the tree.</summary>
    public static LiveShieldBars Live { get; private set; }
    /// <summary>The controller (null when the movie did not load).</summary>
    public ShieldBarController Controller => controller;

    public LiveShieldBars(Ms2.Formats.Pack.PackSet packs)
    {
        Name = "LiveShieldBars";
        Layer = MovieLayerHost.WorldCanvasLayer(CommonDepth.HpBar);
        Offset = UiScale.MovieOrigin;
        MovieLayerHost.Bind(this, CommonDepth.HpBar);   // uiservice.cpp:939-940: LoadSwf(3)
        var constants = FieldContents.Constants(packs);
        project = Project;
        var c = new ShieldBarController
        {
            VisibleDistance = constants.Float("HpBarDistance", 400),
            OffsetY = constants.Float("ShieldBarOffsetY", -10),
            IsUpperTarget = id => id != 0 && id == SelfObjectId(),
        };
        c.Gate = a => byActor.TryGetValue(a, out var t) && Allowed(t);
        try
        {
            var tables = GameTables.Shared(packs, GameOptions.StringLanguage);
            movie = new MovieDialog(FieldContents.Ui(packs), c, StreamerView.Model(new UiModel(tables)), new Vector2(1280, 720));
            AddChild(movie);
            controller = c;
        }
        catch (Exception e) { GD.PushWarning("shield bar movie: " + e.Message); movie = null; }
    }

    public LiveShieldBars() { }

    public override void _EnterTree()
    {
        Live = this;
        AddToGroup(IMovieLayer.Group);
        Resize(GetViewport().GetVisibleRect().Size);
    }

    public override void _ExitTree()
    {
        if (Live == this) Live = null;
    }

    /// <summary><see cref="IMovieLayer"/>: the movie laid out for the new window.</summary>
    public void Resize(Vector2 window)
    {
        u = UiScale.For(window);
        movie?.Relayout(window);
    }

    /// <summary>An option's value; on when the option store is not loaded.</summary>
    static bool On(Func<Ms2.Formats.Options.GameOption.Status, bool> read)
    {
        var status = GameOptions.Current?.StatusOption;
        return status == null || read(status);
    }

    /// <summary>MyPC::vfunc_81's option (m_bDisplayMyShieldGauge, status +0xb) for the local player; PC::vfunc_81's party test
    /// and option (m_bDisplayPartyShieldGauge, +0xd) for another player. FUN_140e860f0 reads the same per frame.</summary>
    bool Allowed(Tracked t) =>
        t.Own ? On(s => s.DisplayMyShieldGauge) : InParty(t.CharacterId) && On(s => s.DisplayPartyShieldGauge);

    /// <summary>MyPC::vfunc_81 / PC::vfunc_81: the bar of the object's player, made on first use; null without one or while
    /// its gate is off.</summary>
    public IShieldBar Of(int objectId)
    {
        if (controller == null || objectId == 0) return null;
        var t = Track(objectId);
        return t == null ? null : controller.BarOf(t.Actor, Allowed(t));
    }

    Tracked Track(int objectId)
    {
        if (Resolve?.Invoke(objectId) is not { } target || target.Root == null || !IsInstanceValid(target.Root)) return null;
        if (actors.TryGetValue(objectId, out var t))
        {
            if (t.Root == target.Root) return t;
            Drop(objectId);
        }
        t = new Tracked
        {
            Actor = new ShieldBarController.Actor { ObjectId = objectId },
            Root = target.Root, Anchor = target.Anchor, State = target.State, Height = target.Height,
            CharacterId = target.CharacterId, Own = objectId == SelfObjectId(),
        };
        FeedPc(objectId, t);
        actors[objectId] = t;
        byActor[t.Actor] = t;
        return t;
    }

    void Drop(int objectId)
    {
        if (!actors.Remove(objectId, out var t)) return;
        byActor.Remove(t.Actor);
        controller.Remove(t.Actor);
        if (t.Take != null) Feed?.Invoke()?.DetachPart(objectId, t.Take);
    }

    /// <summary>Entity::vfunc_8's PC inputs of the actor (uihudentity.cpp:185-214).</summary>
    static void Apply(ShieldBarController.Actor a, PcHudState s) { a.StateHidden = s.StateHidden; a.Hidden = s.Hidden; a.Dead = s.Dead; }

    /// <summary>Another player's actor takes Entity::vfunc_8's PC inputs (state 0x3f, hidden, buff list, IsDead; uihudentity.cpp
    /// :185-214) from the field's feed on each change; the local player's and an npc's read Target.State per frame.</summary>
    void FeedPc(int objectId, Tracked t)
    {
        if (objectId == SelfObjectId() || Feed?.Invoke() is not { } feed) return;
        var a = t.Actor;
        t.Take = s => Apply(a, s);
        feed.AttachPart(objectId, t.Take);
    }

    public override void _Process(double delta)
    {
        if (controller == null || actors.Count == 0) return;
        // PCBase::vfunc_16 (pcbase.cpp:890): a gone actor's bar goes back to the pool in the frame it goes, camera or not
        foreach (var (id, t) in actors)
            if (!IsInstanceValid(t.Root)) gone.Add(id);
        if (gone.Count > 0) { foreach (var id in gone) Drop(id); gone.Clear(); }
        if (actors.Count == 0) return;
        camera ??= GetViewport().GetCamera3D();
        if (camera == null) return;
        field ??= GetTree().GetFirstNodeInGroup(Field.Group) as Field;
        // UIHudEntity::vfunc_15 skips an inactive entity (m_4c 0) before any actor read
        bool any = false;
        Vector3 eye = default;
        foreach (var (id, t) in actors)
        {
            if (!controller.Entities.TryGetValue(id, out var e) || !e.Active) continue;
            if (!any)
            {
                any = true;
                var viewer = Viewer?.Invoke();
                eye = viewer != null && IsInstanceValid(viewer) ? viewer.GlobalPosition : camera.GlobalPosition;
            }
            t.Actor.Distance = eye.DistanceTo(t.Root.GlobalPosition);
            if (t.Take == null && t.State != null) Apply(t.Actor, t.State());
            t.Actor.Offset = t.Height?.Invoke() ?? 0;
        }
        if (!any) return;
        layer = MovieLayerHost.Layers.IsVisible(CommonDepth.HpBar);
        controller.Process(project);
    }

    /// <summary>UIHudEntity's projection of the actor's vfunc_10 anchor ("Eff_UI"), in whole twips at the movie scale, and
    /// FUN_1412762d0's camera-pitch shift there.</summary>
    (float, float, float)? Project(ShieldBarController.Actor a)
    {
        if (!layer || !byActor.TryGetValue(a, out var t) || !IsInstanceValid(t.Root)) return null;
        var anchor = t.Anchor?.Invoke() ?? t.Root.GlobalPosition;
        if (camera.IsPositionBehind(anchor)) return null;
        var p = camera.UnprojectPosition(anchor);
        float shift = field == null ? 0 : PlayerNameTag.PitchShift(field, anchor);
        return ((float)(Math.Floor(p.X / u * 20.0) / 20.0), (float)(Math.Floor(p.Y / u * 20.0) / 20.0), shift);
    }
}

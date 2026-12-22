using Godot;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2Godot.Ui;
using Ms2Godot.World;

namespace Ms2Godot.Net;

/// <summary>
/// The live field's UIBanner (the uibanner movie, ui id 0x4e30): the micro game banner (rock paper scissors, couple dance)
/// over a player waiting for a partner, run by <see cref="BannerController"/>.
/// <list type="bullet">
/// <item>Feed (PCBase::FUN_1416700b0 @0x1416700b0): another player's StateBanner (state 0x3b, RemotePcStates.BannerChanged)
/// and the local player's micro game banner state (<see cref="SetOwn"/>, from MicrogameManager).</item>
/// <item>Layer: CommonDepth.ChatBalloon (7, CUIService::HideWorldUI uiservice.cpp:955-956, LoadSwf(7, 0, 0)).</item>
/// <item>Node: "Eff_Foot_World" (Entity::vfunc_2 @0x140ba8340), placed 110 to the left (vfunc_6 @0x140ba8540), no offset
/// and no pitch shift.</item>
/// <item>Distance (Entity m_54, the Entity ctor @0x140ba8280): HpBarDistance, 1500 by default.</item>
/// <item>Click (UIBanner::OnClick @0x140ba8b80): the banner type's listener (RpsGame @0x140bac2f0, CoupleDance
/// @0x140bac880) with the clicked player's character id (<see cref="Clicked"/>).</item>
/// <item>Teardown (PCBase's teardown, FUN_140ba8d70 at pcbase.cpp:896): a player whose node is gone releases its banner.</item>
/// </list>
/// Entity::vfunc_8's PC tests (state 0x3f, the hidden flag, the buff list's hide) take another player's
/// <see cref="PcHudFeed"/> on each change.
/// STILL-OPEN: the local player's state 0x3f and hidden tests are not fed (its dead flag is read per frame).
/// </summary>
public sealed partial class LiveBanners : CanvasLayer, IMovieLayer
{
    /// <summary>What the field gives for an object id: its node, its Eff_Foot_World point, its character id and its IsDead.</summary>
    public readonly record struct Target(Node3D Root, Func<Vector3> Anchor, long CharacterId, Func<bool> Dead);

    sealed class Tracked
    {
        public BannerController.Actor Actor; public Node3D Root; public Func<Vector3> Anchor; public Func<bool> Dead;
        public Action<PcHudState> Take;
    }

    readonly BannerController controller;
    readonly MovieDialog movie;
    readonly Dictionary<int, Tracked> actors = new();
    readonly Dictionary<BannerController.Actor, Tracked> byActor = new();
    readonly List<int> gone = new();
    readonly Func<BannerController.Actor, (float, float)?> project;
    Camera3D camera;
    float u = 1;
    bool layer;
    int ownShown, ownObject;

    /// <summary>The field's player of an object id; null when there is none.</summary>
    public Func<int, Target?> Resolve;
    /// <summary>The local player's object id (IsUpperTargetId).</summary>
    public Func<int> SelfObjectId = () => 0;
    /// <summary>The field's PC feed of the HUD entity parts; none in a bare layer.</summary>
    public Func<PcHudFeed> Feed;
    /// <summary>The local player: the distance is measured from it.</summary>
    public Func<Node3D> Viewer;

    /// <summary>The scene's listeners (UIBanner m_f0): the banner type and the clicked player's character id.</summary>
    public static Action<int, long> Clicked;
    static int ownType;

    /// <summary>The live field's layer, while it is in the tree.</summary>
    public static LiveBanners Live { get; private set; }
    /// <summary>The controller (null when the movie did not load).</summary>
    public BannerController Controller => controller;

    public LiveBanners(Ms2.Formats.Pack.PackSet packs)
    {
        Name = "LiveBanners";
        Layer = MovieLayerHost.WorldCanvasLayer(CommonDepth.ChatBalloon);
        Offset = UiScale.MovieOrigin;
        MovieLayerHost.Bind(this, CommonDepth.ChatBalloon);   // CUIService::HideWorldUI (uiservice.cpp:955-956): LoadSwf(7, 0, 0)
        var constants = FieldContents.Constants(packs);
        project = Project;
        var c = new BannerController
        {
            VisibleDistance = constants.Float("HpBarDistance", 1500),
            IsUpperTarget = id => id != 0 && id == SelfObjectId(),
        };
        c.Listeners[BannerController.BannerRps] = a => Clicked?.Invoke(BannerController.BannerRps, a.CharacterId);
        c.Listeners[BannerController.BannerCoupleDance] = a => Clicked?.Invoke(BannerController.BannerCoupleDance, a.CharacterId);
        try
        {
            var tables = GameTables.Shared(packs, GameOptions.StringLanguage);
            movie = new MovieDialog(FieldContents.Ui(packs), c, StreamerView.Model(new UiModel(tables)), new Vector2(1280, 720));
            AddChild(movie);
            controller = c;
        }
        catch (Exception e) { GD.PushWarning("banner movie: " + e.Message); movie = null; }
    }

    public LiveBanners() { }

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

    /// <summary>The local player's banner type (its StateBanner's id while in the state, else 0); the live field's layer takes
    /// it now or once the local player is in the field.</summary>
    public static void SetOwn(int type)
    {
        ownType = type;
        Live?.ApplyOwn();
    }

    void ApplyOwn()
    {
        int self = SelfObjectId();
        if (controller == null || self <= 0) return;
        if (self == ownObject && ownType == ownShown) return;
        if (self != ownObject && ownObject > 0) Set(ownObject, 0);
        ownObject = self;
        ownShown = ownType;
        if (ownType != 0 || actors.ContainsKey(self)) Set(self, ownType);
    }

    /// <summary>PCBase::FUN_1416700b0 for the object's player: its banner (made on first use) shows <paramref name="type"/>,
    /// or is taken down for 0.</summary>
    public void Set(int objectId, int type)
    {
        if (controller == null || objectId == 0) return;
        if (type == 0 && !actors.ContainsKey(objectId)) return;    // no banner made yet: nothing to take down
        var t = Track(objectId);
        if (t == null) return;
        controller.SetBanner(t.Actor, type);
    }

    /// <summary>The player left the field: its banner goes back to the pool.</summary>
    public void Remove(int objectId)
    {
        if (controller != null) Drop(objectId);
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
            Actor = new BannerController.Actor { ObjectId = objectId, CharacterId = target.CharacterId },
            Root = target.Root, Anchor = target.Anchor, Dead = target.Dead,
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

    /// <summary>Another player's actor takes Entity::vfunc_8's PC inputs from the field's feed on each change; the local
    /// player's reads its dead flag per frame.</summary>
    void FeedPc(int objectId, Tracked t)
    {
        if (objectId == SelfObjectId() || Feed?.Invoke() is not { } feed) return;
        var a = t.Actor;
        t.Take = s => { a.StateHidden = s.StateHidden; a.Hidden = s.Hidden; a.Dead = s.Dead; };
        feed.AttachPart(objectId, t.Take);
    }

    public override void _Process(double delta)
    {
        if (controller == null) return;
        if (ownType != ownShown || (ownType != 0 && SelfObjectId() != ownObject)) ApplyOwn();
        if (actors.Count == 0) return;
        foreach (var (id, t) in actors)
            if (!IsInstanceValid(t.Root)) gone.Add(id);
        if (gone.Count > 0) { foreach (var id in gone) Drop(id); gone.Clear(); }
        if (actors.Count == 0) return;
        camera ??= GetViewport().GetCamera3D();
        if (camera == null) return;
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
            if (t.Take == null) t.Actor.Dead = t.Dead?.Invoke() ?? false;
        }
        if (!any) return;
        layer = MovieLayerHost.Layers.IsVisible(CommonDepth.ChatBalloon);
        controller.Process(project);
    }

    /// <summary>UIHudEntity's projection of the player's vfunc_10 node ("Eff_Foot_World") in whole twips at the movie scale
    /// (vfunc_6 takes no pitch shift).</summary>
    (float, float)? Project(BannerController.Actor a)
    {
        if (!layer || !byActor.TryGetValue(a, out var t) || !IsInstanceValid(t.Root)) return null;
        var anchor = t.Anchor?.Invoke() ?? t.Root.GlobalPosition;
        if (camera.IsPositionBehind(anchor)) return null;
        var p = camera.UnprojectPosition(anchor);
        return ((float)(Math.Floor(p.X / u * 20.0) / 20.0), (float)(Math.Floor(p.Y / u * 20.0) / 20.0));
    }
}

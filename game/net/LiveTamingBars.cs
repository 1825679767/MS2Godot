using Godot;
using Ms2.Formats.World;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2Godot.Ui;
using Ms2Godot.World;

namespace Ms2Godot.Net;

/// <summary>
/// The live field's UITamingBar (the uitamingbar movie, ui id 0x4f3b): the taming gauge over a field pet the local player is
/// taming, run by <see cref="TamingBarController"/>. SyncPetTamingPoint (CSceneStateGame::OnSyncPetTamingPoint @0x14171a5f0)
/// comes to <see cref="Sync"/>: CPet::SetKind then CPet::SetTamingPoint.
/// <list type="bullet">
/// <item>Layer: the HP bar's depth, as the other head-up entities.</item>
/// <item>Offset (vfunc_9 @0x140e97c50): CPet's FUN_141670390 (OffsetNpcHpbar and the bar's m_f174) plus 5.</item>
/// <item>Distance (Entity m_54): HpBarDistance, against the pet's distance to the local player.</item>
/// <item>Grade (CPet::SetGrade): calc_TamingPetRank of FieldAddPet's taming rank, the bar's rank frame.</item>
/// <item>Teardown (CPet's teardown, RemoveTamingBarEntity): a pet whose node is gone releases its bar to the pool.</item>
/// <item>Optimizer (CPet::vfunc_129's FUN_1409f7ea0 / FUN_14123dbd0): with ProgressiveLoading on, a pet not yet added gets no
/// bar; a tracked pet has its node, so it counts as added.</item>
/// </list>
/// </summary>
public sealed partial class LiveTamingBars : CanvasLayer, IMovieLayer
{
    /// <summary>What the field gives for a pet's object id: its node, its Eff_UI anchor, its IsDead, its FUN_141670390, its
    /// FieldAddPet taming rank and its FieldAddPet owner.</summary>
    public readonly record struct Target(Node3D Root, Func<Vector3> Anchor, Func<bool> Dead, Func<float> Height, int TamingRank, int OwnerId);

    sealed class Tracked
    {
        public TamingBarController.Actor Actor; public Node3D Root; public Func<Vector3> Anchor; public Func<bool> Dead;
        public Func<float> Height;
    }

    readonly TamingBarController controller;
    readonly MovieDialog movie;
    readonly Dictionary<int, Tracked> actors = new();
    readonly Dictionary<TamingBarController.Actor, Tracked> byActor = new();
    readonly List<int> gone = new();
    readonly Func<TamingBarController.Actor, (float, float, float)?> project;
    Camera3D camera;
    Field field;
    float u = 1;
    bool layer;
    int effectsSelf;   // the local player's object id the kept effects were last updated for

    /// <summary>The field's pet of an object id; null when there is none.</summary>
    public Func<int, Target?> Resolve;
    /// <summary>The local player's object id.</summary>
    public Func<int> SelfObjectId = () => 0;
    /// <summary>The local player: the distance is measured from it.</summary>
    public Func<Node3D> Viewer;
    /// <summary>ShowSystemNotice(s_pet_msg_taming_max_point, 1, 1): the pet the local player tames is tamed.</summary>
    public Action MaxNotice;
    /// <summary>FUN_140b10c80: the pet's tag built again, with the tamed prefix while the point is at the maximum.</summary>
    public Action<int, bool> Retag;
    /// <summary>FUN_1411a49c0 on the pet's node (NoticeMessage m_nKind 0): a kept effect's id, 0 when it did not spawn.</summary>
    public Func<string, Node3D, int> SpawnEffect;
    /// <summary>FUN_1411a6060: a kept effect stopped.</summary>
    public Action<int> StopEffect;

    /// <summary>The live field's layer, while it is in the tree.</summary>
    public static LiveTamingBars Live { get; private set; }
    /// <summary>The controller (null when the movie did not load).</summary>
    public TamingBarController Controller => controller;

    public LiveTamingBars(Ms2.Formats.Pack.PackSet packs)
    {
        Name = "LiveTamingBars";
        Layer = MovieLayerHost.WorldCanvasLayer(CommonDepth.HpBar);
        Offset = UiScale.MovieOrigin;
        MovieLayerHost.Bind(this, CommonDepth.HpBar);
        var constants = FieldContents.Constants(packs);
        project = Project;
        var c = new TamingBarController
        {
            VisibleDistance = constants.Float("HpBarDistance", 400),
            MaxPoint = MaxPointOf(constants),
            IsUpperTarget = id => id != 0 && id == SelfObjectId(),
            SelfObjectId = () => SelfObjectId(),
            ProgressiveLoading = Ms2.Formats.Options.Optimization.ProgressiveLoading(System.IO.Path.GetDirectoryName(GameOptions.FilePath)),
        };
        try
        {
            var tables = GameTables.Shared(packs, GameOptions.StringLanguage);
            c.TrapAreaDistanceEasy = tables.PetTrapAreaDistanceEasy;
            c.TrapAreaDistanceNormal = tables.PetTrapAreaDistanceNormal;
            c.TrapAreaDistanceHard = tables.PetTrapAreaDistanceHard;
            c.TrapAreaEffectEasy = tables.PetTrapAreaEffectEasy;
            c.TrapAreaEffectNormal = tables.PetTrapAreaEffectNormal;
            c.TrapAreaEffectHard = tables.PetTrapAreaEffectHard;
            c.TrapAreaEffectOtherUser = tables.PetTrapAreaEffectOtherUser;
            c.MaxPointEffect = tables.PetTamingMaxPointEffect;
            c.SpawnEffect = (a, name) => byActor.TryGetValue(a, out var t) && IsInstanceValid(t.Root) && SpawnEffect != null ? SpawnEffect(name, t.Root) : 0;
            c.StopEffect = id => StopEffect?.Invoke(id);
            movie = new MovieDialog(FieldContents.Ui(packs), c, StreamerView.Model(new UiModel(tables)), new Vector2(1280, 720));
            AddChild(movie);
            controller = c;
        }
        catch (Exception e) { GD.PushWarning("taming bar movie: " + e.Message); movie = null; }
    }

    public LiveTamingBars() { }

    static int MaxPointOf(ClientConstants constants) => constants.Int("TamingPetMaxPoint", 10000);

    /// <summary>The full point again after the server's own numbers came or went.</summary>
    public void ReadMaxPoint(ClientConstants constants)
    {
        if (controller != null) controller.MaxPoint = MaxPointOf(constants);
    }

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

    /// <summary>OnSyncPetTamingPoint (scenestategame.cpp:4068): FindPetById, then SetKind(kind) and SetTamingPoint(point); the
    /// max-point notice and the tag rename go to the field, then CPet::UpdateTamingEffects (the trap area and max point
    /// effects on the pet).</summary>
    public void Sync(int petId, int kind, long point)
    {
        if (controller == null) return;
        var t = Track(petId);
        if (t == null) return;
        controller.SetKind(t.Actor, kind);
        var r = controller.SetTamingPoint(t.Actor, point);
        if (r.MaxNotice) MaxNotice?.Invoke();
        if (r.Rename) Retag?.Invoke(petId, point == controller.MaxPoint);
        controller.UpdateTamingEffects(t.Actor);
    }

#if MS2_TESTHOOKS
    /// <summary>The last synced taming point of a field pet (SetTamingPoint's value); null when no sync came for it.</summary>
    public long? PointOf(int petId) => actors.TryGetValue(petId, out var t) ? t.Actor.Point : null;
    /// <summary>A field pet's trap area distance by its grade (TamingBarController.TrapAreaDistance); null when no sync came for it.</summary>
    public float? TrapAreaOf(int petId) => controller != null && actors.TryGetValue(petId, out var t) ? controller.TrapAreaDistance(t.Actor.GradeFx) : null;
    /// <summary>A field pet's kept trap area and max point effect ids (m_nFxOther, m_nFxMax); null when no sync came for it.</summary>
    public (int Other, int Max)? TamingEffectsOf(int petId) => actors.TryGetValue(petId, out var t) ? (t.Actor.FxOther, t.Actor.FxMax) : null;
#endif

    /// <summary>The pet left the field: its bar goes back to the pool and its taming effects stop.</summary>
    public void Remove(int petId)
    {
        if (controller != null) Drop(petId);
    }

    /// <summary>WorldService::FindPetByKind (worldservice_1.cpp:6555) with the local player's object id, as the skill slot asks
    /// it for a main type 0x11 skill (skillslot.cpp:3305-3310): a field pet the local player tames
    /// (<see cref="TamingBarController.InTrapArea"/>) within its trap distance of the local player (GameObject::FUN_14123daa0,
    /// gameobject.cpp:962: the length from the focus to the pet). Only pets with a taming sync are held; a pet that leaves the
    /// field (<see cref="Remove"/>, a freed node) and every pet of a left field go with this layer. 0 B.</summary>
    public bool TamingPetInTrapArea()
    {
        if (controller == null || actors.Count == 0) return false;
        int self = SelfObjectId();
        var viewer = Viewer?.Invoke();
        if (self == 0 || viewer == null || !IsInstanceValid(viewer)) return false;
        var eye = viewer.GlobalPosition;
        foreach (var t in actors.Values)
            if (IsInstanceValid(t.Root) && controller.InTrapArea(t.Actor, self, eye.DistanceTo(t.Root.GlobalPosition))) return true;
        return false;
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
            Actor = new TamingBarController.Actor
            {
                ObjectId = objectId, GradeFx = TamingBarController.CalcTamingPetRank(target.TamingRank),
                Dead = target.Dead?.Invoke() ?? false, ActorAdded = true, OwnerId = target.OwnerId,
            },
            Root = target.Root, Anchor = target.Anchor, Dead = target.Dead, Height = target.Height,
        };
        actors[objectId] = t;
        byActor[t.Actor] = t;
        return t;
    }

    void Drop(int objectId)
    {
        if (!actors.Remove(objectId, out var t)) return;
        controller.StopTamingEffects(t.Actor);
        byActor.Remove(t.Actor);
        controller.Remove(t.Actor);
    }

    public override void _Process(double delta)
    {
        if (controller == null || actors.Count == 0) return;
        foreach (var (id, t) in actors)
            if (!IsInstanceValid(t.Root)) gone.Add(id);
        if (gone.Count > 0) { foreach (var id in gone) Drop(id); gone.Clear(); }
        if (actors.Count == 0) return;
        // CPet::vfunc_53 runs UpdateTamingEffects every frame; besides a sync, only the local player's arrival or change moves
        // its inputs (a sync before the player is in the field spawns nothing until then)
        int self = SelfObjectId();
        if (self != effectsSelf)
        {
            effectsSelf = self;
            foreach (var t in actors.Values) controller.UpdateTamingEffects(t.Actor);
        }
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
            t.Actor.Dead = t.Dead?.Invoke() ?? false;
            t.Actor.Offset = t.Height?.Invoke() ?? 0;
        }
        if (!any) return;
        layer = MovieLayerHost.Layers.IsVisible(CommonDepth.HpBar);
        controller.Process(project);
    }

    /// <summary>UIHudEntity's projection of the pet's vfunc_10 anchor ("Eff_UI"), in whole twips at the movie scale, and
    /// FUN_1412762d0's camera-pitch shift there.</summary>
    (float, float, float)? Project(TamingBarController.Actor a)
    {
        if (!layer || !byActor.TryGetValue(a, out var t) || !IsInstanceValid(t.Root)) return null;
        var anchor = t.Anchor?.Invoke() ?? t.Root.GlobalPosition;
        if (camera.IsPositionBehind(anchor)) return null;
        var p = camera.UnprojectPosition(anchor);
        float shift = field == null ? 0 : PlayerNameTag.PitchShift(field, anchor);
        return ((float)(Math.Floor(p.X / u * 20.0) / 20.0), (float)(Math.Floor(p.Y / u * 20.0) / 20.0), shift);
    }
}

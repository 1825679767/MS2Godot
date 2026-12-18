using Godot;
using Ms2.Formats.Model;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2Godot.Ui;
using Ms2Godot.World;

namespace Ms2Godot.Net;

/// <summary>
/// The live field's UIMasteryObjectMark (the uimasteryobjectmark movie, ui id 0x4f3a): the tooltip over each gathering node
/// and homemade breeding/farming cube near the local player, run by <see cref="MasteryObjectMarkController"/>.
/// CInteractGatheringObject::vfunc_1 (@0x141402430, interactobject.cpp:1443) registers gathering nodes (AddNodeMark) and
/// CHomemadeCubeObject::vfunc_13 (functioncubeobject.cpp:1230) registers homemade cubes (AddCubeMark); <see cref="Sync"/>
/// mirrors both from the field's <see cref="LiveInteractObjects"/> and <see cref="FunctionCubes"/> with FUN_1408a1360's
/// same-level test.
/// </summary>
public sealed partial class LiveMasteryMarks : CanvasLayer, IMovieLayer
{
    readonly MasteryObjectMarkController controller;
    readonly MovieDialog movie;
    readonly UiModel markModel;
    readonly Dictionary<LiveInteractObject, MasteryObjectMarkController.Node> nodes = new();
    readonly Dictionary<string, LiveInteractObject> byName = new();
    readonly Dictionary<string, MasteryObjectMarkController.Cube> cubes = new();
    readonly Func<MasteryObjectMarkController.Node, MasteryObjectMarkController.Screen?> project;
    readonly Func<MasteryObjectMarkController.Cube, MasteryObjectMarkController.Screen?> projectCube;
    Camera3D camera;
    Field field;
    float u = 1;
    bool layer;

    /// <summary>CMasteryManager::FUN_140b6d470(recipe) != 0, from the mastery dialog's controller; set by the HUD.</summary>
    public static Func<int, bool> Insufficient = _ => false;
    /// <summary>The live field's layer, while it is in the tree.</summary>
    public static LiveMasteryMarks Live { get; private set; }
    public MasteryObjectMarkController Controller => controller;

    public LiveMasteryMarks(Ms2.Formats.Pack.PackSet packs)
    {
        Name = "LiveMasteryMarks";
        Layer = MovieLayerHost.WorldCanvasLayer(CommonDepth.ChatBalloon);
        Offset = UiScale.MovieOrigin;
        MovieLayerHost.Bind(this, CommonDepth.ChatBalloon);     // m_2c = 7
        var constants = FieldContents.Constants(packs);
        project = Project;
        projectCube = ProjectCube;
        try
        {
            var tables = GameTables.Shared(packs, GameOptions.StringLanguage);
            var live = LiveSession.Instance;
            var c = new MasteryObjectMarkController
            {
                Table = tables.MasteryRecipes,
                OffsetX = constants.Float("GatheringObjectMarkOffsetX", 0),
                OffsetY = constants.Float("GatheringObjectMarkOffsetY", 0),
                CubeOffsetX = constants.Float("BreedingObjectMarkOffsetX", 0),
                CubeOffsetY = constants.Float("BreedingObjectMarkOffsetY", 0),
                TooltipDistance = constants.Float("MasteryObjectInteractionDistance", 150),
                PlayerPosition = PlayerPosition,
                FindNode = FindNode,
                Project = project,
                Usable = Usable,
                SameLevel = SameLevelNode,
                FindCube = FindCube,
                ProjectCube = projectCube,
                CubeUsable = CubeUsable,
                HideCubeMarks = () => LiveSession.Instance?.OwnPlayer?.Cubes?.Cells.PlotMode == 1,
                InCubeMode = () => LiveSession.Instance?.CubeCraft.InCubeMode == true,
                LocalAccountId = () => LiveSession.Instance?.OwnAccountId ?? 0,
                ItemName = id => tables.ItemName(id) ?? "",
                Insufficient = id => Insufficient(id),
                Gathered = () => LiveSession.Instance?.Mastery.Gathering ?? Empty,
                IsMyHome = () => LiveSession.Instance?.GatheringMyHome ?? true,
                ObjectName = id => tables.ReservedWords.Lookup("stringinteractobjectaction", id),
            };
            if (live != null) c.Data = live.Mastery;
            markModel = new UiModel(tables) { HasLocalPlayer = live?.HasLocalPlayer == true };
            movie = new MovieDialog(FieldContents.Ui(packs), c, markModel, new Vector2(1280, 720));
            AddChild(movie);
            controller = c;
        }
        catch (Exception e) { GD.PushWarning("mastery object mark movie: " + e.Message); movie = null; }
    }

    public LiveMasteryMarks() { }

    static readonly Dictionary<int, int> Empty = new();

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

    LiveInteractObjects Objects => LiveSession.Instance?.InteractObjects;

    /// <summary>The own player's position in MS2 units (x, y, z up); null without it.</summary>
    (float X, float Y, float Z)? PlayerPosition()
    {
        var pl = LiveSession.Instance?.OwnPlayer;
        if (pl == null || !IsInstanceValid(pl) || !pl.IsInsideTree()) return null;
        var g = pl.GlobalPosition;
        return (g.X, -g.Z, g.Y);
    }

    MasteryObjectMarkController.Node FindNode(string name) =>
        byName.TryGetValue(name, out var o) && nodes.TryGetValue(o, out var n) && Objects?.ByName(name) == o ? Refresh(o, n) : null;

    static MasteryObjectMarkController.Node Refresh(LiveInteractObject o, MasteryObjectMarkController.Node n)
    {
        n.X = (float)o.Position.X; n.Y = (float)o.Position.Y; n.Z = (float)o.Position.Z;
        n.RowId = o.RowId;
        n.RecipeId = o.Row?.GatheringRecipeId ?? 0;
        return n;
    }

    /// <summary>FUN_141402b40: not cooling down (vfunc_15), and a recipe the table has with no quest, or one in progress (FUN_140b6d330).</summary>
    bool Usable(MasteryObjectMarkController.Node n)
    {
        if (!byName.TryGetValue(n.Name, out var o) || o.RespawnTickMs != 0) return false;
        if (n.RecipeId == 0) return true;
        if (controller.Table.Find(n.RecipeId) is not { } r) return false;
        if (r.RequireQuests.Count == 0) return true;
        var quests = LiveSession.Instance?.Quests;
        foreach (var q in r.RequireQuests) if (quests?.Get((int)q)?.State == 1) return true;
        return false;
    }

    bool SameLevelNode(MasteryObjectMarkController.Node n) =>
        PlayerPosition() is { } p && MasteryObjectMarkController.IsSameLevel(p.Z, n.Z);

    FunctionCubes LiveCubes => LiveSession.Instance?.OwnPlayer?.Cubes?.Cells.Functions;

    MasteryObjectMarkController.Cube FindCube(string id)
    {
        if (LiveCubes?.Find(id) is not { Kind: 7 or 8 } fc || !cubes.TryGetValue(id, out var c)) return null;
        return RefreshCube(fc, c);
    }

    static MasteryObjectMarkController.Cube RefreshCube(FunctionCubes.Cube fc, MasteryObjectMarkController.Cube c)
    {
        c.X = fc.Position.X; c.Y = fc.Position.Y; c.Z = fc.Position.Z;
        c.ItemId = fc.ItemId;
        c.RecipeId = fc.Data?.RecipeId ?? 0;
        c.ForbidExceptOwner = fc.Data?.StateChangePermission ?? 0;
        c.OwnerAccountId = fc.Owner;
        c.State = fc.State;
        return c;
    }

    /// <summary>CHomemadeCubeObject::FUN_141229080 (functioncubeobject.cpp:1373): state != 1, not plot mode 1, owner allowed.</summary>
    bool CubeUsable(MasteryObjectMarkController.Cube c)
    {
        if (c.State == 1) return false;
        if (LiveSession.Instance?.OwnPlayer?.Cubes?.Cells.PlotMode == 1) return false;
        if (c.ForbidExceptOwner == 1 && c.OwnerAccountId != (LiveSession.Instance?.OwnAccountId ?? 0)) return false;
        return true;
    }

    LiveInteractObjects syncedObjects;
    int syncedVersion;
    FunctionCubes syncedCubes;
    int syncedCubesVersion;

    /// <summary>AddNodeMark / AddCubeMark for each gathering node and homemade cube (kind 7/8) added since the last frame;
    /// lists are walked only when their versions change.</summary>
    void Sync()
    {
        var objects = Objects;
        if (objects != null && (objects != syncedObjects || objects.Version != syncedVersion))
        {
            syncedObjects = objects;
            syncedVersion = objects.Version;
            var all = objects.All;
            for (int i = 0; i < all.Count; i++)
            {
                var o = all[i];
                if (!o.HasMasteryMark || nodes.ContainsKey(o)) continue;
                var n = Refresh(o, new MasteryObjectMarkController.Node { Name = o.Name });
                nodes[o] = n;
                byName[o.Name] = o;
                controller.AddNodeMark(n);
            }
        }
        var fcs = LiveCubes;
        if (fcs != null && (fcs != syncedCubes || fcs.Version != syncedCubesVersion))
        {
            syncedCubes = fcs;
            syncedCubesVersion = fcs.Version;
            foreach (var fc in fcs.Values)
            {
                if (fc.Kind is not (7 or 8) || string.IsNullOrEmpty(fc.Id) || cubes.ContainsKey(fc.Id)) continue;
                var c = RefreshCube(fc, new MasteryObjectMarkController.Cube { Id = fc.Id });
                cubes[fc.Id] = c;
                controller.AddCubeMark(c);
            }
        }
    }

    public override void _Process(double delta)
    {
        if (controller == null) return;
        Sync();
        if (controller.Nodes.Count == 0 && controller.Cubes.Count == 0) return;
        camera ??= GetViewport().GetCamera3D();
        if (camera == null) return;
        field ??= GetTree().GetFirstNodeInGroup(Field.Group) as Field;
        layer = MovieLayerHost.Layers.IsVisible(CommonDepth.ChatBalloon);
        if (LiveSession.Instance is { } liveSession)
        {
            if (!ReferenceEquals(controller.Data, liveSession.Mastery)) controller.Data = liveSession.Mastery;
            markModel.HasLocalPlayer = liveSession.HasLocalPlayer;
        }
        else
            markModel.HasLocalPlayer = false;
        controller.Process();
        if (nodes.Count > controller.Nodes.Count || cubes.Count > controller.Cubes.Count) Prune();
    }

    /// <summary>A mark the controller removed (its object/cube left the field) takes its entry here with it.</summary>
    void Prune()
    {
        List<LiveInteractObject> drop = null;
        foreach (var (o, n) in nodes)
            if (!controller.Nodes.ContainsKey(n.Name)) (drop ??= new()).Add(o);
        if (drop != null)
            foreach (var o in drop) { nodes.Remove(o); byName.Remove(o.Name); }
        List<string> dropCubes = null;
        foreach (var id in cubes.Keys)
            if (!controller.Cubes.ContainsKey(id)) (dropCubes ??= new()).Add(id);
        if (dropCubes != null)
            foreach (var id in dropCubes) cubes.Remove(id);
    }

    /// <summary>The projection of the point 200 over the node, in stage units, and FUN_1412762d0's camera-pitch shift at the node.</summary>
    MasteryObjectMarkController.Screen? Project(MasteryObjectMarkController.Node n) => ProjectPoint(n.X, n.Y, n.Z);

    MasteryObjectMarkController.Screen? ProjectCube(MasteryObjectMarkController.Cube c) => ProjectPoint(c.X, c.Y, c.Z);

    MasteryObjectMarkController.Screen? ProjectPoint(float x, float y, float z)
    {
        if (!layer || camera == null) return null;
        var world = FieldBuilder.ToGodotPoint(new Vec3(x, y, z + MasteryObjectMarkController.MarkHeight));
        if (camera.IsPositionBehind(world)) return null;
        var p = camera.UnprojectPosition(world);
        float shift = field == null ? 0 : PlayerNameTag.PitchShift(field, FieldBuilder.ToGodotPoint(new Vec3(x, y, z)));
        return new MasteryObjectMarkController.Screen(p.X / u, p.Y / u, shift);
    }
}

using Ms2.Avm2;
using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>
/// UIMasteryObjectMark (ms2/client/ms2/uimasteryobjectmark.cpp, "MasteryObjectMark", ui id 0x4f3a, ctor @0x140e59a00), the C++ side
/// of uimasteryobjectmark: the tooltip mark floating over each gathering node (CInteractGatheringObject) near the local player,
/// with the object's name, the mastery kind, the success chance text and whether the player can gather it. The movie's root
/// (MasteryObjectMarkFactory) makes one mark clip per object (create(name, x, y)) and removes it (remove(name)); the clip takes
/// setPosition, showTooltip and setData.
/// <list type="bullet">
/// <item>AddNodeMark (@0x140e59bb0): the object's clip made with the movie up, else an empty entry that OnLoadComplete
/// (@0x140e5a210) fills; the clip starts hidden.</item>
/// <item>Per frame (vfunc_15 @0x140e5a560, FUN_140e5a600): a mark whose object left the field or is no gathering object is
/// removed; one out of the camera or over 1000 away is hidden; else the clip is placed (the point 200 over the object, times
/// the movie scale, plus the camera-pitch shift and the node mark offset constants), the tooltip is shown within
/// MasteryObjectInteractionDistance of a usable node on the player's level, the texts are sent when changed, and the clip is
/// visible while the tooltip shows or the node can be gathered.</item>
/// <item>UpdateRecipeMarkTexts (@0x140e5b720): the type, the success chance text (LimitState), the differential status and
/// the enabled flag; a recipe the player lacks the mastery for is "lock" with the lack_mastery text.</item>
/// <item>Homemade cube marks (AddCubeMark @0x140e59ea0, UpdateCubeMarks @0x140e5ac30, UpdateCubeMarkTexts @0x140e5b620):
/// breeding (kind 7) and farming (kind 8) function cubes with owner check, build-mode hide, BreedingObjectMarkOffsetX/Y,
/// and same-level test (<see cref="IsSameLevel"/>, FUN_1408a1360 @0x1408a1360).</item>
/// </list>
/// </summary>
public sealed class MasteryObjectMarkController : UiController
{
    public override string Movie => "uimasteryobjectmark";
    public override bool FullViewportOverlay => true;
    /// <summary>MasteryObjectMarkFactory.create: only the movie's root has it.</summary>
    protected override string EntityMethod => "create";
    protected override bool IsDialog => false;
    public override int LoadLayer => CommonDepth.ChatBalloon;    // m_2c = 7 (@0x140e59a00)
    public override bool LoadSetsVisibility => false;
    public override string TypeName => "MasteryObjectMark";

    /// <summary>The distance past which a mark is hidden (:274, 1000.0f).</summary>
    public const float HideDistance = 1000f;
    /// <summary>The height over the object the mark is projected at (Vector3(0, 0, 200), :266).</summary>
    public const float MarkHeight = 200f;
    /// <summary>FUN_1408a1360 (@0x1408a1360, ugcmapdata_1.cpp:268): two world Z positions are on the same 150 cm level.</summary>
    public static bool IsSameLevel(float aZ, float bZ) => (int)(aZ / 150f) == (int)(bZ / 150f);

    /// <summary>A gathering node as the mark reads it (CInteractGatheringObject).</summary>
    public sealed class Node
    {
        /// <summary>GetName(): the map key.</summary>
        public string Name = "";
        /// <summary>GetRowId(): the object name's string id.</summary>
        public int RowId;
        /// <summary>m_spRow->m_gathering.m_nReceipeId.</summary>
        public int RecipeId;
        /// <summary>GetPos(), in MS2 units.</summary>
        public float X, Y, Z;
    }

    /// <summary>A homemade cube (CHomemadeCubeObject, ControlType 7 breeding or 8 farming) as the mark reads it.</summary>
    public sealed class Cube
    {
        /// <summary>GetId(): "objCode_cellKey", the map key in m_cubes.</summary>
        public string Id = "";
        /// <summary>GetItemId(): CStringTable(1, itemId) gives the cube's display name.</summary>
        public int ItemId;
        /// <summary>GetFunctionCubeData()->m_n100: the breeding/farming mastery recipe id.</summary>
        public int RecipeId;
        /// <summary>GetPosition(), in MS2 units.</summary>
        public float X, Y, Z;
        /// <summary>FUN_140e5cc00() (ForbidExceptOwner == 1) and FUN_140e5cbf0() (owner account id).</summary>
        public int ForbidExceptOwner;
        public long OwnerAccountId;
        /// <summary>m_nState (1 = cooling/used, FUN_141229080 returns 0).</summary>
        public int State;
    }

    /// <summary>EntityContext (:94, ctor @0x140e5c360): the clip and what was last sent to it.</summary>
    public sealed class Mark
    {
        public Node Node;
        public Cube Cube;
        public object Clip;
        public int Shown, Enabled;
        public string Prop = "", ObjName = "", Type = "", Status = "";
        public bool Visible;
        /// <summary>The stage point last sent with setPosition (NaN: none yet); an unchanged point is not sent again.</summary>
        public double X = double.NaN, Y = double.NaN;
    }

    /// <summary>The screen point of a point: the stage x and y of the projected point (before the pitch shift), and the shift
    /// (FUN_1412762d0); null when it is not in front of the camera.</summary>
    public readonly record struct Screen(float X, float Y, float Shift);

    public MasteryRecipeTable Table = MasteryRecipeTable.Empty;
    public MasteryData Data = new();
    /// <summary>The local player's position, null without a local player (GetLocalPlayer()).</summary>
    public Func<(float X, float Y, float Z)?> PlayerPosition = () => null;
    /// <summary>WorldService::FindProp(name), narrowed to a gathering object (the dynamic_cast); null when it is gone or not one.</summary>
    public Func<string, Node> FindNode = _ => null;
    /// <summary>CameraMgr::FUN_140af0700 over the point 200 over <paramref name="n"/>, then the movie scale (GetMovieScale) in stage units.</summary>
    public Func<Node, Screen?> Project = _ => null;
    /// <summary>FUN_141402b40: the node is not cooling down and its recipe is known with its quest.</summary>
    public Func<Node, bool> Usable = _ => true;
    /// <summary>FUN_1408a1360(player position, node position): the two are on the same level.</summary>
    public Func<Node, bool> SameLevel = _ => true;
    /// <summary>CMasteryManager::FUN_140b6d470(recipe) != 0: the craft precheck fails (the mastery is short).</summary>
    public Func<int, bool> Insufficient = _ => false;
    /// <summary>g_143ab3150: the times each recipe was gathered today (LimitState).</summary>
    public Func<IReadOnlyDictionary<int, int>> Gathered = () => NoneGathered;
    static readonly IReadOnlyDictionary<int, int> NoneGathered = new Dictionary<int, int>();
    /// <summary>True outside a home field or inside the local account's own home; false inside another player's home.
    /// Passed as myHome (1 vs 0) into LimitState to match server MasteryManager.GatherSuccessRate (homeField.OwnerId ==
    /// session.AccountId ? 1 : 0); original client CLua::CalcGatheringObjectgSuccessProp always passes 1.</summary>
    public Func<bool> IsMyHome = () => true;
    /// <summary>CStringTable::FUN_141811980(0xb, rowId): the object's name.</summary>
    public Func<int, string> ObjectName = _ => "";
    /// <summary>The Client::Constants GatheringObjectMarkOffsetX / Y (+0xddd0, +0xde28).</summary>
    public float OffsetX, OffsetY;
    /// <summary>The Client::Constants BreedingObjectMarkOffsetX / Y (+0xde80, +0xded8) for homemade cube marks.</summary>
    public float CubeOffsetX, CubeOffsetY;
    /// <summary>MasteryObjectInteractionDistance (+0xdfe0): the tooltip shows within it.</summary>
    public float TooltipDistance = 150f;
    /// <summary>GetFunctionCubeService()->FindCube(id), narrowed to CHomemadeCubeObject; null when gone.</summary>
    public Func<string, Cube> FindCube = _ => null;
    /// <summary>CameraMgr::FUN_140af0700 over the point 200 over a homemade cube.</summary>
    public Func<Cube, Screen?> ProjectCube = _ => null;
    /// <summary>CHomemadeCubeObject::FUN_141229080: usable when state != 1, not plot mode 1, and owner allowed.</summary>
    public Func<Cube, bool> CubeUsable;
    /// <summary>CubeMapInformationService::FUN_1410c35c0() != 0 (PlotMode == 1): skips UpdateCubeMarks.</summary>
    public Func<bool> HideCubeMarks = () => false;
    /// <summary>PC::GetCubeMode() != 0 (uimasteryobjectmark.cpp:336): hides cube marks and tooltips in build mode.</summary>
    public Func<bool> InCubeMode = () => false;
    /// <summary>PC::GetAccountId() (uimasteryobjectmark.cpp:327): local account id for ForbidExceptOwner check.</summary>
    public Func<long> LocalAccountId = () => 0;
    /// <summary>CStringTable::FUN_141811980(1, itemId): item name for UpdateCubeMarkTexts (:402).</summary>
    public Func<int, string> ItemName = _ => "";

    readonly Dictionary<string, Mark> nodes = new();   // m_nodes (the key is the object's name)
    readonly Dictionary<string, Mark> cubes = new();   // m_cubes (the key is the cube's id)
    readonly List<string> gone = new();

    /// <summary>The gathering node marks, by object name.</summary>
    public IReadOnlyDictionary<string, Mark> Nodes => nodes;
    /// <summary>The homemade cube marks, by cube id.</summary>
    public IReadOnlyDictionary<string, Mark> Cubes => cubes;
    /// <summary>The clips <c>create</c> made.</summary>
    public int Created { get; private set; }

    string Common(string key) => Model.Tables.Common(key) ?? "";

    /// <summary>AddNodeMark (@0x140e59bb0): with the movie up, create(name, x, y); a defined result is the clip, hidden at once.
    /// Without it the entry is empty until OnLoadComplete.</summary>
    public void AddNodeMark(Node n)
    {
        if (Host?.Entity == null) { nodes[n.Name] = new Mark { Node = n }; return; }
        var v = Host.Invoke(Host.Entity, "create", n.Name, (double)n.X, (double)n.Y);
        if (Rt.IsNullish(v)) return;
        Created++;
        Host.SetVisible(v, false);                  // pEntity->vfunc_3(0)
        nodes[n.Name] = new Mark { Node = n, Clip = v };
    }

    /// <summary>AddCubeMark (@0x140e59ea0, uimasteryobjectmark.cpp:151-174): creates a hidden mark clip for a homemade cube,
    /// or queues an empty entry until OnLoadComplete when the movie is not yet loaded.</summary>
    public void AddCubeMark(Cube c)
    {
        if (Host?.Entity == null) { cubes[c.Id] = new Mark { Cube = c }; return; }
        var v = Host.Invoke(Host.Entity, "create", c.Id, (double)c.X, (double)c.Y);
        if (Rt.IsNullish(v)) return;
        Created++;
        Host.SetVisible(v, false);
        cubes[c.Id] = new Mark { Cube = c, Clip = v };
    }

    /// <summary>OnLoadComplete (@0x140e5a210, :191-222): creates clips for pending node and homemade cube entries.</summary>
    public override void OnLoadComplete()
    {
        gone.Clear();
        foreach (var (name, m) in nodes) if (m.Clip == null) gone.Add(name);
        foreach (var name in gone)
        {
            if (FindNode(name) is { } n) AddNodeMark(n);
        }
        gone.Clear();
        foreach (var (id, m) in cubes) if (m.Clip == null) gone.Add(id);
        foreach (var id in gone)
        {
            if (FindCube(id) is { } c) AddCubeMark(c);
        }
        gone.Clear();
    }

    /// <summary>The unload (vfunc_3 @0x140e5a1c0): all node and cube marks are dropped.</summary>
    public void Clear() { nodes.Clear(); cubes.Clear(); }

    public override void Layout(double stageW, double stageH) { }

    /// <summary>RemoveMark (@0x140e5b450): with the movie up, remove(name) on the root and the entry dropped.</summary>
    public void RemoveMark(string name)
    {
        if (Host?.Entity == null) return;
        Host.Invoke(Host.Entity, "remove", name);
        nodes.Remove(name);
        cubes.Remove(name);
    }

    /// <summary>vfunc_15 (@0x140e5a560): runs FUN_140e5a600 (nodes) and UpdateCubeMarks (@0x140e5ac30) once per frame.</summary>
    public void Process()
    {
        if (Host?.Entity == null || PlayerPosition() is not { } player) return;
        gone.Clear();
        foreach (var (name, m) in nodes)
        {
            if (m.Clip == null) continue;
            if (FindNode(name) is not { } n) { gone.Add(name); continue; }
            m.Node = n;
            float dx = player.X - n.X, dy = player.Y - n.Y, dz = player.Z - n.Z;
            float dist = MathF.Sqrt(dx * dx + dy * dy + dz * dz);
            if (Project(n) is not { } s || dist > HideDistance)
            {
                SetVisible(m, false);                 // pEntity->vfunc_3(0), the tooltip state left as it is
                continue;
            }
            double x = s.X + OffsetX, y = s.Y + s.Shift + OffsetY;
            if (x != m.X || y != m.Y)
            {
                Host.Invoke(m.Clip, "setPosition", x, y);
                m.X = x; m.Y = y;
            }
            int show = dist < TooltipDistance && Usable(n) ? 1 : 0;
            if (!SameLevel(n)) show = 0;
            if (m.Shown != show)
            {
                Host.Invoke(m.Clip, "showTooltip", show != 0);
                m.Shown = show;
            }
            if (UpdateNodeMarkTexts(n, m)) SendMarkData(m);
            SetVisible(m, show != 0 || m.Enabled != 0);
        }
        foreach (var name in gone) RemoveMark(name);
        gone.Clear();
        UpdateCubeMarks(player);
    }

    /// <summary>UpdateCubeMarks (@0x140e5ac30, uimasteryobjectmark.cpp:302-373): homemade breeding/farming cube marks.</summary>
    void UpdateCubeMarks((float X, float Y, float Z) player)
    {
        if (cubes.Count == 0 || HideCubeMarks()) return;
        long myAccount = LocalAccountId();
        bool inBuild = InCubeMode();
        gone.Clear();
        foreach (var (id, m) in cubes)
        {
            if (m.Clip == null) continue;
            if (FindCube(id) is not { } c) { gone.Add(id); continue; }
            if (c.ForbidExceptOwner == 1 && c.OwnerAccountId != myAccount) { gone.Add(id); continue; }
            m.Cube = c;
            float dx = player.X - c.X, dy = player.Y - c.Y, dz = player.Z - c.Z;
            float dist = MathF.Sqrt(dx * dx + dy * dy + dz * dz);
            if (ProjectCube(c) is not { } s || dist > HideDistance || inBuild)
            {
                SetVisible(m, false);
                if (m.Shown != 0)
                {
                    Host.Invoke(m.Clip, "showTooltip", false);
                    m.Shown = 0;
                }
                continue;
            }
            double x = s.X + CubeOffsetX, y = s.Y + s.Shift + CubeOffsetY;
            if (x != m.X || y != m.Y)
            {
                Host.Invoke(m.Clip, "setPosition", x, y);
                m.X = x; m.Y = y;
            }
            bool usable = CubeUsable != null ? CubeUsable(c) : c.State != 1;
            int show = dist < TooltipDistance && usable && IsSameLevel(player.Z, c.Z) ? 1 : 0;
            if (m.Shown != show)
            {
                Host.Invoke(m.Clip, "showTooltip", show != 0);
                m.Shown = show;
            }
            if (UpdateCubeMarkTexts(c, m)) SendMarkData(m);
            SetVisible(m, show != 0 || m.Enabled != 0);
        }
        foreach (var id in gone) RemoveMark(id);
        gone.Clear();
    }

    /// <summary>UpdateCubeMarkTexts (@0x140e5b620, uimasteryobjectmark.cpp:399-409): recipe texts + item name (table 1).</summary>
    public bool UpdateCubeMarkTexts(Cube c, Mark m)
    {
        bool changed = UpdateRecipeMarkTexts(c.RecipeId, m);
        string name = ItemName(c.ItemId) ?? "";
        if (m.ObjName != name) { m.ObjName = name; changed = true; }
        return changed;
    }

    void SetVisible(Mark m, bool visible)
    {
        if (m.Visible == visible) return;
        Host.SetVisible(m.Clip, visible);
        m.Visible = visible;
    }

    /// <summary>UpdateNodeMarkTexts (@0x140e5b520): the recipe's texts, then the object's name.</summary>
    public bool UpdateNodeMarkTexts(Node n, Mark m)
    {
        bool changed = UpdateRecipeMarkTexts(n.RecipeId, m);
        string name = ObjectName(n.RowId) ?? "";
        if (m.ObjName != name) { m.ObjName = name; changed = true; }
        return changed;
    }

    /// <summary>The mastery type's movie class (:366-381): gathering 4, mining 3, breeding 5, farming 6.</summary>
    public static string TypeClass(int type) => type switch { 4 => "gathering", 3 => "mining", 5 => "breeding", 6 => "farming", _ => "" };

    /// <summary>UpdateRecipeMarkTexts (@0x140e5b720): false for a recipe the table lacks, else whether a text or the enabled flag changed.</summary>
    public bool UpdateRecipeMarkTexts(int recipeId, Mark m)
    {
        if (Table.Find(recipeId) is not { } r) return false;
        string type = "", prop = "", status = "";
        int enabled = 1;
        if (!Insufficient(recipeId))
        {
            bool myHome = IsMyHome();
            var counts = Data.SeparateOtherHomes ? Data.GatheringFor(r.Type, myHome) : Gathered();
            int limit = Table.LimitState(recipeId, counts, myHome);
            prop = limit switch
            {
                0 => Common("s_mastery_mark_success_prop_high"),
                1 => Common("s_mastery_mark_success_prop_normal"),
                3 => Common("s_mastery_mark_success_prop_zero"),
                2 => Common("s_mastery_mark_success_prop_low"),
                _ => "",
            };
            type = TypeClass(r.Type);
            // uimasteryobjectmark.cpp:454-463: WorldService::GetLocalPlayer() != 0 (PlayerPosition() is non-null in live fields)
            if (Model.HasLocalPlayer || PlayerPosition() != null)
            {
                uint level = Data.Get(r.Type);
                int factor = Table.Factor(recipeId, level);
                status = factor == 0 ? "disable" : Table.DifferentialName(recipeId, level);
                enabled = factor != 0 && limit != 3 ? 1 : 0;
            }
        }
        else
        {
            prop = Common("s_mastery_mark_success_prop_lack_mastery");
            status = "impossible";
            type = "lock";
            enabled = 0;
        }
        bool changed = false;
        if (m.Type != type) { m.Type = type; changed = true; }
        if (m.Prop != prop) { m.Prop = prop; changed = true; }
        if (m.Status != status) { m.Status = status; changed = true; }
        if (m.Enabled != enabled) { m.Enabled = enabled; changed = true; }
        return changed;
    }

    /// <summary>SendMarkData (@0x140e5bd80): setData({objName, prop, status, type}).</summary>
    void SendMarkData(Mark m) =>
        Host.Invoke(m.Clip, "setData", Host.Obj(("objName", m.ObjName), ("prop", m.Prop), ("status", m.Status), ("type", m.Type)));
}

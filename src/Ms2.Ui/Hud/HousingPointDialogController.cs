using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Quest;

namespace Ms2.Ui.Hud;

/// <summary>
/// UIUGCHousingPointDialog (uiugchousingpointdialog.cpp, UI 0x4f28, GetTypeName "UGCHousingPointDialog" @0x140fadc30): the housing
/// point window of the own home, a <see cref="HomeResizeDialogController"/> (its four resize buttons answered first) with the
/// housing grade and point panel, the bonus category list and the day's point reward. The game scene's open list opens it for
/// the house owner when the plot is in neither mode 3 nor mode 2 (uiservice.cpp:759-765, <see cref="OpensOnEntry"/>). Refreshed by the cube adds and removes (vfunc_34
/// @0x140fadf60, the item event flush), the server's 0x27 (RefreshInfo, scenestategame.cpp:10560-10590) and the resize answers
/// (vfunc_84).
/// </summary>
public class HousingPointDialogController : HomeResizeDialogController
{
    public new const int UiId = 0x4f28;
    /// <summary>The mastery dialog the leisure button toggles, its housing main tab and sub type (SetMainTab(2, 8)).</summary>
    public const int MasteryUiId = 0x4f1e, MasteryHousingTab = 2, MasteryHousingType = 8;
    /// <summary>FormatStringId ids: interiorTitle (with the grade), the npc and the portal place lines (count, limit).</summary>
    public const int TitleText = 0x6fe, NpcPlaceText = 0x701, PortalPlaceText = 0x702;
    /// <summary>CGuideManager::AddTrigger type 0x1b: arg 1 when the reward can be taken, 2 on the claim.</summary>
    public const int GuideTriggerType = 0x1b;

    /// <summary>uiservice.cpp:728 and :759-765: in the own house the open list takes the resize window 0x4f7e in plot mode 3, and
    /// this window only when not bTab2 (FUN_1410c3600(2): plot mode 2).</summary>
    public static bool OpensOnEntry(int plotMode) => plotMode != 3 && plotMode != 2;

    public override string Movie => "uiugchousingpointdialog";
    public override string TypeName => "UGCHousingPointDialog";

    /// <summary>DAT_143ab291c: the own housing grade.</summary>
    public Func<int> Grade = () => 0;
    /// <summary>DAT_143ab2930: the own housing exp.</summary>
    public Func<long> Exp = () => 0;
    /// <summary>FUN_1409301c0: today's reward is taken (IsNotRecentDayChange of the 0x27 time is false).</summary>
    public Func<bool> TakenToday = () => true;
    /// <summary>The house service's FUN_1410c35c0: the plot is in mode 1 (no reward then).</summary>
    public Func<bool> PlotModeOne = () => false;
    /// <summary>GetMasteryInteriorTable's grade and point rows.</summary>
    public Func<MasteryInteriorTable> Mastery = () => null;
    /// <summary>UGCCubeCategoryTable's interiors (GetBonusInteriors).</summary>
    public Func<CubeInteriorTable> Interiors = () => null;
    /// <summary>FUN_1410d5550: the placed cubes of a housing category (f3c8, counted per cube add / remove by FUN_1410d4cb0).</summary>
    public Func<int, int> CategoryCount = _ => 0;
    /// <summary>FUN_1410d27c0(account, mode): the own group's placed count and its limit; mode 1 maids, 2 triggers, 4 install npcs.</summary>
    public Func<int, (int Count, int Limit)> PlaceCount = _ => (0, 0);
    /// <summary>FUN_1418fd280: the house is the own account's.</summary>
    public Func<bool> OwnsHouse = () => false;
    /// <summary>IsInMyHome (@0x140faf060): the local pc is in cube (build) mode.</summary>
    public Func<bool> InCubeMode = () => false;
    /// <summary>CStringTable 0x32: a cube category's name.</summary>
    public Func<int, string> CategoryName = _ => "";
    /// <summary>GetStringCommonByKey of a narrow key (the reward's item description).</summary>
    public Func<string, string> TextByKey;
    /// <summary>The mastery dialog 0x4f1e is open.</summary>
    public Func<bool> MasteryOpen = () => false;
    /// <summary>SetMainTab(tab, type) on the mastery dialog, then OpenDialog(0x4f1e).</summary>
    public Action<int, int> OpenMastery = (_, _) => { };
    /// <summary>CloseDialog(0x4f1e).</summary>
    public Action CloseMastery = () => { };
    /// <summary>CGuideManager::AddTrigger(type, arg, 0).</summary>
    public Action<int, int> GuideTrigger = (_, _) => { };

    string Title(int id, params object[] args) => ClientFormat.Format(Common(id) ?? "", args);

    /// <summary>OnLoadComplete (@0x140fadea0): UIDialog's, the web guide button hidden, RefreshFoldButton, RefreshInfo, vfunc_84,
    /// RefreshList (then the item event listener, which the HUD's cube change hook stands for).</summary>
    protected override void AfterDialogLoad()
    {
        if (Host?.Entity != null) BindWebGuideButton("m_webGuideButton");   // FUN_1419260d0(name, 0)
        RefreshFoldButton();
        RefreshInfo();
        Refresh();
        RefreshList();
    }

    /// <summary>vfunc_34 (@0x140fadf60): the three refreshes after a cube was added or removed.</summary>
    public void OnCubesChanged()
    {
        RefreshInfo();
        Refresh();
        RefreshList();
    }

    /// <summary>vfunc_28 (@0x140fadfd0): UIHomeResizeDialog's four buttons first, then (_stricmp) OnRewardItem and
    /// OnOpenLeisureGroup, both answered.</summary>
    public override bool OnCallback(string name, object[] args)
    {
        if (base.OnCallback(name, args)) return true;
        switch (name.ToLowerInvariant())
        {
            case "onrewarditem": OnRewardItem(); return true;
            case "onopenleisuregroup":
                if (!MasteryOpen()) OpenMastery(MasteryHousingTab, MasteryHousingType);
                else CloseMastery();
                return true;
        }
        return false;
    }

    /// <summary>OnRewardItem (@0x140faefe0): while today's reward is not taken, RequestCube 0x28, then the guide trigger 0x1b 2.</summary>
    public void OnRewardItem()
    {
        if (TakenToday()) return;
        Send(new HousingRewardRequest());
        GuideTrigger(GuideTriggerType, 2);
    }

    /// <summary>FUN_1410d4fa0: the bonus point of every bonus category whose placed count reaches its bonus count.</summary>
    public long Point()
    {
        long sum = 0;
        if (Interiors() is not { } t) return 0;
        foreach (int cat in t.BonusCategories)
            if (t.Bonus(cat) is { } b && CategoryCount(cat) >= b.Count) sum += b.Point;
        return sum;
    }

    /// <summary>FUN_1410d50c0: the bonus point of every bonus category.</summary>
    public long MaxPoint()
    {
        long sum = 0;
        if (Interiors() is not { } t) return 0;
        foreach (int cat in t.BonusCategories)
            if (t.Bonus(cat) is { } b) sum += b.Point;
        return sum;
    }

    /// <summary>CanReceiveReward (@0x140faf0c0): not taken today, the plot not in mode 1 and a drop box for the points.</summary>
    public bool CanReceiveReward() => !TakenToday() && !PlotModeOne() && (Mastery()?.DropBox(Point()) ?? 0) > 0;

    /// <summary>RefreshFoldButton (@0x140fae0f0): for the own house only, m_fold selected while not in cube mode.</summary>
    public void RefreshFoldButton()
    {
        if (!OwnsHouse() || Host?.Entity == null) return;
        if (Host.Child("m_fold") is { } fold) Host.Set(fold, "selected", !InCubeMode());
    }

    /// <summary>The "buildInteriorInfo" members (RefreshInfo @0x140fae1d0): interiorMaxExp only with the next grade's row,
    /// iconPath / itemDesc only with a point reward.</summary>
    public List<(string Key, object Value)> InfoMembers()
    {
        bool receive = CanReceiveReward();
        int grade = (ushort)Grade();
        int next = (ushort)(grade + 1);
        long point = Point(), max = MaxPoint();
        var table = Mastery();
        bool master = (table?.MaxGrade ?? 0) < next;
        var m = new List<(string, object)>
        {
            ("interiorLevel", grade),
            ("interiorTitle", Title(TitleText, grade)),
            ("interiorExp", (double)Exp()),
            ("interiorPoint", (double)point),
            ("interiorMaxPoint", (double)max),
            ("interiorMaster", master),
            ("receiveItem", receive),
        };
        if (table?.Value(next) is uint need) m.Add(("interiorMaxExp", need));
        if (table?.Reward(point) is { } r)
        {
            m.Add(("iconPath", r.Icon));
            m.Add(("itemDesc", (TextByKey ?? CommonByKey)(r.Key) ?? ""));
        }
        return m;
    }

    /// <summary>RefreshInfo (@0x140fae1d0): "buildInteriorInfo", then the guide trigger 0x1b 1 when the reward can be taken.</summary>
    public void RefreshInfo()
    {
        if (Host?.Entity is not { } e) return;
        var m = InfoMembers();
        Host.Invoke(e, "buildInteriorInfo", Host.Obj(m.ToArray()));
        if (CanReceiveReward()) GuideTrigger(GuideTriggerType, 1);
    }

    /// <summary>The bonus rows (RefreshList @0x140fae5d0) in the CAtlMap's walk order: name (string table 0x32), count
    /// "%d/%d" of the placed and the needed, point "+%d", active once the count is reached.</summary>
    public List<(string Name, string Count, string Point, bool Active)> ListRows()
    {
        var rows = new List<(string, string, string, bool)>();
        if (Interiors() is not { } t) return rows;
        foreach (int cat in FieldMeta.AtlMapOrder(t.BonusCategories))
        {
            if (t.Bonus(cat) is not { } b) continue;
            uint count = (uint)CategoryCount(cat);
            rows.Add((CategoryName(cat) ?? "", $"{(int)count}/{(int)b.Count}", $"+{(int)b.Point}", count >= b.Count));
        }
        return rows;
    }

    /// <summary>RefreshList (@0x140fae5d0): needs a player; "buildInteriorList" with {interiorList: [...]}.</summary>
    public void RefreshList()
    {
        if (!HasPlayer() || Host?.Entity is not { } e) return;
        var list = ListRows().Select(r => (object)Host.Obj(("name", r.Name), ("count", r.Count), ("point", r.Point), ("active", r.Active))).ToList();
        Host.Invoke(e, "buildInteriorList", Host.Obj(("interiorList", list)));
    }

    /// <summary>
    /// FUN_1410d27c0's cube test by mode (cubemapinformationservice_3.cpp): 1 FUN_1408b5620 (a maid id and an enabled function
    /// cube of control type 4 or 0xb), 2 FUN_1408b5820 (FUN_140707660: an enabled function cube of UI function 1), 4 FUN_1408b5f70
    /// (an enabled function cube of control type 0xb). <paramref name="fc"/> is the install object's cube.
    /// </summary>
    public static bool PlaceKind(int mode, Items.ItemData data, ObjectData.FunctionCube fc)
    {
        if (data == null || fc is not { Enabled: true }) return false;
        return mode switch
        {
            1 => data.MaidId > 0 && (fc.ControlType == 4 || fc.ControlType == 0xb),
            2 => fc.UiFunction == 1,
            4 => fc.ControlType == 0xb,
            _ => false,
        };
    }

    /// <summary>FUN_1410d27c0's limit by mode from the group's row: 0 buildingCount, 1 maidCount, 2 triggerCount, 4 installNpcCount.</summary>
    public static int PlaceLimit(int mode, UgcMapTable.UgcGroup group) => group == null ? 0 : mode switch
    {
        0 => group.BuildingCount,
        1 => group.MaidCount,
        2 => group.TriggerCount,
        4 => group.InstallNpcCount,
        _ => 0,
    };

    /// <summary>vfunc_84's place text (@0x140fae9e0): the npc line 0x701, the portal line 0x702 and
    /// s_mainplayinfo_installnpc_count, each with its count and limit and a line break.</summary>
    public string PlaceText()
    {
        var (npc, npcLimit) = PlaceCount(1);
        var (portal, portalLimit) = PlaceCount(2);
        var (install, installLimit) = PlaceCount(4);
        return Title(NpcPlaceText, npc, npcLimit) + "\n" + Title(PortalPlaceText, portal, portalLimit) + "\n"
            + K("s_mainplayinfo_installnpc_count", install, installLimit) + "\n";
    }

    /// <summary>vfunc_84 (@0x140fae9e0): needs a player; UIHomeResizeDialog's members with the place text first.</summary>
    public override void Refresh()
    {
        if (!HasPlayer() || Host?.Entity is not { } e) return;
        bool shrink = FeatureEnabled(ShrinkFeature) && !Shutdown();
        Host.Invoke(e, "buildInteriorExtension", Host.Obj(
            ("place", PlaceText()),
            ("extensionArea", K("s_home_info_area", Area())),
            ("extensionHeight", K("s_home_info_height", Height())),
            ("shrinkEnable", shrink),
            ("extensionEnable", true)));
    }
}

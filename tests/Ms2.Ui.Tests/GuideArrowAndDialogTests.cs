using System.Numerics;
using Ms2.Avm2.Flash;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Guide;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// Guide dialog arrow kinds 7-12 (UIGuideEventArrowDialog::vfunc_2, uiguideeventarrow.cpp:582-587, :781-871),
/// UIDialog::vfunc_82 SubIndex (uidialog.cpp:914; Pet/Lapenshard/UgcImageUpload overrides),
/// CGuideActionOpenDialog (guideaction.cpp:377-392), UIDialog::vfunc_73 WorldService::HasTutorial lock gate
/// (uidialog.cpp:668; uilongtermattendgiftdialog.cpp:232), and pre-portal guide state flush
/// (MyPC::FUN_141529ae0 -> SendFunctionCube, mypc.cpp:2835, :3064-3075).
/// </summary>
[DataFixture]
public class GuideArrowAndDialogTests
{
    static readonly PerDataSet<PackSet> packsBySet = new();
    static readonly PerDataSet<MovieSource> srcBySet = new();
    static readonly PerDataSet<GameTables> tablesBySet = new();

    static UiHost LoadGuidePane(GuideEventController c)
    {
        var packs = packsBySet.Value ??= TestData.Packs(DataSets.Dir());
        var src = srcBySet.Value ??= TestData.Movies(packs);
        var tables = tablesBySet.Value ??= GameTables.Shared(packs, "en");
        var (rt, p) = src.Open(c.Movie, r => r.Budget = 20_000_000);
        p.StageW = 1920; p.StageH = 1080;
        var h = new UiHost(p, c, new UiModel(tables));
        Assert.That(h.Load(), Is.True, c.Movie + " load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 5; i++) p.Tick();
        return h;
    }

    sealed class FakeNode : GuideNode
    {
        public double X, Y, W;
        public bool Vis = true;
        public readonly Dictionary<string, FakeNode> Kids = new(StringComparer.Ordinal);
        public override bool Visible => Vis;
        public override bool Selected => false;
        public override (double X, double Y, double Z) Position => (X, Y, 0);
        public override double WidthCeil => Math.Ceiling(W);
        public override GuideNode Child(string name) => Kids.TryGetValue(name, out var c) ? c : null;
    }

    sealed class FakePortalHost : IPortalHost
    {
        public readonly List<string> Log = new();
        public bool HasPlayer => true;
        public bool InCubeMode => false;
        public bool IsRestricted(int kind) => false;
        public int FieldId => 2000001;
        public long ServerTime { get; set; } = 100;
        public FieldData Field(int id) => null;
        public bool IsShadowContinent(int continentCode) => false;
        public bool IsQuestRewarded(int questId) => false;
        public string QuestName(int questId) => "";
        public void Send(IOutPacket packet) => Log.Add("send:" + packet.GetType().Name);
        public void ShowCommonBox(int commonId, int type, string tag) => Log.Add($"box:0x{commonId:x}");
        public void ShowInputBox(int commonId, Action<int, string> answer) { }
        public void SystemNotice(string text) { }
        public void UpdateBoxError(int commonId) { }
        public void ShowTextBox(string text) { }
        public void OpenDungeonRoomDialog(int portalId) { }
        public void OpenDungeonRoomDialogWithMode(int portalId, int mode) { }
        public void OpenDungeonRoomDialogRoom(int portalId) { }
        public void CloseDungeonRoomDialog() { }
        public void BeforeFieldMove() => Log.Add("flush-guide");
    }

    sealed class StubController : UiController
    {
        public override string Movie => "stub";
        protected override string EntityMethod => "stub";
        public override string TypeName => "StubDialog";
        public int CustomSubIndex { get; set; } = -1;
        public override int GuideSubIndex => CustomSubIndex;
    }

    [Test]
    [GameData]
    public void DialogArrowKinds7To12ResolvePositionsAndApplyGates()
    {
        bool blocked = false;
        var msgRoot = new FakeNode { X = 10, Y = 20 };
        msgRoot.Kids["m_input"] = new FakeNode { X = 30, Y = 40, W = 100 };

        var c = new GuideEventController
        {
            ArrowBlocked = () => blocked,
            MinimapMarkerPos = (kind, param) => kind == 7 ? (120, 45) : (kind == 8 && param == 5 ? (150, 60) : null),
            HouseMarkPos = group => group == 9 ? (300, 200) : null,
            PartyCameraPos = () => (400, 120),
            MessengerFirstWindow = () => msgRoot,
            CubeTypeRowPos = typeId => typeId == 3 ? (500, 250) : null,
        };
        var h = LoadGuidePane(c);

        // Kind 7: minimapMyPc
        c.AddArrow(new GuideDialogArrow(7, new Vector3(5, -3, 0), 0, 0, 0, 0, "", -1, Array.Empty<string>(), Array.Empty<string>(), "minimapMyPc", 0));
        c.Process();
        Assert.That(c.ArrowPosition(7), Is.EqualTo((125d, 42d)));

        // Kind 8: minimapPortalID (matches param 5, null for unmatched param 99)
        c.AddArrow(new GuideDialogArrow(8, new Vector3(1, 2, 0), 0, 0, 0, 0, "", -1, Array.Empty<string>(), Array.Empty<string>(), "minimapPortalID", 5));
        c.AddArrow(new GuideDialogArrow(80, new Vector3(1, 2, 0), 0, 0, 0, 0, "", -1, Array.Empty<string>(), Array.Empty<string>(), "minimapPortalID", 99));
        c.Process();
        Assert.That(c.ArrowPosition(8), Is.EqualTo((151d, 62d)));
        Assert.That(c.ArrowPosition(80), Is.Null);

        // Kind 9: houseMark — gated by FUN_141274f80 (ArrowBlocked, uiguideeventarrow.cpp:821)
        c.AddArrow(new GuideDialogArrow(9, new Vector3(10, 20, 0), 0, 0, 0, 0, "", -1, Array.Empty<string>(), Array.Empty<string>(), "houseMark", 9));
        c.Process();
        Assert.That(c.ArrowPosition(9), Is.EqualTo((310d, 220d)));
        blocked = true;
        c.Process();
        Assert.That(c.ArrowPosition(9), Is.Null, "houseMark hides when FUN_141274f80 is non-zero");
        blocked = false;

        // Kind 10: partyCamera
        c.AddArrow(new GuideDialogArrow(10, new Vector3(-10, 5, 0), 0, 0, 0, 0, "", -1, Array.Empty<string>(), Array.Empty<string>(), "partyCamera", 0));
        c.Process();
        Assert.That(c.ArrowPosition(10), Is.EqualTo((390d, 125d)));

        // Kind 11: messenger — ElementPathPosition on GetFirstWindow (root + child + half width + offset)
        c.AddArrow(new GuideDialogArrow(11, new Vector3(2, 3, 0), 0, 0, 0, 0, "", -1, new[] { "m_input" }, Array.Empty<string>(), "messenger", 0));
        c.Process();
        Assert.That(c.ArrowPosition(11), Is.EqualTo((10d + 30d + 50d + 2d, 20d + 40d + 3d)));

        // Kind 12: cubeType — uses ChildIndex (m_48, uiguideeventarrow.cpp:868), returns null when -1
        c.AddArrow(new GuideDialogArrow(12, new Vector3(4, 6, 0), 0, 0, 0, 0, "", 3, Array.Empty<string>(), Array.Empty<string>(), "cubeType", 0));
        c.AddArrow(new GuideDialogArrow(120, new Vector3(4, 6, 0), 0, 0, 0, 0, "", -1, Array.Empty<string>(), Array.Empty<string>(), "cubeType", 0));
        c.Process();
        Assert.That(c.ArrowPosition(12), Is.EqualTo((504d, 256d)));
        Assert.That(c.ArrowPosition(120), Is.Null);
        Assert.That(h.RT.Errors, Is.Empty);
    }

    [Test]
    public void SubIndexMatchesUidialogVfunc82AndOpenCallsOnOpen()
    {
        // UIDialog::vfunc_82 (uidialog.cpp:914) returns -1 by default; overrides report their tab/kind
        var plain = new StubController();
        var gd = new GuideControllerDialog(plain);
        Assert.That(gd.SubIndex, Is.EqualTo(-1), "default UIDialog::vfunc_82 is -1, not 0");

        plain.CustomSubIndex = 2;
        Assert.That(gd.SubIndex, Is.EqualTo(2));

        int opens = 0;
        gd.OnOpen = () => opens++;
        gd.Open();
        Assert.That(opens, Is.EqualTo(1));

        // PetSystemDialog (uipetsystemdialog.cpp:203), LapenshardSystemDialog (uilapenshardsystemdialog.cpp:788),
        // UGCImageUploadDialog (uiugcimageuploaddialog.cpp:297)
        var pet = new PetSystemDialogController();
        Assert.That(pet.GuideSubIndex, Is.EqualTo(-1), "no active pet page -> -1");
        Assert.That(new PetInfoPage(pet).TabSubIndex, Is.EqualTo(0));
        Assert.That(new PetComposePage(pet).TabSubIndex, Is.EqualTo(1));
        Assert.That(new PetCollectPage(pet).TabSubIndex, Is.EqualTo(2));
        Assert.That(new PetRemakeOptionPage(pet).TabSubIndex, Is.EqualTo(3));
        Assert.That(new PetEvolutionPage(pet).TabSubIndex, Is.EqualTo(4));

        var lapen = new LapenshardSystemController();
        Assert.That(lapen.GuideSubIndex, Is.EqualTo(-1), "no active lapenshard page -> -1");
        Assert.That(new LapenshardUpgradeTabPage().TabSubIndex, Is.EqualTo(0));
        Assert.That(new LapenshardEquipTabPage().TabSubIndex, Is.EqualTo(1));

        var upload = new UgcImageUploadController(null);
        Assert.That(upload.GuideSubIndex, Is.EqualTo(0));
    }

    [Test]
    public void HasTutorialBlocksOnlyDialogsThatClearedM168()
    {
        // UIDialog::vfunc_73 (uidialog.cpp:668): m_168 defaults true; only UILongTermAttendGiftDialog clears it (:232)
        Assert.That(GuideManager.AllowsInTutorial("InventoryDialog"), Is.True);
        Assert.That(GuideManager.AllowsInTutorial("LongTermAttendGiftDialog"), Is.False);
        Assert.That(GuideManager.RefusesDialogOpen("InventoryDialog", hasTutorial: true), Is.False);
        Assert.That(GuideManager.RefusesDialogOpen("LongTermAttendGiftDialog", hasTutorial: false), Is.False);
        Assert.That(GuideManager.RefusesDialogOpen("LongTermAttendGiftDialog", hasTutorial: true), Is.True);
    }

    [Test]
    public void PortalMoveFlushesGuideStatesBeforeRequestMoveFieldAndSkipsWhenLocked()
    {
        // MyPC::FUN_141529ae0 (mypc.cpp:3064-3078) -> SendFunctionCube (:2835) before RequestMoveField modes 0, 2, 3-5
        var host = new FakePortalHost();
        var action = new PortalAction(host);

        action.SendMode0(2000002, 1, 0, 0, "", "");
        Assert.That(host.Log, Is.EqualTo(new[] { "flush-guide", "send:RequestMoveFieldPortal" }));

        host.Log.Clear();
        action.SendMode2(0, 0, 0, 42, "");
        Assert.That(host.Log, Is.EqualTo(new[] { "flush-guide", "send:RequestMoveFieldHome" }));

        host.Log.Clear();
        Assert.That(action.SendMoveFieldHomeMode(3), Is.True);
        Assert.That(host.Log, Is.EqualTo(new[] { "flush-guide", "send:RequestMoveFieldMode" }));

        // Locked portal shows 0xb0c and does NOT flush guide states or send RequestMoveField
        host.Log.Clear();
        var l = action.Locks.GetOrAdd(host.FieldId, 0, 0, 0);
        l.Tries = 5;
        l.Until = host.ServerTime + 60;
        action.SendMode0(2000002, 1, 0, 0, "", "");
        Assert.That(host.Log, Is.EqualTo(new[] { "box:0xb0c" }));
    }

    /// <summary>A host that builds a dialog when it is first opened: a closed one has no object, the lookup answers null.</summary>
    sealed class LazyDialogWorld : GuideWorld
    {
        public GuideDialog Found;
        public readonly List<string> OpenedByName = new();
        public override GuideDialog FindDialog(string name) => Found;
        protected override void OpenClosedDialog(string name) => OpenedByName.Add(name);
    }

    sealed class StubDialog(bool open) : GuideDialog
    {
        public int Opens;
        public override bool Hidden => !open;
        public override void Open() => Opens++;
    }

    /// <summary>CGuideActionOpenDialog::vfunc_3 (@0x141383070, guideaction.cpp:385-390): the named dialog opens unless it is open.
    /// A host with lazily built dialogs finds nothing for a closed one, and that case must still reach the host.</summary>
    [Test]
    public void OpenDialogByNameOpensAClosedDialogTheHostBuildsOnDemandAndLeavesAnOpenOneAlone()
    {
        var w = new LazyDialogWorld();
        var g = new GuideManager(w);
        var action = new OpenDialogAction { DialogName = "KeySettingSelectDialog" };

        action.Start(g);                                    // not built yet: the lookup finds nothing
        Assert.That(w.OpenedByName, Is.EqualTo(new[] { "KeySettingSelectDialog" }), "a closed dialog the lookup does not find is opened by name");

        w.Found = GuideDialogLookup.Resolve("KeySettingSelectDialog", _ => null);   // what the HUD's lookup answers: the closed stand-in
        Assert.That(w.Found, Is.InstanceOf<GuideClosedDialog>());
        action.Start(g);
        Assert.That(w.OpenedByName.Count, Is.EqualTo(2), "the closed stand-in has no movie to open, so the host opens it by name");
        w.OpenedByName.RemoveAt(1);

        var closed = new StubDialog(false);
        w.Found = closed;
        action.Start(g);                                    // built and hidden: opened through the object
        Assert.That((closed.Opens, w.OpenedByName.Count), Is.EqualTo((1, 1)));

        var open = new StubDialog(true);
        w.Found = open;
        action.Start(g);                                    // open already: untouched
        Assert.That((open.Opens, w.OpenedByName.Count), Is.EqualTo((0, 1)));

        new OpenDialogAction { DialogName = "" }.Start(g);  // no id and no name: nothing
        Assert.That(w.OpenedByName.Count, Is.EqualTo(1));
    }

    [Test]
    [GameData]
    public void GuideTableSweepRecognizesEveryCustomArrowKindAndLogsOpenDialogAndSubIndex()
    {
        var packs = packsBySet.Value ??= TestData.Packs(DataSets.Dir());
        var mgr = new GuideManager(new GuideWorld());
        mgr.Load(GuideTable.Load(packs));
        var customKinds = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var openDialogs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var subIndexDialogs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void WalkActions(IEnumerable<GuideAction> actions)
        {
            foreach (var a in actions)
            {
                if (a is UiArrowDialogAction arr && !string.IsNullOrEmpty(arr.CustomPosType))
                {
                    int k = GuideEventController.ArrowKindOf(arr.CustomPosType);
                    Assert.That(k, Is.InRange(1, 12), $"unrecognized customPosType '{arr.CustomPosType}'");
                    customKinds[arr.CustomPosType] = customKinds.GetValueOrDefault(arr.CustomPosType) + 1;
                }
                else if (a is OpenDialogAction od)
                    openDialogs.Add(od.DialogId != 0 ? $"0x{od.DialogId:x}" : od.DialogName);
                else if (a is ConditionActionAction ca)
                {
                    WalkActions(ca.Actions);
                    WalkConditions(ca.Conditions);
                }
            }
        }
        void WalkConditions(IEnumerable<GuideCondition> conds)
        {
            foreach (var c in conds)
                if (c is DialogCondition dc && dc.SubIndex >= 0)
                    subIndexDialogs.Add($"{dc.DialogName}:{dc.SubIndex}");
        }

        int count = 0;
        foreach (var e in mgr.Entities)
        {
            count++;
            WalkConditions(e.TriggerConditions);
            WalkConditions(e.OpenConditions);
            WalkConditions(e.CloseConditions);
            WalkConditions(e.CancelConditions);
            WalkActions(e.Actions);
        }

        TestContext.WriteLine($"GuideTable ({DataSets.Var}): {count} entities");
        TestContext.WriteLine($"  customPosTypes: {string.Join(", ", customKinds.OrderBy(kv => kv.Key).Select(kv => $"{kv.Key}={kv.Value}"))}");
        TestContext.WriteLine($"  OpenDialog targets: {string.Join(", ", openDialogs.OrderBy(x => x))}");
        // the whole list: every dialog the OpenDialog actions name must be one the HUD can open (GuideDialogNames, the table its
        // by-id and by-name opening reads); a name or id missing there is a guide that would open nothing
        var unopenable = openDialogs.Where(t => t.StartsWith("0x", StringComparison.Ordinal)
            ? !GuideDialogNames.ById.ContainsKey(Convert.ToInt32(t, 16)) : !GuideDialogNames.IdByName.ContainsKey(t)).ToList();
        TestContext.WriteLine($"  OpenDialog targets: {openDialogs.Count}, openable {openDialogs.Count - unopenable.Count}, not openable: {string.Join(", ", unopenable)}");
        Assert.That(unopenable, Is.Empty, "OpenDialog targets the HUD has no id for");
        TestContext.WriteLine($"  DialogCondition subIndex: {string.Join(", ", subIndexDialogs.OrderBy(x => x))}");
        Assert.That(count, Is.GreaterThan(0));
    }
}

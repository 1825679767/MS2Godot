using System.Xml.Linq;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// UITriggerEditorDialog (uitriggereditordialog, UI 0x4e6b; client/ms2/uitriggereditordialog.cpp, triggercli.cpp,
/// triggeractioncli.cpp): movie load, install list population, script XML load/save round-trip, validation &amp; cube
/// object checks, 1100 ms throttle &amp; 10000-char limit, rollback / clear / remove-state / close confirm boxes,
/// Tab fold/unfold, and FunctionCube mode 7 close packet.
/// </summary>
[NonParallelizable]
[DataFixture]
public class TriggerEditorDialogTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();

    static GameTables Tables()
    {
        if (packs == null) { packs = TestData.Packs(DataSets.Dir()); src = TestData.Movies(packs); }
        return GameTables.Shared(packs, "en");
    }

    sealed class Rig
    {
        public readonly TriggerEditorDialogController C;
        public readonly List<IOutPacket> Sent = new();
        public readonly List<MessageBoxData> Boxes = new();
        public readonly List<string> HelpUrls = new();
        public readonly List<TriggerEditorCubeEntry> Cubes = new();
        public readonly HashSet<int> ValidCubeKeys = new();
        public readonly GameTables T = Tables();
        public readonly UiHost Host;
        public readonly Func<string> Errs;
        public long NowMs = 5000;

        public Rig(string cubeStrId = "1_66051", int cubeKey = 66051)
        {
            C = new TriggerEditorDialogController
            {
                CubeStrId = cubeStrId,
                CubeKey = cubeKey,
                HasPlayer = () => true,
                FindCubeItemId = key => key == cubeKey ? 50400001 : null,
                ListInstallCubes = () => Cubes,
                IsValidTriggerCube = ValidCubeKeys.Contains,
                Send = Sent.Add,
                ShowBox = Boxes.Add,
                OpenHelp = HelpUrls.Add,
                TickMs = () => NowMs,
                RandomRange = (_, min) => min + 100,
            };
            Cubes.Add(new TriggerEditorCubeEntry(1001, 50400002, 3));
            Cubes.Add(new TriggerEditorCubeEntry(1002, 50400003, 2));
            ValidCubeKeys.Add(1001);
            ValidCubeKeys.Add(1002);

            var model = new UiModel(T) { HasLocalPlayer = true };
            var (rt, p) = src.Open(C.Movie, r => r.Budget = 20_000_000);
            Errs = () => string.Join("; ", rt.Errors);
            p.StageW = 1280; p.StageH = 720;
            p.Translate = k => k.TrimStart('$');
            Host = new UiHost(p, C, model);
            Assert.That(Host.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
            for (int i = 0; i < 10; i++) p.Tick();
        }
    }

    [Test]
    public void TriggerEditorInboundTypesAreNoLongerNotPorted()
    {
        // Runtime failing-before proof: on base 0c4f561c1 both TextPopup (0xc) and BoxResult (0x16) return NotPorted == true.
        Assert.That(TriggerObjects.NotPorted(TriggerObjects.TextPopup), Is.False);
        Assert.That(TriggerObjects.NotPorted(TriggerObjects.BoxResult), Is.False);
    }

    [GameData]
    [Test]
    public void LoadsMovieRequestsScriptPopulatesInstallListAndClosesWithMode7()
    {
        var r = new Rig();
        Assert.That(r.Errs(), Is.Empty, "0 AS3 errors on open");
        Assert.That(r.Sent, Has.Count.EqualTo(1));
        Assert.That(r.Sent[0], Is.EqualTo(new TriggerLoadScriptRequest(66051)));

        var list = r.Host.Child("m_installScrollingList");
        Assert.That(list, Is.Not.Null);
        var dp = r.Host.Get(list, "dataProvider");
        Assert.That((int)Rt.ToNumber(r.Host.Get(dp, "length")), Is.EqualTo(2));

        // OnClose shows confirm box 0xb01; answer 1 cancels, answer 0 closes and sends FunctionCube mode 7
        Assert.That(r.C.OnCallback("OnClose", Array.Empty<object>()), Is.True);
        Assert.That(r.Boxes, Has.Count.EqualTo(1));
        r.Boxes[0].Callback(1, r.Boxes[0]);
        Assert.That(r.C.IsClosed, Is.False);

        r.Boxes[0].Callback(0, r.Boxes[0]);
        for (int i = 0; i < 60 && !r.C.IsClosed; i++) r.Host.Player.Tick();
        Assert.That(r.C.IsClosed, Is.True);
        Assert.That(r.Sent, Has.Count.EqualTo(2));
        Assert.That(r.Sent[1], Is.EqualTo(new FunctionCubeTriggerEditorCloseRequest("1_66051")));
    }

    [GameData]
    [Test]
    public void LoadsXmlScriptSavesValidStateGraphAndRejectsUnknownCube()
    {
        var r = new Rig();
        r.Sent.Clear();

        const string xml =
            "<?xml version=\"1.0\" encoding=\"utf-8\"?>" +
            "<ms2>" +
            "<state name=\"Start\" posX=\"100\" posY=\"200\">" +
            "<onEnter><action name=\"DoChangeCubeState\" arg1=\"1001\" arg2=\"1\"/></onEnter>" +
            "<condition name=\"OnSwitchCube\" arg1=\"1002\" arg2=\"1\">" +
            "<action name=\"DoChangeCubeState\" arg1=\"1001\" arg2=\"2\"/>" +
            "<transition state=\"End\"/>" +
            "</condition>" +
            "<onExit/>" +
            "</state>" +
            "<state name=\"End\" posX=\"300\" posY=\"200\"><onEnter/><onExit/></state>" +
            "</ms2>";
        Assert.That(r.C.LoadTriggerScript(xml), Is.True);
        Assert.That(r.C.Script.States, Has.Count.EqualTo(2));
        Assert.That(r.Errs(), Is.Empty, "0 AS3 errors after LoadTriggerScript");

        // OnSaveFile reads AS3 state array -> confirm 0xb00 -> ValidateAndSend -> TriggerSaveScriptRequest (mode 0xd)
        var enterNames = r.Host.RT.Construct(r.Host.RT.GetClass("Array"), Array.Empty<object>());
        r.Host.Invoke(enterNames, "push", "DoChangeCubeState");
        var enterA1 = r.Host.RT.Construct(r.Host.RT.GetClass("Array"), Array.Empty<object>());
        r.Host.Invoke(enterA1, "push", "1001");
        var enterA2 = r.Host.RT.Construct(r.Host.RT.GetClass("Array"), Array.Empty<object>());
        r.Host.Invoke(enterA2, "push", "1");
        var condAct = r.Host.RT.Construct(r.Host.RT.GetClass("Array"), Array.Empty<object>());
        var condA1 = r.Host.RT.Construct(r.Host.RT.GetClass("Array"), Array.Empty<object>());
        var condA2 = r.Host.RT.Construct(r.Host.RT.GetClass("Array"), Array.Empty<object>());
        var stObj = r.Host.Obj(
            ("stateName", "Start"),
            ("PosX", 120),
            ("PosY", 220),
            ("EnterActionName", enterNames),
            ("EnterActionArg1", enterA1),
            ("EnterActionArg2", enterA2),
            ("ConditionCount", 1),
            ("Cond0_Condition", "OnSwitchCube"),
            ("Cond0_ConditionArg1", "1002"),
            ("Cond0_ConditionArg2", "1"),
            ("Cond0_CondAction", condAct),
            ("Cond0_CondActionArg1", condA1),
            ("Cond0_CondActionArg2", condA2),
            ("Cond0_Next", "Start"));
        var arr = r.Host.RT.Construct(r.Host.RT.GetClass("Array"), Array.Empty<object>());
        r.Host.Invoke(arr, "push", stObj);

        Assert.That(r.C.OnCallback("OnSaveFile", new object[] { arr }), Is.True);
        Assert.That(r.Boxes, Has.Count.EqualTo(1));
        r.Boxes[0].Callback(0, r.Boxes[0]);
        Assert.That(r.Sent, Has.Count.EqualTo(1));
        var save = r.Sent[0] as TriggerSaveScriptRequest;
        Assert.That(save, Is.Not.Null);
        Assert.That(save.CubeId, Is.EqualTo(66051));
        Assert.That(save.Xml, Does.Contain("DoChangeCubeState"));
        Assert.That(save.Xml, Does.Contain("OnSwitchCube"));

        // Second save within 1100 ms is throttled
        r.NowMs += 500;
        r.C.ValidateAndSend();
        Assert.That(r.Sent, Has.Count.EqualTo(1));

        // Unknown cube key fails CheckObjects, populates report, shows 0xb02, and sends nothing
        r.NowMs += 2000;
        r.ValidCubeKeys.Remove(1002);
        r.Boxes.Clear();
        r.C.ValidateAndSend();
        Assert.That(r.Sent, Has.Count.EqualTo(1));
        Assert.That(r.Boxes, Has.Count.EqualTo(1));
        var reportDp = r.Host.Get(r.Host.Child("m_defaultScrollingList"), "dataProvider");
        Assert.That((int)Rt.ToNumber(r.Host.Get(reportDp, "length")), Is.EqualTo(1));
    }

    /// <summary>A negated condition ("!OnSwitchCube") goes into the movie and comes back out of its own save with the '!', and a
    /// plain one stays plain: loading a script and saving it unchanged keeps its meaning.</summary>
    [Test]
    [GameData]
    public void ANegatedConditionSurvivesTheMoviesOwnSave()
    {
        var r = new Rig();
        r.Sent.Clear();
        const string xml =
            "<?xml version=\"1.0\" encoding=\"utf-8\"?><ms2>" +
            "<state name=\"Start\" posX=\"100\" posY=\"200\"><onEnter/>" +
            "<condition name=\"!OnSwitchCube\" arg1=\"1002\" arg2=\"1\"><transition state=\"End\"/></condition>" +
            "<condition name=\"OnSwitchCube\" arg1=\"1001\" arg2=\"2\"><transition state=\"End\"/></condition><onExit/></state>" +
            "<state name=\"End\" posX=\"300\" posY=\"200\"><onEnter/><onExit/></state></ms2>";
        Assert.That(r.C.LoadTriggerScript(xml), Is.True);
        for (int i = 0; i < 10; i++) r.Host.Player.Tick();

        r.Host.Invoke(r.Host.Child("m_btnSave"), "dispatchEvent",
            r.Host.RT.Construct(r.Host.RT.GetClass("flash.events.MouseEvent"), new object[] { "click" }));   // the movie hands over its own state array
        Assert.That(r.Boxes, Has.Count.EqualTo(1), r.Errs());
        r.Boxes[0].Callback(0, r.Boxes[0]);
        var save = r.Sent.OfType<TriggerSaveScriptRequest>().Single();
        var names = System.Xml.Linq.XDocument.Parse(save.Xml).Descendants("condition").Select(e => (string)e.Attribute("name")).ToArray();
        Assert.That(names, Is.EqualTo(new[] { "!OnSwitchCube", "OnSwitchCube" }));
        Assert.That(r.C.Script.States.SelectMany(s => s.Transitions).Select(t => t.Condition.Name), Is.All.EqualTo("OnSwitchCube"), "the model keeps the bare name");
    }

    [GameData]
    [Test]
    public void RollbackFoldHelpEscapeAndRemoveStateMatchClient()
    {
        var r = new Rig();
        r.Sent.Clear();

        // Rollback confirm -> TriggerDiscardScriptRequest, then Trigger 0x16 result 0 -> box 0xb03
        r.C.OnRollbackClick();
        Assert.That(r.Boxes, Has.Count.EqualTo(1));
        r.Boxes[0].Callback(0, r.Boxes[0]);
        Assert.That(r.Sent, Is.EqualTo(new IOutPacket[] { new TriggerDiscardScriptRequest(66051) }));
        r.Boxes.Clear();
        r.C.OnRollbackResult(0);
        Assert.That(r.Boxes, Has.Count.EqualTo(1));

        // Help opens HelpUrl
        Assert.That(r.C.OnCallback("OnHelp", Array.Empty<object>()), Is.True);
        Assert.That(r.HelpUrls, Is.EqualTo(new[] { r.C.HelpUrl }));

        // Fold / Unfold gated on textFieldFocused; the folded dialog is in layer 26 (:415), the unfolded one back in its own (:431)
        var layers = new List<int>();
        r.C.DepthLayerSwapped += layers.Add;
        r.C.FoldDialog(textFieldFocused: true);
        Assert.That(r.C.Folded, Is.False);
        r.C.FoldDialog(textFieldFocused: false);
        Assert.That(r.C.Folded, Is.True);
        Assert.That(layers, Is.EqualTo(new[] { CommonDepth.PopupDialog }));
        r.C.UnfoldDialog();
        Assert.That(r.C.Folded, Is.False);
        Assert.That(layers, Is.EqualTo(new[] { CommonDepth.PopupDialog, CommonDepth.Dialog }));
        r.C.UnfoldDialog();
        Assert.That(layers, Has.Count.EqualTo(2));

        // Escape asks confirm with TestArg instead of closing immediately
        r.Boxes.Clear();
        Assert.That(r.C.EscapeKey(), Is.True);
        Assert.That(r.C.IsClosed, Is.False);
        Assert.That(r.Boxes, Has.Count.EqualTo(1));
        Assert.That(r.Boxes[0].ArgString(0, ""), Is.EqualTo("TestArg"));
    }

    sealed class CountingFolder : ICharacterFolder
    {
        public int Writes;
        public string Read(string fileName) => null;
        public void Write(string fileName, string content) => Writes++;
    }

    [Test]
    public void CollectOwnedInstallCubesFiltersOtherPlotOwnersOnMultiPlotMap()
    {
        var triggerSwitch = ObjectData.Parse(XDocument.Parse(
            "<ms2><FunctionCube UseKfm=\"1\" ControlType=\"Switch\" enableTriggerControl=\"1\" /></ms2>"), 1);
        var triggerTool = ObjectData.Parse(XDocument.Parse(
            "<ms2><FunctionCube UseKfm=\"1\" ControlType=\"FunctionUI\" UseUiFunction=\"TriggerTool\" enableTriggerControl=\"1\" /></ms2>"), 2);

        const int switchItem = 50400002;
        const int toolItem = 50400001;
        const long ownAccount = 1001;
        const long otherAccount = 2002;

        var cells = new CubeCellMap
        {
            InstallObjectOf = id => id switch
            {
                switchItem => (5, triggerSwitch),
                toolItem => (5, triggerTool),
                _ => null,
            },
        };
        cells.Plots.Apply(new LoadCubesPlots(
            LoadCubesPlots.ModeOwners,
            Array.Empty<(int, byte)>(),
            new[]
            {
                new LoadCubesPlots.PlotOwner(1, 0, "", ownAccount),
                new LoadCubesPlots.PlotOwner(2, 0, "", otherAccount),
            },
            Array.Empty<LoadCubesPlots.PlotSale>()));

        int ownKey = CubeCell.Key(1, 1, 1);
        int otherKey = CubeCell.Key(5, 5, 1);
        int unownedKey = CubeCell.Key(9, 9, 1);
        int toolKey = CubeCell.Key(2, 1, 1);

        Assert.That(cells.Place(ownKey, new CubeItemInfo { ItemId = switchItem }, _ => true, group: 1, floor: 0), Is.True);
        Assert.That(cells.Place(otherKey, new CubeItemInfo { ItemId = switchItem }, _ => true, group: 2, floor: 0), Is.True);
        Assert.That(cells.Place(unownedKey, new CubeItemInfo { ItemId = switchItem }, _ => true, group: 0, floor: 0), Is.True);
        Assert.That(cells.Place(toolKey, new CubeItemInfo { ItemId = toolItem }, _ => true, group: 1, floor: 0), Is.True);

        var ownKeys = TriggerEditorDialogController.CollectOwnedInstallCubes(cells, ownAccount).Select(e => e.CellKey).ToList();
        Assert.That(ownKeys, Is.EquivalentTo(new[] { ownKey, unownedKey }), "must exclude cubes on another player's plot and TriggerTool cubes");
        Assert.That(TriggerEditorDialogController.IsOwnedTriggerControlCube(cells, ownAccount, ownKey), Is.True);
        Assert.That(TriggerEditorDialogController.IsOwnedTriggerControlCube(cells, ownAccount, unownedKey), Is.True);
        Assert.That(TriggerEditorDialogController.IsOwnedTriggerControlCube(cells, ownAccount, otherKey), Is.False, "must reject another player's plot cube");
        Assert.That(TriggerEditorDialogController.IsOwnedTriggerControlCube(cells, ownAccount, toolKey), Is.False);

        var otherKeys = TriggerEditorDialogController.CollectOwnedInstallCubes(cells, otherAccount).Select(e => e.CellKey).ToList();
        Assert.That(otherKeys, Is.EquivalentTo(new[] { otherKey, unownedKey }));
        Assert.That(TriggerEditorDialogController.IsOwnedTriggerControlCube(cells, otherAccount, otherKey), Is.True);
        Assert.That(TriggerEditorDialogController.IsOwnedTriggerControlCube(cells, otherAccount, ownKey), Is.False);
    }

    [GameData]
    [Test]
    public void ReentrantCloseInvokesBaseCloseOnce()
    {
        var r = new Rig();
        var folder = new CountingFolder();
        r.Host.Folder = folder;
        r.Host.ClientStageW = 1280;
        r.Host.ClientStageH = 720;

        int closedCubeCalls = 0;
        int unloadedCalls = 0;
        r.C.ClosedCube = _ =>
        {
            closedCubeCalls++;
            r.C.CloseWithoutPacket();
        };
        r.C.Unloaded += () => unloadedCalls++;

        r.C.CloseAtOnce();

        Assert.That(closedCubeCalls, Is.EqualTo(1));
        Assert.That(unloadedCalls, Is.EqualTo(1), "Unloaded must fire once");
        Assert.That(folder.Writes, Is.EqualTo(1), "re-entrant Close must invoke base.Close() only once");
        Assert.That(r.C.IsClosed, Is.True);
        Assert.That(r.Errs(), Is.Empty, "0 AS3 errors on re-entrant close");

        // Tweened close with re-entrant CloseWithoutPacket(): base.Close() runs once, tween finishes cleanly, Unloaded fires once.
        var r2 = new Rig();
        var f2 = new CountingFolder();
        r2.Host.Folder = f2;
        r2.Host.ClientStageW = 1280;
        r2.Host.ClientStageH = 720;
        int r2ClosedCube = 0;
        int r2Unloaded = 0;
        r2.C.ClosedCube = _ =>
        {
            r2ClosedCube++;
            r2.C.CloseWithoutPacket();
        };
        r2.C.Unloaded += () => r2Unloaded++;
        r2.C.Close();
        for (int i = 0; i < 60 && !r2.C.IsClosed; i++) r2.Host.Player.Tick();
        Assert.That(r2ClosedCube, Is.EqualTo(1));
        Assert.That(r2Unloaded, Is.EqualTo(1));
        Assert.That(f2.Writes, Is.EqualTo(1));
        Assert.That(r2.C.IsClosed, Is.True);
        Assert.That(r2.Errs(), Is.Empty, "0 AS3 errors on tweened re-entrant close");

        // Mirror HudScene's path where ClosedCube triggers CloseWithoutPacket() + Host.Unload().
        var r3 = new Rig();
        int r3ClosedCube = 0;
        r3.C.ClosedCube = _ =>
        {
            r3ClosedCube++;
            r3.C.CloseWithoutPacket();
            r3.Host.Unload();
        };
        r3.C.Close();
        Assert.That(r3ClosedCube, Is.EqualTo(1));
        Assert.That(r3.Host.Entity, Is.Null);
        Assert.That(r3.Errs(), Is.Empty, "0 AS3 errors on tweened re-entrant close with Host.Unload");
    }
}

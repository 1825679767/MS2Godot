using System.Numerics;
using System.Xml.Linq;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2Godot.Tests;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// Behaviour and 0-byte per-frame allocation tests for Item 5:
/// CHomePrivilege portal check (UgcMapTable privilegePortal + PortalAction box 0x656),
/// build-mode palette hot keys (Space and its buy box, W/S/!MouseHasMode),
/// and AnimatedFunctionCubeTracker (KFM function cubes excluding FittingDoll/InstallNPC, 0 B/frame Tick).
/// </summary>
[DataFixture]
public class HousingFunctionCubesTests
{
    static readonly PerDataSet<PackSet> packsBySet = new();

    static PackSet Packs() => packsBySet.Value ??= TestData.Packs(DataSets.Dir());

    static IEnumerable<TestCaseData> Sets()
    {
        yield return DataSets.Name != "gms2" ? new TestCaseData("restore").SetName("Restore") : new TestCaseData("gms2").SetName("Gms2");
    }

    sealed class FakePortalHost : IPortalHost
    {
        public bool HasPlayer => true;
        public bool InCubeMode => false;
        public bool IsRestricted(int kind) => false;
        public int FieldId => 61000001;
        public long ServerTime => 5000;
        public bool PortalPrivilege { get; set; } = true;
        public bool HasHomePortalPrivilege(int portalId) => PortalPrivilege;
        public FieldData Field(int id) => new FieldData { Id = id };
        public bool IsShadowContinent(int code) => false;
        public bool IsQuestRewarded(int questId) => false;
        public string QuestName(int questId) => "";
        public readonly List<IOutPacket> Sent = new();
        public void Send(IOutPacket packet) => Sent.Add(packet);
        public readonly List<(int Id, int Type, string Tag)> Boxes = new();
        public void ShowCommonBox(int id, int type, string tag) => Boxes.Add((id, type, tag));
        public void ShowInputBox(int id, Action<int, string> answer) { }
        public void SystemNotice(string text) { }
        public void UpdateBoxError(int id) { }
        public void ShowTextBox(string text) { }
        public void StillOpen(string what) { }
        public void OpenDungeonRoomDialog(int portalId) { }
        public void OpenDungeonRoomDialogWithMode(int portalId, int mode) { }
        public void OpenDungeonRoomDialogRoom(int portalId) { }
        public void CloseDungeonRoomDialog() { }
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void UgcMapTableLoadsPrivilegePortalAndPortalActionEnforcesBox0x656(string set)
    {
        var packs = Packs();
        var table = new UgcMapTable(packs);
        var ugcEntry = packs.List("Xml").First(e => e.StartsWith("ugcmap/", StringComparison.Ordinal) && e.EndsWith(".xml", StringComparison.Ordinal));
        int realMapId = int.Parse(System.IO.Path.GetFileNameWithoutExtension(ugcEntry), System.Globalization.CultureInfo.InvariantCulture);
        Assert.That(table.HasMap(realMapId), Is.True, "UgcMapTable must load " + ugcEntry + " on " + set);

        // Synthetic privilege row check: CHomePrivilege::FUN_14050d6f0 (portal) & FUN_14050d550 (npc)
        var doc = XDocument.Parse("""
            <ugcmap>
              <group no="1" heightLimit="10" privilegePortal="7,8" privilegeNPC="101,102" />
              <group no="2" heightLimit="10" />
            </ugcmap>
            """);
        var syn = new UgcMapTable(new Dictionary<int, XDocument> { [61000001] = doc });
        Assert.That(syn.HasPortalPrivilege(61000001, group: 1, portalId: 7), Is.True);
        Assert.That(syn.HasPortalPrivilege(61000001, group: 1, portalId: 99), Is.False);
        Assert.That(syn.HasPortalPrivilege(61000001, group: 2, portalId: 7), Is.False);
        Assert.That(syn.HasNpcPrivilege(61000001, group: 1, npcId: 101), Is.True);
        Assert.That(syn.HasNpcPrivilege(61000001, group: 1, npcId: 999), Is.False);

        // PortalAction.Use enforces CHomePrivilege box 0x656 when denied
        var raw = new XEntity { Id = "p7", ModelName = "PortalModel", Name = "portal7" };
        raw.Props["PortalID"] = "7";
        raw.Props["Position"] = "0, 0, 0";
        raw.Props["PortalDimension"] = "200, 200, 250";
        raw.Props["PortalEnable"] = "True";
        raw.Props["IsHomePrivilege"] = "True";
        var flat = new FlatModel { Name = "PortalModel" };
        flat.Mixins.Add("Portal");
        var entity = new FieldEntity { Raw = raw, Flat = flat };
        var portals = new LivePortals(61000001, null, null, null);
        portals.Attach(new[] { entity });
        portals.Apply(new FieldPortalMessage
        {
            Mode = 0, Id = 7, Type = 0, TargetMap = 2000, Visible = true, Enabled = true,
            Dimension = new Vector3(200, 200, 250),
        });

        var host = new FakePortalHost { PortalPrivilege = false };
        var action = new PortalAction(host) { Portals = portals };
        Assert.That(action.Poll(new Ms2.Formats.Model.Vec3(0, 0, 0)), Is.True);
        action.Use();
        Assert.That(host.Boxes.Select(b => b.Id), Is.EqualTo(new[] { 0x656 }));
        Assert.That(host.Sent, Is.Empty);

        // Allowed -> sends RequestPortal
        host.Boxes.Clear();
        host.PortalPrivilege = true;
        action.LastUsed = 0;
        Assert.That(action.Poll(new Ms2.Formats.Model.Vec3(0, 0, 0)), Is.True);
        action.Use();
        Assert.That(host.Boxes, Is.Empty);
        Assert.That(host.Sent.Count, Is.EqualTo(1));
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void PaletteHotKeysHandleSpaceBuyBoxLiftWSAndMouseHasModeGuard(string set)
    {
        var packs = Packs();
        var tables = GameTables.Shared(packs, "en");
        var src = TestData.Movies(packs);
        var ctx = new CubePaletteContext
        {
            Tables = tables,
            HasPc = () => true,
            InOwnersHouse = () => false,
            PcVip = () => 0,
            Field = () => new FieldData { Id = 1, IndoorMask = 2 },
            PlacedById = _ => 0,
            PlacedByIdAndOwner = (_, _) => 0,
            PlacedByUid = _ => 0,
            PlotMode = () => 0,
            CubeLocked = _ => false,
        };
        var holder = new CubeHolder(ctx);
        // Find a real buyable, unlocked housing cube with price > 0 in this data set
        UgcCube buyable = null;
        foreach (int id in Enumerable.Range(50400001, 500))
        {
            var cand = new UgcCube(ctx, id);
            if (cand.Data != null && cand.Housing != null && !cand.IsLocked && cand.Buyable && cand.SalePrice > 0)
            {
                buyable = cand;
                break;
            }
        }
        Assert.That(buyable, Is.Not.Null, "expected a buyable housing cube on " + set);

        int liftUp = 0, liftDown = 0, help = 0, confirm = 0;
        var boxes = new List<MessageBoxData>();
        bool mouseMode = false;

        var craft = new CubeCraftState();
        craft.NewPc();
        craft.ModelAttached();
        craft.Set(1, 1, new CubeItemInfo { ItemId = buyable!.ItemId }, dead: false);

        var ctrl = new UgcCubePaletteDialogController
        {
            Ctx = ctx,
            Holder = holder,
            Craft = craft,
            Building = () => false,
            LiftUp = () => liftUp++,
            LiftDown = () => liftDown++,
            ToggleConstructHelp = () => help++,
            ConfirmPlacement = () => confirm++,
            MouseHasMode = () => mouseMode,
            ServerTime = () => 1_765_000_000,
            NoBoxShown = () => true,
            ShowBox = boxes.Add,
        };
        holder.SelectRow = ctrl.SelectRow;
        var model = new UiModel(tables) { HasLocalPlayer = true };
        var (rt, p) = src.Open(ctrl.Movie, x => x.Budget = 60_000_000);
        p.StageW = 1280; p.StageH = 720;
        var host = new UiHost(p, ctrl, model);
        Assert.That(host.Load(), Is.True, ctrl.Movie + " load: " + string.Join("; ", rt.Errors));
        p.Tick();
        holder.LoadCubes(new CubePaletteFilter());
        holder.SelectByItemId(buyable.ItemId);
        Assert.That(holder.Selected, Is.Not.Null);

        // W (0x11) / S (0x1f) / A (0x1e) work when MouseHasMode is false
        Assert.That(ctrl.HotKey(0x11), Is.True);
        Assert.That(ctrl.HotKey(0x1f), Is.True);
        Assert.That(ctrl.HotKey(0x1e), Is.True);
        Assert.That((liftUp, liftDown, help), Is.EqualTo((1, 1, 1)));

        // MouseHasMode blocks A/W/S
        mouseMode = true;
        Assert.That(ctrl.HotKey(0x11), Is.False);
        Assert.That(ctrl.HotKey(0x1f), Is.False);
        Assert.That(ctrl.HotKey(0x1e), Is.False);
        Assert.That((liftUp, liftDown, help), Is.EqualTo((1, 1, 1)));

        // Space (0x39) on a buyable cube asks with box 0x1a first (FUN_140ef2fb0, uiugccubepalettedialog.cpp:2252-2290);
        // the client reads no balance there, its yes places the cube (FUN_140eec410, :1303-1316)
        mouseMode = false;
        Assert.That(ctrl.HotKey(0x39), Is.True);
        Assert.That(confirm, Is.EqualTo(0));
        Assert.That(boxes.Single().Type, Is.EqualTo(0x1a));
        Assert.That(boxes[0].Callback(0, boxes[0]), Is.True);
        Assert.That(confirm, Is.EqualTo(1));
    }

    [Test]
    public void AnimatedFunctionCubeTrackerExcludesFittingDollTransitionsStatesAndTicksZeroAlloc()
    {
        var kfmObj = ObjectData.Parse(XDocument.Parse("""
            <ms2>
              <FunctionCube UseKfm="1" ControlType="Switch" DefaultState="0"
                            ZeroSeq="Zero" FirstSeq="First" SecondSeq="Second"
                            ZeroIngSeq="Zero_Ing" FirstIngSeq="First_Ing" SecondIngSeq="Second_Ing"
                            ZeroPhysics="1" FirstPhysics="0" SecondPhysics="1" />
            </ms2>
            """), 6001);
        var dollObj = ObjectData.Parse(XDocument.Parse("""
            <ms2>
              <FunctionCube UseKfm="1" ControlType="FunctionUI" UseUiFunction="FittingDoll" DefaultState="0" ZeroSeq="Idle" />
            </ms2>
            """), 6002);
        var npcObj = ObjectData.Parse(XDocument.Parse("""
            <ms2>
              <FunctionCube UseKfm="1" ControlType="InstallNPC" DefaultState="0" ZeroSeq="Idle" />
            </ms2>
            """), 6003);

        var cubes = new FunctionCubes();
        using var tracker = new AnimatedFunctionCubeTracker(cubes);
        var seqLog = new List<(string Key, int State, string Seq, bool Trans)>();
        // the host's play (FieldCubes.PlaySequence): a sequence the actor has sets its length, one it lacks ends the move
        float actorLength = 0.5f;
        tracker.SequenceChanged = e =>
        {
            seqLog.Add((e.CubeId, e.State, e.Sequence, e.IsTransition));
            Assert.That(e.SequenceDuration, Is.EqualTo(0f), "a new state starts with no length (no stale length of the last move)");
            if (actorLength > 0f) e.SequenceDuration = actorLength;
            else tracker.Complete(e);
        };

        var c1 = cubes.Place(CubeCell.Key(1, 0, 0), itemSubtype: 5, kfmObj, itemId: 50400001, owner: 1, Vector3.Zero)!;
        var cDoll = cubes.Place(CubeCell.Key(2, 0, 0), itemSubtype: 5, dollObj, itemId: 50400002, owner: 1, Vector3.Zero)!;
        var cNpc = cubes.Place(CubeCell.Key(3, 0, 0), itemSubtype: 5, npcObj, itemId: 50400003, owner: 1, Vector3.Zero)!;

        // FittingDoll and InstallNPC are excluded; only c1 is tracked
        Assert.That(tracker.Count, Is.EqualTo(1));
        Assert.That(tracker.FindById(c1.Id), Is.Not.Null);
        Assert.That(tracker.FindById(cDoll.Id), Is.Null);
        Assert.That(tracker.FindById(cNpc.Id), Is.Null);

        // Flagged state 1 -> move state 4 (First_Ing transition); its played length elapsing (EndOfSequence,
        // functioncubeobject.cpp:742-758) completes it to still state 1 (First)
        seqLog.Clear();
        cubes.Apply(new FunctionCubeState(c1.Id, State: 1, Flag: true));
        var entry = tracker.FindById(c1.Id)!;
        Assert.That((entry.State, entry.Sequence, entry.IsTransition), Is.EqualTo((4, "First_Ing", true)));
        tracker.Tick(0.4f);
        Assert.That(entry.State, Is.EqualTo(4), "the move lasts its sequence's length");
        tracker.Tick(0.2f);
        Assert.That((entry.State, entry.Sequence, entry.IsTransition), Is.EqualTo((1, "First", false)));
        Assert.That(seqLog.Count, Is.EqualTo(2));

        // a move whose sequence the actor cannot play ends at once (a state without a sequence, :638-643)
        actorLength = 0f;
        seqLog.Clear();
        cubes.Apply(new FunctionCubeState(c1.Id, State: 0, Flag: true));
        Assert.That(seqLog.Select(x => x.State), Is.EqualTo(new[] { 3, 0 }), "move state 3, then its still state 0");
        Assert.That((entry.State, entry.IsTransition), Is.EqualTo((0, false)));
        actorLength = 0.5f;

        // Add 49 more animated cubes and verify Tick allocates 0 bytes over 1000 frames
        for (int i = 10; i < 59; i++)
            cubes.Place(CubeCell.Key(i, 0, 0), itemSubtype: 5, kfmObj, itemId: 50400001, owner: 1, Vector3.Zero);
        Assert.That(tracker.Count, Is.EqualTo(50));

        long bytes = Alloc.Least(() =>
        {
            for (int i = 0; i < 1000; i++)
                tracker.Tick(1f / 60f);
        });
        Assert.That(bytes, Is.EqualTo(0), "AnimatedFunctionCubeTracker.Tick must allocate 0 bytes per frame");
    }
}

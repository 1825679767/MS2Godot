using System.Numerics;
using Ms2.Formats.Model;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Maple2.PacketLib.Tools;
using Ms2.Ui;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

[DataFixture]
public class LivePortalTests
{
    sealed class Host : IPortalHost
    {
        public bool HasPlayer { get; set; } = true;
        public bool InCubeMode { get; set; }
        public bool Restricted;
        /// <summary>Answer as the live host does: the session guide's limit.</summary>
        public bool UseGuide;
        public readonly HashSet<int> Limits = new();
        public bool IsRestricted(int kind) => UseGuide ? Ms2.Ui.Guide.GuideManager.IsLimitActive(kind) : Restricted && kind == 9 || Limits.Contains(kind);
        public int FieldId { get; set; } = 1000;
        public long ServerTime { get; set; } = 5000;
        public readonly Dictionary<int, FieldData> Fields = new();
        public FieldData Field(int id) => Fields.GetValueOrDefault(id);
        public readonly HashSet<int> Shadow = new();
        public bool IsShadowContinent(int code) => Shadow.Contains(code);
        public readonly HashSet<int> Rewarded = new();
        public bool IsQuestRewarded(int q) => Rewarded.Contains(q);
        public string QuestName(int q) => "q" + q;
        public readonly List<IOutPacket> Sent = new();
        public void Send(IOutPacket p) => Sent.Add(p);
        public readonly List<(int id, int type, string tag)> Boxes = new();
        public void ShowCommonBox(int id, int type, string tag) => Boxes.Add((id, type, tag));
        public readonly List<(int id, Action<int, string> answer)> Inputs = new();
        public void ShowInputBox(int id, Action<int, string> answer) => Inputs.Add((id, answer));
        public readonly List<string> Notices = new();
        public void SystemNotice(string text) => Notices.Add(text);
        public readonly List<int> BoxErrors = new();
        public void UpdateBoxError(int id) => BoxErrors.Add(id);
        public readonly List<string> TextBoxes = new();
        public void ShowTextBox(string text) => TextBoxes.Add(text);
        public readonly List<string> Open = new();
        public void StillOpen(string what) => Open.Add(what);
        public readonly List<string> Dungeon = new();
        public void OpenDungeonRoomDialog(int portalId) => Dungeon.Add($"open {portalId}");
        public void OpenDungeonRoomDialogWithMode(int portalId, int mode) => Dungeon.Add($"mode {mode} portal {portalId}");
        public void OpenDungeonRoomDialogRoom(int portalId) => Dungeon.Add($"room {portalId}");
        public void CloseDungeonRoomDialog() => Dungeon.Add("close");
        public CubeCellMap Cubes;
        public CubeCellMap FieldCubes => Cubes;
        public Vector3? Pose;
        public float PoseRotZ;
        public bool TryOwnPose(out Vector3 point, out float rotZ)
        {
            point = Pose ?? default;
            rotZ = PoseRotZ;
            return Pose != null;
        }
        public readonly Dictionary<int, int> SellTypes = new();
        public int? UgcSellType(int fieldId, int group) => fieldId == FieldId && SellTypes.TryGetValue(group, out var s) ? s : null;
        public bool HasApartmentDialog { get; set; }
        public readonly List<(int Target, int Portal, int Group)> Apartments = new();
        public void OpenApartmentDialog(int target, int portalId, int group) => Apartments.Add((target, portalId, group));
        public readonly List<int> ApartmentErrors = new();
        public bool ApartmentEnterError(int mode) { ApartmentErrors.Add(mode); return true; }
        /// <summary>In the own house: the milliseconds since its timer started; null elsewhere.</summary>
        public int? OwnHouseMs;
        public bool OwnHouseTimerHolds(int ms) => OwnHouseMs is { } passed && passed <= ms;
    }

    static FieldEntity Xblock(int id, string maskIds = null, string maskStates = null, bool enabled = true, bool visible = true, string actionType = null)
    {
        var raw = new XEntity { Id = "e" + id, ModelName = "PortalModel", Name = "portal" + id };
        raw.Props["PortalID"] = id.ToString();
        raw.Props["Position"] = "0, 0, 0";
        raw.Props["PortalDimension"] = "200, 200, 250";
        raw.Props["PortalEnable"] = enabled ? "True" : "False";
        if (!visible) raw.Props["IsVisible"] = "False";
        if (actionType != null) raw.Props["ActionType"] = actionType;
        if (maskIds != null) { raw.Props["MaskQuestID"] = maskIds; raw.Props["MaskQuestState"] = maskStates; }
        var flat = new FlatModel { Name = "PortalModel" };
        flat.Mixins.Add("Portal");
        return new FieldEntity { Raw = raw, Flat = flat };
    }

    static FieldPortalMessage Add(int id, byte type = 0, int target = 2000, bool visible = true, bool enabled = true,
        bool password = false, string feature = "", int startTick = 0, long owner = 0, int kind = 0) => new()
    {
        Mode = 0, Id = id, Type = type, TargetMap = target, Visible = visible, Enabled = enabled, Password = password,
        Feature = feature, StartTick = startTick, Owner = owner, ActionKind = kind, Dimension = new Vector3(200, 200, 250),
    };

    static (Host host, PortalAction action, LivePortals portals) Field(params FieldEntity[] entities) =>
        Field(null, null, entities);

    static (Host host, PortalAction action, LivePortals portals) Field(QuestMaskTable masks, Func<string, string, bool> available,
        params FieldEntity[] entities)
    {
        var host = new Host();
        host.Fields[1000] = new FieldData { Id = 1000 };
        host.Fields[2000] = new FieldData { Id = 2000 };
        var portals = new LivePortals(1000, masks, available, null);
        portals.Attach(entities);
        return (host, new PortalAction(host) { Portals = portals }, portals);
    }

    static readonly Vec3 Origin = new(0, 0, 0);

    /// <summary>Stand in the portal and press the key.</summary>
    static void Enter(PortalAction a)
    {
        if (a.Poll(Origin) && a.Accept()) a.Use();
    }

    [Test]
    public void OnlyThePortalsWithAnOwnerNameCountForTheOpenMassiveLimit()
    {
        // OnFieldPortal keeps the packet's name (scenestategame.cpp:7222, CPortal +0x178); OpenMassive counts the portals that have
        // one and refuses at ten (unit_140d1ae30_itemfunctiondispatch.cpp:1796-1811), its message box again (uimessagebox.cpp:2242)
        var (_, _, portals) = Field(Xblock(1));
        portals.Apply(Add(1));
        for (int i = 0; i < 10; i++)
        {
            Assert.That(portals.OwnedCount, Is.EqualTo(i));
            var m = Add(100 + i, type: 4);
            m.OwnerName = "opener";
            portals.Apply(m);
        }
        Assert.That((portals.OwnedCount, portals.All.Count), Is.EqualTo((10, 11)));
        portals.Apply(new FieldPortalMessage { Mode = 1, Id = 105 });
        Assert.That(portals.OwnedCount, Is.EqualTo(9), "a removed portal no longer counts");
    }

    static QuestMaskTable NoTable() => new(new System.Xml.Linq.XDocument(new System.Xml.Linq.XElement("ms2")),
        new System.Xml.Linq.XDocument(new System.Xml.Linq.XElement("ms2")));

    [Test]
    public void ABoundPortalTakesItsActionKindFromTheXblockEntity()
    {
        // ActionType 1 (touch): standing in the box enters at once, no key (PortalAction::vfunc_4, actionkeyobject.cpp:950)
        var (host, action, portals) = Field(Xblock(7, actionType: "1"));
        portals.Apply(Add(7));
        Assert.That(portals.ById(7).Kind, Is.EqualTo(1));
        Assert.That(action.Poll(Origin), Is.True);
        Assert.That(action.Accept(), Is.False, "a touch portal does not stay on the key");
        Assert.That(host.Sent, Is.Not.Empty, "a touch portal is used on contact");
        // ActionType 0 and an entity without the prop (flat default 0): waits for the key
        foreach (var e in new[] { Xblock(8, actionType: "0"), Xblock(9) })
        {
            var (h2, a2, p2) = Field(e);
            int id = (int)e.Number("PortalID");
            p2.Apply(Add(id));
            Assert.That(p2.ById(id).Kind, Is.EqualTo(0));
            Assert.That(a2.Poll(Origin) && a2.Accept(), Is.True);
            Assert.That(h2.Sent, Is.Empty);
            a2.Use();
            Assert.That(h2.Sent, Is.Not.Empty);
        }
    }

    /// <summary>PortalAction::vfunc_4 @0x1409559d0 (actionkeyobject.cpp:955-960): in the own house a touch portal waits on the key
    /// until the house timer has run for 5000 ms; the key uses it meanwhile, and a step into it afterwards enters at once.</summary>
    [Test]
    public void ATouchPortalInTheOwnHouseWaitsForTheHouseTimer()
    {
        var (host, action, portals) = Field(Xblock(7, actionType: "1"));
        portals.Apply(Add(7));
        host.OwnHouseMs = 5000;
        Assert.That(action.Poll(Origin) && action.Accept(), Is.True, "held: it stays on the key");
        Assert.That((host.Sent.Count, action.LastUsed), Is.EqualTo((0, 0)), "not entered and not latched");
        host.OwnHouseMs = 5001;
        Assert.That(action.Poll(Origin) && action.Accept(), Is.False);
        Assert.That(host.Sent, Has.Count.EqualTo(1), "the timer has run out: entered at once");

        var (h2, a2, p2) = Field(Xblock(7, actionType: "1"));
        p2.Apply(Add(7));
        h2.OwnHouseMs = 0;
        Enter(a2);
        Assert.That(h2.Sent, Has.Count.EqualTo(1), "the key uses a held portal");
    }

    /// <summary>PortalAction::vfunc_1 @0x140955280 / vfunc_2 @0x140955580: a key portal just used stays latched while the pc stands in
    /// its box, so a second key press there sends nothing (a refused request is not repeated) until the latch is cleared
    /// (MovedByPortal, mypc.cpp:2772).</summary>
    [Test]
    public void ARefusedKeyPortalIsNotRepeatedWhileTheLatchHolds()
    {
        var (host, action, portals) = Field(Xblock(7));
        portals.Apply(Add(7));
        Assert.That(action.Poll(Origin), Is.True);
        action.Use();
        Assert.That(host.Sent, Has.Count.EqualTo(1));
        Assert.That(action.Poll(Origin), Is.True);
        action.Use();
        Assert.That(host.Sent, Has.Count.EqualTo(1), "the latch keeps the portal just used: no second request");
        action.MovedByPortal();
        Assert.That(action.Poll(Origin), Is.True);
        action.Use();
        Assert.That(host.Sent, Has.Count.EqualTo(2), "a cleared latch sends the retry");
    }

    /// <summary>MyPC::FUN_141528e50 (mypc.cpp:2772): the own pc's UserMoveByPortal clears the last-used latch. Standing on in the
    /// touch portal just used does nothing; after a server move onto it the same portal is entered again.</summary>
    [Test]
    public void AMoveByPortalClearsTheLastUsedLatch()
    {
        var (host, action, portals) = Field(Xblock(7, actionType: "1"));
        portals.Apply(Add(7));
        Assert.That(action.Poll(Origin), Is.True);
        action.Accept();
        Assert.That(host.Sent, Has.Count.EqualTo(1));
        Assert.That(action.LastUsed, Is.EqualTo(7));
        Assert.That(action.Poll(Origin), Is.True);
        Assert.That(action.Current, Is.Null, "the latch keeps the portal just used");
        action.Accept();
        Assert.That(host.Sent, Has.Count.EqualTo(1));
        action.MovedByPortal();
        Assert.That(action.LastUsed, Is.EqualTo(0));
        Assert.That(action.Poll(Origin), Is.True);
        action.Accept();
        Assert.That(host.Sent, Has.Count.EqualTo(2), "entered again after the move");
    }

    [Test]
    public void ASpawnedPortalTakesThePacketKindOnlyForTypesFourAndEleven()
    {
        var (_, _, portals) = Field();
        byte[] types = { 3, 4, 5, 6, 7, 10, 0xb, 0x10 };
        for (int i = 0; i < types.Length; i++) portals.Apply(Add(100 + i, types[i], kind: 1));
        for (int i = 0; i < types.Length; i++)
        {
            bool touch = types[i] is 4 or 0xb;
            Assert.That(portals.ById(100 + i).Kind == 1, Is.EqualTo(touch), $"type {types[i]}");
        }
    }

    /// <summary>
    /// Every portal entity of every map of the data: it registers with the client's rule (entity prop 0x1b8b1161 = the xblock
    /// ActionType, flat default 0; kind 1 is touch), a touch one is skipped by the mouse pick, and the counts are printed.
    /// </summary>
    static void Census(string variable)
    {
        using var packs = new Ms2.Formats.Pack.PackSet(DataSets.Dir());
        var flats = new FlatLibrary(packs);
        var seen = new HashSet<string>();
        int touch = 0, interact = 0, maps = 0;
        var touchMaps = new List<string>();
        foreach (var fd in FieldData.Document(packs).Root.Elements("fieldData"))
        {
            var d = FieldData.FromEntry(packs, fd);
            if (d == null || string.IsNullOrEmpty(d.XBlock) || !seen.Add(d.XBlock)) continue;
            FieldMap map;
            if (!SweepMap.TryLoad(packs, flats, d.XBlock, out map)) { continue; }
            var ents = map.Entities.Where(x => x.HasMixin("Portal")).ToArray();
            if (ents.Length == 0) continue;
            maps++;
            var portals = new LivePortals(1000, null, null, null);
            portals.Attach(map.Entities.ToArray());
            int mapTouch = 0;
            foreach (var e in ents)
            {
                int id = (int)e.Number("PortalID");
                portals.Apply(Add(id));
                var p = portals.ById(id);
                if (p == null) continue; // a duplicate PortalID binds the first entity
                bool client = (int)e.Number("ActionType") == 1;
                Assert.That(p.Kind == 1, Is.EqualTo(client), $"{d.XBlock} portal {id}");
                if (!p.Glow) continue;
                bool picked = MouseInteract.FindPortal(new[] { p }, new Vec3(p.Position.X, p.Position.Y, p.Position.Z + 2000), new Vec3(0, 0, -1)) != null;
                Assert.That(picked, Is.EqualTo(!client), $"{d.XBlock} portal {id} mouse pick");
                if (client) { touch++; mapTouch++; } else interact++;
            }
            if (mapTouch > 0) touchMaps.Add(d.XBlock);
        }
        TestContext.WriteLine($"{variable}: {maps} maps with portals, {touch} touch, {interact} interact (enabled ones); touch maps: {touchMaps.Count}");
        Assert.That(maps, Is.GreaterThan(0));
    }

    [Test, GameData("kms")] public void EveryKmsPortalKindIsTouchOrInteractAsTheClientRules() => Census("MS2_DATA");
    [Test, GameData("gms2")] public void EveryGms2PortalKindIsTouchOrInteractAsTheClientRules() => Census("MS2_GMS2_DATA");

    [Test]
    public void OpenPortalSendsModeZeroOfTheCurrentMap()
    {
        var (host, action, portals) = Field(Xblock(7));
        portals.Apply(Add(7));
        Enter(action);
        Assert.That(host.Sent, Is.EqualTo(new IOutPacket[] { new RequestMoveFieldPortal(1000, 7) }));
    }

    [Test]
    public void PortalNotInTheServerListIsNotUsed()
    {
        // the xblock has the portal but the server did not register it (the old offline list let it through)
        var (host, action, _) = Field(Xblock(7));
        Enter(action);
        Assert.That(host.Sent, Is.Empty);
    }

    [Test]
    public void HiddenPortalSendsNothing()
    {
        var (host, action, portals) = Field(Xblock(7));
        portals.Apply(Add(7, visible: false, enabled: false));
        Enter(action);
        Assert.That(host.Sent, Is.Empty);
        // mode 2 opens it
        portals.Apply(new FieldPortalMessage { Mode = 2, Id = 7, Visible = true, Enabled = true });
        Enter(action);
        Assert.That(host.Sent, Has.Count.EqualTo(1));
    }

    [Test]
    public void MaskedPortalSendsNothingUntilItsQuestIsTaken()
    {
        // own mask: shown from quest 100 taken (mode 1) until quest 200 rewarded (mode 3)
        var quests = new Dictionary<int, QuestMaskTable.QuestStatus>();
        var host = new Host();
        host.Fields[1000] = new FieldData { Id = 1000 }; host.Fields[2000] = new FieldData { Id = 2000 };
        var portals = new LivePortals(1000, NoTable(), null, q => quests.GetValueOrDefault(q));
        portals.Attach(new[] { Xblock(7, "100,200", "1,3") });
        var action = new PortalAction(host) { Portals = portals };
        portals.Apply(Add(7));
        Enter(action);
        Assert.That(host.Sent, Is.Empty);
        quests[100] = QuestMaskTable.QuestStatus.Active;
        portals.RefreshMasks();
        Enter(action);
        Assert.That(host.Sent, Has.Count.EqualTo(1));
    }

    // CPortal sets its entity's IsVisible on the register, each mask run and mode 2 (portal.cpp:420-464): the field's draw follows
    // it, not the xblock's load IsVisible. Shapes from Lith 2000062: 13 is masked and visible in the xblock, 3 is masked and
    // hidden in it; 8 stands for a portal hidden in the xblock that the server opens with mode 2.
    [Test]
    public void PortalDrawsFollowTheShownFlagAfterTheLoad()
    {
        var quests = new Dictionary<int, QuestMaskTable.QuestStatus>();
        var portals = new LivePortals(1000, NoTable(), null, q => quests.GetValueOrDefault(q));
        FieldEntity p13 = Xblock(13, "100,200", "1,3"), p3 = Xblock(3, "200,200", "1,2", visible: false), p8 = Xblock(8, visible: false, enabled: false);
        portals.Attach(new[] { p13, p3, p8 });
        // the field's draws start at the load's IsVisible, as the build leaves them
        var drawn = new Dictionary<FieldEntity, bool> { [p13] = true, [p3] = false, [p8] = false };
        int calls = 0;
        var draws = new PortalDraws((e, shown) => { drawn[e] = shown; calls++; });
        portals.Apply(Add(13));
        portals.Apply(Add(3));
        portals.Apply(Add(8, visible: false, enabled: false));
        draws.Bind(portals);
        Assert.That(drawn[p13], Is.False, "13: its mask is closed, so the register hid it");
        Assert.That(drawn[p3] || drawn[p8], Is.False);

        quests[100] = QuestMaskTable.QuestStatus.Active;
        portals.RefreshMasks();
        Assert.That(drawn[p13], Is.True, "13 opens with quest 100 taken");
        Assert.That(drawn[p3], Is.False);
        quests[200] = QuestMaskTable.QuestStatus.Active;
        portals.RefreshMasks();
        Assert.That(drawn[p3], Is.True, "3, hidden in the xblock, opens with quest 200 taken");

        int before = calls;
        portals.RefreshMasks();
        Assert.That(calls, Is.EqualTo(before), "a mask run that changes nothing redraws nothing");

        portals.Apply(new FieldPortalMessage { Mode = 2, Id = 8, Visible = true, Enabled = true });
        Assert.That(drawn[p8], Is.True, "mode 2 shows 8");
        portals.Apply(new FieldPortalMessage { Mode = 2, Id = 8, Visible = false, Enabled = false });
        Assert.That(drawn[p8], Is.False, "mode 2 hides 8");

        quests[200] = QuestMaskTable.QuestStatus.Rewarded;
        portals.RefreshMasks();
        Assert.That(drawn[p3], Is.False, "3 closes once quest 200 is rewarded");

        // a portal registered after the bind is drawn by its flag too
        var late = Xblock(5, "300,300", "1,2");
        var portals2 = new LivePortals(1000, NoTable(), null, q => quests.GetValueOrDefault(q));
        portals2.Attach(new[] { late });
        drawn[late] = true;
        draws.Bind(portals2);
        portals2.Apply(Add(5));
        Assert.That(drawn[late], Is.False, "5 registers with its mask closed");

        // the old field's portals no longer reach the draw after a new bind, nor after Detach
        portals.Apply(new FieldPortalMessage { Mode = 2, Id = 8, Visible = true, Enabled = true });
        Assert.That(drawn[p8], Is.False);
        draws.Detach();
        quests[300] = QuestMaskTable.QuestStatus.Active;
        portals2.RefreshMasks();
        Assert.That(drawn[late], Is.False);
    }

    // mode 1 (RemoveFieldObject) leaves a bound xblock entity's flags, so it stays drawn; the next register sets IsVisible again
    [Test]
    public void PortalReRegisteredAfterARemoveIsDrawnByItsNewFlag()
    {
        var p8 = Xblock(8, visible: false, enabled: false);
        var portals = new LivePortals(1000, null, null, null);
        portals.Attach(new[] { p8 });
        var drawn = new Dictionary<FieldEntity, bool> { [p8] = false };
        var draws = new PortalDraws((e, shown) => drawn[e] = shown);
        portals.Apply(Add(8, visible: false, enabled: false));
        draws.Bind(portals);
        portals.Apply(new FieldPortalMessage { Mode = 2, Id = 8, Visible = true, Enabled = true });
        Assert.That(drawn[p8], Is.True, "mode 2 shows it");
        portals.Apply(new FieldPortalMessage { Mode = 1, Id = 8 });
        Assert.That(drawn[p8], Is.True, "the remove leaves the entity as it was");
        portals.Apply(Add(8, visible: false, enabled: false));
        Assert.That(drawn[p8], Is.False, "the register hides it again");
        portals.Apply(new FieldPortalMessage { Mode = 1, Id = 8 });
        portals.Apply(Add(8));
        Assert.That(drawn[p8], Is.True, "a register with visible 1 shows it");
    }

    // LiveSession._Process runs Tick every frame: no allocation, start ticks or not, with the draw bound
    [Test]
    public void PortalTickAllocatesNothing()
    {
        var entities = Enumerable.Range(1, 40).Select(i => Xblock(i)).ToArray();
        var portals = new LivePortals(1000, null, null, null);
        portals.Attach(entities);
        for (int i = 1; i <= 40; i++) portals.Apply(Add(i, startTick: i % 4 == 0 ? 1_000_000 : 0));
        int calls = 0;
        var draws = new PortalDraws((e, shown) => calls++);
        draws.Bind(portals);
        for (uint t = 0; t < 50; t++) portals.Tick(t);   // warm-up (the start tick portals close on the first)
        // the least of up to 5 passes (Alloc.Least): a one-time runtime allocation (tier-up, or a compile under load) lands in
        // one pass; a per-frame allocation shows in every pass
        long bytes = Alloc.Least(() => { for (uint t = 50; t < 2050; t++) portals.Tick(t); });
        Assert.That(bytes, Is.EqualTo(0), "bytes over 2000 ticks");
        int shownBefore = calls;
        portals.Tick(2_000_000);   // the start tick passes: the 10 start tick portals open once
        Assert.That(calls - shownBefore, Is.EqualTo(10));
    }

    [Test]
    public void FeatureGatedPortalSendsNothing()
    {
        var (host, action, portals) = Field(null, (f, _) => string.IsNullOrEmpty(f), Xblock(7));
        portals.Apply(Add(7, feature: "SomeFeature"));
        Enter(action);
        Assert.That(host.Sent, Is.Empty);
    }

    // PortalAction::UsePortal case 0x10 (actionkeyobject.cpp:1063) -> FUN_140dff580: HomeAction 10, 5, target, portal id; nothing
    // else (no mode 0 move, no dialog).
    [Test]
    public void TypeTenSendsTheHomeActionAndNothingElse()
    {
        var (host, action, portals) = Field(Xblock(7));
        portals.Apply(Add(7, type: 0x10));
        Enter(action);
        Assert.That(host.Sent, Has.Count.EqualTo(1));
        Assert.That(host.Sent[0], Is.TypeOf<HomeActionPortalRequest>());
        var w = new ByteWriter(); host.Sent[0].Write(w);
        Assert.That(w.Buffer.AsSpan(0, w.Length).ToArray(), Is.EqualTo(new byte[] { 10, 5, 0xD0, 0x07, 0, 0, 7, 0, 0, 0 }), "u8 10, u8 5, i32 target 2000, i32 portal 7");
        Assert.That(((HomeActionPortalRequest)host.Sent[0]).Target, Is.EqualTo(2000));
        Assert.That(((HomeActionPortalRequest)host.Sent[0]).PortalId, Is.EqualTo(7));
        Assert.That(host.Open, Is.Empty);
        Assert.That(host.Dungeon, Is.Empty);
    }

    // PortalAction::UsePortal (actionkeyobject.cpp:1040): types 8, 0xc, 0xe and 0x11 open the dungeon room dialog and send nothing.
    [TestCase((byte)8, "open 7")]
    [TestCase((byte)0xc, "mode 3 portal 7")]
    [TestCase((byte)0xe, "mode 4 portal 7")]
    [TestCase((byte)0x11, "room 7")]
    public void DungeonRoomTypesOpenTheDialog(byte type, string expected)
    {
        var (host, action, portals) = Field(Xblock(7));
        portals.Apply(Add(7, type: type));
        Enter(action);
        Assert.That(host.Dungeon, Is.EqualTo(new[] { expected }));
        Assert.That(host.Sent, Is.Empty);
        Assert.That(host.Open, Is.Empty);
    }

    // PortalAction::vfunc_3 (:853): leaving the portal closes the dungeon room dialog.
    [Test]
    public void LeavingThePortalClosesTheDungeonRoomDialog()
    {
        var (host, action, _) = Field(Xblock(7));
        action.Leave();
        Assert.That(host.Dungeon, Is.EqualTo(new[] { "close" }));
    }

    [Test]
    public void RoomDungeonTypeSendsRoomDungeonNotModeZero()
    {
        var (host, action, portals) = Field(Xblock(7));
        portals.Apply(Add(7, type: 9));
        Enter(action);
        Assert.That(host.Sent, Is.EqualTo(new IOutPacket[] { new RoomDungeonPortalRequest() }));
    }

    [Test]
    public void TypeDSendsPortalOne()
    {
        var (host, action, portals) = Field(Xblock(7));
        portals.Apply(Add(7, type: 0xd));
        Enter(action);
        Assert.That(host.Sent, Is.EqualTo(new IOutPacket[] { new RequestMoveFieldPortal(1000, 1) }));
    }

    [Test]
    public void LockedPortalSendsNothing()
    {
        var (host, action, portals) = Field(Xblock(7));
        portals.Apply(Add(7));
        for (int i = 0; i < 5; i++) action.OnEnterUgcMap(new EnterUgcMapMessage { Mode = 4 });
        Enter(action);
        Assert.That(host.Sent, Is.Empty);
        Assert.That(host.Boxes[^1].id, Is.EqualTo(0xb0c));
        // the lock ends 10 s later
        host.ServerTime += 11;
        action.LastUsed = 0;
        Enter(action);
        Assert.That(host.Sent, Has.Count.EqualTo(1));
    }

    [Test]
    public void QuestGatedFieldSendsNothing()
    {
        var (host, action, portals) = Field(Xblock(7));
        host.Fields[2000].RequireQuest = 300;
        portals.Apply(Add(7));
        Enter(action);
        Assert.That(host.Sent, Is.Empty);
        Assert.That(host.Notices, Has.Count.EqualTo(1));
        host.Rewarded.Add(300);
        action.LastUsed = 0;
        Enter(action);
        Assert.That(host.Sent, Has.Count.EqualTo(1));
    }

    [Test]
    public void UnknownTargetFieldShowsTheLimitBox()
    {
        var (host, action, portals) = Field(Xblock(7));
        portals.Apply(Add(7, target: 9999));
        Enter(action);
        Assert.That(host.Sent, Is.Empty);
        Assert.That(host.Boxes, Is.EqualTo(new[] { (0x99d, 0, "") }));
    }

    [Test]
    public void ShadowPkFieldAsksFirst()
    {
        var (host, action, portals) = Field(Xblock(7));
        host.Fields[2000].ContinentCode = 5; host.Fields[2000].PkMode = 1; host.Shadow.Add(5);
        portals.Apply(Add(7));
        Enter(action);
        Assert.That(host.Sent, Is.Empty);
        Assert.That(host.Boxes, Is.EqualTo(new[] { (0x971, 1, "moveportal,2000,7") }));
        Assert.That(action.OnMoveBox(0, host.Boxes[0].tag), Is.True);
        Assert.That(host.Sent, Is.EqualTo(new IOutPacket[] { new RequestMoveFieldPortal(1000, 7) }));
    }

    [Test]
    public void PasswordPortalSendsTheTypedPassword()
    {
        var (host, action, portals) = Field(Xblock(7));
        portals.Apply(Add(7, password: true));
        Enter(action);
        Assert.That(host.Sent, Is.Empty);
        Assert.That(host.Inputs.Single().id, Is.EqualTo(0xb07));
        host.Inputs[0].answer(0, "1234,");
        Assert.That(host.Sent, Is.EqualTo(new IOutPacket[] { new RequestMoveFieldPortal(1000, 7, 0, 0, "", "1234") }));
    }

    [Test]
    public void UsedPortalIsNotUsedAgainUntilLeft()
    {
        var (host, action, portals) = Field(Xblock(7));
        portals.Apply(Add(7));
        Enter(action);
        Enter(action);
        Assert.That(host.Sent, Has.Count.EqualTo(1));
        Assert.That(action.Poll(new Vec3(5000, 0, 0)), Is.False);
        Enter(action);
        Assert.That(host.Sent, Has.Count.EqualTo(2));
    }

    [Test]
    public void GuideLimitAndCubeModeBlockThePortal()
    {
        var (host, action, portals) = Field(Xblock(7));
        portals.Apply(Add(7));
        host.Restricted = true;
        Enter(action);
        host.Restricted = false; host.InCubeMode = true;
        Enter(action);
        Assert.That(host.Sent, Is.Empty);
    }

    /// <summary>MyPC::SendRequestMoveFieldMode0 (mypc.cpp:3142-3150): the used portal is the guide's MovePortal trigger, on which the
    /// "enter the portal" guides close; a locked one is not.</summary>
    [Test, NonParallelizable]
    public void AUsedPortalTellsTheGuide()
    {
        var (host, action, portals) = Field(Xblock(7));
        portals.Apply(Add(7));
        var g = new Ms2.Ui.Guide.GuideManager(new GuideTests.World());
        try
        {
            Ms2.Ui.Guide.GuideManager.Current = g;
            Assert.That(action.Poll(Origin), Is.True);
            Assert.That(g.CheckTrigger(Ms2.Ui.Guide.GuideTrigger.MovePortal, null, null), Is.False, "in reach is not used");
            action.Use();
            Assert.That(host.Sent, Has.Count.EqualTo(1));
            Assert.That(g.CheckTrigger(Ms2.Ui.Guide.GuideTrigger.MovePortal, 7, 0), Is.True);
        }
        finally { Ms2.Ui.Guide.GuideManager.Current = null; }
    }

    /// <summary>The guide's PortalUse limit (kind 9) holds the portal action while an event holds it and frees it after
    /// (PortalAction::vfunc_1, actionkeyobject.cpp:867).</summary>
    [Test, NonParallelizable]
    public void TheGuidePortalLimitHoldsThePortalWhileHeld()
    {
        var (host, action, portals) = Field(Xblock(7));
        portals.Apply(Add(7));
        host.UseGuide = true;
        var g = new Ms2.Ui.Guide.GuideManager(new GuideTests.World());
        try
        {
            Ms2.Ui.Guide.GuideManager.Current = g;
            Assert.That(action.Poll(Origin), Is.True, "no limit held");
            g.AddLimit(Ms2.Ui.Guide.GuideLimit.PortalUse);
            Assert.That(action.Poll(Origin), Is.False, "the limit held");
            g.AddLimit(Ms2.Ui.Guide.GuideLimit.PortalUse);
            g.RemoveLimit(Ms2.Ui.Guide.GuideLimit.PortalUse);
            Assert.That(action.Poll(Origin), Is.False, "held twice, released once");
            g.RemoveLimit(Ms2.Ui.Guide.GuideLimit.PortalUse);
            Assert.That(action.Poll(Origin), Is.True, "released");
            Ms2.Ui.Guide.GuideManager.Current = null;
            g.AddLimit(Ms2.Ui.Guide.GuideLimit.PortalUse);
            Assert.That(action.Poll(Origin), Is.True, "no session guide");
        }
        finally { Ms2.Ui.Guide.GuideManager.Current = null; }
    }

    [Test]
    public void SpawnedPortalUsesThePacketPoseAndStartTick()
    {
        var (host, action, portals) = Field();
        portals.Apply(Add(9, type: 3, startTick: 100));
        portals.Tick(50);
        Assert.That(action.Poll(Origin), Is.False);
        portals.Tick(101);
        Enter(action);
        Assert.That(host.Sent, Is.EqualTo(new IOutPacket[] { new RequestMoveFieldPortal(1000, 9) }));
        // mode 3 moves it away
        portals.Apply(new FieldPortalMessage { Mode = 3, Id = 9, Position = new Vector3(5000, 0, 0) });
        Assert.That(portals.At(Origin), Is.Empty);
    }

    [Test]
    public void OwnedHomePortalSendsModeTwo()
    {
        var (host, action, portals) = Field();
        portals.Apply(Add(9, type: 0xb, owner: 77, kind: 0));
        Enter(action);
        Assert.That(host.Sent, Is.EqualTo(new IOutPacket[] { new RequestMoveFieldHome(0, 0, 0, 77) }));
    }

    [Test]
    public void HousePrivilegePortalSendsNothing()
    {
        var e = Xblock(7);
        e.Raw.Props["IsHomePrivilege"] = "True";
        var (host, action, portals) = Field(e, Xblock(8));
        portals.Apply(Add(7));
        Enter(action);
        Assert.That(host.Sent, Is.Empty);
        // no privilege: the client's no-permission box, nothing left as still-open
        Assert.That(host.Boxes, Is.EqualTo(new[] { (0x656, 0, "") }));
        Assert.That(host.Open, Is.Empty);
        Assert.That(action.LastUsed, Is.EqualTo(7));
        // without the prop the same portal moves
        var (host2, action2, portals2) = Field(Xblock(7));
        portals2.Apply(Add(7));
        Enter(action2);
        Assert.That(host2.Sent, Is.EqualTo(new IOutPacket[] { new RequestMoveFieldPortal(1000, 7) }));
    }

    [Test]
    public void OwnedPortalWithoutACubeInFrontIsUsedAsAPortal()
    {
        var (host, action, portals) = Field(Xblock(7));
        portals.Apply(Add(7, owner: 77));
        Enter(action);
        Assert.That(host.Sent, Is.EqualTo(new IOutPacket[] { new RequestMoveFieldPortal(1000, 7) }));
        Assert.That(host.Open, Is.Empty);
        // a cube map and a pose, but the cell in front is empty: the same
        var (host2, action2, portals2) = Field(Xblock(7));
        host2.Cubes = new CubeCellMap();
        host2.Pose = new Vector3(0, 0, 0);
        portals2.Apply(Add(7, owner: 77));
        Enter(action2);
        Assert.That(host2.Sent, Is.EqualTo(new IOutPacket[] { new RequestMoveFieldPortal(1000, 7) }));
    }

    /// <summary>A field whose owned portal 7 has a cube of group 3 in the cell in front of the player
    /// (GetCellInFrontOfActor(pc, 0, 1), actionkeyobject.cpp:930-934).</summary>
    static (Host host, PortalAction action) OwnedPortalBeforeACube(int? sellType, bool apartmentDialog = false)
    {
        var (host, action, portals) = Field(Xblock(7));
        host.Pose = new Vector3(300, 300, 0);
        host.PoseRotZ = 90f;
        host.Cubes = new CubeCellMap();
        var cell = CubeCell.Of(CubeCell.Position(CubeCell.InFrontOf(host.Pose.Value, host.PoseRotZ, 0f, 1)));
        Assert.That(cell, Is.Not.EqualTo(CubeCell.Of(host.Pose.Value)), "the cell in front is not the player's own");
        Assert.That(host.Cubes.AddMapCube(CubeCell.Key(cell.X, cell.Y, cell.Z), new CubeTraits { Group = 3 }), Is.True);
        if (sellType is { } s) host.SellTypes[3] = s;
        host.HasApartmentDialog = apartmentDialog;
        portals.Apply(Add(7, owner: 77));
        return (host, action);
    }

    [TestCase(1, 1)]
    [TestCase(0, 0)]
    [TestCase(2, 0)]
    [TestCase(null, 0)]
    public void OwnedPortalBeforeACubeSendsModeZeroWithTheGroupAndItsSellKind(int? sellType, int kind)
    {
        // RequestMoveFromCube (@0x140956aa0, actionkeyobject.cpp:1190-1206): the cube's group, sellType == 1
        var (host, action) = OwnedPortalBeforeACube(sellType);
        Enter(action);
        Assert.That(host.Sent, Is.EqualTo(new IOutPacket[] { new RequestMoveFieldPortal(1000, 7, 3, kind) }));
        Assert.That(host.Apartments, Is.Empty);
        Assert.That(host.Open, Is.Empty);
    }

    [Test]
    public void TheApartmentClientOpensItsDialogForASellTypeTwoCube()
    {
        // GMS2 @0x1404f7cd0: sellType 2 opens 0x4e75 with the target, the portal and the group, and sends nothing
        var (host, action) = OwnedPortalBeforeACube(2, apartmentDialog: true);
        Enter(action);
        Assert.That(host.Sent, Is.Empty);
        Assert.That(host.Apartments, Is.EqualTo(new[] { (2000, 7, 3) }));
        // any other sellType moves as the KMS client does
        var (host1, action1) = OwnedPortalBeforeACube(1, apartmentDialog: true);
        Enter(action1);
        Assert.That(host1.Sent, Is.EqualTo(new IOutPacket[] { new RequestMoveFieldPortal(1000, 7, 3, 1) }));
        Assert.That(host1.Apartments, Is.Empty);
    }

    [Test]
    public void TheMoveFromACubeNeedsThePlayer()
    {
        var (host, action, _) = Field();
        host.HasPlayer = false;
        action.RequestMoveFromCube(3, 2000, 7);
        Assert.That(host.Sent, Is.Empty);
    }

    [Test]
    public void EnterUgcMapModeOneGoesToTheApartmentDialog()
    {
        var (host, action, _) = Field();
        action.OnEnterUgcMap(new EnterUgcMapMessage { Mode = 1 });
        Assert.That(host.ApartmentErrors, Is.EqualTo(new[] { 1 }));
        Assert.That(host.Open, Is.Empty);
        Assert.That(host.Boxes, Is.Empty);
        Assert.That(host.Sent, Is.Empty);
    }

    [Test]
    public void UnboundPortalIsNotRegistered()
    {
        var (host, action, portals) = Field(Xblock(8));
        portals.Apply(Add(7));
        Assert.That(portals.ById(7), Is.Null);
        Assert.That(portals.All, Has.Count.EqualTo(0));
        // the same id added again (here as a spawned type) is taken
        portals.Apply(Add(7, type: 3));
        Assert.That(portals.ById(7)?.Type, Is.EqualTo(3));
        Enter(action);
        Assert.That(host.Sent, Is.EqualTo(new IOutPacket[] { new RequestMoveFieldPortal(1000, 7) }));
    }

    [Test]
    public void MessagesBeforeTheFieldAreHeld()
    {
        var host = new Host();
        host.Fields[1000] = new FieldData { Id = 1000 }; host.Fields[2000] = new FieldData { Id = 2000 };
        var portals = new LivePortals(1000, null, null, null);
        portals.Apply(Add(7));
        Assert.That(portals.All, Is.Empty);
        portals.Attach(new[] { Xblock(7) });
        Assert.That(portals.ById(7)?.HasEntity, Is.True);
    }

    [Test]
    public void FieldPortalAddReads()
    {
        var w = new ByteWriter();
        w.WriteByte(0); w.WriteInt(7); w.WriteByte(1); w.WriteByte(0);
        for (int i = 0; i < 9; i++) w.WriteFloat(i);
        w.WriteUnicodeString("m"); w.WriteInt(2000); w.WriteInt(3); w.WriteInt(1); w.WriteByte(1); w.WriteLong(77); w.WriteByte(0xb);
        w.WriteInt(10); w.WriteShort(4); w.WriteInt(20); w.WriteByte(1);
        w.WriteUnicodeString("o"); w.WriteUnicodeString("f"); w.WriteUnicodeString("KR");
        var m = FieldPortalMessage.Read(new ByteReader(w.Buffer.AsSpan(0, w.Length).ToArray()));
        Assert.That((m.Id, m.Visible, m.Enabled, m.Dimension, m.TargetMap, m.ObjectId, m.ActionKind, m.Owner, m.Type, m.EndTick,
            m.Extra, m.StartTick, m.Password, m.Locale),
            Is.EqualTo((7, true, false, new Vector3(6, 7, 8), 2000, 3, 1, 77L, (byte)0xb, 10, (ushort)4, 20, true, "KR")));
    }

    [Test]
    public void WrongHomePasswordUpdatesTheOpenBox()
    {
        var (host, action, _) = Field();
        action.OnEnterUgcMap(new EnterUgcMapMessage { Mode = 4 });
        Assert.That(host.BoxErrors, Is.EqualTo(new[] { 0xb0b }));
        Assert.That(host.Boxes, Is.Empty);
    }

    [Test]
    public void PrivateHomeIsAPlainBox()
    {
        var (host, action, _) = Field();
        action.OnEnterUgcMap(new EnterUgcMapMessage { Mode = 11 });
        Assert.That(host.TextBoxes, Has.Count.EqualTo(1));
        Assert.That(host.Notices, Is.Empty);
    }

    [Test]
    public void HomePasswordBoxNeedsThePlayer()
    {
        var (host, action, _) = Field();
        host.HasPlayer = false;
        action.OnEnterUgcMap(new EnterUgcMapMessage { Mode = 3, PortalId = 5 });
        Assert.That(host.Inputs, Is.Empty);
        Assert.That(action.PendingMove, Is.Null);
    }

    [Test]
    public void EnterUgcMapPasswordBoxReadsAndAnswers()
    {
        var w = new ByteWriter();
        w.WriteByte(3); w.WriteInt(5); w.WriteInt(1); w.WriteInt(2); w.WriteLong(3); w.WriteInt(4); w.WriteByte(1);
        var m = EnterUgcMapMessage.Read(new ByteReader(w.Buffer.AsSpan(0, w.Length).ToArray()));
        var (host, action, _) = Field();
        action.OnEnterUgcMap(m);
        host.Inputs.Single().answer(0, "pw");
        Assert.That(host.Sent, Is.EqualTo(new IOutPacket[] { new RequestMoveFieldHome(5, 1, 2, 3, "pw") }));
    }

    [TestCase(3)]
    [TestCase(4)]
    [TestCase(5)]
    [TestCase(6)]
    public void TheHomeMoveModesSendTheirMode(int mode)
    {
        var (host, action, _) = Field();
        Assert.That(action.SendMoveFieldHomeMode(mode), Is.True);
        Assert.That(host.Sent, Is.EqualTo(new IOutPacket[] { new RequestMoveFieldMode((byte)mode) }));
    }

    [TestCase(4, 0x17)]
    [TestCase(5, 0x18)]
    public void TheDesignAndBlueprintMovesStopAtTheirTutorialLimit(int mode, int limit)
    {
        var (host, action, _) = Field();
        host.Limits.Add(limit);
        Assert.That(action.SendMoveFieldHomeMode(mode), Is.False);
        Assert.That(host.Sent, Is.Empty);
        Assert.That(host.Notices, Has.Count.EqualTo(1));
    }

    [TestCase(3)]
    [TestCase(6)]
    public void TheReturnAndModelHouseMovesIgnoreTheTutorialLimits(int mode)
    {
        var (host, action, _) = Field();
        host.Limits.Add(0x17); host.Limits.Add(0x18);
        Assert.That(action.SendMoveFieldHomeMode(mode), Is.True);
    }

    [Test]
    public void ARunningPortalLockStopsTheHomeMoveWithItsBox()
    {
        var (host, action, _) = Field();
        action.Locks.GetOrAdd(0, 0, 0, 0).Until = host.ServerTime + 60;
        Assert.That(action.SendMoveFieldHomeMode(4), Is.False);
        Assert.That(host.Sent, Is.Empty);
        Assert.That(host.Boxes.Single().id, Is.EqualTo(0xb0c));
    }

    [Test]
    public void AnEndedPortalLockIsRemovedAndTheHomeMoveGoes()
    {
        var (host, action, _) = Field();
        action.Locks.GetOrAdd(0, 0, 0, 0).Until = host.ServerTime - 1;
        Assert.That(action.SendMoveFieldHomeMode(5), Is.True);
        Assert.That(action.Locks.Find(0, 0, 0, 0), Is.Null);
    }

    [Test]
    public void OnlyTheModesThreeFourAndFiveAreHomeMoves()
    {
        var (host, action, _) = Field();
        Assert.That(action.SendMoveFieldHomeMode(2), Is.False);
        Assert.That(host.Sent, Is.Empty);
    }

    /// <summary>
    /// WorldService::RegisterPortal (@0x141bc1720, worldservice_1.cpp:9035-9101) + Unk_PortalBox::FUN_14169b080
    /// (@0x14169b080, portal.cpp:117, 131-132): a spawned portal (quest type 6, MS2RoomEnterPortal) inherits its template's
    /// PortalOffset (0, 0, 100), so its box centre sits 100 above Position and covers [Position.Z - 75, Position.Z + 275]
    /// for a 200x50x350 quest portal.
    /// </summary>
    [Test]
    public void ASpawnedQuestPortalUsesItsTemplatePortalOffset()
    {
        var (_, _, portals) = Field();
        portals.Apply(new FieldPortalMessage
        {
            Mode = 0, Id = 100208689, Type = 6, TargetMap = 2000128, Visible = true, Enabled = true,
            Position = new Vector3(-867, -4352, 4799), Rotation = new Vector3(0, 0, -45), Dimension = new Vector3(200, 50, 350),
            Model = "Eff_Com_Portal_E_Quest", EndTick = 481051889, StartTick = 480752489,
        });
        var p = portals.ById(100208689);
        Assert.That(p, Is.Not.Null);
        Assert.That(p.Offset, Is.EqualTo(new Vec3(0, 0, 100)));
        Assert.That(p.Center, Is.EqualTo(new Vec3(-867, -4352, 4899)));
        Assert.That(p.Contains(new Vec3(-867, -4352, 4801)), Is.True, "standing on floor inside quest portal");
        Assert.That(p.Contains(new Vec3(-867, -4352, 5050)), Is.True, "upper half shifted by PortalOffset +100 Z");
        Assert.That(p.Contains(new Vec3(-867, -4352, 4700)), Is.False, "below box bottom (4899 - 175 = 4724)");
    }

    /// <summary>Both spawned portal templates (MS2RoomEnterPortal and Portal_Type_A) carry PortalOffset (0, 0, 100) in the game data.</summary>
    [Test]
    [GameData]
    public void SpawnedPortalTemplatesDefinePortalOffset()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var flats = new FlatLibrary(packs);
        foreach (string name in new[] { "MS2RoomEnterPortal", "Portal_Type_A" })
        {
            var flat = flats.Get(name);
            Assert.That(flat, Is.Not.Null, name);
            Assert.That(flat.Props.TryGetValue("PortalOffset", out var raw), Is.True, $"{name} PortalOffset");
            var e = new FieldEntity { Raw = new XEntity { ModelName = name }, Flat = flat };
            Assert.That(e.Vector("PortalOffset"), Is.EqualTo(new Vec3(0, 0, 100)), name);
        }
    }
}

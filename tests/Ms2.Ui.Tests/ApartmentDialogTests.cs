using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The GMS2 UIApartmentDialog (0x4e75, movie uiapartmentdialog, <see cref="ApartmentDialogController"/>): the free
/// rooms and broker state, the fill on the movie (needs MS2_GMS2_DATA), the doors, the room number box and its error.</summary>
[DataFixture]
[NonParallelizable]
public class ApartmentDialogTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();
    static GameTables tables { get => tablesBySet.Value; set => tablesBySet.Value = value; }
    static readonly PerDataSet<GameTables> tablesBySet = new();

    /// <summary>A GMS2 apartment field and its sellType 2 group (ugcmap 02000033, group 1, indoorCount 100).</summary>
    const int Map = 2000033, Group = 1, Portal = 7, Target = 2000034;
    const long Me = 77, Other = 88;

    static void Setup()
    {
        var d = DataSets.Dir();
        packs ??= TestData.Packs(d);
        src ??= TestData.Movies(packs);
        tables ??= GameTables.Shared(packs, "en");
    }

    static UiHost Load(UiController c, string movie = null)
    {
        Setup();
        var (rt, p) = src.Open(movie ?? c.Movie, r => r.Budget = 20_000_000, c.Libraries);
        p.StageW = 1920; p.StageH = 1080;
        var h = new UiHost(p, c, new UiModel(tables));
        Assert.That(h.Load(), Is.True, c.Movie + " load: " + string.Join("; ", rt.Errors) + " missing: " + string.Join("; ", rt.Missing.Keys));
        for (int i = 0; i < 3; i++) p.Tick();
        return h;
    }

    MessageBoxController layerBefore;

    [SetUp] public void KeepLayer() => layerBefore = MessageBoxQueue.Layer;
    [TearDown] public void RestoreLayer() => MessageBoxQueue.Layer = layerBefore;

    static UgcMapTable.UgcGroup Row(int sellType, int indoor) => new(false, 0, []) { SellType = sellType, IndoorCount = indoor };

    static CubePlots Plots(params (int Block, long Owner)[] owners)
    {
        var p = new CubePlots();
        foreach (var (block, owner) in owners) p.SetOwner(Group, block, "n" + owner, owner);
        return p;
    }

    [Test]
    [GameData("gms2")]
    public void TheApartmentGroupsReadTheirIndoorCount()
    {
        Setup();
        var maps = new UgcMapTable(packs);
        var a = maps.GroupOf(2000033, 1);
        var b = maps.GroupOf(2000107, 1);
        Assert.That((a?.SellType, a?.IndoorCount), Is.EqualTo(((int?)2, (int?)100)));
        Assert.That((b?.SellType, b?.IndoorCount), Is.EqualTo(((int?)2, (int?)50000)));
    }

    [Test]
    public void TheFreeRoomsAreTheIndoorCountLessTheOwnedRooms()
    {
        // @0x1409308d0: sellType 2 = indoorCount - the plot's owners; other rows 1 while block 0 is free; no row 0
        Assert.That(ApartmentDialogController.FreeRooms(Row(2, 100), Plots((1001, Me), (1002, Other)), Group), Is.EqualTo(98));
        Assert.That(ApartmentDialogController.FreeRooms(Row(2, 100), null, Group), Is.EqualTo(100));
        Assert.That(ApartmentDialogController.FreeRooms(Row(2, 2), Plots((1001, Me), (1002, Other)), Group), Is.EqualTo(0));
        Assert.That(ApartmentDialogController.FreeRooms(Row(1, 0), Plots(), Group), Is.EqualTo(1));
        Assert.That(ApartmentDialogController.FreeRooms(Row(1, 0), Plots((0, Me)), Group), Is.EqualTo(0));
        Assert.That(ApartmentDialogController.FreeRooms(null, Plots(), Group), Is.EqualTo(0));
        // another plot's owners do not count
        var p = Plots((1001, Me));
        p.SetOwner(Group + 1, 1001, "x", Other);
        Assert.That(p.OwnerCount(Group), Is.EqualTo(1));
        Assert.That(p.OwnerCount(Group + 5), Is.EqualTo(0));
    }

    [Test]
    public void TheBrokerStateIsMyHouseThenNoRoomThenBuy()
    {
        // @0x140930da0
        Assert.That(ApartmentDialogController.BrokerStateOf((Map, Group), Map, Group, 0), Is.EqualTo(0x31));
        Assert.That(ApartmentDialogController.BrokerStateOf((Map, Group + 1), Map, Group, 0), Is.EqualTo(0x2f));
        Assert.That(ApartmentDialogController.BrokerStateOf(null, Map, Group, 3), Is.EqualTo(0));
        Assert.That(ApartmentDialogController.BrokerStateOf((Map + 1, Group), Map, Group, 3), Is.EqualTo(0));
    }

    [Test]
    public void TheOwnRoomIsTheFirstBlockOwnedByTheAccount()
    {
        var p = Plots((1005, Me), (1002, Other), (1003, Me));
        Assert.That(p.FirstBlockOwnedBy(Group, Me), Is.EqualTo(1003));
        Assert.That(p.FirstBlockOwnedBy(Group, Other), Is.EqualTo(1002));
        Assert.That(p.FirstBlockOwnedBy(Group, 5), Is.EqualTo(0));
        Assert.That(p.FirstBlockOwnedBy(Group + 1, Me), Is.EqualTo(0));
    }

    sealed class Probe
    {
        public readonly List<(int Target, int Portal, int Group, int Room)> Moves = new();
        public readonly List<int> LastUsed = new();
        public readonly List<MessageBoxData> Boxes = new();
        public readonly List<(int Group, int Map)> RealEstate = new();
        public int Next;
    }

    static (ApartmentDialogController c, Probe p) Dialog(CubePlots plots = null, (int, int)? own = null, UgcMapTable maps = null)
    {
        var p = new Probe();
        var c = new ApartmentDialogController
        {
            FieldId = () => Map,
            Maps = () => maps,
            Plots = () => plots,
            OwnPlot = () => own,
            OwnAccountId = () => Me,
            MapText = id => "map" + id,
            CommonByKey = k => k,
            ActionKeyName = a => a == ApartmentDialogController.MoveAction ? "F" : "?",
            KeyBound = (k, a) => k == 70 && a == ApartmentDialogController.MoveAction,
            SetLastUsedPortal = p.LastUsed.Add,
            SendMove = (t, portal, g, room) => p.Moves.Add((t, portal, g, room)),
            OpenRealEstate = (g, m) => p.RealEstate.Add((g, m)),
            ShowBox = p.Boxes.Add,
            NextBox = () => p.Next++,
        };
        c.Select(Target, Portal, Group);
        return (c, p);
    }

    [Test]
    public void TheRoomNumberAnswerMovesToFloorTimesAThousandPlusTheNumberLessAThousand()
    {
        // OnMessage @0x140cf5570: split on ',', _wtoi of parts 1 and 2, 0x14050a140, then the move
        var (c, p) = Dialog();
        Assert.That(c.OnMessageBox(null, 0, "roomNumber,2,5"), Is.True);
        Assert.That(c.OnMessageBox(null, 0, "roomNumber, 3x,12"), Is.True);
        Assert.That(c.OnMessageBox(null, 0, "roomNumber,,"), Is.True);
        Assert.That(p.Moves, Is.EqualTo(new[] { (Target, Portal, Group, 1005), (Target, Portal, Group, 2012), (Target, Portal, Group, -1000) }));
        Assert.That(p.LastUsed, Is.EqualTo(new[] { Portal, Portal, Portal }));
        // fewer than three parts (the client throws): nothing; another button or tag: the next box
        Assert.That(c.OnMessageBox(null, 0, "roomNumber,2"), Is.True);
        Assert.That(c.OnMessageBox(null, 1, "roomNumber,2,5"), Is.True);
        Assert.That(c.OnMessageBox(null, 0, "other,2,5"), Is.True);
        Assert.That(p.Moves, Has.Count.EqualTo(3));
        Assert.That(p.Next, Is.EqualTo(2));
    }

    [Test]
    public void TheMoveNeedsThePlayerAndThePortal()
    {
        var (c, p) = Dialog();
        c.HasPlayer = () => false;
        c.Move(1005);
        c.HasPlayer = () => true;
        c.Select(Target, 0, Group);
        c.Move(1005);
        Assert.That(p.Moves, Is.Empty);
        Assert.That(p.LastUsed, Is.Empty);
    }

    static string Text(UiHost h, string name) => h.Get(h.Child(name), "text") as string;

    static void Click(UiHost h, object button) =>
        h.Invoke(button, "dispatchEvent", h.RT.Construct(h.RT.GetClass("scaleform.clik.events.ButtonEvent"), new object[] { "buttonClick" }));

    /// <summary>UIObject::vfunc_47 (uiapartmentdialog.cpp:126 and :141): the own pc's move and skill channels from the load
    /// to the unload, and with the skill channel the mouse wheel.</summary>
    [Test]
    [GameData("gms2")]
    public void TheWindowHoldsTheMoveKeyAndTheWheelUntilItUnloads()
    {
        Setup();
        var (c, _) = Dialog(Plots(), null, new UgcMapTable(packs));
        Assert.That((KeyInput.Shared.MoveHeld, KeyInput.WheelHeld), Is.EqualTo((false, false)));
        var h = Load(c);
        Assert.That((KeyInput.Shared.MoveHeld, KeyInput.WheelHeld, KeyInput.Shared.AttackHeld), Is.EqualTo((true, true, false)));
        c.Close();
        for (int i = 0; i < 120 && !c.IsClosed; i++) h.Player.Tick();   // the close tween
        Assert.That(c.IsClosed, Is.True);
        Assert.That((KeyInput.Shared.MoveHeld, KeyInput.WheelHeld), Is.EqualTo((false, false)));
    }

    [Test]
    [GameData("gms2")]
    public void TheOwnRoomFillsTheDoorsAndTheDoorsMove()
    {
        Setup();
        var maps = new UgcMapTable(packs);
        var (c, p) = Dialog(Plots((1005, Me), (1002, Other)), (Map, Group), maps);
        var h = Load(c);
        var row = maps.GroupOf(Map, Group);
        Assert.That(c.Style, Is.EqualTo(DropPickup.IsMeratId(row.ContractPriceItemCode) ? 1 : 0));
        Assert.That(c.BrokerState, Is.EqualTo(0x31));
        Assert.That(c.Room, Is.EqualTo(1005));
        Assert.That(Text(h, "m_title"), Is.EqualTo("map" + Map));
        Assert.That(Text(h, "m_myDoorText"), Is.EqualTo("s_apartment_myhome"));
        Assert.That(h.Get(h.Child("m_contractButton"), "visible"), Is.EqualTo(false));
        Assert.That(h.Get(h.Child("m_contractEffect"), "visible"), Is.EqualTo(false));
        var say = h.Child("m_brokerSay") as AsDisplayObject;
        Assert.That(say, Is.Not.Null);
        Assert.That(h.Get(h.Child("m_default", say), "text"), Is.EqualTo("s_realestate_broker_default_my_house"));
        Assert.That(h.Get(h.Child("m_say", say), "text"), Is.EqualTo("s_realestate_broker_click_my_house"));
        int first = c.Style == 1 ? 3 : 0;
        Assert.That(h.Get(h.Child("m_door" + first), "enabled"), Is.EqualTo(true));
        // the own door, the lobby door, then the key
        Click(h, h.Child("m_door" + first));
        Click(h, h.Child("m_door" + (first + 1)));
        Assert.That(c.KeyPressed(70), Is.True);
        Assert.That(c.KeyPressed(71), Is.False);
        Assert.That(p.Moves, Is.EqualTo(new[] { (Target, Portal, Group, 1005), (Target, Portal, Group, -1), (Target, Portal, Group, 1005) }));
        // the number door: input box 0xc with the prompt, tagged roomNumber, this window listening
        Click(h, h.Child("m_door" + (first + 2)));
        var box = p.Boxes.Single();
        Assert.That((box.Type, box.Msg, box.Extra), Is.EqualTo((0xc, "s_apartment_input_room_number", "roomNumber")));
        Assert.That(box.Listener, Is.SameAs(c));
        // the broker of an owned room plays its click only
        Click(h, h.Child("m_broker"));
        Assert.That(p.RealEstate, Is.Empty);
    }

    [Test]
    [GameData("gms2")]
    public void WithoutARoomTheContractButtonAndTheBrokerOpenTheRealEstate()
    {
        Setup();
        var maps = new UgcMapTable(packs);
        var (c, p) = Dialog(Plots((1002, Other)), null, maps);
        var h = Load(c);
        Assert.That(c.Room, Is.EqualTo(0));
        Assert.That(c.BrokerState, Is.EqualTo(0), "99 free rooms: buy");
        Assert.That(Text(h, "m_myDoorText"), Is.EqualTo("s_apartment_myhome_contract"));
        Assert.That(h.Get(h.Child("m_contractButton"), "visible"), Is.EqualTo(true));
        int first = c.Style == 1 ? 3 : 0;
        Assert.That(h.Get(h.Child("m_door" + first), "enabled"), Is.EqualTo(false));
        Click(h, h.Child("m_door" + first));
        Assert.That(c.KeyPressed(70), Is.True);
        Assert.That(p.Moves, Is.Empty, "no room: the own door and the key do not move");
        Click(h, h.Child("m_broker"));
        Click(h, h.Child("m_contractButton"));
        Assert.That(p.RealEstate, Is.EqualTo(new[] { (Group, Map), (Group, Map) }));
        c.RealEstateOpen = () => true;
        Click(h, h.Child("m_contractButton"));
        Assert.That(p.RealEstate, Has.Count.EqualTo(2), "an open plot window is not opened again");
        // the contract event: the fill again with the new room, the effect shown
        var plots = Plots((1002, Other), (1004, Me));
        c.Plots = () => plots;
        c.OnContracted();
        Assert.That(c.Room, Is.EqualTo(1004));
        Assert.That(h.Get(h.Child("m_contractEffect"), "visible"), Is.EqualTo(true));
        Assert.That(h.Get(h.Child("m_contractButton"), "visible"), Is.EqualTo(false));
    }

    [Test]
    [GameData("gms2")]
    public void TheNoRoomErrorGoesToTheOpenRoomNumberBox()
    {
        Setup();
        var box = new MessageBoxController();
        Load(box);
        MessageBoxQueue.Clear(0);
        MessageBoxQueue.Layer = box;
        var (c, _) = Dialog(Plots(), null, new UgcMapTable(packs));
        Assert.That(c.EnterError(1, box), Is.False, "not loaded");
        Load(c);
        Assert.That(c.EnterError(1, box), Is.False, "no box open");
        MessageBoxQueue.Show(MessageBoxQueue.Create(0, "x", null, "other"));
        Assert.That(c.EnterError(1, box), Is.False, "another box");
        MessageBoxQueue.Clear(0);
        MessageBoxQueue.Show(MessageBoxQueue.Create(0xc, "x", c, ApartmentDialogController.RoomNumberTag));
        Assert.That(box.CurrentBox?.Extra, Is.EqualTo("roomNumber"));
        Assert.That(c.EnterError(2, box), Is.False, "only mode 1");
        Assert.That(c.EnterError(1, box), Is.True);
        MessageBoxQueue.Clear(0);
    }
}

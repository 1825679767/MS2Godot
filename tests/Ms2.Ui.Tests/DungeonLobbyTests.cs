using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The dungeon lobby notice (UIDungeonLobby, uidungeonlobby.cpp) on its movie (needs MS2_DATA): the title and sub title the packet's
/// room and value give, and the web guide button for the raid groups. No test asserts a language-specific string.</summary>
[DataFixture]
public class DungeonLobbyTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();
    static GameTables tables { get => tablesBySet.Value; set => tablesBySet.Value = value; }
    static readonly PerDataSet<GameTables> tablesBySet = new();

    static GameTables Tables()
    {
        var d = DataSets.Dir();
        packs ??= new PackSet(d);
        src ??= new MovieSource(k => packs.FindByFileName("Resource/Gfx", k + ".gfx") is { } e ? packs.Read("Resource/Gfx", e) : null);
        return tables ??= GameTables.Shared(packs, "en");
    }

    static DungeonLobbyController Open(int roomId, int size, out UiHost host, bool guideRow = false)
    {
        var t = Tables();
        var model = new UiModel(t);
        if (guideRow)
        {
            model = new UiModel(GuideRows.Over(new GameTables(packs, "en"), "DungeonLobby"));
            model.Features.Add(UiController.WebGuideFeature);
        }
        var c = new DungeonLobbyController();
        c.OnRoomPacket(new DungeonWaiting(roomId, size));
        var (rt, p) = src.Open(c.Movie, r => r.Budget = 20_000_000, c.Libraries);
        p.StageW = 1920; p.StageH = 1080;
        host = new UiHost(p, c, model);
        Assert.That(host.Load(), Is.True, "load: " + string.Join("; ", rt.Errors) + " missing: " + string.Join("; ", rt.Missing.Keys));
        for (int i = 0; i < 5; i++) p.Tick();
        return c;
    }

    static string Text(UiHost h, string name)
    {
        var n = h.Child(name);
        Assert.That(n, Is.Not.Null, name);
        var f = h.Has(n, "htmlText") ? n : h.Child("textField", n);
        return Rt.ToString(h.Get(f, "text"));
    }

    static DungeonRoomData RoomOfGroup(Func<int, bool> group)
    {
        var r = Tables().DungeonRooms.RoomList.FirstOrDefault(x => group(x.GroupType));
        if (r == null) Assert.Ignore("no room of that group");
        return r;
    }

    [Test]
    public void TheClientsTypeNameAndUiIdAreTheDialogs()
    {
        var c = new DungeonLobbyController();
        Assert.That(c.TypeName, Is.EqualTo("DungeonLobby"));
        Assert.That(DungeonLobbyController.UiId, Is.EqualTo(0x4f21));
    }

    [Test]
    public void TheLobbyAndTheMetersAreAlwaysOnDialogs()
    {
        // ctors SetFlag(0, 1): UIDungeonLobby @0x140e176a0, UIPartyDPSDialog @0x141a7b050, UIChaosDPSDialog @0x140e05460
        var book = new PartyBook();
        var records = new BattleRecordManager();
        Assert.That(new DungeonLobbyController().AlwaysOn, Is.True, "lobby");
        Assert.That(new PartyDpsController(book, records).AlwaysOn, Is.True, "party meter");
        Assert.That(new ChaosDpsController(book, records).AlwaysOn, Is.True, "chaos meter");
    }

    [Test]
    public void ThePacketSetsTheRoomAndTheSecondValue()
    {
        var c = new DungeonLobbyController();
        c.OnRoomPacket(new DungeonWaiting(77, 5));
        Assert.That((c.RoomId, c.Size), Is.EqualTo((77, 5)));
    }

    [Test]
    [GameData]
    public void TheTitleAndTheSubTitleCarryTheRoomAndTheValue()
    {
        var room = RoomOfGroup(g => g > 0);
        Open((int)room.Id, 7, out var h);
        string title = Text(h, "m_title"), sub = Text(h, "m_subTitle");
        string name = Tables().FieldEnteranceName((int)room.Id) ?? "";
        Assert.That(title, Does.Contain(name));
        Assert.That(sub, Does.Contain("7"));
    }

    [Test]
    [GameData]
    public void ARoomNotInTheTableLeavesTheTexts()
    {
        Open(int.MaxValue, 3, out var h);
        Assert.That(Text(h, "m_subTitle"), Does.Not.Contain("3").Or.Empty);
    }

    [Test]
    [GameData]
    public void TheWebGuideButtonMovesRightOfTheTitleForARaidAndStaysHiddenForEveryGroup()
    {
        var raid = RoomOfGroup(g => g == 2 || g == 3);
        Open((int)raid.Id, 1, out var hr);
        var web = hr.Child("m_webGuideButton");
        Assert.That(Rt.ToBoolean(hr.Get(web, "visible")), Is.False, "BindWebGuideButton hides it: no WebGuideTable row for the lobby");
        double x = Rt.ToNumber(hr.Get(web, "x")), titleX = Rt.ToNumber(hr.Get(hr.Child("m_title"), "x"));
        Assert.That(x, Is.GreaterThan(titleX));

        var normal = RoomOfGroup(g => g > 0 && g != 2 && g != 3);
        Open((int)normal.Id, 1, out var hn);
        Assert.That(Rt.ToBoolean(hn.Get(hn.Child("m_webGuideButton"), "visible")), Is.False);
    }

    /// <summary>UIDungeonLobby (uidungeonlobby.cpp:104-114) with a "DungeonLobby" WebGuide row and feature 0x5f on: the raid groups (2, 3)
    /// move the shown button to the right of the title; every other group hides it (m_pWebGuideButton->vfunc_4(false), :113).</summary>
    [Test]
    [GameData]
    public void TheWebGuideButtonShowsForARaidAndIsHiddenForEveryOtherGroup()
    {
        var raid = RoomOfGroup(g => g == 2 || g == 3);
        Open((int)raid.Id, 1, out var hr, guideRow: true);
        var web = hr.Child("m_webGuideButton");
        Assert.That(Rt.ToBoolean(hr.Get(web, "visible")), Is.True, "a raid keeps the bound button");
        Assert.That(Rt.ToNumber(hr.Get(web, "x")), Is.GreaterThan(Rt.ToNumber(hr.Get(hr.Child("m_title"), "x"))));

        var normal = RoomOfGroup(g => g > 0 && g != 2 && g != 3);
        Open((int)normal.Id, 1, out var hn, guideRow: true);
        Assert.That(Rt.ToBoolean(hn.Get(hn.Child("m_webGuideButton"), "visible")), Is.False, "a normal group hides it");
    }
}

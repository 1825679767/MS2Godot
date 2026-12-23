using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The party window's observe button (UIPartyDialog::FillMemberObject flag 0x100, uipartydialog.cpp:1048-1075) and the
/// observed member's role (CPartyManager::SetLeaderByName, partymanager.cpp:681-706).
/// </summary>
public class PartyObserveTests
{
    const long Self = 2;

    static PartyUser User(long id, string name, int map = 2000177, ushort channel = 0, int instance = 7) =>
        new() { AccountId = id + 100, CharacterId = id, Name = name, Level = 50, Job = 100, Hp = 100, MaxHp = 100, MapId = map, Channel = channel, MapInstanceId = instance };

    static PartyBook Book()
    {
        var book = new PartyBook();
        book.Apply(new PartyInfo(false, 1, Self, new[]
        {
            new PartyInfoMember(false, User(Self, "Own")),
            new PartyInfoMember(false, User(3, "Archer")),
            new PartyInfoMember(false, User(4, "Priest")),
            new PartyInfoMember(false, User(5, "Elsewhere", map: 2000001, channel: 1, instance: 0)),
        }, false, 0), Self, true);
        return book;
    }

    static FieldData ObserveField(bool split = true) => new() { GlobalSplit = split, CheckPartyObserve = true };

    [Test]
    public void AMemberStartsWithTheCameraIconRole()
    {
        // CPartyMember::CPartyMember (partymember.cpp:18): role(1)
        var book = Book();
        Assert.That(book.Members.Select(m => m.ObserveRole), Is.All.EqualTo(1));
        Assert.That(book.ObservedName, Is.EqualTo(""));
    }

    [Test]
    public void SettingTheObservedNameSwapsTheRolesInTheClientsOrder()
    {
        // SetLeaderByName (:681): the same name does nothing; the old member to 1, the new to 2, each UpdateMember(0x100)
        var book = Book();
        var seen = new List<(string, int, int)>();
        book.MemberUpdated += (m, f) => seen.Add((m.User.Name, m.ObserveRole, f));
        book.SetObservedMemberName("Archer");
        Assert.That(seen, Is.EqualTo(new[] { ("Archer", 2, 0x100) }));
        Assert.That(book.ObservedName, Is.EqualTo("Archer"));
        seen.Clear();
        book.SetObservedMemberName("Archer");
        Assert.That(seen, Is.Empty, "the same name");
        book.SetObservedMemberName("priest");       // FindMemberByName ignores case (CompareNoCase)
        Assert.That(seen, Is.EqualTo(new[] { ("Archer", 1, 0x100), ("Priest", 2, 0x100) }));
        seen.Clear();
        book.ClearObservedMemberName();             // ClearLeaderName (:705): SetLeaderByName("")
        Assert.That(seen, Is.EqualTo(new[] { ("Priest", 1, 0x100) }));
        Assert.That(book.ObservedName, Is.EqualTo(""));
        Assert.That(book.Members.Select(m => m.ObserveRole), Is.All.EqualTo(1));
    }

    [Test]
    public void ANameWithNoMemberIsStillKept()
    {
        // SetLeaderByName keeps the name whether or not a member has it (:700)
        var book = Book();
        book.SetObservedMemberName("Stranger");
        Assert.That(book.ObservedName, Is.EqualTo("Stranger"));
        Assert.That(book.Members.Select(m => m.ObserveRole), Is.All.EqualTo(1));
    }

    [Test]
    public void ClearingThePartyDropsTheObservedName()
    {
        // ClearParty (:432): leaderName = ""
        var book = Book();
        book.SetObservedMemberName("Archer");
        book.Apply(new PartyDisband(), Self, true);
        Assert.That(book.ObservedName, Is.EqualTo(""));
    }

    [Test]
    public void TheObserveButtonShowsTheRoleOnlyWhenTheClientsChecksPass()
    {
        // FillMemberObject flag 0x100 (:1050-1073): the own member, alive, no split, no checkPartyObserve, another channel,
        // map or instance: 0; else the member's role
        var book = Book();
        bool dead = true;
        var c = new PartyController { Party = book, SelfCharacterId = Self, Field = ObserveField(), LocalPlayerDead = () => dead };
        int Mode(long id) => (int)c.MemberObject(book.Find(id), 0x100)["observeMode"];
        Assert.That(Mode(3), Is.EqualTo(1), "the camera icon");
        Assert.That(Mode(Self), Is.EqualTo(0), "the own member");
        Assert.That(Mode(5), Is.EqualTo(0), "another channel and map");
        book.SetObservedMemberName("Archer");
        Assert.That((Mode(3), Mode(4)), Is.EqualTo((2, 1)), "the watched member");
        dead = false;
        Assert.That(Mode(3), Is.EqualTo(0), "alive");
        dead = true;
        c.Field = ObserveField(split: false);
        Assert.That(Mode(3), Is.EqualTo(0), "no globalSplit");
        c.Field = new FieldData { GlobalSplit = true };
        Assert.That(Mode(3), Is.EqualTo(0), "no checkPartyObserve");
        c.Field = ObserveField();
        book.Find(3).User.MapInstanceId = 8;
        Assert.That(Mode(3), Is.EqualTo(0), "another instance");
    }

    [Test]
    public void TheObserveButtonReadsTheFieldOfTheMoment()
    {
        // FillMemberObject reads GetFieldData at each fill (:1053): a window opened in a town still shows the icon once the
        // party is in a room field that checks party observe, and hides it again back in the town
        var book = Book();
        FieldData now = new FieldData();
        var c = new PartyController { Party = book, SelfCharacterId = Self, CurrentField = () => now, LocalPlayerDead = () => true };
        int Mode() => (int)c.MemberObject(book.Find(3), 0x100)["observeMode"];
        Assert.That(Mode(), Is.EqualTo(0), "the town");
        now = ObserveField();
        Assert.That(Mode(), Is.EqualTo(1), "the room field");
        now = null;
        Assert.That(Mode(), Is.EqualTo(0), "no field");
    }
}

/// <summary>Every dungeon room's play fields that set checkPartyObserve, on each data set: the party window's observe
/// button over each such field (FillMemberObject flag 0x100, uipartydialog.cpp:1048-1075).</summary>
[DataFixture]
public class PartyObserveRoomsDataTests
{
    [Test, GameData]
    public void EveryRoomFieldThatChecksPartyObserveShowsTheCameraIconOnlyWithGlobalSplit()
    {
        using var packs = new PackSet(DataSets.Dir());
        var rooms = new DungeonRoomTable(packs, new ClientConstants(Array.Empty<KeyValuePair<string, string>>()));
        var fields = new Dictionary<uint, FieldData>();
        FieldData Of(uint id) => fields.TryGetValue(id, out var f) ? f : fields[id] = FieldData.FindById(packs, (int)id);

        var book = new PartyBook();
        book.Apply(new PartyInfo(false, 1, 2, new[]
        {
            new PartyInfoMember(false, new PartyUser { CharacterId = 2, Name = "Own", MapId = 1, MapInstanceId = 1 }),
            new PartyInfoMember(false, new PartyUser { CharacterId = 3, Name = "Other", MapId = 1, MapInstanceId = 1 }),
        }, false, 0), 2, true);
        var c = new PartyController { Party = book, SelfCharacterId = 2, LocalPlayerDead = () => true };

        var observeRooms = new List<uint>();
        var noSplit = new List<string>();
        var problems = new List<string>();
        int lobbies = 0;
        foreach (var room in rooms.RoomList.OrderBy(r => r.Id))
        {
            bool any = false;
            foreach (uint id in room.FieldIds.Distinct())
            {
                if (Of(id) is not { CheckPartyObserve: true } f) continue;
                c.Field = f;
                int mode = (int)c.MemberObject(book.Find(3), 0x100)["observeMode"];
                int want = f.GlobalSplit ? 1 : 0;
                if (mode != want) problems.Add($"room {room.Id} field {id}: observeMode {mode}, want {want}");
                if (f.GlobalSplit) any = true; else noSplit.Add($"room {room.Id} field {id}");
            }
            if (room.LobbyFieldId != 0 && Of(room.LobbyFieldId) is { CheckPartyObserve: true }) lobbies++;
            if (any) observeRooms.Add(room.Id);
        }
        TestContext.Progress.WriteLine($"{DataSets.Var}: {rooms.RoomCount} rooms, {observeRooms.Count} with a checkPartyObserve + globalSplit play field" +
            $" ({string.Join(" ", observeRooms)}); checkPartyObserve without globalSplit: {(noSplit.Count == 0 ? "none" : string.Join(", ", noSplit))}; lobbies with it: {lobbies}");
        Assert.That(observeRooms, Is.Not.Empty, "the data has rooms that allow party observe");
        Assert.That(problems, Is.Empty, string.Join("\n", problems));
    }

    [Test, GameData]
    public void SessionHidesDungeonTogglesEnterButtonAndDungeonName()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var movies = TestData.Movies(packs);
        var model = new UiModel(GameTables.Shared(packs, "en")) { HasLocalPlayer = true };
        var book = new PartyBook();
        book.Apply(new PartyInfo(false, 1, 2, new[]
        {
            new PartyInfoMember(false, new PartyUser { CharacterId = 2, Name = "Own", Level = 50, Hp = 100, MaxHp = 100 }),
            new PartyInfoMember(false, new PartyUser { CharacterId = 3, Name = "Ally", Level = 50, Hp = 100, MaxHp = 100 }),
        }, true, 23048003), 2, true);
        bool inDungeon = false;
        var c = new PartyController
        {
            Party = book,
            SelfCharacterId = 2,
            DungeonName = _ => "TestDungeon",
            SessionHidesDungeon = () => inDungeon,
        };
        var (_, p) = movies.Open(c.Movie, r => r.Budget = 20_000_000);
        p.StageW = 1280; p.StageH = 720; p.Translate = k => k.TrimStart('$');
        var h = new UiHost(p, c, model);
        Assert.That(h.Load(), Is.True);
        bool Shown(string name) => Rt.ToBoolean(h.Get(h.Child(name), "visible"));

        Assert.That(Shown("m_enterDungeon"), Is.True, "outside dungeon: enter button shown while matchmaking");
        Assert.That(Shown("m_dungeonName"), Is.True, "outside dungeon: dungeon name shown");
        int MemberCount() => Rt.ToInt32(h.Get(h.Child("m_container"), "numChildren"));
        Assert.That(MemberCount(), Is.EqualTo(2));

        inDungeon = true;
        c.RefreshAll();
        Assert.That(Shown("m_enterDungeon"), Is.False, "inside dungeon (FUN_140930b40): enter button hidden");
        Assert.That(Shown("m_dungeonName"), Is.False, "inside dungeon (FUN_140930b40): dungeon name hidden");
        Assert.That(MemberCount(), Is.EqualTo(2), "RefreshAll on an open party window must not duplicate members");

        c.RefreshAll();
        Assert.That(MemberCount(), Is.EqualTo(2), "repeated field-entry refreshes keep one slot per member");
    }

    [Test, GameData]
    public void TheCameraArrowFollowsAMovedPartyWindow()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var book = new PartyBook();
        book.Apply(new PartyInfo(false, 1, 2, new[]
        {
            new PartyInfoMember(false, new PartyUser { CharacterId = 2, Name = "Own", Level = 50, Hp = 100, MaxHp = 100 }),
            new PartyInfoMember(false, new PartyUser { CharacterId = 3, Name = "Ally", Level = 50, Hp = 100, MaxHp = 100 }),
        }, false, 0), 2, true);
        var c = new PartyController
        {
            Party = book, SelfCharacterId = 2, LocalPlayerDead = () => true,
            Field = new FieldData { GlobalSplit = true, CheckPartyObserve = true },
        };
        var (_, p) = TestData.Movies(packs).Open(c.Movie, r => r.Budget = 20_000_000);
        p.StageW = 1280; p.StageH = 720; p.Translate = k => k.TrimStart('$');
        var h = new UiHost(p, c, new UiModel(GameTables.Shared(packs, "en")) { HasLocalPlayer = true });
        Assert.That(h.Load(), Is.True);
        Assert.That(c.GuideCameraButtonPosition(), Is.Not.Null, "the other member's camera button");
        var home = c.GuideCameraButtonPosition().Value;

        // the touch controls move the window by its loader
        var t = p.HostLoader.Matrix;
        (t.Tx, t.Ty) = (97, -20);
        p.HostLoader.Matrix = t;
        Assert.That(c.GuideCameraButtonPosition(), Is.EqualTo((home.X + 97, home.Y - 20)));
    }

    [Test, GameData]
    public void ReturnUserBadgeFollowsMentoringShowIconAndReturnUserKind()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var book = new PartyBook();
        book.Apply(new PartyInfo(false, 1, 2, new[]
        {
            new PartyInfoMember(false, new PartyUser { CharacterId = 2, Name = "Own", ReturnUserKind = 0 }),
            new PartyInfoMember(false, new PartyUser { CharacterId = 3, Name = "Ret", ReturnUserKind = 2 }),
        }, false, 0), 2, true);
        Player StubPlayer() => new(new Runtime(), new System.Text.Json.Nodes.JsonObject { ["movie"] = "test" });

        // MentoringShowIcon true (uipartydialog.cpp:1079-1080): returnUser set to (m_180 == 2)
        var tOn = new GameTables(packs, "en") { MentoringShowIcon = true };
        var cOn = new PartyController { Party = book, SelfCharacterId = 2 };
        _ = new UiHost(StubPlayer(), cOn, new UiModel(tOn));
        Assert.That(cOn.MemberObject(book.Find(3), 0x1ff)["returnUser"], Is.EqualTo(true));
        Assert.That(cOn.MemberObject(book.Find(2), 0x1ff)["returnUser"], Is.EqualTo(false));
        Assert.That(cOn.MemberObject(book.Find(3), 0).ContainsKey("returnUser"), Is.False, "flags & 0x1ff == 0 omits returnUser");

        // MentoringShowIcon false: returnUser omitted
        var tOff = new GameTables(packs, "en") { MentoringShowIcon = false };
        var cOff = new PartyController { Party = book, SelfCharacterId = 2 };
        _ = new UiHost(StubPlayer(), cOff, new UiModel(tOff));
        Assert.That(cOff.MemberObject(book.Find(3), 0x1ff).ContainsKey("returnUser"), Is.False);
    }
}

using Ms2.Avm2;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Quest;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The friends' homes on the minimap: UIMinimapDialog's m_buddies and m_homes (BuildBuddyHomes @0x141a3ed50,
/// AddBuddyHome @0x141a3e2d0, vfunc_buddy_10 @0x141a385e0), the housing portal's icon (FUN_141a44850 @0x141a44850) and its
/// tooltip (UIMinimapEntityProxyPortal::BuildHousingText @0x141a33850).</summary>
public partial class HudTests
{
    static BuddyInfo Friend(long id, int homeMap, int plot = 3) => new()
    {
        Id = id, CharacterId = id + 100, Name = "F" + id, Level = 40, HomeMapId = homeMap, HomePlot = plot, HomeName = "Home" + id,
    };

    static BuddyBook FriendBook(params BuddyInfo[] entries)
    {
        var b = new BuddyBook();
        b.Apply(new BuddyMessage(1) { Entries = entries });
        return b;
    }

    MinimapIcons HomeIcons() => new(packs, new NpcTable(packs, "en"), new GameStrings(packs, "en"), new Dictionary<int, List<int>>(), Array.Empty<int>());

    [Test]
    [GameData]
    public void MinimapHousingPortalTakesTheHomeIconFirst()
    {
        Model();
        var icons = HomeIcons();
        Assert.That(icons.IndoorFields, Is.Not.Empty);
        int indoor = icons.IndoorFields.First(), outdoor = PortalField;
        Assert.That(icons.IsIndoor(outdoor), Is.False);
        // FUN_141a44850: the home icon on the home layer, no text, a field npc, shown by IsShown, state 2
        var e = icons.Portal(outdoor, indoor, 0, false, true, "my_home", true);
        Assert.That((e.Icon, e.Frame, e.Layer, e.Label, e.Visible, e.InFieldNpc, e.PortalState), Is.EqualTo(("my_home", "", "home", (string)null, true, true, 2)));
        Assert.That(icons.Portal(outdoor, indoor, 0, true, true, "friend_home").Icon, Is.EqualTo("friend_home"));
        // a type 4 portal and an outdoor destination keep the portal icon
        Assert.That(icons.Portal(outdoor, indoor, 4, true, true, "my_home").PortalState, Is.Not.EqualTo(2));
        Assert.That(icons.Portal(outdoor, outdoor + 1, 0, true, true, "my_home").Icon, Is.Not.EqualTo("my_home"));
        // no home icon: not state 2
        Assert.That(icons.Portal(outdoor, indoor, 0, true, true, null).PortalState, Is.Not.EqualTo(2));
    }

    [Test]
    [GameData]
    public void MinimapFriendHomesMarkTheFieldListThePortalsAndFollowTheBuddyEvents()
    {
        Model();
        var icons = HomeIcons();
        int indoor = icons.IndoorFields.First();
        var book = FriendBook(Friend(1, indoor), Friend(2, indoor, 4), Friend(3, PortalField), Friend(4, 0));
        var c = new MinimapController { ImageName = "map/minimap/02000001.dds", LocalPlayer = () => (default, 90f, false), Viewport = NpcView };
        c.FieldId = PortalField;
        c.Buddies = book;
        c.MapNameOf = id => icons.MapName(id);
        c.BuddyHomeAddress = b => "addr" + b.Id;
        c.HousePosition = plot => plot == 3 ? new Vec3(300, -200, 0) : null;
        var portals = new LivePortals(PortalField, null, null, null);
        portals.Attach(new[] { PortalXblock(1, indoor, new Vec3(10, 20, 0)) });
        portals.Apply(PortalAdd(1));
        c.WatchPortals(portals, icons, PortalField);
        var h = Load(c, Model());
        Assert.That(c.OnCallback("onFieldLoadComplete", new object[] { c.FieldClip }), Is.True);
        Assert.That(h.RT.Errors, Is.Empty);
        string Tip(MinimapController.Mark m) => (string)h.Get((AsObject)m.UserFunction(new object[] { "tooltip" }), "text");
        string Key(string key, params object[] a) => Ms2.Quest.ClientFormat.Format(c.Model.Tables.Common(key) ?? "", a);
        Assert.That(Key("s_worldmap_tooltip_friendhome", "x"), Does.Contain("x"));
        Assert.That(Key("s_minimap_tooltip_function_portal", "a", "b"), Does.Contain("a").And.Contain("b"));

        // BuildBuddyHomes: the friends with a home map are listed under it; the one on this field has its mark (type 5)
        Assert.That(c.HomeList(indoor), Is.EqualTo(new long[] { 1, 2 }));
        Assert.That(c.HomeList(PortalField), Is.Null, "only the indoor destinations of the portals are listed");
        var mark = c.BuddyMarks.Single();
        Assert.That((mark.Entity.Icon, mark.Entity.Layer, mark.GroupType), Is.EqualTo(("friend_home", "home", 5)));
        Assert.That(mark.Clip, Is.Not.Null);
        Assert.That(Tip(mark), Is.EqualTo(Key("s_worldmap_tooltip_friendhome", "addr3")));

        // the portal into the indoor field is drawn as a friend's home and says who lives there
        var portal = c.Marks.Single(m => m.HasPortal);
        Assert.That((portal.Entity.Icon, portal.Entity.Layer, portal.Entity.PortalState), Is.EqualTo(("friend_home", "home", 2)));
        string friends = Key("s_worldmap_tooltip_friendhome", "addr1") + "\n" + Key("s_worldmap_tooltip_friendhome", "addr2");
        Assert.That(Tip(portal), Is.EqualTo(Key("s_minimap_tooltip_function_portal", icons.MapName(indoor), Key("s_minimap_tooltip_normal_alignleft", friends))));

        // the player's own home on that map: my_home and its address first
        c.OwnHomeMapId = () => indoor;
        c.HomeAddress = () => "Mine";
        Assert.That(c.HomeIconFor(indoor), Is.EqualTo("my_home"));
        string text = c.BuildHousingText(indoor);
        Assert.That(text.IndexOf("Mine"), Is.GreaterThanOrEqualTo(0).And.LessThan(text.IndexOf("addr1")));
        c.OwnHomeMapId = () => null;

        // vfunc_buddy_10: friend 1 moves to this field (n: the field it left), friend 2 goes away (home 0)
        book.FindById(1).HomeMapId = PortalField;
        c.OnBuddyEvent(BuddyEventKind.Moved, 1, indoor);
        Assert.That(c.HomeList(indoor), Is.EqualTo(new long[] { 2 }));
        Assert.That(c.BuddyMarks.Count, Is.EqualTo(2));
        book.FindById(2).HomeMapId = 0;
        c.OnBuddyEvent(BuddyEventKind.Moved, 2, indoor);
        Assert.That(c.HomeList(indoor), Is.Empty);
        Assert.That(c.HomeIconFor(indoor), Is.Null, "no home left under it");
        // a friend who moves from this field to another one: its mark goes, its home is listed there; and back again
        book.FindById(3).HomeMapId = indoor;
        c.OnBuddyEvent(BuddyEventKind.Moved, 3, PortalField);
        Assert.That(c.BuddyMarks.Select(Tip), Is.EqualTo(new[] { Key("s_worldmap_tooltip_friendhome", "addr1") }), "the home left has no mark here any more");
        Assert.That(c.HomeList(indoor), Is.EqualTo(new long[] { 3 }));
        book.FindById(3).HomeMapId = PortalField;
        c.OnBuddyEvent(BuddyEventKind.Moved, 3, indoor);
        Assert.That(c.BuddyMarks.Count, Is.EqualTo(2));
        Assert.That(c.HomeList(indoor), Is.Empty);
        // vfunc_buddy_5 and vfunc_buddy_4: the mark goes, only with n set for a block
        var one = c.BuddyMarks.First(m => Tip(m) == Key("s_worldmap_tooltip_friendhome", "addr1"));
        c.OnBuddyEvent(BuddyEventKind.Blocked, 1, 0);
        Assert.That(c.BuddyMarks.Count, Is.EqualTo(2));
        c.OnBuddyEvent(BuddyEventKind.Blocked, 1, 1);
        Assert.That(c.BuddyMarks.Count, Is.EqualTo(1));
        Assert.That(one.Clip, Is.Null);
        c.OnBuddyEvent(BuddyEventKind.Removed, 3, 0);
        Assert.That(c.BuddyMarks, Is.Empty);
        // vfunc_buddy_3: a friend accepted with a home on another map is listed under it
        book.FindById(4).HomeMapId = indoor;
        c.OnBuddyEvent(BuddyEventKind.Accepted, 4, 0);
        Assert.That(c.HomeList(indoor), Is.EqualTo(new long[] { 4 }));
        Assert.That(h.RT.Errors, Is.Empty);
    }

    /// <summary>UpdatePortal (uiminimapentity.cpp:3323-3331): FindPortalNpc's quest state (bSpecial) is read first and the home
    /// icon is only tried when there is none.</summary>
    [Test]
    [GameData]
    public void MinimapHousingPortalKeepsTheQuestNpcsIconOverTheHome()
    {
        Model();
        int indoor = HomeIcons().IndoorFields.First();
        var icons = new MinimapIcons(packs, new NpcTable(packs, "en"), new GameStrings(packs, "en"),
            new Dictionary<int, List<int>> { [indoor] = new() { 11000001, 11000002 } }, Array.Empty<int>());
        var book = FriendBook(Friend(1, indoor));
        NpcQuestMarks.Minimap Quest(string frame, int score) => new(new NpcQuestMarks.Mark(0, 100, 0), frame, "quest_epic", "guide " + frame, "t", score);
        var states = new Dictionary<int, NpcQuestMarks.Minimap>();
        var c = new MinimapController { ImageName = "map/minimap/02000001.dds", LocalPlayer = () => (default, 90f, false), Viewport = NpcView };
        c.FieldId = PortalField;
        c.Buddies = book;
        c.MapNameOf = id => icons.MapName(id);
        c.NpcQuest = id => states.TryGetValue(id, out var q) ? q : NpcQuestMarks.Minimap.None;
        var portals = new LivePortals(PortalField, null, null, null);
        portals.Attach(new[] { PortalXblock(1, indoor, new Vec3(10, 20, 0)) });
        portals.Apply(PortalAdd(1, minimap: false));   // the clip (IsShown) and the minimap flag disagree on every turn
        c.WatchPortals(portals, icons, PortalField);
        var h = Load(c, Model());
        var portal = c.Marks.Single(m => m.HasPortal);
        // no npc of the field has a quest: the friend's home icon
        Assert.That((portal.Entity.Icon, portal.Entity.PortalState), Is.EqualTo(("friend_home", 2)));

        // a quest event: the best score of the field's npcs wins (the first on a tie), and its icon beats the home icon
        states[11000001] = Quest("quest_low", 5);
        states[11000002] = Quest("quest_high", 9);
        c.OnQuestEvent(true);
        for (int i = 0; i < 8; i++) c.Process((ulong)(i * 100));
        Assert.That((portal.Entity.Icon, portal.Entity.Frame, portal.Entity.Layer, portal.Entity.Guide, portal.Entity.PortalState),
            Is.EqualTo(("quest", "quest_high", "quest_epic", "guide quest_high", 1)));

        // equal scores: the first npc wins (strictly greater replaces, GetBestNpcQuestState @0x1416d1800)
        states[11000001] = Quest("quest_first", 7);
        states[11000002] = Quest("quest_second", 7);
        c.OnQuestEvent(true);
        for (int i = 8; i < 12; i++) c.Process((ulong)(i * 100));
        Assert.That(portal.Entity.Frame, Is.EqualTo("quest_first"));

        // CheckNpc(group, npc) hides the higher npc: the lower one's quest is the best
        states[11000001] = Quest("quest_low", 5);
        states[11000002] = Quest("quest_high", 9);
        c.PortalNpcMaskPass = (field, npc) => field == indoor && npc != 11000002;
        c.OnQuestEvent(true);
        for (int i = 12; i < 16; i++) c.Process((ulong)(i * 100));
        Assert.That(portal.Entity.Frame, Is.EqualTo("quest_low"));
        c.PortalNpcMaskPass = (_, _) => true;

        // the quest is gone again: the home icon returns
        states.Clear();
        c.OnQuestEvent(true);
        for (int i = 16; i < 24; i++) c.Process((ulong)(i * 100));
        Assert.That((portal.Entity.Icon, portal.Entity.PortalState), Is.EqualTo(("friend_home", 2)));

        // an unchanged portal is not rebuilt on every portal turn, even while its clip and its minimap flag disagree
        var resolve = portal.FromPortal;
        int rebuilt = 0;
        portal.FromPortal = () => { rebuilt++; return resolve(); };
        for (int i = 24; i < 56; i++) c.Process((ulong)(i * 100));
        Assert.That(rebuilt, Is.LessThanOrEqualTo(1), "FromPortal runs again only when one of its inputs moved");
        Assert.That(h.RT.Errors, Is.Empty);
    }

    /// <summary>GetGroupNpcs (fieldmetatable.cpp:540-558): from an outdoor field a portal's group is the destination plus the
    /// fields its indoor portals reach, so a quest npc standing there marks the portal.</summary>
    [Test]
    [GameData]
    public void MinimapHousingPortalReadsTheQuestNpcsOfTheIndoorClosure()
    {
        Model();
        var fields = HomeIcons().IndoorFields.Take(2).ToArray();
        int indoor = fields[0], reached = fields[1];
        var icons = new MinimapIcons(packs, new NpcTable(packs, "en"), new GameStrings(packs, "en"),
            new Dictionary<int, List<int>> { [indoor] = new() { 11000001 }, [reached] = new() { 11000002 } }, Array.Empty<int>(),
            f => f == indoor ? new List<int> { indoor, reached } : new List<int> { f });
        NpcQuestMarks.Minimap Quest(string frame, int score) => new(new NpcQuestMarks.Mark(0, 100, 0), frame, "quest_epic", "guide " + frame, "t", score);
        var c = new MinimapController { ImageName = "map/minimap/02000001.dds", LocalPlayer = () => (default, 90f, false), Viewport = NpcView };
        c.FieldId = PortalField;
        c.MapNameOf = id => icons.MapName(id);
        c.NpcQuest = id => id == 11000002 ? Quest("quest_far", 4) : NpcQuestMarks.Minimap.None;
        var portals = new LivePortals(PortalField, null, null, null);
        portals.Attach(new[] { PortalXblock(1, indoor, new Vec3(10, 20, 0)) });
        portals.Apply(PortalAdd(1));
        c.WatchPortals(portals, icons, PortalField);
        var h = Load(c, Model());
        var portal = c.Marks.Single(m => m.HasPortal);
        Assert.That((portal.Entity.Icon, portal.Entity.Frame, portal.Entity.PortalState), Is.EqualTo(("quest", "quest_far", 1)));
        Assert.That(h.RT.Errors, Is.Empty);
    }

    /// <summary>FUN_1406fb610 / IsNpcInField (FUN_1406fbb50): an npc whose pair has a time window is only there while the
    /// window is open, for the quest npc of a housing portal and for its function-icon npc.</summary>
    [Test]
    [GameData]
    public void MinimapHousingPortalSkipsNpcsOutsideTheirTimeWindow()
    {
        Model();
        int indoor = HomeIcons().IndoorFields.First();
        var timed = new HashSet<(int Npc, int Field)> { (11000002, indoor) };
        bool open = false;
        var icons = new MinimapIcons(packs, new NpcTable(packs, "en"), new GameStrings(packs, "en"),
            new Dictionary<int, List<int>> { [indoor] = new() { 11000001, 11000002 } }, Array.Empty<int>(), null, timed, (n, f) => open);
        NpcQuestMarks.Minimap Quest(string frame, int score) => new(new NpcQuestMarks.Mark(0, 100, 0), frame, "quest_epic", "guide " + frame, "t", score);
        var c = new MinimapController { ImageName = "map/minimap/02000001.dds", LocalPlayer = () => (default, 90f, false), Viewport = NpcView };
        c.FieldId = PortalField;
        c.MapNameOf = id => icons.MapName(id);
        c.NpcQuest = id => id == 11000002 ? Quest("quest_seasonal", 4) : NpcQuestMarks.Minimap.None;
        c.NpcWindowStamp = () => open ? 1 : 0;
        var portals = new LivePortals(PortalField, null, null, null);
        portals.Attach(new[] { PortalXblock(1, indoor, new Vec3(10, 20, 0)) });
        portals.Apply(PortalAdd(1));
        c.WatchPortals(portals, icons, PortalField);
        var h = Load(c, Model());
        var portal = c.Marks.Single(m => m.HasPortal);
        Assert.That(portal.Entity.Icon, Is.Not.EqualTo("quest"), "the seasonal npc's window is shut");
        Assert.That(icons.GroupNpcs(PortalField, indoor), Is.EqualTo(new[] { 11000001 }));
        open = true;
        Assert.That(icons.GroupNpcs(PortalField, indoor), Is.EqualTo(new[] { 11000001, 11000002 }));
        c.InvalidateEntities();      // RefreshPortal reads a portal only then; no quest event came
        for (int i = 0; i < 8; i++) c.Process((ulong)(i * 100));
        Assert.That((portal.Entity.Icon, portal.Entity.Frame), Is.EqualTo(("quest", "quest_seasonal")), "the window opened without a quest event");
        open = false;
        c.InvalidateEntities();
        for (int i = 8; i < 16; i++) c.Process((ulong)(i * 100));
        Assert.That(portal.Entity.Icon, Is.Not.EqualTo("quest"), "and closed again");
        Assert.That(h.RT.Errors, Is.Empty);
    }

    [Test]
    [GameData]
    public void MinimapHousingTooltipListsFiveHomesAndThenDots()
    {
        Model();
        var icons = HomeIcons();
        int indoor = icons.IndoorFields.First();
        var all = Enumerable.Range(1, 7).Select(i => Friend(i, indoor)).ToArray();
        var c = new MinimapController { ImageName = "map/minimap/02000001.dds", LocalPlayer = () => (default, 90f, false), Viewport = NpcView };
        c.FieldId = PortalField;
        c.Buddies = FriendBook(all);
        c.MapNameOf = id => icons.MapName(id);
        c.BuddyHomeAddress = b => "addr" + b.Id;
        var portals = new LivePortals(PortalField, null, null, null);
        portals.Attach(new[] { PortalXblock(1, indoor, new Vec3(10, 20, 0)) });
        portals.Apply(PortalAdd(1));
        c.WatchPortals(portals, icons, PortalField);
        Load(c, Model());
        Assert.That(c.OnCallback("onFieldLoadComplete", new object[] { c.FieldClip }), Is.True);
        string Key(string key, params object[] a) => Ms2.Quest.ClientFormat.Format(c.Model.Tables.Common(key) ?? "", a);
        var lines = Enumerable.Range(1, 5).Select(i => Key("s_worldmap_tooltip_friendhome", "addr" + i)).Append(Key("s_worldmap_tooltip_friendhome", "..."));
        Assert.That(c.BuildHousingText(indoor), Is.EqualTo(Key("s_minimap_tooltip_function_portal", icons.MapName(indoor),
            Key("s_minimap_tooltip_normal_alignleft", string.Join("\n", lines)))));
    }
}

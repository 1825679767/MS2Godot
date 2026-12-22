using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The chat item links' preview: UIMessenger::vfunc_45 "itemPreview" (uimessenger.cpp:4643-4652) and
/// UIGroupMessenger::vfunc_45 "itemPreview" (uigroupmessenger.cpp:625-634). Each looks the uid up in its browser's linked
/// items and calls ItemPreviewMgr::OpenPreview(item, 0) only while ItemPreviewMgr::IsHudOn (itempreview.cpp:915: m_bHudOn);
/// an unknown uid and the HUD off do nothing. Needs the game data for the item table and the movies.
/// </summary>
[DataFixture]
public class ChatItemPreviewTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static KeyTable keys { get => keysBySet.Value; set => keysBySet.Value = value; }
    static readonly PerDataSet<KeyTable> keysBySet = new();
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();
    static GameTables tables { get => tablesBySet.Value; set => tablesBySet.Value = value; }
    static readonly PerDataSet<GameTables> tablesBySet = new();

    const long LinkUid = 77;
    const int LinkItemId = 11300001;

    static UiModel Model()
    {
        if (packs == null)
        {
            var d = DataSets.Dir();
            packs = TestData.Packs(d);
            src = TestData.Movies(packs);
            tables = GameTables.Shared(packs, "en");
            keys = new KeyTable(packs, "en");
        }
        var m = new UiModel(tables) { Keys = keys };
        UiFixture.Apply(m);
        m.HasLocalPlayer = true;
        m.Player.Name = "Me";
        m.ServerTime = () => new DateTime(2026, 1, 1, 9, 5, 0);
        return m;
    }

    static UiHost Load(UiController c, UiModel m)
    {
        var (rt, p) = src.Open(c.Movie, r => { r.Budget = 20_000_000; r.FixedWallClock = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc); });
        p.StageW = 1920; p.StageH = 1080;
        var h = new UiHost(p, c, m);
        Assert.That(h.Load(), Is.True, c.Movie + " load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 10; i++) p.Tick();
        return h;
    }

    static ChatItemLinks Links() => new(new[] { new EquipItem { Uid = LinkUid, Id = LinkItemId, Rarity = 1 } });

    [Test]
    [GameData]
    public void AMessengerItemPreviewOpensTheLinkedItemOnlyWhileTheHudIsOn()
    {
        var m = Model();
        var log = new MessengerBrowser { Model = m };
        var c = new MessengerController(m.Tables.DefaultMessengers[0], "messengerdialog0.xml", true, log);
        Load(c, m);
        log.OnItemLinks(Links());                                  // RecvOp 0x1e's map (vfunc_85, :2963)
        bool hud = true;
        var previewed = new List<Item>();
        c.IsPreviewHudOn = () => hud;                              // ItemPreviewMgr::IsHudOn
        c.PreviewItem = previewed.Add;                             // ItemPreviewMgr::OpenPreview(item, 0)

        Assert.That(c.GetUserData("itemPreview", new object[] { "77" }), Is.Null, "nothing returned");
        Assert.That(previewed.Select(i => (i.ItemId, i.Uid)), Is.EqualTo(new[] { (LinkItemId, LinkUid) }));
        previewed.Clear();
        hud = false;
        Assert.That(c.GetUserData("itemPreview", new object[] { "77" }), Is.Null);
        Assert.That(previewed, Is.Empty, "the preview HUD is off");
        hud = true;
        Assert.That(c.GetUserData("itemPreview", new object[] { "78" }), Is.Null);
        Assert.That(previewed, Is.Empty, "an unknown uid links no item");
        // the uid is _atoi64 of the first argument only; a non-number is 0
        Assert.That(c.GetUserData("itemPreview", new object[] { "77", "78" }), Is.Null);
        Assert.That(previewed.Count, Is.EqualTo(1));
        Assert.That(c.GetUserData("itemPreview", new object[] { "no-such-uid" }), Is.Null);
        Assert.That(previewed.Count, Is.EqualTo(1));
        // nothing without a local player, as the client's first check
        m.HasLocalPlayer = false;
        Assert.That(c.GetUserData("itemPreview", new object[] { "77" }), Is.Null);
        Assert.That(previewed.Count, Is.EqualTo(1));
    }

    /// <summary>
    /// The click that asks for it: the movie's own TooltipManager.showTooltipTextLinkEvent turns an itemTooltip link's
    /// left click into getUserData "getTooltip" and its right click into getUserData "itemPreview" with the uid (the
    /// TextEventEx's buttonIdx, MouseEventEx.RIGHT_BUTTON = 1), on the messenger movie itself. The game's movies declare
    /// TextEventEx with their own buttonIdx slot; the player used to set only the native field, so every link click read
    /// as a left click and the preview never opened from a click.
    /// </summary>
    [Test, NonParallelizable]   // the left click's createTooltip reads UiHost.Tooltips, which ChatLinkClickTests sets
    [GameData]
    public void ARightClickOnAChatItemLinkAsksTheMessengerForThePreview()
    {
        var (c, h, _, _, _) = HudTests.ChatWindow();
        var previewed = new List<Item>();
        c.IsPreviewHudOn = () => true;
        c.PreviewItem = previewed.Add;
        c.Browser.OnItemLinks(Links());
        var output = (AsObject)h.Child("m_textOutput");
        h.Invoke(output, "appendHtml", $"look <a href='event:itemTooltip,{LinkUid},1,{LinkUid},{LinkItemId},1'>[Thing]</a> now");
        for (int i = 0; i < 5; i++) h.Player.Tick();
        var field = FindText(h.Player.Root, "[Thing]");
        Assert.That(field, Is.Not.Null, "the chat line is drawn");
        var box = field.getCharBoundaries(field.Text.IndexOf("[Thing]", StringComparison.Ordinal) + 2);
        var (gx, gy) = field.LocalToGlobal(box.x + box.width / 2, box.y + box.height / 2);

        h.Calls.Clear();
        h.Player.MouseMove(gx, gy);
        h.Player.MouseButton(true, Player.RightButton);
        h.Player.MouseButton(false, Player.RightButton);
        Assert.That(h.Calls.Where(n => n.StartsWith("getUserData:")), Is.EqualTo(new[] { "getUserData:itemPreview" }), "the right click");
        Assert.That(previewed.Select(i => (i.ItemId, i.Uid)), Is.EqualTo(new[] { (LinkItemId, LinkUid) }));

        h.Calls.Clear();
        previewed.Clear();
        h.Player.Tick();
        h.Player.MouseMove(gx, gy);
        h.Player.MouseButton(true);
        h.Player.MouseButton(false);
        Assert.That(h.Calls.Where(n => n.StartsWith("getUserData:")), Is.EqualTo(new[] { "getUserData:getTooltip" }), "the left click");
        Assert.That(previewed, Is.Empty, "a left click shows the tooltip, no preview");
        Assert.That(h.RT.Errors, Is.Empty);
    }

    static AsTextField FindText(AsDisplayObject o, string text)
    {
        if (o is AsTextField t && t.Text.Contains(text, StringComparison.Ordinal)) return t;
        if (o is AsContainer k) foreach (var x in k.Children) if (FindText(x, text) is { } r) return r;
        return null;
    }

    /// <summary>The window's settings file is replaced whole: a reader of the old one still reads all of it.</summary>
    static void SavesItsPlaceWhole(GroupMessengerController w, GroupMessengerBrowserController b)
    {
        string dir = Path.Combine(TestContext.CurrentContext.WorkDirectory, "group-place-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            b.SettingsDir = () => dir;
            w.SaveTransform();
            string path = Directory.GetFiles(dir).Single(), old = new('x', 5000);
            File.WriteAllText(path, old);
            using (var reader = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                w.SaveTransform();
                Assert.That(new StreamReader(reader).ReadToEnd(), Is.EqualTo(old));
            }
            Assert.That(Directory.GetFiles(dir), Is.EqualTo(new[] { path }));
            Assert.That(System.Xml.Linq.XDocument.Load(path).Root!.Attribute("width"), Is.Not.Null);
        }
        finally
        {
            b.SettingsDir = null;
            Directory.Delete(dir, true);
        }
    }

    [Test]
    [GameData]
    public void AGroupMessengerItemPreviewOpensTheLinkedItemOnlyWhileTheHudIsOn()
    {
        var m = Model();
        GroupMessengerController w = null;
        var b = new GroupMessengerBrowserController
        {
            Common = id => $"c{id:x} {{0}}",
            LocalName = () => "Me",
            LocalCharacterId = () => PartyFixture.SelfCharacterId,
        };
        b.Names.Model = m;
        b.Names.ServerTime = () => 0;
        b.Book.Common = b.Common;
        b.Book.Send = _ => { };
        b.Book.LocalName = b.LocalName;
        b.Book.Messenger = () => b;
        b.OpenWindow = x => { w = x; Load(x, m); return true; };
        b.Book.AddChat(new GroupChat { Oid = 1 }.With(PartyFixture.SelfCharacterId));
        b.OpenJoinedChatWindows();
        Assert.That(w, Is.Not.Null);
        SavesItsPlaceWhole(w, b);
        b.ReadItemLinks(1, "Al", Links());                         // ReadItemLinks (:241), the chat's m_items

        bool hud = true;
        var previewed = new List<Item>();
        w.IsPreviewHudOn = () => hud;
        w.PreviewItem = previewed.Add;

        Assert.That(w.GetUserData("itemPreview", new object[] { "77" }), Is.Null, "nothing returned");
        Assert.That(previewed.Select(i => (i.ItemId, i.Uid)), Is.EqualTo(new[] { (LinkItemId, LinkUid) }));
        previewed.Clear();
        hud = false;
        Assert.That(w.GetUserData("itemPreview", new object[] { "77" }), Is.Null);
        Assert.That(previewed, Is.Empty, "the preview HUD is off");
        hud = true;
        Assert.That(w.GetUserData("itemPreview", new object[] { "78" }), Is.Null);
        Assert.That(previewed, Is.Empty, "an unknown uid links no item");
        m.HasLocalPlayer = false;
        Assert.That(w.GetUserData("itemPreview", new object[] { "77" }), Is.Null);
        Assert.That(previewed, Is.Empty);
    }
}

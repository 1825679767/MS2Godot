using System.Xml.Linq;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Options;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// End-to-end tests of every "do not ask (for 1 day / 7 days / again)" confirm box run through the real
/// <c>uimessagebox</c> movie (<see cref="MessageBoxController"/>) and option XML persistence
/// (<see cref="GameOption.Etc"/> in <c>CharacterOption.xml</c> and <see cref="GameOption.AccountCommunity"/> in
/// <c>AccountOption.xml</c>):
/// <list type="bullet">
/// <item>Housing buy-and-place furnishing confirm (UIUGCCubePaletteDialog FUN_140ef2fb0 / FUN_140eec410, 1 day = 0x15180 s,
/// <c>lastCheckDontAskCubeBuy</c>).</item>
/// <item>Open item box confirm and currency overflow confirm (OpenItemBox / OpenItemBoxSingle, 7 days,
/// <c>lastCheckDontAskOpenBoxMessage</c> / <c>lastCheckDontAskCurrencyOverflow</c>).</item>
/// <item>Super / World / Channel chat confirm (UIMessenger FUN_141a12380 / On*ChatConfirm, permanent per-account bools
/// <c>displayChatComfirmSuper</c> / <c>World</c> / <c>Channel</c>).</item>
/// </list>
/// </summary>
[NonParallelizable]
[DataFixture]
public class DontAskConfirmBoxTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();
    static GameTables tables { get => tablesBySet.Value; set => tablesBySet.Value = value; }
    static readonly PerDataSet<GameTables> tablesBySet = new();
    static IEnumerable<object> errors { get => errorsBySet.Value; set => errorsBySet.Value = value; }
    static readonly PerDataSet<IEnumerable<object>> errorsBySet = new();

    Func<string, string> commonByKeyBefore;

    [SetUp]
    public void SaveStatics() => commonByKeyBefore = MessageBoxData.CommonByKey;

    [TearDown]
    public void RestoreStatics()
    {
        MessageBoxData.CommonByKey = commonByKeyBefore;
        MessageBoxQueue.Clear(0);
        MessageBoxQueue.Layer = null;
        MessageBoxData.ClearModalessPosition();
        KeyInput.ReleaseAll();
    }

    static (UiHost Host, MessageBoxController Layer) LoadMessageBox()
    {
        if (packs == null)
        {
            var d = DataSets.Dir();
            packs = TestData.Packs(d);
            src = TestData.Movies(packs);
            tables = GameTables.Shared(packs, "en");
        }
        MessageBoxData.CommonByKey = new GameStrings(packs, "en").Common();
        var c = new MessageBoxController();
        var (rt, p) = src.Open(c.Movie, r => r.Budget = 20_000_000);
        errors = rt.Errors;
        p.StageW = 1280;
        p.StageH = 720;
        var h = new UiHost(p, c, new UiModel(tables));
        Assert.That(h.Load(), Is.True, "uimessagebox load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 10; i++) p.Tick();
        MessageBoxQueue.Clear(0);
        KeyInput.ReleaseAll();
        MessageBoxQueue.Layer = c;
        return (h, c);
    }

    static object CurBox(UiHost h)
    {
        var a = h.Get(h.Entity, "m_msgBoxArray");
        int n = Rt.ToInt32(h.Get(a, "length"));
        return n == 0 ? null : h.Get(a, (n - 1).ToString());
    }

    static void ClickChild(UiHost h, string name)
    {
        var clip = (AsDisplayObject)h.Child(name, CurBox(h));
        Assert.That(clip, Is.Not.Null, "box child " + name);
        var b = clip.GetBounds(null);
        h.Player.Click(b.X + b.W / 2, b.Y + b.H / 2);
        for (int i = 0; i < 5; i++) h.Player.Tick();
    }

    static void Settle(UiHost h)
    {
        for (int i = 0; i < 10; i++)
        {
            h.Player.AdvanceTime(34);
            h.Player.Tick();
        }
    }

    [Test]
    [GameData]
    public void HousingBuyCubeDontAskRemembersChoicePersistsPerCharacterAndRollsOverAfterOneDay()
    {
        var (msgHost, msgLayer) = LoadMessageBox();
        var model = new UiModel(tables) { HasLocalPlayer = true };
        var craft = new CubeCraftState();
        craft.NewPc();
        craft.ModelAttached();
        craft.Set(1, 0, new CubeItemInfo(), dead: false);
        var ctx = new CubePaletteContext
        {
            Tables = tables,
            Stock = new FurnishingStock(),
            HasPc = () => true,
            InOwnersHouse = () => false,
            PcVip = () => 0,
            Field = () => new FieldData { Id = 1, IndoorMask = 2 },
            PlacedById = _ => 0,
            PlacedByIdAndOwner = (_, _) => 0,
            PlacedByUid = _ => 0,
            CraftMode = () => 1,
        };
        var holder = new CubeHolder(ctx);
        long serverNow = 1_765_000_000L;
        var charDoc = new XDocument(new XElement("ms2"));
        var etc = new GameOption.Etc();
        int placed = 0;

        UgcCubePaletteDialogController OpenPalette(Func<GameOption.Etc> currentEtc)
        {
            var c = new UgcCubePaletteDialogController
            {
                Ctx = ctx,
                Holder = holder,
                Craft = craft,
                ConfirmPlacement = () => placed++,
                ServerTime = () => serverNow,
                LastDontAskCubeBuy = () => currentEtc().LastCheckDontAskCubeBuy,
                SaveDontAskCubeBuy = t =>
                {
                    currentEtc().LastCheckDontAskCubeBuy = t;
                    currentEtc().Save(charDoc);
                },
                NoBoxShown = () => MessageBoxQueue.IsIdle,
                ShowBox = MessageBoxQueue.Show,
                PayText = (kind, amount) => $"{kind}:{amount}",
            };
            holder.SelectRow = c.SelectRow;
            var (_, p) = src.Open(c.Movie, r => r.Budget = 60_000_000);
            p.StageW = 1280;
            p.StageH = 720;
            Assert.That(new UiHost(p, c, model).Load(), Is.True);
            p.Tick();
            c.Tick();
            return c;
        }

        var palette = OpenPalette(() => etc);
        var cube = holder.Cubes.FirstOrDefault(x => x.Buyable && !x.IsLocked && x.SalePrice > 0 && x.OwnedCount <= x.StockAndPlacedCount);
        Assert.That(cube, Is.Not.Null, "data set has a buyable priced cube");
        holder.SelectByIndex(cube.Index);
        craft.SetCraftItem(cube.Info);

        // Cancel with checkbox ticked: neither placed nor saved
        Assert.That(palette.PlaceOrBuySelected(), Is.True);
        Settle(msgHost);
        Assert.That(msgLayer.CurrentBox, Is.Not.Null, "first buy+place opens confirm box");
        Assert.That(msgLayer.CurrentBox.Type, Is.EqualTo(0x1a));
        ClickChild(msgHost, "m_checkbox0");
        Assert.That(Rt.ToBoolean(msgHost.Get(msgHost.Child("m_checkbox0", CurBox(msgHost)), "selected")), Is.True);
        ClickChild(msgHost, "m_button1");
        Assert.That((placed, etc.LastCheckDontAskCubeBuy), Is.EqualTo((0, 0L)), "No button does not place or save");

        // Yes without ticking checkbox: placed, not saved
        Assert.That(palette.PlaceOrBuySelected(), Is.True);
        Settle(msgHost);
        ClickChild(msgHost, "m_button0");
        Assert.That((placed, etc.LastCheckDontAskCubeBuy), Is.EqualTo((1, 0L)), "unchecked Yes places without saving");

        // Yes with checkbox ticked in the real uimessagebox movie: placed AND saved to CharacterOption.xml
        Assert.That(palette.PlaceOrBuySelected(), Is.True);
        Settle(msgHost);
        Assert.That(msgLayer.CurrentBox, Is.Not.Null);
        ClickChild(msgHost, "m_checkbox0");
        ClickChild(msgHost, "m_button0");
        Assert.That(placed, Is.EqualTo(2));
        Assert.That(etc.LastCheckDontAskCubeBuy, Is.EqualTo(serverNow),
            "ticking m_checkbox0 in uimessagebox must persist server time to CharacterOption.xml");
        Assert.That((string)charDoc.Root.Element("etc")?.Attribute("lastCheckDontAskCubeBuy"),
            Is.EqualTo(serverNow.ToString()));

        // Second buy+place in same session: no prompt, placed immediately
        Assert.That(palette.PlaceOrBuySelected(), Is.True);
        Assert.That(msgLayer.CurrentBox, Is.Null, "second buy+place same day skips the box");
        Assert.That(placed, Is.EqualTo(3));

        // Restart simulation same day: reload CharacterOption.xml into a fresh GameOption.Etc
        var reloadedEtc = new GameOption.Etc();
        reloadedEtc.Load(XDocument.Parse(charDoc.ToString()));
        Assert.That(reloadedEtc.LastCheckDontAskCubeBuy, Is.EqualTo(serverNow));
        etc = reloadedEtc;
        Assert.That(palette.PlaceOrBuySelected(), Is.True);
        Assert.That(msgLayer.CurrentBox, Is.Null, "restarted client same day still skips the box");
        Assert.That(placed, Is.EqualTo(4));

        // Day rollover boundary (0x15180 = 86400 s; original checks nLast + 0x15180 > nNow)
        serverNow = reloadedEtc.LastCheckDontAskCubeBuy + 86399;
        Assert.That(palette.PlaceOrBuySelected(), Is.True);
        Assert.That(msgLayer.CurrentBox, Is.Null, "1 second before 24 h still skips");
        Assert.That(placed, Is.EqualTo(5));

        serverNow = reloadedEtc.LastCheckDontAskCubeBuy + 86400;
        Assert.That(palette.PlaceOrBuySelected(), Is.True);
        Settle(msgHost);
        Assert.That(msgLayer.CurrentBox, Is.Not.Null, "at 24 h (0x15180 s) the confirm box returns");
        Assert.That(placed, Is.EqualTo(5));
        ClickChild(msgHost, "m_button1");

        // Per-character isolation: another character's fresh CharacterOption.xml still prompts on the same day
        serverNow = reloadedEtc.LastCheckDontAskCubeBuy + 60;
        etc = new GameOption.Etc();
        Assert.That(palette.PlaceOrBuySelected(), Is.True);
        Settle(msgHost);
        Assert.That(msgLayer.CurrentBox, Is.Not.Null, "another character has its own CharacterOption.xml");
        ClickChild(msgHost, "m_button1");
        Assert.That(errors, Is.Empty);
    }

    [Test]
    [GameData]
    public void OpenItemBoxAndCurrencyOverflowDontAskWorkThroughRealMovieAndRollOverAfterSevenDays()
    {
        var (msgHost, msgLayer) = LoadMessageBox();
        var model = new UiModel(tables) { HasLocalPlayer = true };

        ItemData tokenBox = null;
        int tokenPayType = 0;
        var drops = new List<ItemDropEntry>();
        foreach (var d in ItemSweep.All(packs, tables.Items))
        {
            if (d.FunctionName != "OpenItemBox" || d.OpenItemBoxId == 0) continue;
            drops.Clear();
            tables.IndividualDrops.GetBoxItems(tables.Items, d.OpenItemBoxId, 10, 0, false, drops);
            foreach (var dr in drops)
            {
                int pay = TokenCurrency.PayTypeOfItem(dr.ItemId);
                if (pay != 0x11 && pay != 0x10 && tables.TokenCaps.ContainsKey(pay))
                {
                    tokenBox = d;
                    tokenPayType = pay;
                    break;
                }
            }
            if (tokenBox != null) break;
        }
        Assume.That(tokenBox, Is.Not.Null, "data set has an OpenItemBox dropping a capped token");

        long now = 1_765_000_000L;
        var charDoc = new XDocument(new XElement("ms2"));
        var etc = new GameOption.Etc();
        var book = new ItemBook { TabOf = _ => 2, BaseSlots = _ => 48 };
        book.Apply(new ItemMessage.LoadTab(2, new[] { new EquipItem { Id = tokenBox.Id, Uid = 701, InventorySlot = 0, Amount = 1, Rarity = 1 } }));
        var view = new InventoryView(book) { ServerTime = () => now };
        var sent = new List<(long, string)>();
        view.RequestUse = (u, a) => sent.Add((u, a));
        var inv = new InventoryController
        {
            View = view,
            Wearer = () => new PcInfo { Gender = 0, JobGroup = 10, Level = 70 },
            ShowBox = MessageBoxQueue.Show,
            OpenMultiBox = (_, _, _, _) => { },
            DontAskOpenBoxTime = () => etc.LastCheckDontAskOpenBoxMessage,
            SaveDontAskOpenBoxTime = t => { etc.LastCheckDontAskOpenBoxMessage = t; etc.Save(charDoc); },
            DontAskCurrencyOverflowTime = () => etc.LastCheckDontAskCurrencyOverflow,
            SaveDontAskCurrencyOverflowTime = t => { etc.LastCheckDontAskCurrencyOverflow = t; etc.Save(charDoc); },
        };
        var (_, invPlayer) = src.Open(inv.Movie, r => r.Budget = 20_000_000);
        invPlayer.StageW = 1280;
        invPlayer.StageH = 720;
        Assert.That(new UiHost(invPlayer, inv, model).Load(), Is.True);

        model.Player.Tokens[tokenPayType] = model.Tables.TokenCaps[tokenPayType];
        var item = inv.FindItem(701);

        // Open box -> confirm box 0x1a -> tick m_checkbox0 in real movie -> click Yes -> queues currency overflow box
        Assert.That(inv.OpenItemBox(item), Is.True);
        Settle(msgHost);
        Assert.That(msgLayer.CurrentBox?.Type, Is.EqualTo(0x1a));
        ClickChild(msgHost, "m_checkbox0");
        ClickChild(msgHost, "m_button0");
        Assert.That(etc.LastCheckDontAskOpenBoxMessage, Is.EqualTo(now));

        // Currency overflow box 0x1a is now shown -> tick m_checkbox0 -> click Yes -> saves & sends RequestUse
        Settle(msgHost);
        Assert.That(msgLayer.CurrentBox?.Type, Is.EqualTo(0x1a));
        ClickChild(msgHost, "m_checkbox0");
        ClickChild(msgHost, "m_button0");
        Assert.That(etc.LastCheckDontAskCurrencyOverflow, Is.EqualTo(now));
        Assert.That(sent, Has.Count.EqualTo(1));

        // Reload CharacterOption.xml (same session / after restart) within 7 days: skips both boxes
        var reloaded = new GameOption.Etc();
        reloaded.Load(XDocument.Parse(charDoc.ToString()));
        etc = reloaded;
        now += 7 * 86400; // IsOlderThanDays uses strict < (time + 7*86400 < now)
        Assert.That(inv.OpenItemBox(item), Is.True);
        Assert.That(msgLayer.CurrentBox, Is.Null, "at exactly 7 days both boxes still skipped");
        Assert.That(sent, Has.Count.EqualTo(2));

        // 1 second past 7 days: confirm box reappears
        now += 1;
        Assert.That(inv.OpenItemBox(item), Is.True);
        Settle(msgHost);
        Assert.That(msgLayer.CurrentBox, Is.Not.Null, "past 7 days the open box confirm returns");
        ClickChild(msgHost, "m_button1");
        Assert.That(errors, Is.Empty);
    }

    [Test]
    [GameData]
    public void SuperWorldChannelChatDontShowAgainPersistsPerAccountThroughRealMovie()
    {
        var (msgHost, msgLayer) = LoadMessageBox();
        var model = new UiModel(tables) { HasLocalPlayer = true };
        var acctDoc = new XDocument(new XElement("ms2"));
        var community = new GameOption.AccountCommunity();
        var sent = new List<UserChatRequest>();

        var browser = new MessengerBrowser
        {
            Model = model,
            SendPacket = sent.Add,
            Community = () => community,
            SaveCommunity = () => community.Save(acctDoc),
            ShowBox = MessageBoxQueue.Show,
        };
        var superItemData = ItemSweep.All(packs, tables.Items).FirstOrDefault();
        Assume.That(superItemData, Is.Not.Null);
        browser.SuperChatBagItem = () =>
        {
            var i = Item.Create(superItemData, 1);
            i.Uid = 88;
            return i;
        };

        var win = new MessengerController(null, "w", true, browser);
        _ = new UiHost(new Player(new Runtime(), new System.Text.Json.Nodes.JsonObject { ["movie"] = "test" }), win, model);

        foreach (var (type, expectedBoxType) in new[]
        {
            (MessengerController.Super, 0x1a),
            (MessengerController.World, 0x19),
            (MessengerController.Channel, 0x19),
        })
        {
            Assert.That(win.AskBeforeSend(type, "hi"), Is.True, $"type {type} prompts initially");
            Settle(msgHost);
            Assert.That(msgLayer.CurrentBox?.Type, Is.EqualTo(expectedBoxType));
            ClickChild(msgHost, "m_checkbox0");
            ClickChild(msgHost, "m_button0");
            Assert.That(win.AskBeforeSend(type, "hi2"), Is.False, $"type {type} suppressed after ticking checkbox");
        }
        Assert.That(sent, Has.Count.EqualTo(3));

        // Reload AccountOption.xml: all three stay permanently off until re-enabled in Game Options
        var reloaded = new GameOption.AccountCommunity();
        reloaded.Load(XDocument.Parse(acctDoc.ToString()));
        Assert.That((reloaded.DisplayChatComfirmSuper, reloaded.DisplayChatComfirmWorld, reloaded.DisplayChatComfirmChannel),
            Is.EqualTo((false, false, false)));
        community = reloaded;
        Assert.That(win.AskBeforeSend(MessengerController.Super, "after"), Is.False);
        Assert.That(win.AskBeforeSend(MessengerController.World, "after"), Is.False);
        Assert.That(win.AskBeforeSend(MessengerController.Channel, "after"), Is.False);
        Assert.That(errors, Is.Empty);
    }

    [Test]
    [GameData]
    public void MessageBoxControllerSyncsLiveCheckboxesToDataBeforeCallback()
    {
        var (msgHost, msgLayer) = LoadMessageBox();
        bool? seenCheck0 = null, seenLayer0 = null;
        var box = MessageBoxQueue.Create(0x1a, "check sync", null, "");
        box.SetButtonPreset(1);
        box.SetCheckbox0("opt0", false);
        box.Callback = (btn, b) =>
        {
            if (btn == 0)
            {
                seenCheck0 = b.Check0Selected;
                seenLayer0 = msgLayer.CheckboxChecked(b, 0);
            }
            return true;
        };
        MessageBoxQueue.Show(box);
        Settle(msgHost);
        ClickChild(msgHost, "m_checkbox0");
        ClickChild(msgHost, "m_button0");
        Assert.That((seenCheck0, seenLayer0), Is.EqualTo((true, true)),
            "MessageBoxController.OnClick syncs m_checkbox0.selected into MessageBoxData before invoking the callback");

        // Type 0x1c (terms_coupon): checkbox0 starts unchecked (agreement=false), checkbox1 starts checked;
        // tick checkbox0 to enable OK and untick checkbox1 (voucher) -> callback sees Check0Selected=true, Check1Selected=false
        bool? seenTerms0 = null, seenTerms1 = null;
        var terms = MessageBoxQueue.Create(0x1c, "terms body", null, "terms");
        terms.SetButtonPreset(1);
        terms.SetCheckbox0("agree", false);
        terms.SetCheckbox1("use coupon", true);
        terms.SetAgreement(false);
        terms.Callback = (btn, b) =>
        {
            if (btn == 0)
            {
                seenTerms0 = b.Check0Selected;
                seenTerms1 = b.Check1Selected;
            }
            return true;
        };
        MessageBoxQueue.Show(terms);
        Settle(msgHost);
        ClickChild(msgHost, "m_checkbox0");
        ClickChild(msgHost, "m_checkbox1");
        ClickChild(msgHost, "m_button0");
        Assert.That((seenTerms0, seenTerms1), Is.EqualTo((true, false)),
            "MessageBoxController.OnClick syncs both m_checkbox0 and m_checkbox1 into MessageBoxData");
        Assert.That(errors, Is.Empty);
    }

    /// <summary>In the NA region the ticks go with the account file's load (gameoption.cpp:1773-1780) and at each character select
    /// (scenestatemulti.cpp:354-361).</summary>
    [Test]
    public void TheNaRegionAsksAgainAfterALoginAndACharacterSelect()
    {
        var c = new GameOption.AccountCommunity { DisplayChatComfirmSuper = false, DisplayChatComfirmWorld = false, DisplayChatComfirmChannel = false, DisableBuddyRequest = true };
        c.AskChatsAgain();
        Assert.That((c.DisplayChatComfirmSuper, c.DisplayChatComfirmWorld, c.DisplayChatComfirmChannel, c.DisableBuddyRequest), Is.EqualTo((true, true, true, true)));

        var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "MS2Godot.sln"))) dir = dir.Parent;
        string Source(params string[] p) => System.Text.RegularExpressions.Regex.Replace(File.ReadAllText(Path.Combine(p.Prepend(dir.FullName).ToArray())), @"\s+", " ");
        string options = Source("game", "scripts", "GameOptions.cs");
        Assert.That(options, Does.Contain("accountCommunity.Load(accountDoc); if (RegionNa()) accountCommunity.AskChatsAgain();"));
        Assert.That(options, Does.Contain("AccountCommunity.AskChatsAgain(); Etc.LastCheckDontAskCubeBuy = 0; if (characterPath != null) SaveCharacterSettings();"));
        string flow = Source("game", "flow", "GameFlow.cs");
        Assert.That(flow[flow.IndexOf("case State.Lobby: DiscordPresence", StringComparison.Ordinal)..], Does.Match("^case State.Lobby: .*?AskAgainAtCharacterSelect\\(\\);.*?break;"));
    }

    [Test]
    public void HudSceneWiresRegionJpForDontAskConfirmBoxes()
    {
        var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "MS2Godot.sln"))) dir = dir.Parent;
        Assert.That(dir, Is.Not.Null, "repo root");

        string palette = File.ReadAllText(Path.Combine(dir.FullName, "game", "ui", "HudScene.CubePalette.cs"));
        Assert.That(palette, Does.Contain("RegionJp = () => GameOptions.RegionIndex == 1"));
        Assert.That(palette, Does.Contain("LastDontAskCubeBuy = () => GameOptions.Etc.LastCheckDontAskCubeBuy"));
        Assert.That(palette, Does.Contain("GameOptions.SaveCharacterSettings()"));

        string superChat = File.ReadAllText(Path.Combine(dir.FullName, "game", "ui", "HudScene.SelectSuperWorldChat.cs"));
        Assert.That(superChat, Does.Contain("ChatLog.RegionJp = () => GameOptions.RegionIndex == 1"));
        Assert.That(superChat, Does.Contain("ChatLog.Community = () => GameOptions.AccountCommunity"));
        Assert.That(superChat, Does.Contain("ChatLog.SaveCommunity = () => GameOptions.Save()"));
    }
}

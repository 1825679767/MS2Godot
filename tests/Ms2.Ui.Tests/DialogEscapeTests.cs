using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The Esc key over the dialogs: UISwfEntityManager::FUN_1422d1c20 asks each shown dialog, last-added first, through
/// UIDialog::vfunc_13 (uidialog.cpp:840-853), which closes one that is not always on, not minimized and closable (no flag 1);
/// the field Esc (FUN_1418fcb70) then asks FUN_141274ff0 and CloseAllDialogs over the same registry. A dialog no hand
/// list names, the Maple Guide among them, closes like any other (needs MS2_DATA).
/// </summary>
[DataFixture]
public class DialogEscapeTests
{
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();
    static GameTables tables { get => tablesBySet.Value; set => tablesBySet.Value = value; }
    static readonly PerDataSet<GameTables> tablesBySet = new();
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();

    static UiModel Model()
    {
        var d = DataSets.Dir();
        if (packs == null)
        {
            packs = TestData.Packs(d);
            src = TestData.Movies(packs);
            tables = GameTables.Shared(packs, "en");
        }
        return new UiModel(tables);
    }

    static UiHost Load(UiController c)
    {
        var m = Model();
        var (rt, p) = src.Open(c.Movie, r => r.Budget = 20_000_000);
        p.StageW = 1280; p.StageH = 720;
        var h = new UiHost(p, c, m);
        Assert.That(h.Load(), Is.True, c.Movie + " load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 10; i++) p.Tick();
        return h;
    }

    static void Settle(params UiController[] cs)
    {
        for (int i = 0; i < 60; i++)
            foreach (var c in cs) c.Host?.Player.Tick();
    }

    /// <summary>A cut scene movie plays over an open window: the movie's pane (layer 2) is asked before the window (layer 4), so Esc asks
    /// the skip box and the window stays. A pane that does not take the key (no skip button yet) leaves it to the window, and while text is
    /// typed the pane is not asked.</summary>
    [Test]
    [GameData]
    public void EscAsksAPlayingCutSceneMovieBeforeTheWindowsItCovers()
    {
        var guide = new LearningQuestController();
        Load(guide);
        UiController[] registry = { guide };
        int asked = 0;
        bool takes = true;
        bool Movie() { asked++; return takes; }
        bool Esc(bool text = false) => DialogGates.CutSceneMovieKey(registry, text, Movie) || DialogGates.EscapeKey(registry, text);   // HudScene.DialogKeys
        Assert.That(Esc(), Is.True);
        Settle(registry);
        Assert.That((asked, guide.IsClosed), Is.EqualTo((1, false)), "the movie took the key");
        Esc(text: true);
        Assert.That(asked, Is.EqualTo(1), "a text field has the focus");
        takes = false;
        Assert.That(Esc(), Is.True);
        Settle(registry);
        Assert.That((asked, guide.IsClosed), Is.EqualTo((2, true)), "the window took the key the movie left");
    }

    [Test]
    [GameData]
    public void EscClosesTheTopShownClosableDialogAndPassesTheOthers()
    {
        var guide = new LearningQuestController();
        var menu = new SystemMenuController { MapType = 0, ChannelWord = "Ch.", CurrentChannel = 1, Channels = new[] { new ChannelRow(1) } };
        var book = new Ms2.Net.Packets.ItemBook { TabOf = _ => 0, BaseSlots = _ => 24 };
        var inv = new InventoryController { View = new Ms2.Net.Packets.InventoryView(book) };
        Load(inv); Load(guide); Load(menu);
        Assert.That(guide.EntityShown && inv.EntityShown && menu.EntityShown, Is.True, "all three shown");
        Assert.That(menu.NotClosable, Is.True, "the system menu sets flag 1 (uisystemmenudialog.cpp:137)");
        Assert.That(guide.NotClosable || guide.AlwaysOn, Is.False, "the guide sets flag 3 only");

        UiController[] registry = { inv, guide, menu };
        Assert.That(DialogGates.AnyClosable(registry), Is.True);
        // the system menu is the last added but not closable: the guide, next down, takes the key
        Assert.That(DialogGates.EscapeKey(registry), Is.True, "a dialog takes Esc");
        Settle(registry);
        Assert.That(guide.IsClosed, Is.True, "the guide closes on Esc");
        Assert.That(inv.IsClosed || menu.IsClosed, Is.False, "one dialog per key");

        Assert.That(DialogGates.EscapeKey(registry), Is.True);
        Settle(registry);
        Assert.That(inv.IsClosed, Is.True, "then the inventory");
        Assert.That(DialogGates.EscapeKey(registry), Is.False, "the system menu alone passes the key on");
        Assert.That(DialogGates.AnyClosable(registry), Is.False, "so the field Esc toggles the menu");
        Assert.That(menu.IsClosed, Is.False);
    }

    sealed class RecordingFolder : ICharacterFolder
    {
        public readonly List<string> Calls = new();
        public string Read(string file) { Calls.Add("read " + file); return null; }
        public void Write(string file, string text) => Calls.Add("write " + file);
    }

    /// <summary>The guide's ctor clears m_80 (uilearningquestdialog.cpp:114): UIDialog's vfunc_5 and vfunc_4 return at once
    /// (uidialog.cpp:281, :263), so its load and its close neither read nor write a settings file; the quest log beside it does.</summary>
    [Test]
    [GameData]
    public void TheGuideKeepsNoSettingsFile()
    {
        var m = Model();
        var guide = new LearningQuestController();
        var folder = new RecordingFolder();
        var (rt, p) = src.Open(guide.Movie, r => r.Budget = 20_000_000);
        p.StageW = 1280; p.StageH = 720;
        var h = new UiHost(p, guide, m) { Folder = folder, ClientStageW = 1280, ClientStageH = 720 };
        Assert.That(h.Load(), Is.True, guide.Movie + " load: " + string.Join("; ", rt.Errors));
        Settle(guide);
        guide.Close();
        Settle(guide);
        Assert.That(guide.IsClosed, Is.True);
        Assert.That(folder.Calls, Is.Empty, "no settings file read on load or written on close");

        var log = new QuestDialogController();
        var logFolder = new RecordingFolder();
        var (rt2, p2) = src.Open(log.Movie, r => r.Budget = 20_000_000);
        p2.StageW = 1280; p2.StageH = 720;
        var h2 = new UiHost(p2, log, m) { Folder = logFolder, ClientStageW = 1280, ClientStageH = 720 };
        Assert.That(h2.Load(), Is.True, log.Movie + " load: " + string.Join("; ", rt2.Errors));
        Assert.That(logFolder.Calls, Has.Some.StartsWith("read "), "the same host reads a dialog's settings file when m_80 is set");
    }

    /// <summary>GetTopEntity (@0x1422d4980): the tail of the dialog's layer list, the one opened or brought to the front last; a
    /// closed dialog leaves the list. The merat register and blueprint market key steps act only for it.</summary>
    [Test]
    [GameData]
    public void TheTopEntityIsTheLastOpenedOrFrontDialogOfItsLayer()
    {
        Model();
        var book = new Ms2.Net.Packets.ItemBook { TabOf = _ => 0, BaseSlots = _ => 24 };
        var inv = new InventoryController { View = new Ms2.Net.Packets.InventoryView(book) };
        var guide = new LearningQuestController();
        Load(inv); Load(guide);
        UiController[] registry = { inv, guide };
        Assert.That(DialogGates.TopEntity(registry, 4), Is.SameAs(guide));
        Assert.That((DialogGates.IsTop(registry, guide), DialogGates.IsTop(registry, inv)), Is.EqualTo((true, false)));
        inv.BringToFront();
        Assert.That(DialogGates.TopEntity(registry, 4), Is.SameAs(inv), "a click moves the dialog to the tail");
        Assert.That(DialogGates.TopEntity(registry, 0), Is.Null, "an empty layer");
        inv.Close();
        Settle(registry);
        Assert.That(DialogGates.TopEntity(registry, 4), Is.SameAs(guide), "a closed dialog leaves its layer");
    }

    /// <summary>The fame point board takes Esc through the same walk, in its turn: a dialog opened over it closes first.</summary>
    [Test]
    [GameData]
    public void EscClosesTheFameBoardInItsTurn()
    {
        Model();
        var fame = new FamePointBoardController { TableString = tables.StringTableText };
        var guide = new LearningQuestController();
        Load(fame); Load(guide);
        Assert.That(fame.EntityShown && guide.EntityShown, Is.True, "both shown");

        UiController[] registry = { fame, guide };
        Assert.That(DialogGates.EscapeKey(registry), Is.True);
        Settle(registry);
        Assert.That(guide.IsClosed, Is.True, "the dialog opened last closes first");
        Assert.That(fame.IsClosed, Is.False, "one dialog per key");

        Assert.That(DialogGates.EscapeKey(registry), Is.True);
        Settle(registry);
        Assert.That(fame.IsClosed, Is.True, "then the fame point board");
        Assert.That(DialogGates.AnyClosable(registry), Is.False);
    }

    /// <summary>The field's Esc runs only under the field's sub scene (CUIService FUN_141adda20, uiservice.cpp:2799; UISceneGamePlay
    /// hidden under the others), and the HUD's Escape asks that before the tooltips, the closable dialogs and the game menu.</summary>
    [Test]
    public void TheFieldEscRunsOnlyUnderTheFieldSubScene()
    {
        Assert.That(FieldEsc.Runs(SubSceneId.Field), Is.True);
        foreach (int sub in new[] { SubSceneId.MiniGame, SubSceneId.BeautyShop, SubSceneId.UiHidden, SubSceneId.Talk, SubSceneId.CutScene })
            Assert.That(FieldEsc.Runs(sub), Is.False, $"0x{sub:x}");
        var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "MS2Godot.sln"))) dir = dir.Parent;
        Assert.That(dir, Is.Not.Null, "the repo root");
        string hud = File.ReadAllText(Path.Combine(dir.FullName, "game", "ui", "HudScene.cs"));
        int start = hud.IndexOf("public void Escape()", StringComparison.Ordinal);
        Assert.That(start, Is.GreaterThan(0), "Escape");
        int gate = hud.IndexOf("FieldEsc.Runs(MovieLayerHost.Layers.CurrentSubScene)", start, StringComparison.Ordinal);
        int run = hud.IndexOf("FieldEsc.Run(", start, StringComparison.Ordinal);
        int menu = hud.IndexOf("OpenSystemMenu();", start, StringComparison.Ordinal);
        Assert.That(gate, Is.GreaterThan(start), "the sub scene gate");
        Assert.That((gate < run, gate < menu), Is.EqualTo((true, true)), "the gate comes before the field's Esc steps");
    }

    /// <summary>
    /// The HUD's key path (HudScene.DialogKeys) leaves these dialogs to the walk: no hand Esc line closes the fame point board,
    /// the level-up guide or the learning guide before it, and none closes the item enchant, treasure map or merge dialogs,
    /// whose client vfunc_13 does not close (uiitemenchantdialog.cpp:550, uiitemtreasuremapdialog.cpp:167,
    /// uiitemmergeoptiondialog.cpp:430). The walk is the key path's last Esc line.
    /// </summary>
    [Test]
    public void TheKeyPathHasNoHandEscLineForTheWalkDialogs()
    {
        var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "MS2Godot.sln"))) dir = dir.Parent;
        Assert.That(dir, Is.Not.Null, "the repo root");
        string hud = File.ReadAllText(Path.Combine(dir.FullName, "game", "ui", "HudScene.cs"));
        int start = hud.IndexOf("bool DialogKeys(InputEvent e)", StringComparison.Ordinal);
        Assert.That(start, Is.GreaterThan(0), "DialogKeys");
        const string walk = "DialogGates.EscapeKey(MovieDialog.Live, Ms2.Ui.InputBlock.TextFieldFocused())";
        int end = hud.IndexOf(walk, start, StringComparison.Ordinal);
        Assert.That(end, Is.GreaterThan(start), "the walk line");
        string keys = hud[start..hud.LastIndexOf('\n', end)];   // up to the walk's own line
        keys = keys.Replace("Key.Escape && Ms2.Ui.Hud.DialogGates.EscapeKey(MovieDialog.Live, true)", "");   // the walk under text focus
        // the open popup menu is in the key walk's layer 0, asked before every dialog (UIPopUpMenu::vfunc_13, AddToLayer(this, 0))
        keys = keys.Replace("Key.Escape && !Ms2.Ui.InputBlock.TextFieldFocused() && popupMenu?.EscapeKey() == true", "");
        // a playing cut scene movie's pane is in the walk's layer 2, asked before the windows of the layers 3 and 4 it covers; it closes none
        keys = keys.Replace("Key.Escape && (Net.LiveSession.Instance?.Movie ?? OfflineCutSceneMovie) is { IsPlaying: true } film", "");
        // photo mode is our own full-screen mode, not a walk dialog: Esc leaves it before any dialog sees the key
        keys = keys.Replace("Key.Escape && ExitPhotoModeOnEscape()", "");
        // the optional minimap Tab toggle mode (off by default) is our own: Esc lets go of the toggled large map, as a Tab press would
        keys = keys.Replace("Key.Escape && !Ms2.Ui.InputBlock.TextFieldFocused() && minimapSide?.EscapeKey() == true", "");
        foreach (var hand in new[] { "famePointBoard.Close", "FamePointBoardOpen", "levelUpGuide.Close", "learningQuest.Close",
                                     "ItemEnchantKeys", "itemEnchant.Close", "TreasureMapKeys", "treasureMap.Close",
                                     "ItemMergeKeys", "itemMerge.Close", "Key.Escape &&", "GuildKeys", "MailKeys", "TradeKeys",
                                     "StoreKeys", "ItemLockKeys", "ItemGetOptionKeys", "ItemBreakKeys", "ItemRemakeKeys", "ItemRemakeScrollKeys",
                                     "EnchantScrollKeys", "ItemMergeRevertKeys", "SelectItemBoxKeys", "GachaBoxKeys",
                                     "LulluBoxKeys", "ItemPreviewKeys", "MarketBillKeys" })
            Assert.That(keys, Does.Not.Contain(hand), hand + " runs before the walk");
        // every dialog takes Esc through the walk only: no other HUD key handler reads the key
        foreach (var f in Directory.GetFiles(Path.Combine(dir.FullName, "game", "ui"), "HudScene*.cs"))
        {
            string text = File.ReadAllText(f);
            if (Path.GetFileName(f) == "HudScene.cs") text = text.Replace(walk, "");
            foreach (var line in text.Split('\n'))
                if (line.Contains("Key.Escape") && line.Contains(".Close"))
                    Assert.That(line, Does.Contain("CreativeMenu"), Path.GetFileName(f) + " closes a dialog on Esc by hand");
        }
        foreach (var f in new[] { "HudScene.ItemEnchant.cs", "HudScene.TreasureMap.cs", "HudScene.ItemMerge.cs" })
            Assert.That(File.ReadAllText(Path.Combine(dir.FullName, "game", "ui", f)), Does.Not.Contain("Key.Escape"), f + " closes on Esc by hand");
    }

    /// <summary>The market bill's own key hook in the HUD takes Tab only (UIMarketBillDialog::vfunc_13); Esc is never read there.</summary>
    [Test]
    public void TheMarketBillKeyHookReadsTabAndNeverEsc()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "game", "ui"))) dir = dir.Parent;
        Assert.That(dir, Is.Not.Null, "repo root");
        string text = File.ReadAllText(Path.Combine(dir.FullName, "game", "ui", "HudScene.MarketBill.cs"));
        int at = text.IndexOf("bool MarketBillTabKey(InputEventKey k)", StringComparison.Ordinal);
        Assert.That(at, Is.GreaterThan(0), "the hook");
        string body = text[at..];
        body = body[..(body.IndexOf("\n    }", StringComparison.Ordinal) + 1)];
        Assert.That(body, Does.Contain("Key.Tab"));
        Assert.That(body, Does.Not.Contain("Escape"), "Esc goes through the walk");
        Assert.That(File.ReadAllText(Path.Combine(dir.FullName, "game", "ui", "HudScene.cs")), Does.Contain("MarketBillTabKey(k)"));
    }

    /// <summary>The item enchant and treasure map dialogs' vfunc_13 return 0: the walk passes them (the system menu toggles);
    /// the item merge dialog's takes Esc only in phase 4/5, so a shown merge in phase 0 passes it too.</summary>
    [Test]
    [GameData]
    public void EnchantTreasureMapAndMergePassEsc()
    {
        Assert.That(new ItemEnchantDialogController().EscapeKey(), Is.False, "the enchant");
        var map = new ItemTreasureMapDialogController();
        var merge = new ItemMergeOptionDialogController();
        Load(map); Load(merge);
        Assert.That(map.EntityShown && merge.EntityShown, Is.True, "both shown");
        Assert.That(merge.Phase, Is.EqualTo(0));
        UiController[] registry = { map, merge };
        Assert.That(DialogGates.EscapeKey(registry), Is.False, "neither takes the key");
        Settle(registry);
        Assert.That(map.IsClosed || merge.IsClosed, Is.False, "neither closes");
        Assert.That(DialogGates.AnyClosable(registry), Is.True, "the field Esc's CloseAllDialogs still closes them");
    }

    /// <summary>The walk goes by the layer's order, not the registry's: each dialog joins its layer's tail at its open
    /// (AddToLayer, uiswfentitymanager.cpp:749), so the guide opened over the inventory closes first wherever it sits in the
    /// list, and a dialog closed and opened again goes back to the tail.</summary>
    [Test]
    [GameData]
    public void EscGoesByTheOpenOrderNotTheListOrder()
    {
        var guide = new LearningQuestController();
        var book = new Ms2.Net.Packets.ItemBook { TabOf = _ => 0, BaseSlots = _ => 24 };
        var inv = new InventoryController { View = new Ms2.Net.Packets.InventoryView(book) };
        Load(inv); Load(guide);
        UiController[] registry = { guide, inv };   // the guide's movie first in the list
        Assert.That(DialogGates.EscapeKey(registry), Is.True);
        Settle(registry);
        Assert.That(guide.IsClosed, Is.True, "the inventory is under the guide");
        Assert.That(inv.IsClosed, Is.False, "one dialog per key");
        Assert.That(guide.LayerPlace, Is.EqualTo(0), "RemoveFromLayer at the close (FUN_141924190, uidialog.cpp:378)");

        var guide2 = new LearningQuestController();
        Load(guide2);
        inv.Close(); Settle(inv);
        var inv2 = new InventoryController { View = new Ms2.Net.Packets.InventoryView(book) };
        Load(inv2);
        UiController[] again = { inv2, guide2 };
        Assert.That(DialogGates.EscapeKey(again), Is.True);
        Settle(again);
        Assert.That(inv2.IsClosed, Is.True, "the inventory opened again is at the tail");
        Assert.That(guide2.IsClosed, Is.False);
    }

    /// <summary>A click on a dialog's movie sends OnTopMostLayer: UIDialog::vfunc_78 (uidialog.cpp:809) moves it to its
    /// layer's tail (BringToFront, uiswfentitymanager.cpp:769), so the fame point board clicked after the guide opened over it
    /// closes first.</summary>
    [Test]
    [GameData]
    public void TheClickedDialogTakesEscFirst()
    {
        Model();
        var fame = new FamePointBoardController { TableString = tables.StringTableText };
        var guide = new LearningQuestController();
        Load(fame); Load(guide);
        Assert.That(fame.DialogCallback("OnTopMostLayer"), Is.True);
        Assert.That(fame.LayerPlace, Is.GreaterThan(guide.LayerPlace));
        UiController[] registry = { fame, guide };
        Assert.That(DialogGates.EscapeKey(registry), Is.True);
        Settle(registry);
        Assert.That(fame.IsClosed, Is.True, "the clicked board closes first");
        Assert.That(guide.IsClosed, Is.False);
    }

    /// <summary>A plain dialog on a chosen entity manager layer, over the learning guide's movie.</summary>
    sealed class LayerDialog : UiController
    {
        readonly int layer;
        public LayerDialog(int layer) => this.layer = layer;
        public override string Movie => "uilearningquestdialog";
        protected override string EntityMethod => "setData";
        public override int EntityLayer => layer;
    }

    /// <summary>The layers go 0 to 4: a dialog on a lower layer is asked first even when the other opened later. The revival
    /// dialog is on layer 3 (uirevivaldialog.cpp:157), a modal dialog on 0 (uimodaldialog.cpp:21), the others on 4.</summary>
    [Test]
    [GameData]
    public void TheLowerLayerIsAskedFirst()
    {
        Assert.That(new RevivalDialogController().EntityLayer, Is.EqualTo(3));
        Assert.That(new InviteGroupDialogController(null).EntityLayer, Is.EqualTo(0));
        Assert.That(new LearningQuestController().EntityLayer, Is.EqualTo(4));
        var low = new LayerDialog(3);
        var guide = new LearningQuestController();
        Load(low); Load(guide);
        Assert.That(low.EntityShown && guide.EntityShown, Is.True, "both shown");
        Assert.That(low.LayerPlace, Is.LessThan(guide.LayerPlace), "the guide opened later");
        UiController[] registry = { low, guide };
        Assert.That(DialogGates.EscapeKey(registry), Is.True);
        Settle(registry);
        Assert.That(low.IsClosed, Is.True, "layer 3 is asked before layer 4");
        Assert.That(guide.IsClosed, Is.False, "one dialog per key");
    }

    /// <summary>While a text field has the focus the walk asks only the entities with m_5c (uiswfentitymanager.cpp:296-357):
    /// the guide, opened last, has none and keeps its place; the community query dialog, whose ctor sets it
    /// (uibuddyeventlistener.cpp:1604), takes the key. With no text focus the guide closes first as before.</summary>
    [Test]
    [GameData]
    public void TextFocusAsksOnlyTheDialogsWithTheFlag()
    {
        var query = new CommunityQueryController(new BuddyBook { Common = id => $"#{id:x}" })
        {
            Common = id => $"#{id:x}", Checker = new Ms2.Formats.Text.BanTextChecker(_ => null), ShowBox = _ => { }, NextBox = () => { }
        };
        query.OnQuery(0, 1, "Ann");
        var guide = new LearningQuestController();
        Assert.That(query.KeysWhileTextFocused && !guide.KeysWhileTextFocused, Is.True);
        Load(query); Load(guide);
        Assert.That(query.EntityShown && guide.EntityShown, Is.True, "both shown");
        UiController[] registry = { query, guide };
        Assert.That(DialogGates.EscapeKey(registry, textFocused: true), Is.True);
        Settle(registry);
        Assert.That(query.IsClosed, Is.True, "the query dialog takes Esc over the text field");
        Assert.That(guide.IsClosed, Is.False, "the guide is passed while the field has the focus");
        Assert.That(DialogGates.EscapeKey(registry, textFocused: true), Is.False, "no other dialog with the flag");
        Assert.That(DialogGates.EscapeKey(registry), Is.True);
        Settle(registry);
        Assert.That(guide.IsClosed, Is.True);
    }

    /// <summary>The community window's m_5c follows ChangeTab: set on the blocked and home tabs only
    /// (uibuddyeventlistener.cpp:1061); UIPCInfoDialog sets m_5c = 1 in its ctor (uipcinfodialog.cpp:238) and
    /// UIMyInfoDialog inherits it (uimyinfodialog.h:32); the inventory dialog sets m_5c = 1 in its ctor
    /// (uiinventorydialog.cpp:489), while the learning quest dialog does not.</summary>
    [Test]
    public void TheFlagFollowsTheClientSetters()
    {
        Assert.That(new MyInfoController { PcInfoDialog = true }.KeysWhileTextFocused, Is.True);
        Assert.That(new MyInfoController().KeysWhileTextFocused, Is.True);
        Assert.That(new Ms2.Ui.Shop.ShopController().KeysWhileTextFocused, Is.True);
        Assert.That(new InventoryController().KeysWhileTextFocused, Is.True);
        Assert.That(new LearningQuestController().KeysWhileTextFocused, Is.False);
    }

    [Test]
    [GameData]
    public void CloseAllClosesEveryClosableDialogButTheSystemMenu()
    {
        var guide = new LearningQuestController();
        var menu = new SystemMenuController { MapType = 0, ChannelWord = "Ch.", CurrentChannel = 1, Channels = new[] { new ChannelRow(1) } };
        var book = new Ms2.Net.Packets.ItemBook { TabOf = _ => 0, BaseSlots = _ => 24 };
        var inv = new InventoryController { View = new Ms2.Net.Packets.InventoryView(book) };
        Load(guide); Load(inv); Load(menu);
        UiController[] registry = { guide, inv, menu };
        DialogGates.CloseAll(registry);
        Settle(registry);
        Assert.That(guide.IsClosed && inv.IsClosed, Is.True, "CloseAllDialogs closes both");
        Assert.That(menu.IsClosed, Is.False, "flag 1 is not closable (IsDialogClosable, uiservice.cpp:1001)");
    }

    [Test]
    [GameData]
    public void CloseAllPassesThePlayInstrumentDialog()
    {
        var book = new Ms2.Net.Packets.ItemBook { TabOf = _ => 0, BaseSlots = _ => 24 };
        var inv = new InventoryController { View = new Ms2.Net.Packets.InventoryView(book) };
        var play = new PlayInstrumentDialogController { Manager = new InstrumentManager() };
        Load(inv); Load(play);
        UiController[] registry = { inv, play };
        Assert.That(play.IsClosed, Is.False, "the play dialog is up");
        DialogGates.CloseAll(registry);
        Settle(registry);
        Assert.That(inv.IsClosed, Is.True, "CloseAllDialogs closes the bag");
        Assert.That(play.IsClosed, Is.False, "IsDialogClosable refuses the dialog id 0x4eec (uiservice.cpp:1011)");
    }

    /// <summary>Every client dialog whose ctor sets flag 1 (SetFlag(1, 1)): the Esc key and CloseAllDialogs pass it by
    /// (UIDialog::vfunc_13, uidialog.cpp:848; CUIService::IsDialogClosable, uiservice.cpp:1009). The client list is all 24
    /// ctors with the call; UIDPSDialog (uidpsdialog.cpp:67) and UIUGCExtraCNDialog (uiugcextracndialog.cpp:119, the Chinese
    /// service only) have no controller. The concert stage window is GitHub issue #113: Esc opened the game menu over it on
    /// the client and closed it on ours.</summary>
    static readonly (string Client, Type Ours)[] FlagOneDialogs =
    {
        ("UIArcadeLifeBar", typeof(ArcadeLifeBarController)),                           // uiarcadelifebar.cpp:26
        ("UIArcadeTextEffectDialog", typeof(ArcadeTextEffectDialogController)),         // uiarcadetexteffectdialog.cpp:28
        ("UIBannerAdvertisingDialog", typeof(BannerAdvertisingDialogController)),       // uiattendgiftdialog.cpp:632
        ("UIAutoReviveCountDownDialog", typeof(AutoReviveCountDownController)),         // uiautorevivecountdowndialog.cpp:24
        ("UIDarkStreamScoreDialog", typeof(DarkStreamScoreDialogController)),           // uidarkstreamscoredialog.cpp:37
        ("UIFishingFloatDialog", typeof(FishingFloatDialogController)),                 // uifishingfloatdialog.cpp:98
        ("UIMusicConcertDialog", typeof(MusicConcertDialogController)),                 // uimusicconcertdialog.cpp:61
        ("UIPrizeMoneyDialog", typeof(PrizeMoneyDialogController)),                     // uiprizemoneydialog.cpp:37
        ("UIPvPGuildTeamResultDialog", typeof(PvPGuildTeamResultDialogController)),     // uipvpguildteamresultdialog.cpp:110
        ("UIPvPKillLogDialog", typeof(PvPKillLogController)),                           // uipvpkilllogdialog.cpp
        ("UIPvPRankDuelResultDialog", typeof(PvPRankDuelResultDialogController)),       // uipvprankduelresultdialog.cpp:79
        ("UIPvPRankingDialog", typeof(PvPRankingDialogController)),                     // uipvprankingdialog.cpp
        ("UIPvPTeamFlagGagueDialog", typeof(PvPTeamFlagGagueDialogController)),         // uipvpteamflaggaguedialog.cpp
        ("UIPvPTeamScoreDialog", typeof(PvPTeamScoreDialogController)),                 // uipvpteamscoredialog.cpp
        ("UIQuizHostDialog", typeof(QuizHostDialogController)),                         // uiquizhostdialog.cpp
        ("UIQuizOXSelectDialog", typeof(QuizOxSelectDialogController)),                 // uiquizoxselectdialog.cpp
        ("UIQuizOXWelcomeDialog", typeof(QuizOxWelcomeDialogController)),               // uiquizoxwelcomedialog.cpp
        ("UIShadowExpeditionBossBar", typeof(ShadowExpeditionBossBarController)),       // uishadowexpeditionbossbar.cpp
        ("UISystemMenuDialog", typeof(SystemMenuController)),                           // uisystemmenudialog.cpp
        ("UITypingGameDialog", typeof(TypingGameDialogController)),                     // uitypinggamedialog.cpp
        ("UIWatchAGameDialog", typeof(WatchAGameDialogController)),                     // uiwatchagamedialog.cpp:58
        ("UIWriteMusicDialog", typeof(WriteMusicDialogController)),                     // uiwritemusicdialog.cpp:342
    };

    [Test]
    public void EveryFlagOneDialogPassesEscAndCloseAll()
    {
        var wrong = new List<string>();
        foreach (var (client, ours) in FlagOneDialogs)
        {
            // NotClosable is a constant per class: the ctor's arguments do not matter for it
            var c = (UiController)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(ours);
            if (!c.NotClosable) wrong.Add(client + " -> " + ours.Name);
        }
        Assert.That(wrong, Is.Empty, "flag-1 dialogs that Esc or CloseAllDialogs would close");
    }

    /// <summary>Every client dialog whose ctor (or base ctor) sets flag 0 (SetFlag(0, 1)): always on (UIDialog::vfunc_56,
    /// uidialog.cpp:494), so the Esc key (UIDialog::vfunc_13, uidialog.cpp:846), the field Esc's open-dialog test
    /// (FUN_141274df0) and CloseAllDialogs (CUIService::IsDialogClosable, uiservice.cpp:1005) pass it by. The client list is
    /// all 60 ctor calls; the ones with no controller are UIBeautyShopDevDialog, UIDebugPacketDialog,
    /// UIDungeonExpenseRewardDialog, UIGameModeSelectDialog, UIRegionListDialog, UITutorialSkipDialog and UIMessengerBrowser
    /// (uimessenger.cpp:2695, the chat browser is not a dialog here). The login scene's UICharacterCreateDialog
    /// (uicameraeditdialog.cpp:1249) has its controller outside this assembly (the game's CharacterCreateController, not a
    /// dialog there), so it is not in this list either. The housing point window and the home info panel are GitHub issue #144: Esc closed them on ours
    /// and opened the game menu on the client.</summary>
    static readonly (string Client, Type Ours)[] FlagZeroDialogs =
    {
        ("UIAdPushDialog", typeof(AdPushDialogController)),                               // unit_140e3efd0_uiadpushdialog.cpp:207
        ("UIBeautyShopDialog", typeof(BeautyShopDialogController)),                       // uibeautyshopdialog.cpp:512
        ("UIBeautyShopStyleDialog", typeof(BeautyStyleDialogController)),                 // uibeautyshopstyledialog.cpp:786
        ("UIBlueMarbleGameDialog", typeof(BlueMarbleGameDialogController)),               // uibluemarblegamedialog.cpp:141
        ("UIBlueprintMarketDialog", typeof(Ms2.Ui.Shop.BlueprintMarketDialogController)), // uiblueprintmarketdialog.cpp:184
        ("UIGameMenuDialog", typeof(GameMenuController)),                                 // UIBuiltInDialog, uibuiltindialog.cpp:24
        ("UIMainPlayerInfo", typeof(MainPlayerInfoController)),                           // UIBuiltInDialog, uibuiltindialog.cpp:24
        ("UIRecallScrollNotifyDialog", typeof(RecallScrollNotifyController)),             // UIBuiltInDialog, uibuiltindialog.cpp:24
        ("UICameraEditDialog", typeof(CameraEditDialogController)),                       // uicameraeditdialog.cpp:226
        ("UICameraModeHelpDialog", typeof(CameraModeHelpDialogController)),               // uicameramodehelpdialog.cpp:24
        ("UICardReverseGameDialog", typeof(CardReverseGameDialogController)),             // uicardreversegamedialog.cpp:106
        ("UIChaosDPSDialog", typeof(ChaosDpsController)),                                 // uichaosdpsdialog.cpp:98
        ("UICharacterListDialog", typeof(Ms2.Ui.CharacterListController)),                // uicharacterlistdialog.cpp:556
        ("UIConstructHelpDialog", typeof(ConstructHelpDialogController)),                 // uiconstructhelpdialog.cpp:57
        ("UIDTAttendPopup", typeof(DtAttendPopupController)),                             // uidtattendpopup.cpp:48
        ("UIDTEventDialog", typeof(DtEventDialogController)),                             // uidteventdialog.cpp:185
        ("UIDungeonLobby", typeof(DungeonLobbyController)),                               // uidungeonlobby.cpp:50
        ("UIEnterEventFieldDialog", typeof(EnterEventFieldDialogController)),             // uientereventfielddialog.cpp:67
        ("UILevelUpPackageWidgetDialog", typeof(LevelUpPackageWidgetController)),         // UIEventWidgetDialog, uileveluppackagewidgetdialog.cpp:159
        ("UIBurningEventWidgetDialog", typeof(BurningEventWidgetController)),             // UIEventWidgetDialog, uileveluppackagewidgetdialog.cpp:159
        ("UIGlobalPortalDialog", typeof(GlobalPortalController)),                         // uiglobalportaldialog.cpp:79
        ("UIGroupMessengerBrowser", typeof(GroupMessengerBrowserController)),             // uigroupmessenger.cpp:1439
        ("UIHighlightGameMenu", typeof(HighlightGameMenuController)),                     // uihighlightgamemenu.cpp:407
        ("UIHomeInfoDialog", typeof(HomeInfoDialogController)),                           // uihomeinfodialog.cpp:205
        ("UIHomeMenuDialog", typeof(HomeMenuDialogController)),                           // uihomemenudialog.cpp:225
        ("UIHomeResizeDialog", typeof(HomeResizeDialogController)),                       // uihomeresizedialog.cpp:73
        ("UIUGCHousingPointDialog", typeof(HousingPointDialogController)),                // UIHomeResizeDialog, uihomeresizedialog.cpp:73
        ("UIHouseDemolishDialog", typeof(HouseDemolishDialogController)),                 // unit_14134fc90.cpp:98
        ("UIIndividualDPSDialog", typeof(IndividualDpsController)),                       // uiindividualdpsdialog.cpp:55
        ("UIItemColoringDialog", typeof(ItemColoringDialogController)),                   // uiitemcoloringdialog.cpp:257
        ("UIItemEditDialog", typeof(ItemEditDialogController)),                           // uiitemeditdialog.cpp:209
        ("UILoginDialog", typeof(Ms2.Ui.LoginDialogController)),                          // uilogindialog.cpp:171
        ("UIMessenger", typeof(MessengerController)),                                     // uimessenger.cpp:595
        ("UIMinimapDialog", typeof(MinimapController)),                                   // uiminimapentity.cpp:1082
        ("UINoticeDialog", typeof(NoticeDialogController)),                               // uinoticedialog.cpp:86
        ("UINpcDuelHPBarDialog", typeof(NpcDuelHpBarController)),                         // uinpcduelhpbardialog.cpp:64
        ("UIOxQuizDialog", typeof(OxQuizDialogController)),                               // uioxquizdialog.cpp:36
        ("UIPartyDialog", typeof(PartyController)),                                       // uipartydialog.cpp:401
        ("UIPartyDPSDialog", typeof(PartyDpsController)),                                 // uipartydialog.cpp:1203
        ("UIPerformanceDialog", typeof(PerformanceDialogController)),                     // uipartydialog.cpp:1429
        ("UIPhotoStudioMenuDialog", typeof(PhotoStudioMenuDialogController)),             // uiphotostudiomenudialog.cpp:45
        ("UIPvPGuildTeamDialog", typeof(PvPGuildTeamDialogController)),                   // uipvpguildteamdialog.cpp:147
        ("UIPvPObserverDialog", typeof(PvPObserverDialogController)),                     // uipvpobserverdialog.cpp:76
        ("UIQuestGuideDialog", typeof(QuestGuideController)),                             // uiquesteventlistener.cpp:338
        ("UIQuizDialog", typeof(QuizDialogController)),                                   // uiquizdialog.cpp:72
        ("UIRevivalDialog", typeof(RevivalDialogController)),                             // uirevivaldialog.cpp:163
        ("UIServerListDialog", typeof(Ms2.Ui.ServerListDialogController)),                // uiserverlistdialog.cpp:250
        ("UISmartRecommendNotifyDialog", typeof(SmartRecommendNotifyDialogController)),         // uismartrecommendbillingdialog.cpp:271
        ("UISnowmanEventDialog", typeof(SnowmanEventDialogController)),                   // uisnowmaneventdialog.cpp:88
        ("UISystemMailNotifyDialog", typeof(SystemMailNotifyDialogController)),           // uisystemmailnotifydialog.cpp:229
        ("UISystemShopDialog", typeof(Ms2.Ui.Shop.SystemShopController)),                             // uisystemshopdialog.cpp:201
        ("UITimerDialog", typeof(TimerDialogController)),                                 // uitimerdialog.cpp:40
        ("UITimerGaugeDialog", typeof(TimerGaugeDialogController)),                       // uitimergaugedialog.cpp:47
        ("UITriggerTimerDialog", typeof(TriggerTimerDialogController)),                   // uitriggertimerdialog.cpp:51
        ("UIUGCCubePaletteDialog", typeof(UgcCubePaletteDialogController)),               // uiugccubepalettedialog.cpp:728
        ("UIWhisperNotifyDialog", typeof(WhisperNotifyController)),                       // uiwhispernotifydialog.cpp:161
    };

    [Test]
    public void EveryFlagZeroDialogIsAlwaysOn()
    {
        var wrong = new List<string>();
        foreach (var (client, ours) in FlagZeroDialogs)
        {
            // AlwaysOn is a constant per class: the ctor's arguments do not matter for it
            var c = (UiController)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(ours);
            if (!c.AlwaysOn) wrong.Add(client + " -> " + ours.Name);
        }
        Assert.That(wrong, Is.Empty, "flag-0 dialogs that Esc, the field Esc's test or CloseAllDialogs would count as closable");
    }

    /// <summary>GitHub issue #144: with only the housing point window and the home info panel shown, Esc goes past both
    /// (no dialog takes it, none counts as open for the field Esc, so the game menu opens) and CloseAllDialogs leaves them.</summary>
    [Test]
    [GameData]
    public void EscAndCloseAllPassTheHousingPanels()
    {
        var point = new HousingPointDialogController();
        var info = new HomeInfoDialogController(new HomeInfoDialogTests.Env());
        Load(point); Load(info);
        Settle(point, info);
        Assert.That(point.EntityShown && info.EntityShown, Is.True, "both shown");
        UiController[] registry = { point, info };
        Assert.That(DialogGates.EscapeKey(registry), Is.False, "no dialog takes Esc");
        Assert.That(DialogGates.AnyClosable(registry), Is.False, "the field Esc sees no closable dialog: the game menu opens");
        DialogGates.CloseAll(registry);
        Settle(registry);
        Assert.That(point.IsClosed || info.IsClosed, Is.False, "CloseAllDialogs passes both");
    }

    [Test]
    [GameData]
    public void EscPassesTheConcertWindowAndLeavesItOpen()
    {
        var concert = new MusicConcertDialogController();
        Load(concert);
        Settle(concert);
        Assert.That(concert.EscapeKey(), Is.False, "the concert window does not take Esc (flag 1)");
        UiController[] registry = { concert };
        DialogGates.CloseAll(registry);
        Settle(registry);
        Assert.That(concert.IsClosed, Is.False, "CloseAllDialogs passes the concert window");
    }

    /// <summary>Every client UI class whose ctor sets UISwfEntity::m_5c = 1 (via FUN_1422dc3b0(1) or inlined m_5c = 1)
    /// so UISwfEntityManager::FUN_1422d1c20 (uiswfentitymanager.cpp:296-330) still dispatches keys to it while a text field
    /// is focused. The client has 68 distinct classes setting m_5c = 1 (plus subclasses like UIMyInfoDialog inheriting
    /// UIPCInfoDialog): 54 unconditional controllers here (including MyInfoController for UIPCInfoDialog/UIMyInfoDialog),
    /// 1 conditional controller tested in CommunityTests (UICommunityDialog::ChangeTab), 1 outside this assembly
    /// (UICharacterCreateDialog -> game/ui/create/CharacterCreateController), and 12 unported debug/dev dialogs
    /// (UIAdditionalControlDialog, UIBeautyShopDevDialog, UIDebugGuideDialog, UIDebugPacketDialog, UIItemCreateDialog,
    /// UIMDEditDialog, UIMoveFieldDialog, UINpcControlDialog, UINpcCreateDialog, UIObjectCreateDialog, UIQuestDebugDialog,
    /// UIStatControlDialog).</summary>
    static readonly (string Client, Type Ours)[] KeysWhileTextFocusedDialogs =
    {
        ("UIAchieveDialog", typeof(AchieveController)),                                       // uiachievedialog.cpp:188 (m_5c = 1)
        ("UIAdPushLimitedDialog", typeof(AdPushLimitedDialogController)),                     // uiadpushlimiteddialog.cpp:103
        ("UIBlackMarketDialog", typeof(BlackMarketDialogController)),                         // uiblackmarketdialog.cpp:104
        ("UIBlueprintMarketDialog", typeof(Ms2.Ui.Shop.BlueprintMarketDialogController)),     // uiblueprintmarketdialog.cpp:183
        ("UICameraEditDialog", typeof(CameraEditDialogController)),                           // uicameraeditdialog.cpp:225
        ("UICommunityPopup", typeof(CommunityPopupController)),                               // uicommunitypopup.cpp:54
        ("UICommunityQueryDialog", typeof(CommunityQueryController)),                         // uibuddyeventlistener.cpp:1604
        ("UICoupleActionDialog", typeof(CoupleActionDialogController)),                       // uicoupleactiondialog.cpp:173 (m_5c = 1)
        ("UIDynamicActionDialog", typeof(DynamicActionDialogController)),                     // uidynamicactiondialog.cpp:116 (m_5c = 1)
        ("UIGameDictionaryDialog", typeof(GameDictionaryController)),                         // uigamedictionarydialog.cpp:158
        ("UIGamePadMenuDialog", typeof(GamePadMenuController)),                               // uigamepadmenudialog.cpp:154 (m_5c = 1)
        ("UIGameRankingDialog", typeof(GameRankingDialogController)),                         // uigamerankingdialog.cpp:222
        ("UIGroupMessenger", typeof(GroupMessengerController)),                               // uigroupmessenger.cpp:289
        ("UIHomeInfoDialog", typeof(HomeInfoDialogController)),                               // uihomeinfodialog.cpp:204
        ("UIHomeMenuDialog", typeof(HomeMenuDialogController)),                               // uihomemenudialog.cpp:224
        ("UIHomeOptionDialog", typeof(HomeOptionDialogController)),                           // uihomeoptiondialog.cpp:88
        ("UIHomeSummonDialog", typeof(HomeSummonDialogController)),                           // unit_141299650_uihomesummondialog.cpp:45
        ("UIInventoryDialog", typeof(InventoryController)),                                   // uiinventorydialog.cpp:489 (m_5c = 1)
        ("UIInviteGroupDialog", typeof(InviteGroupDialogController)),                         // uiinventorydialog.cpp:1945
        ("UIItemOptionCreateDialog", typeof(ItemOptionCreateDialogController)),               // uiitemoptioncreatedialog.cpp:104
        ("UILoginDialog", typeof(Ms2.Ui.LoginDialogController)),                              // uilogindialog.cpp:170
        ("UIMaidDialog", typeof(MaidDialogController)),                                       // uimaiddialog.cpp:112
        ("UIMailSendDialog", typeof(MailSendDialogController)),                               // uimaillistdialog.cpp:1358
        ("UIManufactureDialog", typeof(ManufactureDialogController)),                         // uimanufacturedialog.cpp:235
        ("UIMarketBillDialog", typeof(Ms2.Ui.Shop.MarketBillDialogController)),               // uimarketbilldialog.cpp:284
        ("UIMeratMarketDialog", typeof(Ms2.Ui.Shop.MeratMarketDialogController)),             // uimeratmarketdialog.cpp:231
        ("UIMeratMarketRegisterDialog", typeof(Ms2.Ui.Shop.MeratMarketRegisterDialogController)), // uimeratmarketregisterdialog.cpp:219
        ("UIMessageBox", typeof(MessageBoxController)),                                       // uimessagebox.cpp:376
        ("UIMessenger", typeof(MessengerController)),                                         // uimessenger.cpp:594
        ("UIMinimapDialog", typeof(MinimapController)),                                       // uiminimapentity.cpp:1080
        ("UIMyInfoDialog", typeof(MyInfoController)),                                         // uimyinfodialog.h:32 -> uipcinfodialog.cpp:238
        ("UINoticeDialog", typeof(NoticeDialogController)),                                   // uinoticedialog.cpp:85
        ("UIObserveDialog", typeof(ObserveDialogController)),                                 // uiobservedialog.cpp:38
        ("UIPartySearchDialog", typeof(PartySearchDialogController)),                         // uipartysearchdialog.cpp:306
        ("UIPartySearchRegisterDialog", typeof(PartySearchRegisterDialogController)),         // uipartysearchregisterdialog.cpp:107
        ("UIPhotoStudioMenuDialog", typeof(PhotoStudioMenuDialogController)),                 // uiphotostudiomenudialog.cpp:44
        ("UIShopDialog", typeof(Ms2.Ui.Shop.ShopController)),                                 // uishopdialog.cpp:594
        ("UISkillBookAutoDistributeDialog", typeof(SkillBookAutoDistributeController)),       // uiskillbookautodistributedialog.cpp:164
        ("UIStoreDialog", typeof(StoreDialogController)),                                     // uistatuseventlistener.cpp:473 (m_5c = 1)
        ("UITalkPanelSettingDialog", typeof(TalkPanelSettingController)),                     // uitalkpanelsettingdialog.cpp:74
        ("UIUGCCubePaletteDialog", typeof(UgcCubePaletteDialogController)),                   // uiugccubepalettedialog.cpp:727
        ("UIUGCItemEditDialog", typeof(UgcItemEditDialogController)),                         // uiugcitemeditdialog.cpp:247
        ("UIUnlimitedEnchantDialog", typeof(UnlimitedEnchantDialogController)),               // uiunlimitedenchantdialog.cpp:119
        ("UIUpperHudDialog", typeof(UpperHudController)),                                     // uiupperhuddialog.cpp:227
        ("UIVisitorsBookDialog", typeof(VisitorsBookDialogController)),                       // uiupperhuddialog.cpp:1226
        ("UIWeddingAffinityDialog", typeof(WeddingAffinityDialogController)),                 // uiweddingaffinitydialog.cpp:43
        ("UIWeddingBillboardDialog", typeof(WeddingBillboardDialogController)),               // uiweddingbillboarddialog.cpp:122
        ("UIWeddingDialog", typeof(WeddingDialogController)),                                 // uiweddingdialog.cpp:91
        ("UIWeddingGuestDialog", typeof(WeddingGuestDialogController)),                       // uiweddingguestdialog.cpp:109
        ("UIWeddingHallListDialog", typeof(WeddingHallListDialogController)),                 // uiweddinghalllistdialog.cpp:49
        ("UIWeddingHallReservationDialog", typeof(WeddingHallReservationDialogController)),   // uiweddinghallreservationdialog.cpp:100
        ("UIWeddingInvitationDialog", typeof(WeddingInvitationDialogController)),             // uiweddinginvitationdialog.cpp:103
        ("UIWorldMapDialog", typeof(WorldMapController)),                                     // uiworldmapdialog.cpp:262 (m_5c = 1)
        ("UIWriteMusicDialog", typeof(WriteMusicDialogController)),                           // uiwritemusicdialog.cpp:341
    };

    [Test]
    public void EveryKeysWhileTextFocusedDialogMatchesClient()
    {
        var wrong = new List<string>();
        var expected = new HashSet<Type>(KeysWhileTextFocusedDialogs.Select(x => x.Ours))
        {
            typeof(DesignLabEditorController),   // custom script editor reusing uimailsenddialog
            typeof(MessageBoxWindowHost.Side),   // UIMessageBox again: the stage of its boxes that the engine draws
        };
        foreach (var (client, ours) in KeysWhileTextFocusedDialogs)
        {
            var c = (UiController)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(ours);
            if (!c.KeysWhileTextFocused) wrong.Add("missing: " + client + " -> " + ours.Name);
        }
        // Also ensure no controller outside the client list (plus DesignLabEditorController) sets KeysWhileTextFocused => true unconditionally
        foreach (var t in typeof(UiController).Assembly.GetTypes())
        {
            if (t.IsAbstract || !typeof(UiController).IsAssignableFrom(t) || expected.Contains(t)) continue;
            var c = (UiController)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(t);
            if (c.KeysWhileTextFocused) wrong.Add("unexpected: " + t.Name);
        }
        Assert.That(wrong, Is.Empty, "KeysWhileTextFocused mismatch against client m_5c = 1 list");
    }

    [Test]
    [GameData]
    public void InventoryAndWorldMapTakeEscWhileTextFocused()
    {
        var book = new Ms2.Net.Packets.ItemBook { TabOf = _ => 0, BaseSlots = _ => 24 };
        var inv = new InventoryController { View = new Ms2.Net.Packets.InventoryView(book) };
        Load(inv);
        Settle(inv);
        Assert.That(inv.EntityShown, Is.True);
        UiController[] registry = { inv };
        Assert.That(DialogGates.EscapeKey(registry, textFocused: true), Is.True, "UIInventoryDialog sets m_5c = 1 (uiinventorydialog.cpp:489)");
        Settle(inv);
        Assert.That(inv.IsClosed, Is.True);

        var map = new WorldMapController();
        Load(map);
        Settle(map);
        Assert.That(map.EntityShown, Is.True);
        UiController[] mapRegistry = { map };
        Assert.That(DialogGates.EscapeKey(mapRegistry, textFocused: true), Is.True, "UIWorldMapDialog sets m_5c = 1 (uiworldmapdialog.cpp:262)");
        Settle(map);
        Assert.That(map.IsClosed, Is.True);
    }
}

using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

[DataFixture]
public sealed class InstrumentDialogFeatureTests
{
    static readonly PerDataSet<(PackSet, MovieSource)> dataBySet = new();

    static (PackSet, MovieSource) Data()
    {
        if (dataBySet.Value.Item1 == null)
        {
            var p = TestData.Packs(DataSets.Dir());
            dataBySet.Value = (p, TestData.Movies(p));
        }
        return dataBySet.Value;
    }

    [Test, GameData]
    public void PlayInstrumentDialogUpdatesMasteryBarForLevels1To4()
    {
        var (packs, src) = Data();
        var table = InstrumentTable.Of(
            new[] { new InstrumentTable.Instrument(1, 7, 0, 3) },
            new[] { new InstrumentTable.Category(7, 0, 0, "o4") });
        uint exp = 250;
        int grade = 1;
        var mgr = new InstrumentManager { LocalObjectId = () => 5, CategoryOfInstrument = table.CategoryOfInstrument };
        mgr.SetInstrument(1, 900);
        mgr.EnterPcState();
        var c = new PlayInstrumentDialogController
        {
            Manager = mgr,
            Table = table,
            GetMasteryExp = () => exp,
            GetMasteryGrade = () => grade,
            MasteryGradeValue = g => g switch { 1 => 0u, 2 => 1000u, 3 => 3000u, 4 => 6000u, _ => 0u },
        };
        var model = new UiModel(GameTables.Shared(packs, "en")) { HasLocalPlayer = true };
        var (_, p) = src.Open(c.Movie, x => x.Budget = 40_000_000);
        var host = new UiHost(p, c, model);
        Assert.That(host.Load(), Is.True);
        for (int i = 0; i < 30; i++) host.Player.Tick();

        // Level 1: 250 / 1000 = 0.25
        Assert.That(c.MasteryProgressText, Is.EqualTo("250 / 1000"));
        Assert.That(c.MasteryProgress, Is.EqualTo(0.25f).Within(0.001f));
        Assert.That(c.MasteryGradeText, Is.EqualTo(model.Tables.Common("s_play_instrument_grade_Lv1")));

        // Level 4: MAX, 1.0f (uiplayinstrumentdialog.cpp:815-819)
        exp = 6500; grade = 4;
        c.UpdateMasteryBar();
        Assert.That(c.MasteryProgressText, Is.EqualTo("MAX"));
        Assert.That(c.MasteryProgress, Is.EqualTo(1.0f));
        Assert.That(c.MasteryGradeText, Is.EqualTo(model.Tables.Common("s_play_instrument_grade_Lv4")));
    }

    [Test, GameData]
    public void PlayInstrumentDialogWiresAutoPlayPane0x4f07OpenCloseAndNotice()
    {
        var (packs, src) = Data();
        var table = InstrumentTable.Of(
            new[] { new InstrumentTable.Instrument(1, 7, 0, 3) },
            new[] { new InstrumentTable.Category(7, 0, 0, "o4") });
        var inst = Item.Create(new ItemData { Id = 1, Type = 1 }, 1); inst.Uid = 900;
        var score = Item.Create(new ItemData { Id = 2, Type = 0xc }, 1); score.Uid = 901;
        score.Record = new EquipItem { Id = 2, Uid = 901, RemainUses = 3 };
        bool paneOpen = false;
        int paneOpens = 0, paneCloses = 0, paneRefreshes = 0;
        var notices = new List<string>();
        var mgr = new InstrumentManager
        {
            LocalObjectId = () => 5,
            FindItem = u => u == 900 ? inst : u == 901 ? score : null,
            CategoryOfInstrument = table.CategoryOfInstrument,
            CanPlayEnsemble = () => true,
            OpenAutoPlayPane = () => { paneOpen = true; paneOpens++; },
            RefreshAutoPlayPane = () => paneRefreshes++,
        };
        mgr.SetInstrument(1, 900);
        mgr.EnterPcState();
        var c = new PlayInstrumentDialogController
        {
            Manager = mgr,
            Table = table,
            FindItem = mgr.FindItem,
            Notice = notices.Add,
            IsAutoPlayPaneOpen = () => paneOpen,
            CloseAutoPlayPane = () => { paneOpen = false; paneCloses++; },
            SlotItemUid = _ => 901,
        };
        var model = new UiModel(GameTables.Shared(packs, "en")) { HasLocalPlayer = true };
        var (_, p) = src.Open(c.Movie, x => x.Budget = 40_000_000);
        var host = new UiHost(p, c, model);
        Assert.That(host.Load(), Is.True);
        for (int i = 0; i < 30; i++) host.Player.Tick();

        c.OnCallback("OnSelectTab", new object[] { 1 });
        c.OnCallback("OnItemDragEnd", new object[] { 1, "InventoryDialog.901", null });
        c.OnCallback("onPlayNote", Array.Empty<object>());
        mgr.OnPacket(new InstrumentMessage.ScoreStart(1, 0, 5, default, 100, 0, 0, false, "c4"));
        Assert.That(paneOpens, Is.EqualTo(1), "OnPerformStart opens auto-play pane 0x4f07 mode 5");
        Assert.That(paneOpen, Is.True);

        mgr.SetAutoPlayVolume(3);
        Assert.That(paneRefreshes, Is.EqualTo(1));

        c.OnCallback("onStopNote", Array.Empty<object>());
        Assert.That(paneCloses, Is.EqualTo(1), "onStopNote closes auto-play pane 0x4f07");
        Assert.That(mgr.AutoPlayVolume, Is.EqualTo(0));
        Assert.That(notices, Is.EqualTo(new[] { "s_msg_auto_play_instrument_extend_cancel" }));
    }

    [Test, GameData]
    public void CrossMovieDropFromInventoryFillsPlayInstrumentScoreSlot()
    {
        var (packs, src) = Data();
        var table = InstrumentTable.Of(
            new[] { new InstrumentTable.Instrument(1, 7, 0, 3) },
            new[] { new InstrumentTable.Category(7, 0, 0, "o4") });
        var inst = Item.Create(new ItemData { Id = 1, Type = 1 }, 1); inst.Uid = 900;
        var score = Item.Create(new ItemData { Id = 2, Type = 0xc }, 1); score.Uid = 901;
        score.Record = new EquipItem { Id = 2, Uid = 901, RemainUses = 5 };
        var mgr = new InstrumentManager
        {
            LocalObjectId = () => 5,
            FindItem = u => u == 900 ? inst : u == 901 ? score : null,
            CategoryOfInstrument = table.CategoryOfInstrument,
        };
        mgr.SetInstrument(1, 900);
        mgr.EnterPcState();
        var c = new PlayInstrumentDialogController
        {
            Manager = mgr,
            Table = table,
            FindItem = mgr.FindItem,
            SlotItemUid = key => key == "InventoryDialog.2" ? 901 : 0,
        };
        var model = new UiModel(GameTables.Shared(packs, "en")) { HasLocalPlayer = true };
        var (rt, p) = src.Open(c.Movie, x => x.Budget = 40_000_000);
        var host = new UiHost(p, c, model);
        Assert.That(host.Load(), Is.True);
        for (int i = 0; i < 30; i++) p.Tick();
        host.Set(host.Child("m_tab"), "selectedIndex", 1); p.Call(host.Entity, "onSelectTab", new object[] { 1 });
        for (int i = 0; i < 5; i++) p.Tick();

        // Open a real second movie (inventory) and drop its slot onto PlayInstrumentDialog's score slot 1 via UiStage
        var invRt = new Runtime();
        var invLayout = new System.Text.Json.Nodes.JsonObject
        {
            ["movie"] = "inv", ["stage"] = new System.Text.Json.Nodes.JsonObject { ["width"] = 800, ["height"] = 600 },
            ["symbols"] = new System.Text.Json.Nodes.JsonObject(), ["root"] = new System.Text.Json.Nodes.JsonObject(),
        };
        var invP = new Player(invRt, invLayout);
        var iface = invRt.NewNativeClass(UiStage.DragSlotInterface, null);
        iface.IsInterface = true;
        var slotCls = invRt.NewNativeClass("test.Slot", invRt.GetClass("flash.display.Sprite"), dynamic: true);
        slotCls.Interfaces.Add(iface);
        var evCls = invRt.NewNativeClass(UiStage.DragEventClass, invRt.GetClass("flash.events.Event"), dynamic: true);
        invRt.SetProperty(evCls, Name.Public("DRAG_START"), "dragStart");
        invRt.SetProperty(evCls, Name.Public("DRAG_END"), "dragEnd");
        var bag = (AsSprite)slotCls.Construct();
        bag.SetDynamic("binding", "InventoryDialog.2");
        invP.Stage.addChild(bag);
        var dragged = (AsSprite)invRt.GetClass("flash.display.Sprite").Construct();
        invP.Stage.addChild(dragged);

        var scoreSlot1 = (AsDisplayObject)p.Call(host.Child("m_playScorePage"), "getSlot", new object[] { 1 });
        var b = scoreSlot1.getBounds(p.Stage);
        double cx = b.x + b.width * 0.5, cy = b.y + b.height * 0.5;

        var stage = new UiStage();
        stage.Add(invP, () => (0, 0), () => 0);
        stage.Add(p, () => (cx, cy), () => 1);

        var sEv = (AsObject)evCls.Construct("dragStart", true, true);
        sEv.SetDynamic("dragTarget", bag);
        sEv.SetDynamic("dragSprite", dragged);
        invP.Call(bag, "dispatchEvent", new object[] { sEv });

        var drop = dragged.dropTarget;
        Assert.That(drop, Is.Not.Null, "UiStage.DropTarget must find scoreSlot1 at its world bounds");
        var eEv = (AsObject)evCls.Construct("dragEnd", true, true);
        eEv.SetDynamic("dragTarget", bag);
        eEv.SetDynamic("dropTarget", drop);
        eEv.SetDynamic("dragSprite", dragged);
        invP.Call(bag, "dispatchEvent", new object[] { eEv });

        Assert.That(invRt.Errors, Is.Empty, string.Join("; ", invRt.Errors));
        Assert.That(rt.Errors, Is.Empty, string.Join("; ", rt.Errors));
        Assert.That(c.Scores[0]?.Uid, Is.EqualTo(901), "Cross-movie drag from InventoryDialog must fill PlayInstrumentDialog slot 1");

        // over no movie the drag ends on the slot that is drawn outside the stage there, if any
        var free = new UiStage();
        free.Add(invP, () => (0, 0), () => 0);
        invP.Call(bag, "dispatchEvent", new object[] { sEv });
        Assert.That(dragged.dropTarget, Is.Null);
        free.OutsideSlot = () => MainPlayerInfoController.SlotNameOf(7);
        invP.Call(bag, "dispatchEvent", new object[] { sEv });
        Assert.That(Rt.ToString(((AsObject)dragged.dropTarget).GetDynamic("binding")), Is.EqualTo("SlotInfo.skill.0.7"));
    }

    [Test, GameData]
    public void PlayInstrumentDialogScansKeyboardKeysOctavesAndResetsAfter5sIdle()
    {
        var (packs, src) = Data();
        var table = InstrumentTable.Of(
            new[] { new InstrumentTable.Instrument(1, 7, 0, 3) },
            new[] { new InstrumentTable.Category(7, 0, 0, "o4") });
        var inst = Item.Create(new ItemData { Id = 1, Type = 1 }, 1); inst.Uid = 900;
        var sent = new List<IOutPacket>();
        var pressed = new HashSet<int>();
        var released = new HashSet<int>();
        int now = 1000;
        var mgr = new InstrumentManager
        {
            LocalObjectId = () => 5,
            FindItem = u => u == 900 ? inst : null,
            CategoryOfInstrument = table.CategoryOfInstrument,
            Send = sent.Add,
        };
        mgr.SetInstrument(1, 900);
        mgr.EnterPcState();
        var c = new PlayInstrumentDialogController
        {
            Manager = mgr,
            Table = table,
            FindItem = mgr.FindItem,
            Tick = () => now,
            WasKeyPressed = k => pressed.Contains(k),
            WasKeyReleased = k => released.Contains(k),
        };
        var model = new UiModel(GameTables.Shared(packs, "en")) { HasLocalPlayer = true };
        var (_, p) = src.Open(c.Movie, x => x.Budget = 40_000_000);
        var host = new UiHost(p, c, model);
        Assert.That(host.Load(), Is.True);
        for (int i = 0; i < 30; i++) host.Player.Tick();
        Assert.That(mgr.Ensemble, Is.True, "tab 0 puts manager in ensemble/keyboard mode");

        // Press first key (0x2c = Z) at default octave 4 -> note 4*12 + 12 + 0 = 60
        pressed.Add(0x2c);
        c.Update();
        pressed.Clear();
        Assert.That(sent.Count, Is.EqualTo(2), "Start + NoteOn");

        // Press octave up (RShift = 0x36) -> octave 5
        pressed.Add(0x36);
        c.Update();
        pressed.Clear();
        Assert.That(c.Octave, Is.EqualTo(5));

        // Release 0x2c -> NoteOff of original note 60 (even though octave moved to 5!) and starts 5 s idle clock
        released.Add(0x2c);
        c.Update();
        released.Clear();
        Assert.That(sent.Count, Is.EqualTo(3), "NoteOff sent");

        // 5001 ms later with no keys down -> SetEnsemble(false) (sends StopSolo mode 2) + SetEnsemble(true)
        now += 5001;
        sent.Clear();
        c.Update();
        Assert.That(sent.Count, Is.EqualTo(1), "5s idle reset sends StopSolo");
        Assert.That(mgr.Ensemble, Is.True, "ensemble mode re-entered after StopSolo");
    }

    [Test, GameData]
    public void WriteMusicDialogKeyboardGuideShowsBox0x302AndCloseClosesStoryBook()
    {
        var (packs, src) = Data();
        var tables = GameTables.Shared(packs, "en");
        var mgr = new InstrumentManager { LocalObjectId = () => 5 };
        var session = new WriteMusicSession
        {
            Manager = mgr,
            Common = k => tables.Common(k) ?? "",
            CommonById = id => tables.Common(id) ?? "",
        };
        var blank = Item.Create(new ItemData { Id = 1, Type = 0xc, CustomNote = true, MusicNoteLengthMax = 3000 }, 1);
        blank.Uid = 100;
        blank.Record = new EquipItem { Id = 1, Uid = 100, HasMusic = true, MusicWriter = "" };
        session.BeginWriteWithItem(blank);

        var boxes = new List<MessageBoxData>();
        var openedBooks = new List<int>();
        var closedBooks = new List<int>();
        var c = new WriteMusicDialogController
        {
            Session = session,
            Table = tables.Instruments,
            ShowBox = boxes.Add,
            StoryBookId = 42,
            OpenBook = openedBooks.Add,
            CloseStoryBook = closedBooks.Add,
        };
        var model = new UiModel(tables) { HasLocalPlayer = true };
        var (_, p) = src.Open(c.Movie, x => x.Budget = 40_000_000);
        var host = new UiHost(p, c, model);
        Assert.That(host.Load(), Is.True);
        for (int i = 0; i < 30; i++) host.Player.Tick();

        // onClickWriteKeyboard -> FUN_140d73cd0 -> common string 0x302 box
        Assert.That(c.OnCallback("onClickWriteKeyboard", Array.Empty<object>()), Is.True);
        Assert.That(boxes, Has.Count.EqualTo(1));
        Assert.That(boxes[0].Msg, Is.EqualTo(tables.Common(0x302)));

        // onClickHelpStoryBook -> OpenBook(42); Close -> CloseStoryBook(42) (uiwritemusicdialog.cpp:448-453,473-481)
        Assert.That(c.OnCallback("onClickHelpStoryBook", Array.Empty<object>()), Is.True);
        Assert.That(openedBooks, Is.EqualTo(new[] { 42 }));
        c.Close();
        Assert.That(closedBooks, Is.EqualTo(new[] { 42 }));
    }

    [Test]
    public void WriteMusicKeyboardButtonShowsGuideBox0x302()
    {
        var boxes = new List<MessageBoxData>();
        var session = new WriteMusicSession { CommonById = id => $"common:{id:x}" };
        var c = new WriteMusicDialogController
        {
            Session = session,
            ShowBox = boxes.Add,
        };

        Assert.That(c.OnCallback("onClickWriteKeyboard", Array.Empty<object>()), Is.True);
        Assert.That(boxes, Has.Count.EqualTo(1), "onClickWriteKeyboard must show guide message box (common 0x302)");
        Assert.That(boxes[0].Msg, Is.EqualTo("common:302"));
    }

    [Test]
    public void GetKeyDisplayNameMatchesClientKeyTable()
    {
        // CKeyTable::GetKeyDisplayName @0x14142d580 (client/ms2/keytable.cpp:1372-1391)
        var kt = KeyTable.CreateEmpty();
        Assert.That(kt.GetKeyDisplayName(0x1d), Is.EqualTo("LCtrl"));
        Assert.That(kt.GetKeyDisplayName(0x6b), Is.EqualTo("RCtrl"));
        Assert.That(kt.GetKeyDisplayName(0x82), Is.EqualTo("LWindow"));
        Assert.That(kt.GetKeyDisplayName(0x83), Is.EqualTo("RWindow"));
        Assert.That(kt.GetKeyDisplayName(0x38), Is.EqualTo("LAlt"));
        Assert.That(kt.GetKeyDisplayName(0x76), Is.EqualTo("RAlt"));
        Assert.That(kt.GetKeyDisplayName(0x2a), Is.EqualTo("LShift"));
        Assert.That(kt.GetKeyDisplayName(0x36), Is.EqualTo("RShift"));
        Assert.That(kt.GetKeyDisplayName(0x2c), Is.EqualTo(kt.GetKeyName(0x2c)));
    }
}

[TestFixture, NonParallelizable]
public sealed class InstrumentInputBlockTests
{
    Func<bool> savedEnsemble, savedTextFocus, savedStunned;
    Func<uint> savedFlags;
    bool savedTyping;

    [SetUp]
    public void SetUp()
    {
        savedEnsemble = InputBlock.InstrumentEnsemble;
        savedTextFocus = InputBlock.TextFieldFocused;
        savedStunned = InputBlock.OwnStunned;
        savedFlags = InputBlock.OwnStateFlags;
        savedTyping = InputBlock.TypingGame;

        InputBlock.TextFieldFocused = () => false;
        InputBlock.TypingGame = false;
        InputBlock.OwnStunned = () => false;
        InputBlock.OwnStateFlags = () => 0;
    }

    [TearDown]
    public void TearDown()
    {
        InputBlock.InstrumentEnsemble = savedEnsemble;
        InputBlock.TextFieldFocused = savedTextFocus;
        InputBlock.OwnStunned = savedStunned;
        InputBlock.OwnStateFlags = savedFlags;
        InputBlock.TypingGame = savedTyping;
    }

    [Test]
    public void KeyboardModeBlocksHotkeysAndQuickslotsAndClearsOnTabSwitchStopAndMapLeave()
    {
        // CInputKeyHandler::FUN_14116d7a0(0xf) bit 4 (inputkeyhandler.cpp:130-141)
        var mgr = new InstrumentManager { LocalObjectId = () => 5 };
        InputBlock.InstrumentEnsemble = () => mgr.Ensemble;

        Assert.That(InputBlock.Active, Is.False);
        Assert.That(InputBlock.ActionKeys, Is.True, "field shortcuts enabled before keyboard play");
        Assert.That(InputBlock.OwnKeysBlocked, Is.False, "quickslot keys enabled before keyboard play");

        // Tab 0 keyboard play: SetEnsemble(true) blocks hotkeys/quickslots (piano keys like I/M/S/D/C/V/B/N/F1..F8 do not fire them)
        mgr.SetEnsemble(true);
        Assert.That(InputBlock.Active, Is.True);
        Assert.That(InputBlock.ActionKeys, Is.False, "piano key must not trigger field shortcut/hotkey while playing");
        Assert.That(InputBlock.OwnKeysBlocked, Is.True, "piano key must not trigger quickslot/cast while playing");

        // Switching to Tab 1 (SetEnsemble(false)) restores hotkeys/quickslots
        mgr.SetEnsemble(false);
        Assert.That(InputBlock.Active, Is.False);
        Assert.That(InputBlock.ActionKeys, Is.True);
        Assert.That(InputBlock.OwnKeysBlocked, Is.False);

        // Stop() clears Ensemble -> unblocks
        mgr.SetEnsemble(true);
        Assert.That(InputBlock.Active, Is.True);
        mgr.Stop();
        Assert.That(InputBlock.Active, Is.False);

        // OnMapLeft() clears Ensemble -> unblocks
        mgr.SetEnsemble(true);
        Assert.That(InputBlock.Active, Is.True);
        mgr.OnMapLeft();
        Assert.That(InputBlock.Active, Is.False);
    }
}

using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The quiz event's windows on their movies (needs MS2_DATA): the question and answer card (UIQuizDialog 0x4ee1,
/// uiquizdialog.cpp) and the UGC OX quiz event's dialogs (0x4f44, 0x4f45, 0x4f47, 0x4f48, 0x4f7d): each movie loads, every callback
/// the client answers is answered, and the sends carry the client's HomeAction sub types.</summary>
[DataFixture]
public class QuizDialogsTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();
    static GameTables tables { get => tablesBySet.Value; set => tablesBySet.Value = value; }
    static readonly PerDataSet<GameTables> tablesBySet = new();

    static void Setup()
    {
        var d = DataSets.Dir();
        packs ??= TestData.Packs(d);
        src ??= TestData.Movies(packs);
        tables ??= new GameTables(packs, "en");
    }

    static (UiHost Host, Runtime Run) Load(UiController c)
    {
        Setup();
        var (rt, p) = src.Open(c.Movie, r => r.Budget = 20_000_000, c.Libraries);
        p.StageW = 1920; p.StageH = 1200;
        var h = new UiHost(p, c, new UiModel(tables)) { ClientStageW = 1920, ClientStageH = 1200 };
        Assert.That(h.Load(), Is.True, c.Movie + " load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 3; i++) p.Tick();
        return (h, rt);
    }

    static string TextOf(UiHost h, object clip, string clipName, string field = "textField")
    {
        var c = h.FindNamed(clipName, (AsDisplayObject)clip);
        var f = c == null ? null : h.FindNamed(field, c);
        return f == null ? null : Rt.ToString(h.Get(f, "text"));
    }

    [Test, GameData]
    public void TheQuestionPageShowsTheTextsAndCountsDown()
    {
        Setup();
        long now = 1000;
        var sounds = new List<string>();
        var c = new QuizDialogController { TickMs = () => now, Sound = sounds.Add };
        var (h, rt) = Load(c);
        Assert.That(h.Entity, Is.Not.Null);
        sounds.Clear();   // OnLoadComplete shows the (empty) page: the count of 0 sounds like the client's
        c.OnQuizPacket(new QuizQuestion("cat", "line1\\nline2", "!", 4));
        Assert.That(c.Question, Is.EqualTo("line1\nline2!"));
        Assert.That(c.Deadline, Is.EqualTo(5000));
        var q = h.Child("m_question");
        Assert.That(h.Get(q, "visible"), Is.EqualTo(true));
        Assert.That(h.Get(h.Child("m_answer"), "visible"), Is.EqualTo(false));
        Assert.That(TextOf(h, q, "questionText"), Is.EqualTo("line1\nline2!"));
        Assert.That(TextOf(h, q, "categoryText"), Is.EqualTo("cat"));
        Assert.That(c.CountDown.Remain, Is.EqualTo(4));
        Assert.That(sounds, Is.EqualTo(new[] { "Count04", CountDownTimer.NumberEffectSound }));
        now = 2500; c.Update();
        Assert.That(c.CountDown.Remain, Is.EqualTo(3), "a new second");
        now = 5000; c.Update();
        Assert.That(c.Deadline, Is.EqualTo(0), "the page is hidden at the deadline");
        Assert.That(c.CountDown.Remain, Is.EqualTo(0));
        Assert.That(rt.Errors, Is.Empty);
    }

    // uiquizdialog.cpp:171/119: the page's vfunc_13 is GotoAndPlay("show"/"hide") (asmovieclip.cpp:111). The "hide" label plays the
    // page out, and the movie's own last hide frame makes it invisible, so the page is gone some frames after the deadline.
    [Test, GameData]
    public void TheDeadlinePlaysThePageOut()
    {
        Setup();
        long now = 1000;
        var c = new QuizDialogController { TickMs = () => now, Sound = _ => { } };
        var (rt, p) = src.Open(c.Movie, r => r.Budget = 20_000_000, c.Libraries);
        p.StageW = 1920; p.StageH = 1200;
        var h = new UiHost(p, c, new UiModel(tables)) { ClientStageW = 1920, ClientStageH = 1200 };
        Assert.That(h.Load(), Is.True, c.Movie + " load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 3; i++) p.Tick();
        c.OnQuizPacket(new QuizQuestion("cat", "q", "", 4));
        var q = h.Child("m_question");
        for (int i = 0; i < 40; i++) p.Tick();
        Assert.That(h.Get(q, "visible"), Is.EqualTo(true), "the page stays up after its opening");
        now = 5000; c.Update();
        Assert.That(c.Deadline, Is.EqualTo(0));
        for (int i = 0; i < 40; i++) p.Tick();
        Assert.That(h.Get(q, "visible"), Is.EqualTo(false), "the hide label ran to its last frame");
        Assert.That(rt.Errors, Is.Empty);
    }

    // ASCountDownTimer::Update sets the digit clips through FUN_140cffde0, the named child's gotoAndStop(10 - remain): the 10-frame
    // clips stay on their digit. Before, "m_number" was written as a property and the clips played through every digit on a loop.
    [Test, GameData]
    public void TheCountdownDigitsStopOnTheirFrame()
    {
        Setup();
        long now = 1000;
        var c = new QuizDialogController { TickMs = () => now, Sound = _ => { } };
        var (rt, p) = src.Open(c.Movie, r => r.Budget = 20_000_000, c.Libraries);
        p.StageW = 1920; p.StageH = 1200;
        var h = new UiHost(p, c, new UiModel(tables)) { ClientStageW = 1920, ClientStageH = 1200 };
        Assert.That(h.Load(), Is.True, c.Movie + " load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 3; i++) p.Tick();
        if (h.Child("m_countDown") is not { } clip) { Assert.Ignore("this data set's quiz movie has no m_countDown clip"); return; }
        var number = (AsMovieClip)h.Child("m_number", clip);
        var outline = (AsMovieClip)h.Child("m_numberOutline", clip);
        c.OnQuizPacket(new QuizQuestion("c", "q", "", 4));
        Assert.That(number.currentFrame, Is.EqualTo(6), "remain 4 -> digit frame 10 - 4");
        Assert.That(outline.currentFrame, Is.EqualTo(6));
        var seen = new HashSet<int>();
        for (int ms = 17; ms < 990; ms += 17)
        {
            now = 1000 + ms; c.Update();
            p.Tick();
            seen.Add(number.currentFrame);
            Assert.That(outline.currentFrame, Is.EqualTo(number.currentFrame));
        }
        Assert.That(seen, Is.EqualTo(new[] { 6 }), "the digit stays put within its second");
        now = 2200; c.Update();
        Assert.That(number.currentFrame, Is.EqualTo(7), "the next second, remain 3");
        Assert.That(rt.Errors, Is.Empty);
    }

    [Test, GameData]
    public void TheCountdownWaitsForTheFifthSecond()
    {
        Setup();
        long now = 0;
        var sounds = new List<string>();
        var c = new QuizDialogController { TickMs = () => now, Sound = sounds.Add };
        Load(c);
        sounds.Clear();
        c.OnQuizPacket(new QuizQuestion("c", "q", "", 8));
        Assert.That(sounds, Is.Empty, "SetCount(5): a remain above it shows nothing");
        now = 3500; c.Update();
        Assert.That(c.CountDown.Remain, Is.EqualTo(5));
        Assert.That(sounds, Is.EqualTo(new[] { "Count05", CountDownTimer.NumberEffectSound }));
    }

    [Test, GameData]
    public void TheAnswerPageMarksCorrectAndIncorrect()
    {
        Setup();
        var c = new QuizDialogController();
        var (h, rt) = Load(c);
        c.OnQuizPacket(new QuizAnswer(true, "yes\\nno", 3));
        var a = h.Child("m_answer");
        Assert.That(h.Get(a, "visible"), Is.EqualTo(true));
        Assert.That(h.Get(h.Child("m_question"), "visible"), Is.EqualTo(false));
        Assert.That(TextOf(h, a, "answerText"), Is.EqualTo("yes\nno"));
        var mark = h.FindNamed("correctMark1", (AsDisplayObject)a);
        Assert.That(mark, Is.Not.Null);
        Assert.That(Rt.ToString(h.Get(mark, "currentLabel")), Is.EqualTo("correct"));
        c.OnQuizPacket(new QuizAnswer(false, "x", 3));
        Assert.That(Rt.ToString(h.Get(h.FindNamed("correctMark2", (AsDisplayObject)a), "currentLabel")), Is.EqualTo("incorrect"));
        Assert.That(rt.Errors, Is.Empty);
    }

    [Test, GameData]
    public void APacketWhileClosedOpensTheDialog()
    {
        var c = new QuizDialogController();
        int opened = 0;
        c.IsOpen = () => false;
        c.Open = () => opened++;
        c.OnQuizPacket(new QuizQuestion("c", "q", "", 1));
        Assert.That(opened, Is.EqualTo(1));
        Assert.That(c.Mode, Is.EqualTo(0));
    }

    [Test, GameData]
    public void TheWelcomeDialogStartsTheEvent()
    {
        Setup();
        var sent = new List<UgcOxRequest>();
        var c = new QuizOxWelcomeDialogController { Send = sent.Add };
        var (h, rt) = Load(c);
        Assert.That(h.Entity, Is.Not.Null);
        c.SetHost(true);
        Assert.That(c.OnCallback("OnClickStart", new object[] { 1 }), Is.True);
        Assert.That(sent.Select(s => s.Sub), Is.EqualTo(new[] { UgcOxRequest.SubStart }));
        Assert.That(rt.Errors, Is.Empty);
    }

    [Test, GameData]
    public void TheSelectDialogSendsTheAnswer()
    {
        Setup();
        var sent = new List<UgcOxRequest>();
        var c = new QuizOxSelectDialogController { Send = sent.Add };
        var (h, rt) = Load(c);
        Assert.That(h.Entity, Is.Not.Null);
        Assert.That(c.OnCallback("OnClickAnswer", new object[] { 1 }), Is.True);
        Assert.That(sent.Single(), Is.EqualTo(new UgcOxAnswer(1)));
        Assert.That(rt.Errors, Is.Empty);
    }

    [Test, GameData]
    public void TheHostDialogSubmitsTrimmedQuestionsAndFinishes()
    {
        Setup();
        var sent = new List<UgcOxRequest>();
        var notices = new List<string>();
        var boxes = new List<Action<int>>();
        var c = new QuizHostDialogController { Send = sent.Add, ChatNotice = notices.Add, ConfirmBox = (_, cb) => boxes.Add(cb) };
        var (h, rt) = Load(c);
        Assert.That(h.Entity, Is.Not.Null);
        c.OnCallback("OnQuestionSubmit", new object[] { "  " });
        Assert.That(sent, Is.Empty, "an empty question sends nothing");
        c.OnCallback("OnQuestionSubmit", new object[] { " hi " });
        Assert.That(sent.Single(), Is.EqualTo(new UgcOxQuestion("hi")));
        sent.Clear();
        c.OnCallback("OnFinishEvent", Array.Empty<object>());
        Assert.That(notices, Has.Count.EqualTo(1), "round 1: the notice");
        Assert.That(boxes, Is.Empty);
        c.SetRound(2);
        c.OnCallback("OnFinishEvent", Array.Empty<object>());
        Assert.That(boxes, Has.Count.EqualTo(1));
        boxes[0](1);
        Assert.That(sent, Is.Empty, "only OK sends");
        boxes[0](0);
        Assert.That(sent.Single().Sub, Is.EqualTo(UgcOxRequest.SubFinish));
        c.EnableSubmit(false);
        c.EnableFinish(true);
        Assert.That(rt.Errors, Is.Empty);
    }

    [Test, GameData]
    public void TheCreateDialogFillsTheFeesAndCreates()
    {
        Setup();
        var sent = new List<UgcOxRequest>();
        var c = new QuizOxCreateDialogController { Send = sent.Add };
        c.SetFees(new[] { 100, 500 });
        var (h, rt) = Load(c);
        Assert.That(h.Entity, Is.Not.Null);
        Assert.That(h.Child("m_dropdownEntryFee"), Is.Not.Null);
        Assert.That(Rt.ToString(h.Get(h.Child("m_textHostFee"), "text")), Is.EqualTo("100"));
        c.OnCallback("OnCreate", new object[] { 500, 2, 3 });
        Assert.That(sent.Single(), Is.EqualTo(new UgcOxCreateRequest(500, 2, 3)));
        Assert.That(c.OnCallback("OnCancel", Array.Empty<object>()), Is.True);
        Assert.That(rt.Errors, Is.Empty);
    }

    /// <summary>FUN_140e00250 (unit_140dfef30_ugcoxevent.cpp:449): with the content shut down the fees' answer gives only the notice.</summary>
    [Test, GameData]
    public void TheCreateWindowStaysClosedWhileTheContentIsShutDown()
    {
        Setup();
        var notices = new List<string>();
        bool shutdown = true;
        var c = new QuizOxCreateDialogController { SystemNotice = notices.Add, CreateShutdown = () => shutdown };
        var model = new UiModel(tables);
        Assert.That(c.RefuseOpen(model), Is.True);
        Assert.That(notices, Is.EqualTo(new[] { tables.Common("s_ugcox_create_fail_shutdown") ?? "" }));
        shutdown = false;
        Assert.That(c.RefuseOpen(model), Is.False);
        Assert.That(notices, Has.Count.EqualTo(1));
    }

    [Test, GameData]
    public void TheQuizButtonsPromoteAndCreate()
    {
        Setup();
        var sent = new List<UgcOxRequest>();
        var notices = new List<string>();
        bool shutdown = false;
        var c = new OxQuizDialogController { Send = sent.Add, SystemNotice = notices.Add, CreateShutdown = () => shutdown };
        var (h, rt) = Load(c);
        Assert.That(h.Has(h.Entity, "setQuizPromoteCooltime"), Is.True);
        c.OnCallback("OnQuizPromote", Array.Empty<object>());
        c.OnCallback("OnQuizCreate", Array.Empty<object>());
        Assert.That(sent.Select(s => s.Sub), Is.EqualTo(new[] { UgcOxRequest.SubPromote, UgcOxRequest.SubRequestCreate }));
        shutdown = true;
        c.OnCallback("OnQuizPromote", Array.Empty<object>());
        Assert.That(sent, Has.Count.EqualTo(2));
        Assert.That(notices, Has.Count.EqualTo(1));
        c.UpdatePromoteState(new UgcOxPromoteState(1, 30000, 5, 60000));
        Assert.That(c.LastCooltime, Is.EqualTo((30f, 60f)));
        // UpdatePromoteState (unit_140dfef30_ugcoxevent.cpp:750): none left, the cool time that runs stays
        c.UpdatePromoteState(new UgcOxPromoteState(5, 7000, 5, 8000));
        Assert.That(c.LastCooltime, Is.EqualTo((30f, 60f)));
        Assert.That(rt.Errors, Is.Empty);
    }

    [Test, GameData]
    public void UgcOxHostQuickSlotsApplyAndReleaseWithKeyTableMode7()
    {
        Setup();
        var t = new ServerKeyTable();
        t.Apply(new Maple2.PacketLib.Tools.ByteReader(ServerKeyTable.Write(0, false, Array.Empty<KeyBinding>(), 0,
            new IReadOnlyList<(int, QuickSlotEntry)>[] { new[] { (3, new QuickSlotEntry(10500001, 0, 0)) }, Array.Empty<(int, QuickSlotEntry)>() })));
        var m = new UiModel(tables) { HasLocalPlayer = true, ServerKeys = t };
        var sent = new List<Ms2.Net.Wire.IOutPacket>();
        var modes = new List<bool>();
        var info = new MainPlayerInfoController { Send = sent.Add };
        info.SkillSetModeChanged += modes.Add;
        var (rt, p) = src.Open(info.Movie, x => x.Budget = 40_000_000);
        p.StageW = 1280; p.StageH = 720;
        var h = new UiHost(p, info, m);
        Assert.That(h.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 30; i++) p.Tick();

        // FUN_140e00fd0 (unit_140dfef30_ugcoxevent.cpp:657-674) -> CKeyTable::ApplyItemListToQuickSlots (keytable.cpp:1836-1870)
        info.ApplyItemListToQuickSlots(QuizHostDialogController.HostQuickSlotItems);
        Assert.That((t.Locked, m.Keys.Locked), Is.EqualTo((true, true)));
        Assert.That(modes, Is.EqualTo(new[] { true }));
        for (int s = 0; s < 8; s++)
            Assert.That(info.ShownEntry(s), Is.EqualTo(default(QuickSlotEntry)), $"slot {s} cleared");
        int[] expected = { 0x1c9c703, 0x1c9c704, 0x1c9c705, 0x1c9c706, 0x1c9c707 };
        for (int k = 0; k < expected.Length; k++)
        {
            Assert.That(info.ShownEntry(8 + k), Is.EqualTo(new QuickSlotEntry(0, expected[k], 0)), $"slot {8 + k}");
            Assert.That(t.Entry(0, 8 + k), Is.EqualTo(new QuickSlotEntry(0, expected[k], 0)), $"page entry {8 + k}");
        }

        // the page arrows and keys keep the host's items on the slots: the other pages are empty
        var pages = new List<int>();
        info.QuickSlotPageChanged += pages.Add;
        info.OnCallback("onNextPage", Array.Empty<object>());
        info.OnCallback("onPrevPage", Array.Empty<object>());
        Assert.That(pages, Is.Empty);
        Assert.That((t.CurrentPage, info.ShownEntry(8).ItemId), Is.EqualTo((0, expected[0])));

        // SendKeyTableMode7 (keytable.cpp:2021-2034): unlocks, clears slots, sends KeyTableUnlockRequest
        info.ReleaseSkillSet();
        Assert.That((t.Locked, m.Keys.Locked), Is.EqualTo((false, false)));
        Assert.That(modes, Is.EqualTo(new[] { true, false }));
        Assert.That(info.ShownEntry(8), Is.EqualTo(default(QuickSlotEntry)));
        Assert.That(info.ShownEntry(3), Is.EqualTo(new QuickSlotEntry(10500001, 0, 0)), "the host's own slot, before any answer");
        Assert.That(sent, Is.EqualTo(new Ms2.Net.Wire.IOutPacket[] { new KeyTableUnlockRequest() }));

        // the server's mode 7 pages are read again once unlocked (keytable.cpp:355-356) and fill the quick slots
        t.Apply(new Maple2.PacketLib.Tools.ByteReader(ServerKeyTable.Write(7, false, null, 0,
            new IReadOnlyList<(int, QuickSlotEntry)>[] { new[] { (3, new QuickSlotEntry(10500001, 0, 0)) } })));
        info.OnKeyTable();
        Assert.That(info.ShownEntry(3), Is.EqualTo(new QuickSlotEntry(10500001, 0, 0)), "the hotbar is back after the host's release");
        Assert.That(rt.Errors, Is.Empty);
    }

    [Test]
    public void AHostsLockedKeyTableIsLiftedWhenTheMyPcGoesWithNoSkillSet()
    {
        // the host leaves the field or logs out with the item list still applied: the new MyPC's CSkillSystem::Init applies
        // no set, so CKeyTable::SendKeyTableMode7 (keytable.cpp:2021-2034) unlocks; the next mode 7 pages are read again
        var page = new IReadOnlyList<(int, QuickSlotEntry)>[] { new[] { (3, new QuickSlotEntry(10500001, 0, 0)) } };
        var keys = new ServerKeyTable();
        keys.Apply(new Maple2.PacketLib.Tools.ByteReader(ServerKeyTable.Write(0, false, Array.Empty<KeyBinding>(), 0, page)));
        keys.Locked = true;                                    // ApplyItemListToQuickSlots (keytable.cpp:1836-1870)
        keys.ClearPages();
        var sets = new Ms2.Ui.Skills.SkillSetList();
        int applied = 0;

        sets.Drop(Ms2.Ui.Skills.SkillSetTable.Load(System.Xml.Linq.XDocument.Parse("<ms2/>"), _ => true), keys, () => applied++);
        Assert.That((keys.Locked, applied), Is.EqualTo((false, 1)));
        Assert.That(keys.Entry(0, 3).SkillId, Is.EqualTo(10500001), "the own pages come back with the lock's end");
        keys.Apply(new Maple2.PacketLib.Tools.ByteReader(ServerKeyTable.Write(7, false, null, 0, page)));
        Assert.That(keys.Entry(0, 3).SkillId, Is.EqualTo(10500001), "the next field's pages fill the quick slots");
    }

    [Test, GameData]
    public void UgcOxHostQuickSlotItemsExecuteCommandsAndToggleCamera()
    {
        Setup();
        var commands = new UgcOxHostCommands();
        var sent = new List<UgcOxRequest>();
        int clears = 0;
        var cameraSteps = new List<(int Id, bool Start)>();

        // Real host quick-slot items (0x1c9c703..0x1c9c707) from data: every UGCMapOX-tagged item executes via "ugcevent". The global data
        // has ten and marks them by the function "Client", not by the tag (GMS2 @0x140ad5c60).
        bool global = tables.Locale == "NA";
        int[] hostItems = Enumerable.Range(0x1c9c703, global ? 10 : 5).ToArray();
        int tagged = 0, executed = 0;
        foreach (int id in hostItems)
        {
            var data = tables.Items.Get(id);
            if (data is not { IsUgcMapOX: true }) continue;
            tagged++;
            Assert.That(data.FunctionArgs, Is.Not.Empty, $"item {id} must have FunctionArgs");
            Assert.That(data.FunctionArgs[0], Is.EqualTo("ugcevent"), $"item {id} must start with ugcevent");
            if (commands.TryExecuteQuickSlotItem(data, sent.Add, () => clears++, (obj, on) => cameraSteps.Add((obj, on))))
                executed++;
        }
        Assert.That(executed, Is.EqualTo(tagged));
        if (global || tables.Locale == "KR") Assert.That(tagged, Is.EqualTo(hostItems.Length));

        // the slot of one that is not in the bag is not locked, and its key runs the command
        var world = new Ms2.Ui.Skills.SlotWorld { HasPc = true, ItemData = tables.Items.Get, Inventory = Array.Empty<EquipItem>() };
        foreach (int id in hostItems.Where(i => tables.Items.Get(i) is { IsUgcMapOX: true }))
        {
            Assert.That(Ms2.Ui.Skills.SkillSlotState.DisableReasonOf(world, 0, id, 0, 0), Is.EqualTo(Ms2.Ui.Skills.SlotDisableReason.None), $"item {id}");
            Assert.That(Ms2.Ui.Skills.QuickSlotEdit.ResolveQuickSlotItemKey(world, id, 0, out _, out _),
                Is.EqualTo(Ms2.Ui.Skills.QuickSlotEdit.QuickSlotItemKeyOutcome.UgcOxEvent), $"item {id}");
        }

        // Non-UGCMapOX item is ignored by TryExecuteQuickSlotItem even if args start with "ugcevent".
        var nonOx = new Ms2.Ui.Items.ItemData { StringTag = "Other" };
        nonOx.FunctionArgs.AddRange(new[] { "ugcevent", "next" });
        Assert.That(commands.TryExecuteQuickSlotItem(nonOx, sent.Add, () => clears++, (obj, on) => cameraSteps.Add((obj, on))), Is.False);

        // Explicit verification of all 5 FUN_140dffeb0 subcommands (unit_140dfef30_ugcoxevent.cpp:382-445).
        commands.ResetCamera();
        sent.Clear();
        clears = 0;
        cameraSteps.Clear();

        Assert.That(commands.Execute(new[] { "ugcevent", "camera", "42" }, sent.Add, () => clears++, (obj, on) => cameraSteps.Add((obj, on))), Is.True);
        Assert.That((commands.CameraObject, clears), Is.EqualTo((42, 1)));
        Assert.That(cameraSteps, Is.EqualTo(new[] { (42, true) }));

        // Pressing the same camera object again toggles it off (-1, step false).
        Assert.That(commands.Execute(new[] { "ugcevent", "camera", "42" }, sent.Add, () => clears++, (obj, on) => cameraSteps.Add((obj, on))), Is.True);
        Assert.That((commands.CameraObject, clears), Is.EqualTo((-1, 2)));
        Assert.That(cameraSteps, Is.EqualTo(new[] { (42, true), (42, false) }));

        // Non-positive camera id is ignored.
        Assert.That(commands.Execute(new[] { "ugcevent", "camera", "0" }, sent.Add, () => clears++, (obj, on) => cameraSteps.Add((obj, on))), Is.True);
        Assert.That(clears, Is.EqualTo(2));

        Assert.That(commands.Execute(new[] { "ugcevent", "next" }, sent.Add, () => clears++, (obj, on) => cameraSteps.Add((obj, on))), Is.True);
        Assert.That(commands.Execute(new[] { "ugcevent", "answer", "o" }, sent.Add, () => clears++, (obj, on) => cameraSteps.Add((obj, on))), Is.True);
        Assert.That(commands.Execute(new[] { "ugcevent", "answer", "x" }, sent.Add, () => clears++, (obj, on) => cameraSteps.Add((obj, on))), Is.True);
        Assert.That(commands.Execute(new[] { "ugcevent", "answer", "bad" }, sent.Add, () => clears++, (obj, on) => cameraSteps.Add((obj, on))), Is.True);
        Assert.That(commands.Execute(new[] { "ugcevent", "remove_wall" }, sent.Add, () => clears++, (obj, on) => cameraSteps.Add((obj, on))), Is.True);
        Assert.That(commands.Execute(new[] { "ugcevent", "resurrect" }, sent.Add, () => clears++, (obj, on) => cameraSteps.Add((obj, on))), Is.True);
        Assert.That(commands.Execute(new[] { "ugcevent", "unknown" }, sent.Add, () => clears++, (obj, on) => cameraSteps.Add((obj, on))), Is.False);

        Assert.That(sent, Is.EqualTo(new UgcOxRequest[]
        {
            new UgcOxRequest(UgcOxRequest.SubNext),
            new UgcOxAnswer(1),
            new UgcOxAnswer(0),
            new UgcOxRequest(UgcOxRequest.SubRemoveWall),
            new UgcOxRequest(UgcOxRequest.SubResurrect),
        }));
    }

    [Test, GameData]
    public void MessengerJoinUgcEventRunsHomeVisitGateAndShowsMoveHomeConfirmBox()
    {
        Setup();
        var model = new UiModel(tables) { HasLocalPlayer = true };
        var browser = new MessengerBrowser(model);
        var received = new List<(long AccountId, long CharId, UgcOxRules Rules)>();
        browser.JoinUgcEvent = (acc, chr, rules) => received.Add((acc, chr, rules));

        var messenger = new MessengerController(model.Tables.DefaultMessengers[0], "messengerdialog0.xml", true, browser);
        var (rt, p) = src.Open(messenger.Movie, x => x.Budget = 40_000_000);
        p.StageW = 1280; p.StageH = 720;
        var h = new UiHost(p, messenger, model);
        Assert.That(h.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));

        // UIMessenger::vfunc_45 "joinUGCEvent" (uimessenger.cpp:4771-4790) parses 6 args and forwards to Browser.JoinUgcEvent.
        messenger.GetUserData("joinUGCEvent", new object[] { "QuizHost", "987654321", "112233", "5000", "30", "70" });
        Assert.That(received, Has.Count.EqualTo(1));
        Assert.That(received[0], Is.EqualTo((987654321L, 112233L, new UgcOxRules("QuizHost", 5000L, 30, 70))));

        var notices = new List<string>();
        var boxes = new List<MessageBoxData>();
        var moved = new List<long>();
        var baseState = new HomeVisitState(
            HasLocalPlayer: true,
            OwnCharId: 555,
            IsDead: false,
            InHomeField: false,
            IsPlotMode1: false,
            FieldHomeReturnable: true,
            HoldsLift: false,
            CurStateId: 1,
            CurSubState: -1);

        // Self is silently refused (FUN_1418fd330).
        Assert.That(UgcOxHostCommands.TryRequestMoveHome(
            baseState with { OwnCharId = 112233 }, 987654321L, 112233L, received[0].Rules,
            tables.Common, tables.Common, notices.Add, () => true, moved.Add, boxes.Add), Is.Null);
        Assert.That((notices.Count, boxes.Count), Is.EqualTo((0, 0)));

        // Dead player gets s_home_visit_failed_dead (0x87a) and no confirm box.
        Assert.That(UgcOxHostCommands.TryRequestMoveHome(
            baseState with { IsDead = true }, 987654321L, 112233L, received[0].Rules,
            tables.Common, tables.Common, notices.Add, () => true, moved.Add, boxes.Add), Is.Null);
        Assert.That(notices, Is.EqualTo(new[] { tables.Common(HomeVisitGate.DeadTextId) }));
        Assert.That(boxes, Is.Empty);

        // Allowed player gets CMsgBoxData(0x27) preset 1 with formatted rule body + move-home title + accountId arg 0.
        var box = UgcOxHostCommands.TryRequestMoveHome(
            baseState, 987654321L, 112233L, received[0].Rules,
            tables.Common, tables.Common, notices.Add, () => true, moved.Add, boxes.Add);
        Assert.That(box, Is.Not.Null);
        Assert.That(boxes, Has.Count.EqualTo(1));
        Assert.That((box.Type, box.ArgLong(0, 0)), Is.EqualTo((0x27, 987654321L)));
        Assert.That(box.Btn0, Is.Not.Empty);
        Assert.That(box.Btn1, Is.Not.Empty);
        Assert.That(box.Title, Is.EqualTo(UgcOxTexts.MoveHomeConfirm(tables.Common(UgcOxTexts.MoveHomeConfirmKey), "QuizHost")));
        Assert.That(box.Msg, Is.EqualTo(UgcOxTexts.Rules(tables.Common(UgcOxTexts.RuleKey), received[0].Rules)));

        // Cancel sends nothing; OK invokes SendRequestMoveFieldMode2 with the account id from arg 0.
        box.Callback(1, box);
        Assert.That(moved, Is.Empty);
        box.Callback(0, box);
        Assert.That(moved, Is.EqualTo(new[] { 987654321L }));
        Assert.That(rt.Errors, Is.Empty);
    }

    /// <summary>HomeAction 10 sub 5 (FUN_140e00690, unit_140dfef30_ugcoxevent.cpp:501-530; FUN_140dff700 :273-295) on the
    /// data set's texts: the host moves at once, anyone else confirms, and the OK checks the mesos against the fee.</summary>
    [Test, GameData]
    public void TheMoveToAnEventMovesTheHostAndAsksTheOthersForTheFee()
    {
        Setup();
        var rules = new UgcOxRules("QuizHost", 5000L, 30, 70);
        var m = new UgcOxMove(62000001, 7, 987654321L, rules);
        var moved = new List<(int Map, int Portal)>();
        var notices = new List<string>();
        var boxes = new List<MessageBoxData>();
        long mesos = 4999;
        bool player = true;
        MessageBoxData Move(long own) => UgcOxHostCommands.OnMove(m, own, tables.Common, () => player, () => mesos,
            notices.Add, (map, portal) => moved.Add((map, portal)), boxes.Add);

        // the host: RequestMoveField mode 0 to the event's map and portal, no box
        Assert.That(Move(987654321L), Is.Null);
        Assert.That(moved, Is.EqualTo(new[] { (62000001, 7) }));
        Assert.That(boxes, Is.Empty);
        moved.Clear();

        // anyone else: a 0x27 preset 1 box, the rules under the move title, map / portal / fee as args 0-2
        var box = Move(1L);
        Assert.That(boxes, Is.EqualTo(new[] { box }));
        Assert.That(moved, Is.Empty);
        Assert.That((box.Type, box.ArgInt(0, 0), box.ArgInt(1, 0), box.ArgLong(2, 0)), Is.EqualTo((0x27, 62000001, 7, 5000L)));
        Assert.That(tables.Common(UgcOxTexts.MoveConfirmKey), Is.Not.Empty, "the title text is in the data set");
        Assert.That(box.Title, Is.EqualTo(tables.Common(UgcOxTexts.MoveConfirmKey)));
        Assert.That(box.Msg, Is.EqualTo(UgcOxTexts.Rules(tables.Common(UgcOxTexts.RuleKey), rules)));

        // cancel: nothing
        box.Callback(1, box);
        Assert.That((moved.Count, notices.Count), Is.EqualTo((0, 0)));

        // OK below the fee: the fee lack notice, no move
        box.Callback(0, box);
        Assert.That(tables.Common(UgcOxTexts.EntryFeeLackKey), Is.Not.Empty, "the notice text is in the data set");
        Assert.That(notices, Is.EqualTo(new[] { tables.Common(UgcOxTexts.EntryFeeLackKey) }));
        Assert.That(moved, Is.Empty);

        // OK with the fee: the move
        mesos = 5000;
        box.Callback(0, box);
        Assert.That(moved, Is.EqualTo(new[] { (62000001, 7) }));
        Assert.That(notices, Has.Count.EqualTo(1));

        // no local player: the OK does nothing, the host does not move
        player = false;
        moved.Clear();
        box.Callback(0, box);
        Assert.That(Move(987654321L), Is.Null);
        Assert.That(moved, Is.Empty);
    }
}

using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The Design Lab console's own project row (Save, Load, Start, Stop, the project list with Load, Rename and Delete, the title that
/// follows the room's project, and the notice for each answer code), on the restored data and the GMS2 data: the movie loads, the
/// buttons are built from its own classes, and every click and reply is answered by the console.
/// </summary>
[DataFixture]
public class GameMakerProjectTests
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

    static IEnumerable<TestCaseData> Sets()
    {
        yield return DataSets.Name != "gms2" ? new TestCaseData("restore").SetName("Restore") : new TestCaseData("gms2").SetName("Gms2");
    }

    sealed class Rig
    {
        public readonly List<IOutPacket> Sent = new();
        public readonly List<string> Chat = new();
        public readonly List<string> Asked = new();
        public bool Answer = true;
        public GameMakerMainDialogController C;
        public UiHost H;

        public Rig(byte[] file = null)
        {
            C = new GameMakerMainDialogController
            {
                Send = p => { Sent.Add(p); return true; },
                SystemMessage = Chat.Add,
                ChooseFile = done => done(("/x/a.lua", "a.lua")),
                ReadFile = _ => file,
                Confirm = (q, answer) => { Asked.Add(q); answer(Answer); },
            };
            var (packs, src) = Data();
            var model = new UiModel(GameTables.Shared(packs, "en")) { HasLocalPlayer = true };
            var (rt, p) = src.Open(C.Movie, x => x.Budget = 40_000_000);
            p.StageW = 1280; p.StageH = 720;
            H = new UiHost(p, C, model);
            Assert.That(H.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
            for (int i = 0; i < 30; i++) p.Tick();
            Sent.Clear();
        }

        public object Part(string cls, string text = null, int nth = 0)
        {
            int seen = 0;
            for (int i = 0, n = Rt.ToInt32(H.Get(H.Entity, "numChildren")); i < n; i++)
            {
                var ch = H.Invoke(H.Entity, "getChildAt", (double)i) as AsDisplayObject;
                if (ch == null || ch.Class.Name != cls) continue;
                if (text != null && Rt.ToString(H.Get(ch, "label")) != text) continue;
                if (seen++ == nth) return ch;
            }
            return null;
        }

        public object Button(string label, int nth = 0) => Part("export_btn_type_a", label, nth);
        public IEnumerable<string> Texts()
        {
            for (int i = 0, n = Rt.ToInt32(H.Get(H.Entity, "numChildren")); i < n; i++)
                if (H.Invoke(H.Entity, "getChildAt", (double)i) is AsDisplayObject ch && ch.Class.Name == "export_label_title")
                    yield return Rt.ToString(H.Get(ch, "text"));
        }
        // The movie's buttons ignore a click that follows another too soon (on the player's clock, as a user's clicks are apart).
        public void Click(object b)
        {
            H.Player.Advance(1000, 3);
            H.Invoke(b, "dispatchEvent", H.RT.Construct(H.RT.GetClass("flash.events.MouseEvent"), new object[] { "click" }));
        }
        public bool Enabled(object b) => Rt.ToBoolean(H.Get(b, "enabled"));
        public string Title => Rt.ToString(H.Get(H.Child("m_labelTitle"), "text"));
        public void SetName(string t) => H.Set(Part("export_input_text_common", null, 1), "text", t);
    }

    static UgdProjectInfo Info(long id, string name, int cubes = 3) => new(id, name, cubes, 119, 1, 1_800_000_000);

    static UgdReply List(long held, bool running, params UgdProjectInfo[] ps) =>
        new(UgdSub.List, 0, ps, held, running, 0, 0);

    static UgdReply Answer(short sub, UgdCode code, long id = 0, bool running = false) =>
        new(sub, (byte)code, Array.Empty<UgdProjectInfo>(), 0, running, id, 1);

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void TheRowIsBuiltFromTheMoviesOwnParts(string set)
    {
        var rig = new Rig();
        var h = rig.H;
        foreach (var l in new[] { "Save", "Load", "Start", "Stop" })
            Assert.That(rig.Button(l), Is.Not.Null, l);
        Assert.That(rig.Part("export_input_text_common", null, 1), Is.Not.Null, "the name box");
        Assert.That(h.RT.Errors, Is.Empty);
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void TheHostsOpeningListRequestIsQuiet(string set)
    {
        var sent = new List<IOutPacket>();
        var c = new GameMakerMainDialogController { Send = p => { sent.Add(p); return true; } };
        var (packs, src) = Data();
        var model = new UiModel(GameTables.Shared(packs, "en")) { HasLocalPlayer = true };
        var (rt, pl) = src.Open(c.Movie, x => x.Budget = 40_000_000);
        var h = new UiHost(pl, c, model);
        Assert.That(h.Load(), Is.True);
        Assert.That(sent, Is.Empty, "the load itself sends nothing: the console's own tests count their packets");
        c.RequestList(quiet: true);
        Assert.That(sent.OfType<UgdListRequest>().Count(), Is.EqualTo(1));
        var chat = new List<string>();
        c.SystemMessage = chat.Add;
        c.OnReply(Answer(UgdSub.List, UgdCode.NotYourLab));
        Assert.That(chat, Is.Empty, "the answer to the host's opening list request shows no refusal");
        c.OnReply(Answer(UgdSub.List, UgdCode.NotYourLab));
        Assert.That(chat, Is.EqualTo(new[] { GameMakerText.For(Answer(UgdSub.List, UgdCode.NotYourLab)) }));
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void StartAndStopAreOffUntilTheRoomHoldsAProjectAndRuns(string set)
    {
        var rig = new Rig();
        // a state change builds the button again, so each check looks it up by its label
        bool StartOn() => rig.Enabled(rig.Button("Start")); bool StopOn() => rig.Enabled(rig.Button("Stop"));
        Assert.That(StartOn(), Is.False, "no project held");
        Assert.That(StopOn(), Is.False, "nothing running");
        rig.C.OnReply(List(7, false, Info(7, "Hall")));
        Assert.That(StartOn(), Is.True);
        Assert.That(StopOn(), Is.False);
        rig.C.OnReply(Answer(UgdSub.Start, UgdCode.Ok, running: true));
        Assert.That(StopOn(), Is.True);
        rig.C.OnReply(Answer(UgdSub.Stop, UgdCode.Ok));
        Assert.That(StopOn(), Is.False);
        rig.C.OnReply(List(0, false));
        Assert.That(StartOn(), Is.False, "the project was deleted");
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void TheTitleFollowsTheHeldProject(string set)
    {
        var rig = new Rig();
        Assert.That(rig.Title, Is.EqualTo("No Project"));
        rig.C.OnReply(List(7, false, Info(7, "Hall")));
        Assert.That(rig.Title, Is.EqualTo("Hall"));
        rig.C.OnReply(Answer(UgdSub.Start, UgdCode.Ok, running: true));
        Assert.That(rig.Title, Is.EqualTo("Hall (running)"));
        rig.C.OnReply(Answer(UgdSub.Stop, UgdCode.Ok));
        Assert.That(rig.Title, Is.EqualTo("Hall"));
        rig.C.OnReply(List(0, false, Info(7, "Hall")));
        Assert.That(rig.Title, Is.EqualTo("No Project"), "the room holds none");
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void SaveNeedsANameAtFirstAndSendsItWithTheScriptAfter(string set)
    {
        var rig = new Rig(file: "print(1)"u8.ToArray());
        rig.Click(rig.Button("Save"));
        Assert.That(rig.Sent, Is.Empty);
        Assert.That(rig.Chat, Is.EqualTo(new[] { GameMakerText.NameNeeded }));
        rig.SetName("Hall");
        rig.Click(rig.Button("Save"));
        var s = rig.Sent.OfType<UgdSaveRequest>().Single();
        Assert.That(s.Id, Is.EqualTo(0));
        Assert.That(s.Name, Is.EqualTo("Hall"));
        Assert.That(s.Script, Is.Null, "no file picked: the project's script stays");
        rig.C.OnCallback("OnOpen", Array.Empty<object>());
        rig.Sent.Clear();
        rig.Click(rig.Button("Save"));
        Assert.That(rig.Sent.OfType<UgdSaveRequest>().Single().Script, Is.EqualTo("print(1)"u8.ToArray()));
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void SaveOfAHeldProjectKeepsItsIdUnlessAnotherNameIsTyped(string set)
    {
        var rig = new Rig();
        rig.C.OnReply(List(7, false, Info(7, "Hall")));
        rig.Click(rig.Button("Save"));
        Assert.That(rig.Sent.OfType<UgdSaveRequest>().Single().Id, Is.EqualTo(7));
        rig.Sent.Clear();
        rig.SetName("Hall 2");
        rig.Click(rig.Button("Save"));
        var s = rig.Sent.OfType<UgdSaveRequest>().Single();
        Assert.That(s.Id, Is.EqualTo(0), "another name is another project");
        Assert.That(s.Name, Is.EqualTo("Hall 2"));
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void StartAsksFirstWhileHandCubesAreUnsaved(string set)
    {
        var rig = new Rig();
        rig.C.OnReply(List(7, false, Info(7, "Hall")));
        rig.Sent.Clear();
        rig.Click(rig.Button("Start"));
        Assert.That(rig.Asked, Is.Empty);
        Assert.That(rig.Sent.OfType<UgdStartRequest>().Count(), Is.EqualTo(1), "nothing unsaved: no question");
        rig.Sent.Clear();
        rig.C.CubesUnsaved = true;
        rig.Answer = false;
        rig.Click(rig.Button("Start"));
        Assert.That(rig.Asked, Is.EqualTo(new[] { GameMakerText.StartDropsCubes }));
        Assert.That(rig.Sent, Is.Empty, "Cancel");
        rig.Answer = true;
        rig.Click(rig.Button("Start"));
        Assert.That(rig.Sent.OfType<UgdStartRequest>().Count(), Is.EqualTo(1));
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void StopSendsStopAndLoadOpensTheList(string set)
    {
        var rig = new Rig();
        rig.C.OnReply(List(7, true, Info(7, "Hall")));
        rig.Click(rig.Button("Stop"));
        Assert.That(rig.Sent.OfType<UgdStopRequest>().Count(), Is.EqualTo(1));
        rig.Sent.Clear();
        double h0 = ((AsDisplayObject)rig.H.Entity).GetBounds(null).H;
        rig.Click(rig.Button("Load"));
        Assert.That(rig.C.ListOpen, Is.True);
        Assert.That(rig.Sent.OfType<UgdListRequest>().Count(), Is.EqualTo(1));
        rig.C.OnReply(List(7, false, Info(7, "Hall"), Info(8, "Cave")));
        Assert.That(((AsDisplayObject)rig.H.Entity).GetBounds(null).H, Is.GreaterThan(h0), "the frame grows for the rows");
        rig.Click(rig.Button("Load"));
        Assert.That(rig.C.ListOpen, Is.False);
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void TheListRowsLoadRenameAndDeleteTheirProject(string set)
    {
        var rig = new Rig();
        rig.C.OnReply(List(7, false, Info(7, "Hall"), Info(8, "Cave")));
        rig.Click(rig.Button("Load"));   // open
        rig.C.OnReply(List(7, false, Info(7, "Hall"), Info(8, "Cave")));
        rig.Sent.Clear();
        // second project's row: the second Load / Rename / Delete button of the list
        rig.Click(rig.Button("Load", 2));
        Assert.That(rig.Sent.OfType<UgdLoadRequest>().Single().Id, Is.EqualTo(8));
        rig.Sent.Clear();
        rig.Click(rig.Button("Rename", 1));
        Assert.That(rig.Sent, Is.Empty);
        Assert.That(rig.Chat.Last(), Is.EqualTo(GameMakerText.NameNeeded));
        rig.SetName("Deep Cave");
        rig.Click(rig.Button("Rename", 1));
        var r = rig.Sent.OfType<UgdRenameRequest>().Single();
        Assert.That((r.Id, r.Name), Is.EqualTo((8L, "Deep Cave")));
        rig.Sent.Clear();
        rig.Answer = false;
        rig.Click(rig.Button("Delete", 0));
        Assert.That(rig.Asked.Last(), Is.EqualTo(GameMakerText.DeleteAsk));
        Assert.That(rig.Sent, Is.Empty);
        rig.Answer = true;
        rig.Click(rig.Button("Delete", 0));
        Assert.That(rig.Sent.OfType<UgdDeleteRequest>().Single().Id, Is.EqualTo(7));
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void LoadAsksFirstWhileHandCubesAreUnsaved(string set)
    {
        var rig = new Rig();
        rig.C.OnReply(List(0, false, Info(8, "Cave")));
        rig.Click(rig.Button("Load"));
        rig.C.OnReply(List(0, false, Info(8, "Cave")));
        rig.Sent.Clear();
        rig.C.CubesUnsaved = true; rig.Answer = false;
        rig.Click(rig.Button("Load", 1));
        Assert.That(rig.Asked, Is.EqualTo(new[] { GameMakerText.LoadDropsCubes }));
        Assert.That(rig.Sent, Is.Empty);
        rig.Answer = true;
        rig.Click(rig.Button("Load", 1));
        Assert.That(rig.Sent.OfType<UgdLoadRequest>().Single().Id, Is.EqualTo(8));
    }

    static IEnumerable<TestCaseData> Codes() =>
        Enum.GetValues<UgdCode>().Where(c => c != UgdCode.Ok).Select(c => new TestCaseData(c).SetName("Code" + c));

    [TestCaseSource(nameof(Codes))]
    [GameData]
    public void EveryRefusalShowsItsOwnNoticeForEverySub(UgdCode code)
    {
        var seen = new HashSet<string>();
        foreach (short sub in new[] { UgdSub.Save, UgdSub.Load, UgdSub.Start, UgdSub.Stop, UgdSub.Rename, UgdSub.Delete, UgdSub.Publish })
        {
            var rig = new Rig();
            rig.C.OnReply(Answer(sub, code));
            Assert.That(rig.Chat, Has.Count.EqualTo(1), $"sub {sub:x}");
            Assert.That(rig.Chat[0], Is.Not.Empty);
            Assert.That(rig.Chat[0], Is.Not.EqualTo(GameMakerText.Unknown((byte)code)), $"{code} has its own notice, not the fallback");
            Assert.That(rig.Chat[0].All(ch => ch < 0x80), Is.True, "plain English text");
            seen.Add(rig.Chat[0]);
        }
        Assert.That(seen, Has.Count.EqualTo(1), "one text per code");
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void NoTwoCodesShareANoticeAndAnUnknownCodeStillSaysSomething(string set)
    {
        var texts = Enum.GetValues<UgdCode>().Where(c => c != UgdCode.Ok).Select(c => GameMakerText.For(Answer(UgdSub.Save, c))).ToList();
        Assert.That(texts.Distinct().Count(), Is.EqualTo(texts.Count));
        Assert.That(GameMakerText.For(Answer(UgdSub.Save, (UgdCode)99)), Does.Contain("99"));
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void OkAnswersAddNoNoticeWhereTheServerSendsItsOwnAndStartKeepsOurs(string set)
    {
        // the server's own notice (with the details) comes for these; a second line from the client would double it
        foreach (short sub in new[] { UgdSub.Save, UgdSub.Load, UgdSub.Stop, UgdSub.Rename, UgdSub.Delete })
        {
            var rig = new Rig();
            rig.C.OnReply(Answer(sub, UgdCode.Ok, 7));
            Assert.That(rig.Chat, Is.Empty, $"sub {sub:x}");
        }
        // a start has no server notice, so ours says it ran
        var start = new Rig();
        start.C.OnReply(Answer(UgdSub.Start, UgdCode.Ok, 7, running: true));
        Assert.That(start.Chat, Is.EqualTo(new[] { "Script started." }));
        start.Chat.Clear();
        start.C.OnReply(List(0, false));
        Assert.That(start.Chat, Is.Empty, "a list only refreshes the rows");
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void RefusalsStillShowOurTextEvenThoughTheServerAddsItsOwn(string set)
    {
        foreach (short sub in new[] { UgdSub.Save, UgdSub.Load, UgdSub.Start, UgdSub.Stop, UgdSub.Rename, UgdSub.Delete })
        {
            var rig = new Rig();
            rig.C.OnReply(Answer(sub, UgdCode.Full));
            Assert.That(rig.Chat, Is.EqualTo(new[] { GameMakerText.For(Answer(sub, UgdCode.Full)) }), $"sub {sub:x}");
        }
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void AStartTheServerAnsweredHasDroppedTheHandCubesSoNothingIsUnsavedAnyMore(string set)
    {
        var rig = new Rig();
        rig.C.OnReply(List(7, false, Info(7, "Hall")));
        rig.C.CubesUnsaved = true;
        rig.C.OnReply(Answer(UgdSub.Start, UgdCode.Ok, 7, running: true));
        Assert.That(rig.C.CubesUnsaved, Is.False, "the room was reset to the saved project");
        rig.Asked.Clear(); rig.Sent.Clear();
        rig.C.OnReply(Answer(UgdSub.Stop, UgdCode.Ok, 7, running: false));
        rig.Click(rig.Button("Start"));
        Assert.That(rig.Asked, Is.Empty, "no second question");
        Assert.That(rig.Sent.OfType<UgdStartRequest>().Count(), Is.EqualTo(1));
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void SavingKeepsARunningScriptRunningAndLoadingStopsIt(string set)
    {
        var rig = new Rig();
        rig.C.OnReply(List(7, true, Info(7, "Hall")));
        Assert.That(rig.C.Running, Is.True);
        rig.C.OnReply(Answer(UgdSub.Save, UgdCode.Ok, 7));
        Assert.That(rig.C.Running, Is.True, "the room's save does not stop the script");
        Assert.That(rig.Enabled(rig.Button("Stop")), Is.True);
        rig.C.OnReply(Answer(UgdSub.Load, UgdCode.Ok, 7));
        Assert.That(rig.C.Running, Is.False, "a load does");
        Assert.That(rig.Enabled(rig.Button("Stop")), Is.False);
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void SaveAndLoadAnswersRefreshTheListAndClearTheUnsavedFlag(string set)
    {
        var rig = new Rig();
        rig.C.CubesUnsaved = true;
        rig.Sent.Clear();
        rig.C.OnReply(Answer(UgdSub.Load, UgdCode.Ok, 8));
        Assert.That(rig.C.CubesUnsaved, Is.False);
        Assert.That(rig.C.HeldId, Is.EqualTo(8));
        Assert.That(rig.Sent.OfType<UgdListRequest>().Count(), Is.EqualTo(1));
        rig.C.CubesUnsaved = true;
        rig.C.OnReply(Answer(UgdSub.Save, UgdCode.Ok, 8));
        Assert.That(rig.C.CubesUnsaved, Is.False);
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void TheOpenListGrowsUpwardAndNeverCoversTheQuestGuideOrReachesTheMinimap(string set)
    {
        var rig = new Rig();
        rig.C.Layout(1280, 720);
        var shut = ((AsDisplayObject)rig.H.Entity).GetBounds(null);
        Assert.That(shut.X + shut.W, Is.EqualTo(1280 - 5).Within(1.5));
        Assert.That(shut.Y + shut.H, Is.EqualTo(QuestGuideController.TopOffset - 5).Within(1.5), "the shut console ends 5 above the quest guide");
        var five = new[] { Info(7, "Hall"), Info(8, "Cave"), Info(9, "Bay"), Info(10, "Dock"), Info(11, "Mill") };
        for (int n = 0; n <= five.Length; n++)
        {
            var r = new Rig();
            r.C.Layout(1280, 720);
            r.C.OnReply(List(7, false, five.Take(n).ToArray()));
            r.Click(r.Button("Load"));
            r.C.Layout(1280, 720);
            var open = ((AsDisplayObject)r.H.Entity).GetBounds(null);
            Assert.That(open.X + open.W, Is.EqualTo(1280 - 5).Within(1.5), $"{n} projects");
            Assert.That(open.Y + open.H, Is.EqualTo(QuestGuideController.TopOffset - 5).Within(1.5), $"{n} projects: the bottom stays above the quest guide");
            Assert.That(open.Y, Is.GreaterThanOrEqualTo(GameMakerMainDialogController.MinTop - 1.5), $"{n} projects: under the minimap's bar");
            if (n > 0) Assert.That(open.H, Is.GreaterThan(shut.H + 20), $"{n} projects: rows more");
            Assert.That(r.H.RT.Errors, Is.Empty);
        }
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void MoreProjectsThanFitGetAPagerThatReachesEveryOne(string set)
    {
        var rig = new Rig();
        rig.C.OnReply(List(7, false, Info(7, "Hall"), Info(8, "Cave"), Info(9, "Bay"), Info(10, "Dock"), Info(11, "Mill")));
        rig.Click(rig.Button("Load"));
        Assert.That(rig.Button("Next"), Is.Not.Null);
        Assert.That(rig.Button("Prev"), Is.Null, "the first page has nothing before it");
        Assert.That(rig.Button("Delete", 1), Is.Not.Null);
        Assert.That(rig.Button("Delete", 2), Is.Null, "the page holds 2 rows");
        rig.Click(rig.Button("Next"));
        rig.Click(rig.Button("Next"));
        Assert.That(rig.Button("Next"), Is.Null, "the last page has nothing after it");
        Assert.That(rig.Button("Prev"), Is.Not.Null);
        Assert.That(rig.Button("Delete", 1), Is.Null, "the last page holds the fifth project alone");
        rig.Sent.Clear();
        rig.Click(rig.Button("Load", 1));
        Assert.That(rig.Sent.OfType<UgdLoadRequest>().Single().Id, Is.EqualTo(11), "the only row of page 3 is the 5th project");
        rig.Click(rig.Button("Prev"));
        rig.Sent.Clear();
        rig.Click(rig.Button("Load", 1));
        Assert.That(rig.Sent.OfType<UgdLoadRequest>().Single().Id, Is.EqualTo(9), "the first row of page 2 is the 3rd project");
        Assert.That(GameMakerMainDialogController.RowsPerPage(3), Is.EqualTo(3), "three fit without a pager");
        Assert.That(GameMakerMainDialogController.RowsPerPage(4), Is.EqualTo(2), "four do not");
    }

    /// <summary>The console opens only for the room the server marks as a lab (instance type 5, or the lab id with no type given): a
    /// server that has no lab (the upstream one) never sends either, and an ordinary field of the data set does not open it.</summary>
    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void TheConsoleStaysShutOnTheOrdinaryFieldsOfTheDataSet(string set)
    {
        var (packs, _) = Data();
        foreach (int id in new[] { 2000001, 2000062, 2000064, 2000023 })
        {
            Assert.That(Ms2.Formats.World.DesignLabField.IsDesignLab(id, null), Is.False, id.ToString());
            Assert.That(GameMakerEntry.Decide(id, 0, true, false), Is.False, id.ToString());
            Assert.That(GameMakerEntry.Decide(id, null, true, false), Is.False, id.ToString());
            if (Ms2.Formats.World.FieldData.FindById(packs, id) is { } fd)
                Assert.That(HomeMenuEntry.AllowsInteriorBuild(fd.Id, fd.MapType), Is.EqualTo(fd.MapType == 3), $"{id}: only homes build");
        }
        if (Ms2.Formats.World.FieldData.FindById(packs, Ms2.Formats.World.DesignLabField.MapId) is { } lab)
        {
            Assert.That(HomeMenuEntry.AllowsInteriorBuild(lab.Id, lab.MapType), Is.EqualTo(lab.MapType == 3), "the lab builds when its data says map type 3");
            Assert.That(HomeMenuEntry.EntryMapType(lab.Id, lab.MapType), Is.EqualTo(0), "and opens no home menu");
        }
    }

    // ---- publish from the console, Script and Browse ----

    /// <summary>Opens the list, answers it with the projects and clicks the Publish of the nth one.</summary>
    static Rig Publishing(int nth = 0)
    {
        var rig = new Rig();
        rig.Click(rig.Button("Load"));
        rig.C.OnReply(List(7, false, Info(7, "Hall"), Info(8, "Cave")));
        rig.Sent.Clear();
        rig.Click(rig.Button(GameMakerText.Publish, nth));
        return rig;
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void ScriptAndBrowseOpenTheirDialogs(string set)
    {
        var rig = new Rig();
        int editor = 0, browse = 0;
        rig.C.OpenEditor = () => editor++;
        rig.C.OpenBrowse = () => browse++;
        rig.Click(rig.Button(GameMakerText.Editor));
        rig.Click(rig.Button(GameMakerText.Browse));
        Assert.That((editor, browse), Is.EqualTo((1, 1)));
        Assert.That(rig.Sent, Is.Empty, "opening a dialog sends nothing by itself");
        Assert.That(rig.H.RT.Errors, Is.Empty);
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void EachListedProjectHasPublishWhichOpensTheDescriptionBox(string set)
    {
        var rig = Publishing(1);
        Assert.That(rig.C.Publishing?.Id, Is.EqualTo(8), "the second row's Publish");
        Assert.That(rig.Sent, Is.Empty, "the box opens first; nothing is sent yet");
        var box = rig.Part("export_input_text_common", null, 2);
        Assert.That(box, Is.Not.Null, "the description box, of the movie's own input class");
        Assert.That(Rt.ToInt32(rig.H.Get(box, "maxChars")), Is.EqualTo(GameMakerText.MaxDescription));
        Assert.That(rig.Button(GameMakerText.Load, 1), Is.Null, "the box takes the list's place");
        Assert.That(rig.Button(GameMakerText.Cancel), Is.Not.Null);
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void PublishSendsTheTrimmedDescriptionAndAnOkClosesTheBox(string set)
    {
        var rig = Publishing(1);
        Assert.That(rig.C.TypeDescriptionScripted("  A short maze.  "), Is.True);
        rig.Click(rig.Button(GameMakerText.Publish));
        var sent = rig.Sent.OfType<UgdPublishRequest>().Single();
        Assert.That((sent.ProjectId, sent.Description), Is.EqualTo((8L, "A short maze.")));
        rig.C.OnReply(Answer(UgdSub.Publish, UgdCode.Ok, 31));
        Assert.That(rig.Chat, Is.Empty, "the server's own line names the entry");
        Assert.That(rig.C.Publishing, Is.Null);
        Assert.That(rig.Button(GameMakerText.Load, 2), Is.Not.Null, "the list is back");
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void AnEmptyOr200CharacterDescriptionIsSent(string set)
    {
        foreach (var text in new[] { "", new string('a', GameMakerText.MaxDescription) })
        {
            var rig = Publishing();
            rig.C.TypeDescriptionScripted(text);
            rig.Click(rig.Button(GameMakerText.Publish));
            Assert.That(rig.Sent.OfType<UgdPublishRequest>().Single().Description, Is.EqualTo(text));
        }
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void ALongOrMultiLineDescriptionIsNeverSent(string set)
    {
        foreach (var text in new[] { new string('a', GameMakerText.MaxDescription + 1), "two\nlines", "tab\there" })
        {
            var rig = Publishing();
            rig.C.TypeDescriptionScripted(text);
            rig.Click(rig.Button(GameMakerText.Publish));
            Assert.That(rig.Sent, Is.Empty, text.Length.ToString());
            Assert.That(rig.Chat, Is.EqualTo(new[] { GameMakerText.DescriptionRule }));
            Assert.That(rig.C.Publishing, Is.Not.Null, "the box stays open to fix the text");
        }
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void ARefusedPublishKeepsTheBoxAndCancelClosesIt(string set)
    {
        var rig = Publishing();
        rig.C.TypeDescriptionScripted("Maze");
        rig.Click(rig.Button(GameMakerText.Publish));
        rig.C.OnReply(Answer(UgdSub.Publish, UgdCode.TooOften));
        Assert.That(rig.Chat, Is.EqualTo(new[] { GameMakerText.For(Answer(UgdSub.Publish, UgdCode.TooOften)) }));
        Assert.That(rig.C.Publishing, Is.Not.Null);
        rig.C.OnReply(List(7, false, Info(7, "Hall"), Info(8, "Cave")));
        Assert.That(Rt.ToString(rig.H.Get(rig.Part("export_input_text_common", null, 2), "text")), Is.EqualTo("Maze"),
            "a list answer redraws the box with the typed text");
        rig.Click(rig.Button(GameMakerText.Cancel));
        Assert.That(rig.C.Publishing, Is.Null);
        Assert.That(rig.Sent.OfType<UgdPublishRequest>().Count(), Is.EqualTo(1));
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void APlayedPublishedProjectNamesTheTitleAndStartRunsIt(string set)
    {
        var rig = new Rig();
        rig.C.OnReply(List(7, false, Info(7, "Hall")));
        rig.C.OnPlayed("Maze Run");
        Assert.That(rig.Sent.OfType<UgdListRequest>().Count(), Is.EqualTo(1), "the list brings the held id");
        rig.C.OnReply(List(0, false, Info(7, "Hall")));   // the room holds the entry's copy, which has no project id
        Assert.That(rig.Title, Is.EqualTo("Maze Run"));
        Assert.That(rig.C.HeldId, Is.EqualTo(0));
        Assert.That(rig.C.HoldsProject, Is.True);
        rig.Sent.Clear();
        rig.Click(rig.Button("Start"));
        Assert.That(rig.Sent.OfType<UgdStartRequest>().Count(), Is.EqualTo(1));
        rig.C.OnReply(Answer(UgdSub.Start, UgdCode.Ok, running: true));
        Assert.That(rig.Title, Is.EqualTo("Maze Run (running)"));
        rig.C.OnReply(List(0, true, Info(7, "Hall")));
        Assert.That(rig.C.Running, Is.True, "a list keeps the played entry's run");
        // loading an own project ends the play: an empty list then holds nothing
        rig.C.OnReply(Answer(UgdSub.Load, UgdCode.Ok, 7));
        rig.C.OnReply(List(0, false, Info(7, "Hall")));
        Assert.That(rig.C.HoldsProject, Is.False);
        rig.Sent.Clear();
        rig.Click(rig.Button("Start"));
        Assert.That(rig.Sent.OfType<UgdStartRequest>(), Is.Empty);
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void APlayedEntryDropsTheOldHeldProjectBeforeTheListReply(string set)
    {
        var rig = new Rig();
        rig.C.OnReply(List(7, false, Info(7, "Hall")));
        rig.Click(rig.Button("Load"));   // the list shows project 7 as held
        rig.C.OnReply(List(7, false, Info(7, "Hall")));
        Assert.That(rig.Texts().Count(t => t.StartsWith("> ")), Is.EqualTo(1));
        rig.C.OnPlayed("Maze Run");      // no list reply yet
        Assert.That(rig.C.HeldId, Is.EqualTo(0), "the room no longer holds project 7");
        Assert.That(rig.C.HoldsProject, Is.True);
        Assert.That(rig.Texts().Any(t => t.StartsWith("> ")), Is.False, "no row is marked held");
        rig.Sent.Clear();
        Assert.That(rig.C.SaveScript("a=1"u8.ToArray()), Is.False);
        Assert.That(rig.Sent.OfType<UgdSaveRequest>(), Is.Empty, "a save never lands in the old project");
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void TheEditorsSaveGoesIntoTheHeldProjectAndNeedsOne(string set)
    {
        var rig = new Rig();
        Assert.That(rig.C.SaveScript("print(1)"u8.ToArray()), Is.False);
        Assert.That(rig.Chat, Is.EqualTo(new[] { GameMakerText.EditorNeedsProject }));
        Assert.That(rig.Sent.OfType<UgdSaveRequest>(), Is.Empty);
        rig.C.OnReply(List(7, false, Info(7, "Hall")));
        Assert.That(rig.C.HeldName, Is.EqualTo("Hall"));
        Assert.That(rig.C.SaveScript("print(2)"u8.ToArray()), Is.True);
        var s = rig.Sent.OfType<UgdSaveRequest>().Single();
        Assert.That((s.Id, s.Name, s.Script), Is.EqualTo((7L, "Hall", "print(2)"u8.ToArray())));
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void TheEditorsRunGoesThroughTheScriptPathAndNoScriptOverTheCapIsSent(string set)
    {
        var rig = new Rig();
        rig.C.OnReply(List(7, false, Info(7, "Hall")));
        rig.Sent.Clear();
        Assert.That(rig.C.RunScript("a=1"u8.ToArray()), Is.True);
        Assert.That(rig.Sent.OfType<UgdScriptRequest>().Single().Script, Is.EqualTo("a=1"u8.ToArray()));
        var big = new byte[GameMakerMainDialogController.MaxScriptBytes + 1];
        Array.Fill(big, (byte)'a');
        Assert.That(rig.C.RunScript(big), Is.False);
        Assert.That(rig.C.SaveScript(big), Is.False);
        Assert.That(rig.Sent.Count, Is.EqualTo(1));
        Assert.That(rig.Chat, Is.EqualTo(new[] { GameMakerMainDialogController.TooLongText, GameMakerMainDialogController.TooLongText }));
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void AnUnreadableAnswerSaysSo(string set)
    {
        var rig = new Rig();
        rig.C.OnReply(new UgdReply(UgdSub.Publish, 0, Array.Empty<UgdProjectInfo>(), 0, false, 0, 0) { Malformed = true });
        Assert.That(rig.Chat, Is.EqualTo(new[] { GameMakerText.Unreadable }));
    }

    // ---- a picked file belongs to one save of one project ----

    static byte[] LastScript(Rig rig) => rig.Sent.OfType<UgdSaveRequest>().Last().Script;

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void APickedFileGoesWithOneSaveOnly(string set)
    {
        var rig = new Rig(file: "a()"u8.ToArray());
        rig.C.OnReply(List(7, false, Info(7, "Hall")));
        rig.C.OnCallback("OnOpen", Array.Empty<object>());
        rig.Click(rig.Button("Save"));
        Assert.That(LastScript(rig), Is.EqualTo("a()"u8.ToArray()));
        rig.C.OnReply(Answer(UgdSub.Save, UgdCode.Ok, 7));
        rig.Click(rig.Button("Save"));
        Assert.That(LastScript(rig), Is.Null, "the project keeps the script it has");
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void AScriptSavedInTheEditorIsNotReplacedByTheOlderFile(string set)
    {
        var rig = new Rig(file: "a()"u8.ToArray());
        rig.C.OnReply(List(7, false, Info(7, "Hall")));
        rig.C.OnCallback("OnOpen", Array.Empty<object>());
        Assert.That(rig.C.SaveScript("b()"u8.ToArray()), Is.True);
        rig.C.OnReply(Answer(UgdSub.Save, UgdCode.Ok, 7));
        rig.Click(rig.Button("Save"));
        Assert.That(LastScript(rig), Is.Null);
    }

    /// <summary>Every way another project (or the saved one again) comes into the room forgets the picked file.</summary>
    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void APickedFileIsForgottenOnEveryWayOut(string set)
    {
        var ways = new (string Name, Action<Rig> Go)[]
        {
            ("load", r => r.C.OnReply(Answer(UgdSub.Load, UgdCode.Ok, 8))),
            ("load of the same project", r => r.C.OnReply(Answer(UgdSub.Load, UgdCode.Ok, 7))),
            ("delete", r => { r.C.OnReply(Answer(UgdSub.Delete, UgdCode.Ok, 7)); r.SetName("New"); }),
            ("another held project", r => r.C.OnReply(List(8, false, Info(7, "Hall"), Info(8, "Cave")))),
            ("a published project's play", r => { r.C.OnPlayed("Maze Run"); r.SetName("New"); }),
            ("a play of several lines", r => r.C.RunScript("x=1\ny=2"u8.ToArray())),
        };
        foreach (var (name, go) in ways)
        {
            var rig = new Rig(file: "a()"u8.ToArray());
            rig.C.OnReply(List(7, false, Info(7, "Hall"), Info(8, "Cave")));
            rig.C.OnCallback("OnOpen", Array.Empty<object>());
            go(rig);
            rig.Sent.Clear();
            rig.Click(rig.Button("Save"));
            Assert.That(rig.Sent.OfType<UgdSaveRequest>().Count(), Is.EqualTo(1), name);
            Assert.That(LastScript(rig), Is.Null, name);
        }
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void ASaveAsANewProjectForgetsTheFileButNotOnePickedSince(string set)
    {
        var rig = new Rig(file: "a()"u8.ToArray());
        rig.C.OnCallback("OnOpen", Array.Empty<object>());
        rig.SetName("Hall");
        rig.Click(rig.Button("Save"));
        rig.C.OnReply(Answer(UgdSub.Save, UgdCode.Ok, 7));
        rig.Click(rig.Button("Save"));
        Assert.That(LastScript(rig), Is.Null);

        rig = new Rig(file: "a()"u8.ToArray());
        rig.SetName("Hall");
        rig.Click(rig.Button("Save"));
        rig.C.OnCallback("OnOpen", Array.Empty<object>());   // picked before the answer
        rig.C.OnReply(Answer(UgdSub.Save, UgdCode.Ok, 7));
        rig.Click(rig.Button("Save"));
        Assert.That(LastScript(rig), Is.EqualTo("a()"u8.ToArray()));
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void ARefusedSaveKeepsItsFileForTheNextOne(string set)
    {
        var rig = new Rig(file: "a()"u8.ToArray());
        rig.C.OnReply(List(7, false, Info(7, "Hall")));
        rig.C.OnCallback("OnOpen", Array.Empty<object>());
        rig.Click(rig.Button("Save"));
        rig.C.OnReply(Answer(UgdSub.Save, UgdCode.TooOften));
        rig.Click(rig.Button("Save"));
        Assert.That(LastScript(rig), Is.EqualTo("a()"u8.ToArray()));
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void AnEmptyFileAsksBeforeItRemovesTheStoredScript(string set)
    {
        var rig = new Rig(file: Array.Empty<byte>()) { Answer = false };
        rig.C.OnReply(List(7, false, Info(7, "Hall")));
        rig.C.OnCallback("OnOpen", Array.Empty<object>());
        rig.Click(rig.Button("Save"));
        Assert.That(rig.Asked, Is.EqualTo(new[] { GameMakerText.EraseAsk }));
        Assert.That(rig.Sent.OfType<UgdSaveRequest>(), Is.Empty);
        rig.Answer = true;
        rig.Click(rig.Button("Save"));
        Assert.That(LastScript(rig), Is.Empty.And.Not.Null);
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void LoadingTheHeldProjectAgainAsksOverUnsavedScriptText(string set)
    {
        var rig = new Rig { Answer = false };
        rig.C.OnReply(List(7, false, Info(7, "Hall") with { ScriptBytes = 0 }));
        rig.C.Scripts.Type("a()");
        rig.Click(rig.Button("Load"));
        rig.C.OnReply(List(7, false, Info(7, "Hall") with { ScriptBytes = 0 }));
        rig.Click(rig.Button("Load", 1));
        Assert.That(rig.Asked, Is.EqualTo(new[] { GameMakerText.LoadDropsText }));
        Assert.That(rig.Sent.OfType<UgdLoadRequest>(), Is.Empty);
        rig.C.CubesUnsaved = true;
        rig.Answer = true;
        rig.Click(rig.Button("Load", 1));
        Assert.That(rig.Asked.Last(), Is.EqualTo(GameMakerText.LoadDropsBoth));
        Assert.That(rig.Sent.OfType<UgdLoadRequest>().Single().Id, Is.EqualTo(7));
        rig.C.OnReply(Answer(UgdSub.Load, UgdCode.Ok, 7));
        Assert.That(rig.C.Scripts.Text, Is.Empty);
    }

    /// <summary>The server may hold the other project already while the box still names this one: a save then would put it into this one.</summary>
    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void NoSaveGoesOutBetweenALoadAndItsAnswer(string set)
    {
        var rig = new Rig();
        rig.C.OnReply(List(7, false, Info(7, "Hall"), Info(8, "Cave")));
        rig.Click(rig.Button("Load"));
        rig.C.OnReply(List(7, false, Info(7, "Hall"), Info(8, "Cave")));
        rig.Click(rig.Button("Load", 2));
        Assert.That(rig.Sent.OfType<UgdLoadRequest>().Single().Id, Is.EqualTo(8));
        rig.Click(rig.Button("Save"));
        Assert.That(rig.C.SaveScript(System.Text.Encoding.UTF8.GetBytes("a()")), Is.False);
        Assert.That(rig.Sent.OfType<UgdSaveRequest>(), Is.Empty);
        Assert.That(rig.Chat.TakeLast(2), Is.All.EqualTo(GameMakerText.StillLoading));
        rig.C.OnReply(Answer(UgdSub.Load, UgdCode.NotFound, 8));
        rig.Click(rig.Button("Save"));
        Assert.That(rig.Sent.OfType<UgdSaveRequest>().Single().Id, Is.EqualTo(7), "a refused load gives the save back");
    }

    /// <summary>The chat command loads a project and the server sends no project answer: the console asks for the list, so the next
    /// save names the project the room holds. A line of ordinary chat asks nothing.</summary>
    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void AProjectLoadedByChatCommandIsTheOneTheNextSaveNames(string set)
    {
        var rig = new Rig();
        rig.C.OnReply(List(7, false, Info(7, "Hall"), Info(9, "Cave")));
        rig.Sent.Clear();
        rig.C.ChatSent("hello /designlab load 9");
        rig.C.ChatSent("/designlabs");
        Assert.That(rig.Sent, Is.Empty);
        rig.C.ChatSent("/designlab load 9");
        Assert.That(rig.Sent.OfType<UgdListRequest>().Count(), Is.EqualTo(1));
        rig.C.OnReply(List(9, false, Info(7, "Hall"), Info(9, "Cave")));
        rig.Sent.Clear();
        rig.Click(rig.Button("Save"));
        Assert.That(rig.Sent.OfType<UgdSaveRequest>().Single().Id, Is.EqualTo(9));
        Assert.That(rig.Chat, Is.Empty);
    }

    /// <summary>The server answers a field's cube edits and saves in the order they came, and the host marks the cubes unsaved at the
    /// cube's own answer: one placed between a Save and its answer is answered after it and stays unsaved.</summary>
    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void ACubeAnsweredAfterTheSavesAnswerIsUnsaved(string set)
    {
        var rig = new Rig { Answer = false };
        rig.C.OnReply(List(7, false, Info(7, "Hall")));
        rig.Click(rig.Button("Save"));
        rig.C.OnReply(Answer(UgdSub.Save, UgdCode.Ok, 7));
        rig.C.CubesUnsaved = true;
        rig.C.OnReply(List(7, false, Info(7, "Hall")));   // the console's own list after the save
        rig.Click(rig.Button("Start"));
        Assert.That(rig.Asked, Is.EqualTo(new[] { GameMakerText.StartDropsCubes }));
    }
}

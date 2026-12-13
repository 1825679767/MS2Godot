using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The bingo event window (uibingoeventdialog, UIBingoEventDialog 0x4f83, uibingoeventdialog.cpp): <see cref="BingoBoard"/> (the shuffled board, the
/// twelve lines, the request senders) and the movie of <see cref="BingoEventDialogController"/> on the restored data (MS2_DATA) and the GMS2 data
/// (MS2_GMS2_DATA). Neither data set has a bingo event row, so the event is injected. The board and the controller are new, so these do not
/// compile on the old code.
/// </summary>
[DataFixture]
public class BingoEventTests
{
    const long Day = 86_400;
    const int Free = 30000001, Cash = 30000002;

    static GuildStorageItem Item(int id, int rank, int count) => new(id, rank, count, false, false, false, false);

    static BingoEvent Event()
    {
        var rewards = new List<IReadOnlyList<GuildStorageItem>>();
        for (int i = 0; i < BingoBoard.RewardCount; i++)
            rewards.Add(i % 2 == 0 ? new[] { Item(20300001 + i, 1, 3) } : new[] { Item(20300001 + i, 1, 1), Item(20300050, 1, 2) });
        return new BingoEvent(31, rewards, Free, Cash);
    }

    sealed class Rig
    {
        public BingoEvent Held;
        public long Now = 1_700_000_000;
        public int FreeCount = 5, CashCount = 2;
        public BingoBoard Board;
        public List<IOutPacket> Sent = new();
        public List<MessageBoxData> Boxes = new();
        public List<string> Notices = new();
        public int Closed;
        public Rig(BingoEvent e = null)
        {
            Held = e;
            Board = new BingoBoard
            {
                Event = () => Held, ServerNow = () => Now, Send = Sent.Add,
                ItemCount = (id, _) => id == Free ? FreeCount : id == Cash ? CashCount : 0,
            };
        }
        public BingoEventDialogController Controller()
        {
            var c = new BingoEventDialogController(Board);
            c.ShowBox = Boxes.Add;
            c.CloseBox = () => Closed++;
            c.SystemNotice = Notices.Add;
            return c;
        }
    }

    // ---- the board ----

    [Test]
    public void TheBoardIsOneToTwentyFiveShuffledByTheStageAndTheSameStageGivesTheSameBoard()
    {
        var a = BingoBoard.MakeBoard(1234);
        Assert.That(a.OrderBy(x => x), Is.EqualTo(Enumerable.Range(1, 25)));
        Assert.That(BingoBoard.MakeBoard(1234), Is.EqualTo(a));
        Assert.That(BingoBoard.MakeBoard(99), Is.Not.EqualTo(a), "another stage, another order");
    }

    [Test]
    public void TheTwelveLinesAreTheRowsColumnsAndDiagonals()
    {
        Assert.That(BingoBoard.LineCells(0), Is.EqualTo(new[] { 0, 5, 10, 15, 20 }));
        Assert.That(BingoBoard.LineCells(4), Is.EqualTo(new[] { 4, 9, 14, 19, 24 }));
        Assert.That(BingoBoard.LineCells(5), Is.EqualTo(new[] { 0, 1, 2, 3, 4 }));
        Assert.That(BingoBoard.LineCells(9), Is.EqualTo(new[] { 20, 21, 22, 23, 24 }));
        Assert.That(BingoBoard.LineCells(10), Is.EqualTo(new[] { 0, 6, 12, 18, 24 }));
        Assert.That(BingoBoard.LineCells(11), Is.EqualTo(new[] { 4, 8, 12, 16, 20 }));
    }

    [Test]
    public void ALineIsDoneWhenItsFiveNumbersAreChecked()
    {
        var board = BingoBoard.MakeBoard(7);
        var row = BingoBoard.LineCells(5).Select(c => board[c]).ToList();
        var done = BingoBoard.CalcLines(board, row);
        Assert.That(done.Count(d => d), Is.EqualTo(1));
        Assert.That(done[5], Is.True);
        Assert.That(BingoBoard.CountLines(7, row), Is.EqualTo(1));
        Assert.That(BingoBoard.CountLines(7, Array.Empty<int>()), Is.EqualTo(0));
        Assert.That(BingoBoard.CountLines(7, board), Is.EqualTo(12), "every number checked");
        row.RemoveAt(2);
        Assert.That(BingoBoard.CountLines(7, row), Is.EqualTo(0));
    }

    [Test]
    public void TheRequestsGoWithTheEventsItemsAndNothingWithoutAnEvent()
    {
        var r = new Rig(Event());
        r.Board.SendOpen();
        Assert.That(r.Board.SendCheck(1, 4), Is.True);
        Assert.That(r.Board.SendCheck(2, 9), Is.True);
        Assert.That(r.Board.SendCheck(0, 9), Is.False, "no item picked");
        r.Board.SendReward(3);
        Assert.That(r.Sent, Is.EqualTo(new IOutPacket[]
            { new BingoOpenRequest(), new BingoCheckRequest(Free, 4), new BingoCheckRequest(Cash, 9), new BingoRewardRequest(3) }));
        var none = new Rig();
        Assert.That(none.Board.SendCheck(1, 4), Is.False);
        Assert.That((none.Board.FreeCount(), none.Board.CashCount()), Is.EqualTo((0, 0)));
        Assert.That((r.Board.FreeCount(), r.Board.CashCount()), Is.EqualTo((5, 2)));
    }

    // ---- the movie ----

    static readonly PerDataSet<(PackSet, MovieSource)> dataBySet = new();
    static (PackSet, MovieSource) SetData()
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
        yield return DataSets.Name == "kms" ? new TestCaseData("restore").SetName("Restore") : new TestCaseData("gms2").SetName("Gms2");
    }

    sealed class Opened
    {
        public BingoEventDialogController C; public UiHost Host; public Runtime Rt; public Player P;
    }

    static Opened Open(string set, Rig r, ICharacterFolder folder = null)
    {
        var (packs, src) = SetData();
        var tables = GameTables.Shared(packs, "en");
        var model = new UiModel(tables) { FeatureEnabledByName = f => LobbyFeatures.IsEnabled(packs, f), HasLocalPlayer = true };
        var c = r.Controller();
        if (set == "gms2")
        {
            try { src.Open(c.Movie); }
            catch (FileNotFoundException) { return null; }
        }
        var (rt, p) = src.Open(c.Movie, x => x.Budget = 40_000_000);
        p.StageW = 1280; p.StageH = 720;
        var host = new UiHost(p, c, model) { Folder = folder, ClientStageW = 1280, ClientStageH = 720 };
        Assert.That(host.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 30; i++) p.Tick();
        return new Opened { C = c, Host = host, Rt = rt, P = p };
    }

    const string NoMovie = "the GMS2 data has no uibingoeventdialog movie";
    const int Stage = 4242;

    static BingoStateMessage Open14(IEnumerable<int> chk, string received, params int[] called) =>
        new(BingoStateMessage.Open, Stage, string.Join(",", chk), received, called);

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void TheWindowOpensWithARequestAndTheStateBuildsTheBoard(string set)
    {
        var r = new Rig(Event());
        var o = Open(set, r);
        if (o == null) { Assert.Pass(NoMovie); return; }
        var c = o.C;
        Assert.That(c.Movie, Is.EqualTo("uibingoeventdialog"));
        Assert.That(c.TypeName, Is.EqualTo("BingoEventDialog"));
        c.Open();
        Assert.That(r.Sent, Is.EqualTo(new IOutPacket[] { new BingoOpenRequest() }), "vfunc_65");
        var board = BingoBoard.MakeBoard(Stage);
        var row = BingoBoard.LineCells(5).Select(i => board[i]).ToList();
        c.OnState(Open14(row, "0", board[3], board[20]));
        Assert.That(c.Stage, Is.EqualTo(Stage));
        Assert.That(c.Numbers, Is.EqualTo(board));
        Assert.That(c.Checked, Is.EqualTo(row));
        Assert.That(c.Called, Is.EqualTo(new[] { board[3], board[20] }));
        Assert.That(c.LineDone[5], Is.True);
        Assert.That(c.LineDone.Count(d => d), Is.EqualTo(1));
        Assert.That(c.State, Is.EqualTo(0));
        Assert.That(o.Rt.Errors, Is.Empty);
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void AConfirmedNumberSendsTheCheckWithTheFreeOrTheCashItem(string set)
    {
        var r = new Rig(Event());
        var o = Open(set, r);
        if (o == null) { Assert.Pass(NoMovie); return; }
        var c = o.C;
        var board = BingoBoard.MakeBoard(Stage);
        c.OnState(Open14(new[] { board[0] }, "", board[1]));
        r.Sent.Clear();

        c.OnClickCell(1);
        Assert.That(r.Boxes, Is.Empty, "no item picked: nothing to confirm");

        c.OnClickUseItem(0);
        Assert.That(c.State, Is.EqualTo(1));
        Assert.That(r.Boxes, Has.Count.EqualTo(1), "the box that tells how the free item is used");
        Assert.That(r.Boxes[0].Type, Is.EqualTo(0));
        Assert.That(c.MessageOpen, Is.True);
        Assert.That(r.Boxes[0].Callback(0, r.Boxes[0]), Is.True);
        Assert.That(c.MessageOpen, Is.False);
        r.Boxes.Clear();

        c.OnClickCell(2);                                              // not a number called today
        c.OnClickCell(0);                                              // already checked
        Assert.That(r.Boxes, Is.Empty, "a number not called today, and one already checked");
        r.Boxes.Clear();
        c.OnClickCell(1);                                              // called today
        Assert.That(r.Boxes, Has.Count.EqualTo(1));
        var box = r.Boxes[0];
        Assert.That(box.Type, Is.EqualTo(1));
        Assert.That(box.Listener, Is.SameAs(c));
        Assert.That(c.MessageOpen, Is.True);
        Assert.That(box.Listener.OnMessageBox(null, 1, box.Extra), Is.True, "no");
        Assert.That(r.Sent, Is.Empty);
        Assert.That(c.MessageOpen, Is.False);
        box.Listener.OnMessageBox(null, 0, box.Extra);
        Assert.That(r.Sent, Is.EqualTo(new IOutPacket[] { new BingoCheckRequest(Free, board[1]) }));
        Assert.That(c.PendingSteps, Is.GreaterThan(0), "the mark's animation is queued");

        r.Sent.Clear(); r.Boxes.Clear();
        c.OnClickUseItem(1);
        Assert.That(c.State, Is.EqualTo(2));
        r.Boxes.Clear();
        c.OnClickCell(7);
        Assert.That(r.Boxes, Has.Count.EqualTo(1), "the cash item marks any number");
        r.Boxes[0].Listener.OnMessageBox(null, 0, r.Boxes[0].Extra);
        Assert.That(r.Sent, Is.EqualTo(new IOutPacket[] { new BingoCheckRequest(Cash, board[7]) }));
        Assert.That(o.Rt.Errors, Is.Empty);
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void WithNoItemInTheBagNoNumberIsOfferedAndTheStateIsCleared(string set)
    {
        var r = new Rig(Event()) { FreeCount = 0 };
        var o = Open(set, r);
        if (o == null) { Assert.Pass(NoMovie); return; }
        var c = o.C;
        var board = BingoBoard.MakeBoard(Stage);
        c.OnState(Open14(Array.Empty<int>(), "", board[1]));
        c.OnClickUseItem(0);
        Assert.That(c.State, Is.EqualTo(1));
        r.Boxes.Clear();
        c.OnClickCell(1);
        Assert.That(r.Boxes, Is.Empty, "no free item in the bag");
        r.CashCount = 0;
        c.OnState(new BingoStateMessage(BingoStateMessage.Update, 0, "", "", Array.Empty<int>()));
        Assert.That(c.State, Is.EqualTo(0), "UpdateItemCounts drops the picked state");
        Assert.That(o.Rt.Errors, Is.Empty);
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void ACompletedLineIsAnnounced(string set)
    {
        var r = new Rig(Event());
        var o = Open(set, r);
        if (o == null) { Assert.Pass(NoMovie); return; }
        var c = o.C;
        var board = BingoBoard.MakeBoard(Stage);
        var all = BingoBoard.LineCells(5).Select(i => board[i]).ToList();
        c.OnState(Open14(all.Take(4), "", all[4]));
        c.OnClickUseItem(0);
        r.Boxes.Clear();
        c.OnClickCell(Array.IndexOf(board.ToArray(), all[4]));
        r.Boxes[0].Listener.OnMessageBox(null, 0, r.Boxes[0].Extra);
        Assert.That(r.Notices, Has.Count.EqualTo(1), "one line, the first reward's count");
        Assert.That(o.Rt.Errors, Is.Empty);
    }

    /// <summary>Columns 0-3 checked plus the given cells, then the cell at <paramref name="click"/> marked with the free item.</summary>
    static (Rig R, BingoEventDialogController C, Opened O) MarkOver(string set, int[] extra, int click, int lines)
    {
        var r = new Rig(Event());
        var o = Open(set, r);
        if (o == null) return (r, null, null);
        var c = o.C;
        var board = BingoBoard.MakeBoard(Stage);
        var pre = Enumerable.Range(0, 4).SelectMany(BingoBoard.LineCells).Concat(extra).Select(i => board[i]).ToList();
        Assert.That(BingoBoard.CountLines(Stage, pre), Is.EqualTo(lines));
        c.OnState(Open14(pre, "", board[click]));
        c.OnClickUseItem(0);
        r.Boxes.Clear();
        c.OnClickCell(click);
        r.Boxes[0].Listener.OnMessageBox(null, 0, r.Boxes[0].Extra);
        return (r, c, o);
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void TwoLinesAtOnceAreAnnouncedOncePerLine(string set)
    {
        var (r, c, o) = MarkOver(set, new[] { 9 }, 4, 5);              // columns 0-3 and the second row; cell 4 adds the first row and the anti diagonal
        if (c == null) { Assert.Pass(NoMovie); return; }
        Assert.That(c.LineDone.Count(d => d), Is.EqualTo(7));
        Assert.That(r.Notices, Has.Count.EqualTo(2), "FUN_140bb4150 per changed line, with 6 then 7 (:1081)");
        Assert.That(o.Rt.Errors, Is.Empty);
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void ALineCountAtTheRewardCountIsNotAnnounced(string set)
    {
        var (r, c, o) = MarkOver(set, new[] { 4, 9 }, 14, 7);           // cell 14 adds the third row: 8 lines, the 8 rewards
        if (c == null) { Assert.Pass(NoMovie); return; }
        Assert.That(c.LineDone.Count(d => d), Is.EqualTo(8));
        Assert.That(r.Notices, Is.Empty, "FUN_140bb4150 notifies only below the reward count (nLines < rewards)");
        Assert.That(o.Rt.Errors, Is.Empty);
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void TheMarkAnimationDrainsAndEndsWithTheLineSound(string set)
    {
        var r = new Rig(Event());
        var o = Open(set, r);
        if (o == null) { Assert.Pass(NoMovie); return; }
        var c = o.C;
        var board = BingoBoard.MakeBoard(Stage);
        var all = BingoBoard.LineCells(5).Select(i => board[i]).ToList();
        var col = BingoBoard.LineCells(0).Select(i => board[i]).ToList();     // a done column through the row's first cell
        c.OnState(Open14(all.Take(4).Concat(col).Distinct(), "", all[4]));
        c.OnClickUseItem(0);
        r.Boxes.Clear();
        c.OnClickCell(Array.IndexOf(board.ToArray(), all[4]));
        r.Boxes[0].Listener.OnMessageBox(null, 0, r.Boxes[0].Extra);
        Assert.That(c.PendingSteps, Is.GreaterThan(0));
        long t = 1000;
        for (int i = 0; i < 3000 && c.PendingSteps > 0; i++) { o.P.Tick(); c.Tick(t += 34); }
        Assert.That(c.PendingSteps, Is.Zero, "every step pops, a cell of an earlier line too (vfunc_72 kind 2 always pops)");
        Assert.That(c.Played.Count(s => s == BingoEventDialogController.LineSound), Is.EqualTo(1), "the queue's end plays the line sound once");
        Assert.That(o.Rt.Errors, Is.Empty);
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void ANewDayClosesTheWindowWithABoxAndCloseClearsTheState(string set)
    {
        var r = new Rig(Event());
        var o = Open(set, r);
        if (o == null) { Assert.Pass(NoMovie); return; }
        var c = o.C;
        c.Open();
        c.OnState(Open14(Array.Empty<int>(), "", 3));
        c.Tick(0);
        Assert.That(r.Boxes, Is.Empty, "the same day");
        r.Now += 2 * Day;
        c.Tick(10);
        Assert.That(r.Boxes, Has.Count.EqualTo(1));
        Assert.That(r.Boxes[0].Type, Is.EqualTo(0));
        Assert.That(c.MessageOpen, Is.False, "the day change box does not set the message flag (vfunc_72 only clears it)");
        r.Boxes[0].Callback(0, r.Boxes[0]);
        for (int i = 0; i < 200 && !c.IsClosed; i++) o.P.Tick();
        Assert.That(c.IsClosed, Is.True, "the box's answer closes the dialog");
        Assert.That(c.Stage, Is.EqualTo(0));
        Assert.That(c.Called, Is.Empty);
        Assert.That(c.State, Is.EqualTo(0));
        Assert.That(c.MessageOpen, Is.False);
        Assert.That(o.Rt.Errors, Is.Empty);
    }

    sealed class MemoryFolder : ICharacterFolder
    {
        public readonly Dictionary<string, string> Files = new();
        public string Read(string file) => Files.TryGetValue(file, out var t) ? t : null;
        public void Write(string file, string text) => Files[file] = text;
    }

    /// <summary>vfunc_43 (@0x140bb0660, uibingoeventdialog.cpp:591-597): after UIDialog's layout the board is centred with
    /// vfunc_2(0, 0, 0) on every layout, also when its settings file placed it elsewhere (UIDialog's layout keeps a saved place).</summary>
    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void The_board_is_centred_on_every_layout_a_saved_place_included(string set)
    {
        var saved = new DialogSettings("BingoEventDialog");
        saved.Set("transform", "x", 10f);
        saved.Set("transform", "y", 10f);
        var folder = new MemoryFolder();
        folder.Files["BingoEventDialog.xml"] = saved.ToString();
        foreach (var f in new[] { null, folder })
        {
            var o = Open(set, new Rig(Event()), f);
            if (o == null) Assert.Ignore(NoMovie);
            foreach (var (w, h) in new[] { (1280, 720), (1920, 1080) })
            {
                o.P.StageW = w; o.P.StageH = h;
                o.C.Layout(w, h);
                double x = Rt.ToNumber(o.Host.Get(o.Host.Entity, "x")), y = Rt.ToNumber(o.Host.Get(o.Host.Entity, "y"));
                int ew = (int)Rt.ToNumber(o.Host.Get(o.Host.Entity, "width")), eh = (int)Rt.ToNumber(o.Host.Get(o.Host.Entity, "height"));
                TestContext.WriteLine($"{(f == null ? "no file" : "saved 10,10")} {w}x{h}: ({x}, {y}), size {ew}x{eh}");
                Assert.That((x, y), Is.EqualTo(((double)(int)((w - ew) * 0.5f), (double)(int)((h - eh) * 0.5f))), $"{w}x{h}");
            }
        }
    }
}

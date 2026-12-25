using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The Design Lab's browse dialog of published projects on the mail list movie, on the restored data and the GMS2 data: the sort
/// tabs, the pager, the search, the rows, the selected entry's actions (each shown only where it applies) and the notice of each
/// answer code.
/// </summary>
[DataFixture]
public class DesignLabBrowseTests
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
        public readonly List<UgdPublishedEntry> Played = new();
        public bool Gm;
        public DesignLabBrowseController C;
        public UiHost H;

        public Rig(string me = "Me")
        {
            C = new DesignLabBrowseController
            {
                Send = p => { Sent.Add(p); return true; },
                SystemMessage = Chat.Add,
                IsGm = () => Gm,
                MyName = () => me,
                Played = Played.Add,
            };
            var (packs, src) = Data();
            var model = new UiModel(GameTables.Shared(packs, "en")) { HasLocalPlayer = true };
            var (rt, p) = src.Open(C.Movie, x => x.Budget = 40_000_000);
            p.StageW = 1280; p.StageH = 720;
            H = new UiHost(p, C, model);
            Assert.That(H.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
            for (int i = 0; i < 30; i++) p.Tick();
        }

        public List<UgdBrowseRequest> Browses => Sent.OfType<UgdBrowseRequest>().ToList();

        object PageObj()
        {
            var contents = H.Child("m_contents");
            return Rt.ToInt32(H.Get(contents, "numChildren")) == 0 ? null : H.Invoke(contents, "getChildAt", 0.0);
        }

        IEnumerable<AsDisplayObject> Buttons(object parent)
        {
            if (parent == null) yield break;
            for (int i = 0, n = Rt.ToInt32(H.Get(parent, "numChildren")); i < n; i++)
                if (H.Invoke(parent, "getChildAt", (double)i) is AsDisplayObject ch && ch.Class.Name == "export_btn_type_a"
                    && Rt.ToBoolean(H.Get(ch, "visible")))
                    yield return ch;
        }

        /// <summary>The labels of the visible buttons on the selected entry's page (its actions or choices).</summary>
        public List<string> Actions => Buttons(PageObj()).Select(b => Rt.ToString(H.Get(b, "label"))).ToList();

        /// <summary>The visible texts on the list's head band, left to right.</summary>
        public List<string> HeadTexts()
        {
            var heads = new List<(double X, string T)>();
            for (int i = 0, n = Rt.ToInt32(H.Get(H.Entity, "numChildren")); i < n; i++)
                if (H.Invoke(H.Entity, "getChildAt", (double)i) is AsDisplayObject ch && ch.Class.Name == "flash.text.TextField"
                    && Rt.ToBoolean(H.Get(ch, "visible")) && Rt.ToNumber(H.Get(ch, "y")) is >= 95 and <= 115)
                    heads.Add((Rt.ToNumber(H.Get(ch, "x")), Rt.ToString(H.Get(ch, "text"))));
            return heads.OrderBy(t => t.X).Select(t => t.T).ToList();
        }

        public object Button(string label) =>
            Buttons(H.Entity).Concat(Buttons(PageObj())).FirstOrDefault(b => Rt.ToString(H.Get(b, "label")) == label);

        public void Click(object b)
        {
            Assert.That(b, Is.Not.Null, "button");
            H.Player.Advance(1000, 3);
            H.Invoke(b, "dispatchEvent", H.RT.Construct(H.RT.GetClass("flash.events.MouseEvent"), new object[] { "click" }));
        }

        public void Click(string label) => Click(Button(label));

        public void Page(UgdBrowseSort sort, int page, int total, params UgdPublishedEntry[] es) =>
            C.OnReply(new UgdReply(UgdSub.Browse, 0, Array.Empty<UgdProjectInfo>(), 0, false, 0, 0)
                { Sort = sort, Page = page, Total = total, Entries = es });

        public void Select(int row)
        {
            Assert.That(C.SelectRowScripted(row), Is.True);
            H.Player.Advance(100, 1);
        }

        public string RowText(int row, string part)
        {
            var r = H.Invoke(H.Child("m_list"), "getRendererAt", (double)row);
            return Rt.ToString(H.Get(H.Get(H.Get(r, part), "textField"), "text"));
        }

        public void Reset() { Sent.Clear(); Chat.Clear(); }
    }

    static UgdPublishedEntry Entry(long id, string name = "Maze", string author = "Other", bool cleared = false, byte score = 0,
        bool hidden = false, int ratings = 0, short avg = 0) =>
        new(id, 2, name, "A short run.", author, 40, 300, ratings, avg, 3, 1_800_000_000, hidden, cleared, score);

    static UgdReply Answer(short sub, UgdCode code, long id = 0) =>
        new(sub, (byte)code, Array.Empty<UgdProjectInfo>(), 0, false, id, 1);

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void TheMailListBecomesTheBrowseDialogAndAsksForTheNewestPage(string set)
    {
        var rig = new Rig();
        var h = rig.H;
        Assert.That(Rt.ToString(h.Get(h.Child("m_title"), "text")), Is.EqualTo(GameMakerText.BrowseTitle));
        var dp = h.Get(h.Child("m_tab"), "dataProvider");
        Assert.That(Rt.ToInt32(h.Get(dp, "length")), Is.EqualTo(4), "four sort tabs");
        var bar = h.Child("m_tab");
        for (int i = 0; i < GameMakerText.Sorts.Length; i++)
        {
            var tab = h.Invoke(bar, "getButtonAt", (double)i);
            Assert.That(tab, Is.Not.Null, $"tab button {i} drawn");
            Assert.That(Rt.ToString(h.Get(tab, "label")), Is.EqualTo(GameMakerText.Sorts[i]), $"tab {i} label");
            Assert.That(Rt.ToBoolean(h.Get(tab, "visible")), Is.True, $"tab {i} visible");
            var count = h.Invoke(tab, "getChildByName", "count");
            Assert.That(count == null || !Rt.ToBoolean(h.Get(count, "visible")), Is.True, $"tab {i} shows no mail count badge");
        }
        Assert.That(rig.HeadTexts(), Is.EqualTo(new[] { GameMakerText.AuthorHead, GameMakerText.ProjectHead, GameMakerText.RatingHead }), "column heads");
        Assert.That(rig.Button(GameMakerText.Search), Is.Not.Null);
        Assert.That(rig.Button(GameMakerText.Clear), Is.Not.Null);
        foreach (var hidden in new[] { "m_readAll", "m_receiveAll", "m_deleteAll", "m_sendMail", "m_checkAll" })
            Assert.That(Rt.ToBoolean(h.Get(h.Child(hidden), "visible")), Is.False, hidden);
        Assert.That(rig.Browses, Is.EqualTo(new[] { new UgdBrowseRequest(UgdBrowseSort.Newest, 0, "") }));
        Assert.That(h.RT.Errors, Is.Empty);
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void APlayOkKeepsThePlayedEntryWhenThePageChangedInFlight(string set)
    {
        var rig = new Rig();
        var e = Entry(9, "Run");
        rig.Page(UgdBrowseSort.Newest, 0, 1, e);
        rig.Select(0);
        rig.Click(GameMakerText.Play);
        rig.Page(UgdBrowseSort.Newest, 0, 1, Entry(10, "Other"));   // a newer page came before the play's answer
        rig.C.OnReply(Answer(UgdSub.Play, UgdCode.Ok, 9));
        Assert.That(rig.Played, Is.EqualTo(new[] { e }), "the played entry is kept by its id");
        rig.C.OnReply(Answer(UgdSub.Play, UgdCode.Ok, 9));
        Assert.That(rig.Played.Count, Is.EqualTo(1), "a second answer finds no play in flight");
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void OwnIsDecidedByTheShownPagesSortAndAnEmptyAuthorIsNotOwn(string set)
    {
        var rig = new Rig();
        rig.Page(UgdBrowseSort.Newest, 0, 1, Entry(1, author: "Other"));
        Assert.That(rig.C.SelectTabScripted(3), Is.True);   // Mine asked, its page not here yet
        rig.H.Player.Advance(1000, 3);
        rig.Select(0);
        Assert.That(rig.Actions, Is.EqualTo(new[] { "Play", "Report" }), "another's entry on the old page is not own");
        var noName = new Rig(me: "");
        noName.Page(UgdBrowseSort.Newest, 0, 1, Entry(2, author: ""));
        noName.Select(0);
        Assert.That(noName.C.IsOwn(noName.C.Entries[0]), Is.False, "an empty author is no one's");
        Assert.That(noName.Actions, Does.Not.Contain("Withdraw"));
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void EachSortTabAsksForItsFirstPage(string set)
    {
        var rig = new Rig();
        rig.Page(UgdBrowseSort.Newest, 0, 25, Entry(1), Entry(2));
        foreach (var (tab, sort) in new[] { (1, UgdBrowseSort.TopRated), (2, UgdBrowseSort.Friends), (3, UgdBrowseSort.Mine), (0, UgdBrowseSort.Newest) })
        {
            rig.Reset();
            Assert.That(rig.C.SelectTabScripted(tab), Is.True);
            Assert.That(rig.Browses, Is.EqualTo(new[] { new UgdBrowseRequest(sort, 0, "") }), sort.ToString());
            rig.H.Player.Advance(1000, 3);
            for (int i = 0; i < GameMakerText.Sorts.Length; i++)
            {
                var count = rig.H.Invoke(rig.H.Invoke(rig.H.Child("m_tab"), "getButtonAt", (double)i), "getChildByName", "count");
                Assert.That(count == null || !Rt.ToBoolean(rig.H.Get(count, "visible")), Is.True, $"{sort}: tab {i} shows no mail count badge");
            }
        }
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void ThePagerAsksOnlyForPagesThatExist(string set)
    {
        var rig = new Rig();
        var h = rig.H;
        rig.Page(UgdBrowseSort.TopRated, 0, 25, Entry(1));
        Assert.That(rig.C.Pages, Is.EqualTo(3));
        Assert.That(Rt.ToBoolean(h.Get(h.Child("m_prev"), "enabled")), Is.False);
        rig.Reset();
        rig.C.OnCallback("onPrevPage", Array.Empty<object>());
        Assert.That(rig.Browses, Is.Empty, "no page before the first");
        rig.C.OnCallback("onNextPage", Array.Empty<object>());
        Assert.That(rig.Browses, Is.EqualTo(new[] { new UgdBrowseRequest(UgdBrowseSort.TopRated, 1, "") }));
        // the server clamps a page past the end: the answer's page is the one shown
        rig.Page(UgdBrowseSort.TopRated, 2, 25, Entry(21));
        Assert.That((rig.C.Page, Rt.ToString(h.Get(h.Child("m_page"), "text"))), Is.EqualTo((2, "3")));
        Assert.That(Rt.ToBoolean(h.Get(h.Child("m_next"), "enabled")), Is.False);
        rig.Reset();
        rig.C.OnCallback("onNextPage", Array.Empty<object>());
        Assert.That(rig.Browses, Is.Empty, "no page after the last");
        rig.C.OnCallback("onPrevPage", Array.Empty<object>());
        Assert.That(rig.Browses, Is.EqualTo(new[] { new UgdBrowseRequest(UgdBrowseSort.TopRated, 1, "") }));
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void ASearchOver30CharactersIsNeverSent(string set)
    {
        var rig = new Rig();
        rig.Page(UgdBrowseSort.Newest, 0, 25, Entry(1));
        rig.Reset();
        rig.C.TypeSearchScripted(new string('a', 31));
        rig.Click(GameMakerText.Search);
        Assert.That(rig.Browses, Is.Empty);
        Assert.That(rig.Chat, Is.EqualTo(new[] { GameMakerText.SearchRule }));
        rig.Reset();
        string thirty = new string('b', 30);
        rig.C.TypeSearchScripted("  " + thirty + " ");
        rig.Click(GameMakerText.Search);
        Assert.That(rig.Browses, Is.EqualTo(new[] { new UgdBrowseRequest(UgdBrowseSort.Newest, 0, thirty) }), "trimmed, 30 is taken");
        rig.Reset();
        rig.C.OnCallback("onNextPage", Array.Empty<object>());
        Assert.That(rig.Browses, Is.EqualTo(new[] { new UgdBrowseRequest(UgdBrowseSort.Newest, 1, thirty) }), "the pager keeps the search");
        rig.Reset();
        rig.Click(GameMakerText.Clear);
        Assert.That(rig.Browses, Is.EqualTo(new[] { new UgdBrowseRequest(UgdBrowseSort.Newest, 0, "") }));
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void TheRowsShowAuthorProjectAndRatingAndMarkAHiddenOwnEntry(string set)
    {
        var rig = new Rig();
        rig.Page(UgdBrowseSort.Mine, 0, 2, Entry(1, "Maze", "Me", ratings: 4, avg: 375), Entry(2, "Tower", "Me", hidden: true));
        Assert.That((rig.RowText(0, "m_sender"), rig.RowText(0, "m_content"), rig.RowText(0, "m_date")), Is.EqualTo(("Me", "Maze", "3.8 (4)")));
        Assert.That((rig.RowText(1, "m_content"), rig.RowText(1, "m_date")), Is.EqualTo(("[Hidden] Tower", "-")));
        var r0 = rig.H.Invoke(rig.H.Child("m_list"), "getRendererAt", 0.0);
        Assert.That(Rt.ToBoolean(rig.H.Get(rig.H.Get(r0, "m_checkbox"), "visible")), Is.False, "no mail check box");
        Assert.That(rig.H.RT.Errors, Is.Empty);
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void RateIsOfferedOnlyAfterMyClearOfTheVersionBeforeMyScore(string set)
    {
        var rig = new Rig();
        rig.Page(UgdBrowseSort.Newest, 0, 4, Entry(1), Entry(2, cleared: true), Entry(3, cleared: true, score: 4), Entry(4, author: "Me", cleared: true));
        var actions = new List<List<string>>();
        for (int i = 0; i < 4; i++) { rig.Select(i); actions.Add(rig.Actions); }
        Assert.That(actions[0], Is.EqualTo(new[] { "Play", "Report" }), "not cleared");
        Assert.That(actions[1], Is.EqualTo(new[] { "Play", "Rate", "Report" }), "cleared, not rated");
        Assert.That(actions[2], Is.EqualTo(new[] { "Play", "Report" }), "rated already");
        Assert.That(actions[3], Is.EqualTo(new[] { "Play", "Withdraw" }), "own entry: never rated or reported");
        rig.Select(1);
        rig.Reset();
        rig.Click(GameMakerText.Rate);
        Assert.That(rig.Actions, Is.EqualTo(new[] { "1", "2", "3", "4", "5", "Cancel" }));
        Assert.That(rig.Sent, Is.Empty);
        rig.Click("4");
        Assert.That(rig.Sent, Is.EqualTo(new IOutPacket[] { new UgdRateRequest(2, 4) }));
        Assert.That(rig.Actions, Is.EqualTo(new[] { "Play", "Rate", "Report" }), "back to the actions");
        rig.Click(GameMakerText.Rate);
        rig.Click(GameMakerText.Cancel);
        Assert.That(rig.Actions, Is.EqualTo(new[] { "Play", "Rate", "Report" }));
        Assert.That(rig.Sent.Count, Is.EqualTo(1), "a cancel sends nothing");
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void ReportSendsTheChosenReason(string set)
    {
        var rig = new Rig();
        rig.Page(UgdBrowseSort.Newest, 0, 1, Entry(7));
        rig.Select(0);
        rig.Reset();
        rig.Click(GameMakerText.Report);
        Assert.That(rig.Actions, Is.EqualTo(GameMakerText.Reasons.Append("Cancel")));
        rig.Click("Spam");
        Assert.That(rig.Sent, Is.EqualTo(new IOutPacket[] { new UgdReportRequest(7, UgdReportReason.Spam) }));
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void WithdrawIsOnlyForAnOwnEntryThatIsNotHidden(string set)
    {
        var rig = new Rig();
        rig.Page(UgdBrowseSort.Newest, 0, 1, Entry(1, author: "Other"));
        rig.Select(0);
        Assert.That(rig.Actions, Does.Not.Contain("Withdraw"), "another's entry");
        rig.Page(UgdBrowseSort.Mine, 0, 2, Entry(5, author: "Me"), Entry(6, author: "MyAlt", hidden: true));
        rig.Select(0);
        Assert.That(rig.Actions, Is.EqualTo(new[] { "Play", "Withdraw" }));
        rig.Reset();
        rig.Click(GameMakerText.Withdraw);
        Assert.That(rig.Sent, Is.EqualTo(new IOutPacket[] { new UgdWithdrawRequest(5) }));
        rig.Select(1);
        Assert.That(rig.Actions, Is.EqualTo(new[] { "Play" }), "a hidden entry can't be withdrawn; the own list is own for every character of the account");
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void HideAndUnhideAreOnlyForAGm(string set)
    {
        var rig = new Rig();
        rig.Page(UgdBrowseSort.Newest, 0, 1, Entry(1));
        rig.Select(0);
        Assert.That(rig.Actions, Does.Not.Contain("Hide"));
        rig.Gm = true;
        rig.Page(UgdBrowseSort.Mine, 0, 2, Entry(1, author: "Me"), Entry(2, author: "Me", hidden: true));
        rig.Select(0);
        Assert.That(rig.Actions, Is.EqualTo(new[] { "Play", "Withdraw", "Hide" }));
        rig.Reset();
        rig.Click(GameMakerText.Hide);
        rig.Select(1);
        Assert.That(rig.Actions, Is.EqualTo(new[] { "Play", "Unhide" }));
        rig.Click(GameMakerText.Unhide);
        Assert.That(rig.Sent, Is.EqualTo(new IOutPacket[] { new UgdHideRequest(1, true), new UgdHideRequest(2, false) }));
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void PlaySendsAndItsOkHandsTheEntryOn(string set)
    {
        var rig = new Rig();
        var e = Entry(9, "Run");
        rig.Page(UgdBrowseSort.Newest, 0, 1, e);
        rig.Select(0);
        rig.Reset();
        rig.Click(GameMakerText.Play);
        Assert.That(rig.Sent, Is.EqualTo(new IOutPacket[] { new UgdPlayRequest(9) }));
        rig.C.OnReply(Answer(UgdSub.Play, UgdCode.Ok, 9));
        Assert.That(rig.Played, Is.EqualTo(new[] { e }));
        Assert.That(rig.Chat, Is.Empty, "the server's own line tells the load");
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void AnOkOfRateReportWithdrawOrHideAsksForThePageAgain(string set)
    {
        var rig = new Rig();
        rig.Page(UgdBrowseSort.Friends, 1, 15, Entry(11));
        foreach (var sub in new[] { UgdSub.Rate, UgdSub.Report, UgdSub.Withdraw, UgdSub.Hide })
        {
            rig.Reset();
            rig.C.OnReply(Answer(sub, UgdCode.Ok, 11));
            Assert.That(rig.Browses, Is.EqualTo(new[] { new UgdBrowseRequest(UgdBrowseSort.Friends, 1, "") }), sub.ToString());
            Assert.That(rig.Chat, Is.Empty);
        }
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void EveryRefusalShowsItsNoticeAndChangesNothing(string set)
    {
        var rig = new Rig();
        rig.Page(UgdBrowseSort.Newest, 0, 1, Entry(3));
        rig.Select(0);
        foreach (var sub in new[] { UgdSub.Browse, UgdSub.Play, UgdSub.Rate, UgdSub.Report, UgdSub.Withdraw, UgdSub.Hide })
            for (byte code = 1; code <= 23; code++)
            {
                rig.Reset();
                var r = Answer(sub, (UgdCode)code, 3);
                rig.C.OnReply(r);
                Assert.That(rig.Chat, Is.EqualTo(new[] { GameMakerText.For(r) }), $"{sub} {code}");
                Assert.That(rig.Sent, Is.Empty);
                Assert.That((rig.C.Selected, rig.C.Entries.Count, rig.Played.Count), Is.EqualTo((3L, 1, 0)));
            }
        // codes 11-22 each have their own text, not the unknown one
        for (byte code = 11; code <= 22; code++)
            Assert.That(GameMakerText.For(Answer(UgdSub.Rate, (UgdCode)code)), Is.Not.EqualTo(GameMakerText.Unknown(code)), code.ToString());
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void AnUnreadableAnswerSaysSoAndChangesNothing(string set)
    {
        var rig = new Rig();
        rig.Page(UgdBrowseSort.Newest, 0, 1, Entry(3));
        rig.Reset();
        rig.C.OnReply(new UgdReply(UgdSub.Browse, 0, Array.Empty<UgdProjectInfo>(), 0, false, 0, 0) { Malformed = true });
        Assert.That(rig.Chat, Is.EqualTo(new[] { GameMakerText.Unreadable }));
        Assert.That((rig.C.Entries.Count, rig.Sent.Count), Is.EqualTo((1, 0)));
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void ASelectedEntryShowsItsPageAndAnEmptyListSaysSo(string set)
    {
        var rig = new Rig();
        rig.Page(UgdBrowseSort.Newest, 0, 0);
        Assert.That(rig.Actions, Is.Empty);
        rig.Page(UgdBrowseSort.Newest, 0, 1, Entry(3, "Maze <b>"));
        rig.Select(0);
        Assert.That(rig.C.Selected, Is.EqualTo(3));
        Assert.That(rig.Actions, Is.EqualTo(new[] { "Play", "Report" }));
        // a new page without the entry drops the selection
        rig.Page(UgdBrowseSort.Newest, 1, 11, Entry(4));
        Assert.That((rig.C.Selected, rig.Actions.Count), Is.EqualTo((0L, 0)));
        Assert.That(rig.H.RT.Errors, Is.Empty);
    }

    static (long Least, long Most) SteadyBytesPerFrame(Ms2.Avm2.Flash.Player p)
    {
        for (int i = 0; i < 600; i++) p.Tick();   // the movie's own frame cost settles within these
        System.Threading.Thread.Sleep(300);       // the JIT's tier-1 recompile of the hot frame code runs in the background after a delay
        for (int i = 0; i < 600; i++) p.Tick();
        long least = long.MaxValue, most = 0;
        for (int round = 0; round < 5; round++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 100; i++) p.Tick();
            long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
            least = Math.Min(least, bytes);
            most = Math.Max(most, bytes);
        }
        return (least / 100, most / 100);
    }

    /// <summary>Steady frames with the dialog open: the controller has no frame work of its own (it acts on clicks and answers), so
    /// a frame costs what the mail list movie's own frame costs under the mail list's own controller, nothing more.</summary>
    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void AnOpenDialogsSteadyFrameAllocatesNothingOfOurs(string set)
    {
        var (packs, src) = Data();
        var model = new UiModel(GameTables.Shared(packs, "en")) { HasLocalPlayer = true };
        var mail = new MailListController(new MailBook(MailTexts.Empty()));
        var (rt, p) = src.Open(mail.Movie, x => x.Budget = 40_000_000);
        p.StageW = 1280; p.StageH = 720;
        Assert.That(new UiHost(p, mail, model).Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        var (movieLeast, movieMost) = SteadyBytesPerFrame(p);
        var rig = new Rig();
        rig.Page(UgdBrowseSort.Newest, 0, 3, Entry(1, "A", "Me"), Entry(2, "B"));
        rig.Select(0);
        var (ours, oursMost) = SteadyBytesPerFrame(rig.H.Player);
        TestContext.Out.WriteLine($"{set}: browse {ours}..{oursMost} B/frame, the mail list movie under its own controller {movieLeast}..{movieMost} B/frame");
        // ours' cheapest round against the movie's dearest round, so a low round the collector or the JIT favoured on the movie side
        // does not set the bound (that side swings by 24 B between processes, one boxed value, in the same code). 16 B of slack is below
        // one small object: a per-frame allocation of 32 B or more of ours raises every round of ours past it, a per-frame rebuild of a
        // list or a text costs kilobytes
        Assert.That(ours, Is.LessThanOrEqualTo(movieMost + 16));
    }
}

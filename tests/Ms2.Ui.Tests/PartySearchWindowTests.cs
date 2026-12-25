using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The party search and its register window drawn by the engine, over their real controllers: every press sends what it stands
/// for once, an answer is taken for the search it belongs to, and nothing is lost when a window becomes another one.</summary>
[DataFixture]
public partial class PartySearchWindowTests
{
    const long Me = 12;

    sealed partial class Finder
    {
        public readonly PartyBook Book = new();
        public readonly List<IOutPacket> Sent = new();
        public readonly List<int> Notices = new();
        public readonly List<MessageBoxData> Boxes = new();
        public readonly List<string> Whispers = new();
        public readonly List<(float X, float Y, long Id)> Menus = new();
        public uint Now = 10_000;
        public int Opens, Closes, BoxesShut;
        public readonly PartySearchDialogController C;
        public readonly PartySearchRegisterDialogController R;
        public PartySearchState W => (PartySearchState)C.Native;
        public PartySearchWindow Pc => (PartySearchWindow)C.Native;
        public PartyRegisterState Made => (PartyRegisterState)R.Native;
        public PartyRegisterWindow PcMade => (PartyRegisterWindow)R.Native;
        public UiHost Host, RegisterHost;
        public NativeWindowHost Stage, RegisterStage;
        public string Refused = "bad";
        public bool Hidden;
        readonly PackSet packs = TestData.Packs(DataSets.Dir());
        readonly UiModel model;

        public Finder()
        {
            model = new UiModel(new GameTables(packs, "en")) { FeatureEnabledByName = f => LobbyFeatures.IsEnabled(packs, f), HasLocalPlayer = true, StreamerMode = () => Hidden };
            Book.Send = Sent.Add;
            C = new PartySearchDialogController(Book)
            {
                Common = id => $"c{id:x}{{0}}", TickMs = () => Now, PlayerCharId = () => Me, PlayerName = () => "Mine", Notice = Notices.Add,
                OpenRegister = () => Opens++, CloseRegister = () => Closes++, ShowBox = Boxes.Add, Whisper = Whispers.Add,
                NextBox = () => BoxesShut++, CheckSearchText = t => t == Refused ? t : null, ChiefMenu = (x, y, _, id, _) => Menus.Add((x, y, id)),
            };
            R = new PartySearchRegisterDialogController(Book) { Common = C.Common, ComboValues = [4, 6, 10], NextBox = C.NextBox, CheckTitle = t => t == Refused ? "refused" : null, ShowBox = Boxes.Add };
        }

        UiHost Load(UiController c, bool movie, Func<NativeWindowHost> ours)
        {
            Player p;
            if (movie) (_, p) = TestData.Movies(packs).Open(c.Movie, r => r.Budget = 40_000_000, c.Libraries);
            else p = ours().Player;
            (p.StageW, p.StageH) = (1280, 900);
            p.Translate = k => k.TrimStart('$');
            var host = new UiHost(p, c, model);
            Assert.That(host.Load(), Is.True, c.Movie);
            for (int i = 0; movie && i < 5; i++) p.Tick();
            return host;
        }

        public Finder Open(bool movie = false) { C.Native = null; Host = Load(C, movie, () => Stage = new PartySearchWindowHost(C)); return this; }
        public Finder OpenRegister(bool movie = false) { R.Native = null; RegisterHost = Load(R, movie, () => RegisterStage = new PartyRegisterWindowHost(R)); return this; }

        /// <summary>The queued search goes out and is answered.</summary>
        public void Answer(int count, int from = 0)
        {
            Now += PartySearchDialogController.SearchDelayMs;
            C.Tick();
            Give(count, from);
        }
        public void Give(int count, int from = 0) => Book.Apply(new PartySearchResults([.. Enumerable.Range(from, count).Select(i => Listing(i))]));
        public IOutPacket[] Take() { var s = Sent.ToArray(); Sent.Clear(); return s; }
        public PartySearchRequest[] Searches() => [.. Take().OfType<PartySearchRequest>()];

        static (double, double) Middle((double X, double Y, double Width, double Height) b) => (b.X + b.Width / 2, b.Y + b.Height / 2);
        void ClickAt((double X, double Y) at) { Pc.MouseDown(at.X, at.Y); Pc.MouseUp(at.X, at.Y, false); }
        public void Click(PartySpot spot) => ClickAt(Middle(PartySearchWindow.Box(spot)));
        static (double, double) InRow(int row, PartySpot spot) => Middle(PartySearchWindow.RowBox(spot)) is var (x, y) ? (PartySearchWindow.ListX + x, PartySearchWindow.RowY(row) + y) : default;
        public void Click(int row, PartySpot spot) => ClickAt(InRow(row, spot));
        public void RightClick(int row, PartySpot spot) { var (x, y) = InRow(row, spot); Pc.RightDown(x, y); Pc.RightUp(x, y); }
        public void Click(RegisterSpot spot) { var (x, y) = Middle(PartyRegisterWindow.Box(spot)); PcMade.MouseDown(x, y); PcMade.MouseUp(x, y, false); }
        public void Type(string text) { Pc.Search.Focus(true); Host.Player.TypeInto(Pc.Search.Field, text); }
        public void TypeTitle(string text) { PcMade.Input.SetText(""); PcMade.Input.Focus(true); RegisterHost.Player.TypeInto(PcMade.Input.Field, text); }
    }

    static PartyRecruit Listing(int i, long id = 0) => new()
    {
        Id = id != 0 ? id : 100 + i, PartyId = 10 + i, Title = "title " + i, AutoJoin = i != 1, MemberCount = 2, MaxMembers = 4,
        LeaderAccountId = 200 + i, LeaderCharacterId = i == 2 ? Me : 300 + i, LeaderName = i == 2 ? "Mine" : "Leader" + i, Created = 1,
    };

    static PartySearchRequest Asked(int page = 1, int sort = 0xc, string text = "") => new(0, 0, sort, text, page, 0);

    // ---- searches and pages

    [Test, GameData]
    public void TheOpenAsksOnceAndShowsNothingUntilTheAnswer()
    {
        var f = new Finder().Open();
        f.C.Tick(); f.C.Tick();
        Assert.That(f.Searches(), Is.EqualTo(new[] { Asked() }));
        Assert.That((f.W.Rows.Count, f.W.Notice, f.W.Searching), Is.EqualTo((0, "", true)));
        f.Give(3);
        Assert.That((f.W.Rows.Count, f.W.Notice, f.W.Searching), Is.EqualTo((3, "", false)));
        Assert.That(f.W.Rows[0], Is.EqualTo(new PartyRow(100, "title 0", "2/4", "Leader0", true, false, false)));
        Assert.That((f.W.Rows[1].AutoJoin, f.W.Rows[2].Mine), Is.EqualTo((false, true)));
    }

    [Test, GameData]
    public void NoListingIsSaidWithAndWithoutASearch()
    {
        var f = new Finder().Open();
        f.Answer(0);
        Assert.That(f.W.Notice, Is.EqualTo("s_partysearch_notice_search_empty"));
        f.Type("raid");
        Assert.That(f.C.EnterKey(), Is.True);
        f.Answer(0);
        Assert.That(f.W.Notice, Is.EqualTo("cb32raid"));
        f.W.SearchText = "";
        f.Click(PartySpot.SearchGo);
        f.Answer(2);
        Assert.That((f.W.Notice, f.W.Rows.Count), Is.EqualTo(("", 2)));
    }

    [Test, GameData]
    public void APageTheListDoesNotHoldIsAskedForOnceAndTurnsWithItsAnswer()
    {
        var f = new Finder().Open();
        f.Answer(12);
        f.Take();
        Assert.That((f.W.CanGoBack, f.W.CanGoOn), Is.EqualTo((false, true)));
        f.Click(PartySpot.PageOn); f.Click(PartySpot.PageOn);
        Assert.That(f.W.Page, Is.Zero, "the page waits for its listings");
        f.Now += 500;
        f.C.Tick(); f.C.Tick();
        Assert.That(f.Searches(), Is.EqualTo(new[] { Asked(2) }));
        f.Give(5, 12);
        Assert.That((f.W.Page, f.W.Rows.Count, f.W.Rows[0].Id, f.W.CanGoOn), Is.EqualTo((1, 5, 112L, false)));
        f.Click(PartySpot.PageBack);
        Assert.That((f.W.Page, f.W.Rows[0].Id, f.W.CanGoOn), Is.EqualTo((0, 100L, true)));
        f.Click(PartySpot.PageOn);
        Assert.That((f.W.Page, f.W.Searching, f.Take().Length), Is.EqualTo((1, false, 0)), "a page that is held is not asked for again");
    }

    [Test, GameData]
    public void AnEmptyNextPageEndsTheList()
    {
        var f = new Finder().Open();
        f.Answer(12);
        f.Click(PartySpot.PageOn);
        f.Answer(0);
        Assert.That((f.W.Page, f.W.Rows.Count, f.W.CanGoOn, f.W.Notice), Is.EqualTo((0, 12, false, "")));
    }

    /// <summary>The next page of another search is none of the listings that are shown: its first page comes instead.</summary>
    [Test, GameData]
    public void AfterASearchThatBroughtNothingTheNextPageBeginsAnew([Values] bool refused)
    {
        var f = new Finder().Open();
        f.Answer(12);
        f.Type("raid");
        f.C.EnterKey();
        f.Now += 500;
        f.C.Tick();
        if (refused) f.Book.Apply(new PartySearchError(2, 0x6c));
        else { f.Now += PartySearchDialogController.AnswerMs; f.C.Tick(); }
        f.Take();
        Assert.That((f.W.Searching, f.W.CanGoOn), Is.EqualTo((false, true)));
        f.Click(PartySpot.PageOn);
        f.Now += 500;
        f.C.Tick();
        // a refused text is taken out of the field, and the listings shown are those without one
        Assert.That(f.Searches(), Is.EqualTo(new[] { refused ? Asked(2) : Asked(text: "raid") }));
        f.Give(12, refused ? 12 : 20);
        Assert.That((f.W.Page, f.W.Rows[0].Id, f.Book.Results.Count), Is.EqualTo(refused ? (1, 112L, 24) : (0, 120L, 12)));
        if (!refused) return;
        f.Type("raid");
        f.C.EnterKey();
        f.Answer(12, 40);
        f.Type("x");
        f.C.EnterKey();
        f.Now += 500;
        f.C.Tick();
        f.Book.Apply(new PartySearchError(2, 0x6c));
        f.Take();
        f.Click(PartySpot.PageOn);
        f.Now += 500;
        f.C.Tick();
        Assert.That(f.Searches(), Is.EqualTo(new[] { Asked() }), "the shown ones were another text's");
    }

    [Test, GameData]
    public void NoPageTurnsWhileALineStandsInTheListingsPlace()
    {
        var f = new Finder().Open();
        f.Answer(12);
        f.Click(PartySpot.PageOn);
        f.Answer(12, 12);
        Assert.That((f.W.CanGoBack, f.W.CanGoOn), Is.EqualTo((true, true)));
        f.Type("bad");
        f.C.EnterKey();
        Assert.That((f.W.Notice, f.W.CanGoBack, f.W.CanGoOn), Is.EqualTo(("cb33bad", false, false)));
    }

    [Test, GameData]
    public void ATextNotSearchedForStaysWhenTheWindowBecomesAnotherOne()
    {
        var f = new Finder().Open();
        f.Answer(12);
        f.Take();
        f.Type("raid");
        f.C.ShowAgain();
        f.Open();
        Assert.That((f.W.SearchText, f.W.Sought, f.W.Rows.Count), Is.EqualTo(("raid", "", 12)));
        f.C.Tick();
        Assert.That(f.Take(), Is.Empty);
    }

    [Test, GameData]
    public void OneSearchIsOutAtATimeAndAnOlderAnswerIsNotShownForALaterSearch()
    {
        var f = new Finder().Open();
        f.C.Tick();
        f.Click(PartySpot.Refresh);
        f.Type("raid");
        f.Click(PartySpot.SearchGo);
        f.Now += 1000;
        f.C.Tick();
        Assert.That(f.Searches(), Is.EqualTo(new[] { Asked() }), "the second waits for the first's answer");
        f.Give(7);
        Assert.That((f.W.Rows.Count, f.W.Searching), Is.EqualTo((0, true)));
        f.C.Tick();
        Assert.That(f.Searches(), Is.EqualTo(new[] { Asked(text: "raid") }));
        f.Give(1);
        Assert.That((f.W.Rows.Count, f.W.Searching), Is.EqualTo((1, false)));
    }

    [Test, GameData]
    public void ASearchWithoutAnAnswerCanBeAskedAgain()
    {
        var f = new Finder().Open();
        f.C.Tick();
        f.Click(PartySpot.Refresh);
        f.Now += PartySearchDialogController.AnswerMs;
        f.C.Tick();
        Assert.That(f.W.Searching, Is.False);
        f.Take();
        f.Click(PartySpot.Refresh);
        f.C.Tick();
        Assert.That(f.Searches().Length, Is.EqualTo(1));
        f.Book.Apply(new PartySearchError(2, 0));
        Assert.That(f.W.Searching, Is.False, "a refused one too");
    }

    [Test, GameData]
    public void ASortSearchesWithTheTextAndTheChosenOneDoesNothing()
    {
        var f = new Finder().Open();
        f.Answer(12);
        f.Take();
        f.Type("raid");
        f.Click(PartySpot.Sort);
        Assert.That(f.Pc.SortOpen, Is.True);
        var list = f.Pc.SortList;
        void Row(int i) { double x = list.X + 20, y = list.Y + 1 + (i + 0.5) * PartySearchWindow.SortRowHeight; f.Pc.MouseDown(x, y); f.Pc.MouseUp(x, y, false); }
        Row(3);
        f.Now += 500;
        f.C.Tick();
        Assert.That(f.Searches(), Is.EqualTo(new[] { Asked(sort: 0x15, text: "raid") }));
        f.Give(1);
        f.Click(PartySpot.Sort);
        Row(3);
        f.Now += 500;
        f.C.Tick();
        Assert.That((f.Pc.SortOpen, f.Take().Length), Is.EqualTo((false, 0)));
    }

    [Test, GameData]
    public void ARefusedTextSendsNothingAndIsSaid()
    {
        var f = new Finder().Open();
        f.Answer(4);
        f.Take();
        f.Type("bad");
        f.C.EnterKey();
        f.Now += 500;
        f.C.Tick();
        Assert.That((f.W.Notice, f.W.Rows.Count, f.Take().Length, f.W.Searching), Is.EqualTo(("cb33bad", 0, 0, false)));
        f.W.SearchText = "";
        f.Click(PartySpot.SearchGo);
        f.Answer(4);
        Assert.That((f.W.Notice, f.W.Rows.Count), Is.EqualTo(("", 4)));
    }

    [Test, GameData]
    public void EnterSearchesOnlyFromTheField()
    {
        var f = new Finder().Open();
        f.Answer(4);
        Assert.That(f.C.EnterKey(), Is.False, "the chat's key stays the chat's");
        f.Type("a");
        Assert.That((f.C.EnterKey(), f.C.SearchQueued), Is.EqualTo((true, true)));
    }

    // ---- the listings

    [Test, GameData]
    public void AJoinIsAskedForOnceUntilItIsAnswered()
    {
        var f = new Finder().Open();
        f.Answer(4);
        f.Take();
        f.Click(0, PartySpot.Join); f.Click(0, PartySpot.Join);
        f.Click(1, PartySpot.Join); f.Click(2, PartySpot.Join);
        Assert.That(f.Take(), Is.EqualTo(new IOutPacket[] { new PartyRecruitJoinRequest(10, "Leader0", 100) }), "one that asks its leader and the own one have no join");
        Assert.That(f.W.Rows[0].Asked, Is.True);
        f.Click(3, PartySpot.Join);
        Assert.That(f.Take(), Is.EqualTo(new IOutPacket[] { new PartyRecruitJoinRequest(13, "Leader3", 103) }));
        f.Now += PartySearchDialogController.AnswerMs;
        f.C.Tick();
        Assert.That(f.W.Rows.Any(r => r.Asked), Is.False);
        f.Click(0, PartySpot.Join);
        Assert.That(f.Take().Length, Is.EqualTo(1));
    }

    [Test, GameData]
    public void AListingThatIsGoneLeavesTheList()
    {
        var f = new Finder().Open();
        f.Answer(4);
        f.Take();
        f.Click(0, PartySpot.Join);
        f.Take();
        f.Book.Apply(new PartySearchError(1, 0));
        f.Now += 500;
        f.C.Tick();
        Assert.That(f.Searches(), Is.EqualTo(new[] { Asked() }), "the list is fetched anew");
        f.Give(0);
        Assert.That(f.W.Rows.Count, Is.Zero);
    }

    [Test, GameData]
    public void AJoinWithAnOwnListingAsksFirst()
    {
        var f = new Finder().Open();
        f.Book.Apply(new PartyRecruitRegistered(Listing(2, 900)));
        f.Answer(4);
        f.Take();
        f.Click(0, PartySpot.Join);
        Assert.That((f.Take().Length, f.Boxes.Count, f.W.Rows[0].Asked), Is.EqualTo((0, 1, false)));
        f.C.OnMessageBox(null, 1, f.Boxes[0].Extra);
        Assert.That(f.Take(), Is.Empty, "no");
        f.C.OnMessageBox(null, 0, f.Boxes[0].Extra);
        f.C.OnMessageBox(null, 0, f.Boxes[0].Extra);
        Assert.That(f.BoxesShut, Is.EqualTo(3), "each answer takes its box away");
        Assert.That(f.Take(), Is.EqualTo(new IOutPacket[] { new PartyRecruitJoinRequest(10, "Leader0", 100) }));
    }

    [Test, GameData]
    public void WhisperAndTheLeadersMenuGoToThatLeader()
    {
        var f = new Finder().Open();
        f.Answer(4);
        f.Click(1, PartySpot.Whisper); f.Click(2, PartySpot.Whisper);
        Assert.That(f.Whispers, Is.EqualTo(new[] { "Leader1" }), "nobody whispers to themselves");
        f.RightClick(3, PartySpot.Leader);
        Assert.That(f.Menus.Single().Id, Is.EqualTo(303));
        f.RightClick(3, PartySpot.Row);
        Assert.That(f.Menus.Count, Is.EqualTo(1));
    }

    [Test, GameData]
    public void InStreamerModeNoLeaderIsNamedAndTheWhisperStillReachesThem([Values] bool phone)
    {
        var f = phone ? new Finder().OpenPhone() : new Finder().Open();
        f.Answer(3);
        string[] Drawn()
        {
            if (!phone) return [.. f.W.Rows.Select(r => r.Leader)];
            f.Ph.Settle();
            return [.. f.Ph.List.List.Parts.SelectMany(p => p.Texts).Select(t => t.Text)];
        }
        Assert.That(Drawn(), Does.Contain("Leader0").And.Contain("Leader1").And.Contain("Mine"));
        f.Hidden = true;
        f.C.OnStreamerModeChanged();
        Assert.That(Drawn(), Has.None.Contain("Leader").And.None.Contain("Mine"));
        f.W.PickWhisper(1);
        Assert.That(f.Whispers, Is.EqualTo(new[] { "Leader1" }));
        f.Hidden = false;
        f.C.OnStreamerModeChanged();
        Assert.That(Drawn(), Does.Contain("Leader0").And.Contain("Mine"));
    }

    [Test, GameData]
    public void TheOwnListingTurnsTheButtonAndSearchesAgain()
    {
        var f = new Finder().Open();
        f.Answer(4);
        f.Take();
        f.Click(PartySpot.Register);
        Assert.That((f.W.Listed, f.Opens), Is.EqualTo((false, 1)));
        f.Book.Apply(new PartyRecruitRegistered(Listing(2, 900)));
        Assert.That((f.W.Listed, f.W.Searching), Is.EqualTo((true, true)));
        f.Answer(4);
        Assert.That(f.Searches().Length, Is.EqualTo(1));
        f.Click(PartySpot.Register);
        Assert.That(f.Opens, Is.EqualTo(2));
        f.Book.Apply(new PartyRecruitRemoved(900));
        Assert.That(f.W.Listed, Is.False);
    }

    // ---- the window becomes another one, closes, opens again

    [Test, GameData]
    public void TheSearchGoesOnWhenTheWindowBecomesAnotherOne()
    {
        var f = new Finder().Open();
        f.Answer(0);
        f.Type("raid");
        f.C.EnterKey();
        f.Answer(12);
        f.Take();
        f.C.ShowAgain();
        f.Open();
        Assert.That((f.W.SearchText, f.W.Rows.Count, f.W.Searching, f.W.CanGoOn), Is.EqualTo(("raid", 12, false, true)));
        f.C.Tick();
        Assert.That(f.Take(), Is.Empty, "nothing is asked for twice");
    }

    [Test, GameData]
    public void AReopenedWindowStartsAnewAndDoesNotTakeTheOldAnswerForItsOwn()
    {
        var f = new Finder().Open();
        f.Answer(12);
        f.Type("raid");
        f.C.EnterKey();
        f.Now += 500;
        f.C.Tick();
        f.C.CloseAtOnce();
        Assert.That(f.Closes, Is.EqualTo(1), "the register window closes with it");
        f.Open();
        f.Take();
        f.C.Tick();
        Assert.That((f.W.SearchText, f.Take().Length), Is.EqualTo(("", 0)));
        f.Give(1);
        Assert.That(f.W.Rows.Count, Is.Zero);
        f.C.Tick();
        Assert.That(f.Searches(), Is.EqualTo(new[] { Asked() }));
        f.Give(3);
        Assert.That(f.W.Rows.Count, Is.EqualTo(3));
    }

    [Test, GameData]
    public void AnAnswerAfterTheCloseShowsNothing()
    {
        var f = new Finder().Open();
        f.C.Tick();
        f.C.CloseAtOnce();
        f.Give(3);
        f.Book.Apply(new PartySearchError(1, 0));
        Assert.That(f.W?.Rows.Count ?? 0, Is.Zero);
    }

    // ---- the register window

    [Test, GameData]
    public void AListingIsSentOnceWithWhatIsWritten()
    {
        var f = new Finder().OpenRegister();
        Assert.That((f.Made.Chosen, f.Made.AutoJoin, f.Made.Title), Is.EqualTo((2, true, "")));
        f.TypeTitle("  my raid ");
        f.Click(RegisterSpot.Counts);
        var list = f.PcMade.CountList;
        f.PcMade.MouseDown(list.X + 9, list.Y + 9); f.PcMade.MouseUp(list.X + 9, list.Y + 9, false);
        f.Click(RegisterSpot.Check);
        f.Click(RegisterSpot.Do); f.Click(RegisterSpot.Do);
        Assert.That(f.Take(), Is.EqualTo(new IOutPacket[] { new PartyRecruitRegisterRequest("my raid", false, 4) }));
        f.R.CloseAtOnce();
        f.OpenRegister();
        Assert.That((f.Made.Title, f.Made.AutoJoin, f.Made.Chosen), Is.EqualTo(("my raid", false, 2)), "the last title and check are kept");
    }

    [Test, GameData]
    public void ATitleTooShortOrRefusedStaysInTheWindow()
    {
        var f = new Finder().OpenRegister();
        foreach (var title in new[] { "", " a ", "bad" })
        {
            f.TypeTitle(title);
            f.Click(RegisterSpot.Do);
        }
        Assert.That((f.Take().Length, f.Boxes.Count, f.R.IsClosed || f.R.CloseRuns), Is.EqualTo((0, 3, false)));
    }

    [Test, GameData]
    public void TheOwnListingIsOnlyRemovedAndOnlyAfterYes()
    {
        var f = new Finder();
        f.Book.Apply(new PartyRecruitRegistered(new PartyRecruit { Id = 900, PartyId = 1, Title = "mine", AutoJoin = false, MaxMembers = 6, LeaderCharacterId = Me, LeaderName = "Mine" }));
        f.OpenRegister();
        f.Take();
        Assert.That((f.Made.Listed, f.Made.Title, f.Made.AutoJoin, f.Made.Chosen), Is.EqualTo((true, "mine", false, 1)));
        f.Click(RegisterSpot.Title); f.Click(RegisterSpot.Counts); f.Click(RegisterSpot.Check);
        Assert.That((f.PcMade.Input.Focused, f.PcMade.ListOpen, f.Made.AutoJoin), Is.EqualTo((false, false, false)));
        f.Click(RegisterSpot.Do);
        Assert.That((f.Take().Length, f.Boxes.Count), Is.EqualTo((0, 1)));
        f.R.OnMessageBox(null, 1, f.Boxes[0].Extra);
        Assert.That((f.Take().Length, f.R.CloseRuns), Is.EqualTo((0, false)));
        f.R.OnMessageBox(null, 0, f.Boxes[0].Extra);
        Assert.That(f.Take(), Is.EqualTo(new IOutPacket[] { new PartyRecruitRemoveRequest() }));
        Assert.That(f.BoxesShut, Is.EqualTo(2), "each answer takes its box away");
        Assert.That(f.R.IsClosed || f.R.CloseRuns, Is.True);
    }

    [Test, GameData]
    public void WhatIsWrittenStaysWhenTheRegisterWindowBecomesAnotherOne()
    {
        var f = new Finder().OpenRegister();
        f.TypeTitle("my raid");
        f.Made.PickCount(0);
        f.Made.PickAutoJoin();
        foreach (bool movie in new[] { true, false, false })
        {
            f.R.KeepTyped();
            f.OpenRegister(movie);
        }
        Assert.That((f.Made.Title, f.Made.Chosen, f.Made.AutoJoin), Is.EqualTo(("my raid", 0, false)));
    }

    /// <summary>What the two keys the window gets from the game do in its movie, and in ours.</summary>
    [Test, GameData]
    public void EnterAndTabDoWhatTheyDoInTheMovie()
    {
        string Tried(bool movie, bool enter, bool focus)
        {
            var f = new Finder().OpenRegister(movie);
            if (movie)
            {
                f.RegisterHost.Set(f.RegisterHost.Child("m_inputTitle"), "text", "my raid");
                if (focus) f.RegisterHost.Set(f.RegisterHost.Child("m_inputTitle"), "focused", true);
                for (int i = 0; i < 3; i++) f.RegisterHost.Player.Tick();
            }
            else if (focus) f.TypeTitle("my raid"); else f.PcMade.Input.SetText("my raid");
            f.R.Key(enter);
            bool focused = movie ? Rt.ToBoolean(f.RegisterHost.Get(f.RegisterHost.Child("m_inputTitle"), "focused")) : f.PcMade.Input.Focused;
            return $"sent {f.Take().Length} boxes {f.Boxes.Count} closes {f.R.IsClosed || f.R.CloseRuns} focused {focused}";
        }
        Assert.Multiple(() =>
        {
            foreach (bool enter in new[] { true, false })
                foreach (bool focus in new[] { true, false })
                    Assert.That(Tried(false, enter, focus), Is.EqualTo(Tried(true, enter, focus)), $"enter {enter}, typing {focus}");
        });
    }
}

using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The character list movie (uicharacterlistdialog) run by its own ActionScript (needs MS2_DATA).</summary>
[NonParallelizable]
[DataFixture]
public class CharacterListTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();
    static GameTables tables { get => tablesBySet.Value; set => tablesBySet.Value = value; }
    static readonly PerDataSet<GameTables> tablesBySet = new();

    [ThreadStatic] static dynamic lastPlayer;
    static (UiHost, CharacterListController) Load(params LobbyCharacterRow[] rows) => Load(null, rows);

    static (UiHost, CharacterListController) Load(Action<CharacterListController> setup, params LobbyCharacterRow[] rows)
    {
        if (packs == null)
        {
            var d = DataSets.Dir();
            packs = TestData.Packs(d);
            src = TestData.Movies(packs);
            tables = GameTables.Shared(packs, "en");
        }
        var c = new CharacterListController();
        c.Characters.AddRange(rows);
        setup?.Invoke(c);
        var (rt, p) = src.Open(c.Movie, r => { r.Budget = 20_000_000; r.FixedWallClock = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc); });
        p.StageW = 1920; p.StageH = 1080;
        var h = new UiHost(p, c, new UiModel(tables));
        Assert.That(h.Load(), Is.True, c.Movie + " load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 60; i++) p.Tick();
        foreach (var e in rt.Errors) TestContext.WriteLine("  error: " + e);
        lastPlayer = p;
        return (h, c);
    }

    static LobbyCharacterRow Row(string name, string sn, string img) =>
        new(name, 1, 10, "Lv. 1", img, "2026/11/18", "Tria", sn);

    [Test]
    [GameData]
    public void AnEmptyListReloadsTheSelectSceneOnce()
    {
        // vfunc_28 :2296: with no character the dialog's own OnSelectCharacter("") loads the select map while the scene's fade-in
        // (m_220) is still to come; the map's load is the fade-in, so the rebuilt dialog's call finds m_220 set and does nothing
        int first = 0, again = 0;
        var (_, a) = Load(c => c.SelectCharacter += _ => first++);
        Assert.That(first, Is.EqualTo(1), "the first entry loads the select map once");
        Load(c => { c.CarryFrom(a); c.Previewed(null); c.SelectCharacter += _ => again++; });
        Assert.That(again, Is.EqualTo(0), "the rebuilt dialog does not load it again");
    }

    [TestCase("", "13", 2)]
    [TestCase("B", "", 1)]
    [TestCase("C", "11", 2)]     // name and id on different rows: the later row (uicharacterlistdialog.cpp:1362-1366)
    [TestCase("A", "13", 2)]
    [TestCase("Z", "99", 0)]
    [TestCase("", "", 0)]
    public void TheSavedRowFollowsRefreshLobby(string name, string sn, int row)
    {
        string[] names = { "A", "B", "C" }, sns = { "11", "12", "13" };
        Assert.That(CharacterListController.SavedRow(3, i => names[i], i => sns[i], name, sn), Is.EqualTo(row));
    }

    [Test]
    [GameData]
    public void TheSavedCharacterIsSelectedOnLoad()
    {
        // RefreshLobby (uicharacterlistdialog.cpp:1353-1367): the row named m_198 (option CharName) or the row with id m_1a0
        // (option CharSN, which EnterGame saves with the name cleared, gameoptionstruct.cpp:2967-2976), else the first
        string Picked(Action<CharacterListController> saved)
        {
            var got = new List<string>();
            Load(c => { saved(c); c.SelectCharacter += got.Add; }, Row("A", "11", "d.png"), Row("B", "12", "d.png"), Row("C", "13", "d.png"));
            Assert.That(got, Is.Not.Empty, "the list's load selects a row");
            return got[0];
        }
        Assert.That(Picked(c => c.SavedSn = "13"), Is.EqualTo("13"), "the saved id");
        Assert.That(Picked(c => c.SavedName = "B"), Is.EqualTo("12"), "the saved name");
        Assert.That(Picked(c => c.SavedSn = "99"), Is.EqualTo("11"), "an id no longer listed gives the first row");
    }

    [TestCase(8, 8, "107")]
    [TestCase(21, 8, "100")]
    [TestCase(21, 24, "120")]
    [GameData]
    public void ASavedCharacterPastTheRowsGivesTheFirst(int n, int rowsShown, string expected)
    {
        // RefreshLobby sets maxRow (CharMaxCount's second value) and CharacterListList.buildCharacterList builds only
        // maxRow rows; a selected index whose renderer it does not have (enableSelect false) gives getEnabledSelectIndex
        var rows = Enumerable.Range(0, n).Select(i => Row("N" + i, (100 + i).ToString(), "d.png")).ToArray();
        var got = new List<string>();
        Load(c => { c.SavedSn = (100 + n - 1).ToString(); c.CharacterRows = rowsShown; c.CharacterLimit = rowsShown; c.SelectCharacter += got.Add; }, rows);
        Assert.That(got, Is.Not.Empty);
        Assert.That(got[0], Is.EqualTo(expected));
    }

    /// <summary>The movie's list builds one renderer per shown row (maxRow, the server's second CharMaxCount value). A row past
    /// them is not on the screen for a player to click; setting the list's index there moves it but no character is selected.
    /// Showing more rows (the scripted delete run's way to reach a far character) makes the same index select its character.</summary>
    [Test]
    [GameData]
    public void OnlyAShownRowSelectsItsCharacter()
    {
        var rows = Enumerable.Range(0, 60).Select(i => Row("N" + i, (100 + i).ToString(), "d.png")).ToArray();
        var got = new List<string>();
        var (h, c) = Load(x => { x.SavedSn = "100"; x.CharacterRows = 8; x.CharacterLimit = 60; x.SelectCharacter += got.Add; }, rows);
        var list = h.Get(h.Entity, "m_charlist");
        void Click(int row)
        {
            got.Clear();
            c.Previewed(rows[Math.Max(0, c.ListIndex)].CharSN);
            c.FadeInComplete();
            h.Set(list, "selectedIndex", row);
            for (int i = 0; i < 10; i++) lastPlayer.Tick();
        }
        Click(7);
        Assert.That(got, Is.EqualTo(new[] { "107" }), "the last shown row selects its character");
        Click(57);
        Assert.That(got, Is.Empty, "a row past the shown ones selects nobody");
        Assert.That(h.Invoke(h.Entity, "getCharacterRenderer", 57), Is.Null, "and has no renderer to click");

        c.CharacterRows = ScriptedDelete.RowsToShow(57, c.CharacterRows, c.Characters.Count);
        c.RefreshLobby();
        for (int i = 0; i < 10; i++) lastPlayer.Tick();
        Click(57);
        Assert.That(got, Is.EqualTo(new[] { "157" }), "with rows for every character the far row selects its character");
    }

    /// <summary>UICharacterListDialog::OnCreatePC (@0x1418f1260, uicharacterlistdialog.cpp:1441): a game event's limit first (message
    /// 10), then the server's (message 9), else the create dialog.</summary>
    [Test]
    [GameData]
    public void CreateAsksTheEventsLimitBeforeTheServers()
    {
        int? limit = null;
        var got = new List<string>();
        var (_, c) = Load(x =>
        {
            x.CharacterLimit = 3; x.EventCharacterLimit = () => limit;
            x.CharacterLimitReached += (id, n) => got.Add(id + ":" + n); x.CreateCharacter += () => got.Add("create");
        }, Row("A", "11", "d.png"), Row("B", "12", "d.png"));
        void Create() => c.OnCallback("OnCreatePC", Array.Empty<object>());
        Create();
        limit = 2; Create();
        limit = 5; Create();
        c.CharacterLimit = 2; Create();
        Assert.That(got, Is.EqualTo(new[] { "create", "10:2", "create", "9:2" }));
    }

    [Test]
    [GameData]
    public void LobbyButtonsFadeInWithThePopup()
    {
        // LobbyDialog.popup() returns false once the root sits on the "popup" label (frame 2): the buttons' tween only
        // starts when OnLoadComplete runs with the timeline still on frame 1
        var (h, c) = Load(Row("A", "11", "d.png"));
        Assert.That(h.Get(h.Child("m_btns"), "alpha"), Is.EqualTo(1.0).Within(0.01), "Quit / Options buttons shown");
        Assert.That(h.Get(h.Entity, "m_btnShowTween"), Is.Not.Null);
    }

    [Test]
    [GameData]
    public void ANewPictureReachesItsRow()
    {
        // vfunc_ugc_1 (@0x1418ed310): updateProfile(index, GetProfileImagePath(key, 1)) on the dialog, which hands it to the
        // row's CharacterRenderer (CharacterListDialog.updateProfile -> m_charlist.getRendererAt(index).updateProfile).
        const string none = "default.png", pic = "./Custom/Download/Profile/x_1_2.png";
        var (h, c) = Load(Row("A", "11", none), Row("B", "12", none));
        string ImgPath(int i)
        {
            var r = h.Invoke(h.Entity, "getCharacterRenderer", i);
            return r == null ? "<no renderer>" : Rt.ToString(h.Get(h.Get(r, "m_profile"), "imgpath"));
        }
        TestContext.WriteLine($"before: {ImgPath(0)} | {ImgPath(1)}");
        c.OnProfileImage(12, pic);
        h.Player.Tick();
        Assert.That(c.Characters[1].ImgPath, Is.EqualTo(pic));
        Assert.That(ImgPath(1), Does.EndWith(pic));
        Assert.That(ImgPath(0), Does.Not.EndWith(pic));
    }
    [Test]
    [GameData]
    public void DoubleClickOnACharacterStartsTheGame()
    {
        // CharacterListDialog listens to m_charlist's itemDoubleClick (onDoubleClickCharacter -> clickStart -> OnGameStart, as
        // the Start button), which CLIK's CoreList raises from its renderers' doubleClick (setupRenderer: doubleClickEnabled =
        // true). The client hands WM_LBUTTONDBLCLK to the movie as a plain mouse down (@0x1422da5a0) and GFx makes the second
        // release within 300 ms at the same pixel a doubleClick (sfr_as3_17.cpp:7131-7165).
        var (h, c) = Load(Row("A", "11", "d.png"), Row("B", "12", "d.png"));
        var started = new List<string>();
        c.GameStart += started.Add;
        var p = h.Player;
        p.Clock = () => p.RT.TimerMs;   // the double click's wall clock, kept with the frames here
        var r = h.Invoke(h.Entity, "getCharacterRenderer", 1) as AsDisplayObject;
        Assert.That(r, Is.Not.Null, "row 1's renderer");
        var b = r.GetBounds(null);
        double x = b.X + b.W / 2, y = b.Y + b.H / 2;
        void Press() { p.MouseMove(x, y); p.MouseButton(true); p.MouseButton(false); }
        void Wait(double ms) { for (double t = p.RT.TimerMs + ms; p.RT.TimerMs < t;) p.Tick(); }

        // the scene's fade-in turns the input on; a click on another row selects it and turns the input off until its
        // preview's fade-in (OnSelectCharacter, FadeInComplete), so the double click is on the selected row
        var selected = new List<string>();
        c.SelectCharacter += selected.Add;
        c.Previewed("11");      // the first row's preview from the list's load
        c.FadeInComplete();
        Press();
        p.Tick();
        Assert.That(selected, Is.EqualTo(new[] { "12" }), "a click selects the row");
        c.Previewed("12");
        c.FadeInComplete();
        Wait(400);

        // two clicks 400 ms apart are two clicks
        Press();
        Wait(400);
        Assert.That(started, Is.Empty, "one click selects only");
        Press();
        p.Tick();
        Assert.That(started, Is.Empty, "clicks 400 ms apart do not start");

        // then a click within 300 ms of the last one: a double click on that row; the enter request goes once the list has popped
        // down (FUN_1418f13f0 -> HidePopups, OnEndPopdown -> FUN_1418f1790)
        Wait(200);
        Press();
        p.Tick();
        Assert.That(c.Starting, Is.True, "the double click starts the game");
        Wait(2000);
        Assert.That(started, Is.EqualTo(new[] { "12" }), "the popdown's end sends the start with that row");
    }

    [Test]
    [GameData]
    public void TheSelectedRowsArrowsTakeAMouseClick()
    {
        // CharacterRenderer.disableMouseEvent sets hitArea = m_bg; the selected row's m_moveButton arrows sit left of m_bg and
        // updateAfterStateChange registers their MOUSE_UP (onClickUpArrow / onClickDownArrow -> ExternalInterface with the
        // index). GFx lets a child interactive object hit outside the hit area take the mouse (sfr_gfx_06d.cpp:421-424).
        var (h, c) = Load(Row("A", "11", "d.png"), Row("B", "12", "d.png"), Row("C", "13", "d.png"));
        var p = h.Player;
        c.Previewed("11");
        c.FadeInComplete();
        var swaps = new List<(int, int)>();
        c.Swapped += (a, b) => swaps.Add((a, b));
        AsDisplayObject Arrow(int row, string name)
        {
            var r = h.Invoke(h.Entity, "getCharacterRenderer", row);
            return h.Get(h.Get(r, "m_moveButton"), name) as AsDisplayObject;
        }
        void Click(AsDisplayObject o)
        {
            var b = o.GetBounds(null);
            p.MouseMove(b.X + b.W / 2, b.Y + b.H / 2); p.MouseButton(true); p.MouseButton(false); p.Tick();
        }
        var down = Arrow(0, "downArrow");
        Assert.That(down, Is.Not.Null, "row 0's down arrow");
        Assert.That(down.IsVisible, Is.True, "the selected row shows its arrows");
        Click(down);
        Assert.That(swaps, Is.EqualTo(new[] { (0, 1) }), "the down arrow swaps row 0 with row 1");
        Assert.That(c.Characters.Select(r => r.CharSN), Is.EqualTo(new[] { "12", "11", "13" }));
        // the selection follows the moved row (CharacterList.swapIndex): its arrows are now row 1's
        Click(Arrow(1, "downArrow"));
        Assert.That(c.Characters.Select(r => r.CharSN), Is.EqualTo(new[] { "12", "13", "11" }));
        Click(Arrow(2, "upArrow"));
        Assert.That(c.Characters.Select(r => r.CharSN), Is.EqualTo(new[] { "12", "11", "13" }));
    }

    [Test]
    public void TheSavedOrderSortsTheCharacters()
    {
        // SortCharacters (uicharacterlistdialog.cpp:1226-1260): a character named in the saved CharList takes its place; the
        // rest follow in list order; no saved order keeps the list
        static string Sorted(string ids, params ulong[] saved)
        {
            var list = ids.Split(',').ToList();
            CharacterListController.SortCharacters(list, ulong.Parse, saved, new List<string>());
            return string.Join(",", list);
        }
        Assert.That(Sorted("1,2,3", 3, 1, 2), Is.EqualTo("3,1,2"));
        Assert.That(Sorted("1,2,3,4", 3, 1), Is.EqualTo("3,1,2,4"), "unnamed characters follow");
        Assert.That(Sorted("1,2", 9, 2, 8, 1), Is.EqualTo("2,1"), "ids no longer listed leave no gap");
        Assert.That(Sorted("1,2,3"), Is.EqualTo("1,2,3"), "no saved order");
    }

    [Test]
    [GameData]
    public void AFailedStartPopsTheListUpAgain()
    {
        // ShowPopup (uicharacterlistdialog.cpp:1571-1579), from a refused start (vfunc_79 case 0xe), an enter that was not
        // sent (FUN_1418f1790) and the failed connect box's OK (UISceneLobbySelect::vfunc_64): the movie's popup and the
        // input on, so the same row can be started again
        var (h, c) = Load(Row("A", "11", "d.png"), Row("B", "12", "d.png"));
        var started = new List<string>();
        c.GameStart += started.Add;
        var p = h.Player;
        c.Previewed("11");
        c.FadeInComplete();
        string Label() => Rt.ToString(h.Get(h.Entity, "currentLabel"));
        string up = Label();
        h.Invoke(h.Entity, "onEnterKey");
        for (int i = 0; i < 240 && started.Count == 0; i++) p.Tick();
        Assert.That(started, Is.EqualTo(new[] { "11" }));
        for (int i = 0; i < 60; i++) p.Tick();
        string down = Label();
        Assert.That(c.InputOn, Is.False, "popped down, no input while the start is out");

        c.ShowPopup();
        for (int i = 0; i < 120; i++) p.Tick();
        TestContext.WriteLine($"labels: up '{up}', after the start '{down}', after ShowPopup '{Label()}'");
        Assert.That(c.InputOn, Is.True, "the list takes the mouse again");
        Assert.That(Label(), Is.EqualTo(up), "the movie is popped up again");
        Assert.That(c.Starting, Is.False);

        h.Invoke(h.Entity, "onEnterKey");
        for (int i = 0; i < 240 && started.Count == 1; i++) p.Tick();
        Assert.That(started, Is.EqualTo(new[] { "11", "11" }), "Start works again after the failure");
    }

    [Test]
    [GameData]
    public void ARowClickAfterStartDoesNothing()
    {
        // OnGameStart -> FUN_1418f13f0 (uicharacterlistdialog.cpp:1470-1499): HidePopups (popdown, mouseChildren off) and m_1d4 =
        // 0x620000c; OnSelectCharacter returns while m_1d4 is set with a character chosen (:2271-2276). The enter request goes
        // only at the popdown's end (OnEndPopdown :1654 -> FUN_1418f1790 -> EnterGame), once.
        var (h, c) = Load(Row("A", "11", "d.png"), Row("B", "12", "d.png"));
        var started = new List<string>();
        var selected = new List<string>();
        c.GameStart += started.Add;
        c.SelectCharacter += selected.Add;
        var p = h.Player;
        c.Previewed("11");
        c.FadeInComplete();
        Assert.That(c.InputOn, Is.True, "the list takes the mouse before Start");
        Assert.That(c.Occupied, Is.False, "ours: a language switch may build the scene again");

        h.Invoke(h.Entity, "onEnterKey");   // Enter: onEnterKey -> clickStart -> OnGameStart("11")
        p.Tick();
        Assert.That(c.Starting, Is.True, "Start took the selected row");
        Assert.That(c.Occupied, Is.True, "ours: not under a start");
        Assert.That(c.InputOn, Is.False, "HidePopups turned the list's mouse off");
        Assert.That(started, Is.Empty, "nothing is sent before the popdown ends");

        // the movie's OnSelectCharacter for the other row (a click that reached the list) is refused while m_1d4 is set. The click
        // itself is kept from the movie by the scene (the view takes no mouse while the input is off): the runtime's hit test
        // still reaches a child under a root with mouseChildren and mouseEnabled off (as3-runtime-gaps.md)
        Assert.That(c.OnCallback("OnSelectCharacter", new object[] { "12" }), Is.True);
        Assert.That(selected, Is.Empty, "no selection after Start");

        for (int i = 0; i < 240 && started.Count == 0; i++) p.Tick();
        Assert.That(started, Is.EqualTo(new[] { "11" }), "the popdown's end sends the start once, with the started row");
        for (int i = 0; i < 60; i++) p.Tick();
        Assert.That(started, Has.Count.EqualTo(1));
        Assert.That(c.InputOn, Is.False, "the input stays off after the request (only a failed EnterGame shows the list again)");
    }

    [Test]
    [GameData]
    public void ATooLongNameGetsTheRenameBoxInsteadOfTheStart()
    {
        // FUN_1418f13f0 (uicharacterlistdialog.cpp:1472-1490): with m_1e8 set and the checker's 2 (too long) the rename box
        // opens with the character id and the start ends: no popdown and no enter request
        var boxes = new List<Ms2.Ui.Hud.MessageBoxData>();
        var started = new List<string>();
        var (h, c) = Load(c =>
        {
            c.CheckNames = true;
            c.CheckName = n => n.Length > 12 ? InvalidNameRename.TooLong : 0;
            c.ShowRenameBox = boxes.Add;
            c.GameStart += started.Add;
        }, Row("Abcdefghijklm", "11", "d.png"), Row("Short", "12", "d.png"));
        var p = h.Player;
        c.Previewed("11");
        c.FadeInComplete();
        h.Invoke(h.Entity, "onEnterKey");
        for (int i = 0; i < 240; i++) p.Tick();
        Assert.That(boxes, Has.Count.EqualTo(1));
        Assert.That((boxes[0].Type, boxes[0].Extra, boxes[0].ArgLong(0, 0)), Is.EqualTo((10, InvalidNameRename.Tag, 11L)));
        Assert.That(started, Is.Empty, "no enter request");
        Assert.That(c.Starting, Is.False);
        // the movie turns the list's mouse off on Enter itself (no HidePopups ran); the box's cancel (FUN_1418f20d0) turns it on again
        c.RenameCancelled();
        Assert.That(c.InputOn, Is.True, "the cancel gives the list its input");

        // the other row's name passes: the start goes on
        Assert.That(c.OnCallback("OnGameStart", new object[] { "12" }), Is.True);
        for (int i = 0; i < 240 && started.Count == 0; i++) p.Tick();
        Assert.That(started, Is.EqualTo(new[] { "12" }));
        Assert.That(boxes, Has.Count.EqualTo(1));
    }

    [Test]
    [GameData]
    public void WithoutTheListsFlagTheNameIsNotChecked()
    {
        var boxes = new List<Ms2.Ui.Hud.MessageBoxData>();
        var started = new List<string>();
        var (h, c) = Load(c =>
        {
            c.CheckName = _ => InvalidNameRename.TooLong;
            c.ShowRenameBox = boxes.Add;
            c.GameStart += started.Add;
        }, Row("Abcdefghijklm", "11", "d.png"));
        c.Previewed("11");
        c.FadeInComplete();
        h.Invoke(h.Entity, "onEnterKey");
        for (int i = 0; i < 240 && started.Count == 0; i++) h.Player.Tick();
        Assert.That(started, Is.EqualTo(new[] { "11" }));
        Assert.That(boxes, Is.Empty);
    }

    [Test]
    [GameData]
    public void TheRenameAnswerRenamesTheRowOrShowsItsText()
    {
        // vfunc_79 case 0xc type 7 (:605-633): code 1 sets the name and the movie's updateCharacterName(index, name); any other
        // code shows its text in a plain box with no listener; the input comes on either way
        var boxes = new List<Ms2.Ui.Hud.MessageBoxData>();
        var (h, c) = Load(c => c.ShowRenameBox = boxes.Add, Row("A", "11", "d.png"), Row("Abcdefghijklm", "12", "d.png"));
        c.Previewed("11");
        c.FadeInComplete();
        c.OnNameChanged(1, "12", "Neu");
        Assert.That(c.Characters[1].CharName, Is.EqualTo("Neu"));
        string MovieName(int i) => Rt.ToString(h.Get(h.Get(h.Invoke(h.Entity, "getCharacterRenderer", i), "m_name"), "text"));
        Assert.That(MovieName(1), Is.EqualTo("Neu"), "the movie's row");
        Assert.That(MovieName(0), Is.EqualTo("A"));
        Assert.That(boxes, Is.Empty);
        c.OnNameChanged(2, "12", "Taken");
        string taken = InvalidNameRename.AnswerText(2, "Taken", Ms2.Ui.Hud.MessageBoxData.Common);
        Assert.That(taken, Does.StartWith("<"), "common string 0x2a by key: " + taken);
        Assert.That(boxes.Select(b => (b.Type, b.Msg, b.Extra, b.Listener == null)), Is.EqualTo(new[] { (0, taken, "", true) }));
        Assert.That(c.Characters[1].CharName, Is.EqualTo("Neu"), "a refused name leaves the row");
        Assert.That(c.InputOn, Is.True);
    }

    [Test]
    [GameData]
    public void AStartDuringASelectionGoesOnAfterThePreview()
    {
        // FUN_1418f13f0 under m_180 (a selection being handled): no HidePopups, m_1d4 = 0x620000c. The preview of the new select map
        // (PreviewCharacter -> FUN_1418f1d00) runs it again: the popdown, then the enter at its end. The host builds the dialog
        // again over the map load, so the game start is carried with it (CarryFrom).
        var (_, a) = Load(Row("A", "11", "d.png"), Row("B", "12", "d.png"));
        a.Previewed("11");
        a.FadeInComplete();
        Assert.That(a.OnCallback("OnSelectCharacter", new object[] { "12" }), Is.True);
        Assert.That(a.Selecting, Is.True);
        Assert.That(a.Occupied, Is.True, "ours: no language switch builds the scene again under a selection");
        Assert.That(a.OnCallback("OnGameStart", new object[] { "12" }), Is.True);
        Assert.That(a.Starting, Is.True, "the start waits for the preview");
        var started = new List<string>();
        var (h, b) = Load(c => { c.CarryFrom(a); c.Previewed("12"); c.GameStart += started.Add; }, Row("A", "11", "d.png"), Row("B", "12", "d.png"));
        TestContext.WriteLine($"popdown state: label {Rt.ToString(h.Get(h.Entity, "currentLabel"))} frame {h.Get(h.Entity, "currentFrame")}");
        b.ResumeGameStart();
        Assert.That(b.InputOn, Is.False, "HidePopups after the preview");
        for (int i = 0; i < 240 && started.Count == 0; i++) h.Player.Tick();
        TestContext.WriteLine($"after: label {Rt.ToString(h.Get(h.Entity, "currentLabel"))} frame {h.Get(h.Entity, "currentFrame")}");
        Assert.That(started, Is.EqualTo(new[] { "12" }), "the popdown's end sends the start");
    }

    [Test]
    [GameData]
    public void ASelectionCarriesItsRowOverTheMapLoadAfterTheOldMovieIsGone()
    {
        // OnSelectCharacter loads the select map again and the host builds the dialog anew from the old one's state (CarryFrom). The
        // old window is freed by then and its movie released: the list's own selectedIndex reads -1, but the dialog still holds
        // the selected character (m_188), so the rebuilt list selects that row, not none (which fell back to the first row and
        // selected the first character again).
        var rows = new[] { Row("A", "11", "d.png"), Row("B", "12", "d.png"), Row("C", "13", "d.png") };
        var (h, a) = Load(rows);
        a.Previewed("11");
        a.FadeInComplete();
        Assert.That(a.OnCallback("OnSelectCharacter", new object[] { "13" }), Is.True);
        h.Release();
        Assert.That(a.ListIndex, Is.EqualTo(-1), "the released movie has no list");
        var (_, b) = Load(c => { c.CarryFrom(a); c.Previewed("13"); }, rows);
        Assert.That(b.KeepRow, Is.EqualTo(2), "the row of the selected character");
        Assert.That(b.ListIndex, Is.EqualTo(2), "the rebuilt list has it selected");
    }

    // ---- the server list button (OnSceneLobbyServer, FUN_1418f11c0, OnEndPopdown) ---------------------------------------

    /// <summary>A mouse click on the dialog's m_serverlist button (m_content.m_serverlist; onClickServerlist -> OnSceneLobbyServer).</summary>
    static void ClickServerList(UiHost h, string name = "m_serverlist", string parent = "m_content")
    {
        var button = h.Child(name, h.Child(parent)) as AsDisplayObject;
        Assert.That(button, Is.Not.Null, "the server list button");
        var b = button.GetBounds(null);
        var p = h.Player;
        p.MouseMove(b.X + b.W / 2, b.Y + b.H / 2);
        p.MouseButton(true);
        p.MouseButton(false);
        p.Tick();
    }

    sealed class Leaves
    {
        public int Server, Login, Other;
        public Leaves(CharacterListController c)
        {
            c.ExitToServerList += () => Server++;
            c.QuitToLogin += () => Login++;
            c.EndPopdown += () => Other++;
        }
    }

    [Test]
    [GameData]
    public void TheServerListButtonGoesToTheServerListWhenThePopdownEnds()
    {
        // The KMS client's platform has vfunc_1 4, so FUN_1418f11c0 (uicharacterlistdialog.cpp:1432-1440) pops the list down with
        // m_1d4 = 0x620001a, and the popdown's end sends RequestServerList and goes to the server scene (OnEndPopdown :1644-1648).
        var (h, c) = Load(Row("A", "11", "d.png"), Row("B", "12", "d.png"));
        var left = new Leaves(c);
        c.Previewed("11");
        c.FadeInComplete();
        ClickServerList(h);
        Assert.That(c.InputOn, Is.False, "HidePopups turned the list's mouse off");
        Assert.That(left.Server, Is.EqualTo(0), "nothing goes before the popdown ends");
        Assert.That(c.Occupied, Is.True, "ours: no language switch builds the scene again on the way out");
        for (int i = 0; i < 240 && left.Server == 0; i++) h.Player.Tick();
        Assert.That(left.Server, Is.EqualTo(1), "the popdown's end goes to the server list");
        Assert.That(left.Login, Is.EqualTo(0), "not the login scene's quit");
        Assert.That(left.Other, Is.EqualTo(0), "not a plain popdown end");
    }

    [Test]
    [GameData]
    public void WithoutThePlatformsServerListTheButtonQuitsToTheLoginScene()
    {
        // vfunc_1 0 (the Tencent platform): m_1d4 = 0x6200009, whose popdown end is QuitAndDisconnect (:1656-1658, :1665-1681)
        var (h, c) = Load(c => c.ServerListScene = false, Row("A", "11", "d.png"));
        var left = new Leaves(c);
        c.Previewed("11");
        c.FadeInComplete();
        Assert.That(c.OnCallback("OnSceneLobbyServer", Array.Empty<object>()), Is.True);
        for (int i = 0; i < 240 && left.Login == 0; i++) h.Player.Tick();
        Assert.That((left.Server, left.Login, left.Other), Is.EqualTo((0, 1, 0)));
    }

    [Test]
    [GameData("gms2")]
    public void GlobalDataShowsTheRegionButtonInTheServerButtonsPlace()
    {
        var (h, c) = Load(c => (c.RegionListEnabled, c.ServerListEnabled) = CharacterListController.ListButtonsFor(LobbyFeatures.RegionOf(packs),
            LobbyFeatures.IsEnabled(packs, "Develop")), Row("A", "11", "d.png"));
        bool Shown(string name, string parent) => Rt.ToBoolean(h.Get(h.Child(name, h.Child(parent)), "visible"));
        Assert.That((Shown("m_regionlist", "m_btns"), Shown("m_serverlist", "m_content")), Is.EqualTo((true, false)));
        // the player's way back to the server list: the region button's click runs the server button's handler
        var left = new Leaves(c);
        c.Previewed("11");
        c.FadeInComplete();
        ClickServerList(h, "m_regionlist", "m_btns");
        for (int i = 0; i < 240 && left.Server == 0; i++) h.Player.Tick();
        Assert.That((left.Server, left.Login, left.Other), Is.EqualTo((1, 0, 0)));
    }

    [Test]
    public void OnlyGlobalDataHasTheRegionButton()
    {
        Assert.That(CharacterListController.ListButtonsFor(2, true), Is.EqualTo(((bool?)true, false)));
        Assert.That(CharacterListController.ListButtonsFor(2, false), Is.EqualTo(((bool?)false, false)));
        foreach (int region in new[] { 0, 1, 3 })
            Assert.That(CharacterListController.ListButtonsFor(region, true), Is.EqualTo(((bool?)null, true)), "region " + region);
    }

    /// <summary>Every region the data can name (GameOptionLocale.RegionId): only CN, the Tencent platform, quits to the login scene.</summary>
    [TestCase("KR", true)]
    [TestCase("JP", true)]
    [TestCase("NA", true)]
    [TestCase("CN", false)]
    public void TheRegionsPlatformPicksTheServerListButtonsScene(string region, bool serverScene)
    {
        Assert.That(CharacterListController.ServerListSceneFor(Ms2.Formats.Options.GameOptionLocale.RegionId(region)), Is.EqualTo(serverScene));
    }

    [Test]
    [GameData]
    public void AServerListClickDuringASelectionGoesOnAfterThePreview()
    {
        // FUN_1418f11c0 under m_180 sets m_1d4 without HidePopups; the preview's FUN_1418f1d00 runs it again for 0x620001a
        // (:1624-1626): the popdown, then the server list at its end
        var (h, c) = Load(Row("A", "11", "d.png"), Row("B", "12", "d.png"));
        var left = new Leaves(c);
        c.Previewed("11");
        c.FadeInComplete();
        Assert.That(c.OnCallback("OnSelectCharacter", new object[] { "12" }), Is.True);
        Assert.That(c.Selecting, Is.True);
        Assert.That(c.OnCallback("onClickRegionList", Array.Empty<object>()), Is.True);
        for (int i = 0; i < 240; i++) h.Player.Tick();
        Assert.That(left.Server, Is.EqualTo(0), "no popdown while the selection is handled");
        c.Previewed("12");
        Assert.That(c.InputOn, Is.False, "HidePopups after the preview");
        for (int i = 0; i < 240 && left.Server == 0; i++) h.Player.Tick();
        Assert.That((left.Server, left.Login, left.Other), Is.EqualTo((1, 0, 0)));
    }

    // ---- the character delete (UICharacterListDialog::OnCharacterListPacket modes 2, 5, 6; ShowDeleteError) ----------

    /// <summary>ShowDeleteError (@0x1418f47e0, :1959-1977): the client's string for each code; any other is s_char_err_destroy
    /// with the code (BlockFormat(0x17, err)).</summary>
    static readonly Dictionary<int, string> DeleteErrorKeys = new()
    {
        [1] = "s_char_err_already_destroy", [2] = "s_char_err_exist_ugc_map", [3] = "s_char_err_guild_master",
        [4] = "s_char_err_guild", [5] = "s_char_err_ugc_market", [6] = "s_char_err_black_market_count",
        [7] = "s_char_err_unread_mail", [8] = "s_char_err_no_destroy_wait", [9] = "s_char_err_meso_market_count",
        [11] = "s_char_err_wedding",
    };

    /// <summary>The codes run: the server's set (CharacterDeleteError 1-11 and 255), and codes the client has no text for.</summary>
    static readonly int[] DeleteCodes = { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 255, -1 };

    static string Key(string k) => "<" + k + ">" + (k is "s_char_err_destroy" or "s_char_err_next_delete_char_date" or "s_char_delete_waiting"
        or "s_char_ask_revival_char" or "s_char_ask_delete_final" ? "{0}" : "");

    static string ExpectedError(int code) =>
        DeleteErrorKeys.TryGetValue(code, out var k) ? Key(k) : "<s_char_err_destroy>" + ((uint)code).ToString(System.Globalization.CultureInfo.InvariantCulture);

    sealed class DeleteRig
    {
        public UiHost H; public CharacterListController C;
        public long Now = 1_800_000_000, Tick = 1_000_000;
        public readonly List<(string Text, int Type, string Tag)> Boxes = new();
        public readonly List<string> Deletes = new(), Cancels = new(), Finals = new();
        public object Renderer(int i) => H.Invoke(H.Entity, "getCharacterRenderer", i);
        public bool DeleteShown(int i) => Rt.ToBoolean(H.Get(H.Get(Renderer(i), "m_delete"), "visible"));
        public string DeleteLabel(int i) => Rt.ToString(H.Get(H.Get(H.Get(Renderer(i), "m_delete"), "m_label"), "text"));
        public bool FinalShown(int i) => Rt.ToBoolean(H.Get(H.Get(Renderer(i), "m_finalDelete"), "visible"));
        public string Sn(int i) => Rt.ToString(H.Get(H.Get(Renderer(i), "data"), "charSN"));
        /// <summary>The movie list's rows that hold a character (the list fills up to maxRow with empty slots).</summary>
        public int Rows
        {
            get
            {
                var dp = H.Get(H.Get(H.Entity, "m_charlist"), "dataProvider");
                int n = (int)Rt.ToNumber(H.Get(dp, "length")), full = 0;
                for (int i = 0; i < n; i++)
                    if (H.Get(dp, i.ToString(System.Globalization.CultureInfo.InvariantCulture)) is { } row && Rt.ToString(H.Get(row, "charSN")) is { Length: > 0 } sn && sn != "undefined") full++;
                return full;
            }
        }
    }

    Func<string, string> savedCommon;
    [SetUp] public void CommonKeys() { savedCommon = Ms2.Ui.Hud.MessageBoxData.CommonByKey; Ms2.Ui.Hud.MessageBoxData.CommonByKey = Key; }
    [TearDown] public void RestoreCommon() => Ms2.Ui.Hud.MessageBoxData.CommonByKey = savedCommon;

    static DeleteRig LoadDelete(params LobbyCharacterRow[] rows)
    {
        var rig = new DeleteRig();
        var (h, c) = Load(c =>
        {
            c.ServerNow = () => rig.Now;
            c.ServerTick = () => rig.Tick;
            c.DateText = unix => "date" + unix;
            c.ShowBox = (text, type, tag) => rig.Boxes.Add((text, type, tag));
            c.DeleteRequest += rig.Deletes.Add;
            c.CancelDeleteRequest += rig.Cancels.Add;
            c.FinalDeleteRequest += rig.Finals.Add;
        }, rows);
        rig.H = h; rig.C = c;
        c.Previewed(rows.Length > 0 ? rows[0].CharSN : null);
        c.FadeInComplete();
        return rig;
    }

    [Test]
    [GameData]
    public void EveryDeleteErrorShowsItsTextAndKeepsTheList()
    {
        // modes 2 (DeleteEntry), 5 (BeginDelete) and 6 (CancelDelete) with each code: one plain box (type 0, no tag) with the
        // code's text, the two characters still in the dialog and the movie, and the row in no delete state. Mode 5's code 10 is
        // s_char_err_next_delete_char_date with the time (FUN_14083bdc0); in modes 2 and 6 code 10 has no text of its own.
        var rig = LoadDelete(Row("A", "11", "d.png"), Row("B", "12", "d.png"));
        var c = rig.C;
        int runs = 0;
        foreach (int mode in new[] { 2, 5, 6 })
            foreach (int code in DeleteCodes)
            {
                rig.Boxes.Clear();
                if (mode == 2) Assert.That(c.OnDeleteEntry(code, "11"), Is.EqualTo(-1));
                else if (mode == 5) c.OnBeginDelete("11", code, rig.Now + 3600);
                else c.OnCancelDelete("11", code);
                string want = mode == 5 && code == 10 ? "<s_char_err_next_delete_char_date>date" + (rig.Now + 3600) : ExpectedError(code);
                Assert.That(rig.Boxes, Is.EqualTo(new[] { (want, 0, "") }), $"mode {mode} code {code}");
                Assert.That(c.Characters.Select(r => r.CharSN), Is.EqualTo(new[] { "11", "12" }), $"mode {mode} code {code}: the list");
                Assert.That(rig.Rows, Is.EqualTo(2), $"mode {mode} code {code}: the movie's rows");
                Assert.That(rig.DeleteShown(0), Is.False, $"mode {mode} code {code}: the row's delete state");
                Assert.That(c.DeleteTimeOf("11"), Is.Zero);
                runs++;
            }
        TestContext.WriteLine($"delete errors: {runs} answers checked ({DeleteCodes.Length} codes x 3 modes)");
    }

    [Test]
    [GameData]
    public void ARefusedDeleteOfAWaitingCharacterStopsItsCountdown()
    {
        // mode 2 with an error for a character in its wait (:952-958): its seconds are zeroed (FUN_1418e9ed0(0)), the error
        // shown, and SetDeleteState takes it off the pending list and puts the row back to no delete state; the delete time stays
        var rig = LoadDelete(Row("A", "11", "d.png") with { DeleteTime = 1_800_000_000 + 7200 }, Row("B", "12", "d.png"));
        Assert.That(rig.DeleteShown(0), Is.True);
        Assert.That(rig.C.PendingDeletes, Is.EqualTo(new[] { "11" }));
        rig.C.OnDeleteEntry(7, "11");
        Assert.That(rig.Boxes, Is.EqualTo(new[] { (Key("s_char_err_unread_mail"), 0, "") }));
        Assert.That(rig.C.PendingDeletes, Is.Empty);
        Assert.That(rig.DeleteShown(0), Is.False);
        Assert.That(rig.C.DeleteSecondsLeft("11"), Is.Zero);
        Assert.That(rig.C.DeleteTimeOf("11"), Is.EqualTo(1_800_000_000 + 7200));
    }

    [Test]
    [GameData]
    public void TheDeleteBoxNeedsTheCharactersName()
    {
        // OnMessage "deletePC,<typed>" (:745-762): MyPC's name, any case, sends CharacterManagement 2 once (m_1d8) until the answer;
        // another name, or none, shows s_char_err_delete_name; a cancel closes the box only
        var rig = LoadDelete(Row("Ara", "11", "d.png"), Row("B", "12", "d.png"));
        var c = rig.C;
        c.OnMessageBox(null, 1, "deletePC,Ara");
        Assert.That(rig.Deletes, Is.Empty, "cancel");
        c.OnMessageBox(null, 0, "deletePC,Bra");
        c.OnMessageBox(null, 0, "deletePC,");
        Assert.That(rig.Boxes, Is.EqualTo(new[] { (Key("s_char_err_delete_name"), 0, ""), (Key("s_char_err_delete_name"), 0, "") }));
        c.OnMessageBox(null, 0, "deletePC,aRA");
        c.OnMessageBox(null, 0, "deletePC,Ara");
        Assert.That(rig.Deletes, Is.EqualTo(new[] { "11" }), "sent once while unanswered");
        c.OnDeleteEntry(7, "11");
        c.OnMessageBox(null, 0, "deletePC,Ara");
        Assert.That(rig.Deletes, Is.EqualTo(new[] { "11", "11" }), "the answer lets the next one go");
    }

    [Test]
    [GameData]
    public void InStreamerModeTheListDrawsLabelsAndStillWorksWithTheRealNames()
    {
        // the rows keep the real names (the scene used to put the label in them): the delete box takes the typed name, the saved name
        // selects its row and the rename check sees the long name, while the rows, the boxes and a new name are drawn as labels
        var rig = LoadDelete(Row("Ara", "11", "d.png"), Row("Bra", "12", "d.png"), Row("Abcdefghijklm", "13", "d.png"));
        var (c, h) = (rig.C, rig.H);
        var rename = new List<Ms2.Ui.Hud.MessageBoxData>();
        c.CheckNames = true;
        c.CheckName = n => n.Length > 12 ? InvalidNameRename.TooLong : 0;
        c.ShowRenameBox = rename.Add;
        c.Model.StreamerMode = () => true;
        c.RefreshLobby();
        h.Player.Tick();
        string Drawn(int i) => Rt.ToString(h.Get(h.Get(rig.Renderer(i), "m_name"), "text"));
        Assert.That(new[] { Drawn(0), Drawn(1), Drawn(2) }, Is.EqualTo(new[] { "Player 1", "Player 2", "Player 3" }));
        Assert.That(c.ShownCharacterName("Bra"), Is.EqualTo("Player 2"), "the name in the delete box's text");
        Assert.That(c.Characters.Select(r => r.CharName), Is.EqualTo(new[] { "Ara", "Bra", "Abcdefghijklm" }));

        // the delete: the real name or the label the box asks with, never another row's
        c.Previewed("12");
        foreach (string typed in new[] { "Ara", "Player 1", "Player" }) c.OnMessageBox(null, 0, "deletePC," + typed);
        Assert.That(rig.Deletes, Is.Empty);
        foreach (string typed in new[] { "bra", "Player 2" })
        {
            c.OnMessageBox(null, 0, "deletePC," + typed);
            c.OnDeleteEntry(7, "12");
        }
        Assert.That(rig.Deletes, Is.EqualTo(new[] { "12", "12" }));

        // the final delete and the restore ask with the label
        rig.Boxes.Clear();
        c.OnCallback("onClickFinalDelete", new object[] { "12" });
        c.OnCallback("onClickRevivalChar", new object[] { "12" });
        Assert.That(rig.Boxes, Is.EqualTo(new[] { ("<s_char_ask_delete_final>Player 2", 1, "finalDelete,12"), ("<s_char_ask_revival_char>Player 2", 1, "revivalChar,12") }));

        // the start's check sees the long name; the new name goes in the row and is not drawn
        c.OnCallback("OnGameStart", new object[] { "13" });
        Assert.That(rename, Has.Count.EqualTo(1));
        c.OnNameChanged(1, "13", "Neu");
        Assert.That(c.Characters[2].CharName, Is.EqualTo("Neu"));
        Assert.That(Drawn(2), Does.StartWith("Player "));
        Assert.That(h.Player.RT.Errors, Is.Empty);
    }

    [Test]
    [GameData]
    public void ADeleteGoesFromTheListAndTheMovie()
    {
        // mode 2 error 0 (:944-950): EraseCharacter, then CharacterRemoved: the movie's deleteCharacter(index), the input on; no box
        var rig = LoadDelete(Row("A", "11", "d.png"), Row("B", "12", "d.png"));
        bool emptied = false;
        rig.C.ListEmptied += () => emptied = true;
        Assert.That(rig.C.OnDeleteEntry(0, "11"), Is.EqualTo(0));
        Assert.That(rig.Boxes, Is.Empty);
        Assert.That(rig.C.Characters.Select(r => r.CharSN), Is.EqualTo(new[] { "12" }));
        Assert.That(rig.Rows, Is.EqualTo(1));
        Assert.That(rig.Sn(0), Is.EqualTo("12"));
        Assert.That(rig.C.InputOn, Is.True);
        Assert.That(emptied, Is.False);
        rig.C.OnDeleteEntry(0, "12");
        Assert.That(rig.Rows, Is.Zero);
        Assert.That(emptied, Is.True, "the last one clears the preview");
    }

    [Test]
    [GameData]
    public void TheDeleteWaitCountsDownThenOffersTheFinalDelete()
    {
        // mode 5 error 0 (:970-986): FUN_1418e9fa0(time) and requestDelete(index, seconds), the renderer in the wait state on the
        // pending list; vfunc_15 writes s_char_delete_waiting with the time left each frame and at 0 invokes readyDelete (the final
        // delete and restore buttons). OnGameStart refuses a character with a delete time (:2259).
        var rig = LoadDelete(Row("A", "11", "d.png"), Row("B", "12", "d.png"));
        var c = rig.C;
        Ms2.Ui.Hud.MessageBoxData.CommonByKey = k => k switch
        {
            "s_char_delete_waiting" => "wait {0}", "s_common_hour_min" => "{0}h{1}m", "s_common_min_sec" => "{0}m{1}s",
            "s_common_sec" => "{0}s", "s_common_min" => "{0}m", "s_common_hour" => "{0}h", _ => Key(k),
        };
        c.OnBeginDelete("11", 0, rig.Now + 90_060);
        Assert.That(rig.Boxes, Is.Empty);
        Assert.That(rig.DeleteShown(0), Is.True, "the wait state");
        Assert.That(rig.FinalShown(0), Is.False);
        Assert.That(c.PendingDeletes, Is.EqualTo(new[] { "11" }));
        c.Tick();
        Assert.That(rig.DeleteLabel(0), Is.EqualTo("wait 25h1m"));
        rig.Tick += 90_000_000;
        c.Tick();
        Assert.That(rig.DeleteLabel(0), Is.EqualTo("wait 1m0s").Or.EqualTo("wait 1m"));
        Assert.That(c.OnCallback("OnGameStart", new object[] { "11" }), Is.False, "no game start while deleting");
        Assert.That(c.Starting, Is.False);
        rig.Tick += 60_000;
        c.Tick();
        Assert.That(c.PendingDeletes, Is.Empty);
        Assert.That(rig.FinalShown(0), Is.True, "readyDelete: the final delete button");

        // the ready state's buttons ask first (type 1 boxes); the final delete's OK sends CharacterManagement 4 once
        rig.H.Invoke(rig.Renderer(0), "onClickFinalDelete", (object)null);
        Assert.That(rig.Boxes, Is.EqualTo(new[] { ("<s_char_ask_delete_final>A", 1, "finalDelete,11") }));
        c.OnMessageBox(null, 1, "finalDelete,11");
        Assert.That(rig.Finals, Is.Empty, "cancel");
        c.OnMessageBox(null, 0, "finalDelete,11");
        c.OnMessageBox(null, 0, "finalDelete,11");
        Assert.That(rig.Finals, Is.EqualTo(new[] { "11" }));
        rig.Boxes.Clear();
        rig.H.Invoke(rig.Renderer(0), "onClickRevivalChar", (object)null);
        Assert.That(rig.Boxes, Is.EqualTo(new[] { ("<s_char_ask_revival_char>A", 1, "revivalChar,11") }));
        c.OnMessageBox(null, 0, "revivalChar,11");
        Assert.That(rig.Cancels, Is.EqualTo(new[] { "11" }), "the restore's OK sends CharacterManagement 3");
        c.OnDeleteEntry(0, "11");
        Assert.That(c.Characters.Select(r => r.CharSN), Is.EqualTo(new[] { "12" }));
    }

    [Test]
    [GameData]
    public void TheWaitsCancelButtonEndsTheWait()
    {
        // the wait state's cancel button (onClickCancelDelete :2314): CancelDelete zeroes the seconds and sends
        // CharacterManagement 3; mode 6 error 0 (:1006-1013) clears the delete time and puts the row back (SetDeleteState)
        var rig = LoadDelete(Row("A", "11", "d.png") with { DeleteTime = 1_800_000_000 + 600 }, Row("B", "12", "d.png"));
        var c = rig.C;
        Assert.That(rig.DeleteShown(0), Is.True, "a listed character with a delete time loads in its wait (waitDelTime)");
        Assert.That(rig.FinalShown(0), Is.False);
        rig.H.Invoke(rig.Renderer(0), "onClickCancelDelete", (object)null);
        Assert.That(rig.Cancels, Is.EqualTo(new[] { "11" }));
        Assert.That(c.DeleteSecondsLeft("11"), Is.Zero);
        c.OnCancelDelete("11", 0);
        Assert.That(rig.DeleteShown(0), Is.False);
        Assert.That(c.PendingDeletes, Is.Empty);
        Assert.That(c.DeleteTimeOf("11"), Is.Zero);
        Assert.That(c.OnCallback("OnGameStart", new object[] { "11" }), Is.True, "the game start is back");
    }

    [Test]
    [GameData]
    public void ACharacterPastItsWaitLoadsReadyForTheFinalDelete()
    {
        // waitDelTime 0 (FUN_1418e9fa0 of a past time): the renderer's requestDelete(0) is the ready state; nothing pending
        var rig = LoadDelete(Row("A", "11", "d.png") with { DeleteTime = 1_800_000_000 - 5 });
        Assert.That(rig.DeleteShown(0), Is.True);
        Assert.That(rig.FinalShown(0), Is.True);
        Assert.That(rig.C.PendingDeletes, Is.Empty);
        Assert.That(rig.C.OnCallback("OnGameStart", new object[] { "11" }), Is.False);
    }

    [Test]
    [GameData]
    public void EveryDeleteStringIsInTheData()
    {
        // the keys the delete flow shows, in this data's common strings. The GMS2 data's stringcommon has no s_char_err_wedding
        // (KMS2 and KMS2_DEV have every key): that code's box is empty there, as GetStringCommonByKey finds nothing
        Load();
        var common = new Ms2.Formats.World.GameStrings(packs, "en").Common();
        var keys = DeleteErrorKeys.Values.Concat(new[] { "s_char_err_destroy", "s_char_err_next_delete_char_date", "s_char_err_delete_name",
            "s_char_delete_waiting", "s_char_ask_delete_final", "s_char_ask_revival_char", "s_char_ask_delete", "s_char_ask_delete_with_wait",
            "s_char_ask_delete_confirm_checkbox" }).ToArray();
        var missing = keys.Where(k => string.IsNullOrEmpty(common(k))).ToArray();
        TestContext.WriteLine($"delete strings: {keys.Length} keys, {missing.Length} missing: {string.Join(", ", missing)}");
        Assert.That(missing, Is.SubsetOf(new[] { "s_char_err_wedding" }));
        if (common("s_char_ask_delete") is { } ask && ask.Contains("{0}") == false) Assert.Fail("s_char_ask_delete has no name argument");
    }

    [TestCase(true)]
    [TestCase(false)]
    [GameData]
    public void TheHealthAdviceStandsWithTheChineseRegionOnly(bool advice)
    {
        // OnLoadComplete :712 calls attachHealthGameCN with region 3; the movie hides the advice in its configUI
        var opened = new List<string>();
        var (h, c) = Load(x => { x.HealthAdvice = advice; x.ConstantText = key => "https://example.org/" + key; }, Row("A", "11", "d.png"));
        object shown = h.Get(h.Get(h.Entity, "m_healthGameCN"), "visible");
        if (shown is bool on) Assert.That(on, Is.EqualTo(advice));
        else Assert.That(DataSets.Name, Is.Not.EqualTo("cms2"), "the Chinese movie has the clip");   // the GMS2 movie has none
        h.Model.OpenExternalWeb = opened.Add;
        foreach (var name in new[] { "onClickUserConsultation", "onClickUserPrivacyPolicy", "onClickThirdPartyInfomationSharingList" })
            Assert.That(c.OnCallback(name, Array.Empty<object>()), Is.True, name);
        Assert.That(opened, Is.EqualTo(new[] { "https://example.org/TencentUserConsultationWebPage", "https://example.org/TencentPricavyGuideWebPage",
            "https://example.org/TencentThirdPartyInformationSharingListWebPage" }));
    }
}

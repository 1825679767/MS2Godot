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
/// The arcade windows (uiarcademaindialog, uiarcadelifebar, uiarcadetexteffectdialog), the card reverse game, the blue marble game,
/// the game maker and the UGC PvP control window, each run by its own ActionScript on the restored data (MS2_DATA) and the GMS2
/// data (MS2_GMS2_DATA): the movie loads and the client's packets and callbacks are answered the way the client's own window does.
/// </summary>
[DataFixture]
public class MinigamesBDialogTests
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
        yield return DataSets.Name == "kms" ? new TestCaseData("restore").SetName("Restore") : new TestCaseData("gms2").SetName("Gms2");
    }

    /// <summary>A MouseEvent.CLICK on a movie button (the game maker's buttons listen for it, not buttonClick).</summary>
    static void MouseClick(UiHost h, object button) =>
        h.Invoke(button, "dispatchEvent", h.RT.Construct(h.RT.GetClass("flash.events.MouseEvent"), new object[] { "click" }));

    static byte[] Bytes(IOutPacket p) { var w = new Maple2.PacketLib.Tools.ByteWriter(); p.Write(w); return w.ToArray(); }

    static UiHost Load(UiController c, out UiModel model)
    {
        var (packs, src) = Data();
        model = new UiModel(GameTables.Shared(packs, "en")) { HasLocalPlayer = true };
        var (rt, p) = src.Open(c.Movie, x => x.Budget = 40_000_000);
        p.StageW = 1280; p.StageH = 720;
        var host = new UiHost(p, c, model);
        Assert.That(host.Load(), Is.True, c.Movie + " load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 30; i++) p.Tick();
        return host;
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void TextEffectShowsTheConsecutiveWinTextAndClearsOnZero(string set)
    {
        var c = new ArcadeTextEffectDialogController { Format = (k, n) => k + ":" + n, Shown = new() };
        Load(c, out _);
        c.OnPlayArcade(new PlayArcadeMessage(PlayArcadeMessage.TextEffect, 0, 0, null, 0, 0, 0, 0, 3, 0, null, 0, false));
        c.OnPlayArcade(new PlayArcadeMessage(PlayArcadeMessage.TextEffect, 0, 0, null, 0, 0, 0, 0, 0, 0, null, 0, false));
        Assert.That(c.Shown, Is.EqualTo(new[] { ArcadeTextEffectDialogController.ConsecutiveWinKey + ":3", "" }));
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void TextEffectOfAnotherModeIsIgnoredAndAMissingWindowIsOpened(string set)
    {
        int opens = 0;
        var c = new ArcadeTextEffectDialogController { OpenRequested = () => opens++ };
        c.OnPlayArcade(new PlayArcadeMessage(PlayArcadeMessage.ScoreUpdate, 0, 5, null, 0, 0, 0, 0, 0, 0, null, 0, false));
        Assert.That(opens, Is.EqualTo(0));
        c.OnPlayArcade(new PlayArcadeMessage(PlayArcadeMessage.TextEffect, 0, 0, null, 0, 0, 0, 0, 2, 0, null, 0, false));
        Assert.That(opens, Is.EqualTo(1), "no window yet: the packet opens it");
        Assert.That(c.PendingText, Is.Not.Empty, "and the text waits for the load");
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void LifeBarInitAndUpdateDriveTheMovie(string set)
    {
        var c = new ArcadeLifeBarController { SetLifeCalls = new() };
        Load(c, out _);
        c.OnPlayArcade(new PlayArcadeMessage(PlayArcadeMessage.LifeInit, 0, 0, null, 3, 3, 5, 0, 0, 0, null, 0, false));
        c.OnPlayArcade(new PlayArcadeMessage(PlayArcadeMessage.LifeUpdate, 0, 0, null, 0, 2, 5, 0, 0, 0, null, 0, false));
        Assert.That(c.SetLifeCalls, Is.EqualTo(new[] { (3, 5), (2, 5) }));
        Assert.That(c.Life, Is.EqualTo(2));
        Assert.That(c.MaxLife, Is.EqualTo(5));
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void UgcPvpControlStartSendsTheSixFlags(string set)
    {
        var sent = new List<byte[]>();
        var c = new UgcPvpControlDialogController { Send = p => { sent.Add(Bytes(p)); return true; } };
        byte[] atOpen = null;
        c.OpenRequested = () => atOpen = c.Flags.ToArray();   // the HUD's open loads the movie at once: OnLoadComplete's setData reads these
        c.OnControl(new UgcPvpControl(1, 0, 1, 0, 1, 1));
        Assert.That(atOpen, Is.EqualTo(new byte[] { 1, 0, 1, 0, 1, 1 }), "the packet's flags are kept before the open");
        Assert.That(c.Flags, Is.EqualTo(new byte[] { 1, 0, 1, 0, 1, 1 }));
        Load(c, out _);
        Assert.That(c.OnCallback("OnStart", new object[] { 1, 0, 0, 1, 0, 1 }), Is.True);
        Assert.That(sent, Has.Count.EqualTo(1));
        Assert.That(sent[0][^6..], Is.EqualTo(new byte[] { 1, 0, 0, 1, 0, 1 }));
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void GameMakerOpenPlayAndExecuteSendTheScript(string set)
    {
        var sent = new List<byte[]>();
        var c = new GameMakerMainDialogController
        {
            Send = p => { sent.Add(Bytes(p)); return true; },
            ChooseFile = done => done(("/x/a.lua", "a.lua")),
            ReadFile = path => path == "/x/a.lua" ? Utf8("print(1)") : null,
        };
        var h = Load(c, out _);
        var label = h.Child("m_labelTitle");
        Assert.That(h.Get(label, "text")?.ToString(), Is.EqualTo("No Project"));
        MouseClick(h, h.Child("m_buttonPlay"));
        Assert.That(sent, Is.Empty, "no file picked: nothing to play");
        // the movie's buttons (GameMakerMainDialog.onClickOpen/onClickPlay/onClickExecute) call OnOpen, OnPlay and OnExecute
        // with the command input's text, which the movie then clears; OnOpen's pick goes to setLabel (uigamemakermaindialog.cpp:66-73)
        MouseClick(h, h.Child("m_buttonOpen"));
        Assert.That(c.Path, Is.EqualTo("/x/a.lua"));
        Assert.That(h.Get(label, "text")?.ToString(), Is.EqualTo("a.lua"));
        MouseClick(h, h.Child("m_buttonPlay"));
        var input = h.Child("m_inputCommand");
        h.Set(input, "text", "cmd");
        MouseClick(h, h.Child("m_buttonExecute"));
        Assert.That(h.Get(input, "text")?.ToString(), Is.EqualTo(""));
        MouseClick(h, h.Child("m_buttonExecute"));
        Assert.That(sent, Has.Count.EqualTo(2), "an empty command is not sent");
        Assert.That(sent[0], Is.Not.EqualTo(sent[1]));
        Assert.That(sent[1], Is.EqualTo(Bytes(new UgdScriptRequest("cmd"))));
        Assert.That(h.RT.Errors, Is.Empty);
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void TheGameMakerConsoleClosesAtTheFieldUnload(string set)
    {
        // the Design Lab's console is opened at the field enter and is no flag 2 dialog: the old field's unload (CloseClosableDialogs,
        // uiservice.cpp:1496-1510) closes it, and the next field enter opens it again only where the opener says so
        var c = new GameMakerMainDialogController();
        Load(c, out _);
        Assert.That(c.IsClosed, Is.False);
        Assert.That(c.ReopenedAtFieldEnter, Is.False);
        Assert.That(DialogGates.CloseClosable(new UiController[] { c }), Is.EqualTo(1));
        Assert.That(c.IsClosed, Is.True);
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void TheGameMakerConsoleSitsTopRightOverTheQuestGuide(string set)
    {
        // top right, 5 in, its bottom 5 above the quest guide's top (CAlignmentInfo(6, 0, 330), uiquesteventlistener.cpp:1073),
        // clear of the minimized minimap bar and of the game menu's balloons at the bottom; at the 720p stage (the client's
        // viewport factor 2.1 - 1280 / 1920) and the 1080p one
        foreach (var (sw, sh) in new[] { (1837.0, 1035.0), (1920.0, 1080.0) })
        {
            var c = new GameMakerMainDialogController();
            var h = Load(c, out _);
            h.Player.StageW = sw; h.Player.StageH = sh;
            c.Layout(sw, sh);
            var b = ((AsDisplayObject)h.Entity).GetBounds(null);
            Assert.That(b.W, Is.GreaterThan(400), "the console's own size");
            Assert.That(b.H, Is.GreaterThan(100), "the console's own size");
            Assert.That(b.X + b.W, Is.EqualTo(sw - 5).Within(1.5), $"{sw}: 5 in from the right edge");
            Assert.That(b.Y + b.H, Is.EqualTo(QuestGuideController.TopOffset - 5).Within(1.5), $"{sw}: 5 above the quest guide");
            Assert.That(b.Y, Is.GreaterThan(120), $"{sw}: under the minimized minimap's bar (33) and the Navigator box beside it (about 115 at 720p)");
        }
    }

    // The Design Lab console's script packet (Ugd 0x1e) and its cap: the u16 byte length of the packet string holds 65535 bytes at most, so a longer
    // script is not sent and a system chat line says so.
    static byte[] Utf8(string s) => System.Text.Encoding.UTF8.GetBytes(s);

    static GameMakerMainDialogController CapConsole(List<IOutPacket> sent, List<string> chat, byte[] file)
    {
        var c = new GameMakerMainDialogController
        {
            Send = p => { sent.Add(p); return true; },
            SystemMessage = chat.Add,
            ChooseFile = done => done(("/x/a.lua", "a.lua")),
            ReadFile = _ => file,
        };
        Load(c, out _);
        return c;
    }

    static void PickAndPlay(GameMakerMainDialogController c)
    {
        c.OnCallback("OnOpen", Array.Empty<object>());
        c.OnCallback("OnPlay", Array.Empty<object>());
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void AScriptOverTheCapSendsNothingAndSaysSo(string set)
    {
        var sent = new List<IOutPacket>(); var chat = new List<string>();
        PickAndPlay(CapConsole(sent, chat, Utf8(new string('a', GameMakerMainDialogController.MaxScriptBytes + 1))));
        Assert.That(sent, Is.Empty);
        Assert.That(chat, Is.EqualTo(new[] { GameMakerMainDialogController.TooLongText }));
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void AScriptAtTheCapIsSentWholeWithItsLength(string set)
    {
        var sent = new List<IOutPacket>(); var chat = new List<string>();
        PickAndPlay(CapConsole(sent, chat, Utf8(new string('a', GameMakerMainDialogController.MaxScriptBytes))));
        Assert.That(chat, Is.Empty);
        Assert.That(sent, Has.Count.EqualTo(1));
        var bytes = Bytes(sent[0]);
        Assert.That(bytes[..4], Is.EqualTo(new byte[] { 0x1e, 0, 0xff, 0xff }), "i16 0x1e, then the u16 length");
        Assert.That(bytes, Has.Length.EqualTo(4 + GameMakerMainDialogController.MaxScriptBytes));
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void TheCapCountsUtf8BytesNotCharacters(string set)
    {
        // 21845 three byte characters are 65535 bytes (sent, length ff ff), 21846 are 65538 (refused)
        var sent = new List<IOutPacket>(); var chat = new List<string>();
        PickAndPlay(CapConsole(sent, chat, Utf8(new string('\uAC00', 21846))));
        Assert.That(sent, Is.Empty);
        Assert.That(chat, Is.EqualTo(new[] { GameMakerMainDialogController.TooLongText }));
        PickAndPlay(CapConsole(sent, chat, Utf8(new string('\uAC00', 21845))));
        Assert.That(sent, Has.Count.EqualTo(1));
        Assert.That(Bytes(sent[0])[..4], Is.EqualTo(new byte[] { 0x1e, 0, 0xff, 0xff }));
        Assert.That(Bytes(sent[0]), Has.Length.EqualTo(4 + 65535));
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void AFileReadBeyondTheCapIsTooLongWithoutAnyNulAndCutAtOneThatComesFirst(string set)
    {
        // the host reads at most MaxReadBytes: more than the cap and no NUL is too long; a NUL before the cap ends the script
        var sent = new List<IOutPacket>(); var chat = new List<string>();
        PickAndPlay(CapConsole(sent, chat, new byte[GameMakerMainDialogController.MaxReadBytes].Select(_ => (byte)'a').ToArray()));
        Assert.That(sent, Is.Empty);
        Assert.That(chat, Is.EqualTo(new[] { GameMakerMainDialogController.TooLongText }));
        var big = new byte[GameMakerMainDialogController.MaxReadBytes];
        Array.Fill(big, (byte)'a'); big[5] = 0;
        PickAndPlay(CapConsole(sent, chat, big));
        Assert.That(Bytes(sent[0]), Is.EqualTo(new byte[] { 0x1e, 0, 5, 0, 97, 97, 97, 97, 97 }));
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void AUtf8BomIsDroppedAndAnUnreadableFileSaysSo(string set)
    {
        var sent = new List<IOutPacket>(); var chat = new List<string>();
        PickAndPlay(CapConsole(sent, chat, new byte[] { 0xEF, 0xBB, 0xBF, (byte)'x' }));
        Assert.That(Bytes(sent[0]), Is.EqualTo(new byte[] { 0x1e, 0, 1, 0, (byte)'x' }));
        PickAndPlay(CapConsole(sent, chat, null));
        Assert.That(sent, Has.Count.EqualTo(1));
        Assert.That(chat, Is.EqualTo(new[] { GameMakerMainDialogController.UnreadableText }));
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void AKoreanScriptGoesOutAsItsUtf8FileBytes(string set)
    {
        var sent = new List<IOutPacket>(); var chat = new List<string>();
        var file = Utf8("-- \uAC00\nprint('\uD55C\uAE00')");
        var c = CapConsole(sent, chat, file);
        PickAndPlay(c);
        c.OnCallback("OnExecute", new object[] { "-- \uAC00\nprint('\uD55C\uAE00')" });
        Assert.That(Bytes(sent[0])[4..], Is.EqualTo(file), "a file's bytes unchanged");
        Assert.That(Bytes(sent[1]), Is.EqualTo(Bytes(sent[0])), "a typed line is the same UTF-8");
        Assert.That(Bytes(sent[0])[2] | Bytes(sent[0])[3] << 8, Is.EqualTo(file.Length), "the length is the byte count");
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void ATypedLineOverTheCapIsNotSentEither(string set)
    {
        var sent = new List<IOutPacket>(); var chat = new List<string>();
        var c = CapConsole(sent, chat, null);
        c.OnCallback("OnExecute", new object[] { new string('b', GameMakerMainDialogController.MaxScriptBytes + 1) });
        Assert.That(sent, Is.Empty);
        Assert.That(chat, Has.Count.EqualTo(1));
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void ATypedLineSendsTheSamePacketAsAFileOfTheSameText(string set)
    {
        var sent = new List<IOutPacket>(); var chat = new List<string>();
        var c = CapConsole(sent, chat, Utf8("print(1)"));
        PickAndPlay(c);
        c.OnCallback("OnExecute", new object[] { "print(1)" });
        Assert.That(sent, Has.Count.EqualTo(2));
        Assert.That(Bytes(sent[1]), Is.EqualTo(Bytes(sent[0])));
        Assert.That(sent[1].Op, Is.EqualTo(Outbound.Ugd));
        Assert.That(Bytes(sent[1]), Is.EqualTo(new byte[] { 0x1e, 0, 8, 0, (byte)'p', (byte)'r', (byte)'i', (byte)'n', (byte)'t', (byte)'(', (byte)'1', (byte)')' }));
        Assert.That(chat, Is.Empty);
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void GameMakerPlaySendsTheFileUpToItsFirstNul(string set)
    {
        // OnPlay reads the file into a NUL-ended buffer and WriteString writes it as a C string (uigamemakermaindialog.cpp:77-88)
        var sent = new List<IOutPacket>();
        (string, string)? pick = ("a.lua", "a.lua");
        var c = new GameMakerMainDialogController
        {
            Send = p => { sent.Add(p); return true; },
            ChooseFile = done => done(pick),
            ReadFile = path => path == "a.lua" ? Utf8("print(1)\0junk") : path == "b.lua" ? Utf8("print(2)") : null,
        };
        Load(c, out _);
        c.OnCallback("OnOpen", Array.Empty<object>());
        c.OnCallback("OnPlay", Array.Empty<object>());
        pick = ("b.lua", "b.lua");
        c.OnCallback("OnOpen", Array.Empty<object>());
        c.OnCallback("OnPlay", Array.Empty<object>());
        Assert.That(sent.ConvertAll(p => System.Text.Encoding.UTF8.GetString(((UgdScriptRequest)p).Script)), Is.EqualTo(new[] { "print(1)", "print(2)" }));
        Assert.That(c.OnCallback("OnConsole", Array.Empty<object>()), Is.True);
        Assert.That(sent, Has.Count.EqualTo(2), "OnConsole sends nothing");
        Assert.That(c.OnCallback("OnNope", Array.Empty<object>()), Is.False);
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void ArcadeMainLoadsAndEnterIsGatedAndThrottled(string set)
    {
        var sent = new List<byte[]>();
        long now = 1000;
        var notices = new List<int>();
        var state = (Dead: false, Busy: false, FieldId: 0);
        var c = new ArcadeMainDialogController
        {
            Player = () => state, Notice = n => notices.Add(n), NowMsec = () => now, Send = p => sent.Add(Bytes(p)),
            HasRankingUrl = () => false,
        };
        Load(c, out var model);
        var list = ArcadeGame.MainList(model.Tables);
        Assert.That(list, Is.Not.Empty, "the arcade table lists games");
        var g = list[0];
        state = (true, false, 0);
        Assert.That(c.Enter(g.Id), Is.False);
        state = (false, true, 0);
        Assert.That(c.Enter(g.Id), Is.False);
        state = (false, false, g.TargetField);
        Assert.That(c.Enter(g.Id), Is.False);
        Assert.That(notices, Is.EqualTo(new[] { ArcadeMainDialogController.NoticeDead, ArcadeMainDialogController.NoticeBusy, ArcadeMainDialogController.NoticeSameField }));
        Assert.That(sent, Is.Empty);
        state = (false, false, 0);
        Assert.That(c.Enter(g.Id), Is.True);
        Assert.That(c.Enter(g.Id), Is.True);
        Assert.That(sent, Has.Count.EqualTo(1), "a second enter within the throttle second is dropped");
        Assert.That(sent[0], Is.EqualTo(new byte[] { 10, (byte)g.Id, (byte)(g.Id >> 8), (byte)(g.Id >> 16), (byte)(g.Id >> 24) }));
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void ArcadeMainRankingMessageKeepsRegionAndOwnScores(string set)
    {
        var c = new ArcadeMainDialogController();
        c.OnPlayArcade(new PlayArcadeMessage(PlayArcadeMessage.Ranking, 0, 0, null, 0, 0, 0, 0, 0, 2,
            new[] { new ArcadeScore(1, 700), new ArcadeScore(9, 5) }, 0, false));
        Assert.That(c.Region, Is.EqualTo(2));
        Assert.That(c.ScoreOf(1), Is.EqualTo(700));
        Assert.That(c.ScoreOf(9), Is.EqualTo(0), "ids above 6 are skipped");
        c.ClearScores();
        Assert.That(c.ScoreOf(1), Is.EqualTo(0));
    }

    /// <summary>OnRequestRankingFromInGameRanking (uiarcademaindialog.cpp:720): opening ArcadeMainDialog queries arcade
    /// boards 1..5 via CGameRankingCli (type 0x67, season date) and populates the selected game's ranking board.</summary>
    [Test, GameData]
    public void ArcadeMainFetchesInGameRankingsAndParsesXml()
    {
        long now = new DateTimeOffset(2026, 12, 6, 12, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds();
        var requestedSubs = new List<(int Type, int Sub, int Date)>();
        var cli = new GameRankingClient
        {
            Now = () => now,
            ZoneOffset = () => 0,
            User = () => (1, 10L, 20L),
            PostWeb = (reqBytes, done) =>
            {
                int type = BitConverter.ToInt32(reqBytes, 0);
                int sub = BitConverter.ToInt32(reqBytes, 32);
                int date = BitConverter.ToInt32(reqBytes, 36);
                requestedSubs.Add((type, sub, date));
                using var ms = new MemoryStream();
                using var w = new BinaryWriter(ms);
                w.Write(type);
                w.Write(0);
                byte[] ts = System.Text.Encoding.Unicode.GetBytes("2026-12-06 12:00:00");
                w.Write(ts.Length); w.Write(ts);
                w.Write(1);
                w.Write(1); w.Write(900L + sub);
                byte[] nm = System.Text.Encoding.Unicode.GetBytes("ArcPlayer" + sub);
                w.Write(nm.Length); w.Write(nm);
                w.Write(0);
                w.Write(sub); w.Write(date); w.Write(10); w.Write(50); w.Write(90_000_000 + sub * 100);
                w.Write(ts.Length); w.Write(ts);
                w.Flush();
                done(0, GameRankingCodec.Deflate(ms.ToArray()));
            },
        };

        var c = new ArcadeMainDialogController
        {
            SeasonRegion = () => 4,
            NowMsec = () => ArcadeMainDialogController.RankingRefreshMsec + 100,
            RankingSource = ArcadeMainDialogController.CreateInGameRankingSource(cli, () => 4, out var detach),
            DetachRankingSource = detach,
            Send = _ => { },
        };
        Load(c, out _);
        Assert.That(requestedSubs, Is.EqualTo(new[] { (0x67, 1, 4), (0x67, 2, 4), (0x67, 3, 4), (0x67, 4, 4), (0x67, 5, 4) }));
        // BoardCached delivers only when Update() runs on the main thread
        Assert.That(cli.HasPending, Is.True);
        c.OnGameButton(0);
        int firstId = c.Games[0].Id;
        Assert.That(c.BoardOf(firstId)[0].Name, Is.Not.EqualTo("ArcPlayer" + firstId));
        cli.Update();
        var board = c.BoardOf(firstId);
        Assert.That(board[0].Name, Is.EqualTo("ArcPlayer" + firstId));
        Assert.That(board[0].Score, Is.EqualTo(90_000_000 + firstId * 100));

        // Legacy KR XML fallback parser (uiarcademaindialog.cpp:628)
        var parsed = ArcadeMainDialogController.ParseRankingXml(
            "<ms2><arcade id=\"2\"><info name=\"XmlHero\" score=\"5555\" rank=\"1\" /></arcade><arcade id=\"9\"><info name=\"Skip\" score=\"1\" rank=\"1\" /></arcade></ms2>");
        Assert.That(parsed, Has.Count.EqualTo(1));
        Assert.That(parsed[0].ArcadeId, Is.EqualTo(2));
        Assert.That(parsed[0].Rows[0], Is.EqualTo(new ArcadeMainDialogController.RankRow(1, "XmlHero", 5555)));
    }

    /// <summary>The dialog object outlives its movie (uiarcademaindialog.cpp:205-238; vfunc_26 :351 drops only the movie's members):
    /// boards the worker hands over while the window is closed stay in m_results (AddRankingResult :621) until the poll of the next
    /// open (vfunc_72 :323) applies them and draws the kept selection (FUN_140ef6dd0); inside the 600000 ms of RequestRanking (:593)
    /// the reopen asks for nothing, and with the region of mode 9 kept OnLoadComplete (:306) sends no second mode 9.</summary>
    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void ArcadeMainKeepsBoardsThatArriveWhileClosedForTheNextOpen(string set)
    {
        long now = new DateTimeOffset(2026, 12, 6, 12, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds();
        var pending = new List<(int Sub, int Date, Action<int, byte[]> Done)>();
        var cli = new GameRankingClient
        {
            Now = () => now,
            ZoneOffset = () => 0,
            User = () => (1, 10L, 20L),
            PostWeb = (reqBytes, done) =>
            {
                int sub = BitConverter.ToInt32(reqBytes, 32);
                int date = BitConverter.ToInt32(reqBytes, 36);
                pending.Add((sub, date, done));
            },
        };
        int boardCachedFires = 0;
        cli.BoardCached += _ => boardCachedFires++;

        var sent = new List<byte[]>();
        var source = ArcadeMainDialogController.CreateInGameRankingSource(cli, () => 4, out var detach);
        var c = new ArcadeMainDialogController
        {
            SeasonRegion = () => 4,
            NowMsec = () => ArcadeMainDialogController.RankingRefreshMsec + 100,
            RankingSource = source,
            DetachRankingSource = detach,
            Send = p => sent.Add(Bytes(p)),
        };
        var h = Load(c, out _);
        Assert.That(pending, Has.Count.EqualTo(5));
        c.OnGameButton(0);
        int firstId = c.Games[0].Id;

        byte[] MakeReply(int sub, int date)
        {
            using var ms = new MemoryStream();
            using var w = new BinaryWriter(ms);
            w.Write(0x67);
            w.Write(0);
            byte[] ts = System.Text.Encoding.Unicode.GetBytes("2026-12-06 12:00:00");
            w.Write(ts.Length); w.Write(ts);
            w.Write(1);
            w.Write(1); w.Write(900L + sub);
            byte[] nm = System.Text.Encoding.Unicode.GetBytes("ArcLate" + sub);
            w.Write(nm.Length); w.Write(nm);
            w.Write(0);
            w.Write(sub); w.Write(date); w.Write(10); w.Write(50); w.Write(95_000_000 + sub * 100);
            w.Write(ts.Length); w.Write(ts);
            w.Flush();
            return GameRankingCodec.Deflate(ms.ToArray());
        }

        // Complete reply 0: BoardCached must NOT fire inside ReceiveWeb before cli.Update()
        pending[0].Done(0, MakeReply(pending[0].Sub, pending[0].Date));
        Assert.That(boardCachedFires, Is.EqualTo(0));
        Assert.That(cli.HasPending, Is.True);

        // Close and unload the dialog BEFORE cli.Update() and the remaining replies arrive
        c.CloseAtOnce();
        c.RunUnload();
        h.Unload();
        Assert.That(sent, Has.Count.EqualTo(1), "the first open asks for the region (mode 9)");
        c.OnPlayArcade(new PlayArcadeMessage(PlayArcadeMessage.Ranking, 0, 0, null, 0, 0, 0, 0, 0, 4,
            new[] { new ArcadeScore(firstId, 321) }, 0, false));

        // The remaining replies (one failed, never the selected game's) arrive and Update() hands them over while the window is closed
        int failed = Enumerable.Range(1, pending.Count - 1).First(i => pending[i].Sub != firstId);
        for (int i = 1; i < pending.Count; i++)
            pending[i].Done(i == failed ? 0xc : 0, i == failed ? null : MakeReply(pending[i].Sub, pending[i].Date));
        cli.Update();
        Assert.That(boardCachedFires, Is.EqualTo(4));

        // The next open: nothing asked again, the kept boards are applied and the kept selection's board is drawn
        var h2 = Load(c, out _);
        Assert.That(pending, Has.Count.EqualTo(5), "no new request inside the ten minutes");
        Assert.That(c.RankingRequests, Is.EqualTo(1));
        Assert.That(sent, Has.Count.EqualTo(1), "the kept region sends no second mode 9");
        for (int i = 0; i < pending.Count; i++)
            Assert.That(c.BoardOf(pending[i].Sub)[0].Name, i == failed ? Is.Not.EqualTo("ArcLate" + pending[i].Sub) : Is.EqualTo("ArcLate" + pending[i].Sub));
        var row = h2.Child("m_rank1", h2.Child("m_rankingInfo"));
        Assert.That(h2.Get(h2.Child("m_charName", row), "text")?.ToString(), Is.EqualTo("ArcLate" + firstId));
        Assert.That(h2.Get(h2.Child("m_score", h2.Child("m_myRank", h2.Child("m_rankingInfo"))), "text")?.ToString(), Is.EqualTo("321"));
        Assert.That(h.RT.Errors, Is.Empty);
        Assert.That(h2.RT.Errors, Is.Empty);
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void CardReverseLoadAsksForTheDeckAndShuffleAllowsThreePicks(string set)
    {
        var sent = new List<byte[]>();
        var c = new CardReverseGameDialogController { Send = p => { sent.Add(Bytes(p)); return true; } };
        Load(c, out _);
        Assert.That(sent, Has.Count.EqualTo(1));
        Assert.That(sent[0], Is.EqualTo(new byte[] { CardReverseRequest.Load }));
        c.OnMessage(new CardReverseMessage(CardReverseMessage.Shuffle, 0, 0, null, 0, 0));
        Assert.That(c.PicksLeft, Is.EqualTo(CardReverseGameDialogController.Picks));
        c.OnCallback("onShuffleButton", Array.Empty<object>());
        Assert.That(sent[^1], Is.EqualTo(new byte[] { CardReverseRequest.ShuffleCommand }));
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void CardReverseDeckIsKeptOnlyWithTheMovieUp(string set)
    {
        var deck = new CardReverseMessage(CardReverseMessage.Deck, 15000001, 2,
            new[] { new CardReverseCard(15000001, 3, 1), new CardReverseCard(15000001, 3, 3) }, 0, 0);
        var c = new CardReverseGameDialogController { Send = _ => true };
        c.OnMessage(deck);
        Assert.That(c.Deck, Is.Empty, "no movie: vfunc_79 adds a card only inside its m_30 check");
        Load(c, out _);
        c.OnMessage(deck);
        Assert.That(c.Deck, Has.Count.EqualTo(2));
        Assert.That(c.Binds, Has.Count.EqualTo(2));
    }

    static bool Both => KeyInput.Shared.MoveHeld && KeyInput.Shared.AttackHeld;

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void CardReverseHoldsTheOwnPcFromItsLoadUntilItIsClosed(string set)
    {
        var c = new CardReverseGameDialogController { Send = _ => true };
        Assert.That(KeyInput.Shared.MoveHeld, Is.False);
        Load(c, out _);
        Assert.That((c.KeysHeld, Both), Is.EqualTo((true, true)), "OnLoadInit takes FUN_141901470(0, 0x4f02)");
        c.Close();
        Assert.That((c.KeysHeld, KeyInput.Shared.MoveHeld, KeyInput.Shared.AttackHeld), Is.EqualTo((false, false, false)));
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void BlueMarbleHoldsTheOwnPcFromItsLoadMessageUntilItIsClosed(string set)
    {
        var c = new BlueMarbleGameDialogController();
        Load(c, out _);
        Assert.That(c.KeysHeld, Is.False, "the load of the movie takes nothing: the 0xe5 kind 0 message does");
        c.OnMessage(new MapleopolyMessage(MapleopolyMessage.Load, 0, 0, 0, 0, Array.Empty<MapleopolyCell>(), 0, 0, 0, 0, 0, 0));
        Assert.That((c.KeysHeld, Both), Is.EqualTo((true, true)));
        c.OnMessage(new MapleopolyMessage(MapleopolyMessage.Load, 1, 0, 0, 0, Array.Empty<MapleopolyCell>(), 0, 0, 0, 0, 0, 0));
        c.Close();
        Assert.That((c.KeysHeld, KeyInput.Shared.MoveHeld, KeyInput.Shared.AttackHeld), Is.EqualTo((false, false, false)), "one give frees the layer a second load message did not take twice");
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void CardReverseEntersTheMiniGameSceneAtItsLoadAndLeavesItAtTheClose(string set)
    {
        var scene = new List<bool>();
        var c = new CardReverseGameDialogController { Send = _ => true, MiniGameScene = scene.Add };
        Assert.That(c.LoadLayer, Is.EqualTo(CommonDepth.Scene), "the ctor's m_2c = 0xc");
        var h = Load(c, out _);
        Assert.That(scene, Is.EqualTo(new[] { true }), "OnLoadInit: SetSubScene(0x6200022)");
        c.Close();
        Assert.That(scene, Is.EqualTo(new[] { true, false }), "vfunc_67: SetSubScene(0x620001d)");
        c.DialogCallback("onEndClose");   // the tween's end unloads it
        h.Unload();
        Assert.That(scene, Is.EqualTo(new[] { true, false }), "the unload after the close leaves nothing twice");
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void BlueMarbleEntersTheMiniGameSceneAtTheBoardMessageAndLeavesItAtTheClose(string set)
    {
        var scene = new List<bool>();
        var c = new BlueMarbleGameDialogController { MiniGameScene = scene.Add };
        Assert.That(c.LoadLayer, Is.EqualTo(CommonDepth.Scene), "the ctor's m_2c = 12");
        Load(c, out _);
        Assert.That(scene, Is.Empty, "the movie load enters nothing: the 0xe5 kind 0 message does");
        c.OnMessage(new MapleopolyMessage(MapleopolyMessage.Load, 0, 0, 0, 0, Array.Empty<MapleopolyCell>(), 0, 0, 0, 0, 0, 0));
        Assert.That((scene.Count, scene[0], c.InMiniGameScene), Is.EqualTo((1, true, true)));
        c.Close();
        Assert.That((scene.Count, scene[^1], c.InMiniGameScene), Is.EqualTo((2, false, false)));
    }

    /// <summary>A HUD exit (logout, back to character select) with the game open: the dialog goes with the scene, no close and no
    /// Unloaded; the exit's leave gives the field's layers back once, and a later close leaves nothing twice.</summary>
    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void TheHudExitLeavesTheMiniGameSceneAnOpenGameHolds(string set)
    {
        var layers = new MovieLayers();
        var scene = new List<bool>();
        Action<bool> sub = on => { scene.Add(on); if (on) layers.EnterSubScene(SubSceneId.MiniGame); else layers.LeaveSubScene(SubSceneId.MiniGame); };
        var cards = new CardReverseGameDialogController { Send = _ => true, MiniGameScene = sub };
        var hc = Load(cards, out _);
        var marble = new BlueMarbleGameDialogController { MiniGameScene = sub };
        Load(marble, out _);
        Assert.That((cards.InMiniGameScene, marble.InMiniGameScene, layers.IsVisible(CommonDepth.Dialog)), Is.EqualTo((true, false, false)));
        hc.Unload();   // the scene's unload: no close
        Assert.That((cards.InMiniGameScene, layers.CurrentSubScene), Is.EqualTo((true, SubSceneId.MiniGame)), "the unload alone keeps the field hidden");
        marble.LeaveSceneAtHudExit();
        cards.LeaveSceneAtHudExit();
        Assert.That((cards.InMiniGameScene, layers.CurrentSubScene, layers.IsVisible(CommonDepth.Dialog), layers.InFieldSubScene),
            Is.EqualTo((false, SubSceneId.Field, true, true)));
        cards.LeaveSceneAtHudExit();
        cards.Close();
        Assert.That(scene, Is.EqualTo(new[] { true, false }), "left once");

        // Mapleopoly the same, entered by its board message
        scene.Clear();
        marble.OnMessage(new MapleopolyMessage(MapleopolyMessage.Load, 0, 0, 0, 0, Array.Empty<MapleopolyCell>(), 0, 0, 0, 0, 0, 0));
        Assert.That((marble.InMiniGameScene, layers.IsVisible(CommonDepth.Dialog)), Is.EqualTo((true, false)));
        marble.LeaveSceneAtHudExit();
        Assert.That((marble.InMiniGameScene, layers.CurrentSubScene, layers.IsVisible(CommonDepth.Dialog)), Is.EqualTo((false, SubSceneId.Field, true)));
        Assert.That(scene, Is.EqualTo(new[] { true, false }));
    }

    /// <summary>Esc with Mapleopoly open: the sub scene is 0x6200022, so the field's Esc (the game menu toggle, the closable
    /// dialogs' close) does not run (FUN_141adda20 asks for 0x620001d), and the always-on dialog stays open; after its close the
    /// field's Esc runs again.</summary>
    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void EscInTheMapleopolyDialogRunsNoFieldEsc(string set)
    {
        var layers = new MovieLayers();
        var marble = new BlueMarbleGameDialogController
        {
            MiniGameScene = on => { if (on) layers.EnterSubScene(SubSceneId.MiniGame); else layers.LeaveSubScene(SubSceneId.MiniGame); },
        };
        Load(marble, out _);
        Assert.That(FieldEsc.Runs(layers.CurrentSubScene), Is.True, "the field before the board message");
        marble.OnMessage(new MapleopolyMessage(MapleopolyMessage.Load, 0, 0, 0, 0, Array.Empty<MapleopolyCell>(), 0, 0, 0, 0, 0, 0));
        Assert.That((layers.CurrentSubScene, FieldEsc.Runs(layers.CurrentSubScene)), Is.EqualTo((SubSceneId.MiniGame, false)));
        Assert.That((marble.AlwaysOn, marble.IsClosed), Is.EqualTo((true, false)), "UIDialog::vfunc_13 passes an always-on dialog");
        marble.Close();
        Assert.That(FieldEsc.Runs(layers.CurrentSubScene), Is.True, "vfunc_67's SetSubScene(0x620001d)");
    }

    /// <summary>With the HUD's MovieLayers: the field's layers hide for the game and come back after it.</summary>
    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void CardReverseHidesTheFieldsDialogLayerWhileItIsOpen(string set)
    {
        var layers = new MovieLayers();
        var c = new CardReverseGameDialogController
        {
            Send = _ => true,
            MiniGameScene = on => { if (on) layers.EnterSubScene(SubSceneId.MiniGame); else layers.LeaveSubScene(SubSceneId.MiniGame); },
        };
        Load(c, out _);
        Assert.That((layers.CurrentSubScene, layers.IsVisible(CommonDepth.Dialog), layers.IsVisible(c.LoadLayer), layers.InFieldSubScene),
            Is.EqualTo((SubSceneId.MiniGame, false, true, false)));
        c.Close();
        Assert.That((layers.CurrentSubScene, layers.IsVisible(CommonDepth.Dialog), layers.InFieldSubScene), Is.EqualTo((SubSceneId.Field, true, true)));
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void BlueMarbleLoadsAndTheMovieCloseAsksFirst(string set)
    {
        var c = new BlueMarbleGameDialogController();
        Load(c, out _);
        Assert.That(c.Movie, Is.EqualTo("uibluemarblegamedialog"));
        Assert.That(c.TypeName, Is.EqualTo("BlueMarbleGameDialog"));
        Assert.That(c.AlwaysOn, Is.True);
    }

    static IEnumerable<TestCaseData> MarbleWindows()
    {
        string set = DataSets.Name == "kms" ? "restore" : "gms2";
        // the client's viewport factor at UI scale option 1 for the window width (FUN_141276490)
        foreach (float option in UiOptions)
        {
            yield return new TestCaseData(set, 1280, 720, 2.1f - 1280f / 1920f, option).SetName($"{set}1280x720@{option}");
            yield return new TestCaseData(set, 1920, 1080, 1f, option).SetName($"{set}1920x1080@{option}");
        }
    }

    /// <summary>The UI scale option's ends and default (GameOption Interface.UIScale, 0.8..1.2).</summary>
    static readonly float[] UiOptions = { 0.8f, 1f, 1.2f };

    static IEnumerable<TestCaseData> OptionWindows()
    {
        foreach (float option in UiOptions)
        {
            yield return new TestCaseData(1280, 2.1f - 1280f / 1920f, option).SetName($"1280@{option}");
            yield return new TestCaseData(1920, 1f, option).SetName($"1920@{option}");
        }
    }

    /// <summary>
    /// The player's UI scale option is the option every movie is drawn with; a movie with a minimum stage (the marble
    /// movie, 1920) only gets a larger one when the stage at the player's option would be narrower than that minimum, and
    /// then just large enough that the truncated stage is the minimum.
    /// </summary>
    [TestCaseSource(nameof(OptionWindows))]
    public void StageOptionKeepsThePlayersUiScaleAndRaisesItOnlyBelowAMinimumStage(int windowW, float factor, float option)
    {
        Assert.That(new ArcadeMainDialogController().StageOption(windowW, factor, option), Is.EqualTo(option),
            "a movie without a minimum stage is drawn at the player's option");

        var marble = new BlueMarbleGameDialogController();
        float w1 = (windowW + 2f) * factor;
        float got = marble.StageOption(windowW, factor, option);
        if (Math.Floor(w1 * option) >= marble.MinStageWidth)
            Assert.That(got, Is.EqualTo(option), "wide enough at the player's option");
        else
            Assert.That(Math.Floor(w1 * got), Is.EqualTo(marble.MinStageWidth), "raised just to the minimum stage");
        Assert.That(got, Is.GreaterThanOrEqualTo(option));
    }

    /// <summary>
    /// The marble movie is one 1920-wide dialog that alignment() centers on the stage; its lap reward panel (the 1 to 50 lap
    /// rewards) sits at its bottom left on the restored data and its exit button at its right edge. At the stage the window
    /// gives (the viewport, window + 2, times the viewport factor and the movie's UI scale option, truncated), the panel and
    /// the dialog's width are inside the stage.
    /// </summary>
    [TestCaseSource(nameof(MarbleWindows))]
    [GameData]
    public void BlueMarbleLapRewardPanelIsInsideTheWindow(string set, int windowW, int windowH, float factor, float option)
    {
        var c = new BlueMarbleGameDialogController();
        var (packs, src) = Data();
        var model = new UiModel(GameTables.Shared(packs, "en")) { HasLocalPlayer = true };
        var (rt, p) = src.Open(c.Movie, x => x.Budget = 40_000_000);
        float scale = factor * c.StageOption(windowW, factor, option);
        p.StageW = Math.Floor((windowW + 2f) * scale);
        p.StageH = Math.Floor((windowH + 2f) * scale);
        var host = new UiHost(p, c, model);
        Assert.That(host.Load(), Is.True, c.Movie + " load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 30; i++) p.Tick();
        c.Layout(p.StageW, p.StageH);

        var dialog = (AsDisplayObject)host.Entity;
        var panel = (AsDisplayObject)host.Get(dialog, "m_rewardSlot");
        var r = (host.Get(panel, "m_bg") as AsDisplayObject ?? panel).GetBounds(null);
        var d = dialog.GetBounds(null);
        TestContext.Out.WriteLine($"stage {p.StageW}x{p.StageH} dialog {d.X},{d.Y} {d.W}x{d.H} panel {r.X},{r.Y} {r.W}x{r.H}");
        Assert.That(r.W, Is.GreaterThan(0));
        Assert.That(r.X, Is.GreaterThanOrEqualTo(0), "the panel's left edge");
        Assert.That(r.Y, Is.GreaterThanOrEqualTo(0), "the panel's top edge");
        Assert.That(r.X + r.W, Is.LessThanOrEqualTo(p.StageW), "the panel's right edge");
        Assert.That(r.Y + r.H, Is.LessThanOrEqualTo(p.StageH), "the panel's bottom edge");
        Assert.That(d.X, Is.GreaterThanOrEqualTo(0), "the dialog's left edge");
        Assert.That(d.X + d.W, Is.LessThanOrEqualTo(p.StageW), "the dialog's right edge");
    }
}

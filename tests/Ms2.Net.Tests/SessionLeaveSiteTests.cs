using System.Text.RegularExpressions;
using NUnit.Framework;

namespace Ms2.Net.Tests;

/// <summary>
/// The ways out of the game state in game/. CSceneStateGame::OnLeave (@0x14170bfd0, scenestategame.cpp:1309-1323) runs on
/// every leave of the game state, whatever the next scene is, so a return to the login screen that skipped the session's
/// leave kept the last entry: the next login's select scene field then built game layers with no game connection. Every
/// switch to the login scene goes through LiveSession.ReturnToLoginScene. The scene checks under game/tests/ are not scanned.
/// </summary>
public class SessionLeaveSiteTests
{
    [Test]
    public void EveryReturnToTheLoginSceneGoesThroughTheSessionLeave()
    {
        var game = GameDir();
        var sites = new List<string>();
        foreach (var path in Directory.EnumerateFiles(game, "*.cs", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(game, path).Replace(Path.DirectorySeparatorChar, '/');
            if (rel.StartsWith("tests/", StringComparison.Ordinal) || rel == "flow/GameFlow.cs") continue;
            var lines = File.ReadAllLines(path);
            for (int i = 0; i < lines.Length; i++)
                if (lines[i].Contains("GameFlow.ReturnToLogin(", StringComparison.Ordinal)) sites.Add($"{rel}:{i + 1}");
        }
        Assert.That(sites, Has.Count.EqualTo(1), "switches to the login scene outside the session leave: " + string.Join(", ", sites));
        Assert.That(sites[0], Does.StartWith("net/LiveSession.Quit.cs:"));
        var quit = File.ReadAllText(Path.Combine(game, "net", "LiveSession.Quit.cs")).Replace("\r\n", "\n");
        var body = Regex.Match(quit, @"public void ReturnToLoginScene\(\)\n    \{\n(?<b>.*?)\n    \}\n", RegexOptions.Singleline);
        Assert.That(body.Success, "LiveSession.ReturnToLoginScene not found");
        Assert.That(body.Groups["b"].Value, Does.Contain("LeaveGame();").And.Contain("GameFlow.ReturnToLogin();"));
        var leave = Regex.Match(quit, @"void LeaveGame\(\)\n    \{\n(?<b>.*?)\n    \}\n", RegexOptions.Singleline);
        Assert.That(leave.Groups["b"].Value, Does.Contain("LeaveCharacter();"));
    }

    /// <summary>
    /// The own gem state (the transparency gem's hidden slots, the name tag gem's skin) belongs to the PC that wore the gems: the
    /// session outlives the field, so a field leave and the own FieldAddUser (a new MyPC) start it empty, and the HUD tag follows.
    /// </summary>
    [Test]
    public void OwnGemStateEndsWithTheMyPcItBelongedTo()
    {
        var net = Path.Combine(GameDir(), "net");
        var gems = File.ReadAllText(Path.Combine(net, "LiveSession.Gems.cs")).Replace("\r\n", "\n");
        var reset = Regex.Match(gems, @"void ResetOwnGems\(\)\n    \{\n(?<b>.*?)\n    \}\n", RegexOptions.Singleline);
        Assert.That(reset.Success, "LiveSession.ResetOwnGems not found");
        Assert.That(reset.Groups["b"].Value, Does.Contain("ownGemHidden.Clear();").And.Contain("OwnNameTagSkin = \"\";").And.Contain("OwnNameTagSkinChanged?.Invoke();"));

        var text = File.ReadAllText(Path.Combine(net, "LiveSession.cs")).Replace("\r\n", "\n");
        var leave = Regex.Match(text, @"void LeaveField\(\)\n    \{\n(?<b>.*?)\n    \}\n", RegexOptions.Singleline);
        Assert.That(leave.Success, "LeaveField not found");
        Assert.That(leave.Groups["b"].Value, Does.Contain("ResetOwnGems();"), "a left field's MyPC keeps no gem effect");
        var self = Regex.Match(text, @"if \(self\)\n\s*\{\n\s*AutoEquip\.ResetAutoEquip\(\);(?<b>.*?)HeldItem\.AddUser\(", RegexOptions.Singleline);
        Assert.That(self.Success, "the own FieldAddUser branch not found");
        Assert.That(self.Groups["b"].Value, Does.Contain("ResetOwnGems();"), "a new MyPC wears no gem effect yet");
    }

    /// <summary>Every field leave, a field move or a server move, tells the cut scene movie that its field's trigger is gone.</summary>
    [Test]
    public void AFieldLeaveReachesTheCutSceneMovie()
    {
        var net = Path.Combine(GameDir(), "net");
        Assert.That(Block(File.ReadAllText(Path.Combine(net, "LiveSession.cs")), "void LeaveField()"), Does.Contain("Movie.FieldLeft();"));
        // a server move: the loading screen's teardown, or the swap of a field that stays (never kept while a movie runs)
        Assert.That(Block(File.ReadAllText(Path.Combine(net, "LiveSession.Migration.cs")), "void OnGameToGame("), Does.Contain("if (keep == 0) TearDownForMove();"));
        string seamless = File.ReadAllText(Path.Combine(net, "LiveSession.Seamless.cs"));
        foreach (string header in new[] { "void TearDownForMove()", "void SwapChannel()" })
            Assert.That(Block(seamless, header), Does.Contain("LeaveField();"), header);
        Assert.That(Block(seamless, "string ChannelKeepRefusal()"), Does.Contain("Movie.IsPlaying"));
    }

    [Test]
    public void FieldBuiltWithoutAGameConnectionBuildsNoGameLayers()
    {
        var text = File.ReadAllText(Path.Combine(GameDir(), "net", "LiveSession.cs")).Replace("\r\n", "\n");
        var m = Regex.Match(text, @"void OnFieldBuilt\(Field field, ModelBuilder builder\)\n    \{\n(?<first>[^\n]*)\n");
        Assert.That(m.Success, "OnFieldBuilt not found");
        Assert.That(m.Groups["first"].Value, Does.Contain("game == null").And.Contain("return;"),
            "OnFieldBuilt reads game.Profile: it must return first when there is no game connection");
    }

    /// <summary>
    /// A server move that fails after the old connection went (OnGameToGame) or a return to character select that fails
    /// (OnGameToLogin) has no connection left: the client's MoveResult box keeps its loading screen up for good
    /// (networkservice.cpp:905, CSceneStateMove takes nothing down) and a close after the connect is the disconnect box
    /// over the login scene (gamesocket.cpp:219-230). Each such catch goes back to the login scene; before, they returned
    /// with Migrating set and the loading screen up.
    /// </summary>
    [Test]
    public void FailedMovesGoBackToTheLoginScene()
    {
        var game = GameDir();
        var migrate = Block(File.ReadAllText(Path.Combine(game, "net", "LiveSession.Migration.cs")), "async Task MigrateAsync(");
        Assert.That(Block(migrate, "catch (MoveRefusedException"), Does.Contain("ReturnToLoginScene();"));
        Assert.That(Block(migrate, "catch (Exception e)"), Does.Contain("ShowDisconnect("));
        // the server's own words: their box after the return, whose reset closes the open boxes
        Assert.That(Block(migrate, "catch (EntryNoticeException"), Does.Match(@"(?s)ReturnToLoginScene\(\);.*MessageBoxQueue\.Show\(said\);"));
        var quit = File.ReadAllText(Path.Combine(game, "net", "LiveSession.Quit.cs"));
        Assert.That(Block(quit, "catch (MoveRefusedException"), Does.Contain("ReturnToLoginScene();"));
        Assert.That(Block(quit, "catch (System.Exception e)"), Does.Contain("ShowDisconnect("));
        Assert.That(Block(quit, "catch (EntryNoticeException"), Does.Match(@"(?s)ReturnToLoginScene\(\);.*MessageBoxQueue\.Show\(said\);"));
    }

    /// <summary>
    /// A migrate disposes the old transport and attaches the new one; a late event of the old one (its give-up, its progress
    /// hide) must not act on the live session. Every deferred handler AttachGameReconnect adds checks the session generation
    /// it was attached in. The give-up and the session end do not also ask that <c>game</c> is still the transport: on the
    /// frame the transport gives up it is closed, _Process lets it go (game = null) and returns on code 0, and the deferred
    /// give-up is then the only way to the disconnect box and the login scene (it was dropped by a <c>game != g</c> check).
    /// Every way out of a game session takes the next generation; _Process's close does not.
    /// </summary>
    [Test]
    public void StaleTransportEventsAreDropped()
    {
        var game = GameDir();
        var text = File.ReadAllText(Path.Combine(game, "net", "LiveSession.Reconnect.cs"));
        var attach = Block(text, "void AttachGameReconnect(");
        Assert.That(attach, Does.Contain("int gen = ++gameGeneration;"));
        var guards = Regex.Matches(attach, @"if \(exitCts\.IsCancellationRequested[^)]*\) return;");
        Assert.That(guards, Has.Count.EqualTo(4));
        foreach (Match g in guards) Assert.That(g.Value, Does.Contain("gen != gameGeneration"), g.Value);
        foreach (var ev in new[] { "g.SessionEnded +=", "g.ReconnectGaveUp +=" })
            Assert.That(Block(attach, ev), Does.Not.Contain("game != g"), ev + " must not depend on game still being the transport");
        var quit = File.ReadAllText(Path.Combine(game, "net", "LiveSession.Quit.cs"));
        Assert.That(Block(quit, "public void ReturnToLoginScene("), Does.Contain("ResetSessionCaches();"));
        var reset = File.ReadAllText(Path.Combine(game, "net", "LiveSession.SessionReset.cs"));
        Assert.That(Block(reset, "public void ResetSessionCaches()"), Does.Contain("EnsureSessionResets().ResetAll();"));
        Assert.That(Block(reset, "r.Register(nameof(game),"), Does.Contain("gameGeneration++"));
        Assert.That(Block(quit, "void OnGameToLogin("), Does.Contain("gameGeneration++"));
        Assert.That(Block(File.ReadAllText(Path.Combine(game, "net", "LiveSession.Migration.cs")), "void OnGameToGame("), Does.Contain("gameGeneration++"));
        var live = File.ReadAllText(Path.Combine(game, "net", "LiveSession.cs"));
        Assert.That(Block(live, "public System.Threading.Tasks.Task SendRequestQuitAndDisconnect()"), Does.Contain("gameGeneration++"));
        var closed = live.Split('\n').Single(l => l.Contains("if (game.IsDrained)", StringComparison.Ordinal));
        Assert.That(closed, Does.Not.Contain("gameGeneration"), "the closed transport's own give-up must still run");
    }

    /// <summary>
    /// A server move waits (FieldContents.ServerMove polling ready) for the next server's entry; a return to the login scene
    /// meanwhile gives the move up, so nothing loads over the login scene and a later move cannot release the stale one.
    /// GameFlow's login entry load is given up the same way by any state change but the load's own.
    /// </summary>
    [Test]
    public void AbandonedMovesLoadNothing()
    {
        var game = GameDir();
        var field = File.ReadAllText(Path.Combine(game, "scripts", "world", "FieldContents.cs"));
        var move = Block(field, "public static void ServerMove(");
        Assert.That(move.Split('\n')[2], Does.Contain("abandoned()").And.Contain("return;"), "ServerMove checks the abandon first");
        Assert.That(Block(field, "void Fire()"), Does.Contain("moveAbandoned()"));
        var quit = File.ReadAllText(Path.Combine(game, "net", "LiveSession.Quit.cs"));
        Assert.That(Block(quit, "public void ReturnToLoginScene()"), Does.Contain("CancelPendingMove();"));
        Assert.That(Block(quit, "void CancelPendingMove()"), Does.Contain("moveTicket++").And.Contain("moveCts?.Cancel();"));
        var mig = File.ReadAllText(Path.Combine(game, "net", "LiveSession.Migration.cs"));
        Assert.That(mig, Does.Contain("ServerMove(GetTree(), m.FieldId, () => !Migrating, () => ticket != moveTicket)"));
        var flow = File.ReadAllText(Path.Combine(game, "flow", "GameFlow.cs"));
        Assert.That(Block(flow, "public void Go(State next)"), Does.Contain("if (next != State.Loading) AbandonLoading();"));
        var abandon = Block(flow, "void AbandonLoading()");
        Assert.That(abandon, Does.Contain("loadingFrames = -1;").And.Contain("pendingCapture();"));
        // given up before the screenshot (loadingFrames still -1) the login entry's move is dropped all the same
        Assert.That(abandon, Does.Contain("if (!capturing && loadingFrames < 0) return;").And.Contain("AbandonLoad(this, move);"));
        Assert.That(abandon, Does.Not.Contain("new List<CanvasLayer>()"));
        Assert.That(Block(flow, "void BeginLoading()"), Does.Contain("loadingMove = Travel.Pending;")
            .And.Not.Contain("c.Visible = false"), "loading screenshot must capture offscreen without hiding live UI layers");
        Assert.That(Block(flow, "async void CaptureLoadingScreenshot("), Does.Contain("CaptureField(this)"));
        // a screenshot cover over a field captures offscreen without hiding live UI layers, and shows nothing if gone
        var over = Block(field, "async void ShowLoadingOverField(");
        int gone = over.IndexOf("if (gone) { waiting = false; return; }");
        Assert.That(over, Does.Contain("CharacterListScene.CaptureField(this)").And.Not.Contain("c.Visible = false"),
            "ShowLoadingOverField must capture offscreen without hiding live UI layers");
        Assert.That(over, Does.Contain("!IsInstanceValid(this) || !IsInsideTree() || (moveAbandoned != null && moveAbandoned())"));
        Assert.That(gone, Is.GreaterThan(0).And.LessThan(over.IndexOf("ShowLoading(coverImage, coverTip, shot);")));
        // the cover a field move carried to the tree root goes with the return to the login scene
        Assert.That(Block(quit, "public void ReturnToLoginScene()"), Does.Contain("World.FieldContents.DropCarriedCover();"));
        Assert.That(Block(field, "public static void DropCarriedCover()"), Does.Contain("carried.Overlay.QueueFree();")
            .And.Contain("carried = default;").And.Contain("coverOwner = null;").And.Contain("Travel.Pending = null;"));
    }

    /// <summary>
    /// The connect and entry of a server move (MigrateAsync) and of the return to character select (ReturnAsync) run for
    /// seconds; a return to the login scene, the session's exit or the next move gives them up. They carry their move's
    /// ticket and a token that is cancelled then: a late entry's connection is let go (no entry taken over the login scene or
    /// a newer session, no field loaded) and a late failure shows no box and runs no second return or give-up. Before, both
    /// ran on the session's exit token only, so a late success overwrote the next session's connection and a late failure
    /// raised the disconnect box (or the give-up's quit) over the login scene.
    /// </summary>
    [Test]
    public void GivenUpMovesTakeAndShowNothing()
    {
        var game = GameDir();
        var mig = File.ReadAllText(Path.Combine(game, "net", "LiveSession.Migration.cs"));
        Assert.That(Block(mig, "void OnGameToGame("), Does.Contain("int ticket = NextMove(out var moveCt);").And.Contain("MigrateAsync(m, ticket, moveCt);"));
        var quit = File.ReadAllText(Path.Combine(game, "net", "LiveSession.Quit.cs"));
        Assert.That(Block(quit, "void OnGameToLogin("), Does.Contain("int ticket = NextMove(out var moveCt);").And.Contain("ReturnAsync(m, ticket, moveCt);"));
        var live = File.ReadAllText(Path.Combine(game, "net", "LiveSession.cs"));
        Assert.That(Block(live, "public override void _ExitTree()"), Does.Contain("CancelPendingMove();"));
        foreach (var (text, header, taken) in new[] { (mig, "async Task MigrateAsync(", "if (Stale()) { t.Dispose(); return; }"),
                                                     (quit, "async System.Threading.Tasks.Task ReturnAsync(", "if (Stale()) { next.Dispose(); return; }") })
        {
            var body = Block(text, header);
            Assert.That(body, Does.Contain("bool Stale() => ct.IsCancellationRequested || ticket != moveTicket;").And.Contain(taken), header);
            Assert.That(body, Does.Not.Contain("exitCts").And.Not.Contain("ct: exit"), header + " runs on the move's token");
            var catches = Regex.Matches(body, @"catch \((?<type>[\w.]+)[^)]*\)[^{]*\{(?<first>[^\n]*\n[^\n]*)");
            Assert.That(catches, Is.Not.Empty, header);
            foreach (Match c in catches)
            {
                if (c.Groups["type"].Value.EndsWith("OperationCanceledException", StringComparison.Ordinal)) continue;
                Assert.That(c.Groups["first"].Value, Does.Contain("Stale()"), header + ": " + c.Value);
            }
        }
        Assert.That(Block(mig, "async Task MigrateAsync("), Does.Contain("ServerMove(GetTree(), entry.Field.MapId, abandoned: () => ticket != moveTicket)"));
    }

    /// <summary>
    /// The quit-and-disconnect ahead of a return to the login scene (the reconnect's session end, the rename quit, the forced
    /// quit) dropped the player and the game connection before the leave ran, so the leave stopped none of the player's kept
    /// effects and never reset the reconnect manager; and a return to character select that failed after its own leave ran
    /// the whole leave a second time at the login scene.
    /// </summary>
    [Test]
    public void TheGameStateIsLeftOnceAndWholly()
    {
        var game = GameDir();
        var live = File.ReadAllText(Path.Combine(game, "net", "LiveSession.cs"));
        var quit = File.ReadAllText(Path.Combine(game, "net", "LiveSession.Quit.cs"));
        var rc = File.ReadAllText(Path.Combine(game, "net", "LiveSession.Reconnect.cs"));

        var leave = Block(quit, "void LeaveGame()");
        Assert.That(leave, Does.Contain("if (gameLeft) return;\n        gameLeft = true;"), "the leave runs once per game state");
        Assert.That(Block(live, "void TakeEntry()"), Does.Contain("gameLeft = false;"), "a new entry is a new game state");

        var send = Block(live, "public System.Threading.Tasks.Task SendRequestQuitAndDisconnect()");
        int gone = send.IndexOf("player = null;", StringComparison.Ordinal);
        Assert.That(send.IndexOf("player.SwimEffectsFree();", StringComparison.Ordinal), Is.InRange(0, gone), "swim effects freed before the player goes");
        Assert.That(send.IndexOf("player.StateEffects.StopAll();", StringComparison.Ordinal), Is.InRange(0, gone), "state effects stopped before the player goes");
        Assert.That(send.IndexOf("game?.Reconnection.Reset();", StringComparison.Ordinal),
            Is.InRange(0, send.IndexOf("game = null;", StringComparison.Ordinal)), "the reconnect manager reset before the game connection goes");

        foreach (var header in new[] { "void OnReconnectSessionEnded()", "void ShowDisconnect(int code)" })
            Assert.That(Block(rc, header), Does.Not.Contain("ReconnectProgressHidden?.Invoke();"),
                header + ": ReturnToLoginScene's ResetReconnect hides the notice, once");
        Assert.That(Block(rc, "void ResetReconnect()"), Does.Contain("ReconnectProgressHidden?.Invoke();"));
    }

    /// <summary>
    /// A music read ahead (a field's cue at its load start, the login cue at the start) keeps up to 4.3 MB for the next cue
    /// start. Its token is taken on the main thread before the pool work is queued, so a cue start before the pool work ran
    /// leaves it nothing to keep; a load freed while it loaded or failed drops its own read ahead, and the session's reset
    /// (a return to the login scene, a lost login connection) and the flow's exit drop any. Before, the pool work took its
    /// snapshot when it ran and nothing dropped a read ahead: an abandoned load's clip stayed until the next cue start.
    /// </summary>
    [Test]
    public void AbandonedLoadsAndLeftSessionsKeepNoMusicReadAhead()
    {
        var game = GameDir();
        string Read(params string[] p) => File.ReadAllText(Path.Combine(new[] { game }.Concat(p).ToArray())).Replace("\r\n", "\n");
        var audio = Read("audio", "FieldAudio.cs");
        var fieldBgm = Block(audio, "public static long ReadAheadFieldBgm(");
        Assert.That(fieldBgm.IndexOf("SoundLibrary.BeginReadAhead()", StringComparison.Ordinal),
            Is.InRange(0, fieldBgm.IndexOf("Task.Run(", StringComparison.Ordinal)), "the field's token is taken before the pool work");
        Assert.That(fieldBgm, Does.Contain("ReadAheadCueStart(cue, token)"));
        Assert.That(fieldBgm, Does.Contain("PackSet.ResolveDirectory("), "field read-ahead resolves Sound/ case-insensitively");
        Assert.That(fieldBgm, Does.Contain("PackSet.ResolveFile(dir, \"MS2Sound.fev\")"), "field read-ahead resolves MS2Sound.fev case-insensitively");
        var loginBgm = Block(Read("flow", "GameFlow.cs"), "void ReadAheadLoginBgm(");
        Assert.That(loginBgm.IndexOf("SoundLibrary.BeginReadAhead()", StringComparison.Ordinal),
            Is.InRange(0, loginBgm.IndexOf("Task.Run(", StringComparison.Ordinal)), "the login token is taken before the pool work");
        Assert.That(loginBgm, Does.Contain("ReadAheadCueStart(login, token)"));
        Assert.That(loginBgm, Does.Contain("PackSet.ResolveDirectory("), "login read-ahead resolves Sound/ case-insensitively");
        Assert.That(loginBgm, Does.Contain("PackSet.ResolveFile(dir, \"MS2Sound.fev\")"), "login read-ahead resolves MS2Sound.fev case-insensitively");

        var field = Read("scripts", "Field.cs");
        Assert.That(field, Does.Contain("bgmReadAhead = FieldAudio.ReadAheadFieldBgm("));
        Assert.That(Block(field, "if (began && !IsLoaded)"), Does.Contain("FieldAudio.DropReadAhead(bgmReadAhead);"), "freed while it loaded");
        Assert.That(Block(Block(field, "public override async void _Ready()"), "catch (Exception ex)"),
            Does.Contain("FieldAudio.DropReadAhead(bgmReadAhead);"), "a failed load");

        Assert.That(Block(audio, "public static void ResetSession()"), Does.Contain("SoundLibrary.DropReadAhead();"));
        Assert.That(Block(Read("net", "LiveSession.SessionReset.cs"), "SessionResetRegistry EnsureSessionResets()"),
            Does.Contain("r.Register(\"musicReadAhead\", FieldAudio.ResetSession);"));
        Assert.That(Block(Read("flow", "GameFlow.cs"), "public override void _ExitTree()"), Does.Contain("FieldAudio.ResetSession();"));
    }

    /// <summary>The flow's start resets the session before it reads the login music ahead: a reset there never drops the
    /// read ahead the login screen's cue start takes.</summary>
    [Test]
    public void TheLoginReadAheadStartsAfterTheSessionReset()
    {
        var ready = Block(File.ReadAllText(Path.Combine(GameDir(), "flow", "GameFlow.cs")), "public override void _Ready()");
        int reset = ready.IndexOf("Session.Reset();", StringComparison.Ordinal);
        int read = ready.IndexOf("ReadAheadLoginBgm();", StringComparison.Ordinal);
        Assert.That(reset, Is.GreaterThanOrEqualTo(0), "the start resets the session");
        Assert.That(read, Is.GreaterThan(reset), "the login read ahead starts after the session reset");
    }

    /// <summary>A server's message box notice that comes with the entry, before the HUD listens, waits for that HUD: the change to
    /// the loading scene closes the boxes of the scene before. A new entry starts with none.</summary>
    [Test]
    public void AnEntrysNoticeWaitsForTheHud()
    {
        var game = GameDir();
        var live = File.ReadAllText(Path.Combine(game, "net", "LiveSession.cs"));
        Assert.That(live, Does.Match(@"if \(Notice != null\) Notice\(n\);\s*else if \(n\.IsEntryBox\) entryNotices\.Add\(n\);"));
        Assert.That(Block(live, "void TakeEntry()"), Does.Contain("entryNotices.Clear();"));
        var hud = File.ReadAllText(Path.Combine(game, "ui", "HudScene.cs"));
        Assert.That(hud, Does.Match(@"live\.Notice \+= onNotice;\s*live\.ShowEntryNotices\(\);"));
        var show = Block(File.ReadAllText(Path.Combine(game, "net", "LiveSession.FrontEnd.cs")), "public void ShowEntryNotices()");
        Assert.That(show, Does.Match(@"(?s)MessageBoxQueue\.Show\(box\);.*entryNotices\.Clear\(\);"));
    }

    /// <summary>The text from <paramref name="header"/> to the brace that closes the block it opens.</summary>
    static string Block(string text, string header)
    {
        text = text.Replace("\r\n", "\n");
        int at = text.IndexOf(header, StringComparison.Ordinal);
        Assert.That(at, Is.GreaterThanOrEqualTo(0), header + " not found");
        int open = text.IndexOf('{', at), depth = 0;
        for (int i = open; i < text.Length; i++)
        {
            if (text[i] == '{') depth++;
            else if (text[i] == '}' && --depth == 0) return text[at..(i + 1)];
        }
        Assert.Fail(header + ": no closing brace");
        return "";
    }

    static string GameDir()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (Directory.Exists(Path.Combine(d.FullName, "src", "Ms2.Net")) && File.Exists(Path.Combine(d.FullName, "game", "project.godot")))
                return Path.Combine(d.FullName, "game");
        throw new DirectoryNotFoundException("game/ not found above " + AppContext.BaseDirectory);
    }
}

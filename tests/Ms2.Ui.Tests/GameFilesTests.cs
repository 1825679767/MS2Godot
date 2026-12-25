using Ms2.Formats.World;
using Ms2.Ui.Hud;
using Ms2.Ui.Launch;
using Ms2.Ui.Phone;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// A server's own game files: what the list keeps of them, the row in the dialog, when the game has to start again, and what it leaves
/// for the next start. The addresses are of the range reserved for documentation; no folder here holds a client's files but the last test's.
/// </summary>
[TestFixture]
public class GameFilesTests
{
    const string Korean = "/games/kms/Data", Global = "/games/gms/Data", Chinese = "/games/cms/Data";
    string dir;
    string StorePath => Path.Combine(dir, ServerList.DefaultFileName);

    [SetUp]
    public void SetUp() => Directory.CreateDirectory(dir = Path.Combine(TestContext.CurrentContext.WorkDirectory, "files-" + Guid.NewGuid().ToString("N")));
    [TearDown]
    public void TearDown() { try { Directory.Delete(dir, true); } catch (IOException) { } }

    sealed class Page
    {
        public ServerBrowser B;
        public readonly List<string> Done = new();
        public readonly Dictionary<string, FolderAnswer> Folders = new() { [Korean] = new(null, ServerKind.Korean), [Global] = new(null, ServerKind.Global), [Chinese] = new(null, ServerKind.Chinese) };
        public Dictionary<string, TaskCompletionSource<FolderAnswer>> Waiting;
        public bool Streaming;
        public string Loaded = Korean, Common = Korean;
        public RestartAnswer Restart = RestartAnswer.Goes;
        public bool Ends = true;
    }

    /// <summary>Two servers of the common, Korean files and one with the global files as its own.</summary>
    Page Open(Action<ServerList> change = null)
    {
        File.Delete(StorePath);
        var list = ServerList.Load(StorePath);
        for (int i = 0; i < 3; i++) list.Add("S" + i, $"192.0.2.{i + 1}:6553", out _);
        list.UseFiles(2, Global);
        change?.Invoke(list);
        Assert.That(list.Save(StorePath, out _), Is.True);
        return Again();
    }

    Page Again()
    {
        var p = new Page();
        p.B = new ServerBrowser(ServerList.Load(StorePath), StorePath)
        {
            Text = k => k is LaunchText.FilesOf or LaunchText.Restarting or LaunchText.AskClose or LaunchText.AskGlobal or LaunchText.AskKorean or LaunchText.AskChinese ? k + " {0}" : k,
            Streaming = () => p.Streaming, Now = () => new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc),
            Probe = (_, _, _) => Task.FromResult(new ServerAnswer(true, 5)),
            Connecting = (h, port) => p.Done.Add($"connect {h}:{port}"), SinglePlayer = () => p.Done.Add("single"),
            LoadedFiles = () => p.Loaded, CommonFiles = () => p.Common, LoadedGame = () => p.Folders[p.Loaded].Kind, PickFiles = () => p.Done.Add("pick"),
            ReadFiles = d => p.Waiting != null ? (p.Waiting[d] = new()).Task : Task.FromResult(p.Folders.GetValueOrDefault(d, new(LaunchText.FilesGone, ServerKind.Unknown))),
            Restart = (e, d) => { p.Done.Add($"restart {e.Address} {d ?? "common"}"); return p.Restart; },
            EndFor = (e, d) => { p.Done.Add($"end {e.Address} {d ?? "common"}"); return p.Ends; },
        };
        return p;
    }

    static void Go(Page p, string server)
    {
        for (int i = 0; i < p.B.Count; i++) if (p.B.NameOf(i) == server) p.B.Choose(i);
        p.B.Connect();
    }

    // ---- the list's file

    [Test]
    public void TheListKeepsTheFolderAndAnOlderClientLeavesItAlone()
    {
        Open(l => l.AllowFiles(2));
        string text = File.ReadAllText(StorePath);
        Assert.That(text, Does.Contain("\"files\": \"" + Global + "\"").And.Contain("\"any_files\": true"));
        var back = ServerList.Load(StorePath);
        Assert.That(back.Entries.Select(e => (e.Files, e.AnyFiles)), Is.EqualTo(new[] { (null, false), (null, false), (Global, true) }));
        // an older client knows neither word: it has them among those it writes back as they were
        var row = System.Text.Json.JsonDocument.Parse(text).RootElement.GetProperty("servers")[0];
        Assert.That(row.EnumerateObject().Select(x => x.Name), Is.EqualTo(new[] { "name", "address" }), "a server without its own files looks as it always did");
        // and its list has no folders at all
        File.WriteAllText(StorePath, "{ \"servers\": [ { \"name\": \"Old\", \"address\": \"192.0.2.9:6553\" } ] }");
        Assert.That(ServerList.Load(StorePath).Entries.Single().Files, Is.Null);
    }

    [Test]
    public void AnotherAddressKeepsTheFolderAndAsksAboutTheVersionAgain()
    {
        Open(l => l.AllowFiles(2));
        var list = ServerList.Load(StorePath);
        Assert.That(list.Edit(2, "S2", "192.0.2.77:6553", out _), Is.True);
        Assert.That((list.Entries[2].Files, list.Entries[2].AnyFiles), Is.EqualTo((Global, false)));
        list.AllowFiles(2);
        list.Learn(2, ServerKind.Korean);
        Assert.That(list.Entries[2].AnyFiles, Is.False, "the server is of another version now");
    }

    [Test]
    public void TwoClientsKeepEachOthersFolders()
    {
        Open();
        var (a, b) = (ServerList.Load(StorePath), ServerList.Load(StorePath));
        a.UseFiles(0, Global);
        a.Save(StorePath, out _);
        b.Edit(0, "Renamed", "192.0.2.1:6553", out _);
        b.UseFiles(1, Global);
        b.Save(StorePath, out _);
        Assert.That(ServerList.Load(StorePath).Entries.Select(e => (e.Name, e.Files)), Is.EqualTo(new[] { ("Renamed", Global), ("S1", Global), ("S2", Global) }));
        a = ServerList.Load(StorePath);
        a.UseFiles(2, null);
        a.Save(StorePath, out _);
        b.Use(2, new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        b.Save(StorePath, out _);
        Assert.That(ServerList.Load(StorePath).Entries[2].Files, Is.Null, "back to the default stays");
    }

    // ---- connecting

    [Test]
    public void AServerWithTheLoadedFilesIsConnectedToAtOnce()
    {
        var p = Open();
        Go(p, "S0");
        Assert.That(p.Done, Is.EqualTo(new[] { "connect 192.0.2.1:6553" }));
        p.Done.Clear();
        p.Loaded = Global;
        Go(p, "S2");
        Assert.That(p.Done, Is.EqualTo(new[] { "connect 192.0.2.3:6553" }));
    }

    [Test]
    public void OtherFilesStartTheGameAgainOnce()
    {
        var p = Open();
        Go(p, "S2");
        Assert.That(p.Done, Is.EqualTo(new[] { "restart 192.0.2.3:6553 " + Global }));
        Assert.That(p.B.Note, Is.EqualTo(LaunchText.Restarting + " S2"));
        Assert.That(ServerList.Load(StorePath).LastUsed, Is.EqualTo(2), "it is the last played one the next time");
        // while the game goes, nothing on the page starts anything
        p.B.Connect(); p.B.PlaySingle(); p.B.AskEdit(); p.B.AskQuit();
        Assert.That((p.Done.Count, p.B.Question), Is.EqualTo((1, ServerAsk.None)));
        // and from there a server of the common files goes back to them
        p = Again();
        p.Loaded = Global;
        Go(p, "S0");
        Assert.That(p.Done, Is.EqualTo(new[] { "restart 192.0.2.1:6553 common" }));
    }

    [Test]
    public void AFolderThatIsGoneIsToldAndNothingStarts()
    {
        var p = Open(l => l.UseFiles(1, "/removed/Data"));
        Go(p, "S1");
        Assert.That((p.Done.Count, p.B.Note), Is.EqualTo((0, LaunchText.FilesOf + " " + LaunchText.FilesGone)));
        p.Folders[Global] = new(LaunchText.FilesUnread, ServerKind.Unknown);
        Go(p, "S2");
        Assert.That((p.Done.Count, p.B.Note), Is.EqualTo((0, LaunchText.FilesOf + " " + LaunchText.FilesUnread)));
        Go(p, "S0");
        Assert.That(p.Done, Is.EqualTo(new[] { "connect 192.0.2.1:6553" }), "the list works on");
    }

    [Test]
    public void ASlowDiskIsWaitedForAndAnotherChoiceEndsTheWait()
    {
        var p = Open();
        p.Waiting = new();
        Go(p, "S2");
        Assert.That((p.B.Note, p.Done.Count), Is.EqualTo((LaunchText.FilesChecking, 0)));
        var late = p.Waiting[Global];
        p.B.Choose(p.B.Chosen == 0 ? 1 : 0);
        late.SetResult(new(null, ServerKind.Global));
        Assert.That((p.B.Note, p.Done.Count), Is.EqualTo(("", 0)), "the disk answers after the player went on");
        Go(p, "S2");
        p.B.Close();
        p.Waiting[Global].SetResult(new(null, ServerKind.Global));
        Assert.That(p.Done, Is.Empty, "and a page that is gone starts nothing");
    }

    [Test]
    public void WhereTheGameCannotStartItselfItOffersToClose()
    {
        var p = Open();
        p.Restart = RestartAnswer.Cannot;
        Go(p, "S2");
        Assert.That((p.B.Question, p.B.QuestionText, p.B.YesText), Is.EqualTo((ServerAsk.Close, LaunchText.AskClose + " S2", LaunchText.Close)));
        p.B.No();
        Assert.That((p.B.Question, p.Done.Count), Is.EqualTo((ServerAsk.None, 1)));
        p.B.Connect();
        p.B.Yes();
        Assert.That(p.Done[^1], Is.EqualTo("end 192.0.2.3:6553 " + Global));
        p = Open();
        p.Restart = RestartAnswer.Failed;
        Go(p, "S2");
        Assert.That((p.B.Note, p.B.Question, p.B.Leaving), Is.EqualTo((LaunchText.NotStarted, ServerAsk.None, false)));
    }

    /// <summary>The save that marks the server brings in what another client changed: the rows are others after it.</summary>
    [Test]
    public void AnotherClientsChangesDoNotMoveTheServerThatIsStarted()
    {
        foreach (var answer in Enum.GetValues<RestartAnswer>())
        {
            var p = Open();
            p.Restart = answer;
            p.B.Refresh();
            var other = ServerList.Load(StorePath);
            other.RemoveAt(0);
            other.RemoveAt(0);
            other.Add("New", "192.0.2.60:6553", out _);
            Assert.That(other.Save(StorePath, out _), Is.True);
            Go(p, "S2");
            if (answer == RestartAnswer.Goes) Assert.That(p.B.Note, Is.EqualTo(LaunchText.Restarting + " S2"));
            if (answer == RestartAnswer.Cannot) p.B.Yes();
            Assert.That((p.B.Count, p.B.NameOf(p.B.Chosen), p.B.Leaving), Is.EqualTo(answer == RestartAnswer.Failed ? (3, "S2", false) : (2, "S2", true)), answer.ToString());
            for (int i = 0; i < p.B.Count; i++) Assert.That(p.B.StateOf(i), Is.EqualTo(ServerState.Up));
        }
    }

    [Test]
    public void AnEndThatCannotBeKeptLeavesTheListAsItWas()
    {
        var p = Open();
        (p.Restart, p.Ends) = (RestartAnswer.Cannot, false);
        Go(p, "S2");
        p.B.Yes();
        Assert.That((p.B.Note, p.B.NoteInforms, p.B.Leaving), Is.EqualTo((LaunchText.NotStarted, false, false)));
        Assert.That(ServerList.Load(StorePath).LastUsed, Is.EqualTo(-1), "it was not played");
    }

    // ---- files of the other version

    [Test]
    public void ChineseFilesFitAServerOfTheKoreanVersion()
    {
        var p = Open(l => { l.Learn(0, ServerKind.Korean); l.Learn(2, ServerKind.Global); });
        p.Loaded = p.Common = Chinese;
        p.Folders[Global] = p.Folders[Chinese];
        Assert.That(p.B.Note, Is.EqualTo(LaunchText.FilesChinese), "the page says which servers they fit");
        Assert.That(p.B.NoteInforms, Is.True, "nothing went wrong: not in the colour of an error");
        Go(p, "S2");
        Assert.That((p.B.Question, p.B.QuestionText), Is.EqualTo((ServerAsk.Files, LaunchText.AskChinese + " S2")));
        p.B.No();
        Go(p, "S0");
        Assert.That((p.B.Question, p.Done.Count), Is.EqualTo((ServerAsk.None, 1)));
    }

    [Test]
    public void FilesOfTheOtherVersionAreToldBeforeConnecting()
    {
        var p = Open(l => { l.Learn(0, ServerKind.Global); l.Learn(2, ServerKind.Korean); });
        Go(p, "S0");
        Assert.That((p.B.Question, p.B.QuestionText, p.Done.Count), Is.EqualTo((ServerAsk.Files, LaunchText.AskGlobal + " S0", 0)));
        // to the row in the dialog
        p.B.Yes();
        Assert.That((p.B.Question, p.B.AtFiles, p.B.NameText, p.B.Files), Is.EqualTo((ServerAsk.Edit, true, "S0", (string)null)));
        p.B.No();
        Go(p, "S2");
        Assert.That(p.B.QuestionText, Is.EqualTo(LaunchText.AskKorean + " S2"), "its own files count, not the loaded ones");
        // connecting all the same is asked once
        p.B.Also();
        Assert.That(p.Done, Is.EqualTo(new[] { "restart 192.0.2.3:6553 " + Global }));
        p = Again();
        Go(p, "S0");
        p.B.Also();
        Assert.That(p.Done, Is.EqualTo(new[] { "connect 192.0.2.1:6553" }));
        p = Again();
        Go(p, "S0");
        Assert.That(p.Done, Is.EqualTo(new[] { "connect 192.0.2.1:6553" }));
    }

    // ---- the dialog

    [Test]
    public void TheDialogTakesAFolderAndGivesItBack()
    {
        var p = Open();
        p.B.AskAdd();
        Assert.That((p.B.FilesText, p.B.FilesButton, p.B.Hint), Is.EqualTo((LaunchText.FilesDefault, LaunchText.FilesPick, "")));
        p.B.PressFiles();
        Assert.That(p.Done, Is.EqualTo(new[] { "pick" }));
        p.B.ChoseFiles("/nowhere");
        Assert.That((p.B.Files, p.B.Error), Is.EqualTo(((string)null, LaunchText.FilesGone)));
        p.B.ChoseFiles(Global);
        Assert.That((p.B.Files, p.B.FilesText, p.B.FilesButton, p.B.Hint, p.B.Error), Is.EqualTo((Global, LaunchText.Global + " \u00b7 \u2026/gms/Data", LaunchText.FilesDefault, LaunchText.FilesHint, "")));
        (p.B.NameText, p.B.AddressText) = ("New", "192.0.2.50:6553");
        p.B.Yes();
        Assert.That(ServerList.Load(StorePath).Entries[^1].Files, Is.EqualTo(Global));
        Assert.That(p.B.FilesOf(p.B.Chosen), Is.EqualTo("\u2026/gms/Data"));
        p.B.AskEdit();
        Assert.That(p.B.FilesText, Does.StartWith(LaunchText.Global), "the version is read again for the dialog");
        p.B.PressFiles();
        p.B.Yes();
        Assert.That(ServerList.Load(StorePath).Entries[^1].Files, Is.Null);
        // the folder of all servers is no own one
        p.B.AskEdit();
        p.B.ChoseFiles(Korean + "/");
        Assert.That(p.B.Files, Is.Null);
    }

    [Test]
    public void AFolderThatIsStillReadIsNotSavedAndADialogThatIsGoneTakesNone()
    {
        var p = Open();
        p.Waiting = new();
        p.B.AskAdd();
        (p.B.NameText, p.B.AddressText) = ("New", "192.0.2.50:6553");
        p.B.ChoseFiles(Global);
        Assert.That(p.B.FilesText, Is.EqualTo(LaunchText.FilesChecking));
        p.B.Yes();
        Assert.That(p.B.Question, Is.EqualTo(ServerAsk.Add), "not yet");
        p.B.No();
        p.B.AskAdd();
        p.Waiting[Global].SetResult(new(null, ServerKind.Global));
        Assert.That((p.B.Files, p.B.FilesText), Is.EqualTo(((string)null, LaunchText.FilesDefault)));
    }

    [Test]
    public void AWrongChoiceDoesNotEndTheReadingOfTheFolderItHas()
    {
        var p = Open();
        p.Waiting = new();
        Go(p, "S1");
        p.B.Choose(2);
        p.B.AskEdit();
        p.B.ChoseFiles("/nowhere");
        p.Waiting[Global].SetResult(new(null, ServerKind.Global));
        p.Waiting["/nowhere"].SetResult(new(LaunchText.FilesGone, ServerKind.Unknown));
        p.Waiting[Global].SetResult(new(null, ServerKind.Global));
        Assert.That((p.B.Files, p.B.Error), Is.EqualTo((Global, LaunchText.FilesGone)));
        Assert.That(p.B.FilesText, Does.StartWith(LaunchText.Global));
    }

    [Test]
    public void NoFolderShowsOnAStream()
    {
        var p = Open(l => l.Learn(2, ServerKind.Korean));
        p.Streaming = true;
        for (int i = 0; i < p.B.Count; i++) Assert.That(p.B.FilesOf(i), Is.EqualTo(i == 2 ? LaunchText.FilesOwn : ""));
        p.B.AskAdd();
        p.B.PressFiles();
        Assert.That((p.Done.Count, p.B.Error), Is.EqualTo((0, LaunchText.Streamer)), "the choice of a folder shows the disk");
        p.B.ChoseFiles(Global);
        Assert.That(p.B.FilesText, Is.EqualTo(LaunchText.Global + " \u00b7 " + LaunchText.FilesOwn));
        p.B.No();
        p.B.Choose(2);
        p.B.Connect();
        p.B.Yes();
        Assert.That((p.B.Question, p.B.Note), Is.EqualTo((ServerAsk.None, LaunchText.Streamer)));
    }

    // ---- the window and the page for fingers

    [Test]
    public void TheWindowReachesTheRowByMouseAndKeys()
    {
        var p = Open(l => l.Learn(0, ServerKind.Global));
        var w = new ServerWindow(p.B) { Sound = _ => { } };
        p.B.AskAdd();
        foreach (var part in new[] { ServerSpot.Files, ServerSpot.FilesSet })
        {
            var b = w.BoxOf(part);
            w.MouseDown(b.X + 5, b.Y + 5);
            w.MouseUp(b.X + 5, b.Y + 5);
        }
        Assert.That(p.Done, Is.EqualTo(new[] { "pick", "pick" }));
        var (address, files, set, yes) = (w.BoxOf(ServerSpot.Address), w.BoxOf(ServerSpot.Files), w.BoxOf(ServerSpot.FilesSet), w.BoxOf(ServerSpot.Yes));
        Assert.That((files.X, set.Right, files.Y - address.Y, files.H, set.Y + set.H / 2), Is.EqualTo((address.X, address.Right, ServerWindow.FieldStep, address.H, files.Y + files.H / 2)), "the row stands in the fields' column");
        Assert.That(yes.Y, Is.GreaterThan(files.Bottom + ServerWindow.ErrorHeight));
        p.B.No();
        p.B.AskAdd();
        var seen = new List<ServerSpot> { w.Focus };
        for (int i = 0; i < 5; i++) { w.Tab(1); seen.Add(w.Focus); }
        Assert.That(seen, Is.EqualTo(new[] { ServerSpot.Name, ServerSpot.Address, ServerSpot.Files, ServerSpot.FilesSet, ServerSpot.Yes, ServerSpot.No }));
        p.B.No();
        // the question with three answers
        Go(p, "S0");
        var three = new[] { ServerSpot.Also, ServerSpot.Yes, ServerSpot.No }.Select(w.BoxOf).ToArray();
        Assert.That(three[0].X - w.AskBox.X, Is.EqualTo(w.AskBox.Right - three[2].Right).Within(0.01));
        Assert.That((three[1].X - three[0].Right, three[2].X - three[1].Right), Is.EqualTo((ServerWindow.AskButtonGap, ServerWindow.AskButtonGap)));
        w.MouseDown(three[1].X + 5, three[1].Y + 5);
        w.MouseUp(three[1].X + 5, three[1].Y + 5);
        Assert.That((p.B.Question, w.Focus), Is.EqualTo((ServerAsk.Edit, ServerSpot.FilesSet)));
    }

    [Test]
    public void ThePageForFingersHasTheRow()
    {
        var p = Open(l => l.Learn(0, ServerKind.Global));
        var w = new ServerPhoneWindow(p.B, new PhoneKit(new PhoneMetrics(PhonePartsTests.Phone, ServerPhoneWindow.Width), new PhonePartsTests.Letters())) { Click = () => { } };
        w.Settle();
        for (int i = 0; i < p.B.Count; i++)
            Assert.That(w.Areas.Select(x => x.Find("server " + i)).First(x => x != null).Texts.Count(t => t.Text == "\u2026/gms/Data"), Is.EqualTo(p.B.NameOf(i) == "S2" ? 1 : 0), "only the row of the server with its own files names them");
        p.B.AskAdd();
        w.Settle();
        PhonePart Part(string name) => w.Popup.Parts.Single(x => x.Name == name);
        Assert.That((Part("files").Box.X, Part("files set").Box.Right), Is.EqualTo((w.AddressField.X, w.AddressField.Right)));
        Part("files").Tap();
        Assert.That(p.Done, Is.EqualTo(new[] { "pick" }));
        p.B.ChoseFiles(Global);
        w.Settle();
        Assert.That(Part("files").Texts.Single().Text, Is.EqualTo(p.B.FilesText));
        p.B.No();
        Go(p, "S0");
        w.Settle();
        var row = new[] { "no", "also", "yes" }.Select(n => Part(n).Box).ToArray();
        Assert.That((row[1].X - row[0].Right, row[0].Y), Is.EqualTo((row[2].X - row[1].Right, row[2].Y)));
        Part("also").Tap();
        Assert.That(p.Done[^1], Is.EqualTo("connect 192.0.2.1:6553"));
    }

    // ---- what the next start gets

    static readonly DateTime Now = DateTime.UtcNow;
    ServerStart Left(string folder = Global) => new() { Folder = folder, Name = "S", Address = "192.0.2.1:6553", From = 7 };

    [Test]
    public void TheNextStartTakesWhatWasLeftOnce()
    {
        string word = Left().Leave(dir);
        string text = File.ReadAllText(Path.Combine(dir, word + ".json"));
        Assert.That(System.Text.Json.JsonDocument.Parse(text).RootElement.EnumerateObject().Select(x => x.Name), Is.EquivalentTo(new[] { "folder", "name", "address", "from" }), "no account, no password, no ticket");
        var args = ServerStart.Arguments(new[] { "--log-file", "x.log", "--", "--nav" }, word);
        Assert.That(args, Is.EqualTo(new[] { "--log-file", "x.log", "--", "--nav", ServerStart.Argument + word }));
        Assert.That(string.Join(" ", args), Does.Not.Contain("gms").And.Not.Contain("192."));
        // a start of another client between them gets nothing
        Assert.That(ServerStart.Take(dir, new[] { "--nav" }, Now), Is.Null);
        var start = ServerStart.Take(dir, args, Now);
        Assert.That((start.Folder, start.Server.Address, start.From), Is.EqualTo((Global, "192.0.2.1:6553", 7)));
        Assert.That(ServerStart.Take(dir, args, Now), Is.Null, "a start happens once, whatever comes of it");
        Assert.That(Directory.GetFiles(dir), Is.Empty);
        Assert.That(ServerStart.Take(dir, new[] { ServerStart.Argument + "../servers" }, Now), Is.Null);
    }

    [Test]
    public void ATicketStaysBehind()
    {
        var args = ServerStart.Arguments(new[] { "30000", "--ticket=secret", "--ip=192.0.2.8", "--port=1", "--server-dialect=stock", ServerStart.Argument + "0", "--console" }, "w");
        Assert.That(args, Is.EqualTo(new[] { "30000", "--console", "--", ServerStart.Argument + "w" }));
        Assert.That(ServerStart.Arguments(new[] { "--server-dialect=stock" }, "w"), Does.Contain("--server-dialect=stock"), "without a server it is for those of the list");
    }

    [Test]
    public void AStartByHandCountsForSomeMinutes()
    {
        Left().LeaveForHand(dir);
        Assert.That(ServerStart.Take(dir, Array.Empty<string>(), Now)?.Folder, Is.EqualTo(Global));
        Left().LeaveForHand(dir);
        Assert.That(ServerStart.Take(dir, Array.Empty<string>(), Now + TimeSpan.FromMinutes(20)), Is.Null);
        Left().Leave(dir);
        ServerStart.Take(dir, Array.Empty<string>(), Now + TimeSpan.FromHours(2));
        Assert.That(Directory.GetFiles(dir), Is.Empty, "what nobody came for goes");
        File.WriteAllText(Path.Combine(dir, new string('a', 32) + ".json"), "{ cut");
        Assert.That(ServerStart.Take(dir, new[] { ServerStart.Argument + new string('a', 32) }, Now), Is.Null, "a damaged one is a start as always");
    }

    [Test]
    public void AStartThatNamesItsOwnServerLeavesTheOneByHand()
    {
        Left().LeaveForHand(dir);
        foreach (string own in new[] { "--ip=192.0.2.8", "--ticket=x", ServerStart.Argument + "../servers", ServerStart.Argument + new string('b', 32) })
            Assert.That(ServerStart.Take(dir, new[] { own }, Now), Is.Null, own);
        Assert.That(ServerStart.Take(dir, new[] { "--nav" }, Now)?.Folder, Is.EqualTo(Global));
    }

    /// <summary>A server given on the command line is played with the files the list has for it.</summary>
    [Test]
    public void TheListKnowsTheFilesOfAnAddress()
    {
        var list = ServerList.Load(StorePath);
        foreach (var (name, address) in new[] { ("Korean", "game.example:6553"), ("Global", "game.example:6554"), ("Old", "192.0.2.9:6553"), ("New", "192.0.2.9:6553") }) list.Add(name, address, out _);
        list.UseFiles(1, Global);
        list.UseFiles(2, "/games/old/Data");
        list.UseFiles(3, Global);
        list.Use(2, Now.AddDays(-2));
        list.Use(3, Now);
        Assert.That(list.FilesOf("GAME.example", 6554), Is.EqualTo(Global));
        Assert.That(list.FilesOf("game.example", 6553), Is.Null, "the files of all servers");
        Assert.That(list.FilesOf("game.example", 6555), Is.Null, "a server that is not in the list");
        Assert.That(list.FilesOf("192.0.2.9", 6553), Is.EqualTo(Global), "two entries: the one used last");

        // the command line: only a start that goes on to the server takes its files; an address alone opens the launcher page
        string Files(string account, params string[] args) => LaunchRoute.LiveFiles(Ms2.Net.LauncherArgs.Parse(args), account, () => list);
        Assert.That(Files(null, "--ip=game.example", "--port=6554", "--ticket=t"), Is.EqualTo(Global));
        Assert.That(Files("id:pw", "--ip=game.example", "--port=6554"), Is.EqualTo(Global));
        Assert.That(Files(null, "--ip=game.example", "--port=6554"), Is.Null, "an address alone");
        Assert.That(Files(null, "--ip=game.example", "--port=6553", "--ticket=t"), Is.Null, "no files of its own");
        Assert.That(Files("id:pw"), Is.Null, "no address");
    }

    /// <summary>The line a Windows program gets, cut as the system cuts it (CommandLineToArgvW).</summary>
    static List<string> Cut(string line)
    {
        var (args, now, quoted, any) = (new List<string>(), new System.Text.StringBuilder(), false, false);
        for (int i = 0; i < line.Length; i++)
        {
            int n = 0;
            while (i < line.Length && line[i] == '\\') { n++; i++; }
            if (n > 0) any = true;
            if (i < line.Length && line[i] == '"')
            {
                now.Append('\\', n / 2);
                if (n % 2 == 1) now.Append('"'); else quoted = !quoted;
                any = true;
                continue;
            }
            now.Append('\\', n);
            if (i == line.Length) break;
            if (!quoted && (line[i] is ' ' or '\t')) { if (any) args.Add(now.ToString()); now.Clear(); any = false; continue; }
            now.Append(line[i]);
            any = true;
        }
        if (any) args.Add(now.ToString());
        return args;
    }

    [Test]
    public void AWindowsProgramGetsTheArgumentsAsTheyWere()
    {
        var own = new[] { "--log-file", "C:\\my games\\", "C:\\plain\\", "a\"b", "a \"b\\\"", "\\\\pc\\share (2)\\\\", "", "a\tb\\", "k=\uac00\\", "--" };
        // what the engine does with each (OS_Windows::_quote_command_line_argument)
        static string Engine(string a) => a.IndexOfAny(" &()[]{}^=;!'+,`~".ToCharArray()) >= 0 ? "\"" + a + "\"" : a;
        static List<string> Got(string[] own, Func<string, string> with) => Cut(string.Join(' ', ServerStart.Arguments(own.Select(with), "w").Select(Engine)));
        Assert.That(Got(own, ServerStart.ForWindows), Is.EqualTo(own.Append(ServerStart.Argument + "w")));
        Assert.That(Got(new[] { "C:\\my games\\" }, a => a), Has.Count.EqualTo(1), "without it the word is lost in the folder");
    }

    // ---- the folder

    [Test]
    public void ACutPathHasNoHalfLetter()
    {
        for (int i = 0; i < 3; i++)
            Assert.That(GameFolder.End("/x/" + new string('a', i) + string.Concat(Enumerable.Repeat("\ud83c\udf41", 30)) + "/Data").EnumerateRunes(), Has.None.EqualTo(System.Text.Rune.ReplacementChar));
    }

    [TestCase("/opt/games/GMS2/Data", "\u2026/GMS2/Data")]
    [TestCase("C:\\GMS2\\Data\\", "\u2026/GMS2/Data")]
    [TestCase("/Data", "Data")]
    [TestCase("/a/MapleStory 2 of the global servers/Data", "\u2026")]
    public void TheEndOfAFolderIsShort(string path, string end)
    {
        Assert.That(GameFolder.End(path), Does.StartWith(end));
        Assert.That(GameFolder.End(path).Length, Is.LessThanOrEqualTo(24));
    }

    [Test]
    public void AFolderIsCheckedAsTheSetupScreenDoes()
    {
        Assert.That(GameFolder.Read(null).Problem, Is.EqualTo(LaunchText.FilesNone));
        Assert.That(GameFolder.Read(Path.Combine(dir, "gone")).Problem, Is.EqualTo(LaunchText.FilesGone));
        Assert.That(GameFolder.Read(dir).Problem, Is.EqualTo(LaunchText.FilesNoXml));
        File.WriteAllText(Path.Combine(dir, "Xml.m2d"), "no pack");
        Assert.That(GameFolder.Read(dir).Problem, Is.EqualTo(LaunchText.FilesNoModel));
        Directory.CreateDirectory(Path.Combine(dir, "Resource", "Model"));
        File.WriteAllText(Path.Combine(dir, "Resource", "Model", "a.m2d"), "no pack");
        Assert.That(GameFolder.Read(dir).Problem, Is.EqualTo(LaunchText.FilesUnread), "and more: its packs have to open");
        Assert.That(LaunchText.Of(LaunchText.FilesNoXml), Is.EqualTo("Xml.m2d is not in this folder. Choose the client's Data folder."));
    }

    /// <summary>A split archive that lacks one of its part files: the client opens it with a message box and plays without; here the
    /// folder is refused before the game starts with it.</summary>
    [Test]
    public void AFolderThatLacksAPartIsRefused()
    {
        if (Environment.GetEnvironmentVariable(DataSets.Cms2Var) is not { Length: > 0 } data) { Assert.Ignore("MS2_CMS2_DATA is not set"); return; }
        Directory.CreateDirectory(Path.Combine(dir, "Resource", "Model"));
        foreach (string file in Directory.GetFiles(data, "Xml.m2*")) File.CreateSymbolicLink(Path.Combine(dir, Path.GetFileName(file)), file);
        string[] split = Directory.GetFiles(Path.Combine(data, "Resource"), "Movie*.m2*");
        Assert.That(split, Has.Length.GreaterThan(2), "one index and several parts");
        File.WriteAllText(Path.Combine(dir, "Resource", "Model", "a.m2d"), "");
        foreach (string file in split) File.CreateSymbolicLink(Path.Combine(dir, "Resource", Path.GetFileName(file)), file);
        Assert.That(GameFolder.Read(dir), Is.EqualTo(new FolderAnswer(null, ServerKind.Chinese)));
        File.Delete(Path.Combine(dir, "Resource", Path.GetFileName(split.First(f => f.EndsWith(".m2d")))));
        Assert.That(GameFolder.Read(dir).Problem, Is.EqualTo(LaunchText.FilesPart));
    }

    /// <summary>Another form of the two values, a newer version's: the server is shown, the value stays until the player chooses a folder here.</summary>
    [Test]
    public void AnotherFormOfTheValuesHidesNoServer()
    {
        string path = Path.Combine(dir, "servers.json");
        File.WriteAllText(path, """{"servers":[{"name":"A","address":"192.0.2.1:6553","files":{"path":"x"},"any_files":"some"}]}""");
        var list = ServerList.Load(path);
        Assert.That((list.Count, list.Entries[0].Files, list.Entries[0].AnyFiles), Is.EqualTo((1, (string)null, false)));
        list.Use(0, DateTime.UtcNow);
        Assert.That(list.Save(path, out _), Is.True);
        var row = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))["servers"][0];
        Assert.That(((string)row["files"]["path"], (string)row["any_files"]), Is.EqualTo(("x", "some")));
        list.UseFiles(0, "/b/Data");
        list.AllowFiles(0);
        Assert.That(list.Save(path, out _), Is.True);
        Assert.That(File.ReadAllText(path), Does.Contain("/b/Data").And.Not.Contain("some").And.Not.Contain("\"path\""));
        Assert.That(ServerList.Load(path).Entries[0], Has.Property("Files").EqualTo("/b/Data").And.Property("AnyFiles").True);
    }

    [TestCase("MS2_DATA", ServerKind.Korean)]
    [TestCase("MS2_GMS2_DATA", ServerKind.Global)]
    [TestCase("MS2_CMS2_DATA", ServerKind.Chinese)]
    public void TheVersionComesFromTheFiles(string variable, ServerKind kind)
    {
        if (Environment.GetEnvironmentVariable(variable) is not { Length: > 0 } data) { Assert.Ignore(variable + " is not set"); return; }
        Assert.That(GameFolder.Read(data), Is.EqualTo(new FolderAnswer(null, kind)));
    }
}

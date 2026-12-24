using System.Net;
using System.Net.Sockets;
using Ms2.Formats.World;
using Ms2.Ui.Hud;
using Ms2.Ui.Launch;
using Ms2.Ui.Phone;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The page before the login without its drawing: what its buttons do (<see cref="ServerBrowser"/>), and the mouse, the keys and the
/// fingers on its two looks. The addresses are of the range reserved for documentation, and the answers are given by the tests.
/// </summary>
[TestFixture]
public class ServerBrowserTests
{
    string dir;
    string StorePath => Path.Combine(dir, ServerList.DefaultFileName);

    [SetUp]
    public void SetUp() => Directory.CreateDirectory(dir = Path.Combine(TestContext.CurrentContext.WorkDirectory, "browser-" + Guid.NewGuid().ToString("N")));
    [TearDown]
    public void TearDown() { try { Directory.Delete(dir, true); } catch (IOException) { } }

    sealed class Page
    {
        public ServerBrowser B;
        public readonly List<string> Done = new();
        public readonly Dictionary<string, ServerAnswer> Answers = new();
        public readonly Dictionary<string, TaskCompletionSource<ServerAnswer>> Waiting = new();
        public bool Streaming;
        public string Names => string.Join(", ", Enumerable.Range(0, B.Count).Select(B.NameOf));
    }

    /// <summary>A page with this many servers; -1 = with the list the last one saved.</summary>
    Page Open(int servers, bool wait = false)
    {
        if (servers >= 0) File.Delete(StorePath);
        var list = ServerList.Load(StorePath);
        for (int i = 0; i < servers; i++) list.Add("S" + i, $"192.0.2.{i + 1}:6553", out _);
        var p = new Page();
        p.B = new ServerBrowser(list, StorePath)
        {
            Text = k => k == LaunchText.Ms ? "{0} ms" : k == LaunchText.AskRemove ? "remove {0}" : k,
            Streaming = () => p.Streaming, Now = () => new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc),
            Probe = (host, port, stop) => wait ? (p.Waiting[host] = new()).Task : Task.FromResult(p.Answers.GetValueOrDefault(host)),
            Connecting = (h, port) => p.Done.Add($"connect {h}:{port}"), SinglePlayer = () => p.Done.Add("single"),
            Options = () => p.Done.Add("options"), Quitting = () => p.Done.Add("quit"),
        };
        return p;
    }

    [Test]
    public void ConnectingMarksTheServerAndPutsItFirstTheNextTime()
    {
        var p = Open(3);
        p.B.Choose(2);
        p.B.Connect();
        Assert.That(p.Done, Is.EqualTo(new[] { "connect 192.0.2.3:6553" }));
        var again = Open(-1);
        Assert.That(again.Names, Is.EqualTo("S2, S0, S1"));
        Assert.That((again.B.IsLast(0), again.B.IsLast(1), again.B.Chosen), Is.EqualTo((true, false, 0)));
        // the rows are not the entries' numbers any more
        again.B.Choose(1);
        again.B.Connect();
        Assert.That(again.Done, Is.EqualTo(new[] { "connect 192.0.2.1:6553" }));
    }

    [Test]
    public void AServerThatDoesNotAnswerCanStillBeChosenAndConnectedTo()
    {
        var p = Open(2);
        p.Answers["192.0.2.1"] = new ServerAnswer(true, 40, ServerKind.Global);
        p.B.Refresh();
        Assert.That((p.B.StateOf(0), p.B.BarsOf(0), p.B.MsText(0), p.B.KindText(0)), Is.EqualTo((ServerState.Up, 4, "40 ms", LaunchText.Global)));
        Assert.That((p.B.StateOf(1), p.B.BarsOf(1), p.B.MsText(1), p.B.StateText(1)), Is.EqualTo((ServerState.Down, 0, "", LaunchText.Down)));
        p.B.Choose(1);
        p.B.Connect();
        p.B.Yes();
        Assert.That(p.Done, Is.EqualTo(new[] { "connect 192.0.2.2:6553" }));
        Assert.That(ServerList.Load(StorePath).Entries[0].Kind, Is.EqualTo(ServerKind.Global), "the game a server runs is kept");
    }

    [TestCase(1, 4)]
    [TestCase(80, 4)]
    [TestCase(81, 3)]
    [TestCase(150, 3)]
    [TestCase(151, 2)]
    [TestCase(250, 2)]
    [TestCase(251, 1)]
    public void TheBarsGoByTheTime(int ms, int bars)
    {
        var p = Open(1);
        p.Answers["192.0.2.1"] = new ServerAnswer(true, ms);
        p.B.Refresh();
        Assert.That(p.B.BarsOf(0), Is.EqualTo(bars));
    }

    [Test]
    public void AnAnswerThatComesLateGoesToItsOwnServer()
    {
        var p = Open(3, wait: true);
        p.B.Refresh();
        Assert.That((p.B.Pending, p.B.StateOf(0)), Is.EqualTo((3, ServerState.Asking)));
        var second = p.Waiting["192.0.2.2"];
        p.B.AskRemove();
        p.B.Yes();
        Assert.That(p.Names, Is.EqualTo("S1, S2"));
        second.SetResult(new ServerAnswer(true, 10));
        Assert.That((p.B.StateOf(0), p.B.StateOf(1)), Is.EqualTo((ServerState.Up, ServerState.Asking)));
        // the one that is gone says nothing any more, and an older answer does not go to the server's new address
        p.Waiting["192.0.2.1"].SetResult(new ServerAnswer(true, 10));
        var old = p.Waiting["192.0.2.3"];
        p.B.Choose(1);
        p.B.AskEdit();
        p.B.AddressText = "192.0.2.4:6553";
        p.B.Yes();
        old.SetResult(new ServerAnswer(true, 10));
        Assert.That(p.B.StateOf(1), Is.EqualTo(ServerState.Asking));
        p.Waiting["192.0.2.4"].SetResult(default);
        Assert.That(p.B.StateOf(1), Is.EqualTo(ServerState.Down));
        p.B.Refresh();
        p.B.Close();
        p.Waiting["192.0.2.2"].SetResult(default);
        Assert.That(p.B.StateOf(0), Is.EqualTo(ServerState.Up), "a page that is gone hears nothing");
    }

    /// <summary>A server counts its open connections: pressing Refresh again and again, or an address that stands twice, does not add any.</summary>
    [Test]
    public void AServerIsAskedOnceAtATime()
    {
        var p = Open(2, wait: true);
        int asked = 0;
        var probe = p.B.Probe;
        p.B.Probe = (host, port, stop) => { asked++; return probe(host, port, stop); };
        p.B.AskAdd();
        (p.B.NameText, p.B.AddressText) = ("the same", "192.0.2.1:6553");
        p.B.Yes();
        for (int i = 0; i < 5; i++) p.B.Refresh();
        Assert.That(asked, Is.EqualTo(2));
        p.Waiting["192.0.2.1"].SetResult(new ServerAnswer(true, 10));
        Assert.That((p.B.StateOf(0), p.B.StateOf(1), p.B.StateOf(2)), Is.EqualTo((ServerState.Up, ServerState.Asking, ServerState.Up)), "both rows get the answer");
        p.Waiting["192.0.2.2"].SetResult(default);
        Assert.That(p.B.Pending, Is.Zero);
        p.B.Refresh();
        Assert.That(asked, Is.EqualTo(4), "one that answered can be asked again");
        p.B.Close();
    }

    /// <summary>Another client on the same machine adds, changes and removes servers while this page is open.</summary>
    [Test]
    public void AnotherClientsChangesComeWithTheNextSave()
    {
        Open(0).B.Close();
        var first = ServerList.Load(StorePath);
        for (int i = 0; i < 3; i++) first.Add("S" + i, $"192.0.2.{i + 1}:6553", out _);
        Assert.That(first.Save(StorePath, out _), Is.True);
        var p = Open(-1);
        AllUp(p, 9);
        p.B.Refresh();
        p.B.Choose(2);
        var other = ServerList.Load(StorePath);
        other.RemoveAt(0);
        other.Add("theirs", "192.0.2.8:6553", out _);
        other.Save(StorePath, out _);
        p.B.AskEdit();
        p.B.NameText = "mine";
        p.B.Yes();
        Assert.That(p.Names, Is.EqualTo("S1, mine, theirs"));
        Assert.That((p.B.Chosen, p.B.StateOf(2)), Is.EqualTo((1, ServerState.Up)), "the same server is chosen, and the new one was asked");
        // it removed the server this page asks about; every server learns its game, which saves in the middle of the round
        p.B.AskRemove();
        other = ServerList.Load(StorePath);
        other.RemoveAt(1);
        other.Save(StorePath, out _);
        for (int i = 1; i <= 9; i++) p.Answers["192.0.2." + i] = new ServerAnswer(true, 20, ServerKind.Korean);
        Assert.DoesNotThrow(p.B.Refresh);
        Assert.That((p.Names, p.B.Question), Is.EqualTo(("S1, theirs", ServerAsk.None)));
        p.B.Close();
    }

    /// <summary>A list made elsewhere can hold a longer name than the field takes: an edit of the address does not cut it.</summary>
    [Test]
    public void ALongNameFromTheFileIsNotCutByAnEdit()
    {
        string name = new('n', 300);
        File.WriteAllText(StorePath, "{\"servers\":[{\"name\":\"" + name + "\",\"address\":\"192.0.2.1:6553\"}]}");
        var p = Open(-1);
        p.B.AskEdit();
        Assert.That((p.B.NameText, p.B.NameRoom), Is.EqualTo((name, 300)));
        p.B.No();
        p.B.AskAdd();
        Assert.That(p.B.NameRoom, Is.EqualTo(ServerBrowser.NameLength));
        Assert.That(ServerBrowser.AddressLength, Is.GreaterThanOrEqualTo(253 + ":65535".Length), "the longest host name");
    }

    /// <summary>The window's size or the UI scale changes while a question is open: the page takes another look, and the question stands in it.</summary>
    [Test]
    public void AQuestionStaysOpenWhenThePageTakesAnotherLook()
    {
        var p = Open(2);
        AllUp(p, 2);
        p.B.Refresh();
        p.B.AskRemove();
        var w = new ServerWindow(p.B);
        Assert.That(w.Focus, Is.EqualTo(ServerSpot.No));
        w.Enter();
        Assert.That((p.B.Question, p.B.Count, p.Done.Count), Is.EqualTo((ServerAsk.None, 2, 0)), "Enter answers the question and does not connect under it");
    }

    [Test]
    public void AddingAsksInADialogWhichKeepsWhatWasTypedUntilItIsRight()
    {
        var p = Open(1);
        p.B.AskAdd();
        Assert.That((p.B.Question, p.B.HasFields, p.B.Error), Is.EqualTo((ServerAsk.Add, true, "")));
        p.B.AddressText = "192.0.2.9";
        p.B.Yes();
        Assert.That((p.B.Question, p.B.Error), Is.EqualTo((ServerAsk.Add, LaunchText.NoName)));
        p.B.NameText = "New";
        p.B.Yes();
        Assert.That((p.B.Question, p.B.Error, p.B.Count), Is.EqualTo((ServerAsk.Add, LaunchText.OneColon, 1)));
        p.B.AddressText = "192.0.2.9:6553";
        p.B.Yes();
        Assert.That((p.B.Question, p.B.Count, p.B.Chosen, p.B.NameOf(1)), Is.EqualTo((ServerAsk.None, 2, 1, "New")));
        Assert.That(p.B.StateOf(1), Is.EqualTo(ServerState.Down), "the new server is asked at once");
        Assert.That(ServerList.Load(StorePath).Count, Is.EqualTo(2));
    }

    [Test]
    public void EditingKeepsTheServersPlaceAndForgetsWhatWasKnownOfAnotherAddress()
    {
        var p = Open(2);
        p.Answers["192.0.2.2"] = new ServerAnswer(true, 10, ServerKind.Korean);
        p.B.Refresh();
        p.B.Choose(1);
        p.B.AskEdit();
        Assert.That((p.B.NameText, p.B.AddressText), Is.EqualTo(("S1", "192.0.2.2:6553")));
        p.B.NameText = "Mine";
        p.B.Yes();
        Assert.That((p.Names, p.B.Chosen, p.B.StateOf(1), p.B.KindOf(1)), Is.EqualTo(("S0, Mine", 1, ServerState.Up, ServerKind.Korean)));
        p.B.AskEdit();
        p.B.AddressText = "192.0.2.7:6553";
        p.B.Yes();
        Assert.That((p.B.StateOf(1), p.B.KindOf(1)), Is.EqualTo((ServerState.Down, ServerKind.Unknown)));
    }

    [Test]
    public void RemovingAsksFirstAndChoosesTheNextRow()
    {
        var p = Open(3);
        p.B.Choose(1);
        p.B.AskRemove();
        Assert.That(p.B.QuestionText, Is.EqualTo("remove S1"));
        p.B.No();
        Assert.That(p.B.Count, Is.EqualTo(3));
        p.B.AskRemove(); p.B.Yes();
        Assert.That((p.Names, p.B.Chosen), Is.EqualTo(("S0, S2", 1)));
        p.B.AskRemove(); p.B.Yes();
        Assert.That((p.Names, p.B.Chosen), Is.EqualTo(("S0", 0)));
        p.B.AskRemove(); p.B.Yes();
        Assert.That((p.B.Count, p.B.Chosen), Is.EqualTo((0, -1)));
        p.B.Connect();
        Assert.That((p.B.Note, p.Done.Count), Is.EqualTo((LaunchText.Choose, 0)), "without a server the button says what to do");
    }

    [Test]
    public void BackIsOneStepAndTheLastOneAsks()
    {
        var p = Open(1);
        p.B.AskAdd();
        p.B.Back();
        Assert.That((p.B.Question, p.Done.Count), Is.EqualTo((ServerAsk.None, 0)));
        p.B.Back();
        Assert.That(p.B.Question, Is.EqualTo(ServerAsk.Quit));
        p.B.Back();
        Assert.That((p.B.Question, p.Done.Count), Is.EqualTo((ServerAsk.None, 0)));
        p.B.Back(); p.B.Yes();
        Assert.That(p.Done, Is.EqualTo(new[] { "quit" }));
    }

    [Test]
    public void OnAStreamNoNameAndNoAddressShows()
    {
        var p = Open(2);
        p.B.AskEdit();
        p.Streaming = true;
        p.B.StreamingChanged();
        Assert.That(p.B.Question, Is.EqualTo(ServerAsk.None), "a dialog with the address closes");
        for (int i = 0; i < 2; i++)
        {
            Assert.That(p.B.NameOf(i), Does.Not.Contain("S" + i));
            Assert.That(p.B.AddressOf(i), Does.Not.Contain("192"));
        }
        Assert.That(p.B.NameOf(0), Is.Not.EqualTo(p.B.NameOf(1)), "the rows can still be told apart");
        p.B.AskEdit();
        Assert.That((p.B.Question, p.B.Note), Is.EqualTo((ServerAsk.None, LaunchText.Streamer)));
        p.B.AskRemove();
        Assert.That(p.B.QuestionText, Does.Not.Contain("S0"));
        p.B.No();
        p.B.Connect();
        Assert.That(p.Done, Is.EqualTo(new[] { "connect 192.0.2.1:6553" }));
    }

    [Test]
    public void AListThatCannotBeSavedSaysSo()
    {
        var p = Open(0);
        Directory.CreateDirectory(StorePath);       // a folder stands where the file belongs
        p.B.AskAdd();
        (p.B.NameText, p.B.AddressText) = ("New", "192.0.2.9:6553");
        p.B.Yes();
        Assert.That((p.B.Count, p.B.Note), Is.EqualTo((1, LaunchText.NotSaved)));
    }

    // ---- asking a server

    static async Task<ServerAnswer> AskOne(Func<NetworkStream, Task> server, string host = "127.0.0.1")
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        try
        {
            var asked = ServerProbe.Ask(host, ((IPEndPoint)l.LocalEndpoint).Port, CancellationToken.None);
            using var c = await l.AcceptTcpClientAsync();
            await server(c.GetStream());
            return await asked;
        }
        finally { l.Stop(); }
    }

    static byte[] Hello(uint version)
    {
        var f = new byte[25];
        BitConverter.GetBytes(19).CopyTo(f, 2);
        BitConverter.GetBytes((ushort)1).CopyTo(f, 6);
        BitConverter.GetBytes(version).CopyTo(f, 8);
        return f;
    }

    [TestCase(12u, ServerKind.Global)]
    [TestCase(2525u, ServerKind.Korean)]
    [TestCase(1u, ServerKind.Unknown)]
    public async Task AServersHelloSaysWhichGameItRuns(uint version, ServerKind kind)
    {
        var answer = await AskOne(async s => { var h = Hello(version); await s.WriteAsync(h.AsMemory(0, 7)); await s.FlushAsync(); await s.WriteAsync(h.AsMemory(7)); });
        Assert.That((answer.Up, answer.Kind), Is.EqualTo((true, kind)));
    }

    /// <summary>A name with several addresses: the server listens on the last of them only.</summary>
    [Test]
    public async Task AServerIsFoundByItsName()
    {
        var answer = await AskOne(async s => await s.WriteAsync(Hello(2525)), "localhost");
        Assert.That((answer.Up, answer.Kind), Is.EqualTo((true, ServerKind.Korean)));
    }

    /// <summary>The page is left while a server says nothing: its connection goes at once, not when the wait is over.</summary>
    [Test]
    public async Task LeavingThePageEndsItsConnections()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        try
        {
            using var page = new CancellationTokenSource();
            var asked = ServerProbe.Ask("127.0.0.1", ((IPEndPoint)l.LocalEndpoint).Port, page.Token);
            using var c = await l.AcceptTcpClientAsync();
            page.Cancel();
            await asked;
            Assert.That(await c.GetStream().ReadAsync(new byte[1]).AsTask().WaitAsync(TimeSpan.FromSeconds(5)), Is.Zero, "closed, and nothing was sent on it");
        }
        finally { l.Stop(); }
    }

    [Test]
    public async Task ASilentOrStrangeServerIsStillUpAndAClosedPortIsNot()
    {
        var silent = await AskOne(_ => Task.CompletedTask);
        Assert.That((silent.Up, silent.Kind), Is.EqualTo((true, ServerKind.Unknown)));
        var strange = await AskOne(s => s.WriteAsync(new byte[] { 72, 84, 84, 80, 47, 49, 46, 49, 32, 52, 48, 48 }).AsTask());
        Assert.That((strange.Up, strange.Kind), Is.EqualTo((true, ServerKind.Unknown)));
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        int port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        Assert.That((await ServerProbe.Ask("127.0.0.1", port, CancellationToken.None)).Up, Is.False);
        Assert.That((await ServerProbe.Ask("no such host", port, CancellationToken.None)).Up, Is.False);
    }

    // ---- the texts

    [Test]
    public void EveryTextHasItsEnglishWithoutTheClientsTables()
    {
        foreach (var f in typeof(LaunchText).GetFields().Where(f => f.IsLiteral))
        {
            string key = (string)f.GetRawConstantValue();
            Assert.That(LaunchText.Of(key), Is.Not.Empty.And.Not.StartsWith("$"), f.Name);
            Assert.That(LaunchText.Of(key, k => "of the table"), Is.EqualTo("of the table"));
            Assert.That(LaunchText.Of(key, k => k), Is.EqualTo(LaunchText.Of(key)), "a table without the key gives the key back");
        }
    }

    // ---- the desktop's window

    sealed class Win
    {
        public Page P;
        public ServerWindow W;
        public double Now = 100;
        public void Press(ServerSpot part, int row = 0)
        {
            var b = part == ServerSpot.Row ? W.RowBox(row) : W.BoxOf(part);
            W.MouseDown(b.X + b.W / 2, b.Y + b.H / 2);
            W.MouseUp(b.X + b.W / 2, b.Y + b.H / 2);
        }
    }

    static void AllUp(Page p, int servers) { for (int i = 1; i <= servers; i++) p.Answers["192.0.2." + i] = new ServerAnswer(true, 20, ServerKind.Unknown); }

    Win Window(int servers)
    {
        var w = new Win { P = Open(servers) };
        AllUp(w.P, servers);
        w.W = new ServerWindow(w.P.B) { Sound = _ => { }, Clock = () => w.Now };
        w.W.Place(new ServerBox(-500, -200, 1760, 1000));
        w.P.B.Refresh();
        return w;
    }

    [Test]
    public void AServerThatDoesNotAnswerIsAskedAboutFirst()
    {
        var p = Open(2);
        p.B.Refresh();
        p.B.Connect();
        Assert.That((p.B.Question, p.Done.Count, p.B.QuestionText, p.B.YesText), Is.EqualTo((ServerAsk.Down, 0, LaunchText.AskDown, LaunchText.Connect)));
        p.B.No();
        Assert.That((p.B.Question, p.Done.Count, p.B.IsLast(0)), Is.EqualTo((ServerAsk.None, 0, false)), "nothing is remembered as played");
        p.B.Connect();
        p.B.Yes();
        Assert.That((p.B.Question, p.Done.Single()), Is.EqualTo((ServerAsk.None, "connect 192.0.2.1:6553")));

        // one that was not heard yet is connected to at once
        var q = Open(1, wait: true);
        q.B.Refresh();
        q.B.Connect();
        Assert.That((q.B.Question, q.Done.Count), Is.EqualTo((ServerAsk.None, 1)));
    }

    [Test]
    public void AListThatCannotBeWrittenIsSaidOnThePageAndWhyInTheLog()
    {
        var p = Open(1);
        var why = new List<string>();
        p.B.NotSaved = why.Add;
        Directory.CreateDirectory(StorePath);       // a folder where the file belongs
        p.B.Choose(0);
        p.B.AskEdit();
        p.B.NameText = "T";
        p.B.Yes();
        Assert.That((p.B.Question, p.B.Note, p.Names, why.Count), Is.EqualTo((ServerAsk.None, LaunchText.NotSaved, "T", 1)));
        Assert.That(why[0], Does.Not.Contain("192.0.2.1"));
    }

    [Test]
    public void OneClickChoosesAndTwoConnect()
    {
        var w = Window(3);
        w.Press(ServerSpot.Row, 1);
        Assert.That((w.P.B.Chosen, w.P.Done.Count), Is.EqualTo((1, 0)));
        w.Now += 5;
        w.Press(ServerSpot.Row, 1);
        Assert.That(w.P.Done, Is.Empty, "two slow clicks are not a double click");
        w.Now += .2;
        w.Press(ServerSpot.Row, 1);
        Assert.That(w.P.Done, Is.EqualTo(new[] { "connect 192.0.2.2:6553" }));
    }

    [Test]
    public void EveryButtonOfTheWindowDoesItsWork()
    {
        var w = Window(2);
        w.Press(ServerSpot.Single); w.Press(ServerSpot.Options); w.Press(ServerSpot.Connect);
        Assert.That(w.P.Done, Is.EqualTo(new[] { "single", "options", "connect 192.0.2.1:6553" }));
        foreach (var (part, ask) in new[] { (ServerSpot.Add, ServerAsk.Add), (ServerSpot.Edit, ServerAsk.Edit), (ServerSpot.Remove, ServerAsk.Remove), (ServerSpot.Quit, ServerAsk.Quit), (ServerSpot.Close, ServerAsk.Quit) })
        {
            w.Press(part);
            Assert.That(w.P.B.Question, Is.EqualTo(ask));
            w.Press(ServerSpot.Single);
            Assert.That(w.P.Done, Has.Count.EqualTo(3), "nothing behind the question takes a press");
            w.Press(ServerSpot.No);
            Assert.That(w.P.B.Question, Is.EqualTo(ServerAsk.None));
        }
    }

    [Test]
    public void ALongListScrollsAndShowsTheChosenRow()
    {
        var w = Window(12);
        Assert.That((w.W.HasBar, w.W.Scroll.First), Is.EqualTo((true, 0)));
        Assert.That(w.W.Wheel(ServerWindow.Side + 40, ServerWindow.ListY + 40, -1), Is.True);
        Assert.That(w.W.Scroll.First, Is.GreaterThan(0));
        w.P.B.Choose(11);
        Assert.That(w.W.Scroll.First, Is.EqualTo(12 - ServerWindow.MostRows));
        w.P.B.Choose(0);
        Assert.That(w.W.Scroll.First, Is.Zero);
        Assert.That(Window(ServerWindow.MostRows).W.HasBar, Is.False);
        // larger texts have higher rows, and the same list stays full
        w.P.B.Choose(11);
        w.W.SizeTexts(1.5);
        Assert.That((w.W.ShownRows, w.W.Scroll.First), Is.EqualTo((4, 8)));
        Assert.That(w.W.RowBox(3).Bottom, Is.EqualTo(ServerWindow.ListY + ServerWindow.ListHeight).Within(1e-9));
        Assert.That(w.W.RowBox(0).H, Is.GreaterThanOrEqualTo(48 * 1.5));
    }

    [Test]
    public void TheKeysReachEverythingAndOnlyWhatWorks()
    {
        var w = Window(3);
        w.W.Arrow(0, 1);
        Assert.That((w.P.B.Chosen, w.W.Focus), Is.EqualTo((1, ServerSpot.Row)));
        w.W.Enter();
        Assert.That(w.P.Done, Is.EqualTo(new[] { "connect 192.0.2.2:6553" }));
        w.W.Arrow(0, 1); w.W.Arrow(0, 1);
        Assert.That(w.W.Focus, Is.Not.EqualTo(ServerSpot.Row), "past the last row the keys leave the list");
        var seen = new HashSet<ServerSpot>();
        for (int i = 0; i < 20; i++) { w.W.Tab(1); seen.Add(w.W.Focus); }
        Assert.That(seen, Is.EquivalentTo(new[] { ServerSpot.Row, ServerSpot.Connect, ServerSpot.Single, ServerSpot.Add, ServerSpot.Edit, ServerSpot.Remove, ServerSpot.Refresh, ServerSpot.Options, ServerSpot.Quit }));
        // the arrows alone get everywhere too
        var reached = new HashSet<ServerSpot> { w.W.Focus };
        var open = new Queue<(ServerSpot From, string Way)>();
        open.Enqueue((ServerSpot.Row, ""));
        while (open.Count > 0)
        {
            var (_, way) = open.Dequeue();
            foreach (char c in "udlr")
            {
                var v = Window(1);
                foreach (char s in way + c) v.W.Arrow(s == 'l' ? -1 : s == 'r' ? 1 : 0, s == 'u' ? -1 : s == 'd' ? 1 : 0);
                if (reached.Add(v.W.Focus)) open.Enqueue((v.W.Focus, way + c));
            }
        }
        Assert.That(reached, Is.EquivalentTo(seen));

        var none = Window(0);
        for (int i = 0; i < 20; i++) { none.W.Tab(1); Assert.That(none.W.Enabled(none.W.Focus) && none.W.Focus != ServerSpot.Row, Is.True, none.W.Focus.ToString()); }
    }

    [Test]
    public void TheDialogTakesTheKeysAndGivesThemBack()
    {
        var w = Window(1);
        int told = 0;
        w.W.FieldsChanged = () => told++;
        w.Press(ServerSpot.Add);
        Assert.That((w.W.Focus, told > 0), Is.EqualTo((ServerSpot.Name, true)));
        w.P.B.NameText = "New";
        w.W.Enter();
        Assert.That(w.W.Focus, Is.EqualTo(ServerSpot.Address));
        w.P.B.AddressText = "192.0.2.9:6553";
        w.W.Enter();
        Assert.That((w.P.B.Question, w.P.B.Count, w.W.Focus), Is.EqualTo((ServerAsk.None, 2, ServerSpot.Row)), "Enter connects to the new server");
        w.Press(ServerSpot.Remove);
        Assert.That(w.W.Focus, Is.EqualTo(ServerSpot.No), "Enter does not remove by accident");
        w.W.Escape();
        Assert.That((w.P.B.Question, w.P.B.Count), Is.EqualTo((ServerAsk.None, 2)));
    }

    [Test]
    public void NoTwoPartsOfTheWindowOverlap()
    {
        foreach (var screen in new[] { new ServerBox(-580, -237, 1920, 1080), new ServerBox(-106, -8, 972, 622) })
        {
            var w = Window(12);
            w.W.Place(screen);
            var boxes = w.W.Parts.Where(p => p != ServerSpot.Row).Append(ServerSpot.Close).Select(p => (Name: p.ToString(), Box: w.W.BoxOf(p))).Append((Name: "panel", Box: ServerWindow.Panel)).ToList();
            foreach (var a in boxes)
            {
                Assert.That(a.Box.X >= screen.X && a.Box.Right <= screen.Right && a.Box.Y >= screen.Y && a.Box.Bottom <= screen.Bottom, Is.True, a.Name + " is off the screen");
                foreach (var b in boxes)
                    if (a.Name != b.Name) Assert.That(a.Box.X < b.Box.Right && b.Box.X < a.Box.Right && a.Box.Y < b.Box.Bottom && b.Box.Y < a.Box.Bottom, Is.False, a.Name + " and " + b.Name);
            }
        }
    }

    // ---- the page for fingers

    (Page P, ServerPhoneWindow W) Phone(int servers)
    {
        var p = Open(servers);
        AllUp(p, servers);
        var w = new ServerPhoneWindow(p.B, new PhoneKit(new PhoneMetrics(PhonePartsTests.Phone, ServerPhoneWindow.Width), new PhonePartsTests.Letters())) { Click = () => { } };
        p.B.Refresh();
        w.Settle();
        return (p, w);
    }

    static PhonePart Part(ServerPhoneWindow w, string name) => w.Areas.SelectMany(a => a.Parts.Concat(a.List?.Parts ?? new())).FirstOrDefault(x => x.Name == name);

    static void Tap(ServerPhoneWindow w, string name)
    {
        w.Settle();
        foreach (var a in w.Areas)
        {
            var part = a.Parts.FirstOrDefault(x => x.Name == name);
            var box = part?.Box ?? default;
            if (part == null && a.List?.Parts.FirstOrDefault(x => x.Name == name) is { } row) box = row.Box.Moved(a.List.View.X, a.List.View.Y - a.List.Scroll.Offset);
            if (box.Empty) continue;
            w.MouseDown(box.X + box.W / 2, box.Y + box.H / 2);
            w.MouseUp(box.X + box.W / 2, box.Y + box.H / 2, false);
            w.Settle();
            return;
        }
        Assert.Fail("no part " + name);
    }

    [Test]
    public void ATapChoosesAndTheBigButtonOrASecondTapConnects()
    {
        var (p, w) = Phone(3);
        Tap(w, "server 1");
        Assert.That((p.B.Chosen, p.Done.Count), Is.EqualTo((1, 0)));
        Tap(w, "connect");
        Tap(w, "server 1");
        Assert.That(p.Done, Is.EqualTo(new[] { "connect 192.0.2.2:6553", "connect 192.0.2.2:6553" }));
        Tap(w, "single"); Tap(w, "options");
        Assert.That(p.Done.Skip(2), Is.EqualTo(new[] { "single", "options" }));
    }

    /// <summary>The first row is chosen from the start, and the row after a removed one: a first tap there is not a second one.</summary>
    [Test]
    public void TheFirstTapOnTheChosenRowDoesNotConnect()
    {
        var (p, w) = Phone(3);
        Tap(w, "server 0");
        Assert.That(p.Done, Is.Empty);
        Tap(w, "remove");
        Tap(w, "yes");
        Assert.That((p.Names, p.B.Chosen), Is.EqualTo(("S1, S2", 0)));
        Tap(w, "server 0");
        Assert.That(p.Done, Is.Empty);
        Tap(w, "server 0");
        Assert.That(p.Done, Is.EqualTo(new[] { "connect 192.0.2.2:6553" }));
    }

    [Test]
    public void AKeyOnTheChosenRowConnectsAtOnce()
    {
        var (p, w) = Phone(3);
        w.Arrow(0, 1);
        w.Enter();
        Assert.That(p.Done, Is.EqualTo(new[] { "connect 192.0.2.1:6553" }));
    }

    [Test]
    public void ThePhonesDialogHasItsFieldsAndItsErrors()
    {
        var (p, w) = Phone(1);
        var wanted = new List<int>();
        w.FieldWanted = wanted.Add;
        Tap(w, "add");
        Assert.That((p.B.Question, w.NameField.Empty, w.AddressField.Empty), Is.EqualTo((ServerAsk.Add, false, false)));
        Tap(w, "address");
        Assert.That(wanted, Is.EqualTo(new[] { 1 }));
        var field = w.NameField;
        Tap(w, "yes");
        Assert.That((p.B.Error, Part(w, "error 0") != null, w.NameField), Is.EqualTo((LaunchText.NoName, true, field)), "nothing jumps when an error comes");
        Tap(w, "no");
        Assert.That((p.B.Question, w.NameField.Empty), Is.EqualTo((ServerAsk.None, true)));
        w.MouseDown(1500, 700);
        Assert.That(p.B.Question, Is.EqualTo(ServerAsk.None));
    }

    [Test]
    public void ThePadGoesOverThePhonesPage()
    {
        var (p, w) = Phone(3);
        w.Arrow(0, 1);
        Assert.That(w.Focus, Is.EqualTo("server 0"));
        w.Arrow(0, 1);
        Assert.That((w.Focus, p.B.Chosen), Is.EqualTo(("server 1", 1)));
        w.Arrow(0, 1); w.Arrow(0, 1);
        Assert.That(w.Focus, Is.Not.StartsWith("server"), "past the last row it reaches the buttons under the list");
        w.Arrow(1, 0); w.Arrow(1, 0); w.Arrow(1, 0); w.Arrow(1, 0);
        Assert.That(w.Focus, Is.EqualTo("connect"));
        w.Enter();
        Assert.That(p.Done, Is.EqualTo(new[] { "connect 192.0.2.3:6553" }));
        p.B.AskQuit();
        w.Arrow(0, 1);
        Assert.That(w.Focus, Is.EqualTo("no"));
        w.Enter();
        Assert.That(p.B.Question, Is.EqualTo(ServerAsk.None));
    }
}

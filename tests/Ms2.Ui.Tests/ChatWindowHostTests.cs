using System;
using System.Collections.Generic;
using System.Linq;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Ui;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>A chat window drawn by us and by its movie in turn, on one controller: what the player set up stays (needs MS2_DATA).</summary>
[DataFixture]
public class ChatWindowHostTests
{
    static readonly PerDataSet<(PackSet Packs, MovieSource Movies, GameTables Tables, KeyTable Keys)> sets = new();

    sealed class Folder : ICharacterFolder
    {
        public readonly Dictionary<string, string> Files = new();
        public string Read(string file) => Files.GetValueOrDefault(file);
        public void Write(string file, string text) => Files[file] = text;
        public void Delete(string file) => Files.Remove(file);
    }

    readonly Folder folder = new();
    UiModel model;
    MessengerBrowser browser;
    MessengerController chat;
    ChatWindowHost drawn;

    [SetUp]
    public void Window()
    {
        if (sets.Value.Packs == null)
        {
            var packs = TestData.Packs(DataSets.Dir());
            sets.Value = (packs, TestData.Movies(packs), GameTables.Shared(packs, "en"), new KeyTable(packs, "en"));
        }
        folder.Files.Clear();
        model = new UiModel(sets.Value.Tables) { Keys = sets.Value.Keys };
        UiFixture.Apply(model);
        model.HasLocalPlayer = true;
        model.Player.Name = "Me";
        browser = new MessengerBrowser { Model = model, ServerTime = () => 0 };
        chat = new MessengerController(model.Tables.DefaultMessengers[0], "messengerdialog0.xml", true, browser);
    }

    UiHost Open(bool ours)
    {
        Player player;
        if (ours)
        {
            drawn = new ChatWindowHost(chat);
            drawn.Window.Log.Lay = html => new LaidLine(html);
            player = drawn.Player;
        }
        else
        {
            player = sets.Value.Movies.Open(chat.Movie, r => r.Budget = 20_000_000).Item2;
            player.StageW = 1920; player.StageH = 1080;
        }
        var host = new UiHost(player, chat, model) { Folder = folder };
        Assert.That(host.Load(), Is.True);
        for (int i = 0; i < 30; i++) player.Tick();
        return host;
    }

    void Shut(UiHost host)
    {
        chat.SaveTransform();
        host.Unload();
        drawn?.Release();
        drawn = null;
    }

    [TestCase(true)]
    [TestCase(false)]
    [TestCase(null)]
    [GameData]
    public void TheEmoticonButtonIsThereWhenTheMovieHasIt(bool? feature)
    {
        model.FeatureEnabledByName = feature is { } on ? name => name == "ChatEmoticon" && on : null;
        var movie = Open(false);
        bool shown = ((AsDisplayObject)((AsMovieClip)chat.FindEntity()).getChildByName("m_chatEmoticonOpen")).visible;
        Assert.That(shown, Is.EqualTo(feature == true));
        Shut(movie);
        Open(true);
        Assert.That(drawn.Window.EmoticonOffered, Is.EqualTo(shown));
    }

    /// <summary>What looks for the typed line from outside (the on-screen keyboard, the screen reader) finds it where it is drawn.</summary>
    [Test]
    [GameData]
    public void TheTypedLinesPlaceFollowsTheWindowsSize()
    {
        Open(true);
        foreach (var (w, h) in new[] { (0, 0), (560, 420), (380, 300) })
        {
            if (w > 0) drawn.Window.SetSize(w, h);
            var b = drawn.Window.Field.Field.GetBounds((AsDisplayObject)chat.FindEntity());
            var r = drawn.Window.FieldRect;
            Assert.That(new[] { b.X, b.Y, b.W, b.H }, Is.EqualTo(new[] { r.X + 2, r.Y, r.W - 4, r.H }).Within(0.06), $"{w}x{h}");
        }
    }

    static string[] Labels(IChatView v) => Enumerable.Range(0, v.TabCount).Select(v.TabLabel).ToArray();

    [Test]
    [GameData]
    public void OursTakesTheWindowsTabsTargetsAndLines()
    {
        browser.AddSystemLine("one", TalkKind.SystemNotice);
        Open(true);
        var w = drawn.Window;
        Assert.That(w.TabCount, Is.EqualTo(chat.Tabs.Count).And.GreaterThan(1));
        Assert.That(w.ShownTargets, Is.EqualTo(chat.SubjectRows().Count));
        Assert.That(w.Log.Count, Is.GreaterThan(0));
        browser.AddSystemLine("two", TalkKind.SystemNotice);
        browser.Process();
        chat.Process();
        Assert.That(w.Log[w.Log.Count - 1].Text, Does.Contain("two"));
    }

    [TestCase(true, true)]
    [TestCase(true, false)]
    [TestCase(false, true)]
    [GameData]
    public void TheNextDrawingShowsTheSameWindow(bool before, bool after)
    {
        browser.AddSystemLine("one", TalkKind.SystemNotice);
        var host = Open(before);
        IChatView View() => chat.Native ?? (IChatView)typeof(MessengerController).GetField("view", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).GetValue(chat);
        Assert.That(chat.CreateTab("Trade", 1, 1, 0), Is.True);
        chat.SelectTabByName("Trade");
        View().SetSize(460, 310);
        var labels = Labels(View());
        Shut(host);
        string file = folder.Files["messengerdialog0.xml"];

        host = Open(after);
        Assert.That(Labels(View()), Is.EqualTo(labels));
        Assert.That(View().TabLabel(View().SelectedTab), Is.EqualTo("Trade"));
        Assert.That(chat.CurrentTab.Name, Is.EqualTo("Trade"));
        double Side(string name) => Rt.ToNumber(host.Get(host.Entity, name));
        Assert.That(Side("width"), Is.EqualTo(460).Within(after ? 0.5 : 3));
        Assert.That(Side("height"), Is.EqualTo(310).Within(after ? 0.5 : 3));
        if (after) Assert.That(drawn.Window.Log.Count, Is.GreaterThan(0));

        // the window's file goes on being written, and says the same
        chat.SaveTransform();
        Assert.That(folder.Files, Does.ContainKey("messengerdialog0.xml"));
        if (before == after) Assert.That(folder.Files["messengerdialog0.xml"], Is.EqualTo(file));
    }

    [Test]
    [GameData]
    public void ReleaseGivesTheControllerBackToTheMovie()
    {
        var host = Open(true);
        Assert.That(chat.Native, Is.SameAs(drawn.Window));
        Shut(host);
        Assert.That(chat.Native, Is.Null);
    }

    /// <summary>The handle stands at the upper right corner: the window grows to the right and up, its lower left corner stays.</summary>
    [TestCase(false)]
    [TestCase(true)]
    [GameData]
    public void TheHandleKeepsTheLowerLeftCorner(bool ours)
    {
        var host = Open(ours);
        var entity = (AsMovieClip)chat.FindEntity();
        (entity.x, entity.y) = (300, 500);
        var p = host.Player;
        double hx, hy;
        if (ours)
        {
            var r = drawn.Window.ResizeRect;
            (hx, hy) = entity.LocalToGlobal(r.X + r.W / 2, r.Y + r.H / 2);
        }
        else
        {
            var b = ((AsDisplayObject)entity.getChildByName("m_resize")).GetBounds((AsDisplayObject)p.Root);
            (hx, hy) = (b.X + b.W / 2, b.Y + b.H / 2);
        }
        double w = entity.width, h = entity.height, bottom = entity.y + h;
        p.MouseMove(hx, hy);
        p.MouseButton(true);
        for (int i = 1; i <= 5; i++) { p.MouseMove(hx + 10 * i, hy - 8 * i); p.Tick(); }
        p.MouseButton(false);
        for (int i = 0; i < 5; i++) p.Tick();
        Assert.That(new[] { entity.x, entity.width - w, entity.height - h, entity.y + entity.height }, Is.EqualTo(new[] { 300, 50, 40, bottom }).Within(2));

        p.MouseMove(hx + 50, hy - 40);
        p.MouseButton(true);
        for (int i = 1; i <= 5; i++) { p.MouseMove(hx + 50, hy - 40 + 100 * i); p.Tick(); }
        p.MouseButton(false);
        for (int i = 0; i < 5; i++) p.Tick();
        Assert.That(new[] { entity.x, entity.height, entity.y + entity.height }, Is.EqualTo(new[] { 300, ChatWindow.MinHeight, bottom }).Within(2), "no lower than it may be");
    }

    /// <summary>The window drawn by us shows the link cursor over a link of the log, as the movie's text field does, and the
    /// hand over the plain words beside it.</summary>
    [Test]
    [GameData]
    public void OursShowsTheLinkCursorOverALinkOfTheLog()
    {
        Open(true);
        Assert.That(chat.AppendLine("<font size='13'>Plain text <a href='event:itemTooltip,100'>[Link]</a> end</font>", MessengerController.Social), Is.True);
        chat.Process();
        var w = drawn.Window;
        var cursorAt = typeof(ChatWindowHost).GetMethod("CursorAt", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        uint CursorAt(double x, double y) => (uint)cursorAt.Invoke(drawn, [x, y]);
        var log = w.LogRect;
        double x = log.X + 10;
        var seen = new HashSet<uint>();
        for (double y = log.Y + 2; y < log.Y + log.H; y += 5) seen.Add(CursorAt(x, y));
        Assert.That(seen, Does.Contain(CursorDelegate.Interact), "over the line with the link");
        Assert.That(w.LinkAt(x, log.Y + log.H + 10), Is.Null, "below the log");
        Assert.That(CursorAt(log.X + 10, log.Y + log.H + 10), Is.Not.EqualTo(CursorDelegate.Interact), "beside the log");
    }
}

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Godot;
using Ms2.Avm2.Flash;
using Ms2.Formats.Options;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Display check (res://tests/party_search_window.tscn; args after `--`: --window-ui=classic|native, --size WxH, --shot-dir DIR,
/// --text PERCENT): the party search and its register window of a HudScene without a session, answered by the check: no listing, two
/// pages, a search, the sorts, a join, a listing made and removed. The places of what is drawn, the option that brings the original
/// windows at once, and what opening costs. Quits with 0 when all of it holds.
/// </summary>
public partial class PartySearchWindowCheck : Node
{
    public override void _Ready()
    {
        var size = new Vector2I(1280, 900);
        if (Arg("--size")?.Split('x') is [var w, var h]) size = new Vector2I(int.Parse(w), int.Parse(h));
        ScreenMode.ApplyRequest(new WindowRequest(false, false, size.X, size.Y));
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new PartySearchWindowDriver { Name = "PartySearchWindowDriver" });
        GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
    }

    public static string Arg(string name) => OS.GetCmdlineUserArgs().SkipWhile(a => a != name).Skip(1).FirstOrDefault();
}

public partial class PartySearchWindowDriver : Node
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    readonly List<string> fails = new();
    readonly List<object> sent = new();
    string shotDir;
    HudScene hud;
    Vector2 mouse;
    PartyBook book;

    void Check(bool ok, string what)
    {
        if (ok) return;
        fails.Add(what);
        GD.Print("party search FAIL: " + what);
    }

    async Task Frames(int n) { for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
    async Task Seconds(double s) => await ToSignal(GetTree().CreateTimer(s), SceneTreeTimer.SignalName.Timeout);
    T Field<T>(string name) where T : class => typeof(HudScene).GetField(name, Private)?.GetValue(hud) as T;
    object Call(string name, params object[] args) => typeof(HudScene).GetMethod(name, Private)!.Invoke(hud, args);

    MovieDialog Movie => Field<MovieDialog>("partySearchMovie");
    MovieDialog RegisterMovie => Field<MovieDialog>("partySearchRegisterMovie");
    PartySearchDialogController Search => Field<PartySearchDialogController>("partySearch");
    PartySearchRegisterDialogController Register => Field<PartySearchRegisterDialogController>("partySearchRegister");
    PartySearchWindow Window => Search.Native as PartySearchWindow;
    PartyRegisterWindow RegisterWindow => Register.Native as PartyRegisterWindow;
    bool RegisterOpen => Register is { IsClosed: false };

    async Task Shot(string name)
    {
        await Frames(3);
        if (shotDir == null) return;
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = GetViewport().GetTexture().GetImage();
        image?.SavePng(Path.Combine(shotDir, $"{(Settings.OriginalInventory ? "movie" : "own")}-{name}-{Settings.TextSize}.png"));
    }

    static Vector2 At(MovieDialog movie, double x, double y)
    {
        var e = (AsDisplayObject)movie.Host.Entity;
        return movie.View.GetGlobalTransformWithCanvas() * new Vector2((float)(e.x + x), (float)(e.y + y));
    }

    void Move(Vector2 p)
    {
        GetViewport().WarpMouse(p);
        Input.ParseInputEvent(new InputEventMouseMotion { Position = p, GlobalPosition = p, Relative = p - mouse });
        mouse = p;
    }

    async Task Click(Vector2 at, MouseButton button = MouseButton.Left)
    {
        Move(at); await Frames(3);
        foreach (bool down in new[] { true, false })
        {
            Input.ParseInputEvent(new InputEventMouseButton { Position = mouse, GlobalPosition = mouse, ButtonIndex = button, Pressed = down, ButtonMask = down ? button == MouseButton.Right ? MouseButtonMask.Right : MouseButtonMask.Left : 0 });
            await Frames(2);
        }
    }
    static Vector2 Middle((double X, double Y, double Width, double Height) b, double x = 0, double y = 0) => new((float)(x + b.X + b.Width / 2), (float)(y + b.Y + b.Height / 2));
    Task Click(PartySpot spot) { var m = Middle(PartySearchWindow.Box(spot)); return Click(At(Movie, m.X, m.Y)); }
    Task ClickRow(int row, PartySpot spot, MouseButton button = MouseButton.Left)
    {
        var m = Middle(PartySearchWindow.RowBox(spot), PartySearchWindow.ListX, PartySearchWindow.RowY(row));
        return Click(At(Movie, m.X, m.Y), button);
    }
    Task Click(RegisterSpot spot) { var m = Middle(PartyRegisterWindow.Box(spot) with { Width = Math.Min(200, PartyRegisterWindow.Box(spot).Width) }); return Click(At(RegisterMovie, m.X, m.Y)); }

    async Task Press(Key key, long unicode = 0)
    {
        foreach (bool down in new[] { true, false })
        {
            Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Unicode = down ? unicode : 0, Pressed = down });
            await Frames(1);
        }
    }
    async Task Type(string text) { foreach (char ch in text) await Press((Key)char.ToUpperInvariant(ch), ch); }

    public override async void _Ready()
    {
        shotDir = PartySearchWindowCheck.Arg("--shot-dir");
        if (shotDir != null) Directory.CreateDirectory(shotDir);
        try
        {
            for (int i = 0; i < 600 && hud == null; i++) { await Frames(1); hud = GetTree().CurrentScene as HudScene; }
            await Seconds(3);
            Settings.TextSize = int.Parse(PartySearchWindowCheck.Arg("--text") ?? "100");
            await CheckAll();
        }
        catch (Exception e) { Check(false, e.ToString()); }
        GD.Print(fails.Count == 0 ? "party search: OK" : $"party search: FAIL ({fails.Count})");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    static readonly string[] Titles = { "Balrog, normal, all welcome", "gy", "A long title that nearly", "WWWWWWWWWWWWWWWWWWWWWWWWWWWW", "Daily dungeons, quick run, no talking please, thank you all so much" };
    static PartyRecruit Listing(int i, long me = 0) => new()
    {
        Id = 100 + i, PartyId = 10 + i, Title = Titles[i % Titles.Length], AutoJoin = i % 3 != 1, MemberCount = 1 + i % 4, MaxMembers = i % 2 == 0 ? 4 : 10,
        LeaderAccountId = 200 + i, LeaderCharacterId = me != 0 ? me : 300 + i, LeaderName = me != 0 ? "Wanderer" : i % 5 == 3 ? "WWWWWWWWWWWW" : "Leader" + (i + 1), Created = 1_700_000_000 + i * 60,
    };

    void Open()
    {
        if (book == null)
        {
            book = new PartyBook();
            typeof(HudScene).GetField("partyBook", Private)!.SetValue(hud, book);
        }
        Call("OpenPartySearch");
        book.Send = sent.Add;
        sent.Clear();
    }

    async Task Answer(int count, int from = 0)
    {
        for (int i = 0; i < 200 && !sent.Any(p => p is PartySearchRequest); i++) await Frames(1);
        Check(sent.Count(p => p is PartySearchRequest) == 1, "one search is sent: " + string.Join("; ", sent));
        sent.Clear();
        book.Apply(new PartySearchResults(Enumerable.Range(from, count).Select(i => Listing(i, i == 4 ? Search.PlayerCharId() : 0)).ToArray()));
        await Seconds(0.2);
    }

    async Task CheckAll()
    {
        bool native = !Settings.OriginalInventory;
        await Cost();
        Open();
        Check(Search.Native != null == native, "the window is the chosen one");
        await Answer(0);
        await Seconds(0.8);
        var e = (AsDisplayObject)Movie.Host.Entity;
        GD.Print(FormattableString.Invariant($"   place: {e.x:0.##},{e.y:0.##} size {e.width:0.##}x{e.height:0.##} on {Movie.Host.Player.StageW:0.##}x{Movie.Host.Player.StageH:0.##}"));
        await Shot("1-empty");
        await Click(PartySpot.Refresh);
        await Answer(12);
        Move(new Vector2(3, 3));
        await Shot("2-page");
        if (native) await Align();
        await Click(PartySpot.Sort);
        await Seconds(0.6);
        await Shot("3-sorts");
        if (native) await Mouse();
        await Listing();
        if (native)
        {
            await Resting();
            await Switch();
            await SameFrame();
        }
    }

    /// <summary>The real mouse and keys: the pages, a sort, a search, a join, the leader's menu.</summary>
    async Task Mouse()
    {
        sent.Clear();
        var list = Window.SortList;
        await Click(At(Movie, list.X + 40, list.Y + 1 + 2.5 * PartySearchWindow.SortRowHeight));
        Check(!Window.SortOpen && Window.Sort == 2, "a sort is chosen");
        await Answer(12);
        Check(Window.CanGoOn && !Window.CanGoBack, "behind a full page there may be another");
        await Click(PartySpot.PageOn); await Click(PartySpot.PageOn);
        await Answer(3, 12);
        Check(Window.Page == 1 && Window.Rows.Count == 3 && !Window.CanGoOn && Window.CanGoBack, $"the second page: {Window.Page}, {Window.Rows.Count} listings");
        await Shot("4-second");
        await Click(PartySpot.PageBack);
        Check(Window.Page == 0 && Window.Rows.Count == 12 && sent.Count == 0, "back needs no answer");
        await ClickRow(0, PartySpot.Join); await ClickRow(0, PartySpot.Join); await ClickRow(1, PartySpot.Join); await ClickRow(4, PartySpot.Join);
        Check(sent.Count == 1 && sent[0] is PartyRecruitJoinRequest { RecruitId: 100 }, "two clicks ask once, and only where anyone may join: " + string.Join("; ", sent));
        await Shot("5-asked");
        sent.Clear();
        await Click(PartySpot.Search);
        await Type("gy raid");
        await Shot("6-typing");
        await Press(Key.Enter);
        Check(Window.Search.Focused, "the field keeps the keys");
        await Answer(0);
        Check(Search.Condition.Text == "gy raid" && Window.Notice.Contains("gy raid"), $"the search says that it found nothing: '{Window.Notice}'");
        await Shot("7-none");
        Window.SearchText = "";
        await Click(PartySpot.SearchGo);
        await Answer(12);
        Check(!Window.Search.Focused && Window.Rows.Count == 12, "the button searches too");
        Move(At(Movie, PartySearchWindow.ListX + 200, PartySearchWindow.RowY(4) + 20));
        await Seconds(1);
        await Shot("8-tooltip");
        await ClickRow(0, PartySpot.Leader, MouseButton.Right);
        await Seconds(0.5);
        await Shot("9-menu");
        await Press(Key.Escape);
    }

    /// <summary>The player's own listing: made, shown, removed.</summary>
    async Task Listing()
    {
        bool native = !Settings.OriginalInventory;
        if (!native) { Search.OnCallback("onClickRegisterMemeberSearch", Array.Empty<object>()); }
        else await Click(PartySpot.Register);
        await Seconds(0.8);
        Check(RegisterOpen, "the register window opens");
        if (!RegisterOpen) return;
        await Shot("10-register");
        if (native)
        {
            await AlignRegister();
            sent.Clear();
            await Click(RegisterSpot.Title);
            await Type("gy raid now");
            await Click(RegisterSpot.Counts);
            await Seconds(0.3);
            await Shot("11-counts");
            var list = RegisterWindow.CountList;
            await Click(At(RegisterMovie, list.X + 30, list.Y + 1 + 0.5 * PartyRegisterWindow.RowHeight));
            await Click(RegisterSpot.Check);
            await Shot("12-written");
            await Click(RegisterSpot.Do); await Click(RegisterSpot.Do);
            Check(sent.Count == 1 && sent[0] is PartyRecruitRegisterRequest { Title: "gy raid now", AutoJoin: false } r && r.MaxMembers == Register.ComboValues[0], "one listing is sent: " + string.Join("; ", sent));
            await Seconds(0.5);
            Check(!RegisterOpen, "the window closes with it");
        }
        else Register.Close();
        await Seconds(0.5);
        sent.Clear();
        book.Apply(new PartyRecruitRegistered(new PartyRecruit { Id = 900, PartyId = 9, Title = "gy raid now", AutoJoin = false, MaxMembers = 4, MemberCount = 1, LeaderCharacterId = Search.PlayerCharId(), LeaderName = "Wanderer" }));
        await Answer(12);
        await Shot("13-listed");
        Search.OnCallback("onClickRegisterMemeberSearchModify", Array.Empty<object>());
        await Seconds(0.8);
        await Shot("14-own");
        if (native)
        {
            Check(RegisterWindow is { Listed: true, AutoJoin: false, Chosen: 0, Title: "gy raid now" }, "the own listing is shown");
            await Click(RegisterSpot.Title); await Click(RegisterSpot.Check); await Click(RegisterSpot.Counts);
            Check(!RegisterWindow.Input.Focused && !RegisterWindow.AutoJoin && !RegisterWindow.ListOpen, "nothing in it can be changed");
            sent.Clear();
            await Click(RegisterSpot.Do);
            await Seconds(0.5);
            Check(sent.Count == 0 && MessageBoxQueue.Current() != null, "its removal is asked for first");
            await Shot("15-remove");
            await Press(Key.Enter);
            await Seconds(0.5);
            Check(sent.Count == 1 && sent[0] is PartyRecruitRemoveRequest && !RegisterOpen, "yes removes it once: " + string.Join("; ", sent));
            Check(MessageBoxQueue.IsIdle, "and its box closes");
            await Shot("16-removed");
        }
        else Register.Close();
        await Seconds(0.5);
        sent.Clear();
        book.Apply(new PartyRecruitRemoved(900));
        await Answer(12);
    }

    /// <summary>An open window that nobody touches draws nothing.</summary>
    async Task Resting()
    {
        Move(new Vector2(3, 3));
        await Seconds(0.8);
        int drawn = 0;
        var canvas = (Node)Movie.View.Native;
        for (int i = 0; i < 60; i++) { await Frames(1); if (Window.Dirty || canvas.IsProcessing()) drawn++; }
        Check(drawn == 0, $"{drawn} of 60 frames work though nothing changes");
    }

    async Task Switch()
    {
        sent.Clear();
        Search.OnCallback("onClickRegisterMemeberSearch", Array.Empty<object>());
        await Seconds(0.5);
        await Click(RegisterSpot.Title);
        await Type("kept");
        await Shot("17-kept");
        sent.Clear();
        foreach (bool original in new[] { true, false })
        {
            Settings.OriginalInventory = original;
            Call("ShowNativeParts");
            await Seconds(1.2);
            Check(Search.Native == null == original, "the option changes the open search at once");
            Check(RegisterOpen && Register.Native == null == original, "and the open register window");
            if (original) await Answer(12);
            Check(sent.Count == 0, "nothing else is sent for it: " + string.Join("; ", sent));
            await Shot("switched");
        }
        Check(Window.Sort == 2 && Window.Rows.Count == 12, "the search goes on in it");
        Check(RegisterOpen && RegisterWindow.Title.Contains("kept"), $"and what is written: '{RegisterWindow?.Title}'");
        Register.Close();
        await Seconds(0.5);
    }

    async Task SameFrame()
    {
        for (int i = 0; i < 3; i++)
        {
            Search.CloseAtOnce();
            Open();
            Check(Search.Native != null, "closed and opened in one frame it is ours still");
        }
        await Answer(12);
        Check(Window.Rows.Count == 12, "and it lists what comes");
        Search.Close();
        await Seconds(0.5);
        Check(Search.IsClosed && Movie == null, "it closes");
    }

    async Task Cost()
    {
        var times = new List<string>();
        for (int i = 0; i < 6; i++)
        {
            await Seconds(0.3);
            long bytes = GC.GetAllocatedBytesForCurrentThread();
            var w = Stopwatch.StartNew();
            Open();
            times.Add(FormattableString.Invariant($"{w.Elapsed.TotalMilliseconds:0.0} ms {(GC.GetAllocatedBytesForCurrentThread() - bytes) / 1024} KB"));
            await Seconds(0.3);
            Search.CloseAtOnce();
            await Seconds(0.2);
        }
        GD.Print("   cost: " + string.Join(", ", times));
        book.Apply(new PartySearchResults(Array.Empty<PartyRecruit>()));
        sent.Clear();
    }

    // ---- where things stand

    async Task<(Func<string, double, double, double, double, int, Rect2> Ink, double Near)> Look(MovieDialog movie)
    {
        Move(new Vector2(3, 3));
        await Seconds(0.7);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = GetViewport().GetTexture().GetImage();
        var ink = new DrawnInk(image);
        float pixel = At(movie, 1, 0).X - At(movie, 0, 0).X;
        return ((what, x, y, w, h, step) =>
        {
            Vector2 from = At(movie, x, y), corner = At(movie, 0, 0);
            if (ink.Box(new Rect2(from, At(movie, x + w, y + h) - from), step) is { } b) return new Rect2((b.Position - corner) / pixel, b.Size / pixel);
            Check(false, what + ": nothing is drawn");
            return new Rect2((float)x, (float)y, (float)w, (float)h);
        }, Math.Max(1, 1 / pixel) + 0.01);
    }

    void Same(string what, double a, double b, double by) => Check(Math.Abs(a - b) <= by, FormattableString.Invariant($"{what}: {a:0.0} and {b:0.0} are too far apart"));

    async Task Align()
    {
        int before = fails.Count;
        var (ink, near) = await Look(Movie);
        foreach (var spot in new[] { PartySpot.Refresh, PartySpot.Register })
        {
            var (x, y, w, h) = PartySearchWindow.Box(spot);
            var b = ink(spot.ToString(), x + 8, y + 8, w - 16, h - 16, 60);
            Same(spot + ", middle", b.GetCenter().X, x + w / 2, near + 0.5);
            Same(spot + ", line", b.GetCenter().Y, y + h / 2, near + 2);
        }
        for (int i = 0; i < Window.Rows.Count; i++)
        {
            var row = Window.Rows[i];
            double y = PartySearchWindow.RowY(i) + 2, h = PartySearchWindow.RowHeight - 4, x = PartySearchWindow.ListX, middle = PartySearchWindow.RowY(i) + PartySearchWindow.RowHeight / 2;
            var title = ink("title " + i, x + 4, y, 470, h, 60);
            var count = ink("count " + i, x + 480, y, 80, h, 60);
            var name = ink("leader " + i, x + 570, y, 168, h, 60);
            Same($"title {i}, start", title.Position.X, x + 9, near + 1.5);
            Same($"count {i}, end", count.End.X, x + 544, near + 1.5);
            Same($"leader {i}, start", name.Position.X, x + 579, near + 1.5);
            Same($"count {i}, line", count.GetCenter().Y, middle, near + 1.5);
            Same($"leader {i}, line", name.GetCenter().Y, middle, near + 2.5);
            bool asks = !row.AutoJoin && string.IsNullOrEmpty(Movie.Host.Player.Translate("$s_partysearch_text_ask_chief"));     // not every data set has the words
            foreach (var part in new[] { PartySpot.Whisper, PartySpot.Join })
            {
                if (part == PartySpot.Join && asks) continue;
                var b = PartySearchWindow.RowBox(part);
                var label = ink($"{part} {i}", x + b.X + 6, PartySearchWindow.RowY(i) + b.Y + 5, b.Width - 12, b.Height - 10, row.Mine || row.Asked ? 25 : 60);
                Same($"{part} {i}, middle", label.GetCenter().X, x + b.X + b.Width / 2, near + 1);
                Same($"{part} {i}, line", label.GetCenter().Y, middle, near + 2.5);
            }
        }
        GD.Print($"   align list: {fails.Count - before} faults");
    }

    async Task AlignRegister()
    {
        int before = fails.Count;
        var (ink, near) = await Look(RegisterMovie);
        var (x, y, w, h) = PartyRegisterWindow.Box(RegisterSpot.Do);
        var act = ink("the button", x + 8, y + 8, w - 16, h - 16, 60);
        Same("the button, middle", act.GetCenter().X, x + w / 2, near + 0.5);
        var (cx, cy, cw, ch) = PartyRegisterWindow.Box(RegisterSpot.Counts);
        var label = ink("the count's name", 20, cy + 3, 110, ch - 3, 60);
        var count = ink("the count", cx + 3, cy + 6, 50, ch - 12, 60);
        Same("the count, line", count.GetCenter().Y, cy + ch / 2, near + 2);
        Same("the count's name, line", label.GetCenter().Y, cy + ch / 2, near + 2.5);
        var title = ink("the title's name", 20, PartyRegisterWindow.Box(RegisterSpot.Title).Y + 3, 110, ch - 3, 60);
        Same("both names, start", label.Position.X, title.Position.X, near + 1.5);
        GD.Print($"   align register: {fails.Count - before} faults");
    }
}

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Godot;
using Ms2.Formats.Options;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2.Ui.Phone;
using Ms2Godot.Ui;
using Ms2Godot.Ui.Native;

namespace Ms2Godot.Tests;

/// <summary>
/// Display check (res://tests/phone_party_search.tscn; args after `--`: --size WxH, --text PERCENT, --shot-dir DIR; the density and the safe edges
/// come from MS2_TOUCH_DPI and MS2_TOUCH_SAFE): the party search and the page to make a listing in, in their layout for a phone, over a
/// book of the check's own, taken through their states with real presses. Each picture is measured (<see cref="PhoneMeasure"/>). Quits with 0 when every state holds.
/// </summary>
public partial class PhonePartySearchCheck : Node
{
    public override void _Ready()
    {
        var size = new Vector2I(3120, 1440);
        if (MailWindowCheck.Arg("--size")?.Split('x') is [var w, var h]) size = new Vector2I(int.Parse(w), int.Parse(h));
        Settings.TextSize = int.Parse(MailWindowCheck.Arg("--text") ?? "100");
        ScreenMode.ApplyRequest(new WindowRequest(false, false, size.X, size.Y));
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new PhonePartySearchDriver { Name = "PhonePartySearchDriver", Wanted = size });
        GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
    }
}

public partial class PhonePartySearchDriver : Node
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

    public Vector2I Wanted;
    readonly List<string> fails = new();
    readonly List<object> sent = new();
    string shotDir;
    int shot;
    HudScene hud;
    PartyBook book;

    void Check(bool ok, string what)
    {
        if (ok) return;
        fails.Add(what);
        GD.Print("phone party search FAIL: " + what);
    }

    async Task Frames(int n) { for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
    async Task Seconds(double s) => await ToSignal(GetTree().CreateTimer(s), SceneTreeTimer.SignalName.Timeout);
    T Field<T>(string name) where T : class => typeof(HudScene).GetField(name, Private)?.GetValue(hud) as T;
    object Call(string name, params object[] args) => typeof(HudScene).GetMethod(name, Private)!.Invoke(hud, args);

    PartySearchDialogController Search => Field<PartySearchDialogController>("partySearch");
    PartySearchRegisterDialogController Register => Field<PartySearchRegisterDialogController>("partySearchRegister");
    PhonePartySearchCanvas Canvas => Field<MovieDialog>("partySearchMovie")?.View?.Native as PhonePartySearchCanvas;
    PhonePartySearchWindow Win => Canvas?.Window;
    PhonePartyRegisterCanvas PageCanvas => Field<MovieDialog>("partySearchRegisterMovie")?.View?.Native as PhonePartyRegisterCanvas;
    PhonePartyRegisterWindow Page => PageCanvas?.Window;
    bool PageOpen => Register is { IsClosed: false };

    void Button(Vector2 at, bool down) => Input.ParseInputEvent(new InputEventMouseButton
    {
        Position = at, GlobalPosition = at, ButtonIndex = MouseButton.Left, Pressed = down, ButtonMask = down ? MouseButtonMask.Left : 0,
    });
    async Task Move(Vector2 at)
    {
        GetViewport().WarpMouse(at);
        Input.ParseInputEvent(new InputEventMouseMotion { Position = at, GlobalPosition = at, Relative = Vector2.One });
        await Frames(2);
    }

    /// <summary>Presses a part of a window where it stands on the screen.</summary>
    async Task Tap(PhoneWindow win, PhoneArea area, string name, int times = 1)
    {
        win.Settle();
        if (area.Find(name) is not { } p) { Check(false, $"{name} is not there: {string.Join(", ", area.Parts.Select(q => q.Name))}"); return; }
        bool swipes = !area.Parts.Contains(p);
        if (swipes) { area.List.Show(p); win.Mark(area); win.Settle(); p = area.Find(name); }
        var b = swipes ? p.Box.Moved(area.List.View.X, area.List.View.Y - area.List.Scroll.Offset) : p.Box;
        var at = GetWindow().GetFinalTransform().AffineInverse() * new Vector2(b.X + b.W / 2f, b.Y + b.H / 2f);
        await Move(at);
        for (int i = 0; i < times; i++) { Button(at, true); await Frames(2); Button(at, false); await Frames(2); }
        await Seconds(0.45);        // the next tap there is not a second one
    }
    Task Tap(string name, int times = 1) => Tap(Win, Win.List, name, times);
    Task TapPage(string name, int times = 1) => Tap(Page, Page.Page, name, times);

    async Task Press(Key key, long unicode = 0)
    {
        foreach (bool down in new[] { true, false })
        {
            Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Unicode = down ? unicode : 0, Pressed = down });
            await Frames(1);
        }
    }
    async Task Type(string text) { foreach (char ch in text) await Press((Key)char.ToUpperInvariant(ch), ch); }

    async Task Look(string name, PhoneWindow win = null, PhoneSet set = null, bool measure = true)
    {
        (win, set) = (win ?? Win, set ?? Canvas.Set);
        await Move(GetViewport().GetVisibleRect().End - Vector2.One);
        await Seconds(0.3);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = GetViewport().GetTexture().GetImage();
        if (shotDir != null) image.SavePng(Path.Combine(shotDir, $"{++shot:00}-{name}.png"));
        if (!measure) return;       // something else lies over it
        var c = PhoneMeasure.Of(win, set.Ink, set.Art, image);
        GD.Print($"phone party search {name}: {c.Buttons} buttons, {c.Texts} texts, {c.Pictures} pictures, {c.Rows} rows, {c.Faults.Count} faults");
        foreach (var f in c.Faults.Where(f => win.Note.Hidden || !f.Contains("something of it shows"))) Check(false, $"{name}: {f}");
    }
    Task LookPage(string name) => Look(name, Page, PageCanvas.Set);

    public override void _Ready()
    {
        shotDir = MailWindowCheck.Arg("--shot-dir");
        if (shotDir != null) Directory.CreateDirectory(shotDir);
        _ = Guarded();
    }

    async Task Guarded()
    {
        try { await Run(); }
        catch (Exception e) { Check(false, e.ToString()); }
        GD.Print("phone party search: " + (fails.Count == 0 ? "OK" : $"FAIL {fails.Count}"));
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    async Task Run()
    {
        await Frames(3);
        for (int i = 0; i < 1200 && (hud = GetTree().CurrentScene as HudScene) == null; i++) await Frames(1);
        for (int i = 0; i < 1200 && Field<UiModel>("hudModel")?.ItemSlotSources == null; i++) await Frames(1);
        await Seconds(1.5);
        var have = ScreenMode.PixelSize(GetWindow());
        Check((int)have.X == Wanted.X && (int)have.Y == Wanted.Y, $"the window is {have}, not {Wanted}");
        GetViewport().Disable3D = true;
        bool original = Settings.OriginalInventory;
        var touch = Settings.TouchWindows;
        try
        {
            (Settings.OriginalInventory, Settings.TouchWindows) = (false, TouchOptions.Mode.On);
            await Walk();
        }
        finally { (Settings.OriginalInventory, Settings.TouchWindows) = (original, touch); }
    }


    static readonly string[] Titles = { "Balrog, normal, all welcome", "gy", "A long title that nearly", "WWWWWWWWWWWWWWWWWWWWWWWWWWWW", "Daily dungeons, quick run, no talking please, thank you all so much" };
    static PartyRecruit Listing(int i, long me = 0) => new()
    {
        Id = 100 + i, PartyId = 10 + i, Title = Titles[i % Titles.Length], AutoJoin = i % 3 != 1, MemberCount = 1 + i % 4, MaxMembers = i % 2 == 0 ? 4 : 10,
        LeaderAccountId = 200 + i, LeaderCharacterId = me != 0 ? me : 300 + i, LeaderName = me != 0 ? "Wanderer" : i % 5 == 3 ? "WWWWWWWWWWWW" : "Leader" + (i + 1), Created = 1_700_000_000 + i * 60,
    };

    void Open()
    {
        if (book == null) typeof(HudScene).GetField("partyBook", Private)!.SetValue(hud, book = new PartyBook());
        var watch = Stopwatch.StartNew();
        long bytes = GC.GetAllocatedBytesForCurrentThread();
        Call("OpenPartySearch");
        GD.Print(FormattableString.Invariant($"   cost: open {watch.Elapsed.TotalMilliseconds:0.0} ms {(GC.GetAllocatedBytesForCurrentThread() - bytes) / 1024} KB"));
        book.Send = sent.Add;
        sent.Clear();
    }

    /// <summary>The search that is out is answered; there is exactly one.</summary>
    async Task Answer(int count, int from = 0)
    {
        for (int i = 0; i < 200 && !sent.Any(p => p is PartySearchRequest); i++) await Frames(1);
        Check(sent.Count(p => p is PartySearchRequest) == 1, "one search is sent: " + string.Join("; ", sent));
        sent.Clear();
        book.Apply(new PartySearchResults(Enumerable.Range(from, count).Select(i => Listing(i, i == 4 ? Search.PlayerCharId() : 0)).ToArray()));
        await Seconds(0.2);
    }

    async Task Walk()
    {
        Open();
        await Seconds(1);
        Check(Win != null, "the phone's page opens");
        if (Win == null) return;
        await Seconds(5);       // the name of the map stands over every window for a while
        foreach (var name in Canvas.Set.Art.Missing) Check(false, "no picture for " + name);
        await Answer(0);
        await Look("none");
        await Tap("refresh", 2);
        await Answer(12);
        await Look("page");
        await Tap("sort 2");
        await Answer(12);
        Check(Win.Party.Sort == 2, "a sort is chosen");
        await Tap("page on", 2);
        await Answer(3, 12);
        Check(Win.Party.Page == 1 && Win.Party.Rows.Count == 3, "the second page is there");
        await Look("second");
        await Tap("page back");
        Check(Win.Party.Page == 0 && sent.Count == 0, "back needs no answer");
        await Tap("join 100", 2);
        Check(sent.Count == 1 && sent[0] is PartyRecruitJoinRequest { RecruitId: 100 }, "two taps ask once: " + string.Join("; ", sent));
        await Look("asked");
        await Tap("whisper 104");
        Check(!Win.Note.Hidden, "why the own listing has no whisper is said");
        await Look("own-note");
        sent.Clear();
        await Seconds(3);
        await Tap("listing 103");
        await Look("menu", measure: false);
        await Press(Key.Escape);
        await Seconds(0.3);
        Check(Search is { IsClosed: false }, "Escape closes the menu alone");

        await Tap(Win, Win.Bar, "search");
        Check(Win.SearchFocused, "a tap on the search gives it the keys");
        await Type("gy raid");
        await Look("typing");
        await Press(Key.Enter);
        Check(!Win.SearchFocused, "Enter ends the typing");
        await Answer(0);
        Check(Search.Condition.Text == "gy raid" && Win.Party.Notice.Contains("gy raid"), $"it says that nothing was found: '{Win.Party.Notice}'");
        await Look("nothing-found");
        await Tap(Win, Win.Bar, "clear search");
        await Answer(12);
        await Make();
        await Again();
    }

    async Task Make()
    {
        await Tap("register");
        await Seconds(0.6);
        Check(Page != null, "the page to make a listing opens");
        if (Page == null) return;
        await LookPage("register");
        sent.Clear();
        await TapPage("title");
        await Type("gy raid now");
        await LookPage("writing");
        await TapPage("count 0");
        await TapPage("check");
        await LookPage("written");

        // the page for another screen, and the desktop's, with the title half written
        Call("ShowPartySearchWindows");
        await Seconds(0.6);
        sent.Clear();
        Check(Page is { } p && p.Listing.Title == "gy raid now" && p.Listing.Chosen == 0 && Win.Party.Sort == 2 && Win.Party.Rows.Count == 12, "both go on in new windows");
        Settings.OriginalInventory = true;
        Call("ShowNativeParts");
        await Seconds(1);
        Check(Search is { Native: null, IsClosed: false } && Register is { Native: null, IsClosed: false }, "the option brings the original windows at once");
        Settings.OriginalInventory = false;
        Call("ShowNativeParts");
        await Seconds(1);
        Check(Page is { } q && q.Listing.Title == "gy raid now" && !q.Listing.AutoJoin && Win != null, "and the pages again");
        book.Apply(new PartySearchResults(Enumerable.Range(0, 12).Select(i => Listing(i, i == 4 ? Search.PlayerCharId() : 0)).ToArray()));
        sent.Clear();
        await TapPage("do", 2);
        Check(sent.Count(s => s is PartyRecruitRegisterRequest { Title: "gy raid now", AutoJoin: false }) == 1, "one listing is sent: " + string.Join("; ", sent));
        await Seconds(0.4);
        Check(!PageOpen, "the page closes with it");
        sent.Clear();
        book.Apply(new PartyRecruitRegistered(new PartyRecruit { Id = 900, PartyId = 9, Title = "gy raid now", AutoJoin = false, MaxMembers = 4, MemberCount = 1, LeaderCharacterId = Search.PlayerCharId(), LeaderName = "Wanderer" }));
        await Answer(12);
        await Look("listed");
        await Tap("register");
        await Seconds(0.6);
        await LookPage("own");
        await TapPage("count 1");
        Check(Page.Listing.Chosen == 0 && !Page.Note.Hidden, "nothing in it can be changed, and why is said");
        sent.Clear();
        await TapPage("do", 2);
        await Seconds(0.4);
        Check(sent.Count == 0 && MessageBoxQueue.Current() != null, "its removal is asked for first");
        await Press(Key.Enter);
        await Seconds(0.5);
        Check(sent.Count == 1 && sent[0] is PartyRecruitRemoveRequest && !PageOpen && MessageBoxQueue.IsIdle, "yes removes it once: " + string.Join("; ", sent));
        sent.Clear();
        book.Apply(new PartyRecruitRemoved(900));
        await Answer(12);
    }

    async Task Again()
    {
        await Move(GetViewport().GetVisibleRect().End - Vector2.One);
        for (int i = 0; i < 600 && (Win.Counting || !Win.Note.Hidden); i++) await Frames(1);
        await Seconds(1);
        int drawn = 0;
        var canvas = (Node)Canvas;
        for (int i = 0; i < 60; i++) { await Frames(1); if (Win.Dirty || canvas.IsProcessing()) drawn++; }
        Check(drawn == 0, $"{drawn} of 60 frames work though nothing changes");
        for (int i = 0; i < 3; i++)
        {
            Search.CloseAtOnce();
            Open();
            Check(Win != null, "closed and opened in one frame it is the phone's still");
        }
        await Answer(12);
        await Look("reopened");
        await Tap("whisper 100");
        await Seconds(0.8);
        Check(Search.IsClosed, "a whisper closes the page that covers the chat");
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Godot;
using Ms2.Formats.Options;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2.Ui.Phone;
using Ms2Godot.Ui;
using Ms2Godot.Ui.Native;

namespace Ms2Godot.Tests;

/// <summary>
/// Display check (res://tests/phone_friends.tscn; args after `--`: --size WxH, --text PERCENT, --shot-dir DIR, --part 1|2, --icons; the density and the
/// safe edges come from MS2_TOUCH_DPI and MS2_TOUCH_SAFE): the friends window of a HudScene without a session in its layout for a
/// phone, taken through its lists, its question, its menu and its sends with real presses. Each picture is measured
/// (<see cref="PhoneMeasure"/>), every button is at least seven millimetres high, and each press sends its packet once.
/// Quits with 0 when every state holds.
/// </summary>
public partial class PhoneFriendsCheck : Node
{
    public override void _Ready()
    {
        var size = new Vector2I(3120, 1440);
        foreach (var a in OS.GetCmdlineUserArgs().SkipWhile(a => a != "--size").Skip(1).Take(1))
            if (a.Split('x') is [var w, var h]) size = new Vector2I(int.Parse(w), int.Parse(h));
        Settings.TextSize = int.Parse(OS.GetCmdlineUserArgs().SkipWhile(a => a != "--text").Skip(1).FirstOrDefault() ?? "100");
        ScreenMode.ApplyRequest(new WindowRequest(false, false, size.X, size.Y));
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new PhoneFriendsDriver { Name = "PhoneFriendsDriver", Wanted = size });
        GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
    }
}

public partial class PhoneFriendsDriver : Node
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    const double LeastMm = 7;

    public Vector2I Wanted;
    readonly List<string> fails = new();
    readonly List<string> sent = new();
    string shotDir;
    int shot;
    bool gms2;
    HudScene hud;

    void Check(bool ok, string what)
    {
        if (ok) return;
        fails.Add(what);
        GD.Print("phone friends FAIL: " + what);
    }

    async Task Frames(int n) { for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
    async Task Seconds(double s) => await ToSignal(GetTree().CreateTimer(s), SceneTreeTimer.SignalName.Timeout);

    T Field<T>(string name) where T : class => typeof(HudScene).GetField(name, Private)?.GetValue(hud) as T;
    object Call(string name, params object[] args) => typeof(HudScene).GetMethod(name, Private | BindingFlags.Public)!.Invoke(hud, args);
    CommunityController Friends => Field<CommunityController>("community");
    CommunityQueryController Question => Field<CommunityQueryController>("communityQuery");
    PopupMenuController Menu => Field<PopupMenuController>("popupMenu");
    MovieDialog Movie => Field<MovieDialog>("communityMovie");
    PhoneCommunityCanvas Canvas => IsInstanceValid(Movie) ? Movie?.View?.Native as PhoneCommunityCanvas : null;
    PhoneCommunityQueryCanvas QueryCanvas => Field<MovieDialog>("communityQueryMovie") is { } q && IsInstanceValid(q) ? q.View?.Native as PhoneCommunityQueryCanvas : null;
    PhoneMenuCanvas MenuCanvas => Field<MovieDialog>("popupMovie") is { } q && IsInstanceValid(q) ? q.View?.Native as PhoneMenuCanvas : null;
    bool MenuUp => MenuCanvas?.Window.Open == true;
    PhoneCommunityWindow Win => Canvas?.Window;
    PhoneCommunityQueryWindow Ask => QueryCanvas?.Window;

    // ---- the hand

    Vector2 Unit(Vector2 pixel) => GetWindow().GetFinalTransform().AffineInverse() * pixel;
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
    async Task TapAt(Vector2 pixel, int times = 1)
    {
        var at = Unit(pixel);
        await Move(at);
        for (int i = 0; i < times; i++)
        {
            Button(at, true); await Frames(2);
            Button(at, false); await Frames(2);
        }
    }

    static Vector2? Place(PhoneArea area, string name)
    {
        if (area.Find(name) is not { } p) return null;
        var b = area.Parts.Contains(p) ? p.Box : p.Box.Moved(area.List.View.X, area.List.View.Y - area.List.Scroll.Offset);
        return new Vector2(b.X + b.W / 2f, b.Y + b.H / 2f);
    }

    /// <summary>Presses a part of a window where it stands on the screen, past the time of a double tap unless it is one.</summary>
    async Task Tap(PhoneWindow window, PhoneArea area, string name, int times = 1)
    {
        await Seconds(0.4);
        window.Settle();
        if (Place(area, name) is not { } at) { Check(false, name + " is not there"); return; }
        await TapAt(at, times);
    }
    Task TapRow(string id, int times = 1) => Tap(Win, Win.List, "row " + id, times);
    Task TapAsk(string name, int times = 1) => Tap(Ask, Ask.Popup, name, times);

    async Task Key(Key key, char text = '\0')
    {
        foreach (bool down in new[] { true, false })
            Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Unicode = down ? text : 0, Pressed = down });
        await Frames(3);
    }
    async Task Type(string text) { foreach (char c in text) await Key((Key)char.ToUpperInvariant(c), c); }

    // ---- the picture

    async Task Look(string name, PhoneWindow window = null, PhoneSet set = null)
    {
        (window, set) = (window ?? Win, set ?? Canvas.Set);
        await Move(Unit(new Vector2(Wanted.X / 2f, Wanted.Y - 1)));       // the hand is drawn below the screen, not in the picture
        await Seconds(0.2);
        for (int i = 0; i < 300 && window.Counting && window.Note.Hidden; i++) await Frames(1);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = GetViewport().GetTexture().GetImage();
        if (shotDir != null) image.SavePng(Path.Combine(shotDir, $"{++shot:00}-{name}.png"));
        var c = PhoneMeasure.Of(window, set.Ink, set.Art, image);
        GD.Print($"phone friends {name}: {c.Buttons} buttons, {c.Texts} texts, {c.Pictures} pictures, {c.Rows} rows, {c.Faults.Count} faults");
        foreach (var f in c.Faults) Check(false, $"{name}: {f}");
        double mm = window.M.Screen.Dpi / 25.4;
        foreach (var a in window.Popup.Hidden ? window.Areas.Where(a => !a.Hidden) : new[] { window.Popup })
            foreach (var p in a.Parts.Concat(a.List?.Parts ?? Enumerable.Empty<PhonePart>()).Where(p => p.Tap != null))
                Check(Math.Min(p.Box.W, p.Box.H) / mm >= LeastMm - 0.02, $"{name}: {p.Name} is {Math.Min(p.Box.W, p.Box.H) / mm:0.00} mm");
    }

    // ---- the run

    public override void _Ready()
    {
        var args = OS.GetCmdlineUserArgs();
        for (int i = 0; i + 1 < args.Length; i++) if (args[i] == "--shot-dir") shotDir = args[i + 1];
        if (shotDir != null) DirAccess.MakeDirRecursiveAbsolute(shotDir);
        _ = Guarded();
    }

    async Task Guarded()
    {
        try { await Run(); }
        catch (Exception e) { Check(false, e.ToString()); }
        GD.Print("phone friends: " + (fails.Count == 0 ? "OK" : $"FAIL {fails.Count}"));
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    async Task Run()
    {
        await Frames(3);
        for (int i = 0; i < 1200 && (hud = GetTree().CurrentScene as HudScene) == null; i++) await Frames(1);
        for (int i = 0; i < 1200 && Field<Ms2.Ui.UiModel>("hudModel")?.ItemSlotSources == null; i++) await Frames(1);
        await Seconds(1.5);
        var have = ScreenMode.PixelSize(GetWindow());
        Check((int)have.X == Wanted.X && (int)have.Y == Wanted.Y, $"the window is {have}, not {Wanted}");
        GetViewport().Disable3D = true;
        gms2 = (bool)Call("Gms2Community");
        bool original = Settings.OriginalInventory;
        var touch = Settings.TouchWindows;
        try
        {
            (Settings.OriginalInventory, Settings.TouchWindows) = (false, TouchOptions.Mode.On);
            CommunityWindowDriver.Fill(hud, gms2);
            await Open();
            if (OS.GetCmdlineUserArgs().Contains("--icons")) { Icons(); return; }
            // the halves can run beside each other
            string part = OS.GetCmdlineUserArgs().SkipWhile(a => a != "--part").Skip(1).FirstOrDefault();
            if (part is null or "1") { await Lists(); await Requests(); }
            if (part is null or "2") await Questions();
            if (part is null or "3") { await Menus(); await Edges(); }
            if (part is null or "4") { await Names(); await News(); await Rest(); await Classic(); await Shut(); }
        }
        finally { (Settings.OriginalInventory, Settings.TouchWindows) = (original, touch); }
    }

    async Task Open()
    {
        Call("ToggleCommunity"); await Frames(3);
        Friends.NearbyPlayers = CommunityWindowDriver.Nearby;
        Friends.FindNearby = null;       // the rows above, not the field's
        Friends.SelfCharacterId = () => 1005;
        Friends.IsPartyMember = id => id is 1001 or 1003 or 7001;
        Friends.Send = p => sent.Add(p.GetType().Name);
        Call("ToggleCommunity"); await Seconds(0.6);
        Friends.SetTab(0);
        ulong t = Time.GetTicksUsec();
        Call("ToggleCommunity");
        GD.Print($"phone friends: open call {(Time.GetTicksUsec() - t) / 1000.0:F2} ms");
        await Seconds(0.8);
        Check(Win != null, "the phone's window opens");
        foreach (var name in Canvas.Set.Art.Missing) Check(false, "no picture for " + name);
    }

    /// <summary>The client's menu pictures side by side, to choose from.</summary>
    void Icons()
    {
        var sprite = typeof(PhoneArt).GetMethod("Sprite", Private);
        string[] states = { "up", "over", "down", "disabled", "selected_up", "selected_over", "selected_down" }, tabs = { "player", "buddy", "recv", "ban", "homeblock" };
        using var sheet = Image.CreateEmpty(states.Length * 90, tabs.Length * 90, false, Image.Format.Rgba8);
        sheet.Fill(new Color(0.2f, 0.22f, 0.26f));
        for (int y = 0; y < tabs.Length; y++)
            for (int x = 0; x < states.Length; x++)
            {
                if (sprite!.Invoke(Canvas.Set.Art, new object[] { $"uicommunitydialog#community_tab_icon_{tabs[y]}@{states[x]}", false }) is not { } p) continue;
                using var one = (Image)p.GetType().GetMethod("ToImage")!.Invoke(p, null);
                sheet.BlendRect(one, new Rect2I(0, 0, Math.Min(86, one.GetWidth()), Math.Min(86, one.GetHeight())), new Vector2I(x * 90 + 2, y * 90 + 2));
            }
        if (shotDir != null) sheet.SavePng(Path.Combine(shotDir, "icons.png"));
    }

    async Task Shoot(string name)
    {
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = GetViewport().GetTexture().GetImage();
        if (shotDir != null) image.SavePng(Path.Combine(shotDir, $"{++shot:00}-{name}.png"));
    }

    async Task PickTab(int tab)
    {
        await Tap(Win, Win.Tabs, "tab " + tab);
        await Frames(3);
        Check(Friends.Tab == tab, $"tab {tab} opens by a tap");
    }

    async Task Lists()
    {
        for (int tab = 0; tab < Win.Model.TabCount; tab++)
        {
            await PickTab(tab);
            Check(Win.Chosen < 0, "a new list begins with nobody chosen");
            await Look($"tab{tab}");
            for (int i = 0; i < Win.Model.Rows.Count; i++)
            {
                if (Win.Model.Rows[i].Vip) continue;
                string id = Win.Model.Rows[i].Id;
                Win.Model.Reveal(Win.Model.IndexOf(id)); await Frames(2);
                await TapRow(id);
                Check(Win.Chosen == i, $"a tap chooses row {i} of tab {tab}");
                if (i < 2 || i == Win.Model.Rows.Count - 1) await Look($"tab{tab}-row{i}");
            }
        }
        Check(sent.Count == 0, "looking at players sends nothing: " + string.Join(", ", sent));
    }

    void Leave(string id)
    {
        var book = (BuddyBook)Call("CommunityBook");
        book.Remove(book.FindById(long.Parse(id)));
    }

    /// <summary>Yes and no to a request, each pressed twice: one packet, then the buttons wait for the answer.</summary>
    async Task Requests()
    {
        await PickTab(2);
        foreach (string press in new[] { "accept", "decline" })
        {
            sent.Clear();
            string id = Win.Model.Rows.First(r => !r.Vip).Id;
            await TapRow(id);
            await Tap(Win, Win.Detail, press, 2);
            await Tap(Win, Win.Detail, press);
            Check(sent.Count == 1, $"{press} pressed three times sends {sent.Count}: {string.Join(", ", sent)}");
            await Look(press + "-waits");
            Leave(id);
            Friends.BuildBuddyList(2); await Frames(4);
            Check(Win.Model.IndexOf(id) < 0 && Win.Chosen < 0, "an answered request leaves and nobody else is chosen for it");
            await Look(press + "-answered");
        }
        await PickTab(1);
        sent.Clear();
        string waiting = Win.Model.Rows.First(r => r.Waiting).Id;
        Win.Model.Reveal(Win.Model.IndexOf(waiting));
        await TapRow(waiting);
        await Tap(Win, Win.Detail, "cancel", 2);
        Check(sent.Count == 1, $"taking an invitation back sends {sent.Count}");
        // the list turns while the finger is down: the press meant the row that was there
        string first = Win.Model.Rows[0].Id;
        Win.List.List.Scroll.Jump(0); Win.Mark(Win.List); Win.Settle(); await Seconds(0.4);
        if (Place(Win.List, "row " + first) is { } at)
        {
            Win.Choose(waiting); await Move(Unit(at));
            Button(Unit(at), true); await Frames(2);
            Leave(first);
            Friends.BuildBuddyList(1); await Frames(2);
            Button(Unit(at), false); await Frames(3);
            Check(Win.Model.Rows[0].Id != first && (Win.Chosen < 0 || Win.Model.Rows[Win.Chosen].Id == waiting), "a row that comes under the finger is not taken");
        }
        CommunityWindowDriver.Fill(hud, gms2);
        Friends.BuildBuddyList(1); await Frames(3);
    }

    async Task AskFor(int tab)
    {
        if (Ask != null) { Ask.Back(); await Seconds(0.5); }
        await PickTab(tab);
        await Tap(Win, Win.List, "add");
        await Seconds(0.4);
        Check(Ask != null, "the question opens");
        Question.Send = p => sent.Add(p.GetType().Name);
    }

    async Task Questions()
    {
        foreach (int tab in Enumerable.Range(1, Win.Model.TabCount - 1).Where(t => t != 2 && t != 4))
        {
            await AskFor(tab);
            await Look($"question{tab}", Ask, QueryCanvas.Set);
            sent.Clear();
            await TapAsk("cancel", 2); await Seconds(0.5);
            Check(Ask == null && sent.Count == 0, "no shuts the question and sends nothing");
            Check(Win != null, "and the page stays");
            await AskFor(tab);
            await TapAsk("name");
            Check(Ask.NameFocused, "a tap into the name takes the keys");
            await Type("Somebody");
            Check(Ask.Model.Name == "Somebody", $"the typed name is '{Ask.Model.Name}'");
            await Look($"question{tab}-typed", Ask, QueryCanvas.Set);
            string before = Ask.Model.Memo;
            await TapAsk("memo"); await Type("hello");
            Check(Ask.Model.Memo == before + "hello", $"the typed text is '{Ask.Model.Memo}'");
            await TapAsk("ok", 2); await Key(Godot.Key.Enter);
            Check(sent.Count == 1, $"yes pressed twice and Enter send {sent.Count}: {string.Join(", ", sent)}");
            await Look($"question{tab}-waits", Ask, QueryCanvas.Set);
            Ask.Back(); await Seconds(0.5);
            Check(Ask == null && Win != null, "the way back shuts the question alone");
            // Esc: first the typing, then the question, then the page stays
            await AskFor(tab);
            await TapAsk("name");
            await Key(Godot.Key.Escape); await Seconds(0.4);
            if (Ask != null) { Check(!Ask.NameFocused, "the first Esc ends the typing"); await Key(Godot.Key.Escape); await Seconds(0.4); }
            Check(Ask == null && Win != null, "Esc shuts the question and not the page");
        }
        await PickTab(3);
        await TapRow(Win.Model.Rows[0].Id);
        await Tap(Win, Win.Detail, "note"); await Seconds(0.4);
        Check(Ask != null, "a note is written in the question's form");
        if (Ask != null)
        {
            await Look("note", Ask, QueryCanvas.Set);
            Question.Send = p => sent.Add(p.GetType().Name);
            sent.Clear();
            await TapAsk("memo"); await Type("x");
            await TapAsk("ok", 2);
            Check(sent.Count == 1, $"a note is sent {sent.Count} times");
            Ask?.Back(); await Seconds(0.5);
        }
    }

    async Task Menus()
    {
        ((PopupMenuController)Call("EnsurePopupMenu")).FieldUser = id => CommunityWindowDriver.Nearby().Where(p => p.CharacterId == id)
            .Select(p => new Ms2.Net.Packets.UserBlock { CharacterId = id, Name = p.Name, Level = (short)p.Level, Picture = "" }).FirstOrDefault();
        for (int tab = 0; tab < Win.Model.TabCount; tab++)
        {
            if (tab == 2) continue;
            await PickTab(tab);
            string id = Win.Model.Rows.First(r => !r.Vip && !r.Waiting).Id;
            await TapRow(id);
            await Tap(Win, Win.Detail, "more");
            await Seconds(0.4);
            Check(MenuUp, $"tab {tab}: more opens the player's menu ({(Menu == null ? "none made" : MenuCanvas == null ? "not the phone's" : "not shown")})");
            if (!MenuUp) { await Shoot($"no-menu{tab}"); continue; }
            await Look($"menu{tab}", MenuCanvas.Window, MenuCanvas.Set);
            await Key(Godot.Key.Escape); await Seconds(0.4);
            Check(!MenuUp && Win != null, "Esc shuts the menu and not the page");
            if (MenuUp) { Menu.ClosePopup(); await Seconds(0.3); }
        }
        await PickTab(1);
        string away = Win.Model.Rows.First(r => r.Offline).Id;
        Win.Model.Reveal(Win.Model.IndexOf(away)); await TapRow(away);
        Win.Settle();
        string menuWord = Field<Ms2.Ui.UiModel>("hudModel").Tables.PopupMenuName(PopupMenuController.Whisper), buttonWord = string.Join("", Win.Detail.Find("whisper").Texts.Select(t => t.Text));
        Check(menuWord.Length > 0 && buttonWord == menuWord, $"the whisper button says what the player menu says ('{buttonWord}', '{menuWord}')");
        await Tap(Win, Win.Detail, "whisper"); await Frames(3);
        Check(Win != null, "nobody whispers to a player who is away");
        Check(!Win.Note.Hidden, "the page says why");
        await Shoot("whisper-says-why");
        await Seconds(3);
        Check(Win.Note.Hidden, "what was said goes by itself");
        await Look("whisper-said");
        string here = Win.Model.Rows.First(r => !r.Offline && !r.Waiting && !r.Vip).Id;
        Win.Model.Reveal(Win.Model.IndexOf(here)); await TapRow(here);
        await Tap(Win, Win.Detail, "whisper"); await Seconds(0.6);
        Check(Win == null, "whisper leaves the page for the chat");
        await Shoot("whisper");
        await Key(Godot.Key.Escape); await Seconds(0.3);
        if (Win == null) { Call("ToggleCommunity"); await Seconds(0.8); }
        Check(Win != null, "the page opens again after a whisper");
    }

    /// <summary>A screen that gets other safe edges: the page keeps its list and its player, the question its typed text.</summary>
    async Task Edges()
    {
        var edges = TouchDisplay.TestSafe;
        await PickTab(1);
        string id = Win.Model.Rows[1].Id;
        await TapRow(id);
        var open = Win;
        TouchDisplay.TestSafe = edges + new Vector4(edges.X > 0 ? 12 : 48, 0, 0, 0);
        await Seconds(1.2);
        Check(Win != null && Win != open, "other safe edges lay the page out again");
        Check(Friends.Tab == 1 && Win.Chosen == Win.Model.IndexOf(id), "the page keeps its list and its player");
        await Look("other-edges");
        await AskFor(1);
        await TapAsk("name"); await Type("Half");
        TouchDisplay.TestSafe = edges;
        await Seconds(1.2);
        Check(Ask != null && Ask.Model.Name == "Half", $"the question keeps its typed name: '{Ask?.Model.Name}'");
        if (Ask != null) await Look("question-other-edges", Ask, QueryCanvas.Set);
        Ask?.Back(); await Seconds(0.5);
    }

    /// <summary>Names, notes and houses hidden for a stream are hidden on the page too, and shown again after it. The question gets the real name.</summary>
    async Task Names()
    {
        string[] real = { "Player", "Alba", "WWWW", "BlockedOne", "Nearby", "Visitor", "short note", "noisy", "house", "Hello", "words", "item" };
        for (int tab = 0; tab < (gms2 ? 4 : 5); tab++)
        {
            await PickTab(tab);
            string id = Win.Model.Rows.First(r => !r.Vip).Id;
            await TapRow(id);
            string Shown() { Win.Settle(); return string.Join("|", Win.List.List.Parts.Concat(Win.Detail.Parts).SelectMany(q => q.Texts).Select(t => t.Text)); }
            string before = Shown();
            Settings.StreamerMode = true; await Seconds(0.3);
            string hidden = Shown();
            // the neutral label itself begins with "Player", so a name of the book is told by its number
            foreach (string s in Win.Model.Rows.Where(r => !r.Vip).Select(r => r.Name))
                Check(!System.Text.RegularExpressions.Regex.IsMatch(s, "WWWW|Alba|BlockedOne|Nearby|Visitor|^[Pp]layer[123][0-7]$"), $"list {tab} hides names: '{s}'");
            foreach (string s in real.Skip(1)) Check(!hidden.Contains(s), $"list {tab} hides '{s}': {hidden}");
            Check(Win.Chosen >= 0 && Win.Model.Rows[Win.Chosen].Id == id, "the chosen player stays chosen");
            if (tab == 1) await Look("names-hidden");
            Settings.StreamerMode = false; await Seconds(0.3);
            Check(Shown() == before, $"list {tab} shows the names again: {before} / {Shown()}");
        }
    }

    /// <summary>What the server tells while the page is open: a friend leaves, one is blocked, a request is taken back.</summary>
    async Task News()
    {
        var book = (BuddyBook)typeof(HudScene).GetMethod("CommunityBook", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(hud, null);
        await PickTab(1);
        var here = Win.Model.Rows.First(r => !r.Offline && !r.Waiting && !r.Vip);
        await TapRow(here.Id);
        var friend = book.FindById(long.Parse(here.Id));
        int stood = Win.Chosen;
        friend.Online = false;
        Friends.OnPacket(new BuddyMessage(0xe) { Flag = 1 });
        Friends.OnPacket(new BuddyMessage(1));
        await Seconds(0.4);
        Check(Win.Chosen > stood && Win.Model.Rows[Win.Chosen] is { Offline: true } now && now.Id == here.Id, $"a friend who left moves down and stays chosen: {stood} to {Win.Chosen}");
        await Look("friend-left");
        friend.Blocked = true;
        Friends.OnPacket(new BuddyMessage(1));
        await Seconds(0.4);
        Check(Win.Model.IndexOf(here.Id) < 0 && Win.Chosen < 0 && Win.Detail.Find("whisper") == null, "a blocked friend is gone from the friends, with the buttons");
        await PickTab(3);
        Check(Win.Model.IndexOf(here.Id) >= 0, "and stands among the blocked");
        await TapRow(here.Id);
        Check(Win.Detail.Find("whisper") == null && Win.Detail.Find("visit") == null, "nothing is sent to a blocked player");
        friend.Blocked = false; friend.Online = true;
        await PickTab(1);
    }

    async Task Rest()
    {
        await Seconds(0.5);
        int marked = 0;
        for (int i = 0; i < 60; i++) { await Frames(1); if (Win.Dirty || Win.Counting) marked++; }
        Check(marked == 0, $"{marked} of 60 frames draw though nothing changes");
    }

    /// <summary>The original windows option with the page open: the movie at once, and back.</summary>
    async Task Classic()
    {
        hud.OriginalWindowsScripted(true);
        await Seconds(1);
        Check(Win == null && Movie != null && Friends is { IsClosed: false, Native: null }, "the option shows the movie at once");
        hud.OriginalWindowsScripted(false);
        await Seconds(1);
        Check(Win != null, "and the page again");
    }

    async Task Shut()
    {
        // as the movie's, the window counts as open until it has gone: the call that opens it again comes in that very frame
        void Again() { Friends.Unloaded -= Again; Call("OpenCommunity"); }
        Friends.Unloaded += Again;
        Call("ToggleCommunity");
        await Seconds(0.5);
        Check(Win != null && Movie != null && !Friends.IsClosed, "closed and opened in one frame the page stands");
        Friends.Unloaded -= Again;
        if (Win == null) { Call("OpenCommunity"); await Seconds(0.5); }
        await Tap(Win, Win.Bar, "close"); await Seconds(0.6);
        Check(Movie == null, "the close button closes it");
        ulong t = Time.GetTicksUsec();
        Call("ToggleCommunity");
        GD.Print($"phone friends: next open call {(Time.GetTicksUsec() - t) / 1000.0:F2} ms");
        await Seconds(0.5);
        await Key(Godot.Key.Escape); await Seconds(0.6);
        Check(Movie == null, "Esc closes it");
    }
}

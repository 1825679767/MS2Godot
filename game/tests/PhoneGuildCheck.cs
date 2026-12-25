using System;
using System.Collections.Generic;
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
/// Display check (res://tests/phone_guild.tscn; args after `--`: --size WxH, --text PERCENT, --shot-dir DIR, --part 1..6; the density and the
/// safe edges come from MS2_TOUCH_DPI and MS2_TOUCH_SAFE): the guild window of a HudScene without a session in its layout for a phone,
/// over guilds of its own, taken through its pages, its small windows and its sends with real presses. Each picture is measured
/// (<see cref="PhoneMeasure"/>), every button is at least seven millimetres high, and each press asks or sends once.
/// Parts: 1 the master's pages, 2 outside a guild, a member without rights and the older guilds, 3 the small windows, 4 what is sent,
/// 5 the way back, other edges and the original windows, 6 the choice of the guild's house. Quits with 0 when every state holds.
/// </summary>
public partial class PhoneGuildCheck : Node
{
    public override void _Ready()
    {
        var size = new Vector2I(3120, 1440);
        if (GuildWindowCheck.Arg("--size")?.Split('x') is [var w, var h]) size = new Vector2I(int.Parse(w), int.Parse(h));
        Settings.TextSize = int.Parse(GuildWindowCheck.Arg("--text") ?? "100");
        ScreenMode.ApplyRequest(new WindowRequest(false, false, size.X, size.Y));
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new PhoneGuildDriver { Name = "PhoneGuildDriver", Wanted = size });
        GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
    }
}

public partial class PhoneGuildDriver : Node
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    const double LeastMm = 7;

    public Vector2I Wanted;
    readonly List<string> fails = new(), asked = new();
    string shotDir;
    int shot;
    HudScene hud;
    GuildBook book;
    MessageBoxData box;
    bool oldGuilds;

    void Check(bool ok, string what)
    {
        if (ok) return;
        fails.Add(what);
        GD.Print("phone guild FAIL: " + what);
    }

    async Task Frames(int n) { for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
    async Task Seconds(double s) => await ToSignal(GetTree().CreateTimer(s), SceneTreeTimer.SignalName.Timeout);
    T Field<T>(string name) where T : class => typeof(HudScene).GetField(name, Private)?.GetValue(hud) as T;
    object Call(string name, params object[] args) => typeof(HudScene).GetMethod(name, Private | BindingFlags.Public)!.Invoke(hud, args);

    MovieDialog Movie => Field<MovieDialog>("guildMovie");
    GuildDialogController Guild => Field<GuildDialogController>("guild");
    PhoneGuildCanvas Canvas => IsInstanceValid(Movie) ? Movie?.View?.Native as PhoneGuildCanvas : null;
    PhoneGuildWindow Win => Canvas?.Window;
    MovieDialog HouseMovie => Field<MovieDialog>("guildHouseUpgradeMovie");
    PhoneGuildHouseCanvas HouseCanvas => HouseMovie is { } m && IsInstanceValid(m) ? m.View?.Native as PhoneGuildHouseCanvas : null;
    /// <summary>The page in front: the choice of the house over the guild's page.</summary>
    PhoneGuildPages Front => HouseCanvas?.Window ?? (PhoneGuildPages)Win;
    PhoneSet Set => HouseCanvas?.Set ?? Canvas.Set;
    PhoneMenuCanvas MenuCanvas => Field<MovieDialog>("popupMovie") is { } q && IsInstanceValid(q) ? q.View?.Native as PhoneMenuCanvas : null;
    bool MenuUp => MenuCanvas?.Window.Open == true;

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

    static Vector2? Place(PhoneArea area, string name)
    {
        if (area.Find(name) is not { } p) return null;
        if (!area.Parts.Contains(p)) area.List.Show(p);
        var b = area.Parts.Contains(p) ? p.Box : p.Box.Moved(area.List.View.X, area.List.View.Y - area.List.Scroll.Offset);
        return new Vector2(b.X + b.W / 2f, b.Y + b.H / 2f);
    }

    /// <summary>Presses a part where it stands on the screen, past the time of a double tap unless it is one.</summary>
    async Task Tap(PhoneArea area, string name, int times = 1)
    {
        await Seconds(0.36);
        Front.Settle();
        if (Place(area, name) is not { } at) { Check(false, $"{name} is not there"); return; }
        var unit = Unit(at);
        await Move(unit);
        // on a busy machine a double tap takes longer than one may: its time stands still
        var page = Front;
        var clock = page.Clock;
        if (times > 1) { double now = clock(); page.Clock = () => now; }
        for (int i = 0; i < times; i++)
        {
            Button(unit, true); await Frames(2);
            Button(unit, false); await Frames(2);
        }
        page.Clock = clock;
    }
    Task TapPopup(string name, int times = 1) => Tap(Win.Popup, name, times);

    async Task Key(Key key, char text = '\0')
    {
        foreach (bool down in new[] { true, false })
            Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Unicode = down ? text : 0, Pressed = down });
        await Frames(3);
    }
    async Task Type(string text) { foreach (char c in text) await Key((Key)char.ToUpperInvariant(c), c); }

    // ---- the picture

    async Task Look(string name, bool behind = false)
    {
        await Move(Unit(new Vector2(Wanted.X / 2f, Wanted.Y - 1)));       // the hand is drawn below the screen, not in the picture
        await Seconds(0.15);
        for (int i = 0; i < 300 && Front.Counting && Front.Note.Hidden; i++) await Frames(1);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = GetViewport().GetTexture().GetImage();
        if (shotDir != null) image.SavePng(Path.Combine(shotDir, $"{++shot:00}-{name}.png"));
        if (behind) return;
        var c = PhoneMeasure.Of(Front, Set.Ink, Set.Art, image);
        GD.Print($"phone guild {name}: {c.Buttons} buttons, {c.Texts} texts, {c.Pictures} pictures, {c.Rows} rows, {c.Faults.Count} faults");
        foreach (var f in c.Faults.Where(f => !f.Contains("more</b>") && (Front.Note.Hidden || !f.Contains("something of it shows")))) Check(false, $"{name}: {f}");      // a notice with a tag typed into it; a note lies over the list
        double mm = Front.M.Screen.Dpi / 25.4;
        // nothing is cut; the narrowest screens do cut a name of a dozen wide letters
        foreach (var a in Front.Areas.Where(a => !a.Hidden))
            foreach (var p in a.Parts.Concat(a.List?.Parts ?? Enumerable.Empty<PhonePart>()))
                foreach (var t in p.Texts)
                    if (t.Text.Contains('\u2026') && !t.Text.Contains("WWWW") && !t.Text.Contains("wwww")) Check(false, $"{name}: {a.Name} / {p.Name}: \"{t.Text}\" is cut");
        foreach (var a in Front.Popup.Hidden ? Front.Areas.Where(a => !a.Hidden) : new[] { Front.Popup })
        {
            foreach (var p in a.Parts.Concat(a.List?.Parts ?? Enumerable.Empty<PhonePart>()).Where(p => p.Tap != null))
                Check(Math.Min(p.Box.W, p.Box.H) / mm >= LeastMm - 0.02, $"{name}: {p.Name} is {Math.Min(p.Box.W, p.Box.H) / mm:0.00} mm");
            if (a.List is { View.Empty: false } l) Check(a.Box.Has(l.View), $"{name}: the list of {a.Name} leaves its panel");
        }
        if (!Front.Popup.Hidden) Check(new PhoneRect(0, 0, Wanted.X, Wanted.Y).Has(Front.Popup.Box), $"{name}: the small window leaves the screen {Front.Popup.Box}");
        // the buttons at the bottom of the details begin below what is read there
        if (Front.Popup.Hidden && Front.Detail.Parts.Where(p => p.Row != null && p.Row.StartsWith("buttons")).Select(p => p.Box.Y).DefaultIfEmpty(int.MaxValue).Min() is var top)
            Check(Front.Detail.List.View.Bottom <= top, $"{name}: what is read runs under the buttons");
    }

    // ---- the run

    public override void _Ready()
    {
        shotDir = GuildWindowCheck.Arg("--shot-dir");
        if (shotDir != null) Directory.CreateDirectory(shotDir);
        _ = Guarded();
    }

    async Task Guarded()
    {
        try { await Run(); }
        catch (Exception e) { Check(false, e.ToString()); }
        GD.Print("phone guild: " + (fails.Count == 0 ? "OK" : $"FAIL {fails.Count}"));
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    async Task Run()
    {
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
            var model = Field<UiModel>("hudModel");
            var byData = model.FeatureEnabledByName;
            model.FeatureEnabledByName = f => oldGuilds ? f == "GuildPvP" || f != "GuildSystem01" && byData(f) : byData(f);
            // as in the game, where they are made once the field is in: the first open waits for none
            PhoneUi.Prepare(Field<UiAssets>("assets"), GetWindow());
            for (int i = 0; i < 6000 && PhoneUi.Working; i++) await Frames(1);
            Check(!PhoneUi.Working, "a worker is still preparing the phone windows");
            string part = GuildWindowCheck.Arg("--part");
            if (part is null or "1") await Pages("master", InGuild);
            if (part is null or "2")
            {
                await Pages("out", new[] { "Join", "Create" });
                await Pages("member", new[] { "Info", "Member", "Skill", "House", "Storage" });
                oldGuilds = true;
                await Pages("master", new[] { "Info", "Event", "ChampionShip", "ChampionShipHistroy" });
                oldGuilds = false;
            }
            if (part is null or "3") await SmallWindows();
            if (part is null or "4") await Sends();
            if (part is null or "6") await House();
            if (part is null or "5") { await Pad(); await Ways(); await Rest(); await Classic(); await Shut(); }
        }
        finally { (Settings.OriginalInventory, Settings.TouchWindows, TouchDisplay.TestKeyboard) = (original, touch, 0); }
    }

    static readonly string[] InGuild = { "Info", "Member", "Skill", "MemberSkill", "Event", "House", "Storage", "Raid", "AcceptMember", "Manager" };

    async Task Open(string kind)
    {
        Guild?.CloseAtOnce();
        await Frames(2);
        book = new GuildBook { Send = p => asked.Add("sent " + p.GetType().Name) };
        book.Notice += (t, type, log) => asked.Add($"notice \"{t}\"");
        book.Box += t => asked.Add($"box \"{t}\"");
        typeof(HudScene).GetField("offlineGuild", BindingFlags.Static | BindingFlags.NonPublic)!.SetValue(null, book);
        Call("GuildState");
        string me = book.PlayerName() ?? "Me";
        if (kind != "out") GuildFixture.Fill(book, me, kind == "master", kind == "officer" ? 4095 : 0);
        ulong t = Time.GetTicksUsec();
        Call("OpenGuild");
        GD.Print($"phone guild: open call {(Time.GetTicksUsec() - t) / 1000.0:F2} ms");
        if (oldGuilds) Guild.GuildChampionshipOpen = book.GuildChampionshipOpen = () => true;
        if (kind == "out") GuildFixture.Search(book);
        Guild.PlayerCharId = () => 12;
        Guild.ShowBox = d => { asked.Add($"box {d.Type}"); box = d; };
        await Seconds(0.6);
        Check(Win != null, "the phone's window opens");
        foreach (var name in Canvas.Set.Art.Missing) GD.Print("phone guild: no picture for " + name);
    }

    async Task GoTo(string page)
    {
        await Tap(Win.Tabs, "tab " + page);
        if (page == "ChampionShipHistroy") GuildFixture.History(book);
        await Seconds(0.3);
    }

    /// <summary>Every page with its own tabs, before and after a row is chosen in it.</summary>
    async Task Pages(string kind, string[] pages)
    {
        await Open(kind);
        string of = oldGuilds ? "old-" : "";
        foreach (string page in pages)
        {
            await GoTo(page);
            int inner = Math.Max(1, GuildWindowState.InnerTabs(Win.Guild.Page).Count);
            for (int i = 0; i < inner; i++)
            {
                if (i > 0) await Tap(Win.List, "inner " + i);
                asked.Clear();
                await Look($"{of}{kind}-{page}-{i}");
                var rows = Win.List.List.Parts.Where(p => p.Tap != null && (p.Kind == PhoneKind.Field || p.Kind == PhoneKind.Slot)).ToArray();
                if (rows.Length < 2) continue;
                await Tap(Win.List, rows[1].Name);
                await Look($"{of}{kind}-{page}-{i}-chosen");
                Check(asked.Count == 0, $"{page}: a tap on a row only chooses it: {string.Join(", ", asked)}");
                Check(Win.List.Find(rows[1].Name)?.Chosen == true, $"{page}: the tapped row is the chosen one");
            }
        }
    }

    // ---- the small windows

    async Task SmallWindows()
    {
        await Open("master");
        await GoTo("Info");
        await Tap(Win.Bar, "donate"); await Look("donate");
        Check(Win.Guild.Popup == GuildPopup.Donate, "donate opens its window");
        await TapPopup("+1"); await TapPopup("+1"); await Look("donate-more");
        int count = Win.Guild.DonateCount;
        Check(count == Math.Min(3, Win.Guild.DonateMax), $"two steps give {count} of {Win.Guild.DonateMax}");
        await TapPopup("most"); Check(Win.Guild.DonateCount == Win.Guild.DonateMax, "all of it");
        await TapPopup("no", 2); await Frames(3);
        Check(Win.Guild.Popup == GuildPopup.None && Win.Popup.Hidden, "no shuts it");
        await Tap(Win.List, "focus"); await Look("focus");
        await TapPopup("type 0"); await TapPopup("type 9"); await Look("focus-ticked");
        Win.Back(); await Frames(3);
        Check(Win != null && Win.Guild.Popup == GuildPopup.None, "the way back shuts the small window alone");

        await Tap(Win.Bar, "mail"); await Look("letter");
        await TapPopup("letter title"); await Type("news");
        Check(Win.Guild.Mail.Title == "news", $"the typed title is '{Win.Guild.Mail.Title}'");
        await LetterTap(); await Type("hello all");
        Check(Win.Guild.Mail.Body == "hello all", $"the typed letter is '{Win.Guild.Mail.Body}'");
        await Look("letter-typed");
        TouchDisplay.TestKeyboard = Wanted.Y * 0.48f; await Frames(4); await Look("letter-keyboard");
        Check(Win.BoxOf(GuildField.MailBody).Bottom <= Wanted.Y - (int)TouchDisplay.TestKeyboard, "the letter ends above the keyboard");
        TouchDisplay.TestKeyboard = 0; await Frames(3);
        Win.Back(); await Frames(3);
        if (Win.Guild.Popup != GuildPopup.None) { Win.Back(); await Frames(3); }
        Check(Win != null && Win.Guild.Popup == GuildPopup.None, "and the letter");

        await GoTo("Manager");
        await Tap(Win.List, "grades"); await Look("ranks");
        await TapPopup("grade 2"); await TapPopup("right 0"); await TapPopup("grade name"); await Type("x");
        Check(Win.Guild.Edited[2].Name.EndsWith('x'), $"the typed rank is '{Win.Guild.Edited[2].Name}'");
        Check(Win.Guild.RightOn(0), "a right is ticked");
        await Look("ranks-other");
        await TapPopup("no"); await Frames(3);
        await Tap(Win.List, "member 2");
        await Tap(Win.Detail, "grade"); await Look("member-rank");
        await TapPopup("grade 3"); Check(Win.Guild.NewGrade == 3, "a rank is chosen"); await Look("member-rank-other");
        await TapPopup("no"); await Frames(3);

        await GoTo("Storage");
        await Tap(Win.List, "slot 1");
        await Tap(Win.Detail, "gift");
        Check(Win.Guild.Popup == GuildPopup.Gift, "gift opens its window");
        await Look("gift");
        await TapPopup("receiver 2"); await TapPopup("+1"); await Look("gift-for");
        Check(Win.Guild.GiftTo != null, "a receiver is chosen");
        await TapPopup("no"); await Frames(3);
        await GoTo("Member");
        await Tap(Win.List, "sort"); await Look("orders");
        await TapPopup("sort 4"); await Frames(3);
        Check(Win.Guild.Sort == 4 && Win.Popup.Hidden, "an order is chosen");
        await Look("ordered");
        Check(asked.All(a => !a.StartsWith("sent")), "nothing of it was sent: " + string.Join(", ", asked));
    }

    /// <summary>A tap into the letter, which has no part of its own to tap.</summary>
    async Task LetterTap()
    {
        await Seconds(0.36);
        Front.Settle();
        var b = Win.BoxOf(GuildField.MailBody);
        var at = Unit(new Vector2(b.X + b.W / 2f, b.Y + b.H / 2f));
        await Move(at);
        Button(at, true); await Frames(2); Button(at, false); await Frames(3);
        Check(Win.Focus == GuildField.MailBody, "a tap into the letter takes the keys");
    }

    // ---- what is sent

    int Sent => asked.Count(a => a.StartsWith("sent"));
    /// <summary>The first button of the shown question is yes, the second no.</summary>
    void Answer(int button)
    {
        if (box?.Callback != null) box.Callback(button, box);
        else box?.Listener?.OnMessageBox(null, button, box.Extra);
        box = null;
    }
    int Boxes => asked.Count(a => a.StartsWith("box"));

    /// <summary>A press asks once; no sends nothing, and yes sends once however often it is said.</summary>
    async Task Asks(string what, Func<PhoneArea> area, string button)
    {
        asked.Clear(); box = null;
        await Tap(area(), button, 2);
        Check(Boxes == 1 && Sent == 0, $"{what} pressed twice asks {Boxes} times and sends {Sent}: {string.Join(", ", asked)}");
        Answer(1);
        Check(Sent == 0, $"{what}: no sends nothing");
        asked.Clear();
        await Tap(area(), button);
        Check(Boxes == 1, $"{what} asks again");
        Answer(0);
        await Frames(3);
        Check(Sent == 1, $"{what}: yes sends {Sent}: {string.Join(", ", asked)}");
        await Tap(area(), button);
        Check(Sent == 1, $"{what}: another press before the answer sends {Sent}");
        await Look("waits-" + button);
        book.Apply(new GuildMessage(0x4f) { ErrorKind = 1, ErrorCode = 1 });       // the server says no
        await Frames(3);
        Check(!book.Waiting, $"{what}: the buttons are back after the refusal");
    }

    async Task Sends()
    {
        await Open("master");
        await GoTo("Manager");
        await Tap(Win.List, "member 2");
        await Asks("expel", () => Win.Detail, "expel");
        await Asks("a new leader", () => Win.Detail, "master");
        await GoTo("Info");
        // a guild with members is not disbanded: it says so
        asked.Clear(); box = null;
        await Tap(Win.Detail, "leave", 2);
        Check(Boxes == 1 && Sent == 0, "disband asks once");
        Check(box?.Msg.StartsWith(book.GuildName) == true, "the question names the guild");
        if (shotDir != null && box != null)
        {
            var question = box;
            MessageBoxQueue.Show(question);
            await Seconds(1);
            await Look("disband", behind: true);     // the question dims the page
            MessageBoxLayer.Instance?.Click(1);
            await Seconds(1);
            box = question;
        }
        Answer(0); await Frames(3);
        Check(Boxes == 2 && Sent == 0, "and says that there are members: " + string.Join(", ", asked));
        await GoTo("AcceptMember");
        await Tap(Win.List, "request 1");
        asked.Clear();
        await Tap(Win.Detail, "accept", 2);
        GD.Print("phone guild accept: " + string.Join(", ", asked));
        Check(Sent == 1, $"accept pressed twice sends {Sent}");
        await Open("member");
        await GoTo("Info");
        await Asks("leave", () => Win.Detail, "leave");
        foreach (string right in new[] { "notice", "mark" })
        {
            asked.Clear();
            await Tap(Win.List, right);
            Check(asked.Count == 0 && !Win.Note.Hidden, $"{right}: a rank without the right is told so and sends nothing");
            await Seconds(0.3);
        }
        await Look("no-right");
    }

    // ---- the choice of the guild's house

    async Task House()
    {
        await Open("master");
        await GoTo("House");
        await Tap(Win.Detail, "upgrade house");
        await Seconds(0.6);
        Check(HouseCanvas != null, "the choice of the house opens for fingers");
        if (HouseCanvas == null) return;
        var c = Field<GuildHouseUpgradeDialogController>("guildHouseUpgrade");
        c.ShowBox = d => { asked.Add($"box {d.Type}"); box = d; };
        PhoneGuildHouseWindow House() => HouseCanvas?.Window;
        asked.Clear();
        await Look("house");
        for (int level = 1; level <= House().Model.Levels; level++)
        {
            await Tap(House().Tabs, "level " + level); await Seconds(0.3);
            await Tap(House().List, "house " + House().Model.Themes.Count); await Seconds(0.3);
            await Look("house-level-" + level);
        }
        await Tap(House().Detail, "wide picture");
        await Look("house-large");
        House().Back(); await Frames(3);
        Check(House() is { Large: false }, "Back leaves the large picture first");
        Check(asked.Count == 0, "looking asks nothing: " + string.Join(", ", asked));
        // another house of the guild's level, which its level allows
        book.Info.Fund = int.MaxValue;
        int other = book.HouseTheme == 1 ? 2 : 1;
        await Tap(House().Tabs, "level " + book.HouseLevel); await Seconds(0.3);
        await Tap(House().List, "house " + other); await Seconds(0.3);
        await Asks("another house", () => House().Detail, "buy");
        var edges = TouchDisplay.TestSafe;
        var was = House();
        TouchDisplay.TestSafe = edges + new Vector4(edges.X > 0 ? 12 : 48, 0, 0, 0);
        await Seconds(1.2);
        Check(House() != null && House() != was && (c.Level, c.Theme) == (book.HouseLevel, other), "other edges: laid out again with the same house");
        await Look("house-other-edges");
        TouchDisplay.TestSafe = edges;
        await Seconds(1.2);
        hud.OriginalWindowsScripted(true); await Seconds(1);
        Check(HouseCanvas == null && c is { IsClosed: false, Native: null } && (c.Level, c.Theme) == (book.HouseLevel, other), "the option shows the movie at once, on the same house");
        hud.OriginalWindowsScripted(false); await Seconds(1);
        Check(House() != null && (c.Level, c.Theme) == (book.HouseLevel, other), "and the page again");
        await Key(Godot.Key.Escape); await Seconds(0.6);
        Check(HouseCanvas == null && Win != null, "Esc goes back to the guild");
        await Open("member");
        await GoTo("House");
        await Tap(Win.Detail, "upgrade house"); await Seconds(0.6);
        c = Field<GuildHouseUpgradeDialogController>("guildHouseUpgrade");
        c.ShowBox = d => { asked.Add($"box {d.Type}"); box = d; };
        await Tap(House().Tabs, "level 5"); await Seconds(0.3);
        asked.Clear();
        await Tap(House().Detail, "buy");
        Check(asked.Count == 0 && !House().Note.Hidden, "a member is told that the master buys");
        await Look("house-member");
        await Tap(House().Bar, "close"); await Seconds(0.6);
        Check(HouseCanvas == null && Win != null, "the close button leaves the guild open");
    }

    // ---- the way back, other edges, the option

    /// <summary>A pad has no places in this window: its cursor works the tabs, the rows and the buttons.</summary>
    async Task Pad()
    {
        await Open("master");
        await PadHand.Use(this, true);
        async Task Press(PhoneArea area, string name)
        {
            await Seconds(0.36);
            Front.Settle();
            Check(Place(area, name) is { } at && await PadHand.Click(this, at), $"pad: the cursor reaches {name}");
        }
        await Press(Win.Tabs, "tab Manager");
        await Seconds(0.3);
        Check(Win.Guild.Page == GuildPage.Manage, "pad: a press opens the tab");
        await Press(Win.List, "member 2");
        Check(Win.Guild.Chosen == Win.Guild.Managed[2], "pad: a press picks the member");
        asked.Clear();
        await Press(Win.Detail, "expel");
        Check(asked.Count == 1 && asked[0].StartsWith("box"), "pad: a press asks once: " + string.Join(", ", asked));
        await PadHand.Use(this, false);
    }

    async Task Ways()
    {
        await Open("master");
        await GoTo("Member");
        await Tap(Win.List, "member 3");
        string name = Win.Picked;
        await Tap(Win.Detail, "menu"); await Seconds(0.4);
        Check(MenuUp, "more opens the player's menu");
        if (MenuUp) { await Key(Godot.Key.Escape); await Seconds(0.4); Check(!MenuUp && Win != null, "Esc shuts the menu and not the page"); }
        var edges = TouchDisplay.TestSafe;
        var was = Win;
        TouchDisplay.TestSafe = edges + new Vector4(edges.X > 0 ? 12 : 48, 0, 0, 0);
        await Seconds(1.2);
        Check(Win != null && Win != was, "other safe edges lay the page out again");
        Check(Win.Guild.Page == GuildPage.Member && Win.Picked == name, $"with the same page and the same member, not {Win.Guild.Page} and '{Win.Picked}'");
        await Look("other-edges");
        await Tap(Win.Bar, "mail"); await TapPopup("letter title"); await Type("half");
        TouchDisplay.TestSafe = edges;
        await Seconds(1.2);
        Check(Win.Guild.Popup == GuildPopup.Mail && Win.Guild.Mail.Title == "half", "the letter goes on");
        Win.Back(); await Frames(3); if (Win.Guild.Popup != GuildPopup.None) Win.Back();
        await Frames(3);
        // Esc: the small window, then the window
        await Tap(Win.Bar, "donate");
        await Key(Godot.Key.Escape); await Seconds(0.3);
        Check(Win != null && Win.Guild.Popup == GuildPopup.None, "Esc shuts the small window first");
        await Key(Godot.Key.Escape); await Seconds(0.6);
        Check(Win == null, "and then the window");
    }

    async Task Rest()
    {
        await Open("master");
        await GoTo("Info");
        await Seconds(1);
        int marked = 0;
        for (int i = 0; i < 60; i++) { await Frames(1); if (Win.Dirty || Win.Counting) marked++; }
        Check(marked == 0, $"{marked} of 60 frames draw though nothing changes");
    }

    async Task Classic()
    {
        await GoTo("Member");
        hud.OriginalWindowsScripted(true);
        await Seconds(1);
        Check(Win == null && Movie != null && Guild is { IsClosed: false, Native: null }, "the option shows the movie at once");
        hud.OriginalWindowsScripted(false);
        await Seconds(1);
        Check(Win != null && Win.Guild.Page == GuildPage.Member, "and the page again");
    }

    async Task Shut()
    {
        // the window counts as open until it has gone: the call that opens it again comes in that very frame
        void Again() { Guild.Unloaded -= Again; Call("OpenGuild"); }
        Guild.Unloaded += Again;
        Call("ToggleGuild");
        await Seconds(0.6);
        Check(Win != null && Movie != null && !Guild.IsClosed, "closed and opened in one frame the page stands");
        Guild.Unloaded -= Again;
        if (Win == null) { Call("OpenGuild"); await Seconds(0.5); }
        await Tap(Win.Bar, "close"); await Seconds(0.6);
        Check(Movie == null, "the close button closes it");
    }
}

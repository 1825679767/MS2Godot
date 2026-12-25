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
/// Display check (res://tests/phone_mail.tscn; args after `--`: --size WxH, --text PERCENT, --shot-dir DIR; the density and the safe edges come
/// from MS2_TOUCH_DPI and MS2_TOUCH_SAFE): the mailbox and the page to write a letter in their layouts for a phone, over the letters of
/// <see cref="MailFixture"/>, taken through their states with real presses. Each picture is measured (<see cref="PhoneMeasure"/>).
/// Quits with 0 when every state holds.
/// </summary>
public partial class PhoneMailCheck : Node
{
    public override void _Ready()
    {
        var size = new Vector2I(3120, 1440);
        if (MailWindowCheck.Arg("--size")?.Split('x') is [var w, var h]) size = new Vector2I(int.Parse(w), int.Parse(h));
        Settings.TextSize = int.Parse(MailWindowCheck.Arg("--text") ?? "100");
        ScreenMode.ApplyRequest(new WindowRequest(false, false, size.X, size.Y));
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new PhoneMailDriver { Name = "PhoneMailDriver", Wanted = size });
        GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
    }
}

public partial class PhoneMailDriver : Node
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

    public Vector2I Wanted;
    readonly List<string> fails = new(), sent = new();
    string shotDir;
    int shot;
    HudScene hud;
    MailBook book;
    MessageBoxData box;

    void Check(bool ok, string what)
    {
        if (ok) return;
        fails.Add(what);
        GD.Print("phone mail FAIL: " + what);
    }

    async Task Frames(int n) { for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
    async Task Seconds(double s) => await ToSignal(GetTree().CreateTimer(s), SceneTreeTimer.SignalName.Timeout);
    T Field<T>(string name) where T : class => typeof(HudScene).GetField(name, Private)?.GetValue(hud) as T;
    object Call(string name, params object[] args) => typeof(HudScene).GetMethod(name, Private)!.Invoke(hud, args);

    MovieDialog BoxMovie => Field<MovieDialog>("mailMovie");
    MovieDialog PageMovie => Field<MovieDialog>("mailSendMovie");
    MailListController Mail => Field<MailListController>("mail");
    MailSendDialogController Send => Field<MailSendDialogController>("mailSend");
    PhoneMailCanvas BoxCanvas => BoxMovie?.View?.Native as PhoneMailCanvas;
    PhoneMailSendCanvas PageCanvas => PageMovie?.View?.Native as PhoneMailSendCanvas;
    PhoneMailWindow Win => BoxCanvas?.Window;
    PhoneMailSendWindow Page => PageCanvas?.Window;

    // ---- a finger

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

    /// <summary>Where the ink of the letter's first line starts on the screen.</summary>
    async Task<Vector2I> FirstInk()
    {
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = GetViewport().GetTexture().GetImage();
        var v = Page.TextBoxOf(MailField.Content);
        int left = int.MaxValue, top = int.MaxValue;
        for (int y = v.Y; y < v.Y + Page.LinePitch; y++)
            for (int x = v.X - Page.M.Gap; x < v.X + v.W / 2; x++)
                if (image.GetPixel(x, y).Luminance > 0.35f) (left, top) = (Math.Min(left, x), Math.Min(top, y));
        return new(left, top);
    }

    /// <summary>The first tap into a letter puts the caret under the finger, as one into the field itself does: the answer to a letter
    /// starts over its quote.</summary>
    async Task CaretWhereTapped()
    {
        string before = Page.Text.Content;
        var v = Page.TextBoxOf(MailField.Content);
        await Seconds(0.4);
        var drawn = await FirstInk();
        var at = GetWindow().GetFinalTransform().AffineInverse() * new Vector2(v.X + 1, v.Y + 1.5f * Page.LinePitch);
        await Move(at);
        Button(at, true); await Frames(3); Button(at, false); await Frames(3);
        Check(Page.Text.Focused == MailField.Content, "a tap into the letter gives it the keys");
        var written = await FirstInk();
        Check((drawn - written).Abs() is { X: <= 1, Y: <= 1 }, $"the letter stays where it was when it gets the keys: {drawn}, {written}");
        Type("X"); await Frames(3);
        int second = before.IndexOfAny(new[] { '\r', '\n' }) + 1;
        Check(Page.Text.Content == before.Insert(second, "X"), $"typed where the letter was tapped: '{Page.Text.Content[..Math.Min(80, Page.Text.Content.Length)]}'");
        // the caret stands behind the letter typed, in the line it was typed in
        var field = Send.Host.Player.Focus as Ms2.Avm2.Flash.AsTextField;
        var text = new Rect2((float)field.Box.X + 2, (float)field.Box.Y + 2, (float)field.Box.W - 4, (float)field.Box.H - 4);
        var (row, x) = TextCaret.MeasuredCursor(field, field.caretIndex, text, null);
        double wide = Ms2.Avm2.Flash.TextMeasure.Width(field.FontClass, field.FontSize, "X");
        Check(row == 1 && Math.Abs(x - text.Position.X - wide) < 1, $"the caret is in line {row} at {x - text.Position.X:0.#}, the letter is {wide:0.#} wide");
        await Shot("write-tapped");
        field.setSelection(second - 9, second + 8);
        await Frames(3);
        await Shot("write-selected");
        Page.Text.Content = before;
        Page.Text.Focus(MailField.Receiver, false);
        await Frames(3);
    }

    /// <summary>Presses a part of a window where it stands on the screen.</summary>
    async Task Tap(PhoneWindow window, PhoneArea area, string name, double hold = 0)
    {
        window.Settle();
        if (area.Find(name) is not { } p) { Check(false, name + " is not there"); return; }
        bool swipes = !area.Parts.Contains(p);
        if (swipes && (p.Box.Bottom > area.List.Scroll.Offset + area.List.View.H || p.Box.Y < area.List.Scroll.Offset))
        {
            area.List.Scroll.Jump(Math.Min(area.List.Scroll.Max, p.Box.Y));
            window.Mark(area); window.Settle();
            p = area.Find(name);
        }
        var b = swipes ? p.Box.Moved(area.List.View.X, area.List.View.Y - area.List.Scroll.Offset) : p.Box;
        var at = GetWindow().GetFinalTransform().AffineInverse() * new Vector2(b.X + b.W / 2f, b.Y + b.H / 2f);
        await Move(at);
        Button(at, true);
        if (hold > 0) for (var held = System.Diagnostics.Stopwatch.StartNew(); held.Elapsed.TotalSeconds < hold;) await Frames(1); else await Frames(2);     // a hold is measured in real time
        Button(at, false); await Frames(2);
    }

    async Task Look(string name, PhoneWindow window, PhoneSet set, params string[] except)
    {
        await Move(GetViewport().GetVisibleRect().End - Vector2.One);       // the pointer hangs down to the right: nothing of it is in the picture
        await Seconds(0.15);
        for (int i = 0; i < 300 && window.Counting && window.Note.Hidden; i++) await Frames(1);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = GetViewport().GetTexture().GetImage();
        if (shotDir != null) image.SavePng(Path.Combine(shotDir, $"{++shot:00}-{name}.png"));
        var c = PhoneMeasure.Of(window, set.Ink, set.Art, image);
        GD.Print($"phone mail {name}: {c.Buttons} buttons, {c.Texts} texts, {c.Pictures} pictures, {c.Rows} rows, {c.Faults.Count} faults");
        // a note lies over the lists for its three seconds
        foreach (var f in c.Faults.Where(f => !except.Any(f.Contains) && (window.Note.Hidden || !f.Contains("something of it shows")))) Check(false, $"{name}: {f}");
    }
    Task Look(string name) => Look(name, Win, BoxCanvas.Set);
    Task LookPage(string name, params string[] except) => Look(name, Page, PageCanvas.Set, except);

    void Sent(string what, params string[] wanted)
    {
        Check(sent.SequenceEqual(wanted), $"{what}: sent [{string.Join("; ", sent)}], not [{string.Join("; ", wanted)}]");
        sent.Clear();
    }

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
        GD.Print("phone mail: " + (fails.Count == 0 ? "OK" : $"FAIL {fails.Count}"));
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
            await Letters();
            await Writing();
        }
        finally { (Settings.OriginalInventory, Settings.TouchWindows, TouchDisplay.TestKeyboard) = (original, touch, 0); }
    }

    static string Told(object p) => p switch
    {
        MailListRequest r => r.GetType().Name,
        _ => p.GetType().Name + "(" + string.Join(",", p.GetType().GetProperties().Where(f => f.CanRead && f.Name != "EqualityContract")
            .Select(f => f.GetValue(p) is System.Collections.IEnumerable and not string and var l ? string.Join("+", ((System.Collections.IEnumerable)l).Cast<object>()) : f.GetValue(p))) + ")",
    };

    async Task Open(int more)
    {
        if (Mail is { IsClosed: false }) { Mail.Close(); await Seconds(0.6); }
        book = new MailBook((MailTexts)Call("MailTexts"));
        if (more >= 0) foreach (var m in MailFixture.Letters(more)) book.AddIfNew(m);
        typeof(HudScene).GetField("offlineMails", BindingFlags.Static | BindingFlags.NonPublic)!.SetValue(null, book);
        ulong t = Time.GetTicksUsec();
        Call("OpenMail");
        GD.Print($"phone mail: open call {(Time.GetTicksUsec() - t) / 1000.0:F2} ms");
        Mail.Send = p => sent.Add(Told(p));
        Mail.HasMerat = _ => true;
        Mail.ShowBox = d => box = d;
        book.Apply(new MailMessage.EndList(), true, MailFixture.Now);
        await Seconds(0.8);
        sent.Clear();
    }

    async Task Letters()
    {
        await Open(-1);
        Check(Win != null, "the phone's window opens");
        AllPictures(BoxCanvas.Set.Art);
        await Look("no-letters");
        await Open(20);
        Check(Win.Mail.Rows.Count == MailWindowState.PageRows, $"a page has {Win.Mail.Rows.Count} letters");
        await Look("letters");
        var list = Win.List;
        async Task Each(int pages)
        {
            for (int page = 0; page < pages; page++)
            {
                foreach (long id in Win.Mail.Rows.Select(r => r.Id).ToArray())
                {
                    if (id is >= 40 and < 100 or >= 140) continue;      // plain ones
                    await Tap(Win, list, "letter " + id);
                    Check(Win.Mail.OpenId == id, $"letter {id} opens by a tap");
                    await Look("letter-" + id);
                    var scroll = Win.LetterArea.List.Scroll;
                    if (scroll.Max > 0) { scroll.Jump(scroll.Max); Win.Mark(Win.LetterArea); await Look($"letter-{id}-end"); }
                }
                if (!Win.Mail.CanGoOn) break;
                await Seconds(0.4);
                await Tap(Win, list, "page on");
                await Seconds(0.2);
                Check(Win.Mail.OpenId == 0, "turning the page closes the letter");
            }
        }
        await Each(3);
        await Tap(Win, list, "tab " + MailWindowState.PlayerTab);
        Check(Win.Mail.Tab == MailWindowState.PlayerTab, "the players' tab opens by a tap");
        await Look("players");
        await Each(1);

        // an item's details, closed by the way back
        await Tap(Win, list, "tab 0");
        await Seconds(0.4);
        while (Win.Mail.IndexOf(1) < 0 && Win.Mail.CanGoOn) { await Tap(Win, list, "page on"); await Seconds(0.5); }
        while (Win.Mail.IndexOf(1) < 0 && Win.Mail.CanGoBack) { await Tap(Win, list, "page back"); await Seconds(0.5); }
        await Tap(Win, list, "letter 1");
        await Tap(Win, Win.LetterArea, "item 1");
        Check(Win.PopupName == "item", "a tap on an item shows its details");
        await Look("item");
        BackKey(); await Frames(3);
        Check(Win is { PopupName: null or "" } && Mail is { IsClosed: false }, "the way back closes the details, not the mailbox");

        // the large button: one request, a second tap waits for the answer
        sent.Clear();
        var clock = Mail.Milliseconds;
        long taken = clock();
        Mail.Milliseconds = () => taken;      // a slow machine takes longer for the picture between the taps than the window waits for an answer
        await Tap(Win, Win.LetterArea, "act");
        Check(Win.Mail.Waiting, "the buttons wait while the answer is out");
        await Look("waiting");
        await Seconds(0.5);
        await Tap(Win, Win.LetterArea, "act");
        Check(sent.Count == 1, $"two taps on take send one request, not {sent.Count}: {string.Join("; ", sent)}");
        Check(Win.Mail.Letter.Holds && Win.Mail.Letter.Slots == 5, "nothing is shown as taken before the answer");
        sent.Clear();
        book.Apply(new MailMessage.CollectedAll(1, MailFixture.Now), true, MailFixture.Now);
        await Seconds(0.4);
        Check(!Win.Mail.Letter.Holds && !Win.Mail.Waiting, "the answer empties the letter");
        Mail.Milliseconds = clock;
        await Look("taken");
        await Tap(Win, Win.LetterArea, "act");
        await Look("nothing-inside-says-why");
        Check(sent.Count == 0, "an empty letter asks for nothing");

        // ticks and their buttons
        await Tap(Win, list, "read ticked");
        Check(sent.Count == 0, "no ticks, no request");
        await Tap(Win, list, "tick all");
        await Look("ticked");
        await Tap(Win, list, "delete ticked");
        await Frames(3);
        GD.Print($"phone mail: delete ticked: box {box?.Type} \"{box?.Msg}\", sent {string.Join("; ", sent)}");
        box = null; sent.Clear();

        // the menu of a player who wrote
        await Seconds(5.5);
        await Tap(Win, list, "tab " + MailWindowState.PlayerTab);
        await Seconds(0.4);
        var menus = new List<string>();
        Mail.SenderMenuRequested += (who, x, y) => menus.Add($"{who} {x:F0},{y:F0}");
        foreach (var (what, area, part, hold) in new[] { ("a held letter", list, "letter 101", 0.9), ("the button beside the sender", Win.LetterArea, "sender", 0) })
        {
            menus.Clear();
            await Tap(Win, area, part, hold);
            await Seconds(0.3);
            bool open = Field<PopupMenuController>("popupMenu") is { IsClosed: false };
            Check(open && menus.Count == 1, $"{what} opens the sender's menu once: {(open ? "open" : "closed")}, asked for [{string.Join("; ", menus)}]");
            await Shot("sender-menu");
            if (open) { BackKey(); await Seconds(0.5); }
            Check(Mail is { IsClosed: false } && Field<PopupMenuController>("popupMenu") is null or { IsClosed: true }, "the way back closes the menu, not the mailbox");
        }

        int marked = 0;
        await Seconds(4);
        for (int i = 0; i < 60; i++) { await Frames(1); if (Win.Dirty || Win.Counting) marked++; }
        Check(marked == 0, $"{marked} of 60 frames draw though nothing changes");
        AllPictures(BoxCanvas.Set.Art);      // the letters' too, before other edges have others made
        await Edges();
    }

    async Task Shot(string name)
    {
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = GetViewport().GetTexture().GetImage();
        if (shotDir != null) image.SavePng(Path.Combine(shotDir, $"{++shot:00}-{name}.png"));
    }

    /// <summary>The way back of a phone.</summary>
    void BackKey() => GetTree().Root.PropagateNotification((int)NotificationWMGoBackRequest);

    /// <summary>A screen that gets other safe edges with the same size: the open windows are laid out for them, with what they show.</summary>
    async Task Edges()
    {
        var (open, edges) = (Win, TouchDisplay.TestSafe);
        var shown = (Win.Mail.Tab, Win.Mail.PageNumber, Win.Mail.OpenId);
        TouchDisplay.TestSafe = OtherEdges(edges);
        await Seconds(1.2);
        Check(Win != null && Win != open, "other safe edges lay the open mailbox out again");
        var now = (Win.Mail.Tab, Win.Mail.PageNumber, Win.Mail.OpenId);
        Check(now == shown, $"the mailbox keeps its tab, page and letter: {shown} before, {now} after");
        await Look("other-edges");
        TouchDisplay.TestSafe = edges;
        await Seconds(1.2);
    }

    /// <summary>The data has every picture the window asked for, and each was made before the window opened, none while it was drawn.</summary>
    void AllPictures(PhoneArt art)
    {
        foreach (var name in art.Missing) Check(false, "no picture for " + name);
        foreach (var name in art.Late) if (PhoneArt.Owns(name)) Check(false, $"the picture {name} is made while the window is drawn");
    }

    /// <summary>Both sides keep the room of the larger one, so that is the one that grows.</summary>
    static Vector4 OtherEdges(Vector4 e) => e.X >= e.Z ? e with { X = e.X + (e.X > 0 ? 12 : 48) } : e with { Z = e.Z + 12 };

    void Type(string text)
    {
        foreach (char c in text)
            foreach (bool down in new[] { true, false })
                Input.ParseInputEvent(new InputEventKey { Keycode = (Key)char.ToUpperInvariant(c), PhysicalKeycode = (Key)char.ToUpperInvariant(c), Unicode = down ? c : 0, Pressed = down });
    }

    async Task Writing()
    {
        await Tap(Win, Win.Bar, "write");
        await Seconds(0.8);
        Check(Page != null, "the page to write a letter opens");
        AllPictures(PageCanvas.Set.Art);
        Send.Send = p => sent.Add(Told(p));
        Send.Names = () => new[] { "Marla", "Marvin", "Mapler", "WWWWWWWWWWWW", "Mary", "Mask", "Other" };
        await Seconds(0.4);
        await LookPage("write-empty");
        await Tap(Page, Page.Page, "receiver");
        TouchDisplay.TestKeyboard = Wanted.Y * 0.48f;
        await Frames(3);
        Type("Ma"); await Seconds(0.3);
        Check(Page.Text.Receiver == "Ma" && Page.Text.NamesOpen, $"'{Page.Text.Receiver}' typed as the receiver opens the names");
        await LookPage("write-names", "names / area", "page / hint");      // the names lie over the letter, as a popup does
        // one step for each press: the keyboard, then the names
        BackKey(); await Frames(3);
        if (Page is { Text.NamesOpen: true }) { BackKey(); await Frames(3); }
        Check(Page is { Text.NamesOpen: false } && Send is { IsClosed: false }, "the way back closes the names first, not the page");
        await Tap(Page, Page.Page, "receiver");
        Type("r"); await Seconds(0.3);
        await Seconds(0.4);
        await Tap(Page, Page.NameArea, Page.NameArea.Parts.Concat(Page.NameArea.List.Parts).First(p => p.Name.StartsWith("name ")).Name);
        await Frames(3);
        Check(Page.Text.Receiver == "Marla" && !Page.Text.NamesOpen, $"a tap on a name takes it: '{Page.Text.Receiver}'");
        await Tap(Page, Page.Page, "title"); Type("Hello"); await Frames(3);
        await LookPage("write-title");
        await Tap(Page, Page.Page, "content"); Type("See you in Tria"); await Frames(3);
        Check(Page.Text.Content == "See you in Tria", $"the letter is '{Page.Text.Content}'");
        await LookPage("write-letter", "title bar / ");       // the title's field, over which the button to send stands, is away while the letter is typed
        int bottom = Page.BoxOf(MailField.Content).Bottom;
        Check(bottom <= Wanted.Y - (int)TouchDisplay.TestKeyboard, $"the letter ends at {bottom}, under the keyboard");
        sent.Clear();
        await Tap(Page, Page.Bar, "send");
        await Frames(3);
        Check(sent.Count == 1, $"send sends one letter, not {sent.Count}");
        await Seconds(0.5);
        await Tap(Page, Page.Bar, "send");
        Check(sent.Count == 1, "a second tap waits for the answer");
        GD.Print("phone mail: " + string.Join("; ", sent));
        sent.Clear();
        TouchDisplay.TestKeyboard = 0;
        await Seconds(3.4);
        await LookPage("write-waiting");
        Page.Text.SetTexts("WWWWWWWWWWWW", new string('W', 25), string.Concat(Enumerable.Repeat("<font color=\"#808080\">A line of the letter before.</font><br>", 20)) + "The end.");
        await Frames(3);
        await Seconds(0.3);
        await LookPage("write-long");
        await CaretWhereTapped();
        AllPictures(PageCanvas.Set.Art);
        var typed = Send.Typed;
        var open = Page;
        var edges = TouchDisplay.TestSafe;
        TouchDisplay.TestSafe = OtherEdges(edges);
        await Seconds(1.2);
        Check(Page != null && Page != open && Send.Typed.Receiver == typed.Receiver && Send.Typed.Title == typed.Title, "other safe edges keep what was written");
        TouchDisplay.TestSafe = edges;
        await Seconds(1.2);
        await Tap(Page, Page.Bar, "close");
        await Seconds(0.8);
        Check(PageMovie == null, "the close button closes the page");
        await Tap(Win, Win.Bar, "close");
        await Seconds(0.8);
        Check(BoxMovie == null, "the close button closes the mailbox");
    }
}

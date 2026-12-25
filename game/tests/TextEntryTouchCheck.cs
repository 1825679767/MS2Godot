using System;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Godot;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2.Ui.Touch;
using Ms2Godot.Ui;
using Ms2Godot.Ui.Launch;
using Kind = Godot.DisplayServer.VirtualKeyboardType;

namespace Ms2Godot.Tests;

/// <summary>
/// Check (res://tests/text_entry_touch.tscn, game data) of the phone's keyboard: scripted fingers through Godot's own touch events tap a
/// text field of every kind, and a stand-in for the system's keyboard (<see cref="SystemKeyboard.Test"/>, 45 % of the screen's height)
/// notes what it is asked for. The login's id and password, a Godot line, a hidden line and a number box, then in the offline field a
/// message box for a name and one for a number, the shop's search field and the name in one of our small windows. For each: a tap asks for the keyboard with the field's kind,
/// length limit and text length; the field and its whole height stand over the keyboard; typed keys arrive and ask for nothing; a tap on
/// the field whose keyboard the player closed asks again; a tap beside it puts the keyboard away and the picture back. Enter in the
/// password sends one login, in the id with no password yet it goes to the password. No drawn hand stands on the page at the start. A field that has the focus from the start is quiet until it is tapped, except in a message box and a chat;
/// Tab and Enter take the keyboard from field to field, Enter in a line that stays puts it away, a real keyboard at the device leaves
/// everything as it is, and no Godot control opens the keyboard itself. A steady frame with the keyboard up allocates nothing in the layer.
/// The dialog for a new server: quiet when it opens, the address has the keyboard for addresses, back takes one step at a time.
/// <c>--part login|field|server</c> runs one of them, <c>--part off</c> the field's half and the chat's line with the touch controls and the large
/// windows both turned off, which leaves a phone its keyboard; <c>--shot-dir DIR</c> (on a display) saves pictures. Needs <c>--options-file</c> after "--".
/// Quits 0 when all hold, 1 on a failure.
/// </summary>
public partial class TextEntryTouchCheck : Node
{
    public override void _Ready()
    {
        var args = OS.GetCmdlineUserArgs();
        string Arg(string name) => Array.IndexOf(args, name) is >= 0 and var i && i + 1 < args.Length ? args[i + 1] : null;
        if (Arg("--options-file") == null)
        {
            GD.Print("text entry touch: FAIL no --options-file after \"--\": the check would write the shared user option files");
            GetTree().Quit(2);
            return;
        }
        System.Environment.SetEnvironmentVariable("MS2_TOUCH_DPI", "226");       // 1280x720 on 6.5 inches
        TouchDisplay.TestDevice = true;
        GetTree().Root.Size = new Vector2I(1280, 720);
        SystemKeyboard.Test(this, 0.45f * 720);
        var packs = Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir);
        if (!packs.Exists("Xml", "table/loginbgbgm.xml")) Flow.GameFlow.SelectLoginBackdrop(packs, null, _ => 0);   // as LoginTypingCheck
        MessageBoxLayer.Ensure(this);
        TooltipLayer.Ensure(this);
        MouseCursorLayer.Ensure(this);
        var driver = new TextEntryTouchDriver { Part = Arg("--part"), ShotDir = Arg("--shot-dir") };
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, driver);
        if (driver.Part == "off") Settings.TouchMode = Settings.TouchWindows = Ms2.Formats.Options.TouchOptions.Mode.Off;
        if (driver.Part is not ("field" or "off" or "server")) GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, Flow.GameFlow.LoginScene);
    }
}

/// <summary>The check's steps; under the tree's root, so it outlives the scene changes.</summary>
public partial class TextEntryTouchDriver : Node
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    public string Part, ShotDir;
    int failures, fields;

    void Check(bool ok, string what) { if (ok) return; failures++; GD.Print("text entry touch: FAIL " + what); }
    async Task Frames(int n) { for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
    /// <summary>The last tap says nothing about the focus any more, on a slow computer too.</summary>
    async Task TapOver() { await Seconds(KeyboardAsk.PressMs / 1000.0 + 0.05); await Frames(KeyboardAsk.PressFrames + 1); }
    async Task Seconds(double s) { for (ulong end = Time.GetTicksMsec() + (ulong)(s * 1000); Time.GetTicksMsec() < end;) await Frames(1); }

    async Task<bool> Until(Func<bool> done, string what, double seconds = 120)
    {
        for (ulong end = Time.GetTicksMsec() + (ulong)(seconds * 1000); !done();)
        {
            if (Time.GetTicksMsec() > end) { Check(false, what + " did not come"); return false; }
            await Frames(1);
        }
        return true;
    }

    /// <summary>A place in the picture as it is drawn without a lift.</summary>
    async Task Tap(Vector2 at)
    {
        var p = GetViewport().GetFinalTransform() * at;
        Input.ParseInputEvent(new InputEventScreenTouch { Position = p, Pressed = true });
        ulong down = Time.GetTicksMsec();
        await Seconds(0.1);     // a movie takes the press at the mouse sample
        // the same on a slow computer, and no long press there
        for (int i = 0; i < 4 && Time.GetTicksMsec() - down < WindowFinger.LongMs * 0.7; i++) await Frames(1);
        Input.ParseInputEvent(new InputEventScreenTouch { Position = p, Pressed = false });
        await Seconds(0.15);
        await Frames(6);
    }

    static void Press(Key key, char ch)
    {
        Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Unicode = ch, Pressed = true });
        Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = false });
    }

    async Task TypeText(string text)
    {
        foreach (char ch in text) { Press(char.IsAsciiLetter(ch) ? (Key)char.ToUpperInvariant(ch) : (Key)ch, ch); await Frames(2); }
        await Frames(3);
    }

    void Shot(string name)
    {
        if (ShotDir == null || DisplayServer.GetName() == "headless") return;
        DirAccess.MakeDirRecursiveAbsolute(ShotDir);
        GetViewport().GetTexture().GetImage().SavePng(System.IO.Path.Combine(ShotDir, name + ".png"));
    }

    static bool KeyboardUp => SystemKeyboard.Height > 0f;
    float KeyboardTop => GetViewport().GetVisibleRect().Size.Y - TouchDisplay.Keyboard(GetViewport());
    float Lifted => -GetTree().Root.GlobalCanvasTransform.Origin.Y;
    static AsTextField FieldOf(Ms2.Ui.UiHost h, AsObject of, string name) => h.Get(of, name) is { } input && h.Get(input, "textField") is AsTextField tf ? tf : null;

    /// <summary>One field through all of it. <paramref name="rect"/> is its place without a lift, <paramref name="text"/> what it holds;
    /// <paramref name="beside"/> a place that belongs to no field.</summary>
    async Task Field(string name, Func<Rect2> rect, Func<string> text, Kind kind, int max, string typed, Vector2? beside)
    {
        fields++;
        int failed = failures;
        var calls = SystemKeyboard.Calls;
        int n = calls.Count;
        await Tap(rect().GetCenter());
        Check(calls.Count > n && calls[^1].Show && KeyboardUp, $"{name}: a tap asked for no keyboard ({calls.Count - n} calls, the keyboard is {(KeyboardUp ? "up" : "down")})");
        if (calls.Count > n && calls[^1] is { Show: true } c)
        {
            Check(c.Kind == kind, $"{name}: the keyboard is {c.Kind}, not {kind}");
            Check(c.MaxLength == max, $"{name}: the keyboard takes {c.MaxLength} characters, the field {max}");
            Check(c.TextLength == text().Length, $"{name}: the keyboard has {c.TextLength} characters, the field {text().Length}");
        }
        await Seconds(0.2);
        var r = rect();
        // of a letter, taller than the room above the keyboard, the first lines are there
        Check((r.End.Y - Lifted <= KeyboardTop || r.Size.Y > KeyboardTop && r.Position.Y - Lifted <= KeyboardTop / 4) && r.Position.Y - Lifted >= 0, $"{name}: at {r.Position.Y}..{r.End.Y}, up by {Lifted}, the keyboard begins at {KeyboardTop}");
        n = calls.Count;
        int length = text().Length;
        await TypeText(typed);
        Check(text().Length == length + typed.Length, $"{name}: {typed.Length} keys made {text().Length - length} characters");
        Check(calls.Count == n, $"{name}: typing asked for the keyboard {calls.Count - n} times");
        Shot(name.Replace(' ', '_'));
        FrontEndPadLayer.Instance._Process(0.016);
        long bytes = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100; i++) FrontEndPadLayer.Instance._Process(0.016);
        bytes = GC.GetAllocatedBytesForCurrentThread() - bytes;
        Check(bytes == 0, $"{name}: 100 steady frames with the keyboard up allocate {bytes} B");
        SystemKeyboard.CloseByPlayer();
        await Frames(3);        // sooner than a large window takes the closed keyboard as the end of the entry
        Check(Lifted == 0, $"{name}: the picture stays up by {Lifted} without the keyboard");
        n = calls.Count;
        await Tap(rect().GetCenter());
        Check(calls.Count > n && calls[^1].Show && KeyboardUp, $"{name}: a tap did not open the closed keyboard again ({string.Join(", ", calls.Skip(n).Select(k => k.Show ? "open" : "close"))}; the focus is on {GetViewport().GuiGetFocusOwner()?.GetPath()})");
        if (calls.Count > n) Check(calls[^1].TextLength == text().Length, $"{name}: opened again it has {calls[^1].TextLength} characters, the field {text().Length}");
        if (beside is { } at)
        {
            await Seconds(0.2);
            await Tap(at + new Vector2(0, Lifted));
            Check(!KeyboardUp && Lifted == 0, $"{name}: a tap beside it left the keyboard {(KeyboardUp ? "up" : "down")}, the picture up by {Lifted}; the movies' focus is on {As3View.FocusedInputField(out _)?.InstanceName ?? "nothing"}");
        }
        GD.Print($"text entry touch: {name}: {(failures == failed ? "ok" : "FAIL")}");
    }

    /// <summary>The view that draws the field: the one whose stage it is on.</summary>
    static Func<Rect2> Place(AsTextField tf)
    {
        AsDisplayObject top = tf;
        while (top.Parent != null) top = top.Parent;
        var views = (System.Collections.Generic.HashSet<As3View>)typeof(As3View).GetField("inTree", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null);
        var view = views.First(v => v.Player != null && ReferenceEquals(v.Player.Stage, top));
        return () => view.FieldScreenRect(tf);
    }

    public override async void _Ready()
    {
        try
        {
            if (Part is not ("field" or "off" or "server")) await Login();
            if (Part is null or "server") await Servers();
            if (Part is not ("login" or "server")) await InField();
        }
        catch (Exception e) { Check(false, e.ToString()); }
        Check(fields > 0, "no field was tapped");
        GD.Print($"text entry touch: {fields} fields, {failures} failures -> {(failures == 0 ? "ok" : "FAIL")}");
        GetTree().Quit(failures == 0 ? 0 : 1);
    }

    async Task Login()
    {
        LoginScene login = null;
        if (!await Until(() => (login = GetTree().CurrentScene as LoginScene)?.Controller?.Host?.Entity is { } e && login.Controller.Host.Get(e, "m_inputID") != null, "the login dialog")) return;
        await Seconds(1);
        var h = login.Controller.Host;
        AsTextField id = FieldOf(h, h.Entity, "m_inputID"), password = FieldOf(h, h.Entity, "m_inputPW");
        if (id == null || password == null) { Check(false, "the login dialog has no id or password field"); return; }
        int logins = 0;
        login.Controller.Connect += () => logins++;
        var corner = new Vector2(20, 60);
        int Max(AsTextField f) => f.maxChars > 0 ? f.maxChars : -1;
        Quiet("the login page", 0);
        await Until(() => MouseCursorLayer.Cursor != null, "the cursor's clip", 30);
        Check(MouseCursorLayer.Instance.Movie is { Visible: false }, "the drawn hand stands on the page before a finger or a mouse was used");
        Check(ReferenceEquals(id.stage?.focus, id) || ReferenceEquals(password.stage?.focus, password), "the login page gave no field the focus");
        // the field with the focus and no keyboard, tapped: by the page, and by Tab. The keyboard moves the picture, and may not before the
        // movie has the press
        var first = ReferenceEquals(id.stage?.focus, id) ? id : password;
        for (int i = 0; i < 2; i++)
        {
            await Tap(Place(first)().GetCenter());
            await Seconds(0.3);
            Check(KeyboardUp && ReferenceEquals(first.stage?.focus, first), $"a tap on the field that had the focus {(i == 0 ? "from the page" : "from Tab")}: the keyboard is {(KeyboardUp ? "up" : "down")}, the focus {(ReferenceEquals(first.stage?.focus, first) ? "there" : "gone")}");
            await Tap(corner + new Vector2(0, Lifted));
            await Seconds(0.3);
            if (i > 0) break;
            first = null;
            Press(Key.Tab, '\t');
            await Until(() => (first = ReferenceEquals(id.stage?.focus, id) ? id : ReferenceEquals(password.stage?.focus, password) ? password : null) != null, "Tab: a field with the focus", 3);
            if (first == null) return;
            await Seconds(0.3);
            Check(!KeyboardUp, "Tab without a keyboard before opened one");
        }
        int before = SystemKeyboard.Calls.Count;
        SystemKeyboard.TestHardwareKeyboard = true;
        await Tap(Place(password)().GetCenter());
        await TypeText("ab");
        Quiet("a tap with a real keyboard", before);
        Check(password.text.Length == 2, $"2 keys of a real keyboard made {password.text.Length} characters");
        for (int i = 0; i < 2; i++) { Press(Key.Backspace, '\0'); await Frames(3); }
        await Tap(corner);
        SystemKeyboard.TestHardwareKeyboard = false;
        await Field("login id", Place(id), () => id.text, Kind.Default, Max(id), "abc12", null);
        await Field("login password", Place(password), () => password.text, Kind.Password, Max(password), "secret", corner);
        // a tap on a field at any time after the last field's keyboard went
        for (int wait = 0; wait <= 160; wait += 20)
        {
            await Tap(Place(password)().GetCenter());
            await Seconds(0.1);
            await Tap(corner + new Vector2(0, Lifted));
            await Seconds(wait / 1000.0);
            await Tap(Place(id)().GetCenter());
            await Seconds(0.2);
            Check(KeyboardUp && ReferenceEquals(id.stage?.focus, id), $"the id, tapped {wait} ms after the password's keyboard went, has {(KeyboardUp ? "a" : "no")} keyboard");
        }
        // a phone's keyboard is slow: one that is sent away between two fields is not back in time and counts as closed by the player
        SystemKeyboard.TestSlow = (100, 700);
        foreach (var (to, how, act) in new (AsTextField, string, Func<Task>)[] {
            (password, "a tap", () => Tap(Place(password)().GetCenter())), (id, "a tap", () => Tap(Place(id)().GetCenter())), (password, "Tab", () => { Press(Key.Tab, '\t'); return Task.CompletedTask; }),
            (id, "a tap held until the window moved", () => HeldTap(id)), (password, "a tap held until the window moved", () => HeldTap(password)) })
        {
            int asked = SystemKeyboard.Calls.Count;
            await act();
            await Seconds(1.5);
            Check(KeyboardUp && ReferenceEquals(to.stage?.focus, to), $"a slow keyboard: {how} on the way to the {(to == id ? "id" : "password")} left {(KeyboardUp ? "a" : "no")} keyboard, the focus is {(ReferenceEquals(to.stage?.focus, to) ? "there" : "not there")}");
            Check(SystemKeyboard.Calls.Skip(asked).All(c => c.Show), $"a slow keyboard: {how} from one field to the next sent it away");
        }
        SystemKeyboard.TestSlow = default;

        // the finger goes up in the frame after the field got the focus and the window went to its height
        async Task HeldTap(AsTextField to)
        {
            float was = PhoneWindows.LiftNow;
            var at = GetViewport().GetFinalTransform() * Place(to)().GetCenter();
            Input.ParseInputEvent(new InputEventScreenTouch { Position = at, Pressed = true });
            await Until(() => ReferenceEquals(to.stage?.focus, to) && PhoneWindows.LiftNow != was, "the window at the next field's height with the finger still down", 1);
            Input.ParseInputEvent(new InputEventScreenTouch { Position = at, Pressed = false });
            Input.FlushBufferedEvents();        // in this frame, before the keyboard's next field is looked at
        }

        // Enter in the id while the password is empty: on to the password, no login
        string word = password.text;
        await Tap(Place(password)().GetCenter());
        Press(Key.End, '\0');
        for (int i = 0; i < word.Length; i++) { Press(Key.Backspace, '\0'); await Frames(3); }
        Check(password.text.Length == 0, $"{password.text.Length} characters are left of the password");
        await Tap(Place(id)().GetCenter());
        await TapOver();
        Press(Key.Enter, '\r');
        await Until(() => ReferenceEquals(password.stage?.focus, password) && KeyboardUp && SystemKeyboard.Calls[^1] is { Show: true, Kind: Kind.Password }, "Enter in the id: the password with its keyboard", 3);
        await Frames(KeyboardAsk.EnterFrames + 6);
        Check(logins == 0 && KeyboardUp, $"Enter in the id with no password sent {logins} logins, the keyboard is {(KeyboardUp ? "up" : "down")}");
        await TypeText(word);
        // from field to field, as Tab goes
        await Tap(Place(id)().GetCenter());
        await TapOver();
        Press(Key.Tab, '\t');
        await Until(() => SystemKeyboard.Calls[^1] is { Show: true, Kind: Kind.Password } && KeyboardUp, "Tab from the id to the password: its keyboard", 3);   // the movie takes the key in its own frame
        Check(logins == 0, "a login was sent before Enter");
        Press(Key.Enter, '\r');
        await Frames(10);
        Check(logins == 1, $"Enter in the password sent {logins} logins");

        // Godot's own controls, at the screen's lower edge
        var box = new CanvasLayer { Layer = 100 };
        GetTree().Root.AddChild(box);
        var line = new LineEdit { Position = new Vector2(100, 660), Size = new Vector2(200, 40), MaxLength = 20 };
        var hidden = new LineEdit { Position = new Vector2(400, 660), Size = new Vector2(200, 40), Secret = true };
        var amount = new SpinBox { Position = new Vector2(700, 660), Size = new Vector2(200, 40), MinValue = 0, MaxValue = 1_000_000, Step = 1 };
        var shown = new LineEdit { Position = new Vector2(100, 600), Size = new Vector2(200, 40), Editable = false };
        foreach (var c in new Control[] { line, hidden, amount, shown }) box.AddChild(c);
        await Frames(2);
        await Field("Godot line", () => line.GetGlobalRect(), () => line.Text, Kind.Default, 20, "name", corner);
        await Field("Godot hidden line", () => hidden.GetGlobalRect(), () => hidden.Text, Kind.Password, -1, "word", corner);
        await Field("Godot number", () => amount.GetLineEdit().GetGlobalRect(), () => amount.GetLineEdit().Text, Kind.Number, -1, "12", corner);
        // focus from code, as a window gives it
        int n = SystemKeyboard.Calls.Count;
        line.GrabFocus();
        await Frames(20);
        Quiet("a line that got the focus from code", n);
        Check(!line.VirtualKeyboardEnabled && !hidden.VirtualKeyboardEnabled && !amount.GetLineEdit().VirtualKeyboardEnabled, "a Godot line opens the keyboard itself");
        await Tap(line.GetGlobalRect().GetCenter());
        Check(KeyboardUp, "a tap on the quiet line opened no keyboard");
        await TapOver();
        hidden.GrabFocus();
        await Frames(4);
        Check(KeyboardUp && SystemKeyboard.Calls[^1].Kind == Kind.Password, "the keyboard did not go along to the next line");
        Press(Key.Enter, '\r');
        await Frames(KeyboardAsk.EnterFrames + 6);
        Check(!KeyboardUp, "Enter left the keyboard up");
        await Tap(hidden.GetGlobalRect().GetCenter());
        Check(KeyboardUp, "a tap after Enter opened no keyboard");
        await Tap(corner + new Vector2(0, Lifted));
        n = SystemKeyboard.Calls.Count;
        await Tap(shown.GetGlobalRect().GetCenter());
        Check(!KeyboardUp && SystemKeyboard.Calls.Count == n, "a line that takes no text opened the keyboard");
        box.QueueFree();
        await Frames(2);
    }

    void Quiet(string what, int calls) => Check(!KeyboardUp && SystemKeyboard.Calls.Count == calls, $"{what}: {SystemKeyboard.Calls.Count - calls} calls, the keyboard is {(KeyboardUp ? "up" : "down")}");

    sealed class BoxListener : IMessageBoxListener
    {
        public bool OnMessageBox(MessageBoxController sender, int button, string tag) { MessageBoxQueue.Next(); return true; }
    }

    /// <summary>The page before the login on a phone. No server is saved, so none is asked.</summary>
    async Task Servers()
    {
        GetTree().ChangeSceneToFile("res://ui/launcher.tscn");
        LauncherScene page = null;
        if (!await Until(() => (page = GetTree().CurrentScene as LauncherScene) is { Page: ServerPhonePage, BackdropDone: true }, "the page before the login", 60)) return;
        await Seconds(0.5);
        var servers = page.Servers;
        Check(servers.Count == 0, "servers are saved: the check needs a data folder of its own");
        LineEdit Line(int n) => ((ServerPhonePage)page.Page).Fields.Edits[n];
        void Back() => GetTree().Root.PropagateNotification((int)NotificationWMGoBackRequest);
        int n = SystemKeyboard.Calls.Count;
        servers.AskAdd();
        await Seconds(0.5);
        Check(Line(0).HasFocus(), "the dialog gave its first field no focus");
        Quiet("the dialog for a new server", n);
        await Field("server name", () => Line(0).GetGlobalRect(), () => Line(0).Text, Kind.Default, Line(0).MaxLength, "abc", null);
        await TapOver();
        Press(Key.Enter, '\r');
        await Until(() => Line(1).HasFocus() && KeyboardUp && SystemKeyboard.Calls[^1] is { Show: true, Kind: Kind.Url }, "Enter in the name: the address with its keyboard", 3);
        await Frames(KeyboardAsk.EnterFrames + 6);
        Check(KeyboardUp && Line(1).HasFocus(), "the address lost the keyboard that came with Enter");
        await Field("server address", () => Line(1).GetGlobalRect(), () => Line(1).Text, Kind.Url, Line(1).MaxLength, "192.0", null);
        // a long press on the frame beside the line
        Line(1).ReleaseFocus();
        await Seconds(0.3);
        Check(!KeyboardUp && servers.Question == Ms2.Ui.Launch.ServerAsk.Add, "the keyboard of a left field stays");
        var r = Line(1).GetGlobalRect();
        var at = GetViewport().GetFinalTransform() * new Vector2(r.Position.X - 4, r.GetCenter().Y);
        Input.ParseInputEvent(new InputEventScreenTouch { Position = at, Pressed = true });
        await Seconds(0.4);
        Input.ParseInputEvent(new InputEventScreenTouch { Position = at, Pressed = false });
        await Seconds(0.3);
        Check(Line(1).HasFocus() && KeyboardUp, $"a long press on the frame of the address: focus {Line(1).HasFocus()}, the keyboard is {(KeyboardUp ? "up" : "down")}");
        Back();
        await Seconds(0.3);
        Check(!KeyboardUp && servers.Question == Ms2.Ui.Launch.ServerAsk.Add, $"back with the keyboard up: the keyboard is {(KeyboardUp ? "up" : "down")}, the dialog {servers.Question}");
        Back();
        await Seconds(0.3);
        Check(servers.Question == Ms2.Ui.Launch.ServerAsk.None, $"the second back left the dialog {servers.Question}");
        Back();
        await Seconds(0.3);
        Check(servers.Question == Ms2.Ui.Launch.ServerAsk.Quit, $"the third back asks nothing: {servers.Question}");
        Back();
        await Seconds(0.3);
        Check(servers.Question == Ms2.Ui.Launch.ServerAsk.None && IsInstanceValid(page) && page.IsInsideTree(), "the fourth back did not close the question");
    }

    async Task InField()
    {
        GetTree().ChangeSceneToFile("res://ui/hud.tscn");
        HudScene hud = null;
        if (!await Until(() => (hud = GetTree().CurrentScene as HudScene) != null && Ms2Godot.Field.LoadComplete, "the field", 300)) return;
        await Seconds(1);
        bool off = Part == "off";
        Check(!off || !hud.TouchPlays && !PhoneWindows.Active, "the touch controls or the large windows are on");
        if (off)
        {
            var chat = ((System.Collections.IList)typeof(HudScene).GetField("messengers", Private)!.GetValue(hud))![0] is System.Runtime.CompilerServices.ITuple t ? (MovieDialog)t[0] : null;
            if (chat == null || ChatField.Of(chat) is not { } line) { Check(false, "no chat line"); return; }
            await Field("chat line", Place(line), () => line.text, Kind.Default, line.maxChars > 0 ? line.maxChars : -1, "abc", new Vector2(640, 200));
        }
        foreach (bool original in new[] { false, true })
        {
            Settings.OriginalInventory = original;
            await Boxes(original);
        }
        Settings.OriginalInventory = false;
        typeof(HudScene).GetMethod("OpenShop", Private, System.Type.EmptyTypes)!.Invoke(hud, null);
        var shop = (MovieDialog)typeof(HudScene).GetField("shopMovie", Private)!.GetValue(hud);
        await Seconds(1.5);
        // the phone's page shows the field once it is tapped
        var search = Inputs((AsDisplayObject)shop.Host.Entity, true).FirstOrDefault();
        if (search == null) { Check(false, "the shop has no search field"); return; }
        await Field("shop search", Place(search), () => search.text, Kind.Default, 15, "abc", new Vector2(4, 360));

        // one of our small windows: it goes up by itself, the picture stays
        var own = SettingsProfilesWindow.Open();
        if (!await Until(() => own.Shown && own.Field.Visible, "the small window", 10)) return;
        await Seconds(0.5);
        await Field("small window's name", () => own.Field.GetGlobalRect(), () => own.Field.Text, Kind.Default, own.View.FieldLength, "set", new Vector2(4, 360));
        await Tap(own.Field.GetGlobalRect().GetCenter());
        await Seconds(0.2);
        Check(KeyboardUp && Lifted == 0, $"the picture went up by {Lifted} behind a window that goes up itself");
        own.Close();
        await Seconds(0.5);
        Check(!KeyboardUp, "the closed small window left the keyboard up");
        await TapOver();        // a field that opens under it would have the keyboard

        // a letter: Enter is a line break of its text, though the window has the key first
        typeof(HudScene).GetMethod("OpenMailSend", Private)!.Invoke(hud, new object[] { null });
        var mail = (MovieDialog)typeof(HudScene).GetField("mailSendMovie", Private)!.GetValue(hud);
        await Seconds(1.5);
        Check(!KeyboardUp, "the letter's window opened the keyboard by itself");
        // the phone's page shows the field once it is tapped
        var letter = Inputs((AsDisplayObject)mail.Host.Entity, true).FirstOrDefault(f => f.multiline);
        if (letter == null) { Check(false, "the letter has no text field"); return; }
        await Field("letter", Place(letter), () => letter.text, Kind.Multiline, 1000, "abc", null);
        int before = letter.text.Length;
        Press(Key.Enter, '\0');
        await Seconds(0.5);
        Check(letter.text.Length == before + 1 && letter.text[^1] == '\r', $"Enter in the letter made {letter.text.Length - before} characters");
        Check(KeyboardUp, "Enter in the letter closed the keyboard");
    }

    /// <summary>Every kind of text a message box asks for, in the boxes the engine draws or in the original's.</summary>
    async Task Boxes(bool original)
    {
        foreach (var (what, mode, max, kind, typed) in new[] { ("box for a name", 0, 16, Kind.Default, "imk"), ("box for a number", 1, 5, Kind.Number, "123"),
            ("box for a password", 5, 6, Kind.Number, "1234"), ("box for the house's password", 2, 6, Kind.Number, "1234") })
        {
            string name = original ? what + " in the original's window" : what;
            var box = MessageBoxQueue.Create(5, "text", new BoxListener(), "t");
            box.SetInput(mode, "", max, 0, 0);
            box.InputDigits = mode == 2;
            MessageBoxQueue.Show(box);
            AsTextField tf = null;
            if (!await Until(() => MessageBoxLayer.Instance?.Shown == true && (tf = BoxEntry.Find(out _)) != null, name)) return;
            Check(MessageBoxLayer.Instance.Controller.DrawnNative != original, $"{name}: the other window draws it");
            await Seconds(1);
            GD.Print($"text entry touch: {name}: allowed '{tf.restrict}'");
            await Until(() => KeyboardUp, $"{name}: the keyboard before a tap", 10);
            await Field(name, Place(tf), () => tf.text, kind, max, typed, null);
            if (mode == 0) await BoxAgain(name, Place(tf));
            await Interrupted(name, tf);
            Press(Key.Enter, '\r');
            await Seconds(0.5);
            Check(MessageBoxLayer.Instance?.Shown != true, $"{name}: Enter left the box open");
            Check(!KeyboardUp && Lifted == 0, $"{name}: the closed box left the keyboard {(KeyboardUp ? "up" : "down")}, the picture up by {Lifted}");
        }
        if (original) return;
        // its buttons are enough on a phone: the keyboard waits for a tap on the number
        var item = new MessageBoxItem { Item = Ms2.Ui.Items.Item.Create(MessageBoxLayer.NativeLayer.Host.Model.Tables.Items, 20000024, 1), Count = 3, Max = 1234, Price = 1200, UnitCount = 1 };
        var many = MessageBoxQueue.Create(0x29, "text", new BoxListener(), "t");
        many.SetItem(item);
        MessageBoxQueue.Show(many);
        AsTextField amount = null;
        if (!await Until(() => MessageBoxLayer.Instance?.Shown == true && (amount = BoxEntry.Find(out _)) != null, "box for a quantity")) return;
        await Seconds(1);
        if (PhoneWindows.Active) Check(!KeyboardUp, "box for a quantity: the keyboard came before a tap");
        await Tap(Place(amount)().GetCenter());
        await Seconds(0.2);
        Check(KeyboardUp && SystemKeyboard.Calls[^1].Kind == Kind.Number, $"box for a quantity: a tap on its number opened {(KeyboardUp ? SystemKeyboard.Calls[^1].Kind : "nothing")}");
        Shot("box_for_a_quantity");
        MessageBoxQueue.Withdraw(many);
        await Seconds(0.5);
        Check(!KeyboardUp && Lifted == 0, "box for a quantity: closed, it left the keyboard up");
    }

    /// <summary>Another box takes the place of this one and goes: the keyboard goes and comes with the box, with what was typed.</summary>
    async Task Interrupted(string name, AsTextField tf)
    {
        string typed = tf.text;
        var other = MessageBoxQueue.Create(1, "text", new BoxListener(), "other");
        MessageBoxQueue.Show(other);
        await Seconds(0.5);
        Check(!KeyboardUp && Lifted == 0, $"{name}: another box over it left the keyboard {(KeyboardUp ? "up" : "down")}, the picture up by {Lifted}");
        MessageBoxQueue.Withdraw(other);
        await Seconds(0.8);
        int now = BoxEntry.Find(out _)?.text.Length ?? -1;
        Check(now == typed.Length, $"{name}: back again it has {now} characters, not {typed.Length}");
        Check(KeyboardUp && SystemKeyboard.Calls[^1].TextLength == typed.Length, $"{name}: back again the keyboard is {(KeyboardUp ? "up" : "down")} with {SystemKeyboard.Calls[^1].TextLength} characters, not {typed.Length}");
    }

    /// <summary>The player closes the keyboard of a box and taps its field again: before, while and after the field loses the focus with it.
    /// Then the same after a real keyboard was there.</summary>
    async Task BoxAgain(string name, Func<Rect2> place)
    {
        for (int wait = 0; wait <= 440; wait += 40)
        {
            SystemKeyboard.CloseByPlayer();
            await Seconds(wait / 1000.0);
            await Tap(place().GetCenter());
            await Seconds(0.2);
            Check(KeyboardUp, $"{name}: a tap {wait} ms after the keyboard was closed opened none");
        }
        SystemKeyboard.CloseByPlayer();
        await Seconds(0.6);
        SystemKeyboard.TestHardwareKeyboard = true;
        await Tap(place().GetCenter());
        Check(!KeyboardUp, $"{name}: a keyboard beside a real one");
        SystemKeyboard.TestHardwareKeyboard = false;
        await Tap(place().GetCenter());
        await Seconds(0.2);
        Check(KeyboardUp, $"{name}: a tap opened no keyboard once the real one was gone");
    }

    static System.Collections.Generic.IEnumerable<AsTextField> Inputs(AsDisplayObject o, bool hidden = false)
    {
        if (!o.IsVisible && !hidden) yield break;
        if (o is AsTextField { type: "input" } tf) yield return tf;
        if (o is AsContainer c) foreach (var k in c.Children.ToList()) foreach (var f in Inputs(k, hidden)) yield return f;
    }
}

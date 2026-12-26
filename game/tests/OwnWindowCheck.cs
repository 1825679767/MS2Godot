using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Ms2.Formats.Options;
using Ms2.Formats.Pack;
using Ms2.Ui.Hud;
using Ms2.Ui.Launch;
using Ms2.Ui.Phone;
using Ms2Godot.Ui;
using Ms2Godot.Ui.Native;

namespace Ms2Godot.Tests;

/// <summary>
/// Display check (res://tests/own_window.tscn; args after `--`: --window profiles, news or pins, --size WxH, --touch (the phone's size, with --dpi N
/// and --side N), --text N (text size in percent), --shot-dir DIR) of the small windows of ours, opened as the options open them.
/// Every state is measured by its drawn pixels (<see cref="PhoneMeasure"/>), and mouse, keys and pad are the engine's own input, of
/// which nothing behind the window may see a press. Quits with 0 when every step holds, else 1.
/// </summary>
public partial class OwnWindowCheck : Node
{
    readonly List<string> fails = new();
    string shotDir;
    int shot, behind;
    Vector2I size;
    OwnWindow open;

    static string Arg(string name, string none) => OS.GetCmdlineUserArgs().SkipWhile(a => a != name).Skip(1).FirstOrDefault() ?? none;

    void Check(bool ok, string what)
    {
        if (ok) return;
        fails.Add(what);
        GD.Print("own window FAIL: " + what);
    }

    async Task Frames(int n) { for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }

    /// <summary>What the game behind the window would get.</summary>
    public override void _UnhandledInput(InputEvent e) { if (e.IsPressed()) behind++; }

    public override void _Ready() => _ = RunAll();

    async Task RunAll()
    {
        try { await Run(); }
        catch (Exception e) { fails.Add(e.ToString()); GD.Print("own window FAIL: " + e); }
        GD.Print(fails.Count == 0 ? "own window OK" : $"own window: {fails.Count} failures");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    async Task Run()
    {
        var wh = Arg("--size", "1280x720").Split('x').Select(int.Parse).ToArray();
        size = new Vector2I(wh[0], wh[1]);
        shotDir = Arg("--shot-dir", null);
        if (shotDir != null) Directory.CreateDirectory(shotDir);
        ScreenMode.ApplyRequest(new WindowRequest(false, false, size.X, size.Y));
        ScreenMode.UseWindowPixels(GetWindow());
        await Frames(5);
        var have = ScreenMode.PixelSize(GetWindow());
        Check((int)have.X == size.X && (int)have.Y == size.Y, $"the window is {have}, not {size}");
        bool touch = OS.GetCmdlineUserArgs().Contains("--touch");
        if (touch)
        {
            string side = Arg("--side", "145");
            System.Environment.SetEnvironmentVariable("MS2_TOUCH_DPI", Arg("--dpi", "512"));
            System.Environment.SetEnvironmentVariable("MS2_TOUCH_SAFE", $"{side},0,{side},0");
        }
        Store(touch ? "on" : "off", Arg("--text", "100"));
        Check(PhoneUi.Chosen(GetWindow()) == touch, "the wrong kind of windows is chosen");
        AddChild(new ColorRect { MouseFilter = Control.MouseFilterEnum.Ignore, Color = new Color(0.35f, 0.5f, 0.4f), Size = GetViewport().GetVisibleRect().Size });
        switch (Arg("--window", "profiles"))
        {
            case "profiles": await Profiles(); break;
            case "news": await News(); break;
            case "pins": await Pins(); break;
            default: Check(false, "no such window"); break;
        }
        Check(behind == 0, $"{behind} presses reached what is behind the window");
    }

    /// <summary>The kind of windows and the text size as the player's own settings, so a profile holds them.</summary>
    static void Store(string touchWindows, string textSize)
    {
        var cfg = new ConfigFile();
        cfg.Load(Settings.UserConfig);
        cfg.SetValue("touch", "touch_windows", touchWindows);
        cfg.SetValue("accessibility", "text_size", textSize);
        cfg.Save(Settings.UserConfig);
        Settings.ReloadFromDisk();
    }

    // ---- input and measuring

    async Task Opened(OwnWindow window)
    {
        open = window;
        Check(open != null, "no window opened");
        // the pictures are read beside the frames, which have no limit here
        for (ulong end = Time.GetTicksMsec() + 60_000; !open.Shown && Time.GetTicksMsec() < end;) await Frames(1);
        Check(open.Shown, "the window does not show");
        Check(open.Pictures != null, "the window is drawn without the client's pictures");
        await ToSignal(GetTree().CreateTimer(0.3), SceneTreeTimer.SignalName.Timeout);
    }

    async Task Click(string part)
    {
        if (open.View.Find(part) is not { } p) { Check(false, "no " + part); return; }
        var at = open.PanelBox.Position + new Vector2(p.Box.X + p.Box.W / 2f, p.Box.Y + p.Box.H / 2f);
        at /= (float)(ScreenMode.PixelSize(GetWindow()).X / GetViewport().GetVisibleRect().Size.X);
        Input.ParseInputEvent(new InputEventMouseMotion { Position = at, GlobalPosition = at });
        foreach (bool down in new[] { true, false })
        {
            await Frames(2);
            Input.ParseInputEvent(new InputEventMouseButton { Position = at, GlobalPosition = at, ButtonIndex = MouseButton.Left, Pressed = down, ButtonMask = down ? MouseButtonMask.Left : 0 });
        }
        await Frames(2);
    }

    async Task Press(Key key, char letter = '\0')
    {
        foreach (bool down in new[] { true, false })
        {
            Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Unicode = letter, Pressed = down });
            await Frames(2);
        }
    }

    /// <summary>A window that goes has another name.</summary>
    bool IsOpen => IsInstanceValid(open) && !open.Name.ToString().EndsWith("Old");

    async Task Back()
    {
        GetTree().Root.PropagateNotification((int)NotificationWMGoBackRequest);
        await Frames(4);
    }

    async Task Press(JoyButton button)
    {
        foreach (bool down in new[] { true, false })
        {
            Input.ParseInputEvent(new InputEventJoypadButton { ButtonIndex = button, Pressed = down });
            await Frames(2);
        }
    }

    async Task<Image> Picture(string name)
    {
        // the pointer's light is no part of the measure
        Input.ParseInputEvent(new InputEventMouseMotion { Position = Vector2.One, GlobalPosition = Vector2.One });
        await Frames(4);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        var image = GetViewport().GetTexture().GetImage();
        if (shotDir != null) image.SavePng(Path.Combine(shotDir, $"{++shot:00}-{name}.png"));
        return image;
    }

    async Task Measure(string name)
    {
        using var image = await Picture(name);
        var box = open.PanelBox;
        var corner = (Vector2I)box.Position;
        Check(box.Position == corner, $"{name}: the window stands at {box.Position}, not on whole pixels");
        Check(Math.Abs(2 * box.Position.X + box.Size.X - size.X) <= 1 && Math.Abs(2 * box.Position.Y + box.Size.Y - size.Y) <= 1, $"{name}: {box} is not in the middle of {size}");
        if (corner.X < 0 || corner.Y < 0 || box.End.X > size.X || box.End.Y > size.Y) { Check(false, $"{name}: {box} leaves the screen"); return; }
        var c = PhoneMeasure.Of(open.View, corner, PhoneUi.Chosen(GetWindow()), open.Ink, open.Pictures, image);
        GD.Print($"own window {name}: {box.Size}, {c.Buttons} buttons, {c.Texts} texts, {c.Pictures} pictures, {c.Rows} rows, {c.Faults.Count} faults");
        foreach (string f in c.Faults) Check(false, $"{name}: {f}");
        MeasureLabels(name, image, corner);
        if (!open.View.Field.Empty) MeasureField(name, image, corner);
    }

    /// <summary>The capital a button's label begins with is drawn in the middle of the button: read from the picture, as the font's
    /// own numbers put it too low once.</summary>
    void MeasureLabels(string name, Image image, Vector2I corner)
    {
        foreach (var p in open.View.Parts)
        {
            if (p.Kind != PhoneKind.Button || p.Look is not (PhoneLook.Grey or PhoneLook.Yellow) || p.Texts.Count != 1 || p.Icons.Count > 0 || p.Texts[0].Text[0] is < 'A' or > 'Z') continue;
            var t = p.Texts[0];
            int from = (int)open.Ink.Where(t).Box.Position.X, wide = Math.Max(2, (int)(open.Ink.Cap(t.Size) / 3)), side = p.Box.H / 6, top = int.MaxValue, bottom = -1;
            for (int y = p.Box.Y + side; y < p.Box.Bottom - side; y++)
                for (int x = from; x < from + wide; x++)
                    if (image.GetPixel(corner.X + x, corner.Y + y).Luminance < 0.4f) { top = Math.Min(top, y); bottom = Math.Max(bottom, y + 1); }
            if (bottom < 0) { Check(false, $"{name}: the label of {p.Name} is not drawn"); continue; }
            double off = (top + bottom) / 2.0 - p.Box.Y - p.Box.H / 2.0;
            Check(Math.Abs(off) <= 1.01, $"{name}: the label of {p.Name} is drawn {off:+0.0;-0.0} from the middle down");
        }
    }

    /// <summary>The text field's capitals stand in the middle of its frame, as a button's label does.</summary>
    void MeasureField(string name, Image image, Vector2I corner)
    {
        var f = open.View.Field;
        int top = int.MaxValue, bottom = -1, left = int.MaxValue;
        int side = open.View.Kit.M.S(12);
        for (int y = f.Y + side; y < f.Bottom - side; y++)
            for (int x = f.X + side; x < f.Right - side; x++)
                if (image.GetPixel(corner.X + x, corner.Y + y).Luminance > 0.55f) { top = Math.Min(top, y); bottom = Math.Max(bottom, y + 1); left = Math.Min(left, x); }
        if (bottom < 0) { Check(false, $"{name}: the field's text is not drawn"); return; }
        double off = (top + bottom) / 2.0 - f.Y - f.H / 2.0;
        // only capitals and figures: P and the figures reach from the line to the capitals' height
        if (open.View.FieldText.All(ch => ch < 'a')) Check(Math.Abs(off) <= 1.01, $"{name}: the field's text is {off:+0.0;-0.0} from the middle down");
        int margin = 2 * open.View.Kit.M.TextMargin;
        Check(left - f.X >= margin - 1 && left - f.X <= margin + 4, $"{name}: the field's text begins {left - f.X} from its edge, not {margin}");
    }

    // ---- the settings profiles

    async Task Profiles()
    {
        var kept = SettingsBackupHost.Profiles;
        foreach (var p in kept.List()) kept.Remove(p.Name);
        int text = Settings.TextSize, limit = Settings.FrameLimit;
        await Opened(SettingsProfilesWindow.Open());
        await Measure("empty");

        // typed with the keys, saved with Enter
        await Click("name");
        Check(open.Field.HasFocus(), "a click on the name does not go into it");
        await Press(Key.A, 'A');
        await Press(Key.B, 'B');
        open.Field.Text = "";
        foreach (char c in "RAID 1") await Press((Key)c, c);
        Check(open.View.FieldText == "RAID 1", $"typed 'RAID 1', the window has '{open.View.FieldText}'");
        await Press(Key.Enter);
        Check(kept.List().Select(p => p.Name).SequenceEqual(new[] { "RAID 1" }), "Enter in the name does not save");
        await Measure("saved");
        await Click("keys");
        Check(((ProfilesView)open.View).Note == ProfilesView.NoKeys, "the keys' box does not say why it is off");

        // what a profile holds comes back
        Settings.FrameLimit = 45;
        await Click("load");
        Check(Settings.FrameLimit == limit, $"the frame limit is {Settings.FrameLimit} after loading, not {limit}");
        Check(!((ProfilesView)open.View).Asking, "a load that changes no display asks");

        for (int i = 2; i <= SettingsProfiles.MaxProfiles; i++) SettingsBackupHost.SaveProfile(i % 3 == 0 ? $"Wide name no. {i:00}" : $"Set {i}", false);
        await Opened(SettingsProfilesWindow.Open());
        await Frames(10);
        Check(GetTree().Root.GetChildren().OfType<OwnWindow>().Count() == 1, "the window opened twice");
        await Measure("full");
        await Click("profile 2");
        await Measure("chosen");
        await Click("remove");
        await Measure("question");
        await Press(Key.Escape);
        Check(kept.List().Count == 8 && open.Shown && !((ProfilesView)open.View).Asking, "Esc is not a no to the question");
        // the phone's back key: one step for each press
        await Click("remove");
        Check(((ProfilesView)open.View).Asking, "no second question");
        await Back();
        Check(IsOpen && kept.List().Count == 8 && !((ProfilesView)open.View).Asking, "the back key is not a no to the question alone");
        await Click("name");
        TouchDisplay.TestKeyboard = 100;
        await Back();
        Check(IsOpen && !open.Field.HasFocus(), "the back key with the keyboard up does not take the keyboard alone");
        TouchDisplay.TestKeyboard = 0;

        // the pad's way: first press shows where it stands
        await Press(JoyButton.DpadDown);
        Check(open.View.Focus?.Name == "profile 0", $"the pad begins at {open.View.Focus?.Name}");
        await Press(JoyButton.DpadRight);
        await Press(JoyButton.DpadDown);
        await Press(JoyButton.A);
        Check(open.View.FieldText == kept.List()[3].Name, $"the pad chose {open.View.FieldText}");
        await Measure("pad");
        await Press(JoyButton.B);
        await ToSignal(GetTree().CreateTimer(0.4), SceneTreeTimer.SignalName.Timeout);
        Check(!GetTree().Root.GetChildren().OfType<OwnWindow>().Any(), "the pad's B does not close the window");
        Check(Settings.TextSize == text, "the text size changed");
    }

    // ---- what is new

    async Task Wheel(MouseButton way)
    {
        var at = GetViewport().GetVisibleRect().Size / 2;
        foreach (bool down in new[] { true, false })
            Input.ParseInputEvent(new InputEventMouseButton { Position = at, GlobalPosition = at, ButtonIndex = way, Pressed = down, Factor = 1 });
        await ToSignal(GetTree().CreateTimer(0.3), SceneTreeTimer.SignalName.Timeout);
        // a list that still glides has moved on by the time its picture is taken
        for (int i = 0; i < 600 && open.View.List.Scroll.Running; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    async Task Closed(string by)
    {
        await ToSignal(GetTree().CreateTimer(0.4), SceneTreeTimer.SignalName.Timeout);
        Check(!GetTree().Root.GetChildren().OfType<OwnWindow>().Any(), by + " does not close the window");
    }

    async Task News()
    {
        // the start after an update: the versions since the last one, once
        Settings.SaveNewsSeen("2026-12-23");
        Check(NewsWindow.OpenAfterUpdate(), "no window after an update");
        await Opened(GetTree().Root.GetChildren().OfType<OwnWindow>().Single());
        Check(open.View.List.Parts.Count(p => p.Name.StartsWith("version ")) == WhatsNew.All.Count(v => string.CompareOrdinal(v.Id, "2026-12-23") > 0), "not the versions since the last start");
        await Measure("after an update");
        await Press(Key.Enter);
        await Closed("Enter");
        Check(Settings.NewsSeen == WhatsNew.Newest, $"seen is {Settings.NewsSeen}");
        Check(!NewsWindow.OpenAfterUpdate(), "the window opens at the second start too");

        // the game goes on to its next state: only the window that opened by itself goes
        Settings.SaveNewsSeen("2026-12-23");
        Check(NewsWindow.OpenAfterUpdate(), "no window after another update");
        await ToSignal(GetTree().CreateTimer(0.4), SceneTreeTimer.SignalName.Timeout);
        NewsWindow.FlowGoesOn();
        await Closed("the next state");

        // the options' button: all of them
        await Opened(NewsWindow.Open(WhatsNew.All));
        var scroll = open.View.List.Scroll;
        await Measure("all");
        Check(scroll.Max > 0, "the notes do not fill the window: nothing to scroll");
        await Wheel(MouseButton.WheelDown);
        Check(scroll.Offset > 0, "the wheel does not move the notes");
        await Measure("wheel");
        await Wheel(MouseButton.WheelUp);
        Check(scroll.Offset == 0, "the wheel does not move the notes back");
        await Press(Key.Down);
        double moved = scroll.Offset;
        Check(moved > 0, "the down key does not move the notes");
        await Press(JoyButton.DpadDown);
        Check(scroll.Offset > moved, "the pad does not move the notes");
        await Click("ok");
        await Closed("OK");

        // the note about a crash comes at the same start: it lies over the news and goes first, then the news take the click
        MessageBoxLayer.Ensure(this);
        await Frames(5);
        CrashReport.Show();
        await Opened(NewsWindow.Open(WhatsNew.All));
        await Picture("behind a message box");
        Check(!MessageBoxQueue.IsIdle && open.Layer < UiCanvasOrder.MessageBox, "the window lies over a message box");
        Check(!OwnWindow.GoBack(GetTree().Root), "the back key goes to the window behind a message box");
        await Press(Key.Escape);
        await ToSignal(GetTree().CreateTimer(0.8), SceneTreeTimer.SignalName.Timeout);
        Check(MessageBoxQueue.IsIdle && IsOpen, "Escape does not close the message box alone");
        Check(open.Layer > UiCanvasOrder.MessageBox, "the window does not come back to the front");
        await Click("ok");
        await Closed("OK after a message box");

        // the notes follow the language on the screen, also where the kr folder holds English
        Check(NewsWindow.Korean == Ms2.Formats.World.GameStrings.IsKorean(NativeUi.Str("$s_word_confirm")), "the notes are not in the language of the game's texts");

        // both languages, closed by the pad
        foreach (bool korean in new[] { true, false })
        {
            await Opened(OwnWindow.Open(NewsWindow.NodeName, new NewsView(WhatsNew.All, korean)));
            await Measure(korean ? "korean" : "english");
            await Press(JoyButton.A);
            await Closed("the pad's A");
        }
    }

    // ---- the player's own pins

    /// <summary>Pins as the map keeps them, without a map.</summary>
    sealed class PinsHost : IPinsHost, Ms2.Ui.ICharacterFolder
    {
        readonly Dictionary<string, string> files = new();
        public readonly MapPins Pins;
        public PinsHost() => Pins = new MapPins(this);
        public string Read(string file) => files.GetValueOrDefault(file);
        public void Write(string file, string text) => files[file] = text;
        public string Refusal => null;
        public bool HasMouse => !PhoneUi.Chosen(((SceneTree)Engine.GetMainLoop()).Root);
        public IReadOnlyList<MapPin> List() => Pins.Of(1);
        public string AddHere(string name) => Pins.Add(1, name, default);
        public string Rename(MapPin pin, string name) => Pins.Rename(1, pin, name);
        public void Remove(MapPin pin) => Pins.Remove(1, pin);
    }

    async Task Pins()
    {
        // the options' button where there is no minimap says so
        await Opened(MapPinsWindow.Open());
        await Measure("no minimap");
        await Click("add");
        Check(open.View is PinsView { Note: MapPinsWindow.NoMinimap }, "the button does not say why it is off");
        await Press(Key.Escape);
        await Closed("Escape");
        await Opened(MapPinsWindow.Open());
        await Back();
        await Closed("the back key");

        var host = new PinsHost();
        await Opened(OwnWindow.Open(MapPinsWindow.NodeName, new PinsView(host)));
        await Measure("empty");
        await Click("name");
        Check(open.Field.HasFocus(), "a click on the name does not go into it");
        open.Field.Text = "";
        foreach (char c in "BOSS 1") await Press((Key)c, c);
        await Press(Key.Enter);
        Check(host.List().Select(p => p.Name).SequenceEqual(new[] { "BOSS 1" }), "Enter in the name does not set the pin");
        await Measure("set");
        for (int i = 2; i <= MapPins.MaxPerMap; i++) host.AddHere(i % 4 == 0 ? $"Wide name no. {i:00}" : $"Pin {i}");
        await Opened(OwnWindow.Open(MapPinsWindow.NodeName, new PinsView(host, host.List()[4])));
        await Frames(10);
        Check(GetTree().Root.GetChildren().OfType<OwnWindow>().Count() == 1, "the window opened twice");
        Check(open.View.FieldText == "Pin 5", $"the clicked pin's name is not in the field but '{open.View.FieldText}'");
        await Measure("full");
        await Click("add");
        Check(((PinsView)open.View).Note == MapPins.Full, "a full map does not say so");
        await Measure("no more");
        await Click("remove");
        await Measure("question");
        await Click("yes");
        Check(host.List().Count == MapPins.MaxPerMap - 1 && host.List().All(p => p.Name != "Pin 5"), "the pin is not removed");
        await Press(JoyButton.B);
        await Closed("the pad's B");
    }
}

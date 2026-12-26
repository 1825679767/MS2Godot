using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Godot;
using Ms2.Net.Packets;
using Ms2.Avm2.Flash;
using Ms2.Formats.Options;
using Ms2.Formats.World;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2.Ui.Phone;
using Ms2.Ui.Shop;
using Ms2.Ui.Touch;
using Ms2Godot.Ui;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Check (res://tests/phone_windows.tscn, game data) of the large windows (<see cref="PhoneWindows"/>) in the offline field, with
/// scripted fingers through Godot's own touch events and the on-screen controls up:
/// - off, a window is drawn as at a desktop, and it stays so when the option is turned on while it is open;
/// - on, the options are drawn in the middle of the safe area, larger, over a dark screen; a drag scrolls them, a drag of the bar
///   moves nothing, a tap on the dark closes nothing, and a tap beside the X closes them;
/// - a long press on a ware of the shop shows its tooltip and one with a double click its small menu, and buys nothing;
/// - two windows that belong together stand side by side;
/// - the field's name waits while a phone's own window has the whole screen;
/// - a tapped text field stands over the keyboard, and loses the focus with it;
/// - the back key closes the windows one by one, then opens the game menu and closes that;
/// - a window the client draws under the HUD lies over the chat, the minimap and the rest of it, and only while it is large;
/// - an npc's talk covers the screen with its text and buttons between the safe edges, and taps on its buttons take it to its end, in the
///   original's window and in the one made for a phone, which the back key ends too;
/// - a guide's text tip is over none of a phone's pages, takes no back key meant for one, and is back after it;
/// - on a tablet the two stand side by side too, and one is moved without the other;
/// - an open window's idle frame allocates nothing here; turned off again, the engine's mouse from touch is back.
/// <c>--shot-dir DIR</c> (on a display) saves pictures. Needs <c>--options-file</c> after "--". Quits 0 when all hold, 1 on a failure, 2
/// without --options-file.
/// </summary>
public partial class PhoneWindowsCheck : Node
{
    public override void _Ready()
    {
        var args = OS.GetCmdlineUserArgs();
        if (Array.IndexOf(args, "--options-file") < 0)
        {
            GD.Print("phone windows: FAIL no --options-file after \"--\": the check would write the shared user option files");
            GetTree().Quit(2);
            return;
        }
        int shot = Array.IndexOf(args, "--shot-dir");
        System.Environment.SetEnvironmentVariable("MS2_TOUCH_SAFE", "60,0,60,0");
        System.Environment.SetEnvironmentVariable("MS2_TOUCH_DPI", "226");       // 1280x720 on 6.5 inches
        GetTree().Root.Size = new Vector2I(1280, 720);
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new PhoneWindowsDriver { ShotDir = shot >= 0 && shot + 1 < args.Length ? args[shot + 1] : null });
        GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
    }
}

public partial class PhoneWindowsDriver : Node
{
    const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;
    const int Settle = 50;
    public string ShotDir;
    int fails, ticks, wait;
    HudScene hud;
    IEnumerator<int> run;
    TouchDisplay.Measure screen;

    void Check(bool ok, string what) { if (ok) return; fails++; GD.PrintErr("phone windows: FAIL " + what); }
    static void Note(string what) => GD.Print("phone windows: " + what);
    object Call(string method, params object[] a) => typeof(HudScene).GetMethod(method, Private, a.Select(x => x.GetType()).ToArray())!.Invoke(hud, a);

    void Finger(int id, Vector2 at, bool down)
    {
        var p = GetViewport().GetFinalTransform() * at;
        Input.ParseInputEvent(new InputEventScreenTouch { Index = id, Position = p, Pressed = down });
    }

    void Slide(int id, Vector2 at)
    {
        var p = GetViewport().GetFinalTransform() * at;
        Input.ParseInputEvent(new InputEventScreenDrag { Index = id, Position = p });
    }

    /// <summary>GameFlow._Input's part for the field: an Escape no window took goes to the field.</summary>
    sealed partial class FieldEscape : Node
    {
        public override void _Input(InputEvent e)
        {
            if (e is not InputEventKey { Pressed: true, Echo: false, Keycode: Key.Escape }) return;
            (GetTree().CurrentScene as HudScene)?.Escape();
            GetViewport().SetInputAsHandled();
        }
    }

    void Back() => GetTree().Root.PropagateNotification((int)NotificationWMGoBackRequest);

    void Shot(string name)
    {
        if (ShotDir == null || DisplayServer.GetName() == "headless") return;
        GetViewport().GetTexture().GetImage().SavePng($"{ShotDir}/phone-{name}.png");
    }

    static MovieDialog Of<T>() where T : UiController => MovieDialog.Open.LastOrDefault(d => d.Host?.Controller is T { IsClosed: false } && !d.Released);

    static IEnumerable<AsDisplayObject> All(AsDisplayObject o)
    {
        if (!o.IsVisible) yield break;
        yield return o;
        if (o is AsContainer c) foreach (var k in c.Children.ToList()) foreach (var d in All(k)) yield return d;
    }

    static Rect2 Px(MovieDialog d, double x, double y, double w, double h)
    {
        var xf = d.View.GetGlobalTransformWithCanvas();
        var a = xf * new Vector2((float)x, (float)y);
        return new Rect2(a, xf * new Vector2((float)(x + w), (float)(y + h)) - a);
    }

    static Rect2 Px(MovieDialog d, AsDisplayObject o) { var b = o.GetBounds(null); return Px(d, b.X, b.Y, b.W, b.H); }
    static Rect2 Box(MovieDialog d) { var b = d.Host.Controller.ShownBounds(); return Px(d, b.X, b.Y, b.Width, b.Height); }

    static AsDisplayObject X(MovieDialog d) =>
        new[] { "m_close", "m_btnClose", "m_closeBtn" }.Select(n => d.Host.Child(n) as AsDisplayObject).FirstOrDefault(o => o is { IsVisible: true });

    /// <param name="asDrawn">The movie tells its size right but at another place than it is drawn at: only what it draws counts.</param>
    void InArea(MovieDialog d, string what, bool middle, bool asDrawn = false)
    {
        var drawn = d.IsNative ? default : WindowBounds.Shown(d.Host.Controller.ShownPart, d.Player.StageW, d.Player.StageH);
        var r = asDrawn ? Px(d, drawn.X, drawn.Y, drawn.W, drawn.H) : Box(d);
        var a = screen.Area;
        Note($"{what}: {r.Position.X:F0},{r.Position.Y:F0} {r.Size.X:F0}x{r.Size.Y:F0} at {d.View.PixelsPerUnit:F2}");
        Check(r.Position.X >= a.X - 1 && r.Position.Y >= a.Y - 1 && r.End.X <= a.Right + 1 && r.End.Y <= a.Bottom + 1, $"{what} leaves the safe area");
        if (!middle) return;
        // a movie can tell a side it draws nothing in (the game menu does above its title): what the eye sees stands in the middle
        if (!d.IsNative && !drawn.IsEmpty) r = r.Intersection(Px(d, drawn.X, drawn.Y, drawn.W, drawn.H));
        var c = r.GetCenter();
        Check(Mathf.Abs(c.X - (a.X + a.Right) / 2) <= 1f && Mathf.Abs(c.Y - (a.Y + a.Bottom) / 2) <= 1f, $"{what} is not in the middle: {c}");
    }

    /// <param name="rim">Part of a button's height that is its unseen lower rim, which the talk hangs below the screen at every size.</param>
    void Between(MovieDialog d, AsDisplayObject o, string what, double rim = 0)
    {
        var r = Px(d, o);
        var a = screen.Area;
        float low = 2 + (float)rim * r.Size.Y;
        Check(r.Position.X >= a.X - 2 && r.End.X <= a.Right + 2 && r.Position.Y >= -2 && r.End.Y <= screen.Size.Y + low, $"{what} is not between the safe edges: {r}");
    }

    public override void _Process(double delta)
    {
        if (hud == null)
        {
            if (GetTree().CurrentScene is HudScene h && h.IsInsideTree() && Field.LoadComplete) { hud = h; wait = 30; run = Run(); }
            else if (++ticks > 1800) { Check(false, "timed out waiting for HudScene"); Done(); }
            return;
        }
        if (wait-- > 0) return;
        try
        {
            if (run.MoveNext()) { wait = run.Current; return; }
        }
        catch (Exception e) { Check(false, e.ToString()); }
        Done();
    }

    void Done()
    {
        GD.Print(fails == 0 ? "phone windows: all hold" : $"phone windows: {fails} FAILED");
        GetTree().Quit(fails == 0 ? 0 : 1);
        SetProcess(false);
    }

    /// <summary>The menu of a long press is as wide as its words, in every text size, and stays on the screen: another language says
    /// more than the English.</summary>
    void MenuFitsItsWords()
    {
        int size = Settings.TextSize;
        float mm = screen.PxPerMm;
        var menu = new FingerMenu();
        AddChild(menu);
        var area = screen.Area;
        try
        {
            foreach (string text in new[] { "Main", "Zusammengesetzte Handlungsbeschreibung", "\uB2E4\uB978 \uB3D9\uC791\uC744 \uC2E4\uD589\uD569\uB2C8\uB2E4 \uB2E4\uB978 \uB3D9\uC791" })
                foreach (int percent in new[] { 100, 150 })
                    foreach (var at in new[] { new Vector2(area.X, area.Y), new Vector2(area.Right, area.Bottom), screen.Size / 2 })
                    {
                        Settings.TextSize = percent;
                        menu.Say = _ => text;
                        menu.Open(at, true, true, mm, area);
                        var box = menu.Box;
                        string what = $"{text.Length} letters at {percent} %, held at {at}";
                        Check(menu.Written + 4f * mm <= box.Size.X, $"{what}: the words are {menu.Written:F0} px wide, the menu {box.Size.X:F0}");
                        Check(box.Position.X >= area.X - 1f && box.End.X <= area.Right + 1f && box.Position.Y >= area.Y - 1f && box.End.Y <= area.Bottom + 1f, $"{what}: the menu {box} leaves the screen's area {area}");
                    }
            Note($"the menu's widest: {menu.Box.Size.X / mm:F0} mm");
        }
        finally
        {
            Settings.TextSize = size;
            menu.QueueFree();
        }
    }

    /// <summary>The device gets other safe edges, is turned upside down, and gets another size, all with the talk open: it is laid out
    /// for each at its page, and stands still where nothing of its places changes.</summary>
    IEnumerable<int> OtherScreen(Func<TalkPhoneWindow> talk)
    {
        static string Said(TalkPhoneWindow w)
        {
            w.Settle();
            return string.Join("|", w.Areas.Where(a => !a.Hidden).SelectMany(a => a.Parts.Concat(a.List?.Parts ?? new())).SelectMany(p => p.Texts).Select(t => t.Text));
        }
        var (edges, size, first, talks) = (TouchDisplay.TestSafe, GetTree().Root.Size, talk(), NpcTalk.Current.Talks);
        string said = Said(first);
        TouchDisplay.TestSafe = new Vector4(edges.X + 48, edges.Y, edges.Z, edges.W);
        for (int i = 0; i < 12 && talk() == first; i++) yield return 10;
        yield return Settle;
        var wider = talk();
        Check(wider != null && wider != first && wider.M.SafeLeft > first.M.SafeLeft, "other safe edges do not lay the open talk out again");
        if (wider == null) yield break;
        Check(Said(wider) == said, $"the talk laid out again says \"{Said(wider)}\", not \"{said}\"");
        TouchDisplay.TestSafe = new Vector4(edges.Z, edges.Y, edges.X + 48, edges.W);
        yield return Settle;
        yield return Settle;
        Check(talk() == wider, "a device turned upside down opens the talk anew");
        GetTree().Root.Size = new Vector2I(size.X * 5 / 6, size.Y);
        for (int i = 0; i < 12 && talk() == wider; i++) yield return 10;
        yield return Settle;
        Check(talk() is { } less && less != wider && less.M.Screen.Width == GetTree().Root.Size.X, $"another size does not lay the open talk out again: {talk()?.M.Screen}");
        Shot("talk-other-screen");
        yield return 1;
        TouchDisplay.TestSafe = edges;
        GetTree().Root.Size = size;
        yield return Settle;
        yield return Settle;
        Check(talk()?.M.Screen == first.M.Screen, $"the talk is laid out for {talk()?.M.Screen}, the screen is {first.M.Screen}");
        Note($"the open talk was laid out {NpcTalk.Current.Talks - talks} times for other screens");
    }

    IEnumerator<int> Run()
    {
        screen = TouchDisplay.Read(GetViewport());
        float mm = screen.PxPerMm;
        // the game's flow gives the field its Escape after the scene had it (GameFlow._Input); this scene starts without a login
        GetTree().Root.AddChild(new FieldEscape());
        GetTree().Root.MoveChild(GetTree().Root.GetChild(-1), 0);
        Check(!PhoneWindows.Active && Input.EmulateMouseFromTouch, "the large windows are on at a desktop");
        var windows = GetTree().Root.GetChildren().OfType<PhoneWindows>().First();
        Check(!windows.IsProcessingInput(), "off, every input event still comes to the large windows");
        Settings.OriginalInventory = true;      // the original options window: a movie made large (the one made for a phone is option_native's)
        Call("OpenGameOption", 0);
        yield return Settle;
        var options = Of<GameOptionController>();
        Check(options is { Fitted: null, Dimmed: false }, "off, the options are not drawn as at a desktop");
        var pc = Box(options);
        // the words of a text: the client's own but while the last input was a finger (docs/touch-controls.md, "Texts")
        const string worded = "$s_tooltip_myinfo_tab_equip";
        var assets = (UiAssets)typeof(HudScene).GetField("assets", Private)!.GetValue(hud);
        var rim = new Vector2(4f, screen.Size.Y / 2);
        string asRead = assets.Str(worded);
        Check(TouchWords.NamesMouse(asRead), "the text for the words' check names no mouse: " + asRead);
        Finger(0, rim, true);
        yield return 2;
        Finger(0, rim, false);
        yield return 2;
        Check(assets.Str(worded) == asRead, "off, a finger changes the words");
        Settings.TouchMode = TouchOptions.Mode.On;
        Settings.TouchWindows = TouchOptions.Mode.On;
        yield return Settle;
        Check(PhoneWindows.Active && options.Fitted == null && Box(options) == pc, "an open window changed with the option");
        Back();
        yield return Settle;
        Check(Of<GameOptionController>() == null, "the back key left the options open");

        Call("OpenGameOption", 0);
        yield return Settle;
        options = Of<GameOptionController>();
        InArea(options, "the options", true);
        Check(Box(options).Size.Y > pc.Size.Y && options.Dimmed && PhoneWindows.Covers, "the options are not larger over a dark screen");
        Shot("options");
        Finger(0, rim, true);
        yield return 2;
        Finger(0, rim, false);
        yield return 2;
        string touched = assets.Str(worded);
        Note("a text after a finger: " + touched);
        Check(touched != asRead && !TouchWords.NamesMouse(touched), "after a finger a text still names the mouse");
        Input.ParseInputEvent(new InputEventMouseMotion { Position = rim, GlobalPosition = rim, Relative = Vector2.One });
        yield return 2;
        Check(assets.Str(worded) == asRead, "after the mouse a text still has the words for a finger");
        Finger(0, rim, true);
        yield return 2;
        Finger(0, rim, false);
        yield return 2;
        Check(assets.Str(worded) == touched, "a second finger does not bring its words back");
        yield return 1;
        yield return 0;
        // the idle frame
        for (int i = 0; i < 60; i++) windows._Process(1.0 / 60);
        long bytes = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 600; i++) windows._Process(1.0 / 60);
        bytes = GC.GetAllocatedBytesForCurrentThread() - bytes;
        Note($"600 idle frames with a window open: {bytes} B");
        Check(bytes <= 600 * 48, $"600 idle frames with a window open allocate {bytes} B");

        // a drag up in the page scrolls it
        var bar = All((AsDisplayObject)options.Host.Entity).FirstOrDefault(o => UiScrollPolicy.IsScrollBar(o) && Px(options, o).Size.Y > 5 * mm);
        double Position() => Ms2.Avm2.Rt.ToNumber(options.Host.Get(bar, "position"));
        Check(bar != null, "the options have no scroll bar");
        if (bar != null)
        {
            double from = Position();
            var at = Px(options, bar).GetCenter() - new Vector2(20 * mm, 0);
            Finger(0, at, true);
            yield return 1;
            for (int i = 1; i <= 10; i++) { Slide(0, at - new Vector2(0, i * 1.5f * mm)); yield return 1; }
            Finger(0, at - new Vector2(0, 15 * mm), false);
            yield return Settle;
            Note($"a drag of 15 mm scrolled the options from {from} to {Position()}");
            Check(Position() > from, "a drag did not scroll the options");
        }
        // a drag of the title bar moves nothing, a tap on the dark closes nothing
        var box = Box(options);
        var title = box.Position + new Vector2(box.Size.X / 2, 2 * mm);
        Finger(0, title, true);
        yield return 1;
        for (int i = 1; i <= 5; i++) { Slide(0, title + new Vector2(i * 3 * mm, i * mm)); yield return 1; }
        Finger(0, title + new Vector2(15 * mm, 5 * mm), false);
        yield return 10;
        Check(Box(options) == box, "the options were dragged");
        var dark = new Vector2(box.Position.X / 2, screen.Size.Y / 2);
        Finger(0, dark, true);
        yield return 2;
        Finger(0, dark, false);
        yield return Settle;
        Check(Of<GameOptionController>() == options, "a tap on the dark closed the options");
        // a tap 2 mm left of the X takes it
        if (X(options) is { } x)
        {
            Check(!options.LookAt(Mid(x).X, Mid(x).Y).Double, "the X has a menu for a double click");
            var r = Px(options, x);
            var at = new Vector2(r.Position.X - 2 * mm, r.GetCenter().Y);
            Finger(0, at, true);
            yield return 2;
            Finger(0, at, false);
            yield return Settle;
            Check(Of<GameOptionController>() == null, "a tap beside the X did not close the options");
        }
        else Check(false, "the options have no X");
        Settings.OriginalInventory = false;

        // the bag alone is the window made for a phone: it covers the screen itself, nothing here enlarges, places or darkens it. The phone's
        // shop takes its place, with the bag to sell from inside. While the desktop's shop, which a phone shows when the packs lack a
        // picture of its own, is open, the desktop's bag stands beside the shop; after it the phone's comes back at the same tab. Back closes it whole
        InventoryController BagNow() => Of<InventoryController>()?.Host.Controller as InventoryController;
        var noPhoneShop = typeof(HudScene).GetField("shopPhoneBroken", Private)!;
        Call("OpenInventory");
        yield return Settle;
        Call("OpenShop");
        yield return Settle;
        Check(Of<ShopController>() is { Fitted: null, Dimmed: false, View.Native: Ms2Godot.Ui.Native.PhoneShopCanvas } && PhoneWindows.Covers, "the shop is not the phone's");
        Check(BagNow() == null, $"the phone's bag stayed open under the phone's shop ({BagNow()?.Native?.GetType().Name})");
        Check(Of<MyInfoController>() == null, "the character's half of the phone's bag stayed open under the phone's shop");
        Back();
        yield return Settle;
        yield return Settle;
        Check(Of<ShopController>() == null && Of<SystemMenuController>() == null, "the back key does not close the phone's shop alone");
        for (int i = 0; i < 2 && BagNow() != null; i++) { Back(); yield return Settle; }
        noPhoneShop.SetValue(hud, true);
        Call("OpenInventory");
        yield return Settle;
        Check(BagNow() is { Native: PhoneBagWindow } && PhoneWindows.Covers, "the bag alone is not the phone's");
        Check(Of<InventoryController>() is { Fitted: null, Dimmed: false } && Of<MyInfoController>() is { Fitted: null, Dimmed: false }, "the phone's bag is enlarged or darkened");
        // a move's field name comes over every window: it waits until the screen is the field's again
        bool NameSeen() => hud.SystemText.Host.Child("m_fieldMessage") is { } banner && hud.SystemText.Host.Get(banner, "visible") is true;
        var namePending = typeof(HudScene).GetField("fieldNamePending", Private)!;
        namePending.SetValue(hud, true);
        yield return 5;
        Check((bool)namePending.GetValue(hud), "the field's name is shown over the phone's bag");
        Check(!NameSeen(), "a field name already playing lies over the phone's bag");
        if (BagNow() is { Native: PhoneBagWindow } alone)
        {
            alone.ShowTab(2);
            yield return Settle;
            Shot("phone-bag");
            yield return 1;
            Call("OpenShop");
            yield return Settle;
            var (left, right) = (Of<ShopController>(), Of<InventoryController>());
            Check(left != null && BagNow() is { Native: not PhoneBagWindow }, "beside the shop the bag still covers the screen");
            Check(Of<MyInfoController>() == null, "the phone bag's character half stayed open");
            if (left != null && right != null)
            {
                InArea(left, "the shop opened over the phone's bag", false);
                InArea(right, "the bag that gave way to the shop", false);
                Check(Box(left).End.X <= Box(right).Position.X + 1, "the bag that gave way lies over the shop");
                Check(BagNow().View.Tab == 2, $"the bag beside the shop is at another tab: {BagNow().View.Tab}");
                left.Host.Controller.Close();
                yield return Settle;
                yield return Settle;
            }
            // the shop takes its bag with it or leaves it open; one that is left is the phone's again
            Note($"after the shop: {(BagNow() == null ? "no bag" : BagNow().Native?.GetType().Name ?? "the movie's bag")}");
            Check(BagNow() is null or { Native: PhoneBagWindow, View.Tab: 2 }, "after the shop the bag is not the phone's at its tab");
            if (BagNow() == null) { Call("OpenInventory"); yield return Settle; }
            MessageBoxQueue.ShowWithCallback("Phone windows?", 1, (_, _) => true);
            yield return Settle;
            Check(Asked() is { IsNative: true, Fitted: null, Dimmed: true }, "a message box over the phone's bag is not the phone's over the dark");
            Back();
            yield return Settle;
            Check(MessageBoxQueue.IsIdle && BagNow() is { Native: PhoneBagWindow }, "the back key does not close the message box alone");
            Back();
            yield return Settle;
            Check(BagNow() == null && Of<MyInfoController>() == null && !PhoneWindows.Covers, "the back key does not close the phone's bag whole");
            Check(!(bool)namePending.GetValue(hud), "the field's name does not come after the phone's bag");
            Check(NameSeen(), "the field's name stays hidden after the phone's bag");
            Check(Of<SystemMenuController>() == null, "the game menu came with the phone bag's close");
        }
        // with no bag open the shop brings one along, and that one leaves with it: alone it would be the desktop's bag on a phone
        Call("OpenShop");
        yield return Settle;
        Check(Of<ShopController>() != null && BagNow() != null, "the shop opens without a bag");
        if (Of<ShopController>() is { } brought)
        {
            brought.Host.Controller.Close();
            yield return Settle;
            yield return Settle;
            Check(BagNow() == null, "the bag the shop brought along stays after it");
            if (BagNow() != null) { Of<InventoryController>().Host.Controller.Close(); yield return Settle; }
        }

        // the shop: it opens the bag, which stands beside it, not under it; the bag closed, the shop alone
        Call("OpenShop");
        yield return Settle;
        noPhoneShop.SetValue(hud, false);
        var shop = Of<ShopController>();
        var bag = Of<InventoryController>();
        Check(bag != null, "the shop opened no bag");
        if (bag != null)
        {
            Check(Box(shop).End.X <= Box(bag).Position.X + 1, "the shop's own bag lies over it");
            Check(!(shop.Dimmed && bag.Dimmed), "both windows of a pair darken");
            bag.Host.Controller.Close();
            yield return Settle;
        }
        InArea(shop, "the shop", true);
        var ware = All((AsDisplayObject)shop.Host.Entity).FirstOrDefault(o => shop.LookAt(Mid(o).X, Mid(o).Y) is { Hit: FingerHit.Target, Right: true });
        Check(ware != null, "the shop shows no ware");
        if (ware != null)
        {
            var at = Px(shop, ware).GetCenter();
            Finger(0, at, true);
            // a long press is told by the clock, and with no display the frames run ahead of it
            for (ulong until = Time.GetTicksMsec() + 1200; Time.GetTicksMsec() < until;) yield return 1;
            yield return 5;
            Check(TooltipLayer.Instance is { } tips && (tips.Controller.Open.Count > 0 || tips.Items.Tips.Shown.Count > 0), "a long press shows no tooltip");
            if (TooltipLayer.Instance?.Items?.Tips.Shown is { Count: > 0 } shown)
            {
                var (tip, view) = (shown[0], TooltipLayer.LayerMovie.View);
                var side = view.GetGlobalTransformWithCanvas();
                float left = (side * new Vector2((float)tip.X, 0f)).X, right = (side * new Vector2((float)(tip.X + tip.Layout.Width), 0f)).X;
                Note($"the ware's tooltip: {left:F0} to {right:F0} of {screen.Area.X:F0} to {screen.Area.Right:F0}");
                Check(left >= screen.Area.X - 1f && right <= screen.Area.Right + 1f, "the ware's tooltip lies in the strip at the screen's side");
            }
            Shot("tooltip");
            yield return 1;
            Finger(0, at, false);
            Finger(1, at, true);        // the other hand lands before the menu is there
            yield return 5;
            Finger(1, at, false);
            yield return 1;
            bool menu = windows.GetChildren().OfType<FingerMenu>().Any(m => m.Visible);
            Note($"a long press on a ware: {(menu ? "a menu" : "no menu")}");
            Check(menu, "a long press on a ware opens no menu");
            string said = string.Join(", ", windows.GetChildren().OfType<FingerMenu>().SelectMany(m => m.Shown));
            Check(said.Length > 0 && !said.Contains("click", StringComparison.OrdinalIgnoreCase) && !said.Contains('$'), $"the long press's menu says \"{said}\"");
            MenuFitsItsWords();
            Shot("menu");
            yield return 1;
            Check(!((WindowFinger)typeof(PhoneWindows).GetField("finger", Private)!.GetValue(windows)).AnyFinger, "a finger that was lifted with the menu open still counts as down");
            Back();
            yield return Settle;
            Check(!windows.GetChildren().OfType<FingerMenu>().Any(m => m.Visible) && Of<ShopController>() == shop, "the back key does not close the menu alone");
            Check(!MovieDialog.Open.Any(d => d.Host?.Controller is MessageBoxController && As3View.Shows(d.Host.Entity) && d.Dimmed), "a long press asked to buy");
        }
        Call("OpenInventory");
        yield return Settle;
        bag = Of<InventoryController>();
        InArea(shop, "the shop beside the bag", false);
        InArea(bag, "the bag beside the shop", false);
        Check(Box(shop).End.X <= Box(bag).Position.X + 1, "the bag lies over the shop");
        Shot("pair");
        yield return 1;

        // the bag's search field and the keyboard
        var field = All((AsDisplayObject)bag.Host.Entity).OfType<AsTextField>().FirstOrDefault(f => f.type == "input");
        Check(field != null, "the bag has no text field");
        if (field != null)
        {
            var at = Px(bag, field).GetCenter();
            Finger(0, at, true);
            yield return 2;
            Finger(0, at, false);
            yield return 5;
            Check(As3View.FocusedInputField(out _) == field, "a tap does not take the text field");
            float keyboard = screen.Size.Y - at.Y;      // it covers the field's lower half
            float y = Px(bag, field).Position.Y;
            TouchDisplay.TestKeyboard = keyboard;
            yield return 5;
            Check(Px(bag, field).End.Y <= screen.Size.Y - keyboard + 1 && Px(bag, field).Position.Y >= 0, "the keyboard covers the text field");
            Shot("keyboard");
            yield return 1;
            Back();
            yield return 5;
            Check(As3View.FocusedInputField(out _) == null && Of<InventoryController>() == bag, "the back key with the keyboard up does not take the keyboard alone");
            TouchDisplay.TestKeyboard = 0f;
            yield return 40;
            Finger(0, at, true);
            yield return 2;
            Finger(0, at, false);
            yield return 5;
            Check(As3View.FocusedInputField(out _) == field, "the text field is not taken again");
            TouchDisplay.TestKeyboard = keyboard;
            yield return 5;
            TouchDisplay.TestKeyboard = 0f;
            yield return 40;
            Check(As3View.FocusedInputField(out _) == null, "the closed keyboard left the field its focus");
            Check(Mathf.Abs(Px(bag, field).Position.Y - y) <= 1f, "the bag did not come back down");
        }

        // a tap beside the bag's X closes the bag alone; opened again it stands beside the shop as before
        if (bag.Host.Controller is InventoryController { Native: BagWindow })
        {
            var was = Box(bag);
            var (cx, cy) = ((AsDisplayObject)bag.Host.Entity).LocalToGlobal(BagWindow.CloseX, BagWindow.CloseY + BagWindow.CloseHeight / 2.0);
            var beside = Px(bag, cx, cy, 0, 0).Position - new Vector2(2 * mm, 0);
            Finger(0, beside, true);
            yield return 2;
            Finger(0, beside, false);
            yield return Settle;
            Check(Of<InventoryController>() == null && Of<ShopController>() == shop, "a tap beside the bag's X did not close the bag alone");
            if (Of<InventoryController>() == null) Call("OpenInventory");
            yield return Settle;
            bag = Of<InventoryController>();
            Check(bag != null && Box(bag).Position.DistanceTo(was.Position) <= 1f, "the bag opened again stands somewhere else");
        }

        // the desktop's skill window, which a phone shows when the packs lack a picture of its own: alone in the middle over the two, a
        // tap on a skill does nothing to the points, a tap beside its X closes it
        var noPhoneSkills = typeof(HudScene).GetField("skillPhoneBroken", Private)!;
        noPhoneSkills.SetValue(hud, true);
        Call("OpenSkillBook");
        noPhoneSkills.SetValue(hud, false);
        yield return Settle;
        var book = Of<SkillBookTreeController>();
        Check(book?.Host.Controller is SkillBookTreeController { Native: SkillWindow }, "the skill window is not the one the engine draws");
        if (book?.Host.Controller is SkillBookTreeController { Native: SkillWindow skills })
        {
            InArea(book, "the skill window", true);
            var frame = Ms2Godot.Ui.Native.SkillCanvas.FrameOf(((Ms2Godot.Ui.Native.NativeWindowArt)typeof(HudScene).GetField("skillArt", Private)!.GetValue(hud)).Pictures);
            var shown = book.Host.Controller.ShownBounds();
            Note($"the skill window's frame: {frame}, told {shown.Width}x{shown.Height}");
            Check(Mathf.Abs(frame.Position.X) <= 1f && Mathf.Abs(frame.End.X - shown.Width) <= 1f && Mathf.Abs(frame.End.Y - shown.Height) <= 1f, "the skill window is not placed by the frame it draws");
            Vector2 On(double px, double py) { var (sx, sy) = ((AsDisplayObject)book.Host.Entity).LocalToGlobal(px, py); return Px(book, sx, sy, 0, 0).Position; }
            var last = On(SkillWindow.CloseX + SkillWindow.CloseWidth, SkillWindow.Height);
            Check(last.X <= screen.Area.Right + 1 && last.Y <= screen.Area.Bottom + 1, "the skill window's X leaves the safe area");
            Shot("skills");
            yield return 1;
            int points = skills.Remain;
            var (kx, ky) = SkillWindow.SkillPlace(skills.Skill(0));
            var skill = On(kx + 37, ky + 40);
            Finger(0, skill, true);
            yield return 2;
            Finger(0, skill, false);
            yield return Settle;
            Check(skills.Remain == points && Of<SkillBookTreeController>() == book, "a tap on a skill spent points or closed the window");
            var beside = On(SkillWindow.CloseX, SkillWindow.CloseY + SkillWindow.CloseHeight / 2.0) - new Vector2(2 * mm, 0);
            Finger(0, beside, true);
            yield return 2;
            Finger(0, beside, false);
            yield return Settle;
            Check(Of<SkillBookTreeController>() == null, "a tap beside the skill window's X did not close it");
        }

        // back: the windows, then the game menu
        for (int i = 0; i < 4 && (Of<InventoryController>() ?? Of<ShopController>()) != null; i++)
        {
            int open = (Of<InventoryController>() == null ? 0 : 1) + (Of<ShopController>() == null ? 0 : 1);
            Back();
            yield return Settle;
            int left = (Of<InventoryController>() == null ? 0 : 1) + (Of<ShopController>() == null ? 0 : 1);
            Check(left < open, "the back key closed no window");
        }
        Check(Of<SystemMenuController>() == null, "the game menu came with a window's close");
        Back();
        yield return Settle;
        Check(Of<SystemMenuController>() != null, "the back key does not open the game menu");
        if (Of<SystemMenuController>() is { } sys) InArea(sys, "the game menu", true);
        Shot("menu-game");
        yield return 1;
        Back();
        yield return Settle;
        Check(Of<SystemMenuController>() == null, "the back key does not close the game menu");
        Check(!PhoneWindows.Covers && MovieDialog.Open.All(d => !d.Dimmed), "the screen stays dark");

        // a window the client draws under the HUD: over all of it while it is large, and in its own layer at a desktop
        Settings.TouchWindows = TouchOptions.Mode.Off;
        yield return Settle;
        var card = OpenMap();
        yield return Settle;
        Check(card.Fitted == null && Over(card) != null, "off, the treasure map is not in its own layer under the HUD");
        card.Host.Unload();
        card.QueueFree();
        Settings.TouchWindows = TouchOptions.Mode.On;
        yield return Settle;
        card = OpenMap();
        yield return Settle;
        Check(card is { Fitted: not null, Dimmed: true } && card.IsVisibleInTree(), "the treasure map is not drawn for a finger");
        Check(Over(card) == null, $"{Over(card)} lies over the treasure map");
        InArea(card, "the treasure map", true, true);
        Shot("low-layer");
        yield return 1;
        card.Host.Unload();
        card.QueueFree();
        yield return Settle;
        Check(!PhoneWindows.Covers, "the screen stays dark after the treasure map");

        // a message box over an open window: in the middle over the dark, a finger on its button answers it, the back key closes it alone
        Settings.OriginalInventory = true;
        Call("OpenGameOption", 0);
        yield return Settle;
        options = Of<GameOptionController>();
        int answer = -1;
        // first the box that is drawn for a phone, which is not made larger a second time, then the original's movie
        foreach (bool original in new[] { false, true })
        {
            string box1 = original ? "the original message box" : "the message box";
            Settings.OriginalInventory = original;
            yield return Settle;
            options = Of<GameOptionController>();      // the options window changes with it
            answer = -1;
            MessageBoxQueue.ShowWithCallback("Phone windows?", 1, (button, _) => { answer = button; return true; });
            yield return Settle;
            Check(Asked() is { Dimmed: true } m && m.IsNative != original && m.Fitted != null == original, $"{box1} is not drawn for a finger over the dark");
            if (Asked() is not { } asked) continue;
            Check(options is { Dimmed: false }, $"the options darken what is behind them with {box1} over them");
            InArea(asked, box1, true);
            Shot(original ? "message-original" : "message");
            yield return 1;
            Rect2? yes = YesOf(asked);
            Check(yes != null, $"{box1} shows no button");
            // beside the box and on the dark nothing of the options answers
            var under = Px(options, X(options)).GetCenter();
            Finger(0, under, true);
            yield return 2;
            Finger(0, under, false);
            yield return Settle;
            Check(Of<GameOptionController>() == options && Asked() != null, $"a tap beside {box1} reached the window under it");
            if (yes is { } button)
            {
                Note($"the button of {box1}: {button}");
                var at = button.GetCenter();
                Finger(0, at, true);
                yield return 2;
                Finger(0, at, false);
                yield return Settle;
                Check(answer >= 0 && Asked() == null, $"a tap on the button of {box1} does not answer it");
            }
            MessageBoxQueue.ShowWithCallback("Phone windows?", 1, (n, _) => { answer = n; return true; });
            yield return Settle;
            Back();
            yield return Settle;
            Check(Asked() == null && Of<GameOptionController>() == options, $"the back key does not close {box1} alone");
        }
        Settings.OriginalInventory = false;
        Back();
        yield return Settle;
        Check(Of<GameOptionController>() == null && !PhoneWindows.Covers, "the back key left the options open after the message box");

        // an npc's talk covers the screen, its text and buttons between the safe edges, nothing dark over the npc, and its buttons take a finger:
        // the original's window for a player who chose it, then the one made for a phone
        var npc = (NpcTalk.Current?.GetType().GetField("npcs", Private)?.GetValue(NpcTalk.Current) as List<FieldNpcs.Placed>)?.FirstOrDefault(n => n.Row != null && !n.Mob);
        Settings.OriginalInventory = true;
        Check(npc != null && NpcTalk.Current.Start(npc), "no npc to talk to");
        Settings.OriginalInventory = false;
        MovieDialog Talk() => MovieDialog.Open.LastOrDefault(d => d.Host?.Controller is TalkCinematicController && !d.Released);
        AsDisplayObject Answer(MovieDialog d) => All((AsDisplayObject)d.Host.Entity).OfType<AsContainer>()
            .LastOrDefault(o => Px(d, o).Size is { X: > 0 } s && s.X < screen.Size.X / 2 && IsButton(d, o));
        for (int i = 0; i < 40 && (Talk() is not { } t || !As3View.Shows(t.Host.Entity) || Answer(t) == null); i++) yield return 10;
        yield return Settle;
        Check(Talk() is { IsNative: false }, "the talk has no window of the original's");
        if (Talk() is { IsNative: false } talk)
        {
            var stage = Px(talk, 0, 0, talk.Player.StageW, talk.Player.StageH);
            Note($"the talk: a stage of {talk.Player.StageW}x{talk.Player.StageH} at {talk.View.PixelsPerUnit:F2}, on a desktop {UiScale.For(screen.Size):F2}");
            Check(stage.Position.X <= 0 && stage.Position.Y <= 0 && stage.End.X >= screen.Size.X && stage.End.Y >= screen.Size.Y, $"the talk does not cover the screen: {stage}");
            // what it shows lies between the safe edges; only its bars and its fade cover the whole screen
            int texts = 0;
            foreach (var f in All((AsDisplayObject)talk.Host.Entity).OfType<AsTextField>().Where(f => As3View.Shows(f) && !string.IsNullOrWhiteSpace(f.text)))
            {
                texts++;
                Between(talk, f, $"the text \"{f.text}\"");
            }
            Check(texts > 0, "the talk shows no text");
            foreach (var name in new[] { "m_upperCut", "m_lowerCut" })
            {
                var cut = Px(talk, (AsDisplayObject)talk.Host.Get(talk.Host.Get(talk.Host.Child("m_container"), name), "instance"));
                Check(Mathf.Abs(cut.Position.X) <= 1.5f && Mathf.Abs(cut.End.X - screen.Size.X) <= 1.5f, $"the talk's bar {name} does not span the screen: {cut}");
            }
            Check(!talk.Dimmed, "the talk darkens the npc");
            Shot("talk");
            yield return 1;
            for (int i = 0; i < 30 && Talk() is { } t; i++)
            {
                if (Answer(t) is { } button)
                {
                    var at = Px(t, button).GetCenter();
                    if (i == 0) Note($"the talk's button: {Px(t, button)}");
                    Between(t, button, "a button of the talk", 0.15);
                    Finger(0, at, true);
                    yield return 2;
                    Finger(0, at, false);
                }
                yield return Settle;
            }
            Check(Talk() == null, "taps on the talk's buttons do not end it");
        }
        TalkPhoneWindow OwnTalk() => Talk()?.Host.Controller is TalkCinematicController { Native: TalkPhoneWindow w } ? w : null;
        // a part's box in the units a finger is given in: the window counts the screen's own pixels
        float unit = (float)(ScreenMode.PixelSize(GetWindow()).X / GetViewport().GetVisibleRect().Size.X);
        Rect2 PartPx(PhoneArea a, PhonePart p)
        {
            bool listed = a.List != null && a.List.Parts.Contains(p);
            var at = new Vector2(p.Box.X + (listed ? a.List.View.X : 0), p.Box.Y + (listed ? a.List.View.Y - (float)a.List.Scroll.Offset : 0));
            return new Rect2(at / unit, new Vector2(p.Box.W, p.Box.H) / unit);
        }
        (PhoneArea Area, PhonePart Part)? Forward(TalkPhoneWindow w)
        {
            w.Settle();
            var shown = w.Areas.Where(a => !a.Hidden).ToList();
            foreach (var name in new[] { "end", "next" })
                foreach (var a in shown)
                    if (a.Find(name) is { Tap: not null } p) return (a, p);
            return w.Cards is { Hidden: false, List.Parts.Count: > 0 } cards ? (cards, cards.List.Parts[0]) : null;
        }
        foreach (bool byBack in new[] { false, true })
        {
            string how = byBack ? "the back key" : "taps on its buttons";
            for (int i = 0; i < 60 && NpcTalk.Current is { TalkIntervalElapsed: false }; i++) yield return 10;   // no talk right after another
            Check(npc != null && NpcTalk.Current.Start(npc), $"the talk does not start for {how}");
            for (int i = 0; i < 40 && (OwnTalk() is not { } o || Forward(o) == null); i++) yield return 10;
            yield return Settle;
            Check(OwnTalk() != null, "the talk is not in the window made for a phone");
            if (OwnTalk() is not { } own) continue;
            Check(Talk() is { Dimmed: false, Fitted: null }, "the phone's talk is enlarged or darkens the npc");
            if (byBack)
            {
                for (int i = 0; i < 30 && Talk() != null; i++) { Back(); yield return Settle; }
                Check(Of<SystemMenuController>() == null, "the game menu came with the talk's end");
            }
            else
            {
                // the window reaches to the safe edges themselves. Its sizes are made for a phone twice as wide as high: on a less wide one all
                // of them are smaller alike, the buttons too
                float edge = Mathf.Max(screen.Insets.X, screen.Insets.Z), low = screen.Size.Y - screen.Insets.W;
                float least = Mathf.Min(7 * mm, own.Kit.M.Button / unit), smallest = float.MaxValue;
                Check(own.Kit.M.Button / unit >= 6.5f * mm, $"the phone's buttons are {own.Kit.M.Button / unit / mm:F1} mm high");
                foreach (int f in OtherScreen(OwnTalk)) yield return f;
                Check(OwnTalk() != null, "the talk is gone with the other screen");
                if (OwnTalk() is not { } laid) continue;
                own = laid;
                int words = 0;
                own.Settle();
                foreach (var a in own.Areas.Where(a => !a.Hidden))
                    foreach (var p in a.Parts.Concat(a.List?.Parts ?? Enumerable.Empty<PhonePart>()))
                    {
                        words += p.Texts.Count(t => !string.IsNullOrWhiteSpace(t.Text));
                        if (p.Tap == null && p.Texts.Count == 0) continue;
                        var r = PartPx(a, p);
                        Check(r.Position.X >= edge - 1 && r.End.X <= screen.Size.X - edge + 1 && (a.List?.Parts.Contains(p) == true || r.End.Y <= low + 1), $"the talk's part {p.Name} is not between the safe edges: {r}");
                        if (p.Tap == null) continue;
                        smallest = Mathf.Min(smallest, Mathf.Min(r.Size.X, r.Size.Y));
                        Check(Mathf.Min(r.Size.X, r.Size.Y) >= least - 1, $"the talk's part {p.Name} is smaller than a finger: {r}");
                    }
                Note($"the phone talk's smallest button: {smallest / mm:F1} mm");
                Check(words > 0, "the phone's talk shows no text");
                Shot("phone-talk");
                yield return 1;
                // a window the talk opens stands before it, over the dark talk, and takes the fingers; closed, the talk is back
                CanvasLayer At(MovieDialog d) { Node n = d; while (n != null && n is not CanvasLayer) n = n.GetParent(); return n as CanvasLayer; }
                Call("OpenItemEnchantShot");
                yield return Settle;
                var enchant = Of<ItemEnchantDialogController>();
                Check(enchant != null && Talk() != null, "no enchant window with the talk");
                if (enchant != null && Talk() is { } behind)
                {
                    bool whole = enchant.TakesScreen;
                    if (!whole) InArea(enchant, "the enchant window of a talk", false);
                    Check(At(enchant).Layer > At(behind).Layer && enchant.Dimmed != whole, $"the talk (canvas {At(behind).Layer}) lies over the window it opened ({At(enchant).Layer})");
                    var foot = whole ? new Rect2(Vector2.Zero, GetViewport().GetVisibleRect().Size) : Box(enchant);
                    if (whole)
                    {
                        var c = enchant.Host.Controller;
                        var at = (enchant.Host.Get(enchant.Host.Entity, "x"), enchant.Host.Get(enchant.Host.Entity, "y"));
                        Check(c.CoversStage && Convert.ToDouble(at.Item1) == 0 && Convert.ToDouble(at.Item2) == 0, $"the enchant page of a talk is not at the screen's corner: {at}");
                    }
                    foreach (float up in new[] { 6 * mm, foot.Size.Y / 2, foot.Size.Y - 6 * mm })
                    {
                        var point = new Vector2(foot.GetCenter().X, foot.End.Y - up);
                        Check(As3View.TopAt(GetViewport(), point, null) == enchant.View, $"a finger at {point} of the enchant window reaches {As3View.TopAt(GetViewport(), point, null)?.GetParent()}");
                    }
                    Shot("talk-enchant");
                    yield return 1;
                    if (whole) { Back(); yield return Settle; }
                    else
                    {
                        // the movie has no cross: the one that shows of the talk behind it leaves it, the dark beside does not
                        var cross = PartPx(own.Bar, own.Bar.Find("close")).GetCenter();
                        foreach (var at in new[] { cross - new Vector2(0, 14 * mm), cross })
                        {
                            Check(Of<ItemEnchantDialogController>() == enchant, "a tap on the dark closed the enchant window");
                            Finger(0, at, true);
                            yield return 2;
                            Finger(0, at, false);
                            yield return Settle;
                        }
                    }
                    Check(Of<ItemEnchantDialogController>() == null, "the enchant window over a talk is not left by " + (whole ? "the back key" : "the talk's cross"));
                    Check(Talk() == behind && At(behind).Layer == UiCanvasOrder.Talk && !behind.Dimmed, "the talk is not back after its window closed");
                }
                for (int i = 0; i < 30 && OwnTalk() is { } w; i++)
                {
                    if (Forward(w) is { } go)
                    {
                        var r = PartPx(go.Area, go.Part);
                        if (i == 0) Note($"the phone talk's button {go.Part.Name}: {r}, {Mathf.Min(r.Size.X, r.Size.Y) / mm:F1} mm");
                        Finger(0, r.GetCenter(), true);
                        yield return 2;
                        Finger(0, r.GetCenter(), false);
                    }
                    yield return Settle;
                }
            }
            Check(Talk() == null, $"{how} do not end the phone's talk");
        }

        foreach (int f in GuideUnderPages()) yield return f;

        // a tablet, told by its size: the two stand beside each other and can be moved
        TouchDisplay.TestDevice = true;
        GetTree().Root.Size = new Vector2I(1600, 1000);
        Settings.TouchWindows = TouchOptions.Mode.Auto;
        yield return Settle;
        screen = TouchDisplay.Read(GetViewport());
        Call("OpenShop");
        yield return Settle;
        (shop, bag) = (Of<ShopController>(), Of<InventoryController>());
        Check(shop?.Phone?.Form == WindowForm.Tablet && bag != null, $"the shop on a tablet is {shop?.Phone?.Form}, its bag {(bag == null ? "not open" : "open")}");
        if (shop != null && bag != null)
        {
            InArea(shop, "a tablet's shop", false);
            InArea(bag, "a tablet's bag", false);
            Check(Box(shop).End.X <= Box(bag).Position.X + 1, "a tablet's shop lies over its bag");
            Check(!shop.Dimmed && !bag.Dimmed, "a tablet's window darkens the screen");
            Shot("tablet");
            yield return 1;
            var (shopAt, bagAt) = (Box(shop), Box(bag));
            var bar2 = shopAt.Position + new Vector2(shopAt.Size.X / 2, 2 * mm);
            Finger(0, bar2, true);
            yield return 1;
            for (int i = 1; i <= 6; i++) { Slide(0, bar2 + new Vector2(0, i * mm)); yield return 1; }
            Finger(0, bar2 + new Vector2(0, 6 * mm), false);
            yield return 10;
            Note($"a tablet's shop dragged from {shopAt.Position} to {Box(shop).Position}");
            Check(Box(shop).Position.Y > shopAt.Position.Y + mm, "a tablet's shop cannot be moved");
            Check(Box(bag) == bagAt, "the bag moved with the shop");
            bag.Host.Controller.Close();
            shop.Host.Controller.Close();
            yield return Settle;
        }
        TouchDisplay.TestDevice = false;

        // the engine's own button and text field (the setup, a notice, a file dialog): one tap, one press, with the large windows and with
        // the touch controls alone
        foreach (var large in new[] { TouchOptions.Mode.On, TouchOptions.Mode.Off })
        {
            Settings.TouchWindows = large;
            yield return Settle;
            Check(PhoneWindows.Active == (large == TouchOptions.Mode.On), "the large windows did not follow the option");
            string with = large == TouchOptions.Mode.On ? "with the large windows" : "with the touch controls alone";
            int pressed = 0;
            var over = new CanvasLayer { Layer = 100 };
            var button = new Button { Position = screen.Size / 2 - new Vector2(20, 5) * mm, Size = new Vector2(40, 10) * mm };
            var entry = new LineEdit { Position = button.Position + new Vector2(0, 14 * mm), Size = button.Size };
            button.Pressed += () => pressed++;
            over.AddChild(button);
            over.AddChild(entry);
            GetTree().Root.AddChild(over);
            yield return Settle;
            for (int i = 1; i <= 2; i++)
            {
                Finger(0, button.GetGlobalRect().GetCenter(), true);
                yield return 3;
                Finger(0, button.GetGlobalRect().GetCenter(), false);
                yield return Settle;
                Check(pressed == i, $"{with}: {i} taps on a button pressed it {pressed} times");
            }
            Finger(0, entry.GetGlobalRect().GetCenter(), true);
            yield return 3;
            Finger(0, entry.GetGlobalRect().GetCenter(), false);
            yield return Settle;
            Check(GetViewport().GuiGetFocusOwner() == entry, $"{with}: a tap on a text field did not focus it");
            // a phone has no second window: the engine's lists are drawn in the first, which closes them at any press beside them
            bool embeds = GetTree().Root.GuiEmbedSubwindows;
            GetTree().Root.GuiEmbedSubwindows = true;
            var list = new OptionButton { Position = button.Position - new Vector2(0, 14 * mm), Size = button.Size };
            for (int i = 0; i < 3; i++) list.AddItem($"{i}");
            over.AddChild(list);
            yield return Settle;
            var open = list.GetPopup();
            foreach (var (at, shown, what) in new[] {
                (list.GetGlobalRect().GetCenter(), true, "a tap on a list's button left it shut"),
                (new Vector2(2, 2) * mm, false, "a tap beside the open list left it open"),
                (list.GetGlobalRect().GetCenter(), true, "a tap on the button of a list closed before left it shut") })
            {
                Finger(0, at, true);
                yield return 3;
                Finger(0, at, false);
                yield return Settle;
                Check(open.Visible == shown, $"{with}: {what}");
            }
            if (open.Visible)
            {
                var item = open.Position + new Vector2(open.Size.X / 2f, open.Size.Y / 2f);
                Finger(0, item, true);
                yield return 3;
                Finger(0, item, false);
                yield return Settle;
                Check(!open.Visible && list.Selected == 1, $"{with}: a tap on the second entry chose {list.Selected}");
            }
            open.Hide();
            GetTree().Root.GuiEmbedSubwindows = embeds;
            over.QueueFree();
            yield return Settle;
        }

        // turned off with a large window open: it stays as it is and closes as one, and nothing of it is left for the next
        Settings.TouchWindows = TouchOptions.Mode.On;
        yield return Settle;
        Settings.OriginalInventory = true;
        Call("OpenGameOption", 0);
        yield return Settle;
        options = Of<GameOptionController>();
        Check(options is { Fitted: not null, Dimmed: true }, "the options are not large before the option goes off");
        Settings.TouchWindows = TouchOptions.Mode.Off;
        Settings.TouchMode = TouchOptions.Mode.Off;
        yield return Settle;
        Check(!PhoneWindows.Active && Input.EmulateMouseFromTouch && !windows.IsProcessingInput(), "turned off, the engine's mouse from touch is not back");
        Check(assets.Str(worded) == asRead, "turned off, a text still has the words for a finger");
        options?.Host.Controller.Close();
        yield return Settle;
        Check(!PhoneWindows.Covers && !PhoneWindows.TakesFingers && MovieDialog.Open.All(d => !d.Dimmed), "turned off, a closed window still has the screen");
        Settings.OriginalInventory = false;
        // a second message box in the movie of a large one: that movie stays for the whole session, so it would never be small again
        foreach (bool original in new[] { false, true })
        {
            Settings.OriginalInventory = original;
            Settings.TouchWindows = TouchOptions.Mode.On;
            yield return Settle;
            MessageBoxQueue.ShowWithCallback("Phone windows?", 1, (_, _) => true);
            yield return Settle;
            Check(Asked() is { Dimmed: true } m && m.IsNative != original && m.Fitted != null == original, "the message box is not large before the option goes off");
            Settings.TouchWindows = TouchOptions.Mode.Off;
            yield return Settle;
            MessageBoxQueue.ShowWithCallback("Phone windows too?", 1, (_, _) => true);
            yield return Settle;
            Check(Asked() is { Fitted: null, Dimmed: false } n && n.IsNative != original && (original || MessageBoxLayer.NativeWindow.Phone == null),
                "turned off, a second message box still has the place of the large one");
            MessageBoxQueue.Clear(0);
            yield return Settle;
        }
        Settings.OriginalInventory = false;
        GetTree().Root.Size = new Vector2I(1280, 720);
        yield return Settle;
        Settings.OriginalInventory = true;
        Call("OpenGameOption", 0);
        yield return Settle;
        options = Of<GameOptionController>();
        Check(options is { Fitted: null, Dimmed: false, Host.Controller.DragTaken: null } && Box(options) == pc, "turned off, the options are not as at a desktop");
        Settings.OriginalInventory = false;
    }

    /// <summary>A guide's text tip is up and each of a phone's pages opens over it: nothing of the guide is over the page, the first back
    /// key closes the page and not the unseen tip, and the tip is back after it. The quests in the corner lie under every page.</summary>
    IEnumerable<int> GuideUnderPages()
    {
        const int Tip = 10080;
        object Of(string name) => typeof(HudScene).GetField(name, Private)!.GetValue(hud);
        static int LayerOf(Node n) { while (n != null && n is not CanvasLayer) n = n.GetParent(); return (n as CanvasLayer)?.Layer ?? 0; }
        // of one canvas the later node is drawn over the earlier one
        static bool Over(Node a, Node b) => LayerOf(a) != LayerOf(b) ? LayerOf(a) > LayerOf(b) : a.IsGreaterThan(b);
        bool MenuOpen() => Of("popupMenu") is PopupMenuController { IsClosed: false };
        // no session here: the window over an empty bank, as in a banker's talk (out of one it asks before it closes)
        void OpenBank()
        {
            var tables = ((Ms2.Ui.UiModel)Of("hudModel")).Tables;
            var book = new StorageBook { MaxExtended = () => tables.StoreExpandMaxSlotCount, MaxStackOf = _ => 1000 };
            book.Apply(new StorageMessage.Begin(0, 0));
            Call("ShowStoreWindow", new StoreDialogController { Book = book, IsTalking = () => true, Sender = new StorageSender(book) { Send = _ => { } } });
        }
        void OpenMenu()
        {
            var c = (PopupMenuController)Call("EnsurePopupMenu");
            c.Party ??= new Ms2.Net.Packets.PartyBook();
            c.WorldToMovie = _ => (900, 500);
            c.PlayerInField = _ => true;
            c.OpenOnFieldPc(77, 2, new PopupMenuTarget { Name = "Archer", CharacterId = 4002, Alive = true });
        }
        if (Of("guideEvent") is not MovieDialog guide || hud.GuideEvent is not { Loaded: true } tips) { Check(false, "no guide"); yield break; }
        while (tips.SkipTextTip()) yield return 1;
        yield return 80;
        tips.QueueOrShowTextTip(Tip, Tip);
        yield return 5;
        Check(tips.IsTextTipShowing && !guide.Folded, "the guide's tip does not show with no page open");
        foreach (var (name, open) in new (string, Action)[]
        {
            ("the bag", () => Call("OpenInventory")), ("the shop", () => Call("OpenShop")), ("the bank", OpenBank),
            ("the enchant window", () => Call("OpenItemEnchantShot")), ("the skills", () => Call("OpenSkillBook")),
            ("the quests", () => Call("ToggleQuestLog")), ("the map", () => Call("ToggleWorldMap")), ("the player menu", OpenMenu),
            ("the mailbox", () => Call("ToggleMail")), ("the letter page", () => Call("OpenMailSendShot")),
            ("the friends", () => Call("ToggleCommunity")),
            ("the question for a name", () => ((CommunityQueryController)Call("CommunityQuery")).OnQuery(0, 1)),
        })
        {
            open();
            yield return Settle;
            bool menu = MenuOpen();
            Check(menu ? name == "the player menu" : PhoneWindows.HasScreen, $"{name} is not open over the guide");
            Check(guide.Folded && !tips.IsTextTipShowing, $"{name}: the guide's tip lies over it (folded {guide.Folded}, showing {tips.IsTextTipShowing})");
            var front = menu ? (MovieDialog)Of("popupMovie") : MovieDialog.Open.Last(d => d.Phone is { Shown: true } p && (p.Own || p.Form == WindowForm.Phone));
            var list = Of("questGuide") as MovieDialog;
            Check(list != null && Over(front, list), $"{name} (canvas {LayerOf(front)}) is not over the quests in the corner ({LayerOf(list)})");
            Shot("guide-" + name.Replace("the ", "").Replace(' ', '-'));
            yield return 1;
            // one that comes meanwhile waits behind it
            tips.QueueOrShowTextTip(Tip + 1, Tip + 1);
            yield return 5;
            Check(!tips.IsTextTipShowing, $"{name}: a tip that comes meanwhile shows");
            tips.AdvanceTextTip(Tip + 1);
            // the enchant window passes the key on (the end of its talk closes it), and the shop and the bank opened the bag beside them
            if (name == "the enchant window") front.Host.Controller.Close(); else Back();
            yield return Settle;
            if (name is "the shop" or "the bank" && PhoneWindows.HasScreen)
            {
                Check(front.Released || front.Host.Controller.IsClosed, $"{name}: the first back key closes nothing");
                Back();
                yield return Settle;
            }
            Check(!MenuOpen() && !PhoneWindows.HasScreen, $"{name}: the first back key does not close it");
            for (int i = 0; i < 40 && !tips.IsTextTipShowing; i++) yield return 5;
            Check(tips.IsTextTipShowing && !guide.Folded, $"{name}: the tip is not back after it");
        }
        Check(MovieDialog.Open.All(d => d.Host?.Controller is not SystemMenuController { IsClosed: false }), "a back key went on to the game menu");
        while (tips.SkipTextTip()) yield return 1;
    }

    MovieDialog OpenMap()
    {
        T Get<T>(string name) => (T)typeof(HudScene).GetField(name, Private)!.GetValue(hud);
        var map = new MovieDialog(Get<UiAssets>("assets"), new ItemTreasureMapDialogController(), Get<UiModel>("hudModel"), ScreenMode.PixelSize(GetWindow()));
        Get<Control>("uiRoot").AddChild(map);
        return map;
    }

    /// <summary>A shown piece of the dialogs' layers and lower that is drawn over the window, null with none (the cast bar is over every window).</summary>
    static string Over(MovieDialog window) =>
        window.GetParent().GetChildren().OfType<MovieDialog>().FirstOrDefault(d => d != window && !d.Released && d.IsVisibleInTree()
            && d.GetIndex() > window.GetIndex() && MovieDialog.LayerOf(d) is >= 0 and <= CommonDepth.Dialog)?.Host.Id;

    /// <summary>The object is a button of the movies' own kind, and a press on its middle reaches it.</summary>
    /// <summary>The message box on the screen, in the movie or drawn.</summary>
    static MovieDialog Asked()
    {
        var boxes = MessageBoxLayer.Instance?.Controller;
        if (boxes == null || MessageBoxQueue.IsIdle) return null;
        if (boxes.DrawnNative) return MessageBoxLayer.NativeWindow is { Current: not null } ? MessageBoxLayer.NativeLayer : null;
        return MessageBoxLayer.LayerMovie is { } m && As3View.Shows(m.Host?.Controller?.ShownPart) ? m : null;
    }

    /// <summary>The first button of the message box in pixels.</summary>
    static Rect2? YesOf(MovieDialog box)
    {
        if (box.IsNative)
        {
            var w = MessageBoxLayer.NativeWindow;
            if (w.Laid?.Find(BoxItem.Button, 0) is not { } b) return null;
            var (x, y) = w.PlaceOf(w.Current);
            return Px(box, x + b.X * w.Scale, y + b.Y * w.Scale, b.Width * w.Scale, b.Height * w.Scale);
        }
        return All(box.Host.Controller.ShownPart).OfType<AsContainer>().FirstOrDefault(o => Px(box, o).Size is { X: > 0 } s && s.X < Box(box).Size.X / 2 && IsButton(box, o)) is { } yes
            ? Px(box, yes) : null;
    }

    static bool IsButton(MovieDialog d, AsDisplayObject o)
    {
        for (var k = o.Class; k != null; k = k.Super)
            if (k.Name.EndsWith("Button", StringComparison.Ordinal))
                return WindowTargets.TargetAt(d.Player, d.Host.Controller.ShownPart, Mid(o).X, Mid(o).Y) == o;
        return false;
    }

    static Vector2 Mid(AsDisplayObject o) { var b = o.GetBounds(null); return new((float)(b.X + b.W / 2), (float)(b.Y + b.H / 2)); }
}

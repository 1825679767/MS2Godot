using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Godot;
using Ms2.Formats.Options;
using Ms2.Net.Packets;
using Ms2.Quest;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using Ms2.Ui.Pad;
using Ms2.Ui.Shop;
using Ms2Godot.Movement;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Display check (res://tests/pad_windows.tscn; args after `--`: --size WxH, --shot-dir DIR, --pad-shot-model NAME, --text PERCENT, --part 1..9): the windows drawn
/// by the engine, opened, used and closed with a pad alone in a HudScene without a session. After the setup only
/// InputEventJoypadButton and InputEventJoypadMotion are sent, but for the one mouse move that has to hide the mark. Each window leaves
/// shots, and the mark, the labels and the list are measured: whole and on the screen at every place. Quits with 0 when every step holds.
/// </summary>
public partial class PadWindowsCheck : Node
{
    public override void _Ready()
    {
        var size = new Vector2I(1280, 720);
        if (Arg("--size")?.Split('x') is [var w, var h]) size = new Vector2I(int.Parse(w), int.Parse(h));
        ScreenMode.ApplyRequest(new WindowRequest(false, false, size.X, size.Y));
        MoveInput.GamePad = true;
        Settings.TextSize = int.Parse(Arg("--text") ?? "100");
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new PadWindowsDriver { Name = "PadWindowsDriver" });
        GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
    }

    public static string Arg(string name) => OS.GetCmdlineUserArgs().SkipWhile(a => a != name).Skip(1).FirstOrDefault();
}

public partial class PadWindowsDriver : Node
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    readonly List<string> fails = new(), asked = new();
    string shotDir;
    HudScene hud;
    int shot;

    void Check(bool ok, string what)
    {
        GD.Print($"pad windows {(ok ? "ok" : "FAIL")}: {what}");
        if (!ok) fails.Add(what);
    }

    async Task Frames(int n) { for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
    async Task Seconds(double s) => await ToSignal(GetTree().CreateTimer(s), SceneTreeTimer.SignalName.Timeout);
    async Task<bool> Until(Func<bool> done, double seconds = 5)
    {
        for (ulong end = Time.GetTicksMsec() + (ulong)(seconds * 1000); Time.GetTicksMsec() < end; await Frames(1)) if (done()) return true;
        return done();
    }
    T Field<T>(string name) where T : class => typeof(HudScene).GetField(name, Private)?.GetValue(hud) as T;
    void Set(string name, object value) => typeof(HudScene).GetField(name, Private)!.SetValue(hud, value);
    object Call(string name, params object[] args) => typeof(HudScene).GetMethod(name, Private)!.Invoke(hud, args);

    // ---- what the mark, the labels and the list take of the screen

    string Drawn()
    {
        if (View is not { Visible: true } v) return "";
        var screen = GetViewport().GetVisibleRect().Grow(1);
        var wrong = new List<string>();
        void On(string what, Rect2 box) { if (box.Size.X > 0 && !screen.Encloses(box)) wrong.Add($"{what} {box}"); }
        On("mark", v.Mark);
        On("labels", v.LabelBox);
        On("list", v.MenuBox);
        if (!v.Whole) wrong.Add("words cut");
        if (v.Labels.Count == 0) wrong.Add("no labels");
        if (v.MenuBox.Size.X > 0 && v.LabelBox.Intersects(v.MenuBox)) wrong.Add("the labels cover the list");
        if (v.Mark.Size.X > 0 && v.Labels.Count > 0 && v.LabelBox.Intersects(v.Mark)) wrong.Add($"the labels {v.LabelBox} cover the place {v.Mark}");
        return string.Join(", ", wrong);
    }

    /// <summary>Goes through the window by the d-pad and measures at each place.</summary>
    async Task Sweep(string what)
    {
        var wrong = new List<string>();
        var dear = new List<string>();
        var seen = new HashSet<(int, int)>();
        var tick = typeof(HudScene).GetMethod("TickPadFocus", Private)!.CreateDelegate<Action<PadInput, double>>(hud);
        void Tick() => tick(PadInput.Shared, 0.001);
        for (int i = 0; i < 72; i++)
        {
            await Press((i / 6 % 4) switch { 0 => Down, 1 => Right, 2 => Up, _ => i % 2 == 0 ? Left : Down });
            seen.Add((Focus.At.Kind, Focus.At.Index));
            if (Drawn() is { Length: > 0 } bad) wrong.Add($"{Where}: {bad}");
            Tick();
            if (Bytes(20, Tick) is > 0 and var bytes) dear.Add($"{Where}: {bytes / 20}");
        }
        Check(wrong.Count == 0, $"{what}: mark and labels whole and on the screen at {seen.Count} places{string.Concat(wrong.Distinct().Take(6).Select(w => "\n      " + w))}");
        Check(dear.Count == 0, $"{what}: a frame with the resting mark allocates nothing at any of them{string.Concat(dear.Distinct().Take(8).Select(w => "\n      " + w))}");
        await Held(what);
    }

    static long Bytes(int frames, Action frame)
    {
        long at = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < frames; i++) frame();
        return GC.GetAllocatedBytesForCurrentThread() - at;
    }

    /// <summary>A direction is held: the frames between two steps allocate nothing.</summary>
    async Task Held(string what)
    {
        var tick = typeof(HudScene).GetMethod("TickPadFocus", Private)!.CreateDelegate<Action<PadInput, double>>(hud);
        void Tick() => tick(PadInput.Shared, 0.02);
        foreach (var way in new[] { Down, Up })
        {
            Send(way, true);
            await Frames(2);
            Bytes(200, Tick);
            long steps = 0, between = 0, moved = 0;
            for (int i = 0; i < 200; i++)
            {
                int version = Focus.Version;
                long held = Bytes(1, Tick);
                if (Focus.Version == version) between += held; else { steps++; moved += held; }
            }
            Send(way, false);
            await Frames(3);
            Check(between == 0, $"{what}: {way} held: {between} bytes between the steps, {moved / Math.Max(1, steps)} a step ({steps})");
        }
    }

    async Task Shot(string name)
    {
        await Frames(3);
        if (Drawn() is { Length: > 0 } bad) Check(false, $"{name}: {bad}");
        if (shotDir == null) return;
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = GetViewport().GetTexture().GetImage();
        image?.SavePng(Path.Combine(shotDir, $"{++shot:00}-{name}.png"));
    }

    // ---- the pad

    static void Send(JoyButton b, bool down) => Input.ParseInputEvent(new InputEventJoypadButton { Device = 0, ButtonIndex = b, Pressed = down });
    async Task Press(params JoyButton[] buttons)
    {
        foreach (var b in buttons) { Send(b, true); await Frames(3); Send(b, false); await Frames(3); }
    }
    async Task Trigger(JoyAxis axis)
    {
        Input.ParseInputEvent(new InputEventJoypadMotion { Device = 0, Axis = axis, AxisValue = 1 }); await Frames(3);
        Input.ParseInputEvent(new InputEventJoypadMotion { Device = 0, Axis = axis, AxisValue = 0 }); await Frames(3);
    }
    async Task Stick(float y, double seconds)
    {
        Input.ParseInputEvent(new InputEventJoypadMotion { Device = 0, Axis = JoyAxis.RightY, AxisValue = y }); await Seconds(seconds);
        Input.ParseInputEvent(new InputEventJoypadMotion { Device = 0, Axis = JoyAxis.RightY, AxisValue = 0 }); await Frames(3);
    }
    const JoyButton Up = JoyButton.DpadUp, Down = JoyButton.DpadDown, Left = JoyButton.DpadLeft, Right = JoyButton.DpadRight;
    const JoyButton South = JoyButton.A, East = JoyButton.B, West = JoyButton.X, North = JoyButton.Y;

    PadFocus Focus => hud.PadWindowFocus;
    bool In<T>() where T : class => Focus is { Shown: true, Window: T };
    string Where => $"{Focus.Window?.GetType().Name ?? "none"} {Focus.At.Kind}.{Focus.At.Index} shown={Focus.Shown} list={(Focus.Menu.Open ? Focus.Menu.Lines[Focus.Menu.At].Label : "-")}";
    PadFocusView View => Field<PadFocusView>("padFocusView");
    string Labels => View is { Visible: true } v ? string.Join(" | ", v.Labels.Select(l => l.Sign + ": " + l.Word)) : "";

    /// <summary>Walks the focus to a place by the d-pad: down or up to its row, then along it.</summary>
    async Task<bool> Walk(int kind, int index, int most = 60)
    {
        var parts = new PadParts();
        for (int i = 0; i < most && !Focus.At.Is(kind, index); i++)
        {
            parts.Clear();
            Focus.Window.ListPlaces(parts);
            if (parts.Find(kind, index) is not (>= 0 and var at)) return false;
            double dx = parts[at].MiddleX - Focus.At.MiddleX, dy = parts[at].MiddleY - Focus.At.MiddleY;
            var before = Focus.At;
            bool along = Math.Abs(dy) < 12;
            await Press(along ? dx > 0 ? Right : Left : dy > 0 ? Down : Up);
            if (Focus.At == before) await Press(along ? dy > 0 ? Down : Up : dx > 0 ? Right : Left);
        }
        return Focus.At.Is(kind, index);
    }

    public override async void _Ready()
    {
        shotDir = PadWindowsCheck.Arg("--shot-dir");
        if (shotDir != null) Directory.CreateDirectory(shotDir);
        try { await Run(); }
        catch (Exception e) { Check(false, e.ToString()); }
        GD.Print(fails.Count == 0 ? "pad windows: OK" : $"pad windows: FAIL ({fails.Count})");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    static readonly int[] Gear = { 11400003, 11400012, 11400014, 11500006, 11600002, 11700027, 15100002, 15100005, 15300005, 11500399, 11300009, 15500003 };

    void FillBag()
    {
        var book = new ItemBook { TabOf = _ => 0, BaseSlots = Ms2Godot.Net.BagSlotTable.Load(Field<UiAssets>("assets").Packs) };
        var items = Field<UiModel>("hudModel").Tables.Items;
        book.Apply(new ItemMessage.LoadTab(0, Gear.Where(id => items.Get(id) != null).Take(8)
            .Select((id, i) => new EquipItem { Id = id, Uid = 1001 + i, InventorySlot = (short)i, Amount = 1, Rarity = 1 + i % 4 }).ToList()));
        Set("offlineBook", book);
        Set("offlineInventory", new InventoryView(book)
        {
            RequestMove = (uid, slot) => asked.Add($"move {uid} {slot}"), RequestEquip = (uid, _, _) => asked.Add($"equip {uid}"), RequestSort = (tab, _) => asked.Add($"sort {tab}"),
        });
    }

    async Task Run()
    {
        for (int i = 0; i < 1200 && (hud = GetTree().CurrentScene as HudScene) == null; i++) await Frames(1);
        await Until(() => Field<UiModel>("hudModel")?.ItemSlotSources != null, 60);
        await Seconds(2);
        foreach (var (task, prepare) in new[] { ("bagArtStarted", "PrepareBagArt"), ("shopArtStarted", "PrepareShopArt"), ("skillArtStarted", "PrepareSkillArt") })
        {
            if (Field<Task>(task) == null) Call(prepare);
            if (Field<Task>(task) is { } art) await art;
        }
        FillBag();
        // the parts stand alone, so some of them may run beside each other
        var parts = new Func<Task>[] { async () => { await Bag(); await Shop(); }, async () => { await Character(); await Box(); await Mouse(); await Skills(); },
            async () => { await Quests(); await Map(); await Options(); }, async () => { await Bank(); await Mail(); await Friends(); }, Trade, Market, Guild, Enchant, Party };
        int only = int.Parse(PadWindowsCheck.Arg("--part") ?? "0");
        if (only > 1)
        {
            // the pad is in use, as after the first part
            await Press(Right);
            await Until(In<BagWindowHost>);
            await Seconds(0.6);
            await Closed("the bag");
        }
        for (int i = 0; i < parts.Length; i++) if (only == 0 || only == i + 1) await parts[i]();
    }

    async Task Mail()
    {
        var book = new MailBook((MailTexts)Call("MailTexts"));
        foreach (var m in MailFixture.Letters(30)) book.AddIfNew(m);
        typeof(HudScene).GetField("offlineMails", BindingFlags.Static | BindingFlags.NonPublic)!.SetValue(null, book);
        Call("OpenMail");
        var sent = new List<string>();
        MessageBoxData box = null;
        var c = Field<MailListController>("mail");
        c.Send = p => sent.Add(p.GetType().Name);
        c.ShowBox = d => box = d;
        book.Apply(new MailMessage.EndList(), true, MailFixture.Now);
        Check(await Until(In<MailWindowHost>), "the mailbox has the focus: " + Where);
        if (Focus.Window is not MailWindowHost host) return;
        await Seconds(1);
        Check((MailSpot)Focus.At.Kind == MailSpot.Row, "on a letter: " + Where);
        await Shot("mail");
        await Press(South);
        await Seconds(0.5);
        Check(host.Window.Letter != null, "confirm opens it: " + Where);
        await Press(Down, South);
        await Seconds(0.5);
        await Shot("mail-letter");
        await Press(North);
        Check(Focus.Menu.Open, "its list: " + string.Join(", ", Focus.Menu.Lines.Select(l => l.Label)));
        await Shot("mail-list");
        await Press(East);
        // out of the rows, which go on from page to page, into the letter
        for (int i = 0; i < 4 && (MailSpot)Focus.At.Kind == MailSpot.Row; i++) await Press(Right);
        Check(await Walk((int)MailSpot.Remove, 0), "the button that deletes: " + Where);
        sent.Clear();
        await Press(South);
        await Seconds(0.5);
        Check(sent.Count == 0 && (box != null || Focus.Menu.Open), $"deleting is asked: {box?.Msg} {Where}");
        if (Focus.Menu.Open) await Press(East);
        await Sweep("mail");
        await Closed("the mailbox");
    }

    async Task Options()
    {
        GameOptions.GamePad.Use = true;      // the key cells read the pad only then
        Call("OpenGameOption", 0);
        Check(await Until(In<OptionWindowHost>), "the options have the focus: " + Where);
        if (Focus.Window is not OptionWindowHost host) return;
        var w = host.Window;
        await Seconds(1);
        Check((OptionSpot)Focus.At.Kind == OptionSpot.Row, "on a row: " + Where);
        await Shot("options");
        var page = w.Page;
        await Trigger(JoyAxis.TriggerRight);
        Check(w.Page != page && w.Page.Group == page.Group, "the right trigger: the next page: " + Where);
        await Press(JoyButton.RightShoulder);
        Check(w.Page.Group != page.Group, "the right shoulder: the next button of the bar: " + Where);
        async Task<bool> To(Func<OptionControl, bool> which)
        {
            foreach (var g in w.Form.Groups)
                foreach (var s in g.Sheets)
                {
                    if (!g.Enabled || !s.Listed || !w.Form.Open(s) || w.OnKeys) continue;
                    await Frames(3);
                    for (int i = 0; i < w.Rows.Count; i++)
                        if (w.Rows[i].Takes && which(w.Rows[i])) return await Walk((int)OptionSpot.Row, i);
                }
            return false;
        }
        Check(await To(c => c.Kind == OptionKind.Slider && c.Value > c.Min), "a slider: " + Where);
        var slider = w.Rows[Focus.At.Index];
        float was = slider.Value;
        await Press(Left);
        Check(slider.Value < was && w.Rows[Focus.At.Index] == slider, $"left moves it: {was} to {slider.Value}");
        Check(Labels.Contains("Adjust: "), "labels: " + Labels);
        await Shot("options-slider");
        Check(await To(c => c.Kind == OptionKind.Drop && c.Items.Count > 1), "a list: " + Where);
        await Press(South);
        await Seconds(0.5);
        Check(w.MenuOpen && (OptionSpot)Focus.At.Kind == OptionSpot.MenuRow, "confirm opens it: " + Where);
        await Shot("options-list");
        await Press(East);
        Check(!w.MenuOpen && In<OptionWindowHost>() && (OptionSpot)Focus.At.Kind == OptionSpot.Row, "cancel closes the list only: " + Where);
        // a pad's key: the button that began the edit is not the key
        foreach (var g in w.Form.Groups) foreach (var s in g.Sheets) if (g.Enabled && s.Listed && !w.OnKeys) w.Form.Open(s.IsKeys ? s : w.Page);
        await Frames(3);
        int cell = -1;
        for (int i = 0; i < w.Page.KeyRows.Count && cell < 0; i++) if (OptionForm.Unlocked(w.Page.KeyRows[i], 2)) cell = i * 4 + 2;
        Check(w.OnKeys && cell >= 0 && await Walk((int)OptionSpot.Cell, cell), "a key's cell: " + Where);
        Send(South, true);
        await Seconds(0.5);
        Check(w.Form.Cell != null, "it waits while the button is still held");
        Send(South, false);
        await Frames(5);
        Check(w.Form.Cell != null && View is not { Visible: true }, "and after it, without the mark");
        // a button that has an action already: the original asks whether it is replaced, and here it is not
        await Press(West);
        await Seconds(0.8);
        await Shot("options-key-question");
        for (int i = 0; i < 3 && w.Form.Cell != null; i++) { await Press(East); await Seconds(0.8); }
        Check(w.Form.Cell == null, "a button ends the edit: " + Where);
        Check(await Until(In<OptionWindowHost>), "the focus is back: " + Where);
        await Shot("options-keys");
        await Sweep("options, keys");
        foreach (var g in w.Form.Groups) if (g.Own && g.Enabled) { w.Form.Open(g); break; }
        await Frames(5);
        await Sweep("options, rows");
        // what was changed here is not kept
        w.Form.SetApplyEnabled(false);
        await Closed("the options");
    }

    async Task Friends()
    {
        CommunityWindowDriver.Fill(hud, false);
        Call("OpenCommunity");
        Check(await Until(In<CommunityWindowHost>), "the friends window has the focus: " + Where);
        if (Focus.Window is not CommunityWindowHost host) return;
        await Seconds(1);
        Check((CommunityPart)Focus.At.Kind == CommunityPart.Row, "on a player: " + Where);
        while (host.Window.Model.Tab != CommunityModel.Friends && host.Window.Model.Tab < host.Window.Model.TabCount - 1) await Press(JoyButton.RightShoulder);
        for (int i = 0; i < 8 && (CommunityPart)Focus.At.Kind != CommunityPart.Row; i++) await Press(Down);
        await Shot("friends");
        await Press(South);
        Check(Focus.Menu.Open && Focus.Menu.Lines.Count > 1, $"the player's list on tab {host.Window.Model.Tab}: " + string.Join(", ", Focus.Menu.Lines.Select(l => l.Label)));
        await Shot("friends-list");
        await Press(East);
        var c = Field<CommunityController>("community");
        var sent = new List<string>();
        c.Send = p => sent.Add(p.GetType().Name);
        while (host.Window.Model.Tab != CommunityModel.Requests && host.Window.Model.Tab < host.Window.Model.TabCount - 1) await Press(JoyButton.RightShoulder);
        await Seconds(0.5);
        Check((CommunityPart)Focus.At.Kind == CommunityPart.Row, "on a request: " + Where);
        await Press(South, Down, South);
        await Seconds(0.5);
        Check(Focus.Menu.Open && Focus.Menu.At == 0 && sent.Count == 0, "declining is asked: " + Where);
        await Shot("friends-question");
        await Press(South);
        Check(!Focus.Menu.Open && sent.Count == 0, "and begins on no: " + string.Join(", ", sent));
        await Sweep("friends");
        await Closed("the friends window");
    }

    /// <summary>A page of the original's opened from the bag (the enchant button's choice, which needs a session): the mark and the tooltip are
    /// gone while it is open and back at the same slot after it, but not when another window has the mark by then.</summary>
    async Task Beside()
    {
        var at = Focus.At;
        bool open = true;
        hud.PadFocusAside(() => open);
        await Seconds(0.5);
        Check(Focus.Window == null && View is not { Visible: true }, "a page over the bag has no mark beside it: " + Where);
        await Press(Down);
        Check(await Until(In<SkillWindowHost>), "another window opened over them has the focus: " + Where);
        await Seconds(0.8);
        await Press(East);
        await Seconds(1);
        Check(Focus.Window == null && View is not { Visible: true }, "closed, it leaves none in the bag under the page: " + Where);
        open = false;
        await Seconds(0.5);
        Check(In<BagWindowHost>() && Focus.At.Is(at.Kind, at.Index), $"the page closed, the mark is back at {at.Kind}.{at.Index}: {Where}");
        open = true;
        hud.PadFocusAside(() => open);
        await Press(JoyButton.RightStick);
        Check(In<BagWindowHost>(), "the player can have it back before that: " + Where);
        await Press(Right);
        var moved = Focus.At;
        open = false;
        await Seconds(0.3);
        Check(In<BagWindowHost>() && Focus.At.Is(moved.Kind, moved.Index), "and it stays where the player went: " + Where);
        await Press(Left);
    }

    async Task Bag()
    {
        await Press(Right);
        Check(await Until(In<BagWindowHost>), "the bag opens by the d-pad and has the focus: " + Where);
        await Seconds(0.8);
        Check(Focus.At.Is((int)BagPart.Slot, 0), "on its first slot: " + Where);
        await Press(Right, Right);
        Check(Focus.At.Is((int)BagPart.Slot, 2), "two to the right: " + Where);
        await Seconds(0.5);
        await Shot("bag");
        Check(Labels.Contains("Confirm: ") && Labels.Contains("Lift: "), "labels: " + Labels);
        await Press(North);
        Check(Focus.Menu.Open, "the item's list: " + string.Join(", ", Focus.Menu.Lines.Select(l => l.Label)));
        await Shot("bag-list");
        await Press(East);
        Check(!Focus.Menu.Open && In<BagWindowHost>(), "cancel closes the list only: " + Where);
        await Beside();
        await Press(West, Down, Right);
        Check(Focus.Lifted != null, "an item is carried");
        await Shot("bag-carried");
        asked.Clear();
        await Press(South);
        Check(asked.Count == 1 && asked[0].StartsWith("move 1003 "), "and put down: " + string.Join(", ", asked));
        await Press(West, East);
        Check(Focus.Lifted == null && In<BagWindowHost>(), "cancel puts it back");
        int tab = ((BagWindowHost)Focus.Window).Window.SelectedTab;
        await Press(JoyButton.RightShoulder);
        Check(((BagWindowHost)Focus.Window).Window.SelectedTab == tab + 1, "the right shoulder: the next tab");
        await Press(JoyButton.LeftShoulder);
        Check(await Walk((int)BagPart.Search, 0), "the search field: " + Where);
        await Press(South);
        Check(await Until(Ms2.Ui.InputBlock.TextFieldFocused), "confirm types into it");
        await Press(East);
        Check(await Until(() => !Ms2.Ui.InputBlock.TextFieldFocused()) && In<BagWindowHost>(), "cancel ends the typing, the bag stays: " + Where);
        await Sweep("bag");
        bool cast = Field<GameMenuController>("gameMenu") != null;
        await Press(East);
        Check(await Until(() => Focus.Window == null) && !PadInput.Shared.WindowFocus && cast, "cancel closes the bag: " + Where);
        await Seconds(0.6);
        await Shot("closed");
        Check(View is not { Visible: true }, "and nothing is left on the screen");
    }

    static ShopProduct[] Products() => Gear.Concat(Gear).Select((id, i) => new ShopProduct
    {
        Serial = i + 1, ItemId = id, Rarity = 1, Currency = 0, Price = (uint)(100 + 10 * i), OriginalPrice = (uint)(100 + 10 * i), Count = 1, Categories = "CL",
    }).ToArray();

    async Task Shop()
    {
        var products = Products();
        Field<UiModel>("hudModel").Player.Mesos = 1_000_000;
        Call("ShowShop", new ShopInfo
        {
            NpcId = 11000004, ShopId = 106, ShopType = 0, ResetTime = DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 3000, ProductCount = (ushort)products.Length, TabShopId = 5,
            ResetEnable = true, ResetPrice = 1000, Icon = "equip",
        }, products);
        var c = Field<ShopController>("shop");
        var sent = new List<string>();
        c.Send = p => sent.Add(p.GetType().Name);
        Check(await Until(In<ShopWindowHost>), "the shop has the focus: " + Where);
        await Seconds(1);
        Check((ShopPart)Focus.At.Kind == ShopPart.Cell, "on a product: " + Where);
        await Press(Down, Right);
        await Seconds(0.5);
        await Shot("shop");
        var window = ((ShopWindowHost)Focus.Window).Window;
        for (int i = 0; i < 10 && window.FirstCell == 0; i++) await Press(Down);
        Check((ShopPart)Focus.At.Kind == ShopPart.Cell && window.FirstCell > 0, "the list scrolls along: " + Where);
        await Stick(-1, 1.5);
        Check(window.FirstCell == 0, "and back with the right stick: " + Where);
        // the original asks for what it finds dear; what it sells with the click alone the pad's own list asks for
        bool Asked() => Focus.Menu.Open || In<MessageBoxWindowHost>();
        await Press(South);
        await Seconds(0.8);
        Check(Asked() && sent.Count == 0, "a purchase is asked: " + Where);
        await Shot("shop-question");
        await Press(South);
        await Seconds(0.8);
        Check(!Asked() && In<ShopWindowHost>() && sent.Count == 0, "it begins on no, which buys nothing: " + Where);
        await Press(South);
        await Seconds(0.8);
        await Press(Focus.Menu.Open ? Down : Left);
        Send(South, true); await Seconds(1); Send(South, false); await Frames(3);
        Check(sent.Count == 1, "yes, held for a second, buys once: " + string.Join(", ", sent));
        c.ReadPurchaseResult(new ShopPurchaseResult(11400003, 1, 1, 1, false));
        await Seconds(0.8);
        // the bag stands beside the shop: the item's main click sells
        if (Field<MovieDialog>("inventoryMovie")?.Host?.Entity == null) Call("OpenInventory");
        await Seconds(0.8);
        if (!In<BagWindowHost>()) await Press(JoyButton.RightStick);
        Check(In<BagWindowHost>(), "the bag beside the shop: " + Where);
        await Seconds(0.5);
        Check(Labels.Contains("Window: "), "labels with two windows: " + Labels);
        await Shot("shop-bag");
        await Sweep("shop and bag");
        await Press(JoyButton.RightStick, JoyButton.RightStick);
        await Press(East);
        await Until(() => Focus.Window == null, 2);
        for (int i = 0; i < 4 && Focus.Window != null; i++) { await Press(East); await Seconds(0.6); }
        Check(Focus.Window == null, "all closed: " + Where);
    }

    async Task Character()
    {
        Call("OpenMyInfo");
        Check(await Until(In<CharacterWindowHost>), "the character window has the focus: " + Where);
        await Seconds(1.2);
        await Press(Down);
        await Seconds(0.5);
        await Shot("character");
        var w = ((CharacterWindowHost)Focus.Window).Window;
        int tab = w.SelectedTab;
        await Press(JoyButton.RightShoulder);
        Check(w.SelectedTab != tab, "the right shoulder: the next tab");
        await Press(JoyButton.LeftShoulder);
        await Shot("character-back");
        await Sweep("character");
    }

    sealed class Answers : IMessageBoxListener
    {
        public readonly List<int> Got = new();
        public bool OnMessageBox(MessageBoxController sender, int button, string tag) { Got.Add(button); MessageBoxQueue.Next(); return true; }
    }

    async Task Box()
    {
        var l = new Answers();
        var box = MessageBoxQueue.Create(0x11, Field<UiModel>("hudModel").Tables.Common(0x28c), l, "tag");
        box.SetButtonLabelIds(0x47e, 0x476, 0);
        MessageBoxQueue.Show(box);
        Check(await Until(In<MessageBoxWindowHost>), "a question takes the focus: " + Where);
        await Seconds(0.8);
        await Shot("question");
        Check(!Labels.Contains("Window: "), "labels: " + Labels);
        await Press(South);     // it stands on the answer that sells nothing
        Check(await Until(() => l.Got.Count > 0) && l.Got.SequenceEqual(new[] { 1 }), "answered once: " + string.Join(",", l.Got));
        Check(await Until(In<CharacterWindowHost>), "and the focus is back: " + Where);
    }

    async Task Mouse()
    {
        var at = GetViewport().GetVisibleRect().Size / 2;
        Input.ParseInputEvent(new InputEventMouseMotion { Position = at, GlobalPosition = at, Relative = new Vector2(3, 0) });
        await Frames(2);
        Check(!Focus.Shown && View is not { Visible: true } && !PadInput.Shared.WindowFocus, "the mouse hides the mark at once");
        await Shot("mouse");
        var place = Focus.At;
        await Press(Right);
        Check(Focus.Shown && Focus.At == place, "the pad's next press only brings it back: " + Where);
        await Press(JoyButton.Back);
        Check(PadInput.Shared.CursorMode && !Focus.Shown, "the cursor mode has its own way");
        await Press(JoyButton.Back);
        Check(!PadInput.Shared.CursorMode, "and ends");
        await Press(Right);
        await Press(East);
        Check(await Until(() => Focus.Window == null), "closed: " + Where);
    }
    async Task Closed(string what)
    {
        await Press(East);
        Check(await Until(() => Focus.Window == null), what + " closes: " + Where);
        await Seconds(0.6);
    }

    async Task Skills()
    {
        Call("OpenSkillBook");
        Check(await Until(In<SkillWindowHost>), "the skill window has the focus: " + Where);
        if (Focus.Window is not SkillWindowHost host) return;
        await Seconds(1);
        Check((SkillPart)Focus.At.Kind == SkillPart.Skill, "on a skill: " + Where);
        await Press(Down);
        await Seconds(0.5);
        await Shot("skills");
        var w = host.Window;
        int at = Enumerable.Range(0, w.SkillCount).FirstOrDefault(i => w.Enabled(new(SkillPart.Next, i)), -1);
        if (at >= 0 && await Walk((int)SkillPart.Skill, at))
        {
            string level = w.Skill(at).Level;
            await Press(South);
            await Seconds(0.3);
            Check(w.Skill(at).Level != level, $"confirm gives it a point: {level} to {w.Skill(at).Level}");
            await Press(North);
            Check(Focus.Menu.Open, "its list: " + string.Join(", ", Focus.Menu.Lines.Select(l => l.Label)));
            await Shot("skills-list");
            for (int i = 0; i < 6 && Focus.Menu.Lines[Focus.Menu.At].Label != "-1"; i++) await Press(Down);
            await Press(South);
            await Seconds(0.3);
            Check(!Focus.Menu.Open && w.Skill(at).Level == level, "and its list takes it back: " + w.Skill(at).Level);
        }
        await Sweep("skills");
        await Closed("the skill window");
    }

    static readonly string[] EveryButton = { "giveup", "gotoNpc" };

    async Task Quests()
    {
        Call("OpenQuestLog", 0); await Frames(5);
        var log = Field<QuestDialogController>("questLogSide");
        log.Log.State = QuestShotState.Played(log.Log.Table, 45);
        log.Detail.Buttons = (_, _) => EveryButton;
        (log.OpenTab, log.OpenSubTab) = (0, 1);
        Call("OpenQuestLog", 0);
        await Seconds(1);       // the first one leaves
        Check(await Until(In<QuestWindowHost>), "the journal has the focus: " + Where);
        if (Focus.Window is not QuestWindowHost host) return;
        var w = host.Window;
        for (int i = 0; i < 12 && w.Id == 0; i++)
        {
            await Press(Down);
            if ((QuestSpot)Focus.At.Kind == QuestSpot.Row && w.Row(Focus.At.Index).Renderer == QuestWindowState.QuestRow) await Press(South);
        }
        Check(w.Id != 0, "a quest is chosen: " + Where);
        await Seconds(0.5);
        await Shot("quests");
        for (int i = 0; i < 8 && (QuestSpot)Focus.At.Kind is not (QuestSpot.Goal or QuestSpot.Reward or QuestSpot.Link or QuestSpot.Detail or QuestSpot.Action); i++) await Press(Right);
        await Seconds(0.5);
        await Shot("quests-detail");
        for (int i = 0; i < 30 && (QuestSpot)Focus.At.Kind != QuestSpot.Action; i++) await Press(Down);
        Check((QuestSpot)Focus.At.Kind == QuestSpot.Action, "down to the buttons: " + Where);
        await Press(South);
        Check(Focus.Menu.Open && Focus.Menu.At == 0 || In<MessageBoxWindowHost>(), "giving up is asked: " + Where);
        await Shot("quests-question");
        await Press(East);
        await Seconds(0.6);
        int tab = w.Tab, list = w.SubTab;
        await Press(JoyButton.RightShoulder);
        await Trigger(JoyAxis.TriggerRight);
        Check(w.Tab != tab && w.SubTab != list, $"the next tab and the next list: {w.Tab} {w.SubTab}");
        await Sweep("quests");
        await Closed("the journal");
    }

    async Task Map()
    {
        Call("OpenWorldMap", null, false);
        Check(await Until(In<WorldMapWindowHost>, 10), "the world map has the focus: " + Where);
        if (Focus.Window is not WorldMapWindowHost host) return;
        await Seconds(1.2);
        var w = host.Window;
        Check(w.FieldOf(new((WorldMapSpot)Focus.At.Kind, Focus.At.Index)) is { Self.Length: > 0 }, "on the player's field: " + Where);
        await Shot("map");
        double x = w.View.X, y = w.View.Y;
        for (int i = 0; i < 12 && w.View.X == x && w.View.Y == y; i++) await Press(Left);
        Check(w.View.X != x || w.View.Y != y, "the map goes along: " + Where);
        await Seconds(0.5);
        await Shot("map-left");
        await Press(North);
        Check(Focus.Menu.Open, "the field's list: " + string.Join(", ", Focus.Menu.Lines.Select(l => l.Label)));
        await Shot("map-list");
        await Press(East);
        double scale = w.View.Scale;
        await Stick(1, 0.4);
        await Seconds(0.5);
        Check(w.View.Scale < scale, "the right stick makes it smaller");
        await Press(South);
        await Seconds(0.5);
        await Shot("map-small");
        await Sweep("map");
        await Closed("the world map");
    }

    async Task Bank()
    {
        var tables = Field<UiModel>("hudModel").Tables;
        var book = new StorageBook { MaxExtended = () => tables.StoreExpandMaxSlotCount, MaxStackOf = _ => 1000 };
        var c = new StoreDialogController { Book = book };
        book.Apply(new StorageMessage.Begin(0, 0));
        book.Apply(new StorageMessage.Currency(1234567));
        for (int i = 0; i < 6; i++) book.Apply(new StorageMessage.Add(0, new EquipItem { Id = Gear[i], Uid = 5001 + i, InventorySlot = (short)i, Amount = 1, Rarity = 1 + i % 4 }));
        var sent = new List<string>();
        c.Sender = new StorageSender(book)
        {
            Send = p => sent.Add(p.GetType().Name), Notify = _ => { }, InventoryMeso = () => 5000, CanMove = _ => true,
            FindInventoryItem = uid => Field<InventoryView>("offlineInventory")?.FindByUid(uid),
            DepositMax = () => tables.StoreDepositMax, WithdrawMax = () => tables.StoreWithdrawMax,
        };
        c.InventoryBag = () => Field<InventoryView>("offlineInventory");
        typeof(HudScene).GetMethod("ShowStoreWindow", Private, new[] { typeof(StoreDialogController) })!.Invoke(hud, new object[] { c });
        Check(await Until(() => Focus.Window != null, 10), "the bank or the bag beside it has the focus: " + Where);
        await Seconds(1);
        for (int i = 0; i < 3 && !In<StoreWindowHost>(); i++) await Press(JoyButton.RightStick);
        Check(In<StoreWindowHost>() && (StorePart)Focus.At.Kind == StorePart.Slot, "the bank: " + Where);
        await Press(Right);
        await Seconds(0.5);
        await Shot("bank");
        await Sweep("bank");
        await Walk((int)StorePart.Slot, 1);
        sent.Clear();
        await Press(South);
        Check(sent.SequenceEqual(new[] { nameof(StorageWithdrawRequest) }), "confirm takes the item out once: " + string.Join(", ", sent));
        await Press(East);
        Check(await Until(() => In<MessageBoxWindowHost>(), 5), "the bank asks before it closes, as the original does: " + Where);
        await Seconds(1);       // a box that has just come takes no answer yet
        await Press(South);
        Check(await Until(() => c.IsClosed, 5), "and closes: " + Where);
        await Seconds(0.6);
        Check(In<BagWindowHost>(), "the bag beside it stays and has the focus next: " + Where);
        for (int i = 0; i < 4 && Focus.Window != null; i++) { await Press(East); await Seconds(0.6); }
        Check(Focus.Window == null, "all closed: " + Where);
    }
}

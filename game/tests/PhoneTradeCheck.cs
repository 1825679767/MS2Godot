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
using Ms2.Ui.Items;
using Ms2.Ui.Phone;
using Ms2Godot.Ui;
using Ms2Godot.Ui.Native;

namespace Ms2Godot.Tests;

/// <summary>
/// Display check (res://tests/phone_trade.tscn; args after `--`: --size WxH, --text PERCENT, --shot-dir DIR; the density and the safe edges
/// come from MS2_TOUCH_DPI and MS2_TOUCH_SAFE): the trade in its layout for a phone, over a trade of its own and the bag of the fixture,
/// taken through its states with real presses. Each picture is measured (<see cref="PhoneMeasure"/>). Quits with 0 when every state holds.
/// </summary>
public partial class PhoneTradeCheck : Node
{
    public override void _Ready()
    {
        var size = new Vector2I(3120, 1440);
        if (MailWindowCheck.Arg("--size")?.Split('x') is [var w, var h]) size = new Vector2I(int.Parse(w), int.Parse(h));
        Settings.TextSize = int.Parse(MailWindowCheck.Arg("--text") ?? "100");
        ScreenMode.ApplyRequest(new WindowRequest(false, false, size.X, size.Y));
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new PhoneTradeDriver { Name = "PhoneTradeDriver", Wanted = size });
        GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
    }
}

public partial class PhoneTradeDriver : Node
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

    public Vector2I Wanted;
    readonly List<string> fails = new(), sent = new();
    string shotDir;
    int shot;
    HudScene hud;
    TradeBook book;

    void Check(bool ok, string what)
    {
        if (ok) return;
        fails.Add(what);
        GD.Print("phone trade FAIL: " + what);
    }

    async Task Frames(int n) { for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
    async Task Seconds(double s) => await ToSignal(GetTree().CreateTimer(s), SceneTreeTimer.SignalName.Timeout);
    T Field<T>(string name) where T : class => typeof(HudScene).GetField(name, Private)?.GetValue(hud) as T;
    object Call(string name, params object[] args) => typeof(HudScene).GetMethod(name, Private)!.Invoke(hud, args);

    TradeDialogController Trade => Field<TradeDialogController>("trade");
    PhoneTradeCanvas Canvas => Field<MovieDialog>("tradeMovie")?.View?.Native as PhoneTradeCanvas;
    PhonePlayerTradeWindow Win => Canvas?.Window;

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

    /// <summary>Presses a part of the window where it stands on the screen.</summary>
    async Task Tap(PhoneArea area, string name, int times = 1)
    {
        Win.Settle();
        if (area.Find(name) is not { } p) { Check(false, $"{name} is not there: {string.Join(", ", area.Parts.Select(q => q.Name))}"); return; }
        bool swipes = !area.Parts.Contains(p);
        if (swipes) { area.List.Show(p); Win.Mark(area); Win.Settle(); p = area.Find(name); }
        var b = swipes ? p.Box.Moved(area.List.View.X, area.List.View.Y - area.List.Scroll.Offset) : p.Box;
        var at = GetWindow().GetFinalTransform().AffineInverse() * new Vector2(b.X + b.W / 2f, b.Y + b.H / 2f);
        await Move(at);
        for (int i = 0; i < times; i++) { Button(at, true); await Frames(2); Button(at, false); await Frames(2); }
    }

    async Task Look(string name)
    {
        await Move(GetViewport().GetVisibleRect().End - Vector2.One);
        await Seconds(0.2);
        for (int i = 0; i < 300 && Win.Counting && Win.Note.Hidden && !Win.Trade.Adding; i++) await Frames(1);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = GetViewport().GetTexture().GetImage();
        if (shotDir != null) image.SavePng(Path.Combine(shotDir, $"{++shot:00}-{name}.png"));
        var c = PhoneMeasure.Of(Win, Canvas.Set.Ink, Canvas.Set.Art, image);
        GD.Print($"phone trade {name}: {c.Buttons} buttons, {c.Texts} texts, {c.Pictures} pictures, {c.Rows} rows, {c.Faults.Count} faults");
        foreach (var f in c.Faults.Where(f => Win.Note.Hidden || !f.Contains("something of it shows"))) Check(false, $"{name}: {f}");
    }

    int Sent(int mode) { int n = sent.Count(s => s.Contains($"Mode = {mode},")); sent.Clear(); return n; }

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
        GD.Print("phone trade: " + (fails.Count == 0 ? "OK" : $"FAIL {fails.Count}"));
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

    Item Offered(long uid, int id, uint count, int rank)
    {
        var item = Item.Create(Field<UiModel>("hudModel").Tables.Items.Get(id) ?? new ItemData { Id = id, SlotMax = 1000 }, rank);
        (item.Uid, item.Count) = (uid, count);
        return item;
    }

    void Open(string partner)
    {
        book = new TradeBook { Send = p => sent.Add(p.ToString()) };
        typeof(HudScene).GetField("offlineTrades", BindingFlags.Static | BindingFlags.NonPublic)!.SetValue(null, book);
        book.Begin(77, partner, "");
        var watch = Stopwatch.StartNew();
        long bytes = GC.GetAllocatedBytesForCurrentThread();
        Call("OpenTrade");
        GD.Print($"   cost: open {watch.Elapsed.TotalMilliseconds:0.0} ms {(GC.GetAllocatedBytesForCurrentThread() - bytes) / 1024} KB");
        Trade.OwnedMeso = () => 1_234_567_890;
        Trade.SummaryEnabled = () => false;
        Trade.OnStatus(StatusEvent.Meso);
        sent.Clear();
    }

    void Lay()
    {
        int[] ids = { 20000004, 11400003, 30000001, 11300009, 15300005 };
        for (int i = 0; i < 4; i++) Trade.SetTradeSlotItem(true, i, Offered(11 + i, ids[i], i == 0 ? 120u : 1, 1 + i));
        for (int i = 0; i < 2; i++) Trade.SetTradeSlotItem(false, i, Offered(21 + i, ids[4 - i], 1, 5 - i));
        Trade.SetSideMeso(1, 12_345);
        Trade.SetSideMeso(0, 250_000);
    }

    /// <summary>Something to trade in the bag of the fixture: a piece of gear and a stack.</summary>
    void Stock()
    {
        Call("OfflineInventory");
        var items = Field<ItemBook>("offlineBook");
        items.Apply(new ItemMessage.Add(new EquipItem { Id = 11400003, Uid = 2001, InventorySlot = 1, Amount = 1, Rarity = 3, Transfer = new() { Rule = 4 } }));
        items.Apply(new ItemMessage.Add(new EquipItem { Id = 30000001, Uid = 2002, InventorySlot = 1, Amount = 40, Rarity = 1, Transfer = new() { Rule = 4 } }));
    }

    /// <summary>The bag's slot that shows an item, on the tab where it is.</summary>
    async Task<int> SlotOf(long uid)
    {
        for (int t = 0; t < Win.Bag.Tabs.Count; t++)
        {
            for (int i = 0; i < Win.Bag.Slots; i++) if (Win.Bag.Controller.ShownUidAt(i) == uid) return i;
            Win.Bag.Pick(t);
            await Seconds(0.3);
        }
        for (int i = 0; i < Win.Bag.Slots; i++) if (Win.Bag.Controller.ShownUidAt(i) == uid) return i;
        Check(false, $"the bag shows item {uid}");
        return -1;
    }

    async Task Walk()
    {
        Stock();
        Open("Wanderer");
        await Seconds(1);
        Check(Win is { Bag: not null }, "the phone's page opens with the bag inside");
        // the name of the map stands over every window for a while
        await Seconds(5);
        foreach (var name in Canvas.Set.Art.Missing) Check(false, "no picture for " + name);
        await Look("empty");
        Lay();
        await Look("laid");

        // from the bag: a look at an item, then its button
        if (await SlotOf(2001) is >= 0 and var slot)
        {
            await Tap(Win.Goods, "slot " + slot);
            Check(Win.PopupName == "item", "a tap on an item of the bag shows it");
            await Look("bag-item");
            await Tap(Win.Popup, "put in", 2);
            Check(Sent(8) == 1, "its button puts it in once");
            Trade.RequestFailed(1);
        }
        if (await SlotOf(2002) is >= 0 and var stack)
        {
            await Tap(Win.Goods, "slot " + stack);
            await Tap(Win.Popup, "put in");
            Check(Win.PopupName == "number" && Sent(8) == 0, "a stack asks how many");
            await Look("count");
            await Tap(Win.Popup, "yes", 2);
            Check(Sent(8) == 1, "the number puts it in once");
            Trade.RequestFailed(1);
        }
        Win.Bag.Pick(0);
        await Seconds(0.4);
        await Tap(Win.Mine, "item 0");
        await Look("my-item");
        await Tap(Win.Popup, "take back", 2);
        Check(Sent(9) == 1, "it is taken back once");
        Trade.ClearTradeSlot(true, 0);
        await Seconds(0.4);
        await Tap(Win.Theirs, "item 0");
        await Look("their-item");
        await Tap(Win.Popup, "item ok");
        await Seconds(0.4);
        await Tap(Win.Mine, "mesos");
        await Look("number");
        await Tap(Win.Popup, "7");
        for (int i = 0; i < 5; i++) await Tap(Win.Popup, "0");
        await Tap(Win.Popup, "yes");
        await Seconds(0.4);
        int mesos = sent.Count(s => s.Contains("Mode = 10,"));
        Check(mesos == 1, $"the number is sent once: {string.Join("; ", sent)}");
        sent.Clear();

        await Tap(Win.Mine, "lock", 2);
        Check(Sent(11) == 1, "two taps lock once");
        Trade.SetLatch(true, true);
        await Look("mine-locked");
        Trade.SetLatch(true, false);
        Trade.SetTradeSlotItem(false, 1, Offered(29, 11300009, 1, 6));
        Trade.SetSideMeso(0, 200_000);
        await Look("changed-note");
        await Seconds(3.2);
        await Look("changed");
        Trade.SetLatch(true, true); Trade.SetLatch(false, true);
        await Look("both-locked");
        await Seconds(0.4);
        await Tap(Win.Mine, "confirm", 2);
        Check(Sent(13) == 1, "two taps confirm once");
        await Look("confirmed");

        // the window for another screen, and the desktop's, in the middle of the trade
        Call("ShowTradeWindow");
        await Seconds(0.6);
        Check(Win is { Bag: not null } w && w.Trade.BothLatched && w.Trade.ConfirmOut && w.Trade.ItemIn(TradeState.MySlots + 1) == 12, "the trade goes on in a new window");
        Settings.OriginalInventory = true;
        Call("ShowNativeParts");
        await Seconds(1);
        Check(Trade is { Native: null, IsClosed: false, MineLatched: true }, "the option brings the original window at once");
        Settings.OriginalInventory = false;
        Call("ShowNativeParts");
        await Seconds(1);
        Check(Win is { Bag: not null }, "and the page again");
        Check(sent.Count == 0, "nothing is sent for it: " + string.Join("; ", sent));

        // the bag's own key closes it: a button brings it back
        Call("ToggleInventory");
        await Seconds(0.6);
        Check(Win.Bag == null, "the bag is closed");
        await Look("no-bag");
        await Tap(Win.Goods, "open bag");
        await Seconds(0.6);
        Check(Win.Bag != null, "the bag is back");

        for (int i = 0; i < 3; i++)
        {
            Trade.Close(); Open("WWWWWWWWWWWW"); Trade.Close(); Open("WWWWWWWWWWWW");
            Lay();
            await Seconds(0.8);
            Check(Win is { Bag: not null } again && again.Trade.ItemIn(TradeState.MySlots) == 11, "closed and opened in one frame, the page is there with its items");
        }
        await Look("reopened");
        Trade.Close();
        await Seconds(0.8);
        Check(Trade.IsClosed && Field<InventoryController>("inventory") is not { IsClosed: false }, "the bag closes with the trade");
    }
}

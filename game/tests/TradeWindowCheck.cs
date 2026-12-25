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
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Display check (res://tests/trade_window.tscn; args after `--`: --window-ui=classic|native, --size WxH, --shot-dir DIR, --text PERCENT):
/// the trade window of a HudScene without a session, over a trade of its own: empty, with items and mesos on both sides, changed after a
/// lock, locked on one side and on both, confirmed. The places of what is drawn, the option that brings the original window in the middle
/// of a trade, and what opening costs. Quits with 0 when all of it holds.
/// </summary>
public partial class TradeWindowCheck : Node
{
    public override void _Ready()
    {
        var size = new Vector2I(1280, 900);
        if (Arg("--size")?.Split('x') is [var w, var h]) size = new Vector2I(int.Parse(w), int.Parse(h));
        ScreenMode.ApplyRequest(new WindowRequest(false, false, size.X, size.Y));
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new TradeWindowDriver { Name = "TradeWindowDriver" });
        GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
    }

    public static string Arg(string name) => OS.GetCmdlineUserArgs().SkipWhile(a => a != name).Skip(1).FirstOrDefault();
}

public partial class TradeWindowDriver : Node
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    readonly List<string> fails = new(), sent = new();
    string shotDir;
    HudScene hud;
    Vector2 mouse;
    TradeBook book;

    void Check(bool ok, string what)
    {
        if (ok) return;
        fails.Add(what);
        GD.Print("trade window FAIL: " + what);
    }

    async Task Frames(int n) { for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
    async Task Seconds(double s) => await ToSignal(GetTree().CreateTimer(s), SceneTreeTimer.SignalName.Timeout);
    T Field<T>(string name) where T : class => typeof(HudScene).GetField(name, Private)?.GetValue(hud) as T;
    object Call(string name, params object[] args) => typeof(HudScene).GetMethod(name, Private)!.Invoke(hud, args);

    MovieDialog Movie => Field<MovieDialog>("tradeMovie");
    TradeDialogController Trade => Field<TradeDialogController>("trade");
    TradeWindow Window => Trade.Native as TradeWindow;
    AsDisplayObject Entity => (AsDisplayObject)Movie.Host.Entity;

    async Task Shot(string name)
    {
        await Frames(3);
        if (shotDir == null) return;
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = GetViewport().GetTexture().GetImage();
        image?.SavePng(Path.Combine(shotDir, $"{(Settings.OriginalInventory ? "movie" : "own")}-{name}-{Settings.TextSize}.png"));
    }

    Vector2 At(double x, double y)
    {
        var e = Entity;
        return Movie.View.GetGlobalTransformWithCanvas() * new Vector2((float)(e.x + x), (float)(e.y + y));
    }

    void Move(Vector2 p, bool held = false)
    {
        GetViewport().WarpMouse(p);
        Input.ParseInputEvent(new InputEventMouseMotion { Position = p, GlobalPosition = p, Relative = p - mouse, ButtonMask = held ? MouseButtonMask.Left : 0 });
        mouse = p;
    }

    async Task Click(TradeSpot spot, MouseButton button = MouseButton.Left)
    {
        var (x, y, w, h) = TradeWindow.Box(spot);
        await Click(x + w / 2, y + h / 2, button);
    }

    async Task Click(double x, double y, MouseButton button = MouseButton.Left)
    {
        Move(At(x, y)); await Frames(3);
        foreach (bool down in new[] { true, false })
        {
            Input.ParseInputEvent(new InputEventMouseButton { Position = mouse, GlobalPosition = mouse, ButtonIndex = button, Pressed = down, ButtonMask = down ? button == MouseButton.Right ? MouseButtonMask.Right : MouseButtonMask.Left : 0 });
            await Frames(2);
        }
    }

    async Task Type(string text)
    {
        foreach (char ch in text)
        {
            var key = (Key)char.ToUpperInvariant(ch);
            Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Unicode = ch, Pressed = true });
            await Frames(1);
            Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = false });
            await Frames(1);
        }
    }

    public override async void _Ready()
    {
        shotDir = TradeWindowCheck.Arg("--shot-dir");
        if (shotDir != null) Directory.CreateDirectory(shotDir);
        try
        {
            for (int i = 0; i < 600 && hud == null; i++) { await Frames(1); hud = GetTree().CurrentScene as HudScene; }
            await Seconds(3);
            Settings.TextSize = int.Parse(TradeWindowCheck.Arg("--text") ?? "100");
            await CheckAll();
        }
        catch (Exception e) { Check(false, e.ToString()); }
        GD.Print(fails.Count == 0 ? "trade window: OK" : $"trade window: FAIL ({fails.Count})");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    Item Offered(long uid, int id, uint count, int rank)
    {
        var tables = Field<UiModel>("hudModel").Tables;
        var item = Item.Create(tables.Items.Get(id) ?? new ItemData { Id = id, SlotMax = 1000 }, rank);
        (item.Uid, item.Count) = (uid, count);
        return item;
    }

    void Open(string partner = "Wanderer")
    {
        book = new TradeBook { Send = p => sent.Add(p.ToString()) };
        typeof(HudScene).GetField("offlineTrades", BindingFlags.Static | BindingFlags.NonPublic)!.SetValue(null, book);
        book.Begin(77, partner, "");
        Call("OpenTrade");
        Trade.OwnedMeso = () => 500_000;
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

    async Task CheckAll()
    {
        bool native = !Settings.OriginalInventory;
        await Cost();
        Open();
        await Seconds(1);
        Check(Trade.Native != null == native, "the window is the chosen one");
        GD.Print(FormattableString.Invariant($"   place: {Entity.x:0.##},{Entity.y:0.##} size {Entity.width:0.##}x{Entity.height:0.##} on {Movie.Host.Player.StageW:0.##}x{Movie.Host.Player.StageH:0.##}"));
        await Shot("1-empty");
        Lay();
        await Seconds(0.5);
        await Shot("2-laid");
        if (native) await Align("laid");
        Trade.SetLatch(true, true);
        await Seconds(0.3);
        await Shot("3-locking");
        await Seconds(2.7);
        await Shot("4-mine");
        Trade.SetLatch(true, false);
        Trade.SetTradeSlotItem(false, 1, Offered(29, 11300009, 1, 6));
        Trade.SetSideMeso(0, 200_000);
        await Seconds(1);
        await Shot("5-changed");
        if (native) Check(Window.ChangedSlot(1) && !Window.ChangedSlot(0) && Window.ChangedMeso, "what changed after the lock is marked");
        Trade.SetLatch(true, true); Trade.SetLatch(false, true);
        await Seconds(4);
        await Shot("6-both");
        if (native) await Resting("both locked");
        Trade.OnCallback("onCancel", Array.Empty<object>());
        await Seconds(1);
        Open("WWWWWWWWWWWW");
        Lay();
        if (native)
        {
            await Seconds(1);
            await Mouse();
            await Resting("open");
            await Switch();
            await SameFrame();
        }
    }

    /// <summary>An open window that nobody touches draws nothing.</summary>
    async Task Resting(string where)
    {
        Move(new Vector2(3, 3));
        await Seconds(0.6);
        int drawn = 0;
        var canvas = (Node)Movie.View.Native;
        for (int i = 0; i < 60; i++) { await Frames(1); if (Window.Dirty || canvas.IsProcessing()) drawn++; }
        Check(drawn == 0, $"{where}: {drawn} of 60 frames work though nothing changes");
    }

    /// <summary>The real mouse and keys: the number, the lock, the item taken back, the confirm.</summary>
    async Task Mouse()
    {
        sent.Clear();
        await Click(TradeSpot.Meso);
        Window.Meso.Select(0, Window.MesoText.Length);      // the press puts the caret behind the number that is there
        await Type("4321");
        await Shot("7-typing");
        Check(Window.MesoText == "4,321" && sent.Count == 0, "the typed number: " + Window.MesoText);
        foreach (bool down in new[] { true, false }) { Input.ParseInputEvent(new InputEventKey { Keycode = Key.Enter, PhysicalKeycode = Key.Enter, Pressed = down }); await Frames(2); }
        Check(!Window.Meso.Focused && sent.Count == 1 && sent[0].Contains("4321") && !(bool)Call("AnyChatInputActive"), "Enter ends the typing and sends the mesos once: " + string.Join("; ", sent));
        await Click(TradeWindow.MyX + 30, TradeWindow.RowsY + 30, MouseButton.Right);
        Check(sent.Count(s => s.Contains("Mode = 9")) == 1, "a right click takes one item back: " + string.Join("; ", sent));
        Trade.ClearTradeSlot(true, 0);
        sent.Clear();
        await Click(TradeSpot.Lock); await Click(TradeSpot.Lock);
        Check(sent.Count(s => s.Contains("Mode = 11")) == 1, "two clicks lock once: " + string.Join("; ", sent));
        Trade.SetLatch(true, true); Trade.SetLatch(false, true);
        sent.Clear();
        await Click(TradeSpot.Confirm); await Click(TradeSpot.Confirm);
        Check(sent.Count(s => s.Contains("Mode = 13")) == 1, "two clicks confirm once: " + string.Join("; ", sent));
        await Shot("8-confirmed");
        Trade.SetLatch(false, false); Trade.SetLatch(true, false);
        Move(At(TradeWindow.MyX + 30, TradeWindow.RowsY + TradeWindow.RowStep + 30));
        await Seconds(1);
        await Shot("9-tooltip");
    }

    async Task Switch()
    {
        Trade.SetLatch(true, true); Trade.SetLatch(false, true);
        sent.Clear();
        var (x, y) = (Entity.x, Entity.y);
        foreach (bool original in new[] { true, false })
        {
            Settings.OriginalInventory = original;
            Call("ShowNativeParts");
            await Seconds(1.2);
            Check(Trade.Native == null == original, "the option changes the open window at once");
            Check(Math.Abs(Entity.x - x) < 1.5 && Math.Abs(Entity.y - y) < 1.5, $"it stays in its place: {Entity.x:0} {Entity.y:0}, not {x:0} {y:0}");
            Check(Trade.MineLatched && Trade.PartnerLatched && Trade.TradeSlotItem(TradeDialogController.SlotName(true, 1))?.Uid == 12, "the trade goes on in it");
            await Shot("switched");
        }
        Check(sent.Count == 0 && Window.CanConfirm, "nothing is sent for it: " + string.Join("; ", sent));
    }

    async Task SameFrame()
    {
        for (int i = 0; i < 3; i++)
        {
            Trade.Close();
            Open(); Trade.Close(); Open();
            Lay();
            await Seconds(0.8);
            Check(Trade is { IsClosed: false, Native: not null } && Window.ItemIn(TradeState.MySlots) == 11, "closed and opened in one frame, the window is there with its items");
        }
        await Shot("reopened");
        Trade.Close();
        await Seconds(0.6);
    }

    async Task Cost()
    {
        var ms = new double[8];
        for (int i = 0; i < ms.Length; i++)
        {
            await Seconds(0.3);
            var watch = Stopwatch.StartNew();
            long bytes = GC.GetAllocatedBytesForCurrentThread();
            Open();
            ms[i] = watch.Elapsed.TotalMilliseconds;
            GD.Print($"   cost {i + 1}: {ms[i]:0.0} ms {(GC.GetAllocatedBytesForCurrentThread() - bytes) / 1024} KB");
            await Seconds(0.3);
            Trade.Close();
        }
        var again = ms[1..]; Array.Sort(again);
        GD.Print($"   cost: {ms[0]:0.0} ms first, then {again[again.Length / 2]:0.0} (at most {again[^1]:0.0})");
        await Seconds(0.6);
    }

    // ---- where the drawn things stand

    async Task Align(string where)
    {
        Move(new Vector2(3, 3));
        await Seconds(0.7);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = GetViewport().GetTexture().GetImage();
        var ink = new DrawnInk(image);
        int before = fails.Count;
        float pixel = At(1, 0).X - At(0, 0).X;
        double near = Math.Max(1, 1 / pixel) + 0.01;
        Rect2 Ink(string what, double x, double y, double w, double h, int step = 60)
        {
            Vector2 from = At(x, y), corner = At(0, 0);
            if (ink.Box(new Rect2(from, At(x + w, y + h) - from), step) is { } b) return new Rect2((b.Position - corner) / pixel, b.Size / pixel);
            Check(false, $"{where}, {what}: nothing is drawn");
            return new Rect2((float)x, (float)y, (float)w, (float)h);
        }
        void Same(string what, double a, double b, double by = 0) => Check(Math.Abs(a - b) <= near + by, FormattableString.Invariant($"{where}, {what}: {a:0.0} and {b:0.0} are more than a pixel apart"));
        void Middle(string what, double x, double y, double w, double h, int step = 60) => Same(what + ", middle", Ink(what, x, y, w, h, step).GetCenter().X, x + w / 2, 0.5);

        foreach (var spot in new[] { TradeSpot.Lock, TradeSpot.Confirm, TradeSpot.Cancel })
        {
            var (x, y, w, h) = TradeWindow.Box(spot);
            Middle(spot.ToString(), x + 8, y + 8, w - 16, h - 16, spot == TradeSpot.Confirm ? 25 : 60);
        }
        Middle("the partner's name", TradeWindow.PartnerX + TradeWindow.RowWidth / 2 - 70, 192, 140, 24);   // the arrow between the pictures ends beside it
        Middle("the partner's lock", TradeWindow.PartnerX, 676, TradeWindow.RowWidth, 22);
        // the same lines on both sides stand in one row and end at the same distance
        bool words = Window.MesoLineOf(true).Length > 0;     // without them the fee stands in their line
        foreach (var (what, y, h) in words ? new[] { ("mesos in words", 620.0, 18.0), ("fee", 642.0, 18.0) } : new[] { ("fee", 620.0, 18.0) })
        {
            var (left, right) = (Ink(what, 21, y, 252, h, 40), Ink(what, 290, y, 252, h, 40));
            Same(what + ", end", right.End.X - left.End.X, TradeWindow.MyX - TradeWindow.PartnerX, 1);
            Same(what + ", row", left.End.Y, right.End.Y, 2.5);
        }
        var (theirs, mine) = (Ink("the partner's mesos", TradeWindow.PartnerX + 90, TradeWindow.MesoY + 6, 120, 18), Ink("my mesos", TradeWindow.MyX + 90, TradeWindow.MesoY + 6, 120, 18));
        Same("mesos, row", theirs.GetCenter().Y, mine.GetCenter().Y, 1.5);
        Same("mesos, end", mine.End.X - theirs.End.X, TradeWindow.MyX - TradeWindow.PartnerX, 1);
        Same("mesos, middle", mine.GetCenter().Y, TradeWindow.MesoY + TradeWindow.MesoHeight / 2, 2);
        foreach (int slot in new[] { 0, 1, 5, 6, 7, 8 })
        {
            var (x, y) = TradeWindow.RowPlace(slot);
            var name = Ink("name " + slot, x + 68, y + 4, TradeWindow.RowWidth - 72, TradeWindow.RowHeight - 8);
            Check(name.End.X < x + TradeWindow.RowWidth - 1, $"{where}, name {slot} touches the row's end");
            GD.Print(FormattableString.Invariant($"   name {slot}: {name.Position.Y - y:0.0} from the top, {y + TradeWindow.RowHeight - name.End.Y:0.0} from the bottom"));
        }
        GD.Print($"   align {where}: {fails.Count - before} faults");
    }
}

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using Godot;
using Ms2.Avm2.Flash;
using Ms2.Formats.Options;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Display check (res://tests/store_window.tscn; args after `--`: --window-ui=classic|native, --size WxH, --shot-dir DIR): the
/// bank and the bank cube's window of a HudScene without a session, over a store of its own with one item per kind of slot
/// (stacks, grades, bound, locked, timed, gear with sockets). The same steps run in either window, each leaving a shot and, for the
/// original window, the list of what it shows. Quits with 0 when every step holds.
/// --steps FILE plays the mouse and key steps of a text file instead and prints what the window asked and sent at each.
/// </summary>
public partial class StoreWindowCheck : Node
{
    public override void _Ready()
    {
        var size = new Vector2I(1280, 720);
        if (Arg("--size")?.Split('x') is [var w, var h]) size = new Vector2I(int.Parse(w), int.Parse(h));
        ScreenMode.ApplyRequest(new WindowRequest(false, false, size.X, size.Y));
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new StoreWindowDriver { Name = "StoreWindowDriver" });
        GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
    }

    public static string Arg(string name) => OS.GetCmdlineUserArgs().SkipWhile(a => a != name).Skip(1).FirstOrDefault();
}

public partial class StoreWindowDriver : Node
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    readonly List<string> fails = new();
    readonly List<string> asked = new();
    string shotDir;
    HudScene hud;
    Vector2 mouse;
    StorageBook book;
    MouseButtonMask held;
    bool shift, ctrl, alt;
    object listened;

    void Check(bool ok, string what)
    {
        if (ok) return;
        fails.Add(what);
        GD.Print("store window FAIL: " + what);
    }

    async Task Frames(int n) { for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
    async Task Seconds(double s) => await ToSignal(GetTree().CreateTimer(s), SceneTreeTimer.SignalName.Timeout);
    T Field<T>(string name) where T : class => typeof(HudScene).GetField(name, Private)?.GetValue(hud) as T;
    object Call(string name, params object[] args) => typeof(HudScene).GetMethod(name, Private)!.Invoke(hud, args);

    MovieDialog Movie => Field<MovieDialog>("storeMovie");
    StoreDialogController Store => Field<StoreDialogController>("store");
    AsDisplayObject Entity => (AsDisplayObject)Movie.Host.Entity;

    async Task Shot(string name)
    {
        await Frames(3);
        if (shotDir == null) return;
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = GetViewport().GetTexture().GetImage();
        image?.SavePng(Path.Combine(shotDir, name + ".png"));
    }

    /// <summary>One line per object the original window shows: its path, place and size on the stage, frame and text.</summary>
    static void Dump(StringBuilder to, AsDisplayObject o, string path, int depth)
    {
        if (!o.IsVisible || depth > 9) return;
        string at = path + "/" + (o.InstanceName ?? "?");
        var b = o.GetBounds(null);
        var line = new StringBuilder($"{at} [{b.X:0.#},{b.Y:0.#} {b.W:0.#}x{b.H:0.#}]");
        if (o is AsMovieClip mc && mc.totalFrames > 1) line.Append($" f{mc.currentFrame}/{mc.totalFrames}");
        if (o.alpha != 1) line.Append($" a{o.alpha:0.##}");
        if (o is AsTextField t) line.Append(" \"" + (t.Text ?? "").Replace("\r", "|").Replace("\n", "|") + "\"");
        if (o.InstanceName != null || o is AsTextField) to.AppendLine(line.ToString());
        if (o is AsContainer c) foreach (var child in c.Children.ToArray()) Dump(to, child, at, depth + 1);
    }

    string Shown()
    {
        var text = new StringBuilder();
        if (Movie?.Host.Entity is AsDisplayObject e) Dump(text, e, "", 0);
        return text.ToString();
    }

    void DumpTo(string name)
    {
        if (shotDir != null) File.WriteAllText(Path.Combine(shotDir, name + ".txt"), Shown());
    }

    /// <summary>The items of the store: one per kind of slot, with gaps between them.</summary>
    static IEnumerable<EquipItem> Items(int count)
    {
        int[] ids = { 11400003, 20000004, 15000001, 11300009, 20000013, 11500006, 30000001, 15300005, 11700027, 13000003, 11600002, 15500003 };
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        for (int i = 0; i < count; i++)
        {
            int id = ids[i % ids.Length];
            bool stack = id / 1000000 is 20 or 30;
            yield return new EquipItem
            {
                Id = id, Uid = 5001 + i, InventorySlot = (short)(i < 14 ? i : i + 2 + i / 9), Amount = stack ? i % 3 == 1 ? 120 : 5 + i : 1, Rarity = 1 + i % 6,
            };
        }
    }

    /// <summary>A store of <paramref name="count"/> items, opened as the bank or as a bank cube's window. <paramref name="longest"/> takes the
    /// cube with the longest "name" or "description" of the language.</summary>
    async Task Open(bool cube, int count, int extended, string longest = null)
    {
        if (Store is { IsClosed: false }) { Store.Close(); await Seconds(0.6); }
        var tables = Field<Ms2.Ui.UiModel>("hudModel").Tables;
        book = new StorageBook { MaxExtended = () => tables.StoreExpandMaxSlotCount, MaxStackOf = _ => 1000 };
        StoreDialogController c;
        if (cube)
        {
            // the first cube with that many slots; without a number the first one of the data
            var all = Enumerable.Range(50000000, 1000000).Where(id => tables.BankSlotCount(id) > 0).ToList();
            var cubes = all.GroupBy(id => tables.BankSlotCount(id)).ToDictionary(g => g.Key, g => g.First());
            Check(cubes.Count > 0, "the data has no bank cube");
            GD.Print("   bank cubes by slots: " + string.Join(", ", cubes.OrderBy(c => c.Key).Select(c => $"{c.Key} ({c.Value})")));
            int item = extended > 0 && cubes.TryGetValue(extended, out int sized) ? sized : cubes.Values.Min();
            if (longest != null) item = all.MaxBy(id => ((longest == "name" ? tables.ItemName(id) : tables.ItemDescription(id, "functionDescription")) ?? "").Length);
            book.ResetId(1, tables.BankSlotCount(item));
            var o = new ObjectStoreDialogController { Book = book, SendClose = _ => asked.Add("sent close") };
            o.SetStore("1_1", item);
            GD.Print($"   bank cube {item}: {tables.BankSlotCount(item)} slots, \"{tables.ItemName(item)}\", \"{tables.ItemDescription(item, "functionDescription")}\"");
            c = o;
        }
        else c = new StoreDialogController { Book = book };
        book.Apply(new StorageMessage.Begin(0, 0));
        book.Apply(new StorageMessage.Currency(1234567));
        if (!cube) book.Extend(extended);
        foreach (var it in Items(count).Where(i => i.InventorySlot < book.SlotCount)) book.Apply(new StorageMessage.Add(0, it));
        c.Sender = new StorageSender(book)
        {
            Send = p => asked.Add($"sent {p}"),
            Notify = t => asked.Add($"notice {t}"), InventoryMeso = () => 5000, CanMove = _ => true,
            FindInventoryItem = uid => Field<InventoryView>("offlineInventory")?.FindByUid(uid),
            DepositMax = () => tables.StoreDepositMax, WithdrawMax = () => tables.StoreWithdrawMax,
        };
        c.InventoryBag = () => Field<InventoryView>("offlineInventory");
        c.ShowData = d => asked.Add($"box {d.Type} \"{d.Msg}\"");
        c.ShowBox = (text, type) => asked.Add($"box {type} \"{text}\"");
        if (!cube) await Prepared();
        var watch = Stopwatch.StartNew();
        typeof(HudScene).GetMethod("ShowStoreWindow", Private, new[] { typeof(StoreDialogController) })!.Invoke(hud, new object[] { c });
        double ms = watch.Elapsed.TotalMilliseconds;
        await Frames(2);
        Check(c.Native == null == Settings.OriginalInventory, $"the {(cube ? "cube" : "bank")} opened {(c.Native == null ? "as the movie" : "natively")}");
        GD.Print($"   opened in {ms:0.0} ms, {(Movie == null ? 0 : 1 + Movie.View.NodeCount())} nodes");
        Listen();
        var link = c.LinkItem;
        c.LinkItem = item => { asked.Add($"link {item.Uid}"); link?.Invoke(item); };
    }

    void PrintPlace()
    {
        var c = Store;
        GD.Print($"   placed at {PlaceOf(c)}, stage {c.Host.Get(c.Host.Player.Stage, "stageWidth")}x{c.Host.Get(c.Host.Player.Stage, "stageHeight")}"
            + (Field<InventoryController>("inventory") is { Host: not null } bag ? $"; bag at {PlaceOf(bag)}" : ""));
    }

    /// <summary>A window's place and the width the client puts another window beside it by.</summary>
    static string PlaceOf(Ms2.Ui.UiController c)
    {
        var h = c.Host;
        object width = h.Get(h.Entity, "m_panel") is Ms2.Avm2.AsObject panel ? h.Get(panel, "width") : h.Invoke(h.Entity, "getWindowWidth");
        return $"{h.Get(h.Entity, "x")},{h.Get(h.Entity, "y")} width {width}";
    }

    /// <summary>The bank's pictures are ready, as they are when a player opens it some time after the field loaded.</summary>
    async Task Prepared()
    {
        if (Settings.OriginalInventory) return;
        typeof(HudScene).GetMethod("PrepareStoreArt", Private)!.Invoke(hud, null);
        var forms = typeof(HudScene).GetField("bankArt", Private)!.GetValue(hud);
        if (forms!.GetType().GetField("Started")!.GetValue(forms) is Task started) await started;
    }

    void Listen()
    {
        if (Movie?.Host.Player is not { } player || ReferenceEquals(player, listened)) return;
        listened = player;
        var to = player.External;
        player.External = (name, args) =>
        {
            asked.Add(name + "(" + string.Join(", ", args.Select(Say)) + ")");
            return to(name, args);
        };
    }

    static string Say(object o) => o is Ms2.Avm2.AsObject a ? "{" + string.Join(" ", new[] { "itemID", "tooltip", "text", "x", "y", "width", "height", "tooltipAlign", "onDelay" }
        .Select(k => (k, v: a.GetDynamic(k))).Where(p => p.v is not null and not Ms2.Avm2.Undefined).Select(p => $"{p.k}={p.v}")) + "}" : o?.ToString() ?? "null";

    public override async void _Ready()
    {
        shotDir = StoreWindowCheck.Arg("--shot-dir");
        if (shotDir != null) Directory.CreateDirectory(shotDir);
        try
        {
            for (int i = 0; i < 600 && hud == null; i++) { await Frames(1); hud = GetTree().CurrentScene as HudScene; }
            await Seconds(3);
            await RunSteps(StoreWindowCheck.Arg("--steps") is { } file ? File.ReadAllLines(file) : Survey);
        }
        catch (Exception e) { Check(false, e.ToString()); }
        GD.Print(fails.Count == 0 ? "store window: OK" : $"store window: FAIL ({fails.Count})");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    static readonly string[] Survey =
    {
        "open bank 30 24", "away", "wait 1", "shot bank", "align", "scroll 3", "shot bank-scrolled",
        "click 200 83", "type a", "move 200 138", "shot bank-list", "names", "click 200 26", "open bank 0 0", "away", "wait 1", "shot bank-empty",
        "open cube 30", "away", "wait 1", "shot cube", "align",
    };

    /// <summary>What 240 frames cost with the window as it is, untouched and then with the mouse going over it: in how many its canvas
    /// runs, what the main thread allocates in one (a tooltip coming up is a single dear frame), and the memory of the pictures.</summary>
    async Task Cost(string name)
    {
        for (int i = 0; i < 3; i++) { GC.Collect(); GC.WaitForPendingFinalizers(); await Seconds(0.3); }
        foreach (bool moving in new[] { false, true })
        {
            var canvas = Movie is { } m && IsInstanceValid(m) ? m.FindChildren("*", "", true, false).OfType<Ms2Godot.Ui.Native.NativeWindowCanvas>().FirstOrDefault() : null;
            if (moving && canvas == null) break;
            int ran = 0;
            var each = new long[240];
            long bytes = GC.GetAllocatedBytesForCurrentThread(), last = bytes;
            for (int i = 0; i < 240; i++)
            {
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                if (canvas?.IsProcessing() == true) ran++;
                if (moving) Move(At(20 + i, 200));
                long now = GC.GetAllocatedBytesForCurrentThread();
                each[i] = now - last;
                last = now;
            }
            bytes = last - bytes;
            Array.Sort(each);
            GD.Print($"   cost {name} {(moving ? "moving" : "still")}: {(canvas == null ? "no window" : $"ran in {ran} of 240 frames")}, " +
                     $"{(moving ? "" : $"{await IdleFrames.Bytes(this, 240)} B an idle frame, ")}{bytes / 240} B a frame (half of them under {each[120]}, {each.Count(b => b > 8192)} over 8 KB, the most {each[^1]}), pictures {Performance.GetMonitor(Performance.Monitor.RenderTextureMemUsed) / 1048576:0.0} MB");
        }
    }

    /// <summary>With both windows closed neither's pictures hold a page of the packs.</summary>
    void CheckPages()
    {
        foreach (string form in new[] { "bankArt", "cubeArt" })
        {
            object forms = typeof(HudScene).GetField(form, Private)!.GetValue(hud);
            var art = forms!.GetType().GetField("Art")!.GetValue(forms) as Ms2Godot.Ui.Native.NativeWindowArt;
            Check(art != null, $"{form}: the window was never drawn");
            int pages = art?.Pictures.HeldFiles().Count ?? 0;
            Check(pages == 0, $"{form}: the closed window holds {pages} pages");
        }
    }

    /// <summary>A point of the window (its own coordinates) on the screen.</summary>
    Vector2 At(double x, double y)
    {
        var e = Entity;
        return Movie.View.GetGlobalTransformWithCanvas() * new Vector2((float)(e.x + x), (float)(e.y + y));
    }

    void Move(Vector2 p)
    {
        GetViewport().WarpMouse(p);
        Input.ParseInputEvent(new InputEventMouseMotion { Position = p, GlobalPosition = p, Relative = p - mouse, ButtonMask = held });
        mouse = p;
    }

    void Button(MouseButton b, bool down)
    {
        if (b is MouseButton.Left or MouseButton.Right) held = down ? b == MouseButton.Right ? MouseButtonMask.Right : MouseButtonMask.Left : 0;
        Input.ParseInputEvent(new InputEventMouseButton
        {
            Position = mouse, GlobalPosition = mouse, ButtonIndex = b, Pressed = down, ButtonMask = held, ShiftPressed = shift, CtrlPressed = ctrl, AltPressed = alt,
        });
    }

    async Task KeyPress(Key key, char ch = '\0')
    {
        Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Unicode = ch, Pressed = true });
        await Frames(1);
        Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = false });
        await Frames(1);
    }

    /// <summary>Drags from one point of the screen to another, by small moves as a hand does.</summary>
    async Task Drag(Vector2 from, Vector2 to, string shot)
    {
        Move(from); await Frames(3); Button(MouseButton.Left, true); await Frames(2);
        Move(from + new Vector2(12, 12)); await Frames(2);
        for (int i = 1; i <= 8; i++) { Move(from.Lerp(to, i / 8f)); await Frames(3); }
        if (shot != null) await Shot(shot);
        Button(MouseButton.Left, false); await Frames(3);
    }

    /// <summary>The look of the button in this box of the window while it is held, left and met again.</summary>
    async Task Held(string what, double x, double y, double w, double h)
    {
        var part = new Rect2(At(x, y), At(x + w, y + h) - At(x, y));
        var wrong = await HeldLight.Wrong(this, what, part, At(200, 8), (p, _) => Move(p), down => Button(MouseButton.Left, down));
        Check(wrong == null, wrong);
    }

    /// <summary>Where the picture of the item at the first point of the window hangs while it is dragged over the second one.</summary>
    async Task Dragged(double x, double y, double toX, double toY)
    {
        var wrong = await DraggedPicture.Wrong(this, "item", At(x, y), At(toX, toY), At(1, 0).X - At(0, 0).X, (p, _) => Move(p), down => Button(MouseButton.Left, down));
        Check(wrong == null, wrong);
    }

    /// <summary>The pale light that runs over a slot when the mouse meets it is still seen a third of a second later: it plays at the
    /// speed of the window's own movie, 24 frames a second.</summary>
    async Task Flash(double x, double y, double w, double h)
    {
        var from = At(x, y); var box = new Rect2I((Vector2I)from, (Vector2I)(At(x + w, y + h) - from));
        async Task<float> Bright()
        {
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            using var all = GetViewport().GetTexture().GetImage();
            using var part = all.GetRegion(box);
            float sum = 0;
            for (int py = 0; py < part.GetHeight(); py++) for (int px = 0; px < part.GetWidth(); px++) sum += part.GetPixel(px, py).V;
            return sum / (part.GetWidth() * part.GetHeight());
        }
        float early = await Bright();
        ulong start = Time.GetTicksMsec(), last = start;
        float before = early, now = early;
        while (Time.GetTicksMsec() - start < 1500)
        {
            now = await Bright();
            if (MathF.Abs(now - before) > 0.0005f) last = Time.GetTicksMsec();
            before = now;
        }
        string seen = FormattableString.Invariant($"{early:0.000}, at rest {now:0.000} after {last - start} ms");
        GD.Print("   light " + seen);
        Check(early > now + 0.005f, "no light runs over the slot any more: " + seen);
    }

    Vector2 BagSlot(int slot)
    {
        var m = Field<MovieDialog>("inventoryMovie");
        var e = (AsDisplayObject)m.Host.Entity;
        return m.View.GetGlobalTransformWithCanvas() * new Vector2((float)(e.x + BagWindow.SlotX + slot * BagWindow.SlotStep + 30), (float)(e.y + BagWindow.SlotY + 30));
    }

    async Task RunSteps(string[] lines)
    {
        string[] before = Array.Empty<string>();
        foreach (var line in lines.Select(l => l.Trim()).Where(l => l.Length > 0 && l[0] != '#'))
        {
            var a = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            double Num(int i) => double.Parse(a[i], CultureInfo.InvariantCulture);
            var button = a.Contains("right") ? MouseButton.Right : MouseButton.Left;
            shift = a.Contains("shift"); ctrl = a.Contains("ctrl"); alt = a.Contains("alt");
            asked.Clear();
            switch (a[0])
            {
                case "open": await Open(a[1] == "cube", (int)Num(2), a.Length > 3 ? (int)Num(3) : 0, a.ElementAtOrDefault(4)); await Seconds(0.8); break;
                case "add": book.Apply(new StorageMessage.Add(0, new EquipItem { Id = (int)Num(1), Uid = 9000 + (int)Num(2), InventorySlot = (short)Num(2), Amount = (int)Num(3), Rarity = 3 })); break;
                case "clear": if (book.Slot((int)Num(1)) is { } there) book.Apply(new StorageMessage.Remove(0, there.Uid)); break;
                case "remove": book.Apply(new StorageMessage.Remove(0, book.Slot((int)Num(1)).Uid)); break;
                case "count": book.Apply(new StorageMessage.CountSet(0, book.Slot((int)Num(1)).Uid, (int)Num(2))); break;
                case "place": PrintPlace(); break;
                case "meso": book.Apply(new StorageMessage.Currency((long)Num(1))); break;
                case "expanded": book.Apply(new StorageMessage.Extend((int)Num(1))); book.Apply(new StorageMessage.Close()); break;
                case "windows": Settings.OriginalInventory = a[1] == "classic"; break;      // the option switched with the windows open: the next open follows it
                case "bag": Call("OfflineInventory"); Call("OpenInventory"); break;
                case "put": await Drag(BagSlot((int)Num(1)), At(Num(2), Num(3)), a.ElementAtOrDefault(4)); break;
                case "take": await Drag(At(Num(1), Num(2)), BagSlot((int)Num(3)), a.ElementAtOrDefault(4)); break;
                case "pull": await Drag(At(Num(1), Num(2)), At(Num(3), Num(4)), a.ElementAtOrDefault(5)); break;
                case "away": Move(new Vector2(3, 3)); break;
                case "move": Move(At(Num(1), Num(2))); break;
                case "down": Button(button, true); break;
                case "up": Button(button, false); break;
                case "click" or "double":
                    Move(At(Num(1), Num(2))); await Frames(3);
                    for (int i = 0; i < (a[0] == "double" ? 2 : 1); i++) { Button(button, true); await Frames(2); Button(button, false); await Frames(2); }
                    break;
                case "scroll" or "wheel":
                    if (a[0] == "scroll") Move(At(200, 300));
                    for (int i = 0; i < Math.Abs((int)Num(1)); i++) { var w = Num(1) > 0 ? MouseButton.WheelDown : MouseButton.WheelUp; Button(w, true); Button(w, false); await Frames(2); }
                    break;
                case "type": foreach (char ch in line[5..]) await KeyPress((Key)char.ToUpperInvariant(ch), ch); break;
                case "typename":
                    string name = Field<Ms2.Ui.UiModel>("hudModel").Tables.ItemName(book.Slot((int)Num(1)).Id);
                    GD.Print($"   the name in slot {a[1]}: {name}");
                    foreach (char ch in name) await KeyPress((Key)char.ToUpperInvariant(ch), ch);
                    break;
                case "key": await KeyPress(Enum.Parse<Key>(a[1])); break;
                case "wait": await Seconds(Num(1)); break;
                case "shot": await Shot(a[1]); DumpTo(a[1]); break;
                case "align": await Align(); break;
                case "names": await AlignNames(); break;
                case "pages": CheckPages(); break;
                case "cost": await Cost(line.Length > 5 ? line[5..] : ""); break;
                case "dragged": await Dragged(Num(1), Num(2), Num(3), Num(4)); break;
                case "flash": await Flash(Num(1), Num(2), Num(3), Num(4)); break;
                case "held": await Held(a[1], Num(2), Num(3), Num(4), Num(5)); break;
                default: Check(false, "unknown step " + line); break;
            }
            await Seconds(0.35);
            GD.Print("STEP " + line);
            foreach (var q in asked.Where(q => !q.StartsWith("MouseCursor", StringComparison.Ordinal)).GroupBy(q => q)) GD.Print($"   asked {q.Key}" + (q.Count() > 1 ? $" x{q.Count()}" : ""));
            Field<ItemPreviewController>("itemPreview")?.Close();
            if (Movie?.Host.Entity is null) { GD.Print("   closed"); continue; }
            var now = Shown().Split('\n', StringSplitOptions.RemoveEmptyEntries);
            if (a[0] != "open")
            {
                foreach (var l in before.Except(now).Take(12)) GD.Print("   - " + l);
                foreach (var l in now.Except(before).Take(12)) GD.Print("   + " + l);
            }
            before = now;
        }
    }
}

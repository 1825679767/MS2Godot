using System;
using System.Collections.Generic;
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
using Ms2.Ui.Items;
using Ms2.Ui.Shop;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Display check (res://tests/shop_window.tscn; args after `--`: --window-ui=classic|native, --size WxH, --shot-dir DIR, --forms 0,1,2,3,4):
/// the npc shop of a HudScene without a session, in each of its forms, with one product per kind of row (each currency, a discount,
/// a stock limit, sold out, sale tags, backgrounds, star items, new items). The same steps run in either window, each leaving a shot
/// and, for the original window, the list of what it shows, so two runs give the pictures to compare. Quits with 0 when every step holds.
/// --steps FILE plays the mouse and key steps of a text file instead and prints what the window asked of its controller at each.
/// </summary>
public partial class ShopWindowCheck : Node
{
    public override void _Ready()
    {
        var size = new Vector2I(1280, 720);
        if (Arg("--size")?.Split('x') is [var w, var h]) size = new Vector2I(int.Parse(w), int.Parse(h));
        ScreenMode.ApplyRequest(new WindowRequest(false, false, size.X, size.Y));
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new ShopWindowDriver { Name = "ShopWindowDriver" });
        GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
    }

    public static string Arg(string name) => OS.GetCmdlineUserArgs().SkipWhile(a => a != name).Skip(1).FirstOrDefault();
}

public partial class ShopWindowDriver : Node
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    readonly List<string> fails = new();
    string shotDir;
    HudScene hud;
    Vector2 mouse;

    void Check(bool ok, string what)
    {
        if (ok) return;
        fails.Add(what);
        GD.Print("shop window FAIL: " + what);
    }

    async Task Frames(int n) { for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
    async Task Seconds(double s) => await ToSignal(GetTree().CreateTimer(s), SceneTreeTimer.SignalName.Timeout);
    T Field<T>(string name) where T : class => typeof(HudScene).GetField(name, Private)?.GetValue(hud) as T;
    object Call(string name, params object[] args) => typeof(HudScene).GetMethod(name, Private)!.Invoke(hud, args);

    async Task Shot(string name)
    {
        await Frames(3);
        if (shotDir == null) return;
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = GetViewport().GetTexture().GetImage();
        image?.SavePng(Path.Combine(shotDir, name + ".png"));
    }

    void Move(Vector2 p)
    {
        GetViewport().WarpMouse(p);
        Input.ParseInputEvent(new InputEventMouseMotion { Position = p, GlobalPosition = p, Relative = p - mouse, ButtonMask = held });
        mouse = p;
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

    static ShopProduct[] Products(int type)
    {
        // more than one page, each item twice: the second round carries the requirements the player of this scene does not meet
        int[] items = { 11400003, 11400012, 11400014, 11500006, 11600002, 11700027, 15100002, 15100005, 15300005, 11500399, 11300009, 15500003,
            11300001, 13000003, 11400021, 15000001 };
        string[] tabs = { "CL", "CL", "CL", "PA", "GL", "SH", "BH", "BH", "BH", "PA", "CP", "BH", "CP", "RH", "CL", "RH" };
        return items.Concat(items).Select((id, i) =>
        {
            bool more = i >= items.Length;
            if (more) return Required(new ShopProduct
            {
                Serial = i + 1, ItemId = id, Rarity = 1, Currency = 0, Price = 100 * i, OriginalPrice = 100 * i, Count = 1, Categories = tabs[i - items.Length],
            }, i - items.Length);
            var p = new ShopProduct
            {
                Serial = i + 1, ItemId = id, Rarity = (byte)(1 + i % 6), Currency = (byte)(type == 4 ? 1 : i % 15), Price = (uint)(1234 * (i + 1)),
                OriginalPrice = (uint)(1234 * (i + 1)), Count = 1, Categories = tabs[i],
            };
            if (p.Currency == 1) { p.CurrencyItemId = 30000001; p.IconTag = type == 4 ? "" : "honor"; }
            if (i is 0 or 3) p.OriginalPrice = p.Price * 2;
            if (i is 1 or 4) p.Limit = 5;
            if (i == 2) { p.Limit = 3; p.Bought = 3; }
            if (i == 5) p.PremiumSlot = true;
            if (i >= 6) p.SaleTag = (byte)(i - 5);
            if (i is >= 3 and < 12) p.Label = (byte)(i - 3);
            return p;
        }).ToArray();
    }

    static ShopProduct Required(ShopProduct p, int i) => i switch
    {
        0 => p with { GuildTrophy = 12000 },
        1 => p with { Achieve = 23100001, AchieveGrade = 1 },
        2 => p with { ChampionshipRank = 3, ChampionshipScore = 1500 },
        3 => p with { GuildNpc = 2, GuildNpcLevel = 2 },
        4 => p with { Alliance = 1, FameGrade = 3 },
        5 => p with { Alliance = 4, FameGrade = 1, Limit = 9 },
        _ => p,
    };

    ShopController OpenForm(int type, bool longList, bool required = false, string[] with = null)
    {
        with ??= Array.Empty<string>();
        if (Field<MovieDialog>("shopMovie") != null) { Field<ShopController>("shop").Close(); }
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var products = Products(type);
        if (required) products = products.Skip(16).Take(6).ToArray();
        else if (with.Contains("mid")) products = products.Take(15).ToArray();
        else if (!longList) products = products.Take(4).ToArray();
        if (with.Contains("extras")) products = products.Take(6).Select((p, i) => i switch
        {
            0 => p with { ItemId = Find(d => d.MaidId > 0), Count = 1 },
            1 => p with { ItemId = Find(d => d.FunctionName == "UGCMapPackage") },
            2 => p with { ItemId = Find(d => d.IsStackable), Count = 25 },
            _ => p,
        }).ToArray();
        int gacha = Field<Ms2.Ui.UiModel>("hudModel").Tables.GachaBoxes.ShopIds().FirstOrDefault();
        var info = new ShopInfo
        {
            NpcId = 11000004, ShopId = type == 4 ? gacha : 106, ShopType = type, ResetTime = now + 30, ProductCount = (ushort)products.Length, TabShopId = 5,
            ResetEnable = type != 4, ResetPrice = 1000, HideReset = false, Icon = type == 2 ? "starpoint" : "equip", CheckEnableItems = !longList && !with.Contains("mid"),
            HasNewTab = longList && type != 4, ProbInfo = longList,
        };
        foreach (var w in with)
            switch (w)
            {
                case "hidereset": info.HideReset = true; break;
                case "noreset": info.ResetEnable = false; break;
                case "neverreset": info.ResetType = 99; break;
                case "account": info.ResetByAccount = true; break;
                case "sellonly": info.SellOnly = true; break;
                case "soon": info.ResetTime = now + 8; info.ResetInterval = 20; break;
                case "half": info.ResetTime = now + 600; info.ResetInterval = 1200; break;
            }
        Call("ShowShop", info, products);
        var c = Field<ShopController>("shop");
        Check(c.Native == null == Settings.OriginalInventory, $"form {type} opened {(c.Native == null ? "as the movie" : "natively")}");
        return c;
    }

    /// <summary>A page tab of the open shop, picked as its button would.</summary>
    void PickTab(int tab)
    {
        var c = Field<ShopController>("shop");
        if (c.Native is ShopWindow w) w.PickTab(tab);
        else c.OnCallback("onChangeTab", new object[] { (double)tab });
    }

    int Find(Func<Ms2.Ui.Items.ItemData, bool> which)
    {
        var items = Field<Ms2.Ui.UiModel>("hudModel").Tables.Items;
        for (int id = 10000000; id < 70000000; id++) if (items.Get(id) is { } d && which(d)) return id;
        return 11400003;
    }

    public override async void _Ready()
    {
        shotDir = ShopWindowCheck.Arg("--shot-dir");
        if (shotDir != null) Directory.CreateDirectory(shotDir);
        try
        {
            for (int i = 0; i < 600 && hud == null; i++) { await Frames(1); hud = GetTree().CurrentScene as HudScene; }
            await Seconds(3);
            if (!Settings.OriginalInventory && Field<Task<Ms2Godot.Ui.Native.NativeWindowArt>>("shopArtStarted") == null) Call("PrepareShopArt");
            if (Field<Task<Ms2Godot.Ui.Native.NativeWindowArt>>("shopArtStarted") is { } art) await art;
            if (ShopWindowCheck.Arg("--steps") is { } file) await RunSteps(File.ReadAllLines(file));
            else await Survey();
        }
        catch (Exception e) { Check(false, e.ToString()); }
        GD.Print(fails.Count == 0 ? "shop window: OK" : $"shop window: FAIL ({fails.Count})");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    async Task Survey()
    {
        foreach (int type in (ShopWindowCheck.Arg("--forms") ?? "0,1,2,3,4").Split(',').Select(int.Parse))
            foreach (bool longList in new[] { true, false })
            {
                var c = OpenForm(type, longList);
                if (type == 2 && longList) StarItems(c);
                if (longList && type != 4)
                {
                    NewItems(c);
                }
                Move(new Vector2(3, 3));
                await Seconds(1.5);
                string name = $"form{type}-{(longList ? "long" : "short")}";
                await Shot(name);
                DumpTo(name);
                if (!longList) continue;
                foreach (int g in new[] { 1, 2 })
                {
                    if (type == 4) break;
                    PickTab(g);
                    await Seconds(0.6);
                    await Shot($"form{type}-tab{g}");
                    DumpTo($"form{type}-tab{g}");
                }
            }
    }

    AsDisplayObject Entity => (AsDisplayObject)Field<MovieDialog>("shopMovie").Host.Entity;

    /// <summary>A point of the window (its own coordinates) on the screen.</summary>
    Vector2 At(double x, double y)
    {
        var e = Entity;
        return Field<MovieDialog>("shopMovie").View.GetGlobalTransformWithCanvas() * new Vector2((float)(e.x + x), (float)(e.y + y));
    }

    MouseButtonMask held;
    bool shift, ctrl, alt;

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

    readonly List<string> asked = new();
    object listened;

    void Listen()
    {
        if (Field<MovieDialog>("shopMovie")?.Host.Player is not { } player || ReferenceEquals(player, listened)) return;
        listened = player;
        var to = player.External;
        player.External = (name, args) =>
        {
            asked.Add(name + "(" + string.Join(", ", args.Select(Say)) + ")");
            return to(name, args);
        };
    }

    static string Say(object o) => o is Ms2.Avm2.AsObject a ? "{" + string.Join(" ", new[] { "serialID", "itemID", "productType", "tooltip", "text", "x", "y", "width", "height", "tooltipAlign", "onDelay" }
        .Select(k => (k, v: a.GetDynamic(k))).Where(p => p.v is not null and not Ms2.Avm2.Undefined).Select(p => $"{p.k}={p.v}")) + "}" : o?.ToString() ?? "null";

    async Task RunSteps(string[] lines)
    {
        string[] before = Array.Empty<string>();
        foreach (var line in lines.Select(l => l.Trim()).Where(l => l.Length > 0 && l[0] != '#'))
        {
            var a = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            double Num(int i) => double.Parse(a[i], System.Globalization.CultureInfo.InvariantCulture);
            var button = a.Contains("right") ? MouseButton.Right : MouseButton.Left;
            shift = a.Contains("shift"); ctrl = a.Contains("ctrl"); alt = a.Contains("alt");
            asked.Clear();
            bool gauge = false;
            var shop = Field<ShopController>("shop");
            switch (a[0])
            {
                case "form": openForm = int.Parse(a[1]); OpenForm(openForm, a.Contains("long"), a.Contains("required"), a); Listen(); await Seconds(1.2); break;
                case "star": StarItems(Field<ShopController>("shop")); break;
                case "restocked": shop.ReadResetResult(new ShopResetResult(true, 0, 0)); break;
                case "sold": shop.ReadRepurchaseAdd(new[] { Products(0)[(int)Num(1)] with { Serial = 500 + (int)Num(1) } }); break;
                case "unsold": shop.ReadRepurchaseRemoval(500 + (int)Num(1)); break;
                case "bought": shop.ReadProductUpdate(new ShopProductUpdate((int)Num(1), (int)Num(2))); break;
                case "enable": shop.ReadPurchaseResult(new ShopPurchaseResult(11400003, 1, 1, 1, false)); break;
                case "bag": FillBag(); break;
                case "sell": await DragFromBag((int)Num(1), At(Num(2), Num(3))); break;
                case "newitems": NewItems(shop); break;
                case "gauge": gauge = true; break;
                case "tab": PickTab((int)Num(1)); break;
                case "move": Move(At(Num(1), Num(2))); break;
                case "drag": Input.ParseInputEvent(new InputEventMouseMotion { Position = At(Num(1), Num(2)), GlobalPosition = At(Num(1), Num(2)), Relative = At(Num(1), Num(2)) - mouse, ButtonMask = held }); mouse = At(Num(1), Num(2)); GetViewport().WarpMouse(mouse); break;
                case "down": Button(button, true); break;
                case "up": Button(button, false); break;
                case "click" or "double":
                    Move(At(Num(1), Num(2))); await Frames(3);
                    for (int i = 0; i < (a[0] == "double" ? 2 : 1); i++) { Button(button, true); await Frames(2); Button(button, false); await Frames(2); }
                    break;
                case "wheel":
                    for (int i = 0; i < Math.Abs((int)Num(1)); i++) { var w = Num(1) > 0 ? MouseButton.WheelDown : MouseButton.WheelUp; Button(w, true); Button(w, false); await Frames(2); }
                    break;
                case "type": foreach (char ch in line[5..]) await KeyPress((Key)char.ToUpperInvariant(ch), ch); break;
                case "key": await KeyPress(Enum.Parse<Key>(a[1])); break;
                case "names": await Names(a.Length > 1 ? (int)Num(1) : 1); break;
                case "texts": TextFields(); break;
                case "cuts": NothingCut(); break;
                case "soldlabel": SoldOutLabel(); break;
                case "align": await Align(ShopLayout.Of((ShopForm)openForm)); break;
                case "frame": await CellFrame(new Rect2((float)Num(1), (float)Num(2), (float)Num(3), (float)Num(4))); break;
                case "light": await PressLight(Num(1), Num(2), a.Contains("spent")); break;
                case "dark": await Dark(new Rect2((float)Num(1), (float)Num(2), (float)Num(3), (float)Num(4))); break;
                case "held": await Held(a[1], new Rect2((float)Num(2), (float)Num(3), (float)Num(4), (float)Num(5))); break;
                case "reopen": await Reopen((int)Num(1)); break;
                case "idle": await Idle(); break;
                case "textsize": Settings.TextSize = (int)Num(1); await Frames(4); break;
                case "wait": await Seconds(Num(1)); break;
                case "shot": await Shot(a[1]); DumpTo(a[1]); break;
            }
            await Seconds(0.35);
            GD.Print("STEP " + line);
            foreach (var q in asked.Where(q => !q.StartsWith("MouseCursor")).GroupBy(q => q)) GD.Print($"   asked {q.Key}" + (q.Count() > 1 ? $" x{q.Count()}" : ""));
            Field<Ms2.Ui.Hud.ItemPreviewController>("itemPreview")?.Close();   // it stands over the shop
            if (Field<MovieDialog>("shopMovie")?.Host.Entity is not AsDisplayObject shown) { GD.Print("   closed"); return; }
            var text = new StringBuilder();
            Dump(text, shown, "", 0);
            if (gauge) foreach (var l in text.ToString().Split('\n').Where(l => l.Contains("m_reset"))) GD.Print("   = " + l);
            var now = text.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries).Where(l => !l.Contains("m_resetGauge") && !l.Contains("m_resetAni")).ToArray();
            if (a[0] != "form")
            {
                foreach (var l in before.Except(now).Take(14)) GD.Print("   - " + l);
                foreach (var l in now.Except(before).Take(14)) GD.Print("   + " + l);
            }
            before = now;
        }
    }


    void DumpTo(string name)
    {
        if (shotDir == null || Field<MovieDialog>("shopMovie")?.Host.Entity is not AsDisplayObject e) return;
        var text = new StringBuilder();
        Dump(text, e, "", 0);
        File.WriteAllText(Path.Combine(shotDir, name + ".txt"), text.ToString());
    }

    void NewItems(ShopController c)
    {
        c.ReadNewStart(new ShopNewStart(11000004, 106, 5, 3));
        c.ReadNewProducts(Products(0).Take(3).Select((p, i) => new ShopNewProduct { ItemId = p.ItemId, Rarity = (byte)p.Rarity, Categories = p.Categories, ProductKind = (byte)i }).ToArray());
    }

    /// <summary>Three of the shop's items in the player's bag.</summary>
    void FillBag()
    {
        var book = new ItemBook { TabOf = _ => 0, BaseSlots = Ms2Godot.Net.BagSlotTable.Load(Field<UiAssets>("assets").Packs) };
        book.Apply(new ItemMessage.LoadTab(0, Products(0).Take(3).Select((p, i) => new EquipItem { Id = p.ItemId, Uid = 1001 + i, InventorySlot = (short)i, Amount = 1, Rarity = p.Rarity }).ToList()));
        typeof(HudScene).GetField("offlineBook", Private)!.SetValue(hud, book);
        typeof(HudScene).GetField("offlineInventory", Private)!.SetValue(hud, new InventoryView(book) { RequestMove = (_, _) => { }, RequestEquip = (_, _, _) => { }, RequestSort = (_, _) => { } });
    }

    /// <summary>Drags the bag's item <paramref name="slot"/> to a point of the screen.</summary>
    async Task DragFromBag(int slot, Vector2 to)
    {
        var m = Field<MovieDialog>("inventoryMovie");
        var e = (AsDisplayObject)m.Host.Entity;
        var from = m.View.GetGlobalTransformWithCanvas() * new Vector2((float)(e.x + BagWindow.SlotX + slot * BagWindow.SlotStep + 30), (float)(e.y + BagWindow.SlotY + 30));
        Move(from); await Frames(3); Button(MouseButton.Left, true); await Frames(2);
        Move(from + new Vector2(12, 12)); await Frames(2);
        for (int i = 1; i <= 8; i++) { Move(from.Lerp(to, i / 8f)); await Frames(3); }
        await Shot($"sell{slot}");
        object stage = typeof(MovieDialog).GetField("stage", Private)!.GetValue(m);
        GD.Print("   dragged: " + stage?.GetType().GetField("dragBindId", Private)!.GetValue(stage) + ", over " + m.Host.Player.Stage.mouseX + "," + m.Host.Player.Stage.mouseY);
        Button(MouseButton.Left, false); await Frames(3);
    }

    static void StarItems(ShopController c)
    {
        c.ReadMeratStart(3);
        c.ReadMeratItems(Enumerable.Range(0, 3).Select(i => new ShopMeratItem
        {
            DisplayOrder = i,
            Product = new PremiumProduct { Id = 100 + i, ItemId = 11400003 + (i == 2 ? 9 : 0), Grade = 3, ItemCount = 1, Currency = i, Price = 300 * (i + 1), SalePrice = i == 1 ? 200 : 0, SaleTag = i, Type = 0 },
        }).ToArray());
    }
}

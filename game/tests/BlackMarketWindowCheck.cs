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
using Ms2.Net.Wire;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Display check (res://tests/black_market_window.tscn; args after `--`: --window-ui=classic|native, --size WxH, --shot-dir DIR): the
/// black market of a HudScene without a session, over a market of its own that answers searches, purchases and sales as the server does.
/// --steps FILE plays the steps of a text file and prints what the window asked, sent and showed at each. --text PERCENT: the text size.
/// </summary>
public partial class BlackMarketWindowCheck : Node
{
    public override void _Ready()
    {
        var size = new Vector2I(1280, 800);
        if (Arg("--size")?.Split('x') is [var w, var h]) size = new Vector2I(int.Parse(w), int.Parse(h));
        ScreenMode.ApplyRequest(new WindowRequest(false, false, size.X, size.Y));
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new BlackMarketWindowDriver { Name = "BlackMarketWindowDriver" });
        GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
    }

    public static string Arg(string name) => OS.GetCmdlineUserArgs().SkipWhile(a => a != name).Skip(1).FirstOrDefault();
}

/// <summary>The market the checks run on: its listings, and an answer to each request when <see cref="Answer"/> is called.</summary>
sealed class MarketFixture
{
    public const long Seller = 5, Hour = 3600, Day = 24 * Hour;
    public static long Now => DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    public readonly BlackMarketBook Book = new();
    public readonly MesoMarketBook Mesos = new();
    public readonly List<BlackMarketProduct> Listings = new(), Own = new();
    public readonly Queue<IOutPacket> Asked = new();
    /// <summary>The result code the next purchase, sale or withdrawal is refused with; 0 = it goes through.</summary>
    public int Refuse;
    public Action<string> Told = _ => { };
    readonly Ms2.Ui.Items.ItemDataTable items;
    long next = 5000;

    static readonly int[] Gear = { 11400003, 11400012, 11400014, 11500006, 11600002, 11700027, 15100002, 15100005, 15300005, 11500399, 11300009, 15500003, 13000003, 15000001 };
    static readonly int[] Piles = { 20000004, 20000013, 30000001 };

    public MarketFixture(Ms2.Ui.Items.ItemDataTable items, int listings, int own)
    {
        this.items = items;
        Book.Send = Send;
        Mesos.Send = p => Told("sent " + Say(p));
        for (int i = 0; i < listings; i++) Listings.Add(Listing(i, Seller));
        for (int i = 0; i < own; i++) Own.Add(Listing(i, 0));
    }

    BlackMarketProduct Listing(int i, long seller)
    {
        bool pile = i % 5 == 2;
        int id = pile ? Piles[i / 5 % Piles.Length] : Gear[i % Gear.Length];
        int count = pile ? 40 + i : 1;
        var p = new BlackMarketProduct
        {
            Id = next++, Count = count, UnitPrice = pile ? 125 + i : i == 4 ? 9_900_000_000 : i == 5 ? 3_000_000_000 : 1000 * (i + 1), ListedTime = Now - Hour * (i + 1),
            ExpireTime = i % 11 == 6 ? Now - 60 : Now + 2 * Day + i * Hour, ItemId = id, ItemUid = 90000 + next, Rarity = (byte)(1 + i % 6), SellerAccountId = seller,
        };
        if (i == 3) p.Bought = count;
        if (i == 7) p.SellerAccountId = 0;
        p.Item = new EquipItem { Id = id, Uid = p.ItemUid, Amount = count, Rarity = p.Rarity };
        return p;
    }

    public void Send(IOutPacket p)
    {
        Told("sent " + Say(p));
        Asked.Enqueue(p);
    }

    static string Say(object p) => p is BlackMarketSearchRequest { Condition: var c }
        ? $"search({c.MajorCategory}-{c.MinorCategory} level {c.MinLevel}-{c.MaxLevel} job {c.JobGroup:x} rank {c.Rank} name \"{c.Name}\" page {c.Page} sort {c.Sort:x} option {c.OptionSearch} enchant {c.EnchantMin}-{c.EnchantMax} sockets {c.SocketMin}-{c.SocketMax} stats {string.Join(",", c.StatMin.Zip(c.StatMax, (a, b) => a + ":" + b))})"
        : p.GetType().Name + "(" + string.Join(", ", p.GetType().GetProperties().Where(f => f.CanRead && f.Name is not ("EqualityContract" or "Op")).Select(f => f.GetValue(p))) + ")";

    /// <summary>The market's clock stands while an answer is out: pictures on a busy computer take longer than the window waits.</summary>
    public static void HoldClock(BlackMarketDialogController market, Func<bool> waiting)
    {
        long now = 0;
        market.Milliseconds = () => waiting() ? now : now = System.Environment.TickCount64;
    }

    /// <summary>Answers everything asked so far, in its order. <paramref name="sold"/>: the item on sale when it has left the bag already.</summary>
    public void Answer(EquipItem sold = null)
    {
        while (Asked.TryDequeue(out var p))
            switch (p)
            {
                case BlackMarketOwnListRequest: Book.OnBlackMarket(new BlackMarketMessage.OwnList(Own) { Mode = 1 }); break;
                case BlackMarketSearchRequest r: Book.OnBlackMarket(new BlackMarketMessage.SearchResult(Listings.Skip((r.Condition.Page - 1) * 70).Take(70).ToList()) { Mode = 4 }); break;
                case BlackMarketReferencePriceRequest r: Book.OnBlackMarket(new BlackMarketMessage.ReferencePrice(r.ItemId, r.Rarity, r.ItemId % 2 == 0 ? 0 : 1234567) { Mode = 8 }); break;
                case BlackMarketBuyRequest r: if (!Refused(5, r.Id)) Book.OnBlackMarket(new BlackMarketMessage.Bought(r.Id, r.Count) { Mode = 5 }); break;
                case BlackMarketCancelRequest r:
                    if (Refused(3, r.Id)) break;
                    Own.RemoveAll(o => o.Id == r.Id);
                    Book.OnBlackMarket(new BlackMarketMessage.OwnRemoved(r.Id, 0) { Mode = 3 });
                    break;
                case BlackMarketRegisterRequest r:
                    if (Refused(2, 0)) break;
                    var item = sold != null && sold.Uid == r.ItemUid ? InventoryController.ToItem(sold, items) : Book.FindItem(r.ItemUid);
                    var made = new BlackMarketProduct
                    {
                        Id = next++, Count = r.Count, UnitPrice = r.Price, ListedTime = Now, ExpireTime = Now + 2 * Day, ItemId = item.ItemId, ItemUid = r.ItemUid, Rarity = (byte)item.Rarity,
                        Item = new EquipItem { Id = item.ItemId, Uid = r.ItemUid, Amount = r.Count, Rarity = item.Rarity },
                    };
                    Own.Add(made);
                    Book.OnBlackMarket(new BlackMarketMessage.OwnAdded(made) { Mode = 2 });
                    break;
            }
    }

    bool Refused(byte type, long id)
    {
        if (Refuse == 0) return false;
        Book.OnBlackMarket(new BlackMarketMessage.Error(type, Refuse, id, 0, 0) { Mode = 0 });
        Refuse = 0;
        return true;
    }

    public void MesoLists(int listings, int own)
    {
        long now = Now;
        MesoMarketProduct P(int i, bool mine) => new() { Id = 700 + i + (mine ? 100 : 0), Meso = 10_000_000L * (1 + i % 5), Price = 40 + i, CreateTime = now - Hour, ExpireTime = now + (i == 1 ? -60 : 2 * Day), Own = mine };
        Mesos.OnMesoMarket(new MesoMarketMessage.Limits(new MesoMarketLimits(0.1f, 0.2f, 45, 5, 5, 30, 2, 50, 10, 1000)) { Mode = 1 });
        Mesos.OnMesoMarket(new MesoMarketMessage.Counts(1, 2) { Mode = 2 });
        Mesos.OnMesoMarket(new MesoMarketMessage.OwnList(Enumerable.Range(0, own).Select(i => P(i, true)).Select(p => (p.Id, p)).ToList()) { Mode = 4 });
        Mesos.OnMesoMarket(new MesoMarketMessage.MarketList(Enumerable.Range(0, listings).Select(i => P(i, false)).ToList()) { Mode = 7 });
    }
}

public partial class BlackMarketWindowDriver : Node
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    readonly List<string> fails = new(), asked = new();
    string shotDir;
    HudScene hud;
    Vector2 mouse;
    MarketFixture market;
    bool byHand;      // the market waits for the step "answer"
    MouseButtonMask held;
    readonly HashSet<object> listened = new();
    MessageBoxData box;

    void Check(bool ok, string what)
    {
        if (ok) return;
        fails.Add(what);
        GD.Print("black market window FAIL: " + what);
    }

    async Task Frames(int n) { for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
    async Task Seconds(double s) => await ToSignal(GetTree().CreateTimer(s), SceneTreeTimer.SignalName.Timeout);
    T Field<T>(string name) where T : class => typeof(HudScene).GetField(name, Private)?.GetValue(hud) as T;
    object Call(string name, params object[] args) => typeof(HudScene).GetMethod(name, Private)!.Invoke(hud, args);

    UiModel Model => Field<UiModel>("hudModel");
    MovieDialog Movie => Field<MovieDialog>("blackMarketMovie");
    BlackMarketDialogController Market => Field<BlackMarketDialogController>("blackMarket");
    AsDisplayObject Entity => (AsDisplayObject)Movie.Host.Entity;

    public override void _Process(double delta) { if (!byHand && market != null) market.Answer(); }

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

    void Open(int listings, int own)
    {
        Market?.CloseAtOnce();
        market = new MarketFixture(Model.Tables.Items, listings, own) { Told = asked.Add };
        market.Book.Notice += (t, _, _) => asked.Add($"notice \"{t}\"");
        market.Book.Box += t => asked.Add($"box \"{t}\"");
        Model.Player.Mesos = 5_000_000_000;
        Call("UseOfflineMarket", market.Book, market.Mesos);
        Reopen();
    }

    /// <summary>A right click on an item of the bag.</summary>
    void LayOut(long uid)
    {
        var item = market.Book.FindItem(uid);
        var slot = new List<(string Name, object Value)>();
        Ms2.Ui.Items.ItemSlot.Build(slot, item, true, 0x4415, Model, Model.ItemSlotSources);
        Market.RegisterFromBag(item, Movie.Host.ToAs(slot.ToDictionary(s => s.Name, s => s.Value)));
    }

    void Reopen()
    {
        var watch = Stopwatch.StartNew();
        long bytes = GC.GetAllocatedBytesForCurrentThread();
        Call("OpenBlackMarket");
        GD.Print($"   opened in {watch.Elapsed.TotalMilliseconds:0.0} ms, {(GC.GetAllocatedBytesForCurrentThread() - bytes) / 1024} KB");
        Market.ShowBox = d => { asked.Add($"box {d.Type} \"{d.Title}\" \"{d.Msg}\""); box = d; };
        Market.ShowText = t => asked.Add($"box \"{t}\"");
        Market.ShowTerms = (bit, title, text, cb) => { asked.Add($"terms {bit} \"{title}\" \"{text}\""); return box = new MessageBoxData(6) { Callback = cb }; };
        Market.Notice = t => asked.Add($"notice \"{t}\"");
        Market.ItemMessage = (i, t) => asked.Add($"item message {i.ItemId} \"{t}\"");
        Listen();
    }

    void Listen()
    {
        if (Movie?.Host.Player is not { } player || !listened.Add(player)) return;
        var to = player.External;
        player.External = (name, args) =>
        {
            asked.Add(name + "(" + string.Join(", ", args.Select(Say)) + ")");
            return to(name, args);
        };
    }

    static string Say(object o) => o is Ms2.Avm2.AsObject a ? "{" + string.Join(" ", new[] { "itemID", "tooltip", "text", "x", "y", "width", "height", "tooltipAlign", "onDelay",
        "categoryId", "itemName", "minLevel", "maxLevel", "jobCode", "rank", "pageNumber", "sortDataName", "isSortUp", "isOptionSearch", "enchantMinLevel", "enchantMaxLevel", "socketMinCount", "socketMaxCount", "option0", "option1", "option2", "idx", "minValue" }
        .Select(k => (k, v: a.GetDynamic(k))).Where(p => p.v is not null and not Ms2.Avm2.Undefined).Select(p => $"{p.k}={Say(p.v)}")) + "}" : o?.ToString() ?? "null";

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
        Input.ParseInputEvent(new InputEventMouseButton { Position = mouse, GlobalPosition = mouse, ButtonIndex = b, Pressed = down, ButtonMask = held });
    }

    async Task Click(double x, double y, MouseButton b = MouseButton.Left)
    {
        Move(At(x, y)); await Frames(3);
        Button(b, true); await Frames(2); Button(b, false); await Frames(2);
    }

    async Task KeyPress(Key key, char ch = '\0')
    {
        Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Unicode = ch, Pressed = true });
        await Frames(1);
        Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = false });
        await Frames(1);
    }

    /// <summary>A named object of the movie clicked in its middle, or <paramref name="dx"/>, <paramref name="dy"/> from its corner.</summary>
    async Task ClickOn(string[] path, MouseButton b, double? dx = null, double? dy = null)
    {
        if (Window != null)
        {
            var at = PlaceOf(path);
            Check(at != null, "the drawn window has no " + string.Join("/", path));
            if (at is not { } p) return;
            Move(At(p.X + (dx ?? p.Width / 2), p.Y + (dy ?? p.Height / 2))); await Frames(3);
            if (b == MouseButton.None) return;
            Button(b, true); await Frames(2); Button(b, false); await Frames(2);
            return;
        }
        var o = Call("BlackMarketObject", (object)path) as AsDisplayObject;
        Check(o != null, "no object " + string.Join("/", path));
        if (o == null) return;
        var r = o.GetBounds(null);
        Move(Movie.View.GetGlobalTransformWithCanvas() * new Vector2((float)(r.X + (dx ?? r.W / 2)), (float)(r.Y + (dy ?? r.H / 2)))); await Frames(3);
        if (b == MouseButton.None) return;
        Button(b, true); await Frames(2); Button(b, false); await Frames(2);
    }

    public override async void _Ready()
    {
        shotDir = BlackMarketWindowCheck.Arg("--shot-dir");
        if (shotDir != null) Directory.CreateDirectory(shotDir);
        try
        {
            for (int i = 0; i < 600 && hud == null; i++) { await Frames(1); hud = GetTree().CurrentScene as HudScene; }
            await Seconds(3);
            if (BlackMarketWindowCheck.Arg("--steps") is { } file) await RunSteps(File.ReadAllLines(file));
            else await CheckAll();
        }
        catch (Exception e) { Check(false, e.ToString()); }
        GD.Print(fails.Count == 0 ? "black market window: OK" : $"black market window: FAIL ({fails.Count})");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    async Task RunSteps(string[] lines)
    {
        string[] before = Array.Empty<string>();
        foreach (var line in lines.Select(l => l.Trim()).Where(l => l.Length > 0 && l[0] != '#'))
        {
            var a = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            double Num(int i) => double.Parse(a[i], CultureInfo.InvariantCulture);
            var button = a.Contains("right") ? MouseButton.Right : MouseButton.Left;
            asked.Clear();
            switch (a[0])
            {
                case "open": Open((int)Num(1), (int)Num(2)); await Seconds(0.8); break;
                case "reopen": Market.Close(); await Seconds(0.6); Reopen(); await Seconds(0.8); break;
                case "features": foreach (int id in new[] { 0x15, 0xf3, 0xf4, 0x2e, 0xc5, 0x111, 0xa3 }) GD.Print($"   feature {id:x} {FeatureTable.Names[id - 1]}: {Model.IsFeatureEnabled(id)}"); break;
                case "tables": Tables(); break;
                case "windows": Settings.OriginalInventory = a[1] == "classic"; break;
                case "mesos": market.MesoLists((int)Num(1), (int)Num(2)); break;
                case "purse": Model.Player.Mesos = (long)Num(1); break;
                case "byhand": byHand = a[1] == "on"; break;
                case "answer": market.Answer(); break;
                case "refuse": market.Refuse = (int)Num(1); break;
                case "say": box?.Callback?.Invoke((int)Num(1), box); break;
                case "count": box.ClickedTag = $"{box.ArgLong(0, 0)},{a[1]}"; box.Callback(0, box); break;
                case "bag": Call("ToggleInventory"); break;
                case "register": LayOut((long)Num(1)); break;
                case "on": await ClickOn(a[1].Split('/'), a.Contains("right") ? MouseButton.Right : a.Contains("over") ? MouseButton.None : MouseButton.Left); break;
                case "over": Move(At(Num(1), Num(2))); break;
                case "click": await Click(Num(1), Num(2), button); break;
                case "down": Button(button, true); break;
                case "up": Button(button, false); break;
                case "away": Move(new Vector2(3, 3)); break;
                case "wheel": for (int i = 0; i < Math.Abs((int)Num(1)); i++) { var w = Num(1) > 0 ? MouseButton.WheelDown : MouseButton.WheelUp; Button(w, true); Button(w, false); await Frames(2); } break;
                case "type": foreach (char ch in line[5..]) await KeyPress((Key)char.ToUpperInvariant(ch), ch); break;
                case "key": await KeyPress(Enum.Parse<Key>(a[1])); break;
                case "wait": await Seconds(Num(1)); break;
                case "shot":
                    await Shot(a[1]);
                    if (shotDir != null) File.WriteAllText(Path.Combine(shotDir, a[1] + ".txt"), Shot());
                    break;
                default: Check(false, "unknown step " + line); break;
            }
            await Seconds(0.35);
            GD.Print("STEP " + line);
            foreach (var q in asked.Where(q => !q.StartsWith("MouseCursor", StringComparison.Ordinal)).GroupBy(q => q)) GD.Print($"   asked {q.Key}" + (q.Count() > 1 ? $" x{q.Count()}" : ""));
            if (Movie?.Host.Entity is null) { GD.Print("   closed"); continue; }
            var now = Shot().Split('\n', StringSplitOptions.RemoveEmptyEntries);
            if (a[0] is not ("open" or "reopen"))
            {
                foreach (var l in before.Except(now).Take(24)) GD.Print("   - " + l);
                foreach (var l in now.Except(before).Take(24)) GD.Print("   + " + l);
            }
            before = now;
        }
    }

    /// <summary>What the data says about the market: the tabs with their lists, the option tables and the texts.</summary>
    void Tables()
    {
        var t = Model.Tables;
        void Tab(BlackMarketTable.Tab x, int depth)
        {
            GD.Print($"   tab {new string(' ', depth * 2)}{x.Id} \"{x.Name}\" option {x.OptionId} names {x.AutoCompleteName} shows its own {x.ShowIncludeLowTab}");
            foreach (var c in x.Children) Tab(c, depth + 1);
        }
        foreach (var x in t.BlackMarket.Tabs) Tab(x, 0);
        for (uint o = 0; o < 20; o++)
            if (t.BlackMarket.OptionStats(o) is { Length: > 0 } stats) GD.Print($"   option {o}: " + string.Join("; ", stats.Select(s => $"{s}: " + string.Join(", ", (t.BlackMarket.StatTable(s) ?? Array.Empty<BlackMarketTable.Stat>()).Select(q => $"{q.Name}{(q.Percent ? "%" : "")}={q.Default}")))));
        GD.Print($"   prices {t.BlackMarketSellMinPrice}..{t.BlackMarketSellMaxPrice}, {t.BlackMarketSellEndDay} days, units {string.Join(",", t.MesoMarketProductUnit)}, base {t.MesoMarketBasePrice}, locale {t.Locale}, level cap {Market?.LevelCap()}");
        foreach (int id in new[] { 0x34, 0x87, 0x295, 0x45f, 0x47d, 0x476, 0x477, 0x478, 0x91b, 0x91c, 0x91d, 0x925, 0x92a, 0x930, 0x931, 0x933, 0x935, 0x943, 0x944, 0x945, 0x947, 0x949, 0x94a, 0x9d8, 0x9d9 }) GD.Print($"   text {id:x} \"{t.Common(id)}\"");
    }
}

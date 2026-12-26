using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Godot;
using Ms2.Avm2.Flash;
using Ms2.Formats.Options;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Display check (res://tests/enchant_window.tscn; args after `--`: --window-ui=classic|native, --size WxH, --shot-dir DIR, --global, --text PERCENT, --scale PERCENT):
/// the enchant window of a HudScene without a session, over a book of its own whose server answers are steps. The same steps run in
/// either window, each leaving a shot. Quits with 0 when every step holds. --steps FILE plays the steps of a text file instead.
/// </summary>
public partial class EnchantWindowCheck : Node
{
    public override void _Ready()
    {
        var size = new Vector2I(1280, 720);
        if (Arg("--size")?.Split('x') is [var w, var h]) size = new Vector2I(int.Parse(w), int.Parse(h));
        if (Has("--phone")) (Settings.OriginalInventory, Settings.TouchWindows) = (false, Ms2.Formats.Options.TouchOptions.Mode.On);
        if (Arg("--text") is { } text) Settings.TextSize = int.Parse(text);
        if (Arg("--scale") is { } scale) Settings.UiScale = int.Parse(scale);
        ScreenMode.ApplyRequest(new WindowRequest(false, false, size.X, size.Y));
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new EnchantWindowDriver { Name = "EnchantWindowDriver" });
        GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
    }

    public static string Arg(string name) => OS.GetCmdlineUserArgs().SkipWhile(a => a != name).Skip(1).FirstOrDefault();
    public static bool Has(string name) => OS.GetCmdlineUserArgs().Contains(name);
}

public partial class EnchantWindowDriver : Node
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    readonly List<string> fails = new();
    readonly List<string> asked = new();
    readonly Dictionary<long, Item> bag = new();
    string shotDir;
    HudScene hud;
    Vector2 mouse;
    ItemEnchantBook book;
    int have, closed;
    long picked;

    void Check(bool ok, string what)
    {
        if (ok) return;
        fails.Add(what);
        GD.Print("enchant window FAIL: " + what);
    }

    async Task Frames(int n) { for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
    async Task Seconds(double s) => await ToSignal(GetTree().CreateTimer(s), SceneTreeTimer.SignalName.Timeout);
    T Field<T>(string name) where T : class => typeof(HudScene).GetField(name, Private)?.GetValue(hud) as T;
    object Call(string name, params object[] args) => typeof(HudScene).GetMethod(name, Private)!.Invoke(hud, args);

    MovieDialog Movie => changing ? ChangeMovie : Field<MovieDialog>("itemEnchantMovie");
    ItemEnchantDialogController Window => Field<ItemEnchantDialogController>("itemEnchant");
    Ms2.Ui.GameTables Tables => Field<Ms2.Ui.UiModel>("hudModel").Tables;

    async Task Shot(string name)
    {
        await Frames(3);
        if (shotDir == null) return;
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = GetViewport().GetTexture().GetImage();
        image?.SavePng(Path.Combine(shotDir, name + ".png"));
    }

    int[] gearIds;

    /// <summary>Gear the enchant window takes: two of each kind, from the data itself.</summary>
    int[] Gear => gearIds ??= new[] { 150, 130, 114, 153, 115, 113, 117, 116, 155, 122, 151, 131 }.SelectMany(kind => Enumerable.Range(kind * 100000, 5000)
        .Where(id => Tables.Items.Get(id) is { } && Item.Create(Tables.Items, id, 1) is { } item && Tables.ItemOptions.InEnchantLimit(item)
            && !string.IsNullOrEmpty(Tables.ItemName(id))).Take(2)).ToArray();

    async Task PrepareArt()
    {
        if (!Settings.OriginalInventory)
        {
            if (typeof(HudScene).GetField("enchantArtStarted", Private)!.GetValue(hud) is not Task started)
            {
                Call("PrepareEnchantArt");
                started = typeof(HudScene).GetField("enchantArtStarted", Private)!.GetValue(hud) as Task;
            }
            if (started != null) await started;
        }
    }

    /// <summary>The window with <paramref name="gear"/> items that can be enchanted and as many catalysts of its own kind.</summary>
    async Task Open(bool peachy, int gear, int catalysts)
    {
        bag.Clear();
        picked = 0;
        have = 12;
        GD.Print($"   gear kinds {string.Join(' ', Gear)}");
        for (int i = 0; i < gear + catalysts; i++)
        {
            var item = Item.Create(Tables.Items, i < gear ? Gear[i % Gear.Length] : Gear[0], 1);
            if (item == null) continue;
            item.Uid = i < gear ? 1 + i : 1001 + i - gear;
            item.EnchantLevel = i < gear ? i % 15 : 0;
            item.Rarity = i < gear ? 1 + i % 6 : 1;
            item.Record = new EquipItem { Id = item.ItemId, Uid = item.Uid, Rarity = item.Rarity };
            item.Record.Enchant.Level = item.EnchantLevel;
            item.Record.Enchant.Version = 1;
            item.Record.Enchant.Charge = peachy ? 1 : 0;
            foreach (int stat in new[] { 1, 26, 27, 28 }) item.Record.Options.Stat[0][stat] = 200;
            bag[item.Uid] = item;
        }
        book = new ItemEnchantBook { Find = u => bag.GetValueOrDefault(u), CanEnchantItem = _ => true, IsGms2 = EnchantWindowCheck.Has("--global") };
        book.Send = p =>
        {
            if (p is ItemEnchantSelectRequest r) picked = r.Uid;
            if (p is ItemEnchantFailStackRequest c) Callable.From(() => book.Apply(new ItemEnchantMessage.FailStackInfo(c.FailStack, book.FailStackCount, book.FailStackUids, book.Rates))).CallDeferred();
            asked.Add($"sent {p}");
        };
        book.AskSign = () => () => true;   // what a step leaves unanswered was refused without a word
        book.SetModeByName(peachy ? "expMode" : "");
        await PrepareArt();
        var watch = Stopwatch.StartNew();
        long bytes = GC.GetAllocatedBytesForCurrentThread();
        ShowEnchant();
        double ms = watch.Elapsed.TotalMilliseconds;
        await Frames(2);
        Check(Window.Native == null == Settings.OriginalInventory, "opened " + (Window.Native == null ? "as the movie" : "natively"));
        GD.Print(FormattableString.Invariant($"   opened in {ms:0.0} ms, {(GC.GetAllocatedBytesForCurrentThread() - bytes) / 1024} KB, {1 + Movie.View.NodeCount()} nodes"));
        Window.ShowData = d => asked.Add($"box {d.Type} \"{d.Msg}\"");
    }

    void ShowEnchant() =>
        Call("ShowItemEnchant", book, (Func<int, IEnumerable<Item>>)(cat => cat == 0 ? bag.Values.ToArray() : Array.Empty<Item>()), (Func<int, int>)(_ => have),
            (Func<long>)(() => 0), (Action)(() => closed++), null, book.IsGms2, null, null);

    /// <summary>The window is closed and opened again in one frame.</summary>
    async Task Twice()
    {
        var old = Movie;
        if (changing) { Change.Close(); ShowChange(null, 0); }
        else { Window.Close(); ShowEnchant(); Window.ShowData = d => asked.Add($"box {d.Type} \"{d.Msg}\""); }
        Check(Movie != old && Movie.View.Native != null == !Settings.OriginalInventory, "opened again in the same frame");
        await Frames(3);
        Check(!IsInstanceValid(old) || old.Released, "the closed one is gone");   // its nodes go over the next frames
        Check(Movie.IsVisibleInTree(), "the new one is there");
    }

    internal static int FirstTagged(Ms2.Ui.GameTables tables, string tag) =>
        Enumerable.Range(40100000, 100000).FirstOrDefault(id => tables.Items.Get(id)?.StringTag == tag && !string.IsNullOrEmpty(tables.ItemName(id)));

    /// <summary>The server's answer to the chosen item: <paramref name="stack"/> counts to charge, <paramref name="copies"/> catalysts of the item.</summary>
    void Info(int options, int copies, byte protect)
    {
        var item = bag[picked];
        var ingredients = new List<EnchantIngredient>();
        foreach (string tag in new[] { "Onix", "ChaosOnix", "CrystalPiece" })
            if (FirstTagged(Tables, tag) is var id and > 0) ingredients.Add(new EnchantIngredient(id, ItemTags.ByName(tag), 4 + 5 * ingredients.Count));
        book.Apply(new ItemEnchantMessage.Info((short)book.ExpMode, item.Uid, ingredients, 0,
            new[] { 1, 26, 27, 28 }.Take(options).ToDictionary(s => s, s => 40 + s), new EnchantRates(book.ExpMode == 2 ? 100 : 30, copies, 0, 0, 0),
            protect, 0, (byte)(copies > 0 ? 1 : 0), Gear[0], 1, copies)
        { OptionRates = new[] { 1, 26, 27, 28 }.Take(options).ToDictionary(s => s, _ => 0.1f) });
    }

    /// <summary>A point of the window (its own coordinates) on the screen.</summary>
    Vector2 At(double x, double y)
    {
        var e = (AsDisplayObject)Movie.Host.Entity;
        return Movie.View.GetGlobalTransformWithCanvas() * new Vector2((float)(e.x + x), (float)(e.y + y));
    }

    void Move(Vector2 p)
    {
        GetViewport().WarpMouse(p);
        Input.ParseInputEvent(new InputEventMouseMotion { Position = p, GlobalPosition = p, Relative = p - mouse });
        mouse = p;
    }

    void Button(MouseButton b, bool down) => Input.ParseInputEvent(new InputEventMouseButton
    {
        Position = mouse, GlobalPosition = mouse, ButtonIndex = b, Pressed = down, ButtonMask = down && b == MouseButton.Left ? MouseButtonMask.Left : 0,
    });

    async Task Click(double x, double y)
    {
        Move(At(x, y)); await Frames(3);
        Button(MouseButton.Left, true); await Frames(2); Button(MouseButton.Left, false); await Frames(2);
    }

    public override async void _Ready()
    {
        shotDir = EnchantWindowCheck.Arg("--shot-dir");
        if (shotDir != null) Directory.CreateDirectory(shotDir);
        try
        {
            for (int i = 0; i < 600 && hud == null; i++) { await Frames(1); hud = GetTree().CurrentScene as HudScene; }
            await Seconds(3);
            await RunSteps(EnchantWindowCheck.Arg("--steps") is { } file ? File.ReadAllLines(file) : OnPhone ? PhoneSurvey : Survey);
        }
        catch (Exception e) { Check(false, e.ToString()); }
        GD.Print(fails.Count == 0 ? "enchant window: OK" : $"enchant window: FAIL ({fails.Count})");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    static readonly string[] Survey =
    {
        "open ophelia 22 6", "away", "wait 0.6", "shot empty", "align", "cost empty", "item 2", "wait 0.2", "shot asked", "info 3 0 0", "away", "wait 1", "shot chosen", "align", "cost chosen", "item 5", "info 1 2 0", "away", "wait 1",
        "shot stack", "align", "catalyst 0", "catalyst 1", "shot put", "press", "success", "wait 0.8", "shot film-a", "wait 0.45", "shot film-b", "wait 0.4", "shot film-c", "wait 1.5", "away", "wait 0.6", "shot done", "wait 3", "shot rest",
        "open ophelia 5 0", "item 1", "info 3 0 1", "wait 1", "press", "failure", "wait 3.4", "away", "wait 0.6", "shot failed",
        "open peachy 5 3", "item 3", "info 3 0 0", "away", "wait 1", "shot peachy", "align", "charge 6000", "wait 0.3", "shot charging", "wait 1.2", "shot charged",
        "change 8", "shot c-wait", "first", "item 2", "accept", "wait 1.2", "away", "wait 0.5", "is 2", "shot c-chosen", "press", "is 2", "yes", "is 3", "press", "is 3", "roll 7", "wait 0.4", "shot c-film-a", "wait 0.4", "shot c-film-b", "wait 1.9",
        "away", "wait 0.5", "shot c-choice", "click 268 510", "wait 0.3", "shot c-new", "press", "applied 7", "wait 1.9", "is 4", "away", "wait 0.4", "shot c-kept",
        "change 4", "kms unanswered 2", "kms wait 2.2", "kms is 3", "kms shot c-unanswered", "kms press", "kms applied 0", "kms wait 1.9", "kms is 4", "item 1", "accept", "wait 1.2", "is 2", "press", "refused 3", "wait 0.4", "shot c-refused",
        "twice", "item 2", "accept", "wait 1.2", "away", "wait 0.5", "is 2", "shot c-twice",
        "open ophelia 5 0", "twice", "item 1", "info 3 0 0", "away", "wait 1.2", "shot twice",
        // drawn another way while an enchant is out: the answer comes in the new one
        "open ophelia 5 3", "close", "item 1", "info 3 2 0", "wait 1", "catalyst 0", "press", "windows classic", "wait 0.5", "shot s-movie", "success", "wait 1", "shot s-movie-film", "wait 3", "windows native",
        "open ophelia 5 0", "item 1", "info 3 0 0", "wait 1", "press", "failure", "wait 0.5", "windows classic", "windows native", "wait 0.4", "shot s-film", "wait 3.4", "away", "wait 0.5", "shot s-done",
    };

    async Task RunSteps(string[] lines)
    {
        foreach (var line in lines.Select(l => l.Trim()).Where(l => l.Length > 0 && l[0] != '#'))
        {
            var a = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            // the global server tells nothing of an earlier result
            if (a[0] == "kms") { if (Global) continue; a = a[1..]; }
            double Num(int i) => double.Parse(a[i], CultureInfo.InvariantCulture);
            asked.Clear();
            if (!await ChangeStep(a) && (!OnPhone || !await PhoneStep(a))) switch (a[0])
            {
                case "open": await Open(a[1] == "peachy", (int)Num(2), (int)Num(3)); await Seconds(0.5); break;
                case "item": await Click(EnchantWindow.BagX + 30 + Num(1) % 4 * 63, EnchantWindow.ItemsY + 30 + Math.Floor(Num(1) / 4) * 63); break;
                case "catalyst": await Click(EnchantWindow.BagX + 30 + Num(1) % 4 * 63, EnchantWindow.CatalystsY + 30 + Math.Floor(Num(1) / 4) * 63); break;
                case "press": await Click(EnchantWindow.ButtonX + EnchantWindow.ButtonWidth / 2, EnchantWindow.ButtonY + EnchantWindow.ButtonHeight / 2); break;
                case "info": Info((int)Num(1), (int)Num(2), (byte)Num(3)); break;
                case "stack": book.Apply(new ItemEnchantMessage.FailStackInfo((int)Num(1), (int)Num(2), Array.Empty<long>(), new EnchantRates(30, 0, 0, (float)Num(1), 0))); break;
                case "charge":
                    var charged = bag[picked];
                    charged.Record.Enchant.Charge = (int)Num(1);
                    book.Apply(new ItemEnchantMessage.ChargeChanged(charged.Uid, (int)Num(1)));
                    break;
                case "success" or "failure":
                    var i = bag[picked];
                    var after = new EquipItem { Id = i.ItemId, Uid = i.Uid, Rarity = i.Rarity };
                    after.Enchant.Version = 1;
                    after.Enchant.Level = i.EnchantLevel + (a[0] == "success" ? 1 : 0);
                    foreach (int stat in new[] { 1, 26, 27, 28 }) after.Options.Stat[0][stat] = 200;
                    if (a[0] == "success") book.Apply(new ItemEnchantMessage.Success(i.Uid, after, new Dictionary<int, int> { [1] = 60, [26] = 60, [27] = 60 }) { OptionRates = new Dictionary<int, float> { [1] = .1f, [26] = .1f, [27] = .1f } });
                    else book.Apply(new ItemEnchantMessage.Failure(i.Uid, after, 0, 0, 0, a.Length > 1 ? (int)Num(1) : 1));
                    break;
                case "taken": book.Apply(new ItemEnchantMessage.FailStackList(a.Length - 1, a.Skip(1).Select(long.Parse).ToArray())); break;
                case "sale":        // percent, by an event; both windows
                    Window.SaleRate = () => (float)Num(1) / 100f;
                    if (Change is { } c) c.SaleRate = _ => (uint)(Num(1) * 100);
                    break;
                case "have": have = (int)Num(1); Window.BagChanged(); break;
                case "windows": Settings.OriginalInventory = a[1] == "classic"; Call("ShowNativeParts"); await Frames(2); Check(Window.Native == null == Settings.OriginalInventory, "the open window did not change to " + a[1]); break;
                case "close": Change?.Close(); break;      // the other window, which lies over this one
                case "twice": await Twice(); break;
                case "away": Move(new Vector2(3, 3)); break;
                case "move": Move(At(Num(1), Num(2))); break;
                case "down": Button(MouseButton.Left, true); break;
                case "up": Button(MouseButton.Left, false); break;
                case "click": await Click(Num(1), Num(2)); break;
                case "wheel": for (int n = 0; n < Math.Abs((int)Num(1)); n++) { var w = Num(1) > 0 ? MouseButton.WheelDown : MouseButton.WheelUp; Button(w, true); Button(w, false); await Frames(2); } break;
                case "wait": await Seconds(Num(1)); break;
                case "shot": await Shot(a[1]); break;
                case "align": await Align(); break;
                case "cost": await Cost(a[1]); break;
                default: Check(false, "unknown step " + line); break;
            }
            if (a[0] is not ("wait" or "success" or "failure" or "shot" or "charge")) await Frames(6);
            GD.Print("STEP " + line + (asked.Count > 0 ? "   asked " + string.Join("; ", asked) : ""));
        }
    }
}

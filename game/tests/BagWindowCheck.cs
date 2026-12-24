using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Godot;
using Ms2.Avm2.Flash;
using Ms2.Formats.Options;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using Ms2Godot.Ui;
using Ms2Godot.Ui.Native;

namespace Ms2Godot.Tests;

/// <summary>
/// Display check (res://tests/bag_window.tscn; args after `--`: --bag-ui=classic|native, --size WxH, --shot-dir DIR): the
/// inventory window of a HudScene without a session, filled with one item per slot state (grades, enchant, locks, worn, sealed,
/// pets, skins, stacks, cooldown, quest marks), a full tab and an empty one, and driven with real mouse and key events. The same
/// steps run in either window, each leaving a shot, so two runs give the pictures to compare. It checks what the controller was
/// asked (the same in both). Quits with 0 when every step holds, else 1.
/// </summary>
public partial class BagWindowCheck : Node
{
    public override void _Ready()
    {
        var size = new Vector2I(1280, 720);
        foreach (var a in OS.GetCmdlineUserArgs().SkipWhile(a => a != "--size").Skip(1).Take(1))
            if (a.Split('x') is [var w, var h]) size = new Vector2I(int.Parse(w), int.Parse(h));
        ScreenMode.ApplyRequest(new WindowRequest(false, false, size.X, size.Y));
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new BagWindowDriver { Name = "BagWindowDriver" });
        GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
    }
}

public partial class BagWindowDriver : Node
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    readonly List<string> fails = new(), asked = new();
    string shotDir;
    HudScene hud;
    int shot;
    Vector2 mouse;

    void Check(bool ok, string what)
    {
        if (ok) return;
        fails.Add(what);
        GD.Print("bag window FAIL: " + what);
    }

    async Task Frames(int n) { for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }

    async Task Seconds(double s) => await ToSignal(GetTree().CreateTimer(s), SceneTreeTimer.SignalName.Timeout);

    T Field<T>(string name) where T : class => typeof(HudScene).GetField(name, Private)?.GetValue(hud) as T;
    void Set(string name, object value) => typeof(HudScene).GetField(name, Private)!.SetValue(hud, value);

    async Task Shot(string name)
    {
        await Frames(3);
        if (shotDir == null) return;
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = GetViewport().GetTexture().GetImage();
        image?.SavePng(Path.Combine(shotDir, $"{++shot:00}-{name}.png"));
    }

    AsDisplayObject Entity => (AsDisplayObject)Field<MovieDialog>("inventoryMovie").Host.Entity;

    /// <summary>A point of the window (its own coordinates) on the screen.</summary>
    Vector2 At(double x, double y)
    {
        var e = Entity;
        return Field<MovieDialog>("inventoryMovie").View.GetGlobalTransformWithCanvas() * new Vector2((float)(e.x + x), (float)(e.y + y));
    }

    static (double X, double Y) SlotAt(int shown) => (BagWindow.SlotX + shown % 6 * BagWindow.SlotStep + 30, BagWindow.SlotY + shown / 6 * BagWindow.SlotStep + 30);

    void Move(Vector2 p, MouseButtonMask held = 0)
    {
        GetViewport().WarpMouse(p);   // a drop asks the display for the pointer, not the last event
        Input.ParseInputEvent(new InputEventMouseMotion { Position = p, GlobalPosition = p, Relative = p - mouse, ButtonMask = held });
        mouse = p;
    }

    void Button(MouseButton b, bool down, bool twice = false) => Input.ParseInputEvent(new InputEventMouseButton
    {
        Position = mouse, GlobalPosition = mouse, ButtonIndex = b, Pressed = down, DoubleClick = twice,
        ButtonMask = down ? b == MouseButton.Right ? MouseButtonMask.Right : MouseButtonMask.Left : 0,
    });

    async Task Click(Vector2 p, MouseButton b = MouseButton.Left)
    {
        Move(p); await Frames(2);
        Button(b, true); await Frames(2);
        Button(b, false); await Frames(2);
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

    public override void _Ready()
    {
        var args = OS.GetCmdlineUserArgs();
        for (int i = 0; i + 1 < args.Length; i++) if (args[i] == "--shot-dir") shotDir = args[i + 1];
        if (shotDir != null) DirAccess.MakeDirRecursiveAbsolute(shotDir);
        _ = Guarded();
    }

    async Task Guarded()
    {
        try { await Run(); }
        catch (Exception e) { Check(false, e.ToString()); }
        GD.Print("bag window: " + (fails.Count == 0 ? "OK" : $"FAIL {fails.Count}"));
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    readonly Dictionary<long, string> states = new();

    /// <summary>One item per slot state in the first tab, more equipment than the window shows in the second, none in the others.</summary>
    ItemBook Fill(UiModel model)
    {
        var list = new List<EquipItem>();
        var used = new HashSet<int>();
        long now = new DateTimeOffset(model.Now).ToUnixTimeSeconds();
        var all = model.Tables.Items;
        var known = all.Ids().Select(all.Get).Where(d => d != null).ToList();
        void Add(string state, Func<ItemData, bool> kind, int rarity = 1, Action<EquipItem> change = null, int amount = 1)
        {
            var d = known.FirstOrDefault(d => kind(d) && !used.Contains(d.Id));
            if (d == null) { GD.Print("bag window: no item for " + state); return; }
            used.Add(d.Id);
            var e = new EquipItem { Id = d.Id, Uid = 1001 + list.Count, InventorySlot = (short)list.Count, Amount = amount, Rarity = rarity };
            change?.Invoke(e);
            states[e.Uid] = state;
            list.Add(e);
        }
        static bool Gear(ItemData d) => d.IsEquip && !d.HasSkinType && !d.IsCashItem && !d.PCBang && !d.Vip && !d.Wedding;
        for (int g = 1; g <= 6; g++) Add("grade" + g, Gear, g);
        Add("enchant", Gear, 4, e => e.Enchant.Level = 15);
        Add("locked", Gear, 3, e => e.LockState = 1);
        Add("unlocking", Gear, 3, e => e.UnlockTime = now + 100000);
        Add("worn", Gear, 2);
        Add("itemlock", Gear, 2);
        Add("disable", Gear, 2);
        Add("condition", Gear, 2);
        Add("seal", Gear, 2);
        Add("color", Gear, 2);
        Add("expiring", Gear, 2, e => e.ExpiryTime = now + 3600);
        Add("bound", Gear, 4, e => { e.Transfer.HasBinding = true; e.Transfer.BindingId = 7; e.Transfer.BindingName = "a"; });
        for (int g = 1; g <= 4; g++) Add("pet" + g, d => d.IsPetItem, g);
        Add("petskin", d => d.GemSubtype == 11, 3);
        Add("cash", d => d.IsCashItem && !d.HasSkinType && !d.IsPetItem);
        Add("skin", d => d.HasSkinType && !d.IsCashItem);
        Add("pcbang", d => d.PCBang);
        Add("vip", d => d.Vip);
        Add("wedding", d => d.Wedding);
        Add("gemstone", d => d.IsGemstone, 4);
        Add("lapenshard", d => d.IsLapenshard, 3);
        Add("piece", d => d.IsPieceItem);
        Add("quest0", d => d.IsConsumable && d.IsStackable && d.SkillId == 0);
        Add("quest1", d => d.IsConsumable && d.IsStackable && d.SkillId == 0);
        Add("stack7", d => d.IsConsumable && d.IsStackable && d.SkillId == 0, 1, null, 7);
        Add("stack9999", d => d.IsStackable && d.SkillId == 0, 2, null, 9999);
        Add("cool45", d => d.SkillId != 0 && d.IsStackable && !d.IsLapenshard, 1, null, 50);
        Add("cool600", d => d.SkillId != 0 && d.IsStackable && !d.IsLapenshard, 1, null, 50);
        var full = known.Where(d => Gear(d) && !used.Contains(d.Id)).Where((_, i) => i % 37 == 0).Take(60)
            .Select((d, i) => new EquipItem { Id = d.Id, Uid = 2001 + i, InventorySlot = (short)i, Amount = 1, Rarity = 1 + i % 6 }).ToList();
        var baseSlots = Ms2Godot.Net.BagSlotTable.Load(Field<UiAssets>("assets").Packs);
        var book = new ItemBook { TabOf = id => used.Contains(id) ? 0 : 1, BaseSlots = baseSlots };
        book.Apply(new ItemMessage.LoadTab(0, list));
        book.Apply(new ItemMessage.ExpandCount(1, 24));
        book.Apply(new ItemMessage.LoadTab(1, full));
        return book;
    }

    /// <summary>The window's pictures were flattened on the worker before its first open (only a plate stretched to its number is
    /// made when it is drawn), and they are the pictures the main thread makes from the same movie.</summary>
    void CheckPreparedArt()
    {
        var pics = Field<Ms2Godot.Ui.Native.NativeWindowArt>("bagArt").Pictures;
        string[] plates = { "export_icon_enchant", "export_icon_unlimited", "export_slot_itemcount", "export_icon_item_season" };
        var late = pics.Late.Except(plates).ToList();
        Check(late.Count == 0, "pictures flattened at the open: " + string.Join(", ", late.Take(8)));
        var fresh = new NativePictures(new NativeArt(Field<UiAssets>("assets")), "uiinventorydialog");
        BagCanvas.Ask(fresh);
        var made = pics.Made.ToDictionary(p => p.Name, p => p.Picture);
        int compared = 0, quads = 0;
        foreach (var (name, want) in fresh.Made)
        {
            if (!made.TryGetValue(name, out var got)) { Check(false, "not prepared: " + name); continue; }
            if (!got.Ready) continue;       // not drawn yet: it has no textures
            compared++; quads += want.Quads.Count;
            Check(got.Quads.SequenceEqual(want.Quads) && got.Texts.Count == want.Texts.Count && got.Left.SequenceEqual(want.Left) && got.Cut == want.Cut, "prepared picture differs: " + name);
        }
        GD.Print("bag window: left out: " + string.Join("; ", pics.Missing));
        GD.Print("bag window: atlases kept: " + string.Join("; ", pics.AtlasFiles().Select(f =>
            Field<UiAssets>("assets").Atlas(f) is ImageTexture t ? $"{f} {t.GetWidth()}x{t.GetHeight()} {t.GetFormat()}" : f)));
        GD.Print($"bag window: {compared} prepared pictures ({quads} pieces) equal the main thread's, {pics.Late.Count} made at the open");
        Check(compared > 100 && quads > 100, $"few pictures compared: {compared}");
    }

    /// <summary>The pixels of a part of the window (its own coordinates), read back from the screen.</summary>
    async Task<byte[]> Pixels(double x, double y, double w, double h)
    {
        await Frames(3);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = GetViewport().GetTexture().GetImage();
        Vector2 a = At(x, y), b = At(x + w, y + h);
        using var part = image.GetRegion(new Rect2I((Vector2I)a, (Vector2I)(b - a)));
        return part.GetData();
    }

    /// <summary>The look of the button in this box of the window while it is held, left and met again.</summary>
    async Task Held(string what, double x, double y, double w, double h)
    {
        var part = new Rect2(At(x, y), At(x + w, y + h) - At(x, y));
        var player = Field<MovieDialog>("inventoryMovie").Host.Player;
        var to = player.External;
        int tooltips = 0;
        player.External = (name, args) => { if (name == "Tooltip" && args[0] is "createTooltip") tooltips++; return to(name, args); };
        var wrong = await HeldLight.Wrong(this, what, part, At(300, 20),
            (p, held) => Move(p, held ? MouseButtonMask.Left : 0), down => Button(MouseButton.Left, down));
        player.External = to;
        GD.Print($"   held {what}: {tooltips} tooltips");
        Check(wrong == null, wrong);
    }

    /// <summary>The native window redraws its texts when the interface font or the text size changes: while it is open with the
    /// mouse away (nothing else wakes it), and at the next open when it was closed.</summary>
    async Task CheckFontChange()
    {
        var open = typeof(HudScene).GetMethod("OpenInventory", Private)!;
        void HideLight()    // the light that runs along the title is never the same twice
        {
            var canvas = typeof(As3View).GetField("NativeContent", Private)!.GetValue(Field<MovieDialog>("inventoryMovie").View);
            var layer = canvas!.GetType().GetField("sweep", Private)!.GetValue(canvas);
            RenderingServer.CanvasItemSetVisible((Rid)layer!.GetType().GetField("Id")!.GetValue(layer)!, false);
        }
        async Task<(byte[] Title, byte[] Buttons, byte[] Hint)> Look() => (await Pixels(60, 8, 300, 26),
            await Pixels(14, BagWindow.ButtonY, 540, 4 * BagWindow.ButtonStep), await Pixels(BagWindow.SearchX, BagWindow.SearchY, BagWindow.SearchWidth, 28));
        bool Same((byte[] Title, byte[] Buttons, byte[] Hint) a, (byte[] Title, byte[] Buttons, byte[] Hint) b) =>
            a.Title.SequenceEqual(b.Title) && a.Buttons.SequenceEqual(b.Buttons) && a.Hint.SequenceEqual(b.Hint);
        async Task Reopen()
        {
            open.Invoke(hud, null);
            Move(new Vector2(5, 5));
            await Seconds(1);
            HideLight();
        }
        bool font = Settings.ReadableFont;
        int size = Settings.TextSize;
        foreach (var (name, change, back) in new (string, Action, Action)[]
        {
            ("font", () => Settings.ReadableFont = !font, () => Settings.ReadableFont = font),
            ("text size", () => Settings.TextSize = size == 125 ? 100 : 125, () => Settings.TextSize = size),
        })
        {
            await Reopen();
            var before = await Look();
            change(); await Seconds(0.5);
            var idle = await Look();
            await Shot(name.Replace(' ', '-'));
            // the boxes of these texts are too low for a larger text, so the text size leaves them as they are, as in the movie
            if (name == "font") Check(!before.Title.SequenceEqual(idle.Title) && !before.Buttons.SequenceEqual(idle.Buttons) && !before.Hint.SequenceEqual(idle.Hint),
                "another font: the title, the button texts and the search hint of the open window change");
            await Reopen();
            var fresh = await Look();
            Check(Same(fresh, idle), $"another {name}: the open window looks as a newly opened one");
            Field<InventoryController>("inventory").CloseAtOnce(); await Frames(3);
            back();
            await Reopen();
            var again = await Look();
            Check(Same(again, before), $"the {name} set back while the window was closed counts at its next open");
        }
        Field<InventoryController>("inventory").CloseAtOnce(); await Frames(3);
    }

    /// <summary>A name longer than its row is cut at the row's text field, as the movie's field cuts it.</summary>
    async Task CheckLongName()
    {
        typeof(HudScene).GetMethod("OpenInventory", Private)!.Invoke(hud, null);
        Move(new Vector2(5, 5));
        await Seconds(1);
        var canvas = typeof(As3View).GetField("NativeContent", Private)!.GetValue(Field<MovieDialog>("inventoryMovie").View);
        IBagWindow win = (BagWindow)canvas!.GetType().GetField("win", Private)!.GetValue(canvas)!;
        async Task<(byte[] Name, byte[] Past)> With(string name)
        {
            win.SetCandidates(new[] { name });
            await Seconds(0.2);
            return (await Pixels(BagWindow.CandidateX + 5, BagWindow.CandidateY, 300, BagWindow.CandidateHeight),
                await Pixels(BagWindow.CandidateX + BagWindow.CandidateWidth + 2, BagWindow.CandidateY, 60, BagWindow.CandidateHeight));
        }
        var brief = await With("mmm");
        var full = await With(new string('m', 90));
        await Shot("long-name");
        Check(!brief.Name.SequenceEqual(full.Name), "the long name shows in its row");
        Check(brief.Past.SequenceEqual(full.Past), "a long name ends at its row's field");
        Field<InventoryController>("inventory").CloseAtOnce(); await Frames(3);
    }

    /// <summary>A tab with something new shows its mark, and the window stays the native one.</summary>
    async Task CheckNewTab()
    {
        typeof(HudScene).GetMethod("OpenInventory", Private)!.Invoke(hud, null);
        Move(new Vector2(5, 5));
        await Seconds(1);
        var canvas = typeof(As3View).GetField("NativeContent", Private)!.GetValue(Field<MovieDialog>("inventoryMovie").View);
        IBagWindow win = (BagWindow)canvas!.GetType().GetField("win", Private)!.GetValue(canvas)!;
        Task<byte[]> Tab(double x, double w) => Pixels(BagWindow.TabX + x, BagWindow.TabY + 2 * BagWindow.TabStep, w, BagWindow.TabStep);
        const double Mark = 104;    // where the mark starts in the stretched tab
        win.SetTabNew(2, false);
        byte[] plain = await Tab(Mark, BagWindow.TabWidth - Mark), past = await Tab(BagWindow.TabWidth, 6);
        win.SetTabNew(2, true); await Seconds(0.3);
        await Shot("new-tab");
        Check(Field<InventoryController>("inventory").Native != null, "a new item in a tab keeps the native window");
        byte[] marked = await Tab(Mark, BagWindow.TabWidth - Mark), beside = await Tab(BagWindow.TabWidth, 6);
        Check(!plain.SequenceEqual(marked), "the tab shows its mark");
        Check(past.SequenceEqual(beside), "the mark ends inside its tab");
        Field<InventoryController>("inventory").CloseAtOnce(); await Frames(3);
    }

    /// <summary>UI packs that lack a part of the native window (a player's own or damaged ones): the original window opens, never
    /// an empty one.</summary>
    async Task CheckDamagedPack()
    {
        const string Movie = "uiinventorydialog";
        var assets = Field<UiAssets>("assets");
        void Set(string name, object value) => typeof(HudScene).GetField(name, Private)!.SetValue(hud, value);
        void Forget(Task<NativeWindowArt> art) { Set("bagArt", null); Set("bagArtBroken", false); Set("bagArtStarted", art); }
        Task<NativeWindowArt> Art(Action<NativePictures> more, string movie = Movie) => NativeWindowArt.Start(assets, movie, p => { BagCanvas.Ask(p); more(p); });
        async Task Opens(string what)
        {
            typeof(HudScene).GetMethod("OpenInventory", Private)!.Invoke(hud, null);
            var first = Field<InventoryController>("inventory");
            if (first.Native != null) first.TakePlace((20, 100));    // as beside a storage: the window that replaces it stands there too
            await Seconds(0.6); await Shot("damaged");
            if (first != Field<InventoryController>("inventory")) Check(Entity.x == 20 && Entity.y == 100, $"{what}: the original window stands where the native one stood ({Entity.x},{Entity.y})");
            Check(Field<InventoryController>("inventory") is { } c && c.Native == null && Field<MovieDialog>("inventoryMovie") is { Loaded: true }, what + ": the original window opens");
            Field<InventoryController>("inventory")?.CloseAtOnce(); await Frames(3);
        }
        Forget(Art(p => p.Get("no_such_symbol")));
        await Opens("a symbol is missing");
        Forget(Art(_ => { }, "no_such_movie"));
        await Opens("the layout is missing");
        Forget(Art(p =>
        {
            var quads = p.Made.First(m => m.Picture.Quads.Count > 0).Picture.Quads;
            quads[0] = quads[0] with { File = "no_such_atlas.dds" };
        }));
        await Opens("an atlas is missing");
        // an atlas that is there and cannot be read shows only when its first picture is drawn
        var good = Art(_ => { });
        string file = (await good).Pictures.AtlasFiles()[0];
        var pages = (Dictionary<string, WeakReference<Texture2D>>)typeof(UiAssets).GetProperty("SharedAtlases", Private)!.GetValue(assets)!;
        WeakReference<Texture2D> was;
        lock (pages) { pages.TryGetValue(file, out was); pages[file] = null; }
        Forget(good);
        await Opens("an atlas cannot be read");
        lock (pages) { if (was == null) pages.Remove(file); else pages[file] = was; }
        Forget(null);
    }

    /// <summary>Items that came into a closed tab (a box opened in the bag gives them) mark that tab as new, whichever state it is drawn
    /// in; the native window draws the mark and stays the window the next open shows.</summary>
    async Task CheckNewMarks()
    {
        IInventoryBinding bag = Field<InventoryController>("inventory");
        for (int t = 0; t < 6; t++) bag.setNew(t, true);
        Move(new Vector2(5, 5)); await Seconds(0.3); await Shot("new-marks");
        foreach (int t in new[] { 0, 4 })
        {
            Move(At(BagWindow.TabX + 40, BagWindow.TabY + t * BagWindow.TabStep + 14)); await Seconds(0.3);
            Button(MouseButton.Left, true); await Seconds(0.2);
            Move(new Vector2(5, 5), MouseButtonMask.Left); await Frames(2);
            Button(MouseButton.Left, false); await Seconds(0.2);
        }
        await Shot("new-marks-after");
        var art = Field<NativeWindowArt>("bagArt");
        Check(Settings.OriginalInventory || art is { Pictures.Broken: null }, "the new marks are drawn: " + (art == null ? "the original window opens from now on" : art.Pictures.Broken));
        if (!Settings.OriginalInventory)
            Check(art?.Pictures.Made.Any(p => p.Name.Contains(" new ") && p.Picture.Quads.Count > 0) == true, "the mark has a picture");
        for (int t = 0; t < 6; t++) bag.setNew(t, false);
    }

    /// <summary>The window's own clicks are heard: what the UI's sound player really started while the bag opens, its tabs, an arrow
    /// and the wheel are used and it closes. Nothing else was opened or used before.</summary>
    async Task CheckSounds()
    {
        var started = new List<string>();
        var audio = new FieldAudio();   // no field here: its open gives the UI's players the sound bank
        AddChild(audio);
        Check(audio.Open(Settings.DataDir, Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir)), "the sound bank opens");
        await Seconds(0.5);
        var player = UiSound.Player;
        Check(player != null, "the HUD has a system sound player");
        UiSound.Player = (name, arg) => { bool plays = player != null && player(name, arg); if (plays) started.Add(name); return plays; };
        async Task Expect(string step, string want)
        {
            await Seconds(0.4);
            string got = string.Join(",", started);
            GD.Print($"bag window: sounds of {step}: [{got}]");
            Check(got == want, $"sounds of {step}: [{got}], not [{want}]");
            started.Clear();
        }
        try
        {
            Field<InventoryController>("inventory").CloseAtOnce(); await Seconds(0.4);
            started.Clear();
            typeof(HudScene).GetMethod("OpenInventory", Private)!.Invoke(hud, null);
            await Expect("the open", UiController.OpenSound);
            foreach (int t in new[] { 1, 2, 3, 4, 0, 1 })
            {
                await Click(At(BagWindow.TabX + 40, BagWindow.TabY + t * BagWindow.TabStep + 14));
                await Expect("tab " + t, UiSound.ButtonClick);
            }
            await Click(At(BagWindow.ScrollX + 12, BagWindow.ScrollY + BagWindow.ScrollHeight - 12));
            await Expect("the down arrow", UiSound.ButtonClick);
            Button(MouseButton.WheelDown, true); Button(MouseButton.WheelDown, false);
            await Expect("the wheel", "");
            await Click(At(BagWindow.TabX + 40, BagWindow.TabY + 14));      // the next open shows the tab this one leaves
            await Expect("the first tab again", UiSound.ButtonClick);
            await Click(At(BagWindow.CloseX + 8, BagWindow.CloseY + 8));
            await Expect("the close button", UiSound.ButtonClick + "," + UiController.CloseSound);
        }
        finally { UiSound.Player = player; audio.QueueFree(); }
    }

    async Task Run()
    {
        await Frames(3);
        for (int i = 0; i < 1200 && (hud = GetTree().CurrentScene as HudScene) == null; i++) await Frames(1);
        for (int i = 0; i < 1200 && Field<UiModel>("hudModel")?.ItemSlotSources == null; i++) await Frames(1);
        await Seconds(2);
        var model = Field<UiModel>("hudModel");
        var book = Fill(model);
        bool Is(long uid, string state) => states.TryGetValue(uid, out var s) && s == state;
        var sources = model.ItemSlotSources;
        sources.Wears = uid => Is(uid, "worn");
        sources.UsableState = item => states.GetValueOrDefault(item.Uid) switch { "itemlock" => 1, "disable" => 2, "condition" => 3, _ => 0 };
        sources.Color = item => Is(item.Uid, "color") ? 0xff3060 : null;
        sources.Sealed = item => Is(item.Uid, "seal");
        sources.QuestMark = item => states.GetValueOrDefault(item.Uid) switch { "quest0" => 0, "quest1" => 1, _ => 4 };
        sources.SkillCooldown = item => states.GetValueOrDefault(item.Uid) switch { "cool45" => (45.9f, 60f), "cool600" => (600f, 1800f), _ => null };
        Set("offlineBook", book);
        Set("offlineInventory", new InventoryView(book)
        {
            RequestMove = (uid, slot) => asked.Add($"move {uid} {slot}"),
            RequestEquip = (uid, slot, kind) => asked.Add($"equip {uid}"),
            RequestSort = (tab, stack) => asked.Add($"sort {tab}"),
        });
        var open = typeof(HudScene).GetMethod("OpenInventory", Private)!;
        // the worker's preparation starts with the first finished field load; without a field it is started here
        if (!Settings.OriginalInventory && Field<Task>("bagArtStarted") == null) typeof(HudScene).GetMethod("PrepareBagArt", Private)!.Invoke(hud, null);
        for (int i = 0; i < 1200 && Field<Task>("bagArtStarted") is { IsCompleted: false }; i++) await Frames(1);
        // three opens: the first of the session, then two repeats
        for (int i = 0; i < 3; i++)
        {
            ulong t = Time.GetTicksUsec();
            int unasked = UiAssets.AtlasMainUnnamed;
            open.Invoke(hud, null);
            GD.Print($"bag window: open {i} call {(Time.GetTicksUsec() - t) / 1000.0:F2} ms");
            await Seconds(0.6);
            Check(Settings.OriginalInventory || UiAssets.AtlasMainUnnamed == unasked, $"open {i}: the main thread read {UiAssets.AtlasMainUnnamed - unasked} atlases itself that were not asked for ahead");
        }
        var movie = Field<MovieDialog>("inventoryMovie");
        Check(movie != null, "the window is open");
        if (!Settings.OriginalInventory) CheckPreparedArt();
        await CheckSounds();
        open.Invoke(hud, null); await Seconds(0.6);
        GD.Print($"bag window: entity at {Entity.x:F4},{Entity.y:F4}");
        Move(new Vector2(5, 5));
        await Seconds(0.3);
        await Shot("open");

        foreach (int s in new[] { 0, 7, 40 })
        {
            Move(At(SlotAt(s).X, SlotAt(s).Y));
            await Seconds(1.2);
            await Shot("hover-slot" + s);
        }
        foreach (int b in new[] { 0, 3, 5 })
        {
            Move(At(BagWindow.TabX + 40, BagWindow.TabY + b * BagWindow.TabStep + 14));
            await Seconds(0.3);
            await Shot("hover-tab" + b);
        }
        // the function buttons: every place of the button field, over and pressed (released outside)
        for (int row = 0; row < 4; row++)
            for (int col = 0; col < 3; col++)
            {
                Move(At(14 + col * 186 + 80, BagWindow.ButtonY + row * BagWindow.ButtonStep + 14));
                await Seconds(1.0);   // its tooltip opens after a delay
                if (row < 2) await Shot($"hover-button{row}{col}");
            }
        Move(At(14 + 80, BagWindow.ButtonY + BagWindow.ButtonStep + 14)); await Frames(2);
        Button(MouseButton.Left, true); await Seconds(0.2); await Shot("press-button");
        Move(At(300, 20), MouseButtonMask.Left); await Frames(2); Button(MouseButton.Left, false); await Seconds(0.2);
        await Shot("released-outside");
        await Held("close", BagWindow.CloseX, BagWindow.CloseY, BagWindow.CloseWidth, BagWindow.CloseHeight);
        await Held("tab", BagWindow.TabX, BagWindow.TabY + 3 * BagWindow.TabStep, BagWindow.TabWidth, BagWindow.TabStep - 2);
        await Held("button", 23, BagWindow.ButtonY, BagWindow.ButtonWidth, BagWindow.ButtonHeight);
        await Held("search button", BagWindow.GoX, BagWindow.GoY, BagWindow.GoWidth, BagWindow.GoHeight);
        Move(At(BagWindow.CloseX + 8, BagWindow.CloseY + 8)); await Seconds(0.3); await Shot("hover-close");

        var hangs = await DraggedPicture.Wrong(this, "item", At(SlotAt(0).X, SlotAt(0).Y), At(215, 628), At(1, 0).X - At(0, 0).X,
            (p, held) => Move(p, held ? MouseButtonMask.Left : 0), down => Button(MouseButton.Left, down));
        Check(hangs == null, hangs);

        // drag of slot 0 to the first free slot of the tab
        Move(At(SlotAt(0).X, SlotAt(0).Y)); await Frames(3);
        Button(MouseButton.Left, true); await Frames(2);
        Move(At(SlotAt(0).X + 12, SlotAt(0).Y + 12), MouseButtonMask.Left); await Frames(2);
        Move(At(SlotAt(38).X, SlotAt(38).Y), MouseButtonMask.Left); await Seconds(0.4);
        await Shot("drag");
        Button(MouseButton.Left, false); await Seconds(0.4);
        Check(asked.Contains("move 1001 38"), "a drop on a free slot asks one move: " + string.Join(", ", asked));
        await Shot("dropped");

        await CheckNewMarks();

        // the full tab, its scroll bar
        await Click(At(BagWindow.TabX + 40, BagWindow.TabY + BagWindow.TabStep + 14));
        Move(new Vector2(5, 5)); await Seconds(0.4);
        await Shot("full-tab");
        Move(At(SlotAt(10).X, SlotAt(10).Y)); await Frames(2);
        Button(MouseButton.WheelDown, true); Button(MouseButton.WheelDown, false); await Seconds(0.3);
        Move(new Vector2(5, 5)); await Seconds(0.3);
        await Shot("scrolled");
        await Click(At(BagWindow.TabX + 40, BagWindow.TabY + 2 * BagWindow.TabStep + 14));
        Move(new Vector2(5, 5)); await Seconds(0.4);
        await Shot("empty-tab");

        // the search field with its list
        await Click(At(BagWindow.TabX + 40, BagWindow.TabY + 14));
        await Click(At(BagWindow.SearchX + 60, BagWindow.SearchY + 14));
        await Seconds(0.3); await Shot("search-focus");
        await Type("a"); await Seconds(0.5); await Shot("search-typed");
        Move(At(BagWindow.SearchX + 60, BagWindow.CandidateY + 40)); await Seconds(0.3); await Shot("search-list-hover");
        await Click(At(300, 20)); await Seconds(0.3); await Shot("search-left");

        // the window moves by its bar
        Move(At(250, 20)); await Frames(2); var from = Entity.x;
        Button(MouseButton.Left, true); await Frames(2);
        Move(mouse + new Vector2(60, 0), MouseButtonMask.Left); await Frames(3);
        Move(mouse + new Vector2(40, 0), MouseButtonMask.Left); await Frames(3);
        Button(MouseButton.Left, false); await Frames(3);
        double moved = (Entity.x - from) * Field<MovieDialog>("inventoryMovie").View.StageScale;
        Check(Math.Abs(moved - 100) < 2, $"the bar moves the window by 100 pixels: {moved}");
        Move(new Vector2(5, 5)); await Seconds(0.3); await Shot("moved");

        await Click(At(BagWindow.CloseX + 8, BagWindow.CloseY + 8));
        await Seconds(0.6); await Shot("closed");
        Check(Field<MovieDialog>("inventoryMovie") == null, "the close button closes the window");
        GD.Print("bag window: asked " + string.Join(", ", asked));

        if (!Settings.OriginalInventory) { await CheckLongName(); await CheckNewTab(); await CheckFontChange(); await CheckDamagedPack(); }

        // the option row "Original windows" counts from the next open, either way round
        bool original = Settings.OriginalInventory;
        foreach (bool on in new[] { !original, original })
        {
            Settings.OriginalInventory = on;
            typeof(HudScene).GetMethod("OpenInventory", Private)!.Invoke(hud, null);
            await Seconds(0.6); await Shot(on ? "original" : "own");
            Check(Field<Ms2.Ui.Hud.InventoryController>("inventory")?.Native == null == on, $"original window {on}: the next open builds it");
            Settings.OriginalInventory = !on; await Frames(2);
            Check(Field<Ms2.Ui.Hud.InventoryController>("inventory")?.Native == null == on, $"original window {on}: the open window stays as it is");
            Settings.OriginalInventory = on;
            Field<Ms2.Ui.Hud.InventoryController>("inventory").CloseAtOnce(); await Frames(3);
        }
    }
}

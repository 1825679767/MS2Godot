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
using Ms2Godot.Movement;
using Ms2Godot.Ui;
using Ms2Godot.Ui.Native;

namespace Ms2Godot.Tests;

/// <summary>
/// Display check (res://tests/character_window.tscn; args after `--`: --part open|drag|keys|look|release, --window-ui=classic|native,
/// --size WxH, --shot-dir DIR): the character window of a HudScene without a session, driven with real mouse, key and pad events.
/// The steps are the same in either window and check what the controllers were asked, so both kinds have to pass them.
/// open: its opens, tabs, title list, stat list, points, bar and close button. drag: items between it and the inventory, with
/// either kind of both windows, and the lit slot a held weapon goes into. keys: shortcut, Esc, the window order, the place kept and
/// the pad's cursor. look: font, text and interface size, window size, late pictures, worn skins, damaged UI packs and the option.
/// release: fifty opens leave nothing and an open window at rest allocates nothing. Quits with 0 when every step holds.
/// </summary>
public partial class CharacterWindowCheck : Node
{
    public override void _Ready()
    {
        var size = new Vector2I(1280, 720);
        foreach (var a in OS.GetCmdlineUserArgs().SkipWhile(a => a != "--size").Skip(1).Take(1))
            if (a.Split('x') is [var w, var h]) size = new Vector2I(int.Parse(w), int.Parse(h));
        ScreenMode.ApplyRequest(new WindowRequest(false, false, size.X, size.Y));
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new CharacterWindowDriver { Name = "CharacterWindowDriver", Size = size });
        GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
    }
}

public partial class CharacterWindowDriver : Node
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    const string Me = "myInfoMovie", Bag = "inventoryMovie";
    public Vector2I Size;
    readonly List<string> fails = new(), asked = new();
    string shotDir, part = "open";
    HudScene hud;
    UiModel model;
    int shot;
    Vector2 mouse;

    public CharacterWindowDriver() => ProcessPriority = 1000;   // after the pad has moved the cursor in the same frame

    void Check(bool ok, string what)
    {
        if (ok) return;
        fails.Add(what);
        GD.Print("character window FAIL: " + what);
    }

    async Task Frames(int n) { for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
    async Task Seconds(double s) => await ToSignal(GetTree().CreateTimer(s), SceneTreeTimer.SignalName.Timeout);

    T Field<T>(string name) where T : class => typeof(HudScene).GetField(name, Private)?.GetValue(hud) as T;
    void Set(string name, object value) => typeof(HudScene).GetField(name, Private)!.SetValue(hud, value);
    object Call(string name) => typeof(HudScene).GetMethod(name, Private, Type.EmptyTypes)!.Invoke(hud, null);

    MovieDialog Movie(string window) => Field<MovieDialog>(window);
    MyInfoController Info => Field<MyInfoController>("myInfo");
    InventoryController Inventory => Field<InventoryController>("inventory");
    bool IsOpen(string window) => Movie(window) != null && (window == Me ? Info is { IsClosed: false } : Inventory is { IsClosed: false });
    static string Kind => Settings.OriginalInventory ? "original" : "native";

    async Task Shot(string name)
    {
        await Frames(3);
        if (shotDir == null) return;
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = GetViewport().GetTexture().GetImage();
        image?.SavePng(Path.Combine(shotDir, $"{++shot:00}-{name}.png"));
    }

    /// <summary>A point of a window (its own coordinates) on the screen.</summary>
    Vector2 At(string window, double x, double y)
    {
        var m = Movie(window);
        var e = (AsDisplayObject)m.Host.Entity;
        return m.View.GetGlobalTransformWithCanvas() * new Vector2((float)(e.x + x), (float)(e.y + y));
    }
    Vector2 At(double x, double y) => At(Me, x, y);

    static double Half => CharacterWindow.SlotSize / 2.0;
    /// <summary>The middle of an equipment slot: two columns of six, the weapon at 10 and the other hand at 11.</summary>
    Vector2 Worn(int slot)
    {
        var (x, y) = CharacterWindow.SlotPlace(slot, false);
        return At(x + Half, y + Half);
    }
    Vector2 Cell(int s) => At(Bag, BagWindow.SlotX + s % 6 * BagWindow.SlotStep + 30, BagWindow.SlotY + s / 6 * BagWindow.SlotStep + 30);
    Vector2 Tab(int i) => At(CharacterWindow.TabX + i * CharacterWindow.TabStep + 40, CharacterWindow.TabY + 16);
    Vector2 Bar(string window) => At(window, 330, 20);
    Vector2 CloseButton => At(668, 28);

    void Move(Vector2 p, MouseButtonMask held = 0)
    {
        GetViewport().WarpMouse(p);   // a drop asks the display for the pointer, not the last event
        Input.ParseInputEvent(new InputEventMouseMotion { Position = p, GlobalPosition = p, Relative = p - mouse, ButtonMask = held });
        mouse = p;
    }

    void Button(MouseButton b, bool down) => Input.ParseInputEvent(new InputEventMouseButton
    {
        Position = mouse, GlobalPosition = mouse, ButtonIndex = b, Pressed = down,
        ButtonMask = down ? b == MouseButton.Right ? MouseButtonMask.Right : MouseButtonMask.Left : 0,
    });

    async Task Click(Vector2 p, MouseButton b = MouseButton.Left)
    {
        Move(p); await Frames(2);
        Button(b, true); await Frames(2);
        Button(b, false); await Frames(2);
    }

    async Task Press(Key key)
    {
        Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = true });
        await Frames(2);
        Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = false });
        await Seconds(0.6);
    }

    /// <summary>Picks up what is at a point and holds it over another.</summary>
    async Task Lift(Vector2 from, Vector2 to)
    {
        Move(from); await Frames(3);
        Button(MouseButton.Left, true); await Frames(2);
        Move(from + new Vector2(12, 12), MouseButtonMask.Left); await Frames(2);
        Move(to, MouseButtonMask.Left); await Seconds(0.3);
    }

    async Task Drag(Vector2 from, Vector2 to)
    {
        await Lift(from, to);
        Button(MouseButton.Left, false); await Seconds(0.3);
    }

    async Task Open(string window)
    {
        Call(window == Me ? "OpenMyInfo" : "OpenInventory");
        await Seconds(0.6);
        Check(IsOpen(window), $"{window} opens ({Kind})");
        Check(((window == Me ? Info?.Native : (object)Inventory?.Native) == null) == Settings.OriginalInventory, $"{window} is the {Kind} one");
    }

    async Task CloseAll()
    {
        if (Info is { IsClosed: false }) Info.CloseAtOnce();
        if (Inventory is { IsClosed: false }) Inventory.CloseAtOnce();
        await Frames(3);
    }

    /// <summary>Moves a window by its bar until its left edge is at a screen place.</summary>
    async Task PlaceAt(string window, float x)
    {
        var bar = Bar(window);
        Move(bar); await Frames(2);
        Button(MouseButton.Left, true); await Frames(2);
        var by = new Vector2(x - At(window, 0, 0).X, 0);
        Move(bar + by / 2, MouseButtonMask.Left); await Frames(3);
        Move(bar + by, MouseButtonMask.Left); await Frames(3);
        Button(MouseButton.Left, false); await Frames(3);
        Check(Math.Abs(At(window, 0, 0).X - x) < 3, $"the bar moves {window} ({Kind}): {At(window, 0, 0).X} instead of {x}");
    }

    public override void _Ready()
    {
        var args = OS.GetCmdlineUserArgs();
        for (int i = 0; i + 1 < args.Length; i++)
        {
            if (args[i] == "--shot-dir") shotDir = args[i + 1];
            if (args[i] == "--part") part = args[i + 1];
        }
        if (shotDir != null) DirAccess.MakeDirRecursiveAbsolute(shotDir);
        _ = Guarded();
    }

    async Task Guarded()
    {
        try { await Run(); }
        catch (Exception e) { Check(false, e.ToString()); }
        GD.Print($"character window {part}: asked " + string.Join(", ", asked));
        GD.Print($"character window {part}: " + (fails.Count == 0 ? "OK" : $"FAIL {fails.Count}"));
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    // ---- what is worn and carried

    MyCharacter me;
    List<EquipItem> worn;
    EquipItem weapon, top, skinTop;

    static bool Plain(ItemData d) => d.IsEquip && !d.HasSkinType && !d.IsCashItem && !d.PCBang && !d.Vip && !d.Wedding;

    ItemData Find(string what, int slot, Func<ItemData, bool> kind)
    {
        var items = model.Tables.Items;
        var found = items.Ids().Select(items.Get).FirstOrDefault(d => d != null && kind(d) && model.Tables.ItemModels.Get(d.ItemPreset)?.HasSlotType(slot) == true);
        Check(found != null, "no item in the data for " + what);
        return found;
    }

    const long NewWeapon = 3001, NewTop = 3002, NewPants = 3003;

    void Fill()
    {
        me = (MyCharacter)Call("OfflineMe");
        me.Dead = false;
        int job = me.User.JobCode;
        bool Mine(ItemData d) => Plain(d) && d.IsGenderAllowed(me.User.Gender) && d.IsJobAllowed(job) && d.IsLevelAllowed(me.User.Level);
        worn = me.Equips.ToList();
        weapon = worn.First(e => e.Slot == EquipSlot.RH);
        top = worn.First(e => e.Slot == EquipSlot.CL);
        var skin = Find("a skin top", (int)EquipSlot.CL, d => d.IsEquip && d.HasSkinType && d.IsGenderAllowed(me.User.Gender));
        if (skin != null) skinTop = new EquipItem { Id = skin.Id, Uid = 2101, Slot = EquipSlot.CL, Rarity = 1, Amount = 1 };
        var kinds = new Ms2Godot.Net.ItemKinds(Field<UiAssets>("assets").Packs);
        var list = new List<EquipItem>();
        void Add(long uid, ItemData d) { if (d != null) list.Add(new EquipItem { Id = d.Id, Uid = uid, InventorySlot = (short)list.Count, Amount = 1, Rarity = 2 }); }
        Add(NewWeapon, Find("a weapon", (int)EquipSlot.RH, d => Mine(d) && d.Id != weapon.Id));
        Add(NewTop, Find("a top", (int)EquipSlot.CL, d => Mine(d) && d.Id != top.Id));
        Add(NewPants, Find("pants", (int)EquipSlot.PA, d => Mine(d) && model.Tables.ItemModels.Get(d.ItemPreset)?.HasSlotType((int)EquipSlot.CL) != true));
        var book = new ItemBook { TabOf = kinds.TabOf, BaseSlots = Ms2Godot.Net.BagSlotTable.Load(Field<UiAssets>("assets").Packs) };
        foreach (var g in list.GroupBy(i => kinds.TabOf(i.Id))) book.Apply(new ItemMessage.LoadTab(g.Key, g.ToList()));
        Set("offlineBook", book);
        Set("offlineInventory", new InventoryView(book)
        {
            RequestMove = (uid, slot) => asked.Add($"move {uid} {slot}"),
            RequestEquip = (uid, slot, kind) => asked.Add($"equip {uid} {slot}"),
            RequestUnequip = uid => asked.Add($"unequip {uid}"),
            RequestSwapEquip = (uid, slot) => asked.Add($"swap {uid} {slot}"),
        });
    }

    async Task Run()
    {
        await Frames(3);
        for (int i = 0; i < 1200 && (hud = GetTree().CurrentScene as HudScene) == null; i++) await Frames(1);
        for (int i = 0; i < 1200 && Field<UiModel>("hudModel")?.ItemSlotSources == null; i++) await Frames(1);
        await Seconds(2);
        model = Field<UiModel>("hudModel");
        // the windows keep their places in a folder of this check
        CharacterFolder.Shot = new CharacterFolder(1, 2);
        foreach (var file in new[] { "MyInfoDialog.xml", "InventoryDialog.xml" }) CharacterFolder.Shot.Delete(file);
        Fill();
        await PrepareArt();
        switch (part)
        {
            case "open": await PartOpen(); break;
            case "drag": await PartDrag(); break;
            case "keys": await PartKeys(); break;
            case "look": await PartLook(); break;
            case "release": await PartRelease(); break;
            default: Check(false, "no part " + part); break;
        }
    }

    /// <summary>The worker's preparation starts with the first finished field load; without a field it is started here.</summary>
    async Task PrepareArt()
    {
        bool original = Settings.OriginalInventory;
        Settings.OriginalInventory = false;   // the drag part opens both kinds
        if (Field<Task>("bagArtStarted") == null) Call("PrepareBagArt");
        if (Field<Task>("characterArtStarted") == null) Call("PrepareCharacterArt");
        Settings.OriginalInventory = original;
        for (int i = 0; i < 2400 && (Field<Task>("bagArtStarted") is { IsCompleted: false } || Field<Task>("characterArtStarted") is { IsCompleted: false }); i++) await Frames(1);
    }

    // ---- open: the window by itself

    async Task PartOpen()
    {
        for (int i = 0; i < 3; i++)
        {
            ulong t = Time.GetTicksUsec();
            int unasked = UiAssets.AtlasMainUnnamed;
            Call("OpenMyInfo");
            GD.Print($"character window: open {i} call {(Time.GetTicksUsec() - t) / 1000.0:F2} ms");
            await Seconds(0.6);
            Check(Settings.OriginalInventory || UiAssets.AtlasMainUnnamed == unasked, $"open {i}: the main thread read {UiAssets.AtlasMainUnnamed - unasked} atlases itself that were not asked for ahead ({UiAssets.AtlasMainUnnamedLast})");
        }
        Check(IsOpen(Me), "the window is open");
        if (!Settings.OriginalInventory)
        {
            CheckPreparedArt();
            // the web guide button, which only the Chinese files show, is not an empty plate
            var texts = Field<UiAssets>("assets");
            foreach (var b in new[] { CharacterSpot.WebGuide, CharacterSpot.Reset })
                Check(CharacterCanvas.LabelKey(b) is { } key && texts.Str(key) is { Length: > 0 } text && text != key, $"the {b} button has its text");
        }
        Move(new Vector2(5, 5)); await Seconds(0.3); await Shot("open");
        Move(Worn(10)); await Seconds(1.2); await Shot("hover-weapon");
        var sounds = new List<string>();
        void Heard(string step, string want)
        {
            string got = string.Join(",", sounds);
            GD.Print($"character window: sounds of {step}: [{got}]");
            Check(got == want, $"sounds of {step}: [{got}], not [{want}]");
            sounds.Clear();
        }
        UiSound.Requested = (name, _) => { if (name != "button_over") sounds.Add(name); };   // that row names no sound
        for (int t = 1; t >= 0; t--)
        {
            await Click(Tab(t)); await Seconds(0.3);
            Check(Info.Tab == t, $"tab {t} opens: {Info.Tab}");
            Heard("tab " + t, UiSound.ButtonClick);
            await Shot("tab" + t);
        }
        await Click(At(610, 240)); await Seconds(0.4); Heard("the stat button", UiSound.ButtonClick); await Shot("stats");
        Move(At(850, 300)); await Frames(2);
        Button(MouseButton.WheelDown, true); Button(MouseButton.WheelDown, false); await Seconds(0.3); await Shot("stats-scrolled");
        await Click(At(610, 240)); await Seconds(0.4); await Shot("stats-closed");
        await PlaceAt(Me, At(0, 0).X + 100);
        // a press on the bar that ends elsewhere presses nothing
        Move(CloseButton); await Frames(2); Button(MouseButton.Left, true); await Frames(2);
        Move(At(300, 180), MouseButtonMask.Left); await Frames(2); Button(MouseButton.Left, false); await Seconds(0.5);
        Check(IsOpen(Me), "a press of the close button let go elsewhere leaves the window open");
        sounds.Clear();
        await Click(CloseButton); await Seconds(0.6);
        Heard("the close button", UiSound.ButtonClick + "," + UiController.CloseSound);
        UiSound.Requested = null;
        Check(Movie(Me) == null, "the close button closes the window");
        await Shot("closed");
    }

    // ---- release: what fifty opens leave, and what an open window costs at rest

    static (long Objects, long Nodes, long Orphans, long Resources) Kept()
    {
        for (int i = 0; i < 2; i++) { GC.Collect(); GC.WaitForPendingFinalizers(); }
        long Of(Performance.Monitor m) => (long)Performance.GetMonitor(m);
        return (Of(Performance.Monitor.ObjectCount), Of(Performance.Monitor.ObjectNodeCount), Of(Performance.Monitor.ObjectOrphanNodeCount),
            Of(Performance.Monitor.ObjectResourceCount));
    }

    const string Balloons = "speech balloons";

    /// <summary>The nodes in the tree and out of it, counted by class and by the class of their parent, and the text fields by name;
    /// the npcs' speech balloons, which the field makes as they talk, only as a number.</summary>
    Dictionary<string, int> NodeKinds()
    {
        var kinds = new Dictionary<string, int>();
        void Add(string kind) => kinds[kind] = kinds.GetValueOrDefault(kind) + 1;
        static string Of(Node n) => n.GetType().Name + (n.GetScript().VariantType == Variant.Type.Nil ? "" : "*");
        static string Path(AsDisplayObject o) => o == null ? "" : Path(o.Parent) + "." + (string.IsNullOrEmpty(o.InstanceName) ? o.Class?.Name ?? o.GetType().Name : o.InstanceName);
        void Walk(Node n, string parent)
        {
            if (parent == Balloons) { kinds[Balloons] = kinds.GetValueOrDefault(Balloons) + 1; foreach (var c in n.GetChildren(true)) Walk(c, Balloons); return; }
            Add($"{parent}/{Of(n)}");
            if (n is FieldText { Field: { } f }) Add($"text of {Path(f)}");
            foreach (var c in n.GetChildren(true)) Walk(c, n is Ms2Godot.World.NpcEmoticons ? Balloons : Of(n));
        }
        Walk(GetTree().Root, "");
        foreach (long id in Node.GetOrphanNodeIds())
            if (GodotObject.InstanceFromId((ulong)id) is Node n) Add($"no tree: {(n.GetParent() is { } p ? Of(p) : "")}/{Of(n)} {n.Name}");
        return kinds;
    }

    /// <summary>One open and close: at rest, in the frame of the open, before the figure is drawn, or with the stat list open.</summary>
    async Task OpenAndClose(int i)
    {
        Call("OpenMyInfo");
        await Frames((i % 4) switch { 0 => 12, 1 => 0, 2 => 1, _ => 6 });
        if (i % 4 == 3 && Movie(Me) != null) { await Click(At(610, 240)); await Frames(4); }
        await CloseAll();
        Check(Movie(Me) == null, $"open {i}: the window is gone after its close");
    }

    /// <summary>What a frame allocates in which the field does nothing of its own.</summary>
    async Task<long> BytesAFrame(int frames)
    {
        await Seconds(1.5);
        return await IdleFrames.Bytes(this, frames);
    }

    async Task PartRelease()
    {
        for (int i = 0; i < 8; i++) await OpenAndClose(i);   // the caches the first opens fill are kept on purpose
        await Frames(10);
        var was = Kept(); await Frames(5); was = Kept();
        int figures = hud.GetChildren().Count(c => c is AvatarView);
        var kinds = NodeKinds();
        for (int i = 0; i < 50; i++) await OpenAndClose(i);
        await Frames(10);
        Kept(); await Frames(5);
        var now = Kept();
        var after = NodeKinds();
        int talk = after.GetValueOrDefault(Balloons) - kinds.GetValueOrDefault(Balloons);
        GD.Print($"character window: fifty opens ({Kind}): objects {was.Objects} -> {now.Objects}, nodes {was.Nodes} -> {now.Nodes}, orphans {was.Orphans} -> {now.Orphans}, resources {was.Resources} -> {now.Resources}, speech balloon nodes {talk:+0;-0;0}");
        var more = after.Where(k => k.Key != Balloons).Select(k => (k.Key, N: k.Value - kinds.GetValueOrDefault(k.Key))).Where(k => k.N != 0).Select(k => $"{k.Key} {k.N:+0;-0}");
        Check(now.Nodes - talk <= was.Nodes && now.Orphans <= was.Orphans, "fifty opens leave nodes: " + string.Join(", ", more));
        // a balloon's node has less than one object more
        Check(now.Objects - was.Objects - 2 * Math.Max(0, talk) < 50 && now.Resources - was.Resources < 50, "fifty opens leave objects");
        Check(hud.GetChildren().Count(c => c is AvatarView) == figures, "fifty opens leave a figure");

        Move(new Vector2(5, 5));
        long closed = await BytesAFrame(240);
        await Open(Me);
        long open = await BytesAFrame(240);
        GD.Print($"character window: at rest ({Kind}): {closed} bytes a frame closed, {open} open");
        if (!Settings.OriginalInventory) Check(open - closed < 64, $"an open window at rest allocates {open - closed} bytes a frame");
        await CloseAll();
    }

    /// <summary>The window's pictures were flattened on the worker before its first open, and they are the pictures the main thread
    /// makes from the same movie.</summary>
    void CheckPreparedArt()
    {
        var pics = Field<NativeWindowArt>("characterArt").Pictures;
        var fresh = new NativePictures(new NativeArt(Field<UiAssets>("assets")), CharacterCanvas.Movie);
        CharacterCanvas.Ask(fresh);
        var made = pics.Made.ToDictionary(p => p.Name, p => p.Picture);
        var asked = fresh.Made.Select(p => p.Name).ToHashSet();
// a face as wide as its text is made when the text is known
        bool ByText(string symbol) => symbol is "myinfo_button_symbol" or "myinfo_button_detail" or "myinfo_dropdown_title" || symbol.StartsWith("nametag_small_mark_", StringComparison.Ordinal);
        Check(pics.Late.Count <= 5 && pics.Late.All(ByText), "pictures flattened at the open: " + string.Join("; ", made.Keys.Where(k => !asked.Contains(k))) + " / " + string.Join(", ", pics.Late));
        int compared = 0, quads = 0;
        foreach (var (name, want) in fresh.Made)
        {
            if (!made.TryGetValue(name, out var got)) { Check(false, "not prepared: " + name); continue; }
            if (!got.Ready) continue;       // not drawn yet: it has no textures
            compared++; quads += want.Quads.Count;
            Check(got.Quads.SequenceEqual(want.Quads) && got.Texts.Count == want.Texts.Count && got.Left.SequenceEqual(want.Left) && got.Cut == want.Cut, "prepared picture differs: " + name);
        }
        GD.Print("character window: left out: " + string.Join("; ", pics.Missing));
        GD.Print($"character window: {compared} prepared pictures ({quads} pieces) equal the main thread's");
        Check(compared > 20 && quads > 20, $"few pictures compared: {compared}");
    }

    // ---- drag: items between the character window and the inventory

    string Asked(int from) => string.Join(", ", asked.Skip(from));

    async Task PartDrag()
    {
        bool original = Settings.OriginalInventory;
        foreach (bool classicMe in new[] { original, !original })
            foreach (bool classicBag in new[] { false, true })
            {
                string pair = $"{(classicMe ? "original" : "native")} character, {(classicBag ? "original" : "native")} inventory";
                Settings.OriginalInventory = classicMe; await Open(Me);
                Settings.OriginalInventory = classicBag; await Open(Bag);
                await PlaceAt(Bag, Size.X - (At(Bag, 580, 0).X - At(Bag, 0, 0).X) - 10);
                await PlaceAt(Me, 10);
                await DragPair(pair, $"{(classicMe ? "o" : "n")}{(classicBag ? "o" : "n")}");
                await CloseAll();
            }
        Settings.OriginalInventory = original;
    }

    async Task DragPair(string pair, string tag)
    {
        async Task Step(string what, Vector2 from, Vector2 to, string want, bool box = false)
        {
            int n = asked.Count;
            await Drag(from, to);
            Check(Asked(n) == want, $"{pair}: {what} asks \"{want}\": \"{Asked(n)}\"");
            var layer = MessageBoxLayer.Instance;
            Check((layer?.Shown == true) == box, $"{pair}: {what} {(box ? "opens a" : "opens no")} message box");
            for (int i = 0; i < 3 && layer?.Shown == true; i++) { layer.Click(0); await Seconds(0.4); }
            Check(IsOpen(Me) && IsOpen(Bag), $"{pair}: {what} leaves both windows open");
        }
        await CheckLit(pair, tag);
        await Lift(Cell(0), Worn(10));
        await Shot(tag + "-held-over-slot");
        int before = asked.Count;
        Button(MouseButton.Left, false); await Seconds(0.3);
        Check(Asked(before) == $"equip {NewWeapon} 5", $"{pair}: a weapon dropped on the weapon slot is put on: \"{Asked(before)}\"");
        await Shot(tag + "-dropped");
        await Step("a top on the top's slot", Cell(1), Worn(4), $"equip {NewTop} 8");
        await Step("pants on the weapon slot", Cell(2), Worn(10), "", box: true);
        await Step("the worn weapon on a free cell", Worn(10), Cell(20), $"unequip {weapon.Uid}");
        await Step("the worn weapon on another weapon", Worn(10), Cell(0), $"equip {NewWeapon} 5");
        await Step("the worn weapon on the empty top row", Worn(10), Worn(0), "");
        await Step("the worn weapon let go beside the windows", Worn(10), new Vector2(Size.X / 2f, Size.Y - 4), "");
        await Step("an empty slot", Worn(0), Cell(20), "");

        // the two hands
        var hand = Find("a one-hand weapon", (int)EquipSlot.LH, d => Plain(d) && d.EquipSubtype is 0x1f or 0x22);
        if (hand != null)
        {
            me.ReplaceWorn(new List<EquipItem>
            {
                new() { Id = hand.Id, Uid = 2201, Slot = EquipSlot.RH, Rarity = 1, Amount = 1 },
                new() { Id = hand.Id, Uid = 2202, Slot = EquipSlot.LH, Rarity = 2, Amount = 1 }, top,
            }, null);
            await Seconds(0.5); await Shot(tag + "-two-hands");
            await Step("one hand's weapon on the other", Worn(10), Worn(11), "swap 2201 4");
            await Step("the other way", Worn(11), Worn(10), "swap 2202 5");
            me.ReplaceWorn(worn, null); await Seconds(0.5);
        }

        // the character window closes while its item is held: nothing is asked, and the next drag works
        int n = asked.Count;
        await Lift(Worn(10), Cell(20));
        Info.CloseAtOnce(); await Frames(3);
        Button(MouseButton.Left, false); await Seconds(0.3);
        await Shot(tag + "-closed-in-drag");
        GD.Print($"character window: {pair}: closed while its item is held asks \"{Asked(n)}\"");
        bool kind = Settings.OriginalInventory;
        Settings.OriginalInventory = tag[0] == 'o'; await Open(Me); Settings.OriginalInventory = kind;
        await Step("the worn weapon after a reopen", Worn(10), Cell(20), $"unequip {weapon.Uid}");
        // the right button while an item is held
        n = asked.Count;
        await Lift(Worn(10), Cell(20));
        Button(MouseButton.Right, true); await Frames(2); Button(MouseButton.Right, false); await Frames(2);
        Button(MouseButton.Left, false); await Seconds(0.3);
        GD.Print($"character window: {pair}: the right button in a drag asks \"{Asked(n)}\"");
        await Shot(tag + "-end");
    }

    /// <summary>A weapon held away from the window lights the weapon slot, and only it: what changes on the screen lies about the
    /// slot's middle and is little larger than the slot. Let go, the window looks as before.</summary>
    async Task CheckLit(string pair, string tag)
    {
        const double Around = CharacterWindow.SlotSize * 1.5;
        var (sx, sy) = CharacterWindow.SlotPlace(10, false);
        double x = sx + Half - Around / 2, y = sy + Half - Around / 2;
        Move(Cell(20)); await Seconds(0.3);
        byte[] rest = await Pixels(x, y, Around, Around);
        byte[][] columns = await Columns();
        Vector2 size = At(x + Around, y + Around) - At(x, y);
        int width = (int)size.X, bytes = rest.Length / Math.Max(1, width * (int)size.Y);
        if (rest.Length != width * (int)size.Y * bytes) { Check(false, $"{pair}: the slot's pixels are read whole"); return; }

        await Lift(Cell(0), Cell(20));
        var frames = new HashSet<int>();
        int left = int.MaxValue, top = int.MaxValue, right = -1, bottom = -1;
        for (int shotNo = 0; shotNo < 24; shotNo++)
        {
            byte[] now = await Pixels(x, y, Around, Around);
            for (int i = 0; i < now.Length; i++)
            {
                if (Math.Abs(now[i] - rest[i]) <= 40) continue;
                int px = i / bytes % width, py = i / bytes / width;
                left = Math.Min(left, px); right = Math.Max(right, px); top = Math.Min(top, py); bottom = Math.Max(bottom, py);
            }
            if (Info.Native != null && Canvas() is { } canvas)
                foreach (var (slot, frame) in canvas.LitNow) { frames.Add(frame); Check(slot == 10, $"{pair}: slot {slot} is lit by a weapon"); }
        }
        await Shot(tag + "-lit");
        Check(right >= 0, $"{pair}: a held weapon lights the weapon slot");
        double cx = (left + right + 1) / 2.0 - size.X / 2, cy = (top + bottom + 1) / 2.0 - size.Y / 2;
        double wide = (right - left + 1) / (size.X / 1.5), high = (bottom - top + 1) / (size.Y / 1.5);
        GD.Print($"character window: {pair}: the lit slot changes {right - left + 1}x{bottom - top + 1} pixels, {wide:0.00}x{high:0.00} of a slot, its middle off by {cx:0.0},{cy:0.0}; {frames.Count} frames seen");
        Check(Math.Abs(cx) <= 1.5 && Math.Abs(cy) <= 1.5, $"{pair}: the light is about the slot's middle");
        Check(wide is > 0.9 and < 1.2 && high is > 0.9 and < 1.2, $"{pair}: the light is as large as the slot");
        if (Info.Native != null) Check(frames.Count > 3, $"{pair}: the light moves");
        // the art lets the moving field through a little, so a slot counts as lit by what it changes against the weapon's
        int[] changed = await Changed();
        GD.Print($"character window: {pair}: least bytes changed: weapon slot {changed[^1]}, others {string.Join(" ", changed[..^1])}");
        int most = Math.Max(12, changed[^1] / 10);
        Check(changed[^1] >= 120, $"{pair}: the weapon slot stays lit");
        Check(changed[..^1].All(n => n < most), $"{pair}: no other slot changes");
        Move(Cell(0)); await Frames(3);   // back on its own cell: nothing is asked
        Button(MouseButton.Left, false); await Seconds(0.3); Move(Cell(20)); await Seconds(0.3);
        changed = await Changed();
        Check(changed.All(n => n < most), $"{pair}: the slots are as before when the weapon is let go ({string.Join(" ", changed)} bytes changed)");
        Check(Canvas()?.LitNow is not { Length: > 0 }, $"{pair}: no slot stays lit");

        // how many bytes of each slot differ from the start, the least of several looks; the weapon's slot is the last
        async Task<int[]> Changed()
        {
            int[] least = null;
            for (int look = 0; look < 5; look++)
            {
                byte[][] now = await Columns();
                int[] n = columns.Zip(now).Select(p => p.First.Zip(p.Second).Count(v => Math.Abs(v.First - v.Second) > 40)).ToArray();
                least = least == null ? n : least.Zip(n).Select(v => Math.Min(v.First, v.Second)).ToArray();
                await Seconds(0.1);
            }
            return least;
        }

        // slots of both columns, far enough from the weapon's, and the weapon's
        async Task<byte[][]> Columns()
        {
            var parts = new List<byte[]>();
            foreach (int slot in new[] { 0, 1, 2, 3, 6, 7, 8, 10 })
            {
                var (a, b) = CharacterWindow.SlotPlace(slot, false);
                parts.Add(await Pixels(a, b, CharacterWindow.SlotSize, CharacterWindow.SlotSize));
            }
            return parts.ToArray();
        }
    }

    CharacterCanvas Canvas() => Movie(Me)?.View is { } view ? Below(view).OfType<CharacterCanvas>().FirstOrDefault() : null;
    static IEnumerable<Node> Below(Node n) => n.GetChildren().SelectMany(c => Below(c).Prepend(c)).Prepend(n);

    // ---- keys: shortcut, Esc, order, place, pad

    Key myKey;

    /// <summary>The keyboard key the key table binds to an action.</summary>
    Key KeyOf(long action)
    {
        var keys = Field<UiModel>("hudModel").Keys;
        foreach (var k in Enum.GetValues<Key>())
        {
            int id = HudScene.IdOfKey(new InputEventKey { Keycode = k, PhysicalKeycode = k });
            if (id > 0 && keys.GetKeyAction(id) == action) return k;
        }
        return Key.None;
    }

    async Task PartKeys()
    {
        myKey = KeyOf(400002);
        Check(myKey != Key.None, $"the character window has a key: {myKey}");
        if (myKey == Key.None) return;
        await Press(myKey);
        Check(IsOpen(Me), "the shortcut opens the window");
        await Press(myKey);
        Check(Movie(Me) == null, "the shortcut closes it");
        await Press(myKey);
        await Press(Key.Escape);
        Check(Movie(Me) == null, "Esc closes it");

        await Press(myKey); await PlaceAt(Me, 60);
        await Press(Key.I); await PlaceAt(Bag, 300);
        Check(IsOpen(Me) && IsOpen(Bag), "both windows are open");
        await Shot("bag-on-top");
        // where the bag lies over the character window the mouse is the bag's
        var over = At(Bag, 200, 20);
        Check(over.X < At(CharacterWindow.NarrowWidth, 0).X, "the windows lie over each other");
        await Press(Key.Escape);
        Check(IsOpen(Me) && !IsOpen(Bag), "Esc closes the window opened last");
        await Press(Key.I);
        await Click(At(150, 20)); await Seconds(0.2);
        await Shot("character-on-top");
        await Press(Key.Escape);
        Check(!IsOpen(Me) && IsOpen(Bag), "Esc closes the window clicked last");
        await Press(Key.Escape);
        Check(!IsOpen(Me) && !IsOpen(Bag), "Esc closes the other one");

        // its place, also in the other kind of window
        await Press(myKey);
        Check(Math.Abs(At(0, 0).X - 60) < 3, $"the window opens where it was left: {At(0, 0).X}");
        var place = At(0, 0);
        await Press(myKey);
        Settings.OriginalInventory = !Settings.OriginalInventory;
        await Press(myKey);
        Check(IsOpen(Me) && (At(0, 0) - place).Length() < 2, $"the {Kind} window opens at the same place: {(IsOpen(Me) ? At(0, 0) : default)} and {place}");
        await Press(myKey);
        Settings.OriginalInventory = !Settings.OriginalInventory;
        await PartPad();
    }

    static void Axis(JoyAxis a, float v) => Input.ParseInputEvent(new InputEventJoypadMotion { Device = 0, Axis = a, AxisValue = v });
    async Task Pad(JoyButton b)
    {
        Input.ParseInputEvent(new InputEventJoypadButton { Device = 0, ButtonIndex = b, Pressed = true }); await Frames(4);
        Input.ParseInputEvent(new InputEventJoypadButton { Device = 0, ButtonIndex = b, Pressed = false }); await Frames(4);
    }

    async Task PartPad()
    {
        bool use = GameOptions.GamePad.Use;
        GameOptions.GamePad.Use = true;
        await Seconds(0.3);
        await Press(myKey);
        await Pad(JoyButton.Back);
        Check(PadInput.Shared.CursorMode, "the pad's cursor mode is on");
        async Task Steer(Vector2 target)
        {
            // the stick brings the cursor near, a slow frame would carry it past a small target
            target = GetTree().Root.GetFinalTransform() * target;
            for (int i = 0; i < 400; i++)
            {
                var d = target - (Vector2)(DisplayServer.MouseGetPosition() - DisplayServer.WindowGetPosition());
                if (Math.Abs(d.X) <= 60 && Math.Abs(d.Y) <= 60) break;
                float Tilt(float v) => Math.Abs(v) > 60 ? Math.Sign(v) * Math.Clamp(Math.Abs(v) / 80, 0.28f, 1) : 0;
                Axis(JoyAxis.LeftX, Tilt(d.X)); Axis(JoyAxis.LeftY, Tilt(d.Y));
                await Frames(1);
            }
            Axis(JoyAxis.LeftX, 0); Axis(JoyAxis.LeftY, 0); await Frames(10);
            var left = target - (Vector2)(DisplayServer.MouseGetPosition() - DisplayServer.WindowGetPosition());
            Check(left.Length() < 160, $"the stick moves the cursor to the target: {left} left");
            Input.WarpMouse(target); await Frames(6);
        }
        await Steer(Tab(1)); await Pad(JoyButton.LeftStick); await Seconds(0.3);
        Check(Info?.Tab == 1, $"the pad's button opens the second tab: {Info?.Tab}");
        await Steer(Tab(0)); await Pad(JoyButton.LeftStick); await Seconds(0.3);
        Check(Info?.Tab == 0, $"and the first one: {Info?.Tab}");
        await Steer(Worn(10)); await Seconds(1.0); await Shot("pad-hover");
        await Pad(JoyButton.B); await Seconds(0.6);
        Check(Movie(Me) == null, "the pad's cancel button closes the window");
        await Pad(JoyButton.Back);
        Check(!PadInput.Shared.CursorMode, "the pad's cursor mode is off");
        GameOptions.GamePad.Use = use;
    }

    // ---- look: fonts, sizes, late pictures, worn skins, damaged packs, the option

    /// <summary>The pixels of a part of the window (its own coordinates), read back from the screen.</summary>
    async Task<byte[]> Pixels(double x, double y, double w, double h)
    {
        await Frames(3);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = GetViewport().GetTexture().GetImage();
        Vector2 a = At(x, y), b = At(x + w, y + h);
        // rounded: a size of 49.9999 pixels cut off to 49 shifts every row of the piece against another piece's
        using var piece = image.GetRegion(new Rect2I((Vector2I)a.Round(), (Vector2I)(b - a).Round()));
        return piece.GetData();
    }

    /// <summary>Parts with text that let nothing of the field through: the tabs, the scores with the stat points.</summary>
    async Task<byte[][]> Texts() => new[]
    {
        await Pixels(CharacterWindow.TabX, CharacterWindow.TabY, 330, 30),
        await Pixels(450, 270, 220, 420),
    };
    /// <summary>The same but for the moving field, which shines a little through the art's edges.</summary>
    static bool Same(byte[][] a, byte[][] b) => a.Zip(b).All(p => p.First.Zip(p.Second).Count(v => Math.Abs(v.First - v.Second) > 40) < 12);

    /// <summary>Whether the texts are as they were; says where not.</summary>
    async Task<bool> SameTexts(byte[][] was, string name)
    {
        var now = await Texts();
        if (Same(was, now)) return true;
        for (int i = 0; i < now.Length; i++)
        {
            int n = 0, first = -1, most = 0;
            for (int b = 0; b < Math.Min(now[i].Length, was[i].Length); b++)
                if (now[i][b] != was[i][b]) { n++; if (first < 0) first = b; most = Math.Max(most, Math.Abs(now[i][b] - was[i][b])); }
            GD.Print($"character window: {name}, part {i}: {n} of {now[i].Length} bytes differ (was {was[i].Length}), first at {first}, by up to {most}");
        }
        return false;
    }

    async Task Reopen() { await CloseAll(); Move(new Vector2(5, 5)); await Open(Me); await Seconds(0.5); }

    async Task PartLook()
    {
        await CheckInsignia();
        await CheckTextChange();
        await CheckSizes();
        await CheckLatePicture();
        await CheckWornSkin();
        if (!Settings.OriginalInventory) await CheckDamagedPack();
        bool original = Settings.OriginalInventory;
        foreach (bool on in new[] { !original, original })
        {
            Settings.OriginalInventory = on;
            await Open(Me); await Shot(on ? "original" : "own");
            Settings.OriginalInventory = !on; await Frames(2);
            Check(Info?.Native == null == on, $"original windows {on}: the open window stays as it is");
            Settings.OriginalInventory = on;
            await CloseAll();
        }
    }

    /// <summary>The mark beside the insignia button: in colour, gray while its condition is not met, none for an unknown icon.</summary>
    async Task CheckInsignia()
    {
        await Reopen();
        async Task<byte[]> Mark(string icon, bool off)
        {
            if (Info.Native != null) Info.Native.SetSymbol("I", icon, off); else Info.Host.Invoke("setSymbol", new object[] { "I", icon, off });
            await Seconds(0.5);
            return await Pixels(530, 66, 30, 32);
        }
        static int Differ(byte[] a, byte[] b) => a.Zip(b).Count(v => Math.Abs(v.First - v.Second) > 40);
        byte[] none = await Mark("no_such_icon", false), guild = await Mark("guild", false), seller = await Mark("seller", false), gray = await Mark("seller", true);
        GD.Print($"character window: insignia bytes against none: {Differ(none, guild)}, {Differ(none, seller)}, gray {Differ(none, gray)}; one to the other {Differ(guild, seller)}, to gray {Differ(seller, gray)}");
        Check(Differ(none, guild) > 100 && Differ(none, seller) > 100 && Differ(none, gray) > 100, "a worn insignia shows its mark");
        Check(Differ(guild, seller) > 100 && Differ(seller, gray) > 100, "each insignia has its own mark, gray while its condition is not met");
    }

    /// <summary>The window draws its texts again when the interface font or the text size changes: while it is open with the mouse
    /// away (nothing else wakes it), and at the next open when it was closed.</summary>
    async Task CheckTextChange()
    {
        bool font = Settings.ReadableFont;
        int size = Settings.TextSize;
        foreach (var (name, change, back) in new (string, Action, Action)[]
        {
            ("font", () => Settings.ReadableFont = !font, () => Settings.ReadableFont = font),
            ("text size", () => Settings.TextSize = size == 125 ? 100 : 125, () => Settings.TextSize = size),
        })
        {
            await Reopen();
            var before = await Texts();
            change(); await Seconds(0.5);
            var idle = await Texts();
            await Shot(name.Replace(' ', '-'));
            Check(!Same(before, idle), $"another {name} changes the texts of the open window");
            await Reopen();
            Check(await SameTexts(idle, name), $"another {name}: the open window looks as a newly opened one");
            await CloseAll();
            back();
            await Reopen();
            Check(await SameTexts(before, name + "-back"), $"the {name} set back while the window was closed counts at its next open");
        }
    }

    /// <summary>Another interface size and another window size, each with the window open: it still draws whole and its parts are
    /// where the mouse finds them.</summary>
    async Task CheckSizes()
    {
        int scale = Settings.UiScale;
        foreach (var (name, change, back) in new (string, Action, Action)[]
        {
            ("interface size", () => Settings.SaveUiScale(125), () => Settings.SaveUiScale(scale)),
            ("window size", () => ScreenMode.ApplyRequest(new WindowRequest(false, false, 1600, 900)), () => ScreenMode.ApplyRequest(new WindowRequest(false, false, Size.X, Size.Y))),
        })
        {
            await Reopen();
            change(); await Seconds(1.5);
            await Shot(name.Replace(' ', '-'));
            if (!IsOpen(Me)) { GD.Print($"character window: another {name} closes the {Kind} window"); await Open(Me); }
            await Click(Tab(1)); await Seconds(0.3);
            Check(Info.Tab == 1, $"another {name}: the tabs are where they are drawn");
            await Click(Tab(0)); Move(new Vector2(5, 5)); await Seconds(0.5);
            var kept = await Texts();
            await Reopen();
            await Shot(name.Replace(' ', '-') + "-reopened");
            Check(await SameTexts(kept, name), $"another {name}: the open window looks as a newly opened one");
            back(); await Seconds(1.5);
        }
    }

    /// <summary>A portrait and an item picture still being downloaded show once they are there, without any other change.</summary>
    async Task CheckLatePicture()
    {
        const string Late = "./Custom/Download/Profile/late.png";
        await Reopen();
        var image = Godot.Image.CreateEmpty(64, 64, false, Godot.Image.Format.Rgba8);
        image.Fill(new Color(1, 0, 1));
        Texture2D there = null;
        var view = Movie(Me).View;
        var lookup = view.ImageLookup;
        int looked = 0;
        view.ImageLookup = url =>
        {
            if (!url.Contains("late.png")) return lookup?.Invoke(url);
            looked++;
            return there;
        };
        Info.ProfileImagePath = _ => Late;
        Info.RefreshProfileImage();
        await Seconds(1);
        async Task<Color> Middle()
        {
            var p = await Pixels(CharacterWindow.PictureX + 45, CharacterWindow.PictureY + 45, 10, 10);
            return new Color(p[0] / 255f, p[1] / 255f, p[2] / 255f);
        }
        bool Shows(Color c) => c.R > 0.9f && c.G < 0.1f && c.B > 0.9f;
        Check(looked > 0 && !Shows(await Middle()), $"the portrait was looked for {looked} times and is not there yet");
        there = ImageTexture.CreateFromImage(image);
        await Seconds(1.5);
        bool shown = Shows(await Middle());
        if (Settings.OriginalInventory) GD.Print($"character window: the original window {(shown ? "shows" : "does not show")} a late portrait by itself");
        else Check(shown, "a portrait that arrives late shows");
        int before = looked;
        await Seconds(1.5);
        Check(Settings.OriginalInventory || looked == before, $"a portrait that is there is not looked for again: {looked - before}");
        await Shot("late-portrait");
        await CloseAll();
        image.Dispose();
    }

    /// <summary>A top with an outfit over it and each alone, then what fills a second slot: a two-handed weapon and a suit. Both
    /// tabs, for the pictures.</summary>
    async Task CheckWornSkin()
    {
        EquipItem Worn(string what, EquipSlot slot, long uid, Func<ItemData, bool> kind) =>
            Find(what, (int)slot, d => Plain(d) && d.IsGenderAllowed(me.User.Gender) && kind(d)) is { } d ? new EquipItem { Id = d.Id, Uid = uid, Slot = slot, Rarity = 2, Amount = 1 } : null;
        var gear = Worn("a top", EquipSlot.CL, 2111, d => d.EquipSubtype != 0x16);
        var suit = Worn("a suit", EquipSlot.CL, 2112, d => d.EquipSubtype == 0x16);
        var twoHanded = Worn("a two-handed weapon", EquipSlot.RH, 2113, d => WornEquipment.IsTwoHanded(d, model.Tables.ItemModels));
        if (skinTop == null || gear == null || suit == null || twoHanded == null) return;
        var others = worn.Where(e => e.Slot is not (EquipSlot.CL or EquipSlot.PA)).ToList();
        var bare = others.Where(e => e.Slot is not (EquipSlot.RH or EquipSlot.LH)).ToList();
        foreach (var (name, list) in new[]
        {
            ("item-alone", others.Append(gear).ToList()), ("item-and-skin", others.Append(gear).Append(skinTop).ToList()),
            ("skin-alone", others.Append(skinTop).ToList()), ("two-slots", bare.Append(suit).Append(twoHanded).ToList()),
        })
        {
            await Reopen();   // the offline character puts its own things on at each open
            me.ReplaceWorn(list, null); await Seconds(1);
            await Shot(name + "-equipment");
            if (name == "two-slots") { await CheckDark("the suit", 4, 6, true); await CheckDark("the two-handed weapon", 10, 11, false); }
            await Click(Tab(1)); Move(new Vector2(5, 5)); await Seconds(0.4);
            await Shot(name + "-outfit");
        }
        me.ReplaceWorn(worn, null);
        await CloseAll();
    }

    /// <summary>The second slot of an item worn in two shows it in its colours at about a third of the brightness.</summary>
    async Task CheckDark(string what, int first, int second, bool edges)
    {
        async Task<byte[]> Inner(int slot, double moved = 0, double down = 0)
        {
            var (x, y) = CharacterWindow.SlotPlace(slot, false);
            return await Pixels(x + 8 + moved, y + 8 + down, CharacterWindow.SlotSize - 16, CharacterWindow.SlotSize - 16);
        }
        var lit = await Inner(first);
        // at 1280x720 the second slot is drawn a row beside where its rounded place says: the best of three rows counts
        int off = int.MaxValue, bright = lit.Count(v => v > 60);
        bool whole = true;
        foreach (int row in new[] { 0, -1, 1 })
        {
            var dark = await Inner(second, 0, row / Pixel);
            whole &= lit.Length == dark.Length;
            off = Math.Min(off, lit.Zip(dark).Count(v => Math.Abs(v.First * 0.35 - v.Second) > 12));
        }
        Check(whole && bright > lit.Length / 10 && off < lit.Length / 20, $"{what} is dark in its second slot: {off} of {lit.Length} values are not ({bright} bright)");
        // an icon with edges (a glow has none): the same picture two pixels aside must not pass
        if (!edges) return;
        foreach (int by in new[] { -2, 2 })
        {
            int moved = lit.Zip(await Inner(second, by / Pixel)).Count(v => Math.Abs(v.First * 0.35 - v.Second) > 12);
            Check(moved >= lit.Length / 20, $"{what} moved by {by} pixels is not found: {moved} of {lit.Length} values differ");
        }
    }

    /// <summary>The pixels of one unit of the window.</summary>
    double Pixel => (At(1, 0) - At(0, 0)).X;

    /// <summary>UI packs that lack a part of the native window (a player's own or damaged ones): the original window opens, never
    /// an empty one.</summary>
    async Task CheckDamagedPack()
    {
        var assets = Field<UiAssets>("assets");
        void Forget(Task<NativeWindowArt> art) { Set("characterArt", null); Set("characterArtBroken", false); Set("characterArtStarted", art); }
        Task<NativeWindowArt> Art(Action<NativePictures> more, string movie = CharacterCanvas.Movie) => NativeWindowArt.Start(assets, movie, p => { CharacterCanvas.Ask(p); more(p); });
        async Task Opens(string what)
        {
            await CloseAll();
            Call("OpenMyInfo");
            await Seconds(0.8); await Shot("damaged");
            Check(Info is { IsClosed: false, Native: null } && Movie(Me) is { Loaded: true }, what + ": the original window opens");
            await CloseAll();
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
        await PrepareArt();
    }
}

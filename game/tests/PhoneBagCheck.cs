using System;
using System.Collections.Generic;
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
/// Display check (res://tests/phone_bag.tscn; args after `--`: --size WxH, --dpi N, --side N (safe edge left and right), --text N
/// (text size in percent), --shot-dir DIR): the phone bag of a HudScene without a session, in every state, each picture measured
/// (<see cref="PhoneMeasure"/>), then driven with real taps and swipes. Quits with 0 when every step holds, else 1.
/// </summary>
public partial class PhoneBagCheck : Node
{
    public static string Arg(string name, string none) => OS.GetCmdlineUserArgs().SkipWhile(a => a != name).Skip(1).FirstOrDefault() ?? none;

    public override void _Ready()
    {
        var size = Arg("--size", "3120x1440").Split('x').Select(int.Parse).ToArray();
        string side = Arg("--side", "145");
        System.Environment.SetEnvironmentVariable("MS2_TOUCH_DPI", Arg("--dpi", "512"));
        System.Environment.SetEnvironmentVariable("MS2_TOUCH_SAFE", $"{side},0,{side},0");
        OS.SetEnvironment("MS2_TOUCH_DPI", Arg("--dpi", "512"));
        OS.SetEnvironment("MS2_TOUCH_SAFE", $"{side},0,{side},0");
        Settings.TouchWindows = TouchOptions.Mode.On;
        Settings.TextSize = int.Parse(Arg("--text", "100"));
        ScreenMode.ApplyRequest(new WindowRequest(false, false, size[0], size[1]));
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new PhoneBagDriver { Name = "PhoneBagDriver" });
        GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
    }
}

public partial class PhoneBagDriver : Node
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    readonly List<string> fails = new(), asked = new();
    readonly Dictionary<string, int> at = new();      // the slot of each kind of item
    string shotDir;
    HudScene hud;
    int shot;
    Vector2 mouse;

    PhoneBagWindow Win => Field<PhoneBagWindow>("phoneBag");
    InventoryController Bag => Field<InventoryController>("inventory");

    void Check(bool ok, string what)
    {
        if (ok) return;
        fails.Add(what);
        GD.Print("phone bag FAIL: " + what);
    }

    static bool InSlot(string binding, EquipItem e) => binding.EndsWith("Equip." + (int)e.Slot, StringComparison.Ordinal);
    async Task Until(Func<bool> done) { for (int i = 0; i < 600 && !done(); i++) await Frames(1); }
    async Task Frames(int n) { for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
    async Task Seconds(double s) => await ToSignal(GetTree().CreateTimer(s), SceneTreeTimer.SignalName.Timeout);
    T Field<T>(string name) where T : class => typeof(HudScene).GetField(name, Private)?.GetValue(hud) as T;
    void Set(string name, object value) => typeof(HudScene).GetField(name, Private)!.SetValue(hud, value);
    void Call(string name) => typeof(HudScene).GetMethod(name, Private)!.Invoke(hud, null);

    public override void _Ready()
    {
        shotDir = PhoneBagCheck.Arg("--shot-dir", null);
        if (shotDir != null) Directory.CreateDirectory(shotDir);
        _ = Guarded();
    }

    async Task Guarded()
    {
        try { await Run(); }
        catch (Exception e) { Check(false, e.ToString()); }
        GD.Print(fails.Count == 0 ? "phone bag OK" : $"phone bag: {fails.Count} failures");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    async Task<PhoneMeasure> Look(string name)
    {
        // a finger has no cursor, and this one would lie over what is measured
        if (MouseCursorLayer.Instance is { } cursor) cursor.Visible = false;
        await Frames(4);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = GetViewport().GetTexture().GetImage();
        if (shotDir != null && name != null) image.SavePng(Path.Combine(shotDir, $"{++shot:00}-{name}.png"));
        var set = PhoneUi.For(Field<UiAssets>("assets"), GetWindow(), PhoneBagWindow.LayoutWidth);
        var c = PhoneMeasure.Of(Win, set.Ink, set.Art, image, HasPicture);
        if (Win.Worn.FigureShown && Win.Popup.Hidden && Win.Note.Hidden) c.Whole(Win.Middle, "figure", figureBox ?? Win.Figure, Win.Figure);
        return c;
    }

    /// <summary>Measured in place of the figure's box, to see that a cut figure is found.</summary>
    PhoneRect? figureBox;

    async Task State(string name, Action into = null, Action back = null)
    {
        into?.Invoke();
        var c = await Look(name);
        GD.Print($"phone bag {name}: {c.Buttons} buttons, {c.Texts} texts, {c.Pictures} pictures, {c.Rows} rows, {c.Faults.Count} faults");
        foreach (var f in c.Faults) Check(false, $"{name}: {f}");
        back?.Invoke();
    }

    /// <summary>Whether the data has a picture file.</summary>
    bool HasPicture(string name) => Field<MovieDialog>("inventoryMovie")?.View.ResolveImage(name) != null;

    bool HasIcon(ItemData d) => Field<UiAssets>("assets").ImageFile(Ms2.Ui.ChatEmoticons.ChatEmoticonTable.ResourceImageEntry(d.IconPath)) != null;

    MyCharacter Me => (MyCharacter)typeof(HudScene).GetMethod("OfflineMe", Private)!.Invoke(hud, null);

    static bool Fits(UiModel model, ItemData d, EquipSlot slot) => model.Tables.ItemModels.Get(d.ItemPreset)?.HasSlotType((int)slot) == true;

    bool Mine(ItemData d) => d.IsGenderAllowed(Me.User.Gender) && d.IsJobAllowed(Me.User.JobCode) && d.IsLevelAllowed(Me.User.Level);

    /// <summary>The figure wears one item of each of these places.</summary>
    void Wear(Func<ItemData, bool> gear, HashSet<int> used, List<ItemData> known, UiModel model)
    {
        var worn = Me.Equips.ToList();
        long uid = 5001;
        foreach (var slot in new[] { EquipSlot.CL, EquipSlot.PA, EquipSlot.CP, EquipSlot.GL, EquipSlot.SH, EquipSlot.RI, EquipSlot.PD })
        {
            if (worn.Any(e => e.Slot == slot && model.Tables.Items.Get(e.Id) is { HasSkinType: false })) continue;
            if (known.FirstOrDefault(d => gear(d) && Mine(d) && HasIcon(d) && !used.Contains(d.Id) && Fits(model, d, slot) && (slot == EquipSlot.CL || !Fits(model, d, EquipSlot.CL))) is not { } d) { GD.Print("phone bag: nothing to wear as " + slot); continue; }
            used.Add(d.Id);
            worn.Add(new EquipItem { Id = d.Id, Uid = uid++, Slot = slot, Rarity = 3, Amount = 1 });
        }
        dressed = worn;
        PutOn();
    }

    List<EquipItem> dressed;
    void PutOn() => typeof(Ms2Godot.Look.PlayerLook).GetProperty("OfflineWorn")!.SetValue(null, dressed);

    /// <summary>The figure's look puts the starter clothes back when it has loaded: from here on the window's record wears the
    /// test's list whoever wrote last.</summary>
    void Dress(UiModel model)
    {
        var record = model.LocalPlayer;
        model.LocalPlayer = () => { PutOn(); return record(); };
        PutOn();
        ((Action)typeof(MyCharacter).GetField("EquipChanged", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(Me))?.Invoke();
    }

    /// <summary>One item of each kind in the first tab, a full second one, nothing in the others.</summary>
    ItemBook Fill(UiModel model)
    {
        var list = new List<EquipItem>();
        long now = new DateTimeOffset(model.Now).ToUnixTimeSeconds();
        var known = model.Tables.Items.Ids().Select(model.Tables.Items.Get).Where(d => d != null).ToList();
        var used = new HashSet<int>();
        void Add(string kind, Func<ItemData, bool> which, int rarity = 1, Action<EquipItem> change = null, int amount = 1)
        {
            if (known.FirstOrDefault(d => which(d) && !used.Contains(d.Id) && HasIcon(d)) is not { } d) { GD.Print("phone bag: no item for " + kind); return; }
            GD.Print($"phone bag: {kind} is item {d.Id}");
            used.Add(d.Id);
            var e = new EquipItem { Id = d.Id, Uid = 1001 + list.Count, InventorySlot = (short)list.Count, Amount = amount, Rarity = rarity };
            change?.Invoke(e);
            at[kind] = list.Count;
            list.Add(e);
        }
        static bool Gear(ItemData d) => d.IsEquip && !d.HasSkinType && !d.IsCashItem && !d.PCBang && !d.Vip && !d.Wedding;
        for (int g = 1; g <= 6; g++) Add("gear" + g, Gear, g);
        // the longest name of the data, and an item for the place of a worn one
        var font = PhoneUi.For(Field<UiAssets>("assets"), GetWindow(), PhoneBagWindow.LayoutWidth)?.Kit();
        var wide = font == null ? null : known.Where(d => Gear(d) && !used.Contains(d.Id)).MaxBy(d => font.Width(model.Tables.ItemName(d.Id) ?? "", 48));
        if (wide != null) Add("longest-name", d => d.Id == wide.Id, 6);
        Wear(d => Gear(d), used, known, model);
        if (Me.Equips.FirstOrDefault(e => e.Slot == EquipSlot.CL && known.Any(d => d.Id == e.Id && Gear(d))) is { } coat) Add("replacing", d => Mine(d) && Gear(d) && d.Id != coat.Id && Fits(model, d, EquipSlot.CL), 4);
        Check(at.ContainsKey("replacing"), "no item for the place of a worn one");
        Add("enchanted", Gear, 4, e => e.Enchant.Level = 15);
        Add("locked", Gear, 3, e => e.LockState = 1);
        Add("bound", Gear, 4, e => { e.Transfer.HasBinding = true; e.Transfer.BindingId = 7; e.Transfer.BindingName = "a"; });
        Add("expiring", Gear, 2, e => e.ExpiryTime = now + 3600);
        Add("pet", d => d.IsPetItem, 4);
        Add("badge", d => d.GemSubtype > 0, 3);
        Add("outfit", d => d.HasSkinType && !d.IsCashItem);
        Add("gemstone", d => d.IsGemstone, 4);
        Add("lapenshard", d => d.IsLapenshard, 3);
        Add("piece", d => d.IsPieceItem);
        Add("potion", d => d.SkillId != 0 && d.IsStackable && !d.IsLapenshard, 1, null, 50);
        Add("material", d => d.IsStackable && d.SkillId == 0 && !d.IsConsumable, 2, null, 9999);
        Add("consumable", d => d.IsConsumable && d.IsStackable && d.SkillId == 0, 1, null, 7);
        var full = known.Where(d => Gear(d) && !used.Contains(d.Id)).Where((_, i) => i % 37 == 0).Take(60)
            .Select((d, i) => new EquipItem { Id = d.Id, Uid = 2001 + i, InventorySlot = (short)i, Amount = 1, Rarity = 1 + i % 6 }).ToList();
        var book = new ItemBook { TabOf = id => used.Contains(id) ? 0 : 1, BaseSlots = Ms2Godot.Net.BagSlotTable.Load(Field<UiAssets>("assets").Packs) };
        book.Apply(new ItemMessage.LoadTab(0, list));
        book.Apply(new ItemMessage.ExpandCount(1, 24));
        book.Apply(new ItemMessage.LoadTab(1, full));
        return book;
    }

    // ---- taps as the player's

    void Move(Vector2 p, bool held)
    {
        GetViewport().WarpMouse(p);
        Input.ParseInputEvent(new InputEventMouseMotion { Position = p, GlobalPosition = p, Relative = p - mouse, ButtonMask = held ? MouseButtonMask.Left : 0 });
        mouse = p;
    }

    void Press(bool down) => Input.ParseInputEvent(new InputEventMouseButton
    {
        Position = mouse, GlobalPosition = mouse, ButtonIndex = MouseButton.Left, Pressed = down, ButtonMask = down ? MouseButtonMask.Left : 0,
    });

    async Task Tap(PhoneArea a, string part)
    {
        await Seconds(0.4);      // the second of two quick taps at a place does nothing
        var p = a.Find(part) ?? a.List?.Parts.FirstOrDefault(p => p.Name == part);
        if (p == null) { Check(false, $"no {part} in {a.Name}; there are: {string.Join(", ", a.Parts.Concat(a.List?.Parts ?? new()).Where(p => p.Tap != null).Select(p => p.Name).Take(40))}"); return; }
        var b = p.Box;
        if (a.List != null && a.List.Parts.Contains(p)) { a.List.Show(p); b = b.Moved(a.List.View.X, a.List.View.Y - a.List.Scroll.Offset); }
        Move(new Vector2(b.X + b.W / 2f, b.Y + b.H / 2f), false); await Frames(2);
        Press(true); await Frames(2);
        Press(false); await Frames(2);
        Move(new Vector2(1, 1), false);      // the hand cursor lay over the part
    }

    async Task Run()
    {
        await Frames(3);
        for (int i = 0; i < 1200 && (hud = GetTree().CurrentScene as HudScene) == null; i++) await Frames(1);
        bool early = false;
        for (int i = 0; i < 1200 && (Field<UiModel>("hudModel")?.ItemSlotSources == null || !Ms2Godot.Field.LoadComplete); i++)
        {
            early |= PhoneUi.Made;
            await Frames(1);
        }
        var model = Field<UiModel>("hudModel");
        Check(!early && !PhoneUi.Made, "the field load makes nothing of the phone windows");
        for (int i = 0; i < 1200 && (!PhoneUi.Made || PhoneUi.Working); i++) await Frames(1);
        Check(PhoneUi.Made && !PhoneUi.Working, "the pictures of the phone windows are made once the field is in, before one opens");
        ulong began = Time.GetTicksUsec();
        var set = PhoneUi.For(Field<UiAssets>("assets"), GetWindow(), PhoneBagWindow.LayoutWidth);
        GD.Print($"phone bag: the pictures of the first open {(Time.GetTicksUsec() - began) / 1000.0:F2} ms");
        var book = Fill(model);
        Set("offlineBook", book);
        Set("offlineInventory", new InventoryView(book)
        {
            RequestMove = (uid, slot) => asked.Add($"move {uid} {slot}"),
            RequestEquip = (uid, slot, kind) => asked.Add($"equip {uid}"),
            RequestUnequip = uid => asked.Add($"unequip {uid}"),
            RequestSwapEquip = (uid, slot) => asked.Add($"swap {uid} {slot}"),
            RequestSort = (tab, stack) => asked.Add($"sort {tab}"),
        });
        Check(set != null, "the packs have every picture of the phone bag");
        if (set == null) return;
        for (int i = 0; i < 3; i++)
        {
            ulong t = Time.GetTicksUsec();
            Call("OpenInventory");
            GD.Print($"phone bag: open {i} call {(Time.GetTicksUsec() - t) / 1000.0:F2} ms");
            await Seconds(0.4);
        }
        Check(Win != null, "the phone's window is open");
        if (Win == null) return;
        Check(Field<MyInfoController>("myInfo") is { IsClosed: false }, "the character's half is open");
        await Seconds(2);      // the figure's look loads
        Dress(model);
        await Seconds(1);
        // the starter clothes also hold a piece that is in no slot of this window
        foreach (var e in dressed.Where(e => e.Uid != 0 && Win.Worn.Slots.Any(s => InSlot(s.Binding, e)) && model.Tables.Items.Get(e.Id) is { HasSkinType: false }))
            Check(Win.Worn.Slots.Any(s => InSlot(s.Binding, e) && Win.Worn.ItemAt(s.Binding) == e.Uid), $"the worn item {e.Id} is in its slot {e.Slot}");
        await State("open");
        foreach (var (kind, slot) in at) await State("item-" + kind, () => Win.ChooseSlot(slot));
        await Money();
        await Worn();
        await Texts();
        await Planted();
        await Drive();
        await Desktop();
    }

    /// <summary>The desktop's own windows, for the report only.</summary>
    async Task Desktop()
    {
        Settings.TouchWindows = TouchOptions.Mode.Off;
        Call("OpenInventory"); await Seconds(1);
        Check(Win == null, "with phone windows off the desktop's bag opens");
        var lines = new List<string>();
        if (Bag.Native is BagWindow bag) lines.AddRange(DesktopAlignment.Bag(bag, Field<MovieDialog>("inventoryMovie"), await Picture("desktop-bag")));
        Call("OpenInventory"); await Seconds(0.5);
        Call("OpenMyInfo"); await Seconds(1);
        if (Field<MyInfoController>("myInfo")?.Native is CharacterWindow me) lines.AddRange(DesktopAlignment.Character(me, Field<MovieDialog>("myInfoMovie"), await Picture("desktop-character")));
        Check(lines.Count > 10, $"the desktop's windows give {lines.Count} lines");
        foreach (var l in lines) GD.Print("desktop report: " + l);
    }

    async Task<Image> Picture(string name)
    {
        await Frames(4);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        var image = GetViewport().GetTexture().GetImage();
        if (shotDir != null) image.SavePng(Path.Combine(shotDir, $"{++shot:00}-{name}.png"));
        return image;
    }

    async Task Money()
    {
        var pc = Bag.Pc;
        long was = pc.Mesos;
        foreach (long amount in new[] { 0L, 9_999_999_999L }) await State("mesos-" + amount, () => pc.Mesos = amount);
        pc.Mesos = was;
    }

    /// <summary>The character's half: worn items in the panel, both tabs of an item that replaces one, the other two sets of places.</summary>
    async Task Worn()
    {
        var places = Win.Worn.Slots.Select(s => s.Binding).Where(b => Win.Worn.ItemAt(b) > 0).ToList();
        Check(places.Count > 0, "the figure wears nothing");
        foreach (var place in places.Take(2)) await State("worn-" + place.Replace('.', '-'), () => Win.ChooseWorn(place));
        if (at.TryGetValue("replacing", out int slot))
        {
            Win.ChooseSlot(slot);
            await State("replacing");
            Check(Win.Details.Find("equipped") != null, "an item that replaces a worn one has a tab for it");
            if (Win.Details.Find("equipped") != null) { await Tap(Win.Details, "equipped"); await State("replaced"); await Tap(Win.Details, "this one"); }
            if (Win.Details.Find("quick slot") == null && at.TryGetValue("potion", out int potion)) Win.ChooseSlot(potion);
            if (Win.Details.Find("quick slot") is null) await Frames(2);
            if (Win.Details.Find("quick slot") != null) { await Tap(Win.Details, "quick slot"); await State("quick-slots", null, Win.ClosePopup); }
            else Check(false, "no item offers a quick slot");
        }
        for (int i = 1; i < Win.Worn.Tabs.Count; i++)
        {
            await Tap(Win.Middle, "set " + i); await Seconds(0.3);
            // a new box leaves the first moment's taps alone, they were meant for what it opened over
            if (hud.MessageBoxShown) { GD.Print("phone bag: set " + i + " asks"); await Seconds(MessageBoxWindow.SecondTap); hud.ClickMessageBox(0); await Seconds(0.3); }
            Check(!hud.MessageBoxShown, "the box is gone after its answer");
            await State("set-" + i);
        }
        await Tap(Win.Middle, "set 0");
    }

    /// <summary>Every label half as long again, as some languages have them; then a search.</summary>
    async Task Texts()
    {
        var plain = Win.Translate;
        Win.Translate = key => plain(key) is { Length: > 1 } t && !t.Contains('<') ? t + " " + t[..(t.Length / 2)] : plain(key);
        Win.Start(); Win.MarkAll();
        foreach (var kind in new[] { "replacing", "gear6", "potion" }.Where(at.ContainsKey)) await State("long-labels-" + kind, () => Win.ChooseSlot(at[kind]));
        await Tap(Win.Grid, "bag more"); await State("long-labels-menu", null, Win.ClosePopup);
        await Tap(Win.Middle, "character"); await State("long-labels-character");
        await Tap(Win.Middle, "character");
        Win.Translate = plain;
        Win.Start(); Win.MarkAll();
        await State("searching", () => Win.SearchChanged("a name that is longer than the box it is written in, as one may be"));
        await State("search-empty", () => Win.SearchChanged(""));
    }

    /// <summary>The check itself: a button of the bag that was moved must be found.</summary>
    async Task Planted()
    {
        Win.MarkAll(); Win.Settle();
        void Shift(PhonePart p, int by)
        {
            p.Box = p.Box.Moved(by, 0);
            for (int i = 0; i < p.Texts.Count; i++) p.Texts[i] = p.Texts[i] with { X = p.Texts[i].X + by };
            for (int i = 0; i < p.Icons.Count; i++) p.Icons[i] = p.Icons[i] with { Box = p.Icons[i].Box.Moved(by, 0) };
        }
        Shift(Win.Bar.Find("close"), -5);
        Shift(Win.Grid.Find("sort"), 4);
        // as if the picture ended where the figure's body is
        var f = Win.Figure;
        figureBox = new PhoneRect(f.X + f.W * 2 / 5, f.Y, f.W / 5, f.H);
        var c = await Look(null);
        figureBox = null;
        foreach (var part in new[] { "title bar / close", "bag / ", "character / figure" }) Check(c.Faults.Any(f => f.StartsWith(part)), $"a moved {part} is not found: {string.Join("; ", c.Faults.Take(5))}");
        Win.MarkAll();
        await State("after-planted");
    }

    static PhoneBagCanvas Canvas(Node from)
    {
        if (from is PhoneBagCanvas found) return found;
        foreach (var child in from.GetChildren()) if (Canvas(child) is { } below) return below;
        return null;
    }

    /// <summary>The list stands under the finger in the picture of the same frame; nothing is laid out again and nothing is allocated.</summary>
    async Task Swipe()
    {
        var list = Win.Grid.List;
        double x = list.View.X + list.View.W / 2.0, y = list.View.Bottom - 60, from = y - Win.M.Swipe - 4;
        list.Scroll.Jump(0);
        var canvas = Canvas(hud);
        await Until(() => canvas.AllDrawn);
        Check(canvas.AllDrawn, "the slots out of sight are drawn while the list rests");
        Win.MouseDown(x, y); Win.MouseMove(x, from);
        await Frames(3);
        int before = list.Scroll.Offset;
        long bytes = long.MaxValue;     // down, up and down again: what the runtime makes once is not a move's
        for (int round = 0; round < 3; round++)
        {
            long start = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 1; i <= 100; i++) Win.MouseMove(x, round == 1 ? from - 100 + i : from - i);
            bytes = Math.Min(bytes, GC.GetAllocatedBytesForCurrentThread() - start);
        }
        Check(list.Scroll.Offset - before == 100, $"the list moved {list.Scroll.Offset - before} under a finger that moved 100");
        Check(!Win.Dirty, "a swipe marks an area to be drawn again");
        Check(bytes == 0, $"{bytes} bytes in 100 moves");
        GD.Print($"phone bag swipe: {bytes} bytes in 100 moves");
        await State("swiping");
        Win.MouseUp(x, from - 100, false);
        for (int i = 0; i < 600 && Win.Counting; i++) await Frames(1);
        Check(!Win.Counting && !Win.Dirty, "the window rests after a swipe");
        bytes = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1000; i++) Win.Advance(1 / 60.0);
        bytes = GC.GetAllocatedBytesForCurrentThread() - bytes;
        Check(bytes == 0 && !Win.Dirty, $"{bytes} bytes in 1000 quiet frames");
    }

    /// <summary>A screen that gets other safe edges with the same size: the open window is laid out for them, and only then.</summary>
    async Task Edges()
    {
        var (open, edges) = (Win, TouchDisplay.TestSafe);
        TouchDisplay.TestSafe = edges + new Vector4(edges.X > 0 ? 12 : 48, 0, 0, 0);
        await Until(() => Win != null && Win != open);
        Check(Win != null && Win != open && Win.M.SafeLeft > open.M.SafeLeft, "other safe edges lay the open window out again");
        await Seconds(0.8);
        await State("other-edges");
        open = Win;
        TouchDisplay.TestSafe = new Vector4(TouchDisplay.TestSafe.Z, 0, TouchDisplay.TestSafe.X, 0);
        await Seconds(0.8);
        Check(Win == open, "a device turned upside down keeps the open window");
        TouchDisplay.TestSafe = edges;
        await Until(() => Win != null && Win != open);
        await Seconds(0.6);
    }

    async Task Drive()
    {
        // a tap selects and does nothing else; a second one neither
        int slot = at.GetValueOrDefault("replacing", at["gear2"]);
        Me.Dead = false;       // a character without stats counts as dead, and a dead one wears nothing
        await Tap(Win.Grid, "slot " + slot);
        Check(Win.ChosenSlot == slot, $"a tap on slot {slot} chooses it, not {Win.ChosenSlot}");
        await Tap(Win.Grid, "slot " + slot);
        Check(asked.Count == 0 && Win.ChosenSlot == slot, "a second tap does nothing: " + string.Join(", ", asked));
        await Tap(Win.Details, "main");
        GD.Print("phone bag: the main button asked: " + string.Join(", ", asked));
        Check(asked.Count == 1, "the main button asks for one thing: " + (Win.Details.Find("main")?.Why ?? "no reason given"));
        asked.Clear();
        await Tap(Win.Details, "more"); await State("item-menu", null, Win.ClosePopup);
        await Tap(Win.Grid, "bag more"); await State("bag-menu", null, Win.ClosePopup);
        await Tap(Win.Kinds, Win.Kinds.List.Parts[1].Name); await State("full-tab");
        await Swipe();
        await State("scrolled", () => { Win.Grid.List.Scroll.Jump(Win.Grid.List.Scroll.Max); Win.MarkAll(); });
        await Tap(Win.Kinds, Win.Kinds.List.Parts[2].Name); await State("empty-tab");
        await Tap(Win.Middle, "character"); await State("character-page");
        await State("character-page-end", () => { Win.Details.List.Scroll.Jump(Win.Details.List.Scroll.Max); Win.MarkAll(); });
        await Tap(Win.Bar, "close");
        // the closing motion counts frames, so it takes longer on a slow run
        bool Closed() => Win == null && Bag is null or { IsClosed: true } && Field<MyInfoController>("myInfo") is null or { IsClosed: true };
        string Halves() => $" (window {(Win == null ? "gone" : "there")}, bag {Bag?.IsClosed}, character {Field<MyInfoController>("myInfo")?.IsClosed})";
        await Until(Closed);
        Check(Closed(), "the close button closes both halves" + Halves());
        // the character's key opens the same window
        Call("OpenMyInfo"); await Until(() => Win != null); await Seconds(0.6);
        Check(Win is { ShowsCharacter: true }, "the character key opens the phone's window at the character's page");
        await Edges();
        Call("ToggleMyInfo"); await Until(Closed);
        Check(Closed(), "the character key closes it" + Halves());
        // with the bag open at its items the key turns to the character, and what was searched for stays
        Call("OpenInventory"); await Until(() => Win != null); await Seconds(0.6);
        var shown = Win;
        Win.SearchChanged("a");
        Call("ToggleMyInfo"); await Seconds(0.3);
        Check(Win == shown && Win is { ShowsCharacter: true, State.Search: "a" }, "the character key turns the open bag to the character's page" + Halves());
        Call("ToggleMyInfo"); await Until(Closed);
        Check(Closed(), "the character key closes it from that page" + Halves());
    }
}

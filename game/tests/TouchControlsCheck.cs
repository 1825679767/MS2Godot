using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Godot;
using Ms2.Avm2.Flash;
using Ms2.Formats.Options;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2.Ui.Skills;
using Ms2.Ui.Touch;
using Ms2Godot.Movement;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Check (res://tests/touch_controls.tscn, game data) of the touch controls (port extension, HudScene.Touch) in the offline field,
/// with scripted fingers through Godot's own touch events and the job's own skills on all 22 quick slots:
/// - off (the desktop's default) nothing is made, the bar shows and the tick allocates nothing; on, the round slots show and the
///   bar's do not;
/// - a tap uses the slot of the shown page, on each of the three pages; a flick out uses page 2's and a flick in page 3's without
///   turning the page, and a tap that slips is still a tap;
/// - a held button holds its key and lets go with the finger; a drag aims the cast, and a drag onto the cancel mark uses nothing;
/// - the stick walks, a finger on free space turns the camera, and a third casts at the same time;
/// - the bag opened in the middle lets go of everything, and takes the finger that lands on it, not one that waited there; a key hides the controls and a
///   finger brings them back;
/// - the guide's arrow at a quick slot is at its round button, or at the page button (compact: the page's dot);
/// - the idle controls' tick allocates 0 B.
/// <c>--compact 1</c> does the same with the compact layout and its four pages. <c>--shot-dir DIR</c> (on a display) saves pictures, <c>--size WxH</c> sizes the window, <c>--safe L,T,R,B</c> gives a safe area's insets. Needs <c>--options-file</c> after
/// "--". Quits 0 when all hold, 1 on a failure, 2 without --options-file.
/// </summary>
public partial class TouchControlsCheck : Node
{
    public override void _Ready()
    {
        bool optionsFile = false;
        var size = new Vector2I(1280, 720);
        string shots = null, safe = null;
        bool compact = false;
        var args = OS.GetCmdlineUserArgs();
        for (int i = 0; i + 1 < args.Length; i++)
        {
            if (args[i] == "--options-file") optionsFile = true;
            if (args[i] == "--shot-dir") shots = args[i + 1];
            if (args[i] == "--safe") safe = args[i + 1];
            if (args[i] == "--compact") compact = args[i + 1] == "1";
            if (args[i] == "--size" && args[i + 1].Split('x') is { Length: 2 } wh && int.TryParse(wh[0], out int w) && int.TryParse(wh[1], out int h))
                size = new Vector2I(w, h);
        }
        if (!optionsFile)
        {
            GD.Print("touch controls: FAIL no --options-file after \"--\": the check would write the shared user option files");
            GetTree().Quit(2);
            return;
        }
        // a 6.7 inch phone at 3120x1440 (512 dpi), a 6.5 inch one at the other sizes
        float inches = size.X == 3120 ? 6.7f : 6.5f;
        System.Environment.SetEnvironmentVariable("MS2_TOUCH_SAFE", safe);
        System.Environment.SetEnvironmentVariable("MS2_TOUCH_DPI", (size.Length() / inches).ToString(System.Globalization.CultureInfo.InvariantCulture));
        GetTree().Root.Size = size;
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new TouchControlsDriver { ShotDir = shots, Compact = compact });
        GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
    }
}

public partial class TouchControlsDriver : Node
{
    const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;
    const BindingFlags PrivateStatic = BindingFlags.NonPublic | BindingFlags.Static;
    public string ShotDir;
    public bool Compact;        // the phone layout, else the full one
    readonly List<string> fails = new();
    HudScene hud;
    UiModel model;
    TouchReader reader;
    TouchLayout layout;
    TouchSlot[] slots;
    IEnumerator<int> run;
    int ticks, wait, casts;

    void Check(bool ok, string what) { if (!ok) { fails.Add(what); GD.PrintErr("touch controls: " + what); } }

    object Get(string field) => typeof(HudScene).GetField(field, Private)!.GetValue(hud);
    void Put(string field, object v) => typeof(HudScene).GetField(field, Private)!.SetValue(hud, v);
    object Call(string method, params object[] a) => typeof(HudScene).GetMethod(method, Private)!.Invoke(hud, a);
    static bool KeyIdDown(int id) => (bool)typeof(HudScene).GetMethod("KeyIdDown", PrivateStatic)!.Invoke(null, new object[] { id })!;

    void Finger(int id, Vector2 at, bool down, bool lost = false)
    {
        var p = GetViewport().GetFinalTransform() * at;
        Input.ParseInputEvent(new InputEventScreenTouch { Index = id, Position = p, Pressed = down, Canceled = lost });
    }

    int waited;

    /// <summary>Counts the left button's presses of the engine's mouse.</summary>
    sealed partial class MousePresses : Node
    {
        public int Count;
        public override void _Input(InputEvent e) { if (e is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true }) Count++; }
    }

    void Drag(int id, Vector2 at)
    {
        var p = GetViewport().GetFinalTransform() * at;
        Input.ParseInputEvent(new InputEventScreenDrag { Index = id, Position = p });
    }

    static void KeyPress(Key k, bool down) => Input.ParseInputEvent(new InputEventKey { PhysicalKeycode = k, Keycode = k, Pressed = down });

    Vector2 At(TouchButton b) => new(layout.X(b), layout.Y(b));
    TouchButton Place(int i) => (TouchButton)((int)TouchButton.Slot1 + i);
    float Mm => layout.PxPerMm;

    Vector2 Out(TouchButton b) => b == layout.Pivot ? new Vector2(-1f, -1f).Normalized() : (At(b) - new Vector2(layout.PivotPxX, layout.PivotPxY)).Normalized();

    void Shot(string name)
    {
        if (ShotDir == null || DisplayServer.GetName() == "headless") return;
        var size = GetTree().Root.Size;
        string path = $"{ShotDir}/touch-{size.X}x{size.Y}-{name}.png";
        GetViewport().GetTexture().GetImage().SavePng(path);
        GD.Print($"touch controls: shot {path}");
    }

    /// <summary>The key of the last slot press (TweenPressedSlots takes each press's), 0 after <see cref="Clear"/>.</summary>
    int Pressed => (int)Get("tweenKey");
    void Clear() { Put("tweenKey", 0); Put("framePress", null); }
    int SlotKey(int slot) => (int)Call("TouchSlotKey", slot);
    int PressedSlot { get { int k = Pressed; for (int i = 0; k != 0 && i < TouchLayout.Slots; i++) if (SlotKey(i) == k) return i; return -1; } }
    CastRecord Cast => (CastRecord)Get("framePress");
    Player Me => (Player)Get("touchPlayer");

    long Measure(int n)
    {
        var tick = (Action<double>)Delegate.CreateDelegate(typeof(Action<double>), hud, typeof(HudScene).GetMethod("TickTouch", Private)!);
        const double frame = 1.0 / 60.0;
        for (int i = 0; i < 30; i++) tick(frame);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < n; i++) tick(frame);
        return GC.GetAllocatedBytesForCurrentThread() - before;
    }

    /// <summary>The bytes of 1000 calls of one part of the tick, to name what a failed idle check found.</summary>
    long MeasurePart(string method)
    {
        var m = typeof(HudScene).GetMethod(method, Private)!;
        if (m.ReturnType.IsByRefLike) return -1;
        Action call = m.ReturnType == typeof(void) ? m.CreateDelegate<Action>(hud) : m.ReturnType == typeof(bool)
            ? ((Func<bool>)m.CreateDelegate(typeof(Func<bool>), hud)) is { } f ? () => f() : null
            : ((Func<object>)m.CreateDelegate(typeof(Func<object>), hud)) is { } g ? () => g() : null;
        for (int i = 0; i < 30; i++) call();
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1000; i++) call();
        return GC.GetAllocatedBytesForCurrentThread() - before;
    }

    public override void _Process(double delta)
    {
        if (hud == null)
        {
            if (GetTree().CurrentScene is HudScene h && h.IsInsideTree() && Field.LoadComplete) { hud = h; wait = 30; run = Run(); }
            else if (++ticks > 1800) { Check(false, "timed out waiting for HudScene"); Done(); }
            return;
        }
        if (wait-- > 0) return;
        try
        {
            if (run.MoveNext()) { wait = run.Current; return; }
        }
        catch (Exception e) { Check(false, e.ToString()); }
        Done();
    }

    /// <summary>The offline character's job with its skills learnt, at level 70, and 22 of them on the bars, each aim kind first.</summary>
    internal static UiModel Seed(HudScene hud, bool dash = false, int places = TouchLayout.Places)
    {
        object Get(string field) => typeof(HudScene).GetField(field, Private)!.GetValue(hud);
        var model = (UiModel)Get("hudModel");
        var t = model.Tables.Skills;
        typeof(HudScene).GetMethod("EnsureSlotJobs", Private)!.Invoke(hud, null);
        var jobs = (JobSystem)Get("slotJobs");
        int group = model.Player.SubJob / 10;
        var pool = t.Jobs.AllJobs.First(j => j.JobGroupId == group).Skills
            .Where(s => !s.OutOfTree && s.LearnLevel <= 70 && t.GetSkillData(s.SkillId) is { MainType: not 6 }).ToList();
        jobs.Read(1, group, pool.Select(s => new BookSkill((int)s.SkillId, 1, false, true, false)));
        model.Player.Level = 70;
        (model.Player.HpCur, model.Player.HpMax, model.Player.SpCur, model.Player.SpMax, model.Player.EpCur, model.Player.EpMax) = (50000, 50000, 5000, 5000, 5000, 5000);
        var byKind = pool.Select(s => (Id: (int)s.SkillId, Kind: TouchSkills.Of(t.GetSkillData(s.SkillId), 1, model.Tables.MagicPaths).Aim))
            .GroupBy(s => s.Kind).OrderBy(g => g.Key).Select(g => new Queue<int>(g.Select(s => s.Id))).ToList();
        var ids = new List<int>();
        while (ids.Count < TouchLayout.Slots && byKind.Any(q => q.Count > 0)) foreach (var q in byKind) if (q.Count > 0 && ids.Count < TouchLayout.Slots) ids.Add(q.Dequeue());
        // a skill that moves the character on the second page is the dodge button
        int move = dash ? ids.FindIndex(id => TouchSkills.Of(t.GetSkillData((uint)id), 1, model.Tables.MagicPaths).Aim == TouchAim.Move) : -1;
        if (move >= 0 && move < places) (ids[move], ids[places]) = (ids[places], ids[move]);
        GD.Print($"touch controls: job {group}: {pool.Count} skills to use, {ids.Count} on the bars");
        var info = Get("playerInfo");
        var fields = (QuickSlotEntry[])info.GetType().GetField("slotFields", Private)!.GetValue(info);
        var entries = new List<(int, QuickSlotEntry)>();
        int[] potions = Array.FindAll(new[] { 20000028, 20000022, 20000027, 20000982 }, id => model.Tables.Items.Get(id) != null);
        for (int i = 0; i < TouchLayout.Slots; i++)
        {
            var e = i < ids.Count && i < TouchLayout.Slots - 2 ? new QuickSlotEntry(ids[i], 0, 0)
                : potions.Length > 0 ? new QuickSlotEntry(0, potions[i % potions.Length], 0) : default;
            entries.Add((i, e));
            if (fields != null) fields[i] = e;
        }
        // a new character's key table with the entries on its first page, as the server sends them
        var keys = new ServerKeyTable();
        keys.Apply(new Maple2.PacketLib.Tools.ByteReader(ServerKeyTable.Write(0, true, null, 0, null)));
        keys.Apply(new Maple2.PacketLib.Tools.ByteReader(ServerKeyTable.Write(7, false, null, 0,
            new IReadOnlyList<(int, QuickSlotEntry)>[] { entries })));
        model.ServerKeys = keys;
        return model;
    }

    /// <summary>No slot of the original bar shows, nor its page arrows and minimise buttons.</summary>
    static bool BarHidden(MainPlayerInfoController bar) => bar.VisibleSlotMask() == 0
        && bar.SkillBar is Ms2.Avm2.Flash.AsDisplayObject { EffectivelyVisible: false };

    /// <summary>The guide's arrow at a quick slot: the top of its round button, for a slot of another page the page button's or, compact, that page's dot.</summary>
    void GuideArrowAtSlots()
    {
        float u = (float)Get("u");
        for (int slot = 0; slot < TouchLayout.Slots; slot++)
        {
            var b = slot < layout.PagePlaces ? Place(slot) : TouchButton.Page;
            var at = hud.GuideEvent.TouchSlotPos?.Invoke(slot);
            var want = At(b) - new Vector2(0f, layout.Radius(b));
            if (b == TouchButton.Page && layout.IsCompact)
            {
                var (x, y, r) = layout.Dot(slot / layout.PagePlaces);
                want = new Vector2(x, y - r);
            }
            Check(at is { } p && new Vector2((float)p.X * u, (float)p.Y * u).DistanceTo(want) < 1f, $"the guide's arrow for slot {slot + 1} is at {at}, not at {b}");
        }
    }

    bool CastOver() => (string)hud.OwnCastScripted() == "none";

    IEnumerator<int> Run()
    {
        Check(Get("touchView") == null && !(bool)Get("touchUp"), "the controls are up with the option on its default at a desktop");
        long off = Measure(1000);
        Check(off == 0, $"off, 1000 ticks allocate {off} B");
        model = Seed(hud);
        Settings.TouchCompactControls = Compact ? TouchOptions.Mode.On : TouchOptions.Mode.Off;
        Settings.TouchMode = TouchOptions.Mode.On;
        yield return 20;
        Check((bool)Get("touchUp"), "the option on brings nothing up");
        if (!(bool)Get("touchUp")) yield break;
        reader = (TouchReader)Get("touchReader");
        layout = (TouchLayout)Get("touchLayout");
        Check(layout.IsCompact == Compact, "the compact option does not choose the layout");
        slots = (TouchSlot[])Get("touchSlots");
        var me = Me;
        for (int i = 0; i < TouchLayout.Slots; i++) GD.Print($"touch controls: slot {i + 1}: {slots[i].SkillId}/{slots[i].ItemId} {slots[i].Skill.Aim} {reader.Uses[i]} {slots[i].Reason} key {SlotKey(i)} icon {(slots[i].Icon != null)}");
        Check(slots.All(s => s.Empty || s.Icon != null), "a slot has no icon");
        var bar = (MainPlayerInfoController)Get("playerInfo");
        Check(BarHidden(bar), "the original bar still shows");
        Shot("page1");
        yield return 1;
        GuideArrowAtSlots();

        // every slot of every page by a tap
        for (int page = 0; page < layout.PageCount; page++)
            for (int i = 0; i < layout.PagePlaces; i++)
            {
                int slot = layout.SlotOf(i, page);
                if (slot < 0) continue;
                while (reader.Page != page) reader.TurnPage(1, Time.GetTicksMsec());
                if (i == 0)
                {
                    yield return 2;
                    Shot($"page{page + 1}");
                    yield return 1;
                    do reader.TurnPage(1, Time.GetTicksMsec()); while (reader.Page != page);   // a slow picture uses up the page's 3 s: they start again
                }
                Clear();
                Finger(0, At(Place(i)), true);
                yield return 1;
                Finger(0, At(Place(i)) + new Vector2(1.5f * Mm, 0f), false);   // a tap that slips
                yield return 2;
                Check(PressedSlot == slot, $"a tap on place {i + 1} of page {page + 1} used slot {PressedSlot + 1}, not {slot + 1}");
                if (Cast != null) casts++;
                for (int w = 0; w < 90 && !CastOver(); w++) yield return 0;
            }
        GD.Print($"touch controls: {casts} of the {TouchLayout.Slots} taps gave a cast");
        Check(casts > 0, "no tap gave a cast");
        while (reader.Page != 0) reader.TurnPage(1, Time.GetTicksMsec());

        // flicks use the other pages' slots, the page stays
        for (int i = 0; i < layout.PagePlaces; i++)
            for (int dir = 1; dir >= -1; dir -= 2)
            {
                int slot = layout.SlotOf(i, dir > 0 ? 1 : layout.PageCount - 1);
                if (slot < 0 || slots[slot].Empty) continue;
                Clear();
                Finger(0, At(Place(i)), true);
                Drag(0, At(Place(i)) + Out(Place(i)) * (dir * 7f * Mm));
                Finger(0, At(Place(i)) + Out(Place(i)) * (dir * 7f * Mm), false);
                yield return 2;
                Check(PressedSlot == slot && reader.Page == 0, $"a flick {(dir > 0 ? "out" : "in")} from place {i + 1} used slot {PressedSlot + 1} on page {reader.Page + 1}, not {slot + 1}");
                for (int w = 0; w < 90 && !CastOver(); w++) yield return 0;
            }

        // a held attack button is the held key
        int attack = ((int[])Get("touchButtonKey"))[(int)TouchButton.Attack];
        Check(attack != 0 && layout.Shown(TouchButton.Attack), "no attack button");
        Finger(0, At(TouchButton.Attack), true);
        yield return 12;
        Check(KeyIdDown(attack), "the held attack button does not hold its key");
        Shot("attack");
        Finger(0, At(TouchButton.Attack), false);
        yield return 3;
        Check(!KeyIdDown(attack), "the attack key stays down after the finger");
        for (int w = 0; w < 120 && !CastOver(); w++) yield return 0;

        // each kind that aims: a drag to the left and to the right turns the cast that way, the cancel mark uses nothing
        foreach (var kind in new[] { TouchAim.Face, TouchAim.Ground, TouchAim.Move, TouchAim.Pick })
        {
            int slot = Array.FindIndex(slots, s => !s.Empty && !s.IsItem && s.Skill.Aim == kind && s.Reason == SlotDisableReason.None && s.Cool <= 0f);
            if (slot < 0) { GD.Print($"touch controls: no ready {kind} skill"); continue; }
            var b = Place(slot % layout.PagePlaces);
            foreach (var dir in new[] { new Vector2(-1f, 0f), new Vector2(0.6f, -0.8f) })
            {
                FillSp();
                while (reader.Page != slot / layout.PagePlaces) reader.TurnPage(1, Time.GetTicksMsec());
                Clear();
                if (reader.Uses[slot] != TouchUse.Aim) { GD.Print($"touch controls: slot {slot + 1} {kind} is {reader.Uses[slot]}"); break; }
                double down = Time.GetTicksMsec();
                Finger(0, At(b), true);
                Drag(0, At(b) + dir * 9f * Mm);     // with the press: two slow frames can outlast the hold's time
                for (int w = 0; w <= TouchReader.DecideFrames || Time.GetTicksMsec() < down + TouchReader.AimHoldMs + 50; w++) yield return 0;
                yield return 2;
                Check(Pressed == 0, $"{kind}: the drag cast before the finger was off");
                Check(reader.CanCancel, $"{kind}: no cancel mark on the drag");
                Shot($"aim-{kind}".ToLowerInvariant());
                Finger(0, At(b) + dir * 9f * Mm, false);
                yield return 2;
                Check(PressedSlot == slot, $"{kind}: the drag let go used slot {PressedSlot + 1}, not {slot + 1}");
                if (Cast is { } c)
                {
                    var want = me.WorldDir(new Vector2(dir.X, -dir.Y)).Normalized();
                    var got = new Vector3(c.Direction.X, c.Direction.Z, -c.Direction.Y);
                    GD.Print($"touch controls: {kind} skill {c.Skill.Id} aimed {want}, cast {got}");
                    Check(new Vector3(got.X, 0, got.Z).Normalized().Dot(new Vector3(want.X, 0, want.Z).Normalized()) > 0.9f, $"{kind}: aimed {want}, cast {got}");
                }
                else GD.Print($"touch controls: {kind} slot {slot + 1} gave no cast: {slots[slot].Reason} cool {slots[slot].Cool}");
                for (int w = 0; w < 200 && !CastOver(); w++) yield return 0;
            }
            while (reader.Page != slot / layout.PagePlaces) reader.TurnPage(1, Time.GetTicksMsec());
            Clear();
            double landed = Time.GetTicksMsec();
            Finger(0, At(b), true);
            Drag(0, At(b) + new Vector2(-9f * Mm, 0f));
            for (int w = 0; w <= TouchReader.DecideFrames || Time.GetTicksMsec() < landed + TouchReader.AimHoldMs + 50; w++) yield return 0;
            yield return 2;
            Drag(0, At(TouchButton.Cancel));
            yield return 2;
            Check(reader.OnCancel, $"{kind}: the finger is not on the cancel mark");
            if (kind == TouchAim.Pick) Shot("cancel");
            Finger(0, At(TouchButton.Cancel), false);
            yield return 2;
            Check(Pressed == 0, $"{kind}: the cancelled drag used slot {PressedSlot + 1}");
        }
        while (reader.Page != 0) reader.TurnPage(1, Time.GetTicksMsec());

        // stick, camera and a skill at once
        var stick = new Vector2(layout.Width * 0.15f, layout.Height * 0.72f);
        var free = new Vector2(layout.Width * 0.6f, layout.Height * 0.3f);
        var from = me.GlobalPosition;
        float yaw = (float)typeof(Field).GetField("camYaw", Private)!.GetValue(Field.Active)!;
        Finger(0, stick, true);
        yield return 1;
        Drag(0, stick + new Vector2(8f * Mm, 0f));
        yield return 2;
        Finger(1, free, true);
        yield return 1;
        for (int i = 1; i <= 8; i++) { Drag(1, free + new Vector2(i * 4f * Mm, 0f)); yield return 1; }
        Clear();
        Finger(2, At(TouchButton.Slot1), true);
        yield return 1;
        Finger(2, At(TouchButton.Slot1), false);
        yield return 2;
        Check(PressedSlot == 0, "no cast by the third finger while walking and turning");
        Check(reader.StickHeld, "the stick was let go by the other fingers");
        Shot("three-fingers");
        for (int w = 0; w < 60 && me.GlobalPosition.DistanceTo(from) < 60f; w++) yield return 0;
        Check(me.GlobalPosition.DistanceTo(from) >= 60f, $"the stick moved the player {me.GlobalPosition.DistanceTo(from):0} units");
        float turned = (float)typeof(Field).GetField("camYaw", Private)!.GetValue(Field.Active)! - yaw;
        GD.Print($"touch controls: walked {me.GlobalPosition.DistanceTo(from):0} units, turned {Mathf.RadToDeg(turned):0.0} degrees");
        Check(Mathf.Abs(turned) > 0.02f, "the drag on free space turned no camera");

        // the bag in the middle lets go of everything
        Finger(1, free, false);
        Finger(1, At(TouchButton.Attack), true);
        yield return 3;
        Check(KeyIdDown(attack) && MoveInput.Read().Move != Vector2.Zero, "the stick and the attack are not held before the bag opens");
        Call("ToggleInventory");
        yield return 6;
        Check(!KeyIdDown(attack) && !reader.StickHeld, "the bag opened and the attack or the stick is still held");
        Check(!BarHidden(bar), "the original slots do not come back with the bag");
        Shot("bag");
        Finger(0, stick, false);
        Finger(1, At(TouchButton.Attack), false);
        yield return 2;
        Call("ToggleInventory");
        yield return 20;
        // a finger that rests on the chat or a HUD piece while a window opens is no click on the window
        var presses = new MousePresses();
        AddChild(presses);
        foreach (var owner in new[] { TouchOwner.Scroll, TouchOwner.Either, TouchOwner.Own })
        {
            Vector2? spot = null;
            for (float y = 2 * Mm; y < layout.Height && spot == null; y += 2 * Mm)
                for (float x = 2 * Mm; x < layout.Width && spot == null; x += 2 * Mm)
                    if ((TouchOwner)Call("TouchOwnerAt", GetViewport(), new Vector2(x, y)) == owner) spot = new Vector2(x, y);
            GD.Print($"touch controls: a finger of kind {owner} at {spot}");
            if (spot is not { } rest) continue;
            waited++;
            Finger(3, rest, true);
            yield return 3;
            Call("ToggleInventory");
            yield return 6;
            presses.Count = 0;
            Finger(3, rest, false);
            yield return 4;
            Check(presses.Count == 0, $"a finger that rested ({owner}) while the bag opened clicked when it was lifted");
            Call("ToggleInventory");
            yield return 20;
        }
        Check(waited > 0, "no place on the screen where a finger waits to be a tap");
        presses.QueueFree();
        Settings.TouchCameraDrag = false;
        yield return 3;
        Check((float)typeof(Field).GetField("camYaw", Private)!.GetValue(Field.Active)! == 0f, "the camera stays turned with its option off");
        Settings.TouchCameraDrag = true;
        yield return 3;

        // a lost connection lets go of everything and leaves the finger to the notice's Cancel; connected again, all is back
        Finger(0, stick, true);
        Drag(0, stick + new Vector2(0f, -8f * Mm));
        Finger(1, At(TouchButton.Attack), true);
        yield return 3;
        Check(KeyIdDown(attack) && MoveInput.Read().Move != Vector2.Zero, "the stick and the attack are not held before the connection is lost");
        var held = InputBlock.ConnectionHeld;
        InputBlock.ConnectionHeld = static () => true;
        yield return 6;
        Check(!(bool)Get("touchUp") && !KeyIdDown(attack) && !reader.StickHeld, "the connection is lost and the controls, the attack or the stick stay");
        Clear();
        Finger(2, At(TouchButton.Slot1), true);
        yield return 3;
        Finger(2, At(TouchButton.Slot1), false);
        yield return 3;
        Check(Pressed == 0, "a finger where a skill was casts while the connection is lost");
        Call("ShowReconnectNotify", 1, 3);
        yield return 20;
        // a finger the system takes away (a call, a system gesture) or one down when the focus goes lets go and clicks nothing
        foreach (bool own in new[] { true, false })
        {
            // the finger is the controls' own mouse while another one is still down, else the engine's
            foreach (var at in NoticeButtons().ToArray())
            {
                if (!own) { Put("touchMouseOff", false); Input.EmulateMouseFromTouch = true; }
                Check((bool)Get("touchMouseOff") == own, $"the notice's finger is not {(own ? "the controls'" : "the engine's")} mouse");
                Finger(2, at, true);
                yield return 6;
                Finger(2, at, false, lost: true);
                yield return 8;
            }
            Check(Get("reconnectNotify") != null, $"a lost finger clicked the reconnect notice's Cancel ({(own ? "own" : "engine")} mouse)");
        }
        foreach (var at in NoticeButtons().ToArray())
        {
            Put("touchMouseOff", true);
            Input.EmulateMouseFromTouch = false;
            Put("touchDown", 1u << 3);      // another finger is down, so the controls stay the mouse
            Finger(2, at, true);
            yield return 6;
            Check((int)Get("touchUiFinger") == 2, "the notice's finger is not the controls' mouse");
            Check(Input.IsMouseButtonPressed(MouseButton.Left), "the notice's finger does not press");
            Call("ForgetTouchFingers", GetViewport());
            yield return 8;
            Finger(2, at, false);
            yield return 2;
        }
        Check(Get("reconnectNotify") != null, "a finger down when the focus went clicked the reconnect notice's Cancel");
        Check(!Input.IsMouseButtonPressed(MouseButton.Left), "a lost finger leaves the mouse button down");
        foreach (var at in NoticeButtons())
        {
            Finger(2, at, true);
            yield return 6;
            Finger(2, at, false);
            yield return 8;
            if (Get("reconnectNotify") == null) break;
        }
        Check(Get("reconnectNotify") == null, "a finger on the reconnect notice's Cancel does nothing");
        InputBlock.ConnectionHeld = held;
        Finger(0, stick, false);
        Finger(1, At(TouchButton.Attack), false);
        yield return 20;
        Check((bool)Get("touchUp") && !KeyIdDown(attack) && !reader.StickHeld, "connected again, the controls are not back or hold something");

        // a key hides them, a finger brings them back
        KeyPress(Key.F13, true);
        KeyPress(Key.F13, false);
        yield return 3;
        Check(!(bool)Get("touchUp"), "a key press does not hide the controls");
        Finger(0, free, true);
        yield return 1;
        Finger(0, free, false);
        yield return 6;
        Check((bool)Get("touchUp"), "a finger does not bring the controls back");

        long idle = Measure(2000);
        GD.Print($"touch controls: idle, 2000 ticks allocate {idle} B");
        Check(idle == 0, $"idle, 2000 ticks allocate {idle} B");
        if (idle != 0) foreach (string part in new[] { "RefreshSlotWorld", "RefreshTouchButtons", "TouchAllowed", "TouchEnemies", "SyncTouchView" }) GD.Print($"touch controls: {part} {MeasurePart(part)} B in 1000");

        Settings.TouchMode = TouchOptions.Mode.Off;
        yield return 6;
        Check(Get("touchView") == null && !(bool)Get("touchUp"), "off, the controls stay");
        Check(!BarHidden(bar), "off, the original slots stay hidden");
        Check(Input.EmulateMouseFromTouch, "off, the engine's mouse from touch stays off");
    }

    /// <summary>The middle of each of the reconnect notice's buttons, the smallest first.</summary>
    List<Vector2> NoticeButtons()
    {
        var found = new List<(Vector2 At, double Area)>();
        if (Get("reconnectNotify") is not MovieDialog { View: { } view } notice) return new();
        var xf = view.GetGlobalTransformWithCanvas();
        void Walk(AsDisplayObject o)
        {
            if (o == null || !o.IsVisible) return;
            if (o is AsInteractiveObject)
            {
                var b = o.GetBounds(null);
                var at = xf * new Vector2((float)(b.X + b.W / 2), (float)(b.Y + b.H / 2));
                if (b.W >= 6 && b.H >= 6 && view.HitsShapesAt(at)) found.Add((at, b.W * b.H));
            }
            if (o is AsContainer c) foreach (var child in c.Children) Walk(child);
        }
        Walk(notice.Host.Entity as AsDisplayObject);
        return found.OrderBy(f => f.Area).Select(f => f.At).ToList();
    }

    void FillSp() { model.Player.SpCur = model.Player.SpMax; model.Player.EpCur = model.Player.EpMax; }

    void Done()
    {
        SetProcess(false);
        Settings.TouchMode = TouchOptions.Mode.Auto;
        GD.Print(fails.Count == 0 ? "touch controls: PASS" : $"touch controls: FAIL ({fails.Count})");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}

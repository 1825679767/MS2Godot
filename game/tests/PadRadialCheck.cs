using System.Collections.Generic;
using System.Reflection;
using Godot;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2Godot.Movement;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Check (res://tests/pad_radial.tscn, game data) of the pad radial menu (port extension, HudScene.PadRadial) in the offline
/// field through Godot's joypad input on pad 0, with the pad option on, over DefaultXboxKey.xml:
/// - the default tables bind the left stick press only to the cursor mode's left click, which leaves it to the menu;
/// - the held press opens it (the quick slots past the pad's first bar, then the own emotes; the offline field has no bag), the open
///   menu takes the right stick, the d-pad sides and the press from the gated reads (the camera rests), the right stick picks the
///   sector it leans into and the d-pad right turns the page;
/// - the cancel button closes it without a use; a let-go press closes it; a teleport closes it (a long hitch while running does
///   not); the option off and a player's own binding of the press keep it shut;
/// - its frame costs: the closed menu's tick (no press) and the open, still menu's tick allocate 0 B (the view redraws only on a
///   change).
/// With <c>--shot-dir DIR</c> on a display (not headless) it saves the open menu at each group's first page as
/// pad-radial-&lt;w&gt;x&lt;h&gt;-&lt;group&gt;.png. <c>--size WxH</c> sizes the window (with the options file's
/// resolution set to the same size). Needs <c>--options-file</c> after "--" (a lane-local GameOption.xml).
/// Quits 0 when all hold, 1 on a failure, 2 without --options-file.
/// </summary>
public partial class PadRadialCheck : Node
{
    public override void _Ready()
    {
        bool optionsFile = false;
        var size = new Vector2I(1280, 720);
        string shots = null;
        var args = OS.GetCmdlineUserArgs();
        for (int i = 0; i + 1 < args.Length; i++)
        {
            if (args[i] == "--options-file") optionsFile = true;
            if (args[i] == "--shot-dir") shots = args[i + 1];
            if (args[i] == "--size" && args[i + 1].Split('x') is { Length: 2 } wh && int.TryParse(wh[0], out int w) && int.TryParse(wh[1], out int h))
                size = new Vector2I(w, h);
        }
        if (!optionsFile)
        {
            GD.Print("pad radial: FAIL no --options-file after \"--\": the check would write the shared user option files");
            GetTree().Quit(2);
            return;
        }
        GetTree().Root.Size = size;
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new PadRadialDriver { ShotDir = shots });
        GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
    }
}

public partial class PadRadialDriver : Node
{
    const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;
    const BindingFlags PrivateStatic = BindingFlags.NonPublic | BindingFlags.Static;
    public string ShotDir;
    readonly List<string> fails = new();
    HudScene hud;
    PadRadial radial;
    KeyTable keys;
    int ticks, step, wait, shotGroup = -1;
    bool prevUse, prevOption;
    KeyBinding lsRow;
    int seeded;

    void Check(bool ok, string what) { if (!ok) fails.Add(what); }

    static void Axis(JoyAxis a, float v) =>
        Input.ParseInputEvent(new InputEventJoypadMotion { Device = 0, Axis = a, AxisValue = v });

    static void Button(JoyButton b, bool down) =>
        Input.ParseInputEvent(new InputEventJoypadButton { Device = 0, ButtonIndex = b, Pressed = down, Pressure = down ? 1f : 0f });

    bool Headless => DisplayServer.GetName() == "headless";

    void Shot()
    {
        if (ShotDir == null || Headless || radial.PageGroup < 0) return;
        var size = GetTree().Root.Size;
        string[] names = { "quickslots", "emotes", "calls" };
        var img = GetViewport().GetTexture().GetImage();
        string path = $"{ShotDir}/pad-radial-{size.X}x{size.Y}-{names[radial.PageGroup]}.png";
        img.SavePng(path);
        GD.Print($"pad radial: shot {path}");
    }

    /// <summary>Bytes allocated by <paramref name="n"/> ticks of the menu over the shared pad as it stands, and their mean ms.</summary>
    (long Bytes, double Ms) Measure(int n)
    {
        var tick = (System.Action<PadInput, double>)System.Delegate.CreateDelegate(typeof(System.Action<PadInput, double>), hud,
            typeof(HudScene).GetMethod("TickPadRadial", Private)!);
        var pad = PadInput.Shared;
        const double frame = 1.0 / 60.0;
        tick(pad, frame);
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();   // a timestamp, not a Stopwatch object: the measure allocates nothing
        long before = System.GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < n; i++) tick(pad, frame);
        long bytes = System.GC.GetAllocatedBytesForCurrentThread() - before;
        return (bytes, System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds / n);
    }

    public override void _Process(double delta)
    {
        if (hud == null)
        {
            if (GetTree().CurrentScene is HudScene h && h.IsInsideTree() && Field.LoadComplete) { hud = h; wait = 30; }
            else if (++ticks > 1200) { Check(false, "timed out waiting for HudScene"); Done(); }
            return;
        }
        if (wait > 0) { wait--; return; }
        wait = 3;   // the buffered input reaches Input's state in the next frame; the HUD's frame reads it after
        switch (step++)
        {
            case 0:
            {
                prevUse = GameOptions.GamePad.Use;
                prevOption = Settings.PadRadial;
                MoveInput.GamePad = false;
                GameOptions.GamePad.Use = true;
                Settings.PadRadial = true;
                var model = (UiModel)typeof(HudScene).GetField("hudModel", Private)!.GetValue(hud);
                keys = model.Keys;
                typeof(HudScene).GetMethod("EnterScenePad", Private)?.Invoke(hud, null);
                radial = (PadRadial)typeof(HudScene).GetField("padRadial", Private)!.GetValue(hud);
                long lsAction = keys.GetKeyAction(PadRadial.Button);
                GD.Print($"pad radial: left stick press bound to 0x{lsAction:x}");
                Check(lsAction == PadInput.LeftClickSetting, $"the default pad table binds the left stick press to 0x{lsAction:x}, not the cursor mode's left click");
                Check(PadRadial.ButtonFree(lsAction), "the default binding keeps the press from the menu");
                // the offline field has no emote list from a server: give it the first social emotes
                var emotes = (EmotionList)typeof(HudScene).GetField("offlineEmotions", PrivateStatic)!.GetValue(null);
                var list = new List<EmoteEntry>();
                for (int i = 0; i < 12; i++) list.Add(new EmoteEntry(90200001 + i, 1, true, 0, 0, i == 2));
                emotes.Apply(new EmoteMessage.List(list), 0);
                // and no quick slots: put potions on the first four slots past the pad's first bar
                var info = typeof(HudScene).GetField("playerInfo", Private)!.GetValue(hud);
                var fields = (QuickSlotEntry[])info?.GetType().GetField("slotFields", Private)!.GetValue(info);
                int[] potions = System.Array.FindAll(new[] { 20000028, 20000022, 20000027, 20000982, 20000692, 20000001, 20000002 },
                    id => model.Tables.Items.Get(id) != null);
                Check(potions.Length >= 3, $"only {potions.Length} of the seed potions are in the item table");
                var page = model.ServerKeys;   // the new character's table: the shown slots read its page until a bag is built
                var onPad = new List<int>();
                for (int i = 0; i < 22; i++) if (PadSlotBound(i)) onPad.Add(i);
                GD.Print($"pad radial: quick slots 0..21 a plain pad button reaches: {string.Join(",", onPad)}");
                var chordRows = new List<int>();
                keys.GetBoundPadKeys(chordRows);
                var map = new System.Text.StringBuilder();
                foreach (int k in chordRows)
                {
                    long a = keys.GetKeyAction(k) - KeyTable.FirstQuickSlotAction;
                    if (a >= 0 && a < KeyTable.QuickSlotActionCount) map.Append($" {k:x}:{a}");
                    else if (KeyTable.IsPrefixOnlyAction(keys.GetKeyAction(k))) map.Append($" {k:x}=mod{keys.GetKeyAction(k) - 0xc3500}");
                }
                GD.Print($"pad radial: pad key -> quick slot:{map}");
                int firstModifierSlots = 0;
                foreach (int k in chordRows)
                {
                    long slot = keys.GetKeyAction(k) - KeyTable.FirstQuickSlotAction;
                    if (slot < 0 || slot >= KeyTable.QuickSlotActionCount || PadRadial.OnPlainButton(k)) continue;
                    if (keys.GetKeyAction(0x91 + ((k >> 8) & 0xff)) != 0xc3501) continue;
                    Check(slot < PadRadial.FirstBarSlots, $"the first modifier's chord {k:x} reaches slot {slot}, past the first bar");
                    firstModifierSlots++;
                }
                Check(firstModifierSlots == PadRadial.FirstBarSlots, $"the first modifier reaches {firstModifierSlots} slots, want the first bar's {PadRadial.FirstBarSlots}");
                // one potion on the first bar (slot 0: left out), the rest past it on slots no plain button reaches
                var first = new QuickSlotEntry(0, potions[^1], 0);
                page?.SetEntry(page.CurrentPage, 0, first);
                if (fields != null) fields[0] = first;
                seeded = 0;
                for (int i = PadRadial.FirstBarSlots; i < 22 && seeded < potions.Length - 1; i++)
                {
                    if (onPad.Contains(i)) continue;
                    var e = new QuickSlotEntry(0, potions[seeded++], 0);
                    page?.SetEntry(page.CurrentPage, i, e);
                    if (fields != null) fields[i] = e;
                }
                if (hud.InventoryOpen) typeof(HudScene).GetMethod("ToggleInventory", Private)!.Invoke(hud, null);
                var idle = Measure(2000);
                GD.Print($"pad radial: closed tick {idle.Bytes} B over 2000, {idle.Ms * 1000:0.000} us each");
                Check(idle.Bytes == 0, $"the closed menu's tick allocated {idle.Bytes} B over 2000 ticks");
                Button(JoyButton.LeftStick, true);
                break;
            }
            case 1:
            {
                Check(radial.IsOpen, "the held left stick press opened no menu");
                Check(PadInput.Shared.RadialOpen, "the open menu does not gate the pad reads");
                int[] perGroup = new int[PadRadial.GroupCount];
                int pages = radial.PageCount, page = radial.Page;
                if (radial.IsOpen)
                {
                    for (int p = 0; p < pages; p++)
                    {
                        while (radial.Page != p) radial.TurnPage(1);
                        perGroup[radial.PageGroup] += radial.PageEntryCount;
                        for (int i = 0; i < radial.PageEntryCount; i++)
                            if (radial.PageEntry(i) is { Kind: PadRadialKind.QuickSlot } q)
                            {
                                Check(q.Id >= PadRadial.FirstBarSlots, $"first bar slot {q.Id} is listed");
                                GD.Print($"pad radial: slot {q.Id} '{q.Label}' icon '{q.IconPath}'");
                            }
                    }
                    while (radial.Page != page) radial.TurnPage(1);
                }
                GD.Print($"pad radial: open, {pages} pages, quick slots {perGroup[0]}, emotes {perGroup[1]}, calls {perGroup[2]}, first group {radial.PageGroup}");
                Check(perGroup[1] > 0, "the emote group is empty with 12 social emotes learned");
                Check(perGroup[0] == seeded, $"the quick slot group lists {perGroup[0]} slots, want the {seeded} filled slots past the first bar");
                var view = (Node2D)typeof(HudScene).GetField("padRadialView", Private)!.GetValue(hud);
                Check(view is { Visible: true }, "the menu's view is not shown");
                Axis(JoyAxis.RightX, 1f);
                break;
            }
            case 2:
            {
                int want = PadRadial.SectorOf(1f, 0f, radial.PageEntryCount, PadRadial.PickRadius);
                Check(radial.Selected == want, $"the right stick to the right picked sector {radial.Selected}, want {want}");
                Check(!PadInput.Shared.IsKeyDownGated(PadInput.RightStickRight), "the camera still reads the right stick under the menu");
                Check(!KeyIdDown(GamePadKeys.DpadRight), "the d-pad right reads down for its own key under the menu");
                var open = Measure(2000);
                GD.Print($"pad radial: open still tick {open.Bytes} B over 2000, {open.Ms * 1000:0.000} us each");
                Check(open.Bytes == 0, $"the open, still menu's tick allocated {open.Bytes} B over 2000 ticks");
                shotGroup = radial.PageGroup;
                Shot();
                Axis(JoyAxis.RightX, 0f);   // the stick back at the centre keeps the pick; the turned page drops it
                Button(JoyButton.DpadRight, true);
                break;
            }
            case 3:
            {
                Button(JoyButton.DpadRight, false);
                Check(radial.PageCount <= 1 || radial.Selected == -1, "the turned page kept the pick");
                if (radial.PageGroup != shotGroup) { shotGroup = radial.PageGroup; Shot(); }
                // the rest of the groups' first pages for the shots
                for (int guard = 0; guard < radial.PageCount && radial.PageInGroup().Index != 0; guard++) radial.TurnPage(1);
                break;
            }
            case 4:
                if (radial.PageGroup != shotGroup && radial.PageInGroup().Index == 0) Shot();
                Button(JoyButton.B, true);   // the cancel row (DefaultXboxKey: the right face button)
                break;
            case 5:
                Button(JoyButton.B, false);
                Check(!radial.IsOpen, "the cancel button left the menu open");
                Check(!PadInput.Shared.RadialOpen, "the cancelled menu still gates the pad reads");
                Button(JoyButton.LeftStick, false);
                break;
            case 6:
                Button(JoyButton.LeftStick, true);
                break;
            case 7:
            {
                Check(radial.IsOpen, "the second press opened no menu");
                if (GetTree().GetFirstNodeInGroup(Player.Group) is Player me)
                {
                    // a long hitch while running (a 1 s frame, 1500 units) is no teleport; the same move in a 60 fps frame is
                    var changed = typeof(HudScene).GetMethod("PadRadialContextChanged", Private)!;
                    me.GlobalPosition += new Vector3(1500f, 0f, 0f);
                    Check(!(bool)changed.Invoke(hud, new object[] { 1.0 })!, "a 1500 unit move over a 1 s frame read as a teleport");
                    me.GlobalPosition += new Vector3(1500f, 0f, 0f);
                    Check((bool)changed.Invoke(hud, new object[] { 1.0 / 60.0 })!, "a 1500 unit move in a 60 fps frame read as no teleport");
                    me.GlobalPosition += new Vector3(2000f, 0f, 0f);
                }
                break;
            }
            case 8:
                Check(!radial.IsOpen, "a teleport left the menu open");
                Button(JoyButton.LeftStick, false);
                break;
            case 9:
                Settings.PadRadial = false;
                Button(JoyButton.LeftStick, true);
                break;
            case 10:
                Check(!radial.IsOpen, "the menu opened with its option off");
                Button(JoyButton.LeftStick, false);
                Settings.PadRadial = true;
                break;
            case 11:
            {
                keys.TryGetBinding(PadRadial.Button, out lsRow);
                Check(keys.SetBinding(PadRadial.Button, lsRow.Type, KeyTable.FirstQuickSlotAction, 0, lsRow.Priority), "the left stick press took no quick slot");
                Button(JoyButton.LeftStick, true);
                break;
            }
            case 12:
                Check(!radial.IsOpen, "the menu opened over the player's own binding of the press");
                Button(JoyButton.LeftStick, false);
                keys.SetBinding(PadRadial.Button, lsRow.Type, lsRow.Code, lsRow.Slot, lsRow.Priority);
                break;
            case 13:
                Button(JoyButton.LeftStick, true);
                break;
            case 14:
                Check(radial.IsOpen, "the press opened no menu after its default row came back");
                Button(JoyButton.LeftStick, false);
                break;
            case 15:
                Check(!radial.IsOpen && !PadInput.Shared.RadialOpen, "the let-go press left the menu open");
                Done();
                break;
        }
    }

    bool PadSlotBound(int slot)
    {
        var bound = new List<int>();
        keys.GetBoundPadKeys(bound);
        foreach (int k in bound) if (PadRadial.OnPlainButton(k) && keys.GetKeyAction(k) == KeyTable.FirstQuickSlotAction + slot) return true;
        return false;
    }

    static bool KeyIdDown(int id) => (bool)typeof(HudScene).GetMethod("KeyIdDown", PrivateStatic)!.Invoke(null, new object[] { id })!;

    void Done()
    {
        GameOptions.GamePad.Use = prevUse;
        Settings.PadRadial = prevOption;
        foreach (var f in fails) GD.PrintErr("pad radial: " + f);
        GD.Print(fails.Count == 0 ? "pad radial: PASS" : $"pad radial: FAIL ({fails.Count})");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}

using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Godot;
using Ms2.Ui;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/quick_slot_tween.tscn) of the quick slot icon tween on a key press, through the HUD's own key
/// routes. MyPC::vfunc_104 (mypc.cpp:1671-1681) calls UIMainPlayerInfo::FUN_1419f1c80 (uimainplayerinfo.cpp:1093-1104) before
/// its skill pick: each quick slot the key just pressed is bound to (CKeyTable::IsActionKeyPressed, keytable.cpp:1079) starts
/// BaseSlot.startIconTween, the icon shrinking to 0.8 and growing back. On the offline HUD, for quick slot 0's key:
/// <list type="bullet">
/// <item>the key as a keyboard event (CastKeys, then CastKey): the icon shrinks and grows back;</item>
/// <item>the key as a dialog's short key (it casts nothing, mypc.cpp:1799): the icon still shrinks;</item>
/// <item>a pad key bound to a quick slot (PadKeyPressed, then CastKey), and the same pad key as a short key: the icon shrinks;</item>
/// <item>the pc's state flags alone hold the own keys (a message box's key layer 0x20): the icon still shrinks
/// (StateIdle::vfunc_8 runs State::vfunc_8 before its vfunc_63 check, stateidle.cpp:224);</item>
/// <item>a focused text field (FUN_14116d7a0(0xf), skillslot.cpp:902): no shrink;</item>
/// <item>the pc grabbed (StateGrabTarget::vfunc_8 is empty, statedatagrabtarget.cpp:147): no shrink.</item>
/// </list>
/// The slots are left empty: the client tweens an empty slot too, and no cast changes the pc's state between the steps.
/// Quits with 0 when all hold, else 1.
/// </summary>
public partial class QuickSlotTweenCheck : Node
{
    public override void _Ready()
    {
        GetTree().Root.Size = new Vector2I(1280, 720);   // a headless window is 64x64
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new QuickSlotTweenDriver());
        GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
    }
}

/// <summary>The check's driver, at the tree root so it outlives the scene change to the HUD.</summary>
public partial class QuickSlotTweenDriver : Node
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    const int Grabber = 9001;
    readonly ulong startMs = Time.GetTicksMsec();
    HudScene hud;
    KeyTable keys;
    int wait, failures;
    bool started;

    static object Get(object o, string name) => o?.GetType().GetField(name, Private)?.GetValue(o);
    void Fail(string what) { failures++; GD.Print("quick slot tween: FAIL " + what); }

    void Finish(string what)
    {
        GD.Print("quick slot tween: " + (failures == 0 ? "OK " : "FAIL ") + what);
        GetTree().Quit(failures == 0 ? 0 : 1);
        SetProcess(false);
    }

    async Task Frames(int n) { for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }

    async Task<bool> Until(System.Func<bool> cond, int frames)
    {
        for (int i = 0; i < frames && !cond(); i++) await Frames(1);
        return cond();
    }

    static Key? GodotKeyOf(int dik) =>
        typeof(HudScene).GetMethod("GodotKeyOfId", BindingFlags.Static | BindingFlags.NonPublic)?.Invoke(null, new object[] { dik }) as Key?;

    double Scale(int slot) => hud.QuickSlotIconScaleScripted(slot);

    bool PadKeyPressed(int id) => typeof(HudScene).GetMethod("PadKeyPressed", Private)?.Invoke(hud, new object[] { id }) is true;

    /// <summary>Runs <paramref name="press"/> with the slot's icon at rest and gives the smallest icon scale over the next frames
    /// (the shrink is 100 ms, then the grow back), once the icon is back at rest; NaN without the slot.</summary>
    async Task<double> PressAndWatch(int slot, System.Func<Task> press)
    {
        if (double.IsNaN(Scale(slot))) return double.NaN;
        await Until(() => Scale(slot) >= 0.999, 120);
        await press();
        double min = Scale(slot);
        for (int i = 0; i < 90; i++) { await Frames(1); min = System.Math.Min(min, Scale(slot)); }
        await Until(() => Scale(slot) >= 0.999, 120);
        return min;
    }

    async Task Tap(Key key)
    {
        Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = true });
        await Frames(1);
        Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = false });
    }

    /// <summary>One step: the press's smallest icon scale shrinks below 0.95 and the icon grows back (<paramref name="shrinks"/>),
    /// or stays at rest.</summary>
    async Task Step(string what, int slot, bool shrinks, System.Func<Task> press)
    {
        double min = await PressAndWatch(slot, press);
        double end = Scale(slot);
        GD.Print($"quick slot tween: {what}: slot {slot} icon scale 1.00 -> min {min:0.00} -> {end:0.00}");
        if (double.IsNaN(min)) Fail($"{what}: quick slot {slot} has no icon");
        else if (shrinks && min >= 0.95) Fail($"{what}: the icon of quick slot {slot} did not shrink (min {min:0.00})");
        else if (!shrinks && min < 0.95) Fail($"{what}: the icon of quick slot {slot} shrank (min {min:0.00})");
        else if (end < 0.999) Fail($"{what}: the icon of quick slot {slot} did not grow back ({end:0.00})");
    }

    /// <summary>A key on the bar: a keyboard key bound to quick slot action <paramref name="slot"/> that is no short key.</summary>
    int KeyboardKeyOfSlot(int slot) =>
        keys.KeysOfAction(KeyTable.FirstQuickSlotAction + slot).FirstOrDefault(d => d < KeyboardKeys.Count && GodotKeyOf(d) != null && !keys.IsShortKey(d));

    async Task Run()
    {
        keys = (Get(hud, "hudModel") as UiModel)?.Keys;
        if (keys == null) { Fail("the HUD has no key table"); Finish("no keys"); return; }
        var pc = GetTree().GetFirstNodeInGroup(Player.Group) as Player;
        if (pc == null) { Fail("the field has no own pc"); Finish("no pc"); return; }
        hud.CloseAllDialogsScripted();
        await Frames(10);
        const int slot = 0;
        int dik = KeyboardKeyOfSlot(slot);
        if (dik == 0 || GodotKeyOf(dik) is not { } key) { Fail($"quick slot {slot} has no keyboard key"); Finish("no key"); return; }
        GD.Print($"quick slot tween: quick slot {slot}: key 0x{dik:x} ({key})");

        // 1. the keyboard key (CastKeys, then CastKey's tween)
        await Step("key", slot, true, () => Tap(key));

        // 2. the same key as a dialog's short key (CastKeys' short key branch)
        keys.AddShortKey(dik);
        if (!keys.IsShortKey(dik)) Fail("short key: the key table refused the short key");
        await Step("short key", slot, true, () => Tap(key));
        keys.RemoveShortKey(dik);

        // 3. a pad key bound to a quick slot (PadKeyPressed, then CastKey's tween), then as a short key (the pad's short key line)
        keys.BackupKeys();
        keys.LoadDefaultPadKeysIfUnset(1);
        int padSlot = -1, pad = 0;
        for (int i = 0; i < Ms2.Ui.Hud.MainPlayerInfoController.SlotCount && pad == 0; i++)
        {
            pad = keys.KeysOfAction(KeyTable.FirstQuickSlotAction + i).FirstOrDefault(d => d >= KeyboardKeys.Count && !keys.IsShortKey(d));
            if (pad != 0) padSlot = i;
        }
        if (pad == 0) Fail("pad: the default pad keys bind no quick slot");
        else
        {
            GD.Print($"quick slot tween: pad key 0x{pad:x} on quick slot {padSlot}");
            await Step("pad key", padSlot, true, () => { PadKeyPressed(pad); return Frames(1); });
            keys.AddShortKey(pad);
            await Step("pad short key", padSlot, true, () => { PadKeyPressed(pad); return Frames(1); });
            keys.RemoveShortKey(pad);
        }
        keys.RestoreKeysFromBackup();

        // 4. the pc's state flags alone hold the own keys (a message box's key layer): no cast, but the tween
        pc.AddStateFlags(KeyInputLayers.MoveStateFlag);
        if (!InputBlock.OwnKeysBlocked) Fail("state flags: the move layer flag does not hold the own keys");
        await Step("state flags", slot, true, () => Tap(key));
        pc.RemoveStateFlags(KeyInputLayers.MoveStateFlag);

        // 5. a focused text field holds the tween (FUN_14116d7a0(0xf))
        var focused = InputBlock.TextFieldFocused;
        InputBlock.TextFieldFocused = () => true;
        await Step("text field focused", slot, false, () => Tap(key));
        InputBlock.TextFieldFocused = focused;

        // 6. the pc grabbed: StateGrabTarget polls nothing
        // (a grabber the lookup finds alive; without one StateGrabTarget::vfunc_3 drops the pc into StateFall)
        var lookup = pc.GrabLookup;
        pc.GrabLookup = (id, node) => id == Grabber ? new Ms2.Net.Replay.HoldTarget { Kind = Ms2.Net.Replay.HoldKind.Npc } : default;
        pc.GrabOn(Grabber, "");
        await Step("grabbed", slot, false, () => Tap(key));
        if (pc.State != Player.MoveState.Grab) Fail($"grab: the pc is in {pc.State} after the press, not grabbed");
        pc.GrabRelease(Grabber);
        pc.GrabLookup = lookup;

        // 7. the key again after all: the tween is back
        await Step("key after", slot, true, () => Tap(key));
        Finish("the quick slot icon tweens on the keyboard, short and pad keys and under state flags, not with a focused text field or grabbed");
    }

    public override void _Process(double delta)
    {
        if (Time.GetTicksMsec() - startMs > 300_000) { Fail("timed out"); Finish("timed out"); return; }
        if (started || GetTree().CurrentScene is not HudScene h || !Field.LoadComplete) return;
        if (++wait < 40) return;
        hud = h; started = true;
        _ = Run();
    }
}

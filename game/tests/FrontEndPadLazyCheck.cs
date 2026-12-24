using System;
using System.Reflection;
using System.Threading.Tasks;
using Godot;
using Ms2Godot.Movement;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/front_end_pad_lazy.tscn): verifies all lazy <see cref="FrontEndPadLayer"/> paths:
/// <list type="bullet">
/// <item>No <see cref="FrontEndPadLayer"/> is created on <see cref="LauncherScene"/> or <see cref="HudScene"/> while
/// no pad is connected and pad polling is off.</item>
/// <item><see cref="FrontEndPadWatch"/> unhooks on scene exit, re-hooks across front-end -> field -> front-end
/// transitions, and responds to both <see cref="Input.JoyConnectionChanged"/> and
/// <see cref="GameOptions.GamepadEnabledChanged"/>.</item>
/// <item>A same-frame joypad button press+release tap (both from idle and on the same frame after
/// <see cref="FrontEndPadWatch.OnJoyConnection"/> queued <c>CallDeferred(AddChild)</c>) is latched and moves focus
/// on <see cref="LauncherScene"/> rather than being dropped.</item>
/// <item><see cref="HudScene"/> ignores unfocused pad events and lazily creates <see cref="FrontEndPadLayer"/> on
/// connect or focused pad input.</item>
/// <item>Quitting while <see cref="FrontEndPadLayer.Ensure"/>'s <c>CallDeferred(AddChild)</c> is still pending frees
/// the layer synchronously on <c>root.TreeExiting</c> with zero ObjectDB leaks.</item>
/// </list>
/// Quits with 0 on PASS, 1 on FAIL.
/// </summary>
public partial class FrontEndPadLazyCheck : Node
{
    int failures;

    void Check(bool ok, string what)
    {
        if (ok) { GD.Print("front end pad lazy: ok - " + what); return; }
        failures++;
        GD.PrintErr("front end pad lazy: FAIL - " + what);
    }

    public override async void _Ready()
    {
        try { await Run(); }
        catch (Exception ex) { failures++; GD.PrintErr("front end pad lazy: FAIL exception: " + ex); }
        GD.Print($"front end pad lazy: {(failures == 0 ? "ok" : "FAIL")}, {failures} failures");
        GetTree().Quit(failures == 0 ? 0 : 1);
    }

    async Task Frames(int n)
    {
        for (int i = 0; i < n; i++)
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    async Task DropLayer()
    {
        if (FrontEndPadLayer.Instance is { } layer && IsInstanceValid(layer))
        {
            layer.GetParent()?.RemoveChild(layer);
            layer.Free();
        }
        FrontEndPadWatch.Detach();
        await Frames(1);
    }

    async Task<LauncherScene> MountLauncher()
    {
        var launcher = new LauncherScene { Name = "Launcher" };
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, launcher);
        await Frames(2);
        GetTree().CurrentScene = launcher;
        await Frames(2);
        return launcher;
    }

    /// <summary>Where the pad stands on the page: its look draws its own buttons, none of the engine's has the focus.</summary>
    string PageFocus() => (GetTree().CurrentScene as LauncherScene)?.Page.FocusName;

    async Task UnmountLauncher(LauncherScene launcher)
    {
        GetTree().CurrentScene = this;
        launcher.QueueFree();
        await Frames(2);
    }

    async Task Run()
    {
        string tempOptDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"ms2-pad-lazy-{System.Environment.ProcessId}");
        System.IO.Directory.CreateDirectory(tempOptDir);
        string prevOptOverride = GameOptions.FilePathOverride;
        GameOptions.FilePathOverride = System.IO.Path.Combine(tempOptDir, "GameOption.xml");
        // the page starts on Single player with an empty list only: a list another run left is put aside
        string listPath = ProjectSettings.GlobalizePath("user://" + Ms2.Ui.Launch.ServerList.DefaultFileName);
        byte[] prevList = System.IO.File.Exists(listPath) ? System.IO.File.ReadAllBytes(listPath) : null;
        if (prevList != null) System.IO.File.Delete(listPath);
        var root = GetTree().Root;
        bool prevPadUse = GameOptions.GamePad.Use;
        bool prevFocused = MoveInput.WindowFocused;
        GameOptions.GamePad.Use = false;
        MoveInput.WindowFocused = true;
        try
        {
            await DropLayer();
            Check(!PadPoll.Enabled && !PadPoll.HasConnectedPad, "precondition: pad polling off and no real pad connected");

            // 1. Front-end scene exit unhooks FrontEndPadWatch cleanly
            var launcher1 = await MountLauncher();
            Check(FrontEndPadLayer.Instance == null && root.GetNodeOrNull("FrontEndPadLayer") == null,
                "front-end LauncherScene creates no FrontEndPadLayer while no pad is connected and pad polling is off");
            Check(FrontEndPadWatch.IsWatching, "FrontEndPadWatch is hooked while watching LauncherScene");
            await UnmountLauncher(launcher1);
            Check(!FrontEndPadWatch.IsWatching, "FrontEndPadWatch unhooked when LauncherScene left the tree");

            // 2. GameOptions.GamepadEnabledChanged lazily creates FrontEndPadLayer on front-end scene and unhooks watch
            var launcher2 = await MountLauncher();
            Check(FrontEndPadWatch.IsWatching, "FrontEndPadWatch re-hooked on new LauncherScene");
            GameOptions.SetGamepadEnabled(GameOptions.GamePad, true, false);
            await Frames(2);
            Check(FrontEndPadLayer.Instance != null && FrontEndPadLayer.InTree && root.GetNodeOrNull("FrontEndPadLayer") != null,
                "GameOptions.GamepadEnabledChanged(true) lazily creates FrontEndPadLayer on front-end scene");
            Check(!FrontEndPadWatch.IsWatching, "FrontEndPadWatch unhooked after GamepadEnabledChanged created layer");
            GameOptions.GamePad.Use = false;
            await DropLayer();

            // 3. Front-end JoyConnectionChanged path + same-frame press+release while CallDeferred is still pending
            FrontEndPadWatch.Attach(launcher2);
            Check(FrontEndPadWatch.IsWatching && FrontEndPadLayer.Instance == null,
                "re-attached FrontEndPadWatch with no layer");
            var beforeFocusA = PageFocus();
            Check(beforeFocusA == "Single", $"initial Launcher focus is Single player ({beforeFocusA})");
            FrontEndPadWatch.OnJoyConnection(0, true);
            Check(FrontEndPadLayer.Instance != null && !FrontEndPadLayer.InTree && !FrontEndPadWatch.IsWatching,
                "JoyConnectionChanged queued Ensure (Instance != null, InTree == false) and unhooked watch");
            // Same-frame press+release dispatched synchronously while CallDeferred(AddChild) is still pending
            Input.ParseInputEvent(new InputEventJoypadButton { Device = 0, ButtonIndex = JoyButton.DpadUp, Pressed = true });
            Input.ParseInputEvent(new InputEventJoypadButton { Device = 0, ButtonIndex = JoyButton.DpadUp, Pressed = false });
            Input.FlushBufferedEvents();
            Check(!FrontEndPadLayer.InTree && FrontEndPadLayer.PadSeenInFrontEnd,
                "synchronous same-frame tap while CallDeferred pending latched PadSeenInFrontEnd before InTree");
            await Frames(3);
            var afterFocusA = PageFocus();
            Check(FrontEndPadLayer.InTree && FrontEndPadLayer.PadSeenInFrontEnd,
                "same-frame press+release after JoyConnectionChanged activated PadSeenInFrontEnd");
            Check(afterFocusA != null && afterFocusA != beforeFocusA,
                $"same-frame press+release while CallDeferred pending moved Launcher focus ({beforeFocusA} -> {afterFocusA})");

            // 3b. Buffered same-frame press+release arriving in FrontEndPadLayer._Input right after CallDeferred(AddChild)
            await DropLayer();
            await UnmountLauncher(launcher2);
            var launcher2b = await MountLauncher();
            var beforeFocusA2 = PageFocus();
            FrontEndPadWatch.OnJoyConnection(0, true);
            Input.ParseInputEvent(new InputEventJoypadButton { Device = 0, ButtonIndex = JoyButton.DpadUp, Pressed = true });
            Input.ParseInputEvent(new InputEventJoypadButton { Device = 0, ButtonIndex = JoyButton.DpadUp, Pressed = false });
            await Frames(3);
            var afterFocusA2 = PageFocus();
            Check(afterFocusA2 != null && afterFocusA2 != beforeFocusA2,
                $"buffered same-frame press+release after JoyConnectionChanged moved Launcher focus ({beforeFocusA2} -> {afterFocusA2})");

            // 4. Same-frame press+release tap directly from idle
            await DropLayer();
            await UnmountLauncher(launcher2b);
            var launcher3 = await MountLauncher();
            var beforeFocusB = PageFocus();
            Check(beforeFocusB == "Single" && FrontEndPadLayer.Instance == null,
                "fresh LauncherScene starts with Single player focused and no FrontEndPadLayer");
            Input.ParseInputEvent(new InputEventJoypadButton { Device = 0, ButtonIndex = JoyButton.DpadUp, Pressed = true });
            Input.ParseInputEvent(new InputEventJoypadButton { Device = 0, ButtonIndex = JoyButton.DpadUp, Pressed = false });
            Input.FlushBufferedEvents();
            Check(FrontEndPadLayer.Instance != null && !FrontEndPadLayer.InTree && FrontEndPadLayer.PadSeenInFrontEnd && !FrontEndPadWatch.IsWatching,
                "same-frame tap from idle queued Ensure, latched PadSeenInFrontEnd before InTree, and unhooked watch");
            await Frames(3);
            var afterFocusB = PageFocus();
            Check(FrontEndPadLayer.InTree && FrontEndPadLayer.PadSeenInFrontEnd,
                "same-frame tap from idle entered tree with PadSeenInFrontEnd set");
            Check(afterFocusB != null && afterFocusB != beforeFocusB,
                $"same-frame tap from idle moved Launcher focus instead of dropping the press ({beforeFocusB} -> {afterFocusB})");

            await DropLayer();
            await UnmountLauncher(launcher3);

            // 5. Field scene (HudScene): no FrontEndPadLayer on load; unfocused input ignored; connect & focused input create it
            var hud = GD.Load<PackedScene>("res://ui/hud.tscn").Instantiate<HudScene>();
            AddChild(hud);
            for (int i = 0; i < 600 && !Field.LoadComplete; i++) await Frames(1);
            await Frames(2);

            Check(Field.LoadComplete, "offline field loaded for HudScene lazy pad check");
            Check(FrontEndPadLayer.Instance == null && !FrontEndPadLayer.InTree && root.GetNodeOrNull("FrontEndPadLayer") == null,
                "HudScene field load creates no FrontEndPadLayer while no pad is connected and pad polling is off");

            MoveInput.WindowFocused = false;
            Input.ParseInputEvent(new InputEventJoypadButton { Device = 0, ButtonIndex = JoyButton.A, Pressed = true });
            await Frames(2);
            Input.ParseInputEvent(new InputEventJoypadButton { Device = 0, ButtonIndex = JoyButton.A, Pressed = false });
            await Frames(1);
            Check(FrontEndPadLayer.Instance == null, "HudScene ignores pad input while app window is unfocused");
            MoveInput.WindowFocused = true;

            var onJoy = typeof(HudScene).GetMethod("OnJoyConnection", BindingFlags.Instance | BindingFlags.NonPublic);
            Check(onJoy != null, "HudScene.OnJoyConnection found");
            onJoy?.Invoke(hud, new object[] { 0L, true });
            await Frames(2);
            Check(FrontEndPadLayer.Instance != null && FrontEndPadLayer.InTree && root.GetNodeOrNull("FrontEndPadLayer") != null,
                "HudScene OnJoyConnection(connected=true) lazily creates FrontEndPadLayer");

            await DropLayer();
            Input.ParseInputEvent(new InputEventJoypadButton { Device = 0, ButtonIndex = JoyButton.A, Pressed = true });
            await Frames(2);
            Input.ParseInputEvent(new InputEventJoypadButton { Device = 0, ButtonIndex = JoyButton.A, Pressed = false });
            await Frames(1);
            Check(FrontEndPadLayer.Instance != null && FrontEndPadLayer.InTree && root.GetNodeOrNull("FrontEndPadLayer") != null,
                "HudScene focused joypad button press lazily creates FrontEndPadLayer");

            await DropLayer();
            hud.QueueFree();
            await Frames(2);

            // 6. Front-end -> field -> front-end transition re-hooks watch cleanly
            var launcher4 = await MountLauncher();
            Check(FrontEndPadLayer.Instance == null && FrontEndPadWatch.IsWatching,
                "front-end -> field -> front-end transition re-hooks FrontEndPadWatch cleanly");
            await UnmountLauncher(launcher4);
            Check(!FrontEndPadWatch.IsWatching, "FrontEndPadWatch unhooked after final LauncherScene exit");

            // 7. Quit while CallDeferred(AddChild) is pending must free synchronously on root.TreeExiting (0 ObjectDB leaks)
            var pending = FrontEndPadLayer.Ensure(this);
            Check(pending != null && !FrontEndPadLayer.InTree,
                "queued FrontEndPadLayer before immediate Quit to exercise root.TreeExiting cleanup");
        }
        finally
        {
            if (prevList != null) System.IO.File.WriteAllBytes(listPath, prevList);
            GameOptions.GamePad.Use = prevPadUse;
            MoveInput.WindowFocused = prevFocused;
            GameOptions.FilePathOverride = prevOptOverride;
        }
    }
}

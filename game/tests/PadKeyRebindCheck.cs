using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Godot;
using Ms2.Formats.Options;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2Godot.Movement;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Scene check (res://tests/pad_key_rebind.tscn, game data, <c>--options-file</c>) of the pad key rebinding on the options dialog's
/// key pages (CGameOptionInputDefault, gameoptioninputdefault.cpp: the third key column, priority 2, with the game pad feature 0xb5),
/// in the HUD with the pad option on, through Godot's joypad input on pad 0:
/// - the first key page shows the pad keys in its third column (the pad file's rows, loaded at the game scene's start);
/// - a focus on the jump row's third key starts the edit, and the d-pad's up button pressed on the pad is the captured key; when
///   another action holds it, the replace question comes and the pad's confirm (or interact) key answers yes and binds it (the HUD's pad poll,
///   OptionPadKeys); the press runs no action of the HUD, only the box takes its keys (PadKeyCaptured);
/// - a keyboard key on the third key is refused with its notice and the slot keeps its pad key (KeyFitsEdit, 0x855);
/// - the save sends the pad row to the server's key table (SendKeysToServer, the next login's key table);
/// - the gamepad key page (12) opens with the feature, also from the Camera tab's "Pad buttons..." entry.
/// <c>--shot DIR</c> saves the pages, <c>--size WxH</c> sizes the window (1280x720 by default). Quits with 0 when all hold, else 1.
/// </summary>
public partial class PadKeyRebindCheck : Node
{
    public override void _Ready()
    {
        var d = new PadKeyRebindDriver();
        bool optionsFile = false;
        var args = OS.GetCmdlineUserArgs();
        for (int i = 0; i + 1 < args.Length; i++)
        {
            switch (args[i])
            {
                case "--options-file": optionsFile = true; break;
                case "--shot": d.ShotDir = args[i + 1]; break;
                case "--size":
                    var p = args[i + 1].Split('x');
                    if (p.Length == 2 && int.TryParse(p[0], out int w) && int.TryParse(p[1], out int h)) d.Size = new Vector2I(w, h);
                    break;
            }
        }
        if (!optionsFile)
        {
            GD.Print("pad key rebind: FAIL no --options-file after \"--\": the check would write the shared user option files");
            GetTree().Quit(2);
            return;
        }
        GetTree().Root.Size = d.Size;
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, d);
        GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
    }
}

/// <summary>Root-attached driver so it outlives the scene change to the HUD.</summary>
public partial class PadKeyRebindDriver : Node
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    const long Jump = 0x493e1;
    const int KeyboardA = 0x1e;   // DIK_A
    public string ShotDir;
    public Vector2I Size = new(1280, 720);
    int failures;
    HudScene hud;

    void Check(bool ok, string what)
    {
        if (!ok) failures++;
        GD.Print("pad key rebind: " + (ok ? "OK " : "FAIL ") + what);
    }

    async Task Frames(int n) { for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
    async Task<bool> Until(System.Func<bool> cond, int maxFrames)
    {
        for (int i = 0; i < maxFrames; i++) { if (cond()) return true; await Frames(1); }
        return cond();
    }

    void Shot(string name)
    {
        if (ShotDir == null) return;
        Directory.CreateDirectory(ShotDir);
        GetViewport().GetTexture().GetImage().SavePng(Path.Combine(ShotDir, $"{name}_{Size.X}x{Size.Y}.png"));
    }

    static void Button(int padKey, bool down)
    {
        var b = (JoyButton)GamePadKeys.ButtonOfKey(padKey);
        Input.ParseInputEvent(new InputEventJoypadButton { Device = 0, ButtonIndex = b, Pressed = down, Pressure = down ? 1f : 0f });
    }

    static int PadKeyOf(KeyTable keys, long action)
    {
        for (int k = GamePadKeys.DpadUp; k <= GamePadKeys.Select; k++)
            if (keys.GetKeyAction(k) == action) return k;
        return 0;
    }

    static bool BoxShown => MessageBoxLayer.Instance is { Shown: true };

    public override async void _Ready()
    {
        bool prevUse = GameOptions.GamePad.Use, prevMovePad = MoveInput.GamePad;
        try { await Run(); }
        catch (System.Exception e) { Check(false, "exception: " + e); }
        finally
        {
            GameOptions.GamePad.Use = prevUse;
            MoveInput.GamePad = prevMovePad;
        }
        GD.Print(failures == 0 ? "pad key rebind: PASS" : $"pad key rebind: FAIL ({failures})");
        GetTree().Quit(failures == 0 ? 0 : 1);
    }

    async Task Run()
    {
        Check(await Until(() => GetTree().CurrentScene is HudScene { } h && h.IsInsideTree() && Field.LoadComplete, 1800), "the HUD loads");
        hud = GetTree().CurrentScene as HudScene;
        if (hud == null) return;
        await Frames(30);
        var model = (UiModel)typeof(HudScene).GetField("hudModel", Private)!.GetValue(hud);
        var keys = model.Keys;
        MoveInput.GamePad = false;
        GameOptions.GamePad.Use = true;
        typeof(HudScene).GetMethod("EnterScenePad", Private)?.Invoke(hud, null);   // the game scene's start with the pad option on
        int old = keys.FindKeyByActionAndPriority(Jump, 2);
        Check(old != 0 && KeyTable.IsGamepadKey(old), $"jump has a pad key ({old:x})");

        Check(hud.OpenKeyOptionsScripted() != 0, "the options dialog opens on its first key page");
        Check(await Until(hud.KeyOptionsReadyScripted, 600), "the key page fills");
        await Frames(30);
        var dialog = (GameOptionDialog)typeof(HudScene).GetField("optionDialog", Private)!.GetValue(hud);
        var page = dialog.Pages.OfType<InputOptionPage>().FirstOrDefault(p => p.Active);
        Check(page != null && keys.GetSettingList(page.Id) is { } list && list.Any(k => keys.FindKeyByActionAndPriority(k.Action, 2) != 0), "the key page shows pad keys in its third column");
        Shot("keys_pad_column");

        // the jump row's third key: the d-pad's up button on the pad
        Check(hud.BeginKeyEditScripted(Jump, 2) && hud.KeyEditingScripted, "a focus on the jump row's third key starts the edit");
        long holder = keys.GetKeyAction(GamePadKeys.DpadUp);
        Button(GamePadKeys.DpadUp, true);
        Check(await Until(() => BoxShown || !hud.KeyEditingScripted, 60), "the pad press is taken");
        await Frames(5);
        var minimap = (Ms2.Ui.Hud.MinimapController)typeof(HudScene).GetField("minimapSide", Private)!.GetValue(hud);
        Check(minimap is not { TabHeld: true }, "the press runs no action of its old binding (the minimap's extended view)");
        if (holder != 0)
        {
            Check(BoxShown, $"the replace question for the d-pad's up button's action ({holder:x})");
            await Frames(20);
            Shot("keys_pad_replace");
            // the question's yes from the pad: the pad key of the confirm action, else of the interact action (the box's
            // Enter, MessageBoxController.ActionKeyName) while the field still reads the pad
            int yes = PadKeyOf(keys, KeyTable.ConfirmAction);
            if (yes == 0) yes = PadKeyOf(keys, KeyTable.InteractAction);
            Check(yes != 0 && yes != GamePadKeys.DpadUp, $"the pad has a key that answers yes ({yes:x})");
            Button(yes, true);
            Check(await Until(() => !BoxShown, 120), "the pad's key answers the question");
            Button(yes, false);
            if (BoxShown) { MessageBoxLayer.Instance.Click(0); await Until(() => !BoxShown, 120); }
        }
        Button(GamePadKeys.DpadUp, false);
        await Frames(20);
        Check(keys.FindKeyByActionAndPriority(Jump, 2) == GamePadKeys.DpadUp, $"jump's pad key is the d-pad's up button ({keys.FindKeyByActionAndPriority(Jump, 2):x})");
        Check(keys.GetKeyAction(old) != Jump, "the old pad key no longer jumps");
        Check(!hud.KeyEditingScripted, "the edit ends");

        // a keyboard key on the third key: the notice, and the slot keeps its pad key
        await Frames(30);
        Check(hud.BeginKeyEditScripted(Jump, 2), "the edit starts again");
        Check(dialog.OnKeyId(KeyboardA) == false && BoxShown, "a keyboard key on the third key brings the notice");
        await Frames(20);
        Shot("keys_pad_refused");
        MessageBoxLayer.Instance.Click(0);
        await Until(() => !BoxShown, 120);
        await Frames(5);
        Check(keys.FindKeyByActionAndPriority(Jump, 2) == GamePadKeys.DpadUp && keys.GetKeyAction(KeyboardA) != Jump,
            "the slot keeps its pad key");

        // the save: the pad row goes to the server's key table
        IReadOnlyList<KeyBinding> sent = null;
        System.Action<IReadOnlyList<KeyBinding>> onSent = b => sent = b;
        keys.KeysSentToServer += onSent;
        dialog.Call("OnSave");
        keys.KeysSentToServer -= onSent;
        Check(sent != null && sent.Any(b => b.Key == GamePadKeys.DpadUp && b.Code == Jump && b.Priority == 2),
            $"the save sends the pad row ({sent?.Count ?? -1} rows)");
        await Frames(20);
        if (BoxShown)
        {
            // with the pad option on and no pad device, the save asks to search for one again: No
            Shot("keys_pad_no_device");
            MessageBoxLayer.Instance.Click(1);
            Check(await Until(() => !BoxShown, 120), "No closes the pad search question");
            await Frames(10);
        }
        Shot("keys_pad_rebound");

        // the gamepad key page: the dialog opened again on its tab (the HUD's open on a tab, OpenGameOption)
        Check(dialog.Page(12) is InputOptionPage, "the gamepad key page is there with the pad feature");
        dialog.OnKey(true);   // Escape closes the dialog
        Check(await Until(() => !hud.KeyOptionsReadyScripted(), 300), "Escape closes the dialog");
        await Frames(10);
        int index = dialog.Pages.ToList().IndexOf(dialog.Page(12)) + 1;
        typeof(HudScene).GetMethod("OpenGameOption", Private)!.Invoke(hud, new object[] { index });
        Check(await Until(() => dialog.Page(12) is { Active: true }, 600), $"the gamepad key page opens (tab {index})");
        await Frames(30);
        Shot("keys_gamepad_page");

        // the Camera tab's Controller section: its "Pad buttons..." entry opens the gamepad key page on its tab
        dialog.OnKey(true);
        Check(await Until(() => !hud.KeyOptionsReadyScripted(), 300), "Escape closes the dialog again");
        await Frames(10);
        var camera = dialog.Page((int)OwnOptionTab.Camera);
        int camIndex = 1;
        while (dialog.GetPageByIndex(camIndex) is { } cp && !ReferenceEquals(cp, camera)) camIndex++;
        typeof(HudScene).GetMethod("OpenGameOption", Private)!.Invoke(hud, new object[] { camIndex });
        Check(await Until(() => camera is { Active: true } && ReferenceEquals(dialog.GetPageByIndex(dialog.Tab), camera), 600), $"the camera page opens (tab {camIndex})");
        Check(dialog.ExtrasOf(OwnOptionTab.Camera)?.Rows.Any(r => r.Kind == OwnRowKind.Button && r.Name == ExperimentalOptionPage.PadKeysControl) == true,
            "the camera page lists the pad buttons entry");
        await Frames(30);
        Shot("camera_pad_buttons");
        Check(dialog.Call("OnOwnAction", ExperimentalOptionPage.PadKeysControl), "the pad buttons entry is taken");
        Check(await Until(() => dialog.Page(12) is { Active: true } pad && ReferenceEquals(dialog.GetPageByIndex(dialog.Tab), pad), 600),
            $"the pad buttons entry opens the gamepad key page (tab {dialog.Tab})");
        await Frames(30);
        Shot("pad_buttons_opened");

        dialog.OnKey(true);
    }
}

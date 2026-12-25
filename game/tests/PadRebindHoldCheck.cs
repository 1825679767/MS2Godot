using System.Collections.Generic;
using System.Reflection;
using Godot;
using Ms2.Formats.Options;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2Godot.Net;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/pad_rebind_hold.tscn, game data, "-- --options-file") of a pad button held through the options
/// dialog's rebind of the attack action, in the HUD's frame loop. The client's key edit (CGameOptionInputDefault,
/// gameoptioninputdefault.cpp) blocks the own pc's key layer 0x4ef3 at the focus in (BeginKeyEdit @0x1412525c0, FUN_141252cf0(0)).
/// A free key binds at once (FUN_141252700, :559-571), starts a 300 ms timer and the layer stays blocked until it runs out
/// (vfunc_13 @0x141251490). A key another action holds asks first (0x84f); its yes (OnMessage @0x141252f20) binds and then always
/// runs FUN_141252460, which sees no edit left (FUN_141252ea0) and releases the layer at once; the dialog's close does the same.
/// The own key reads are a level read with no dialog focus term (Unk_PCMove::IsKeyDown @0x141682f80 over
/// MS2InputService::IsKeyDownGated @0x140d8ac50, gated by FUN_141683ef0's state flag test), so:
/// - from the focus in until 300 ms after a free key's bind the held button reads nothing (the own key gate holds), dialog open;
/// - once the 300 ms ran out, the button still held reads down and its action starts, the dialog still open (as the client);
/// - a replaced key's yes frees the layer at once, and so does a close inside a bind's 300 ms.
/// Quits 0 when all hold, else 1.
/// </summary>
public partial class PadRebindHoldCheck : Node
{
    public override void _Ready()
    {
        bool optionsFile = false;
        var args = OS.GetCmdlineUserArgs();
        for (int i = 0; i + 1 < args.Length; i++) if (args[i] == "--options-file") optionsFile = true;
        if (!optionsFile)
        {
            GD.Print("pad rebind hold: FAIL no --options-file after \"--\": the check would write the shared user option files");
            GetTree().Quit(2);
            return;
        }
        GetTree().Root.Size = new Vector2I(1280, 720);
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new PadRebindHoldDriver());
        GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
    }
}

public partial class PadRebindHoldDriver : Node
{
    const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;
    const BindingFlags PrivateStatic = BindingFlags.NonPublic | BindingFlags.Static;
    const int AttackAction = 0x49401;
    readonly List<string> fails = new();
    HudScene hud;
    GameOptionDialog dialog;
    KeyTable keys;
    LiveSession session;
    int ticks, step, wait;
    bool prevUse;
    int padKey;
    ulong boundAt;
    KeyBinding freedX;

    void Check(bool ok, string what) { if (!ok) fails.Add(what); }

    static void Button(JoyButton b, bool down) =>
        Input.ParseInputEvent(new InputEventJoypadButton { Device = 0, ButtonIndex = b, Pressed = down, Pressure = down ? 1f : 0f });

    static bool KeyIdDown(int id) => (bool)typeof(HudScene).GetMethod("KeyIdDown", PrivateStatic)!.Invoke(null, new object[] { id })!;

    // the own key poll's gate (HudScene.PollOwnKey: OwnKeysBlocked reads nothing) over the held pad key
    bool HeldReads => KeyIdDown(padKey) && !InputBlock.OwnKeysBlocked;

    bool OptionOpen => typeof(HudScene).GetProperty("optionMovie", Private)!.GetValue(hud) != null;

    void FocusInAttackPadCell()
    {
        // the pad's key page (feature 0xb5), else the first key page; our entries in the lists before it move its movie tab on
        int tab = dialog.MovieIndexOf(dialog.Page(12) as InputOptionPage ?? dialog.Page(9));
        dialog.Call("OnOpenTab", tab);
        dialog.Call("OnTabInit", tab);
        dialog.Call("onFocusInThirdly", AttackAction.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    // a button another action holds asks first (0x84f, the key as the box's tag): its yes (OnMessage 0) binds it
    void AnswerReplaceYes()
    {
        if (!dialog.IsEditingKey) return;
        var down = (System.Func<int, bool>)typeof(HudScene).GetField("padKeyDown", PrivateStatic)!.GetValue(null)!;
        int key = keys.FindActivePadKey(down);
        Check(InputBlock.OwnKeysBlocked, "the own keys are not blocked while the replace question is up");
        dialog.GetPageByIndex(dialog.Tab)?.OnMessage(key.ToString(System.Globalization.CultureInfo.InvariantCulture), 0);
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
                prevUse = GameOptions.GamePad.Use;
                GameOptions.GamePad.Use = true;
                keys = ((UiModel)typeof(HudScene).GetField("hudModel", Private)!.GetValue(hud)).Keys;
                typeof(HudScene).GetMethod("EnterScenePad", Private)?.Invoke(hud, null);
                session = new LiveSession();
                typeof(LiveSession).GetProperty("Instance")!.SetValue(null, session);
                typeof(HudScene).GetMethod("OpenGameOption", Private)!.Invoke(hud, new object[] { 0 });
                wait = 16;
                break;
            case 1:
                dialog = typeof(HudScene).GetField("optionDialog", Private)!.GetValue(hud) as GameOptionDialog;
                if (dialog == null || !OptionOpen) { Check(false, "the options dialog did not open"); Done(); return; }
                Check(!InputBlock.OwnKeysBlocked, "the own keys are blocked before the key edit");
                // a free button binds without the replace question (FUN_141252700 straight from the capture)
                int free = GamePadKeys.KeyOfButton((int)JoyButton.X, keys.PadLayoutKind());
                if (keys.TryGetBinding(free, out freedX) && freedX.Code != 0) keys.SetBinding(free, 0, 0, 0, freedX.Priority);
                FocusInAttackPadCell();
                Check(dialog.IsEditingKey, "the attack row's pad cell did not start a key edit");
                Check((InputBlock.OwnStateFlags() & KeyInputLayers.MoveStateFlag) != 0, "the key edit did not set the own pc's key layer flag");
                Check(InputBlock.OwnKeysBlocked, "the key edit did not block the own keys");
                Button(JoyButton.X, true);
                break;
            case 2:
                // the held free button was taken by the edit (OptionPadKeys) and bound to the attack row's pad slot
                Check(!dialog.IsEditingKey, "the held free pad button did not bind without a question");
                padKey = keys.FindKeyByActionAndPriority(AttackAction, 2);
                boundAt = Time.GetTicksMsec();
                Check(padKey != 0 && KeyIdDown(padKey), $"the attack row's new pad key {padKey:x} does not read down while held");
                Check(InputBlock.OwnKeysBlocked, "the own keys are not blocked right after a free key's bind (the client waits 300 ms)");
                Check(!HeldReads, "the held pad button reads for the own keys in the frame it was bound (the client waits 300 ms)");
                wait = 1;
                break;
            case 3:
                if (Time.GetTicksMsec() - boundAt < 250)
                    Check(!HeldReads, "the held pad button reads for the own keys before the bind's 300 ms ran out");
                if (Time.GetTicksMsec() - boundAt < 360) { step--; wait = 1; break; }
                Check(OptionOpen, "the options dialog closed by itself");
                Check(!InputBlock.OwnKeysBlocked, "the own keys are still blocked 300 ms after the bind");
                Check(HeldReads, "the button held past the bind's 300 ms does not read down (the client's level read starts its action)");
                Check(session.AttackKeyHeld, "the held pad button bound to attack is not the live state's held attack (the level)");
                Button(JoyButton.X, false);
                break;
            case 4:
                Check(!session.AttackKeyHeld, "the released pad button is still the live state's held attack");
                // a second edit onto a button another action holds: the replace question's yes frees the keys at once
                // Y gets the action X had, so its capture asks the replace question (0x84f)
                if (freedX.Code == 0) { Check(false, "the X button had no action to move onto Y"); Done(); return; }
                keys.SetBinding(GamePadKeys.KeyOfButton((int)JoyButton.Y, keys.PadLayoutKind()), freedX.Type, freedX.Code, freedX.Slot, freedX.Priority);
                FocusInAttackPadCell();
                Check(InputBlock.OwnKeysBlocked, "the second key edit did not block the own keys");
                Button(JoyButton.Y, true);
                break;
            case 5:
                Check(dialog.IsEditingKey, "the held bound button did not ask the replace question");
                AnswerReplaceYes();
                padKey = keys.FindKeyByActionAndPriority(AttackAction, 2);
                Check(!dialog.IsEditingKey && padKey != 0 && KeyIdDown(padKey), "the replaced held pad button did not bind");
                Check(!InputBlock.OwnKeysBlocked, "the replace question's yes left the own keys blocked (the client releases at once)");
                Check(HeldReads, "the button held through the replace question's yes does not read down after it");
                Button(JoyButton.Y, false);
                break;
            case 6:
                // a third edit onto a free button, the dialog closed inside its 300 ms: the close frees the keys at once
                int free3 = GamePadKeys.KeyOfButton((int)JoyButton.X, keys.PadLayoutKind());
                if (keys.TryGetBinding(free3, out var was3) && was3.Code != 0) keys.SetBinding(free3, 0, 0, 0, was3.Priority);
                FocusInAttackPadCell();
                Button(JoyButton.X, true);
                break;
            case 7:
                padKey = keys.FindKeyByActionAndPriority(AttackAction, 2);
                Check(!dialog.IsEditingKey && padKey != 0 && KeyIdDown(padKey), "the third held pad button did not bind");
                Check(!HeldReads, "the third held button reads for the own keys right after its bind");
                dialog.Close();
                Check(!InputBlock.OwnKeysBlocked, "the dialog's close inside the bind's 300 ms left the own keys blocked");
                Check(HeldReads, "the button held through the close does not read down after it (the client's close frees the layer)");
                Button(JoyButton.X, false);
                break;
            case 8:
                Check(!InputBlock.OwnKeysBlocked, "the own keys are blocked after the close");
                Done();
                break;
        }
    }

    void Done()
    {
        if (session != null) { typeof(LiveSession).GetProperty("Instance")!.SetValue(null, null); session.Free(); session = null; }
        GameOptions.GamePad.Use = prevUse;
        foreach (var f in fails) GD.PrintErr("pad rebind hold: " + f);
        GD.Print(fails.Count == 0 ? "pad rebind hold: PASS" : $"pad rebind hold: FAIL ({fails.Count})");
        SetProcess(false);
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}

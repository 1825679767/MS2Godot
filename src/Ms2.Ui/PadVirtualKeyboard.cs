using System;
using Ms2.Avm2.Flash;

namespace Ms2.Ui;

/// <summary>
/// On-screen virtual keyboard controller for gamepad sessions (DisplayServer.VirtualKeyboardShow / VirtualKeyboardHide,
/// e.g. Steam Deck).
/// <para>Original client: IMEManager::HandleFocus (@0x142543f90, sfr_as3_20.cpp:395-450) only switches the Windows IME
/// (and Capabilities.hasVirtualKeyboard is false); the client has no on-screen keyboard trigger.</para>
/// <para>Intentional improvement over original: when any editable text field (AS3 input <see cref="AsTextField"/>,
/// including password fields, or a native text control) gains focus while a gamepad is in use, requests the OS virtual
/// keyboard with the field's text, password/multiline type, max length and selection, and hides it on blur or when the
/// pad stops being used. When the pad is not in use (keyboard/mouse sessions), neither show nor hide is ever called.
/// 0 B/frame in steady state.</para>
/// </summary>
public sealed class PadVirtualKeyboard
{
    public readonly record struct Target(
        object Owner,
        string Text,
        bool Password,
        bool Multiline,
        int MaxLength,
        int SelectionStart,
        int SelectionEnd);

    readonly Action<Target> show;
    readonly Action hide;

    /// <summary>Whether the virtual keyboard is currently requested shown.</summary>
    public bool Shown { get; private set; }

    /// <summary>The focused text field identity for which the keyboard was shown, or null.</summary>
    public object ShownOwner { get; private set; }

    public PadVirtualKeyboard(Action<Target> show, Action hide)
    {
        this.show = show ?? throw new ArgumentNullException(nameof(show));
        this.hide = hide ?? throw new ArgumentNullException(nameof(hide));
    }

    /// <summary>Builds a <see cref="Target"/> snapshot from an AS3 editable <see cref="AsTextField"/>.</summary>
    public static Target ForTextField(AsTextField tf) => new(
        Owner: tf,
        Text: tf.text ?? "",
        Password: tf.displayAsPassword,
        Multiline: tf.multiline,
        MaxLength: tf.maxChars > 0 ? tf.maxChars : -1,
        SelectionStart: tf.SelBegin,
        SelectionEnd: tf.SelEnd);

    /// <summary>
    /// Syncs virtual keyboard visibility for this frame. <paramref name="readTarget"/> is only invoked on a focus-gained
    /// or focus-changed transition while <paramref name="padInUse"/> is true, so steady frames allocate nothing.
    /// </summary>
    public void Sync(bool padInUse, object focusOwner, Func<Target> readTarget)
    {
        if (padInUse && focusOwner != null)
        {
            if (!Shown || !ReferenceEquals(ShownOwner, focusOwner))
            {
                Shown = true;
                ShownOwner = focusOwner;
                show(readTarget());
            }
            return;
        }
        if (Shown)
        {
            Shown = false;
            ShownOwner = null;
            hide();
        }
    }
}

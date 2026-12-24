using System;
using Ms2.Avm2.Flash;

namespace Ms2.Ui;

/// <summary>
/// On-screen virtual keyboard controller for gamepad sessions (DisplayServer.VirtualKeyboardShow / VirtualKeyboardHide on
/// android/web, Steam's floating keyboard on Linux, see <see cref="OskPlatform"/>).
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
        int SelectionEnd,
        bool Numeric = false,
        bool Amount = false,
        bool Url = false);

    readonly Action<Target> show;
    readonly Action hide;
    readonly int hideGrace;
    int blurFrames;

    /// <summary>Whether the virtual keyboard is currently requested shown.</summary>
    public bool Shown { get; private set; }

    /// <summary>The focused text field identity for which the keyboard was shown, or null.</summary>
    public object ShownOwner { get; private set; }

    /// <param name="hideGraceFrames">Frames a blur with the pad still in use waits before hiding: Tab from one field to the
    /// next leaves focus empty for a frame, and Steam's keyboard (<see cref="OskPlatform"/>) would close and reopen on it.
    /// 0 hides on the first blurred frame (the display server's own keyboard).</param>
    public PadVirtualKeyboard(Action<Target> show, Action hide, int hideGraceFrames = 0)
    {
        this.show = show ?? throw new ArgumentNullException(nameof(show));
        this.hide = hide ?? throw new ArgumentNullException(nameof(hide));
        hideGrace = Math.Max(0, hideGraceFrames);
    }

    /// <summary>Builds a <see cref="Target"/> snapshot from an AS3 editable <see cref="AsTextField"/>. Without a selection the
    /// start is the caret and the end -1, as DisplayServer.VirtualKeyboardShow reads them.</summary>
    public static Target ForTextField(AsTextField tf) => new(
        Owner: tf,
        Text: tf.text ?? "",
        Password: tf.displayAsPassword,
        Multiline: tf.multiline,
        MaxLength: tf.maxChars > 0 ? tf.maxChars : -1,
        SelectionStart: tf.SelBegin,
        // Android's keyboard takes any end as a selection, and then sends one delete for a whole replaced word
        SelectionEnd: tf.SelEnd > tf.SelBegin ? tf.SelEnd : -1,
        Numeric: tf.KeyboardDigits || OskPlatform.DigitsOnly(tf.restrict),
        Amount: OskPlatform.AmountOnly(tf.restrict));

    /// <summary>
    /// Syncs virtual keyboard visibility for this frame. <paramref name="readTarget"/> is only invoked on a focus-gained
    /// or focus-changed transition while <paramref name="padInUse"/> is true, so steady frames allocate nothing.
    /// </summary>
    public void Sync(bool padInUse, object focusOwner, Func<Target> readTarget)
    {
        if (padInUse && focusOwner != null)
        {
            blurFrames = 0;
            if (!Shown || !ReferenceEquals(ShownOwner, focusOwner))
            {
                Shown = true;
                followed = null;
                ShownOwner = focusOwner;
                show(readTarget());
            }
            return;
        }
        if (Shown)
        {
            if (padInUse && ++blurFrames <= hideGrace) return;
            blurFrames = 0;
            Shown = false;
            ShownOwner = null;
            hide();
        }
    }

    object followed;
    int followedVersion;

    /// <summary>
    /// Once a frame after <see cref="Sync"/>, for a keyboard that edits a copy of the text: shows it again, with the text as it
    /// is now, when <paramref name="version"/> says the field changed by anything but its keys since it was shown.
    /// </summary>
    public void Follow(object focusOwner, int version, Func<Target> readTarget)
    {
        if (!Shown || !ReferenceEquals(ShownOwner, focusOwner)) return;
        bool same = ReferenceEquals(followed, focusOwner);
        if (same && version == followedVersion) return;
        (followed, followedVersion) = (focusOwner, version);
        if (same) Reopen(focusOwner, readTarget);
    }

    /// <summary>
    /// Shows the keyboard again for the field it is already shown for (one show, no hide; <see cref="Shown"/> and
    /// <see cref="ShownOwner"/> stay). Steam's floating keyboard closes itself (its Enter in single-line mode, its close
    /// button, B while Steam Input owns the pad) without the field losing focus, and <see cref="Sync"/> only shows on a
    /// focus change, so without this the player would have to leave the field and come back to type again. Returns false
    /// (nothing sent) when nothing is shown or <paramref name="focusOwner"/> is another field: <see cref="Sync"/> opens that one.
    /// </summary>
    public bool Reopen(object focusOwner, Func<Target> readTarget)
    {
        if (!Shown || focusOwner == null || !ReferenceEquals(ShownOwner, focusOwner)) return false;
        blurFrames = 0;
        show(readTarget());
        return true;
    }
}

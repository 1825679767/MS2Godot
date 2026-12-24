using Godot;
using Ms2.Formats.Options;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using Ms2.Ui.Touch;

namespace Ms2Godot.Ui;

/// <summary>
/// The phone's chat (option "Compact chat"): one line and a button under the minimap, which open one window with every chat tab and
/// every group chat in it. The controllers are the ones of the chat windows and the group chat windows; only their views differ, so
/// the option can change while playing. The drawing and the mouse belong to the group chat browser's dialog, which is always there;
/// every window keeps a dialog of its own for its typed line and its keys. Places: <see cref="PhoneChatTable"/>.
/// </summary>
public partial class HudScene
{
    PhoneChat phoneChat;                      // null while the chat has windows
    int phoneChatRevision = -1;               // of Settings.TouchRevision when the form was last decided
    Native.NativeWindowArt phoneArt, phoneButtonArt;
    Task<Native.NativeWindowArt> phoneArtStarted, phoneButtonArtStarted;
    bool phoneArtBroken;

    /// <summary>A keyboard's height for tests at a desktop (MS2_TOUCH_KEYBOARD, in window pixels).</summary>
    static readonly float TouchTestKeyboard =
        float.TryParse(TestHooks.Env(Hook.TOUCH_KEYBOARD), System.Globalization.CultureInfo.InvariantCulture, out float h) && h > 0f ? h : 0f;

    /// <summary>The options and the screen ask for the phone's chat. The touch controls hidden by a key do not matter: the chat must
    /// not change its form for a key press.</summary>
    bool WantsPhoneChat()
    {
        if (Settings.OriginalInventory || phoneArtBroken) return false;
        bool touch = TouchOptions.Wanted(Settings.TouchMode, TouchDisplay.Device);
        if (!touch) return false;
        return TouchOptions.CompactChat(Settings.TouchCompactChat, touch, TouchDisplay.Read(GetWindow()).ShortSideMm);
    }

    /// <summary>An item of the bag is linked into the chat's typed line. The phone's bag fills the screen behind that chat, whose
    /// see-through page cannot be read over it: the bag closes first, so the line keeps the keys. Beside a window that takes its items it stays.</summary>
    void LinkFromBag(Item item)
    {
        if (phoneChat != null && phoneBag != null && inventory is { IsClosed: false, ItemsGoTo: 0 }) inventory.Close();
        ChatLog.LinkItem(item);
    }

    /// <summary>The phone's pictures are flattened on a worker while the rest of the display is made.</summary>
    void PreparePhoneChatArt()
    {
        if (assets == null || phoneArt != null || !WantsPhoneChat()) return;
        phoneArtStarted ??= Native.NativeWindowArt.StartPart(assets, Native.ChatCanvas.Movie, Native.PhoneChatCanvas.Ask);
        phoneButtonArtStarted ??= Native.NativeWindowArt.StartPart(assets, Native.PhoneChatCanvas.ButtonMovie, Native.PhoneChatCanvas.AskButton);
    }

    /// <summary>The phone's chat is wanted and its pictures are there.</summary>
    bool PhoneChatReady()
    {
        phoneChatRevision = Settings.TouchRevision;
        if (!WantsPhoneChat()) return false;
        try
        {
            phoneArt ??= Native.NativeWindowArt.Finish(phoneArtStarted, assets, Native.ChatCanvas.Movie, Native.PhoneChatCanvas.Ask);
            phoneButtonArt ??= Native.NativeWindowArt.Finish(phoneButtonArtStarted, assets, Native.PhoneChatCanvas.ButtonMovie, Native.PhoneChatCanvas.AskButton);
        }
        catch (Exception e) { RefusePhoneChatArt(e.Message); }
        phoneArtStarted = phoneButtonArtStarted = null;
        if ((phoneArt?.Pictures.Broken ?? phoneButtonArt?.Pictures.Broken) is { } what) RefusePhoneChatArt(what);
        return !phoneArtBroken;
    }

    void RefusePhoneChatArt(string what)
    {
        GD.PushWarning($"HudScene: the phone's chat cannot be drawn from the player's UI files ({what}); the chat windows are shown");
        phoneArt?.EndReads();
        phoneButtonArt?.EndReads();
        phoneArt = phoneButtonArt = null;
        phoneArtBroken = true;
    }

    PhoneChat NewPhoneChat()
    {
        var chat = new PhoneChat { OutsideBelongs = PhoneChatDialogOpen };
        // the open chat lies over the HUD parts it covers, and its taps are not theirs
        chat.Opened += () =>
        {
            if (chat != phoneChat || groupMessenger is not { } m || !IsInstanceValid(m)) return;
            m.SwapDepthLayer(Ms2.Ui.CommonDepth.Dialog);
            if (touchOpen != TouchOpen.None) SetTouchOpen(TouchOpen.None);      // one of them is open at a time
            if (compactOn) compactPanel.OpenList(false);
        };
        return chat;
    }

    /// <summary>What was opened from the chat and lies beside its window: a tap there does not fold the chat.</summary>
    bool PhoneChatDialogOpen() =>
        (popupMenu != null && !popupMenu.IsClosed) || MessageBoxLayer.Instance?.Shown == true || ChatEmoticonOpen
        || groupInvite is { IsClosed: false } && groupInviteMovie != null;

    /// <summary>The dialog that draws the phone's whole chat, in the place of the group chat browser's bar.</summary>
    MovieDialog NewPhoneChatView(Vector2 window)
    {
        var native = new PhoneChatHost(groupBrowser, phoneChat);
        var m = new MovieDialog(assets, groupBrowser, hudModel, window, native: native);
        m.View.FocusGroup = phoneChat;
        m.View.ShowNative(new Native.PhoneChatCanvas(native, assets, phoneArt, phoneButtonArt, m.View.ResolveImage, what =>
        {
            RefusePhoneChatArt(what);
            if (IsInsideTree()) ShowChat();
        }));
        return m;
    }

    MovieDialog PhonePartView(UiController side, PhoneChatPart part, Vector2 window)
    {
        var m = new MovieDialog(assets, side, hudModel, window, native: part);
        m.View.FocusGroup = phoneChat;
        return m;
    }

    /// <summary>The option, the original windows or the screen changed: between the phone's chat and the windows. The windows of
    /// the chat itself follow in <see cref="ShowChat"/>.</summary>
    bool ChangePhoneChat()
    {
        bool phone = PhoneChatReady();
        if (phone == (phoneChat != null) || groupMessenger == null) return false;
        var before = phoneChat;
        phoneChat = phone ? NewPhoneChat() : null;
        before?.Close();
        for (int i = 0; i < messengers.Count; i++)
        {
            var (movie, side) = messengers[i];
            if (IsInstanceValid(movie)) messengers[i] = (movie.ReplacedBy(() => NewChatView(side)), side);
        }
        if (IsInstanceValid(groupMessenger)) groupMessenger = groupMessenger.ReplacedBy(NewGroupBrowserView);
        for (int i = 0; i < groupWindows.Count; i++)
        {
            var (movie, side) = groupWindows[i];
            if (IsInstanceValid(movie)) groupWindows[i] = (movie.ReplacedBy(() => NewGroupView(side)), side);
        }
        // the chat's old parts are gone, nothing is put away for them any more, and the controls are placed again
        touchMoved[(int)TouchHudPart.Chat] = touchMoved[(int)TouchHudPart.GroupChat] = null;
        touchAway &= ~(1u << (int)TouchHudPart.Chat | 1u << (int)TouchHudPart.GroupChat);
        touchPlaceLayout = -1;
        return true;
    }

    /// <summary>The phone's chat window is open, as the parts under it last saw it.</summary>
    bool phoneChatOpen;

    /// <summary>Per frame: the form when an option or the window changed, and the places. Nothing is made when nothing moved.</summary>
    void TickPhoneChat(double delta)
    {
        if (phoneChatRevision != Settings.TouchRevision) ShowChat();
        if (phoneChatOpen != (phoneChat?.IsOpen == true))
        {
            compactPanel.Chat = phoneChatOpen = !phoneChatOpen;
            FoldTouchMovies();      // the quest guide and the side popup stand where the window opens
        }
        if (phoneChat == null || !IsInstanceValid(groupMessenger) || groupMessenger.View is not { } view) return;
        if (!touchUp) RefreshTouchLayout(GetViewport(), delta);     // the controls refresh it themselves while they are up
        var place = view.GetGlobalTransformWithCanvas();
        double unit = Mathf.Abs(place.Scale.X);
        if (unit <= 0 || touchLayout.Width <= 0) return;
        phoneChat.Place(PhoneChatTable.At(touchLayout, touchPlaced ? touchPlaces : null, unit, place.Origin.X, phoneChat.IsOpen ? KeyboardHeight() : 0));
    }

    /// <summary>The height of the system's keyboard over the window, in the units of the touch layout.</summary>
    double KeyboardHeight()
    {
        float height = TouchTestKeyboard > 0f ? (phoneChat.Shown?.InputFocused == true ? TouchTestKeyboard : 0f) : OS.HasFeature("mobile") ? DisplayServer.VirtualKeyboardGetHeight() : 0f;
        return height <= 0f ? 0 : height / Mathf.Max(0.01f, GetViewport().GetFinalTransform().Scale.X);
    }
}

using Godot;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>The chat windows' native drawing (<see cref="Native.ChatCanvas"/>) in place of their movie, and when the movie is shown
/// instead: with the option "Original windows", or when the player's UI packs lack a part.</summary>
public partial class HudScene
{
    Native.NativeWindowArt chatArt;
    Task<Native.NativeWindowArt> chatArtStarted;
    bool chatArtBroken;

    /// <summary>The windows' pictures are flattened on a worker while the rest of the display is made: a part of the HUD, on the
    /// screen with the first frame. Not beside the phone's chat, which has its own (<see cref="PreparePhoneChatArt"/>).</summary>
    void PrepareChatArt()
    {
        if (!Settings.OriginalInventory && !chatArtBroken && chatArt == null && assets != null && !WantsPhoneChat())
            chatArtStarted ??= Native.NativeWindowArt.StartPart(assets, Native.ChatCanvas.Movie, Native.ChatCanvas.Ask);
    }

    /// <summary>The windows' pictures, null when the movie is shown.</summary>
    Native.NativeWindowArt ChatArt()
    {
        if (Settings.OriginalInventory || chatArtBroken) return null;
        try { chatArt ??= Native.NativeWindowArt.Finish(chatArtStarted, assets, Native.ChatCanvas.Movie, Native.ChatCanvas.Ask); }
        catch (Exception e) { RefuseChatArt(e.Message); }
        chatArtStarted = null;
        if (chatArt?.Pictures.Broken is { } what) RefuseChatArt(what);
        return chatArt;
    }

    void RefuseChatArt(string what)
    {
        GD.PushWarning($"chat: the original window opens, the UI packs lack a part of the new one ({what})");
        chatArt?.EndReads();
        chatArt = null;
        chatArtBroken = true;
    }

    /// <summary>A chat window's dialog: drawn natively, or the movie.</summary>
    MovieDialog NewChatView(MessengerController c)
    {
        var window = ScreenMode.PixelSize(GetWindow());
        if (phoneChat != null) return PhonePartView(c, new PhoneChatPart(phoneChat, c), window);
        if (ChatArt() is not { } art) return new MovieDialog(assets, c, hudModel, window);
        var native = new ChatWindowHost(c);
        var m = new MovieDialog(assets, c, hudModel, window, native: native);
        m.View.ShowNative(new Native.ChatCanvas(native, assets, art, m.View.ResolveImage, what =>
        {
            RefuseChatArt(what);
            if (IsInsideTree()) ShowChat();
        }));
        return m;
    }

    /// <summary>Gives the chat windows to the canvas or back to the movie, by the option; tabs, lines and places stay.</summary>
    void ShowChat()
    {
        if (ChangePhoneChat() || phoneChat != null) return;
        bool native = ChatArt() != null;
        for (int i = 0; i < messengers.Count; i++)
        {
            var (movie, side) = messengers[i];
            if (native == (side.Native != null) || !IsInstanceValid(movie)) continue;
            messengers[i] = (movie.ReplacedBy(() => NewChatView(side)), side);
        }
        ShowGroupChats();
    }
}

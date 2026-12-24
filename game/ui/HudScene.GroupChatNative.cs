using Godot;
using Ms2.Ui;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>The group chats' windows and their bar drawn natively (<see cref="Native.GroupChatCanvas"/>,
/// <see cref="Native.GroupChatBarCanvas"/>) in place of their two movies, and when the movies are shown instead: with the option
/// "Original windows", or when the player's UI packs lack a part. The windows and the bar always have the same form.</summary>
public partial class HudScene
{
    Native.NativeWindowArt groupChatArt, groupBarArt;
    Task<Native.NativeWindowArt> groupChatArtStarted, groupBarArtStarted;
    bool groupChatArtBroken;

    /// <summary>The pictures are flattened on a worker while the rest of the display is made.</summary>
    void PrepareGroupChatArt()
    {
        if (Settings.OriginalInventory || groupChatArtBroken || groupChatArt != null || assets == null) return;
        groupChatArtStarted ??= Native.NativeWindowArt.Start(assets, Native.GroupChatCanvas.Movie, Native.GroupChatCanvas.Ask);
        groupBarArtStarted ??= Native.NativeWindowArt.Start(assets, Native.GroupChatBarCanvas.Movie, Native.GroupChatBarCanvas.Ask);
    }

    /// <summary>The windows are drawn natively and their pictures are there.</summary>
    bool GroupChatArtReady()
    {
        if (Settings.OriginalInventory || groupChatArtBroken) return false;
        try
        {
            groupChatArt ??= Native.NativeWindowArt.Finish(groupChatArtStarted, assets, Native.GroupChatCanvas.Movie, Native.GroupChatCanvas.Ask);
            groupBarArt ??= Native.NativeWindowArt.Finish(groupBarArtStarted, assets, Native.GroupChatBarCanvas.Movie, Native.GroupChatBarCanvas.Ask);
        }
        catch (Exception e) { RefuseGroupChatArt(e.Message); }
        groupChatArtStarted = groupBarArtStarted = null;
        if ((groupChatArt?.Pictures.Broken ?? groupBarArt?.Pictures.Broken) is { } what) RefuseGroupChatArt(what);
        return !groupChatArtBroken;
    }

    void RefuseGroupChatArt(string what)
    {
        GD.PushWarning($"group chat: the original windows open, the UI packs lack a part of the new ones ({what})");
        groupChatArt?.EndReads();
        groupBarArt?.EndReads();
        groupChatArt = groupBarArt = null;
        groupChatArtBroken = true;
    }

    void GroupChatPartMissing(string what)
    {
        RefuseGroupChatArt(what);
        if (IsInsideTree()) ShowChat();
    }

    /// <summary>The bar of the group chats' windows: drawn natively, or the movie.</summary>
    MovieDialog NewGroupBrowserView()
    {
        var window = ScreenMode.PixelSize(GetWindow());
        if (phoneChat != null) return NewPhoneChatView(window);
        if (!GroupChatArtReady()) return new MovieDialog(assets, groupBrowser, hudModel, window);
        var native = new GroupChatBarHost(groupBrowser);
        var m = new MovieDialog(assets, groupBrowser, hudModel, window, native: native);
        m.View.ShowNative(new Native.GroupChatBarCanvas(native, assets, groupBarArt, m.View.ResolveImage, GroupChatPartMissing));
        return m;
    }

    /// <summary>A group chat's window: drawn natively, or the movie.</summary>
    MovieDialog NewGroupView(GroupMessengerController w)
    {
        var window = ScreenMode.PixelSize(GetWindow());
        if (phoneChat != null) return PhonePartView(w, new PhoneChatPart(phoneChat, groupBrowser, w), window);
        if (!GroupChatArtReady()) return new MovieDialog(assets, w, hudModel, window);
        var native = new GroupChatWindowHost(w);
        var m = new MovieDialog(assets, w, hudModel, window, native: native);
        m.View.ShowNative(new Native.GroupChatCanvas(native, assets, groupChatArt, m.View.ResolveImage, GroupChatPartMissing));
        return m;
    }

    /// <summary>A group chat's window is closed; its dialog may be another one than it was opened with.</summary>
    void DropGroupView(GroupMessengerController w)
    {
        int i = groupWindows.FindIndex(x => x.Side == w);
        if (i < 0) return;
        var m = groupWindows[i].Movie;
        groupWindows.RemoveAt(i);
        m.Host.Unload();
        m.QueueFree();
    }

    /// <summary>Gives the bar and the windows to the canvases or back to the movies, by the option; chats, lines and places stay.</summary>
    void ShowGroupChats()
    {
        if (groupMessenger == null) return;
        bool native = GroupChatArtReady();
        if (native != (groupBrowser.Native != null) && IsInstanceValid(groupMessenger)) groupMessenger = groupMessenger.ReplacedBy(NewGroupBrowserView);
        for (int i = 0; i < groupWindows.Count; i++)
        {
            var (movie, side) = groupWindows[i];
            if (native != (side.Native != null) && IsInstanceValid(movie)) groupWindows[i] = (movie.ReplacedBy(() => NewGroupView(side)), side);
        }
    }
}

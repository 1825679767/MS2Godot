using Godot;
using Ms2.Ui;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

// The friends window's own art (Native.CommunityCanvas), and which window opens over its controller.
public partial class HudScene
{
    readonly CommunityArtSlot communityArt = new(Native.CommunityCanvas.Movie, Native.CommunityCanvas.Ask);
    readonly CommunityArtSlot communityQueryArt = new(Native.CommunityQueryCanvas.Movie, Native.CommunityQueryCanvas.Ask);

    /// <summary>One window's art, kept from the first open for the next ones.</summary>
    sealed class CommunityArtSlot(string movie, Action<Native.NativePictures> ask)
    {
        Native.NativeWindowArt art;
        System.Threading.Tasks.Task<Native.NativeWindowArt> started;

        /// <summary>The player's UI packs lack a part of the native window.</summary>
        public bool Broken { get; private set; }

        public void Prepare(UiAssets assets)
        {
            if (art == null && started == null && !Settings.OriginalInventory && !Broken && assets != null) started = Native.NativeWindowArt.Start(assets, movie, ask);
        }

        /// <summary>The art; null when the movie's window is to open: the player chose it, or their UI packs lack a part.</summary>
        public Native.NativeWindowArt Get(UiAssets assets)
        {
            if (Settings.OriginalInventory || Broken) return null;
            try { art ??= Native.NativeWindowArt.Finish(started, assets, movie, ask); }
            catch (Exception e) { Refuse(e.Message); }
            started = null;
            if (art?.Pictures.Broken is { } what) Refuse(what);
            return art;
        }

        public void Refuse(string what)
        {
            GD.PushWarning($"{movie}: the original window opens, the UI packs lack a part of the new one ({what})");
            art?.EndReads();
            art = null;
            Broken = true;
        }
    }

    /// <summary>Starts to lay the pictures out on a worker, as the other windows' (<see cref="PrepareWindowArts"/>).</summary>
    void PrepareCommunityArt()
    {
        if (CommunityPhoneChosen) return;      // the phone windows' pictures are made together
        communityArt.Prepare(assets);
        communityQueryArt.Prepare(assets);
    }

    /// <summary>The window over the friends window's controller: the one the player chose, read at each open.</summary>
    MovieDialog NewCommunityMovie(CommunityController c)
    {
        if (OpenCommunityPhone(c) is { } phone) return phone;
        var art = communityArt.Get(assets);
        var native = art == null ? null : new CommunityWindowHost(c, !Gms2Community());
        var m = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()), native: native);
        if (m.View != null && native != null)
            m.View.ShowNative(new Native.CommunityCanvas(native, assets, art, m.View.ResolveImage, what =>
            {
                communityArt.Refuse(what);
                if (communityMovie == m && IsInsideTree()) communityMovie = m.ReplacedBy(() => NewCommunityMovie(c));
            }));
        return m;
    }

    MovieDialog NewCommunityQueryMovie(CommunityQueryController c)
    {
        if (OpenCommunityQueryPhone(c) is { } phone) return phone;
        var art = communityQueryArt.Get(assets);
        var native = art == null ? null : new CommunityQueryWindowHost(c, !Gms2Community());
        var m = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()), native: native);
        if (m.View != null && native != null)
            m.View.ShowNative(new Native.CommunityQueryCanvas(native, assets, art, m.View.ResolveImage, what =>
            {
                communityQueryArt.Refuse(what);
                if (communityQueryMovie == m && IsInsideTree()) communityQueryMovie = m.ReplacedBy(() => NewCommunityQueryMovie(c));
            }));
        return m;
    }

    // ---- the windows for fingers

    bool communityPhoneBroken;           // they lacked a picture: the desktop's windows open instead

    bool CommunityPhoneChosen => !communityPhoneBroken && PhoneUi.Chosen(GetWindow());

    void RefuseCommunityPhone(string what)
    {
        GD.PushWarning($"friends window: the desktop's window opens, the phone's lacks a picture ({what})");
        communityPhoneBroken = true;
    }

    /// <summary>The friends window laid out for fingers; null when it is not chosen or the player's UI packs lack a part of it.</summary>
    MovieDialog OpenCommunityPhone(CommunityController c)
    {
        if (!CommunityPhoneChosen || PhoneUi.For(assets, GetWindow(), PhoneCommunityWindow.LayoutWidth) is not { } set) return null;
        var host = new PhoneCommunityHost(c, new PhoneCommunityWindow(set.Kit(), !Gms2Community()) { MenuText = hudModel.Tables.PopupMenuName });
        var m = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()), native: host);
        m.View?.ShowNative(new Native.PhoneCommunityCanvas(host, assets, set, m.View.ResolveImage, what =>
        {
            RefuseCommunityPhone(what);
            if (communityMovie == m && IsInsideTree()) communityMovie = m.ReplacedBy(() => NewCommunityMovie(c));
        }));
        return m;
    }

    MovieDialog OpenCommunityQueryPhone(CommunityQueryController c)
    {
        if (!CommunityPhoneChosen || PhoneUi.For(assets, GetWindow(), PhoneCommunityQueryWindow.LayoutWidth) is not { } set) return null;
        var host = new PhoneCommunityQueryHost(c, new PhoneCommunityQueryWindow(set.Kit(), !Gms2Community()));
        var m = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()), native: host);
        m.View?.ShowNative(new Native.PhoneCommunityQueryCanvas(host, assets, set, m.View.ResolveImage, what =>
        {
            RefuseCommunityPhone(what);
            if (communityQueryMovie == m && IsInsideTree()) communityQueryMovie = m.ReplacedBy(() => NewCommunityQueryMovie(c));
        }));
        return m;
    }

    /// <summary>The windows for fingers while they are open.</summary>
    PhoneCommunityWindow PhoneCommunity =>
        CommunityOpen && IsInstanceValid(communityMovie) && communityMovie.View?.Native is Native.PhoneCommunityCanvas c ? c.Window : null;
    PhoneCommunityQueryWindow PhoneCommunityQuery =>
        CommunityQueryOpen && IsInstanceValid(communityQueryMovie) && communityQueryMovie.View?.Native is Native.PhoneCommunityQueryCanvas c ? c.Window : null;

    /// <summary>The chat takes the place of the friends window for fingers, which covers it.</summary>
    void ClosePhoneCommunity()
    {
        if (PhoneCommunity != null) ToggleCommunity();
    }

    /// <summary>Another screen: the window is laid out for it, with the same tab and player.</summary>
    void RelayoutPhoneCommunity()
    {
        if (PhoneCommunity is not { } open) return;
        string player = open.Chosen < 0 ? null : open.Model.Rows[open.Chosen].Id;
        communityMovie = communityMovie.ReplacedBy(() => NewCommunityMovie(community));
        PhoneCommunity?.Choose(player);
    }

    void RelayoutPhoneCommunityQuery()
    {
        if (PhoneCommunityQuery is not { } open) return;
        var (name, memo) = (open.Model.Name, open.Model.Memo);
        communityQueryMovie = communityQueryMovie.ReplacedBy(() => NewCommunityQueryMovie(communityQuery));
        if (PhoneCommunityQuery is not { } again) return;
        (again.Model.Name, again.Model.Memo) = (name, memo);
        again.Refresh();
    }

    /// <summary>The open friend windows follow the choice of the original windows at once.</summary>
    void ShowCommunityAsChosen()
    {
        // the phone's windows have their own pictures
        bool Movie(CommunityArtSlot art) => Settings.OriginalInventory || art.Broken && !CommunityPhoneChosen;
        if (CommunityOpen && IsInstanceValid(communityMovie) && (community.Native != null) == Movie(communityArt))
            communityMovie = communityMovie.ReplacedBy(() => NewCommunityMovie(community));
        if (CommunityQueryOpen && IsInstanceValid(communityQueryMovie) && (communityQuery.Native != null) == Movie(communityQueryArt))
            communityQueryMovie = communityQueryMovie.ReplacedBy(() => NewCommunityQueryMovie(communityQuery));
    }
}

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
        communityArt.Prepare(assets);
        communityQueryArt.Prepare(assets);
    }

    /// <summary>The window over the friends window's controller: the one the player chose, read at each open.</summary>
    MovieDialog NewCommunityMovie(CommunityController c)
    {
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

    /// <summary>The open friend windows follow the choice of the original windows at once.</summary>
    void ShowCommunityAsChosen()
    {
        if (CommunityOpen && IsInstanceValid(communityMovie) && (community.Native != null) == (Settings.OriginalInventory || communityArt.Broken))
            communityMovie = communityMovie.ReplacedBy(() => NewCommunityMovie(community));
        if (CommunityQueryOpen && IsInstanceValid(communityQueryMovie) && (communityQuery.Native != null) == (Settings.OriginalInventory || communityQueryArt.Broken))
            communityQueryMovie = communityQueryMovie.ReplacedBy(() => NewCommunityQueryMovie(communityQuery));
    }
}

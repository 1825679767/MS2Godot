using Godot;
using Ms2.Ui;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

// The character window's own art (Native.CharacterCanvas), shared by the player's window and another player's.
public partial class HudScene
{
    Native.NativeWindowArt characterArt;     // kept from the first open for the next ones
    System.Threading.Tasks.Task<Native.NativeWindowArt> characterArtStarted;
    bool characterArtBroken;                 // the player's UI packs lack a part of the native window

    /// <summary>Lays the pictures out on a worker once the first field is up, not at the key press.</summary>
    void PrepareCharacterArt()
    {
        if (!Settings.OriginalInventory && !characterArtBroken && assets != null)
            characterArtStarted = Native.NativeWindowArt.Start(assets, Native.CharacterCanvas.Movie, Native.CharacterCanvas.Ask);
    }

    /// <summary>The window's art; null when the movie's window is to open, because the player chose it or because their UI packs
    /// (own or damaged ones) lack something the native window draws.</summary>
    Native.NativeWindowArt CharacterArt()
    {
        if (Settings.OriginalInventory || characterArtBroken) return null;
        try { characterArt ??= Native.NativeWindowArt.Finish(characterArtStarted, assets, Native.CharacterCanvas.Movie, Native.CharacterCanvas.Ask); }
        catch (Exception e) { RefuseCharacterArt(e.Message); }
        characterArtStarted = null;
        if (characterArt?.Pictures.Broken is { } what) RefuseCharacterArt(what);
        return characterArt;
    }

    void RefuseCharacterArt(string what)
    {
        GD.PushWarning($"character window: the original window opens, the UI packs lack a part of the new one ({what})");
        characterArt?.EndReads();
        characterArt = null;
        characterArtBroken = true;
    }

    /// <summary>The native character window: the one place that says which.</summary>
    static INativeWindowHost NewCharacterWindow(MyInfoController c) => new CharacterWindowHost(c);

    /// <summary>The window over a character controller: the one the player chose, read at each open. <paramref name="picture"/> gives
    /// the figure's picture for its address, as the movie asks for it; <paramref name="again"/> opens the window anew when the
    /// native one turns out to lack a part.</summary>
    MovieDialog OpenCharacterMovie(MyInfoController c, Func<MovieDialog, string, Texture2D> picture, Action<MovieDialog> again)
    {
        if (phoneWorn != null) return OpenPhoneWorn(c, picture);
        var art = CharacterArt();
        var native = art == null ? null : NewCharacterWindow(c);
        var m = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()), native: native);
        if (m.View == null) return m;
        m.View.ImageLookup = url => picture(m, url);
        if (native == null) return m;
        string figure = FormattableString.Invariant($"img://{m.Host.Id}:avatar/{CharacterWindow.AvatarWidth}/{CharacterWindow.AvatarHeight}");
        m.View.ShowNative(new Native.CharacterCanvas((CharacterWindowHost)native, assets, art, m.View.ResolveImage, () => picture(m, figure), what =>
        {
            RefuseCharacterArt(what);
            again(m);
        }));
        return m;
    }
}

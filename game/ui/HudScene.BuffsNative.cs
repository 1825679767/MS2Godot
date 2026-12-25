using Godot;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>The own buffs' native drawing (<see cref="Native.BuffStripCanvas"/>) in the quick bar's movie, and when the movie's own icons
/// are shown instead: with the option "Original windows", or when the player's UI packs lack a part.</summary>
public partial class HudScene
{
    Native.NativeWindowArt buffArt;
    Task<Native.NativeWindowArt> buffArtStarted;
    bool buffArtBroken;

    /// <summary>The icon's pictures are flattened on a worker while the rest of the display is made.</summary>
    void PrepareBuffArt()
    {
        if (!Settings.OriginalInventory && !buffArtBroken && buffArt == null && assets != null)
            buffArtStarted ??= Native.NativeWindowArt.StartPart(assets, Native.BuffStripCanvas.Movie, Native.BuffStripCanvas.Ask);
    }

    Native.NativeWindowArt BuffArt()
    {
        if (Settings.OriginalInventory || buffArtBroken) return null;
        try { buffArt ??= Native.NativeWindowArt.Finish(buffArtStarted, assets, Native.BuffStripCanvas.Movie, Native.BuffStripCanvas.Ask); }
        catch (Exception e) { RefuseBuffArt(e.Message); }
        buffArtStarted = null;
        if (buffArt?.Pictures.Broken is { } what) RefuseBuffArt(what);
        return buffArt;
    }

    void RefuseBuffArt(string what)
    {
        GD.PushWarning($"own buffs: the original icons are shown, the new ones cannot be drawn ({what})");
        buffArt?.EndReads();
        buffArt = null;
        buffArtBroken = true;
    }

    /// <summary>Gives the own buffs to the canvas or back to the movie, by the option; the running buffs stay as they are.</summary>
    void ShowBuffs()
    {
        if (playerInfo == null || playerInfoMovie == null) return;
        if (playerInfo.BuffStripChanged == null)
        {
            playerInfo.BuffStripChanged = BuffStripChanged;
            if (playerInfo.BuffStrip is { } strip) BuffStripChanged(strip, true);       // made while the bar was loaded
        }
        playerInfo.NativeBuffs = BuffArt() != null;
    }

    void BuffStripChanged(BuffStrip strip, bool came)
    {
        var view = playerInfoMovie.View;
        if (!came) { view.RemoveNative(strip.Root); return; }
        Action<string> broken = what =>
        {
            RefuseBuffArt(what);
            if (IsInstanceValid(this) && IsInsideTree()) ShowNativeParts();     // the bars around the icons need them too
        };
        view.AddNative(strip.Root, () => new Native.BuffStripCanvas(strip, assets, buffArt, view.ResolveImage, broken), broken);
    }
}

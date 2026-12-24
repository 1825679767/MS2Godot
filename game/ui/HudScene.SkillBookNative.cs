using Godot;

namespace Ms2Godot.Ui;

/// <summary>The skill book's own drawing (<see cref="Native.SkillCanvas"/>) and when the movie's window opens instead: with the option
/// "Original windows", without the rank 2 tree's movie, or when the player's UI packs lack a part.</summary>
public partial class HudScene
{
    Native.NativeWindowArt skillArt;
    Task<Native.NativeWindowArt> skillArtStarted;
    bool skillArtBroken;

    /// <summary>The window's pictures are flattened on a worker, so the first open only draws.</summary>
    void PrepareSkillArt()
    {
        if (!Settings.OriginalInventory && !skillArtBroken && assets != null)
            skillArtStarted = Native.NativeWindowArt.Start(assets, Native.SkillCanvas.Movie, Native.SkillCanvas.Ask);
    }

    Native.NativeWindowArt SkillArt()
    {
        if (Settings.OriginalInventory || skillArtBroken) return null;
        try { skillArt ??= Native.NativeWindowArt.Finish(skillArtStarted, assets, Native.SkillCanvas.Movie, Native.SkillCanvas.Ask); }
        catch (Exception e) { RefuseSkillArt(e.Message); }
        skillArtStarted = null;
        if (skillArt?.Pictures.Broken is { } what) RefuseSkillArt(what);
        return skillArt;
    }

    void RefuseSkillArt(string what)
    {
        GD.PushWarning($"skill book: the original window opens, the UI packs lack a part of the new one ({what})");
        skillArt?.EndReads();
        skillArt = null;
        skillArtBroken = true;
    }

    /// <summary>The one place that picks the native skill window.</summary>
    static Ms2.Ui.INativeWindowHost NewSkillWindow(Ms2.Ui.Hud.SkillBookTreeController c) => new Ms2.Ui.Hud.SkillWindowHost(c);

    /// <summary>The skill book's view: drawn natively, else the movie.</summary>
    MovieDialog NewSkillBookView(Ms2.Ui.Hud.SkillBookTreeController c)
    {
        var art = c.JobChange01 ? SkillArt() : null;
        var native = art == null ? null : NewSkillWindow(c);
        var m = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()), native: native);
        if (native is Ms2.Ui.Hud.SkillWindowHost window)
            m.View.ShowNative(new Native.SkillCanvas(window, assets, art, m.View.ResolveImage, what =>
            {
                RefuseSkillArt(what);
                if (skillBookMovie != m || !IsInsideTree()) return;
                var place = c.RestPosition();
                OpenSkillBook();
                skillBook.TakePlace(place);
            }));
        return m;
    }
}

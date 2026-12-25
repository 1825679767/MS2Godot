using Godot;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>The guild window's own drawing (<see cref="Native.GuildCanvas"/>), and when the movie's window opens instead: with the option
/// "Original windows", or when the player's UI packs lack a part.</summary>
public partial class HudScene
{
    readonly MailPictures guildArt = new(Native.GuildCanvas.Movie, Native.GuildCanvas.Ask);

    /// <summary>Lays the pictures out on workers, so the first open only draws.</summary>
    void PrepareGuildArt() => guildArt.Prepare(assets);

    MovieDialog NewGuildView(GuildDialogController c)
    {
        c.Native = null;
        var art = guildArt.Finish(assets);
        var native = art == null ? null : new GuildWindowHost(c);
        var m = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()), native: native);
        if (m.View != null && native != null)
            m.View.ShowNative(new Native.GuildCanvas(native, assets, art, m.View.ResolveImage, what =>
            {
                guildArt.Refuse(what);
                if (guildMovie == m && IsInsideTree()) ReplaceGuild();
            }));
        return m;
    }

    /// <summary>The open window in the form that is chosen now, on the same tab.</summary>
    void ShowGuildWindow()
    {
        if (GuildOpen && guildMovie != null && (guildArt.Finish(assets) != null) != (guild.Native != null)) ReplaceGuild();
    }

    void ReplaceGuild() => guildMovie = guildMovie.ReplacedBy(() =>
    {
        guild.DropPages();
        return NewGuildView(guild);
    });
}

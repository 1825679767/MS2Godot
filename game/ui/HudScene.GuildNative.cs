using Godot;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>The guild window's own drawing (<see cref="Native.GuildCanvas"/>, on a touch screen <see cref="Native.PhoneGuildCanvas"/>), and
/// when the movie's window opens instead: with the option "Original windows", or when the player's UI packs lack a part.</summary>
public partial class HudScene
{
    readonly MailPictures guildArt = new(Native.GuildCanvas.Movie, Native.GuildCanvas.Ask);
    bool guildPhoneBroken;           // the window for fingers lacked a picture: the desktop's window opens instead

    bool GuildPhoneChosen => !guildPhoneBroken && PhoneUi.Chosen(GetWindow());

    /// <summary>Lays the pictures out on workers, so the first open only draws.</summary>
    void PrepareGuildArt()
    {
        if (!GuildPhoneChosen) guildArt.Prepare(assets);      // the phone windows' pictures are made together
    }

    MovieDialog NewGuildView(GuildDialogController c)
    {
        c.Native = null;
        if (OpenGuildPhone(c) is { } phone) return phone;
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

    /// <summary>The window laid out for fingers; null when it is not chosen or the player's UI packs lack a part of it.</summary>
    MovieDialog OpenGuildPhone(GuildDialogController c)
    {
        if (!GuildPhoneChosen || PhoneUi.For(assets, GetWindow(), PhoneGuildWindow.LayoutWidth) is not { } set) return null;
        var host = new PhoneGuildHost(c, new PhoneGuildWindow(set.Kit()));
        var m = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()), native: host);
        m.View?.ShowNative(new Native.PhoneGuildCanvas(host, assets, set, m.View.ResolveImage, what =>
        {
            GD.PushWarning($"guild window: the desktop's window opens, the phone's lacks a picture ({what})");
            guildPhoneBroken = true;
            if (guildMovie == m && IsInsideTree()) ReplaceGuild();
        }));
        return m;
    }

    /// <summary>The window for fingers while it is open.</summary>
    PhoneGuildWindow PhoneGuild => GuildOpen && IsInstanceValid(guildMovie) && guildMovie.View?.Native is Native.PhoneGuildCanvas c ? c.Window : null;

    /// <summary>The chat takes the place of the window for fingers, which covers it.</summary>
    void ClosePhoneGuild()
    {
        if (PhoneGuildHouse != null) guildHouseUpgrade.Close();
        if (PhoneGuild != null) guild.Close();
    }

    /// <summary>Another screen: the window is laid out for it, with the same page, the same choice and the letter typed so far.</summary>
    void RelayoutPhoneGuild()
    {
        if (PhoneGuild is not { } was) return;
        bool letter = was.Guild.Popup == GuildPopup.Mail;
        ReplaceGuild();
        PhoneGuild?.TakeOver(was, letter);
    }

    /// <summary>The page for fingers ends above the phone's keyboard.</summary>
    void PhoneGuildTick()
    {
        if (guildMovie != null && PhoneGuild is { } page) page.Keyboard = (int)TouchDisplay.Keyboard(GetViewport());
    }

    /// <summary>The open window in the form that is chosen now, on the same tab.</summary>
    void ShowGuildWindow()
    {
        if (GuildOpen && guildMovie != null && (GuildPhoneChosen || guildArt.Finish(assets) != null) != (guild.Native != null)) ReplaceGuild();
    }

    void ReplaceGuild() => guildMovie = guildMovie.ReplacedBy(() =>
    {
        guild.DropPages();
        return NewGuildView(guild);
    });
}

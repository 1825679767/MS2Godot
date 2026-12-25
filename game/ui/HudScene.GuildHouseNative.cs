using Godot;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>The own drawing of the choice of the guild's house (<see cref="Native.GuildHouseCanvas"/>, on a touch screen
/// <see cref="Native.PhoneGuildHouseCanvas"/>), and when the movie's window opens instead, as the guild window's.</summary>
public partial class HudScene
{
    readonly MailPictures guildHouseArt = new(Native.GuildHouseCanvas.Movie, Native.GuildHouseCanvas.Ask);

    void PrepareGuildHouseArt()
    {
        if (!GuildPhoneChosen) guildHouseArt.Prepare(assets);
    }

    MovieDialog NewGuildHouseView(GuildHouseUpgradeDialogController c)
    {
        c.Native = null;
        if (OpenGuildHousePhone(c) is { } phone) return phone;
        var art = guildHouseArt.Finish(assets);
        var native = art == null ? null : new GuildHouseWindowHost(c);
        var m = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()), native: native);
        if (m.View != null && native != null)
            m.View.ShowNative(new Native.GuildHouseCanvas(native, assets, art, m.View.ResolveImage, what =>
            {
                guildHouseArt.Refuse(what);
                if (guildHouseUpgradeMovie == m && IsInsideTree()) ReplaceGuildHouse();
            }));
        return m;
    }

    MovieDialog OpenGuildHousePhone(GuildHouseUpgradeDialogController c)
    {
        if (!GuildPhoneChosen || PhoneUi.For(assets, GetWindow(), PhoneGuildPages.LayoutWidth) is not { } set) return null;
        var host = new PhoneGuildHouseHost(c, new PhoneGuildHouseWindow(set.Kit()));
        var m = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()), native: host);
        m.View?.ShowNative(new Native.PhoneGuildHouseCanvas(host, assets, set, m.View.ResolveImage, what =>
        {
            GD.PushWarning($"guild house window: the desktop's window opens, the phone's lacks a picture ({what})");
            guildPhoneBroken = true;
            if (guildHouseUpgradeMovie == m && IsInsideTree()) ReplaceGuildHouse();
        }));
        return m;
    }

    /// <summary>The choice for fingers while it is open.</summary>
    PhoneGuildHouseWindow PhoneGuildHouse =>
        GuildHouseUpgradeOpen && IsInstanceValid(guildHouseUpgradeMovie) && guildHouseUpgradeMovie.View?.Native is Native.PhoneGuildHouseCanvas c ? c.Window : null;

    /// <summary>Another screen: laid out for it, with the same choice.</summary>
    void RelayoutPhoneGuildHouse()
    {
        if (PhoneGuildHouse != null) ReplaceGuildHouse();
    }

    /// <summary>The open window in the form that is chosen now.</summary>
    void ShowGuildHouseWindow()
    {
        if (GuildHouseUpgradeOpen && guildHouseUpgradeMovie != null && (GuildPhoneChosen || guildHouseArt.Finish(assets) != null) != (guildHouseUpgrade.Native != null))
            ReplaceGuildHouse();
    }

    /// <summary>The same window anew, with the house that was looked at.</summary>
    void ReplaceGuildHouse()
    {
        var (level, theme) = (guildHouseUpgrade.Level, guildHouseUpgrade.Theme);
        guildHouseUpgradeMovie = guildHouseUpgradeMovie.ReplacedBy(() => NewGuildHouseView(guildHouseUpgrade));
        if (level > 0 && theme > 0) guildHouseUpgrade.Pick(level, theme);
    }
}
